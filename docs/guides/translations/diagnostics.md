# Diagnostics

The Runic Artifex Translations compiler reports `RAXTR` diagnostics. The same IDs and
messages appear in every host: the C# source generator in
`RunicArtifex.Translations.Build` (as compiler errors and warnings), the
`rax-translations` tool (`validate`, `generate`, `verify`, `serve`), the
language server and the editor. Each message names the specific problem; this
page explains what each ID covers and how to fix it. Locations use the source
file, a one-based line and column, and UTF-16 columns. The generator's help
links open this page at the release tag of the package you use.

Most diagnostics are errors and stop generation. `RAXTR0010`, `RAXTR0011`, `RAXTR0021`
and the quality checks `RAXTR0094`–`RAXTR0098` follow the project's `validation`
policies (`allow`, `warning` or `error`), which a locale entry in `locales` can
override for that locale (`{ "tag": "fr", "fallback": "en", "validation": {
"translationCompleteness": "warning" } }`). The quality checks are warnings by
default, so a project that treats warnings as errors sees them as errors; and some `RAXTR0051` reports are warnings, as are `RAXTR0068`, `RAXTR0069`, `RAXTR0071`,
`RAXTR0076`, `RAXTR0077`, `RAXTR0078`, `RAXTR0084`, `RAXTR0090`, `RAXTR0091`, `RAXTR0093`, `RAXTR0105` and `RAXTR0107`. `RAXTR0085` is informational.

## RAXTR0001

Translation source is unreadable or malformed. A source file could not be read,
is not valid UTF-8, or `rax.json` contains a duplicate JSON property. Save the
file as UTF-8 and remove the duplicate property.

## RAXTR0002

Translation inputs are duplicated or ambiguous. The same normalized source path
was supplied twice, or the generator received zero or several `rax.json`
projects. A C# project compiles exactly one translation project; check the
`AdditionalFiles` marked `RaxTranslationKind="Project"`.

## RAXTR0003

Translation project schema is not supported. `rax.json` declares a
`schemaVersion` or `$schema` this compiler does not support. Use
`"schemaVersion": 1` and the published `project-v1.schema.json` URI, or upgrade
the tool and packages together.

## RAXTR0004

Locale is invalid or not declared. A locale tag is not a valid BCP 47 tag, a
locale appears twice, the base locale is not declared, or a source file uses a
locale missing from `locales`. Declare every locale in `rax.json` and name
files after canonical tags. For `pseudoLocales`: a tag other than `en-XA` or
`ar-XB`, a duplicate, a tag that is also in `locales`, or source files of a
pseudo-locale while pseudo-locales are generated
([Pseudo-locales](ramf2.md#pseudo-locales)).

## RAXTR0006

Catalog ID or generated code name is invalid. The catalog ID, `code.namespace`
or `code.className` cannot be used. Catalog IDs are lowercase identifiers with
dots or dashes; namespaces and class names must be ASCII C# identifiers.

## RAXTR0009

Base locale defines no messages. The base locale has no source files, or it
defines no message, so no typed catalog can be generated. Add at least one
message to the base locale.

## RAXTR0010

Locale lacks a translation for a base-locale message. For example: `Locale 'de'
does not translate 'commands.remove' from base locale 'en'.` The diagnostic
points at the locale's file beside the base-locale file of the message, or at
the locale in `rax.json` when the locale has no such file. A translation that
exists but fails to compile reports its own error instead. Translate the
message, or relax `validation.translationCompleteness` to `warning` or `allow`
to fall back. A locale entry's own `validation` applies to that locale only, so
`de` can be required to be complete while `fr` may lag:
`"locales": ["en", "de", { "tag": "fr", "fallback": "en", "validation": { "translationCompleteness": "warning" } }]`.

## RAXTR0011

Locale defines a message the base locale does not have. For example: `Locale
'de' defines 'commands.remov', which base locale 'en' does not define. Did you
mean 'commands.remove'?` Translations may only use keys of the base locale; the
closest base-locale key is suggested when one is similar. Remove or rename the
message, add it to the base locale, or set `validation.extraLocaleKeys`
(`allow` turns the check off).

## RAXTR0012

Locale fallback is invalid. The base locale declares a fallback, or a fallback
names an undeclared locale. Only non-base locales have fallbacks, and they must
name declared locales.

## RAXTR0013

Locale fallback does not reach the base locale. A chain of fallbacks forms a
cycle or ends without reaching the base locale. Make every chain end at the base
locale.

## RAXTR0014

Message pattern is malformed. A pattern has an unmatched `{` or `}` or an
invalid placeholder. Quote literal braces and close every expression.

## RAXTR0016

Translation changes the message's caller inputs. A translation introduces an
input the base-locale message does not declare, or gives an input another type.
Callers use the base locale's inputs, so translations must keep them.

## RAXTR0018

Generated name collides or is reserved. Two resource paths map to the same
generated key, a generated hint or class name collides, or a name is a reserved
Windows file name such as `CON`. Rename one of the resources or the class.

## RAXTR0019

Project member or source encoding is invalid. A `rax.json` member has the
wrong JSON type or an invalid value (for example `visibility` or a validation
policy), or a message is not valid UTF-8.

## RAXTR0021

Message has an empty variant. A variant of a message has no content. This is
allowed by default; `validation.emptyValues` turns it into a warning or an error.

## RAXTR0022

Compiler limit exceeded. A document, message, nesting depth, input count, key
count or locale count exceeds the compiler's configured limit. Split large
resources or reduce the catalog.

## RAXTR0024

Referenced RunicArtifex.Translations runtime ABI is incompatible. The project
references a `RunicArtifex.Translations` runtime that does not run the generated code's
ABI, or no runtime at all. Code generated by release N runs on runtime N or later
within the same minor before 1.0 (the same major from 1.0), so reference
`RunicArtifex.Translations` at the version of `RunicArtifex.Translations.Build` or later. Generated code also checks the ABI of the
runtime that is loaded and throws `InvalidOperationException` with this ID when
an older runtime runs it.

## RAXTR0031

Built-in formatter does not support the content locale. A plural, ordinal,
relative-time, list, currency, unit or compact-notation formatter is used for a
locale that the pinned CLDR data does not cover. Every CLDR locale is covered, including regional and script
variants such as `pt-PT`, `sr-Latn` and `zh-TW`; a locale with CLDR data but no
plural rules of its own (`agq`, `rw`, `mi`) uses CLDR's root rule, which selects
`other`. So the diagnostic only reports languages without CLDR data, such as
`tlh`; see [capabilities](capabilities.md). Use a supported locale or avoid the
formatter for that locale.

## RAXTR0041

MF2 variable or function is invalid. A variable name is invalid, a variable has
conflicting declarations, or a message calls an unsupported function. See the
[RAMF2 guide](ramf2.md) for the supported functions.

## RAXTR0050

RAMF2 resource syntax is invalid. A grouped `.ramf2` file has a structural error,
or a direct `.mf2` file name is not an identifier.

## RAXTR0051

Message metadata is invalid or unknown. `@param` documents a missing input,
`@example` is not a JSON object matching the message inputs, or `@maxLength` is
not one positive whole number (errors). Unknown
`@` metadata is preserved but reported as a warning.

## RAXTR0052

Translation source layout is invalid. A source is outside every source root,
mixes direct `.mf2` and grouped `.ramf2` files, or does not follow the
`{locale}/{message}.mf2` or `{locale}.ramf2` layout.

## RAXTR0054

Resource is declared more than once or conflicts. The same resource is declared
twice in one locale, or a path is a message in one locale and a group in another.

## RAXTR0060

Markup contract is invalid. A `markup` declaration in `rax.json` has an
invalid shape, unknown member, name or option.

## RAXTR0061

Inline markup is invalid. Markup in a message is unknown, unbalanced,
overlapping, nested too deeply, or uses the wrong standalone or paired form.

## RAXTR0062

Markup slot or project markup reference is invalid. A message does not satisfy
its declared markup slots, or `rax.json` refers to an unknown message or slot.

## RAXTR0065

Message is not executable in the RAMF2 profile. The message is valid MF2 but
uses a construct the `ramf2-execution-v2` runtime does not execute, such as
repeated selectors or formatting a constant local.

## RAXTR0066

MF2 syntax error. The message is not valid MF2 syntax.

## RAXTR0067

MF2 data model is invalid. The message parses but violates the MF2 data model:
for example a matcher without a catch-all variant, duplicate variant keys, or a
local used before its declaration.

## RAXTR0068

Referenced runtime lacks the readable C# surface. The C# source generator
found a `RunicArtifex.Translations` reference that predates the readable surface (its
`TranslationsCompatibility` has no `TypedSlotBindingsVersion`). The generator
still emits the encoded accessors, keys, catalog data and registration, but
skips `<ClassName>.Readable.g.cs`, so `text.Messages` is unavailable. Without
`TreatWarningsAsErrors`, the build stays green and code that does not use
`Messages` keeps building. With `TreatWarningsAsErrors`, RAXTR0068 fails the build
even when the code does not use `Messages`. Reference `RunicArtifex.Translations` at the
same version as `RunicArtifex.Translations.Build`. Only the source generator reports
this; `rax-translations generate --emit-csharp` cannot inspect references and
always writes the readable file.

RAXTR0068 is reported at no source location, so an `.editorconfig` section cannot
suppress it. Use one of these instead:

- `<NoWarn>$(NoWarn);RAXTR0068</NoWarn>` removes the warning.
- `<WarningsNotAsErrors>$(WarningsNotAsErrors);RAXTR0068</WarningsNotAsErrors>`
  keeps the warning but stops it from failing the build.
- A `.globalconfig` file (`is_global = true`) with
  `dotnet_diagnostic.RAXTR0068.severity = none` (or `suggestion`), added to the
  project as a `GlobalAnalyzerConfigFiles` item.

## RAXTR0069

Readable C# name is reserved or clashes. A message is left out of the readable
C# surface (`text.Messages`) because its key, or one of its slot IDs, is
reserved, or because a verbatim input name or slot ID equals the encoded name
of another input (or another slot) of the same message. When
`code.className` is `Messages` or `__readable`, which name members the facade
adds to the generated class, the whole readable surface is skipped and RAXTR0069
is reported once at `code.className`. Reserved message keys are the
`object` members (`Equals`, `GetHashCode`, `ToString`, `GetType`,
`MemberwiseClone`, `Finalize`, `ReferenceEquals`), `ReadableNameVersion`,
`__text`, and the class names `<ClassName>`, `<ClassName>Messages` and
`<ClassName>Slots`. A slot ID is reserved when it is an `object` member or equal
to the message key. The message stays available through its encoded member.
Rename the key, input or slot to fix it.

RAXTR0069 is also reported when a message key is the encoded name of another
message's reference factory: key `ToString` is reserved, so
`Class.References.r_546f537472696e67` is its factory, and a key
`r_546f537472696e67` cannot use that name too. Its factory keeps its own
encoded name; rename the key to fix it.

RAXTR0069 is reported at the `.ramf2` or `rax.json` location of the name, not in
a `.cs` file, so an `.editorconfig` `[*.cs]` section does not apply. To change
its severity, use one of the same mechanisms as RAXTR0068:

- `<NoWarn>$(NoWarn);RAXTR0069</NoWarn>` removes the warning;
- `<WarningsNotAsErrors>$(WarningsNotAsErrors);RAXTR0069</WarningsNotAsErrors>`
  keeps the warning but stops it from failing the build;
- a `.globalconfig` file (`is_global = true`) with
  `dotnet_diagnostic.RAXTR0069.severity = none` to remove the warning, or `error`
  to fail the build on it, added as a `GlobalAnalyzerConfigFiles` item. Put the
  key at the top level of the file, not inside a section.

The compiler cannot detect two collisions, because they are C# declarations in
the consumer's own code and produce ordinary C# errors instead of RAXTR0069:

- a user `partial` declaration of `<ClassName>` that already declares a member
  named `Messages`;
- user types named `<ClassName>Messages` or `<ClassName>Slots` in the same
  namespace as the generated class.

Rename the conflicting type or member, or move it to another namespace.

## RAXTR0070

Message content kind is invalid. A message is either inline (text and inline
markup) or a document (block elements such as `p`, `h`, `ul` and `ol` at the
top level). The kind comes from the base locale; a translation must have the
same kind, and every non-empty variant of one message must have the same kind.
Text, placeholders and inline markup cannot sit directly beside blocks at the
top level of a document; wrap them in `{#p}...{/p}`. A variant that holds only
whitespace or bidi marks counts as empty and fits either kind. See the
[RAMF2 document profile](../../../specs/translations/ramf2-document-profile-v1.md).

## RAXTR0071

Variant uses another variant's document structure. A translated variant has a
valid document structure, but it matches the source structure of a different
variant rather than the one with the same keys. The translation still builds;
check that the variants were not swapped.

## RAXTR0072

Document element is in an invalid position. `li` appears outside `ul` or `ol`,
something other than `li` appears inside a list, a list is nested inside `li`
(nested lists are not part of document profile v1), a block element appears
inside `p`, `h`, `li` or inline markup, or a block element appears in an inline
message below its top level.

## RAXTR0073

Document exceeds a structure limit. A document nests more than 16 element
levels (blocks and inline markup together) or has more than 4096 nodes.

## RAXTR0074

Translated document structure does not match the source. Translators can
change text and inline markup, but the block structure of a translated variant
(the block and list elements, their order and their options) must equal the
structure of one of the source variants. The message names the first difference,
for example `ul[1]/li[3]`, against the closest source variant.

## RAXTR0075

Reserved for a later document profile. The current compiler does not report it.

## RAXTR0076

Document block or list is empty. A `p`, `h` or `li` has no content after
whitespace normalization, or a `ul` or `ol` has no items. Empty blocks still
render, but usually indicate a mistake.

## RAXTR0077

Document heading skips a level. The first heading of a document is not level 1,
or a heading is more than one level deeper than the heading before it. Only the
base locale reports it; translations keep the source heading levels.

## RAXTR0078

Line break between Southeast Asian characters became a space. In documents a
line break inside text becomes one space, except next to CJK wide characters or
U+200B ZERO WIDTH SPACE. Thai, Lao, Khmer and Myanmar text does not separate
words with spaces, so join the lines or end the first line with U+200B.

## Other hosts

The C# source generator does not report `RAXTR0020` and `RAXTR0023`.

## RAXTR0020

Generated output path is invalid. The `rax-translations` tool and MSBuild
report it when a generated output path is invalid or escapes the output root,
or when a translation source, the output directory or the staging directory is
a symbolic link or reparse point. Keep generated paths inside the output root
(for MSBuild, `RaxTranslationsOutputPath` beneath `IntermediateOutputPath`) and
replace links with real files or directories.

## RAXTR0023

External translation pack is rejected. This is the runtime's classification of
a rejected external translation pack.
`RAXTR0023/markup-contract-version-mismatch` means the pack was built for another
Runic Artifex markup contract version (for example by an earlier compiler release);
rebuild the pack with the current compiler.
`RAXTR0023/document-structure-mismatch` means a document message in the pack has
a block structure that no base-locale variant of the generated contract has;
rebuild the pack from the same sources as the application. A document message
that breaks the block rules themselves (text outside a block, a misplaced
element, or a leaf that starts or ends with whitespace) is
`RAXTR0023/malformed-pattern`.
`RAXTR0023/malformed` also covers a `formatData` member (the CLDR data a pack
carries for its numbers, currencies, units and compact numbers) that breaks
the [embedded format data rules](../../../specs/translations/ramf2-execution-v2.md#embedded-format-data),
in both runtimes and in overlays as in exact packs.
`RAXTR0023/unsupported-function` (ESM) means an exact pack uses `:currency`,
`:unit` or compact notation, which the catalog was built without because none
of its messages uses them; an overlay skips such a message with the diagnostic
`unsupported-function`. Rebuild the catalog with a message that uses the
function.

## RAXTR0080

Translation XAML declaration is invalid. The optional XAML validator found malformed XML, an invalid Message declaration (missing/duplicate Key or properties), or a catalog assertion that names neither the local RaxTranslationProject nor a directly referenced project's catalog. Fix the declaration. External catalogs are not checked: remove the assertion, or set `RaxTranslationsValidateXaml="false"` on the file's `Page` or `RaxTranslationXaml` item to skip the file. Runtime-valued keys and sources are allowed; they are not evaluated during the build.

## RAXTR0081

Translation XAML message key is unknown. A static key does not exist on the generated readable surface of the catalog the file is checked against. The message suggests the closest readable key when one differs only in case, in `.`/`-` separators or by a few characters. Use the flattened readable name (for example, `application_title`), including its exact case. Encoded-only reserved names are not available to Message. A file without its own catalog assertion is checked against `RaxTranslationsXamlCatalog`; if its source is inherited at run time from another file, an `App.xaml` style or code-behind, skip it with `<Page Update="Views/OrderSummary.xaml" RaxTranslationsValidateXaml="false" />`. Design-time (`mc:Ignorable`) and `mc:AlternateContent` content is not checked.

## RAXTR0082

Translation XAML inputs do not match. The message names the problem: positional inputs with a gap (`Arg1` without `Arg0`), positional and named inputs mixed, a `MessageInput` name set twice or without a Name and Value, a name the message does not have, a missing input, or the wrong number of positional inputs. It lists the inputs the message takes; for the positional form it shows which `Arg` binds which input, for example `Arg0=email, Arg1=name`. The names are the generated method's readable C# parameter names; non-identifiers use their encoded fallback. Binding expressions are accepted as values and are checked by WPF at runtime.

## RAXTR0083

Translation XAML message kind does not match. `{rt:Message}` produces a plain string, so a message with inline markup needs `rt:TranslationProperties.RichMessage` on a `TextBlock`, and a plain message used with `RichMessage` should use `{rt:Message}` instead. Neither renders document messages; use `WpfDocumentRenderer` for those. The message names the adapter to use.

## RAXTR0084

Translation XAML binds several inputs by position. A message with two or more inputs is bound with `Arg0`..`Arg3`. Positions follow the generated method's parameters, which are sorted by input name, not by their order in the message text: for `edit_heading = Editing {$name} ({$email})`, `Arg0` is `email` and `Arg1` is `name`. The warning shows this mapping. Swapped bindings compile and show the wrong values, so use the named form, which binds each value by name and is checked against the catalog:

```xml
<rt:Message Key="edit_heading">
  <rt:MessageInput Name="name" Value="{Binding Name}"/>
  <rt:MessageInput Name="email" Value="{Binding Email}"/>
</rt:Message>
```

A message with a single input can keep `Arg0`. To keep positional bindings you have checked, suppress the warning with `NoWarn` or `.editorconfig`.

## RAXTR0085

Translation XAML keys under an explicit source are not checked. Static keys are checked against `RaxTranslationsXamlCatalog` only where that catalog applies. An explicit source may select another catalog at run time, so keys under it are skipped, and this information is reported once at the source's declaration with the first skipped key. A `Source=` on a `Message` affects only that message. An attached `rt:TranslationProperties.Source` affects its element's content, and also the file's templates, styles and resources, which may be instantiated under it. A `Setter` for `TranslationProperties.Source` can apply to any element, so it affects the whole file. If the source provides the local catalog, assert it for the file to check every key, including those with an explicit source:

```xml
<Page Update="Views/Checkout.xaml" Catalog="app" />
```

A message that names its catalog (`{rt:Message key, Catalog=acme.grid}`), and content under `rt:TranslationProperties.Source="{rt:CatalogSource acme.grid}"`, is checked against that catalog when it is the local or a referenced project's catalog. Otherwise the build cannot load it, and this diagnostic names the catalog and its first key once per file.

Keys of another catalog cannot be checked by the build; the WPF adapter still checks them when the XAML loads. Informational diagnostics appear in the IDE's error list but not in command-line build output; to see them there, raise the severity with `dotnet_diagnostic.RAXTR0085.severity = warning` in `.editorconfig` or a global analyzer config.

## RAXTR0086

An MSBuild name of `RunicArtifex.Translations.Build` was renamed or removed. The build
fails instead of ignoring the setting. Since 0.17 every public property, item and
metadata name starts with `Rax` (from 0.8 to 0.16, `Runic`):

| Old name | New name |
| --- | --- |
| `TranslationsGenerateOnBuild`, `TranslationsEmitJson`, `TranslationsEmitEsm` | `RaxTranslationsGenerateOnBuild`, `RaxTranslationsEmitJson`, `RaxTranslationsEmitEsm` |
| `TranslationsOutputPath`, `TranslationsOutputStamp`, `TranslationsWebOutputPath` | `RaxTranslationsOutputPath`, `RaxTranslationsOutputStamp`, `RaxTranslationsWebOutputPath` |
| `TranslationsToolCommand`, `TranslationsToolAdditionalArguments` | `RaxTranslationsToolCommand`, `RaxTranslationsToolAdditionalArguments` |
| `TranslationsXamlCatalog`, `TranslationsXamlReferencedCatalogs`, `TranslationsValidateXaml` (property and item metadata) | `RaxTranslationsXamlCatalog`, `RaxTranslationsXamlReferencedCatalogs`, `RaxTranslationsValidateXaml` |
| items `TranslationProject`, `TranslationMf2`, `TranslationXaml`, `TranslationsToolInput` | `RaxTranslationProject`, `RaxTranslationMf2`, `RaxTranslationXaml`, `RaxTranslationsToolInput` |

`TranslationsEmitTypeScript`, `TranslationsEmitTemplateManifest` and
`TranslationsEmitCpp` were removed: they selected emitters that do not exist.

**Fix:** rename the property, item or metadata as the message says, or delete a
removed property.

From 0.16 `RAXTR0086` is also the MSBuild code of the old-name guards of the Runic
Artifex rename (D079.11), with `RAXTR0110` for package IDs and `RAXTR0111` for
environment variables. Their list is
`build/RunicArtifex.Translations.RenamedNames.targets`, generated from
`eng/rename/old-names.json`. 0.16 listed no name; 0.17, the rename release,
lists 33 public build properties and items of 0.16, each reported once as
"The Runic Artifex Translations build property X is renamed to Y" (from 0.18;
0.17 said "Runic Translations"), and its 8 package
IDs (`RAXTR0110`), through 1.0.x. `RaxApplicationLocales`,
`RaxApplicationLocale`, `RaxTranslationProject` and
`RaxTranslationsGeneratedFile` are also read by the Runic Artifex SDK: a project that
sets both spellings, as it must while it builds on SDK 0.24, gets no error.

## rax-translations tool codes

The `rax-translations` tool (`RunicArtifex.Translations.Tool`) reports these codes
in the `rax.commandline/1` envelope. The fault of a failed command is an `RAXTR`
code; its diagnostics use the tool's block `RAXCLI8200`–`RAXCLI8299` of the
RunicArtifex.CommandLine application range. Exit code `1` means a command failure,
such as a `verify` difference or an inaccessible file; `2` an invalid
invocation or translation diagnostics; `3` an internal failure; `130` a
cancelled command.

Before 0.8 the tool reported these meanings with RunicArtifex.CommandLine's generator
codes: `RAXCLI9000` is now `RAXTR0087`, `RAXCLI9014` is `RAXTR0088` with `RAXCLI8214`
diagnostics, and `RAXCLI9001`–`RAXCLI9006`, `RAXCLI9011` and `RAXCLI9013` are `RAXCLI8201`–`RAXCLI8206`,
`RAXCLI8211` and `RAXCLI8213`. `RAXCLI9012` is no longer reported: translation
diagnostics keep their own `RAXTR` IDs.

## RAXTR0087

The translations command could not be completed. The fault of a failed command;
its diagnostics name the cause.

## RAXTR0088

`import-text` cannot import its input. The fault of a rejected import; one
`RAXCLI8214` diagnostic names each problem. The command exits with 2 and writes
nothing.

## RAXTR0089

`RunicArtifex.Translations.Build` could not write the `RunicArtifex.Translations` dependency
range into a packed library. Packing a project that uses the Build package
gives its `RunicArtifex.Translations` dependency the range `[N, next minor-0.0)` before
1.0, for example `[0.9.1, 0.10.0-0.0)`, and `[N, next major-0.0)` from 1.0: code
generated by release N runs on runtime N or later within the same minor before
1.0 and the same major from 1.0. The range is written into the `.nupkg`, the
`.snupkg` and a written `.nuspec`. The error names the I/O problem; fix it and
pack again, or set `RaxTranslationsStampRuntimeRange` to `false` to keep
NuGet's open range.

## RAXTR0090

A translation predates a change to its source. `validate` reports this warning
at the translation when the project has a review file, `<catalog>.review.json`
beside `rax.json`, and the file's entry for the key and locale records the
fingerprint of an older source: the base text or its placeholders changed after
the translation was made, imported or approved. The C# source generator does not
report it. Review the translation, then record it with
`rax-translations review mark --key <key> --locale <locale> --state approved`
(or `needs-review`). The Translations Editor reads the same file: it marks the
row **Source changed**, and setting the state again records the source it shows, also
while other locales are incomplete. See
[review state](../../../tools/RunicArtifex.Translations.Tool/README.md#track-review-state-and-stale-translations).

In an override source of a library catalog (`translations/overrides/<catalog>/<locale>.ramf2`), the language
server, the Translations Editor, `validate`, `status` and `rax-translations overrides list` report it when the
library's text of an overridden message changed since the override was written: its base text, or its text in the
overridden locale (or, for a locale the library lacks, in the locale it falls back to). `overrides add` and the editor
record both in `translations/overrides/<catalog>/<catalog>.review.json`, and a library update that changes either marks
the override. Compare the override with the library's new text, then keep it (**Keep override** in the editor) or
revert it to the library. An override review file that cannot be read is `RAXTR0091`; overrides of that catalog are not
written until it is fixed or deleted.

## RAXTR0091

The review file cannot be read. `validate` reports this warning at
`<catalog>.review.json` when it is not valid
`rax.translations.interchange-review/2` (or `/1`) JSON, or belongs to another
catalog. The message names the interchange code, such as `REVIEW-MALFORMED`.
Fix or delete the file; `review mark` refuses to overwrite it.

## RAXTR0092

An `xliff`, `import` or `review` command cannot use its document. The fault of an
`xliff export`, `xliff import`, `import --from` or `review mark` that stops before writing
anything; one `RAXCLI8215` diagnostic names the problem. The command exits with 2.
`import --from` also stops with this fault when the imported messages do not
compile for a reason it cannot attribute to one message (the RAXTR diagnostics
name it).
`xliff import` also stops with this fault when `--fail-on refused` is given and
a unit was refused (each refusal is an `RAXCLI8216` warning), and when a source or
the review file changed on disk between reading and writing, for example through
an editor save or a second import; run the import again.
## RAXTR0093

A packed library's `RunicArtifex.Translations` dependency has a version format that
the version rule does not handle, such as a floating version (`0.9.*`), so the
package keeps it as an open minimum version and a later breaking release
satisfies it. This warning names the version. Reference `RunicArtifex.Translations`
with a plain version such as `0.9.1`, which the Build package turns into
`[0.9.1, 0.10.0-0.0)` (see [RAXTR0089](#raxtr0089)), or set
`RaxTranslationsStampRuntimeRange` to `false`. A dependency that already names
a range is left as it is without this warning.

## RAXTR0094

Plural key is never selected in its locale. For example:
`Variant key 'few' of 'items' is never selected in locale 'de', whose plural
categories are one, other.` The key is checked against the CLDR categories of
the message's own locale (cardinal for `:integer`/`:number`, ordinal for
`select=ordinal`), from the same generated rules that both runtimes select with,
so the variant is dead text. An integer selector (`:integer`) is checked against
the categories integers reach: Czech `many` is for decimals only, so `many` under
`:integer` is reported (`whose plural categories for integers are one, few,
other`). It usually comes from copying another language's
variants. Remove the variant, or use an exact number key such as `0` if a value
was meant. A warning by default; `validation.pluralCategories` sets the policy.

## RAXTR0095

Plural categories of the locale fall to the catch-all variant. For example:
`'items' has no variant for the plural categories few, many of locale 'cs'; they
fall to the '*' variant.` Czech selects `few` for 2–4 and `many` for decimals, so
a translation with only `one` and `*` shows the `*` text, often with the wrong
grammar. Under `:integer` only the categories integers reach are expected:
`one`, `few` and `*` are a complete Czech integer plural, while French still
needs `many` (1000000). Add a variant for each listed category; for a message
with one selector, the Translations Editor offers a quick fix that adds them as
copies of the `*` variant, also while the catalog has errors elsewhere. A selector whose keys are all
exact numbers and `*` chose not to use categories and is not checked. A warning
by default; `validation.pluralCategories` sets the policy (with `RAXTR0094`).

## RAXTR0096

Translation drops a placeholder the base displays. For example: `The 'de' translation of
'greeting' displays no $name, which base locale 'en' displays.` An input that
the base locale shows in a pattern, directly or through a `.local`, appears in
no variant of the translation. Translations may omit inputs, so this is a
warning, not an error; the union over variants counts, so `one {{Ein Element}}`
beside `* {{{$n} Elemente}}` is fine, and an input the base only selects on is
not required. Add the placeholder, or set `validation.inputParity` (`allow`
turns the check off, for a language that needs no count).

## RAXTR0097

Boolean is formatted as text. For example: `'flag' in locale 'en' formats the
boolean $on as text, which reads 'true' or 'false' in every locale.` A
`:rax:boolean` value, or an input declared boolean, printed in a pattern is
the English word in every locale. Select on it instead and write the words in
each variant: `.input {$on :rax:boolean}`, `.match $on`, `true {{On}}`,
`* {{Off}}`. A warning by default; `validation.formattedBooleans: "error"`
forbids it.

## RAXTR0098

Message is longer than its @maxLength. For example: `The 'de' text of 'save'
is 16 characters long, more than its @maxLength of 10; placeholder values are
not counted.` `@maxLength N` on a base-locale message applies to every locale.
A locale's own `@maxLength` can only lower it for that locale; a larger value is
an `RAXTR0051` warning and the base limit applies. The length is the
number of Unicode code points of the literal text after NFC normalization, in
the longest variant, without placeholder values and markup, so a text that
passes can still overflow at run time. XLIFF export writes the same per-locale limit as
`slr:sizeRestriction` with the `xliff:codepoints` profile, so translation tools
can enforce it. Shorten the translation or raise the limit. A warning by
default; `validation.maxLength` sets the policy. A `@maxLength` that is not a
positive whole number, or appears twice, is an `RAXTR0051` error.

## RAXTR0099

Translation coverage is below its minimum. The fault of a `rax-translations
status` whose locale is below its `--min-coverage`, for example `status
--min-coverage de=100,fr=80` when `fr` has 66.67% coverage. Coverage counts the
messages a locale translates and those a fallback locale other than the base
locale serves (`de-CH` from `de`), as a percentage of the base locale's
messages. The command exits with 1 and its payload (`rax.translations.status/1`)
is in `fault.data`. Translate the missing messages (`status` lists the counts per
locale) or lower the threshold. `status` reports a catalog whose translations are
incomplete even when `validate` fails on them (`RAXTR0010` under the default
`translationCompleteness`); only errors in `rax.json`, the base locale or a
message's syntax stop it (`RAXTR0087`, exit 2). A translation that the review file
marks `draft`, such as the starter copies the Translations Editor adds with a new
language, counts as missing until it is recorded as translated (`rax-translations
review mark --state translated`, or saving the edited message in the editor).

## RAXTR0100

Message is not referenced from C# code. Information from
`RunicArtifex.Translations.Build` when the project sets
`<RaxTranslationsReportUnusedMessages>true</RaxTranslationsReportUnusedMessages>`:
no C# code of the project uses the message through its readable member
(`Text.Messages.greeting`), its encoded member, its `References` factory or its
key property; uses in generated code, such as XAML `.g.cs` files or other source
generators, count, while the catalog's own generated types do not. It is
reported at the end of a full compilation, so `dotnet build` (with `-v:n` or a
binary log for information messages) and full-solution analysis show it. A
message used only by a key string, from XAML markup that no generated code reads,
from another assembly or from the web is reported too; the ESM side has its own report in
`vite-plugin-rax-translations` (`reportUnused`). Remove the message from every
locale, or keep it and leave the report off.

## RAXTR0101

Currency or unit is not in the pinned CLDR data. A `:currency` `currency`
option, a `:unit` `unit` option, or an entry of `rax.json` `formats.currencies`
or `formats.units` names a code or unit the compiler has no data for:

```ramf2
total = {$n :currency currency=XYZ}
distance = {$n :unit unit=furlong}
```

Currencies are the ISO 4217 codes that CLDR 48.2 lists as current tender in some
region (153, such as `EUR`, `USD`, `JPY`); historical codes such as `DEM` are not
included. Units are the 45 simple units `Intl.NumberFormat` accepts (`kilometer`,
`hour`, `liter`, `megabyte`, `percent`, …) and `X-per-Y` of two of them
(`kilometer-per-hour`). Use a listed code or unit, or format the amount with
`:number` and write the unit in the text. See
[currencies, units and compact numbers](ramf2.md#currencies-units-and-compact-numbers).

## RAXTR0102

Run-time currency or unit has no declared set. A message takes its currency or
unit from a variable (`currency=$code`, `unit=$unit`), but `rax.json` declares
no `formats.currencies` or `formats.units`, so the compiler cannot know which
CLDR data to embed:

```ramf2
price =
  .input {$code :string}
  {{{$amount :currency currency=$code}}}
```

List the values the variable may take:

```json
{ "formats": { "currencies": ["EUR", "GBP", "USD"] } }
```

At run time a value outside the declared set is a formatting error in both
runtimes.

## RAXTR0103

Override does not match the library catalog. A message in
`translations/overrides/<catalog>/<locale>.ramf2` (rax.json `overrides`) names
a key the library's packed catalog does not have, for example `Catalog
'acme.grid' has no message 'grid.emtpy' to override. Did you mean
'grid.empty'?`, or adds markup to a message the library formats as plain text.
Override files use the library's full logical keys, as its catalog shows them,
whatever source roots the library itself uses. Correct the key or remove the
message. The other checks of a translation apply to an override too and keep
their own IDs: a changed or new input is `RAXTR0016` or `RAXTR0065`, a changed
document structure `RAXTR0074`, the quality checks `RAXTR0094`–`RAXTR0098`.

The build validates overrides against the library version it compiles with, so
updating to a library release that removed an overridden key fails the
application's build with this error until you delete the override. Only the
run-time checks skip such keys: a compiled overlay is checked key by key again
when a snapshot is composed, so when the application runs with a library
assembly other than the one it was built against, a message whose key that
assembly lacks is skipped and reported in
`TranslationCatalogStatus.OverlayDiagnostics` (`UnknownKey`) instead of
failing, as for overlay packs.

## RAXTR0104

Library catalog to override is not available. rax.json `overrides` lists a
catalog that no referenced package packs (`Catalog 'acme.grid' to override is
not packed by any referenced package`), a catalog that another package ships
than the ones `from` names (a string, or an array of a library's NuGet and npm
packages, of which each build matches its own), or an entry that names the
project's own catalog, a catalog twice, a package twice in `from` or an invalid
package ID. Reference the package, and pack the library
with `<RaxTranslationsPackCatalog>true</RaxTranslationsPackCatalog>`
(RunicArtifex.Translations.Build 0.9.0 or later), which ships its `rax.json`,
sources and contract under `rax/<catalog>/`. It is also the error when the
packed catalog does not compile with the application's
RunicArtifex.Translations.Build (use one at least as new as the library's), when
overrides need a newer `RunicArtifex.Translations` runtime, and when packing a catalog
fails, for example because the library packs its own
`buildTransitive/<PackageId>.props` (set `RaxTranslationsPackCatalogProps` to
`false` and import `rax/<catalog>/catalog.props` from it). A library that a
project references with `ProjectReference` cannot be overridden yet: reference
its package. Override sources under `translations/overrides/<catalog>/` for a catalog
that `overrides` does not list are ignored with this ID as a warning.
The language server reports it at the start of each override source as well: as a warning while no restored
package (`obj/project.assets.json`) or installed npm package ships the catalog, since a restore may fix it, and as
an error when another package than `from` ships it.

## RAXTR0105

Catalog ID is not the package ID. A warning when a library packs its catalog
(`RaxTranslationsPackCatalog`) under an ID other than its package ID in lower
case, for example catalog `grid` in package `Acme.Grid`. Catalog IDs are
global: two libraries with one catalog ID cannot be loaded into one translation
context, and an application overrides a catalog by its ID. Rename the catalog
to `acme.grid`.

## RAXTR0106

Catalog ID is reserved. Catalog IDs that start with `rax-` belong to the
first-party Runic Artifex packages (`RunicArtifex.*` on NuGet, `@runic-artifex/*`
on npm), such as `rax-command-line`, and so do the IDs these packages had
before the rename; packing another package's catalog with such an ID fails.
Name the catalog after the package.

On NuGet the check runs when the library is packed and compares the package ID
prefix, so it relies on nuget.org reserving the `RunicArtifex.` ID prefix for
the Runic Artifex organization. On npm the Vite plugin checks the `@runic-artifex` scope,
which only its owners can publish to.

## RAXTR0107

Message named after a command-line framework key has no effect.
A warning when the project references `RunicArtifex.Translations.CommandLine`
and its own catalog has a message named after a `rax-command-line` key, such
as `help.usage` or `diagnostics.unknownOption`; the warning names the key.
`TranslationCommandTextResolver` takes framework text only from the
`rax-command-line` catalog and its overlays, so it never shows such a message.
Up to Translations 0.14 the message overrode the framework text, a second
override path that 0.14 deprecated and 0.15 removed.

To change the framework text, move the message to
`translations/overrides/rax-command-line/<locale>.ramf2`, list
`{ "catalog": "rax-command-line", "from": "RunicArtifex.Translations.CommandLine" }`
in rax.json `overrides`, and register `AppTextCatalog.Overlays` with a
context-based resolver, as in
[Framework text](framework-text.md#overrides). The build then checks the key
and its inputs (`RAXTR0103`). If the message is your own text that only shares
the name, rename it.

## RAXTR0108

The CLDR subset could not be built. A project that sets
`RaxTranslationsCldrSubset` embeds the CLDR data of its catalog's languages
(see the
[RunicArtifex.Translations.Build README](../../../packages/dotnet/RunicArtifex.Translations.Build/README.md#embed-only-your-catalogs-cldr-data)),
which the build reads from the referenced `RunicArtifex.Translations` assembly. The
message names the problem: the project declares no `RaxTranslationProject`
and no `RaxTranslationsCldrLocale` item, it does not reference
`RunicArtifex.Translations` (0.14 or later), or a `rax.json` could not be read.
Reference the runtime package, declare the catalog, or remove the property.

## RAXTR0109

Package catalog in the former format. A warning, from the Runic Artifex rename
(0.17) on, when a referenced package ships its catalog under the names from
before the rename: <!-- rax-rename: keep -->
`runic/<catalog>/runic.json`, `*.rmf2` sources and the `runic:` namespace. <!-- rax-rename: keep -->
The build reads it as before, through 1.0.x; the warning names the package. Ask
its author for a release built with the current Translations release, which
packs `rax/<catalog>/rax.json`, `*.ramf2` and `rax:`; see
[Library catalog formats](libraries.md#library-catalog-formats).

From 0.18 it is also a warning for an npm package built before the rename,
which declares its catalog under the former names: <!-- rax-rename: keep -->
`package.json#runicTranslations`, `exports["./runic-translations"]`, a packed `runic.json` and `*.rmf2` sources. <!-- rax-rename: keep -->
The Vite plugin (`dependencies: "auto"`), the editor, the language server and
`rax-translations overrides` report it with the package's name and read the
catalog as before, through 1.0.x; `rax-translations generate` reports it when
it compiles such a catalog, as the plugin has it do. A package that declares
`raxTranslations` too is read in the current format, without the warning.

## RAXTR0110

A package whose ID was renamed is in the package graph. An error from
`RunicArtifex.Translations.Build` (from 0.16; nothing reports it before the Runic
Artifex rename): the project references a package by its former ID
(`PackageReference`), or another package brings it in. Packages of the old and
the new IDs do not work together in one application: the build would load
their targets twice, and a type of the old package would not match its renamed
counterpart. The message names the new ID. It is one of the old-name guards
(D079.11), reported through 1.0.x.

**Fix:** run `rax migrate` (`dnx RunicArtifex.Tool migrate` without a tool
manifest), or replace the old `PackageReference` by hand. A package that another
package brings in moves with that package: update it to a release of the new
names.

## RAXTR0111

An environment variable that Translations reads was renamed, and the old name
is set while the new one is not. The old name no longer applies; the message
names the new one. It is one of the old-name guards (D079.11, D079.25), like
`RAXTR0110`. From 0.18 it lists the two variables that 0.16 read and 0.17 reads
only by their new names: `RUNIC_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS` and <!-- rax-rename: keep -->
`RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS`, now `RAX_…`. <!-- rax-rename: keep -->

- `RunicArtifex.Translations.Build` reports it as a build error.
- `rax-translations` fails every translations command before it starts, with
  the `RAXTR0111` fault and exit code 2, in human or JSON output; `lsp` and
  `serve` write `rax-translations: error RAXTR0111: …` to standard error and
  exit with 2 before they start. `--help`, `--version`, `--extension-info`
  and `support` still run.

A variable that is set beside its new name, or set to an empty value, is not
reported.

**Fix:** set the variable by its new name and remove the old one from the
environment. `rax migrate --include-scripts` renames it in the project's
scripts, launch settings and CI workflows.

## RAXTR0112

The C# compiler is too old for the Translations source generator. An error from
`RunicArtifex.Translations.Build` (from 0.17): the generator it bundles is built
against Roslyn 4.14, so every .NET 10 SDK loads it, including the 10.0.1xx band
(Roslyn 5.0). An older compiler, such as the one in Visual Studio 17.13 or
earlier, would not load it (`CS9057` or `CS8032`), and the typed catalog
(`AppText`, `AppTextCatalog`) would be missing. The message names the
compiler's version (`CompilerApiVersion`).

**Fix:** build with a .NET 10 SDK, or Visual Studio 17.14 or later. A project
that does not use the generated catalog, for example one that only emits JSON
or ESM artifacts, can set `RaxTranslationsSkipCompilerCheck` to `true`.

## RAXCLI8201

The requested output could not be written, for example because of an
`RAXTR0020` path problem. Fix the reported path and run the command again.

## RAXCLI8202

The translations operation reported diagnostics. Fix the `RAXTR` diagnostics it
lists.

## RAXCLI8203

The command arguments are invalid. The message names the argument, and human
output prints the usage.

## RAXCLI8204

A translations project could not be created, for example because the project
already exists; no files were written. The message names the problem.

## RAXCLI8205

A translations input or output could not be accessed. Check that the paths
exist and that you can read and write them.

## RAXCLI8206

The command failed internally. Report it with the command and project that
trigger it.

## RAXCLI8211

`verify` found a difference between the retained output and freshly generated
output. Regenerate the output with `generate` and commit it.

## RAXCLI8213

The project cannot produce the requested output, for example an emit switch
the project's sources do not support. The message names the output.

## RAXCLI8214

A problem that keeps `import-text` from importing its input: a table is not a
JSON object of string values, `--base` is not a JSON array of strings, a
translation uses a placeholder that its base text lacks, or the existing
base-locale file of the group cannot be read back. The message names the file
or the base text. The fault is `RAXTR0088`.

## RAXCLI8215

An XLIFF document or review file cannot be used as a whole. The message starts
with its interchange code: `XLIFF21-MALFORMED` (not well-formed XML),
`XLIFF21-ROOT` or `XLIFF21-VERSION` (not XLIFF 2.0 or 2.1, no `trgLang`),
`XLIFF21-FILE` (not exactly one `<file>`, no units), `XLIFF21-CATALOG-MISMATCH`,
`XLIFF21-SOURCE-LOCALE` or `XLIFF21-TARGET-LOCALE` (another catalog, base locale
or an undeclared target locale), `XLIFF21-CONTRACT` or `XLIFF21-PROFILE`
(another execution contract or Runic Artifex profile), `XLIFF21-LIMIT` (more than 8 MiB,
50,000 units, or elements nested deeper than 64 levels, counting `<xliff>` as
level 0), or a `REVIEW-*` code for the review file. It also names a source or
review file that changed on disk during `xliff import`. The fault is `RAXTR0092`
and nothing is written.
For `import --from`, a source file cannot be read: `RESX-MALFORMED` (not
well-formed XML, or no `<root>`), `I18NEXT-MALFORMED` (not a UTF-8 JSON object)
or `IMPORT-TOO-LARGE` (over 8 MiB), or a file changed on disk during the import.

## RAXCLI8216

An XLIFF unit or an imported message was refused and the rest of the document was applied.
For `import --from`, the warning names the locale, the key and the code
(`IMPORT-NO-BASE`, `IMPORT-INVALID`, `IMPORT-KEY-COLLISION`, `IMPORT-PATTERN`,
`I18NEXT-NESTING`); see [Migrate from .resx](migrate-resx.md#what-is-reported) and
[Migrate from i18next](migrate-i18next.md#what-is-reported). For `xliff import`, an XLIFF unit was refused. This
warning names the key and the unit code: `XLIFF21-PLACEHOLDER` (a `<ph>` that
is not one MF2 placeholder, or a placeholder the message's caller contract does
not have), `XLIFF21-PLACEHOLDER-CHANGED` (a target `<ph>` whose expression is
not one of the message's placeholders: another function or options, or a literal
in place of a variable), `XLIFF21-INLINE` (an inline element other than `<ph>`, `<mrk>` and
`<cp>`), `XLIFF21-SELECTOR-CHANGED` (a target that changes a selector message's
declarations or `.match`, or drops its variants), `XLIFF21-VARIANT-KEY` (an added
variant whose `equivStart` is not only MF2 keys), `XLIFF21-TARGET-INVALID` (the target does not compile against the base
message), `XLIFF21-UNKNOWN-KEY`, `XLIFF21-DUPLICATE-UNIT`, `XLIFF21-UNIT-ID`,
`XLIFF21-STATE` (an unknown segment state), `XLIFF21-SOURCE-CHANGED` (with
`--source-changed refuse`) or `XLIFF21-METADATA` (an unreadable Runic Artifex note).
Fix the unit in the TMS or the file and import it again. With
`--fail-on refused` a refused unit fails the whole import instead (`RAXTR0092`).
Skipped units
(`XLIFF21-UNTRANSLATED`, `XLIFF21-EMPTY-TARGET`, `XLIFF21-STRUCTURED-SKIPPED`)
are listed in the `interchange` payload only.

## rax-translations support codes

`rax-translations support preview|collect|remove` reports these codes as the
fault of a failed command. They replace the `RAXSUP` codes of the former
`dotnet rax support --mode`, with the same numbers and meanings.
`RAXTRSUP025` exits with `1`; every other code is a usage error and exits with
`2`.

## RAXTRSUP001

`support` received a mode other than `preview`, `collect` or `remove`.

**Fix:** run `rax-translations support preview`, `collect` or `remove`.

## RAXTRSUP002

`support collect` has no `--destination`.

**Fix:** pass the envelope file with `--destination`.

## RAXTRSUP003

The `--destination` file of `collect` already exists.

**Fix:** choose a new file, or remove the old envelope with `support remove`.

## RAXTRSUP004

The support envelope would exceed its size limit.

**Fix:** collect from a smaller Editor diagnostic ZIP.

## RAXTRSUP005

`support remove` was given a collector source such as
`--editor-diagnostics`.

**Fix:** pass only `--destination`.

## RAXTRSUP006

`support remove` has no `--destination`.

**Fix:** pass the envelope file with `--destination`.

## RAXTRSUP007

The `--destination` file of `remove` does not exist.

**Fix:** pass the path of an envelope that `collect` wrote.

## RAXTRSUP008

`preview` or `collect` has no collector.

**Fix:** select the Editor collector with `--editor-diagnostics <zip>`.

## RAXTRSUP009

The Editor collector source is not a `.zip` file.

**Fix:** pass the diagnostic ZIP that the Editor exported.

## RAXTRSUP010

The Editor diagnostic ZIP is missing or exceeds its size limit.

**Fix:** export the diagnostics from the Editor again and pass that file.

## RAXTRSUP011

The Editor diagnostic ZIP has an invalid number of entries.

**Fix:** pass the ZIP exactly as the Editor exported it.

## RAXTRSUP012

The Editor diagnostic ZIP does not contain a bounded `diagnostics.json`.

**Fix:** pass the ZIP exactly as the Editor exported it.

## RAXTRSUP013

The Editor diagnostic source is not a valid ZIP file.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP014

The Editor diagnostic summary is not valid JSON.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP015

The diagnostic summary uses a schema that this version of `rax-translations`
does not support.

**Fix:** use a `rax-translations` from the same release as the Editor.

## RAXTRSUP016

The diagnostic groups in the summary are invalid or exceed their limit.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP017

The `--destination` file of `remove` is not a support envelope created by
`support collect`.

**Fix:** pass the envelope that `collect` wrote; `remove` deletes nothing else.

## RAXTRSUP018

The diagnostic summary omits a required field.

**Fix:** export the diagnostics from the Editor again, with the Editor and
`rax-translations` from the same release.

## RAXTRSUP019

A text field of the diagnostic summary is not a string.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP020

A count in the diagnostic summary is not a non-negative integer.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP021

A flag in the diagnostic summary is not `true` or `false`.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP022

A section of the diagnostic summary is not a JSON object.

**Fix:** export the diagnostics from the Editor again.

## RAXTRSUP023

The diagnostic summary contains fields that the envelope does not support.

**Fix:** use a `rax-translations` from the same release as the Editor.

## RAXTRSUP024

The diagnostic summary contains a path or other sensitive text, which a
support envelope must not include.

**Fix:** export the diagnostics from the Editor again; it removes paths from
the summary.

## RAXTRSUP025

`support` could not read or write a required local file.

**Fix:** check that the ZIP and the destination folder exist and that you can
read and write them.
