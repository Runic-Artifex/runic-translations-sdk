import assert from "node:assert/strict";
import { glob, readFile } from "node:fs/promises";
import { parse } from "svelte/compiler";
import { parseUiMessages, readUiMessages } from "./ui-messages.mjs";

assert.deepEqual(Object.keys(parseUiMessages("notifications {\n}\n")), [],
  "An empty RAMF2 group must not invent messages or rows.");
assert.equal(parseUiMessages("notifications {\n  saved = Saved\n}\n").notifications_saved, "Saved");
assert.throws(() => parseUiMessages("notifications {\n  saved = First\n  saved = Second\n}\n"),
  "Duplicate RAMF2 message paths must be rejected.");

const [english, german] = await Promise.all([
  readUiMessages("en"),
  readUiMessages("de"),
]);

const sources = [];
for await (const source of glob("src/{lib,routes}/**/*.svelte", {
  cwd: new URL("..", import.meta.url),
})) sources.push(source);

assert.deepEqual(Object.keys(english).sort(), Object.keys(german).sort(), "Locale key sets differ; fallback must not hide missing German messages.");

const keys = new Set();
const uncataloged = [];
for (const source of sources) {
  const markup = await readFile(new URL(`../${source}`, import.meta.url), "utf8");
  for (const match of markup.matchAll(/ui\.text\("(ui_[a-z0-9_]+)"(?=[,)])/g)) keys.add(match[1]);
  visit(parse(markup).html, (node, parent) => {
    if (node.type === "Text" && parent?.type !== "Attribute" && isVisibleCopy(node.data, parent)) uncataloged.push(`${source}: ${node.data.trim()}`);
    if (node.type === "Attribute" && ["aria-label", "title", "placeholder", "alt"].includes(node.name) &&
      node.value?.some((value) => value.type === "Text" && isVisibleCopy(value.data, node))) uncataloged.push(`${source}: ${node.name}`);
  });
}

for (const key of keys) {
  assert.equal(typeof english[key], "string", `English project omits ${key}.`);
  assert.equal(typeof german[key], "string", `German project omits ${key}.`);
}
assert.deepEqual(uncataloged, [], `Found uncataloged visible or accessible copy:\n${uncataloged.join("\n")}`);
console.log(`PASS: ${keys.size} UI catalog keys are present in both locales and all static editor copy is catalog-backed.`);

function isVisibleCopy(value, parent) {
  const copy = value.trim();
  if (!/[A-Za-z]{2,}/.test(copy)) return false;
  // Paths, locale tags, enum values, units, and identifiers are editor data, not UI copy.
  if (/^[A-Za-z0-9_.:/-]+(?:\s*·)?$/.test(copy)) return false;
  if (parent?.name === "placeholder" && /[/.]|^[a-z]{2}(?:-[A-Z]{2})?$/.test(copy)) return false;
  return true;
}
function visit(value, action, parent) { if (value === null || typeof value !== "object") return; if (typeof value.type === "string") action(value, parent); for (const child of Object.values(value)) Array.isArray(child) ? child.forEach((item) => visit(item, action, value)) : visit(child, action, value); }
