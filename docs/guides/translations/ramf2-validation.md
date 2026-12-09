# RAMF2 validation and measurements

The maintained payment fixture is `specs/translations/examples/ramf2`. Compiler,
external-pack and generated .NET/ESM checks exercise its contracts, conditional
slots and locale variants. Projects use the bounded typed
`ramf2-execution-v2` path. It does not promise every Unicode function or draft
feature merely because its syntax is accepted.

The version-explicit [`ramf2-v1` corpus](../../../specs/translations/corpus/ramf2-v1/README.md)
is the common release oracle for the supported v5 contract. It supplies the same
typed execution and rejection expectations to the compiler, generated C#,
.NET artifact-v5 loader, generated ESM, and ESM dynamic-pack loader. The payment
fixture remains the maintained end-to-end example; neither fixture turns the
bounded profile into full Unicode MF2 conformance.

## Focused checks

Run these in the locked project development shell:

```sh
dotnet run --project tests/dotnet/RunicArtifex.Translations.Compiler.Tests
dotnet run --project tests/dotnet/RunicArtifex.Translations.Authoring.Tests
dotnet run --project tests/dotnet/RunicArtifex.Translations.Build.Tests -- --treenode-filter "/*/*/(XamlBuildTests)|(Ramf2*Tests)/*"
dotnet run --project apps/translations-editor -p:RaxEditorSmokeTest=true -- --smoke-test
cd packages/web/translations-svelte
bun run check
bun run test
bun run test:inline-browser
```

The browser check uses the development shell's Chromium through
`PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH`. It renders a full SSR document, requires
hydration without recovery, checks existing link/button identity, custom badge
options, meaningful icon naming, text escaping and callback teardown. It does
not substitute a DOM emulator for browser parsing of escaped text and hydration
markers.

On Windows, run the WPF adapter tests (payment consumer, document adapter and XAML bindings) with TUnit:

```sh
dotnet run --project tests/dotnet/RunicArtifex.Translations.Wpf.Tests --configuration Release
```

The native test passed on Windows 11 build 26200 with .NET SDK 10.0.400
on 2026-09-11, in the signed-in desktop session through the maintained Windows
UI Automation runner. It verifies native controls, custom badge options,
meaningful icon accessibility and stale callback deactivation after replacing
content. Linux cross-compilation also passes.

## Language-service checks

The [language server](language-server.md) (`rax-translations lsp`) is tested
here. The shared LSP integration suite (`Ramf2*LspTests` in
`RunicArtifex.Translations.Build.Tests`, part of the focused checks above) covers all
three position encodings, cancellation, stale requests, new unsaved resources,
v5 preview, resource-only refactors, mounted multi-project discovery and
diagnostic isolation. The editor's shared preview-model extraction passes Svelte
type checking.

The VS Code and Visual Studio extensions, with their extension-host and native
Visual Studio 2026 interaction tests, moved to
[rax-editors](https://github.com/Runic-Artifex/editors) (see its
[VS Code](https://github.com/Runic-Artifex/editors/blob/main/vscode/README.md) and
[Visual Studio](https://github.com/Runic-Artifex/editors/blob/main/visualstudio/README.md)
READMEs); they run against `RunicArtifex.Translations.Tool` from NuGet. The Visual
Studio 2026 runs below were made in this repository before the move and are kept
because they found and verified a language-server fix.

### Visual Studio 2026 rerun (2026-10-07, before the move)

The execution-v2 journey was rerun on Windows 11 Pro build 26200 (the
snapshot-restored `bootstrap-imgui-win11` VM) with Visual Studio Community 2026
18.8.2. The setup was:

- the VSIX from CI run 37644616400 on branch `ide/w200-001-vs2026-range`
  (`53600500`): version `0.6.0.2`, `[18.0,19.0)`, SHA-256
  `490774da289e89aba902282c20d9ab330782747e280369b1eea6c033a43a439d`;
- the language server built on the VM from the same commit with .NET SDK
  10.0.401;
- `RAX_TRANSLATIONS_SERVER`, plus `/RootSuffix RaxRamf2`.

Results:

- **Passed:** the semantic project selection, the registered preview command,
  the native inert rich content (`[shop:badge] Ready` with the inert Retry
  action), invalid-number recovery, the German locale and the registered
  restart command. The restart started a new server process.
- **Failed:** the last check, *unsaved buffer after restart*. After the script
  replaced the buffer with `plain = UNSAVED preview marker`, the `plain`
  preview still rendered the saved `Payment details`. This was reproduced in
  two complete runs. A diagnostic copy that waited 20 seconds after the restart
  failed the same way, and so did a copy that skipped the restart, so the
  restart is not the cause. The cause is in the language server. `BufferUris`
  in `Ramf2LanguageServer.cs` silently drops any open buffer that lies outside
  every workspace root: `BufferProjectDirectory` throws for such a path, and
  `BufferUris` catches the exception and skips the buffer. Visual Studio in
  loose-file mode sends either no workspace root or one that does not contain
  the journey's `%TEMP%` fixture, so the preview compiles the file from disk.
  This regressed in `1e6bd46` (2026-09-21, "index RAMF2 project ownership").
  The 2026-09-11 run that passed predates that commit. The server fix and the
  passing rerun are recorded in the next section.
- During the buffer replacement, Visual Studio's LSP client also logged a
  non-fatal `ArgumentException` in `StructureTagger.GetTags`, raised by
  `NormalizedSnapshotSpanCollection.IntersectsWith`.

Reinstalling the VSIX into the existing `RaxRamf2` profile from an SSH session
left the new MEF part out of the component catalog: preview commands reported
that no `RunicLanguageClient` export was found. Running
`devenv /RootSuffix RaxRamf2 /updateconfiguration` in that disposable profile
fixed it. Note also that `devenv /Log <path>` takes the next argument as the
log file, so pass a document before `/Log`.

### Visual Studio 2026 journey after the server fix (2026-10-07, before the move)

After the language-server fix for loose-file buffers (#17, `9ec00fc4`), the
journey was run again on the same snapshot-restored VM: Windows 11 Pro build
26200 with Visual Studio Community 2026 18.8.2. The setup was:

- the VSIX from main CI run 37659155459 (`59ea1a4`): version `0.6.0.2`,
  `[18.0,19.0)`, SHA-256
  `6e13294c1a128f2bd178992ae7d83e64481abc16885b747611d5b0bd9dd266bc`;
- the language server built on the VM from the same commit with .NET SDK
  10.0.401;
- `RAX_TRANSLATIONS_SERVER`, plus `/RootSuffix RaxRamf2`, after
  `/updateconfiguration`.

The unmodified [`native-host.ps1`](https://github.com/Runic-Artifex/editors/blob/main/visualstudio/test/native-host.ps1) ran once and exited with 0. Its receipt lists
all seven checks:

- selected semantic project;
- registered preview command;
- native inert rich content;
- invalid-number recovery;
- locale selection;
- registered restart command, which replaced server process 5980 with 13432;
- unsaved buffer after restart.

This completes the native interaction evidence for Visual Studio 2026.

## Representative measurements

These bounded, warm-loop measurements were taken with a harness that the
compiler test suite no longer contains. On this Linux development machine, 2026-09-11, .NET runtime 10.0.11 and Bun 1.4.2:

| Operation                            | Mean µs/op | .NET allocated bytes/op |
| ------------------------------------ | ---------: | ----------------------: |
| Plain .NET message                   |       0.51 |         approximately 0 |
| Rich .NET content                    |       2.14 |                   2,080 |
| Linked .NET rich rendering           |       2.78 |                   3,576 |
| Parse a resource with 1,000 messages |      3,725 |               3,937,249 |
| Plain ESM message                    |       0.34 |            not measured |
| Rich ESM content                     |       2.63 |            not measured |
| Linked ESM rich rendering            |       2.54 |            not measured |

These are observations, not latency guarantees or a cross-runtime ranking.
Formatting/rendering uses 10,000 iterations; parsing uses 30. Registry linking
and pack verification occur outside the timed loops. The plain-message path
returns a string; rich paths construct semantic content and adapter nodes.
Native layout, browser layout, GC pauses and end-to-end language-server transport
are outside these measurements. The syntax cache has a separately tested bounded
capacity and reuses only byte-identical resource snapshots.

The language server's large-catalog budgets measure what an editor user waits
for, through the real child-process stdio entry point, on a catalog of
20,000 messages in 10 locales: open to the first diagnostics, an edit to its
diagnostics, hover and completion idle and while typing, a rename across the
catalog, and memory, with and without a review file. CI checks them in the *Language server / large-catalog
budgets* job (`bun eng/run.mjs lsp-budget`); see
[tests/lsp-budget](../../../tests/lsp-budget/README.md) and the
[language server guide](language-server.md#performance). The budgets guard
against regressions on CI's runner and are not a latency promise.

## Interchange boundary

RAMF2 source is the lossless representation for markup, declarations, variants
and attached metadata. The closed XLIFF 2.1 profile (version 3) exchanges plain
messages, including placeholders as `<ph>`, losslessly and reports structured
messages as semantic losses. It does not claim lossless interchange for arbitrary
rich MF2. Review its loss report before using an export for translation. The
import skips those structured units per unit rather than flattening them; review
stamps use per-unit source fingerprints, while source freshness remains a
separate conflict check.

The editor smoke fixture covers mounted
resource mutations, locale/fallback transactions, save/reload, deterministic
plain XLIFF export/import, stale approvals, and the rule that an import never
converts an RAMF2 project into direct `.mf2` files. The
[XLIFF v3 corpus](../../../specs/translations/corpus/xliff-v3/README.md) covers
TMS-shaped, partial and stale files, placeholders and nested groups through the
library and `rax-translations xliff import`. Structured preview tests route AST 5 through the
verified .NET runtime with inert link, action, and custom-markup runs.
