#!/usr/bin/env python3
"""Check durable save identities against retained release schemas and packaged IL."""
import argparse
import fcntl
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
SCHEMA = Path("engine/OpenRA.Mods.Common/Saves/snapshot-schema-v1.json")
BASELINES = Path("packaging/save-snapshot-baselines")
HASH = re.compile(r"^[0-9a-f]{64}$")
RESOURCE_LOADERS = ["OpenRA.FieldLoader, OpenRA.Game", "OpenRA.ActorInfo, OpenRA.Game",
                    "OpenRA.Ruleset, OpenRA.Game", "OpenRA.Graphics.SequenceSet, OpenRA.Game"]


# State layout and callback identity are unchanged. The restored delegate now
# tolerates missing support-power registrations during world cleanup. This exact
# body upgrade is covered by the historical-save restore/continuation harness.
CALLBACK_BODY_UPGRADES = [{
    "kind": "callback-body", "id": "c-ee396332aca2dc28d93b74fb",
    "from": "d458db4fc0407e81048ebc44db4cba51493323d6e718a00d004cadb67c37f643",
    "to": "218e03758f7975b5725f9f2d20588c7416c3edf1503ba6a721d34560919e5ba9",
}]


# The lobby-only lock flag changes no resource fields or saved-world state.
# This exact iterator body upgrade preserves all existing resource identities.
RESOURCE_BODY_UPGRADES = [
    # WAngle.ArcTan uses the same integer tangent table and tie rule.
    # WAnglePerformanceTest checks every midpoint and signed overflow boundaries.
    {
        "kind": "resource-method-body",
        "id": "r-eb6272d6c56054833e749dd7",
        "member": "OpenRA.Game/OpenRA.WAngle::ArcTan<>(System.Private.CoreLib/System.Int32,System.Private.CoreLib/System.Int32,System.Private.CoreLib/System.Int32)OpenRA.Game/OpenRA.WAngle/Standard",
        "from": "685dbcb222e4e93a56a70702324d4f2cbf99f1e05d90e5baf10fef1015c884f3",
        "to": "cddd0a40fd8e481fe46f886b3e21e9d3d05c937258d4b6de75068ef4c95cfde0"
    },
    # Peace protection changes impact behavior only. Old saves with no peace
    # option retain identical effects and resource field bindings.
    {
        "kind": "resource-method-body",
        "id": "r-161a4ca2ab33ad0cba458872",
        "member": "OpenRA.Mods.Common/OpenRA.Mods.Common.Warheads.ChangeOwnerWarhead::DoImpact<>(OpenRA.Game/OpenRA.Traits.Target&,OpenRA.Game/OpenRA.GameRules.WarheadArgs)System.Private.CoreLib/System.Void/Standard, HasThis",
        "from": "46d3f1948ec62c2df0ae8a003e1cf3c97be8763b0b8eb1185db12895f88cc76c",
        "to": "18efaf1d6e4b75105030e4c7d5a341d9d4285bb5112855227f603a067fd1dee6"
    },
    {
        "kind": "resource-method-body",
        "id": "r-804863dd11a147d8477be5ff",
        "member": "OpenRA.Mods.RA2/OpenRA.Mods.RA2.Traits.NuclearEffectsOptionsInfo+<OpenRA-Traits-ILobbyOptions-LobbyOptions>d__2::MoveNext<>()System.Private.CoreLib/System.Boolean/Standard, HasThis",
        "from": "cd46e93bee8a877f3bb7c759337c6c3c1f01c908c864ddac68d77c56e141b02d",
        "to": "f5c4dfc940846ebb7de3883a8869825bb67c9cd081e2749ef46b599075356760"
    },
    # SpreadDamageWarhead and its radiation subclass share the same impact body.
    # The single-source lookup and array copy preserve live shape selection,
    # per-victim modifier order and independent arguments. No saved fields change.
    {
      "kind": "resource-method-body",
      "id": "r-534af110c2c1dfa22b83778c",
      "member": "OpenRA.Mods.Common/OpenRA.Mods.Common.Warheads.SpreadDamageWarhead::DoImpact<>(OpenRA.Game/OpenRA.WPos,OpenRA.Game/OpenRA.Actor,OpenRA.Game/OpenRA.GameRules.WarheadArgs)System.Private.CoreLib/System.Void/Standard, HasThis",
      "from": "e67258cbf84cbb0c6c09c41499a6a32df3e4e4269b9cf8aef9c20a5c72e86d01",
      "to": "e2c7e43a5b9a42b1c8cffd7b23d5b7b26f72d346b98793599900fcc17d426c56"
    },
    {
      "kind": "resource-method-body",
      "id": "r-fa106e63c1761ff344cad922",
      "member": "OpenRA.Mods.Common/OpenRA.Mods.Common.Warheads.SpreadDamageWarhead::DoImpact<>(OpenRA.Game/OpenRA.WPos,OpenRA.Game/OpenRA.Actor,OpenRA.Game/OpenRA.GameRules.WarheadArgs)System.Private.CoreLib/System.Void/Standard, HasThis",
      "from": "e67258cbf84cbb0c6c09c41499a6a32df3e4e4269b9cf8aef9c20a5c72e86d01",
      "to": "e2c7e43a5b9a42b1c8cffd7b23d5b7b26f72d346b98793599900fcc17d426c56"
    }
]


# Only the live hit-shape query in CreateEffectWarhead changed. Its LINQ
# captures were local to ActorTypeAtImpact, never saved callbacks. Pin both
# complete ordered method lists, including all unchanged DoImpact closures.
IMPACT_QUERY_UPGRADE = {
    "kind": "resource-method-set",
    "id": "r-e7ea02fc7eeca778a017685c",
    "from": "c82eff323be8c91bf41c1e12423bd4f5b56f3a2c54e091d987f7ad4cacaf393e",
    "to": "994a7783b01c99f73f44e47c98d9515c0a84aa341d146f327076f33fa0962fb4"
}


def method_set_hash(methods):
    encoded = json.dumps(methods, sort_keys=True, separators=(",", ":")).encode()
    return hashlib.sha256(encoded).hexdigest()


def validate_construction(record, identity):
    construction = record.get("construction")
    if (not isinstance(construction, dict)
            or set(construction) != {"methods", "fieldAttributes"}
            or any(not isinstance(construction[key], list) for key in construction)):
        raise ValueError(f"Missing resource construction fingerprint: {identity}")
    methods = set()
    for method in construction["methods"]:
        if (not isinstance(method, dict) or not isinstance(method.get("member"), str)
                or not method["member"] or method["member"] in methods
                or not isinstance(method.get("bodyHash"), str)
                or not HASH.fullmatch(method["bodyHash"])):
            raise ValueError(f"Invalid resource construction method fingerprint: {identity}")
        methods.add(method["member"])
    fields = set()
    for field in construction["fieldAttributes"]:
        if (not isinstance(field, dict) or not isinstance(field.get("member"), str)
                or not field["member"] or field["member"] in fields
                or not isinstance(field.get("attributes"), list) or not field["attributes"]):
            raise ValueError(f"Invalid resource field attributes: {identity}")
        fields.add(field["member"])
        for attribute in field["attributes"]:
            if (not isinstance(attribute, dict) or not isinstance(attribute.get("constructor"), str)
                    or not attribute["constructor"] or not isinstance(attribute.get("arguments"), list)
                    or not isinstance(attribute.get("namedArguments"), list)):
                raise ValueError(f"Invalid resource field attribute definition: {identity}")


def indexed(records, label):
    if not isinstance(records, list):
        raise ValueError(f"Invalid save schema {label}")
    result = {}
    for record in records:
        identity = record.get("id") if isinstance(record, dict) else None
        if not isinstance(identity, str) or not identity or identity in result:
            raise ValueError(f"Duplicate or missing save {label} identity")
        result[identity] = record
    return result


def validate_schema(schema):
    if (schema.get("format") != "OpenRA.TrustedSnapshotSchema"
            or schema.get("version") != 1 or schema.get("bodyHashFormat") != 1
            or schema.get("resourceKeyVersion") != 1):
        raise ValueError("Unsupported trusted save schema or resource binding version")
    types = indexed(schema.get("types"), "type")
    callbacks = indexed(schema.get("callbacks"), "callback")
    resource_types = indexed(schema.get("resourceTypes"), "resource type")
    if not types or not callbacks:
        raise ValueError("The trusted save schema is empty")
    runtime_types = set()
    for identity, record in types.items():
        runtime_type = record.get("runtimeType")
        if not isinstance(runtime_type, str) or not runtime_type or runtime_type in runtime_types:
            raise ValueError("Duplicate or missing runtime type in save schema")
        runtime_types.add(runtime_type)
        if (type(record.get("schema")) is not int or record["schema"] < 1
                or record.get("kind") not in {"object", "struct", "enum", "array", "delegate", "dictionary", "hash-set", "weak-table"}):
            raise ValueError(f"Invalid saved type layout: {identity}")
        fields = indexed(record.get("fields"), "field")
        members = set()
        for field in fields.values():
            if any(not isinstance(field.get(key), str) or not field[key]
                   for key in ("declaringType", "name", "type")):
                raise ValueError(f"Invalid saved field binding: {identity}")
            member = (field["declaringType"], field["name"])
            if member in members:
                raise ValueError(f"Duplicate saved field binding: {identity}")
            members.add(member)
    resource_runtime_types = set()
    for identity, record in resource_types.items():
        runtime_type = record.get("runtimeType")
        if not isinstance(runtime_type, str) or not runtime_type or runtime_type in resource_runtime_types:
            raise ValueError("Duplicate or missing runtime resource type in save schema")
        resource_runtime_types.add(runtime_type)
        validate_construction(record, identity)
        fields = record.get("fields")
        if not isinstance(fields, list):
            raise ValueError(f"Invalid immutable resource fields: {identity}")
        members = set()
        for field in fields:
            if not isinstance(field, dict) or any(not isinstance(field.get(key), str) or not field[key]
                                                 for key in ("declaringType", "name", "type")):
                raise ValueError(f"Invalid immutable resource field binding: {identity}")
            member = (field["declaringType"], field["name"])
            if member in members:
                raise ValueError(f"Duplicate immutable resource field binding: {identity}")
            members.add(member)
    loaders = schema.get("resourceLoading")
    if (not isinstance(loaders, list) or len(loaders) != len(RESOURCE_LOADERS)
            or any(not isinstance(entry, dict) for entry in loaders)
            or [entry.get("runtimeType") for entry in loaders] != RESOURCE_LOADERS):
        raise ValueError("The saved resource loading contract is incomplete")
    for loader in loaders:
        validate_construction(loader, loader["runtimeType"])
    for identity, record in callbacks.items():
        if not HASH.fullmatch(record.get("bodyHash", "")):
            raise ValueError(f"Saved callback has no reviewed body fingerprint: {identity}")
        if (any(not isinstance(record.get(key), str) or not record[key]
                for key in ("declaringType", "name", "returnType"))
                or type(record.get("isStatic")) is not bool
                or any(not isinstance(record.get(key), list)
                       or any(not isinstance(item, str) or not item for item in record[key])
                       for key in ("parameters", "genericArguments"))):
            raise ValueError(f"Invalid saved callback binding: {identity}")
    migrations = schema.get("migrations", [])
    if not isinstance(migrations, list):
        raise ValueError("Invalid save migrations")
    for migration in migrations:
        if migrations.count(migration) != 1:
            raise ValueError("Duplicate save migration")
        if migration == IMPACT_QUERY_UPGRADE:
            resource = resource_types.get(migration["id"])
            if not resource or method_set_hash(resource["construction"]["methods"]) != migration["to"]:
                raise ValueError("Impact query migration does not match its destination")
            continue
        if migration in RESOURCE_BODY_UPGRADES:
            resource = resource_types.get(migration["id"])
            methods = resource["construction"]["methods"] if resource else []
            if not any(method == {"member": migration["member"], "bodyHash": migration["to"]}
                       for method in methods):
                raise ValueError("Save resource migration does not match its destination")
            continue
        if migration not in CALLBACK_BODY_UPGRADES:
            raise ValueError("Save migration has no implemented and tested release audit")
        callback = callbacks.get(migration["id"])
        if callback is None or callback["bodyHash"] != migration["to"]:
            raise ValueError("Save callback migration does not match its destination")
    return types, callbacks, resource_types


def compare_schema(current, previous):
    types, callbacks, resources = validate_schema(current)
    old_types, old_callbacks, old_resources = validate_schema(previous)
    if current["resourceLoading"] != previous["resourceLoading"]:
        raise ValueError("Published resource loading changed without a verified migration")
    for identity, record in old_types.items():
        if identity not in types:
            raise ValueError(f"Published saved type removed: {identity}")
        if record != types[identity]:
            raise ValueError(f"Published saved type changed without a verified migration: {identity}")
    for identity, record in old_callbacks.items():
        if identity not in callbacks:
            raise ValueError(f"Published saved callback removed: {identity}")
        if record != callbacks[identity]:
            replacement = dict(record, bodyHash=callbacks[identity]["bodyHash"])
            migration = {"kind": "callback-body", "id": identity,
                         "from": record["bodyHash"], "to": replacement["bodyHash"]}
            if replacement != callbacks[identity] or migration not in current.get("migrations", []):
                raise ValueError(f"Published saved callback changed without a verified migration: {identity}")
    for identity, record in old_resources.items():
        replacement = json.loads(json.dumps(record))
        for migration in current.get("migrations", []):
            if migration == IMPACT_QUERY_UPGRADE and migration["id"] == identity:
                # validate_schema pinned the destination. Keep comparing all fields,
                # attributes, resource bindings and saved callbacks independently.
                if method_set_hash(replacement["construction"]["methods"]) == migration["from"]:
                    replacement["construction"]["methods"] = resources[identity]["construction"]["methods"]
                continue
            if migration not in RESOURCE_BODY_UPGRADES or migration["id"] != identity:
                continue
            for method in replacement["construction"]["methods"]:
                if method == {"member": migration["member"], "bodyHash": migration["from"]}:
                    method["bodyHash"] = migration["to"]
        if identity not in resources or replacement != resources[identity]:
            raise ValueError(f"Published resource paths changed without a verified migration: {identity}")


def check_baselines(schema, directory):
    validate_schema(schema)
    baselines = sorted(Path(directory).glob("v*.json"))
    if not baselines:
        raise ValueError("The validated save compatibility baseline is missing")
    for path in baselines:
        try:
            compare_schema(schema, json.loads(path.read_text()))
        except ValueError as error:
            raise ValueError(f"{path.name}: {error}") from error
    return {"baselines": [path.name for path in baselines],
            "types": len(schema["types"]), "callbacks": len(schema["callbacks"]),
            "resourceTypes": len(schema["resourceTypes"])}


def inspector_environment(dotnet, cache):
    # An MSBuild Exec task inherits the parent SDK's overrides. The inspector
    # has its own host and SDK, which must resolve together.
    env = {name: value for name, value in os.environ.items()
           if not name.upper().startswith(("MSBUILD", "DOTNET_MSBUILD_SDK_RESOLVER_"))}
    env.update(DOTNET_ROOT=str(dotnet.parent), DOTNET_HOST_PATH=str(dotnet),
               DOTNET_PROCESSOR_COUNT="1", DOTNET_CLI_HOME=str(cache / "dotnet"),
               DOTNET_SKIP_FIRST_TIME_EXPERIENCE="1", DOTNET_CLI_TELEMETRY_OPTOUT="1",
               DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE="true")
    return env


def read_packaged_schema(managed, root):
    root = Path(root).resolve()
    tool = root / "packaging/tools/save_schema"
    sources = sorted(tool.glob("*.cs")) + sorted(tool.glob("*.csproj"))
    sources.append(root / "engine/OpenRA.Mods.Common/Saves/SnapshotResourceFields.cs")
    digest = hashlib.sha256()
    for source in sources:
        digest.update(source.name.encode())
        digest.update(source.read_bytes())
    cache = root / ".local-build/save-schema-audit" / digest.hexdigest()[:20]
    cache.mkdir(parents=True, exist_ok=True)
    dotnet = Path(os.environ.get("DOTNET_ROOT", Path.home() / ".dotnet")) / "dotnet"
    executable = cache / "bin/SaveSchemaAudit.dll"
    env = inspector_environment(dotnet, cache)
    temporary = cache / "tmp"
    temporary.mkdir(exist_ok=True)
    if " " in str(temporary):
        raise ValueError("Use a source path without spaces for the .NET save inspector")
    env.update(TMPDIR=str(temporary), TMP=str(temporary), TEMP=str(temporary))
    with (cache / "build.lock").open("w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        if not executable.exists():
            command = [str(dotnet), "build", str(tool / "SaveSchemaAudit.csproj"), "-c", "Release",
                       "-m:1", "-nodeReuse:false", "-p:UseSharedCompilation=false",
                       "-p:BaseIntermediateOutputPath=" + str(cache / "obj") + "/",
                       "-p:OutputPath=" + str(cache / "bin") + "/"]
            with (cache / "build.log").open("w") as log:
                result = subprocess.run(command, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=120)
            if result.returncode:
                raise ValueError(f"Save assembly inspector failed to build; see {cache / 'build.log'}")
    requirements = subprocess.run([str(dotnet), str(executable), str(Path(managed).resolve()), "--runtime"],
                                  env=env, capture_output=True, text=True, timeout=30)
    if requirements.returncode:
        raise ValueError("Packaged runtime inspection failed: " + requirements.stderr.strip()[-4000:])
    major = json.loads(requirements.stdout)["major"]
    runtime, framework = find_inspector_runtime(major, dotnet, root, env)
    result = subprocess.run([str(runtime), "exec", "--fx-version", framework,
                             str(executable), str(Path(managed).resolve())],
                            env=env, capture_output=True, text=True, timeout=120)
    if result.returncode:
        raise ValueError("Packaged save schema inspection failed: " + result.stderr.strip()[-4000:])
    return json.loads(result.stdout)


def find_inspector_runtime(major, default, root, env):
    candidates = [default]
    for variable in ("IOS_DOTNET_ROOT", "DOTNET_ROOT"):
        if os.environ.get(variable):
            candidates.append(Path(os.environ[variable]) / "dotnet")
    if shutil.which("dotnet"):
        candidates.append(Path(shutil.which("dotnet")))
    for candidate in dict.fromkeys(candidates):
        if not candidate.is_file():
            continue
        installed = subprocess.run([str(candidate), "--list-runtimes"], env=env,
                                   capture_output=True, text=True, timeout=20)
        versions = re.findall(rf"^Microsoft\.NETCore\.App ({major}\.\d+\.\d+) ",
                              installed.stdout, re.MULTILINE)
        if installed.returncode == 0 and versions:
            # The inspector is built for .NET 8, while iOS packaging uses .NET 10.
            env["DOTNET_ROLL_FORWARD"] = "Major"
            env["DOTNET_ROOT"] = str(candidate.parent)
            return candidate, max(versions, key=lambda value: tuple(map(int, value.split("."))))
    raise ValueError(f"No installed .NET {major} runtime can inspect these packaged assemblies")


def audit(managed, root=ROOT):
    root = Path(root).resolve()
    schema = json.loads((root / SCHEMA).read_text())
    report = check_baselines(schema, root / BASELINES)
    packaged = read_packaged_schema(managed, root)
    if packaged != schema:
        raise ValueError("Packaged save schema differs from the verified shared source")
    return dict(report, status="PASS", managed=str(Path(managed).resolve()))


def audit_apk(apk, temporary_parent, root=ROOT):
    from packaging.android_assemblies import read_assemblies

    # The schema references third-party types as well as engine types. Inspect
    # the bounded package dependency set, so no dependency comes from a stale build.
    assemblies = read_assemblies(apk)
    required = {"OpenRA.Game", "OpenRA.Mods.Common", "OpenRA.Mods.Cnc", "OpenRA.Mods.RA2"}
    if not required.issubset(assemblies):
        raise ValueError("The packaged save engine is incomplete")
    with tempfile.TemporaryDirectory(dir=temporary_parent, prefix="save-assembly-audit-") as temporary:
        managed = Path(temporary)
        for name, data in assemblies.items():
            (managed / (name + ".dll")).write_bytes(data)
        result = audit(managed, root)
    result.pop("managed")
    return dict(result, apk=str(Path(apk).resolve()), assemblies=sorted(assemblies))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("managed", type=Path)
    parser.add_argument("--source-root", type=Path, default=ROOT)
    args = parser.parse_args()
    print(json.dumps(audit(args.managed, args.source_root), ensure_ascii=False))
