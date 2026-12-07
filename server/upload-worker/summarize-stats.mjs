// Merges the stats summaries pull-stats.ps1 copied into pulled-stats/ and prints the numbers: user counts first (from
// users.json; they only cover people who switched sharing on), then ores, masses, pings, ships and loadouts, and how
// well the reader does per HUD maker, FOV, screen height and mode. Also writes pulled-stats/summary-<date>.csv.
//   node summarize-stats.mjs                 # reads .\pulled-stats
//   node summarize-stats.mjs D:\stats        # somewhere else
import { readdirSync, readFileSync, writeFileSync, existsSync, statSync } from "node:fs";
import { join, dirname } from "node:path";
import { fileURLToPath } from "node:url";

const MASS_BUCKETS = [[0, 1000, "<1k"], [1000, 5000, "1k-5k"], [5000, 10000, "5k-10k"], [10000, 50000, "10k-50k"], [50000, 100000, "50k-100k"], [100000, Infinity, "100k+"]];

const round = (n, d = 2) => Math.round(n * 10 ** d) / 10 ** d;
const add = (map, key, n = 1) => map.set(key, (map.get(key) || 0) + n);
const top = (map, limit = Infinity) => [...map.entries()].sort((a, b) => b[1] - a[1] || String(a[0]).localeCompare(String(b[0]))).slice(0, limit);

/** The numbers from <docs> (stored summaries) and <users> (the Worker's user counts, or null). Pure. */
export function summarize(docs, users) {
  const rows = []; // [section, key, count, extra]
  const lines = [];

  lines.push("USERS (only people who switched sharing on)");
  if (users) {
    lines.push(`  Installs ever seen: ${users.total}`);
    lines.push(`  Active in the last 7 days: ${users.active7}`);
    lines.push(`  Active this week (${users.week}): ${users.activeThisWeek}, new this week: ${users.newThisWeek}`);
    lines.push("  Weekly active: " + users.weekly.map((w) => `${w.week} ${w.active}`).join(", "));
    lines.push("  Versions: " + Object.entries(users.versions).map(([v, n]) => `${v} ${n}`).join(", "));
    for (const [k, v] of [["total", users.total], ["active7", users.active7], ["activeThisWeek", users.activeThisWeek], ["newThisWeek", users.newThisWeek]]) rows.push(["users", k, v, ""]);
    for (const w of users.weekly) rows.push(["users-weekly", w.week, w.active, ""]);
    for (const [v, n] of Object.entries(users.versions)) rows.push(["users-version", v, n, ""]);
  } else {
    lines.push("  No users.json (run pull-stats.ps1).");
  }

  const installs = new Map();
  const ores = new Map();
  const orePct = new Map();
  const mass = new Map(MASS_BUCKETS.map(([, , label]) => [label, 0]));
  const signatures = new Map();
  const states = new Map();
  const ships = new Map();
  const loadouts = new Map();
  const verdicts = new Map();
  const reader = new Map();
  let rockCount = 0;

  for (const d of docs) {
    const who = String(d.installHash || "unknown").slice(0, 12);
    for (const r of d.rocks || []) {
      rockCount++;
      add(installs, who);
      add(ships, r.ship || "unknown");
      add(verdicts, r.verdict || "none");
      for (const o of r.ores || []) {
        if (o.ore === "Inert") continue;
        add(ores, o.ore);
        add(orePct, o.ore, o.pct || 0);
      }
      if (typeof r.mass === "number") {
        const bucket = MASS_BUCKETS.find(([lo, hi]) => r.mass >= lo && r.mass < hi);
        add(mass, bucket[2]);
      }
    }
    if (!installs.has(who)) installs.set(who, 0);
    for (const p of d.pings || []) {
      add(signatures, String(p.signature), p.n);
      add(states, p.state, p.n);
    }
    for (const l of d.loadouts || []) add(loadouts, [l.ship || "?", (l.heads || []).join(" + ") || "no heads", (l.modules || []).join(" + ") || "no modules", l.gadget || "no gadget"].join(" | "), l.n);
    for (const r of d.reader || []) {
      const key = `${r.hud} fov${r.fov} ${r.height}p ${r.mode}`;
      const t = reader.get(key) || { attempted: 0, succeeded: 0 };
      t.attempted += r.attempted;
      t.succeeded += r.succeeded;
      reader.set(key, t);
    }
  }

  lines.push("");
  lines.push(`SUMMARIES ${docs.length}, installs in them ${installs.size}, rocks ${rockCount}`);
  rows.push(["installs", "in pulled summaries", installs.size, ""]);
  for (const [who, n] of top(installs)) rows.push(["rocks-per-install", who, n, ""]);
  lines.push("  Rocks per install: " + top(installs, 20).map(([w, n]) => `${w} ${n}`).join(", "));

  lines.push("");
  lines.push("ORE (rocks that held it, average percent in those rocks)");
  for (const [ore, n] of top(ores)) {
    const avg = round(orePct.get(ore) / n);
    rows.push(["ore", ore, n, avg]);
    lines.push(`  ${ore.padEnd(16)} ${String(n).padStart(6)}  ${avg} %`);
  }

  lines.push("");
  lines.push("MASS (kg)");
  for (const [label, n] of mass) {
    rows.push(["mass", label, n, ""]);
    lines.push(`  ${label.padEnd(10)} ${n}`);
  }

  lines.push("");
  lines.push("BREAK VERDICT");
  for (const [v, n] of top(verdicts)) {
    rows.push(["verdict", v, n, ""]);
    lines.push(`  ${v.padEnd(10)} ${n}`);
  }

  lines.push("");
  lines.push("PINGS by state");
  for (const [s, n] of top(states)) {
    rows.push(["ping-state", s, n, ""]);
    lines.push(`  ${s.padEnd(10)} ${n}`);
  }
  lines.push("PINGS by signature (top 30)");
  for (const [s, n] of top(signatures)) rows.push(["ping-signature", s, n, ""]);
  for (const [s, n] of top(signatures, 30)) lines.push(`  ${s.padEnd(10)} ${n}`);

  lines.push("");
  lines.push("SHIPS (rocks scanned)");
  for (const [s, n] of top(ships)) {
    rows.push(["ship", s, n, ""]);
    lines.push(`  ${s.padEnd(20)} ${n}`);
  }
  lines.push("LOADOUTS (rocks scanned, top 20)");
  for (const [l, n] of top(loadouts)) rows.push(["loadout", l, n, ""]);
  for (const [l, n] of top(loadouts, 20)) lines.push(`  ${String(n).padStart(6)}  ${l}`);

  lines.push("");
  lines.push("READER (succeeded / attempted)");
  for (const [key, t] of [...reader.entries()].sort((a, b) => b[1].attempted - a[1].attempted)) {
    const rate = t.attempted > 0 ? round(t.succeeded / t.attempted, 3) : 0;
    rows.push(["reader", key, t.attempted, rate]);
    lines.push(`  ${key.padEnd(28)} ${String(t.attempted).padStart(9)}  ${round(rate * 100, 1)} %`);
  }

  return { text: lines.join("\n"), rows };
}

/** Every pulled summary under <folder>/stats. */
export function readPulled(folder) {
  const docs = [];
  const walk = (dir) => {
    if (!existsSync(dir)) return;
    for (const name of readdirSync(dir)) {
      const path = join(dir, name);
      if (statSync(path).isDirectory()) walk(path);
      else if (name.endsWith(".json")) {
        try {
          docs.push(JSON.parse(readFileSync(path, "utf8")));
        } catch {
          console.warn("Skipping unreadable " + path);
        }
      }
    }
  };
  walk(join(folder, "stats"));
  const usersPath = join(folder, "users.json");
  const users = existsSync(usersPath) ? JSON.parse(readFileSync(usersPath, "utf8")) : null;
  return { docs, users };
}

const csvField = (v) => (/[",\r\n]/.test(String(v)) ? `"${String(v).replace(/"/g, '""')}"` : String(v));

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const folder = process.argv[2] || join(dirname(fileURLToPath(import.meta.url)), "pulled-stats");
  const { docs, users } = readPulled(folder);
  const { text, rows } = summarize(docs, users);
  console.log(text);
  const csv = ["section,key,count,extra", ...rows.map((r) => r.map(csvField).join(","))].join("\r\n") + "\r\n";
  const out = join(folder, `summary-${new Date().toISOString().slice(0, 10)}.csv`);
  writeFileSync(out, csv);
  console.log("\nCSV: " + out);
}
