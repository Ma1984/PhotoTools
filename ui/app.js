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
  folder: "M3.5 6.5a1 1 0 0 1 1-1h5l2 2.5h8a1 1 0 0 1 1 1V18a1 1 0 0 1-1 1h-15a1 1 0 0 1-1-1z",
  down: "M6 9l6 6 6-6",
};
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
const failed = (e) => dialog("", h("h2", {}, t("failed")), h("p", {}, errorText(e)), (d) => h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, "OK")));

/* ---------- state ---------- */

let settings, zones, places;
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
  selected: new Set(), // items
  anchor: null,
  filter: "all",
  addZones: true,
  reading: false,
  missing: false, // ExifTool
  busy: null,
  note: "",
};

async function change(c) {
  settings = await invoke("set_settings", { change: c });
}

/* ---------- tabs ---------- */

/**
 * The window works in one of three modes on the open folder, and the map of photos is the fourth tab:
 * view only looks and filters, time is about time zones and clocks, place puts photos on the map.
 */
const MODES = ["view", "time", "place"];
let mode = "view";
/** Filters of each mode, the first of them shows everything. */
const chipsOf = { view: ["all"], time: ["all", "zone", "changed", "date"], place: ["all", "point", "changed"] };
/** Where keywords are edited; the other modes only show them. */
const KEYWORDS_IN = "view";

/** Switches the tab; the map covers the photos, the other tabs share them. */
function setTab(tab) {
  if (state.busy || (!$("cover").hidden && !inLibrary())) return;
  if (tab === "map") return inLibrary() || openLibrary();
  const was = inLibrary();
  if (was) closeLibrary();
  if (tab === mode) return was && renderTabs();
  setMode(tab);
}
function setMode(m) {
  if (!MODES.includes(m) || m === mode) return;
  mode = m;
  document.body.dataset.mode = m;
  if (!chipsOf[m].includes(state.filter)) state.filter = "all";
  change({ mode: m });
  renderMain();
  update();
}

/* ---------- sizes the user can change ---------- */

const PANEL = { min: 300, normal: 372 }, THUMB = { min: 110, normal: 158, max: 360, step: 24 };
/** The photos keep at least this much room next to the folders. */
const roomForPhotos = () => innerWidth - 236 - 340;
const fitPanel = (w) => Math.round(Math.max(PANEL.min, Math.min(w, roomForPhotos())));
const fitThumb = (w) => Math.round(Math.max(THUMB.min, Math.min(w, THUMB.max)));
function sizes() {
  document.body.style.setProperty("--panel-w", (settings.panelWidth || PANEL.normal) + "px");
  document.body.style.setProperty("--thumb", fitThumb(settings.thumbSize || THUMB.normal) + "px");
  const range = document.querySelector(".size input");
  if (range) range.value = settings.thumbSize;
}
let saveSizes;
/** Shows a size at once and remembers it when the user stops changing it. */
function resize(c) {
  Object.assign(settings, c);
  sizes();
  clearTimeout(saveSizes);
  saveSizes = setTimeout(() => change({ panelWidth: settings.panelWidth, thumbSize: settings.thumbSize }), 400);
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

const request = () => ({ positions: [...state.positions].map(([f, p]) => [f, p]), addZones: state.addZones, fixes: [...state.fixes], keywords: [...state.keywords] });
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
const writes = (p) => p.zone.state === "add" || p.zone.state === "fix" || changesPoint(p) || changesKeywords(p);
const filters = {
  all: () => true,
  zone: (i) => state.facts.has(i.files[0]) && i.files.some((f) => state.facts.get(f)?.offset == null),
  point: (i) => pointOf(i) === null,
  changed: (i) => plansOf(i).some(writes),
  date: (i) => i.files.some((f) => state.facts.has(f) && !state.facts.get(f).taken),
};
/** These come from the overview of the library and are offered only then. */
const rare = ["date"];
const visible = () => inOrder(state.items.filter(mode === "view" ? viewMatch : filters[state.filter]));

/* ---------- filters of the view ---------- */

/** What the view filters by; an empty value lets everything through. */
const vf = { kind: "", camera: "", lens: "", isoMin: "", isoMax: "", aperture: "", focal: "", keyword: "", point: "" };
const clearView = () => Object.keys(vf).forEach((k) => (vf[k] = ""));
const factOf = (item, k) => item.files.map((f) => state.facts.get(f)).find((x) => x?.[k] != null)?.[k];
const isVideo = (item) => item.kind.startsWith("video");
const isRaw = (item) => !!item.raw;
const apertureText = (a) => "f/" + +a.toFixed(1);
const focalText = (f) => +f.toFixed(1) + " mm";
function viewMatch(i) {
  if (vf.kind && !(vf.kind === "video" ? isVideo(i) : vf.kind === "raw" ? isRaw(i) : !isVideo(i))) return false;
  if (vf.camera && factOf(i, "camera") !== vf.camera) return false;
  if (vf.lens && factOf(i, "lens") !== vf.lens) return false;
  const iso = factOf(i, "iso");
  if ((vf.isoMin || vf.isoMax) && iso == null) return false;
  if (vf.isoMin && iso < +vf.isoMin) return false;
  if (vf.isoMax && iso > +vf.isoMax) return false;
  if (vf.aperture && String(factOf(i, "aperture")) !== vf.aperture) return false;
  if (vf.focal && String(factOf(i, "focal")) !== vf.focal) return false;
  if (vf.keyword) {
    const k = keywordsOf(i);
    if (vf.keyword === "-" ? k.size : !k.has(lower(vf.keyword))) return false;
  }
  if (vf.point === "yes" && !pointOf(i)) return false;
  if (vf.point === "no" && pointOf(i) !== null) return false;
  return true;
}
/** The values a filter can take in this folder, in a sensible order. */
function valuesOf(k) {
  const all = new Set(state.items.map((i) => factOf(i, k)).filter((v) => v != null));
  return [...all].sort(typeof [...all][0] === "number" ? (a, b) => a - b : (a, b) => plain(a).localeCompare(plain(b)));
}
function keywordsHere() {
  const all = new Map();
  for (const i of state.items) for (const [key, k] of keywordsOf(i)) all.set(key, k);
  return [...all.values()].sort((a, b) => plain(keyText(a)).localeCompare(plain(keyText(b))));
}

/** The filters of the view: only those that tell the photos of this folder apart. */
function viewFilters() {
  const pick = (key, label, options, always) => {
    if (!vf[key] && !always && options.length < 2) return "";
    return h("label.vf" + (vf[key] ? ".on" : ""), {}, h("span", {}, label),
      h("select", { "data-filter": key, onchange: (e) => { vf[key] = e.target.value; renderMain(); update(); } },
        h("option", { value: "" }, t("vf_any")), options.map(([v, text]) => h("option", { value: v, selected: String(v) === vf[key] }, text))));
  };
  const kinds = [["photo", t("vf_photos")], ["raw", "RAW"], ["video", t("vf_videos")]].filter(([k]) => state.items.some((i) => (k === "video" ? isVideo(i) : k === "raw" ? isRaw(i) : !isVideo(i))));
  const isos = valuesOf("iso").map((v) => [String(v), String(v)]);
  const words = keywordsHere();
  const points = state.items.map(pointOf);
  const any = Object.values(vf).some(Boolean);
  const shown = visible().length;
  return [
    pick("kind", t("vf_kind"), kinds),
    pick("camera", t("d_camera"), valuesOf("camera").map((v) => [v, v])),
    pick("lens", t("d_lens"), valuesOf("lens").map((v) => [v, v])),
    (isos.length || vf.isoMin || vf.isoMax) ? h("div.vf-iso", {}, pick("isoMin", t("vf_isoFrom"), isos, true), pick("isoMax", t("vf_isoTo"), isos, true)) : "",
    pick("aperture", t("d_aperture"), valuesOf("aperture").map((v) => [String(v), apertureText(v)])),
    pick("focal", t("d_focal"), valuesOf("focal").map((v) => [String(v), focalText(v)])),
    pick("keyword", t("keywords"), words.length ? [["-", t("vf_noKeywords")], ...words.map((k) => [k, keyText(k)])] : []),
    pick("point", t("position"), points.some(Boolean) && points.some((p) => p === null) ? [["yes", t("vf_withPoint")], ["no", t("vf_noPoint")]] : []),
    h("span.vf-count", {}, state.facts.size ? t("ofPhotos", { some: num(shown), all: num(state.items.length) }) : "…"),
    any && h("button.link", { onclick: () => { clearView(); renderMain(); update(); } }, t("vf_clear")),
  ];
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
const inOrder = (items) => (settings.byTime ? [...items].sort((a, b) => moment(a) - moment(b) || 0) : items);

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
    h("div.dir" + (shownDir() === path ? ".now" : ""), { style: `--depth:${depth}`, "data-path": path, oncontextmenu: (e) => folderMenu(e, path) }, twist,
      h("button.name", { type: "button", title: path, "aria-current": shownDir() === path ? "true" : null, onclick: () => pickDir(path) }, name),
      h("button.fav" + (fav ? ".on" : ""), { type: "button", tabIndex: -1, title: t(fav ? "removeFavorite" : "addFavorite"), "aria-label": t(fav ? "removeFavorite" : "addFavorite"), "aria-pressed": String(fav), onclick: () => toggleFavorite(path) }, icon("star"))),
    kids);
}

/** The folder that the window shows: the one on the map while the map is open. */
const shownDir = () => (inLibrary() ? lib.folder : state.folder);
/** A folder chosen on the left: the map shows its photos while it is open, otherwise the folder opens. */
const pickDir = (path) => (inLibrary() ? showFolder(path) : open(path));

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

function folderMenu(e, path) {
  const i = settings.favorites.findIndex((f) => sameDir(f, path));
  menu(e, [
    [t("open"), () => (inLibrary() ? goTo(path) : open(path))],
    [t(i >= 0 ? "removeFavorite" : "addFavorite"), () => toggleFavorite(path)],
    ["-"],
    [t("newFolder") + "…", () => newFolder(path)],
    !inLibrary() && state.selected.size > 0 && [t("moveHere", { n: state.selected.size }), () => moveTo(path), null, !!state.busy || sameDir(path, state.folder ?? "")],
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

/** Moves the selected photos into another folder, after the user agrees. */
async function moveTo(to) {
  if (!to || state.busy || !state.selected.size) return;
  const items = [...state.selected];
  if (items.every((i) => sameDir(dirOf(i.files[0]), to))) return note(t("alreadyThere"));
  const files = filesOf(items);
  const pending = items.filter((i) => i.files.some((f) => state.positions.has(f) || state.fixes.has(f) || state.keywords.has(f))).length;
  // Like in a file manager the photos move at once; only changes that would be lost are asked about.
  if (pending && !(await ask(t("moveQ", { n: items.length, name: baseName(to) }), t("moveUnsaved", { n: pending }), t("move"), t("cancel"), true))) return;
  if (pending) settle(() => files.forEach((f) => { state.positions.delete(f); state.fixes.delete(f); state.origin.delete(f); state.keywords.delete(f); }));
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

/** Puts the photos of the last move back. */
async function undoMove() {
  if (state.busy) return;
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
  side.replaceChildren(
    h("div.brand", {}, "PhotoTools", h("div.row", {}, iconButton("help", t("help") + " (F1)", showKeys), iconButton("gear", t("settings"), openSettings))),
    h("div.tree", {},
      h("h3", {}, t("favorites")),
      settings.favorites.length ? settings.favorites.map((f) => dirRow(f, baseName(f), 0, "f")) : h("p.fav-hint", {}, t("favoritesHint")),
      h("h3", {}, t("places")),
      places.map((p) => dirRow(p.path, p.code === "disk" ? p.path : t("pl_" + p.code), 0, "p"))),
    h("button.btn.quiet", { onclick: async () => { const d = await invoke("pick_folder", { start: shownDir() }); if (d) pickDir(d); } }, "+ " + t("open")));
  side.querySelector(".tree").scrollTop = at;
}
const side = $("side");
const theme = () => (document.documentElement.dataset.theme = settings.dark ? "dark" : "light");

/* ---------- opening a folder ---------- */

let generation = 0;

async function leave() {
  const pending = new Set([...state.positions.keys(), ...state.fixes.keys(), ...state.keywords.keys()]).size;
  if (!pending) return true;
  if (!(await ask(t("discardQ"), t("discardText", { n: pending }), t("discard"), t("stay"), true))) return false;
  settle(() => { state.positions.clear(); state.fixes.clear(); state.origin.clear(); state.keywords.clear(); });
  return true;
}

async function open(path, keep, filter) {
  if (state.busy || (!keep && !(await leave()))) return;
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
  if (!same) clearView();
  if (filter === "point" || filter === "zone") setMode(filter === "point" ? "place" : "time");
  if (filter || !same) state.filter = filter ?? "all";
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
  if (state.missing || state.filter !== "all") { renderMain(); update(); }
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
  if (settings.byTime && layout(inOrder([...cells.keys()])) !== state.layout) renderMain([...cells.keys()]);
  update();
}

/* Edits that were not saved yet can be taken back one by one. */
const past = [], future = [];
// The zones of folders belong to the steps too, although they are kept in the settings at once.
const snapshot = () => [new Map(state.positions), new Map(state.fixes), new Map(state.origin), new Map(state.keywords), { ...settings.zones }];
const tellUnsaved = () => invoke("set_unsaved", { unsaved: state.positions.size + state.fixes.size + state.keywords.size > 0 });

/** Remembers how things are, so that the next edit can be taken back. */
function step() {
  past.push(snapshot());
  if (past.length > 50) past.shift();
  future.length = 0;
}
function setPositions(edit) {
  step();
  edit();
  tellUnsaved();
}
/** A change that is not an edit: what came before it is over. */
function settle(edit) {
  edit();
  past.length = future.length = 0;
  tellUnsaved();
}
function travel(from, to) {
  if (!from.length) return;
  to.push(snapshot());
  let folderZones;
  [state.positions, state.fixes, state.origin, state.keywords, folderZones] = from.pop();
  state.note = "";
  tellUnsaved();
  if (JSON.stringify(folderZones) === JSON.stringify(settings.zones)) return replan();
  change({ zones: folderZones }).then(() => { renderSide(); replan(); }, failed);
}

/* ---------- photos ---------- */

const cells = new Map(); // item → element
const thumb = (path) => convertFileSrc("thumb/" + path, "pt") + "?" + generation;
const seen = new IntersectionObserver((list) => {
  for (const e of list) {
    if (!e.isIntersecting) continue;
    seen.unobserve(e.target);
    const img = h("img", { alt: "", draggable: false, onerror: () => img.remove(), src: thumb(e.target.dataset.path) });
    e.target.prepend(img);
  }
}, { rootMargin: "300px" });

function cell(item) {
  const pic = h("div.pic", {}, h("span.badge", {}, item.badge));
  pic.dataset.path = item.files[0];
  return h("button.photo", { type: "button", role: "option", tabIndex: -1, title: item.files.join("\n"),
    onpointerdown: (e) => press(e, item),
    ondblclick: () => preview(item),
    oncontextmenu: (e) => photoMenu(e, item),
  }, pic, h("div.first", {}, h("div.name", {}, item.name), h("div.clock")), h("div.state"));
}

const dayText = (d) => new Date(d).toLocaleDateString(getLang(), { timeZone: "UTC", weekday: "short", day: "numeric", month: "long", year: "numeric" });
const dayOf = (item) => localTime(item)?.slice(0, 10) ?? "";
const layout = (items) => items.map((i) => i.files[0] + dayOf(i)).join("\n");
/** Photos by time stand under their days. */
function withDays(items) {
  if (!settings.byTime || !state.facts.size) return items.map((i) => cells.get(i));
  const out = [];
  let day = null, count = null, n = 0;
  for (const i of items) {
    if (dayOf(i) !== day) {
      day = dayOf(i);
      n = 0;
      count = h("span.dim");
      out.push(h("div.day", {}, day ? dayText(day) : t("zs_noDate"), " ", count));
    }
    count.textContent = t("photos", { n: ++n });
    out.push(cells.get(i));
  }
  return out;
}

function cellState(item) {
  if (mode === "view") {
    const iso = factOf(item, "iso"), a = factOf(item, "aperture"), sh = factOf(item, "shutter");
    const text = [sh && sh + " s", a && apertureText(a), iso && "ISO " + iso].filter(Boolean).join(" · ");
    return [h("span.dim.exif", { title: factOf(item, "exposure") ?? "" }, text), pointOf(item) ? icon("pin") : null];
  }
  const plans = plansOf(item);
  if (!plans.length) return [];
  const p = plans.find((x) => x.zone.state === "fix") ?? plans.find((x) => x.zone.state === "add") ?? plans[0];
  const z = p.zone;
  const zone = z.state === "fix" ? h("span.add", { title: fixText(z) }, t("adds", { offset: z.time.slice(11, 16) + " " + z.offset }))
    : z.state === "has" && z.expected ? h("span.warn", { title: t("wrongZone", z) }, z.offset)
    : z.state === "add" ? h("span.add", { title: season(item, z.offset) }, t("adds", { offset: z.offset })) : z.state === "has" ? h("span", {}, z.offset)
    : z.state === "check" ? h("span.warn", { title: t("checkWhy", { zone: z.zone.replaceAll("_", " ") }) }, t("zs_check")) : h("span.warn", { title: t("zs_" + z.state) }, t("zs_" + z.state));
  const point = pointOf(item);
  const mark = plans.some(changesPoint) ? icon("pin") : point ? icon("pin") : null;
  if (mark && plans.some((x) => x.point.state === "set")) mark.classList.add("add");
  if (plans.some((x) => x.point.state === "remove")) return [zone, h("span.warn", {}, t("noPoint"))];
  return [zone, mark];
}

/** `keep`: these photos stay on the screen, whatever the filter says now. */
function renderMain(keep = null) {
  const main = $("main");
  const old = new Map(cells);
  cells.clear();
  seen.disconnect();
  if (!state.folder) {
    main.replaceChildren(h("div.center.welcome", {}, h("h1", {}, t("welcomeTitle")), h("p.dim", {}, t("welcomeText")),
      h("div.row", {}, h("button.btn.primary", { onclick: async () => { const d = await invoke("pick_folder", { start: null }); if (d) open(d); } }, t("open")),
      h("button.btn.with-icon", { onclick: () => setTab("map") }, icon("map"), t("library"))), h("small.dim", {}, t("welcomeDrop"))));
    return;
  }
  const at = main.querySelector(".grid")?.scrollTop ?? 0;
  const items = keep ? inOrder(keep) : visible();
  for (const i of items) {
    const el = old.get(i) ?? cell(i);
    cells.set(i, el);
    if (!el.querySelector("img")) seen.observe(el.firstChild);
  }
  state.layout = layout(items);
  const favorite = isFavorite(state.folder);
  main.replaceChildren(
    h("div.top", {},
      h("div.row", {},
        h("h1", { title: state.folder }, baseName(state.folder)),
        iconButton("star", t(favorite ? "removeFavorite" : "addFavorite"), () => toggleFavorite(state.folder), favorite),
        iconButton("reload", t("reload") + " (F5)", reload),
        h("div.gap"),
        h("label.check", {}, h("input", { type: "checkbox", checked: settings.subfolders, onchange: async (e) => {
          if (!(await leave())) return (e.target.checked = settings.subfolders);
          settings.subfolders = e.target.checked;
          open(state.folder, true);
        } }), h("span", {}, t("subfolders")))),
      noteLine,
      h("div.row.bar-row", {}, h("div.chips" + (mode === "view" ? ".vfs" : ""), { id: "chips" }), h("div.gap"),
        h("label.size", { title: t("thumbSize") + " (+ −)" }, icon("photo"),
          h("input", { type: "range", min: THUMB.min, max: THUMB.max, step: 2, value: settings.thumbSize, "aria-label": t("thumbSize"), oninput: (e) => resize({ thumbSize: +e.target.value }) }),
          icon("photo")),
        h("div.sort", { title: t("sortHint") }, segment([[false, t("byName")], [true, t("byTime")]], settings.byTime, async (v) => {
        settings.byTime = v;
        renderMain();
        update();
        change({ byTime: v });
      }, t("sort")))),
      state.missing && h("div.box", {}, h("b", {}, t("noExifTool")), " " + t("noExifToolHint"), h("button.link", { onclick: openSettings }, t("settings")))),
    h("div.line.idle", { id: "line" }, h("i")),
    h("div.grid", { role: "listbox", "aria-multiselectable": "true", tabIndex: 0, onpointerdown: (e) => { if (e.target === e.currentTarget && e.button === 0) select([]); },
      onwheel: (e) => { if (e.ctrlKey || e.metaKey) { e.preventDefault(); thumbBy(e.deltaY < 0 ? 1 : -1); } } },
      items.length ? withDays(items) : h("div.none", {}, t(state.items.length ? "emptyFilter" : "emptyFolder")),
      state.onlineOnly > 0 && h("div.none", {}, t("onlineOnly", { n: state.onlineOnly }))));
  main.querySelector(".grid").scrollTop = at;
}

const reload = () => { children.clear(); renderSide(); if (state.folder) open(state.folder, true); };

function renderChips() {
  if (mode === "view") {
    // Do not pull a list from under the user's hands.
    if (!$("chips")?.contains(document.activeElement)) $("chips")?.replaceChildren(...viewFilters().filter(Boolean),
      h("button.link", { title: "Ctrl+A", disabled: !visible().length, onclick: () => select(everything() ? [] : visible()) }, t(everything() ? "clear" : "selectAll")));
    return;
  }
  $("chips")?.replaceChildren(...chipsOf[mode].filter((f) => !rare.includes(f) || state.filter === f).map((f) => h("button.chip", { "aria-pressed": String(state.filter === f), onclick: () => {
    state.filter = f;
    renderMain();
    update();
  } }, t("f_" + f) + " ", h("b", {}, state.facts.size || f === "all" ? num(state.items.filter(filters[f]).length) : "…"))),
    h("button.link", { title: "Ctrl+A", disabled: !visible().length, onclick: () => select(everything() ? [] : visible()) }, t(everything() ? "clear" : "selectAll")));
}
const everything = () => { const v = visible(); return v.length > 0 && v.every((i) => state.selected.has(i)); };

/** Refreshes everything that depends on the plan or the selection, without building the grid again. */
function update() {
  renderChips();
  for (const [item, el] of cells) {
    el.setAttribute("aria-selected", String(state.selected.has(item)));
    el.lastChild.replaceChildren(...cellState(item).filter(Boolean));
    el.querySelector(".clock").textContent = localTime(item)?.slice(11, 16) ?? "";
  }
  renderPanel();
  renderPins();
  renderTabs();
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
  const over = (m) => {
    if (!map) return false;
    const r = map.getBoundingClientRect();
    return m.clientX >= r.left && m.clientX <= r.right && m.clientY >= r.top && m.clientY <= r.bottom;
  };
  const move = (m) => {
    if (mode !== "place") return;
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
  if (state.busy || !$("cover").hidden || document.querySelector("dialog, .menu") || e.target.matches("input, textarea")) return;
  const ctrl = e.ctrlKey || e.metaKey, key = e.key.toLowerCase();
  const list = visible();
  const step = { ArrowLeft: -1, ArrowRight: 1, ArrowUp: "up", ArrowDown: "down" }[e.key];
  if (step && !e.altKey && list.length && !e.target.closest(".map")) {
    const from = list.indexOf(state.anchor);
    const to = from >= 0 && typeof step === "string" ? above(list, from, step === "up" ? -1 : 1) : list[Math.min(list.length - 1, Math.max(0, from < 0 ? 0 : from + step))];
    if (e.shiftKey) state.selected.add(to), select(state.selected, to);
    else select([to], to);
    cells.get(to)?.scrollIntoView({ block: "nearest" });
  } else if (ctrl && key === "a") select(list);
  else if (ctrl && key === "s") review();
  else if (ctrl && (key === "y" || (key === "z" && e.shiftKey))) travel(future, past);
  else if (ctrl && key === "z") travel(past, future);
  else if (ctrl && e.shiftKey && key === "c") copyKeywords();
  else if (ctrl && e.shiftKey && key === "v") pasteKeywords();
  else if (ctrl && key === "c") copyPoint();
  else if (ctrl && key === "v" && mode === "place") pastePoint();
  else if (ctrl && key === "k" && state.selected.size && mode === KEYWORDS_IN) kwInput.focus();
  else if (e.altKey && !ctrl && /^(Digit|Numpad)[1-9]$/.test(e.code) && mode === "place" && settings.spots[e.code.at(-1) - 1]) useSpot(settings.spots[e.code.at(-1) - 1]);
  else if (e.altKey && !ctrl && ["ArrowLeft", "ArrowRight"].includes(e.key)) { const all = [...MODES, "map"]; setTab(all[(all.indexOf(inLibrary() ? "map" : mode) + (e.key === "ArrowLeft" ? 3 : 1)) % 4]); }
  else if (e.key === " " && state.selected.size && (e.target === document.body || e.target.closest(".grid"))) preview(state.selected.has(state.anchor) ? state.anchor : [...state.selected][0]);
  else if (e.key === "Delete" && mode === "place" && [...state.selected].some(pointOf)) removePoints();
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
  const at = cells.get(list[from]);
  let row = null, best = list[from], gap = Infinity;
  for (let i = from + way; list[i]; i += way) {
    const el = cells.get(list[i]);
    if (el.offsetTop === at.offsetTop) continue;
    row ??= el.offsetTop;
    if (el.offsetTop !== row) break;
    if (Math.abs(el.offsetLeft - at.offsetLeft) < gap) [best, gap] = [list[i], Math.abs(el.offsetLeft - at.offsetLeft)];
  }
  return best;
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
    [t("reveal"), () => invoke("reveal_file", { path }).catch(failed)],
    ...(mode === "place" ? [["-"],
      [t("copyPoint"), copyPoint, "Ctrl+C", ![...state.selected].some(pointOf)],
      [t("pastePoint"), pastePoint, "Ctrl+V", !state.copied],
      [t("removePointLong"), removePoints, "Del", ![...state.selected].some(pointOf)],
      [t("spotAdd") + "…", () => addSpot(selectedPoint()), "", !selectedPoint() || !!spotAt(selectedPoint())]] : []),
    ...(mode === KEYWORDS_IN ? [["-"],
      [t("kwCopy"), copyKeywords, "Ctrl+Shift+C", !taggable().some((i) => keywordsOf(i).size)],
      [state.copiedKeywords?.length ? t("kwPaste", { list: state.copiedKeywords.map(leafOf).join(", ") }) : t("kwPasteNone"), pasteKeywords, "Ctrl+Shift+V", !state.copiedKeywords?.length]] : []),
    ...(mode === "time" ? [["-"], [t("fixTitle"), () => fixDialog()]] : []),
    ["-"],
    [t("moveTo", { n: state.selected.size }) + "…", moveSelected],
    files.some((f) => state.positions.has(f) || state.fixes.has(f) || state.keywords.has(f)) && ["-"],
    files.some((f) => state.positions.has(f) || state.fixes.has(f) || state.keywords.has(f)) && [t("forgetAll"), forgetSelected],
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
  setPositions(() => filesOf(state.selected).forEach((f) => { state.positions.delete(f); state.fixes.delete(f); state.origin.delete(f); state.keywords.delete(f); }));
  replan();
}

/** Shows a photo of the grid; moving on moves the selection too. */
function preview(item) {
  const list = visible().includes(item) ? visible() : [...cells.keys()];
  loupe(list.map((i) => ({
    path: i.files[0], name: i.name, video: i.kind.startsWith("video"),
    text: () => {
      const time = localTime(i), z = plansOf(i).map((p) => p.zone).find((x) => x.offset), p = pointOf(i);
      return [time ? when(time) + " " + (z?.offset ?? "") : t("zs_noDate"), p ? place(p) : t("noPoint")];
    },
  })), Math.max(0, list.indexOf(item)), (at) => { select([list[at]], list[at]); cells.get(list[at])?.scrollIntoView({ block: "nearest" }); });
}

function loupe(list, at, moved) {
  const pic = h("div.loupe-pic"), text = h("div.loupe-text"), back = iconButton("left", t("previous"), () => go(-1)), next = iconButton("right", t("next"), () => go(1));
  const large = (path) => convertFileSrc("view/" + path, "pt") + "?" + generation;
  function show() {
    const p = list[at], mine = at;
    const small = h("img", { alt: p.name, draggable: false, src: thumb(p.path), onerror: () => small.remove() });
    pic.replaceChildren(small);
    if (!p.video) {
      const big = h("img", { alt: p.name, draggable: false, src: large(p.path) });
      big.decode().then(() => mine === at && pic.replaceChildren(big), () => {});
    }
    // The next one is ready before it is asked for.
    const after = list[at + 1];
    if (after && !after.video) setTimeout(() => { if (mine === at && pic.isConnected) new Image().src = large(after.path); }, 300);
    text.replaceChildren(h("b", {}, p.name), ...p.text().map((x) => h("span.dim", {}, x)), h("div.gap"), h("span.dim", {}, t("ofPhotos", { some: num(at + 1), all: num(list.length) })),
      h("button.btn.small", { type: "button", onclick: () => invoke("open_file", { path: p.path }).catch(failed) }, t("openFile")));
    back.disabled = !at;
    next.disabled = at === list.length - 1;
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
  if (mode !== "place") return;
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
  return new Tiles("", { maxZoom: 19, maxNativeZoom: topo ? 17 : 19, attribution: "© OpenStreetMap" + (topo ? ", SRTM · © OpenTopoMap (CC-BY-SA)" : "") });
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
    mode !== "place" ? null : n ? [t("placeHere", { n }), () => assign(e.latlng)] : [t("selectFirst"), () => {}, "", true],
    mode === "place" && ["-"],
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
  const n = mode === "place" ? state.selected.size : 0;
  targetBar.replaceChildren(h("span", {}, n || mode !== "place" ? "" : t("selectToPlace")), n ? h("button.btn.small.primary", { onclick: () => { const p = target; setTarget(null); assign({ lat: p.lat, lng: p.lon }); } }, t("placeHere", { n })) : "",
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

/** Photos closer than a pin on the screen share one pin. */
function renderPins() {
  if (!theMap) return;
  const groups = new Map();
  for (const i of mode === "view" ? visible() : state.items) {
    const p = pointOf(i);
    if (!p) continue;
    const xy = theMap.project([p.lat, p.lon]).divideBy(30).round();
    const fresh = i.files.some((f) => state.positions.has(f));
    const key = `${xy.x} ${xy.y} ${fresh}`;
    if (!groups.has(key)) groups.set(key, { p, fresh, items: [] });
    groups.get(key).items.push(i);
  }
  pins.clearLayers();
  for (const g of groups.values()) {
    const on = g.items.some((i) => state.selected.has(i));
    const html = h("div.pin" + (g.fresh ? ".new" : "") + (on ? ".on" : ""), {}, num(g.items.length));
    const names = g.items.slice(0, 8).map((i) => i.name).join("\n") + (g.items.length > 8 ? "\n" + t("more", { n: g.items.length - 8 }) : "");
    L.marker([g.p.lat, g.p.lon], { icon: L.divIcon({ html, className: "", iconSize: null, iconAnchor: [13, 13] }), title: names, zIndexOffset: on ? 1000 : g.fresh ? 500 : 0 })
      .on("click", () => {
        select(g.items, g.items[0]);
        cells.get(g.items[0])?.scrollIntoView({ block: "nearest" });
      })
      .on("contextmenu", mapMenu)
      .addTo(pins);
  }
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
          const got = new Set(found.map((s) => s.path));
          fitMap(state.items.filter((i) => i.files.some((f) => got.has(f))));
          // What the phone did not know is the next thing to do: those photos are shown and chosen for the map.
          const rest = state.items.filter((i) => pointOf(i) === null);
          if (rest.length) {
            state.filter = "point";
            renderMain();
            select(rest, rest[0]);
          }
          note(t("phoneFound", { n: found.length }) + (rest.length ? " " + t("phoneRest", { n: rest.length }) : ""));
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
    some && ((d) => h("div.set", {}, h("b", {}, t("fixFor")), segment([["folder", t("fixForFolder", { n: num(state.items.length) })], ["selected", t("fixForSelected", { n: num(state.selected.size) })]], scope, (v) => {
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
  if (reopen) fixDialog(reopen);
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
  if (await ask(t("spotRemove", s), t("spotRemoveText"), t("spotRemoveYes"), t("cancel"), true)) saveSpots(settings.spots.filter((x) => x !== s));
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

/* ---------- the map of the photos of one folder ---------- */

const lib = { data: { folders: [], points: [] }, folder: "", scanning: false, again: false, map: null, pins: null, shown: [], when: "" };
const libMap = h("div.map"), libStrip = h("div.strip", { hidden: true }), libStatus = h("span.dim", { role: "status" }), libTop = h("div.row"), libHint = h("div.lib-hint", { hidden: true }), libYears = h("div.years", { hidden: true });
let libRing = null;
const libFinder = placeFinder((c, zoom) => { libRing?.remove(); libRing = ring(lib.map, c); lib.map.setView([c.lat, c.lon], zoom); });
const join = (dir, name) => dir + (/[\\/]$/.test(dir) ? "" : dir.includes("\\") ? "\\" : "/") + name;
const inLibrary = () => libMap.isConnected;

/** Shows the photos of a folder and its subfolders on a map: the open folder, otherwise the one shown last. */
async function openLibrary() {
  if (state.busy) return;
  cover(h("div.lib", {}, h("div.top", {}, libTop), h("div.lib-body", {}, h("div.lib-map", {}, libMap, libYears, libStrip))));
  if (!lib.map) {
    const el = h("div", { style: "position:absolute" });
    libMap.append(el, libFinder.el, libHint);
    lib.map = L.map(el, { worldCopyJump: true, attributionControl: false, zoomSnap: 0.5 }).setView([30, 10], 2);
    L.control.attribution({ prefix: false }).addTo(lib.map);
    lib.pins = L.layerGroup().addTo(lib.map);
    new ResizeObserver(() => lib.map.invalidateSize({ pan: false })).observe(libMap);
    lib.map.on("moveend", libPins);
  }
  lib.tiles?.remove();
  lib.tiles = makeTiles().addTo(lib.map);
  renderTabs();
  await showFolder(state.folder || settings.mapFolder || "");
}

/** Puts the photos of another folder on the map. */
async function showFolder(path) {
  const other = !sameDir(path, lib.folder);
  lib.folder = path;
  if (other) {
    lib.data = { folders: [], points: [] };
    lib.when = "";
    libStatus.textContent = "";
    libShow([]);
  }
  if (path && settings.mapFolder !== path) change({ mapFolder: path });
  renderSide();
  renderLibrary();
  if (!path) return;
  await loadLibrary(true);
  scanLibrary();
}

/** `fit`: the map shows all photos, also when the number of photos with a position is not `fit` anymore. */
async function loadLibrary(fit) {
  const folder = lib.folder;
  const data = folder ? await invoke("library", { folder }) : { folders: [], points: [] };
  if (!inLibrary() || folder !== lib.folder) return;
  const grew = typeof fit === "number" && fit !== data.points.length;
  lib.data = data;
  renderLibrary();
  if ((fit === true || grew) && lib.data.points.length) {
    lib.map.invalidateSize({ pan: false });
    lib.map.fitBounds(L.latLngBounds(lib.data.points.map((p) => [p[0], p[1]])), { padding: [50, 50], maxZoom: 13, animate: false });
  }
  libPins();
}

async function scanLibrary() {
  if (!lib.folder) return;
  if (lib.scanning) {
    lib.again = true;
    return invoke("stop_scan");
  }
  lib.scanning = true;
  const folder = lib.folder, known = lib.data.points.length;
  libStatus.textContent = t("lookingForPhotos");
  renderLibrary();
  let line = "";
  try {
    const r = await invoke("scan_library", { folder });
    line = [r.onlineOnly && t("onlineOnly", { n: r.onlineOnly }), r.missing.length && t("notConnected", { names: r.missing.map(baseName).join(", ") })].filter(Boolean).join(". ");
  } catch (e) {
    line = errorText(e);
  }
  lib.scanning = false;
  if (folder === lib.folder) {
    libStatus.textContent = line;
    await loadLibrary(known);
  }
  if (lib.again) {
    lib.again = false;
    scanLibrary();
  } else renderLibrary();
}

async function pickMapFolder() {
  const d = await invoke("pick_folder", { start: lib.folder || state.folder });
  if (d) showFolder(d);
}

function renderLibrary() {
  const folders = lib.data.folders, folder = lib.folder;
  const all = folders.reduce((n, f) => n + f.photos, 0), without = folders.reduce((n, f) => n + f.position, 0);
  const where = folder ? h("span.lib-folder", { title: folder }, icon("folder"), h("span", {}, baseName(folder))) : "";
  const sum = folder && all ? h("span.lib-sum", {}, t("withPosition", { some: num(all - without), all: num(all) })) : "";
  const gaps = folder && without ? h("button.btn.small", { onclick: showWithout }, t("showWithout", { n: num(without) })) : "";
  libTop.replaceChildren(h("h1", {}, t("library")), where, sum, gaps, libStatus, h("div.gap"),
    folder ? iconButton("reload", t("reload"), scanLibrary) : "");
  libHint.hidden = !!folder && lib.data.points.length > 0;
  if (!folder) {
    libHint.replaceChildren(h("h2", {}, t("libTitle")), h("p.dim", {}, t("libText")), h("button.btn.primary", { onclick: pickMapFolder }, t("chooseFolder")));
  } else libHint.replaceChildren(h("p", {}, t(lib.scanning ? "libReading" : all ? "libNoPoints" : "libNoPhotos")));
  libFinder.texts();
  renderYears();
}

/** Opens the photos that have no position yet, subfolders too when some of them are there. */
async function showWithout() {
  const deeper = lib.data.folders.some((f) => f.position && !sameDir(f.path, lib.folder));
  if (deeper && !settings.subfolders) {
    if (!(await leave())) return;
    await change({ subfolders: true });
  }
  goTo(lib.folder, "point");
}

/** Photos by years, or by months of the chosen year. A click shows only those on the map. */
function renderYears() {
  const year = lib.when.slice(0, 4), n = new Map();
  for (const p of lib.data.points) if (p[4]?.startsWith(year)) n.set(p[4].slice(0, year ? 7 : 4), (n.get(p[4].slice(0, year ? 7 : 4)) ?? 0) + 1);
  const keys = year ? Array.from({ length: 12 }, (_, m) => `${year}-${String(m + 1).padStart(2, "0")}`) : [...n.keys()].sort();
  libYears.hidden = !year && keys.length < 2;
  const top = Math.max(...n.values(), 1);
  const pick = (w) => { lib.when = w; renderYears(); libShow([]); };
  const name = (k) => (k.length > 4 ? new Date(k + "-01").toLocaleDateString(getLang(), { timeZone: "UTC", month: "short" }) : k);
  libYears.replaceChildren(year ? h("button.chip", { type: "button", onclick: () => pick(lib.when.length > 4 ? year : "") }, icon("left"), lib.when.length > 4 ? year : t("allYears")) : "",
    ...keys.map((k) => h("button.year" + (lib.when === k ? ".on" : ""), { type: "button", disabled: !n.has(k), title: `${name(k)}: ${t("photos", { n: n.get(k) ?? 0 })}`, "aria-pressed": String(lib.when === k), onclick: () => pick(lib.when === k ? year : k) },
      h("i", { style: `height:${n.has(k) ? 4 + (26 * n.get(k)) / top : 0}px` }), h("span", {}, name(k)))));
}

/** Photos close to each other on the screen share a pin; only what is in view is drawn. */
function libPins() {
  if (!inLibrary()) return;
  const view = lib.map.getBounds().pad(0.2), zoom = lib.map.getZoom(), groups = new Map();
  const mid = lib.map.getCenter().lng;
  for (const p of lib.data.points) {
    if (lib.when && !p[4]?.startsWith(lib.when)) continue;
    // The world repeats sideways.
    const lon = p[1] + 360 * Math.round((mid - p[1]) / 360);
    if (!view.contains([p[0], lon])) continue;
    const xy = lib.map.project([p[0], lon], zoom);
    const key = Math.floor(xy.x / 54) + " " + Math.floor(xy.y / 54);
    const g = groups.get(key);
    if (g) { g.list.push(p); g.lat += p[0]; g.lon += lon; } else groups.set(key, { list: [p], lat: p[0], lon });
  }
  lib.pins.clearLayers();
  const shown = new Set(lib.shown);
  for (const { list, lat, lon } of groups.values()) {
    const html = h("div.pin.lib-pin" + (list.some((p) => shown.has(p)) ? ".on" : ""), {}, num(list.length));
    L.marker([lat / list.length, lon / list.length], { icon: L.divIcon({ html, className: "", iconSize: null, iconAnchor: [15, 15] }) })
      .on("click", () => libShow(list))
      .on("dblclick", () => lib.map.fitBounds(L.latLngBounds(list.map((p) => [p[0], p[1]])), { padding: [60, 60], maxZoom: 17 }))
      .addTo(lib.pins);
  }
}

function libShow(list) {
  lib.shown = list = [...list].sort((a, b) => (a[4] ?? "").localeCompare(b[4] ?? ""));
  libStrip.hidden = !list.length;
  const dirs = [...new Set(list.map((p) => p[2]))];
  const path = (p) => join(lib.data.folders[p[2]].path, p[3]);
  const days = [...new Set(list.map((p) => p[4]?.slice(0, 10)).filter(Boolean))];
  const day = (d) => new Date(d).toLocaleDateString(getLang(), { timeZone: "UTC", dateStyle: "medium" });
  const large = list.map((p) => ({ path: path(p), name: p[3], video: /\.(mp4|mov|m4v|3gp|3g2|mts|m2ts|avi)$/i.test(p[3]), text: () => [p[4] ? when(p[4]) : t("zs_noDate"), place({ lat: p[0], lon: p[1] })] }));
  const row = h("div.strip-row", { tabIndex: 0, onwheel: (e) => { if (e.deltaY && !e.shiftKey) { row.scrollLeft += e.deltaY; e.preventDefault(); } } });
  let shown = 0;
  const more = () => {
    for (const p of list.slice(shown, shown + 60)) row.append(h("button.shot", { type: "button", title: path(p) + (p[4] ? "\n" + when(p[4]) : ""), onclick: () => loupe(large, list.indexOf(p)),
      oncontextmenu: (e) => menu(e, [[t("preview"), () => loupe(large, list.indexOf(p))], [t("openFile"), () => invoke("open_file", { path: path(p) }).catch(failed)], [t("reveal"), () => invoke("reveal_file", { path: path(p) }).catch(failed)]]) },
      h("img", { alt: p[3], loading: "lazy", draggable: false, src: thumb(path(p)) }), h("span", {}, p[3])));
    shown += 60;
  };
  row.addEventListener("scroll", () => shown < list.length && row.scrollLeft + row.clientWidth > row.scrollWidth - 800 && more());
  more();
  libStrip.replaceChildren(h("div.row", {}, h("b", {}, t("photos", { n: list.length })), h("span.dim", {}, days.length ? day(days[0]) + (days.length > 1 ? " – " + day(days.at(-1)) : "") : ""),
    h("div.chips.dirs", {}, dirs.slice(0, 12).map((d) => h("button.chip", { title: lib.data.folders[d].path, onclick: () => goTo(lib.data.folders[d].path, "all", list.filter((p) => p[2] === d).map((p) => p[3])) }, t("openNamed", { name: baseName(lib.data.folders[d].path) })))),
    h("div.gap"), iconButton("cross", t("close"), () => libShow([]))), row);
  libPins();
}

/** Leaves the library for one of its folders. */
async function goTo(path, filter, names) {
  if (!(await leave())) return;
  closeLibrary();
  await open(path, true, filter);
  if (!names || state.folder !== path) return;
  const wanted = new Set(names);
  const items = state.items.filter((i) => wanted.has(i.name) || i.files.some((f) => wanted.has(baseName(f))));
  if (items.length) {
    select(items, items[0]);
    cells.get(items[0])?.scrollIntoView({ block: "center" });
  }
}
function closeLibrary() {
  if (!inLibrary()) return;
  cover();
  renderSide();
  renderTabs();
}
addEventListener("keydown", (e) => {
  if (!inLibrary() || document.querySelector("dialog, .menu")) return;
  if (e.key === "Escape" && lib.shown.length) libShow([]);
  else if (e.altKey && e.key === "ArrowLeft" && !e.target.matches("input")) setTab("place");
  else if (e.altKey && e.key === "ArrowRight" && !e.target.matches("input")) setTab("view");
});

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
  if (state.addZones) for (const x of state.hints) lines.push([named(x.folder, hintText(x)), t("hintUse"), () => setZone(x.zone, x.folder)]);
  const wrong = wrongZones();
  if (wrong.length) lines.push([t("wrongZones", { n: wrong.length }), t("fixOpen"), () => { select(wrong, wrong[0]); fixDialog(); }]);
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
  return h("div.subs", {}, h("div.sub-list", {}, state.folders.map((f) => {
    const c = counts.get(f.path);
    const what = [c.add && t("n_add", { n: c.add }), c.check && h("span.warn", {}, t("n_check", { n: c.check })), c.has && t("n_has", { n: c.has })].filter(Boolean);
    return h("div.sub", { title: f.path },
      h("div.sub-head", {}, h("span.sub-name", {}, name(f.path)),
        h("button.link", { onclick: () => { pickingFor = pickingFor === f.path ? null : f.path; renderPanel(); } }, f.zone.id.replaceAll("_", " "))),
      h("small", {}, t("src_" + f.zone.source), f.zone.source === "own" ? [" · ", h("button.link", { onclick: () => setZone(null, f.path) }, t("z_reset"))] : "",
        what.length ? [" · ", what.flatMap((w, i) => (i ? [" · ", w] : [w]))] : ""),
      pickingFor === f.path && focused(zonePicker(f.zone.id, (z) => { pickingFor = null; setZone(z, f.path); })));
  })));
}

const zonePart = h("div.part.folder-part"), phonePart = h("div.part.folder-part"), detailPart = h("div.part.chosen"), tools = h("div");
const noteLine = h("p.step-note", { role: "status", hidden: true });
let kwInput;
const kwChips = h("div.chips.kw-chips"), kwHelp = h("small"), kwTitle = h("h2"), kwRecent = h("div.chips.kw-recents", { hidden: true });
const kwPart = h("div.part.keywords.chosen", {}, h("div.title", {}, kwTitle), kwChips, keywordPicker(), kwRecent, kwHelp);
const placeTitle = h("div.place-title");
const placePart = h("div.part.place.chosen", {}, placeTitle, mapBox, spots, tools);

function renderPanel() {
  const panel = $("panel");
  panel.hidden = $("split").hidden = !state.folder;
  document.body.style.gridTemplateColumns = state.folder ? "" : "236px minmax(0, 1fr)";
  if (!state.folder) return;
  const parts = { view: [placePart, kwPart, detailPart], time: [zonePart, detailPart], place: [phonePart, placePart, detailPart] }[mode];
  if (parts.some((el, i) => panel.children[i] !== el) || panel.childElementCount !== parts.length) panel.replaceChildren(...parts);
  placePart.classList.toggle("readonly", mode !== "place");

  // Do not pull the field from under the user's hands.
  if (!zonePart.contains(document.activeElement) || document.activeElement.type !== "text") {
    // With subfolders each of them has its zone in a list; one field above them would not change those with their own.
    const z = state.folders.length > 1 ? null : state.zone;
    zonePart.replaceChildren(
      h("div.group-head", {}, h("span", {}, t("g_folder")), h("span.tag", {}, t("photos", { n: state.items.length }))),
      h("div.title", {}, h("h2", {}, t("zone")), h("label.check", {}, h("input", { type: "checkbox", checked: state.addZones, onchange: (e) => { state.addZones = e.target.checked; replan(); } }), h("span", {}, t("addZones")))),
      z ? zonePicker(z.id, setZone) : "",
      z ? h("small", {}, t("z_" + z.source, { name: z.folder && baseName(z.folder) }), " ", z.source === "own" && h("button.link", { onclick: () => setZone(null) }, t("z_reset")), state.addZones && [h("br"), explainZone(z.id)]) : "",
      subZones(),
      notices(),
      h("div.tool", {}, h("b", {}, t("t_clock")),
        h("div.row", {}, h("button.btn.small.with-icon", { disabled: !state.facts.size, onclick: () => fixDialog() }, icon("clock"), t("fixTitle")), state.fixes.size ? h("button.link", { onclick: forgetFixes }, t("fixForget")) : ""), h("small", {}, t("t_clockText"))));
  }
  phonePart.replaceChildren(
    h("div.group-head", {}, h("span", {}, t("g_folder")), h("span.tag", {}, t("photos", { n: state.items.length }))),
    h("div.tool", {}, h("b", {}, t("t_phone")),
      h("button.btn.small.with-icon", { title: t("phoneText"), onclick: phoneDialog, disabled: !state.facts.size }, icon("phone"), t("fromPhone")), h("small", {}, t("t_phoneText"))));

  const n = state.selected.size;
  placeTitle.replaceChildren(h("div.group-head", {}, h("span", {}, t("g_selected")), h("span.tag", {}, n ? t("photos", { n: n }) : t("g_none"))), h("h2", {}, t("position")));
  spots.hidden = mode !== "place";
  mapBox.dataset.drop = t("dropHere");
  if (!tools.contains(document.activeElement) || document.activeElement.type !== "text") {
    const files = filesOf(state.selected);
    tools.className = "part";
    tools.style.cssText = "padding:0;border:0";
    tools.replaceChildren(...(mode !== "place" ? [h("small", {}, t(n ? ([...state.selected].some(pointOf) ? "viewPoint" : "viewNoPoint") : "viewMapHelp"))] : n ? [
      h("div.row", {},
        h("button.btn.small", { disabled: ![...state.selected].some(pointOf), onclick: removePoints }, t("removePoint")),
        files.some((f) => state.positions.has(f)) && h("button.btn.small", { onclick: forgetPoints }, t("undoPoint")))] : [h("small", {}, t("mapHelp"))]));
    if (n && mode === "place") tools.prepend(h("small", {}, t("mapHelpSel", { n: n })));
  }
  renderSpots();
  renderTarget();
  renderKeywords();
  renderDetails();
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
  kwTitle.textContent = t("keywords");
  kwInput.placeholder = t("kwAdd") + " (Ctrl+K)";
  kwInput.setAttribute("aria-label", t("kwAdd"));
  kwInput.disabled = !items.length;
  kwHelp.textContent = items.length ? "" : t("kwHelp");
  kwHelp.hidden = !!items.length;
  // Used lately and not yet on all the selected photos: one click each.
  const all = (k) => items.every((i) => keywordsOf(i).has(lower(k)));
  const recent = items.length ? (settings.recentKeywords ?? []).filter((k) => !all(k)).slice(0, 8) : [];
  kwRecent.hidden = !recent.length;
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
    return h("span.chip.kw" + (some ? ".some" : "") + (fresh ? ".add" : ""), { title: keyText(k) + (some ? "\n" + t("kwSome", { n, total: items.length }) : "") },
      h("button", { type: "button", onclick: some ? () => tagSelected(k) : null, tabIndex: some ? 0 : -1 }, parentsOf(k) && h("span.kw-parent", {}, keyText(parentsOf(k)) + " › "), leafOf(k), some && h("small", {}, ` ${n}/${items.length}`)),
      h("button.x", { type: "button", title: t("kwRemove"), "aria-label": t("kwRemove") + ": " + leafOf(k), onclick: () => tagSelected(null, k) }, icon("cross")));
  })));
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
  const rows = [];
  const row = (key, value, kind) => value && rows.push(h("dt", {}, t("d_" + key)), h("dd" + (kind ? "." + kind : ""), {}, value));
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
      row("duration", first("duration"));
      row("author", first("author"));
      row("size", first("dimensions"));
      row("files", item.files.map(baseName).join(", "));
    } else {
      for (const k of ["camera", "lens", "exposure", "duration"]) row(k, first(k));
      row("author", first("author"));
      row("size", first("dimensions"));
    }
  }
  detailPart.replaceChildren(h("div.title", {}, h("h2", {}, item.name)), h("dl.details", {}, rows));
}

/* ---------- saving ---------- */

/** What will happen to these photos; a raw file and its JPEG are one photo, as in the grid. */
function counts(items) {
  const all = items.map(plansOf).filter((plans) => plans.some(writes));
  const some = (test) => all.filter((plans) => plans.some(test)).length;
  return { n: all.length, zones: some((p) => p.zone.state === "add"), fixes: some((p) => p.zone.state === "fix"), points: some(changesPoint), keywords: some(changesKeywords) };
}

/** The tabs at the top; time and position say what is left, saving is with them in every tab. */
function renderTabs() {
  const bar = $("tabs");
  const all = counts(state.items), read = state.facts.size > 0 && !!state.folder;
  const text = all.n ? [all.fixes && t("getFix", { n: num(all.fixes) }), all.zones && t("getZone", { n: num(all.zones) }), all.points && t("getPoint", { n: num(all.points) }), all.keywords && t("getKeywords", { n: num(all.keywords) })].filter(Boolean).join(", ") : read ? t("nothingToSave") : "";
  // A photo still lacks a zone when it has none and none is coming.
  const noZone = read ? state.items.filter((i) => filters.zone(i) && i.files.some((f) => state.facts.get(f)?.taken) && !plansOf(i).some((p) => p.zone.state === "add" || p.zone.state === "fix")).length : 0;
  const wrong = read ? wrongZones().length : 0, noPoint = read ? state.items.filter((i) => pointOf(i) === null).length : 0;
  const timeLeft = wrong ? t("st_wrong", { n: wrong }) : noZone ? t("st_noZone", { n: noZone }) : all.zones + all.fixes ? t("st_zoneComing", { n: all.zones + all.fixes }) : t("st_timeOk");
  const pointLeft = noPoint ? t("st_noPoint", { n: noPoint }) : all.points ? t("st_pointComing", { n: all.points }) : t("st_pointOk");
  const now = inLibrary() ? "map" : mode;
  const left = (n, title) => (!read ? "" : n ? h("span.tab-n", { title }, num(n)) : h("span.tab-n.ok", { title }, icon("check")));
  const tab = (id, ic, extra, title) => h("button.tab", { type: "button", role: "tab", "data-tab": id, "aria-selected": String(now === id), title: title ?? null, onclick: () => setTab(id) }, icon(ic), h("span", {}, t("tab_" + id)), extra);
  bar.replaceChildren(
    h("div.tabs", { role: "tablist", "aria-label": t("tabs") },
      tab("view", "photo", "", t("tab_view_tip")),
      tab("time", "clock", left(noZone + wrong, timeLeft), read ? timeLeft : t("tab_time_tip")),
      tab("place", "pin", left(noPoint, pointLeft), read ? pointLeft : t("tab_place_tip")),
      tab("map", "map", "", t("tab_map_tip"))),
    h("div.gap"),
    state.folder ? h("div.save", {},
      h("small", { title: text }, all.n ? t("st_changes", { n: all.n }) : text),
      h("div.steps", {}, iconButton("undo", t("undoStep") + " (Ctrl+Z)", () => travel(past, future)), iconButton("redo", t("redoStep") + " (Ctrl+Y)", () => travel(future, past))),
      h("button.btn.primary", { disabled: !all.n, title: "Ctrl+S" + (text ? " · " + text : ""), onclick: () => review() }, t("review"))) : "");
  const [back, forth] = bar.querySelectorAll(".steps button");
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
].filter(Boolean);

function issuesBox(title, issues, isOpen) {
  if (!issues.length) return null;
  const most = 500;
  return h("details.issues", { open: isOpen }, h("summary", {}, title), h("ul", {},
    issues.slice(0, most).map(([path, why]) => h("li", { title: path }, baseName(path), h("div.dim", {}, why))),
    issues.length > most && h("li.dim", {}, t("more", { n: num(issues.length - most) }))));
}

/** `only`: just the selected photos, when they are not all that would change. */
async function review(only = false) {
  if (state.busy || !state.folder) return;
  const chosen = counts([...state.selected]).n, every = counts(state.items).n;
  if (chosen === 0 || chosen === every) only = false;
  const plan = await invoke("review", { request: request(), only: only ? filesOf(state.selected) : null });
  const list = plan.files.filter(writes);
  if (!list.length) return;
  const item = new Map(state.items.flatMap((i) => i.files.map((f) => [f, i])));
  const photos = new Set(list.map((p) => item.get(p.path) ?? p.path)).size;
  const skipped = plan.files.filter((p) => !writes(p)).map((p) => [p.path, [...new Set(reasons(p))].join(", ")]).filter((x) => x[1]);
  const describe = (p) => {
    if (p.point.state === "set") return h("span.add", {}, p.point.from ? t("newPointFrom", { point: place(p.point.to), from: place(p.point.from) }) : t("newPoint", { point: place(p.point.to) }));
    if (p.point.state === "remove") return h("span.gone", {}, t("pointRemoved", { from: place(p.point.from) }));
    return h("span.dim", {}, reasons(p).join(", "));
  };
  const keywordChange = (p) => {
    if (!changesKeywords(p)) return "";
    const has = (list, k) => list.some((x) => lower(x) === lower(k));
    const added = p.keywords.to.filter((k) => !has(p.keywords.from, k)), gone = p.keywords.from.filter((k) => !has(p.keywords.to, k));
    return h("span", { title: p.keywords.to.map(keyText).join("\n") }, added.length ? h("span.add", {}, "+ " + added.map(keyText).join(", ")) : "", added.length && gone.length ? " " : "",
      gone.length ? h("span.gone", {}, "− " + gone.map(keyText).join(", ")) : "");
  };
  const rows = h("div.list", { tabIndex: 0 });
  let shown = 0;
  const more = () => {
    rows.append(...list.slice(shown, shown + 200).map((p) => h("div.item", { title: p.path }, h("span", {}, baseName(p.sidecar ?? p.path)),
      h("span.add", {}, p.zone.state === "add" ? t("newZone", { offset: p.zone.offset }) : p.zone.state === "fix" ? fixText(p.zone) : ""), describe(p), keywordChange(p))));
    shown += 200;
  };
  rows.addEventListener("scroll", () => shown < list.length && rows.scrollTop + rows.clientHeight > rows.scrollHeight - 600 && more());
  more();
  cover(
    h("div.review", {},
      h("div.row", {}, h("h1", {}, t("reviewTitle")), h("div.gap"),
        chosen > 0 && chosen < every && segment([[false, t("reviewAll", { n: num(every) })], [true, t("reviewSelected", { n: num(chosen) })]], only, review, t("reviewTitle"))),
      h("p.dim", {}, t("backupNote") + (list.some((p) => p.sidecar) ? " " + t("rawNote") : "")),
      state.addZones && state.hints.length ? h("div.box", {}, state.hints.map((x) => h("div", {}, state.folders.length > 1 && h("b", {}, baseName(x.folder) + ": "), hintText(x)))) : "",
      issuesBox(t("leftOut", { n: skipped.length }), skipped, false) ?? "",
      rows),
    h("div.foot", {}, h("p"), h("div.actions", {},
      h("button.btn", { onclick: () => cover() }, t("back")),
      h("button.btn.primary", { title: t("filesN", { n: num(list.length) }), onclick: save }, t("saveN", { n: photos })))));
}

function busy(phase) {
  state.busy = { phase };
  cover(h("div.center", {}, h("h1", {}, t("ph_" + phase)), h("div.percent", { id: "percent" }, "0\u00a0%"), h("div.bar", { id: "bar" }, h("i")), h("div.facts", { id: "count" })),
    h("div.foot", {}, h("p"), h("div.actions", {}, (phase === "save" || phase === "move") && h("button.btn", { onclick: (e) => { e.target.disabled = true; e.target.textContent = t("stopping"); invoke("cancel"); } }, t("stop")))));
}

function progress(p) {
  if (p.phase === "save" || p.phase === "undo" || p.phase === "move") {
    if (!state.busy || !$("percent")) return;
    const part = p.total ? p.done / p.total : 0;
    $("percent").textContent = Math.floor(part * 100) + "\u00a0%";
    $("bar").firstChild.style.width = part * 100 + "%";
    $("count").textContent = t(p.phase === "move" ? "photosOf" : "filesOf", { done: num(p.done), total: num(p.total) });
  } else if (p.phase === "library") {
    if (lib.scanning) libStatus.textContent = t("reading", { done: num(p.done), total: num(p.total) });
    else if ($("phone")) $("phone").textContent = t("reading", { done: num(p.done), total: num(p.total) });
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
  settle(() => r.saved.forEach((f) => { state.positions.delete(f); state.origin.delete(f); state.fixes.delete(f); state.keywords.delete(f); }));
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
  result(kind, title, text, [["files", r.saved.length], r.fixed && ["fixed", r.fixed], ["zones", r.zones], ["points", r.positions], r.keywords && ["keywords", r.keywords]].filter(Boolean), r.issues, r.backup && h("button.btn", { onclick: () => undo(r.backup) }, t("undoSave")));
  open(state.folder, true);
}

async function undo(id) {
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

async function openSettings() {
  // Not under a review or a save: they rely on the plan and the backups as they are.
  if (state.busy || (!$("cover").hidden && !inLibrary())) return;
  const version = h("span.dim");
  const saves = h("div");
  const body = h("div");
  const check = async () => { const v = await invoke("exiftool_version"); version.textContent = v ? t("s_version", { v }) : t("s_notFound"); };
  let replanned = false, reread = false;
  const set = async (c) => { await change(c); replanned = true; draw(); };
  async function drawBackups() {
    const list = await invoke("backups");
    saves.replaceChildren(h("div", {}, list.length ? t("s_backups_some", { n: list.length, size: size(list.reduce((a, s) => a + s.bytes, 0)), when: ago(list[0].time) }) : t("s_backups_none")),
      list.length ? h("div.row", { style: "margin-top:8px" },
        h("button.btn.small", { onclick: () => { document.querySelector("dialog").close(); undo(list[0].id); } }, t("s_undoLast")),
        h("button.btn.small", { onclick: async () => { if (await ask(t("clearQ"), t("clearText"), t("s_clear"), t("cancel"), true)) { await invoke("clear_backups").catch(failed); drawBackups(); } } }, t("s_clear"))) : "");
  }
  const line = (key, content, hint) => h("div.set", {}, h("b", {}, t("s_" + key)), h("div", {}, content, hint && h("p.hint", {}, t(hint))));
  const title = h("h2"), close = h("button.btn", { autofocus: true, onclick: () => close.closest("dialog").close() });
  let advanced = false;
  function draw() {
    const s = settings;
    title.textContent = t("settings");
    close.textContent = t("close");
    body.replaceChildren(
      line("language", segment([["cs", "Čeština"], ["en", "English"]], getLang(), async (l) => { setLang(l); await change({ language: l }); render(); draw(); drawBackups(); check(); }, t("s_language"))),
      line("theme", segment([[false, t("themeLight")], [true, t("themeDark")]], s.dark, async (d) => { await change({ dark: d }); theme(); draw(); }, t("s_theme"))),
      line("default", zonePicker(s.defaultZone, (z) => set({ defaultZone: z })), "s_default_hint"),
      line("map", segment(["osm", "topo"].map((v) => [v, t("m_" + v)]), s.map, async (v) => { await set({ map: v }); setTiles(); }, t("s_map"))),
      line("keywords", keywordLibrary(), "s_kw_hint"),
      line("backups", saves),
      // Rarely needed: the usual values fit most cameras.
      h("details.advanced", { open: advanced, ontoggle: (e) => (advanced = e.target.open) }, h("summary", {}, t("s_advanced")),
        line("twice", segment(["skip", "summer", "winter"].map((v) => [v, t("tw_" + v)]), s.twice, (v) => set({ twice: v }), t("s_twice")), "s_twice_hint"),
        line("video", segment(["utc", "local"].map((v) => [v, t("vi_" + v)]), s.video, (v) => set({ video: v }), t("s_video")), "s_video_hint"),
        line("time", h("label.check", {}, h("input", { type: "checkbox", checked: s.keepTime, onchange: (e) => change({ keepTime: e.target.checked }) }), h("span", {}, t("s_time_check")))),
        line("exiftool", h("div.row", {}, version,
          h("button.btn.small", { onclick: async () => { const p = await invoke("pick_file"); if (p) { await change({ exiftool: p }); reread = true; draw(); check(); } } }, t("s_choose")),
          s.exiftool !== "exiftool" && h("button.btn.small", { onclick: async () => { await change({ exiftool: "exiftool" }); reread = true; draw(); check(); } }, t("s_auto"))))));
  }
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
  await dialog(".big", title, body, (d) => h("div.actions", {}, close));
  if (reread) reload();
  else if (replanned) replan();
}

/* ---------- help and the first start ---------- */

const KEYS = [["Ctrl+S", "k_save"], ["Ctrl+Z · Ctrl+Y", "k_undo"], ["Ctrl+A · Esc", "k_select"], ["Ctrl / Shift + click", "k_more"], ["←  →  ↑  ↓", "k_move"],
  ["Space", "k_large"], ["Ctrl+C · Ctrl+V", "k_copy"], ["Ctrl+K", "k_kw"], ["Ctrl+Shift+C · V", "k_kwCopy"], ["Del", "k_remove"], ["Alt+1 … 9", "k_spot"], ["+ · − · Ctrl+wheel", "k_size"], ["Alt+← →", "k_tabs"], ["F5", "k_reload"], ["F1", "k_keys"]];
function showKeys() {
  if (document.querySelector("dialog") || tour.on) return;
  dialog(".keys", h("h2", {}, t("help")),
    (d) => h("div.tour-offer", {}, h("div", {}, h("b", {}, t("tourTitle")), h("p.dim", {}, t("tourText"))),
      h("button.btn.primary", { id: "tour-start", autofocus: true, onclick: () => { d.close(); startTour(); } }, t("tourStart"))),
    h("h3", {}, t("keys")),
    h("dl.details", {}, KEYS.flatMap(([k, what]) => [h("dt", {}, h("kbd", {}, k.replace("Space", t("space")))), h("dd", {}, t(what))])),
    (d) => h("div.actions", {}, h("button.btn", { onclick: () => d.close() }, t("close"))));
}

/* ---------- the guided tour ---------- */

/** Bubbles that point at the parts of the window one after another. A step whose part is not shown is left out. */
const TOUR = [
  { id: "welcome" },
  { id: "folders", at: () => side.querySelector(".tree") },
  { id: "tabs", at: () => $("tabs").querySelector(".tabs") },
  { id: "photos", at: () => $("main").querySelector(".grid"), folder: true, tab: "view" },
  { id: "filters", at: () => $("chips"), folder: true, tab: "view" },
  { id: "details", at: () => detailPart, folder: true, tab: "view" },
  { id: "keywords", at: () => kwPart, folder: true, tab: "view" },
  { id: "zone", at: () => zonePart, folder: true, tab: "time" },
  { id: "fix", at: () => zonePart.querySelector(".tool"), folder: true, tab: "time" },
  { id: "phone", at: () => phonePart.querySelector(".tool"), folder: true, tab: "place" },
  { id: "place", at: () => placePart, folder: true, tab: "place" },
  { id: "library", at: () => $("tabs").querySelector("[data-tab=map]") },
  { id: "save", at: () => $("tabs").querySelector(".save"), folder: true },
  { id: "first", at: () => $("main").querySelector(".welcome .btn.primary"), folder: false },
  { id: "help", at: () => side.querySelector(".brand .icon") },
];
const tour = { on: false, steps: [], at: 0, timer: 0, back: "view" };

function startTour() {
  if (tour.on) return;
  const shown = (el) => el?.isConnected && el.getClientRects().length > 0;
  tour.back = inLibrary() ? "map" : mode;
  if (inLibrary()) setTab(mode);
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
  } else if (await leave()) invoke("quit");
});
listen("tauri://drag-drop", (e) => e.payload.paths?.[0] && open(e.payload.paths[0]));
addEventListener("contextmenu", (e) => e.target.matches("input") || e.preventDefault());

({ settings, zones, places } = await invoke("start"));
setLang(settings.language || (navigator.language.startsWith("cs") ? "cs" : "en"));
theme();
mode = MODES.includes(settings.mode) ? settings.mode : "view";
document.body.dataset.mode = mode;
sizes();
startSplit();
startMap();
render();
if (!settings.homeAsked) await askHome();
if (settings.folder) await open(settings.folder).catch(() => {});
// Once, by itself; then from Help.
if (!settings.tourShown && !document.querySelector("dialog")) {
  change({ tourShown: true });
  startTour();
}
