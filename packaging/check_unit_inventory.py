#!/usr/bin/env python3
"""Fail a build if an established buildable or any required cameo disappears."""
import json
from pathlib import Path
import sys
ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT))
from tools.production_cameos.audit_buildables import audit

def validate(report, expected, production=None):
    current = {a['actor']: a for a in report['actors']}
    missing = sorted(set(expected) - current.keys())
    broken = sorted(a['actor'] for a in report['missing'])
    changed = sorted(name for name, fields in (production or {}).items() if name in current and any(current[name].get(key) != value for key, value in fields.items()))
    if missing or broken or changed:
        raise ValueError(f"Existing unit inventory regression: missing buildables={missing}, missing HD/wide/large icons={broken}, changed production conditions={changed}")
    return len(current)

def main():
    baseline = json.loads((ROOT / 'packaging/unit_inventory_baseline.json').read_text())
    count = validate(audit(ROOT / 'mods/ra2'), baseline['actors'], baseline['production'])
    print(f"Unit inventory verified: {count} buildables, established roster and all cameo styles preserved.")
if __name__ == '__main__':
    main()
