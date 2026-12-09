using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace RunicArtifex.Translations.Generator.Tests;

internal static class GeneratorTestHost
{
    internal static GeneratorRun Run(params TestInput[] inputs) => Run(RuntimeReferenceMode.Matching, inputs);

    // Consumer compilations treat every warning (at the SDK's current warning wave) as an error.
    internal static GeneratorRun RunWithConsumer(string source, params TestInput[] inputs) =>
        Run(new TranslationsGenerator(), RuntimeReferenceMode.Matching, source, ImmutableDictionary<string, ReportDiagnostic>.Empty, inputs);

    // MSBuild properties that reach the generator as build_property.<name>, such as RaxTranslationsPseudoLocales.
    internal static GeneratorRun RunWithConsumer(string source, IReadOnlyDictionary<string, string> buildProperties, params TestInput[] inputs) =>
        Run(new TranslationsGenerator(), RuntimeReferenceMode.Matching, source, ImmutableDictionary<string, ReportDiagnostic>.Empty, inputs, buildProperties);

    internal static GeneratorRun RunWithConsumer(RuntimeReferenceMode runtimeReferenceMode, string source, params TestInput[] inputs) =>
        Run(new TranslationsGenerator(), runtimeReferenceMode, source, ImmutableDictionary<string, ReportDiagnostic>.Empty, inputs);

    internal static GeneratorRun Run(RuntimeReferenceMode runtimeReferenceMode, params TestInput[] inputs)
        => Run(new TranslationsGenerator(), runtimeReferenceMode, null, ImmutableDictionary<string, ReportDiagnostic>.Empty, inputs);

    // Global options (for example from a .globalconfig or NoWarn/WarningsNotAsErrors) reach the compilation as SpecificDiagnosticOptions.
    internal static GeneratorRun RunWithConsumerOptions(RuntimeReferenceMode runtimeReferenceMode, string source,
        ImmutableDictionary<string, ReportDiagnostic> specificDiagnosticOptions, params TestInput[] inputs) =>
        Run(new TranslationsGenerator(), runtimeReferenceMode, source, specificDiagnosticOptions, inputs);

    private static GeneratorRun Run(TranslationsGenerator generator, RuntimeReferenceMode runtimeReferenceMode,
        string? consumerSource, ImmutableDictionary<string, ReportDiagnostic> specificDiagnosticOptions, TestInput[] inputs,
        IReadOnlyDictionary<string, string>? buildProperties = null)
    {
        var additionalTexts = inputs.Select(static input => (AdditionalText)new MemoryAdditionalText(input.Path, input.Text)).ToImmutableArray();
        var optionsProvider = new TestOptionsProvider(inputs, buildProperties);
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "GeneratorConsumer",
            new[] { CSharpSyntaxTree.ParseText(consumerSource ?? "internal static class EntryPoint { }", parseOptions) },
            References(runtimeReferenceMode),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable,
                generalDiagnosticOption: consumerSource is null ? ReportDiagnostic.Default : ReportDiagnostic.Error,
                warningLevel: consumerSource is null ? 4 : 9999,
                specificDiagnosticOptions: specificDiagnosticOptions));

        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: new[] { generator.AsSourceGenerator() },
            additionalTexts: additionalTexts,
            parseOptions: parseOptions,
            optionsProvider: optionsProvider,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> driverDiagnostics);
        GeneratorDriverRunResult result = driver.GetRunResult();
        return new GeneratorRun(driver, result, compilation, updated, driverDiagnostics, additionalTexts);
    }

    /// <summary>Replaces one additional text, as an IDE does when a single file is edited, and reruns.</summary>
    internal static GeneratorRun Edit(GeneratorRun run, string path, string text)
    {
        AdditionalText previous = run.AdditionalTexts.Single(item => item.Path == path);
        AdditionalText next = new MemoryAdditionalText(path, text);
        return Continue(run, run.Driver.ReplaceAdditionalText(previous, next), run.InputCompilation, run.AdditionalTexts.Replace(previous, next));
    }

    /// <summary>Reruns the same generator state against a changed compilation.</summary>
    internal static GeneratorRun Recompile(GeneratorRun run, Func<Compilation, Compilation> change) =>
        Continue(run, run.Driver, change(run.InputCompilation), run.AdditionalTexts);

    internal static MetadataReference SyntheticRuntime(RuntimeReferenceMode mode) => SyntheticRuntimeReference(
        (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? throw new InvalidOperationException("Trusted platform assemblies are unavailable."), mode);

    private static GeneratorRun Continue(GeneratorRun run, GeneratorDriver driver, Compilation compilation, ImmutableArray<AdditionalText> texts)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out Compilation updated, out ImmutableArray<Diagnostic> diagnostics);
        return new GeneratorRun(driver, driver.GetRunResult(), compilation, updated, diagnostics, texts);
    }

    internal static GeneratorRunResult Rerun(GeneratorRun run, params TestInput[] inputs)
    {
        var texts = inputs.Select(static input => (AdditionalText)new MemoryAdditionalText(input.Path, input.Text)).ToImmutableArray();
        return run.Driver.ReplaceAdditionalTexts(texts)
            .WithUpdatedAnalyzerConfigOptions(new TestOptionsProvider(inputs))
            .RunGenerators(run.InputCompilation).GetRunResult().Results.Single();
    }

    private static IEnumerable<MetadataReference> References(RuntimeReferenceMode runtimeReferenceMode)
    {
        string trustedAssemblies = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
            ?? throw new InvalidOperationException("Trusted platform assemblies are unavailable.");
        foreach (string path in trustedAssemblies.Split(Path.PathSeparator))
            if (!IsRuntimeAssembly(path)) yield return MetadataReference.CreateFromFile(path);
        if (runtimeReferenceMode == RuntimeReferenceMode.Matching)
            yield return MetadataReference.CreateFromFile(typeof(TranslationKey).Assembly.Location);
        else if (runtimeReferenceMode != RuntimeReferenceMode.Missing)
            yield return SyntheticRuntimeReference(trustedAssemblies, runtimeReferenceMode);
    }

    private static MetadataReference SyntheticRuntimeReference(string trustedAssemblies, RuntimeReferenceMode mode)
    {
        string ramf2Marker = mode switch
        {
            RuntimeReferenceMode.Ramf2V1 => "public const int Ramf2RuntimeAbiVersion = 1;",
            RuntimeReferenceMode.Ramf2V3 => "public const int Ramf2RuntimeAbiVersion = 3;",
            RuntimeReferenceMode.Ramf2V3Typed => "public const int Ramf2RuntimeAbiVersion = 3; public const int TypedSlotBindingsVersion = 1;",
            RuntimeReferenceMode.LaterCompatible => "public const int Ramf2RuntimeAbiVersion = 6; public const int MinimumRamf2RuntimeAbiVersion = 3; public const int MinimumRuntimeAbiVersion = 1;",
            RuntimeReferenceMode.Ramf2V3Composition => "public const int Ramf2RuntimeAbiVersion = 3; public const int CompositionVersion = 1;",
            RuntimeReferenceMode.Ramf2V4CompositionVersionRule => "public const int Ramf2RuntimeAbiVersion = 4; public const int CompositionVersion = 1; " +
                "public const int MinimumRuntimeAbiVersion = 1; public const int MinimumRamf2RuntimeAbiVersion = 3; " +
                "public static void EnsureRuntimeAbi(int requiredVersion) { } public static void EnsureRamf2RuntimeAbi(int requiredVersion) { }",
            RuntimeReferenceMode.Ramf2V5CompositionVersionRule => "public const int Ramf2RuntimeAbiVersion = 5; public const int CompositionVersion = 1; " +
                "public const int MinimumRuntimeAbiVersion = 1; public const int MinimumRamf2RuntimeAbiVersion = 3; " +
                "public static void EnsureRuntimeAbi(int requiredVersion) { } public static void EnsureRamf2RuntimeAbi(int requiredVersion) { }",
            RuntimeReferenceMode.ProjectReferenceRamf2V3 => "public const int Ramf2RuntimeAbiVersion = 3;",
            RuntimeReferenceMode.ProjectReferenceRamf2V3Typed => "public const int Ramf2RuntimeAbiVersion = 3; public const int TypedSlotBindingsVersion = 1;",
            RuntimeReferenceMode.Ramf2Zero => "public const int Ramf2RuntimeAbiVersion = 0;",
            RuntimeReferenceMode.Ramf2Unknown => "public const int Ramf2RuntimeAbiVersion = 6;",
            _ => string.Empty,
        };
        SyntaxTree tree = CSharpSyntaxTree.ParseText($$"""
            namespace RunicArtifex.Translations.Generated;
            public static class TranslationsCompatibility
            {
                public const int RuntimeAbiVersion = {{(mode is RuntimeReferenceMode.Mismatched or RuntimeReferenceMode.LaterCompatible ? 2 : 1)}};
                {{ramf2Marker}}
            }
            """);
        CSharpCompilation compilation = CSharpCompilation.Create(
            "RunicArtifex.Translations",
            new[] { tree },
            trustedAssemblies.Split(Path.PathSeparator)
                .Where(static path => !IsRuntimeAssembly(path))
                .Select(static path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        if (mode is RuntimeReferenceMode.ProjectReferenceRamf2V3 or RuntimeReferenceMode.ProjectReferenceRamf2V3Typed) return compilation.ToMetadataReference();
        using var stream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(stream);
        if (!result.Success)
            throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics.Select(static diagnostic => diagnostic.ToString())));
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static bool IsRuntimeAssembly(string path) => string.Equals(
        Path.GetFileName(path),
        "RunicArtifex.Translations.dll",
        StringComparison.OrdinalIgnoreCase);

    private sealed class MemoryAdditionalText : AdditionalText
    {
        private readonly SourceText _text;

        internal MemoryAdditionalText(string path, string text)
        {
            Path = path;
            _text = SourceText.From(text, System.Text.Encoding.UTF8);
        }

        public override string Path { get; }
        public override SourceText GetText(System.Threading.CancellationToken cancellationToken = default) => _text;
    }

    private sealed class TestOptionsProvider : AnalyzerConfigOptionsProvider
    {
        private readonly Dictionary<string, AnalyzerConfigOptions> _fileOptions;
        private readonly AnalyzerConfigOptions _global;

        internal TestOptionsProvider(IEnumerable<TestInput> inputs, IReadOnlyDictionary<string, string>? buildProperties = null)
        {
            var global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["build_property.ProjectDir"] = "C:/repo/",
            };
            foreach ((string name, string value) in buildProperties ?? new Dictionary<string, string>()) global["build_property." + name] = value;
            _global = new DictionaryOptions(global);
            _fileOptions = new Dictionary<string, AnalyzerConfigOptions>(StringComparer.Ordinal);
            foreach (TestInput input in inputs)
            {
                _fileOptions[input.Path] = new DictionaryOptions(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["build_metadata.AdditionalFiles.RaxTranslationKind"] = input.Kind,
                    ["build_metadata.AdditionalFiles.RaxTranslationCatalog"] = input.Catalog ?? string.Empty,
                    ["build_metadata.AdditionalFiles.RaxTranslationDefaultCatalog"] = input.DefaultCatalog ?? string.Empty,
                    ["build_metadata.AdditionalFiles.RaxTranslationProject"] = input.Owner ?? string.Empty,
                    // rax.json "overrides": an override source's catalog, a packed catalog's ID and package.
                    ["build_metadata.AdditionalFiles.RaxTranslationOverrideCatalog"] = input.Kind == "OverrideSource" ? input.Catalog ?? string.Empty : string.Empty,
                    ["build_metadata.AdditionalFiles.RaxTranslationPackedCatalog"] = input.Kind == "PackedCatalogProject" ? input.Catalog ?? string.Empty : string.Empty,
                    ["build_metadata.AdditionalFiles.RaxTranslationPackage"] = input.Kind == "PackedCatalogProject" ? input.DefaultCatalog ?? string.Empty : string.Empty,
                });
            }
        }

        public override AnalyzerConfigOptions GlobalOptions => _global;
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => DictionaryOptions.Empty;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _fileOptions[textFile.Path];
    }

    private sealed class DictionaryOptions : AnalyzerConfigOptions
    {
        internal static readonly DictionaryOptions Empty = new(new Dictionary<string, string>());
        private readonly IReadOnlyDictionary<string, string> _values;

        internal DictionaryOptions(IReadOnlyDictionary<string, string> values) => _values = values;

        public override bool TryGetValue(string key, out string value) => _values.TryGetValue(key, out value!);
    }
}

internal readonly record struct TestInput(string Path, string Kind, string Text, string? Catalog = null, string? DefaultCatalog = null, string? Owner = null);

// The locale data of a generated CatalogData file at RAMF2 ABI 4 or 5: each Locale<n>Data byte array inflated (to its
// JSON at ABI 4, its binary encoding at ABI 5, whose strings are UTF-8 as they are), in locale order, one per line.
internal static class GeneratedLocaleData
{
    // The markup contract of RAMF2 ABI 4 generated C# (CatalogData.MarkupContractData), inflated.
    internal static string InflateMarkupContract(string catalogData)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(catalogData,
            @"internal static int MarkupContractLength => (\d+);\s*internal static global::System\.ReadOnlySpan<byte> MarkupContractData => new byte\[\]\s*\{([^}]*)\};");
        if (!match.Success) throw new InvalidOperationException("The catalog data has no MarkupContractData.");
        byte[] deflated = System.Text.RegularExpressions.Regex.Matches(match.Groups[2].Value, "0x([0-9A-F]{2})")
            .Select(static item => Convert.ToByte(item.Groups[1].Value, 16)).ToArray();
        using var inflater = new System.IO.Compression.DeflateStream(new MemoryStream(deflated), System.IO.Compression.CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        inflater.CopyTo(inflated);
        if (inflated.Length != int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("MarkupContractData does not inflate to MarkupContractLength.");
        return System.Text.Encoding.UTF8.GetString(inflated.ToArray());
    }

    // The message table of RAMF2 ABI 5 generated C# (CatalogData.MessageTableData), inflated.
    internal static string InflateMessageTable(string catalogData)
    {
        System.Text.RegularExpressions.Match match = System.Text.RegularExpressions.Regex.Match(catalogData,
            @"private static int MessageTableLength => (\d+);\s*private static global::System\.ReadOnlySpan<byte> MessageTableData => new byte\[\]\s*\{([^}]*)\};");
        if (!match.Success) throw new InvalidOperationException("The catalog data has no MessageTableData.");
        byte[] deflated = System.Text.RegularExpressions.Regex.Matches(match.Groups[2].Value, "0x([0-9A-F]{2})")
            .Select(static item => Convert.ToByte(item.Groups[1].Value, 16)).ToArray();
        using var inflater = new System.IO.Compression.DeflateStream(new MemoryStream(deflated), System.IO.Compression.CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        inflater.CopyTo(inflated);
        if (inflated.Length != int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))
            throw new InvalidOperationException("MessageTableData does not inflate to MessageTableLength.");
        return System.Text.Encoding.UTF8.GetString(inflated.ToArray());
    }

    internal static string Inflate(string catalogData)
    {
        var json = new System.Text.StringBuilder();
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(catalogData,
            @"private static int Locale(\d+)Length => (\d+);\s*private static global::System\.ReadOnlySpan<byte> Locale\1Data => new byte\[\]\s*\{([^}]*)\};"))
        {
            byte[] deflated = System.Text.RegularExpressions.Regex.Matches(match.Groups[3].Value, "0x([0-9A-F]{2})")
                .Select(static item => Convert.ToByte(item.Groups[1].Value, 16)).ToArray();
            using var inflater = new System.IO.Compression.DeflateStream(new MemoryStream(deflated), System.IO.Compression.CompressionMode.Decompress);
            using var inflated = new MemoryStream();
            inflater.CopyTo(inflated);
            if (inflated.Length != int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture))
                throw new InvalidOperationException("Locale" + match.Groups[1].Value + "Data does not inflate to Locale" + match.Groups[1].Value + "Length.");
            json.Append(System.Text.Encoding.UTF8.GetString(inflated.ToArray())).Append('\n');
        }
        return json.ToString();
    }
}

internal enum RuntimeReferenceMode
{
    Matching,
    Mismatched,
    Legacy,
    Missing,
    Ramf2V1,
    Ramf2V3,
    Ramf2Zero,
    Ramf2Unknown,
    // Synthetic metadata runtime with TypedSlotBindingsVersion (the readable surface).
    Ramf2V3Typed,
    // Synthetic runtimes passed as a CompilationReference, as an IDE passes a project reference.
    ProjectReferenceRamf2V3,
    ProjectReferenceRamf2V3Typed,
    // Synthetic metadata runtime with CompositionVersion but without the readable surface.
    Ramf2V3Composition,
    // As Ramf2V3Composition at RAMF2 ABI 4 (deflated locale data), with the version rule (Minimum* constants and EnsureRuntimeAbi).
    Ramf2V4CompositionVersionRule,
    // As Ramf2V4CompositionVersionRule at RAMF2 ABI 5 (binary locale data, deflated message table).
    Ramf2V5CompositionVersionRule,
    // A later runtime (RAMF2 ABI 6, base ABI 2) that still runs base ABI 1 and RAMF2 ABI 3, 4 and 5.
    LaterCompatible,
}

internal sealed record GeneratorRun(
    GeneratorDriver Driver,
    GeneratorDriverRunResult Result,
    Compilation InputCompilation,
    Compilation Compilation,
    ImmutableArray<Diagnostic> DriverDiagnostics,
    ImmutableArray<AdditionalText> AdditionalTexts)
{
    internal GeneratorRunResult SingleResult => Result.Results.Single();
}
