// Mining stats: the app's optional daily summary (off unless the player agreed in the app). Public route, no invite code.
// The summary's shape is checked strictly against schema 1 (src/Mining.Core/Stats/StatsSummary.cs in the app); anything
// else is refused. The raw install ID is never stored: the stored copy and the per-install record use its SHA-256.
// IP addresses are not read or stored.
//
// POST /v1/stats                     X-Stats-Schema: 1, JSON body, at most 256 KB
// GET  /v1/owner/stats/list          owner key: stored summaries (stats/YYYY-MM-DD/<hash16>-<epoch>.json)
// GET  /v1/owner/stats/object?key=   owner key: one summary
// GET  /v1/owner/stats/users         owner key: installs ever seen, active ones, new ones, 12 weeks, versions

export const MAX_STATS_BYTES = 256 * 1024;
const DEFAULT_PER_DAY = 4;
const DEFAULT_STATS_DAILY_BYTES = 200_000_000;
const MAX_WEEKS_KEPT = 13;

const SAFE = /^[A-Za-z0-9 ._()+-]{1,64}$/;
const DAY = /^\d{4}-\d{2}-\d{2}$/;
const DIGITS = /^\d{4,12}$/;

// ---------------------------------------------------------------- schema 1

const str = (v) => v === null || (typeof v === "string" && SAFE.test(v));
const text = (v) => typeof v === "string" && SAFE.test(v);
const day = (v) => typeof v === "string" && DAY.test(v);
const int = (min, max) => (v) => Number.isInteger(v) && v >= min && v <= max;
const intOrNull = (min, max) => (v) => v === null || int(min, max)(v);
const num = (min, max) => (v) => v === null || (typeof v === "number" && Number.isFinite(v) && v >= min && v <= max);
const oneOf = (...values) => (v) => values.includes(v);
const bool = (v) => typeof v === "boolean";
const arr = (item, max) => (v) => Array.isArray(v) && v.length <= max && v.every(item);
const obj = (shape) => (v) =>
  v !== null && typeof v === "object" && !Array.isArray(v) &&
  Object.keys(v).every((k) => Object.hasOwn(shape, k)) &&
  Object.keys(shape).every((k) => shape[k](v[k]));
const counts = (max, maxValue = 1e12) => (v) =>
  v !== null && typeof v === "object" && !Array.isArray(v) &&
  Object.keys(v).length <= max && Object.entries(v).every(([k, n]) => SAFE.test(k) && Number.isInteger(n) && n >= 0 && n <= maxValue);
const BIG = 1e12;

const rock = obj({
  day, build: (v) => v === null || DIGITS.test(v), system: oneOf(null, "Stanton", "Pyro", "Nyx"), ship: str, hud: str,
  ores: arr(obj({ ore: text, pct: num(0, 100), q: intOrNull(0, 1000) }), 12),
  mass: num(0, 1e9), resistance: num(0, 1000), instability: num(0, 1e6), scu: num(0, 1e6), badge: str,
  ping: intOrNull(0, 1e7), verdict: oneOf(null, "can", "cannot", "unsure"), breakMode: oneOf(null, "solo", "crew"), confident: bool,
});

const schema = obj({
  schema: oneOf(1),
  installId: (v) => typeof v === "string" && /^[0-9a-f]{32}$/.test(v),
  day,
  app: obj({
    version: str, windows: str, screen: (v) => v === null || (typeof v === "string" && /^\d{2,5}x\d{2,5}$/.test(v)),
    uiScale: num(0.25, 8), monitors: intOrNull(-1, 32), gameBuild: (v) => v === null || DIGITS.test(v),
  }),
  usage: obj({
    sessions: int(0, 1e6), minutes: int(0, 1e8), openedDays: arr(day, 14), pages: counts(30),
    options: obj({ palette: str, priceSource: str, breakMode: str }),
  }),
  rocks: arr(rock, 400),
  rocksLeftOut: int(0, 1e7),
  pings: arr(obj({
    day, signature: int(0, 1e7), state: oneOf("match", "complex", "no_match", "unclear", "salvage", "ground"),
    ore: str, count: intOrNull(0, 1000), n: int(1, 1e7),
  }), 600),
  reader: arr(obj({
    hud: str, fov: int(0, 360), height: int(0, 20000), mode: str,
    attempted: int(0, BIG), succeeded: int(0, BIG), unclear: int(0, BIG), reasons: counts(20),
  }), 100),
  loadouts: arr(obj({ day, ship: str, heads: arr(text, 12), modules: arr(text, 12), gadget: str, n: int(1, 1e7) }), 100),
  refinery: obj({ added: int(0, 1e6), completed: int(0, 1e6) }),
  updater: obj({ noticeShown: int(0, 1e6), accepted: int(0, 1e6), failed: int(0, 1e6) }),
  crashes: arr(obj({ type: text, stack: (v) => v === null || (typeof v === "string" && /^[0-9a-f]{16}$/.test(v)), n: int(1, 1e7) }), 20),
});

/** True when <value> is a schema-1 summary and nothing else. */
export function validSummary(value) {
  try {
    return schema(value);
  } catch {
    return false;
  }
}

// ---------------------------------------------------------------- weeks

/** The ISO week of a UTC date: "2026-W50". */
export function isoWeek(date) {
  const d = new Date(Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), date.getUTCDate()));
  const weekday = d.getUTCDay() || 7;
  d.setUTCDate(d.getUTCDate() + 4 - weekday); // the Thursday of this week decides the year
  const yearStart = new Date(Date.UTC(d.getUTCFullYear(), 0, 1));
  const week = Math.ceil(((d - yearStart) / 86400000 + 1) / 7);
  return `${d.getUTCFullYear()}-W${String(week).padStart(2, "0")}`;
}

const dayOf = (date) => date.toISOString().slice(0, 10);
const dateOf = (dayText) => new Date(dayText + "T00:00:00Z");

// ---------------------------------------------------------------- routes

/** POST /v1/stats. <sha256Hex> and <json> come from the main module. */
export async function statsRoute(request, env, now, { sha256Hex, json }) {
  if (request.method !== "POST") return json(405, { error: "use POST" });
  if (env.PAUSED === "1") return json(503, { error: "paused" });
  if ((request.headers.get("content-type") || "").split(";")[0].trim() !== "application/json") return json(415, { error: "wrong content type" });
  const declared = Number(request.headers.get("content-length"));
  if (Number.isFinite(declared) && declared > MAX_STATS_BYTES) return json(413, { error: "summary too large" });

  const body = new Uint8Array(await request.arrayBuffer());
  if (body.length > MAX_STATS_BYTES) return json(413, { error: "summary too large" });
  if (request.headers.get("x-stats-schema") !== "1") return json(400, { error: "unknown schema" });
  let value;
  try {
    value = JSON.parse(new TextDecoder().decode(body));
  } catch {
    return json(400, { error: "not JSON" });
  }
  if (!validSummary(value)) return json(400, { error: "bad summary" });

  const today = dayOf(now);
  const hash = await sha256Hex(value.installId);
  const mineKey = `statsday:${today}:${hash}`;
  const allKey = `statsday:${today}:all`;
  const mine = (await env.CODES.get(mineKey, "json")) || { n: 0 };
  const all = (await env.CODES.get(allKey, "json")) || { bytes: 0 };
  const untilMidnight = String(Math.max(60, Math.ceil((Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + 1) - now) / 1000)));
  if (mine.n + 1 > Number(env.STATS_PER_DAY || DEFAULT_PER_DAY)) return json(429, { error: "daily limit reached" }, { "retry-after": untilMidnight });
  if (all.bytes + body.length > Number(env.STATS_GLOBAL_DAILY_BYTES || DEFAULT_STATS_DAILY_BYTES))
    return json(429, { error: "daily limit reached" }, { "retry-after": untilMidnight });

  // The stored copy carries the hash, never the raw ID.
  const { installId, ...rest } = value;
  const stored = JSON.stringify({ installHash: hash, received: today, ...rest });
  const key = `stats/${today}/${hash.slice(0, 16)}-${now.getTime()}.json`;
  await env.STATS.put(key, stored, { httpMetadata: { contentType: "application/json" } });

  const ttl = { expirationTtl: 3 * 24 * 3600 };
  await env.CODES.put(mineKey, JSON.stringify({ n: mine.n + 1 }), ttl);
  await env.CODES.put(allKey, JSON.stringify({ bytes: all.bytes + body.length }), ttl);
  await upsertInstall(env, hash, value, today);
  return json(201, { stored: key });
}

/**
 * One small record per hashed install, kept as the KV value and as its list metadata (so one list call reads them all):
 * first and last day seen, summaries received, the last app version, and the ISO weeks it was active in (newest 13).
 * Active days are the days the app says it was opened plus the day the summary arrived.
 */
async function upsertInstall(env, hash, value, today) {
  const key = "install:" + hash;
  const old = (await env.CODES.get(key, "json")) || null;
  const days = [...new Set([...(value.usage.openedDays || []), today])].sort();
  const weeks = new Set([...(old?.weeks || []), ...days.map((d) => isoWeek(dateOf(d)))]);
  const record = {
    first: [old?.first, days[0]].filter(Boolean).sort()[0],
    last: [old?.last, days.at(-1)].filter(Boolean).sort().at(-1),
    n: (old?.n || 0) + 1,
    version: value.app.version ?? old?.version ?? null,
    weeks: [...weeks].sort().slice(-MAX_WEEKS_KEPT),
  };
  await env.CODES.put(key, JSON.stringify(record), { metadata: record });
}

/** The owner's stats routes (the caller has checked the owner key). Null when the path is not one of them. */
export async function ownerStatsRoute(request, env, url, parts, now, { json }) {
  if (parts.length !== 4 || parts[2] !== "stats") return null;
  if (request.method !== "GET") return json(405, { error: "use GET" });

  if (parts[3] === "list") {
    const page = await env.STATS.list({ prefix: "stats/", cursor: url.searchParams.get("cursor") || undefined, limit: 500 });
    return json(200, {
      objects: page.objects.map((o) => ({ key: o.key, size: o.size, uploaded: o.uploaded })),
      cursor: page.truncated ? page.cursor : null,
    });
  }

  if (parts[3] === "object") {
    const key = url.searchParams.get("key");
    if (!key || key.length > 200 || !/^stats\/\d{4}-\d{2}-\d{2}\/[0-9a-f]{16}-\d{1,16}\.json$/.test(key)) return json(400, { error: "bad key" });
    const obj = await env.STATS.get(key);
    if (!obj) return json(404, { error: "no such object" });
    return new Response(obj.body, { headers: { "content-type": "application/json" } });
  }

  if (parts[3] === "users") return json(200, await userCounts(env, now));

  return json(404, { error: "not found" });
}

/** Installs ever seen, active in the last 7 days and in this ISO week, new this week, the last 12 weeks, and app versions. */
export async function userCounts(env, now) {
  const records = [];
  let cursor;
  do {
    const page = await env.CODES.list({ prefix: "install:", cursor });
    for (const k of page.keys) {
      const r = k.metadata || (await env.CODES.get(k.name, "json"));
      if (r) records.push(r);
    }
    cursor = page.list_complete ? undefined : page.cursor;
  } while (cursor);

  const today = dayOf(now);
  const weekAgo = dayOf(new Date(dateOf(today).getTime() - 6 * 86400000));
  const week = isoWeek(now);
  const series = [];
  for (let i = 11; i >= 0; i--) series.push(isoWeek(new Date(dateOf(today).getTime() - i * 7 * 86400000)));
  const versions = {};
  for (const r of records) {
    const v = r.version || "unknown";
    versions[v] = (versions[v] || 0) + 1;
  }
  return {
    total: records.length,
    active7: records.filter((r) => r.last >= weekAgo).length,
    week,
    activeThisWeek: records.filter((r) => (r.weeks || []).includes(week)).length,
    newThisWeek: records.filter((r) => r.first && isoWeek(dateOf(r.first)) === week).length,
    weekly: series.map((w) => ({ week: w, active: records.filter((r) => (r.weeks || []).includes(w)).length })),
    versions,
  };
}
