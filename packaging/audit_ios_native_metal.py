#!/usr/bin/env python3
"""Fail-closed native Metal identity/static-link gate for a final iOS app.

The archive is linked into the app, not shipped as a loose library. A unique
source/target identity symbol compiled into the renderer translation unit and
defined native entry points bind the executable to the recorded build. Existing
managed MVID/AOT and resource/signature release gates remain independently required.
"""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import plistlib
import re
import struct
import subprocess

ROOT = Path(__file__).resolve().parents[1]
SOURCE = Path('engine/OpenRA.Platforms.Default/Metal/native')
SUFFIXES = {'.h', '.m', '.inc', '.metal'}
REQUIRED_SYMBOLS = frozenset('''nh_metal_available nh_metal_create nh_metal_detach nh_metal_adopt
nh_metal_texture_set nh_metal_buffer_set nh_metal_resource_release nh_metal_resource_stats
nh_metal_target nh_metal_draw_batch nh_metal_submit nh_metal_texture_copy nh_metal_texture_read
nh_metal_frame_ready nh_metal_set_vsync nh_metal_resize nh_metal_present nh_metal_get_stats
nh_metal_destroy nh_metal_get_timing_stats'''.split())


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def link_identity_symbol(identity):
    payload = {key: identity[key] for key in ('abi', 'sdk', 'arch', 'minimum_os', 'inputs')}
    payload['test_faults'] = identity.get('test_faults', False)
    digest = hashlib.sha256(json.dumps(payload, sort_keys=True, separators=(',', ':')).encode()).hexdigest()
    return 'nh_metal_build_' + digest


def macho_target(binary):
    if len(binary) < 32:
        raise ValueError('Truncated iOS native executable')
    magic, cpu, _, filetype, count, size, _, _ = struct.unpack_from('<8I', binary)
    if magic != 0xfeedfacf or filetype != 2 or cpu not in (0x100000c, 0x1000007):
        raise ValueError('Expected a thin arm64/x86_64 Mach-O executable')
    if not 1 <= count <= 4096 or size > len(binary) - 32:
        raise ValueError('Invalid Mach-O load command range')
    offset, end, platforms = 32, 32 + size, []
    for _ in range(count):
        if offset + 8 > end:
            raise ValueError('Truncated Mach-O load command')
        command, length = struct.unpack_from('<II', binary, offset)
        if length < 8 or length % 4 or offset + length > end:
            raise ValueError('Invalid Mach-O load command length')
        if command == 0x32:
            if length < 24:
                raise ValueError('Truncated LC_BUILD_VERSION')
            platforms.append(struct.unpack_from('<I', binary, offset + 8)[0])
        offset += length
    if offset != end or len(platforms) != 1 or platforms[0] not in (2, 7):
        raise ValueError('Expected one iOS device/simulator LC_BUILD_VERSION')
    return ('iphoneos' if platforms[0] == 2 else 'iphonesimulator',
            'arm64' if cpu == 0x100000c else 'x86_64')


def _defined_symbols(executable):
    result = subprocess.run(['xcrun', 'nm', '-gU', str(executable)], check=True,
                            capture_output=True, text=True, timeout=60)
    # A string/undefined reference with a familiar name is not linked code.
    return {match.group(2) for line in result.stdout.splitlines()
            if (match := re.fullmatch(r'\s*[0-9a-fA-F]+\s+([TSDBR])\s+_(nh_metal_\w+)\s*', line))}


def audit(app, source_root=ROOT, native_build=None):
    app, source_root = Path(app), Path(source_root)
    try:
        info = plistlib.loads((app / 'Info.plist').read_bytes())
        name = info['CFBundleExecutable']
        if not isinstance(name, str) or Path(name).name != name or name in ('.', '..'):
            raise ValueError('Invalid bundle executable name')
        executable = app / name
        executable.resolve().relative_to(app.resolve())
        sdk, arch = macho_target(executable.read_bytes())
        if info.get('DTPlatformName') != sdk or (sdk == 'iphoneos' and arch != 'arm64'):
            raise ValueError('Executable SDK/architecture differs from iOS bundle metadata')
        identity_path = app / 'metal/identity.json'
        shader = app / 'metal/openra.metallib'
        identity = json.loads(identity_path.read_text())
        if not isinstance(identity, dict):
            raise ValueError('Native Metal identity must be an object')
        if identity.get('test_faults', False) is not False:
            raise ValueError('Fault-injection native Metal builds cannot ship')
        for key, expected in (('abi', 1), ('sdk', sdk), ('arch', arch)):
            if identity.get(key) != expected:
                raise ValueError(f'Packaged native Metal {key} mismatch')
        if not isinstance(identity.get('minimum_os'), str) or not re.fullmatch(r'\d+\.\d+', identity['minimum_os']):
            raise ValueError('Invalid native Metal deployment identity')
        inputs = {str(path.relative_to(source_root)): sha(path)
                  for path in (source_root / SOURCE).rglob('*') if path.is_file() and path.suffix in SUFFIXES}
        if not inputs:
            raise ValueError('Native Metal source tree is missing')
        builder = source_root / 'packaging/build_native_metal.py'
        inputs[str(builder.relative_to(source_root))] = sha(builder)
        if identity.get('inputs') != inputs:
            raise ValueError('Packaged native Metal source identity is stale or incomplete')
        outputs = identity.get('outputs')
        if not isinstance(outputs, dict) or set(outputs) != {'libOpenRAMetal.a', 'openra.metallib'}:
            raise ValueError('Packaged native Metal archive/shader identity is incomplete')
        if not all(isinstance(value, str) and re.fullmatch(r'[0-9a-f]{64}', value) for value in outputs.values()):
            raise ValueError('Invalid native Metal artifact digest')
        if sha(shader) != outputs['openra.metallib']:
            raise ValueError('Packaged native Metal shader is stale or changed')
        symbol = link_identity_symbol(identity)
        if identity.get('link_identity_symbol') != symbol:
            raise ValueError('Native Metal static-link identity is missing or stale')
        symbols = _defined_symbols(executable)
        missing = (REQUIRED_SYMBOLS | {symbol}) - symbols
        if missing:
            raise ValueError('Missing current defined native Metal static symbols: ' + ', '.join(sorted(missing)))
        if {value for value in symbols if value.startswith('nh_metal_build_')} != {symbol}:
            raise ValueError('Unexpected additional native Metal build identity')
        if native_build is not None:
            native_build = Path(native_build)
            spec = importlib.util.spec_from_file_location('native_build_gate', Path(__file__).with_name('audit_native_metal.py'))
            gate = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(gate)
            errors = gate.audit(native_build, source_root, sdk, arch)
            if errors:
                raise ValueError('; '.join(errors))
            if sha(native_build / 'identity.json') != sha(identity_path):
                raise ValueError('Packaged native Metal identity differs from verified archive build')
        return []
    except (OSError, ValueError, TypeError, KeyError, struct.error, subprocess.SubprocessError) as error:
        return ['iOS native Metal identity audit failed: ' + str(error)]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('app_bundle', type=Path)
    parser.add_argument('--source-root', type=Path, default=ROOT)
    parser.add_argument('--native-build', type=Path)
    args = parser.parse_args()
    errors = audit(args.app_bundle, args.source_root, args.native_build)
    print('\n'.join(errors) if errors else 'iOS native Metal source/SDK/architecture/static-link identity audit passed')
    return bool(errors)


if __name__ == '__main__':
    raise SystemExit(main())
