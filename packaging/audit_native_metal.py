#!/usr/bin/env python3
"""Verify a native Metal build against all current sources and exact artifacts.

Build/staging checks use exact hashes. Final signed-package checks additionally
compare signature-stripped copies with the verified build and retain exact
signed hashes for the final DMG. This is not physical-device acceptance.
"""
import argparse
import hashlib
import json
import plistlib
import shutil
import subprocess
import tempfile
from pathlib import Path

SOURCE = Path('engine/OpenRA.Platforms.Default/Metal/native')
SUFFIXES = {'.h', '.m', '.inc', '.metal'}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def audit(directory, root, sdk, arch):
    directory, root = Path(directory), Path(root)
    try:
        identity = json.loads((directory / 'identity.json').read_text())
        if not isinstance(identity, dict):
            return ['Native Metal identity must be an object']
        errors = []
        if identity.get('test_faults', False) is not False:
            errors.append('Fault-injection native Metal builds cannot ship')
        for key, expected in [('abi', 1), ('sdk', sdk), ('arch', arch)]:
            if identity.get(key) != expected:
                errors.append(f'Native Metal {key} mismatch: expected {expected}')
        expected_inputs = {str(p.relative_to(root)): sha(p)
                           for p in (root / SOURCE).rglob('*')
                           if p.is_file() and p.suffix in SUFFIXES}
        builder = root / 'packaging/build_native_metal.py'
        if builder.is_file():
            expected_inputs[str(builder.relative_to(root))] = sha(builder)
        if not expected_inputs:
            errors.append('Native Metal source tree is missing')
        # Exact key equality rejects omitted dependencies and traversal entries;
        # no untrusted manifest path is opened.
        if identity.get('inputs') != expected_inputs:
            errors.append('Native Metal source identity is stale or incomplete')
        library = 'libOpenRAMetal.dylib' if sdk == 'macosx' else 'libOpenRAMetal.a'
        expected_names = {library, 'openra.metallib'}
        outputs = identity.get('outputs')
        if not isinstance(outputs, dict) or set(outputs) != expected_names:
            errors.append('Native Metal output identity is incomplete')
        else:
            for name in sorted(expected_names):
                path = directory / name
                if not path.is_file() or sha(path) != outputs[name]:
                    errors.append(f'Native Metal artifact missing or changed: {name}')
        return errors
    except (OSError, ValueError, TypeError) as error:
        return [f'Native Metal identity unavailable: {type(error).__name__}']


def stage(directory, root, sdk, arch, library_dir, resource_dir):
    errors = audit(directory, root, sdk, arch)
    if errors:
        raise ValueError('; '.join(errors))
    directory, library_dir, resource_dir = map(Path, (directory, library_dir, resource_dir))
    library_dir.mkdir(parents=True, exist_ok=True)
    resource_dir.mkdir(parents=True, exist_ok=True)
    library = 'libOpenRAMetal.dylib' if sdk == 'macosx' else 'libOpenRAMetal.a'
    for source, target in [(directory / library, library_dir / library),
                           (directory / 'openra.metallib', resource_dir / 'openra.metallib'),
                           (directory / 'identity.json', resource_dir / f'build-identity-{arch}.json')]:
        shutil.copy2(source, target)
        if sha(source) != sha(target):
            raise ValueError(f'Native Metal staging changed {source.name}')


def _verify_signature(path):
    subprocess.run(['codesign', '--verify', '--strict', str(path)], check=True,
                   capture_output=True, timeout=30)


def _normalized_code_hash(path, scratch):
    # Mutate disposable copies only. Keep all code/load-command bytes covered;
    # do not hand-wave away changed sections or fall back to an ABI marker.
    with tempfile.TemporaryDirectory(prefix='metal-signature-', dir=scratch) as temporary:
        copy = Path(temporary) / path.name
        shutil.copy2(path, copy)
        result = subprocess.run(['codesign', '--remove-signature', str(copy)],
                                capture_output=True, text=True, timeout=30)
        if result.returncode and 'code object is not signed at all' not in result.stderr:
            raise ValueError('Cannot normalize native Metal signature: ' + result.stderr.strip())
        # Apple's signer can enlarge __LINKEDIT.vmsize; removal alone retains
        # that change. Canonical ad-hoc re-signing recomputes the load-command
        # values and signature deterministically while covering all code bytes.
        subprocess.run(['codesign', '--force', '--sign', '-', '--identifier',
                        'org.openra.native-metal.identity', '--timestamp=none', str(copy)],
                       check=True, capture_output=True, timeout=30)
        return sha(copy)


def audit_package(directory, root, sdk, arch, package_root, library_dir, resource_dir, signed=False):
    """Return a receipt only after binding the packaged code to a current build."""
    errors = audit(directory, root, sdk, arch)
    if errors:
        raise ValueError('; '.join(errors))
    if sdk != 'macosx':
        raise ValueError('Final native package audit currently requires macosx')
    directory, package_root, library_dir, resource_dir = map(Path,
        (directory, package_root, library_dir, resource_dir))
    library = library_dir / 'libOpenRAMetal.dylib'
    targets = [(directory / 'identity.json', resource_dir / f'build-identity-{arch}.json'),
               (directory / 'openra.metallib', resource_dir / 'openra.metallib')]
    for source, target in targets:
        if not target.is_file() or sha(source) != sha(target):
            raise ValueError(f'Packaged native Metal artifact changed: {target.name}')
    if not library.is_file():
        raise ValueError('Packaged native Metal library is missing')
    if signed:
        _verify_signature(library)
        if _normalized_code_hash(directory / library.name, directory) != _normalized_code_hash(library, directory):
            raise ValueError('Packaged native Metal code identity differs from verified build')
    elif sha(directory / library.name) != sha(library):
        raise ValueError('Packaged native Metal library differs from verified build')
    files = [library, *(target for _, target in targets)]
    # resolve also rejects outward symlinks; receipt paths cannot escape the app.
    return {'schema': 1, 'sdk': sdk, 'arch': arch, 'signed': signed,
            'build_identity_sha256': sha(directory / 'identity.json'),
            'files': {str(path.resolve().relative_to(package_root.resolve())): sha(path)
                      for path in files}}


def audit_receipt(package_root, receipt):
    """Check final packaged bytes against a trusted external post-signing receipt."""
    try:
        if receipt.get('schema') != 1 or not isinstance(receipt.get('files'), dict) or len(receipt['files']) != 3:
            return ['Invalid native Metal package receipt']
        root = Path(package_root).resolve()
        errors = []
        for relative, expected in receipt['files'].items():
            path = root / relative
            if Path(relative).is_absolute() or '..' in Path(relative).parts:
                return ['Unsafe native Metal receipt path']
            path.resolve().relative_to(root)
            if not path.is_file() or sha(path) != expected:
                errors.append(f'Final packaged native Metal artifact changed: {relative}')
        return errors
    except (OSError, ValueError, TypeError, AttributeError):
        return ['Invalid or unavailable native Metal package receipt']


def audit_dmg_receipt(dmg, app_name, receipt):
    if Path(app_name).name != app_name or app_name in ('.', '..'):
        return ['Invalid DMG app name']
    attached = subprocess.run(['hdiutil', 'attach', '-readonly', '-nobrowse',
        '-noautoopen', '-plist', str(dmg)], check=True, capture_output=True, timeout=120)
    entities = plistlib.loads(attached.stdout).get('system-entities', [])
    mounts = [Path(entity['mount-point']) for entity in entities if 'mount-point' in entity]
    try:
        if len(mounts) != 1:
            return ['Expected exactly one native Metal DMG volume']
        return audit_receipt(mounts[0] / app_name, receipt)
    finally:
        for mount in mounts:
            subprocess.run(['hdiutil', 'detach', str(mount)], check=True,
                           capture_output=True, timeout=60)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory', type=Path)
    parser.add_argument('--source-root', type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument('--sdk', choices=('macosx', 'iphoneos', 'iphonesimulator'), required=True)
    parser.add_argument('--arch', choices=('arm64', 'x86_64'), required=True)
    parser.add_argument('--library-dir', type=Path)
    parser.add_argument('--resource-dir', type=Path)
    parser.add_argument('--verify-package', action='store_true')
    parser.add_argument('--package-root', type=Path)
    parser.add_argument('--signed', action='store_true')
    parser.add_argument('--receipt', type=Path)
    parser.add_argument('--verify-receipt', action='store_true')
    parser.add_argument('--dmg', type=Path)
    parser.add_argument('--app-name')
    args = parser.parse_args()
    if bool(args.library_dir) != bool(args.resource_dir):
        parser.error('staging requires both --library-dir and --resource-dir')
    if args.verify_package and not (args.package_root and args.library_dir and args.receipt):
        parser.error('package verification requires package root, library/resource directories and receipt')
    if args.verify_receipt and not (args.receipt and (args.package_root or (args.dmg and args.app_name))):
        parser.error('receipt verification requires receipt and package root or DMG/app name')
    if args.verify_receipt and args.verify_package:
        parser.error('choose package verification or receipt verification')
    errors = audit(args.directory, args.source_root, args.sdk, args.arch)
    if not errors and args.verify_receipt:
        try:
            receipt = json.loads(args.receipt.read_text())
            if receipt.get('build_identity_sha256') != sha(args.directory / 'identity.json'):
                raise ValueError('Package receipt does not match verified native build')
            errors.extend(audit_dmg_receipt(args.dmg, args.app_name, receipt) if args.dmg
                          else audit_receipt(args.package_root, receipt))
        except (ValueError, OSError, subprocess.SubprocessError) as error:
            errors.append(str(error))
    elif not errors and args.verify_package:
        try:
            receipt = audit_package(args.directory, args.source_root, args.sdk, args.arch,
                args.package_root, args.library_dir, args.resource_dir, args.signed)
            args.receipt.write_text(json.dumps(receipt, indent=2) + '\n')
        except (ValueError, OSError, subprocess.SubprocessError) as error:
            errors.append(str(error))
    elif not errors and args.library_dir:
        stage(args.directory, args.source_root, args.sdk, args.arch, args.library_dir, args.resource_dir)
    print('\n'.join(errors) if errors else 'Native Metal source/artifact identity audit passed')
    return bool(errors)


if __name__ == '__main__':
    raise SystemExit(main())
