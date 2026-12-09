using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

[Category("ramf2-semantic-v5")]
internal sealed class Ramf2ProjectV5Tests
{
    private static TranslationSource Source(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));
    internal static TranslationSource Project(string extra = "") => Source("translations/rax.json",
        "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\"" + extra + "}");
    private static Ramf2ProjectCompilation Compile(string english, string? german = null, string config = "")
        => TranslationCompiler.CompileRamf2ProjectV5(Project(config), german is null
            ? [Source("translations/en.ramf2", english)] : [Source("translations/en.ramf2", english), Source("translations/de.ramf2", german)]);
    private static Ramf2ProjectV5 Good(string english, string? german = null, string config = "")
    {
        var result = Compile(english, german, config);
        Assert.True(result.Success, Errors(result)); return result.Project!;
    }
    private static string Errors(Ramf2ProjectCompilation result) => string.Join("\n", result.Diagnostics.Select(d => d.Id + ": " + d.Message));
    private static void Bad(string english, string? german = null, string config = "", string? diagnostic = null)
    {
        var result = Compile(english, german, config);
        Assert.True(!result.Success && (diagnostic is null || result.Diagnostics.Any(d => d.Id == diagnostic)), "Unexpected acceptance/diagnostic: " + english + "\n" + german + "\n" + Errors(result));
        Assert.True(result.Project is null, "An invalid v5 project exposed a usable carrier.");
    }
    [Test, DisplayName("RAMF2 selects the semantic contract when profile is omitted")]
    public void Dispatch()
    {
        var project = Project();
        TranslationSource[] sources = [Source("translations/en.ramf2", "hello = Hello {$name}")];
        var selected = TranslationCompiler.CompileRamf2ProjectV5(project, sources);
        Assert.True(selected.Success && selected.Project is not null,
            "Omitted configuration did not select the semantic carrier.");
        TranslationSource[] direct = [Source("translations/en/hello.mf2", "Hello {$name}")];
        var directResult = TranslationCompiler.CompileRamf2ProjectV5(project, direct);
        Assert.True(directResult.Success && directResult.Project!.CanonicalMessages.Single().Key == "hello",
            "Direct MF2 did not normalize into the selected semantic model.");
        var mixed = TranslationCompiler.CompileRamf2ProjectV5(project,
            [Source("translations/en.ramf2", "hello = Hello"), Source("translations/en/other.mf2", "Other")]);
        Assert.True(!mixed.Success && mixed.Diagnostics.Any(diagnostic => diagnostic.Id == "RAXTR0052"),
            "Mixed direct and grouped source representations were accepted.");
        var retiredSelector = TranslationCompiler.CompileRamf2ProjectV5(
            Source("translations/rax.json", "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\",\"executionProfile\":\"ramf2-execution-v1\"}"), sources);
        Assert.True(!retiredSelector.Success,
            "A retired selector was allowed to revive an older contract.");
        Assert.True(selected.Project!.CanonicalMessages.Count == 1, "Selected semantic project did not link.");
    }
    [Test, DisplayName("RAMF2 source extensions are matched case-insensitively")]
    public void ExtensionCase()
    {
        var grouped = TranslationCompiler.CompileRamf2ProjectV5(Project(),
            [Source("translations/en.RAMF2", "hello = Hello")]);
        Assert.True(grouped.Success && grouped.Project!.CanonicalMessages.Single().Key == "hello",
            "Uppercase grouped RAMF2 extension was rejected.\n" + Errors(grouped));

        var direct = TranslationCompiler.CompileRamf2ProjectV5(Project(),
            [Source("translations/en/hello.MF2", "Hello")]);
        Assert.True(direct.Success && direct.Project!.CanonicalMessages.Single().Key == "hello",
            "Uppercase direct MF2 extension was rejected.\n" + Errors(direct));

        var mixed = TranslationCompiler.CompileRamf2ProjectV5(Project(),
            [Source("translations/en.RAMF2", "hello = Hello"), Source("translations/en/other.MF2", "Other")]);
        Assert.True(!mixed.Success && mixed.Diagnostics.Any(diagnostic => diagnostic.Id == "RAXTR0052"),
            "Mixed direct and grouped source representations escaped rejection through uppercase extensions.");
    }
    [Test, DisplayName("RAMF2 v5 canonical multilingual fixture links and executes typed locals")]
    public void Fixture()
    {
        string root = RepositoryPaths.Resolve("specs", "translations", "corpus", "v5-project");
        var project = new TranslationSource("translations/rax.json", File.ReadAllBytes(Path.Combine(root, "rax.json")));
        TranslationSource[] sources = [new("translations/en.ramf2", File.ReadAllBytes(Path.Combine(root, "en.ramf2"))), new("translations/de.ramf2", File.ReadAllBytes(Path.Combine(root, "de.ramf2")))];
        var result = TranslationCompiler.CompileRamf2ProjectV5(project, sources);
        Assert.True(result.Success, Errors(result));
        var linked = result.Project!;
        using var expected = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "expected-contract.json")));
        Assert.Equal(expected.RootElement.GetProperty("keys").GetRawText(), JsonSerializer.Serialize(linked.CanonicalMessages.Select(message => message.Key)));
        var bill = linked.CanonicalMessages.Single(message => message.Key == "account_bill");
        Assert.Equal("count:int64,rate:decimal,用户:string", string.Join(',', bill.Inputs.Select(input => input.Name + ":" + input.Type)));
        Assert.Equal("rax:link", bill.Slots["invoice"].Kind);
        Assert.True(bill.Structured, "Structured output obligation missing.");
        var german = linked.Locales.Single(locale => locale.Tag == "de").ResolvedResources.Single(resource => resource.Key == "account_total");
        var runtime = Ramf2RuntimeV5Tests.Lower(german.Message);
        Assert.Equal("12,50\u00A0%", runtime.Format([new("rate", .125m)], "de"));
        var billRuntime = Ramf2RuntimeV5Tests.Lower(linked.Locales.Single(locale => locale.Tag == "de").ResolvedResources.Single(resource => resource.Key == "account_bill").Message);
        Assert.True(billRuntime.FormatContent([new("count", 2L), new("rate", .125m)], "de").Nodes.Length > 0, "Linked rich message could not execute.");
        var reversed = TranslationCompiler.CompileRamf2ProjectV5(project, sources.Reverse()).Project!;
        Assert.Equal(linked.CallerFingerprint, reversed.CallerFingerprint);
        Assert.Equal(linked.SourceHash, reversed.SourceHash);
        Assert.Equal(linked.MarkupContract, reversed.MarkupContract);
    }
    [Test, DisplayName("RAMF2 v5 target callers inherit canonical carriers and may omit inputs")]
    public void Callers()
    {
        const string english = "x =\n  .input {$count :integer}\n  .input {$unused :string}\n  {{Count {$count} {$unused}}}";
        foreach (string translated in new[] { "x = Anzahl {$count}", "x =\n  .local $n = {$count}\n  {{{$n}}}", "x =\n  .local $n = {$count :number minimumFractionDigits=2}\n  {{{$n}}}", "x =\n  .input {$count}\n  .match $count\n  one {{Ein}}\n  * {{{$count}}}", "x = Fertig" })
        {
            var project = Good(english, translated);
            var message = project.Locales.Single(locale => locale.Tag == "de").DirectResources[0].Message;
            if (message.Inputs.Count != 0) Assert.Equal("int64", message.Inputs[0].Type);
            Ramf2RuntimeV5Tests.Lower(message);
            Assert.Equal(2, project.CanonicalMessages[0].Inputs.Count);
        }
        Bad(english, "x = {$extra}", diagnostic: "RAXTR0016");
        Bad(english, "x = {$count :string}", diagnostic: "RAXTR0065");
        Bad(english, "x =\n  .input {$count :number}\n  {{{$count}}}", diagnostic: "RAXTR0065");
        var normalized = Good("x = {$cafe\u0301}", "x = {$café}");
        Assert.Equal("café", normalized.CanonicalMessages[0].Inputs[0].Name);
    }
    [Test, DisplayName("RAMF2 v5 diagnostics name a message by its logical path; the structured key stays canonical")]
    public void DiagnosticsNameLogicalPaths()
    {
        var input = Compile("common {\n  cancel = Cancel {$name}\n}", "common {\n  cancel = Abbrechen {$extra}\n}");
        TranslationDiagnostic changed = input.Diagnostics.FirstOrDefault(d => d.Id == "RAXTR0016") ?? throw new InvalidOperationException("RAXTR0016: " + Errors(input));
        Assert.True(changed.Message.Contains("for 'common.cancel'", StringComparison.Ordinal) && !changed.Message.Contains("common_cancel", StringComparison.Ordinal), changed.Message);
        var missing = Compile("common {\n  cancel = Cancel\n  save = Save\n}", "common {\n  cancel = Abbrechen\n}");
        TranslationDiagnostic untranslated = missing.Diagnostics.FirstOrDefault(d => d.Id == "RAXTR0010") ?? throw new InvalidOperationException("RAXTR0010: " + Errors(missing));
        Assert.True(untranslated.Message.Contains("'common.save'", StringComparison.Ordinal), untranslated.Message);
        Assert.Equal("common_save", untranslated.MessageKey);
        var empty = Compile("common {\n  cancel = {{}}\n}", config: ",\"validation\":{\"emptyValues\":\"warning\"}");
        string emptyVariant = (empty.Diagnostics.FirstOrDefault(d => d.Id == "RAXTR0021") ?? throw new InvalidOperationException("RAXTR0021: " + Errors(empty))).Message;
        Assert.True(emptyVariant == "Resource 'common.cancel' has an empty variant.", emptyVariant);
    }
    [Test, DisplayName("RAMF2 v5 project composition matches flat split and external mounts")]
    public void Composition()
    {
        var flat = Good("checkout {\n  cart {\n    title = {$name}\n  }\n}");
        var split = TranslationCompiler.CompileRamf2ProjectV5(Project(), [Source("translations/checkout/cart/en.ramf2", "title = {$name}")]);
        var mounted = TranslationCompiler.CompileRamf2ProjectV5(Project(",\"sourceRoots\":[{\"path\":\"../src/shop/i18n\",\"namespace\":[\"checkout\"]}]"), [Source("src/shop/i18n/cart/en.ramf2", "title = {$name}")]);
        var directMounted = TranslationCompiler.CompileRamf2ProjectV5(Project(",\"sourceRoots\":[{\"path\":\"../src/shop/i18n\",\"namespace\":[\"checkout\",\"cart\"]}]"), [Source("src/shop/i18n/en/title.mf2", "{$name}")]);
        Assert.True(split.Success, Errors(split)); Assert.True(mounted.Success, Errors(mounted)); Assert.True(directMounted.Success, Errors(directMounted));
        Assert.Equal(flat.CallerFingerprint, split.Project!.CallerFingerprint);
        Assert.Equal(flat.CallerFingerprint, mounted.Project!.CallerFingerprint);
        Assert.Equal(flat.CallerFingerprint, directMounted.Project!.CallerFingerprint);
        Assert.Equal("checkout.cart.title", string.Join('.', mounted.Project.CanonicalMessages[0].Path));
        Assert.Equal("checkout.cart.title", string.Join('.', directMounted.Project.CanonicalMessages[0].Path));

        var flatKey = Good("a_b = {$name}");
        var nestedKey = Good("a {\n  b = {$name}\n}");
        Assert.Equal(flatKey.CanonicalMessages[0].Key, nestedKey.CanonicalMessages[0].Key);
        Assert.True(Ramf2GeneratedNamesV1.Path(flatKey.CanonicalMessages[0].Path) != Ramf2GeneratedNamesV1.Path(nestedKey.CanonicalMessages[0].Path),
            "Distinct logical paths unexpectedly shared a generated API name.");
        Assert.True(flatKey.CallerFingerprint != nestedKey.CallerFingerprint,
            "The caller fingerprint omitted the logical path used by generated APIs.");
    }
    [Test, DisplayName("RAMF2 v5 project discovery rejects collisions undeclared locales and invalid fallback")]
    public void InvalidProjects()
    {
        foreach (string text in new[] { "a = A\na = B", "a = A\na {\n  b = B\n}", "a_b {\n  c = C\n}\na {\n  b_c = C\n}" }) Bad(text);
        Bad("a {\n  b = A\n}", "a = A", diagnostic: "RAXTR0054");
        Bad("x = X", "x = X", ",\"locales\":[\"en\"]", "RAXTR0004");
        Bad("x = X", "x = X", ",\"locales\":[\"en\",{\"tag\":\"de\",\"fallback\":\"de\"}]");
        Good("a {\n  b = B\n}\na {\n  c = C\n}");
        var duplicate = TranslationCompiler.CompileRamf2ProjectV5(Project(), [Source("translations/en.ramf2", "x = X"), Source("translations/en.ramf2", "y = Y")]);
        Assert.True(!duplicate.Success, "Duplicate paths accepted.");
        var caseAlias = TranslationCompiler.CompileRamf2ProjectV5(Project(), [Source("translations/one/en.ramf2", "x = X"), Source("translations/One/de.ramf2", "x = X")]);
        Assert.True(!caseAlias.Success, "Case-only alias accepted.");
    }

    [Test, DisplayName("RAMF2 v5 locale tags enforce structural BCP 47 extension grammar")]
    public void LocaleTags()
    {
        foreach (string locale in new[] { "en-a", "en-a-b", "en-a-foo-a-bar", "en-US-Latn", "de-1901-1901" })
        {
            Ramf2ProjectCompilation invalid = TranslationCompiler.CompileRamf2ProjectV5(
                Project(",\"locales\":[\"en\",\"" + locale + "\"]"),
                [Source("translations/en.ramf2", "x = X")]);
            Assert.True(!invalid.Success && invalid.Diagnostics.Any(diagnostic => diagnostic.Id == "RAXTR0004"),
                "Invalid locale tag was accepted: " + locale);
        }

        foreach (string locale in new[] { "de-CH-1901", "en-a-foo-b-bar", "en-x-a", "en-9-foo", "zh-cmn-Hans-CN" })
        {
            TranslationSource project = Source("translations/rax.json",
                "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"" + locale + "\"}");
            Ramf2ProjectCompilation valid = TranslationCompiler.CompileRamf2ProjectV5(
                project, [Source("translations/" + locale + ".ramf2", "x = X")]);
            Assert.True(valid.Success, "Valid locale tag was rejected: " + locale + "\n" + Errors(valid));
            Assert.Equal(locale, valid.Project!.DefaultLocale);
        }
    }
    private const string Custom = ",\"markup\":{\"contracts\":[{\"name\":\"app:badge\",\"kind\":\"paired\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{\"amount\":{\"type\":\"number\",\"default\":\"1e2\"},\"enabled\":{\"type\":\"boolean\",\"default\":\"true\"},\"tone\":{\"type\":\"enum\",\"values\":[\"positive\",\"neutral\"],\"default\":\"neutral\"}}}],\"aliases\":{\"badge\":\"app:badge\"}}";
    [Test, DisplayName("RAMF2 v5 markup canonicalizes aliases typed defaults locals and annotations")]
    public void Markup()
    {
        var project = Good("x = {#badge @open=||}Yes{/badge @close}", config: Custom);
        var tags = project.Locales[0].DirectResources[0].Message.Variants[0].Nodes.OfType<Ramf2MarkupV5>().ToArray();
        Assert.Equal("app:badge", tags[0].Name); Assert.Equal("app:badge", tags[1].Name);
        Assert.Equal("number-literal", tags[0].Options[0].Value.Kind); Assert.Equal("100", tags[0].Options[0].Value.Canonical);
        Assert.Equal("close", tags[1].Annotations[0].Name);
        Assert.Equal("100", project.MarkupContracts["app:badge"].Options["amount"].Default);
        using var exported = JsonDocument.Parse(project.MarkupContract);
        Assert.Equal(2, exported.RootElement.GetProperty("version").GetInt32());
        var locals = Good("x =\n  .input {$n :integer}\n  .local $amount = {$n :number}\n  {{{#badge amount=$amount}Yes{/badge}}}", config: Custom);
        Assert.Equal("local", locals.Locales[0].DirectResources[0].Message.Variants[0].Nodes.OfType<Ramf2MarkupV5>().First().Options[0].Value.Kind);
        Ramf2RuntimeV5Tests.Lower(locals.Locales[0].DirectResources[0].Message).FormatContent([new("n", 42L)], "en");
    }
    private const string IntegerContract = ",\"markup\":{\"contracts\":[{\"name\":\"app:step\",\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{\"level\":{\"type\":\"integer\",\"minimum\":1,\"maximum\":6,\"default\":\"1\"},\"count\":{\"type\":\"integer\"}}}],\"aliases\":{\"step\":\"app:step\"}}";
    [Test, DisplayName("RAMF2 markup contract v2 exports placement children and bounded integer options")]
    public void MarkupContractV2()
    {
        var project = Good("x = {#step level=3 count=-2147483648}A{/step}{#br/}{#step level=|6| count=2147483647}B{/step}{#step count=0}C{/step}", config: IntegerContract);
        var tags = project.Locales[0].DirectResources[0].Message.Variants[0].Nodes.OfType<Ramf2MarkupV5>().Where(tag => tag.MarkupKind == "open").ToArray();
        Assert.Equal("number-literal", tags[1].Options.Single(option => option.Name == "level").Value.Kind, "Quoted integer literal normalizes to a number literal");
        Assert.Equal("6", tags[1].Options.Single(option => option.Name == "level").Value.Canonical);
        Assert.Equal("1", tags[2].Options.Single(option => option.Name == "level").Value.Value, "Integer default");
        using var exported = JsonDocument.Parse(project.MarkupContract);
        Assert.Equal(2, exported.RootElement.GetProperty("version").GetInt32());
        JsonElement step = exported.RootElement.GetProperty("contracts").GetProperty("app:step");
        Assert.Equal("inline", step.GetProperty("placement").GetString());
        Assert.Equal("inline", step.GetProperty("children").GetString());
        Assert.Equal(1, step.GetProperty("options").GetProperty("level").GetProperty("minimum").GetInt32());
        Assert.Equal(6, step.GetProperty("options").GetProperty("level").GetProperty("maximum").GetInt32());
        Assert.Equal(int.MinValue, step.GetProperty("options").GetProperty("count").GetProperty("minimum").GetInt32());
        Assert.Equal(int.MaxValue, step.GetProperty("options").GetProperty("count").GetProperty("maximum").GetInt32());
        JsonElement br = exported.RootElement.GetProperty("contracts").GetProperty("rax:br");
        Assert.Equal("none", br.GetProperty("children").GetString()); Assert.Equal("inline", br.GetProperty("placement").GetString());
        var dynamic = Good("x =\n  .input {$n :integer}\n  {{{#step level=$n count=1}X{/step}}}", config: IntegerContract);
        Ramf2RuntimeV5Tests.Lower(dynamic.Locales[0].DirectResources[0].Message).FormatContent([new("n", 4L)], "en");
        Bad("x =\n  .input {$n :number}\n  {{{#step level=$n count=1}X{/step}}}", config: IntegerContract);
        foreach (string literal in new[] { "01", "1.0", "1e1", "+1", "-0", "0", "7", "|01|", "| 3|", "|3 |", "-1" })
            Bad("x = {#step level=" + literal + " count=1}X{/step}", config: IntegerContract);
        foreach (string literal in new[] { "2147483648", "-2147483649", "00", "-", "|-|", "|1e3|" })
            Bad("x = {#step count=" + literal + "}X{/step}", config: IntegerContract);
        string Config(string contract) => ",\"markup\":{\"contracts\":[" + contract + "]}";
        const string head = "{\"name\":\"app:x\",\"kind\":\"paired\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\"";
        Bad("x = Text", config: Config(head + ",\"placement\":\"block\"}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: Config(head + ",\"placement\":\"list-item\"}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: Config(head + ",\"options\":{\"n\":{\"type\":\"number\",\"minimum\":1}}}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: Config(head + ",\"options\":{\"n\":{\"type\":\"integer\",\"minimum\":5,\"maximum\":4}}}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: Config(head + ",\"options\":{\"n\":{\"type\":\"integer\",\"maximum\":2147483648}}}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: Config(head + ",\"options\":{\"n\":{\"type\":\"integer\",\"default\":\"01\"}}}"), diagnostic: "RAXTR0060");
        Bad("x = Text", config: ",\"markup\":{\"structure\":{}}", diagnostic: "RAXTR0060");
        Good("x = Text", config: Config(head + ",\"placement\":\"inline\"}"));
    }
    [Test, DisplayName("RAMF2 v5 markup validates every variant and functional slot obligation")]
    public void InvalidMarkup()
    {
        foreach (string text in new[] { "x = {#badge amount=|100|}X{/badge}", "x = {#badge tone=1}X{/badge}", "x = {#badge enabled=maybe}X{/badge}", "x = {#badge amount=$unknown}X{/badge}", "x = {#badge extra=1}X{/badge}", "x = {#badge/}", "x = {#unknown/}", "x = {#link}{#action}Go{/action}{/link}", "x = {#icon/}", "x = {#link ref=$slot}Go{/link}", "x = {#link}Go{/link}{#link}Go{/link}" }) Bad(text, config: Custom);
        Bad("x = {#link ref=terms}Terms{/link}", "x = Text", diagnostic: "RAXTR0062");
        Bad("x = {#link ref=terms}Terms{/link}", "x = {#action ref=terms}Go{/action}", diagnostic: "RAXTR0062");
        Bad("x = {#link ref=terms}Terms{/link}", "x = {#link ref=other}Go{/link}", diagnostic: "RAXTR0062");
        const string conditional = "x =\n  .input {$n :integer}\n  .match $n\n  one {{{#link}Go{/link}}}\n  * {{Nothing}}";
        Bad(conditional, diagnostic: "RAXTR0062");
        const string slots = ",\"markup\":{\"slots\":{\"x\":{\"link\":{\"min\":0,\"max\":1}}}}";
        Good(conditional, "x = Fertig", slots);
        Bad(conditional, "x = {#link}Go{/link}{#link}Again{/link}", slots, "RAXTR0062");
        Bad("x =\n  .input {$n :integer}\n  .match $n\n  one {{{#link}Go{/link}}}\n  * {{{#link}{#action}Go{/action}{/link}}}");
        Bad("x = Plain", config: ",\"markup\":{\"slots\":{\"x\":{\"unknown\":{\"min\":0,\"max\":1}}}}", diagnostic: "RAXTR0062");
        Bad("x = {#badge}X{/badge}", config: Custom.Replace("\"default\":\"1e2\"", "\"default\":\"NaN\"", StringComparison.Ordinal), diagnostic: "RAXTR0060");
    }
    [Test, DisplayName("RAMF2 v5 caller fingerprint excludes content but source hash detects it")]
    public void Fingerprints()
    {
        string[] changes =
        [
            "x =\n  .input {$n :integer}\n  {{First {$n}}}",
            "x =\n  .input {$n :integer}\n  {{Other {$n @note=|changed|}}}",
            "x =\n  .input {$n :integer}\n  .local $alias = {$n :number minimumFractionDigits=2}\n  {{{$alias}}}",
            "x =\n  .input {$n :integer select=ordinal}\n  .match $n\n  one {{One}}\n  * {{{$n}}}",
        ];
        var projects = changes.Select(text => Good(text)).ToArray();
        Assert.Equal(1, projects.Select(project => project.CallerFingerprint).Distinct().Count());
        Assert.Equal(changes.Length, projects.Select(project => project.SourceHash).Distinct().Count());
        var renamed = Good("x = {$café}"); var decomposed = Good("x = {$cafe\u0301}");
        Assert.Equal(renamed.CallerFingerprint, decomposed.CallerFingerprint);
        Assert.True(renamed.SourceHash != decomposed.SourceHash, "Source spelling changes did not invalidate freshness.");
        var alias = Good("x = {#badge}X{/badge}", config: Custom);
        var canonical = Good("x = {#app:badge}X{/app:badge}", config: Custom.Replace("1e2", "100", StringComparison.Ordinal));
        Assert.Equal(alias.CallerFingerprint, canonical.CallerFingerprint);
    }
    [Test, DisplayName("RAMF2 v5 caller fingerprint captures inputs slots and renderer contracts")]
    public void FingerprintChanges()
    {
        string[] messages = ["x = {$name}", "x = {$other}", "x = {$name :integer}", "y = {$name}", "x = {#strong}{$name}{/strong}", "x = {#link ref=one}{$name}{/link}", "x = {#link ref=two}{$name}{/link}"];
        Assert.Equal(messages.Length, messages.Select(message => Good(message).CallerFingerprint).Distinct().Count());
        var one = Good("x = {#link}Go{/link}");
        var two = Good("x = {#link}Go{/link}", config: ",\"markup\":{\"slots\":{\"x\":{\"link\":{\"min\":0,\"max\":2}}}}");
        Assert.True(one.CallerFingerprint != two.CallerFingerprint, "Slot cardinality missing from fingerprint.");
        Assert.True(Good("x = {#badge}X{/badge}", config: Custom).CallerFingerprint != Good("x = {#badge}X{/badge}", config: Custom.Replace("\"plainText\":\"children\"", "\"plainText\":\"explicit\"", StringComparison.Ordinal)).CallerFingerprint, "Renderer obligation missing from fingerprint.");
    }
    [Test, DisplayName("RAMF2 v5 fallback changes freshness while preserving caller compatibility")]
    public void Fallback()
    {
        const string settings = ",\"validation\":{\"translationCompleteness\":\"allow\"},\"locales\":[\"en\",\"de\",{\"tag\":\"fr\",\"fallback\":\"de\"}]";
        var german = Good("x = English {$name}", "x = Deutsch {$name}", settings);
        var english = Good("x = English {$name}", "x = Deutsch {$name}", settings.Replace("\"fallback\":\"de\"", "\"fallback\":\"en\"", StringComparison.Ordinal));
        Assert.Equal(german.CallerFingerprint, english.CallerFingerprint);
        Assert.True(german.SourceHash != english.SourceHash, "Fallback settings did not change freshness.");
        Assert.Equal("de", german.Locales.Single(locale => locale.Tag == "fr").ResolvedResources[0].ContentLocale);
        Assert.Equal("en", english.Locales.Single(locale => locale.Tag == "fr").ResolvedResources[0].ContentLocale);
        Assert.True(german.MarkupContract != english.MarkupContract, "Export erased content locale resolution.");
        var noInputs = Good("x = {$name}", "x = Hallo");
        Assert.Equal(0, noInputs.Locales.Single(locale => locale.Tag == "de").DirectResources[0].Message.Inputs.Count);
        Assert.Equal(1, noInputs.CanonicalMessages[0].Inputs.Count);
    }
    [Test, DisplayName("RAMF2 v5 generated names are NFC injective portable and order independent")]
    public void Names()
    {
        string[] names = ["class", "default", "await", "arguments", "a-b", "a+b", "a.b", "a_b", "1lead", "A", "a", "r_61", "用户", "café", "🌍", "namespace"];
        string[] generated = names.Select(Ramf2GeneratedNamesV1.Identifier).ToArray();
        Assert.Equal(names.Length, generated.Distinct(StringComparer.Ordinal).Count());
        Assert.True(generated.All(name => name.StartsWith("r_", StringComparison.Ordinal) && name.Skip(2).All(c => char.IsAsciiHexDigit(c))), "Generated names are not portable ASCII identifiers.");
        Assert.Equal(Ramf2GeneratedNamesV1.Identifier("café"), Ramf2GeneratedNamesV1.Identifier("cafe\u0301"));
        Assert.True(Ramf2GeneratedNamesV1.Path(["a_b", "c"]) != Ramf2GeneratedNamesV1.Path(["a", "b_c"]), "Segment flattening collided.");
        Assert.True(Ramf2GeneratedNamesV1.Path(["a", "b"]) != Ramf2GeneratedNamesV1.Identifier("a_b"), "Path and leaf collided.");
        Assert.Equal(string.Join(',', generated.Reverse()), string.Join(',', names.Reverse().Select(Ramf2GeneratedNamesV1.Identifier)));
        var broad = Good("x = {$用户} {$café} {$a-b} {$class}");
        Assert.Equal(4, broad.CanonicalMessages[0].Inputs.Count);
    }
    private static Ramf2ReadableMessageV1 Readable(Ramf2ProjectV5 project, string key)
    {
        Assert.True(Ramf2ReadableNamesV1.TryCreate(project.ClassName, project.CanonicalMessages.Single(message => message.Key == key), out var readable, out string? problem),
            "Readable names rejected '" + key + "': " + problem);
        return readable!;
    }
    private static string Joined(IEnumerable<Ramf2ReadableNameV1> names) => string.Join(",", names.Select(name => name.Source + "=" + name.Identifier));
    [Test, DisplayName("RAMF2 readable C# names use verbatim identifiers and the encoded fallback")]
    public void ReadableNames()
    {
        var hostile = Good("hostile =\n  .input {$__proto__ :string}\n  .input {$constructor :string}\n  .input {$user-name :string}\n  .input {$café :string}\n  .input {$用户 :string}\n  {{{$__proto__}{$constructor}{$user-name}{$café}{$用户}}}");
        Ramf2ReadableMessageV1 message = Readable(hostile, "hostile");
        Assert.Equal("hostile", message.Member);
        // Canonical contract order (ordinal by NFC name).
        Assert.Equal("__proto__=__proto__,café=" + Ramf2GeneratedNamesV1.Identifier("café") + ",constructor=constructor,user-name=r_757365722d6e616d65,用户=" + Ramf2GeneratedNamesV1.Identifier("用户"),
            Joined(message.Inputs));
        Assert.Equal(Ramf2GeneratedNamesV1.Identifier("café"), message.Inputs[1].Identifier);
        Assert.Equal(0, message.Slots.Count);

        var slots = Good("help = {#link ref=help-link}Help{/link} {#link ref=|app:x|}X{/link} {#action ref=retry}Retry{/action}");
        Assert.Equal("app:x=" + Ramf2GeneratedNamesV1.Identifier("app:x") + ",help-link=r_68656c702d6c696e6b,retry=retry", Joined(Readable(slots, "help").Slots));

        var nested = Good("checkout {\n  help = {#link ref=guide}Guide{/link}\n}");
        Assert.Equal("checkout_help", Readable(nested, "checkout_help").Member);
        Assert.Equal("guide=guide", Joined(Readable(nested, "checkout_help").Slots));

        // Names the generated slot type handles structurally are accepted.
        foreach (string slot in new[] { "MessageKey", "CopyTo", "d", "destination", "__destination" })
        {
            var result = Compile("x = {#link ref=" + slot + "}Go{/link}");
            Assert.True(result.Success && result.Diagnostics.All(d => d.Id != "RAXTR0069"), "Slot '" + slot + "' was rejected.\n" + Errors(result));
            Assert.Equal(slot, Readable(result.Project!, "x").Slots.Single().Identifier);
        }

        // Class names equal to a member the readable facade adds: one RAXTR0069 warning, encoded surface kept.
        foreach (string className in new[] { "Messages", "__readable" })
        {
            var result = TranslationCompiler.CompileRamf2ProjectV5(Source("translations/rax.json",
                "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"" + className + "\"},\"baseLocale\":\"en\"}"),
                [Source("translations/en.ramf2", "x = X\nToString = Y")]);
            Assert.True(result.Success, "Class name '" + className + "' was rejected.\n" + Errors(result));
            TranslationDiagnostic warning = result.Diagnostics.Single();
            Assert.Equal("RAXTR0069", warning.Id, className);
            Assert.Equal("translations/rax.json", warning.Location.Path, className + " location");
            Assert.True(!Ramf2ReadableNamesV1.SupportsClassName(className), className);
        }
        Assert.True(Ramf2ReadableNamesV1.SupportsClassName("AppText") && Ramf2ReadableNamesV1.SupportsClassName("messages"), "Supported class names were rejected.");
    }
    [Test, DisplayName("RAMF2 readable C# names report reserved keys slots and clashes as RAXTR0069")]
    public void ReadableReserved()
    {
        foreach (string key in new[] { "ToString", "Equals", "GetHashCode", "GetType", "MemberwiseClone", "Finalize", "ReferenceEquals", "__text", "ReadableNameVersion", "AppText", "AppTextMessages", "AppTextSlots" })
            ReadableWarning(key + " = Text\nkept = Kept", key);
        ReadableWarning("guide = {#link ref=guide}Guide{/link}\nkept = Kept", "guide");
        ReadableWarning("x = {#link ref=ToString}Go{/link}\nkept = Kept", "x");
        ReadableWarning("x = {$r_757365722d6e616d65} {$user-name}\nkept = Kept", "x");
        ReadableWarning("x = {#link ref=r_612d62}A{/link}{#link ref=a-b}B{/link}\nkept = Kept", "x");
        // Inputs and slots are separate scopes: an input and a slot with the same readable name do not clash.
        var scopes = Compile("x = {$r_612d62} {#link ref=a-b}B{/link}");
        Assert.True(scopes.Success && scopes.Diagnostics.All(d => d.Id != "RAXTR0069"), Errors(scopes));
        // Object member names are allowed as inputs; only the slot and key lists are reserved.
        var input = Compile("x = {$ToString}");
        Assert.True(input.Success && input.Diagnostics.All(d => d.Id != "RAXTR0069"), Errors(input));
    }
    private static void ReadableWarning(string english, string key)
    {
        var result = Compile(english);
        Assert.True(result.Success, "RAXTR0069 must stay a warning.\n" + Errors(result));
        TranslationDiagnostic warning = result.Diagnostics.Single(d => d.Id == "RAXTR0069");
        Assert.Equal(TranslationDiagnosticSeverity.Warning, warning.Severity);
        Assert.True(warning.Message.Contains("'" + key + "'", StringComparison.Ordinal), warning.Message);
        Assert.Equal("translations/en.ramf2", warning.Location.Path);
        int name = english.IndexOf(key + " =", StringComparison.Ordinal);
        if (name < 0) name = english.IndexOf(key, StringComparison.Ordinal);
        Assert.Equal(Encoding.UTF8.GetByteCount(english[..name]), warning.Location.StartByte, "RAXTR0069 location for " + key);
        Assert.True(!Ramf2ReadableNamesV1.TryCreate(result.Project!.ClassName, result.Project.CanonicalMessages.Single(m => m.Key == key), out _, out _), "Reserved message stayed readable.");
        Assert.True(Ramf2ReadableNamesV1.TryCreate(result.Project.ClassName, result.Project.CanonicalMessages.Single(m => m.Key == "kept"), out _, out _), "An unrelated message was dropped.");
    }
    [Test, DisplayName("RAMF2 readable C# names are stable and leave fingerprints unchanged")]
    public void ReadableStability()
    {
        const string english = "greeting = Hello {$name}\nhelp = {#link ref=guide}Guide{/link} {#action ref=retry}Retry{/action}";
        var before = Good(english);
        var after = Good(english + "\nunrelated = {$user-name} {#link ref=other}x{/link}");
        foreach (string key in new[] { "greeting", "help" })
        {
            Ramf2ReadableMessageV1 first = Readable(before, key), second = Readable(after, key);
            Assert.Equal(first.Member + "|" + Joined(first.Inputs) + "|" + Joined(first.Slots), second.Member + "|" + Joined(second.Inputs) + "|" + Joined(second.Slots));
        }
        // Readable names add no fingerprint input: the corpus pins its fingerprint, source hash and outputs (Ramf2V1CorpusTests).
        Assert.Equal(1, Ramf2ReadableNamesV1.Version);
    }
    [Test, DisplayName("RAMF2 v5 allowed extra keys retain separate dynamic contracts")]
    public void ExtraKeys()
    {
        const string settings = ",\"validation\":{\"extraLocaleKeys\":\"allow\"}";
        var plain = Good("x = X", "x = X", settings);
        var extra = Good("x = X", "x = X\nextra = {#link}{$n :integer}{/link}", settings);
        Assert.Equal(plain.CallerFingerprint, extra.CallerFingerprint);
        Assert.True(plain.SourceHash != extra.SourceHash, "Extra content was omitted from freshness.");
        Assert.Equal(-1, extra.ExtraMessages[0].Id);
        Assert.Equal("int64", extra.ExtraMessages[0].Inputs[0].Type);
        using var markup = JsonDocument.Parse(extra.MarkupContract);
        Assert.True(markup.RootElement.GetProperty("messages").TryGetProperty("extra", out _), "Extra renderer contract was erased.");
        var compiled = TranslationCompiler.CompileRamf2ProjectV5(Project(settings),
            [Source("translations/en.ramf2", "x = X"), Source("translations/de.ramf2", "x = X\nextra = {$n :integer}"), Source("translations/fr.ramf2", "x = X\nextra = {$n}")]);
        Assert.True(compiled.Success, Errors(compiled));
        Assert.Equal("int64", compiled.Project!.Locales.Single(locale => locale.Tag == "fr").DirectResources.Single(resource => resource.Key == "extra").Message.Inputs[0].Type);
        var invalid = TranslationCompiler.CompileRamf2ProjectV5(Project(settings),
            [Source("translations/en.ramf2", "x = X"), Source("translations/de.ramf2", "x = X\nextra = {$n :integer}"), Source("translations/fr.ramf2", "x = X\nextra = {$other}")]);
        Assert.True(!invalid.Success && invalid.Diagnostics.Any(d => d.Id == "RAXTR0016"), "Allowed extra keys lost caller validation.");
    }
    [Test, DisplayName("RAMF2 v5 locale key diagnostics name paths, suggest keys and point at the locale file")]
    public void LocaleKeyDiagnostics()
    {
        const string locales = ",\"locales\":[\"en\",\"de\"]";
        var typo = Compile("commands {\n  remove = Remove\n  add = Add\n}", "commands {\n  remov = Entfernen\n  add = Hinzufügen\n}", locales);
        var extra = typo.Diagnostics.Single(d => d.Id == "RAXTR0011");
        Assert.Equal("Locale 'de' defines 'commands.remov', which base locale 'en' does not define. Did you mean 'commands.remove'?", extra.Message);
        Assert.Equal("translations/de.ramf2", extra.Location.Path);
        Assert.Equal(2, extra.Location.Line);
        var missing = typo.Diagnostics.Single(d => d.Id == "RAXTR0010");
        Assert.Equal("Locale 'de' does not translate 'commands.remove' from base locale 'en'.", missing.Message);
        Assert.Equal("translations/de.ramf2", missing.Location.Path);
        Assert.Equal(1, missing.Location.Line);

        var unrelated = Compile("title = Title", "title = Titel\nfarewell = Tschüss", locales);
        Assert.Equal("Locale 'de' defines 'farewell', which base locale 'en' does not define.", unrelated.Diagnostics.Single(d => d.Id == "RAXTR0011").Message);

        // A locale without a file of its own keeps the rax.json anchor.
        var absent = Compile("title = Title", null, locales);
        var absentMissing = absent.Diagnostics.Single(d => d.Id == "RAXTR0010");
        Assert.Equal("translations/rax.json", absentMissing.Location.Path);

        // A translation that fails to compile reports RAXTR0067 only, not RAXTR0010 as well.
        var invalid = Compile("count = {$n :number}", "count =\n  .local $a = {$n}\n  .input {$n :number}\n  {{{$a}}}", locales);
        Assert.True(invalid.Diagnostics.Any(d => d.Id == "RAXTR0067"), Errors(invalid));
        Assert.True(!invalid.Diagnostics.Any(d => d.Id == "RAXTR0010"), "RAXTR0067 cascaded into RAXTR0010:\n" + Errors(invalid));

        // A base message that fails to compile does not make the translations of its key extra (RAXTR0011).
        var invalidBase = Compile("count =\n  .local $a = {$n}\n  .input {$n :number}\n  {{{$a}}}", "count = {$n :number}", locales);
        Assert.True(invalidBase.Diagnostics.Any(d => d.Id == "RAXTR0067"), Errors(invalidBase));
        Assert.True(!invalidBase.Diagnostics.Any(d => d.Id == "RAXTR0011"), "RAXTR0067 cascaded into RAXTR0011:\n" + Errors(invalidBase));
    }
    [Test, DisplayName("RAMF2 v5 metadata spans limits and cancellation retain project validation")]
    public void Validation()
    {
        Good("@param $cafe\u0301 - User\n@example {\"café\":\"Ada\"}\nx = {$café}");
        Good("@example {\"n\":9223372036854775807}\nx = {$n :integer}");
        Bad("@example {\"n\":9223372036854775808}\nx = {$n :integer}", diagnostic: "RAXTR0051");
        Bad("@example {\"café\":\"Ada\",\"cafe\u0301\":\"A\"}\nx = {$café}", diagnostic: "RAXTR0051");
        var invalid = Compile("# heading\nx = Good\ny =\n  .local $a = {$n}\n  .input {$n :number}\n  {{{$a}}}");
        Assert.True(invalid.Diagnostics.Any(d => d.Id == "RAXTR0067" && d.Location.Path == "translations/en.ramf2" && d.Location.Line == 5), "Semantic diagnostics lost physical source mapping.");
        var limit = TranslationCompiler.CompileRamf2ProjectV5(Project(), [Source("translations/en.ramf2", "a = A\nb = B")], new() { MaximumKeysPerCatalog = 1 });
        Assert.True(!limit.Success && limit.Diagnostics.Any(d => d.Id == "RAXTR0022" || d.Id == "RAXTR0050"), "Project bypassed resource limits.");
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        try { TranslationCompiler.CompileRamf2ProjectV5(Project(), [], cancellationToken: canceled.Token); throw new InvalidOperationException("Canceled compilation proceeded."); }
        catch (OperationCanceledException) { }
    }
    [Test, DisplayName("RAMF2 v5 a stray brace in one plural variant stays within its message")]
    public void StrayBraceStaysWithinMessage()
    {
        const string english = """
notes {
  deleteConfirm =
    .input {$count :integer}
    .input {$folder :string}
    .match $count
    one {{Delete one note from {$folder}?}}
    * {{Delete {$count} notes from {$folder}?}}
  rename = Rename
}
common {
  cancel = Cancel
}
""";
        const string german = """
notes {
  deleteConfirm =
    .input {$count :integer}
    .input {$folder :string}
    .match $count
    one {{Eine Notiz aus {$folder} löschen? {$oops}}
    * {{{$count} Notizen aus {$folder} löschen?}}
  rename = Umbenennen
}
common {
  cancel = Abbrechen
}
""";
        var result = Compile(english, german, ",\"locales\":[\"en\",\"de\"],\"validation\":{\"translationCompleteness\":\"warning\"}");
        // The expression {$oops} closes at the first brace of }}, so the lone } is pattern text and the
        // quoted pattern runs on into the next variant, whose {{{ cannot start an expression. Each yields
        // one error; the unreadable expression is not reported again per character (it was 14 errors).
        string[] actual = result.Diagnostics.Select(d => d.Id + " " + d.Location?.Path + ":" + d.Location?.Line + ":" + d.Location?.Column + " " + d.Message).ToArray();
        string[] expected =
        [
            "RAXTR0066 translations/de.ramf2:6:52 This pattern character must be escaped or removed.",
            "RAXTR0066 translations/de.ramf2:7:8 Expected a literal or variable operand.",
        ];
        Assert.True(actual.SequenceEqual(expected), "Unexpected diagnostics:\n" + string.Join("\n", actual));
        // The rest of the file is read: the other messages and groups compile and are not reported as missing.
        var fixedResult = Compile(english, german.Replace(" {$oops}}", "}}", StringComparison.Ordinal), ",\"locales\":[\"en\",\"de\"],\"validation\":{\"translationCompleteness\":\"warning\"}");
        Assert.True(fixedResult.Success && fixedResult.Diagnostics.Count == 0, Errors(fixedResult));
    }
}
