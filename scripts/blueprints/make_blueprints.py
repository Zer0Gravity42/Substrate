"""Builds Substrate's blueprint data (src/Mining.Core/Data/blueprints.json) from Star Citizen's own game files.

Input is the game database as XML, the way unforge writes it out of Data.p4k's Game2.dcb (the folder that holds
libs/foundry/records), and the English strings file (Data/Localization/english/global.ini). Run it through
scripts/Update-Blueprints.ps1, which extracts both for you; or by hand:

    python -I make_blueprints.py --records <...>/Data/libs/foundry/records --strings <...>/global.ini
                                 --build "4.10.201.48085" --out src/Mining.Core/Data/blueprints.json

What is read:
  blueprints  crafting/blueprints/**: craft time, the slots (each one ingredient, its quantity, its minimum quality) and
              the modifiers each slot's quality gives to a property (linear bands, and whole-pip bands).
  names       the product's entity: its name key (strings) and its entity file (for the kind).
  ingredients resource types (resourcetypedatabase.xml) for ores; item entities for items.
  rewards     crafting/blueprintrewards and blueprintmissionpools: a blueprint in any pool is "has a known source".

Stops with an error (and writes nothing) on a shape it does not know: a slot with more than one option, an unknown
cost or modifier type, a blueprint with no record id. The game data belongs to Cloud Imperium Games.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
import xml.etree.ElementTree as ET
from collections import Counter
from typing import NamedTuple
from pathlib import Path

ATTR_NOISE = {"__type", "__polymorphicType", "__path", "__team", "__ref"}

# Properties whose number going down is the good direction.
LOWER_IS_BETTER = re.compile(r"(recoil|spread|fuelrequirement)", re.IGNORECASE)

# Kinds by the entity's folder under entities/scitem/ (first match wins). A file name can say more: a mining laser head
# sits among the other ship weapons.
KINDS = [
    ("characters/human", "Armour"),
    ("weapons/fps_weapons", "Weapons"),
    ("weapons/magazines", "Ammunition"),
    ("ships/weapons/mining_laser", "Mining laser"),
    ("ships/weapons", "Weapons"),
    ("ships/powerplant", "Power plant"),
    ("ships/cooler", "Cooler"),
    ("ships/shieldgenerator", "Shield"),
    ("ships/radar", "Radar"),
    ("ships/quantumdrive", "Quantum drive"),
    ("ships/utility/mining", "Mining module"),
    ("ships/fuelnozzle", "Fuel nozzle"),
]

# Who gives a mission reward, by the folder or file under contracts/contractgenerator. Anything not listed is shown as its folder name.
GIVERS = {
    "mercenary_guild": "Mercenary guild",
    "thecouncil_guild": "The Council",
    "unitedresourceworkers_guild": "United Resource Workers",
    "academyofsciences_guild": "Academy of Sciences",
    "interstellartransport_guild": "Interstellar Transport",
    "missionproviders": "Mission providers",
    "thebackpocket": "The Backpocket",
    "thecollector": "The Collector",
}

SIZED_KINDS = {"Shield", "Cooler", "Radar", "Quantum drive", "Power plant", "Mining laser"}


class ShapeError(Exception):
    pass


# Items whose name is not in the strings file: named from their file, and counted in the summary.
NAME_FALLBACKS: list[str] = []
# Generic dismantle recipes: skipped, counted in the summary.
GENERIC_SKIPPED: list[str] = []


def local(tag: str) -> str:
    """The record type: the part of the tag before the dot (CraftingCost_Resource stays whole; ResourceType.X becomes ResourceType)."""
    return tag.split(".", 1)[0]


def strip_ns(tag: str) -> str:
    return tag.split("}", 1)[-1]


def load_strings(path: Path) -> dict[str, str]:
    out: dict[str, str] = {}
    for line in path.read_text(encoding="utf-8", errors="ignore").splitlines():
        if "=" not in line:
            continue
        key, value = line.split("=", 1)
        key = key.split(",", 1)[0]
        out.setdefault(key, value)
    return out


def text_of(strings: dict[str, str], key: str | None) -> str | None:
    if not key:
        return None
    key = key[1:] if key.startswith("@") else key
    if key.startswith("LOC_") or key == "":
        return None
    return strings.get(key)


def records_in(root: ET.Element) -> list[ET.Element]:
    """A file holds one record as its root (blueprints, entities, properties) or a list of records under a root (the
    resource types)."""
    return [root] if root.attrib.get("__ref") else list(root)


class EntityRef(NamedTuple):
    """What the page needs from an entity record: its name key (the first item name under it), its Size, and its file."""
    name_key: str | None
    size: int | None
    path: Path


def entity_name(strings: dict[str, str], entity: EntityRef | None) -> str | None:
    return text_of(strings, entity.name_key) if entity is not None and entity.name_key else None


def read_root(path: Path) -> ET.Element | None:
    try:
        return ET.parse(path).getroot()
    except ET.ParseError:
        return None


def index_records(records: Path) -> dict[str, EntityRef]:
    """Entity records by id. Only the entity folder is read, and only the name and size are kept (the trees are dropped as
    each file is read, so the whole game's entities fit in memory)."""
    index: dict[str, EntityRef] = {}
    for path in (records / "entities").rglob("*.xml"):
        root = read_root(path)
        if root is None:
            continue
        for el in records_in(root):
            ref = el.attrib.get("__ref")
            if not ref or ref in index:
                continue
            name_key = next((n.attrib["Name"] for n in el.iter() if n.attrib.get("Name", "").startswith("@item_Name")), None)
            size_text = el.attrib.get("Size")
            size = int(size_text) if size_text and size_text.isdigit() else None
            index[ref] = EntityRef(name_key, size, path)
    return index


def parse_time(el: ET.Element | None) -> int:
    if el is None:
        return 0
    a = el.attrib
    return int(a.get("days", 0)) * 86400 + int(a.get("hours", 0)) * 3600 + int(a.get("minutes", 0)) * 60 + int(a.get("seconds", 0))


def quality_band(value_el: ET.Element) -> tuple[bool, dict]:
    kind = strip_ns(value_el.attrib.get("__polymorphicType", value_el.tag))
    a = value_el.attrib
    if kind == "CraftingGameplayPropertyModifierValueRange_Linear":
        return False, {
            "start": int(a["startQuality"]), "end": int(a["endQuality"]),
            "atStart": float(a["modifierAtStart"]), "atEnd": float(a["modifierAtEnd"]),
        }
    if kind == "CraftingGameplayPropertyModifierValueRange_LinearIntegerAdditive":
        return True, {
            "start": int(a["startQuality"]), "end": int(a["endQuality"]),
            "atStart": float(a["additiveModifierAtStart"]), "atEnd": float(a["additiveModifierAtEnd"]),
        }
    raise ShapeError(f"unknown modifier range type: {kind}")


def modifiers_of(context: ET.Element | None) -> list[ET.Element]:
    """The CraftingGameplayPropertyModifierCommon elements under a slot's context, if any."""
    if context is None:
        return []
    return [m for m in context.iter() if strip_ns(m.tag) == "CraftingGameplayPropertyModifierCommon"]


def giver_of(rel: str) -> str:
    """The name of who gives a contract, from its path under contracts/ (contractgenerator/<guild>/... or contractgenerator/<file>.xml)."""
    parts = rel.split("/")
    if len(parts) >= 2 and parts[0] == "contractgenerator":
        key = parts[1] if len(parts) > 2 else parts[1].removesuffix(".xml")
    else:
        key = parts[0]
    return GIVERS.get(key, key.replace("_", " ").capitalize())


def pool_givers(records: Path) -> dict[str, set[str]]:
    """Reward pool id -> the givers whose contract files name that pool."""
    out: dict[str, set[str]] = {}
    contracts = records / "contracts"
    if not contracts.exists():
        return out
    for path in contracts.rglob("*.xml"):
        text = path.read_text(encoding="utf-8", errors="ignore")
        pools = set(re.findall(r'blueprintPool="([0-9a-f-]{36})"', text))
        if not pools:
            continue
        giver = giver_of(path.relative_to(contracts).as_posix())
        for pool in pools:
            out.setdefault(pool, set()).add(giver)
    return out


def build(records: Path, strings: dict[str, str], build_id: str) -> dict:
    index = index_records(records)
    givers = pool_givers(records)

    # Resource types: ore ids -> display names.
    resource_names: dict[str, str] = {}
    rtdb = read_root(records / "resourcetypedatabase" / "resourcetypedatabase.xml")
    if rtdb is None:
        raise ShapeError("resourcetypedatabase.xml not found or unreadable")
    for el in records_in(rtdb):
        ref = el.attrib.get("__ref")
        name = text_of(strings, el.attrib.get("displayName"))
        if ref and name:
            resource_names[ref] = name

    # Property definitions: ref -> (key from the file name, display name).
    properties: dict[str, dict] = {}
    for path in (records / "crafting" / "craftedproperties").glob("*.xml"):
        root = read_root(path)
        if root is None:
            continue
        for el in records_in(root):
            ref = el.attrib.get("__ref")
            if not ref:
                continue
            key = path.stem
            name = text_of(strings, el.attrib.get("propertyName")) or key
            properties[ref] = {"key": key, "name": name, "lowerIsBetter": bool(LOWER_IS_BETTER.search(key))}

    # Reward pools: every blueprint record named in any pool has a known source.
    rewarded: set[str] = set()
    sources: dict[str, set[str]] = {}
    for folder in ("blueprintrewards", "blueprintmissionpools"):
        for path in (records / "crafting" / folder).rglob("*.xml"):
            text = path.read_text(encoding="utf-8", errors="ignore")
            pool_ids = re.findall(r'__ref="([0-9a-f-]{36})" __path="[^"]*" __team="[^"]*"', text)
            blueprint_ids = re.findall(r'blueprintRecord="([0-9a-f-]{36})"', text)
            rewarded.update(blueprint_ids)
            for pool in pool_ids[:1]:
                for bp in blueprint_ids:
                    sources.setdefault(bp.lower(), set()).update(givers.get(pool, set()))

    used_properties: dict[str, dict] = {}
    blueprints: list[dict] = []
    bp_dir = records / "crafting" / "blueprints"
    for path in sorted(bp_dir.rglob("*.xml")):
        root = read_root(path)
        if root is None:
            continue
        for rec in records_in(root):
            if not strip_ns(rec.tag).startswith("CraftingBlueprintRecord"):
                continue
            bp_id = rec.attrib.get("__ref")
            if not bp_id:
                raise ShapeError(f"{path.name}: no record id")
            bp = rec.find("blueprint/CraftingBlueprint")
            if bp is None:
                if rec.find("blueprint/GenericCraftingBlueprint") is not None:
                    GENERIC_SKIPPED.append(path.name)  # dismantle recipes: not something a player crafts
                    continue
                raise ShapeError(f"{path.name}: no CraftingBlueprint")

            product_ref = bp.find("processSpecificData/CraftingProcess_Creation")
            product_ref = product_ref.attrib.get("entityClass") if product_ref is not None else None
            entity = index.get(product_ref) if product_ref else None
            name = entity_name(strings, entity) or path.stem
            kind, size = kind_and_size(entity, path)

            tiers = bp.findall("tiers/CraftingBlueprintTier")
            if len(tiers) != 1:
                raise ShapeError(f"{path.name}: expected one tier, got {len(tiers)}")
            recipe = tiers[0].find("recipe/CraftingRecipe/costs/CraftingRecipeCosts")
            if recipe is None:
                raise ShapeError(f"{path.name}: no recipe costs")
            seconds = parse_time(recipe.find("craftTime/TimeValue_Partitioned"))

            slots = []
            mandatory = recipe.find("mandatoryCost/CraftingCost_Select")
            if mandatory is None:
                raise ShapeError(f"{path.name}: no mandatory cost")
            for slot in mandatory.findall("options/CraftingCost_Select"):
                slots.append(read_slot(slot, path, index, strings, resource_names, properties, used_properties))

            blueprints.append({
                "id": bp_id.lower(),
                "name": name,
                "type": kind,
                "subtype": f"size{size}" if size is not None and kind in SIZED_KINDS else None,
                "maker": None,
                "seconds": seconds,
                "noKnownSource": bp_id.lower() not in {r.lower() for r in rewarded},
                "isDefault": False,
                "sources": sorted(sources.get(bp_id.lower(), set())),
                "slots": slots,
            })

    if not blueprints:
        raise ShapeError("no blueprints found")
    return {
        "source": (f"Star Citizen {build_id} game files, read by scripts/blueprints/make_blueprints.py. "
                   "Figures belong to Cloud Imperium Games. A blueprint with no reward pool is marked noKnownSource; "
                   "the eight starting blueprints are not marked (the game files do not say which they are)."),
        "properties": sorted(used_properties.values(), key=lambda p: p["key"]),
        "blueprints": blueprints,
    }


def kind_and_size(entity: EntityRef | None, bp_path: Path) -> tuple[str, int | None]:
    if entity is None:
        return ("Other", None)
    rel = entity.path.as_posix()
    marker = "entities/scitem/"
    at = rel.find(marker)
    tail = rel[at + len(marker):] if at >= 0 else rel
    kind = next((label for prefix, label in KINDS if prefix in tail), "Other")
    return (kind, entity.size)


def read_slot(slot: ET.Element, path: Path, index: dict[str, EntityRef], strings, resource_names, properties, used_properties) -> dict:
    options = slot.findall("options/*")
    if len(options) != 1:
        raise ShapeError(f"{path.name}: slot has {len(options)} options (expected 1)")
    option = options[0]
    kind = strip_ns(option.tag)
    name = text_of(strings, slot.find("nameInfo").attrib.get("displayName") if slot.find("nameInfo") is not None else None) or ""

    if kind == "CraftingCost_Resource":
        ref = option.attrib.get("resource", "")
        ingredient = resource_names.get(ref)
        if ingredient is None:
            raise ShapeError(f"{path.name}: resource {ref} has no name")
        scu = option.find("quantity/SStandardCargoUnit")
        quantity = float(scu.attrib["standardCargoUnits"]) if scu is not None else 0.0
        is_ore = True
        min_quality = int(option.attrib.get("minQuality", 0))
    elif kind == "CraftingCost_Item":
        ref = option.attrib.get("entityClass", "")
        ingredient = entity_name(strings, index.get(ref))
        if ingredient is None:
            entry = index.get(ref)
            ingredient = display_from_file((entry.path.stem if entry else ref).replace("_", " "))
            NAME_FALLBACKS.append(ref)
        quantity = float(option.attrib.get("quantity", 1))
        is_ore = False
        min_quality = int(option.attrib.get("minQuality", 0))
    else:
        raise ShapeError(f"{path.name}: unknown cost type {kind}")

    effects = []
    for mod in modifiers_of(slot.find("context")):
        prop = properties.get(mod.attrib.get("gameplayPropertyRecord", ""))
        if prop is None:
            continue  # a modifier for a property the game does not name: left out
        used_properties.setdefault(prop["key"], prop)
        bands = []
        additive = False
        for value in mod.findall("valueRanges/*"):
            is_add, band = quality_band(value)
            additive = additive or is_add
            bands.append(band)
        if bands:  # a modifier with no value ranges changes nothing
            effects.append({"property": prop["key"], "additive": additive, "bands": bands})
    return {
        "name": name,
        "ingredient": ingredient,
        "isOre": is_ore,
        "quantity": quantity,
        "minQuality": min_quality,
        "effects": effects,
    }


HARVESTABLE = re.compile(r"^harvestable (?:mineral|ore|trophy) 1h (.+)$")


def display_from_file(stem: str) -> str:
    """A name from a file, for items the game gives no name: "harvestable mineral 1h sadaryx" reads "Sadaryx", and
    "harvestable ore 1h saldyniumore" reads "Saldynium ore". Only the prefix and the ore suffix are changed."""
    m = HARVESTABLE.match(stem.strip().lower())
    if not m:
        return stem
    rest = m.group(1)
    if rest.endswith("ore") and len(rest) > 3:
        return rest[:-3].capitalize() + " ore"
    return rest[:1].upper() + rest[1:]


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--records", required=True, type=Path)
    ap.add_argument("--strings", required=True, type=Path)
    ap.add_argument("--build", required=True)
    ap.add_argument("--out", required=True, type=Path)
    ap.add_argument("--dry-run", action="store_true", help="print a summary instead of writing")
    args = ap.parse_args()

    try:
        data = build(args.records, load_strings(args.strings), args.build)
    except ShapeError as e:
        print(f"make_blueprints: {e}", file=sys.stderr)
        return 1

    if args.dry_run:
        kinds = Counter(b["type"] for b in data["blueprints"])
        print(f"{len(data['blueprints'])} blueprints, {len(data['properties'])} properties")
        print("kinds:", dict(kinds))
        print("noKnownSource:", sum(1 for b in data["blueprints"] if b["noKnownSource"]))
        print("items named from their file:", len(NAME_FALLBACKS))
        print("generic dismantle recipes skipped:", len(GENERIC_SKIPPED))
        return 0

    args.out.write_text(json.dumps(data, indent=1, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {len(data['blueprints'])} blueprints to {args.out}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
