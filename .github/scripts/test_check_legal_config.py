"""Local test (no workflow run): python3 -m unittest discover -s .github/scripts"""
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

HERE = Path(__file__).parent
SCRIPT = HERE / "check_legal_config.py"
REAL = HERE.parent.parent / "frontend/libs/marketing/feature-legal/src/lib/legal-config.ts"

FILLED = """export const LEGAL_CONFIG: Readonly<LegalConfig> = {
  operator: 'Jan Przykładowy',
  address: 'ul. Przykładowa 1, 00-000 Miasto',
  email: 'kontakt@example.com',
  domain: 'example.com',
  version: TERMS_VERSION,
};
"""


def run(text: str) -> int:
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "legal-config.ts"
        path.write_text(text, encoding="utf-8")
        return subprocess.run([sys.executable, str(SCRIPT), str(path)], capture_output=True).returncode


class CheckLegalConfig(unittest.TestCase):
    def test_refuses_the_current_file_while_it_holds_placeholders(self):
        self.assertEqual(1, run(REAL.read_text(encoding="utf-8")))

    def test_accepts_a_file_with_sample_data(self):
        self.assertEqual(0, run(FILLED))

    def test_refuses_one_placeholder_left(self):
        self.assertEqual(1, run(FILLED.replace("'example.com'", "'[domena]'")))

    def test_refuses_an_empty_value(self):
        self.assertEqual(1, run(FILLED.replace("'example.com'", "''")))

    def test_refuses_a_file_without_the_object(self):
        self.assertEqual(1, run("export const OTHER = {};"))


if __name__ == "__main__":
    unittest.main()
