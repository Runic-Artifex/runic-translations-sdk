# RAMF2 semantic v5 contract

The supported `ramf2-execution-v2` contract has a typed compiler model,
resolved-locale artifact writer, strict .NET external-pack loading, and published
v5 message/artifact schemas. It is used for typed C#/.NET and ESM output without
a project selector. C++ and standalone TypeScript/template contracts remain
unsupported and are refused deterministically.
An empty project is valid as an authoring scaffold; generation and verification
require at least one canonical key in the effective default locale.

The new model preserves input/local references, formatted literal operands,
formatter metadata through local chains, ordered typed options, and inert
annotations. Expressions carry an underlying `valueType` independently of their
formatter: an int64 input formatted by `:number` remains int64 and can later use
`:integer`. Type inference follows aliases back to unannotated or implicit inputs;
explicitly annotated caller types remain fixed. UUID literal binding requires
exactly 36 UUID D-format characters without padding.

Declarations cannot bind a variable already mentioned in an earlier declaration,
including operands and dynamic options. For example, `.local $a = {$n}` followed
by `.input {$n :number}` is a Duplicate Declaration (`RAXTR0067` at the later `$n`),
not a forward input reference. Put the input first or leave it implicit where
the profile permits. Local forward references and cycles remain invalid.
An input's own operand is allowed, but its function options cannot refer to
itself: `.input {$n :number maximumFractionDigits=$n}` is also `RAXTR0067`, at the
input binding's `$n`.

Variant keys distinguish bare wildcard `*` from literal `|*|`.
Selection compares per-selector ranks in order: numeric exact, plural/ordinal
category, then wildcard. String and boolean exact matches outrank wildcard.
Numeric exact keys and CLDR categories both use the visible decimal: the value
after percent scaling, halfExpand rounding to `maximumFractionDigits` and padding
to `minimumFractionDigits`, so `1` with `minimumFractionDigits=1` selects `other`
in English.
Unicode comparisons use NFC while keeping authored text.

Dynamic function options require declared inputs of the option's type (or typed
locals rooted in declared inputs). Their types participate in caller contracts.
The finite option table defines enums, precision limits, defaults and errors.
Invalid values are rejected without clamping. Decimal canonicalization preserves
exact values, including exponent notation and negative zero, within a bounded
96-bit coefficient / 0..28 scale domain.

The normative [execution specification](../../../specs/translations/ramf2-execution-v2.md)
and [machine-readable option table](../../../specs/translations/ramf2-execution-v2.json)
describe these rules and the integration boundary. Public schema mirrors are
[message AST v5](https://runic-artifex.eu/schemas/translations/message-ast-v5.schema.json) and
[locale artifact v5](https://runic-artifex.eu/schemas/translations/locale-artifact-v5.schema.json).
The CLI `schema` command also exports both v5 schemas for offline validation;
schema distribution alone does not change a project's source representation.
Resource syntax remains version 1. The exported markup contract is version 2:
every contract carries `placement` and `children`, and options may use the
bounded `integer` type. Since 0.15 generated output and packs carry version 3,
which leaves out the entries of the default shape
([markup contract version 3](../../../specs/translations/ramf2-execution-v2.md#markup-contract-version-3)),
and runtimes accept both. Packs with another markup contract version are rejected
as `RAXTR0023/markup-contract-version-mismatch` and must be rebuilt.

The v5 pack path is explicitly dispatched by artifact version, grammar and
`ramf2-execution-v2` profile. It validates bounded strict JSON/UTF-8, the caller
contract, declaration graph, exact decimals, selectors and fallback vectors,
effective content locales, and linked markup/slot obligations before composing
through the existing immutable snapshot path. The caller supplies integrity
verification when authenticity is required; a matching fingerprint proves
compatibility, not provenance. Artifact, grammar, profile, and ABI mismatches
are rejected before an artifact can activate.

The CLI, source generator/MSBuild integration, and Vite plugin use the v5
C#/ESM backends. Generated C# adds a readable surface beside the encoded members
([readable C# name policy 1](../../../specs/translations/ramf2-project-v5.md#readable-c-name-policy-version-1));
its slot types map `rax:link`, `rax:action` and `rax:icon` slots to
`InlineLinkBinding`, `InlineActionBinding` and `InlineIconBinding` (see the
[RAMF2 guide](ramf2.md)). Checkout verification includes an
isolated package-only C# and ESM consumer, strict external-pack composition, and
NativeAOT execution from the packed build/runtime graph. Cross-backend corpus
checks cover the maintained execution-v2 contract. These checks do not claim
evidence from a published 0.4.0 release; they consume local package candidates.

The first-party Translations Editor is not a second compiler or renderer.
Internally it projects typed results into the closed text-interchange shape;
AST 5 preview is rendered through the verified .NET artifact/pack path and
returned to the browser as validated inert semantic runs. The browser neither
executes application bindings nor approximates AST 5.
