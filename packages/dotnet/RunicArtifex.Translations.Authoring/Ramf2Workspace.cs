using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler;

namespace RunicArtifex.Translations.Authoring;

/// <summary>A semantic variable occurrence with an extracted-message location and its physical resource map.</summary>
internal sealed record Ramf2VariableReference(Ramf2ResourceDocument Document, Ramf2ResourceNode Resource, TextSourceLocation Location, bool IsDeclaration);

/// <summary>A revisioned catalog of disk snapshots or unsaved buffers. Only affected physical files are reparsed.</summary>
internal sealed class Ramf2Workspace
{
    private readonly CancellationToken _cancellationToken;
    private readonly string _root;
    private readonly string _baseLocale;
    private readonly TranslationSource _project;
    private readonly string _projectDirectory;
    private readonly List<(string Root, string[] Prefix)> _mounts = new();
    private readonly bool _hasMounts;
    private readonly bool _direct;
    private readonly Dictionary<string, TranslationSource> _sources;
    private readonly Dictionary<string, Ramf2ResourceDocument> _syntax = new(StringComparer.Ordinal);
    private readonly Ramf2WorkspaceCache? _cache;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    public Ramf2Workspace(string root, TranslationSource project, IEnumerable<TranslationSource> sources) : this(root, project, sources, CancellationToken.None) { }
    public Ramf2Workspace(string root, TranslationSource project, IEnumerable<TranslationSource> sources, CancellationToken cancellationToken)
        : this(root, project, sources, null, cancellationToken) { }
    internal Ramf2Workspace(string root, TranslationSource project, IEnumerable<TranslationSource> sources, Ramf2WorkspaceCache? cache, CancellationToken cancellationToken)
    {
        _cancellationToken = cancellationToken; cancellationToken.ThrowIfCancellationRequested();
        _root = Path.GetFullPath(root); _project = project; _cache = cache;
        _projectDirectory = Path.GetDirectoryName(Path.GetFullPath(_project.Path, _root))!;
        using var config = JsonDocument.Parse(Utf8Bom.Skip(_project.GetUtf8Bytes()));
        // An unsaved or hand-edited rax.json may be malformed. Construction
        // stays tolerant so Validate() can report the compiler's located
        // diagnostics (for example "Missing required member 'namespace'")
        // instead of failing here with a raw dictionary or JSON access error.
        JsonElement settings = config.RootElement;
        bool isObject = settings.ValueKind == JsonValueKind.Object;
        _baseLocale = isObject && settings.TryGetProperty("baseLocale", out var baseLocale) && baseLocale.ValueKind == JsonValueKind.String
            ? baseLocale.GetString()! : "";
        JsonElement mounts = default;
        _hasMounts = isObject && settings.TryGetProperty("sourceRoots", out mounts);
        if (_hasMounts)
        {
            if (mounts.ValueKind == JsonValueKind.Array)
                foreach (var mount in mounts.EnumerateArray())
                {
                    // Rename addresses mounts by their position among object
                    // entries, so every object keeps a slot. An entry without a
                    // string path owns no files (empty root); one without a
                    // namespace array contributes no namespace segments.
                    if (mount.ValueKind != JsonValueKind.Object) continue;
                    string mountRoot = mount.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(path.GetString())
                        ? Path.GetFullPath(path.GetString()!, _projectDirectory) : "";
                    string[] prefix = mount.TryGetProperty("namespace", out var ns) && ns.ValueKind == JsonValueKind.Array
                        ? ns.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : "").ToArray()
                        : Array.Empty<string>();
                    _mounts.Add((mountRoot, prefix));
                }
        }
        else _mounts.Add((_projectDirectory, Array.Empty<string>()));
        _sources = sources.ToDictionary(s => s.Path, StringComparer.Ordinal);
        _direct = _sources.Values.Any(source => source.Path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase));
        // Each file is read on its own, in parallel; the documents are added in source order.
        TranslationSource[] resources = _sources.Values.Where(source => source.Path.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase) || source.Path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase)).ToArray();
        Ramf2ResourceDocument[] documents = CompilerParallel.Map(resources.Length, index => cache?.Read(_project.Path, resources[index], cancellationToken) ?? (resources[index].Path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase)
            ? Ramf2ResourceReader.ReadDirect(resources[index], cancellationToken: _cancellationToken)
            : Ramf2ResourceReader.Read(resources[index], cancellationToken: _cancellationToken)), cancellationToken);
        for (int index = 0; index < resources.Length; index++) _syntax.Add(resources[index].Path, documents[index]);
    }
    public IReadOnlyList<Ramf2ResourceDocument> Documents => _syntax.Values.OrderBy(d => d.Source.Path, StringComparer.Ordinal).ToArray();
    public string BaseLocale => _baseLocale;
    public string Revision(string path) => Hash(_sources[path].GetUtf8Bytes());
    public void Update(string path, byte[] content, string expectedRevision)
    {
        if (Revision(path) != expectedRevision) throw new TranslationAuthoringException("The resource buffer revision changed.");
        var source = new TranslationSource(path, content); _sources[path] = source;
        _syntax[path] = path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase)
            ? Ramf2ResourceReader.ReadDirect(source, cancellationToken: _cancellationToken)
            : Ramf2ResourceReader.Read(source, cancellationToken: _cancellationToken);
    }
    public Ramf2LanguageService LanguageService => Ramf2LanguageService.Create(_project, _cancellationToken);
    /// <summary>Completes syntax using the base message as the functional-slot authority.</summary>
    public IReadOnlyList<Ramf2Completion> Complete(string path, string key, int byteOffset)
    {
        var origin = _syntax[path].Nodes.Single(node => !node.IsGroup && node.Key == key);
        var logical = LogicalPath(path, origin);
        var baseMessage = Documents.Where(document => string.Equals(Locale(document.Source.Path), _baseLocale, StringComparison.OrdinalIgnoreCase))
            .SelectMany(document => document.Nodes.Where(node => !node.IsGroup && LogicalPath(document.Source.Path, node).SequenceEqual(logical, StringComparer.Ordinal))).FirstOrDefault();
        return LanguageService.Complete(origin.MessageSyntax, byteOffset, baseMessage?.MessageSyntax);
    }
    /// <summary>
    /// Compiles the catalog. A workspace of a <see cref="Ramf2WorkspaceCache"/> validates through its project's session, which
    /// reuses the work of earlier validations; the result is the same either way.
    /// </summary>
    internal Ramf2ProjectCompilation Validate() => Session is { } session
        ? session.Validate(_project, _sources.Values, _cancellationToken).Compilation
        : TranslationCompiler.CompileRamf2ProjectV5(_project, _sources.Values, null, _cancellationToken);

    /// <summary>The validation session of this workspace's project, when the workspace comes from a <see cref="Ramf2WorkspaceCache"/>.</summary>
    internal TranslationValidationSession? Session => _cache?.Session(_project.Path);

    /// <summary>The rax.json source this workspace compiles.</summary>
    internal TranslationSource ProjectSource => _project;

    /// <summary>The message sources this workspace compiles (open buffers included).</summary>
    internal IReadOnlyCollection<TranslationSource> Sources => _sources.Values;

    /// <summary>Finds locals in one message, or caller inputs across translations of the same logical resource.</summary>
    public IReadOnlyList<Ramf2VariableReference> VariableReferences(string path, string key, string name)
    {
        var origin = _syntax[path].Nodes.Single(n => !n.IsGroup && n.Key == key);
        if (origin.MessageSyntax!.VariableReferences(name).Count == 0) return Array.Empty<Ramf2VariableReference>();
        bool local = origin.MessageSyntax.Declarations.Any(d => d.Kind == "local" && d.Name == name);
        var logical = LogicalPath(path, origin);
        var result = new List<Ramf2VariableReference>();
        foreach (var document in Documents)
        foreach (var resource in document.Nodes.Where(n => !n.IsGroup))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (local ? document.Source.Path != path || resource.Key != key : !LogicalPath(document.Source.Path, resource).SequenceEqual(logical, StringComparer.Ordinal)) continue;
            var syntax = resource.MessageSyntax!;
            // The same spelling can name a translation-local value rather than this caller input.
            if (!local && syntax.Declarations.Any(d => d.Kind == "local" && d.Name == name)) continue;
            var declarations = syntax.Declarations.Where(d => d.Name == name).Select(d => d.NameLocation.StartByte).ToHashSet();
            foreach (var location in syntax.VariableReferences(name))
                result.Add(new Ramf2VariableReference(document, resource, location, declarations.Contains(location.StartByte)));
        }
        return result.AsReadOnly();
    }

    public TranslationWorkspaceTransactionPlan CreateResource(string path, IReadOnlyList<string> logicalPath, string message)
    {
        var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        if (_direct)
        {
            (string Root, string[] Prefix) mount = Mount(path);
            string name = DirectName(mount, logicalPath);
            foreach (string locale in Documents
                .Where(document => Mount(document.Source.Path).Root == mount.Root)
                .Select(document => Locale(document.Source.Path))
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string localeDirectory = _sources.Values
                    .Where(source => Mount(source.Path).Root == mount.Root &&
                        string.Equals(Locale(source.Path), locale, StringComparison.OrdinalIgnoreCase))
                    .Select(source => source.Path)
                    .Select(Path.GetDirectoryName).First()!;
                string target = Path.Combine(localeDirectory, name + ".mf2").Replace('\\', '/');
                if (_sources.ContainsKey(target)) throw new TranslationAuthoringException("The resource path already exists.");
                changes[target] = Utf8.GetBytes(message);
            }
            return Plan(changes);
        }
        // A catalog key is complete only when every locale receives a direct
        // resource.  Updating just the selected base document creates a plan
        // the compiler correctly rejects as an incomplete catalog.
        foreach (Ramf2ResourceDocument document in Documents)
        {
            IReadOnlyList<string> local;
            try { local = LocalPath(document.Source.Path, logicalPath); }
            catch (TranslationAuthoringException) { continue; }
            changes[document.Source.Path] = Ramf2ResourceWriter.InsertMessage(document.Source, local, message);
        }
        if (changes.Count == 0)
        {
            var source = _sources.TryGetValue(path, out var existing) ? existing : new TranslationSource(path, Array.Empty<byte>());
            changes[path] = Ramf2ResourceWriter.InsertMessage(source, LocalPath(path, logicalPath), message);
        }
        return Plan(changes);
    }
    /// <summary>Deletes, duplicates or moves a message across its locale resources while retaining attached metadata.</summary>
    public TranslationWorkspaceTransactionPlan MutateResource(IReadOnlyList<string> logicalPath, IReadOnlyList<string>? targetPath, bool duplicate = false)
    {
        var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        if (_direct)
        {
            TranslationSource[] matching = Documents.Where(document =>
                LogicalPath(document.Source.Path, document.Nodes.Single()).SequenceEqual(logicalPath, StringComparer.Ordinal))
                .Select(document => _sources[document.Source.Path]).ToArray();
            foreach (TranslationSource source in matching)
            {
                if (targetPath is not null)
                {
                    string name = DirectName(Mount(source.Path), targetPath);
                    string target = Path.Combine(Path.GetDirectoryName(source.Path) ?? string.Empty, name + ".mf2").Replace('\\', '/');
                    if (_sources.ContainsKey(target) || changes.ContainsKey(target)) throw new TranslationAuthoringException("The resource path already exists.");
                    changes[target] = source.GetUtf8Bytes();
                }
                if (!duplicate) changes[source.Path] = null;
            }
            if (changes.Count == 0) throw new TranslationAuthoringException("No matching message was found.");
            UpdateSlotKeys(changes, new Dictionary<string, string?> {
                [string.Join('_', logicalPath)] = targetPath is null ? null : string.Join('_', targetPath),
            }, duplicate);
            return Plan(changes);
        }
        foreach (var document in Documents)
        {
            var node = document.Nodes.SingleOrDefault(n => !n.IsGroup && LogicalPath(document.Source.Path, n).SequenceEqual(logicalPath, StringComparer.Ordinal));
            if (node is null) continue;
            byte[] bytes = document.Source.GetUtf8Bytes();
            if (!duplicate) bytes = Ramf2ResourceWriter.Replace(bytes, [(node.Location.StartByte, node.Location.LengthBytes, Array.Empty<byte>())]);
            if (targetPath is not null)
            {
                var local = LocalPath(document.Source.Path, targetPath);
                var source = new TranslationSource(document.Source.Path, bytes);
                bytes = Ramf2ResourceWriter.AddMessage(source, local, node.Message!);
                var added = Ramf2ResourceReader.Read(new TranslationSource(source.Path, bytes)).Nodes.Single(n => !n.IsGroup && n.Path.SequenceEqual(local, StringComparer.Ordinal));
                string newline = Utf8.GetString(bytes).Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
                string indent = new(' ', added.NameLocation.Column - 1);
                string metadata = string.Concat(node.Comments.Select(value => indent + "# " + value + newline).Concat(node.Properties.Select(value => indent + "@" + value + newline)));
                if (metadata.Length != 0) bytes = Ramf2ResourceWriter.Replace(bytes, [(added.Location.StartByte, 0, Utf8.GetBytes(metadata))]);
            }
            changes[document.Source.Path] = bytes;
        }
        if (changes.Count == 0) throw new TranslationAuthoringException("No matching message was found.");
        UpdateSlotKeys(changes, new Dictionary<string, string?> { [string.Join('_', logicalPath)] = targetPath is null ? null : string.Join('_', targetPath) }, duplicate);
        return Plan(changes);
    }

    /// <summary>Renames an explicit slot across a resource's locales and conditional slot contract.</summary>
    public TranslationWorkspaceTransactionPlan RenameSlot(string path, string key, string name, string newName)
    {
        var origin = _syntax[path].Nodes.Single(node => !node.IsGroup && node.Key == key);
        var logical = LogicalPath(path, origin);
        var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var document in Documents)
        foreach (var node in document.Nodes.Where(node => !node.IsGroup && LogicalPath(document.Source.Path, node).SequenceEqual(logical, StringComparer.Ordinal)))
        {
            byte[] edited = Ramf2ResourceWriter.RenameSlot(document.Source, node.Key, name, newName, _project);
            if (!edited.SequenceEqual(document.Source.GetUtf8Bytes())) changes[document.Source.Path] = edited;
        }
        if (changes.Count == 0) throw new TranslationAuthoringException("No explicit functional slot was found. Implicit slots must be made explicit before renaming.");
        JsonObject config = ProjectObject(_project.GetUtf8Bytes());
        // Each level is type-checked: indexing a JsonArray or JsonValue by name
        // throws, and markup or slots may be mistyped in a hand-edited manifest.
        if (config["markup"] is JsonObject markup && markup["slots"] is JsonObject slotContracts &&
            slotContracts[string.Join('_', logical)] is JsonObject slots && slots.TryGetPropertyValue(name, out var bounds))
        {
            if (slots.ContainsKey(newName)) throw new TranslationAuthoringException("The target slot contract already exists.");
            slots[newName] = bounds?.DeepClone(); slots.Remove(name);
            changes[_project.Path] = Utf8.GetBytes(config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
        return Plan(changes);
    }

    /// <summary>Renames a caller input in resource sources; application call sites are a separate cross-language edit.</summary>
    public TranslationWorkspaceTransactionPlan RenameInput(string path, string key, string name, string newName)
    {
        var origin = _syntax[path].Nodes.Single(n => !n.IsGroup && n.Key == key);
        if (origin.MessageSyntax!.Declarations.Any(d => d.Kind == "local" && d.Name == name)) throw new TranslationAuthoringException("Use local rename for a message-local variable.");
        var references = VariableReferences(path, key, name);
        if (references.Count == 0) throw new TranslationAuthoringException("No matching input was found.");
        var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var resource in references.Select(reference => (reference.Document, reference.Resource)).Distinct())
            changes[resource.Document.Source.Path] = Ramf2ResourceWriter.RenameInput(resource.Document.Source, resource.Resource.Key, name, newName);
        return Plan(changes);
    }

    public TranslationWorkspaceTransactionPlan RenameLocal(string path, string key, string name, string newName) =>
        Plan(new Dictionary<string, byte[]?>(StringComparer.Ordinal) { [path] = Ramf2ResourceWriter.RenameLocal(_sources[path], key, name, newName) });

    public TranslationWorkspaceTransactionPlan Rename(IReadOnlyList<string> logicalPath, string newName)
    {
        if (logicalPath.Count == 0 || !System.Text.RegularExpressions.Regex.IsMatch(newName, "^[A-Za-z_][A-Za-z0-9_]*$")) throw new TranslationAuthoringException("A resource path and identifier are required.");
        if (_direct) return MutateResource(logicalPath, logicalPath.Take(logicalPath.Count - 1).Append(newName).ToArray());
        var changes = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var renamedMounts = _mounts.Select((mount, index) => (mount, index))
            .Where(item => logicalPath.Count <= item.mount.Prefix.Length && item.mount.Prefix.Take(logicalPath.Count).SequenceEqual(logicalPath, StringComparer.Ordinal)).Select(item => item.index).ToHashSet();
        if (_hasMounts && renamedMounts.Count > 0)
        {
            byte[] bytes = _project.GetUtf8Bytes(); int bom = Utf8Bom.Length(bytes); var reader = new Utf8JsonReader(bytes.AsSpan(bom));
            var edits = new List<(int, int, byte[])>(); int mountIndex = -1, segment = -1; bool roots = false, ns = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1) roots = reader.ValueTextEquals("sourceRoots");
                if (!roots) continue;
                if (reader.TokenType == JsonTokenType.StartObject && reader.CurrentDepth == 2) { mountIndex++; ns = false; }
                if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 3) { ns = reader.ValueTextEquals("namespace"); segment = -1; }
                if (ns && reader.TokenType == JsonTokenType.String && reader.CurrentDepth == 4)
                {
                    segment++;
                    if (renamedMounts.Contains(mountIndex) && segment == logicalPath.Count - 1)
                        edits.Add((bom + (int)reader.TokenStartIndex, (int)(reader.BytesConsumed - reader.TokenStartIndex), Ramf2ResourceWriter.JsonStringUtf8(newName)));
                }
            }
            changes[_project.Path] = Ramf2ResourceWriter.Replace(bytes, edits);
        }
        foreach (var source in _sources.Values)
        {
            string[] prefix = Prefix(source.Path);
            if (!prefix.Take(Math.Min(prefix.Length, logicalPath.Count)).SequenceEqual(logicalPath.Take(Math.Min(prefix.Length, logicalPath.Count)), StringComparer.Ordinal)) continue;
            if (logicalPath.Count <= prefix.Length)
            {
                var mount = Mount(source.Path);
                if (logicalPath.Count <= mount.Prefix.Length) continue; // The namespace is edited in rax.json.
                string[] directories = prefix.Skip(mount.Prefix.Length).ToArray(); directories[logicalPath.Count - mount.Prefix.Length - 1] = newName;
                string target = Path.Combine(mount.Root, Path.Combine(directories), Path.GetFileName(source.Path));
                if (!Path.IsPathRooted(source.Path)) target = Path.GetRelativePath(_root, target).Replace('\\', '/');
                changes.Add(source.Path, null); Add(target, source.GetUtf8Bytes());
            }
            else
            {
                string[] local = logicalPath.Skip(prefix.Length).ToArray();
                if (_syntax[source.Path].Nodes.Any(n => n.Path.SequenceEqual(local, StringComparer.Ordinal)))
                    changes[source.Path] = Ramf2ResourceWriter.Rename(source, local, newName);
            }
        }
        if (changes.Count == 0) throw new TranslationAuthoringException("No matching logical resource path.");
        var keyChanges = Documents.SelectMany(document => document.Nodes.Where(node => !node.IsGroup).Select(node => LogicalPath(document.Source.Path, node)))
            .Where(path => path.Count >= logicalPath.Count && path.Take(logicalPath.Count).SequenceEqual(logicalPath, StringComparer.Ordinal))
            .GroupBy(path => string.Join('_', path), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (string?)string.Join('_', group.First().Select((segment, index) => index == logicalPath.Count - 1 ? newName : segment)), StringComparer.Ordinal);
        UpdateSlotKeys(changes, keyChanges, false);
        return Plan(changes);
        void Add(string target, byte[] bytes) { if (_sources.ContainsKey(target) || !changes.TryAdd(target, bytes)) throw new TranslationAuthoringException("Rename destination exists."); }
    }

    /// <summary>Moves a complete physical group into its matching directory, retaining attached documentation.</summary>
    public TranslationWorkspaceTransactionPlan Extract(string sourcePath, IReadOnlyList<string> localGroup)
    {
        if (_direct) throw new TranslationAuthoringException("Direct MF2 resources do not contain extractable groups.");
        TranslationSource source = _sources[sourcePath];
        var document = Ramf2ResourceWriter.Require(source);
        var group = document.Nodes.Single(n => n.IsGroup && n.Path.SequenceEqual(localGroup, StringComparer.Ordinal));
        string destination = (Path.GetDirectoryName(sourcePath)?.Replace('\\', '/') is { Length: > 0 } directory ? directory + "/" : "") + string.Join('/', localGroup) + "/" + Path.GetFileName(sourcePath);
        if (_sources.ContainsKey(destination)) throw new TranslationAuthoringException("Extract destination already exists.");
        byte[] raw = source.GetUtf8Bytes();
        int openingEnd = Array.IndexOf(raw, (byte)'\n', group.NameLocation.StartByte);
        int closingStart = group.Location.StartByte + group.Location.LengthBytes;
        while (closingStart > openingEnd && raw[closingStart - 1] is 10 or 13) closingStart--;
        while (closingStart > openingEnd && raw[closingStart - 1] != 10) closingStart--;
        string body = Utf8.GetString(raw.AsSpan(openingEnd + 1, closingStart - openingEnd - 1));
        string[] lines = body.Split('\n'); int margin = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart(' ').Length).DefaultIfEmpty(0).Min();
        string extracted = string.Join('\n', lines.Select(l => l.Substring(Math.Min(margin, l.Length - l.TrimStart(' ').Length))));
        // Keep the authoritative documented group declaration; the extracted file reopens it.
        bool documented = group.Comments.Count != 0 || group.Properties.Count != 0;
        int removeStart = documented ? openingEnd + 1 : group.Location.StartByte;
        int removeLength = documented ? closingStart - removeStart : group.Location.LengthBytes;
        return Plan(new Dictionary<string, byte[]?>(StringComparer.Ordinal) {
            [sourcePath] = Ramf2ResourceWriter.Replace(raw, [(removeStart, removeLength, Array.Empty<byte>())]),
            [destination] = Utf8.GetBytes(extracted),
        });
    }

    public TranslationWorkspaceTransactionPlan Inline(string sourcePath, string destinationPath)
    {
        if (_direct) throw new TranslationAuthoringException("Direct MF2 resources do not contain inlineable groups.");
        string[] sourcePrefix = Prefix(sourcePath), targetPrefix = Prefix(destinationPath);
        if (sourcePrefix.Length <= targetPrefix.Length || !sourcePrefix.Take(targetPrefix.Length).SequenceEqual(targetPrefix, StringComparer.Ordinal) || Path.GetFileName(sourcePath) != Path.GetFileName(destinationPath))
            throw new TranslationAuthoringException("Inline destination must be an ancestor resource for the same locale.");
        Ramf2ResourceWriter.Require(_sources[sourcePath]);
        string[] groups = sourcePrefix.Skip(targetPrefix.Length).ToArray();
        var result = new StringBuilder(_sources.TryGetValue(destinationPath, out var target) ? Utf8.GetString(target.GetUtf8Bytes()).TrimEnd('\r', '\n') + "\n" : "");
        for (int i = 0; i < groups.Length; i++) result.Append(' ', i * 2).Append(groups[i]).Append(" {\n");
        string body = Utf8.GetString(_sources[sourcePath].GetUtf8Bytes());
        foreach (string line in body.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n')) result.Append(' ', groups.Length * 2).Append(line).Append('\n');
        for (int i = groups.Length - 1; i >= 0; i--) result.Append(' ', i * 2).Append("}\n");
        return Plan(new Dictionary<string, byte[]?>(StringComparer.Ordinal) { [sourcePath] = null, [destinationPath] = Utf8.GetBytes(result.ToString()) });
    }

    public TranslationWorkspaceTransactionPlan Format(string path) => Plan(new Dictionary<string, byte[]?>(StringComparer.Ordinal) { [path] = Ramf2ResourceWriter.Format(_sources[path]) });

    // Configuration edits rewrite rax.json as a JSON object. A malformed or
    // non-object manifest (for example an unsaved array) is refused with the
    // same wording as the compiler diagnostic instead of a raw JSON error.
    private static JsonObject ProjectObject(byte[] bytes)
    {
        JsonNode? node;
        try { node = JsonNode.Parse(Utf8Bom.Skip(bytes).Span); }
        catch (JsonException exception) { throw new TranslationAuthoringException("rax.json is malformed.", exception); }
        return node as JsonObject ?? throw new TranslationAuthoringException("The Translations project root must be an object.");
    }

    private void UpdateSlotKeys(Dictionary<string, byte[]?> changes, IReadOnlyDictionary<string, string?> keys, bool duplicate)
    {
        byte[] bytes = changes.GetValueOrDefault(_project.Path) ?? _project.GetUtf8Bytes();
        JsonObject config = ProjectObject(bytes);
        if (config["markup"] is not JsonObject markupContracts || markupContracts["slots"] is not JsonObject slots) return;
        bool changed = false;
        foreach (var pair in keys)
        {
            if (pair.Key == pair.Value || !slots.TryGetPropertyValue(pair.Key, out var value)) continue;
            if (pair.Value is not null)
            {
                if (slots.ContainsKey(pair.Value)) throw new TranslationAuthoringException("The target resource already has a slot contract.");
                slots.Add(pair.Value, value?.DeepClone());
            }
            if (!duplicate) slots.Remove(pair.Key);
            changed = true;
        }
        if (!changed) return;
        int bom = Utf8Bom.Length(bytes); var reader = new Utf8JsonReader(bytes.AsSpan(bom)); bool markup = false;
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName) continue;
            if (reader.CurrentDepth == 1) markup = reader.ValueTextEquals("markup");
            if (!markup || reader.CurrentDepth != 2 || !reader.ValueTextEquals("slots")) continue;
            reader.Read(); int start = (int)reader.TokenStartIndex; reader.Skip();
            changes[_project.Path] = Ramf2ResourceWriter.Replace(bytes, [(bom + start, (int)reader.BytesConsumed - start, Utf8.GetBytes(slots.ToJsonString()))]);
            return;
        }
    }

    private TranslationWorkspaceTransactionPlan Plan(Dictionary<string, byte[]?> changes)
    {
        var sources = new Dictionary<string, TranslationSource>(_sources, StringComparer.Ordinal); TranslationSource project = _project;
        var edits = new List<TranslationWorkspaceEdit>();
        foreach (var change in changes)
        {
            TranslationSource? original = change.Key == _project.Path ? _project : _sources.GetValueOrDefault(change.Key);
            edits.Add(new TranslationWorkspaceEdit(Relative(change.Key), change.Value is null ? TranslationWorkspaceEditKind.Delete : original is null ? TranslationWorkspaceEditKind.Create : TranslationWorkspaceEditKind.Replace,
                original is null ? null : Hash(original.GetUtf8Bytes()), change.Value));
            if (change.Key == _project.Path) project = new TranslationSource(change.Key, change.Value!);
            else if (change.Value is null) sources.Remove(change.Key);
            else if (change.Key.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase) || change.Key.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase)) sources[change.Key] = new TranslationSource(change.Key, change.Value);
        }
        // The edited catalog, through the project's session when there is one: only the edited files are compiled again.
        Ramf2ProjectCompilation compilation = Session is { } session
            ? session.Preview(project, sources.Values, _cancellationToken)
            : TranslationCompiler.CompileRamf2ProjectV5(project, sources.Values, null, _cancellationToken);
        if (!compilation.Success) throw new TranslationAuthoringException("The complete edited catalog is invalid: " + string.Join("; ", compilation.Diagnostics.Select(d => d.Message)));
        string catalogId = compilation.Project!.Id;
        return new TranslationWorkspaceTransactionPlan(_root, catalogId, edits.AsReadOnly(), compilation);
    }

    public IReadOnlyList<string> LogicalPath(string path, Ramf2ResourceNode node) =>
        (_direct ? Mount(path).Prefix : Prefix(path)).Concat(node.Path).ToArray();
    public string Locale(string path) => Locale(path, _direct);
    /// <summary>Whether the project's resources are direct MF2 files (locale named by the directory).</summary>
    internal bool IsDirect => _direct;
    /// <summary>The locale of a resource path in a direct or RAMF2 layout, without loading the project.</summary>
    internal static string Locale(string path, bool direct) => direct
        ? Path.GetFileName(Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))) ?? string.Empty
        : Path.GetFileNameWithoutExtension(path);
    /// <summary>Resolves an explicit logical path relative to a physical resource mount.</summary>
    public IReadOnlyList<string> LocalPath(string path, IReadOnlyList<string> logicalPath)
    {
        if (_direct) return [DirectName(Mount(path), logicalPath)];
        string[] prefix = Prefix(path);
        if (logicalPath.Count <= prefix.Length || !logicalPath.Take(prefix.Length).SequenceEqual(prefix, StringComparer.Ordinal))
            throw new TranslationAuthoringException("The resource path is outside the destination namespace.");
        return logicalPath.Skip(prefix.Length).ToArray();
    }
    private static string DirectName((string Root, string[] Prefix) mount, IReadOnlyList<string> logicalPath)
    {
        if (logicalPath.Count != mount.Prefix.Length + 1 ||
            !logicalPath.Take(mount.Prefix.Length).SequenceEqual(mount.Prefix, StringComparer.Ordinal) ||
            !Ramf2ResourceReader.Identifier.IsMatch(logicalPath[^1]))
            throw new TranslationAuthoringException("Direct MF2 resources require one identifier filename within the source-root namespace.");
        return logicalPath[^1];
    }
    private (string Root, string[] Prefix) Mount(string path)
    {
        string physical = Path.GetFullPath(path, _root);
        foreach (var mount in _mounts)
        {
            if (mount.Root.Length == 0) continue; // A malformed mount owns no files.
            if (PathContainment.IsWithin(mount.Root, physical)) return mount;
        }
        throw new TranslationAuthoringException("Resource is outside every configured source root.");
    }
    private string[] Prefix(string path)
    {
        string physical = Path.GetFullPath(path, _root);
        foreach (var mount in _mounts)
        {
            if (mount.Root.Length == 0) continue; // A malformed mount owns no files.
            string relative = Path.GetRelativePath(mount.Root, physical);
            if (!PathContainment.IsWithinRelative(relative)) continue;
            string directory = Path.GetDirectoryName(relative)?.Replace('\\', '/') ?? "";
            return mount.Prefix.Concat(directory.Split('/', StringSplitOptions.RemoveEmptyEntries)).ToArray();
        }
        throw new TranslationAuthoringException("Resource is outside every configured source root.");
    }
    private string Relative(string path)
    {
        return PathContainment.RelativeWithin(_root, Path.GetFullPath(path, _root)) ?? throw new TranslationAuthoringException("An edit escapes the workspace root.");
    }
    private static string Hash(byte[] value) => Convert.ToHexStringLower(SHA256.HashData(value));
}
