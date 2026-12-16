"""Bounded deterministic XML reduction for an existing two-engine disagreement."""
import hashlib
import json
from pathlib import Path
import time
import xml.etree.ElementTree as ET


def signature(row):
    if row.get("error") or row["match"]:
        return None
    details = row["details"]
    return {**{k: row[k] for k in ("nativeValid", "referenceValid", "nativeSchemaValid",
                                   "referenceSchemaValid", "classification", "missing", "extra")},
            **{k: details[k] for k in ("nativeScenario", "referenceScenario", "stageMatch", "locationDifferences")},
            "stages": {key: sorted((x["stage"] or "", x["rule"], x["level"]) for x in details[key])
                       for key in ("nativeOccurrences", "referenceOccurrences")}}


def proposals(xml):
    root = ET.fromstring(xml)
    # Work in document order. Restore each candidate before trying the next edit.
    for parent in root.iter():
        for i, child in enumerate(list(parent)):
            parent.remove(child)
            yield ET.tostring(root, encoding="utf-8")
            parent.insert(i, child)
    for node in root.iter():
        if not len(node) and node.text and len(node.text) > 1:
            original = node.text
            node.text = "0" if original[0] in "0123456789-+" else "X"
            yield ET.tostring(root, encoding="utf-8")
            node.text = original


def reduce(xml, expected, observe, *, attempts=32, seconds=180):
    if expected is None or attempts < 3 or seconds <= 0:
        raise ValueError("A reproducible discrepancy and a positive budget are required")
    deadline = time.monotonic() + seconds
    seen = {hashlib.sha256(xml).digest()}
    count = 0

    def matches(data):
        nonlocal count
        remaining = deadline - time.monotonic()
        if count >= attempts or remaining <= 0:
            raise TimeoutError("Reduction budget exhausted")
        count += 1
        return observe(data, remaining) == expected

    if not matches(xml) or not matches(xml):
        raise ValueError("Original disagreement was not stable")
    while count < attempts - 1:
        for candidate in proposals(xml):
            if count >= attempts - 1 or time.monotonic() >= deadline:
                break
            digest = hashlib.sha256(candidate).digest()
            if len(candidate) >= len(xml) or digest in seen:
                continue
            seen.add(digest)
            if matches(candidate):
                xml = candidate
                break
        else:
            break
        if count >= attempts - 1 or time.monotonic() >= deadline:
            break
    if not matches(xml):
        raise ValueError("Reduced disagreement was not stable")
    return xml, count


def save(directory, original, reduced, expected, attempts, identities, command):
    sha = lambda data: hashlib.sha256(data).hexdigest()
    folder = Path(directory) / sha(original)
    folder.mkdir(exist_ok=True, parents=True)
    (folder / "reduced.xml").write_bytes(reduced)
    manifest = dict(originalSha256=sha(original), reducedSha256=sha(reduced), attempts=attempts,
                    expected=expected, identities=identities, replay=command)
    (folder / "replay.json").write_text(json.dumps(manifest, indent=2) + "\n")
