import unittest
from tools.coverage.summarize_profiles import summarize

class ProfileSummaryTests(unittest.TestCase):
    def test_unknown_coverage_is_not_zero(self):
        result = summarize({"fixture_manifests":[]})
        self.assertEqual(len(result["issues"]), 13)
        self.assertIsNone(result["issues"][0]["verified_covered_rules"])
        self.assertIsNone(result["issues"][0]["remaining_rules"])
    def test_unassigned_manifest_is_reported(self):
        result = summarize({"fixture_manifests":[{"path":"other/manifest.json","profile":"UNKNOWN","cases":5}]})
        self.assertEqual(result["unassigned_manifests"],["other/manifest.json"])
    def test_cii_manifest_is_assigned_to_issue_29(self):
        result = summarize({"fixture_manifests":[{"path":"fixtures/manifest.json","profile":"EN16931-CII","cases":14}]})
        row = next(x for x in result["issues"] if x["issue"]==29)
        self.assertEqual(row["discovered_cases"],14)

if __name__=="__main__":
    unittest.main()
