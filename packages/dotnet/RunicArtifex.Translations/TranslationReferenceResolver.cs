using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace RunicArtifex.Translations;

/// <summary>How a <see cref="TranslationReference"/> was displayed.</summary>
/// <remarks>The set is closed: a reference is translated, shown in a fallback or failed, and no value will be added.</remarks>
public enum TranslationReferenceOutcome
{
    /// <summary>The message was translated by the receiver's catalog. Message arguments may still have used their fallback text.</summary>
    Translated = 0,
    /// <summary>The message could not be translated and its stored fallback text is shown.</summary>
    Fallback = 1,
    /// <summary>The message could not be translated and has no fallback text.</summary>
    Failed = 2,
}

/// <summary>Why part of a reference could not be translated, or that the catalog changed since it was written.</summary>
/// <param name="Path">
/// <c>$</c> for the reference itself, followed by <c>.name</c> for each message argument on the way to the reference concerned,
/// for example <c>$.step</c>.
/// </param>
/// <param name="Reason">Why the reference, or the argument at <paramref name="Path"/>, could not be translated as written.</param>
public readonly record struct TranslationReferenceDiagnostic(string Path, TranslationReferenceDiagnosticReason Reason);

/// <summary>
/// Why a text reference was not translated as written. The set is open: a later release may add reasons, so treat a value
/// you do not know like <see cref="Unknown"/>. The names match the ESM transport's diagnostic strings
/// (<c>contract-changed</c>, <c>catalog-mismatch</c>, …).
/// </summary>
public enum TranslationReferenceDiagnosticReason
{
    /// <summary>No reason recorded; the value of a default <see cref="TranslationReferenceDiagnostic"/>.</summary>
    Unknown = 0,
    /// <summary><c>contract-changed</c> (informational): the catalog contract differs from the writer's, but the reference was checked key by key.</summary>
    ContractChanged,
    /// <summary><c>catalog-mismatch</c>: the reference names another catalog.</summary>
    CatalogMismatch,
    /// <summary><c>fingerprint-mismatch</c>: a version 1 reference, whose untyped arguments need the writer's exact contract.</summary>
    FingerprintMismatch,
    /// <summary><c>unknown-key</c>: the catalog has no message with the reference's key.</summary>
    UnknownKey,
    /// <summary><c>incompatible-arguments</c>: the arguments do not match the message's inputs.</summary>
    IncompatibleArguments,
    /// <summary><c>structured-content</c>: the message has markup or is a document, which a plain-text reference cannot show.</summary>
    StructuredContent,
    /// <summary><c>format-failed</c>: formatting the message failed.</summary>
    FormatFailed,
}

/// <summary>The kebab-case spelling of <see cref="TranslationReferenceDiagnosticReason"/>, as in the ESM transport.</summary>
internal static class TranslationReferenceDiagnosticReasons
{
    internal static string ToWire(TranslationReferenceDiagnosticReason reason) => reason switch
    {
        TranslationReferenceDiagnosticReason.ContractChanged => "contract-changed",
        TranslationReferenceDiagnosticReason.CatalogMismatch => "catalog-mismatch",
        TranslationReferenceDiagnosticReason.FingerprintMismatch => "fingerprint-mismatch",
        TranslationReferenceDiagnosticReason.UnknownKey => "unknown-key",
        TranslationReferenceDiagnosticReason.IncompatibleArguments => "incompatible-arguments",
        TranslationReferenceDiagnosticReason.StructuredContent => "structured-content",
        TranslationReferenceDiagnosticReason.FormatFailed => "format-failed",
        _ => "unknown",
    };
}

/// <summary>The text shown for a reference and how it was obtained.</summary>
public sealed class TranslationReferenceResolution
{
    internal TranslationReferenceResolution(TranslationReferenceOutcome outcome, string? text, List<TranslationReferenceDiagnostic> diagnostics)
    {
        Outcome = outcome;
        Text = text;
        Diagnostics = new ReadOnlyCollection<TranslationReferenceDiagnostic>(diagnostics);
    }

    /// <summary>Whether the text is a translation, the stored fallback, or missing.</summary>
    public TranslationReferenceOutcome Outcome { get; }
    /// <summary>The plain text to show; <see langword="null"/> when <see cref="Outcome"/> is <see cref="TranslationReferenceOutcome.Failed"/>.</summary>
    public string? Text { get; }
    /// <summary>The reasons for every fallback, in evaluation order: arguments are visited in ordinal name order.</summary>
    public IReadOnlyList<TranslationReferenceDiagnostic> Diagnostics { get; }
}

/// <summary>Displays stored or transported references with the receiver's current catalog.</summary>
/// <remarks>
/// <para>
/// The policy, shared with the generated ESM <c>resolveTextReference</c>: a reference of another catalog is not translated. A
/// version 2 reference whose writer used a different contract fingerprint is still translated when its key exists and every
/// argument has exactly the name and type of the key's current inputs; a message argument fills a string input. Otherwise the
/// reference shows its own fallback text. A message argument that cannot be translated uses its fallback text; without one, the
/// message containing it cannot be translated either. A version 1 reference carries no argument types, so it is translated only
/// with the writer's exact contract fingerprint.
/// </para>
/// <para>
/// Resolution produces plain text. A message that formats to markup or document content in the snapshot's locale is not
/// translated (<c>structured-content</c>), and a key without a message in that locale is <c>unknown-key</c>, whatever the
/// snapshot's <see cref="MissingTranslationPolicy"/> would format. Resolution never throws for a catalog change; it reports
/// diagnostics instead.
/// </para>
/// <para>
/// The text contains stored fallback text and argument values verbatim. Render it as text, never as HTML. Read stored JSON
/// with <see cref="TranslationReference.Parse(string)"/>, which checks its size before parsing it.
/// </para>
/// </remarks>
public static class TranslationReferenceResolver
{
    /// <summary>Resolves <paramref name="reference"/> to plain text in the locale of <paramref name="snapshot"/>.</summary>
    /// <param name="snapshot">The receiver's snapshot, which must support <see cref="ITranslationSnapshot.TryGetKey"/>.</param>
    /// <param name="contractFingerprint">The receiver's generated contract fingerprint, for example <c>AppTextCatalog.ContractFingerprint</c>.</param>
    /// <param name="reference">The stored or received reference.</param>
    public static TranslationReferenceResolution Resolve(ITranslationSnapshot snapshot, string contractFingerprint, TranslationReference reference)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(contractFingerprint);
        ArgumentNullException.ThrowIfNull(reference);
        var diagnostics = new List<TranslationReferenceDiagnostic>();
        if (!string.Equals(reference.Catalog, snapshot.Catalog, StringComparison.Ordinal))
        {
            diagnostics.Add(new("$", TranslationReferenceDiagnosticReason.CatalogMismatch));
            return Fallback(reference, diagnostics);
        }
        if (!string.Equals(reference.ContractFingerprint, contractFingerprint, StringComparison.Ordinal))
        {
            if (reference.Version == 1)
            {
                diagnostics.Add(new("$", TranslationReferenceDiagnosticReason.FingerprintMismatch));
                return Fallback(reference, diagnostics);
            }
            diagnostics.Add(new("$", TranslationReferenceDiagnosticReason.ContractChanged));
        }
        string? text = Translate(snapshot, reference, "$", diagnostics);
        return text is null ? Fallback(reference, diagnostics) : new(TranslationReferenceOutcome.Translated, text, diagnostics);
    }

    // A reference of a catalog the receiver does not have: its fallback text, with a catalog-mismatch diagnostic.
    internal static TranslationReferenceResolution CatalogMismatch(TranslationReference reference) =>
        Fallback(reference, [new("$", TranslationReferenceDiagnosticReason.CatalogMismatch)]);

    private static TranslationReferenceResolution Fallback(TranslationReference reference, List<TranslationReferenceDiagnostic> diagnostics) =>
        reference.FallbackText is { } fallback
            ? new(TranslationReferenceOutcome.Fallback, fallback, diagnostics)
            : new(TranslationReferenceOutcome.Failed, null, diagnostics);

    private static string? Translate(ITranslationSnapshot snapshot, TranslationReference reference, string path, List<TranslationReferenceDiagnostic> diagnostics)
    {
        // Keys are matched exactly, as the generated ESM transport contract does: no dotted aliases and no locale extras.
        if (!snapshot.TryGetKey(reference.Key, out TranslationKey key) || key.Id == CompiledTranslationCatalog.DynamicKeyId ||
            !string.Equals(key.Name, reference.Key, StringComparison.Ordinal) ||
            !snapshot.TryGetPlaceholders(key, out ReadOnlyMemory<TranslationPlaceholderDescriptor> placeholders) ||
            // A key without a message in this locale is missing, whatever the snapshot's missing-key policy would format.
            !snapshot.TryGet(key, out _))
        {
            diagnostics.Add(new(path, TranslationReferenceDiagnosticReason.UnknownKey));
            return null;
        }

        ReadOnlySpan<TranslationPlaceholderDescriptor> inputs = placeholders.Span;
        bool compatible = inputs.Length == reference.Arguments.Count;
        for (int index = 0; compatible && index < inputs.Length; index++)
            compatible = reference.Arguments.TryGetValue(inputs[index].Name, out TranslationReferenceArgument argument) &&
                Compatible(reference.Version, inputs[index], argument);
        if (!compatible)
        {
            diagnostics.Add(new(path, TranslationReferenceDiagnosticReason.IncompatibleArguments));
            return null;
        }

        var order = new TranslationPlaceholderDescriptor[inputs.Length];
        inputs.CopyTo(order);
        Array.Sort(order, static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        var arguments = new TextArgument[order.Length];
        for (int index = 0; index < order.Length; index++)
        {
            TranslationPlaceholderDescriptor input = order[index];
            TranslationReferenceArgument argument = reference.Arguments[input.Name];
            if (argument.Message is { } message)
            {
                string? text = Translate(snapshot, message, path + "." + input.Name, diagnostics) ?? message.FallbackText;
                if (text is null) return null;
                arguments[index] = TextArgument.CreateRamf2(input.Name, new TextArgument("_", text));
            }
            else arguments[index] = TextArgument.CreateRamf2(input.Name, Carrier(reference.Version, input, argument));
        }

        try
        {
            return snapshot.Format(key, arguments);
        }
        catch (TranslationFormatException)
        {
            // A message whose locale variant contains markup formats only as content; plain content is still text.
        }
        catch (Exception exception) when (exception is TranslationNotFoundException or ArgumentException or FormatException or NotSupportedException)
        {
            diagnostics.Add(new(path, TranslationReferenceDiagnosticReason.FormatFailed));
            return null;
        }

        LocalizedTextContent content;
        try { content = snapshot.FormatContent(key, arguments); }
        catch (Exception exception) when (exception is TranslationFormatException or TranslationNotFoundException or ArgumentException or FormatException or NotSupportedException)
        {
            diagnostics.Add(new(path, TranslationReferenceDiagnosticReason.FormatFailed));
            return null;
        }
        var builder = new StringBuilder();
        foreach (LocalizedTextContentNode node in content.Nodes.Span)
        {
            if (node.Kind != LocalizedTextContentNodeKind.Text)
            {
                diagnostics.Add(new(path, TranslationReferenceDiagnosticReason.StructuredContent));
                return null;
            }
            builder.Append(node.Value);
        }
        return builder.ToString();
    }

    private static bool Compatible(int version, TranslationPlaceholderDescriptor input, TranslationReferenceArgument argument)
    {
        if (version != 1) return argument.Type == input.Type && (argument.Message is null || input.Type == TextArgumentType.String);
        // Version 1 carries strings and booleans only; the receiver's type decides how a string is read, as decodeTextReference reads it.
        if (input.Type is TextArgumentType.Bool or TextArgumentType.List) return argument.Type == input.Type;
        return argument.Type == TextArgumentType.String && TranslationReferenceWire.TryDecodeVersion1(input.Type, input.Format, argument.Value, out _);
    }

    private static TextArgument Carrier(int version, TranslationPlaceholderDescriptor input, TranslationReferenceArgument argument)
    {
        string value = argument.Value;
        if (version == 1 && input.Type != TextArgumentType.Bool)
        {
            if (!TranslationReferenceWire.TryDecodeVersion1(input.Type, input.Format, value, out TextArgument decoded))
                throw new InvalidOperationException("A checked version 1 argument did not decode.");
            return decoded;
        }
        CultureInfo invariant = CultureInfo.InvariantCulture;
        return input.Type switch
        {
            TextArgumentType.String => new TextArgument("_", value),
            TextArgumentType.Int => new TextArgument("_", long.Parse(value, NumberStyles.AllowLeadingSign, invariant), input.Format),
            // Trailing zeros are dropped, as the ESM decimal carrier drops them.
            TextArgumentType.Number => new TextArgument("_", TranslationReferenceWire.Normalize(
                decimal.Parse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, invariant)), input.Format),
            TextArgumentType.Bool => new TextArgument("_", value == "true", input.Format),
            TextArgumentType.Date => new TextArgument("_", DateOnly.ParseExact(value, "yyyy-MM-dd", invariant), input.Format),
            TextArgumentType.Time => new TextArgument("_", TimeOnly.ParseExact(value, "HH:mm:ss", invariant), input.Format),
            TextArgumentType.DateTime => new TextArgument("_", DateTimeOffset.ParseExact(value, "yyyy-MM-dd'T'HH:mm:ss'Z'", invariant,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), input.Format),
            TextArgumentType.Guid => new TextArgument("_", Guid.ParseExact(value, "D"), input.Format),
            TextArgumentType.List => new TextArgument("_", argument.Items!),
            _ => throw new ArgumentOutOfRangeException(nameof(input)),
        };
    }
}
