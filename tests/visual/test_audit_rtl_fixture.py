"""Self-tests for the visual-order checker; no client data involved."""
import importlib.util
from pathlib import Path
import tempfile
import unittest

import pymupdf

SCRIPT = Path(__file__).resolve().parents[2] / "scripts" / "audit-rtl-fixture.py"
spec = importlib.util.spec_from_file_location("rtl_audit", SCRIPT)
audit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(audit)


class AuditTests(unittest.TestCase):
    def make_pdf(self, root, amounts):
        path = root / "synthetic.pdf"
        doc = pymupdf.open()
        for amount in amounts:
            page = doc.new_page(width=500, height=1000)
            for i in range(33):
                page.insert_text((40, 30 + 25 * i), amount)
        doc.save(path)
        doc.close()
        return path

    def test_correct_amounts_and_rasterization(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            audit.audit(self.make_pdf(root, ["1 200 000,00"] * 2), root)
            self.assertTrue((root / "synthetic-page-01.png").exists())
            self.assertTrue((root / "synthetic-page-02.png").exists())

    def test_reversed_amount_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            path = self.make_pdf(root, ["000,00 200 1"] * 2)
            with self.assertRaisesRegex(ValueError, "visually reversed"):
                audit.audit(path, root)

    def test_single_page_fails(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            path = self.make_pdf(root, ["1 200 000,00"])
            with self.assertRaisesRegex(ValueError, "multiple pages"):
                audit.audit(path, root)


if __name__ == "__main__":
    unittest.main()
