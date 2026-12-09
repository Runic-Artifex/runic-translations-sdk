using System;
using System.Collections.Generic;
using System.Globalization;
using RunicArtifex.Translations;
using TUnit.Core;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations.Runtime.Tests;

internal sealed class Ramf2RuntimeV5Tests
{
    private static CompiledRamf2Value Input(string name) => new("input", name);
    private static CompiledRamf2Value Local(string name) => new("local", name);
    private static CompiledRamf2Value Text(string value) => new("string-literal", value);
    private static CompiledRamf2Value Number(string value, string? canonical = null) => new("number-literal", value, canonical ?? value);
    private static CompiledRamf2Expression Expr(CompiledRamf2Value value, TextArgumentType type, string? function = null, params CompiledRamf2Option[] options) => new(value, type, function, options);
    private static CompiledRamf2Declaration Declare(string name, TextArgumentType type, string? function = null) => new("input", name, Expr(Input(name), type, function));
    private static CompiledRamf2Message Simple(CompiledRamf2Input[] inputs, CompiledRamf2Declaration[] declarations, params CompiledRamf2Node[] nodes) => new(inputs, declarations, [], [new([], nodes)]);
    private static CompiledRamf2Node Output(CompiledRamf2Value value, TextArgumentType type, string? function = null, params CompiledRamf2Option[] options) => new(Expr(value, type, function, options));
    [Test, DisplayName("v5 formatted locals inherit then replace metadata without changing carriers")]
    public void LocalInheritance()
    {
        var message = Simple([new("amount", TextArgumentType.Number)], [Declare("amount", TextArgumentType.Number, "number"),
            new("local", "percent", Expr(Input("amount"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Text("percent")))),
            new("local", "alias", Expr(Local("percent"), TextArgumentType.Number)),
            new("local", "decimal", Expr(Local("alias"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Text("decimal"))))],
            Output(Local("alias"), TextArgumentType.Number), new(" / "), Output(Local("decimal"), TextArgumentType.Number));
        Assert.Equal("50% / 0.5", message.Format([new("amount", .5m)], "en"));
        var integer = Simple([new("n", TextArgumentType.Int)], [Declare("n", TextArgumentType.Int, "integer"),
            new("local", "a", Expr(Input("n"), TextArgumentType.Int, "number", new CompiledRamf2Option("style", Text("percent"))))], Output(Local("a"), TextArgumentType.Int, "integer"));
        Assert.Equal("2", integer.Format([new("n", 2L)], "en"));
        Assert.Throws<ArgumentException>(() => Expr(Input("n"), TextArgumentType.Number, "integer"));
    }
    [Test, DisplayName("v5 literals cover every typed carrier without caller inputs")]
    public void Literals()
    {
        (CompiledRamf2Value Value, TextArgumentType Type, string? Function, string Expected)[] cases =
        [
            (Text("hi"), TextArgumentType.String, null, "hi"), (Number("1e2", "100"), TextArgumentType.Number, null, "100"),
            (Number("-9223372036854775808"), TextArgumentType.Int, "integer", "-9,223,372,036,854,775,808"),
            (Text("true"), TextArgumentType.Bool, "rax:boolean", "true"),
            (Text("2024-02-29"), TextArgumentType.Date, "date", "2024-02-29"),
            (Text("23:59:58"), TextArgumentType.Time, "time", "23:59:58"),
            (Text("2024-02-29T23:59:58Z"), TextArgumentType.DateTime, "datetime", "2024-02-29T23:59:58Z"),
            (Text("00112233-4455-6677-8899-aabbccddeeff"), TextArgumentType.Guid, "rax:uuid", "00112233-4455-6677-8899-aabbccddeeff"),
        ];
        foreach (var item in cases) Assert.Equal(item.Expected, Simple([], [], Output(item.Value, item.Type, item.Function)).Format([], "en"));
        Assert.Equal("{00112233-4455-6677-8899-aabbccddeeff}", Simple([], [], Output(cases[7].Value, TextArgumentType.Guid, "rax:uuid", new CompiledRamf2Option("style", Text("b")))).Format([], "en"));
        Assert.Equal("yesterday", Simple([], [], Output(Number("-1"), TextArgumentType.Number, "rax:relative-time", new CompiledRamf2Option("numeric", Text("auto")))).Format([], "en"));
        Assert.Equal("1.3", Simple([], [], Output(Number("1.25"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Number("1")))).Format([], "en"));
        Assert.Equal("-1.3", Simple([], [], Output(Number("-1.25"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Number("1")))).Format([], "en"));
        // Every useGrouping value formats with the locale's minus sign and digits, never only without group separators.
        Assert.Equal("\u22121", Simple([], [], Output(Number("-1"), TextArgumentType.Int, "integer")).Format([], "sv"));
        Assert.Equal("\u22121234", Simple([], [], Output(Number("-1234"), TextArgumentType.Int, "integer", new CompiledRamf2Option("useGrouping", Text("never")))).Format([], "sv"));
        Assert.Equal("-9223372036854775808", Simple([], [], Output(Number("-9223372036854775808"), TextArgumentType.Int, "integer", new CompiledRamf2Option("useGrouping", Text("never")))).Format([], "en"));
        Assert.Equal("7,922,816,251,426,433,759,354,395,033,500%", Simple([], [], Output(Number("79228162514264337593543950335"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Text("percent")))).Format([], "en"));
    }
    [Test, DisplayName("v5 number literals canonicalize exactly as the portable grammar defines")]
    public void NumberLiterals()
    {
        foreach (var (literal, canonical) in new[] { ("0", "0"), ("-0", "0"), ("1e+2", "100"), ("1E2", "100"), ("1.2300e-2", "0.0123"), ("-0.000e999", "0"),
            ("-10e-1", "-1"), ("1e-28", "0.0000000000000000000000000001"), ("79228162514264337593543950335", "79228162514264337593543950335"), ("12.50", "12.5") })
        {
            Assert.True(Ramf2RuntimeDecimal.TryCanonicalize(literal, out string actual), "Valid literal rejected: " + literal);
            Assert.Equal(canonical, actual, literal);
        }
        foreach (string invalid in new[] { "", "-", "1e29", "1e-29", "79228162514264337593543950336", "0.12345678901234567890123456789", "1e999999999999",
            "NaN", "Infinity", "01", "+1", ".1", "1.", "1,2", "1e", "1e+", "1 ", " 1", "1\n", "--1", "1.2.3", "0x1", "\u0661", "1e1.5" })
            Assert.True(!Ramf2RuntimeDecimal.TryCanonicalize(invalid, out _), "Invalid literal accepted: " + invalid);
    }
    [Test, DisplayName("v5 lists join snapshot items with CLDR list patterns")]
    public void Lists()
    {
        var items = new List<string> { "Juan", "Luis" };
        var argument = new TextArgument("items", items);
        items.Add("Inés");
        Assert.Equal(TextArgumentType.List, argument.Type);
        Assert.Equal(TextArgumentFormat.None, argument.Format);
        Assert.True(argument.TryGetValue(out IReadOnlyList<string>? copy) && copy!.Count == 2, "The list argument is not a snapshot.");
        Assert.True(!argument.TryGetValue(out string[]? _) && !argument.TryGetValue(out List<string>? _), "The list argument exposes a mutable collection.");
        Assert.Throws<ArgumentException>(() => _ = Items("a", null!));
        Assert.Throws<ArgumentNullException>(() => _ = new TextArgument("items", (IReadOnlyList<string>)null!));

        var plain = Simple([new("items", TextArgumentType.List)], [], Output(Input("items"), TextArgumentType.List));
        var unit = Simple([new("items", TextArgumentType.List), new("style", TextArgumentType.String)], [Declare("items", TextArgumentType.List, "rax:list"), Declare("style", TextArgumentType.String)],
            Output(Input("items"), TextArgumentType.List, "rax:list", new CompiledRamf2Option("type", Text("unit")), new CompiledRamf2Option("style", Input("style"))));
        Assert.Equal("Juan y Luis", plain.Format([argument], "es"));
        Assert.Equal("Juan, Luis e Inés", plain.Format([new("items", items)], "es-ES"));
        Assert.Equal("Juan, Luis, and Inés", plain.Format([new("items", items)], "en"));
        Assert.Equal("", plain.Format([Items()], "en"));
        Assert.Equal("りんご、なし", plain.Format([Items("りんご", "なし")], "ja"));
        Assert.Equal("3 h 5 min", unit.Format([Items("3 h", "5 min"), new("style", "narrow")], "fr"));
        Assert.Throws<TranslationFormatException>(() => unit.Format([Items("a"), new("style", "wide")], "en"));
        Assert.Throws<TranslationFormatException>(() => plain.Format([Items("a")], "tlh"));
        Assert.Throws<TranslationFormatException>(() => plain.Format([new("items", "a")], "en"));
        // Transport version 1 has no list value.
        Assert.Throws<ArgumentException>(() => _ = new TranslationReferenceArgument(TextArgumentType.List, "a"));
        static TextArgument Items(params string[] values) => new("items", values);
        // A list never comes from a literal and cannot select a variant.
        Assert.Throws<ArgumentException>(() => Simple([], [], Output(Text("a"), TextArgumentType.List, "rax:list")));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Message([new("items", TextArgumentType.List)], [], [new(Input("items"), TextArgumentType.List, "exact")], [new([new(null)], [new("x")])]));
    }
    [Test, DisplayName("v5 list placeholders are accepted only in RAMF2 contracts")]
    public void ListContracts()
    {
        // A compatibility-pattern message has no list formatter, so its public
        // constructors reject a list placeholder up front instead of at first format.
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationDefinition("app.names",
            [new TranslationPlaceholderDescriptor("names", TextArgumentType.List, TextArgumentFormat.None)]));
        var key = new TranslationKey("app", 0, "app.names");
        Assert.Throws<ArgumentException>(() => _ = new TranslationPackMessageContract(key,
            [new TranslationPackArgumentContract("names", TextArgumentType.List, TextArgumentFormat.None)]));
        CompiledRamf2Input[] inputs = [new("names", TextArgumentType.List)];
        CompiledTranslationDefinition definition = CompiledTranslationDefinition.FromRamf2Inputs("app.names", inputs);
        Assert.Equal(new TranslationPlaceholderDescriptor("names", TextArgumentType.List, TextArgumentFormat.None), definition.Placeholders.Span[0]);
        TranslationPackMessageContract contract = TranslationPackMessageContract.FromRamf2Inputs(key, inputs);
        Assert.Equal(new TranslationPackArgumentContract("names", TextArgumentType.List, TextArgumentFormat.None), contract.Arguments[0]);
    }
    [Test, DisplayName("v5 finite dynamic options validate enums ranges and coupled defaults")]
    public void DynamicOptions()
    {
        var message = Simple([new("digits", TextArgumentType.Int), new("style", TextArgumentType.String)], [Declare("digits", TextArgumentType.Int), Declare("style", TextArgumentType.String)],
            Output(Number("1.234567"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Input("style")), new CompiledRamf2Option("minimumFractionDigits", Input("digits"))));
        Assert.Equal("1.234567", message.Format([new("digits", 0L), new("style", "decimal")], "en"));
        Assert.Equal("123.4567%", message.Format([new("digits", 4L), new("style", "percent")], "en"));
        foreach (long digits in new long[] { -1, 5, 6, 7, long.MaxValue })
            Assert.Throws<TranslationFormatException>(() => message.Format([new("digits", digits), new("style", "percent")], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([new("digits", 0L), new("style", "PERCENT")], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([new("digits", "2"), new("style", "percent")], "en"));
        var maximum = Simple([new("digits", TextArgumentType.Int)], [Declare("digits", TextArgumentType.Int)], Output(Number("1.2"), TextArgumentType.Number, "number", new CompiledRamf2Option("minimumFractionDigits", Number("3")), new CompiledRamf2Option("maximumFractionDigits", Input("digits"))));
        Assert.Throws<TranslationFormatException>(() => maximum.Format([new("digits", 2L)], "en"));
        (TextArgumentType Type, string Function, string Option, string Valid, string Invalid)[] enums =
        [ (TextArgumentType.Int,"integer","useGrouping","min2","sometimes"), (TextArgumentType.Number,"number","useGrouping","auto","true"), (TextArgumentType.Date,"date","style","medium","longer"),
          (TextArgumentType.Time,"time","style","full","Medium"), (TextArgumentType.DateTime,"datetime","style","full","FULL"),
          (TextArgumentType.DateTime,"datetime","timeZone","Europe/Berlin","Europe Berlin"),
          (TextArgumentType.Guid,"rax:uuid","style","p","P"), (TextArgumentType.Number,"rax:relative-time","unit","week","decade"),
          (TextArgumentType.Number,"rax:relative-time","numeric","auto","never") ];
        foreach (var item in enums)
        {
            var dynamic = Simple([new("option", TextArgumentType.String), new("value", item.Type)], [Declare("option", TextArgumentType.String)], Output(Input("value"), item.Type, item.Function, new CompiledRamf2Option(item.Option, Input("option"))));
            TextArgument value = item.Type switch { TextArgumentType.Int => new("value", 1234L), TextArgumentType.Number => new("value", 2m), TextArgumentType.Date => new("value", new DateOnly(2024, 1, 2)), TextArgumentType.Time => new("value", new TimeOnly(12, 34, 56)), TextArgumentType.DateTime => new("value", DateTimeOffset.UnixEpoch), _ => new("value", Guid.Empty) };
            Assert.True(dynamic.Format([new("option", item.Valid), value], "en").Length > 0, item.Function);
            Assert.Throws<TranslationFormatException>(() => dynamic.Format([new("option", item.Invalid), value], "en"));
        }
    }
    [Test, DisplayName("v5 dynamic options follow typed local dependencies")]
    public void OptionLocals()
    {
        var message = Simple([new("digits", TextArgumentType.Int)], [Declare("digits", TextArgumentType.Int),
            new("local", "alias", Expr(Input("digits"), TextArgumentType.Int, "number", new CompiledRamf2Option("style", Text("percent"))))], Output(Number("1.234"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Local("alias"))));
        Assert.Equal("1.23", message.Format([new("digits", 2L)], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([new("digits", 100L)], "en"));
        var constant = Simple([], [new("local", "digits", Expr(Number("2"), TextArgumentType.Int, "integer"))], Output(Number("1.234"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Local("digits"))));
        Assert.Equal("1.23", constant.Format([], "en"));
    }
    private static CompiledRamf2Message NumericMessage(params CompiledRamf2Variant[] variants) => new([new("n", TextArgumentType.Number)], [], [new(Input("n"), TextArgumentType.Number, "plural")], variants);
    [Test, DisplayName("v5 exact numeric keys outrank categories independent of source order")]
    public void NumericRanking()
    {
        var message = NumericMessage(new CompiledRamf2Variant([new("one")], [new("category")]), new([new("1e0", "1")], [new("exact")]), new([new()], [new("fallback")]));
        Assert.Equal("exact", message.Format([new("n", 1.000m)], "en"));
        Assert.Equal("fallback", message.Format([new("n", 2m)], "en"));
        var percent = new CompiledRamf2Message([new("n", TextArgumentType.Number)], [new("input", "n", Expr(Input("n"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Text("percent"))))], [new(Input("n"), TextArgumentType.Number, "plural")],
            [new([new("one")], [Output(Input("n"), TextArgumentType.Number)]), new([new()], [new("other")])]);
        // Percent selection uses the displayed value multiplied by 100.
        Assert.Equal("1%", percent.Format([new("n", 0.01m)], "en"));
        Assert.Equal("other", percent.Format([new("n", 1m)], "en"));
    }
    [Test, DisplayName("v5 selector ranks compare lexicographically and preserve literal stars")]
    public void LexicographicRanking()
    {
        var message = new CompiledRamf2Message([new("a", TextArgumentType.Number), new("b", TextArgumentType.String)], [],
            [new(Input("a"), TextArgumentType.Number, "plural"), new(Input("b"), TextArgumentType.String, "exact")],
            [new([new("one"), new("*")], [new("category + exact")]), new([new("1", "1"), new()], [new("numeric first")]), new([new(), new()], [new("fallback")])]);
        Assert.Equal("numeric first", message.Format([new("a", 1m), new("b", "*")], "en"));
        var stars = new CompiledRamf2Message([new("s", TextArgumentType.String)], [], [new(Input("s"), TextArgumentType.String, "exact")], [new([new()], [new("wildcard")]), new([new("*")], [new("star")]), new([new("é")], [new("NFC")])]);
        Assert.Equal("star", stars.Format([new("s", "*")], "en"));
        Assert.Equal("NFC", stars.Format([new("s", "e\u0301")], "en"));
    }
    [Test, DisplayName("v5 canonical decimals preserve exact precision and CLDR operands")]
    public void DecimalSelection()
    {
        var message = NumericMessage(new CompiledRamf2Variant([new("9007199254740993", "9007199254740993")], [new("exact")]), new([new("one")], [new("one")]), new([new()], [new("other")]));
        Assert.Equal("exact", message.Format([new("n", 9007199254740993m)], "en"));
        Assert.Equal("other", message.Format([new("n", 9007199254740992m)], "en"));
        Assert.Equal("one", message.Format([new("n", 1.000m)], "en"));
        // The default :number display rounds to six fraction digits, so this selects like the displayed "1".
        Assert.Equal("one", message.Format([new("n", 1.0000000000000000000000000001m)], "en"));
        Assert.Equal("other", message.Format([new("n", 1.000001m)], "en"));
        var ordinal = new CompiledRamf2Message([new("n", TextArgumentType.Int)], [new("input", "n", Expr(Input("n"), TextArgumentType.Int, "integer", new CompiledRamf2Option("select", Text("ordinal"))))], [new(Input("n"), TextArgumentType.Int, "ordinal")], [new([new("few")], [new("rd")]), new([new()], [new("th")])]);
        Assert.Equal("rd", ordinal.Format([new("n", 23L)], "en"));
        Assert.Equal("th", ordinal.Format([new("n", 13L)], "en"));
    }
    [Test, DisplayName("v5 declarations reject rebinding earlier operand and dynamic option references")]
    public void DeclarationRebinding()
    {
        foreach (string selection in new[] { "exact", "ordinal" })
        {
            CompiledRamf2Declaration[] declarations = [
                new("local", "alias", Expr(Input("n"), TextArgumentType.Number)),
                new("input", "n", Expr(Input("n"), TextArgumentType.Number, "number", new CompiledRamf2Option("select", Text(selection))))];
            foreach (var operand in new[] { Input("n"), Local("alias") })
            {
                CompiledRamf2Selector[] selectors = [new(operand, TextArgumentType.Number, selection)];
                CompiledRamf2Variant[] variants = [new([selection == "exact" ? new("23.0", "23") : new("few")], [new("selected")]), new([new()], [new("fallback")])];
                Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Message([new("n", TextArgumentType.Number)], declarations, selectors, variants), "Duplicate v5 declaration");
                var message = new CompiledRamf2Message([new("n", TextArgumentType.Number)], [declarations[1], declarations[0]], selectors, variants);
                Assert.Equal("selected", message.Format([new("n", 23m)], "en"));
                Assert.Equal("fallback", message.Format([new("n", 13m)], "en"));
            }
        }
        Assert.Throws<ArgumentException>(() => Simple([], [
            new("local", "alias", Expr(Local("later"), TextArgumentType.Number)),
            new("local", "later", Expr(Number("1"), TextArgumentType.Number))], new CompiledRamf2Node("x")));
        Assert.Throws<ArgumentException>(() => Simple([new("n", TextArgumentType.Number)], [
            new("local", "alias", Expr(Input("n"), TextArgumentType.Number, "number")),
            new("input", "n", Expr(Input("n"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Text("percent"))))],
            Output(Local("alias"), TextArgumentType.Number)), "Duplicate v5 declaration");
        Assert.Throws<ArgumentException>(() => Simple([new("digits", TextArgumentType.Int)], [
            new("local", "formatted", Expr(Number("1.234"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Input("digits")))),
            Declare("digits", TextArgumentType.Int, "integer")], Output(Local("formatted"), TextArgumentType.Number)), "Duplicate v5 declaration");
        Assert.Throws<ArgumentException>(() => Simple([new("n", TextArgumentType.Number), new("style", TextArgumentType.String)], [
            new("input", "n", Expr(Input("n"), TextArgumentType.Number, "number", new CompiledRamf2Option("style", Input("style")))),
            Declare("style", TextArgumentType.String, "string")], Output(Input("n"), TextArgumentType.Number)), "Duplicate v5 declaration");
    }
    [Test, DisplayName("v5 annotations remain inert ordered and separate on closing markup")]
    public void Annotations()
    {
        CompiledRamf2Annotation[] annotations = [new("flag"), new("empty", Text("")), new("number", Number("1e2", "100"))];
        var expression = new CompiledRamf2Expression(Text("ok"), TextArgumentType.String, annotations: annotations);
        var message = Simple([], [], new CompiledRamf2Node("strong", "open", annotations: annotations), new(expression), new("strong", "close", annotations: annotations));
        var content = message.FormatContent([], "en");
        Assert.Equal(0, content.Nodes.Span[0].Attributes.Length);
        foreach (var node in content.Nodes.Span)
        {
            Assert.Equal(3, node.Annotations.Length); Assert.Equal<CompiledRamf2Value?>(null, node.Annotations.Span[0].Value);
            Assert.Equal("", node.Annotations.Span[1].Value!.Value); Assert.Equal("100", node.Annotations.Span[2].Value!.Canonical);
        }
        Assert.Equal("ok", content.Nodes.Span[1].Value);
        Assert.Throws<TranslationFormatException>(() => message.Format([], "en"));
    }
    [Test, DisplayName("v5 explicit input annotations establish carriers before expression widening")]
    public void InputAnnotationCarriers()
    {
        foreach (string function in new[] { "number", "rax:relative-time" })
        {
            Assert.Throws<ArgumentException>(() => Simple([new("n", TextArgumentType.Int)],
                [new("input", "n", Expr(Input("n"), TextArgumentType.Int, function))], Output(Input("n"), TextArgumentType.Int)), "establish its caller carrier");
            string expected = function == "number" ? "2" : "in 2 days";
            var pattern = Simple([new("n", TextArgumentType.Int)], [Declare("n", TextArgumentType.Int, "integer")], Output(Input("n"), TextArgumentType.Int, function));
            Assert.Equal(expected, pattern.Format([new("n", 2L)], "en"));
            var local = Simple([new("n", TextArgumentType.Int)], [Declare("n", TextArgumentType.Int, "integer"),
                new("local", "a", Expr(Input("n"), TextArgumentType.Int, function))], Output(Local("a"), TextArgumentType.Int));
            Assert.Equal(expected, local.Format([new("n", 2L)], "en"));
        }
    }
    [Test, DisplayName("v5 caller contracts preserve NFC identities and ignore presentation hints")]
    public void CallerContracts()
    {
        var message = Simple([new("é", TextArgumentType.Number)], [], Output(Input("é"), TextArgumentType.Number));
        var value = TextArgument.CreateRamf2("é", new("_", 1.25m, TextArgumentFormat.Percent4));
        Assert.Equal("1.25", message.Format([value], "en"));
        Assert.Throws<ArgumentException>(() => TextArgument.CreateRamf2("e\u0301", new("_", 1m)));
        Assert.Throws<TranslationFormatException>(() => message.Format([], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([new("unknown", 1m)], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([default], "en"));
        Assert.Throws<TranslationFormatException>(() => message.Format([value, value], "en"));
        var snapshot = Snapshot(message, [new("é", TextArgumentType.Number)]);
        Assert.Equal("1.25", snapshot.Format(new("test", 0, "Value"), [value]));
    }
    [Test, DisplayName("v5 hostile model construction rejects malformed reference and option graphs")]
    public void InvalidModels()
    {
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Value("bogus", "x"));
        foreach (string name in new[] { "*", "0start", "input:namespace", "a/b", "\ud800" })
            Assert.Throws<ArgumentException>(() => Input(name));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Annotation("a", Input("n")));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Expression(Text("x"), TextArgumentType.String, annotations: [new("same"), new("same")]));
        Assert.Throws<ArgumentException>(() => Expr(Number("1.2"), TextArgumentType.Int, "integer"));
        Assert.Throws<ArgumentException>(() => Expr(Text("2023-02-29"), TextArgumentType.Date, "date"));
        Assert.Throws<ArgumentException>(() => Expr(Text(" 00112233-4455-6677-8899-aabbccddeeff "), TextArgumentType.Guid, "rax:uuid"));
        Assert.Throws<ArgumentException>(() => Expr(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Text("2"))));
        Assert.Throws<ArgumentException>(() => Expr(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("minimumFractionDigits", Number("5")), new CompiledRamf2Option("style", Text("percent"))));
        Assert.Throws<ArgumentException>(() => Expr(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("select", Input("s"))));
        Assert.Throws<ArgumentException>(() => Expr(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("unknown", Text("x"))));
        Assert.Throws<ArgumentException>(() => Simple([], [], Output(Local("later"), TextArgumentType.String)));
        Assert.Throws<ArgumentException>(() => Simple([], [new("local", "first", Expr(Local("later"), TextArgumentType.String)), new("local", "later", Expr(Text("x"), TextArgumentType.String))], new CompiledRamf2Node("x")));
        Assert.Throws<ArgumentException>(() => Simple([new("n", TextArgumentType.Int)], [], Output(Input("n"), TextArgumentType.Number)));
        Assert.Throws<ArgumentException>(() => Simple([new("digits", TextArgumentType.Int)], [], Output(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Input("digits")))));
        Assert.Throws<ArgumentException>(() => Simple([new("digits", TextArgumentType.Int)], [new("local", "alias", Expr(Input("digits"), TextArgumentType.Int))], Output(Number("1"), TextArgumentType.Number, "number", new CompiledRamf2Option("maximumFractionDigits", Local("alias")))));
        Assert.Throws<ArgumentException>(() => NumericMessage(new CompiledRamf2Variant([new("1", "1")], [new("a")]), new([new("1.0", "1")], [new("b")]), new([new()], [])));
        Assert.Throws<ArgumentException>(() => NumericMessage(new CompiledRamf2Variant([new("1", "1")], [])));
        Assert.Throws<ArgumentException>(() => NumericMessage(new CompiledRamf2Variant([new("1")], []), new([new()], [])));
        Assert.Throws<ArgumentException>(() => Simple([], [], new CompiledRamf2Node("strong", "close")));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Variant([], new CompiledRamf2Node[4097]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledRamf2Message([new("s", TextArgumentType.String)], [], [new(Input("s"), TextArgumentType.String, "exact")],
            [new([new("é")], []), new([new("e\u0301")], []), new([new()], [])]));
    }
    [Test, DisplayName("v5 hostile decimal spellings reject overflow underflow and rounding")]
    public void DecimalDomain()
    {
        string[] invalid = ["1e29", "1e-29", "79228162514264337593543950336", "0.12345678901234567890123456789", "01", "+1", "NaN", "1e2147483648", "0e2147483648", new string('1', 4097)];
        foreach (string value in invalid) Assert.Throws<ArgumentException>(() => Number(value, "0"));
        Assert.Equal("0", Number("-0.000", "0").Canonical);
        Assert.Equal("0", Number("0e-2147483648", "0").Canonical);
        Assert.Equal("0.0123", Number("1.2300e-2", "0.0123").Canonical);
        Assert.Throws<ArgumentException>(() => Number("1.2300", "1.2300"));
    }
    [Test, DisplayName("v5 output bounds and locale capability errors use public format errors")]
    public void RuntimeErrors()
    {
        Assert.Throws<TranslationFormatException>(() => Simple([], [], new CompiledRamf2Node("12345")).Format([], "en", 4));
        Assert.Throws<TranslationFormatException>(() => NumericMessage(new CompiledRamf2Variant([new()], [])).Format([new("n", 2m)], "zz"));
        Assert.Throws<TranslationFormatException>(() => Simple([], [], Output(Number("1"), TextArgumentType.Number, "rax:relative-time")).Format([], "zz"));
    }
    private static CompiledTranslationSnapshot Snapshot(CompiledRamf2Message message, CompiledRamf2Input[] inputs) => new(new("test", "en",
        [CompiledTranslationDefinition.FromRamf2Inputs("Value", inputs)], [new("en", null, [new(0, "compatibility", CompiledTextMessage.FromRamf2(message))])]), "en");
    [Test, DisplayName("v5 snapshot constant evaluation content locale and contract checking are additive")]
    public void SnapshotDispatch()
    {
        Assert.Equal("1.25", Snapshot(Simple([], [], Output(Number("1.25"), TextArgumentType.Number)), []).Format(new("test", 0, "Value"), []));
        LocalizedTextContent plainV5 = Snapshot(Simple([], [], new CompiledRamf2Node("Plain")), []).FormatContent(new("test", 0, "Value"), []);
        Assert.Equal("Plain", plainV5.Nodes.Span[0].Value);
        var legacy = new CompiledTranslationSnapshot(new("test", "en", [new("Value", [])],
            [new("en", null, [new(0, "", new CompiledTextMessage([new(CompiledTextMessageNodeKind.Text, "Plain")]))])]), "en");
        Assert.Throws<TranslationFormatException>(() => legacy.FormatContent(new("test", 0, "Value"), []));
        var french = new CompiledRamf2Message([], [], [], [new([], [Output(Number("1.25"), TextArgumentType.Number)])], "fr");
        Assert.Equal("1,25", Snapshot(french, []).Format(new("test", 0, "Value"), []));
        Assert.Throws<ArgumentException>(() => Snapshot(Simple([new("n", TextArgumentType.Int)], [], Output(Input("n"), TextArgumentType.Int)), [new("n", TextArgumentType.Number)]));
    }
    private static string MarkupContractJson(int version = 2, string contract = "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{\"level\":{\"type\":\"integer\",\"values\":[],\"default\":\"1\",\"literalOnly\":true,\"minimum\":1,\"maximum\":6}}")
        => "{\"version\":" + version + ",\"contracts\":{\"app:step\":{" + contract + "}},\"messages\":{}}";
    [Test, DisplayName("a linked markup contract reports its declared markup names")]
    public void MarkupContractDeclaresMarkup()
    {
        Ramf2MarkupContract contract = Ramf2MarkupContract.Link(MarkupContractJson());
        Assert.True(contract.DeclaresMarkup("app:step"), "A declared custom markup name was not reported.");
        Assert.False(contract.DeclaresMarkup("app:missing"), "An undeclared markup name was reported.");
        Assert.False(contract.DeclaresMarkup("APP:STEP"), "Markup names must compare ordinally.");
        Assert.False(contract.DeclaresMarkup("rax:link"), "A built-in the contract does not list was reported.");
        Assert.Throws<ArgumentException>(() => contract.DeclaresMarkup(null!));
        Assert.Throws<ArgumentException>(() => contract.DeclaresMarkup(""));
    }

    [Test, DisplayName("markup contract v2 links placement children and bounded integer options exactly")]
    public void MarkupContractV2()
    {
        _ = new Ramf2InlineRenderer(MarkupContractJson());
        Assert.Throws<ArgumentException>(() => _ = new Ramf2InlineRenderer(MarkupContractJson(version: 1)));
        Assert.Throws<ArgumentException>(() => _ = new Ramf2InlineRenderer(MarkupContractJson(version: 3)));
        foreach (string contract in new[]
        {
            "\"kind\":\"paired\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}",
            "\"kind\":\"paired\",\"placement\":\"block\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}",
            "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"none\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}",
            "\"kind\":\"paired\",\"placement\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}",
            "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{\"n\":{\"type\":\"integer\",\"values\":[],\"default\":null,\"literalOnly\":false,\"minimum\":2,\"maximum\":1}}",
            "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{\"n\":{\"type\":\"date\",\"values\":[],\"default\":null,\"literalOnly\":false}}",
        })
            Assert.Throws<Exception>(() => _ = new Ramf2InlineRenderer(MarkupContractJson(contract: contract)));
        // Every v2 message requires content, skeletons and contentLocales; a missing member is a malformed contract.
        const string message = "\"slots\":{},\"structured\":false,\"contentLocales\":{\"en\":\"en\"},\"content\":\"inline\",\"skeletons\":[]";
        _ = Ramf2MarkupContract.Link("{\"version\":2,\"contracts\":{},\"messages\":{\"x\":{" + message + "}}}");
        foreach (string member in new[] { ",\"contentLocales\":{\"en\":\"en\"}", ",\"content\":\"inline\"", ",\"skeletons\":[]" })
        {
            ArgumentException missing = Assert.Throws<ArgumentException>(() => _ = Ramf2MarkupContract.Link("{\"version\":2,\"contracts\":{},\"messages\":{\"x\":{" + message.Replace(member, "", StringComparison.Ordinal) + "}}}"));
            Assert.True(missing.GetType() == typeof(ArgumentException), "Missing " + member + " threw " + missing.GetType().Name);
        }
        Assert.Throws<ArgumentException>(() => _ = Ramf2MarkupContract.Link("{\"version\":2,\"contracts\":{},\"messages\":{\"x\":{" + message.Replace("[]", "[\"p\"]", StringComparison.Ordinal) + "}}}"));
        // Built-ins must have the shape the compiler exports, so a hand-built contract fails at Link and not while projecting.
        const string ol = "\"kind\":\"paired\",\"placement\":\"block\",\"children\":\"list-items\",\"interactive\":false,\"plainText\":\"children\",\"options\":{";
        const string start = "\"start\":{\"type\":\"integer\",\"values\":[],\"default\":\"1\",\"literalOnly\":true,\"minimum\":1,\"maximum\":2147483647}";
        const string marker = "\"marker\":{\"type\":\"enum\",\"values\":[\"decimal\",\"lower-alpha\",\"lower-roman\",\"upper-alpha\",\"upper-roman\"],\"default\":\"decimal\",\"literalOnly\":true}";
        static string BuiltIn(string name, string body) => "{\"version\":2,\"contracts\":{\"" + name + "\":{" + body + "}},\"messages\":{}}";
        _ = Ramf2MarkupContract.Link(BuiltIn("rax:ol", ol + marker + "," + start + "}"));
        foreach ((string name, string body) in new[]
        {
            ("rax:ol", ol + start + "}"),
            ("rax:ol", ol + marker.Replace(",\"upper-roman\"", "", StringComparison.Ordinal) + "," + start + "}"),
            ("rax:ol", ol + marker + "," + start.Replace("\"minimum\":1", "\"minimum\":0", StringComparison.Ordinal) + "}"),
            ("rax:link", "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}"),
            ("rax:unknown", "\"kind\":\"paired\",\"placement\":\"inline\",\"children\":\"inline\",\"interactive\":false,\"plainText\":\"children\",\"options\":{}"),
        })
            Assert.Throws<ArgumentException>(() => _ = Ramf2MarkupContract.Link(BuiltIn(name, body)));
        // The pack-level literal forms are pinned by the shared ramf2-document-v1 corpus; these are the
        // negative and empty forms that no built-in option bound can reach.
        foreach (string text in new[] { "0", "-1", "-2147483648" })
            Assert.True(Ramf2MarkupContract.AcceptsInteger(text, int.MinValue, int.MaxValue), "Integer text rejected: " + text);
        foreach (string text in new[] { "", "-", "-2147483649" })
            Assert.False(Ramf2MarkupContract.AcceptsInteger(text, int.MinValue, int.MaxValue), "Integer text accepted: " + text);
        Assert.False(Ramf2MarkupContract.AcceptsInteger("7", 1, 6), "Integer above maximum accepted");
        Assert.False(Ramf2MarkupContract.AcceptsInteger("0", 1, 6), "Integer below minimum accepted");
    }
    [Test, DisplayName("v5 immutable arrays and compatibility checks run ABI 3, 4 and 5")]
    public void Compatibility()
    {
        Assert.Equal(5, TranslationsCompatibility.Ramf2RuntimeAbiVersion); Assert.Equal(3, TranslationsCompatibility.MinimumRamf2RuntimeAbiVersion);
        Assert.Equal(1, TranslationsCompatibility.RuntimeAbiVersion);
        Assert.False(TranslationsCompatibility.SupportsRamf2RuntimeAbi(2), "Retired ABI 2 must not remain accepted"); Assert.True(TranslationsCompatibility.SupportsRamf2RuntimeAbi(3), "ABI 3 is supported");
        Assert.True(TranslationsCompatibility.SupportsRamf2RuntimeAbi(4), "ABI 4 (deflated locale data) is supported");
        Assert.True(TranslationsCompatibility.SupportsRamf2RuntimeAbi(5), "ABI 5 (binary locale data) is supported");
        TranslationsCompatibility.EnsureRamf2RuntimeAbi(3);
        TranslationsCompatibility.EnsureRamf2RuntimeAbi(4);
        TranslationsCompatibility.EnsureRamf2RuntimeAbi(5);
        foreach (int version in new[] { -1, 0, 1, 2, 6, int.MaxValue }) Assert.Throws<NotSupportedException>(() => TranslationsCompatibility.EnsureRamf2RuntimeAbi(version));
        // A catalog generated for a later runtime names both sides of the mismatch and what to do.
        Assert.Throws<NotSupportedException>(() => TranslationsCompatibility.EnsureRamf2RuntimeAbi(6),
            "the generated catalog needs RAMF2 runtime ABI 6, and this RunicArtifex.Translations runs versions 3 to 5. Reference RunicArtifex.Translations and RunicArtifex.Translations.Build of the same version");
        CompiledRamf2Node[] nodes = [new("original")]; var message = Simple([], [], nodes); nodes[0] = new("changed");
        message.Variants.ToArray()[0] = new([], [new("changed")]);
        Assert.Equal("original", message.Format([], "en"));
        Assert.Equal<CompiledRamf2Message?>(null, new CompiledTextMessage([new(CompiledTextMessageNodeKind.Text, "old")], true).Ramf2V5);
        Assert.Throws<ArgumentNullException>(() => _ = new CompiledTextMessage(null!));
    }
}
