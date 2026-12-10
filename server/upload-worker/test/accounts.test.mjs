// Run with: node --test server/upload-worker/test/accounts.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import { handle, sha256Hex } from "../src/worker.mjs";

const DAY = new Date("2026-12-10T10:00:00Z");
const OWNER = "owner-key-for-tests-0000000000";
const CLIENT_ID = "123456789012345678";
const REDIRECT = "http://127.0.0.1:53134/callback";
const VERIFIER = "v".repeat(64);
const INSTALL = "0123456789abcdef0123456789abcdef";
const ACCESS = "discord-access-token-must-not-be-kept";
const USER = { id: "80351110224678912", username: "miner", global_name: "Miner Joe", avatar: "a1b2c3d4e5f6" };

/** In-memory stand-ins for the KV namespace, the STATS bucket and Discord. <discord> answers each call (url, init). */
function fakeEnv({ paused = "0", discord } = {}) {
  const kv = new Map();
  const stats = new Map();
  const calls = [];
  const answer = discord || defaultDiscord;
  return {
    kv, stats, calls,
    env: {
      PAUSED: paused,
      OWNER_KEY: OWNER,
      DISCORD_CLIENT_ID: CLIENT_ID,
      ACCOUNTS_PER_DAY: "48",
      fetch: async (url, init = {}) => { calls.push({ url: String(url), init }); return answer(String(url), init); },
      CODES: {
        get: async (k, type) => { const v = kv.get(k); return v === undefined ? null : type === "json" ? JSON.parse(v) : v; },
        put: async (k, v) => { kv.set(k, v); },
        delete: async (k) => { kv.delete(k); },
        list: async ({ prefix = "" } = {}) => ({
          keys: [...kv.keys()].filter((k) => k.startsWith(prefix)).sort().map((name) => ({ name })), list_complete: true,
        }),
      },
      STATS: {
        put: async (key, body, opts) => { stats.set(key, { body: typeof body === "string" ? body : new TextDecoder().decode(body), opts }); return { key }; },
        get: async (key) => { const o = stats.get(key); return o ? { body: o.body, httpMetadata: o.opts?.httpMetadata } : null; },
        delete: async (keys) => { for (const k of [].concat(keys)) stats.delete(k); },
        list: async ({ prefix = "", cursor, limit = 1000 } = {}) => {
          const keys = [...stats.keys()].filter((k) => k.startsWith(prefix)).sort();
          const start = cursor ? Number(cursor) : 0;
          const slice = keys.slice(start, start + limit);
          const more = start + limit < keys.length;
          return { objects: slice.map((key) => ({ key, size: stats.get(key).body.length, uploaded: DAY })), truncated: more, cursor: more ? String(start + limit) : undefined };
        },
      },
    },
  };
}

function defaultDiscord(url, init) {
  if (url === "https://discord.com/api/v10/oauth2/token") {
    const form = new URLSearchParams(init.body);
    if (form.get("code") !== "good-code") return jsonResponse(400, { error: "invalid_grant" });
    return jsonResponse(200, { access_token: ACCESS, token_type: "Bearer", expires_in: 604800, scope: "identify" });
  }
  if (url === "https://discord.com/api/v10/users/@me") {
    if (init.headers?.authorization !== "Bearer " + ACCESS) return jsonResponse(401, { message: "401: Unauthorized" });
    return jsonResponse(200, USER);
  }
  return jsonResponse(404, {});
}

function jsonResponse(status, value) {
  return new Response(JSON.stringify(value), { status, headers: { "content-type": "application/json" } });
}

function req(path, { method = "GET", token, body, headers = {} } = {}) {
  const h = { ...headers };
  if (token) h.authorization = "Bearer " + token;
  if (body !== undefined && !h["content-type"]) h["content-type"] = "application/json";
  return new Request("https://up.example/" + path, { method, headers: h, body });
}

function linkBody(over = {}) {
  return JSON.stringify({ code: "good-code", verifier: VERIFIER, redirectUri: REDIRECT, installId: INSTALL, ...over });
}

async function link(f, over = {}, headers = {}) {
  return handle(req("v1/account/link", { method: "POST", body: linkBody(over), headers }), f.env, DAY);
}

async function linked(f) {
  const res = await link(f);
  assert.equal(res.status, 200);
  return (await res.json()).token;
}

const everything = (f) => [...f.kv.keys(), ...f.kv.values(), ...[...f.stats.keys()], ...[...f.stats.values()].map((o) => o.body)].join("\n");

// ---------------------------------------------------------------- link

test("link exchanges the code with Discord and answers a token and the profile", async () => {
  const f = fakeEnv();
  const res = await link(f);
  assert.equal(res.status, 200);
  const body = await res.json();
  assert.match(body.token, /^[0-9a-f]{64}$/);
  assert.deepEqual(body.account, { id: USER.id, username: "miner", displayName: "Miner Joe", avatar: "a1b2c3d4e5f6" });

  const exchange = f.calls[0];
  assert.equal(exchange.url, "https://discord.com/api/v10/oauth2/token");
  assert.equal(exchange.init.method, "POST");
  const form = new URLSearchParams(exchange.init.body);
  assert.equal(form.get("grant_type"), "authorization_code");
  assert.equal(form.get("code"), "good-code");
  assert.equal(form.get("redirect_uri"), REDIRECT);
  assert.equal(form.get("client_id"), CLIENT_ID);
  assert.equal(form.get("code_verifier"), VERIFIER);
  assert.equal(form.has("client_secret"), false);
  assert.equal(f.calls[1].url, "https://discord.com/api/v10/users/@me");

  assert.equal(f.kv.get("acct:tok:" + (await sha256Hex(body.token))), USER.id);
  const profile = JSON.parse(f.stats.get(`accounts/${USER.id}/profile.json`).body);
  assert.equal(profile.username, "miner");
  assert.deepEqual(profile.installIds, [(await sha256Hex(INSTALL)).slice(0, 16)]);
  assert.equal(profile.firstDay, "2026-12-10");
  assert.equal(profile.lastDay, "2026-12-10");
});

test("link sends the client secret only when one is set", async () => {
  const f = fakeEnv();
  f.env.DISCORD_CLIENT_SECRET = "shh";
  await linked(f);
  assert.equal(new URLSearchParams(f.calls[0].init.body).get("client_secret"), "shh");
});

test("a user with no display name or avatar gets the username and null", async () => {
  const f = fakeEnv({
    discord: (url, init) => url.endsWith("/users/@me") ? jsonResponse(200, { id: "42", username: "plain", global_name: null, avatar: null }) : defaultDiscord(url, init),
  });
  const res = await link(f);
  assert.deepEqual((await res.json()).account, { id: "42", username: "plain", displayName: "plain", avatar: null });
});

test("a code Discord refuses gives 401 and stores nothing", async () => {
  const f = fakeEnv();
  const res = await link(f, { code: "bad-code" });
  assert.equal(res.status, 401);
  assert.equal([...f.kv.keys()].filter((k) => k.startsWith("acct:tok:")).length, 0);
  assert.equal(f.stats.size, 0);
});

test("a bad link body gives 400 without calling Discord", async () => {
  const f = fakeEnv();
  for (const over of [{ code: "" }, { verifier: "short" }, { redirectUri: 5 }, { installId: "not-an-install" }]) {
    assert.equal((await link(f, over)).status, 400, JSON.stringify(over));
  }
  const notJson = await handle(req("v1/account/link", { method: "POST", body: "{oops" }), f.env, DAY);
  assert.equal(notJson.status, 400);
  assert.equal(f.calls.length, 0);
});

test("neither the account token nor the Discord token is stored in the clear", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  const all = everything(f);
  assert.ok(!all.includes(token));
  assert.ok(!all.includes(ACCESS));
});

test("linking again from another install keeps both install ids and the first day", async () => {
  const f = fakeEnv();
  await linked(f);
  await handle(req("v1/account/link", { method: "POST", body: linkBody({ installId: "f".repeat(32) }) }), f.env, new Date("2026-12-12T10:00:00Z"));
  const profile = JSON.parse(f.stats.get(`accounts/${USER.id}/profile.json`).body);
  assert.equal(profile.installIds.length, 2);
  assert.equal(profile.firstDay, "2026-12-10");
  assert.equal(profile.lastDay, "2026-12-12");
});

test("link is capped at 10 a day per client address", async () => {
  const f = fakeEnv();
  const ip = { "cf-connecting-ip": "203.0.113.7" };
  for (let i = 0; i < 10; i++) assert.equal((await link(f, {}, ip)).status, 200);
  assert.equal((await link(f, {}, ip)).status, 429);
  assert.equal((await link(f, {}, { "cf-connecting-ip": "203.0.113.8" })).status, 200);
  assert.ok(!everything(f).includes("203.0.113.7"));
});

// ---------------------------------------------------------------- account and save

const SAVE = (n) => JSON.stringify({ version: 1, day: "2026-12-10", ledger: [{ id: "o" + n }], stats: { n }, career: {} });

test("GET /v1/account answers the profile and no save yet", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  const res = await handle(req("v1/account", { token }), f.env, DAY);
  assert.equal(res.status, 200);
  assert.deepEqual(await res.json(), {
    account: { id: USER.id, username: "miner", displayName: "Miner Joe", avatar: "a1b2c3d4e5f6" }, save: null,
  });
});

test("a save round trips and the previous one is kept as save.prev.json", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(1) }), f.env, DAY)).status, 204);
  assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(2) }), f.env, DAY)).status, 204);

  const got = await handle(req("v1/account/save", { token }), f.env, DAY);
  assert.equal(got.status, 200);
  assert.deepEqual(await got.json(), JSON.parse(SAVE(2)));
  assert.deepEqual(JSON.parse(f.stats.get(`accounts/${USER.id}/save.prev.json`).body), JSON.parse(SAVE(1)));

  const info = await (await handle(req("v1/account", { token }), f.env, DAY)).json();
  assert.deepEqual(info.save, { bytes: SAVE(2).length, day: "2026-12-10" });
});

test("GET /v1/account/save with no save gives 404", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  assert.equal((await handle(req("v1/account/save", { token }), f.env, DAY)).status, 404);
});

test("a save that is not a JSON object gives 400", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: "{oops" }), f.env, DAY)).status, 400);
  assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: "[1,2]" }), f.env, DAY)).status, 400);
  assert.ok(!f.stats.has(`accounts/${USER.id}/save.json`));
});

test("a save over 2 MB gives 413 and is not stored", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  const big = JSON.stringify({ version: 1, day: "2026-12-10", ledger: [], stats: { pad: "x".repeat(2 * 1024 * 1024) }, career: {} });
  assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: big }), f.env, DAY)).status, 413);
  assert.ok(!f.stats.has(`accounts/${USER.id}/save.json`));
});

test("saves are capped per account per day", async () => {
  const f = fakeEnv();
  f.env.ACCOUNTS_PER_DAY = "3";
  const token = await linked(f);
  for (let i = 0; i < 3; i++) assert.equal((await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(i) }), f.env, DAY)).status, 204);
  const over = await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(9) }), f.env, DAY);
  assert.equal(over.status, 429);
  assert.deepEqual(JSON.parse(f.stats.get(`accounts/${USER.id}/save.json`).body), JSON.parse(SAVE(2)));
  const tomorrow = await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(9) }), f.env, new Date("2026-12-11T10:00:00Z"));
  assert.equal(tomorrow.status, 204);
});

test("a wrong or missing bearer gives 401 on every account route", async () => {
  const f = fakeEnv();
  await linked(f);
  for (const token of [undefined, "nope", "0".repeat(64)]) {
    for (const [path, method, body] of [["v1/account", "GET"], ["v1/account", "DELETE"], ["v1/account/save", "GET"],
      ["v1/account/save", "PUT", SAVE(1)], ["v1/account/signout", "POST"]]) {
      const res = await handle(req(path, { method, token, body }), f.env, DAY);
      assert.equal(res.status, 401, `${method} ${path} with ${token}`);
    }
  }
  assert.ok(!f.stats.has(`accounts/${USER.id}/save.json`));
});

// ---------------------------------------------------------------- sign out and delete

test("sign out revokes only that token", async () => {
  const f = fakeEnv();
  const first = await linked(f);
  const second = await linked(f);
  assert.equal((await handle(req("v1/account/signout", { method: "POST", token: first }), f.env, DAY)).status, 204);
  assert.equal((await handle(req("v1/account", { token: first }), f.env, DAY)).status, 401);
  assert.equal((await handle(req("v1/account", { token: second }), f.env, DAY)).status, 200);
  assert.ok(!f.kv.has("acct:tok:" + (await sha256Hex(first))));
  assert.ok(f.stats.has(`accounts/${USER.id}/profile.json`));
});

test("DELETE removes the profile, both saves, every token and the install links", async () => {
  const f = fakeEnv();
  const first = await linked(f);
  const second = await linked(f);
  await handle(req("v1/account/save", { method: "PUT", token: first, body: SAVE(1) }), f.env, DAY);
  await handle(req("v1/account/save", { method: "PUT", token: first, body: SAVE(2) }), f.env, DAY);
  assert.equal(f.stats.size, 3);

  assert.equal((await handle(req("v1/account", { method: "DELETE", token: first }), f.env, DAY)).status, 204);
  assert.deepEqual([...f.stats.keys()].filter((k) => k.startsWith("accounts/")), []);
  assert.deepEqual([...f.kv.keys()].filter((k) => k.startsWith("acct:tok:")), []);
  assert.ok(!everything(f).includes(USER.id));
  assert.ok(!everything(f).includes((await sha256Hex(INSTALL)).slice(0, 16)));
  assert.equal((await handle(req("v1/account", { token: second }), f.env, DAY)).status, 401);
});

test("the pause switch gives 503 on every account route", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  f.env.PAUSED = "1";
  for (const [path, method, body, t] of [["v1/account/link", "POST", linkBody()], ["v1/account", "GET", undefined, token],
    ["v1/account", "DELETE", undefined, token], ["v1/account/save", "GET", undefined, token], ["v1/account/save", "PUT", SAVE(1), token],
    ["v1/account/signout", "POST", undefined, token]]) {
    const res = await handle(req(path, { method, token: t, body }), f.env, DAY);
    assert.equal(res.status, 503, `${method} ${path}`);
    assert.equal((await res.json()).error, "paused");
  }
  assert.equal(f.calls.length, 2); // only the first link reached Discord
});

// ---------------------------------------------------------------- owner

test("the owner list needs the owner key and shows each account's totals", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  await handle(req("v1/account/save", { method: "PUT", token, body: SAVE(1) }), f.env, DAY);

  assert.equal((await handle(req("v1/owner/accounts"), f.env, DAY)).status, 401);
  assert.equal((await handle(req("v1/owner/accounts", { token }), f.env, DAY)).status, 401);

  const res = await handle(req("v1/owner/accounts", { token: OWNER }), f.env, DAY);
  assert.equal(res.status, 200);
  assert.deepEqual(await res.json(), {
    accounts: [{
      id: USER.id, username: "miner", installIds: [(await sha256Hex(INSTALL)).slice(0, 16)],
      firstDay: "2026-12-10", lastDay: "2026-12-10", saveBytes: SAVE(1).length,
    }],
  });
});

function seedProfile(f, id, over = {}) {
  f.stats.set(`accounts/${id}/profile.json`, { body: JSON.stringify({ id, username: "u" + id, tokens: [], installIds: [], firstDay: "2026-11-01", lastDay: "2026-12-10", ...over }) });
}

test("the owner count gives linked accounts, those seen in the last 7 days and those with an online save", async () => {
  const f = fakeEnv();
  seedProfile(f, "1", { lastDay: "2026-12-10", saveDay: "2026-12-10", saveBytes: 900 });
  seedProfile(f, "2", { lastDay: "2026-12-04" });
  seedProfile(f, "3", { lastDay: "2026-12-03", saveDay: "2026-12-01", saveBytes: 50 });
  seedProfile(f, "4", { lastDay: "2026-11-02" });

  const res = await handle(req("v1/owner/accounts/count", { token: OWNER }), f.env, DAY);

  assert.equal(res.status, 200);
  assert.deepEqual(await res.json(), { linked: 4, activeLast7Days: 2, withSave: 2, day: "2026-12-10" });
});

test("the owner count is zero with no accounts and never lists names", async () => {
  const f = fakeEnv();
  const res = await handle(req("v1/owner/accounts/count", { token: OWNER }), f.env, DAY);
  assert.deepEqual(await res.json(), { linked: 0, activeLast7Days: 0, withSave: 0, day: "2026-12-10" });

  seedProfile(f, "9");
  const text = await (await handle(req("v1/owner/accounts/count", { token: OWNER }), f.env, DAY)).text();
  assert.ok(!text.includes("u9"), "no usernames in the count");
});

test("the owner count needs the owner key and only answers GET", async () => {
  const f = fakeEnv();
  const token = await linked(f);
  assert.equal((await handle(req("v1/owner/accounts/count"), f.env, DAY)).status, 401);
  assert.equal((await handle(req("v1/owner/accounts/count", { token }), f.env, DAY)).status, 401);
  assert.equal((await handle(req("v1/owner/accounts/count", { method: "POST", token: OWNER }), f.env, DAY)).status, 405);
});

test("link answers 503 while no Discord client id is set", async () => {
  const f = fakeEnv();
  f.env.DISCORD_CLIENT_ID = "";
  const res = await link(f);
  assert.equal(res.status, 503);
  assert.equal(f.calls.length, 0);
});
