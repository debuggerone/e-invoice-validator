#!/usr/bin/env python3
"""Offline unit tests for the BASIC WL inventory extractor; no validator claims."""
import csv
import importlib.util
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).with_name("extract-zugferd-profile-coverage.py")
spec = importlib.util.spec_from_file_location("zugferd_profile_coverage", SCRIPT)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)
FIELDS = ["standard", "version", "profile", "syntax", "source", "sha256", "rule_id", "ci_coverage"]


class ProfileInventoryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.input = Path(self.temp.name) / "inventory.csv"
        self.output = Path(self.temp.name) / "out.csv"

    def write(self, rows):
        with self.input.open("w", newline="", encoding="utf-8") as f:
            writer = csv.DictWriter(f, fieldnames=FIELDS)
            writer.writeheader()
            writer.writerows(rows)

    def row(self, profile, rule, status="not-assessed"):
        return dict(standard="zugferd", version="2.5.2", profile=profile,
                    syntax="cii", source="rules.xslt", sha256="a" * 64,
                    rule_id=rule, ci_coverage=status)

    def test_filters_profile_and_preserves_evidence(self):
        self.write([self.row("MINIMUM", "M-1"),
                    self.row("BASIC WL", "B-2", "targeted-negative-confirmed"),
                    self.row("BASIC WL", "B-1")])
        self.assertEqual(module.extract(self.input, self.output, "BASIC WL"), (2, 1))
        with self.output.open(newline="", encoding="utf-8") as f:
            rows = list(csv.DictReader(f))
        self.assertEqual([r["rule_id"] for r in rows], ["B-1", "B-2"])

    def test_missing_profile_fails(self):
        self.write([self.row("MINIMUM", "M-1")])
        with self.assertRaises(ValueError):
            module.extract(self.input, self.output, "BASIC WL")

    def test_wrong_version_fails(self):
        row = self.row("BASIC WL", "B-1")
        row["version"] = "2.4"
        self.write([row])
        with self.assertRaises(ValueError):
            module.extract(self.input, self.output, "BASIC WL")


if __name__ == "__main__":
    unittest.main()
