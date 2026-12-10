import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location("release", Path(__file__).resolve().parents[1] / "scripts/release.py")
release = importlib.util.module_from_spec(spec)
spec.loader.exec_module(release)


class ReleaseTests(unittest.TestCase):
    def test_separate_cli_and_core_tag_namespaces(self):
        self.assertEqual("1.2.3", release.release_version("v1.2.3"))
        self.assertEqual("1.2.3-rc.1", release.release_version("core-v1.2.3-rc.1", "core"))
        for tag in ("core-v1.2.3", "v01.2.3", "v1.2", "v1.2.3-01", "v1.2.3-rc..1", "v1.2.3/path"):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                release.release_version(tag)

    def test_checksum_file_contains_only_artifacts(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory)
            (path / "monta.tar.gz").write_bytes(b"fixture")
            (path / "unrelated.txt").write_text("not shipped")
            release.checksums(path)
            line = (path / "SHA256SUMS").read_text()
            self.assertTrue(line.endswith("  monta.tar.gz\n"))
            self.assertNotIn("unrelated", line)


if __name__ == "__main__":
    unittest.main()
