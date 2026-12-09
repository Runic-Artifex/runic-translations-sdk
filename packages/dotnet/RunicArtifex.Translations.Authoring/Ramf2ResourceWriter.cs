using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using RunicArtifex.Translations.Compiler;

namespace RunicArtifex.Translations.Authoring;

/// <summary>Source-preserving resource edits shared by the editor, CLI and language server.</summary>
internal static class Ramf2ResourceWriter
{
    private static readonly string[] FunctionalNames = ["link", "action", "icon", "rax:link", "rax:action", "rax:icon"];
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);

    public static byte[] SetMessage(TranslationSource source, string key, string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var document = Require(source);
        var node = document.Nodes.SingleOrDefault(n => !n.IsGroup && n.Key == key);
        if (node is null) throw new TranslationAuthoringException("Unknown RAMF2 message '" + key + "'.");
        if (IsDirect(source))
        {
            byte[] direct = Utf8.GetBytes(message);
            Require(new TranslationSource(source.Path, direct));
            return direct;
        }
        byte[] raw = source.GetUtf8Bytes();
        int from = node.NameLocation.StartByte, end = node.Location.StartByte + node.Location.LengthBytes;
        string newline = Utf8.GetString(raw).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string replacement = Entry(node.Path[^1], message, node.NameLocation.Column - 1, newline).TrimStart(' ');
        return Replace(raw, [(from, end - from, Utf8.GetBytes(replacement))]);
    }

    /// <summary>Adds an explicit segment path without inferring hierarchy from underscore IDs.</summary>
    /// <param name="comments">Comment lines written as <c># line</c> directly above the entry, so they document it.</param>
    public static byte[] AddMessage(TranslationSource source, IReadOnlyList<string> path, string message, IReadOnlyList<string>? comments = null)
    {
        ArgumentNullException.ThrowIfNull(path); ArgumentNullException.ThrowIfNull(message);
        if (path.Count == 0 || path.Any(segment => !Identifier.IsMatch(segment))) throw new TranslationAuthoringException("A message path requires identifier segments.");
        if (IsDirect(source)) throw new TranslationAuthoringException("A direct MF2 file contains exactly one filename-addressed message.");
        var document = Require(source);
        if (document.Nodes.Any(node => node.Path.SequenceEqual(path, StringComparer.Ordinal))) throw new TranslationAuthoringException("The resource path already exists.");
        var output = new StringBuilder(Utf8.GetString(source.GetUtf8Bytes()));
        string newline = output.ToString().Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        if (output.Length > 0 && output[^1] != '\n') output.Append(newline);
        for (int i = 0; i < path.Count - 1; i++) output.Append(' ', i * 2).Append(path[i]).Append(" {").Append(newline);
        output.Append(Comments(comments, (path.Count - 1) * 2, newline));
        output.Append(Entry(path[^1], message, (path.Count - 1) * 2, newline));
        for (int i = path.Count - 2; i >= 0; i--) output.Append(' ', i * 2).Append('}').Append(newline);
        byte[] result = Utf8.GetBytes(output.ToString()); Require(new TranslationSource(source.Path, result)); return result;
    }

    /// <summary>
    /// Adds a message inside the last existing group that holds the longest prefix of its path, before that group's
    /// closing brace, creating only the missing inner groups. Without such a group it appends like <see cref="AddMessage"/>.
    /// </summary>
    /// <param name="comments">Comment lines written as <c># line</c> directly above the entry, so they document it.</param>
    public static byte[] InsertMessage(TranslationSource source, IReadOnlyList<string> path, string message, IReadOnlyList<string>? comments = null)
    {
        ArgumentNullException.ThrowIfNull(path); ArgumentNullException.ThrowIfNull(message);
        if (path.Count == 0 || path.Any(segment => !Identifier.IsMatch(segment))) throw new TranslationAuthoringException("A message path requires identifier segments.");
        if (IsDirect(source)) throw new TranslationAuthoringException("A direct MF2 file contains exactly one filename-addressed message.");
        byte[] raw = source.GetUtf8Bytes();
        if (raw.Length == 0) return AddMessage(source, path, message, comments);
        var document = Require(source);
        if (document.Nodes.Any(node => node.Path.SequenceEqual(path, StringComparer.Ordinal))) throw new TranslationAuthoringException("The resource path already exists.");
        Ramf2ResourceNode? group = document.Nodes
            .Where(node => node.IsGroup && node.Path.Count < path.Count && node.Path.SequenceEqual(path.Take(node.Path.Count), StringComparer.Ordinal))
            .OrderByDescending(static node => node.Path.Count).ThenByDescending(static node => node.Location.StartByte)
            .FirstOrDefault();
        if (group is null) return AddMessage(source, path, message, comments);
        int end = Math.Min(group.Location.StartByte + group.Location.LengthBytes, raw.Length);
        int brace = Array.LastIndexOf(raw, (byte)'}', Math.Max(end - 1, 0));
        if (brace < 0) return AddMessage(source, path, message, comments);
        int lineStart = brace == 0 ? 0 : Array.LastIndexOf(raw, (byte)'\n', brace - 1) + 1;
        string newline = Utf8.GetString(raw).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        // The new lines copy the indentation of the group's existing children (siblings must share it), and use the
        // same step for any inner group they open; an empty group's children are indented by two spaces.
        int groupColumn = group.NameLocation.Column - 1;
        int groupEnd = group.Location.StartByte + group.Location.LengthBytes;
        Ramf2ResourceNode? child = document.Nodes.FirstOrDefault(node =>
            node.Path.Count == group.Path.Count + 1 && node.Path.Take(group.Path.Count).SequenceEqual(group.Path, StringComparer.Ordinal) &&
            node.NameLocation.StartByte > group.NameLocation.StartByte && node.NameLocation.StartByte < groupEnd);
        int depth = child is null ? groupColumn + 2 : child.NameLocation.Column - 1;
        int step = Math.Max(depth - groupColumn, 1);
        var output = new StringBuilder();
        for (int i = group.Path.Count; i < path.Count - 1; i++) { output.Append(' ', depth).Append(path[i]).Append(" {").Append(newline); depth += step; }
        output.Append(Comments(comments, depth, newline));
        output.Append(Entry(path[^1], message, depth, newline));
        for (int i = path.Count - 2; i >= group.Path.Count; i--) { depth -= step; output.Append(' ', depth).Append('}').Append(newline); }
        byte[] result = Replace(raw, [(lineStart, 0, Utf8.GetBytes(output.ToString()))]);
        Require(new TranslationSource(source.Path, result)); return result;
    }

    /// <summary>Renames a local using parsed symbol locations, preserving literal text and other messages.</summary>
    public static byte[] RenameLocal(TranslationSource source, string key, string name, string newName)
    {
        if (!Identifier.IsMatch(newName)) throw new TranslationAuthoringException("Local names must be identifiers.");
        var node = Require(source).Nodes.Single(n => !n.IsGroup && n.Key == key);
        var syntax = node.MessageSyntax!;
        if (!syntax.Success || !syntax.Declarations.Any(d => d.Kind == "local" && d.Name == name)) throw new TranslationAuthoringException("No valid local declaration was found.");
        if (name == newName) return source.GetUtf8Bytes();
        if (syntax.VariableReferences(newName).Count != 0) throw new TranslationAuthoringException("Rename would capture an existing variable.");
        var edits = syntax.VariableReferences(name).Select(location => (node.MessageByteMap[location.StartByte], node.MessageByteMap[location.StartByte + location.LengthBytes] - node.MessageByteMap[location.StartByte], Utf8.GetBytes("$" + newName)));
        return Replace(source.GetUtf8Bytes(), edits);
    }

    /// <summary>Renames explicit functional slot references without replacing message text or variable options.</summary>
    public static byte[] RenameSlot(TranslationSource source, string key, string name, string newName, TranslationSource? project = null)
    {
        if (!Identifier.IsMatch(newName)) throw new TranslationAuthoringException("Slot names must be identifiers.");
        var node = Require(source).Nodes.Single(n => !n.IsGroup && n.Key == key);
        var functional = new HashSet<string>(FunctionalNames, StringComparer.Ordinal);
        if (project is not null)
        {
            using var config = JsonDocument.Parse(Utf8Bom.Skip(project.GetUtf8Bytes()));
            if (config.RootElement.ValueKind == JsonValueKind.Object && config.RootElement.TryGetProperty("markup", out var markup) &&
                markup.ValueKind == JsonValueKind.Object && markup.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Object)
                foreach (var alias in aliases.EnumerateObject())
                    if (alias.Value.ValueKind == JsonValueKind.String && alias.Value.GetString() is "rax:link" or "rax:action" or "rax:icon") functional.Add(alias.Name);
        }
        var references = node.MessageSyntax!.Expressions.Where(expression => expression.MarkupName is not null && functional.Contains(expression.MarkupName) && expression.MarkupKind != Mf2MarkupKind.Close)
            .SelectMany(expression => expression.Options.Where(option => option.Name == "ref" && option.Value is { Kind: not Mf2OperandKind.Variable })).Select(option => option.Value!).ToArray();
        if (name != newName && references.Any(value => value.Value == newName)) throw new TranslationAuthoringException("The target slot already exists in this message.");
        var edits = references.Where(value => value.Value == name).Select(value => (node.MessageByteMap[value.Location.StartByte], node.MessageByteMap[value.Location.StartByte + value.Location.LengthBytes] - node.MessageByteMap[value.Location.StartByte], Utf8.GetBytes(value.Quoted ? "|" + newName + "|" : newName)));
        return Replace(source.GetUtf8Bytes(), edits);
    }

    /// <summary>Renames a caller input and its parameter/example metadata without replacing literal message text.</summary>
    public static byte[] RenameInput(TranslationSource source, string key, string name, string newName)
    {
        if (!Identifier.IsMatch(newName)) throw new TranslationAuthoringException("Input names must be identifiers.");
        var node = Require(source).Nodes.Single(n => !n.IsGroup && n.Key == key);
        var syntax = node.MessageSyntax!;
        if (!syntax.Success || syntax.Declarations.Any(d => d.Kind == "local" && d.Name == name)) throw new TranslationAuthoringException("Select a valid caller input.");
        if (name == newName) return source.GetUtf8Bytes();
        if (syntax.VariableReferences(newName).Count != 0) throw new TranslationAuthoringException("Rename would capture an existing variable.");
        var edits = syntax.VariableReferences(name).Select(location => (node.MessageByteMap[location.StartByte], node.MessageByteMap[location.StartByte + location.LengthBytes] - node.MessageByteMap[location.StartByte], Utf8.GetBytes("$" + newName))).ToList();
        byte[] bytes = source.GetUtf8Bytes();
        string metadata = Utf8.GetString(bytes, node.Location.StartByte, node.NameLocation.StartByte - node.Location.StartByte);
        int offset = node.Location.StartByte;
        foreach (string line in metadata.Split('\n'))
        {
            var parameter = Regex.Match(line, @"^[ ]*@param[ ]+\$([A-Za-z_][A-Za-z0-9_]*)");
            if (parameter.Success && parameter.Groups[1].Value == name)
                edits.Add((offset + Utf8.GetByteCount(line.AsSpan(0, parameter.Groups[1].Index)), Utf8.GetByteCount(name), Utf8.GetBytes(newName)));
            var example = Regex.Match(line, @"^[ ]*@example[ ]+");
            if (example.Success)
            {
                byte[] json = Utf8.GetBytes(line.Substring(example.Length)); var reader = new Utf8JsonReader(json);
                while (reader.Read())
                    if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1 && reader.ValueTextEquals(name))
                        edits.Add((offset + Utf8.GetByteCount(line.AsSpan(0, example.Length)) + (int)reader.TokenStartIndex, reader.HasValueSequence ? throw new TranslationAuthoringException("Unexpected segmented JSON input.") : reader.ValueSpan.Length + 2, JsonStringUtf8(newName)));
            }
            offset += Utf8.GetByteCount(line) + 1;
        }
        return Replace(bytes, edits);
    }

    public static byte[] Rename(TranslationSource source, IReadOnlyList<string> path, string name)
    {
        if (IsDirect(source)) throw new TranslationAuthoringException("Rename a direct MF2 resource by renaming its file.");
        if (!Identifier.IsMatch(name)) throw new TranslationAuthoringException("RAMF2 names must be identifiers.");
        var document = Require(source);
        var changes = document.Nodes.Where(n => n.Path.SequenceEqual(path, StringComparer.Ordinal))
            .Select(n => (n.NameLocation.StartByte, n.NameLocation.LengthBytes, Utf8.GetBytes(name))).ToArray();
        if (changes.Length == 0) throw new TranslationAuthoringException("The resource path was not found.");
        byte[] result = Replace(source.GetUtf8Bytes(), changes);
        Require(new TranslationSource(source.Path, result));
        return result;
    }

    /// <summary>Normalizes structural indentation while preserving message text, margins, comments and variant order.</summary>
    public static byte[] Format(TranslationSource source)
    {
        if (IsDirect(source))
        {
            Require(source);
            return source.GetUtf8Bytes();
        }
        var document = Require(source);
        string text = Utf8.GetString(source.GetUtf8Bytes());
        string[] lines = text.Split('\n');
        var replacement = new Dictionary<int, int>();
        foreach (var node in document.Nodes)
        {
            int desired = (node.Path.Count - 1) * 2;
            for (int line = node.Location.Line - 1; line < node.NameLocation.Line; line++) replacement[line] = desired;
            if (!node.IsGroup)
            {
                int end = node.Location.EndLine - (node.Location.EndColumn == 1 ? 1 : 0);
                for (int line = node.NameLocation.Line; line < end; line++)
                    if (line < lines.Length && lines[line].Trim().Length != 0)
                        replacement[line] = Leading(lines[line]) + desired - (node.NameLocation.Column - 1);
            }
            else
            {
                int close = node.Location.EndLine - (node.Location.EndColumn == 1 ? 2 : 1);
                if (close >= 0 && close < lines.Length && lines[close].Trim() == "}") replacement[close] = desired;
            }
        }
        foreach (var pair in replacement)
            if (pair.Key < lines.Length) lines[pair.Key] = new string(' ', Math.Max(0, pair.Value)) + lines[pair.Key].TrimStart(' ');
        byte[] result = Utf8.GetBytes(string.Join('\n', lines));
        var formatted = Require(new TranslationSource(source.Path, result));
        if (!document.Nodes.Where(n => !n.IsGroup).Select(n => n.Message).SequenceEqual(formatted.Nodes.Where(n => !n.IsGroup).Select(n => n.Message)))
            throw new TranslationAuthoringException("Formatting would change message content.");
        return LayoutDocuments(source.Path, result, formatted);
    }

    // Canonical document layout: one block per line, two spaces per list level. Only whitespace
    // between blocks changes; leaves are kept byte for byte, which the signature check enforces.
    private static byte[] LayoutDocuments(string path, byte[] bytes, Ramf2ResourceDocument document)
    {
        string newline = Utf8.GetString(bytes).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var changes = new List<(int Start, int Length, byte[] Bytes)>();
        foreach (var node in document.Nodes.Where(n => !n.IsGroup && n.MessageSyntax is not null))
        {
            string? layout = Ramf2DocumentSyntax.Layout(node.MessageSyntax!);
            if (layout is null || layout == node.Message!.Replace("\r\n", "\n", StringComparison.Ordinal)) continue;
            // A layout that does not read back as the same blocks and leaves leaves this message
            // verbatim; the other messages are still formatted.
            var single = Ramf2ResourceReader.Read(new TranslationSource(path, Utf8.GetBytes(Entry(node.Path[^1], layout, 0, newline))));
            if (!single.Success || single.Nodes.Count != 1 || single.Nodes[0].MessageSyntax is not { } laidOutSyntax ||
                Ramf2DocumentSyntax.Signature(laidOutSyntax) != Ramf2DocumentSyntax.Signature(node.MessageSyntax!)) continue;
            int from = node.NameLocation.StartByte, end = node.Location.StartByte + node.Location.LengthBytes;
            string replacement = Entry(node.Path[^1], layout, node.NameLocation.Column - 1, newline).TrimStart(' ');
            changes.Add((from, end - from, Utf8.GetBytes(replacement)));
        }
        if (changes.Count == 0) return bytes;
        byte[] result = Replace(bytes, changes);
        var laidOut = Require(new TranslationSource(path, result));
        var before = document.Nodes.Where(n => !n.IsGroup).ToArray();
        var after = laidOut.Nodes.Where(n => !n.IsGroup).ToArray();
        if (before.Length != after.Length || before.Zip(after).Any(pair => pair.First.Key != pair.Second.Key || pair.First.Message != pair.Second.Message &&
            (pair.First.MessageSyntax is null || pair.Second.MessageSyntax is null ||
             Ramf2DocumentSyntax.Signature(pair.First.MessageSyntax) != Ramf2DocumentSyntax.Signature(pair.Second.MessageSyntax))))
            throw new TranslationAuthoringException("Formatting would change message content.");
        return result;
    }

    // Comment lines that document the entry written after them; a line break in a comment starts another line.
    private static string Comments(IReadOnlyList<string>? comments, int indent, string newline)
    {
        if (comments is null || comments.Count == 0) return string.Empty;
        var output = new StringBuilder();
        foreach (string comment in comments)
        foreach (string line in comment.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            output.Append(' ', indent).Append(line.Trim().Length == 0 ? "#" : "# " + line.TrimEnd()).Append(newline);
        return output.ToString();
    }

    internal static string Entry(string name, string message, int indent, string newline = "\n")
    {
        message = message.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (message.Length == 0) message = "{{}}";
        string padding = new(' ', indent);
        if (!message.Contains('\n')) return padding + name + " = " + message + newline;
        return padding + name + " =" + newline + string.Join(newline, message.Split('\n').Select(line => padding + "  " + line)) + newline;
    }
    internal static Ramf2ResourceDocument Require(TranslationSource source)
    {
        var document = IsDirect(source) ? Ramf2ResourceReader.ReadDirect(source) : Ramf2ResourceReader.Read(source);
        if (!document.Success) throw new TranslationAuthoringException("Invalid translation source: " + string.Join("; ", document.Diagnostics.Select(d => d.Message)));
        return document;
    }
    internal static byte[] Replace(byte[] source, IEnumerable<(int Start, int Length, byte[] Bytes)> changes)
    {
        using var output = new MemoryStream(); int at = 0;
        foreach (var change in changes.OrderBy(c => c.Start))
        {
            if (change.Start < at) throw new TranslationAuthoringException("Overlapping resource edits.");
            output.Write(source, at, change.Start - at); output.Write(change.Bytes); at = change.Start + change.Length;
        }
        output.Write(source, at, source.Length - at); return output.ToArray();
    }
    private static int Leading(string value) => value.Length - value.TrimStart(' ').Length;
    private static bool IsDirect(TranslationSource source) => source.Path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase);

    // The JSON string literal JsonSerializer.Serialize(value) writes, through the same writer, so a trimmed or NativeAOT
    // host (the Translations Editor's packages) needs no reflection-based serialization.
    internal static byte[] JsonStringUtf8(string value)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer)) writer.WriteStringValue(value);
        return buffer.WrittenSpan.ToArray();
    }
}
