"""Re-run the same pinned KoSIT/native comparison on a single input."""
from pathlib import Path
import hashlib
import json
import subprocess
import sys
import tempfile

from reduce_disagreement import reduce, save, signature

COMPARATOR = Path(__file__).with_name("compare-kosit.py")


def observation(data, seconds, jar, config, root):
    with tempfile.TemporaryDirectory(dir=root) as work:
        source = Path(work) / "probe.xml"
        source.write_bytes(data)
        run = subprocess.run([sys.executable, str(COMPARATOR), str(jar), str(config), work, "--single", str(source)],
                             stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=seconds)
        report = Path(work) / "comparison.json"
        if run.returncode not in (0, 1) or not report.is_file():
            raise ValueError("Comparison execution failed")
        row, = json.loads(report.read_text())
        if row.get("error"):
            raise ValueError("Technical error during replay")
        return signature(row)


def identity(jar, config):
    return {f.name: hashlib.sha256(f.read_bytes()).hexdigest()
            for f in [jar, config / "scenarios.xml", config / "manifest.json"]}


def minimize_first(rows, paths, jar, config, out):
    for row, path in zip(rows, paths, strict=True):
        expected = signature(row)
        if expected is None:
            continue
        data = path.read_bytes()
        if hashlib.sha256(data).hexdigest() != row["sha256"]:
            raise ValueError("Input changed before reduction")
        identities = identity(jar, config)
        observe = lambda xml, remaining: observation(xml, remaining, jar, config, out)
        reduced, attempts = reduce(data, expected, observe)
        if identity(jar, config) != identities:
            raise ValueError("Rules changed during reduction")
        save(out / "reductions", data, reduced, expected, attempts, identities,
             "python3 scripts/replay_disagreement.py JAR CONFIG REPLAY_DIRECTORY")
        return


if __name__ == "__main__":
    jar, config, directory = map(Path, sys.argv[1:])
    manifest = json.loads((directory / "replay.json").read_text())
    data = (directory / "reduced.xml").read_bytes()
    if identity(jar, config) != manifest["identities"] or hashlib.sha256(data).hexdigest() != manifest["reducedSha256"]:
        raise SystemExit("Replay identity mismatch")
    actual = observation(data, 120, jar, config, directory)
    if json.loads(json.dumps(actual)) != manifest["expected"]:
        raise SystemExit("Disagreement changed or was resolved")
    print("Reproduced recorded disagreement")
