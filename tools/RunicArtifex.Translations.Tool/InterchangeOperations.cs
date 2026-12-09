using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RunicArtifex.CommandLine;
using RunicArtifex.Translations.Compiler;
using RunicArtifex.Translations.Internal;
using RunicArtifex.Translations.Tooling;

namespace RunicArtifex.Translations.Tool;

/// <summary>
/// The command line's view of the SDK review file <c>&lt;catalog&gt;.review.json</c> beside rax.json; the file format,
/// staleness (<c>RAXTR0090</c>) and merge rules live in <see cref="TranslationReviewFile"/>, shared with the editor and the
/// language server.
/// </summary>
internal static class ReviewFile
{
    internal const string StaleCode = TranslationReviewFile.StaleCode;
    internal const string InvalidCode = TranslationReviewFile.InvalidCode;

    internal static string PathFor(CompilerInputs inputs, string catalog)
    {
        if (!TranslationReviewFile.IsFileName(catalog))
            throw new ToolUsageException($"the catalog identifier '{catalog}' cannot name a review file.");
        return TranslationReviewFile.PathFor(Path.GetFullPath(inputs.Project.Path, Environment.CurrentDirectory), catalog);
    }

    internal static TranslationInterchangeReview? Read(string path, string catalog) => TranslationReviewFile.Read(path, catalog);

    internal static TranslationInterchangeReview Parse(byte[] bytes, string catalog) => TranslationReviewFile.Parse(bytes, catalog);

    /// <summary>The <c>validate</c> warnings of a project with a review file: stale translations and an unreadable file.</summary>
    internal static IReadOnlyList<TranslationDiagnostic> Check(CompilerInputs inputs, Ramf2ProjectCompilation compilation)
    {
        if (compilation.Project is not { } project) return [];
        string path = PathFor(inputs, project.Id);
        IReadOnlyList<TranslationDiagnostic> overrides = Overrides(inputs);
        if (!File.Exists(path)) return overrides;
        TranslationInterchangeReview review;
        try { review = Read(path, project.Id)!; }
        catch (TranslationInterchangeException exception)
        {
            return [TranslationReviewFile.InvalidDiagnostic(InputFiles.DisplayPath(path, Path.GetFullPath(Environment.CurrentDirectory)), exception), .. overrides];
        }
        return [.. TranslationReviewFile.StaleDiagnostics(compilation, review), .. overrides];
    }

    /// <summary>
    /// The review warnings of the application's overrides of library catalogs: <c>RAXTR0090</c> for an override whose library
    /// text changed since it was written, <c>RAXTR0091</c> for an unreadable override review file; located relative to the
    /// working directory.
    /// </summary>
    internal static IReadOnlyList<TranslationDiagnostic> Overrides(CompilerInputs inputs)
    {
        string current = Path.GetFullPath(Environment.CurrentDirectory);
        return TranslationLibraryCatalog.OverrideReviewDiagnostics(Path.GetFullPath(inputs.Project.Path, current)).Select(diagnostic =>
        {
            TextSourceLocation location = diagnostic.Location;
            return new TranslationDiagnostic(diagnostic.Id, diagnostic.Severity, diagnostic.Message,
                new TextSourceLocation(InputFiles.DisplayPath(location.Path, current), location.StartByte, location.LengthBytes, location.Line, location.Column, location.EndLine, location.EndColumn))
            { MessageKey = diagnostic.MessageKey, Locale = diagnostic.Locale };
        }).ToArray();
    }

    internal static string TranslationReviewStatesText(TranslationReviewState state) => TranslationReviewFile.StateText(state);

    internal static bool TryParseState(string value, out TranslationReviewState state) => TranslationReviewFile.TryParseState(value, out state);
}

/// <summary><c>xliff export</c>, <c>xliff import</c> and <c>review mark</c>.</summary>
internal static class InterchangeOperations
{
    private const int MaximumEntries = 1000;
    private const int MaximumUnitWarnings = 32;

    internal static int Export(string projectPath, string output, IReadOnlyList<string> locales, string? reviewPath, ToolOperationResult result)
    {
        (CompilerInputs inputs, Ramf2ProjectCompilation compilation)? compiled = Compile(projectPath, result);
        if (compiled is not { } project) return 1;
        string catalog = project.compilation.CatalogId!;
        string path = reviewPath is null ? ReviewFile.PathFor(project.inputs, catalog) : Path.GetFullPath(reviewPath, Environment.CurrentDirectory);
        if (reviewPath is not null && !File.Exists(path)) throw new ToolUsageException($"the review file '{reviewPath}' does not exist.");
        TranslationInterchangeReview? review;
        TranslationXliffExportResult export;
        string[] declared = project.compilation.Locales.Where(locale => locale != project.compilation.DefaultLocale).ToArray();
        foreach (string locale in locales)
            if (!declared.Contains(locale, StringComparer.Ordinal))
                throw new ToolUsageException($"--locale {locale} is not a translated locale of catalog '{catalog}' ({string.Join(", ", declared)}).");
        try
        {
            review = ReviewFile.Read(path, catalog);
            // With --locale, only the selected locales' review data is exported, and reported.
            TranslationInterchangeReview? selectedReview = review is null || locales.Count == 0 ? review
                : new TranslationInterchangeReview(catalog, review.Entries.Where(entry => locales.Contains(entry.Locale, StringComparer.Ordinal)));
            export = TranslationInterchange.ExportXliff21(project.compilation, selectedReview);
        }
        catch (TranslationInterchangeException exception) { return Refuse(result, exception, "The XLIFF documents could not be exported; nothing was written."); }

        TranslationXliffDocument[] selected = export.Documents.Where(document => locales.Count == 0 || locales.Contains(document.TargetLocale, StringComparer.Ordinal)).ToArray();
        ArtifactFiles.WriteAtomically(output, selected.Select(document => new ToolArtifact(catalog + "." + document.TargetLocale + ".xliff", document.Bytes.ToArray())).ToArray());

        string currentDirectory = Path.GetFullPath(Environment.CurrentDirectory);
        var documents = selected.Select(document => new TranslationsToolInterchangeDocument(document.TargetLocale,
            Display(Path.Combine(Path.GetFullPath(output, currentDirectory), catalog + "." + document.TargetLocale + ".xliff")),
            project.compilation.Project!.CanonicalMessages.Count)).ToArray();
        IReadOnlyList<TranslationInterchangeLoss> notices = export.Report.Losses;
        int demoted = notices.Count(static loss => loss.Code == "REVIEW-STALE");
        int structured = notices.Where(static loss => loss.Code == "XLIFF21-STRUCTURED-MESSAGE").Select(static loss => loss.Location).Distinct(StringComparer.Ordinal).Count();
        foreach (TranslationsToolInterchangeDocument document in documents)
            result.WriteOutputLine($"wrote {document.Path} ({document.Units} unit(s)).");
        if (structured != 0) result.WriteOutputLine($"{structured} message(s) with markup are exported as translate=\"no\"; translate them in the sources.");
        if (demoted != 0) result.WriteOutputLine($"{demoted} stale approval(s) were exported as needs-review.");
        result.Interchange = new TranslationsToolInterchange("export", catalog)
        {
            Documents = documents,
            Units = new TranslationsToolInterchangeCounts { Total = project.compilation.Project!.CanonicalMessages.Count, Demoted = demoted, Skipped = structured },
            Entries = notices.Where(static loss => loss.Code == "REVIEW-STALE").Select(static loss => new TranslationsToolInterchangeEntry(loss.Location.TrimStart('/'), "demoted", loss.Code, loss.Message) { State = "needs-review" }).Take(MaximumEntries).ToArray(),
            Notices = Notices(notices),
            ReviewFile = review is null ? null : Display(path),
        };
        return 0;
    }

    // A path below the working directory is shown relative to it, any other one in full.
    internal static string Display(string fullPath)
    {
        string current = Path.GetFullPath(Environment.CurrentDirectory);
        return PathContainment.IsWithin(current, fullPath) ? InputFiles.DisplayPath(fullPath, current) : fullPath.Replace('\\', '/');
    }

    internal static int Import(string projectPath, string source, string? policyName, bool writeReview, bool dryRun, ToolOperationResult result, string? failOn = null)
    {
        TranslationSourceChangePolicy policy = policyName switch
        {
            null or "needs-review" => TranslationSourceChangePolicy.NeedsReview,
            "refuse" => TranslationSourceChangePolicy.Refuse,
            _ => throw new ToolUsageException("--source-changed expects needs-review or refuse."),
        };
        bool failOnRefused = failOn switch
        {
            null => false,
            "refused" => true,
            _ => throw new ToolUsageException("--fail-on expects refused."),
        };
        (CompilerInputs inputs, Ramf2ProjectCompilation compilation)? compiled = Compile(projectPath, result);
        if (compiled is not { } project) return 1;
        string catalog = project.compilation.CatalogId!;
        string currentDirectory = Path.GetFullPath(Environment.CurrentDirectory);
        string sourcePath = Path.GetFullPath(source, currentDirectory);
        if (!File.Exists(sourcePath)) throw new ToolUsageException($"the XLIFF document '{source}' does not exist.");
        if (new FileInfo(sourcePath).Length > 8 * 1024 * 1024) throw new ToolUsageException($"the XLIFF document '{source}' exceeds 8 MiB.");
        string reviewPath = ReviewFile.PathFor(project.inputs, catalog);

        TranslationXliffImportResult import;
        TranslationInterchangeReview? existingReview;
        byte[]? existingReviewBytes;
        try
        {
            existingReviewBytes = TranslationReviewFile.ReadBytes(reviewPath);
            import = TranslationInterchange.ImportXliff21(File.ReadAllBytes(sourcePath), project.compilation, new TranslationXliffImportOptions { SourceChangePolicy = policy });
            existingReview = existingReviewBytes is null ? null : ReviewFile.Parse(existingReviewBytes, catalog);
        }
        catch (TranslationInterchangeException exception) { return Refuse(result, exception, "The XLIFF document could not be imported; nothing was written."); }

        TranslationXliffImportPlan plan = TranslationXliffImportPlan.Create(project.compilation, import);
        IReadOnlyDictionary<string, string> values = plan.Values;
        var entries = new List<TranslationsToolInterchangeEntry>();
        int added = plan.Count("added"), changed = plan.Count("changed"), unchanged = plan.Count("unchanged"),
            skipped = plan.Count("skipped"), refused = plan.Count("refused"), sourceChanged = plan.SourceChanged;
        int warned = 0;
        foreach (TranslationXliffImportUnitPlan unit in plan.Units)
        {
            if (unit.Outcome is "skipped" or "refused")
            {
                entries.Add(new(unit.Key, unit.Outcome, unit.Code, unit.Message));
                if (unit.Outcome == "refused" && ++warned <= MaximumUnitWarnings)
                    result.AddDiagnostic(ToolCodes.InterchangeUnit, "xliff-unit", $"{unit.Key}: {unit.Code}: {unit.Message}", CommandDiagnosticSeverity.Warning);
                continue;
            }
            // An unchanged unit is listed only when its source changed since export.
            if (unit.Outcome == "unchanged" && !unit.SourceChanged) continue;
            entries.Add(new(unit.Key, unit.Outcome, unit.Code, null) { State = ReviewFile.TranslationReviewStatesText(unit.State!.Value) });
        }

        IReadOnlyList<TranslationSourceEdit> edits = TranslationInterchangeSourceWriter.Plan(currentDirectory, project.inputs.Project, project.inputs.Messages, project.compilation, import.TargetLocale, values);
        if (edits.Count != 0)
        {
            Ramf2ProjectCompilation proposed = TranslationCompiler.CompileRamf2ProjectV5(project.inputs.Project, TranslationInterchangeSourceWriter.Apply(project.inputs.Messages, edits));
            if (!proposed.Success)
            {
                Program.ReportDiagnostics(proposed.Diagnostics.Where(static diagnostic => diagnostic.Severity == TranslationDiagnosticSeverity.Error).ToArray(), result);
                result.Fault = new CommandFault(ToolCodes.InterchangeRejected, "The imported translations do not compile; nothing was written.");
                result.WriteOutputLine("No files were written.");
                result.ExitCategory = CommandExitCategory.Validation;
                return 1;
            }
            foreach (TranslationSourceEdit edit in edits) EnsureWithinSourceRoots(project.inputs, edit.Path);
        }

        // Review state: every applied unit whose translation or explicit state changed, with the fingerprint of the
        // source it was translated for (TranslationReviewFile.MergeImport, shared with the editor).
        TranslationInterchangeReview? review = null;
        bool reviewChanged = false;
        if (existingReview is not null || writeReview)
            (review, reviewChanged) = TranslationReviewFile.MergeImport(existingReview, catalog, import, plan);

        // --fail-on refused: a refused unit fails the command before anything is written.
        bool failed = failOnRefused && refused != 0;
        bool writeReviewFile = review is not null && (reviewChanged || existingReviewBytes is null);
        if (!dryRun && !failed)
        {
            var writes = edits.Select(edit => new SourceWrite(Path.GetFullPath(edit.Path, currentDirectory), edit.Path, edit.OriginalBytes, edit.Bytes)).ToList();
            // The base text of each entry the import records goes to the review file's companion first (TranslationReviewSources).
            if (writeReviewFile) TranslationReviewSources.Record(reviewPath, catalog, TranslationReviewFile.ImportSources(import, review!));
            if (writeReviewFile) writes.Add(new SourceWrite(reviewPath, Display(reviewPath), existingReviewBytes, TranslationInterchange.ExportReviewJson(review!)));
            try { WriteSources(writes); }
            catch (SourceChangedException exception)
            {
                result.AddDiagnostic(ToolCodes.InterchangeDocument, "xliff", exception.Message, CommandDiagnosticSeverity.Error);
                result.Fault = new CommandFault(ToolCodes.InterchangeRejected, "A file changed on disk during the import; nothing was written. Run the import again.");
                result.WriteOutputLine("A file changed on disk during the import; nothing was written.");
                result.ExitCategory = CommandExitCategory.Validation;
                return 1;
            }
        }

        string verb = dryRun ? "would write" : "wrote";
        result.WriteOutputLine($"{(dryRun ? "dry run: " : string.Empty)}imported {import.TargetLocale}: {added} added, {changed} changed, {unchanged} unchanged, {skipped} skipped, {refused} refused.");
        if (!failed)
            foreach (TranslationSourceEdit edit in edits) result.WriteOutputLine($"{verb} {edit.Path}.");
        if (sourceChanged != 0) result.WriteOutputLine($"{sourceChanged} translation(s) of changed sources were imported as needs-review.");
        foreach (TranslationsToolInterchangeEntry entry in entries.Where(static entry => entry.Outcome == "refused").Take(MaximumUnitWarnings))
            result.WriteOutputLine($"refused {entry.Key}: {entry.Code}: {entry.Message}");
        if (writeReviewFile && !failed)
            result.WriteOutputLine($"{verb} {Display(reviewPath)}.");
        result.Interchange = new TranslationsToolInterchange("import", catalog)
        {
            Format = "xliff",
            Locale = import.TargetLocale,
            DryRun = dryRun,
            Units = new TranslationsToolInterchangeCounts
            {
                Total = import.Units.Count, Applied = added + changed + unchanged, Added = added, Changed = changed, Unchanged = unchanged,
                Skipped = skipped, Refused = refused, SourceChanged = sourceChanged,
            },
            Entries = entries.Take(MaximumEntries).ToArray(),
            EntriesTruncated = entries.Count > MaximumEntries,
            Notices = Notices(import.Report.Losses),
            Files = failed ? [] : edits.Select(static edit => new TranslationsToolInterchangeFile(edit.Path, edit.OriginalBytes is null ? "added" : "changed")).ToArray(),
            ReviewFile = review is null ? null : Display(reviewPath),
        };
        if (failed)
        {
            result.Fault = new CommandFault(ToolCodes.InterchangeRejected, $"{refused} unit(s) were refused and --fail-on refused is set; nothing was written.");
            result.WriteOutputLine($"{refused} unit(s) were refused and --fail-on refused is set; nothing was written.");
            result.ExitCategory = CommandExitCategory.Validation;
            return 1;
        }
        return 0;
    }

    internal static int Mark(string projectPath, IReadOnlyList<string> keys, string locale, string stateName, string? note, ToolOperationResult result)
    {
        if (!ReviewFile.TryParseState(stateName, out TranslationReviewState state))
            throw new ToolUsageException("--state expects draft, translated, needs-review or approved.");
        (CompilerInputs inputs, Ramf2ProjectCompilation compilation)? compiled = Compile(projectPath, result);
        if (compiled is not { } project) return 1;
        Ramf2ProjectV5 compiledProject = project.compilation.Project!;
        string catalog = compiledProject.Id;
        if (locale == compiledProject.DefaultLocale || !compiledProject.Locales.Any(item => item.Tag == locale))
            throw new ToolUsageException($"--locale {locale} is not a translated locale of catalog '{catalog}'.");
        IReadOnlyDictionary<string, string> fingerprints = TranslationInterchange.ComputeSourceFingerprints(project.compilation);
        // A key is given as its logical key (common.cancel) or canonical key (common_cancel); the review file stores the canonical key.
        IReadOnlyDictionary<string, IReadOnlyList<string>> paths = Ramf2MessageKeys.Paths(compiledProject);
        var resolved = new List<string>(keys.Count);
        foreach (string key in keys)
            resolved.Add(Ramf2MessageKeys.Resolve(paths, fingerprints.Keys, key) ?? throw new ToolUsageException(
                $"--key {key} is not a message of catalog '{catalog}'.{Ramf2MessageKeys.DidYouMean(key, fingerprints.Keys.Select(item => Ramf2MessageKeys.Display(paths, item)))}"));
        keys = resolved;
        string path = ReviewFile.PathFor(project.inputs, catalog);
        // Compare-and-swap: another writer's change since the read is re-read and the marks applied to it. The base text
        // of each marked message goes to the companion file first, so a stale entry can later show what changed.
        TranslationReviewSource[] sources = TranslationReviewFile.SourcesOf(TranslationReviewFile.CurrentSources(project.compilation), keys);
        try { TranslationReviewFile.Update(path, catalog, existing => TranslationReviewFile.Mark(existing, catalog, keys, locale, state, note, fingerprints), sources); }
        catch (TranslationInterchangeException exception) when (exception.Code == TranslationReviewFile.ChangedCode) { return Refuse(result, exception, "The review file kept changing; nothing was written."); }
        catch (TranslationInterchangeException exception) { return Refuse(result, exception, "The review file cannot be read; nothing was written."); }
        string display = Display(path);
        result.WriteOutputLine($"marked {keys.Distinct(StringComparer.Ordinal).Count()} translation(s) in {locale} as {stateName}; wrote {display}.");
        result.Interchange = new TranslationsToolInterchange("review-mark", catalog)
        {
            Locale = locale,
            Entries = keys.Distinct(StringComparer.Ordinal).Select(key => new TranslationsToolInterchangeEntry(key, "marked", null, null) { State = stateName }).ToArray(),
            ReviewFile = display,
        };
        return 0;
    }

    /// <summary>Replaces a file atomically through a temporary file in the same directory (rax.json, SARIF reports).</summary>
    internal static void WriteFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static (CompilerInputs, Ramf2ProjectCompilation)? Compile(string projectPath, ToolOperationResult result)
    {
        CompilerInputs inputs = InputFiles.ReadProject(projectPath);
        Ramf2ProjectCompilation compilation = TranslationCompiler.CompileRamf2ProjectV5(inputs.Project, inputs.Messages);
        compilation = TranslationManifestReader.WithManifestErrors(compilation, inputs.Project.Path, inputs.ManifestError);
        Program.ReportDiagnostics(compilation.Diagnostics, result);
        return compilation.Success && compilation.Project is not null ? (inputs, compilation) : null;
    }

    private static int Refuse(ToolOperationResult result, TranslationInterchangeException exception, string summary)
    {
        result.AddDiagnostic(ToolCodes.InterchangeDocument, "xliff", $"{exception.Code}: {exception.Message}", CommandDiagnosticSeverity.Error);
        result.Fault = new CommandFault(ToolCodes.InterchangeRejected, summary);
        result.WriteOutputLine(summary);
        result.ExitCategory = CommandExitCategory.Validation;
        return 1;
    }

    private static TranslationsToolInterchangeNotice[] Notices(IEnumerable<TranslationInterchangeLoss> losses) =>
        losses.Take(MaximumEntries).Select(static loss => new TranslationsToolInterchangeNotice(loss.Code, loss.Location, loss.Message)).ToArray();

    private static void EnsureWithinSourceRoots(CompilerInputs inputs, string path)
    {
        string full = Path.GetFullPath(path, Environment.CurrentDirectory);
        foreach (string root in inputs.SourceRoots ?? [])
        {
            if (PathContainment.IsWithin(root, full)) return;
        }
        throw new ToolOutputException($"RAXTR0020: the imported translation path '{path}' is outside every source root.");
    }

    /// <summary>One file an import replaces: its full and displayed path, the bytes it was read with (none for a new file) and the new bytes.</summary>
    internal sealed record SourceWrite(string FullPath, string DisplayPath, byte[]? OriginalBytes, byte[] Bytes);

    /// <summary>A file an import replaces no longer holds the bytes the import was computed from.</summary>
    internal sealed class SourceChangedException(string path)
        : Exception($"'{path}' changed on disk after the import read it (an editor save or another import); nothing was written.");

    // Stages every file, checks that none changed since it was read, then replaces them; a failure restores the
    // files already replaced. The check closes the window between compiling and writing to the staging time.
    internal static void WriteSources(IReadOnlyList<SourceWrite> writes)
    {
        var staged = new List<(string Path, string Temporary, byte[]? Original)>();
        var committed = new List<(string Path, byte[]? Original)>();
        try
        {
            foreach (SourceWrite write in writes)
            {
                string full = write.FullPath;
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) != 0)
                    throw new ToolOutputException($"RAXTR0020: the translation source '{write.DisplayPath}' is a symbolic link or reparse point.");
                string temporary = Path.Combine(Path.GetDirectoryName(full)!, $".{Path.GetFileName(full)}.{Guid.NewGuid():N}.tmp");
                File.WriteAllBytes(temporary, write.Bytes);
                staged.Add((full, temporary, write.OriginalBytes));
            }
            foreach (SourceWrite write in writes)
            {
                byte[]? current = File.Exists(write.FullPath) ? File.ReadAllBytes(write.FullPath) : null;
                bool unchanged = current is null ? write.OriginalBytes is null : write.OriginalBytes is not null && current.AsSpan().SequenceEqual(write.OriginalBytes);
                if (!unchanged) throw new SourceChangedException(write.DisplayPath);
            }
            foreach ((string path, string temporary, byte[]? original) in staged)
            {
                File.Move(temporary, path, overwrite: true);
                committed.Add((path, original));
            }
        }
        catch (Exception) when (committed.Count != 0)
        {
            for (int index = committed.Count - 1; index >= 0; index--)
            {
                try
                {
                    if (committed[index].Original is null) File.Delete(committed[index].Path);
                    else File.WriteAllBytes(committed[index].Path, committed[index].Original!);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
            throw;
        }
        finally
        {
            foreach ((_, string temporary, _) in staged)
                try { if (File.Exists(temporary)) File.Delete(temporary); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
    }
}
