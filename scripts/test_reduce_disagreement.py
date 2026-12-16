import unittest
from reduce_disagreement import reduce


class Reduction(unittest.TestCase):
    def test_isolate(self):
        original = b"<r><extra>unused</extra><target>12345</target><also/></r>"
        def observe(data, _):
            return "A" if b"<target>" in data else None
        result, calls = reduce(original, "A", observe, attempts=24)
        self.assertEqual(result, b"<r><target>0</target></r>")
        self.assertLessEqual(calls, 24)

    def test_unstable(self):
        answers = iter([1, 2])
        with self.assertRaises(ValueError):
            reduce(b"<x/>", 1, lambda *_: next(answers))

    def test_budget(self):
        self.assertEqual(reduce(b"<x/>", 1, lambda *_: 1, attempts=3), (b"<x/>", 3))
        with self.assertRaises(ValueError):
            reduce(b"<x/>", 1, lambda *_: 1, attempts=2)


if __name__ == "__main__":
    unittest.main()
