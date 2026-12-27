"use strict";

// Shared building blocks for the dashboard (app.js) and the review (review.js).

// The access token comes from the URL (opened from the tray menu) and goes to the API as a header.
const TOKEN = new URLSearchParams(location.search).get("token") ?? "";
const $ = (id) => document.getElementById(id);
const LOCALE = "en-US";
const nf = new Intl.NumberFormat(LOCALE);
const nf2 = new Intl.NumberFormat(LOCALE, { maximumFractionDigits: 2, minimumFractionDigits: 2 });

// ------------------------------------------------------------------ Formatting

function duration(seconds) {
  seconds = Math.max(0, Math.round(seconds));
  const h = Math.floor(seconds / 3600), m = Math.floor((seconds % 3600) / 60), s = seconds % 60;
  return h > 0 ? `${h} h ${m} min` : `${m} min ${s} s`;
}
function durationShort(seconds) {
  seconds = Math.max(0, Math.round(seconds));
  const h = Math.floor(seconds / 3600), m = Math.floor((seconds % 3600) / 60);
  return h > 0 ? `${h}:${String(m).padStart(2, "0")} h` : `${m} min`;
}
const distance = (m) => (m >= 1000 ? `${nf2.format(m / 1000)} km` : `${nf.format(Math.round(m))} m`);
const percent = (f) => `${nf.format(Math.round(f * 100))}%`;
const dateLong = (iso) => new Date(iso + "T12:00:00").toLocaleDateString(LOCALE, { weekday: "long", day: "numeric", month: "long", year: "numeric" });

// ------------------------------------------------------------------ DOM helpers (textContent only - names/titles are foreign data)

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
/** Apply the stored theme without a select box (review). */
function applyStoredTheme() {
  const theme = storedTheme();
  if (theme === "auto") delete document.documentElement.dataset.theme;
  else document.documentElement.dataset.theme = theme;
}
function isDark() {
  const t = document.documentElement.dataset.theme;
  if (t === "dark" || t === "retro") return true;
  if (t === "light") return false;
  return matchMedia("(prefers-color-scheme: dark)").matches;
}
const catColor = (c) => (isDark() ? c.color.dark : c.color.light);

// ------------------------------------------------------------------ Tooltip (one shared layer for all charts)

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

// ------------------------------------------------------------------ Building blocks

/** Balkenliste. rows: {label, sub?, seconds, color?} */
function renderBars(container, rows, emptyText = "No data yet.") {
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
    return withTooltip(row, `${r.label}${r.sub ? "\n" + r.sub : ""}\n${duration(r.seconds)} · ${percent(r.seconds / Math.max(total, 1))} of the list`);
  }));
}

// ------------------------------------------------------------------ Data

async function api(path) {
  const response = await fetch(path, { headers: { "X-TimeTracker-Token": TOKEN }, cache: "no-store" });
  const body = await response.json();
  if (!response.ok) throw new Error(body.error ?? `HTTP ${response.status}`);
  return body;
}

