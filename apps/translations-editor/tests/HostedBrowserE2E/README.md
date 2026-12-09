# Real hosted editor acceptance

This Linux acceptance runs the packaged editor in the serve-only mode of the production Runic Desktop host (`serve`) with Chromium selected by this repository's optional locked `editor` Nix shell; it does not mock the frontend,
filesystem, parser, authoring engine, validation, or save path. It prepares a
disposable RAMF2 v2 workspace, proves that two logical edits in one `.ramf2`
resource serialize through the UI transform queue before save, detects an
external revision conflict without overwriting disk, and repairs a malformed
RAMF2 source through the production repair dialog.

From the repository root, build with the default locked environment, install the
harness's locked dependencies, then run the prebuilt assembly with the optional
browser runtime:

```sh
direnv exec . bun run bootstrap
direnv exec . bun run build
direnv exec . bun install --frozen-lockfile --cwd apps/translations-editor/tests/HostedBrowserE2E
RAX_EDITOR_HOSTED_E2E_REPORT_DIR="$PWD/artifacts/editor-hosted-ramf2-ui" \
  nix develop .#editor -c bun apps/translations-editor/tests/HostedBrowserE2E/run-hosted-ramf2-ui.mjs \
  apps/translations-editor/bin/Release/net10.0/RunicArtifex.Translations.Editor.dll
```

The `editor` shell supplies `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH` and native runtime libraries
from this repository's `flake.lock`. The default CLI shell stays lightweight.
Neither the harness nor shell entry installs Playwright browser downloads.
Outside Nix, explicitly set `PLAYWRIGHT_CHROMIUM_EXECUTABLE_PATH` to a compatible installed
Chromium executable. Serve-only mode starts no window toolkit, so it needs no GTK or WebKitGTK.

The runner reads the host's first `RUNIC_APPLICATION_URL=<url>` line and the driver opens
that full capability URL in one Playwright page: it binds the browser context to the
window's surface with a cookie and redirects to the page below the surface's own path,
so every later reload of the page keeps its session. The surface admits one browser;
the server's root (`/`) does not carry the token. The runner stops the host by writing a
line to its standard input, the serve-only protocol's stop request, and sends SIGTERM
and then SIGKILL only when it does not exit.

This proof uses the production `serve` host and a headless browser. It does not
prove an interactive desktop launch, embedded WebView, or native file chooser;
those need separate checks in the intended X11/Wayland and D-Bus/portal session.

The runner isolates `XDG_STATE_HOME`, binds the report to the tested assembly
SHA-256, records host/browser logs and browser metadata, and cleans successful
workspaces. On failure it preserves only its task-owned workspace and captures
the page and a screenshot for diagnosis.

## Stages

`hosted-ramf2-ui.mjs` prepares the fixture (`--prepare`), opens the editor page,
and then runs the stages in `stages/` one after another in the order of their
file names. Each stage is one module, `stages/NNN-<stage-name>.mjs`, whose
default export is an `async` function taking the shared context from
`context.mjs`. The `<stage-name>` part is the stage named in the failure output
and in `failure.json`; the three-digit prefix fixes the order.

The context holds:

- `page`, `workspace` and `reportDirectory` (unset outside the runner, so
  screenshots are taken only `if (reportDirectory)`);
- `paths` (`diskPath` for `de.ramf2`, `enPath`, `frPath`, `reviewPath`) and
  `fixture` (`preservedComment`, `staleFingerprint`);
- the helpers `waitFor`, `select`, `editor`, `saveState`, `reloadFiles`,
  `messageRow`, `groupRow`, `focusedRow`, `branchEditor`, `variantBox`,
  `composerSource`, `undoButton` and `uiLocaleSent`;
- what the page reported and sent: `pageErrors`, `consoleErrors`,
  `sentUiLocales` and `sentLocalState`;
- `handoff`, the only way a stage passes a value to a later one:
  `handoff.set("enSaved", enSaved)` in the earlier stage and
  `const enSaved = handoff.get("enSaved")` in the later one. Reading a value no
  earlier stage set fails the reading stage.

To add a stage:

1. Create `stages/NNN-<stage-name>.mjs` with a prefix between the stages it
   runs after and before; the stages are numbered in steps of ten, so a new
   one fits between two. Start from an existing stage: import what it needs
   from Node, destructure what it uses from the context, and declare
   everything else inside the function, so two stages never clash over a name.
2. Leave the page as the next stage expects it (usually the English locale and
   nothing unsaved), or say in the stage's comment what it leaves behind.
3. Pass a value a later stage needs through `handoff`; put a helper that
   several stages share into `createContext` in `context.mjs`.
