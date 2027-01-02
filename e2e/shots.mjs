// Takes the screenshots of the README from made-up photos, in the real window.
// Usage: node e2e/shots.mjs <path to the executable>   (needs Python with Pillow and ExifTool)
// Writes docs/screenshots/*.png. The map needs the network, so CI takes them.
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { spawn, spawnSync } from "node:child_process";

const [app] = process.argv.slice(2);
const dir = path.join(os.tmpdir(), "Shotcase demo");
fs.rmSync(dir, { recursive: true, force: true });
fs.mkdirSync(dir);
const out = path.resolve("docs/screenshots");
fs.mkdirSync(out, { recursive: true });
const exiftool = process.env.E2E_EXIFTOOL ? path.resolve(process.env.E2E_EXIFTOOL) : process.env.EXIFTOOL ?? "exiftool";
const python = process.env.PYTHON ?? (process.platform === "win32" ? "python" : "python3");
const paints = path.join(dir, "paints");
const made = spawnSync(python, [path.resolve("scripts/demo-photos.py"), paints], { encoding: "utf8" });
if (made.status) throw Error(`demo-photos: ${made.error ?? made.stderr}`);

const root = path.join(dir, "Pictures");
const tag = (file, tags) => {
  const args = path.join(dir, "args.txt");
  fs.writeFileSync(args, ["-q", "-overwrite_original", ...tags].join("\n") + "\n");
  const r = spawnSync(exiftool, ["-@", args, file], { encoding: "utf8" });
  if (r.status) throw Error(`exiftool: ${r.error ?? r.stderr}`);
};
// A trip to the Alps and Lake Garda, partly placed, with keywords and stars.
const trip = path.join(root, "2026", "2026-07 Alps");
const home = path.join(root, "2026", "2026-05 Home");
const sea = path.join(root, "2025", "2025-09 Croatia");
for (const d of [trip, home, sea]) fs.mkdirSync(d, { recursive: true });
const places = [[46.5580, 11.7600], [46.6220, 11.9200], [46.0200, 10.9500], [45.6400, 10.6800], [46.4300, 11.8500]];
const kinds = ["mountains", "lake", "forest", "hills", "sunset", "dusk"];
let n = 0;
for (const [k, kind] of kinds.entries()) for (let j = 0; j < 3; j++) {
  const name = `P70${String(1000 + n).slice(1)}.JPG`, file = path.join(trip, name);
  fs.copyFileSync(path.join(paints, `${kind}-${j}.jpg`), file);
  const time = `2026:07:${String(12 + k).padStart(2, "0")} ${String(9 + j * 3).padStart(2, "0")}:${String(10 + n).padStart(2, "0")}:00`;
  const tags = [`-DateTimeOriginal=${time}`, "-Make=OM Digital Solutions", "-Model=OM-1", "-LensModel=M.12-40mm F2.8 PRO", `-ExposureTime=1/${[250, 500, 125, 60][n % 4]}`, `-FNumber=${[5.6, 8, 4, 11][n % 4]}`, `-ISO=${[200, 400, 800, 1600][n % 4]}`, `-FocalLength=${[12, 17, 25, 40][n % 4]}`];
  if (n < 12) tags.push("-OffsetTimeOriginal=+02:00");
  if (n < 9) {
    const [la, lo] = places[n % places.length];
    tags.push(`-GPSLatitude=${la + j * 0.01}`, "-GPSLatitudeRef=N", `-GPSLongitude=${lo + j * 0.01}`, "-GPSLongitudeRef=E");
  }
  tags.push(`-XMP-xmp:Rating=${[5, 3, 0, 4, 0, 2][n % 6]}`);
  if (n % 3 === 0) tags.push("-XMP-dc:Subject=Mountains", "-XMP-lr:HierarchicalSubject=Places|Alps|Dolomites");
  if (kind === "lake") tags.push("-XMP-dc:Subject=Lake", "-XMP-lr:HierarchicalSubject=Nature|Lake");
  tag(file, tags);
  n++;
}
for (const [i, kind] of ["forest", "hills", "sea"].entries()) for (let j = 0; j < 3; j++) {
  const file = path.join(i === 2 ? sea : home, `IMG_${4100 + i * 3 + j}.JPG`);
  fs.copyFileSync(path.join(paints, `${kind}-${j}.jpg`), file);
  tag(file, [`-DateTimeOriginal=${i === 2 ? "2025:09:0" + (j + 3) : "2026:05:1" + j} 17:2${j}:00`, "-OffsetTimeOriginal=+02:00", "-Make=Apple", "-Model=iPhone 17 Pro", "-ISO=64", "-FNumber=1.8",
    "-GPSLatitude=" + (i === 2 ? 43.51 + j * 0.02 : 50.08), "-GPSLatitudeRef=N", "-GPSLongitude=" + (i === 2 ? 16.44 + j * 0.02 : 14.42), "-GPSLongitudeRef=E"]);
}

const config = path.join(dir, "config");
fs.mkdirSync(config);
const settings = (dark) => ({ language: "en", dark, defaultZone: "Europe/Prague", homeAsked: true, authorAsked: true, tourShown: true, checkUpdates: false, favorites: [trip, home, sea], folder: trip, mode: "view", thumbSize: 190 });
fs.writeFileSync(path.join(config, "config.json"), JSON.stringify(settings(false)));
const env = { ...process.env, PHOTOTOOLS_DIR: config };
const win = process.platform === "win32";
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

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
    png: async () => {
      await call("Emulation.setDeviceMetricsOverride", { width: 1360, height: 860, deviceScaleFactor: 1, mobile: false });
      await sleep(800);
      return (await call("Page.captureScreenshot", { format: "png" })).data;
    },
    close: async () => {
      socket.close();
      spawnSync("taskkill", ["/pid", String(child.pid), "/t", "/f"]);
    },
  };
}


let page;
const js = (script, ...args) => page.run(script, args);
const text = () => js("return document.body?.innerText ?? ''");
async function until(what, ms = 30000) {
  for (const end = Date.now() + ms; Date.now() < end; await sleep(100)) if ((await text()).includes(what)) return;
  throw Error(`"${what}" did not appear:\n${await text()}`);
}
async function command(name, args = {}) {
  await js("window.__r = null; window.__TAURI__.core.invoke(arguments[0], arguments[1]).then((ok) => (window.__r = { ok }), (err) => (window.__r = { err }))", name, args);
  for (;; await sleep(20)) { const r = await js("return window.__r"); if (r) return r; }
}
async function shot(name, wait = 1500) {
  await sleep(wait);
  fs.writeFileSync(path.join(out, `${name}.png`), Buffer.from(await page.png(), "base64"));
  console.log("shot  " + name);
}
const select = (names) => js(`const want = arguments[0];
  [...document.querySelectorAll('.photo')].filter((p) => want.includes(p.querySelector('.name').textContent.trim())).forEach((e, i) => {
    const r = e.getBoundingClientRect(), p = { bubbles: true, button: 0, ctrlKey: i > 0, clientX: r.x + r.width / 2, clientY: r.y + r.height / 2 };
    e.dispatchEvent(new PointerEvent("pointerdown", p)); window.dispatchEvent(new PointerEvent("pointerup", p));
  });`, names);

try {
  page = await (win ? devtools() : webdriver());
  // Sets the size of the page on Windows before anything is laid out.
  await page.png();
  await js("location.reload()");
  await until("P70");
  await select(["P70003.JPG"]);
  await shot("view", 3000);
  // Filters with two values at once.
  await js("document.querySelector(`.fp [data-filter=stars][data-value='3']`)?.click()");
  await sleep(400);
  for (const word of ["Mountains", "Lake"]) { await js("[...document.querySelectorAll('.fp [data-filter=keyword]')].find((b) => b.innerText.includes(arguments[0]))?.click()", word); await sleep(400); }
  await shot("filters");
  await js("[...document.querySelectorAll('button')].find((b) => b.innerText.trim() === 'Clear filters')?.click()");
  // The date and time of the selected photos; the panel scrolls to it.
  await select(["P70012.JPG", "P70013.JPG", "P70014.JPG"]);
  await js("document.querySelector('.time-part')?.scrollIntoView({ block: 'start' })");
  await shot("time");
  await select(["P70009.JPG", "P70010.JPG"]);
  await js("document.querySelector('.part.place')?.scrollIntoView({ block: 'start' })");
  await shot("position", 5000);
  // Fixing the whole folder, with every change listed before saving.
  await js("document.querySelector('#fix-folder').click()");
  await until("What will change");
  await shot("fix-folder", 2500);
  await js("[...document.querySelectorAll('.fix-head button')].pop().click()");
  await command("open_folder", { path: root, subfolders: false });
  await command("set_settings", { change: { folder: root, mode: "overview" } });
  await js("location.reload()");
  await until("2026-07 Alps");
  await js("const c = [...document.querySelectorAll('label')].find((l) => l.innerText.includes('Only folders'))?.querySelector('input'); if (c?.checked) c.click()");
  await shot("overview", 2500);
  await command("open_folder", { path: trip, subfolders: false });
  await command("set_settings", { change: { folder: trip } });
  // The dark theme takes the colours of Lightroom.
  await command("set_settings", { change: { dark: true, mode: "view" } });
  await js("location.reload()");
  await until("P70");
  await select(["P70000.JPG", "P70001.JPG", "P70002.JPG", "P70003.JPG", "P70004.JPG"]);
  await js("document.querySelector('.part.place')?.scrollIntoView({ block: 'start' })");
  await shot("position-dark", 5000);
} finally {
  await page?.close();
  fs.rmSync(dir, { recursive: true, force: true });
}
