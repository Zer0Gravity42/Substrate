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
  const r2 = new Map();
  return {
    kv, r2,
    env: {
      PAUSED: paused,
      MAX_FILE_BYTES: "20000000",
      GLOBAL_DAILY_BYTES: "10000000000",
      CODES: {
        get: async (k, type) => { const v = kv.get(k); return v === undefined ? null : type === "json" ? JSON.parse(v) : v; },
        put: async (k, v) => { kv.set(k, v); },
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
