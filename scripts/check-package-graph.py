"""Enforce the reviewed NuGet graph on actual packages for each supported TFM."""
import argparse
from graphlib import TopologicalSorter
from hashlib import sha256
import json
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZipFile


def require(condition, message):
    if not condition:
        raise SystemExit(message)


def check(folder, version, baseline):
    policy = json.loads(Path("resources/compatibility/packages.json").read_text())
    packages = policy["packages"]
    if not baseline:
        packages.update(policy.get("additions", {}))
    expected = {f"{name}.{version}.nupkg" for name in packages}
    actual = {file.name for file in folder.glob("*.nupkg")}
    require(actual == expected, f"Unexpected package inventory delta {actual ^ expected}")
    graph = TopologicalSorter()
    for name, spec in packages.items():
        path = folder / f"{name}.{version}.nupkg"
        if baseline:
            require(version == policy["baseline"] and sha256(path.read_bytes()).hexdigest() == spec["sha256"],
                    f"Untrusted baseline for {name}")
        with ZipFile(path) as archive:
            manifest, = (item for item in archive.namelist() if item.endswith(".nuspec"))
            metadata = ElementTree.fromstring(archive.read(manifest)).find("{*}metadata")
        require(metadata.findtext("{*}id") == name and metadata.findtext("{*}version") == version,
                f"Incorrect identity for {name}")
        groups = metadata.findall("{*}dependencies/{*}group")
        require(sorted(g.attrib["targetFramework"] for g in groups) == ["net10.0", "net11.0"],
                f"Unexpected framework groups for {name}")
        dependencies = spec["dependencies"]
        internal = [key for key, value in dependencies.items() if value == "self"]
        require(set(internal) <= packages.keys(), f"Unknown module dependency for {name}")
        graph.add(name, *internal)
        wanted = sorted((key, version if value == "self" else value) for key, value in dependencies.items())
        for group in groups:
            found = sorted((dep.attrib["id"], dep.attrib["version"]) for dep in group)
            require(found == wanted, f"{name} {group.attrib}: expected {wanted}, got {found}")
    print("Dependency order:", *graph.static_order())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("version")
    parser.add_argument("--baseline", action="store_true")
    check(**vars(parser.parse_args()))
