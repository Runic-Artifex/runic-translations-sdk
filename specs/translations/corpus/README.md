# Runic Translations conformance corpora

The current release contract is exercised by sixteen complementary fixtures:

- [`ramf2-v1/index.json`](ramf2-v1/index.json) is the cross-backend release oracle
  for resource syntax `ramf2-v1` executed as `ramf2-execution-v2`, grammar/AST and
  artifact 5, runtime ABI 3, ESM ABI 4, and generated-name mapping 1;
- [`ramf2-document-v1`](ramf2-document-v1/README.md) is the cross-backend oracle
  for document profile v1: block structure, skeletons, occurrences, plain-text
  projection and pack rejection;
- [`semantic-v5`](semantic-v5/README.md) isolates normalized AST and semantic
  validation cases;
- [`v5-project`](v5-project/README.md) isolates project linking, caller and
  freshness hashes, generated backends, and strict pack decoding;
- [`ramf2-list-conformance.json`](ramf2-list-conformance.json) is the
  cross-backend oracle for `:rax:list`: the 0.8 locale families and locales
  whose patterns differ in kind (`pt-PT`, scripts, `mi` text after `{1}`), each
  type and style, the Spanish `y`/`e` and `o`/`u` forms and the Hebrew `ו-`.
  Each case must format exactly as expected in a linked .NET message, a loaded
  .NET pack, generated ESM and a dynamically decoded ESM artifact. The
  expectations are `Intl.ListFormat`'s output;
- [`ramf2-relative-time-conformance.json`](ramf2-relative-time-conformance.json)
  is the cross-backend oracle for `:rax:relative-time`: CLDR plural
  categories, past and future, `numeric=auto` texts and localized digits. The
  expectations are `Intl.RelativeTimeFormat`'s output; .NET and the ESM
  runtime must format each case exactly;
- [`locale-negotiation.json`](locale-negotiation.json) is the cross-backend
  oracle for locale negotiation with CLDR likely subtags and parent locales:
  .NET `LocaleNegotiation.Negotiate` and the ESM `negotiateLocale` must choose
  the expected declared locale for each preference list. The .NET runner
  (`CldrLocaleConformanceTests`) also compares both runtimes' lists, relative
  times, plural categories and negotiation for every CLDR locale, and their
  canonicalization and negotiation of non-canonical inputs (case, `_`, POSIX
  code sets, extensions, grandfathered and malformed tags) and of 1,500
  generated two- to four-entry preference lists;
- [`ramf2-grouping-conformance.json`](ramf2-grouping-conformance.json) is the
  cross-backend oracle for `useGrouping` on `:integer` and `:number`: the
  `auto` default in every supported locale family, each value in `en`, `de`,
  `es` and `it`, dynamic and inherited options. The expectations are
  `Intl.NumberFormat`'s output for the same option and must format exactly in
  the same four routes as the list corpus;
- [`ramf2-date-percent-conformance.json`](ramf2-date-percent-conformance.json) is
  the cross-backend oracle for [localized formatting](../ramf2-execution-v2.md#localized-formatting):
  every supported locale family's `:date`, `:time` and `:datetime` styles and
  percentages, IANA time zones, and the formatting locale of a requested tag
  (`requested`, default `locale`) over the case's content `locale`, including the
  implied-script cases (`sr-Latn` over `sr`, `zh-TW` over `zh`, `zh-CN` over
  `zh-Hant` and back, `de-Latn-CH` over `de`), dropped extensions and the kept
  `-u-nu-latn`, the Arabic and Thai date rules, native digits (CLDR's default
  numbering system in `bn fa mr my ne ps ar-EG`, Latin in `ar`) in numbers,
  percentages, dates, times and relative time, format-context weekdays (`lv mn
  km tk yo`), `zh-Hant`'s flexible day periods, and pinned percent patterns
  (`oc`, `fa`). The expectations are plain `Intl`
  output under the documented rules and must format in the same four routes as
  the list corpus. The only tolerance is for punctuation that platform ICU
  versions write differently: U+0020, U+00A0 and U+202F count as the same space,
  and U+0027 and U+2019 as the same apostrophe (the `de-CH` group separator, `'`
  in ICU 78 and `’` in older builds). A case may also list `alternates`, the
  exact output of a platform ICU whose locale data differs, with a `note` naming
  that platform (Apple's ICU writes `2026年11月4日 水曜日` for the Japanese full
  date; ICU 72 to 77, which CI's Linux libicu74 and Windows load, write `sv-AX`'s
  medium date as `4 nov. 2026`, and ICU 72 to 75 `yo`'s full date with the
  month `Èrèl`); each
  route must produce the expected string or one of them. Every other case is
  strict on every platform: the expectations of the other cases were checked
  with .NET on ICU 72, 74, 76 and 78. CI runs it on Linux, Windows and macOS, with
  the ESM half in Bun and Node;
- [`localized-format-divergences.json`](localized-format-divergences.json) lists
  the localized dates and times that .NET and ESM write differently for a CLDR
  locale both runtimes' ICU covers, with the reason (`shn-TH`'s Buddhist era name,
  `haw`'s Roman month numerals). `LocalizedFormatComparisonTests` formats numbers,
  percentages, dates and times in both runtimes for every CLDR locale (and with
  `-u-nu-latn` where the default digits are not Latin): numbers must agree
  exactly, and with `Intl.NumberFormat` where the engine carries CLDR 48; dates
  and times are compared where .NET and the engine load the same ICU version,
  and every difference beyond the tolerance above must be listed here. A listed
  entry that no longer occurs fails too. `--test-parameter
  comparison-report=<file>` writes every difference;
- [`localized-format-engine-coverage.json`](localized-format-engine-coverage.json)
  lists, per JavaScript engine and ICU version, the CLDR locales whose dates the
  comparison cannot compare because the engine's `Intl` has no data for them
  (ESM then uses the nearest CLDR parent it has, .NET its ICU's fallback). The
  comparison writes it with `--test-parameter update-engine-coverage=true` and
  fails when Node, or Bun on Linux, covers a different set under the recorded
  ICU version;
- [`ramf2-currency-unit-conformance.json`](ramf2-currency-unit-conformance.json)
  is the cross-backend oracle for `:currency`, `:unit` and `:number
  rax:notation=compact` (D055.4): 3,794 cases over 41 requested locales
  (regional ones such as `de-CH` and `en-IN`, native digits in `ar-EG`, `bn`,
  `fa`, `my` and `mr`, right-to-left `ar`, `fa`, `he` and `ur`, and rich plurals
  in `ru`, `pl`, `cs`, `ga` and `cy`), with every currency display, accounting,
  fraction digits, run-time codes from `formats`, every unit width, CLDR and
  composed `-per-` units, compact patterns around each magnitude, selection on
  a compact number, compact fraction digits and `fractionDigits=auto`. Expected
  values are `Intl.NumberFormat` output on ICU 78 except where a `note` records
  ICU departing from CLDR; all four routes must match exactly, with isolation off
  (the bidi corpus covers it);
- [`ramf2-format-data-invalid.json`](ramf2-format-data-invalid.json) holds
  [pack recipes](#pack-recipes) that craft the `formatData` of a compiled locale
  artifact (`packBase`) so that both runtimes reject it as `RAXTR0023/malformed`
  in exact packs and overlays (`Ramf2FormatDataValidationTests`, the
  [embedded format data rules](../ramf2-execution-v2.md#embedded-format-data));
- [`currency-unit-divergences.json`](currency-unit-divergences.json) lists, by
  locale and kind, where `CurrencyUnitComparisonTests` (every CLDR locale, .NET
  and ESM agreeing exactly) differs from `Intl.NumberFormat` on ICU 78, with the
  reason; the test fails when a listed difference no longer occurs;
- [`ramf2-bidi-conformance.json`](ramf2-bidi-conformance.json) is the cross-backend
  oracle for [placeholder isolation](../ramf2-execution-v2.md#bidirectional-text):
  MF2's default bidi strategy in left-to-right (`en`) and right-to-left (`ar`,
  `he`) messages, with the catalog's `bidiIsolation` on, off and default (decided
  per call, including a right-to-left request on a left-to-right catalog through
  `requestedLocale`), every `u:dir` value, lists with isolated items, relative
  time, percentages, right-to-left dates, negative numbers in native digits
  (`ar-EG`'s ALM and `fa`'s LRM before the minus sign, inside the isolate),
  literals, local aliases and explicit functions. Expectations use `\u2066`
  to `\u2069` escapes and must format exactly in the same four routes as the list
  corpus;
- [`transport-v2-persisted-references.json`](transport-v2-persisted-references.json)
  is the cross-backend oracle for [persisted text references](../transport-v2.md):
  references written against the `writer` catalog are resolved by the changed
  `reader` catalog, with the expected outcome, text and diagnostics. `$writer` and
  `$reader` stand for the two catalogs' contract fingerprints. The .NET
  `TranslationReferenceResolver` and the generated ESM `resolveTextReference`
  must agree with every case, and every `rejected` reference must fail to read.
  `written` references must be written byte for byte as `expected` by .NET and
  by `JSON.stringify` of the ESM `createTextReference` result. `fingerprints`
  records the values of `$writer` and `$reader`. A case's wire text is its
  `json` member as written (duplicate members, a `2.0` version), or else its
  `reference` with the [macros](#macros) expanded, written as compact JSON in
  member order, with each `"$writer"` and `"$reader"` string replaced by the
  fingerprint. The macros spell the large limit cases.

[`compiled`](#compiled-artifacts) holds the locale artifacts the compiler
produces for these corpora, so that a runtime without the C# compiler can run
them.

[`xliff-v3`](xliff-v3/README.md) holds XLIFF profile v3 interchange cases: modeled TMS
files, partial and stale files, placeholders, nested groups and the expected `.ramf2` sources after
`xliff import`.

The name `ramf2-v1` denotes the resource-file syntax. It does not select a retired
runtime, artifact, or emitter. Current runners compile every fixture through the
typed v5 project model.

## Compiled artifacts

The corpora above give sources and messages; only the C# compiler turns them into
locale artifact v5. [`compiled/`](compiled/index.json) commits what it produces,
so that a runtime with only a pack reader (Rust, C++) runs the same cases. Each
entry of `compiled/index.json` is one group:

- `id`, such as `ramf2-v1/de` or `list/en`, and `corpus`, the corpus file the
  group serves, relative to this directory;
- `artifact`, the exact bytes of the locale artifact (an exact pack), and its
  `sha256`;
- `contract`, the pack contract the artifact is read against, as a project's
  generated code holds it: `catalog`, `locale`, `contractFingerprint`,
  `bidiIsolation` (`default`, `on` or `off`), the project's `locales` with their
  `fallback`, the `messages` with their `id`, `key`, `canonical` flag and typed
  `inputs`, and `markupContract`, the project's markup contract JSON;
- `cases`, for a message corpus, the key of each case id in the artifact.

The message corpora (list, grouping, date and percent, bidi, currency and unit)
compile one project per locale (bidi: per locale and `bidiIsolation`), with the
locale as base locale, the corpus's `formats` for currency and unit, isolation
`off` except in the bidi corpus, and the cases as `vector0`, `vector1`, … in
corpus order. `ramf2-v1`, `ramf2-document-v1` and `v5-project` compile their own
project, the transport corpus its `writer` and `reader` catalogs, and
`format-data-invalid` the English catalog that `ramf2-format-data-invalid.json`
describes. The relative-time, plural and negotiation corpora need no compiled
message.

The files are generated. `bun eng/generate-corpus.mjs` rewrites the directory,
and `--check` fails when a file is stale; the Compiler test suite runs the same
check (`CompiledCorpusTests`), so CI fails on a stale directory. Regenerate and
commit it with any change to the compiler output or to a corpus source. The
.NET runners read these files for their pack routes and compile the projects
only for the linked and generated routes.

## Pack recipes

A rejection case (`invalidPacks` in `ramf2-v1` and `ramf2-document-v1`,
`validPacks`, the cases of `ramf2-format-data-invalid.json`) builds its pack from
the compiled artifact that the file's `packBase` names, with one of:

- `patch`, an [RFC 6902](https://www.rfc-editor.org/rfc/rfc6902) JSON Patch
  applied to the parsed artifact. Its `value`s may use the [macros](#macros).
  The result is written as compact JSON in member order: `add` on an existing
  member keeps its place, a new member goes last. Its `test` operations pin the
  target of a case (the first wildcard key, the `ref` option of a link), so a
  changed artifact fails the recipe instead of mutating something else;
- `textEdit`, `{"find": f, "replace": r}`, which replaces the first occurrence
  of `f` in the artifact's text, for a pack that is no JSON value with unique
  members (a duplicate member).

The reader under test then gets the resulting bytes and the group's contract. Recipes replaced the
mutations named after C# test code in `corpusVersion` 2 of these three files.

## Macros

A corpus value may spell a large value as a macro, expanded before use:

- `{"$text": c, "length": n}` is a string of `n` copies of `c`;
- `{"$items": v, "count": n}` is an array of `n` copies of `v`;
- `{"$arguments": v, "count": n, "prefix": p}` is an object with the members
  `p0` to `p(n-1)`, each a copy of `v`.

Macros expand recursively in transport `reference`s and in patch values. No
corpus value uses the member names `$text`, `$items` or `$arguments` otherwise.

## Case ids

Every case and every divergence entry has an `id`, unique within its file
(`locale-negotiation.json` names its groups), so that status files and reports
can key a case as `<file stem>/<id>`, such as
`ramf2-list-conformance/en-conjunction-long-two`. A change to an existing case's
content gets a new id.

## Published 0.3 historical fixture boundary

The root [`index.json`](index.json), `valid/`, `invalid/`, `shared/`, and `import/`
trees are frozen evidence for the published 0.3 JSON catalog/resource compiler.
They remain executable only where a test explicitly verifies that historical
release boundary. They are not current authoring examples, are not accepted by
the v5 project compiler, and must not be used to reintroduce an old reader or
writer into the current package graph.

The root index carries explicit `fixtureStatus` and `publishedReleaseBoundary`
metadata so tooling cannot mistake that evidence for the current release oracle.
Its paths are relative to this directory; its diagnostic locations are one-based,
start-inclusive, end-exclusive, and count UTF-16 code units.
