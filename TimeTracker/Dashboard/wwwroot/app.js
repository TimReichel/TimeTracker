"use strict";

// Gemeinsame Helfer (Token, Formatierung, Tooltip, Balken, API) kommen aus shared.js.
const REFRESH_MS = 15000;
let snapshot = null;
let lastNowPlaying = null;

// ------------------------------------------------------------------ Theme

function applyTheme(theme) {
  if (theme === "auto") delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
  $("theme-select").value = theme;
}

// ------------------------------------------------------------------ Bausteine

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

/** Tagesverlauf; Ausschnitt = volle Stunden um den ersten/letzten Block (mind. 4 h). */
function renderTimeline(blocks) {
  const container = $("timeline"), axis = $("timeline-axis"), legend = $("timeline-legend");
  if (!blocks.length) {
    container.replaceChildren(el("div", "empty timeline-empty", "Heute noch keine Zeitleiste."));
    axis.replaceChildren();
    legend.replaceChildren();
    return;
  }
  let from = Math.floor(Math.min(...blocks.map((b) => b.start)) / 60);
  let to = Math.ceil(Math.max(...blocks.map((b) => b.end)) / 60);
  while (to - from < 4) { if (from > 0) from--; if (to - from < 4 && to < 24) to++; if (from === 0 && to === 24) break; }
  const span = (to - from) * 60;
  const pos = (minutes) => ((minutes - from * 60) / span) * 100;

  container.replaceChildren(...blocks.map((b) => {
    const block = el("div", "block");
    block.style.left = `${pos(b.start)}%`;
    block.style.width = `${Math.max(pos(b.end) - pos(b.start), 0.15)}%`;
    block.style.background = b.idle ? "var(--idle)" : catColor(b);
    return withTooltip(block, `${b.label} · ${duration(b.seconds)}\n${b.idle ? "Inaktiv" : b.process} · ${b.category}${b.title ? "\n" + b.title : ""}`);
  }));

  const every = to - from > 12 ? 2 : 1;
  const ticks = [];
  for (let h = from; h <= to; h += every) {
    const tick = el("span", h === from ? "first" : h + every > to ? "last" : "", `${String(h).padStart(2, "0")}:00`);
    tick.style.left = `${pos(h * 60)}%`;
    ticks.push(tick);
  }
  axis.replaceChildren(...ticks);

  const seen = new Map();
  for (const b of blocks) if (!seen.has(b.category)) seen.set(b.category, b);
  legend.replaceChildren(...[...seen.values()].flatMap((b) => {
    const sw = el("span", "swatch");
    sw.style.background = b.idle ? "var(--idle)" : catColor(b);
    return [sw, document.createTextNode(b.category + " ")];
  }));
}

function renderGoals(s) {
  const container = $("goals");
  const badge = $("goal-streak-badge");
  badge.hidden = !s.goalStreak.hasGoals || s.goalStreak.days === 0;
  badge.textContent = `🎯 ${s.goalStreak.days} ${s.goalStreak.days === 1 ? "Tag" : "Tage"} in Folge`;
  if (!s.goals.length) return empty(container, "Keine Tagesziele gesetzt – festlegen in TimeTracker → Einstellungen → Tagesziele (z. B. mind. 1 Std. Lernen).");

  const colors = Object.fromEntries([...s.categoriesToday, ...s.categoriesWeek].map((c) => [c.name, catColor(c)]));
  container.replaceChildren(...s.goals.map((g) => {
    const goalSec = g.goalMinutes * 60, met = g.used >= goalSec;
    const row = el("div", `limit${met ? " met" : ""}`);
    const head = el("div", "limit-head");
    const name = el("span", "name");
    const sw = el("span", "swatch");
    sw.style.background = colors[g.category] ?? "var(--muted)";
    name.append(sw, el("span", "", g.category));
    head.append(name, el("span", "state", met ? `${durationShort(g.used)} · geschafft ✓` : `${durationShort(g.used)} / ${durationShort(goalSec)}`));
    const track = el("div", "limit-track"), fill = el("div", "limit-fill");
    fill.style.width = `${Math.min(g.used / goalSec, 1) * 100}%`;
    track.append(fill);
    row.append(head, track);
    return row;
  }));
}

function renderProjects(p) {
  const container = $("projects-week");
  if (!p.hasRules) return empty(container, "Keine Projekt-Regeln – anlegen in TimeTracker → Einstellungen → Projekte.");
  // "(ohne Projekt)" ist meist der größte Posten und würde die Projektbalken stauchen - nur als Text.
  const assigned = p.items.filter((x) => x.name !== "(ohne Projekt)");
  const unassigned = p.items.find((x) => x.name === "(ohne Projekt)");
  renderBars(container, assigned.map((x) => ({ label: x.name, seconds: x.seconds })), "In den letzten 7 Tagen passt keine Regel.");
  if (unassigned) container.append(el("p", "muted small", `Ohne Projekt: ${durationShort(unassigned.seconds)}`));
}

const spotifyTracks = (list) => list.map((t) => ({ label: t.name, sub: t.artist, seconds: t.seconds, color: "var(--series-1)" }));
const spotifyArtists = (list) => list.map((a) => ({ label: a.name, seconds: a.seconds, color: "var(--series-3)" }));
const spotifyGenres = (list) => list.map((g) => ({ label: g.name, seconds: g.seconds, color: "var(--series-genre)" }));
const AGE_HINT = (refAge) => `Hör-Alter: eigene Schätzung, nicht Spotifys Formel.\nRechnung: Bezugsjahr − Median-Erscheinungsjahr (nach Hörzeit gewichtet) + ${refAge}.\nIdee: Die Musik, die man mit ~${refAge} hört, prägt einen am stärksten.`;

function kpiTiles(container, tiles) {
  container.replaceChildren(...tiles.map((t) => {
    const d = el("div", t.cls ?? "");
    d.append(el("span", "", t.label), el("strong", "", t.value));
    if (t.detail) d.append(el("em", "", t.detail));
    return t.tooltip ? withTooltip(d, t.tooltip) : d;
  }));
}

function ageTile(profile, refAge, overallAge) {
  const age = profile.listeningAge;
  const parts = [];
  if (profile.medianYear) parts.push(`Median ${profile.medianYear}`);
  if (overallAge && overallAge !== age) parts.push(`insgesamt ${overallAge}`);
  if (profile.datedSeconds > 0) parts.push(`${profile.datedShare > 0 && profile.datedShare < 0.01 ? "< 1 %" : percent(profile.datedShare)} datiert`);
  return {
    label: profile.provisional && age ? "Hör-Alter (vorläufig)" : "Hör-Alter", value: age ? `${age} Jahre` : "–", cls: "age",
    detail: age ? parts.join(" · ") : "noch keine Erscheinungsjahre",
    tooltip: AGE_HINT(refAge),
  };
}

function renderSpotify(sp) {
  const hasData = sp.allTime.seconds > 0;
  $("spotify-section").hidden = !sp.connected && !hasData;
  if ($("spotify-section").hidden) return;

  const age = sp.week.profile.listeningAge;
  $("spotify-week-summary").textContent = sp.week.trackCount > 0
    ? `${nf.format(sp.week.trackCount)} Songs · ${durationShort(sp.week.seconds)} in 7 Tagen${age ? ` · Hör-Alter ${age}` : ""}` : "";
  renderBars($("spotify-tracks"), spotifyTracks(sp.week.tracks), "Diese Woche noch nichts gehört.");
  renderBars($("spotify-artists"), spotifyArtists(sp.week.artists), "Diese Woche noch nichts gehört.");
  renderBars($("spotify-genres"), spotifyGenres(sp.week.profile.genres), "Noch keine Genre-Daten.");

  const all = sp.allTime;
  $("spotify-since").textContent = `seit Wrapped ${all.wrappedYear} · ${all.wrappedDate}`;
  kpiTiles($("spotify-kpis"), [
    { label: "Hörzeit", value: durationShort(all.seconds), detail: `${nf.format(Math.floor(all.seconds / 60))} Minuten` },
    { label: "Songs", value: nf.format(all.trackCount) },
    { label: "Künstler", value: nf.format(all.artistCount) },
    { label: "Ø pro Hör-Tag", value: durationShort(all.avgPerDay), detail: `${nf.format(all.dayCount)} Hör-Tage` },
    ageTile(all.profile, sp.reminiscenceAge, all.overallAge),
  ]);
  renderBars($("spotify-all-tracks"), spotifyTracks(all.tracks), "Seit dem Wrapped-Release noch nichts gehört.");
  renderBars($("spotify-all-artists"), spotifyArtists(all.artists), "Seit dem Wrapped-Release noch nichts gehört.");
  renderBars($("spotify-all-genres"), spotifyGenres(all.profile.genres), "Noch keine Genre-Daten.");
  renderBars($("spotify-all-decades"), all.profile.decades.map((d) => ({ label: d.name, seconds: d.seconds, color: "var(--series-1)" })), "Noch keine Erscheinungsjahre.");

  const m = sp.meta;
  $("spotify-meta").textContent = m.total > 0 && m.resolved < m.total
    ? `Erscheinungsjahr & Genres: ${nf.format(m.resolved)} von ${nf.format(m.total)} Songs geprüft – der Rest wird im Hintergrund nachgetragen (etwa 4 pro Minute).`
    : "";
  if (snapOffset === 0) loadSnapshot(); // laufende Woche mit aktualisieren
}

let snapOffset = 0;
let snapRequest = 0;
async function loadSnapshot() {
  const id = ++snapRequest;
  try {
    const w = await api(`/api/spotify-week?offset=${snapOffset}`);
    if (id !== snapRequest) return; // inzwischen weitergeblättert
    $("snap-label").textContent = `KW ${w.week} · ${w.from} – ${w.to}${w.running ? " (läuft)" : ""}`;
    $("snap-next").disabled = w.offset >= 0;
    kpiTiles($("snap-kpis"), [
      { label: "Hörzeit", value: durationShort(w.seconds), detail: `${nf.format(Math.floor(w.seconds / 60))} Minuten` },
      { label: "Songs", value: nf.format(w.trackCount) },
      { label: "Künstler", value: nf.format(w.artistCount) },
      ageTile(w.profile, snapshot?.spotify?.reminiscenceAge ?? 16),
    ]);
    const none = "In dieser Woche nichts gehört.";
    renderBars($("snap-tracks"), spotifyTracks(w.tracks), none);
    renderBars($("snap-artists"), spotifyArtists(w.artists), none);
    renderBars($("snap-genres"), spotifyGenres(w.profile.genres), w.seconds > 0 ? "Noch keine Genre-Daten." : none);
  } catch (e) {
    if (id === snapRequest) $("snap-label").textContent = `Fehler: ${e.message}`;
  }
}
$("snap-prev").addEventListener("click", () => { snapOffset = Math.max(snapOffset - 1, -520); loadSnapshot(); });
$("snap-next").addEventListener("click", () => { snapOffset = Math.min(snapOffset + 1, 0); loadSnapshot(); });

function renderStatus(s, nowPlaying) {
  const pill = $("status-pill");
  pill.classList.toggle("paused", s.status.paused);
  $("status-text").textContent = s.status.paused ? "Erfassung pausiert"
    : s.status.currentApp ? `Erfasst: ${s.status.currentApp}` : "Erfassung läuft";
  $("meeting-pill").hidden = !s.status.meeting;
  $("meeting-text").textContent = s.status.meeting ? `Im Meeting (${s.status.meeting})` : "";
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
  renderTimeline(s.timeline);
  renderLimits(s);
  renderGoals(s);
  renderProjects(s.projectsWeek);
  renderActivity(s.activity);
  renderHeatmap(s.heatmap);
  renderSpotify(s.spotify);
  $("achievements").replaceChildren(...s.achievements.map((a) =>
    withTooltip(el("span", `achievement${a.unlocked ? "" : " locked"}`, `${a.icon} ${a.label}`), `${a.description}${a.unlocked ? " ✓" : " – noch offen"}`)));
}

// ------------------------------------------------------------------ Daten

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
$("review-link").href = `rueckblick.html?token=${encodeURIComponent(TOKEN)}`;
$("range-form").addEventListener("submit", showRange);

const today = new Date();
const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
$("range-to").value = iso(today);
$("range-from").value = iso(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 29));

refresh();
setInterval(refresh, REFRESH_MS);
