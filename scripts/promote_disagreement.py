"""Promote only an explicitly reviewed synthetic reduction after agreement is restored."""
import argparse
import hashlib
import json
from pathlib import Path

from replay_disagreement import identity, observation

CORPUS = Path(__file__).resolve().parents[1] / "tests/Conformance/differential"


def promote(data, manifest, reviewed, observe, target):
    digest = hashlib.sha256(data).hexdigest()
    if not reviewed or digest != reviewed or digest != manifest["reducedSha256"] or not manifest["expected"]:
        raise ValueError("A reviewed synthetic reproducer and recorded discrepancy are required")
    if observe(data) is not None or observe(data) is not None:
        raise ValueError("Both comparisons must agree after the fix")
    path = target / f"reduced-{digest}.xml"
    if path.exists():
        if path.read_bytes() != data:
            raise ValueError("Existing reproducer changed")
        return path
    with path.open("xb") as output:
        output.write(data)
    return path


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("jar", "config", "directory"):
        parser.add_argument(name, type=Path)
    parser.add_argument("--reviewed-redistributable-synthetic-sha256", required=True)
    args = parser.parse_args()
    manifest = json.loads((args.directory / "replay.json").read_text())
    if identity(args.jar, args.config) != manifest["identities"]:
        raise SystemExit("Replay identity mismatch")
    print(promote((args.directory / "reduced.xml").read_bytes(), manifest,
                  args.reviewed_redistributable_synthetic_sha256,
                  lambda data: observation(data, 120, args.jar, args.config, args.directory), CORPUS))
