using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations.Compiler.Tests;

// specs/translations/corpus/ramf2-list-conformance.json is the shared .NET/ESM oracle
// for :rax:list. Each locale's cases compile into one project; .NET formats the
// linked message and the loaded artifact-v5 pack, ESM the generated module and the
// dynamically decoded artifact. Every route must produce the expected string exactly.
[Category("ramf2-semantic-v5")]
internal sealed class Ramf2ListConformanceTests
{
    private sealed record Vector(string Id, string Locale, string Message, JsonObject Arguments, string Expected);

    // The 0.8 families, plus locales whose patterns or rules differ in kind (pt-PT, scripts, suffix patterns).
    // CldrLocaleConformanceTests compares both runtimes for every CLDR list locale.
    private static readonly string[] CoveredLocales =
        ["cs", "da", "de", "en", "es", "fr", "it", "ja", "nb", "nl", "nn", "no", "sv",
         "ar", "he", "ko", "mi", "pl", "pt", "pt-PT", "ru", "sr-Latn", "tr", "zh", "zh-Hant"];

    private static List<Vector> Vectors()
    {
        var corpus = JsonNode.Parse(File.ReadAllBytes(RepositoryPaths.Resolve("specs", "translations", "corpus", "ramf2-list-conformance.json")))!;
        Assert.Equal("48.2", corpus["cldrVersion"]!.GetValue<string>(), "List corpus CLDR pin");
        var vectors = corpus["cases"]!.AsArray().Select(item => new Vector(
            item!["id"]!.GetValue<string>(), item["locale"]!.GetValue<string>(), item["message"]!.GetValue<string>(),
            item["arguments"]!.AsObject(), item["expected"]!.GetValue<string>())).ToList();
        Assert.True(vectors.Count > 40, "The list vectors are missing.");
        Assert.Equal(vectors.Count, vectors.Select(vector => vector.Id).Distinct(StringComparer.Ordinal).Count(), "Duplicate list vector ids.");
        foreach (string family in CoveredLocales)
            Assert.True(vectors.Any(vector => vector.Locale == family), "No list vector covers locale '" + family + "'.");
        return vectors;
    }

    // The compiled groups of this corpus (specs/translations/corpus/compiled): one project per locale, with the cases as
    // vector0, vector1, … in corpus order.
    internal static IEnumerable<CompiledCorpus.Group> CompiledGroups() =>
        Vectors().GroupBy(vector => vector.Locale, StringComparer.Ordinal)
            .Select(group => new CompiledCorpus.Group("list/" + group.Key, "ramf2-list-conformance.json", Project(group.Key, group.ToArray()), group.Key,
                group.Select(vector => vector.Id).ToArray()));

    private static Ramf2ProjectV5 Project(string locale, IReadOnlyList<Vector> vectors)
    {
        var source = new StringBuilder();
        for (int index = 0; index < vectors.Count; index++)
        {
            source.Append("vector").Append(index).Append(" =\n");
            foreach (string line in vectors[index].Message.Split('\n')) source.Append("  ").Append(line).Append('\n');
        }
        return Ramf2EsmV5Tests.CompileProject("lists", locale, [locale], false, "off", (locale, source.ToString()));
    }

    private static TextArgument[] Arguments(JsonObject values) => values.OrderBy(item => item.Key, StringComparer.Ordinal).Select(item =>
    {
        JsonNode value = item.Value!["value"]!;
        TextArgument carrier = item.Value["type"]!.GetValue<string>() switch
        {
            "list" => new TextArgument("_", value.AsArray().Select(element => element!.GetValue<string>()).ToArray()),
            "string" => new TextArgument("_", value.GetValue<string>()),
            string type => throw new InvalidOperationException("Unsupported list corpus carrier " + type),
        };
        return TextArgument.CreateRamf2(item.Key, carrier);
    }).ToArray();

    [Test, DisplayName("RAMF2 list vectors format identically in linked .NET messages and loaded packs")]
    public void DotNet()
    {
        foreach (var group in Vectors().GroupBy(vector => vector.Locale, StringComparer.Ordinal))
        {
            Vector[] vectors = group.ToArray();
            Ramf2ProjectV5 project = Project(group.Key, vectors);
            Ramf2LocaleV5 locale = project.Locales.Single();
            // The pack route reads the committed compiled artifact against its committed contract.
            string compiled = "list/" + group.Key;
            VerifiedExternalTranslationPack pack = CompiledCorpus.Load(compiled);
            for (int index = 0; index < vectors.Length; index++)
            {
                string key = "vector" + index;
                Ramf2TranslationV5 linked = locale.ResolvedResources.Single(item => item.Key == key);
                Ramf2MessageContractV5 contract = project.CanonicalMessages.Single(item => item.Key == key);
                Assert.True(contract.Inputs.Any(input => input.Name == "items" && input.Type == "list"), vectors[index].Id + ": items is not a list input");
                TextArgument[] arguments = Arguments(vectors[index].Arguments);
                CompiledRamf2Message direct = Ramf2V1CorpusTests.Lower(linked.Message with { Inputs = contract.Inputs }, linked.ContentLocale);
                Assert.Equal(vectors[index].Expected, direct.Format(arguments, group.Key), vectors[index].Id + "/linked");
                CompiledRamf2Message loaded = pack.Messages.Single(item => item.Key.Name == CompiledCorpus.Key(compiled, vectors[index].Id)).Message!.Ramf2V5!;
                Assert.Equal(vectors[index].Expected, loaded.Format(arguments, group.Key), vectors[index].Id + "/pack");
            }
        }
    }

    [Test, NotInParallel, DisplayName("RAMF2 list vectors format identically in generated and dynamic ESM")]
    public void Esm()
    {
        foreach (var group in Vectors().GroupBy(vector => vector.Locale, StringComparer.Ordinal))
        {
            Vector[] vectors = group.ToArray();
            Ramf2ProjectV5 project = Project(group.Key, vectors);
            string directory = Ramf2EsmV5Tests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
            try
            {
                File.WriteAllBytes(Path.Combine(directory, "artifact.json"), CompiledCorpus.Artifact("list/" + group.Key));
                var cases = new JsonArray(vectors.Select((vector, index) => (JsonNode)new JsonObject
                {
                    ["id"] = vector.Id, ["key"] = "vector" + index, ["arguments"] = vector.Arguments.DeepClone(), ["expected"] = vector.Expected,
                }).ToArray());
                string script = Path.Combine(directory, "list-vectors.mjs");
                File.WriteAllText(script, """
                    import { readFile } from "node:fs/promises";
                    import { m } from "./lists.esm-v5/messages.js";
                    import { decodeLocaleArtifact, formatDynamicMessage } from "./lists.esm-v5/dynamic.js";
                    const locale =
                    """ + JsonSerializer.Serialize(group.Key) + ";\nconst cases = " + cases.ToJsonString() + ";\n" + """
                    const artifact = decodeLocaleArtifact(JSON.parse(await readFile(new URL("./artifact.json", import.meta.url), "utf8")));
                    if (!artifact.ok) throw new Error(`artifact rejected: ${artifact.reason}`);
                    for (const item of cases) {
                      const inputs = Object.fromEntries(Object.entries(item.arguments).map(([name, value]) => [name, value.value]));
                      const generated = m[item.key](inputs, { locale });
                      if (generated !== item.expected) throw new Error(`${item.id}: expected ${JSON.stringify(item.expected)}, generated ${JSON.stringify(generated)}`);
                      const dynamic = formatDynamicMessage(artifact.value, item.key, inputs, { locale });
                      if (dynamic !== item.expected) throw new Error(`${item.id}: expected ${JSON.stringify(item.expected)}, dynamic ${JSON.stringify(dynamic)}`);
                    }
                    """, new UTF8Encoding(false));
                Ramf2EsmV5Tests.Run("bun", [script], directory);
            }
            finally { Directory.Delete(directory, true); }
        }
    }

    [Test, NotInParallel, DisplayName("RAMF2 list inputs are type-checked arrays of strings in generated ESM")]
    public void EsmInputs()
    {
        Ramf2ProjectV5 project = Ramf2EsmV5Tests.CompileProject("lists", "en", ["en"], false,
            ("en", "names = {{{$names :rax:list}}}\nchoice =\n  .input {$names :rax:list type=disjunction}\n  {{{$names}}}\n"));
        string directory = Ramf2EsmV5Tests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "artifact.json"), Ramf2LocaleArtifactV5.Render(project, "en").GetUtf8Bytes());
            string script = Path.Combine(directory, "inputs.mjs");
            File.WriteAllText(script, """
                import { readFile } from "node:fs/promises";
                import { m } from "./lists.esm-v5/messages.js";
                import { decodeTextReference } from "./lists.esm-v5/transport.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const names = ["Ana", "Bo"];
                check(m.names({ names }, { locale: "en" }) === "Ana and Bo", "array input");
                check(m.choice({ names: Object.freeze(["Ana"]) }, { locale: "en" }) === "Ana", "frozen single-item input");
                for (const invalid of ["Ana", ["Ana", 1], ["Ana", null], { 0: "Ana", length: 1 }, undefined]) {
                  let rejected = false; try { m.names({ names: invalid }, { locale: "en" }); } catch (error) { rejected = error instanceof TypeError; }
                  check(rejected, `invalid list input accepted: ${JSON.stringify(invalid)}`);
                }
                // Transport version 1 carries no list value.
                const { contractFingerprint } = JSON.parse(await readFile(new URL("./artifact.json", import.meta.url), "utf8"));
                for (const names of [["Ana"], "Ana"]) {
                  const reference = decodeTextReference({ version: 1, catalog: "lists", contractFingerprint, key: "names", arguments: { names } });
                  check(!reference.ok && reference.reason === "invalid-argument:names", `list transport accepted: ${JSON.stringify(reference)}`);
                }
                console.log("RAMF2 ESM list inputs OK");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
            string typecheck = Path.Combine(directory, "typecheck.ts");
            File.WriteAllText(typecheck, """
                import { m } from "./lists.esm-v5/messages.js";
                const mutable: string[] = ["Ana", "Bo"];
                const shared: readonly string[] = mutable;
                const text: string = m.names({ names: shared }) + m.choice({ names: mutable }, { locale: "en" });
                // @ts-expect-error a list input is not a single string.
                m.names({ names: "Ana" });
                // @ts-expect-error list items are strings.
                m.names({ names: [1, 2] });
                void text;
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [RepositoryPaths.Resolve("node_modules", "typescript", "bin", "tsc"), "--strict", "--noEmit", "--target", "ES2022", "--module", "NodeNext", "--moduleResolution", "NodeNext", "--lib", "ES2022,DOM", "--skipLibCheck", typecheck], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test, DisplayName("RAMF2 list inputs are typed by :rax:list and reject other uses")]
    public void Semantics()
    {
        Ramf2SemanticResultV5 inferred = Compile("{{{$items :rax:list type=unit style=narrow}}}");
        Assert.True(inferred.Success, string.Join("; ", inferred.Diagnostics.Select(item => item.Id + ": " + item.Message)));
        Assert.Equal("items:list", string.Join("|", inferred.Message!.Inputs.Select(input => input.Name + ":" + input.Type)));
        Ramf2SemanticResultV5 declared = Compile(".input {$items :rax:list}\n.input {$type :string}\n.local $any = {$items :rax:list type=$type}\n{{{$any} {$items}}}");
        Assert.True(declared.Success, string.Join("; ", declared.Diagnostics.Select(item => item.Id + ": " + item.Message)));
        Assert.Equal("items:list|type:string", string.Join("|", declared.Message!.Inputs.Select(input => input.Name + ":" + input.Type)));
        foreach (string rejected in new[]
        {
            "{{{|a, b| :rax:list}}}",
            "{{{1 :rax:list}}}",
            "{{{$items :rax:list type=both}}}",
            "{{{$items :rax:list style=wide}}}",
            "{{{$items :rax:list select=exact}}}",
            "{{{$items :rax:list type=$type}}}",
            ".input {$items :rax:list}\n{{{$items :string}}}",
            ".input {$items :string}\n{{{$items :rax:list}}}",
            "{{{$items :rax:list} {$items :number}}}",
        })
        {
            Ramf2SemanticResultV5 result = Compile(rejected);
            Assert.True(!result.Success && result.Diagnostics.Any(item => item.Id == "RAXTR0065"), "Unexpectedly accepted: " + rejected);
        }
        Ramf2SemanticResultV5 selector = Compile(".input {$items :rax:list}\n.match $items\n* {{any}}");
        Assert.True(!selector.Success, "A list selector was accepted.");
        // The editor and language-server analysis accepts the same function and options.
        Ramf2ResourceDocument analyzed = Ramf2ResourceReader.Analyze(new TranslationSource("translations/en.ramf2",
            Encoding.UTF8.GetBytes("names = {{{$names :rax:list type=unit style=narrow}}}\nother = {$names :rax:list type=disjunction}\n")));
        Assert.Equal(0, analyzed.Diagnostics.Count, string.Join("; ", analyzed.Diagnostics.Select(item => item.Id + ": " + item.Message)));
    }

    [Test, DisplayName("RAMF2 list formatting reports RAXTR0031 for a content locale without CLDR list patterns")]
    public void UnsupportedLocale()
    {
        const string manifest = """{"schemaVersion":1,"catalog":"lists","code":{"namespace":"Example","className":"Text"},"baseLocale":"en","locales":["en","tlh"]}""";
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(new TranslationSource("translations/rax.json", Encoding.UTF8.GetBytes(manifest)),
        [
            new("translations/en.ramf2", Encoding.UTF8.GetBytes("names = {{{$names :rax:list}}}\n")),
            // Without an explicit function the list input still formats with list patterns.
            new("translations/tlh.ramf2", Encoding.UTF8.GetBytes("names = {{{$names}}}\n")),
        ]);
        TranslationDiagnostic diagnostic = result.Diagnostics.Single(item => item.Id == "RAXTR0031");
        Assert.True(diagnostic.Message.Contains("list registry", StringComparison.Ordinal) && diagnostic.Message.Contains("'tlh'", StringComparison.Ordinal), diagnostic.Message);
    }

    private static Ramf2SemanticResultV5 Compile(string text) => Ramf2SemanticCompilerV5.Compile(new TranslationSource("message.mf2", Encoding.UTF8.GetBytes(text)));
}
