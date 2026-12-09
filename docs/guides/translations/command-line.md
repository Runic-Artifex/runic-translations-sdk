# Translate a RunicArtifex.CommandLine app

`RunicArtifex.Translations.CommandLine` connects a
[RunicArtifex.CommandLine](https://github.com/Runic-Artifex/command-line) app to
Runic Artifex Translations. Its `TranslationCommandTextResolver` translates help
labels, parse and value errors, `CommandPrompts` hints and errors, faults and
your `DescriptionKey` and `LongDescriptionKey` values. It ships English and German text for every
framework key, so you translate only your own text and write no key mapping.

```sh
dotnet add package RunicArtifex.CommandLine
dotnet add package RunicArtifex.Translations
dotnet add package RunicArtifex.Translations.Build
dotnet add package RunicArtifex.Translations.CommandLine
```

```csharp
CultureInfo culture = CultureInfo.GetCultureInfo("de");
TranslationContext translations = await TranslationContext.CreateBuilder()
    .AddCatalog(CliTextCatalog.Registration)
    .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)
    .AddOverlays(CliTextCatalog.Overlays)
    .BuildAsync(culture.Name);
return await new CommandApp(GeneratedCommandCatalog.Create())
{
    Culture = culture,
    TextResolver = new TranslationCommandTextResolver(translations, CliTextCatalog.CatalogId),
}.RunAsync(args);
```

Lead with a context: the framework text then follows the context's locale and
its overlays, including your build-time overrides of `rax-command-line`. The
constructors over a snapshot or a manager use the built-in framework text
without those overlays. With `RunicArtifex.Translations.Hosting`,
`services.AddRaxCommandLineTranslations(CliTextCatalog.CatalogId)` registers
the catalog and an `ICommandTextResolver` over the shared context.
[Framework text](framework-text.md) lists both framework catalogs, their
overrides and the German style guide.

Your catalog holds the text behind your `DescriptionKey` values, and behind
the `LongDescriptionKey` of a `[Command]` or `[CommandGroup]`, whose extended
help keeps the message's paragraphs and indented lines:

```ramf2
commands {
  greet = Grüßt eine Person
}
arguments {
  name = Name der Person
}
```

With `de`, `greet --help` prints `Aufruf: localized greet <name> [Optionen]`
an unknown option prints `Die Option '--unknown' ist unbekannt.`, the usage
line and `Weitere Informationen erhalten Sie mit "localized greet --help".`, and
a missing argument prints `Das Argument <name> fehlt.`. Since RunicArtifex.CommandLine
0.13 the framework names an argument by its placeholder (`<name>`, or its
`ValueName` such as `<Container-Pfad>`) and the options in a `[requires: …]` or
`[conflicts: …]` note by their spelling in the app's syntax (`[erfordert: /factor]`,
`[schließt aus: /l]` with the Windows slash syntax), and help shows no default
for flags. Since 0.15 the `--version` row (`help.show-version`, `Version anzeigen`)
appears only in root help, not in a command's or a group's help, and a usage error
of a root command (`RootCommand`) ends with root help's usage line and
`Weitere Informationen erhalten Sie mit "localized --help".`. The adapter's German
text is unchanged; only these arguments and rows differ. The
[localized example](../../../examples/command-line/localized/README.md) is a
complete app that is also published with NativeAOT in CI.

To follow the user's display language, use `CultureInfo.CurrentUICulture`
instead of a fixed culture. Under `LANG=C` it is the invariant culture, whose
name is empty; `CreateManagerAsync("")` then uses the base locale, and the
built-in framework text is English.

## How keys are resolved

The resolver turns a text key into a message name by removing each hyphen and
capitalizing the letter after it (`TranslationCommandTextResolver.GetMessageName`):

| Text key | Message |
| --- | --- |
| `help.usage` | `help.usage` |
| `help.show-help` | `help.showHelp` |
| `help.path-kind.file` | `help.pathKind.file` |
| `diagnostics.unknown-option` | `diagnostics.unknownOption` |
| `faults.RAXCLI4000` | `faults.RAXCLI4000` |
| `hints.RAXCLI5000` | `hints.RAXCLI5000` |
| `commands.greet` (a `DescriptionKey`) | `commands.greet` |
| `commands.greet-details` (a `LongDescriptionKey`) | `commands.greetDetails` |

Framework text comes from the adapter's `rax-command-line` catalog, which
ships English and German, with your build-time overrides
(`translations/overrides/rax-command-line/<locale>.ramf2`) when you use a
context; see [Framework text](framework-text.md#overrides).

Your catalog translates only your own keys, such as your `DescriptionKey`
values. The resolver never asks it for a framework key, so a message in your
catalog named after one, such as `help { usage = Synopsis }`, has no effect: the
build reports it as [`RAXTR0107`](diagnostics.md#raxtr0107), which names the key.
Up to 0.14 such a message overrode the framework text, a second override path
that 0.14 deprecated and 0.15 removed; move it to an override file as described
in [Framework text](framework-text.md#overrides). For each key, framework text
follows the framework catalog's fallback chain (`de-CH`, then `de`, then the
default locale) with your overrides and overlays applied, and your own text
follows your catalog's. A key without text returns nothing, and
RunicArtifex.CommandLine writes its English text.

Every framework key has a message in the built-in catalogs. Since
RunicArtifex.CommandLine 0.14, the `RAXCLI4001` fault (a prompt that cannot be asked)
always shows the more specific `diagnostics.prompt-*` text, and the
`faults.RAXCLI4001` key is retired; to change that text, override the
`diagnostics.prompt*` messages.

A message receives the framework's arguments through inputs named after them,
as listed in the
[framework text key table](https://github.com/Runic-Artifex/command-line/blob/main/docs/guides/command-line/text-keys.md),
or after their position, `{$arg0}`, `{$arg1}` and so on. A message may use only
some arguments. The resolver skips a message that declares an input the
framework does not supply or that fails to format, and RunicArtifex.CommandLine then
writes its English text. In an override file
(`translations/overrides/rax-command-line/de.ramf2`):

```ramf2
diagnostics {
  unknownOption =
    .input {$option :string}
    {{Die Option {$option} gibt es nicht.}}
}
```

## Choosing the locale

| Constructor | Locale |
| --- | --- |
| `new TranslationCommandTextResolver()` | The invocation culture; built-in text only. |
| `new TranslationCommandTextResolver(snapshot)` | The snapshot's requested locale. |
| `new TranslationCommandTextResolver(manager)` | The manager's current locale; follows switches. |
| `new TranslationCommandTextResolver(context, CliTextCatalog.CatalogId)` | The `ITranslationContext`'s requested locale; follows switches. |
| `new TranslationCommandTextResolver(builder, CliTextCatalog.CatalogId)` | The invocation culture: one context per culture is built from the `TranslationContextBuilder`. |

RunicArtifex.CommandLine formats values in `CommandApp.Culture`. With a snapshot,
manager or context, the text uses that object's locale instead.

### The culture-mismatch report

When the invocation culture (`CommandApp.Culture`, else
`CultureInfo.CurrentUICulture`) names another language than a snapshot's,
manager's or context's locale, such as a manager created with the default `en`
and `Culture = de`, the resolver keeps the translation locale, so the text stays
in one language, and reports it once for that resolver with
`Trace.TraceWarning`:

```text
RunicArtifex.Translations.CommandLine: the invocation culture 'de' differs from the translation locale 'en'; command-line text uses the translation locale. ...
```

The report goes to the trace only: a debugger shows it, and so does a trace
listener the application adds. It is never written to standard error, under any
output mode, so the JSON output with `QuietStandardError = true` keeps standard
error empty. (Before Translations 0.17 the resolver also wrote the line to
standard error, with no way to turn it off.) The report does not apply to
`new TranslationCommandTextResolver()` or to the `TranslationContextBuilder`
constructor, which resolve in the culture itself.

The report is not an error. A command line that is in one language on purpose,
such as a German one run on a machine whose display language is English, needs
no change; set `ReportCultureMismatch = false` to leave the report out:

```csharp
TextResolver = new TranslationCommandTextResolver(translations, CliTextCatalog.CatalogId)
{
    ReportCultureMismatch = false,
},
```

With `AddRaxCommandLineTranslations`, register your own `ICommandTextResolver`
with the option set; a resolver the application registers wins.

If the text should follow the culture instead, create the manager from the
invocation culture, as above, or pass a `TranslationContextBuilder`:

```csharp
TextResolver = new TranslationCommandTextResolver(
    TranslationContext.CreateBuilder().AddCatalog(CliTextCatalog.Registration),
    CliTextCatalog.CatalogId),
```

## Other languages

The built-in catalog has English and German. To add French, or to replace
framework text with packs that ship outside the app, register the framework
catalog in a context and attach an overlay to it. The overlay is checked key by
key (see [catalog composition](composition.md)), and only the keys it has are used;
every other key falls back along the framework catalog's chain:

```csharp
TranslationContextBuilder catalogs = TranslationContext.CreateBuilder()
    .AddCatalog(CliTextCatalog.Registration)
    .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)
    .AddOverlay(TranslationOverlay.FromPacks(TranslationCommandTextResolver.CatalogId, packs, [new TranslationOverlayLocale("fr")]));
TextResolver = new TranslationCommandTextResolver(catalogs, CliTextCatalog.CatalogId),
```

The packs are the `rax-command-line.fr.locale-v5.json` artifacts that
`rax-translations generate --emit-json` writes for a project whose catalog is
`rax-command-line`; their messages use the framework message names
(`help.usage`, `diagnostics.unknownOption`) and the inputs of the built-in messages. Your own catalog
cannot translate framework keys: a message there named after one has no effect (`RAXTR0107`).

## Packages and versions

The adapter and RunicArtifex.CommandLine move in lockstep: each Translations minor
supports exactly one RunicArtifex.CommandLine minor, and its package depends on
`RunicArtifex.CommandLine` `[0.y.0, 0.(y+1).0-0.0)`. The adapter compiles the
`rax-command-line` catalog from the sources that the RunicArtifex.CommandLine
package carries under `translations/` (`rax.json`, `en.ramf2`, `de.ramf2` and
the key list `text-keys.json`), so it has text for every key of exactly the
Command Line release it is built against, and reads each key's argument names
from that release's `CommandTextKeys`.

| RunicArtifex.Translations.CommandLine | RunicArtifex.CommandLine |
| --- | --- |
| 0.17.x | 0.16.x |
| 0.16.x | 0.15.x |
| 0.15.x | 0.14.x |
| 0.14.x | 0.13.x |
| 0.13.x | 0.13.x |
| 0.12.x | 0.13.x |
| 0.11.x | 0.13.x |
| 0.10.x | 0.12.x |
| 0.9.x | 0.9.x |

RunicArtifex.CommandLine 0.10 and 0.11 have no adapter release. Another combination
is NuGet warning `NU1608` at restore, and keys the adapter does not know stay
English. Every RunicArtifex.CommandLine minor is followed in the same release train
by a Translations release for it, and patches add no keys.
