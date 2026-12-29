#!/usr/bin/env python3
"""Reject packaged simulation drift, including state-changing animation timing.

Artwork filenames may differ for provenance; make/deploy/unload timing may not.
Run on the actual extracted package, after all platform transformations.
"""
import argparse
import json
import re
from pathlib import Path
import sys
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from tools.production_cameos.audit_buildables import nodes

STATE_ANIMATIONS = {'make', 'build', 'deploy', 'undeploy', 'unload', 'transform', 'dock'}
TIMING = {'Length': '1', 'Tick': '40', 'Frames': '', 'Reverses': 'False'}


def enabled(mod, sections):
    result = []
    section = None
    for line in (mod / 'mod.yaml').read_text().splitlines():
        if line and not line[0].isspace() and not line.startswith('#'):
            section = line.split(':')[0]
        elif section in sections and line.strip().startswith('ra2|'):
            name = line.strip().split('|', 1)[1]
            if Path(name).is_absolute() or '..' in Path(name).parts:
                raise ValueError('Unsafe network payload dependency: ' + name)
            result.append(name)
    return result


def animations(mod):
    all_nodes = {}
    for name in enabled(mod, {'Sequences', 'OptionalSequences'}):
        path = mod / name
        if not path.exists():
            continue  # Missing required files are checked by the resource audit.
        for actor, seqs in nodes(path).items():
            dest = all_nodes.setdefault(actor, {})
            for key, fields in seqs.items(): dest.setdefault(key, {}).update(fields)
    cache = {}

    def resolve(actor, stack=()):
        if actor in cache: return cache[actor]
        if actor in stack: raise ValueError('Sequence inheritance cycle: ' + actor)
        own = all_nodes.get(actor, {})
        result = {}
        for key, value in own.items():
            if key.split('@')[0] == 'Inherits':
                for seq, fields in resolve(value['$'], stack + (actor,)).items():
                    result.setdefault(seq, {}).update(fields)
        for seq, fields in own.items():
            if seq.startswith('-'): result.pop(seq[1:], None)
            else:
                merged = result.setdefault(seq, {})
                for field, value in fields.items():
                    if field.startswith('-'):
                        merged.pop(field[1:], None)
                    else:
                        merged[field] = value
        cache[actor] = result
        return result

    result = {}
    for actor in all_nodes:
        if actor.startswith('^'): continue
        seqs = resolve(actor)
        defaults = seqs.get('Defaults', {})
        for seq in STATE_ANIMATIONS & seqs.keys():
            fields = dict(defaults, **seqs[seq])
            result[actor + '.' + seq] = tuple(fields.get(key, default) for key, default in TIMING.items())
    return result


def audit(mod, canonical=None):
    mod = Path(mod)
    canonical = Path(canonical) if canonical else Path(__file__).resolve().parents[1] / 'mods/ra2'
    source_rules = enabled(canonical, {'Rules', 'Weapons'})
    actual_rules = enabled(mod, {'Rules', 'Weapons'})
    shared = lambda names: names
    if shared(source_rules) != shared(actual_rules):
        raise ValueError('Packaged simulation rule list differs from canonical source')
    for name in shared(source_rules):
        if not (mod / name).is_file() or (canonical / name).read_bytes() != (mod / name).read_bytes():
            raise ValueError('Packaged simulation rules differ: ' + name)
    expected, actual = animations(canonical), animations(mod)
    contract_path = canonical.parents[1] / 'packaging/network-animation-contract.json'
    identity = re.search(r'(?m)^\tCompatibility:\s*(\S+)', (canonical / 'mod.yaml').read_text())
    if identity:
        contract = json.loads(contract_path.read_text())
        if contract['animations'] != {k: list(v) for k, v in expected.items()}:
            raise ValueError('State animation contract changed: coordinate client/server compatibility and explicitly review the release contract')
        packaged_identity = re.search(r'(?m)^\tCompatibility:\s*(\S+)', (mod / 'mod.yaml').read_text())
        if not packaged_identity or packaged_identity[1] != identity[1]:
            raise ValueError('Packaged multiplayer compatibility differs from canonical source')
    if actual.keys() - expected.keys():
        raise ValueError('Packaged state animations added: ' + ', '.join(sorted(actual.keys() - expected.keys())))
    for key, timing in expected.items():
        if actual.get(key) != timing:
            raise ValueError(f'Packaged state animation timing differs: {key}: {timing} != {actual.get(key)}')
    return {'simulation_files': len(shared(source_rules)), 'state_animations': len(expected), 'status': 'PASS'}


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mod', type=Path)
    parser.add_argument('--canonical', type=Path)
    args = parser.parse_args()
    print(audit(args.mod, args.canonical))
