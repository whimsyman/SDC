// Receives SDC's reports and shows them to one person. No IP address, cookie or name is stored.
const SITE = "https://sdc.justloofy.dev";
const DAY = 86400000;
export const LIMITS = { body: 48 * 1024, perInstall: 200, perDay: 6000, bytesPerDay: 24 * 1024 * 1024, keepDays: 180 };
const KINDS = ["usage", "error", "crash", "problem"];
const COUNTERS = ["physicalFace", "sentFace", "physicalDpad", "sentDpad", "dropouts", "padJumps", "gaps", "interruptions",
  "hapticErrors", "windowsErrors", "mixed", "rumbles", "steamHandoffs", "ignoredTouches"];

export default {
  async fetch(request, env) {
    try { return await route(request, env, Date.now()); }
    catch (error) {
      console.error(error);
      return reply({ error: "Something went wrong." }, 500, request);
    }
  },
  async scheduled(event, env) { await cleanUp(env, Date.now()); }
};

export async function cleanUp(env, now) {
  await env.DB.batch([
    env.DB.prepare("DELETE FROM reports WHERE received < ?").bind(now - LIMITS.keepDays * DAY),
    env.DB.prepare("DELETE FROM days WHERE day < ?").bind(day(now - 7 * DAY))
  ]);
}

export async function route(request, env, now) {
  const url = new URL(request.url);
  const path = url.pathname;
  if (path === "/report" || path === "/forget") {
    if (request.method !== "POST") return reply({ error: "Use POST." }, 405);
    const text = await read(request);
    if (text === null) return reply({ error: "Too large." }, 413);
    let data;
    try { data = JSON.parse(text); } catch { return reply({ error: "Not JSON." }, 400); }
    return path === "/report" ? receive(data, env, now) : forget(data, env);
  }
  if (!path.startsWith("/private/")) return reply({ error: "Not found." }, 404);
  if (request.method === "OPTIONS") return new Response(null, { status: 204, headers: cors(request) });
  if (!await allowed(request, env)) return reply({ error: "Wrong key." }, 401, request);
  if (request.method === "GET" && path === "/private/summary") return reply(await summary(url, env, now), 200, request);
  if (request.method === "GET" && path === "/private/reports") return reply(await list(url, env, now), 200, request);
  if (request.method === "POST" && path === "/private/delete") {
    const id = Number(JSON.parse(await read(request) ?? "{}").id);
    if (!Number.isInteger(id)) return reply({ error: "Which report?" }, 400, request);
    await env.DB.prepare("DELETE FROM reports WHERE id = ?").bind(id).run();
    return reply({ ok: true }, 200, request);
  }
  return reply({ error: "Not found." }, 404, request);
}

function cors(request) {
  const headers = { "Vary": "Origin" };
  if (request?.headers.get("Origin") !== SITE) return headers;
  return { ...headers, "Access-Control-Allow-Origin": SITE, "Access-Control-Allow-Headers": "Authorization, Content-Type",
    "Access-Control-Allow-Methods": "GET, POST, OPTIONS", "Access-Control-Max-Age": "600" };
}

function reply(data, status = 200, request = null) {
  return new Response(JSON.stringify(data), { status, headers: { ...cors(request), "Content-Type": "application/json; charset=utf-8",
    "Cache-Control": "no-store", "X-Content-Type-Options": "nosniff" } });
}

// Stops reading as soon as the limit is passed, whatever the sender claims about the size.
async function read(request) {
  if (Number(request.headers.get("Content-Length") ?? 0) > LIMITS.body) return null;
  if (!request.body) return "";
  const parts = [];
  let size = 0;
  for await (const part of request.body) {
    size += part.byteLength;
    if (size > LIMITS.body) return null;
    parts.push(part);
  }
  const all = new Uint8Array(size);
  let at = 0;
  for (const part of parts) { all.set(part, at); at += part.byteLength; }
  return new TextDecoder().decode(all);
}

// Only the fingerprint of the key is stored here, so reading this program or its settings doesn't reveal the key.
async function allowed(request, env) {
  const key = (request.headers.get("Authorization") ?? "").replace(/^Bearer /, "");
  if (key.length < 20 || key.length > 200 || !/^[0-9a-f]{64}$/.test(env.KEY_HASH ?? "")) return false;
  const hash = new Uint8Array(await crypto.subtle.digest("SHA-256", new TextEncoder().encode(key)));
  let different = 0;
  for (let i = 0; i < 32; i++) different |= hash[i] ^ parseInt(env.KEY_HASH.slice(i * 2, i * 2 + 2), 16);
  return different === 0;
}

const day = time => new Date(time).toISOString().slice(0, 10);
const text = (value, length) => typeof value === "string" ? value.replace(/[\u0000-\u0008\u000b-\u001f\u007f]/g, "").slice(0, length) : "";
const number = (value, most = 1e9) => typeof value === "number" && Number.isFinite(value) ? Math.min(Math.max(value, 0), most) : 0;
const object = value => value !== null && typeof value === "object" && !Array.isArray(value) ? value : {};
const list_ = (value, most) => Array.isArray(value) ? value.slice(0, most) : [];

// Builds a new report from the known fields. Anything else in the request is dropped.
export function clean(data) {
  data = object(data);
  if (data.v !== 1 || !/^[0-9a-f]{32}$/.test(data.id ?? "") || !KINDS.includes(data.kind) ||
    !["SDC", "DeckManager"].includes(data.app) || !/^\d{1,3}\.\d{1,3}\.\d{1,3}$/.test(data.version ?? "")) return null;
  const stick = value => { const s = object(value); return { rest: number(s.rest, 150), restMost: number(s.restMost, 150), reach: number(s.reach, 150) }; };
  const report = { kind: data.kind, app: data.app, version: data.version, windows: number(data.windows, 1e6), device: text(data.device, 30) || "Unknown" };
  if (data.topic) report.topic = text(data.topic, 30);
  if (data.note) report.note = text(data.note, 1200);
  if (data.state) report.state = text(data.state, 1000);
  report.errors = list_(data.errors, 30).map(object).map(e => ({ text: text(e.text, 3001), count: Math.max(1, Math.round(number(e.count, 1e6))) })).filter(e => e.text);
  report.games = list_(data.games, 40).map(object).map(g => {
    const use = object(g.controls), buttons = {}, counters = {};
    for (const [name, value] of Object.entries(object(use.buttons)).slice(0, 32)) {
      if (!/^[A-Za-z0-9]{1,20}$/.test(name)) continue;
      const b = object(value);
      buttons[name] = { presses: Math.round(number(b.presses, 1e6)), averageMs: Math.round(number(b.averageMs, 60000)), short: Math.round(number(b.short, 1e6)), repeats: Math.round(number(b.repeats, 1e6)) };
    }
    for (const name of COUNTERS) if (number(object(g.counters)[name]) > 0) counters[name] = Math.round(number(object(g.counters)[name]));
    return { game: text(g.game, 120) || "Unknown", output: text(g.output, 20), route: text(g.route, 20), automatic: g.automatic === true, counters,
      controls: { buttons, minutes: number(use.minutes, 2000), leftStick: stick(use.leftStick), rightStick: stick(use.rightStick),
        leftTrigger: number(use.leftTrigger, 150), rightTrigger: number(use.rightTrigger, 150) } };
  });
  report.settings = {};
  for (const [name, value] of Object.entries(object(data.settings)).slice(0, 30))
    if (/^[A-Za-z]{1,24}$/.test(name) && typeof value === "number" && Number.isFinite(value)) report.settings[name] = number(value, 1e5);
  return report;
}

async function receive(data, env, now) {
  const report = clean(data);
  if (!report) return reply({ error: "Not an SDC report." }, 400);
  const body = JSON.stringify(report), today = day(now);
  const [total, own] = await env.DB.batch([
    env.DB.prepare("SELECT reports, bytes FROM days WHERE day = ?").bind(today),
    env.DB.prepare("SELECT COUNT(*) AS n FROM reports WHERE install = ? AND received >= ?").bind(data.id, now - DAY)
  ]);
  const used = total.results[0] ?? { reports: 0, bytes: 0 };
  if (used.reports >= LIMITS.perDay || used.bytes + body.length > LIMITS.bytesPerDay || own.results[0].n >= LIMITS.perInstall)
    return reply({ error: "Too many reports today." }, 429);
  await env.DB.batch([
    env.DB.prepare("INSERT INTO reports (received, install, kind, app, version, device, body) VALUES (?, ?, ?, ?, ?, ?, ?)")
      .bind(now, data.id, report.kind, report.app, report.version, report.device, body),
    env.DB.prepare("INSERT INTO days (day, reports, bytes) VALUES (?, 1, ?) ON CONFLICT (day) DO UPDATE SET reports = reports + 1, bytes = bytes + excluded.bytes")
      .bind(today, body.length)
  ]);
  return reply({ ok: true });
}

async function forget(data, env) {
  const id = object(data).id;
  if (typeof id !== "string" || !/^[0-9a-f]{32}$/.test(id)) return reply({ error: "Unknown number." }, 400);
  await env.DB.prepare("DELETE FROM reports WHERE install = ?").bind(id).run();
  return reply({ ok: true });
}

function range(url, now) {
  const days = Math.min(Math.max(Number(url.searchParams.get("days")) || 7, 1), LIMITS.keepDays);
  return { days, since: now - days * DAY, version: text(url.searchParams.get("version"), 20), game: text(url.searchParams.get("game"), 120) };
}

async function summary(url, env, now) {
  const { days, since, version, game } = range(url, now);
  const all = (sql, ...values) => env.DB.prepare(sql).bind(...values);
  // Empty filters match everything.
  const from = "received >= ?1 AND (?2 = '' OR version = ?2)";
  const games = `reports r, json_each(r.body, '$.games') g WHERE r.kind = 'usage' AND r.${from.replace("version", "r.version")} AND (?3 = '' OR json_extract(g.value, '$.game') = ?3)`;
  const sum = name => `SUM(COALESCE(json_extract(g.value, '$.counters.${name}'), 0)) AS ${name}`;
  const [kinds, perDay, errors, played, buttons, sticks, settings, versions, names, devices] = await env.DB.batch([
    all(`SELECT kind, COUNT(*) AS reports, COUNT(DISTINCT install) AS pcs FROM reports WHERE ${from} GROUP BY kind`, since, version),
    all(`SELECT strftime('%Y-%m-%d', r.received / 1000, 'unixepoch') AS day, SUM(json_extract(e.value, '$.count')) AS errors
      FROM reports r, json_each(r.body, '$.errors') e WHERE r.kind IN ('error', 'crash') AND r.${from.replace("version", "r.version")} GROUP BY day`, since, version),
    all(`SELECT json_extract(e.value, '$.text') AS text, SUM(json_extract(e.value, '$.count')) AS count, COUNT(DISTINCT r.install) AS pcs,
      MAX(r.received) AS last, MAX(r.version) AS version, MAX(r.kind = 'crash') AS crash, MAX(r.app) AS app
      FROM reports r, json_each(r.body, '$.errors') e WHERE r.kind IN ('error', 'crash') AND r.${from.replace("version", "r.version")}
      GROUP BY text ORDER BY crash DESC, count DESC LIMIT 100`, since, version),
    all(`SELECT json_extract(g.value, '$.game') AS game, json_extract(g.value, '$.output') AS output, json_extract(g.value, '$.route') AS route,
      MAX(json_extract(g.value, '$.automatic')) AS automatic, SUM(json_extract(g.value, '$.controls.minutes')) AS minutes, COUNT(DISTINCT r.install) AS pcs,
      ${["gaps", "dropouts", "padJumps", "interruptions", "windowsErrors", "hapticErrors", "mixed", "rumbles"].map(sum).join(", ")}
      FROM ${games} GROUP BY game, output, route ORDER BY minutes DESC LIMIT 100`, since, version, game),
    all(`SELECT b.key AS button, SUM(json_extract(b.value, '$.presses')) AS presses, SUM(json_extract(b.value, '$.presses') * json_extract(b.value, '$.averageMs')) AS held,
      SUM(json_extract(b.value, '$.short')) AS short, SUM(json_extract(b.value, '$.repeats')) AS repeats
      FROM reports r, json_each(r.body, '$.games') g, json_each(g.value, '$.controls.buttons') b
      WHERE r.kind = 'usage' AND r.${from.replace("version", "r.version")} AND (?3 = '' OR json_extract(g.value, '$.game') = ?3) GROUP BY button ORDER BY presses DESC`, since, version, game),
    all(`SELECT r.install AS pc, r.device AS device, ROUND(AVG(json_extract(g.value, '$.controls.leftStick.rest')), 1) AS leftRest, MAX(json_extract(g.value, '$.controls.leftStick.restMost')) AS leftMost,
      MAX(json_extract(g.value, '$.controls.leftStick.reach')) AS leftReach, ROUND(AVG(json_extract(g.value, '$.controls.rightStick.rest')), 1) AS rightRest,
      MAX(json_extract(g.value, '$.controls.rightStick.restMost')) AS rightMost, MAX(json_extract(g.value, '$.controls.rightStick.reach')) AS rightReach
      FROM ${games} GROUP BY r.install ORDER BY MAX(leftRest, rightRest) DESC LIMIT 50`, since, version, game),
    all(`SELECT s.key AS name, ROUND(AVG(s.value), 2) AS average, MIN(s.value) AS lowest, MAX(s.value) AS highest
      FROM reports r, json_each(r.body, '$.settings') s WHERE r.kind = 'usage' AND r.${from.replace("version", "r.version")} GROUP BY name ORDER BY name`, since, version),
    all("SELECT version, COUNT(DISTINCT install) AS pcs FROM reports WHERE received >= ?1 GROUP BY version ORDER BY MAX(received) DESC LIMIT 30", since),
    all(`SELECT DISTINCT json_extract(g.value, '$.game') AS game FROM reports r, json_each(r.body, '$.games') g WHERE r.kind = 'usage' AND r.received >= ?1 ORDER BY game LIMIT 300`, since),
    all(`SELECT device, COUNT(DISTINCT install) AS pcs FROM reports WHERE ${from} GROUP BY device ORDER BY pcs DESC LIMIT 10`, since, version)
  ]);
  return { now, days, kinds: kinds.results, perDay: perDay.results, errors: errors.results, games: played.results, buttons: buttons.results,
    // The number in front is enough to tell PCs apart.
    sticks: sticks.results.map(s => ({ ...s, pc: s.pc.slice(0, 6) })), settings: settings.results, versions: versions.results,
    names: names.results.map(n => n.game), devices: devices.results };
}

async function list(url, env, now) {
  const { since, version } = range(url, now);
  const kind = KINDS.includes(url.searchParams.get("kind")) ? url.searchParams.get("kind") : "";
  const before = Number(url.searchParams.get("before")) || Number.MAX_SAFE_INTEGER;
  const { results } = await env.DB.prepare(`SELECT id, received, substr(install, 1, 6) AS pc, body FROM reports
    WHERE received >= ?1 AND (?2 = '' OR version = ?2) AND (?3 = '' OR kind = ?3) AND id < ?4 ORDER BY id DESC LIMIT 30`).bind(since, version, kind, before).all();
  return { reports: results.map(r => ({ id: r.id, received: r.received, pc: r.pc, report: JSON.parse(r.body) })), more: results.length === 30 };
}
