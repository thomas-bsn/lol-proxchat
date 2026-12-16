// Rift Voice admin: shared helpers, no framework
"use strict";

const esc = (v) => String(v ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" })[c]);
const $ = (id) => document.getElementById(id);
// replaces the content only when it changed: a refresh never steals the focus or the scroll for nothing
function setHtml(el, html) { if (el.dataset.html !== html) { el.dataset.html = html; el.innerHTML = html; } }

// fetch JSON; a lost session reloads the page, which then shows the sign-in form
async function api(url) {
  const res = await fetch(url, { headers: { Accept: "application/json" }, cache: "no-store" });
  if (res.status === 401) { location.reload(); throw new Error("signed out"); }
  if (res.status === 404) return null;
  if (!res.ok) throw new Error("HTTP " + res.status);
  return res.json();
}

const riotName = (riot) => riot.split("#")[0];
const time = (iso) => new Date(iso).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" });
function ago(iso) {
  const m = Math.max(0, Math.round((Date.now() - new Date(iso)) / 60000));
  return m < 60 ? m + " min" : Math.floor(m / 60) + " h " + (m % 60) + " min";
}
function bytes(n) {
  if (n == null) return "—";
  return n >= 1 << 30 ? (n / (1 << 30)).toFixed(1) + " GB" : Math.round(n / (1 << 20)) + " MB";
}
function duration(seconds) {
  const d = Math.floor(seconds / 86400), h = Math.floor(seconds / 3600) % 24, m = Math.floor(seconds / 60) % 60;
  return d ? d + " d " + h + " h" : h ? h + " h " + m + " min" : m + " min";
}
const level = (ratio) => (ratio >= 0.9 ? "bad" : ratio >= 0.7 ? "warn" : "");
function meter(label, text, ratio) {
  const pct = Math.max(0, Math.min(100, Math.round(ratio * 100)));
  return `<div class="meter"><div class="row spread"><span>${esc(label)}</span><span>${esc(text)}</span></div>
    <div class="bar" role="meter" aria-label="${esc(label)}" aria-valuenow="${pct}" aria-valuemin="0" aria-valuemax="100"><div class="${level(ratio)}" style="width:${pct}%"></div></div></div>`;
}

// Champion icons from Data Dragon; the newest version is asked once
let ddragon = null;
fetch("https://ddragon.leagueoflegends.com/api/versions.json").then((r) => r.json()).then((v) => { ddragon = v[0]; }).catch(() => {});
function icon(champion, team) {
  const cls = team === "ORDER" ? "blue" : team === "CHAOS" ? "red" : "";
  const img = champion && ddragon
    ? `<img alt="" src="https://ddragon.leagueoflegends.com/cdn/${esc(ddragon)}/img/champion/${esc(champion)}.png" onerror="this.remove()">` : "";
  return `<span class="icon ${cls}" aria-hidden="true">${img || esc((champion || "?").slice(0, 2))}</span>`;
}

// Pager: 5/10/25/50 per page, page numbers with the first, the last and the neighbours
function pager(id, data, onChange) {
  const pages = Math.max(1, Math.ceil(data.total / data.size));
  const p = data.page;
  const from = data.total ? (p - 1) * data.size + 1 : 0, to = Math.min(data.total, p * data.size);
  const nums = [];
  for (let n = 1; n <= pages; n++) if (n === 1 || n === pages || Math.abs(n - p) <= 1) nums.push(n);
  let buttons = "";
  nums.forEach((n, i) => {
    if (i && n - nums[i - 1] > 1) buttons += `<span class="muted" aria-hidden="true">…</span>`;
    buttons += `<button type="button" class="btn" data-page="${n}" ${n === p ? 'aria-current="page"' : ""}>${n}</button>`;
  });
  const el = $(id);
  setHtml(el, `<div class="row"><label for="${id}-size">Per page</label>
      <select id="${id}-size">${[5, 10, 25, 50].map((s) => `<option ${s === data.size ? "selected" : ""}>${s}</option>`).join("")}</select></div>
    <span class="muted grow">${from}–${to} of ${data.total}</span>
    <nav aria-label="Pages"><button type="button" class="btn" data-page="${p - 1}" aria-label="Previous page" ${p === 1 ? "disabled" : ""}>‹</button>${buttons}<button type="button" class="btn" data-page="${p + 1}" aria-label="Next page" ${p === pages ? "disabled" : ""}>›</button></nav>`);
  el.querySelector("select").onchange = (e) => onChange({ size: Number(e.target.value), page: 1 });
  el.querySelectorAll("button[data-page]").forEach((b) => (b.onclick = () => onChange({ page: Number(b.dataset.page) })));
}
