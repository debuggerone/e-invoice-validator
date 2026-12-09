#!/usr/bin/env python3
"""Regression checks for COMFORT inventory profile isolation."""
import csv
import importlib.util
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("comfort_inventory", Path(__file__).with_name("zugferd-comfort-inventory.py"))
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class ComfortInventoryTests(unittest.TestCase):
    def test_filters_other_profiles_without_inventing_evidence(self):
        with tempfile.TemporaryDirectory() as temp:
            source, output = Path(temp) / "inventory.csv", Path(temp) / "comfort.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=mod.FIELDS)
                writer.writeheader()
                for profile, rule, coverage in [
                    ("BASIC", "B-1", "targeted-negative-confirmed"),
                    ("EN16931", "C-2", "not-assessed"),
                    ("EN16931", "C-1", "targeted-negative-confirmed")]:
                    writer.writerow(dict(standard="zugferd", version="2.5.2", profile=profile,
                                         syntax="cii", source="pinned.xslt", sha256="a" * 64,
                                         rule_id=rule, ci_coverage=coverage))
            self.assertEqual(mod.extract(source, output), (2, 1))
            with output.open(newline="", encoding="utf-8") as f:
                self.assertEqual([r["rule_id"] for r in csv.DictReader(f)], ["C-1", "C-2"])

    def test_missing_profile_rejected(self):
        with tempfile.TemporaryDirectory() as temp:
            source, output = Path(temp) / "inventory.csv", Path(temp) / "comfort.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=mod.FIELDS)
                writer.writeheader()
            with self.assertRaises(ValueError):
                mod.extract(source, output)


if __name__ == "__main__":
    unittest.main()
