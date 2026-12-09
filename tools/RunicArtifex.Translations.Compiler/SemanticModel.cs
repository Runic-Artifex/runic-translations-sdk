using System.Collections.Generic;

namespace RunicArtifex.Translations.Compiler;

internal sealed class ManifestModel
{
    internal ManifestModel(TranslationSource source) { Source = source; }
    internal TranslationSource Source { get; }
    internal string Id { get; set; } = string.Empty;
    internal string CodeNamespace { get; set; } = string.Empty;
    internal string ClassName { get; set; } = string.Empty;
    internal TranslationVisibility Visibility { get; set; } = TranslationVisibility.Public;
    internal bool ReferenceFallbackText { get; set; } = true;
    internal string DefaultLocale { get; set; } = string.Empty;
    internal List<LocaleModel> Locales { get; } = new();
    /// <summary>The development pseudo-locales of <c>pseudoLocales</c>, generated only when a build asks for them.</summary>
    internal List<LocaleModel> PseudoLocales { get; } = new();
    /// <summary><c>formats.currencies</c> and <c>formats.units</c>: what a currency or unit option may take from a variable.</summary>
    internal List<string> FormatCurrencies { get; } = new();
    internal List<string> FormatUnits { get; } = new();
    internal TranslationPolicy Completeness { get; set; } = TranslationPolicy.Error;
    internal TranslationPolicy ExtraKeys { get; set; } = TranslationPolicy.Error;
    internal TranslationPolicy EmptyValues { get; set; } = TranslationPolicy.Allow;
    // The QA checks of 0.9 (RAXTR0094-RAXTR0098) are warnings unless rax.json says otherwise.
    internal TranslationPolicy PluralCategories { get; set; } = TranslationPolicy.Warning;
    internal TranslationPolicy InputParity { get; set; } = TranslationPolicy.Warning;
    internal TranslationPolicy FormattedBooleans { get; set; } = TranslationPolicy.Warning;
    internal TranslationPolicy MaxLength { get; set; } = TranslationPolicy.Warning;

    private Dictionary<string, Dictionary<string, TranslationPolicy>>? _localePolicies;

    /// <summary>Every <c>validation</c> policy reads as <c>allow</c> (<see cref="TranslationCompilerOptions.BaseLocaleOnly"/>).</summary>
    internal bool Relaxed { get; set; }

    /// <summary>The policy of a <c>validation</c> member for a locale: the locale entry's own value, else the project's.</summary>
    /// <remarks>Called per message and locale, so the locale overrides are indexed once, on first use after the manifest is read.</remarks>
    internal TranslationPolicy Policy(string locale, string member) => Relaxed ? TranslationPolicy.Allow : DeclaredPolicy(locale, member);

    /// <summary>The policy rax.json declares for a locale, also when <see cref="Relaxed"/> lets every check pass.</summary>
    internal TranslationPolicy DeclaredPolicy(string locale, string member)
    {
        if (_localePolicies is null)
        {
            var policies = new Dictionary<string, Dictionary<string, TranslationPolicy>>(System.StringComparer.OrdinalIgnoreCase);
            foreach (LocaleModel model in Locales)
            {
                if (model.Validation.Count == 0) continue;
                if (!policies.TryGetValue(model.Tag, out Dictionary<string, TranslationPolicy>? members)) policies[model.Tag] = members = new(System.StringComparer.Ordinal);
                foreach (KeyValuePair<string, TranslationPolicy> pair in model.Validation) members.TryAdd(pair.Key, pair.Value);
            }
            _localePolicies = policies;
        }
        if (_localePolicies.TryGetValue(locale, out Dictionary<string, TranslationPolicy>? own) && own.TryGetValue(member, out TranslationPolicy value))
            return value;
        return member switch
        {
            ValidationMembers.TranslationCompleteness => Completeness,
            ValidationMembers.ExtraLocaleKeys => ExtraKeys,
            ValidationMembers.EmptyValues => EmptyValues,
            ValidationMembers.PluralCategories => PluralCategories,
            ValidationMembers.InputParity => InputParity,
            ValidationMembers.FormattedBooleans => FormattedBooleans,
            ValidationMembers.MaxLength => MaxLength,
            _ => throw new System.ArgumentOutOfRangeException(nameof(member), member, "Unknown validation member."),
        };
    }
    internal TranslationUnsupportedLocalePolicy UnsupportedLocale { get; set; } = TranslationUnsupportedLocalePolicy.ParentsThenDefault;
    internal TranslationMissingKeyPolicy MissingKey { get; set; } = TranslationMissingKeyPolicy.Throw;
    internal TranslationBidiIsolation BidiIsolation { get; set; } = TranslationBidiIsolation.Default;
    internal ByteSpan DefaultLocaleSpan { get; set; }
    /// <summary>The library catalogs the application overrides (<c>overrides</c>), in declaration order.</summary>
    internal List<OverrideModel> Overrides { get; } = new();
}

/// <summary>An <c>overrides</c> entry: a library catalog and the package that ships it.</summary>
internal sealed class OverrideModel
{
    internal OverrideModel(string catalog, IReadOnlyList<string> from, ByteSpan span) { Catalog = catalog; From = from; Span = span; }
    internal string Catalog { get; }
    /// <summary>The packages that may ship the catalog: one NuGet package ID and/or npm package name each.</summary>
    internal IReadOnlyList<string> From { get; }
    internal ByteSpan Span { get; }
}

internal sealed class LocaleModel
{
    internal LocaleModel(string tag, string? fallback, ByteSpan span, ByteSpan fallbackSpan)
    { Tag = tag; Fallback = fallback; Span = span; FallbackSpan = fallbackSpan; }
    internal string Tag { get; }
    internal string? Fallback { get; }
    internal ByteSpan Span { get; }
    internal ByteSpan FallbackSpan { get; }
    /// <summary>The locale entry's own <c>validation</c> policies, by member name; they override the project's.</summary>
    internal Dictionary<string, TranslationPolicy> Validation { get; } = new(System.StringComparer.Ordinal);
}

/// <summary>The members of a <c>validation</c> object, in rax.json and on a locale entry.</summary>
internal static class ValidationMembers
{
    internal const string TranslationCompleteness = "translationCompleteness";
    internal const string ExtraLocaleKeys = "extraLocaleKeys";
    internal const string EmptyValues = "emptyValues";
    internal const string PluralCategories = "pluralCategories";
    internal const string InputParity = "inputParity";
    internal const string FormattedBooleans = "formattedBooleans";
    internal const string MaxLength = "maxLength";
    internal static readonly string[] All = { TranslationCompleteness, ExtraLocaleKeys, EmptyValues, PluralCategories, InputParity, FormattedBooleans, MaxLength };
}

internal sealed class PlaceholderModel
{
    internal PlaceholderModel(string name, TranslationArgumentType type, string format)
    { Name = name; Type = type; Format = format; }
    internal string Name { get; }
    internal TranslationArgumentType Type { get; }
    internal string Format { get; }
}
