using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using RunicArtifex.Translations.Authoring;
using RunicArtifex.Translations.Compiler;

namespace RunicArtifex.Translations.Tooling;

/// <summary>One source file an interchange import writes: its path in the inputs' coordinates, its bytes before (none for a new file) and after.</summary>
internal sealed record TranslationSourceEdit(string Path, byte[]? OriginalBytes, byte[] Bytes);

/// <summary>
/// Where to add a base-locale message that has no resource yet: its logical segment path (source-root namespace
/// included), the <c>.ramf2</c> file in the inputs' coordinates, and the comment lines that document it.
/// </summary>
internal sealed record TranslationSourceAddition(IReadOnlyList<string> LogicalPath, string File, IReadOnlyList<string> Comments);

/// <summary>
/// Writes imported translations into a project's <c>.ramf2</c> and <c>.mf2</c> sources, as the Translations Editor and
/// <c>rax-translations xliff import</c> do. An existing translation keeps its file, comments and formatting and only
/// its message body changes; a missing one is added beside the base resource: in the target locale's <c>.ramf2</c> file
/// next to the base file, or as the same file name in the target locale's directory for direct <c>.mf2</c> sources.
/// </summary>
internal static class TranslationInterchangeSourceWriter
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Plans the edits for <paramref name="values"/> (key and MF2 pattern) in <paramref name="locale"/>.</summary>
    /// <param name="root">The directory that relative source paths resolve against.</param>
    /// <param name="project">rax.json, with a path in the same coordinates as the sources.</param>
    /// <param name="sources">Every <c>.ramf2</c> and <c>.mf2</c> source of the project.</param>
    /// <param name="compilation">The successful compilation of exactly these sources.</param>
    internal static IReadOnlyList<TranslationSourceEdit> Plan(
        string root,
        TranslationSource project,
        IReadOnlyList<TranslationSource> sources,
        Ramf2ProjectCompilation compilation,
        string locale,
        IEnumerable<KeyValuePair<string, string>> values,
        CancellationToken cancellationToken = default) =>
        Plan(root, project, sources, compilation, locale, values, null, cancellationToken);

    /// <summary>Plans the edits as <see cref="Plan(string, TranslationSource, IReadOnlyList{TranslationSource}, Ramf2ProjectCompilation, string, IEnumerable{KeyValuePair{string, string}}, CancellationToken)"/> does, adding new base-locale messages.</summary>
    /// <param name="additions">
    /// For an import into the base locale: where to add each key that has no base resource yet. Without an entry, a key
    /// without a base resource is an error, as it is for every other locale. With additions, the values are written
    /// in the order given (an import keeps its source order); without, in key order.
    /// </param>
    internal static IReadOnlyList<TranslationSourceEdit> Plan(
        string root,
        TranslationSource project,
        IReadOnlyList<TranslationSource> sources,
        Ramf2ProjectCompilation compilation,
        string locale,
        IEnumerable<KeyValuePair<string, string>> values,
        IReadOnlyDictionary<string, TranslationSourceAddition>? additions,
        CancellationToken cancellationToken = default)
    {
        Ramf2ProjectV5 compiled = compilation.Project ?? throw new TranslationAuthoringException("The RAMF2 v5 project is unavailable.");
        Ramf2LocaleV5 target = compiled.Locales.SingleOrDefault(item => string.Equals(item.Tag, locale, StringComparison.Ordinal))
            ?? throw new TranslationAuthoringException("The catalog does not declare the locale '" + locale + "'.");
        Ramf2LocaleV5 baseLocale = compiled.Locales.Single(item => string.Equals(item.Tag, compiled.DefaultLocale, StringComparison.Ordinal));
        var targetByKey = target.DirectResources.ToDictionary(static resource => resource.Key, StringComparer.Ordinal);
        var baseByKey = baseLocale.DirectResources.ToDictionary(static resource => resource.Key, StringComparer.Ordinal);
        var originals = sources.ToDictionary(static source => source.Path, static source => source.GetUtf8Bytes(), StringComparer.Ordinal);
        var ramf2Sources = sources
            .Where(static source => source.Path.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(static source => source.Path, static source => source.GetUtf8Bytes(), StringComparer.Ordinal);
        Ramf2Workspace? workspace = null;
        var direct = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);

        foreach ((string key, string pattern) in additions is null ? values.OrderBy(static pair => pair.Key, StringComparer.Ordinal) : values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? existingPath = targetByKey.TryGetValue(key, out Ramf2TranslationV5? existing) ? existing.SourceLocation.Path : null;
            if (existingPath is null && !baseByKey.ContainsKey(key) && additions is not null &&
                string.Equals(locale, compiled.DefaultLocale, StringComparison.Ordinal) &&
                additions.TryGetValue(key, out TranslationSourceAddition? addition))
            {
                workspace ??= new Ramf2Workspace(
                    root,
                    project,
                    ramf2Sources.Select(static pair => new TranslationSource(pair.Key, pair.Value)),
                    cancellationToken);
                string file = addition.File.Replace('\\', '/');
                if (!file.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(Path.GetFileNameWithoutExtension(file), locale, StringComparison.OrdinalIgnoreCase))
                    throw new TranslationAuthoringException("A base-locale message is added to the file '" + locale + ".ramf2', not '" + file + "'.");
                string[] localPath = workspace.LocalPath(file, addition.LogicalPath).ToArray();
                ramf2Sources[file] = Ramf2ResourceWriter.InsertMessage(
                    new TranslationSource(file, ramf2Sources.GetValueOrDefault(file, [])), localPath, pattern, addition.Comments);
                continue;
            }
            Ramf2TranslationV5 source = baseByKey.TryGetValue(key, out Ramf2TranslationV5? found) ? found
                : throw new TranslationAuthoringException("The imported key '" + key + "' has no base-locale resource.");
            bool isDirect = (existingPath ?? source.SourceLocation.Path).EndsWith(".mf2", StringComparison.OrdinalIgnoreCase);
            if (isDirect)
            {
                direct[existingPath ?? DirectTargetPath(source.SourceLocation.Path, compiled.DefaultLocale, locale)] = StrictUtf8.GetBytes(pattern + "\n");
                continue;
            }
            workspace ??= new Ramf2Workspace(
                root,
                project,
                ramf2Sources.Select(static pair => new TranslationSource(pair.Key, pair.Value)),
                cancellationToken);
            ApplyRamf2Value(workspace, ramf2Sources, locale, key, pattern);
        }

        var edits = new List<TranslationSourceEdit>();
        foreach ((string path, byte[] bytes) in ramf2Sources.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            byte[]? original = originals.GetValueOrDefault(path);
            if (original is not null && original.AsSpan().SequenceEqual(bytes)) continue;
            edits.Add(new TranslationSourceEdit(path, original, bytes));
        }
        foreach ((string path, byte[] bytes) in direct)
        {
            byte[]? original = originals.GetValueOrDefault(path);
            if (original is not null && original.AsSpan().SequenceEqual(bytes)) continue;
            edits.Add(new TranslationSourceEdit(path, original, bytes));
        }
        return edits.OrderBy(static edit => edit.Path, StringComparer.Ordinal).ToArray();
    }

    /// <summary>The sources with the edits applied, in path order.</summary>
    internal static IReadOnlyList<TranslationSource> Apply(IReadOnlyList<TranslationSource> sources, IReadOnlyList<TranslationSourceEdit> edits)
    {
        var result = sources.ToDictionary(static source => source.Path, static source => source.GetUtf8Bytes(), StringComparer.Ordinal);
        foreach (TranslationSourceEdit edit in edits) result[edit.Path] = edit.Bytes;
        return result.OrderBy(static pair => pair.Key, StringComparer.Ordinal).Select(static pair => new TranslationSource(pair.Key, pair.Value)).ToArray();
    }

    // A direct MF2 translation keeps the base file's name in the target locale's directory: <root>/en/greeting.mf2
    // becomes <root>/de/greeting.mf2.
    private static string DirectTargetPath(string basePath, string baseLocale, string locale)
    {
        string normalized = basePath.Replace('\\', '/');
        int file = normalized.LastIndexOf('/');
        string directory = file < 0 ? string.Empty : normalized[..file];
        int parent = directory.LastIndexOf('/');
        string localeDirectory = parent < 0 ? directory : directory[(parent + 1)..];
        if (file < 0 || !string.Equals(localeDirectory, baseLocale, StringComparison.OrdinalIgnoreCase))
            throw new TranslationAuthoringException("Direct MF2 resources require a locale directory and physical message filename.");
        return (parent < 0 ? string.Empty : directory[..(parent + 1)]) + locale + normalized[file..];
    }

    private static void ApplyRamf2Value(
        Ramf2Workspace workspace,
        Dictionary<string, byte[]> sources,
        string locale,
        string logicalKey,
        string value)
    {
        string[] logicalPath = logicalKey.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (logicalPath.Length == 0)
            throw new TranslationAuthoringException("An imported RAMF2 key is empty.");

        // Prefer the target locale's existing declaration. This keeps its
        // physical file, comments, and formatting intact while changing only
        // the message body.
        foreach (Ramf2ResourceDocument document in workspace.Documents
            .Where(document => string.Equals(Path.GetFileNameWithoutExtension(document.Source.Path), locale, StringComparison.OrdinalIgnoreCase)))
        {
            Ramf2ResourceNode? node = document.Nodes.FirstOrDefault(node =>
                !node.IsGroup && string.Equals(string.Join('_', workspace.LogicalPath(document.Source.Path, node)), logicalKey, StringComparison.Ordinal));
            if (node is null) continue;
            sources[document.Source.Path] = Ramf2ResourceWriter.SetMessage(
                new TranslationSource(document.Source.Path, sources[document.Source.Path]), node.Key, value);
            return;
        }

        // A missing target translation follows the base resource's namespace
        // and mount. Replace only the locale file name, then use the writer's
        // explicit path operation; never synthesize a legacy .mf2 path.
        Ramf2ResourceDocument? baseDocument = workspace.Documents
            .Where(document => string.Equals(Path.GetFileNameWithoutExtension(document.Source.Path), workspace.BaseLocale, StringComparison.OrdinalIgnoreCase))
            .FirstOrDefault(document => document.Nodes.Any(node =>
                !node.IsGroup && string.Equals(string.Join('_', workspace.LogicalPath(document.Source.Path, node)), logicalKey, StringComparison.Ordinal)));
        IReadOnlyList<string> resolvedLogicalPath = logicalPath;
        string targetPath;
        if (baseDocument is not null)
        {
            Ramf2ResourceNode node = baseDocument.Nodes.First(node =>
                !node.IsGroup && string.Equals(string.Join('_', workspace.LogicalPath(baseDocument.Source.Path, node)), logicalKey, StringComparison.Ordinal));
            resolvedLogicalPath = workspace.LogicalPath(baseDocument.Source.Path, node);
            targetPath = Path.Combine(Path.GetDirectoryName(baseDocument.Source.Path) ?? string.Empty, locale + ".ramf2").Replace('\\', '/');
        }
        else
        {
            targetPath = locale + ".ramf2";
        }

        byte[] existing = sources.GetValueOrDefault(targetPath, []);
        string[] localPath = workspace.LocalPath(targetPath, resolvedLogicalPath).ToArray();
        sources[targetPath] = Ramf2ResourceWriter.InsertMessage(
            new TranslationSource(targetPath, existing), localPath, value);
    }
}
