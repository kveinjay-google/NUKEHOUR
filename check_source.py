#!/usr/bin/env python3
"""Verify the iOS 235 release sources offline, without importing the project."""
import hashlib
import json
from pathlib import Path
import plistlib
import re
import stat
import sys
import xml.etree.ElementTree as ET

INDEX = "SOURCE-SHA256.txt"
META = "SOURCE-ORIGIN.json"
MAN = "packaging/ios/public_clean_manifest.json"
GPL = "e79e9c8a0c85d735ff98185918ec94ed7d175efc377012787aebcf3b80f0d90b"
INPUT = "1a4624b7bebb3a72cdbd5233c3e848b78391f68c126886ebc69fc5fa5a8cc076"
CORE = "fb875f0e66dee7a5bdf88e95afe89d9a89c0af6835c31d27fc6b7a270338c0a8"
NOTES = {"BUILDING.md", "BUILD-INPUTS.json", "prepare_source.py"}
HELPERS = {INDEX, META, "README.md", "check_source.py"} | NOTES
TEXT = {"", ".tsv", ".lua", ".yaml", ".ftl", ".txt", ".json", ".frag", ".vert", ".strings"}
CRITICAL = {
    "OpenRA.Mods.RA2/Content/RetailContentImporter.cs",
    "OpenRA.Mods.RA2/Content/RetailZipImport.cs",
    "OpenRA.Mods.RA2/Widgets/SovietHomeWidget.cs",
    "OpenRA.Mods.RA2/Widgets/SovietHomeButtonWidget.cs",
    "engine/OpenRA.Game/Network/LocalSavePreflight.cs",
    "engine/OpenRA.Game/Network/SaveDirectory.cs",
    "engine/OpenRA.Game/Network/GameSavePackage.cs",
    "engine/OpenRA.Game/Saves/SnapshotGraphCodec.cs",
    "engine/OpenRA.Game/Saves/SnapshotGraphReader.cs",
    "engine/OpenRA.Game/Saves/SnapshotWireCodec.cs",
    "engine/OpenRA.Mods.Common/Widgets/Logic/GameSaveBrowserLogic.cs",
    "engine/OpenRA.Mods.Common/Widgets/Logic/Ingame/IngameMenuLogic.cs",
    "engine/OpenRA.Mods.Common/Widgets/SovietFrontEnd.cs",
    "build/OpenRA.AotRegistry.Generator/Program.cs",
    "packaging/audit_save_compatibility.py", "packaging/build_ios_sdl_metal.py",
    "packaging/build_native_metal.py", "packaging/ios-native-metal.targets",
    "ios/scripts/build-platform-stubs.sh", "ios/OpenRA.iOS/native/metal-presenter.m",
    "ios/OpenRA.iOS/IosLaunchPreflight.cs", "ios/OpenRA.iOS/ViewController.cs",
}


def check(ok):
    if not ok:
        raise ValueError("invalid or incomplete source tree")


def content(path):
    st = path.lstat()
    check(stat.S_ISREG(st.st_mode) and st.st_nlink == 1 and 0 < st.st_size <= 12 * 1024 * 1024)
    data = path.read_bytes()
    check(len(data) == st.st_size and b"\0" not in data)
    data.decode("utf-8")
    return data


def index_entries(data):
    entries = {}
    folded = set()
    for line in data.decode("utf-8").splitlines():
        digest, name = line.split("  ", 1)
        check(re.fullmatch("[a-f0-9]{64}", digest) and name.casefold() not in folded)
        check(name != INDEX and re.fullmatch("[A-Za-z0-9_./-]+", name))
        check(all(p and not p.startswith(".") and not p.endswith(".") for p in name.split("/")))
        entries[name] = digest
        folded.add(name.casefold())
    check(list(entries) == sorted(entries))
    return entries


def check_tree(root, expected, allow_git=True):
    check(not root.is_symlink() and root.is_dir())
    dirs = {p.as_posix() for key in expected for p in Path(key).parents}
    seen = set()
    pending = [root]
    while pending:
        for path in pending.pop().iterdir():
            name = path.relative_to(root).as_posix()
            mode = path.lstat().st_mode
            if allow_git and name == ".git" and (stat.S_ISDIR(mode) or stat.S_ISREG(mode)):
                continue
            if stat.S_ISDIR(mode):
                check(name in dirs)
                pending.append(path)
            else:
                check(stat.S_ISREG(mode) and name in expected and name not in seen)
                check(hashlib.sha256(content(path)).hexdigest() == expected[name])
                seen.add(name)
    check(seen == expected.keys())


def check_network(root, entries):
    paths = set()
    lines = content(root / "packaging/nukehour-compatibility-inputs.txt").decode().splitlines()
    patterns = [x.strip() for x in lines if x.strip() and not x.lstrip().startswith("#")]
    for item in sorted(patterns, key=lambda x: x.startswith("!")):
        glob = item.removeprefix("!")
        check(re.fullmatch(r"[A-Za-z0-9_.*-]+(/[A-Za-z0-9_.*-]+)+", glob))
        check(all(not part.startswith(".") for part in glob.split("/")))
        hits = {p.relative_to(root).as_posix() for p in root.glob(glob) if p.is_file()}
        if item.startswith("!"):
            paths.difference_update(hits)
        else:
            check(hits and hits <= entries.keys() and not hits & paths)
            paths.update(hits)
    digest = hashlib.sha256()
    for name in sorted(paths):
        for value in (name.encode(), content(root / name)):
            digest.update(len(value).to_bytes(8, "big"))
            digest.update(value)
    check(len(paths) == 257 and digest.hexdigest() == CORE)
    check(("nukehour-core-sha256-" + CORE).encode() in content(root / "mods/ra2/mod.yaml"))
    return len(paths)


def verify_build_notes(root, entries, content, check, metadata):
    info = json.loads(content(root / "BUILD-INPUTS.json"))
    check(info["build"] == "235" and info["compiled"] is False)
    check(info["manifestSha256"] == entries["packaging/ios/public_clean_manifest.json"])
    check(metadata["reviewRevision"] == 3)
    check(metadata["generatedBuildNotes"] == {k: entries[k] for k in NOTES})
    check(info["sourcePreparation"] == "prepare_source.py")
    check(info["includesProductionConfiguration"] is False and info["fullDependencyClosureVerified"] is False)
    check(len(info["omittedInputs"]) == 9 and not set(info["omittedInputs"]) & entries.keys())
    check(len(info["projectFiles"]) == 10 and all(p in entries for p in info["projectFiles"]))
    for item in info["projectEdges"]:
        check(all(k in entries for k in item))
    check(len(info["nativeLibraries"]) == 5)
    check(len(info["sdlPatches"]) == 7 and all(k in entries for k in info["sdlPatches"]))
    check(len(info["saveBaselines"]) == 4 and all(k in entries for k in info["saveBaselines"]))
    check(len({(x["package"], x["version"]) for x in info["directPackages"]}) == 23)
    for item in info["directPackages"]:
        check(item["source"] in entries)
        xml = ET.fromstring(content(root / item["source"]))
        check(any(node.get("Include") == item["package"] and node.get("Version") == item["version"]
                  for node in xml.iter("PackageReference")))
    for k, digest in info["saveImplementationSha256"].items():
        check(k in {"engine/OpenRA.Game/Network/SaveDirectory.cs", "engine/OpenRA.Game/Network/LocalSavePreflight.cs"}
              and entries[k] == digest)
    check(len(info["saveImplementationSha256"]) == 2)
    check(info["sharedCompiler"]["sdk"] == "8.0.423" and info["sharedCompiler"]["sha256"] ==
          "36f1105f63242faceb873c7668b37cdeb0395010cc41ee9473d68fa287215ef2")
    for name in entries:
        if name.endswith((".csproj", ".props", ".targets", ".plist")):
            raw = content(root / name).lower().replace(b"_", b"")
            for prefix, suffix in ((b"development", b"team"), (b"codesign", b"key"),
                                   (b"codesign", b"provision"), (b"team", b"identifier"),
                                   (b"provisioning", b"profile")):
                check(prefix + suffix not in raw)



def verify(root, pin=None):
    check(not root.is_symlink() and root.is_dir())
    buf = content(root / INDEX)
    digest = hashlib.sha256(buf).hexdigest()
    check(pin is None or pin == digest)
    entries = index_entries(buf)
    check(len(entries) == 2566 and CRITICAL <= entries.keys())
    check_tree(root, entries | {INDEX: digest})
    network_inputs = check_network(root, entries)
    meta = json.loads(content(root / META))
    check(meta["sourceInputsSha256"] == INPUT and meta["build"] == "235")
    check(meta["scope"] == "release-source" and "published" not in meta)
    paths = meta["sourceByPath"]
    check(set(paths) == entries.keys() - HELPERS)
    check(len(paths) == 2560 and set(meta["adaptedOriginalSha256"]) <= paths.keys())
    for p in ("LICENSE", "engine/COPYING", "ios/OpenRA.iOS/licenses/NUKE-HOUR.txt",
              "ios/OpenRA.iOS/licenses/OpenRA.txt"):
        check(entries[p] == GPL)
    props = ET.fromstring(content(root / "packaging/ios-version.props"))
    check(props.findtext(".//ApplicationVersion") == "235")
    check(props.findtext(".//ApplicationDisplayVersion") == "1.0")
    plist = plistlib.loads(content(root / "ios/OpenRA.iOS/Info.plist"))
    check(plist["NukeHourRestrictedModes"] is True)
    check(plist["CFBundleIdentifier"] == "org.example.nukehour.standard")
    check(plist["CFBundleIdentifier"].encode() in content(root / "engine/OpenRA.Game/ReleaseEditionPolicy.cs"))
    project = ET.fromstring(content(root / "ios/OpenRA.iOS/OpenRA.iOS.csproj"))
    check(project.findtext(".//PublicClean") == "true")
    word = content(root / "engine/OpenRA.Mods.Common/Widgets/SovietFrontEnd.cs")
    check(b"WordBreak = 1008;" in word and b"WordSpace = 112;" in word)
    ledger = json.loads(content(root / MAN))
    check(len(ledger["files"]) == 2742 and [x["fileCount"] for x in ledger["trees"]] == [65])
    check(len({x["path"].casefold() for x in ledger["files"]}) == 2742)
    mapped = meta["runtimeTextByBundlePath"]
    texts = set()
    for row in ledger["files"]:
        check(row["public"] is True and row.get("bundle", True) is True and row["license"].strip())
        key = row["path"]
        if Path(key).suffix in TEXT:
            texts.add(key)
            check(mapped[key] in paths and entries[mapped[key]] == row["sha256"])
        else:
            check(key not in entries)
    check(texts == mapped.keys() and len(texts) == len(set(mapped.values())) == 389)
    verify_build_notes(root, entries, content, check, meta)
    return dict(status="PASS", files=len(entries) + 1, indexSha256=digest,
                scope="release-source", runtimeText=len(texts), networkInputs=network_inputs)


if __name__ == "__main__":
    try:
        check(len(sys.argv) <= 2)
        print(json.dumps(verify(Path(__file__).resolve().parent, sys.argv[1] if len(sys.argv) > 1 else None)))
    except Exception:
        print("Source verification failed.", file=sys.stderr)
        sys.exit(1)
