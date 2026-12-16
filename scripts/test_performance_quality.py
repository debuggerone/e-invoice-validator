import unittest
from performance_quality import measure


def sample(times):
    return dict(iterations=len(times), samples=[dict(Iteration=i, InputSha256="a", Milliseconds=x)
                                              for i, x in enumerate(times)])


class Quality(unittest.TestCase):
    def test_repeated_timing(self):
        self.assertTrue(measure(sample([10, 10, 11, 12, 1000]))["a"]["eligible"])
        self.assertFalse(measure(sample([1, 2, 10, 100, 200]))["a"]["eligible"])
        self.assertFalse(measure(sample([10] * 4))["a"]["eligible"])

    def test_bad_samples(self):
        for row in [sample([]), sample([float("nan")]), dict(sample([2, 3]), iterations=3)]:
            with self.assertRaises(ValueError):
                measure(row)


if __name__ == "__main__":
    unittest.main()
