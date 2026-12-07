#!/usr/bin/env python3
"""Rasterize and check the *visual glyph order* of synthetic renderer fixtures.

Requires PyMuPDF. Never run on or publish real client PDFs as CI artifacts.
This is a narrow regression check, not a substitute for human visual acceptance.
"""
import argparse
import pathlib
import sys

import pymupdf


def visual_lines(page):
    for block in page.get_text("rawdict")["blocks"]:
        for line in block.get("lines", []):
            chars = [c for span in line["spans"] for c in span["chars"]
                     if c["c"] not in "\u200e\u200f\u2066\u2067\u2068\u2069"]
            # Physical x coordinate, not the PDF's logical extraction order.
            yield "".join(c["c"] for c in sorted(chars, key=lambda c: c["bbox"][0])).replace("\u00a0", " ").replace("\u202f", " ")


def audit(path, output):
    doc = pymupdf.open(path)
    if len(doc) < 2:
        raise ValueError(f"{path.name}: expected multiple pages")
    amount_count = 0
    for number, page in enumerate(doc, 1):
        page.get_pixmap(matrix=pymupdf.Matrix(1.5, 1.5), alpha=False).save(output / f"{path.stem}-page-{number:02}.png")
        lines = list(visual_lines(page))
        if any("000,00 200 1" in line for line in lines):
            raise ValueError(f"{path.name} page {number}: amount groups visually reversed")
        count = sum("1 200 000,00" in line for line in lines)
        if not count:
            raise ValueError(f"{path.name} page {number}: no correctly ordered amount found")
        amount_count += count
    if amount_count < 65:
        raise ValueError(f"{path.name}: only {amount_count} correctly ordered amounts; expected at least 65")
    print(f"{path.name}: {len(doc)} pages; {amount_count} visually ordered amounts")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("fixture_dir", type=pathlib.Path)
    parser.add_argument("image_dir", type=pathlib.Path)
    args = parser.parse_args()
    args.image_dir.mkdir(parents=True, exist_ok=True)
    try:
        for name in ("synthetic-client-A4-Portrait.pdf", "synthetic-client-A5-Landscape.pdf"):
            audit(args.fixture_dir / name, args.image_dir)
    except (ValueError, OSError, RuntimeError) as error:
        print(error, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
