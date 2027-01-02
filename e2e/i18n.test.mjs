// Unit tests of the texts, without the app: node --test e2e/i18n.test.mjs
import { test } from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";

globalThis.document = { documentElement: {} };
const { t, num, setLang } = await import("../ui/i18n.js");

test("counts of a thousand photos and more are words, not NaN", () => {
  setLang("en");
  assert.equal(t("photos", { n: 30512 }), "30,512 photos");
  assert.equal(t("photos", { n: 1 }), "1 photo");
  setLang("cs");
  assert.equal(t("photos", { n: 30512 }), `${num(30512)} fotek`);
  assert.equal(t("photos", { n: 3 }), "3 fotky");
});

test("a count formatted already is read back as a number", () => {
  setLang("en");
  assert.equal(t("photos", { n: num(1234) }), "1,234 photos");
  setLang("cs");
  assert.equal(t("photos", { n: num(1234) }), `${num(1234)} fotek`);
  assert.equal(t("photos", { n: num(2) }), "2 fotky");
  assert.ok(!t("photos", { n: num(30512) }).includes("NaN"));
});

test("the app gives plural texts plain numbers", () => {
  const app = fs.readFileSync(new URL("../ui/app.js", import.meta.url), "utf8");
  assert.deepEqual(app.match(/\bn: num\(/g) ?? [], []);
});
