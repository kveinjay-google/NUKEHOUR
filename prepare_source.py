#!/usr/bin/env python3
"""Verify, optionally copy unmodified release inputs and display local build commands.

This tool does not invoke a compiler, download dependencies, sign or publish.
"""
import argparse
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import shlex


def sha(data):
    return hashlib.sha256(data).hexdigest()


def verifier(root, pin):
    index = root / "SOURCE-SHA256.txt"
    script = root / "check_source.py"
    if index.is_symlink() or script.is_symlink() or not index.is_file() or not script.is_file():
        raise ValueError("Missing or redirected source verifier")
    data = index.read_bytes()
    if sha(data) != pin or sha(script.read_bytes()) + "  check_source.py" not in data.decode().splitlines():
        raise ValueError("Unexpected source index or verifier")
    spec = importlib.util.spec_from_file_location("ios_source_verifier", script)
    check = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(check)
    check.verify(root, pin)
    return check, {k: v for k, v in check.index_entries(data).items() if k not in check.HELPERS}


def prepare_copy(root, dest, expected, check):
    dest = dest.absolute()
    check.check(dest.parent.resolve(strict=True) == dest.parent and dest.name not in ("", ".", "..")
                and not dest.is_relative_to(root) and not dest.exists() and not dest.is_symlink())
    dest.mkdir(mode=0o700)
    for name, digest in expected.items():
        data = check.content(root / name)
        check.check(sha(data) == digest)
        path = dest / name
        path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
        with path.open("xb") as stream:
            os.fchmod(stream.fileno(), 0o700 if name.endswith(".sh") else 0o600)
            stream.write(data)
    check.check_tree(dest, expected, allow_git=False)


def compiler_launcher(sdk_root, info):
    host = sdk_root.resolve(strict=True) / "dotnet"
    dll = host.parent / "sdk" / info["sdk"] / "Roslyn/bincore/csc.dll"
    if not host.is_file() or not os.access(host, os.X_OK) or not dll.is_file():
        raise ValueError("Missing SDK host or compiler")
    if sha(dll.read_bytes()) != info["sha256"]:
        raise ValueError("Unexpected shared compiler")
    return '#!/bin/sh\nexec ' + shlex.join([str(host), str(dll)]) + ' "$@"\n'


def plan(run):
    app = "ios/OpenRA.iOS/OpenRA.iOS.csproj"
    shared = ["-m:1", "-nodeReuse:false", "-p:PublicClean=true", "-p:RuntimeIdentifier=ios-arm64",
              "-p:Configuration=Release", "-p:NukeHourIsolatedBuild=true",
              "-p:IntermediateOutputPath=obj/isolated/local235/build/",
              f"-p:BaseOutputPath={run}/app/", f"-p:NukeHourEngineOutputPath={run}/engine/",
              f"-p:NukeHourSharedCompilerPath={run}/shared-compiler", f"-p:NukeHourIosNativeRoot={run}/native",
              "-p:UseSharedCompilation=false", "-p:RunAnalyzers=false"]
    return [
        ["dotnet", "restore", "build/OpenRA.AotRegistry.Generator/OpenRA.AotRegistry.Generator.csproj",
         "--disable-parallel", "-m:1", "-nodeReuse:false"],
        ["dotnet", "restore", "packaging/tools/save_schema/SaveSchemaAudit.csproj",
         "--disable-parallel", "-m:1", "-nodeReuse:false"],
        ["dotnet", "restore", app, "--disable-parallel", *shared],
        ["dotnet", "build", app, "-t:Rebuild", "-p:BuildIpa=true", "--no-restore", *shared]
    ]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("index_sha256", help="Trusted release index SHA-256")
    parser.add_argument("destination", type=Path, nargs="?", help="New build workspace outside this checkout")
    parser.add_argument("--dotnet8-root", type=Path, help="Verify SDK and add a local csc wrapper in the workspace")
    args = parser.parse_args()
    if args.dotnet8_root and not args.destination:
        parser.error("--dotnet8-root requires a new workspace")
    os.umask(0o077)
    root = Path(__file__).resolve().parent
    check, expected = verifier(root, args.index_sha256)
    result = dict(files=len(expected), prepared=False, compilerPrepared=False, compiled=False)
    if args.destination:
        run = args.destination.absolute()
        check.check(run.name not in ("", ".", "..") and run.parent.resolve(strict=True) == run.parent
                    and not run.is_relative_to(root))
        info = json.loads(check.content(root / "BUILD-INPUTS.json"))
        launcher = compiler_launcher(args.dotnet8_root, info["sharedCompiler"]) if args.dotnet8_root else None
        run.mkdir(mode=0o700)
        prepare_copy(root, run / "src", expected, check)
        if launcher:
            path = run / "shared-compiler" / "csc"
            path.parent.mkdir(mode=0o700)
            with path.open("x", encoding="utf-8") as stream:
                stream.write(launcher)
                os.fchmod(stream.fileno(), 0o700)
            check.check(path.read_text() == launcher and os.access(path, os.X_OK))
            result["compilerPrepared"] = True
        result.update(prepared=True, cwd=str(run / "src"), commands=plan(run))
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
