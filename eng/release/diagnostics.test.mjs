// Every diagnostic ID that shipped code reports has an entry in the diagnostics
// catalog, which help links name at the release tag. The C# generator's
// descriptors are also checked by GeneratorDiagnosticsTests.
import { expect, test } from "bun:test";
import { readFileSync, readdirSync } from "node:fs";
import { join, relative, resolve } from "node:path";

const root = resolve(import.meta.dir, "../..");
const catalog = readFileSync(join(root, "docs/guides/translations/diagnostics.md"), "utf8");
// Shipped sources: the packages and the RunicArtifex.Translations.Tool tool with its compiler.
// The Translations Editor is not distributed, so its RAXEDIT and RCLI80xx codes are not catalogued.
const shipped = ["packages/dotnet", "tools/RunicArtifex.Translations.Compiler", "tools/RunicArtifex.Translations.Tool"];
// RCLI82xx is the tool's block of the RunicArtifex.CommandLine application range. The other RAXCLI codes are RunicArtifex.CommandLine's,
// documented with it, and shipped code must not report them as its own. RAXTRSUP are the support command's.
const idPattern = /\b(RAXTR\d{4}|RAXTRSUP\d{3}|RAXCLI82\d{2})\b/g;
const libraryCode = /\bRAXCLI(?:0|9)\d{3}\b/g;
const skipped = new Set(["bin", "obj", "node_modules", "dist"]);

function* sources(directory) {
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = join(directory, entry.name);
    if (entry.isDirectory()) { if (!skipped.has(entry.name)) yield* sources(path); }
    else if (/\.(cs|targets|props)$/.test(entry.name)) yield path;
  }
}

const reports = new Map();
for (const directory of shipped)
  for (const file of sources(join(root, directory)))
    for (const [, id] of readFileSync(file, "utf8").matchAll(idPattern))
      reports.set(id, reports.get(id) ?? relative(root, file));

test("the scan finds the RAXTR and tool code families", () => {
  expect([...reports.keys()].some(id => id.startsWith("RAXTR"))).toBe(true);
  expect([...reports.keys()].some(id => id.startsWith("RAXCLI82"))).toBe(true);
  expect([...reports.keys()].some(id => id.startsWith("RAXTRSUP"))).toBe(true);
});

test("shipped code reports no RunicArtifex.CommandLine catalog or generator code as its own", () => {
  const library = [];
  for (const directory of shipped)
    for (const file of sources(join(root, directory)))
      for (const [id] of readFileSync(file, "utf8").matchAll(libraryCode)) library.push(`${id} (${relative(root, file)})`);
  expect(library).toEqual([]);
});

test("every reported diagnostic ID has a catalog entry", () => {
  const missing = [...reports].filter(([id]) => !catalog.includes(`\n## ${id}\n`)).map(([id, file]) => `${id} (${file})`);
  expect(missing).toEqual([]);
});

test("help links are built from the release tag", () => {
  const generator = readFileSync(join(root, "packages/dotnet/RunicArtifex.Translations.Generator/TranslationsDiagnostics.cs"), "utf8");
  expect(generator).toContain("HelpLinkBase = RaxReleaseLinks.DiagnosticsHelpBase;");
  expect(generator).not.toMatch(/blob\/main/);
  expect(readFileSync(join(root, "Directory.Build.props"), "utf8"))
    .toContain("<RaxDiagnosticsCatalog>docs/guides/translations/diagnostics.md</RaxDiagnosticsCatalog>");
});
