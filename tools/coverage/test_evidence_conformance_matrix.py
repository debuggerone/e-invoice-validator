import unittest
from evidence_gate import index, regressions


class CoverageGate(unittest.TestCase):
    def test_equal_totals_do_not_mask_regressions(self):
        old = {"a": "direct", "b": "indirect", "c": "unreachable"}
        new = {"a": "indirect", "b": "direct", "c": "unreachable", "d": "untested"}
        self.assertEqual([x["identity"] for x in regressions(old, new)], ["a", "d"])
        self.assertEqual(len(regressions(old, {})), 3)

    def test_duplicate_inputs_and_exclusions(self):
        rule = dict(id="BR-1", status="verified", fixtures=[dict(sha256="one")] * 2)
        profile = dict(standard="en", syntax="ubl", profile="p", document_identifier="d", rules=[rule])
        data = dict(profiles=[profile])
        self.assertEqual(index(data)[1], {"one"})
        rule["status"] = "unreachable"
        with self.assertRaises(ValueError):
            index(data)
        rule["reason"] = "Blocked by schema"
        profile["rules"].append(rule)
        with self.assertRaises(ValueError):
            index(data)
