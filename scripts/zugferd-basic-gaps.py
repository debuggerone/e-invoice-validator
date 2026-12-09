#!/usr/bin/env python3
"""Prepare an evidence-preserving BASIC-only rule gap report from pinned inventory.

Input must be produced by inventory-rule-coverage.py using the verified
ZUGFeRD 2.5.2 rule package. Does not infer validation success.
"""
import argparse
import csv
from pathlib import Path

FIELDS = ("standard", "version", "profile", "syntax", "source", "sha256", "rule_id", "ci_coverage")


def build_report(source: Path, output: Path):
    with source.open(encoding="utf-8", newline="") as stream:
        reader = csv.DictReader(stream)
        if not reader.fieldnames or not set(FIELDS).issubset(reader.fieldnames):
            raise ValueError("Invalid coverage inventory header")
        rows = [r for r in reader if r["standard"] == "zugferd" and r["profile"] == "BASIC"]
    if not rows:
        raise ValueError("No BASIC rules found in verified inventory")
    if any(r["version"] != "2.5.2" or not r["rule_id"] or len(r["sha256"]) != 64 for r in rows):
        raise ValueError("Unpinned or incomplete BASIC rule entry")
    gaps = [r for r in rows if r["ci_coverage"] != "targeted-negative-confirmed"]
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=FIELDS)
        writer.writeheader()
        writer.writerows(sorted(gaps, key=lambda r: (r["source"], r["rule_id"])))
    return len(rows), len(gaps)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--inventory", required=True, type=Path)
    parser.add_argument("--gaps-output", required=True, type=Path)
    args = parser.parse_args()
    total, gaps = build_report(args.inventory, args.gaps_output)
    print(f"ZUGFeRD BASIC 2.5.2: {total} inventoried rule entries; {gaps} unconfirmed targeted negatives")


if __name__ == "__main__":
    main()
