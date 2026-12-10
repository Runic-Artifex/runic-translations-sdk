using System;
using System.Linq;
using System.Text;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

// Package catalogs in both formats (rename plan §6.4, P6): the current rax.json, *.ramf2 and rax: under rax/<catalog>/,
// and the former names under the former package folder, which a package packed before the Runic Artifex rename ships.
// The compiler reads both; a package catalog in the former format warns (RAXTR0109), and a project's own catalog takes
// only the current format.
[Category("ramf2-semantic-v5")]
internal sealed class Ramf2CatalogFormatTests
{
    private const string LibraryProject = """
        { "schemaVersion": 1, "catalog": "acme-grid", "code": { "namespace": "Acme.Grid", "className": "GridText" },
          "baseLocale": "en", "locales": ["en", "de"], "sourceRoots": [{ "path": "text", "namespace": ["grid"] }] }
        """;
    // Translations' own functions and markup in the former namespace; the rax spelling below differs only in it.
    private const string LibraryEnglish = "id = Row {$id :runic:uuid style=n}\nsorted = Sorted: {$sorted :runic:boolean}\nhelp = Read {#runic:link}the guide{/runic:link}\nrows =\n  .input {$count :integer}\n  .match $count\n  one {{One row}}\n  * {{{$count} rows}}\n";  // rax-rename: keep
    private const string LibraryGerman = "id = Zeile {$id :runic:uuid style=n}\nsorted = Sortiert: {$sorted :runic:boolean}\nhelp = Lies {#runic:link}die Anleitung{/runic:link}\nrows =\n  .input {$count :integer}\n  .match $count\n  one {{Eine Zeile}}\n  * {{{$count} Zeilen}}\n";  // rax-rename: keep

    private static string Rax(string source) => source.Replace("runic:", "rax:", StringComparison.Ordinal);  // rax-rename: keep

    private static Ramf2ProjectCompilation CompileFormer() => TranslationCompiler.CompileRamf2ProjectV5(
        new TranslationSource("packages/acme.grid/runic/acme-grid/runic.json", Encoding.UTF8.GetBytes(LibraryProject)),  // rax-rename: keep
        [new TranslationSource("packages/acme.grid/runic/acme-grid/text/de.rmf2", Encoding.UTF8.GetBytes(LibraryGerman)),  // rax-rename: keep
         new TranslationSource("packages/acme.grid/runic/acme-grid/text/en.rmf2", Encoding.UTF8.GetBytes(LibraryEnglish))]);  // rax-rename: keep

    private static Ramf2ProjectCompilation CompileRax() => TranslationCompiler.CompileRamf2ProjectV5(
        new TranslationSource("packages/acme.grid/rax/acme-grid/rax.json", Encoding.UTF8.GetBytes(LibraryProject)),
        [new TranslationSource("packages/acme.grid/rax/acme-grid/text/de.ramf2", Encoding.UTF8.GetBytes(Rax(LibraryGerman))),
         new TranslationSource("packages/acme.grid/rax/acme-grid/text/en.ramf2", Encoding.UTF8.GetBytes(Rax(LibraryEnglish)))]);

    [Test, DisplayName("a catalog in the former format (runic.json, .rmf2, runic:) compiles as the same catalog in the rax format")]  // rax-rename: keep
    public void BothFormatsCompileAlike()
    {
        Ramf2ProjectCompilation former = CompileFormer(), rax = CompileRax();
        Assert.True(former.Success, Describe(former));
        Assert.True(rax.Success, Describe(rax));
        Assert.Equal(former.Project!.CallerFingerprint, rax.Project!.CallerFingerprint, "the contract fingerprint");
        Assert.Equal("de,en", string.Join(",", rax.Project.Locales.Select(locale => locale.Tag).Order(StringComparer.Ordinal)), "locales from .ramf2 file names");
        Assert.Equal(string.Join(",", former.Project.CanonicalMessages.Select(message => message.Key)),
            string.Join(",", rax.Project.CanonicalMessages.Select(message => message.Key)), "keys");
        foreach (string locale in new[] { "en", "de" })
            Assert.Equal(Ramf2LocaleArtifactV5.Render(former.Project, locale).Text, Ramf2LocaleArtifactV5.Render(rax.Project, locale).Text, "the " + locale + " artifact");
        // The generated C# differs only in SourceHash, the hash of the source bytes, which spell the namespace differently.
        static string WithoutSourceHash(string code) => string.Join("\n", code.Split('\n').Where(line => !line.Contains("SourceHash =>", StringComparison.Ordinal)));
        Assert.Equal(WithoutSourceHash(Ramf2CSharpOutputRendererV5.RenderRegistration(former.Project).Text),
            WithoutSourceHash(Ramf2CSharpOutputRendererV5.RenderRegistration(rax.Project).Text), "the generated C#");
    }

    [Test, DisplayName("an application overrides a rax-format library catalog with its own .ramf2 sources")]
    public void OverridesARaxCatalog()
    {
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2OverlayV5(
            new TranslationSource("packages/acme.grid/rax/acme-grid/rax.json", Encoding.UTF8.GetBytes(LibraryProject)),
            [new TranslationSource("packages/acme.grid/rax/acme-grid/text/de.ramf2", Encoding.UTF8.GetBytes(Rax(LibraryGerman))),
             new TranslationSource("packages/acme.grid/rax/acme-grid/text/en.ramf2", Encoding.UTF8.GetBytes(Rax(LibraryEnglish)))],
            [new TranslationSource("translations/overrides/acme-grid/en.ramf2", Encoding.UTF8.GetBytes("grid {\n  help = See {#rax:link}the manual{/rax:link}\n}\n"))]);
        Assert.True(result.Success, Describe(result));
        Assert.Equal("en=grid_help", string.Join("|", result.Project!.OverlayKeys.Select(pair => pair.Key + "=" + string.Join(",", pair.Value))), "overridden keys");
        Assert.Equal(CompileFormer().Project!.CallerFingerprint, result.Project.CallerFingerprint, "the library's contract");
    }

    [Test, DisplayName("the former namespace is read only in former-format sources: in a .ramf2 source it is an error that names rax: (D079.28)")]
    public void FormerNamespaceOnlyInFormerSources()
    {
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(
            new TranslationSource("translations/rax.json", Encoding.UTF8.GetBytes(LibraryProject)),
            [new TranslationSource("translations/text/en.ramf2", Encoding.UTF8.GetBytes(LibraryEnglish)),
             new TranslationSource("translations/text/de.ramf2", Encoding.UTF8.GetBytes(LibraryGerman))]);
        Assert.True(!result.Success, "the former namespace is not read in a .ramf2 source");
        foreach (string replacement in new[] { "write 'rax:uuid'", "write 'rax:boolean'", "write 'rax:link'" })
            Assert.True(result.Diagnostics.Any(diagnostic => diagnostic.Message.Contains(replacement, StringComparison.Ordinal)), replacement + ": " + Describe(result));
    }

    [Test, DisplayName("the format of a name: rax.json, .ramf2 and rax: are current; a package catalog in the former format warns")]
    public void FormatNames()
    {
        Assert.Equal(TranslationCatalogFormat.Rax, TranslationCatalogFormats.Current, "0.17 writes the rax format");
        Assert.Equal(TranslationCatalogFormat.Rax, TranslationCatalogFormats.OfProject("packages/x/rax/x/rax.json"));
        Assert.Equal(TranslationCatalogFormat.Runic, TranslationCatalogFormats.OfProject(@"C:\packages\x\runic\x\runic.json"));  // rax-rename: keep
        Assert.Equal(TranslationCatalogFormat.Rax, TranslationCatalogFormats.OfSource("text/en.RAMF2"));
        Assert.Equal(TranslationCatalogFormat.Runic, TranslationCatalogFormats.OfSource("text/en.rmf2"));  // rax-rename: keep
        Assert.Equal("en-GB", TranslationCatalogFormats.ResourceStem("en-GB.ramf2"));
        Assert.Equal("de", TranslationCatalogFormats.ResourceStem("de.rmf2"));  // rax-rename: keep
        Assert.Equal<string?>(null, TranslationCatalogFormats.ResourceStem("de.mf2"));
        Assert.True(TranslationCatalogFormats.IsSource("x/en.ramf2", TranslationCatalogFormat.Rax) && !TranslationCatalogFormats.IsSource("x/en.ramf2", TranslationCatalogFormat.Runic),
            "a former-format catalog does not take .ramf2 sources");
        Assert.Equal("rax:uuid", TranslationCatalogFormats.CanonicalName("rax:uuid", TranslationCatalogFormat.Rax));
        Assert.Equal("acme:badge", TranslationCatalogFormats.CanonicalName("acme:badge", TranslationCatalogFormat.Rax));
        Assert.Equal("rax:uuid", TranslationCatalogFormats.CanonicalName("runic:uuid", TranslationCatalogFormat.Runic));  // rax-rename: keep
        Assert.Equal("runic:uuid", TranslationCatalogFormats.CanonicalName("runic:uuid", TranslationCatalogFormat.Rax));  // rax-rename: keep
        Assert.Equal("rax,runic", string.Join(",", TranslationCatalogFormats.PackagePreference.Select(TranslationCatalogFormats.PackageFolder)), "the new names first");  // rax-rename: keep

        // A package catalog in the former format warns; one in the current format does not.
        Assert.Equal<string?>(null, TranslationCatalogFormats.FormerFormatWarning("acme-grid", "Acme.Grid", TranslationCatalogFormat.Rax));
        string? after = TranslationCatalogFormats.FormerFormatWarning("acme-grid", "Acme.Grid", TranslationCatalogFormat.Runic);
        Assert.True(after is not null && after.Contains("Package 'Acme.Grid' ships catalog 'acme-grid' in the former format (runic.json, *.rmf2, runic:, runic/)", StringComparison.Ordinal) &&  // rax-rename: keep
            after.Contains("ships rax.json, *.ramf2 and rax:", StringComparison.Ordinal), after ?? "no warning");
        Assert.Equal<string?>(null, TranslationCatalogFormats.FormerFormatWarning("acme-grid", "Acme.Grid", TranslationCatalogFormat.Rax, TranslationCatalogFormat.Rax));
    }

    [Test, DisplayName("a message of a former-format source respells only Translations' names in rax:, never its text (an override seeded from it)")]
    public void RespellsFormerNames()
    {
        // Functions, options, paired and standalone markup, beside text, a literal and a custom name that spell the former namespace.
        const string Former = ".input {$count :number runic:notation=compact}\n.local $id = {|runic:x| :runic:uuid}\n{{{#runic:link}runic: {$count}{/runic:link} {#runic:br/} {#acme:runic}x{/acme:runic} {$id}}}";  // rax-rename: keep
        const string Current = ".input {$count :number rax:notation=compact}\n.local $id = {|runic:x| :rax:uuid}\n{{{#rax:link}runic: {$count}{/rax:link} {#rax:br/} {#acme:runic}x{/acme:runic} {$id}}}";  // rax-rename: keep
        Assert.Equal(Current, Mf2SyntaxReader.ToCurrentNamespace(Former, TranslationCatalogFormat.Runic));
        Assert.Equal(Former, Mf2SyntaxReader.ToCurrentNamespace(Former, TranslationCatalogFormat.Rax), "a current-format message is left as it is");
        // A message that does not parse is left as it is.
        Assert.Equal("Read {#runic:link the guide", Mf2SyntaxReader.ToCurrentNamespace("Read {#runic:link the guide", TranslationCatalogFormat.Runic));  // rax-rename: keep
    }

    // A catalog with Translations' built-in markup (paired, standalone, functional and block, with slots) beside a custom name
    // that sorts between the current and the former namespace, and an input of a built-in function.
    private const string PinnedProject = """
        { "schemaVersion": 1, "catalog": "pinned", "code": { "namespace": "Pinned", "className": "PinnedText" }, "baseLocale": "en",
          "markup": { "contracts": [ { "name": "rb:badge", "kind": "paired", "interactive": false, "plainText": "children", "children": "inline" } ] } }
        """;
    private const string PinnedEnglish = "badge = {#rb:badge}New{/rb:badge} and {#strong}bold{/strong}{#br/}\ndoc = {#p}One {#em}paragraph{/em}{/p}\nhelp = Read {#link}the guide{/link} or {#rax:action}retry{/rax:action}\nid = Row {$id :rax:uuid}\n";
    // The contract fingerprint Translations 0.16.0 computes for the same catalog in its own format, before the Runic Artifex
    // rename (the compiler of the published 0.16.0 Tooling package, run on the former spelling of these sources).
    private const string PinnedFingerprint = "sha256:dee0788b4991e338b291063829a77e14500bf6befe23f05dda1835237374dad5";

    [Test, DisplayName("the contract fingerprint is the one 0.16 computed: built-in markup is fingerprinted with its former names (D096.1)")]
    public void StableContractFingerprint()
    {
        Ramf2ProjectCompilation current = TranslationCompiler.CompileRamf2ProjectV5(
            new TranslationSource("translations/rax.json", Encoding.UTF8.GetBytes(PinnedProject)),
            [new TranslationSource("translations/en.ramf2", Encoding.UTF8.GetBytes(PinnedEnglish))]);
        Assert.True(current.Success, Describe(current));
        Assert.Equal(PinnedFingerprint, current.Project!.CallerFingerprint, "the fingerprint of 0.16");
        // The same catalog packed before the rename, read in the former format, has the same contract.
        string FormerSpelling(string source) => source.Replace("rax:", "runic:", StringComparison.Ordinal);  // rax-rename: keep
        Ramf2ProjectCompilation former = TranslationCompiler.CompileRamf2ProjectV5(
            new TranslationSource("packages/pinned/runic/pinned/runic.json", Encoding.UTF8.GetBytes(PinnedProject)),  // rax-rename: keep
            [new TranslationSource("packages/pinned/runic/pinned/en.rmf2", Encoding.UTF8.GetBytes(FormerSpelling(PinnedEnglish)))]);  // rax-rename: keep
        Assert.True(former.Success, Describe(former));
        Assert.Equal(PinnedFingerprint, former.Project!.CallerFingerprint, "the former format");
        // The shipped markup contract keeps the current names; only the fingerprint's contract spells the former ones.
        Assert.True(current.Project.MarkupContract.Contains("\"rax:strong\"", StringComparison.Ordinal), current.Project.MarkupContract);
    }

    private static string Describe(Ramf2ProjectCompilation result) =>
        string.Join("; ", result.Diagnostics.Select(diagnostic => diagnostic.Id + " " + diagnostic.Location.Path + " " + diagnostic.Message));
}
