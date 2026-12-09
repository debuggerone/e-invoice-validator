import tempfile
import unittest
from pathlib import Path
from tools.coverage.inventory_rules import scan

class InventoryTests(unittest.TestCase):
    def test_rule_and_manifest_inventory(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "rules.sch").write_text('<schema><pattern><rule><assert id="BR-CO-10" test="true()">ok</assert></rule></pattern></schema>')
            (root / "manifest.json").write_text('{"profile":"EN16931-CII","fixtures":[{"file":"a.xml","ruleIds":["BR-CO-10"]}]}')
            data = scan(root)
            self.assertIn("BR-CO-10", data["candidate_rule_ids"])
            self.assertEqual(data["fixture_manifests"][0]["cases"], 1)
            self.assertEqual(data["status"], "provisional_unverified")
    def test_does_not_count_manifest_claim_as_verified(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "manifest.json").write_text('{"fixtures":[{"ruleIds":["BR-01"]}]}')
            data = scan(root)
            self.assertEqual(data["candidate_unique_rule_ids"], 0)
            self.assertEqual(data["fixture_manifests"][0]["claimed_rule_ids"], ["BR-01"])

if __name__ == "__main__":
    unittest.main()
