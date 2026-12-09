# RAMF2 execution profile v2 and normalized AST v5

`ramf2-execution-v2` is the supported execution contract. Its message grammar,
normalized AST and locale artifact versions are **5**. Resource syntax and the
declarative markup contract remain version **1**. The [finite option table](ramf2-execution-v2.json) is
normative together with this document. The LDML 48.2 baseline and existing locale
capability table remain pinned.

CLI, MSBuild/source-generator, and Vite hosts emit typed C#/.NET and ESM
artifacts from this v5 model. Projects infer their representation from the
authoring files: direct `.mf2` messages or grouped `.ramf2` resources. The two
representations cannot be mixed. A runtime must explicitly recognize v5 before
accepting its artifacts; unknown or retired selectors are rejected rather than
selecting an older contract.

## Values, declarations and expressions

A value has one of four tags: `input`, `local`, `string-literal`, or
`number-literal`. References use NFC symbol identities. String literals retain
their decoded authored text. Number literals retain both their authored decimal
spelling (`value`) and their exact portable `canonical` value. The compiler also
retains the original shared syntax document, including raw tokens and locations.

An expression contains a required operand, its resolved underlying `valueType`,
an optional formatter function, an ordered option array and an ordered annotation
array. `valueType` is independent of the formatter's accepted input domain;
applying a formatter to an input/local reference never changes its carrier type.
Function-only expressions are
outside this profile. Unknown functions or options are errors. No function,
option, annotation, or local declaration is silently converted to plain text.

Declarations remain ordered and distinguish `.input` from `.local`. An input
declaration with a function annotation establishes its caller type. For an
unannotated input declaration or an undeclared operand, formatter constraints
across the whole message infer its type, following local operand chains back to
the input. With no constraint, the input defaults to string. Integer and decimal
constraints intersect at int64. Conflicting types are errors, independent of
expression order. A declared `:string` input remains string and cannot be
reinterpreted as numeric through a local alias.
All declared inputs and inferred operand inputs appear in the caller contract,
sorted by NFC name using ordinal order. Local names never become caller inputs.
Declaration order is validated before any inference or signature pre-seeding.
Following [LDML 48.2 declarations](https://github.com/unicode-org/cldr/blob/release-48-2/docs/ldml/tr35-messageFormat.md#declarations),
a declaration cannot bind a variable that appeared anywhere in a previous
declaration, whether as a binding, operand or variable-valued option. Names use
NFC identity; quoted literals and annotation text are not variable references.
An `.input` may use its own variable as its operand, but not in its function
options: `.input {$n :number maximumFractionDigits=$n}` and
`.input {$s :string select=$s}` are Duplicate Declaration errors.
Violations report `RAXTR0067`, `Duplicate declaration 'name'.`, at the later
binding's name span (or the input's own name span for a self-option). This shared
data-model rule applies throughout v5 compilation. References to a local before its declaration, including
cycles, remain data-model errors as well.

A local holds a **resolved underlying typed value**, independently of its
formatter and selection metadata. A functionless local alias keeps both that
value and its metadata. An explicit function consumes the same underlying typed
value, replacing the formatter/options with the explicit function and that
function's defaults. It never retags the value or reparses localized output.
For example:

```text
.input {$amount :number}
.local $percent = {$amount :number style=percent}
.local $alias = {$percent}
.local $decimal = {$alias :number style=decimal}
{{{$alias} / {$decimal}}}
```

For `amount = 0.5`, `$alias` carries the percent formatter over the number 0.5;
`$decimal` carries the decimal formatter over the same 0.5. Implementations must
not interpret the intermediate display `50%` as a string or the number 50.
Formatting a numeric literal or a constant local creates no caller argument.

Type inference also follows a functionless alias:

```text
.input {$n}
.local $a = {$n}
{{{$a :number}}}
```

This declares a decimal caller input `n` and gives the alias a decimal
`valueType`. Omitting the unannotated `.input` produces the same inferred operand
type, although that implicit input still cannot satisfy the explicit-declaration
requirement for dynamic options. An explicit `.input {$n :number}` also works
when it precedes the local. Moving either input declaration after
`.local $a = {$n}` is a Duplicate Declaration error, not a forward input
reference; later formatter or selector metadata cannot retroactively change the
earlier declaration.

Widening the accepted formatter domain does not widen the value's carrier:

```text
.input {$n :integer}
.local $a = {$n :number style=percent}
{{{$a :integer}}}
```

Here `n`, `$a`, and the output expression all retain `valueType: "int64"`.
`$a` inherits a number formatter, while the final expression replaces it with
the integer formatter. This is allowed because the underlying int64 was never
converted into a decimal or formatted string. A caller input explicitly declared
`:number` remains decimal, so an `:integer` override of that input or its aliases
is rejected. Selector and dynamic-option type checks likewise use the underlying
carrier, independently of the inherited formatter.

The function table fixes the following operand types. Int64 can be consumed by a
decimal function without losing its value. Other reference type conversions are
rejected. A literal is initially bound once to the function's accepted literal
type in the table; without a function, number literals bind decimal and string
literals bind string. Subsequent input/local formatter applications preserve
that bound type. Integer numeric literals must be integral and in signed int64
range.

| Functions | Operand type | Literal support |
| --- | --- | --- |
| `string` | string | string literal |
| `integer` | int64 | exact integral number literal in int64 range |
| `number`, `rax:relative-time`, `currency`, `unit` | decimal | portable number literal |
| `rax:boolean` | boolean | string literal `true` or `false` |
| `date` | date | string literal exactly `yyyy-MM-dd`, valid calendar date |
| `time` | time | string literal exactly `HH:mm:ss`, valid clock time |
| `datetime` | datetime | string literal exactly `yyyy-MM-ddTHH:mm:ssZ`, UTC |
| `rax:uuid` | guid | exactly 36 decoded characters in UUID D format; no whitespace padding |
| `rax:list` | list (ordered strings) | none |

## Finite function options

The JSON profile records every option's input type, literal/dynamic support,
enum or inclusive range, default, and error behavior. All listed options accept
literals. String options require string literals; integer options require
numeric literals with integral canonical values. No quoted-number coercion is
performed for integer options. `select` is literal-only; every other listed
option permits a typed dynamic value.

| Function | Option | Type / values or range | Default |
| --- | --- | --- | --- |
| `string`, `rax:boolean` | `select` | string: `exact` | `exact` |
| `integer`, `number` | `select` | string: `plural`, `ordinal`, `exact` | `plural` |
| `integer`, `number` | `useGrouping` | string: `auto`, `always`, `never`, `min2` | `auto` |
| `number` | `style` | string: `decimal`, `percent` | `decimal` |
| `number` | `minimumFractionDigits` | int64: 0..6 | 0 |
| `number` | `maximumFractionDigits` | int64: 0..6 | 6 for decimal; 4 for percent |
| `date`, `time`, `datetime` | `style` | string: `iso`, `short`, `medium`, `long`, `full` | `iso` |
| `datetime` | `timeZone` | string: `local`, `utc` or an IANA time zone ID (at most 64 characters matching `^[A-Za-z][A-Za-z0-9_+-]*(?:/[A-Za-z0-9_+-]+)*$`) | `local` |
| `rax:uuid` | `style` | string: `d`, `n`, `b`, `p` | `d` |
| `rax:relative-time` | `unit` | string: `second`, `minute`, `hour`, `day`, `week`, `month`, `year` | `day` |
| `rax:relative-time` | `numeric` | string: `always`, `auto` | `always` |
| `rax:list` | `type` | string: `conjunction`, `disjunction`, `unit` | `conjunction` |
| `rax:list` | `style` | string: `long`, `short`, `narrow` | `long` |
| `number` | `rax:notation` | string: `standard`, `compact` | `standard` |
| `number` | `rax:compactDisplay` | string: `short`, `long` | `short` |
| `currency` | `currency` | string: a pinned ISO 4217 code (required) | — |
| `currency` | `currencyDisplay` | string: `symbol`, `narrowSymbol`, `code`, `name` | `symbol` |
| `currency` | `currencySign` | string: `standard`, `accounting` | `standard` |
| `currency`, `unit` | `useGrouping` | string: `auto`, `always`, `never`, `min2` | `auto` |
| `currency` | `fractionDigits` | int64: 0..6, or the literal `auto` (MF2), which the compiler leaves out of the AST | `auto`: the currency's CLDR digits |
| `unit` | `unit` | string: a pinned unit or `X-per-Y` of two pinned simple units (required) | — |
| `unit` | `unitDisplay` | string: `short`, `long`, `narrow` | `short` |
| `unit` | `minimumFractionDigits`, `maximumFractionDigits` | int64: 0..6 | 0 and 6 |
| every function | `u:dir` | string: `ltr`, `rtl`, `auto`, `inherit`; literal-only | the function's direction (see [Bidirectional text](#bidirectional-text)) |

For number formatting, `0 <= minimum <= maximum <= 6` for decimal and
`0 <= minimum <= maximum <= 4` for percent. Omitted bounds use the table defaults;
implementations must not adjust another bound to make an invalid pair fit. The
display rounding mode is halfExpand (nearest; halfway away from zero). Percent
display multiplies by 100. These options never change the typed value: a local
or alias keeps the underlying number, and a later formatter starts from it. They
do determine the numeric selection operand described under
[Numeric selection operand](#numeric-selection-operand).

### Digit grouping

`useGrouping` on `:integer` and `:number` has the names, values and default of
Unicode MessageFormat 2 (`spec/functions/number.md`), which takes them from
`Intl.NumberFormat`. It decides whether the integer part of the displayed
number is split into groups; it never changes the typed value or numeric
selection. With the primary group size `p` of the locale's pinned CLDR pattern
(3 in almost every locale) and an integer part of `d` digits:

| Value | Groups when |
| --- | --- |
| `auto` (default) | `d - p >= m`, where `m` is the CLDR `minimumGroupingDigits` of the content locale's language family |
| `always` | `d - p >= 1` |
| `min2` | `d - p >= max(2, m)` |
| `never` | never |

`m` comes from the pinned CLDR subset: 2 for `es` and `it`, 1 for the other
pinned families and for a language without pinned data. So in English
`{$n :integer}` formats 1234 as `1,234`; in Spanish `auto` keeps `1234` and
groups `12.345`, while `always` gives `1.234`; `min2` gives `1234` and `12,345`
in English. This is the rule ICU applies, so for the pinned families the result
matches `Intl.NumberFormat` with the same `useGrouping` value.

The group separator, the minus sign, the decimal separator, the group sizes
after the primary one (such as the Indian `12,34,567`) and the digits come from
the pinned CLDR number formats of the formatting locale (see [Numbers and
digits](#numbers-and-digits)), not from platform globalization. Every
`useGrouping` value, `never` included, uses the locale's minus sign and digits,
so `{$n :integer useGrouping=never}` and `{$n :number useGrouping=never
maximumFractionDigits=0}` write the same text (`-1234` in English, `‎−۱۲۳۴` in
Persian). Text that must stay ASCII, such as a code, uses `:string`.
A .NET process without platform locale data (`InvariantGlobalization`) formats
numbers exactly as with it. Both runtimes apply the same pinned data; the
[grouping conformance corpus](corpus/ramf2-grouping-conformance.json) records
the shared expectations.

Before 0.7.0-preview.4, `:integer` defaulted to `never` and accepted only
`always` and `never`, and `:number` never grouped. Write `useGrouping=never` to
keep that output (in a locale with Latin digits and an ASCII minus sign).

### List formatting

`:rax:list` formats an ordered list of strings the way `Intl.ListFormat` does.
Its `type` and `style` options have the `Intl.ListFormat` names and select the
CLDR `listPatterns` of the content locale's language family: `conjunction` uses
`standard` ("A, B, and C"), `disjunction` uses `or` ("A, B, or C") and `unit`
uses `unit` ("3 ft, 7 in"), each in its `long`, `short` or `narrow` form. The
patterns come from the pinned CLDR subset for every locale family in the
[capability matrix](capabilities-v2.json); a content locale without them is a
compile-time `RAXTR0031` error and a runtime format error.

```text
.input {$guests :rax:list}
.local $choices = {$guests :rax:list type=disjunction style=short}
{{Invited: {$guests}. Seat one of {$choices}.}}
```

A list caller input is declared by `:rax:list` or inferred from it; there is
no list literal, a list cannot select a variant, and no other function accepts
it. Without a function, a list value formats with the default options. Items
are inserted verbatim in caller order: they are not sorted, trimmed or
formatted. Zero items format as the empty string and one item as itself; two
items use the CLDR `2` pattern; three or more use `start` for the first two
items, `middle` for each inner item and `end` for the last.

As in ICU, Spanish (`es`) adapts the conjunction before the last item: when the
`2` or `end` pattern is `{0} y {1}`, `y` becomes `e` before an item that starts
with `i`, or with `hi` not followed by `a` or `e` ("Juan e Inés", "agua y
hielo"). Otherwise, when it is `{0} o {1}`, `o` becomes `u` before an item that
starts with `o`, `ho` or `8`, or is `11` or starts with `11 ` ("siete u ocho").
The comparison ignores ASCII case. The patterns contain no other contextual forms
for the supported families. Both runtimes apply the same generated patterns and
rule, so list output is exact across .NET and ESM; the
[list conformance corpus](corpus/ramf2-list-conformance.json) records the shared
expectations.

The C# API takes `IReadOnlyList<string>` and the ESM API `readonly string[]`;
both copy the items when the message is formatted (.NET when the argument is
created), and reject a null or non-string item. Transport version 1 has
no list value; [transport version 2](transport-v2.md) carries a list argument as
an array of strings.

A variable used as a dynamic option must refer to an explicitly declared input
of the option's type, or to a previously declared local of that type whose
transitive caller inputs are all explicitly declared. Constant typed locals are
allowed. An implicit operand input does not count as an explicit option input.
Dynamic option dependencies are part of the caller contract. A formatter that
uses `$digits` as a precision option therefore requires an int64 caller input,
even when `$digits` never appears in the output pattern.

Unknown options, bad literal types/values and provably invalid static constraints
are compiler errors (`RAXTR0065`). Resolved dynamic values use the same enum,
range, and cross-option checks. Invalid dynamic values are evaluation errors;
they never select a different enum, clamp precision, silently use defaults, or
coerce caller types. Defaults apply only to omitted options. The runtime branch
must map this error to its public error API without turning it into output.

### Localized formatting

Numbers, percentages, dates and times format in the **formatting locale**: the
canonical requested tag (the one the caller asked for, such as `de-CH`, before it
resolves to a catalog locale) without its extensions and private-use subtags,
when its language subtag equals the message's effective content locale's and
both tags have the same **implied script**; otherwise the content locale. The
implied script is the tag's explicit script, else the likely script of its
language and region from the pinned CLDR 48.2 likely subtags (`sr` → Cyrl,
`sr-ME` → Latn, `zh` → Hans, `zh-TW` → Hant, `de` → Latn), else none (a language
without CLDR data, whose tags then match only when neither names a script). So
`sr-Latn` over Cyrillic `sr` text, `zh-TW` over `zh` text and `zh-CN` over
`zh-Hant` text format in the content locale, while `zh-TW` over `zh-Hant`,
`de-CH` over `de` and `de-Latn-CH` over `de` format in the requested one. The
formatting locale drops an explicit script that adds nothing, so that platform
data knows the tag: the likely script of the language and region, for a language
whose CLDR likely subtags for the language and its regions (the language-only
and language-region keys, such as `sr` and `sr-ME`) name only one script
(`de-Latn-CH` formats as `de-CH`, `en-Latn-US` as `en-US`). A language-script key
such as `en-Shaw` does not count. The script of a language whose likely subtags
name several scripts stays (`sr-Cyrl-BA`, `zh-Hans-HK`; also `az`, `ha`, `kk`,
`ku`, `ky`, `mn`, `ms`, `pa`, `sd`, `tg`, `ug`, `uz`, `yue` and a few others).

Extensions are dropped because the runtimes would apply them differently
(`en-US-u-ca-buddhist` and `ja-JP-u-ca-japanese` format Gregorian dates as `en-US`
and `ja-JP`; `-u-hc-` and every `-u-nu-` value but `latn` are dropped too) and
requested tags can come from untrusted input. The one kept keyword is
`-u-nu-latn`: where the formatting locale's default numbering system is not
Latin, the formatting locale keeps it (`ar-EG-u-nu-latn`) and numbers, dates and
times use Latin digits and the locale's Latin-digit symbols (see [Numbers and
digits](#numbers-and-digits)). Plural and ordinal rules, list patterns, relative-time
patterns and the locale reported on content stay on the content locale; the
number in relative time formats in the formatting locale, as `:number` does
(`fa` text for a `fa-u-nu-latn` user: `5 روز دیگر`). Content reports both
(`.NET LocalizedTextContent.Locale`/`FormattingLocale`, ESM
`locale`/`formatLocale`).

#### Numbers and digits

Numbers, percentages and the number in relative time come from pinned CLDR 48.2
data (`numbers` in [the pinned subset](cldr/README.md)), looked up along the
formatting locale's CLDR parent chain, so both runtimes write the same text on
every platform, with or without platform locale data:

- the locale's **default numbering system** (CLDR `defaultNumberingSystem`):
  native digits for `ar-EG`, `ar-SA` and the other Arabic locales CLDR gives
  `arab`, `fa`, `ps`, `ur-IN` (`arabext`), `bn`, `as` (`beng`), `mr`, `ne`
  (`deva`), `my` (`mymr`), `dz` (`tibt`) and the rest, and Latin digits
  elsewhere, including `ar`, `ar-MA` and `hi`; `-u-nu-latn` selects Latin digits;
- that numbering system's decimal, group and minus symbols;
- the group sizes of its standard decimal pattern, and of its percent pattern
  for percentages;
- its percent pattern, verbatim: the prefix and suffix around the digits with
  the locale's percent sign (`50 %` in German with U+00A0, `%50` in Turkish,
  `۵۰٪` in Persian, `50 %` in Occitan with U+202F). Without a negative
  subpattern, the minus sign precedes the positive prefix (`-%12,5`).

A message from a locale artifact whose `formatData` has number records
(`numbers`, see [Embedded format data](#embedded-format-data)) looks the
formatting locale up in those first, with their `minimumGroupingDigits` (1
where they have none), and only then in the runtime's data: an overlay that adds
a language formats with that language's symbols and digits on an ESM catalog
that does not embed it (`1.234,50 €` for a `de` overlay of an `en` catalog,
`١٬٢٣٤٫٥` for `ar-EG`). Dates and times write their digits the same way. A locale without CLDR data uses CLDR root's (`1,234.5`, `-1`, `50%`). A
visible decimal of zero has no sign: `-0.0001` with `maximumFractionDigits=2`
is `0`, and `-0.00001` as a percent is `0%`, in both runtimes. This is the
value plural and exact selection compare (key `0` matches), and the one
deliberate difference from `Intl.NumberFormat`, which writes `-0` and `-0%`
(its default `signDisplay`). The all-locale comparison checks it as a known
difference. The digits are the visible decimal, grouped as described under [digit
grouping](#digit-grouping), then written in the numbering system's digits.
Localized dates and times are written in the same digits: the platform formats
them with Latin digits, and each ASCII digit is then replaced. Lists insert
their items verbatim, so they add no digits.

Localized dates and times come from platform globalization by these rules:

| Function | `short` | `medium` | `long` | `full` |
| --- | --- | --- | --- | --- |
| `date` | CLDR short date | CLDR medium date | CLDR long date | CLDR full date |
| `time` | CLDR short time | CLDR medium time | CLDR medium time | CLDR medium time |
| `datetime` | date and time in the style, joined by U+0020, in `timeZone` | | | |

- A year is written in full, so short dates show the full year (.NET's short
  date pattern; ESM replaces a shorter year field): a Gregorian year with at
  least four digits, another calendar's year as its full number (Thai Buddhist
  `4/11/2569`).
- A `time` is a wall-clock time without a zone, so the longer styles do not add a
  zone name.
- `timeZone=local` is the host's zone (.NET `TimeZoneInfo.Local`, which .NET
  caches until `TimeZoneInfo.ClearCachedData()`; ESM the default `Intl` zone, read
  on every call). In ESM a resolver installed with `configureTimeZoneResolver`,
  such as the server entry's request-scoped `runWithLocale(locale, operation, {
  timeZone })`, supplies the zone instead; a zone it returns that the engine does
  not know is ignored. `utc` is UTC and any other value is an IANA ID (.NET
  `TimeZoneInfo.FindSystemTimeZoneById`). `iso` is always UTC and ignores
  `timeZone`.
- A zone the platform cannot resolve is an evaluation error whose message starts
  `The time zone '<id>' is not available.` in both runtimes (.NET
  `TranslationFormatException`, ESM `RangeError`); there is no fallback to UTC.
  This covers unknown IDs and IDs missing from the platform's zone data: .NET
  reads tzdata on Linux and macOS (images without tzdata, such as chiseled or
  distroless ones, resolve no IANA zone and treat `local` as UTC) and converts
  IANA IDs to Windows zones through ICU on Windows (NLS and invariant mode
  resolve none). Windows zone data also lacks most historical rules, so instants
  before about 2000 can differ from ESM's tzdata. A wall-clock year outside
  1..9999 is an evaluation error too.
- Digits are those of the formatting locale's default numbering system, as for
  numbers (`৪/১১/২০২৬` in Bengali, `٤‏/١١‏/٢٠٢٦` in `ar-EG`, `4‏/11‏/2026` for
  `ar-EG-u-nu-latn`); U+202F is written as U+0020, and a run of one
  bidirectional mark (U+200E, U+200F, U+061C) is written once.
- Where .NET's names differ from CLDR's, .NET writes the pinned CLDR names: the
  format-context weekday of a pattern with `EEEE` (.NET's `dddd` is the
  stand-alone name, so Latvian would write `Trešdiena` for CLDR's `trešdiena`;
  also `brx hnj km ks-Deva ml mn os sd-Deva shn tk yo`), and the flexible day
  period of a time pattern with `B` (`zh-Hant` and so `zh-TW`: `凌晨12:00`,
  `中午12:30`, `晚上7:45`, where .NET writes AM/PM).
- A locale the JavaScript engine has no data for (Intl data covers fewer locales
  than CLDR) formats in ESM with the nearest locale of its CLDR parent chain that
  the engine has (`ht` → `fr-HT`), else `en-US`, never the host's default
  locale, so server and browser agree. This applies where the engine lacks the
  whole language: `Intl` tries the truncations of the first tag before the
  next entry, so a missing region such as `pt-AO` would fall back to `pt`
  (Brazil) rather than `pt-PT`.
- Without platform locale data (.NET `InvariantGlobalization`), the invariant
  culture's patterns apply instead of an error, as for numbers.
- .NET must run in ICU mode, the default on every platform, for these rules.
  Windows NLS mode (`System.Globalization.UseNls`) lists other date patterns, so
  there `medium` dates are the short pattern and `long` dates the full one, and
  IANA zones are unavailable (see above); its output is not conformance-tested.

The conformance corpus
[`corpus/ramf2-date-percent-conformance.json`](corpus/ramf2-date-percent-conformance.json)
gives every supported locale family's styles, time zones, percentages and
formatting-locale cases; .NET and ESM must produce each expected string. Its
documented tolerance covers characters that platform ICU versions write
differently for the same punctuation: the space (U+0020, U+00A0, U+202F) and the
apostrophe (U+0027, U+2019, as in the `de-CH` group separator `1'234`). Every
other character must match exactly, except that a case can list `alternates`:
the exact output of a platform ICU whose locale data differs. CI runs the corpus on Linux, Windows
(`icu.dll`) and macOS (Apple's ICU), with the ESM half in Bun and Node.

A generated comparison (`LocalizedFormatComparisonTests`) formats numbers,
percentages, dates and times in both runtimes for every CLDR locale, and again
with `-u-nu-latn` for each locale whose default numbering system is not Latin.
Numbers and percentages must agree exactly everywhere, and with
`Intl.NumberFormat` where the engine carries CLDR 48. Dates and times are
compared where .NET and the engine load the same ICU version (the locked
development shell; CI's Linux .NET loads the distribution's older ICU and only
reports them): every difference must be within the tolerance above or be listed,
with its reason, in
[`corpus/localized-format-divergences.json`](corpus/localized-format-divergences.json)
(`shn-TH`'s Buddhist era name and `haw`'s Roman month numerals, which .NET
cannot write). Locales the engine has no data for are reported, not compared;
the comparison records them per engine and ICU version in
[`corpus/localized-format-engine-coverage.json`](corpus/localized-format-engine-coverage.json)
and fails when an engine with the recorded ICU version covers a different set
(`--test-parameter update-engine-coverage=true` regenerates it). The locked
development shell sets `RAX_EXPECT_STRICT_DATES=1`, so there the comparison
fails instead of reporting when .NET and an engine load different ICU majors.
On every engine that carries the pinned CLDR version, CI's Node step included,
it also checks that the pinned digits of each covered locale's dates and times
equal `Intl.DateTimeFormat`'s own output in its default numbering system, and
that a negative value displaying as zero differs from `Intl.NumberFormat` only
by Intl's sign (see [Numbers and digits](#numbers-and-digits)).
Platform data can also differ for
non-Gregorian default calendars and, in ESM, for dates before the Gregorian
reform of 1582, where `Intl` uses the Julian calendar.

The ESM runtime also accepts a `Date` or an ISO 8601 string with seconds, an
optional fraction and `Z` or an offset for a `datetime` input. It drops
sub-second digits and keeps the canonical UTC carrier, so the transport form
stays `yyyy-MM-ddTHH:mm:ssZ`.

### Currencies, units and compact notation

`:currency`, `:unit` and `:number rax:notation=compact` format from the
pinned CLDR data of `specs/translations/cldr/rax-formats-48.2.json` that the
compiler embeds with the messages (D055.4): the currencies and units they use
or `rax.json` `formats` declares, and the compact styles they use, for every
CLDR data ID of the catalog's languages. A generated catalog, .NET or ESM, embeds
one selection for all its messages and locales, and a locale artifact
(`formatData`) that of its messages. A message of a pack or overlay whose
`formatData` has no currency, unit and compact data (`locales`) uses the
catalog's, in both runtimes, and fails like any other lookup where the catalog
lacks the entry (`The catalog does not embed currency 'CHF'.`); the compiler
writes that data into every artifact whose messages need it. A catalog whose
messages use none of these functions carries neither their formatters nor
their function and option table entries: the ESM runtime rejects an exact
artifact that uses them as `RAXTR0023/unsupported-function` and skips such a
message of an overlay with the diagnostic `unsupported-function`; it does not
read the currency, unit and compact members of `formatData`. `:currency` and `:unit` are formatters only:
their selection is `none`. An unknown code or unit is `RAXTR0101`; a `currency`
or `unit` option from a variable requires the `rax.json` set (`RAXTR0102`), and a
value outside it is an evaluation error. Every lookup walks CLDR's parent chain
of the formatting locale's data ID to the first locale with the entry; the
numbering system is the formatting locale's (its default, or `latn` for
`-u-nu-latn`), and plural categories are the formatting locale's cardinal ones
of the visible number.

- **Currency.** The amount is rounded halfExpand to `fractionDigits`, else the
  currency's CLDR digits, with trailing zeros kept. `name` writes the visible
  number with the locale's standard decimal pattern and the currency's separators
  (its own `decimal`/`group`, else the locale's `currencyDecimal`/`currencyGroup`,
  else the number symbols) into the locale's currency unit pattern of the number's
  plural category, with the currency's display name of that category. The other
  displays take the accounting pattern for `accounting`, else the currency's own
  pattern, else the standard pattern; group sizes, affixes and the negative
  subpattern (an implicit one puts the minus sign first) come from it, `¤` becomes
  the symbol, the narrow symbol or the code, and CLDR's currency spacing inserts a
  no-break space between a digit and a symbol whose adjacent character is neither
  of category S nor Z. ICU applies the default currency's own pattern of a locale
  to every currency and does not use `alphaNextToNumber` patterns; RAMF2 follows
  TR35 (`specs/translations/corpus/currency-unit-divergences.json`).
- **Unit.** The number is formatted as `:number` with the same fraction
  digits and grouping and replaces `{0}` in the unit's pattern for its plural
  category and width; a missing width uses the next wider one. `percent` in
  `short` and `narrow` uses the locale's percent pattern without multiplying.
  `X-per-Y` without its own CLDR entry formats X's pattern, then applies Y's
  `perUnitPattern` or, without one, the locale's per pattern with Y's `one`
  pattern stripped of `{0}` and trimmed.
- **Compact.** For the magnitude m of the value, the pattern of 10^min(m,
  largest) gives the divisor 10^(m − zeros + 1) (none for a `0` pattern or below
  10³). The scaled value is rounded halfExpand to the fraction digit options when
  given, else to whole numbers with at least two significant digits, without
  trailing zeros. With only `minimumFractionDigits`, the maximum is
  max(3, minimum), as `Intl.NumberFormat` rounds a decimal (`1234` →
  `1.234K` for 0 and 2, `1.2340K` for 4); with only `maximumFractionDigits`, the
  minimum is 0. When rounding reaches the next magnitude and its divisor
  differs, the value is scaled and rounded again with it (999999 → 1M). The
  pattern of the rounded magnitude is chosen by the plural category of the
  scaled number (an explicit `1` pattern for exactly 1); its run of zeros is
  replaced by the number, grouped as `min2` under `useGrouping=auto`, and the
  minus sign goes first unless the pattern has a negative subpattern. Selection
  on a compact `:number` uses the displayed number (see [Numeric selection
  operand](#numeric-selection-operand)). Compact notation does not apply to
  `style=percent`.

Placeholders of `:currency` and `:unit` have the direction of their formatting
locale for bidi isolation, as numbers do.

### Embedded format data

The data the compiler embeds (`generatedLocaleData.formats` in ESM, a generated
.NET catalog's `Formats`, an artifact's `formatData`) has the members below, all
optional and no others. Both runtimes check an artifact's `formatData` with
these rules when they load it, in exact packs and overlays alike, and reject
data that breaks one as `RAXTR0023/malformed`, so a crafted pack never reaches a
formatter (`specs/translations/corpus/ramf2-format-data-invalid.json`). A text is
a string of 1 to 128 UTF-16 code units; a record is an array whose first and
last values are texts and whose others are texts or `null`; a data ID is a CLDR
locale ID (`language[-Script][-REGION][-variant…]`, at most 64 characters).

- `currencies` (code → CLDR fraction digits 0..6, at most 256 three-letter
  uppercase codes), `dynamicCurrencies` (distinct codes of `currencies`),
  `dynamicUnits` (distinct unit identifiers: lowercase letters and digits in
  hyphen-separated parts, at most 64 characters), each list at most 256 long,
  and `locales` (at most 2,048 data IDs). `currencies` and `locales` come
  together, and with either of the lists.
- Each `locales` entry has at most the sections `currencyFormats`, `currencies`,
  `units`, `per` and `compact`, keyed by numbering system (4 to 8 lowercase
  letters, at most 16), code, unit identifier or width (at most 256 each):
  - `currencyFormats`: a record of 3 to 10: the standard and accounting
    currency patterns, the currency unit pattern of `other` and those of the
    other categories (`null` or each with one `{0}` and one `{1}`), and the
    currency decimal and group separators (`null` or at most 8 code units). A
    currency pattern has one or two subpatterns at an unquoted `;`, balanced
    quotes, one unquoted `¤` per subpattern, and one unquoted run of `#`, `0`,
    `,` and `.` whose integer groups are non-empty runs of `#` and `0`, the
    last ending in `0`, with at most one `.`.
  - `currencies`: a record of 3 to 11: symbol, narrow symbol, the display names
    of `other` (required) and the other categories, the currency's own pattern
    (`null` or a currency pattern), and its separators.
  - `units`: one to three widths (long, then short and narrow, which may be
    `null`), each a record of 1 to 7: the patterns of the plural categories (at
    most one `{0}` and no `{1}`) and the per-unit pattern (one `{0}`).
  - `per`: `long`, `short` or `narrow` → a text with one `{0}` and one `{1}`.
  - `compact`: numbering system → `short` and/or `long` → a table of 1 to 32
    records of 1 to 7, the patterns of 10³ onwards. A pattern of 10^m is `0`,
    or one or two subpatterns with balanced quotes and at most one unquoted run
    of zeros, of at most m − 2 zeros.
- `numbers`, in a locale artifact whose messages format numbers, dates or times:
  `locales` (data ID → number record), `grouping` (data ID → 1..4), and the
  CLDR `likely` subtags, `parents` and `aliases` of the artifact's languages
  (tag → tag, ASCII letters and digits in hyphen-separated parts of 1 to 8, at
  most 64 characters, at most 4,096 each), with which the ESM runtime resolves
  a tag of a language its catalog does not embed. A number record has 13 or 25
  strings: the numbering system (4 to 8 lowercase letters) and its 12 fields,
  then, when it is not `latn`, `latn`'s 12. The fields are the ten digits (all in
  the Basic Multilingual Plane or all surrogate pairs; `0123456789` for
  `latn`), the decimal, group and minus symbols (1 to 8 code units), the
  decimal and percent group sizes (`1` to `9`), and the four percent affixes (at
  most 16 code units).

The ESM runtime of a catalog without the currency, unit and compact formatters
checks the members and `numbers` but does not read `currencies`, the lists and
`locales`. Parsed patterns and number formats are cached per data object, so
the caches of a long-running process are bounded by the data it loaded and go
away with an artifact.

## Bidirectional text

Placeholders are isolated with Unicode MessageFormat 2's default bidi strategy
([LDML 48](https://github.com/unicode-org/cldr/blob/release-48-2/docs/ldml/tr35-messageFormat.md)).
The message direction (`msgdir`) is the direction of the message's effective
content locale. A placeholder's direction is its `u:dir` (`ltr`, `rtl`, `auto` for
unknown, `inherit` for `msgdir`); without one, `integer`, `number`, `date`, `time`
and `datetime` have their formatting locale's direction, `rax:relative-time`
and `rax:list` the content locale's, `rax:uuid` and `rax:boolean` are left
to right, and `string` and literals are unknown. When the strategy applies, each
item of a `rax:list` is wrapped in FSI and PDI before the CLDR list pattern
joins them (the Spanish and Hebrew conjunction rules still read the raw item). A left-to-right
placeholder stays bare when `msgdir` is left to right and its `u:dir` is absent or
`inherit`, and is otherwise wrapped in U+2066 LRI and U+2069 PDI; a right-to-left
one in U+2067 RLI and PDI; one of unknown direction in U+2068 FSI and PDI. Markup
is not isolated; placeholders inside markup are isolated like any other.

The catalog's `runtime.bidiIsolation` (`default`, `on`, `off`) decides whether the
strategy applies: `on` always, `off` never, and `default` per format call, on when
the requested locale, the catalog locale it resolved to or the message's content
locale is right to left. `default` is carried to the runtime unresolved, so a
right-to-left overlay or pack of a left-to-right catalog is isolated. When the
strategy does not apply, only a placeholder whose `u:dir` is `ltr`, `rtl` or
`auto` is isolated. `u:dir` must be a literal; pack validators reject a variable
one, as the compiler does. `u:dir` is a formatting option
like the others: a functionless local alias keeps it, an explicit function
replaces it, and formatters ignore it. A locale is right to left when its
explicit script, else its CLDR likely script, is one of CLDR's right-to-left
scripts; both runtimes use the pinned likely subtags (.NET `LocaleDirection`, ESM
`localeDirection`). The cross-runtime oracle is
[`corpus/ramf2-bidi-conformance.json`](corpus/ramf2-bidi-conformance.json).

## Annotations and markup

Annotations are inert and ordered. Absence of `value` means valueless, while
`{kind: "string-literal", value: ""}` means an explicit empty string. Numeric
annotations use the number-literal tag and canonical decimal field. Annotation
values cannot reference inputs or locals. Annotations do not format values,
participate in selection, add caller arguments, or affect caller fingerprints.

Normalized markup nodes retain open/close/standalone events, ordered typed
options, and ordered annotations, including annotations on closing events. The
balanced-inline constraint is validated separately from grammar. The
markup contract (version 2) owns names, aliases, option schemas, slots and renderer
behavior. The semantic compiler preserves unresolved markup events; project
contract linking and conversion to renderer plans belong to the backend adapter.
Semantic compilation alone is not proof that a project markup contract is met.

## Variant keys and selection

Each variant key is tagged `wildcard` or `literal`; the empty key vector is used
for a simple, non-selector pattern. Only bare `*` is wildcard. `|*|` is a literal
star and can exactly match a string. Literal text is preserved as authored after
escape decoding. NFC normalization is used for comparison and key validity,
never to rewrite authored pattern text or literal values.

String selector literals compare by NFC and ordinal equality. Boolean literals
must be exactly `true` or `false`. Numeric selector keys must be a portable
decimal spelling (quoted or unquoted), or an enabled CLDR category (`zero`,
`one`, `two`, `few`, `many`, `other`). Numeric exact keys store their canonical
decimal value. Int64 selectors additionally require exact keys to fit int64.
Category keys are invalid for `select=exact`. Malformed unquoted number-like
keys such as `01` and `1bad` are invalid even for string selectors.

The rank of one matching key is:

| Selector | Highest to lowest rank |
| --- | --- |
| Decimal/int64 | numeric exact (2), selected plural/ordinal category (1), wildcard (0) |
| String/boolean | exact (1), wildcard (0) |

Nonmatching keys eliminate a variant. Compare remaining rank vectors
lexicographically in authored selector order; an earlier selector wins before
later selector ranks are considered. Equal rank vectors retain authored variant
order. Source order never lets a category beat an exact number on that selector.

Reject duplicate normalized key vectors, including canonically equivalent
Unicode strings and equivalent numeric keys (`1`, `1.0`, `|1e0|`; `-0`, `0`).
Wildcard and literal-star keys remain distinct. Vector equality is structural,
not delimiter concatenation. Every matcher requires an all-wildcard vector with
exactly one key per selector. Selector identities must be unique, and only
string, boolean, int64 and decimal values can select variants.

### Numeric selection operand

Following MF2 rule selection, which applies the rules to "the operand, as
modified by function options", a decimal or int64 selector compares its
**visible decimal**: the number its formatter displays, before localized
punctuation. The selector's resolved formatter, including one inherited through
a functionless alias, determines it:

- `number`: multiply by 100 for `style=percent`, round halfExpand to
  `maximumFractionDigits`, then remove trailing fraction zeros down to
  `minimumFractionDigits` or pad with zeros up to it. Omitted options use the
  table defaults, so a plain `:number` rounds to six fraction digits.
- `number` with `rax:notation=compact`: the displayed number at full scale,
  rounded as it displays in the formatting locale (1.04 displays `1` and is 1,
  1234 displays `1.2K` and is 1200), with the compact exponent as `e`, as TR35
  and ICU select a compact number. In English 1.04 selects `one` (`1
  follower`); in French 1.5 million (`1,5 M`) selects `many` (`e = 6`), as
  `million de` requires. An exact key compares the same value, so 1040
  (`1K`) matches key `1000`.
- `integer`: the int64 value.
- `rax:relative-time`: the canonical decimal value.

The `select` option and the selection mode do not change this operand. The CLDR
plural (`select=plural`) or ordinal (`select=ordinal`) category applies the pinned
locale rules to the CLDR operands of the visible decimal: `n` is its absolute
value, `i` its integer digits, `v` and `f` its visible fraction digit count and
value, `w` and `t` the same without trailing zeros, and `e` (`c`) the compact
exponent, 0 except for compact notation. The caller's decimal scale is never
significant: caller values `1` and `1.0` have the same visible decimal. Only the
formatter options add visible fraction digits. For example, in English:

| Expression | Value | Displays | Operands | Category |
| --- | --- | --- | --- | --- |
| `{$n :number}` | `1.0` | `1` | i=1, v=0 | `one` |
| `{$n :number minimumFractionDigits=1}` | `1` | `1.0` | i=1, v=1 | `other` |
| `{$n :number maximumFractionDigits=0}` | `1.4` | `1` | i=1, v=0 | `one` |
| `{$n :number style=percent}` | `0.01` | `1%` | i=1, v=0 | `one` |
| `{$n :number style=percent}` | `1` | `100%` | i=100, v=0 | `other` |

In French (`one` is `i = 0,1`), `1` with `minimumFractionDigits=1` still selects
`one`, and `1.5` with `maximumFractionDigits=0` displays `2` and selects `other`.
In Czech, `2` selects `few` but `2.0` (`minimumFractionDigits=1`) selects `many`.

Exact numeric keys compare the canonical value of the same visible decimal. MF2
leaves the exact-match serialization implementation-defined once fraction digit
options are set; Runic chooses the visible decimal so a key always agrees with
the displayed number and with the category on that selector. Thus `1.4` with
`maximumFractionDigits=0` matches key `1`, and a percent selector whose value is
`1` matches key `100`, as in the MF2 `:percent` example. Padding does not
distinguish keys: `1` with `minimumFractionDigits=2` displays `1.00` and matches
key `1`, because the duplicate-key rule above already treats `1`, `1.0`, and
`|1e0|` as the same number. A key whose value cannot be displayed, such as
`0.5` for `maximumFractionDigits=0`, never matches. The [selection
vectors](ramf2-execution-v2.json) record the cross-backend expectations.

## Portable exact decimal domain

Source decimal tokens use `-?(0|[1-9][0-9]*)(.[0-9]+)?([eE][+-]?[0-9]+)?`
(the dot is literal). The maximum token length is 4096 and an explicit exponent
must fit a signed 32-bit integer. There is no leading plus, NaN or infinity.

Interpret the digits and exponent exactly. Remove leading coefficient zeros,
remove trailing coefficient zeros while adjusting scale, then expand a negative
scale with trailing zeros. The absolute coefficient must be at most
`79228162514264337593543950335` and the resulting scale must be 0..28. This is
the exact 96-bit decimal coefficient domain, not an approximation to binary64.

Canonical serialization uses plain decimal notation, no exponent, no leading
plus, no redundant leading/trailing zeros, and a leading zero before a decimal
point. All signed zero spellings canonicalize to `0`, after validating the token
and exponent. For example, `1e+2` becomes `100`, `1.2300e-2` becomes `0.0123`, and
`-0.000` becomes `0`.

Overflow, nonzero underflow and excess precision are errors; there is no rounding
while reading literals, annotations or exact keys. `1e29`, `1e-29`, and a
coefficient one larger than the maximum are rejected. Runtime internal decimal
carriers and pack readers must preserve the same exact value; converting a
canonical string through a binary float is not a valid exact-key comparison.

## Serialized boundary and activated implementation

[message-ast-v5.schema.json](schemas/message-ast-v5.schema.json) defines normalized
messages. [locale-artifact-v5.schema.json](schemas/locale-artifact-v5.schema.json)
defines the separate v5 envelope: each message has `contentLocale` and `ast`.
The envelope owns the unchanged v1 markup-contract serialization directly.
Schema validation does not replace semantic validation of reference binding,
derived `valueType` consistency,
option constraints, numeric canonical fields, NFC duplicates, key counts,
fallback coverage, or caller and markup contracts.

The compiler's internal `Ramf2SemanticCompilerV5.Compile` reads the existing
lossless syntax, validates data-model/profile constraints and returns the v5 IR.
`Ramf2MessageJsonV5.Serialize` emits only the normalized AST for that IR. The
selection helper accepts already resolved selector values (the visible decimal for
numeric selectors) and an externally computed pinned CLDR category; it does not
execute declarations or format text.
Limits are 32 caller inputs (or a lower configured limit), 256 declarations,
16 selectors, 256 variants, and 4096 nodes per pattern, plus existing source limits.

The typed evaluator, exact decimal/CLDR behavior, v5 project and markup linker,
caller fingerprint, C# and ESM generators, strict pack validation, and explicit
version dispatch are implemented together. V5 data never passes through an
older AST adapter.

### Additive .NET runtime boundary

The .NET runtime now provides immutable `CompiledRamf2Value`, `Option`,
`Annotation`, `Expression`, `Input`, `Declaration`, `Selector`, `Key`, `Node`,
`Variant`, and `Message` types (each name uses the `CompiledRamf2` prefix).
`CompiledTextMessage.FromRamf2(CompiledRamf2Message)` explicitly dispatches existing snapshot
formatting to that evaluator. Caller
contracts match NFC input name and underlying `TextArgumentType`, independently
of display formats. `TextArgument.CreateRamf2(name, carrier)` and
`CompiledTranslationDefinition.FromRamf2Inputs` provide explicit NFC-name entry
points while legacy constructors retain their ASCII placeholder rules.

The evaluator resolves ordered declarations, inherits or replaces formatter
metadata, validates dynamic options, and ranks exact decimal and pinned CLDR
matches. Declarations cannot bind a variable referenced anywhere in a previous
declaration, whether as an operand or a dynamic option. The runtime rejects such
externally constructed models as duplicate declarations; it does not hoist input
formatters or selection metadata. Input-before-local ordering remains valid.
An explicit input formatter establishes its caller carrier exactly: `:number`
and `:rax:relative-time` declare decimal inputs. Int64 widening into a decimal
formatter is valid only for subsequent local or pattern expressions.
Invalid resolved options raise `TranslationFormatException`; they do
not clamp or fall back. Constructors reject malformed normalized models with
argument exceptions. Authored numeric spelling and canonical fields are checked
exactly before parsing into decimal; no binary floating point is involved.
Number display and numeric selection use the same halfExpand visible decimal and
the finite precision table. Pinned CLDR data controls number symbols and digits;
platform globalization controls date and time patterns and names. Integer output, ungrouped
(`useGrouping=never`) included, uses the pinned number formats, matching the exact formatter capability;
the grouping threshold is pinned (see [Digit grouping](#digit-grouping)).
V5 uses the closed formatter table directly; a snapshot's optional legacy
`ITextValueFormatter` does not override v5 function semantics.

Annotations remain ordered and inert on expressions and every markup event in
the runtime model. `LocalizedTextContentNode.Annotations` also carries expression
and markup annotations, including closing-event annotations, separately from
renderer `Attributes`. Declaration annotations stay on their declarations; an
alias does not merge them into a use-site expression. Valueless, empty-string and
number-literal annotations retain their distinct representations. Existing
renderers ignore the new annotation collection. Runtime markup constructors
require balanced events and bound option references but assume project contract
linking has already resolved element identities and validated markup option and
slot schemas. The [v5 project linker](ramf2-project-v5.md) performs that
validation without converting v5 messages through the v4 model.

The ESM `ramf2RuntimeAbiVersion` is **3** (the .NET runtime's is **5**, below); legacy `RuntimeAbiVersion = 1` and
`MessageGrammarVersion = 2` remain unchanged. Generated v5 consumers must embed
the literal requirement **3**, then call `EnsureRamf2RuntimeAbi(3)` or
`SupportsRamf2RuntimeAbi(3)`. These methods execute against the loaded runtime
and accept requirement 3. ABI 3 is ABI 2 plus markup contract v2: every
exported contract carries `placement` and `children`, and markup options may use
the bounded `integer` type. Runtimes of Runic Translations 0.15 and later accept
markup contract versions 2 and 3 ([version 3](#markup-contract-version-3)) and
earlier runtimes exactly version 2; an artifact or pack with another markup
contract version is rejected as `RAXTR0023/markup-contract-version-mismatch` and
must be rebuilt. A generated constant that aliases the runtime's
constant is not a compatibility check. Missing or unknown ABI markers are
rejected.

RAMF2 ABI **4** (Runic Translations 0.14) changes only how generated C# stores a
catalog, not what it means. It embeds a locale as raw DEFLATE data (RFC 1951) of
the same UTF-8 JSON, with its inflated length, read by
`GeneratedCatalogSupport.ReadDeflatedValues(data, length)` on the locale's first
use. It describes the messages in one UTF-8 message table instead of code per
message: one line per message in ID order, the key followed by ` name:type` for
each caller input in ordinal order (`type` being the RAMF2 carrier name, such as
`string` or `int64`), each line ending in `\n`; the canonical messages come
first, then the permitted locale extras. `GeneratedCatalogSupport.ReadDefinitions`
reads the definitions from it, `CreateKeys` the keys of the canonical messages on
their first use, and `CreatePackContract` a locale's external-pack contract (the
canonical messages and the extras the locale defines, by ID). The accessors share
one formatting body per result kind and create their arguments with the typed
`GeneratedCatalogSupport.CreateArgument(name, value)` overloads, which equal
`CreateArgument(name, new TextArgument("_", value))`. `XCatalog.Ramf2MarkupContract`
returns the same JSON as before, inflated with
`GeneratedCatalogSupport.ReadDeflatedText(data, length)` from DEFLATE data
instead of a string literal. The runtime's `Ramf2RuntimeAbiVersion` is **4** and its
`MinimumRamf2RuntimeAbiVersion` stays **3**, so it runs both. ESM output,
external packs and the caller contract keep ABI 3.

RAMF2 ABI **5** (Runic Translations 0.15) again changes only how generated C#
stores a catalog. It embeds each locale in the
[binary encoding](#generated-locale-data-binary-encoding) below as raw DEFLATE
data with its inflated length, read by
`GeneratedCatalogSupport.ReadDeflatedBinaryValues(data, length)` (or
`(data, length, formats)`) on the locale's first use, and the message table as
raw DEFLATE data, inflated once with `GeneratedCatalogSupport.InflateData(data,
length)` when the catalog or its keys first read it. Both inflate into an array
of exactly the declared length, which must be at most 1,032 times the DEFLATE
data (RFC 1951's largest expansion) and at most 64 MiB. The runtime checks the
whole locale when it reads it and builds each message's model on its first
format; a message that is never formatted keeps only its bytes. The runtime's
`Ramf2RuntimeAbiVersion` is **5** and its `MinimumRamf2RuntimeAbiVersion` stays
**3**, so it runs ABI 3, 4 and 5 code. The source generator emits the newest of
ABI 5, 4 and 3 that the referenced runtime runs: ABI 4 for a 0.14 runtime and
ABI 3, with the JSON as is, before 0.14. ESM output, external packs and the
caller contract keep ABI 3.

### Markup contract version 3

Markup contract version 3 (Runic Translations 0.15, D077.16) is version 2
without the message entries of the default shape, with the catalog's locales
instead: `{"version": 3, "contracts": {...}, "locales": [...], "messages":
{...}}`. A message entry has the default shape when it is exactly

```json
{"slots": {}, "structured": false, "contentLocales": {"<each locale>": "<the same locale>"}, "content": "inline", "skeletons": []}
```

with every one of the catalog's locales, and only those, as its own content
locale. `locales` lists the catalog's locales once, as canonical tags in ordinal
order. `contracts` and the listed entries are as in version 2, member for
member. A message of the catalog that the contract does not list has the default
entry; a contract that lists an entry of the default shape is malformed, so each
contract has one form. Version 2 has no `locales`.

- The compiler writes version 3 into generated C# of RAMF2 ABI 5, ESM output
  (`dynamic.js` `ramf2Contract`) and the locale artifacts and packs it writes for
  the current release, and the same bytes for all of them. Generated C# for an
  earlier runtime (RAMF2 ABI 3 and 4) keeps version 2, which those runtimes
  require; so does the caller contract the fingerprint covers. A pack written for
  an earlier release (`pack --contract`) carries that release's contract as it is.
- Runtimes compare contracts as one contract, not as text: two contracts are the
  same when they are equal, or equal once each version 3 contract is written as
  version 2 with the default entry of each of the catalog's messages it does not
  list (the message keys of the exact pack contract in .NET, of `messageContracts`
  in ESM), in ordinal key order and the member order above. A catalog with a
  version 3 contract therefore loads the version 2 packs written for its release
  and the other way round, as exact packs and overlays.
- A pack's contract is untrusted, so runtimes compare it entry by entry and never
  write out its version 2 form, whose size is the catalog's messages times the
  contract's locales: they write a version 3 contract's default entry once, and
  compare each key's listed or default entry in turn. A version 3 contract whose
  `locales` are not canonical tags in strictly ordinal order is not the same as
  any other contract. Two version 3 contracts are the same only when they list
  the same locales; runtimes compare the counts before they read the tags, so a
  pack's `locales` are bounded by the catalog's. A pack whose contract is not the
  same is refused (`ArgumentContractMismatch`, `RAXTR0023/argument-contract-mismatch`),
  and any other failure while reading a pack is a typed pack failure as well.
- `specs/translations/corpus/ramf2-markup-contract-v3.json` is the shared oracle:
  each v2 compacts to its v3 exactly, and both runtimes give each comparison its
  verdict.

### Generated locale data, binary encoding

The inflated data of one locale (RAMF2 ABI 5). It describes the same values as
the JSON of ABI 4, `[[id, {"contentLocale", "ast"}], ...]`, and a reader builds
the same model from it. It is embedded, compiler-written data, but readers fail
closed: anything below that does not hold is `TranslationPackException` with
reason `Malformed`, and no reader allocates an array with more elements than
there are bytes left in the data.

- `u8` is one byte; `varint` an unsigned LEB128 integer of at most 5 bytes whose
  value is at most 2³¹ − 1 (a fifth byte above `0x07` is malformed); `str` a
  `varint` index into the string pool, below its count.
- `count(n, m)` is a `varint` list length of at most `n`, where the bytes left
  after it hold at least `m` bytes per element.

```text
locale       = version:u8(1) pool default:str messages:count(∞, 2) message* end-of-data
pool         = count(∞, 1) ( length:varint utf8:byte[length] )*   ; strict UTF-8, each string once
message      = idDelta:varint flags:u8 [locale:str] ( text:str | body )
               ; id = previous id + 1 + idDelta, previous starting at -1, at most 2³¹ − 1
               ; flags bit 0 PLAIN: the message is one variant without keys whose one node is text:str,
               ;   without inputs, declarations or selectors; bit 1 LOCALE: locale:str is its contentLocale,
               ;   otherwise the contentLocale is default; bits 2 to 7 are 0
body         = inputs declarations selectors variants
inputs       = count(32, 2)  ( name:str type )*
declarations = count(256, 3) ( kind:u8 name:str expression )*      ; kind 0 "input", 1 "local"
selectors    = count(16, 4)  ( value type function:u8 )*           ; function 0 "exact", 1 "plural", 2 "ordinal"
variants     = count(256, 2) ( keys nodes )*                        ; at least one variant
keys         = count(16, 1)  key*
key          = 0                                                    ; wildcard
             | 1 value:str                                          ; literal
             | 2 value:str canonical:str                            ; literal with its canonical form
nodes        = count(4096, 2) node*
node         = 0 text:str
             | 1 expression
             | (2 | 3 | 4) name:str options annotations             ; markup "open", "close", "standalone"
expression   = operand:value valueType:type function:varint options annotations
               ; function 0 is none, otherwise the pool index + 1
options      = count(256, 3) ( name:str value )*
annotations  = count(256, 2) ( name:str present:u8 [value] )*       ; present 0 or 1; the value is a literal
value        = 0 name:str                                           ; "input"
             | 1 name:str                                           ; "local"
             | 2 text:str                                           ; "string-literal"
             | 3 text:str canonical:str                             ; "number-literal"
type         = u8: 0 string, 1 int64, 2 decimal, 3 boolean, 4 date, 5 time, 6 datetime, 7 guid, 8 list
```

- A message's caller inputs are its contract's, as in the JSON. A PLAIN message
  has none.
- As the JSON reader does, a reader limits the open markup events of a variant
  to a depth of 16 and the UTF-8 bytes of a variant's text nodes to 65,536 (a
  PLAIN message's text included), and a text to 65,536 UTF-16 code units.
- The compiler writes the pool in descending order of use, then in ordinal
  order, and `default` is the content locale most messages have (the ordinally
  first of equally frequent ones), so the encoding of a locale depends only on
  its values. Readers do not rely on that order.
- Example: one plain message `0` with the text `hello` in a locale `en` is
  `01 02 02 65 6E 05 68 65 6C 6C 6F 00 01 00 01 01`.

The source generator, CLI, MSBuild integration, and Vite plugin emit the v5
contract for .NET/C# and ESM, including strict v5 pack readers and web manifest
v3. C++ and standalone TypeScript/template contracts remain unsupported and are
refused rather than emitted under a different contract.

The [golden corpus](corpus/semantic-v5/README.md) is a schema/semantic fixture, not
an activated locale pack. Test-only JsonSchema.Net validation uses Draft 2020-12
and locally registered schema references to check emitted ASTs, complete
envelopes and malformed mutations. Focused verification runs with:

```sh
dotnet run --project tests/dotnet/RunicArtifex.Translations.Compiler.Tests -- --treenode-filter "/*/*/*/*[Category=ramf2-semantic-v5]"
```
