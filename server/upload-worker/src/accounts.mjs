// Optional Discord accounts: a player who signs in with Discord gets a cloud copy of their career inputs (refinery
// ledger, stats, career state). Discord's access token is used once to read the profile and then dropped; it is never
// stored or logged. The account token handed to the app is 32 random bytes; only its SHA-256 is kept, in the CODES KV
// as "acct:tok:<sha256>" -> Discord id. Everything else lives in the STATS bucket under accounts/<discord id>/.
// Raw install ids and IP addresses are not stored (both only as hashes).
//
// POST   /v1/account/link      { code, verifier, redirectUri, installId? } -> { token, account }; 10 a day per client address
// GET    /v1/account           Bearer: { account, save: { bytes, day } | null }
// PUT    /v1/account/save      Bearer: the save JSON, at most 2 MB, ACCOUNTS_PER_DAY a day; the previous save is kept
// GET    /v1/account/save      Bearer: the save JSON
// POST   /v1/account/signout   Bearer: revokes this token only
// DELETE /v1/account           Bearer: deletes the profile, both saves, every token and the install links
// GET    /v1/owner/accounts    owner key (checked by the main module): linked accounts and their totals
// GET    /v1/owner/accounts/count   owner key: linked, active in the last 7 days, with an online save (numbers only)

import { sha256Hex } from "./worker.mjs";

const DISCORD_API = "https://discord.com/api/v10";
export const MAX_SAVE_BYTES = 2 * 1024 * 1024;
const MAX_LINK_BYTES = 4096;
const LINKS_PER_DAY = 10;
const DEFAULT_SAVES_PER_DAY = 48;
const MAX_TOKENS = 20; // tokens kept per account (one per signed-in PC); the oldest is revoked past this
const COUNTER_TTL = { expirationTtl: 3 * 24 * 3600 };

const CODE = /^[A-Za-z0-9._~-]{1,512}$/;
const VERIFIER = /^[A-Za-z0-9._~-]{43,128}$/; // RFC 7636
const REDIRECT = /^http:\/\/(127\.0\.0\.1|localhost):\d{1,5}\/callback\/?$/;
const INSTALL = /^[0-9a-f]{32}$/;
const TOKEN = /^[0-9a-f]{64}$/;
const SNOWFLAKE = /^\d{1,24}$/;

/** The /v1/account routes. Null when the path is not one of them. <day> is today's UTC day, "yyyy-MM-dd". */
export async function handleAccount(request, env, day) {
  const parts = new URL(request.url).pathname.split("/").filter(Boolean);
  if (parts[0] !== "v1" || parts[1] !== "account" || parts.length > 3) return null;
  if (env.PAUSED === "1") return json(503, { error: "paused" });
  const route = parts[2] ?? "";

  if (route === "link") return request.method === "POST" ? link(request, env, day) : json(405, { error: "use POST" });
  if (!["", "save", "signout"].includes(route)) return json(404, { error: "not found" });

  const who = await signedIn(request, env);
  if (!who) return json(401, { error: "token not accepted" });

  if (route === "" && request.method === "GET") return json(200, { account: publicAccount(who.profile), save: saveInfo(who.profile) });
  if (route === "save" && request.method === "PUT") return putSave(request, env, day, who);
  if (route === "save" && request.method === "GET") {
    const text = await readText(env, saveKey(who.profile.id));
    return text === null ? json(404, { error: "no save" }) : new Response(text, { headers: { "content-type": "application/json" } });
  }
  if (route === "signout" && request.method === "POST") {
    await env.CODES.delete("acct:tok:" + who.tokenHash);
    await writeProfile(env, { ...who.profile, tokens: who.profile.tokens.filter((t) => t !== who.tokenHash) });
    return new Response(null, { status: 204 });
  }
  if (route === "" && request.method === "DELETE") return unlink(env, day, who.profile);
  return json(405, { error: "method not allowed" });
}

/** Deletes everything kept for the account: tokens, both saves, the profile (with its install links) and the save counters. */
async function unlink(env, day, profile) {
  for (const t of profile.tokens || []) await env.CODES.delete("acct:tok:" + t);
  await env.STATS.delete([saveKey(profile.id), prevKey(profile.id), profileKey(profile.id)]);
  const today = new Date(day + "T00:00:00Z").getTime();
  for (let i = 0; i < 3; i++) await env.CODES.delete(`acctsave:${new Date(today - i * 86400000).toISOString().slice(0, 10)}:${profile.id}`);
  return new Response(null, { status: 204 });
}

/** The owner's list of linked accounts (the caller has checked the owner key). Tokens and saves are not included. */
export async function ownerAccounts(env) {
  const accounts = [];
  let cursor;
  do {
    const page = await env.STATS.list({ prefix: "accounts/", cursor, limit: 500 });
    for (const o of page.objects) {
      if (!o.key.endsWith("/profile.json")) continue;
      const p = await readProfile(env, o.key.split("/")[1]);
      if (p) accounts.push({ id: p.id, username: p.username, installIds: p.installIds || [], firstDay: p.firstDay, lastDay: p.lastDay, saveBytes: p.saveBytes || 0 });
    }
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);
  return { accounts };
}

/**
 * The owner's headline numbers for linked accounts (the caller has checked the owner key): how many are linked, how many were
 * seen in the last 7 days (UTC days, today included), and how many have a save online. Counts only: no names or ids.
 */
export async function ownerAccountCount(env, day) {
  const today = new Date(day + "T00:00:00Z").getTime();
  const since = new Date(today - 6 * 86400000).toISOString().slice(0, 10);
  let linked = 0, active = 0, withSave = 0, cursor;
  do {
    const page = await env.STATS.list({ prefix: "accounts/", cursor, limit: 500 });
    for (const o of page.objects) {
      if (!o.key.endsWith("/profile.json")) continue;
      const p = await readProfile(env, o.key.split("/")[1]);
      if (!p) continue;
      linked++;
      if (typeof p.lastDay === "string" && p.lastDay >= since) active++;
      if (p.saveDay) withSave++;
    }
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);
  return { linked, activeLast7Days: active, withSave, day };
}

/** The account behind the request's bearer token: { tokenHash, profile }, or null. */
async function signedIn(request, env) {
  const h = request.headers.get("authorization") || "";
  const token = h.startsWith("Bearer ") ? h.slice(7).trim() : "";
  if (!TOKEN.test(token)) return null;
  const tokenHash = await sha256Hex(token);
  const id = await env.CODES.get("acct:tok:" + tokenHash);
  if (!id) return null;
  const profile = await readProfile(env, id);
  if (!profile || !(profile.tokens || []).includes(tokenHash)) return null;
  return { tokenHash, profile };
}

const saveInfo = (p) => (p.saveDay ? { bytes: p.saveBytes, day: p.saveDay } : null);

// ---------------------------------------------------------------- save

async function putSave(request, env, day, { profile }) {
  const body = await readBody(request, MAX_SAVE_BYTES);
  if (body === null) return json(413, { error: "save too large" });
  const text = new TextDecoder().decode(body);
  let value;
  try {
    value = JSON.parse(text);
  } catch {
    return json(400, { error: "not JSON" });
  }
  if (value === null || typeof value !== "object" || Array.isArray(value)) return json(400, { error: "bad save" });

  const capKey = `acctsave:${day}:${profile.id}`;
  const done = (await env.CODES.get(capKey, "json")) || { n: 0 };
  if (done.n + 1 > Number(env.ACCOUNTS_PER_DAY || DEFAULT_SAVES_PER_DAY)) return json(429, { error: "daily limit reached" }, { "retry-after": "3600" });

  const previous = await readText(env, saveKey(profile.id));
  const meta = { httpMetadata: { contentType: "application/json" } };
  if (previous !== null) await env.STATS.put(prevKey(profile.id), previous, meta);
  await env.STATS.put(saveKey(profile.id), text, meta);
  await env.CODES.put(capKey, JSON.stringify({ n: done.n + 1 }), COUNTER_TTL);
  await writeProfile(env, { ...profile, lastDay: day, saveBytes: body.length, saveDay: day });
  return new Response(null, { status: 204 });
}

// ---------------------------------------------------------------- link

async function link(request, env, day) {
  if (!env.DISCORD_CLIENT_ID) return json(503, { error: "discord not set up" });
  const body = await readBody(request, MAX_LINK_BYTES);
  if (body === null) return json(413, { error: "too large" });
  let value;
  try {
    value = JSON.parse(new TextDecoder().decode(body));
  } catch {
    return json(400, { error: "not JSON" });
  }
  const { code, verifier, redirectUri, installId } = value ?? {};
  if (typeof code !== "string" || !CODE.test(code) || typeof verifier !== "string" || !VERIFIER.test(verifier) ||
      typeof redirectUri !== "string" || !REDIRECT.test(redirectUri) ||
      (installId !== undefined && installId !== null && (typeof installId !== "string" || !INSTALL.test(installId))))
    return json(400, { error: "bad body" });

  // Every attempt counts, so a client cannot try codes without limit.
  const address = request.headers.get("cf-connecting-ip") || "unknown";
  const capKey = `acctlink:${day}:${(await sha256Hex(address)).slice(0, 16)}`;
  const tries = (await env.CODES.get(capKey, "json")) || { n: 0 };
  if (tries.n + 1 > LINKS_PER_DAY) return json(429, { error: "daily limit reached" }, { "retry-after": "3600" });
  await env.CODES.put(capKey, JSON.stringify({ n: tries.n + 1 }), COUNTER_TTL);

  const user = await discordUser(env, { code, verifier, redirectUri });
  if (user.error) return json(user.status, { error: user.error });

  const token = randomHex(32);
  const tokenHash = await sha256Hex(token);
  const old = await readProfile(env, user.id);
  const installs = new Set(old?.installIds || []);
  if (installId) installs.add((await sha256Hex(installId)).slice(0, 16));
  const tokens = [...(old?.tokens || []), tokenHash];
  for (const gone of tokens.splice(0, Math.max(0, tokens.length - MAX_TOKENS))) await env.CODES.delete("acct:tok:" + gone);
  const profile = {
    ...user,
    installIds: [...installs],
    firstDay: old?.firstDay || day,
    lastDay: day,
    saveBytes: old?.saveBytes ?? 0,
    saveDay: old?.saveDay ?? null,
    tokens,
  };
  await env.CODES.put("acct:tok:" + tokenHash, user.id);
  await writeProfile(env, profile);
  return json(200, { token, account: publicAccount(profile) });
}

/** Exchanges the code and reads /users/@me. Answers { id, username, displayName, avatar } or { status, error }. */
async function discordUser(env, { code, verifier, redirectUri }) {
  const form = new URLSearchParams({
    grant_type: "authorization_code", code, redirect_uri: redirectUri, client_id: env.DISCORD_CLIENT_ID, code_verifier: verifier,
  });
  if (env.DISCORD_CLIENT_SECRET) form.set("client_secret", env.DISCORD_CLIENT_SECRET);
  let access;
  try {
    const res = await send(env, DISCORD_API + "/oauth2/token", {
      method: "POST",
      headers: { "content-type": "application/x-www-form-urlencoded", accept: "application/json" },
      body: form.toString(),
    });
    if (res.status >= 400 && res.status < 500) return { status: 401, error: "discord refused the code" };
    if (!res.ok) return { status: 502, error: "discord unavailable" };
    access = (await res.json())?.access_token;
  } catch {
    return { status: 502, error: "discord unavailable" };
  }
  if (typeof access !== "string" || !access) return { status: 502, error: "discord unavailable" };

  try {
    const res = await send(env, DISCORD_API + "/users/@me", { headers: { authorization: "Bearer " + access, accept: "application/json" } });
    access = null; // used once, never kept
    if (!res.ok) return { status: 502, error: "discord unavailable" };
    const u = await res.json();
    if (!u || typeof u.id !== "string" || !SNOWFLAKE.test(u.id) || typeof u.username !== "string") return { status: 502, error: "discord unavailable" };
    return {
      id: u.id,
      username: u.username.slice(0, 64),
      displayName: (typeof u.global_name === "string" && u.global_name ? u.global_name : u.username).slice(0, 64),
      avatar: typeof u.avatar === "string" && /^[A-Za-z0-9_]{1,64}$/.test(u.avatar) ? u.avatar : null,
    };
  } catch {
    return { status: 502, error: "discord unavailable" };
  }
}

// Tests hand in env.fetch; the Worker uses the global fetch.
function send(env, url, init) {
  return env.fetch ? env.fetch(url, init) : fetch(url, init);
}

// ---------------------------------------------------------------- storage

const profileKey = (id) => `accounts/${id}/profile.json`;
const saveKey = (id) => `accounts/${id}/save.json`;
const prevKey = (id) => `accounts/${id}/save.prev.json`;

async function readProfile(env, id) {
  const text = await readText(env, profileKey(id));
  if (text === null) return null;
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

async function writeProfile(env, profile) {
  await env.STATS.put(profileKey(profile.id), JSON.stringify(profile), { httpMetadata: { contentType: "application/json" } });
}

async function readText(env, key) {
  const obj = await env.STATS.get(key);
  if (!obj) return null;
  return typeof obj.body === "string" ? obj.body : await new Response(obj.body).text();
}

const publicAccount = (p) => ({ id: p.id, username: p.username, displayName: p.displayName, avatar: p.avatar });

// ---------------------------------------------------------------- helpers

/** The body as bytes, or null when it is over <max> (declared or actual). */
async function readBody(request, max) {
  const declared = Number(request.headers.get("content-length"));
  if (Number.isFinite(declared) && declared > max) return null;
  const body = new Uint8Array(await request.arrayBuffer());
  return body.length > max ? null : body;
}

function randomHex(bytes) {
  return [...crypto.getRandomValues(new Uint8Array(bytes))].map((b) => b.toString(16).padStart(2, "0")).join("");
}

function json(status, value, headers = {}) {
  return new Response(JSON.stringify(value), { status, headers: { "content-type": "application/json", ...headers } });
}
