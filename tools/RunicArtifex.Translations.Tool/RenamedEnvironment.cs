using System;
using System.Linq;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Translations.Tool;

/// <summary>
/// The old-name guard of the tool's environment (D079.25, D099.4: for one minor, 0.18): a command fails with
/// <c>RAXTR0111</c>, exit code 2, while a variable of a former name is set and its new name is not, since the tool reads
/// only the new one. The names come from <see cref="RenamedEnvironmentVariables"/>, generated from
/// <c>eng/rename/old-names.json</c> like the build's guard. <c>--help</c>, <c>--version</c> and
/// <c>--extension-info</c> never reach a command, and <c>support</c>, which collects what a failure needs, does not check.
/// </summary>
internal static class RenamedEnvironment
{
    /// <summary>The fault code, as the build reports a former name: <c>RAXTR0111</c>.</summary>
    internal const string DiagnosticId = RenamedEnvironmentVariables.DiagnosticId;

    /// <summary>
    /// The message for the former names that <paramref name="read"/> finds set, or <see langword="null"/> when there is
    /// none. It names variables, never their values.
    /// </summary>
    internal static string? Fault(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        var found = RenamedEnvironmentVariables.FindSet(read);
        return found.Length switch
        {
            0 => null,
            1 => $"The environment variable {found[0].Old} is set, but Translations 0.17 renamed it to {found[0].New}, and the " +
                $"former name no longer applies. Set {found[0].New} instead and remove {found[0].Old} from the environment; " +
                "rax migrate --include-scripts renames it in the project's scripts, launch settings and CI workflows.",
            _ => "Environment variables of former names are set, which Translations 0.17 renamed and no longer reads: " +
                string.Join(", ", found.Select(name => $"{name.Old} (now {name.New})")) +
                ". Set the new names instead and remove the former ones from the environment; rax migrate " +
                "--include-scripts renames them in the project's scripts, launch settings and CI workflows.",
        };
    }

    /// <summary>The line the tool writes for <paramref name="message"/>, in the form the build recognizes as a reported error.</summary>
    internal static string ErrorLine(string message) => $"rax-translations: error {DiagnosticId}: {message}";

    /// <summary>
    /// The failure of a translations command while a former name is set, or <see langword="null"/>: exit code 2 with the
    /// <c>RAXTR0111</c> fault, as human or JSON output. The fault carries the code; Command Line diagnostics take only
    /// <c>RAXCLI</c> codes, as for <see cref="ToolCodes.CoverageBelowThreshold"/>.
    /// </summary>
    internal static ToolOperationResult? Failure(Func<string, string?> read)
    {
        if (Fault(read) is not { } message) return null;
        var result = new ToolOperationResult
        {
            ExitCode = Program.UsageFailure,
            ExitCategory = CommandExitCategory.Validation,
            Fault = new CommandFault(DiagnosticId, message),
        };
        result.SetHumanOutput(ErrorLine(message) + "\n");
        return result;
    }
}
