#!/usr/bin/env python3
"""Reject stale gameplay/UI payloads before iOS signing, for both distribution modes."""
import argparse
import hashlib
import json
import re
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

CONFIGS = (
    ('engine/mods/common/chrome/color-picker.yaml', 'mods/common/chrome/color-picker.yaml'),
    ('mods/ra2/rules/allied-vehicles.yaml', 'mods/ra2/rules/allied-vehicles.yaml'),
    ('mods/ra2/rules/allied-structures.yaml', 'mods/ra2/rules/allied-structures.yaml'),
    ('mods/ra2/rules/world.yaml', 'mods/ra2/rules/world.yaml'),
    ('mods/ra2/weapons/zaps.yaml', 'mods/ra2/weapons/zaps.yaml'),
    *((f'mods/ra2/{name}', f'mods/ra2/{name}') for name in (
        'chrome/replay-archive.yaml', 'uibits/replay-covers-v1.png', 'chrome/mainmenu.yaml', 'chrome/settings-input.yaml', 'chrome/lobby.yaml', 'chrome/multiplayer-createserver.yaml',
        'fluent/chrome.ftl', 'fluent/zh-CN/chrome.ftl', 'rules/allied-infantry.yaml',
        'weapons/missiles.yaml', 'weapons/mgs.yaml', 'rules/yuri-vehicles.yaml',
        'mod.yaml', 'chrome/ingame-observer.yaml', 'chrome/ingame-debug.yaml', 'chrome.yaml',
        'rules/player.yaml', 'rules/soviet-structures.yaml', 'rules/yuri-structures.yaml',
        'rules/aircraft.yaml', 'fluent/maptitles.ftl', 'fluent/zh-CN/maptitles.ftl',
        'uibits/classic-remaster/catalog.json',
        'uibits/production-cameos-wide/allies/gapile.png',
        'uibits/production-cameos-hd/allies/gapile.png',
        'uibits/battle-records-zh-v1.png')),
)
ASSEMBLIES = ('OpenRA.Game.dll', 'OpenRA.Mods.Common.dll', 'OpenRA.Mods.Cnc.dll', 'OpenRA.Mods.RA2.dll')
# UUID-matched TestFlight 183 still removes bots inside the client foreach.
# Matching a stale managed output directory must not bless this binary again.
KNOWN_CRASHING_ASSEMBLIES = {
    'OpenRA.Game.dll': {
        '914cc930aec2194397db43c2b7b9129a9bb32d2018546c02d75b80bdd7fd7f13':
            'TestFlight 183: save restoration mutates the enumerated client list',
    },
}

def same(source, bundled):
    if not source.is_file() or not bundled.is_file():
        raise ValueError(f'Missing release dependency: {source} / {bundled}')
    if hashlib.sha256(source.read_bytes()).digest() != hashlib.sha256(bundled.read_bytes()).digest():
        raise ValueError(f'Stale release dependency: {bundled}')

def sequence_png_dependencies(text):
    # Project-owned PNGs must physically exist in the bundle. Retail SHP/VXL
    # resources are resolved separately from the user's imported MIX archives.
    return {'mods/ra2/' + path for path in re.findall(
        r'^\s*Filename:\s*["\']?(?:ra2\|)?(uibits/[^\s"\']+\.png)', text, re.MULTILINE)}


def audit_sequence_dependencies(app):
    audit_placement_overlay(app / 'mods/ra2')
    for sequence in sorted((app / 'mods/ra2/sequences').glob('*.yaml')):
        for dependency in sorted(sequence_png_dependencies(sequence.read_text())):
            if not (app / dependency).is_file():
                raise ValueError(f'Missing sequence PNG dependency: {sequence.name}: {dependency}')


def audit_placement_overlay(mod):
    from tools.production_cameos.audit_buildables import nodes
    overlay = nodes(mod / 'sequences/misc.yaml').get('overlay', {})
    tilesets = sorted((mod / 'tilesets').glob('*.yaml'))
    if not tilesets:
        raise ValueError(f'Missing packaged tilesets: {mod}')
    for path in tilesets:
        terrain = nodes(path)['General']['Id']['$']
        if 'build-valid-' + terrain.lower() not in overlay and 'build-valid' not in overlay:
            raise ValueError(f'{terrain}: missing overlay build-valid placement sequence')
    if 'build-invalid' not in overlay:
        raise ValueError('Missing overlay build-invalid placement sequence')


def audit(app, root, managed, public_manifest=None):
    from packaging.public_bundle_audit import missing_chrome_png_dependencies
    missing_chrome = missing_chrome_png_dependencies(app)
    if missing_chrome:
        raise ValueError(f'Missing chrome PNG dependency: {missing_chrome}')
    from packaging.audit_building_registration import audit as audit_registration
    audit_registration(app / "mods/ra2")
    from packaging.audit_network_payload import audit as audit_network
    audit_network(app / "mods/ra2", root / "mods/ra2")
    audit_sequence_dependencies(app)
    excluded = set()
    if public_manifest is not None:
        manifest = json.loads(public_manifest.read_text())
        excluded = {entry['path'] for entry in manifest['files'] if entry.get('bundle') is False}
        for path in excluded:
            if (app / path).exists():
                raise ValueError(f'Excluded public resource: {path}')
    for source, bundled in CONFIGS:
        if bundled in excluded:
            continue
        same(root / source, app / bundled)
    for name in ASSEMBLIES:
        same(managed / name, app / name)
        digest = hashlib.sha256((app / name).read_bytes()).hexdigest()
        reason = KNOWN_CRASHING_ASSEMBLIES.get(name, {}).get(digest)
        if reason:
            raise ValueError(f'Known crashing release assembly: {name}: {reason}')
    from packaging.audit_save_compatibility import audit as audit_saves
    audit_saves(app, root)

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('app', type=Path)
    parser.add_argument('--source-root', type=Path, required=True)
    parser.add_argument('--managed-output-root', type=Path, required=True)
    parser.add_argument('--public-manifest', type=Path)
    args = parser.parse_args()
    from audit_hd_production_icons import audit as audit_hd_icons
    print(audit_hd_icons(args.app / 'mods/ra2'))
    audit(args.app, args.source_root, args.managed_output_root, args.public_manifest)
    print('Release regression audit passed: gameplay/UI configurations and all four managed assemblies match.')
