using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations;

internal sealed class Ramf2ResolvedFormat
{
    private readonly Dictionary<string, TextArgument> _options;
    // dynamicCode: the currency or unit option came from a variable, so it must be in the catalog's declared set.
    internal Ramf2ResolvedFormat(string function, Dictionary<string, TextArgument> options, bool dynamicCode = false)
    {
        Function = function; _options = options; DynamicCode = dynamicCode;
        foreach (var option in options) ValidateOption(function, option.Key, option.Value);
        if (function is "number" or "unit" && (MinimumDigits > MaximumDigits || MaximumDigits > (String("style", "decimal") == "percent" ? 4 : 6)))
            throw new ArgumentException("Number precision must satisfy 0 <= minimum <= maximum <= 6 (decimal) or 4 (percent).", nameof(options));
        if (function == "number" && Compact && String("style", "decimal") == "percent")
            throw new ArgumentException("Compact notation does not apply to percentages.", nameof(options));
        if (function is "currency" or "unit" && !options.ContainsKey(function))
            throw new ArgumentException("':" + function + "' requires the '" + function + "' option.", nameof(options));
    }
    internal string Function { get; }
    internal bool DynamicCode { get; }
    private static readonly System.Buffers.SearchValues<char> UnitCharacters = System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyz0123456789-");
    private bool Compact => String("rax:notation", "standard") == "compact";
    /// <summary>The <c>u:dir</c> option (<c>ltr</c>, <c>rtl</c>, <c>auto</c> or <c>inherit</c>), or null.</summary>
    internal string? Direction => _options.TryGetValue("u:dir", out var value) ? Get<string>(value) : null;
    private int MinimumDigits => Integer("minimumFractionDigits", 0);
    private int MaximumDigits => Integer("maximumFractionDigits", String("style", "decimal") == "percent" ? 4 : 6);
    private string String(string name, string fallback) => _options.TryGetValue(name, out var value) ? Get<string>(value) : fallback;
    private int Integer(string name, int fallback) => _options.TryGetValue(name, out var value) ? checked((int)Get<long>(value)) : fallback;
    private int? Optional(string name) => _options.TryGetValue(name, out var value) ? checked((int)Get<long>(value)) : null;
    internal static void ValidateOption(string function, string name, TextArgument value)
    {
        if (value.Type != Ramf2RuntimeValidation.OptionType(function, name)) throw new ArgumentException("Option has the wrong carrier.", nameof(value));
        if (name is "minimumFractionDigits" or "maximumFractionDigits" or "fractionDigits")
        {
            if (Get<long>(value) is < 0 or > 6) throw new ArgumentException("Fraction digit option is outside 0..6.", nameof(value));
            return;
        }
        string text = Get<string>(value);
        bool valid = (function, name) switch
        {
            (_, "u:dir") => text is "ltr" or "rtl" or "auto" or "inherit",
            ("string" or "rax:boolean", "select") => text == "exact",
            ("integer" or "number", "select") => text is "exact" or "plural" or "ordinal",
            ("integer" or "number" or "currency" or "unit", "useGrouping") => text is "auto" or "always" or "never" or "min2",
            ("number", "style") => text is "decimal" or "percent",
            ("number", "rax:notation") => text is "standard" or "compact",
            ("number", "rax:compactDisplay") => text is "short" or "long",
            // Well-formed here; whether the catalog embeds the currency or unit is checked when formatting.
            ("currency", "currency") => text.Length == 3 && text.AsSpan().IndexOfAnyExceptInRange('A', 'Z') < 0,
            ("currency", "currencyDisplay") => text is "symbol" or "narrowSymbol" or "code" or "name",
            ("currency", "currencySign") => text is "standard" or "accounting",
            ("unit", "unit") => text.Length is > 0 and <= 64 && text.AsSpan().IndexOfAnyExcept(UnitCharacters) < 0,
            ("unit", "unitDisplay") => text is "short" or "long" or "narrow",
            ("date" or "time" or "datetime", "style") => text is "iso" or "short" or "medium" or "long" or "full",
            ("datetime", "timeZone") => Ramf2LocalizedFormats.IsTimeZone(text),
            ("rax:uuid", "style") => text is "d" or "n" or "b" or "p",
            ("rax:relative-time", "unit") => text is "second" or "minute" or "hour" or "day" or "week" or "month" or "year",
            ("rax:relative-time", "numeric") => text is "always" or "auto",
            ("rax:list", "type") => text is "conjunction" or "disjunction" or "unit",
            ("rax:list", "style") => text is "long" or "short" or "narrow",
            _ => false,
        };
        if (!valid) throw new ArgumentException("Invalid option '" + name + "' for '" + function + "'.", nameof(value));
    }
    /// <summary>
    /// Formats in <paramref name="locale"/>, the formatting locale for numbers (the number in relative time included),
    /// percentages, dates and times; lists and relative-time patterns use the plural, list and relative-time data of
    /// <paramref name="contentLocale"/>.
    /// </summary>
    internal string Format(TextArgument value, string locale, string contentLocale, bool isolateItems = false, Ramf2FormatData? formatData = null)
    {
        string style = String("style", "iso");
        switch (Function)
        {
            case "string": return Get<string>(value);
            case "rax:boolean": return Get<bool>(value) ? "true" : "false";
            case "integer": return Ramf2NumberFormats.Integer(Get<long>(value), String("useGrouping", "auto"), locale, formatData);
            case "number":
            {
                // The visible decimal (percent multiplied by 100, rounded halfExpand), then the pinned number formats.
                bool percent = String("style", "decimal") == "percent";
                VisibleDecimal visible = VisibleDecimal.FromNumber(Number(value), percent, MinimumDigits, MaximumDigits);
                string grouping = String("useGrouping", "auto");
                if (Compact)
                    return Ramf2CldrFormats.Compact(Number(value), String("rax:compactDisplay", "short"), grouping, Optional("minimumFractionDigits"), Optional("maximumFractionDigits"), locale, formatData);
                return percent ? Ramf2NumberFormats.Percent(visible, grouping, locale, formatData) : Ramf2NumberFormats.Decimal(visible, grouping, locale, formatData);
            }
            case "currency":
                return Ramf2CldrFormats.Currency(Number(value), String("currency", ""), String("currencyDisplay", "symbol"), String("currencySign", "standard"),
                    String("useGrouping", "auto"), Optional("fractionDigits"), locale, formatData, DynamicCode);
            case "unit":
                return Ramf2CldrFormats.Unit(Number(value), String("unit", ""), String("unitDisplay", "short"), String("useGrouping", "auto"), MinimumDigits, MaximumDigits, locale, formatData, DynamicCode);
            case "date": return style == "iso" ? Get<DateOnly>(value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : Ramf2LocalizedFormats.Date(Get<DateOnly>(value), style, locale, formatData);
            case "time": return style == "iso" ? Get<TimeOnly>(value).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)
                : Ramf2LocalizedFormats.Time(Get<TimeOnly>(value), style, locale, formatData);
            case "datetime":
                // iso is always UTC; the localized styles use the timeZone option, the host's local zone by default.
                return style == "iso" ? Get<DateTimeOffset>(value).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture)
                    : Ramf2LocalizedFormats.DateTime(Get<DateTimeOffset>(value), style, String("timeZone", "local"), locale, formatData);
            case "rax:uuid": return Get<Guid>(value).ToString(String("style", "d"), CultureInfo.InvariantCulture);
            case "rax:list": return TextListFormatter.Format(Get<IReadOnlyList<string>>(value), String("type", "conjunction"), String("style", "long"), contentLocale, isolateItems);
            case "rax:relative-time": return TextRelativeTimeFormatter.Format(Ramf2RuntimeDecimal.Parse(Ramf2RuntimeDecimal.Canonical(Number(value))), String("unit", "day"), String("numeric", "always"), contentLocale, locale, formatData);
            default: throw new TranslationFormatException("Unknown v5 formatter.");
        }
    }
    /// <summary>
    /// The number that plural, ordinal and exact selection compare. <c>:number</c>
    /// selects on its displayed digits; <c>:integer</c> and relative time use
    /// the canonical typed value. The typed value itself is never changed. A compact
    /// <c>:number</c> selects on its compact-rounded value at full scale, with the compact
    /// exponent as <paramref name="exponent"/> (CLDR's <c>e</c>), rounded as it displays in
    /// <paramref name="formattingLocale"/>.
    /// </summary>
    internal VisibleDecimal SelectionOperand(TextArgument value, string formattingLocale, Ramf2FormatData? formatData, out int exponent)
    {
        exponent = 0;
        if (Function == "number" && Compact)
            return Ramf2CldrFormats.CompactOperand(Number(value), String("rax:compactDisplay", "short"), Optional("minimumFractionDigits"), Optional("maximumFractionDigits"), formattingLocale, formatData, out exponent);
        return Function == "number"
            ? VisibleDecimal.FromNumber(Number(value), String("style", "decimal") == "percent", MinimumDigits, MaximumDigits)
            : value.Type == TextArgumentType.Int ? VisibleDecimal.FromInteger(Get<long>(value)) : VisibleDecimal.Canonical(Get<decimal>(value));
    }
    internal static T Get<T>(TextArgument value) => value.TryGetValue(out T? result) ? result! : throw new TranslationFormatException("Argument does not contain its declared carrier.");
    internal static decimal Number(TextArgument value) => value.Type == TextArgumentType.Int ? Get<long>(value) : Get<decimal>(value);
    internal static string Canonical(TextArgument value) => value.Type switch
    {
        TextArgumentType.String => Get<string>(value), TextArgumentType.Int => Get<long>(value).ToString(CultureInfo.InvariantCulture),
        TextArgumentType.Number => Ramf2RuntimeDecimal.Canonical(Get<decimal>(value)), TextArgumentType.Bool => Get<bool>(value) ? "true" : "false",
        TextArgumentType.Date => Get<DateOnly>(value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        TextArgumentType.Time => Get<TimeOnly>(value).ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
        TextArgumentType.DateTime => Get<DateTimeOffset>(value).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", CultureInfo.InvariantCulture),
        TextArgumentType.Guid => Get<Guid>(value).ToString("D", CultureInfo.InvariantCulture),
        // Lists never select or become option values; this only proves the carrier.
        TextArgumentType.List => string.Join(", ", Get<IReadOnlyList<string>>(value)), _ => throw new TranslationFormatException("Invalid v5 carrier."),
    };
}

internal static class Ramf2RuntimeEvaluator
{
    private sealed record Value(TextArgument Carrier, Ramf2ResolvedFormat Format);
    private sealed class Context
    {
        private readonly Dictionary<string, Value> _inputs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Value> _locals = new(StringComparer.Ordinal);
        internal Context(CompiledRamf2Message message, ReadOnlySpan<TextArgument> arguments)
        {
            if (arguments.Length != message.InputArray.Length) throw new TranslationFormatException("V5 caller argument count does not match its input contract.");
            foreach (var argument in arguments)
            {
                CompiledRamf2Input? expected = null;
                foreach (var input in message.InputArray) if (input.Name == argument.Name) { expected = input; break; }
                if (expected is null || expected.Type != argument.Type || _inputs.ContainsKey(expected.Name)) throw new TranslationFormatException("Unknown, duplicate or wrongly typed v5 caller argument.");
                _ = Ramf2ResolvedFormat.Canonical(argument); // Reject default/invalid carriers before declarations run.
                _inputs.Add(expected.Name, new(argument, new(Ramf2RuntimeValidation.DefaultFunction(argument.Type), new(StringComparer.Ordinal))));
            }
            foreach (var declaration in message.DeclarationArray)
            {
                Value value = Expression(declaration.Expression);
                if (declaration.Kind == "input") _inputs[declaration.Name] = value; else _locals.Add(declaration.Name, value);
            }
        }
        internal Value Resolve(CompiledRamf2Value value, TextArgumentType literalType) => value.Kind switch
        {
            "input" => _inputs[value.Value], "local" => _locals[value.Value],
            _ => new(Ramf2RuntimeValidation.Literal(value, literalType), new(Ramf2RuntimeValidation.DefaultFunction(literalType), new(StringComparer.Ordinal))),
        };
        internal Value Expression(CompiledRamf2Expression expression)
        {
            Value underlying = Resolve(expression.Operand, expression.ValueType);
            if (expression.Function is null) return underlying;
            var options = new Dictionary<string, TextArgument>(StringComparer.Ordinal);
            bool dynamicCode = false;
            foreach (var option in expression.OptionArray)
            {
                options.Add(option.Name, Resolve(option.Value, Ramf2RuntimeValidation.OptionType(expression.Function, option.Name)).Carrier);
                dynamicCode |= option.Name == expression.Function && option.Value.Kind is "input" or "local";
            }
            return new(underlying.Carrier, new(expression.Function, options, dynamicCode));
        }
        internal string MarkupOption(CompiledRamf2Option option) => Ramf2ResolvedFormat.Canonical(Resolve(option.Value, option.Value.Kind == "number-literal" ? TextArgumentType.Number : TextArgumentType.String).Carrier);
    }
    /// <summary>
    /// Formats with <paramref name="locale"/> as the content locale unless the message has its own, and with
    /// <paramref name="requestedLocale"/> (by default <paramref name="locale"/>) as the requested locale that numbers and
    /// dates format in when it shares the content locale's language.
    /// </summary>
    internal static string Format(CompiledRamf2Message message, ReadOnlySpan<TextArgument> arguments, string locale, int maximum, string? requestedLocale = null,
        bool? bidiIsolation = false)
    {
        if (message.HasMarkup) throw new TranslationFormatException("Structured localized content must be requested through FormatContent.");
        LocalizedTextContent content = FormatContent(message, arguments, locale, maximum, requestedLocale, bidiIsolation);
        var builder = new StringBuilder();
        foreach (var node in content.Nodes.Span) builder.Append(node.Value);
        return builder.ToString();
    }
    /// <remarks>
    /// With <paramref name="bidiIsolation"/> <see langword="true"/>, every placeholder is isolated with MF2's default bidi
    /// strategy; with <see langword="false"/>, only placeholders with an explicit <c>u:dir</c> of <c>ltr</c>, <c>rtl</c> or
    /// <c>auto</c> are. <see langword="null"/> (the catalog's <c>default</c>) decides per call: on when the requested locale,
    /// the snapshot's locale (<paramref name="locale"/>) or the message's content locale is written right to left.
    /// </remarks>
    internal static LocalizedTextContent FormatContent(CompiledRamf2Message message, ReadOnlySpan<TextArgument> arguments, string locale, int maximum, string? requestedLocale = null,
        bool? bidiIsolation = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(locale);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        string requested = requestedLocale ?? locale;
        string snapshotLocale = locale;
        locale = message.ContentLocale ?? locale;
        string formatting = Ramf2LocalizedFormats.FormattingLocale(requested, locale);
        bool isolation = bidiIsolation ?? (Ramf2Bidi.IsRightToLeft(requested) || Ramf2Bidi.IsRightToLeft(snapshotLocale) || Ramf2Bidi.IsRightToLeft(locale));
        bool messageRightToLeft = Ramf2Bidi.IsRightToLeft(locale);
        try
        {
            var context = new Context(message, arguments);
            CompiledRamf2Variant variant = Select(message, context, locale, formatting);
            var nodes = new List<LocalizedTextContentNode>(); int length = 0;
            foreach (var node in variant.NodeArray)
            {
                if (node.Kind == "markup")
                {
                    var options = new CompiledTextMarkupProperty[node.OptionArray.Length];
                    for (int index = 0; index < options.Length; index++)
                    {
                        string value = context.MarkupOption(node.OptionArray[index]);
                        AddLength(value.Length);
                        options[index] = new(node.OptionArray[index].Name, value);
                    }
                    nodes.Add(new(node.MarkupKind == "open" ? LocalizedTextContentNodeKind.ElementStart : node.MarkupKind == "close" ? LocalizedTextContentNodeKind.ElementEnd : LocalizedTextContentNodeKind.ElementStandalone,
                        node.Value, options, node.AnnotationArray));
                }
                else
                {
                    Value? expression = node.Expression is null ? null : context.Expression(node.Expression);
                    string text = expression is null ? node.Value
                        : Ramf2Bidi.Isolate(expression.Format.Format(expression.Carrier, formatting, locale, isolation, message.EffectiveFormatData), expression.Format, messageRightToLeft, formatting, isolation);
                    AddLength(text.Length);
                    nodes.Add(new(LocalizedTextContentNodeKind.Text, text, null, node.Expression?.AnnotationArray));
                }
            }
            return new(nodes, locale, formatting);
            void AddLength(int count)
            { if (count > maximum - length) throw new TranslationFormatException("Formatted text exceeds the configured output limit."); length += count; }
        }
        catch (TranslationFormatException) { throw; }
        catch (ArgumentException exception) { throw new TranslationFormatException("Invalid resolved v5 formatter option or locale.", exception); }
        catch (OverflowException exception) { throw new TranslationFormatException("V5 numeric value cannot be formatted.", exception); }
        catch (FormatException exception) { throw new TranslationFormatException("V5 value cannot be formatted.", exception); }
        catch (TimeZoneNotFoundException exception) { throw new TranslationFormatException(exception.Message, exception); }
        catch (InvalidTimeZoneException exception) { throw new TranslationFormatException("The time zone of a v5 date-time is invalid.", exception); }
    }
    private static CompiledRamf2Variant Select(CompiledRamf2Message message, Context context, string locale, string formatting)
    {
        var values = new TextArgument[message.SelectorArray.Length];
        // Numeric selectors compare exact keys and CLDR categories with the same
        // visible decimal; string and boolean selectors compare the canonical value.
        var canonical = new string[values.Length];
        var categories = new string?[values.Length];
        for (int index = 0; index < values.Length; index++)
        {
            var selector = message.SelectorArray[index]; Value value = context.Resolve(selector.Value, selector.Type); values[index] = value.Carrier;
            if (values[index].Type is not (TextArgumentType.Int or TextArgumentType.Number)) { canonical[index] = Ramf2ResolvedFormat.Canonical(values[index]).Normalize(NormalizationForm.FormC); continue; }
            VisibleDecimal operand = value.Format.SelectionOperand(value.Carrier, formatting, message.EffectiveFormatData, out int exponent);
            canonical[index] = operand.ToCanonicalString();
            if (selector.Function != "exact")
            {
                PluralOperands operands = PluralOperands.FromVisible(operand.Coefficient, operand.Scale, exponent);
                categories[index] = GeneratedLocaleData.SelectPlural(locale, selector.Function == "ordinal", in operands)
                    ?? throw new TranslationFormatException("V5 plural selection is not supported for locale '" + locale + "'.");
            }
        }
        CompiledRamf2Variant? best = null; int[]? bestRanks = null;
        foreach (var variant in message.VariantArray)
        {
            var ranks = new int[values.Length]; bool matches = true;
            for (int index = 0; index < ranks.Length; index++)
            {
                var key = variant.KeyArray[index];
                if (key.Value is null) ranks[index] = 0;
                else if (values[index].Type is TextArgumentType.Int or TextArgumentType.Number)
                    ranks[index] = key.Canonical is not null ? key.Canonical == canonical[index] ? 2 : -1 : key.Value == categories[index] ? 1 : -1;
                else ranks[index] = string.Equals(key.Value.Normalize(NormalizationForm.FormC), canonical[index], StringComparison.Ordinal) ? 1 : -1;
                if (ranks[index] < 0) { matches = false; break; }
            }
            if (matches && (bestRanks is null || Compare(ranks, bestRanks) > 0)) { best = variant; bestRanks = ranks; }
        }
        return best ?? throw new TranslationFormatException("V5 selection has no matching variant.");
    }
    private static int Compare(int[] left, int[] right)
    { for (int index = 0; index < left.Length; index++) if (left[index] != right[index]) return left[index].CompareTo(right[index]); return 0; }
}

/// <summary>
/// Unicode MessageFormat 2's default bidi strategy (LDML 48 "Handling Bidirectional Text"): a placeholder whose direction is
/// left to right stays bare in a left-to-right message unless its <c>u:dir</c> asks for isolation, and is otherwise wrapped
/// in LRI…PDI; a right-to-left one in RLI…PDI; one of unknown direction in FSI…PDI. The ESM runtime implements the same.
/// </summary>
internal static class Ramf2Bidi
{
    internal const char LeftToRightIsolate = '\u2066', RightToLeftIsolate = '\u2067', FirstStrongIsolate = '\u2068', PopDirectionalIsolate = '\u2069';
    private enum Direction { Unknown, LeftToRight, RightToLeft }
    // Locale directions by tag. The tags are the catalog's, the requested ones and their formatting locales, so the cache
    // stays small; it stops growing at its limit, as the ESM runtime's does.
    private static readonly ConcurrentDictionary<string, bool> Directions = new(StringComparer.Ordinal);
    private const int DirectionCacheLimit = 256;

    /// <summary>Whether a locale tag is written right to left; an empty or invalid tag is not. Cached per tag.</summary>
    internal static bool IsRightToLeft(string? locale)
    {
        if (string.IsNullOrEmpty(locale)) return false;
        if (Directions.TryGetValue(locale, out bool cached)) return cached;
        bool value;
        try { value = LocaleTag.TryCanonicalize(locale, out string canonical) && CldrLocales.IsRightToLeft(canonical); }
        catch (ArgumentException) { value = false; }
        if (Directions.Count < DirectionCacheLimit) Directions.TryAdd(locale, value);
        return value;
    }

    /// <param name="text">The formatted placeholder.</param>
    /// <param name="format">Its resolved format, with its function and <c>u:dir</c> option.</param>
    /// <param name="messageRightToLeft">Whether the message's content locale, which gives the message's direction, is right to left.</param>
    /// <param name="formattingLocale">The locale numbers and dates format in.</param>
    /// <param name="isolation">Whether this format isolates placeholders: without it only an explicit <c>u:dir</c> isolates.</param>
    internal static string Isolate(string text, Ramf2ResolvedFormat format, bool messageRightToLeft, string formattingLocale, bool isolation)
    {
        string? option = format.Direction;
        if (!isolation && option is null or "inherit") return text;
        Direction direction = option switch
        {
            "ltr" => Direction.LeftToRight,
            "rtl" => Direction.RightToLeft,
            "auto" => Direction.Unknown,
            "inherit" => messageRightToLeft ? Direction.RightToLeft : Direction.LeftToRight,
            _ => Of(format.Function, messageRightToLeft, formattingLocale),
        };
        bool explicitIsolation = option is "ltr" or "rtl" or "auto";
        return direction switch
        {
            Direction.LeftToRight when !messageRightToLeft && !explicitIsolation => text,
            Direction.LeftToRight => LeftToRightIsolate + text + PopDirectionalIsolate,
            Direction.RightToLeft => RightToLeftIsolate + text + PopDirectionalIsolate,
            _ => FirstStrongIsolate + text + PopDirectionalIsolate,
        };
    }

    /// <summary>Wraps a list item in FSI…PDI: the list's separators have the content locale's direction, its items none.</summary>
    internal static string IsolateItem(string item) => FirstStrongIsolate + item + PopDirectionalIsolate;

    // The direction a function's output has without u:dir: numbers, dates and times are written in their formatting locale;
    // relative times and lists (whose separators come from CLDR, with each item isolated) in the content locale; UUIDs and
    // booleans are ASCII; text from the caller has no known direction.
    private static Direction Of(string function, bool messageRightToLeft, string formattingLocale) => function switch
    {
        "integer" or "number" or "currency" or "unit" or "date" or "time" or "datetime" => IsRightToLeft(formattingLocale) ? Direction.RightToLeft : Direction.LeftToRight,
        "rax:relative-time" or "rax:list" => messageRightToLeft ? Direction.RightToLeft : Direction.LeftToRight,
        "rax:uuid" or "rax:boolean" => Direction.LeftToRight,
        _ => Direction.Unknown,
    };
}
