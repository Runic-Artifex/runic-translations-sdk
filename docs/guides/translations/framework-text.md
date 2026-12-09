# Framework text

Runic Artifex's own packages write some text that the user of an application sees: command-line help and errors,
prompts, validation messages, dialog titles, standard menus. That text comes in two framework catalogs, each
with English and German, which you register next to your own catalog. This page lists them, shows how to
register and override them, lists what stays English on purpose, and ends with the
[German style guide](#german) for both catalogs.

## The catalogs

| Text of | Catalog id | Ships in (NuGet / npm) | Register | Override `from` | Key list |
| --- | --- | --- | --- | --- | --- |
| `RunicArtifex.CommandLine`, `.Processes`, `.Spectre`: help, usage errors and their hints, help links, prompts, faults (including the process faults `RAXCLI6001`–`RAXCLI6011`), redaction notes | `rax-command-line` | `RunicArtifex.Translations.CommandLine` / none | `.AddCatalog(TranslationCommandTextResolver.CatalogRegistration)` and `new TranslationCommandTextResolver(context, AppTextCatalog.CatalogId)`; or `AddRaxCommandLineTranslations()` | `"RunicArtifex.Translations.CommandLine"` | Command Line [`text-keys.md`](https://github.com/Runic-Artifex/command-line/blob/main/docs/guides/command-line/text-keys.md); `translations/text-keys.json` in the `RunicArtifex.CommandLine` package |
| `RunicArtifex.Platform`, `RunicArtifex.Desktop`, `RunicArtifex.Application.Views`, `@runic-artifex/views`: validation, field errors, dialog titles, "Untitled", shortcut key names, browser-window error pages, standard macOS menus | `rax-views` | `RunicArtifex.Application.Views.Translations` / `@runic-artifex/views-translations` | `AddRaxViewsTranslations()`; or `.AddCatalog(RaxViewsTranslations.CatalogRegistration)` with `FollowPlatformTexts` and `MenuTitles`; page: `configureRaxViewsText()` | `["RunicArtifex.Application.Views.Translations", "@runic-artifex/views-translations"]` | [Keys](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Application.Views.Translations/README.md#keys) in the package README |

Keys and their inputs are API: an override names them, and the build checks it. A message whose meaning
changes gets a new key, and keys are added only in minor releases.

**Versions.** `rax-views` has the Runic Artifex SDK's version and depends on the `RunicArtifex.Application.Views` of the
same release, so it always matches. The `rax-command-line` sources (`rax.json`, `en.ramf2`, `de.ramf2`,
`text-keys.json`) ship under `translations/` in the `RunicArtifex.CommandLine` package, and
`RunicArtifex.Translations.CommandLine` compiles them from the exact Command Line release it references. The two
move in lockstep: one Translations minor supports exactly one Command Line minor.

| RunicArtifex.CommandLine | RunicArtifex.Translations.CommandLine |
| --- | --- |
| 0.15.x | 0.16.x |
| 0.14.x | 0.15.x |
| 0.13.x | 0.14.x, 0.13.x, 0.12.x, 0.11.x |
| 0.12.x | 0.10.x |
| 0.9.x (from 0.9.1) | 0.9.1 |

Command Line 0.10 and 0.11 have no adapter release. For the resolver itself, see
[Translate a RunicArtifex.CommandLine app](command-line.md).

## Register both catalogs in one context

One `TranslationContext` holds your catalog and both framework catalogs, so one locale switch changes all of
them. Without dependency injection, for a command-line app or a GUI app with a command line:

```csharp
TranslationContext translations = TranslationContext.CreateBuilder()
    .AddCatalog(AppTextCatalog.Registration)
    .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)   // rax-command-line
    .AddCatalog(RaxViewsTranslations.CatalogRegistration)           // rax-views (desktop apps)
    .AddOverlays(AppTextCatalog.Overlays)                      // your build-time overrides of all three
    .Build("de");

var app = new CommandApp(GeneratedCommandCatalog.Create())
{
    Culture = CultureInfo.GetCultureInfo("de"),
    TextResolver = new TranslationCommandTextResolver(translations, AppTextCatalog.CatalogId),
};
using var platformTexts = RaxViewsTranslations.FollowPlatformTexts(translations);
await translations.SetLocaleAsync("de");   // application, command-line and Views text together
```

With `RunicArtifex.Translations.Hosting`:

```csharp
services.AddRaxTranslations(options => options.InitialLocale = settings.Language)
    .AddCatalog(AppTextCatalog.Registration, context => new AppText(context))
    .AddOverlays(AppTextCatalog.Overlays);
services.AddRaxCommandLineTranslations(AppTextCatalog.CatalogId);   // rax-command-line + ICommandTextResolver
services.AddRaxViewsTranslations();                                 // rax-views
```

`AddRaxCommandLineTranslations(applicationCatalogId)` adds `rax-command-line` to the shared context and
registers an `ICommandTextResolver` over that context; set it as `CommandApp.TextResolver`. The application
catalog you name must be registered with the context. For what `AddRaxViewsTranslations()` sets up, see the
[RunicArtifex.Application.Views.Translations README](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Application.Views.Translations/README.md#use-it).

**Use the context or builder constructor.** The snapshot and manager constructors of
`TranslationCommandTextResolver` use the adapter's built-in `rax-command-line` snapshot, without the
context's overlays, so a build-time override or a run-time overlay of the command-line text is ignored there.
Use `new TranslationCommandTextResolver(context, applicationCatalogId)`, or the `TranslationContextBuilder`
constructor to resolve in the invocation culture.

## Overrides

### Build time

List the framework catalogs in your `rax.json` and write override files beside your sources:

```json
"overrides": [
  { "catalog": "rax-command-line", "from": "RunicArtifex.Translations.CommandLine" },
  { "catalog": "rax-views", "from": ["RunicArtifex.Application.Views.Translations", "@runic-artifex/views-translations"] }
]
```

```text
translations/
  rax.json
  overrides/rax-command-line/de.ramf2
  overrides/rax-views/en.ramf2
```

An override file uses the catalog's message names and keeps each message's inputs. To reword the hint line
after a usage error (`hints.usage`):

```ramf2
# translations/overrides/rax-command-line/de.ramf2
hints {
  usage =
    .input {$command :string}
    {{Hilfe zum Aufruf: "{$command}".}}
}
```

The build validates each override against the packed catalog and compiles it into `AppTextCatalog.Overlays`;
register those with `.AddOverlays(...)` as above. A file for a locale the catalog lacks, such as `fr.ramf2`,
adds that locale. Precedence is locale-first: a German user sees the built-in German where you override only
the English text. `rax-translations overrides add <catalog> --locale <tag> --key <key>` scaffolds an
override. Details: [Build-time overrides](composition.md#build-time-overrides).

### Run time

Attach an overlay to a framework catalog, for example packs that ship outside the application:

```csharp
.AddOverlay(TranslationOverlay.FromPacks(TranslationCommandTextResolver.CatalogId, packs, [new TranslationOverlayLocale("fr")]))
```

Overlays are checked key by key; see [Overriding library text](composition.md#overriding-library-text). On the
page, `installLocalePack` from `virtual:rax-translations/rax-views/dynamic` does the same for `rax-views`.

### Removed keys

When a framework release removes a key you override, your build fails with `RAXTR0103` until you delete the
override. The same error catches a typo: "Catalog 'rax-command-line' has no message 'hints.usgae' to
override. Did you mean 'hints.usage'?". At run time, an overlay or pack message whose key the running catalog
lacks is skipped and listed in `TranslationCatalogStatus.OverlayDiagnostics` with the reason
`TranslationOverlayDiagnosticReason.UnknownKey`, and the framework's text is used. Removed keys are named in
the release notes and in the key list.

### Messages named after command-line framework keys

A message in your own catalog named after a framework key, such as `diagnostics.unknownOption`, has no
effect: `TranslationCommandTextResolver` asks your catalog only for keys that are not framework keys, such as
your `DescriptionKey` text (see [How keys are resolved](command-line.md#how-keys-are-resolved)). When the
project references `RunicArtifex.Translations.CommandLine`, the build reports each such message as a warning,
[`RAXTR0107`](diagnostics.md#raxtr0107), which names the key.

Up to 0.14 such a message overrode the command-line text, a second override path that 0.14 deprecated and
0.15 removed. To keep the text, move each message to `overrides/rax-command-line/<locale>.ramf2` with the
same name and inputs, add the `rax-command-line` entry to `overrides` as above, and use a context-based
resolver with `.AddOverlays(AppTextCatalog.Overlays)` (see
[Register both catalogs in one context](#register-both-catalogs-in-one-context)). The snapshot and manager
constructors ignore overlays, so an application that overrides framework text switches to
`new TranslationCommandTextResolver(context, AppTextCatalog.CatalogId)`, the `TranslationContextBuilder`
constructor, or `AddRaxCommandLineTranslations()`. The build then checks every override against the
framework catalog (`RAXTR0103`).

## What has no text, and what stays English

**No end-user text**, so nothing to translate: `RunicArtifex.Translations`, `.Hosting`, `.Wpf`, `.Build`,
`.Generator`, `.Authoring` and `.Tooling`; the npm packages `translations-svelte`, `translations-sveltekit`
and `vite-plugin-rax-translations`; `RunicArtifex.CommandLine.Testing`; the SDK's asset,
server, test and analyzer packages, and its platform packages beyond the dialog titles above.

**Stays English on purpose:**

- exception messages, logs, traces and events, and build diagnostics (`RAXTRxxxx`, `RAXCLI9xxx`, `RAX*`);
- the `message` fields of the Bridge and the host protocol, which are diagnostics;
- development-only UI, such as the missing-view placeholders of the page outlets and the Vite dev overlay;
- developer and translator tools: `dotnet rax`, `rax-translations`, the Translations Editor and the IDE
  extensions;
- the `[key]` missing-message marker of `RunicArtifex.Translations.Wpf`, a deliberate developer signal;
- CS-WebUI's own pages, which live in the CS-WebUI repository; see
  [Runic Artifex's own text](https://github.com/Runic-Artifex/sdk/blob/main/packages/dotnet/RunicArtifex.Application.Views.CsWebUi/README.md#runic-artifexs-own-text).

Text your application supplies is yours to translate: menu items, notifications, `[Command]` descriptions,
hosted-region fallbacks, and polkit and macOS authorization messages.

## Check it in your tests

```csharp
foreach (string id in new[] { TranslationCommandTextResolver.CatalogId, RaxViewsTranslations.CatalogId })
    Assert.True(translations.TryGetManager(id, out _), id + " is not registered");
Assert.Contains("de", translations.SupportedLocales);   // every catalog, framework included, has German
```

`SupportedLocales` lists the locales in which every catalog shows its own text, so a locale you add only to
your catalog is missing from it. Both framework catalogs also report such a locale once at run time:

- `rax-views` logs event 1261 (`LocalesWithoutRaxViewsText`) when the first window opens;
- `rax-command-line`: when your catalog has text in the requested language and the framework catalog does
  not, the resolver writes a trace warning (`Trace.TraceWarning`), once per resolver; it never writes to standard
  error.

An override file for that locale, as above, fixes either.

## German

Both catalogs follow one style, so an application's German reads as if it were written in German. Follow it
for new framework text and for your overrides.

- **Formal *Sie*:** "Geben Sie eine Zahl ein.", "Meinten Sie '…'?".
- **Platform terms:** *Abbrechen*, *Datei öffnen*, *Ordner*, *Strg*, *Umschalt*, *Alt*, *Unbenannt*.
- **Command-line terms:** *Aufruf* (usage), *Befehle*, *Optionen*, *Argumente*.
- ***Verzeichnis* on the command line, *Ordner* in the GUI:** path kinds and errors say *Verzeichnis*, dialog
  titles say *Ordner*.
- **Quotes:** ASCII `'…'` and `"…"` in terminal text, which is copied and pasted and may reach consoles without
  Unicode; „…" in GUI text.
- **Punctuation:** full sentences end with a period; labels and headings do not ("Hilfe anzeigen",
  "Datei speichern").

| English | German | Where |
| --- | --- | --- |
| Usage | Aufruf | command line |
| command, Commands | Befehl, Befehle | command line |
| option, Options | Option, Optionen | command line |
| argument, Arguments | Argument, Argumente | command line |
| default | Standard | command line |
| required | erforderlich | command line |
| file | Datei | both |
| directory | Verzeichnis | command line |
| Open Folder | Ordner öffnen | GUI |
| Open File, Save File | Datei öffnen, Datei speichern | GUI |
| Untitled | Unbenannt | GUI |
| Ctrl, Shift, Alt | Strg, Umschalt, Alt | GUI |
| command line | Befehlszeile | command line |
| response file | Antwortdatei | command line |
| environment variable | Umgebungsvariable | command line |
| completions | Vervollständigungen | command line |
| is not recognized | ist unbekannt | command line |
| Did you mean …? | Meinten Sie …? | command line |
| whole number | ganze Zahl | both |
| prompts (are disabled) | Abfragen (sind deaktiviert) | command line |
| Arrow keys, Enter, Space | Pfeiltasten, Eingabetaste, Leertaste | command line |
| Cancelled, Done | Abgebrochen, Fertig | command line |

New or changed German in either catalog carries a `@context` comment saying where the text appears. The
maintainer reviews all new and changed German of both catalogs once per release train, on one generated page,
before the release is approved.
