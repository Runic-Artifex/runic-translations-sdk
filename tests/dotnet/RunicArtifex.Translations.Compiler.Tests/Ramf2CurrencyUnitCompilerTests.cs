using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

// :currency, :unit and compact notation in the compiler (D055.4): validation of codes and units (RAXTR0101), declared
// run-time sets (RAXTR0102), and the data each output embeds: only the currencies, units and styles used, for the
// catalog's languages, and nothing for a catalog that uses none of them.
[Category("ramf2-semantic-v5")]
internal sealed class Ramf2CurrencyUnitCompilerTests
{
    private static Ramf2ProjectCompilation Compile(string source, string? formats = null, string locales = "[\"en\"]", params (string Locale, string Source)[] others)
    {
        string json = "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"Text\"},\"baseLocale\":\"en\",\"locales\":" + locales +
            (formats is null ? "" : ",\"formats\":" + formats) + "}";
        return TranslationCompiler.CompileRamf2ProjectV5(new TranslationSource("translations/rax.json", Encoding.UTF8.GetBytes(json)),
            [new TranslationSource("translations/en.ramf2", Encoding.UTF8.GetBytes(source)), .. others.Select(item => new TranslationSource("translations/" + item.Locale + ".ramf2", Encoding.UTF8.GetBytes(item.Source)))]);
    }

    private static string Diagnostics(Ramf2ProjectCompilation result) => string.Join("; ", result.Diagnostics.Select(item => item.Id + " " + item.Message));

    private static void Rejects(string id, string text, Ramf2ProjectCompilation result)
    {
        Assert.True(!result.Success, "Compiled although it should report " + id + ".");
        Assert.True(result.Diagnostics.Any(item => item.Id == id && item.Message.Contains(text, StringComparison.Ordinal)), "Expected " + id + " with '" + text + "', got: " + Diagnostics(result));
    }

    [Test, DisplayName("unknown currencies and units are RAXTR0101, in messages and in rax.json formats")]
    public void UnknownCodes()
    {
        Rejects("RAXTR0101", "Unknown currency 'XYZ'", Compile("total = {{{$n :currency currency=XYZ}}}\n"));
        Rejects("RAXTR0101", "Unknown currency 'DEM'", Compile("total = {{{$n :currency currency=DEM}}}\n"));
        Rejects("RAXTR0101", "Unknown unit 'furlong'", Compile("distance = {{{$n :unit unit=furlong}}}\n"));
        Rejects("RAXTR0101", "Unknown unit 'kilometer-per-furlong'", Compile("speed = {{{$n :unit unit=kilometer-per-furlong}}}\n"));
        Rejects("RAXTR0101", "Unknown currency 'usd' in formats.currencies", Compile("title = Title\n", "{\"currencies\":[\"usd\"]}"));
        Rejects("RAXTR0101", "Unknown unit 'parsec' in formats.units", Compile("title = Title\n", "{\"units\":[\"parsec\"]}"));
        Rejects("RAXTR0004", "Duplicate currency 'EUR'", Compile("title = Title\n", "{\"currencies\":[\"EUR\",\"EUR\"]}"));
        Rejects("RAXTR0004", "formats.units must be an array", Compile("title = Title\n", "{\"units\":\"meter\"}"));
        // A composed X-per-Y of two pinned simple units and CLDR's own compounds compile.
        Ramf2ProjectCompilation composed = Compile("a = {{{$n :unit unit=megabyte-per-second}}}\nb = {{{$n :unit unit=kilometer-per-hour}}}\n");
        Assert.True(composed.Success, Diagnostics(composed));
    }

    [Test, DisplayName("a currency or unit from a variable needs a rax.json formats set (RAXTR0102); the functions need their option")]
    public void DeclaredSets()
    {
        const string currency = "price =\n  .input {$code :string}\n  {{{$n :currency currency=$code}}}\n";
        const string unit = "distance =\n  .input {$u :string}\n  {{{$n :unit unit=$u}}}\n";
        Rejects("RAXTR0102", "formats.currencies", Compile(currency));
        Rejects("RAXTR0102", "formats.units", Compile(unit));
        Rejects("RAXTR0102", "formats.currencies", Compile(currency, "{\"units\":[\"meter\"]}"));
        Ramf2ProjectCompilation declared = Compile(currency + unit, "{\"currencies\":[\"EUR\",\"USD\"],\"units\":[\"meter\",\"mile\"]}");
        Assert.True(declared.Success, Diagnostics(declared));
        Rejects("RAXTR0065", "requires the 'currency' option", Compile("total = {{{$n :currency}}}\n"));
        Rejects("RAXTR0065", "requires the 'unit' option", Compile("distance = {{{$n :unit unitDisplay=long}}}\n"));
        Rejects("RAXTR0065", "Compact notation does not apply to percentages", Compile("share = {{{$n :number style=percent rax:notation=compact}}}\n"));
        Rejects("RAXTR0065", "Invalid literal for option 'currencyDisplay'", Compile("total = {{{$n :currency currency=EUR currencyDisplay=never}}}\n"));
    }

    [Test, DisplayName("outputs embed only the currencies, units, compact styles and languages a catalog uses")]
    public void EmbeddedSelection()
    {
        Ramf2ProjectCompilation result = Compile("total = {{{$n :currency currency=USD}}}\nreach = {{{$n :number rax:notation=compact}}}\n", "{\"units\":[\"mile\"]}",
            "[\"en\",\"de\"]", ("de", "total = {{{$n :currency currency=USD}}}\nreach = {{{$n :number rax:notation=compact}}}\n"));
        Assert.True(result.Success, Diagnostics(result));
        Ramf2ProjectV5 project = result.Project!;
        using JsonDocument data = JsonDocument.Parse(project.FormatData(["en", "de"], project.Locales.SelectMany(locale => locale.DirectResources).Select(item => item.Message))!);
        JsonElement root = data.RootElement;
        Assert.Equal("USD", string.Join(",", root.GetProperty("currencies").EnumerateObject().Select(item => item.Name)), "Embedded currencies");
        // mile is declared, but no message reads a unit from a variable.
        Assert.True(!root.TryGetProperty("dynamicUnits", out _) && !root.TryGetProperty("dynamicCurrencies", out _), "Unused declared sets were embedded.");
        string[] ids = root.GetProperty("locales").EnumerateObject().Select(item => item.Name).ToArray();
        Assert.True(ids.Contains("en") && ids.Contains("de") && ids.Contains("de-CH") && ids.Contains("en-IN"), "Regional data of the catalog's languages is missing: " + string.Join(' ', ids));
        Assert.True(ids.All(id => id.StartsWith("en", StringComparison.Ordinal) || id.StartsWith("de", StringComparison.Ordinal)), "Another language was embedded: " + string.Join(' ', ids));
        foreach (System.Text.Json.JsonProperty locale in root.GetProperty("locales").EnumerateObject())
            foreach (System.Text.Json.JsonProperty section in locale.Value.EnumerateObject())
            {
                Assert.True(section.Name is "currencyFormats" or "currencies" or "compact", "Unused section " + section.Name + " in " + locale.Name);
                if (section.Name == "currencies") Assert.Equal("USD", string.Join(",", section.Value.EnumerateObject().Select(item => item.Name)), "Currencies of " + locale.Name);
                if (section.Name == "compact")
                    foreach (System.Text.Json.JsonProperty system in section.Value.EnumerateObject())
                        Assert.Equal("short", string.Join(",", system.Value.EnumerateObject().Select(item => item.Name)), "Compact styles of " + locale.Name);
            }

        // Each locale artifact carries the data of its messages; the ESM runtime the catalog's.
        using JsonDocument artifact = JsonDocument.Parse(Ramf2LocaleArtifactV5.Render(project, "de").GetUtf8Bytes());
        Assert.True(artifact.RootElement.GetProperty("formatData").GetProperty("locales").EnumerateObject().All(item => item.Name.StartsWith("de", StringComparison.Ordinal)),
            "The de artifact embeds another language's data.");
        string runtime = TranslationOutputRenderer.RenderRamf2V5EsmModules(project).Single(item => item.RelativePath.EndsWith("/runtime.js", StringComparison.Ordinal)).Text;
        Assert.True(runtime.Contains("\"formats\":{\"currencies\":{\"USD\":2}", StringComparison.Ordinal) && runtime.Contains("function formatCurrency(value, options", StringComparison.Ordinal),
            "The ESM runtime lacks the catalog's format data or formatters.");

        // A catalog without the functions carries neither data nor formatters.
        Ramf2ProjectCompilation plain = Compile("title = Title\n");
        Assert.True(plain.Success, Diagnostics(plain));
        string plainRuntime = TranslationOutputRenderer.RenderRamf2V5EsmModules(plain.Project!).Single(item => item.RelativePath.EndsWith("/runtime.js", StringComparison.Ordinal)).Text;
        Assert.True(!plainRuntime.Contains("\"formats\":", StringComparison.Ordinal) && !plainRuntime.Contains("function formatCompact(", StringComparison.Ordinal), "A plain catalog carries format data or formatters.");
        Assert.True(!Ramf2LocaleArtifactV5.Render(plain.Project!, "en").Text.Contains("formatData", StringComparison.Ordinal), "A plain locale artifact carries formatData.");
    }

    [Test, NotInParallel, DisplayName("an ESM overlay brings the CLDR data of its messages, an artifact without it borrows the catalog's, and a catalog without the formatters skips their messages")]
    public void OverlayFormatData()
    {
        Ramf2ProjectV5 library = Ramf2EsmV5Tests.CompileProject("shop", "en", ["en", "fr"], false, "off",
            ("en", "total = {{Total: {$n :currency currency=EUR}}}\ncount = {{{$n :number} items}}\n"),
            ("fr", "total = {{Total : {$n :currency currency=EUR}}}\ncount = {{{$n :number} articles}}\n"));
        Ramf2ProjectV5 plain = Ramf2EsmV5Tests.CompileProject("plain", "en", ["en"], false, ("en", "total =\n  .input {$n :number}\n  {{Total: {$n}}}\n"));
        // An application's French overlay with another currency, which the library's runtime does not embed.
        Ramf2ProjectV5 overlay = Ramf2EsmV5Tests.CompileProject("shop", "fr", ["fr"], false, ("fr", "total = {{Total : {$n :currency currency=CHF}}}\n"));
        // Overlays that add languages the library lacks: German symbols and Egyptian Arabic digits come from their formatData.
        Ramf2ProjectV5 added = Ramf2EsmV5Tests.CompileProject("shop", "de", ["de", "ar-EG"], false,
            ("de", "total = {{Summe: {$n :currency currency=EUR}}}\ncount = {{{$n :number} Artikel}}\n"),
            ("ar-EG", "total = {{المجموع {$n :currency currency=EUR}}}\ncount = {{{$n :number} عناصر}}\n"));
        Ramf2ProjectV5 plainOverlay = Ramf2EsmV5Tests.CompileProject("plain", "fr", ["fr"], false, ("fr", "total = {{Total : {$n :currency currency=CHF}}}\n"));
        string directory = Ramf2EsmV5Tests.Write([.. TranslationOutputRenderer.RenderRamf2V5EsmModules(library), .. TranslationOutputRenderer.RenderRamf2V5EsmModules(plain)]);
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "overlay.fr.json"), Ramf2LocaleArtifactV5.Render(overlay, "fr").GetUtf8Bytes());
            File.WriteAllBytes(Path.Combine(directory, "added.de.json"), Ramf2LocaleArtifactV5.Render(added, "de").GetUtf8Bytes());
            File.WriteAllBytes(Path.Combine(directory, "added.ar-EG.json"), Ramf2LocaleArtifactV5.Render(added, "ar-EG").GetUtf8Bytes());
            File.WriteAllBytes(Path.Combine(directory, "library.en.json"), Ramf2LocaleArtifactV5.Render(library, "en").GetUtf8Bytes());
            File.WriteAllBytes(Path.Combine(directory, "plain.en.json"), Ramf2LocaleArtifactV5.Render(plain, "en").GetUtf8Bytes());
            File.WriteAllBytes(Path.Combine(directory, "plain.fr.json"), Ramf2LocaleArtifactV5.Render(plainOverlay, "fr").GetUtf8Bytes());
            string script = Path.Combine(directory, "overlay.mjs");
            File.WriteAllText(script, """
                import { readFile } from "node:fs/promises";
                import { m } from "./shop.esm-v5/messages.js";
                import { decodeLocaleArtifact, formatDynamicMessage, installOverlay } from "./shop.esm-v5/dynamic.js";
                import { decodeLocaleArtifact as decodePlain, installOverlay as installPlain } from "./plain.esm-v5/dynamic.js";
                const artifact = async name => JSON.parse(await readFile(new URL(name, import.meta.url), "utf8"));
                const equal = (actual, expected, label) => { if (JSON.stringify(actual) !== JSON.stringify(expected)) throw new Error(`${label}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`); };
                const attempt = run => { try { return run(); } catch (error) { return `${error.name}: ${error.message}`; } };

                // The French overlay's own currency data.
                const installed = installOverlay(await artifact("overlay.fr.json"));
                if (!installed.ok) throw new Error(JSON.stringify(installed));
                equal([m.total({ n: "12.5" }, { locale: "fr" }), m.total({ n: "12.5" }, { locale: "en" })], ["Total : 12,50\u00a0CHF", "Total: €12.50"], "overlay currency");

                // Added languages format with the number records their formatData brings (#143).
                const german = installOverlay(await artifact("added.de.json")), arabic = installOverlay(await artifact("added.ar-EG.json"));
                equal([german.ok, german.value?.diagnostics, arabic.ok, arabic.value?.diagnostics], [true, [], true, []], "added locales");
                equal([m.total({ n: "1234.5" }, { locale: "de" }), m.count({ n: "1234.5" }, { locale: "de" }), m.count({ n: "1234.5" }, { locale: "ar-EG" }),
                  m.count({ n: "1234.5" }, { locale: "ar-EG-u-nu-latn" })],
                  ["Summe: 1.234,50\u00a0€", "1.234,5 Artikel", "١٬٢٣٤٫٥ عناصر", "1,234.5 عناصر"], "added number records");
                arabic.value.remove(); german.value.remove();

                // Without number records neither the catalog nor the overlay has the language's data: skipped, not formatted wrongly.
                const stripped = await artifact("added.ar-EG.json"); delete stripped.formatData.numbers;
                const missing = installOverlay(stripped);
                equal(missing.value.diagnostics.map(item => `${item.key} ${item.reason}`).sort(), ["count unsupported-locale-data", "total unsupported-locale-data"], "missing number data");
                missing.value.remove();

                // An artifact without formatData borrows the catalog's currency data, as .NET binds it; a currency the catalog
                // lacks fails as in .NET.
                const own = await artifact("library.en.json"); delete own.formatData;
                const decoded = decodeLocaleArtifact(own);
                if (!decoded.ok) throw new Error(JSON.stringify(decoded));
                equal([formatDynamicMessage(decoded.value, "total", { n: "12.5" }), formatDynamicMessage(decoded.value, "count", { n: "1234.5" })], ["Total: €12.50", "1,234.5 items"], "borrowed");
                installed.value.remove();
                const bare = await artifact("overlay.fr.json"); delete bare.formatData;
                const lacking = installOverlay(bare);
                equal(attempt(() => m.total({ n: "12.5" }, { locale: "fr" })), "RangeError: The catalog does not embed currency 'CHF'.", "borrowed without the currency");
                lacking.value.remove();

                // A catalog built without :currency skips such a message in an overlay and rejects an exact artifact that uses it.
                const skipped = installPlain(await artifact("plain.fr.json"));
                equal([skipped.ok, skipped.value?.diagnostics.map(item => `${item.key} ${item.reason}`)], [true, ["total unsupported-function"]], "plain overlay");
                const exact = await artifact("plain.en.json"), currencyMessage = (await artifact("plain.fr.json")).messages.total;
                exact.messages.total = { contentLocale: "en", ast: currencyMessage.ast };
                equal(decodePlain(exact).reason, "RAXTR0023/unsupported-function", "plain artifact");
                """, new UTF8Encoding(false));
            foreach (string host in Ramf2DatePercentConformanceTests.EsmHosts()) Ramf2EsmV5Tests.Run(host, [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test, NotInParallel, DisplayName("a run-time currency or unit outside the declared set fails in .NET and ESM alike")]
    public void UndeclaredValueAtRunTime()
    {
        Ramf2ProjectCompilation result = Compile("price =\n  .input {$code :string}\n  {{{$n :currency currency=$code}}}\ndistance =\n  .input {$u :string}\n  {{{$n :unit unit=$u}}}\n",
            "{\"currencies\":[\"EUR\"],\"units\":[\"meter\"]}");
        Assert.True(result.Success, Diagnostics(result));
        Ramf2ProjectV5 project = result.Project!;
        VerifiedExternalTranslationPack pack = TranslationPackLoader.VerifyAsync(new ExternalTranslationPack(Ramf2LocaleArtifactV5.Render(project, "en").GetUtf8Bytes()),
            Ramf2V1CorpusTests.PackContract(project, "en")).AsTask().GetAwaiter().GetResult();
        string Format(string key, string name, string value)
        {
            try
            {
                return pack.Messages.Single(item => item.Key.Name == key).Message!.Ramf2V5!.Format(
                    [TextArgument.CreateRamf2(name, new TextArgument("_", value)), TextArgument.CreateRamf2("n", new TextArgument("_", 2m))], "en");
            }
            catch (TranslationFormatException exception) { return "error: " + exception.Message; }
        }
        Assert.Equal("€2.00", Format("price", "code", "EUR"), ".NET declared currency");
        Assert.Equal("error: Currency 'USD' is not in the catalog's rax.json formats.currencies.", Format("price", "code", "USD"), ".NET undeclared currency");
        Assert.Equal("2 m", Format("distance", "u", "meter"), ".NET declared unit");
        Assert.Equal("error: Unit 'mile' is not in the catalog's rax.json formats.units.", Format("distance", "u", "mile"), ".NET undeclared unit");

        string directory = Ramf2EsmV5Tests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            string script = Path.Combine(directory, "undeclared.mjs");
            File.WriteAllText(script, """
                import { m } from "./app.esm-v5/messages.js";
                const attempt = run => { try { return run(); } catch (error) { return `${error.name}: ${error.message}`; } };
                const results = [
                  attempt(() => m.price({ n: "2", code: "EUR" }, { locale: "en" })),
                  attempt(() => m.price({ n: "2", code: "USD" }, { locale: "en" })),
                  attempt(() => m.distance({ n: "2", u: "meter" }, { locale: "en" })),
                  attempt(() => m.distance({ n: "2", u: "mile" }, { locale: "en" })),
                ];
                const expected = ["€2.00", "RangeError: Currency 'USD' is not in the catalog's rax.json formats.currencies.", "2 m", "RangeError: Unit 'mile' is not in the catalog's rax.json formats.units."];
                if (JSON.stringify(results) !== JSON.stringify(expected)) throw new Error(JSON.stringify(results));
                """, new UTF8Encoding(false));
            foreach (string host in Ramf2DatePercentConformanceTests.EsmHosts()) Ramf2EsmV5Tests.Run(host, [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }
}
