import importlib.util
import pathlib
import stat
import tempfile
import unittest
import zipfile

spec = importlib.util.spec_from_file_location("extractor", pathlib.Path(__file__).with_name("extract-rule-packages.py"))
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

class ArchiveTests(unittest.TestCase):
    def fixture(self, entries, succeeds):
        with tempfile.TemporaryDirectory() as tmp:
            root = pathlib.Path(tmp)
            archive = root / "test.zip"
            target = root / "out"
            with zipfile.ZipFile(archive, "w") as z:
                for name, value in entries:
                    z.writestr(name, value)
            if succeeds:
                module.extract(archive, target)
                self.assertEqual((target / "a/b.xsd").read_text(), "schema")
            else:
                with self.assertRaises((ValueError, OSError)):
                    module.extract(archive, target)
                self.assertFalse(target.exists())
    def test_valid(self):
        self.fixture([("a/b.xsd", "schema")], True)
    def test_traversal(self):
        self.fixture([("../escape", "x")], False)
    def test_absolute(self):
        self.fixture([("/escape", "x")], False)
    def test_backslash(self):
        self.fixture([("a\\escape", "x")], False)
    def test_drive(self):
        self.fixture([("C:/escape", "x")], False)
    def test_case_collision(self):
        self.fixture([("A.xsd", "x"), ("a.xsd", "y")], False)
    def test_duplicate(self):
        self.fixture([("a", "x"), ("a", "y")], False)
    def test_symlink(self):
        entry = zipfile.ZipInfo("link")
        entry.create_system = 3
        entry.external_attr = (stat.S_IFLNK | 0o777) << 16
        self.fixture([(entry, "../escape")], False)
    def test_file_directory_conflict(self):
        self.fixture([("a", "x"), ("a/b", "y")], False)
    def test_dot(self):
        self.fixture([("a/./b", "x")], False)

if __name__ == "__main__":
    unittest.main()
