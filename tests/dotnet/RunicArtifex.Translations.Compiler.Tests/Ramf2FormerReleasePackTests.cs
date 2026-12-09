using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler.Generation;
using RunicArtifex.Translations.Generated;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

// A translation pack made by the published 0.16.0 tool for its own build (tests/fixtures/translations/generated-0.16.0),
// loaded by the current .NET and web runtimes for the same catalog after the Runic Artifex rename. The pack names the
// execution profile and Translations' markup and options in the former spelling; through 1.0.x the runtimes read it as the
// current format (D096.10), and its contract fingerprint is the current build's (D096.1).
[Category("ramf2-semantic-v5"), NotInParallel]
internal sealed class Ramf2FormerReleasePackTests
{
    private const string FormerProfile = "rmf2-execution-v2";  // rax-rename: keep

    private static string Fixture(params string[] segments) =>
        RepositoryPaths.Resolve(["tests", "fixtures", "translations", "generated-0.16.0", .. segments]);

    // The fixture's catalog as rax migrate leaves it (rax.json, *.ramf2 and the rax: namespace), compiled by the current compiler.
    private static Ramf2ProjectV5 Migrated()
    {
        static byte[] Source(string locale) => Encoding.UTF8.GetBytes(File.ReadAllText(Fixture("source", locale + ".rmf2"))  // rax-rename: keep
            .ReplaceLineEndings("\n").Replace("runic:", "rax:", StringComparison.Ordinal));  // rax-rename: keep
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(
            new TranslationSource("translations/rax.json", File.ReadAllBytes(Fixture("source", "runic.json"))),  // rax-rename: keep
            [new("translations/en.ramf2", Source("en")), new("translations/de.ramf2", Source("de"))]);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(item => item.Message)));
        return result.Project!;
    }

    private static byte[] Pack() => File.ReadAllBytes(Fixture("pack", "acme-table.de.locale-v5.json"));

    [Test, DisplayName("a pack made by 0.16 for its build loads in the current .NET runtime for the same catalog (D096.1, D096.10)")]
    public void DotNetRuntime()
    {
        Ramf2ProjectV5 project = Migrated();
        byte[] pack = Pack();
        using (JsonDocument document = JsonDocument.Parse(pack))
        {
            Assert.Equal(FormerProfile, document.RootElement.GetProperty("profile").GetString(), "the pack's own profile");
            Assert.Equal(project.CallerFingerprint, document.RootElement.GetProperty("contractFingerprint").GetString(), "the fingerprint 0.16 computed");
        }
        TranslationPackContract contract = Contract(project, "de");
        IReadOnlyList<VerifiedTranslationPackMessage> Load(byte[] content) =>
            TranslationPackLoader.VerifyAsync(new ExternalTranslationPack(content), contract).AsTask().GetAwaiter().GetResult().Messages;
        // table_hint is structured (its markup): its plain text.
        var renderer = new Ramf2InlineRenderer(Ramf2MarkupContract.Link(project.MarkupContract));
        string Format(IReadOnlyList<VerifiedTranslationPackMessage> messages, string key, params TextArgument[] arguments)
        {
            CompiledRamf2Message message = messages.Single(item => item.Key.Name == key).Message!.Ramf2V5!;
            return key == "table_hint" ? renderer.ToPlainText(key, message.FormatContent(arguments, "de")) : message.Format(arguments, "de");
        }

        IReadOnlyList<VerifiedTranslationPackMessage> former = Load(pack);
        IReadOnlyList<VerifiedTranslationPackMessage> currentBuild = Load(Ramf2LocaleArtifactV5.Render(project, "de").GetUtf8Bytes());
        Assert.Equal("table_empty|table_followers|table_help|table_hint|table_rows", string.Join('|', former.Select(static item => item.Key.Name)));
        // The pack's corrected text; the other messages format as the current build's own artifact does, markup and the
        // option in the former namespace included.
        Assert.Equal("Noch keine Zeilen", Format(former, "table_empty"));
        foreach ((string key, TextArgument[] arguments) in new[]
        {
            ("table_rows", new[] { new TextArgument("count", 1L) }),
            ("table_hint", Array.Empty<TextArgument>()),
            ("table_followers", new[] { new TextArgument("count", 1_500_000m) }),
        })
            Assert.Equal(Format(currentBuild, key, arguments), Format(former, key, arguments), key);
        Assert.Equal("Drücke Enter zum Bearbeiten", Format(former, "table_hint"));

        // The 0.16 build's own German artifact loads as well, and formats as the current build's.
        IReadOnlyList<VerifiedTranslationPackMessage> shipped = Load(File.ReadAllBytes(Fixture("output", "acme-table.de.locale-v5.json")));
        Assert.Equal(Format(currentBuild, "table_empty"), Format(shipped, "table_empty"), "shipped artifact");

        // Only names are respelled, never text: a former-namespace name in literal text stays as it is.
        JsonObject literal = JsonNode.Parse(pack)!.AsObject();
        literal["messages"]!["table_empty"]!["ast"]!["variants"]![0]!["nodes"]![0]!["value"] = "runic:strong";  // rax-rename: keep
        Assert.Equal("runic:strong", Format(Load(Encoding.UTF8.GetBytes(literal.ToJsonString())), "table_empty"));  // rax-rename: keep

        // A pack of another profile is still rejected.
        JsonObject other = JsonNode.Parse(pack)!.AsObject();
        other["profile"] = "rmf1-execution-v1";
        try
        {
            _ = Load(Encoding.UTF8.GetBytes(other.ToJsonString()));
            throw new InvalidOperationException("A pack of another profile was accepted.");
        }
        catch (TranslationPackException exception)
        {
            Assert.Equal(TranslationPackFailureReason.MessageGrammarVersionMismatch, TranslationPackFailure.GetReason(exception), "another profile");
        }
    }

    [Test, DisplayName("a pack made by 0.16 for its build loads in the current web runtime for the same catalog (D096.10)")]
    public void WebRuntime()
    {
        Ramf2ProjectV5 project = Migrated();
        string directory = Ramf2EsmV5Tests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllBytes(Path.Combine(directory, "pack.de.json"), Pack());
            string script = Path.Combine(directory, "test.mjs");
            File.WriteAllText(script, """
                import { readFile } from "node:fs/promises";
                import { m } from "./acme-table.esm-v5/messages.js";
                import { decodeLocalePack, formatDynamicMessage, installLocalePack } from "./acme-table.esm-v5/dynamic.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);
                const pack = new Uint8Array(await readFile(new URL("pack.de.json", import.meta.url)));

                // The exact-fingerprint path: the pack of the 0.16 build is this build's.
                const decoded = await decodeLocalePack(pack, "de");
                check(decoded.ok, JSON.stringify(decoded));
                equal(formatDynamicMessage(decoded.value, "table_empty"), "Noch keine Zeilen", "corrected text");
                equal(formatDynamicMessage(decoded.value, "table_rows", { count: 1 }), "1 Zeile", "plural");
                equal(formatDynamicMessage(decoded.value, "table_followers", { count: 1500000 }), m.table_followers({ count: 1500000 }, { locale: "de" }), "an option in the former namespace");

                // As an overlay: no diagnostics, and the message functions show its text.
                const installed = await installLocalePack(pack, { locale: "de" });
                check(installed.ok, JSON.stringify(installed)); equal(installed.value.diagnostics.length, 0, "no diagnostics");
                equal(m.table_empty({ locale: "de" }), "Noch keine Zeilen", "overlay text");

                // Only names are respelled, never text.
                const literal = JSON.parse(new TextDecoder().decode(pack));
                literal.messages.table_empty.ast.variants[0].nodes[0].value = "runic:strong"; // rax-rename: keep
                const kept = await decodeLocalePack(new TextEncoder().encode(JSON.stringify(literal)), "de");
                check(kept.ok, JSON.stringify(kept)); equal(formatDynamicMessage(kept.value, "table_empty"), "runic:strong", "literal text"); // rax-rename: keep
                console.log("ok");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
            Ramf2EsmV5Tests.Run("node", [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static TranslationPackContract Contract(Ramf2ProjectV5 project, string locale) => TranslationPackContract.CreateRamf2V5(
        project.Id, locale, project.CallerFingerprint,
        project.CanonicalMessages.Select(message => TranslationPackMessageContract.FromRamf2Inputs(
            new TranslationKey(project.Id, message.Id, message.Key), Inputs(message.Inputs))).ToArray(), project.MarkupContract);

    private static CompiledRamf2Input[] Inputs(IReadOnlyList<Ramf2InputV5> inputs) =>
        inputs.Select(item => new CompiledRamf2Input(item.Name, item.Type switch
        {
            "string" => TextArgumentType.String, "int64" => TextArgumentType.Int, "decimal" => TextArgumentType.Number,
            "boolean" => TextArgumentType.Bool, "date" => TextArgumentType.Date, "time" => TextArgumentType.Time,
            "datetime" => TextArgumentType.DateTime, "guid" => TextArgumentType.Guid, "list" => TextArgumentType.List,
            _ => throw new InvalidOperationException("Unknown test carrier."),
        })).ToArray();
}
