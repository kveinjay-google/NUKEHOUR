#!/usr/bin/env python3
"""Audit inherited buildable actors against all three production cameo styles.

Only rule and sequence files enabled by the mod manifest participate. Inheritance
and removed traits are resolved before identifying actors with Buildable traits.
This read-only audit requires neither a running engine nor imported retail data.
"""

import argparse
import json
import re
from pathlib import Path
import sys

ROOT = Path(__file__).resolve().parents[2]


def nodes(path):
    """Read actor, trait/sequence, and direct field levels of tab-indented MiniYaml."""
    result = {}
    actor = trait = None
    for line in path.read_text().splitlines():
        if not line.strip() or line.lstrip().startswith('#') or ':' not in line:
            continue
        depth = len(line) - len(line.lstrip('\t'))
        key, value = line.strip().split(':', 1)
        value = value.strip()
        if depth == 0:
            actor = key
            result.setdefault(actor, {})
            trait = None
        elif depth == 1 and actor:
            trait = key
            result[actor].setdefault(trait, {'$': value})
        elif depth == 2 and trait:
            result[actor][trait][key] = value
    return result


def parse_ftl(path):
    names = {}
    message = None
    for line in path.read_text().splitlines():
        match = re.match(r"^([A-Za-z0-9_.@-]+)\s*=\s*(.*)$", line)
        if match:
            message = match.group(1)
            names[message] = match.group(2).strip()
        else:
            attribute = re.match(r"^\s+\.([A-Za-z0-9_.@-]+)\s*=\s*(.*)$", line)
            if attribute and message:
                names[f'{message}.{attribute.group(1)}'] = attribute.group(2).strip()
    return names


def is_retail_fallback(prefix, filename):
    return prefix == 'large' and filename in ('schpicon.shp', 'cameomd|indpicon.shp')


def audit(mod):

    rule_paths, sequence_paths = [], []
    section = None
    for line in (mod / 'mod.yaml').read_text().splitlines():
        if line and not line[0].isspace():
            section = line.split(':')[0]
        elif (section in ('Rules', 'Sequences') or (
                section == 'OptionalSequences' and
                line.strip() == 'ra2|sequences/production-cameos-soviet-hd-v2.yaml')
                ) and line.strip().startswith('ra2|'):
            paths = rule_paths if section == 'Rules' else sequence_paths
            paths.append(mod / line.strip().split('|')[1])

    rules, origins = {}, {}
    for path in rule_paths:
        for actor, traits in nodes(path).items():
            rules.setdefault(actor, {}).update(traits)
            origins[actor] = str(path.relative_to(mod))

    cache = {}

    def resolve(actor, stack=()):
        if actor in cache:
            return cache[actor]
        if actor in stack:
            raise ValueError(f'Actor inheritance cycle: {stack + (actor,)}')
        own, result = rules[actor], {}
        for key, values in own.items():
            if key.split('@')[0] == 'Inherits':
                for trait, properties in resolve(values['$'], stack + (actor,)).items():
                    result.setdefault(trait, {}).update(properties)
        for trait, properties in own.items():
            if trait.startswith('-'):
                result.pop(trait[1:], None)
            elif not trait.startswith('Inherits'):
                result.setdefault(trait, {}).update(properties)
        cache[actor] = result
        return result

    sequences = {}
    for path in sequence_paths:
        for image, traits in nodes(path).items():
            sequences.setdefault(image, {}).update(traits)

    chinese = parse_ftl(mod / 'fluent/zh-CN/rules.ftl')
    english = parse_ftl(mod / 'fluent/rules.ftl')
    enabled = (mod / 'mod.yaml').read_text().split()
    for filename in ('eastasia.ftl', 'frontiers.ftl'):
        if f'ra2|fluent/{filename}' in enabled:
            english.update(parse_ftl(mod / 'fluent' / filename))
            chinese.update(parse_ftl(mod / 'fluent/zh-CN' / filename))
    actors = []
    for actor in rules:
        if actor.startswith(('^', '-')):
            continue
        traits = resolve(actor)
        if 'Buildable' not in traits:
            continue
        buildable = traits['Buildable']
        tooltip = traits.get('Tooltip', traits.get('DisguiseTooltip', {}))
        name_key = tooltip.get('Name', f'actor-{actor}.name')
        images = {}
        for prefix in ('hd', 'wide', 'large'):
            key = f'{prefix}-production-{actor}'
            filename = sequences.get(key, {}).get('icon', {}).get('Filename')
            if filename and filename.startswith('ra2|'):
                filename = filename[4:]
            images[prefix] = {
                'sequence': key,
                'file': filename,
                'exists': bool(filename and (mod / filename).is_file()),
                # Original cameos are loaded from user-imported retail archives,
                # never copied into the public app. HD/wide must still be PNGs.
                'retail_source': is_retail_fallback(prefix, filename),
            }
        actors.append({
            'actor': actor,
            'name_zh': chinese.get(name_key, name_key),
            'name_en': english.get(name_key, name_key),
            'rules': origins[actor],
            'queue': buildable.get('Queue'),
            'prerequisites': buildable.get('Prerequisites', ''),
            'icon_image': buildable.get('IconImage'),
            'images': images,
        })
    return {
        'mod': str(mod),
        'buildable_count': len(actors),
        'actors': actors,
        'missing': [actor for actor in actors if not all(image['exists'] or image['retail_source'] for image in actor['images'].values())],
    }


if __name__ == '__main__':
    sys.path.insert(0, str(ROOT))
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mod', type=Path, default=ROOT / 'mods/ra2')
    parser.add_argument('--output', type=Path)
    args = parser.parse_args()
    report = audit(args.mod.resolve())
    serialized = json.dumps(report, ensure_ascii=False, indent=2) + '\n'
    if args.output:
        args.output.parent.mkdir(parents=True, exist_ok=True)
        args.output.write_text(serialized)
    else:
        print(serialized, end='')
    raise SystemExit(1 if report['missing'] else 0)
