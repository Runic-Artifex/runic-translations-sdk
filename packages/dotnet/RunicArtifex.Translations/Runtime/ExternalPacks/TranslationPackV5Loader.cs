using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations;

// This parser is intentionally independent of the v2/v4 carrier. Accepting a
// v5 envelope never implies that an older reader can safely approximate it.
internal static class TranslationPackV5Loader
{
    internal static VerifiedExternalTranslationPack Parse(ReadOnlyMemory<byte> content,
        TranslationPackContract contract, TranslationPackLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            if (!WithinMaximumDepth(content.Span, limits.MaximumDepth))
                throw Limit("The external pack exceeds the configured depth limit.");
            // A pack of a release from before the Runic Artifex rename is read in the current spelling (D096.10).
            content = TranslationPackFormerSpelling.ToCurrent(content, limits.MaximumDepth);
            using JsonDocument document = JsonDocument.Parse(content, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = limits.MaximumDepth,
            });
            Dictionary<string, JsonElement> root = ArtifactMembers(document.RootElement);
            if (Integer(root["artifactVersion"]) != 5)
                throw Error("The external pack artifact version is unsupported.", TranslationPackFailureReason.ArtifactVersionMismatch);
            if (Integer(root["messageGrammarVersion"]) != 5 || contract.MessageGrammarVersion != 5)
                throw Error("The external pack message grammar version is unsupported.", TranslationPackFailureReason.MessageGrammarVersionMismatch);
            if (String(root["profile"]) != contract.Profile || contract.Profile != "ramf2-execution-v2")
                throw Error("The external pack execution profile is unsupported.", TranslationPackFailureReason.MessageGrammarVersionMismatch);
            // Check the markup contract version before the catalog, fingerprint and raw contract
            // comparisons: a pack from another compiler release also has another fingerprint,
            // and its actionable reason is a rebuild, not a generic contract mismatch.
            if (root["markupContract"].ValueKind != JsonValueKind.Object ||
                !root["markupContract"].TryGetProperty("version", out JsonElement markupVersion) ||
                markupVersion.ValueKind != JsonValueKind.Number || !markupVersion.TryGetInt32(out int markupVersionNumber) ||
                markupVersionNumber is not (Ramf2MarkupContract.Version or Ramf2MarkupContract.CompactVersion))
                throw Error("The external pack was built for another Runic Artifex markup contract and must be rebuilt with the current compiler.", TranslationPackFailureReason.MarkupContractVersionMismatch);
            string catalog = String(root["catalog"]), locale = String(root["locale"]), fingerprint = String(root["contractFingerprint"]);
            if (!TranslationPackValidation.IsCatalog(catalog)) throw Error("The external pack catalog identifier is invalid.");
            if (!TranslationPackValidation.IsCanonicalLocale(locale)) throw Error("The external pack locale is not canonical.");
            if (!TranslationPackValidation.IsFingerprint(fingerprint)) throw Error("The external pack fingerprint is invalid.");
            if (!string.Equals(catalog, contract.Catalog, StringComparison.Ordinal)) throw Error("The external pack catalog does not match the generated contract.", TranslationPackFailureReason.CatalogMismatch);
            if (!string.Equals(locale, contract.Locale, StringComparison.Ordinal)) throw Error("The external pack locale does not match the generated contract.", TranslationPackFailureReason.LocaleMismatch);
            // The fingerprint proves compatibility with generated code. Trust in
            // the bytes remains exclusively the caller's integrity policy.
            if (!string.Equals(fingerprint, contract.ContractFingerprint, StringComparison.Ordinal)) throw Error("The external pack fingerprint does not match the generated contract.", TranslationPackFailureReason.ContractFingerprintMismatch);
            // The same contract in version 2 or 3 (D077.16): a release's catalog of markup contract v3 loads the v2 packs
            // written for it, and the other way round.
            if (!Ramf2MarkupContract.SameContract(root["markupContract"].GetRawText(), contract.Ramf2MarkupContract!, contract.Messages.Select(static message => message.Key.Name)))
                throw Error("The RAMF2 markup contract differs from the trusted catalog.", TranslationPackFailureReason.ArgumentContractMismatch);
            // The pack's contract equals the trusted one byte for byte, so a link failure means the
            // trusted contract itself is not a valid markup contract v2, not that the AST is malformed.
            Ramf2MarkupContract markup;
            try { markup = Ramf2MarkupContract.Link(contract.Ramf2MarkupContract!); }
            catch (ArgumentException exception)
            {
                throw Error("The trusted RAMF2 markup contract is not a valid markup contract v2: " + exception.Message, TranslationPackFailureReason.ArgumentContractMismatch);
            }
            if (root["messages"].ValueKind != JsonValueKind.Object) throw Error("The external pack messages value must be an object.");
            Ramf2FormatData? formatData = FormatData(root);
            var messages = new List<VerifiedTranslationPackMessage>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in root["messages"].EnumerateObject())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!keys.Add(property.Name)) throw Error("The external pack contains duplicate message key '" + property.Name + "'.");
                if (messages.Count >= limits.MaximumMessages) throw Limit("The external pack exceeds the configured message limit.");
                if (!TranslationPackValidation.IsResourceKey(property.Name)) throw Error("The external pack contains an invalid message key.");
                if (!contract.TryGetMessage(property.Name, out TranslationPackMessageContract messageContract))
                    throw Error("The external pack contains unknown message key '" + property.Name + "'.", TranslationPackFailureReason.UnknownKey);
                messages.Add(ReadMessage(property.Value, messageContract, limits, markup, locale, formatData));
            }
            messages.Sort(static (left, right) => string.CompareOrdinal(left.Key.Name, right.Key.Name));
            return new VerifiedExternalTranslationPack(catalog, locale, fingerprint, messages.ToArray());
        }
        catch (TranslationPackException) { throw; }
        catch (JsonException exception) { throw Error("The external pack is incomplete, contains invalid UTF-8, or malformed JSON near byte " + exception.BytePositionInLine + "."); }
        catch (DecoderFallbackException) { throw Error("The external pack contains invalid UTF-8 text."); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
        { throw Error("The external pack contains an invalid normalized v5 AST.", TranslationPackFailureReason.MalformedPattern); }
        // Pack data is untrusted: whatever else it makes fail is still a failed pack, so the caller's fallback runs. Only
        // cancellation stays itself.
        catch (Exception exception) when (exception is not OperationCanceledException)
        { throw Error("The external pack could not be read."); }
    }

    // An overlay pack is a locale artifact v5 checked key by key against the library it overlays, not against a whole
    // catalog contract: any contract fingerprint and markup contract is accepted here, and the provider checks each
    // message's inputs, content kind and markup against the library's definition. The envelope, the AST shape and the
    // pack's own consistency (every message's content locale) are checked as for an external pack, and a violation
    // rejects the whole pack.
    internal static OverlayPack ParseOverlay(ReadOnlyMemory<byte> content, string expectedCatalog, string expectedLocale,
        TranslationPackLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            if (!WithinMaximumDepth(content.Span, limits.MaximumDepth))
                throw Limit("The overlay pack exceeds the configured depth limit.");
            // An artifact of a release from before the Runic Artifex rename is read in the current spelling (D096.10).
            content = TranslationPackFormerSpelling.ToCurrent(content, limits.MaximumDepth);
            using JsonDocument document = JsonDocument.Parse(content, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = limits.MaximumDepth,
            });
            Dictionary<string, JsonElement> root = ArtifactMembers(document.RootElement);
            if (Integer(root["artifactVersion"]) != 5)
                throw Error("The overlay pack artifact version is unsupported.", TranslationPackFailureReason.ArtifactVersionMismatch);
            if (Integer(root["messageGrammarVersion"]) != 5)
                throw Error("The overlay pack message grammar version is unsupported.", TranslationPackFailureReason.MessageGrammarVersionMismatch);
            if (String(root["profile"]) != "ramf2-execution-v2")
                throw Error("The overlay pack execution profile is unsupported.", TranslationPackFailureReason.MessageGrammarVersionMismatch);
            if (root["markupContract"].ValueKind != JsonValueKind.Object ||
                !root["markupContract"].TryGetProperty("version", out JsonElement markupVersion) ||
                markupVersion.ValueKind != JsonValueKind.Number || !markupVersion.TryGetInt32(out int markupVersionNumber) ||
                markupVersionNumber is not (Ramf2MarkupContract.Version or Ramf2MarkupContract.CompactVersion))
                throw Error("The overlay pack was built for another Runic Artifex markup contract and must be rebuilt with the current compiler.", TranslationPackFailureReason.MarkupContractVersionMismatch);
            string catalog = String(root["catalog"]), locale = String(root["locale"]), fingerprint = String(root["contractFingerprint"]);
            if (!TranslationPackValidation.IsCatalog(catalog)) throw Error("The overlay pack catalog identifier is invalid.");
            if (!TranslationPackValidation.IsCanonicalLocale(locale)) throw Error("The overlay pack locale is not canonical.");
            if (!TranslationPackValidation.IsFingerprint(fingerprint)) throw Error("The overlay pack fingerprint is invalid.");
            if (!string.Equals(catalog, expectedCatalog, StringComparison.Ordinal)) throw Error("The overlay pack catalog does not match the overlaid catalog.", TranslationPackFailureReason.CatalogMismatch);
            if (!string.Equals(locale, expectedLocale, StringComparison.Ordinal)) throw Error("The overlay pack locale does not match the requested locale.", TranslationPackFailureReason.LocaleMismatch);
            Ramf2MarkupContract markup;
            try { markup = Ramf2MarkupContract.Link(root["markupContract"].GetRawText()); }
            catch (ArgumentException exception)
            {
                throw Error("The overlay pack markup contract is not a valid markup contract v2: " + exception.Message, TranslationPackFailureReason.Malformed);
            }
            if (root["messages"].ValueKind != JsonValueKind.Object) throw Error("The overlay pack messages value must be an object.");
            Ramf2FormatData? formatData = FormatData(root);
            var messages = new List<OverlayPackMessage>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in root["messages"].EnumerateObject())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!keys.Add(property.Name)) throw Error("The overlay pack contains duplicate message key '" + property.Name + "'.");
                if (messages.Count >= limits.MaximumMessages) throw Limit("The overlay pack exceeds the configured message limit.");
                if (!TranslationPackValidation.IsResourceKey(property.Name)) throw Error("The overlay pack contains an invalid message key.");
                Dictionary<string, JsonElement> wrapper = Members(property.Value, ["contentLocale", "ast"]);
                string contentLocale = String(wrapper["contentLocale"]);
                if (!TranslationPackValidation.IsCanonicalLocale(contentLocale) ||
                    !markup.TryGetMessage(property.Name, out Ramf2MarkupContract.Message? linked) ||
                    !linked.ContentLocales.TryGetValue(locale, out string? declared) || declared != contentLocale)
                    throw Error("RAMF2 effective content locale mismatch.", TranslationPackFailureReason.ArgumentContractMismatch);
                CompiledRamf2Message overlayMessage = ReadAst(wrapper["ast"], null, limits, contentLocale);
                overlayMessage.FormatData = formatData;
                messages.Add(new OverlayPackMessage(property.Name, contentLocale, linked.Document, overlayMessage));
            }
            return new OverlayPack(catalog, locale, fingerprint, messages.ToArray());
        }
        catch (TranslationPackException) { throw; }
        catch (JsonException exception) { throw Error("The overlay pack is incomplete, contains invalid UTF-8, or malformed JSON near byte " + exception.BytePositionInLine + "."); }
        catch (DecoderFallbackException) { throw Error("The overlay pack contains invalid UTF-8 text."); }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or KeyNotFoundException)
        { throw Error("The overlay pack contains an invalid normalized v5 AST.", TranslationPackFailureReason.MalformedPattern); }
        // Pack data is untrusted: whatever else it makes fail is still a failed pack, so the caller's fallback runs. Only
        // cancellation stays itself.
        catch (Exception exception) when (exception is not OperationCanceledException)
        { throw Error("The overlay pack could not be read."); }
    }

    // Generated catalogs embed each locale's direct values as [[id, {"contentLocale", "ast"}], ...] and read them when the
    // locale is first used. The data comes from the same compiler as the generated code, so only the shape is checked
    // (Ramf2GeneratedLocaleReader); the catalog checks every message against its definition's inputs.
    internal static CompiledTranslationValue[] ReadGeneratedValues(ReadOnlySpan<byte> content, Ramf2FormatData? formatData = null) => Ramf2GeneratedLocaleReader.Read(content, formatData);

    private static VerifiedTranslationPackMessage ReadMessage(JsonElement value, TranslationPackMessageContract contract,
        TranslationPackLimits limits, Ramf2MarkupContract markup, string locale, Ramf2FormatData? formatData)
    {
        Dictionary<string, JsonElement> wrapper = Members(value, ["contentLocale", "ast"]);
        string contentLocale = String(wrapper["contentLocale"]);
        if (!TranslationPackValidation.IsCanonicalLocale(contentLocale) || contentLocale != markup.Get(contract.Key.Name).ContentLocales[locale])
            throw Error("RAMF2 effective content locale mismatch.", TranslationPackFailureReason.ArgumentContractMismatch);
        CompiledRamf2Message message = ReadAst(wrapper["ast"], contract, limits, contentLocale);
        message.FormatData = formatData;
        try { markup.ValidatePlanV5(contract, message); }
        catch (TranslationFormatException exception) { throw Error(exception.Message, TranslationPackFailureReason.ArgumentContractMismatch); }
        catch (Ramf2DocumentPlanException exception)
        {
            throw Error(exception.Message, exception.Structure ? TranslationPackFailureReason.DocumentStructureMismatch : TranslationPackFailureReason.MalformedPattern);
        }
        return new VerifiedTranslationPackMessage(contract.Key, CompiledTextMessage.FromRamf2(message));
    }

    private static CompiledRamf2Message ReadAst(JsonElement value, TranslationPackMessageContract? contract,
        TranslationPackLimits limits, string contentLocale)
    {
        Dictionary<string, JsonElement> ast = Members(value, ["astVersion", "profile", "inputs", "declarations", "selectors", "variants"]);
        if (Integer(ast["astVersion"]) != 5) throw Error("A message has an unsupported AST version.", TranslationPackFailureReason.ArtifactVersionMismatch);
        if (String(ast["profile"]) != "ramf2-execution-v2") throw Error("A message has an unsupported execution profile.", TranslationPackFailureReason.MessageGrammarVersionMismatch);
        CompiledRamf2Input[] inputs = ReadInputs(ast["inputs"], contract, limits);
        CompiledRamf2Declaration[] declarations = ReadArray(ast["declarations"], 256, ReadDeclaration, "declaration");
        CompiledRamf2Selector[] selectors = ReadArray(ast["selectors"], 16, ReadSelector, "selector");
        if (ast["variants"].ValueKind != JsonValueKind.Array || ast["variants"].GetArrayLength() is < 1 or > 256)
            throw Limit("A message has an invalid or excessive variant list.");
        var variants = new List<CompiledRamf2Variant>();
        foreach (JsonElement item in ast["variants"].EnumerateArray()) variants.Add(ReadVariant(item, limits));
        try { return new CompiledRamf2Message(inputs, declarations, selectors, variants, contentLocale); }
        catch (ArgumentException exception) when (exception.Message.StartsWith("Unbound or forward v5 reference", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Input declaration must annotate its own caller input", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Input declaration function must establish its caller carrier", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Local shadows caller input", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Expression carrier disagrees with its operand", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Dynamic option requires an explicitly declared typed dependency", StringComparison.Ordinal) ||
            exception.Message.StartsWith("Inconsistent v5 selector", StringComparison.Ordinal))
        { throw Error(exception.Message, TranslationPackFailureReason.ArgumentContractMismatch); }
    }

    // Without a contract (generated data), the inputs are read as written and checked by the catalog.
    private static CompiledRamf2Input[] ReadInputs(JsonElement value, TranslationPackMessageContract? contract, TranslationPackLimits limits)
    {
        if (value.ValueKind != JsonValueKind.Array) throw Error("A message input contract must be an array.");
        if (value.GetArrayLength() > limits.MaximumArgumentsPerMessage) throw Limit("A message exceeds the configured argument limit.");
        if (contract is not null && value.GetArrayLength() != contract.Arguments.Count) throw ContractMismatch(contract.Key.Name);
        var result = new CompiledRamf2Input[value.GetArrayLength()];
        int index = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            Dictionary<string, JsonElement> fields = Members(item, ["name", "type"]);
            string name = String(fields["name"]);
            TextArgumentType type = Type(String(fields["type"]));
            if (contract is null)
            {
                if (!TranslationPackValidation.IsRamf2Name(name)) throw Error("A generated message input name is invalid.");
                result[index++] = new CompiledRamf2Input(name, type);
                continue;
            }
            TranslationPackArgumentContract expected = contract.Arguments[index];
            if (name != expected.Name || type != expected.Type || !TranslationPackValidation.IsRamf2Name(name)) throw ContractMismatch(contract.Key.Name);
            result[index++] = new CompiledRamf2Input(name, type);
        }
        return result;
    }

    private static CompiledRamf2Declaration ReadDeclaration(JsonElement value)
    {
        Dictionary<string, JsonElement> fields = Members(value, ["kind", "name", "expression"]);
        return new CompiledRamf2Declaration(String(fields["kind"]), String(fields["name"]), ReadExpression(fields["expression"]));
    }

    private static CompiledRamf2Selector ReadSelector(JsonElement value)
    {
        Dictionary<string, JsonElement> fields = Members(value, ["value", "type", "function"]);
        return new CompiledRamf2Selector(ReadValue(fields["value"]), Type(String(fields["type"])), String(fields["function"]));
    }

    private static CompiledRamf2Variant ReadVariant(JsonElement value, TranslationPackLimits limits)
    {
        Dictionary<string, JsonElement> fields = Members(value, ["keys", "nodes"]);
        CompiledRamf2Key[] keys = ReadArray(fields["keys"], 16, ReadKey, "key");
        if (fields["nodes"].ValueKind != JsonValueKind.Array || fields["nodes"].GetArrayLength() > 4096)
            throw Limit("A message exceeds the normalized node limit.");
        var nodes = new List<CompiledRamf2Node>();
        int depth = 0, textBytes = 0;
        foreach (JsonElement item in fields["nodes"].EnumerateArray())
        {
            CompiledRamf2Node node = ReadNode(item, ref textBytes, limits);
            if (node.Kind == "markup" && node.MarkupKind == "open" && ++depth > 16) throw Limit("A message exceeds the normalized markup depth limit.");
            if (node.Kind == "markup" && node.MarkupKind == "close") depth--;
            nodes.Add(node);
        }
        return new CompiledRamf2Variant(keys, nodes);
    }

    private static CompiledRamf2Key ReadKey(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Error("A selector key is malformed.");
        string kind = value.TryGetProperty("kind", out JsonElement kindValue) ? String(kindValue) : throw Error("A selector key is missing its kind.");
        if (kind == "wildcard") { _ = Members(value, ["kind"]); return new CompiledRamf2Key(); }
        Dictionary<string, JsonElement> fields = MembersSubset(value, new HashSet<string>(["kind", "value", "canonical"], StringComparer.Ordinal), ["kind", "value"]);
        if (kind != "literal") throw Error("A selector key kind is unsupported.");
        return new CompiledRamf2Key(String(fields["value"]), fields.TryGetValue("canonical", out JsonElement canonical) ? String(canonical) : null);
    }

    private static CompiledRamf2Node ReadNode(JsonElement value, ref int textBytes, TranslationPackLimits limits)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("kind", out JsonElement kindValue)) throw Error("A message node is malformed.");
        string kind = String(kindValue);
        if (kind == "text")
        {
            Dictionary<string, JsonElement> fields = Members(value, ["kind", "value"]);
            string text = String(fields["value"]); textBytes += Encoding.UTF8.GetByteCount(text);
            if (textBytes > limits.MaximumPatternBytes) throw Limit("A message exceeds the configured pattern limit.");
            return new CompiledRamf2Node(text);
        }
        if (kind == "expression")
        {
            Dictionary<string, JsonElement> fields = Members(value, ["kind", "expression"]);
            return new CompiledRamf2Node(ReadExpression(fields["expression"]));
        }
        if (kind == "markup")
        {
            Dictionary<string, JsonElement> fields = Members(value, ["kind", "name", "markupKind", "options", "annotations"]);
            return new CompiledRamf2Node(String(fields["name"]), String(fields["markupKind"]),
                ReadArray(fields["options"], 256, ReadOption, "option"), ReadArray(fields["annotations"], 256, ReadAnnotation, "annotation"));
        }
        throw Error("A message node kind is unsupported.");
    }

    private static CompiledRamf2Expression ReadExpression(JsonElement value)
    {
        Dictionary<string, JsonElement> fields = MembersSubset(value,
            new HashSet<string>(["operand", "valueType", "function", "options", "annotations"], StringComparer.Ordinal),
            ["operand", "valueType", "options", "annotations"]);
        return new CompiledRamf2Expression(ReadValue(fields["operand"]), Type(String(fields["valueType"])),
            fields.TryGetValue("function", out JsonElement function) ? String(function) : null,
            ReadArray(fields["options"], 256, ReadOption, "option"), ReadArray(fields["annotations"], 256, ReadAnnotation, "annotation"));
    }

    private static CompiledRamf2Option ReadOption(JsonElement value)
    {
        Dictionary<string, JsonElement> fields = Members(value, ["name", "value"]);
        return new CompiledRamf2Option(String(fields["name"]), ReadValue(fields["value"]));
    }

    private static CompiledRamf2Annotation ReadAnnotation(JsonElement value)
    {
        Dictionary<string, JsonElement> fields = MembersSubset(value,
            new HashSet<string>(["name", "value"], StringComparer.Ordinal), ["name"]);
        return new CompiledRamf2Annotation(String(fields["name"]), fields.TryGetValue("value", out JsonElement item) ? ReadLiteral(item) : null);
    }

    private static CompiledRamf2Value ReadLiteral(JsonElement value)
    {
        CompiledRamf2Value result = ReadValue(value);
        if (result.Kind is "input" or "local") throw Error("An annotation value must be literal.");
        return result;
    }

    private static CompiledRamf2Value ReadValue(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Error("A normalized value is malformed.");
        string kind = value.TryGetProperty("kind", out JsonElement kindValue) ? String(kindValue) : throw Error("A normalized value is missing its kind.");
        bool numeric = kind == "number-literal";
        Dictionary<string, JsonElement> fields = Members(value, numeric ? ["kind", "value", "canonical"] : ["kind", "value"]);
        if (kind is not ("input" or "local" or "string-literal" or "number-literal")) throw Error("A normalized value kind is unsupported.");
        return new CompiledRamf2Value(kind, String(fields["value"]), numeric ? String(fields["canonical"]) : null);
    }

    private static T[] ReadArray<T>(JsonElement value, int maximum, Func<JsonElement, T> read, string name)
    {
        if (value.ValueKind != JsonValueKind.Array) throw Error("A message " + name + " list is invalid.");
        if (value.GetArrayLength() > maximum) throw Limit("A message exceeds the normalized " + name + " limit.");
        var result = new T[value.GetArrayLength()]; int index = 0;
        foreach (JsonElement item in value.EnumerateArray()) result[index++] = read(item);
        return result;
    }

    // A locale artifact v5: formatData, the CLDR currency, unit and compact data of its messages, is present only when
    // they use :currency, :unit or compact notation.
    private static readonly string[] ArtifactRequired = ["artifactVersion", "messageGrammarVersion", "profile", "catalog", "locale", "contractFingerprint", "messages", "markupContract"];
    private static readonly HashSet<string> ArtifactAllowed = new([.. ArtifactRequired, "formatData"], StringComparer.Ordinal);
    private static Dictionary<string, JsonElement> ArtifactMembers(JsonElement value) => MembersSubset(value, ArtifactAllowed, ArtifactRequired);
    private static Ramf2FormatData? FormatData(Dictionary<string, JsonElement> root) =>
        !root.TryGetValue("formatData", out JsonElement value) ? null : value.ValueKind == JsonValueKind.Object ? Ramf2FormatData.Parse(value) : throw Error("The formatData value must be an object.");

    private static Dictionary<string, JsonElement> Members(JsonElement value, string[] expected) =>
        MembersSubset(value, new HashSet<string>(expected, StringComparer.Ordinal), expected);

    private static Dictionary<string, JsonElement> MembersSubset(JsonElement value, HashSet<string> allowed, string[] required)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Error("An external pack object is malformed.");
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (!allowed.Contains(property.Name)) throw Error("The external pack contains unknown property '" + property.Name + "'.", TranslationPackFailureReason.UnknownMember);
            if (!result.TryAdd(property.Name, property.Value)) throw Error("The external pack contains duplicate property '" + property.Name + "'.");
        }
        foreach (string name in required) if (!result.ContainsKey(name)) throw Error("The external pack is missing required property '" + name + "'.");
        return result;
    }

    private static TextArgumentType Type(string value) => value switch
    {
        "string" => TextArgumentType.String, "int64" => TextArgumentType.Int, "decimal" => TextArgumentType.Number,
        "boolean" => TextArgumentType.Bool, "date" => TextArgumentType.Date, "time" => TextArgumentType.Time,
        "datetime" => TextArgumentType.DateTime, "guid" => TextArgumentType.Guid, "list" => TextArgumentType.List,
        _ => throw Error("A v5 carrier type is unsupported."),
    };

    private static bool WithinMaximumDepth(ReadOnlySpan<byte> content, int maximumDepth)
    {
        int depth = 0; bool quoted = false, escaped = false;
        foreach (byte item in content)
        {
            if (quoted) { if (escaped) escaped = false; else if (item == (byte)'\\') escaped = true; else if (item == (byte)'\"') quoted = false; }
            else if (item == (byte)'\"') quoted = true;
            else if (item is (byte)'{' or (byte)'[') { if (++depth > maximumDepth) return false; }
            else if (item is (byte)'}' or (byte)']') depth--;
        }
        return true;
    }

    private static int Integer(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int result) ? result : throw Error("An external pack integer is invalid.");
    private static string String(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Error("An external pack string is invalid.");
    private static TranslationPackException ContractMismatch(string key) => Error("Message '" + key + "' does not match its generated argument contract.", TranslationPackFailureReason.ArgumentContractMismatch);
    private static TranslationPackException Limit(string message) => Error(message, TranslationPackFailureReason.LimitExceeded);
    private static TranslationPackException Error(string message, TranslationPackFailureReason reason = TranslationPackFailureReason.Malformed) => TranslationPackFailure.Create(message, reason);
}

/// <summary>One message of an overlay pack, before it is checked against the overlaid catalog.</summary>
internal sealed record OverlayPackMessage(string Key, string ContentLocale, bool Document, CompiledRamf2Message Message);

/// <summary>A parsed overlay pack for one locale.</summary>
internal sealed record OverlayPack(string Catalog, string Locale, string ContractFingerprint, OverlayPackMessage[] Messages);
