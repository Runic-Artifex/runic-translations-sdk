using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using RunicArtifex.Translations.Compiler;
using RunicArtifex.Translations.Tooling;
using TUnit.Core;

namespace RunicArtifex.Translations.Tooling.Tests;

internal sealed class ToolingTests
{
    [Test]
    public void SemanticXliffRoundTripsDirectMf2AndReview()
    {
        Ramf2ProjectCompilation compilation = CompileSemantic("hello = Hello", "hello = Hallo", grouped: false);
        string fingerprint = TranslationInterchange.ComputeSourceFingerprints(compilation)["hello"];
        var review = new TranslationInterchangeReview("app",
            [new TranslationInterchangeReviewEntry("hello", "de", TranslationReviewState.Approved, "Ready.", fingerprint)]);

        TranslationXliffExportResult first = Export(compilation, review);
        TranslationXliffExportResult second = Export(compilation, review);
        if (first.Documents.Count != 1 || !first.Documents[0].Bytes.Span.SequenceEqual(second.Documents[0].Bytes.Span) || !first.Report.IsLossless)
            throw new InvalidOperationException("Direct MF2 semantic XLIFF export was not deterministic and lossless.");

        TranslationXliffImportResult imported = TranslationInterchange.ImportXliff21(first.Documents.Single().Bytes);
        TranslationInterchangeReviewEntry importedReview = imported.Review.Entries.Single();
        if (Encoding.UTF8.GetString(imported.Messages.Single().Bytes.Span) != "Hallo\n" ||
            importedReview.State != TranslationReviewState.Approved || importedReview.SourceFingerprint != fingerprint)
            throw new InvalidOperationException("Direct MF2 semantic XLIFF did not round-trip translator text and review evidence.");
    }

    // The review states keep their sidecar spelling: draft, translated, needs-review, approved.
    [Test, DisplayName("review states round-trip with their wire spelling")]
    public void ReviewStatesRoundTripWithTheirWireSpelling()
    {
        (TranslationReviewState State, string Wire)[] states =
        [
            (TranslationReviewState.Draft, "draft"), (TranslationReviewState.Translated, "translated"),
            (TranslationReviewState.NeedsReview, "needs-review"), (TranslationReviewState.Approved, "approved"),
        ];
        if (default(TranslationReviewState) != TranslationReviewState.Draft)
            throw new InvalidOperationException("The default review state must be Draft.");
        foreach ((TranslationReviewState state, string wire) in states)
        {
            var review = new TranslationInterchangeReview("app", [new TranslationInterchangeReviewEntry("hello", "de", state)]);
            byte[] json = TranslationInterchange.ExportReviewJson(review);
            if (!Encoding.UTF8.GetString(json).Contains("\"state\": \"" + wire + "\"", StringComparison.Ordinal) ||
                !Encoding.UTF8.GetString(json).StartsWith("{\n  \"$schema\": \"rax.translations.interchange-review/2\"", StringComparison.Ordinal))
                throw new InvalidOperationException($"{state} was not written as '{wire}': {Encoding.UTF8.GetString(json)}");
            if (TranslationInterchange.ImportReviewJson(json).Entries.Single().State != state)
                throw new InvalidOperationException($"'{wire}' did not read back as {state}.");
        }
        byte[] unknown = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(TranslationInterchange.ExportReviewJson(
            new TranslationInterchangeReview("app", [new TranslationInterchangeReviewEntry("hello", "de", TranslationReviewState.Draft)]))).Replace("\"draft\"", "\"final\"", StringComparison.Ordinal));
        // Version 1 as Runic Translations wrote it before the Runic Artifex rename (D096.4), and under the current prefix.
        foreach (string formerSchema in new[] { "runic.translations.interchange-review/1", "rax.translations.interchange-review/1" })  // rax-rename: keep
        {
            byte[] former = Encoding.UTF8.GetBytes("{\"$schema\":\"" + formerSchema + "\",\"catalog\":\"app\",\"entries\":[{\"key\":\"hello\",\"locale\":\"de\",\"state\":\"approved\",\"sourceFingerprint\":\"sha256:00\"}]}");
            if (TranslationInterchange.ImportReviewJson(former).Entries.Single().State != TranslationReviewState.Approved)
                throw new InvalidOperationException("A " + formerSchema + " file was not read.");
        }
        try { TranslationInterchange.ImportReviewJson(unknown); throw new InvalidOperationException("An unknown review state was accepted."); }
        catch (TranslationInterchangeException exception) when (exception.Code == "REVIEW-INVALID") { }
        try { _ = new TranslationInterchangeReviewEntry("hello", "de", (TranslationReviewState)42); throw new InvalidOperationException("An undefined review state was accepted."); }
        catch (ArgumentOutOfRangeException) { }
    }

    [Test, DisplayName("artifact kinds report their wire spelling and default to Unknown")]
    public void ArtifactKindsReportTheirWireSpelling()
    {
        if (default(ArtifactKind) != ArtifactKind.Unknown) throw new InvalidOperationException("The default artifact kind must be Unknown.");
        ArtifactInspection empty = ArtifactInspector.Inspect(ReadOnlyMemory<byte>.Empty);
        if (empty.Kind != ArtifactKind.Unknown || !empty.ToReport().StartsWith("kind: unknown\n", StringComparison.Ordinal))
            throw new InvalidOperationException("An empty artifact did not report kind unknown: " + empty.ToReport());
        ArtifactInspection malformed = ArtifactInspector.Inspect(Encoding.UTF8.GetBytes("<xliff version=\"2.1\""));
        if (malformed.Kind != ArtifactKind.Xliff || !malformed.ToReport().StartsWith("kind: xliff\n", StringComparison.Ordinal))
            throw new InvalidOperationException("A malformed XLIFF document did not report kind xliff: " + malformed.ToReport());
        TranslationXliffDocument xliff = Export(CompileSemantic("hello = Hello", "hello = Hallo", grouped: false)).Documents.Single();
        if (!ArtifactInspector.Inspect(xliff.Bytes).ToReport().StartsWith("kind: xliff-2.1\n", StringComparison.Ordinal))
            throw new InvalidOperationException("An XLIFF 2.1 document did not report kind xliff-2.1.");
    }

    [Test]
    public void SemanticXliffAcceptsGroupedRamf2()
    {
        Ramf2ProjectCompilation compilation = CompileSemantic("hello = Hello", "hello = Hallo", grouped: true);
        TranslationXliffExportResult exported = Export(compilation);
        if (exported.Documents.Count != 1 || !exported.Report.IsLossless)
            throw new InvalidOperationException("Grouped RAMF2 input did not reach the semantic interchange path.");
    }

    [Test]
    public void SemanticXliffExchangesSelectorMessages()
    {
        const string english = """
            hello =
              .input {$count :integer}
              .match $count
              one {{One item}}
              * {{{$count} items}}
            """;
        const string german = """
            hello =
              .input {$count :integer}
              .match $count
              one {{Ein Element}}
              * {{{$count} Elemente}}
            """;
        TranslationXliffExportResult exported = Export(CompileSemantic(english, german, grouped: false));
        if (!exported.Report.IsLossless || exported.Report.Losses.Any(loss => loss.Code == "XLIFF21-STRUCTURED-MESSAGE"))
            throw new InvalidOperationException("A selector message was reported as structured loss.");
        if (!Encoding.UTF8.GetString(exported.Documents.Single().Bytes.Span).Contains("<unit id=\"hello\">", StringComparison.Ordinal))
            throw new InvalidOperationException("A selector unit was not exported as translatable.");
        // Without the live catalog the file's own codes describe the message.
        TranslationXliffImportResult imported = TranslationInterchange.ImportXliff21(exported.Documents.Single().Bytes);
        if (imported.Units.Single() is not { Outcome: TranslationXliffUnitOutcome.Applied } ||
            !Encoding.UTF8.GetString(imported.Messages.Single().Bytes.Span).EndsWith(".match $count\none {{Ein Element}}\n* {{{$count} Elemente}}\n", StringComparison.Ordinal))
            throw new InvalidOperationException("A selector XLIFF unit was not applied from its own codes: " + imported.Units.Single().Code + " " + imported.Units.Single().Message + " " + string.Join("|", imported.Messages.Select(message => System.Text.Json.JsonSerializer.Serialize(Encoding.UTF8.GetString(message.Bytes.Span)))));
    }

    [Test]
    public void SemanticXliffNamesTheDocumentProfile()
    {
        TranslationXliffExportResult exported = Export(CompileSemantic(
            "notice = {#p}Read this.{/p}\ninline = See {#strong}this{/strong}.",
            "notice = {#p}Lies das.{/p}\ninline = Siehe {#strong}das{/strong}.", grouped: true));
        TranslationInterchangeLoss document = exported.Report.Losses.Single(loss => loss.Location == "/notice");
        TranslationInterchangeLoss inline = exported.Report.Losses.Single(loss => loss.Location == "/inline");
        if (document.Code != "XLIFF21-STRUCTURED-MESSAGE" || !document.SemanticLoss || !document.Message.Contains("document profile", StringComparison.Ordinal) ||
            inline.Code != "XLIFF21-STRUCTURED-MESSAGE" || inline.Message.Contains("document profile", StringComparison.Ordinal))
            throw new InvalidOperationException("The XLIFF loss report does not name the document profile for document messages only.");
        TranslationXliffImportResult imported = TranslationInterchange.ImportXliff21(exported.Documents.Single().Bytes);
        if (imported.Messages.Count != 0 || imported.Units.Count != 2 || imported.Units.Any(unit => unit.Code != "XLIFF21-STRUCTURED-SKIPPED"))
            throw new InvalidOperationException("A document message was imported from the XLIFF text profile.");
    }

    // Profile v3 carries text as text: braces a translator types are literal, and a placeholder can only arrive as
    // one <ph> MF2 expression, so markup or selectors cannot be smuggled in through the target.
    [Test]
    public void XliffTreatsTargetTextAsLiteralAndRefusesMarkupPlaceholders()
    {
        byte[] exported = Export(CompileSemantic("hello = Hello", "hello = Hallo", grouped: false)).Documents.Single().Bytes.ToArray();
        string text = Encoding.UTF8.GetString(exported);
        const string original = "<target>Hallo</target>";
        if (!text.Contains(original, StringComparison.Ordinal))
            throw new InvalidOperationException("The plain XLIFF fixture did not contain the expected target text.");
        TranslationXliffImportResult literal = TranslationInterchange.ImportXliff21(Encoding.UTF8.GetBytes(text.Replace(original, "<target>{{{|Hallo|}}}</target>", StringComparison.Ordinal)));
        if (Encoding.UTF8.GetString(literal.Messages.Single().Bytes.Span) != "\\{\\{\\{|Hallo|\\}\\}\\}\n")
            throw new InvalidOperationException("Braces in XLIFF target text were not escaped as literal MF2 text: " + Encoding.UTF8.GetString(literal.Messages.Single().Bytes.Span));
        TranslationXliffImportResult markup = TranslationInterchange.ImportXliff21(Encoding.UTF8.GetBytes(text.Replace(original, "<target><ph id=\"t1\" equiv=\"{#b}\"/>Hallo</target>", StringComparison.Ordinal)));
        if (markup.Messages.Count != 0 || markup.Units.Single() is not { Outcome: TranslationXliffUnitOutcome.Refused, Code: "XLIFF21-PLACEHOLDER" })
            throw new InvalidOperationException("A markup expression was accepted as a placeholder.");
    }

    [Test]
    public void XliffPreflightSeparatesTextContractAndFreshness()
    {
        Ramf2ProjectCompilation first = CompileSemantic("hello = Hello", "hello = Hallo", grouped: false);
        Ramf2ProjectCompilation changed = CompileSemantic("hello = Hello again", "hello = Hallo", grouped: false);
        object firstPreflight = Preflight(first);
        object changedPreflight = Preflight(changed);
        string caller = first.CallerFingerprint!;
        string changedCaller = changed.CallerFingerprint!;
        string sourceHash = first.SourceHash!;
        string fingerprint = TranslationInterchange.ComputeSourceFingerprints(first)["hello"];
        string freshness = Property<string>(firstPreflight, "SourceFreshness");

        if (!Property<bool>(firstPreflight, "Success") ||
            Property<string>(firstPreflight, "CatalogId") != "app" ||
            Property<string>(firstPreflight, "SourceLocale") != "en" ||
            caller != changedCaller || sourceHash != freshness || fingerprint == caller || fingerprint == sourceHash ||
            fingerprint == TranslationInterchange.ComputeSourceFingerprints(changed)["hello"] ||
            freshness == Property<string>(changedPreflight, "SourceFreshness"))
            throw new InvalidOperationException("XLIFF preflight conflated caller compatibility, source freshness, or the closed text profile.");
    }

    [Test]
    public void XliffRequiresSelectedV5ContractIdentity()
    {
        byte[] exported = Export(CompileSemantic("hello = Hello", "hello = Hallo", grouped: false)).Documents.Single().Bytes.ToArray();
        string metadata = UnitMetadata(exported);
        if (!metadata.Contains("\"executionProfile\":\"ramf2-execution-v2\"", StringComparison.Ordinal) ||
            !metadata.Contains("\"messageGrammarVersion\":5", StringComparison.Ordinal) ||
            !metadata.Contains("\"interchangeProfile\":\"rax.xliff21.closed-text\"", StringComparison.Ordinal) ||
            !metadata.Contains("\"interchangeProfileVersion\":3", StringComparison.Ordinal) ||
            metadata.Contains("schemaVersion", StringComparison.Ordinal) || metadata.Contains("\"layer\"", StringComparison.Ordinal))
            throw new InvalidOperationException("XLIFF metadata did not identify only the selected v5 execution and interchange contracts.");

        RejectContractMutation(exported, "\"ramf2-execution-v2\"", "\"ramf2-execution-v1\"", "XLIFF21-CONTRACT");
        RejectContractMutation(exported, "\"messageGrammarVersion\":5", "\"messageGrammarVersion\":4", "XLIFF21-CONTRACT");
        RejectContractMutation(exported, "\"rax.xliff21.closed-text\"", "\"rax.xliff21.other\"", "XLIFF21-PROFILE");
        RejectContractMutation(exported, "\"interchangeProfileVersion\":3", "\"interchangeProfileVersion\":1", "XLIFF21-PROFILE");
    }

    [Test]
    public void PublicCompilationOverloadsHonorCancellation()
    {
        TranslationSource project = Source("translations/rax.json", """
            {"schemaVersion":1,"catalog":"app","code":{"namespace":"App","className":"Text"},"baseLocale":"en"}
            """);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        AssertCanceled(() => TranslationCompiler.CompileProject(project, [], null, cancellation.Token));
        AssertCanceled(() => TranslationCompiler.CompileMf2Project(project, [], null, cancellation.Token));

        static void AssertCanceled(Action action)
        {
            try { action(); }
            catch (OperationCanceledException) { return; }
            throw new InvalidOperationException("A public compilation overload ignored cancellation.");
        }
    }

    private static void RejectContractMutation(byte[] exported, string before, string after, string code)
    {
        byte[] mutated = ReplaceUnitMetadata(exported, metadata => metadata.Replace(before, after, StringComparison.Ordinal));
        try { _ = TranslationInterchange.ImportXliff21(mutated); }
        catch (TranslationInterchangeException exception) when (exception.Code == code) { return; }
        throw new InvalidOperationException("XLIFF accepted mismatched contract metadata: " + before);
    }

    private static string UnitMetadata(byte[] document)
    {
        string xml = Encoding.UTF8.GetString(document);
        const string marker = "<note category=\"rax:unit\">";
        int start = xml.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int end = xml.IndexOf("</note>", start, StringComparison.Ordinal);
        if (start < marker.Length || end < start) throw new InvalidOperationException("XLIFF unit metadata note is missing.");
        return Encoding.UTF8.GetString(Convert.FromBase64String(xml[start..end]));
    }

    private static byte[] ReplaceUnitMetadata(byte[] document, Func<string, string> mutate)
    {
        string xml = Encoding.UTF8.GetString(document);
        const string marker = "<note category=\"rax:unit\">";
        int start = xml.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int end = xml.IndexOf("</note>", start, StringComparison.Ordinal);
        string replacement = Convert.ToBase64String(Encoding.UTF8.GetBytes(mutate(UnitMetadata(document))));
        return Encoding.UTF8.GetBytes(xml[..start] + replacement + xml[end..]);
    }

    [Test]
    public void ArtifactInspectionRecognizesXliff()
    {
        TranslationXliffDocument xliff = Export(CompileSemantic("hello = Hello", "hello = Hallo", grouped: false)).Documents.Single();
        ArtifactInspection inspection = ArtifactInspector.Inspect(xliff.Bytes);
        if (inspection.Kind != ArtifactKind.Xliff21 || inspection.Catalog != "app" || inspection.Locale != "de" || inspection.Findings.Count != 0)
            throw new InvalidOperationException("Artifact inspection did not recognize the generated XLIFF document.");
    }

    // The package's stable surface: compile, interchange, inspection and scaffolding. The tool's command plumbing,
    // the workspace transactions, the editor state, the MF2 syntax tree and the language service are internal.
    [Test, DisplayName("Tooling exports only the stable compile, interchange, inspection and scaffolding surface")]
    public void ExportsOnlyTheStableSurface()
    {
        string[] expected =
        [
            "RunicArtifex.Translations.Authoring.TranslationAuthoringException",
            "RunicArtifex.Translations.Authoring.TranslationProjectCreationRequest",
            "RunicArtifex.Translations.Authoring.TranslationProjectFile",
            "RunicArtifex.Translations.Authoring.TranslationProjectLocale",
            "RunicArtifex.Translations.Authoring.TranslationProjectPlan",
            "RunicArtifex.Translations.Authoring.TranslationProjectScaffolder",
            "RunicArtifex.Translations.Authoring.TranslationProjectWriter",
            "RunicArtifex.Translations.Compiler.Ramf2ProjectCompilation",
            "RunicArtifex.Translations.Compiler.TextSourceLocation",
            "RunicArtifex.Translations.Compiler.TranslationCompiler",
            "RunicArtifex.Translations.Compiler.TranslationCompilerOptions",
            "RunicArtifex.Translations.Compiler.TranslationDiagnostic",
            "RunicArtifex.Translations.Compiler.TranslationDiagnosticSeverity",
            "RunicArtifex.Translations.Compiler.TranslationSource",
            "RunicArtifex.Translations.Tooling.ArtifactInspection",
            "RunicArtifex.Translations.Tooling.ArtifactInspectionFinding",
            "RunicArtifex.Translations.Tooling.ArtifactInspector",
            "RunicArtifex.Translations.Tooling.ArtifactKind",
            "RunicArtifex.Translations.Tooling.TranslationInterchange",
            "RunicArtifex.Translations.Tooling.TranslationInterchangeException",
            "RunicArtifex.Translations.Tooling.TranslationInterchangeLoss",
            "RunicArtifex.Translations.Tooling.TranslationInterchangeReport",
            "RunicArtifex.Translations.Tooling.TranslationInterchangeReview",
            "RunicArtifex.Translations.Tooling.TranslationInterchangeReviewEntry",
            "RunicArtifex.Translations.Tooling.TranslationMf2Document",
            "RunicArtifex.Translations.Tooling.TranslationReviewState",
            "RunicArtifex.Translations.Tooling.TranslationSourceChangePolicy",
            "RunicArtifex.Translations.Tooling.TranslationXliffDocument",
            "RunicArtifex.Translations.Tooling.TranslationXliffExportResult",
            "RunicArtifex.Translations.Tooling.TranslationXliffImportOptions",
            "RunicArtifex.Translations.Tooling.TranslationXliffImportResult",
            "RunicArtifex.Translations.Tooling.TranslationXliffUnitOutcome",
            "RunicArtifex.Translations.Tooling.TranslationXliffUnitResult",
        ];
        string[] exported = new[] { typeof(TranslationInterchange).Assembly, typeof(TranslationCompiler).Assembly, Assembly.Load("RunicArtifex.Translations.Authoring") }
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Select(type => type.FullName!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (!exported.SequenceEqual(expected))
            throw new InvalidOperationException("The Tooling package exports another surface: " + string.Join(", ", exported.Except(expected)) +
                " added; " + string.Join(", ", expected.Except(exported)) + " missing.");
        if (typeof(TranslationInterchange).Assembly.GetReferencedAssemblies().Any(name => name.Name!.StartsWith("RunicArtifex.CommandLine", StringComparison.Ordinal)))
            throw new InvalidOperationException("RunicArtifex.Translations.Tooling must not reference RunicArtifex.CommandLine.");
    }

    // The harmless level is zero, as in Runic SDK: an uninitialized severity never reads as an error.
    [Test, DisplayName("diagnostic severity orders Information, Warning, Error from zero")]
    public void SeverityIsOrderedFromInformation()
    {
        if (default(TranslationDiagnosticSeverity) != TranslationDiagnosticSeverity.Information ||
            (int)TranslationDiagnosticSeverity.Warning != 1 || (int)TranslationDiagnosticSeverity.Error != 2)
            throw new InvalidOperationException("TranslationDiagnosticSeverity must be Information = 0, Warning = 1, Error = 2.");
    }

    private static Ramf2ProjectCompilation CompileSemantic(string english, string german, bool grouped)
    {
        TranslationSource project = Source("translations/rax.json", """
            {
              "schemaVersion": 1,
              "catalog": "app",
              "code": { "namespace": "App", "className": "Text" },
              "baseLocale": "en",
              "locales": ["en", { "tag": "de", "fallback": "en" }]
            }
            """);
        TranslationSource[] messages = grouped
            ? [Source("translations/en.ramf2", english), Source("translations/de.ramf2", german)]
            : [Source("translations/en/hello.mf2", DirectPattern(english)), Source("translations/de/hello.mf2", DirectPattern(german))];
        Ramf2ProjectCompilation compilation = grouped
            ? TranslationCompiler.CompileProject(project, messages)
            : TranslationCompiler.CompileMf2Project(project, messages);
        if (!compilation.Success)
            throw new InvalidOperationException("Semantic fixture did not compile.");
        if (compilation.CatalogId != "app" || compilation.DefaultLocale != "en" ||
            !compilation.Locales.SequenceEqual(["de", "en"]) ||
            compilation.CallerFingerprint is null || compilation.SourceHash is null ||
            compilation.ExecutionProfile != "ramf2-execution-v2" ||
            compilation.MessageGrammarVersion != 5 ||
            compilation.RuntimeAbiVersion != 5)
            throw new InvalidOperationException("The public compilation result omitted selected contract metadata.");
        return compilation;
    }

    private static string DirectPattern(string source) => source.StartsWith("hello =", StringComparison.Ordinal)
        ? source.Substring("hello =".Length).TrimStart(' ', '\n', '\r')
        : source;

    private static TranslationXliffExportResult Export(Ramf2ProjectCompilation compilation, TranslationInterchangeReview? review = null) =>
        TranslationInterchange.ExportXliff21(compilation, review);

    private static object Preflight(Ramf2ProjectCompilation compilation)
    {
        MethodInfo method = typeof(TranslationInterchange).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == "PreflightXliff21" && candidate.GetParameters().Length == 1 &&
                candidate.GetParameters()[0].ParameterType.IsInstanceOfType(compilation));
        return method.Invoke(null, [compilation]) ?? throw new InvalidOperationException("XLIFF preflight returned no projection.");
    }

    private static T Property<T>(object value, string name) =>
        (T)(value.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(value) ??
            throw new InvalidOperationException("Missing property '" + name + "'."));

    private static TranslationSource Source(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));
}
