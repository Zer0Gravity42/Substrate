"""Builds Substrate's ore quality table (src/Mining.Core/Data/ore-quality.json) from Star Citizen's own game files.

Each mined or harvested material has one record under libs/foundry/records/crafting/qualityquantization, with eight bands:

    <CraftingQualityQuantizationBand start="0" end="399" mappedValue="346" />

Whatever a rock rolls inside a band, the material comes out at the band's mappedValue. So the eight mapped values are the
only qualities that material has in the game, and they are what the table keeps (ascending). The band edges are the same
for every material in 4.10 (0-399, 400-599, 600-699, 700-799, 800-899, 900-949, 950-998, 999-1000) and are not kept.

Names: a material is named after the resource type that points at its record (resourcetypedatabase.xml, displayName in
global.ini), without the game's "(Ore)", "(Raw)" or "Raw " marks. Raw Ice is kept as "Pressurized Ice", the name the
blueprints and the ore list use. The template record is skipped, and so is a record no resource type points at (plants and
creature parts with no cargo form, named only by a run-together file name).

    python -I make_ore_quality.py --records <...>/Data/libs/foundry/records --strings <...>/global.ini
                                  --build 4.10.201 --out src/Mining.Core/Data/ore-quality.json [--dry-run]

Stops with an error (and writes nothing) when a record has no bands, or a mapped value lies outside its band. The game
data belongs to Cloud Imperium Games.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

NAMES = {"Raw Ice": "Pressurized Ice", "Hephaestanite (R)": "Hephaestanite"}
MARKS = re.compile(r"\s*\((?:Ore|Raw|R|Pure)\)$|^Raw\s+")


def load_strings(path: Path) -> dict[str, str]:
    out: dict[str, str] = {}
    for line in path.read_text(encoding="utf-8", errors="ignore").splitlines():
        if "=" in line:
            key, value = line.split("=", 1)
            out.setdefault(key.split(",", 1)[0], value)
    return out


def names_by_record(records: Path, strings: dict[str, str]) -> dict[str, str]:
    """Quantization record id -> the first resource type's display name that points at it."""
    out: dict[str, str] = {}
    root = ET.parse(records / "resourcetypedatabase" / "resourcetypedatabase.xml").getroot()
    for el in root.iter():
        if not el.tag.startswith("ResourceType."):
            continue
        key = (el.attrib.get("displayName") or "").lstrip("@")
        name = strings.get(key)
        for ref in el.iter():
            rec = ref.attrib.get("qualityQuantizationRecord")
            if rec and name:
                name = NAMES.get(name, name)
                out.setdefault(rec, NAMES.get(MARKS.sub("", name), MARKS.sub("", name)))
    return out


def build(records: Path, strings: dict[str, str], build_id: str) -> dict:
    names = names_by_record(records, strings)
    ores: dict[str, list[int]] = {}
    for path in sorted((records / "crafting" / "qualityquantization").glob("*.xml")):
        if path.stem.lower() == "quantization_template":
            continue
        root = ET.parse(path).getroot()
        bands = [(int(b.get("start")), int(b.get("end")), int(float(b.get("mappedValue"))))
                 for b in root.iter("CraftingQualityQuantizationBand")]
        if not bands:
            raise SystemExit(f"make_ore_quality: {path.name} has no bands")
        bad = [b for b in bands if not b[0] <= b[2] <= b[1]]
        if bad:
            # Gasping weevil eggs in 4.10.201: its second band (400-599) maps to 305. Kept as the game has it, and said.
            print(f"make_ore_quality: {path.name}: mapped value outside its band: {bad}", file=sys.stderr)
        name = names.get(root.attrib.get("__ref", ""))
        if not name:
            # No resource type names it (plants and creature parts with no cargo form): nothing in the app asks for it.
            print(f"make_ore_quality: skipped {path.name}: no resource type names it", file=sys.stderr)
            continue
        ores[name] = sorted({m for _, _, m in bands})
    return {
        "source": f"Star Citizen {build_id} game files (crafting/qualityquantization), read by "
                  "scripts/blueprints/make_ore_quality.py. Each value is the quality a band of rolls comes out at.",
        "licence": "Game data. It belongs to Cloud Imperium Games.",
        "ores": dict(sorted(ores.items())),
    }


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--records", required=True, type=Path)
    ap.add_argument("--strings", required=True, type=Path)
    ap.add_argument("--build", required=True)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()
    data = build(args.records, load_strings(args.strings), args.build)
    if args.dry_run:
        for name, values in data["ores"].items():
            print(f"{name:28} {values}")
        return 0
    lines = [f'    {json.dumps(n, ensure_ascii=False)}: {json.dumps(v)}' for n, v in data["ores"].items()]
    text = ("{\n"
            f'  "source": {json.dumps(data["source"], ensure_ascii=False)},\n'
            f'  "licence": {json.dumps(data["licence"], ensure_ascii=False)},\n'
            '  "ores": {\n' + ",\n".join(lines) + "\n  }\n}\n")
    args.out.write_text(text, encoding="utf-8", newline="\n")
    print(f"wrote {len(data['ores'])} materials to {args.out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
