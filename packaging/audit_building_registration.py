#!/usr/bin/env python3
"""Check effective depth-mapped building registration in a packaged mod."""
import argparse
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from packaging.audit_network_payload import enabled
from tools.production_cameos.audit_buildables import nodes


def effective_nodes(mod, sections):
    definitions = {}
    for name in enabled(mod, sections):
        for actor, traits in nodes(mod / name).items():
            for trait, fields in traits.items():
                definitions.setdefault(actor, {}).setdefault(trait, {}).update(fields)
    cache = {}

    def resolve(actor, stack=()):
        if actor in cache:
            return cache[actor]
        if actor in stack:
            raise ValueError('Registration inheritance cycle: ' + actor)
        if actor not in definitions:
            raise ValueError('Missing registration parent: ' + actor)
        own = definitions[actor]
        result = {}
        for key, fields in own.items():
            if key.split('@')[0] == 'Inherits':
                for trait, values in resolve(fields['$'], stack + (actor,)).items():
                    result.setdefault(trait, {}).update(values)
        for key, fields in own.items():
            if key.startswith('-'):
                result.pop(key[1:], None)
                continue
            target = result.setdefault(key, {})
            for field, value in fields.items():
                if field.startswith('-'):
                    target.pop(field[1:], None)
                else:
                    target[field] = value
        cache[actor] = result
        return result

    return {actor: resolve(actor) for actor in definitions}


def audit(mod):
    mod = Path(mod)
    rules = effective_nodes(mod, {'Rules'})
    sequences = effective_nodes(mod, {'Sequences', 'OptionalSequences'})
    generated_path = mod / 'rules/retail-map-additions.yaml'
    generated = nodes(generated_path) if generated_path.exists() else {}
    count = checked = 0
    for actor, traits in rules.items():
        if actor.startswith('^') or 'Building' not in traits or 'RenderSprites' not in traits:
            continue
        count += 1
        image = traits['RenderSprites'].get('Image', actor).lower()
        defaults = sequences.get(image, {}).get('Defaults', {})
        if defaults.get('DepthSprite') != 'isodepth.shp':
            continue
        checked += 1
        offset = defaults.get('Offset')
        if offset is None:
            raise ValueError(f'{actor}: missing building sprite Offset in {image}')
        if 'Building' in generated.get(actor, {}):
            width, height = map(int, traits['Building']['Dimensions'].split(','))
            depth = 15 * (width + height) // 2
            expected = f'{15 * (height - width)}, {-depth}, {depth}'
            if offset != expected:
                raise ValueError(f'{actor}: incorrect retail foundation Offset {offset}')
    return {'buildings': count, 'depth_registered': checked}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mod', type=Path)
    print(audit(parser.parse_args().mod))
