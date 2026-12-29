#!/usr/bin/env python3
"""Fail packaging if any buildable lacks a bundled high-resolution PNG.
Uses enabled Rules/Sequences/OptionalSequences, including inherited buildables.
No retail imports or user settings are required to pass this gate.
"""
from pathlib import Path
import argparse
import struct
import hashlib
import json
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from tools.production_cameos.audit_buildables import audit as inventory, nodes


def audit_selector(source):
    # Packaging must not silently resurrect the old early-null selector. Runtime
    # NUnit tests additionally execute both column modes and language priorities.
    text = Path(source).read_text()
    start = text.index('public static string AvailableActorImage(string actor, bool singleColumn, Func<string, bool> exists, string language)')
    end = text.index('public static string SupportImage', start)
    body = text[start:end]
    fallback = 'if (exists(LargeActorImage(actor))) return LargeActorImage(actor);'
    if fallback not in body or body.index('return null;') < body.index(fallback):
        raise ValueError('HD selector regression: bundled large fallback must precede original icon fallback')
    stages = [
        'if (singleColumn && exists(WideActorImage(actor) + "-en")) return WideActorImage(actor) + "-en";',
        'if (exists(ActorImage(actor) + "-en")) return ActorImage(actor) + "-en";',
        'if (singleColumn && exists(WideActorImage(actor))) return WideActorImage(actor);',
        'if (exists(ActorImage(actor))) return ActorImage(actor);',
        fallback,
        'if (singleColumn && exists("restored-" + WideActorImage(actor))) return "restored-" + WideActorImage(actor);',
        'if (exists("restored-" + ActorImage(actor))) return "restored-" + ActorImage(actor);',
        'return null;',
    ]
    positions = [body.find(stage) for stage in stages]
    if -1 in positions or positions != sorted(positions):
        raise ValueError('HD selector regression: generated artwork must precede imported enlargements in every mode')



def audit_classic_identity(mod, images):
    # Identity, not dimensions: lock the requested classic reference-generated art.
    catalog_path = 'uibits/classic-remaster/catalog.json'
    baseline = Path(__file__).resolve().parents[1] / 'mods/ra2' / catalog_path
    packaged = mod / catalog_path
    if not packaged.is_file() or packaged.read_bytes() != baseline.read_bytes():
        raise ValueError('Classic remaster identity catalog is missing or changed')
    classic = json.loads(packaged.read_text())['actors']
    if len(classic) != 118:
        raise ValueError('Classic remaster catalog must contain 118 approved actors')
    for entry in classic:
        path = mod / entry['file']
        if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('Wrong classic remaster pixels: ' + entry['actor'])
        for prefix in ('hd', 'wide'):
            if images.get(f"{prefix}-production-{entry['actor']}") != entry['file']:
                raise ValueError('Classic remaster sequence overridden: ' + entry['actor'])
    if any('production-cameos-large/' in name for name in images.values()):
        raise ValueError('Retired custom large-card artwork remains enabled')
    if mod.resolve() != (Path(__file__).resolve().parents[1] / 'mods/ra2').resolve() and any((mod / 'uibits/production-cameos-large').rglob('*.png')):
        raise ValueError('Retired custom large-card artwork remains packaged')
    return len(classic)



def audit_english_identity(mod, images, roster):
    catalog_path = 'uibits/production-cameos-en/catalog.json'
    baseline = Path(__file__).resolve().parents[1] / 'mods/ra2' / catalog_path
    packaged = mod / catalog_path
    if not packaged.is_file() or packaged.read_bytes() != baseline.read_bytes():
        raise ValueError('English production icon catalog is missing or changed')
    entries = json.loads(packaged.read_text())['actors']
    by_actor = {entry['actor']: entry for entry in entries}
    actors = {entry['actor'] for entry in roster}
    if len(entries) != len(by_actor) or set(by_actor) != actors:
        raise ValueError('English production icon roster coverage differs from buildables')
    for actor in sorted(actors):
        entry = by_actor[actor]
        if not entry['name_en'].isascii() or not entry['name_en'].strip():
            raise ValueError('English caption is invalid: ' + actor)
        for style in ('hd', 'wide'):
            if images.get(f'{style}-production-{actor}-en') != entry['file']:
                raise ValueError('English production icon mapping missing or changed: ' + actor)
        file = mod / entry['file']
        if not file.is_file() or hashlib.sha256(file.read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('English production icon pixels missing or changed: ' + actor)
        source = mod / entry['source']
        if not source.is_file() or hashlib.sha256(source.read_bytes()).hexdigest() != entry['source_sha256']:
            raise ValueError('English production icon source changed; regenerate: ' + actor)
    return len(entries)


def audit_approved_selector(source, widget):
    code = Path(source).read_text()
    start = code.index('public static string ApprovedImage(')
    end = code.index('public static string AvailableActorImage(', start)
    if ('var image = "art-production-" + actor.ToLowerInvariant();' not in code[start:end]
            or 'return exists(image) ? image : null;' not in code[start:end]):
        raise ValueError('Approved selector regression: actor-specific caption-free artwork')
    code = Path(widget).read_text()
    stages = ('var generatedImage = ProductionIconPresentation.IsHighDefinitionEnabled(',
              'ProductionIconPresentation.AvailableActorImage(item.Name, Columns == 1,',
              'var approved = generatedImage == null ? null : ProductionIconPresentation.ApprovedImage(item.Name,',
              'var uncaptioned = approved != null;',
              'generatedImage = approved ?? generatedImage;',
              'var icon = new Animation(World, generatedImage ?? rsi.GetImage(item, faction));')
    positions = [code.find(stage) for stage in stages]
    if -1 in positions or positions != sorted(positions):
        raise ValueError('Approved selector regression: latest artwork must override every language/column fallback')


def audit_approved_identity(mod, images):
    relative = 'uibits/production-cameos-approved/catalog.json'
    baseline = Path(__file__).resolve().parents[1] / 'mods/ra2' / relative
    packaged = mod / relative
    if not packaged.is_file() or packaged.read_bytes() != baseline.read_bytes():
        raise ValueError('Approved artwork identity catalog is missing or changed')
    entries = json.loads(packaged.read_text())['actors']
    classic = json.loads((baseline.parents[1] / 'classic-remaster/catalog.json').read_text())['actors']
    actors = {entry['actor'] for entry in entries}
    if len(entries) != len(actors) or actors != {entry['actor'] for entry in classic} or len(actors) != 118:
        raise ValueError('Approved artwork roster must contain all 118 reviewed actors')
    if len({entry['file'] for entry in entries}) != 115:
        raise ValueError('Approved artwork must contain 115 distinct reviewed images')
    active = {key.removeprefix('art-production-') for key in images if key.startswith('art-production-')}
    if active != actors:
        raise ValueError('Approved artwork sequence coverage differs from the reviewed roster')
    for entry in entries:
        actor = entry['actor']
        if images.get('art-production-' + actor) != entry['file']:
            raise ValueError('Approved artwork sequence missing or overridden: ' + actor)
        image = mod / entry['file']
        if not image.is_file() or hashlib.sha256(image.read_bytes()).hexdigest() != entry['sha256']:
            raise ValueError('Approved artwork pixels missing or changed: ' + actor)
        if not entry.get('caption_free'):
            raise ValueError('Approved artwork must use runtime localized captions: ' + actor)
    return actors


def audit(mod, *, require_approved=False):
    audit_selector(Path(__file__).resolve().parents[1] / 'engine/OpenRA.Mods.Common/Widgets/ProductionIconPresentation.cs')
    audit_approved_selector(
        Path(__file__).resolve().parents[1] / 'engine/OpenRA.Mods.Common/Widgets/ProductionIconPresentation.cs',
        Path(__file__).resolve().parents[1] / 'engine/OpenRA.Mods.Common/Widgets/ProductionPaletteWidget.cs')
    mod = Path(mod)
    roster = inventory(mod)['actors']
    if not roster:
        raise ValueError('HD cameo audit: no buildables found')
    images = {}
    undersized = set()
    imported = set()
    section = None
    for line in (mod / 'mod.yaml').read_text().splitlines():
        if line and not line[0].isspace() and not line.startswith('#'):
            section = line.split(':')[0]
        elif section in ('Sequences', 'OptionalSequences') and line.strip().startswith('ra2|'):
            path = mod / line.strip().split('|', 1)[1]
            if not path.exists():
                if section == 'OptionalSequences': continue
                raise ValueError(f'Missing enabled sequence file: {path}')
            for key, sequences in nodes(path).items():
                name = sequences.get('icon', {}).get('Filename', '')
                if name:
                    images.pop(key, None)
                    undersized.discard(key)
                    imported.discard(key)
                if name.startswith('content|') and key.startswith(('hd-production-', 'wide-production-', 'large-production-', 'art-production-')):
                    raise ValueError('Imported enlargement shadows generated production icon: ' + key)
                if name.startswith('content|'): imported.add(key)
                if name.startswith('ra2|'): name = name[4:]
                if not name.endswith('.png') or '|' in name: continue
                image = mod / name
                if not image.is_file(): continue
                with image.open('rb') as stream: header = stream.read(24)
                if header[:8] != b'\x89PNG\r\n\x1a\n': continue
                width, height = struct.unpack('>II', header[16:24])
                if width >= 128 and height >= 80:
                    images[key] = name
                    undersized.discard(key)
                else:
                    undersized.add(key)
                    images.pop(key, None)
    missing = [entry['actor'] for entry in roster if not any(
        f'{style}-production-{entry["actor"]}' in images for style in ('hd', 'large'))]
    low_priority = [entry['actor'] for entry in roster if any(
        f'{style}-production-{entry["actor"]}' in undersized for style in ('hd', 'wide'))]
    if low_priority:
        raise ValueError('Undersized preferred HD production icons: ' + ', '.join(low_priority))
    if missing:
        raise ValueError('Missing bundled HD production icons (original fallback forbidden): ' + ', '.join(missing))
    canonical = Path(__file__).resolve().parents[1] / 'mods/ra2'
    classic_roster = {entry['actor'] for entry in json.loads(
        (canonical / 'uibits/classic-remaster/catalog.json').read_text())['actors']}
    # A real full package must not bypass the gate by omitting both the new
    # sequence and its catalog. Small synthetic fixtures remain independently testable.
    configured = (mod / 'sequences/production-cameos-approved.yaml').exists()
    required = require_approved or configured or classic_roster <= {entry['actor'] for entry in roster}
    approved_actors = set()
    if required:
        if not configured:
            raise ValueError('Missing approved production sequence')
        approved_actors = audit_approved_identity(mod, images)
    # Simulate both optional-resource states using the actual packaged sequence IDs.
    # The source contract above locks this ordering to the runtime selector; NUnit
    # separately executes the C# implementation before release validation.
    classic_count = audit_classic_identity(mod, images)
    english_count = audit_english_identity(mod, images, roster)
    approved_cases = 0
    cases = 0
    for entry in roster:
        actor = entry['actor']
        for language in ('zh-CN', 'en'):
            for single in (False, True):
                for has_imports in (False, True):
                    available = set(images) | (imported if has_imports else set())
                    candidates = []
                    if language == 'en':
                        if single: candidates.append(f'wide-production-{actor}-en')
                        candidates.append(f'hd-production-{actor}-en')
                    if single: candidates.append(f'wide-production-{actor}')
                    candidates.extend((f'hd-production-{actor}', f'large-production-{actor}'))
                    if single: candidates.append(f'restored-wide-production-{actor}')
                    candidates.append(f'restored-hd-production-{actor}')
                    selected = next((key for key in candidates if key in available), None)
                    if language == 'en' and (selected is None or not selected.endswith('-en')):
                        raise ValueError('English production icon fell back to Chinese: ' + actor)
                    if selected not in images:
                        raise ValueError(f'Non-bundled production icon selected: {actor}, {language}, single={single}, imported={has_imports}: {selected}')
                    if actor in approved_actors:
                        selected = 'art-production-' + actor
                        if selected not in images or selected in imported:
                            raise ValueError('Missing or shadowed approved artwork: ' + actor)
                        approved_cases += 1
                    cases += 1
    if approved_cases != len(approved_actors) * 8:
        raise ValueError('Incomplete approved artwork selection coverage')
    return {'buildables': len(roster), 'selection_cases': cases, 'classic_remasters': classic_count, 'english_buildables': english_count, 'approved_actors': len(approved_actors), 'approved_images': 115 if approved_actors else 0, 'approved_selection_cases': approved_cases, 'status': 'PASS'}

if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mod', type=Path)
    parser.add_argument('--require-approved', action='store_true')
    args = parser.parse_args()
    print(audit(args.mod, require_approved=args.require_approved))
