#!/usr/bin/env python3
"""Inventory the 46 existing Frontier binaries and 186 Japanese renewal assets.

Run after reviewing the model and sprite generators. Default mode checks the
checkout against asset-ledger.json. --write rewrites only that independent
ledger and reports its SHA-256 for review in public_bundle_audit.py. Neither
mode edits a release manifest or grants a new public path automatically.
"""
from __future__ import annotations

import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import struct

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
SCOPE = "mods/ra2/uibits/frontiers"
LEDGER = HERE / "asset-ledger.json"
GROUPS = {
    "buildings": ("vn-barracks", "vn-power", "vn-yard", "vn-refinery", "vn-relay", "in-solar", "mn-clinic", "tr-works"),
    "infantry": ("vn-pathfinder", "in-medic", "mn-rider", "tr-warden", "jp-runner", "jp-fitter"),
    "vehicles": ("vn-river", "in-recovery", "mn-supply", "tr-survey", "jp-sidecar", "jp-transit"),
}
JAPAN = ("jp-sidecar", "jp-transit", "jp-runner", "jp-fitter")
PERIOD = "packaging/eastasia/period"
JAPAN_CARDS = {f"uibits/{group}/{actor}.png" for actor in JAPAN
               for group in ("eastasia/icons", "eastasia/zh", "production-cameos-en")}
VIETNAM = {"vn-barracks", "vn-power", "vn-yard", "vn-refinery"}
SOURCES = {
    "buildings": ("building", ("bake.py",), "Calibrated voxel shells, animated indexed sprites"),
    "infantry": ("troop", ("bake.py", "rig.py"), "Articulated voxel rigs, animated indexed sprites"),
    "vehicles": ("vehicle", ("vehicles.py", "native.py"), "Native authored voxel surfaces, RA2 normals"),
}
LICENSE = "GPL-3.0-only / NUKE HOUR project-original artwork"
EXPECTED = {
    f"{SCOPE}/{group}/{actor}.{suffix}": group
    for group, actors in GROUPS.items()
    for actor in actors
    for suffix in (("vxl", "hva", "pal") if group == "vehicles" else ("shp", "pal"))
}

# Deliberately closed list. Do not infer approval from the generated directory,
# a manifest, the presence of a rules file or an actor-name prefix.
RENEW = "packaging/eastasia/renew"
RENEW_SPRITES = {
    "buildings": ("jp-garobo", "jp-gaorep", "jp-gawall", "jp-atesla", "jp-gagap", "jp-gaspysat",
                  "jp-clinic", "jp-lookout", "jp-dynamo", "jp-outpost", "jp-dojo", "jp-depot"),
    "infantry": ("jp-medic", "jp-snipe", "jp-jumpjet", "jp-ghost", "jp-spy",
                 "jp-warden", "jp-trail", "jp-sapper", "jp-signal", "jp-marine"),
}
# Each key owns a palette. Only explicitly named parts carry a VXL/HVA pair.
RENEW_VOXELS = {
    "jp-robo": ("jp-robo", "jp-robo-turret"),
    "jp-bfrt": ("jp-bfrt",),
    "jp-mgtk": ("jp-mgtk",),
    "jp-tankette": ("jp-tankette",),
    "jp-scout": ("jp-scout", "jp-scout-fan"),
    "jp-courier": ("jp-courier", "jp-courier-fan"),
    "jp-asw": ("jp-asw",),
    "jp-hornet": ("jp-hornet",),
    "jp-ambulance": ("jp-ambulance",),
    "jp-tender": ("jp-tender", "jp-tender-turret"),
    "jp-hauler": ("jp-hauler", "jp-hauler-unload"),
    "jp-cutter": ("jp-cutter",),
    "jp-dlph": ("jp-dlph",),
    "jp-nasam": ("jp-nasam-turret",),
    "jp-gtgcan": ("jp-gtgcan-turret", "jp-gtgcan-barrel"),
}
COASTAL_AIR = ("jp-kite", "jp-crane", "jp-ibis", "jp-heron", "jp-hibari", "jp-petrel")
COASTAL_SEA = ("jp-skiff", "jp-barge", "jp-tug", "jp-hosp", "jp-beacon", "jp-ferry", "jp-survey")
COASTAL_FANS = {actor + "-fan" for actor in COASTAL_AIR}
TWIN_FANS = {"jp-crane-fan", "jp-ibis-fan"}
RENEW_VOXELS.update({actor: (actor, actor + "-fan") for actor in COASTAL_AIR})
RENEW_VOXELS.update({actor: (actor,) for actor in COASTAL_SEA})
LAND_CREW = ("jp-kasumi", "jp-sora", "jp-oni", "jp-hata")
LAND_HULLS = ("jp-isuzu", "jp-raicho", "jp-kame", "jp-yama", "jp-hotaru", "jp-nami")
LAND_ROTATING = {"jp-raicho", "jp-kame", "jp-yama", "jp-hotaru"}
RENEW_SPRITES["infantry"] += LAND_CREW
RENEW_VOXELS.update({name: (name, name + "-top") if name in LAND_ROTATING else (name,)
                     for name in LAND_HULLS})
RENEW_PARTS = {part: owner for owner, parts in RENEW_VOXELS.items() for part in parts}
RENEW_FILES = {
    f"{SCOPE}/{group}/{actor}.{ext}": group
    for group, actors in RENEW_SPRITES.items() for actor in actors for ext in ("shp", "pal")
}
RENEW_FILES.update({f"{SCOPE}/vehicles/{actor}.pal": "vehicles" for actor in RENEW_VOXELS})
RENEW_FILES.update({f"{SCOPE}/vehicles/{part}.{ext}": "vehicles"
                    for part in RENEW_PARTS for ext in ("vxl", "hva")})
EXPECTED.update(RENEW_FILES)
RENEW_KEYS = {"buildings": "japan-buildings", "infantry": "japan-people", "vehicles": "japan-motors"}


def protected(name: str) -> bool:
    """Other Frontier interface PNGs are handled by their own public manifests."""
    name = name.casefold()
    if not name.startswith(SCOPE + "/"):
        return False
    return (name[len(SCOPE)+1:].split("/", 1)[0] in GROUPS or
            name.endswith((".vxl", ".hva", ".shp", ".pal")))


def _identity(group: str) -> dict:
    return {"public": True, "bundle": True, "category": "project-original",
            "license": LICENSE, "origin": f"authored-frontiers-{group}"}


def _check_binary(path: Path, data: bytes) -> None:
    # Four of the new part names exceed the 15-byte channel plus terminator.
    # Narrow the convention to the explicit VXL/HVA pairs; older assets keep
    # the full exact-name check.
    channel = path.stem.encode("ascii")
    if path.stem in RENEW_PARTS:
        channel = channel[:15]
    channels = (channel, channel + b"2") if path.stem in TWIN_FANS else (channel,)
    sections = len(channels)
    if path.suffix == ".pal":
        valid = len(data) == 768 and max(data) <= 63
    elif path.suffix == ".shp":
        magic, w, h, n = struct.unpack_from("<4H", data)
        valid = magic == 0 and 0 < w <= 512 and 0 < h <= 512 and 0 < n <= 4096 and len(data) > 8+24*n
    elif path.suffix == ".hva":
        frames = 8 if path.stem in COASTAL_FANS | {"jp-scout-fan", "jp-courier-fan"} else 1
        valid = (len(data) == 24 + (16 + 48 * frames) * sections
                 and struct.unpack_from("<2I", data, 16) == (frames, sections)
                 and all(data[24 + 16*i:40 + 16*i].rstrip(b"\0") == name
                         for i, name in enumerate(channels)))
    else:
        header = 802 + 120 * sections
        valid = (data[:16] == b"Voxel Animation\0" and len(data) > header
                 and struct.unpack_from("<4I", data, 16) == (1, sections, sections, len(data) - header)
                 and all(data[802 + 28*i:818 + 28*i].rstrip(b"\0") == name
                         and data[-92 * (sections - 1 - i) - 1] == 4
                         for i, name in enumerate(channels)))
    if not valid:
        raise ValueError(f"Invalid generated asset: {path.name}")


def _source(stem: str, group: str) -> str:
    if group == "infantry" and stem in LAND_CREW:
        return "japan-landpeople"
    if group == "vehicles" and RENEW_PARTS.get(stem) in LAND_HULLS:
        return "japan-landvox"
    if group == "vehicles" and stem in (*COASTAL_AIR, *COASTAL_SEA, *COASTAL_FANS):
        return "japan-seavox"
    if (stem in RENEW_SPRITES.get(group, ())
            or (group == "vehicles" and (stem in RENEW_VOXELS or stem in RENEW_PARTS))):
        return RENEW_KEYS[group]
    if stem in JAPAN:
        return "japan-period"
    return "vietnam" if stem in VIETNAM else group


def _checked_input(relative):
    path = ROOT / relative
    if path.resolve(strict=True) != path or not path.is_file() or path.stat().st_size > 4*1024*1024:
        raise ValueError(f"Invalid Japan artwork input: {relative}")
    return path.read_bytes()


def _japan_source(read=_checked_input):
    """Private generator evidence and cut positions, no bundled source sheet."""
    ref = PERIOD + "/source.json"
    raw = read(ref)
    spec = json.loads(raw)
    if (not all(isinstance(spec.get(k), str) and spec[k].strip() for k in ("sheet", "credit", "prompt"))
            or not re.fullmatch(r"[0-9a-f]{64}", spec["sha256"])
            or set(spec["outputs"]) != JAPAN_CARDS):
        raise ValueError("Invalid Japan period art provenance")
    for name, item in spec["outputs"].items():
        if (not item.get("rect") or not re.fullmatch(r"[0-9a-f]{64}", item["sha256"])
                or item["sha256"] == spec["sha256"]
                or sha256(read("mods/ra2/" + name)).hexdigest() != item["sha256"]):
            raise ValueError(f"Unverified Japan production card: {name}")
    generators = (PERIOD + "/transport.py", PERIOD + "/crew.py", PERIOD + "/cards.py",
                  "packaging/frontiers/vehicles/native.py", "packaging/frontiers/vehicles/vehicles.py",
                  "packaging/frontiers/infantry/bake.py", "packaging/frontiers/infantry/rig.py")
    return {
        "sheet": spec["sheet"], "sha256": spec["sha256"], "reference": ref,
        "referenceSha256": sha256(raw).hexdigest(), "credit": spec["credit"],
        "transform": "Original native vehicle voxels and articulated infantry. Sheet supplies infantry swatches and localized production portraits.",
        "generators": {name: sha256(read(name)).hexdigest() for name in generators},
    }

def _renew_sources(period, read=_checked_input):
    """Keep source sheets private, record each input and generator by hash."""
    ref = RENEW + "/buildings.json"
    raw = read(ref)
    sheets = json.loads(raw).get("sheets")
    if (not isinstance(sheets, list) or not sheets
            or not all(isinstance(row, dict) and isinstance(row.get("file"), str)
                       and row["file"].strip() and isinstance(row.get("sha256"), str)
                       and re.fullmatch(r"[0-9a-f]{64}", row["sha256"]) for row in sheets)
            or len({row["file"] for row in sheets}) != len(sheets)):
        raise ValueError("Invalid Japan building design sheets")

    portrait_ref = RENEW + "/land-cards.json"
    portraits = read(portrait_ref)
    art = json.loads(portraits)
    if len(art.get("sheets", [])) != 1:
        raise ValueError("Missing Japanese character sheet")
    sheet = art["sheets"][0]
    slots = sheet.get("items", [])
    if (not re.fullmatch(r"[0-9a-f]{64}", sheet.get("sha256", "")) or
            not sheet.get("prompt") or not sheet.get("original") or not art.get("credit") or
            [slot.get("actor") for slot in slots] != list(LAND_CREW + LAND_HULLS) or
            [slot.get("cell") for slot in slots] != list(range(10))):
        raise ValueError("Unexpected Japanese character sheet")

    def generators(*paths):
        return {name: sha256(read(name)).hexdigest() for name in paths}

    return {
        "japan-buildings": {
            "reference": ref, "referenceSha256": sha256(raw).hexdigest(),
            "sheets": [{"file": item["file"], "sha256": item["sha256"]} for item in sheets],
            "transform": "Japanese building designs, animated indexed sprites and projected shadows.",
            "generators": generators(RENEW + "/buildings.py", "packaging/frontiers/buildings/bake.py"),
        },
        "japan-people": {
            "reference": period["reference"], "referenceSha256": period["referenceSha256"],
            "sheet": period["sheet"], "sha256": period["sha256"],
            "transform": "Articulated original voxel figures. Period portrait sheet supplies fabric swatches.",
            "generators": generators(RENEW + "/people.py", PERIOD + "/crew.py",
                                     "packaging/frontiers/infantry/bake.py",
                                     "packaging/frontiers/infantry/rig.py"),
        },
        "japan-landpeople": {
            "reference": portrait_ref, "referenceSha256": sha256(portraits).hexdigest(),
            "sheet": sheet["original"], "sha256": sheet["sha256"], "credit": art["credit"],
            "transform": "Articulated voxel characters with material swatches from the four portraits.",
            "generators": generators(RENEW + "/landpeople.py", RENEW + "/people.py",
                                     PERIOD + "/crew.py", "packaging/frontiers/infantry/bake.py",
                                     "packaging/frontiers/infantry/rig.py"),
        },
        "japan-landvox": {
            "reference": RENEW + "/landvox.py",
            "transform": "Direct voxel construction, separate moving components and player palettes.",
            "generators": generators(RENEW + "/landvox.py", RENEW + "/motors.py",
                                     "packaging/frontiers/vehicles/native.py",
                                     "packaging/frontiers/vehicles/vehicles.py"),
        },
        "japan-seavox": {
            "reference": RENEW + "/seavox.py",
            "transform": "Original Japanese coastal service voxels with team palettes and articulated rotors.",
            "generators": generators(RENEW + "/seavox.py", RENEW + "/motors.py",
                                     "packaging/frontiers/vehicles/native.py",
                                     "packaging/frontiers/vehicles/vehicles.py"),
        },
        "japan-motors": {
            "reference": RENEW + "/motors.py",
            "transform": "Native procedural voxel geometry, palette and motion. No imported model or image.",
            "generators": generators(RENEW + "/motors.py", "packaging/frontiers/vehicles/native.py",
                                     "packaging/frontiers/vehicles/vehicles.py"),
        },
    }


def inventory() -> dict:
    folder = ROOT / SCOPE
    if folder.resolve(strict=True) != folder:
        raise ValueError("Linked model root")
    names = set()
    for path in folder.rglob("*"):
        name = path.relative_to(ROOT).as_posix()
        if not protected(name):
            continue
        if path.is_symlink() or path.resolve() != path:
            raise ValueError(f"Linked model: {name}")
        if not path.is_dir():
            names.add(name)
    if names != EXPECTED.keys():
        raise ValueError(f"Missing or unexpected models: {sorted(names ^ EXPECTED.keys())}")
    inputs = json.loads((HERE / "art-sources.json").read_text(encoding="utf-8"))["inputs"]
    sources = {}
    for group, (key, scripts, procedure) in SOURCES.items():
        sheet = inputs[key]
        if not re.fullmatch(r"[0-9a-f]{64}", sheet["sha256"]):
            raise ValueError(f"No original design hash: {group}")
        sources[group] = {
            "sheet": sheet["file"], "sha256": sheet["sha256"],
            "reference": f"packaging/frontiers/art-sources.json#inputs/{key}",
            "transform": procedure,
            "generators": {f"packaging/frontiers/{group}/{name}":
                           sha256((HERE / group / name).read_bytes()).hexdigest()
                           for name in scripts},
        }
    vietnam = json.loads((HERE / "buildings/vietnam-source.json").read_text(encoding="utf-8"))
    if (set(vietnam["quadrants"]) != VIETNAM or len(vietnam["quadrants"]) != 4 or
            not re.fullmatch(r"[0-9a-f]{64}", vietnam["sha256"])):
        raise ValueError("Invalid Vietnam building design sheet")
    sources["vietnam"] = {
        "sheet": vietnam["sheet"], "sha256": vietnam["sha256"],
        "reference": "packaging/frontiers/buildings/vietnam-source.json",
        "transform": "Vietnam building voxel shells, indexed animation and projected shadows",
        "generators": {f"packaging/frontiers/buildings/{name}":
                       sha256((HERE / "buildings" / name).read_bytes()).hexdigest()
                       for name in ("bake.py", "vietnam.py")},
    }
    sources["japan-period"] = _japan_source()
    sources.update(_renew_sources(sources["japan-period"]))
    files = []
    for name, group in sorted(EXPECTED.items()):
        path = ROOT / name
        if path.stat().st_size > 16*1024*1024:
            raise ValueError(f"Oversized actor file: {name}")
        data = path.read_bytes()
        _check_binary(path, data)
        if path.suffix == ".vxl" and path.stem in RENEW_PARTS:
            palette = path.parent / (RENEW_PARTS[path.stem] + ".pal")
            if data[34:802] != palette.read_bytes():
                raise ValueError(f"Unmatched Japan voxel palette: {name}")
        source = _source(path.stem, group)
        files.append({"path": name, "size": len(data), "sha256": sha256(data).hexdigest(),
                      **_identity(group), "provenance": f"packaging/frontiers/asset-ledger.json#sources/{source}"})
    return {"schemaVersion": 1, "scope": SCOPE,
            "credit": "NUKE HOUR contributors. Original Frontier concepts generated with OpenAI ImageGen.",
            "sources": sources, "files": files}


def reviewed(ledger: Path, approved_sha256: str) -> dict[str, dict]:
    """Only repository metadata is trusted, never a ledger inside a bundle."""
    if ledger.resolve(strict=True) != ledger or ledger.stat().st_size > 128*1024:
        raise ValueError("Linked or oversized Frontier ledger")
    data = ledger.read_bytes()
    if sha256(data).hexdigest() != approved_sha256:
        raise ValueError("Frontier provenance differs from the reviewed export")
    doc = json.loads(data)
    if (doc.get("schemaVersion") != 1 or doc.get("scope") != SCOPE or
            set(doc["sources"]) != set(GROUPS) | {
                "vietnam", "japan-period", "japan-seavox", "japan-landpeople", "japan-landvox"
            } | set(RENEW_KEYS.values()) or
            len(doc["files"]) != len(EXPECTED)):
        raise ValueError("Invalid Frontier ledger")
    entries = {}
    for row in doc["files"]:
        name = row["path"]
        if (name not in EXPECTED or name in entries or row.get("public") is not True
                or row.get("bundle") is not True or type(row["size"]) is not int
                or not 0 < row["size"] <= 16*1024*1024
                or not re.fullmatch(r"[0-9a-f]{64}", row["sha256"])
                or not _identity(EXPECTED[name]).items() <= row.items()):
            raise ValueError("Invalid Frontier provenance record")
        source = _source(Path(name).stem, EXPECTED[name])
        if row.get("provenance") != f"packaging/frontiers/asset-ledger.json#sources/{source}":
            raise ValueError("Unmatched asset provenance")
        entries[name] = row
    return entries


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--write", action="store_true", help="refresh the independent model ledger")
    args = cli.parse_args()
    content = (json.dumps(inventory(), ensure_ascii=False, indent=2) + "\n").encode("utf-8")
    if LEDGER.is_symlink():
        raise ValueError("Linked ledger")
    if args.write:
        LEDGER.write_bytes(content)
    elif content != LEDGER.read_bytes():
        raise ValueError("Frontier generator, source or binary has changed since review")
    digest = sha256(content).hexdigest()
    print(f"Checked {len(reviewed(LEDGER, digest))} files")
    print(f'FRONTIER_LEDGER_SHA256 = "{digest}"')


if __name__ == "__main__":
    main()
