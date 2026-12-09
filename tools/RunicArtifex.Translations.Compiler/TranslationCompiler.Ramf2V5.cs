using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace RunicArtifex.Translations.Compiler;

public static partial class TranslationCompiler
{
    private static readonly string[] Ramf2MountMembers = { "path", "namespace" };

    internal static TranslationProjectProfileSelection SelectProjectProfile(TranslationSource project,
        TranslationCompilerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new TranslationCompilerOptions();
        var diagnostics = new DiagnosticBag();
        _ = StrictJsonParser.Parse(project, diagnostics, options, cancellationToken);
        return new(TranslationProjectProfile.Ramf2ExecutionV2, Array.AsReadOnly(diagnostics.ToSortedArray()));
    }

    internal static TranslationProfileCompilation CompileProjectForSelectedProfile(TranslationSource project,
        IEnumerable<TranslationSource> messages, TranslationCompilerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        TranslationProjectProfileSelection selection = SelectProjectProfile(project, options, cancellationToken);
        if (!selection.Success)
            return new TranslationProfileCompilation(selection.Profile,
                new Ramf2ProjectCompilation(null, selection.Diagnostics));
        return new TranslationProfileCompilation(selection.Profile,
            CompileRamf2ProjectV5(project, messages, options, cancellationToken));
    }

    // Whether a path is a grouped <locale>.ramf2 (or a package's <locale>.ramf2) file or a direct <locale>/<id>.mf2 file of the locale.
    private static bool IsLocaleSource(string path, string locale)
    {
        string normalized = path.Replace('\\', '/');
        int slash = normalized.LastIndexOf('/');
        string file = normalized[(slash + 1)..];
        if (TranslationCatalogFormats.ResourceStem(file) is { } stem)
            return string.Equals(stem, locale, StringComparison.OrdinalIgnoreCase);
        if (!file.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase) || slash <= 0) return false;
        int parent = normalized.LastIndexOf('/', slash - 1);
        return string.Equals(normalized[(parent + 1)..slash], locale, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record Ramf2ProjectSourceV5(string Key, string[] Path, string Locale, TranslationSource Source, Ramf2ResourceNode Node, Ramf2SourceUnitV5? Unit)
    {
        private string? _logical;
        /// <summary>The logical path, <c>common.cancel</c>, joined once.</summary>
        internal string Logical { get => _logical ??= string.Join(".", Path); init => _logical = value; }
        /// <summary>The node's comments and properties, joined: path registration compares them.</summary>
        internal string Metadata { get; init; } = "";
        /// <summary>
        /// The memos of a cached compile (<see cref="Ramf2CompileCache"/>), which reuses this object while its file and the
        /// link context are unchanged; null in any other compile. Each memo is an immutable object replaced as a whole,
        /// so overlapping compiles read either the old or the new one.
        /// </summary>
        internal Ramf2SourceMemoV5? Memo { get; init; }
    }

    // The memoized results of one extracted message in a cached compile, each with the diagnostics it reported, keyed by
    // the identity of the inputs it was computed from (see docs/plans/incremental-validation.md).
    private sealed class Ramf2SourceMemoV5
    {
        internal CompiledMemo? Compiled;
        internal ProfiledMemo? Profiled;
        internal RequiredMemo? Required;
        internal PairedMemo? Paired;
        internal TranslatedMemo? Translated;
        internal ContractMemo? Contracted;
        internal SignatureMemo? Signed;
    }
    private sealed record ContractMemo(Ramf2ProjectEntryV5 Origin, IReadOnlyDictionary<string, Ramf2SlotV5> Requirements, string[] Names, int Id,
        Ramf2MessageContractV5 Contract, string? ReadableProblem);
    // The memos whose checks read the validation policies record whether their compile was relaxed (every policy allowed),
    // and their diagnostics without the policies' (WithoutPolicy): a relaxed compile reuses a full compile's memo with
    // those, and a full compile does not reuse a relaxed one.
    private sealed record CompiledMemo(IReadOnlyList<Ramf2InputV5>? Inputs, Ramf2ProjectEntryV5? Entry, TranslationDiagnostic[] Diagnostics,
        bool Relaxed, TranslationDiagnostic[] WithoutPolicy);
    private sealed record ProfiledMemo(Ramf2ProjectEntryV5 Entry, string? ExpectedKind, Ramf2ProjectEntryV5 Updated, Ramf2DocumentAnalysisV5 Analysis, TranslationDiagnostic[] Diagnostics);
    private sealed record RequiredMemo(Ramf2ProjectEntryV5 Origin, IReadOnlyDictionary<string, Ramf2SlotV5> Requirements, TranslationDiagnostic[] Diagnostics);
    // OriginSignature: what the pair checks read from the base entry, so a reparsed base file whose message is unchanged
    // for them keeps its translations' checks (null for document content, whose structure check reads more).
    private sealed record PairedMemo(Ramf2ProjectEntryV5 Origin, Ramf2ProjectEntryV5 Translated, IReadOnlyDictionary<string, Ramf2SlotV5> Requirements, TranslationDiagnostic[] Diagnostics,
        bool Relaxed, TranslationDiagnostic[] WithoutPolicy, string? OriginSignature = null);
    private sealed record SignatureMemo(Ramf2ProjectEntryV5 Origin, IReadOnlyDictionary<string, Ramf2SlotV5> Requirements, string? Signature);
    private sealed record TranslatedMemo(Ramf2ProjectEntryV5 Entry, Ramf2TranslationV5 Translation, TranslationDiagnostic[] ContentDiagnostics);
    private sealed record Ramf2ProjectEntryV5(Ramf2ProjectSourceV5 Source, Ramf2LinkedMarkupV5 Linked)
    {
        internal Ramf2TranslationV5 Translation => new(Source.Key, Source.Locale, Linked.Message, Source.Node.NameLocation,
            Source.Node.Comments.Count == 0 ? null : string.Join("\n", Source.Node.Comments))
        { SourceText = Source.Node.Message, ParameterDescriptions = ParameterDescriptionsV5(Source.Node.Properties), Properties = Source.Node.Properties };
    }

    // The caller contract, whose hash generated code and packs carry. Written with Utf8JsonWriter in the order and form
    // JsonSerializer wrote it over an anonymous type, so trimmed and NativeAOT hosts (the editor's packages) write the
    // same bytes.
    // A session passes each message's JSON from its last compile (previous) and receives this compile's (next).
    private static string CallerContractV5(string catalog, IReadOnlyList<Ramf2MessageContractV5> contracts, string markup,
        Dictionary<Ramf2MessageContractV5, string>? previous = null, Dictionary<Ramf2MessageContractV5, string>? next = null)
    {
        var fragmentBuffer = previous is not null || next is not null ? new System.Buffers.ArrayBufferWriter<byte>() : null;
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("callerContractVersion", 1);
            // The profile's name from before the Runic Artifex rename, as the markup names below (D096.1: stable fingerprints).
            writer.WriteString("profile", Ramf2ProjectV5.FormerProfile);
            writer.WriteNumber("messageGrammarVersion", Ramf2ProjectV5.MessageGrammarVersion);
            writer.WriteNumber("runtimeAbiVersion", Ramf2ProjectV5.RuntimeAbiVersion);
            writer.WriteNumber("generatedNameVersion", Ramf2GeneratedNamesV1.Version);
            writer.WriteString("catalog", catalog);
            writer.WriteStartArray("messages");
            foreach (var contract in contracts)
            {
                if (fragmentBuffer is null) { WriteMessage(writer, contract); continue; }
                if (previous is null || !previous.TryGetValue(contract, out string? json))
                {
                    fragmentBuffer.Clear();
                    using (var fragment = new Utf8JsonWriter(fragmentBuffer)) WriteMessage(fragment, contract);
                    json = Encoding.UTF8.GetString(fragmentBuffer.WrittenSpan);
                }
                next?.TryAdd(contract, json);
                writer.WriteRawValue(json, skipInputValidation: true);
            }
            writer.WriteEndArray();
            writer.WriteString("markup", markup);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);

        static void WriteMessage(Utf8JsonWriter writer, Ramf2MessageContractV5 contract)
        {
            writer.WriteStartObject();
            writer.WriteString("key", contract.Key);
            Ramf2ProjectMarkupV5.WriteStrings(writer, "path", contract.Path);
            writer.WriteStartArray("inputs");
            foreach (var input in contract.Inputs)
            {
                writer.WriteStartObject();
                writer.WriteString("name", input.Name);
                writer.WriteString("type", input.Type);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }

    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project,
        IEnumerable<TranslationSource> messages, TranslationCompilerOptions? options = null, CancellationToken cancellationToken = default) =>
        CompileRamf2ProjectV5(project, messages, options, false, cancellationToken);

    /// <param name="pseudoLocales">Whether to generate the development pseudo-locales that rax.json declares in <c>pseudoLocales</c>.</param>
    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project,
        IEnumerable<TranslationSource> messages, TranslationCompilerOptions? options, bool pseudoLocales, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(messages);
        return CompileRamf2ProjectV5(project, Materialize(messages), null, options ?? new TranslationCompilerOptions(), cancellationToken, pseudoLocales);
    }

    /// <summary>
    /// Compiles with the pseudo-locales generated, adding <paramref name="simulatedPseudoLocales"/> as if rax.json
    /// declared them in <c>pseudoLocales</c> (the editor's pseudo-localization simulation). rax.json is read as by
    /// any other compile; a tag that is not a supported pseudo-locale, or that rax.json declares as a locale, is ignored.
    /// </summary>
    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project,
        IEnumerable<TranslationSource> messages, TranslationCompilerOptions? options, IReadOnlyCollection<string> simulatedPseudoLocales, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(simulatedPseudoLocales);
        return CompileRamf2ProjectV5(project, Materialize(messages), null, options ?? new TranslationCompilerOptions(), cancellationToken, true, simulatedPseudoLocales: simulatedPseudoLocales);
    }

    /// <summary>
    /// Links a project from per-source units (<see cref="Ramf2SourceUnitV5"/>), reusing their parse and
    /// lowering work. Units built with other options are recompiled, so the result is always identical
    /// to compiling the units' sources directly.
    /// </summary>
    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project,
        IEnumerable<Ramf2SourceUnitV5> units, TranslationCompilerOptions options, CancellationToken cancellationToken = default) =>
        CompileRamf2ProjectV5(project, units, options, false, cancellationToken);

    /// <param name="pseudoLocales">Whether to generate the development pseudo-locales that rax.json declares in <c>pseudoLocales</c>.</param>
    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project,
        IEnumerable<Ramf2SourceUnitV5> units, TranslationCompilerOptions options, bool pseudoLocales, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(options);
        var sources = new List<TranslationSource>();
        var lookup = new Dictionary<TranslationSource, Ramf2SourceUnitV5>(ReferenceEqualityComparer.Instance);
        foreach (Ramf2SourceUnitV5 unit in units)
        {
            if (unit is null) throw new ArgumentException("A source unit collection contains null.", nameof(units));
            sources.Add(unit.Source);
            if (ReferenceEquals(unit.Options, options)) lookup[unit.Source] = unit;
        }
        return CompileRamf2ProjectV5(project, Materialize(sources), lookup, options, cancellationToken, pseudoLocales);
    }

    /// <summary>Reads the <c>overrides</c> of a rax.json; empty when it declares none or cannot be read (its compilation reports why).</summary>
    internal static IReadOnlyList<Ramf2OverrideV5> ReadOverridesV5(TranslationSource project, TranslationCompilerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        options ??= new TranslationCompilerOptions();
        var diagnostics = new DiagnosticBag();
        ParsedJson parsed = StrictJsonParser.Parse(project, diagnostics, options, CancellationToken.None);
        ManifestModel? manifest = parsed.Root is null ? null : ReadMf2Project(parsed, diagnostics, options);
        return manifest is null ? Array.Empty<Ramf2OverrideV5>() : manifest.Overrides.Select(item => new Ramf2OverrideV5(item.Catalog, item.From)).ToArray();
    }

    /// <summary>
    /// Compiles a library catalog, from the <c>rax.json</c> and sources its package ships (<c>rax/&lt;catalog&gt;/</c>, or the former folder),
    /// together with an application's override sources (<c>translations/overrides/&lt;catalog&gt;/&lt;locale&gt;.ramf2</c>).
    /// </summary>
    /// <remarks>
    /// Each override message is checked against the library's definition of its key: a key the library does not have is
    /// <c>RAXTR0103</c>, and inputs, content kind, markup and document structure are checked as for a translation of the
    /// library's base locale. The result is the library catalog with the override messages in place of the library's, and the
    /// locales they add (falling back to their nearest declared parent, else the library's base locale);
    /// <see cref="Ramf2ProjectV5.OverlayKeys"/> lists the overridden keys. The contract fingerprint is the library's.
    /// </remarks>
    /// <param name="locales">
    /// The application's locales, or <see langword="null"/> for all: the result keeps the library locales they resolve to as the
    /// runtimes resolve a requested locale (the locale itself, else the CLDR likely-subtag and parent-locale match, such as
    /// <c>zh-Hant</c> for <c>zh-TW</c>), their fallback chains and the base locale, and drops the others, so an application
    /// that supports two locales does not ship a library's thirty.
    /// </param>
    internal static Ramf2ProjectCompilation CompileRamf2OverlayV5(TranslationSource libraryProject, IEnumerable<TranslationSource> librarySources,
        IEnumerable<TranslationSource> overrideSources, TranslationCompilerOptions? options = null, IReadOnlyCollection<string>? locales = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(libraryProject);
        ArgumentNullException.ThrowIfNull(librarySources);
        ArgumentNullException.ThrowIfNull(overrideSources);
        return CompileRamf2ProjectV5(libraryProject, Materialize(librarySources), null, options ?? new TranslationCompilerOptions(), cancellationToken,
            false, Materialize(overrideSources), locales);
    }

    // The compile of Ramf2CompileCache: its units, the context its extracted messages are kept for (relaxed validation
    // aside), its link state and memo-miss counters.
    internal static Ramf2ProjectCompilation CompileRamf2ProjectV5Cached(TranslationSource project, TranslationSource[] sources,
        IReadOnlyDictionary<TranslationSource, Ramf2SourceUnitV5> units, TranslationCompilerOptions options, bool pseudoLocales,
        Ramf2LinkContext context, Ramf2LinkState state, Ramf2CompileCounters counters, CancellationToken cancellationToken) =>
        CompileRamf2ProjectV5(project, sources, units, options, cancellationToken, pseudoLocales, context: context, counters: counters, state: state);

    private static Ramf2ProjectCompilation CompileRamf2ProjectV5(TranslationSource project, TranslationSource[] sources,
        IReadOnlyDictionary<TranslationSource, Ramf2SourceUnitV5>? units, TranslationCompilerOptions options, CancellationToken cancellationToken,
        bool pseudoLocales = false, TranslationSource[]? overlaySources = null, IReadOnlyCollection<string>? keepLocales = null,
        IReadOnlyCollection<string>? simulatedPseudoLocales = null, Ramf2LinkContext? context = null, Ramf2CompileCounters? counters = null, Ramf2LinkState? state = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new DiagnosticBag();
        // A memoized computation runs with its own bag, and its diagnostics are replayed at the same point of the compile.
        // Captures run one at a time, so one bag is reused (a nested capture gets its own).
        DiagnosticBag? scratch = null;
        TranslationDiagnostic[] Capture(Action compute)
        {
            var saved = diagnostics;
            var bag = scratch ?? new DiagnosticBag();
            scratch = null;
            diagnostics = bag;
            try { compute(); return bag.Count == 0 ? [] : bag.Items.ToArray(); }
            finally { diagnostics = saved; bag.Clear(); scratch = bag; }
        }
        // As Capture, also without the diagnostics of validation policies (for the memos a relaxed compile reuses).
        (TranslationDiagnostic[] All, TranslationDiagnostic[] WithoutPolicy) CapturePolicy(Action compute)
        {
            var saved = diagnostics;
            var bag = scratch ?? new DiagnosticBag();
            scratch = null;
            diagnostics = bag;
            try
            {
                compute();
                TranslationDiagnostic[] all = bag.Count == 0 ? [] : bag.Items.ToArray();
                return (all, bag.WithoutPolicy(all));
            }
            finally { diagnostics = saved; bag.Clear(); scratch = bag; }
        }
        void Replay(TranslationDiagnostic[] items) { foreach (var item in items) diagnostics.Append(item); }
        Ramf2ProjectCompilation Result(Ramf2ProjectV5? value = null)
        {
            if (counters is not null) counters.PolicyReported = diagnostics.PolicyReported;
            return new(value, Array.AsReadOnly(diagnostics.ToSortedArray()));
        }
        bool Failed() => diagnostics.Items.Any(d => d.Severity == TranslationDiagnosticSeverity.Error);
        if (RejectDuplicateSourcePaths(new[] { project }, sources, diagnostics)) return Result();
        ParsedJson parsed = StrictJsonParser.Parse(project, diagnostics, options, cancellationToken);
        ManifestModel? manifest = parsed.Root is null ? null : ReadMf2Project(parsed, diagnostics, options);
        if (manifest is null || Failed()) return Result();
        foreach (string simulated in simulatedPseudoLocales ?? [])
            if (Array.Find(Ramf2PseudoLocalesV5.Supported, supported => string.Equals(supported, simulated, StringComparison.OrdinalIgnoreCase)) is { } tag &&
                !manifest.PseudoLocales.Exists(pseudo => string.Equals(pseudo.Tag, tag, StringComparison.OrdinalIgnoreCase)) &&
                !manifest.Locales.Exists(locale => string.Equals(locale.Tag, tag, StringComparison.OrdinalIgnoreCase)))
                manifest.PseudoLocales.Add(new LocaleModel(tag, null, manifest.DefaultLocaleSpan, manifest.DefaultLocaleSpan));
        JsonValue config = parsed.Root!;
        var markup = new Ramf2ProjectMarkupV5(config, project, diagnostics);
        if (Failed()) return Result();
        if (manifest.PseudoLocales.Count != 0)
        {
            // A pseudo-locale is generated from the base sources; files of its own would be ambiguous in a development
            // build and, in a release build of a catalog that discovers its locales, would ship as a real locale.
            foreach (TranslationSource source in sources)
                foreach (LocaleModel pseudo in manifest.PseudoLocales)
                    if (IsLocaleSource(source.Path, pseudo.Tag))
                        diagnostics.Add("RAXTR0004", TranslationDiagnosticSeverity.Error, "Pseudo-locale '" + pseudo.Tag + "' is generated; remove its source '" + source.Path + "'.", project, pseudo.Span);
            if (Failed()) return Result();
        }
        if (pseudoLocales && manifest.PseudoLocales.Count != 0)
        {
            sources = Ramf2PseudoLocalesV5.Synthesize(sources, manifest.DefaultLocale, manifest.PseudoLocales.Select(static pseudo => pseudo.Tag).ToArray(), options);
            if (manifest.Locales.Count != 0)
                foreach (LocaleModel pseudo in manifest.PseudoLocales)
                    manifest.Locales.Add(new(pseudo.Tag, manifest.DefaultLocale, pseudo.Span, pseudo.Span));
        }
        var discovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // A relaxed compile (review fingerprints) applies no validation policy; a base-locale-only one also reads no translation.
        if (options.RelaxedValidation || options.BaseLocaleOnly) manifest.Relaxed = true;
        var extracted = ReadRamf2ProjectSourcesV5(project, sources, units, config, discovered, diagnostics, options, cancellationToken,
            options.BaseLocaleOnly ? manifest.DefaultLocale : null, context);
        var overlayExtracted = overlaySources is null ? new List<Ramf2ProjectSourceV5>() : ReadRamf2OverlaySourcesV5(overlaySources, diagnostics, options, cancellationToken);
        if (discovered.Count > options.MaximumLocalesPerCatalog)
            diagnostics.Add("RAXTR0022", TranslationDiagnosticSeverity.Error, "Locale count exceeds the configured limit.", project, manifest.DefaultLocaleSpan);
        if (manifest.Locales.Count == 0)
        {
            foreach (string locale in discovered.Order(StringComparer.Ordinal))
                manifest.Locales.Add(new(locale, locale == manifest.DefaultLocale ? null : manifest.DefaultLocale, new(0, 0), new(0, 0)));
            if (sources.Length == 0) manifest.Locales.Add(new(manifest.DefaultLocale, null, manifest.DefaultLocaleSpan, manifest.DefaultLocaleSpan));
        }
        ValidateFallbackGraph(manifest, diagnostics);
        if (sources.Length != 0 && !discovered.Contains(manifest.DefaultLocale))
            diagnostics.Add("RAXTR0009", TranslationDiagnosticSeverity.Error, "The base locale has no translation sources.", project, manifest.DefaultLocaleSpan);
        var locales = manifest.Locales.OrderBy(locale => locale.Tag, StringComparer.Ordinal).ToArray();
        var declaredLocales = locales.Select(locale => locale.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string locale in discovered)
            if (!declaredLocales.Contains(locale)) diagnostics.Add("RAXTR0004", TranslationDiagnosticSeverity.Error, "Document locale '" + locale + "' is not declared.", project, config.Span);
        // Keys each locale declares, compiled or not: a message that failed to compile has reported
        // its own error, so RAXTR0010 and RAXTR0011 do not report it again as missing or extra.
        var declaredKeys = locales.ToDictionary(locale => locale.Tag, locale => new HashSet<string>(state?.KeyOrder(locale.Tag)?.Sorted.Length ?? 0, StringComparer.Ordinal), StringComparer.OrdinalIgnoreCase);
        var undeclaredKeys = new HashSet<string>(StringComparer.Ordinal);
        // A file's messages are consecutive and share their locale string: its set is looked up once per file.
        string? keysLocale = null; HashSet<string>? localeKeys = null;
        foreach (var source in extracted)
        {
            if (!ReferenceEquals(source.Locale, keysLocale)) { keysLocale = source.Locale; localeKeys = declaredKeys.GetValueOrDefault(source.Locale) ?? undeclaredKeys; }
            localeKeys!.Add(source.Key);
        }
        if (DistinctKeys() > options.MaximumKeysPerCatalog)
            diagnostics.Add("RAXTR0022", TranslationDiagnosticSeverity.Error, "Catalog key count exceeds the configured limit.", project, config.Span);
        // The number of distinct keys in all locales: the largest locale's, and those of the others it lacks.
        int DistinctKeys()
        {
            var largest = undeclaredKeys;
            foreach (var set in declaredKeys.Values) if (set.Count > largest.Count) largest = set;
            var others = new HashSet<string>(StringComparer.Ordinal);
            foreach (var set in declaredKeys.Values.Append(undeclaredKeys))
                if (!ReferenceEquals(set, largest))
                    foreach (string key in set) if (!largest.Contains(key)) others.Add(key);
            return largest.Count + others.Count;
        }
        if (Failed()) return Result();

        var entries = locales.ToDictionary(locale => locale.Tag, locale => new LocaleEntries(state?.KeyOrder(locale.Tag)), StringComparer.OrdinalIgnoreCase);
        // RAXTR0010 points at the locale's grouped file beside the base-locale file of the message.
        var groupedFiles = new Dictionary<string, TranslationSource>(StringComparer.OrdinalIgnoreCase);
        TranslationSource? previousFile = null;
        foreach (var source in extracted)
        {
            // Once per file: a file's messages are consecutive.
            if (ReferenceEquals(source.Source, previousFile)) continue;
            previousFile = source.Source;
            if (TranslationCatalogFormats.IsResourceSource(source.Source.Path))
                groupedFiles.TryAdd(ProjectDirectory(source.Source.Path) + "\0" + source.Locale, source.Source);
        }
        // The suggestions of RAXTR0011, needed only when a locale defines a key the base locale lacks.
        string[]? baseKeys = null;
        string[] BaseKeys() => baseKeys ??= extracted.Where(source => source.Locale == manifest.DefaultLocale).Select(source => source.Logical).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        // The base messages that compiled, added in the same sequence as the base locale's entries: the same key order.
        var canonical = new LocaleEntries(state?.KeyOrder(manifest.DefaultLocale));
        var extras = new SortedDictionary<string, Ramf2ProjectEntryV5>(StringComparer.Ordinal);
        // Lowering a message depends on that message (and, for a translation, its base-locale inputs) only: it runs in
        // parallel, and its results are applied in source order, as a sequential compile applies them.
        var baseSources = extracted.Where(source => source.Locale == manifest.DefaultLocale).ToArray();
        var baseLowered = CompilerParallel.Map(baseSources.Length, index => CompiledFor(baseSources[index], null) is null ? LowerSource(baseSources[index], null) : null, cancellationToken);
        var baseEntries = entries[manifest.DefaultLocale];
        for (int index = 0; index < baseSources.Length; index++)
            if (Compile(baseSources[index], null, baseLowered[index]) is { } entry) { canonical.Add(baseSources[index].Key, entry); baseEntries.Add(baseSources[index].Key, entry); }
        var translationSources = extracted.Where(source => source.Locale != manifest.DefaultLocale).ToArray();
        // A translation of a base-locale key is lowered against that key's inputs, known now; one of an extra key waits
        // for the first locale that defines the key (below).
        var translationLowered = CompilerParallel.Map(translationSources.Length, index =>
            canonical.TryGetValue(translationSources[index].Key, out var origin) && CompiledFor(translationSources[index], origin.Linked.Message.Inputs) is null
                ? (Inputs: origin.Linked.Message.Inputs, Result: LowerSource(translationSources[index], origin.Linked.Message.Inputs)) : default,
            cancellationToken);
        string? tableLocale = null; LocaleEntries? table = null;
        for (int translationIndex = 0; translationIndex < translationSources.Length; translationIndex++)
        {
            var source = translationSources[translationIndex];
            cancellationToken.ThrowIfCancellationRequested();
            canonical.TryGetValue(source.Key, out var origin);
            // A base message that failed to compile reported its own error; the key is not extra.
            if (origin is null && manifest.Policy(source.Locale, ValidationMembers.ExtraLocaleKeys) != TranslationPolicy.Allow && !declaredKeys[manifest.DefaultLocale].Contains(source.Key))
            {
                string logical = source.Logical;
                string? suggestion = SuggestKey(logical, BaseKeys());
                AddPolicyDiagnostic("RAXTR0011", manifest.Policy(source.Locale, ValidationMembers.ExtraLocaleKeys), "Locale '" + source.Locale + "' defines '" + logical + "', which base locale '" + manifest.DefaultLocale + "' does not define." +
                    (suggestion is null ? "" : " Did you mean '" + suggestion + "'?"), source.Source, new(source.Node.NameLocation.StartByte, source.Node.NameLocation.LengthBytes), diagnostics);
            }
            if (origin is null) extras.TryGetValue(source.Key, out origin);
            var callerInputs = origin?.Linked.Message.Inputs;
            var lowered = translationLowered[translationIndex];
            if (Compile(source, callerInputs, lowered.Result is not null && ReferenceEquals(lowered.Inputs, callerInputs) ? lowered.Result : null) is { } entry)
            {
                if (!ReferenceEquals(source.Locale, tableLocale)) { tableLocale = source.Locale; table = entries[source.Locale]; }
                table!.Add(source.Key, entry);
                if (!canonical.ContainsKey(source.Key)) extras.TryAdd(source.Key, entry);
            }
        }

        // The document profile: the base locale (or the first locale of an extra key) infers
        // the content kind; every other locale is checked against it and normalized.
        var profiles = new Dictionary<Ramf2ProjectEntryV5, Ramf2DocumentAnalysisV5>(extracted.Count, ReferenceEqualityComparer.Instance);
        var kinds = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in canonical.ToArray()) if (Profile(pair.Value, null, baseEntries) is var profiledEntry && !ReferenceEquals(profiledEntry, pair.Value)) canonical[pair.Key] = profiledEntry;
        foreach (var pair in extras.ToArray()) extras[pair.Key] = Profile(pair.Value, null, entries[pair.Value.Source.Locale]);
        foreach (var locale in entries.Values)
            foreach (string key in locale.Order)
                if (locale[key] is var entry && !profiles.ContainsKey(entry)) Profile(entry, kinds[key], locale);

        var contracts = new List<Ramf2MessageContractV5>();
        foreach (var pair in canonical)
        {
            IReadOnlyDictionary<string, Ramf2SlotV5> requirements;
            if (pair.Value.Source.Memo is not { } baseMemo) requirements = markup.Requirements(pair.Key, pair.Value.Linked, pair.Value.Source.Node.NameLocation, diagnostics);
            else
            {
                if (baseMemo.Required is not { } required || !ReferenceEquals(required.Origin, pair.Value))
                {
                    IReadOnlyDictionary<string, Ramf2SlotV5>? computed = null;
                    var reported = Capture(() => computed = markup.Requirements(pair.Key, pair.Value.Linked, pair.Value.Source.Node.NameLocation, diagnostics));
                    baseMemo.Required = required = new(pair.Value, computed!, reported);
                }
                Replay(required.Diagnostics);
                requirements = required.Requirements;
            }
            // The markup names of the key's messages in every locale; most messages have none.
            SortedSet<string>? names = null;
            foreach (var locale in locales)
            {
                if (entries[locale.Tag].TryGetValue(pair.Key, out var translated))
                {
                    // The checks of a translation against its base message depend on the two entries and the key's slot requirements.
                    if (translated.Source.Memo is not { } pairMemo) ValidatePair(pair.Value, translated, requirements);
                    else
                    {
                        if (pairMemo.Paired is not { } paired || (paired.Relaxed && !manifest.Relaxed) || !ReferenceEquals(paired.Translated, translated) ||
                            !((ReferenceEquals(paired.Origin, pair.Value) && ReferenceEquals(paired.Requirements, requirements)) ||
                              (paired.OriginSignature is { } signature && signature == OriginSignature(pair.Value, requirements))))
                        {
                            if (counters is not null) counters.PairsChecked++;
                            var reported = CapturePolicy(() => ValidatePair(pair.Value, translated, requirements));
                            pairMemo.Paired = paired = new(pair.Value, translated, requirements, reported.All, manifest.Relaxed, reported.WithoutPolicy,
                                ReferenceEquals(translated, pair.Value) ? null : OriginSignature(pair.Value, requirements));
                        }
                        ReplayPolicy(paired.Diagnostics, paired.WithoutPolicy);
                    }
                    if (translated.Linked.Names.Count != 0) (names ??= new SortedSet<string>(StringComparer.Ordinal)).UnionWith(translated.Linked.Names);
                }
                // An allowed gap (also every gap of a relaxed or base-locale-only compile) reports nothing: nothing to build.
                else if (locale.Tag != manifest.DefaultLocale && !declaredKeys[locale.Tag].Contains(pair.Key) &&
                    manifest.Policy(locale.Tag, ValidationMembers.TranslationCompleteness) is var completeness && completeness != TranslationPolicy.Allow)
                {
                    string message = "Locale '" + locale.Tag + "' does not translate '" + pair.Value.Source.Logical + "' from base locale '" + manifest.DefaultLocale + "'.";
                    if (groupedFiles.TryGetValue(ProjectDirectory(pair.Value.Source.Source.Path) + "\0" + locale.Tag, out var file))
                        AddPolicyDiagnostic("RAXTR0010", completeness, message, file, new(0, 0), diagnostics, (pair.Key, locale.Tag));
                    else
                        AddPolicyDiagnostic("RAXTR0010", completeness, message, project, locale.Span, diagnostics, (pair.Key, locale.Tag));
                }
            }
            string[] markupNames = names?.ToArray() ?? [];
            // The contract and its readable-name check depend on the base entry, the slots, the markup names and the position.
            if (pair.Value.Source.Memo?.Contracted is { } contracted && ReferenceEquals(contracted.Origin, pair.Value) && ReferenceEquals(contracted.Requirements, requirements) &&
                contracted.Id == contracts.Count && contracted.Names.AsSpan().SequenceEqual(markupNames))
            {
                contracts.Add(contracted.Contract);
                if (contracted.ReadableProblem is { } problem) diagnostics.Add(Ramf2ReadableNamesV1.DiagnosticId, TranslationDiagnosticSeverity.Warning, problem, pair.Value.Source.Node.NameLocation);
                continue;
            }
            contracts.Add(new(contracts.Count, pair.Key, Array.AsReadOnly(pair.Value.Source.Path), pair.Value.Linked.Message.Inputs,
                requirements, markupNames.Length != 0, markupNames, profiles[pair.Value].Kind, profiles[pair.Value].Skeletons));
            // The readable C# surface leaves out a message with a reserved or clashing name;
            // its encoded member stays. Reported by every host because `code` is required.
            string? readable = null;
            if (Ramf2ReadableNamesV1.SupportsClassName(manifest.ClassName) &&
                !Ramf2ReadableNamesV1.TryCreate(manifest.ClassName, contracts[^1], out _, out string? readableProblem))
                diagnostics.Add(Ramf2ReadableNamesV1.DiagnosticId, TranslationDiagnosticSeverity.Warning, readable = readableProblem!, pair.Value.Source.Node.NameLocation);
            if (pair.Value.Source.Memo is { } contractMemo) contractMemo.Contracted = new(pair.Value, requirements, markupNames, contracts.Count - 1, contracts[^1], readable);
        }
        // A reference factory whose readable name is another factory's encoded name keeps its encoded name.
        List<(string Key, string Problem)> referenceProblems;
        if (state?.ReadableReferences is { } readableMemo && SameItems(readableMemo.Contracts, contracts)) referenceProblems = readableMemo.Problems;
        else
        {
            referenceProblems = new List<(string Key, string Problem)>();
            Generation.Ramf2CSharpOutputRendererV5.ReadableReferences(manifest.ClassName, contracts, referenceProblems);
            if (state is not null) state.ReadableReferences = new(contracts.ToArray(), referenceProblems);
        }
        foreach ((string key, string problem) in referenceProblems)
            diagnostics.Add(Ramf2ReadableNamesV1.DiagnosticId, TranslationDiagnosticSeverity.Warning, problem, canonical[key].Source.Node.NameLocation);
        // Allowed extra keys are retained for dynamic consumers, but never add
        // canonical generated API members. Their contracts must still agree.
        var extraContracts = new List<Ramf2MessageContractV5>();
        foreach (var pair in extras)
        {
            var requirements = markup.Requirements(pair.Key, pair.Value.Linked, pair.Value.Source.Node.NameLocation, diagnostics);
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var entry in entries.Values.Where(locale => locale.ContainsKey(pair.Key)).Select(locale => locale[pair.Key]))
            {
                ValidateCallerContract(pair.Value, entry);
                Ramf2ProjectMarkupV5.ValidateSlots(pair.Value.Source.Logical, requirements, entry.Linked, entry.Source.Node.NameLocation, diagnostics);
                if (!ReferenceEquals(entry, pair.Value)) ValidateStructure(pair.Value, entry);
                names.UnionWith(entry.Linked.Names);
            }
            extraContracts.Add(new(-1, pair.Key, Array.AsReadOnly(pair.Value.Source.Path), pair.Value.Linked.Message.Inputs,
                requirements, names.Count != 0, names.ToArray(), profiles[pair.Value].Kind, profiles[pair.Value].Skeletons));
        }
        if (markup.SlotConstraints is { } constraints)
        {
            if (constraints.Kind != JsonKind.Object) Error("markup.slots must be an object.", project, constraints.Span);
            else foreach (var item in constraints.Properties)
            {
                var contract = contracts.FirstOrDefault(contract => contract.Key == item.Name);
                if (contract is null || item.Value.Kind != JsonKind.Object) { Error("Unknown canonical message or invalid slot constraints '" + item.Name + "'.", project, item.Value.Span); continue; }
                foreach (var slot in item.Value.Properties)
                    if (!contract.Slots.ContainsKey(slot.Name)) Error("Unknown source slot '" + slot.Name + "'.", project, slot.Value.Span);
            }
        }
        // Override sources of an application (CompileRamf2OverlayV5): each message is checked against the library's
        // definition of its key and replaces the library's message in its locale; a locale the library lacks is added.
        var overlayKeys = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var overlayAdded = new List<string>();
        if (overlaySources is not null)
        {
            var known = canonical.Values.Concat(extras.Values).Select(entry => entry.Source.Logical).Order(StringComparer.Ordinal).ToArray();
            var byKey = contracts.Concat(extraContracts).ToDictionary(contract => contract.Key, StringComparer.Ordinal);
            var keysByLocale = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            var added = new List<LocaleModel>();
            // The fallback of every added locale is chosen once all of them are known, by the runtimes' rule, so de-CH falls
            // back to an added de whatever the order of the files.
            string[] libraryTags = locales.Select(locale => locale.Tag).Order(StringComparer.Ordinal).ToArray();
            string[] addedTags = overlayExtracted.Where(source => !entries.ContainsKey(source.Locale) && (canonical.ContainsKey(source.Key) || extras.ContainsKey(source.Key)))
                .Select(source => source.Locale).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            string[] candidates = libraryTags.Concat(addedTags).Order(StringComparer.Ordinal).ToArray();
            foreach (string tag in addedTags)
            {
                entries[tag] = new LocaleEntries();
                added.Add(new LocaleModel(tag, AddedLocaleFallback(tag, candidates, libraryTags, manifest.DefaultLocale), default, default));
                overlayAdded.Add(tag);
            }
            foreach (var source in overlayExtracted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string logical = source.Logical;
                if (!canonical.TryGetValue(source.Key, out var origin) && !extras.TryGetValue(source.Key, out origin))
                {
                    string? suggestion = SuggestKey(logical, known);
                    diagnostics.Add("RAXTR0103", TranslationDiagnosticSeverity.Error, "Catalog '" + manifest.Id + "' has no message '" + logical + "' to override." +
                        (suggestion is null ? "" : " Did you mean '" + suggestion + "'?"), source.Source, NameSpan(source));
                    continue;
                }
                var target = entries[source.Locale];
                if (Compile(source, origin.Linked.Message.Inputs) is not { } compiledEntry) continue;
                var entry = Profile(compiledEntry, kinds[source.Key], new LocaleEntries());
                Ramf2MessageContractV5 contract = byKey[source.Key];
                ValidateCallerContract(origin, entry);
                Ramf2ProjectMarkupV5.ValidateSlots(source.Key, contract.Slots, entry.Linked, entry.Source.Node.NameLocation, diagnostics);
                // A message the library formats as plain text (no markup in any of its locales) cannot gain markup: its
                // generated accessor returns a string.
                if (!contract.Structured && entry.Linked.Names.Count != 0)
                    diagnostics.Add("RAXTR0103", TranslationDiagnosticSeverity.Error, "'" + logical + "' is plain text in catalog '" + manifest.Id +
                        "', so its override cannot use markup (" + string.Join(", ", entry.Linked.Names) + ").", source.Source, NameSpan(source));
                ValidateStructure(origin, entry);
                ValidateInputParity(origin, entry);
                ValidateMaxLength(origin, entry);
                target[source.Key] = entry;
                if (!keysByLocale.TryGetValue(source.Locale, out var keys)) keysByLocale[source.Locale] = keys = new SortedSet<string>(StringComparer.Ordinal);
                keys.Add(source.Key);
            }
            foreach (var pair in keysByLocale) overlayKeys[pair.Key] = pair.Value.ToArray();
            locales = locales.Concat(added).OrderBy(locale => locale.Tag, StringComparer.Ordinal).ToArray();
        }
        if (keepLocales is not null)
        {
            var declared = locales.ToDictionary(locale => locale.Tag, StringComparer.OrdinalIgnoreCase);
            string[] available = locales.Select(locale => locale.Tag).Order(StringComparer.Ordinal).ToArray();
            string[] matchable = PseudoLocaleTags.WithoutPseudo(available);
            var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { manifest.DefaultLocale };
            foreach (string requested in keepLocales)
            {
                // The CLI rejects an invalid tag before compiling.
                if (!TryCanonicalizeLocale(requested, out string tag)) continue;
                // The locale the runtimes resolve the application locale to (LocaleNegotiation.Match, the ESM matchLocale): the
                // locale itself, else CLDR likely subtags and parent locales (zh-TW to zh-Hant, sr-ME to sr-Latn, en-GB to
                // en-001), else a truncation with the same likely script, never a pseudo-locale for another tag. A subset that
                // keeps it resolves to it too.
                string? current = declared.ContainsKey(tag) ? tag : CldrLocales.Match(tag, matchable) ?? CldrLocales.Truncate(tag, matchable);
                // The locale and its fallback chain; the graph was validated, the bound only guards against a cycle.
                for (int hops = 0; current is not null && hops <= locales.Length && declared.TryGetValue(current, out var model); hops++)
                {
                    kept.Add(model.Tag);
                    current = model.Fallback;
                }
            }
            locales = locales.Where(locale => kept.Contains(locale.Tag)).ToArray();
            foreach (string key in overlayKeys.Keys.Where(key => !kept.Contains(key)).ToArray()) overlayKeys.Remove(key);
            overlayAdded.RemoveAll(locale => !kept.Contains(locale));
        }
        var linkedLocales = new List<Ramf2LocaleV5>();
        var byTag = locales.ToDictionary(locale => locale.Tag, StringComparer.OrdinalIgnoreCase);
        // One translation per entry, shared by its locale and every locale that falls back to it.
        var translations = new Dictionary<Ramf2ProjectEntryV5, Ramf2TranslationV5>(extracted.Count, ReferenceEqualityComparer.Instance);
        Ramf2TranslationV5 TranslationOf(Ramf2ProjectEntryV5 entry)
        {
            // In a session, the entry's memo holds its translation; else one translation per entry for this compile.
            if (entry.Source.Memo?.Translated is { } memo && ReferenceEquals(memo.Entry, entry)) return memo.Translation;
            if (!translations.TryGetValue(entry, out var translation)) translations.Add(entry, translation = entry.Translation);
            return translation;
        }
        // The content-locale checks of a resolved resource depend on the resource only.
        void CheckContentLocale(Ramf2ProjectEntryV5 entry, Ramf2TranslationV5 resource)
        {
            if (entry.Source.Memo is not { } memo) { ValidateContentLocale(resource); return; }
            if (memo.Translated is not { } translated || !ReferenceEquals(translated.Entry, entry) || !ReferenceEquals(translated.Translation, resource))
                memo.Translated = translated = new(entry, resource, Capture(() => ValidateContentLocale(resource)));
            Replay(translated.ContentDiagnostics);
        }
        foreach (var locale in locales)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // The locale's entries, then its fallbacks' for the keys it lacks, in key order: a merge of the sorted key lists.
            var chain = new List<LocaleEntries>();
            LocaleModel? current = locale;
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (current is not null && visited.Add(current.Tag))
            {
                chain.Add(entries[current.Tag]);
                current = current.Fallback is not null && byTag.TryGetValue(current.Fallback, out var next) ? next : null;
            }
            var resolvedKeys = new List<string>(chain[0].Order);
            var resolved = new List<Ramf2ProjectEntryV5>(resolvedKeys.Count);
            foreach (string key in resolvedKeys) resolved.Add(chain[0][key]);
            for (int link = 1; link < chain.Count; link++) Merge(resolvedKeys, resolved, chain[link]);
            // Formatters use the resource's content locale, including fallback.
            var resources = new Ramf2TranslationV5[resolved.Count];
            for (int resourceIndex = 0; resourceIndex < resources.Length; resourceIndex++)
            {
                var resource = resources[resourceIndex] = TranslationOf(resolved[resourceIndex]);
                CheckContentLocale(resolved[resourceIndex], resource);
            }
            linkedLocales.Add(new(locale.Tag, locale.Fallback, entries[locale.Tag].Values.Select(TranslationOf).ToArray(), resources));
        }
        // Adds the entries of a fallback whose keys are not resolved yet, keeping the key order (both lists are ordered).
        static void Merge(List<string> keys, List<Ramf2ProjectEntryV5> values, LocaleEntries fallback)
        {
            string[] order = fallback.Order;
            if (keys.Count == 0)
            {
                foreach (string key in order) { keys.Add(key); values.Add(fallback[key]); }
                return;
            }
            // A complete translation has the same keys as its fallback: nothing to add.
            if (keys.Count == order.Length)
            {
                bool same = true;
                for (int index = 0; same && index < order.Length; index++) same = string.Equals(keys[index], order[index], StringComparison.Ordinal);
                if (same) return;
            }
            var mergedKeys = new List<string>(Math.Max(keys.Count, order.Length));
            var mergedValues = new List<Ramf2ProjectEntryV5>(mergedKeys.Capacity);
            int left = 0, right = 0;
            while (left < keys.Count || right < order.Length)
            {
                int comparison = left == keys.Count ? 1 : right == order.Length ? -1 : string.CompareOrdinal(keys[left], order[right]);
                if (comparison <= 0) { mergedKeys.Add(keys[left]); mergedValues.Add(values[left]); left++; if (comparison == 0) right++; }
                else { mergedKeys.Add(order[right]); mergedValues.Add(fallback[order[right]]); right++; }
            }
            keys.Clear(); keys.AddRange(mergedKeys);
            values.Clear(); values.AddRange(mergedValues);
        }
        if (Failed()) return Result();
        // The next compile of the session reuses the key orders while the keys are the same.
        if (state is not null) foreach (var locale in entries) state.SetKeyOrder(locale.Key, locale.Value.KeyOrder);
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var locale in entries.Values)
            foreach (var entry in locale.UnorderedValues)
                if (entry.Linked.Names.Count != 0) usedNames.UnionWith(entry.Linked.Names);
        var usedContracts = new ReadOnlyDictionary<string, Ramf2MarkupContractV5>(new SortedDictionary<string, Ramf2MarkupContractV5>(markup.Contracts.Where(pair => usedNames.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value), StringComparer.Ordinal));
        var canonicalNames = contracts.SelectMany(contract => contract.MarkupNames).ToHashSet(StringComparer.Ordinal);
        var callerMarkup = new ReadOnlyDictionary<string, Ramf2MarkupContractV5>(new SortedDictionary<string, Ramf2MarkupContractV5>(usedContracts.Where(pair => canonicalNames.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value), StringComparer.Ordinal));
        // The contract exports depend on the contracts (memoized per key) and the used markup; a session reuses them while those are the same.
        string[] callerNames = callerMarkup.Keys.ToArray();
        string callerContract;
        if (state?.CallerContract is { } callerMemo && callerMemo.Catalog == manifest.Id && callerMemo.Markup.AsSpan().SequenceEqual(callerNames) && SameItems(callerMemo.Contracts, contracts))
            callerContract = callerMemo.Json;
        else
        {
            // Each message's JSON is reused from the last compile while its contract is the same. Translations' built-in markup is
            // written with its names from before the Runic Artifex rename (rax:strong as the former namespace's strong), so a
            // catalog keeps its contract fingerprint across the rename and references, packs and state that 0.16 persisted
            // stay valid (D096.1). The caller contract is only hashed, never shipped.
            var callerFragments = state is null ? null : new Ramf2ProjectMarkupV5.ExportFragments();
            string callerMarkupJson = Ramf2ProjectMarkupV5.Export(callerMarkup, contracts, null, state?.CallerMarkup, callerFragments, TranslationCatalogFormats.FormerName);
            var messageJson = state is null ? null : new Dictionary<Ramf2MessageContractV5, string>(contracts.Count, ReferenceEqualityComparer.Instance);
            callerContract = CallerContractV5(manifest.Id, contracts, callerMarkupJson, state?.CallerMessages, messageJson);
            if (state is not null)
            {
                state.CallerContract = new(manifest.Id, contracts.ToArray(), callerNames, callerContract);
                state.CallerMarkup = callerFragments;
                state.CallerMessages = messageJson;
            }
        }
        var exported = contracts.Concat(extraContracts).ToArray();
        string[] usedMarkup = usedContracts.Keys.ToArray();
        string markupContract;
        if (state?.MarkupExport is { } exportMemo && exportMemo.Used.AsSpan().SequenceEqual(usedMarkup) && SameItems(exportMemo.Contracts, exported) && SameContentLocales(exportMemo.Locales, linkedLocales))
            markupContract = exportMemo.Json;
        else
        {
            var fragments = state is null ? null : new Ramf2ProjectMarkupV5.ExportFragments();
            markupContract = Ramf2ProjectMarkupV5.Export(usedContracts, exported, linkedLocales, state?.MarkupFragments, fragments);
            if (state is not null) { state.MarkupExport = new(exported, usedMarkup, linkedLocales.ToArray(), markupContract); state.MarkupFragments = fragments; }
        }
        static bool SameItems<T>(IReadOnlyList<T> left, IReadOnlyList<T> right) where T : class
        {
            if (left.Count != right.Count) return false;
            for (int index = 0; index < left.Count; index++) if (!ReferenceEquals(left[index], right[index])) return false;
            return true;
        }
        // The export reads each locale's resolved keys and their content locales only.
        static bool SameContentLocales(IReadOnlyList<Ramf2LocaleV5> left, IReadOnlyList<Ramf2LocaleV5> right)
        {
            if (left.Count != right.Count) return false;
            for (int index = 0; index < left.Count; index++)
            {
                if (left[index].Tag != right[index].Tag) return false;
                IReadOnlyList<Ramf2TranslationV5> before = left[index].ResolvedResources, after = right[index].ResolvedResources;
                if (before.Count != after.Count) return false;
                for (int resource = 0; resource < before.Count; resource++)
                    if (!ReferenceEquals(before[resource], after[resource]) && (before[resource].Key != after[resource].Key || before[resource].ContentLocale != after[resource].ContentLocale)) return false;
            }
            return true;
        }
        return Result(new(manifest.Id, manifest.CodeNamespace, manifest.ClassName, manifest.Visibility, manifest.DefaultLocale,
            manifest.UnsupportedLocale, manifest.MissingKey, contracts.AsReadOnly(), extraContracts.AsReadOnly(), linkedLocales.AsReadOnly(), usedContracts,
            markupContract, HashV5(Encoding.UTF8.GetBytes(callerContract)),
            SourceHashV5(project, overlaySources is null ? sources : sources.Concat(overlaySources).ToArray()))
            {
                Overrides = manifest.Overrides.Select(item => new Ramf2OverrideV5(item.Catalog, item.From)).ToArray(),
                OverlayKeys = overlayKeys,
                OverlayAddedLocales = overlayAdded.ToArray(),
                ReferenceFallbackText = manifest.ReferenceFallbackText,
                BidiIsolation = manifest.BidiIsolation,
                PluralCategoryPolicies = locales.ToDictionary(locale => locale.Tag, locale => manifest.Policy(locale.Tag, ValidationMembers.PluralCategories), StringComparer.Ordinal),
                FormatCurrencies = manifest.FormatCurrencies.Order(StringComparer.Ordinal).ToArray(),
                FormatUnits = manifest.FormatUnits.Order(StringComparer.Ordinal).ToArray(),
                // As declared, also in a relaxed compilation: status reports it for catalogs whose translations are incomplete.
                CompletenessPolicies = locales.ToDictionary(locale => locale.Tag, locale => manifest.DeclaredPolicy(locale.Tag, ValidationMembers.TranslationCompleteness), StringComparer.Ordinal),
            });

        // The semantic lowering of one message, from the syntax its reader read (the same bytes a reparse would read).
        Ramf2SemanticResultV5 LowerSource(Ramf2ProjectSourceV5 source, IReadOnlyList<Ramf2InputV5>? callerInputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // A session memoizes whole compiles per message, so it lowers directly instead of filling the unit's lowering memo.
            if (source.Unit is { } unit && source.Memo is null) return unit.Lower(source.Node.Message!, source.Node.MessageSyntax, callerInputs, cancellationToken);
            var syntax = source.Node.MessageSyntax ?? Mf2SyntaxReader.Read(TranslationSource.Owned(source.Source.Path, Encoding.UTF8.GetBytes(source.Node.Message!)), options, cancellationToken);
            return Ramf2SemanticCompilerV5.Lower(syntax, callerInputs, options, cancellationToken);
        }
        // The memoized compile of a source against these caller inputs (by identity), or null.
        // Equal inputs are as good as the same: a reparsed base file gives its messages new, equal input lists.
        // Replays a memo of the checks that read the validation policies: without the policies' diagnostics in a relaxed compile.
        void ReplayPolicy(TranslationDiagnostic[] all, TranslationDiagnostic[] withoutPolicy)
        {
            if (manifest.Relaxed) { Replay(withoutPolicy); return; }
            Replay(all);
            if (all.Length != withoutPolicy.Length) diagnostics.PolicyReported = true;
        }
        // A full compile does not reuse the memo of a relaxed one (it lacks the policies' diagnostics).
        CompiledMemo? CompiledFor(Ramf2ProjectSourceV5 source, IReadOnlyList<Ramf2InputV5>? callerInputs) =>
            source.Memo?.Compiled is { } memo && (!memo.Relaxed || manifest.Relaxed) && (ReferenceEquals(memo.Inputs, callerInputs) ||
                (memo.Inputs is not null && callerInputs is not null && memo.Inputs.SequenceEqual(callerInputs))) ? memo : null;
        Ramf2ProjectEntryV5? Compile(Ramf2ProjectSourceV5 source, IReadOnlyList<Ramf2InputV5>? callerInputs, Ramf2SemanticResultV5? lowered = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.Memo is not { } memo) return CompileNow(source, callerInputs, lowered);
            if (CompiledFor(source, callerInputs) is not { } compiled)
            {
                Ramf2ProjectEntryV5? entry = null;
                if (counters is not null) counters.MessagesCompiled++;
                var reported = CapturePolicy(() => entry = CompileNow(source, callerInputs, lowered));
                memo.Compiled = compiled = new(callerInputs, entry, reported.All, manifest.Relaxed, reported.WithoutPolicy);
            }
            ReplayPolicy(compiled.Diagnostics, compiled.WithoutPolicy);
            return compiled.Entry;
        }
        Ramf2ProjectEntryV5? CompileNow(Ramf2ProjectSourceV5 source, IReadOnlyList<Ramf2InputV5>? callerInputs, Ramf2SemanticResultV5? lowered)
        {
            Ramf2SemanticResultV5 result = lowered ?? LowerSource(source, callerInputs);
            foreach (var diagnostic in result.Diagnostics)
            {
                int from = source.Node.MessageByteMap[Math.Min(diagnostic.Location.StartByte, source.Node.MessageByteMap.Count - 1)];
                int to = source.Node.MessageByteMap[Math.Min(diagnostic.Location.StartByte + diagnostic.Location.LengthBytes, source.Node.MessageByteMap.Count - 1)];
                diagnostics.Add(diagnostic.Id, diagnostic.Severity, diagnostic.Message, source.Source, new(from, Math.Max(0, to - from)));
            }
            if (result.Message is null) return null;
            ValidateMetadataV5(source.Node, result.Message, diagnostics);
            ValidatePluralCategories(source, result.Message);
            ValidateFormattedBooleans(source, result.Message);
            if (result.Message.Variants.Any(variant => variant.Nodes.Count == 0))
                AddPolicyDiagnostic("RAXTR0021", manifest.Policy(source.Locale, ValidationMembers.EmptyValues), "Resource '" + source.Logical + "' has an empty variant.", source.Source, new(source.Node.NameLocation.StartByte, source.Node.NameLocation.LengthBytes), diagnostics);
            return new(source, markup.Link(result.Message, source.Node.NameLocation, diagnostics));
        }
        Ramf2ProjectEntryV5 Profile(Ramf2ProjectEntryV5 entry, string? expectedKind, LocaleEntries locale)
        {
            Ramf2DocumentAnalysisV5 analysis;
            Ramf2ProjectEntryV5 updated;
            if (entry.Source.Memo is not { } memo)
            {
                analysis = Ramf2DocumentProfileV5.Analyze(entry.Source.Logical, entry.Linked.Message, expectedKind, markup.Contracts, entry.Source.Node.NameLocation, diagnostics);
                updated = WithMessage(entry, analysis.Message);
            }
            else
            {
                if (memo.Profiled is not { } profiled || !ReferenceEquals(profiled.Entry, entry) || profiled.ExpectedKind != expectedKind)
                {
                    Ramf2DocumentAnalysisV5? computed = null;
                    var reported = Capture(() => computed = Ramf2DocumentProfileV5.Analyze(entry.Source.Logical, entry.Linked.Message, expectedKind, markup.Contracts, entry.Source.Node.NameLocation, diagnostics));
                    memo.Profiled = profiled = new(entry, expectedKind, WithMessage(entry, computed!.Message), computed, reported);
                }
                Replay(profiled.Diagnostics);
                analysis = profiled.Analysis;
                updated = profiled.Updated;
            }
            profiles[updated] = analysis;
            kinds.TryAdd(entry.Source.Key, analysis.Kind);
            if (!ReferenceEquals(updated, entry) && locale.TryGetValue(entry.Source.Key, out var current) && ReferenceEquals(current, entry)) locale[entry.Source.Key] = updated;
            return updated;
        }
        // Everything ValidatePair reads from the base entry and the requirements, as text: the logical path, the caller
        // inputs, the slot requirements, the displayed inputs and the @maxLength; null for document content.
        string? OriginSignature(Ramf2ProjectEntryV5 origin, IReadOnlyDictionary<string, Ramf2SlotV5> requirements)
        {
            if (origin.Source.Memo is not { } memo) return null;
            if (memo.Signed is { } signed && ReferenceEquals(signed.Origin, origin) && ReferenceEquals(signed.Requirements, requirements)) return signed.Signature;
            string? signature = null;
            if (profiles[origin].Kind != Ramf2DocumentProfileV5.Document)
            {
                var text = new StringBuilder(origin.Source.Logical).Append('\u0001');
                foreach (var input in origin.Linked.Message.Inputs) text.Append(input.Name).Append('\u0002').Append(input.Type).Append('\u0003');
                text.Append('\u0001');
                foreach (var slot in requirements) text.Append(slot.Key).Append('\u0002').Append(slot.Value.Kind).Append('\u0002').Append(slot.Value.Min.ToString(CultureInfo.InvariantCulture)).Append('\u0002').Append(slot.Value.Max.ToString(CultureInfo.InvariantCulture)).Append('\u0003');
                text.Append('\u0001');
                foreach (string name in DisplayedInputs(origin.Linked.Message)) text.Append(name).Append('\u0003');
                text.Append('\u0001').Append(MaxLengthV5(origin.Source.Node.Properties)?.ToString(CultureInfo.InvariantCulture));
                signature = text.ToString();
            }
            memo.Signed = new(origin, requirements, signature);
            return signature;
        }
        void ValidatePair(Ramf2ProjectEntryV5 origin, Ramf2ProjectEntryV5 translated, IReadOnlyDictionary<string, Ramf2SlotV5> requirements)
        {
            ValidateCallerContract(origin, translated);
            Ramf2ProjectMarkupV5.ValidateSlots(origin.Source.Logical, requirements, translated.Linked, translated.Source.Node.NameLocation, diagnostics);
            if (!ReferenceEquals(translated, origin)) { ValidateStructure(origin, translated); ValidateInputParity(origin, translated); }
            ValidateMaxLength(origin, translated);
        }
        // The entry with its profiled message; the entry itself when profiling left the message as it was.
        static Ramf2ProjectEntryV5 WithMessage(Ramf2ProjectEntryV5 entry, Ramf2MessageV5 message) =>
            ReferenceEquals(message, entry.Linked.Message) ? entry : entry with { Linked = entry.Linked with { Message = message } };
        // Structure is locked (RAXTR0074): every translated document variant must match one of
        // the source skeletons. RAXTR0071 flags a match against a different key tuple's variant.
        void ValidateStructure(Ramf2ProjectEntryV5 origin, Ramf2ProjectEntryV5 translated)
        {
            Ramf2DocumentAnalysisV5 source = profiles[origin], target = profiles[translated];
            if (source.Kind != Ramf2DocumentProfileV5.Document) return;
            var sourceSkeletons = source.Variants.Select(variant => variant.Skeleton).OfType<IReadOnlyList<Ramf2SkeletonNodeV5>>().ToArray();
            for (int index = 0; index < target.Variants.Count; index++)
            {
                if (target.Variants[index].Encoded is not { } encoded) continue;
                if (!source.Variants.Any(variant => variant.Encoded == encoded))
                {
                    var difference = Ramf2DocumentProfileV5.FirstDifference(sourceSkeletons, target.Variants[index].Skeleton!);
                    diagnostics.Add("RAXTR0074", TranslationDiagnosticSeverity.Error, "Translated structure of '" + origin.Source.Logical + "' does not match any source structure (structure is locked); first difference at '" +
                        difference.Path + "': expected " + difference.Expected + ", found " + difference.Found + ".", translated.Source.Node.NameLocation);
                    continue;
                }
                var keys = target.Message.Variants[index].Keys;
                int same = Enumerable.Range(0, source.Message.Variants.Count).FirstOrDefault(candidate => SameKeys(source.Message.Variants[candidate].Keys, keys), -1);
                if (same >= 0 && source.Variants[same].Encoded is { } expected && expected != encoded)
                    diagnostics.Add("RAXTR0071", TranslationDiagnosticSeverity.Warning, "A translated variant of '" + origin.Source.Logical + "' matches the structure of a different source variant, not the one with the same keys; it may have been copied from the wrong variant.", translated.Source.Node.NameLocation);
            }
            static bool SameKeys(IReadOnlyList<Ramf2KeyV5> left, IReadOnlyList<Ramf2KeyV5> right) =>
                left.Count == right.Count && left.Zip(right).All(pair => pair.First.Kind == pair.Second.Kind && (pair.First.Canonical ?? pair.First.Value) == (pair.Second.Canonical ?? pair.Second.Value));
        }
        void ValidateCallerContract(Ramf2ProjectEntryV5 origin, Ramf2ProjectEntryV5 translated)
        {
            foreach (var input in translated.Linked.Message.Inputs)
                if (!origin.Linked.Message.Inputs.Any(expected => expected.Name == input.Name && expected.Type == input.Type))
                    diagnostics.Add("RAXTR0016", TranslationDiagnosticSeverity.Error, "Translation introduces or changes caller input '" + input.Name + "' for '" + origin.Source.Logical + "'.", translated.Source.Node.NameLocation);
        }
        // RAXTR0094/RAXTR0095: plural or ordinal keys checked against the categories of the message's own locale, from
        // the generated CLDR rule metadata that both runtimes select with. A selector position whose keys are all
        // exact numbers (and the catch-all) chose not to use categories and is not checked for missing ones. An
        // integer selector (int64, as `:integer` declares) is checked against the categories integers reach.
        void ValidatePluralCategories(Ramf2ProjectSourceV5 source, Ramf2MessageV5 message)
        {
            TranslationPolicy policy = manifest.Policy(source.Locale, ValidationMembers.PluralCategories);
            if (policy == TranslationPolicy.Allow || message.Selectors.Count == 0 || message.Syntax.Variants.Count != message.Variants.Count) return;
            // A pseudo-locale is synthesized from the base locale's variants; nobody can add the categories its own
            // rules reach, so its plural keys are not checked (the base locale's are).
            if (manifest.PseudoLocales.Any(pseudo => string.Equals(pseudo.Tag, source.Locale, StringComparison.OrdinalIgnoreCase))) return;
            string logical = source.Logical;
            for (int position = 0; position < message.Selectors.Count; position++)
            {
                Ramf2SelectorV5 selector = message.Selectors[position];
                if (selector.Function is not ("plural" or "ordinal")) continue;
                bool ordinal = selector.Function == "ordinal";
                IReadOnlyList<string> categories = Ramf2AuthoringService.PluralCategories(source.Locale, ordinal, selector.Type == "int64");
                bool integer = categories.Count != Ramf2AuthoringService.PluralCategories(source.Locale, ordinal).Count;
                if (categories.Count == 0) continue; // RAXTR0031 reports a locale without rules.
                var used = new SortedSet<string>(StringComparer.Ordinal);
                for (int index = 0; index < message.Variants.Count; index++)
                {
                    Ramf2KeyV5 key = message.Variants[index].Keys[position];
                    if (key.Kind != "literal" || key.Canonical is not null || key.Value is not ("zero" or "one" or "two" or "few" or "many" or "other")) continue;
                    used.Add(key.Value);
                    if (categories.Contains(key.Value)) continue;
                    TextSourceLocation location = message.Syntax.Variants[index].KeySpans[position].Location;
                    AddPolicyDiagnostic("RAXTR0094", policy, "Variant key '" + key.Value + "' of '" + logical + "' is never selected in locale '" + source.Locale + "', whose " +
                        (ordinal ? "ordinal" : "plural") + " categories" + (integer ? " for integers" : "") + " are " + string.Join(", ", categories) + ".", source.Source, MessageSpan(source, location), diagnostics, (source.Key, source.Locale));
                }
                if (used.Count == 0) continue;
                string[] missing = categories.Where(category => category != "other" && !used.Contains(category)).ToArray();
                if (missing.Length != 0)
                    AddPolicyDiagnostic("RAXTR0095", policy, "'" + logical + "' has no variant for the " + (ordinal ? "ordinal" : "plural") + " " + (missing.Length == 1 ? "category " : "categories ") +
                        string.Join(", ", missing) + " of locale '" + source.Locale + "'; " + (missing.Length == 1 ? "it falls" : "they fall") + " to the '*' variant.",
                        source.Source, NameSpan(source), diagnostics, (source.Key, source.Locale));
            }
        }
        // RAXTR0097: a boolean formatted as text prints "true" or "false" in every locale.
        void ValidateFormattedBooleans(Ramf2ProjectSourceV5 source, Ramf2MessageV5 message)
        {
            TranslationPolicy policy = manifest.Policy(source.Locale, ValidationMembers.FormattedBooleans);
            if (policy == TranslationPolicy.Allow) return;
            string[] names = message.Variants.SelectMany(variant => variant.Nodes).OfType<Ramf2ExpressionNodeV5>()
                .Where(node => node.Expression.ValueType == "boolean")
                .Select(node => node.Expression.Operand.Kind is "input" or "local" ? "$" + node.Expression.Operand.Value : "|" + node.Expression.Operand.Value + "|")
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            if (names.Length != 0)
                AddPolicyDiagnostic("RAXTR0097", policy, "'" + source.Logical + "' in locale '" + source.Locale + "' formats the boolean " + string.Join(", ", names) +
                    " as text, which reads 'true' or 'false' in every locale; select on it with .match and write the words in the variants.", source.Source, NameSpan(source), diagnostics, (source.Key, source.Locale));
        }
        // RAXTR0096: an input the base displays that no variant of the translation displays (union over variants).
        void ValidateInputParity(Ramf2ProjectEntryV5 origin, Ramf2ProjectEntryV5 translated)
        {
            TranslationPolicy policy = manifest.Policy(translated.Source.Locale, ValidationMembers.InputParity);
            if (policy == TranslationPolicy.Allow) return;
            SortedSet<string> expected = DisplayedInputs(origin.Linked.Message), actual = DisplayedInputs(translated.Linked.Message);
            string[] dropped = expected.Where(name => !actual.Contains(name)).ToArray();
            if (dropped.Length != 0)
                AddPolicyDiagnostic("RAXTR0096", policy, "The '" + translated.Source.Locale + "' translation of '" + origin.Source.Logical + "' displays " +
                    (dropped.Length == 1 ? "no " : "none of ") + string.Join(", ", dropped.Select(name => "$" + name)) + ", which base locale '" + manifest.DefaultLocale + "' displays.",
                    translated.Source.Source, NameSpan(translated.Source), diagnostics, (origin.Source.Key, translated.Source.Locale));
        }
        // RAXTR0098: the literal text of a variant is longer than @maxLength; placeholder values and markup are not counted.
        void ValidateMaxLength(Ramf2ProjectEntryV5 origin, Ramf2ProjectEntryV5 translated)
        {
            // The base locale's limit is the developer's UI constraint: a translation may only tighten it, and XLIFF
            // export writes the same effective limit (EffectiveMaxLengthV5) as the unit's size restriction.
            if (MaxLengthV5(translated.Source.Node.Properties) is { } own && MaxLengthV5(origin.Source.Node.Properties) is { } baseLimit && own > baseLimit)
                diagnostics.Add("RAXTR0051", TranslationDiagnosticSeverity.Warning, "The '" + translated.Source.Locale + "' @maxLength " + own.ToString(CultureInfo.InvariantCulture) + " of '" +
                    origin.Source.Logical + "' is larger than the limit of " + baseLimit.ToString(CultureInfo.InvariantCulture) + " in base locale '" + manifest.DefaultLocale +
                    "'; a translation can only lower it, so " + baseLimit.ToString(CultureInfo.InvariantCulture) + " applies.", translated.Source.Source, NameSpan(translated.Source));
            TranslationPolicy policy = manifest.Policy(translated.Source.Locale, ValidationMembers.MaxLength);
            if (policy == TranslationPolicy.Allow || EffectiveMaxLengthV5(MaxLengthV5(origin.Source.Node.Properties), MaxLengthV5(translated.Source.Node.Properties)) is not { } limit) return;
            int longest = translated.Linked.Message.Variants.Select(variant => TextLengthV5(variant.Nodes)).DefaultIfEmpty(0).Max();
            if (longest > limit)
                AddPolicyDiagnostic("RAXTR0098", policy, "The '" + translated.Source.Locale + "' text of '" + origin.Source.Logical + "' is " + longest.ToString(CultureInfo.InvariantCulture) +
                    " characters long" + (translated.Linked.Message.Variants.Count > 1 ? " in its longest variant" : "") + ", more than its @maxLength of " + limit.ToString(CultureInfo.InvariantCulture) +
                    "; placeholder values are not counted.", translated.Source.Source, NameSpan(translated.Source), diagnostics, (origin.Source.Key, translated.Source.Locale));
        }
        void ValidateContentLocale(Ramf2TranslationV5 resource)
        {
            foreach (var selector in resource.Message.Selectors)
                if (selector.Function is "plural" or "ordinal" && !SupportsBuiltInPlural(resource.ContentLocale, selector.Function == "ordinal"))
                    diagnostics.Add("RAXTR0031", TranslationDiagnosticSeverity.Error, "The built-in plural registry does not support content locale '" + resource.ContentLocale + "'.", resource.SourceLocation);
            var expressions = resource.Message.Declarations.Select(d => d.Expression).Concat(resource.Message.Variants.SelectMany(v => v.Nodes).OfType<Ramf2ExpressionNodeV5>().Select(n => n.Expression)).ToArray();
            if (expressions.Any(expression => expression.Function == "rax:relative-time") && !SupportsRelativeTime(resource.ContentLocale))
                diagnostics.Add("RAXTR0031", TranslationDiagnosticSeverity.Error, "The built-in relative-time registry does not support content locale '" + resource.ContentLocale + "'.", resource.SourceLocation);
            if (expressions.Any(expression => expression.Function is Ramf2FormatDataV1.CurrencyFunction or Ramf2FormatDataV1.UnitFunction ||
                    expression.Options.Any(option => option.Name == Ramf2FormatDataV1.NotationOption)) && !Ramf2FormatDataV1.Supports(resource.ContentLocale))
                diagnostics.Add("RAXTR0031", TranslationDiagnosticSeverity.Error, "The pinned CLDR currency, unit and compact-notation data does not cover content locale '" + resource.ContentLocale + "'.", resource.SourceLocation);
            // D055.4: a currency or unit chosen at run time comes from the set rax.json declares.
            foreach (var expression in expressions)
            {
                if (expression.Function is not (Ramf2FormatDataV1.CurrencyFunction or Ramf2FormatDataV1.UnitFunction) ||
                    !expression.Options.Any(option => option.Name == expression.Function && option.Value.Kind is "input" or "local")) continue;
                bool currency = expression.Function == Ramf2FormatDataV1.CurrencyFunction;
                if ((currency ? manifest.FormatCurrencies : manifest.FormatUnits).Count == 0)
                    diagnostics.Add("RAXTR0102", TranslationDiagnosticSeverity.Error, "A " + (currency ? "currency" : "unit") + " chosen at run time must come from a declared set: list the " +
                        (currency ? "currencies" : "units") + " it may take in rax.json formats." + (currency ? "currencies" : "units") + ".", resource.SourceLocation);
            }
            // A list value formats with the list patterns even without an explicit :rax:list.
            if (expressions.Any(expression => expression.Function == "rax:list" || expression.ValueType == "list") && !TranslationCapabilityRegistry.SupportsList(resource.ContentLocale))
                diagnostics.Add("RAXTR0031", TranslationDiagnosticSeverity.Error, "The built-in list registry does not support content locale '" + resource.ContentLocale + "'.", resource.SourceLocation);
        }
        void Error(string message, TranslationSource source, ByteSpan span) => diagnostics.Add("RAXTR0062", TranslationDiagnosticSeverity.Error, message, source, span);
    }

    // A location inside the extracted message, mapped back to its source file.
    private static ByteSpan MessageSpan(Ramf2ProjectSourceV5 source, TextSourceLocation location)
    {
        IReadOnlyList<int> map = source.Node.MessageByteMap;
        int from = map[Math.Min(location.StartByte, map.Count - 1)];
        int to = map[Math.Min(location.StartByte + location.LengthBytes, map.Count - 1)];
        return new(from, Math.Max(0, to - from));
    }

    private static ByteSpan NameSpan(Ramf2ProjectSourceV5 source) => new(source.Node.NameLocation.StartByte, source.Node.NameLocation.LengthBytes);

    // The inputs a message displays: those its pattern expressions read, directly or through locals.
    private static SortedSet<string> DisplayedInputs(Ramf2MessageV5 message)
    {
        if (message.Inputs.Count == 0) return new SortedSet<string>(StringComparer.Ordinal);
        var locals = new Dictionary<string, Ramf2ExpressionV5>(StringComparer.Ordinal);
        foreach (Ramf2DeclarationV5 declaration in message.Declarations)
            if (declaration.Kind == "local") locals.TryAdd(declaration.Name, declaration.Expression);
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (Ramf2ExpressionNodeV5 node in message.Variants.SelectMany(variant => variant.Nodes).OfType<Ramf2ExpressionNodeV5>())
        {
            Ramf2ValueV5 operand = node.Expression.Operand;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (operand.Kind == "local" && visited.Add(operand.Value) && locals.TryGetValue(operand.Value, out Ramf2ExpressionV5? local)) operand = local.Operand;
            if (operand.Kind == "input") result.Add(operand.Value);
        }
        return result;
    }

    // The @maxLength of a message's properties, or null when it declares none or an invalid one (RAXTR0051).
    internal static int? MaxLengthV5(IReadOnlyList<string> properties)
    {
        foreach (string property in properties)
        {
            int space = property.IndexOf(' ');
            if ((space < 0 ? property : property.Substring(0, space)) != "maxLength") continue;
            return int.TryParse(space < 0 ? "" : property.Substring(space + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : null;
        }
        return null;
    }

    // The limit a translation is held to: the smaller of the base's and its own @maxLength, either of which may be absent.
    internal static int? EffectiveMaxLengthV5(int? baseLimit, int? translationLimit) =>
        baseLimit is { } a && translationLimit is { } b ? Math.Min(a, b) : baseLimit ?? translationLimit;

    // Unicode code points of the literal text after NFC normalization, as XLIFF's xliff:codepoints profile counts.
    private static int TextLengthV5(IReadOnlyList<Ramf2NodeV5> nodes)
    {
        int length = 0;
        foreach (Ramf2TextV5 text in nodes.OfType<Ramf2TextV5>())
        {
            string normalized = text.Value.Normalize(NormalizationForm.FormC);
            for (int index = 0; index < normalized.Length; index++)
                if (!char.IsLowSurrogate(normalized[index])) length++;
        }
        return length;
    }

    /// <summary>
    /// The entries of one locale by key, enumerated in ordinal key order. A hash table with the key order computed once
    /// per compile, or taken from the previous compile of a session (<see cref="Ramf2LinkState"/>) while the locale's keys
    /// are the same, instead of a sorted tree that every compile rebuilds.
    /// </summary>
    private sealed class LocaleEntries : IEnumerable<KeyValuePair<string, Ramf2ProjectEntryV5>>
    {
        private readonly Dictionary<string, Ramf2ProjectEntryV5> _byKey;
        private readonly Ramf2KeyOrder? _previous;
        private string[]? _order;
        // The keys in the order they were added, and whether that is still the previous compile's sequence so far.
        private readonly List<string> _added;
        private bool _sameSequence;

        internal LocaleEntries(Ramf2KeyOrder? previous = null)
        {
            _previous = previous;
            _byKey = new Dictionary<string, Ramf2ProjectEntryV5>(previous?.Sorted.Length ?? 0, StringComparer.Ordinal);
            _added = new List<string>(previous?.Sorted.Length ?? 0);
            _sameSequence = previous is not null;
        }

        internal int Count => _byKey.Count;
        internal void Add(string key, Ramf2ProjectEntryV5 entry)
        {
            _byKey.Add(key, entry);
            // Unchanged files add the same key strings in the same order: a reference comparison, rarely a string one.
            if (_sameSequence)
            {
                string[] before = _previous!.Added;
                int index = _added.Count;
                _sameSequence = index < before.Length && (ReferenceEquals(before[index], key) || string.Equals(before[index], key, StringComparison.Ordinal));
            }
            _added.Add(key);
            _order = null;
        }

        /// <summary>The key order to keep for the next compile of a session.</summary>
        internal Ramf2KeyOrder KeyOrder => new(_added.ToArray(), Order);
        internal bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out Ramf2ProjectEntryV5 entry) => _byKey.TryGetValue(key, out entry);
        internal bool ContainsKey(string key) => _byKey.ContainsKey(key);
        internal Ramf2ProjectEntryV5 this[string key]
        {
            get => _byKey[key];
            set { if (!_byKey.ContainsKey(key)) _order = null; _byKey[key] = value; }
        }

        /// <summary>The keys in ordinal order.</summary>
        internal string[] Order
        {
            get
            {
                if (_order is not null) return _order;
                if (_previous is { } previous && previous.Sorted.Length == _byKey.Count &&
                    ((_sameSequence && _added.Count == previous.Added.Length) || Array.TrueForAll(previous.Sorted, _byKey.ContainsKey))) return _order = previous.Sorted;
                var keys = new string[_byKey.Count];
                _byKey.Keys.CopyTo(keys, 0);
                Array.Sort(keys, StringComparer.Ordinal);
                return _order = keys;
            }
        }

        /// <summary>The entries in no particular order.</summary>
        internal Dictionary<string, Ramf2ProjectEntryV5>.ValueCollection UnorderedValues => _byKey.Values;

        internal IEnumerable<Ramf2ProjectEntryV5> Values
        {
            get { foreach (string key in Order) yield return _byKey[key]; }
        }

        internal KeyValuePair<string, Ramf2ProjectEntryV5>[] ToArray()
        {
            string[] order = Order;
            var result = new KeyValuePair<string, Ramf2ProjectEntryV5>[order.Length];
            for (int index = 0; index < order.Length; index++) result[index] = new(order[index], _byKey[order[index]]);
            return result;
        }

        public IEnumerator<KeyValuePair<string, Ramf2ProjectEntryV5>> GetEnumerator()
        {
            foreach (string key in Order) yield return new(key, _byKey[key]);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // One node of a file as a compile extracts it: its paths and, for a message, the source the compile links.
    // A group node of a file as a compile extracts it; a message node is extracted as its Ramf2ProjectSourceV5.
    private sealed record Ramf2NodeExtractV5(Ramf2ResourceNode Node, string Logical, string Metadata);

    private static List<Ramf2ProjectSourceV5> ReadRamf2ProjectSourcesV5(TranslationSource project, TranslationSource[] sources,
        IReadOnlyDictionary<TranslationSource, Ramf2SourceUnitV5>? units, JsonValue config, HashSet<string> locales, DiagnosticBag diagnostics, TranslationCompilerOptions options, CancellationToken cancellationToken,
        string? onlyLocale = null, Ramf2LinkContext? context = null)
    {
        string directory = ProjectDirectory(project.Path);
        var mounts = new List<(string Root, string[] Prefix)>();
        JsonProperty? roots = config.Property("sourceRoots");
        if (roots is null) mounts.Add((directory, Array.Empty<string>()));
        else if (roots.Value.Kind != JsonKind.Array || roots.Value.Items.Count == 0) Error("sourceRoots requires a nonempty array of mounts.", project, roots.Value.Span);
        else foreach (var item in roots.Value.Items)
        {
            if (item.Kind != JsonKind.Object) { Error("Invalid source mount.", project, item.Span); continue; }
            ValidateKnownMembers(item, Ramf2MountMembers, project, diagnostics);
            var path = Required(item, "path", JsonKind.String, project, diagnostics);
            var prefix = Required(item, "namespace", JsonKind.Array, project, diagnostics);
            if (path is null || prefix is null) continue;
            if (string.IsNullOrWhiteSpace(path.Value.Text)) { Error("Each source root must declare a non-empty path.", project, path.Value.Span); continue; }
            string root = NormalizeResourceRoot(directory, path.Value.Text!);
            string[] segments = prefix.Value.Items.Select(value => value.Text ?? "").ToArray();
            if (prefix.Value.Items.Any(value => value.Kind != JsonKind.String) || segments.Any(segment => !IsIdentifier(segment))) Error("Mount namespaces require identifier segments.", project, prefix.Value.Span);
            if (mounts.Any(mount => root.StartsWith(mount.Root, StringComparison.OrdinalIgnoreCase) || mount.Root.StartsWith(root, StringComparison.OrdinalIgnoreCase))) Error("Overlapping source roots are not allowed.", project, path.Value.Span);
            mounts.Add((root, segments));
        }
        var result = new List<Ramf2ProjectSourceV5>();
        var portable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var spellings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // Declarations by locale, then logical path (the identity "locale:path" of RAXTR0054).
        var identities = new Dictionary<string, Dictionary<string, (bool Group, string Metadata, TextSourceLocation Location)>>(StringComparer.Ordinal);
        var pathKinds = new Dictionary<string, bool>(StringComparer.Ordinal);
        var generated = new Dictionary<string, string>(StringComparer.Ordinal);
        bool? groupedInput = null;
        // Reading a grouped file depends on its bytes only: every file the loop below reads is read in parallel first.
        var read = CompilerParallel.Map(sources.Length, index =>
        {
            TranslationSource source = sources[index];
            if (!TranslationCatalogFormats.IsResourceSource(source.Path) || (units is not null && units.ContainsKey(source))) return null;
            if (onlyLocale is not null)
            {
                string file = TranslationCatalogFormats.ResourceStem(source.Path[(source.Path.LastIndexOf('/') + 1)..])!;
                if (!TryCanonicalizeLocale(file, out string fileLocale) || !string.Equals(fileLocale, onlyLocale, StringComparison.OrdinalIgnoreCase)) return null;
            }
            return Ramf2ResourceReader.Read(source, options, cancellationToken);
        }, cancellationToken);
        for (int sourceIndex = 0; sourceIndex < sources.Length; sourceIndex++)
        {
            var source = sources[sourceIndex];
            cancellationToken.ThrowIfCancellationRequested();
            // A package's catalog in the other format names its grouped sources .ramf2 (TranslationCatalogFormats).
            bool grouped = TranslationCatalogFormats.IsResourceSource(source.Path);
            bool direct = source.Path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase);
            var matches = (grouped || direct) ? mounts.Where(mount => source.Path.StartsWith(mount.Root, StringComparison.Ordinal)).ToArray() : Array.Empty<(string Root, string[] Prefix)>();
            if ((!grouped && !direct) || matches.Length != 1) { Error("Translation sources must be .mf2 or .ramf2 beneath exactly one source root.", source, new(0, 0)); continue; }
            if (groupedInput is { } prior && prior != grouped)
            {
                Error("A translation project cannot mix direct .mf2 and grouped .ramf2 sources; choose one source representation.", source, new(0, 0));
                continue;
            }
            groupedInput = grouped;
            string currentPath = source.Path;
            while (currentPath.Length != 0)
            {
                if (portable.TryGetValue(currentPath, out string? previous) && previous != currentPath) Error("Case-only source or directory alias conflicts with '" + previous + "'.", source, new(0, 0));
                portable[currentPath] = currentPath;
                int slash = currentPath.LastIndexOf('/'); currentPath = slash < 0 ? "" : currentPath.Substring(0, slash);
            }
            string[] parts = grouped ? source.Path.Substring(matches[0].Root.Length).Split('/') : Array.Empty<string>();
            string spelling;
            string[] namespaceParts;
            string[] directPath = Array.Empty<string>();
            if (grouped)
            {
                spelling = TranslationCatalogFormats.ResourceStem(parts[^1])!;
                namespaceParts = parts.Take(parts.Length - 1).ToArray();
            }
            else
            {
                if (!TryMf2Identity(matches[0].Root, source.Path, out spelling, out string messageId)) { Error("Direct MF2 sources must use '{locale}/{message-id}.mf2' relative to their source root.", source, new(0, 0)); continue; }
                namespaceParts = Array.Empty<string>();
                directPath = new[] { messageId };
            }
            if (!TryCanonicalizeLocale(spelling, out string locale) || namespaceParts.Any(segment => !IsIdentifier(segment)) || directPath.Any(segment => !IsIdentifier(segment))) { Error("Invalid translation locale filename or directory segment.", source, new(0, 0)); continue; }
            if (onlyLocale is not null && !string.Equals(locale, onlyLocale, StringComparison.OrdinalIgnoreCase)) continue;
            if (spellings.TryGetValue(locale, out string? existing) && existing != spelling) Error("Duplicate canonical locale spelling.", source, new(0, 0));
            spellings[locale] = spelling; locales.Add(locale);
            string[] mount = matches[0].Prefix.Concat(namespaceParts).ToArray();
            Ramf2SourceUnitV5? unit = units is not null && units.TryGetValue(source, out var match) ? match : null;
            // A cached compile reuses a file's extracted nodes while the file and the link context (which decides the
            // mounts) are unchanged, so its messages keep their identity and memos from one compile to the next.
            var extract = context is not null && unit is not null ? unit.Extraction(context) as object[] : null;
            IReadOnlyList<Ramf2ResourceNode>? nodes = null;
            if (grouped)
            {
                var resource = unit?.Resource ?? read[sourceIndex] ?? Ramf2ResourceReader.Read(source, options, cancellationToken);
                foreach (var diagnostic in resource.Diagnostics) diagnostics.Add(diagnostic.Id, diagnostic.Severity, diagnostic.Message, diagnostic.Location);
                nodes = resource.Nodes;
            }
            else if (extract is null)
            {
                string? message = unit?.DirectMessage;
                if (message is null)
                {
                    try { message = StrictJsonParser.StrictUtf8.GetString(source.Bytes); }
                    catch (DecoderFallbackException) { Error("MF2 requires valid UTF-8.", source, new(0, 0)); continue; }
                }
                var location = DiagnosticBag.Location(source, new(0, source.Bytes.Length));
                var node = new Ramf2ResourceNode(directPath, message, Array.Empty<string>(), Array.Empty<string>(), location, location,
                    Ramf2ByteMap.Identity(source.Bytes.Length + 1));
                node.MessageSyntax = unit?.DirectSyntax ?? Mf2SyntaxReader.Read(source, options, cancellationToken);
                nodes = new[] { node };
            }
            if (extract is null)
            {
                extract = new object[nodes!.Count];
                for (int index = 0; index < extract.Length; index++)
                {
                    var node = nodes[index];
                    string[] path = mount.Concat(node.Path).ToArray();
                    string logical = string.Join(".", path), metadata = string.Join("\n", node.Comments.Concat(node.Properties));
                    extract[index] = node.IsGroup ? new Ramf2NodeExtractV5(node, logical, metadata)
                        : new Ramf2ProjectSourceV5(string.Join("_", path), path, locale, source, node, unit) { Logical = logical, Metadata = metadata, Memo = context is null ? null : new() };
                }
                if (context is not null && unit is not null) unit.SetExtraction(context, extract);
            }
            if (!identities.TryGetValue(locale, out var localeIdentities)) identities.Add(locale, localeIdentities = new(StringComparer.Ordinal));
            for (int index = 1; index <= mount.Length; index++)
            {
                Register(string.Join(".", mount.Take(index)), true, "", DiagnosticBag.Location(source, new(0, 0)));
            }
            foreach (object item in extract)
            {
                if (item is Ramf2NodeExtractV5 group) { Register(group.Logical, true, group.Metadata, group.Node.NameLocation); continue; }
                var extracted = (Ramf2ProjectSourceV5)item;
                Register(extracted.Logical, false, extracted.Metadata, extracted.Node.NameLocation);
                string key = extracted.Key, logical = extracted.Logical;
                ref string? previous = ref CollectionsMarshal.GetValueRefOrAddDefault(generated, key, out bool generatedBefore);
                if (generatedBefore && previous != logical) diagnostics.Add("RAXTR0018", TranslationDiagnosticSeverity.Error, "Logical path '" + logical + "' collides with '" + previous + "' under canonical underscore keys.", extracted.Node.NameLocation);
                previous = logical;
                result.Add(extracted);
            }
            void Register(string logical, bool group, string metadata, TextSourceLocation location)
            {
                // One lookup per table: the slot is read and written in place.
                ref bool kind = ref CollectionsMarshal.GetValueRefOrAddDefault(pathKinds, logical, out bool seen);
                if (seen && kind != group) diagnostics.Add("RAXTR0054", TranslationDiagnosticSeverity.Error, "Message/group collision for '" + logical + "' across locales.", location);
                kind = group;
                ref var first = ref CollectionsMarshal.GetValueRefOrAddDefault(localeIdentities, logical, out bool declared);
                if (declared && (!group || !first.Group || (metadata.Length != 0 && first.Metadata.Length != 0)))
                {
                    diagnostics.Add("RAXTR0054", TranslationDiagnosticSeverity.Error, "Duplicate declaration '" + locale + ":" + logical + "'; first declaration: " + first.Location + ".", location);
                    diagnostics.Add("RAXTR0054", TranslationDiagnosticSeverity.Error, "Conflicting declaration '" + locale + ":" + logical + "': " + location + ".", first.Location);
                }
                else if (!declared || metadata.Length != 0) first = (group, metadata, location);
            }
        }
        return result;
        void Error(string message, TranslationSource source, ByteSpan span) => diagnostics.Add("RAXTR0052", TranslationDiagnosticSeverity.Error, message, source, span);
    }

    // Override sources are grouped <locale>.ramf2 files whose keys are the library catalog's full logical keys, whatever
    // source roots the library itself uses.
    private static List<Ramf2ProjectSourceV5> ReadRamf2OverlaySourcesV5(TranslationSource[] sources, DiagnosticBag diagnostics,
        TranslationCompilerOptions options, CancellationToken cancellationToken)
    {
        var result = new List<Ramf2ProjectSourceV5>();
        var declared = new Dictionary<string, TextSourceLocation>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string file = source.Path[(source.Path.LastIndexOf('/') + 1)..];
            if (!file.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase) || !TryCanonicalizeLocale(file[..^6], out string locale))
            {
                diagnostics.Add("RAXTR0052", TranslationDiagnosticSeverity.Error, "Override sources must be grouped '<locale>.ramf2' files.", source, new(0, 0));
                continue;
            }
            var resource = Ramf2ResourceReader.Read(source, options, cancellationToken);
            foreach (var diagnostic in resource.Diagnostics) diagnostics.Add(diagnostic.Id, diagnostic.Severity, diagnostic.Message, diagnostic.Location);
            foreach (var node in resource.Nodes)
            {
                if (node.IsGroup) continue;
                string[] path = node.Path.ToArray();
                string identity = locale + ":" + string.Join(".", path);
                if (declared.TryGetValue(identity, out var first))
                {
                    diagnostics.Add("RAXTR0054", TranslationDiagnosticSeverity.Error, "Duplicate declaration '" + identity + "'; first declaration: " + first + ".", node.NameLocation);
                    continue;
                }
                declared[identity] = node.NameLocation;
                result.Add(new(string.Join("_", path), path, locale, source, node, null));
            }
        }
        return result;
    }

    // The fallback of a locale that override sources add, as both runtimes choose it for an added locale without an explicit
    // fallback (OverlayTranslationProvider in .NET, overlayState in ESM): its nearest CLDR parent among the library's and the
    // added locales (de-CH to an added de or the library's de, es-MX to es-419, zh-TW to zh-Hant, never sr-Latn-RS to a
    // Cyrillic sr), else the library locale CLDR likely subtags match (de-CH to de-DE), else the library's base locale.
    // A pseudo-locale (en-XA, ar-XB) is never chosen. Generated code passes it explicitly, so the runtimes follow this choice.
    internal static string AddedLocaleFallback(string locale, string[] candidates, string[] libraryLocales, string defaultLocale)
    {
        candidates = PseudoLocaleTags.WithoutPseudo(candidates);
        libraryLocales = PseudoLocaleTags.WithoutPseudo(libraryLocales);
        return CldrLocales.NearestParent(locale, candidates) ??
            CldrLocales.Match(locale, libraryLocales) ?? CldrLocales.Truncate(locale, libraryLocales) ??
            defaultLocale;
    }

    private static string NormalizeResourceRoot(string directory, string path)
    {
        string combined = path.StartsWith('/') ? path : directory + path;
        var segments = new List<string>();
        foreach (string part in combined.Replace('\\', '/').Split('/'))
        {
            if (part == "." || part.Length == 0) continue;
            if (part == ".." && segments.Count > 0 && segments[^1] != "..") segments.RemoveAt(segments.Count - 1);
            else segments.Add(part);
        }
        return (combined.StartsWith('/') ? "/" : "") + string.Join("/", segments) + (segments.Count == 0 ? "" : "/");
    }

    // "@param $name - description" (the dash is optional) by NFC input name; null when the entry documents none.
    private static Dictionary<string, string>? ParameterDescriptionsV5(IReadOnlyList<string> properties)
    {
        Dictionary<string, string>? result = null;
        foreach (string property in properties)
        {
            if (!property.StartsWith("param ", StringComparison.Ordinal)) continue;
            string value = property.Substring("param ".Length).Trim();
            if (!value.StartsWith('$')) continue;
            string[] parts = value.Split(' ', 2);
            string name = parts[0].Substring(1).Normalize(NormalizationForm.FormC), description = parts.Length < 2 ? "" : parts[1].Trim();
            if (description.StartsWith('-')) description = description.Substring(1).Trim();
            if (name.Length != 0 && description.Length != 0) (result ??= new Dictionary<string, string>(StringComparer.Ordinal))[name] = description;
        }
        return result;
    }

    private static void ValidateMetadataV5(Ramf2ResourceNode node, Ramf2MessageV5 message, DiagnosticBag diagnostics)
    {
        foreach (string property in node.Properties)
        {
            int space = property.IndexOf(' '); string name = space < 0 ? property : property.Substring(0, space);
            string value = space < 0 ? "" : property.Substring(space + 1).Trim();
            if (name == "param")
            {
                string parameter = value.Split(' ', 2)[0].TrimStart('$').Normalize(NormalizationForm.FormC);
                if (!value.StartsWith('$') || !message.Inputs.Any(input => input.Name == parameter)) Error("@param must document an existing caller input.");
            }
            else if (name == "maxLength")
            {
                if (MaxLengthV5(new[] { property }) is null) Error("@maxLength must be a positive whole number of characters, such as @maxLength 40.");
                else if (node.Properties.Count(item => item == "maxLength" || item.StartsWith("maxLength ", StringComparison.Ordinal)) > 1) Error("@maxLength may appear only once per message.");
            }
            else if (name == "example")
            {
                try
                {
                    using var example = JsonDocument.Parse(value);
                    if (example.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
                    var items = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var item in example.RootElement.EnumerateObject())
                        if (!items.TryAdd(item.Name.Normalize(NormalizationForm.FormC), item.Value)) throw new JsonException();
                    if (items.Count != message.Inputs.Count) throw new JsonException();
                    foreach (var input in message.Inputs)
                    {
                        if (!items.TryGetValue(input.Name, out var item)) throw new JsonException();
                        bool valid = input.Type switch
                        {
                            "int64" => item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out _),
                            "decimal" => item.ValueKind == JsonValueKind.Number && Ramf2DecimalV5.TryCanonicalize(item.GetRawText(), out _),
                            "boolean" => item.ValueKind is JsonValueKind.True or JsonValueKind.False,
                            "list" => item.ValueKind == JsonValueKind.Array && item.EnumerateArray().All(element => element.ValueKind == JsonValueKind.String),
                            _ => item.ValueKind == JsonValueKind.String,
                        };
                        if (!valid) throw new JsonException();
                    }
                }
                catch (JsonException) { Error("@example must be a JSON object matching the message caller inputs."); }
            }
        }
        void Error(string message) => diagnostics.Add("RAXTR0051", TranslationDiagnosticSeverity.Error, message, node.NameLocation);
    }

    private static string SourceHashV5(TranslationSource project, TranslationSource[] sources)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Add(Encoding.UTF8.GetBytes(Ramf2ProjectV5.Profile));
        Add(project.Bytes);
        string directory = ProjectDirectory(project.Path);
        foreach (var source in sources)
        {
            Add(Encoding.UTF8.GetBytes(source.Path.StartsWith(directory, StringComparison.Ordinal) ? source.Path.Substring(directory.Length) : source.Path));
            Add(source.Bytes);
        }
        return "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
        void Add(byte[] value)
        {
            hash.AppendData(Encoding.ASCII.GetBytes(value.Length.ToString(CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(value);
        }
    }
    private static string HashV5(byte[] bytes) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
}
