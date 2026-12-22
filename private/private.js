// Everything on this page comes from reports, so it is only ever added as text.
"use strict";
const $ = id => document.getElementById(id);
const store = { get key() { return sessionStorage.getItem("sdc-key") ?? localStorage.getItem("sdc-key"); },
  save(key, stay) { this.clear(); (stay ? localStorage : sessionStorage).setItem("sdc-key", key); },
  clear() { sessionStorage.removeItem("sdc-key"); localStorage.removeItem("sdc-key"); } };
const NAMES = { L3: "Left stick click", R3: "Right stick click", Up: "D-pad up", Down: "D-pad down", Left: "D-pad left", Right: "D-pad right",
  LeftStickTouch: "Left stick touch", RightStickTouch: "Right stick touch", LeftPadTouch: "Left pad touch", RightPadTouch: "Right pad touch",
  LeftPadClick: "Left pad click", RightPadClick: "Right pad click", QuickAccess: "•••", KeyboardMouse: "Keyboard and mouse", Xbox: "Xbox 360", XboxOne: "Xbox One",
  DualShock2: "PS2", DualShock3: "PS3", DualShock4: "PS4", DualSense: "PS5", Sdc: "SDC", Local: "Desktop", Steam: "Steam" };
const label = name => NAMES[name] ?? String(name ?? "").replace(/([a-z])([A-Z])/g, (_, a, b) => a + " " + b.toLowerCase()).replace(/^./, c => c.toUpperCase());
const count = value => Number(value ?? 0).toLocaleString("en-US", { maximumFractionDigits: 1 });
const plural = (n, one, many = one + "s") => count(n) + " " + (n === 1 ? one : many);
const percent = (part, whole) => whole > 0 ? part / whole * 100 : 0;
const when = time => new Date(time).toLocaleString([], { dateStyle: "medium", timeStyle: "short" });
let address = null, before = null, loads = 0;

function make(tag, className, ...children) {
  const element = document.createElement(tag);
  if (className) element.className = className;
  element.append(...children.filter(c => c !== null && c !== undefined).map(c => c instanceof Node ? c : String(c)));
  return element;
}
const empty = text => make("p", "empty", text);

async function connect() {
  if (address) return address;
  const { reports } = await (await fetch("../app.json", { cache: "no-store" })).json();
  if (!reports) throw new Error("The report collector isn’t set up yet. Run reports\\setup.ps1 from the SDC folder once.");
  const url = new URL(reports);
  if (url.protocol !== "https:" && url.hostname !== "localhost") throw new Error("The collector’s address isn’t secure.");
  return address = url.origin;
}

async function ask(path, body) {
  const response = await fetch(await connect() + path, { method: body ? "POST" : "GET", cache: "no-store", referrerPolicy: "no-referrer", credentials: "omit",
    headers: { Authorization: "Bearer " + store.key, ...(body ? { "Content-Type": "application/json" } : {}) }, body: body ? JSON.stringify(body) : undefined });
  if (response.status === 401) { store.clear(); throw Object.assign(new Error("That key isn’t right."), { door: true }); }
  if (!response.ok) throw new Error("The collector answered with an error (" + response.status + ").");
  return response.json();
}

const filters = () => new URLSearchParams({ days: $("days").value, version: $("version").value, game: $("game").value });

function table(columns, rows) {
  const head = make("tr", "", ...columns.map(c => make("th", c.number ? "n" : "", c.name)));
  head.querySelectorAll("th").forEach(th => th.scope = "col");
  const body = rows.map(row => make("tr", "", ...columns.map(c => {
    const value = c.value(row), high = c.high?.(row);
    const cell = make("td", [c.number ? "n" : "", c.text ? "text" : "", high ? "high" : ""].join(" ").trim(), value);
    if (high) cell.title = high;
    return cell;
  })));
  return make("div", "scroll", make("table", "", make("thead", "", head), make("tbody", "", ...body)));
}

function tip(element, text) {
  const show = e => {
    $("tip").textContent = text; $("tip").hidden = false;
    const box = element.getBoundingClientRect(), x = e.clientX || box.left + box.width / 2, y = e.clientY || box.top;
    $("tip").style.left = Math.min(x + 12, innerWidth - $("tip").offsetWidth - 8) + "px";
    $("tip").style.top = Math.max(y - $("tip").offsetHeight - 12, 8) + "px";
  };
  element.addEventListener("pointermove", show);
  element.addEventListener("focus", show);
  for (const leave of ["pointerleave", "blur"]) element.addEventListener(leave, () => $("tip").hidden = true);
}

function svg(tag, attributes, ...children) {
  const element = document.createElementNS("http://www.w3.org/2000/svg", tag);
  for (const [name, value] of Object.entries(attributes)) element.setAttribute(name, value);
  element.append(...children);
  return element;
}

function chart(data) {
  const days = Math.min(data.days, 60), found = new Map(data.perDay.map(d => [d.day, d.errors]));
  const all = Array.from({ length: days }, (_, i) => new Date(data.now - (days - 1 - i) * 86400000).toISOString().slice(0, 10)).map(day => ({ day, errors: found.get(day) ?? 0 }));
  const most = Math.max(...all.map(d => d.errors));
  if (!most) return empty("No errors in this period.");
  const width = 1100, height = 210, left = 46, bottom = 26, top = 18;
  const power = 10 ** Math.floor(Math.log10(most)), limit = Math.max(2, [1, 2, 5, 10].map(n => n * power).find(n => n >= most));
  const y = value => height - bottom - value / limit * (height - bottom - top), slot = (width - left) / all.length, thick = Math.min(24, slot * .7);
  const picture = svg("svg", { viewBox: `0 0 ${width} ${height}`, role: "group", "aria-label": "Errors per day" });
  for (const value of [0, limit / 2, limit]) picture.append(svg("line", { class: "grid", x1: left, x2: width, y1: y(value), y2: y(value) }), svg("text", { x: left - 9, y: y(value) + 4, "text-anchor": "end" }, count(value)));
  const step = Math.ceil(all.length / 10);
  all.forEach((d, i) => {
    const x = left + slot * i, at = x + (slot - thick) / 2, name = new Date(d.day + "T12:00:00Z").toLocaleDateString([], { month: "short", day: "numeric" });
    const tall = y(0) - y(d.errors), round = Math.min(4, tall, thick / 2);
    const column = svg("g", { tabindex: 0, role: "img", "aria-label": name + ": " + plural(d.errors, "error") }, svg("rect", { x, y: 0, width: slot, height: height - bottom, fill: "transparent" }));
    if (d.errors) column.append(svg("path", { class: "col", d: `M${at} ${y(0)}V${y(d.errors) + round}q0 ${-round} ${round} ${-round}H${at + thick - round}q${round} 0 ${round} ${round}V${y(0)}Z` }));
    if (d.errors === most && all.findIndex(o => o.errors === most) === i) column.append(svg("text", { x: x + slot / 2, y: y(d.errors) - 6, "text-anchor": "middle" }, count(d.errors)));
    tip(column, name + " · " + plural(d.errors, "error"));
    picture.append(column);
    if ((all.length - 1 - i) % step === 0) picture.append(svg("text", { x: x + slot / 2, y: height - 7, "text-anchor": "middle" }, name));
  });
  return picture;
}

const repeats = b => percent(b.repeats, b.presses), short = b => percent(b.short, b.presses);
const REPEAT = 4, SHORT = 10, REST = 10, ENOUGH = 50;

function advice(data) {
  const tips = [], add = (title, text) => tips.push(make("li", "", make("b", "", title), " ", text));
  for (const e of data.errors.filter(e => e.crash).slice(0, 3)) add("Crash on " + plural(e.pcs, "PC"), e.text.split("\n")[0].slice(0, 200));
  for (const e of data.errors.filter(e => !e.crash && (e.pcs > 1 || e.count >= 10)).slice(0, 3)) add(plural(e.count, "error") + " on " + plural(e.pcs, "PC"), e.text.split("\n")[0].slice(0, 200));
  const touch = b => /Touch$/.test(b.button);
  for (const b of data.buttons.filter(b => !touch(b) && b.presses >= ENOUGH && repeats(b) >= REPEAT).sort((a, b) => repeats(b) - repeats(a)).slice(0, 4))
    add(label(b.button) + " may press twice", count(repeats(b)) + "% of its presses come again within 90 ms. Try a longer button filter.");
  for (const b of data.buttons.filter(b => !touch(b) && b.presses >= ENOUGH && short(b) >= SHORT).sort((a, b) => short(b) - short(a)).slice(0, 3))
    add(label(b.button) + " drops out", count(short(b)) + "% of its presses last under 35 ms. Check the button filter and how that press is read.");
  for (const [side, rest] of [["Left", "leftRest"], ["Right", "rightRest"]]) {
    const drifting = data.sticks.filter(s => s[rest] >= REST);
    if (drifting.length) add(side + " stick drifts on " + plural(drifting.length, "PC"), "It rests up to " + count(Math.max(...drifting.map(s => s[rest]))) + "% from center. The deadzone has to be larger than that.");
  }
  for (const g of data.games.filter(g => g.minutes >= 5 && g.gaps / g.minutes >= 1).sort((a, b) => b.gaps / b.minutes - a.gaps / a.minutes).slice(0, 3))
    add("Late input in " + g.game, plural(g.gaps, "gap") + " in " + plural(Math.round(g.minutes), "minute") + " with " + label(g.output) + ".");
  for (const g of data.games.filter(g => g.windowsErrors > 0).slice(0, 3)) add("Windows refused input in " + g.game, plural(g.windowsErrors, "time") + ". The game may run as administrator.");
  return tips.length ? tips : [make("li", "", data.kinds.length ? "Nothing stands out in this period." : "No reports in this period yet.")];
}

function options(select, values, first) {
  const chosen = select.value;
  select.replaceChildren(new Option(first, ""), ...values.map(v => new Option(v, v)));
  if (chosen && !values.includes(chosen)) select.add(new Option(chosen, chosen));
  select.value = chosen;
}

function fill(data) {
  options($("version"), data.versions.map(v => v.version), "All versions");
  options($("game"), data.names.filter(Boolean), "All games");
  const kind = name => data.kinds.find(k => k.kind === name)?.reports ?? 0, sum = (rows, pick) => rows.reduce((total, row) => total + (pick(row) ?? 0), 0);
  const tile = (name, value) => make("div", "tile", make("b", "", count(value)), name);
  $("tiles").replaceChildren(tile("PCs reporting", sum(data.devices, d => d.pcs)), tile("Problems reported", kind("problem")), tile("Crashes", sum(data.errors.filter(e => e.crash), e => e.count)),
    tile("Other errors", sum(data.errors.filter(e => !e.crash), e => e.count)), tile("Hours played", sum(data.games, g => g.minutes) / 60), tile("Presses counted", sum(data.buttons, b => b.presses)));
  $("advice").replaceChildren(...advice(data));
  $("chart").replaceChildren(chart(data));
  $("errors").replaceChildren(data.errors.length ? table([
    { name: "Error", text: true, value: e => make("span", "", e.crash ? make("span", "badge", "Crash") : null, e.text) },
    { name: "Times", number: true, value: e => count(e.count) }, { name: "PCs", number: true, value: e => count(e.pcs) },
    { name: "App", value: e => e.app === "DeckManager" ? "Deck Manager" : e.app }, { name: "Newest version", value: e => e.version }, { name: "Last seen", value: e => when(e.last) }
  ], data.errors) : empty("No errors in this period."));
  const most = Math.max(1, ...data.buttons.map(b => b.presses));
  const bar = b => { const mark = make("i"); mark.style.width = Math.max(1, b.presses / most * 170) + "px"; const row = make("div", "bar", mark, count(b.presses)); tip(row, label(b.button) + " · " + plural(b.presses, "press", "presses") + ", " + count(b.repeats) + " repeated, " + count(b.short) + " short"); return row; };
  $("buttons").replaceChildren(data.buttons.length ? table([
    { name: "Control", value: b => label(b.button) }, { name: "Presses", value: bar },
    { name: "Held on average", number: true, value: b => count(Math.round(b.held / Math.max(1, b.presses))) + " ms" },
    { name: "Repeats", number: true, value: b => count(repeats(b)) + "%", high: b => b.presses >= ENOUGH && repeats(b) >= REPEAT && "More than " + REPEAT + "%" },
    { name: "Short", number: true, value: b => count(short(b)) + "%", high: b => b.presses >= ENOUGH && short(b) >= SHORT && "More than " + SHORT + "%" }
  ], data.buttons) : empty("No button data in this period."));
  const rest = side => ({ name: side + " rests at", number: true, value: s => count(s[side.toLowerCase() + "Rest"]) + "%", high: s => s[side.toLowerCase() + "Rest"] >= REST && "More than " + REST + "%" });
  const other = (name, field) => ({ name, number: true, value: s => count(s[field]) + "%" });
  $("sticks").replaceChildren(data.sticks.length ? table([{ name: "PC", value: s => s.pc }, { name: "Device", value: s => s.device },
    rest("Left"), other("Most", "leftMost"), other("Reaches", "leftReach"), rest("Right"), other("Most", "rightMost"), other("Reaches", "rightReach")], data.sticks) : empty("No stick data in this period."));
  const number = (name, field) => ({ name, number: true, value: g => count(g[field]) });
  $("games").replaceChildren(data.games.length ? table([{ name: "Game", value: g => g.game }, { name: "Controller", value: g => label(g.output) + (g.automatic ? " (automatic)" : "") }, { name: "Controls from", value: g => label(g.route) },
    { name: "Minutes", number: true, value: g => count(Math.round(g.minutes)) }, number("PCs", "pcs"), number("Gaps", "gaps"), number("Button dropouts", "dropouts"), number("Pad jumps", "padJumps"),
    number("Interruptions", "interruptions"), { ...number("Refused", "windowsErrors"), high: g => g.windowsErrors > 0 && "Windows did not accept this input" }, number("Haptic errors", "hapticErrors")], data.games) : empty("No games in this period."));
  $("settings").replaceChildren(data.settings.length ? table([{ name: "Setting", value: s => label(s.name) }, { name: "Average", number: true, value: s => count(s.average) },
    { name: "Lowest", number: true, value: s => count(s.lowest) }, { name: "Highest", number: true, value: s => count(s.highest) }], data.settings) : empty("No settings in this period."));
}

const KIND = { usage: "Button data", error: "Error", crash: "Crash", problem: "Problem" };
function raw(item) {
  const box = make("details", "", make("summary", "", KIND[item.report.kind] ?? item.report.kind, make("span", "", `${when(item.received)} · ${item.report.app === "DeckManager" ? "Deck Manager" : "SDC"} ${item.report.version} · ${item.report.device} · PC ${item.pc}`)));
  box.addEventListener("toggle", () => { if (box.open && box.children.length === 1) box.append(make("pre", "", JSON.stringify(item.report, null, 2)), remove(item, box)); });
  return box;
}

function remove(item, box) {
  const button = make("button", "plain", "Delete this report");
  button.type = "button";
  button.addEventListener("click", async () => {
    if (!button.dataset.sure) { button.dataset.sure = "1"; button.textContent = "Delete for good?"; return; }
    button.disabled = true;
    try { await ask("/private/delete", { id: item.id }); box.remove(); } catch (error) { fail(error); button.disabled = false; }
  });
  return button;
}

function problem(item) {
  const box = make("div", "problem", make("h3", "", item.report.topic || "Problem"), make("p", "", item.report.note || "No description."),
    make("div", "", `${when(item.received)} · ${item.report.app === "DeckManager" ? "Deck Manager" : "SDC"} ${item.report.version} · ${item.report.device} · PC ${item.pc}`), item.report.state ? make("div", "", item.report.state) : null);
  const more = make("details", "", make("summary", "", "Full report"), make("pre", "", JSON.stringify(item.report, null, 2)));
  box.append(more, remove(item, box));
  return box;
}

async function older() {
  const query = filters();
  if (before) query.set("before", before);
  const mine = loads, page = await ask("/private/reports?" + query);
  if (mine !== loads) return;
  if (!before) $("all").replaceChildren(...(page.reports.length ? [] : [empty("No reports in this period.")]));
  $("all").append(...page.reports.map(raw));
  before = page.reports.at(-1)?.id ?? before;
  $("more").hidden = !page.more;
}

async function load() {
  const mine = ++loads;
  before = null;
  $("status").textContent = "Loading…";
  const problems = filters();
  problems.set("kind", "problem");
  const [data, notes] = await Promise.all([ask("/private/summary?" + filters()), ask("/private/reports?" + problems)]);
  if (mine !== loads) return;
  $("door").hidden = true; $("reports").hidden = false; $("leave").hidden = false;
  fill(data);
  $("problems").replaceChildren(...(notes.reports.length ? notes.reports.map(problem) : [empty("No problems reported in this period.")]));
  await older();
  if (mine === loads) $("status").textContent = "Updated " + new Date().toLocaleTimeString([], { timeStyle: "short" });
}

function fail(error) {
  if (error.door || !store.key) { door(error.message); return; }
  const text = error instanceof TypeError ? "Couldn’t reach the collector. Check your connection." : error.message;
  if ($("reports").hidden) door(text); else $("status").textContent = text;
}

function door(message = "") {
  loads++;
  $("door").hidden = false; $("reports").hidden = true; $("leave").hidden = true;
  $("door-error").textContent = message;
}

$("sign-in").addEventListener("submit", event => {
  event.preventDefault();
  store.save($("key").value.trim(), $("stay").checked);
  $("key").value = "";
  $("door-error").textContent = "";
  load().catch(fail);
});
$("leave").addEventListener("click", () => { store.clear(); location.reload(); });
$("refresh").addEventListener("click", () => load().catch(fail));
$("more").addEventListener("click", () => older().catch(fail));
for (const id of ["days", "version", "game"]) $(id).addEventListener("change", () => load().catch(fail));
if (store.key) load().catch(fail);
else connect().catch(error => $("door-error").textContent = error.message);
