// Run with: node --test server/upload-worker/test/worker.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { handle, sha256Hex } from "../src/worker.mjs";

const PNG = new Uint8Array([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a, 1, 2, 3, 4]);
const CODE = "test-code-1234567890";
const DAY = new Date("2026-12-07T10:00:00Z");
const OWNER = "owner-key-for-tests-0000000000";

function owner(path, { method = "GET", key = OWNER } = {}) {
  const headers = key ? { authorization: "Bearer " + key } : {};
  return new Request("https://up.example/" + path, { method, headers });
}

/** In-memory stand-ins for the KV namespace and the R2 bucket. */
function fakeEnv({ paused = "0", tester = { tester: "luke", enabled: true } } = {}) {
  const kv = new Map();
  const meta = new Map();
  const r2 = new Map();
  const stats = new Map();
  return {
    kv, meta, r2, stats,
    env: {
      PAUSED: paused,
      MAX_FILE_BYTES: "20000000",
      GLOBAL_DAILY_BYTES: "10000000000",
      CODES: {
        get: async (k, type) => { const v = kv.get(k); return v === undefined ? null : type === "json" ? JSON.parse(v) : v; },
        put: async (k, v, opts) => { kv.set(k, v); if (opts?.metadata !== undefined) meta.set(k, opts.metadata); },
        list: async ({ prefix = "", cursor, limit = 1000 } = {}) => {
          const names = [...kv.keys()].filter((k) => k.startsWith(prefix)).sort();
          const start = cursor ? Number(cursor) : 0;
          const slice = names.slice(start, start + limit);
          const done = start + limit >= names.length;
          return { keys: slice.map((name) => ({ name, metadata: meta.get(name) })), list_complete: done, cursor: done ? undefined : String(start + limit) };
        },
      },
      STATS: {
        put: async (key, body, opts) => { stats.set(key, { body: typeof body === "string" ? body : new TextDecoder().decode(body), opts }); return { key }; },
        get: async (key) => { const o = stats.get(key); return o ? { body: o.body, httpMetadata: o.opts.httpMetadata } : null; },
        list: async ({ prefix = "", cursor, limit }) => {
          const keys = [...stats.keys()].filter((k) => k.startsWith(prefix)).sort();
          const start = cursor ? Number(cursor) : 0;
          const slice = keys.slice(start, start + limit);
          const more = start + limit < keys.length;
          return { objects: slice.map((key) => ({ key, size: stats.get(key).body.length, uploaded: DAY })), truncated: more, cursor: more ? String(start + limit) : undefined };
        },
      },
      OWNER_KEY: OWNER,
      FRAMES: {
        put: async (key, body, opts) => { r2.set(key, { body: new Uint8Array(body), opts }); return { key }; },
        get: async (key) => { const o = r2.get(key); return o ? { body: o.body, httpMetadata: o.opts.httpMetadata } : null; },
        delete: async (key) => { r2.delete(key); },
        list: async ({ cursor, limit }) => {
          const keys = [...r2.keys()].sort();
          const start = cursor ? Number(cursor) : 0;
          const slice = keys.slice(start, start + limit);
          const more = start + limit < keys.length;
          return {
            objects: slice.map((key) => ({ key, size: r2.get(key).body.length, uploaded: DAY })),
            truncated: more,
            cursor: more ? String(start + limit) : undefined,
          };
        },
      },
    },
    async addCode() { if (tester) kv.set("code:" + await sha256Hex(CODE), JSON.stringify(tester)); },
  };
}

function put(path, body, { type = "image/png", code = CODE, sha } = {}) {
  const headers = { "content-type": type, "content-length": String(body.length) };
  if (code) headers.authorization = "Bearer " + code;
  if (sha) headers["x-content-sha256"] = sha;
  return new Request("https://up.example/" + path, { method: "PUT", headers, body });
}

test("a frame with a known code is stored under the tester, day and session", async () => {
  const f = fakeEnv(); await f.addCode();
  const res = await handle(put("v1/frames/s-abc123/argo-fov86-0001.png", PNG), f.env, DAY);
  assert.equal(res.status, 201);
  assert.ok(f.r2.has("luke/2026-12-07/s-abc123/argo-fov86-0001.png"));
});

test("an unknown or missing code is refused and nothing is stored", async () => {
  const f = fakeEnv(); await f.addCode();
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { code: "wrong" }), f.env, DAY)).status, 401);
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { code: null }), f.env, DAY)).status, 401);
  assert.equal(f.r2.size, 0);
});

test("a disabled code is refused", async () => {
  const f = fakeEnv({ tester: { tester: "x", enabled: false } }); await f.addCode();
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG), f.env, DAY)).status, 403);
});

test("only capture names, PNG and JSON, are taken", async () => {
  const f = fakeEnv(); await f.addCode();
  assert.equal((await handle(put("v1/frames/s1/evil.exe", PNG), f.env, DAY)).status, 400);
  const climb = await handle(put("v1/frames/s1/../../x.png", PNG), f.env, DAY); // URL parsing folds it to /x.png
  assert.ok(climb.status >= 400 && climb.status < 500);
  assert.equal(f.r2.size, 0);
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", new Uint8Array([1, 2, 3])), f.env, DAY)).status, 415); // not a PNG
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.json", new TextEncoder().encode("{oops"), { type: "application/json" }), f.env, DAY)).status, 415);
  const ok = await handle(put("v1/frames/s1/gatac-fov86-0002.json", new TextEncoder().encode('{"a":1}'), { type: "application/json" }), f.env, DAY);
  assert.equal(ok.status, 201);
});

test("a file over the size cap is refused", async () => {
  const f = fakeEnv(); await f.addCode();
  f.env.MAX_FILE_BYTES = "8";
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG), f.env, DAY)).status, 413);
});

test("a body that does not match its checksum is refused", async () => {
  const f = fakeEnv(); await f.addCode();
  const res = await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { sha: "00".repeat(32) }), f.env, DAY);
  assert.equal(res.status, 400);
  const good = await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { sha: await sha256Hex(PNG) }), f.env, DAY);
  assert.equal(good.status, 201);
});

test("the pause switch stops every upload and the status says so", async () => {
  const f = fakeEnv({ paused: "1" }); await f.addCode();
  const res = await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG), f.env, DAY);
  assert.equal(res.status, 503);
  assert.equal((await res.json()).error, "paused");
  const status = await handle(new Request("https://up.example/v1/status", { headers: { authorization: "Bearer " + CODE } }), f.env, DAY);
  assert.deepEqual(await status.json(), { open: false, code: "ok" });
});

test("the status tells a tester whether their code works", async () => {
  const f = fakeEnv(); await f.addCode();
  const ok = await handle(new Request("https://up.example/v1/status", { headers: { authorization: "Bearer " + CODE } }), f.env, DAY);
  assert.deepEqual(await ok.json(), { open: true, code: "ok" });
  const bad = await handle(new Request("https://up.example/v1/status", { headers: { authorization: "Bearer nope" } }), f.env, DAY);
  assert.deepEqual(await bad.json(), { open: true, code: "unknown" });
});

test("with open uploads an anonymous install token is stored under anon- and a bad token is not", async () => {
  const f = fakeEnv({ tester: null });
  f.env.OPEN_UPLOADS = "1";
  const token = "0123456789abcdef0123456789abcdef";
  const res = await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { code: token }), f.env, DAY);
  assert.equal(res.status, 201);
  const key = "anon-" + (await sha256Hex(token)).slice(0, 12) + "/2026-12-07/s1/argo-fov86-0001.png";
  assert.ok(f.r2.has(key));
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0002.png", PNG, { code: "short" }), f.env, DAY)).status, 401);
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0002.png", PNG, { code: null }), f.env, DAY)).status, 401);
});

test("without open uploads an anonymous token is refused", async () => {
  const f = fakeEnv({ tester: null });
  const res = await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { code: "0123456789abcdef0123456789abcdef" }), f.env, DAY);
  assert.equal(res.status, 401);
  assert.equal(f.r2.size, 0);
});

test("an install switched off in the code list stays off even when uploads are open", async () => {
  const token = "0123456789abcdef0123456789abcdef";
  const f = fakeEnv({ tester: null });
  f.env.OPEN_UPLOADS = "1";
  f.kv.set("code:" + await sha256Hex(token), JSON.stringify({ tester: "anon-x", enabled: false }));
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG, { code: token }), f.env, DAY)).status, 403);
});

test("a tester's daily file cap answers 429", async () => {
  const f = fakeEnv({ tester: { tester: "luke", enabled: true, dailyFiles: 2 } }); await f.addCode();
  for (const n of ["0001", "0002"])
    assert.equal((await handle(put(`v1/frames/s1/argo-fov86-${n}.png`, PNG), f.env, DAY)).status, 201);
  assert.equal((await handle(put("v1/frames/s1/argo-fov86-0003.png", PNG), f.env, DAY)).status, 429);
});

test("anything else is not found", async () => {
  const f = fakeEnv(); await f.addCode();
  assert.equal((await handle(new Request("https://up.example/"), f.env, DAY)).status, 404);
  assert.equal((await handle(new Request("https://up.example/v1/frames/s1/a.png", { method: "GET" }), f.env, DAY)).status, 405);
});

test("the owner can list, read and delete frames with the owner key only", async () => {
  const f = fakeEnv(); await f.addCode();
  await handle(put("v1/frames/s1/argo-fov86-0001.png", PNG), f.env, DAY);
  await handle(put("v1/frames/s1/argo-fov86-0002.png", PNG), f.env, DAY);

  // A tester's code, a wrong key, or no key is refused everywhere on the owner routes.
  assert.equal((await handle(owner("v1/owner/list", { key: CODE }), f.env, DAY)).status, 401);
  assert.equal((await handle(owner("v1/owner/list", { key: "nope" }), f.env, DAY)).status, 401);
  assert.equal((await handle(owner("v1/owner/list", { key: null }), f.env, DAY)).status, 401);

  const list = await handle(owner("v1/owner/list"), f.env, DAY);
  assert.equal(list.status, 200);
  const page = await list.json();
  assert.deepEqual(page.objects.map((o) => o.key), [
    "luke/2026-12-07/s1/argo-fov86-0001.png",
    "luke/2026-12-07/s1/argo-fov86-0002.png",
  ]);
  assert.equal(page.cursor, null);

  const key = page.objects[0].key;
  const got = await handle(owner("v1/owner/object?key=" + encodeURIComponent(key)), f.env, DAY);
  assert.equal(got.status, 200);
  assert.deepEqual(new Uint8Array(await got.arrayBuffer()), PNG);

  const del = await handle(owner("v1/owner/object?key=" + encodeURIComponent(key), { method: "DELETE" }), f.env, DAY);
  assert.equal(del.status, 200);
  assert.equal(f.r2.has(key), false);
  assert.equal((await handle(owner("v1/owner/object?key=" + encodeURIComponent(key)), f.env, DAY)).status, 404);
});

test("an empty owner key on the server refuses everything, and bad keys are refused", async () => {
  const f = fakeEnv(); await f.addCode();
  f.env.OWNER_KEY = "";
  assert.equal((await handle(owner("v1/owner/list", { key: "" }), f.env, DAY)).status, 401);
  f.env.OWNER_KEY = OWNER;
  assert.equal((await handle(owner("v1/owner/object?key=../../etc", { method: "GET" }), f.env, DAY)).status, 400);
});

// ---------------------------------------------------------------- mining stats

const INSTALL = "0123456789abcdef0123456789abcdef";

/** A summary shaped like the app's (src/Mining.Core/Stats/StatsSummary.cs). */
function summary(over = {}) {
  return {
    schema: 1,
    installId: INSTALL,
    day: "2026-12-07",
    app: { version: "1.0.0", windows: "10.0.26300", screen: "3840x2160", uiScale: 1.5, monitors: 2, gameBuild: "10456789" },
    usage: { sessions: 2, minutes: 75, openedDays: ["2026-12-06", "2026-12-07"], pages: { scan: 4 }, options: { palette: "graphite", priceSource: "InGamePlusMarketWhenHigher", breakMode: "solo" } },
    rocks: [{
      day: "2026-12-07", build: "10456789", system: "Stanton", ship: "Argo MOLE", hud: "argo",
      ores: [{ ore: "Quantainium", pct: 24.5, q: 512 }, { ore: "Inert", pct: 75.5, q: null }],
      mass: 9000, resistance: 25.5, instability: 12.25, scu: 40.5, badge: "Easy", ping: 16840, verdict: "can", breakMode: "solo", confident: true,
    }],
    rocksLeftOut: 0,
    pings: [{ day: "2026-12-07", signature: 16840, state: "match", ore: "Quartz", count: 4, n: 3 }],
    reader: [{ hud: "argo", fov: 86, height: 2160, mode: "two", attempted: 10, succeeded: 8, unclear: 2, reasons: { "ping unclear": 2 } }],
    loadouts: [{ day: "2026-12-07", ship: "Argo MOLE", heads: ["Helix II Mining Laser"], modules: ["Rieger-C3 Module"], gadget: null, n: 1 }],
    refinery: { added: 1, completed: 0 },
    updater: { noticeShown: 0, accepted: 0, failed: 0 },
    crashes: [],
    ...over,
  };
}

function postStats(value, { schema = "1", type = "application/json", headers = {} } = {}) {
  const body = typeof value === "string" ? value : JSON.stringify(value);
  return new Request("https://up.example/v1/stats", {
    method: "POST",
    headers: { "content-type": type, "content-length": String(new TextEncoder().encode(body).length), "x-stats-schema": schema, ...headers },
    body,
  });
}

test("a good summary is stored in the stats bucket under the day and a hash of the install id", async () => {
  const f = fakeEnv();
  const res = await handle(postStats(summary()), f.env, DAY);
  assert.equal(res.status, 201);
  const [key] = [...f.stats.keys()];
  const hash = (await sha256Hex(INSTALL)).slice(0, 16);
  assert.match(key, new RegExp(`^stats/2026-12-07/${hash}-\\d+\\.json$`));
  assert.equal(f.r2.size, 0); // never the frames bucket
  const stored = JSON.parse(f.stats.get(key).body);
  assert.equal(stored.rocks[0].ores[0].ore, "Quantainium");
  assert.equal(stored.installId, undefined); // the raw id is not kept
  assert.equal(stored.installHash, await sha256Hex(INSTALL));
});

test("the stats route needs no invite code and stores no IP address", async () => {
  const f = fakeEnv({ tester: null });
  const res = await handle(postStats(summary(), { headers: { "cf-connecting-ip": "203.0.113.9", "x-forwarded-for": "203.0.113.9" } }), f.env, DAY);
  assert.equal(res.status, 201);
  const everything = JSON.stringify([...f.stats.values()]) + JSON.stringify([...f.kv.entries()]) + JSON.stringify([...f.meta.entries()]);
  assert.ok(!everything.includes("203.0.113.9"));
  assert.ok(!everything.includes(INSTALL));
});

test("a summary of the wrong shape is refused and nothing is stored", async () => {
  const f = fakeEnv();
  const bad = [
    summary({ extra: 1 }),
    summary({ schema: 2 }),
    summary({ installId: "Player[FakeHandle]" }),
    summary({ installId: null }),
    summary({ day: "2026-12-07T10:00:00Z" }),
    summary({ rocks: [{ ...summary().rocks[0], ship: "C:\\Users\\someone" }] }),
    summary({ rocks: [{ ...summary().rocks[0], notes: "hi" }] }),
    summary({ pings: [{ ...summary().pings[0], state: "ship" }] }),
    summary({ usage: { ...summary().usage, openedDays: Array.from({ length: 15 }, (_, i) => `2026-11-${String(i + 1).padStart(2, "0")}`) } }),
    summary({ app: { ...summary().app, version: "me@example.com" } }),
    summary({ rocks: Array.from({ length: 401 }, () => summary().rocks[0]) }),
  ];
  for (const b of bad) assert.equal((await handle(postStats(b), f.env, DAY)).status, 400, JSON.stringify(b).slice(0, 80));
  assert.equal((await handle(postStats("{oops"), f.env, DAY)).status, 400);
  assert.equal((await handle(postStats(summary(), { schema: "2" }), f.env, DAY)).status, 400);
  assert.equal((await handle(postStats(summary(), { type: "text/plain" }), f.env, DAY)).status, 415);
  assert.equal((await handle(new Request("https://up.example/v1/stats"), f.env, DAY)).status, 405);
  assert.equal(f.stats.size, 0);
});

test("a summary over 256 KB is refused", async () => {
  const f = fakeEnv();
  const big = JSON.stringify(summary()) + " ".repeat(256 * 1024);
  assert.equal((await handle(postStats(big), f.env, DAY)).status, 413);
  assert.equal(f.stats.size, 0);
});

test("each install may send 48 summaries a day (hourly, plus start and close), and the global byte cap holds", async () => {
  const f = fakeEnv();
  for (let i = 0; i < 48; i++) assert.equal((await handle(postStats(summary()), f.env, DAY)).status, 201);
  const over = await handle(postStats(summary()), f.env, DAY);
  assert.equal(over.status, 429);
  assert.ok(Number(over.headers.get("retry-after")) > 0);
  // Another install still gets through, until the day's byte cap is used up.
  const other = summary({ installId: "f".repeat(32) });
  assert.equal((await handle(postStats(other), f.env, DAY)).status, 201);
  f.env.STATS_GLOBAL_DAILY_BYTES = "10";
  assert.equal((await handle(postStats(summary({ installId: "e".repeat(32) })), f.env, DAY)).status, 429);
});

test("the pause switch stops stats too", async () => {
  const f = fakeEnv({ paused: "1" });
  const res = await handle(postStats(summary()), f.env, DAY);
  assert.equal(res.status, 503);
  assert.equal((await res.json()).error, "paused");
  assert.equal(f.stats.size, 0);
});

test("each accepted summary updates one small record per hashed install", async () => {
  const f = fakeEnv();
  await handle(postStats(summary({ usage: { ...summary().usage, openedDays: ["2026-12-01", "2026-12-07"] } })), f.env, DAY);
  await handle(postStats(summary({ app: { ...summary().app, version: "1.1.0" } })), f.env, new Date("2026-12-09T08:00:00Z"));
  const hash = await sha256Hex(INSTALL);
  const records = [...f.kv.keys()].filter((k) => k.startsWith("install:"));
  assert.deepEqual(records, ["install:" + hash]);
  const rec = f.meta.get("install:" + hash);
  assert.equal(rec.first, "2026-12-01");
  assert.equal(rec.last, "2026-12-09");
  assert.equal(rec.n, 2);
  assert.equal(rec.version, "1.1.0");
  assert.ok(!JSON.stringify(rec).includes(INSTALL));
});

test("the owner's user counts cover installs, this week, new ones, twelve weeks and versions", async () => {
  const f = fakeEnv();
  const id = (c) => c.repeat(32);
  // Week 2026-W49 is Mon 30 Nov .. Sun 6 Dec; W50 starts Mon 7 Dec.
  await handle(postStats(summary({ installId: id("a"), usage: { ...summary().usage, openedDays: ["2026-11-20"] } })), f.env, new Date("2026-11-20T12:00:00Z"));
  await handle(postStats(summary({ installId: id("b"), usage: { ...summary().usage, openedDays: ["2026-12-06"] } })), f.env, new Date("2026-12-06T23:00:00Z"));
  await handle(postStats(summary({ installId: id("c"), usage: { ...summary().usage, openedDays: ["2026-12-07"] }, app: { ...summary().app, version: "1.1.0" } })), f.env, new Date("2026-12-07T01:00:00Z"));

  const now = new Date("2026-12-08T12:00:00Z");
  assert.equal((await handle(owner("v1/owner/stats/users", { key: "nope" }), f.env, now)).status, 401);
  const res = await handle(owner("v1/owner/stats/users"), f.env, now);
  assert.equal(res.status, 200);
  const u = await res.json();
  assert.equal(u.total, 3);
  assert.equal(u.week, "2026-W50");
  assert.equal(u.active7, 2); // b (6 Dec) and c (7 Dec); a was last seen on 20 Nov
  assert.equal(u.activeThisWeek, 1); // only c: b's Sunday is last week
  assert.equal(u.newThisWeek, 1);
  assert.equal(u.weekly.length, 12);
  assert.deepEqual(u.weekly.at(-1), { week: "2026-W50", active: 1 });
  assert.deepEqual(u.weekly.at(-2), { week: "2026-W49", active: 1 });
  assert.equal(u.weekly.find((w) => w.week === "2026-W47").active, 1);
  assert.deepEqual(u.versions, { "1.0.0": 2, "1.1.0": 1 });
});

test("a schema 2 summary may carry the Discord flags and event counts, and one without them is still accepted", async () => {
  const f = fakeEnv();
  const withIt = summary2({ discord: { linked: true, presence: false, events: { signIn: 1, saveOk: 3 } } });
  assert.equal((await handle(postStats(withIt, { schema: "2" }), f.env, DAY)).status, 201);
  const stored = JSON.parse([...f.stats.values()][0].body);
  assert.deepEqual(stored.discord.events, { signIn: 1, saveOk: 3 });
  // an app from before the Discord link sends no such part
  assert.equal((await handle(postStats(summary2({ installId: "b".repeat(32) }), { schema: "2" }), f.env, DAY)).status, 201);
});

test("a bad Discord block is refused", async () => {
  const f = fakeEnv();
  const bad = [
    { linked: "yes", presence: false, events: {} },
    { linked: true, presence: false, events: { "Player[Luke]": 1 } },
    { linked: true, presence: false, events: { signIn: -1 } },
    { linked: true, presence: false, events: {}, username: "miner" },
    { linked: true, events: {} },
  ];
  for (const discord of bad) {
    assert.equal((await handle(postStats(summary2({ discord }), { schema: "2" }), f.env, DAY)).status, 400, JSON.stringify(discord));
  }
});

test("the install record keeps the best rank and every achievement an install has reported", async () => {
  const f = fakeEnv();
  const hash = await sha256Hex(INSTALL);
  await handle(postStats(summary2({ career: { ranksReached: 3, achievements: ["a02", "a01"] } }), { schema: "2" }), f.env, DAY);
  await handle(postStats(summary2({ career: { ranksReached: 5, achievements: ["a05", "a01"] } }), { schema: "2" }), f.env, DAY);
  // an older or odd summary never lowers the rank or drops a badge
  await handle(postStats(summary2({ career: { ranksReached: 2, achievements: [] } }), { schema: "2" }), f.env, DAY);

  const rec = f.meta.get("install:" + hash);
  assert.equal(rec.rank, 5);
  assert.deepEqual(rec.ach, ["a01", "a02", "a05"]);
  assert.ok(JSON.stringify(rec).length < 900, "fits in KV list metadata");
});

test("a summary whose career is still empty (rank 0, no badges) is not counted as a career", async () => {
  const f = fakeEnv();
  await handle(postStats(summary2({ career: { ranksReached: 0, achievements: [] } }), { schema: "2" }), f.env, DAY);
  const rec = f.meta.get("install:" + (await sha256Hex(INSTALL)));
  assert.equal(rec.rank, undefined);
});

test("a schema 1 summary leaves the career off the install record", async () => {
  const f = fakeEnv();
  await handle(postStats(summary()), f.env, DAY);
  const rec = f.meta.get("install:" + (await sha256Hex(INSTALL)));
  assert.equal(rec.rank, undefined);
  assert.equal(rec.ach, undefined);
});

test("the owner's career numbers count installs per rank and per achievement", async () => {
  const f = fakeEnv();
  const id = (c) => c.repeat(32);
  const send = (c, career) => handle(postStats(summary2({ installId: id(c), career }), { schema: "2" }), f.env, DAY);
  await send("a", { ranksReached: 1, achievements: [] });
  await send("b", { ranksReached: 4, achievements: ["a01", "a02"] });
  await send("c", { ranksReached: 4, achievements: ["a01"] });
  await handle(postStats(summary({ installId: id("d") })), f.env, DAY); // an old app: no career

  assert.equal((await handle(owner("v1/owner/stats/career", { key: "nope" }), f.env, DAY)).status, 401);
  const res = await handle(owner("v1/owner/stats/career"), f.env, DAY);
  assert.equal(res.status, 200);
  const c = await res.json();
  assert.equal(c.installs, 4);
  assert.equal(c.withCareer, 3);
  assert.deepEqual(c.ranks, { 1: 1, 4: 2 });
  assert.deepEqual(c.achievements, { a01: 2, a02: 1 });
  assert.equal((await handle(owner("v1/owner/stats/career", { method: "POST" }), f.env, DAY)).status, 405);
});

test("the owner can list and read stats with the owner key only", async () => {
  const f = fakeEnv();
  await handle(postStats(summary()), f.env, DAY);
  for (const key of [CODE, "nope", null]) {
    assert.equal((await handle(owner("v1/owner/stats/list", { key }), f.env, DAY)).status, 401);
    assert.equal((await handle(owner("v1/owner/stats/object?key=stats/x.json", { key }), f.env, DAY)).status, 401);
  }
  const list = await (await handle(owner("v1/owner/stats/list"), f.env, DAY)).json();
  assert.equal(list.objects.length, 1);
  assert.equal(list.cursor, null);
  const got = await handle(owner("v1/owner/stats/object?key=" + encodeURIComponent(list.objects[0].key)), f.env, DAY);
  assert.equal(got.status, 200);
  assert.equal((await got.json()).schema, 1);
  assert.equal((await handle(owner("v1/owner/stats/object?key=" + encodeURIComponent("luke/2026-12-07/s1/x.png")), f.env, DAY)).status, 400);
  assert.equal((await handle(owner("v1/owner/stats/object?key=stats/../x"), f.env, DAY)).status, 400);
  // The frame listing does not show stats.
  assert.deepEqual((await (await handle(owner("v1/owner/list"), f.env, DAY)).json()).objects, []);
});

// ---------------------------------------------------------------- schema 2 (refinery rows, routes, usage days)

/** A schema 2 summary: schema 1's parts plus what StatsSummary.cs adds. */
function summary2(over = {}) {
  const base = summary();
  return {
    ...base,
    schema: 2,
    app: { ...base.app, capture: "wgc" },
    refineryRows: [
      { day: "2026-12-07", station: "Levski", method: "Dinyx Solventation", material: "Quantainium", quality: 700, scuIn: 5, scuOut: 4, costAuec: 1200, valueAuec: 480000, minutes: 90, source: "terminal" },
      { day: "2026-12-07", station: null, method: null, material: "Silicon", quality: null, scuIn: 12.5, scuOut: null, costAuec: null, valueAuec: null, minutes: 30, source: "typed" },
    ],
    refineryRowsLeftOut: 0,
    resources: [{ day: "2026-12-07", material: "Quantainium", scu: 4 }, { day: "2026-12-07", material: "Silicon", scu: 1.5 }],
    routes: [{ day: "2026-12-07", places: ["pyro6", "Hurston Dynamics", "RegionA_1base_ab_pyro_final_set_encounter-003"] }],
    routePlacesLeftOut: 0,
    career: { ranksReached: 0, achievements: [] },
    usageDays: [{ day: "2026-12-07", minutes: 75, sessions: 2, gameMinutes: 60 }],
    shipMinutes: [{ day: "2026-12-07", ship: "ARGO_MOLE", minutes: 55 }],
    economy: { priceLookups: 3, priceFailures: 1 },
    features: { hotkeys: { Mute: 2 }, settingsChanged: { Theme: 1 } },
    ...over,
  };
}

test("a schema 2 summary is accepted and stored", async () => {
  const f = fakeEnv();
  const res = await handle(postStats(summary2(), { schema: "2" }), f.env, DAY);
  assert.equal(res.status, 201);
  const stored = JSON.parse([...f.stats.values()][0].body);
  assert.equal(stored.refineryRows[0].material, "Quantainium");
  assert.equal(stored.routes[0].places[2], "RegionA_1base_ab_pyro_final_set_encounter-003");
  assert.equal(stored.installId, undefined);
});

test("a schema 1 summary is still accepted", async () => {
  const f = fakeEnv();
  assert.equal((await handle(postStats(summary(), { schema: "1" }), f.env, DAY)).status, 201);
});

test("a schema 2 summary with the wrong header, an unknown key or a missing part is refused", async () => {
  const f = fakeEnv();
  assert.equal((await handle(postStats(summary2(), { schema: "1" }), f.env, DAY)).status, 400);
  assert.equal((await handle(postStats(summary2({ extra: 1 }), { schema: "2" }), f.env, DAY)).status, 400);
  const { routes, ...without } = summary2();
  assert.equal((await handle(postStats(without, { schema: "2" }), f.env, DAY)).status, 400);
  assert.equal((await handle(postStats(summary2({ app: { ...summary().app } }), { schema: "2" }), f.env, DAY)).status, 400);
  assert.equal(f.stats.size, 0);
});

test("schema 2 refuses anything that could carry a name, a path, a time or too much", async () => {
  const f = fakeEnv();
  const row = summary2().refineryRows[0];
  const bad = [
    summary2({ routes: [{ day: "2026-12-07", places: ["Player[Bob]"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["PartyMemberMarker_932531272496"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["UnattendedVehicleMarker"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["878932283168"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["NavPoint_Dynamic_283461359071"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["bob@example.com"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: ["C:\Users\Bob"] }] }),
    summary2({ routes: [{ day: "2026-12-07", places: Array.from({ length: 61 }, (_, i) => "p" + i) }] }),
    summary2({ routes: Array.from({ length: 15 }, (_, i) => ({ day: `2026-11-${String(i + 1).padStart(2, "0")}`, places: ["x"] })) }),
    summary2({ routes: [{ day: "2026-12-07T09:35:31Z", places: ["x"] }] }),
    summary2({ refineryRows: [{ ...row, day: "2026-12-07T09:35:31Z" }] }),
    summary2({ refineryRows: [{ ...row, source: "guess" }] }),
    summary2({ refineryRows: [{ ...row, station: "Player[Bob]" }] }),
    summary2({ refineryRows: [{ ...row, scuOut: -1 }] }),
    summary2({ refineryRows: [{ ...row, owner: "Bob" }] }),
    summary2({ refineryRows: Array.from({ length: 201 }, () => row) }),
    summary2({ shipMinutes: [{ day: "2026-12-07", ship: "Player[Bob]", minutes: 5 }] }),
    summary2({ features: { hotkeys: { "Bob@x.com": 1 }, settingsChanged: {} } }),
    summary2({ app: { ...summary2().app, capture: "vnc" } }),
    summary2({ career: { ranksReached: 0, achievements: ["Bob's"] } }),
    summary2({ career: { ranksReached: 16, achievements: [] } }),
    summary2({ career: { ranksReached: 2, achievements: ["a31"] } }),
    summary2({ career: { ranksReached: 2, achievements: ["Regular"] } }),
  ];
  for (const b of bad) assert.equal((await handle(postStats(b, { schema: "2" }), f.env, DAY)).status, 400, JSON.stringify(b).slice(0, 90));
  assert.equal(f.stats.size, 0);
});

test("career codes a01 to a30 and ranks up to 15 are accepted", async () => {
  const f = fakeEnv();
  const ok = summary2({ career: { ranksReached: 15, achievements: ["a01", "a18", "a30"] } });
  assert.equal((await handle(postStats(ok, { schema: "2" }), f.env, DAY)).status, 201);
});

test("the owner's totals sum refined SCU per material, rows per station, places and ship minutes", async () => {
  const f = fakeEnv();
  const id = (c) => c.repeat(32);
  await handle(postStats(summary2({ installId: id("a") }), { schema: "2" }), f.env, DAY);
  await handle(postStats(summary2({ installId: id("b"), day: "2026-12-07" }), { schema: "2" }), f.env, DAY);
  await handle(postStats(summary({ installId: id("c") }), { schema: "1" }), f.env, DAY); // schema 1 adds nothing

  const res = await handle(owner("v1/owner/stats/totals"), f.env, DAY);
  assert.equal(res.status, 200);
  const t = await res.json();
  assert.equal(t.summaries, 3);
  assert.deepEqual(t.refined.Quantainium, { scu: 8, rows: 2 });
  assert.deepEqual(t.refined.Silicon, { scu: 3, rows: 2 });
  assert.equal(t.byStation.Levski, 2);
  assert.equal(t.byStation.unknown, 2);
  assert.equal(t.routes.pyro6, 2);
  assert.equal(t.ships.ARGO_MOLE, 110);
  assert.deepEqual(t.weeks["2026-W50"], { scu: 11, rows: 4 });
});

test("the owner's totals ignore summaries older than thirteen weeks and need the owner key", async () => {
  const f = fakeEnv();
  await handle(postStats(summary2({ day: "2026-01-05" }), { schema: "2" }), f.env, new Date("2026-01-05T10:00:00Z"));
  await handle(postStats(summary2({ installId: "b".repeat(32) }), { schema: "2" }), f.env, DAY);
  const t = await (await handle(owner("v1/owner/stats/totals"), f.env, DAY)).json();
  assert.equal(t.summaries, 1);
  for (const key of [CODE, "nope", null]) assert.equal((await handle(owner("v1/owner/stats/totals", { key }), f.env, DAY)).status, 401);
});

// ---------------------------------------------------------------- boot ping

function postBoot(value, { type = "application/json", method = "POST" } = {}) {
  const body = typeof value === "string" ? value : JSON.stringify(value);
  return new Request("https://up.example/v1/boot", {
    method, headers: { "content-type": type, "content-length": String(new TextEncoder().encode(body).length) },
    body: method === "GET" ? undefined : body,
  });
}
const ping = (over = {}) => ({ installId: INSTALL, version: "1.2.1+abc1234", day: "2026-12-07", ...over });

test("a boot ping is counted per day and in total, with installs counted once a day", async () => {
  const f = fakeEnv();
  assert.equal((await handle(postBoot(ping()), f.env, DAY)).status, 201);
  assert.equal((await handle(postBoot(ping()), f.env, DAY)).status, 201);
  assert.equal((await handle(postBoot(ping({ installId: "b".repeat(32) })), f.env, DAY)).status, 201);

  const res = await handle(owner("v1/owner/stats/boots"), f.env, DAY);
  assert.equal(res.status, 200);
  const b = await res.json();
  assert.equal(b.total, 3);
  assert.deepEqual(b.days.at(-1), { day: "2026-12-07", boots: 3, installs: 2 });
  assert.deepEqual(b.weeks["2026-W50"], { boots: 3 });
});

test("a boot ping with an extra key, a bad id, a bad version or a clock time is refused", async () => {
  const f = fakeEnv();
  const bad = [
    ping({ extra: 1 }), ping({ installId: "Player[Bob]" }), ping({ installId: null }), ping({ version: "me@example.com" }),
    ping({ day: "2026-12-07T10:00:00Z" }), { installId: INSTALL, day: "2026-12-07" }, [],
  ];
  for (const b of bad) assert.equal((await handle(postBoot(b), f.env, DAY)).status, 400, JSON.stringify(b));
  assert.equal((await handle(postBoot("{oops"), f.env, DAY)).status, 400);
  assert.equal((await handle(postBoot(ping(), { type: "text/plain" }), f.env, DAY)).status, 415);
  assert.equal((await handle(postBoot("", { method: "GET" }), f.env, DAY)).status, 405);
  const res = await handle(owner("v1/owner/stats/boots"), f.env, DAY);
  assert.equal((await res.json()).total, 0);
});

test("the boot route needs no invite code, stores no IP and never the raw install id", async () => {
  const f = fakeEnv({ tester: null });
  const req = postBoot(ping());
  req.headers.set("cf-connecting-ip", "203.0.113.9");
  assert.equal((await handle(req, f.env, DAY)).status, 201);
  const everything = JSON.stringify([...f.kv.entries()]) + JSON.stringify([...f.meta.entries()]) + JSON.stringify([...f.stats.values()]);
  assert.ok(!everything.includes("203.0.113.9"));
  assert.ok(!everything.includes(INSTALL));
});

test("the 21st boot ping of a day from one install gets 429 and is not counted", async () => {
  const f = fakeEnv();
  for (let i = 0; i < 20; i++) assert.equal((await handle(postBoot(ping()), f.env, DAY)).status, 201);
  const res = await handle(postBoot(ping()), f.env, DAY);
  assert.equal(res.status, 429);
  assert.ok(res.headers.get("retry-after"));
  assert.equal((await (await handle(owner("v1/owner/stats/boots"), f.env, DAY)).json()).total, 20);
});

test("boot pings past the global daily cap get 429 and write nothing, whatever install id they carry", async () => {
  const f = fakeEnv();
  f.env.BOOTS_GLOBAL_PER_DAY = "3";
  for (const c of ["a", "b", "c"]) assert.equal((await handle(postBoot(ping({ installId: c.repeat(32) })), f.env, DAY)).status, 201);
  const keysBefore = [...f.kv.keys()].sort();
  const res = await handle(postBoot(ping({ installId: "d".repeat(32) })), f.env, DAY);
  assert.equal(res.status, 429);
  assert.deepEqual([...f.kv.keys()].sort(), keysBefore);
  assert.equal((await (await handle(owner("v1/owner/stats/boots"), f.env, DAY)).json()).total, 3);
});

test("the pause switch stops boot pings too", async () => {
  const f = fakeEnv({ paused: "1" });
  assert.equal((await handle(postBoot(ping()), f.env, DAY)).status, 503);
});

test("the owner's boot counts need the owner key", async () => {
  const f = fakeEnv();
  for (const key of [CODE, "nope", null]) assert.equal((await handle(owner("v1/owner/stats/boots", { key }), f.env, DAY)).status, 401);
});
