#!/usr/bin/env python3
"""Regression checks for BASIC-only rule gap reporting."""
import csv
import importlib.util
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("basic_gaps", Path(__file__).with_name("zugferd-basic-gaps.py"))
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class BasicGapTests(unittest.TestCase):
    def test_only_basic_unconfirmed_rules(self):
        with tempfile.TemporaryDirectory() as temp:
            source, dest = Path(temp) / "all.csv", Path(temp) / "gaps.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=mod.FIELDS)
                writer.writeheader()
                for profile, ident, coverage in [
                    ("BASIC WL", "WL-1", "not-assessed"),
                    ("BASIC", "B-1", "not-assessed"),
                    ("BASIC", "B-2", "targeted-negative-confirmed")]:
                    writer.writerow(dict(standard="zugferd", version="2.5.2", profile=profile,
                                         syntax="cii", source="pinned.xslt", sha256="a" * 64,
                                         rule_id=ident, ci_coverage=coverage))
            self.assertEqual(mod.build_report(source, dest), (2, 1))
            with dest.open(newline="", encoding="utf-8") as f:
                self.assertEqual([r["rule_id"] for r in csv.DictReader(f)], ["B-1"])

    def test_rejects_empty_profile(self):
        with tempfile.TemporaryDirectory() as temp:
            source, dest = Path(temp) / "all.csv", Path(temp) / "gaps.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=mod.FIELDS)
                writer.writeheader()
            with self.assertRaises(ValueError):
                mod.build_report(source, dest)


if __name__ == "__main__":
    unittest.main()
