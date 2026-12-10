using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RunicArtifex.Translations.Compiler;

/// <summary>Lossless lexical categories; text and trivia are never discarded.</summary>
internal enum Mf2SyntaxTokenKind { Text, Whitespace, PatternStart, PatternEnd, ExpressionStart, ExpressionEnd, Variable, Literal, Function, Attribute, MarkupOpen, MarkupClose, Standalone, Equals, Name, Invalid }
/// <summary>One exact source slice, including its original spelling.</summary>
internal sealed record Mf2SyntaxToken(Mf2SyntaxTokenKind Kind, string Raw, string Value, TextSourceLocation Location);
/// <summary>MF2 operands retain whether a value is a variable, number or string literal.</summary>
internal enum Mf2OperandKind { Variable, Number, String }
internal sealed record Mf2OperandSyntax(Mf2OperandKind Kind, string Value, bool Quoted, Mf2Span Span)
{
    public TextSourceLocation Location => Span.Location;
}
/// <summary>Attributes are distinct from function/markup options and may be valueless.</summary>
internal sealed record Mf2PropertySyntax(string Name, Mf2OperandSyntax? Value, bool IsAttribute, Mf2Span Span)
{
    public TextSourceLocation Location => Span.Location;
}
internal enum Mf2MarkupKind { None, Open, Close, Standalone }
/// <summary>A syntax expression before function resolution or renderer-profile validation.</summary>
internal sealed record Mf2ExpressionSyntax(Mf2OperandSyntax? Operand, string? Function, string? MarkupName,
    Mf2MarkupKind MarkupKind, IReadOnlyList<Mf2PropertySyntax> Options, IReadOnlyList<Mf2PropertySyntax> Attributes,
    Mf2Span Span)
{
    public TextSourceLocation Location => Span.Location;
}
/// <summary>A declaration retains its expression and exact source symbol.</summary>
internal sealed record Mf2VariantSyntax(IReadOnlyList<string> Keys, Mf2Span Span)
{
    public TextSourceLocation Location => Span.Location;
    public Mf2Span PatternSpan { get; init; } = Span;
    public TextSourceLocation PatternLocation => PatternSpan.Location;
    public IReadOnlyList<Mf2Span> KeySpans { get; init; } = Array.Empty<Mf2Span>();
    public IReadOnlyList<TextSourceLocation> KeyLocations => KeySpans.Count == 0 ? Array.Empty<TextSourceLocation>() : KeySpans.Select(span => span.Location).ToArray();
}
internal sealed record Mf2MatchSyntax(IReadOnlyList<string> Selectors, Mf2Span Span)
{
    public TextSourceLocation Location => Span.Location;
}
internal sealed record Mf2DeclarationSyntax(string Kind, string Name, Mf2Span NameSpan, Mf2ExpressionSyntax Expression, Mf2Span Span)
{
    public TextSourceLocation NameLocation => NameSpan.Location;
    public TextSourceLocation Location => Span.Location;
}

/// <summary>
/// The text of one MF2 message and its path: the syntax keeps its nodes' extents as character offsets into it, and a
/// node's <see cref="TextSourceLocation"/> is made from them when read, with the values the reader computes (lines from
/// '\n', UTF-16 columns, UTF-8 byte offsets), instead of one location object per node (docs/plans/compact-syntax-tree.md, option A).
/// </summary>
internal sealed class Mf2SourceMap(string path, string text, bool ascii)
{
    internal string Path { get; } = path;
    internal string Text { get; } = text;

    internal TextSourceLocation Location(int from, int to)
    {
        int line = LineOf(from, out int lineStart), endLine = LineOf(to, out int endLineStart);
        int fromByte = ByteOffset(from), toByte = ByteOffset(to);
        return new TextSourceLocation(Path, fromByte, toByte - fromByte, line + 1, from - lineStart + 1, endLine + 1, to - endLineStart + 1);
    }

    // The line of a character offset (from 0) and its first character: the newlines before it.
    private int LineOf(int offset, out int lineStart)
    {
        int line = 0; lineStart = 0;
        for (int newline = Text.IndexOf('\n'); newline >= 0 && newline < offset; newline = Text.IndexOf('\n', newline + 1)) { line++; lineStart = newline + 1; }
        return line;
    }

    // The UTF-8 offset of a character offset; an offset inside a surrogate pair is the pair's first byte, as the reader maps it.
    internal int ByteOffset(int offset)
    {
        if (ascii) return offset;
        int bytes = 0;
        for (int index = 0; index < offset;)
        {
            Rune rune = Rune.GetRuneAt(Text, index);
            if (index + rune.Utf16SequenceLength > offset) break;
            bytes += rune.Utf8SequenceLength; index += rune.Utf16SequenceLength;
        }
        return bytes;
    }
}

/// <summary>The extent of a syntax node: character offsets into its message's text.</summary>
internal readonly record struct Mf2Span(Mf2SourceMap Map, int From, int To)
{
    public TextSourceLocation Location => Map.Location(From, To);
    // The UTF-8 offsets of Location, without its lines and columns: what lowering needs, computed without allocating.
    public int StartByte => Map.ByteOffset(From);
    public int EndByte => Map.ByteOffset(To);
}
/// <summary>Full original bytes, a contiguous token stream and parsed expressions for authoring tools.</summary>
internal sealed class Mf2SyntaxDocument
{
    internal Mf2SyntaxDocument(TranslationSource source, List<Mf2SyntaxToken>? tokens, List<Mf2ExpressionSyntax> expressions,
        List<Mf2DeclarationSyntax> declarations, List<Mf2VariantSyntax> variants, Mf2MatchSyntax? match, TranslationDiagnostic[] diagnostics,
        TranslationCompilerOptions? options = null, string? text = null, Mf2Span? body = null)
    {
        // Without a token stream (a compile's reader, which needs none), Tokens reads it when asked.
        _tokens = tokens?.AsReadOnly(); Body = body; Expressions = Compact(expressions); Declarations = Compact(declarations); Variants = Compact(variants); Match = match;
        Diagnostics = diagnostics.Length == 0 ? NoDiagnostics : Array.AsReadOnly(diagnostics);
        _options = options; _text = text;
        // A message read from its text keeps the text (which it shares with its resource node), not a copy of its bytes,
        // nor a weak handle to them: one per message makes every collection slower, and few messages are asked for bytes.
        if (text is null) _source = source;
        else _path = source.Path;
    }

    private readonly TranslationSource? _source;
    private readonly string? _path;
    private WeakReference<TranslationSource>? _releasedSource;

    /// <summary>The UTF-8 source of the message; for a message read from its text, made again from the text when needed.</summary>
    public TranslationSource Source
    {
        get
        {
            if (_source is not null) return _source;
            if (Volatile.Read(ref _releasedSource) is { } cached && cached.TryGetTarget(out TranslationSource? source)) return source;
            source = TranslationSource.Owned(_path!, Encoding.UTF8.GetBytes(_text!));
            Volatile.Write(ref _releasedSource, new WeakReference<TranslationSource>(source));
            return source;
        }
    }
    private static readonly IReadOnlyList<TranslationDiagnostic> NoDiagnostics = Array.AsReadOnly(Array.Empty<TranslationDiagnostic>());

    /// <summary>The length of <see cref="Source"/> in UTF-8 bytes, without making it.</summary>
    internal int ByteLength => _source?.Bytes.Length ?? Encoding.UTF8.GetByteCount(_text!);

    /// <summary>The message text: the UTF-8 of <see cref="Source"/> decoded, without making it.</summary>
    internal string Text => _text ?? Encoding.UTF8.GetString(_source!.Bytes);

    /// <summary>A list as a read-only array of its items: the shared empty array when it has none.</summary>
    internal static IReadOnlyList<T> Compact<T>(List<T> items) => items.Count == 0 ? Array.Empty<T>() : Array.AsReadOnly(items.ToArray());

    // The token stream: held until a validation session has compiled the message (ReleaseTokens), then read again from
    // the source on demand and kept only while someone uses it. The tokens are the same either way.
    private IReadOnlyList<Mf2SyntaxToken>? _tokens;
    private WeakReference<IReadOnlyList<Mf2SyntaxToken>>? _released;
    private readonly TranslationCompilerOptions? _options;
    private readonly string? _text;

    public IReadOnlyList<Mf2SyntaxToken> Tokens
    {
        get
        {
            if (Volatile.Read(ref _tokens) is { } tokens) return tokens;
            if (Volatile.Read(ref _released) is { } released && released.TryGetTarget(out tokens)) return tokens;
            tokens = Mf2SyntaxReader.Read(Source, _options, _text, CancellationToken.None).Tokens;
            Volatile.Write(ref _released, new WeakReference<IReadOnlyList<Mf2SyntaxToken>>(tokens));
            return tokens;
        }
    }

    /// <summary>
    /// Lets the token stream go once it is no longer needed to compile the message (a validation session memoizes the
    /// compile); <see cref="Tokens"/> reads it again from <see cref="Source"/> when asked.
    /// </summary>
    internal void ReleaseTokens()
    {
        if (Volatile.Read(ref _tokens) is not { } tokens) return;
        Volatile.Write(ref _released, new WeakReference<IReadOnlyList<Mf2SyntaxToken>>(tokens));
        Volatile.Write(ref _tokens, null);
    }
    /// <summary>The quoted pattern of a complex message without a matcher, <c>{{…}}</c>; null for a simple message or a matcher.</summary>
    internal Mf2Span? Body { get; }

    /// <summary>Whether the reader reported an error (the token-free checks below read valid messages only).</summary>
    internal bool HasErrors
    {
        get
        {
            foreach (TranslationDiagnostic diagnostic in Diagnostics) if (diagnostic.Severity == TranslationDiagnosticSeverity.Error) return true;
            return false;
        }
    }
    public IReadOnlyList<Mf2ExpressionSyntax> Expressions { get; }
    public IReadOnlyList<Mf2DeclarationSyntax> Declarations { get; }
    public IReadOnlyList<Mf2VariantSyntax> Variants { get; }
    public Mf2MatchSyntax? Match { get; }
    public IReadOnlyList<TranslationDiagnostic> Diagnostics { get; }
    /// <summary>Finds semantic variable occurrences, excluding quoted literals and pattern text.</summary>
    public IReadOnlyList<TextSourceLocation> VariableReferences(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var found = new Dictionary<int, TextSourceLocation>();
        foreach (var declaration in Declarations)
            if (declaration.Name == name) found[declaration.NameLocation.StartByte] = declaration.NameLocation;
        foreach (var expression in Expressions)
        {
            Add(expression.Operand);
            foreach (var property in expression.Options.Concat(expression.Attributes)) Add(property.Value);
        }
        foreach (var token in Tokens)
            if (token.Kind == Mf2SyntaxTokenKind.Variable && token.Value == name) found[token.Location.StartByte] = token.Location;
        return Array.AsReadOnly(found.Values.OrderBy(location => location.StartByte).ToArray());
        void Add(Mf2OperandSyntax? operand) { if (operand?.Kind == Mf2OperandKind.Variable && operand.Value == name) found[operand.Location.StartByte] = operand.Location; }
    }
    public bool Success => !Diagnostics.Any(d => d.Severity == TranslationDiagnosticSeverity.Error);
}

/// <summary>Reads MF2 source independently of executable functions and balanced-inline markup rules.</summary>
internal static class Mf2SyntaxReader
{
    public static Mf2SyntaxDocument Read(TranslationSource source, TranslationCompilerOptions? options = null, CancellationToken cancellationToken = default) =>
        Read(source, options, null, cancellationToken);

    /// <param name="text">The source's text, when the caller has it (it is the UTF-8 decoding of the bytes): the syntax
    /// shares it instead of decoding the bytes again.</param>
    internal static Mf2SyntaxDocument Read(TranslationSource source, TranslationCompilerOptions? options, string? text, CancellationToken cancellationToken) =>
        Read(source, options, text, true, cancellationToken);

    /// <param name="tokens">Whether to keep the token stream: a compile needs none (its document reads it when asked).</param>
    internal static Mf2SyntaxDocument Read(TranslationSource source, TranslationCompilerOptions? options, string? text, bool tokens, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source); options ??= new TranslationCompilerOptions();
        return new Reader(source, options, cancellationToken, text, tokens).Read();
    }

    /// <summary>
    /// <paramref name="message"/>, a message of a source in <paramref name="format"/>, with Translations' function, option,
    /// attribute and markup names spelled in the current namespace (<see cref="TranslationCatalogFormats.CanonicalName"/>). An
    /// override seeded from a library catalog in the former format is the application's own source, in the current format.
    /// Only names are respelled, never text; a message with a syntax error is returned unchanged.
    /// </summary>
    internal static string ToCurrentNamespace(string message, TranslationCatalogFormat format)
    {
        ArgumentNullException.ThrowIfNull(message);
        string from = TranslationCatalogFormats.Namespace(format), to = TranslationCatalogFormats.Namespace(TranslationCatalogFormats.Current);
        if (format == TranslationCatalogFormats.Current || !message.Contains(from, StringComparison.Ordinal)) return message;
        Mf2SyntaxDocument syntax = Read(new TranslationSource("message" + TranslationCatalogFormats.SourceExtension(format), Encoding.UTF8.GetBytes(message)), null, message, true,
            CancellationToken.None);
        if (syntax.Diagnostics.Any(static diagnostic => diagnostic.Severity == TranslationDiagnosticSeverity.Error)) return message;
        var text = new StringBuilder(message.Length);
        int length = 0;
        foreach (Mf2SyntaxToken token in syntax.Tokens)
        {
            length += token.Raw.Length;
            // A name token reads its name as the current one (Value); in its text the name follows the token's sigil
            // (':', '@', '#' or '/') and an optional bidirectional mark.
            int at = token.Kind is Mf2SyntaxTokenKind.Function or Mf2SyntaxTokenKind.Attribute or Mf2SyntaxTokenKind.MarkupOpen or Mf2SyntaxTokenKind.MarkupClose or
                Mf2SyntaxTokenKind.Name && token.Value.StartsWith(to, StringComparison.Ordinal) ? token.Raw.IndexOf(from, StringComparison.Ordinal) : -1;
            if (at < 0 || !token.Raw.AsSpan(0, at).ToString().All(static c => c is ':' or '@' or '#' or '/' or '\u061c' or '\u200e' or '\u200f' or >= '\u2066' and <= '\u2069'))
                text.Append(token.Raw);
            else text.Append(token.Raw, 0, at).Append(to).Append(token.Raw, at + from.Length, token.Raw.Length - at - from.Length);
        }
        // The token stream is contiguous; if it ever were not, the message is left as it is.
        return length == message.Length ? text.ToString() : message;
    }

    /// <summary>Checks declaration and matcher constraints independently of syntax and target support.</summary>
    private static readonly IReadOnlyList<TranslationDiagnostic> NoDiagnostics = Array.AsReadOnly(Array.Empty<TranslationDiagnostic>());

    public static IReadOnlyList<TranslationDiagnostic> ValidateDataModel(Mf2SyntaxDocument syntax)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        // Only declarations and a matcher have data-model constraints.
        if (syntax.Declarations.Count == 0 && syntax.Match is null) return NoDiagnostics;
        var diagnostics = new DiagnosticBag();
        var declared = new HashSet<string>(StringComparer.Ordinal);
        var previousVariables = new HashSet<string>(StringComparer.Ordinal);
        var locals = syntax.Declarations.Where(d => d.Kind == "local").Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var declaration in syntax.Declarations)
        {
            // LDML 48.2 forbids binding a variable mentioned anywhere in an earlier
            // declaration, including option operands, not just earlier bindings.
            // An input's own operand is permitted, but its function options must
            // not refer to the input being bound by this declaration.
            bool selfOption = declaration.Kind == "input" && declaration.Expression.Options.Any(option =>
                option.Value is { Kind: Mf2OperandKind.Variable } value && value.Value == declaration.Name);
            if (previousVariables.Contains(declaration.Name) || selfOption) Error("Duplicate declaration '" + declaration.Name + "'.", declaration.NameLocation);
            // The variables of the declaration's expression: in a valid message, its variable operand and option values (an
            // attribute value is a literal), which are its variable tokens; otherwise the tokens.
            if (!syntax.HasErrors)
            {
                if (declaration.Expression.Operand is { Kind: Mf2OperandKind.Variable } operand) Reference(operand.Value, operand.Span);
                foreach (var option in declaration.Expression.Options)
                    if (option.Value is { Kind: Mf2OperandKind.Variable } value) Reference(value.Value, value.Span);
            }
            else foreach (var token in syntax.Tokens.Where(t => t.Kind == Mf2SyntaxTokenKind.Variable && t.Location.StartByte >= declaration.Expression.Location.StartByte && t.Location.StartByte < declaration.Expression.Location.StartByte + declaration.Expression.Location.LengthBytes))
            {
                if (locals.Contains(token.Value) && !declared.Contains(token.Value)) Error("Local '" + token.Value + "' is referenced before its declaration.", token.Location);
                previousVariables.Add(token.Value);
            }
            previousVariables.Add(declaration.Name);
            declared.Add(declaration.Name);
        }
        if (syntax.Match is { } match)
        {
            var variants = new HashSet<string>(StringComparer.Ordinal); bool fallback = false;
            foreach (var variant in syntax.Variants)
            {
                if (variant.Keys.Count != match.Selectors.Count) Error("Variant key count must match selector count.", variant.Location);
                string[] keys = variant.Keys.Select(key => key == "*" ? "wildcard" : "literal:" + DecodeVariantKey(key)).ToArray();
                if (!variants.Add(string.Join("", keys.Select(key => key.Length + ":" + key)))) Error("Duplicate variant keys.", variant.Location);
                fallback |= variant.Keys.Count == match.Selectors.Count && variant.Keys.All(key => key == "*");
            }
            if (!fallback) Error("A matcher requires a catch-all variant.", match.Location);
        }
        return Array.AsReadOnly(diagnostics.ToSortedArray());
        void Error(string message, TextSourceLocation location) => diagnostics.Add("RAXTR0067", TranslationDiagnosticSeverity.Error, message, location);
        void Reference(string name, Mf2Span span)
        {
            if (locals.Contains(name) && !declared.Contains(name)) Error("Local '" + name + "' is referenced before its declaration.", span.Location);
            previousVariables.Add(name);
        }
    }
    private static string DecodeVariantKey(string raw)
    {
        if (!raw.StartsWith('|')) return raw.Normalize(NormalizationForm.FormC);
        var value = new StringBuilder();
        for (int i = 1; i < raw.Length - 1; i++)
        {
            if (raw[i] == '\\') i++;
            value.Append(raw[i]);
        }
        return value.ToString().Normalize(NormalizationForm.FormC);
    }
    /// <summary>Validates the balanced inline profile of Translations without changing the MF2 syntax tree.</summary>
    public static IReadOnlyList<TranslationDiagnostic> ValidateInlineProfile(Mf2SyntaxDocument syntax)
    {
        ArgumentNullException.ThrowIfNull(syntax);
        // Only opening and closing markup can be unbalanced.
        bool markup = false;
        foreach (var expression in syntax.Expressions)
            if (expression.MarkupKind is Mf2MarkupKind.Open or Mf2MarkupKind.Close) { markup = true; break; }
        if (!markup) return NoDiagnostics;
        var diagnostics = new DiagnosticBag(); var stack = new Stack<Mf2ExpressionSyntax>();
        int expressionIndex = 0;
        if (!syntax.HasErrors)
        {
            // A valid message's tokens: its expressions in order, and the end of each quoted pattern (a variant's or the
            // body's) after the expressions it holds.
            int variant = 0;
            int PatternEnd() => variant < syntax.Variants.Count ? syntax.Variants[variant].PatternSpan.To - 2 : syntax.Body is { } body ? body.To - 2 : int.MaxValue;
            foreach (var expression in syntax.Expressions)
            {
                while (expression.Span.From > PatternEnd()) { Finish(); if (variant < syntax.Variants.Count) variant++; else break; }
                if (expression.MarkupKind == Mf2MarkupKind.Open) stack.Push(expression);
                else if (expression.MarkupKind == Mf2MarkupKind.Close)
                {
                    if (stack.Count == 0 || stack.Peek().MarkupName != expression.MarkupName)
                        Error("The inline renderer requires balanced, non-overlapping markup.", expression.Location);
                    else stack.Pop();
                }
            }
            Finish(); return Array.AsReadOnly(diagnostics.ToSortedArray());
        }
        foreach (var token in syntax.Tokens)
        {
            if (token.Kind == Mf2SyntaxTokenKind.PatternEnd) Finish();
            if (token.Kind != Mf2SyntaxTokenKind.ExpressionStart || expressionIndex >= syntax.Expressions.Count) continue;
            var expression = syntax.Expressions[expressionIndex++];
            if (expression.MarkupKind == Mf2MarkupKind.Open) stack.Push(expression);
            else if (expression.MarkupKind == Mf2MarkupKind.Close)
            {
                if (stack.Count == 0 || stack.Peek().MarkupName != expression.MarkupName)
                    Error("The inline renderer requires balanced, non-overlapping markup.", expression.Location);
                else stack.Pop();
            }
        }
        Finish(); return Array.AsReadOnly(diagnostics.ToSortedArray());
        void Finish() { while (stack.TryPop(out var opening)) Error("The inline renderer requires a closing tag for '" + opening.MarkupName + "'.", opening.Location); }
        void Error(string message, TextSourceLocation location) => diagnostics.Add("RAXTR0061", TranslationDiagnosticSeverity.Error, message, location);
    }

    private sealed class Reader
    {
        private readonly TranslationSource _source;
        private readonly TranslationCompilerOptions _options;
        private readonly CancellationToken _cancellation;
        private readonly DiagnosticBag _diagnostics = new();
        private readonly List<Mf2SyntaxToken>? _tokens;
        private readonly List<Mf2ExpressionSyntax> _expressions = new();
        private readonly List<Mf2DeclarationSyntax> _declarations = new();
        private readonly List<Mf2VariantSyntax> _variants = new();
        // The first character of each line, made by the first location (most messages need none).
        private List<int>? _lineStarts;
        private Mf2Span? _body;
        private Mf2MatchSyntax? _match;
        private string _text = "";
        // The UTF-8 offset of every UTF-16 index, made by the first location of a text that is not ASCII (whose offsets
        // are the indexes).
        private int[]? _bytes;
        private bool _ascii = true;
        private int _at;
        private readonly string? _given;
        // The catalog format the source's name tells (TranslationCatalogFormats): a .ramf2 source spells the Translations namespace rax:.
        private readonly TranslationCatalogFormat _format;
        internal Reader(TranslationSource source, TranslationCompilerOptions options, CancellationToken cancellation, string? text = null, bool tokens = true)
        { _source = source; _options = options; _cancellation = cancellation; _given = text; _tokens = tokens ? new() : null; _format = TranslationCatalogFormats.OfSource(source.Path); }
        internal Mf2SyntaxDocument Read()
        {
            _cancellation.ThrowIfCancellationRequested();
            if (_source.Bytes.Length > _options.MaximumValueBytes) { _diagnostics.Add("RAXTR0022", TranslationDiagnosticSeverity.Error, "MF2 source exceeds the configured byte limit.", _source, new ByteSpan(0, 0)); return Result(); }
            try { _text = _given ?? StrictJsonParser.StrictUtf8.GetString(_source.Bytes); }
            catch (DecoderFallbackException) { _diagnostics.Add("RAXTR0019", TranslationDiagnosticSeverity.Error, "MF2 requires valid UTF-8.", _source, new ByteSpan(0, 0)); return Result(); }
            _ascii = _source.Bytes.Length == _text.Length;
            Space();
            bool complex = Starts(".") || Starts("{{");
            while (Starts(".input") || Starts(".local")) { ReadDeclaration(); Space(); }
            if (Starts(".match")) ReadMatcher();
            else if (Starts("{{")) { int body = _at; ReadPattern(true); _body = Span(body, _at); }
            else if (complex) { Error("A complex message requires a quoted pattern or matcher.", _at, _at); Recover(); }
            else ReadPattern(false);
            if (complex) { Space(); if (_at < _text.Length) { Error("Unexpected content after the complex message.", _at, _at + 1); Recover(); } }
            return Result();
        }
        private void ReadDeclaration()
        {
            int start = _at; bool input = Starts(".input"); _at += 6;
            Token(Mf2SyntaxTokenKind.Text, start); bool separated = Space();
            Mf2OperandSyntax? symbol = null;
            if (!input)
            {
                if (!separated) Error("A local declaration requires whitespace before its variable.", start, _at);
                symbol = Operand();
                if (symbol.Kind != Mf2OperandKind.Variable) Error("A local declaration requires a variable.", start, _at);
                Space(); int equals = _at;
                if (Starts("=")) { _at++; Token(Mf2SyntaxTokenKind.Equals, equals); }
                else Error("A local declaration requires '='.", _at, _at);
                Space();
            }
            if (!Starts("{") || Starts("{{")) { Error("A declaration requires an expression.", _at, _at); Recover(); return; }
            ReadExpression(); var expression = _expressions[^1];
            if (input) symbol = expression.Operand;
            if (symbol?.Kind != Mf2OperandKind.Variable || expression.MarkupKind != Mf2MarkupKind.None)
            { Error("Invalid declaration expression.", start, _at); return; }
            _declarations.Add(new Mf2DeclarationSyntax(input ? "input" : "local", symbol.Value, symbol.Span, expression, Span(start, _at)));
        }
        private void ReadMatcher()
        {
            int start = _at; _at += 6; Token(Mf2SyntaxTokenKind.Text, start);
            var selectors = new List<string>();
            while (true)
            {
                bool separated = Space();
                if (!Starts("$")) { if (!separated) Error("A matcher requires whitespace before its variants.", _at, _at); break; }
                if (!separated) Error("Selectors require whitespace.", _at, _at);
                selectors.Add(Operand().Value);
            }
            if (selectors.Count == 0) Error("A matcher requires variable selectors.", start, _at);
            _match = new Mf2MatchSyntax(Mf2SyntaxDocument.Compact(selectors), Span(start, _at));
            while (_at < _text.Length)
            {
                _cancellation.ThrowIfCancellationRequested(); int variantStart = _at;
                var keys = new List<string>(); var locations = new List<Mf2Span>();
                while (_at < _text.Length && !Starts("{{"))
                {
                    int keyStart = _at;
                    if (Starts("*")) { _at++; Token(Mf2SyntaxTokenKind.Literal, keyStart); }
                    else { var key = Operand(); if (key.Kind == Mf2OperandKind.Variable) Error("Variant keys must be literals.", keyStart, _at); }
                    if (_at == keyStart) { Recover(); break; }
                    keys.Add(_text.Substring(keyStart, _at - keyStart)); locations.Add(Span(keyStart, _at));
                    bool separated = Space();
                    if (!separated && !Starts("{{")) { Error("Variant keys require whitespace.", _at, _at); Recover(); break; }
                }
                if (keys.Count == 0) Error("A variant requires keys.", variantStart, _at);
                if (!Starts("{{")) { Error("A variant requires a quoted pattern.", _at, _at); break; }
                int patternStart = _at; ReadPattern(true);
                _variants.Add(new Mf2VariantSyntax(Mf2SyntaxDocument.Compact(keys), Span(variantStart, _at)) { PatternSpan = Span(patternStart, _at), KeySpans = Mf2SyntaxDocument.Compact(locations) });
                Space();
            }
            if (_variants.Count == 0) Error("A matcher requires variants.", start, _at);
        }
        private void ReadPattern(bool quoted)
        {
            int opening = _at;
            if (quoted) { _at += 2; Token(Mf2SyntaxTokenKind.PatternStart, opening); }
            while (_at < _text.Length)
            {
                _cancellation.ThrowIfCancellationRequested(); int start = _at;
                if (quoted && Starts("}}")) { _at += 2; Token(Mf2SyntaxTokenKind.PatternEnd, start); return; }
                if (Starts("{")) { ReadExpression(); continue; }
                do
                {
                    char ch = _text[_at++];
                    if (ch == '\\')
                    {
                        if (_at >= _text.Length || _text[_at] is not ('\\' or '{' or '}' or '|')) Error("Invalid MF2 escape.", _at - 1, _at);
                        if (_at < _text.Length) _at++;
                    }
                    else if (ch is '\0' or '}') Error("This pattern character must be escaped or removed.", _at - 1, _at);
                } while (_at < _text.Length && !Starts("{") && !(quoted && Starts("}}")));
                Token(Mf2SyntaxTokenKind.Text, start);
            }
            if (quoted) Error("Unterminated quoted pattern.", opening, Math.Min(opening + 2, _text.Length));
        }
        private void Recover() { int start = _at; _at = _text.Length; if (_at > start) Token(Mf2SyntaxTokenKind.Invalid, start); }
        private void ReadExpression()
        {
            int start = _at++; Token(Mf2SyntaxTokenKind.ExpressionStart, start); Space();
            Mf2OperandSyntax? operand = null; string? function = null, markup = null; var kind = Mf2MarkupKind.None;
            var options = new List<Mf2PropertySyntax>(); var attributes = new List<Mf2PropertySyntax>();
            if (_at < _text.Length && _text[_at] is '#' or '/')
            { int mark = _at; kind = _text[_at++] == '#' ? Mf2MarkupKind.Open : Mf2MarkupKind.Close; markup = Name(true); Token(kind == Mf2MarkupKind.Open ? Mf2SyntaxTokenKind.MarkupOpen : Mf2SyntaxTokenKind.MarkupClose, mark, markup); }
            else if (_at < _text.Length && _text[_at] is not (':' or '}' or '@'))
            {
                int operandStart = _at; operand = Operand();
                // A character that cannot start an operand makes the rest of the expression unreadable:
                // report it once and resume after the expression instead of once per character.
                if (_at == operandStart) SkipExpression();
            }
            bool separated = Space();
            if (kind == Mf2MarkupKind.None && _at < _text.Length && _text[_at] == ':') { int from = _at++; function = Name(true); if (operand is not null && !separated) Error("A function requires whitespace after its operand.", from, _at); Token(Mf2SyntaxTokenKind.Function, from, function); separated = false; }
            while (_at < _text.Length && _text[_at] != '}')
            {
                _cancellation.ThrowIfCancellationRequested(); separated = Space() || separated; if (_at == _text.Length || _text[_at] == '}') break;
                int from = _at;
                if (_text[_at] == '/' && kind == Mf2MarkupKind.Open) { _at++; kind = Mf2MarkupKind.Standalone; Token(Mf2SyntaxTokenKind.Standalone, from); Space(); if (_at < _text.Length && _text[_at] != '}') Error("Standalone marker must end the expression.", from, _at); continue; }
                bool attribute = _text[_at] == '@';
                if (!StartsName(attribute ? _at + 1 : _at))
                {
                    // Not an option or attribute: one error, then skip to the closing brace (see the operand above).
                    _at = Math.Max(_at, from + 1); Token(Mf2SyntaxTokenKind.Invalid, from); Error("Expected an option or attribute name.", from, _at);
                    SkipExpression(); continue;
                }
                if (!separated) Error("Options and attributes require whitespace.", from, from);
                separated = false;
                if (attribute) _at++;
                string name = Name(true);
                Token(attribute ? Mf2SyntaxTokenKind.Attribute : Mf2SyntaxTokenKind.Name, from, name); separated = Space();
                Mf2OperandSyntax? value = null;
                if (_at < _text.Length && _text[_at] == '=') { int equals = _at++; Token(Mf2SyntaxTokenKind.Equals, equals); Space(); value = Operand(); separated = false; if (attribute && value.Kind == Mf2OperandKind.Variable) Error("Attribute values must be literals.", from, _at); }
                else if (!attribute) Error("Options require a value.", from, _at);
                if (!attribute && (attributes.Count != 0 || (kind == Mf2MarkupKind.None && function is null))) Error("Options must follow a function or markup name and precede attributes.", from, _at);
                var target = attribute ? attributes : options;
                if (target.Any(p => p.Name == name)) Error("Duplicate " + (attribute ? "attribute" : "option") + " '" + name + "'.", from, _at);
                target.Add(new Mf2PropertySyntax(name, value, attribute, Span(from, _at)));
            }
            if (_at < _text.Length) { int close = _at++; Token(Mf2SyntaxTokenKind.ExpressionEnd, close); }
            else Error("Unterminated MF2 expression.", start, Math.Min(start + 1, _text.Length));
            if (kind == Mf2MarkupKind.None && operand is null && function is null) Error("An expression requires an operand or function.", start, _at);
            _expressions.Add(new Mf2ExpressionSyntax(operand, function, markup, kind, Mf2SyntaxDocument.Compact(options), Mf2SyntaxDocument.Compact(attributes), Span(start, _at)));
        }
        /// <summary>Skips an unreadable expression body up to, not including, its closing brace.</summary>
        private void SkipExpression()
        {
            int start = _at;
            while (_at < _text.Length && _text[_at] != '}') _at++;
            if (_at > start) Token(Mf2SyntaxTokenKind.Invalid, start);
        }
        private bool StartsName(int at)
        {
            if (at < _text.Length && Bidi(_text[at])) at++;
            return at < _text.Length && NameStart(Rune.GetRuneAt(_text, at).Value);
        }
        private Mf2OperandSyntax Operand()
        {
            int start = _at; bool quoted = _at < _text.Length && _text[_at] == '|';
            Mf2OperandKind kind = Mf2OperandKind.String;
            string text;
            if (quoted)
            {
                var value = new StringBuilder();
                _at++; bool closed = false;
                while (_at < _text.Length)
                {
                    char ch = _text[_at++]; if (ch == '|') { closed = true; break; }
                    if (ch == '\\') { if (_at >= _text.Length || _text[_at] is not ('\\' or '{' or '}' or '|')) Error("Invalid MF2 escape.", _at - 1, _at); if (_at < _text.Length) ch = _text[_at++]; } if (ch == '\0') Error("NULL is not allowed in a literal.", _at - 1, _at); value.Append(ch);
                }
                if (!closed) Error("Unterminated quoted literal.", start, _at);
                text = value.ToString();
            }
            else if (_at < _text.Length && _text[_at] == '$') { _at++; text = Name(); kind = Mf2OperandKind.Variable; }
            else
            {
                int from = _at;
                while (_at < _text.Length && NameChar(Rune.GetRuneAt(_text, _at).Value)) _at += Rune.GetRuneAt(_text, _at).Utf16SequenceLength;
                text = _text.Substring(from, _at - from);
                if (IsNumberLiteral(text)) kind = Mf2OperandKind.Number;
            }
            if (start == _at || (kind == Mf2OperandKind.Variable && text.Length == 0)) Error("Expected a literal or variable operand.", start, _at);
            Token(kind == Mf2OperandKind.Variable ? Mf2SyntaxTokenKind.Variable : Mf2SyntaxTokenKind.Literal, start, text);
            return new Mf2OperandSyntax(kind, text, quoted, Span(start, _at));
        }
        // ^-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?$, the MF2 number-literal production.
        private static bool IsNumberLiteral(string value)
        {
            int at = 0;
            if (at < value.Length && value[at] == '-') at++;
            if (at == value.Length || !char.IsAsciiDigit(value[at])) return false;
            if (value[at++] != '0') while (at < value.Length && char.IsAsciiDigit(value[at])) at++;
            if (at < value.Length && value[at] == '.')
            {
                if (++at == value.Length || !char.IsAsciiDigit(value[at])) return false;
                while (at < value.Length && char.IsAsciiDigit(value[at])) at++;
            }
            if (at < value.Length && value[at] is 'e' or 'E')
            {
                at++;
                if (at < value.Length && value[at] is '+' or '-') at++;
                if (at == value.Length || !char.IsAsciiDigit(value[at])) return false;
                while (at < value.Length && char.IsAsciiDigit(value[at])) at++;
            }
            return at == value.Length;
        }
        private string Name(bool qualified = false)
        {
            int start = _at;
            if (_at < _text.Length && Bidi(_text[_at])) _at++;
            int nameStart = _at;
            if (_at < _text.Length && NameStart(Rune.GetRuneAt(_text, _at).Value)) _at += Rune.GetRuneAt(_text, _at).Utf16SequenceLength;
            else Error("Expected an MF2 name.", start, _at);
            while (_at < _text.Length && NameChar(Rune.GetRuneAt(_text, _at).Value)) _at += Rune.GetRuneAt(_text, _at).Utf16SequenceLength;
            string result = _text.Substring(nameStart, _at - nameStart);
            if (_at < _text.Length && Bidi(_text[_at])) _at++;
            if (qualified && Starts(":")) { _at++; result += ":" + Name(); }
            result = result.Normalize(NormalizationForm.FormC);
            // Function, option and markup names in the namespace of a source's own format read as the current one.
            return qualified ? TranslationCatalogFormats.CanonicalName(result, _format) : result;
        }
        private static bool NameStart(int c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '+' or '_' or >= 0xA1 and <= 0x61B or >= 0x61D and <= 0x167F or >= 0x1681 and <= 0x1FFF or >= 0x200B and <= 0x200D or >= 0x2010 and <= 0x2027 or >= 0x2030 and <= 0x205E or >= 0x2060 and <= 0x2065 or >= 0x206A and <= 0x2FFF or >= 0x3001 and <= 0xD7FF or >= 0xE000 and <= 0xFDCF or >= 0xFDF0 and <= 0xFFFD || (c >= 0x10000 && c <= 0x10FFFD && (c & 0xFFFF) <= 0xFFFD);
        private static bool NameChar(int c) => NameStart(c) || c is >= '0' and <= '9' or '-' or '.';
        private static bool Bidi(char c) => c is '\u061c' or '\u200e' or '\u200f' or >= '\u2066' and <= '\u2069';
        private bool Space()
        {
            int start = _at; bool required = false;
            while (_at < _text.Length && (_text[_at] is ' ' or '\t' or '\r' or '\n' or '\u3000' || Bidi(_text[_at]))) { required |= !Bidi(_text[_at]); _at++; }
            if (_at > start) Token(Mf2SyntaxTokenKind.Whitespace, start);
            return required;
        }
        private bool Starts(string value) => _text.AsSpan(_at).StartsWith(value, StringComparison.Ordinal);
        private void Token(Mf2SyntaxTokenKind kind, int from, string? value = null)
        {
            if (_tokens is null) return;
            string raw = _text.Substring(from, _at - from); _tokens.Add(new Mf2SyntaxToken(kind, raw, value ?? raw, Location(from, _at)));
        }
        private TextSourceLocation Location(int from, int to)
        {
            if (_lineStarts is null)
            {
                _lineStarts = new() { 0 };
                for (int i = 0; i < _text.Length; i++) if (_text[i] == '\n') _lineStarts.Add(i + 1);
            }
            if (!_ascii && _bytes is null)
            {
                _bytes = new int[_text.Length + 1];
                for (int i = 0, b = 0; i < _text.Length;) { Rune rune = Rune.GetRuneAt(_text, i); for (int j = 0; j < rune.Utf16SequenceLength; j++) _bytes[i + j] = b; i += rune.Utf16SequenceLength; b += rune.Utf8SequenceLength; _bytes[i] = b; }
            }
            int line = _lineStarts.BinarySearch(from); if (line < 0) line = ~line - 1;
            int endLine = _lineStarts.BinarySearch(to); if (endLine < 0) endLine = ~endLine - 1;
            int fromByte = _bytes is null ? from : _bytes[from], toByte = _bytes is null ? to : _bytes[to];
            return new TextSourceLocation(_source.Path, fromByte, toByte - fromByte, line + 1, from - _lineStarts[line] + 1, endLine + 1, to - _lineStarts[endLine] + 1);
        }
        // A node's extent, made a location when read (Mf2SourceMap), with the values Location computes.
        private Mf2SourceMap? _map;
        private Mf2Span Span(int from, int to) => new(_map ??= new Mf2SourceMap(_source.Path, _text, _ascii), from, to);
        private void Error(string message, int from, int to) => _diagnostics.Add("RAXTR0066", TranslationDiagnosticSeverity.Error, message, Location(from, to));
        private Mf2SyntaxDocument Result() => new(_source, _tokens, _expressions, _declarations, _variants, _match, _diagnostics.ToSortedArray(), _options, _given, _body);
    }
}
