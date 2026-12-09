# RAMF2 implementation guide

Translations projects use either direct `.mf2` messages or recursive grouped `.ramf2`
resources with inline markup contracts. The representation is inferred from the
source files; mixing them in one project is rejected. This implementation is a
bounded execution profile of the supported contract, **not full Unicode MF2 conformance**.
The `ramf2-execution-v2` release boundary is frozen for this release; the
exclusions near the end of this guide are deliberate contract boundaries, not
unfinished work inside this release.

## Resources and discovery

```json
{
  "schemaVersion": 1,
  "catalog": "app",
  "code": { "namespace": "Example", "className": "AppText" },
  "baseLocale": "en"
}
```

All supported projects use the typed `ramf2-execution-v2` model and emit v5
artifacts. A configuration selector cannot opt back into a retired carrier.

```ramf2
# Checkout copy
checkout {
  @param $count - Number of items
  @example {"count":2}
  items =
    .input {$count :integer}
    .match $count
    one {{One item}}
    * {{{$count} items}}
}
```

A root `en.ramf2` containing that group and `checkout/en.ramf2` containing `items`
contribute the same logical path `checkout.items` and generated ID
`checkout_items`. Splitting and joining files does not change caller IDs.
Underscores in source identifiers stay literal: `checkout_items` is not inferred
to be two segments. Ambiguous flattened IDs are errors (`RAXTR0018`), so diagnostics
name a message by its logical path and commands accept either form.

Files are named `{locale}.ramf2`. Directory segments and explicit group names form
the namespace. Groups may reopen across files; only one declaration per locale
may own a group's documentation. Leaves may not duplicate or collide with groups.
Duplicate diagnostics identify both declarations. Case-only directories, filename
aliases for one canonical locale, overlapping mounts, mixed source
representations, and
symlink traversal are rejected.

Without `sourceRoots`, discovery starts beside `rax.json`. Feature sources can
be mounted explicitly; physical paths are relative to the project configuration:

```json
"sourceRoots": [
  { "path": "../src/checkout/i18n", "namespace": ["checkout"] },
  { "path": "../src/account/i18n", "namespace": ["account"] }
]
```

MSBuild's packaged discovery task and the Vite plugin follow these roots, including
new/deleted files. The C# generator consumes the discovered `AdditionalFiles`.
The source-checkout MSBuild import requires building `RunicArtifex.Translations.Build`
first to enable mounted discovery; packaged consumers receive that task assembly.
Open the common containing workspace directory in the desktop editor when mounts
lie outside the configuration directory.

## Framing, metadata, and caller contracts

A group delimiter occupies its own structural line. Structural indentation uses
spaces, with siblings at the same depth. One optional space after `=` is framing;
the remaining inline body is message text. Multiline bodies start deeper than the
entry. The first nonblank line establishes the margin; every nonblank continuation
must meet it. Interior indentation and blank lines remain message content.
Leading/trailing blank framing lines are excluded. CRLF is normalized to LF in
the extracted message while each UTF-8 boundary maps back to the original file.
Use a quoted MF2 pattern for intentional leading/trailing newlines or `{{}}` for
an empty pattern. `#` or `=` inside a body is ordinary text.

Comments and `@param $name - description` / `@example {JSON}` attach to the next
entry or group without an intervening blank line. Parameters and example input
types are checked; unknown properties remain in the resource model with a warning.
`@maxLength N` limits a message's text to N characters (Unicode code points after
NFC, without placeholder values) in every locale; a translation may lower it with
its own. `validate` warns about a longer text (`RAXTR0098`), and XLIFF export writes
the same per-locale limit as `slr:sizeRestriction` for translation tools:

```text
@maxLength 12
toolbar.save = Save
```
The raw source, segment paths, comments, properties, spans, and byte map are public
through `Ramf2ResourceReader`. `Read` recovers the resource outline;
`Analyze` adds execution-profile message diagnostics.

The base locale defines caller inputs and functional slots. Translations may omit
unused inputs, select on them differently, reorder content, and add decorative
markup. An input the base displays and no variant of a translation displays is
reported as a warning (`RAXTR0096`), as are plural keys a locale never selects and
categories it needs that fall to `*` (`RAXTR0094`, `RAXTR0095`) and booleans printed
as text (`RAXTR0097`); see `validation` in [diagnostics](diagnostics.md). They cannot introduce inputs or change functional slot kinds. Source
selector trees do not participate in the RAMF2 caller fingerprint. Integer/number
selectors default to cardinal selection; explicit `select=ordinal` and
`select=exact` remain available. Numeric exact keys are tested before a variant
fails its match.

As in Unicode MessageFormat 2, numeric selection uses the number as it is
displayed. Percent style multiplies by 100, `maximumFractionDigits` rounds and
`minimumFractionDigits` adds visible zeros before the CLDR rules apply. In
English, `{$n :number minimumFractionDigits=1}` displays `1.0` for 1 and selects
`other`, and `{$rate :number style=percent}` selects `one` for 0.01 (`1%`). Exact
keys compare the same displayed value: 1 as a percent matches key `100`. The
typed value is unchanged, so another expression over the same variable starts
from the original number.

`:integer` and `:number` group digits as Unicode MessageFormat 2 and
`Intl.NumberFormat` do. `useGrouping` is `auto` (default), `always`, `never` or
`min2`. `auto` follows the content locale: `{$n :integer}` writes 1234 as
`1,234` in English and `1.234` in German, but `1234` in Spanish and Italian,
whose CLDR data groups only from five digits (`12.345`). `always` groups every
number above the first group, `min2` only from five digits, and `never` writes
the digits alone (`1234`, `-1234`). Both runtimes use the same pinned CLDR
threshold, separators, minus sign and digits, so numbers are identical in .NET
and ESM on every platform. See
[digit grouping](../../../specs/translations/ramf2-execution-v2.md#digit-grouping).

```ramf2
items = {$count :integer} items
hours = about {$hours :number maximumFractionDigits=1} hours
code = Code {$code :integer useGrouping=never}
```

`{$rate :number style=percent}` uses the locale's percent pattern and signs, so
0.5 is `50%` in English, `50 %` in German and French (with a no-break space),
`%50` in Turkish and `۵۰٪` in Persian.

Numbers, percentages, dates, times and the number in relative time use the
digits of the locale's CLDR default numbering system: Bengali writes
`১২,৩৪,৫৬৭.৫`, Marathi and Nepali Devanagari digits, Persian, Pashto and Urdu
in India Extended Arabic-Indic digits, and Arabic in Egypt, Saudi Arabia and the
other regions CLDR gives Arabic-Indic digits `١٬٢٣٤٫٥`. `ar` itself, `ar-MA` and
`hi` keep Latin digits, as CLDR 48 does. A requested tag with `-u-nu-latn`
(`ar-EG-u-nu-latn`, `fa-u-nu-latn`) switches to Latin digits and the locale's
Latin-digit symbols. `useGrouping=never` drops only the group separators, so
`{$n :integer useGrouping=never}` writes Persian `‎−۱۲۳۴`, as `:number` does;
format a code that must stay ASCII with `:string`. Symbols, group sizes and digits come from
the pinned CLDR data in both runtimes, not from the platform.

`:date`, `:time` and `:datetime` write `iso` by default (`2026-11-04`,
`13:05:09`, `2026-11-04T13:05:09Z`); the localized styles are the CLDR lengths
`short`, `medium`, `long` and `full` of the platform's locale data, written in
the locale's digits:

| Style | `:date` (English) | `:time` (English) |
| --- | --- | --- |
| `short` | `11/4/2026` | `1:05 PM` |
| `medium` | `Nov 4, 2026` | `1:05:09 PM` |
| `long` | `November 4, 2026` | `1:05:09 PM` |
| `full` | `Wednesday, November 4, 2026` | `1:05:09 PM` |

A short date always shows the full year. A time has no zone, so `long` and
`full` write it as `medium` does. `:datetime` writes the date and the time in the
style, separated by a space (`11/4/2026 1:05 PM`), in the host's local time zone
unless `timeZone` names another one: `utc`, `local` (the default) or an IANA ID
such as `Europe/Berlin`, as a literal or a `:string` input. A zone the platform
cannot resolve is a formatting error (`The time zone '…' is not available.`),
never a silent UTC: an unknown ID, a Linux image without tzdata, or .NET on
Windows in NLS or invariant mode, which cannot map IANA IDs. `iso` is always UTC.

`local` is the zone of the process that formats. With server-side rendering
that is the server's zone (often UTC), while the browser formats in the
visitor's, so a page that hydrates shows different text or rewrites it. Pass
the visitor's zone for server rendering: the SvelteKit handle's `timeZone`
option, or `runWithLocale(locale, render, { timeZone })` from the generated
`/server` entry, reads it from a cookie or header the app sets in the browser
(`Intl.DateTimeFormat().resolvedOptions().timeZone`). Until the first request
carries it, render such dates in the browser only, or use an explicit
`timeZone`. .NET caches `TimeZoneInfo.Local`; call
`TimeZoneInfo.ClearCachedData()` after the host's zone changes.

.NET formats dates by these rules in ICU mode, the default. Windows NLS mode
(`System.Globalization.UseNls`) is not supported for localized dates: there
`medium` is the short and `long` the full date, and IANA zones are unavailable.

```ramf2
due = Due {$date :date style=medium}
meeting = Starts {$at :datetime style=short timeZone=|Europe/Berlin|}
local =
  .input {$zone :string}
  {{Your time: {$at :datetime style=long timeZone=$zone}}}
```

Numbers, percentages, dates and times format in the **requested** locale when
it shares the language and the script of the message's text, and in the text's
locale otherwise. A `de-CH` user reading the catalog's `de` text sees Swiss
separators (`1'234.5` rather than `1.234,5`; older ICU versions write the
apostrophe as `’`) and percentages (`50%`), and an `en-GB` user reading `en`
text sees `04/11/2026`. The script is the tag's own or the language's likely one
for the region (from CLDR's likely subtags), so an `sr-Latn` user reading
Cyrillic `sr` text, or a `zh-TW` user reading Simplified `zh` text, sees the
text's dates rather than ones in another script, while a `de-Latn-CH` user
reading `de` text sees Swiss formats (as `de-CH`, and `en-Latn-US` as `en-US`). Unicode extensions of the
requested tag (`-u-ca-buddhist`, `-u-nu-arab`) are ignored, except
`-u-nu-latn`. Plural and ordinal rules, lists and relative-time patterns
stay on the text's locale; the number in relative time uses the formatting
locale's digits, as `:number` does. Content objects report both locales: .NET
`LocalizedTextContent.Locale` and `FormattingLocale`, ESM `locale` and
`formatLocale`. A string message's text locale (for `lang`) comes from .NET
`ITranslationSnapshot.TryGetContentLocale` or ESM `getMessageLocale(key)`.

When a message shows the text of a fallback locale, because it has no
translation in the requested one, .NET raises the static
`TranslationEvents.TranslationFallback` event and ESM calls the listeners added
with `onFallback((key, locale, contentLocale) => ...)`, both after the message
has formatted. Use them for development overlays or telemetry; without
listeners they cost nothing. They fire on every format call, not once per key,
so telemetry should deduplicate. The .NET event is static: remove a handler
(`TranslationEvents.TranslationFallback -= handler`) when its owner is disposed,
or the event keeps it alive for the life of the process.

`:rax:list` joins a list of strings with the content locale's CLDR list
patterns, like `Intl.ListFormat`. `type` is `conjunction` (default),
`disjunction` or `unit`, and `style` is `long` (default), `short` or `narrow`:

```ramf2
invited = Invited: {$guests :rax:list}.
choice = Pick {$options :rax:list type=disjunction}.
```

In English, `["Ana", "Bo", "Cy"]` formats as `Invited: Ana, Bo, and Cy.` and
`Pick Ana, Bo, or Cy.`; in Spanish the conjunction follows the CLDR and ICU forms,
so `["Juan", "Inés"]` gives `Juan e Inés`. The generated C# method takes an
`IReadOnlyList<string>` and the generated ESM function a `readonly string[]`.
Items are inserted as given, in caller order; sort them before formatting if the
order matters. A list cannot select a variant and has no literal form. A
[text reference](transport.md) carries a list argument from transport version 2. The
[execution profile](../../../specs/translations/ramf2-execution-v2.md#list-formatting)
specifies the patterns and the Spanish rule.

### Currencies, units and compact numbers

`:currency` and `:unit` are MF2's functions for amounts of money and
measurements; `:number` gains compact notation. All three come from pinned CLDR
48.2 data, so .NET and ESM write the same text whatever the platform's ICU:

```ramf2
total = Total: {$amount :currency currency=EUR}
refund = Refund {$amount :currency currency=USD currencySign=accounting}
price =
  .input {$code :string}
  {{Price: {$amount :currency currency=$code currencyDisplay=name}}}
distance = {$km :unit unit=kilometer unitDisplay=long} to go
speed = {$v :unit unit=kilometer-per-hour}
followers = {$count :number rax:notation=compact} followers
```

In English, `1234.5` formats as `Total: €1,234.50`, `-42` as `Refund ($42.00)`,
`2` as `2 kilometers to go`, and `1234567` as `1.2M followers` (`1,2 Mio.` in
German, `123万` in Japanese for `1234567`). The operand is a number (`decimal`, or
`int64` through `.input {$n :integer}`); both functions are formatters only, so
they cannot select a variant.

| Function | Option | Values |
| --- | --- | --- |
| `:currency` | `currency` (required) | An ISO 4217 code that CLDR lists as current tender (`EUR`, `USD`, `JPY`, … 153 codes) |
| | `currencyDisplay` | `symbol` (default, `€`, `US$` outside the US), `narrowSymbol` (`$`), `code` (`USD 1.00`), `name` (`1.00 US dollars`, the plural form of the number) |
| | `currencySign` | `standard` (default) or `accounting` (`($1.00)` where the locale writes negative amounts so) |
| | `fractionDigits` | 0–6, or `auto` (the default, as in MF2): the currency's CLDR digits (`JPY` 0, `BHD` 3, most 2) |
| | `useGrouping` | as `:number` |
| `:unit` | `unit` (required) | One of the 45 simple units `Intl.NumberFormat` accepts (`kilometer`, `hour`, `liter`, `megabyte`, `percent`, …), or `X-per-Y` of two of them (`kilometer-per-hour`, `megabyte-per-second`) |
| | `unitDisplay` | `short` (default, `2 km`), `long` (`2 kilometers`), `narrow` (`2km`) |
| | `minimumFractionDigits`, `maximumFractionDigits`, `useGrouping` | as `:number` (0–6, default 0 and 6) |
| `:number` | `rax:notation` | `standard` (default) or `compact` |
| | `rax:compactDisplay` | `short` (default, `1.2K`) or `long` (`1.2 thousand`) |

MF2 defines no notation option, and its options outside the specification need
a namespace, so compact notation uses `rax:`. Compact numbers round to whole
numbers with at least two significant digits (`1.2K`, `12K`, `123K`) unless the
message sets fraction digits, and `999999` becomes `1M`, as in ICU. With only
`minimumFractionDigits`, at most max(3, minimum) fraction digits show, as in
`Intl.NumberFormat` (`1234` is `1.234K`). Compact notation applies to decimals,
not to `style=percent`. Selection on a compact `:number` uses the number it
shows, as MF2 selects on the formatted value:

```ramf2
followers =
  .input {$count :number rax:notation=compact}
  .match $count
  one {{{$count} follower}}
  * {{{$count} followers}}
```

`1.04` shows `1` and selects `one` (`1 follower`); `1234` shows `1.2K` and
selects as 1200. As in CLDR, the compact exponent counts too: French `1,5 M`
selects `many` (`1,5 M d’abonnés`). `X-per-Y` uses CLDR's own compound unit where it has one
(`kilometer-per-hour` is `km/h`), else the denominator's per pattern
(`12.5 MB/s`, `12.5 megabytes per second`).

The currency, the unit and the formatting locale follow the rules of `:number`:
the requested locale's region and digits apply when it shares the text's
language (`de-CH` writes `CHF 1'234.50`, `ar-EG` Arabic-Indic digits), and a
currency's own CLDR pattern or separators (CVE in `pt-CV`) apply to that
currency only, as TR35 specifies. ICU 78 differs in a few locales; the
[divergence list](../../../specs/translations/corpus/currency-unit-divergences.json)
names them.

**A currency or unit chosen at run time must come from a set the catalog
declares** (`RAXTR0102` otherwise), so the compiler knows which data to embed:

```json
{
  "formats": {
    "currencies": ["EUR", "GBP", "USD"],
    "units": ["kilometer", "mile"]
  }
}
```

A value outside the set is a formatting error in both runtimes (`Currency 'CHF'
is not in the catalog's rax.json formats.currencies.`). Literal codes and units
in messages need no declaration. An unknown code or unit, in a message or in
`formats`, is `RAXTR0101`.

**Only the data a catalog uses is embedded.** The compiler selects the CLDR
symbols, names, patterns and plural forms of the currencies and units the
messages use or `formats` declares, and the compact patterns of the styles they
use, for the CLDR locales of the catalog's languages (`en` brings `en-GB`,
`en-IN`, … for requested regional locales). A generated catalog, ESM or .NET,
carries one selection for all its messages, and each locale artifact
(`locale-v5.json`, overlays and packs) the selection of the messages it
contains, in its `formatData` member. A catalog that uses none of the three
functions carries neither their data nor the ESM formatters and their option
tables. The ESM formatters add about 2 KB to a minified, gzipped `runtime.js`;
the data of one currency in an English catalog (every `en` region) is 1.8 KB of
JSON (0.3 KB gzipped), and of one unit 0.8 KB.

An ESM catalog built without the functions skips an overlay message that uses
them (diagnostic `unsupported-function`) and rejects an exact artifact that
does (`RAXTR0023/unsupported-function`); rebuild the catalog with a message that
uses them. A pack or overlay whose `formatData` lacks currency, unit and compact
data, such as a hand-made artifact, uses the catalog's in both runtimes; where
the catalog lacks the entry too, formatting fails (`The catalog does not embed
currency 'CHF'.`). Both runtimes check an artifact's `formatData` when they load
it and reject one that breaks the
[rules](../../../specs/translations/ramf2-execution-v2.md#embedded-format-data)
as `RAXTR0023/malformed`.

**Overlays that add a language bring its number records.** A locale artifact
whose messages format numbers, dates or times carries the CLDR number records of
its languages (digits, symbols, group sizes and percent pattern) in
`formatData.numbers`, and both runtimes use them first. So a German overlay on
an English ESM catalog writes `1.234,50 €`, and an `ar-EG` overlay Arabic-Indic
digits. An overlay message whose language neither the catalog nor the overlay
has number data for, such as one from an artifact without `formatData`, is
skipped as `unsupported-locale-data` rather than formatted with the wrong
symbols. The records of a language take 0.4 KB (`de`) to 4 KB (`ar` and `en`,
with their many regions) of JSON per artifact, at most 0.6 KB gzipped.

Not supported: unit conversion and MF2's `usage` option, `currencyDisplay=never`,
significant-digit and rounding options, `trailingZeroDisplay`, compact currency
amounts, and units outside the 45 simple ones and their `-per-` compounds.

Fallback remains per message. The resolved source locale accompanies content and
controls formatting and accessible icon names. Terms and group-atomic fallback
remain deferred.

## Inline markup

The default aliases resolve to `rax:strong`, `rax:em`, `rax:bold`,
`rax:italic`, `rax:code`, `rax:br`, `rax:link`, `rax:action`, and
`rax:icon`. `br` and `icon` are standalone; other defaults are paired.

```ramf2
payment = Read {#link ref=terms}terms{/link}. {#action ref=retry}Retry{/action} {#icon ref=star/}
```

`ref` is a static application slot ID. Link/action may omit it, selecting `link`
or `action`; icons require an explicit ID. Each source slot defaults to exactly
one occurrence in every variant. Conditional/repeated slots require explicit
`markup.slots.<generatedId>.<slot>: {"min":0,"max":1}` bounds, checked against all
source and translated variants. Interactive elements may not nest.

Custom tags use language-neutral declarations in `rax.json`, without executing
application code during compilation:

```json
"markup": {
  "contracts": [{
    "name": "shop:badge", "kind": "paired", "children": "inline",
    "interactive": false, "plainText": "children",
    "options": { "tone": {
      "type": "enum", "values": ["neutral", "positive"], "default": "neutral"
    }}
  }],
  "aliases": { "badge": "shop:badge" }
}
```

Options support string, number, integer, boolean, and enum types, defaults, and
`literalOnly`. Integer options take optional `minimum`/`maximum` bounds and
accept only canonical decimal integers such as `3` or `-1`. Custom contracts
may declare `"placement": "inline"`, the default and only custom placement. `tone=$tone` resolves an input; literal options are checked at
build/load time, dynamic options again before invoking a renderer factory.
`@attributes` are preserved separately as inert annotations and never become UI
properties. Applications map allowed options explicitly.

Generated ESM exports `linkBinding`, `actionBinding`, `iconBinding`, `defineMarkup`,
`enumOption`, `bindMarkup`, `createInlineRenderer`, `createDocumentRenderer`,
`createDomInlineRenderer`, `toPlainText` and `projectMarkup`. Message return types carry the union of possible slots;
`renderer.render(content, {slots})` checks their typed kinds. Custom contracts and
the generated registry are deeply frozen. `extend` composes a new renderer and
rejects duplicate or incompatible registrations.

A renderer needs no restated contract for the project's own tags. Without a
binding, `createInlineRenderer` and `createDocumentRenderer` pass a custom tag to
the factory's `element`, as they pass the built-in ones, so the Svelte
`LocalizedInline` renders it with the `custom` snippet of the same name. To
render a tag with a function instead, bind the declared contract:
`projectMarkup` holds the `rax.json` contracts by name, typed in
`runtime.d.ts`, and `bindMarkup(projectMarkup["shop:badge"], render)` replaces the
factory for that tag. The DOM renderers create elements only for the built-in
tags; pass a binding for each custom tag.

The DOM adapter uses text nodes, semantic emphasis, links, buttons and explicit
icon accessibility; it never creates HTML from translation strings. Rendering
does not activate actions. Application adapters own routes, callbacks and assets.
Occurrences use the generated message ID, variant index, and node path; static and
external-pack formatting produce the same identities. The Svelte `./inline` entry point supplies a structural factory and
`LocalizedInline` component for SSR and hydration. It preserves occurrence keys,
native controls, custom snippets and callback teardown; use matching
source/contract versions on server and client.

.NET exposes `Ramf2InlineRenderer`, typed `InlineLinkBinding`,
`InlineActionBinding`, `InlineIconBinding`, and semantic `InlineMarkupRun` trees.
Construct the renderer once from the generated `Ramf2MarkupContract` constant.
Native toolkits map those runs to their own controls and accessibility APIs.
`RunicArtifex.Translations.Wpf` maps them to native inline controls and automation peers,
with explicit custom factories and callback deactivation when replacing or
clearing content. Its maintained Windows consumer passes native execution and accessibility
checks in an interactive Windows 11 desktop session, and cross-compiles on Linux.

The readable generated C# surface types each structured message's slots. A
message with markup returns `LocalizedTextContent<AppTextSlots.key>`, and
`Bind(new(...))` takes one constructor argument per slot, in slot-ID order, typed
by its kind:

| Slot kind | C# binding type |
|---|---|
| `rax:link` | `InlineLinkBinding` |
| `rax:action` | `InlineActionBinding` |
| `rax:icon` | `InlineIconBinding` |

Every slot is a required constructor argument, including a conditional
(`min: 0`) slot, because a translation may use it. A slot ID that is not an
ASCII identifier, such as `help-link`, uses its encoded name (`r_<hex>`) as the
argument and property name. `Ramf2InlineRenderer.Render`, `ToPlainText` and WPF
`SetContent` accept the resulting `BoundLocalizedTextContent` and apply the same
runtime checks as the string-key overloads. Unlike ESM's structural
`SlotBindings<S>`, C# slot types are nominal per message: another message's
slots do not convert even when their shape matches.

Plain-text conversion is explicit. `br` becomes LF, link labels are retained
(with optional destination annotation), meaningful icons require a localized
alternate label, and action labels require opting in (`AllowActionLabels` in .NET `Ramf2PlainTextOptions`, `allowActionLabels` in ESM). Custom web tags
with `children`, `omit`, or `lineBreak` policies use those projections without a
linked string renderer; explicit/alternate-text policies still require an
adapter. .NET follows the same declared policies and rejects custom
explicit/alternate-text projection when no adapter is available.

The [payment fixture](../../../specs/translations/examples/ramf2/README.md)
contains two locales, conditional retry, two links, an icon, a dynamic custom badge,
a feature directory and an executable DOM example.

## Document messages

A message whose top level is made of blocks is a *document*. The block
vocabulary is built in: `p` (paragraph), `h level=1..6` (heading), `ul` and
`ol` (flat lists; `ol` takes `start` and `marker`), and `li` (list item). `p`,
`h` and `li` contain ordinary inline content.

```ramf2
help =
  {#h level=1}Getting started{/h}
  {#p}Open the {#strong}Settings{/strong} page.{/p}
  {#ol}{#li}Choose a language.{/li}{#li}Restart the app.{/li}{/ol}
```

The base locale decides whether a message is inline or a document, and every
translation must keep that kind (`RAXTR0070`). Translators change text and inline
markup, but the block structure (which blocks, in which order, with which
options) must match a source variant (`RAXTR0074`). Inside a block, line breaks in
the source become one space, except next to `br`, U+200B, or between CJK wide
characters; leading and trailing whitespace is removed. Inline messages keep
their whitespace exactly.

The `p`, `h`, `ul`, `ol` and `li` names cannot be used as project aliases.
Nested lists, tables, quotes, code blocks, embeds and custom block elements are
not supported; use a custom view for such content. The normative rules are in the
[document profile](../../../specs/translations/ramf2-document-profile-v1.md).

The block set is **open**: a later minor release may add blocks with a newer
document profile. Code that renders `DocumentBlock` names itself (a custom
`documentFactory`, `WpfMarkupFactory` or `createDocumentRenderer` block factory)
must handle an unknown block name by failing or falling back; the built-in
renderers fail closed. The inline binding kinds (`rax:link`, `rax:action`,
`rax:icon`) are closed.

### Rendering documents

A document message's generated C# accessor returns `LocalizedDocumentContent`
(readable surface: `LocalizedDocumentContent<AppTextSlots.key>`, bound with
`Bind(new(...))` like inline content). Render it with `Ramf2DocumentRenderer`,
constructed once from `Ramf2MarkupContract.Link(...)` over the generated `Ramf2MarkupContract` constant. `Render`
returns a list of `DocumentBlock` records with the canonical `Name`
(`rax:p`, `rax:h`, `rax:ul`, `rax:ol`, `rax:li`), the resolved
`Options` with defaults, the child `Blocks` of a list, the `Inlines` of a
paragraph, heading or list item, and an `Occurrence` path such as `ul[1]/li[2]`.
The path is the same in every locale for the same source variant. Inline
elements inside a document carry `InlineMarkupRun.Occurrence` as
`<block path>/<index path>`, for example `p[1]/0` or `ul[1]/li[2]/1.0`; text
runs have none.
`Ramf2InlineRenderer` rejects document messages and `Ramf2DocumentRenderer`
rejects inline messages.

Generated ESM returns `LocalizedDocument` for document messages. Create a
renderer with `createDocumentRenderer({text, element, block})`; the block
factory is called as `block(name, options, children, {occurrence, locale})`
after its children. The [web document adapters](#web-document-adapters) and the
[WPF document adapter](#wpf-document-adapter) build on it.

`ToPlainText` (.NET, with `Ramf2PlainTextOptions`) and `toPlainText` (ESM)
project documents with fixed rules: top-level blocks are separated by a blank
line and list items by a line break. Unordered items start with the list marker
(default `- `, `ListMarker` / `listMarker`); ordered items start with `n. `,
counted from `start` in the `ol` marker style (decimal, bijective letters, or
roman numerals for 1 to 3999 with a decimal fallback). Further lines of an item
are indented by two spaces. Empty blocks are skipped, so the text never starts
or ends with a line break. `Ramf2PlainTextOptions.Custom` and the ESM `custom`
bindings supply projections for custom inline tags with `explicit` or
`alternateText` policies only; `children`, `omit` and `lineBreak` tags keep their
declared projection even when a binding is supplied.

### Web document adapters

Both web adapters render the same semantic HTML from text nodes and elements,
never from HTML strings, and set no inline `style` attributes, so they work
under a strict content security policy and in SSR output:

| Block | HTML |
| --- | --- |
| `p` | `<p class="rax-leaf">` |
| `h level=n` | `<h{base + n - 1} class="rax-leaf">`; past `h6`, `<h6 role="heading" aria-level="…">` |
| `ul` | `<ul>` |
| `ol start marker` | `<ol>` with `start` (when not 1) and `type` `a`, `A`, `i` or `I` (when not decimal) |
| `li` | `<li class="rax-leaf">` |

Paragraphs and headings with no children or only empty text, and lists with
no items, render no element. List items are always rendered. A paragraph whose
only content is an element, such as a decorative icon, is kept even though the
plain-text projection drops it. Occurrence paths keep counting skipped blocks,
so the paragraph after an empty one is still `p[2]`.

Every block and inline element carries `data-rax-occurrence`, and each
top-level block carries `lang` with the effective content locale, which differs
from the requested locale after a fallback, and `dir` when that locale's
direction differs from the page's (`pageDirection`, by default the active
locale's direction; see
[right-to-left text](bidi.md#content-in-a-page)). Leaves keep their text verbatim
through the `rax-leaf` class, which needs `white-space: pre-wrap`. The Svelte
component ships that rule; a page that uses the DOM adapter adds it to its own
stylesheet:

```css
.rax-leaf { white-space: pre-wrap; }
```

The heading base defaults to 2, so `h level=1` becomes `<h2>` under a page's
own `<h1>`; pass `headingBase` (1 to 9) to change it. Browsers number `ol`
items the same way as the plain-text projection: bijective letters past `z`
and decimal past 3999 for roman markers. Inline content uses the same mapping
as inline messages, except for `bold` and `italic`: both document adapters
render them as `<b>` and `<i>`, while a standalone `LocalizedInline` keeps
`<span class="bold">` and `<span class="italic">` and the inline DOM renderer
(`createDomInlineRenderer`) keeps a `<span>` with an inline `font-weight` or
`font-style` style.
`code` is `<code>` everywhere.

Generated ESM exports `createDomDocumentRenderer(document, {headingBase,
custom})`. `render(content, {slots})` returns fresh nodes that the adapter
does not track: they are never retired, so the application owns their
lifetime. `setContent(target, content, {slots})` builds the nodes first, so a
binding failure leaves the displayed content untouched, then replaces the
target's children. The target is an `Element` or a `DocumentFragment`, which
includes a `ShadowRoot`. `setContent` and `clearContent(target)` retire the
previous render, so its actions no longer call back and its links lose their
`href`, even when the application retained the detached nodes. Retirement
tracks renders per generated runtime module: content that another catalog's
runtime placed into the same target is replaced but not retired. For a
`DocumentFragment` target, retirement is tracked on the fragment itself: after
the fragment is appended to an element, a `setContent` on that element does not
retire the fragment's earlier render.

```js
import { m } from "./generated/app.esm/messages.js";
import { actionBinding, createDomDocumentRenderer, linkBinding } from "./generated/app.esm/runtime.js";

const renderer = createDomDocumentRenderer(document);
renderer.setContent(help, m.guide_backup({ fileName }), {
  slots: { guide: linkBinding({ href: "/guide" }), check: actionBinding({ onActivate: check }) },
});
```

The Svelte `./document` entry exports `documentFactory` and
`LocalizedDocument`, which renders leaf content with `LocalizedInline`'s markup
in document mode (`<b>` and `<i>`) and accepts the same `custom` snippets and a
`headingBase` prop, validated on every render. Create the catalog renderer
once with `createDocumentRenderer(documentFactory)`. `LocalizedDocument` keys
blocks by their occurrence path and inline elements by name, slot and
occurrence, so hydration adopts the server elements and a different slot at
the same position gets a new control. Component teardown retires actions and
links that leave the tree; a retired action stays inert even if the
application re-attaches and re-enables it. Inline
occurrence keys count the text before an element, so a translation that adds
text before a link changes the link's key; do not keep application state keyed
by inline occurrences across content changes.

```svelte
<script lang="ts">
  import { LocalizedDocument, documentFactory } from "@runic-artifex/translations-svelte/document";
  import { m } from "virtual:rax-translations/app";
  import { actionBinding, createDocumentRenderer, linkBinding } from "virtual:rax-translations/app/runtime";
  const renderer = createDocumentRenderer(documentFactory);
  let { fileName, check } = $props();
  const nodes = $derived(renderer.render(m.guide_backup({ fileName }), {
    slots: { guide: linkBinding({ href: "/guide" }), check: actionBinding({ onActivate: check }) },
  }));
</script>

<LocalizedDocument {nodes} />
```

The maintained [document example](../../../specs/translations/examples/ramf2-document/README.md)
renders the bounded #15 message with the DOM adapter and shows keyboard
navigation, copying and callback retirement.

Both adapters render every execution of the shared document corpus to the
canonical HTML in
[`html.json`](../../../specs/translations/corpus/ramf2-document-v1/html.json).

### WPF document adapter

`RunicArtifex.Translations.Wpf` renders document messages with `WpfDocumentRenderer`
into a read-only `FlowDocumentScrollViewer`. Construct it once per catalog from
the generated `Ramf2MarkupContract` constant, with the same navigation handler,
custom inline factories and theme callback as `WpfInlineRenderer`, then call
`SetContent` on the UI thread. To link the contract once for both adapters, pass
an `Ramf2MarkupContract` from `Ramf2MarkupContract.Link(...)` instead of the JSON,
with `WpfInlineRendererOptions` / `WpfDocumentRendererOptions` for the factories
and theme:

```csharp
var documents = new WpfDocumentRenderer(AppTextCatalog.Ramf2MarkupContract, Navigate);
documents.SetContent(helpViewer, text.Messages.guide_backup(fileName: fileName).Bind(new(
    check: new InlineActionBinding(Check),
    guide: new InlineLinkBinding(guideUri))));
```

| Block | WPF |
| --- | --- |
| `p` | `Paragraph` |
| `h level=n` | bold `Paragraph` with `AutomationProperties.HeadingLevel` `HeadingBase + n - 1` (clamped at 9), exposed to UI Automation as a heading |
| `ul` | `List` with `MarkerStyle="Disc"`, exposed as a UI Automation list |
| `ol start marker` | `List` with `StartIndex` and `Decimal`, `LowerLatin`, `UpperLatin`, `LowerRoman` or `UpperRoman` markers |
| `li` | `ListItem` holding a `Paragraph` without margin, exposed as a list item with its position and set size |

Paragraphs and headings with no children or only empty text, and lists with
no items, are not rendered. List items are always rendered. A paragraph whose
only content is an element, such as a decorative icon, is kept even though the
plain-text projection drops it. Headings and list items are named for UI Automation
by their copy text (action labels and meaningful icon text included, no list
marker), so Narrator reads "Check the result." rather than the bullet. An
`ol` whose numbering would pass 2147483647 throws `TranslationFormatException`,
because WPF list markers count from an `int` `StartIndex`.

`HeadingBase` (1 to 9) defaults to 2. WPF numbers letter markers bijectively
past `z` and falls back to decimal past 3999 for roman markers, like the
plain-text projection. Inline content uses the inline mapping; links and
actions additionally get their slot name as `AutomationProperties.AutomationId`.
Use the slot name, not the inline occurrence key, to find them: an occurrence
key counts the text before an element and changes with the translation.

Each call builds a fresh `FlowDocument` with `Language` and `FlowDirection` from
the effective content locale and binds its font family, size and foreground to
the viewer. These local bindings override an implicit `FlowDocument` style, so
style the viewer instead. Headings, lists and list items are internal
subclasses that still pick up implicit `Paragraph`, `List` and `ListItem`
styles. A binding failure leaves the displayed document untouched. Replacing
or clearing the document (`ClearContent`) retires its callbacks: retained links
and action buttons are disabled and no longer call back. If the application
sets `viewer.Document` itself, the previous render keeps its callbacks until the
next `SetContent` or `ClearContent` on that viewer. The theme callback is
called with the canonical contract name for every block and markup inline
(plain text runs are not passed), for example to size `rax:h` headings by
`AutomationProperties.GetHeadingLevel`.

Copying (and dragging) a selection puts the plain-text projection on the
clipboard instead of WPF's text and rich formats: a selection inside one
paragraph or item copies the selected text; a selection across blocks keeps list
markers, a line break between items and a blank line between blocks. Action
labels and meaningful icon text are copied, link destinations and decorative
icons are not. The clipboard text uses Windows line endings (`\r\n`). The
adapter does not offer RTF or XAML clipboard formats, because they would
serialise each link's `NavigateUri` and leak destinations that the projection
leaves out.

`FlowDocumentScrollViewer` is the supported host: links and action buttons are
tab stops and activate with Enter, there is no editor caret or editor focus
model, and selection and copy work. A read-only `RichTextBox` with
`IsDocumentEnabled` also activates links on a plain click, but it is an editor
with a caret and its own focus handling, so the adapter does not target it.

## CLI, editor, and language service

New projects use RAMF2. Create one with `rax-translations init`, then validate,
generate, or start the language service:

```sh
rax-translations init --directory translations --catalog app \
  --default-locale en --namespace Example --class-name AppText
rax-translations validate --project translations
rax-translations generate --project translations --output obj/translations --emit-csharp --emit-json --emit-esm
rax-translations lsp
```

`rax-translations lsp` is the [language server](language-server.md) the editor
extensions run, and any other LSP client can run it too. It is hidden from help,
and from 1.0 its standard LSP surface and the `experimental.rax` protocol are
covered by the compatibility rules
([what that covers](language-server.md#compatibility)). The workspace it shares with the
Translations Editor is internal to the tool and the editor; it accepts unsaved
buffers and revisions. Rename, format,
extract-group, and inline-resource produce validated transaction plans. Extracting
a documented group leaves its authoritative declaration and metadata in place.
Mounted namespace renames update configuration while preserving physical roots.
Resource moves/duplicates/deletes and slot renames update affected slot contracts;
locale add/remove/fallback operations validate the complete fallback graph.

The stdio LSP implements incremental changes, UTF-8/16/32 position negotiation,
recoverable diagnostics, flat document symbols, folding, formatting, contract-aware
completion/hover, logical definitions, and versioned rename edits. Every
refactoring is standard LSP ([protocol revision 2](language-server.md#protocol-revisions)): F2
(with `prepareRename`) renames resources, MF2 locals, caller inputs and slot
references, and Extract Group and Inline Resource are `refactor.extract` and
`refactor.inline` code actions.
The compiler-owned language service (internal) supplies registered custom tags and aliases,
missing markup options, enum values and literal-only/default/required constraints
in completion details and hover. Standalone tags do not offer closing tags.
Variable suggestions use semantic tokens rather than literal text. Definitions and
references for caller inputs span translations of the same logical resource,
including mounted files and unsaved buffers. Locals remain scoped to their own
message, and same-named translation locals are excluded from caller-input results.
Definitions return explicit declarations; an implicitly used input has no
declaration target unless another translation declares it. Application call-site
navigation remains owned by native language services; Translations' resource
references are intentionally scoped to catalog sources. Standard resource F2
therefore never returns a partial edit unasked in a workspace containing
application or other non-resource sources: the server asks whether to rename
in resource sources only (`window/showMessageRequest`), and refuses when the
client cannot ask, as it does for unindexable links. The explicit
resource-source transaction is the opt-in boundary; callers must update native
application call sites separately.
Local-variable rename uses parsed symbol locations and rejects capture of an
existing variable. Quoted literals and ordinary message text are preserved.
The server applies the edits of the `rax.*` refactoring commands through
`workspace/applyEdit`; a client without `workspace.applyEdit` receives the
`WorkspaceEdit` instead. Extract and Inline code actions are resolved against the
document revision they were offered for. File-changing commands and actions need
the client's `create` resource operation and empty an inlined file for a client
without `delete`, such as Visual Studio 2026 (see the
[language server guide](language-server.md#client-compatibility)). A separate reader processes cancellation while one worker owns
request state; cancelled and stale requests return protocol errors rather than
obsolete edits. A bounded cache reuses byte-identical syntax across workspace
requests. New unsaved RAMF2 files participate in their configured source roots.
Refactors validate the complete catalog.

`rax.preview` returns normalized artifacts and examples; `rax.renderPreview`
executes the verified .NET plan with inert functional bindings. Hover adds
compiled input types and content/fallback locales when validation succeeds.
Explicit `rax.renameInput`, `rax.renameSlot` and `rax.renameResource`
commands perform the same resource-source transactions as F2 on an input, a slot
or a resource.

Document messages get block-aware tooling. Completion offers block tags at the
root of a document message, inline markup at the root of an inline message (a
translation follows the content kind of its base message, and a message without
content yet gets both), only `li` inside a list, and only inline markup inside a
paragraph, heading or list item; it also offers enum values and small integer
ranges such as heading levels. Hover on a block tag shows its placement, child
model and plain-text rendering, and hover on a message shows its content kind
and, for documents, the locked structure (one skeleton per distinct source
variant). Blocks that span lines fold, and headings appear under their message
in document symbols. Formatting lays out a plain document message with one block
per line and two spaces of indentation per list level; leaf text is kept byte
for byte. Messages with declarations, `.match`, quoted patterns, text between
blocks or unbalanced tags are left unchanged, and the other messages in the file
are still formatted. A quick fix for `RAXTR0078` joins one line break between
Thai, Lao, Khmer or Myanmar characters; each break of a message has its own fix
named after its lines. For a document message `rax.renderPreview` returns a
`blocks` tree (name, options, occurrence, child blocks and inline `runs`); its
top-level `runs` member holds the plain-text projection as a fallback for
clients that only render inline runs, such as the VS Code and Visual Studio
previews. Configuration-changing edits require a client that
synchronizes `rax.json` through `raxConfigurationSync` initialization options.

The editor discovers recursive resources and mounted namespaces, exposes logical
rows backed by physical files, edits message values, creates missing translations
in the corresponding locale file, previews and validates through the shared
compiler, and preserves physical revisions. Structural create/move/rename/
duplicate/delete and locale/fallback workflows use shared transactions, and rich
preview controls render the normalized inline tree. Document messages render as
inert paragraphs, headings and lists, with the pseudo-localization simulation
applied per block. Projects compile with the
v5 carrier; AST 5 preview requests execute the verified .NET artifact/pack plan
on the editor host and return inert semantic runs. The frontend never coerces
AST 5 into a JavaScript executor.

Editor changes are resource-only and do not rewrite application call sites.
Its closed XLIFF 2.1 profile (version 3) losslessly round-trips plain messages,
text with placeholders, for the supported execution contract: each placeholder is
an XLIFF `<ph>` carrying its MF2 expression. Messages with declarations or
selectors (plurals, selects) are exchanged as one unit with their syntax
protected: the declarations and `.match` as one `<ph>`, each variant as a `<pc>`
whose start code is its keys; import checks the declarations, the caller contract
and the target locale's plural categories. Markup produces the semantic-loss
report, is exported as `translate="no"`, and is skipped per unit on import rather
than approximated. The loss entry of a
document message (`XLIFF21-STRUCTURED-MESSAGE`) names the document profile;
segment-level XLIFF for documents is not part of this version. The same profile
is available without the editor through `rax-translations xliff export` and
`xliff import`; see the
[tool README](../../../tools/RunicArtifex.Translations.Tool/README.md#exchange-xliff-with-translators-and-tms-tools).

The version-explicit [RAMF2 v1 corpus](../../../specs/translations/corpus/ramf2-v1/README.md)
is the shared release oracle for the execution-v2 boundary. The compiler,
generated C#, .NET artifact-v5 loader, generated ESM, and ESM dynamic-pack
loader consume its common typed execution and rejection expectations. It is
evidence for the implemented contract, not a claim of general Unicode MF2 or
general XLIFF conformance.

The VS Code and Visual Studio extensions in
[editors](https://github.com/Runic-Artifex/editors) run this language
server from the project's local tool and add native IDE navigation and preview
commands; their READMEs describe configuration, supported refactor scope and host
checks. The VS Code extension is becoming one Runic Artifex extension for Translations
and the Runic Artifex SDK ([editors#2](https://github.com/Runic-Artifex/editors/issues/2)).
See [Language server](language-server.md) for the protocol, how editors launch
it and which versions work together.

## Pseudo-locales

A pseudo-locale shows untranslated, clipped and mirrored text while you develop,
before any translation exists. Declare them in `rax.json`:

```json
{
  "baseLocale": "en",
  "locales": ["en", "de"],
  "pseudoLocales": ["en-XA", "ar-XB"]
}
```

In a development build the compiler generates each one from the base locale, as
if `<tag>.ramf2` files existed beside every `<baseLocale>.ramf2` (or `<tag>/` beside
a direct `<baseLocale>/` directory), with the base locale as its fallback. Select
it by its own tag: `CreateManager("en-XA")`, `SetLocaleAsync("ar-XB")`, or
`{ locale: "en-XA" }` in ESM (in any case, `en-xa` or `en_XA` too).

A pseudo-locale is chosen only when it is requested by that tag. Locale fallback
and negotiation of every other tag skip it, in .NET (`SetLocaleAsync`,
`LocaleNegotiation`, `SetLocaleFromPreferencesAsync`, a locale that an overlay
adds) and in ESM (`resolveLocale`, `negotiateLocale`, `createLocaleSource`, the
SvelteKit locale routing), so a development build resolves them exactly as a
release build does: with `"baseLocale": "de"` and `"locales": ["de"]`, a request
for `en-US`, `en` or `en-GB` keeps `de` rather than choosing `en-XA`, and `ar-EG`
keeps `de` rather than choosing `ar-XB`. A preference list that names the
pseudo-locale itself, such as `["en-US", "en-XA"]`, selects it.

| Tag | Text | Direction |
| --- | --- | --- |
| `en-XA` | `Save {$name}` reads `[Śààṽéé Ada]`: ASCII letters accented, vowels doubled, padded with `~` to at least 35% more characters, and bracketed | left to right |
| `ar-XB` | `Save {$name}` reads `[`, U+202E, `Save `, U+202C, U+2068, `Ada`, U+2069, `]`: each run of text displays reversed under a right-to-left override (U+202E … U+202C), bracketed; as in any right-to-left locale, the placeholder is isolated ([bidirectional text](bidi.md)) | right to left (`localeDirection("ar-XB")` is `rtl`) |

Only the text of each pattern changes: placeholders, markup and its slots,
declarations, selectors and variant keys stay as written, so a pseudo message has
the base caller contract and formats the same in .NET and ESM. A label that
shows no brackets, or plain English, does not come from the catalog. Text that
is cut off before the closing bracket does not fit. In a document message the
brackets and padding go inside each paragraph, heading and list item, and empty
blocks stay empty. Plural selection uses the
pseudo tag's language (English for `en-XA`, Arabic for `ar-XB`), and numbers and
dates format for the tag. `ar-XB` keeps the base message's variants, so a count
whose Arabic category the base does not have (`two`, `few`, `many`, or any
ordinal, which is always `other` in Arabic) selects the `*` variant: `{$n}st` for
1 in English reads as the `*` text in `ar-XB`.

Release builds leave the pseudo-locales out:

- MSBuild (`RunicArtifex.Translations.Build`, the source generator) generates them when
  `Configuration` is `Debug`; set `RaxTranslationsPseudoLocales` to `true` or
  `false` to override.
- The Vite plugin generates them when Vite's mode is `development` (the dev
  server); the `pseudoLocales` option overrides it. In manifest mode it takes
  them out of the bundle otherwise, even when a Debug `dotnet build` generated
  them.
- The CLI generates them with `--pseudo-locales` on `validate`, `generate` and
  `verify` (and `pseudoLocales: true` in a `serve` request).

`pseudoLocales` accepts `en-XA` and `ar-XB`. A tag that is also in `locales`,
or that has source files of its own (`en-XA.ramf2`, `en-XA/*.mf2`), is `RAXTR0004`
in every build, so a stray file cannot ship as a real locale in release.

## Import a text-keyed catalog

Many applications key their catalog by base-language text: they call
`t("Remove user {name}")` and look the sentence up in a table per locale.
`rax-translations import-text` turns such tables into one RAMF2 group with
generated keys. Given `locales/de.json`

```json
{
  "Remove user {name}": "Benutzer {name} entfernen",
  "Remove user {name}!": "Benutzer {name} entfernen!",
  "Use {} for an empty object": "Verwenden Sie {} für ein leeres Objekt",
  " Indented": " Eingerückt"
}
```

and `locales/untranslated.json`, a JSON array of base texts without a
translation yet, such as `["Restart now"]`, run:

```sh
rax-translations import-text --project translations --group stored \
  --base locales/untranslated.json --table de=locales/de.json
```

The locale of each `--table` must be declared in `rax.json` and must not be the
base locale. The command writes `translations/stored/en.ramf2`:

```ramf2
# Imported by `rax-translations import-text`. The next import rewrites this file; edit the source tables instead.

restart_now = Restart now
remove_user = Remove user {$name}
remove_user_2 = Remove user {$name}!
use_for_an_empty_object = Use \{\} for an empty object
indented = {{ Indented}}
```

`translations/stored/de.ramf2` holds the German patterns under the same keys and
omits `restart_now`, which has no translation; with the default
`validation.translationCompleteness` this is `RAXTR0010`, so translate it or relax
the policy. `{name}` placeholders become `{$name}` in both locales, other braces
and backslashes are escaped, and text that an unquoted pattern would change
(outer whitespace, a leading `.`, a newline) is written as a quoted pattern. A
translation that uses a placeholder its base text lacks fails with `RAXTR0088` and
an `RAXCLI8214` diagnostic that names the base text; the command exits with 2 and
writes nothing.

The directory is the namespace, so the generated APIs name the messages
`stored_remove_user` and so on, as in `m.stored_remove_user({ name })` in ESM. A
key is the first seven ASCII words of the text without placeholders, with
diacritics removed, `n_` before a leading digit, `text` when nothing is left, and
`_2`, `_3` on collision. Running the command again after the tables change keeps
the key of every text that is still present, gives new texts new keys, never
reuses the key of a removed text in the same import, and lists the removed texts.
The group's files belong to the importer: edit the tables, not the `.ramf2`
files. `--dry-run` reports and validates the planned files without writing them.

`translations/stored/base-text.json` maps each base text, with its `{name}`
placeholders as given, to its message key:

```json
{
  "Restart now": "stored_restart_now",
  "Remove user {name}": "stored_remove_user",
  "Remove user {name}!": "stored_remove_user_2",
  "Use {} for an empty object": "stored_use_for_an_empty_object",
  " Indented": "stored_indented"
}
```

It lets an application look up text it stored in the base language, such as
English messages that an earlier version persisted, and show it translated. New
data should store [text references](transport.md) instead: a reference keeps the
key and typed arguments, so it survives changes to the base text.

## Versions and execution limits

RAMF2 resource syntax remains version **1**; the markup contract is version
**3** (version **2** for generated C# of a runtime before 0.15; runtimes of 0.15
accept both). The supported execution contract is **ramf2-execution-v2**:
normalized AST and resolved locale artifact **5**, .NET RAMF2 ABI requirement
**5** (**4** for a referenced 0.14 runtime, **3** before 0.14), and ESM ABI
**4**. The generator, CLI/MSBuild integration, and Vite plugin use that contract
for both direct `.mf2` and grouped `.ramf2` sources.

Artifact 5 includes the trusted markup registry, slot requirements, and
effective content locales. External pack loading checks these before activation;
payloads never register UI implementations.

The named MF2 baseline is LDML **48.2**; the implemented execution subset is
explicit in [the RAMF2 option table](../../../specs/translations/ramf2-execution-v2.json).
The pinned [locale capability matrix](capabilities.md) still applies. Unsupported
function options produce `RAXTR0065` rather than being silently ignored or clamped.

The shared MF2 syntax tree (internal to the compiler, the tool and the editor) keeps original
tokens, expression operands, options, attributes, declarations, selectors and
variant keys with UTF-8 spans. Unknown functions and overlapping markup survive
this syntax pass. The balanced-inline check separately reports `RAXTR0061`;
expression syntax diagnostics use `RAXTR0066`, and data-model errors use `RAXTR0067`.
The deterministic grammar pass retains full variant, key and pattern spans,
Unicode names, declarations, literals, options and annotations. Unformatted
literal locals and their plain aliases fold into output without becoming caller
inputs. Syntax support remains distinct from the bounded executor.

A declaration cannot bind a variable that appeared in any previous declaration,
including variable-valued options. Thus `.local $a = {$n}` followed by
`.input {$n :number}` reports `RAXTR0067` (Duplicate Declaration) on the later
`$n`; declare the input before the local instead. NFC-equivalent names have the
same identity. Quoted literal or annotation text does not count as a variable
reference. Local forward references and cycles are also data-model errors.
An `.input` can use its own variable as the operand but not within its function
options. For example, `.input {$s :string select=$s}` reports the same Duplicate
Declaration diagnostic at the input binding's name.

Variable-valued formatter options, expression annotations, formatted literal
operands/locals, and quoted wildcard execution use typed v5 semantics. C++ RAMF2,
terms, and group-atomic fallback remain unsupported.
Arbitrary rich XLIFF is outside the supported text-profile
scope; exports report semantic loss. Application-language call-site refactors
are delegated or refused, never implemented as blind text replacement.
Terms, group-atomic fallback, C++ RAMF2, rich XLIFF, application-language
call-site rewriting, marketplace distribution, and migration from non-RAMF2
legacy formats are outside the frozen RAMF2 v1 release boundary. They require a
separately versioned contract.

### Not supported in 1.0

These features are not planned for 1.0. Each could be added later without
breaking existing projects, through a new grammar, profile or contract version.

- **Message references, terms and atomic fallback of related messages.** A
  message cannot reference another message or a term, and related messages do
  not fall back together. Compose related messages in application code.
- **Document messages in XLIFF.** The closed XLIFF 2.1 profile reports
  document messages as `XLIFF21-STRUCTURED-MESSAGE` loss and skips them on
  import. Translate document messages in the `.ramf2` sources or the editor.
- **Richer document blocks.** Only the blocks listed under
  [Document messages](#document-messages) exist; nested lists, tables, quotes,
  code and embeds do not. Use a custom view for such content. The block set is
  open, so new blocks would be additive.
- **Per-locale structure overrides.** Translations keep the source's block
  structure (`RAXTR0074`). Split or merge content by changing the source message.
  The `markup.structure` key stays reserved and rejected in 1.0 for a future
  explicit override.
- **A web-hosted editor.** The Translations Editor is a separate product with its
  own planning.

Retained ABI-1 constructors and compatibility constants are documented in the
[compatibility-retention ledger](compatibility-retention.md). They are read-side
compatibility only: current writers emit the v5/RAMF2 ABI-2 contract described
above.

See [validation and measurements](ramf2-validation.md) for reproducible checks
and the recorded native Windows host results, and the
[diagnostics reference](diagnostics.md) for every `RAXTR` diagnostic.

The [semantic v5 contract](ramf2-semantic-v5.md) defines typed locals, literal
formatting, dynamic options, and precise key selection.
