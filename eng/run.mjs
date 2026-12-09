#!/usr/bin/env bun
import assert from "node:assert/strict";
import { execFileSync, spawnSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync } from "node:fs";
import { basename, dirname, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { stageAndPromote, stampNpmManifest } from "./release/candidate.mjs";
import { activeTrainFeed } from "./train-feed.mjs";
import { dirtyNpmInputs, npmSourceCommit } from "./release/npm-inputs.mjs";
import { editorVersion } from "./release/editor-release.mjs";

export const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
export const workspace = JSON.parse(readFileSync(resolve(root, "eng/workspace.json"), "utf8"));
export const configuration = process.env.CONFIGURATION ?? "Release";

// The Translations Editor's own version (D078.3), independent of workspace.version, the Translations version its
// packages carry. Editor releases (.github/workflows/release-editor.yml) are tagged editor-v<it>.
export { editorVersion };

// The first line of the editor's --version: its product name and own version, with the source revision as build
// metadata when the build knew it. Never the Translations version.
export function assertEditorVersionText(text, version = editorVersion()) {
  const first = text.split(/\r?\n/, 1)[0];
  const pattern = new RegExp(`^Runic Artifex Translations Editor ${version.replaceAll(".", "\\.")}(?:\\+[0-9a-f]{40})?$`);
  assert.match(first, pattern, `The editor reports "${first}", not its own version ${version}.`);
}

// The eng scripts run with Bun. On Windows, npm and npx are .cmd shims: Bun starts those, while Node (since 20.12.2,
// CVE-2024-27980) refuses a .cmd without a shell with EINVAL. So the shims are started only under Bun.
function executable(command) {
  if (process.platform !== "win32" || !["npm", "npx"].includes(command)) return command;
  if (!process.versions.bun) throw new Error(`eng/run.mjs starts ${command} on Windows only under Bun; run the script with bun.`);
  return `${command}.cmd`;
}

export function run(command, args, cwd = root, environment = {}) {
  console.log(`\n> ${command} ${args.join(" ")} (${cwd === root ? "/" : cwd.slice(root.length)})`);
  const result = spawnSync(executable(command), args, {
    cwd,
    stdio: "inherit",
    env: { ...process.env, ...environment },
  });
  if (result.error) throw result.error;
  if (result.status !== 0) throw new Error(`${command} exited with ${result.status ?? result.signal}`);
}

function commandOutput(command, args, cwd = root) {
  return execFileSync(executable(command), args, { cwd, encoding: "utf8" }).trim();
}

function packageManifest(path) {
  return JSON.parse(readFileSync(resolve(root, path, "package.json"), "utf8"));
}

function orderedNpmPackages() {
  const pending = new Map(workspace.npm.map(entry => [entry.name, entry]));
  const ordered = [];
  while (pending.size) {
    const ready = [...pending.values()].filter(entry => {
      const manifest = packageManifest(entry.path);
      return Object.keys({ ...manifest.dependencies, ...manifest.peerDependencies, ...manifest.devDependencies })
        .every(name => !pending.has(name));
    });
    assert.ok(ready.length, `npm dependency cycle: ${[...pending.keys()].join(", ")}`);
    for (const entry of ready) {
      ordered.push(entry);
      pending.delete(entry.name);
    }
  }
  return ordered;
}

function ensureVersion(version) {
  assert.match(version, /^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$/, "Version must be SemVer-compatible.");
}

function buildWeb() {
  for (const entry of orderedNpmPackages()) run("bun", ["run", "--bun", "build"], resolve(root, entry.path));
  // Rebuild workspace links after emitted package entry points exist; the editor's
  // frontend consumes those package exports while building.
  run("bun", ["install", "--frozen-lockfile"]);
}

function buildManaged() {
  run("dotnet", ["restore", "RunicArtifex.Translations.slnx"]);
  run("dotnet", ["build", "RunicArtifex.Translations.slnx", "--configuration", configuration, "--no-restore", "-p:RaxTranslationsBuildMode=Verification", "--nologo"]);
}

// Verification builds compile the editor's smoke test (edit --smoke-test), which verifyEditorFrontend runs, with the
// SDK's window test host. A plain build or publish of the editor leaves both out.
const editorSmokeTestBuild = "-p:RaxEditorSmokeTest=true";

function buildEditor() {
  run("dotnet", ["build", workspace.editor.project, "--configuration", configuration, "-p:RaxTranslationsBuildMode=Verification", editorSmokeTestBuild, "--nologo"]);
}

// Publishes the editor for one runtime (linux-x64, win-x64, osx-arm64), framework-dependent, to artifacts/editor-<rid>,
// as the README's publish command does. The frontend consumes the built web packages; the publish builds the
// Translations projects it references. CI's native editor canaries on Windows and macOS start this output.
function publishEditor(rid) {
  assert.match(rid ?? "", /^(linux|win|osx)-(x64|arm64)$/, "Name the runtime: publish-editor linux-x64|win-x64|osx-arm64.");
  buildWeb();
  run("dotnet", ["publish", workspace.editor.project, "--configuration", configuration, "--runtime", rid, "--self-contained", "false",
    "--output", resolve(root, "artifacts", `editor-${rid}`), "--nologo"]);
}

// The editor's output selector --format and its former spelling from before Command Line 0.8, a hidden alias that the
// Runic Artifex rename keeps as it was (D090.1): both select the JSON envelope, and help lists only --format.
const editorFormerOutputSelector = "--runic-output"; // rax-rename: keep

function verifyEditorOutputSelectors(editorAssembly, workspaceDirectory) {
  for (const selector of [["--format", "json"], [editorFormerOutputSelector, "json"], [`${editorFormerOutputSelector}=json`]]) {
    const envelope = JSON.parse(commandOutput("dotnet", [editorAssembly, "validate", workspaceDirectory, ...selector]));
    assert.equal(envelope.protocol, "rax.commandline/1", `validate ${selector.join(" ")} wrote no command envelope.`);
    assert.equal(envelope.success, true, `validate ${selector.join(" ")} failed: ${JSON.stringify(envelope)}`);
  }
  const help = commandOutput("dotnet", [editorAssembly, "help", "validate"]);
  assert.match(help, /--format/, "The editor's help for validate does not list --format.");
  assert.ok(!help.includes(editorFormerOutputSelector), `The editor's help lists the hidden ${editorFormerOutputSelector}.`);
}

function verifyEditorFrontend() {
  const editorDirectory = dirname(resolve(root, workspace.editor.project));
  const editorAssembly = resolve(editorDirectory, "bin", configuration, "net10.0", "RunicArtifex.Translations.Editor.dll");
  assertEditorVersionText(commandOutput("dotnet", [editorAssembly, "--version"]));
  verifyEditorOutputSelectors(editorAssembly, resolve(editorDirectory, "ExampleWorkspace"));
  run("bun", ["run", "--bun", "verify:built"], resolve(editorDirectory, "Frontend"), {
    RAX_TRANSLATIONS_MANIFEST: resolve(editorDirectory, "obj", configuration, "net10.0", "translations", "editor.esm-v5", "web-module-manifest-v3.json"),
  });
  run("dotnet", [editorAssembly, "--workspace", resolve(editorDirectory, "ExampleWorkspace"), "--smoke-test"]);
}

// Builds the editor against freshly packed Translations packages instead of project
// references, then proves NuGet resolved them from the local feed. The suffixed
// version never exists on nuget.org, so restore cannot pick a published package.
// It is the Translations packages' version; the editor keeps its own (editorVersion),
// which verifyEditorFrontend checks in --version.
// A plain release (0.8.0) gets the prerelease label -editor-packed; a prerelease
// (1.0.0-rc.1) gets one more identifier, .editor-packed, so both stay SemVer.
export function editorPackedVersion(release) {
  return `${release}${release.includes("-") ? "." : "-"}editor-packed`;
}

function verifyEditorPacked(version = editorPackedVersion(workspace.version)) {
  ensureVersion(version);
  buildManaged();
  buildWeb();
  pack(version, { built: true });
  const feed = resolve(root, "artifacts/packages/nuget");
  const cache = resolve(process.env.NUGET_PACKAGES);
  const removeLocalPackages = () => {
    for (const entry of workspace.nuget) rmSync(resolve(cache, entry.name.toLowerCase(), version), { recursive: true, force: true });
  };
  removeLocalPackages();
  try {
    const toolPath = resolve(root, "artifacts/editor-packed/tool");
    rmSync(toolPath, { recursive: true, force: true });
    run("dotnet", ["tool", "install", "RunicArtifex.Translations.Tool", "--version", version, "--add-source", feed, "--tool-path", toolPath]);
    // Run the packaged tool through the muxer: its apphost cannot find a non-default .NET location.
    const tool = resolve(toolPath, ".store", "RunicArtifex.Translations.Tool".toLowerCase(), version, "RunicArtifex.Translations.Tool".toLowerCase(), version,
      "tools/net10.0/any/RunicArtifex.Translations.Tool.dll");
    assert.ok(existsSync(tool), `Missing installed tool ${tool}`);
    run("dotnet", ["build", workspace.editor.project, "--configuration", configuration, "-p:RaxTranslationsBuildMode=Verification", editorSmokeTestBuild, "--nologo",
      "-p:RaxEditorUsePackedTranslations=true", `-p:RaxEditorTranslationsPackageVersion=${version}`,
      // A global property replaces Directory.Build.props' value, so the train feed (eng/train-feed.mjs) is named again;
      // %3B is an escaped ";", which -p would read as the start of another property.
      `-p:RestoreAdditionalProjectSources=${[feed, activeTrainFeed()].filter(Boolean).join("%3B")}`, `-p:RaxTranslationsToolCommand=dotnet "${tool}"`]);
    const editorDirectory = dirname(resolve(root, workspace.editor.project));
    const assets = JSON.parse(readFileSync(resolve(editorDirectory, "obj/project.assets.json"), "utf8"));
    const sourceProjects = Object.entries(assets.libraries)
      .filter(([identity, library]) => identity.startsWith("RunicArtifex.Translations") && library.type !== "package");
    assert.deepEqual(sourceProjects.map(([identity]) => identity), [], "The packed editor must not reference Translations source projects");
    for (const id of ["RunicArtifex.Translations", "RunicArtifex.Translations.Tooling", "RunicArtifex.Translations.Build"]) {
      const identity = `${id}/${version}`;
      assert.equal(assets.libraries[identity]?.type, "package", `${identity} must be a package dependency of the editor`);
      const metadata = JSON.parse(readFileSync(resolve(cache, id.toLowerCase(), version, ".nupkg.metadata"), "utf8"));
      assert.equal(resolve(metadata.source), feed, `${identity} must come from the local package feed`);
    }
    verifyEditorFrontend();
    console.log("EDITOR_PACKED_TRANSLATIONS_OK");
  } finally {
    // The local-only version must not linger in a shared package cache.
    removeLocalPackages();
  }
}

function testManaged() {
  const projects = [
    "tests/dotnet/RunicArtifex.Translations.Authoring.Tests/RunicArtifex.Translations.Authoring.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Build.Tests/RunicArtifex.Translations.Build.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.CommandLine.Tests/RunicArtifex.Translations.CommandLine.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Compiler.Tests/RunicArtifex.Translations.Compiler.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Generator.Tests/RunicArtifex.Translations.Generator.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Runtime.Tests/RunicArtifex.Translations.Runtime.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Tooling.Tests/RunicArtifex.Translations.Tooling.Tests.csproj",
    "tests/dotnet/RunicArtifex.Translations.Ramf2AotTests/RunicArtifex.Translations.Ramf2AotTests.csproj",
    // Builds against the generator output of the solution build above.
    "tests/fixtures/translations/readable-consumer/ReadableConsumer.csproj",
  ];
  for (const project of projects)
    run("dotnet", ["run", "--project", project, "--configuration", configuration,
      ...(project.includes("Ramf2AotTests") || project.includes("readable-consumer") ? [] : ["--no-build"]),
      ...(tunitProjects.has(project) ? tunitReportArguments(project) : [])]);
}

// TUnit test applications run on Microsoft.Testing.Platform; the NativeAOT probe and the consumer fixture are plain executables.
const tunitProjects = new Set([
  "tests/dotnet/RunicArtifex.Translations.Authoring.Tests/RunicArtifex.Translations.Authoring.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.Build.Tests/RunicArtifex.Translations.Build.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.CommandLine.Tests/RunicArtifex.Translations.CommandLine.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.Compiler.Tests/RunicArtifex.Translations.Compiler.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.Generator.Tests/RunicArtifex.Translations.Generator.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.Runtime.Tests/RunicArtifex.Translations.Runtime.Tests.csproj",
  "tests/dotnet/RunicArtifex.Translations.Tooling.Tests/RunicArtifex.Translations.Tooling.Tests.csproj",
]);

// Writes a TRX report and Cobertura coverage per suite to artifacts/test-results/<suite>, which CI uploads.
function tunitReportArguments(project) {
  const name = basename(project, ".csproj");
  const results = resolve(root, "artifacts/test-results", name);
  rmSync(results, { recursive: true, force: true });
  return ["--", "--results-directory", results, "--report-trx", "--report-trx-filename", `${name}.trx`,
    "--coverage", "--coverage-output-format", "cobertura", "--coverage-output", `${name}.cobertura.xml`];
}

function testPackagedManaged(version = workspace.version) {
  const feed = resolve(root, "artifacts/packages/nuget");
  const cache = resolve(root, ".cache/packaged-test-packages");
  rmSync(cache, { recursive: true, force: true });
  const environment = { NUGET_PACKAGES: cache };
  const packageArguments = [`-p:TranslationsPackageVersion=${version}`, `-p:TranslationsPackageFeed=${feed}`];
  run("dotnet", ["run", "--project", "tests/dotnet/RunicArtifex.Translations.AotTests/RunicArtifex.Translations.AotTests.csproj", "--configuration", configuration, ...packageArguments], root, environment);
  run("dotnet", ["run", "--project", "tests/dotnet/RunicArtifex.Translations.PackageTests/RunicArtifex.Translations.PackageTests.csproj", "--configuration", configuration, ...packageArguments, "--", "--feed", feed], root, environment);
  run("dotnet", ["run", "--project", "tests/dotnet/RunicArtifex.Translations.Build.Tests/RunicArtifex.Translations.Build.Tests.csproj", "--configuration", configuration, "--no-build", "--",
    "--treenode-filter", "/*/*/XamlBuildTests/*", "--test-parameter", `xaml-package-feed=${feed}`, "--test-parameter", `xaml-package-version=${version}`], root, environment);
}

function testNativeAot() {
  const output = resolve(root, "artifacts/ramf2-native-aot");
  rmSync(output, { recursive: true, force: true });
  run("dotnet", ["publish", "tests/dotnet/RunicArtifex.Translations.Ramf2AotTests/RunicArtifex.Translations.Ramf2AotTests.csproj", "--configuration", configuration,
    "--runtime", "linux-x64", "--self-contained", "true", "-p:PublishAot=true", "-p:IlcTreatWarningsAsErrors=true", "--output", output]);
  run(resolve(output, "RunicArtifex.Translations.Ramf2AotTests"), []);

  // The runtime's RAMF2 v5 and typed-slot cases as a NativeAOT TUnit application (tests/fixtures/translations/ramf2-v5-runtime-aot).
  const runtimeProbe = resolve(root, "artifacts/ramf2-v5-runtime-aot");
  rmSync(runtimeProbe, { recursive: true, force: true });
  run("dotnet", ["publish", "tests/fixtures/translations/ramf2-v5-runtime-aot/Probe.csproj", "--configuration", configuration,
    "--runtime", "linux-x64", "--self-contained", "true", "-p:TreatWarningsAsErrors=true", "-p:IlcTreatWarningsAsErrors=true", "--output", runtimeProbe]);
  run(resolve(runtimeProbe, "RunicArtifex.Translations.Runtime.Tests"), ["--results-directory", resolve(runtimeProbe, "TestResults")]);

  // The localized command-line example: RunicArtifex.Translations.CommandLine with no key mapping.
  const example = resolve(root, "artifacts/command-line-localized-aot");
  rmSync(example, { recursive: true, force: true });
  run("dotnet", ["publish", "examples/command-line/localized/LocalizedCli.csproj", "--configuration", configuration,
    "--runtime", "linux-x64", "--self-contained", "true", "-p:PublishAot=true", "-p:IlcTreatWarningsAsErrors=true", "--output", example]);
  const invoke = (culture, ...args) => {
    const result = spawnSync(resolve(example, "LocalizedCli"), args, { encoding: "utf8", env: { ...process.env, RCLI_EXAMPLE_CULTURE: culture } });
    if (result.error) throw result.error;
    return { status: result.status, text: result.stdout + result.stderr };
  };
  assert.deepEqual(invoke("de", "greet", "Ada"), { status: 0, text: "Hallo Ada\n" });
  // Since Command Line 0.10 a usage error has no code prefix and ends with the usage line and the help hint (hints.usage, #168).
  assert.deepEqual(invoke("de", "greet", "--unknown"), { status: 2,
    text: "Die Option '--unknown' ist unbekannt.\nAufruf: localized greet <name> [Optionen]\nWeitere Informationen erhalten Sie mit \"localized greet --help\".\n" });
  // Since Command Line 0.13 the missing-argument error names the argument by its placeholder, as the usage line does.
  assert.deepEqual(invoke("de", "greet"), { status: 2,
    text: "Das Argument <name> fehlt.\nAufruf: localized greet <name> [Optionen]\nWeitere Informationen erhalten Sie mit \"localized greet --help\".\n" });
  const help = invoke("de", "greet", "--help");
  assert.equal(help.status, 0);
  for (const text of ["Aufruf: localized greet", "Grüßt eine Person", "Argumente:", "Optionen:", "Hilfe anzeigen"])
    assert.ok(help.text.includes(text), `German help lacks ${text}:\n${help.text}`);
  assert.deepEqual(invoke("en", "greet", "--unknown"), { status: 2,
    text: "The option '--unknown' is not recognized.\nUsage: localized greet <name> [options]\nRun \"localized greet --help\" for more information.\n" });

  // The shared-catalog example: a C# process formatting a frontend's catalog, read from embedded data on first use.
  const tray = resolve(root, "artifacts/shared-catalog-aot");
  rmSync(tray, { recursive: true, force: true });
  run("dotnet", ["publish", "examples/shared-catalog/Tray/Tray.csproj", "--configuration", configuration,
    "--runtime", "linux-x64", "--self-contained", "true", "-p:PublishAot=true", "-p:IlcTreatWarningsAsErrors=true", "--output", tray]);
  const trayOutput = spawnSync(resolve(tray, "Tray"), ["de", "en"], { encoding: "utf8" });
  if (trayOutput.error) throw trayOutput.error;
  assert.equal(trayOutput.status, 0, trayOutput.stderr);
  assert.equal(trayOutput.stdout, [
    "[de] Übersicht öffnen | Nach Aktualisierungen suchen | Beenden",
    "[de] Eine Aktualisierung ist bereit. 3 Aktualisierungen sind bereit.",
    "[en] Open the dashboard | Check for updates | Quit",
    "[en] One update is ready to install. 3 updates are ready to install.",
    ""].join("\n"));
  rmSync(tray, { recursive: true, force: true });
  rmSync(example, { recursive: true, force: true });

  // The NativeAOT size budgets of a generated catalog (tests/aot-size/README.md).
  run("bun", ["tests/aot-size/measure.mjs"]);
}

function testWeb() {
  for (const entry of orderedNpmPackages()) run("bun", ["run", "--bun", "test"], resolve(root, entry.path));
}

// Read-only vulnerability audit of every lockfile and NuGet restore graph; it never
// upgrades dependencies.
function auditDependencies() {
  const lockfiles = commandOutput("git", ["ls-files", "bun.lock", "**/bun.lock"]).split("\n").filter(Boolean);
  const findings = [];
  for (const lockfile of lockfiles) {
    try { run("bun", ["audit"], dirname(resolve(root, lockfile))); }
    catch { findings.push(`${lockfile}: bun audit reported vulnerabilities`); }
  }
  for (const project of ["RunicArtifex.Translations.slnx", workspace.editor.project]) {
    run("dotnet", ["restore", project]);
    const report = JSON.parse(commandOutput("dotnet", ["list", project, "package", "--vulnerable", "--include-transitive", "--format", "json"]));
    assert.deepEqual(report.problems ?? [], [], `dotnet list package reported problems for ${project}`);
    for (const entry of report.projects)
      for (const framework of entry.frameworks ?? [])
        for (const dependency of [...(framework.topLevelPackages ?? []), ...(framework.transitivePackages ?? [])])
          for (const vulnerability of dependency.vulnerabilities ?? [])
            findings.push(`${entry.path} (${framework.framework}): ${dependency.id} ${dependency.resolvedVersion} ${vulnerability.severity} ${vulnerability.advisoryurl}`);
  }
  assert.deepEqual(findings, [], `Vulnerable dependencies:\n${findings.join("\n")}`);
  console.log("No vulnerable npm or NuGet packages found.");
}

export function build() {
  buildManaged();
  buildWeb();
  buildEditor();
}

export function test() {
  build();
  verifyEditorFrontend();
  testManaged();
  testWeb();
  pack(workspace.version, { built: true });
  testPackagedManaged();
}

export const packages = resolve(root, "artifacts/packages");

const npmArchiveName = (name, version) => `${name.replace("@", "").replace("/", "-")}-${version}.tgz`;

// Bun resolves workspace: ranges from the checkout, so pack in place, then stamp
// the candidate version and gitHead into the archive. `source` is the commit that
// last changed the package's inputs (release/npm-inputs.mjs npmSourceCommit), so
// the bytes depend only on the package's content and the version.
function packNpm(directory, destination, version, source) {
  const manifest = packageManifest(directory);
  const packed = resolve(destination, npmArchiveName(manifest.name, manifest.version));
  const archive = resolve(destination, npmArchiveName(manifest.name, version));
  // Bun's summary would report the integrity of the unstamped archive.
  run("bun", ["pm", "pack", "--quiet", "--destination", destination], directory);
  // Links name the release tag of the candidate version.
  stampNpmManifest(packed, { version, gitHead: source },
    { repository: "Runic-Artifex/translations", tag: `v${version}`, directory: relative(root, directory) });
  if (packed !== archive) renameSync(packed, archive);
  console.log(`Packed ${archive}`);
}

// Builds the complete candidate in a sibling directory and replaces
// artifacts/packages only after every package exists.
export function pack(version = workspace.version, { built = false } = {}) {
  ensureVersion(version);
  if (!built) build();
  const source = commandOutput("git", ["rev-parse", "HEAD"]);
  stageAndPromote(packages, staging => {
    const nuget = resolve(staging, "nuget");
    const npm = resolve(staging, "npm");
    mkdirSync(nuget);
    mkdirSync(npm);
    for (const entry of workspace.nuget) {
      run("dotnet", ["pack", entry.project, "--configuration", configuration, "--no-build", "--output", nuget,
        `-p:PackageVersion=${version}`, `-p:RepositoryCommit=${source}`]);
      assert.ok(existsSync(resolve(nuget, `${entry.name}.${version}.nupkg`)), `Missing ${entry.name} package`);
    }
    // Each archive's gitHead is the commit that last changed its inputs, so a commit outside them keeps its bytes.
    for (const entry of orderedNpmPackages()) {
      const dirty = dirtyNpmInputs(entry.name, { root, workspace });
      if (dirty.length) {
        const message = `${entry.name}: uncommitted changes to its inputs, so its archive is not its gitHead's:\n${dirty.join("\n")}`;
        if (process.env.CI) throw new Error(message);
        console.warn(`warning: ${message}`);
      }
      packNpm(resolve(root, entry.path), npm, version, npmSourceCommit(entry.name, { root, workspace }));
      assert.ok(existsSync(resolve(npm, npmArchiveName(entry.name, version))), `Missing ${entry.name} package`);
    }
  });
}

async function main() {
  process.env.NUGET_PACKAGES ??= resolve(root, ".cache/nuget");
  const [command, version] = process.argv.slice(2);
  switch (command) {
    case "bootstrap":
      run("bun", ["install", "--frozen-lockfile"]);
      run("dotnet", ["restore", "RunicArtifex.Translations.slnx"]);
      break;
    case "build": build(); break;
    case "test": test(); break;
    case "pack": pack(version); break;
    case "pack-built": pack(version, { built: true }); break;
    // Packs a fresh candidate and verifies its isolated consumers once.
    case "verify:candidate":
    case "verify-packages":
      pack(version);
      await (await import("./verify-packages.mjs")).verifyPackages(version ?? workspace.version);
      break;
    case "verify-editor-packed": verifyEditorPacked(version); break;
    case "publish-editor": publishEditor(process.argv[3]); break;
    // The web packages the editor's frontend consumes, before dotnet rax package or dotnet publish builds the editor
    // (.github/workflows/release-editor.yml).
    case "build-web": buildWeb(); break;
    case "native-aot": testNativeAot(); break;
    case "audit": auditDependencies(); break;
    // The language server's generic-client smoke with the packed tool (eng/lsp-smoke.mjs).
    case "lsp-smoke": (await import("./lsp-smoke.mjs")).lspSmoke(version); break;
    // The language server's large-catalog budgets (tests/lsp-budget/README.md); extra arguments go to measure.mjs.
    case "lsp-budget": run("bun", ["tests/lsp-budget/measure.mjs", ...process.argv.slice(3)]); break;
    default:
      throw new Error("Use bootstrap, build, test, pack [version], pack-built [version], verify:candidate [version], verify-packages [version] (alias), verify-editor-packed [version], publish-editor <rid>, build-web, native-aot, audit, lsp-smoke [version], or lsp-budget [--update].");
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(error => {
    console.error(error.stack ?? error.message);
    process.exitCode = 1;
  });
}
