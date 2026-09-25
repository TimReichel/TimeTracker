"use strict";

// Gemeinsame Bausteine für Dashboard (app.js) und Rückblick (rueckblick.js).

// Zugriffstoken kommt aus der URL (vom Tray-Menü geöffnet) und geht als Header an die API.
const TOKEN = new URLSearchParams(location.search).get("token") ?? "";
const $ = (id) => document.getElementById(id);
const nf = new Intl.NumberFormat("de-DE");
const nf2 = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 2, minimumFractionDigits: 2 });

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
/** Gespeichertes Theme ohne Auswahlfeld anwenden (Rückblick). */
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

// ------------------------------------------------------------------ Daten

async function api(path) {
  const response = await fetch(path, { headers: { "X-TimeTracker-Token": TOKEN }, cache: "no-store" });
  const body = await response.json();
  if (!response.ok) throw new Error(body.error ?? `HTTP ${response.status}`);
  return body;
}

