"use strict";

// Zugriffstoken kommt aus der URL (vom Tray-Menü geöffnet) und geht als Header an die API.
const TOKEN = new URLSearchParams(location.search).get("token") ?? "";
const REFRESH_MS = 15000;
const $ = (id) => document.getElementById(id);
const nf = new Intl.NumberFormat("de-DE");
const nf2 = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 2, minimumFractionDigits: 2 });

let snapshot = null;
let lastNowPlaying = null;

// ------------------------------------------------------------------ Formatierung

function duration(seconds) {
  seconds = Math.max(0, Math.round(seconds));
  const h = Math.floor(seconds / 3600), m = Math.floor((seconds % 3600) / 60), s = seconds % 60;
  return h > 0 ? `${h} Std. ${m} Min.` : `${m} Min. ${s} Sek.`;
}
function durationShort(seconds) {
  seconds = Math.max(0, Math.round(seconds));
  const h = Math.floor(seconds / 3600), m = Math.floor((seconds % 3600) / 60);
  return h > 0 ? `${h}:${String(m).padStart(2, "0")} Std.` : `${m} Min.`;
}
const distance = (m) => (m >= 1000 ? `${nf2.format(m / 1000)} km` : `${nf.format(Math.round(m))} m`);
const percent = (f) => `${nf.format(Math.round(f * 100))} %`;
const dateLong = (iso) => new Date(iso + "T12:00:00").toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long", year: "numeric" });

// ------------------------------------------------------------------ DOM-Helfer (nur textContent - Namen/Titel sind Fremddaten)

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined && text !== null) node.textContent = text;
  return node;
}
function empty(container, message) {
  container.replaceChildren(el("div", "empty", message));
}

// ------------------------------------------------------------------ Theme

const THEME_KEY = "timetracker-theme";
function storedTheme() {
  try { return localStorage.getItem(THEME_KEY) ?? "auto"; } catch { return "auto"; }
}
function applyTheme(theme) {
  if (theme === "auto") delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
  $("theme-select").value = theme;
}
function isDark() {
  const t = document.documentElement.dataset.theme;
  if (t === "dark" || t === "retro") return true;
  if (t === "light") return false;
  return matchMedia("(prefers-color-scheme: dark)").matches;
}
const catColor = (c) => (isDark() ? c.color.dark : c.color.light);

// ------------------------------------------------------------------ Tooltip (eine gemeinsame Ebene für alle Diagramme)

const tooltip = $("tooltip");
function withTooltip(node, text) {
  node.tabIndex = 0;
  const show = (x, y) => {
    tooltip.textContent = typeof text === "function" ? text() : text;
    tooltip.hidden = false;
    const r = tooltip.getBoundingClientRect();
    tooltip.style.left = `${Math.min(x + 14, innerWidth - r.width - 8)}px`;
    tooltip.style.top = `${Math.max(8, y - r.height - 12)}px`;
  };
  node.addEventListener("pointermove", (e) => show(e.clientX, e.clientY));
  node.addEventListener("pointerleave", () => (tooltip.hidden = true));
  node.addEventListener("focus", () => { const r = node.getBoundingClientRect(); show(r.left + r.width / 2, r.top); });
  node.addEventListener("blur", () => (tooltip.hidden = true));
  return node;
}

// ------------------------------------------------------------------ Bausteine

/** Balkenliste. rows: {label, sub?, seconds, color?} */
function renderBars(container, rows, emptyText = "Noch keine Daten.") {
  if (!rows.length) return empty(container, emptyText);
  const max = Math.max(...rows.map((r) => r.seconds), 1);
  const total = rows.reduce((sum, r) => sum + r.seconds, 0);
  container.replaceChildren(...rows.map((r) => {
    const row = el("div", "bar-row");
    const label = el("div", "bar-label");
    label.append(el("div", "", r.label));
    if (r.sub) label.append(el("div", "sub", r.sub));
    const track = el("div", "bar-track");
    const fill = el("div", "bar-fill");
    fill.style.width = `${(r.seconds / max) * 100}%`;
    if (r.color) fill.style.background = r.color;
    track.append(fill);
    row.append(label, track, el("div", "bar-value", duration(r.seconds)));
    return withTooltip(row, `${r.label}${r.sub ? "\n" + r.sub : ""}\n${duration(r.seconds)} · ${percent(r.seconds / Math.max(total, 1))} der Liste`);
  }));
}

/** Ring aus SVG-Kreisen mit 2px-Lücken zwischen den Segmenten. */
function renderDonut(categories) {
  const svg = $("donut");
  const ns = "http://www.w3.org/2000/svg";
  const r = 50, c = 2 * Math.PI * r, gap = categories.length > 1 ? 2 : 0;
  const total = categories.reduce((s, x) => s + x.seconds, 0);

  const track = document.createElementNS(ns, "circle");
  Object.entries({ cx: 60, cy: 60, r, fill: "none", "stroke-width": 16 }).forEach(([k, v]) => track.setAttribute(k, v));
  track.style.stroke = "var(--track)"; // var() wirkt nur über CSS, nicht als SVG-Attribut
  const parts = [track];

  let offset = 0;
  for (const cat of categories) {
    const len = (cat.seconds / total) * c;
    const circle = document.createElementNS(ns, "circle");
    Object.entries({
      cx: 60, cy: 60, r, fill: "none", stroke: catColor(cat), "stroke-width": 16,
      "stroke-dasharray": `${Math.max(len - gap, 0.5)} ${c}`, "stroke-dashoffset": -offset, transform: "rotate(-90 60 60)",
    }).forEach(([k, v]) => circle.setAttribute(k, v));
    withTooltip(circle, `${cat.name}\n${duration(cat.seconds)} · ${percent(cat.seconds / total)}`);
    parts.push(circle);
    offset += len;
  }
  svg.replaceChildren(...parts);

  const legend = $("donut-legend");
  if (!categories.length) return empty(legend, "Heute wurde noch nichts erfasst.");
  legend.replaceChildren(...categories.map((cat) => {
    const li = el("li");
    const sw = el("span", "swatch");
    sw.style.background = catColor(cat);
    li.append(sw, el("span", "", cat.name), el("span", "val", durationShort(cat.seconds)), el("span", "share", percent(cat.seconds / total)));
    return li;
  }));
}

/** Säulen; days: {label, today, tooltip, segments: [{value, cls}]} (unten -> oben) */
function renderColumns(container, days) {
  const max = Math.max(...days.map((d) => d.segments.reduce((s, x) => s + x.value, 0)), 1);
  container.replaceChildren(...days.map((d) => {
    const col = el("div", `column${d.today ? " today" : ""}`);
    const stack = el("div", "stack");
    for (const seg of [...d.segments].reverse()) {
      if (seg.value <= 0) continue;
      const bar = el("div", `seg ${seg.cls}`);
      bar.style.height = `${(seg.value / max) * 100}%`;
      stack.append(bar);
    }
    col.append(stack, el("label", "", d.label));
    return withTooltip(col, d.tooltip);
  }));
}

function renderKpis(s) {
  const st = s.status;
  const tiles = [];

  const hero = el("div", "kpi hero");
  hero.append(el("span", "", "Aktiv heute"), el("strong", "", durationShort(st.activeToday)));
  if (st.avgPreviousDays > 0) {
    const delta = (st.activeToday - st.avgPreviousDays) / st.avgPreviousDays;
    const small = el("small");
    small.append(el("span", `delta ${delta >= 0 ? "up" : "down"}`, `${delta >= 0 ? "+" : "−"}${percent(Math.abs(delta))}`),
      document.createTextNode(` ggü. Ø ${durationShort(st.avgPreviousDays)} der letzten Tage`));
    hero.append(small);
  }
  tiles.push(hero);

  const tracked = st.activeToday + st.idleToday;
  tiles.push(kpi("Anteil aktiv", tracked > 0 ? percent(st.activeToday / tracked) : "–", `${durationShort(st.idleToday)} inaktiv`));

  const weekTile = kpi("Letzte 7 Tage", durationShort(st.thisWeek), null);
  if (st.lastWeek > 0) {
    const delta = (st.thisWeek - st.lastWeek) / st.lastWeek;
    const small = el("small");
    small.append(el("span", `delta ${delta >= 0 ? "up" : "down"}`, `${delta >= 0 ? "+" : "−"}${percent(Math.abs(delta))}`),
      document.createTextNode(` ggü. Vorwoche (${durationShort(st.lastWeek)})`));
    weekTile.append(small);
  }
  tiles.push(weekTile);

  tiles.push(s.streak.hasLimits
    ? kpi("Limit-Serie", `${s.streak.days} ${s.streak.days === 1 ? "Tag" : "Tage"}`, "alle Tageslimits eingehalten")
    : kpi("Top-Kategorie", s.categoriesWeek[0]?.name ?? "–", s.categoriesWeek[0] ? `${durationShort(s.categoriesWeek[0].seconds)} in 7 Tagen` : null));

  $("kpis").replaceChildren(...tiles);
}
function kpi(label, value, detail) {
  const tile = el("div", "kpi");
  tile.append(el("span", "", label), el("strong", "", value));
  if (detail) tile.append(el("small", "", detail));
  return tile;
}

function renderLimits(s) {
  const container = $("limits");
  const badge = $("streak-badge");
  badge.hidden = !s.streak.hasLimits;
  badge.textContent = `🔥 ${s.streak.days} ${s.streak.days === 1 ? "Tag" : "Tage"} in Folge`;
  if (!s.limits.length) return empty(container, "Keine Limits gesetzt – festlegen in TimeTracker → Einstellungen → Tageslimits.");

  const colors = Object.fromEntries([...s.categoriesToday, ...s.categoriesWeek].map((c) => [c.name, catColor(c)]));
  container.replaceChildren(...s.limits.map((l) => {
    const limitSec = l.limitMinutes * 60, over = l.used >= limitSec;
    const row = el("div", `limit${over ? " over" : ""}`);
    const head = el("div", "limit-head");
    const name = el("span", "name");
    const sw = el("span", "swatch");
    sw.style.background = colors[l.category] ?? "var(--muted)";
    name.append(sw, el("span", "", l.category));
    head.append(name, el("span", "state", `${durationShort(l.used)} / ${durationShort(limitSec)}${over ? " · überschritten" : ""}`));
    const track = el("div", "limit-track"), fill = el("div", "limit-fill");
    fill.style.width = `${Math.min(l.used / limitSec, 1) * 100}%`;
    track.append(fill);
    row.append(head, track);
    return row;
  }));
}

function renderActivity(a) {
  const tiles = [["Tastenanschläge", nf.format(a.week.keystrokes)], ["Klicks", nf.format(a.week.clicks)], ["Mausweg", distance(a.week.distanceMeters)]];
  $("activity-kpis").replaceChildren(...tiles.map(([label, value]) => {
    const d = el("div");
    d.append(el("span", "", label), el("strong", "", value));
    return d;
  }));
  const last = a.days.length - 1;
  renderColumns($("activity-days"), a.days.map((d, i) => ({
    label: d.label, today: i === last,
    tooltip: `${dateLong(d.date)}\nTastenanschläge: ${nf.format(d.keystrokes)}\nKlicks: ${nf.format(d.clicks)}`,
    segments: [{ value: d.keystrokes, cls: "primary" }, { value: d.clicks, cls: "tertiary" }],
  })));
}

function renderHeatmap(days) {
  const container = $("heatmap");
  const max = Math.max(...days.map((d) => d.active), 1);
  // Spalten beginnen montags: vor dem ersten Tag entsprechend viele Platzhalter.
  const first = new Date(days[0].date + "T12:00:00");
  const pad = (first.getDay() + 6) % 7;
  const cells = Array.from({ length: pad }, () => el("div", "heat pad"));
  for (const d of days) {
    const level = d.active <= 0 ? 0 : Math.ceil((d.active / max) * 5);
    cells.push(withTooltip(el("div", `heat${level ? " l" + level : ""}`), `${dateLong(d.date)}\n${d.active > 0 ? duration(d.active) + " aktiv" : "keine Aktivität"}`));
  }
  container.replaceChildren(...cells);

  const legend = $("heat-legend");
  legend.replaceChildren(document.createTextNode("weniger"), ...[0, 1, 2, 3, 4, 5].map((l) => el("span", `heat${l ? " l" + l : ""}`)), document.createTextNode(" mehr"));
  const activeDays = days.filter((d) => d.active > 0).length;
  $("heat-summary").textContent = `${activeDays} Tage mit Aktivität · Spitzenwert ${durationShort(max)}`;
}

function renderSpotify(sp) {
  const hasData = sp.allTime.seconds > 0;
  $("spotify-section").hidden = !sp.connected && !hasData;
  if ($("spotify-section").hidden) return;

  $("spotify-week-summary").textContent = sp.week.trackCount > 0 ? `${nf.format(sp.week.trackCount)} Songs · ${durationShort(sp.week.seconds)} in 7 Tagen` : "";
  const tracks = (list) => list.map((t) => ({ label: t.name, sub: t.artist, seconds: t.seconds, color: "var(--series-1)" }));
  const artists = (list) => list.map((a) => ({ label: a.name, seconds: a.seconds, color: "var(--series-3)" }));
  renderBars($("spotify-tracks"), tracks(sp.week.tracks), "Diese Woche noch nichts gehört.");
  renderBars($("spotify-artists"), artists(sp.week.artists), "Diese Woche noch nichts gehört.");

  const all = sp.allTime;
  $("spotify-since").textContent = all.firstDate ? `seit ${all.firstDate}` : "";
  const tiles = [
    ["Hörzeit gesamt", durationShort(all.seconds)], ["Songs", nf.format(all.trackCount)],
    ["Künstler", nf.format(all.artistCount)], ["Ø pro Hör-Tag", durationShort(all.avgPerDay)],
  ];
  $("spotify-kpis").replaceChildren(...tiles.map(([label, value]) => {
    const d = el("div");
    d.append(el("span", "", label), el("strong", "", value));
    return d;
  }));
  renderBars($("spotify-all-tracks"), tracks(all.tracks));
  renderBars($("spotify-all-artists"), artists(all.artists));
}

function renderStatus(s, nowPlaying) {
  const pill = $("status-pill");
  pill.classList.toggle("paused", s.status.paused);
  $("status-text").textContent = s.status.paused ? "Erfassung pausiert"
    : s.status.currentApp ? `Erfasst: ${s.status.currentApp}` : "Erfassung läuft";
  $("now-playing").hidden = !nowPlaying?.playing;
  $("now-playing-text").textContent = nowPlaying?.playing ? `${nowPlaying.track} – ${nowPlaying.artist}` : "";
}

function render(s, nowPlaying) {
  $("date-label").textContent = s.todayLabel;
  $("updated-at").textContent = `Stand ${s.generatedAt}`;
  renderStatus(s, nowPlaying);
  renderKpis(s);
  $("donut-total").textContent = durationShort(s.status.activeToday);
  renderDonut(s.categoriesToday);
  renderBars($("apps-today"), s.appsToday.map((a) => ({ label: a.name, sub: a.category, seconds: a.seconds })), "Heute noch keine Anwendungen erfasst.");
  renderColumns($("trend"), s.trend.map((d, i) => ({
    label: d.label, today: i === s.trend.length - 1,
    tooltip: `${dateLong(d.date)}\nAktiv: ${duration(d.active)}\nInaktiv: ${duration(d.idle)}`,
    segments: [{ value: d.active, cls: "primary" }, { value: d.idle, cls: "secondary" }],
  })));
  renderBars($("categories-week"), s.categoriesWeek.map((c) => ({ label: c.name, seconds: c.seconds, color: catColor(c) })));
  renderLimits(s);
  renderActivity(s.activity);
  renderHeatmap(s.heatmap);
  renderSpotify(s.spotify);
  $("achievements").replaceChildren(...s.achievements.map((a) =>
    withTooltip(el("span", `achievement${a.unlocked ? "" : " locked"}`, `${a.icon} ${a.label}`), `${a.description}${a.unlocked ? " ✓" : " – noch offen"}`)));
}

// ------------------------------------------------------------------ Daten

async function api(path) {
  const response = await fetch(path, { headers: { "X-TimeTracker-Token": TOKEN }, cache: "no-store" });
  const body = await response.json();
  if (!response.ok) throw new Error(body.error ?? `HTTP ${response.status}`);
  return body;
}

async function refresh() {
  try {
    const [s, nowPlaying] = await Promise.all([api("/api/dashboard"), api("/api/now-playing")]);
    snapshot = s;
    lastNowPlaying = nowPlaying;
    $("error-banner").hidden = true;
    render(s, nowPlaying);
  } catch (err) {
    const banner = $("error-banner");
    banner.hidden = false;
    banner.textContent = TOKEN
      ? `Daten konnten nicht geladen werden (${err.message}). Läuft TimeTracker noch?`
      : "Kein Zugriffstoken – bitte das Dashboard über das TimeTracker-Tray-Menü öffnen.";
  }
}

async function showRange(event) {
  event.preventDefault();
  const from = $("range-from").value, to = $("range-to").value;
  try {
    const data = await api(`/api/range?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`);
    if (data.error) throw new Error(data.error);
    $("range-results").hidden = false;
    $("range-hint").textContent = `${dateLong(from)} – ${dateLong(to)}`;
    renderBars($("range-categories"), data.categories.map((c) => ({ label: c.name, seconds: c.seconds, color: catColor(c) })), "Keine Daten im Zeitraum.");
    renderBars($("range-apps"), data.apps.map((a) => ({ label: a.name, seconds: a.seconds })), "Keine Daten im Zeitraum.");
  } catch (err) {
    $("range-results").hidden = true;
    $("range-hint").textContent = err.message;
  }
}

// ------------------------------------------------------------------ Start

applyTheme(storedTheme());
$("theme-select").addEventListener("change", (e) => {
  try { localStorage.setItem(THEME_KEY, e.target.value); } catch { /* privater Modus */ }
  applyTheme(e.target.value);
  if (snapshot) render(snapshot, lastNowPlaying); // Kategorienfarben hängen vom Modus ab
});
matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => snapshot && render(snapshot, lastNowPlaying));
$("print-button").addEventListener("click", () => print());
$("range-form").addEventListener("submit", showRange);

const today = new Date();
const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
$("range-to").value = iso(today);
$("range-from").value = iso(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 29));

refresh();
setInterval(refresh, REFRESH_MS);
