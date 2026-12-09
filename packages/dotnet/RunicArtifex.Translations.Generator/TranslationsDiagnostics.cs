using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace RunicArtifex.Translations.Generator;

/// <summary>
/// The diagnostics the generator reports: its own and every compiler diagnostic it forwards. Each
/// diagnostic ID has one descriptor with a specific title and a help link to its entry in
/// <c>docs/guides/translations/diagnostics.md</c> at the release tag. The message is the compiler's message, and the
/// severity of each report is the compiler's, so project policies such as
/// <c>translationCompleteness</c> still choose between warnings and errors.
/// Release tracking: AnalyzerReleases.Shipped.md and AnalyzerReleases.Unshipped.md.
/// </summary>
internal static class TranslationsDiagnostics
{
    internal const string Category = "RunicArtifex.Translations";
    /// <summary>The diagnostics catalog at the release tag this generator ships in, ending in <c>#</c>.</summary>
    internal const string HelpLinkBase = RaxReleaseLinks.DiagnosticsHelpBase;

    internal static readonly DiagnosticDescriptor UnreadableSource = new(
        "RAXTR0001", "Translation source is unreadable or malformed", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0001");
    internal static readonly DiagnosticDescriptor DuplicateInputs = new(
        "RAXTR0002", "Translation inputs are duplicated or ambiguous", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0002");
    internal static readonly DiagnosticDescriptor UnsupportedProjectSchema = new(
        "RAXTR0003", "Translation project schema is not supported", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0003");
    internal static readonly DiagnosticDescriptor InvalidLocale = new(
        "RAXTR0004", "Locale is invalid or not declared", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0004");
    internal static readonly DiagnosticDescriptor InvalidCodeName = new(
        "RAXTR0006", "Catalog ID or generated code name is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0006");
    internal static readonly DiagnosticDescriptor EmptyBaseLocale = new(
        "RAXTR0009", "Base locale defines no messages", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0009");
    internal static readonly DiagnosticDescriptor MissingTranslation = new(
        "RAXTR0010", "Locale lacks a translation for a base-locale message", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0010");
    internal static readonly DiagnosticDescriptor ExtraLocaleKey = new(
        "RAXTR0011", "Locale defines a message the base locale does not have", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0011");
    internal static readonly DiagnosticDescriptor InvalidFallback = new(
        "RAXTR0012", "Locale fallback is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0012");
    internal static readonly DiagnosticDescriptor FallbackCycle = new(
        "RAXTR0013", "Locale fallback does not reach the base locale", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0013");
    internal static readonly DiagnosticDescriptor MalformedPattern = new(
        "RAXTR0014", "Message pattern is malformed", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0014");
    internal static readonly DiagnosticDescriptor CallerInputChanged = new(
        "RAXTR0016", "Translation changes the message's caller inputs", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0016");
    internal static readonly DiagnosticDescriptor NameCollision = new(
        "RAXTR0018", "Generated name collides or is reserved", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0018");
    internal static readonly DiagnosticDescriptor InvalidStructure = new(
        "RAXTR0019", "Project member or source encoding is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0019");
    internal static readonly DiagnosticDescriptor EmptyVariant = new(
        "RAXTR0021", "Message has an empty variant", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0021");
    internal static readonly DiagnosticDescriptor LimitExceeded = new(
        "RAXTR0022", "Compiler limit exceeded", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0022");
    internal static readonly DiagnosticDescriptor RuntimeAbi = new(
        "RAXTR0024", "Referenced RunicArtifex.Translations runtime ABI is incompatible", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0024");
    internal static readonly DiagnosticDescriptor UnsupportedContentLocale = new(
        "RAXTR0031", "Built-in formatter does not support the content locale", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0031");
    internal static readonly DiagnosticDescriptor InvalidVariableOrFunction = new(
        "RAXTR0041", "MF2 variable or function is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0041");
    internal static readonly DiagnosticDescriptor InvalidResourceSyntax = new(
        "RAXTR0050", "RAMF2 resource syntax is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0050");
    internal static readonly DiagnosticDescriptor InvalidMetadata = new(
        "RAXTR0051", "Message metadata is invalid or unknown", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0051");
    internal static readonly DiagnosticDescriptor InvalidSourceLayout = new(
        "RAXTR0052", "Translation source layout is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0052");
    internal static readonly DiagnosticDescriptor ConflictingDeclaration = new(
        "RAXTR0054", "Resource is declared more than once or conflicts", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0054");
    internal static readonly DiagnosticDescriptor InvalidMarkupContract = new(
        "RAXTR0060", "Markup contract is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0060");
    internal static readonly DiagnosticDescriptor InvalidMarkup = new(
        "RAXTR0061", "Inline markup is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0061");
    internal static readonly DiagnosticDescriptor InvalidMarkupReference = new(
        "RAXTR0062", "Markup slot or project markup reference is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0062");
    internal static readonly DiagnosticDescriptor NotExecutable = new(
        "RAXTR0065", "Message is not executable in the RAMF2 profile", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0065");
    internal static readonly DiagnosticDescriptor SyntaxError = new(
        "RAXTR0066", "MF2 syntax error", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0066");
    internal static readonly DiagnosticDescriptor InvalidDataModel = new(
        "RAXTR0067", "MF2 data model is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0067");
    internal static readonly DiagnosticDescriptor ReadableSurfaceUnsupported = new(
        "RAXTR0068", "Referenced runtime lacks the readable C# surface", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0068");
    internal static readonly DiagnosticDescriptor ReadableNameReserved = new(
        "RAXTR0069", "Readable C# name is reserved or clashes", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0069");
    internal static readonly DiagnosticDescriptor DocumentContentKind = new(
        "RAXTR0070", "Message content kind is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0070");
    internal static readonly DiagnosticDescriptor DocumentVariantStructure = new(
        "RAXTR0071", "Variant uses another variant's document structure", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0071");
    internal static readonly DiagnosticDescriptor DocumentChildInvalid = new(
        "RAXTR0072", "Document element is in an invalid position", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0072");
    internal static readonly DiagnosticDescriptor DocumentLimitExceeded = new(
        "RAXTR0073", "Document exceeds a structure limit", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0073");
    internal static readonly DiagnosticDescriptor DocumentStructureMismatch = new(
        "RAXTR0074", "Translated document structure does not match the source", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0074");
    internal static readonly DiagnosticDescriptor DocumentBlockEmpty = new(
        "RAXTR0076", "Document block or list is empty", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0076");
    internal static readonly DiagnosticDescriptor DocumentHeadingLevel = new(
        "RAXTR0077", "Document heading skips a level", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0077");
    internal static readonly DiagnosticDescriptor DocumentLineBreakSpace = new(
        "RAXTR0078", "Line break between Southeast Asian characters became a space", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0078");

    internal static readonly DiagnosticDescriptor XamlDeclaration = new(
        "RAXTR0080", "Translation XAML declaration is invalid", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0080");
    internal static readonly DiagnosticDescriptor XamlKey = new(
        "RAXTR0081", "Translation XAML message key is unknown", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0081");
    internal static readonly DiagnosticDescriptor XamlInputs = new(
        "RAXTR0082", "Translation XAML inputs do not match", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0082");
    internal static readonly DiagnosticDescriptor XamlKind = new(
        "RAXTR0083", "Translation XAML message kind does not match", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0083");
    internal static readonly DiagnosticDescriptor XamlPositionalInputs = new(
        "RAXTR0084", "Translation XAML binds several inputs by position", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0084");
    internal static readonly DiagnosticDescriptor XamlSourceNotChecked = new(
        "RAXTR0085", "Translation XAML keys under an explicit source are not checked", "{0}", Category, DiagnosticSeverity.Info, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0085");

    internal static readonly DiagnosticDescriptor PluralCategoryUnreachable = new(
        "RAXTR0094", "Plural key is never selected in its locale", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0094");
    internal static readonly DiagnosticDescriptor PluralCategoryMissing = new(
        "RAXTR0095", "Plural categories of the locale fall to the catch-all variant", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0095");
    internal static readonly DiagnosticDescriptor InputNotDisplayed = new(
        "RAXTR0096", "Translation drops a placeholder the base displays", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0096");
    internal static readonly DiagnosticDescriptor BooleanFormatted = new(
        "RAXTR0097", "Boolean is formatted as text", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0097");
    internal static readonly DiagnosticDescriptor MaxLengthExceeded = new(
        "RAXTR0098", "Message is longer than its @maxLength", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0098");
    internal static readonly DiagnosticDescriptor UnknownCurrencyOrUnit = new(
        "RAXTR0101", "Currency or unit is not in the pinned CLDR data", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0101");
    internal static readonly DiagnosticDescriptor UndeclaredRuntimeCurrencyOrUnit = new(
        "RAXTR0102", "Run-time currency or unit has no declared set", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0102");
    internal static readonly DiagnosticDescriptor OverrideKeyUnknown = new(
        "RAXTR0103", "Override does not match the library catalog", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0103");
    internal static readonly DiagnosticDescriptor OverrideSetup = new(
        "RAXTR0104", "Library catalog to override is not available", "{0}", Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0104");
    internal static readonly DiagnosticDescriptor FrameworkKeyMessage = new(
        "RAXTR0107", "Message named after a command-line framework key has no effect", "{0}", Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0107");
    internal static readonly DiagnosticDescriptor MessageNotReferenced = new(
        "RAXTR0100", "Message is not referenced from C# code", "{0}", Category, DiagnosticSeverity.Info, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "raxtr0100", customTags: WellKnownDiagnosticTags.CompilationEnd);

    private static readonly Dictionary<string, DiagnosticDescriptor> ById = Index(
        UnreadableSource, DuplicateInputs, UnsupportedProjectSchema, InvalidLocale, InvalidCodeName, EmptyBaseLocale,
        MissingTranslation, ExtraLocaleKey, InvalidFallback, FallbackCycle, MalformedPattern, CallerInputChanged,
        NameCollision, InvalidStructure, EmptyVariant, LimitExceeded, RuntimeAbi, UnsupportedContentLocale,
        InvalidVariableOrFunction, InvalidResourceSyntax, InvalidMetadata, InvalidSourceLayout, ConflictingDeclaration,
        InvalidMarkupContract, InvalidMarkup, InvalidMarkupReference, NotExecutable, SyntaxError, InvalidDataModel,
        ReadableSurfaceUnsupported, ReadableNameReserved, DocumentContentKind, DocumentVariantStructure, DocumentChildInvalid,
        DocumentLimitExceeded, DocumentStructureMismatch, DocumentBlockEmpty, DocumentHeadingLevel, DocumentLineBreakSpace, XamlDeclaration, XamlKey, XamlInputs, XamlKind,
        XamlPositionalInputs, XamlSourceNotChecked, PluralCategoryUnreachable, PluralCategoryMissing, InputNotDisplayed, BooleanFormatted, MaxLengthExceeded, MessageNotReferenced,
        UnknownCurrencyOrUnit, UndeclaredRuntimeCurrencyOrUnit, OverrideKeyUnknown, OverrideSetup, FrameworkKeyMessage);

    private static readonly object UnknownGate = new();
    private static readonly Dictionary<string, DiagnosticDescriptor> Unknown = new(System.StringComparer.Ordinal);

    /// <summary>Every tracked descriptor.</summary>
    internal static IReadOnlyCollection<DiagnosticDescriptor> All => ById.Values;

    /// <summary>Returns the descriptor for a compiler diagnostic ID.</summary>
    /// <remarks>A test keeps this table complete. An ID added to the compiler without a descriptor still
    /// reports under its own ID, with a generic title and the reference's index as help.</remarks>
    internal static DiagnosticDescriptor Get(string id)
    {
        if (ById.TryGetValue(id, out DiagnosticDescriptor? descriptor)) return descriptor;
        lock (UnknownGate)
        {
            if (!Unknown.TryGetValue(id, out descriptor))
            {
#pragma warning disable RS2008 // Untracked IDs are a test failure; this keeps a missing entry reportable.
                descriptor = new DiagnosticDescriptor(id, "Runic Artifex Translations compiler diagnostic", "{0}", Category,
                    DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: HelpLinkBase + "diagnostics");
#pragma warning restore RS2008
                Unknown.Add(id, descriptor);
            }
            return descriptor;
        }
    }


    private static Dictionary<string, DiagnosticDescriptor> Index(params DiagnosticDescriptor[] descriptors)
    {
        var index = new Dictionary<string, DiagnosticDescriptor>(System.StringComparer.Ordinal);
        foreach (DiagnosticDescriptor descriptor in descriptors) index.Add(descriptor.Id, descriptor);
        return index;
    }
}
