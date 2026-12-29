#!/usr/bin/env python3
"""Build patched SDL UIKit archives with the native Metal device hooks enabled."""
import argparse
import hashlib
import json
import os
import plistlib
from pathlib import Path
import re
import subprocess

ROOT = Path(__file__).resolve().parents[1]
MOUSE_FALLBACK_SYMBOL = '_OpenRA_UIKitMouseFallbackRevision2'
MOUSE_FALLBACK_MARKER = b'OpenRA UIKit mouse fallback: mask-delta-cancel-NHMC-v2\0'


def audit_mouse_fallback(path, symbols):
    defined = False
    for line in symbols.splitlines():
        tokens = line.split()
        if len(tokens) >= 2 and tokens[-2] in ('S', 'D', 'R') and tokens[-1] == MOUSE_FALLBACK_SYMBOL:
            defined = True
            break
    if not defined or MOUSE_FALLBACK_MARKER not in Path(path).read_bytes():
        raise RuntimeError('Missing current SDL UIKit mouse fallback revision; rebuild patched SDL')


def audit_app(app):
    app = Path(app)
    info = plistlib.loads((app / 'Info.plist').read_bytes())
    name = info['CFBundleExecutable']
    if not isinstance(name, str) or Path(name).name != name or name in ('.', '..'):
        raise RuntimeError('Invalid SDL UIKit mouse audit bundle executable')
    executable = app / name
    executable.resolve().relative_to(app.resolve())
    symbols = subprocess.run(['nm', '-gU', str(executable)], text=True, capture_output=True,
                             check=True, timeout=60).stdout
    audit_mouse_fallback(executable, symbols)


def audit_archive(path):
    symbols = subprocess.run(['nm', '-A', str(path)], text=True, capture_output=True, check=True, timeout=60).stdout
    required = ('UIKit_Metal_CreateView', 'UIKit_Metal_DestroyView', 'UIKit_Metal_GetLayer', 'UIKit_Metal_GetDrawableSize')
    device_references = set()
    definitions = set()
    for line in symbols.splitlines():
        tokens = line.split()
        if len(tokens) < 2:
            continue
        kind, symbol = tokens[-2:]
        if kind == 'U' and ':SDL_uikitvideo.m.o:' in line:
            device_references.add(symbol)
        if kind == 'T':
            definitions.add(symbol)
    missing = [name for name in required if '_' + name not in device_references
               or '_' + name not in definitions]
    if missing:
        raise RuntimeError('SDL UIKit device Metal hooks or implementations missing: ' + ', '.join(missing))
    audit_mouse_fallback(path, symbols)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, required=True, help='Fresh SDL 2.30.10 source tree')
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--sdk', choices=('iphoneos', 'iphonesimulator'), required=True)
    parser.add_argument('--minimum-os', choices=('14.0', '15.0'), default='15.0')
    args = parser.parse_args()
    output = args.output.resolve()
    if not args.output.is_absolute():
        parser.error('Use an absolute output directory')
    output.mkdir(parents=True, exist_ok=True)
    temporary = output / 'tmp'
    temporary.mkdir(exist_ok=True)
    env = dict(os.environ, TMPDIR=str(temporary), TMP=str(temporary), TEMP=str(temporary))
    commands = []

    def run(command):
        commands.append(command)
        result = subprocess.run(command, text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                env=env, timeout=1815)
        with (output / 'build.log').open('a') as log:
            log.write(' '.join(command) + '\n' + result.stdout)
        result.check_returncode()
        return result.stdout.strip()

    source = args.source.resolve()
    version_header = (source / 'include/SDL_version.h').read_text()
    version = tuple(int(re.search(r'^#define\s+' + name + r'\s+(\d+)', version_header, re.MULTILINE).group(1))
                    for name in ('SDL_MAJOR_VERSION', 'SDL_MINOR_VERSION', 'SDL_PATCHLEVEL'))
    if version != (2, 30, 10):
        raise RuntimeError('Expected SDL 2.30.10 source')
    marker = source / '.openra-uikit-patches'
    patches = sorted((ROOT / 'ios/OpenRA.iOS/native/patches').glob('*.patch'))
    patch_hashes = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in patches}
    if marker.exists():
        if json.loads(marker.read_text()) != patch_hashes:
            raise RuntimeError('Patched SDL source identity differs. Use fresh source.')
    else:
        for patch in patches:
            run(['patch', '-d', str(source / 'src/video/uikit'), '-p0', '-i', str(patch)])
        marker.write_text(json.dumps(patch_hashes, indent=2) + '\n')
    sdk = run(['xcrun', '--sdk', args.sdk, '--show-sdk-path'])
    build = output / 'build'
    run(['cmake', '-S', str(source), '-B', str(build), '-DCMAKE_SYSTEM_NAME=iOS',
         '-DCMAKE_OSX_SYSROOT=' + sdk, '-DCMAKE_OSX_ARCHITECTURES=arm64',
         '-DCMAKE_OSX_DEPLOYMENT_TARGET=' + args.minimum_os, '-DCMAKE_BUILD_TYPE=Release',
         '-DSDL_SHARED=OFF', '-DSDL_STATIC=ON', '-DSDL_TEST=OFF', '-DSDL_TESTS=OFF',
         '-DSDL_INSTALL=OFF', '-DSDL_METAL=ON', '-DCMAKE_C_FLAGS=-Werror=unguarded-availability-new'])
    run(['python3', str(ROOT / 'packaging/run_bounded_demo_check.py'),
         '--timeout', '1800', '--max-threads', '64', '--max-rss-mib', '4096',
         '--log', str(output / 'bounded-build.log'), '--',
         'cmake', '--build', str(build), '--parallel', '2'])
    archive = build / 'libSDL2.a'
    audit_archive(archive)
    source_digest = hashlib.sha256()
    source_count = 0
    for path in sorted(source.rglob('*')):
        if path.is_file() and (path.suffix in ('.c', '.h', '.m', '.cmake') or path.name == 'CMakeLists.txt'):
            source_digest.update(str(path.relative_to(source)).encode() + b'\0')
            source_digest.update(hashlib.sha256(path.read_bytes()).digest())
            source_count += 1
    identity = dict(source_version='2.30.10', patched_source_sha256=source_digest.hexdigest(),
                    hashed_source_files=source_count, sdk=args.sdk, minimum_os=args.minimum_os, patches=patch_hashes,
                    archive=str(archive), sha256=hashlib.sha256(archive.read_bytes()).hexdigest(), commands=commands)
    (output / 'identity.json').write_text(json.dumps(identity, indent=2) + '\n')
    print(json.dumps(identity, indent=2))


if __name__ == '__main__':
    main()
