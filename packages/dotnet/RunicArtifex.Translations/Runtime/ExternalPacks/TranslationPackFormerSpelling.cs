using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RunicArtifex.Translations;

/// <summary>
/// A locale artifact written by a release from before the Runic Artifex rename (0.8 to 0.16), such as a translation pack
/// made for such a build, read as the current format through 1.0.x (D096.10). It names the execution profile by its former
/// name and spells Translations' functions, options, annotations and markup, in its messages and in its markup contract, in the
/// former namespace; the content is the same. With D096.1 its contract fingerprint is the current build's for the same
/// catalog, so after this respelling the pack is checked and loaded as one of the current release.
/// </summary>
/// <remarks>
/// Only names are respelled, never text: the function, option, annotation and markup names of each message, and the
/// markup contract's contract names, slot kinds and markup lists, each re-sorted as the current compiler orders them.
/// Variable and input names cannot hold a colon, so a name in the former namespace is always one of Translations'. Any other
/// artifact is returned unchanged, and so is one that cannot be read, which the loader then rejects as before.
/// </remarks>
internal static class TranslationPackFormerSpelling
{
    /// <summary>The execution profile's name before the rename.</summary>
    internal const string FormerProfile = "rmf2-execution-v2";  // rax-rename: keep
    private const string FormerNamespace = "runic:";  // rax-rename: keep
    private const string Profile = "ramf2-execution-v2";
    private const string Namespace = "rax:";

    /// <summary>The artifact in the current spelling when it is one from before the rename; otherwise <paramref name="content"/> itself.</summary>
    internal static ReadOnlyMemory<byte> ToCurrent(ReadOnlyMemory<byte> content, int maximumDepth)
    {
        if (content.Span.IndexOf("\"rmf2-execution-v2\""u8) < 0) return content;  // rax-rename: keep
        try
        {
            if (JsonNode.Parse(content.Span, documentOptions: new JsonDocumentOptions { MaxDepth = maximumDepth }) is not JsonObject artifact ||
                !IsString(artifact["profile"], FormerProfile))
                return content;
            artifact["profile"] = Profile;
            if (artifact["messages"] is JsonObject messages)
                foreach (KeyValuePair<string, JsonNode?> message in messages)
                    if (message.Value is JsonObject wrapper && wrapper["ast"] is JsonObject ast) Ast(ast);
            if (artifact["markupContract"] is JsonObject contract) MarkupContract(contract);
            var buffer = new ArrayBufferWriter<byte>(content.Length);
            using (var writer = new Utf8JsonWriter(buffer)) artifact.WriteTo(writer);
            return buffer.WrittenMemory;
        }
        // Malformed, repeated members or too deep: the loader reads the original and rejects it with its own reason.
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException)
        {
            return content;
        }
    }

    private static void Ast(JsonObject ast)
    {
        if (IsString(ast["profile"], FormerProfile)) ast["profile"] = Profile;
        foreach (JsonObject declaration in Objects(ast["declarations"]))
            if (declaration["expression"] is JsonObject expression) Expression(expression);
        foreach (JsonObject selector in Objects(ast["selectors"])) Rename(selector, "function");
        foreach (JsonObject variant in Objects(ast["variants"]))
            foreach (JsonObject node in Objects(variant["nodes"]))
            {
                if (IsString(node["kind"], "expression") && node["expression"] is JsonObject expression) Expression(expression);
                else if (IsString(node["kind"], "markup"))
                {
                    Rename(node, "name");
                    Named(node["options"]);
                    Named(node["annotations"]);
                }
            }
    }

    private static void Expression(JsonObject expression)
    {
        Rename(expression, "function");
        Named(expression["options"]);
        Named(expression["annotations"]);
    }

    private static void Named(JsonNode? list)
    {
        foreach (JsonObject item in Objects(list)) Rename(item, "name");
    }

    private static void MarkupContract(JsonObject contract)
    {
        if (contract["contracts"] is JsonObject contracts)
        {
            KeyValuePair<string, JsonNode?>[] entries = contracts.ToArray();
            contracts.Clear();
            foreach (KeyValuePair<string, JsonNode?> entry in entries.Select(static entry => KeyValuePair.Create(Current(entry.Key), entry.Value))
                .OrderBy(static entry => entry.Key, StringComparer.Ordinal))
                contracts.Add(entry.Key, entry.Value);
        }
        if (contract["messages"] is not JsonObject messages) return;
        foreach (KeyValuePair<string, JsonNode?> message in messages)
        {
            if (message.Value is not JsonObject entry) continue;
            if (entry["slots"] is JsonObject slots)
                foreach (KeyValuePair<string, JsonNode?> slot in slots)
                    if (slot.Value is JsonObject value) Rename(value, "kind");
            if (entry["markup"] is JsonArray markup && markup.All(static item => item is JsonValue value && value.TryGetValue(out string? _)))
            {
                string[] names = markup.Select(static item => Current(item!.GetValue<string>())).Order(StringComparer.Ordinal).ToArray();
                markup.Clear();
                foreach (string name in names) markup.Add((JsonNode?)JsonValue.Create(name));
            }
        }
    }

    private static JsonObject[] Objects(JsonNode? list) =>
        list is JsonArray array ? array.OfType<JsonObject>().ToArray() : [];

    private static void Rename(JsonObject owner, string member)
    {
        if (owner[member] is JsonValue value && value.TryGetValue(out string? name) && name.StartsWith(FormerNamespace, StringComparison.Ordinal))
            owner[member] = Current(name);
    }

    private static string Current(string name) =>
        name.StartsWith(FormerNamespace, StringComparison.Ordinal) ? string.Concat(Namespace, name.AsSpan(FormerNamespace.Length)) : name;

    private static bool IsString(JsonNode? node, string expected) =>
        node is JsonValue value && value.TryGetValue(out string? text) && string.Equals(text, expected, StringComparison.Ordinal);
}
