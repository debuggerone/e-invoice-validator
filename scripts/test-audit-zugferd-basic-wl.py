import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

SCRIPT = Path(__file__).with_name("audit-zugferd-basic-wl.py")
spec = importlib.util.spec_from_file_location("basic_wl_audit", SCRIPT)
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

class BasicWlAuditTests(unittest.TestCase):
    def test_valid_fixture_does_not_imply_conformance(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "positive.xml").write_text("<Invoice/>")
            (root / "manifest.json").write_text(json.dumps({
                "profile": "BASIC WL", "version": "2.5.2",
                "cases": [{"path": "positive.xml", "expectedValid": True, "expectedRule": None}]
            }))
            result = module.audit(root)
            self.assertEqual(result["problems"], [])
            self.assertTrue(result["cases"][0]["xmlWellFormed"])
            self.assertIsNone(result["confirmedRuleCoverage"])
            self.assertFalse(result["nativeValidationPerformed"])

    def test_missing_and_stray_files_reported(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "stray.xml").write_text("<Invoice/>")
            (root / "manifest.json").write_text(json.dumps({
                "cases": [{"path": "missing.xml", "expectedValid": False}]
            }))
            result = module.audit(root)
            self.assertTrue(any("Missing fixture" in x for x in result["problems"]))
            self.assertTrue(any("Unlisted XML" in x for x in result["problems"]))

    def test_rejects_parent_traversal(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "manifest.json").write_text(json.dumps({
                "cases": [{"path": "../outside.xml"}]
            }))
            result = module.audit(root)
            self.assertTrue(any("Unsafe" in x for x in result["problems"]))

if __name__ == "__main__":
    unittest.main()
