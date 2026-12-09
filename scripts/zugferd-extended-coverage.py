#!/usr/bin/env python3
"""Extract pinned ZUGFeRD EXTENDED rules and their unconfirmed coverage gaps."""
import argparse
import csv
from pathlib import Path

FIELDS = ("standard", "version", "profile", "syntax", "source", "sha256", "rule_id", "ci_coverage")


def extract(source: Path, inventory_output: Path, gaps_output: Path):
    with source.open(newline="", encoding="utf-8") as stream:
        reader = csv.DictReader(stream)
        if not reader.fieldnames or not set(FIELDS).issubset(reader.fieldnames):
            raise ValueError("Missing required coverage inventory columns")
        rows = [r for r in reader if r["standard"] == "zugferd" and r["profile"] == "EXTENDED"]
    if not rows:
        raise ValueError("No EXTENDED profile rules in verified inventory")
    if any(r["version"] != "2.5.2" or not r["rule_id"] or len(r["sha256"]) != 64 for r in rows):
        raise ValueError("Incomplete or unpinned EXTENDED rule identity")
    if inventory_output.resolve() == gaps_output.resolve():
        raise ValueError("Inventory and gap output must differ")
    rows.sort(key=lambda r: (r["source"], r["rule_id"]))
    gaps = [r for r in rows if r["ci_coverage"] != "targeted-negative-confirmed"]
    for path, selected in ((inventory_output, rows), (gaps_output, gaps)):
        path.parent.mkdir(parents=True, exist_ok=True)
        with path.open("w", newline="", encoding="utf-8") as stream:
            writer = csv.DictWriter(stream, fieldnames=FIELDS)
            writer.writeheader()
            writer.writerows(selected)
    return len(rows), len(gaps)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--inventory", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--gaps-output", required=True, type=Path)
    args = parser.parse_args()
    total, gaps = extract(args.inventory, args.output, args.gaps_output)
    print(f"EXTENDED 2.5.2: {total} rule entries; {gaps} without targeted negative CI evidence")


if __name__ == "__main__":
    main()
