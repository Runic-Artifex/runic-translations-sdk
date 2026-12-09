# RunicArtifex.Translations.Tooling

`RunicArtifex.Translations.Tooling` is the MF2 authoring facade. It owns compiler
invocation and interchange, and bundles the
authoring assembly `RunicArtifex.Translations.Authoring` for MF2 project scaffolding.
The compiler and authoring assemblies ship inside this package; it
intentionally does not reference the runtime or Runic Artifex Command Line.

The public API is the compiler (`TranslationCompiler`, `TranslationSource`,
`TranslationCompilerOptions`, `TranslationDiagnostic` and the compilation
result), XLIFF interchange with its review sidecar (`TranslationInterchange`),
artifact inspection (`ArtifactInspector`) and project scaffolding
(`TranslationProjectScaffolder`, `TranslationProjectWriter`). The command
plumbing of `rax-translations`, the workspace transactions, the MF2 syntax
tree and the language service are internal: they serve the tool and the
Translations Editor, which are built from the same release.

`TranslationInterchange.ExportXliff21` and `ImportXliff21` implement a closed,
deterministic XLIFF 2.1 profile (`rax.xliff21.closed-text`, version 3) for one
successfully compiled catalog. Export writes one document per non-default
locale. Plain messages, text with placeholders, are exchanged losslessly: each
placeholder is a `<ph>` whose `equiv` is its exact MF2 expression, and import
checks it against the caller contract. A message's comment and `@param` lines
become a readable `<note category="description">` beside the machine notes.
A message with selectors (plurals, selects) or declarations is one unit holding
the raw MF2 message with its syntax protected: the declarations and `.match` are
one `<ph>`, each variant a `<pc>` whose `equivStart` is its keys (`one {{`), so a
translator edits only the variant texts and may add exact-number variants. A
missing translation for a locale with other plural categories is prefilled with
that locale's variants in state `initial` (for an `:integer` selector, only the
categories integers reach). Import refuses a target that changes the declarations
or `.match` (`XLIFF21-SELECTOR-CHANGED`), drops every variant code where the
locale needs variants (also `XLIFF21-SELECTOR-CHANGED`), adds a variant whose
`equivStart` is more than MF2 keys (`XLIFF21-VARIANT-KEY`; the composed message
must read back as the same header, keys and texts) or leaves a variant empty
(`XLIFF21-EMPTY-VARIANT`). A unit whose translation is unchanged keeps its
source bytes. Characters XML cannot hold travel as `<cp>`. Import checks the plural categories of the target
locale by its `validation.pluralCategories` policy (`XLIFF21-PLURAL-CATEGORIES`,
a notice under `warning`, a refusal under `error`). Messages with markup are
never silently flattened: export marks them `translate="no"` and records
deterministic loss events, and import skips them. Document messages are not
exchanged through XLIFF; translate them in the `.ramf2` sources or the editor.
This is not general XLIFF or MF2 conformance.

Import is tolerant of what TMS tools write and decides **per unit**:
`TranslationXliffImportResult.Units` says whether each unit was applied, skipped
(no target, state `initial`, an empty target without a translated state, a
structured message) or refused (an unknown placeholder or inline code, a target
`<ph>` that changes a placeholder's expression, invalid MF2), with a stable code
such as `XLIFF21-UNTRANSLATED`; `Messages` holds the applied ones, and every one
of them compiles against its source. A target `<ph>` may only use the
expressions of the source (and, with the live compilation, of the current
translation), compared in canonical form; another function or option, or a
literal in place of a variable, is `XLIFF21-PLACEHOLDER-CHANGED`. A target that
is a copy of the source, with no segment state and no Runic Artifex review note, is
applied as needs-review (`XLIFF21-TARGET-COPIES-SOURCE`). Foreign notes, unknown
attributes, module metadata, `<mrk>` annotations, groups and resegmented units
are accepted, and what is dropped is reported in `Report`. A document nested
deeper than 64 elements is refused as a whole (`XLIFF21-LIMIT`). Import reads
XLIFF 2.0 and 2.1 and profile 2 files.
The overload with the live `Ramf2ProjectCompilation` also checks the catalog and
locales, uses the current caller contract, and applies a unit whose source
changed since export as needs-review, or refuses it
(`TranslationXliffImportOptions.SourceChangePolicy`).

Review state maps to XLIFF as `draft` → `initial`, `translated` → `translated`,
`needs-review` → `translated` with `subState="rax:needs-review"`, and
`approved` → `final`; on import a segment state is authoritative when no
matching Runic Artifex review note is present, and `reviewed` reads as approved. The
compact `rax.translations.interchange-review/2` JSON (`ExportReviewJson`,
`ImportReviewJson`, which also reads `/1`) is the Git-friendly authoritative
form. Each entry records a per-unit source fingerprint
(`ComputeSourceFingerprints`: the key, the source text in canonical MF2 form and
the caller contract), so an edit to one message never invalidates the review of
another, and spacing inside expressions, literal quoting or option order do not
invalidate it either. Export writes
an approval whose fingerprint no longer matches as needs-review and reports
`REVIEW-STALE`.

`rax-translations xliff export`, `xliff import` and `review mark` in
[RunicArtifex.Translations.Tool](https://github.com/Runic-Artifex/translations/blob/main/tools/RunicArtifex.Translations.Tool/README.md)
use this API and write imports into `.ramf2` and `.mf2` sources as the editor does.

Compile with `TranslationCompiler.CompileProject` (or the explicit
`CompileMf2Project` entry point) and pass its `Ramf2ProjectCompilation` result
directly to `TranslationInterchange.ExportXliff21`. The first-party editor uses
the same typed boundary and never fabricates a retired catalog carrier. Review
stamps use per-unit source fingerprints, while workspace source freshness remains
a separate conflict check.

```csharp
using RunicArtifex.Translations.Compiler;
using RunicArtifex.Translations.Tooling;

Ramf2ProjectCompilation compilation =
    TranslationCompiler.CompileProject(projectSource, messageSources);
if (!compilation.Success)
{
    // Inspect compilation.Diagnostics.
}
else
{
    TranslationXliffExportResult xliff =
        TranslationInterchange.ExportXliff21(compilation);
}
```

`TranslationCompiler` is bundled in this package's
`RunicArtifex.Translations.Compiler.dll`; no separate compiler package is required.

The package carries the schemas needed for the generated v5 runtime artifacts.

The compiler and authoring assemblies are implementation parts of this package,
not separately versioned products.

## RAMF2

Use `RunicArtifex.Translations.Build` or `RunicArtifex.Translations.Tool` for project
emission. The package includes the v5 artifact schema. See
the [RAMF2 guide](https://github.com/Runic-Artifex/translations/blob/main/docs/guides/translations/ramf2.md) for the supported
subset, the closed plain-text interchange boundary, and frozen exclusions.
