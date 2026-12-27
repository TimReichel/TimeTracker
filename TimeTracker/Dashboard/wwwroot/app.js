"use strict";

// Shared helpers (token, formatting, tooltip, bars, API) come from shared.js.
const REFRESH_MS = 15000;
let snapshot = null;
let lastNowPlaying = null;

// ------------------------------------------------------------------ Theme

function applyTheme(theme) {
  if (theme === "auto") delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
  $("theme-select").value = theme;
}

// ------------------------------------------------------------------ Building blocks

/** Donut made of SVG circles with 2px gaps between the segments. */
function renderDonut(categories) {
  const svg = $("donut");
  const ns = "http://www.w3.org/2000/svg";
  const r = 50, c = 2 * Math.PI * r, gap = categories.length > 1 ? 2 : 0;
  const total = categories.reduce((s, x) => s + x.seconds, 0);

  const track = document.createElementNS(ns, "circle");
  Object.entries({ cx: 60, cy: 60, r, fill: "none", "stroke-width": 16 }).forEach(([k, v]) => track.setAttribute(k, v));
  track.style.stroke = "var(--track)"; // var() only works via CSS, not as an SVG attribute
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
  if (!categories.length) return empty(legend, "Nothing tracked yet today.");
  legend.replaceChildren(...categories.map((cat) => {
    const li = el("li");
    const sw = el("span", "swatch");
    sw.style.background = catColor(cat);
    li.append(sw, el("span", "", cat.name), el("span", "val", durationShort(cat.seconds)), el("span", "share", percent(cat.seconds / total)));
    return li;
  }));
}

/** Columns; days: {label, today, tooltip, segments: [{value, cls}]} (bottom -> top) */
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
  hero.append(el("span", "", "Active today"), el("strong", "", durationShort(st.activeToday)));
  if (st.avgPreviousDays > 0) {
    const delta = (st.activeToday - st.avgPreviousDays) / st.avgPreviousDays;
    const small = el("small");
    small.append(el("span", `delta ${delta >= 0 ? "up" : "down"}`, `${delta >= 0 ? "+" : "−"}${percent(Math.abs(delta))}`),
      document.createTextNode(` vs. avg. ${durationShort(st.avgPreviousDays)} of the previous days`));
    hero.append(small);
  }
  tiles.push(hero);

  const tracked = st.activeToday + st.idleToday;
  tiles.push(kpi("Share active", tracked > 0 ? percent(st.activeToday / tracked) : "–", `${durationShort(st.idleToday)} idle`));

  const weekTile = kpi("Last 7 days", durationShort(st.thisWeek), null);
  if (st.lastWeek > 0) {
    const delta = (st.thisWeek - st.lastWeek) / st.lastWeek;
    const small = el("small");
    small.append(el("span", `delta ${delta >= 0 ? "up" : "down"}`, `${delta >= 0 ? "+" : "−"}${percent(Math.abs(delta))}`),
      document.createTextNode(` vs. previous week (${durationShort(st.lastWeek)})`));
    weekTile.append(small);
  }
  tiles.push(weekTile);

  tiles.push(s.streak.hasLimits
    ? kpi("Limit streak", `${s.streak.days} ${s.streak.days === 1 ? "day" : "days"}`, "all daily limits kept")
    : kpi("Top category", s.categoriesWeek[0]?.name ?? "–", s.categoriesWeek[0] ? `${durationShort(s.categoriesWeek[0].seconds)} in 7 days` : null));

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
  badge.textContent = `🔥 ${s.streak.days} ${s.streak.days === 1 ? "day" : "days"} in a row`;
  if (!s.limits.length) return empty(container, "No limits set – set them in TimeTracker → Settings → Daily limits.");

  const colors = Object.fromEntries([...s.categoriesToday, ...s.categoriesWeek].map((c) => [c.name, catColor(c)]));
  container.replaceChildren(...s.limits.map((l) => {
    const limitSec = l.limitMinutes * 60, over = l.used >= limitSec;
    const row = el("div", `limit${over ? " over" : ""}`);
    const head = el("div", "limit-head");
    const name = el("span", "name");
    const sw = el("span", "swatch");
    sw.style.background = colors[l.category] ?? "var(--muted)";
    name.append(sw, el("span", "", l.category));
    head.append(name, el("span", "state", `${durationShort(l.used)} / ${durationShort(limitSec)}${over ? " · exceeded" : ""}`));
    const track = el("div", "limit-track"), fill = el("div", "limit-fill");
    fill.style.width = `${Math.min(l.used / limitSec, 1) * 100}%`;
    track.append(fill);
    row.append(head, track);
    return row;
  }));
}

function renderActivity(a) {
  const tiles = [["Keystrokes", nf.format(a.week.keystrokes)], ["Clicks", nf.format(a.week.clicks)], ["Mouse distance", distance(a.week.distanceMeters)]];
  $("activity-kpis").replaceChildren(...tiles.map(([label, value]) => {
    const d = el("div");
    d.append(el("span", "", label), el("strong", "", value));
    return d;
  }));
  const last = a.days.length - 1;
  renderColumns($("activity-days"), a.days.map((d, i) => ({
    label: d.label, today: i === last,
    tooltip: `${dateLong(d.date)}\nKeystrokes: ${nf.format(d.keystrokes)}\nClicks: ${nf.format(d.clicks)}`,
    segments: [{ value: d.keystrokes, cls: "primary" }, { value: d.clicks, cls: "tertiary" }],
  })));
}

function renderHeatmap(days) {
  const container = $("heatmap");
  const max = Math.max(...days.map((d) => d.active), 1);
  // Columns start on Monday: as many placeholders before the first day as needed.
  const first = new Date(days[0].date + "T12:00:00");
  const pad = (first.getDay() + 6) % 7;
  const cells = Array.from({ length: pad }, () => el("div", "heat pad"));
  for (const d of days) {
    const level = d.active <= 0 ? 0 : Math.ceil((d.active / max) * 5);
    cells.push(withTooltip(el("div", `heat${level ? " l" + level : ""}`), `${dateLong(d.date)}\n${d.active > 0 ? duration(d.active) + " active" : "no activity"}`));
  }
  container.replaceChildren(...cells);

  const legend = $("heat-legend");
  legend.replaceChildren(document.createTextNode("less"), ...[0, 1, 2, 3, 4, 5].map((l) => el("span", `heat${l ? " l" + l : ""}`)), document.createTextNode(" more"));
  const activeDays = days.filter((d) => d.active > 0).length;
  $("heat-summary").textContent = `${activeDays} days with activity · peak ${durationShort(max)}`;
}

/** Course of the day; visible range = full hours around the first/last block (at least 4 h). */
function renderTimeline(blocks) {
  const container = $("timeline"), axis = $("timeline-axis"), legend = $("timeline-legend");
  if (!blocks.length) {
    container.replaceChildren(el("div", "empty timeline-empty", "No timeline yet today."));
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
    return withTooltip(block, `${b.label} · ${duration(b.seconds)}\n${b.idle ? "Idle" : b.process} · ${b.category}${b.title ? "\n" + b.title : ""}`);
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
  badge.textContent = `🎯 ${s.goalStreak.days} ${s.goalStreak.days === 1 ? "day" : "days"} in a row`;
  if (!s.goals.length) return empty(container, "No daily goals set – set them in TimeTracker → Settings → Daily goals (e.g. at least 1 h Learning).");

  const colors = Object.fromEntries([...s.categoriesToday, ...s.categoriesWeek].map((c) => [c.name, catColor(c)]));
  container.replaceChildren(...s.goals.map((g) => {
    const goalSec = g.goalMinutes * 60, met = g.used >= goalSec;
    const row = el("div", `limit${met ? " met" : ""}`);
    const head = el("div", "limit-head");
    const name = el("span", "name");
    const sw = el("span", "swatch");
    sw.style.background = colors[g.category] ?? "var(--muted)";
    name.append(sw, el("span", "", g.category));
    head.append(name, el("span", "state", met ? `${durationShort(g.used)} · done ✓` : `${durationShort(g.used)} / ${durationShort(goalSec)}`));
    const track = el("div", "limit-track"), fill = el("div", "limit-fill");
    fill.style.width = `${Math.min(g.used / goalSec, 1) * 100}%`;
    track.append(fill);
    row.append(head, track);
    return row;
  }));
}

function renderProjects(p) {
  const container = $("projects-week");
  if (!p.hasRules) return empty(container, "No project rules – create them in TimeTracker → Settings → Projects.");
  // "(no project)" is usually the largest item and would squash the project bars - only as text.
  const assigned = p.items.filter((x) => x.name !== "(no project)");
  const unassigned = p.items.find((x) => x.name === "(no project)");
  renderBars(container, assigned.map((x) => ({ label: x.name, seconds: x.seconds })), "No rule matched in the last 7 days.");
  if (unassigned) container.append(el("p", "muted small", `No project: ${durationShort(unassigned.seconds)}`));
}

const spotifyTracks = (list) => list.map((t) => ({ label: t.name, sub: t.artist, seconds: t.seconds, color: "var(--series-1)" }));
const spotifyArtists = (list) => list.map((a) => ({ label: a.name, seconds: a.seconds, color: "var(--series-3)" }));
const spotifyGenres = (list) => list.map((g) => ({ label: g.name, seconds: g.seconds, color: "var(--series-genre)" }));
const AGE_HINT = (refAge) => `Listening age: our own estimate, not Spotify's formula.\nCalculation: reference year − median release year (weighted by listening time) + ${refAge}.\nIdea: the music you listen to at ~${refAge} shapes you the most.`;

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
  if (overallAge && overallAge !== age) parts.push(`overall ${overallAge}`);
  if (profile.datedSeconds > 0) parts.push(`${profile.datedShare > 0 && profile.datedShare < 0.01 ? "< 1%" : percent(profile.datedShare)} dated`);
  return {
    label: profile.provisional && age ? "Listening age (provisional)" : "Listening age", value: age ? `${age} years` : "–", cls: "age",
    detail: age ? parts.join(" · ") : "no release years yet",
    tooltip: AGE_HINT(refAge),
  };
}

function renderSpotify(sp) {
  const hasData = sp.allTime.seconds > 0;
  $("spotify-section").hidden = !sp.connected && !hasData;
  if ($("spotify-section").hidden) return;

  const age = sp.week.profile.listeningAge;
  $("spotify-week-summary").textContent = sp.week.trackCount > 0
    ? `${nf.format(sp.week.trackCount)} songs · ${durationShort(sp.week.seconds)} in 7 days${age ? ` · listening age ${age}` : ""}` : "";
  renderBars($("spotify-tracks"), spotifyTracks(sp.week.tracks), "Nothing played this week yet.");
  renderBars($("spotify-artists"), spotifyArtists(sp.week.artists), "Nothing played this week yet.");
  renderBars($("spotify-genres"), spotifyGenres(sp.week.profile.genres), "No genre data yet.");

  const all = sp.allTime;
  $("spotify-since").textContent = `since Wrapped ${all.wrappedYear} · ${all.wrappedDate}`;
  kpiTiles($("spotify-kpis"), [
    { label: "Listening time", value: durationShort(all.seconds), detail: `${nf.format(Math.floor(all.seconds / 60))} minutes` },
    { label: "Songs", value: nf.format(all.trackCount) },
    { label: "Artists", value: nf.format(all.artistCount) },
    { label: "Avg. per listening day", value: durationShort(all.avgPerDay), detail: `${nf.format(all.dayCount)} listening days` },
    ageTile(all.profile, sp.reminiscenceAge, all.overallAge),
  ]);
  renderBars($("spotify-all-tracks"), spotifyTracks(all.tracks), "Nothing played since the Wrapped release yet.");
  renderBars($("spotify-all-artists"), spotifyArtists(all.artists), "Nothing played since the Wrapped release yet.");
  renderBars($("spotify-all-genres"), spotifyGenres(all.profile.genres), "No genre data yet.");
  renderBars($("spotify-all-decades"), all.profile.decades.map((d) => ({ label: d.name, seconds: d.seconds, color: "var(--series-1)" })), "No release years yet.");

  const m = sp.meta;
  $("spotify-meta").textContent = m.total > 0 && m.resolved < m.total
    ? `Release year & genres: ${nf.format(m.resolved)} of ${nf.format(m.total)} songs checked – the rest is filled in in the background (about 4 per minute).`
    : "";
  if (snapOffset === 0) loadSnapshot(); // also refresh the running week
}

let snapOffset = 0;
let snapRequest = 0;
async function loadSnapshot() {
  const id = ++snapRequest;
  try {
    const w = await api(`/api/spotify-week?offset=${snapOffset}`);
    if (id !== snapRequest) return; // paged on in the meantime
    $("snap-label").textContent = `Week ${w.week} · ${w.from} – ${w.to}${w.running ? " (running)" : ""}`;
    $("snap-next").disabled = w.offset >= 0;
    kpiTiles($("snap-kpis"), [
      { label: "Listening time", value: durationShort(w.seconds), detail: `${nf.format(Math.floor(w.seconds / 60))} minutes` },
      { label: "Songs", value: nf.format(w.trackCount) },
      { label: "Artists", value: nf.format(w.artistCount) },
      ageTile(w.profile, snapshot?.spotify?.reminiscenceAge ?? 16),
    ]);
    const none = "Nothing played this week.";
    renderBars($("snap-tracks"), spotifyTracks(w.tracks), none);
    renderBars($("snap-artists"), spotifyArtists(w.artists), none);
    renderBars($("snap-genres"), spotifyGenres(w.profile.genres), w.seconds > 0 ? "No genre data yet." : none);
  } catch (e) {
    if (id === snapRequest) $("snap-label").textContent = `Error: ${e.message}`;
  }
}
$("snap-prev").addEventListener("click", () => { snapOffset = Math.max(snapOffset - 1, -520); loadSnapshot(); });
$("snap-next").addEventListener("click", () => { snapOffset = Math.min(snapOffset + 1, 0); loadSnapshot(); });

function renderStatus(s, nowPlaying) {
  const pill = $("status-pill");
  pill.classList.toggle("paused", s.status.paused);
  $("status-text").textContent = s.status.paused ? "Tracking paused"
    : s.status.currentApp ? `Tracking: ${s.status.currentApp}` : "Tracking running";
  $("meeting-pill").hidden = !s.status.meeting;
  $("meeting-text").textContent = s.status.meeting ? `In a meeting (${s.status.meeting})` : "";
  $("now-playing").hidden = !nowPlaying?.playing;
  $("now-playing-text").textContent = nowPlaying?.playing ? `${nowPlaying.track} – ${nowPlaying.artist}` : "";
}

function render(s, nowPlaying) {
  $("date-label").textContent = s.todayLabel;
  $("updated-at").textContent = `Updated ${s.generatedAt}`;
  renderStatus(s, nowPlaying);
  renderKpis(s);
  $("donut-total").textContent = durationShort(s.status.activeToday);
  renderDonut(s.categoriesToday);
  renderBars($("apps-today"), s.appsToday.map((a) => ({ label: a.name, sub: a.category, seconds: a.seconds })), "No applications tracked yet today.");
  renderColumns($("trend"), s.trend.map((d, i) => ({
    label: d.label, today: i === s.trend.length - 1,
    tooltip: `${dateLong(d.date)}\nActive: ${duration(d.active)}\nIdle: ${duration(d.idle)}`,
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
    withTooltip(el("span", `achievement${a.unlocked ? "" : " locked"}`, `${a.icon} ${a.label}`), `${a.description}${a.unlocked ? " ✓" : " – still open"}`)));
}

// ------------------------------------------------------------------ Data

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
      ? `The data could not be loaded (${err.message}). Is TimeTracker still running?`
      : "No access token – please open the dashboard from the TimeTracker tray menu.";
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
    renderBars($("range-categories"), data.categories.map((c) => ({ label: c.name, seconds: c.seconds, color: catColor(c) })), "No data in this period.");
    renderBars($("range-apps"), data.apps.map((a) => ({ label: a.name, seconds: a.seconds })), "No data in this period.");
  } catch (err) {
    $("range-results").hidden = true;
    $("range-hint").textContent = err.message;
  }
}

// ------------------------------------------------------------------ Start

applyTheme(storedTheme());
$("theme-select").addEventListener("change", (e) => {
  try { localStorage.setItem(THEME_KEY, e.target.value); } catch { /* private mode */ }
  applyTheme(e.target.value);
  if (snapshot) render(snapshot, lastNowPlaying); // category colours depend on the mode
});
matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => snapshot && render(snapshot, lastNowPlaying));
$("print-button").addEventListener("click", () => print());
$("review-link").href = `review.html?token=${encodeURIComponent(TOKEN)}`;
$("range-form").addEventListener("submit", showRange);

const today = new Date();
const iso = (d) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
$("range-to").value = iso(today);
$("range-from").value = iso(new Date(today.getFullYear(), today.getMonth(), today.getDate() - 29));

refresh();
setInterval(refresh, REFRESH_MS);
