using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RunicArtifex.Translations.Compiler;

// Project hosts now have one execution contract. Keep the named selection
// carrier so callers can retain their explicit v5 hand-off without a second,
// incompatible catalog result.
internal enum TranslationProjectProfile { Ramf2ExecutionV2 }
internal sealed record TranslationProjectProfileSelection(TranslationProjectProfile Profile,
    IReadOnlyList<TranslationDiagnostic> Diagnostics)
{
    internal bool Success => !Diagnostics.Any(diagnostic => diagnostic.Severity == TranslationDiagnosticSeverity.Error);
}
internal sealed record TranslationProfileCompilation(TranslationProjectProfile Profile,
    Ramf2ProjectCompilation Ramf2)
{
    internal bool Success => Ramf2.Success;
    internal IReadOnlyList<TranslationDiagnostic> Diagnostics => Ramf2.Diagnostics;
}

/// <summary>The result of compiling a project for the single supported RAMF2 execution contract.</summary>
public sealed class Ramf2ProjectCompilation
{
    internal const string CurrentExecutionProfile = "ramf2-execution-v2";
    internal const int CurrentMessageGrammarVersion = 5;
    internal const int CurrentRuntimeAbiVersion = Ramf2ProjectV5.CSharpRuntimeAbiVersion;

    /// <summary>The semantic execution profile of this compilation, such as <c>ramf2-execution-v2</c>.</summary>
    public string ExecutionProfile { get; } = CurrentExecutionProfile;
    /// <summary>The normalized message grammar version of this compilation.</summary>
    public int MessageGrammarVersion { get; } = CurrentMessageGrammarVersion;
    /// <summary>The .NET runtime ABI version that code generated from this compilation requires.</summary>
    public int RuntimeAbiVersion { get; } = CurrentRuntimeAbiVersion;

    internal Ramf2ProjectCompilation(Ramf2ProjectV5? project, IReadOnlyList<TranslationDiagnostic> diagnostics)
    {
        Project = project;
        Diagnostics = diagnostics;
        CatalogId = project?.Id;
        DefaultLocale = project?.DefaultLocale;
        Locales = project is null
            ? Array.Empty<string>()
            : Array.AsReadOnly(project.Locales.Select(static locale => locale.Tag).ToArray());
        CallerFingerprint = project?.CallerFingerprint;
        SourceHash = project?.SourceHash;
    }

    internal Ramf2ProjectV5? Project { get; }
    /// <summary>The compiled catalog identifier, or <see langword="null"/> when compilation failed.</summary>
    public string? CatalogId { get; }
    /// <summary>The compiled default locale, or <see langword="null"/> when compilation failed.</summary>
    public string? DefaultLocale { get; }
    /// <summary>The deterministic locale set. It is empty when compilation failed.</summary>
    public IReadOnlyList<string> Locales { get; }
    /// <summary>The generated caller-contract fingerprint, or <see langword="null"/> when compilation failed.</summary>
    public string? CallerFingerprint { get; }
    /// <summary>The complete project-source freshness hash, or <see langword="null"/> when compilation failed.</summary>
    public string? SourceHash { get; }
    public IReadOnlyList<TranslationDiagnostic> Diagnostics { get; }
    public bool Success => Project is not null && !Diagnostics.Any(d => d.Severity == TranslationDiagnosticSeverity.Error);
}

// The canonical caller contract and the executable locale payload are separate:
// a locale may omit inputs, but generated APIs and pack validation use Contract.
internal sealed record Ramf2SlotV5(string Kind, int Min, int Max);
internal sealed record Ramf2MessageContractV5(int Id, string Key, IReadOnlyList<string> Path,
    IReadOnlyList<Ramf2InputV5> Inputs, IReadOnlyDictionary<string, Ramf2SlotV5> Slots,
    bool Structured, IReadOnlyList<string> MarkupNames, string Content = Ramf2DocumentProfileV5.Inline, IReadOnlyList<string>? DocumentSkeletons = null)
{
    // Distinct base-locale skeletons in ordinal order; empty for inline messages.
    internal IReadOnlyList<string> Skeletons => DocumentSkeletons ?? Array.Empty<string>();
}
internal sealed record Ramf2TranslationV5(string Key, string ContentLocale, Ramf2MessageV5 Message,
    TextSourceLocation SourceLocation, string? Description)
{
    /// <summary>The attached <c>@name value</c> properties in source order, without the <c>@</c>, such as <c>param $name - text</c>.</summary>
    internal IReadOnlyList<string> Properties { get; init; } = Array.Empty<string>();
    // The authored message text and its @param descriptions by input name, for generated documentation.
    internal string? SourceText { get; init; }
    internal IReadOnlyDictionary<string, string>? ParameterDescriptions { get; init; }
}
internal sealed record Ramf2LocaleV5(string Tag, string? FallbackTag,
    IReadOnlyList<Ramf2TranslationV5> DirectResources, IReadOnlyList<Ramf2TranslationV5> ResolvedResources);
internal sealed record Ramf2MarkupOptionContractV5(string Type, IReadOnlyList<string> Values, string? Default, bool LiteralOnly,
    long Minimum = int.MinValue, long Maximum = int.MaxValue);
internal sealed record Ramf2MarkupContractV5(string Name, bool Standalone, bool Interactive, string PlainText,
    IReadOnlyDictionary<string, Ramf2MarkupOptionContractV5> Options, string Placement = "inline", string Children = "inline");
internal sealed record Ramf2ProjectV5(string Id, string CodeNamespace, string ClassName, TranslationVisibility Visibility,
    string DefaultLocale, TranslationUnsupportedLocalePolicy UnsupportedLocale, TranslationMissingKeyPolicy MissingKey,
    IReadOnlyList<Ramf2MessageContractV5> CanonicalMessages, IReadOnlyList<Ramf2MessageContractV5> ExtraMessages,
    IReadOnlyList<Ramf2LocaleV5> Locales,
    IReadOnlyDictionary<string, Ramf2MarkupContractV5> MarkupContracts, string MarkupContract,
    string CallerFingerprint, string SourceHash)
{
    internal const string Profile = "ramf2-execution-v2";
    // The profile's name in the releases from before the Runic Artifex rename (D079.29), which their loaders require.
    internal const string FormerProfile = "rmf2-execution-v2";  // rax-rename: keep
    internal const int MessageGrammarVersion = 5;
    // The RAMF2 runtime ABI of the ESM runtime, the web module manifest and the caller contract.
    internal const int RuntimeAbiVersion = 3;
    // The .NET RAMF2 runtime ABI of generated C#: 5 (0.15) embeds each locale's data in the binary encoding as DEFLATE data
    // (GeneratedCatalogSupport.ReadDeflatedBinaryValues) and the message table as DEFLATE data; 4 (0.14) embeds each
    // locale's JSON as DEFLATE data (GeneratedCatalogSupport.ReadDeflatedValues) and reads the definitions, keys and
    // external-pack contracts from one message table (GeneratedCatalogSupport.ReadDefinitions, CreateKeys,
    // CreatePackContract) with shared accessor bodies; 3, for a referenced runtime before 0.14, embeds the JSON itself and
    // writes code per message. The generator emits the newest one the referenced runtime runs.
    internal const int CSharpRuntimeAbiVersion = 5;
    internal const int CSharpDeflatedJsonRuntimeAbiVersion = 4;
    internal const int MarkupContractVersion = 2;

    // MarkupContract in version 3, computed once per contract on first use (a `with` copy that changes MarkupContract or
    // Locales recomputes it): what generated code of RAMF2 ABI 5, ESM output and packs of this release carry.
    private (string Source, IReadOnlyList<Ramf2LocaleV5> Locales, string Compact)? _compactMarkupContract;

    /// <summary>The markup contract in version 3 (<see cref="Ramf2MarkupContractV3"/>); <see cref="MarkupContract"/> is version 2.</summary>
    internal string CompactMarkupContract
    {
        get
        {
            if (_compactMarkupContract is { } cached && ReferenceEquals(cached.Source, MarkupContract) && ReferenceEquals(cached.Locales, Locales)) return cached.Compact;
            string compact = Ramf2MarkupContractV3.Compact(MarkupContract, Locales.Select(static locale => locale.Tag));
            _compactMarkupContract = (MarkupContract, Locales, compact);
            return compact;
        }
    }

    // code.referenceFallbackText in rax.json: generated C# reference factories carry the base-locale text.
    internal bool ReferenceFallbackText { get; init; } = true;
    /// <summary>The <c>validation.pluralCategories</c> policy of each locale, for tools that check translations they import.</summary>
    internal IReadOnlyDictionary<string, TranslationPolicy> PluralCategoryPolicies { get; init; } = new Dictionary<string, TranslationPolicy>();
    /// <summary>The <c>validation.translationCompleteness</c> policy of each locale, for tools that report translation coverage.</summary>
    internal IReadOnlyDictionary<string, TranslationPolicy> CompletenessPolicies { get; init; } = new Dictionary<string, TranslationPolicy>();

    // runtime.bidiIsolation: generated code isolates placeholders with MF2's default bidi strategy always (on), never (off),
    // or, by default, when the locale a format call runs in is written right to left, which the runtime decides per call, so
    // an RTL overlay on an LTR catalog is isolated too.
    internal TranslationBidiIsolation BidiIsolation { get; init; } = TranslationBidiIsolation.Default;

    /// <summary>The library catalogs this project overrides (rax.json <c>overrides</c>).</summary>
    internal IReadOnlyList<Ramf2OverrideV5> Overrides { get; init; } = Array.Empty<Ramf2OverrideV5>();

    /// <summary>
    /// For a library catalog compiled with an application's override sources: the overridden keys of each locale, in ordinal
    /// order. Their messages replace the library's in <see cref="Locales"/>. Empty for a project compiled on its own.
    /// </summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> OverlayKeys { get; init; } = new Dictionary<string, IReadOnlyList<string>>();

    /// <summary>The locales the override sources add to the library catalog, in ordinal order; they are in <see cref="Locales"/> too.</summary>
    internal IReadOnlyList<string> OverlayAddedLocales { get; init; } = Array.Empty<string>();

    /// <summary>rax.json <c>formats</c>: the currencies and units a currency or unit option may take from a variable.</summary>
    internal IReadOnlyList<string> FormatCurrencies { get; init; } = Array.Empty<string>();
    internal IReadOnlyList<string> FormatUnits { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The currency, unit and compact data that messages need, for the locales of their content (Ramf2FormatDataV1.Select),
    /// and with <paramref name="numbers"/> (a locale artifact) the number records of those languages; null when none.
    /// </summary>
    internal string? FormatData(IEnumerable<string> locales, IEnumerable<Ramf2MessageV5> messages, bool numbers = false) =>
        Ramf2FormatDataV1.Select(locales, Ramf2FormatDataV1.Collect(messages, FormatCurrencies, FormatUnits), numbers);
}

/// <summary>
/// An <c>overrides</c> entry of rax.json: a library catalog and the packages that ship it, one or more NuGet package IDs
/// and npm package names (a library shipped both ways lists both). A build matches the packages of its own ecosystem.
/// </summary>
internal sealed record Ramf2OverrideV5(string Catalog, IReadOnlyList<string> From);

internal static class Ramf2ProjectV5EmissionEligibility
{
    internal const string DiagnosticId = "RAXTR0009";
    internal const string Message = "The effective default locale defines no canonical keys; RAMF2 v5 generated runtime catalogs cannot be empty.";
    internal static bool CanEmit(Ramf2ProjectV5 project) =>
        (project ?? throw new ArgumentNullException(nameof(project))).CanonicalMessages.Count != 0;
}

internal sealed record Ramf2V5Definition(int Id, Ramf2MessageContractV5 Contract, bool Canonical);

internal sealed class Ramf2V5DefinitionTable
{
    private readonly Dictionary<string, Ramf2V5Definition> _byKey;
    private Ramf2V5DefinitionTable(IReadOnlyList<Ramf2V5Definition> definitions)
    {
        Definitions = definitions;
        _byKey = definitions.ToDictionary(item => item.Contract.Key, StringComparer.Ordinal);
    }

    internal IReadOnlyList<Ramf2V5Definition> Definitions { get; }
    internal int Id(string key) => _byKey[key].Id;
    internal Ramf2MessageContractV5 Contract(string key) => _byKey[key].Contract;

    internal static Ramf2V5DefinitionTable Create(Ramf2ProjectV5 project)
    {
        var result = new List<Ramf2V5Definition>();
        foreach (Ramf2MessageContractV5 contract in project.CanonicalMessages.OrderBy(item => item.Id))
        {
            if (contract.Id != result.Count) throw new InvalidOperationException("Canonical v5 message IDs must be contiguous.");
            result.Add(new(contract.Id, contract, true));
        }
        foreach (Ramf2MessageContractV5 contract in project.ExtraMessages.OrderBy(item => item.Key, StringComparer.Ordinal))
            result.Add(new(result.Count, contract, false));
        if (result.Select(item => item.Contract.Key).Distinct(StringComparer.Ordinal).Count() != result.Count)
            throw new InvalidOperationException("Duplicate v5 message contract key.");
        return new(result.ToArray());
    }
}

// Versioned, injective mapping over NFC names; no transliteration, keyword table,
// case folding or collision suffix depends on which other messages are present.
// Always encoding also distinguishes an input named "r_61" from an input "a".
internal static class Ramf2GeneratedNamesV1
{
    internal const int Version = 1;
    internal static string Identifier(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return "r_" + Convert.ToHexStringLower(StrictJsonParser.StrictUtf8.GetBytes(name.Normalize(NormalizationForm.FormC)));
    }

    internal static string Path(IReadOnlyList<string> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        if (segments.Count == 0) throw new ArgumentException("A generated path requires at least one segment.", nameof(segments));
        // UTF-8 hex contains no underscore, making segment boundaries unambiguous.
        return string.Join("_", segments.Select(Identifier));
    }
}
