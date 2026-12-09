#!/usr/bin/env python3
"""Extract one ZUGFeRD profile from verified rule inventory CSV.

Use the output of inventory-rule-coverage.py --zugferd <verified-package>.
No CI coverage is inferred from the presence of a rule.
"""
import argparse
import csv
from pathlib import Path


def extract(inventory, output, profile):
    required = {"standard", "version", "profile", "syntax", "source", "sha256", "rule_id", "ci_coverage"}
    with inventory.open(newline="", encoding="utf-8") as stream:
        reader = csv.DictReader(stream)
        fields = reader.fieldnames
        if not fields or not required.issubset(fields):
            raise ValueError("Inventory CSV missing required columns")
        rows = [r for r in reader if r["standard"] == "zugferd" and r["profile"] == profile]
    if not rows:
        raise ValueError("No verified rule inventory entries for profile " + profile)
    if any(r["version"] != "2.5.2" or not r["rule_id"] or not r["sha256"] for r in rows):
        raise ValueError("Unexpected version or incomplete rule identity")
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open("w", newline="", encoding="utf-8") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields)
        writer.writeheader()
        writer.writerows(sorted(rows, key=lambda r: (r["source"], r["rule_id"])))
    confirmed = sum(r["ci_coverage"] == "targeted-negative-confirmed" for r in rows)
    return len(rows), confirmed


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--inventory", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--profile", default="BASIC WL")
    args = parser.parse_args()
    count, confirmed = extract(args.inventory, args.output, args.profile)
    print(f"{args.profile}: {count} rule entries, {confirmed} CI-confirmed targeted negatives")


if __name__ == "__main__":
    main()
