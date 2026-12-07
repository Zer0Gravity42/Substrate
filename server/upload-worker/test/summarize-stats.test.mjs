// Run with: node --test server/upload-worker/test/summarize-stats.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { summarize } from "../summarize-stats.mjs";

const rock = (ores, mass, extra = {}) => ({
  day: "2026-12-07", build: "10456789", system: "Stanton", ship: "Argo MOLE", hud: "argo", ores, mass,
  resistance: 20, instability: 10, scu: 30, badge: "Easy", ping: null, verdict: "can", breakMode: "solo", confident: true, ...extra,
});

const doc = (hash, rocks, more = {}) => ({
  installHash: hash, received: "2026-12-07", schema: 1, day: "2026-12-07",
  app: { version: "1.0.0" }, usage: { sessions: 1, minutes: 10, openedDays: ["2026-12-07"], pages: {}, options: {} },
  rocks, rocksLeftOut: 0,
  pings: [{ day: "2026-12-07", signature: 16840, state: "match", ore: "Quartz", count: 4, n: 3 }, { day: "2026-12-07", signature: 1234, state: "no_match", ore: null, count: null, n: 1 }],
  reader: [{ hud: "argo", fov: 86, height: 2160, mode: "two", attempted: 10, succeeded: 8, unclear: 2, reasons: {} }],
  loadouts: [{ day: "2026-12-07", ship: "Argo MOLE", heads: ["Helix II Mining Laser"], modules: [], gadget: null, n: rocks.length }],
  refinery: { added: 0, completed: 0 }, updater: { noticeShown: 0, accepted: 0, failed: 0 }, crashes: [],
  ...more,
});

test("the summary puts the user counts first and adds up ores, masses, pings, ships and reader success", () => {
  const users = { total: 5, active7: 3, week: "2026-W50", activeThisWeek: 2, newThisWeek: 1, weekly: [{ week: "2026-W50", active: 2 }], versions: { "1.0.0": 5 } };
  const docs = [
    doc("a".repeat(64), [rock([{ ore: "Quantainium", pct: 20, q: 500 }, { ore: "Inert", pct: 80, q: null }], 4000), rock([{ ore: "Gold", pct: 50, q: 400 }], 12000)]),
    doc("b".repeat(64), [rock([{ ore: "Quantainium", pct: 40, q: 600 }], 60000)]),
  ];
  const { text, rows } = summarize(docs, users);

  assert.ok(text.indexOf("Installs ever seen: 5") < text.indexOf("ORE ("), "users first");
  assert.match(text, /switched sharing on/);
  assert.match(text, /Active in the last 7 days: 3/);
  const row = (section, key) => rows.find((r) => r[0] === section && r[1] === key);
  assert.equal(row("ore", "Quantainium")[2], 2);
  assert.equal(row("ore", "Quantainium")[3], 30); // average percent
  assert.equal(row("mass", "1k-5k")[2], 1);
  assert.equal(row("mass", "10k-50k")[2], 1);
  assert.equal(row("mass", "50k-100k")[2], 1);
  assert.equal(row("ping-signature", "16840")[2], 6);
  assert.equal(row("ping-state", "match")[2], 6);
  assert.equal(row("ship", "Argo MOLE")[2], 3);
  assert.equal(row("reader", "argo fov86 2160p two")[3], 0.8);
  assert.equal(row("installs", "in pulled summaries")[2], 2);
  assert.equal(row("rocks-per-install", "a".repeat(12))[2], 2);
});
