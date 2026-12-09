#!/usr/bin/env python3
"""Export EN 16931 UBL Invoice gaps from the checked-in rule coverage matrix.

The matrix is not CI evidence: preserve ci_status and never claim validation.
"""
import argparse
import csv
from pathlib import Path

FIELDS = ("syntax", "rule_id", "targeted_negative_test", "test_source", "ci_status")


def export(source: Path, output: Path):
    with source.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream)
        if not reader.fieldnames or not set(FIELDS).issubset(reader.fieldnames):
            raise ValueError("Missing coverage matrix columns")
        rows = [r for r in reader if r["syntax"].upper() == "UBL"]
    if not rows:
        raise ValueError("No UBL entries in coverage matrix")
    unresolved = [r for r in rows if r["ci_status"] != "verified"]
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(sorted(unresolved, key=lambda r: r["rule_id"]))
    return len(rows), len(unresolved)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--matrix", type=Path, default=Path("tests/Conformance/rule-coverage.csv"))
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    total, unresolved = export(args.matrix, args.output)
    print(f"EN 16931 UBL: {total} matrix entries, {unresolved} without verified CI evidence")


if __name__ == "__main__":
    main()
