// Training-frame upload endpoint: testers' apps PUT the frames the reader struggled with; they land in a private R2 bucket.
// No secrets live here. A tester's invite code is checked by its SHA-256 against the CODES KV namespace; the code itself
// is never stored. With OPEN_UPLOADS=1 the app needs no invite code: it sends an anonymous per-install token (16-64
// letters and digits), kept under "anon-<first 12 hex of its SHA-256>"; a code listed in CODES still wins, so one install
// can be switched off. IP addresses are not stored. Objects are deleted by the bucket's 30-day lifecycle rule.
//
// PUT /v1/frames/<session>/<file>   Authorization: Bearer <invite code>
//     <file> is a capture name (argo-fov86-0001.png / .json, optionally -crop<n>); PNG or JSON only.
//     Optional X-Content-SHA256: hex SHA-256 of the body; a mismatch is refused.
// GET /v1/status                     Authorization optional: { open, code: "ok" | "unknown" | "none" }
// POST /v1/stats and the owner's stats routes: see stats.mjs.
// /v1/account (Discord sign-in and the cloud save) and GET /v1/owner/accounts: see accounts.mjs.

import { statsRoute, bootRoute, ownerStatsRoute } from "./stats.mjs";
import { handleAccount, ownerAccounts, ownerAccountCount } from "./accounts.mjs";

const NAME = /^(argo|gatac|misc|drake)-fov\d{2,3}-\d{4}(-crop\d{1,2})?\.(png|json)$/;
const SESSION = /^[A-Za-z0-9-]{1,40}$/;
const PNG_MAGIC = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
const DEFAULT_DAILY_FILES = 300;
const DEFAULT_DAILY_BYTES = 1_500_000_000;
const MAX_JSON_BYTES = 1_000_000;
const ANON_TOKEN = /^[A-Za-z0-9]{16,64}$/;

export default {
  async fetch(request, env) {
    try {
      return await handle(request, env, new Date());
    } catch (e) {
      return json(500, { error: "server error" });
    }
  },
};

export async function handle(request, env, now) {
  const url = new URL(request.url);
  const parts = url.pathname.split("/").filter(Boolean);

  if (parts.length === 2 && parts[0] === "v1" && parts[1] === "status") {
    const open = env.PAUSED !== "1";
    const code = bearer(request);
    if (!code) return json(200, { open, code: "none" });
    const tester = await testerFor(env, code);
    return json(200, { open, code: tester && tester.enabled !== false ? "ok" : "unknown" });
  }

  if (parts.length === 2 && parts[0] === "v1" && parts[1] === "stats") return statsRoute(request, env, now, { sha256Hex, json });

  if (parts.length === 2 && parts[0] === "v1" && parts[1] === "boot") return bootRoute(request, env, now, { sha256Hex, json });

  if (parts[0] === "v1" && parts[1] === "account") {
    const account = await handleAccount(request, env, now.toISOString().slice(0, 10));
    if (account) return account;
  }

  if (parts[0] === "v1" && parts[1] === "owner") return ownerRoute(request, env, url, parts, now);

  if (parts[0] !== "v1" || parts[1] !== "frames") return json(404, { error: "not found" });
  if (request.method !== "PUT") return json(405, { error: "use PUT" });
  if (env.PAUSED === "1") return json(503, { error: "paused" });

  const code = bearer(request);
  const tester = await testerFor(env, code);
  if (!tester) return json(401, { error: "invite code not accepted" });
  if (tester.enabled === false) return json(403, { error: "invite code switched off" });

  if (parts.length !== 4 || !SESSION.test(parts[2]) || !NAME.test(parts[3])) return json(400, { error: "bad path" });
  const [, , session, file] = parts;
  const isPng = file.endsWith(".png");
  const wantType = isPng ? "image/png" : "application/json";
  if ((request.headers.get("content-type") || "").split(";")[0].trim() !== wantType) return json(415, { error: "wrong content type" });

  const max = Number(env.MAX_FILE_BYTES || 20_000_000);
  const declared = Number(request.headers.get("content-length"));
  if (!Number.isFinite(declared) || declared <= 0) return json(411, { error: "content-length required" });
  if (declared > (isPng ? max : MAX_JSON_BYTES)) return json(413, { error: "file too large" });

  const body = new Uint8Array(await request.arrayBuffer());
  if (body.length !== declared || body.length > (isPng ? max : MAX_JSON_BYTES)) return json(413, { error: "file too large" });
  if (isPng ? !PNG_MAGIC.every((b, i) => body[i] === b) : !isJson(body)) return json(415, { error: "not a " + (isPng ? "PNG" : "JSON file") });

  const sha = await sha256Hex(body);
  const claimed = request.headers.get("x-content-sha256");
  if (claimed && claimed.toLowerCase() !== sha) return json(400, { error: "checksum mismatch" });

  // Daily caps (KV counters are approximate; good enough to stop a runaway client).
  const day = now.toISOString().slice(0, 10);
  const mineKey = `day:${day}:${tester.tester}`;
  const allKey = `day:${day}:all`;
  const mine = (await env.CODES.get(mineKey, "json")) || { files: 0, bytes: 0 };
  const all = (await env.CODES.get(allKey, "json")) || { files: 0, bytes: 0 };
  if (mine.files + 1 > (tester.dailyFiles ?? DEFAULT_DAILY_FILES) || mine.bytes + body.length > (tester.dailyBytes ?? DEFAULT_DAILY_BYTES))
    return json(429, { error: "daily limit reached" }, { "retry-after": "3600" });
  if (all.bytes + body.length > Number(env.GLOBAL_DAILY_BYTES || 10_000_000_000))
    return json(429, { error: "daily limit reached" }, { "retry-after": "3600" });

  const key = `${tester.tester}/${day}/${session}/${file}`;
  await env.FRAMES.put(key, body, { httpMetadata: { contentType: wantType }, sha256: sha });

  const ttl = { expirationTtl: 3 * 24 * 3600 };
  await env.CODES.put(mineKey, JSON.stringify({ files: mine.files + 1, bytes: mine.bytes + body.length }), ttl);
  await env.CODES.put(allKey, JSON.stringify({ files: all.files + 1, bytes: all.bytes + body.length }), ttl);
  return json(201, { stored: key, sha256: sha });
}

// Owner-only routes, for pulling frames to the owner's PC. They need OWNER_KEY (a Worker secret), never an invite code.
async function ownerRoute(request, env, url, parts, now) {
  const key = bearer(request);
  const ok = env.OWNER_KEY && key && (await sha256Hex(key)) === (await sha256Hex(env.OWNER_KEY));
  if (!ok) return json(401, { error: "owner key not accepted" });

  const stats = await ownerStatsRoute(request, env, url, parts, now, { json });
  if (stats) return stats;

  if (parts.length === 4 && parts[2] === "accounts" && parts[3] === "count")
    return request.method === "GET" ? json(200, await ownerAccountCount(env, now.toISOString().slice(0, 10))) : json(405, { error: "use GET" });

  if (parts.length === 3 && parts[2] === "accounts")
    return request.method === "GET" ? json(200, await ownerAccounts(env)) : json(405, { error: "use GET" });

  if (parts.length === 3 && parts[2] === "list" && request.method === "GET") {
    const page = await env.FRAMES.list({ cursor: url.searchParams.get("cursor") || undefined, limit: 500 });
    return json(200, {
      objects: page.objects.map((o) => ({ key: o.key, size: o.size, uploaded: o.uploaded })),
      cursor: page.truncated ? page.cursor : null,
    });
  }

  if (parts.length === 3 && parts[2] === "object") {
    const objectKey = url.searchParams.get("key");
    if (!objectKey || objectKey.length > 300 || !/^[A-Za-z0-9._\/-]+$/.test(objectKey) || objectKey.includes(".."))
      return json(400, { error: "bad key" });
    if (request.method === "GET") {
      const obj = await env.FRAMES.get(objectKey);
      if (!obj) return json(404, { error: "no such object" });
      return new Response(obj.body, { headers: { "content-type": obj.httpMetadata?.contentType || "application/octet-stream" } });
    }
    if (request.method === "DELETE") {
      await env.FRAMES.delete(objectKey);
      return json(200, { deleted: objectKey });
    }
    return json(405, { error: "use GET or DELETE" });
  }

  return json(404, { error: "not found" });
}

export async function sha256Hex(data) {
  const bytes = typeof data === "string" ? new TextEncoder().encode(data) : data;
  const digest = await crypto.subtle.digest("SHA-256", bytes);
  return [...new Uint8Array(digest)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

// A listed code is that tester; otherwise, when uploads are open, a well-formed token is an anonymous install.
async function testerFor(env, code) {
  if (!code) return null;
  const known = await lookup(env, code);
  if (known) return known;
  if (env.OPEN_UPLOADS === "1" && ANON_TOKEN.test(code))
    return { tester: "anon-" + (await sha256Hex(code)).slice(0, 12), enabled: true };
  return null;
}

async function lookup(env, code) {
  return env.CODES.get("code:" + (await sha256Hex(code)), "json");
}

function bearer(request) {
  const h = request.headers.get("authorization") || "";
  return h.startsWith("Bearer ") ? h.slice(7).trim() || null : null;
}

function isJson(body) {
  try {
    JSON.parse(new TextDecoder().decode(body));
    return true;
  } catch {
    return false;
  }
}

function json(status, value, headers = {}) {
  return new Response(JSON.stringify(value), { status, headers: { "content-type": "application/json", ...headers } });
}
