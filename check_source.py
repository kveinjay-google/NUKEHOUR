#!/usr/bin/env python3
"""Verify this source snapshot before restoring any non-code dependencies."""
import hashlib
import json
from pathlib import Path
import plistlib
import re
import sys
import xml.etree.ElementTree as ET


def check(condition):
    if not condition:
        raise ValueError("verification failed")


def verify(root):
    index = "SOURCE-SHA256.txt"
    meta = "SOURCE-ORIGIN.json"
    expected = {}
    for row in (root / index).read_text(encoding="utf-8").splitlines():
        digest, name = row.split("  ", 1)
        check(re.fullmatch("[0-9a-f]{64}", digest) and name not in expected)
        check(re.fullmatch("[A-Za-z0-9_./-]+", name) and
              all(part and not part.startswith(".") for part in name.split("/")))
        expected[name] = digest
    files = {}
    for path in root.rglob("*"):
        name = path.relative_to(root).as_posix()
        if name.split("/")[0] == ".git":
            continue
        check(not path.is_symlink())
        if path.is_dir() or name == index:
            continue
        check(path.is_file() and name in expected)
        data = path.read_bytes()
        check(b"\0" not in data and hashlib.sha256(data).hexdigest() == expected[name])
        data.decode("utf-8")
        files[name] = expected[name]
    check(files == expected)
    info = json.loads((root / meta).read_bytes())
    inputs = info["sourceByPath"]
    check(set(inputs) == files.keys() - {meta, "check_source.py", "README.md"})
    check(len(inputs) == info["counts"]["sourceInputs"])
    check(set(info["adaptedOriginalSha256"]) <= inputs.keys())
    for name in ("LICENSE", "engine/COPYING", "ios/OpenRA.iOS/licenses/OpenRA.txt",
                 "ios/OpenRA.iOS/licenses/NUKE-HOUR.txt"):
        check(files[name] == "e79e9c8a0c85d735ff98185918ec94ed7d175efc377012787aebcf3b80f0d90b")
    version = ET.parse(root / "packaging/ios-version.props")
    check(version.findtext(".//ApplicationVersion") == "232")
    check(version.findtext(".//ApplicationDisplayVersion") == "1.0")
    plist = plistlib.loads((root / "ios/OpenRA.iOS/Info.plist").read_bytes())
    check(plist["NukeHourRestrictedModes"] is True)
    check(plist["CFBundleIdentifier"] == "org.example.nukehour.standard")
    check(plist["CFBundleIdentifier"] in (root / "engine/OpenRA.Game/ReleaseEditionPolicy.cs").read_text())
    ledger = json.loads((root / "packaging/ios/public_clean_manifest.json").read_bytes())
    hashes = set(files.values())
    text = 0
    for row in ledger["files"]:
        check(row["public"] is True and row.get("bundle", True) is True and row["license"])
        if Path(row["path"]).suffix in {"", ".tsv", ".lua", ".yaml", ".ftl", ".txt",
                                        ".json", ".frag", ".vert", ".strings"}:
            check(row["sha256"] in hashes)
            text += 1
    check(text == 389 and len(ledger["files"]) == 2731)
    return {"verifiedFiles": len(files), "runtimeText": text, "status": "PASS"}


if __name__ == "__main__":
    try:
        print(json.dumps(verify(Path(__file__).resolve().parent)))
    except Exception:
        print("Source snapshot verification failed.", file=sys.stderr)
        sys.exit(1)
