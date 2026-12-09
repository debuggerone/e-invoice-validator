#!/usr/bin/env python3
"""Unit tests for UBL invoice rule coverage export."""
import csv
import importlib.util
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("ubl_invoice_gaps", Path(__file__).with_name("en16931-ubl-invoice-gaps.py"))
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class InvoiceGapTests(unittest.TestCase):
    def test_filters_ubl_and_unverified(self):
        with tempfile.TemporaryDirectory() as temp:
            source, output = Path(temp) / "matrix.csv", Path(temp) / "gaps.csv"
            with source.open("w", newline="", encoding="utf-8") as stream:
                writer = csv.DictWriter(stream, fieldnames=mod.FIELDS)
                writer.writeheader()
                for syntax, rule, status in [("CII", "BR-01", "not-verified"),
                                             ("UBL", "BR-02", "verified"),
                                             ("UBL", "BR-03", "not-verified")]:
                    writer.writerow(dict(syntax=syntax, rule_id=rule, targeted_negative_test="not-targeted",
                                         test_source="", ci_status=status))
            self.assertEqual(mod.export(source, output), (2, 1))
            with output.open(newline="", encoding="utf-8") as stream:
                self.assertEqual([r["rule_id"] for r in csv.DictReader(stream)], ["BR-03"])

    def test_empty_ubl_fails(self):
        with tempfile.TemporaryDirectory() as temp:
            source, output = Path(temp) / "matrix.csv", Path(temp) / "gaps.csv"
            with source.open("w", newline="", encoding="utf-8") as stream:
                csv.DictWriter(stream, fieldnames=mod.FIELDS).writeheader()
            with self.assertRaises(ValueError):
                mod.export(source, output)


if __name__ == "__main__":
    unittest.main()
