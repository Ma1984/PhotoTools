// Drives the real application window.
// Usage: node e2e/run.mjs <path to the executable>
import fs from "node:fs";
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
    const r = spawnSync(exiftool, ["-q", "-overwrite_original", ...tags, to], { encoding: "utf8" });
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
const mixed = path.join(dir, "Photos", "Prague");
fs.mkdirSync(mixed);
put("thumb.jpg", mixed, "january.jpg", "-DateTimeOriginal=2026:01:15 12:00:00");
put("thumb.jpg", mixed, "july.jpg", at(0));
put("thumb.jpg", mixed, "placed.jpg", at(1), "-GPSLatitude=50.0875", "-GPSLatitudeRef=N", "-GPSLongitude=14.4214", "-GPSLongitudeRef=E");
const snapshot = (d) => Object.fromEntries(fs.readdirSync(d).sort().map((f) => [f, fs.readFileSync(path.join(d, f)).toString("base64")]));
const before = JSON.stringify(snapshot(trip));

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const env = { ...process.env, PHOTOTOOLS_DIR: path.join(dir, "config") };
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
async function click(label) {
  const done = await js("const b = [...document.querySelectorAll('button')].filter((b) => b.innerText.trim() === arguments[0]).pop(); if (!b || b.disabled) return false; b.click(); return true", label);
  if (!done) throw Error(`cannot click "${label}":\n${await text()}`);
}
function check(ok, what) {
  console.log((ok ? "ok    " : "FAIL  ") + what);
  if (!ok) process.exitCode = 1;
}

const count = (selector) => js("return document.querySelectorAll(arguments[0]).length", selector);
const chip = (label) => js("return [...document.querySelectorAll('.chip')].find((c) => c.innerText.startsWith(arguments[0]))?.innerText.match(/\\d+/)?.[0]", label);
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
// The first photo whose name starts like this.
const mark = (name) => js("document.querySelectorAll('.marked').forEach((e) => e.classList.remove('marked')); [...document.querySelectorAll('.photo')].find((p) => p.querySelector('.name').innerText.startsWith(arguments[0])).classList.add('marked')", name);

try {
  page = await (win ? devtools() : webdriver());
  await until("PhotoTools");
  await click("EN");
  await click("Light");
  await until("Every photo with its time zone");
  await shot("welcome");

  if (process.env.EXIFTOOL) await command("set_settings", { change: { exiftool } });
  await command("open_folder", { path: trip, subfolders: false });
  await command("set_settings", { change: { favorites: [trip] } });
  await js("location.reload()");
  await until("Will change");
  await expect("photos without a zone are found", () => chip("No time zone"), "14");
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

  await js("const i = document.querySelector('.pick input'); i.focus(); i.value = 'kolk'; i.dispatchEvent(new Event('input'))");
  await until("Asia/Kolkata");
  await shot("zones");
  await js("document.querySelector('.pick .options button').dispatchEvent(new PointerEvent('pointerdown', { bubbles: true, cancelable: true }))");
  await until("Set for this folder");
  await expect("the zone of the folder is used", () => js("return document.querySelectorAll('.photo .add').length > 10 && [...document.querySelectorAll('.photo span.add')].every((e) => e.innerText === 'new +05:30')"), true);

  await mark("DSC_107");
  await press(".marked");
  await until("E-M1MarkII");
  await js(`const c = document.querySelector('.map .leaflet-container'), r = c.getBoundingClientRect();
    c.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, clientX: r.x + 100, clientY: r.y + 100, button: 2 }))`);
  await expect("a right click places the photo", () => count(".pin.new"), 1);
  await js(`const s = document.querySelector('.marked'), a = s.getBoundingClientRect(), b = document.querySelector('.map').getBoundingClientRect();
    const f = (t, x, y, on) => on.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, clientX: x, clientY: y }));
    window.__pin = document.querySelector('.details .add + dt + .add')?.innerText;
    f('pointerdown', a.x + 9, a.y + 9, s); f('pointermove', a.x + 60, a.y + 60, window); f('pointermove', b.x + 200, b.y + 180, window); f('pointerup', b.x + 200, b.y + 180, window)`);
  await expect("dragging moves it", () => js("const p = document.querySelector('.details .add + dt + .add')?.innerText; return !!p && p !== window.__pin"), true);
  await js("const i = document.querySelector('.place input'); i.value = '27.1751, 78.0421'; i.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', bubbles: true }))");
  await until("27.1751, 78.0421");
  await shot("position");

  await command("set_settings", { change: { phoneFolder: phone } });
  const found = (await command("suggest", { folder: phone, minutes: 15 })).ok;
  check(found.known === 1 && found.found.length === 13, `the phone gives positions (${found.found.length})`);
  await command("set_settings", { change: { phoneFolder: phone, phoneMinutes: 15 } });
  await js("location.reload()");
  await until("Will change");
  await expect("the zone stays set", () => chip("Will change"), "13");
  await click("Match with phone photos");
  await until("closest in time");
  await click("Find positions");
  await until("Found positions for 13 files");
  await expect("they are on the map", () => count(".pin.new"), 1);
  await expect("nothing is written yet", async () => JSON.stringify(snapshot(trip)) === before, true);
  await shot("phone");

  await mark("DSC_103");
  await press(".marked");
  await click("Only selected (1)");
  await until("Check before saving");
  check((await count(".item")) === 1, "a selection limits the save");
  await click("Back");
  await click("Review and save");
  await until("Save 14 files");
  await shot("review");
  check((await text()).includes("DSC_100.xmp"), "the raw file gets a sidecar");
  await click("Save 14 files");
  await until("Saved and checked", 60000);
  await shot("result");
  const after = snapshot(trip);
  check(after["DSC_100.ORF"] === JSON.parse(before)["DSC_100.ORF"], "the raw file is untouched");
  check(Object.keys(after).length === Object.keys(JSON.parse(before)).length + 1, "nothing but the sidecar was added");
  const tag = (t, f) => spawnSync(exiftool, ["-s3", "-n", t, path.join(trip, f)], { encoding: "utf8" }).stdout.trim();
  check(tag("-OffsetTimeOriginal", "DSC_103.jpg") === "+05:30" && tag("-GPSLatitude", "DSC_103.jpg").startsWith("28.61"), "another program sees the zone and the position");
  check(tag("-CreationDate", "film.mp4") === "2026:07:15 15:30:00+05:30", "the video has local time with its zone");

  await click("Undo this save");
  await until("Undo the save?");
  await click("Undo");
  await until("Taken back");
  check(JSON.stringify(snapshot(trip)) === before, "undo returns every byte");
  await click("Done");
  await expect("the folder is read again", () => chip("Will change"), "13");

  // A folder with winter and summer photos, where nothing tells the position.
  await command("open_folder", { path: mixed, subfolders: false });
  await js("location.reload()");
  await until("winter time +01:00, summer +02:00");
  const states = () => js("return [...document.querySelectorAll('.photo')].map((p) => [p.querySelector('.name').innerText, p.querySelector('.state').innerText.trim(), !!p.querySelector('.state svg.add')])");
  await expect("each photo has the offset of its season", states, [["january.jpg", "new +01:00", false], ["july.jpg", "new +02:00", false], ["placed.jpg", "new +02:00", false]]);
  const toMap = (selector, dx, dy) => js(`const s = document.querySelector(arguments[0]), a = s.getBoundingClientRect(), b = document.querySelector('.map').getBoundingClientRect();
    const f = (t, x, y, on) => on.dispatchEvent(new PointerEvent(t, { bubbles: true, button: 0, clientX: x, clientY: y }));
    const x = b.x + arguments[1], y = b.y + arguments[2];
    f('pointerdown', a.x + 9, a.y + 9, s); f('pointermove', a.x + 60, a.y + 60, window); f('pointermove', x, y, window);
    window.__ghost = document.querySelector('.ghost')?.innerText; f('pointerup', x, y, window)`, selector, dx, dy);
  await until("2 without a position");
  await shot("bulk");
  await toMap(".bulk", 150, 150);
  await expect("all photos without a position are dragged at once", async () => [await js("return window.__ghost"), (await states()).map((s) => s[2])], ["2 photos", [true, true, false]]);
  await expect("then none is left", () => count(".bulk"), 0);
  await click("Discard change");
  await expect("and it can be taken back", () => count(".bulk"), 1);
  await click("Select all");
  await until("3 selected");
  await toMap(".photo", 120, 160);
  await until("1 photo kept the position it already had.");
  await expect("a position from the file is not overwritten by accident", async () => (await states()).map((s) => s[2]), [true, true, false]);
  await shot("kept");
  await click("Move too");
  await expect("unless asked for", async () => (await states()).map((s) => s[2]), [true, true, true]);
  await click("CZ");
  await until("zimní čas +01:00, letní +02:00");
  await click("Zahodit změnu");
  await until("2 fotky bez polohy");
  await press(".photo");
  await until("nově +01:00, zimní čas");
  await shot("bulk-czech");
  await command("open_folder", { path: trip, subfolders: false });
  await js("location.reload()");
  await until("Změní se");
  await expect("back in the first folder", () => chip("Změní se"), "13");
  await click("Tmavý");
  await until("Časové pásmo");
  await mark("DSC_105");
  await press(".marked");
  await shot("czech-dark");
  await js("document.querySelector('.top .icon:last-child').click()");
  await until("Hodina, která nastane dvakrát");
  await until("verze ");
  await shot("settings");
} catch (e) {
  check(false, e.message);
  if (page) await shot("error").catch(() => {});
} finally {
  await page?.close();
  await sleep(1000);
  try {
    fs.rmSync(dir, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 });
  } catch (e) {
    // WebView2 may hold its files a little longer.
    console.log("left behind:", dir, e.code);
  }
}
process.exit();
