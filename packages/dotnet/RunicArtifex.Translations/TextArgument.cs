using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace RunicArtifex.Translations;

/// <summary>Primitive types accepted by the portable message formatter.</summary>
/// <remarks>
/// The formatter accepts only these types. The set is open: a later minor release may add types, so keep a default case
/// when you switch on it.
/// </remarks>
public enum TextArgumentType
{
    /// <summary>Plain text.</summary>
    String,
    /// <summary>A signed 64-bit integer.</summary>
    Int,
    /// <summary>A decimal number.</summary>
    Number,
    /// <summary>A Boolean value.</summary>
    Bool,
    /// <summary>A calendar date.</summary>
    Date,
    /// <summary>A time of day.</summary>
    Time,
    /// <summary>An offset-aware instant.</summary>
    DateTime,
    /// <summary>A globally unique identifier.</summary>
    Guid,
    /// <summary>An ordered list of strings, joined with the locale's CLDR list patterns.</summary>
    List,
}

/// <summary>Portable formatting choices for text arguments.</summary>
/// <remarks>
/// The formatter accepts only these choices. The set is open: a later minor release may add formats, so keep a default case
/// when you switch on it.
/// </remarks>
public enum TextArgumentFormat
{
    /// <summary>No explicit format.</summary>
    None,
    /// <summary>Ungrouped numeric text.</summary>
    Plain,
    /// <summary>Grouped numeric text.</summary>
    Grouped,
    /// <summary>Fixed-point with zero fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed0,
    /// <summary>Fixed-point with one fractional digit.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed1,
    /// <summary>Fixed-point with two fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed2,
    /// <summary>Fixed-point with three fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed3,
    /// <summary>Fixed-point with four fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed4,
    /// <summary>Fixed-point with five fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed5,
    /// <summary>Fixed-point with six fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Fixed6,
    /// <summary>Percent with zero fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Percent0,
    /// <summary>Percent with one fractional digit.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Percent1,
    /// <summary>Percent with two fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Percent2,
    /// <summary>Percent with three fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Percent3,
    /// <summary>Percent with four fractional digits.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    Percent4,
    /// <summary>Lowercase Boolean text.</summary>
    Lower,
    /// <summary>ISO representation.</summary>
    Iso,
    /// <summary>Short locale-sensitive representation.</summary>
    Short,
    /// <summary>Medium locale-sensitive representation.</summary>
    Medium,
    /// <summary>Long locale-sensitive representation.</summary>
    Long,
    /// <summary>Hyphenated GUID representation.</summary>
    D,
    /// <summary>Compact GUID representation.</summary>
    N,
}

/// <summary>A named, typed primitive argument for a compiled resource pattern.</summary>
public readonly struct TextArgument
{
    private readonly object _value;

    /// <summary>Creates a string argument.</summary>
    public TextArgument(string name, string value)
        : this(name, TextArgumentType.String, TextArgumentFormat.None, value ?? throw new ArgumentNullException(nameof(value)))
    {
    }

    /// <summary>Creates an integer argument.</summary>
    public TextArgument(string name, long value, TextArgumentFormat format = TextArgumentFormat.Plain)
        : this(name, TextArgumentType.Int, format, value)
    {
    }

    /// <summary>Creates a number argument.</summary>
    public TextArgument(string name, decimal value, TextArgumentFormat format = TextArgumentFormat.Plain)
        : this(name, TextArgumentType.Number, format, value)
    {
    }

    /// <summary>Creates a Boolean argument.</summary>
    public TextArgument(string name, bool value, TextArgumentFormat format = TextArgumentFormat.Lower)
        : this(name, TextArgumentType.Bool, format, value)
    {
    }

    /// <summary>Creates a date argument.</summary>
    public TextArgument(string name, DateOnly value, TextArgumentFormat format = TextArgumentFormat.Medium)
        : this(name, TextArgumentType.Date, format, value)
    {
    }

    /// <summary>Creates a time argument.</summary>
    public TextArgument(string name, TimeOnly value, TextArgumentFormat format = TextArgumentFormat.Short)
        : this(name, TextArgumentType.Time, format, value)
    {
    }

    /// <summary>Creates a date-time argument.</summary>
    public TextArgument(string name, DateTimeOffset value, TextArgumentFormat format = TextArgumentFormat.Medium)
        : this(name, TextArgumentType.DateTime, format, value)
    {
    }

    /// <summary>Creates a GUID argument.</summary>
    public TextArgument(string name, Guid value, TextArgumentFormat format = TextArgumentFormat.D)
        : this(name, TextArgumentType.Guid, format, value)
    {
    }

    /// <summary>Creates a list argument from a snapshot of <paramref name="value"/>.</summary>
    /// <remarks>Later changes to the caller's collection do not affect the argument. Items cannot be null.</remarks>
    public TextArgument(string name, IReadOnlyList<string> value)
        : this(name, TextArgumentType.List, TextArgumentFormat.None, Snapshot(value))
    {
    }

    /// <summary>Copies a closed carrier under an NFC RAMF2 identity, independently of legacy ASCII placeholder names.</summary>
    internal static TextArgument CreateRamf2(string name, TextArgument value)
    {
        Ramf2RuntimeValidation.Name(name);
        _ = Ramf2ResolvedFormat.Canonical(value);
        return new TextArgument(name, value);
    }

    private TextArgument(string name, TextArgument value)
    { Name = name; Type = value.Type; Format = value.Format; _value = value._value; }

    private TextArgument(string name, TextArgumentType type, TextArgumentFormat format, object value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!IsPlaceholderName(name))
        {
            throw new ArgumentException("Placeholder names must match [A-Za-z_][A-Za-z0-9_]*.", nameof(name));
        }

        if (!IsAllowedFormat(type, format))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "The format is not valid for this argument type.");
        }

        Name = name;
        Type = type;
        Format = format;
        _value = value;
    }

    /// <summary>The declared placeholder name.</summary>
    public string Name { get; }

    /// <summary>The closed primitive type.</summary>
    public TextArgumentType Type { get; }

    /// <summary>The portable formatting choice.</summary>
    public TextArgumentFormat Format { get; }

    /// <summary>Attempts to read the closed value as <typeparamref name="T"/>.</summary>
    public bool TryGetValue<T>([MaybeNullWhen(false)] out T value)
    {
        if (_value is T typed)
        {
            value = typed;
            return true;
        }

        value = default;
        return false;
    }

    private static System.Collections.ObjectModel.ReadOnlyCollection<string> Snapshot(IReadOnlyList<string> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var items = new string[value.Count];
        for (int index = 0; index < items.Length; index++)
            items[index] = value[index] ?? throw new ArgumentException("List items cannot be null.", nameof(value));
        return Array.AsReadOnly(items);
    }

    private static bool IsPlaceholderName(string name)
    {
        if (!IsAsciiLetter(name[0]) && name[0] != '_')
        {
            return false;
        }

        for (int i = 1; i < name.Length; i++)
        {
            char character = name[i];
            if (!IsAsciiLetter(character) && (character < '0' || character > '9') && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiLetter(char character) =>
        (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z');

    private static bool IsAllowedFormat(TextArgumentType type, TextArgumentFormat format) => type switch
    {
        TextArgumentType.String => format == TextArgumentFormat.None,
        TextArgumentType.Int => format is TextArgumentFormat.Plain or TextArgumentFormat.Grouped,
        TextArgumentType.Number => format is >= TextArgumentFormat.Plain and <= TextArgumentFormat.Percent4,
        TextArgumentType.Bool => format == TextArgumentFormat.Lower,
        TextArgumentType.Date => format is TextArgumentFormat.Iso or TextArgumentFormat.Short or TextArgumentFormat.Medium or TextArgumentFormat.Long,
        TextArgumentType.Time => format is TextArgumentFormat.Iso or TextArgumentFormat.Short or TextArgumentFormat.Medium,
        TextArgumentType.DateTime => format is TextArgumentFormat.Iso or TextArgumentFormat.Short or TextArgumentFormat.Medium or TextArgumentFormat.Long,
        TextArgumentType.Guid => format is TextArgumentFormat.D or TextArgumentFormat.N,
        TextArgumentType.List => format == TextArgumentFormat.None,
        _ => false,
    };
}
