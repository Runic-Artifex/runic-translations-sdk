using System;
using System.Collections.Generic;
using RunicArtifex.Translations;
using RunicArtifex.Translations.Generated;
using TUnit.Core;

namespace RunicArtifex.Translations.Runtime.Tests;

internal sealed class LocaleDirectionTests
{
    // The same table as the ESM runtime's localeDirection test (Ramf2EsmV5Tests.LocaleDirection).
    private static readonly Dictionary<string, TextDirection> Expected = new(StringComparer.Ordinal)
    {
        ["ar"] = TextDirection.RightToLeft, ["ar-EG"] = TextDirection.RightToLeft, ["AR-eg"] = TextDirection.RightToLeft, ["ar_EG"] = TextDirection.RightToLeft,
        ["he"] = TextDirection.RightToLeft, ["iw"] = TextDirection.RightToLeft, ["fa"] = TextDirection.RightToLeft, ["ur"] = TextDirection.RightToLeft,
        ["ps"] = TextDirection.RightToLeft, ["dv"] = TextDirection.RightToLeft, ["yi"] = TextDirection.RightToLeft, ["ckb"] = TextDirection.RightToLeft,
        ["sd"] = TextDirection.RightToLeft, ["ug"] = TextDirection.RightToLeft, ["ks"] = TextDirection.RightToLeft, ["pa-PK"] = TextDirection.RightToLeft,
        ["pa-Arab"] = TextDirection.RightToLeft, ["az-IR"] = TextDirection.RightToLeft, ["uz-AF"] = TextDirection.RightToLeft, ["ku-Arab"] = TextDirection.RightToLeft,
        ["en-Arab"] = TextDirection.RightToLeft, ["und-Hebr"] = TextDirection.RightToLeft, ["ar-u-nu-latn"] = TextDirection.RightToLeft,
        ["en"] = TextDirection.LeftToRight, ["en-US"] = TextDirection.LeftToRight, ["de"] = TextDirection.LeftToRight, ["ja"] = TextDirection.LeftToRight,
        ["zh-Hant-TW"] = TextDirection.LeftToRight, ["sr-Cyrl"] = TextDirection.LeftToRight, ["pa"] = TextDirection.LeftToRight, ["ku"] = TextDirection.LeftToRight,
        ["he-Latn"] = TextDirection.LeftToRight, ["sd-Deva"] = TextDirection.LeftToRight, ["ks-Deva"] = TextDirection.LeftToRight, ["ar-Latn"] = TextDirection.LeftToRight,
        ["und"] = TextDirection.LeftToRight, [""] = TextDirection.LeftToRight, ["en-u-nu-arab"] = TextDirection.LeftToRight, ["de-x-hebr"] = TextDirection.LeftToRight,
    };

    [Test, DisplayName("LocaleDirection gives a locale's script direction from pinned CLDR data")]
    public void Directions()
    {
        foreach ((string tag, TextDirection direction) in Expected)
        {
            Assert.Equal(direction, LocaleDirection.Get(tag), tag);
            Assert.Equal(direction == TextDirection.RightToLeft, LocaleDirection.IsRightToLeft(tag), tag);
        }
        foreach (string invalid in new[] { " ", "en-", "x", "en-a" })
            Assert.Throws<ArgumentException>(() => LocaleDirection.Get(invalid));
        Assert.Throws<ArgumentNullException>(() => LocaleDirection.Get(null!));
        Assert.Equal("rtl", LocaleDirection.ToHtml(TextDirection.RightToLeft));
        Assert.Equal("ltr", LocaleDirection.ToHtml(TextDirection.LeftToRight));
    }

    [Test, DisplayName("u:dir is an option of every function with four literal values and does not change formatting")]
    public void DirectionOption()
    {
        var value = new CompiledRamf2Value("string-literal", "rtl");
        var expression = new CompiledRamf2Expression(new CompiledRamf2Value("number-literal", "5", "5"), TextArgumentType.Int, "integer", [new CompiledRamf2Option("u:dir", value)]);
        var message = new CompiledRamf2Message([], [], [], [new CompiledRamf2Variant([], [new CompiledRamf2Node(expression)])]);
        // Without the catalog's isolation, an explicit u:dir still isolates.
        Assert.Equal("⁧5⁩", message.Format([], "en"));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Expression(new CompiledRamf2Value("string-literal", "x"), TextArgumentType.String, "string",
            [new CompiledRamf2Option("u:dir", new CompiledRamf2Value("string-literal", "up"))]));
        foreach (string function in new[] { "string", "date", "rax:list" })
            Assert.Equal(TextArgumentType.String, Ramf2RuntimeValidation.OptionType(function, "u:dir"), function);
    }

    [Test, DisplayName("a catalog's bidi isolation survives WithOptions")]
    public void CatalogIsolation()
    {
        var catalog = new CompiledTranslationCatalog("app", "en", [new CompiledTranslationDefinition("greeting", [])],
            [new CompiledTranslationLocale("en", null, [new(0, "Hello")])]);
        Assert.True(catalog.BidiIsolation is null, "decided per locale by default");
        CompiledTranslationCatalog isolated = catalog.WithBidiIsolation();
        Assert.True(isolated.BidiIsolation == true && ReferenceEquals(isolated, isolated.WithBidiIsolation(true)), "on");
        Assert.True(isolated.WithOptions(new TranslationOptions { MissingKey = MissingTranslationPolicy.ReturnKey }).BidiIsolation == true, "kept by WithOptions");
        Assert.True(isolated.WithBidiIsolation(false).BidiIsolation == false, "off");
        Assert.True(isolated.WithBidiIsolation(null).BidiIsolation is null, "default again");
    }

    [Test, DisplayName("BidiText.RemoveIsolates removes U+2066–U+2069 only")]
    public void RemoveIsolates()
    {
        Assert.Equal("Hello Ada and نور!", BidiText.RemoveIsolates("Hello \u2068Ada\u2069 and \u2067نور\u2069!\u2066\u2069"));
        const string plain = "No isolates \u200E here";
        Assert.True(ReferenceEquals(plain, BidiText.RemoveIsolates(plain)), "unchanged text is returned as is");
        Assert.Equal("", BidiText.RemoveIsolates("\u2066\u2067\u2068\u2069"));
    }
}
