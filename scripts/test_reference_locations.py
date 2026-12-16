import io
import unittest
from reference_locations import Locations, location_deltas


class LocationsTest(unittest.TestCase):
    def setUp(self):
        self.resolve = Locations(io.BytesIO(
            b'<i:Invoice xmlns:i="urn:i" xmlns:a="urn:a" xmlns:b="urn:a">'
            b'<a:Line/><i:Note/><a:Line id="b"/></i:Invoice>')).resolve

    def test_sibling_namespace_and_attribute(self):
        for path in ("/i:Invoice/b:Line[2]/@id", "/Q{urn:i}Invoice[1]/Q{urn:a}Line[2]/@id",
                     "/*:Invoice[namespace-uri()='urn:i'][1]/*:Line[namespace-uri()='urn:a'][2]/@id"):
            self.assertEqual(self.resolve(path), "/1/3/@id")
        self.assertEqual(self.resolve("/i:Invoice/*[2]"), "/1/2")

    def test_unresolved(self):
        for path in (None, "/i:Invoice/a:Line", "/i:Invoice/a:Line[3]", "//a:Line",
                     "/i:Invoice/a:Line[1]/@id", "/unknown:Invoice", "/i:Invoice/a:Line[last()]"):
            self.assertIsNone(self.resolve(path))

    def test_multiplicity_and_partial_evidence(self):
        def rows(*keys):
            return [dict(rule="A", level="warning", node=k) for k in keys]
        self.assertEqual(location_deltas(rows("a","b"), rows("b","a")), ([], []))
        self.assertTrue(location_deltas(rows("a","a"), rows("a","b"))[0])
        self.assertEqual(location_deltas(rows("a","b"), rows("b",None)), ([], [["A","warning"]]))
        self.assertTrue(location_deltas(rows("a","a"), rows("b",None))[0])


if __name__ == "__main__":
    unittest.main()
