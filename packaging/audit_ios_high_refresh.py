#!/usr/bin/env python3
"""Reject iOS bundles lacking the high-refresh unlock or current native pipeline."""
import argparse
import importlib.util
from pathlib import Path
import plistlib

POLICY_MARKER = b'OpenRA Metal frame policy: reusable-slot-v1'
PRESENTATION_MARKER = b'OpenRA Metal actual presentation:'
ROOT = Path(__file__).resolve().parents[1]


def _audit_native(app, source_root, native_build):
    spec = importlib.util.spec_from_file_location('ios_native_gate', Path(__file__).with_name('audit_ios_native_metal.py'))
    gate = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(gate)
    return gate.audit(app, source_root, native_build)


def audit(app, source_root=ROOT, native_build=None, require_native_metal=False):
    app = Path(app)
    try:
        info = plistlib.loads((app / 'Info.plist').read_bytes())
        name = info['CFBundleExecutable']
        if not isinstance(name, str) or Path(name).name != name or name in ('.', '..'):
            raise ValueError('Invalid bundle executable name')
        executable = app / name
        executable.resolve().relative_to(app.resolve())
        binary = executable.read_bytes()
    except (OSError, ValueError, KeyError, TypeError) as error:
        return ['iOS high-refresh bundle audit failed: ' + str(error)]
    errors = []
    if info.get('CADisableMinimumFrameDurationOnPhone') is not True:
        errors.append('Missing iPhone high-refresh unlock')
    if (require_native_metal or native_build is not None or (app / 'metal').exists()
            or b'nh_metal_build_' in binary or b'nh_metal_draw_batch' in binary):
        return errors + _audit_native(app, source_root, native_build)
    if POLICY_MARKER not in binary:
        errors.append('Missing current native frame policy; stale presenter archive')
    # Actual presentation sampling is compiled only for physical devices.
    if info.get('DTPlatformName') != 'iphonesimulator' and PRESENTATION_MARKER not in binary:
        errors.append('Missing actual Metal presentation diagnostics')
    return errors


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('app_bundle', type=Path)
    parser.add_argument('--source-root', type=Path, default=ROOT)
    parser.add_argument('--native-build', type=Path)
    parser.add_argument('--require-native-metal', action='store_true',
                        help='Reject legacy fallback even if all native assets were removed')
    args = parser.parse_args()
    errors = audit(args.app_bundle, args.source_root, args.native_build, args.require_native_metal)
    for error in errors:
        print(error)
    if not errors:
        print('iOS high-refresh bundle audit passed')
    return bool(errors)


if __name__ == '__main__':
    raise SystemExit(main())
