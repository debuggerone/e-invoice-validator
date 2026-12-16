"""Compare rule identities, not aggregate counts, against a pinned release."""
from collections import Counter
import hashlib
import json
from pathlib import Path
import sys

BASELINE = Path(__file__).with_name("release-1.1-evidence.json")
SOURCE_SHA256 = "c389636a9c7664301bbbdf1c8a14c64630619af926b9007362da18a8bebd407d"
STATUS = {"verified": "direct", "replay_matched": "indirect", "unresolved": "untested",
          "unsupported": "untested", "unreachable": "unreachable", "not_applicable": "not_applicable"}


def index(matrix):
    rows = {}
    seeds = set()
    for profile in matrix["profiles"]:
        key = tuple(profile[k] for k in ("standard", "syntax", "profile", "document_identifier"))
        for rule in profile["rules"]:
            identity = (*key, rule["id"])
            if identity in rows:
                raise ValueError(f"Duplicate rule identity: {identity}")
            state = STATUS[rule["status"]]
            if state in ("unreachable", "not_applicable") and not rule.get("reason", "").strip():
                raise ValueError(f"Missing explanation: {identity}")
            rows[identity] = state
            seeds.update(f["sha256"] for f in rule["fixtures"])
    if not rows:
        raise ValueError("Empty inventory")
    return rows, seeds


def compact(release):
    # Rebuild only from the actual published asset. Candidate data cannot reset the gate.
    data = release.read_bytes()
    if hashlib.sha256(data).hexdigest() != SOURCE_SHA256:
        raise ValueError("Unexpected release inventory")
    rows, _ = index(json.loads(data))
    groups = {}
    for key, state in sorted(rows.items()):
        groups.setdefault(json.dumps(key[:-1], separators=(",", ":")), {}).setdefault(state, []).append(key[-1])
    BASELINE.write_text(json.dumps(dict(source=SOURCE_SHA256, groups=groups), indent=1) + "\n")


def regressions(baseline, candidate):
    failures = []
    for key in sorted(baseline.keys() | candidate.keys()):
        old, new = baseline.get(key), candidate.get(key)
        if new is None or new == "untested" or (old == "direct" and new != "direct") or (
                old == "indirect" and new not in ("direct", "indirect")):
            failures.append(dict(identity=key, before=old, after=new))
    return failures


def witnesses(matrix, root):
    """Use the actual replay version, including profiles with no eligible boundary seed."""
    executions = {}
    for standard in sorted({p["standard"] for p in matrix["profiles"]}):
        replay = json.loads((root / standard / "corpus-replay.json").read_text())
        if not replay["version"].strip():
            raise ValueError(f"Missing replay version for {standard}")
        executions[standard] = replay
    for profile in matrix["profiles"]:
        replay = executions[profile["standard"]]
        context = [profile[k] for k in ("standard", "syntax", "profile", "document_identifier")]
        context.append(replay["version"])
        probes = [p for p in replay["boundaryCases"] if p["profile"] == profile["profile"]]
        if len(probes) > 1 or any(p["version"] != replay["version"] for p in probes):
            raise ValueError(f"Ambiguous boundary provenance for {context}")
        entries = []
        for rule in sorted(profile["rules"], key=lambda r: r["id"]):
            seeds = sorted({(f["expected"], f["sha256"]) for f in rule["fixtures"]})
            identity = json.dumps([*context, rule["id"], seeds], separators=(",", ":")).encode()
            entries.append(dict(rule=rule["id"], identity=hashlib.sha256(identity).hexdigest(),
                                seeds=seeds, evidence=STATUS[rule["status"]], reason=rule.get("reason")))
        yield dict(context=context, rules=entries, boundary=probes[0] if probes else None)


def verify(matrix, destination):
    baseline = json.loads(BASELINE.read_text())
    if baseline["source"] != SOURCE_SHA256 or not baseline["groups"]:
        raise ValueError("Unexpected baseline")
    previous = {(*json.loads(group), rule): state for group, categories in baseline["groups"].items()
                for state, ids in categories.items() for rule in ids}
    rows, seeds = index(matrix)
    failures = regressions(previous, rows)
    report = dict(commit=matrix["commit"], run=matrix["ci_run"], baseline="v1.1.0",
                  baselineSha256=SOURCE_SHA256, counts=Counter(rows.values()),
                  distinctFixtureDigests=len(seeds), regressions=failures)
    destination.write_text(json.dumps(report, indent=2) + "\n")
    if len(sys.argv) > 3:
        with Path(sys.argv[3]).open("w", encoding="utf-8") as output:
            for profile in witnesses(matrix, destination.parent / "corpus"):
                output.write(json.dumps(profile, separators=(",", ":")) + "\n")
    if failures:
        raise ValueError(f"{len(failures)} rule regressions: {failures[:5]}")


if __name__ == "__main__":
    if sys.argv[1] == "--import-release":
        compact(Path(sys.argv[2]))
    else:
        verify(json.loads(Path(sys.argv[1]).read_text()), Path(sys.argv[2]))
