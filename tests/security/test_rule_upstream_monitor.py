"""Regression cases for official release comparison without network access."""
import hashlib
import importlib.util
from pathlib import Path
import unittest

SCRIPT = Path(__file__).resolve().parents[2] / 'scripts' / 'monitor-rule-upstreams.py'
spec = importlib.util.spec_from_file_location('upstream_monitor', SCRIPT)
monitor = importlib.util.module_from_spec(spec)
spec.loader.exec_module(monitor)


class UpstreamMonitorTests(unittest.TestCase):
    def test_numeric_version_order_handles_factur_x_minor_versions(self):
        page = '<p>Factur-X 1.09.2</p><p>Factur-X 1.10</p>'
        self.assertEqual('1.10', monitor.version(page, r'Factur-X[\s-]+(\d+\.\d+(?:\.\d+)?)'))

    def test_schematron_diff_includes_assertion_changes(self):
        before = b'<schema><assert id="A" test="true()">ok</assert><assert id="B" test="true()"/></schema>'
        after = b'<schema><assert id="A" test="false()">changed</assert><assert id="C" test="true()"/></schema>'
        self.assertEqual({'added': ['C'], 'removed': ['B'], 'changed': ['A']},
                         monitor.compare_schematron(before, after))

    def test_codelist_reports_added_removed_and_changed_codes(self):
        old = b'<CodeList><Code><Id>01</Id><Name>A</Name></Code><Code><Id>02</Id><Name>B</Name></Code></CodeList>'
        new = b'<CodeList><Code><Id>01</Id><Name>X</Name></Code><Code><Id>03</Id><Name>C</Name></Code></CodeList>'
        self.assertEqual({'added': ['03'], 'removed': ['02'], 'changed': ['01']},
                         monitor.compare_codelists(old, new))

    def test_git_blob_integrity_detects_substitution(self):
        data = b'<schema/>'
        digest = hashlib.sha1(b'blob ' + str(len(data)).encode() + b'\0' + data).hexdigest()
        monitor.verify_git_blob(data, digest)
        with self.assertRaises(ValueError):
            monitor.verify_git_blob(data + b' ', digest)

    def test_untrusted_url_and_doctype_are_rejected(self):
        with self.assertRaises(ValueError):
            monitor.fetch('https://example.invalid/rules')
        with self.assertRaises(ValueError):
            monitor.schema_rules(b'<!DOCTYPE schema><schema/>')


if __name__ == '__main__':
    unittest.main()
