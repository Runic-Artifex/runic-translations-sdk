using System;
using System.Collections.Generic;

namespace RunicArtifex.Translations.Compiler.Generation;

/// <summary>Pure deterministic renderers over the selected RAMF2 compilation carrier.</summary>
internal static class TranslationOutputRenderer
{
    internal const int AssetManifestVersion = 1;
    internal const int EsmAbiVersion = 4;
    internal const int WebModuleManifestVersion = 3;

    internal static TranslationGeneratedOutput RenderRamf2V5CSharpKeys(Ramf2ProjectV5 project, bool readableSurface = true, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion) =>
        Ramf2CSharpOutputRendererV5.RenderKeys(RequireProject(project), readableSurface, ramf2Abi);

    internal static TranslationGeneratedOutput RenderRamf2V5CSharpAccessors(Ramf2ProjectV5 project, bool readableSurface = true, bool composition = true, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion) =>
        Ramf2CSharpOutputRendererV5.RenderAccessors(RequireProject(project), readableSurface, composition, ramf2Abi);

    internal static TranslationGeneratedOutput RenderRamf2V5CSharpCatalogData(Ramf2ProjectV5 project, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion) =>
        Ramf2CSharpOutputRendererV5.RenderCatalogData(RequireProject(project), ramf2Abi);

    internal static TranslationGeneratedOutput RenderRamf2V5CSharpRegistration(Ramf2ProjectV5 project, bool composition = true, bool runtimeAbiCall = true,
        bool readableSurface = true, IReadOnlyList<Ramf2ProjectV5>? overlays = null, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion) =>
        Ramf2CSharpOutputRendererV5.RenderRegistration(RequireProject(project), composition, runtimeAbiCall, readableSurface, overlays, ramf2Abi);

    internal static TranslationGeneratedOutput RenderRamf2V5CSharpReadable(Ramf2ProjectV5 project) =>
        Ramf2CSharpOutputRendererV5.RenderReadable(RequireProject(project));

    internal static IReadOnlyList<TranslationGeneratedOutput> RenderRamf2V5EsmModules(Ramf2ProjectV5 project, bool sharedRuntime = false,
        Func<string, string?>? declarationMapSource = null) =>
        Ramf2EsmOutputRendererV5.Render(RequireProject(project), sharedRuntime, declarationMapSource);

    internal static TranslationGeneratedOutput RenderRamf2V5AssetManifestJson(
        Ramf2ProjectV5 project,
        IEnumerable<TranslationGeneratedOutput> selectedOutputs) =>
        EdgeOutputRenderer.RenderRamf2V5AssetManifest(
            RequireProject(project),
            selectedOutputs ?? throw new ArgumentNullException(nameof(selectedOutputs)));

    private static Ramf2ProjectV5 RequireProject(Ramf2ProjectV5 project) =>
        project ?? throw new ArgumentNullException(nameof(project));
}
