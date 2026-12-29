#!/usr/bin/env python3
"""Build the native Metal bridge and shaders for one Apple SDK/architecture."""
import argparse
import hashlib
import json
import os
import re
from pathlib import Path
import subprocess

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / 'engine/OpenRA.Platforms.Default/Metal/native'
TARGETS = {
    'macosx': ('11.0', '-mmacosx-version-min='),
    'iphoneos': ('14.0', '-miphoneos-version-min='),
    'iphonesimulator': ('14.0', '-mios-simulator-version-min='),
}


def link_identity_symbol(identity):
    payload = {key: identity[key] for key in ('abi', 'sdk', 'arch', 'minimum_os', 'inputs')}
    payload['test_faults'] = identity.get('test_faults', False)
    digest = hashlib.sha256(json.dumps(payload, sort_keys=True, separators=(',', ':')).encode()).hexdigest()
    return 'nh_metal_build_' + digest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--sdk', choices=TARGETS, required=True)
    parser.add_argument('--arch', choices=('arm64', 'x86_64'), required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--minimum-os', help='Deployment minimum, for example 14.0 or 15.0')
    parser.add_argument('--test-faults', action='store_true', help='Compile fault injection; rejected by all release gates')
    args = parser.parse_args()
    minimum = args.minimum_os or TARGETS[args.sdk][0]
    if not re.fullmatch(r'[0-9]+\.[0-9]+', minimum):
        parser.error('--minimum-os must be a major.minor version')
    version = tuple(map(int, minimum.split('.')))
    floor = (11, 0) if args.sdk == 'macosx' else (14, 0)
    if version < floor:
        parser.error(f'--minimum-os must be at least {floor[0]}.{floor[1]}')
    output = args.output.resolve()
    if not args.output.is_absolute():
        parser.error('Use an absolute output directory')
    if args.sdk == 'iphoneos' and args.arch != 'arm64':
        parser.error('iphoneos requires arm64')
    output.mkdir(parents=True, exist_ok=True)
    scratch = output / 'tmp'
    scratch.mkdir(exist_ok=True)
    environment = dict(os.environ, TMPDIR=str(scratch), TMP=str(scratch), TEMP=str(scratch))
    commands = []

    def run(command):
        commands.append(command)
        result = subprocess.run(command, env=environment, text=True, stdout=subprocess.PIPE,
                                stderr=subprocess.STDOUT, timeout=120)
        with (output / 'build.log').open('a') as log:
            log.write(' '.join(command) + '\n' + result.stdout)
        if result.returncode:
            raise RuntimeError(f'Native Metal tool failed ({result.returncode}); see {output / "build.log"}')
        return result.stdout.strip()

    (output / 'build.log').write_text('')
    sdk_path = run(['xcrun', '--sdk', args.sdk, '--show-sdk-path'])
    toolchain = run(['xcrun', '--sdk', args.sdk, 'clang', '--version'])
    flag = TARGETS[args.sdk][1]
    common = ['-arch', args.arch, '-isysroot', sdk_path, flag + minimum]
    test_flags = ['-DNH_METAL_TEST_FAULTS=1'] if args.test_faults else []
    shader_sources = sorted((SOURCE / 'shaders').glob('*.metal'))
    inputs = sorted(SOURCE.rglob('*.h')) + sorted(SOURCE.rglob('*.m')) + sorted(SOURCE.rglob('*.inc')) + shader_sources + [Path(__file__).resolve()]
    digest = lambda path: hashlib.sha256(path.read_bytes()).hexdigest()
    manifest = {
        'abi': 1, 'sdk': args.sdk, 'arch': args.arch, 'minimum_os': minimum, 'toolchain': toolchain,
        'inputs': {str(path.relative_to(ROOT)): digest(path) for path in inputs},
        'test_faults': args.test_faults,
    }
    symbol = link_identity_symbol(manifest)
    manifest['link_identity_symbol'] = symbol
    # Keep the identity in the renderer translation unit: a new identity object
    # must never be linkable alongside stale renderer code. Darwin's used
    # attribute also marks this definition no_dead_strip.
    identity_header = scratch / 'build-identity.h'
    identity_header.write_text('__attribute__((used, visibility("default")))\n'
                               f'const char {symbol}[] = "{symbol}";\n')
    object_path = output / 'metal-renderer.o'
    run(['xcrun', '--sdk', args.sdk, 'clang', *common, *test_flags, '-fobjc-arc', '-fobjc-arc-exceptions', '-fblocks',
         '-Wall', '-Wextra', '-Werror', '-O2', '-include', str(identity_header), '-c', str(SOURCE / 'metal-renderer.m'),
         '-o', str(object_path)])
    if args.sdk == 'macosx':
        library = output / 'libOpenRAMetal.dylib'
        run(['xcrun', '--sdk', args.sdk, 'clang', *common, '-dynamiclib', str(object_path),
             '-framework', 'Foundation', '-framework', 'Metal', '-framework', 'QuartzCore',
             '-install_name', '@rpath/libOpenRAMetal.dylib', '-o', str(library)])
    else:
        library = output / 'libOpenRAMetal.a'
        run(['xcrun', '--sdk', args.sdk, 'libtool', '-static', '-o', str(library), str(object_path)])
    air_files = []
    for source in shader_sources:
        air = output / (source.stem + '.air')
        run(['xcrun', '--sdk', args.sdk, 'metal', '-isysroot', sdk_path, flag + minimum,
             '-std=' + ('macos-metal2.3' if args.sdk == 'macosx' else 'ios-metal2.3'),
             '-fno-fast-math', '-c', str(source), '-o', str(air)])
        air_files.append(str(air))
    metallib = output / 'openra.metallib'
    run(['xcrun', '--sdk', args.sdk, 'metallib', *air_files, '-o', str(metallib)])
    manifest.update({
        'outputs': {path.name: digest(path) for path in (library, metallib)},
        'commands': commands,
    })
    (output / 'identity.json').write_text(json.dumps(manifest, indent=2) + '\n')
    print(f'Built {library} and {metallib}')


if __name__ == '__main__':
    main()
