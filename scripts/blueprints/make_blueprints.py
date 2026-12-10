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
            # The item's name: "@item_Name..." when the record has one, else any "@item_..." key (a module's is "@item_Mining_Consumable_...").
            names = [n.attrib["Name"] for n in el.iter() if n.attrib.get("Name", "").startswith("@item_")]
            name_key = next((n for n in names if n.startswith("@item_Name")), names[0] if names else None)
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

TOKEN = re.compile(r"~mission\([^)]*\)")


# Localities whose files name several systems together; the game has no single name for them.
COMBINED_LOCALITIES = {
    "stantonandnyx": "Stanton and Nyx",
    "stantonandpyro": "Stanton and Pyro",
    "pyroandnyx": "Pyro and Nyx",
    "stantonpyronyx": "Stanton, Pyro and Nyx",
}


def lower_keys(strings: dict[str, str]) -> dict[str, str]:
    return {k.lower(): v for k, v in strings.items()}


def text_for(key: str | None, strings_lc: dict[str, str]) -> str | None:
    """The game text for an '@key' (or a plain value); None when there is no key or it is missing."""
    if not key:
        return None
    if key.startswith("@"):
        return strings_lc.get(key[1:].lower())
    return key


def read_tag_names(records: Path) -> dict[str, str]:
    """Tag name (lower case) -> tag id, from the game's tag database."""
    out: dict[str, str] = {}
    path = records / "tagdatabase" / "tagdatabase.tagdatabase.xml"
    if not path.exists():
        return out
    for el in ET.parse(path).getroot().iter():
        name, ref = el.attrib.get("tagName"), el.attrib.get("__ref")
        if name and ref:
            out[name.lower()] = ref.lower()
    return out


def read_org_strings(records: Path) -> dict[str, dict[str, str]]:
    """Organisation file stem -> (tag id -> '@key') for the mission text each organisation uses."""
    out: dict[str, dict[str, str]] = {}
    for path in (records / "missiondata" / "pu_organizations").rglob("*.xml"):
        tags: dict[str, str] = {}
        for el in ET.parse(path).getroot().iter("MissionStringVariant"):
            tag, string = el.attrib.get("tag"), el.attrib.get("string")
            if tag and string:
                tags.setdefault(tag.lower(), string)
        out[path.stem.lower()] = tags
    return out


def resolve_title(value: str | None, strings_lc, tag_ids, org_tags, org_hints: list[str]) -> str | None:
    """A contract's title in plain text. Titles that name a tag are looked up in the contractor's own text."""
    text = text_for(value, strings_lc)
    if text is None:
        return None
    m = re.fullmatch(r"~mission\(Contractor\|(\w+)\)", text)
    if m:
        tag = tag_ids.get(m.group(1).lower())
        key = None
        for stem in org_hints + list(org_tags):
            key = org_tags.get(stem, {}).get(tag or "")
            if key:
                break
        text = text_for(key, strings_lc) if key else None
        if text is None:
            return None
    text = TOKEN.sub("\u2026", text).strip()  # runtime tokens, such as the target, are filled in by the game
    return text or None


def mission_tables(records: Path, strings: dict[str, str]) -> tuple[list[dict], list[dict], list[str]]:
    """
    The missions that pay out a blueprint (one row per contract and reward pool) and the reward pools they draw from.
    Chance is the chance the mission pays out from that pool at all; a blueprint's own odds are chance / pool size.
    """
    strings_lc = lower_keys(strings)
    tag_ids = read_tag_names(records)
    org_tags = read_org_strings(records)

    # Locality id -> the name a player sees. Pyro's sub-regions are named only by letter in the files.
    localities: dict[str, str] = {}
    for path in (records / "missiondata" / "pu_missionlocality").rglob("*.xml"):
        root = read_root(path)
        if root is None or not root.get("__ref"):
            continue
        stem = path.stem.lower()
        if path.parent.name.lower() == "pyro_regions" and stem.startswith("region") and len(stem) == 7:
            localities[root.get("__ref").lower()] = f"Pyro region {stem[-1].upper()}"
        else:
            localities[root.get("__ref").lower()] = COMBINED_LOCALITIES.get(stem) or strings_lc.get(stem) or stem.replace("_", " ").capitalize()

    # Rank id -> (name, minimum reputation). The game's own minimum orders the ranks.
    standings: dict[str, tuple[str, float]] = {}
    for path in (records / "reputation" / "standings").rglob("*.xml"):
        root = read_root(path)
        if root is not None and root.get("__ref"):
            name = text_for(root.get("displayName"), strings_lc) or path.stem
            standings[root.get("__ref").lower()] = (name, float(root.get("minReputation", 0) or 0))

    pools: dict[str, list[str]] = {}
    for path in (records / "crafting" / "blueprintrewards").rglob("*.xml"):
        root = read_root(path)
        if root is None or not root.get("__ref"):
            continue
        members = [r.attrib.get("blueprintRecord", "").lower() for r in root.iter("BlueprintReward")]
        pools[root.get("__ref").lower()] = [m for m in members if m]

    missions: list[dict] = []
    used_pools: set[str] = set()
    ranks_seen: dict[str, float] = {}
    contracts = records / "contracts"
    for path in contracts.rglob("*.xml"):
        raw = path.read_bytes()
        if b"blueprintPool=" not in raw:
            continue
        root = ET.fromstring(raw)
        parent = {child: el for el in root.iter() for child in el}
        rel_parts = [p.lower() for p in path.relative_to(contracts).parts]
        giver = giver_of(path.relative_to(contracts).as_posix())
        for contract in root.iter():
            if strip_ns(contract.tag) not in ("CareerContract", "Contract"):
                continue
            rewards = list(contract.iter("BlueprintRewards"))
            if not rewards:
                continue
            # Parameters the contract may inherit from the generator that holds it.
            handler = contract
            while handler in parent and not strip_ns(handler.tag).startswith("ContractGeneratorHandler"):
                handler = parent[handler]
            h_params = handler.find("contractParams") if handler is not contract else None
            def param(name: str) -> str | None:
                for scope in (contract, h_params):
                    if scope is None:
                        continue
                    for p in scope.iter("ContractStringParam"):
                        if p.attrib.get("param") == name:
                            return p.attrib.get("value")
                return None
            title = resolve_title(param("Title"), strings_lc, tag_ids, org_tags, rel_parts)
            if title is None:
                title = (contract.attrib.get("debugName") or path.stem).replace("_", " ")
            contractor = text_for(param("Contractor"), strings_lc) or giver
            locality = contract.find(".//ContractPrerequisite_Locality")
            regions = []
            if locality is not None:
                name = localities.get(locality.attrib.get("localityAvailable", "").lower())
                if name:
                    regions.append(name)
            standing = standings.get(contract.attrib.get("minStanding", "").lower())
            rank = standing[0] if standing else None
            if standing:
                ranks_seen[standing[0]] = standing[1]
            contract_id = (contract.attrib.get("id") or contract.attrib.get("debugName") or path.stem).lower()
            for br in rewards:
                pool = br.attrib.get("blueprintPool", "").lower()
                if not pool:
                    continue
                used_pools.add(pool)
                missions.append({
                    "id": f"{contract_id}:{pool[:8]}",
                    "contractor": contractor,
                    "title": title,
                    "rank": rank,
                    "regions": regions,
                    "chance": float(br.attrib.get("chance", 1)),
                    "pool": pool,
                })

    pool_rows = [{"id": pid, "blueprints": pools[pid]} for pid in sorted(used_pools) if pid in pools]
    rank_order = [name for name, _ in sorted(ranks_seen.items(), key=lambda kv: kv[1])]
    return missions, pool_rows, rank_order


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
            game_name = entity_name(strings, entity)
            name = game_name or path.stem
            name_from_file = game_name is None  # the game names nothing: the name is the file's, shown last and greyed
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
                "nameFromFile": name_from_file,
                "isDefault": False,
                "sources": sorted(sources.get(bp_id.lower(), set())),
                "slots": slots,
            })

    if not blueprints:
        raise ShapeError("no blueprints found")
    missions, pool_rows, rank_order = mission_tables(records, strings)
    return {
        "source": (f"Star Citizen {build_id} game files, read by scripts/blueprints/make_blueprints.py. "
                   "Figures belong to Cloud Imperium Games. A blueprint with no reward pool is marked noKnownSource; "
                   "the eight starting blueprints are not marked (the game files do not say which they are)."),
        "properties": sorted(used_properties.values(), key=lambda p: p["key"]),
        "blueprints": blueprints,
        "ranks": rank_order,
        "pools": pool_rows,
        "missions": missions,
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
