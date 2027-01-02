// Drives the real application window.
// Usage: node e2e/run.mjs <path to the executable>
import fs from "node:fs";
import http from "node:http";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";

const [app] = process.argv.slice(2);
const dir = fs.mkdtempSync(path.join(os.tmpdir(), "phototools-e2e-"));
const shots = path.resolve("e2e/screenshots");
fs.rmSync(shots, { recursive: true, force: true });
fs.mkdirSync(shots, { recursive: true });

// The program used to prepare and check photos. EXIFTOOL is also handed to the application.
const exiftool = process.env.E2E_EXIFTOOL ? path.resolve(process.env.E2E_EXIFTOOL) : process.env.EXIFTOOL ?? "exiftool";
const data = path.resolve("core/tests/data");
const trip = path.join(dir, "Photos", "Indie 2026"), phone = path.join(dir, "Phone");
fs.mkdirSync(trip, { recursive: true });
fs.mkdirSync(phone);
const put = (from, folder, name, ...tags) => {
  const to = path.join(folder, name);
  fs.copyFileSync(path.join(data, from), to);
  if (tags.length) {
    // Through a file of arguments: Windows would hand letters outside its code page over as "?".
    const args = path.join(dir, "args.txt");
    fs.writeFileSync(args, ["-q", "-overwrite_original", ...tags].join("\n") + "\n");
    const r = spawnSync(exiftool, ["-@", args, to], { encoding: "utf8" });
    if (r.status) throw Error(`exiftool: ${r.error ?? r.stderr}`);
  }
};
const at = (n) => `-DateTimeOriginal=2026:07:15 12:${String(n).padStart(2, "0")}:00`;
for (let i = 0; i < 12; i++) put("thumb.jpg", trip, `DSC_${100 + i}.jpg`, at(i), "-Make=OLYMPUS", "-Model=E-M1MarkII", "-ExposureTime=1/250", "-FNumber=4", "-ISO=200");
put("thumb.jpg", trip, "DSC_112.jpg", at(50), "-OffsetTimeOriginal=+05:30");
put("tiny.orf", trip, "DSC_100.ORF");
put("tiny.mp4", trip, "film.mp4");
put("thumb.jpg", trip, "scan & <b>.jpg".replace(/[<>]/g, process.platform === "win32" ? "" : "$&"));
put("thumb.jpg", phone, "IMG_1.jpg", at(4), "-OffsetTimeOriginal=+05:30", "-GPSLatitude=28.6129", "-GPSLatitudeRef=N", "-GPSLongitude=77.2295", "-GPSLongitudeRef=E");
put("thumb.jpg", phone, "IMG_0.jpg", "-DateTimeOriginal=2025:05:01 10:00:00", "-OffsetTimeOriginal=+02:00", "-GPSLatitude=41.8902", "-GPSLatitudeRef=N", "-GPSLongitude=12.4922", "-GPSLongitudeRef=E");
const mixed = path.join(dir, "Photos", "Prague");
fs.mkdirSync(mixed);
put("thumb.jpg", mixed, "january.jpg", "-DateTimeOriginal=2026:01:15 12:00:00");
put("thumb.jpg", mixed, "july.jpg", at(0));
put("thumb.jpg", mixed, "placed.jpg", at(1), "-GPSLatitude=50.0875", "-GPSLatitudeRef=N", "-GPSLongitude=14.4214", "-GPSLongitudeRef=E");
// A camera that stayed at home while the phone followed the place.
const wrong = path.join(dir, "Photos", "Delhi export");
fs.mkdirSync(wrong);
for (const [i, name] of ["one.jpg", "two.jpg"].entries()) put("thumb.jpg", wrong, name, `-DateTimeOriginal=2026:07:15 08:3${i}:00`, "-OffsetTimeOriginal=+02:00", "-Make=OLYMPUS", "-Model=E-M1MarkII");
put("thumb.jpg", wrong, "IMG_2.jpg", "-DateTimeOriginal=2026:07:15 12:00:30", "-OffsetTimeOriginal=+05:30", "-Make=Apple", "-Model=iPhone 15", "-GPSLatitude=28.6129", "-GPSLatitudeRef=N", "-GPSLongitude=77.2295", "-GPSLongitudeRef=E");
// Keywords as Lightroom Classic writes them.
const birds = path.join(dir, "Birds");
fs.mkdirSync(birds);
put("thumb.jpg", birds, "kos.jpg", at(0), "-OffsetTimeOriginal=+02:00", "-XMP-dc:Subject=Zvířata", "-XMP-dc:Subject=Ptáci", "-XMP-dc:Subject=Kos", "-XMP-dc:Subject=Praha", "-XMP-lr:HierarchicalSubject=Zvířata|Ptáci|Kos", "-XMP-lr:HierarchicalSubject=Praha");
put("thumb.jpg", birds, "sykora.jpg", at(1), "-OffsetTimeOriginal=+02:00");
// Photos to move to another folder; a photo of the same name is there already.
const moving = path.join(dir, "Sort");
fs.mkdirSync(moving);
put("thumb.jpg", moving, "x.jpg", at(0));
put("tiny.orf", moving, "x.ORF");
put("thumb.jpg", moving, "y.jpg", at(1));
put("thumb.jpg", moving, "z.jpg", at(2));
// Photos to rate, flag, delete and rename, in a folder that is renamed and deleted in the end.
const cull = path.join(dir, "Cull");
fs.mkdirSync(cull);
// Lightroom Classic writes pick 0 into photos without a flag.
put("thumb.jpg", cull, "a.jpg", at(0), "-XMP-xmpDM:Pick=0");
put("thumb.jpg", cull, "b.jpg", at(1), "-XMP-xmp:Rating=0", "-XMP-xmpDM:Pick=0");
put("thumb.jpg", cull, "c.jpg", at(2));
put("tiny.orf", cull, "c.ORF");
// An archive of years and months, with one month too large to be drawn at once.
const archive = path.join(dir, "Archive"), july = path.join(archive, "2019", "2019-07"), august = path.join(archive, "2019", "2019-08"), y2020 = path.join(archive, "2020", "2020-01");
for (const d of [july, august, y2020]) fs.mkdirSync(d, { recursive: true });
put("thumb.jpg", july, "base.jpg", "-DateTimeOriginal=2019:07:10 09:00:00", "-OffsetTimeOriginal=+02:00");
for (let i = 0; i < 450; i++) fs.copyFileSync(path.join(july, "base.jpg"), path.join(july, `IMG_${String(i).padStart(4, "0")}.jpg`));
fs.rmSync(path.join(july, "base.jpg"));
put("thumb.jpg", july, "IMG_9999.jpg", "-DateTimeOriginal=2019:07:11 09:00:00", "-OffsetTimeOriginal=+02:00", "-GPSLatitude=50.08", "-GPSLatitudeRef=N", "-GPSLongitude=14.42", "-GPSLongitudeRef=E");
for (const name of ["a.jpg", "b.jpg"]) put("thumb.jpg", august, name, "-DateTimeOriginal=2019:08:01 09:00:00", "-OffsetTimeOriginal=+02:00", "-GPSLatitude=50.08", "-GPSLatitudeRef=N", "-GPSLongitude=14.42", "-GPSLongitudeRef=E");
for (const name of ["hory1.jpg", "hory2.jpg"]) put("thumb.jpg", y2020, name, "-DateTimeOriginal=2020:01:05 10:00:00", "-XMP-dc:Subject=Hory", "-XMP-lr:HierarchicalSubject=Hory");
put("thumb.jpg", y2020, "plain.jpg", "-DateTimeOriginal=2020:01:05 11:00:00");
// Videos from a camera and from an iPhone (HEVC in HDR).
const films = path.join(dir, "Films");
fs.mkdirSync(films);
put("tiny.mp4", films, "camera.mp4");
put("hevc.mov", films, "IMG_0001.MOV");
const snapshot = (d) => Object.fromEntries(fs.readdirSync(d).sort().map((f) => [f, fs.readFileSync(path.join(d, f)).toString("base64")]));
const before = JSON.stringify(snapshot(trip));

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
// GitHub as the app sees it: which release is the latest.
let latestTag = "v99.0.0";
const github = http.createServer((q, r) => {
  r.setHeader("Content-Type", "application/json");
  r.end(JSON.stringify({ tag_name: latestTag, html_url: `https://github.com/Ma1984/phototools/releases/tag/${latestTag}`, draft: false, prerelease: false }));
});
await new Promise((ok) => github.listen(0, "127.0.0.1", ok));
const env = { ...process.env, PHOTOTOOLS_DIR: path.join(dir, "config"), PHOTOTOOLS_UPDATE_URL: `http://127.0.0.1:${github.address().port}/latest` };
const win = process.platform === "win32";

// Linux: WebDriver through tauri-driver.
async function webdriver() {
  const child = spawn("tauri-driver", [], { env, stdio: "inherit" });
  const call = async (method, url, body) => {
    const r = await fetch("http://127.0.0.1:4444" + url, { method, body: body && JSON.stringify(body), signal: AbortSignal.timeout(60000) });
    const { value } = await r.json();
    if (value?.error) throw Error(JSON.stringify(value).slice(0, 500));
    return value;
  };
  let id;
  for (let i = 0; !id; i++) {
    await sleep(1000);
    try {
      id = (await call("POST", "/session", { capabilities: { alwaysMatch: { "tauri:options": { application: path.resolve(app) } } } })).sessionId;
    } catch (e) {
      if (i > 8) throw e;
    }
  }
  return {
    run: (script, args) => call("POST", `/session/${id}/execute/sync`, { script, args }),
    png: () => call("GET", `/session/${id}/screenshot`),
    close: async () => {
      await call("DELETE", `/session/${id}`).catch(() => {});
      child.kill();
    },
  };
}

// Windows: the DevTools protocol of WebView2.
async function devtools() {
  const port = 9333;
  const child = spawn(path.resolve(app), [], {
    env: { ...env, PHOTOTOOLS_BROWSER_ARGS: `--remote-debugging-port=${port}`, WEBVIEW2_USER_DATA_FOLDER: path.join(dir, "webview") },
    stdio: "inherit",
  });
  let page;
  for (let i = 0; !page; i++) {
    await sleep(1000);
    page = await fetch(`http://127.0.0.1:${port}/json`, { signal: AbortSignal.timeout(3000) })
      .then((r) => r.json()).then((l) => l.find((t) => t.type === "page"), () => null);
    if (!page && i > 30) throw Error("WebView2 does not answer");
  }
  const socket = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((ok, no) => { socket.onopen = ok; socket.onerror = () => no(Error("cannot connect")); });
  const waiting = new Map();
  let last = 0;
  socket.onmessage = ({ data }) => {
    const m = JSON.parse(data);
    waiting.get(m.id)?.(m);
    waiting.delete(m.id);
  };
  const call = (method, params) => new Promise((ok, no) => {
    const id = ++last;
    const timer = setTimeout(() => no(Error(method + " timed out")), 60000);
    waiting.set(id, (m) => { clearTimeout(timer); m.error ? no(Error(m.error.message)) : ok(m.result); });
    socket.send(JSON.stringify({ id, method, params }));
  });
  return {
    run: async (script, args) => {
      const r = await call("Runtime.evaluate", {
        expression: `(function () { ${script} }).apply(null, ${JSON.stringify(args)})`, returnByValue: true, awaitPromise: true,
      });
      if (r.exceptionDetails) throw Error(JSON.stringify(r.exceptionDetails).slice(0, 500));
      return r.result.value;
    },
    png: async () => (await call("Page.captureScreenshot", { format: "png" })).data,
    close: async () => {
      socket.close();
      spawnSync("taskkill", ["/pid", String(child.pid), "/t", "/f"]);
    },
  };
}

let page;
const js = (script, ...args) => page.run(script, args);
// Results are left in the page and picked up later; both protocols can do that.
async function command(name, args = {}) {
  await js("window.__r = null; window.__TAURI__.core.invoke(arguments[0], arguments[1]).then((ok) => (window.__r = { ok }), (err) => (window.__r = { err }))", name, args);
  for (;; await sleep(20)) {
    const r = await js("return window.__r");
    if (r) return r;
  }
}
const text = () => js("return document.body?.innerText ?? ''");
let n = 0;
async function shot(name) {
  await sleep(300);
  fs.writeFileSync(path.join(shots, `${String(++n).padStart(2, "0")}-${name}.png`), Buffer.from(await page.png(), "base64"));
}
async function until(what, ms = 30000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(50)) if ((await text()).includes(what)) return;
  throw Error(`"${what}" did not appear:\n${await text()}`);
}
/** Puts on a filter in the filter panel on the left: a value to click, or a select of a range. */
async function filterBy(k, v) {
  const ok = await js(`const g = document.querySelector('.fp [data-group=${k}].closed'); if (g) g.querySelector('.fp-head').click();
    const b = document.querySelector('.fp [data-filter=${k}][data-value="${v}"]'); if (b) { if (b.getAttribute('aria-pressed') !== 'true') b.click(); return true; }
    const s = document.querySelector('.fp select[data-filter=${k}]'); if (!s) return false; s.value = '${v}'; s.dispatchEvent(new Event('change')); return true;`);
  if (!ok) throw Error(`no filter ${k}=${v}:\n${await text()}`);
}
const sortBy = (k) => js(`const s = document.querySelector('.sort select'); s.value = '${k}'; s.dispatchEvent(new Event('change'))`);
async function click(label) {
  let done = false;
  for (let i = 0; i < 30 && !done; i++) if (!(done = await js("const b = [...document.querySelectorAll('button')].filter((b) => b.innerText.trim() === arguments[0]).pop(); if (!b || b.disabled) return false; b.click(); return true", label))) await sleep(100);
  if (!done) throw Error(`cannot click "${label}":\n${await text()}`);
}
async function clickStart(prefix) {
  for (const end = Date.now() + 15000; ; await sleep(100)) {
    const done = await js("const b = [...document.querySelectorAll('button')].find((b) => b.innerText.trim().startsWith(arguments[0]) && !b.disabled); b?.click(); return !!b", prefix);
    if (done) return;
    if (Date.now() > end) throw Error(`no button "${prefix}…":\n${await text()}`);
  }
}
function check(ok, what) {
  console.log((ok ? "ok    " : "FAIL  ") + what);
  if (!ok) process.exitCode = 1;
}

// There are no tabs: the photos are one screen, the archive check is a page behind a button next to help and settings.
const tab = async (name) => { await js("const b = document.querySelector('.check-btn'); if ((b.getAttribute('aria-pressed') === 'true') !== (arguments[0] === 'overview')) b.click()", name); await sleep(150); };
const count = (selector) => js("return document.querySelectorAll(arguments[0]).length", selector);
// The chips of the old tabs are values of the filter panel now: what is missing, and flags.
const CHIPS = { "No time zone": "missing=zone", "Bez pásma": "missing=zone", "No position": "missing=point", "Bez polohy": "missing=point", Picked: "flag=picked", "Označené": "flag=picked", Rejected: "flag=rejected", "Zamítnuté": "flag=rejected" };
/** The count next to a value, "0" where the panel does not offer it; "All" is all photos, "Will change" what waits for a save. */
const chip = (label) => js(`const l = arguments[0], c = arguments[1][l];
  if (l === "All" || l === "Vše") return document.querySelector('.status-bar .sb-count').innerText.replace(/\\D*(\\d[\\d\\s,.\\u00a0]*).*/, "$1").replace(/\\D/g, "");
  if (l === "Will change" || l === "Změní se") return String(document.querySelectorAll('.photo span.add').length);
  const [k, v] = c.split("="), b = document.querySelector('.fp-val[data-filter=' + k + '][data-value=' + v + ']');
  return b ? b.querySelector('.fp-n').innerText.replace(/\\D/g, "") : "0"`, label, CHIPS);
/** Switches a value of the panel on, or with "All" takes the filters of what is missing and flags away. */
const chipClick = (label) => js(`const l = arguments[0], c = arguments[1][l];
  if (l === "All" || l === "Vše") return [...document.querySelectorAll('.fp-val.on')].filter((b) => ['missing', 'flag'].includes(b.dataset.filter)).forEach((b) => b.click());
  const [k, v] = c.split("="); document.querySelector('.fp-val[data-filter=' + k + '][data-value=' + v + ']').click()`, label, CHIPS);
async function press(selector, props = {}) {
  await js(`const e = document.querySelector(arguments[0]), r = e.getBoundingClientRect();
    const p = { bubbles: true, button: 0, clientX: r.x + r.width / 2, clientY: r.y + r.height / 2, ...arguments[1] };
    e.dispatchEvent(new PointerEvent("pointerdown", p)); window.dispatchEvent(new PointerEvent("pointerup", p));`, selector, props);
}
const expect = async (what, get, want, ms = 15000) => {
  let got;
  for (const end = Date.now() + ms; Date.now() < end; await sleep(100)) if (JSON.stringify((got = await get())) === JSON.stringify(want)) return check(true, what);
  check(false, `${what}: ${JSON.stringify(got)} instead of ${JSON.stringify(want)}`);
};
const key = (k, props = {}) => js("(document.querySelector('dialog') ?? document.activeElement ?? document.body).dispatchEvent(new KeyboardEvent('keydown', { key: arguments[0], bubbles: true, cancelable: true, ...arguments[1] }))", k, props);
const look = (selector, what) => js("const i = document.querySelector(arguments[0]); i.focus(); i.value = arguments[1]; i.dispatchEvent(new Event('input'))", selector, what);
const names = () => js("return [...document.querySelectorAll('.photo .name')].map((e) => e.innerText)");
// The first photo whose name starts like this.
// The grid can still be drawn again just after a change, so the photo is looked for a few times.
async function mark(name) {
  for (const end = Date.now() + 10000; ; await sleep(100)) {
    const found = await js("document.querySelectorAll('.marked').forEach((e) => e.classList.remove('marked')); const p = [...document.querySelectorAll('.photo')].find((p) => p.querySelector('.name').textContent.startsWith(arguments[0])); p?.classList.add('marked'); return !!p", name);
    if (found) return;
    if (Date.now() > end) throw Error(`no photo ${name}: ${JSON.stringify(await names())}`);
  }
}

try {
  page = await (win ? devtools() : webdriver());
  await until("Shotcase");
  // The first start asks for home once.
  for (const end = Date.now() + 30000; !(await count("dialog.home")) && Date.now() < end; ) await sleep(100);
  check((await count("dialog.home")) === 1, "the first start asks where home is");
  await js("document.querySelector('dialog.home .btn.primary').click()");
  await expect("and remembers it was asked", async () => (await command("set_settings", { change: {} })).ok?.homeAsked, true);
  // Then once who takes the photos: the name becomes the copyright in the settings, never in photos by itself.
  for (const end = Date.now() + 15000; !(await count("dialog.author")) && Date.now() < end; ) await sleep(100);
  check((await count("dialog.author")) === 1, "the first start asks who takes the photos");
  await js("const i = document.querySelector('#author-name'); i.value = 'Jana Nováková'; i.dispatchEvent(new Event('input')); document.querySelector('dialog.author .btn.primary').click()");
  await expect("the name becomes the copyright with its sign", async () => { const s = (await command("set_settings", { change: {} })).ok; return [s?.authorAsked, s?.copyright]; }, [true, "© Jana Nováková"]);
  // The tests below start without a copyright of one's own.
  await command("set_settings", { change: { copyright: "" } });
  for (const end = Date.now() + 15000; !(await count(".tour")) && Date.now() < end; ) await sleep(100);
  check((await count(".tour")) === 1, "the tour starts by itself the first time");
  await key("Escape");
  await expect("and only once", async () => (await command("set_settings", { change: {} })).ok?.tourShown, true);
  // The tests count with the zone of Prague, whatever the zone of this computer.
  await command("set_settings", { change: { defaultZone: "Europe/Prague" } });
  const settings = async () => {
    for (const end = Date.now() + 15000; Date.now() < end; await sleep(100)) if (await js("const b = [...document.querySelectorAll('.brand .icon')].pop(); b?.click(); return !!b")) return;
    throw Error("no settings button");
  };
  // Settings come in sections, as in other photo programs.
  await settings();
  await click("English");
  await click("Light");
  await until("Saving and time");
  check((await count("dialog .set-section")) === 7, "seven sections of settings");
  await until("version ");
  await click("Close");
  await until("Every photo with its time zone");
  // A newer version is pointed at quietly, under the name of the app.
  await expect("a newer version is pointed at", () => js("return document.querySelector('.update')?.innerText.trim()"), "New version 99.0.0", 20000);
  await shot("update");
  await js("document.querySelector('.update .x').click()");
  await expect("it can be hidden until the next version", async () => [await count(".update"), (await command("set_settings", { change: {} })).ok?.skipVersion], [0, "99.0.0"]);
  latestTag = "v" + (await command("start")).ok.version;
  await settings();
  await js("document.querySelector('#update-check').click()");
  await until("This is the latest version.");
  check((await count(".update")) === 0, "the latest version needs no notice");
  await click("Close");
  await shot("welcome");
  check(await count(".fav-hint") === 1, "without favorite folders the tree says how to add one");
  await key("F1");
  await until("Keyboard shortcuts");
  check((await count("dialog.keys dt")) >= 10, "F1 lists the keyboard shortcuts");
  await shot("keys");
  check((await text()).includes("Start the tour"), "help offers the tour");
  await js("document.querySelector('#tour-start').click()");
  await until("Welcome to Shotcase");
  check((await count("dialog[open]")) === 0, "the tour replaces the help");
  const tourSteps = async () => { const ids = []; for (let i = 0; i < 20 && (await count(".tour")); i++) { ids.push(await js("return document.querySelector('.tour-bubble').dataset.step")); await key("ArrowRight"); await sleep(50); } return ids; };
  await key("ArrowRight");
  await expect("the tour points at the folders", () => js("return document.querySelector('.tour-bubble').dataset.step"), "folders");
  check(!(await js("return document.querySelector('.tour-spot').hidden")), "the part it explains is lit");
  await shot("tour-folders");
  await key("ArrowLeft");
  await expect("and goes back", () => js("return document.querySelector('.tour-bubble').dataset.step"), "welcome");
  await expect("without a folder the tour asks to open one", tourSteps, ["welcome", "folders", "check", "first", "help"]);
  check((await count(".tour")) === 0, "the last step ends the tour");
  await until("Every photo with its time zone");
  // Reporting a problem: a form that opens a GitHub issue in the browser, without names of files.
  for (let i = 0; i < 20 && !(await count("#report-problem")); i++) { await key("F1"); await sleep(150); }
  await js("document.querySelector('#report-problem').click()");
  await until("Add technical details");
  check((await count("dialog.report")) === 1, "help opens the form to report a problem");
  const tech = await js("return document.querySelector('.rp-tech').value");
  check(tech.includes("ExifTool") && tech.includes("Shotcase "), "the report says which versions run");
  await shot("report");
  await js("document.querySelector('#rp-send').click()");
  await until("Write what is wrong in one line.");
  check((await count("dialog.report")) === 1, "a report needs a title");
  await key("Escape");
  const info = (await command("report_info", { log: ["12:00:00 save_failed: C:\\Users\\jana\\Pictures\\IMG_1.JPG: locked", "read /home/jana/Fotky/a.orf failed"] })).ok;
  check(JSON.stringify(info.log) === JSON.stringify(["12:00:00 save_failed: <path>: locked", "read <path> failed"]), "names of photos and folders stay out of the report");
  check((await command("crashed")).ok === false, "no crash is reported after a clean start");
  check((await command("prune_backups")).ok?.sets === 0, "backups can be pruned");

  if (process.env.EXIFTOOL) await command("set_settings", { change: { exiftool } });
  await command("open_folder", { path: trip, subfolders: false });
  await command("set_settings", { change: { favorites: [trip], mode: "time" } });
  await js("location.reload()");
  await until("Fix folder…");
  await expect("a page left in an old tab opens the photos", async () => [await js("return document.querySelector('.check-btn').getAttribute('aria-pressed')"), await count(".photo") > 0], ["false", true]);
  await expect("photos with a date and without a zone are found", () => chip("No time zone"), "13");
  await expect("a raw file and its JPEG are one photo", () => count(".photo"), 15);
  // Thumbnails load when they come into view, so every photo is scrolled to. A video needs a decoder of the system.
  const missing = () => js(`const all = [...document.querySelectorAll('.photo')];
    const name = (p) => p.querySelector('.name').innerText;
    const bad = all.filter((p) => !(p.querySelector('img')?.naturalWidth > 0) && name(p) !== 'film.mp4');
    bad[0]?.scrollIntoView();
    return bad.map(name)`);
  console.log("      window", JSON.stringify(await js("return [innerWidth, innerHeight, devicePixelRatio, [...document.querySelectorAll('.photo img')].filter((i) => i.naturalWidth > 0).length]")));
  await expect("every photo gets its thumbnail", missing, []);
  await js("document.querySelector('.photo').scrollIntoView()");
  await shot("folder");
  check(!/cannot be read|\[object|undefined/.test(await text()), "every file can be read");

  // One screen: no tabs and no button to review, the fix of the folder next to the path.
  await expect("there are no tabs and no review button", () => js("return [document.querySelector('#tabs').checkVisibility(), document.querySelectorAll('.tab').length, !!document.querySelector('#fix-folder')]"), [false, 0, true]);
  const bar = () => js("return [document.querySelector('.status-bar .sb-count').innerText, [...document.querySelectorAll('.status-bar .sb-missing > *')].map((e) => (e.title || e.innerText).split(' · ')[0].trim())]");
  const [, missing0] = await bar();
  check(missing0.some((m) => /^\d+ without a position$/.test(m)), `the status line says what is missing (${missing0})`);
  await expect("the panel has the map and the keywords, not the folder", async () => [await count("#panel .map"), await count("#panel .keywords"), await count("#panel .folder-part")], [1, 1, 0]);
  await js("document.querySelector('.status-bar .sb-missing [data-missing=point]').click()");
  await expect("a click in the status line shows the photos without a position", async () => [await js("return [...document.querySelectorAll('.pill')].map((p) => p.innerText.trim())"), String(await count(".photo"))], [["Missing: Position"], missing0.find((m) => m.includes("position")).match(/\d+/)[0]]);
  await expect("the status line counts the shown photos", async () => (await bar())[0], await count(".photo") === 15 ? "15 photos" : `${await count(".photo")} of 15 photos`);
  await js("document.querySelector('.pill .x').click()");
  await expect("and its cross shows all again", () => count(".photo"), 15);
  await expect("photos show their exposure", () => js("return document.querySelector('.photo .state')?.innerText.includes('ISO 200')"), true);
  await expect("no chips above the photos", () => count("#chips .chip[aria-pressed]"), 0);
  await expect("filters offer what the photos lack and what tells them apart", () => js("return [...document.querySelectorAll('.fp .fp-head span')].map((s) => s.innerText)"), ["Missing", "Rating", "Type"]);
  await expect("missing are the position, the zone and the copyright", () => js("return [...document.querySelectorAll('.fp-val[data-filter=missing]')].map((b) => b.dataset.value)"), ["point", "zone", "rights"]);
  await filterBy("kind", "raw");
  await expect("a raw file and its JPEG count as raw", () => names(), ["DSC_100"]);
  await expect("a filter that is on is shown", () => js("return [...document.querySelectorAll('.pill')].map((p) => p.innerText.trim())"), ["Type: RAW"]);
  await shot("filters");
  await js("document.querySelector('.pill .x').click()");
  await expect("and its cross takes it away", () => count(".photo"), 15);
  await key("Escape");
  await look(".name-search", "dsc_11");
  await expect("a part of the file name finds photos", () => names(), ["DSC_110.jpg", "DSC_111.jpg", "DSC_112.jpg"]);
  await look(".name-search", "");
  await expect("an empty field shows all again", () => count(".photo"), 15);
  await filterBy("kind", "raw");
  await press(".photo");
  await expect("the view shows the EXIF of a photo", () => js("const d = [...document.querySelectorAll('.details dt')].map((d) => d.innerText); return ['Shutter', 'Aperture', 'ISO', 'Files'].every((k) => d.includes(k)) && !d.includes('Exposure')"), true);
  await shot("view");

  // As in Bridge: a large preview, parts that fold, lines of the metadata to pick, counts in the filter panel.
  await expect("the preview shows the selected photo", () => js("const i = document.querySelector('#panel .preview-box img'); return [document.querySelector('.preview-cap b')?.innerText, i?.naturalWidth > 0]"), ["DSC_100", true]);
  await expect("the filter panel counts every value", () => js("return [...document.querySelectorAll('.fp [data-filter=kind]')].map((b) => b.dataset.value + ' ' + b.querySelector('.fp-n').innerText)"), ["photo 14", "raw 1", "video 1"]);
  await js("document.querySelector('.preview-part h2').click()");
  await expect("a click on its title folds a part", async () => [await js("return document.querySelector('.preview-part').classList.contains('folded') && !document.querySelector('.preview-box').checkVisibility()"), (await command("set_settings", { change: {} })).ok?.closedParts], [true, ["p:preview"]]);
  await js("document.querySelector('.preview-part h2').click()");
  await expect("and opens it again", () => js("return document.querySelector('.preview-box').checkVisibility()"), true);
  await js("document.querySelector('#panel [data-fold=\"p:details\"] .title .icon').click()");
  await expect("its button lists the lines of the metadata", () => js("return [document.querySelectorAll('#panel [data-fold=\\'p:details\\'] .title .icon').length, [...document.querySelectorAll('.menu button')].map((b) => b.innerText.trim()).slice(0, 3)]"), [1, ["✓ Taken", "✓ Time zone", "✓ Position"]]);
  await js("[...document.querySelectorAll('.menu button')].find((b) => b.innerText.trim().endsWith('ISO')).click()");
  await expect("a line of the metadata can be hidden", async () => [await js("return [...document.querySelectorAll('.details dt')].map((d) => d.innerText).includes('ISO')"), (await command("set_settings", { change: {} })).ok?.hiddenDetails], [false, ["iso"]]);
  await command("set_settings", { change: { hiddenDetails: [] } });
  await js("document.querySelector('.pill .x').click()");

  // The path of the folder: parts that open, arrows that list subfolders.
  await expect("the path shows the folders above", () => js("return [...document.querySelectorAll('.crumbs .crumb')].slice(-1).map((b) => b.innerText).concat(document.querySelector('.crumbs h1').innerText)"), ["Photos", "Indie 2026"]);
  await js("[...document.querySelectorAll('.crumbs .crumb-arrow:not(.down)')].pop().click()");
  await expect("the arrow lists the folders next to it", () => js("return [...document.querySelectorAll('.menu button')].map((b) => b.innerText.trim())"), ["Delhi export", "✓ Indie 2026", "Prague"]);
  await key("Escape");

  // A list with columns, ordered by a click on a column; the order is remembered.
  await key("l");
  await expect("L shows the photos as a list", async () => [await count(".list-head"), await count(".lrow"), (await command("set_settings", { change: {} })).ok?.listView], [1, 15, true]);
  await shot("list");
  await js("document.querySelector('.list-head [data-col=name]').click()");
  await expect("a click on a column turns its order around", async () => [(await names())[0], (await command("set_settings", { change: {} })).ok?.sortDesc], ["scan & <b>.jpg".replace(/[<>]/g, process.platform === "win32" ? "" : "$&"), true]);
  await sortBy("size");
  await expect("the size orders from the largest", async () => { const s = (await command("set_settings", { change: {} })).ok; return [s?.sort, s?.sortDesc, (await names())[0]]; }, ["size", true, "DSC_100"]);
  await sortBy("name");
  await key("g");
  await expect("G brings the grid back, in the order by name", async () => [await count(".list-head"), (await names())[0]], [0, "DSC_100"]);
  await key("Escape");

  // The tour of an opened folder; the window under it does not react.
  await key("F1");
  await until("Start the tour");
  await js("document.querySelector('#tour-start').click()");
  await until("Welcome to Shotcase");
  await key("a", { ctrlKey: true });
  check((await count(".photo[aria-selected=true]")) === 0, "keys do not reach the window during the tour");
  for (let i = 0; i < 14 && (await js("return document.querySelector('.tour-bubble').dataset.step")) !== "keywords"; i++) await key("ArrowRight");
  await until("One keyword for 30 photos");
  await expect("the keywords are lit", () => js("const s = document.querySelector('.tour-spot').getBoundingClientRect(), k = document.querySelector('.part.keywords').getBoundingClientRect(); return s.left <= k.left && s.top <= k.top && s.right >= Math.min(k.right, innerWidth - 4) - 1"), true);
  await shot("tour-keywords");
  await key("Escape");
  check((await count(".tour")) === 0, "Esc ends the tour");
  await key("F1");
  await js("document.querySelector('#tour-start').click()");
  await expect("with a folder the tour shows every part", tourSteps, ["welcome", "folders", "photos", "filters", "preview", "layout", "details", "keywords", "time", "place", "status", "fixFolder", "check", "help"]);

  await expect("after the tour the photos are back", () => js("return document.querySelector('.check-btn').getAttribute('aria-pressed')"), "false");
  // Bigger thumbnails and a wider panel, remembered for the next start.
  const width = (selector) => js("return Math.round(document.querySelector(arguments[0]).getBoundingClientRect().width)", selector);
  const [panel0, photo0] = [await width("#panel"), await width(".photo")];
  await js("const i = document.querySelector('.size input'); i.value = 300; i.dispatchEvent(new Event('input'))");
  await js(`const s = document.querySelector('#split'), r = s.getBoundingClientRect(), y = r.y + 200;
    const at = (type, x) => s.dispatchEvent(new PointerEvent(type, { bubbles: true, button: 0, pointerId: 1, clientX: x, clientY: y }));
    at("pointerdown", r.x + 4); at("pointermove", r.x - 60); at("pointerup", r.x - 60);`);
  await expect("the panel gets wider by dragging its edge", async () => (await width("#panel")) - panel0, 64);
  check((await width(".photo")) > photo0 + 80, "thumbnails get bigger");
  await expect("the sizes are remembered", async () => { const s = (await command("set_settings", { change: {} })).ok; return [s.panelWidth, s.thumbSize]; }, [panel0 + 64, 300]);
  await shot("bigger");
  await js("document.querySelector('#split').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  await key("-");
  await expect("double click gives the usual width back, minus makes thumbnails smaller", async () => [await width("#panel"), await js("return document.querySelector('.size input').value")], [panel0, "276"]);
  await command("set_settings", { change: { thumbSize: 158 } });
  await js("const i = document.querySelector('.size input'); i.value = 158; i.dispatchEvent(new Event('input'))");

  // The zones of the folder are fixed in a screen of their own, which shows every change before saving.
  await js("document.querySelector('#fix-folder').click()");
  await until("What will change");
  await expect("fixing the folder hides folders and filters", () => js("return ['#side', '#panel'].map((s) => document.querySelector(s).checkVisibility())"), [false, false]);
  await expect("it starts with the missing zones, of the home zone", () => js("return [document.querySelector('.fix-opt.on').dataset.fix, document.querySelectorAll('.fix .item').length, [...document.querySelectorAll('.fix .item .add')].every((e) => /time zone \\+0[12]:00/.test(e.innerText))]"), ["zones", 14, true]);
  await js("const i = document.querySelector('.fix .pick input'); i.focus(); i.value = 'kolk'; i.dispatchEvent(new Event('input'))");
  await until("Asia/Kolkata");
  await shot("zones");
  await js("document.querySelector('.fix .pick .options button').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true }))");
  await until("Set for this folder");
  await expect("the zone of the folder is used for the photos", () => js("return [...document.querySelectorAll('.fix .item .add')].map((e) => e.innerText).filter((x) => x === 'time zone +05:30').length"), 14);
  await until("Save 13 photos");
  const folderZone = async () => (await command("set_settings", { change: {} })).ok?.zones?.[trip] ?? "";
  await click("Cancel");
  await expect("cancel leaves the photos as they were", async () => [await count("#cover:not([hidden])"), await count(".photo span.add")], [0, 0]);
  await expect("but the zone of the folder stays", folderZone, "Asia/Kolkata");

  // A position set by hand is written at once; Ctrl+Z writes back what the file had.
  const gps = (f) => spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", "-GPSLongitude", path.join(trip, f)], { encoding: "utf8" }).stdout.trim().split(/\s+/).filter(Boolean).map((x) => (+x).toFixed(4)).join(", ");
  const shown = () => js("return [...document.querySelectorAll('.details dt')].find((d) => d.innerText === 'Position')?.nextElementSibling?.innerText.trim()");
  await mark("DSC_107");
  await press(".marked");
  await until("E-M1MarkII");
  await js(`const c = document.querySelector('.map .leaflet-container'), r = c.getBoundingClientRect();
    c.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: r.x + 100, clientY: r.y + 100, button: 2 }))`);
  await until("Save this place as a favorite");
  check(gps("DSC_107.jpg") === "", "a right click alone does not move the photo");
  await click("Place 1 photo here");
  await expect("the menu of a right click places the photo, in the file at once", async () => gps("DSC_107.jpg") !== "" && (await chip("Will change")) === "0", true, 30000);
  const clicked = gps("DSC_107.jpg");
  await js(`const s = document.querySelector('.marked'), a = s.getBoundingClientRect(), b = document.querySelector('.map').getBoundingClientRect();
    const f = (t, x, y, on) => on.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, clientX: x, clientY: y }));
    f('pointerdown', a.x + 9, a.y + 9, s); f('pointermove', a.x + 60, a.y + 60, window); f('pointermove', b.x + 200, b.y + 180, window); f('pointerup', b.x + 200, b.y + 180, window)`);
  await expect("dragging moves it", () => gps("DSC_107.jpg") !== clicked && gps("DSC_107.jpg") !== "", true, 30000);
  // Looking for a place on the map.
  const options = () => js("return [...document.querySelectorAll('.map .find .options button')].map((b) => b.innerText.replace(/\\s+/g, ' ').trim())");
  const dragged = gps("DSC_107.jpg");
  await look(".map .find input", "rim");
  await expect("cities are found in other languages", async () => (await options())[0], "Řím Rome Italy");
  await shot("search");
  await look(".map .find input", "27°10'30.36\"N 78°2'31.56\"E");
  await expect("coordinates are understood", options, ["27.1751, 78.0421"]);
  await js("document.querySelector('.map .find input').dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))");
  await click("Place 1 photo here");
  await expect("the place that was found is used", async () => [gps("DSC_107.jpg"), await shown()], ["27.1751, 78.0421", "27.1751, 78.0421"], 30000);
  await shot("position");
  // Steps back and forth, copying, the menu.
  await js("document.activeElement?.blur()");
  await key("z", { ctrlKey: true });
  await expect("a step is taken back in the file", () => gps("DSC_107.jpg"), dragged, 30000);
  await key("y", { ctrlKey: true });
  await expect("and repeated", () => gps("DSC_107.jpg"), "27.1751, 78.0421", 30000);
  await key("c", { ctrlKey: true });
  await mark("DSC_108");
  await press(".marked");
  await key("v", { ctrlKey: true });
  await expect("a position is copied to another photo", () => gps("DSC_108.jpg"), "27.1751, 78.0421", 30000);
  await js("const e = document.querySelector('.marked'), r = e.getBoundingClientRect(); e.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.x + 40, clientY: r.y + 40, button: 2 }))");
  await until("Show in folder");
  await shot("menu");
  await key("Escape");
  // Back to photos without a position, for the phone below.
  for (let i = 0; i < 4; i++) await key("z", { ctrlKey: true });
  await expect("every step is taken back, the files have no position again", () => [gps("DSC_107.jpg"), gps("DSC_108.jpg")], ["", ""], 60000);
  await expect("and nothing waits", () => js("return !document.querySelector('.photo span.add') && document.querySelector('#cover').hidden"), true);
  // What the files are now; only the tags changed.
  const before2 = JSON.stringify(snapshot(trip));

  // A large picture.
  await mark("DSC_103");
  await press(".marked");
  await key(" ");
  const large = () => js("const i = document.querySelector('.loupe-pic img'); return [document.querySelector('.loupe-text b').innerText, i?.src.includes('view') && i.naturalWidth > 0]");
  await expect("space shows a photo large", large, ["DSC_103.jpg", true]);
  check(await js("return document.activeElement.matches('dialog')"), "no button is marked in it");
  await key("ArrowRight");
  await expect("arrows go on", large, ["DSC_104.jpg", true]);
  await shot("large");
  await key(" ");
  await expect("and the selection follows", async () => [await count("dialog"), await js("return document.querySelector('.photo[aria-selected=true] .name').innerText")], [0, "DSC_104.jpg"]);

  await command("set_settings", { change: { phoneFolder: phone } });
  const found = (await command("suggest", { folder: phone, minutes: 15 })).ok;
  check(found.known === 2 && found.found.length === 13, `the phone gives positions (${found.found.length})`);
  await command("set_settings", { change: { phoneFolder: phone, phoneMinutes: 15 } });
  await js("location.reload()");
  await until("Fix folder…");
  check((await folderZone()) === "Asia/Kolkata", "the zone of the folder stays set");
  const tag = (t, f) => spawnSync(exiftool, ["-s3", "-n", t, path.join(trip, f)], { encoding: "utf8" }).stdout.trim();
  // First the zones.
  await clickStart("Fix folder");
  await until("Save 13 photos");
  await settings();
  check((await count("dialog")) === 0, "the settings cannot be changed while fixing the folder");
  check((await text()).includes("Indie 2026"), "the fix names its folder");
  await shot("review");
  await click("Save 13 photos");
  await until("Saved and checked 13 photos.", 60000);
  check((await count("#cover:not([hidden])")) === 0, "a save without problems needs no other screen");
  check(await js("return document.querySelector('#side').checkVisibility()"), "and the folders are back");
  check(tag("-OffsetTimeOriginal", "DSC_103.jpg") === "+05:30", "another program sees the zone");
  check(tag("-CreationDate", "film.mp4") === "2026:07:15 15:30:00+05:30", "the video has local time with its zone");
  const zoned = JSON.stringify(snapshot(trip));
  // Then the positions from the phone.
  await clickStart("Fix folder");
  await until("What will change");
  await js("document.querySelector('.fix-opt[data-fix=phone] input').click()");
  await click("Match with phone photos…");
  await until("closest in time");
  await click("Find positions");
  await expect("the photos with positions from the phone are listed", () => count(".fix .item"), 13);
  await expect("positions from the phone are not written yet", async () => JSON.stringify(snapshot(trip)) === zoned, true);
  // A raw file and its JPEG are one photo; the sidecar is one more file.
  await until("Save 12 photos");
  await shot("phone");
  check((await text()).includes("DSC_100.xmp"), "the raw file gets a sidecar");
  await click("Save 12 photos");
  await until("Saved and checked 12 photos.", 60000);
  await shot("result");
  const after = snapshot(trip);
  check(after["DSC_100.ORF"] === JSON.parse(before)["DSC_100.ORF"], "the raw file is untouched");
  check(Object.keys(after).length === Object.keys(JSON.parse(before)).length + 1, "nothing but the sidecar was added");
  check(tag("-GPSLatitude", "DSC_103.jpg").startsWith("28.61"), "another program sees the position");
  await expect("the photos the phone did not know are counted", () => js("return [...document.querySelectorAll('.status-bar .sb-missing button')].map((b) => b.title.split(' · ')[0])"), ["3 without a position", "15 without a copyright"]);

  await click("Undo");
  await until("Undo the save?");
  await click("Undo");
  await until("Taken back");
  check(JSON.stringify(snapshot(trip)) === zoned, "undo returns every byte");
  await click("Done");
  await expect("the folder is read again, and nothing waits", () => count(".photo span.add"), 0);

  // Keywords: those of the selection, partly shared ones, new ones in a tree, taking back.
  await command("open_folder", { path: birds, subfolders: false });
  await command("set_settings", { change: { mode: "view" } });
  await js("location.reload()");
  await until("Select photos to see");
  await click("Select all");
  await until("2 selected");
  const keywords = () => js("return [...document.querySelectorAll('.chip.kw')].map((c) => c.innerText.replace(/\\s+/g, ' ').trim())");
  await expect("the keywords of the selection, with their parents", keywords, ["Praha 1/2", "Zvířata › Ptáci › Kos 1/2"]);
  check((await command("start")).ok.settings.keywords.includes("Zvířata|Ptáci|Kos"), "keywords of an opened folder join the library");
  await js("const i = document.querySelector('.keywords input'); i.blur(); i.focus()");
  await expect("before typing, known keywords are offered", () => js("return [...document.querySelectorAll('.keywords .options button')].map((b) => b.innerText.replace(/\\s+/g, ' ').trim()).slice(0, 2)"), ["Zvířata", "Ptáci Zvířata"]);
  await look(".keywords input", "Zvířata > Ptáci > Sýkora");
  await until("New: Zvířata › Ptáci › Sýkora");
  await shot("keywords-new");
  await key("Enter");
  await expect("a new keyword in the tree", keywords, ["Praha 1/2", "Zvířata › Ptáci › Kos 1/2", "Zvířata › Ptáci › Sýkora"]);
  await look(".keywords input", "sýk");
  await expect("a keyword the photos have is not offered again", () => js("return [...document.querySelectorAll('.keywords .options button')].map((b) => b.innerText.trim())"), ["New: sýk"]);
  await look(".keywords input", "");
  await js("[...document.querySelectorAll('.chip.kw')].find((c) => c.innerText.startsWith('Praha')).querySelector('button').click()");
  await expect("a keyword of some photos goes to all", keywords, ["Praha", "Zvířata › Ptáci › Kos 1/2", "Zvířata › Ptáci › Sýkora"]);
  await js("[...document.querySelectorAll('.chip.kw')].find((c) => c.innerText.includes('Kos')).querySelector('.x').click()");
  await expect("a keyword is removed", keywords, ["Praha", "Zvířata › Ptáci › Sýkora"]);
  await js("document.activeElement?.blur()");
  await key("z", { ctrlKey: true });
  await expect("removing can be taken back", keywords, ["Praha", "Zvířata › Ptáci › Kos 1/2", "Zvířata › Ptáci › Sýkora"]);
  await key("y", { ctrlKey: true });
  await expect("and done again", keywords, ["Praha", "Zvířata › Ptáci › Sýkora"]);
  // Several at once, then again from the ones used lately.
  await look(".keywords input", "praha, Rodina A > Jan");
  await until("Add: Praha, Rodina A › Jan");
  await key("Enter");
  await expect("several keywords at once", keywords, ["Praha", "Rodina A › Jan", "Zvířata › Ptáci › Sýkora"]);
  await js("document.activeElement?.blur(); [...document.querySelectorAll('.chip.kw')].find((c) => c.innerText.includes('Jan')).querySelector('.x').click()");
  await expect("a keyword used lately is offered", () => js("return [...document.querySelectorAll('.kw-recent')].map((b) => b.innerText)"), ["+ Jan"]);
  await js("document.querySelector('.kw-recent').click()");
  await expect("and given with one click", keywords, ["Praha", "Rodina A › Jan", "Zvířata › Ptáci › Sýkora"]);
  await click("Clear selection");
  await mark("kos");
  await press(".marked");
  await expect("one photo selected", () => count('.photo[aria-selected="true"]'), 1);
  await key("c", { ctrlKey: true, shiftKey: true });
  await until("3 keywords copied");
  await click("Select all");
  await key("v", { ctrlKey: true, shiftKey: true });
  await expect("pasted keywords are on all", keywords, ["Praha", "Rodina A › Jan", "Zvířata › Ptáci › Sýkora"]);
  await shot("keywords");
  // Keywords are written at once, without a review.
  const list = (t, f) => spawnSync(exiftool, ["-s3", "-sep", "; ", t, path.join(birds, f)], { encoding: "utf8" }).stdout.trim().split("; ").sort().join(", ");
  await expect("Lightroom Classic gets the tree, written at once", () => list("-XMP-lr:HierarchicalSubject", "kos.jpg"), "Praha, Rodina A|Jan, Zvířata|Ptáci|Sýkora", 30000);
  await expect("and nothing waits for a save", () => js("return !document.querySelector('.photo span.add') && document.querySelector('#cover').hidden"), true);
  check(list("-XMP-dc:Subject", "sykora.jpg") === "Jan, Praha, Ptáci, Rodina A, Sýkora, Zvířata", "other programs get every name: " + list("-XMP-dc:Subject", "sykora.jpg"));
  check((await command("start")).ok.settings.keywords.includes("Zvířata|Ptáci|Sýkora"), "a new keyword goes to the library");
  // The second way, chosen in the settings: the whole library as a tree with check boxes.
  await command("set_settings", { change: { keywordView: "tree" } });
  await js("location.reload()");
  await until("Select photos to see");
  await click("Select all");
  await until("2 selected");
  const tree = () => js("return [...document.querySelectorAll('.kw-node')].map((n) => { const b = n.querySelector('input'); return n.querySelector('.check span').innerText + (b.checked ? ' ✓' : b.indeterminate ? ' –' : '') + (n.classList.contains('inside') ? ' •' : ''); })");
  await expect("the tree ticks what all selected photos have and opens where they have something", async () => { const t = await tree(); return ["Praha ✓", "Rodina A •", "Jan ✓", "Zvířata •", "Ptáci •", "Kos", "Sýkora ✓"].filter((x) => !t.includes(x)).concat(t.length ? [] : ["(empty)"]).join(" / ") || "all there"; }, "all there");
  check(await js("return document.querySelector('.kw-chips').hidden && !document.querySelector('.keywords input').hidden"), "the chips give way to the tree; the field for typing stays");
  const tick = (name) => js("[...document.querySelectorAll('.kw-node')].find((n) => n.querySelector('.check span').innerText === arguments[0]).querySelector('input').click()", name);
  await tick("Kos");
  await expect("a tick gives the keyword to all selected photos", async () => (await tree()).includes("Kos ✓"), true);
  await tick("Kos");
  await expect("and another takes it from all", async () => (await tree()).includes("Kos") && (await js("return !document.querySelector('.photo span.add') && document.querySelector('#cover').hidden")), true);
  await sleep(300);
  await expect("and it stays taken", async () => (await tree()).includes("Kos"), true);
  await expect("nothing waits to be saved", () => js("return !document.querySelector('.photo span.add') && document.querySelector('#cover').hidden"), true);
  await look(".kw-tree-find input", "kos");
  await expect("the tree can be searched", tree, ["Zvířata •", "Ptáci •", "Kos"]);
  await shot("keywords-tree");
  await look(".kw-tree-find input", "");
  await command("set_settings", { change: { keywordView: "type" } });
  // The large preview can be switched off.
  await expect("the preview is at the top of the panel", () => count("#panel .preview-part"), 1);
  await command("set_settings", { change: { showPreview: false } });
  await js("location.reload()");
  await until("Select photos to see");
  await expect("and gone when switched off", async () => [await count("#panel .preview-part"), await count("#panel .keywords")], [0, 1]);
  await command("set_settings", { change: { showPreview: true } });

  // A folder with winter and summer photos, where nothing tells the position.
  await command("open_folder", { path: mixed, subfolders: false });
  await js("location.reload()");
  await until("Fix folder");
  await expect("the photos are read", () => count(".photo .state .no-zone"), 3);
  const states = () => js("return [...document.querySelectorAll('.photo')].map((p) => [p.querySelector('.name').innerText, p.querySelector('.state .no-zone')?.title ?? ''])");
  await expect("nothing gets a zone by itself", states, [["january.jpg", "no time zone"], ["july.jpg", "no time zone"], ["placed.jpg", "no time zone"]]);
  await click("Select all");
  await until("3 selected");
  await expect("the panel says when they were taken and that the zone is missing", () => js("return document.querySelector('.time-part .details').innerText.includes('missing in 3')"), true);
  await shot("date-time");
  await clickStart("Add Europe/Prague to 3 photos");
  await until("Saved and checked 3 photos.", 60000);
  const offset = (f) => spawnSync(exiftool, ["-s3", "-OffsetTimeOriginal", path.join(mixed, f)], { encoding: "utf8" }).stdout.trim();
  await expect("each photo has the offset of its season, written at once", () => ["january.jpg", "july.jpg", "placed.jpg"].map(offset), ["+01:00", "+02:00", "+02:00"], 30000);
  await expect("and the grid says nothing is missing", states, [["january.jpg", ""], ["july.jpg", ""], ["placed.jpg", ""]]);
  await key("Escape");
  const toMap = (selector, dx, dy) => js(`const s = document.querySelector(arguments[0]), a = s.getBoundingClientRect(), b = document.querySelector('.map').getBoundingClientRect();
    const f = (t, x, y, on) => on.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, clientX: x, clientY: y }));
    const x = b.x + arguments[1], y = b.y + arguments[2];
    f('pointerdown', a.x + 9, a.y + 9, s); f('pointermove', a.x + 60, a.y + 60, window); f('pointermove', x, y, window);
    window.__ghost = document.querySelector('.ghost')?.innerText; f('pointerup', x, y, window)`, selector, dx, dy);
  const placed = () => ["january.jpg", "july.jpg", "placed.jpg"].map((f) => spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(mixed, f)], { encoding: "utf8" }).stdout.trim() !== "");
  const placedBefore = spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(mixed, "placed.jpg")], { encoding: "utf8" }).stdout.trim();
  await expect("two photos have no position", () => chip("No position"), "2");
  const filter = chipClick;
  await filter("No position");
  await click("Select all");
  await until("2 selected");
  await shot("bulk");
  await toMap(".photo", 150, 150);
  await filter("All");
  await expect("all photos without a position are dragged at once", async () => [await js("return window.__ghost"), placed()], ["2 photos", [true, true, true]], 30000);
  await expect("then none is left", () => chip("No position"), "0");
  await key("z", { ctrlKey: true });
  await expect("and it can be taken back", async () => [await chip("No position"), placed()], ["2", [false, false, true]], 30000);
  await click("Select all");
  await until("3 selected");
  await toMap(".photo", 120, 160);
  await until("1 photo kept the position it already had.");
  await expect("a position from the file is not overwritten by accident", async () => [placed(), spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(mixed, "placed.jpg")], { encoding: "utf8" }).stdout.trim()], [[true, true, true], placedBefore], 30000);
  await shot("kept");
  await click("Move too");
  await expect("unless asked for", () => spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(mixed, "placed.jpg")], { encoding: "utf8" }).stdout.trim() !== placedBefore, true, 30000);
  await key("z", { ctrlKey: true });
  await key("z", { ctrlKey: true });
  await expect("both steps are written back", async () => [placed(), spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(mixed, "placed.jpg")], { encoding: "utf8" }).stdout.trim()], [[false, false, true], placedBefore], 30000);

  // Correcting a clock: only the camera is offered, the phone is right.
  await command("open_folder", { path: wrong, subfolders: false });
  await js("location.reload()");
  await expect("nothing would change by itself", () => chip("Will change"), "0");
  // The order of names is not the order in which the photos were taken.
  await expect("photos stand by name", names, ["IMG_2.jpg", "one.jpg", "two.jpg"]);
  await sortBy("time");
  await expect("or by the moment, as in a phone", names, ["one.jpg", "IMG_2.jpg", "two.jpg"]);
  await expect("under their days", () => js("return [...document.querySelectorAll('.day')].map((d) => d.innerText.replace(/\\s+/g, ' ').trim())"), ["Wed, July 15, 2026 3 photos"]);
  await shot("by-time");
  await sortBy("name");
  const zoneTo = async (selector, city, id) => {
    await js("const i = document.querySelector(arguments[0]); i.focus(); i.value = arguments[1]; i.dispatchEvent(new Event('input'))", selector, city);
    await until(id);
    await js("document.querySelector(arguments[0]).parentElement.querySelector('.options button').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true }))", selector);
  };
  await clickStart("Fix folder");
  await until("What will change");
  await zoneTo(".fix .pick input", "kolk", "Asia/Kolkata");
  await until("2 photos have another time zone than their place.");
  await click("Cancel");
  await mark("one");
  await press(".marked");
  await click("Correct the time…");
  await until("The camera showed");
  await expect("the panel corrects the selected photos", async () => [await js("return document.querySelector('dialog .seg [aria-pressed=true]')?.innerText"), await js("return document.querySelector('.fix-opt.on').dataset.fix")], ["Selected (1)", "clock"]);
  await click("Whole folder (3)");
  await until("Use for 2 photos");
  await expect("the right time of one photo is offered first", () => js("return [...document.querySelectorAll('dialog input[type=radio]')].map((r) => r.value + (r.checked ? '*' : ''))"), ["hand*", "home", "zone"]);
  await expect("the phone is left out", () => js("return [...document.querySelectorAll('dialog input[type=checkbox]')].map((c) => [c.parentElement.innerText.trim().split(' · ')[0], c.checked])"), [["Apple iPhone 15", false], ["OLYMPUS E-M1MarkII", true]]);
  const result = () => js("return document.querySelector('.preview b')?.innerText.split('→').pop().trim()");
  await expect("only the zone is wrong", result, "8:30:00 AM +05:30");
  await js("document.querySelector('dialog input[value=home]').click()");
  await expect("the clock stayed at home", result, "12:00:00 PM +05:30");
  await expect("everything fits in the dialog", () => js("const d = document.querySelector('dialog'), r = d.getBoundingClientRect(); return [...d.querySelectorAll('*')].filter((e) => e.getBoundingClientRect().right > r.right).map((e) => e.outerHTML.slice(0, 80))"), []);
  await shot("clock");
  await js("const n = document.querySelectorAll('dialog input[type=number]'); n[1].value = 7; n[1].dispatchEvent(new Event('input'))");
  await expect("the time is moved by hand", result, "8:37:00 AM +05:30");
  await js("document.querySelector('dialog input[value=home]').click()");
  await expect("and back", result, "12:00:00 PM +05:30");
  await js("const e = document.querySelector('dialog input[type=datetime-local]'); e.value = '2026-07-15T09:15:20'; e.dispatchEvent(new Event('input'))");
  await expect("or the right time of one photo is given", result, "9:15:20 AM +05:30");
  await expect("which sets the difference for all", () => js("return [...document.querySelectorAll('dialog input[type=number]')].map((e) => e.value)"), ["0", "45", "20"]);
  await js("document.querySelector('dialog details.shift').open = true");
  await click("Earlier");
  await expect("the direction can be changed", () => js("return [document.querySelector('dialog .under .seg [aria-pressed=true]').innerText, document.querySelector('.preview b').innerText.split('→').pop().trim()]"), ["Earlier", "7:44:40 AM +05:30"]);
  await js("document.querySelector('dialog input[value=home]').click()");
  await click("Use for 2 photos");
  await expect("the correction waits for a save", () => count(".fix .item"), 2);
  await until("Save 2 photos");
  await shot("clock-review");
  await click("Save 2 photos");
  await until("Saved and checked 2 photos.", 60000);
  const own = (t, f, d = wrong) => spawnSync(exiftool, ["-s3", "-n", t, path.join(d, f)], { encoding: "utf8" }).stdout.trim();
  const times = ["one.jpg", "IMG_2.jpg", "two.jpg"].map((f) => own("-DateTimeOriginal", f) + own("-OffsetTimeOriginal", f));
  check(JSON.stringify(times) === JSON.stringify(["2026:07:15 12:00:00+05:30", "2026:07:15 12:00:30+05:30", "2026:07:15 12:01:00+05:30"]), "photos of the camera and the phone are in order " + times);
  await expect("nothing is left to correct", () => js("return document.body.innerText.includes('another time zone')"), false);

  // A favorite place.
  await mark("IMG_2");
  await press(".marked");
  await click("+ Save as a favorite place");
  await until("never written to photos");
  await js("document.querySelector('dialog input').value = 'India Gate'");
  await click("Save place");
  await until("India Gate");
  await mark("one");
  await press(".marked");
  await click("India Gate");
  await until("28.6129, 77.2295");
  const lat = (f) => spawnSync(exiftool, ["-s3", "-n", "-GPSLatitude", path.join(wrong, f)], { encoding: "utf8" }).stdout.trim();
  await expect("a favorite place gives a position, written at once", () => lat("one.jpg").startsWith("28.61"), true, 30000);
  await shot("favorite");
  await js("document.activeElement?.blur()");
  await key("z", { ctrlKey: true });
  await expect("and taken back", () => lat("one.jpg"), "", 30000);
  // A place without a photo there, from the map, named after the next town.
  await js("document.querySelectorAll('.marked').forEach((e) => e.classList.remove('marked'))");
  await key("Escape");
  await expect("nothing is selected", () => count(".photo.on, .photo[aria-selected=true]"), 0);
  // Near the left edge: the map is still centred on India Gate, and its middle would be that place again.
  const mapAt = (type) => js(`const e = document.querySelector('.place .leaflet-container'), r = e.getBoundingClientRect();
    e.dispatchEvent(new MouseEvent(arguments[0], { bubbles: true, cancelable: true, button: 2, clientX: r.x + 30, clientY: r.y + r.height / 2 }))`, type);
  await mapAt("contextmenu");
  await click("Save this place as a favorite");
  await expect("the next town is offered as a name", () => js("return document.querySelector('dialog input').value.length > 0"), true);
  await js("const i = document.querySelector('dialog input'); i.value = 'india gate'; i.dispatchEvent(new Event('input'))");
  await until("is already a favorite place");
  await js("const i = document.querySelector('dialog input'); i.value = 'Somewhere'; i.dispatchEvent(new Event('input'))");
  await click("Save place");
  await expect("favorite places stand by name", () => js("return [...document.querySelectorAll('.spot > button:first-child')].map((b) => b.innerText)"), ["India Gate", "Somewhere"]);
  // Renamed from its own menu, and used with a key.
  await js("document.querySelectorAll('.spot')[1].dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 300, clientY: 300 }))");
  await click("Rename");
  await js("document.querySelector('dialog input').value = 'At home'");
  await click("Save place");
  await expect("a favorite place can be renamed", () => js("return [...document.querySelectorAll('.spot > button:first-child')].map((b) => b.innerText)"), ["At home", "India Gate"]);
  await mark("two");
  await press(".marked");
  await key("2", { code: "Digit2", altKey: true });
  await until("28.6129, 77.2295");
  await expect("Alt and a number place photos at a favorite place", () => js("return document.querySelector('.spot.on')?.innerText.trim()"), "India Gate");
  await shot("favorites");
  await expect("written at once", () => lat("two.jpg").startsWith("28.61"), true, 30000);
  await key("z", { ctrlKey: true });
  await expect("and taken back", () => lat("two.jpg"), "", 30000);
  await js("document.querySelector('.spot .x').click()");
  await click("Remove place");
  await expect("a favorite place can be removed", () => count(".spot"), 1);

  // Subfolders of a journey keep their own zones.
  await command("open_folder", { path: path.join(dir, "Photos"), subfolders: true });
  await js("location.reload()");
  await clickStart("Fix folder");
  await until("with different zones");
  check(await count(".fix-set > .pick") === 0, "with subfolders there is only their list");
  const subs = () => js("return [...document.querySelectorAll('.sub')].map((s) => [s.querySelector('.sub-name').innerText, s.querySelector('.zone-btn').innerText.trim()])");
  await expect("every subfolder shows its zone", subs, [["Delhi export", "Asia/Kolkata"], ["Indie 2026", "Asia/Kolkata"], ["Prague", "Europe/Prague"]]);
  await expect("a zone taken over does not question zones in the files", () => js("return document.body.innerText.includes('another time zone')"), false);
  await shot("subfolders");
  // One zone for all of them: own zones of the subfolders give way.
  const zones0 = (await command("set_settings", { change: {} })).ok.zones;
  await click("One zone for all of them…");
  await zoneTo(".fix .subs .pick input", "tokyo", "Asia/Tokyo");
  await expect("one zone for the folder and all its subfolders", async () => (await subs()).map((s) => s[1]), ["Asia/Tokyo", "Asia/Tokyo", "Asia/Tokyo"]);
  await click("Cancel");
  await command("set_settings", { change: { zones: zones0 } });
  await command("open_folder", { path: wrong, subfolders: false });

  // The map of the photos of one folder.
  await command("set_settings", { change: { favorites: [trip, path.join(dir, "Photos"), phone] } });
  await js("location.reload()");
  await until("Fix folder");
  await expect("the tree has favorites and places only", () => js("return [...document.querySelectorAll('.tree h3')].map((e) => e.innerText)"), ["Favorites", "Places"]);
  await expect("favorite folders stand at the top of the tree", () => js("return [...document.querySelectorAll('.dir .fav.on')].map((b) => b.closest('.dir').querySelector('.name').innerText)"), ["Indie 2026", "Photos", path.basename(phone)]);
  await expect("folders in the tree show no time zone", () => count(".dir small"), 0);
  await js("[...document.querySelectorAll('.dir .fav.on')][1].click()");
  await expect("the star in the tree takes a folder from the favorites", () => js("return [...document.querySelectorAll('.dir .fav.on')].length"), 2);
  await command("set_settings", { change: { favorites: [trip, path.join(dir, "Photos"), phone] } });
  await js("location.reload()");
  await until("Fix folder");
  await command("open_folder", { path: mixed, subfolders: false });
  await js("location.reload()");
  await expect("Prague is open", () => count(".photo"), 3);
  const all = JSON.stringify([trip, phone, mixed, wrong].map(snapshot));
  const pins = () => js("return [...document.querySelectorAll('.big-map .lib-pin')].reduce((n, p) => n + +p.innerText, 0)");
  const row = (name) => "[...document.querySelectorAll('.dir .name')].find((b) => b.innerText.trim() === " + JSON.stringify(name) + ")";
  // The view shows its photos on a large map too.
  await tab("view");
  await js("document.querySelectorAll('.arrange button')[2].click()");
  await expect("the map shows the photos with a position", pins, 1);
  await until("2 photos have no position; they are in the strip below.");
  await expect("all photos are in the strip below the map", () => count(".strip-grid .photo"), 3);
  await expect("the map is remembered", async () => (await command("set_settings", { change: {} })).ok?.viewMap, true);
  await js("document.querySelector('.big-map .lib-pin').click()");
  await expect("a click on a pin selects its photos", () => js("return [...document.querySelectorAll('.photo[aria-selected=true] .name')].map((n) => n.innerText)"), ["placed.jpg"]);
  await shot("view-map");
  await js(`${row("Photos")}.click()`);
  await expect("Photos is open", () => js("return document.querySelector('#main h1').innerText"), "Photos");
  await js("document.querySelector('.subs-check input').click()");
  await expect("subfolders come onto the map with their folder", pins, 2);
  await filterBy("camera", "Apple iPhone 15");
  await expect("the map follows the filters", pins, 1);
  await js("document.querySelector('.pill .x').click()");
  await key("Escape");
  await key("g");
  await expect("G goes back to the grid", () => count(".big-map"), 0);
  // Several values of one filter show the photos that have any of them, as in Bridge.
  await filterBy("camera", "Apple iPhone 15");
  await expect("one camera", () => names(), ["IMG_2.jpg"]);
  const otherCamera = await js("return [...document.querySelectorAll('.fp [data-filter=camera]')].map((b) => b.dataset.value).find((v) => v !== 'Apple iPhone 15')");
  await filterBy("camera", otherCamera);
  const both = (await names()).length;
  await expect("both values are on, each with a tick", () => js("return document.querySelectorAll('.fp [data-filter=camera].on .fp-box').length"), 2);
  await expect("and one pill names both", () => js("return document.querySelector('.pill').innerText.includes('Apple iPhone 15, ')"), true);
  await js("document.querySelector('.fp [data-filter=camera][data-value=\"Apple iPhone 15\"]').click()");
  const only = (await names()).length;
  check(only > 0 && both === only + 1, `two cameras show the photos of either (${only} + 1 = ${both})`);
  await shot("filter-two-cameras");
  await js("document.querySelector('.pill .x').click()");
  await expect("the stars still take one value", async () => { await filterBy("stars", "1"); await filterBy("stars", "3"); return js("return [...document.querySelectorAll('.fp [data-filter=stars].on')].map((b) => b.dataset.value)"); }, ["3"]);
  await js("document.querySelector('.pill .x').click()");
  await js("document.querySelector('.subs-check input').click()");
  const near = (await command("suggest", { folder: null, minutes: 15 })).ok;
  check(near.known === 4, `photos of favorite folders tell positions of others (${near.known})`);
  check(JSON.stringify([trip, phone, mixed, wrong].map(snapshot)) === all, "the map only reads");
  await command("open_folder", { path: mixed, subfolders: false });
  await js("location.reload()");
  await expect("Prague is open again", () => count(".photo"), 3);
  await chipClick("No position");
  await expect("photos without a position are a click away", () => count(".photo"), 2);
  await chipClick("All");
  await click("Select all");
  await until("3 selected");
  await toMap(".photo", 120, 160);
  await settings();
  await click("Čeština");
  await until("Ukládání a čas");
  await until("Vrátit poslední uložení");
  await click("Zavřít");
  await expect("the positions are written", () => placed(), [true, true, true], 30000);
  await js("document.activeElement?.blur()");
  await key("z", { ctrlKey: true });
  await expect("Czech counts", () => chip("Bez polohy"), "2", 30000);
  await clickStart("Opravit složku");
  await expect("the folder zone is named in Czech", () => js("return document.querySelector('.fix-set .fix-label')?.textContent"), "Časové pásmo složky Prague");
  await until("zimní čas +01:00, letní +02:00");
  await shot("bulk-czech");
  await click("Zavřít");
  await command("open_folder", { path: trip, subfolders: false });
  await js("location.reload()");
  await until("Opravit složku");
  await expect("back in the first folder, where nothing waits", () => chip("Změní se"), "0");
  await settings();
  await click("Tmavý");
  await click("Zavřít");
  await until("Opravit složku");
  await mark("DSC_105");
  await press(".marked");
  await shot("czech-dark");
  await settings();
  await until("Hodina, která nastane dvakrát");
  await until("verze ");
  await shot("settings");
  await click("Zavřít");

  // Moving photos into a new folder.
  await command("open_folder", { path: moving, subfolders: false });
  await js("location.reload()");
  await expect("the photos to move are open", () => count(".photo"), 3);
  const folderRow = (p) => `document.querySelector('.dir[data-path="' + CSS.escape(${JSON.stringify(p)}) + '"]')`;
  await command("set_settings", { change: { favorites: [trip, moving] } });
  await js("location.reload()");
  await expect("the folder is in the tree", () => js(`return !!${folderRow(moving)}`), true);
  await js(`${folderRow(moving)}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 60, clientY: 200 }))`);
  await click("Nová složka…");
  await until("Název složky");
  await look("dialog.new-folder input", "a/b");
  await click("Vytvořit");
  await until("Takový název složka mít nemůže.");
  await look("dialog.new-folder input", "Výběr");
  await click("Vytvořit");
  const target = path.join(moving, "Výběr");
  await expect("a new folder is made", () => fs.existsSync(target), true);
  await expect("and shown in the tree", () => js(`return !!${folderRow(target)}`), true);
  fs.copyFileSync(path.join(data, "thumb.jpg"), path.join(target, "z.jpg"));
  await key("a", { ctrlKey: true });
  await until("Vybrány 3");
  await js(`${folderRow(target)}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 60, clientY: 200 }))`);
  await click("Přesunout sem 3 vybrané fotky");
  await until("Některé fotky zůstaly", 30000);
  await until("v cílové složce už je soubor z.jpg");
  await shot("move-result");
  check(JSON.stringify(fs.readdirSync(target).sort()) === JSON.stringify(["x.ORF", "x.jpg", "y.jpg", "z.jpg"]), "a raw file moves with its JPEG");
  check(JSON.stringify(fs.readdirSync(moving).sort()) === JSON.stringify(["Výběr", "z.jpg"]), "a photo whose name is taken stays");
  await click("Hotovo");
  await expect("the folder shows what stayed", () => count(".photo"), 1);
  // Dragging onto a folder moves at once, and the move can be taken back.
  fs.unlinkSync(path.join(target, "z.jpg"));
  await press(".photo");
  await js(`const from = document.querySelector('.photo').getBoundingClientRect(), to = ${folderRow(target)}.getBoundingClientRect();
    const p = (x, y) => ({ bubbles: true, button: 0, clientX: x, clientY: y });
    document.querySelector('.photo').dispatchEvent(new PointerEvent('pointerdown', p(from.x + 40, from.y + 40)));
    window.dispatchEvent(new PointerEvent('pointermove', p(from.x + 60, from.y + 60)));
    window.dispatchEvent(new PointerEvent('pointermove', p(to.x + 40, to.y + to.height / 2)));`);
  await expect("a folder under the dragged photos is lit", () => count(".dir.drop"), 1);
  await shot("move-drag");
  await js(`const to = ${folderRow(target)}.getBoundingClientRect(); window.dispatchEvent(new PointerEvent('pointerup', { bubbles: true, button: 0, clientX: to.x + 40, clientY: to.y + to.height / 2 }))`);
  await until("Fotka je přesunutá do složky Výběr.");
  check(!(await count("dialog")), "dropping asks nothing");
  await expect("the dropped photo moved", () => fs.readdirSync(moving).sort(), ["Výběr"]);
  await click("Vrátit");
  await until("Fotky jsou zpátky, kde byly.");
  await expect("and came back", () => fs.readdirSync(moving).sort(), ["Výběr", "z.jpg"]);
  await expect("the folder shows it again", () => count(".photo"), 1);
  // Stars and flags as in Lightroom, written where Lightroom Classic reads them.
  await command("set_settings", { change: { favorites: [trip, moving, cull], mode: "view", viewMap: false } });
  await command("open_folder", { path: cull, subfolders: false });
  await js("location.reload()");
  await expect("the photos to rate are open", () => count(".photo"), 3);
  await mark("a.jpg");
  await expect("and ready", async () => { await press(".marked"); return js("const m = document.querySelector('.marked'); return m.getAttribute('aria-selected') + ' ' + m.innerText.includes('12:00')"); }, "true true");
  await expect("pick 0 from Lightroom is no flag", async () => [await chip("Označené"), await count(".photo .mark")], ["0", 0]);
  await key("4");
  await key("p");
  await expect("a photo gets stars and a flag", () => js("return document.querySelector('.marked .mark')?.innerText.trim()"), "★★★★");
  await expect("the panel shows them", () => js("return [document.querySelectorAll('.star.on').length, !!document.querySelector('.flag-pick.on')]"), [4, true]);
  await key("6");
  await expect("6 gives a red label, as in Lightroom", () => js("return [!!document.querySelector('.marked .mark .dot.c-red'), document.querySelector('.swatch.on')?.getAttribute('aria-label')]"), [true, "Červená"]);
  await mark("b.jpg");
  await press(".marked");
  await key("x");
  await expect("a rejected photo fades", () => count(".photo.rejected"), 1);
  await expect("chips count picked and rejected photos", async () => [await chip("Označené"), await chip("Zamítnuté")], ["1", "1"]);
  await mark("c");
  await press(".marked");
  await key("2");
  await js("document.querySelector('.swatch.c-green').click()");
  await expect("a label from the panel", () => count(".photo .mark .dot.c-green"), 1);
  await filterBy("stars", "3");
  await expect("a filter finds photos with enough stars", () => names(), ["a.jpg"]);
  await js("document.querySelector('.pill .x').click()");
  await filterBy("label", "green");
  await expect("a filter finds photos by their label", () => names(), ["c"]);
  await js("document.querySelector('.pill .x').click()");
  await key("Escape");
  await shot("rating");
  // Stars, flags and labels are written at once, keys pressed quickly one after another in one go.
  await expect("the stars are in the file", () => own("-XMP-xmp:Rating", "a.jpg", cull), "4", 30000);
  await mark("c");
  await press(".marked");
  await key("3");
  await expect("and the next key too", () => own("-XMP-xmp:Rating", "c.xmp", cull), "3", 30000);
  await key("z", { ctrlKey: true });
  await expect("Ctrl+Z writes back what was there", () => own("-XMP-xmp:Rating", "c.xmp", cull), "2", 30000);
  await expect("nothing waits for a review", () => js("return !document.querySelector('.photo span.add') && document.querySelector('#cover').hidden"), true);
  await expect("the flag is in the file, as Lightroom Classic writes it", () => [own("-XMP-xmpDM:Pick", "a.jpg", cull), own("-XMP-xmpDM:Pick", "b.jpg", cull), own("-XMP-xmpDM:Good", "b.jpg", cull)], ["1", "-1", "False"]);
  await expect("a raw file gets them in its sidecar", () => fs.existsSync(path.join(cull, "c.xmp")) && own("-XMP-xmp:Rating", "c.xmp", cull), "2");
  await expect("labels are written in English, as Lightroom in English reads them", () => [own("-XMP-xmp:Label", "a.jpg", cull), own("-XMP-xmp:Label", "c.xmp", cull), own("-XMP-xmp:Label", "b.jpg", cull)], ["Red", "Green", ""]);
  await expect("and they are read back", async () => [await chip("Označené"), await chip("Zamítnuté")], ["1", "1"]);

  // Title, description and copyright, written at once where Lightroom Classic reads them.
  const typeText = (sel, v) => js("const e = document.querySelector(arguments[0]); e.focus(); e.value = arguments[1]; e.dispatchEvent(new Event('change', { bubbles: true })); e.blur();", sel, v);
  await mark("a.jpg");
  await press(".marked");
  await expect("the view has a part for the texts", () => js("return [!!document.querySelector('#text-title'), !!document.querySelector('#text-description'), !!document.querySelector('#text-rights'), document.querySelector('#text-title').placeholder]"), [true, true, true, "Bez názvu"]);
  await expect("without a copyright of one's own it points to the settings", () => js("return !document.querySelector('#my-copyright') && !!document.querySelector('.text-actions .link')"), true);
  await typeText("#text-title", "Západ slunce");
  await typeText("#text-description", "Na Sněžce\nv zimě");
  await expect("the title is in the file at once", () => own("-XMP-dc:Title", "a.jpg", cull), "Západ slunce", 20000);
  await expect("and the description, on one line", () => own("-XMP-dc:Description", "a.jpg", cull), "Na Sněžce v zimě", 20000);
  await key("z", { ctrlKey: true });
  await expect("Ctrl+Z takes the description back", () => own("-XMP-dc:Description", "a.jpg", cull), "", 20000);
  await expect("and the field follows", () => js("return document.querySelector('#text-description').value"), "");
  await command("set_settings", { change: { copyright: "© 2027 Martin" } });
  await js("location.reload()");
  await expect("the photos are open again", () => count(".photo"), 3);
  // Just after a reload the keys may not be listened to yet, so select all until all are selected.
  for (let i = 0; i < 50 && (await count(".photo[aria-selected=true]")) < 3; i++) { await js("document.activeElement?.blur()"); await key("a", { ctrlKey: true }); await sleep(200); }
  await expect("several photos show what they share", () => js("return [document.querySelector('#text-title')?.value, document.querySelector('#text-title')?.placeholder]"), ["", "různé"]);
  await js("document.querySelector('#my-copyright').click()");
  await expect("my copyright goes to every selected photo with one click", () => [own("-XMP-dc:Rights", "a.jpg", cull), own("-XMP-dc:Rights", "b.jpg", cull), fs.existsSync(path.join(cull, "c.xmp")) && own("-XMP-dc:Rights", "c.xmp", cull)], ["© 2027 Martin", "© 2027 Martin", "© 2027 Martin"], 20000);
  await expect("the title stays", () => own("-XMP-dc:Title", "a.jpg", cull), "Západ slunce");
  await expect("the button knows it is done", () => js("return document.querySelector('#my-copyright').disabled"), true);
  await shot("texts");
  // The copyright for the whole folder: only photos without one get it.
  await js("document.activeElement?.blur()");
  await key("z", { ctrlKey: true });
  await expect("the copyright is taken back", () => own("-XMP-dc:Rights", "b.jpg", cull), "", 20000);
  await key("Escape");
  await mark("a.jpg");
  await press(".marked");
  await typeText("#text-rights", "© Jana");
  await expect("one photo has a copyright of its own", () => own("-XMP-dc:Rights", "a.jpg", cull), "© Jana", 20000);
  await key("Escape");
  await clickStart("Opravit složku");
  await until("Co se změní");
  await js("document.querySelector('.fix-opt[data-fix=rights] input').click()");
  await expect("the photos without a copyright are listed with the text", () => js("return [...document.querySelectorAll('.fix .item')].map((i) => i.innerText.replace(/\\s+/g, ' ').trim())"), ["b.jpg © 2027 Martin", "c © 2027 Martin"]);
  await shot("fix-rights");
  await click("Uložit 2 fotky");
  await expect("they get it, the other keeps its own", () => [own("-XMP-dc:Rights", "a.jpg", cull), own("-XMP-dc:Rights", "b.jpg", cull), own("-XMP-dc:Rights", "c.xmp", cull)], ["© Jana", "© 2027 Martin", "© 2027 Martin"], 20000);
  await key("Escape");

  // The filter panel counts with the other filters on; a second click takes a value away.
  const fpCount = (k, v) => js(`return document.querySelector('.fp [data-filter=${k}][data-value="${v}"] .fp-n')?.innerText`);
  await expect("the panel counts stars as 'or more'", async () => [await fpCount("stars", "0"), await fpCount("stars", "1"), await fpCount("stars", "3"), await fpCount("stars", "5")], ["1", "2", "1", "0"]);
  await expect("and labels", async () => [await fpCount("label", "red"), await fpCount("label", "green"), await fpCount("label", "-")], ["1", "1", "1"]);
  await filterBy("label", "red");
  await expect("counts follow the other filters", async () => [await fpCount("stars", "1"), await fpCount("stars", "0"), await fpCount("label", "green")], ["1", "0", "1"]);
  await js("document.querySelector('.fp [data-filter=label][data-value=red]').click()");
  await expect("a second click takes the value away", async () => [await count(".photo"), await count(".pill"), await count(".fp-val.on")], [3, 0, 0]);
  await js("document.querySelector('.fp [data-group=stars] .fp-head').click()");
  await expect("a group of the panel folds, and that is remembered", async () => [await count(".fp [data-group=stars].closed"), (await command("set_settings", { change: {} })).ok?.closedParts.includes("f:stars")], [1, true]);
  await js("document.querySelector('.fp [data-group=stars] .fp-head').click()");
  await expect("and opens again", () => count(".fp [data-filter=stars]"), 6);

  // The left side: folders and filters share it, the line between them moves, both fold.
  const sideH = (sel) => js("return Math.round(document.querySelector(arguments[0]).getBoundingClientRect().height)", sel);
  const folders0 = await sideH(".folders-part");
  await js(`const s = document.querySelector('.side-split'), r = s.getBoundingClientRect(), x = r.x + 50;
    const at = (type, y) => s.dispatchEvent(new PointerEvent(type, { bubbles: true, button: 0, pointerId: 1, clientX: x, clientY: y }));
    at("pointerdown", r.y + 2); at("pointermove", r.y + 82); at("pointerup", r.y + 82);`);
  check((await sideH(".folders-part")) > folders0 + 40, "the line between folders and filters can be dragged");
  await expect("and the split is remembered", async () => (await command("set_settings", { change: {} })).ok.sideSplit > 0.42, true);
  await js("document.querySelector('.side-split').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  await expect("a double click gives the usual split back", async () => (await command("set_settings", { change: {} })).ok.sideSplit, 0.42);
  await js("document.querySelector('.folders-part .side-title').click()");
  await expect("the folders fold, and the filters get the room", async () => [await count(".folders-part .tree:not([hidden])"), await count(".side-split"), (await command("set_settings", { change: {} })).ok.closedParts.includes("s:folders")], [0, 0, true]);
  await js("document.querySelector('.folders-part .side-title').click()");
  await expect("and open again", () => count(".folders-part .tree:not([hidden])"), 1);
  const sideW = () => js("return Math.round(document.querySelector('aside').getBoundingClientRect().width)");
  const side0 = await sideW();
  await js(`const s = document.querySelector('.side-edge'), r = s.getBoundingClientRect(), y = r.y + 200;
    const at = (type, x) => s.dispatchEvent(new PointerEvent(type, { bubbles: true, button: 0, pointerId: 1, clientX: x, clientY: y }));
    at("pointerdown", r.x + 2); at("pointermove", r.x + 62); at("pointerup", r.x + 62);`);
  await expect("the left side gets wider by dragging its edge", async () => (await sideW()) - side0, 60);
  await expect("and its width is remembered", async () => (await command("set_settings", { change: {} })).ok.sideWidth, side0 + 60);
  await js("document.querySelector('.side-edge').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  await expect("a double click gives the usual width back", sideW, side0);

  // Settings: sections, what stands under thumbnails, what a double click does.
  await js("[...document.querySelectorAll('.brand .icon')].pop().click()");
  await until("Pod náhledy");
  await expect("settings have sections", () => js("return [...document.querySelectorAll('.set-nav button')].map((b) => b.innerText)"), ["Obecné", "Prohlížení", "Mapa", "Klíčová slova", "Copyright", "Ukládání a čas", "O aplikaci"]);
  check(!(await js("return document.querySelector('dialog').innerText")).includes("[object"), "the version of the app is shown as text");
  await js("const s = document.querySelector('dialog .set-select:not(.dc-select)'); s.value = 'date'; s.dispatchEvent(new Event('change'))");
  await js("const s = document.querySelector('dialog .dc-select'); s.value = 'open'; s.dispatchEvent(new Event('change'))");
  await expect("both are remembered", async () => { const s = (await command("set_settings", { change: {} })).ok; return [s.thumbInfo, s.doubleClick]; }, ["date", "open"]);
  await js("document.querySelector('dialog').close()");
  await tab("view");
  await expect("thumbnails show the date instead of the exposure", () => js("const l = [...document.querySelectorAll('.photo .state')].map((e) => e.innerText); return l.length > 0 && l.every((x) => !x.includes('ISO')) && l.some((x) => /\\d/.test(x))"), true);
  await command("set_settings", { change: { thumbInfo: "exposure", doubleClick: "loupe" } });
  await js("location.reload()");
  await expect("the photos are back", async () => (await count(".photo .state")) > 0, true);

  // The list: stars in a column, keys, the large view, the menu, and an order that survives a restart.
  for (let i = 0; i < 50 && !(await count(".lrow")); i++) { await key("l"); await sleep(200); }
  await expect("the list shows the stars of each photo", () => js("return [...document.querySelectorAll('.lrow')].map((r) => (r.querySelector('.name').innerText + ' ' + r.querySelector('[data-col=rating]').innerText).trim())"), ["a.jpg ★★★★", "b.jpg", "c ★★"]);
  await sortBy("rating");
  await expect("the most stars come first", () => names(), ["a.jpg", "c", "b.jpg"]);
  await js("location.reload()");
  await expect("the list and its order stay after a restart", async () => [await count(".list-head"), await names(), await js("return document.querySelector('.sort select')?.value")], [1, ["a.jpg", "c", "b.jpg"], "rating"]);
  await mark("a.jpg");
  await press(".marked");
  await key("ArrowDown");
  await expect("arrows go down the list", () => js("return [...document.querySelectorAll('.lrow[aria-selected=true]')].map((r) => r.querySelector('.name').innerText)"), ["c"]);
  await key("3");
  await expect("a key gives stars in the list too", () => js("return document.querySelector('.lrow[aria-selected=true] [data-col=rating]').innerText.trim()"), "★★★");
  await key("z", { ctrlKey: true });
  await expect("and Ctrl+Z takes them back", () => js("return document.querySelector('.lrow[aria-selected=true] [data-col=rating]').innerText.trim()"), "★★");
  await js("document.querySelector('.lrow[aria-selected=true]').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  await expect("a double click opens the photo large", () => js("return document.querySelector('.loupe-text b')?.innerText"), "c");
  await js("document.querySelector('dialog.loupe').close()");
  await js("const e = document.querySelector('.lrow'), r = e.getBoundingClientRect(); e.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: r.x + 80, clientY: r.y + 10, button: 2 }))");
  await expect("a row has the menu of a photo", () => count(".menu"), 1);
  await expect("the menu offers to choose an editor while there is none", () => js("return [...document.querySelectorAll('.menu button')].some((b) => b.innerText.includes('Upravit v… (vybrat program)'))"), true);
  await key("Escape");

  // Editing in a program of one's own choice: Ctrl+E, the button, a double click; of RAW + JPG the raw file goes by default.
  const editorOut = path.join(dir, "edited.txt");
  const editor = path.join(dir, win ? "editor.cmd" : "editor.sh");
  fs.writeFileSync(editor, win ? `@echo %* > "${editorOut}"\r\n` : `#!/bin/sh\nprintf '%s\\n' "$@" > '${editorOut}'\n`, { mode: 0o755 });
  const edited = async () => {
    for (const end = Date.now() + 10000; Date.now() < end; await sleep(100)) {
      const got = fs.existsSync(editorOut) && fs.readFileSync(editorOut, "utf8").match(/\b\w+\.(ORF|jpg)\b/g);
      if (got) return fs.rmSync(editorOut), got.sort();
    }
    return null;
  };
  await command("set_settings", { change: { editor } });
  await js("location.reload()");
  await expect("the list is back", () => names(), ["a.jpg", "c", "b.jpg"]);
  await mark("c");
  await press(".marked");
  await key("e", { ctrlKey: true });
  check(JSON.stringify(await edited()) === JSON.stringify(["c.ORF"]), "Ctrl+E opens the raw file of a pair in the editor");
  await expect("the button says where it edits", () => js("const b = document.querySelector('#edit-top'); b.dispatchEvent(new PointerEvent('pointerenter')); return b.title"), "Upravit v editor (Ctrl+E)");
  await js("[...document.querySelectorAll('.brand .icon')].pop().click()");
  await until("Pod náhledy");
  await click("Prohlížení");
  await expect("the settings show the chosen editor", () => js("return document.querySelector('dialog .editor-name')?.innerText"), "editor");
  await shot("editor-settings");
  await js("[...document.querySelectorAll('dialog label.check')].find((l) => l.innerText.includes('RAW + JPG')).querySelector('input').click()");
  await js("const s = document.querySelector('dialog .dc-select'); s.value = 'edit'; s.dispatchEvent(new Event('change'))");
  await expect("both are remembered", async () => { const s = (await command("set_settings", { change: {} })).ok; return [s.editRaw, s.doubleClick]; }, [false, "edit"]);
  await js("document.querySelector('dialog').close()");
  await js("document.querySelector('.lrow[aria-selected=true]').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  check(JSON.stringify(await edited()) === JSON.stringify(["c.jpg"]), "a double click opens the JPEG in the editor when the settings say so");
  check(!(await count("dialog.loupe")), "and no large view opens");
  await key("a", { ctrlKey: true });
  await expect("the preview offers to edit all selected", () => js("return document.querySelector('.edit-cap')?.innerText.trim()"), "Upravit 3");
  await shot("edit-button");
  await js("document.querySelector('#edit-top').click()");
  check(JSON.stringify(await edited()) === JSON.stringify(["a.jpg", "b.jpg", "c.jpg"]), "the Edit button opens all selected photos");
  await until("3 fotky se otevírají v editor");
  await command("set_settings", { change: { editor: path.join(dir, "gone.exe") } });
  await js("location.reload()");
  await expect("the list is back", () => names(), ["a.jpg", "c", "b.jpg"]);
  await mark("c");
  await press(".marked");
  await key("e", { ctrlKey: true });
  await until("gone se nespustil");
  await click("Zrušit");
  await command("set_settings", { change: { editor: "", editRaw: true, doubleClick: "loupe" } });
  await js("location.reload()");
  await expect("the list is back", () => names(), ["a.jpg", "c", "b.jpg"]);
  await mark("c");
  await press(".marked");
  await js("document.body.style.setProperty('--panel-w', '720px')");
  await expect("a narrow list keeps the name and drops other columns", () => js("const c = [...document.querySelectorAll('.list-head .col')].map((c) => c.dataset.col); return [c.includes('name'), c.includes('taken'), c.length < 7]"), [true, true, true]);
  await js("document.body.style.setProperty('--panel-w', (arguments[0] || 372) + 'px')", (await command("set_settings", { change: {} })).ok?.panelWidth);
  await sortBy("name");
  await key("g");
  await expect("the grid is back", async () => [await count(".list-head"), await names()], [0, ["a.jpg", "b.jpg", "c"]]);

  // The path: the folder above opens, its arrow goes back down.
  await js("[...document.querySelectorAll('.crumbs .crumb')].pop().click()");
  await expect("a part of the path opens that folder", () => js("return document.querySelector('.crumbs h1').innerText"), path.basename(dir));
  await js("document.querySelector('.crumbs .crumb-arrow.down').click()");
  await expect("its arrow lists the folders inside", () => js("return [...document.querySelectorAll('.menu button')].map((b) => b.innerText.trim()).includes('Cull')"), true);
  await js("[...document.querySelectorAll('.menu button')].find((b) => b.innerText.trim() === 'Cull').click()");
  await expect("and opens one", async () => [await js("return document.querySelector('.crumbs h1').innerText"), await count(".photo")], ["Cull", 3]);

  // The preview: it follows the selection, its height changes by keys and comes back by a double click.
  await mark("b.jpg");
  await press(".marked");
  await expect("the preview follows the selection", () => js("return [document.querySelector('.preview-cap b')?.innerText, document.querySelector('#panel .preview-box img')?.naturalWidth > 0]"), ["b.jpg", true]);
  await js("document.querySelector('.preview-grip').focus()");
  await key("ArrowDown");
  await key("ArrowDown");
  await expect("the preview gets taller, and that is remembered", async () => (await command("set_settings", { change: {} })).ok?.previewHeight, 308);
  await js("document.querySelector('.preview-grip').dispatchEvent(new MouseEvent('dblclick', { bubbles: true }))");
  await expect("a double click gives the usual height back", async () => (await command("set_settings", { change: {} })).ok?.previewHeight, 260);
  await key("Escape");
  // Rejected photos go to the trash.
  await chipClick("Zamítnuté");
  await expect("the rejected photo is shown alone", () => names(), ["b.jpg"]);
  await key("a", { ctrlKey: true });
  await key("Delete");
  await until("Smazat fotku?");
  await shot("delete");
  await click("Přesunout do koše");
  await until("Fotka je v koši.");
  const bin = path.join(dir, "config", "trash");
  await expect("the photo is in the trash, not in the folder", () => [fs.existsSync(path.join(cull, "b.jpg")), fs.existsSync(path.join(bin, "b.jpg"))], [false, true]);
  // A keyword renamed in all photos of the folder.
  await chipClick("Vše");
  await key("a", { ctrlKey: true });
  await look(".keywords input", "Místa > Praha");
  await key("Enter");
  await expect("both photos get the keyword", () => js("return [...document.querySelectorAll('.chip.kw')].map((c) => c.innerText.replace(/\\s+/g, ' ').trim())"), ["Místa › Praha"]);
  await js("document.querySelector('.chip.kw').dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 1000, clientY: 400 }))");
  await click("Přejmenovat ve 2 fotkách složky…");
  await until("Nový název");
  await look("dialog.new-folder input", "Místa > Hlavní město");
  await click("Přejmenovat");
  await expect("the keyword has the new name in the photos", () => js("return [...document.querySelectorAll('.chip.kw')].map((c) => c.innerText.replace(/\\s+/g, ' ').trim())"), ["Místa › Hlavní město"]);
  await expect("and in the library", async () => { const k = (await command("set_settings", { change: {} })).ok.keywords; return [k.includes("Místa|Hlavní město"), k.includes("Místa|Praha")]; }, [true, false]);
  await expect("the new name is written at once", () => own("-XMP-lr:HierarchicalSubject", "a.jpg", cull), "Místa|Hlavní město", 30000);
  await expect("the writing is over", async () => (await text()).includes("Zapisuji"), false, 60000);
  // Folders get another name, or go to the trash.
  await js(`${folderRow(cull)}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 60, clientY: 200 }))`);
  await click("Přejmenovat složku…");
  await until("Oblíbené a časová pásma");
  await look("dialog.new-folder input", "Výběr 2026");
  await click("Přejmenovat");
  const renamed = path.join(dir, "Výběr 2026");
  await expect("the folder has the new name", () => [fs.existsSync(cull), fs.existsSync(path.join(renamed, "a.jpg"))], [false, true]);
  await expect("it stays a favorite and stays open", async () => [(await command("set_settings", { change: {} })).ok.favorites.includes(renamed), await js("return document.querySelector('#main h1').innerText")], [true, "Výběr 2026"]);
  await js(`${folderRow(renamed)}.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: 60, clientY: 200 }))`);
  await click("Smazat složku…");
  await until("Smazat složku Výběr 2026?");
  await click("Přesunout do koše");
  await expect("the folder is in the trash", () => [fs.existsSync(renamed), fs.existsSync(path.join(bin, "Výběr 2026"))], [false, true]);
  await expect("and not a favorite anymore", async () => (await command("set_settings", { change: {} })).ok.favorites.includes(renamed), false);

  // The overview of the archive: what is missing in each year and month, a click away.
  await command("set_settings", { change: { favorites: [archive], subfolders: false, watch: ["point", "zone"] } });
  await command("open_folder", { path: archive, subfolders: false });
  await js("location.reload()");
  await sleep(500);
  await expect("the check is a button next to help and settings", () => js("return [...document.querySelectorAll('.brand .icon')].map((b) => b.getAttribute('aria-label'))"), ["Kontrola archivu", "Nápověda (F1)", "Nastavení"]);
  await tab("overview");
  await until("Aktuální", 60000);
  await expect("it shows neither filters nor the panel", () => js("return [document.querySelector('.fp').hidden, document.querySelector('#panel').hidden]"), [true, true]);
  const rows = () => js("return [...document.querySelectorAll('.archive-table tbody tr')].map((r) => [...r.cells].map((c) => c.innerText.trim() || (c.querySelector('.ok-n') ? '✓' : '')).join(' | '))");
  await expect("the overview sums years and hides complete months", rows, ["Archive | 456 | 453 | 3", "2019 | 453 | 450 | ✓", "2020 | 3 | 3 | 3"]);
  await js("document.querySelector('.archive-table .twist[aria-expanded=false]').click()");
  await expect("a year unfolds into its months", rows, ["Archive | 456 | 453 | 3", "2019 | 453 | 450 | ✓", "2019-07 | 451 | 450 | ✓", "2020 | 3 | 3 | 3"]);
  await js("document.querySelector('#only-missing').click()");
  await expect("complete months can be shown too", async () => (await rows()).some((r) => r.startsWith("2019-08 | 2 | ✓ | ✓")), true);
  await js("document.querySelector('#only-missing').click()");
  await js("document.querySelector('.watch input[data-watch=rights]').click()");
  await expect("what to watch is chosen there and remembered", async () => [await js("return [...document.querySelectorAll('.archive-table th')].map((c) => c.innerText.trim())"), (await command("set_settings", { change: {} })).ok?.watch], [["Složka", "Fotky", "Bez polohy", "Bez pásma", "Bez copyrightu"], ["point", "zone", "rights"]]);
  // Without a copyright, 2019-08 is no longer complete.
  await expect("a column for the copyright", rows, ["Archive | 456 | 453 | 3 | 456", "2019 | 453 | 450 | ✓ | 453", "2019-07 | 451 | 450 | ✓ | 451", "2019-08 | 2 | ✓ | ✓ | 2", "2020 | 3 | 3 | 3 | 3"]);
  await shot("archive");
  await js("[...document.querySelectorAll('.archive-table tr')].find((r) => r.cells[0].innerText.trim() === '2019-07').querySelector('button.n').click()");
  await expect("a click opens the month with its photos without a position", async () => [await count(".overview"), await js("return document.querySelector('#main h1').innerText"), await js("return [...document.querySelectorAll('.pill')].map((p) => p.innerText.trim())"), await chip("Bez polohy")], [0, "2019-07", ["Chybí: Poloha"], "450"]);
  await expect("the status line counts what is watched", () => js("return [...document.querySelectorAll('.status-bar .sb-missing button')].map((b) => b.dataset.missing)"), ["point", "rights"]);
  // Only the rows near the view are made; scrolling and keys still reach every photo.
  const made = await count(".photo");
  check(made > 0 && made < 300, `a large folder makes only the photos in view (${made} of 450)`);
  await js("const g = document.querySelector('.grid'); g.scrollTop = g.scrollHeight");
  await expect("the last photo appears at the end", () => js("return [...document.querySelectorAll('.photo .name')].some((n) => n.innerText === 'IMG_0449.jpg')"), true);
  await js("const g = document.querySelector('.grid'); g.scrollTop = 0");
  await expect("and the first at the start", () => js("return document.querySelector('.photo .name').innerText"), "IMG_0000.jpg");
  await press(".photo");
  for (let i = 0; i < 40; i++) await key("ArrowDown");
  await expect("arrow keys go past the rows that were made", () => js("const s = document.querySelector('.photo[aria-selected=true]'); const g = document.querySelector('.grid').getBoundingClientRect(), r = s?.getBoundingClientRect(); return !!s && r.top >= g.top - 1 && r.bottom <= g.bottom + 1 && s.querySelector('.name').innerText >= 'IMG_0040'"), true);
  await key("a", { ctrlKey: true });
  await expect("Ctrl+A selects all of them", () => js("return document.querySelector('#panel').innerText.includes('450')"), true);
  await shot("large-folder");
  await key("Escape");
  // The overview covers the open folder: only this month now, and it has no keywords.
  await tab("overview");
  await expect("the check follows the open folder", rows, ["2019-07 | 451 | 450 | ✓ | 451"], 60000);
  await shot("overview-month");
  // A folder clicked in the tree is covered with its subfolders; its name in the check opens it with them.
  await js("[...document.querySelectorAll('.dir .name')].find((b) => b.innerText.trim() === 'Archive').click()");
  await expect("the check covers the archive", async () => (await rows())[0], "Archive | 456 | 453 | 3 | 456", 60000);
  await js("document.querySelector('.archive-table .folder-link').click()");
  await expect("its name opens the archive with all its photos", async () => [await js("return document.querySelector('#main h1').innerText"), await chip("Vše")], ["Archive", "456"]);
  // A filter saved under a name comes back with a click.
  await expect("what the archive lacks is offered once it is read", () => count(".fp-val[data-filter=missing][data-value=point]"), 1, 60000);
  await filterBy("missing", "point");
  await click("Uložit filtr");
  await look("dialog.new-folder input", "Bez polohy");
  await js("document.querySelector('dialog.new-folder form').requestSubmit()");
  await expect("the filter is saved", async () => (await command("set_settings", { change: {} })).ok.savedFilters?.map((f) => [f.name, f.values.missing]), [["Bez polohy", "point"]]);
  await click("Zrušit filtry");
  await expect("without it all photos are back", () => chip("Vše"), "456");
  await js("[...document.querySelectorAll('.saved-filters button')].find((b) => b.innerText === 'Bez polohy').click()");
  await expect("a click on the saved filter puts it back", () => js("return [...document.querySelectorAll('.chips .pill')].map((p) => p.innerText.trim())"), ["Chybí: Poloha"]);
  await shot("saved-filter");
  await key("Escape");
  check(fs.readdirSync(path.join(dir, "config", "cache", "facts")).some((f) => f.endsWith(".json")), "what was read is kept for the next start");
  // Videos: their length on the thumbnail, details, filters, running through by the mouse and playing.
  await command("open_folder", { path: films, subfolders: false });
  await js("location.reload()");
  await until("IMG_0001");
  await tab("view");
  await expect("a video shows its length on the thumbnail", () => js("return [...document.querySelectorAll('.photo .vlen span')].map((e) => e.innerText).sort()"), ["0:01", "0:01"]);
  await expect("videos can be filtered by frame rate, codec and HDR", () => js("const l = [...document.querySelectorAll('.fp .fp-head span')].map((s) => s.innerText); return ['Snímky za sekundu', 'Kodek', 'HDR'].every((k) => l.includes(k))"), true);
  await filterBy("codec", "HEVC");
  await expect("the codec filter finds the iPhone video", () => names(), ["IMG_0001.MOV"]);
  await key("Escape");
  await press(".photo");
  const detail = (k) => js("const d = [...document.querySelectorAll('.details dt')].find((d) => d.innerText === arguments[0]); return d?.nextElementSibling.innerText", k);
  await expect("the details tell codec, HDR and frame rate", async () => [await detail("Kodek"), await detail("Snímky za sekundu"), await detail("Délka")], ["HEVC · HDR", "60 fps", "1 s (0:01)"]);
  await expect("the preview plays the video, or says why it cannot", () => js("return !!document.querySelector('#panel .preview-box video, #panel .preview-box .no-play')"), true);
  await js("document.querySelector('.pill .x').click()");
  await expect("without the filter both are back", () => count(".photo"), 2);
  // Playing needs a decoder of the system: the window plays the video or says why it cannot.
  const played = async () => {
    for (const end = Date.now() + 15000; Date.now() < end; await sleep(200)) {
      const r = await js("const v = document.querySelector('.loupe-pic video'), n = document.querySelector('.loupe-pic .no-play'); return n ? 'no: ' + n.innerText.replace(/\\s+/g, ' ') : v?.videoWidth > 0 ? 'plays ' + v.videoWidth + 'x' + v.videoHeight + ' ' + Math.round(v.duration) + ' s' : ''");
      if (r) return r;
    }
    return "";
  };
  for (const name of ["camera", "IMG_0001"]) {
    await mark(name);
    await press(".marked");
    await key(" ");
    const r = await played();
    console.log(`      ${name}: ${r}`);
    check(r.startsWith("plays 64x48 1 s") || (r.startsWith("no: ") && r.includes("Otevřít v přehrávači")), `the loupe plays ${name} or says why not`);
    if (name === "IMG_0001" && r.startsWith("no: ") && win) check(r.includes("Získat rozšíření HEVC"), "on Windows it offers the HEVC extension");
    await shot("video-" + name);
    await key(" ");
  }
  // The mouse over a video runs through it; a video that cannot play is left alone after the first try.
  await mark("camera");
  const enter = () => js(`const p = document.querySelector('.marked .pic'), r = p.getBoundingClientRect();
    p.dispatchEvent(new PointerEvent('pointerenter', { clientX: r.x + r.width * 0.8, clientY: r.y + 10 }));`);
  await enter();
  const scrubState = () => js("const v = document.querySelector('.marked .pic video.scrub'); return v ? (v.classList.contains('on') ? 'frames at ' + v.currentTime.toFixed(2) : 'loading') : 'gave up'");
  let scrub = "loading";
  for (const end = Date.now() + 15000; scrub === "loading" && Date.now() < end; await sleep(200)) scrub = await scrubState();
  console.log("      running through:", scrub);
  check(scrub.startsWith("frames at 0.") || scrub === "gave up", "the mouse runs through a video, or it stays a picture");
  await js("document.querySelector('.marked .pic').dispatchEvent(new PointerEvent('pointerleave'))");
  await expect("and goes away with it", () => count(".marked .pic video"), 0);
} catch (e) {
  check(false, e.message);
  if (page) await shot("error").catch(() => {});
} finally {
  await page?.close();
  github.close();
  await sleep(1000);
  try {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 });
  } catch (e) {
    // WebView2 may hold its files a little longer.
    console.log("left behind:", dir, e.code);
  }
}
process.exit();
