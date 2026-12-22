// The buttons already point at a real version. This only swaps in a newer one.
"use strict";
const files = "https://github.com/whimsyman/SDC/releases/";
const parts = tag => /^v(\d+)\.(\d+)\.(\d+)$/.exec(tag)?.slice(1).map(Number);
const compare = (a, b) => a[0] - b[0] || a[1] - b[1] || a[2] - b[2];
const element = id => document.getElementById(id);

function show(version) {
  for (const part of document.querySelectorAll("[data-since]")) part.hidden = compare(version, parts("v" + part.dataset.since)) < 0;
}

async function update() {
  const answer = await fetch("https://api.github.com/repos/whimsyman/SDC/releases?per_page=20", { headers: { Accept: "application/vnd.github+json" } });
  if (!answer.ok) return;
  const file = (release, name) => release.assets.find(a => a.name === name && a.browser_download_url.startsWith(files));
  const newest = (await answer.json())
    .filter(r => !r.draft && parts(r.tag_name) && file(r, "SDC-Setup-x64.exe"))
    .sort((a, b) => compare(parts(b.tag_name), parts(a.tag_name)))[0];
  if (!newest) return;
  const setup = file(newest, "SDC-Setup-x64.exe"), portable = file(newest, "SDC-Portable-x64.zip");
  element("setup-link").href = setup.browser_download_url;
  if (portable) element("portable-link").href = portable.browser_download_url;
  if (newest.html_url.startsWith(files)) element("notes-link").href = newest.html_url;
  element("version").textContent = newest.tag_name.slice(1);
  element("size").textContent = Math.round(setup.size / 1e6) + " MB";
  show(parts(newest.tag_name));
}

show(parts("v" + element("version").textContent));
update().catch(() => { /* Offline or rate limited. The links on the page still work. */ });
