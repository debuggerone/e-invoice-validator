#!/usr/bin/env python3
"""Regression tests for EXTENDED profile inventory and gap isolation."""
import csv
import importlib.util
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("extended", Path(__file__).with_name("zugferd-extended-coverage.py"))
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class ExtendedCoverageTests(unittest.TestCase):
    def test_profile_and_gap_filtering(self):
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            source, inventory, gaps = root / "all.csv", root / "extended.csv", root / "gaps.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=mod.FIELDS)
                writer.writeheader()
                for profile, ident, status in [
                    ("BASIC", "B-1", "not-assessed"),
                    ("EXTENDED", "E-2", "targeted-negative-confirmed"),
                    ("EXTENDED", "E-1", "not-assessed")]:
                    writer.writerow(dict(standard="zugferd", version="2.5.2", profile=profile,
                                         syntax="cii", source="pinned.xslt", sha256="a" * 64,
                                         rule_id=ident, ci_coverage=status))
            self.assertEqual(mod.extract(source, inventory, gaps), (2, 1))
            with gaps.open(newline="", encoding="utf-8") as f:
                self.assertEqual([r["rule_id"] for r in csv.DictReader(f)], ["E-1"])

    def test_missing_profile_fails(self):
        with tempfile.TemporaryDirectory() as d:
            root = Path(d)
            source = root / "empty.csv"
            with source.open("w", newline="", encoding="utf-8") as f:
                csv.DictWriter(f, fieldnames=mod.FIELDS).writeheader()
            with self.assertRaises(ValueError):
                mod.extract(source, root / "out.csv", root / "gaps.csv")


if __name__ == "__main__":
    unittest.main()
