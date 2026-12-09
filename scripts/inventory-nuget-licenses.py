#!/usr/bin/env python3
"""Identify restored NuGet packages and bundle their reviewed terms with shipped binaries."""
import argparse
import hashlib
import json
import os
import shutil
from pathlib import Path

root = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--publish", type=Path, action="append", default=[], help="Published application directory to inventory")
parser.add_argument("--notices", type=Path, help="Destination for notices for the published applications")
args = parser.parse_args()
if bool(args.publish) != bool(args.notices):
    parser.error("--publish and --notices must be supplied together")
source = root / "resources/dependency-licenses"
review = json.loads((source / "index.json").read_text())
cache = Path(os.environ.get("NUGET_PACKAGES", root / "var/nuget")).resolve()
if args.publish:
    inputs = [p for directory in args.publish for p in directory.glob("*.deps.json")]
    if any(not list(directory.glob("*.deps.json")) for directory in args.publish):
        raise SystemExit("Missing published dependency manifest")
else:
    inputs = [p for folder in ("src", "tests") for p in (root / folder).glob("*/obj/project.assets.json")]
if not inputs:
    raise SystemExit("No dependency manifests found")

def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()

def copy_text(sha, destination):
    path = source / "texts" / (sha + ".txt")
    if digest(path) != sha:
        raise SystemExit(f"Reviewed notice has changed: {path.name}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(path, destination)

packages = {}
for path in inputs:
    data = json.loads(path.read_text(encoding="utf-8-sig"))
    for identity, lib in data["libraries"].items():
        if lib["type"] != "package" or identity.lower() in packages:
            continue
        key = identity.lower()
        record = review["packages"].get(key)
        if record is None:
            raise SystemExit(f"A package version requires a license review: {identity}")
        name, version = key.split("/")
        archive = cache / name / version / f"{name}.{version}.nupkg"
        if digest(archive) != record["packageSha256"]:
            raise SystemExit(f"Package differs from reviewed source: {identity}")
        packages[key] = record
        if args.notices is None:
            continue
        if record["distribution"] == "build-only-excluded":
            for target in data["targets"].values():
                entry = target.get(identity, {})
                if any(entry.get(k) for k in ("runtime", "native", "resources", "runtimeTargets")):
                    raise SystemExit(f"Build-only package has redistributable runtime assets: {identity}")
            if any(file.name.lower().startswith(name + ".") for directory in args.publish for file in directory.rglob("*")):
                raise SystemExit(f"Excluded build task in published application: {identity}")
            continue
        folder = args.notices / name / version
        folder.mkdir(parents=True, exist_ok=True)
        for filename, sha in record["noticeTexts"].items():
            copy_text(sha, folder / filename)
        for term in record["supplementalTerms"]:
            copy_text(review["supplementalTexts"][term]["textSha256"], folder / (term + ".txt"))
        (folder / "SOURCE.txt").write_text(
            f"{identity}\n{record['copyrightOrAuthors']}\nTerms: {record['terms']}\n"
            f"Package: {review['packageSource']}{key}/{archive.name}\n"
            + ("Corresponding source: " + record["correspondingSource"] + "\n" if "correspondingSource" in record else ""),
            encoding="utf-8")
if args.notices:
    for directory in args.publish:
        if any(f.name.lower().startswith("dotnet.bundle.") for f in directory.rglob("*")):
            raise SystemExit("Published directory contains an excluded build tool")
    args.notices.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(root / "resources/zugferd/2.5.2/NOTICE.md", args.notices / "zugferd-2.5.2.md")
    for name in ("LICENSE", "NOTICE"):
        shutil.copyfile(root / name, args.notices / name)
result = json.dumps({"packages": dict(sorted(packages.items()))}, indent=2)
if args.notices:
    (args.notices / "dependency-license-inventory.json").write_text(result + "\n", encoding="utf-8")
else:
    print(result)
