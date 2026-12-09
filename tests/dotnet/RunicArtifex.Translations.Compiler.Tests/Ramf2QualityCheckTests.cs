using System.Collections.Generic;
using System.Linq;
using System.Text;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

/// <summary>The QA warnings RAXTR0094-RAXTR0098 and their <c>validation</c> policies, project-wide and per locale.</summary>
[Category("ramf2-semantic-v5")]
internal sealed class Ramf2QualityCheckTests
{
    private const string Plural = "items =\n  .input {$n :integer}\n  .match $n\n  one {{One item}}\n  * {{{$n} items}}";
    private const string DecimalPlural = "items =\n  .input {$n :number}\n  .match $n\n  one {{One item}}\n  * {{{$n} items}}";

    private static TranslationSource Source(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));

    private static Ramf2ProjectCompilation Compile(string config, params (string Locale, string Text)[] files) =>
        TranslationCompiler.CompileRamf2ProjectV5(
            Source("translations/rax.json", "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\"" + config + "}"),
            files.Select(file => Source("translations/" + file.Locale + ".ramf2", file.Text)).ToArray());

    private static string All(Ramf2ProjectCompilation result) => string.Join("\n", result.Diagnostics.Select(d => d.Id + " " + d.Severity + " " + d.Location.Path + ":" + d.Location.Line + ":" + d.Location.Column + " " + d.Message));

    private static TranslationDiagnostic Single(Ramf2ProjectCompilation result, string id)
    {
        TranslationDiagnostic[] found = result.Diagnostics.Where(d => d.Id == id).ToArray();
        Assert.True(found.Length == 1, "Expected one " + id + ":\n" + All(result));
        return found[0];
    }

    private static void None(Ramf2ProjectCompilation result, params string[] ids) =>
        Assert.True(!result.Diagnostics.Any(d => ids.Contains(d.Id)), "Unexpected " + string.Join("/", ids) + ":\n" + All(result));

    [Test, DisplayName("per-message checks name their message and locale for editors")]
    public void DiagnosticsNameTheirMessage()
    {
        var result = Compile(",\"locales\":[\"en\",\"cs\",\"de\"],\"validation\":{\"translationCompleteness\":\"warning\"}",
            ("en", Plural + "\nlater = Later"),
            ("cs", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna položka}}\n  * {{{$n} položek}}\nlater = Později"),
            ("de", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Ein Element}}\n  * {{{$n} Elemente}}"));
        TranslationDiagnostic missing = Single(result, "RAXTR0095");
        Assert.Equal("items", missing.MessageKey);
        Assert.Equal("cs", missing.Locale);
        TranslationDiagnostic untranslated = Single(result, "RAXTR0010");
        Assert.Equal("later", untranslated.MessageKey);
        Assert.Equal("de", untranslated.Locale);
    }

    [Test, DisplayName("the RAXTR0095 quick fix adds the missing categories as copies of the catch-all, and applies only with a compilation")]
    public void MissingCategoryQuickFix()
    {
        const string czech = "items =\n  .input {$n :number}\n  .match $n\n  one {{Jedna položka}}\n  * {{{$n} položek}}\nlater = Později\n";
        var result = Compile(",\"locales\":[\"en\",\"cs\"]", ("en", DecimalPlural + "\nlater = Later\n"), ("cs", czech));
        TranslationSource source = Source("translations/cs.ramf2", czech);
        Ramf2DiagnosticQuickFix fix = Ramf2DiagnosticActions.GetProjectQuickFixes(result, source).Single();
        Assert.Equal("RAXTR0095", fix.DiagnosticId);
        Assert.Equal("Add the missing plural variants few, many (copies of the * variant)", fix.Title);
        TranslationSource fixedSource = Ramf2DiagnosticActions.ApplyQuickFix(source, fix, result);
        Assert.Equal("items =\n  .input {$n :number}\n  .match $n\n  one {{Jedna položka}}\n  few {{{$n} položek}}\n  many {{{$n} položek}}\n  * {{{$n} položek}}\nlater = Později\n",
            Encoding.UTF8.GetString(fixedSource.Bytes));
        var repaired = Compile(",\"locales\":[\"en\",\"cs\"]", ("en", DecimalPlural + "\nlater = Later\n"), ("cs", Encoding.UTF8.GetString(fixedSource.Bytes)));
        Assert.True(repaired.Success, All(repaired));
        None(repaired, "RAXTR0094", "RAXTR0095");

        // The document-only overload does not authorize a project repair, and a changed source refuses it.
        Assert.Throws<System.InvalidOperationException>(() => Ramf2DiagnosticActions.ApplyQuickFix(source, fix), "A project repair applied without the project.");
        Assert.Throws<System.InvalidOperationException>(() => Ramf2DiagnosticActions.ApplyQuickFix(fixedSource, fix, repaired), "A stale repair applied.");

        // A direct .mf2 message on one line gets the space it uses between variants.
        const string direct = ".input {$n :number} .match $n one {{Jedna}} * {{Více}}";
        var mf2 = TranslationCompiler.CompileRamf2ProjectV5(
            Source("translations/rax.json", "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\",\"locales\":[\"en\",\"cs\"]}"),
            [Source("translations/en/items.mf2", ".input {$n :number} .match $n one {{One}} * {{More}}"), Source("translations/cs/items.mf2", direct)]);
        TranslationSource directSource = Source("translations/cs/items.mf2", direct);
        Ramf2DiagnosticQuickFix directFix = Ramf2DiagnosticActions.GetProjectQuickFixes(mf2, directSource).Single();
        Assert.Equal(".input {$n :number} .match $n one {{Jedna}} few {{Více}} many {{Více}} * {{Více}}",
            Encoding.UTF8.GetString(Ramf2DiagnosticActions.ApplyQuickFix(directSource, directFix, mf2).Bytes));
    }

    // Compiles the catalog, takes the single RAXTR0095 repair of the translation, and checks that the repaired catalog
    // compiles without RAXTR0094/RAXTR0095 when the rest of it is complete.
    private static (string Title, string Repaired) Repair(string config, string english, string locale, string translation, string? completeEnglish = null, string? complete = null)
    {
        var result = Compile(config, ("en", english), (locale, translation));
        TranslationSource source = Source("translations/" + locale + ".ramf2", translation);
        Ramf2DiagnosticQuickFix fix = Ramf2DiagnosticActions.GetProjectQuickFixes(result, source).Single();
        string repaired = Encoding.UTF8.GetString(Ramf2DiagnosticActions.ApplyQuickFix(source, fix, result).Bytes);
        var check = Compile(",\"locales\":[\"en\",\"" + locale + "\"]", ("en", completeEnglish ?? english), (locale, complete is null ? repaired : repaired + complete));
        Assert.True(check.Success, All(check));
        None(check, "RAXTR0094", "RAXTR0095");
        return (fix.Title, repaired);
    }

    [Test, DisplayName("the RAXTR0095 quick fix takes integer categories from :integer")]
    public void MissingCategoryQuickFixInteger()
    {
        var (title, repaired) = Repair(",\"locales\":[\"en\",\"cs\"]", Plural, "cs", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  * {{Více}}");
        Assert.Equal("Add the missing plural variant few (copies of the * variant)", title);
        Assert.Equal("items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  few {{Více}}\n  * {{Více}}", repaired);
    }

    [Test, DisplayName("the RAXTR0095 quick fix adds ordinal categories")]
    public void MissingCategoryQuickFixOrdinal()
    {
        const string place = "place =\n  .input {$n :integer select=ordinal}\n  .match $n\n  one {{{$n}st}}\n  * {{{$n}th}}";
        var result = Compile("", ("en", place));
        TranslationSource source = Source("translations/en.ramf2", place);
        Ramf2DiagnosticQuickFix fix = Ramf2DiagnosticActions.GetProjectQuickFixes(result, source).Single();
        Assert.Equal("Add the missing ordinal variants two, few (copies of the * variant)", fix.Title);
        string repaired = Encoding.UTF8.GetString(Ramf2DiagnosticActions.ApplyQuickFix(source, fix, result).Bytes);
        Assert.Equal("place =\n  .input {$n :integer select=ordinal}\n  .match $n\n  one {{{$n}st}}\n  two {{{$n}th}}\n  few {{{$n}th}}\n  * {{{$n}th}}", repaired);
        var check = Compile("", ("en", repaired));
        Assert.True(check.Success, All(check));
        None(check, "RAXTR0094", "RAXTR0095");
    }

    [Test, DisplayName("the RAXTR0095 quick fix ignores exact keys and inserts before a catch-all that comes first")]
    public void MissingCategoryQuickFixExactKeysAndCatchAllFirst()
    {
        var (exactTitle, exact) = Repair(",\"locales\":[\"en\",\"cs\"]", DecimalPlural, "cs", "items =\n  .input {$n :number}\n  .match $n\n  0 {{Žádná}}\n  one {{Jedna}}\n  * {{Více}}");
        Assert.Equal("Add the missing plural variants few, many (copies of the * variant)", exactTitle);
        Assert.Equal("items =\n  .input {$n :number}\n  .match $n\n  0 {{Žádná}}\n  one {{Jedna}}\n  few {{Více}}\n  many {{Více}}\n  * {{Více}}", exact);

        var (_, first) = Repair(",\"locales\":[\"en\",\"cs\"]", DecimalPlural, "cs", "items =\n  .input {$n :number}\n  .match $n\n  * {{Více}}\n  one {{Jedna}}");
        Assert.Equal("items =\n  .input {$n :number}\n  .match $n\n  few {{Více}}\n  many {{Více}}\n  * {{Více}}\n  one {{Jedna}}", first);
    }

    [Test, DisplayName("the RAXTR0095 quick fix is offered while the catalog has errors, and when RAXTR0095 is an error")]
    public void MissingCategoryQuickFixWithErrors()
    {
        // cs misses 'later': RAXTR0010 is an error by default, so the project does not compile.
        const string czech = "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  * {{Více}}\n";
        var incomplete = Compile(",\"locales\":[\"en\",\"cs\"]", ("en", Plural + "\nlater = Later\n"), ("cs", czech));
        Assert.True(!incomplete.Success && incomplete.Diagnostics.Any(d => d.Id == "RAXTR0010" && d.Severity == TranslationDiagnosticSeverity.Error), All(incomplete));
        var (title, repaired) = Repair(",\"locales\":[\"en\",\"cs\"]", Plural + "\nlater = Later\n", "cs", czech, complete: "later = Později\n");
        Assert.Equal("Add the missing plural variant few (copies of the * variant)", title);
        Assert.Equal("items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  few {{Více}}\n  * {{Více}}\n", repaired);

        // pluralCategories: error makes RAXTR0095 itself an error.
        var strict = Compile(",\"locales\":[\"en\",\"cs\"],\"validation\":{\"pluralCategories\":\"error\"}", ("en", Plural), ("cs", czech));
        Assert.Equal(TranslationDiagnosticSeverity.Error, Single(strict, "RAXTR0095").Severity);
        Assert.Equal("RAXTR0095", Ramf2DiagnosticActions.GetProjectQuickFixes(strict, Source("translations/cs.ramf2", czech)).Single().DiagnosticId);
    }

    [Test, DisplayName("RAXTR0094 reports a plural key the locale never selects, at the key")]
    public void UnreachableCategory()
    {
        var result = Compile(",\"locales\":[\"en\",\"de\"]",
            ("en", Plural),
            ("de", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Ein Element}}\n  few {{Wenige}}\n  * {{{$n} Elemente}}"));
        Assert.True(result.Success, All(result));
        TranslationDiagnostic diagnostic = Single(result, "RAXTR0094");
        Assert.Equal(TranslationDiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("Variant key 'few' of 'items' is never selected in locale 'de', whose plural categories are one, other.", diagnostic.Message);
        Assert.Equal("translations/de.ramf2", diagnostic.Location.Path);
        Assert.Equal(5, diagnostic.Location.Line);
        Assert.Equal(3, diagnostic.Location.Column);
        None(result, "RAXTR0095");

        // Ordinal selection uses the ordinal categories: English has one, two, few, other.
        var ordinal = Compile("", ("en", "place =\n  .input {$n :integer select=ordinal}\n  .match $n\n  one {{{$n}st}}\n  two {{{$n}nd}}\n  few {{{$n}rd}}\n  many {{?}}\n  * {{{$n}th}}"));
        Assert.Equal("Variant key 'many' of 'place' is never selected in locale 'en', whose ordinal categories are one, two, few, other.", Single(ordinal, "RAXTR0094").Message);
        None(ordinal, "RAXTR0095");
    }

    [Test, DisplayName("RAXTR0095 reports categories a locale needs that fall to the catch-all")]
    public void MissingCategories()
    {
        var result = Compile(",\"locales\":[\"en\",\"cs\"]",
            ("en", Plural),
            ("cs", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna položka}}\n  * {{{$n} položek}}"));
        Assert.True(result.Success, All(result));
        TranslationDiagnostic diagnostic = Single(result, "RAXTR0095");
        // `:integer` never has fraction digits, and Czech `many` is for fractions only.
        Assert.Equal("'items' has no variant for the plural category few of locale 'cs'; it falls to the '*' variant.", diagnostic.Message);
        Assert.Equal("translations/cs.ramf2", diagnostic.Location.Path);
        Assert.Equal(1, diagnostic.Location.Line);
        // A decimal selector can reach `many` (1.5).
        Assert.Equal("'items' has no variant for the plural categories few, many of locale 'cs'; they fall to the '*' variant.",
            Single(Compile(",\"locales\":[\"en\",\"cs\"]", ("en", DecimalPlural),
                ("cs", "items =\n  .input {$n :number}\n  .match $n\n  one {{Jedna položka}}\n  * {{{$n} položek}}")), "RAXTR0095").Message);

        // Exact keys only: the author chose not to select by category.
        None(Compile(",\"locales\":[\"en\",\"cs\"]", ("en", Plural),
            ("cs", "items =\n  .input {$n :integer}\n  .match $n\n  0 {{Žádné}}\n  * {{{$n} položek}}")), "RAXTR0094", "RAXTR0095");
        // A complete Czech integer set and the English base report nothing.
        None(Compile(",\"locales\":[\"en\",\"cs\"]", ("en", Plural),
            ("cs", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  few {{{$n} položky}}\n  * {{{$n} položek}}")), "RAXTR0094", "RAXTR0095");
        // `many` under `:integer` can never be selected in Czech.
        var unreachable = Compile(",\"locales\":[\"en\",\"cs\"]", ("en", Plural),
            ("cs", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  few {{{$n} položky}}\n  many {{{$n} položky}}\n  * {{{$n} položek}}"));
        Assert.Equal("Variant key 'many' of 'items' is never selected in locale 'cs', whose plural categories for integers are one, few, other.", Single(unreachable, "RAXTR0094").Message);
        None(unreachable, "RAXTR0095");
        // The same set is complete for a decimal selector.
        None(Compile(",\"locales\":[\"en\",\"cs\"]", ("en", DecimalPlural),
            ("cs", "items =\n  .input {$n :number}\n  .match $n\n  one {{Jedna}}\n  few {{{$n} položky}}\n  many {{{$n} položky}}\n  * {{{$n} položek}}")), "RAXTR0094", "RAXTR0095");
        // French integers reach `many` (1000000), so it is still expected under `:integer`.
        Assert.Equal("'items' has no variant for the plural category many of locale 'fr'; it falls to the '*' variant.",
            Single(Compile(",\"locales\":[\"en\",\"fr\"]", ("en", Plural),
                ("fr", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Un élément}}\n  * {{{$n} éléments}}")), "RAXTR0095").Message);
        // A string selector is not checked.
        None(Compile("", ("en", "state =\n  .input {$s :string}\n  .match $s\n  few {{Few}}\n  * {{Other}}")), "RAXTR0094", "RAXTR0095");
    }

    [Test, DisplayName("integer plural categories are evaluated from every generated CLDR rule")]
    public void IntegerCategories()
    {
        foreach (string rule in TranslationCapabilityRegistry.EsmPluralRuleSources)
            Assert.True(PluralRuleReachability.IntegerCategories(rule[(rule.IndexOf('{') + 1)..rule.LastIndexOf('}')]) is { Count: > 0 }, "The evaluator does not accept " + rule);
        string Of(string locale, bool ordinal = false) => string.Join(",", Ramf2AuthoringService.PluralCategories(locale, ordinal, integer: true));
        Assert.Equal("one,few,other", Of("cs"));
        Assert.Equal("one,few,many,other", string.Join(",", Ramf2AuthoringService.PluralCategories("cs", ordinal: false)));
        Assert.Equal("one,many,other", Of("fr"));
        Assert.Equal("one,many,other", Of("es-MX"));
        Assert.Equal("one,many,other", Of("it"));
        Assert.Equal("one,other", Of("de"));
        Assert.Equal("one,other", Of("da"));
        Assert.Equal("other", Of("ja"));
        Assert.Equal("one,two,few,other", Of("en", ordinal: true));
        Assert.Equal("many,other", Of("it", ordinal: true));
    }

    [Test, DisplayName("RAXTR0096 reports an input the base displays and no variant of the translation displays")]
    public void InputParity()
    {
        const string locales = ",\"locales\":[\"en\",\"de\"]";
        var dropped = Compile(locales, ("en", "greeting = Hello {$name}, you have {$count :integer} messages"), ("de", "greeting = Hallo, Sie haben Nachrichten"));
        Assert.True(dropped.Success, All(dropped));
        TranslationDiagnostic diagnostic = Single(dropped, "RAXTR0096");
        Assert.Equal("The 'de' translation of 'greeting' displays none of $count, $name, which base locale 'en' displays.", diagnostic.Message);
        Assert.Equal("translations/de.ramf2", diagnostic.Location.Path);

        // The union over variants counts, and a local displays the input it reads.
        None(Compile(locales, ("en", Plural), ("de", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Ein Element}}\n  * {{{$n} Elemente}}")), "RAXTR0096");
        None(Compile(locales, ("en", "count = {$n :integer} items"), ("de", "count =\n  .local $shown = {$n :integer}\n  {{{$shown} Elemente}}")), "RAXTR0096");
        // An input the base only selects on is not displayed, so a translation need not display it.
        None(Compile(locales, ("en", "items =\n  .input {$n :integer}\n  .match $n\n  one {{One item}}\n  * {{Items}}"), ("de", "items = Elemente")), "RAXTR0096");
        Assert.Equal("The 'de' translation of 'count' displays no $n, which base locale 'en' displays.",
            Single(Compile(locales, ("en", "count = {$n :integer} items"), ("de", "count = Elemente")), "RAXTR0096").Message);
    }

    [Test, DisplayName("RAXTR0097 reports a boolean formatted as text")]
    public void FormattedBoolean()
    {
        var formatted = Compile("", ("en", "flag = Flag {$on :rax:boolean}"));
        Assert.True(formatted.Success, All(formatted));
        Assert.Equal("'flag' in locale 'en' formats the boolean $on as text, which reads 'true' or 'false' in every locale; select on it with .match and write the words in the variants.",
            Single(formatted, "RAXTR0097").Message);
        // Through a declaration without a function at the placeholder.
        Single(Compile("", ("en", "flag =\n  .input {$on :rax:boolean}\n  {{Flag {$on}}}")), "RAXTR0097");
        // Selecting on it is the recommended form.
        None(Compile("", ("en", "flag =\n  .input {$on :rax:boolean}\n  .match $on\n  true {{On}}\n  * {{Off}}")), "RAXTR0097");
    }

    [Test, DisplayName("RAXTR0098 checks @maxLength per locale; RAXTR0051 rejects an invalid value")]
    public void MaxLength()
    {
        const string locales = ",\"locales\":[\"en\",\"de\"]";
        var result = Compile(locales, ("en", "@maxLength 10\nsave = Save {$name}"), ("de", "save = Speichern unter {$name}"));
        Assert.True(result.Success, All(result));
        TranslationDiagnostic diagnostic = Single(result, "RAXTR0098");
        Assert.Equal("The 'de' text of 'save' is 16 characters long, more than its @maxLength of 10; placeholder values are not counted.", diagnostic.Message);
        Assert.Equal("translations/de.ramf2", diagnostic.Location.Path);
        // Code points after NFC: "é" written as e + combining accent counts once; the base fits.
        None(Compile("", ("en", "@maxLength 4\ncafe = Café")), "RAXTR0098");
        // The longest variant counts.
        Assert.True(Single(Compile("", ("en", "@maxLength 7\n" + Plural)), "RAXTR0098").Message.Contains("in its longest variant", System.StringComparison.Ordinal), "The variant wording is missing.");
        // A translation can lower the base limit, not raise it: a larger one is reported and the base limit applies.
        var raised = Compile(locales, ("en", "@maxLength 10\nsave = Save"), ("de", "@maxLength 20\nsave = Speichern unter"));
        Assert.True(raised.Success, All(raised));
        TranslationDiagnostic ignored = Single(raised, "RAXTR0051");
        Assert.Equal(TranslationDiagnosticSeverity.Warning, ignored.Severity);
        Assert.Equal("The 'de' @maxLength 20 of 'save' is larger than the limit of 10 in base locale 'en'; a translation can only lower it, so 10 applies.", ignored.Message);
        Assert.Equal("translations/de.ramf2", ignored.Location.Path);
        Assert.True(Single(raised, "RAXTR0098").Message.EndsWith("more than its @maxLength of 10; placeholder values are not counted.", System.StringComparison.Ordinal), All(raised));
        Assert.True(Single(Compile(locales, ("en", "@maxLength 20\nsave = Save"), ("de", "@maxLength 5\nsave = Speichern")), "RAXTR0098").Message.Contains("@maxLength of 5", System.StringComparison.Ordinal), "The lower translation limit does not apply.");
        // Without a base limit, the translation's own applies.
        Single(Compile(locales, ("en", "save = Save"), ("de", "@maxLength 5\nsave = Speichern")), "RAXTR0098");

        foreach (string invalid in new[] { "@maxLength\nx = X", "@maxLength 0\nx = X", "@maxLength -3\nx = X", "@maxLength ten\nx = X", "@maxLength 4\n@maxLength 5\nx = X" })
        {
            var bad = Compile("", ("en", invalid));
            Assert.True(!bad.Success && bad.Diagnostics.Any(d => d.Id == "RAXTR0051" && d.Severity == TranslationDiagnosticSeverity.Error), "Accepted " + invalid + ":\n" + All(bad));
        }
        // A known property: no "unknown metadata" warning.
        None(Compile("", ("en", "@maxLength 40\nx = X")), "RAXTR0051");
    }

    [Test, DisplayName("The QA policies are warnings by default and follow the project and locale validation")]
    public void Policies()
    {
        const string czech = "items =\n  .input {$n :integer}\n  .match $n\n  one {{Jedna}}\n  * {{Položek}}";
        var defaults = Compile(",\"locales\":[\"en\",\"cs\"]", ("en", Plural), ("cs", czech));
        Assert.True(defaults.Success, All(defaults));
        Assert.Equal(TranslationDiagnosticSeverity.Warning, Single(defaults, "RAXTR0095").Severity);
        Assert.Equal(TranslationDiagnosticSeverity.Warning, Single(defaults, "RAXTR0096").Severity);

        var errors = Compile(",\"locales\":[\"en\",\"cs\"],\"validation\":{\"pluralCategories\":\"error\",\"inputParity\":\"allow\"}", ("en", Plural), ("cs", czech));
        Assert.True(!errors.Success && Single(errors, "RAXTR0095").Severity == TranslationDiagnosticSeverity.Error, All(errors));
        None(errors, "RAXTR0096");

        // A locale entry's validation overrides the project's for that locale only.
        string perLocale = ",\"locales\":[\"en\",{\"tag\":\"cs\",\"fallback\":\"en\",\"validation\":{\"pluralCategories\":\"allow\",\"translationCompleteness\":\"warning\"}},\"de\"]," +
            "\"validation\":{\"pluralCategories\":\"error\"}";
        var overridden = Compile(perLocale, ("en", Plural + "\nother = Other"), ("cs", czech), ("de", "items =\n  .input {$n :integer}\n  .match $n\n  one {{Ein}}\n  * {{{$n}}}\nother = Andere"));
        Assert.True(overridden.Success, All(overridden));
        None(overridden, "RAXTR0095");
        Assert.Equal(TranslationDiagnosticSeverity.Warning, Single(overridden, "RAXTR0010").Severity);

        var completeness = Compile(",\"locales\":[\"en\",{\"tag\":\"cs\",\"fallback\":\"en\"},{\"tag\":\"de\",\"fallback\":\"en\",\"validation\":{\"translationCompleteness\":\"allow\"}}]",
            ("en", "a = A\nb = B"), ("cs", "a = A"), ("de", "a = A"));
        Assert.True(!completeness.Success, All(completeness));
        TranslationDiagnostic missing = Single(completeness, "RAXTR0010");
        Assert.True(missing.Message.Contains("'cs'", System.StringComparison.Ordinal) && missing.Severity == TranslationDiagnosticSeverity.Error, All(completeness));

        foreach (string invalid in new[] { "{\"tag\":\"cs\",\"fallback\":\"en\",\"validation\":{\"pluralCategories\":\"loud\"}}", "{\"tag\":\"cs\",\"fallback\":\"en\",\"validation\":{\"unknown\":\"error\"}}", "{\"tag\":\"cs\",\"fallback\":\"en\",\"validation\":[]}" })
        {
            var bad = Compile(",\"locales\":[\"en\"," + invalid + "]", ("en", "a = A"), ("cs", "a = A"));
            Assert.True(!bad.Success && bad.Diagnostics.Any(d => d.Id == "RAXTR0019"), "Accepted " + invalid + ":\n" + All(bad));
        }
    }
}
