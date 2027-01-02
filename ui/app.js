import { t, num, size, duration, ago, setLang, getLang } from "./i18n.js";

const { invoke, convertFileSrc } = window.__TAURI__.core;
const { listen } = window.__TAURI__.event;
const L = window.L;
const $ = (id) => document.getElementById(id);

/* ---------- small helpers ---------- */

// Builds an element. Text is always inserted as text, so file names cannot inject markup.
function h(tag, props = {}, ...kids) {
  const [name, ...classes] = tag.split(".");
  const el = document.createElement(name || "div");
  if (classes.length) el.className = classes.join(" ");
  for (const [k, v] of Object.entries(props)) {
    if (k.startsWith("on")) { if (v) el.addEventListener(k.slice(2), v); }
    else if (k in el && k !== "list") el[k] = v;
    else if (v !== false && v != null) el.setAttribute(k, v);
  }
  el.append(...kids.flat(Infinity).filter((k) => k != null && k !== false));
  return el;
}

const icons = {
  check: "M5 13l5 5L20 7",
  alert: "M12 5v9M12 18.5v.5",
  star: "M12 3.5l2.6 5.4 5.9.8-4.3 4.1 1 5.9-5.2-2.8-5.2 2.8 1-5.9L3.5 9.7l5.9-.8z",
  reload: "M20 12a8 8 0 1 1-2.4-5.7M20 3v4.5h-4.5",
  gear: "M4 7h10M18 7h2M4 17h2M10 17h10M14 4.5v5M10 14.5v5",
  twist: "M8 4l8 8-8 8",
  help: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM9.5 9.5a2.5 2.5 0 1 1 3.5 2.3c-.6.3-1 .9-1 1.6v.6M12 17v.01",
  phone: "M8 3h8a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H8a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zM11 18h2",
  pin: "M12 21s-7-6.2-7-11.5a7 7 0 0 1 14 0C19 14.8 12 21 12 21zM12 7.5v4",
  grow: "M14 4h6v6M20 4l-7 7M10 20H4v-6M4 20l7-7",
  map: "M9 4L3 6.5v13L9 17l6 3 6-2.5v-13L15 7zM9 4v13M15 7v13",
  clock: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM12 7v5l3.5 2",
  cross: "M7 7l10 10M17 7L7 17",
  undo: "M8 5L4 9l4 4M4 9h10a5.5 5.5 0 0 1 0 11h-3",
  redo: "M16 5l4 4-4 4M20 9H10a5.5 5.5 0 0 0 0 11h3",
  left: "M15 5l-7 7 7 7",
  right: "M9 5l7 7-7 7",
  find: "M10.5 17a6.5 6.5 0 1 0 0-13 6.5 6.5 0 0 0 0 13zM15.5 15.5L20 20",
  shrink: "M20 10h-6V4M14 10l6-6M4 14h6v6M10 14l-6 6",
  photo: "M4 5h16v14H4zM4 16l5-5 4 4 2-2 5 5",
  filter: "M4 5h16l-6 7.5V19l-4 1.5v-8z",
  flag: "M5 21V4h12l-2.5 4 2.5 4H5",
  folder: "M3.5 6.5a1 1 0 0 1 1-1h5l2 2.5h8a1 1 0 0 1 1 1V18a1 1 0 0 1-1 1h-15a1 1 0 0 1-1-1z",
  down: "M6 9l6 6 6-6",
  grid: "M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z",
  up: "M12 19V5M6 11l6-6 6 6",
  play: "M8 5.5v13l10.5-6.5z",
  list: "M9 6h11M9 12h11M9 18h11M4 6h1M4 12h1M4 18h1",
  plus: "M12 5v14M5 12h14",
  pencil: "M4 20l1-4.5L16 4.5l3.5 3.5L8.5 19zM14 7l3.5 3.5",
  wrench: "M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.77-3.77a6 6 0 0 1-7.94 7.94l-6.91 6.91a2.12 2.12 0 0 1-3-3l6.91-6.91a6 6 0 0 1 7.94-7.94z",
  copyright: "M12 21a9 9 0 1 0 0-18 9 9 0 0 0 0 18zM14.8 9.6a3.5 3.5 0 1 0 0 4.8",
  person: "M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM4.5 20.5a7.5 7.5 0 0 1 15 0",
  text: "M5 6h14M5 11h14M5 16h9",
  tag: "M3.5 12.5V4.5a1 1 0 0 1 1-1h8l8 8-9 9zM8 8h.01",
  shield: "M12 3l7.5 3v5.5c0 4.5-3.2 8-7.5 9.5-4.3-1.5-7.5-5-7.5-9.5V6zM8.5 12l2.5 2.5 4.5-5",
  sortUp: "M8 19V5M4 9l4-4 4 4M14 8h6M14 12h5M14 16h4",
  sortDown: "M8 5v14M4 15l4 4 4-4M14 8h4M14 12h5M14 16h6",
};
const isWindows = navigator.userAgent.includes("Windows");
function icon(name) {
  const ns = "http://www.w3.org/2000/svg";
  const s = document.createElementNS(ns, "svg");
  s.setAttribute("viewBox", "0 0 24 24");
  s.setAttribute("aria-hidden", "true");
  const p = document.createElementNS(ns, "path");
  for (const [k, v] of Object.entries({ d: icons[name], fill: "none", stroke: "currentColor", "stroke-width": 2, "stroke-linecap": "round", "stroke-linejoin": "round" })) p.setAttribute(k, v);
  s.append(p);
  return s;
}

const iconButton = (name, label, onclick, pressed) => h("button.icon", { type: "button", title: label, "aria-label": label, "aria-pressed": pressed == null ? null : String(pressed), onclick }, icon(name));
const segment = (options, value, pick, label) => h("div.seg", { role: "group", "aria-label": label },
  options.map(([v, text]) => h("button", { type: "button", "aria-pressed": String(v === value), onclick: () => v !== value && pick(v) }, text)));

const errorText = (e) => (e?.code ? t("e_" + e.code, e) : t("e_internal", { text: String(e) }));
const problemText = (i) => t("p_" + i.code, i);
const baseName = (path) => path.split(/[\\/]/).filter(Boolean).pop() ?? path;
/** The folder of a file, written as the core writes it. */
const dirOf = (path) => path.slice(0, Math.max(path.lastIndexOf("/"), path.lastIndexOf("\\")));
const sameDir = (a, b) => a.replace(/[\\/]+$/, "") === b.replace(/[\\/]+$/, "");
const place = (p) => `${+p.lat.toFixed(6)}, ${+p.lon.toFixed(6)}`;

function dialog(kind, ...content) {
  return new Promise((done) => {
    const d = h("dialog" + kind, { onclose: () => { d.remove(); done(d.returnValue); } });
    d.append(...content.flat().filter(Boolean).map((c) => (typeof c === "function" ? c(d) : c)));
    document.body.append(d);
    d.showModal();
  });
}
const ask = async (title, text, yes, no, danger) => "yes" === await dialog("", h("h2", {}, title), h("p.dim", {}, text), (d) =>
  h("div.actions", {}, h("button.btn", { onclick: () => d.close("no") }, no), h("button.btn" + (danger ? ".danger" : ""), { onclick: () => d.close("yes") }, yes)));
const failed = (e) => {
  logProblem(e);
  return dialog("", h("h2", {}, t("failed")), h("p", {}, errorText(e)),
    (d) => h("div.actions", {}, h("button.btn", { onclick: () => { d.close(); reportProblem(); } }, t("rp_button")), h("button.btn.primary", { autofocus: true, onclick: () => d.close() }, "OK")));
};

/* ---------- reporting a problem ---------- */

/** The last errors of this run, for a report. Names of files are taken out before anything is shown or sent. */
const problems = [];
function logProblem(e, where = "") {
  const text = e?.code ? `${e.code}${e.text ? ": " + e.text : ""}` : String(e?.stack || e?.message || e);
  problems.push(`${new Date().toISOString().slice(11, 19)} ${where ? where + " " : ""}${text}`.slice(0, 600));
  if (problems.length > 20) problems.shift();
}
window.addEventListener("error", (e) => logProblem(e.error || e.message, "window"));
window.addEventListener("unhandledrejection", (e) => logProblem(e.reason, "promise"));

/** A form that becomes a GitHub issue. The browser opens it and the user sends it with an account of their own. */
async function reportProblem(crashed = false) {
  if (document.querySelector("dialog")) return;
  const info = await invoke("report_info", { log: problems }).catch(() => null);
  const title = h("input.rp-title", { type: "text", placeholder: t("rp_titleHint"), "aria-label": t("rp_title"), value: crashed ? t("rp_crashTitle") : "" });
  const what = h("textarea.rp-text", { rows: 5, placeholder: t("rp_whatHint"), "aria-label": t("rp_what") });
  const tech = info ? [
    `Shotcase ${info.version}, ${info.os}`, `WebView ${info.webview || "?"}`, `ExifTool ${info.exiftool || t("s_notFound")}`,
    `${t("rp_lang")} ${getLang()}`,
    ...(info.crash ? ["", "Crash:", info.crash.trim()] : []),
    ...(info.log.length ? ["", "Errors:", ...info.log] : []),
  ].join("\n") : "";
  const details = h("textarea.rp-tech", { rows: 7, spellcheck: false, "aria-label": t("rp_tech") });
  details.value = tech;
  const withTech = h("input", { type: "checkbox", checked: true, onchange: () => (details.hidden = !withTech.checked) });
  const body = () => [what.value.trim() || "…", withTech.checked && details.value.trim() ? "\n\n---\n```\n" + details.value.trim() + "\n```" : ""].join("");
  const error = h("p.rp-error", { role: "alert" });
  await dialog(".report", h("h2", {}, t("rp_heading")), h("p.dim", {}, t("rp_intro")),
    h("label.rp-label", {}, t("rp_title"), title),
    h("label.rp-label", {}, t("rp_what"), what),
    h("label.check", {}, withTech, h("span", {}, t("rp_withTech"))), details,
    h("p.hint", {}, t("rp_privacy")), error,
    (d) => h("div.actions", {},
      h("button.btn", { onclick: () => d.close() }, t("cancel")),
      h("button.btn", { onclick: async () => { await navigator.clipboard?.writeText(`${title.value}\n\n${body()}`).catch(() => {}); note(t("rp_copied")); } }, t("rp_copy")),
      h("button.btn.primary", { id: "rp-send", onclick: async () => {
        if (!title.value.trim()) { error.textContent = t("rp_needTitle"); title.focus(); return; }
        // The whole text stays on the clipboard, in case the address had to cut it short.
        await navigator.clipboard?.writeText(body()).catch(() => {});
        try { await invoke("open_issue", { title: title.value, body: body() }); d.close(); note(t("rp_opened")); } catch (x) { error.textContent = errorText(x); }
      } }, t("rp_send"))));
}

/* ---------- state ---------- */

/** Grows with every edit, so that answers computed before it are not used again. */
let edits = 0;
/** What most answers about the photos depend on; a new plan or new facts are new objects. */
const basis = () => [state.items, state.facts, state.plan, edits, getLang()];
/** Keeps the last answer of `fn` while `deps` gives the same values; thousands of photos make repeating it slow. */
function memo(fn, deps) {
  let last = null, value;
  return () => {
    const d = deps();
    if (last && d.length === last.length && d.every((x, i) => x === last[i])) return value;
    last = d;
    return (value = fn());
  };
}
const vfKey = () => JSON.stringify(Object.values(vf));

let settings, zones, places, version;
/** A newer release to point at, from GitHub; see `checkUpdate`. */
let newer = null;
const state = {
  folder: null, items: [], onlineOnly: 0,
  facts: new Map(), // by path
  plan: new Map(), // by path
  hints: [], zone: null,
  folders: [], // every folder with files: its path and zone
  positions: new Map(), // unsaved: path → place, or null to remove it
  fixes: new Map(), // unsaved: path → what was wrong with the clock
  origin: new Map(), // path → where a suggested position comes from
  keywords: new Map(), // unsaved: path → all keywords the file is to have
  marks: new Map(), // unsaved: path → { rating, flag } the file is to have
  texts: new Map(), // on its way: path → { title, description, rights } the file is to have
  zoneFor: new Set(), // unsaved: files that are to get the zone of their folder
  selected: new Set(), // items
  anchor: null,
  filter: "all",
  reading: false,
  missing: false, // ExifTool
  busy: null,
  note: "",
};

/*
 * Stars, flags, labels, keywords and positions set by hand are written at once (see `writeSoon`). Bulk changes of
 * time, zones and positions found by the phone wait for the review, and only they are "unsaved".
 */
const phonePoint = (f) => state.positions.has(f) && state.origin.has(f);
/** Edits that wait for the review, by file. */
const hasEdit = (f) => phonePoint(f) || state.fixes.has(f) || state.zoneFor.has(f);
const dropEdits = (f) => {
  if (state.origin.has(f)) state.positions.delete(f);
  state.fixes.delete(f); state.origin.delete(f); state.zoneFor.delete(f);
};
const clearEdits = () => { for (const f of state.origin.keys()) state.positions.delete(f); state.fixes.clear(); state.origin.clear(); state.zoneFor.clear(); };
const editedFiles = () => new Set([...state.origin.keys()].filter(phonePoint).concat([...state.fixes.keys(), ...state.zoneFor]));

async function change(c) {
  const now = await invoke("set_settings", { change: c });
  // Sizes still waiting to be saved stay as they are on screen, whatever answer comes first.
  settings = Object.assign(now, unsavedSizes);
}

/* ---------- tabs ---------- */

/**
 * The window works in one of four modes on the open folder: view looks, filters, rates and gives keywords,
 * time is about time zones and clocks, place puts photos on the map, overview sums up what is missing in its subfolders.
 */
/** The photos, or the check of the archive instead of them. There are no tabs: everything about photos is on one screen. */
const MODES = ["view", "overview"];
let mode = "view";
/** Where keywords are edited. */
const KEYWORDS_IN = "view";

/** Switches the tab. */
function setTab(tab) {
  if (state.busy || !$("cover").hidden) return;
  setMode(tab);
}
function setMode(m) {
  if (!MODES.includes(m) || m === mode) return;
  const side = (m === "overview") !== (mode === "overview");
  mode = m;
  document.body.dataset.mode = m;
  state.filter = "all";
  // The overview works with folders, not photos: nothing stays selected under it.
  if (m === "overview") state.selected = new Set();
  change({ mode: m });
  if (side) renderSide();
  renderMain();
  update();
}

/* ---------- sizes the user can change ---------- */

const PANEL = { min: 300, normal: 372 }, THUMB = { min: 110, normal: 158, max: 360, step: 24 };
/** The photos keep at least this much room next to the folders. */
const SIDE = { min: 200, normal: 248, max: 440 };
const sideWidth = () => Math.max(SIDE.min, Math.min(settings.sideWidth || SIDE.normal, SIDE.max));
const roomForPhotos = () => innerWidth - sideWidth() - 340;
const fitPanel = (w) => Math.round(Math.max(PANEL.min, Math.min(w, roomForPhotos())));
const fitThumb = (w) => Math.round(Math.max(THUMB.min, Math.min(w, THUMB.max)));
function sizes() {
  document.body.style.setProperty("--panel-w", (settings.panelWidth || PANEL.normal) + "px");
  document.body.style.setProperty("--side-w", sideWidth() + "px");
  document.body.style.setProperty("--side-split", Math.max(.15, Math.min(settings.sideSplit || .42, .85)));
  document.body.style.setProperty("--thumb", fitThumb(settings.thumbSize || THUMB.normal) + "px");
  const range = document.querySelector(".size input");
  if (range) range.value = settings.thumbSize;
}
let saveSizes;
/** Shows a size at once and remembers it when the user stops changing it. */
let unsavedSizes = {};
function resize(c) {
  Object.assign(settings, c);
  Object.assign(unsavedSizes, c);
  sizes();
  relayout();
  clearTimeout(saveSizes);
  saveSizes = setTimeout(() => { const c = unsavedSizes; unsavedSizes = {}; change(c); }, 400);
}
const thumbBy = (steps) => resize({ thumbSize: fitThumb((settings.thumbSize || THUMB.normal) + steps * THUMB.step) });

function startSplit() {
  const split = $("split");
  split.title = split.ariaLabel = t("panelWidth");
  const set = (w) => {
    if (document.body.classList.contains("wide")) setWide(false);
    resize({ panelWidth: fitPanel(w) });
  };
  split.onpointerdown = (e) => {
    if (e.button !== 0) return;
    e.preventDefault();
    try { split.setPointerCapture(e.pointerId); } catch { /* a pointer that is already gone */ }
    const grab = innerWidth - e.clientX - $("panel").getBoundingClientRect().width;
    document.body.classList.add("splitting");
    split.onpointermove = (m) => set(innerWidth - m.clientX - grab);
    split.onpointerup = split.onpointercancel = () => {
      split.onpointermove = split.onpointerup = split.onpointercancel = null;
      document.body.classList.remove("splitting");
    };
  };
  split.ondblclick = () => set(PANEL.normal);
  split.onkeydown = (e) => {
    const by = { ArrowLeft: 24, ArrowRight: -24 }[e.key];
    if (!by && e.key !== "Home") return;
    e.preventDefault();
    e.stopPropagation();
    set(e.key === "Home" ? PANEL.normal : $("panel").getBoundingClientRect().width + by);
  };
}

/** Drags with the pointer: `move` gets how far the pointer went, `done` runs at the end. */
function dragBy(el, e, move, cursor) {
  if (e.button !== 0) return;
  e.preventDefault();
  try { el.setPointerCapture(e.pointerId); } catch { /* a pointer that is already gone */ }
  const x = e.clientX, y = e.clientY;
  document.body.classList.add("splitting");
  document.body.style.cursor = cursor;
  el.onpointermove = (m) => move(m.clientX - x, m.clientY - y);
  el.onpointerup = el.onpointercancel = () => {
    el.onpointermove = el.onpointerup = el.onpointercancel = null;
    document.body.classList.remove("splitting");
    document.body.style.cursor = "";
  };
}
/** The width of the folders and filters, and how they share its height. */
const sideEdge = h("div.side-edge", { role: "separator", "aria-orientation": "vertical", tabIndex: -1,
  onpointerdown: (e) => { const was = sideWidth(); dragBy(sideEdge, e, (dx) => resize({ sideWidth: Math.max(SIDE.min, Math.min(was + dx, SIDE.max, innerWidth - 700)) }), "col-resize"); },
  ondblclick: () => resize({ sideWidth: SIDE.normal }) });
const sideSplit = h("div.side-split", { role: "separator", "aria-orientation": "horizontal", tabIndex: 0,
  onpointerdown: (e) => {
    const box = side.getBoundingClientRect(), part = side.querySelector(".folders-part").getBoundingClientRect(), room = side.querySelector(".side-parts").getBoundingClientRect().height;
    const was = part.height;
    dragBy(sideSplit, e, (dx, dy) => resize({ sideSplit: Math.max(.15, Math.min((was + dy) / room, .85)) }), "row-resize");
    void box;
  },
  ondblclick: () => resize({ sideSplit: .42 }),
  onkeydown: (e) => {
    const by = { ArrowUp: -.05, ArrowDown: .05 }[e.key];
    if (!by) return;
    e.preventDefault();
    e.stopPropagation();
    resize({ sideSplit: Math.max(.15, Math.min((settings.sideSplit || .42) + by, .85)) });
  } });

const request = () => ({ positions: [...state.positions].map(([f, p]) => [f, p]), addZones: true, zonesFor: [...state.zoneFor], fixes: [...state.fixes], keywords: [...state.keywords], marks: [...state.marks], texts: [...state.texts] });
const plansOf = (item) => item.files.map((f) => state.plan.get(f)).filter(Boolean);
/** The place an item will have; `undefined` while it is not known. */
function pointOf(item) {
  for (const f of item.files) if (state.positions.get(f)) return state.positions.get(f);
  if (item.files.some((f) => state.positions.has(f))) return null;
  const facts = item.files.map((f) => state.facts.get(f)).filter(Boolean);
  return facts.length ? facts.find((f) => f.point)?.point ?? null : undefined;
}
const changesPoint = (p) => p.point.state === "set" || p.point.state === "remove";
const changesKeywords = (p) => p.keywords?.state === "set";
const changesMark = (p) => p.mark?.state === "set";
/** Changes that wait for the review; the others are written at once. */
const waits = (p) => p.zone.state === "add" || p.zone.state === "fix" || (changesPoint(p) && state.origin.has(p.path));
const filters = {
  all: () => true,
  zone: (i) => state.facts.has(i.files[0]) && i.files.some((f) => state.facts.get(f)?.offset == null),
  point: (i) => pointOf(i) === null,
  changed: (i) => plansOf(i).some(waits),
  date: (i) => i.files.some((f) => state.facts.has(f) && !state.facts.get(f).taken),
  picked: (i) => markOf(i).flag > 0,
  rejected: (i) => markOf(i).flag < 0,
};
/** The photo has been read, so that a gap is a gap and not a file still being read. */
const known = (i) => i.files.some((f) => state.facts.has(f) && !state.facts.get(f).error);
/** What a photo can lack; the check of the archive, the status line and the filter "Missing" look for those the user chose. */
const lacks = {
  point: (i) => pointOf(i) === null,
  // Without a date there is no time to give a zone to.
  zone: (i) => filters.zone(i) && i.files.some((f) => state.facts.get(f)?.taken) && !plansOf(i).some((p) => p.zone.state === "add" || p.zone.state === "fix"),
  rights: (i) => known(i) && !textsOf(i).rights,
  author: (i) => known(i) && !factOf(i, "author"),
  text: (i) => known(i) && !textsOf(i).title && !textsOf(i).description,
  keywords: (i) => known(i) && !keywordsOf(i).size,
  rating: (i) => known(i) && !markOf(i).rating,
};
/** Everything the check can watch, in the order it shows them; rejected photos are not a gap but are counted too. */
const WATCH = ["point", "zone", "rights", "author", "text", "keywords", "rating", "rejected"];
const watching = () => WATCH.filter((k) => (settings.watch ?? ["point", "zone", "rights"]).includes(k));
const flagOf = (i) => { const f = markOf(i).flag; return f > 0 ? "picked" : f < 0 ? "rejected" : null; };
/** The filter that shows what a click in the status line or in the check asks for. */
const missingView = (k) => (k === "rejected" ? { flag: "rejected" } : k === "all" ? {} : { missing: k });
/** The chips of the tab and the filters, which are the same in every tab, together. */
const visible = memo(() => inOrder(state.items.filter((i) => filters[state.filter](i) && viewMatch(i))), () => [...basis(), state.filter, mode, sortKey(), settings.sortDesc, vfKey()]);

/* ---------- filters, the same in every tab ---------- */

/** What the photos are filtered by; an empty value lets everything through. */
const vf = { name: "", missing: "", flag: "", dayFrom: "", dayTo: "", kind: "", camera: "", lens: "", isoMin: "", isoMax: "", aperture: "", focal: "", shutter: "", stars: "", label: "", keyword: "", point: "",
  length: "", res: "", fps: "", codec: "", hdr: "" };
const clearView = () => Object.keys(vf).forEach((k) => (vf[k] = ""));
/**
 * Filters where several values can be chosen at once, as in Bridge: a photo shows when it has any of them.
 * One value is kept as a text, more as a list. Stars ("3 or more") and the position (with or without) take one value.
 */
const MULTI = new Set(["missing", "flag", "kind", "camera", "lens", "aperture", "shutter", "focal", "label", "keyword", "length", "res", "fps", "codec", "hdr"]);
const picked = (k) => (Array.isArray(vf[k]) ? vf[k] : vf[k] ? [vf[k]] : []);
const isPicked = (k, v) => picked(k).includes(v);
/** A click on a value: adds it to the chosen ones or takes it away; a filter of one value just switches it. */
function toggleValue(k, v) {
  const now = picked(k), on = now.includes(v);
  if (!MULTI.has(k)) return setFilter({ [k]: on ? "" : v });
  const next = on ? now.filter((x) => x !== v) : [...now, v];
  setFilter({ [k]: next.length > 1 ? next : next[0] ?? "" });
}
const factOf = (item, k) => item.files.map((f) => state.facts.get(f)).find((x) => x?.[k] != null)?.[k];
const isVideo = (item) => item.kind.startsWith("video");
const isRaw = (item) => !!item.raw;

/* ---------- videos ---------- */

/** How a video was recorded: seconds, width, height, fps, codec, hdr. */
const videoOf = (item) => (isVideo(item) ? factOf(item, "video") : null) ?? null;
const videoSrc = (path) => convertFileSrc("video/" + path, "pt");
/** `1:15`, `1:02:03`: the length on a thumbnail, as players show it. */
function clock(s) {
  s = Math.round(s);
  const h = Math.floor(s / 3600), m = Math.floor((s % 3600) / 60), sec = String(s % 60).padStart(2, "0");
  return h ? `${h}:${String(m).padStart(2, "0")}:${sec}` : `${m}:${sec}`;
}
/** The filters' groups: how long, how sharp, how smooth, how stored. */
const lengthOf = (v) => v?.seconds == null ? null : v.seconds < 30 ? "short" : v.seconds < 300 ? "mid" : "long";
function resOf(v) {
  if (!v?.width || !v?.height) return null;
  const s = Math.min(v.width, v.height);
  return s >= 4320 ? "8k" : s >= 2160 ? "4k" : s >= 1440 ? "2k" : s >= 1080 ? "fhd" : s >= 720 ? "hd" : "sd";
}
const RES = { "8k": "8K", "4k": "4K", "2k": "2.7K / 1440p", fhd: "Full HD 1080p", hd: "HD 720p", sd: "SD" };
const fpsOf = (v) => (v?.fps ? Math.round(v.fps) : null);
const hdrOf = (v) => (v ? (v.hdr ? "hdr" : "sdr") : null);
/** Whether this engine can show the picture of a codec; null when it cannot tell before trying. */
function playable(codec) {
  const probe = { HEVC: 'video/mp4; codecs="hvc1.2.4.L153.B0"', "H.264": 'video/mp4; codecs="avc1.640028"', AV1: 'video/mp4; codecs="av01.0.08M.08"' }[codec];
  if (codec === "ProRes") return false;
  if (!probe) return null;
  const v = document.createElement("video");
  return !!(v.canPlayType(probe) || window.MediaSource?.isTypeSupported?.(probe));
}
/** Why a video does not play here, and what helps. */
function cannotPlay(p, box) {
  const hevc = p.codec === "HEVC";
  const why = hevc ? t(isWindows ? "v_needHevc" : "v_noHevc") : p.codec === "ProRes" ? t("v_noProRes") : t("v_cannot");
  box.replaceChildren(h("div.no-play", {}, h("p", {}, why),
    h("div.row", {},
      hevc && isWindows ? h("button.btn.small", { type: "button", onclick: () => invoke("get_hevc").catch(failed) }, t("v_getHevc")) : null,
      h("button.btn.small.primary", { type: "button", onclick: () => invoke("open_file", { path: p.path }).catch(failed) }, t("v_openPlayer")))));
}
/** Moving the mouse over a video runs through it, as in Bridge. */
function scrubbing(pic, item) {
  let v = null, timer = 0, want = null, busy = false, bar = null;
  const at = (e) => Math.min(1, Math.max(0, (e.clientX - pic.getBoundingClientRect().left) / pic.clientWidth));
  const seek = () => {
    if (!v || busy || want == null || !v.duration) return;
    busy = true;
    v.currentTime = want * v.duration;
    bar.style.width = want * 100 + "%";
    want = null;
  };
  const stop = () => {
    clearTimeout(timer);
    if (!v) return;
    v.removeAttribute("src");
    v.load();
    v.remove();
    bar.remove();
    v = null;
  };
  pic.addEventListener("pointerenter", (e) => {
    if (e.buttons || item.noPlay || v) return;
    want = at(e);
    clearTimeout(timer);
    timer = setTimeout(() => {
      bar = h("span.scrub-bar");
      v = h("video.scrub", { muted: true, preload: "auto", playsInline: true, disablePictureInPicture: true });
      v.muted = true;
      v.onloadedmetadata = () => {
        // Sound alone: the picture needs a codec that is not here.
        if (!v.videoWidth) { item.noPlay = true; return stop(); }
        seek();
      };
      v.onseeked = () => { busy = false; v?.classList.add("on"); seek(); };
      v.onerror = () => { item.noPlay = true; stop(); };
      v.src = videoSrc(item.files[0]);
      pic.append(v, bar);
    }, 180);
  });
  pic.addEventListener("pointermove", (e) => {
    if (e.buttons) return stop();
    want = at(e);
    seek();
  });
  pic.addEventListener("pointerleave", stop);
  pic.addEventListener("pointerdown", stop);
}
const apertureText = (a) => "f/" + +a.toFixed(1);
const focalText = (f) => +f.toFixed(1) + " mm";
/** `1/250` as seconds, for the order of shutter speeds. */
const seconds = (s) => { const [a, b] = String(s).split("/"); return b ? a / b : +a; };
const names = new WeakMap();
/** The name of a photo and of its files, as the search compares them. */
function namesOf(i) {
  if (!names.has(i)) names.set(i, [i.name, ...i.files.map(baseName)].map(plain).join("\n"));
  return names.get(i);
}
function viewMatch(i) {
  if (vf.name) {
    const q = plain(vf.name);
    if (!namesOf(i).includes(q)) return false;
  }
  if (vf.dayFrom || vf.dayTo) {
    const d = dayOf(i);
    if (!d || (vf.dayFrom && d < vf.dayFrom) || (vf.dayTo && d > vf.dayTo)) return false;
  }
  if (vf.kind && !picked("kind").some((k) => (k === "video" ? isVideo(i) : k === "raw" ? isRaw(i) : !isVideo(i)))) return false;
  if (vf.camera && !isPicked("camera", factOf(i, "camera"))) return false;
  if (vf.lens && !isPicked("lens", factOf(i, "lens"))) return false;
  const iso = factOf(i, "iso");
  if ((vf.isoMin || vf.isoMax) && iso == null) return false;
  if (vf.isoMin && iso < +vf.isoMin) return false;
  if (vf.isoMax && iso > +vf.isoMax) return false;
  if (vf.aperture && !isPicked("aperture", String(factOf(i, "aperture")))) return false;
  if (vf.focal && !isPicked("focal", String(factOf(i, "focal")))) return false;
  if (vf.shutter && !isPicked("shutter", factOf(i, "shutter"))) return false;
  if (vf.missing && !picked("missing").some((k) => lacks[k]?.(i))) return false;
  if (vf.flag && !isPicked("flag", flagOf(i))) return false;
  if (vf.stars && (vf.stars === "0" ? markOf(i).rating > 0 : markOf(i).rating < +vf.stars)) return false;
  if (vf.label && !isPicked("label", colorOf(markOf(i).label))) return false;
  if (vf.keyword) {
    const k = keywordsOf(i);
    if (!picked("keyword").some((w) => (w === "-" ? !k.size : k.has(lower(w))))) return false;
  }
  if (vf.point === "yes" && !pointOf(i)) return false;
  if (vf.point === "no" && pointOf(i) !== null) return false;
  if (vf.length || vf.res || vf.fps || vf.codec || vf.hdr) {
    const v = videoOf(i);
    if (!v) return false;
    if (vf.length && !isPicked("length", lengthOf(v))) return false;
    if (vf.res && !isPicked("res", resOf(v))) return false;
    if (vf.fps && !isPicked("fps", String(fpsOf(v)))) return false;
    if (vf.codec && !isPicked("codec", v.codec)) return false;
    if (vf.hdr && !isPicked("hdr", hdrOf(v))) return false;
  }
  return true;
}
/** The values a filter can take in this folder, in a sensible order. */
function valuesOf(k) {
  const all = new Set(state.items.map((i) => factOf(i, k)).filter((v) => v != null));
  const order = k === "shutter" ? (a, b) => seconds(a) - seconds(b) : typeof [...all][0] === "number" ? (a, b) => a - b : (a, b) => plain(a).localeCompare(plain(b));
  return [...all].sort(order);
}
function keywordsHere() {
  const all = new Map();
  for (const i of state.items) for (const [key, k] of keywordsOf(i)) all.set(key, k);
  return [...all.values()].sort((a, b) => plain(keyText(a)).localeCompare(plain(keyText(b))));
}
/** Values of a video filter in this folder, in the order of `order`. */
function videoValues(of, order) {
  const all = new Set(state.items.map((i) => of(videoOf(i))).filter((v) => v != null));
  return order ? order.filter((o) => all.has(o)) : [...all].sort((a, b) => (typeof a === "number" ? a - b : plain(a).localeCompare(plain(b))));
}
const daysHere = () => [...new Set(state.items.map(dayOf).filter(Boolean))].sort();
const shortDay = (d) => new Date(d).toLocaleDateString(getLang(), { timeZone: "UTC", day: "numeric", month: "short", year: "numeric" });
const kindsHere = () => [["photo", t("vf_photos")], ["raw", "RAW"], ["video", t("vf_videos")]].filter(([k]) => state.items.some((i) => (k === "video" ? isVideo(i) : k === "raw" ? isRaw(i) : !isVideo(i))));

/**
 * Every filter: its name, the values it offers here and how a chosen value is written.
 * `pair` puts two filters under one name, from and to.
 */
const filterList = memo(allFilters, () => basis());
function allFilters() {
  const points = state.items.map(pointOf);
  const words = keywordsHere();
  const days = daysHere().map((d) => [d, shortDay(d)]);
  const isos = valuesOf("iso").map((v) => [String(v), String(v)]);
  // A value that is on stays, so that it can be switched off when nothing lacks it any more.
  const watched = watching().filter((k) => k in lacks && (isPicked("missing", k) || state.items.some(lacks[k])));
  const flags = ["picked", "rejected"].filter((f) => isPicked("flag", f) || state.items.some((i) => flagOf(i) === f));
  return [
    // What the photos lack, as the settings of the check say; one value is enough to be worth a click.
    { keys: ["missing"], label: t("vf_missing"), options: watched.map((k) => [k, t("miss_" + k)]), few: true },
    { keys: ["flag"], label: t("vf_flag"), options: flags.map((f) => [f, t(f === "picked" ? "f_picked" : "f_rejected")]), few: true },
    { keys: ["dayFrom", "dayTo"], label: t("vf_date"), options: days, pair: true },
    { keys: ["kind"], label: t("vf_kind"), options: kindsHere() },
    { keys: ["camera"], label: t("d_camera"), options: valuesOf("camera").map((v) => [v, v]) },
    { keys: ["lens"], label: t("d_lens"), options: valuesOf("lens").map((v) => [v, v]) },
    { keys: ["isoMin", "isoMax"], label: "ISO", options: isos, pair: true },
    { keys: ["aperture"], label: t("d_aperture"), options: valuesOf("aperture").map((v) => [String(v), apertureText(v)]) },
    { keys: ["shutter"], label: t("d_shutter"), options: valuesOf("shutter").map((v) => [v, v + " s"]) },
    { keys: ["focal"], label: t("d_focal"), options: valuesOf("focal").map((v) => [String(v), focalText(v)]) },
    { keys: ["stars"], label: t("rating"), options: [["0", t("vf_noStars")], ...[1, 2, 3, 4, 5].map((n) => [String(n), stars(n) + (n < 5 ? " " + t("vf_orMore") : "")])], always: true },
    // Only where some photo has a label; every color is offered then, as in Lightroom.
    { keys: ["label"], label: t("label"), options: !state.items.some((i) => markOf(i).label) ? [] : [...LABELS.map(([name, c]) => [c, t("c_" + c)]), ...(state.items.some((i) => colorOf(markOf(i).label) === "other") ? [["other", t("c_other")]] : []), ["-", t("vf_noLabel")]] },
    { keys: ["keyword"], label: t("keywords"), options: words.length ? [["-", t("vf_noKeywords")], ...words.map((k) => [k, keyText(k)])] : [] },
    // "Missing" has the position now; this filter stays for filters saved before.
    { keys: ["point"], label: t("position"), options: vf.point && points.some(Boolean) && points.some((p) => p === null) ? [["yes", t("vf_withPoint")], ["no", t("vf_noPoint")]] : [] },
    { keys: ["length"], label: t("d_duration"), options: videoValues(lengthOf, ["short", "mid", "long"]).map((v) => [v, t("vf_len_" + v)]) },
    { keys: ["res"], label: t("vf_res"), options: videoValues(resOf, Object.keys(RES)).map((v) => [v, RES[v]]) },
    { keys: ["fps"], label: t("d_fps"), options: videoValues(fpsOf).map((v) => [String(v), v + " fps"]) },
    { keys: ["codec"], label: t("d_codec"), options: videoValues((v) => v?.codec).map((v) => [v, v]) },
    { keys: ["hdr"], label: "HDR", options: videoValues(hdrOf, ["hdr", "sdr"]).map((v) => [v, v.toUpperCase()]) },
  ];
}
const filterOn = (f) => f.keys.some((k) => vf[k]);
/** Only filters that tell the photos of this folder apart are offered, and those that are on. */
const offered = (f) => filterOn(f) || f.always || f.options.length > (f.few ? 0 : 1);
const oneText = (f, k, x) => f.options.find(([v]) => v === x)?.[1] ?? (k === "keyword" && x !== "-" ? keyText(x) : x);
/** Several chosen values read "Canon, Nikon". */
const valueText = (f, k) => picked(k).map((x) => oneText(f, k, x)).join(", ");
/** `ISO 200–800`, `from 3 Jul 2026`. */
function pillText(f) {
  if (!f.pair) return `${f.label}: ${valueText(f, f.keys[0])}`;
  const [a, b] = f.keys.map((k) => (vf[k] ? valueText(f, k) : ""));
  return `${f.label}: ${a && b ? (a === b ? a : a + " – " + b) : a ? t("vf_from", { v: a }) : t("vf_to", { v: b })}`;
}
function setFilter(c) {
  Object.assign(vf, c);
  renderMain();
  update();
}

const search = h("input.name-search", { type: "search", spellcheck: false, autocomplete: "off",
  oninput: () => { vf.name = search.value.trim(); renderMain(); update(); search.focus(); },
  onkeydown: (e) => { if (e.key === "Escape") { e.stopPropagation(); search.value ? (search.value = "", setFilter({ name: "" })) : search.blur(); } else if (e.key === "Enter" || e.key === "ArrowDown") { e.preventDefault(); search.blur(); $("main").querySelector(".grid")?.focus(); } } });

/* ---------- the filter panel on the left, as in Bridge: every value with its count, one click filters ---------- */

/** The values of a filter that an item has; the kind of a raw photo is both a photo and raw. */
const hitsOf = {
  missing: (i) => watching().filter((k) => lacks[k]?.(i)),
  flag: (i) => [flagOf(i)],
  kind: (i) => (isVideo(i) ? ["video"] : isRaw(i) ? ["photo", "raw"] : ["photo"]),
  camera: (i) => [factOf(i, "camera")],
  lens: (i) => [factOf(i, "lens")],
  aperture: (i) => [factOf(i, "aperture") != null ? String(factOf(i, "aperture")) : null],
  focal: (i) => [factOf(i, "focal") != null ? String(factOf(i, "focal")) : null],
  shutter: (i) => [factOf(i, "shutter")],
  stars: (i) => { const r = markOf(i).rating || 0; return r ? Array.from({ length: r }, (_, k) => String(k + 1)) : ["0"]; },
  label: (i) => [colorOf(markOf(i).label)],
  keyword: (i) => { const k = keywordsOf(i); return k.size ? [...k.values()] : ["-"]; },
  point: (i) => { const p = pointOf(i); return [p ? "yes" : p === null ? "no" : null]; },
  length: (i) => [lengthOf(videoOf(i))],
  res: (i) => [resOf(videoOf(i))],
  fps: (i) => [fpsOf(videoOf(i)) != null ? String(fpsOf(videoOf(i))) : null],
  codec: (i) => [videoOf(i)?.codec],
  hdr: (i) => [hdrOf(videoOf(i))],
};
/** How many photos each value would show with the other filters as they are. */
const panelCounts = memo(() => {
  const chip = filters[state.filter];
  const common = state.items.filter((i) => chip(i) && viewMatch(i));
  const out = new Map();
  for (const f of filterList()) {
    const k = f.keys[0];
    if (f.pair || !hitsOf[k]) continue;
    let base = common;
    if (vf[k]) {
      const keep = vf[k];
      vf[k] = "";
      base = state.items.filter((i) => chip(i) && viewMatch(i));
      vf[k] = keep;
    }
    const n = new Map();
    for (const i of base) for (const v of hitsOf[k](i)) if (v != null) n.set(v, (n.get(v) ?? 0) + 1);
    out.set(k, n);
  }
  return out;
}, () => [...basis(), vfKey(), state.filter, mode]);

const fpBox = h("section.fp", { "aria-label": t("filters") });
/** Long lists of values show only this many, unless the user asked for all of them. */
const FP_MOST = 6, fpAll = new Set();
/** Groups of the filter panel that start folded; a click opens them, and that is remembered too. */
const FOLDED_FIRST = new Set(["f:aperture", "f:shutter", "f:focal", "f:fps", "f:codec", "f:hdr"]);
const folded = (key) => (settings.closedParts ?? []).includes(key) !== FOLDED_FIRST.has(key);
function toggleFold(key) {
  const list = settings.closedParts ?? [];
  settings.closedParts = list.includes(key) ? list.filter((k) => k !== key) : [...list, key];
  change({ closedParts: settings.closedParts });
}
function renderFilterPanel() {
  if (!fpBox.isConnected) return;
  fpBox.hidden = !state.folder || mode === "overview";
  if (fpBox.hidden) return;
  if (fpBox.contains(document.activeElement) && document.activeElement.tagName === "SELECT") return;
  const counts = panelCounts(), any = Object.values(vf).some(Boolean);
  const head = h("div.side-head.fp-top", {},
    h("button.side-title", { type: "button", "aria-expanded": String(!folded("s:filters")), onclick: () => { toggleFold("s:filters"); renderSide(); } }, icon("twist"), h("span", {}, t("filters"))),
    (any || state.filter !== "all") && h("button.link", { type: "button", onclick: saveFilter }, t("sf_save")),
    any && h("button.link", { type: "button", onclick: () => { clearView(); search.value = ""; setFilter({}); } }, t("vf_clear")));
  if (folded("s:filters")) return fpBox.replaceChildren(head);
  const pick = (f, k, placeholder) => h("select", { "data-filter": k, "aria-label": f.label + " " + placeholder, onchange: (e) => setFilter({ [k]: e.target.value }) },
    h("option", { value: "" }, placeholder), f.options.map(([v, text]) => h("option", { value: v, selected: v === vf[k] }, text)));
  const order = ["missing", "flag", "stars", "label", "kind", "keyword", "dayFrom", "camera", "lens", "isoMin", "point"];
  const rank = (f) => { const k = order.indexOf(f.keys[0]); return k < 0 ? order.length : k; };
  const groups = [...filterList()].sort((a, b) => rank(a) - rank(b)).filter(offered).map((f) => {
    const k = f.keys[0], key = "f:" + k, closed = folded(key) && !filterOn(f);
    const head = h("button.fp-head", { type: "button", "aria-expanded": String(!closed), onclick: () => { toggleFold(key); renderFilterPanel(); } },
      icon("twist"), h("span", {}, f.label), filterOn(f) ? h("i.fp-on") : "");
    if (closed) return h("div.fp-group.closed", { "data-group": k }, head);
    const n = counts.get(k);
    // Long lists show the values with most photos; the rest behind a button, the one that is on always stays.
    const all = !f.pair && f.options.length > FP_MOST + 2 && !fpAll.has(k);
    const options = !all ? f.options : f.options.filter(([v]) => isPicked(k, v) || [...f.options].sort((a, b) => (n?.get(b[0]) ?? 0) - (n?.get(a[0]) ?? 0)).slice(0, FP_MOST).some(([x]) => x === v));
    const more = f.options.length > FP_MOST + 2 && h("button.link.fp-more", { type: "button", onclick: () => { fpAll[fpAll.has(k) ? "delete" : "add"](k); renderFilterPanel(); } },
      fpAll.has(k) ? t("fp_less") : t("fp_more", { n: f.options.length }));
    const body = f.pair ? h("div.vf-pair", {}, pick(f, f.keys[0], t("vf_fromShort")), pick(f, f.keys[1], t("vf_toShort")))
      : h("div.fp-values", {}, options.map(([v, text]) => {
        const c = n?.get(v) ?? 0, on = isPicked(k, v);
        return h("button.fp-val" + (on ? ".on" : "") + (c ? "" : ".none") + (MULTI.has(k) ? ".multi" : ""), { type: "button", "data-filter": k, "data-value": v, "aria-pressed": String(on), title: text + (MULTI.has(k) ? "\n" + t("fp_multiTip") : ""), onclick: () => toggleValue(k, v) },
          MULTI.has(k) ? h("i.fp-box") : "", h("span.fp-text", {}, k === "label" && v !== "-" ? h("i.dot.c-" + v) : "", text), h("span.fp-n", {}, num(c)));
      }), more || "");
    return h("div.fp-group" + (filterOn(f) ? ".on" : ""), { "data-group": k }, head, body);
  });
  fpBox.replaceChildren(head, h("div.fp-body", {},
    savedRow(),
    ...(groups.length ? groups : [h("p.fav-hint", {}, state.facts.size ? t("vf_few") : t("fp_reading"))])));
}

/* ---------- saved filters ---------- */

/** What is on now, as a saved filter stores it. */
const filterNow = () => ({ chip: state.filter, mode, values: Object.fromEntries(Object.entries(vf).filter(([, v]) => v)) });
const sameFilter = (a, b) => a.chip === b.chip && (a.chip === "all" || a.mode === b.mode) && JSON.stringify(Object.entries(a.values).sort()) === JSON.stringify(Object.entries(b.values).sort());
function savedRow() {
  const list = settings.savedFilters ?? [];
  if (!list.length) return "";
  const now = filterNow();
  return h("div.saved-filters", {},
    list.map((f, i) => h("span.chip.sf.saved" + (sameFilter(f, now) ? ".on" : ""), { title: savedText(f) },
      h("button", { type: "button", onclick: () => useFilter(f) }, f.name),
      h("button.x", { type: "button", "aria-label": t("sf_remove") + ": " + f.name, onclick: () => change({ savedFilters: list.filter((_, j) => j !== i) }).then(() => renderFilterPanel(), failed) }, icon("cross")))));
}
/** What a saved filter does, in words. */
function savedText(f) {
  const all = filterList();
  const parts = all.filter((x) => x.keys.some((k) => f.values[k])).map((x) => {
    const keep = { ...vf };
    Object.assign(vf, Object.fromEntries(x.keys.map((k) => [k, f.values[k] ?? ""])));
    const text = pillText(x);
    Object.assign(vf, keep);
    return text;
  });
  if (f.values.name) parts.unshift(`"${f.values.name}"`);
  if (f.chip !== "all" && t("f_" + f.chip) !== "f_" + f.chip) parts.unshift(t("f_" + f.chip));
  return parts.join(" · ");
}
function useFilter(f) {
  for (const k of Object.keys(vf)) vf[k] = f.values[k] ?? "";
  search.value = vf.name;
  if (mode !== "view") setTab("view");
  // Filters saved with a chip of the old tabs get the filter that took its place.
  const chip = { picked: ["flag", "picked"], rejected: ["flag", "rejected"], zone: ["missing", "zone"], point: ["missing", "point"] }[f.chip];
  if (chip && !vf[chip[0]]) vf[chip[0]] = chip[1];
  state.filter = "all";
  renderMain();
  update();
  renderFilterPanel();
}
async function saveFilter() {
  const now = filterNow();
  const input = h("input", { type: "text", spellcheck: false, autofocus: true, maxLength: 60 });
  const name = await new Promise((done) => dialog(".new-folder", h("h2", {}, t("sf_title")), h("p.dim", {}, savedText(now)), (d) =>
    h("form", { method: "dialog", onsubmit: (e) => { e.preventDefault(); if (input.value.trim()) { done(input.value.trim()); d.close("yes"); } } },
      h("label", {}, t("sf_name"), input), h("div.actions", {}, h("button.btn", { type: "button", onclick: () => { done(null); d.close("no"); } }, t("cancel")), h("button.btn.primary", { type: "submit" }, t("sf_save")))))
    .then(() => done(null)));
  if (!name) return;
  const list = (settings.savedFilters ?? []).filter((f) => f.name !== name);
  await change({ savedFilters: [...list, { name, ...now }] }).catch(failed);
  note(t("sf_saved1", { name }));
  renderFilterPanel();
}

/** The filters that are on, each with a cross that takes it away. */
function filterPills() {
  const on = filterList().filter(filterOn);
  return [...on.map((f) => h("span.chip.pill", { title: pillText(f) }, h("span", {}, pillText(f)),
    h("button.x", { type: "button", "aria-label": t("vf_remove") + ": " + f.label, onclick: () => setFilter(Object.fromEntries(f.keys.map((k) => [k, ""]))) }, icon("cross"))))];
}

/** The time on the wall when the photo was taken, as it will be after a save. */
function localTime(item) {
  const z = plansOf(item).map((p) => p.zone).find((z) => z.state === "add" || z.state === "fix");
  return z?.time ?? item.files.map((f) => state.facts.get(f)).find((f) => f?.taken)?.taken ?? null;
}
const moments = new Map();
/** The moment itself, the same all over the world. Phones and photo services sort by it. */
function moment(item) {
  if (!moments.has(item)) {
    const time = localTime(item);
    const f = item.files.map((x) => state.facts.get(x)).find((x) => x?.taken);
    const z = plansOf(item).map((p) => p.zone).find((x) => x.offset);
    const offset = z?.offset ?? f?.offset ?? (time && !f?.videoClock && state.zone ? offsetAt(state.zone.id, time) : "+00:00");
    moments.set(item, time ? Date.parse(time + "Z") - minutesOf(offset) * 60000 : Infinity);
  }
  return moments.get(item);
}
/** What the photos can be ordered by; the folder gives them by name. */
const SORTS = ["time", "name", "rating", "size", "kind", "camera", "iso"];
const sortKey = () => (SORTS.includes(settings.sort) ? settings.sort : settings.byTime ? "time" : "name");
const byTime = () => sortKey() === "time";
const bytesOf = (item) => item.files.reduce((n, f) => n + (state.facts.get(f)?.bytes ?? 0), 0) || null;
/** The value an item is ordered by; `null` goes to the end. */
const sortValue = {
  time: (i) => { const m = moment(i); return m === Infinity ? null : m; },
  rating: (i) => markOf(i).rating || 0,
  size: bytesOf,
  kind: (i) => i.badge,
  camera: (i) => factOf(i, "camera") ?? null,
  iso: (i) => factOf(i, "iso") ?? null,
};
function inOrder(items) {
  const key = sortKey(), desc = !!settings.sortDesc;
  if (key === "name") return desc ? [...items].reverse() : items;
  const of = sortValue[key], values = new Map(items.map((i) => [i, of(i)]));
  const at = new Map(items.map((i, k) => [i, k]));
  return [...items].sort((a, b) => {
    const x = values.get(a), y = values.get(b);
    if (x == null || y == null) return (x == null) - (y == null) || at.get(a) - at.get(b);
    const c = typeof x === "string" ? plain(x).localeCompare(plain(y)) : x - y;
    return (desc ? -c : c) || at.get(a) - at.get(b);
  });
}
async function setSort(key, desc = key === sortKey() ? settings.sortDesc : key === "rating" || key === "size") {
  Object.assign(settings, { sort: key, sortDesc: desc, byTime: key === "time" });
  renderMain();
  update();
  change({ sort: key, sortDesc: desc, byTime: key === "time" });
}

/* ---------- the whole archive: what is missing where, and keywords ---------- */

/** The favorite folder that holds the open folder, else the first one: the archive that keywords are looked for in. */
function archiveRoot() {
  const here = state.folder ? settings.favorites.filter((f) => sameDir(f, state.folder) || inside(state.folder, f)) : [];
  return here.sort((a, b) => b.length - a.length)[0] ?? settings.favorites[0] ?? null;
}

/** All photos with a keyword in the whole folder and its subfolders. */
async function openKeyword(k, root) {
  if (!(await leave())) return;
  settings.subfolders = true;
  setTab("view");
  await open(root, true, "all", { keyword: k });
}

/** Opens a folder of the overview, with its subfolders when it has any, showing what is missing there. */
async function openFromArchive(path, subs, filter) {
  if (!(await leave())) return false;
  if (subs) settings.subfolders = true;
  if (!filter && mode === "overview") setMode("view");
  await open(path, true, filter);
  return true;
}

let archiveOnlyMissing = true;
const archiveOpened = new Set();
/**
 * The check of the archive: what the photos of the open folder and its subfolders lack, folder by folder, for what
 * the user chose to watch. Without an open folder it covers the favorite folders, the whole archive.
 */
const overview = { of: undefined, data: null, scanning: false, status: "", box: h("div.overview") };
const overviewRoots = () => (state.folder ? [state.folder] : settings.favorites);
/** The counts of a folder as the core gives them, by what the check watches. */
const SUM_OF = { point: "position", zone: "zone", rights: "rights", author: "author", text: "text", keywords: "keywords", rating: "rating", rejected: "rejected" };
function renderOverview() {
  const main = $("main"), folder = state.folder || null;
  if (overview.of !== folder) {
    overview.of = folder;
    overview.data = null;
    loadOverview(folder);
  }
  main.replaceChildren(
    h("div.top", {}, h("div.row", {},
      h("h1.check-title", {}, t("archive")),
      folder ? h("span.review-folder", { title: folder }, icon("folder"), baseName(folder), t("archiveWithSubs")) : h("span.dim", {}, t("archiveFavorites")),
      iconButton("reload", t("reload") + " (F5)", () => { overview.of = undefined; renderOverview(); }),
      h("div.gap"),
      state.folder ? h("button.btn.small.with-icon", { type: "button", id: "back-to-photos", onclick: () => setTab("view") }, icon("left"), t("backToPhotos")) : "")),
    overview.box);
  drawOverview();
}
async function loadOverview(folder) {
  const mine = () => overview.of === folder;
  overview.data = await invoke("archive", { folder }).catch(() => null);
  if (!mine()) return;
  drawOverview();
  if (overview.scanning || (!folder && !settings.favorites.length)) return;
  overview.scanning = true;
  overview.status = t("archiveReadingStart");
  drawOverview();
  try {
    const r = await invoke("scan_library", { folder });
    overview.status = r.cancelled ? "" : r.missing.length ? t("archiveMissing", { n: r.missing.length }) : t("archiveFresh");
  } catch (e) {
    overview.status = e?.code === "exifToolMissing" ? t("noExifTool") : "";
  }
  overview.scanning = false;
  if (overview.of !== folder) return mode === "overview" && (overview.of = undefined, renderOverview());
  overview.data = await invoke("archive", { folder }).catch(() => overview.data);
  if (mine()) drawOverview();
}
/** What to watch is chosen here, and it is what the status line and the filter "Missing" look for too. */
async function setWatch(k, on) {
  const now = watching();
  await change({ watch: WATCH.filter((x) => (x === k ? on : now.includes(x))) }).catch(failed);
  drawOverview();
}
function drawOverview() {
  const box = overview.box, data = overview.data;
  if (mode !== "overview") return;
  if (!overview.of && !settings.favorites.length) {
    return box.replaceChildren(h("div.archive-empty", {}, h("p", {}, t("archiveNone")),
      h("button.btn.primary", { onclick: async () => { const p = await invoke("pick_folder", { start: null }); if (p) { await setFavorites([...settings.favorites, p]); overview.of = undefined; renderOverview(); } } }, t("archiveChoose"))));
  }
  const keys = watching();
  const tree = archiveTree(data?.folders ?? [], overviewRoots());
  const total = tree.reduce((a, n) => a + n.photos, 0);
  const gaps = (n) => keys.some((k) => n[SUM_OF[k]]);
  const body = h("div.archive-body");
  box.replaceChildren(
    h("div.archive-head", {},
      h("div.row.watch", {}, h("b", {}, t("watch")),
        WATCH.map((k) => h("label.check", { title: t("watchTip_" + k) }, h("input", { type: "checkbox", "data-watch": k, checked: keys.includes(k), onchange: (e) => setWatch(k, e.target.checked) }), h("span", {}, t("watch_" + k))))),
      h("div.row", {},
        h("label.check", {}, h("input", { type: "checkbox", id: "only-missing", checked: archiveOnlyMissing, onchange: (e) => { archiveOnlyMissing = e.target.checked; drawOverview(); } }), h("span", {}, t("archiveOnlyMissing"))),
        h("span.dim", {}, data ? t("photos", { n: total }) : ""),
        h("div.gap"), h("span.dim", { id: "archive-status", role: "status" }, overview.status))),
    body);
  const go = (path, subs, filter) => openFromArchive(path, subs, filter);
  const cellN = (n, node, k) => n ? h("button.link.n", { type: "button", "data-col": k, title: t("archiveShow"), onclick: () => go(node.path, node.kids.length > 0, k) }, num(n)) : h("span.ok-n", { "aria-label": "0" }, icon("check"));
  const rows = [];
  const walk = (nodes, depth) => {
    for (const n of nodes) {
      if (archiveOnlyMissing && !gaps(n)) continue;
      const kids = archiveOnlyMissing ? n.kids.filter(gaps) : n.kids;
      const isOpen = depth === 0 || archiveOpened.has(n.path);
      rows.push(h("tr", {},
        h("td.archive-name", { style: `--depth:${depth}` },
          kids.length ? h("button.twist", { type: "button", "aria-expanded": String(isOpen), "aria-label": n.name, onclick: () => { archiveOpened[isOpen ? "delete" : "add"](n.path); drawOverview(); } }, icon("twist")) : h("span.twist"),
          h("button.link.folder-link", { type: "button", title: t("archiveOpenTip") + "\n" + n.path, onclick: () => go(n.path, n.kids.length > 0) }, n.name)),
        h("td.n", {}, num(n.photos)), ...keys.map((k) => h("td.n", {}, cellN(n[SUM_OF[k]], n, k)))));
      if (isOpen) walk(kids, depth + 1);
    }
  };
  walk(tree, 0);
  body.replaceChildren(!data ? "" : rows.length
    ? h("table.archive-table", {}, h("thead", {}, h("tr", {}, h("th", {}, t("archiveFolder")), h("th.n", {}, t("archivePhotos")), ...keys.map((k) => h("th.n", {}, t("col_" + k))))), h("tbody", {}, rows))
    : h("div.archive-empty", {}, icon("check"), h("p", {}, t(archiveOnlyMissing && tree.length ? "archiveAllOk" : "archiveNoPhotos"))));
}

/** Folders of the overview as a tree under each of `tops`, with the sums of their subfolders. */
function archiveTree(folders, tops) {
  const nodes = new Map(), sums = Object.values(SUM_OF);
  const node = (path) => {
    if (!nodes.has(path)) nodes.set(path, { path, name: baseName(path), photos: 0, kids: [], ...Object.fromEntries(sums.map((k) => [k, 0])) });
    return nodes.get(path);
  };
  const roots = tops.map((f) => f.replace(/[\\/]+$/, "") || f).filter((f, i, all) => !all.some((o, j) => j !== i && o !== f && inside(f, o)));
  for (const f of folders) {
    const root = roots.filter((r) => sameDir(r, f.path) || inside(f.path, r)).sort((a, b) => b.length - a.length)[0];
    if (!root) continue;
    let path = f.path.replace(/[\\/]+$/, "");
    let child = null;
    for (;;) {
      const n = node(path);
      n.photos += f.photos;
      for (const k of sums) n[k] += f[k] ?? 0;
      if (child && !n.kids.includes(child)) n.kids.push(child);
      if (sameDir(path, root) || !path || dirOf(path) === path) break;
      child = n;
      path = dirOf(path);
    }
  }
  const sort = (list) => { list.sort((a, b) => a.name.localeCompare(b.name, undefined, { numeric: true })); list.forEach((n) => sort(n.kids)); return list; };
  return sort(roots.filter((r) => nodes.has(r)).map((r) => nodes.get(r)));
}
/** `path` lies somewhere under `folder`. */
const inside = (path, folder) => path.length > folder.length && path.startsWith(folder) && "\\/".includes(path[folder.replace(/[\\/]+$/, "").length]);

/* ---------- sidebar ---------- */

const opened = new Set(); // unfolded folders
const children = new Map();

function dirRow(path, name, depth, id) {
  const key = id + path;
  const kids = h("div", { hidden: !opened.has(key) });
  const twist = h("button.twist", { type: "button", tabIndex: -1, "aria-label": name, "aria-expanded": String(opened.has(key)), onclick: () => unfold(!opened.has(key)) }, icon("twist"));
  async function unfold(open) {
    opened[open ? "add" : "delete"](key);
    twist.setAttribute("aria-expanded", String(open));
    kids.hidden = !open;
    if (!open || kids.childElementCount) return;
    if (!children.has(path)) children.set(path, await invoke("list_dirs", { path }));
    kids.replaceChildren(...children.get(path).map((d) => dirRow(d.path, d.name, depth + 1, id)));
    if (!children.get(path).length) twist.style.visibility = "hidden";
  }
  if (opened.has(key)) unfold(true);
  const fav = isFavorite(path);
  return h("div", {},
    h("div.dir" + (state.folder === path ? ".now" : ""), { style: `--depth:${depth}`, "data-path": path, oncontextmenu: (e) => folderMenu(e, path, id === "p" && depth === 0) }, twist,
      h("button.name", { type: "button", title: path, "aria-current": state.folder === path ? "true" : null, onclick: () => open(path) }, name),
      h("button.fav" + (fav ? ".on" : ""), { type: "button", tabIndex: -1, title: t(fav ? "removeFavorite" : "addFavorite"), "aria-label": t(fav ? "removeFavorite" : "addFavorite"), "aria-pressed": String(fav), onclick: () => toggleFavorite(path) }, icon("star"))),
    kids);
}


const city = (zone) => zone.split("/").pop().replaceAll("_", " ");

/* ---------- favorite folders ---------- */

const isFavorite = (path) => settings.favorites.some((f) => sameDir(f, path));

async function setFavorites(favorites) {
  await change({ favorites });
  renderSide();
  if (state.folder) {
    renderMain();
    update();
  }
}
const toggleFavorite = (path) => setFavorites(isFavorite(path) ? settings.favorites.filter((f) => !sameDir(f, path)) : [...settings.favorites, path]);

/** Moves a favorite folder up or down the list. */
function moveFavorite(path, by) {
  const list = [...settings.favorites], i = list.findIndex((f) => sameDir(f, path)), j = i + by;
  if (i < 0 || j < 0 || j >= list.length) return;
  [list[i], list[j]] = [list[j], list[i]];
  setFavorites(list);
}

/** `root`: a disk or a usual place such as Pictures, which keeps its name. */
function folderMenu(e, path, root) {
  const i = settings.favorites.findIndex((f) => sameDir(f, path));
  menu(e, [
    [t("open"), () => open(path)],
    [t(i >= 0 ? "removeFavorite" : "addFavorite"), () => toggleFavorite(path)],
    ["-"],
    [t("newFolder") + "…", () => newFolder(path)],
    !root && [t("renameFolder") + "…", () => renameFolder(path), null, !!state.busy],
    !root && [t("deleteFolder") + "…", () => deleteFolder(path), null, !!state.busy],
    state.selected.size > 0 && ["-"],
    state.selected.size > 0 && [t("moveHere", { n: state.selected.size }), () => moveTo(path), null, !!state.busy || sameDir(path, state.folder ?? "")],
    i >= 0 && settings.favorites.length > 1 && ["-"],
    i >= 0 && settings.favorites.length > 1 && [t("moveUp"), () => moveFavorite(path, -1), null, i === 0],
    i >= 0 && settings.favorites.length > 1 && [t("moveDown"), () => moveFavorite(path, 1), null, i === settings.favorites.length - 1],
  ]);
}

/* ---------- moving photos and new folders ---------- */

/** Asks for a name and makes a folder inside `parent`; returns its path. */
async function newFolder(parent) {
  const input = h("input", { type: "text", spellcheck: false, autofocus: true });
  const error = h("p.dim.error", { role: "alert" });
  let made = null;
  await dialog(".new-folder", h("h2", {}, t("newFolder")), h("p.dim", {}, t("newFolderIn", { name: baseName(parent) })), (d) =>
    h("form", {
      method: "dialog",
      onsubmit: async (e) => {
        e.preventDefault();
        try {
          made = await invoke("make_folder", { parent, name: input.value.trim() });
          d.close("yes");
        } catch (x) {
          error.textContent = errorText(x);
          input.focus();
        }
      },
    }, h("label", {}, t("folderName"), input), error, h("div.actions", {}, h("button.btn", { type: "button", onclick: () => d.close("no") }, t("cancel")), h("button.btn.primary", { type: "submit" }, t("create")))));
  if (!made) return null;
  children.delete(parent);
  for (const id of ["f", "p"]) opened.add(id + parent);
  renderSide();
  note(t("folderMade", { name: baseName(made) }));
  return made;
}

/** The open folder is this one or inside it. */
const within = (dir) => !!state.folder && (sameDir(state.folder, dir) || state.folder.startsWith(dir.replace(/[\\/]+$/, "") + (dir.includes("\\") ? "\\" : "/")));

/** Asks for a new name of a folder; favorites and zones go with it. */
async function renameFolder(path) {
  await flush();
  if (state.busy || (within(path) && !(await leave()))) return;
  const input = h("input", { type: "text", spellcheck: false, autofocus: true, value: baseName(path) });
  const error = h("p.dim.error", { role: "alert" });
  let done = null;
  setTimeout(() => input.select());
  await dialog(".new-folder", h("h2", {}, t("renameFolder")), h("p.dim", {}, t("renameFolderText")), (d) =>
    h("form", {
      method: "dialog",
      onsubmit: async (e) => {
        e.preventDefault();
        const name = input.value.trim();
        if (name === baseName(path)) return d.close("no");
        try {
          done = await invoke("rename_folder", { path, name });
          d.close("yes");
        } catch (x) {
          error.textContent = errorText(x);
          input.focus();
        }
      },
    }, h("label", {}, t("folderName"), input), error, h("div.actions", {}, h("button.btn", { type: "button", onclick: () => d.close("no") }, t("cancel")), h("button.btn.primary", { type: "submit" }, t("rename")))));
  if (!done) return;
  const [to, s] = done;
  settings = s;
  children.clear();
  const opening = within(path) ? to + state.folder.slice(path.replace(/[\\/]+$/, "").length) : null;
  renderSide();
  note(t("folderRenamed", { name: baseName(to) }));
  if (opening) await open(opening, true);
}

/** Puts a folder with everything in it into the trash, after the user agrees. */
async function deleteFolder(path) {
  if (state.busy) return;
  await flush();
  const n = await invoke("count_files", { path }).catch(() => 0);
  if (!(await ask(t("deleteFolderQ", { name: baseName(path) }), n ? t("deleteFolderText", { n }) : t("deleteFolderEmpty"), t("deleteToTrash"), t("cancel"), true))) return;
  const here = within(path);
  if (here) settle(clearEdits);
  try {
    settings = await invoke("delete_folder", { path });
  } catch (e) {
    return failed(e);
  }
  children.clear();
  if (here) {
    Object.assign(state, { folder: null, items: [], selected: new Set() });
    const up = dirOf(path.replace(/[\\/]+$/, ""));
    if (up && up !== path) await open(up, true).catch(() => render());
    else render();
  } else renderSide();
  note(t("folderDeleted", { name: baseName(path) }));
}

/** Moves the selected photos into another folder, after the user agrees. */
async function moveTo(to) {
  if (!to || state.busy || !state.selected.size) return;
  await flush();
  const items = [...state.selected];
  if (items.every((i) => sameDir(dirOf(i.files[0]), to))) return note(t("alreadyThere"));
  const files = filesOf(items);
  const pending = items.filter((i) => i.files.some(hasEdit)).length;
  // Like in a file manager the photos move at once; only changes that would be lost are asked about.
  if (pending && !(await ask(t("moveQ", { n: items.length, name: baseName(to) }), t("moveUnsaved", { n: pending }), t("move"), t("cancel"), true))) return;
  if (pending) settle(() => files.forEach(dropEdits));
  busy("move");
  let r;
  try {
    r = await invoke("move_photos", { items: items.map((i) => i.files), to });
  } catch (e) {
    ended();
    cover();
    return failed(e);
  }
  if (ended()) return;
  // Steps back could name files that are elsewhere now.
  past.length = future.length = 0;
  children.delete(to);
  renderSide();
  if (!r.issues.length && !r.cancelled) {
    cover();
    await open(state.folder, true);
    return note(t("movedOk", { n: r.photos, name: baseName(to) }), [t("undo"), undoMove]);
  }
  result("issues", t(r.cancelled ? "res_cancelled" : r.photos ? "moveSome" : "moveNone"), t("moveIssues"), [["moved", r.photos]], r.issues,
    r.photos > 0 && h("button.btn", { onclick: () => { cover(); open(to); } }, t("openTarget", { name: baseName(to) })));
  open(state.folder, true);
}

/** Puts the selected photos into the trash with their raw files, sidecars and `_original` copies, after the user agrees. */
async function deletePhotos() {
  if (state.busy || !state.selected.size) return;
  await flush();
  const items = [...state.selected];
  const pending = items.filter((i) => i.files.some(hasEdit)).length;
  const text = t("deleteText") + (pending ? " " + t("deleteUnsaved", { n: pending }) : "");
  if (!(await ask(t("deleteQ", { n: items.length }), text, t("deleteToTrash"), t("cancel"), true))) return;
  if (pending) settle(() => filesOf(items).forEach(dropEdits));
  busy("delete");
  let r;
  try {
    r = await invoke("delete_photos", { items: items.map((i) => i.files) });
  } catch (e) {
    ended();
    cover();
    return failed(e);
  }
  if (ended()) return;
  // Steps back could name files that are gone now.
  past.length = future.length = 0;
  cover();
  await open(state.folder, true);
  if (r.issues.length) result("issues", t(r.photos ? "deleteSome" : "deleteNone"), t("deleteIssues"), [["deleted", r.photos]], r.issues);
  else note(t("deletedOk", { n: r.photos }));
}

/** Puts the photos of the last move back. */
async function undoMove() {
  if (state.busy) return;
  await flush();
  let issues;
  try {
    issues = await invoke("undo_move");
  } catch (e) {
    return failed(e);
  }
  children.clear();
  renderSide();
  await open(state.folder, true);
  if (issues.length) result("issues", t("moveBackPart"), t("moveIssues"), [], issues);
  else note(t("movedBack"));
}

async function moveSelected() {
  const to = await invoke("pick_folder", { start: state.folder });
  if (to) moveTo(to);
}

function renderSide() {
  const at = side.querySelector(".tree")?.scrollTop ?? 0;
  const foldersOpen = !folded("s:folders"), filtersOpen = !folded("s:filters"), withFilters = state.folder && mode !== "overview";
  const head = (key, label, ...tools) => h("div.side-head", {},
    h("button.side-title", { type: "button", "aria-expanded": String(!folded(key)), onclick: () => { toggleFold(key); renderSide(); } }, icon("twist"), h("span", {}, label)),
    ...tools);
  const pick = async () => { const d = await invoke("pick_folder", { start: state.folder }); if (d) open(d); };
  side.replaceChildren(...[
    h("div.brand", {}, "Shotcase", h("div.row", {},
      h("button.icon.check-btn", { type: "button", title: t("archiveTip"), "aria-label": t("archive"), "aria-pressed": String(mode === "overview"), onclick: () => setTab(mode === "overview" ? "view" : "overview") }, icon("shield")),
      iconButton("help", t("help") + " (F1)", showKeys), iconButton("gear", t("settings"), openSettings))),
    newer && h("div.update", {},
      h("button.update-open", { type: "button", title: t("updateOpen"), onclick: () => invoke("open_release", { url: newer.url }).catch(failed) }, icon("up"), t("updateNew", { v: newer.version })),
      h("button.x", { type: "button", title: t("updateSkip"), "aria-label": t("updateSkip"), onclick: () => { change({ skipVersion: newer.version }); newer = null; renderSide(); } }, icon("cross"))),
    h("div.side-parts" + (withFilters ? "" : ".no-filters"), { "data-open": (foldersOpen ? "f" : "") + (filtersOpen && withFilters ? "t" : "") },
      h("section.folders-part", { "aria-label": t("folders") },
        head("s:folders", t("folders"), iconButton("plus", t("open") + "…", pick)),
        h("div.tree", { hidden: !foldersOpen },
          h("h3", {}, t("favorites")),
          settings.favorites.length ? settings.favorites.map((f) => dirRow(f, baseName(f), 0, "f")) : h("p.fav-hint", {}, t("favoritesHint")),
          h("h3", {}, t("places")),
          places.map((p) => dirRow(p.path, p.code === "disk" ? p.path : t("pl_" + p.code), 0, "p")))),
      withFilters && foldersOpen && filtersOpen ? sideSplit : "",
      fpBox),
    sideEdge].filter(Boolean));
  side.querySelector(".tree").scrollTop = at;
  renderFilterPanel();
}
const side = $("side");
const theme = () => (document.documentElement.dataset.theme = settings.dark ? "dark" : "light");

/* ---------- opening a folder ---------- */

let generation = 0;

async function leave() {
  const pending = editedFiles().size;
  if (!pending) return true;
  if (!(await ask(t("discardQ"), t("discardText", { n: pending }), t("discard"), t("stay"), true))) return false;
  settle(clearEdits);
  return true;
}

/** `view`: filters to put on at once, such as `{ keyword }`. */
async function open(path, keep, filter, view) {
  // The review is a page of its own: nothing opens under it.
  if (state.busy || (!keep && !$("cover").hidden)) return;
  // Only when something is written: waiting would let settings that are on their way overtake these.
  if (writeTimer || writing) await flush();
  if (!keep && !(await leave())) return;
  const mine = ++generation;
  let o;
  try {
    o = await invoke("open_folder", { path, subfolders: settings.subfolders });
  } catch (e) {
    return failed(e);
  }
  if (mine !== generation) return;
  const same = state.folder === o.path;
  if (!same) past.length = future.length = 0;
  const names = new Set([...state.selected].map((i) => i.files[0]));
  Object.assign(state, { folder: o.path, items: o.items, onlineOnly: o.onlineOnly, facts: new Map(), plan: new Map(), hints: [], folders: [], note: "" });
  moments.clear();
  built.clear();
  if (!same || view) { clearView(); search.value = ""; }
  if (view) { Object.assign(vf, view); search.value = vf.name; }
  // What the check of the archive was clicked for: photos that lack it.
  if (filter) { setMode("view"); Object.assign(vf, missingView(filter)); }
  state.filter = "all";
  state.selected = new Set(same ? o.items.filter((i) => names.has(i.files[0])) : []);
  settings.folder = o.path;
  if (!same) renderSide();
  render();
  await read(mine, !same);
}

async function read(mine, fit) {
  state.reading = true;
  state.missing = false;
  try {
    const facts = await invoke("read_folder");
    if (mine !== generation) return;
    state.facts = new Map(facts.map((f) => [f.path, f]));
    // Keywords of these photos joined the library.
    if (facts.some((f) => f.keywords?.length)) settings = await invoke("set_settings", { change: {} });
  } catch (e) {
    if (mine !== generation || e?.code === "cancelled") return;
    if (e?.code === "exifToolMissing") state.missing = true;
    else failed(e);
  } finally {
    if (mine === generation) state.reading = false;
  }
  if (mine !== generation) return;
  progress({ done: 0, total: 0 });
  await replan();
  // Only now it is known which photos a filter shows.
  if (state.missing || state.filter !== "all" || Object.values(vf).some(Boolean)) { renderMain(); update(); }
  if (fit && !fitMap(state.items)) toZone();
}

let planning = 0;
/** Asks the core what would be written and shows it. */
async function replan() {
  if (!state.folder) return;
  const mine = ++planning;
  const r = await invoke("make_plan", { request: request(), folder: state.folder });
  if (mine !== planning) return;
  state.plan = new Map(r.plan.files.map((f) => [f.path, f]));
  state.hints = r.plan.hints;
  state.zone = r.folder;
  state.folders = r.folders ?? [];
  moments.clear();
  // Another time can mean another order and another day.
  if (sortKey() !== "name" && layout(inOrder(grid.items)) !== state.layout) renderMain(grid.items);
  update();
}

/*
 * Edits can be taken back one by one. Those that wait for the review come back as they were; those already written
 * are written back, so a step also keeps what these files had before and after it.
 */
const past = [], future = [];
const INSTANT = ["marks", "keywords", "positions", "texts"];
/** What a file has now for a kind of edit written at once, the edit on its way included. */
function current(kind, f, maps = state) {
  if (maps[kind].has(f) && !(kind === "positions" && state.origin.has(f))) return maps[kind].get(f);
  const x = state.facts.get(f) ?? {};
  if (kind === "marks") return { rating: x.rating ?? 0, flag: x.flag ?? 0, label: x.label ?? "" };
  if (kind === "keywords") return x.keywords ?? [];
  if (kind === "texts") return { title: x.title ?? "", description: x.description ?? "", rights: x.rights ?? "" };
  return x.point ?? null;
}
const instantMaps = () => Object.fromEntries(INSTANT.map((k) => [k, new Map(state[k])]));
/** The files of each kind that an edit changed, with what they had before and after it. */
function changedBy(before) {
  const out = [];
  for (const k of INSTANT) {
    for (const f of new Set([...before[k].keys(), ...state[k].keys()])) {
      if (k === "positions" && state.origin.has(f)) continue;
      if (before[k].get(f) === state[k].get(f) && before[k].has(f) === state[k].has(f)) continue;
      out.push([k, f, current(k, f, before), current(k, f)]);
    }
  }
  return out;
}
// The zones of folders belong to the steps too, although they are kept in the settings at once.
const snapshot = () => ({
  phone: new Map([...state.positions].filter(([f]) => state.origin.has(f))), fixes: new Map(state.fixes), origin: new Map(state.origin),
  zoneFor: new Set(state.zoneFor), zones: { ...settings.zones }, written: [],
});
const tellUnsaved = () => invoke("set_unsaved", { unsaved: editedFiles().size > 0 || !!writeTimer || !!writing });

/** Remembers how things are, so that the next edit can be taken back. */
function step() {
  edits++;
  past.push(snapshot());
  if (past.length > 50) past.shift();
  future.length = 0;
}
function setPositions(edit) {
  const before = instantMaps();
  step();
  edit();
  const written = changedBy(before);
  past.at(-1).written = written;
  edits++;
  if (written.length) writeSoon();
  tellUnsaved();
}
/** A change that is not an edit: what came before it is over. */
function settle(edit) {
  edit();
  edits++;
  past.length = future.length = 0;
  tellUnsaved();
}
function travel(from, to) {
  if (!from.length || state.busy) return;
  const was = from.pop(), now = snapshot();
  now.written = was.written.map(([k, f, before, after]) => [k, f, after, before]);
  to.push(now);
  for (const f of [...state.positions.keys()]) if (state.origin.has(f)) state.positions.delete(f);
  for (const [f, p] of was.phone) state.positions.set(f, p);
  Object.assign(state, { fixes: was.fixes, origin: was.origin, zoneFor: was.zoneFor });
  // Written edits are written back.
  for (const [k, f, before] of was.written) state[k].set(f, before);
  if (was.written.length) writeSoon();
  edits++;
  state.note = "";
  tellUnsaved();
  if (JSON.stringify(was.zones) === JSON.stringify(settings.zones)) return replan();
  change({ zones: was.zones }).then(() => { renderSide(); replan(); }, failed);
}

/* ---------- writing small edits at once ---------- */

let writeTimer = null, writing = null;
/** Keys pressed quickly one after another end in one write. */
function writeSoon() {
  clearTimeout(writeTimer);
  writeTimer = setTimeout(flush, 600);
  tellUnsaved();
}
const toWrite = () => ({
  positions: [...state.positions].filter(([f]) => !state.origin.has(f)), keywords: [...state.keywords], marks: [...state.marks], texts: [...state.texts],
});
const waiting = (r) => r.positions.length + r.keywords.length + r.marks.length + r.texts.length;
/** Writes what waits to be written, and waits for a write that runs. */
async function flush() {
  clearTimeout(writeTimer);
  writeTimer = null;
  while (writing) await writing;
  const r = toWrite();
  if (!waiting(r)) return tellUnsaved();
  writing = writeNow(r);
  try {
    await writing;
  } finally {
    writing = null;
  }
  // Edits made while writing follow.
  const more = toWrite();
  if (waiting(more)) return flush();
  tellUnsaved();
  renderTabs();
}
async function writeNow(r) {
  const folder = state.folder, mine = generation;
  const sent = { positions: new Map(r.positions), keywords: new Map(r.keywords), marks: new Map(r.marks), texts: new Map(r.texts) };
  let w = null, error = null;
  try {
    w = await invoke("write_now", { request: { ...r, addZones: false, fixes: [] } });
  } catch (e) {
    error = e;
  }
  // What was sent is done, written or not; an edit that came after it stays.
  for (const k of INSTANT) for (const [f, v] of sent[k]) if (state[k].get(f) === v && !(k === "positions" && state.origin.has(f))) state[k].delete(f);
  if (w && folder === state.folder && mine === generation) {
    const facts = new Map(state.facts);
    for (const f of w.facts) facts.set(f.path, f);
    state.facts = facts;
  }
  edits++;
  if (error) failed(error);
  else if (w.summary.issues.length) note(t("writeIssues", { n: w.summary.issues.length }), [t("showThem"), () => result("issues", t(w.summary.saved.length ? "res_issues" : "res_none"), t("res_issues_text"), [["files", w.summary.saved.length]], w.summary.issues)]);
  if (folder === state.folder) await replan();
}

/* ---------- photos ---------- */

const cells = new Map(); // item → element, for the photos in the grid now
const built = new Map(); // item → element made before, so that scrolling back does not make it again
const thumb = (path) => convertFileSrc("thumb/" + path, "pt") + "?" + generation;
const seen = new IntersectionObserver((list) => {
  for (const e of list) {
    if (!e.isIntersecting) continue;
    seen.unobserve(e.target);
    const path = e.target.dataset.path;
    const img = h("img", { alt: "", draggable: false, onerror: () => { img.remove(); if (/\.(heic|heif|hif)$/i.test(path)) heifMissing(); }, src: thumb(path) });
    e.target.prepend(img);
  }
}, { rootMargin: "300px" });

/** HEIC pictures need a decoder of the system; once a session it says where to get one. */
let heifTold = false;
function heifMissing() {
  if (heifTold) return;
  heifTold = true;
  note(t(/Windows/.test(navigator.userAgent) ? "heifWindows" : "heifLinux"));
}

function cell(item) {
  const pic = h("div.pic", {}, h("span.badge", {}, item.badge));
  pic.dataset.path = item.files[0];
  if (isVideo(item)) {
    pic.append(h("span.vlen", {}, icon("play"), h("span")));
    scrubbing(pic, item);
  }
  return h("button.photo", { type: "button", role: "option", tabIndex: -1, title: item.files.join("\n"),
    onpointerdown: (e) => press(e, item),
    ondblclick: () => doubleClick(item),
    oncontextmenu: (e) => photoMenu(e, item),
  }, pic, h("div.first", {}, h("div.name", {}, item.name), h("div.clock")), h("div.state"));
}

const dayFormat = new Map();
/** One formatter for each language and kind: making one for every photo is slow with thousands of them. */
function formatDay(d, kind) {
  const key = getLang() + kind;
  if (!dayFormat.has(key)) dayFormat.set(key, new Intl.DateTimeFormat(getLang(), kind === "long" ? { timeZone: "UTC", weekday: "short", day: "numeric", month: "long", year: "numeric" } : { timeZone: "UTC", day: "numeric", month: "short", year: "numeric" }));
  return dayFormat.get(key).format(new Date(d));
}
const dayText = (d) => formatDay(d, "long");
const dayOf = (item) => localTime(item)?.slice(0, 10) ?? "";
const layout = (items) => items.map((i) => i.files[0] + dayOf(i)).join("\n");

/* ---------- the grid: with many photos only the rows near the view are made ---------- */

/** Fewer photos than this are all in the page; more are made as they scroll into view. */
const WINDOW_FROM = 400;
const GAP = 6, STRIP_GAP = 8, MARGIN = 900;
const grid = { el: null, items: [], rows: [], tops: [], cols: 1, strip: false, list: false, virtual: false, from: -1, to: -1, cellH: 0, dayH: 0, cellW: 0, pad: 0, frame: 0, extra: [] };

/** Rows of the grid: a day with its count, or up to `cols` photos. */
function makeRows(items, cols) {
  const rows = [], days = !!(byTime() && state.facts.size);
  let head = null, row = null;
  for (const i of items) {
    if (days && (!head || dayOf(i) !== head.day)) {
      head = { day: dayOf(i), n: 0 };
      rows.push(head);
      row = null;
    }
    if (head) head.n++;
    if (!row || row.items.length >= cols) rows.push((row = { items: [] }));
    row.items.push(i);
  }
  return rows;
}
const dayRow = (r) => h("div.day", {}, r.day ? dayText(r.day) : t("zs_noDate"), " ", h("span.dim", {}, t("photos", { n: r.n })));

/** The cell of a photo, made or reused, with its state. */
function cellFor(item) {
  const store = grid.list ? builtRows : built;
  let el = store.get(item);
  if (!el) store.set(item, (el = grid.list ? rowCell(item) : cell(item)));
  cells.set(item, el);
  if (!el.querySelector("img")) seen.observe(el.firstChild);
  paint(item, el);
  return el;
}

function columns() {
  const el = grid.el, style = getComputedStyle(el);
  grid.pad = parseFloat(style.paddingTop) || 0;
  if (grid.list) return 1;
  const width = el.clientWidth - (parseFloat(style.paddingLeft) || 0) - (parseFloat(style.paddingRight) || 0);
  const thumb = parseFloat(getComputedStyle(document.body).getPropertyValue("--thumb")) || 158;
  return Math.max(1, Math.floor((width + GAP) / (thumb + GAP)));
}

/** Puts the photos into a grid element that is already in the page. */
function fillGrid(el, items, strip, list = false) {
  Object.assign(grid, { el, items, strip, list, virtual: items.length > WINDOW_FROM, from: -1, to: -1 });
  el.classList.toggle("virtual", grid.virtual);
  cells.clear();
  if (!strip) grid.cols = columns();
  grid.rows = strip ? [] : makeRows(items, grid.cols);
  if (!strip) el.style.gridTemplateColumns = `repeat(${grid.cols}, minmax(0, 1fr))`;
  if (!grid.virtual) {
    el.replaceChildren(...(strip ? items.map(cellFor) : grid.rows.flatMap((r) => (r.items ? r.items.map(cellFor) : [dayRow(r)]))), ...grid.extra);
    return;
  }
  measure(true);
  drawWindow(true);
}

/** Sizes of a row of photos and of a day, as the page draws them. */
function measure(guess) {
  const thumb = parseFloat(getComputedStyle(document.body).getPropertyValue("--thumb")) || 158;
  if (guess) {
    grid.cellW = grid.cellW || thumb * 0.85 + 12;
    grid.cellH = grid.cellH || thumb * 0.75 + 70;
    grid.dayH = grid.dayH || 34;
  }
  const photo = grid.el.querySelector(".photo"), day = grid.el.querySelector(".day:not(:first-child)");
  let changed = false;
  const take = (k, v) => { if (v > 0 && Math.abs(v - grid[k]) > 0.5) { grid[k] = v; changed = true; } };
  if (photo) take(grid.strip ? "cellW" : "cellH", grid.strip ? photo.getBoundingClientRect().width : photo.getBoundingClientRect().height);
  if (day) take("dayH", day.getBoundingClientRect().height);
  grid.tops = [0];
  for (const r of grid.rows) grid.tops.push(grid.tops.at(-1) + (r.items ? grid.cellH : grid.dayH) + GAP);
  return changed;
}

/** The first row that ends below `y`. */
function rowAt(y) {
  let lo = 0, hi = grid.rows.length;
  while (lo < hi) {
    const mid = (lo + hi) >> 1;
    if (grid.tops[mid + 1] <= y) lo = mid + 1;
    else hi = mid;
  }
  return lo;
}

/** Makes the rows around the view, and empty space for the others. */
function drawWindow(force) {
  const el = grid.el;
  if (!el?.isConnected || !grid.virtual) return;
  let from, to;
  if (grid.strip) {
    const w = grid.cellW + STRIP_GAP, n = grid.items.length;
    from = Math.max(0, Math.floor((el.scrollLeft - MARGIN) / w));
    to = Math.min(n, Math.ceil((el.scrollLeft + el.clientWidth + MARGIN) / w));
    if (!force && from >= grid.from && to <= grid.to && (from === 0 || el.scrollLeft - grid.from * w > MARGIN / 3) && (to === n || grid.to * w - el.scrollLeft - el.clientWidth > MARGIN / 3)) return;
  } else {
    const top = el.scrollTop - grid.pad, n = grid.rows.length;
    from = rowAt(Math.max(0, top - MARGIN));
    to = Math.min(n, rowAt(top + el.clientHeight + MARGIN) + 1);
    const near = (a, b) => a - b < MARGIN / 3;
    if (!force && grid.from >= 0 && from >= grid.from && to <= grid.to && (grid.from === 0 || !near(top, grid.tops[grid.from])) && (grid.to === n || !near(grid.tops[grid.to], top + el.clientHeight))) return;
  }
  [grid.from, grid.to] = [from, to];
  cells.clear();
  const space = (size) => h("div.space", { style: grid.strip ? `width:${Math.max(0, size)}px` : `height:${Math.max(0, size)}px` });
  let parts;
  if (grid.strip) {
    const w = grid.cellW + STRIP_GAP;
    parts = [from > 0 && space(from * w - STRIP_GAP), ...grid.items.slice(from, to).map(cellFor), to < grid.items.length && space((grid.items.length - to) * w - STRIP_GAP)];
  } else {
    const end = grid.tops[grid.rows.length];
    parts = [from > 0 && space(grid.tops[from] - GAP), ...grid.rows.slice(from, to).flatMap((r) => (r.items ? r.items.map(cellFor) : [dayRow(r)])), to < grid.rows.length && space(end - grid.tops[to] - GAP)];
  }
  el.replaceChildren(...parts.filter(Boolean), ...grid.extra);
  // Elements that are far away are made again when needed.
  for (const store of [built, builtRows]) if (store.size > 4000) for (const k of store.keys()) if (!cells.has(k)) store.delete(k);
  if (measure(false)) drawWindow(true);
}

function onGridScroll() {
  if (!grid.virtual || grid.frame) return;
  grid.frame = requestAnimationFrame(() => { grid.frame = 0; drawWindow(false); });
}

/** After a change of the width or of the size of thumbnails. */
function relayout() {
  if (grid.list && grid.el?.isConnected && listCols().map((c) => c.id).join() !== listShown) return renderMain();
  if (!grid.el?.isConnected || grid.strip) return drawWindow(true);
  const cols = columns();
  if (cols === grid.cols && !grid.virtual) return;
  grid.cols = cols;
  grid.el.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
  grid.rows = makeRows(grid.items, cols);
  if (grid.virtual) { measure(false); drawWindow(true); }
}
const gridSize = new ResizeObserver(() => relayout());

/** Scrolls a photo into the view, making it first if it is far away. */
function reveal(item, inline) {
  if (grid.virtual && !cells.has(item)) {
    const el = grid.el;
    if (grid.strip) {
      const at = grid.items.indexOf(item);
      if (at < 0) return;
      el.scrollLeft = Math.max(0, at * (grid.cellW + STRIP_GAP) - el.clientWidth / 2);
    } else {
      const k = grid.rows.findIndex((r) => r.items?.includes(item));
      if (k < 0) return;
      el.scrollTop = Math.max(0, grid.tops[k] + grid.pad - el.clientHeight / 2);
    }
    drawWindow(true);
  }
  cells.get(item)?.scrollIntoView({ block: "nearest", inline: inline ?? "nearest" });
}

function cellState(item) {
  // A zone is said under the photo only when something is wrong with it: not fitting, or on its way; a missing one is a small sign.
  const odd = plansOf(item).some((p) => ["add", "fix", "check"].includes(p.zone.state) || (p.zone.state === "has" && p.zone.expected));
  const pin = pointOf(item) ? icon("pin") : null;
  if (pin && plansOf(item).some((x) => x.point.state === "set")) pin.classList.add("add");
  const noZone = !odd && lacks.zone(item) ? h("span.warn.no-zone", { title: t("zs_off") }, icon("clock")) : null;
  return [odd ? zoneBadge(item) : h("span.dim.exif", { title: factOf(item, "exposure") ?? "" }, infoLine(item)), noZone, pin];
}
/** The line under a thumbnail in the view, as chosen in the settings. */
function infoLine(item) {
  switch (settings.thumbInfo) {
    case "none": return "";
    case "camera": return [factOf(item, "camera"), factOf(item, "lens")].filter(Boolean).join(" · ");
    case "date": { const d = dayOf(item); return d ? formatDay(d, "short") : ""; }
    case "keywords": return [...keywordsOf(item).values()].map(leafOf).join(", ");
    default: {
      const iso = factOf(item, "iso"), a = factOf(item, "aperture"), sh = factOf(item, "shutter");
      return [sh && sh + " s", a && apertureText(a), iso && "ISO " + iso].filter(Boolean).join(" · ");
    }
  }
}
/** The zone of a photo as it is, or as it will be after a save. */
function zoneBadge(item) {
  const plans = plansOf(item);
  if (!plans.length) return null;
  const p = plans.find((x) => x.zone.state === "fix") ?? plans.find((x) => x.zone.state === "add") ?? plans[0];
  const z = p.zone;
  return z.state === "fix" ? h("span.add", { title: fixText(z) }, t("adds", { offset: z.time.slice(11, 16) + " " + z.offset }))
    : z.state === "has" && z.expected ? h("span.warn", { title: t("wrongZone", z) }, z.offset)
    : z.state === "add" ? h("span.add", { title: season(item, z.offset) }, t("adds", { offset: z.offset })) : z.state === "has" ? h("span", {}, z.offset)
    : z.state === "check" ? h("span.warn", { title: t("checkWhy", { zone: z.zone.replaceAll("_", " ") }) }, t("zs_check")) : h("span.warn", { title: t("zs_" + z.state) }, t("zs_" + z.state));
}

/* ---------- how the photos stand: grid, list or map; their order; where the folder is ---------- */

/** `grid`, `list`, or `map`, which only the view has. */
const arrangement = () => (mode === "view" && settings.viewMap ? "map" : settings.listView ? "list" : "grid");
function setArrange(how) {
  if (how === arrangement()) return;
  const c = how === "map" ? { viewMap: true } : { viewMap: false, listView: how === "list" };
  Object.assign(settings, c);
  renderMain();
  update();
  change(c);
}

/** The path of the open folder, each part a button; the arrow after a part lists its subfolders, as in Bridge. */
function crumbs(path) {
  const parts = [];
  for (const m of path.matchAll(/[^\\/]+/g)) {
    let upTo = path.slice(0, m.index + m[0].length);
    if (/^[A-Za-z]:$/.test(upTo)) upTo += "\\";
    parts.push({ name: m[0], path: upTo });
  }
  if (path.startsWith("/")) parts.unshift({ name: "/", path: "/" });
  // Long paths keep their end; the rest hides under "…".
  const most = 4, hidden = parts.length > most ? parts.splice(0, parts.length - most) : [];
  const last = parts.pop() ?? { name: path, path };
  const arrow = (p) => h("button.crumb-arrow", { type: "button", title: t("subfoldersOf", { name: p.name }), "aria-label": t("subfoldersOf", { name: p.name }), onclick: (e) => subMenu(e, p.path) }, icon("twist"));
  return h("nav.crumbs", { "aria-label": t("path"), title: path },
    hidden.length ? [h("button.crumb", { type: "button", title: hidden.at(-1).path, onclick: (e) => menu(e, hidden.map((p) => [p.path, () => open(p.path)]).reverse()) }, "…"), arrow(hidden.at(-1))] : "",
    parts.map((p) => [h("button.crumb", { type: "button", title: p.path, onclick: () => open(p.path) }, p.name), arrow(p)]),
    h("h1", { title: path }, last.name),
    h("button.crumb-arrow.down", { type: "button", title: t("subfoldersOf", { name: last.name }), "aria-label": t("subfoldersOf", { name: last.name }), onclick: (e) => subMenu(e, last.path) }, icon("down")));
}
/** The subfolders of a folder in a menu under the pointer. */
async function subMenu(e, path) {
  const at = { clientX: e.currentTarget.getBoundingClientRect().left, clientY: e.currentTarget.getBoundingClientRect().bottom + 4, preventDefault() {} };
  if (!children.has(path)) children.set(path, await invoke("list_dirs", { path }).catch(() => []));
  const list = children.get(path);
  menu(at, list.length ? list.map((d) => [(sameDir(d.path, state.folder) ? "✓ " : "") + d.name, () => open(d.path)]) : [[t("noSubfolders"), () => {}, null, true]]);
}

/** The order of the photos: what by, and which way. */
function sortPicker() {
  const desc = !!settings.sortDesc;
  return h("div.sort", { title: sortKey() === "time" ? t("sortHint") : t("sort") },
    h("label.sort-pick", {}, h("span.dim", {}, t("sortBy")),
      h("select", { "aria-label": t("sort"), onchange: (e) => setSort(e.target.value) }, SORTS.map((k) => h("option", { value: k, selected: k === sortKey() }, t("sort_" + k))))),
    iconButton(desc ? "sortDown" : "sortUp", t(desc ? "sortDesc" : "sortAsc"), () => setSort(sortKey(), !desc)));
}

/** Columns of the list: what they show, and what they order by when clicked. */
const LIST_COLS = [
  { id: "pic", w: 52 },
  { id: "name", sort: "name", w: 130, grow: 1.5 },
  { id: "taken", sort: "time", w: 122 },
  { id: "zone", w: 84 },
  { id: "point", w: 54 },
  { id: "camera", sort: "camera", w: 100, grow: 1 },
  { id: "iso", sort: "iso", w: 50 },
  { id: "exposure", w: 92, grow: .6 },
  { id: "rating", sort: "rating", w: 84 },
  { id: "size", sort: "size", w: 66 },
  { id: "kind", sort: "kind", w: 70 },
];
/** Columns that go first when the window is narrow. */
const LIST_DROP = ["kind", "exposure", "size", "zone", "iso", "camera"];
/** The columns that fit the width of the photos. */
function listCols() {
  const room = ($("main").clientWidth || 900) - 60;
  const cols = [...LIST_COLS], width = () => cols.reduce((n, c) => n + c.w + 10, 0);
  const drop = mode === "view" ? LIST_DROP : ["kind", "exposure", "size", "rating", "iso", "camera"];
  for (const id of drop) if (width() > room) cols.splice(cols.findIndex((c) => c.id === id), 1);
  return cols;
}
let listShown = "";
const listTemplate = (cols) => cols.map((c) => (c.grow ? `minmax(${c.w}px, ${c.grow}fr)` : c.w + "px")).join(" ");
function listHead() {
  const key = sortKey(), desc = !!settings.sortDesc, cols = listCols();
  const ids = cols.map((c) => c.id).join();
  if (ids !== listShown) builtRows.clear();
  listShown = ids;
  document.body.style.setProperty("--list-cols", listTemplate(cols));
  return h("div.list-head", { role: "presentation" }, cols.map((c) => c.sort
    ? h("button.col" + (c.sort === key ? ".on" : ""), { type: "button", "data-col": c.id, title: t("sortBy") + " " + t("sort_" + c.sort), onclick: () => setSort(c.sort, c.sort === key ? !desc : c.sort === "rating" || c.sort === "size") },
      t("col_" + c.id), c.sort === key ? icon(desc ? "down" : "up") : "")
    : h("span.col", { "data-col": c.id }, c.id === "pic" ? "" : t("col_" + c.id))));
}
const builtRows = new Map(); // item → row of the list, made before
function rowCell(item) {
  const pic = h("div.pic", {});
  pic.dataset.path = item.files[0];
  const el = h("button.photo.lrow", { type: "button", role: "option", tabIndex: -1, title: item.files.join("\n"),
    onpointerdown: (e) => press(e, item),
    ondblclick: () => doubleClick(item),
    oncontextmenu: (e) => photoMenu(e, item),
  }, pic, ...listShown.split(",").slice(1).map((id) => h("span.col", { "data-col": id })));
  return el;
}
/** Fills the columns of one row; only rows near the view exist, so this is cheap. */
function paintRow(item, el) {
  el.setAttribute("aria-selected", String(state.selected.has(item)));
  const m = markOf(item);
  el.classList.toggle("rejected", m.flag < 0);
  const none = { textContent: "", title: "", replaceChildren() {} };
  const col = (id) => el.querySelector(`[data-col=${id}]`) ?? none;
  const v = videoOf(item), time = localTime(item);
  col("name").replaceChildren(h("span.name", {}, item.name), v?.seconds != null ? h("span.dim", {}, " " + clock(v.seconds)) : "");
  col("taken").textContent = time ? formatDay(time.slice(0, 10), "short") + " " + time.slice(11, 16) : "";
  col("zone").replaceChildren(zoneBadge(item) ?? h("span.dim", {}, factOf(item, "offset") ?? ""));
  const p = pointOf(item), plans = plansOf(item);
  col("point").replaceChildren(plans.some((x) => x.point.state === "remove") ? h("span.warn", { title: t("noPoint") }, "—")
    : p ? h("span" + (plans.some((x) => x.point.state === "set") ? ".add" : ""), { title: place(p) }, icon("pin")) : p === null ? h("span.warn", { title: t("noPoint") }, "—") : "");
  col("camera").textContent = factOf(item, "camera") ?? "";
  col("camera").title = [factOf(item, "camera"), factOf(item, "lens")].filter(Boolean).join("\n");
  col("iso").textContent = factOf(item, "iso") ?? "";
  const a = factOf(item, "aperture"), sh = factOf(item, "shutter");
  col("exposure").textContent = [sh && sh + " s", a && apertureText(a)].filter(Boolean).join(" · ");
  const fresh = item.files.some((f) => state.marks.has(f));
  col("rating").replaceChildren(h("span.mark-line" + (fresh ? ".add" : ""), { title: markText(m) }, m.label ? h("i.dot.c-" + colorOf(m.label)) : "", m.flag > 0 ? icon("flag") : m.flag < 0 ? icon("cross") : "", m.rating ? h("span.stars", {}, stars(m.rating)) : ""));
  col("size").textContent = bytesOf(item) ? size(bytesOf(item)) : "";
  col("kind").textContent = item.badge;
}

/** `keep`: these photos stay on the screen, whatever the filter says now. */
function renderMain(keep = null) {
  const main = $("main");
  cells.clear();
  seen.disconnect();
  main.classList.remove("on-map");
  if (mode === "overview") return renderOverview();
  if (!state.folder) {
    main.replaceChildren(h("div.center.welcome", {}, h("h1", {}, t("welcomeTitle")), h("p.dim", {}, t("welcomeText")),
      h("div.row", {}, h("button.btn.primary", { onclick: async () => { const d = await invoke("pick_folder", { start: null }); if (d) open(d); } }, t("open"))), h("small.dim", {}, t("welcomeDrop"))));
    return;
  }
  const wasMap = main.classList.contains("on-map");
  const at = (wasMap ? main.querySelector(".grid")?.scrollLeft : main.querySelector(".grid")?.scrollTop) ?? 0;
  const items = keep ? inOrder(keep) : visible();
  state.layout = layout(items);
  const favorite = isFavorite(state.folder);
  const how = arrangement(), onMap = how === "map", asList = how === "list";
  main.replaceChildren(
    h("div.top", {},
      h("div.row", {},
        crumbs(state.folder),
        iconButton("star", t(favorite ? "removeFavorite" : "addFavorite"), () => toggleFavorite(state.folder), favorite),
        iconButton("reload", t("reload") + " (F5)", reload),
        h("div.gap"),
        h("button.btn.small.with-icon", { id: "fix-folder", type: "button", title: t("fixFolderTip"), onclick: () => fixFolder() }, icon("wrench"), t("fixFolder") + "…"),
        h("button.icon.edit-top", { id: "edit-top", type: "button", title: editLabel() + " (Ctrl+E)", "aria-label": t("edit"), onpointerenter: (e) => (e.currentTarget.title = editLabel() + " (Ctrl+E)"), onclick: () => (state.selected.size ? editSelected() : note(t("editNone"))) }, icon("pencil")),
        h("div.arrange", { title: t("arrangeTip") + " (G · L · M)" },
          segment([["grid", icon("grid"), t("asGrid")], ["list", icon("list"), t("asList")], ["map", icon("map"), t("asMap")]].map(([v, i, text]) => [v, [i, h("span.arr-word", {}, text)]]), how, setArrange, t("arrangeTip")))),
      noteLine,
      h("div.row.bar-row", {}, h("div.chips", { id: "chips" }), h("div.gap"), h("div.row.bar-tools", {},
        h("label.check.subs-check", { title: t("subfolders") }, h("input", { type: "checkbox", checked: settings.subfolders, onchange: async (e) => {
          if (!(await leave())) return (e.target.checked = settings.subfolders);
          settings.subfolders = e.target.checked;
          open(state.folder, true);
        } }), h("span", {}, t("subfolders"))),
        h("div.steps", {}, iconButton("undo", t("undoStep") + " (Ctrl+Z)", () => travel(past, future)), iconButton("redo", t("redoStep") + " (Ctrl+Y)", () => travel(future, past))),
        h("label.find-name", { title: t("findName") }, icon("find"), search),
        sortPicker())),
      state.missing && h("div.box", {}, h("b", {}, t("noExifTool")), " " + t("noExifToolHint"), h("button.link", { onclick: openSettings }, t("settings")))),
    h("div.line.idle", { id: "line" }, h("i")),
    onMap ? bigMapBox : "",
    asList ? listHead() : "",
    h("div.grid" + (onMap ? ".strip-grid" : asList ? ".list-grid" : ""), { role: "listbox", "aria-multiselectable": "true", tabIndex: 0, onpointerdown: (e) => { if (e.target === e.currentTarget && e.button === 0) select([]); },
      onwheel: (e) => { if ((e.ctrlKey || e.metaKey) && !asList) { e.preventDefault(); thumbBy(e.deltaY < 0 ? 1 : -1); } else if (onMap && e.deltaY && !e.shiftKey) { e.currentTarget.scrollLeft += e.deltaY; e.preventDefault(); } },
      onscroll: (e) => { onGridScroll(); if (asList) main.querySelector(".list-head").scrollLeft = e.currentTarget.scrollLeft; } }),
    h("footer.status-bar", {}, h("div.sb-count"), h("div.sb-missing"), h("div.gap"),
      !onMap && !asList ? h("label.size", { title: t("thumbSize") + " (+ −)" }, icon("photo"),
        h("input", { type: "range", min: THUMB.min, max: THUMB.max, step: 2, value: settings.thumbSize, "aria-label": t("thumbSize"), oninput: (e) => resize({ thumbSize: +e.target.value }) }),
        icon("photo")) : ""));
  const el = main.querySelector(".grid");
  gridSize.disconnect();
  grid.extra = [items.length ? null : h("div.none", {}, t(state.items.length ? "emptyFilter" : "emptyFolder")), state.onlineOnly > 0 ? h("div.none", {}, t("onlineOnly", { n: state.onlineOnly })) : null].filter(Boolean);
  fillGrid(el, items, onMap, asList);
  gridSize.observe(el);
  if (wasMap === onMap) { el[onMap ? "scrollLeft" : "scrollTop"] = at; drawWindow(true); }
  main.classList.toggle("on-map", onMap);
  if (onMap) startBigMap();
}

const reload = () => { children.clear(); renderSide(); overview.of = undefined; if (state.folder) open(state.folder, true); else if (mode === "overview") renderOverview(); };

function renderChips() {
  const chips = $("chips");
  if (!chips) return;
  search.placeholder = t("nameSearch");
  search.setAttribute("aria-label", t("findName"));
  chips.replaceChildren(
    ...filterPills(),
    h("button.link", { title: "Ctrl+A", disabled: !visible().length, onclick: () => select(everything() ? [] : visible()) }, t(everything() ? "clear" : "selectAll")));
}
const everything = () => { const v = visible(); return v.length > 0 && v.every((i) => state.selected.has(i)); };

/** Shows the selection, marks and state of one photo in its cell. */
function paint(item, el) {
  if (el.classList.contains("lrow")) return paintRow(item, el);
  el.setAttribute("aria-selected", String(state.selected.has(item)));
  el.classList.toggle("rejected", mode === "view" && markOf(item).flag < 0);
  el.querySelector(".mark")?.remove();
  if (mode === "view") {
    const m = markOf(item), fresh = item.files.some((f) => state.marks.has(f));
    if (m.rating || m.flag || m.label) el.firstChild.append(h("span.mark" + (fresh ? ".add" : "") + (m.flag < 0 ? ".no" : ""), { title: markText(m) }, m.label ? h("i.dot.c-" + colorOf(m.label)) : "", m.flag > 0 ? icon("flag") : m.flag < 0 ? icon("cross") : "", m.rating ? h("span", {}, stars(m.rating)) : ""));
  }
  el.lastChild.replaceChildren(...cellState(item).filter(Boolean));
  el.querySelector(".clock").textContent = localTime(item)?.slice(11, 16) ?? "";
  const len = el.querySelector(".vlen span"), v = videoOf(item);
  if (len) len.textContent = v?.seconds != null ? clock(v.seconds) : "";
}

/** Refreshes everything that depends on the plan or the selection, without building the grid again. */
function update() {
  renderChips();
  renderStatus();
  renderFilterPanel();
  for (const [item, el] of cells) paint(item, el);
  renderPanel();
  renderPins();
  renderBigPins();
  renderTabs();
  refreshFix();
}

/* ---------- selection and dragging ---------- */

function select(items, anchor) {
  state.selected = new Set(items);
  if (anchor !== undefined) state.anchor = anchor;
  state.note = "";
  update();
  if (mode === "view" && theMap) follow();
}
/** The view shows where the selected photos are, when the map does not show them already. */
function follow() {
  const points = [...state.selected].map(pointOf).filter(Boolean);
  if (!points.length) return;
  const b = L.latLngBounds(points.map((p) => [p.lat, p.lon]));
  if (!theMap.getBounds().contains(b)) theMap.fitBounds(b, { padding: [36, 36], maxZoom: Math.max(theMap.getZoom(), points.length > 1 ? 5 : 12) });
}

function press(e, item) {
  if (e.button !== 0) return;
  $("main").querySelector(".grid").focus({ preventScroll: true });
  const list = visible();
  const had = state.selected.has(item);
  if (e.shiftKey && state.anchor) {
    const [a, b] = [list.indexOf(state.anchor), list.indexOf(item)].sort((x, y) => x - y);
    select([...(e.ctrlKey || e.metaKey ? state.selected : []), ...list.slice(Math.max(a, 0), b + 1)]);
    return;
  }
  if (e.ctrlKey || e.metaKey) {
    const s = new Set(state.selected);
    s[had ? "delete" : "add"](item);
    select(s, item);
    return;
  }
  // A click on one of several selected photos may be the start of dragging all of them.
  if (!had) select([item], item);
  drag(e, () => [...state.selected], () => had && select([item], item));
}

/** Carries photos to the map. Without any movement it was a click. */
function drag(e, get, click) {
  const items = get();
  let ghost = null;
  const map = $("panel").querySelector(".map");
  let dir = null;
  // A folder of the tree under the pointer, other than the one the photos are in.
  const dirAt = (m) => {
    const d = document.elementFromPoint(m.clientX, m.clientY)?.closest("#side .dir[data-path]");
    return d && !items.every((i) => sameDir(dirOf(i.files[0]), d.dataset.path)) ? d : null;
  };
  // Onto the map in the panel, or onto a folder of the tree.
  const over = (m) => {
    if (!map || !map.getClientRects().length) return false;
    const r = map.getBoundingClientRect();
    return m.clientX >= r.left && m.clientX <= r.right && m.clientY >= r.top && m.clientY <= r.bottom;
  };
  const move = (m) => {
    if (!ghost && Math.hypot(m.clientX - e.clientX, m.clientY - e.clientY) < 6) return;
    if (!ghost) document.body.append((ghost = h("div.ghost", {}, items.length === 1 ? items[0].name : t("photos", { n: items.length }))));
    ghost.style.left = m.clientX + "px";
    ghost.style.top = m.clientY + "px";
    map?.classList.toggle("drop", over(m));
    const d = dirAt(m);
    if (d !== dir) {
      dir?.classList.remove("drop");
      (dir = d)?.classList.add("drop");
      ghost.textContent = (items.length === 1 ? items[0].name : t("photos", { n: items.length })) + (d ? " → " + baseName(d.dataset.path) : "");
    }
  };
  const end = (m) => {
    for (const [n, f] of [["pointermove", move], ["pointerup", end], ["pointercancel", end], ["keydown", escape]]) removeEventListener(n, f);
    map?.classList.remove("drop");
    dir?.classList.remove("drop");
    ghost?.remove();
    if (!ghost && m.type === "pointerup") click();
    if (ghost && m.type === "pointerup" && over(m)) {
      select(items, items[0]);
      assign(theMap.mouseEventToLatLng(m));
    } else if (ghost && m.type === "pointerup" && dir) {
      select(items, items[0]);
      moveTo(dir.dataset.path);
    }
  };
  const escape = (k) => k.key === "Escape" && end(k);
  for (const [n, f] of [["pointermove", move], ["pointerup", end], ["pointercancel", end], ["keydown", escape]]) addEventListener(n, f);
}

addEventListener("keydown", (e) => {
  if (state.busy || !$("cover").hidden || document.querySelector("dialog, .menu")) return;
  const ctrl = e.ctrlKey || e.metaKey, key = e.key.toLowerCase();
  if (e.target.matches("input, textarea, select")) return;
  // The overview has no photos to select, rate or move.
  if (mode === "overview" && !e.altKey && !["F1", "F5"].includes(e.key) && !(ctrl && "yz".includes(key))) return;
  const list = visible();
  const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: "up", ArrowDown: "down" }[e.key];
  if (step && !e.altKey && list.length && !e.target.closest(".map")) {
    const from = list.indexOf(state.anchor);
    const to = from >= 0 && typeof step === "string" ? above(list, from, step === "up" ? -1 : 1) : list[Math.min(list.length - 1, Math.max(0, from < 0 ? 0 : from + step))];
    if (e.shiftKey) state.selected.add(to), select(state.selected, to);
    else select([to], to);
    reveal(to);
  } else if (ctrl && key === "a") select(list);
  else if (ctrl && key === "e" && !e.shiftKey && state.selected.size) editSelected();
  else if (ctrl && (key === "y" || (key === "z" && e.shiftKey))) travel(future, past);
  else if (ctrl && key === "z") travel(past, future);
  else if (ctrl && e.shiftKey && key === "c") copyKeywords();
  else if (ctrl && e.shiftKey && key === "v") pasteKeywords();
  else if (ctrl && key === "c") copyPoint();
  else if (ctrl && key === "v") pastePoint();
  else if (ctrl && key === "k" && state.selected.size && mode === KEYWORDS_IN) kwInput.focus();
  else if (e.altKey && !ctrl && /^(Digit|Numpad)[1-9]$/.test(e.code) && settings.spots[e.code.at(-1) - 1]) useSpot(settings.spots[e.code.at(-1) - 1]);
  else if (e.key === " " && state.selected.size && (e.target === document.body || e.target.closest(".grid"))) preview(state.selected.has(state.anchor) ? state.anchor : [...state.selected][0]);
  else if (e.key === "Delete" && state.selected.size) deletePhotos();
  else if (mode === "view" && !ctrl && !e.altKey && /^[0-5]$/.test(e.key) && state.selected.size) markSelected({ rating: +e.key });
  else if (mode === "view" && !ctrl && !e.altKey && ["p", "x", "u"].includes(key) && state.selected.size) markSelected({ flag: { p: 1, x: -1, u: 0 }[key] });
  else if (mode === "view" && !ctrl && !e.altKey && /^[6-9]$/.test(e.key) && state.selected.size) labelSelected(LABELS[e.key - 6][0]);
  else if (!ctrl && !e.altKey && (key === "g" || key === "l" || (key === "m" && mode === "view")) && state.folder) setArrange({ g: "grid", l: "list", m: "map" }[key]);
  else if (e.key === "F5") reload();
  else if (e.key === "F1") showKeys();
  else if (!ctrl && (e.key === "+" || e.key === "=") && state.folder) thumbBy(1);
  else if (!ctrl && e.key === "-" && state.folder) thumbBy(-1);
  else if (e.key === "Escape") select([]);
  else return;
  e.preventDefault();
});
/** The photo in the next row that is closest to the one below or above; days make rows of uneven length. */
function above(list, from, way) {
  if (grid.strip) return list[from];
  const rows = grid.rows.filter((r) => r.items);
  const k = rows.findIndex((r) => r.items.includes(list[from]));
  const next = rows[k + way];
  if (k < 0 || !next) return list[from];
  return next.items[Math.min(rows[k].items.indexOf(list[from]), next.items.length - 1)];
}

/* ---------- menu and large pictures ---------- */

function menu(e, entries) {
  e.preventDefault();
  document.querySelector(".menu")?.close();
  const back = document.activeElement;
  const el = h("div.menu", { role: "menu" }, entries.filter(Boolean).map(([label, run, keys, off]) => label === "-" ? h("hr") :
    h("button", { type: "button", role: "menuitem", disabled: !!off, onclick: () => { el.close(); run(); } }, h("span", {}, label), keys && h("kbd", {}, keys))));
  const outside = (x) => !el.contains(x.target) && el.close();
  el.close = () => { el.remove(); removeEventListener("pointerdown", outside, true); removeEventListener("blur", el.close); back?.focus?.({ preventScroll: true }); };
  el.onkeydown = (k) => {
    const all = [...el.querySelectorAll("button:not(:disabled)")], way = { ArrowDown: 1, ArrowUp: -1 }[k.key];
    if (k.key === "Escape" || k.key === "Tab") el.close();
    else if (way) all.at((all.indexOf(document.activeElement) + way) % all.length).focus();
    else return;
    k.preventDefault();
    k.stopPropagation();
  };
  document.body.append(el);
  const r = el.getBoundingClientRect();
  el.style.left = Math.max(4, Math.min(e.clientX, innerWidth - r.width - 6)) + "px";
  el.style.top = Math.max(4, Math.min(e.clientY, innerHeight - r.height - 6)) + "px";
  el.querySelector("button:not(:disabled)")?.focus({ preventScroll: true });
  addEventListener("pointerdown", outside, true);
  addEventListener("blur", el.close);
}

function photoMenu(e, item) {
  if (!state.selected.has(item)) select([item], item);
  const path = item.files[0], files = filesOf(state.selected);
  menu(e, [
    [t("preview"), () => preview(item), t("space")],
    [t("openFile"), () => invoke("open_file", { path }).catch(failed)],
    [editLabel() + (settings.editor ? "" : "…"), editSelected, "Ctrl+E"],
    [t("reveal"), () => invoke("reveal_file", { path }).catch(failed)],
    ["-"],
    [t("copyPoint"), copyPoint, "Ctrl+C", ![...state.selected].some(pointOf)],
    [t("pastePoint"), pastePoint, "Ctrl+V", !state.copied],
    [t("removePointLong"), removePoints, "", ![...state.selected].some(pointOf)],
    [t("spotAdd") + "…", () => addSpot(selectedPoint()), "", !selectedPoint() || !!spotAt(selectedPoint())],
    [t("fixTitle") + "…", () => fixFolder("clock", true)],
    ...(mode === KEYWORDS_IN ? [["-"],
      [t("kwCopy"), copyKeywords, "Ctrl+Shift+C", !taggable().some((i) => keywordsOf(i).size)],
      [state.copiedKeywords?.length ? t("kwPaste", { list: state.copiedKeywords.map(leafOf).join(", ") }) : t("kwPasteNone"), pasteKeywords, "Ctrl+Shift+V", !state.copiedKeywords?.length]] : []),
    ...(mode === "view" ? [["-"],
      [t("pick"), () => markSelected({ flag: 1 }), "P"],
      [t("reject"), () => markSelected({ flag: -1 }), "X"],
      [t("unflag"), () => markSelected({ flag: 0 }), "U", ![...state.selected].some((i) => markOf(i).flag)],
      ["-"],
      ...LABELS.map(([name, c], n) => [t("c_" + c), () => labelSelected(name), n < 4 ? String(n + 6) : ""]),
      [t("labelNone"), () => labelSelected(""), "", ![...state.selected].some((i) => markOf(i).label)]] : []),
    ["-"],
    [t("moveTo", { n: state.selected.size }) + "…", moveSelected],
    [t("deleteN", { n: state.selected.size }) + "…", deletePhotos, "Del"],
  ]);
}

function copyPoint() {
  const p = pointOf(state.selected.has(state.anchor) ? state.anchor : [...state.selected][0] ?? { files: [] }) || [...state.selected].map(pointOf).find(Boolean);
  if (!p) return;
  state.copied = p;
  note(t("copied", { point: place(p) }));
}
const pastePoint = () => state.copied && state.selected.size && assign({ lat: state.copied.lat, lng: state.copied.lon });
function forgetSelected() {
  setPositions(() => filesOf(state.selected).forEach(dropEdits));
  replan();
}

/* ---------- editing in another program ---------- */

/** The name of the editor chosen in the settings, such as "Photoshop"; empty when none is. */
const editorName = () => (settings.editor ? baseName(settings.editor).replace(/\.(exe|app|cmd|bat|sh|appimage)$/i, "") : "");
const editLabel = () => (settings.editor ? t("editIn", { app: editorName() }) : t("editPick"));
/** The file that goes to the editor: of a raw file and its JPEG the raw one (it comes last), unless the settings say the JPEG. */
const editFileOf = (item) => (item.raw && settings.editRaw !== false ? item.files.at(-1) : item.files[0]);
const EDIT_MANY = 10;
/** Asks for the program to edit photos in and remembers it; false when the user chose none. */
async function pickEditor() {
  const path = await invoke("pick_editor").catch(failed);
  if (!path) return false;
  await change({ editor: path });
  return true;
}
/** Opens photos in the chosen editor; without one, asks for it first. */
async function editItems(items) {
  items = [...items];
  if (!items.length) return;
  if (!settings.editor && !(await pickEditor())) return;
  if (items.length > EDIT_MANY && !(await ask(t("editManyQ", { n: items.length, app: editorName() }), t("editManyText"), t("editManyYes", { n: items.length }), t("cancel")))) return;
  try {
    await invoke("edit_files", { paths: items.map(editFileOf) });
    note(t("editOpened", { n: items.length, app: editorName() }));
  } catch (e) {
    if (e?.code !== "editor") failed(e);
    else if ((await ask(t("editorGoneQ", { app: editorName() }), t("editorGoneText", { path: settings.editor }), t("editorOther"), t("cancel"))) && (await pickEditor())) editItems(items);
  }
}
const editSelected = () => editItems(state.selected);

/** Shows a photo of the grid; moving on moves the selection too. */
/** A double click shows the photo large, opens it in the program of the system or in the editor, as the settings say. */
const doubleClick = (item) =>
  settings.doubleClick === "open" ? invoke("open_file", { path: item.files[0] }).catch(failed)
  : settings.doubleClick === "edit" ? editItems([item])
  : preview(item);
function preview(item) {
  const list = visible().includes(item) ? visible() : grid.items;
  loupe(list.map((i) => ({
    item: i, path: i.files[0], name: i.name, video: i.kind.startsWith("video"), codec: videoOf(i)?.codec,
    text: () => {
      const time = localTime(i), z = plansOf(i).map((p) => p.zone).find((x) => x.offset), p = pointOf(i);
      return [time ? when(time) + " " + (z?.offset ?? "") : t("zs_noDate"), p ? place(p) : t("noPoint")];
    },
  })), Math.max(0, list.indexOf(item)), (at) => { select([list[at]], list[at]); reveal(list[at]); });
}

function loupe(list, at, moved) {
  const pic = h("div.loupe-pic"), text = h("div.loupe-text"), back = iconButton("left", t("previous"), () => go(-1)), next = iconButton("right", t("next"), () => go(1));
  const large = (path) => convertFileSrc("view/" + path, "pt") + "?" + generation;
  function show() {
    const p = list[at], mine = at;
    const small = h("img", { alt: p.name, draggable: false, src: thumb(p.path), onerror: () => small.remove() });
    pic.replaceChildren(small);
    if (p.video) play(p, mine);
    else {
      const big = h("img", { alt: p.name, draggable: false, src: large(p.path) });
      big.decode().then(() => mine === at && pic.replaceChildren(big), () => {});
    }
    // The next one is ready before it is asked for.
    const after = list[at + 1];
    if (after && !after.video) setTimeout(() => { if (mine === at && pic.isConnected) new Image().src = large(after.path); }, 300);
    text.replaceChildren(h("b", {}, p.name), ...p.text().map((x) => h("span.dim", {}, x)), h("div.gap"), h("span.dim", {}, t("ofPhotos", { some: num(at + 1), all: num(list.length) })),
      h("button.btn.small", { type: "button", onclick: () => invoke("open_file", { path: p.path }).catch(failed) }, t("openFile")),
      p.item && h("button.btn.small.edit-btn", { type: "button", title: "Ctrl+E", onclick: () => editItems([p.item]) }, editLabel()));
    back.disabled = !at;
    next.disabled = at === list.length - 1;
  }
  function play(p, mine) {
    if (playable(p.codec) === false) return cannotPlay(p, pic);
    const v = h("video.loupe-video", { controls: true, autoplay: true, preload: "auto", poster: thumb(p.path), disablePictureInPicture: true });
    const broken = () => mine === at && pic.isConnected && cannotPlay(p, pic);
    v.onloadedmetadata = () => { if (!v.videoWidth) broken(); else if (mine === at) pic.replaceChildren(v); };
    v.onerror = broken;
    // The sound stays as it was set last time.
    v.volume = +(localStorage.getItem("volume") ?? 1);
    v.muted = localStorage.getItem("muted") === "1";
    v.onvolumechange = () => { localStorage.setItem("volume", v.volume); localStorage.setItem("muted", v.muted ? "1" : "0"); };
    v.src = videoSrc(p.path);
  }
  function go(way) {
    if (!list[at + way]) return;
    at += way;
    show();
    moved?.(at);
  }
  const d = h("dialog.loupe", { tabIndex: -1, onclose: () => d.remove(), onkeydown: (e) => {
    const way = { ArrowLeft: -1, ArrowUp: -1, ArrowRight: 1, ArrowDown: 1 }[e.key];
    if (way) go(way);
    else if (e.key === " ") d.close();
    else return;
    e.preventDefault();
    e.stopPropagation();
  } }, h("div.loupe-main", {}, back, pic, next), h("div.row", {}, text, iconButton("cross", t("close") + " (Esc)", () => d.close())));
  pic.ondblclick = () => d.close();
  document.body.append(d);
  show();
  d.showModal();
  d.focus();
}

/* ---------- positions ---------- */

const filesOf = (items) => [...items].flatMap((i) => i.files);

function assign(at) {
  if (!state.selected.size) return note(t("selectFirst"));
  const p = { lat: +at.lat.toFixed(7), lon: +(((at.lng + 180) % 360 + 360) % 360 - 180).toFixed(7) };
  // Among several photos, those that already have a position in the file are not moved without asking.
  const all = [...state.selected];
  const kept = all.filter((i) => pointOf(i) && !i.files.some((f) => state.positions.has(f)));
  const put = (items) => {
    setPositions(() => filesOf(items).forEach((f) => { state.positions.set(f, p); state.origin.delete(f); }));
    replan();
  };
  if (!kept.length || kept.length === all.length) {
    state.note = "";
    return put(all);
  }
  put(all.filter((i) => !kept.includes(i)));
  note(t("keptPoints", { n: kept.length }), [t("moveToo"), () => { note(""); put(kept); }]);
}
function removePoints() {
  setPositions(() => filesOf(state.selected).forEach((f) => {
    if (state.facts.get(f)?.point) state.positions.set(f, null);
    else state.positions.delete(f);
    state.origin.delete(f);
  }));
  replan();
}
function forgetPoints() {
  setPositions(() => filesOf(state.selected).forEach((f) => { state.positions.delete(f); state.origin.delete(f); }));
  replan();
}
function note(text, action = null) {
  state.note = text;
  state.noteAction = action;
  renderTabs();
}

let theMap, tiles, pins;
const mapBox = h("div.map");

const Tiles = L.TileLayer.extend({ getTileUrl: (c) => convertFileSrc(`tile/${settings.map}/${c.z}/${c.x}/${c.y}`, "pt") });

function makeTiles() {
  const topo = settings.map === "topo";
  return new Tiles("", { maxZoom: 19, maxNativeZoom: topo ? 17 : 19, attribution: '© <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors' + (topo ? ", SRTM · © OpenTopoMap (CC-BY-SA)" : "") });
}
function setTiles() {
  tiles?.remove();
  tiles = makeTiles().addTo(theMap);
}

let grow;
function setWide(wide) {
  document.body.classList.toggle("wide", wide);
  grow.replaceChildren(icon(wide ? "shrink" : "grow"));
  grow.title = grow.ariaLabel = t(wide ? "smallerMap" : "biggerMap");
}

function startMap() {
  const el = h("div", { style: "position:absolute" });
  grow = iconButton("grow", t("biggerMap"), () => setWide(!document.body.classList.contains("wide")));
  grow.classList.add("grow");
  mapBox.append(el, grow, finder.el, targetBar);
  const [lat, lon, zoom] = settings.mapView ?? [49.8, 15.5, 5];
  theMap = L.map(el, { worldCopyJump: true, attributionControl: false, zoomSnap: 0.5 }).setView([lat, lon], zoom);
  L.control.attribution({ prefix: false }).addTo(theMap);
  pins = L.layerGroup().addTo(theMap);
  setTiles();
  new ResizeObserver(() => theMap.invalidateSize({ pan: false })).observe(mapBox);
  theMap.on("contextmenu", mapMenu);
  theMap.on("zoomend", renderPins);
  let timer;
  theMap.on("moveend", () => {
    clearTimeout(timer);
    timer = setTimeout(() => { const c = theMap.getCenter().wrap(); change({ mapView: [c.lat, c.lng, theMap.getZoom()] }); }, 1500);
  });
}

/** A right click always asks: a slip of the mouse must not move photos. */
function mapMenu(e) {
  const p = { lat: +e.latlng.lat.toFixed(7), lon: +(((e.latlng.lng + 180) % 360 + 360) % 360 - 180).toFixed(7) }, here = spotAt(p), n = state.selected.size;
  menu(e.originalEvent, [
    n ? [t("placeHere", { n }), () => assign(e.latlng)] : [t("selectFirst"), () => {}, "", true],
    ["-"],
    [t("spotAddHere"), () => addSpot(p), "", !!here],
    here && [t("spotRename") + ": " + here.name, () => addSpot(here, here)],
  ]);
}

/** `50.0875, 14.4214`, `50.0875N, 14.4214E`, `N 50.0875 E 14.4214` or `50°05'15"N 14°25'17"E`. */
function parsePoint(text) {
  const n = `(-?\\d+(?:\\.\\d+)?)\\s*°?\\s*(?:(\\d+(?:\\.\\d+)?)\\s*['′’]\\s*)?(?:(\\d+(?:\\.\\d+)?)\\s*(?:["″”]|''))?`;
  const after = text.match(new RegExp(`^\\s*${n}\\s*([NS])?\\s*[,;\\s]\\s*${n}\\s*([EW])?\\s*$`, "i"));
  const before = after ? null : text.match(new RegExp(`^\\s*([NS])\\s*${n}\\s*[,;\\s]\\s*([EW])\\s*${n}\\s*$`, "i"));
  const m = after ? [after.slice(1, 5), after.slice(5, 9)] : before ? [[...before.slice(2, 5), before[1]], [...before.slice(6, 9), before[5]]] : null;
  if (!m) return null;
  const [lat, lon] = m.map(([d, min = 0, s = 0, side = ""]) => (Math.abs(d) + min / 60 + s / 3600) * (d[0] === "-" || /[SW]/i.test(side) ? -1 : 1));
  return Math.abs(lat) <= 90 && Math.abs(lon) <= 180 ? { lat: +lat.toFixed(7), lon: +lon.toFixed(7) } : null;
}
function countryName(c) {
  try {
    return new Intl.DisplayNames(getLang(), { type: "region" }).of(c.country) + (c.state ? " " + c.state : "");
  } catch {
    return c.country;
  }
}

/** A field above a map that finds cities, favorite places and coordinates. */
function placeFinder(pick) {
  const list = h("div.options", { hidden: true, role: "listbox" });
  let found = [], on = 0, asked = 0;
  const input = h("input", { type: "search", spellcheck: false, autocomplete: "off", oninput: search, onfocus: search, onblur: () => (list.hidden = true),
    onkeydown: (e) => {
      if (e.key === "Escape") input.value ? (input.value = "", search()) : input.blur();
      else if (e.key === "Enter") found[on] && choose(found[on]);
      else if (e.key === "ArrowDown" || e.key === "ArrowUp") { on = Math.max(0, Math.min(found.length - 1, on + (e.key === "ArrowDown" ? 1 : -1))); draw(); } else return;
      e.preventDefault();
      e.stopPropagation();
    } });
  async function search() {
    const text = input.value.trim(), mine = ++asked, q = plain(text), p = parsePoint(text);
    const own = settings.spots.filter((s) => !q || plain(s.name).includes(q)).map((s) => ({ ...s, kind: "spot" }));
    const cities = p || text.length < 2 ? [] : await invoke("find_cities", { query: text });
    if (mine !== asked || document.activeElement !== input) return;
    found = p ? [{ ...p, name: place(p), kind: "point" }] : [...own, ...cities];
    on = 0;
    draw(text);
  }
  function draw(text) {
    list.hidden = !found.length && !(text?.length > 1);
    list.replaceChildren(...(found.length ? found.map((c, i) => h("button" + (i === on ? ".on" : ""), { type: "button", tabIndex: -1, onpointerdown: (e) => { e.preventDefault(); choose(c); } },
      h("span", {}, c.name, c.also && h("small.dim", {}, " " + c.also)), h("small", {}, c.kind === "spot" ? "★" : c.kind ? "" : countryName(c)))) : [h("div.none", { style: "padding:10px" }, t("placeNone"))]));
    list.children[on]?.scrollIntoView({ block: "nearest" });
  }
  function choose(c) {
    asked++;
    input.value = c.name;
    input.blur();
    pick(c, c.kind ? 14 : 11);
  }
  const el = h("div.pick.find", {}, icon("find"), input, list);
  L.DomEvent.disableClickPropagation(el);
  L.DomEvent.disableScrollPropagation(el);
  const texts = () => { input.placeholder = input.ariaLabel = t("findPlace"); };
  return { el, input, texts };
}
const ring = (map, p) => L.circleMarker([p.lat, p.lon], { radius: 13, color: "#f0a030", weight: 3, fill: false, interactive: false }).addTo(map);

let target = null, targetRing = null;
const targetBar = h("div.target", { hidden: true });
const finder = placeFinder((c, zoom) => { theMap.setView([c.lat, c.lon], zoom); setTarget(c); });
function setTarget(c) {
  targetRing?.remove();
  target = c;
  targetRing = c && ring(theMap, c);
  if (!c) finder.input.value = "";
  renderTarget();
}
/** The place that was found, ready for the selected photos. */
function renderTarget() {
  finder.texts();
  targetBar.hidden = !target;
  if (!target) return;
  const n = state.selected.size;
  targetBar.replaceChildren(h("span", {}, n ? "" : t("selectToPlace")), n ? h("button.btn.small.primary", { onclick: () => { const p = target; setTarget(null); assign({ lat: p.lat, lng: p.lon }); } }, t("placeHere", { n })) : "",
    target.kind === "spot" || spotAt(target) ? "" : iconButton("star", t("spotAdd"), () => addSpot(target, null)),
    iconButton("cross", t("close"), () => setTarget(null)));
}

/** Shows these photos on the map; false when none of them has a position. */
function fitMap(items) {
  const points = [...items].map(pointOf).filter(Boolean);
  if (points.length) theMap.fitBounds(L.latLngBounds(points.map((p) => [p.lat, p.lon])), { padding: [36, 36], maxZoom: 15 });
  return points.length > 0;
}
/** Photos without a position: the map shows the city that gives the folder its zone, where they were probably taken. */
async function toZone() {
  const zone = (state.folders.length > 1 ? state.folders.find((f) => f.zone.source === "own")?.zone : null) ?? state.zone;
  if (!zone?.id.includes("/")) return;
  const name = city(zone.id), found = await invoke("find_cities", { query: name }).catch(() => []);
  const c = found.find((x) => plain(x.name) === plain(name) || plain(x.also ?? "").includes(plain(name))) ?? null;
  if (c) theMap.setView([c.lat, c.lon], 7);
}

/** Shows on pins which photos are selected, without making the pins again. */
function markPins(shown) {
  for (const { marker, items, zi } of shown) {
    const on = items.some((i) => state.selected.has(i));
    marker.getElement()?.firstChild?.classList.toggle("on", on);
    marker.setZIndexOffset(on ? 1000 : zi);
  }
}

/** Photos closer than a pin on the screen share one pin. */
let pinsMade = null, pinsShown = [];
function renderPins() {
  if (!theMap) return;
  const list = mode === "view" ? visible() : state.items, zoom = theMap.getZoom();
  const key = [list, zoom, ...basis()];
  if (pinsMade && key.every((x, i) => x === pinsMade[i])) return markPins(pinsShown);
  pinsMade = key;
  const groups = new Map();
  for (const i of list) {
    const p = pointOf(i);
    if (!p) continue;
    const xy = theMap.project([p.lat, p.lon], zoom).divideBy(30).round();
    const fresh = i.files.some((f) => state.positions.has(f));
    const key = `${xy.x} ${xy.y} ${fresh}`;
    if (!groups.has(key)) groups.set(key, { p, fresh, items: [] });
    groups.get(key).items.push(i);
  }
  pins.clearLayers();
  pinsShown = [];
  for (const g of groups.values()) {
    const on = g.items.some((i) => state.selected.has(i));
    const html = h("div.pin" + (g.fresh ? ".new" : "") + (on ? ".on" : ""), {}, num(g.items.length));
    const names = g.items.slice(0, 8).map((i) => i.name).join("\n") + (g.items.length > 8 ? "\n" + t("more", { n: g.items.length - 8 }) : "");
    const zi = g.fresh ? 500 : 0;
    const marker = L.marker([g.p.lat, g.p.lon], { icon: L.divIcon({ html, className: "", iconSize: null, iconAnchor: [13, 13] }), title: names, zIndexOffset: on ? 1000 : zi })
      .on("click", () => {
        select(g.items, g.items[0]);
        reveal(g.items[0]);
      })
      .on("contextmenu", mapMenu)
      .addTo(pins);
    pinsShown.push({ marker, items: g.items, zi });
  }
}

/* ---------- the photos of the view on a large map ---------- */

const bigMapBox = h("div.map.big-map");
let bigMap = null, bigPins = null, bigTiles = null, bigFitted = "";
const bigHint = h("div.lib-hint", { hidden: true }), bigNote = h("div.big-note", { hidden: true, role: "status" });


/** The map of the view: made once, then only moved between layouts. */
function startBigMap() {
  if (!bigMap) {
    const el = h("div", { style: "position:absolute;inset:0" });
    bigMapBox.append(el, bigHint, bigNote);
    bigMap = L.map(el, { worldCopyJump: true, attributionControl: false, zoomSnap: 0.5 }).setView([30, 10], 2);
    L.control.attribution({ prefix: false }).addTo(bigMap);
    bigPins = L.layerGroup().addTo(bigMap);
    new ResizeObserver(() => bigMap.invalidateSize({ pan: false })).observe(bigMapBox);
    bigMap.on("zoomend", renderBigPins);
  }
  if (bigTiles?.map !== settings.map) {
    bigTiles?.remove();
    bigTiles = makeTiles().addTo(bigMap);
    bigTiles.map = settings.map;
  }
  requestAnimationFrame(() => {
    bigMap.invalidateSize({ pan: false });
    // A new folder or other filters: the map shows all that is left.
    const key = state.folder + "\n" + JSON.stringify(vf) + state.filter + state.facts.size;
    if (key !== bigFitted) {
      bigFitted = key;
      const points = visible().map(pointOf).filter(Boolean);
      if (points.length) bigMap.fitBounds(L.latLngBounds(points.map((p) => [p.lat, p.lon])), { padding: [50, 50], maxZoom: 14, animate: false });
    }
    renderBigPins();
  });
}

/** Photos close to each other on the screen share a pin; a click selects them. */
let bigMade = null, bigShown = [];
function renderBigPins() {
  if (!bigMap || !bigMapBox.isConnected) return;
  const list = visible(), zoom = bigMap.getZoom(), key = [list, zoom, ...basis()];
  if (bigMade && key.every((x, i) => x === bigMade[i])) return markPins(bigShown);
  bigMade = key;
  const groups = new Map();
  for (const i of list) {
    const p = pointOf(i);
    if (!p) continue;
    const xy = bigMap.project([p.lat, p.lon], zoom).divideBy(44).round();
    const key = xy.x + " " + xy.y;
    if (!groups.has(key)) groups.set(key, { lat: 0, lon: 0, items: [] });
    const g = groups.get(key);
    g.items.push(i);
    g.lat += p.lat;
    g.lon += p.lon;
  }
  bigPins.clearLayers();
  bigShown = [];
  for (const g of groups.values()) {
    const on = g.items.some((i) => state.selected.has(i));
    const html = h("div.pin.lib-pin" + (on ? ".on" : ""), {}, num(g.items.length));
    const names = g.items.slice(0, 8).map((i) => i.name).join("\n") + (g.items.length > 8 ? "\n" + t("more", { n: g.items.length - 8 }) : "");
    const marker = L.marker([g.lat / g.items.length, g.lon / g.items.length], { icon: L.divIcon({ html, className: "", iconSize: null, iconAnchor: [15, 15] }), title: names, zIndexOffset: on ? 1000 : 0 })
      .on("click", () => { select(g.items, g.items[0]); reveal(g.items[0], "start"); })
      .on("dblclick", () => bigMap.fitBounds(L.latLngBounds(g.items.map(pointOf).map((p) => [p.lat, p.lon])), { padding: [60, 60], maxZoom: 17 }))
      .addTo(bigPins);
    bigShown.push({ marker, items: g.items, zi: 0 });
  }
  const without = list.filter((i) => pointOf(i) === null).length;
  bigHint.hidden = groups.size > 0 || !state.facts.size;
  bigHint.replaceChildren(h("p", {}, t(list.length ? "bigNoPoints" : "emptyFilter")));
  // Photos without a position are only in the strip; the map says so.
  bigNote.hidden = !without || !state.facts.size;
  bigNote.textContent = without ? t("bigWithout", { n: without }) : "";
}

async function phoneDialog() {
  let folder = settings.phoneFolder, minutes = settings.phoneMinutes, all = settings.phoneLibrary && settings.favorites.length > 0;
  const source = h("div");
  const path = h("span.dim");
  const line = h("p.dim", { id: "phone", role: "status" });
  const times = h("div");
  const go = h("button.btn.primary", {}, t("find"));
  const show = () => {
    path.textContent = folder || "";
    source.replaceChildren(...(settings.favorites.length ? [segment([[false, t("phoneOne")], [true, t("phoneAll")]], all, (v) => { all = v; show(); }, t("phoneFolder"))] : []));
    path.parentElement && (path.parentElement.hidden = all);
    times.replaceChildren(segment([5, 15, 30, 60, 120].map((n) => [n, t("minutes", { n })]), minutes, (n) => { minutes = n; show(); }, t("phoneMinutes")));
    go.disabled = !folder && !all;
  };
  setTimeout(show);
  await dialog(".big",
    h("h2", {}, t("fromPhone")), h("p.dim", {}, t("phoneText")),
    h("div.set", {}, h("b", {}, t("phoneFolder")), h("div.stack", {}, source, h("div.row", {}, path, h("button.btn", { onclick: async () => {
      const d = await invoke("pick_folder", { start: folder });
      if (d) { folder = d; show(); }
    } }, t("choose"))))),
    h("div.set", {}, h("b", {}, t("phoneMinutes")), times), line,
    (d) => {
      d.addEventListener("close", () => state.reading && invoke("cancel"));
      go.onclick = async () => {
        go.disabled = true;
        state.reading = true;
        try {
          const r = await invoke("suggest", { folder: all ? null : folder, minutes });
          const targets = new Set(filesOf(fixTargets()));
          r.found = r.found.filter((s) => targets.has(s.path));
          if (!d.open) return;
          Object.assign(settings, { phoneFolder: folder, phoneMinutes: minutes, phoneLibrary: all });
          // What was placed by hand is not overwritten.
          const found = r.found.filter((s) => !state.positions.has(s.path));
          if (!found.length) {
            line.textContent = t(r.known ? "phoneNothing" : "phoneNoPoints") + (r.onlineOnly ? " " + t("onlineOnly", { n: r.onlineOnly }) : "");
            return;
          }
          setPositions(() => found.forEach((s) => { state.positions.set(s.path, s.point); state.origin.set(s.path, s); }));
          d.close();
          await replan();
          note(t("phoneFound", { n: found.length }));
        } catch (e) {
          if (e?.code !== "cancelled") line.textContent = errorText(e);
        } finally {
          state.reading = false;
          go.disabled = false;
        }
      };
      return h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, t("cancel")), go);
    });
}

/* ---------- wrong clocks ---------- */

const when = (iso, style = "medium") => new Date(iso + "Z").toLocaleString(getLang(), { timeZone: "UTC", dateStyle: style, timeStyle: "medium" });
/** The old and the new time, without repeating the date. */
function fixText(z) {
  const next = z.was.slice(0, 10) === z.time.slice(0, 10) ? new Date(z.time + "Z").toLocaleTimeString(getLang(), { timeZone: "UTC" }) : when(z.time, "short");
  return `${when(z.was, "short")} ${z.from ?? ""} → ${next} ${z.offset}`.replace(/ {2,}/g, " ");
}
/** Files whose zone does not fit their place or their folder. */
const wrongZones = () => state.items.filter((i) => plansOf(i).some((p) => p.zone.state === "has" && p.zone.expected));

/** `scope`: "selected" or "folder"; by default the selection, if there is one. */
async function fixDialog(scope) {
  const some = state.selected.size > 0 && state.selected.size < state.items.length;
  scope = some ? scope ?? "selected" : "folder";
  const all = (scope === "selected" ? [...state.selected] : state.items).filter((i) => i.files.some((f) => state.facts.get(f)?.taken));
  if (!all.length) return note(t("zs_noDate"));
  // Every camera has its own clock.
  const cameras = new Map();
  for (const i of all) {
    const c = i.files.map((f) => state.facts.get(f)?.camera).find(Boolean) ?? t("otherCamera");
    if (!cameras.has(c)) cameras.set(c, []);
    cameras.get(c).push(i);
  }
  const right = (i) => i.files.every((f) => { const z = state.plan.get(f)?.zone; return z?.state === "has" && !z.expected; });
  const off = [...cameras].filter(([, items]) => items.every(right)).map(([c]) => c);
  const on = new Set([...cameras.keys()].filter((c) => scope === "selected" || off.length === cameras.size || !off.includes(c)));
  const chosen = () => [...cameras].flatMap(([c, items]) => (on.has(c) ? items : []));

  // The right time of one photo is the easiest thing to know, so it comes first; unchanged, it only adds the zone.
  let mode = "hand", taken = null, clock = settings.defaultZone, sign = 1;
  const field = (max, label) => h("input", { type: "number", min: 0, max, value: 0, "aria-label": label, oninput: () => { mode = "hand"; draw(); } });
  const [hours, minutes, seconds] = [field(99999, t("hours")), field(59, t("minutesLong")), field(59, t("seconds"))];
  const fix = () => {
    const n = (i) => Math.max(0, Math.trunc(+i.value) || 0);
    return mode === "home" ? { clock, shift: 0, zone: taken } : { clock: null, zone: taken, shift: mode === "hand" ? sign * (n(hours) * 3600 + n(minutes) * 60 + n(seconds)) : 0 };
  };
  // The right time of one photo is easier to know than the difference.
  const example = () => { const items = chosen(), can = (i) => localBase(i); return (state.anchor && items.includes(state.anchor) && can(state.anchor) ? state.anchor : items.find(can)) ?? null; };
  const localBase = (i) => i.files.map((f) => state.facts.get(f)).find((f) => f?.taken && !f.videoClock)?.taken ?? null;
  const exact = h("input", { type: "datetime-local", step: 1, "aria-label": t("fixHand"), oninput: () => {
    const base = example() && localBase(example()), at = Date.parse(exact.value + "Z");
    if (!base || !Number.isFinite(at)) return;
    const diff = Math.round((at - Date.parse(base + "Z")) / 1000), s = Math.abs(diff);
    [sign, mode] = [diff < 0 ? -1 : 1, "hand"];
    [hours.value, minutes.value, seconds.value] = [Math.floor(s / 3600), Math.floor((s % 3600) / 60), s % 60];
    draw();
  } });
  const cams = h("div.stack"), modes = h("div.stack"), target = h("div"), preview = h("div.preview", { role: "status" });
  const go = h("button.btn.primary");
  let asked = 0;
  async function show() {
    const mine = ++asked, items = chosen(), f = fix();
    go.disabled = !items.length;
    go.textContent = t("useFor", { n: items.length });
    if (!items.length) return preview.replaceChildren();
    // The core says what would happen, so the example is what will really be written.
    const some = [...new Set([items[0], items[items.length >> 1], items[items.length - 1]])].map((i) => i.files[0]);
    const r = await invoke("make_plan", { request: { positions: [...state.positions], addZones: false, fixes: some.map((x) => [x, f]) }, folder: state.folder });
    if (mine !== asked) return;
    const plans = new Map(r.plan.files.map((p) => [p.path, p]));
    preview.replaceChildren(...some.map((x) => {
      const z = plans.get(x)?.zone;
      return h("div", {}, h("span.dim", {}, baseName(x)), z?.state === "fix" ? h("b", {}, fixText(z)) : h("span.dim", {}, z?.state === "has" ? t("fixNothing") : t("zs_" + z?.state)));
    }));
  }
  const radio = (value, label, ...rest) => h("div", {}, h("label.check", {}, h("input", { type: "radio", name: "clock", value, checked: mode === value, onchange: () => { mode = value; draw(); } }), h("span", {}, label)), rest);
  const home = h("div.under"), signs = h("div"), shown = h("div.exact");
  const byHand = h("details.shift", {}, h("summary", {}, t("fixShift")), h("div.row", {}, signs, hours, "h", minutes, "min", seconds, "s"));
  const hand = h("div.under.stack", {}, shown, byHand);
  function draw() {
    if (!modes.childElementCount) modes.append(radio("hand", t("fixHand"), hand), radio("home", t("fixHome"), home), radio("zone", t("fixZone")));
    for (const r of modes.querySelectorAll("input[type=radio]")) r.checked = r.value === mode;
    home.replaceChildren(zonePicker(clock, (z) => { clock = z; mode = "home"; draw(); }));
    signs.replaceChildren(segment([[1, t("later")], [-1, t("earlier")]], sign, (v) => { sign = v; mode = "hand"; draw(); }, t("fixHand")));
    const item = example();
    shown.hidden = !item;
    // Without a photo to tell the time of, the difference is the only way.
    if (!item) byHand.open = true;
    if (item && document.activeElement !== exact) {
      shown.replaceChildren(h("img", { alt: "", src: thumb(item.files[0]) }), h("div", {}, h("small.dim", {}, item.name), exact));
      const f = fix();
      exact.value = new Date(Date.parse(localBase(item) + "Z") + (mode === "hand" ? f.shift : 0) * 1000).toISOString().slice(0, 19);
    }
    show();
  }
  const drawTarget = () => target.replaceChildren(zonePicker(taken ?? state.zone.id, (z) => { taken = z; drawTarget(); show(); }), h("p.hint", {}, t(taken ? "fixTargetAll" : "fixTargetHint")));
  if (cameras.size > 1) cams.append(...[...cameras].map(([c, items]) => h("label.check", {}, h("input", { type: "checkbox", checked: on.has(c), onchange: (e) => { on[e.target.checked ? "add" : "delete"](c); draw(); } }), h("span", {}, c, h("span.dim", {}, " · " + t("photos", { n: items.length }))))));
  drawTarget();
  draw();
  let reopen = null;
  await dialog(".big", h("h2", {}, t("fixTitle")), h("p.dim", {}, t("fixText")),
    some && ((d) => h("div.set", {}, h("b", {}, t("fixFor")), segment([["folder", t("fixForFolder", { n: state.items.length })], ["selected", t("fixForSelected", { n: state.selected.size })]], scope, (v) => {
      if (v === scope) return;
      reopen = v;
      d.close();
    }, t("fixFor")))),
    cameras.size > 1 && h("div.set", {}, h("b", {}, t("fixCameras")), cams),
    h("div.set", {}, h("b", {}, t("fixTarget")), target),
    h("div.set", {}, h("b", {}, t("fixClock")), modes),
    h("div.set", {}, h("b", {}, t("fixPreview")), preview),
    (d) => {
      go.onclick = () => {
        const f = fix();
        const items = chosen();
        setPositions(() => filesOf(items).forEach((x) => state.fixes.set(x, f)));
        d.close();
        // A zone chosen for the photos is also the zone of their folder, if no other photo there would get it.
        const dirs = taken ? [...new Set(items.map((i) => dirOf(i.files[0])))].filter((dir) =>
          !state.folders.some((x) => sameDir(x.path, dir) && x.zone.source === "own" && x.zone.id === taken)
          && state.items.every((i) => !sameDir(dirOf(i.files[0]), dir) || items.includes(i) || i.files.every((x) => { const z = state.facts.get(x); return z?.offset || !z?.taken; }))) : [];
        if (dirs.length) applyZone(taken, dirs);
        else replan();
      };
      return h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, t("cancel")), go);
    });
  if (reopen) {
    // In "Fix folder" the list follows what the dialog is for.
    // (`fix` in here is the shift of this dialog.)
    fixScope(reopen === "selected" && state.selected.size > 0);
    fixDialog(reopen);
  }
}
function forgetFixes() {
  setPositions(() => state.fixes.clear());
  replan();
}

/* ---------- favorite places ---------- */

const spots = h("div.spots");
/** Closer than about 100 m counts as the same place. */
const near = (a, b) => Math.abs(a.lat - b.lat) < 0.001 && Math.abs(a.lon - b.lon) < 0.001 / Math.max(0.1, Math.cos(a.lat * Math.PI / 180));
const spotAt = (p) => p && settings.spots.find((s) => near(s, p));
const selectedPoint = () => [...state.selected].map(pointOf).find(Boolean);

function useSpot(s) {
  theMap.setView([s.lat, s.lon], Math.max(theMap.getZoom(), 13));
  if (state.selected.size) assign({ lat: s.lat, lng: s.lon });
}

function renderSpots() {
  const p = selectedPoint(), here = spotAt(p), n = state.selected.size;
  const all = [...state.selected], on = (s) => all.length > 0 && all.every((i) => { const q = pointOf(i); return q && near(q, s); });
  spots.replaceChildren(
    h("div.spots-title", {}, icon("star"), h("span", {}, t("spots")), p && !here ? h("button.link", { onclick: () => addSpot(p) }, "+ " + t("spotAdd")) : ""),
    settings.spots.length ? h("div.chips", {}, settings.spots.map((s, i) => h("span.chip.spot" + (on(s) ? ".on" : ""), { oncontextmenu: (e) => spotMenu(e, s, i) },
      h("button", { type: "button", title: (n ? t("spotPlace") : t("spotShow")) + (i < 9 ? ` (Alt+${i + 1})` : ""), onclick: () => useSpot(s) }, s.name),
      h("button.x", { type: "button", title: t("spotRemove", s), "aria-label": t("spotRemove", s), onclick: () => removeSpot(s) }, icon("cross")))))
      : h("small", {}, t("spotsEmpty")));
}

function spotMenu(e, s, i) {
  const p = selectedPoint();
  menu(e, [
    [t("spotPlace"), () => useSpot(s), i < 9 && `Alt+${i + 1}`, !state.selected.size],
    [t("spotShow"), () => theMap.setView([s.lat, s.lon], Math.max(theMap.getZoom(), 13))],
    ["-"],
    [t("spotRename"), () => addSpot(s, s)],
    [t("spotMove"), () => saveSpots([...settings.spots.filter((x) => x !== s), { name: s.name, lat: p.lat, lon: p.lon }]), "", !p || near(p, s)],
    [t("spotRemoveShort"), () => removeSpot(s)],
  ]);
}

async function saveSpots(list) {
  await change({ spots: list.sort((a, b) => a.name.localeCompare(b.name, getLang())) });
  renderSpots();
  renderTarget();
}
async function removeSpot(s) {
  if (await ask(t("spotRemove", s), t("spotRemoveText"), t("spotRemoveYes"), t("cancel"), true)) saveSpots(settings.spots.filter((x) => x.name !== s.name || x.lat !== s.lat || x.lon !== s.lon));
}

/** Saves a new place, or renames `old`. The name of the next town is offered. */
async function addSpot(p, old = null) {
  const input = h("input", { type: "text", style: "width:100%", maxLength: 60, placeholder: t("spotName"), "aria-label": t("spotName"), spellcheck: false, value: old?.name ?? "" });
  const taken = h("small.warn", { hidden: true });
  const check = () => {
    const other = settings.spots.find((s) => s !== old && s.name.toLowerCase() === input.value.trim().toLowerCase());
    taken.hidden = !other;
    taken.textContent = other ? t("spotTaken", other) : "";
  };
  input.oninput = check;
  if (!old && p.name && !p.kind) input.value = p.name;
  else if (!old) invoke("nearest_city", { lat: p.lat, lon: p.lon }).then((name) => {
    if (name && !input.value) { input.value = name; input.select(); check(); }
  }).catch(() => {});
  const answer = await dialog("", h("h2", {}, t(old ? "spotRename" : "spotAdd")), old ? "" : h("p.dim", {}, place(p), " · ", t("spotText")), h("p", { style: "margin-top:12px" }, input), taken, (d) => {
    input.onkeydown = (e) => e.key === "Enter" && d.close("yes");
    return h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, t("cancel")), h("button.btn.primary", { onclick: () => d.close("yes") }, t("spotSave")));
  });
  const name = input.value.trim();
  if (answer !== "yes" || !name) return;
  const same = (s) => s === old || s.name.toLowerCase() === name.toLowerCase();
  await saveSpots([...settings.spots.filter((s) => !same(s)), { name, lat: +p.lat.toFixed(7), lon: +p.lon.toFixed(7) }]);
  note(t("spotSaved", { name }));
}

/* ---------- panel ---------- */

const plain = (s) => s.normalize("NFD").replace(/[\u0300-\u036f]/g, "").replaceAll("_", " ").toLowerCase();

/** A field that finds a time zone by city. */
function zonePicker(value, pick) {
  const list = h("div.options", { hidden: true, role: "listbox" });
  let found = [], on = 0;
  const input = h("input", { type: "text", value, placeholder: t("zoneSearch"), "aria-label": t("zoneSearch"), spellcheck: false,
    onfocus: () => { input.select(); search(""); },
    oninput: () => search(input.value),
    onblur: () => { list.hidden = true; input.value = value; },
    onkeydown: (e) => {
      if (e.key === "Escape") input.blur(), e.stopPropagation();
      else if (e.key === "Enter" && found[on]) choose(found[on]);
      else if (e.key === "ArrowDown" || e.key === "ArrowUp") { on = Math.max(0, Math.min(found.length - 1, on + (e.key === "ArrowDown" ? 1 : -1))); draw(); } else return;
      e.preventDefault();
    } });
  const choose = (z) => { value = z; input.blur(); pick(z); };
  function search(text) {
    const q = plain(text.trim());
    found = q ? zones.filter((z) => plain(z).includes(q)).sort((a, b) => plain(b.split("/").pop()).startsWith(q) - plain(a.split("/").pop()).startsWith(q)) : [value, ...new Set(Object.values(settings.zones)), settings.defaultZone].filter((z, i, a) => z && a.indexOf(z) === i);
    found = found.slice(0, 60);
    on = 0;
    draw();
  }
  function draw() {
    list.hidden = false;
    list.replaceChildren(...(found.length ? found.map((z, i) => h("button" + (i === on ? ".on" : ""), { type: "button", tabIndex: -1, onpointerdown: (e) => { e.preventDefault(); choose(z); } }, h("span", {}, z.replaceAll("_", " ")), h("small", {}, offsetsOf(z)))) : [h("div.none", { style: "padding:12px" }, t("zoneNone"))]));
    list.children[on]?.scrollIntoView({ block: "nearest" });
  }
  return h("div.pick", {}, input, list);
}
const clocks = new Map();
/** Winter and summer offsets of a zone in a year; `null` where the year does not have just these two. */
function seasons(zone, year) {
  const key = zone + year;
  if (!clocks.has(key)) {
    let found = null;
    try {
      const f = new Intl.DateTimeFormat("en", { timeZone: zone, timeZoneName: "longOffset" });
      const at = (month) => f.formatToParts(Date.UTC(year, month, 15)).find((p) => p.type === "timeZoneName").value.replace("GMT", "") || "+00:00";
      const [jan, jul] = [at(0), at(6)];
      const all = new Set(Array.from({ length: 12 }, (_, m) => at(m)));
      const [winter, summer] = [jan, jul].sort((x, y) => minutesOf(x) - minutesOf(y));
      if (all.size === 1 || (all.size === 2 && jan !== jul)) found = { winter, summer };
    } catch { /* a zone that this system does not know */ }
    clocks.set(key, found);
  }
  return clocks.get(key);
}
const thisYear = new Date().getFullYear();
function offsetsOf(zone) {
  const s = seasons(zone, thisYear);
  return !s ? "" : s.winter === s.summer ? s.winter : `${s.winter} / ${s.summer}`;
}
const minutesOf = (o) => (o[0] === "-" ? -1 : 1) * (o.slice(1, 3) * 60 + +o.slice(4, 6));
const zoneFormats = new Map();
/** The offset of a zone at a local time; close enough for sorting. */
function offsetAt(zone, time) {
  try {
    if (!zoneFormats.has(zone)) zoneFormats.set(zone, new Intl.DateTimeFormat("en", { timeZone: zone, timeZoneName: "longOffset" }));
    return zoneFormats.get(zone).formatToParts(Date.parse(time + "Z")).find((p) => p.type === "timeZoneName").value.replace("GMT", "") || "+00:00";
  } catch {
    return "+00:00";
  }
}
/** Says why photos of one folder get different offsets. */
function explainZone(zone) {
  const years = new Set([...state.facts.values()].map((f) => f.taken && +f.taken.slice(0, 4)).filter(Boolean));
  const found = [...(years.size ? years : [thisYear])].map((y) => seasons(zone, y));
  const [a] = found;
  if (!found.every((s) => s && s.winter === a.winter && s.summer === a.summer)) return t("offsetsByDate");
  return a.winter === a.summer ? t("offsetsOne", { offset: a.winter }) : t("offsetsTwo", a);
}
function season(item, offset) {
  const taken = item.files.map((f) => state.facts.get(f)?.taken).find(Boolean);
  const s = taken && state.zone && seasons(state.zone.id, +taken.slice(0, 4));
  return !s || s.winter === s.summer ? "" : offset === s.summer ? t("summerTime") : offset === s.winter ? t("winterTime") : "";
}

/** Sets the zone of folders, the opened one by default; `null` lets a folder take it over again. */
async function setZone(zone, ...folders) {
  step();
  await applyZone(zone, folders);
}
/** Like `setZone`, as a part of a step that was already remembered. */
async function applyZone(zone, folders) {
  for (const folder of folders.length ? folders : [state.folder]) settings = await invoke("set_zone", { folder, zone });
  renderSide();
  await replan();
}

const hintText = (x) => t("hint", { n: x.files, zone: x.zone.replaceAll("_", " ") });
/** Everything about zones that needs a look, in one box; each line has one way to deal with it. */
function notices() {
  const many = state.folders.length > 1, lines = [];
  const named = (folder, text) => (many ? [h("b", {}, baseName(folder) + ": "), text] : text);
  for (const x of state.hints) lines.push([named(x.folder, hintText(x)), t("hintUse"), () => setZone(x.zone, x.folder)]);
  const wrong = wrongZones();
  if (wrong.length) lines.push([t("wrongZones", { n: wrong.length }), t("fixOpen"), () => { select(wrong, wrong[0]); fix.only = true; startFix("clock").then(() => fixDialog("selected")); }]);
  // A photo waits for a check because of a hint above, which then says what to do.
  const checks = state.items.filter((i) => plansOf(i).some((p) => p.zone.state === "check"));
  if (checks.length && !state.hints.length) lines.push([t("checkN", { n: checks.length }), t("showThem"), () => select(checks, checks[0])]);
  if (!lines.length) return "";
  return h("div.box.notes", { role: "status" }, lines.map(([text, label, run]) => h("div", {}, text, h("button.link", { onclick: run }, label))));
}
let pickingFor = null; // the subfolder whose zone is being chosen
const focused = (el) => (setTimeout(() => el.querySelector("input")?.focus()), el);

/** Subfolders with their zones, when the opened folder shows them. */
function subZones() {
  if (state.folders.length < 2) return "";
  const counts = new Map(state.folders.map((f) => [f.path, { add: 0, check: 0, has: 0 }]));
  for (const p of state.plan.values()) {
    const c = [...counts].find(([d]) => sameDir(d, dirOf(p.path)))?.[1];
    const s = p.zone.state === "fix" ? "has" : p.zone.state;
    if (c && s in c) c[s]++;
  }
  const name = (path) => (sameDir(path, state.folder) ? t("subThis") : path.slice(state.folder.replace(/[\\/]+$/, "").length + 1));
  const zoneName = (z) => z.replaceAll("_", " ");
  const same = new Set(state.folders.map((f) => f.zone.id)).size === 1;
  return h("div.subs", {},
    h("p.sub-intro", {}, same ? t("subsSame", { n: state.folders.length, zone: zoneName(state.folders[0].zone.id) }) : t("subsMixed", { n: state.folders.length })),
    h("div.sub-list", {}, state.folders.map((f) => {
      const c = counts.get(f.path);
      const what = [c.add && t("n_add", { n: c.add }), c.check && h("span.warn", {}, t("n_check", { n: c.check })), c.has && t("n_has", { n: c.has })].filter(Boolean);
      const editing = pickingFor === f.path;
      return h("div.sub" + (editing ? ".editing" : ""), { title: f.path },
        h("div.sub-head", {}, h("span.sub-name", {}, name(f.path)),
          h("button.zone-btn" + (f.zone.source === "own" ? ".own" : ""), { type: "button", title: t("src_" + f.zone.source), onclick: () => { pickingFor = editing ? null : f.path; refreshFix(); } }, zoneName(f.zone.id), icon("down"))),
        what.length ? h("small", {}, what.flatMap((w, i) => (i ? [" · ", w] : [w]))) : "",
        editing && focused(zonePicker(f.zone.id, (z) => { pickingFor = null; setZone(z, f.path); })),
        editing && h("small", {}, t("src_" + f.zone.source), f.zone.source === "own" && !sameDir(f.path, state.folder) ? [" · ", h("button.link", { onclick: () => { pickingFor = null; setZone(null, f.path); } }, t("z_reset"))] : ""));
    })),
    !same && (pickingFor === "*" ? focused(zonePicker("", (z) => { pickingFor = null; zoneForAll(z); }))
      : h("button.btn.small", { type: "button", onclick: () => { pickingFor = "*"; refreshFix(); } }, t("zoneForAll"))));
}
/** One zone for the open folder and all its subfolders: their own zones give way to it. */
async function zoneForAll(zone) {
  step();
  const own = state.folders.filter((f) => f.zone.source === "own" && !sameDir(f.path, state.folder)).map((f) => f.path);
  for (const folder of own) settings = await invoke("set_zone", { folder, zone: null });
  await applyZone(zone, [state.folder]);
}

const detailPart = h("div.part.chosen", { "data-fold": "p:details" }), tools = h("div");
const noteLine = h("p.step-note", { role: "status", hidden: true });
let kwInput;
const kwChips = h("div.chips.kw-chips"), kwHelp = h("small"), kwTitle = h("h2"), kwRecent = h("div.chips.kw-recents", { hidden: true });
/** The second way of giving keywords, chosen in the settings: the whole library as a tree with a check box at each keyword, as in Lightroom Classic. */
const kwTree = h("div.kw-check-tree", { role: "tree" }), kwTreeOpen = new Map();
let kwTreeQuery = "";
const kwTreeFind = h("input", { type: "search", spellcheck: false, autocomplete: "off", oninput: (e) => { kwTreeQuery = e.target.value; renderKwTree(); },
  onkeydown: (e) => { if (e.key === "Escape") { e.stopPropagation(); e.target.value ? (e.target.value = kwTreeQuery = "", renderKwTree()) : e.target.blur(); } } });
const kwTreeBox = h("div.kw-tree-box", { hidden: true }, h("label.find-name.kw-tree-find", {}, icon("find"), kwTreeFind), kwTree);
const kwPart = h("div.part.keywords.chosen", { "data-fold": "p:keywords" }, h("div.title", {}, kwTitle), kwChips, keywordPicker(), kwRecent, kwTreeBox, kwHelp);
const placeTitle = h("div.place-title");
const placePart = h("div.part.place.chosen", { "data-fold": "p:place" }, placeTitle, mapBox, spots, tools);

/* ---------- the large preview at the top of the panel ---------- */

const previewTitle = h("h2"), previewBox = h("div.preview-box"), previewCap = h("div.preview-cap");
const previewGrip = h("div.preview-grip", { role: "separator", "aria-orientation": "horizontal", tabIndex: 0 });
const previewPart = h("div.part.preview-part", { "data-fold": "p:preview" }, h("div.title", {}, previewTitle), previewBox, previewGrip, previewCap);
let previewShown = null, previewGen = -1;
const PREVIEW = { min: 120, normal: 260 };
const fitPreview = (v) => Math.round(Math.max(PREVIEW.min, Math.min(v, innerHeight * 0.7)));
/** The photo the preview shows: the one clicked last among the selected. */
const previewItem = () => (!state.selected.size ? null : state.selected.has(state.anchor) ? state.anchor : [...state.selected][0]);
function renderPreview() {
  previewTitle.textContent = t("previewTitle");
  previewGrip.title = previewGrip.ariaLabel = t("previewHeight");
  previewPart.style.setProperty("--preview-h", fitPreview(settings.previewHeight || PREVIEW.normal) + "px");
  const item = previewItem(), n = state.selected.size;
  previewCap.replaceChildren(...(item ? [h("b", {}, item.name), n > 1 ? h("span.dim", {}, t("previewOf", { n })) : "",
    h("button.btn.small.edit-cap", { type: "button", title: editLabel() + " (Ctrl+E)", onclick: editSelected }, icon("pencil"), n > 1 ? t("editN", { n }) : t("edit"))] : []));
  if (folded("p:preview") || (item === previewShown && generation === previewGen)) return;
  previewShown = item;
  previewGen = generation;
  if (!item) return previewBox.replaceChildren(h("span.dim.preview-none", {}, t("previewNone")));
  const path = item.files[0], mine = item;
  const small = h("img", { alt: item.name, draggable: false, src: thumb(path), onerror: () => small.remove() });
  previewBox.replaceChildren(small);
  if (isVideo(item)) {
    const codec = videoOf(item)?.codec;
    if (playable(codec) === false) return cannotPlay({ path, codec }, previewBox);
    const v = h("video", { controls: true, preload: "metadata", poster: thumb(path), disablePictureInPicture: true });
    v.onloadedmetadata = () => { if (previewShown === mine && v.videoWidth) previewBox.replaceChildren(v); };
    v.onerror = () => previewShown === mine && cannotPlay({ path, codec }, previewBox);
    v.volume = +(localStorage.getItem("volume") ?? 1);
    v.muted = localStorage.getItem("muted") === "1";
    v.src = videoSrc(path);
    return;
  }
  const big = h("img", { alt: item.name, draggable: false, src: convertFileSrc("view/" + path, "pt") + "?" + generation });
  big.decode().then(() => previewShown === mine && previewBox.replaceChildren(big), () => {});
}
previewBox.ondblclick = () => previewItem() && preview(previewItem());
{
  let saveHeight;
  const set = (v) => {
    settings.previewHeight = fitPreview(v);
    previewPart.style.setProperty("--preview-h", settings.previewHeight + "px");
    clearTimeout(saveHeight);
    saveHeight = setTimeout(() => change({ previewHeight: settings.previewHeight }), 400);
  };
  previewGrip.onpointerdown = (e) => {
    if (e.button !== 0) return;
    e.preventDefault();
    try { previewGrip.setPointerCapture(e.pointerId); } catch { /* gone */ }
    const from = e.clientY, was = previewBox.getBoundingClientRect().height;
    previewGrip.onpointermove = (m) => set(was + m.clientY - from);
    previewGrip.onpointerup = previewGrip.onpointercancel = () => (previewGrip.onpointermove = previewGrip.onpointerup = previewGrip.onpointercancel = null);
  };
  previewGrip.ondblclick = () => set(PREVIEW.normal);
  previewGrip.onkeydown = (e) => {
    const by = { ArrowUp: -24, ArrowDown: 24 }[e.key];
    if (!by) return;
    e.preventDefault();
    e.stopPropagation();
    set(previewBox.getBoundingClientRect().height + by);
  };
}

/** A click on the title of a part folds it or opens it again; the app remembers it. */
$("panel").addEventListener("click", (e) => {
  const title = e.target.closest("h2"), part = title?.closest(".part[data-fold]");
  if (!part || e.target.closest("button, input, a")) return;
  toggleFold(part.dataset.fold);
  part.classList.toggle("folded", folded(part.dataset.fold));
  title.setAttribute("aria-expanded", String(!folded(part.dataset.fold)));
  if (part === placePart && !folded("p:place")) theMap?.invalidateSize();
  if (part === previewPart) renderPreview();
});

function renderPanel() {
  const panel = $("panel");
  const shown = !!state.folder && mode !== "overview";
  panel.hidden = $("split").hidden = !shown;
  document.body.style.gridTemplateColumns = shown ? "" : "var(--side-w, 248px) minmax(0, 1fr)";
  if (!shown) return;
  // Only what belongs to the selected photos; the whole folder is fixed in "Fix folder".
  const parts = (settings.viewMap ? [previewPart, markPart, timePart, textPart, kwPart, detailPart] : [previewPart, markPart, timePart, placePart, textPart, kwPart, detailPart])
    // The large preview can be switched off in the settings.
    .filter((p) => p !== previewPart || settings.showPreview !== false);
  if (parts.some((el, i) => panel.children[i] !== el) || panel.childElementCount !== parts.length) panel.replaceChildren(...parts);
  for (const p of parts) if (p.dataset.fold) p.classList.toggle("folded", folded(p.dataset.fold));

  const n = state.selected.size;
  placeTitle.replaceChildren(h("h2", {}, t("position"), h("span.tag", {}, n ? t("selected", { n }) : t("noneSelected"))));
  mapBox.dataset.drop = t("dropHere");
  if (!tools.contains(document.activeElement) || document.activeElement.type !== "text") {
    const files = filesOf(state.selected);
    tools.className = "part";
    tools.style.cssText = "padding:0;border:0";
    tools.replaceChildren(...(n ? [
      h("small", {}, t("mapHelpSel", { n })),
      h("div.row", {},
        h("button.btn.small", { disabled: ![...state.selected].some(pointOf), onclick: removePoints }, t("removePoint")),
        files.some((f) => state.positions.has(f)) && h("button.btn.small", { onclick: forgetPoints }, t("undoPoint")))] : [h("small", {}, t("mapHelp"))]));
  }
  renderSpots();
  renderTarget();
  renderKeywords();
  renderMarks();
  renderTime();
  renderTexts();
  renderDetails();
  renderPreview();
}

/* ---------- date and time of the selected photos ---------- */

const timePart = h("div.part.time-part.chosen", { "data-fold": "p:time" });
/** The zone a photo has, or gets after a save; `null` without one. */
function zoneOfItem(item) {
  const z = plansOf(item).map((p) => p.zone).find((z) => z.state === "fix" || z.state === "add") ?? plansOf(item)[0]?.zone;
  return z && (z.state === "has" || z.state === "fix" || z.state === "add") ? z.offset : null;
}
/** The zone of the folder a photo lies in. */
const folderZone = (item) => state.folders.find((x) => sameDir(x.path, dirOf(item.files[0])))?.zone.id ?? state.zone?.id ?? null;
function renderTime() {
  const items = [...state.selected].filter(known);
  timePart.hidden = !items.length;
  if (!items.length) return;
  const times = items.map(localTime).filter(Boolean).sort();
  const day = (x) => x.slice(0, 10), clockOf = (x) => new Date(x + "Z").toLocaleTimeString(getLang(), { timeZone: "UTC", hour: "2-digit", minute: "2-digit" });
  const taken = !times.length ? t("zs_noDate")
    : times[0] === times.at(-1) ? when(times[0])
    : day(times[0]) === day(times.at(-1)) ? `${dayText(day(times[0]))}, ${clockOf(times[0])} – ${clockOf(times.at(-1))}`
    : `${when(times[0], "short")} – ${when(times.at(-1), "short")}`;
  const lacking = items.filter((i) => plansOf(i).some((p) => p.zone.state === "off") && lacks.zone(i));
  const offsets = [...new Set(items.map(zoneOfItem).filter(Boolean))];
  const wrong = items.filter((i) => plansOf(i).some((p) => p.zone.state === "has" && p.zone.expected));
  const zones = [...new Set(lacking.map(folderZone).filter(Boolean))];
  const zoneText = offsets.length ? offsets.join(", ") : "";
  timePart.replaceChildren(
    h("div.title", {}, h("h2", {}, t("dateTime"))),
    h("dl.details.time-facts", {},
      h("dt", {}, t("d_taken")), h("dd", {}, taken),
      h("dt", {}, t("zone")), h("dd", {}, zoneText && h("span", {}, zoneText), zoneText && lacking.length ? " · " : "", lacking.length ? h("span.warn", {}, t("zoneLacksN", { n: lacking.length })) : zoneText ? "" : "—")),
    wrong.length ? h("p.box.notes", {}, t("wrongZones", { n: wrong.length })) : "",
    h("div.row.time-actions", {},
      lacking.length ? h("button.btn.small.with-icon", { type: "button", id: "zone-now", title: t("zoneNowTip"), disabled: !!state.busy, onclick: () => zoneNow(lacking) }, icon("clock"),
        zones.length === 1 ? t("zoneNow", { zone: zones[0].replaceAll("_", " "), n: lacking.length }) : t("zoneNowOwn", { n: lacking.length })) : "",
      h("button.btn.small", { type: "button", id: "fix-time", onclick: () => fixFolder("clock", true) }, t("fixTitle") + "…")));
}
/** The selected photos get the zone of their folder; written at once, the note after it offers to take it back. */
async function zoneNow(items) {
  if (state.busy) return;
  await flush();
  const files = filesOf(items).filter((f) => state.plan.get(f)?.zone.state === "off");
  if (!files.length) return;
  settle(() => files.forEach((f) => state.zoneFor.add(f)));
  await replan();
  const plan = await invoke("review", { request: request(), only: files });
  if (!plan.files.some(waits)) {
    settle(() => files.forEach((f) => state.zoneFor.delete(f)));
    return replan();
  }
  await save();
}

/* ---------- keywords ---------- */

/** Keywords are paths, names from the top of the tree joined by `|`, as Lightroom Classic writes them. */
const KSEP = "|";
const keyText = (k) => k.split(KSEP).join(" › ");
const leafOf = (k) => k.split(KSEP).pop();
const parentsOf = (k) => k.split(KSEP).slice(0, -1).join(KSEP);
const lower = (s) => s.toLocaleLowerCase();
const sameKeys = (a, b) => [...a].sort().join("\n") === [...b].sort().join("\n");
/** The keywords a file will have. */
const keywordsOfFile = (f) => state.keywords.get(f) ?? state.facts.get(f)?.keywords ?? [];
/** The keywords of an item, from all its files. */
function keywordsOf(item) {
  const out = new Map();
  for (const f of item.files) if (state.facts.has(f)) for (const k of keywordsOfFile(f)) if (!out.has(lower(k))) out.set(lower(k), k);
  return out;
}
/** What a user typed; `>` separates levels, as in Lightroom. */
function cleanKeyword(text) {
  const names = text.split(/[|>]/).map((n) => n.replace(/[\u0000-\u001f\u007f]/g, "").replace(/\s+/g, " ").trim()).filter(Boolean);
  return names.length ? names.join(KSEP) : null;
}
const taggable = () => [...state.selected].filter((i) => i.files.some((f) => state.facts.has(f) && !state.facts.get(f).error));

/** Adds keywords to the selected photos, one or a list, or takes one away. */
function tagSelected(add, remove) {
  const files = filesOf(taggable()).filter((f) => state.facts.has(f) && !state.facts.get(f).error);
  const adding = [add ?? []].flat();
  if (!files.length || (!adding.length && !remove)) return;
  setPositions(() => files.forEach((f) => {
    let list = keywordsOfFile(f);
    if (remove) list = list.filter((k) => lower(k) !== lower(remove));
    for (const a of adding) if (!list.some((k) => lower(k) === lower(a))) list = [...list, a];
    if (sameKeys(list, state.facts.get(f).keywords ?? [])) state.keywords.delete(f);
    else state.keywords.set(f, list);
  }));
  replan();
}

/** The library, and whatever the photos of this folder already have. */
function keywordChoices() {
  const all = new Map();
  const add = (k) => all.has(lower(k)) || all.set(lower(k), k);
  for (const list of state.keywords.values()) list.forEach(add);
  for (const f of state.facts.values()) (f.keywords ?? []).forEach(add);
  settings.keywords.forEach(add);
  return [...all.values()];
}

function keywordPicker() {
  const list = h("div.options", { hidden: true, role: "listbox" });
  let found = [], on = 0;
  kwInput = h("input", { type: "text", spellcheck: false,
    oninput: () => search(kwInput.value),
    // The section is low in the panel, and the list opens above the field.
    onfocus: () => { kwInput.scrollIntoView({ block: "center" }); search(kwInput.value); },
    onblur: () => { list.hidden = true; },
    onkeydown: (e) => {
      if (e.key === "Escape") kwInput.value ? search(kwInput.value = "") : kwInput.blur(), e.stopPropagation();
      else if (e.key === "Enter" && found[on]) choose(found[on]);
      else if (e.key === "ArrowDown" || e.key === "ArrowUp") { on = Math.max(0, Math.min(found.length - 1, on + (e.key === "ArrowDown" ? 1 : -1))); draw(); } else return;
      e.preventDefault();
    } });
  async function choose(k) {
    kwInput.value = "";
    list.hidden = true;
    applyKeywords(k.paths ?? [k.path]);
  }
  function search(text) {
    if (text.includes(",")) {
      // Several at once: each name is the known keyword it stands for, or a new one.
      const paths = [...new Map(text.split(",").map(resolveKeyword).filter(Boolean).map((k) => [lower(k), k])).values()];
      found = paths.length ? [{ paths }] : [];
      on = 0;
      return draw();
    }
    const typed = cleanKeyword(text);
    if (!typed) {
      // Before typing: the keywords of this folder first, then the library.
      const mine = new Set([...state.selected].flatMap((i) => [...keywordsOf(i).keys()]));
      found = keywordChoices().filter((k) => !mine.has(lower(k))).slice(0, 40).map((path) => ({ path }));
      on = 0;
      return draw();
    }
    const q = plain(typed.replaceAll(KSEP, " "));
    const mine = new Set([...state.selected].flatMap((i) => [...keywordsOf(i).keys()]));
    const score = (k) => (plain(leafOf(k)).startsWith(q) ? 0 : plain(leafOf(k)).includes(q) ? 1 : 2) * 1000 + k.length;
    found = keywordChoices().filter((k) => plain(k.replaceAll(KSEP, " ")).includes(q) && !mine.has(lower(k))).sort((a, b) => score(a) - score(b)).slice(0, 30).map((path) => ({ path }));
    if (!keywordChoices().some((k) => lower(k) === lower(typed))) found.push({ path: typed, fresh: true });
    on = 0;
    draw();
  }
  function draw() {
    list.hidden = !found.length;
    list.replaceChildren(...found.map((k, i) => h("button" + (i === on ? ".on" : ""), { type: "button", tabIndex: -1, onpointerdown: (e) => { e.preventDefault(); choose(k); } },
      k.paths ? h("span", {}, t("kwAddAll", { list: k.paths.map(keyText).join(", ") }))
        : [h("span", {}, k.fresh ? t("kwNew", { name: keyText(k.path) }) : leafOf(k.path)), h("small", {}, k.fresh ? "" : keyText(parentsOf(k.path)))])));
    list.children[on]?.scrollIntoView({ block: "nearest" });
  }
  return h("div.pick", {}, kwInput, list);
}

/** A typed name: the known keyword with that path or, if only one has it, with that last name; else a new one. */
function resolveKeyword(text) {
  const typed = cleanKeyword(text);
  if (!typed) return null;
  const known = keywordChoices();
  return known.find((k) => lower(k) === lower(typed)) ?? (() => { const same = known.filter((k) => lower(leafOf(k)) === lower(typed)); return same.length === 1 ? same[0] : typed; })();
}

/** Gives keywords to the selected photos and remembers them as used lately. */
async function applyKeywords(paths) {
  if (!paths.length) return;
  tagSelected(paths);
  const recent = [...paths, ...(settings.recentKeywords ?? []).filter((r) => !paths.some((p) => lower(p) === lower(r)))].slice(0, 10);
  settings = await invoke("learn_keywords", { paths }).catch(() => settings);
  settings = await invoke("set_settings", { change: { recentKeywords: recent } }).catch(() => settings);
  renderKeywords();
}

function copyKeywords() {
  const item = state.selected.has(state.anchor) ? state.anchor : [...state.selected][0];
  if (!item) return;
  state.copiedKeywords = [...keywordsOf(item).values()];
  note(t("kwCopied", { n: state.copiedKeywords.length }));
}
const pasteKeywords = () => state.copiedKeywords?.length && state.selected.size && applyKeywords(state.copiedKeywords);

function renderKeywords() {
  const items = taggable();
  const asTree = settings.keywordView === "tree";
  kwChips.hidden = asTree;
  kwTreeBox.hidden = !asTree;
  if (asTree) renderKwTree(items);
  kwTitle.textContent = t("keywords");
  kwInput.placeholder = t("kwAdd") + " (Ctrl+K)";
  kwInput.setAttribute("aria-label", t("kwAdd"));
  kwInput.disabled = !items.length;
  kwHelp.textContent = items.length ? "" : t("kwHelp");
  kwHelp.hidden = !!items.length;
  // Used lately and not yet on all the selected photos: one click each.
  const all = (k) => items.every((i) => keywordsOf(i).has(lower(k)));
  const recent = items.length ? (settings.recentKeywords ?? []).filter((k) => !all(k)).slice(0, 8) : [];
  kwRecent.hidden = asTree || !recent.length;
  kwRecent.replaceChildren(h("small", {}, t("kwRecent")), ...recent.map((k) => h("button.chip.kw-recent", { type: "button", title: keyText(k), onclick: () => applyKeywords([k]) }, "+ " + leafOf(k))));
  // How many of the selected photos have each keyword, and whether it is new.
  const counts = new Map();
  for (const i of items) {
    const before = new Set(i.files.flatMap((f) => state.facts.get(f)?.keywords ?? []).map(lower));
    for (const [key, k] of keywordsOf(i)) {
      const c = counts.get(key) ?? { k, n: 0, fresh: false };
      c.n++;
      c.fresh ||= !before.has(key);
      counts.set(key, c);
    }
  }
  const sorted = [...counts.values()].sort((a, b) => plain(a.k).localeCompare(plain(b.k)));
  kwChips.replaceChildren(...(items.length && !sorted.length ? [h("small", {}, t("kwNone"))] : sorted.map(({ k, n, fresh }) => {
    const some = n < items.length;
    return h("span.chip.kw" + (some ? ".some" : "") + (fresh ? ".add" : ""), { title: keyText(k) + (some ? "\n" + t("kwSome", { n, total: items.length }) : "") + "\n" + t("kwMenuTip"), oncontextmenu: (e) => keywordMenu(e, k) },
      h("button", { type: "button", onclick: some ? () => tagSelected(k) : null, tabIndex: some ? 0 : -1 }, parentsOf(k) && h("span.kw-parent", {}, keyText(parentsOf(k)) + " › "), leafOf(k), some && h("small", {}, ` ${n}/${items.length}`)),
      h("button.x", { type: "button", title: t("kwRemove"), "aria-label": t("kwRemove") + ": " + leafOf(k), onclick: () => tagSelected(null, k) }, icon("cross")));
  })));
}

/**
 * Every keyword of the library and of these photos with all its parents, as a tree. A check box says whether the
 * selected photos have the keyword: all of them, some (a dash) or none; a click gives it to all or takes it from all.
 */
function renderKwTree(items = taggable()) {
  kwTreeFind.placeholder = t("kwTreeFind");
  kwTreeFind.setAttribute("aria-label", t("kwTreeFind"));
  const have = new Map();
  for (const i of items) for (const key of keywordsOf(i).keys()) have.set(key, (have.get(key) ?? 0) + 1);
  const all = new Map();
  for (const k of keywordChoices()) {
    const parts = k.split(KSEP);
    for (let n = 1; n <= parts.length; n++) {
      const p = parts.slice(0, n).join(KSEP);
      if (!all.has(lower(p))) all.set(lower(p), p);
    }
  }
  const kids = new Map();
  for (const p of [...all.values()].sort((a, b) => plain(leafOf(a)).localeCompare(plain(leafOf(b))))) {
    const up = lower(parentsOf(p));
    if (!kids.has(up)) kids.set(up, []);
    kids.get(up).push(p);
  }
  const under = (p) => kids.get(lower(p)) ?? [];
  const q = plain(kwTreeQuery.trim());
  const shown = new Map(), inside = new Map();
  const isShown = (p) => shown.get(p) ?? shown.set(p, !q || plain(leafOf(p)).includes(q) || under(p).some(isShown)).get(p);
  const hasInside = (p) => inside.get(p) ?? inside.set(p, under(p).some((c) => have.has(lower(c)) || hasInside(c))).get(p);
  const rows = [];
  const walk = (list, depth) => {
    for (const p of list) {
      if (!isShown(p)) continue;
      const sub = under(p), key = lower(p), n = have.get(key) ?? 0;
      // Folded at first, except where a selected photo has a keyword further down.
      const open = !!q || (kwTreeOpen.get(key) ?? hasInside(p));
      const box = h("input", { type: "checkbox", checked: !!items.length && n === items.length, disabled: !items.length,
        // What the photos have is looked at again on the click: the tree may not be drawn anew yet after the last one.
        onchange: () => { const now = taggable(); now.length && now.every((i) => keywordsOf(i).has(key)) ? tagSelected(null, p) : applyKeywords([p]); } });
      box.indeterminate = n > 0 && n < items.length;
      rows.push(h("div.kw-node" + (hasInside(p) && !n ? ".inside" : ""), { role: "treeitem", "aria-level": depth + 1, "aria-expanded": sub.length ? String(open) : null, style: `--depth:${depth}`, title: keyText(p) + (box.indeterminate ? "\n" + t("kwSome", { n, total: items.length }) : ""), oncontextmenu: (e) => keywordMenu(e, p) },
        sub.length ? h("button.twist", { type: "button", tabIndex: -1, "aria-label": leafOf(p), "aria-expanded": String(open), onclick: () => { kwTreeOpen.set(key, !open); renderKwTree(); } }, icon("twist")) : h("span.twist"),
        h("label.check", {}, box, h("span", {}, leafOf(p)), box.indeterminate ? h("small.dim", {}, ` ${n}/${items.length}`) : "")));
      if (open) walk(sub, depth + 1);
    }
  };
  walk(kids.get("") ?? [], 0);
  kwTree.replaceChildren(...(rows.length ? rows : [h("small", {}, t(q ? "emptyFilter" : "kwTreeEmpty"))]));
}

/* ---------- stars and flags ---------- */

/** The stars, the flag and the color label an item will have: `{ rating, flag, label }`; flag 1 picked, -1 rejected. */
function markOf(item) {
  for (const f of item.files) if (state.marks.has(f)) return state.marks.get(f);
  const facts = item.files.map((f) => state.facts.get(f)).filter(Boolean);
  return { rating: Math.max(0, ...facts.map((x) => x.rating ?? 0)), flag: facts.find((x) => x.flag)?.flag ?? 0, label: facts.find((x) => x.label)?.label ?? "" };
}
const stars = (n) => "★".repeat(n);
const markText = (m) => [m.label ? labelText(m.label) : "", m.rating ? stars(m.rating) : "", m.flag > 0 ? t("picked") : m.flag < 0 ? t("rejected") : ""].filter(Boolean).join(" · ");

/**
 * Color labels as Lightroom Classic in English writes them, with keys 6–9 as there.
 * Lightroom knows a label by its text in its label set; other texts it shows as a white label.
 */
const LABELS = [["Red", "red"], ["Yellow", "yellow"], ["Green", "green"], ["Blue", "blue"], ["Purple", "purple"]];
/** Names that other programs and languages give the same colors: Bridge, Czech and German Lightroom. */
const LABEL_NAMES = {
  red: ["red", "select", "červená", "rot"],
  yellow: ["yellow", "second", "žlutá", "gelb"],
  green: ["green", "approved", "zelená", "grün"],
  blue: ["blue", "review", "modrá", "blau"],
  purple: ["purple", "to do", "fialová", "lila"],
};
/** `red` … `purple`, `other` for a label of another set, "-" for none. */
function colorOf(label) {
  if (!label) return "-";
  const l = label.trim().toLowerCase();
  return Object.keys(LABEL_NAMES).find((c) => LABEL_NAMES[c].includes(l)) ?? "other";
}
const labelText = (label) => { const c = colorOf(label); return c === "other" ? `${t("c_other")}: ${label}` : t("c_" + c); };

/** Gives the selected photos a color label; the same label again takes it away, as 6–9 do in Lightroom. */
function labelSelected(name) {
  const items = markable();
  if (!items.length) return;
  if (name && items.every((i) => colorOf(markOf(i).label) === colorOf(name))) name = "";
  markSelected({ label: name });
}
const markable = () => [...state.selected].filter((i) => i.files.some((f) => state.facts.has(f) && !state.facts.get(f).error));

/** Gives the selected photos stars or a flag, as in Lightroom: 0–5, P, X, U. */
function markSelected(change) {
  const items = markable();
  if (!items.length) return;
  // The same key again takes the flag back.
  if ("flag" in change && items.every((i) => markOf(i).flag === change.flag)) change = { flag: 0 };
  setPositions(() => items.forEach((i) => {
    const m = { ...markOf(i), ...change };
    for (const f of i.files) {
      const x = state.facts.get(f);
      if (!x || x.error) continue;
      if ((x.rating ?? 0) === m.rating && (x.flag ?? 0) === m.flag && (x.label ?? "") === m.label) state.marks.delete(f);
      else state.marks.set(f, m);
    }
  }));
  replan();
  const n = items.length;
  if ("label" in change) note(change.label ? t("labeledN", { n, label: labelText(change.label) }) : t("unlabeledN", { n }));
  else note("rating" in change ? (change.rating ? t("ratedN", { n, stars: stars(change.rating) }) : t("unratedN", { n })) : t(change.flag > 0 ? "pickedN" : change.flag < 0 ? "rejectedN" : "unflaggedN", { n }));
}

const markTitle = h("h2"), markRow = h("div.marks");
const markPart = h("div.part.mark-part.chosen", { "data-fold": "p:marks" }, h("div.title", {}, markTitle), markRow);
function renderMarks() {
  const items = markable();
  markTitle.textContent = t("rating");
  markPart.hidden = !items.length;
  if (!items.length) return;
  const all = items.map(markOf), same = (k) => all.every((m) => m[k] === all[0][k]);
  const rating = same("rating") ? all[0].rating : -1, flag = same("flag") ? all[0].flag : null;
  const color = all.every((m) => colorOf(m.label) === colorOf(all[0].label)) ? colorOf(all[0].label) : null;
  markRow.replaceChildren(
    h("div.stars", { role: "group", "aria-label": t("rating") }, [1, 2, 3, 4, 5].map((n) => h("button.star" + (n <= rating ? ".on" : ""), { type: "button", title: t("starsN", { n }) + ` (${n})`, "aria-label": t("starsN", { n }), "aria-pressed": String(n === rating), onclick: () => markSelected({ rating: n === rating ? 0 : n }) }, "★")),
      rating === -1 ? h("small.dim", {}, t("markMixed")) : ""),
    h("div.flags", {},
      h("button.btn.small.with-icon.flag-pick" + (flag === 1 ? ".on" : ""), { type: "button", title: t("pickTip") + " (P)", "aria-pressed": String(flag === 1), onclick: () => markSelected({ flag: 1 }) }, icon("flag"), t("pick")),
      h("button.btn.small.with-icon.flag-reject" + (flag === -1 ? ".on" : ""), { type: "button", title: t("rejectTip") + " (X)", "aria-pressed": String(flag === -1), onclick: () => markSelected({ flag: -1 }) }, icon("cross"), t("reject"))),
    h("div.labels", { role: "group", "aria-label": t("label") },
      LABELS.map(([name, c], n) => h("button.swatch.c-" + c + (color === c ? ".on" : ""), { type: "button", title: t("c_" + c) + (n < 4 ? ` (${n + 6})` : ""), "aria-label": t("c_" + c), "aria-pressed": String(color === c), onclick: () => labelSelected(name) })),
      color === "other" ? h("small.dim", { title: all[0].label }, labelText(all[0].label)) : color === null ? h("small.dim", {}, t("markMixed")) : ""));
}

/* ---------- title, description and copyright ---------- */

/** What an item will have: `{ title, description, rights }`, from its first file that has a text. */
function textsOf(item) {
  for (const f of item.files) if (state.texts.has(f)) return state.texts.get(f);
  const all = item.files.map((f) => current("texts", f));
  const pick = (k) => all.find((x) => x[k])?.[k] ?? "";
  return { title: pick("title"), description: pick("description"), rights: pick("rights") };
}
const TEXT_KEYS = ["title", "description", "rights"];

/** Gives the selected photos one text, such as the copyright; the other texts stay. Written at once, Ctrl+Z takes it back. */
function textSelected(key, value) {
  const items = markable();
  value = value.replace(/\s*[\r\n]+\s*/g, " ").trim();
  if (!items.length || items.every((i) => textsOf(i)[key] === value)) return;
  setPositions(() => items.forEach((i) => {
    const next = { ...textsOf(i), [key]: value };
    for (const f of i.files) {
      const x = state.facts.get(f);
      if (!x || x.error) continue;
      if (TEXT_KEYS.every((k) => (x[k] ?? "") === next[k])) state.texts.delete(f);
      else state.texts.set(f, next);
    }
  }));
  replan();
  note(t(value ? "textSetN" : "textClearedN", { n: items.length, what: t("tx_" + key) }));
}

const textPart = h("div.part.text-part.chosen", { "data-fold": "p:texts" });
function renderTexts() {
  const items = markable();
  textPart.hidden = !items.length;
  // Do not pull the field from under the user's hands.
  if (!items.length || textPart.contains(document.activeElement) && document.activeElement.matches("input, textarea")) return;
  const all = items.map(textsOf);
  const field = (key, multi) => {
    const same = all.every((x) => x[key] === all[0][key]);
    const attrs = {
      id: "text-" + key, "data-text": key, spellcheck: key !== "rights", value: same ? all[0][key] : "",
      placeholder: same ? t("tx_" + key + "_ph") : t("markMixed"), "aria-label": t("tx_" + key),
      onchange: (e) => textSelected(key, e.target.value),
      onkeydown: (e) => {
        if (e.key === "Escape") { e.target.value = same ? all[0][key] : ""; e.target.blur(); }
        else if (e.key === "Enter" && (!multi || e.ctrlKey)) { e.preventDefault(); e.target.blur(); }
        e.stopPropagation();
      },
      onblur: () => setTimeout(renderTexts),
    };
    const input = multi ? h("textarea", { ...attrs, rows: 2 }) : h("input", { type: "text", ...attrs });
    if (multi) input.value = attrs.value;
    return h("label.text-field", { for: attrs.id }, h("span", {}, t("tx_" + key)), input);
  };
  const mine = (settings.copyright ?? "").trim();
  textPart.replaceChildren(
    h("div.title", {}, h("h2", {}, t("texts"))),
    field("title"), field("description", true), field("rights"),
    h("div.row.text-actions", {}, mine
      ? h("button.btn.small", { type: "button", id: "my-copyright", title: mine, disabled: all.every((x) => x.rights === mine), onclick: () => textSelected("rights", mine) }, t("tx_mine"))
      : h("button.link", { type: "button", onclick: () => openSettings("texts") }, t("tx_setMine"))));
}

/* ---------- a keyword in all photos of the folder ---------- */

/** Photos of the open folder that have a keyword or one under it. */
const withKeyword = (k) => state.items.filter((i) => [...keywordsOf(i).keys()].some((x) => x === lower(k) || x.startsWith(lower(k) + KSEP)));

function keywordMenu(e, k) {
  const n = withKeyword(k).length;
  menu(e, [
    [t("kwFilter"), () => { setTab("view"); setFilter({ keyword: k }); }],
    archiveRoot() && [t("kwArchive"), () => openKeyword(k, archiveRoot())],
    ["-"],
    [t("kwRenameAll", { n }) + "…", () => renameKeyword(k)],
    [t("kwRemoveAll", { n }) + "…", () => removeKeyword(k)],
  ]);
}

/** The keywords of the photos of the folder with `from` renamed to `to`, or without it when `to` is empty. */
function replaceKeyword(from, to) {
  const f = lower(from), under = f + KSEP;
  const items = withKeyword(from);
  setPositions(() => filesOf(items).forEach((file) => {
    const x = state.facts.get(file);
    if (!x || x.error) return;
    const list = [];
    for (const k of keywordsOfFile(file)) {
      const l = lower(k);
      const next = l === f || l.startsWith(under) ? (to ? to + k.slice(from.length) : null) : k;
      if (next && !list.some((y) => lower(y) === lower(next))) list.push(next);
    }
    if (sameKeys(list, x.keywords ?? [])) state.keywords.delete(file);
    else state.keywords.set(file, list);
  }));
  replan();
  return items.length;
}

/** Renames a keyword in the library and in the photos of the open folder, subfolders too when they are shown. */
async function renameKeyword(k) {
  const n = withKeyword(k).length;
  const input = h("input", { type: "text", spellcheck: false, autofocus: true, value: k.split(KSEP).join(" > ") });
  setTimeout(() => input.select());
  const answer = await dialog(".new-folder", h("h2", {}, t("kwRenameTitle", { name: leafOf(k) })),
    h("p.dim", {}, t("kwRenameText", { n }) + " " + t(settings.subfolders ? "kwScopeSub" : "kwScopeOne")), (d) =>
    h("form", { method: "dialog", onsubmit: (e) => { e.preventDefault(); d.close("yes"); } },
      h("label", {}, t("kwNewName"), input), h("small.dim", {}, t("kwLevels")),
      h("div.actions", {}, h("button.btn", { type: "button", onclick: () => d.close("no") }, t("cancel")), h("button.btn.primary", { type: "submit" }, t("rename")))));
  const to = cleanKeyword(input.value);
  if (answer !== "yes" || !to || to === k) return;
  const changed = replaceKeyword(k, to);
  settings = await invoke("rename_keyword", { from: k, to }).catch(() => settings);
  renderKeywords();
  note(t("kwRenamed", { n: changed, name: keyText(to) }));
}

/** Takes a keyword away from the photos of the open folder and from the library. */
async function removeKeyword(k) {
  const n = withKeyword(k).length;
  if (!(await ask(t("kwRemoveTitle", { name: leafOf(k) }), t("kwRemoveText", { n }) + " " + t(settings.subfolders ? "kwScopeSub" : "kwScopeOne"), t("kwRemoveYes"), t("cancel"), true))) return;
  const changed = replaceKeyword(k, null);
  settings = await invoke("rename_keyword", { from: k, to: "" }).catch(() => settings);
  renderKeywords();
  note(t("kwRemoved", { n: changed, name: keyText(k) }));
}

function renderDetails() {
  const n = state.selected.size;
  if (n !== 1) {
    detailPart.hidden = !n;
    detailPart.replaceChildren(h("div.title", {}, h("h2", {}, t("selected", { n })), h("button.link", { onclick: () => select([]) }, t("clear"))));
    return;
  }
  const [item] = state.selected;
  const f = item.files.map((x) => state.facts.get(x)).filter(Boolean);
  const plans = plansOf(item);
  const first = (k) => f.find((x) => x[k] != null)?.[k];
  detailPart.hidden = false;
  const rows = [], hidden = settings.hiddenDetails ?? [];
  const row = (key, value, kind) => value && !hidden.includes(key) && rows.push(h("dt", {}, t("d_" + key)), h("dd" + (kind ? "." + kind : ""), {}, value));
  if (f.length) {
    const taken = first("taken");
    const fix = plans.find((p) => p.zone.state === "fix")?.zone;
    row("taken", fix ? when(fix.time) : taken ? when(taken) + (f[0].videoClock && settings.video === "utc" ? " " + t("utc") : "") : t("missing"), fix ? "add" : taken ? "" : "warn");
    if (fix) row("before", when(fix.was) + " " + (fix.from ?? ""));
    const z = fix ?? plans.find((p) => p.zone.state === "add")?.zone;
    const odd = !z && plans.find((p) => p.zone.expected)?.zone;
    row("zone", z ? [t("adds", { offset: z.offset }), season(item, z.offset)].filter(Boolean).join(", ") : first("offset") ?? t("missing"), z ? "add" : first("offset") && !odd ? "" : "warn");
    if (odd) rows.push(h("dt"), h("dd.dim", {}, t("wrongZone", odd)));
    const p = pointOf(item), from = item.files.map((x) => state.origin.get(x)).find(Boolean);
    row("point", p ? place(p) : t("noPoint"), item.files.some((x) => state.positions.get(x)) ? "add" : p ? "" : "warn");
    if (from) rows.push(h("dt"), h("dd.dim", {}, t("fromFile", { name: from.from, time: duration(from.seconds) })));
    if (first("altitude") != null && !item.files.some((x) => state.positions.has(x))) row("altitude", num(Math.round(first("altitude"))) + " m");
    if (mode === "view") {
      for (const k of ["camera", "lens"]) row(k, first(k));
      row("shutter", first("shutter") && first("shutter") + " s");
      row("aperture", first("aperture") && apertureText(first("aperture")));
      row("iso", first("iso") && String(first("iso")));
      row("focal", first("focal") && focalText(first("focal")));
      videoRows(first, row);
      row("author", first("author"));
      if (!first("video")) row("size", first("dimensions"));
      row("files", item.files.map(baseName).join(", "));
    } else {
      for (const k of ["camera", "lens", "exposure"]) row(k, first(k));
      videoRows(first, row);
      row("author", first("author"));
      if (!first("video")) row("size", first("dimensions"));
    }
  }
  detailPart.replaceChildren(h("div.title", {}, h("h2", { title: item.name }, t("metadata")), iconButton("gear", t("detailsPick"), detailMenu)),
    h("div.details-name", {}, item.name), h("dl.details", {}, rows));
}

/** Lines of the metadata that can be hidden, in their order. */
const DETAILS = ["taken", "zone", "point", "altitude", "camera", "lens", "exposure", "shutter", "aperture", "iso", "focal", "duration", "fps", "codec", "author", "size", "files"];
function detailMenu(e) {
  const hidden = settings.hiddenDetails ?? [];
  const r = e.currentTarget.getBoundingClientRect();
  menu({ clientX: r.left, clientY: r.bottom + 4, preventDefault() {} }, DETAILS.map((k) => [(hidden.includes(k) ? "\u2003 " : "✓ ") + t("d_" + k), async () => {
    settings.hiddenDetails = hidden.includes(k) ? hidden.filter((x) => x !== k) : [...hidden, k];
    renderDetails();
    await change({ hiddenDetails: settings.hiddenDetails });
  }]));
}

/** Length, size, frame rate and codec of a video. */
function videoRows(first, row) {
  const v = first("video");
  if (!v) return;
  row("duration", v.seconds != null ? duration(v.seconds) + " (" + clock(v.seconds) + ")" : first("duration"));
  row("size", v.width ? `${v.width} × ${v.height}` + (resOf(v) ? " · " + RES[resOf(v)] : "") : first("dimensions"));
  row("fps", v.fps && num(v.fps) + " fps" + (v.fps > 90 ? " · " + t("v_slowmo") : ""));
  row("codec", v.codec && [v.codec, v.hdr && "HDR"].filter(Boolean).join(" · "));
}

/* ---------- saving ---------- */

/** What will happen to these photos; a raw file and its JPEG are one photo, as in the grid. */
function counts(items) {
  const all = items.map(plansOf).filter((plans) => plans.some(waits));
  const some = (test) => all.filter((plans) => plans.some(test)).length;
  return { n: all.length, zones: some((p) => p.zone.state === "add"), fixes: some((p) => p.zone.state === "fix"), points: some((p) => changesPoint(p) && state.origin.has(p.path)) };
}

/** What is left to do in the whole folder; the same until the plan or an edit changes. */
const tabCounts = memo(() => {
  const read = state.facts.size > 0 && !!state.folder;
  // A photo still lacks a zone when it has none and none is coming.
  const noZone = read ? state.items.filter((i) => filters.zone(i) && i.files.some((f) => state.facts.get(f)?.taken) && !plansOf(i).some((p) => p.zone.state === "add" || p.zone.state === "fix")).length : 0;
  const wrong = read ? wrongZones().length : 0, noPoint = read ? state.items.filter((i) => pointOf(i) === null).length : 0;
  const gaps = !read ? [] : watching().map((k) => [k, k === "rejected" ? state.items.filter((i) => flagOf(i) === "rejected").length : state.items.filter(lacks[k]).length]);
  return { all: counts(state.items), noZone, wrong, noPoint, gaps };
}, () => [...basis(), state.folder, state.zone, settings.zones, settings.watch]);

/** The line under the photos: how many are shown and selected, and what the folder still lacks, in words and clickable. */
function renderStatus() {
  const bar = $("main").querySelector(".status-bar");
  if (!bar) return;
  const shown = visible().length, all = state.items.length, n = state.selected.size;
  bar.querySelector(".sb-count").textContent = [shown === all ? t("photos", { n: all }) : t("sb_shown", { some: num(shown), all: num(all) }), n ? t("selected", { n }) : ""].filter(Boolean).join(" · ");
  const read = state.facts.size > 0, { wrong, gaps } = tabCounts();
  const go = (k) => () => { clearView(); search.value = ""; setFilter(missingView(k)); };
  const shownGaps = gaps.filter(([, n]) => n);
  bar.querySelector(".sb-missing").replaceChildren(...(!read ? [] : [
    wrong ? h("button.link.warn", { type: "button", title: t("sb_showWrong"), onclick: () => select(wrongZones(), wrongZones()[0]) }, icon("alert"), t("st_wrong", { n: wrong })) : "",
    // In a narrow window only the sign and the number stay; the words are in the tip.
    ...shownGaps.map(([k, n]) => {
      const text = t("st_" + k, { n }), lead = num(n);
      return h("button.link.warn", { type: "button", "data-missing": k, title: text + " · " + t("sb_show"), onclick: go(k) }, icon(MISS_ICON[k] ?? "alert"),
        text.startsWith(lead) ? [h("b.sb-n", {}, lead), h("span.sb-word", {}, text.slice(lead.length))] : text);
    }),
    !wrong && !shownGaps.length ? h("span.ok", {}, icon("check"), t("sb_allOk")) : ""]));
}
const MISS_ICON = { point: "pin", zone: "clock", rights: "copyright", author: "person", text: "text", keywords: "tag", rating: "star", rejected: "cross" };

/** The buttons that take steps back and forth, and the line that says what just happened. There are no tabs any more. */
function renderTabs() {
  $("tabs").hidden = true;
  const [back, forth] = $("main").querySelectorAll(".top .steps button");
  if (back) [back.disabled, forth.disabled] = [!past.length, !future.length];
  noteLine.hidden = !state.note;
  noteLine.replaceChildren(state.note || "", ...(state.note && state.noteAction ? [" ", h("button.link", { onclick: state.noteAction[1] }, state.noteAction[0])] : []));
}

function cover(...content) {
  const c = $("cover");
  c.hidden = !content.length;
  c.replaceChildren(...content);
}

const reasons = (p) => [
  !["add", "has", "off", "fix"].includes(p.zone.state) && t("zs_" + p.zone.state),
  ["readOnly", "insideRaw", "unreadable"].includes(p.point.state) && t("ps_" + p.point.state),
  ["readOnly", "unreadable"].includes(p.keywords?.state) && t("ps_" + p.keywords.state),
  ["readOnly", "unreadable"].includes(p.mark?.state) && t("ps_" + p.mark.state),
].filter(Boolean);

function issuesBox(title, issues, isOpen) {
  if (!issues.length) return null;
  const most = 500;
  return h("details.issues", { open: isOpen }, h("summary", {}, title), h("ul", {},
    issues.slice(0, most).map(([path, why]) => h("li", { title: path }, baseName(path), h("div.dim", {}, why))),
    issues.length > most && h("li.dim", {}, t("more", { n: issues.length - most }))));
}

/* ---------- fixing the folder: zones, the camera clock, positions from the phone, the copyright ---------- */

/**
 * The only place where many photos change at once. It covers the window like the review did: the user picks what to
 * fix, sets it on the left and sees on the right what will change, then saves. Nothing waits outside of it.
 */
const fix = { on: false, kind: "zones", only: false, asked: 0, photos: 0, left: h("div.fix-cfg"), right: h("div.fix-changes"), save: h("button.btn.primary", { id: "fix-save" }) };
const FIXES = ["zones", "clock", "phone", "rights"];
/** The guide corrects the selected photos or the whole folder. */
function fixScope(only) {
  if (!fix.on) return;
  fix.only = only;
  drawFix();
}
const fixTargets = () => (fix.only ? state.items.filter((i) => state.selected.has(i)) : state.items);

/** `only`: the selected photos instead of the whole folder. */
async function fixFolder(kind = "zones", only = false) {
  if (state.busy || !state.folder || !$("cover").hidden) return;
  await flush();
  Object.assign(fix, { on: true, only: only && state.selected.size > 0 });
  await startFix(kind);
  if (kind === "clock") fixDialog(fix.only ? "selected" : "folder");
}
/** Another thing to fix: what the last one prepared is dropped. */
async function startFix(kind) {
  fix.kind = kind;
  settle(clearEdits);
  // Photos with a date and without a zone get the zone of their folder; a zone set on the left changes it for all.
  if (kind === "zones") settle(() => filesOf(fixTargets()).forEach((f) => { const x = state.facts.get(f); if (x && !x.error && x.taken && !x.offset) state.zoneFor.add(f); }));
  drawFix();
  await replan();
}
function closeFix() {
  fix.on = false;
  fix.asked++;
  settle(clearEdits);
  cover();
  replan();
}
function drawFix() {
  if (!fix.on) return;
  const n = fixTargets().length;
  cover(
    h("div.fix", {},
      h("div.fix-head", {}, h("h1", {}, t("fixFolder")), h("span.review-folder", { title: state.folder }, icon("folder"), baseName(state.folder)),
        fix.only ? h("span.tag", {}, t("selected", { n })) : "", h("div.gap"), h("button.btn", { type: "button", onclick: closeFix }, t("close"))),
      h("div.fix-body", {}, fix.left, fix.right)),
    h("div.foot", {}, h("p.dim", {}, t("backupNote")), h("div.actions", {}, h("button.btn", { type: "button", onclick: closeFix }, t("cancel")), fix.save)));
  refreshFix();
}
/** The counts on the left and the list on the right follow every change of the plan. */
function refreshFix() {
  if (!fix.on || $("cover").hidden) return;
  const items = fixTargets();
  const opt = (k, sub) => h("label.fix-opt" + (fix.kind === k ? ".on" : ""), { "data-fix": k },
    h("input", { type: "radio", name: "fix-kind", checked: fix.kind === k, onchange: () => startFix(k) }),
    h("div", {}, h("b", {}, t("fx_" + k)), h("small", {}, sub)));
  const typing = fix.left.contains(document.activeElement) && document.activeElement.matches("input[type=text], input[type=search]");
  if (!typing) fix.left.replaceChildren(
    h("div.fix-label", {}, t("fixWhat")),
    opt("zones", t("fx_zonesSub", { n: items.filter((i) => lacks.zone(i) || plansOf(i).some((p) => p.zone.state === "add")).length })),
    opt("clock", t("fx_clockSub")),
    opt("phone", t("fx_phoneSub", { n: items.filter((i) => lacks.point(i) || plansOf(i).some((p) => p.point.state === "set")).length })),
    opt("rights", t("fx_rightsSub", { n: items.filter(lacks.rights).length })),
    h("div.fix-set", {}, ...fixSettings()));
  listFix();
}
function fixSettings() {
  switch (fix.kind) {
    case "zones": {
      const z = state.folders.length > 1 ? null : state.zone;
      return [
        z && h("div.fix-label", {}, t("fx_folderZone", { name: baseName(state.folder) })),
        z && zonePicker(z.id, setZone),
        z && h("small", {}, t("z_" + z.source, { name: z.folder && baseName(z.folder) }), " ", z.source === "own" ? h("button.link", { onclick: () => setZone(null) }, t("z_reset")) : "", h("br"), explainZone(z.id)),
        subZones(),
        notices()].filter(Boolean);
    }
    case "clock": return [
      h("p.dim", {}, t("t_clockText")),
      h("div.row", {}, h("button.btn.small.with-icon", { type: "button", id: "fix-clock", disabled: !state.facts.size, onclick: () => fixDialog(fix.only ? "selected" : undefined) }, icon("clock"), (state.fixes.size ? t("fx_clockAgain") : t("fx_clockSet")) + "…")),
      state.fixes.size ? h("small", {}, t("fx_clockDone", { n: state.items.filter((i) => i.files.some((f) => state.fixes.has(f))).length })) : ""];
    case "phone": return [
      h("p.dim", {}, t("t_phoneText")),
      h("div.row", {}, h("button.btn.small.with-icon", { type: "button", id: "fix-phone", disabled: !state.facts.size, onclick: phoneDialog }, icon("phone"), t("fromPhone") + "…"))];
    default: {
      const mine = copyrightOf(settings.copyright ?? "");
      return [
        h("p.dim", {}, t("fx_rightsText")),
        mine ? h("div.fix-rights", {}, h("b", {}, mine), h("button.link", { type: "button", onclick: () => openSettings("texts") }, t("fx_rightsEdit"))) : h("button.btn.small", { type: "button", onclick: () => openSettings("texts") }, t("tx_setMine"))];
    }
  }
}
/** What will change, as the core says it will be written. */
async function listFix() {
  const mine = ++fix.asked;
  let rows = [], photos = 0, skipped = [];
  if (fix.kind === "rights") {
    const text = copyrightOf(settings.copyright ?? "");
    const items = text ? fixTargets().filter(lacks.rights) : [];
    photos = items.length;
    rows = items.map((i) => h("div.item", { title: i.files[0] }, h("span", {}, i.name), h("span.add", {}, text), h("span")));
  } else {
    await flush();
    const plan = await invoke("review", { request: request(), only: fix.only ? filesOf(fixTargets()) : null }).catch(() => null);
    if (mine !== fix.asked || !plan) return;
    const list = plan.files.filter(waits);
    const item = new Map(state.items.flatMap((i) => i.files.map((f) => [f, i])));
    photos = new Set(list.map((p) => item.get(p.path) ?? p.path)).size;
    skipped = plan.files.filter((p) => !waits(p) && hasEdit(p.path)).map((p) => [p.path, [...new Set(reasons(p))].join(", ")]).filter((x) => x[1]);
    rows = list.map((p) => h("div.item", { title: p.path }, h("span", {}, baseName(p.sidecar ?? p.path)),
      h("span.add", {}, p.zone.state === "add" ? t("newZone", { offset: p.zone.offset }) : p.zone.state === "fix" ? fixText(p.zone) : ""),
      p.point.state === "set" ? h("span.add", {}, p.point.from ? t("newPointFrom", { point: place(p.point.to), from: place(p.point.from) }) : t("newPoint", { point: place(p.point.to) })) : h("span.dim", {}, reasons(p).join(", "))));
  }
  if (mine !== fix.asked || !fix.on) return;
  fix.photos = photos;
  const box = h("div.list", { tabIndex: 0 });
  let shown = 0;
  const more = () => { box.append(...rows.slice(shown, shown + 200)); shown += 200; };
  box.addEventListener("scroll", () => shown < rows.length && box.scrollTop + box.clientHeight > box.scrollHeight - 600 && more());
  more();
  fix.right.replaceChildren(
    h("div.row.fix-title", {}, h("h2", {}, t("fixChanges")), h("span.dim", {}, photos ? t("fixChangesN", { n: photos }) : "")),
    issuesBox(t("leftOut", { n: skipped.length }), skipped, false) ?? "",
    rows.length ? box : h("div.fix-none", {}, h("p.dim", {}, t("fx_none_" + fix.kind))));
  fix.save.textContent = t("saveN", { n: photos });
  fix.save.disabled = !photos;
  fix.save.onclick = saveFix;
}
async function saveFix() {
  if (!fix.on || !fix.photos) return;
  if (fix.kind === "rights") {
    const text = copyrightOf(settings.copyright ?? ""), items = fixTargets().filter(lacks.rights);
    fix.on = false;
    cover();
    setPositions(() => items.forEach((i) => { const next = { ...textsOf(i), rights: text }; for (const f of i.files) if (state.facts.get(f) && !state.facts.get(f).error) state.texts.set(f, next); }));
    replan();
    await flush();
    return note(t("textSetN", { n: items.length, what: t("tx_rights") }));
  }
  // The list was made with what is set now; the core saves exactly it.
  const plan = await invoke("review", { request: request(), only: fix.only ? filesOf(fixTargets()) : null });
  if (!plan.files.some(waits)) return;
  fix.on = false;
  await save();
  if (editedFiles().size) settle(clearEdits);
}

function busy(phase) {
  state.busy = { phase };
  cover(h("div.center", {}, h("h1", {}, t("ph_" + phase)), h("div.percent", { id: "percent" }, "0\u00a0%"), h("div.bar", { id: "bar" }, h("i")), h("div.facts", { id: "count" })),
    h("div.foot", {}, h("p"), h("div.actions", {}, (phase === "save" || phase === "move") && h("button.btn", { onclick: (e) => { e.target.disabled = true; e.target.textContent = t("stopping"); invoke("cancel"); } }, t("stop")))));
}

function progress(p) {
  if (p.phase === "write") return;
  if (p.phase === "save" || p.phase === "undo" || p.phase === "move" || p.phase === "delete") {
    if (!state.busy || !$("percent")) return;
    const part = p.total ? p.done / p.total : 0;
    $("percent").textContent = Math.floor(part * 100) + "\u00a0%";
    $("bar").firstChild.style.width = part * 100 + "%";
    $("count").textContent = t(p.phase === "move" || p.phase === "delete" ? "photosOf" : "filesOf", { done: num(p.done), total: num(p.total) });
  } else if (p.phase === "library") {
    if ($("phone")) $("phone").textContent = t("reading", { done: num(p.done), total: num(p.total) });
    if ($("archive-status")) $("archive-status").textContent = t("archiveReading", { done: num(p.done), total: num(p.total) });
  } else if (p.phase === "keywords") {
    if ($("kw-learn")) $("kw-learn").textContent = t("reading", { done: num(p.done), total: num(p.total) });
  } else if (p.phase === "phone") {
    if ($("phone")) $("phone").textContent = t("searching", { done: num(p.done), total: num(p.total) });
  } else if ($("line")) {
    $("line").classList.toggle("idle", !p.total);
    $("line").firstChild.style.width = p.total ? (100 * p.done) / p.total + "%" : 0;
    if (p.total) note(t("reading", { done: num(p.done), total: num(p.total) }));
    else note("");
  }
}

function result(kind, title, text, numbers, issues, actions) {
  cover(
    h("div.scroll", {},
      h("div.verdict." + kind, { role: "status" }, icon(kind === "ok" ? "check" : "alert"), h("div", {}, h("h1", {}, title), h("p.dim", {}, text))),
      h("div.numbers", {}, numbers.map(([key, v]) => h("div", {}, h("strong", {}, num(v)), h("span", {}, t("n_" + key))))),
      issuesBox(t("leftOut", { n: issues.length }), issues.map((i) => [i.path, problemText(i)]), true) ?? ""),
    h("div.foot", {}, h("p"), h("div.actions", {}, actions, h("button.btn.primary", { onclick: () => cover() }, t("done")))));
}

async function save() {
  busy("save");
  let r;
  try {
    r = await invoke("save");
  } catch (e) {
    ended();
    cover();
    return failed(e);
  }
  settle(() => r.saved.forEach(dropEdits));
  if (ended()) return;
  // All went well: one line says so and keeps the way back, without another screen to close.
  if (!r.cancelled && !r.issues.length) {
    const saved = new Set(r.saved), photos = state.items.filter((i) => i.files.some((f) => saved.has(f))).length || r.saved.length;
    cover();
    await open(state.folder, true);
    return note(t("savedOk", { n: photos }), r.backup && [t("undo"), () => undo(r.backup)]);
  }
  let [kind, title, text] = ["ok", t("res_ok"), t("res_ok_text")];
  if (r.cancelled) [kind, title, text] = ["issues", t("res_cancelled"), t("res_cancelled_text")];
  else if (r.issues.length) [kind, title, text] = ["issues", t(r.saved.length ? "res_issues" : "res_none"), t("res_issues_text")];
  result(kind, title, text, [["files", r.saved.length], r.fixed && ["fixed", r.fixed], ["zones", r.zones], ["points", r.positions], r.keywords && ["keywords", r.keywords], r.marks && ["marks", r.marks]].filter(Boolean), r.issues, r.backup && h("button.btn", { onclick: () => undo(r.backup) }, t("undoSave")));
  open(state.folder, true);
}

async function undo(id) {
  await flush();
  if (!(await ask(t("undoQ"), t("undoText"), t("undo"), t("cancel")))) return;
  busy("undo");
  try {
    const r = await invoke("undo", { id });
    if (ended()) return;
    const ok = !r.issues.length;
    result(ok ? "ok" : "issues", t(ok ? "res_undone" : "res_undone_part"), ok ? t("res_undone_text") : "", [["restored", r.restored]], r.issues);
  } catch (e) {
    ended();
    cover();
    failed(e);
  }
  if (state.folder) open(state.folder, true);
}

/** Ends an operation; true when the window should close now. */
function ended() {
  const quit = state.busy?.quit;
  state.busy = null;
  if (quit) invoke("quit");
  return quit;
}

/* ---------- settings ---------- */

/** `section` such as `texts` opens the settings there. */
async function openSettings(section) {
  // Not under a review or a save: they rely on the plan and the backups as they are.
  if (state.busy || !$("cover").hidden) return;
  const etVersion = h("span.dim");
  const saves = h("div");
  const body = h("div");
  const updates = h("span.dim");
  const checkNow = async (b) => {
    b.disabled = true;
    updates.textContent = t("updateChecking");
    const r = await invoke("check_update").catch(() => null);
    b.disabled = false;
    updates.textContent = !r ? t("updateFailed") : r.newer ? t("updateNew", { v: r.version }) : t("updateLatest");
    if (r?.newer) { newer = r; if (settings.skipVersion === r.version) change({ skipVersion: "" }); renderSide(); }
  };
  const check = async () => { const v = await invoke("exiftool_version"); etVersion.textContent = v ? t("s_version", { v }) : t("s_notFound"); };
  let replanned = false, reread = false;
  const set = async (c) => { await change(c); replanned = true; draw(); };
  async function drawBackups() {
    const list = await invoke("backups");
    saves.replaceChildren(h("div", {}, list.length ? t("s_backups_some", { n: list.length, size: size(list.reduce((a, s) => a + s.bytes, 0)), when: ago(list[0].time) }) : t("s_backups_none")),
      list.length ? h("div.row", { style: "margin-top:8px" },
        h("button.btn.small", { onclick: () => { document.querySelector("dialog").close(); undo(list[0].id); } }, t("s_undoLast")),
        h("button.btn.small", { onclick: async () => { if (await ask(t("clearQ"), t("clearText"), t("s_clear"), t("cancel"), true)) { await invoke("clear_backups").catch(failed); drawBackups(); } } }, t("s_clear"))) : "",
      h("div.row", { style: "margin-top:8px" },
        h("span", {}, t("s_keep")),
        h("select.set-select", { id: "backup-days", "aria-label": t("s_keep"), onchange: (e) => keepBackups({ backupDays: +e.target.value }) },
          [7, 30, 90, 365, 0].map((d) => h("option", { value: d, selected: (settings.backupDays ?? 30) === d }, d ? t("s_keep_days", { n: d }) : t("s_keep_ever")))),
        h("span", {}, t("s_keep_most")),
        h("select.set-select", { id: "backup-gb", "aria-label": t("s_keep_most"), onchange: (e) => keepBackups({ backupGb: +e.target.value }) },
          [5, 20, 50, 200, 0].map((g) => h("option", { value: g, selected: (settings.backupGb ?? 20) === g }, g ? g + " GB" : t("s_keep_nolimit"))))),
      h("p.hint", {}, t("s_keep_hint")));
  }
  async function keepBackups(c) {
    await change(c);
    const r = await invoke("prune_backups").catch(() => null);
    if (r?.files) note(t("s_keep_freed", { size: size(r.bytes) }));
    drawBackups();
  }
  const line = (key, content, hint) => h("div.set", {}, h("b", {}, t("s_" + key)), h("div", {}, content, hint && h("p.hint", {}, t(hint))));
  const title = h("h2"), close = h("button.btn", { autofocus: true, onclick: () => close.closest("dialog").close() });
  const nav = h("nav.set-nav");
  let at = "general";
  function draw() {
    const s = settings;
    title.textContent = t("settings");
    close.textContent = t("close");
    const sections = [
      ["general", [
        line("language", segment([["cs", "Čeština"], ["en", "English"]], getLang(), async (l) => { setLang(l); await change({ language: l }); render(); draw(); drawBackups(); check(); }, t("s_language"))),
        line("theme", segment([[false, t("themeLight")], [true, t("themeDark")]], s.dark, async (d) => { await change({ dark: d }); theme(); draw(); }, t("s_theme"))),
        line("default", zonePicker(s.defaultZone, (z) => set({ defaultZone: z })), "s_default_hint")]],
      ["browse", [
        line("thumbInfo", h("select.set-select", { "aria-label": t("s_thumbInfo"), onchange: async (e) => { await change({ thumbInfo: e.target.value }); renderMain(); update(); } },
          ["exposure", "camera", "date", "keywords", "none"].map((v) => h("option", { value: v, selected: (s.thumbInfo || "exposure") === v }, t("ti_" + v)))), "s_thumbInfo_hint"),
        line("preview", h("label.check", {}, h("input", { type: "checkbox", checked: s.showPreview !== false, onchange: async (e) => { await change({ showPreview: e.target.checked }); renderPanel(); } }), h("span", {}, t("s_preview_check"))), "s_preview_hint"),
        line("doubleClick", h("select.set-select.dc-select", { "aria-label": t("s_doubleClick"), onchange: async (e) => { await change({ doubleClick: e.target.value }); draw(); } },
          ["loupe", "open", "edit"].map((v) => h("option", { value: v, selected: (s.doubleClick || "loupe") === v }, t("dc_" + v))))),
        line("editor", h("div", {},
          h("div.row", {}, h("span.editor-name", { title: s.editor || "" }, s.editor ? editorName() : t("s_editorNone")),
            h("button.btn.small", { id: "editor-pick", onclick: async () => { await pickEditor(); draw(); } }, s.editor ? t("s_editorOther") : t("s_editorPick")),
            s.editor && h("button.btn.small", { onclick: async () => { await change({ editor: "", doubleClick: s.doubleClick === "edit" ? "loupe" : s.doubleClick }); draw(); } }, t("s_editorRemove"))),
          h("label.check", { style: "margin-top:8px" }, h("input", { type: "checkbox", checked: s.editRaw !== false, onchange: (e) => change({ editRaw: e.target.checked }) }), h("span", {}, t("s_editRaw")))), "s_editor_hint"),
        line("layoutReset", h("button.btn.small", { onclick: async () => {
          await change({ sideWidth: SIDE.normal, sideSplit: .42, panelWidth: PANEL.normal, thumbSize: THUMB.normal, previewHeight: PREVIEW.normal, closedParts: [], hiddenDetails: [] });
          sizes(); renderSide(); renderMain(); update(); note(t("s_layoutDone"));
        } }, t("s_layoutButton")), "s_layoutReset_hint")]],
      ["map", [line("map", segment(["osm", "topo"].map((v) => [v, t("m_" + v)]), s.map, async (v) => { await set({ map: v }); setTiles(); }, t("s_map")))]],
      ["keywords", [
        line("kwView", segment([["type", t("kv_type")], ["tree", t("kv_tree")]], s.keywordView || "type", async (v) => { await change({ keywordView: v }); draw(); renderKeywords(); }, t("s_kwView")), "s_kwView_hint"),
        line("keywords", keywordLibrary(), "s_kw_hint")]],
      ["texts", [line("copyright", h("input.set-input", { type: "text", id: "set-copyright", value: s.copyright?.trim() ? s.copyright : "© ", placeholder: t("s_copyright_ph"), "aria-label": t("s_copyright"),
        onchange: async (e) => { await change({ copyright: copyrightOf(e.target.value) }); renderTexts(); } }), "s_copyright_hint")]],
      ["saving", [
        line("time", h("label.check", {}, h("input", { type: "checkbox", checked: s.keepTime, onchange: (e) => change({ keepTime: e.target.checked }) }), h("span", {}, t("s_time_check")))),
        line("backups", saves),
        line("twice", segment(["skip", "summer", "winter"].map((v) => [v, t("tw_" + v)]), s.twice, (v) => set({ twice: v }), t("s_twice")), "s_twice_hint"),
        line("video", segment(["utc", "local"].map((v) => [v, t("vi_" + v)]), s.video, (v) => set({ video: v }), t("s_video")), "s_video_hint")]],
      ["about", [
        line("updates", h("div", {},
          h("div.row", {}, h("span", {}, "Shotcase " + version), updates,
            h("button.btn.small", { id: "update-check", onclick: (e) => checkNow(e.currentTarget) }, t("updateCheck"))),
          h("label.check", { style: "margin-top:8px" }, h("input", { type: "checkbox", checked: s.checkUpdates, onchange: (e) => change({ checkUpdates: e.target.checked }) }), h("span", {}, t("s_updates_auto")))),
          "s_updates_hint"),
        line("report", h("button.btn.small", { onclick: () => { document.querySelector("dialog").close(); setTimeout(() => reportProblem()); } }, t("rp_button")), "rp_short"),
        line("exiftool", h("div.row", {}, etVersion,
          h("button.btn.small", { onclick: async () => { const p = await invoke("pick_file"); if (p) { await change({ exiftool: p }); reread = true; draw(); check(); } } }, t("s_choose")),
          s.exiftool !== "exiftool" && h("button.btn.small", { onclick: async () => { await change({ exiftool: "exiftool" }); reread = true; draw(); check(); } }, t("s_auto"))))]],
    ];
    nav.replaceChildren(...sections.map(([id]) => h("button" + (id === at ? ".on" : ""), { type: "button", onclick: () => { at = id; draw(); body.querySelector(`[data-section=${id}]`)?.scrollIntoView({ block: "start", behavior: "smooth" }); } }, t("ss_" + id))));
    const top = body.scrollTop;
    body.replaceChildren(...sections.map(([id, lines]) => h("section.set-section", { "data-section": id }, h("h3", {}, t("ss_" + id)), lines)));
    body.scrollTop = top;
  }
  body.className = "set-body";
  body.onscroll = () => {
    const secs = [...body.querySelectorAll(".set-section")];
    const now = secs.filter((x) => x.offsetTop - body.offsetTop <= body.scrollTop + 24).pop() ?? secs[0];
    if (now && now.dataset.section !== at) { at = now.dataset.section; nav.querySelectorAll("button").forEach((b, i) => b.classList.toggle("on", secs[i] === now)); }
  };
  function keywordLibrary() {
    const n = s => s.keywords.length;
    const tree = h("div.kw-tree", {}, settings.keywords.map((k) => h("div.kw-row", { style: `padding-left:${(k.split(KSEP).length - 1) * 16}px`, title: keyText(k) },
      h("span", {}, leafOf(k)), h("button.x", { type: "button", title: t("s_kw_forget"), "aria-label": t("s_kw_forget") + ": " + leafOf(k), onclick: async () => { settings = await invoke("forget_keyword", { path: k }); draw(); } }, icon("cross")))));
    return h("div", {}, h("div", {}, n(settings) ? t("s_kw_count", { n: n(settings) }) : t("s_kw_empty")),
      h("div.row", { style: "margin-top:8px" },
        h("button.btn.small", { onclick: async () => { try { const r = await invoke("import_keywords"); if (r) { settings = r[0]; draw(); note(t("s_kw_imported", { n: r[1] })); } } catch (e) { failed(e); } } }, t("s_kw_import")),
        h("button.btn.small", { id: "kw-learn", onclick: async (e) => {
          const b = e.currentTarget;
          b.disabled = true;
          try { const r = await invoke("learn_from_folder", { start: state.folder }); if (r) { settings = r[0]; draw(); note(t("s_kw_imported", { n: r[1] })); } } catch (err) { failed(err); } finally { b.disabled = false; b.textContent = t("s_kw_folder"); }
        } }, t("s_kw_folder")),
        h("button.btn.small", { disabled: !n(settings), onclick: async () => { try { const p = await invoke("export_keywords"); if (p) note(t("s_kw_saved", { path: p })); } catch (e) { failed(e); } } }, t("s_kw_export"))),
      n(settings) ? h("details.kw-lib", {}, h("summary", {}, t("s_kw_show")), tree) : "");
  }
  draw();
  check();
  drawBackups();
  if (typeof section === "string") setTimeout(() => { at = section; draw(); body.querySelector(`[data-section=${section}]`)?.scrollIntoView({ block: "start" }); body.querySelector("#set-copyright")?.focus(); });
  await dialog(".big.settings", title, h("div.set-layout", {}, nav, body), (d) => h("div.actions", {}, close));
  if (reread) reload();
  else if (replanned) replan();
}

/* ---------- a newer version ---------- */

/** Asks GitHub once after the start. Nothing is said without a connection, and a version the user dismissed stays quiet. */
function checkUpdate() {
  if (!settings.checkUpdates) return;
  setTimeout(async () => {
    const r = await invoke("check_update").catch(() => null);
    if (!r?.newer || r.version === settings.skipVersion) return;
    newer = r;
    renderSide();
  }, 3000);
}

/* ---------- help and the first start ---------- */

const KEYS = [["Ctrl+Z · Ctrl+Y", "k_undo"], ["Ctrl+A · Esc", "k_select"], ["Ctrl / Shift + click", "k_more"], ["←  →  ↑  ↓", "k_move"],
  ["Space", "k_large"], ["0 … 5", "k_rate"], ["P · X · U", "k_flag"], ["6 … 9", "k_label"], ["G · L · M", "k_grid"], ["Del", "k_delete"], ["Ctrl+C · Ctrl+V", "k_copy"], ["Ctrl+K", "k_kw"], ["Ctrl+E", "k_edit"], ["Ctrl+Shift+C · V", "k_kwCopy"], ["Alt+1 … 9", "k_spot"], ["+ · − · Ctrl+wheel", "k_size"], ["F5", "k_reload"], ["F1", "k_keys"]];
function showKeys() {
  if (document.querySelector("dialog") || tour.on) return;
  dialog(".keys", h("h2", {}, t("help")),
    (d) => h("div.tour-offer", {}, h("div", {}, h("b", {}, t("tourTitle")), h("p.dim", {}, t("tourText"))),
      h("button.btn.primary", { id: "tour-start", autofocus: true, onclick: () => { d.close(); startTour(); } }, t("tourStart"))),
    h("div.row", { style: "margin:4px 0 10px" }, h("button.btn.small", { id: "report-problem", onclick: (e) => { e.currentTarget.closest("dialog").close(); setTimeout(() => reportProblem()); } }, t("rp_button")), h("span.dim", {}, t("rp_short"))),
    h("h3", {}, t("keys")),
    h("dl.details", {}, KEYS.flatMap(([k, what]) => [h("dt", {}, h("kbd", {}, k.replace("Space", t("space")))), h("dd", {}, t(what))])),
    (d) => h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, t("close"))));
}

/* ---------- the guided tour ---------- */

/** Bubbles that point at the parts of the window one after another. A step whose part is not shown is left out. */
const TOUR = [
  { id: "welcome" },
  { id: "folders", at: () => side.querySelector(".folders-part") },
  { id: "photos", at: () => $("main").querySelector(".grid"), folder: true, tab: "view" },
  { id: "filters", at: () => fpBox, folder: true, tab: "view" },
  { id: "preview", at: () => previewPart, folder: true, tab: "view" },
  { id: "layout", at: () => $("main").querySelector(".arrange"), folder: true, tab: "view" },
  { id: "details", at: () => detailPart, folder: true, tab: "view" },
  { id: "keywords", at: () => kwPart, folder: true, tab: "view" },
  { id: "time", at: () => timePart, folder: true, tab: "view" },
  { id: "place", at: () => placePart, folder: true, tab: "view" },
  { id: "status", at: () => $("main").querySelector(".status-bar"), folder: true },
  { id: "fixFolder", at: () => $("fix-folder"), folder: true },
  { id: "check", at: () => side.querySelector(".brand .check-btn") },
  { id: "first", at: () => $("main").querySelector(".welcome .btn.primary"), folder: false },
  { id: "help", at: () => side.querySelectorAll(".brand .icon")[1] },
];
const tour = { on: false, steps: [], at: 0, timer: 0, back: "view" };

function startTour() {
  if (tour.on) return;
  const shown = (el) => el?.isConnected && el.getClientRects().length > 0;
  tour.back = mode;
  // A step in another tab opens that tab when its turn comes.
  tour.steps = TOUR.filter((s) => (s.folder == null || s.folder === !!state.folder) && (!s.at || s.tab || shown(s.at())));
  tour.at = 0;
  tour.on = true;
  const spot = h("div.tour-spot"), bubble = h("div.tour-bubble", { role: "dialog", "aria-modal": "true", tabIndex: -1 });
  // The window stays as it is under the tour; clicks do not reach it.
  const layer = h("div.tour", { onpointerdown: (e) => e.target === layer && e.preventDefault() }, spot, bubble);
  document.body.append(layer);
  addEventListener("keydown", tourKeys, true);
  addEventListener("resize", placeTour);
  tour.timer = setInterval(placeTour, 400); // parts move when photos load
  showStep();
}

function endTour() {
  if (!tour.on) return;
  tour.on = false;
  clearInterval(tour.timer);
  removeEventListener("keydown", tourKeys, true);
  removeEventListener("resize", placeTour);
  document.querySelector(".tour")?.remove();
  setTab(tour.back);
}

function tourGo(by) {
  const to = tour.at + by;
  if (to < 0) return;
  if (to >= tour.steps.length) return endTour();
  tour.at = to;
  showStep();
}

function tourKeys(e) {
  // The window under the tour does not get the keys.
  e.stopPropagation();
  const onButton = !!e.target.closest?.(".tour-bubble button");
  if ((e.key === "Enter" || e.key === " ") && onButton) return; // presses the button
  if (e.key === "Escape") endTour();
  else if (e.key === "ArrowRight" || e.key === "Enter") tourGo(1);
  else if (e.key === "ArrowLeft") tourGo(-1);
  else if (e.key === "Tab") {
    // Focus stays in the bubble.
    const b = [...document.querySelectorAll(".tour-bubble button")];
    const i = b.indexOf(document.activeElement);
    b.at(e.shiftKey ? (i <= 0 ? -1 : i - 1) : (i + 1) % b.length)?.focus();
  }
  e.preventDefault();
}

function showStep() {
  const step = tour.steps[tour.at], last = tour.at === tour.steps.length - 1;
  const bubble = document.querySelector(".tour-bubble");
  if (step.tab) setMode(step.tab);
  bubble.replaceChildren(
    h("h2", { id: "tour-title" }, t("tour_" + step.id)),
    h("p", {}, t("tour_" + step.id + "_text")),
    h("div.tour-foot", {},
      h("small.dim", {}, t("tourStep", { n: tour.at + 1, total: tour.steps.length })),
      h("div.gap"),
      !last && h("button.link", { type: "button", onclick: endTour }, t("tourEnd")),
      tour.at > 0 && h("button.btn.small", { type: "button", onclick: () => tourGo(-1) }, t("tourBack")),
      h("button.btn.small.primary", { type: "button", id: "tour-next", onclick: () => tourGo(1) }, t(last ? "tourDone" : "tourNext"))));
  bubble.setAttribute("aria-labelledby", "tour-title");
  bubble.dataset.step = step.id;
  step.at?.()?.scrollIntoView({ block: "nearest" });
  placeTour();
  bubble.querySelector("#tour-next").focus();
}

/** Puts the light on the part and the bubble next to it, where there is room. */
function placeTour() {
  const step = tour.steps[tour.at], spot = document.querySelector(".tour-spot"), bubble = document.querySelector(".tour-bubble");
  if (!step || !spot) return;
  const el = step.at?.();
  const gap = 14, pad = 6, W = innerWidth, H = innerHeight, bw = bubble.offsetWidth, bh = bubble.offsetHeight;
  if (!el?.isConnected || !el.getClientRects().length) {
    spot.hidden = true;
    bubble.dataset.side = "none";
    bubble.style.left = Math.round((W - bw) / 2) + "px";
    bubble.style.top = Math.round((H - bh) / 2.4) + "px";
    return;
  }
  const b = el.getBoundingClientRect();
  const r = { left: Math.max(4, b.left - pad), top: Math.max(4, b.top - pad), right: Math.min(W - 4, b.right + pad), bottom: Math.min(H - 4, b.bottom + pad) };
  spot.hidden = false;
  Object.assign(spot.style, { left: r.left + "px", top: r.top + "px", width: r.right - r.left + "px", height: r.bottom - r.top + "px" });
  const room = { right: W - r.right, left: r.left, bottom: H - r.bottom, top: r.top };
  const fits = (s) => room[s] >= (s === "left" || s === "right" ? bw : bh) + gap + 8;
  const sideOf = ["right", "left", "bottom", "top"].find(fits) ?? "inside";
  const clamp = (v, lo, hi) => Math.round(Math.max(lo, Math.min(v, hi)));
  const midX = (r.left + r.right) / 2, midY = (r.top + r.bottom) / 2;
  let x, y;
  if (sideOf === "right" || sideOf === "left") {
    x = sideOf === "right" ? r.right + gap : r.left - gap - bw;
    y = clamp(midY - bh / 2, 8, H - bh - 8);
    bubble.style.setProperty("--arrow", clamp(midY - y, 18, bh - 18) + "px");
  } else if (sideOf === "bottom" || sideOf === "top") {
    y = sideOf === "bottom" ? r.bottom + gap : r.top - gap - bh;
    x = clamp(midX - bw / 2, 8, W - bw - 8);
    bubble.style.setProperty("--arrow", clamp(midX - x, 18, bw - 18) + "px");
  } else {
    // A part as large as the window: the bubble goes over its lower part.
    x = clamp(midX - bw / 2, 8, W - bw - 8);
    y = clamp(r.bottom - bh - 24, 8, H - bh - 8);
  }
  bubble.dataset.side = sideOf;
  bubble.style.left = x + "px";
  bubble.style.top = y + "px";
}

/** Once: home is the zone of folders without their own, and the clock from home in "Correct the time". */
async function askHome() {
  const system = Intl.DateTimeFormat().resolvedOptions().timeZone;
  let home = settings.defaultZone === "Europe/Prague" && zones.includes(system) ? system : settings.defaultZone;
  await dialog(".home", h("h2", {}, t("homeTitle")), h("p.dim", {}, t("homeText")), h("div", { style: "margin:14px 0 4px" }, zonePicker(home, (z) => (home = z))),
    (d) => h("div.actions", {}, h("button.btn.primary", { onclick: () => d.close() }, t("homeGo"))));
  await change({ defaultZone: home, homeAsked: true });
}

/** The copyright text: "©" with the name after it. Only the sign means none. */
const copyrightOf = (text) => {
  const v = text.trim();
  return v === "©" ? "" : v;
};

/** Once, also for users of older versions without a copyright: who takes the photos. Fills the copyright in the settings, never in photos. */
async function askAuthor() {
  let name = "";
  const input = h("input.set-input", { type: "text", id: "author-name", placeholder: t("authorName"), "aria-label": t("authorName"), autocomplete: "name",
    oninput: (e) => (name = e.target.value) });
  const answer = await dialog(".author", h("h2", {}, t("authorTitle")), h("p.dim", {}, t("authorText")),
    h("form", { method: "dialog", style: "margin:14px 0 4px", onsubmit: (e) => { e.preventDefault(); e.target.closest("dialog").close("yes"); } }, input),
    (d) => h("div.actions", {}, h("button.btn", { type: "button", onclick: () => d.close("no") }, t("authorSkip")), h("button.btn.primary", { type: "button", onclick: () => d.close("yes") }, t("authorSave"))));
  // A name typed with its own sign keeps it once.
  const own = name.trim().replace(/^(©|\(c\))\s*/i, "");
  await change({ authorAsked: true, ...(answer === "yes" && own ? { copyright: "© " + own } : {}) });
}

/* ---------- start ---------- */

function render() {
  renderSide();
  renderMain();
  update();
}

listen("progress", (e) => progress(e.payload));
listen("close-requested", async () => {
  if (document.querySelector("dialog")) return;
  endTour();
  if (state.busy) {
    if (!(await ask(t("closeSavingQ"), t("closeSavingText"), t("stopClose"), t("stay"), true))) return;
    if (!state.busy) return invoke("quit");
    state.busy.quit = true;
    invoke("cancel");
  } else {
    // What is being written is finished first.
    await flush();
    if (await leave()) invoke("quit");
  }
});
listen("tauri://drag-drop", (e) => e.payload.paths?.[0] && open(e.payload.paths[0]));
addEventListener("contextmenu", (e) => e.target.matches("input") || e.preventDefault());
// The link of the map licence opens in the browser, never in this window.
addEventListener("click", (e) => { if (e.target.closest(".leaflet-control-attribution a")) { e.preventDefault(); invoke("open_map_licence").catch(failed); } });

({ settings, zones, places, version } = await invoke("start"));
setLang(settings.language || (navigator.language.startsWith("cs") ? "cs" : "en"));
theme();
mode = MODES.includes(settings.mode) ? settings.mode : "view";
document.body.dataset.mode = mode;
sizes();
startSplit();
startMap();
render();
if (!settings.homeAsked) await askHome();
if (!settings.authorAsked && !settings.copyright?.trim()) await askAuthor();
if (settings.folder) await open(settings.folder).catch(() => {});
checkUpdate();
if (await invoke("crashed").catch(() => false)) note(t("rp_crashed"), [t("rp_button"), () => reportProblem(true)]);
// Once, by itself; then from Help.
if (!settings.tourShown && !document.querySelector("dialog")) {
  change({ tourShown: true });
  startTour();
}
