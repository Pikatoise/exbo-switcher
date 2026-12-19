import json
import re
import unittest
from pathlib import Path

from virustotal import update_links


class ReleaseLinks(unittest.TestCase):
    tag = "v99.20.30"
    stats = {"malicious": 0, "suspicious": 0, "undetected": 67}
    reports = [("a" * 64, stats), ("b" * 64, stats)]

    def test_release_update(self):
        filename = f"ExboSwitcher_{self.tag}.zip"
        download = f"/releases/download/{self.tag}/{filename}"
        for path in ("docs/index.html", "docs/en/index.html", "README.md", "README.en.md"):
            with self.subTest(path=path):
                site = path.endswith(".html")
                original = Path(path).read_text(encoding="utf-8")
                result = update_links(original, self.tag, self.reports, site=site)
                self.assertEqual(result.count(download), 2 if site else 1)
                self.assertIn(f"/releases/tag/{self.tag}", result)
                self.assertIn("Get-FileHash -Algorithm SHA256 -LiteralPath .\\" + filename, result)
                for label, (digest, _) in zip(("ZIP", "EXE"), self.reports):
                    self.assertIn(f'virustotal.com/gui/file/{digest}">{label}', result)
                if site:
                    schema = json.loads(re.search(r'application/ld\+json">(.*?)</script>', result, re.S)[1])
                    self.assertEqual(schema["softwareVersion"], self.tag[1:])
                    self.assertTrue(schema["downloadUrl"].endswith(download))
                    self.assertIn(f"x64 · {self.tag}</div>", result)
                self.assertEqual(result, update_links(result, self.tag, self.reports, site=site))

    def test_missing_exe_report_stops_publication(self):
        page = Path("docs/index.html").read_text(encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "VirusTotal link for EXE"):
            update_links(page.replace('">EXE', '">unknown'), self.tag, self.reports, site=True)
