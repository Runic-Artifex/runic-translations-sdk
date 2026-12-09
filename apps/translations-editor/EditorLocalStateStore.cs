using System.Text;
using System.Text.Json;

namespace RunicArtifex.Translations.Editor;

/// <summary>
/// Owns the editor's small per-user state independently of a WebView/browser
/// profile. A complete replacement is written through a sibling temporary file
/// and published atomically, so an interrupted write leaves the preceding
/// valid snapshot available on the next launch.
/// </summary>
internal static class EditorLocalStateStore
{
    private const string Schema = "rax.translations.editor-local-state/1";
    // The editor before the Runic Artifex rename (0.1.0) kept this record under its former schema, keys and folder; with no
    // current record it is read from there and its keys take their current names (D096.7, D090.1). The next save writes
    // the current record only and leaves the former one for an older editor.
    private const string FormerSchema = "runic.translations.editor-local-state/1";  // rax-rename: keep
    private const string FormerKeyPrefix = "runic-translations";  // rax-rename: keep
    private const string FormerSidebarKeyPrefix = "runic.sidebar.";  // rax-rename: keep
    private const string FormerFolder = "Runic.Translations.Editor";  // rax-rename: keep
    private const int MaximumEntries = 64;
    private const int MaximumKeyLength = 512;
    private const int MaximumValueLength = 2 * 1024 * 1024;
    private const int MaximumBytes = 8 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> ExactKeys = new(StringComparer.Ordinal)
    {
        "rax-translations.theme-mode",
        // Comfortable or compact.
        "rax-translations.density",
        // The workbench or the list.
        "rax-translations.workspace-layout",
        "rax-translations.pseudo-localization",
        "rax-translations.ui-direction",
        "rax-translations.ui-locale",
        // Spell checking on or off, and whether the system language's dictionary downloads on its own (D086.2).
        "rax-translations.spelling",
        "rax-translations.spelling-download",
        "rax-translations:recent:1",
        // The last selected locale and message of the most recent catalogs (one bounded record, not one entry per catalog).
        "rax-translations:catalog-selection:1",
        "rax.sidebar.languages",
        "rax.sidebar.messages",
        "rax.sidebar.languages-share",
        // Collapsed message groups of the most recent catalogs (one bounded record, not one entry per catalog).
        "rax-translations:message-tree:1",
        // Where the editor window was and how large (EditorWindowPlacements): one entry per kind of window, written by
        // the host when the window closes. The page keeps it in its projection and writes it back unchanged.
        EditorWindowPlacements.EditorWindowKey,
    };
    // Keys earlier versions wrote that this one no longer owns: the colour palette (removed by D074). Loading drops
    // them instead of rejecting the record, and the next save writes the record without them.
    private static readonly HashSet<string> RetiredKeys = new(StringComparer.Ordinal)
    {
        "rax-translations.theme-palette",
    };

    /// <summary>The record's file instead of the per-user one, for the smoke test; <see langword="null"/> otherwise.</summary>
    internal static string? PathOverride { get; set; }

    /// <summary>The former record for the smoke test when <see cref="PathOverride"/> is set; none otherwise.</summary>
    internal static string? FormerPathOverride { get; set; }

    internal static EditorLocalStateSnapshot Load() => Load(quarantine: true);

    /// <summary>
    /// Reads one entry without changing the record: an unreadable record is left for the page's <see cref="Load()"/>,
    /// which quarantines it and tells the user. <see langword="null"/> when there is no such entry.
    /// </summary>
    internal static string? Peek(string key) =>
        Load(quarantine: false).Entries.FirstOrDefault(entry => entry.Key == key)?.Value;

    /// <summary>
    /// Sets one entry and keeps the others: the host's own entries (the window placement), written while no page of the
    /// editor writes the record. A record that cannot be read is left for the page, which quarantines it and says so:
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    internal static EditorLocalStateSnapshot Set(string key, string value)
    {
        ValidateEntry(key, value);
        EditorLocalStateSnapshot current = Load(quarantine: false);
        if (current.Recovered) throw new InvalidOperationException("The local editor-state record cannot be read.");
        List<EditorLocalStateEntry> entries = [.. current.Entries.Where(entry => entry.Key != key)];
        entries.Add(new EditorLocalStateEntry(key, value));
        return Save(entries);
    }

    private static EditorLocalStateSnapshot Load(bool quarantine)
    {
        string path = StatePath();
        bool former = false;
        if (!File.Exists(path) && FormerStatePath() is { } formerPath && File.Exists(formerPath))
        {
            // The former record is never quarantined: it stays as the older editor left it.
            path = formerPath;
            former = true;
            quarantine = false;
        }
        if (!File.Exists(path)) return new EditorLocalStateSnapshot([], false);
        try
        {
            byte[] bytes = ReadBounded(path);
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("$schema", out JsonElement schema) ||
                schema.GetString() != (former ? FormerSchema : Schema) || !root.TryGetProperty("entries", out JsonElement entries) ||
                entries.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("The local editor-state record is not a supported snapshot.");
            var members = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty member in root.EnumerateObject())
            {
                if (!members.Add(member.Name) || (member.Name is not "$schema" and not "entries"))
                    throw new InvalidDataException("The local editor-state record has unsupported members.");
            }
            var values = new List<EditorLocalStateEntry>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement entry in entries.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("key", out JsonElement key) ||
                    !entry.TryGetProperty("value", out JsonElement value) || key.ValueKind != JsonValueKind.String ||
                    value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException("A local editor-state entry is invalid.");
                string stateKey = former ? CurrentKey(key.GetString()!) : key.GetString()!;
                string stateValue = value.GetString()!;
                if (RetiredKeys.Contains(stateKey)) continue;
                ValidateEntry(stateKey, stateValue);
                if (!keys.Add(stateKey)) throw new InvalidDataException("The local editor-state record contains duplicate keys.");
                values.Add(new EditorLocalStateEntry(stateKey, stateValue));
                if (values.Count > MaximumEntries) throw new InvalidDataException("The local editor-state record has too many entries.");
            }
            return new EditorLocalStateSnapshot(values.OrderBy(static entry => entry.Key, StringComparer.Ordinal).ToArray(), false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException or InvalidDataException)
        {
            if (former) return new EditorLocalStateSnapshot([], false);
            if (!quarantine) return new EditorLocalStateSnapshot([], true);
            Quarantine(path);
            return new EditorLocalStateSnapshot([], true);
        }
    }

    internal static EditorLocalStateSnapshot Save(IReadOnlyList<EditorLocalStateEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count > MaximumEntries) throw new ArgumentException("The local editor-state record has too many entries.", nameof(entries));
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (EditorLocalStateEntry entry in entries)
        {
            ValidateEntry(entry.Key, entry.Value);
            if (!values.TryAdd(entry.Key, entry.Value))
                throw new ArgumentException("The local editor-state record contains duplicate keys.", nameof(entries));
        }
        byte[] bytes = Serialize(values);
        if (bytes.Length > MaximumBytes) throw new ArgumentException("The local editor-state record exceeds its size limit.", nameof(entries));
        string path = StatePath();
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
        return new EditorLocalStateSnapshot(values
            .OrderBy(static entry => entry.Key, StringComparer.Ordinal)
            .Select(static entry => new EditorLocalStateEntry(entry.Key, entry.Value))
            .ToArray(), false);
    }

    internal static EditorLocalStateClearResult Clear()
    {
        EditorLocalStateSnapshot current = Load();
        string path = StatePath();
        if (File.Exists(path)) File.Delete(path);
        if (FormerStatePath() is { } former && File.Exists(former)) Save([]);
        return new EditorLocalStateClearResult(current.Entries.Count, current.Recovered);
    }

    private static byte[] Serialize(IReadOnlyDictionary<string, string> values)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("$schema", Schema);
            writer.WritePropertyName("entries");
            writer.WriteStartArray();
            foreach (KeyValuePair<string, string> entry in values.OrderBy(static entry => entry.Key, StringComparer.Ordinal))
            {
                writer.WriteStartObject();
                writer.WriteString("key", entry.Key);
                writer.WriteString("value", entry.Value);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    private static void ValidateEntry(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);
        if (key.Length is 0 or > MaximumKeyLength || !IsAllowedKey(key))
            throw new ArgumentException("The local editor-state key is not owned by this editor.", nameof(key));
        if (value.Length > MaximumValueLength || StrictUtf8.GetByteCount(value) > MaximumValueLength)
            throw new ArgumentException("A local editor-state value is too large.", nameof(value));
    }

    // Recovery copies of unsaved work per workspace and catalog: document drafts and review changes.
    private static string CurrentKey(string key) =>
        key.StartsWith(FormerKeyPrefix + ".", StringComparison.Ordinal) || key.StartsWith(FormerKeyPrefix + ":", StringComparison.Ordinal)
            ? "rax-translations" + key[FormerKeyPrefix.Length..]
            : key.StartsWith(FormerSidebarKeyPrefix, StringComparison.Ordinal) ? "rax.sidebar." + key[FormerSidebarKeyPrefix.Length..] : key;

    private static bool IsAllowedKey(string key) => ExactKeys.Contains(key) ||
        key.StartsWith("rax-translations:drafts:1:", StringComparison.Ordinal) ||
        key.StartsWith("rax-translations:review-drafts:1:", StringComparison.Ordinal);

    private static byte[] ReadBounded(string path)
    {
        FileInfo info = new(path);
        if (info.Length > MaximumBytes) throw new InvalidDataException("The local editor-state record exceeds its size limit.");
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length > MaximumBytes) throw new InvalidDataException("The local editor-state record exceeds its size limit.");
        _ = StrictUtf8.GetString(bytes);
        return bytes;
    }

    private static void Quarantine(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            string backup = path + ".corrupt-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
            File.Move(path, backup, false);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static string StatePath() => PathOverride ?? Path.Combine(StateRoot(), "RunicArtifex", "RunicArtifex.Translations.Editor", "editor-state-v1.json");

    private static string? FormerStatePath() =>
        PathOverride is not null ? FormerPathOverride : Path.Combine(StateRoot(), "RunicArtifex", FormerFolder, "editor-state-v1.json");

    private static string StateRoot()
    {
        string root;
        if (OperatingSystem.IsWindows())
        {
            root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }
        else if (OperatingSystem.IsMacOS())
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support");
        }
        else
        {
            root = Environment.GetEnvironmentVariable("XDG_STATE_HOME") ??
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "state");
        }
        if (string.IsNullOrWhiteSpace(root)) throw new InvalidOperationException("The per-user application-data directory is unavailable.");
        return root;
    }
}
