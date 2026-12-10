"""Builds Substrate's mining gear table (src/Mining.Core/Data/mining-gear.json) from Star Citizen's own game files.

Input is the game database as XML, the way unforge writes it out of Data.p4k's Game2.dcb (the folder that holds
libs/foundry/records), and the English strings file (Data/Localization/english/global.ini). Run it through
scripts/Update-Gear.ps1, which extracts both for you; or by hand:

    python -I make_gear_table.py --records <...>/Data/libs/foundry/records --strings <...>/global.ini
                                 --build "4.10.201.48085" --out src/Mining.Core/Data/mining-gear.json

What is read:
  heads    entities/scitem/ships/weapons/mining_laser_*.xml: power from the ElectricArc beam's energy damage, the
           throttle floor for minimum power, the beam's full/zero damage ranges, the module ports, and the head's own
           modifiers (resistance, instability, optimal window size and rate).
  modules  entities/scitem/ships/utility/mining/miningarm/mining_modules_{active,passive}_*.xml: the beam damage
           multiplier, the same laser modifiers, charges and how long one lasts.
  gadgets  entities/scitem/weapons/devices/mining_gadget_*.xml: their changes to the rock.
  ships    entities/spaceships/*.xml with a mining head in their default loadout: one seat per head, its size from the
           port the head sits in, swappable when that port can be edited, and the head it comes with.

The game data belongs to Cloud Imperium Games. Only the figures the app needs are kept.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

# Laser modifier element -> our field name. The value is a percent change, as the game shows it.
MODIFIERS = {
    "resistanceModifier": "resistancePct",
    "laserInstability": "instabilityPct",
    "optimalChargeWindowSizeModifier": "windowPct",
    "optimalChargeWindowRateModifier": "ratePct",
    "clusterFactorModifier": "clusterPct",
    "shatterdamageModifier": "shatterDamagePct",
    "catastrophicChargeWindowRateModifier": "catastrophicRatePct",
    "filterModifier": "filterPct",
}

# Names the game's English strings spell without their accents; the table keeps the proper spelling.
SPELLING = {"Gatac Hyun": "Gatac Hyūn"}

# Ship records that are AI, event or tutorial copies of a playable ship.
SHIP_COPY = re.compile(r"_(pu_ai|ai_|teach|btala|collector|unmanned|template|test|ea_|tutorial)", re.I)
# Item records that are not real gear.
NOT_GEAR = re.compile(r"(test|template)", re.I)


class Records:
    """Every record under the folder, found by its class name or its id (__ref), read only when asked for."""

    HEAD = re.compile(rb'^<(\w+)\.([^\s>]+)[^>]*?__ref="([0-9a-f-]+)"')

    def __init__(self, root: Path, folders: list[str]):
        self.root = root
        self.by_ref: dict[str, Path] = {}
        self.by_name: dict[str, Path] = {}
        self._cache: dict[Path, ET.Element] = {}
        for folder in folders:
            for path in (root / folder).rglob("*.xml"):
                with path.open("rb") as f:
                    m = self.HEAD.match(f.read(2048))
                if m:
                    self.by_ref[m.group(3).decode()] = path
                    self.by_name.setdefault(m.group(2).decode().lower(), path)

    def load(self, path: Path) -> ET.Element:
        if path not in self._cache:
            self._cache[path] = ET.parse(path).getroot()
        return self._cache[path]

    def find(self, name: str | None = None, ref: str | None = None) -> ET.Element | None:
        path = None
        if ref and ref != "00000000-0000-0000-0000-000000000000":
            path = self.by_ref.get(ref)
        if path is None and name:
            path = self.by_name.get(name.lower())
        return self.load(path) if path else None


def read_strings(path: Path) -> dict[str, str]:
    strings = {}
    with path.open(encoding="utf-8-sig", errors="replace") as f:
        for line in f:
            key, sep, value = line.rstrip("\r\n").partition("=")
            if sep:
                strings[key.split(",")[0].lower()] = value.strip()
    return strings


def text(strings: dict[str, str], key: str | None) -> str | None:
    if not key or not key.startswith("@") or key.upper() == "@LOC_EMPTY":
        return None
    value = strings.get(key[1:].lower())
    return value if value and "PLACEHOLDER" not in value.upper() else None


def num(value: str | None) -> float:
    return float(value) if value not in (None, "") else 0.0


def tidy(x: float) -> float:
    """Rounds away float noise from the XML (0.85000002 -> 0.85) without hiding a real figure."""
    return round(x, 4) + 0.0


def component(record: ET.Element, name: str) -> ET.Element | None:
    comps = record.find("Components")
    return comps.find(name) if comps is not None else None


def attach_def(record: ET.Element) -> ET.Element | None:
    params = component(record, "SAttachableComponentParams")
    return params.find("AttachDef") if params is not None else None


def display_name(record: ET.Element, strings: dict[str, str]) -> str | None:
    ad = attach_def(record)
    loc = ad.find("Localization") if ad is not None else None
    return text(strings, loc.get("Name")) if loc is not None else None


def laser_modifiers(block: ET.Element | None) -> dict[str, float]:
    """The percent changes under a miningLaserModifiers / MiningLaserModifier block (multiplicative ones only)."""
    out: dict[str, float] = {}
    if block is None:
        return out
    for child in block:
        field = MODIFIERS.get(child.tag)
        mod = child.find("FloatModifierMultiplicative")
        if field and mod is not None:
            out[field] = tidy(num(mod.get("value")))
    return out


def module_ports(record: ET.Element) -> int:
    ports = component(record, "SItemPortContainerComponentParams")
    if ports is None:
        return 0
    count = 0
    for port in ports.iter("SItemPortDef"):
        if any(t.get("Type") == "MiningModifier" for t in port.iter("SItemPortDefTypes")):
            count += 1
    return count


def read_head(record: ET.Element, strings: dict[str, str]) -> dict | None:
    ad = attach_def(record)
    if ad is None or ad.get("Type") != "WeaponMining":
        return None
    weapon = component(record, "SCItemWeaponComponentParams")
    beam = None
    if weapon is not None:
        for action in weapon.iter("SWeaponActionFireBeamParams"):
            if action.get("hitType") == "ElectricArc":
                beam = action
                break
    if beam is None:
        return None
    damage = beam.find("damagePerSecond/DamageInfo")
    power = num(damage.get("DamageEnergy")) if damage is not None else 0.0
    laser = component(record, "SEntityComponentMiningLaserParams")
    floor = num(laser.get("throttleMinimum")) if laser is not None else 0.0
    mods = laser_modifiers(laser.find("miningLaserModifiers") if laser is not None else None)
    return {
        "name": display_name(record, strings),
        "size": int(num(ad.get("Size"))),
        "moduleSlots": module_ports(record),
        "maxPower": tidy(power),
        "minPower": tidy(power * floor),
        "resistancePct": mods.get("resistancePct", 0.0),
        "optimalRange": tidy(num(beam.get("fullDamageRange"))),
        "maxRange": tidy(num(beam.get("zeroDamageRange"))),
        "windowPct": mods.get("windowPct", 0.0),
        "instabilityPct": mods.get("instabilityPct", 0.0),
        "ratePct": mods.get("ratePct", 0.0),
    }


def read_module(record: ET.Element, strings: dict[str, str]) -> dict | None:
    params = component(record, "EntityComponentAttachableModifierParams")
    if params is None:
        return None
    active = params.get("activationMethod") == "ActivateOnDemand"
    power = 1.0
    mods: dict[str, float] = {}
    lifetime = None
    for m in params.iter("ItemWeaponModifiersParams"):
        # Fire action 0 is the fracture beam; 1 is the extraction beam, whose multiplier is not breaking power.
        if m.get("fireActionIndex", "0") != "0":
            continue
        stats = m.find("weaponModifier/weaponStats")
        if stats is not None and stats.get("damageMultiplier") is not None:
            power *= num(stats.get("damageMultiplier"))
    for m in params.iter("ItemMiningModifierParams"):
        mods.update(laser_modifiers(m.find("MiningLaserModifier")))
        life = m.find("modifierLifetime/ItemModifierTimedLife")
        if life is not None:
            lifetime = tidy(num(life.get("lifetime")))
    charges = int(num(params.get("charges"))) if active else None
    return {
        "name": display_name(record, strings),
        "kind": "active" if active else "passive",
        "powerMultiplier": tidy(power),
        "resistancePct": mods.get("resistancePct", 0.0),
        "uses": charges if charges and charges > 0 else None,
        "windowPct": mods.get("windowPct", 0.0),
        "instabilityPct": mods.get("instabilityPct", 0.0),
        "ratePct": mods.get("ratePct", 0.0),
        "durationSeconds": lifetime if active else None,
    }


def read_gadget(record: ET.Element, strings: dict[str, str]) -> dict | None:
    params = component(record, "EntityComponentAttachableModifierParams")
    if params is None:
        return None
    mods: dict[str, float] = {}
    for m in params.iter("ItemMineableRockModifierParams"):
        mods.update(laser_modifiers(m.find("MiningLaserModifier")))
    return {
        "name": display_name(record, strings),
        "resistancePct": mods.get("resistancePct", 0.0),
        "instabilityPct": mods.get("instabilityPct", 0.0),
        "windowPct": mods.get("windowPct", 0.0),
        "ratePct": mods.get("ratePct", 0.0),
        "clusterPct": mods.get("clusterPct", 0.0),
    }


def port_def(record: ET.Element, port_name: str) -> ET.Element | None:
    ports = component(record, "SItemPortContainerComponentParams")
    if ports is None:
        return None
    for port in ports.iter("SItemPortDef"):
        if port.get("Name", "").lower() == port_name.lower():
            return port
    return None


def entry_record(entry: ET.Element, db: Records) -> ET.Element | None:
    return db.find(entry.get("entityClassName"), entry.get("entityClassReference"))


def find_heads(entries: ET.Element, holder: ET.Element | None, db: Records, top_port: str | None, found: list):
    """Walks a default loadout; for each mining head notes the top-level port it hangs from and the port it sits in."""
    for entry in entries.findall("SItemPortLoadoutEntryParams"):
        record = entry_record(entry, db)
        port_name = entry.get("itemPortName", "")
        top = top_port or port_name
        if record is not None:
            ad = attach_def(record)
            if ad is not None and ad.get("Type") == "WeaponMining":
                found.append((top, port_def(holder, port_name) if holder is not None else None, record))
                continue
        children = entry.find("loadout/SItemPortLoadoutManualParams/entries")
        if children is not None:
            find_heads(children, record, db, top, found)


def seat_order(port: str) -> int:
    """Seats read left, right, then the rest, as the app names them (Left, Right, Middle)."""
    p = port.lower()
    return 0 if "left" in p else 1 if "right" in p else 2


def read_ship(record: ET.Element, db: Records, strings: dict[str, str]) -> dict | None:
    vehicle = component(record, "VehicleComponentParams")
    name = text(strings, vehicle.get("vehicleName")) if vehicle is not None else None
    loadout = component(record, "SEntityComponentDefaultLoadoutParams")
    entries = loadout.find("loadout/SItemPortLoadoutManualParams/entries") if loadout is not None else None
    if not name or entries is None:
        return None
    name = SPELLING.get(name, name)
    found: list = []
    find_heads(entries, record, db, None, found)
    if not found:
        return None
    found.sort(key=lambda f: seat_order(f[0]))
    seats = []
    for i, (top, port, head) in enumerate(found):
        ad = attach_def(head)
        size = int(num(port.get("MaxSize"))) if port is not None else int(num(ad.get("Size")))
        flags = (port.get("Flags", "") if port is not None else "").replace("$", "").split()
        seats.append({
            "name": "Head" if len(found) == 1 else f"Head {i + 1}",
            "size": size,
            "swappable": "editable" in flags and "uneditable" not in flags,
            "defaultHead": display_name(head, strings),
            "record": head,
        })
    return {"name": name, "seats": seats}


def build(records: Path, strings_path: Path, source: str) -> dict:
    strings = read_strings(strings_path)
    db = Records(records, ["entities/scitem/ships", "entities/scitem/weapons/devices"])
    scitem = records / "entities/scitem"

    ships = []
    for path in sorted((records / "entities/spaceships").glob("*.xml")):
        if SHIP_COPY.search(path.stem):
            continue
        ship = read_ship(db.load(path), db, strings)
        if ship and not any(s["name"] == ship["name"] for s in ships):
            ships.append(ship)
    carried = {id(seat.pop("record")) for ship in ships for seat in ship["seats"]}

    # Ship heads only: size 0 is the ROC and hand-held kind, whose power is on another scale. Two records can share
    # a name (the MPUV arm's laser is also called Arbor MH1); the one a ship carries wins, else the first.
    heads: dict[str, dict] = {}
    for path in sorted((scitem / "ships/weapons").glob("mining_laser_*.xml")):
        if NOT_GEAR.search(path.stem):
            continue
        record = db.load(path)
        head = read_head(record, strings)
        if not head or not head["name"] or head["size"] < 1:
            continue
        if head["name"] in heads and id(record) not in carried:
            print(f"skipped {path.name}: another record is already named {head['name']}", file=sys.stderr)
            continue
        heads[head["name"]] = head

    modules = []
    for path in sorted((scitem / "ships/utility/mining/miningarm").glob("mining_modules_*.xml")):
        if not re.match(r"mining_modules_(active|passive)_", path.stem) or NOT_GEAR.search(path.stem):
            continue
        module = read_module(db.load(path), strings)
        if module and module["name"]:
            modules.append(module)

    gadgets = []
    for path in sorted((scitem / "weapons/devices").glob("mining_gadget_*.xml")):
        if NOT_GEAR.search(path.stem):
            continue
        gadget = read_gadget(db.load(path), strings)
        if gadget and gadget["name"]:
            gadgets.append(gadget)

    known = set(heads)
    for ship in ships:
        for seat in ship["seats"]:
            if seat["defaultHead"] and seat["defaultHead"] not in known:
                raise SystemExit(f"{ship['name']}: default head {seat['defaultHead']} is not in the head list")

    heads = sorted(heads.values(), key=lambda h: (h["size"], h["name"]))
    modules.sort(key=lambda m: (m["kind"], m["name"]))
    ships.sort(key=lambda s: s["name"])
    return {"source": source, "heads": heads, "modules": modules, "gadgets": gadgets, "ships": ships}


def write(table: dict, out: Path) -> None:
    lines = ["{", f'  "source": {json.dumps(table["source"], ensure_ascii=False)},']
    keys = ["heads", "modules", "gadgets", "ships"]
    for k, key in enumerate(keys):
        lines.append(f'  "{key}": [')
        rows = [json.dumps(row, ensure_ascii=False) for row in table[key]]
        lines += [f"    {row}{',' if i < len(rows) - 1 else ''}" for i, row in enumerate(rows)]
        lines.append("  ]" + ("," if k < len(keys) - 1 else ""))
    lines.append("}")
    out.write_text("\n".join(lines) + "\n", encoding="utf-8", newline="\n")


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--records", required=True, type=Path, help="the libs/foundry/records folder unforge wrote")
    ap.add_argument("--strings", required=True, type=Path, help="Data/Localization/english/global.ini")
    ap.add_argument("--build", required=True, help='the game build, for the source line ("4.10.201.48085")')
    ap.add_argument("--out", required=True, type=Path)
    args = ap.parse_args()

    source = (f"Laser heads, modules, gadgets and ships extracted from Star Citizen's game files, build {args.build}. "
              "Game data belongs to Cloud Imperium Games.")
    table = build(args.records, args.strings, source)
    if not table["heads"] or not table["ships"]:
        print("no heads or no ships found: is --records the libs/foundry/records folder?", file=sys.stderr)
        return 1
    write(table, args.out)
    print(f"{args.out}: {len(table['heads'])} heads, {len(table['modules'])} modules, "
          f"{len(table['gadgets'])} gadgets, {len(table['ships'])} ships")
    return 0


if __name__ == "__main__":
    sys.exit(main())
