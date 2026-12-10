// Mining stats: the app's daily anonymous summary (on after a first-run notice unless the player turns it off). Public route,
// no invite code. The summary's shape is checked strictly against schema 1 or 2 (src/Mining.Core/Stats/StatsSummary.cs in
// the app); anything else is refused. The raw install ID is never stored: the stored copy and the per-install record use its SHA-256.
// IP addresses are not read or stored.
//
// POST /v1/stats                     X-Stats-Schema: 1, JSON body, at most 256 KB
// GET  /v1/owner/stats/list          owner key: stored summaries (stats/YYYY-MM-DD/<hash16>-<epoch>.json)
// GET  /v1/owner/stats/object?key=   owner key: one summary
// GET  /v1/owner/stats/users         owner key: installs ever seen, active ones, new ones, 12 weeks, versions
// GET  /v1/owner/stats/career        owner key: installs per career rank and per achievement code (counts only)
// POST /v1/boot                      the app's boot ping: { installId, version, day }, at most 1 KB, 20 a day per install
// GET  /v1/owner/stats/boots         owner key: boots per day (and installs that booted), per week, in total
// GET  /v1/owner/stats/totals        owner key: refined SCU per material, rows per station, places, ship minutes (last 13 weeks)

export const MAX_STATS_BYTES = 256 * 1024;
const DEFAULT_PER_DAY = 48; // about one an hour while the app runs, plus one at each start and close
const DEFAULT_STATS_DAILY_BYTES = 200_000_000;
const MAX_WEEKS_KEPT = 13;

const SAFE = /^[A-Za-z0-9 ._()+-]{1,64}$/;
const DAY = /^\d{4}-\d{2}-\d{2}$/;
const DIGITS = /^\d{4,12}$/;
const PLACE = /^[A-Za-z0-9 _.-]{1,64}$/; // a place id from Game.log: no brackets, so no player name or path can fit
const SHIP_ID = /^[A-Za-z][A-Za-z0-9_]{0,63}$/;
const MAX_TOTALS_OBJECTS = 3000;

// ---------------------------------------------------------------- schema 1

const str = (v) => v === null || (typeof v === "string" && SAFE.test(v));
const text = (v) => typeof v === "string" && SAFE.test(v);
// A career achievement's code (a01 to a30); the summary never carries its name.
const careerCode = (v) => typeof v === "string" && /^a(0[1-9]|[12][0-9]|30)$/.test(v);
const day = (v) => typeof v === "string" && DAY.test(v);
const int = (min, max) => (v) => Number.isInteger(v) && v >= min && v <= max;
const intOrNull = (min, max) => (v) => v === null || int(min, max)(v);
const num = (min, max) => (v) => v === null || (typeof v === "number" && Number.isFinite(v) && v >= min && v <= max);
const oneOf = (...values) => (v) => values.includes(v);
const bool = (v) => typeof v === "boolean";
// A part an older app does not send: absent is fine, present must fit.
const optional = (check) => (v) => v === undefined || check(v);
const arr = (item, max) => (v) => Array.isArray(v) && v.length <= max && v.every(item);
const obj = (shape) => (v) =>
  v !== null && typeof v === "object" && !Array.isArray(v) &&
  Object.keys(v).every((k) => Object.hasOwn(shape, k)) &&
  Object.keys(shape).every((k) => shape[k](v[k]));
const counts = (max, maxValue = 1e12) => (v) =>
  v !== null && typeof v === "object" && !Array.isArray(v) &&
  Object.keys(v).length <= max && Object.entries(v).every(([k, n]) => SAFE.test(k) && Number.isInteger(n) && n >= 0 && n <= maxValue);
const BIG = 1e12;
// Player, parked-ship and dynamic nav-point markers, and long entity ids, are not places and could link summaries.
const ENTITY_MARKER = /^(PartyMemberMarker|UnattendedVehicleMarker|NavPoint_Dynamic)/i;
const place = (v) => typeof v === "string" && PLACE.test(v) && !ENTITY_MARKER.test(v) && !/\d{6,}/.test(v);
const shipId = (v) => typeof v === "string" && SHIP_ID.test(v);
const nonNegative = (max) => (v) => typeof v === "number" && Number.isFinite(v) && v >= 0 && v <= max;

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

// ---------------------------------------------------------------- schema 2

const appShape2 = {
  version: str, windows: str, screen: (v) => v === null || (typeof v === "string" && /^\d{2,5}x\d{2,5}$/.test(v)),
  uiScale: num(0.25, 8), monitors: intOrNull(-1, 32), gameBuild: (v) => v === null || DIGITS.test(v), capture: oneOf(null, "wgc", "gdi"),
};

const refineryRow = obj({
  day, station: str, method: str, material: text, quality: intOrNull(0, 1000),
  scuIn: num(0, 1e6), scuOut: num(0, 1e6), costAuec: num(0, BIG), valueAuec: num(0, BIG),
  minutes: int(0, 100000), source: oneOf("terminal", "typed"),
});

const schema2 = obj({
  schema: oneOf(2),
  installId: (v) => typeof v === "string" && /^[0-9a-f]{32}$/.test(v),
  day,
  app: obj(appShape2),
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
  refineryRows: arr(refineryRow, 200),
  refineryRowsLeftOut: int(0, 1e7),
  resources: arr(obj({ day, material: text, scu: nonNegative(1e9) }), 400),
  routes: arr(obj({ day, places: arr(place, 60) }), 14),
  routePlacesLeftOut: int(0, 1e7),
  career: obj({ ranksReached: int(0, 15), achievements: arr(careerCode, 30) }),
  usageDays: arr(obj({ day, minutes: int(0, 1e6), sessions: int(0, 1e6), gameMinutes: int(0, 1e6) }), 14),
  shipMinutes: arr(obj({ day, ship: shipId, minutes: int(0, 1e6) }), 100),
  economy: obj({ priceLookups: int(0, 1e7), priceFailures: int(0, 1e7) }),
  features: obj({ hotkeys: counts(30), settingsChanged: counts(60) }),
  // The Discord link and profile card: two flags and how often link events happened (names only, never an account).
  discord: optional(obj({ linked: bool, presence: bool, events: counts(12, 1e7) })),
});

/** True when <value> is a schema-1 or schema-2 summary and nothing else. */
export function validSummary(value) {
  try {
    return value?.schema === 2 ? schema2(value) : schema(value);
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
  const declaredSchema = request.headers.get("x-stats-schema");
  if (declaredSchema !== "1" && declaredSchema !== "2") return json(400, { error: "unknown schema" });
  let value;
  try {
    value = JSON.parse(new TextDecoder().decode(body));
  } catch {
    return json(400, { error: "not JSON" });
  }
  if (!validSummary(value) || String(value.schema) !== declaredSchema) return json(400, { error: "bad summary" });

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
  // The career (schema 2): the best rank and every achievement code this install has reported. Codes only, so it stays small.
  if (value.career && (value.career.ranksReached > 0 || (value.career.achievements || []).length > 0)) {
    record.rank = Math.max(old?.rank || 0, value.career.ranksReached || 0);
    record.ach = [...new Set([...(old?.ach || []), ...(value.career.achievements || [])])].sort();
  } else if (old?.rank !== undefined) {
    record.rank = old.rank;
    record.ach = old.ach || [];
  }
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

  if (parts[3] === "totals") return json(200, await statTotals(env, now));

  if (parts[3] === "career") return json(200, await careerCounts(env));

  if (parts[3] === "boots") return json(200, await bootCounts(env, now));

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

/**
 * How many installs are at each career rank and how many have each achievement, from the install records (one list call reads
 * them all). Installs that never sent a career (older apps) count in <installs> but not <withCareer>. Counts only.
 */
export async function careerCounts(env) {
  let installs = 0, withCareer = 0, cursor;
  const ranks = {}, achievements = {};
  do {
    const page = await env.CODES.list({ prefix: "install:", cursor });
    for (const k of page.keys) {
      const r = k.metadata || (await env.CODES.get(k.name, "json"));
      if (!r) continue;
      installs++;
      if (r.rank === undefined) continue;
      withCareer++;
      ranks[r.rank] = (ranks[r.rank] || 0) + 1;
      for (const code of r.ach || []) achievements[code] = (achievements[code] || 0) + 1;
    }
    cursor = page.list_complete ? undefined : page.cursor;
  } while (cursor);
  return { installs, withCareer, ranks, achievements };
}

/**
 * Sums the stored summaries of the last 13 weeks: refined SCU per material (from the per-day resource totals, which survive
 * the row cap) and how many rows made it, rows per station, places flown to, ship minutes, and refined SCU per ISO week.
 * Schema 1 summaries add nothing. Reads at most <MAX_TOTALS_OBJECTS> objects (<truncated> says when there were more).
 */
export async function statTotals(env, now) {
  const since = dayOf(new Date(now.getTime() - 13 * 7 * 86400000));
  const refined = {}, byStation = {}, routes = {}, ships = {}, weeks = {};
  let summaries = 0, read = 0, truncated = false, cursor;
  scan: do {
    const page = await env.STATS.list({ prefix: "stats/", cursor, limit: 500 });
    for (const o of page.objects) {
      const objectDay = o.key.split("/")[1];
      if (!objectDay || objectDay < since) continue;
      if (++read > MAX_TOTALS_OBJECTS) { truncated = true; break scan; }
      const obj = await env.STATS.get(o.key);
      if (!obj) continue;
      let v;
      try {
        v = JSON.parse(typeof obj.body === "string" ? obj.body : await new Response(obj.body).text());
      } catch {
        continue;
      }
      summaries++;
      for (const r of v.refineryRows || []) {
        const m = (refined[r.material] ||= { scu: 0, rows: 0 });
        m.rows++;
        const station = r.station || "unknown";
        byStation[station] = (byStation[station] || 0) + 1;
        const w = (weeks[isoWeek(dateOf(r.day))] ||= { scu: 0, rows: 0 });
        w.rows++;
      }
      for (const r of v.resources || []) {
        (refined[r.material] ||= { scu: 0, rows: 0 }).scu += r.scu;
        (weeks[isoWeek(dateOf(r.day))] ||= { scu: 0, rows: 0 }).scu += r.scu;
      }
      for (const d of v.routes || []) for (const p of d.places) routes[p] = (routes[p] || 0) + 1;
      for (const s of v.shipMinutes || []) ships[s.ship] = (ships[s.ship] || 0) + s.minutes;
    }
    cursor = page.truncated ? page.cursor : undefined;
  } while (cursor);
  for (const m of Object.values(refined)) m.scu = Math.round(m.scu * 100) / 100;
  for (const w of Object.values(weeks)) w.scu = Math.round(w.scu * 100) / 100;
  return { since, summaries, truncated, refined, byStation, routes, ships, weeks };
}

// ---------------------------------------------------------------- boot ping

const MAX_BOOT_BYTES = 1024;
const DEFAULT_BOOTS_PER_DAY = 20;
// All installs together. The install id is chosen by the client, so the per-install limit alone does not bound KV writes.
const DEFAULT_BOOTS_GLOBAL_PER_DAY = 20000;
const bootShape = obj({ installId: (v) => typeof v === "string" && /^[0-9a-f]{32}$/.test(v), version: text, day });

/**
 * POST /v1/boot. The app sends one small ping each time it starts (only while sharing is on). Counted per UTC day (by the
 * server's own day), per hashed install (to count installs once a day) and in total. The raw ID is never stored; no IP is read.
 */
export async function bootRoute(request, env, now, { sha256Hex, json }) {
  if (request.method !== "POST") return json(405, { error: "use POST" });
  if (env.PAUSED === "1") return json(503, { error: "paused" });
  if ((request.headers.get("content-type") || "").split(";")[0].trim() !== "application/json") return json(415, { error: "wrong content type" });
  const declared = Number(request.headers.get("content-length"));
  if (Number.isFinite(declared) && declared > MAX_BOOT_BYTES) return json(413, { error: "ping too large" });
  const body = new Uint8Array(await request.arrayBuffer());
  if (body.length > MAX_BOOT_BYTES) return json(413, { error: "ping too large" });
  let value;
  try {
    value = JSON.parse(new TextDecoder().decode(body));
  } catch {
    return json(400, { error: "not JSON" });
  }
  if (!bootShape(value)) return json(400, { error: "bad ping" });

  const today = dayOf(now);
  const untilMidnight = String(Math.max(60, Math.ceil((Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + 1) - now) / 1000)));
  const dayKey = `bootsday:${today}`;
  const record = (await env.CODES.get(dayKey, "json")) || { day: today, boots: 0, installs: 0 };
  if (record.boots + 1 > Number(env.BOOTS_GLOBAL_PER_DAY || DEFAULT_BOOTS_GLOBAL_PER_DAY))
    return json(429, { error: "daily limit reached" }, { "retry-after": untilMidnight });
  const hash = await sha256Hex(value.installId);
  const rateKey = `bootrate:${today}:${hash}`;
  const mine = (await env.CODES.get(rateKey, "json")) || { n: 0 };
  if (mine.n + 1 > Number(env.BOOTS_PER_DAY || DEFAULT_BOOTS_PER_DAY))
    return json(429, { error: "daily limit reached" }, { "retry-after": untilMidnight });
  record.boots++;
  if (mine.n === 0) record.installs++;
  const total = (await env.CODES.get("bootstotal", "json")) || { boots: 0 };
  total.boots++;
  await env.CODES.put(rateKey, JSON.stringify({ n: mine.n + 1 }), { expirationTtl: 3 * 24 * 3600 });
  await env.CODES.put(dayKey, JSON.stringify(record), { metadata: record });
  await env.CODES.put("bootstotal", JSON.stringify(total));
  return json(201, { counted: true });
}

/** Boots in total, per day (the newest 90 days, oldest first) with the installs that booted, and per ISO week. */
export async function bootCounts(env, now) {
  const records = [];
  let cursor;
  do {
    const page = await env.CODES.list({ prefix: "bootsday:", cursor });
    for (const k of page.keys) {
      const r = k.metadata || (await env.CODES.get(k.name, "json"));
      if (r?.day) records.push({ day: r.day, boots: r.boots, installs: r.installs });
    }
    cursor = page.list_complete ? undefined : page.cursor;
  } while (cursor);
  records.sort((a, b) => (a.day < b.day ? -1 : 1));
  const days = records.slice(-90);
  const weeks = {};
  for (const r of days) (weeks[isoWeek(dateOf(r.day))] ||= { boots: 0 }).boots += r.boots;
  const total = (await env.CODES.get("bootstotal", "json")) || { boots: 0 };
  return { total: total.boots, days, weeks };
}
