# RunicArtifex.Translations.Compiler

This bundled assembly compiles Runic Artifex RAMF2 projects for the shipping Tooling,
Build, and CLI products. It accepts UTF-8 sources, returns deterministic
diagnostics and v5 contract metadata, and supports direct `.mf2` and grouped
`.ramf2` inputs through one semantic execution model.

## Install

Install `RunicArtifex.Translations.Tooling` when hosting compilation directly. The compiler assembly ships inside that package and is not separately versioned.

## Compile a project

```csharp
using RunicArtifex.Translations.Compiler;

var project = new TranslationSource(
    "translations/rax.json",
    File.ReadAllBytes("translations/rax.json"));
var title = new TranslationSource(
    "translations/en.ramf2",
    File.ReadAllBytes("translations/en.ramf2"));

Ramf2ProjectCompilation result = TranslationCompiler.CompileProject(project, [title]);

foreach (TranslationDiagnostic diagnostic in result.Diagnostics)
{
    Console.Error.WriteLine($"{diagnostic.Location}: {diagnostic.Id}: {diagnostic.Message}");
}

if (!result.Success)
{
    Environment.ExitCode = 1;
}
else
{
    Console.WriteLine($"{result.CatalogId}: {result.CallerFingerprint}");
}
```

Grouped `.ramf2` inputs preserve explicit directory namespaces; direct `.mf2`
inputs use one message per locale/key path. The compiler infers the representation
and rejects mixed inputs.

Inputs are copied by `TranslationSource`; pass normalized logical paths when stable diagnostic locations and fingerprints matter. Use `TranslationCompilerOptions` and cancellation for untrusted or interactive inputs rather than increasing the built-in size, depth, locale, key, value, and placeholder limits without a resource budget.

## When to choose this package

Tool builders consume the compiler API through `RunicArtifex.Translations.Tooling`. Application projects usually need `RunicArtifex.Translations.Build` or `RunicArtifex.Translations.Tool` instead.

Compilation is deterministic for the same classified UTF-8 inputs and options. It does not read files, mutate a workspace, or provide a user interface. The authoring package adds supported discovery and mutation operations on top of this kernel.

The public result exposes deterministic catalog, locale, caller-contract, and
source-freshness metadata. `RunicArtifex.Translations.Tooling` accepts that same typed
result for XLIFF export; the normalized executable graph remains an internal
implementation detail. Shipping hosts use the typed `Ramf2ExecutionV2` project carrier. See the
[v5 project-linking contract](https://github.com/Runic-Artifex/translations/blob/main/specs/translations/ramf2-project-v5.md) for
cross-locale contracts, fingerprint/freshness separation and generated names.

## Compatibility and status

The containing Tooling package targets .NET 10. Before 1.0 a minor release may contain breaking changes, each listed with upgrade steps in the release notes (see [Versions before 1.0](https://github.com/Runic-Artifex/translations/blob/main/eng/release/README.md#versions-before-10)). Source schemas, normalized message grammar, artifact schemas, and ESM ABI are versioned separately from package SemVer.

- [Compiler API example](https://github.com/Runic-Artifex/translations/blob/main/tests/dotnet/RunicArtifex.Translations.Compiler.Tests/Ramf2ProjectV5Tests.cs)
- [RAMF2 project guide](https://github.com/Runic-Artifex/translations/blob/main/docs/guides/translations/ramf2.md)
- [ESM backend](https://github.com/Runic-Artifex/translations/blob/main/docs/guides/translations/esm.md)
- [Issues and support](https://github.com/Runic-Artifex/translations/issues)

Licensed under the [MIT License](https://github.com/Runic-Artifex/translations/blob/main/LICENSE). See [Third-Party Notices](https://github.com/Runic-Artifex/translations/blob/main/specs/translations/THIRD-PARTY-NOTICES.md) for bundled data attribution.
