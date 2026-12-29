#!/usr/bin/env python3
"""Verify runtime references against the filtered resource set and actual artifacts.

Retail archive resources are validated by the separate imported-data engine lint.
This gate checks local bundled paths, independently of allowlist membership.
"""
from __future__ import annotations

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import re
import struct
import sys
import zipfile
import zlib

LOCAL_PACKAGES = frozenset({'ra2', 'common', 'ra2-content', 'common-content'})
ASSET_SUFFIXES = ('.png', '.jpg', '.jpeg', '.mp4', '.otf', '.ttf', '.woff', '.wav', '.ogg')
QUALIFIED = re.compile(r'(?<![\w~])([\w^-]+)\|([^\s,\"\'<>]+)')
FIELDS = re.compile(r'^\s*(Image(?:2x|3x)?|Images|Filename|Font|Video|IosVideo):\s*(.+)$')


def canonical_path(value):
    value = value.strip().strip('\"\'').rstrip(':')
    if '|' in value:
        package, relative = value.split('|', 1)
        if package not in LOCAL_PACKAGES:
            return None
        value = f'mods/{package}/{relative}'
    elif value.startswith(('uibits/', 'fonts/', 'media/', 'bits/')):
        value = 'mods/ra2/' + value
    elif '/' not in value and value.lower().endswith(('.png', '.jpg', '.jpeg')):
        value = 'mods/ra2/uibits/' + value
    elif not value.startswith(('mods/', 'glsl/')):
        return None
    path = PurePosixPath(value)
    if path.is_absolute() or '..' in path.parts or '{' in value:
        raise ValueError('Invalid bundled resource path: ' + value)
    return path.as_posix()


def reference_path(value, origin, files):
    value = value.strip().strip('"\'').rstrip(':')
    if value.startswith('^EngineDir|'):
        return canonical_path(value.removeprefix('^EngineDir|'))
    if origin.startswith(('mods/common-content/', 'mods/ra2-content/')):
        package, separator, relative = value.partition('|')
        aliases = {'content': 'common-content', 'ra2content': 'ra2-content'}
        if separator and package in aliases:
            value = aliases[package] + '|' + relative
    if '|' in value or value.startswith(('mods/', 'uibits/', 'fonts/', 'media/', 'bits/')):
        return canonical_path(value)
    if value.lower().endswith(ASSET_SUFFIXES):
        parent = PurePosixPath(origin).parent
        candidates = []
        if str(parent).startswith('mods/common-content') or str(parent / 'map.yaml') in files:
            candidates.append(str(parent / value))
        # These are the bundled search packages declared in ra2/mod.yaml.
        candidates.extend('mods/ra2/' + folder + '/' + value for folder in
                          ('uibits', 'bits/cameos', 'bits/structures', 'bits/animations', 'bits/projectiles', 'bits'))
        return next((path for path in candidates if path in files), candidates[0])
    return None


def yaml_references(name, text, files):
    for number, raw in enumerate(text.splitlines(), 1):
        line = raw.split('#', 1)[0]
        if not line.strip():
            continue
        values = {package + '|' + path for package, path in QUALIFIED.findall(line)
                  if (package in LOCAL_PACKAGES or
                      package == '^EngineDir' or
                      package in ('content', 'ra2content') and name.startswith(('mods/ra2-content/', 'mods/common-content/')))
                  and PurePosixPath(path.rstrip(':')).suffix}
        field = FIELDS.match(line)
        if field:
            values.update(value.strip().strip('\"\'') for value in field[2].split(',')
                          if value.strip().strip('\"\'').lower().endswith(ASSET_SUFFIXES))
        for value in sorted(values):
            target = reference_path(value, name, files)
            if target:
                yield target, f'{name}:{number}'


def code_references(root, platform):
    directories = ['OpenRA.Mods.RA2', 'engine/OpenRA.Mods.Common/Widgets']
    if platform == 'ios':
        directories.append('ios/OpenRA.iOS')
    if platform == 'android':
        directories.append('android/OpenRA.Android')
    for directory in directories:
        for path in sorted((root / directory).rglob('*.cs')):
            if {'obj', 'bin'}.intersection(path.relative_to(root).parts):
                continue
            for number, raw in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
                line = raw.split('//', 1)[0]
                for value in re.findall(r'(?<!\$)"([^"\n]+)"', line):
                    if not value.lower().endswith(ASSET_SUFFIXES) or '{' in value:
                        continue
                    # Full runtime paths and mod aliases are independent of the
                    # resource whitelist. Native loader-relative names follow
                    # the same directories as IosImporterArtwork.
                    if value.startswith(('mods/', 'glsl/', 'ra2|', 'common|')):
                        target = canonical_path(value)
                    elif platform == 'ios' and path.name == 'IosImporterArtwork.cs':
                        folder = 'launcher-home-v2/' if 'homeBackgroundName' in line or 'HomeAsset("' in line else ''
                        target = 'mods/ra2/uibits/' + folder + value
                    else:
                        continue
                    if target:
                        yield target, f'{path.relative_to(root).as_posix()}:{number}'


def chrome_files(files):
    names = {name for name in files
             if name.startswith(tuple('mods/' + package + '/' for package in LOCAL_PACKAGES))
             and name.endswith(('/chrome.yaml', '/chrome-images.yaml'))}
    for name, data in files.items():
        if not name.startswith('mods/') or not name.endswith('/mod.yaml'):
            continue
        in_chrome = False
        for raw in read_data(data).decode('utf-8-sig').splitlines():
            line = raw.split('#', 1)[0].rstrip()
            if not line:
                continue
            if not line[0].isspace():
                in_chrome = line == 'Chrome:'
            elif in_chrome:
                target = reference_path(line.strip(), name, files)
                if target:
                    names.add(target)
    return names


def chrome_collections(files):
    result = set()
    for name in chrome_files(files):
        if name in files:
            result.update(re.findall(r'^([^\s#][^:\n]*):', read_data(files[name]).decode('utf-8-sig'), re.MULTILINE))
    return result


def chrome_reference_errors(files, source_root):
    available = chrome_collections(files)
    definitions = chrome_files(files)
    errors = []
    canonical = chrome_collections(tree_files(Path(source_root))) if source_root is not None else set()
    for name, data in files.items():
        if not name.endswith('.yaml') or not name.startswith('mods/'):
            continue
        is_chrome = name in definitions
        for number, raw in enumerate(read_data(data).decode('utf-8-sig').splitlines(), 1):
            key, separator, value = raw.split('#', 1)[0].strip().partition(':')
            if separator and (key == 'ImageCollection' or is_chrome and key.startswith('Inherits')):
                for collection in value.split(','):
                    collection = collection.strip().strip('"\'')
                    if (collection and collection not in available and
                            (is_chrome or not canonical or collection in canonical)):
                        errors.append({'code': 'missing-chrome-collection', 'collection': collection,
                                       'reference': f'{name}:{number}'})
    if source_root is None:
        return errors
    root = Path(source_root)
    # The shared widgets set collections at runtime, including save headings.
    # Compare source identifiers with the filtered package even when a packager
    # removed the entire collection alongside its missing image.
    for directory in ('engine/OpenRA.Mods.Common/Widgets', 'OpenRA.Mods.RA2/Widgets'):
        for path in sorted((root / directory).rglob('*.cs')):
            for number, raw in enumerate(path.read_text(encoding='utf-8').splitlines(), 1):
                line = raw.split('//', 1)[0]
                explicit = set(re.findall(r'ChromeProvider\.\w+\(\s*"([^"\n]+)"\s*[,)]', line))
                explicit.update(re.findall(r'ImageCollection\s*=\s*"([^"\n]+)"\s*[,;}]', line))
                literals = set(re.findall(r'(?<!\$)"([^"\n]+)"', line))
                for collection in sorted(explicit | (literals & canonical)):
                    if collection not in available:
                        errors.append({'code': 'missing-chrome-collection', 'collection': collection,
                                       'reference': f'{path.relative_to(root).as_posix()}:{number}'})
    return errors


def read_data(value):
    return value if isinstance(value, bytes) else Path(value).read_bytes()


def check_png(data):
    if data[:8] != b'\x89PNG\r\n\x1a\n':
        raise ValueError('Invalid PNG signature')
    offset = 8
    seen_header = seen_data = False
    while offset + 12 <= len(data):
        length = struct.unpack_from('>I', data, offset)[0]
        end = offset + length + 12
        if end > len(data):
            raise ValueError('Truncated PNG chunk')
        kind = data[offset + 4:offset + 8]
        payload = data[offset + 8:end - 4]
        checksum = struct.unpack_from('>I', data, end - 4)[0]
        if zlib.crc32(kind + payload) != checksum:
            raise ValueError('PNG CRC mismatch')
        if not seen_header:
            if kind != b'IHDR' or length != 13 or not all(struct.unpack_from('>II', payload)):
                raise ValueError('Invalid PNG dimensions/header')
            seen_header = True
        seen_data |= kind == b'IDAT'
        if kind == b'IEND':
            if length or not seen_data or end != len(data):
                raise ValueError('Invalid PNG end/data')
            return
        offset = end
    raise ValueError('Missing PNG end')


def audit_files(files, source_root=None, platform='ios'):
    references = {}
    errors = []
    configs = sorted(name for name in files
                     if name.startswith(tuple('mods/' + package + '/' for package in LOCAL_PACKAGES))
                     and name.endswith('.yaml'))
    try:
        for name in configs:
            for target, origin in yaml_references(name, read_data(files[name]).decode('utf-8-sig'), files):
                references.setdefault(target, set()).add(origin)
        if source_root is not None:
            for target, origin in code_references(Path(source_root), platform):
                references.setdefault(target, set()).add(origin)
    except (OSError, UnicodeError, ValueError) as error:
        errors.append({'code': 'invalid-resource-definition', 'detail': str(error)})
    try:
        errors.extend(chrome_reference_errors(files, source_root))
    except (OSError, UnicodeError, ValueError) as error:
        errors.append({'code': 'invalid-chrome-definition', 'detail': str(error)})
    resources = []
    for target, origins in sorted(references.items()):
        if target not in files:
            errors.append({'code': 'missing-dependency', 'path': target, 'references': sorted(origins)})
            continue
        try:
            data = read_data(files[target])
            if not data:
                raise ValueError('Empty resource')
            if target.lower().endswith('.png'):
                check_png(data)
            resources.append({'path': target, 'sha256': hashlib.sha256(data).hexdigest(),
                              'size': len(data), 'references': sorted(origins)})
        except (OSError, ValueError) as error:
            errors.append({'code': 'invalid-resource', 'path': target, 'detail': str(error),
                           'references': sorted(origins)})
    return {'schemaVersion': 1, 'passed': not errors, 'errors': errors, 'resources': resources,
            'configuration_files': len(configs), 'required_resources': len(references),
            'platform': platform}


def tree_files(root):
    root = Path(root)
    files = {}
    for prefix in ('mods', 'glsl', 'engine/mods', 'engine/glsl'):
        for path in sorted((root / prefix).rglob('*')):
            if path.is_file():
                name = path.relative_to(root).as_posix().removeprefix('engine/')
                # Canonical mods override an old engine/mods runtime staging copy.
                files.setdefault(name, path)
    return files


def manifest_files(root, manifest):
    if __package__:
        from .refresh_ios_public_manifest import BUNDLE_SOURCE_MAPPINGS
    else:
        from refresh_ios_public_manifest import BUNDLE_SOURCE_MAPPINGS
    root = Path(root)
    files = {}
    for entry in manifest['files']:
        if not entry.get('public') or not entry.get('bundle', True):
            continue
        name = entry['path']
        source = root / BUNDLE_SOURCE_MAPPINGS.get(name, name)
        if not source.is_file() and (root / 'engine' / name).is_file():
            source = root / 'engine' / name
        files[name] = source
    for entry in manifest.get('trees', []):
        if entry.get('public') and entry.get('bundle', True):
            prefix = entry['path']
            base = root / prefix
            if not base.is_dir():
                base = root / 'engine' / prefix
            for path in sorted(base.rglob('*')):
                if path.is_file():
                    files[prefix + '/' + path.relative_to(base).as_posix()] = path
    return files


def require_dependencies(files, source_root=None, platform='ios', report=None):
    result = audit_files(files, source_root, platform)
    if report:
        Path(report).parent.mkdir(parents=True, exist_ok=True)
        Path(report).write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n')
    if not result['passed']:
        raise ValueError('Runtime resource dependencies failed: ' + json.dumps(result['errors'], ensure_ascii=False))
    return result


def audit_inventory(path, source_root, platform='android'):
    payload = json.loads(Path(path).read_text())
    files = {entry['path']: Path(entry['source']) for entry in payload['files']}
    result = audit_files(files, source_root, platform)
    for entry in payload['files']:
        try:
            data = read_data(files[entry['path']])
            if len(data) != entry['size'] or hashlib.sha256(data).hexdigest() != entry['sha256']:
                result['errors'].append({'code': 'stale-prepared-resource', 'path': entry['path']})
        except OSError as error:
            result['errors'].append({'code': 'missing-prepared-resource', 'path': entry['path'], 'detail': str(error)})
    result['passed'] = not result['errors']
    return result


def audit_archive(path, source_root=None, platform=None):
    path = Path(path)
    platform = platform or ('android' if path.suffix.lower() == '.apk' else 'ios')
    with zipfile.ZipFile(path) as archive:
        names = archive.namelist()
        prefixes = ['assets/runtime/'] if platform == 'android' else sorted({
            name.split('.app/', 1)[0] + '.app/' for name in names if name.startswith('Payload/') and '.app/' in name})
        if len(prefixes) != 1:
            return {'passed': False, 'errors': [{'code': 'invalid-artifact-runtime'}]}
        files = {}
        for name in names:
            if not name.startswith(prefixes[0]) or name.endswith('/'):
                continue
            relative = name[len(prefixes[0]):].removeprefix('engine/')
            if not relative.startswith(('mods/', 'glsl/')):
                continue
            if '..' in PurePosixPath(relative).parts or relative in files:
                raise ValueError('Unsafe or duplicate archive resource: ' + name)
            files[relative] = archive.read(name)
        result = audit_files(files, source_root, platform)
        if not files:
            result['errors'].append({'code': 'missing-artifact-runtime'})
            result['passed'] = False
    with path.open('rb') as stream:
        result.update(artifact=str(path.resolve()), artifact_sha256=hashlib.file_digest(stream, 'sha256').hexdigest())
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--root', type=Path)
    mode.add_argument('--archive', type=Path)
    mode.add_argument('--inventory', type=Path)
    parser.add_argument('--manifest', type=Path)
    parser.add_argument('--source-root', type=Path)
    parser.add_argument('--platform', choices=('ios', 'android', 'macos'), default='ios')
    parser.add_argument('--report', type=Path, required=True)
    args = parser.parse_args()
    if args.manifest and not args.root:
        parser.error('--manifest applies to --root preflight only')
    if args.inventory:
        result = audit_inventory(args.inventory, args.source_root, args.platform)
    elif args.archive:
        result = audit_archive(args.archive, args.source_root, args.platform)
    else:
        files = manifest_files(args.root, json.loads(args.manifest.read_text())) if args.manifest else tree_files(args.root)
        result = audit_files(files, args.source_root, args.platform)
        if not files:
            result['passed'] = False
            result['errors'].append({'code': 'missing-runtime'})
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(result, ensure_ascii=False, indent=2) + '\n')
    print(json.dumps({key: value for key, value in result.items() if key != 'resources'}, ensure_ascii=False))
    return 0 if result['passed'] else 1


if __name__ == '__main__':
    sys.exit(main())
