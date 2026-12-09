using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations.Compiler.Tests;

[Category("ramf2-semantic-v5"), NotInParallel]
internal sealed class Ramf2V1CorpusTests
{
    private static string Root => RepositoryPaths.Resolve("specs", "translations", "corpus", "ramf2-v1");

    [Test, DisplayName("RAMF2 v1 corpus freezes the linked contract layouts fingerprints and artifacts")]
    public void Contract()
    {
        using JsonDocument index = Index();
        Ramf2ProjectV5 project = Compile();
        JsonElement contracts = index.RootElement.GetProperty("contracts");
        Assert.Equal(2, index.RootElement.GetProperty("corpusVersion").GetInt32());
        Assert.Equal("rax-ramf2-v1-conformance", index.RootElement.GetProperty("identity").GetString());
        Assert.Equal("ramf2-execution-v2", Ramf2ProjectV5.Profile);
        Assert.Equal(contracts.GetProperty("messageAstVersion").GetInt32(), Ramf2ProjectV5.MessageGrammarVersion);
        Assert.Equal(contracts.GetProperty("localeArtifactVersion").GetInt32(), Ramf2LocaleArtifactV5.ArtifactVersion);
        Assert.Equal(contracts.GetProperty("runtimeAbiVersion").GetInt32(), Ramf2ProjectV5.RuntimeAbiVersion);
        Assert.Equal(contracts.GetProperty("generatedNameVersion").GetInt32(), Ramf2GeneratedNamesV1.Version);
        using (JsonDocument markup = JsonDocument.Parse(project.MarkupContract))
            Assert.Equal(contracts.GetProperty("markupContractVersion").GetInt32(), markup.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(string.Join('|', index.RootElement.GetProperty("canonicalKeys").EnumerateArray().Select(item => item.GetString())),
            string.Join('|', project.CanonicalMessages.Select(item => item.Key)));
        Assert.Equal(string.Join('|', index.RootElement.GetProperty("localeOnlyKeys").EnumerateArray().Select(item => item.GetString())),
            string.Join('|', project.ExtraMessages.Select(item => item.Key)));
        Assert.True(project.CanonicalMessages.All(message => message.Key != "locale_extra"), "Locale extra leaked into the canonical API.");
        Assert.Equal(string.Join('|', index.RootElement.GetProperty("locales").EnumerateArray().Select(item => item.GetProperty("requested").GetString() + ":" + (item.GetProperty("fallback").GetString() ?? "")).Order(StringComparer.Ordinal)),
            string.Join('|', project.Locales.Select(item => item.Tag + ":" + (item.FallbackTag ?? "")).Order(StringComparer.Ordinal)), "Locale fallback contract");
        Assert.Equal("single-read-getter|null-prototype-inputs|own-undefined-optionals|nonadditive-rejection-taxonomy",
            string.Join('|', index.RootElement.GetProperty("esmObjectCases").EnumerateArray().Select(item => item.GetString())), "ESM hostile-object contract");
        JsonElement deterministic = index.RootElement.GetProperty("determinism");
        Assert.Equal(deterministic.GetProperty("callerFingerprint").GetString(), project.CallerFingerprint, "Caller fingerprint golden");
        Assert.Equal(deterministic.GetProperty("sourceHash").GetString(), project.SourceHash, "Source hash golden");

        Ramf2ProjectV5[] layouts = Layouts(index).ToArray();
        Assert.Equal("crlf", index.RootElement.GetProperty("layouts").EnumerateArray().Single(item => item.GetProperty("id").GetString() == "flat").GetProperty("newline").GetString(),
            "The composition corpus no longer exercises CRLF framing.");
        Assert.Equal(1, layouts.Select(layout => layout.CallerFingerprint).Distinct(StringComparer.Ordinal).Count(),
            "Equivalent logical layouts changed the caller contract.");
        Assert.Equal("checkout.cart.title", string.Join('.', layouts[^1].CanonicalMessages.Single().Path));

        Ramf2ProjectV5 reversed = Compile(reverse: true);
        Assert.Equal(project.CallerFingerprint, reversed.CallerFingerprint, "Input enumeration changed caller fingerprint.");
        Assert.Equal(project.SourceHash, reversed.SourceHash, "Input enumeration changed source hash.");
        foreach (Ramf2LocaleV5 locale in project.Locales)
        {
            TranslationGeneratedOutput first = Ramf2LocaleArtifactV5.Render(project, locale.Tag);
            TranslationGeneratedOutput second = Ramf2LocaleArtifactV5.Render(reversed, locale.Tag);
            Assert.Equal(first.Text, second.Text, "Locale artifact bytes changed with input enumeration for " + locale.Tag);
            Assert.Equal(first.Sha256, second.Sha256, "Locale artifact digest changed with input enumeration for " + locale.Tag);
            Assert.Equal(deterministic.GetProperty("localeArtifactSha256").GetProperty(locale.Tag).GetString(), first.Sha256,
                "Locale artifact digest golden for " + locale.Tag);
            Assert.Equal(first.Sha256, "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(CompiledCorpus.Artifact("ramf2-v1/" + locale.Tag))),
                "Committed compiled artifact for " + locale.Tag);
        }
        TranslationGeneratedOutput[] artifacts = project.Locales.Select(locale => Ramf2LocaleArtifactV5.Render(project, locale.Tag)).ToArray();
        TranslationGeneratedOutput manifest = TranslationOutputRenderer.RenderRamf2V5AssetManifestJson(project, artifacts);
        Assert.Equal(deterministic.GetProperty("assetManifestSha256").GetString(), manifest.Sha256, "Asset manifest digest golden");
        Assert.Equal(manifest.Text, TranslationOutputRenderer.RenderRamf2V5AssetManifestJson(project, artifacts.Reverse()).Text,
            "Asset manifest was not deterministic.");

        JsonElement references = index.RootElement.GetProperty("referencedEvidence");
        foreach (System.Text.Json.JsonProperty reference in references.EnumerateObject())
        {
            if (reference.Value.ValueKind == JsonValueKind.String)
                Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Root, reference.Value.GetString()!))), "Missing referenced evidence: " + reference.Value.GetString());
            else foreach (JsonElement path in reference.Value.EnumerateArray())
                Assert.True(File.Exists(Path.GetFullPath(Path.Combine(Root, path.GetString()!))), "Missing referenced evidence: " + path.GetString());
        }
    }

    [Test, DisplayName("RAMF2 v1 corpus agrees across linked .NET loaded packs generated ESM and dynamic ESM packs")]
    public void Execution()
    {
        using JsonDocument index = Index();
        Ramf2ProjectV5 project = Compile();
        var renderer = new Ramf2InlineRenderer(project.MarkupContract);
        // The pack route reads the committed compiled artifacts against their committed contracts.
        var verified = new Dictionary<string, VerifiedExternalTranslationPack>(StringComparer.Ordinal);
        foreach (Ramf2LocaleV5 locale in project.Locales) verified.Add(locale.Tag, CompiledCorpus.Load("ramf2-v1/" + locale.Tag));

        foreach (JsonElement test in index.RootElement.GetProperty("executions").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            string locale = test.GetProperty("locale").GetString()!;
            string key = test.GetProperty("key").GetString()!;
            JsonElement expected = test.GetProperty("expected");
            Ramf2LocaleV5 linkedLocale = project.Locales.Single(item => item.Tag == locale);
            Ramf2TranslationV5 linked = linkedLocale.ResolvedResources.Single(item => item.Key == key);
            Ramf2MessageContractV5 messageContract = project.CanonicalMessages.Concat(project.ExtraMessages).Single(item => item.Key == key);
            TextArgument[] arguments = Arguments(test.GetProperty("arguments"));
            CompiledRamf2Message direct = Lower(linked.Message with { Inputs = messageContract.Inputs }, linked.ContentLocale);
            Check(id + "/linked", key, direct, arguments, locale, expected, renderer, test);
            Assert.Equal(expected.GetProperty("contentLocale").GetString(), linked.ContentLocale, id + "/linked content locale");

            CompiledRamf2Message loaded = verified[locale].Messages.Single(item => item.Key.Name == key).Message!.Ramf2V5!;
            Check(id + "/pack", key, loaded, arguments, locale, expected, renderer, test);
            Assert.Equal(expected.GetProperty("contentLocale").GetString(), loaded.ContentLocale, id + "/pack content locale");
        }

        RunEsm(project, index.RootElement);
    }

    // The rejection cases are recipes over the committed German artifact (packBase), read against its committed contract.
    [Test, DisplayName("RAMF2 v1 corpus pack rejection taxonomy holds in .NET for the committed artifact and recipes")]
    public void InvalidPacks()
    {
        using JsonDocument index = Index();
        byte[] artifact = PackBase(index);
        TranslationPackContract contract = CompiledCorpus.PackContract("ramf2-v1/de");
        foreach (JsonElement test in index.RootElement.GetProperty("invalidPacks").EnumerateArray())
        {
            string expected = test.GetProperty("rejection").GetString()!;
            byte[] bytes = CompiledCorpus.Apply(artifact, test);
            try
            {
                _ = TranslationPackLoader.VerifyAsync(new ExternalTranslationPack(bytes), contract).AsTask().GetAwaiter().GetResult();
                throw new InvalidOperationException("Invalid pack was accepted: " + test.GetProperty("id").GetString());
            }
            catch (TranslationPackException exception)
            {
                Assert.Equal(expected, exception.RejectionId, test.GetProperty("id").GetString());
            }
        }
    }

    [Test, DisplayName("RAMF2 v1 corpus pack rejection taxonomy holds in ESM for the committed artifact and recipes")]
    public void InvalidPacksEsm()
    {
        using JsonDocument index = Index();
        RunEsmInvalid(Compile(), index.RootElement, PackBase(index));
    }

    private static byte[] PackBase(JsonDocument index) => File.ReadAllBytes(Path.Combine(Root, index.RootElement.GetProperty("packBase").GetString()!));

    private static IEnumerable<Ramf2ProjectV5> Layouts(JsonDocument index)
    {
        foreach (JsonElement layout in index.RootElement.GetProperty("layouts").EnumerateArray())
        {
            string config = layout.TryGetProperty("mountPath", out JsonElement mount)
                ? ",\"sourceRoots\":[{\"path\":" + JsonSerializer.Serialize(mount.GetString()) + ",\"namespace\":" + layout.GetProperty("namespace").GetRawText() + "}]"
                : string.Empty;
            string manifest = "{\"schemaVersion\":1,\"catalog\":\"layout\",\"code\":{\"namespace\":\"Corpus\",\"className\":\"LayoutText\"},\"baseLocale\":\"en\",\"locales\":[\"en\"]" + config + "}";
            TranslationSource project = new("translations/rax.json", Encoding.UTF8.GetBytes(manifest));
            string text = File.ReadAllText(Path.Combine(Root, layout.GetProperty("source").GetString()!));
            if (layout.TryGetProperty("newline", out JsonElement newline) && newline.GetString() == "crlf")
                text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal);
            TranslationSource source = new(layout.GetProperty("logicalPath").GetString()!, Encoding.UTF8.GetBytes(text));
            Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(project, [source]);
            Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(item => item.Id + ": " + item.Message)));
            yield return result.Project!;
        }
    }

    // Pinned before the readable C# surface (W220-002) was added. The readable file is a new,
    // separate output; the encoded C# files and ESM must not change. Re-pinned for markup
    // contract v2 / RAMF2 ABI 3 (W220-004): CatalogData and Registration (ABI marker, v2 contract
    // JSON, fingerprint), runtime.js/.d.ts, transport.js and the web manifest changed; Keys,
    // Accessors and messages.js are unchanged. Re-pinned for the document profile (W220-004):
    // every message contract gains "content":"inline" and "skeletons":[] (all corpus messages are
    // inline), which changes the contract fingerprint and the embedded contract JSON only.
    // Re-pinned for the document runtime (W220-004): runtime.js gains document validation,
    // createDocumentRenderer and document plain text; runtime.d.ts, messages.d.ts, dynamic.d.ts
    // and transport.d.ts gain the LocalizedDocument types; the web manifest changes only in the
    // sha256 and byteLength of those five assets. All C# outputs and locale artifacts are unchanged.
    // Re-pinned for the #39 review: runtime.js applies custom plain-text bindings only to explicit
    // and alternateText tags and skips empty blocks; runtime.d.ts gains the toPlainText overload for
    // LocalizedContent | LocalizedDocument. The web manifest changes only for those two assets.
    // Re-pinned for the DOM document adapter (W220-005): runtime.js gains createDomDocumentRenderer and
    // runtime.d.ts its declaration (Element | DocumentFragment targets); the web manifest changes only
    // for those two assets. Re-pinned for a comment in runtime.js that states the empty-block rule precisely.
    // Re-pinned for W250-016: the C# registration gains the synchronous CreateManager. Every other output is unchanged.
    // EncodedOutputDigest covers output without the readable surface, so it is unchanged by W250-017. With the readable
    // surface, W250-017 adds [EditorBrowsable(Never)] to each encoded key and accessor that has a readable member.
    // Re-pinned for W300-009: runtime.js gains :rax:list, the generated CLDR list patterns and the Japanese
    // plural rules, in both digests. Every other output is unchanged.
    // Re-pinned for W300-010: transport.js gains transport version 2 (createTextReference, resolveTextReference) and
    // transport.d.ts its types, in both digests. Every other output is unchanged.
    // Re-pinned for #72: runtime.js resolves an empty locale through the unsupported-locale policy, in both digests.
    // Every other output is unchanged.
    // Re-pinned for #87: the C# CatalogData embeds each locale as data read on first use and splits definitions and
    // external pack contracts into small methods, in both digests. Every other output is unchanged.
    // Re-pinned for #86: runtime.js and transport.js accept a finite number for a decimal input, transport.js imports
    // decimal, and messages.d.ts types decimal inputs as Ramf2Decimal | string | number, in both digests.
    // Re-pinned for #85: message modules write text-and-placeholder messages as parts, other messages as minified JSON,
    // and share a fallback's object; runtime.js gains freezeGeneratedText and freezeGeneratedPattern, in both digests.
    // Re-pinned for #98: runtime.js groups :integer and :number by useGrouping (default auto) with the pinned CLDR
    // minimumGroupingDigits in its locale data, in both digests. Every other output is unchanged.
    // Re-pinned for #96: runtime.js exports projectMarkup and passes unbound project tags to factory.element, and
    // runtime.d.ts declares projectMarkup, in both digests. Every other output is unchanged.
    // Re-pinned for W315-019: runtime.js exports localeDirection and carries CLDR's right-to-left scripts in its locale
    // data, and runtime.d.ts declares localeDirection, in both digests. Every other output is unchanged.
    // Re-pinned for TR-2 (0.8): generated C# calls the runtime through RunicArtifex.Translations.Generated
    // (GeneratedCatalogSupport, CompiledRamf2*, TranslationsCompatibility) and the readable surface implements
    // IReadableMessages; transport.js writes only version 2 and transport.d.ts drops the version 1 createTextReference
    // overload, in both digests.
    // Re-pinned for TR-0.9 TE: messages.js exports the module namespace m, message modules carry their own contract in a
    // pure call, runtime.js keeps only the markup contracts and dynamic.js the catalog's contract tables; messages.d.ts
    // documents members with the base text; the C# accessors gain base-text summaries and the References factories, in
    // both digests.
    // Re-pinned for TR 0.9 batch TC: runtime.js formats localized dates, times, time zones and percentages by the shared
    // rules, in the requested locale when it shares the content language, accepts Date and offset date-time inputs and
    // exports getRequestedLocale, getMessageLocale and onFallback; message modules pass the requested locale;
    // transport.js writes a Date input; runtime.d.ts and messages.d.ts declare them, in both digests.
    // Re-pinned for the TC review: runtime.js compares implied scripts and drops extensions for the formatting locale,
    // reads the local zone per call with configureTimeZoneResolver, writes other calendars' full years and one bidi mark
    // per run, and keeps the requested tag in createLocaleSource; server.js scopes the requested tag and zone per
    // request; runtime.d.ts and server.d.ts declare them, in both digests.
    // Re-pinned for merging TC with TE: message modules call the runtime with the requested locale, and runtime.js
    // reads getMessageLocale's content locales from its own table (messageLocaleTable) rather than the contract tables
    // that moved to dynamic.js, in both digests.
    // Re-pinned for T1a/T1b (0.9): generated C# adds the XText(ITranslationContext) constructor and
    // XCatalog.Registration, and gives the XText(ITranslationManager) constructor OverloadResolutionPriority(1) so
    // new XText(null) still compiles, in both digests. Every other output is unchanged.
    // Re-pinned for merging T1a/T1b with main (TE, TC, TD): the context constructor sits before the base-text
    // accessor summaries and the References factories, in both digests.
    // Re-pinned for merging TB (#131) with TC and TE: runtime.js embeds the catalog's CLDR tables (likely subtags,
    // parents, aliases, plural selectors, lists, relative time) and negotiates locales, and the C# registration adds
    // SupportedLocales, ResolveLocale and CreateManagerFromPreferences[Async], in both digests.
    // Re-pinned for merging TB with T1a/T1b: the registration has both SupportedLocales/ResolveLocale and Registration,
    // and runtime.js prefers, among equal maximized locales, the one nearest in the preference's CLDR chain
    // (en-US-posix to en-US before en), in both digests.
    // Re-pinned for T1g (0.9): the generated base ABI check is a call, TranslationsCompatibility.EnsureRuntimeAbi(1),
    // in both digests.
    // Re-pinned for merging T1g with main (TE, TC, TD) through T1a/T1b, in both digests.
    // Re-pinned for merging TB (#131) with T1g (#132), in both digests.
    // Re-pinned for T1c (0.9): the shared locale channel in runtime.js, server.js and transport.js, in both digests.
    // Re-pinned for web overlays (0.9): message modules call formatMessage, dynamic.js carries the overlay API and the locale
    // fallbacks, in both digests.
    // Re-pinned for merging main (TB #131) into T1c, with ordered resolver removal, in both digests.
    // Re-pinned for TR 0.9 batch TJ: <Class>Catalog.SourceHash and Ramf2MarkupContract are static properties rather than
    // constants, so .NET Hot Reload applies text-only catalog edits, in both digests (C# only).
    // Re-pinned for the TJ Hot Reload review: Registration reads the markup contract through static () => Ramf2MarkupContract,
    // so overlays follow a Hot Reload update of it, in both digests (C# only).
    // Re-pinned for merging the TJ Hot Reload review with TB (#131), in both digests.
    // Re-pinned for merging the formatting follow-ups (#148) with main (TJ, TI), and for their review (ESM caches by CLDR
    // data ID, relative time in the formatting locale, ungrouped integers in the locale's digits), in both digests.
    // Re-pinned for T2f (0.9): runtime.js carries the catalog's bidiIsolation, isolates placeholders with MF2's default
    // bidi strategy, accepts u:dir on every function, takes a locale's direction from the pinned likely subtags first and
    // gives createDomDocumentRenderer a pageDirection; runtime.d.ts declares it;
    // the C# output of this left-to-right corpus is unchanged, in both digests.
    // Re-pinned for the T2f review: runtime.js carries bidiIsolation as "default", "on" or "off" and decides "default" per
    // call from the requested, catalog and content locales, isolates list items, rejects a variable u:dir, exports
    // removeBidiIsolates, adds localeDirection to createLocaleSource and defaults pageDirection to <html dir> or the active
    // locale; runtime.d.ts declares them; the C# output of this corpus (default) is unchanged, in both digests.
    // Re-pinned for merging T2f (#146) with main (TJ, TI, #148), in both digests.
    // Re-pinned for T1f (0.9): Registration also creates the readable surface, beside the readable surface only.
    // Re-pinned for merging T1f (#145) with main (TJ Hot Reload), beside the readable surface only.
    // Re-pinned for merging T1f (#145) with the formatting follow-ups (#148), beside the readable surface only.
    // Re-pinned for merging T2f (#146) with T1f (#145), beside the readable surface only.
    // Re-pinned for merging T1c (#142) with main (#136-#140), in both digests.
    // Re-pinned for merging T1c (#142) with main (#145, #146, #148), in both digests.
    // Re-pinned for merging T1c (with main, TB #131) into the web overlays, with .NET overlay precedence, in both digests.
    // Re-pinned for merging T1c/T4b (#143) with T1c (#142) and main (#145, #146, #148), in both digests.
    // Re-pinned for TK (currency, units, compact notation): the ESM runtime validates the new functions' options, accepts
    // namespaced options and an artifact's formatData, and carries stubs for the formatters it leaves out, in both digests (ESM only), after merging T1c (#142) and the web overlays (#143).
    // Re-pinned for the TK review: an artifact's number records (formatData.numbers), the strict format data rules and the
    // marked function and option entries that a catalog without the formatters leaves out, in both digests (ESM only).
    // Re-pinned for D072.2 T2: the C# CatalogData embeds each locale's JSON as DEFLATE data with its length, read with
    // GeneratedCatalogSupport.ReadDeflatedValues, and the C# requires RAMF2 runtime ABI 4, in both digests (C# only).
    // Re-pinned for D072.2 T3: the C# CatalogData reads its definitions and external-pack contracts from one message
    // table (GeneratedCatalogSupport.ReadDefinitions, CreatePackContract), the keys are created from it in one loop
    // (CreateKeys), and the accessors call shared __Format/__FormatContent bodies with typed CreateArgument overloads,
    // in both digests (C# only).
    // Re-pinned for sdk#1109: XCatalog.Ramf2MarkupContract inflates the contract JSON from DEFLATE data in
    // CatalogData (GeneratedCatalogSupport.ReadDeflatedText) instead of a UTF-16 literal, in both digests (C# only).
    // Re-pinned for #212: runtime.js declares the catalog's pseudoLocales (none here) and leaves them out of locale fallback
    // and negotiation, in both digests (ESM only).
    // Re-pinned for merging sdk#1109 (C#) with #212 (ESM), in both digests.
    // Re-pinned for D077.16: an accessor with one input calls a shared body per input type (__Format_string and so on),
    // several inputs and reference fallback arguments are collection expressions, in both digests (C# only).
    // Re-pinned for D077.16, RAMF2 ABI 5: the C# embeds each locale's binary locale data and the message table as DEFLATE
    // data (GeneratedCatalogSupport.ReadDeflatedBinaryValues, InflateData) and requires ABI 5, in both digests (C# only).
    // Re-pinned for D077.16, markup contract v3: the C# of RAMF2 ABI 5 and dynamic.js embed the contract without its
    // default-shaped entries, in both digests (C# and ESM).
    // Re-pinned for the bounded contract comparison: the ESM runtime compares markup contracts entry by entry and writes
    // each v3 default entry once, in both digests (ESM only).
    // Re-pinned for D096.8 and D096.10: the ESM runtime publishes the shared locale channel under its former name too and
    // reads locale artifacts of releases from before the Runic Artifex rename in the current spelling, in both digests
    // (ESM only).
    private const string EncodedOutputDigest = "b29a205f23af5878bbe1dd588f19cc79feb92c8d47f42e1cb47d798abffecdf8";
    private const string HiddenEncodedOutputDigest = "1fadde361ee8d1d3221189b5f14a5311a6d637d4b5ec7b2b9677d25ada7e39af";
    private static readonly string[] CorpusSources = ["en.ramf2", "de.ramf2", "fr.ramf2"];

    [Test, DisplayName("RAMF2 v1 corpus encoded C# and ESM outputs stay byte-identical and only hide members beside the readable surface")]
    public void EncodedOutputs()
    {
        Ramf2ProjectV5 project = Compile();
        Assert.Equal(EncodedOutputDigest, Digest(project, readableSurface: false), "Encoded C# and ESM output digest");
        Assert.Equal(HiddenEncodedOutputDigest, Digest(project, readableSurface: true), "Encoded C# and ESM output digest beside the readable surface");
        Assert.True(TranslationCompiler.CompileRamf2ProjectV5(new TranslationSource("translations/rax.json", File.ReadAllBytes(Path.Combine(Root, "rax.json"))),
            CorpusSources.Select(path => new TranslationSource("translations/" + path, File.ReadAllBytes(Path.Combine(Root, path)))))
            .Diagnostics.All(diagnostic => diagnostic.Id != "RAXTR0069"), "The corpus reported a readable-name warning.");
    }

    private static string Digest(Ramf2ProjectV5 project, bool readableSurface)
    {
        TranslationGeneratedOutput[] outputs =
        [
            TranslationOutputRenderer.RenderRamf2V5CSharpKeys(project, readableSurface),
            TranslationOutputRenderer.RenderRamf2V5CSharpAccessors(project, readableSurface),
            TranslationOutputRenderer.RenderRamf2V5CSharpCatalogData(project),
            TranslationOutputRenderer.RenderRamf2V5CSharpRegistration(project, readableSurface: readableSurface),
            .. TranslationOutputRenderer.RenderRamf2V5EsmModules(project),
        ];
        return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join("\n", outputs.Select(output => output.RelativePath + " " + output.Sha256)))));
    }

    internal static Ramf2ProjectV5 Compile(bool reverse = false)
    {
        using JsonDocument index = Index();
        JsonElement project = index.RootElement.GetProperty("project");
        TranslationSource manifest = new("translations/rax.json", File.ReadAllBytes(Path.Combine(Root, project.GetProperty("manifest").GetString()!)));
        TranslationSource[] sources = project.GetProperty("sources").EnumerateArray()
            .Select(path => new TranslationSource("translations/" + path.GetString(), File.ReadAllBytes(Path.Combine(Root, path.GetString()!)))).ToArray();
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(manifest, reverse ? sources.Reverse() : sources);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(item => item.Id + ": " + item.Message)));
        return result.Project!;
    }

    private static JsonDocument Index() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "index.json")));

    internal static TranslationPackContract PackContract(Ramf2ProjectV5 project, string locale)
    {
        HashSet<string> resolved = project.Locales.Single(item => item.Tag == locale).ResolvedResources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        Ramf2MessageContractV5[] canonical = project.CanonicalMessages.OrderBy(item => item.Id).ToArray();
        Ramf2MessageContractV5[] extras = project.ExtraMessages.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        var definitions = canonical.Select(item => (Contract: item, Id: item.Id, Canonical: true))
            .Concat(extras.Select((item, index) => (Contract: item, Id: canonical.Length + index, Canonical: false)))
            .Where(item => item.Canonical || resolved.Contains(item.Contract.Key));
        return TranslationPackContract.CreateRamf2V5(project.Id, locale, project.CallerFingerprint,
            definitions.Select(item => TranslationPackMessageContract.FromRamf2Inputs(
                new TranslationKey(project.Id, item.Id, item.Contract.Key), Inputs(item.Contract.Inputs))).ToArray(), project.MarkupContract);
    }

    private static CompiledRamf2Input[] Inputs(IReadOnlyList<Ramf2InputV5> inputs) =>
        inputs.Select(item => new CompiledRamf2Input(item.Name, Type(item.Type))).ToArray();

    internal static TextArgumentType Type(string type) => type switch
    {
        "string" => TextArgumentType.String, "int64" => TextArgumentType.Int, "decimal" => TextArgumentType.Number,
        "boolean" => TextArgumentType.Bool, "date" => TextArgumentType.Date, "time" => TextArgumentType.Time,
        "datetime" => TextArgumentType.DateTime, "guid" => TextArgumentType.Guid, "list" => TextArgumentType.List,
        _ => throw new InvalidOperationException("Unknown corpus carrier " + type),
    };

    private static TextArgument[] Arguments(JsonElement values) => values.EnumerateObject().Select(item =>
    {
        string type = item.Value.GetProperty("type").GetString()!;
        string value = item.Value.GetProperty("value").GetString()!;
        TextArgument carrier = type switch
        {
            "string" => new TextArgument("_", value),
            "int64" => new TextArgument("_", long.Parse(value, CultureInfo.InvariantCulture)),
            "decimal" => new TextArgument("_", decimal.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture)),
            _ => throw new InvalidOperationException("Unsupported corpus argument carrier " + type),
        };
        return TextArgument.CreateRamf2(item.Name, carrier);
    }).ToArray();

    internal static CompiledRamf2Message Lower(Ramf2MessageV5 message, string contentLocale)
    {
        CompiledRamf2Message lowered = Ramf2RuntimeV5Tests.Lower(message);
        return new CompiledRamf2Message(lowered.Inputs.ToArray(), lowered.Declarations.ToArray(), lowered.Selectors.ToArray(), lowered.Variants.ToArray(), contentLocale);
    }

    private static void Check(string id, string key, CompiledRamf2Message message, TextArgument[] arguments, string locale,
        JsonElement expected, Ramf2InlineRenderer renderer, JsonElement test)
    {
        if (expected.GetProperty("kind").GetString() == "text")
            Assert.Equal(expected.GetProperty("value").GetString(), message.Format(arguments, locale), id);
        else
        {
            LocalizedTextContent content = message.FormatContent(arguments, locale);
            Assert.Equal(string.Join('|', expected.GetProperty("markup").EnumerateArray().Select(item => item.GetString())),
                string.Join('|', content.Nodes.Span.ToArray().Where(item => item.Kind is LocalizedTextContentNodeKind.ElementStart or LocalizedTextContentNodeKind.ElementStandalone).Select(item => item.Value)),
                id + " structured markup");
            var slots = new Dictionary<string, InlineMarkupBinding>(StringComparer.Ordinal);
            foreach (System.Text.Json.JsonProperty slot in test.GetProperty("slots").EnumerateObject())
                slots.Add(slot.Name, new InlineLinkBinding(new Uri(slot.Value.GetProperty("href").GetString()!, UriKind.RelativeOrAbsolute)));
            Assert.Equal(expected.GetProperty("plainText").GetString(), renderer.ToPlainText(key, content, slots), id);
            Assert.Equal(expected.GetProperty("contentLocale").GetString(), content.Locale, id + " structured locale");
        }
    }

    private static void RunEsm(Ramf2ProjectV5 project, JsonElement index)
    {
        string directory = Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllText(Path.Combine(directory, "index.json"), index.GetRawText(), new UTF8Encoding(false));
            foreach (Ramf2LocaleV5 locale in project.Locales)
                File.WriteAllBytes(Path.Combine(directory, locale.Tag + ".json"), CompiledCorpus.Artifact("ramf2-v1/" + locale.Tag));
            File.WriteAllText(Path.Combine(directory, "corpus.mjs"), EsmExecutionScript, new UTF8Encoding(false));
            Run("bun", [Path.Combine(directory, "corpus.mjs")], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static void RunEsmInvalid(Ramf2ProjectV5 project, JsonElement index, byte[] artifact)
    {
        string directory = Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllText(Path.Combine(directory, "index.json"), index.GetRawText(), new UTF8Encoding(false));
            foreach (JsonElement test in index.GetProperty("invalidPacks").EnumerateArray())
                File.WriteAllBytes(Path.Combine(directory, test.GetProperty("id").GetString()! + ".json"), CompiledCorpus.Apply(artifact, test));
            File.WriteAllText(Path.Combine(directory, "invalid.mjs"), EsmInvalidScript, new UTF8Encoding(false));
            Run("bun", [Path.Combine(directory, "invalid.mjs")], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    internal static string Write(IReadOnlyList<TranslationGeneratedOutput> outputs)
    {
        string directory = Path.Combine(Path.GetTempPath(), "rax-ramf2-v1-corpus-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        foreach (TranslationGeneratedOutput output in outputs)
        {
            string path = Path.Combine(directory, output.RelativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, output.GetUtf8Bytes());
        }
        return directory;
    }

    internal static void Run(string file, IReadOnlyList<string> arguments, string directory)
    {
        var start = new ProcessStartInfo(file) { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException("Could not start " + file);
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode, output);
    }

    private const string EsmExecutionScript = """
        import { readFile } from "node:fs/promises";
        import { m } from "./oracle.esm-v5/messages.js";
        import { bindMarkup, decimal, defineMarkup, linkBinding, toPlainText } from "./oracle.esm-v5/runtime.js";
        import { decodeLocaleArtifact, decodeLocalePack, formatDynamicMessage } from "./oracle.esm-v5/dynamic.js";
        const index=JSON.parse(await readFile(new URL("./index.json",import.meta.url),"utf8"));
        const artifacts=Object.create(null);
        for(const item of index.locales){const bytes=new Uint8Array(await readFile(new URL("./"+item.requested+".json",import.meta.url)));const decoded=await decodeLocalePack(bytes,item.requested);if(!decoded.ok)throw new Error(decoded.reason);artifacts[item.requested]=decoded.value;}
        const argsOf=(spec)=>{const args=Object.create(null);for(const [name,item] of Object.entries(spec))args[name]=item.type==="decimal"?decimal(item.value):item.type==="int64"?BigInt(item.value):item.value;return args;};
        if(Object.getPrototypeOf(argsOf(index.executions.find(item=>item.id==="hostile-nfc-and-unicode").arguments))!==null)throw new Error("null-prototype-inputs");
        const badge=defineMarkup({name:"app:badge",kind:"paired",children:"inline",interactive:false,plainText:"children",options:{amount:{type:"number",values:[],default:"100",literalOnly:false},tone:{type:"enum",values:["neutral","positive"],default:"neutral",literalOnly:false}}});
        const custom=[bindMarkup(badge,({children})=>children.join(""))];
        const markup=(value)=>{const names=[];const visit=nodes=>{for(const node of nodes)if(node.kind==="element"){names.push(node.name);visit(node.children);}};visit(value.nodes);return names;};
        const project=(value,test)=>{if(test.expected.kind!=="structured")return value;const actual=markup(value);if(JSON.stringify(actual)!==JSON.stringify(test.expected.markup))throw new Error(test.id+": markup "+JSON.stringify(actual));return toPlainText(value,{slots:Object.fromEntries(Object.entries(test.slots).map(([name,item])=>[name,linkBinding({href:item.href})])),custom});};
        for(const test of index.executions){const args=argsOf(test.arguments);const artifact=artifacts[test.locale];if(artifact.messages[test.key].contentLocale!==test.expected.contentLocale)throw new Error(test.id+": content locale");const dynamic=project(formatDynamicMessage(artifact,test.key,args),test);const expected=test.expected.value??test.expected.plainText;if(dynamic!==expected)throw new Error(test.id+": dynamic "+JSON.stringify(dynamic)+" != "+JSON.stringify(expected));if(!test.dynamicOnly){const generatedValue=Object.keys(test.arguments).length===0?m[test.key]({locale:test.locale}):m[test.key](args,{locale:test.locale});const generated=project(generatedValue,test);if(generated!==expected)throw new Error(test.id+": generated "+JSON.stringify(generated)+" != "+JSON.stringify(expected));}}
        const raw=JSON.parse(await readFile(new URL("./en.json",import.meta.url),"utf8"));const reject=(candidate,reason,id)=>{const decoded=decodeLocaleArtifact(candidate);if(decoded.ok||decoded.reason!=="RAXTR0023/"+reason)throw new Error(id+": "+decoded.reason);};
        const missingExpressionOption=structuredClone(raw);const expressionOption=missingExpressionOption.messages.core_total.ast.declarations.map(item=>item.expression).find(item=>item.options.length).options[0];delete expressionOption.value;reject(missingExpressionOption,"argument-contract-mismatch","missing-expression-option-member");
        const missingMarkupOption=structuredClone(raw);const markupWithOptions=missingMarkupOption.messages.core_rich.ast.variants[0].nodes.find(item=>item.kind==="markup"&&item.options.length);delete markupWithOptions.options[0].value;reject(missingMarkupOption,"argument-contract-mismatch","missing-markup-option-member");
        const missingMarkupAnnotation=structuredClone(raw);missingMarkupAnnotation.messages.core_rich.ast.variants[0].nodes.find(item=>item.kind==="markup").annotations.push({value:{kind:"string-literal",value:"x"}});reject(missingMarkupAnnotation,"argument-contract-mismatch","missing-markup-annotation-member");
        const missingMarkupNodeMember=structuredClone(raw);delete missingMarkupNodeMember.messages.core_rich.ast.variants[0].nodes.find(item=>item.kind==="markup").annotations;reject(missingMarkupNodeMember,"argument-contract-mismatch","missing-markup-node-member");
        const undefinedFunction=structuredClone(raw);undefinedFunction.messages.core_total.ast.declarations.map(item=>item.expression).find(item=>item.function===undefined).function=undefined;reject(undefinedFunction,"malformed","own-undefined-function");
        const undefinedAnnotation=structuredClone(raw);undefinedAnnotation.messages.core_rich.ast.variants[0].nodes.find(item=>item.kind==="markup").annotations.push({name:"future",value:undefined});reject(undefinedAnnotation,"malformed","own-undefined-annotation-value");
        const undefinedCanonical=structuredClone(raw);undefinedCanonical.messages.core_rank.ast.variants.flatMap(item=>item.keys).find(item=>item.kind==="literal"&&!Object.hasOwn(item,"canonical")).canonical=undefined;reject(undefinedCanonical,"malformed","own-undefined-key-canonical");
        let reads=0;const stable=raw.messages.core_direct;const wrapper={contentLocale:stable.contentLocale};Object.defineProperty(wrapper,"ast",{enumerable:true,get(){reads++;return stable.ast;}});raw.messages.core_direct=wrapper;const getter=decodeLocaleArtifact(raw);if(getter.ok||getter.reason!=="RAXTR0023/malformed"||reads!==0)throw new Error("accessor-boundary");
        """;

    private const string EsmInvalidScript = """
        import { readFile } from "node:fs/promises";
        import { decodeLocalePack } from "./oracle.esm-v5/dynamic.js";
        const index=JSON.parse(await readFile(new URL("./index.json",import.meta.url),"utf8"));
        for(const test of index.invalidPacks){const bytes=new Uint8Array(await readFile(new URL("./"+test.id+".json",import.meta.url)));const decoded=await decodeLocalePack(bytes,"de");if(decoded.ok||decoded.reason!==test.rejection)throw new Error(test.id+": "+decoded.reason+" != "+test.rejection);}
        """;
}
