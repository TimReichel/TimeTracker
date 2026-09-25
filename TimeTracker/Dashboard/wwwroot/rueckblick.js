"use strict";

// Monats-/Jahresrückblick. Helfer (Token, Formatierung, Balken, Tooltip, API) aus shared.js.

const FOOTBALL_PITCH_METERS = 105;
const state = { period: "month", offset: 0 };

const monthDay = (iso) => new Date(iso + "T12:00:00").toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long" });
const plural = (n, one, many) => `${nf.format(n)} ${n === 1 ? one : many}`;

function hoursOnly(seconds) {
  const h = seconds / 3600;
  return h >= 10 ? `${nf.format(Math.round(h))} Std.` : durationShort(seconds);
}

function renderHero(r) {
  $("period-label").textContent = r.label;
  $("hero-total").textContent = hoursOnly(r.activeSeconds);

  const text = $("hero-text");
  text.replaceChildren();
  if (!r.activeSeconds) return;
  const parts = [`aktive Zeit an ${plural(r.activeDays, "Tag", "Tagen")}`];
  if (r.previousActiveSeconds > 0) {
    const delta = (r.activeSeconds - r.previousActiveSeconds) / r.previousActiveSeconds;
    parts.push(`${delta >= 0 ? "+" : "−"}${percent(Math.abs(delta))} gegenüber ${r.period === "year" ? "dem Vorjahr" : "dem Vormonat"}`);
  }
  if (!r.canGoForward) parts.push(r.period === "year" ? "das Jahr läuft noch" : "der Monat läuft noch");
  text.textContent = parts.join(" · ");
}

function renderApps(r) {
  const top = r.topApps[0];
  $("top-app").textContent = top ? top.name : "–";
  $("top-app-detail").textContent = top
    ? `${duration(top.seconds)} · ${percent(top.seconds / Math.max(r.activeSeconds, 1))} deiner aktiven Zeit · ${top.category}`
    : "";
  renderBars($("top-apps"), r.topApps.slice(1).map((a) => ({ label: a.name, sub: a.category, seconds: a.seconds })), "");
}

function renderCategories(r) {
  const total = r.categories.reduce((s, c) => s + c.seconds, 0);
  const top = r.categories[0];
  $("top-category").textContent = top ? `${top.name} · ${percent(top.seconds / total)}` : "–";

  $("category-bar").replaceChildren(...r.categories.map((c) => {
    const seg = el("div");
    seg.style.flex = `${c.seconds} 1 0`;
    seg.style.background = catColor(c);
    return withTooltip(seg, `${c.name}\n${duration(c.seconds)} · ${percent(c.seconds / total)}`);
  }));
  $("category-legend").replaceChildren(...r.categories.slice(0, 6).map((c) => {
    const li = el("li");
    const sw = el("span", "swatch");
    sw.style.background = catColor(c);
    li.append(sw, el("span", "", c.name), el("span", "val", durationShort(c.seconds)), el("span", "share", percent(c.seconds / total)));
    return li;
  }));
}

function renderHours(r) {
  const hours = r.hours;
  const max = Math.max(...hours, 1);
  if (r.productiveHour === null) {
    $("productive-hour").textContent = "–";
    $("productive-detail").textContent = "Die Stundenverteilung kommt aus der Zeitleiste – die wird erst seit Version 2.1 aufgezeichnet.";
  } else {
    const h = r.productiveHour;
    $("productive-hour").textContent = `${String(h).padStart(2, "0")}–${String(h + 1).padStart(2, "0")} Uhr`;
    $("productive-detail").textContent = `${duration(hours[h])} aktiv in dieser Stunde (ohne Unterhaltung)`;
  }
  $("hours").replaceChildren(...hours.map((seconds, h) => {
    const bar = el("div", seconds === 0 ? "zero" : h === r.productiveHour ? "peak" : "");
    bar.style.height = `${Math.max((seconds / max) * 100, 2)}%`;
    return withTooltip(bar, `${String(h).padStart(2, "0")}:00–${String(h + 1).padStart(2, "0")}:00\n${duration(seconds)}`);
  }));
}

function renderDays(r) {
  $("busiest-day").textContent = r.busiestDay ? monthDay(r.busiestDay.date) : "–";
  $("busiest-detail").textContent = r.busiestDay ? `${duration(r.busiestDay.seconds)} aktiv – mehr als an jedem anderen Tag` : "";
  $("active-days").textContent = nf.format(r.activeDays);
  $("longest-streak").textContent = plural(r.longestStreak, "Tag", "Tage");
  $("avg-day").textContent = durationShort(r.avgPerActiveDay);
}

function renderMusic(m) {
  $("story-music").hidden = !m.topTrack;
  if (!m.topTrack) return;
  $("top-track").textContent = m.topTrack.name;
  $("top-track-detail").textContent = `${m.topTrack.artist} · ${duration(m.topTrack.seconds)} gehört`;
  $("top-artist").textContent = m.topArtist?.name ?? "–";
  $("music-time").textContent = durationShort(m.seconds);
  $("track-count").textContent = nf.format(m.trackCount);
}

function renderInput(a) {
  $("keystrokes").textContent = nf.format(a.keystrokes);
  $("clicks").textContent = nf.format(a.clicks);
  $("distance").textContent = distance(a.distanceMeters);
  const pitches = a.distanceMeters / FOOTBALL_PITCH_METERS;
  $("distance-fun").textContent = pitches >= 1 ? `≈ ${nf.format(Math.round(pitches))}` : "–";
}

function renderProjects(r) {
  const assigned = r.projects.filter((p) => p.name !== "(ohne Projekt)");
  $("story-projects").hidden = assigned.length === 0;
  if (!assigned.length) return;
  $("top-project").textContent = assigned[0].name;
  // "(ohne Projekt)" würde die Projektbalken stauchen - nur als Text darunter.
  renderBars($("projects"), assigned.map((p) => ({ label: p.name, seconds: p.seconds })));
  const unassigned = r.projects.find((p) => p.name === "(ohne Projekt)");
  if (unassigned) $("projects").append(el("p", "muted small", `Ohne Projekt: ${durationShort(unassigned.seconds)}`));
}

function renderGoals(r) {
  $("story-goals").hidden = !r.hasGoals;
  if (!r.hasGoals) return;
  $("goal-days").textContent = plural(r.goalDays, "Tag", "Tage");
  $("goal-detail").textContent = r.activeDays > 0
    ? `an denen du alle Tagesziele erreicht hast – ${percent(r.goalDays / r.activeDays)} deiner aktiven Tage`
    : "an denen du alle Tagesziele erreicht hast";
}

function render(r) {
  renderHero(r);
  const hasData = r.activeSeconds > 0;
  $("stories").hidden = !hasData;
  $("empty-state").hidden = hasData;
  $("next").disabled = !r.canGoForward;
  document.title = `TimeTracker – Rückblick ${r.label}`;
  if (!hasData) return;

  renderApps(r);
  renderCategories(r);
  renderHours(r);
  renderDays(r);
  renderMusic(r.music);
  renderInput(r.activity);
  renderProjects(r);
  renderGoals(r);
}

let lastReview = null;

async function load() {
  try {
    const r = await api(`/api/review?period=${state.period}&offset=${state.offset}`);
    if (r.error) throw new Error(r.error);
    lastReview = r;
    $("error-banner").hidden = true;
    render(r);
  } catch (err) {
    const banner = $("error-banner");
    banner.hidden = false;
    banner.textContent = TOKEN
      ? `Rückblick konnte nicht geladen werden (${err.message}). Läuft TimeTracker noch?`
      : "Kein Zugriffstoken – bitte den Rückblick über das TimeTracker-Tray-Menü öffnen.";
  }
}

// ------------------------------------------------------------------ Start

applyStoredTheme();
matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => lastReview && render(lastReview));
$("back-link").href = `/?token=${encodeURIComponent(TOKEN)}`;

for (const button of document.querySelectorAll(".segmented button")) {
  button.addEventListener("click", () => {
    state.period = button.dataset.period;
    state.offset = 0;
    document.querySelectorAll(".segmented button").forEach((b) => b.classList.toggle("active", b === button));
    load();
  });
}
$("prev").addEventListener("click", () => { state.offset--; load(); });
$("next").addEventListener("click", () => { if (state.offset < 0) { state.offset++; load(); } });

load();
