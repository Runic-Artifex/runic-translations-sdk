# RunicArtifex.Translations.Authoring

Create validated Runic Artifex Translations projects. The assembly renders a project plan, checks it with the compiler and writes it with safe filesystem operations, without imposing a user interface.

## Install

This assembly is not published as a standalone package: it ships inside the `RunicArtifex.Translations.Tooling` package and is not a separate public package.

## Create a validated project

```csharp
using RunicArtifex.Translations.Authoring;

var request = new TranslationProjectCreationRequest(
    directory: "translations",
    catalogId: "app",
    defaultLocale: "en",
    codeNamespace: "Example.Translations",
    className: "AppText",
    additionalLocales: [new TranslationProjectLocale("de", "en")]);

TranslationProjectPlan plan = TranslationProjectScaffolder.Render(request);
string createdDirectory = await TranslationProjectWriter.CreateAsync(plan, cancellationToken);

Console.WriteLine(createdDirectory);
```

`Render` is side-effect free and returns the exact UTF-8 files plus their successful compilation. `CreateAsync` commits the complete plan to a target that does not already exist; conflicts, unsafe linked target parents and cancellation fail without overwriting an existing workspace or leaving a partial project.

## When to choose this package

Consume these APIs through the `RunicArtifex.Translations.Tooling` package when building a project wizard or other tool that creates translation projects. Use `RunicArtifex.Translations.Tool` or `RunicArtifex.Translations.Templates` when you only need a ready-made command or scaffold. Runtime applications do not need this assembly.

New scaffolds create one `{locale}.ramf2` source per declared locale, including
empty starter-free locales.

The workspace mutation, transaction and recovery operations, the RAMF2 resource
writer and the workspace language service are internal: they serve the
`rax-translations` tool and the Translations Editor, which are built from the
same release. The editor's own state (`rax.translations.editor-state/2`:
notes, preview samples and terminology) belongs to the editor product; review
states are in the SDK review file `<catalog>.review.json`.

## Compatibility and status

This assembly targets .NET 10. Before 1.0 a minor release may contain breaking changes, each listed with upgrade steps in the release notes (see [Versions before 1.0](https://github.com/Runic-Artifex/translations/blob/main/eng/release/README.md#versions-before-10)). Keep it on the same exact release as the compiler and any CLI or editor that exchanges its project contracts.

- [Project creation example](https://github.com/Runic-Artifex/translations/blob/main/tests/dotnet/RunicArtifex.Translations.Authoring.Tests/ProjectCreationTests.cs)
- [Workspace authoring examples](https://github.com/Runic-Artifex/translations/tree/main/tests/dotnet/RunicArtifex.Translations.Authoring.Tests)
- [RAMF2 project guide](https://github.com/Runic-Artifex/translations/blob/main/docs/guides/translations/ramf2.md)
- [Runic Artifex Translations Editor](https://github.com/Runic-Artifex/translations/tree/main/apps/translations-editor): built from source; the editor is a separate product with its own releases.
- [Issues and support](https://github.com/Runic-Artifex/translations/issues)

Licensed under the [MIT License](https://github.com/Runic-Artifex/translations/blob/main/LICENSE). See [Third-Party Notices](https://github.com/Runic-Artifex/translations/blob/main/specs/translations/THIRD-PARTY-NOTICES.md) for attribution.
