using System;
using System.Collections.Generic;
using System.Text;
using RunicArtifex.CommandLine;
using RunicArtifex.Translations.Tooling;

namespace RunicArtifex.Translations.Tool;

/// <summary>Bounded, invocation-local output and diagnostic contract for tool operations.</summary>
internal sealed class ToolOperationResult
{
    private const int MaximumDiagnostics = 32;
    private const int MaximumOutputCharacters = 1_048_576;
    private readonly StringBuilder _output = new();
    private readonly List<CommandDiagnostic> _diagnostics = new();
    private readonly List<TranslationsToolDiagnostic> _translationDiagnostics = new();

    internal int ExitCode { get; set; }
    internal CommandExitCategory ExitCategory { get; set; } = CommandExitCategory.Success;
    internal string Output => _output.ToString().TrimEnd();
    internal string? HumanOutput { get; private set; }
    /// <summary>The fault of a failure whose cause has its own code; otherwise the generic <see cref="ToolCodes.CommandFailed"/>.</summary>
    internal CommandFault? Fault { get; set; }
    internal IReadOnlyList<CommandDiagnostic> Diagnostics => _diagnostics;
    internal IReadOnlyList<TranslationsToolDiagnostic> TranslationDiagnostics => _translationDiagnostics;
    /// <summary>The <c>interchange</c> payload member of <c>xliff export</c>, <c>xliff import</c> and <c>review mark</c>.</summary>
    internal TranslationsToolInterchange? Interchange { get; set; }

    internal void WriteOutput(string value)
    {
        if (_output.Length + value.Length > MaximumOutputCharacters)
        {
            throw new ToolOutputException("tool output exceeded the supported size.");
        }

        _output.Append(value);
    }

    internal void WriteOutputLine(string value) => WriteOutput(value + Environment.NewLine);

    internal void SetHumanOutput(string value)
    {
        if (value.Length > MaximumOutputCharacters)
        {
            throw new ToolOutputException("tool output exceeded the supported size.");
        }

        HumanOutput = value;
    }

    internal void AddTranslationDiagnostic(TranslationsToolDiagnostic diagnostic)
    {
        if (_translationDiagnostics.Count < MaximumDiagnostics) _translationDiagnostics.Add(diagnostic);
        if (_allTranslationDiagnostics.Count < MaximumReportedDiagnostics) _allTranslationDiagnostics.Add(diagnostic);
    }

    private const int MaximumReportedDiagnostics = 100_000;
    private readonly List<TranslationsToolDiagnostic> _allTranslationDiagnostics = new();

    /// <summary>Every translation diagnostic, not only the first ones the payload carries; for <c>validate --sarif</c>.</summary>
    internal IReadOnlyList<TranslationsToolDiagnostic> AllTranslationDiagnostics => _allTranslationDiagnostics;

    /// <summary>One <c>path(line,column,endLine,endColumn): severity RTRnnnn: message</c> line per diagnostic.</summary>
    internal static string FormatHuman(IReadOnlyList<TranslationsToolDiagnostic> diagnostics)
    {
        var text = new StringBuilder();
        foreach (TranslationsToolDiagnostic diagnostic in diagnostics) text.Append(diagnostic).Append('\n');
        return text.ToString();
    }

    internal void AddDiagnostic(
        string code,
        string kind,
        string message,
        CommandDiagnosticSeverity severity,
        string? argument = null)
    {
        if (_diagnostics.Count == MaximumDiagnostics)
        {
            return;
        }

        _diagnostics.Add(new CommandDiagnostic(
            code,
            kind,
            message,
            CommandDiagnosticPhase.Execution,
            severity,
            arguments: argument is null ? null : [argument]));
    }
}
