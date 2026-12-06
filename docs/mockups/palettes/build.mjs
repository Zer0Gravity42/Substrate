// Builds the palette mock-ups: one page per palette, index.html and README.md.
// Run from this folder:  node build.mjs
// Reads the real icons from ../icons. Writes only into this folder. Pages make no network requests.

import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const iconDir = join(here, "..", "icons");

// ------------------------------------------------------------------ palettes

const palettes = [
  {
    id: "lilac", file: "palette-1-lilac.html", name: "Lilac",
    idea: "Today's colours, tidied: one gold for seam and quality, a slightly stronger line, muted text lifted so it passes on every surface, overlay lilac lifted to pass on light game areas (today's #A9A3F7 is 4.2:1 there).",
    fits: "Keeps the current app and overlay as they are; lowest-risk change. The lilac also matches the game's number column.",
    t: {
      bg: "#15161B", rail: "#101115", card: "#1D1F26", raised: "#262935", field: "#23252E", line: "#343745",
      text: "#DCE0EA", muted: "#9096A7", accent: "#A9A3F7", onAccent: "#18153A", seam: "#FBC02D", focus: "#A9A3F7",
      good: "#5FC08C", warn: "#E2B65A", bad: "#EC7480", unsure: "#8EC5E8", gold: "#FBC02D", onGold: "#1B1406",
      legendary: "#F5973A", epic: "#C58AF9", rare: "#5AA2F8", uncommon: "#8CCF52", common: "#E3E6EC", ground: "#9298A6",
      logo: "#ECECEC", ovText: "#DCEEFF", ovFigure: "#B9B4FA", ovBad: [176, 52, 72, .84],
    },
  },
  {
    id: "graphite", file: "palette-2-graphite-gold.html", name: "Graphite Gold",
    idea: "Neutral graphite that matches the logo tile (#121212). No coloured accent: white for actions and headings, gold only for the seam and quality hits.",
    fits: "The quietest option. Rarity and status colours stand out most, because nothing else in the window is coloured.",
    t: {
      bg: "#121212", rail: "#0C0C0C", card: "#1A1A1B", raised: "#242426", field: "#1F1F21", line: "#333336",
      text: "#ECECEC", muted: "#9D9DA4", accent: "#F2F2F2", onAccent: "#121212", seam: "#FBC02D", focus: "#FFFFFF",
      good: "#66BB6A", warn: "#F2A65A", bad: "#EF6F6C", unsure: "#90CAF9", gold: "#FBC02D", onGold: "#1A1405",
      legendary: "#FF8A1F", epic: "#B47CFF", rare: "#4DA0FF", uncommon: "#7BC74D", common: "#E8E8E8", ground: "#94949A",
      logo: "#ECECEC", ovText: "#E6E6E6", ovFigure: "#FFFFFF", ovBad: [178, 50, 54, .86],
    },
  },
  {
    id: "foundry", file: "palette-3-foundry.html", name: "Foundry",
    idea: "Warm industrial: warm charcoal surfaces, warm off-white text and a copper accent, like worn metal under work lights.",
    fits: "Feels like a tool for a hauling and refining crew. Trade-off: copper sits near Legendary orange, so Legendary is pushed to a purer orange.",
    t: {
      bg: "#161412", rail: "#100E0C", card: "#1F1C18", raised: "#29251F", field: "#24201B", line: "#3B352D",
      text: "#EEE7DC", muted: "#A69A8A", accent: "#E0906A", onAccent: "#200F06", seam: "#FBC02D", focus: "#F2B48F",
      good: "#79C28A", warn: "#EDB95A", bad: "#F0707A", unsure: "#9CC5E0", gold: "#FBC02D", onGold: "#1F1503",
      legendary: "#FF8A1C", epic: "#C08AF5", rare: "#5EA4F5", uncommon: "#96CC57", common: "#E6E1D8", ground: "#A09686",
      logo: "#EEE7DC", ovText: "#F2E9DC", ovFigure: "#F0AE86", ovBad: [176, 50, 62, .86],
    },
  },
  {
    id: "deepspace", file: "palette-4-deep-space.html", name: "Deep Space",
    idea: "Cool space: blue-black surfaces and a clear cyan accent, close to a ship display. Unsure turns lavender so it never looks like the accent.",
    fits: "Sits closest to the game's own blue HUD, so the overlay and the window feel like one product.",
    t: {
      bg: "#0D1118", rail: "#090C12", card: "#141A23", raised: "#1C2430", field: "#18202A", line: "#29333F",
      text: "#DDE6F1", muted: "#8E9BAE", accent: "#5CCFE6", onAccent: "#03161C", seam: "#FBC02D", focus: "#5CCFE6",
      good: "#5FCB94", warn: "#E7BB5E", bad: "#F27A87", unsure: "#C4B5FD", gold: "#FBC02D", onGold: "#1B1406",
      legendary: "#FF9B3F", epic: "#B98CFF", rare: "#5596FF", uncommon: "#88D45C", common: "#E3EAF3", ground: "#8996A8",
      logo: "#DDE6F1", ovText: "#DCEEFF", ovFigure: "#7FDDF0", ovBad: [170, 48, 74, .86],
    },
  },
  {
    id: "steel", file: "palette-5-steel.html", name: "Steel",
    idea: "Cool and quiet: slate surfaces and a pale steel-blue accent with low saturation, like a plain work dashboard.",
    fits: "Long sessions with the window open on a second screen: calm, low contrast between surfaces, colour kept for data.",
    t: {
      bg: "#131518", rail: "#0E1012", card: "#1B1E22", raised: "#24282D", field: "#202327", line: "#33383F",
      text: "#E4E7EB", muted: "#989FA9", accent: "#9DB8D6", onAccent: "#0F1925", seam: "#FBC02D", focus: "#9DB8D6",
      good: "#6DC391", warn: "#E0B860", bad: "#E87878", unsure: "#B9AEEB", gold: "#FBC02D", onGold: "#1B1406",
      legendary: "#FF9433", epic: "#BC86F7", rare: "#4C98FF", uncommon: "#84CC52", common: "#E4E7EB", ground: "#969CA6",
      logo: "#E4E7EB", ovText: "#E0E8F0", ovFigure: "#B5CCE6", ovBad: [170, 52, 60, .86],
    },
  },
];

// The game stand-in behind the overlay (same for every palette) and the overlay's fixed colours.
const GAME = "#0B2433";       // dark teal-blue base
const GAME_LIGHT = "#1C4A5E"; // lightest flat area in the scene (worst case for light text)
const HUD = "#D58037";        // default ship HUD colour (the game's, not ours)
const GREY_PILL = [128, 134, 146, .5];
const PILL_TEXT = "#FFFFFF";

const tokenInfo = [
  ["bg", "Window background"], ["rail", "Module rail"], ["card", "Card"], ["raised", "Raised card, selected row, hover"],
  ["field", "Input field, bar track"], ["line", "Borders and rules"], ["text", "Body text and figures"],
  ["muted", "Labels, hints, units"], ["accent", "Headings, primary button, selected list row, bars"],
  ["onAccent", "Text on accent fill"], ["seam", "Selected page (rail), badges"], ["focus", "Keyboard focus ring"],
  ["good", "Good"], ["warn", "Warning"], ["bad", "Bad"], ["unsure", "Unsure: dashed outline only, never filled"],
  ["gold", "Quality hit"], ["onGold", "Text on gold fill"],
  ["legendary", "Rarity: Legendary"], ["epic", "Rarity: Epic"], ["rare", "Rarity: Rare"],
  ["uncommon", "Rarity: Uncommon"], ["common", "Rarity: Common"], ["ground", "Ground / hand minables"],
  ["logo", "Logo upper layers"], ["ovText", "Overlay: words"], ["ovFigure", "Overlay: SCU figures"],
];

// ------------------------------------------------------------------ colour maths (same formula as the page script)

const hex2rgb = (h) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16));
const rgb2hex = (c) => "#" + c.map((v) => Math.round(v).toString(16).padStart(2, "0")).join("").toUpperCase();
const lin = (v) => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
const lum = (h) => { const [r, g, b] = hex2rgb(h); return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b); };
const ratio = (a, b) => { const x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); };
const over = ([r, g, b, a], base) => { const B = hex2rgb(base); return rgb2hex([r, g, b].map((v, i) => v * a + B[i] * (1 - a))); };
const rgba = ([r, g, b, a]) => `rgba(${r},${g},${b},${a})`;
const withA = (h, a) => { const [r, g, b] = hex2rgb(h); return [r, g, b, a]; };

// Which text colour is used on which background, and the minimum it needs.
const SURF = ["bg", "rail", "card", "raised", "field"];
const matrixRows = [
  ["text", SURF, 4.5], ["muted", SURF, 4.5], ["accent", ["bg", "card", "raised", "field"], 4.5],
  ["good", ["card", "raised"], 4.5], ["warn", ["card", "raised"], 4.5], ["bad", ["card", "raised"], 4.5],
  ["unsure", ["card", "raised"], 4.5], ["gold", ["card", "raised"], 4.5],
  ["legendary", ["card", "raised"], 4.5], ["epic", ["card", "raised"], 4.5], ["rare", ["card", "raised"], 4.5],
  ["uncommon", ["card", "raised"], 4.5], ["common", ["card", "raised"], 4.5], ["ground", ["card", "raised"], 4.5],
];

function specialPairs(t) {
  const wash = over(withA(t.gold, .17), GAME);
  const bad = over(t.ovBad, GAME);
  const grey = over(GREY_PILL, GAME);
  return [
    ["onAccent on accent", "button text", t.onAccent, t.accent, 4.5],
    ["onGold on gold", "quality tag, badge", t.onGold, t.gold, 4.5],
    ["seam on rail", "selected page edge (non-text)", t.seam, t.rail, 3],
    ["seam on raised", "selected page edge (non-text)", t.seam, t.raised, 3],
    ["focus on card", "focus ring (non-text)", t.focus, t.card, 3],
    ["focus on field", "focus ring (non-text)", t.focus, t.field, 3],
    ["accent on field", "percent bar fill (non-text)", t.accent, t.field, 3],
    ["ovText on game", "overlay words", t.ovText, GAME, 4.5],
    ["ovText on light game area", "overlay words, worst case", t.ovText, GAME_LIGHT, 4.5],
    ["ovFigure on game", "overlay SCU figure", t.ovFigure, GAME, 4.5],
    ["ovFigure on light game area", "overlay SCU figure, worst case", t.ovFigure, GAME_LIGHT, 4.5],
    ["legendary on game", "overlay top-ore tag", t.legendary, GAME, 4.5],
    ["gold on gold wash", "ringed quality figure (large)", t.gold, wash, 3],
    ["white on CANNOT MINE pill", "pill text", PILL_TEXT, bad, 4.5],
    ["white on Reading pill", "pill text", PILL_TEXT, grey, 4.5],
  ];
}

function results(p) {
  const out = [];
  for (const [fg, bgs, min] of matrixRows) for (const bg of bgs) out.push({ name: `${fg} on ${bg}`, r: ratio(p.t[fg], p.t[bg]), min });
  for (const [name, , f, b, min] of specialPairs(p.t)) out.push({ name, r: ratio(f, b), min });
  return out;
}

// ------------------------------------------------------------------ icons

const svgCache = {};
function svg(name, cls = "ico", dir = "icons") {
  const key = dir + "/" + name;
  if (!svgCache[key]) svgCache[key] = readFileSync(join(iconDir, dir, name + ".svg"), "utf8").trim();
  return svgCache[key].replace("<svg ", `<svg class="${cls}" aria-hidden="true" focusable="false" `);
}
const icon = (n, c) => svg(n, c ? "ico " + c : "ico");
const logo = () => svg("substrate-mark", "logo", "logo");

// ------------------------------------------------------------------ mock data (made up)

const TIERS = [
  ["legendary", "Legendary", [["Quantainium", 3170], ["Stileron", 3205], ["Riccite", 3240]]],
  ["epic", "Epic", [["Taranite", 3160], ["Bexalite", 3370], ["Gold", 3185]]],
  ["rare", "Rare", [["Laranite", 3280], ["Borase", 3425], ["Agricium", 3315]]],
  ["uncommon", "Uncommon", [["Hephaestanite", 3620], ["Titanium", 3045], ["Tungsten", 3465]]],
  ["common", "Common", [["Copper", 3000], ["Iron", 3090], ["Quartz", 3520]]],
  ["ground", "Ground / hand", [["Hadanite", 4000], ["Aphorite", 4000]]],
];
const n = (v) => v.toLocaleString("en-US");
const tag = (tier, label) => `<span class="tag t-${tier}"><i class="rd"></i>${label}</span>`;

// ------------------------------------------------------------------ page parts

function rail(selected) {
  const main = [["scan", "Scan", "scan"], ["refinery", "Refinery", "scu-cargo"], ["finder", "Ore Finder", "ore-crystal"],
    ["blueprints", "Blueprints", "module-chip"], ["notes", "Notes", "panel-found"]];
  const btn = ([id, title, ic]) =>
    `<div class="rb${id === selected ? " on" : ""}">${icon(ic)}${id === "notes" ? '<span class="badge">2</span>' : ""}<span>${title}</span></div>`;
  return `<nav class="rail">
      <div class="logo-wrap">${logo()}</div>
      ${main.map(btn).join("\n      ")}
      <div class="rail-foot">${btn(["settings", "Settings", "settings-gear"])}</div>
    </nav>`;
}

function strip(what, hint) {
  return `<div class="strip">
        <span class="dot good"></span><span class="what">${what}</span><span class="hint">${hint}</span>
        <span class="grow"></span>
        <span class="schip warn">${icon("alert-bell")}1 warning</span>
        <span class="schip">${icon("seat-mining")}Mining seat</span>
        <span class="schip">${icon("sound-on")}Sounds on</span>
      </div>`;
}

function scanPage() {
  const rows = [
    ["Quantainium", "legendary", 3170, 3, true],
    ["Taranite", "epic", 3160, 3, false],
    ["Gold", "epic", 3185, 3, false],
  ];
  const cluster = rows.map(([name, tier, base, hit, best]) => `<tr${best ? ' class="best"' : ""}>
              <td><i class="rd t-${tier}"></i>${name}</td>
              ${[1, 2, 3, 4, 5].map((x) => `<td class="num${x === hit ? (best ? " hit" : " near") : ""}">${n(base * x)}</td>`).join("")}
            </tr>`).join("\n            ");

  const chip = (name, tier, on) => `<span class="ochip${on ? " on" : ""}" style="--rc:var(--${tier})"><i class="rd t-${tier}"></i>${name}</span>`;

  return `<div class="scan">
        <div class="col">
          <section class="card">
            <div class="h">${icon("scan")}Scanned signature<span class="r">far scan 14:02:31 &middot; 2.4 km</span></div>
            <div class="sigrow">
              <div><div class="k">Signature</div><div class="bigfig">9,510</div></div>
              <div class="match">
                <div class="k">Probable match</div>
                <div class="mname">Quantainium <span class="x">x3</span></div>
                ${tag("legendary", "Legendary")}
              </div>
              <div class="pct">
                <div class="k">Match</div>
                <div class="pfig">86<span class="unit">%</span></div>
                <div class="bar"><i style="width:86%"></i></div>
              </div>
            </div>
            <div class="alts"><span class="k">Also possible</span>
              <span><i class="rd t-epic"></i>Taranite x3 <b>9 %</b></span>
              <span><i class="rd t-epic"></i>Gold x3 <b>5 %</b></span>
            </div>
          </section>
          <section class="card">
            <div class="h">${icon("composition")}Cluster<span class="r">signature by rock count</span></div>
            <table class="ctable">
              <tr><th>Ore</th><th class="num">x1</th><th class="num">x2</th><th class="num">x3</th><th class="num">x4</th><th class="num">x5</th></tr>
            ${cluster}
            </table>
            <div class="foot muted">9,510 is 3 rocks of Quantainium. Taranite and Gold x3 are within 50.</div>
          </section>
          <section class="card grow-card">
            <div class="h">${icon("reader-waiting")}Recent signatures</div>
            <table class="rtable">
              ${[["14:02:31", "9,510", "Quantainium", "x3", "legendary", "Legendary", "86 %"],
                 ["13:59:10", "6,740", "Bexalite", "x2", "epic", "Epic", "72 %"],
                 ["13:55:48", "3,280", "Laranite", "x1", "rare", "Rare", "91 %"],
                 ["13:51:02", "7,240", "Hephaestanite", "x2", "uncommon", "Uncommon", "64 %"],
                 ["13:47:30", "9,000", "Copper", "x3", "common", "Common", "88 %"]]
                .map(([tm, sig, ore, x, tier, lab, pc]) => `<tr><td class="muted">${tm}</td><td class="num">${sig}</td><td>${ore} <span class="muted">${x}</span></td><td>${tag(tier, lab)}</td><td class="num">${pc}</td></tr>`).join("\n              ")}
            </table>
          </section>
        </div>
        <div class="col">
          <section class="card">
            <div class="h">${icon("ore-crystal")}Target ores<span class="r">alert when found</span></div>
            <div class="chips">
              ${chip("Quantainium", "legendary", true)}
              ${chip("Taranite", "epic", true)}
              ${chip("Laranite", "rare", true)}
              ${chip("Hephaestanite", "uncommon", false)}
              ${chip("Quartz", "common", false)}
              <span class="ochip add">+ Add ore</span>
            </div>
            <div class="field focus"><span class="muted">Search ores</span><span class="caret"></span></div>
          </section>
          <section class="card">
            <div class="h">${icon("rock")}Last rock<span class="r">14:01:52</span></div>
            <div class="figs">
              <div><div class="k">Top ore</div><div class="fv">Quantainium <span class="unit">31 %</span></div></div>
              <div><div class="k">Quality</div><div class="fv gold">812 <span class="qtag">&#9670; HIT</span></div></div>
              <div><div class="k">Cargo</div><div class="fv">4.57 <span class="unit">SCU</span></div></div>
              <div><div class="k">Value</div><div class="fv">&asymp; 507K <span class="unit">aUEC</span></div></div>
            </div>
            <div class="btns"><span class="btn pri">${icon("marker-pin")}Mark rock</span><span class="btn">Clear</span></div>
          </section>
          <section class="card">
            <div class="h">${icon("panel-found")}Reader</div>
            <div class="rlines">
              <div class="rl good">${icon("reader-ok")}<span>Scan panel found</span><span class="r">13:58:20</span></div>
              <div class="rl warn">${icon("alert-bell")}<span>Ctrl+Alt+M is held by another program</span></div>
              <div class="rl bad">${icon("cannot-break")}<span>Cannot break solo</span><span class="r">needs 3 heads</span></div>
              <div class="rl unsure"><span class="ring"></span><span>Mass not confirmed: hold the scan</span></div>
            </div>
            <div class="foot muted">Mining seat &middot; 1920 &times; 1080 &middot; 2 reads a second</div>
          </section>
        </div>
      </div>`;
}

function finderPage() {
  const list = TIERS.map(([tier, label, ores]) => `<div class="tier t-${tier}"><i class="rd"></i>${label}<span class="cnt">${ores.length}</span></div>
            ${ores.map(([name, sig]) => `<div class="orow${name === "Quantainium" ? " sel" : ""}"><i class="rd t-${tier}"></i><span>${name}</span><span class="sig">${n(sig)}</span></div>`).join("\n            ")}`).join("\n            ");

  const places = [["Aaron Halo", "Stanton", 34], ["Yela belt", "Stanton", 21], ["Lyria", "Stanton", 16], ["Pyro I belt", "Pyro", 12], ["Daymar", "Stanton", 7]];
  const sells = [
    ["ARC-L1 refinery", "Stanton", "21,480", "12 min", ""],
    ["Area18 TDD", "Stanton", "21,120", "40 min", ""],
    ["Ruin Station", "Pyro", "22,900", "3 h", "best"],
    ["Levski TDD", "Nyx", "20,600", "2 d", "old"],
  ];
  return `<div class="finder">
        <section class="card olist">
          <div class="field"><span class="muted">Search ores or type a signature</span></div>
          <div class="list">
            ${list}
          </div>
        </section>
        <div class="col">
          <section class="card dhead">
            <div class="dtitle">Quantainium ${tag("legendary", "Legendary")}</div>
            <div class="dsub"><span class="k">Signature</span><b>3,170</b>
              <span class="k">Cluster</span>${[1, 2, 3, 4, 5].map((x) => `<span class="cx"><span class="muted">x${x}</span> ${n(3170 * x)}</span>`).join("")}
            </div>
          </section>
          <section class="card">
            <div class="h">${icon("marker-pin")}Where to find<span class="r">share of reported finds</span></div>
            <div class="places">
              ${places.map(([p, s, v]) => `<div class="pl"><span class="pn">${p}</span><span class="ps">${s}</span><span class="pb"><i style="width:${v / 34 * 100}%"></i></span><span class="pv">${v} %</span></div>`).join("\n              ")}
            </div>
          </section>
          <section class="card">
            <div class="h">${icon("value-coin")}Where to sell<span class="r">refined, per SCU</span></div>
            <table class="stable">
              <tr><th>Terminal</th><th>System</th><th class="num">Price / SCU</th><th class="num">Report</th></tr>
              ${sells.map(([tm, sys, pr, age, f]) => `<tr${f === "best" ? ' class="best"' : ""}><td>${tm}</td><td class="muted">${sys}</td><td class="num">${pr} <span class="unit">aUEC</span>${f === "best" ? ' <span class="btag">best</span>' : ""}</td><td class="num${f === "old" ? " old" : " muted"}">${age}${f === "old" ? " &middot; old" : ""}</td></tr>`).join("\n              ")}
            </table>
          </section>
        </div>
      </div>`;
}

function overlayFrame() {
  return `<div class="game">
      <svg class="scene" viewBox="0 0 1280 800" aria-hidden="true">
        <circle cx="140" cy="1010" r="520" fill="#0E2C3D"/>
        <polygon points="0,640 160,560 330,600 420,700 380,800 0,800" fill="#103245"/>
        <polygon points="160,560 250,520 330,600" fill="${GAME_LIGHT}"/>
        <polygon points="230,330 268,300 300,318 304,352 270,372 236,362" fill="#15394C"/>
        <polygon points="268,300 300,318 276,330" fill="#1A4255"/>
        <polygon points="470,250 520,232 548,262 528,296 484,292" fill="#123447"/>
        <polygon points="1060,640 1170,590 1280,610 1280,800 1040,800" fill="#103245"/>
        <polygon points="1170,590 1240,560 1280,610" fill="${GAME_LIGHT}"/>
        <polygon points="330,470 470,420 560,450 590,540 520,610 380,600 320,540" fill="#15394C"/>
        <polygon points="470,420 560,450 500,490" fill="${GAME_LIGHT}"/>
        <polygon points="380,600 320,540 400,540" fill="#103245"/>
      </svg>
      <div class="farmark" style="left:256px;top:318px"></div>
      <div class="ov pill grey" style="left:284px;top:322px">Reading&hellip;</div>

      <div class="gpanel">
        <div class="gh">SCAN RESULTS</div>
        <div class="gr"><span>MASS</span><b>18,402</b></div>
        <div class="gr"><span>RESISTANCE</span><b>32%</b></div>
        <div class="gr"><span>INSTABILITY</span><b>41.20</b></div>
        <div class="gsub">COMPOSITION</div>
        <div class="gr"><span>QUANTAINIUM</span><b>31.25%</b></div>
        <div class="gr"><span>QUARTZ</span><b>11.80%</b></div>
        <div class="gr"><span>INERT MATERIALS</span><b>56.95%</b></div>
        <div class="gsub">DIFFICULTY</div>
        <div class="gr"><span>IMPOSSIBLE</span><b></b></div>
      </div>

      <div class="ov top" style="left:640px;top:142px">
        <span class="k">Top ore</span><b>Quantainium</b>${tag("legendary", "Legendary")}<span class="k">&asymp;</span><b>507K</b><span class="k">AUEC</span>
      </div>
      <div class="ov note" style="left:1016px;top:390px"><b class="fig">4.57</b> SCU &asymp; <b>507K</b> AUEC <span class="qring">812</span></div>
      <div class="ov note" style="left:1016px;top:425px"><b class="fig">1.73</b> SCU &asymp; <b>3.9K</b> AUEC</div>
      <div class="ov pill bad" style="left:1016px;top:512px">${icon("cannot-break")}CANNOT MINE</div>
    </div>`;
}

function swatches(p) {
  const t = p.t;
  const cells = tokenInfo.map(([k, use]) => `<div class="sw"><span class="chipc" style="background:${t[k]}"></span><div><b>${k}</b> <code>${t[k]}</code><div class="use">${use}</div></div></div>`).join("\n        ");
  const head = SURF.map((s) => `<th><span class="mini" style="background:${t[s]}"></span>${s}<br><code>${t[s]}</code></th>`).join("");
  const rows = matrixRows.map(([fg, bgs, min]) => `<tr><th class="rowh"><span class="mini" style="background:${t[fg]}"></span>${fg} <code>${t[fg]}</code></th>${SURF.map((s) => bgs.includes(s)
    ? `<td class="cc" data-fg="${t[fg]}" data-bg="${t[s]}" data-min="${min}" style="background:${t[s]};color:${t[fg]}"><span class="sample">Aa 812</span><span class="ratio"></span><span class="res"></span></td>`
    : `<td class="na">&ndash;</td>`).join("")}</tr>`).join("\n          ");
  const special = specialPairs(t).map(([name, use, f, b, min]) => `<tr class="cc" data-fg="${f}" data-bg="${b}" data-min="${min}"><td>${name}</td><td class="muted2">${use}</td><td><span class="spl" style="background:${b};color:${f}">Aa 812</span></td><td><code>${f}</code> on <code>${b}</code></td><td class="ratio"></td><td>${min}:1</td><td class="res"></td></tr>`).join("\n          ");
  return `<div class="sheet">
      <div class="summary" id="summary">Checking contrast&hellip;</div>
      <h3>Tokens</h3>
      <div class="swgrid">
        ${cells}
        <div class="sw"><span class="chipc" style="background:${GAME}"></span><div><b>game</b> <code>${GAME}</code><div class="use">Game stand-in behind the overlay (not a token)</div></div></div>
        <div class="sw"><span class="chipc" style="background:${rgba(t.ovBad)}"></span><div><b>ovBad</b> <code>${rgba(t.ovBad)}</code><div class="use">Overlay CANNOT MINE pill fill</div></div></div>
      </div>
      <h3>Text on surfaces <span>body text needs 4.5:1. A dash means the pair is not used.</span></h3>
      <table class="matrix">
        <tr><th></th>${head}</tr>
          ${rows}
      </table>
      <h3>Other pairs <span>large figures and non-text parts need 3:1; overlay fills are blended over the game colour first</span></h3>
      <table class="pairs">
        <tr><th>Pair</th><th>Used for</th><th>Sample</th><th>Colours</th><th>Ratio</th><th>Needs</th><th>Result</th></tr>
          ${special}
      </table>
    </div>`;
}

// ------------------------------------------------------------------ styles

const CSS = String.raw`
* { box-sizing: border-box; }
body { margin: 0; background: #0A0A0B; color: #D6D8DE; font: 400 14px/1.4 Bahnschrift, "Segoe UI", system-ui, sans-serif; font-variant-numeric: tabular-nums; }
code { font: 12px Consolas, "Cascadia Mono", monospace; }

/* mock-up chrome, not part of the app */
.mock { position: sticky; top: 0; z-index: 50; display: flex; align-items: center; gap: 14px; height: 42px; padding: 0 20px; background: #070708; border-bottom: 1px solid #25252A; color: #9A9AA2; font-size: 13px; white-space: nowrap; }
.mock b { color: #F0F0F0; }
.mock nav { display: flex; gap: 6px; }
.mock a { color: #9A9AA2; text-decoration: none; padding: 2px 9px; border: 1px solid #2C2C32; border-radius: 3px; }
.mock a:hover { color: #FFF; }
.mock a.on { color: #FFF; border-color: #8A8A92; }
.mock .grow { flex: 1; }
.mock label { display: inline-flex; gap: 6px; align-items: center; cursor: pointer; }
.sect { width: 1282px; margin: 30px auto 0; }
.sect:last-child { margin-bottom: 40px; }
.sect > h2 { font-size: 15px; font-weight: 600; color: #D0D0D8; margin: 0 0 10px; }
.sect > h2 span { color: #85858E; font-weight: 400; margin-left: 10px; }
.frame { width: 1282px; height: 802px; position: relative; overflow: hidden; border: 1px solid #2A2A30; }

/* ---------- the app window */
.app { position: absolute; inset: 0; display: grid; grid-template-columns: 84px minmax(0, 1fr); background: var(--bg); color: var(--text); font-size: 13px; }
.sky { position: absolute; inset: 0; pointer-events: none; display: none;
  background-image:
    radial-gradient(circle at 23px 41px, #55585F 0 1px, transparent 1.5px),
    radial-gradient(circle at 131px 17px, #4A4D55 0 .9px, transparent 1.4px),
    radial-gradient(circle at 170px 131px, #55585F 0 .9px, transparent 1.4px),
    radial-gradient(circle at 9px 63px, #33363D 0 .7px, transparent 1.2px),
    radial-gradient(circle at 87px 12px, #2E3138 0 .6px, transparent 1.1px);
  background-size: 211px 200px, 173px 150px, 263px 300px, 61px 100px, 127px 75px; }
body:has(#stars:checked) .sky { display: block; }
.ico { width: 16px; height: 16px; flex: none; }
.rd { display: inline-block; width: 9px; height: 9px; border-radius: 50%; background: currentColor; flex: none; }
.muted { color: var(--muted); }
.grow { flex: 1; }
.unit { color: var(--muted); font-weight: 400; font-size: .6em; margin-left: 4px; }

.rail { position: relative; z-index: 1; display: flex; flex-direction: column; background: var(--rail); border-right: 1px solid var(--line); }
.logo-wrap { height: 72px; display: flex; align-items: center; justify-content: center; color: var(--logo); }
.logo { width: 34px; height: 34px; }
.rb { position: relative; height: 64px; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 5px; color: var(--muted); font-size: 11px; }
.rb .ico { width: 24px; height: 24px; }
.rb.on { background: var(--raised); color: var(--text); }
.rb.on::before { content: ""; position: absolute; left: 0; top: 0; bottom: 0; width: 3px; background: var(--seam); }
.badge { position: absolute; top: 9px; left: 47px; min-width: 16px; height: 16px; padding: 0 4px; border-radius: 8px; background: var(--seam); color: var(--onGold); font-size: 10px; font-weight: 700; line-height: 16px; text-align: center; }
.rail-foot { margin-top: auto; margin-bottom: 8px; }

.main { position: relative; z-index: 1; min-width: 0; min-height: 0; padding: 16px; display: flex; flex-direction: column; gap: 12px; }
.strip { flex: none; height: 46px; display: flex; align-items: center; gap: 12px; padding: 0 16px; background: var(--card); border: 1px solid var(--line); border-radius: 4px; }
.strip .what { font-size: 15px; font-weight: 600; }
.strip .hint { color: var(--muted); }
.dot { display: inline-block; width: 10px; height: 10px; border-radius: 50%; flex: none; }
.dot.good { background: var(--good); }
.schip { display: inline-flex; align-items: center; gap: 6px; height: 26px; padding: 0 9px; border: 1px solid var(--line); border-radius: 3px; color: var(--muted); font-size: 12px; }
.schip.warn { color: var(--warn); border-color: var(--warn); }

.card { background: var(--card); border: 1px solid var(--line); border-radius: 4px; padding: 16px 18px; min-width: 0; min-height: 0; }
.h { display: flex; align-items: center; gap: 8px; margin: 0 0 14px; font-size: 13px; font-weight: 600; color: var(--accent); white-space: nowrap; }
.h .r { margin-left: auto; color: var(--muted); font-weight: 400; font-size: 12px; }
.k { color: var(--muted); font-size: 12px; }
.col { display: flex; flex-direction: column; gap: 12px; min-height: 0; min-width: 0; }
.grow-card { flex: 1; display: flex; flex-direction: column; }

.tag { display: inline-flex; align-items: center; gap: 6px; height: 20px; padding: 0 7px; border: 1px solid currentColor; border-radius: 3px; font-size: 11px; font-weight: 600; letter-spacing: .07em; text-transform: uppercase; vertical-align: middle; }
.tag .rd { width: 7px; height: 7px; }
.t-legendary { color: var(--legendary); } .t-epic { color: var(--epic); } .t-rare { color: var(--rare); }
.t-uncommon { color: var(--uncommon); } .t-common { color: var(--common); } .t-ground { color: var(--ground); }

.field { display: flex; align-items: center; height: 32px; padding: 0 10px; background: var(--field); border: 1px solid var(--line); border-radius: 3px; }
.field.focus { border-color: var(--focus); outline: 1px solid var(--focus); }
.caret { width: 1px; height: 16px; background: var(--text); margin-left: 2px; }
.btns { display: flex; gap: 8px; margin-top: 16px; }
.btn { display: inline-flex; align-items: center; gap: 7px; height: 32px; padding: 0 14px; border-radius: 3px; border: 1px solid var(--line); background: var(--raised); color: var(--text); font-weight: 600; }
.btn.pri { background: var(--accent); border-color: var(--accent); color: var(--onAccent); }

/* scan page */
.scan { flex: 1; min-height: 0; display: grid; grid-template-columns: minmax(0, 1.25fr) minmax(0, 1fr); gap: 12px; }
.sigrow { display: grid; grid-template-columns: auto 1fr auto; gap: 34px; align-items: end; }
.bigfig { font-size: 64px; line-height: 1; font-weight: 600; letter-spacing: .01em; margin-top: 4px; }
.match .mname { font-size: 26px; font-weight: 600; margin: 4px 0 8px; }
.match .x { color: var(--muted); font-weight: 400; margin-left: 4px; }
.pct { width: 150px; }
.pfig { font-size: 40px; line-height: 1; font-weight: 600; color: var(--accent); margin: 4px 0 8px; }
.pfig .unit { font-size: 18px; }
.bar { height: 6px; background: var(--field); border-radius: 3px; overflow: hidden; }
.bar i { display: block; height: 100%; background: var(--accent); }
.alts { display: flex; gap: 22px; align-items: center; margin-top: 18px; padding-top: 12px; border-top: 1px solid var(--line); color: var(--muted); }
.alts span { display: inline-flex; align-items: center; gap: 7px; }
.alts b { color: var(--text); font-weight: 600; }
table { border-collapse: collapse; width: 100%; }
th { text-align: left; font-size: 12px; font-weight: 600; color: var(--muted); padding: 0 10px 8px; border-bottom: 1px solid var(--line); }
td { padding: 9px 10px; border-bottom: 1px solid var(--line); white-space: nowrap; }
.num { text-align: right; }
.ctable { font-size: 17px; }
.ctable td { padding: 11px 10px; }
.ctable .rd { margin-right: 8px; vertical-align: 1px; }
.rtable td { padding: 6px 10px; }
.scan .col:last-child > .card:last-child { flex: 1; display: flex; flex-direction: column; }
.rtable tr:last-child td { border-bottom: 0; }
.ctable tr:last-child td { border-bottom: 0; }
.ctable td.num { color: var(--muted); }
.ctable tr.best td.num { color: var(--text); }
.ctable td.hit { color: var(--onAccent) !important; background: var(--accent); font-weight: 600; }
.ctable td.near { color: var(--text) !important; outline: 1px dashed var(--muted); outline-offset: -4px; }
.foot { margin-top: auto; padding-top: 10px; font-size: 12px; }
.chips { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 14px; }
.ochip { display: inline-flex; align-items: center; gap: 7px; height: 30px; padding: 0 12px; border: 1px solid var(--line); border-radius: 15px; background: var(--field); color: var(--muted); }
.ochip.on { color: var(--text); background: var(--raised); border-color: var(--rc); }
.ochip.add { border-style: dashed; border-color: var(--muted); background: transparent; }
.figs { display: grid; grid-template-columns: 1.4fr 1fr 1fr 1fr; gap: 14px; }
.fv { font-size: 22px; font-weight: 600; margin-top: 3px; white-space: nowrap; }
.fv .unit { font-size: 13px; }
.fv.gold { color: var(--gold); display: flex; align-items: center; gap: 8px; }
.qtag { font-size: 11px; font-weight: 700; letter-spacing: .06em; padding: 1px 6px; border-radius: 3px; background: var(--gold); color: var(--onGold); }
.rlines { display: flex; flex-direction: column; gap: 14px; }
.rl { display: flex; align-items: center; gap: 10px; }
.rl .ico { width: 18px; height: 18px; }
.rl .r { margin-left: auto; color: var(--muted); font-size: 12px; }
.rl.good { color: var(--good); } .rl.warn { color: var(--warn); } .rl.bad { color: var(--bad); } .rl.unsure { color: var(--unsure); }
.rl > span:nth-of-type(1) { color: inherit; }
.rl .ring { width: 18px; height: 18px; border: 2px dashed var(--unsure); border-radius: 50%; flex: none; }

/* ore finder */
.finder { flex: 1; min-height: 0; display: grid; grid-template-columns: 340px minmax(0, 1fr); gap: 12px; }
.olist { padding: 12px 0 8px; display: flex; flex-direction: column; }
.olist .field { margin: 0 14px 6px; }
.tier { display: flex; align-items: center; gap: 8px; padding: 9px 18px 3px; font-size: 11px; font-weight: 600; letter-spacing: .08em; text-transform: uppercase; }
.tier .cnt { margin-left: auto; color: var(--muted); font-weight: 400; letter-spacing: 0; }
.orow { display: flex; align-items: center; gap: 10px; height: 25px; padding: 0 18px 0 15px; border-left: 3px solid transparent; }
.orow .sig { margin-left: auto; color: var(--muted); }
.orow.sel { background: var(--raised); border-left-color: var(--accent); }
.orow.sel .sig { color: var(--text); }
.dhead { padding: 14px 18px; }
.dtitle { font-size: 26px; font-weight: 600; display: flex; align-items: center; gap: 12px; }
.dsub { display: flex; align-items: baseline; gap: 10px; margin-top: 8px; }
.dsub b { font-size: 17px; font-weight: 600; margin-right: 14px; }
.cx { padding: 1px 8px; background: var(--field); border-radius: 3px; }
.places { display: flex; flex-direction: column; gap: 16px; }
.pl { display: grid; grid-template-columns: 140px 80px 1fr 50px; gap: 12px; align-items: center; }
.pn { font-weight: 600; } .ps { color: var(--muted); } .pv { text-align: right; }
.pb { height: 8px; background: var(--field); border-radius: 4px; overflow: hidden; }
.pb i { display: block; height: 100%; background: var(--accent); }
.stable { font-size: 14px; }
.stable td { padding: 13px 10px; }
.stable tr:last-child td { border-bottom: 0; }
.stable tr.best td:first-child { box-shadow: inset 3px 0 0 var(--accent); }
.stable .unit { font-size: 12px; }
.stable td.old { color: var(--warn); }
.btag { font-size: 11px; font-weight: 600; color: var(--accent); border: 1px solid var(--accent); border-radius: 3px; padding: 0 5px; margin-left: 6px; }

/* ---------- the overlay over a game stand-in */
.game { position: absolute; inset: 0; background: ${GAME}; font-family: Bahnschrift, "Segoe UI", system-ui, sans-serif; }
.scene { position: absolute; inset: 0; width: 100%; height: 100%; }
.farmark { position: absolute; width: 14px; height: 14px; border: 2px solid #CFE6F5; transform: rotate(45deg); opacity: .8; }
.gpanel { position: absolute; left: 640px; top: 196px; width: 360px; padding: 12px 16px 14px; background: rgba(6, 22, 32, .74); border: 1px solid rgba(120, 190, 225, .4); color: #CFE6F5; font-size: 14px; letter-spacing: .06em; }
.gh { font-weight: 600; font-size: 13px; padding-bottom: 8px; margin-bottom: 6px; border-bottom: 1px solid rgba(120, 190, 225, .4); }
.gsub { font-size: 11px; opacity: .75; margin: 10px 0 4px; }
.gr { display: flex; justify-content: space-between; height: 35px; align-items: center; }
.gr b { font-weight: 600; }
.ov { position: absolute; display: flex; align-items: center; gap: 8px; white-space: nowrap; }
.ov.top { gap: 9px; padding-bottom: 6px; border-bottom: 2px solid ${HUD}; color: var(--ovText); font-size: 17px; }
.ov.top .k { color: var(--ovText); opacity: 1; font-weight: 400; }
.ov.top b { font-weight: 600; }
.ov.note { color: var(--ovText); font-size: 17px; gap: 6px; height: 30px; }
.ov.note b { font-weight: 600; }
.ov.note .fig { color: var(--ovFigure); }
.qring { display: inline-flex; align-items: center; justify-content: center; height: 30px; min-width: 56px; padding: 0 10px; margin-left: 8px; border: 2px solid var(--gold); border-radius: 15px; background: var(--goldWash); color: var(--gold); font-weight: 700; font-size: 18px; }
.pill { height: 30px; padding: 0 14px; border-radius: 15px; color: #FFF; font-size: 14px; font-weight: 600; letter-spacing: .05em; }
.pill.bad { background: var(--ovBadFill); box-shadow: inset 0 0 0 1px var(--pillRing); }
.pill.bad .ico { width: 18px; height: 18px; }
.pill.grey { background: ${rgba(GREY_PILL)}; border: 1px dashed #C3C8D0; letter-spacing: .02em; font-weight: 400; }

/* ---------- swatch sheet */
.sheet { padding: 22px 26px 28px; background: #101012; border: 1px solid #2A2A30; color: #D6D8DE; }
.sheet h3 { font-size: 14px; font-weight: 600; margin: 26px 0 10px; color: #E8E8EE; }
.sheet h3 span { font-weight: 400; color: #8C8C95; margin-left: 10px; }
.summary { font-size: 15px; font-weight: 600; padding: 10px 14px; border: 1px solid #2E2E34; border-radius: 4px; }
.summary.ok { color: #8FD6A6; border-color: #3C6B4C; }
.summary.bad { color: #FF8A8A; border-color: #FF5A5A; }
.swgrid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 10px 16px; }
.sw { display: flex; gap: 10px; align-items: center; }
.sw b { font-weight: 600; }
.sw .use { color: #8C8C95; font-size: 12px; }
.chipc { width: 40px; height: 40px; border-radius: 4px; border: 1px solid #3A3A40; flex: none; }
.mini { display: inline-block; width: 12px; height: 12px; border-radius: 2px; border: 1px solid #44444A; margin-right: 6px; vertical-align: -1px; }
.matrix th, .pairs th { color: #9A9AA2; border-bottom: 1px solid #2E2E34; padding: 6px 8px; font-size: 12px; text-align: left; vertical-align: bottom; }
.matrix th.rowh { white-space: nowrap; font-weight: 400; color: #D6D8DE; border-bottom: 1px solid #1E1E22; }
.matrix td { padding: 0; border: 2px solid #101012; height: 34px; }
.cc .sample { font-weight: 600; margin: 0 8px 0 10px; }
.cc .ratio { font-size: 13px; }
.cc .res { font-size: 11px; margin-left: 6px; opacity: .85; }
.matrix td.fail { outline: 2px solid #FF5A5A; outline-offset: -2px; }
.matrix td.fail .res { color: #FF5A5A; opacity: 1; font-weight: 700; }
.matrix td.na { color: #3E3E44; text-align: center; background: #0C0C0E; }
.pairs td { padding: 6px 8px; border-bottom: 1px solid #1E1E22; color: #D6D8DE; }
.pairs .muted2 { color: #8C8C95; }
.pairs .spl { display: inline-block; padding: 3px 10px; border-radius: 3px; font-weight: 600; }
.pairs tr.fail td.res { color: #FF5A5A; font-weight: 700; }
.pairs tr.pass td.res { color: #8FD6A6; }
`;

const SCRIPT = String.raw`
(function () {
  function lin(v) { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }
  function lum(h) { var r = parseInt(h.substr(1, 2), 16), g = parseInt(h.substr(3, 2), 16), b = parseInt(h.substr(5, 2), 16); return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b); }
  function ratio(a, b) { var x = lum(a), y = lum(b); return (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05); }
  var all = document.querySelectorAll("[data-fg]"), fails = [];
  all.forEach(function (el) {
    var r = ratio(el.dataset.fg, el.dataset.bg), min = +el.dataset.min, ok = r >= min;
    el.querySelector(".ratio").textContent = r.toFixed(1) + ":1";
    el.querySelector(".res").textContent = ok ? "pass" : "FAIL";
    el.classList.add(ok ? "pass" : "fail");
    if (!ok) fails.push(el);
  });
  var s = document.getElementById("summary");
  if (s) {
    s.textContent = fails.length ? fails.length + " of " + all.length + " pairs fail (outlined in red below)" : "All " + all.length + " pairs pass";
    s.className = "summary " + (fails.length ? "bad" : "ok");
  }
})();
`;

function vars(t) {
  const keys = Object.keys(t).filter((k) => typeof t[k] === "string");
  return ":root {\n" + keys.map((k) => `  --${k}: ${t[k]};`).join("\n")
    + `\n  --goldWash: ${rgba(withA(t.gold, .17))};\n  --ovBadFill: ${rgba(t.ovBad)};\n  --pillRing: ${rgba(withA(t.accent, .55))};\n}`;
}

function page(p) {
  const nav = palettes.map((q) => `<a href="${q.file}"${q === p ? ' class="on"' : ""}>${q.name}</a>`).join("");
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Substrate palette: ${p.name}</title>
<style>
${vars(p.t)}
${CSS}
</style>
</head>
<body>
<div class="mock">
  <b>Substrate palette: ${p.name}</b>
  <nav><a href="index.html">All</a>${nav}</nav>
  <span class="grow"></span>
  <span>Ore names, tiers and figures are placeholders</span>
  <label title="Still starfield behind the window"><input type="checkbox" id="stars" checked>Stars</label>
</div>

<section class="sect">
  <h2>1. App window: Scan<span>${p.idea}</span></h2>
  <div class="frame">
    <div class="app">
      <div class="sky" aria-hidden="true"></div>
      ${rail("scan")}
      <main class="main">
      ${strip("Reading well", "panel 14:02:31 &middot; 1920 &times; 1080")}
      ${scanPage()}
      </main>
    </div>
  </div>
</section>

<section class="sect">
  <h2>2. App window: Ore Finder</h2>
  <div class="frame">
    <div class="app">
      <div class="sky" aria-hidden="true"></div>
      ${rail("finder")}
      <main class="main">
      ${strip("Reading well", "panel 14:02:31 &middot; 1920 &times; 1080")}
      ${finderPage()}
      </main>
    </div>
  </div>
</section>

<section class="sect">
  <h2>3. In-game overlay<span>the game picture is a flat stand-in</span></h2>
  <div class="frame">
    ${overlayFrame()}
  </div>
</section>

<section class="sect">
  <h2>4. Tokens and contrast<span>WCAG 2 ratios, worked out by the script in this page</span></h2>
  ${swatches(p)}
</section>

<script>${SCRIPT}</script>
</body>
</html>
`;
}

// ------------------------------------------------------------------ index

function mini(p) {
  const t = p.t;
  const dots = ["legendary", "epic", "rare", "uncommon", "common", "ground"].map((k) => `<i style="background:${t[k]}"></i>`).join("");
  return `<div class="mini-win" style="background:${t.bg};border-color:${t.line}">
      <div class="m-rail" style="background:${t.rail};border-color:${t.line}">
        <span class="m-logo" style="color:${t.logo}">${logo()}</span>
        <span class="m-rb"><i style="background:${t.muted}"></i></span>
        <span class="m-rb on" style="background:${t.raised};box-shadow:inset 2px 0 0 ${t.seam}"><i style="background:${t.text}"></i></span>
        <span class="m-rb"><i style="background:${t.muted}"></i></span>
        <span class="m-rb"><i style="background:${t.muted}"></i></span>
      </div>
      <div class="m-main">
        <div class="m-card m-strip" style="background:${t.card};border-color:${t.line}"><i style="background:${t.good}"></i><b style="color:${t.text}">Reading well</b><span style="color:${t.muted}">panel 14:02</span></div>
        <div class="m-grid">
          <div class="m-card" style="background:${t.card};border-color:${t.line}">
            <div class="m-h" style="color:${t.accent}">Scanned signature</div>
            <div class="m-big" style="color:${t.text}">9,510</div>
            <div class="m-tag" style="color:${t.legendary};border-color:${t.legendary}">LEGENDARY</div>
            <div class="m-bar" style="background:${t.field}"><i style="background:${t.accent}"></i></div>
          </div>
          <div class="m-card" style="background:${t.card};border-color:${t.line}">
            <div class="m-h" style="color:${t.accent}">Target ores</div>
            <div class="m-dots">${dots}</div>
            <div class="m-q" style="color:${t.gold}">812 <span style="background:${t.gold};color:${t.onGold}">HIT</span></div>
            <div class="m-btn" style="background:${t.accent};color:${t.onAccent}">Mark rock</div>
          </div>
        </div>
      </div>
    </div>`;
}

function strip2(p) {
  const keys = ["bg", "rail", "card", "raised", "text", "muted", "accent", "seam", "good", "warn", "bad", "unsure", "legendary", "epic", "rare", "uncommon", "common", "ground"];
  return `<div class="kstrip">${keys.map((k) => `<span title="${k} ${p.t[k]}" style="background:${p.t[k]}"></span>`).join("")}</div>`;
}

function indexPage() {
  const cards = palettes.map((p) => {
    const r = results(p), f = r.filter((x) => x.r < x.min);
    return `<a class="pcard" href="${p.file}">
    ${mini(p)}
    ${strip2(p)}
    <div class="pname">${p.name} <code>${p.t.accent}</code></div>
    <div class="pidea">${p.idea}</div>
    <div class="pres ${f.length ? "bad" : "ok"}">${f.length ? f.length + " of " + r.length + " contrast pairs fail" : "All " + r.length + " contrast pairs pass"}</div>
  </a>`;
  }).join("\n  ");
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Substrate palettes</title>
<style>
* { box-sizing: border-box; }
body { margin: 0; padding: 28px 32px 40px; background: #0A0A0B; color: #D6D8DE; font: 400 14px/1.4 Bahnschrift, "Segoe UI", system-ui, sans-serif; }
h1 { font-size: 20px; font-weight: 600; margin: 0 0 4px; color: #F0F0F0; }
.lead { color: #8C8C95; margin: 0 0 22px; }
.grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(380px, 1fr)); gap: 22px; }
.pcard { display: block; color: inherit; text-decoration: none; padding: 14px; border: 1px solid #26262C; border-radius: 6px; background: #101012; }
.pcard:hover { border-color: #6A6A72; }
.pname { font-size: 17px; font-weight: 600; color: #F0F0F0; margin-top: 12px; }
.pname code { font: 12px Consolas, monospace; color: #9A9AA2; margin-left: 6px; }
.pidea { color: #A6A6AE; margin-top: 4px; min-height: 58px; }
.pres { margin-top: 8px; font-size: 12px; }
.pres.ok { color: #8FD6A6; } .pres.bad { color: #FF8A8A; }
.kstrip { display: flex; height: 18px; margin-top: 10px; border-radius: 3px; overflow: hidden; border: 1px solid #2A2A30; }
.kstrip span { flex: 1; }
.mini-win { height: 210px; display: grid; grid-template-columns: 40px 1fr; border: 1px solid; border-radius: 4px; overflow: hidden; font-size: 10px; }
.m-rail { display: flex; flex-direction: column; align-items: center; border-right: 1px solid; padding-top: 10px; gap: 4px; }
.m-logo { width: 20px; height: 20px; margin-bottom: 8px; } .m-logo svg { width: 20px; height: 20px; display: block; }
.m-rb { width: 100%; height: 26px; display: flex; align-items: center; justify-content: center; }
.m-rb i { width: 12px; height: 12px; border-radius: 2px; opacity: .9; }
.m-main { padding: 8px; display: flex; flex-direction: column; gap: 6px; min-width: 0; }
.m-card { border: 1px solid; border-radius: 3px; padding: 7px 8px; min-width: 0; }
.m-strip { display: flex; align-items: center; gap: 6px; }
.m-strip i { width: 7px; height: 7px; border-radius: 50%; }
.m-strip b { font-weight: 600; }
.m-grid { flex: 1; display: grid; grid-template-columns: 1.2fr 1fr; gap: 6px; }
.m-h { font-weight: 600; margin-bottom: 4px; }
.m-big { font-size: 26px; font-weight: 600; line-height: 1.1; }
.m-tag { display: inline-block; border: 1px solid; border-radius: 2px; padding: 0 4px; font-size: 9px; letter-spacing: .06em; margin: 4px 0 8px; }
.m-bar { height: 4px; border-radius: 2px; overflow: hidden; } .m-bar i { display: block; width: 78%; height: 100%; }
.m-dots { display: flex; gap: 5px; margin: 4px 0 8px; } .m-dots i { width: 11px; height: 11px; border-radius: 50%; }
.m-q { font-weight: 700; font-size: 15px; } .m-q span { font-size: 8px; padding: 1px 3px; border-radius: 2px; vertical-align: 3px; }
.m-btn { display: inline-block; margin-top: 8px; padding: 3px 8px; border-radius: 2px; font-weight: 600; }
</style>
</head>
<body>
<h1>Substrate colour palettes</h1>
<p class="lead">${palettes.length} options. Each page shows the Scan page, the Ore Finder, the overlay and every token with its contrast. Click a palette to open it.</p>
<div class="grid">
  ${cards}
</div>
</body>
</html>
`;
}

// ------------------------------------------------------------------ README

function readme() {
  const sect = palettes.map((p, i) => {
    const r = results(p), f = r.filter((x) => x.r < x.min);
    const low = r.filter((x) => x.r >= x.min).sort((a, b) => a.r / a.min - b.r / b.min).slice(0, 3);
    const toks = tokenInfo.map(([k, use]) => `| ${k} | \`${p.t[k]}\` | ${use} |`).join("\n");
    return `### ${i + 1}. ${p.name} (\`${p.file}\`)

**Idea.** ${p.idea}

**Fits best.** ${p.fits}

| Token | Value | Use |
|---|---|---|
${toks}
| ovBad | \`${rgba(p.t.ovBad)}\` | Overlay CANNOT MINE pill fill |

**Contrast.** ${r.length} pairs checked: ${f.length ? `**${f.length} fail**: ${f.map((x) => `${x.name} ${x.r.toFixed(2)}:1 (needs ${x.min}:1)`).join("; ")}.` : "all pass."} Closest to the limit: ${low.map((x) => `${x.name} ${x.r.toFixed(2)}:1 (needs ${x.min}:1)`).join("; ")}.
`;
  }).join("\n");

  return `# Substrate colour palettes

${palettes.length} palette options for the app window and the in-game overlay. Open \`index.html\` to see them side by side, then a palette page for the full view. Pages are static HTML with no network requests; they use the system font stack (Bahnschrift first) and the real icons and logo from \`../icons\`, inlined.

Each palette page shows, at 1280 x 800:

1. The app window on the Scan page: the rail (logo, Scan, Refinery, Ore Finder, Blueprints, Notes, Settings), the status strip, the scanned signature with its probable match, a cluster row x1 to x5, target-ore chips, the last rock and the reader lines (good, warn, bad, unsure).
2. The Ore Finder: ores grouped by rarity tier with signatures, one selected, where to find (percent bars) and where to sell (terminal, system, price per SCU, report age).
3. The overlay over a flat game stand-in: SCU and value notes, the quality figure ringed in gold, the top-ore line, the CANNOT MINE pill and the grey Reading pill.
4. Every token with its hex, and the WCAG contrast of each text colour on the surfaces it is used on. The page works the ratios out with a small script; failing pairs are outlined in red.

## What every palette shares

- **Seam gold \`#FBC02D\`** marks the selected page in the rail and the badge on a module. It is the logo's ore seam, so it stays the same in every option. Quality hits use the same gold (one gold, not two).
- **Unsure is never filled.** It is a dashed outline or ring in its own colour, so it cannot be mistaken for good, warn or bad.
- **Rarity** keeps the loot order: Legendary orange, Epic purple, Rare blue, Uncommon green, Common near-white, and a grey for Ground / hand minables. Uncommon is a yellow-green so it stays apart from the teal-green Good.
- **Flat:** no glows, gradients or shadows. The optional starfield (the Stars switch in the mock-up bar) is the one exception and only shows in the gaps between cards.
- **Thresholds:** body text 4.5:1; large figures and non-text parts (seam, focus ring, bars) 3:1. Overlay pill fills are blended over the game colour \`${GAME}\` before the check, and overlay text is also checked on the lightest game area \`${GAME_LIGHT}\`.
- Blueprints and Notes have no icon of their own yet; the mock-ups borrow \`module-chip\` and \`panel-found\`.

## Palettes

${sect}
## Rebuilding

The pages, \`index.html\` and this README are written by \`build.mjs\` (palette data, page template and contrast maths in one file). Change a hex there and run \`node build.mjs\` in this folder.

## Inspiration

Ideas only; no assets, logos or layouts were copied. Most of these were read as search summaries; the WoW item-quality page was opened in full for its tier colours.

Star Citizen community tools (mining, trading, crafting):
- Signature reader overlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/star-citizen-siganture-reader-by-vargo-dynamics
- SC Companion overlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/sc-companion-free-overlay-for-mining-refining-pric
- Mining Material Finder 2.0: https://robertsspaceindustries.com/community-hub/post/mining-material-finder-beginner-friendly-tool-WIbKI5jkIc5Is
- SCOverlay thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/scoverlay-a-free-modular-in-game-overlay-trade-m-1
- SC Crafting Lab thread: https://robertsspaceindustries.com/spectrum/community/SC/forum/50172/thread/introducing-sc-crafting-lab-a-companion-tool-for-c
- Rocks Syndicate datapad (mining, industry, blueprints): https://sc-datapad.vercel.app/
- UEX trade data: https://uexcorp.space/news/release_notes
- SC Trade Tools: https://sc-trade.tools
- Star Citizen wiki, mining guide: https://starcitizen.tools/Guide:Mining

Loot rarity colours:
- WoW item quality colours: https://warcraft.wiki.gg/wiki/Item_Quality
- Giant Bomb, colour-coded loot: https://giantbomb.com/wiki/Concepts/Color_Coded_Loot
- TV Tropes, colour-coded item tiers: https://tvtropes.org/pmwiki/pmwiki.php/Main/ColorCodedItemTiers
- Why loot is white, green, blue, purple, gold: https://mein-mmo.de/en/why-is-the-loot-always-white-green-blue-purple-and-gold,305450
- Loot (video games): https://en.wikipedia.org/wiki/Loot_(video_games)

Dark dashboards and surface tokens:
- Material Design, dark theme: https://m2.material.io/design/color/dark-theme
- Carbon Design System, colour: https://preview.carbondesignsystem.com/building-blocks/foundations/color
- Toptal, dark UI design tips: https://www.toptal.com/designers/ui/dark-ui-design
- Cognite Aura, colour: https://docs.cognite.com/aura-design-system/foundations/color

What was taken: surfaces that step up in lightness instead of shadows (Material, Carbon); desaturated accents on dark grounds; the white-green-blue-purple-orange tier order (WoW and the wider convention), tuned lighter so each tier passes 4.5:1 as text on the cards; and from the community tools, that signature, cluster count and ore rarity are the three things a miner reads first.
`;
}

// ------------------------------------------------------------------ write

for (const p of palettes) writeFileSync(join(here, p.file), page(p));
writeFileSync(join(here, "index.html"), indexPage());
writeFileSync(join(here, "README.md"), readme());

for (const p of palettes) {
  const r = results(p), f = r.filter((x) => x.r < x.min);
  console.log(`${p.name}: ${r.length} pairs, ${f.length} fail` + (f.length ? " -> " + f.map((x) => `${x.name} ${x.r.toFixed(2)}`).join(", ") : ""));
}
