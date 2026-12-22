// node reports/test.mjs   Runs the collector against a real SQLite database, without Cloudflare.
import { DatabaseSync } from "node:sqlite";
import { readFileSync } from "node:fs";
import { createHash } from "node:crypto";
import assert from "node:assert/strict";
import { route, clean, cleanUp, LIMITS } from "./worker.js";

export function database() {
  const db = new DatabaseSync(":memory:");
  db.exec(readFileSync(new URL("schema.sql", import.meta.url), "utf8"));
  const statement = (sql, values = []) => ({
    bind: (...v) => statement(sql, v),
    run() { const s = db.prepare(sql), text = sql.trimStart(); return /^SELECT/i.test(text) ? { results: s.all(...values) } : (s.run(...values), { results: [] }); },
    async all() { return this.run(); }
  });
  return { prepare: sql => statement(sql), async batch(all) { return all.map(s => s.run()); }, raw: db };
}

export const KEY = "test-key-for-local-checks-only-0001";
export const environment = () => ({ DB: database(), KEY_HASH: createHash("sha256").update(KEY).digest("hex") });
const id = n => n.toString(16).padStart(32, "0");
export const usage = (n, game = "Unturned", extra = {}) => ({
  v: 1, id: id(n), kind: "usage", app: "SDC", version: "1.3.4", windows: 26200, device: "Steam Deck OLED",
  games: [{ game, output: "KeyboardMouse", route: "Sdc", automatic: true, counters: { gaps: 2, sentFace: 40 },
    controls: { minutes: 30, buttons: { A: { presses: 100, averageMs: 90, short: 3, repeats: 5 }, R2: { presses: 50, averageMs: 200, short: 0, repeats: 0 } },
      leftStick: { rest: 4, restMost: 9, reach: 98 }, rightStick: { rest: 12, restMost: 20, reach: 91 }, leftTrigger: 100, rightTrigger: 100 } }],
  settings: { padSpeed: 100, automaticController: 1 }, ...extra
});

if (process.argv[1]?.endsWith("test.mjs")) {
  const env = environment(), now = Date.UTC(2026, 11, 22, 12);
  const site = "https://sdc.justloofy.dev";
  const send = (path, { method = "GET", body, key, origin = site, at = now, headers = {} } = {}) => route(new Request("https://x.workers.dev" + path, {
    method, body: body === undefined ? undefined : typeof body === "string" ? body : JSON.stringify(body),
    headers: { ...(key ? { Authorization: "Bearer " + key } : {}), ...(origin ? { Origin: origin } : {}), ...headers } }), env, at);
  const post = (body, at) => send("/report", { method: "POST", body, origin: null, at });

  assert.equal((await post(usage(1))).status, 200);
  assert.equal((await post(usage(2, "Terraria"))).status, 200);
  assert.equal((await post({ ...usage(1), kind: "error", games: [], errors: [{ text: "USB/IP timed out", count: 3 }] })).status, 200);
  assert.equal((await post({ ...usage(2), kind: "crash", games: [], errors: [{ text: "NullReference", count: 1 }] })).status, 200);
  assert.equal((await post({ ...usage(1), kind: "problem", topic: "Mouse", note: "<img src=x onerror=alert(1)>" })).status, 200);

  for (const bad of ["", "nonsense", "[]", "null", "5", '{"v":1}', { ...usage(1), id: "../x" }, { ...usage(1), kind: "other" }, { ...usage(1), app: "Evil" }, { ...usage(1), version: "1" }])
    assert.equal((await post(bad)).status, 400);
  assert.equal((await post("x".repeat(LIMITS.body + 1))).status, 413);
  assert.equal((await send("/report")).status, 405);
  assert.equal((await send("/")).status, 404);

  // The private part needs the key, and only the site may read answers in a browser.
  for (const key of [undefined, "", "wrong-key-wrong-key-wrong-key", KEY + "x", KEY.slice(0, -1)])
    for (const path of ["/private/summary", "/private/reports", "/private/anything"]) assert.equal((await send(path, { key })).status, 401, path);
  assert.equal((await send("/private/delete", { method: "POST", body: { id: 1 } })).status, 401);
  assert.equal((await route(new Request("https://x.workers.dev/private/summary", { headers: { Authorization: "Bearer " + KEY } }), { DB: env.DB }, now)).status, 401);
  const answer = await send("/private/summary?days=7", { key: KEY });
  assert.equal(answer.headers.get("Access-Control-Allow-Origin"), site);
  assert.equal((await send("/private/summary", { key: KEY, origin: "https://evil.example" })).headers.get("Access-Control-Allow-Origin"), null);

  const data = await answer.json();
  assert.deepEqual(data.kinds.map(k => [k.kind, k.reports]).sort(), [["crash", 1], ["error", 1], ["problem", 1], ["usage", 2]]);
  assert.deepEqual(data.errors.map(e => [e.text, e.count, e.crash]), [["NullReference", 1, 1], ["USB/IP timed out", 3, 0]]);
  assert.deepEqual(data.buttons.map(b => [b.button, b.presses, b.held / b.presses, b.repeats]), [["A", 200, 90, 10], ["R2", 100, 200, 0]]);
  assert.deepEqual(data.names, ["Terraria", "Unturned"]);
  assert.equal(data.sticks[0].rightRest, 12);
  assert.equal(data.sticks[0].pc.length, 6);
  const one = await (await send("/private/summary?days=7&game=Terraria", { key: KEY })).json();
  assert.deepEqual([one.games.length, one.buttons[0].presses], [1, 100]);
  assert.equal((await (await send("/private/summary?version=9.9.9", { key: KEY })).json()).games.length, 0);
  assert.equal((await (await send("/private/summary?game=" + encodeURIComponent("' OR 1=1 --"), { key: KEY })).json()).games.length, 0);

  const problems = await (await send("/private/reports?kind=problem", { key: KEY })).json();
  assert.equal(problems.reports[0].report.note, "<img src=x onerror=alert(1)>");
  assert.equal(JSON.stringify(problems).includes(id(1)), false);
  assert.equal((await send("/private/delete", { method: "POST", key: KEY, body: { id: problems.reports[0].id } })).status, 200);
  assert.equal((await (await send("/private/reports?kind=problem", { key: KEY })).json()).reports.length, 0);

  // Unknown fields never reach the database.
  const odd = clean({ ...usage(3), ip: "1.2.3.4", settings: { a: "text", ok: 5, "bad name": 1 }, games: [{ game: "x", secret: 1, controls: { buttons: { "A B": {}, X: { presses: -5 } } } }] });
  assert.deepEqual([odd.ip, odd.settings, odd.games[0].secret, odd.games[0].controls.buttons], [undefined, { ok: 5 }, undefined, { X: { presses: 0, averageMs: 0, short: 0, repeats: 0 } }]);

  // Limits, forgetting one PC, and automatic clean-up.
  let accepted = 0;
  for (let i = 0; i < LIMITS.perInstall + 20; i++) if ((await post(usage(77))).status === 200) accepted++;
  assert.equal(accepted, LIMITS.perInstall);
  assert.equal((await post(usage(78))).status, 200);
  const count = n => env.DB.raw.prepare("SELECT COUNT(*) AS n FROM reports WHERE install = ?").get(id(n)).n;
  assert.equal((await send("/forget", { method: "POST", body: { id: "%" }, origin: null })).status, 400);
  assert.equal((await send("/forget", { method: "POST", body: { id: id(77) }, origin: null })).status, 200);
  assert.deepEqual([count(77), count(78)], [0, 1]);
  await cleanUp(env, now + (LIMITS.keepDays + 1) * 86400000);
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM reports").get().n, 0);
  // A report written by the app itself: node reports/test.mjs path/to/report.json
  if (process.argv[2]) {
    const own = JSON.parse(readFileSync(process.argv[2], "utf8")), kept = clean(own);
    assert.deepEqual(kept.games, own.games.map(g => ({ ...g })));
    assert.deepEqual(kept.settings, own.settings);
    assert.deepEqual([kept.app, kept.version, kept.kind], [own.app, own.version, "usage"]);
    assert.equal((await post(own)).status, 200);
    console.log("The collector keeps everything in the app's own report.");
  }
  console.log("Collector passed: reports, limits, bad input, key, browser access, totals, delete, forget and clean-up.");
}
