using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RunicArtifex.Translations.Tool;
using TUnit.Core;

namespace RunicArtifex.Translations.Build.Tests;

// rax-translations xliff export/import and review mark, on a copy of the corpus project
// specs/translations/corpus/xliff-v3/project.
internal sealed class InterchangeCliTests
{
    private static readonly string Corpus = RepositoryPaths.Resolve("specs", "translations", "corpus", "xliff-v3");

    [Test, DisplayName("CLI xliff import applies a TMS file per unit into .ramf2 and reports the units in its payload")]
    public void XliffImportAppliesPerUnit()
    {
        using TemporaryDirectory temporary = CopyProject();
        ProcessResult dryRun = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", Path.Combine(Corpus, "files", "crowdin.de.xliff"), "--dry-run");
        Assert.Equal(0, dryRun.ExitCode, dryRun.Combined);
        Assert.Contains("dry run: imported de: 3 added, 1 changed, 1 unchanged, 5 skipped, 0 refused.", dryRun.StandardOutput);
        Assert.FileBytesEqual(Path.Combine(Corpus, "project", "de.ramf2"), temporary.Resolve("translations", "de.ramf2"));

        ProcessResult import = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", Path.Combine(Corpus, "files", "crowdin.de.xliff"), "--format", "json");
        Assert.Equal(0, import.ExitCode, import.Combined);
        Assert.FileBytesEqual(Path.Combine(Corpus, "expected", "crowdin.de.ramf2"), temporary.Resolve("translations", "de.ramf2"));
        using JsonDocument envelope = JsonDocument.Parse(import.StandardOutput);
        JsonElement payload = envelope.RootElement.GetProperty("payload");
        PayloadSchemas.Validate(PayloadSchemas.Tool, payload);
        JsonElement interchange = payload.GetProperty("interchange");
        Assert.Equal("import", interchange.GetProperty("operation").GetString());
        Assert.Equal(3, interchange.GetProperty("units").GetProperty("added").GetInt32());
        Assert.Equal(5, interchange.GetProperty("units").GetProperty("skipped").GetInt32());
        Assert.True(interchange.GetProperty("entries").EnumerateArray().Any(entry => entry.GetProperty("key").GetString() == "cart_empty" && entry.GetProperty("code").GetString() == "XLIFF21-UNTRANSLATED"), payload.GetRawText());
        Assert.True(interchange.GetProperty("notices").EnumerateArray().Any(notice => notice.GetProperty("code").GetString() == "XLIFF21-NOTE-IGNORED"), payload.GetRawText());
        Assert.Equal("translations/de.ramf2", interchange.GetProperty("files")[0].GetProperty("path").GetString());

        ProcessResult validate = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.Equal(0, validate.ExitCode, validate.Combined);
    }

    [Test, DisplayName("CLI xliff import refuses single units with a warning and whole documents with RAXTR0092")]
    public void XliffImportRefusals()
    {
        using TemporaryDirectory temporary = CopyProject();
        ProcessResult partial = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", Path.Combine(Corpus, "files", "partial.de.xliff"), "--format", "json");
        Assert.Equal(0, partial.ExitCode, partial.Combined);
        Assert.FileBytesEqual(Path.Combine(Corpus, "expected", "partial.de.ramf2"), temporary.Resolve("translations", "de.ramf2"));
        using (JsonDocument envelope = JsonDocument.Parse(partial.StandardOutput))
            Assert.True(envelope.RootElement.GetProperty("diagnostics").EnumerateArray().Any(diagnostic =>
                diagnostic.GetProperty("code").GetString() == "RAXCLI8216" && diagnostic.GetProperty("message").GetString()!.Contains("cart_checkout_total: XLIFF21-PLACEHOLDER", StringComparison.Ordinal)),
                partial.StandardOutput);

        File.WriteAllText(temporary.Resolve("other.xliff"), File.ReadAllText(Path.Combine(Corpus, "files", "partial.de.xliff")).Replace("<file id=\"shop\"", "<file id=\"other\"", StringComparison.Ordinal), new UTF8Encoding(false));
        ProcessResult other = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", "other.xliff", "--format", "json");
        Assert.Equal(2, other.ExitCode, other.Combined);
        using JsonDocument failure = JsonDocument.Parse(other.StandardOutput);
        Assert.Equal("RAXTR0092", failure.RootElement.GetProperty("fault").GetProperty("code").GetString());
        Assert.True(failure.RootElement.GetProperty("diagnostics").EnumerateArray().Any(diagnostic =>
            diagnostic.GetProperty("code").GetString() == "RAXCLI8215" && diagnostic.GetProperty("message").GetString()!.StartsWith("XLIFF21-CATALOG-MISMATCH", StringComparison.Ordinal)), other.StandardOutput);
        ProcessResult human = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", "other.xliff");
        Assert.Equal(2, human.ExitCode, human.Combined);
        Assert.Contains("XLIFF21-CATALOG-MISMATCH", human.StandardError);
    }

    [Test, DisplayName("CLI review mark, validate RAXTR0090 and xliff export demote stale approvals per unit")]
    public void ReviewFileTracksStaleTranslations()
    {
        using TemporaryDirectory temporary = CopyProject();
        // The corpus review file approved farewell while its source read "Goodbye".
        ProcessResult stale = TestFixture.RunTool(temporary, "validate", "--project", "translations", "--format", "json");
        Assert.Equal(0, stale.ExitCode, stale.Combined);
        using (JsonDocument envelope = JsonDocument.Parse(stale.StandardOutput))
        {
            JsonElement diagnostic = envelope.RootElement.GetProperty("payload").GetProperty("diagnostics").EnumerateArray().Single();
            Assert.Equal("RAXTR0090", diagnostic.GetProperty("code").GetString());
            Assert.Equal("warning", diagnostic.GetProperty("severity").GetString());
            Assert.Equal("translations/de.ramf2", diagnostic.GetProperty("path").GetString());
            Assert.Contains("'farewell'", diagnostic.GetProperty("message").GetString()!);
            TestFixture.AssertReleaseHelpUri(diagnostic.GetProperty("helpUri").GetString(), "RAXTR0090");
        }

        ProcessResult export = TestFixture.RunTool(temporary, "xliff", "export", "--project", "translations", "--output", "xliff", "--format", "json");
        Assert.Equal(0, export.ExitCode, export.Combined);
        Assert.FileBytesEqual(Path.Combine(Corpus, "files", "export.de.xliff"), temporary.Resolve("xliff", "shop.de.xliff"));
        using (JsonDocument envelope = JsonDocument.Parse(export.StandardOutput))
        {
            JsonElement payload = envelope.RootElement.GetProperty("payload");
            PayloadSchemas.Validate(PayloadSchemas.Tool, payload);
            Assert.Equal(1, payload.GetProperty("interchange").GetProperty("units").GetProperty("demoted").GetInt32());
            Assert.Equal("farewell", payload.GetProperty("interchange").GetProperty("entries")[0].GetProperty("key").GetString());
        }

        ProcessResult mark = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "farewell", "--locale", "de", "--state", "approved", "--note", "Checked.");
        Assert.Equal(0, mark.ExitCode, mark.Combined);
        Assert.Contains("marked 1 translation(s) in de as approved; wrote translations/shop.review.json.", mark.StandardOutput);
        Assert.Contains("\"note\": \"Checked.\"", File.ReadAllText(temporary.Resolve("translations", "shop.review.json")));
        ProcessResult current = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.Equal(0, current.ExitCode, current.Combined);
        Assert.False(current.Combined.Contains("RAXTR0090", StringComparison.Ordinal), current.Combined);

        ProcessResult invalid = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "farewell", "--locale", "en", "--state", "approved");
        Assert.Equal(2, invalid.ExitCode, invalid.Combined);
        Assert.Contains("--locale en is not a translated locale", invalid.StandardError);
        ProcessResult state = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "farewell", "--locale", "de", "--state", "final");
        Assert.Equal(2, state.ExitCode, state.Combined);
        Assert.Contains("--state expects draft, translated, needs-review or approved.", state.StandardError);

        // A broken review file is a warning, not a failed validation.
        File.WriteAllText(temporary.Resolve("translations", "shop.review.json"), "{", new UTF8Encoding(false));
        ProcessResult broken = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.Equal(0, broken.ExitCode, broken.Combined);
        Assert.Contains("warning RAXTR0091", broken.StandardError);
    }

    [Test, DisplayName("CLI review mark takes a logical or canonical key, stores the canonical key and suggests the logical form")]
    public void ReviewMarkAcceptsLogicalKeys()
    {
        using TemporaryDirectory temporary = CopyProject();
        string reviewPath = temporary.Resolve("translations", "shop.review.json");
        // The dotted logical key, as validate prints it, is the canonical key cart_empty in the review file.
        ProcessResult mark = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "cart.empty", "--locale", "de", "--state", "approved", "--format", "json");
        Assert.Equal(0, mark.ExitCode, mark.Combined);
        using (JsonDocument envelope = JsonDocument.Parse(mark.StandardOutput))
            Assert.Equal("cart_empty", envelope.RootElement.GetProperty("payload").GetProperty("interchange").GetProperty("entries")[0].GetProperty("key").GetString());
        string review = File.ReadAllText(reviewPath);
        Assert.Contains("\"key\": \"cart_empty\"", review);
        Assert.False(review.Contains("cart.empty", StringComparison.Ordinal), review);

        // Both spellings of one message are one mark.
        ProcessResult both = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "cart_empty", "--key", "cart.empty", "--locale", "de", "--state", "needs-review");
        Assert.Equal(0, both.ExitCode, both.Combined);
        Assert.Contains("marked 1 translation(s) in de as needs-review;", both.StandardOutput);

        // An unknown key names the closest message in its logical form, whichever form was typed.
        foreach (string typo in new[] { "cart.emtpy", "cart_emty" })
        {
            ProcessResult unknown = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", typo, "--locale", "de", "--state", "approved");
            Assert.Equal(2, unknown.ExitCode, unknown.Combined);
            Assert.Contains($"--key {typo} is not a message of catalog 'shop'. Did you mean 'cart.empty'?", unknown.StandardError);
        }

        // RAXTR0090 names the message, and the review mark command it suggests, in the logical form.
        File.WriteAllText(temporary.Resolve("translations", "en.ramf2"),
            File.ReadAllText(temporary.Resolve("translations", "en.ramf2")).Replace("empty = Your cart is empty", "empty = Your cart has no items", StringComparison.Ordinal), new UTF8Encoding(false));
        ProcessResult stale = TestFixture.RunTool(temporary, "validate", "--project", "translations", "--format", "json");
        Assert.Equal(0, stale.ExitCode, stale.Combined);
        using (JsonDocument envelope = JsonDocument.Parse(stale.StandardOutput))
        {
            JsonElement diagnostic = envelope.RootElement.GetProperty("payload").GetProperty("diagnostics").EnumerateArray()
                .Single(item => item.GetProperty("code").GetString() == "RAXTR0090" && item.GetProperty("message").GetString()!.Contains("cart", StringComparison.Ordinal));
            string message = diagnostic.GetProperty("message").GetString()!;
            Assert.Contains("The 'de' translation of 'cart.empty' (needs-review)", message);
            Assert.Contains("review mark --key cart.empty --locale de", message);
        }
        ProcessResult remark = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "cart.empty", "--locale", "de", "--state", "approved");
        Assert.Equal(0, remark.ExitCode, remark.Combined);
        ProcessResult current = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.False(current.Combined.Contains("'cart.empty'", StringComparison.Ordinal), current.Combined);
    }

    [Test, DisplayName("CLI xliff import of a changed source records needs-review with the old fingerprint, or refuses it")]
    public void XliffImportOfChangedSources()
    {
        using TemporaryDirectory temporary = CopyProject();
        string file = Path.Combine(Corpus, "files", "stale-approval.de.xliff");
        ProcessResult refuse = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", file, "--source-changed", "refuse");
        Assert.Equal(0, refuse.ExitCode, refuse.Combined);
        Assert.Contains("refused farewell: XLIFF21-SOURCE-CHANGED", refuse.StandardOutput);

        using TemporaryDirectory second = CopyProject();
        // --source, the spelling of 0.12, still names the document as a hidden alias of --input.
        ProcessResult review = TestFixture.RunTool(second, "xliff", "import", "--project", "translations", "--source", file);
        Assert.Equal(0, review.ExitCode, review.Combined);
        Assert.Contains("1 translation(s) of changed sources were imported as needs-review.", review.StandardOutput);
        Assert.FileBytesEqual(Path.Combine(Corpus, "expected", "stale-approval.de.ramf2"), second.Resolve("translations", "de.ramf2"));
        using (JsonDocument reviewFile = JsonDocument.Parse(File.ReadAllBytes(second.Resolve("translations", "shop.review.json"))))
        {
            Assert.Equal("rax.translations.interchange-review/2", reviewFile.RootElement.GetProperty("$schema").GetString());
            JsonElement farewell = reviewFile.RootElement.GetProperty("entries").EnumerateArray().Single(entry => entry.GetProperty("key").GetString() == "farewell");
            Assert.Equal("needs-review", farewell.GetProperty("state").GetString());
        }
        ProcessResult validate = TestFixture.RunTool(second, "validate", "--project", "translations");
        Assert.Contains("warning RAXTR0090", validate.StandardError);

        ProcessResult help = TestFixture.RunTool(second, "--help");
        Assert.Contains("xliff ", help.StandardOutput);
        Assert.Contains("review ", help.StandardOutput);
        ProcessResult policy = TestFixture.RunTool(second, "xliff", "import", "--project", "translations", "--input", file, "--source-changed", "keep");
        Assert.Equal(2, policy.ExitCode, policy.Combined);
        Assert.Contains("--source-changed expects needs-review or refuse.", policy.StandardError);

        // --input names the document (0.13); help does not list the hidden --source, and the command needs one of them.
        ProcessResult importHelp = TestFixture.RunTool(second, "xliff", "import", "--help");
        Assert.Contains("--input <path>", importHelp.StandardOutput);
        Assert.True(!importHelp.StandardOutput.Contains("--source <path>", StringComparison.Ordinal), importHelp.StandardOutput);
        ProcessResult missing = TestFixture.RunTool(second, "xliff", "import", "--project", "translations");
        Assert.Equal(2, missing.ExitCode, missing.Combined);
        Assert.Contains("xliff import requires --input <path>", missing.StandardError);
        ProcessResult both = TestFixture.RunTool(second, "xliff", "import", "--project", "translations", "--input", file, "--source", file);
        Assert.Equal(2, both.ExitCode, both.Combined);
        Assert.Contains("pass --input only", both.StandardError);
    }

    [Test, DisplayName("CLI review mark and xliff import record the source text beside the version 2 review file; a file without texts keeps working (#225 P20)")]
    public void ReviewWritersRecordTheSourceText()
    {
        using TemporaryDirectory temporary = CopyProject();
        string reviewPath = temporary.Resolve("translations", "shop.review.json");
        string sourcesPath = temporary.Resolve("translations", "shop.review-sources.json");
        // The corpus review file, as Tooling 0.14 wrote it, has no recorded texts: it is read, and its stale approval reported, as before.
        Assert.False(File.Exists(sourcesPath), "The corpus has a companion file.");
        ProcessResult before = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.Equal(0, before.ExitCode, before.Combined);
        Assert.Contains("warning RAXTR0090", before.StandardError);

        ProcessResult mark = TestFixture.RunTool(temporary, "review", "mark", "--project", "translations", "--key", "farewell", "--key", "greeting", "--locale", "de", "--state", "approved");
        Assert.Equal(0, mark.ExitCode, mark.Combined);
        string review = File.ReadAllText(reviewPath);
        Assert.Contains("\"$schema\": \"rax.translations.interchange-review/2\"", review);
        Assert.False(review.Contains("\"source\"", StringComparison.Ordinal), review);
        string farewellFingerprint;
        using (JsonDocument reviewFile = JsonDocument.Parse(review))
            farewellFingerprint = reviewFile.RootElement.GetProperty("entries").EnumerateArray().Single(entry => entry.GetProperty("key").GetString() == "farewell").GetProperty("sourceFingerprint").GetString()!;
        using (JsonDocument sources = JsonDocument.Parse(File.ReadAllBytes(sourcesPath)))
        {
            Assert.Equal("rax.translations.review-sources/1", sources.RootElement.GetProperty("$schema").GetString());
            Assert.Equal("shop", sources.RootElement.GetProperty("catalog").GetString());
            JsonElement[] items = sources.RootElement.GetProperty("sources").EnumerateArray().ToArray();
            Assert.Equal("farewell,greeting", string.Join(',', items.Select(item => item.GetProperty("key").GetString())));
            Assert.Equal(farewellFingerprint, items[0].GetProperty("sourceFingerprint").GetString());
            Assert.Equal("See you soon", items[0].GetProperty("source").GetString());
            Assert.Equal("Hello {$name}!", items[1].GetProperty("source").GetString());
        }

        // The source changes: the entry is stale and the companion still holds the text it was approved for.
        File.WriteAllText(temporary.Resolve("translations", "en.ramf2"),
            File.ReadAllText(temporary.Resolve("translations", "en.ramf2")).Replace("farewell = See you soon", "farewell = See you later", StringComparison.Ordinal), new UTF8Encoding(false));
        ProcessResult stale = TestFixture.RunTool(temporary, "validate", "--project", "translations");
        Assert.Contains("warning RAXTR0090", stale.StandardError);
        Assert.Contains("\"source\": \"See you soon\"", File.ReadAllText(sourcesPath));

        // An XLIFF import records the source the file was translated from, also for a source that changed since export.
        using TemporaryDirectory second = CopyProject();
        ProcessResult import = TestFixture.RunTool(second, "xliff", "import", "--project", "translations", "--input", Path.Combine(Corpus, "files", "stale-approval.de.xliff"));
        Assert.Equal(0, import.ExitCode, import.Combined);
        using (JsonDocument reviewFile = JsonDocument.Parse(File.ReadAllBytes(second.Resolve("translations", "shop.review.json"))))
        using (JsonDocument sources = JsonDocument.Parse(File.ReadAllBytes(second.Resolve("translations", "shop.review-sources.json"))))
        {
            JsonElement farewell = reviewFile.RootElement.GetProperty("entries").EnumerateArray().Single(entry => entry.GetProperty("key").GetString() == "farewell");
            Assert.Equal("needs-review", farewell.GetProperty("state").GetString());
            JsonElement recorded = sources.RootElement.GetProperty("sources").EnumerateArray().Single(item => item.GetProperty("key").GetString() == "farewell");
            Assert.Equal(farewell.GetProperty("sourceFingerprint").GetString(), recorded.GetProperty("sourceFingerprint").GetString());
            Assert.Equal("Goodbye", recorded.GetProperty("source").GetString());
        }
    }

    [Test, DisplayName("CLI xliff import --fail-on refused fails with RAXTR0092 and writes nothing when a unit is refused")]
    public void XliffImportFailOnRefused()
    {
        using TemporaryDirectory temporary = CopyProject();
        string file = Path.Combine(Corpus, "files", "partial.de.xliff");
        ProcessResult strict = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", file, "--fail-on", "refused", "--format", "json");
        Assert.Equal(2, strict.ExitCode, strict.Combined);
        Assert.FileBytesEqual(Path.Combine(Corpus, "project", "de.ramf2"), temporary.Resolve("translations", "de.ramf2"));
        Assert.FileBytesEqual(Path.Combine(Corpus, "project", "shop.review.json"), temporary.Resolve("translations", "shop.review.json"));
        using (JsonDocument envelope = JsonDocument.Parse(strict.StandardOutput))
        {
            JsonElement fault = envelope.RootElement.GetProperty("fault");
            Assert.Equal("RAXTR0092", fault.GetProperty("code").GetString());
            Assert.Contains("--fail-on refused", fault.GetProperty("message").GetString()!);
            JsonElement payload = fault.GetProperty("data").GetProperty("payload");
            PayloadSchemas.Validate(PayloadSchemas.Tool, payload);
            JsonElement interchange = payload.GetProperty("interchange");
            Assert.Equal(1, interchange.GetProperty("units").GetProperty("refused").GetInt32());
            Assert.Equal(0, interchange.GetProperty("files").GetArrayLength());
            Assert.True(envelope.RootElement.GetProperty("diagnostics").EnumerateArray().Any(diagnostic => diagnostic.GetProperty("code").GetString() == "RAXCLI8216"), strict.StandardOutput);
        }

        // Without a refused unit the flag changes nothing.
        ProcessResult clean = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", Path.Combine(Corpus, "files", "crowdin.de.xliff"), "--fail-on", "refused");
        Assert.Equal(0, clean.ExitCode, clean.Combined);
        Assert.FileBytesEqual(Path.Combine(Corpus, "expected", "crowdin.de.ramf2"), temporary.Resolve("translations", "de.ramf2"));
        ProcessResult usage = TestFixture.RunTool(temporary, "xliff", "import", "--project", "translations", "--input", file, "--fail-on", "skipped");
        Assert.Equal(2, usage.ExitCode, usage.Combined);
        Assert.Contains("--fail-on expects refused.", usage.StandardError);
    }

    [Test, DisplayName("CLI xliff import writes nothing when a source changed on disk after it was read")]
    public void XliffImportRefusesConcurrentlyChangedSources()
    {
        using TemporaryDirectory temporary = new();
        string existing = temporary.Resolve("de.ramf2"), added = temporary.Resolve("fr.ramf2");
        File.WriteAllText(existing, "greeting = Hallo\n", new UTF8Encoding(false));
        byte[] read = File.ReadAllBytes(existing);
        // An editor saves the file between the import's compile and its write.
        File.WriteAllText(existing, "greeting = Servus\n", new UTF8Encoding(false));
        InterchangeOperations.SourceWrite[] writes =
        [
            new(existing, "de.ramf2", read, Encoding.UTF8.GetBytes("greeting = Guten Tag\n")),
            new(added, "fr.ramf2", null, Encoding.UTF8.GetBytes("greeting = Bonjour\n")),
        ];
        try { InterchangeOperations.WriteSources(writes); throw new InvalidOperationException("A changed source was overwritten."); }
        catch (InterchangeOperations.SourceChangedException exception) { Assert.Contains("'de.ramf2' changed on disk", exception.Message); }
        Assert.Equal("greeting = Servus\n", File.ReadAllText(existing));
        Assert.False(File.Exists(added), "A file was written although the import failed.");
        Assert.Equal(1, Directory.GetFiles(temporary.Path).Length);

        // A file that appeared since the import read the sources is not replaced either.
        File.WriteAllText(added, "greeting = Salut\n", new UTF8Encoding(false));
        try { InterchangeOperations.WriteSources([new(added, "fr.ramf2", null, Encoding.UTF8.GetBytes("greeting = Bonjour\n"))]); throw new InvalidOperationException("A new source was overwritten."); }
        catch (InterchangeOperations.SourceChangedException) { }
        Assert.Equal("greeting = Salut\n", File.ReadAllText(added));

        InterchangeOperations.WriteSources([new(existing, "de.ramf2", File.ReadAllBytes(existing), Encoding.UTF8.GetBytes("greeting = Guten Tag\n"))]);
        Assert.Equal("greeting = Guten Tag\n", File.ReadAllText(existing));
    }

    private static TemporaryDirectory CopyProject()
    {
        var temporary = new TemporaryDirectory();
        Directory.CreateDirectory(temporary.Resolve("translations"));
        foreach (string file in Directory.GetFiles(Path.Combine(Corpus, "project")))
            File.Copy(file, temporary.Resolve("translations", Path.GetFileName(file)));
        return temporary;
    }
}
