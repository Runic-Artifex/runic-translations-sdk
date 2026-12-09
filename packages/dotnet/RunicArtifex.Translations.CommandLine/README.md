# RunicArtifex.Translations.CommandLine

`RunicArtifex.Translations.CommandLine` translates the help, errors, prompts and
faults of a [RunicArtifex.CommandLine](https://github.com/Runic-Artifex/command-line)
app with Runic Artifex Translations. It ships English and German text for every
framework key, so a German invocation shows no English framework text and you
write no key mapping.

```csharp
using System.Globalization;
using RunicArtifex.CommandLine;
using RunicArtifex.CommandLine.Generated;
using RunicArtifex.Translations;
using RunicArtifex.Translations.CommandLine;

TranslationContext translations = await TranslationContext.CreateBuilder()
    .AddCatalog(AppTextCatalog.Registration)
    .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)
    .BuildAsync("de");
return await new CommandApp(GeneratedCommandCatalog.Create())
{
    Culture = CultureInfo.GetCultureInfo("de"),
    TextResolver = new TranslationCommandTextResolver(translations, AppTextCatalog.CatalogId),
}.RunAsync(args);
```

## Versions

The adapter carries the Translations version and supports exactly one
RunicArtifex.CommandLine minor (lockstep): its package depends on
`RunicArtifex.CommandLine` `[0.y.0, 0.(y+1).0-0.0)` and on `RunicArtifex.Translations` and
`RunicArtifex.Translations.Hosting` of its own minor. Every RunicArtifex.CommandLine minor is
followed in the same release train by a Translations release whose adapter
covers every key of it, and patches add no keys. Use the pair from one row:

| RunicArtifex.Translations.CommandLine | RunicArtifex.CommandLine |
| --- | --- |
| 0.16.x | 0.15.x |
| 0.15.x | 0.14.x |
| 0.14.x | 0.13.x |
| 0.13.x | 0.13.x |
| 0.12.x | 0.13.x |
| 0.11.x | 0.13.x |
| 0.10.x | 0.12.x |
| 0.9.x | 0.9.x |

RunicArtifex.CommandLine 0.10 and 0.11 have no adapter release; use RunicArtifex.CommandLine 0.12 or later with the matching adapter row.
Another combination is NuGet warning `NU1608` at restore and can show English
framework lines. The text itself comes from the RunicArtifex.CommandLine package: it
carries the `rax-command-line` catalog sources under `translations/`
(`rax.json`, `en.ramf2`, `de.ramf2` and the key list `text-keys.json`), and this
package compiles exactly the text of the Command Line release it is built
against, so a key and its German cannot drift apart.

## Framework text and your text

Framework text comes from the `rax-command-line` catalog (English and
German). Your catalog translates your `DescriptionKey` values; change framework
text with an override file, `translations/overrides/rax-command-line/<locale>.ramf2`,
which the build checks. A message in your catalog named after a framework key
has no effect: the resolver never asks your catalog for framework keys, and the
build reports such a message as `RAXTR0107`, naming the key (up to 0.14 it
overrode the framework text, a second override path that 0.15 removed). A key
without text returns `null`, so RunicArtifex.CommandLine writes its English text.

Lead with a context, as above: the resolver follows the context's locale, and
the context's overlays apply to the framework text, including the build-time
overrides of your `rax.json` (`translations/overrides/rax-command-line/<locale>.ramf2`,
added with `.AddOverlays(AppTextCatalog.Overlays)`). The constructors over an
`ITranslationSnapshot` or `ITranslationManager` use the built-in framework text
without the context's overlays, so a build-time override of
`rax-command-line` is ignored there. To resolve in the invocation culture
(`CommandApp.Culture`) itself, pass a `TranslationContextBuilder`; the resolver
builds one context per culture.

### The culture-mismatch report

A context, manager or snapshot brings its own locale. When the invocation
culture (`CommandApp.Culture`, else `CultureInfo.CurrentUICulture`) names
another language, the text keeps that locale, while RunicArtifex.CommandLine formats
values in the culture. The resolver reports this once, as a
`Trace.TraceWarning`: a debugger shows it, and so does a trace listener your
application adds. It never writes to standard error, so `--format json` and
`CommandJsonOutputOptions.QuietStandardError` keep their output as configured.

A command line that is in one language on purpose, such as a German one run on
a machine whose display language is English, needs no change; set
`ReportCultureMismatch = false` to leave the report out:

```csharp
TextResolver = new TranslationCommandTextResolver(translations, AppTextCatalog.CatalogId)
{
    ReportCultureMismatch = false,
},
```

To have the text follow the culture instead, create the context from the
invocation culture or pass a `TranslationContextBuilder`. With
`AddRaxCommandLineTranslations`, register your own `ICommandTextResolver`
with the option set; a resolver the application registers wins.

The resolver also traces once when your text has a locale that
`rax-command-line` lacks; an override file for that locale adds it.

With `RunicArtifex.Translations.Hosting`, `services.AddRaxCommandLineTranslations(AppTextCatalog.CatalogId)`
adds the catalog to the shared context and registers an `ICommandTextResolver`
over it; give that resolver to `CommandApp.TextResolver`.

For other languages, register `TranslationCommandTextResolver.CatalogRegistration`
in the builder and attach a `TranslationOverlay` for
`TranslationCommandTextResolver.CatalogId`, such as French packs:

```csharp
TranslationContextBuilder catalogs = TranslationContext.CreateBuilder()
    .AddCatalog(AppTextCatalog.Registration)
    .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)
    .AddOverlay(TranslationOverlay.FromPacks(TranslationCommandTextResolver.CatalogId, packs, [new TranslationOverlayLocale("fr")]));
var resolver = new TranslationCommandTextResolver(catalogs, AppTextCatalog.CatalogId);
```

[Framework text](https://github.com/Runic-Artifex/translations/blob/main/docs/guides/translations/framework-text.md)
lists every framework catalog, how to register and override it, and the German
style guide.

## Message names

A text key becomes a message name by removing each hyphen and capitalizing the
letter after it: `help.show-help` is `help.showHelp`, `diagnostics.unknown-option`
is `diagnostics.unknownOption` and `faults.RAXCLI4000` is unchanged.
`TranslationCommandTextResolver.GetMessageName` applies the rule. Name each
input after the framework argument, or after its position:

```ramf2
commands {
  greet = Grüßt eine Person
}
diagnostics {
  unknownOption =
    .input {$option :string}
    {{Unbekannte Option {$option}.}}
}
```

The [`RunicArtifex.CommandLine`](https://www.nuget.org/packages/RunicArtifex.CommandLine) README links the framework text key
table, which lists every key and its argument names. A message may use only some of the
arguments; `{$arg0}`, `{$arg1}` and so on name them by position, which also
covers diagnostics your app creates. A message is skipped, and the next source
of text is used, when it declares an input the framework does not supply or
cannot be formatted. Inputs are `:string`, or `:integer` and `:number` for
arguments that are invariant numbers.

Name lookup uses `ITranslationSnapshot.TryGetKey` and `TryGetPlaceholders`,
which compiled snapshots implement. The adapter is trimming- and
NativeAOT-compatible.
