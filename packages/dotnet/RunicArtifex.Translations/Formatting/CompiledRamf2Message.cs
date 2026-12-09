using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace RunicArtifex.Translations.Generated;

/// <summary>
/// Selects the internal constructors that take a model the compiler already validated, such as a generated catalog's
/// locale data: they keep the arrays they are given and skip the semantic checks of the public constructors.
/// </summary>
internal enum TrustedRamf2 { Compiler }

/// <summary>A normalized v5 value: input, local, string-literal or number-literal.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Value
{
    /// <summary>Creates a value, verifying exact authored/canonical numeric agreement.</summary>
    public CompiledRamf2Value(string kind, string value, string? canonical = null)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (kind is not ("input" or "local" or "string-literal" or "number-literal")) throw new ArgumentException("Unknown v5 value kind.", nameof(kind));
        if (kind is "input" or "local") Ramf2RuntimeValidation.Name(value);
        if (kind == "number-literal")
        {
            if (!Ramf2RuntimeDecimal.TryCanonicalize(value, out string exact) || canonical != exact)
                throw new ArgumentException("Number literal has an invalid or inconsistent canonical value.", nameof(canonical));
        }
        else if (canonical is not null) throw new ArgumentException("Only numeric literals have a canonical field.", nameof(canonical));
        Kind = kind; Value = value; Canonical = canonical;
    }
    internal CompiledRamf2Value(TrustedRamf2 _, string kind, string value, string? canonical)
    { Kind = kind; Value = value; Canonical = canonical; }
    /// <summary>The normalized value tag.</summary>
    public string Kind { get; }
    /// <summary>The NFC reference name or decoded authored literal.</summary>
    public string Value { get; }
    /// <summary>The exact portable number, present only for a numeric literal.</summary>
    public string? Canonical { get; }
}

/// <summary>An ordered typed formatter or markup option.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Option
{
    /// <summary>Creates an option.</summary>
    public CompiledRamf2Option(string name, CompiledRamf2Value value)
    { Ramf2RuntimeValidation.Name(name, true); Name = name; Value = value ?? throw new ArgumentNullException(nameof(value)); }
    internal CompiledRamf2Option(TrustedRamf2 _, string name, CompiledRamf2Value value) { Name = name; Value = value; }
    /// <summary>The option name.</summary>
    public string Name { get; }
    /// <summary>The literal or typed reference.</summary>
    public CompiledRamf2Value Value { get; }
}

/// <summary>An inert v5 annotation; absent and empty literal values remain distinct.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Annotation
{
    /// <summary>Creates an inert annotation with an optional literal value.</summary>
    public CompiledRamf2Annotation(string name, CompiledRamf2Value? value = null)
    {
        Ramf2RuntimeValidation.Name(name, true);
        if (value?.Kind is "input" or "local") throw new ArgumentException("Annotations cannot reference values.", nameof(value));
        Name = name; Value = value;
    }
    internal CompiledRamf2Annotation(TrustedRamf2 _, string name, CompiledRamf2Value? value) { Name = name; Value = value; }
    /// <summary>The annotation name.</summary>
    public string Name { get; }
    /// <summary>The optional literal. Null means valueless.</summary>
    public CompiledRamf2Value? Value { get; }
}

/// <summary>A v5 expression over an underlying typed carrier and independent formatting metadata.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Expression
{
    /// <summary>Creates an expression. A missing function inherits operand formatting.</summary>
    public CompiledRamf2Expression(CompiledRamf2Value operand, TextArgumentType valueType, string? function = null,
        IReadOnlyList<CompiledRamf2Option>? options = null, IReadOnlyList<CompiledRamf2Annotation>? annotations = null)
    {
        Operand = operand ?? throw new ArgumentNullException(nameof(operand));
        Ramf2RuntimeValidation.Type(valueType);
        ValueType = valueType; Function = function;
        OptionArray = Ramf2RuntimeValidation.Copy(options, int.MaxValue);
        AnnotationArray = Ramf2RuntimeValidation.Copy(annotations, int.MaxValue);
        Ramf2RuntimeValidation.UniqueOptions(OptionArray);
        Ramf2RuntimeValidation.UniqueAnnotations(AnnotationArray);
        Ramf2RuntimeValidation.Function(this);
    }
    internal CompiledRamf2Expression(TrustedRamf2 _, CompiledRamf2Value operand, TextArgumentType valueType, string? function,
        CompiledRamf2Option[] options, CompiledRamf2Annotation[] annotations)
    { Operand = operand; ValueType = valueType; Function = function; OptionArray = options; AnnotationArray = annotations; }
    /// <summary>The underlying value reference or literal.</summary>
    public CompiledRamf2Value Operand { get; }
    /// <summary>The underlying carrier, unchanged by formatting.</summary>
    public TextArgumentType ValueType { get; }
    /// <summary>The explicit function, or null for inheritance.</summary>
    public string? Function { get; }
    /// <summary>Ordered typed options.</summary>
    public ReadOnlyMemory<CompiledRamf2Option> Options => (CompiledRamf2Option[])OptionArray.Clone();
    /// <summary>Ordered inert annotations retained at the runtime model boundary.</summary>
    public ReadOnlyMemory<CompiledRamf2Annotation> Annotations => (CompiledRamf2Annotation[])AnnotationArray.Clone();
    internal CompiledRamf2Option[] OptionArray { get; }
    internal CompiledRamf2Annotation[] AnnotationArray { get; }
}

/// <summary>A v5 caller input, independently of locale formatting choices.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Input
{
    /// <summary>Creates a caller contract entry.</summary>
    public CompiledRamf2Input(string name, TextArgumentType type)
    { Ramf2RuntimeValidation.Name(name); Ramf2RuntimeValidation.Type(type); Name = name; Type = type; }
    internal CompiledRamf2Input(TrustedRamf2 _, string name, TextArgumentType type) { Name = name; Type = type; }
    /// <summary>The NFC input identity.</summary>
    public string Name { get; }
    /// <summary>The required underlying carrier.</summary>
    public TextArgumentType Type { get; }
}

/// <summary>An ordered input or local declaration.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Declaration
{
    /// <summary>Creates a declaration with kind input or local.</summary>
    public CompiledRamf2Declaration(string kind, string name, CompiledRamf2Expression expression)
    {
        if (kind is not ("input" or "local")) throw new ArgumentException("Unknown declaration kind.", nameof(kind));
        Ramf2RuntimeValidation.Name(name); Kind = kind; Name = name;
        Expression = expression ?? throw new ArgumentNullException(nameof(expression));
    }
    internal CompiledRamf2Declaration(TrustedRamf2 _, string kind, string name, CompiledRamf2Expression expression)
    { Kind = kind; Name = name; Expression = expression; }
    /// <summary>The declaration kind.</summary>
    public string Kind { get; }
    /// <summary>The declared NFC identity.</summary>
    public string Name { get; }
    /// <summary>The value and its formatting metadata.</summary>
    public CompiledRamf2Expression Expression { get; }
}

/// <summary>A resolved selector identity and selection function.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Selector
{
    /// <summary>Creates a selector with exact, plural or ordinal selection.</summary>
    public CompiledRamf2Selector(CompiledRamf2Value value, TextArgumentType type, string function)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Kind is not ("input" or "local") || type is not (TextArgumentType.String or TextArgumentType.Bool or TextArgumentType.Int or TextArgumentType.Number) ||
            function is not ("exact" or "plural" or "ordinal") || (type is TextArgumentType.String or TextArgumentType.Bool && function != "exact"))
            throw new ArgumentException("Invalid v5 selector.", nameof(value));
        Value = value; Type = type; Function = function;
    }
    internal CompiledRamf2Selector(TrustedRamf2 _, CompiledRamf2Value value, TextArgumentType type, string function)
    { Value = value; Type = type; Function = function; }
    /// <summary>The input or local reference.</summary>
    public CompiledRamf2Value Value { get; }
    /// <summary>The underlying selector carrier.</summary>
    public TextArgumentType Type { get; }
    /// <summary>The resolved selection function.</summary>
    public string Function { get; }
}

/// <summary>A tagged wildcard or literal key, preserving literal stars.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Key
{
    /// <summary>Creates a wildcard when value is null, otherwise an exact or category literal.</summary>
    public CompiledRamf2Key(string? value = null, string? canonical = null)
    {
        if (canonical is not null && (value is null || !Ramf2RuntimeDecimal.TryCanonicalize(value, out string exact) || canonical != exact))
            throw new ArgumentException("Invalid canonical selector key.", nameof(canonical));
        Value = value; Canonical = canonical;
    }
    internal CompiledRamf2Key(TrustedRamf2 _, string value, string? canonical) { Value = value; Canonical = canonical; }
    /// <summary>The shared wildcard key of trusted models.</summary>
    internal static CompiledRamf2Key Wildcard { get; } = new();
    /// <summary>Null denotes wildcard; all other strings are literal values.</summary>
    public string? Value { get; }
    /// <summary>The canonical numeric exact key, when present.</summary>
    public string? Canonical { get; }
}

/// <summary>A closed v5 pattern node containing text, an expression, or a linked markup event.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Node
{
    /// <summary>Creates literal authored text.</summary>
    public CompiledRamf2Node(string text)
    { ArgumentNullException.ThrowIfNull(text); if (text.Length > 65536) throw new ArgumentException("Text node exceeds the v5 limit.", nameof(text)); Kind = "text"; Value = text; OptionArray = []; AnnotationArray = []; }
    /// <summary>Creates an expression node.</summary>
    public CompiledRamf2Node(CompiledRamf2Expression expression)
    { Expression = expression ?? throw new ArgumentNullException(nameof(expression)); Kind = "expression"; Value = string.Empty; OptionArray = []; AnnotationArray = []; }
    /// <summary>Creates an open, close or standalone markup event after project contract linking.</summary>
    public CompiledRamf2Node(string name, string markupKind, IReadOnlyList<CompiledRamf2Option>? options = null,
        IReadOnlyList<CompiledRamf2Annotation>? annotations = null)
    {
        Ramf2RuntimeValidation.Name(name, true);
        if (markupKind is not ("open" or "close" or "standalone")) throw new ArgumentException("Invalid markup event.", nameof(markupKind));
        Kind = "markup"; Value = name; MarkupKind = markupKind;
        OptionArray = Ramf2RuntimeValidation.Copy(options, int.MaxValue); AnnotationArray = Ramf2RuntimeValidation.Copy(annotations, int.MaxValue);
        Ramf2RuntimeValidation.UniqueOptions(OptionArray);
        Ramf2RuntimeValidation.UniqueAnnotations(AnnotationArray);
    }
    internal CompiledRamf2Node(TrustedRamf2 _, string name, string markupKind, CompiledRamf2Option[] options, CompiledRamf2Annotation[] annotations)
    { Kind = "markup"; Value = name; MarkupKind = markupKind; OptionArray = options; AnnotationArray = annotations; }
    /// <summary>The text, expression or markup tag.</summary>
    public string Kind { get; }
    /// <summary>Authored text or linked markup identity.</summary>
    public string Value { get; }
    /// <summary>The expression, only on expression nodes.</summary>
    public CompiledRamf2Expression? Expression { get; }
    /// <summary>The open, close or standalone event tag.</summary>
    public string? MarkupKind { get; }
    /// <summary>Ordered typed markup options.</summary>
    public ReadOnlyMemory<CompiledRamf2Option> Options => (CompiledRamf2Option[])OptionArray.Clone();
    /// <summary>Ordered inert annotations, including those on closing events.</summary>
    public ReadOnlyMemory<CompiledRamf2Annotation> Annotations => (CompiledRamf2Annotation[])AnnotationArray.Clone();
    internal CompiledRamf2Option[] OptionArray { get; }
    internal CompiledRamf2Annotation[] AnnotationArray { get; }
}

/// <summary>A v5 authored variant with a structural key vector.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Variant
{
    /// <summary>Creates a variant, or a simple pattern with no keys.</summary>
    public CompiledRamf2Variant(IReadOnlyList<CompiledRamf2Key> keys, IReadOnlyList<CompiledRamf2Node> nodes)
    { ArgumentNullException.ThrowIfNull(keys); ArgumentNullException.ThrowIfNull(nodes); KeyArray = Ramf2RuntimeValidation.Copy(keys, 16); NodeArray = Ramf2RuntimeValidation.Copy(nodes, 4096); }
    internal CompiledRamf2Variant(TrustedRamf2 _, CompiledRamf2Key[] keys, CompiledRamf2Node[] nodes) { KeyArray = keys; NodeArray = nodes; }
    /// <summary>Keys in selector order.</summary>
    public ReadOnlyMemory<CompiledRamf2Key> Keys => (CompiledRamf2Key[])KeyArray.Clone();
    /// <summary>Ordered pattern nodes.</summary>
    public ReadOnlyMemory<CompiledRamf2Node> Nodes => (CompiledRamf2Node[])NodeArray.Clone();
    internal CompiledRamf2Key[] KeyArray { get; }
    internal CompiledRamf2Node[] NodeArray { get; }
}

/// <summary>A validated executable v5 message, distinct from the v4 runtime model.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class CompiledRamf2Message
{
    /// <summary>Creates a message after normalized v5 lowering and project markup linking.</summary>
    public CompiledRamf2Message(IReadOnlyList<CompiledRamf2Input> inputs, IReadOnlyList<CompiledRamf2Declaration> declarations,
        IReadOnlyList<CompiledRamf2Selector> selectors, IReadOnlyList<CompiledRamf2Variant> variants, string? contentLocale = null)
    {
        ArgumentNullException.ThrowIfNull(inputs); ArgumentNullException.ThrowIfNull(declarations);
        ArgumentNullException.ThrowIfNull(selectors); ArgumentNullException.ThrowIfNull(variants);
        InputArray = Ramf2RuntimeValidation.Copy(inputs, 32); DeclarationArray = Ramf2RuntimeValidation.Copy(declarations, 256);
        SelectorArray = Ramf2RuntimeValidation.Copy(selectors, 16); VariantArray = Ramf2RuntimeValidation.Copy(variants, 256);
        if (contentLocale is not null && !LocaleTag.TryCanonicalize(contentLocale, out _)) throw new ArgumentException("Invalid content locale.", nameof(contentLocale));
        ContentLocale = contentLocale;
        Ramf2RuntimeValidation.Message(this);
    }
    internal CompiledRamf2Message(TrustedRamf2 _, CompiledRamf2Input[] inputs, CompiledRamf2Declaration[] declarations,
        CompiledRamf2Selector[] selectors, CompiledRamf2Variant[] variants, string? contentLocale)
    {
        InputArray = inputs; DeclarationArray = declarations; SelectorArray = selectors; VariantArray = variants; ContentLocale = contentLocale;
        foreach (var variant in variants)
            foreach (var node in variant.NodeArray)
                if (node.Kind == "markup") { HasMarkup = true; return; }
    }
    /// <summary>The ordinally sorted caller input contract.</summary>
    public ReadOnlyMemory<CompiledRamf2Input> Inputs => (CompiledRamf2Input[])InputArray.Clone();
    /// <summary>Ordered declarations.</summary>
    public ReadOnlyMemory<CompiledRamf2Declaration> Declarations => (CompiledRamf2Declaration[])DeclarationArray.Clone();
    /// <summary>Selectors in rank comparison order.</summary>
    public ReadOnlyMemory<CompiledRamf2Selector> Selectors => (CompiledRamf2Selector[])SelectorArray.Clone();
    /// <summary>Variants in authored order.</summary>
    public ReadOnlyMemory<CompiledRamf2Variant> Variants => (CompiledRamf2Variant[])VariantArray.Clone();
    /// <summary>The effective content locale when whole-message fallback applies.</summary>
    public string? ContentLocale { get; }
    /// <summary>Formats using typed carriers; caller formatting hints do not replace message functions.</summary>
    public string Format(ReadOnlySpan<TextArgument> arguments, string locale, int maximumOutputLength = TextPatternFormatter.DefaultMaximumOutputLength) =>
        Ramf2RuntimeEvaluator.Format(this, arguments, locale, maximumOutputLength);
    /// <summary>Produces linked semantic content. Annotations remain on this model and the corresponding output nodes.</summary>
    public LocalizedTextContent FormatContent(ReadOnlySpan<TextArgument> arguments, string locale, int maximumOutputLength = TextPatternFormatter.DefaultMaximumOutputLength) =>
        Ramf2RuntimeEvaluator.FormatContent(this, arguments, locale, maximumOutputLength);
    internal CompiledRamf2Input[] InputArray { get; }
    internal CompiledRamf2Declaration[] DeclarationArray { get; }
    internal CompiledRamf2Selector[] SelectorArray { get; }
    internal CompiledRamf2Variant[] VariantArray { get; }
    internal bool HasMarkup { get; set; }
    /// <summary>
    /// The pinned CLDR data the compiler embedded with this message: a generated catalog's currency, unit and compact data,
    /// or a locale artifact's <c>formatData</c>; null when it has none.
    /// </summary>
    internal Ramf2FormatData? FormatData { get; set; }

    private Ramf2FormatData? _bound;

    /// <summary>
    /// The data formatting uses: <see cref="FormatData"/>, with the catalog's currency, unit and compact data when a pack
    /// or overlay message brings none of its own (<see cref="BindCatalogFormatData"/>), as the ESM runtime borrows them.
    /// </summary>
    internal Ramf2FormatData? EffectiveFormatData => _bound ?? FormatData;

    /// <summary>Binds a pack or overlay message to the catalog it formats for; the last binding wins.</summary>
    internal void BindCatalogFormatData(Ramf2FormatData? catalog) => _bound = Ramf2FormatData.Combine(FormatData, catalog);
}
