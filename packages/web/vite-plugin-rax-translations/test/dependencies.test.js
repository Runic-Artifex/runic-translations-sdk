import assert from "node:assert/strict";
import { mkdtemp, mkdir, readFile, realpath, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import test from "node:test";
import { discoverDependencyCatalogs, findApplicationRoot } from "../dist/dependencies.js";

const fingerprint = `sha256:${"a".repeat(64)}`;

async function json(path, value) {
  await mkdir(join(path, ".."), { recursive: true });
  await writeFile(path, JSON.stringify(value));
}

// A library package with a catalog: package.json#raxTranslations, its packed rax.json and its prebuilt manifest.
async function library(directory, name, catalog, { version = "1.0.0", dependencies, contract = fingerprint } = {}) {
  await json(join(directory, "package.json"), {
    name, version, type: "module", ...(dependencies ? { dependencies } : {}),
    exports: { ".": "./index.js", "./rax-translations": `./translations/${catalog}.esm-v5/web-module-manifest-v3.json` },
    raxTranslations: { catalog, project: `./rax/${catalog}/rax.json` },
  });
  await json(join(directory, "rax", catalog, "rax.json"), { schemaVersion: 1, catalog });
  await json(join(directory, "translations", `${catalog}.esm-v5`, "web-module-manifest-v3.json"), { catalog, contractFingerprint: contract });
}

// The names an npm library built with Translations 0.16 or earlier declares its catalog under (P6 for npm, #335), and
// those of the execution contract its prebuilt manifest spells.
const formerDeclaration = "runicTranslations";  // rax-rename: keep
const formerManifestExport = "./runic-translations";  // rax-rename: keep
const formerProject = "runic.json";  // rax-rename: keep
const formerAbiVersion = "rmf2RuntimeAbiVersion";  // rax-rename: keep
const formerProfile = "rmf2-execution-v2";  // rax-rename: keep

// The same library as such a package declares it: the former declaration and manifest export, a packed project of the
// former name, and a prebuilt manifest in the former names.
async function formerLibrary(directory, name, catalog, { contract = fingerprint } = {}) {
  await json(join(directory, "package.json"), {
    name, version: "1.0.0", type: "module",
    exports: { ".": "./index.js", [formerManifestExport]: `./dist/translations/${catalog}.esm-v5/web-module-manifest-v3.json` },
    [formerDeclaration]: { catalog, project: `./translations/${formerProject}` },
  });
  await json(join(directory, "translations", formerProject), { schemaVersion: 1, catalog });
  await json(join(directory, "dist", "translations", `${catalog}.esm-v5`, "web-module-manifest-v3.json"),
    { webModuleManifestVersion: 3, esmAbiVersion: 4, [formerAbiVersion]: 3, profile: formerProfile, catalog, contractFingerprint: contract });
}

// RAXTR0109 for @acme/table in the former format; the Tooling's test (TranslationLibraryCatalogTests) pins the same text.
const formerWarning = "RAXTR0109: Package '@acme/table' ships catalog 'acme.table' in the former format (package.json#runicTranslations, runic.json, *.rmf2, runic:). " +  // rax-rename: keep
  "It is read as before; ask its author for a release built with this Translations release, which declares package.json#raxTranslations and ships rax.json, *.ramf2 and rax:.";

async function withRoot(run) {
  const root = await realpath(await mkdtemp(join(tmpdir(), "rax-dependencies-")));
  try { await run(root); } finally { await rm(root, { recursive: true, force: true }); }
}

test("discovers catalogs transitively through catalog libraries and deduplicates copies by catalog ID", () => withRoot(async root => {
  await json(join(root, "package.json"), { name: "shop", dependencies: { "@acme/widgets": "1.0.0", "@acme/table": "1.0.0", plain: "1.0.0", missing: "1.0.0" } });
  // widgets ships a catalog and depends on table; a nested copy of the same table version sits below widgets.
  await library(join(root, "node_modules", "@acme", "widgets"), "@acme/widgets", "acme.widgets", { dependencies: { "@acme/table": "1.0.0", "@acme/chart": "1.0.0" } });
  await library(join(root, "node_modules", "@acme", "table"), "@acme/table", "acme.table");
  await library(join(root, "node_modules", "@acme", "widgets", "node_modules", "@acme", "table"), "@acme/table", "acme.table");
  // chart is reached only through widgets.
  await library(join(root, "node_modules", "@acme", "chart"), "@acme/chart", "acme.chart");
  // A package without raxTranslations is not followed.
  await json(join(root, "node_modules", "plain", "package.json"), { name: "plain", version: "1.0.0", dependencies: { "@acme/hidden": "1.0.0" } });
  await library(join(root, "node_modules", "@acme", "hidden"), "@acme/hidden", "acme.hidden");

  // Vite's root may be a subdirectory: the nearest package.json above it is the application's.
  await mkdir(join(root, "src"));
  assert.equal(findApplicationRoot(join(root, "src")), root);
  const { catalogs, warnings } = discoverDependencyCatalogs(join(root, "src"));
  assert.deepEqual(catalogs.map(item => item.catalog), ["acme.table", "acme.widgets", "acme.chart"]);
  const table = catalogs.find(item => item.catalog === "acme.table");
  assert.deepEqual(table.copies.map(copy => copy.packageRoot), [join(root, "node_modules", "@acme", "table"), join(root, "node_modules", "@acme", "widgets", "node_modules", "@acme", "table")],
    "the copy nearest the application first, then the nested copy");
  assert.equal(table.project, join(root, "node_modules", "@acme", "table", "rax", "acme.table", "rax.json"));
  assert.equal(table.copies[0].contractFingerprint, fingerprint);
  assert.equal(warnings.length, 1);
  assert.match(warnings[0], /Dependency 'missing' of the application is not installed/);
}));

test("two versions or two packages with one catalog ID are errors", () => withRoot(async root => {
  await json(join(root, "package.json"), { name: "shop", dependencies: { "@acme/widgets": "1.0.0", "@acme/table": "2.0.0" } });
  await library(join(root, "node_modules", "@acme", "widgets"), "@acme/widgets", "acme.widgets", { dependencies: { "@acme/table": "1.0.0" } });
  await library(join(root, "node_modules", "@acme", "table"), "@acme/table", "acme.table", { version: "2.0.0" });
  await library(join(root, "node_modules", "@acme", "widgets", "node_modules", "@acme", "table"), "@acme/table", "acme.table");
  assert.throws(() => discoverDependencyCatalogs(root), /Catalog 'acme\.table' is installed in two versions: '@acme\/table@2\.0\.0'.*'@acme\/table@1\.0\.0'.*install one version/s);

  await json(join(root, "package.json"), { name: "shop", dependencies: { "@acme/table": "2.0.0", "other-table": "1.0.0" } });
  await library(join(root, "node_modules", "other-table"), "other-table", "acme.table");
  assert.throws(() => discoverDependencyCatalogs(root), /both ship catalog 'acme\.table'/);
}));

test("a library built with Translations 0.16 or earlier is read under its former names with RAXTR0109; raxTranslations is preferred", () => withRoot(async root => {
  await json(join(root, "package.json"), { name: "shop", dependencies: { "@acme/widgets": "1.0.0", "@acme/table": "1.0.0" } });
  await library(join(root, "node_modules", "@acme", "widgets"), "@acme/widgets", "acme.widgets", { dependencies: { "@acme/table": "1.0.0" } });
  const table = join(root, "node_modules", "@acme", "table");
  await formerLibrary(table, "@acme/table", "acme.table");
  // A nested copy of the same version warns once.
  await formerLibrary(join(root, "node_modules", "@acme", "widgets", "node_modules", "@acme", "table"), "@acme/table", "acme.table");
  const { catalogs, warnings } = discoverDependencyCatalogs(root);
  assert.deepEqual(catalogs.map(item => item.catalog), ["acme.table", "acme.widgets"]);
  const former = catalogs.find(item => item.catalog === "acme.table");
  assert.equal(former.project, join(table, "translations", formerProject));
  assert.equal(former.prebuiltRoot, join(table, "dist", "translations", "acme.table.esm-v5"));
  assert.equal(former.copies.length, 2);
  assert.equal(former.copies[0].contractFingerprint, fingerprint);
  assert.deepEqual(warnings, [formerWarning]);

  // A package that declares both is read in the current format, without a warning.
  await rm(join(root, "node_modules", "@acme", "widgets", "node_modules"), { recursive: true });
  const description = JSON.parse(await readFile(join(table, "package.json"), "utf8"));
  await library(table, "@acme/table", "acme.table");
  await json(join(table, "package.json"), { ...description,
    exports: { ...description.exports, "./rax-translations": "./translations/acme.table.esm-v5/web-module-manifest-v3.json" },
    raxTranslations: { catalog: "acme.table", project: "./rax/acme.table/rax.json" } });
  const both = discoverDependencyCatalogs(root);
  assert.equal(both.catalogs.find(item => item.catalog === "acme.table").copies[0].packageRoot, table);
  assert.equal(both.catalogs.find(item => item.catalog === "acme.table").project, join(table, "rax", "acme.table", "rax.json"));
  assert.deepEqual(both.warnings, []);
}));

test("a former declaration is checked as a current one: its manifest export, its packed project and the reserved IDs", () => withRoot(async root => {
  await json(join(root, "package.json"), { name: "shop", dependencies: { "former-lib": "1.0.0" } });
  const directory = join(root, "node_modules", "former-lib");
  await formerLibrary(directory, "former-lib", "former.lib");
  const description = JSON.parse(await readFile(join(directory, "package.json"), "utf8"));
  await json(join(directory, "package.json"), { ...description, exports: { ".": "./index.js" } });
  assert.throws(() => discoverDependencyCatalogs(root),
    { message: `Dependency 'former-lib' (${directory}) declares an invalid ${formerDeclaration} catalog: package.json must export '${formerManifestExport}' as its web module manifest.` });
  await json(join(directory, "package.json"), { ...description, [formerDeclaration]: { catalog: "former.lib", project: "./translations/missing.json" } });
  assert.throws(() => discoverDependencyCatalogs(root), { message: new RegExp(`the packed ${formerProject.replace(".", "\\.")} '\\./translations/missing\\.json' is missing`) });
  await json(join(directory, "package.json"), { ...description, [formerDeclaration]: { catalog: "runic-command-line", project: `./translations/${formerProject}` } });  // rax-rename: keep
  assert.throws(() => discoverDependencyCatalogs(root), /reserved for the Runic Artifex packages \(RAXTR0106\)/);
}));

test("Yarn Plug'n'Play is reported instead of finding nothing", () => withRoot(async root => {
  await json(join(root, "package.json"), { name: "shop", dependencies: { "@acme/table": "1.0.0" } });
  await writeFile(join(root, ".pnp.cjs"), "");
  assert.throws(() => discoverDependencyCatalogs(root), /Yarn Plug'n'Play.*nodeLinker: node-modules/s);
  // A .pnp.cjs beside an installed node_modules is not Plug'n'Play.
  await library(join(root, "node_modules", "@acme", "table"), "@acme/table", "acme.table");
  assert.deepEqual(discoverDependencyCatalogs(root).catalogs.map(item => item.catalog), ["acme.table"]);
}));

test("a package.json is needed at or above the root", () => withRoot(async root => {
  assert.throws(() => findApplicationRoot(join(root, "src")), /needs the application's package\.json/);
}));
