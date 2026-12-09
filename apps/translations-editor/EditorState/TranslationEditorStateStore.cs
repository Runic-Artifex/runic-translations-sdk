using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RunicArtifex.Translations.Editor;

internal static partial class TranslationEditorStateStore
{
    // Version 2 holds what only the editor knows: notes, preview samples and terminology. Review states and source
    // fingerprints live in the SDK review file (<catalog>.review.json, through Tooling); a version 1 file still carries
    // them, and the editor moves them into the review file once (EditorReviewStore).
    public const string Schema = "rax.translations.editor-state/2";
    public const string SchemaV1 = "rax.translations.editor-state/1";
    // The spellings of the editor before the Runic Artifex rename (0.1.0), read as the same versions through 1.0.x
    // (D096.7, D090.1); the editor writes only the current ones. Its sidecars are in the former folder until `rax migrate`
    // moves them, and the first load copies one into the current folder, leaving the former file for an older editor.
    internal const string FormerSchema = "runic.translations.editor-state/2";  // rax-rename: keep
    internal const string FormerSchemaV1 = "runic.translations.editor-state/1";  // rax-rename: keep
    internal const string FormerDirectory = ".runic-translations";  // rax-rename: keep
    public const int MaximumBytes = 8 * 1024 * 1024;
    public const int MaximumEntries = 50_000;
    public const int MaximumTerms = 2_000;

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly string[] States = ["draft", "translated", "needs-review", "approved"];

    public static TranslationEditorStateLoadResult Load(string root, string catalogId)
    {
        string path = RelativePath(catalogId);
        string fullPath = Resolve(root, path, forWrite: false);
        TranslationEditorState empty = new(catalogId, [], []);
        if (!File.Exists(fullPath)) CopyFormer(root, catalogId, fullPath);
        if (!File.Exists(fullPath)) return new TranslationEditorStateLoadResult(path, null, empty, null, 0);
        try
        {
            byte[] bytes = ReadBounded(fullPath);
            string revision = Revision(bytes);
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32 });
            JsonElement value = document.RootElement;
            RequireObject(value, "The editor state root must be an object.");
            RequireExactMembers(value, "$schema", "catalog", "messages", "terminology");
            string schema = RequiredString(value, "$schema");
            int version = schema is Schema or FormerSchema ? 2 : schema is SchemaV1 or FormerSchemaV1 ? 1 : throw new TranslationEditorStateException($"Unsupported editor-state schema. Expected '{Schema}'.");
            if (!string.Equals(RequiredString(value, "catalog"), catalogId, StringComparison.Ordinal))
                throw new TranslationEditorStateException("The editor-state catalog does not match the selected catalog.");

            JsonElement messages = Required(value, "messages", JsonValueKind.Object);
            RequireUniqueMembers(messages);
            var entries = new List<TranslationEditorStateEntry>();
            foreach (JsonProperty key in messages.EnumerateObject())
            {
                RequireName(key.Name, "message key");
                RequireObject(key.Value, "Each message state must be an object.");
                RequireUniqueMembers(key.Value);
                foreach (JsonProperty locale in key.Value.EnumerateObject())
                {
                    RequireName(locale.Name, "locale");
                    RequireObject(locale.Value, "Each locale state must be an object.");
                    string? state = null, sourceFingerprint = null;
                    if (version == 1)
                    {
                        RequireAllowedMembers(locale.Value, "state", "note", "sourceFingerprint", "samples");
                        state = RequiredString(locale.Value, "state");
                        if (!States.Contains(state, StringComparer.Ordinal))
                            throw new TranslationEditorStateException($"Unknown review state '{state}'.");
                        sourceFingerprint = OptionalString(locale.Value, "sourceFingerprint", 256);
                    }
                    else RequireAllowedMembers(locale.Value, "note", "samples");
                    string? note = OptionalString(locale.Value, "note", 16_384);
                    var samples = new SortedDictionary<string, string>(StringComparer.Ordinal);
                    if (locale.Value.TryGetProperty("samples", out JsonElement sampleValue))
                    {
                        RequireObject(sampleValue, "samples must be an object.");
                        RequireUniqueMembers(sampleValue);
                        foreach (JsonProperty sample in sampleValue.EnumerateObject())
                        {
                            RequireName(sample.Name, "sample");
                            if (sample.Value.ValueKind != JsonValueKind.String)
                                throw new TranslationEditorStateException("Sample values must be strings.");
                            string text = sample.Value.GetString()!;
                            if (text.Length > 16_384) throw new TranslationEditorStateException("A sample value is too large.");
                            samples.Add(sample.Name, text);
                            if (samples.Count > 32) throw new TranslationEditorStateException("An editor-state entry contains too many samples.");
                        }
                    }
                    entries.Add(new TranslationEditorStateEntry(key.Name, locale.Name, state, note, sourceFingerprint, samples));
                    if (entries.Count > MaximumEntries) throw new TranslationEditorStateException("The editor state contains too many message entries.");
                }
            }

            JsonElement terminology = Required(value, "terminology", JsonValueKind.Array);
            var terms = new List<TranslationTerminologyEntry>();
            foreach (JsonElement term in terminology.EnumerateArray())
            {
                RequireObject(term, "Each terminology entry must be an object.");
                RequireAllowedMembers(term, "source", "preferred", "locale", "note");
                string source = RequiredString(term, "source");
                string preferred = RequiredString(term, "preferred");
                if (source.Length > 4_096 || preferred.Length > 4_096)
                    throw new TranslationEditorStateException("A terminology value is too large.");
                terms.Add(new TranslationTerminologyEntry(
                    source, preferred, OptionalString(term, "locale", 128), OptionalString(term, "note", 16_384)));
                if (terms.Count > MaximumTerms) throw new TranslationEditorStateException("The editor state contains too many terminology entries.");
            }
            entries.Sort(static (left, right) => {
                int key = StringComparer.Ordinal.Compare(left.Key, right.Key);
                return key != 0 ? key : StringComparer.Ordinal.Compare(left.Locale, right.Locale);
            });
            terms.Sort(static (left, right) => {
                int source = StringComparer.Ordinal.Compare(left.Source, right.Source);
                return source != 0 ? source : StringComparer.Ordinal.Compare(left.Locale, right.Locale);
            });
            return new TranslationEditorStateLoadResult(path, revision, new TranslationEditorState(catalogId, entries, terms), null, version);
        }
        catch (Exception exception) when (exception is JsonException or DecoderFallbackException or TranslationEditorStateException or IOException)
        {
            string? revision = null;
            try { revision = Revision(File.ReadAllBytes(fullPath)); } catch (IOException) { }
            return new TranslationEditorStateLoadResult(path, revision, empty, exception.Message, 0);
        }
    }

    public static TranslationEditorStateLoadResult Save(
        string root,
        TranslationEditorState state,
        string? expectedRevision)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateState(state);
        string path = RelativePath(state.CatalogId);
        string fullPath = Resolve(root, path, forWrite: true);
        byte[]? current = File.Exists(fullPath) ? ReadBounded(fullPath) : null;
        string? revision = current is null ? null : Revision(current);
        if (!string.Equals(revision, expectedRevision, StringComparison.Ordinal))
            throw new TranslationEditorStateException("The editor-state sidecar changed on disk. Reload before saving review data.");

        byte[] bytes = StrictUtf8.GetBytes(Render(state));
        if (bytes.Length > MaximumBytes) throw new TranslationEditorStateException("The editor state exceeds the size limit.");
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        RejectLink(directory);
        string temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, fullPath, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        TranslationEditorStateEntry[] kept = state.Entries.Where(static entry => entry.Note is not null || entry.Samples.Count > 0)
            .Select(static entry => entry with { State = null, SourceFingerprint = null }).ToArray();
        return new TranslationEditorStateLoadResult(path, Revision(bytes), state with { Entries = kept }, null, 2);
    }

    /// <summary>The bytes <see cref="Save"/> would write for <paramref name="state"/>.</summary>
    public static byte[] RenderBytes(TranslationEditorState state)
    {
        ValidateState(state);
        return StrictUtf8.GetBytes(Render(state));
    }

    /// <summary>
    /// Copies the editor-state file, which still has <paramref name="expectedRevision"/>, to
    /// <c>.rax-translations/&lt;catalog&gt;.editor-state.v1.json</c> before the move to version 2 rewrites it, so an older
    /// editor build can still read it and nothing the move dropped is lost. An existing backup is kept: it is the original
    /// version 1 file of a move that did not finish. Returns the backup's workspace-relative path.
    /// </summary>
    public static string BackupVersion1(string root, string catalogId, string? expectedRevision)
    {
        string fullPath = Resolve(root, RelativePath(catalogId), forWrite: false);
        string backupPath = RelativePath(catalogId)[..^".json".Length] + ".v1.json";
        string backup = Resolve(root, backupPath, forWrite: true);
        if (File.Exists(backup)) return backupPath;
        byte[] bytes = ReadBounded(fullPath);
        if (!string.Equals(Revision(bytes), expectedRevision, StringComparison.Ordinal))
            throw new TranslationEditorStateException("The editor-state sidecar changed on disk. Reload before saving review data.");
        string temporary = Path.Combine(Path.GetDirectoryName(backup)!, $".{Path.GetFileName(backup)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, backup, false);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return backupPath;
    }

    /// <summary>Removes the editor-state file when it still has <paramref name="expectedRevision"/>; a missing file is fine.</summary>
    public static void Delete(string root, string catalogId, string? expectedRevision)
    {
        string fullPath = Resolve(root, RelativePath(catalogId), forWrite: true);
        if (!File.Exists(fullPath)) return;
        if (!string.Equals(Revision(ReadBounded(fullPath)), expectedRevision, StringComparison.Ordinal))
            throw new TranslationEditorStateException("The editor-state sidecar changed on disk. Reload before saving review data.");
        File.Delete(fullPath);
    }

    private static string Render(TranslationEditorState state)
    {
        var messages = new JsonObject();
        foreach (TranslationEditorStateEntry entry in state.Entries.OrderBy(static item => item.Key, StringComparer.Ordinal)
            .ThenBy(static item => item.Locale, StringComparer.Ordinal))
        {
            // Review states belong to the SDK review file; an entry without a note or samples has nothing to keep here.
            if (entry.Note is null && entry.Samples.Count == 0) continue;
            if (messages[entry.Key] is not JsonObject locales)
            {
                locales = new JsonObject();
                messages.Add(entry.Key, locales);
            }
            var value = new JsonObject();
            if (entry.Note is not null) value.Add("note", entry.Note);
            if (entry.Samples.Count > 0)
            {
                var samples = new JsonObject();
                foreach (KeyValuePair<string, string> sample in entry.Samples.OrderBy(static item => item.Key, StringComparer.Ordinal))
                    samples.Add(sample.Key, sample.Value);
                value.Add("samples", samples);
            }
            locales.Add(entry.Locale, value);
        }
        var terminology = new JsonArray();
        foreach (TranslationTerminologyEntry term in state.Terminology.OrderBy(static item => item.Source, StringComparer.Ordinal)
            .ThenBy(static item => item.Locale, StringComparer.Ordinal))
        {
            var value = new JsonObject { ["source"] = term.Source, ["preferred"] = term.Preferred };
            if (term.Locale is not null) value.Add("locale", term.Locale);
            if (term.Note is not null) value.Add("note", term.Note);
            terminology.Add((JsonNode?)value);
        }
        var root = new JsonObject {
            ["$schema"] = Schema,
            ["catalog"] = state.CatalogId,
            ["messages"] = messages,
            ["terminology"] = terminology,
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine;
    }

    private static void ValidateState(TranslationEditorState state)
    {
        _ = RelativePath(state.CatalogId);
        if (state.Entries.Count > MaximumEntries || state.Terminology.Count > MaximumTerms)
            throw new TranslationEditorStateException("The editor state exceeds its entry limit.");
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (TranslationEditorStateEntry entry in state.Entries)
        {
            RequireName(entry.Key, "message key");
            RequireName(entry.Locale, "locale");
            if (entry.State is not null && !States.Contains(entry.State, StringComparer.Ordinal))
                throw new TranslationEditorStateException($"Unknown review state '{entry.State}'.");
            if (!identities.Add(entry.Key + "\0" + entry.Locale))
                throw new TranslationEditorStateException("Duplicate message/locale editor-state entry.");
            if (entry.Note?.Length > 16_384 || entry.SourceFingerprint?.Length > 256 || entry.Samples.Count > 32 ||
                entry.Samples.Any(static sample => sample.Key.Length > 128 || sample.Value.Length > 16_384))
                throw new TranslationEditorStateException("An editor-state entry exceeds its bounded fields.");
        }
        foreach (TranslationTerminologyEntry term in state.Terminology)
            if (term.Source.Length == 0 || term.Source.Length > 4_096 || term.Preferred.Length == 0 || term.Preferred.Length > 4_096 ||
                term.Locale?.Length > 128 || term.Note?.Length > 16_384)
                throw new TranslationEditorStateException("A terminology entry is invalid.");
    }

    private static string RelativePath(string catalogId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(catalogId);
        if (!CatalogId().IsMatch(catalogId)) throw new TranslationEditorStateException("The editor-state catalog ID is invalid.");
        return $".rax-translations/{catalogId}.editor-state.json";
    }

    // A sidecar only the former folder has is copied to the current one once; later loads and every save use the copy.
    private static void CopyFormer(string root, string catalogId, string fullPath)
    {
        string former = Resolve(root, $"{FormerDirectory}/{catalogId}.editor-state.json", forWrite: false);
        if (!File.Exists(former)) return;
        string directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        RejectLink(directory);
        _ = ReadBounded(former);
        try { File.Copy(former, fullPath, overwrite: false); }
        catch (IOException) when (File.Exists(fullPath)) { }
    }

    private static string Resolve(string root, string relativePath, bool forWrite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string boundaryRoot = Path.GetFullPath(root);
        string boundary = boundaryRoot.EndsWith(Path.DirectorySeparatorChar) ? boundaryRoot : boundaryRoot + Path.DirectorySeparatorChar;
        string fullPath = Path.GetFullPath(relativePath.Replace('/', Path.DirectorySeparatorChar), boundaryRoot);
        if (!fullPath.StartsWith(boundary, StringComparison.Ordinal))
            throw new TranslationEditorStateException("The editor-state path escapes the workspace.");
        RejectLink(boundaryRoot);
        string? parent = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) RejectLink(parent);
        if (!forWrite && File.Exists(fullPath)) RejectLink(fullPath);
        return fullPath;
    }

    private static void RejectLink(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            throw new TranslationEditorStateException("Editor-state paths cannot traverse links or reparse points.");
    }

    private static byte[] ReadBounded(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaximumBytes) throw new TranslationEditorStateException("The editor-state sidecar exceeds the size limit.");
        return File.ReadAllBytes(path);
    }

    private static string Revision(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static void RequireObject(JsonElement value, string message) { if (value.ValueKind != JsonValueKind.Object) throw new TranslationEditorStateException(message); }
    private static JsonElement Required(JsonElement value, string name, JsonValueKind kind) {
        if (!value.TryGetProperty(name, out JsonElement property) || property.ValueKind != kind) throw new TranslationEditorStateException($"'{name}' is required and must be {kind}.");
        return property;
    }
    private static string RequiredString(JsonElement value, string name) => Required(value, name, JsonValueKind.String).GetString()!;
    private static string? OptionalString(JsonElement value, string name, int maximum) {
        if (!value.TryGetProperty(name, out JsonElement property)) return null;
        if (property.ValueKind != JsonValueKind.String) throw new TranslationEditorStateException($"'{name}' must be a string.");
        string result = property.GetString()!;
        if (result.Length > maximum) throw new TranslationEditorStateException($"'{name}' is too large.");
        return result;
    }
    private static void RequireName(string value, string kind) {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Contains('\0', StringComparison.Ordinal)) throw new TranslationEditorStateException($"Invalid {kind}.");
    }
    private static void RequireExactMembers(JsonElement value, params string[] names) {
        RequireAllowedMembers(value, names);
        foreach (string name in names) if (!value.TryGetProperty(name, out _)) throw new TranslationEditorStateException($"'{name}' is required.");
    }
    private static void RequireAllowedMembers(JsonElement value, params string[] names) {
        var allowed = new HashSet<string>(names, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject()) {
            if (!seen.Add(property.Name)) throw new TranslationEditorStateException($"Duplicate editor-state member '{property.Name}'.");
            if (!allowed.Contains(property.Name)) throw new TranslationEditorStateException($"Unknown editor-state member '{property.Name}'.");
        }
    }
    private static void RequireUniqueMembers(JsonElement value) {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (JsonProperty property in value.EnumerateObject())
            if (!seen.Add(property.Name)) throw new TranslationEditorStateException($"Duplicate editor-state member '{property.Name}'.");
    }

    [GeneratedRegex("^[a-z][a-z0-9.-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogId();
}
