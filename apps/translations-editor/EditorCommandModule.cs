using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;
using RunicArtifex.CommandLine.Generated;

namespace RunicArtifex.Translations.Editor;

/// <summary>
/// Generated command catalog that routes the editor's interactive and headless surface.
/// </summary>
/// <remarks>
/// <para>
/// Verbs are matched case-sensitively: unlike the legacy ad-hoc parser, upper-case
/// spellings such as <c>EDIT</c> or <c>Validate</c> are not recognized as verbs and fall
/// through to unknown-command or positional-workspace handling instead.
/// </para>
/// <para>
/// Recorded strictness deltas versus the legacy parser: <c>validate</c> rejects the
/// editor-only <c>--browser</c> and <c>--smoke-test</c> options as unknown options with a
/// usage error; repeated or unknown options fail fast with focused usage diagnostics
/// instead of being silently ignored or resolved last-one-wins; and a build without
/// the embedded packaged web UI fails gracefully as unavailable (fault <c>RAXEDIT0004</c>,
/// exit code 1) instead of crashing with an unhandled directory exception.
/// </para>
/// </remarks>
[CommandGroup("desktop-entry", Description = "Install or remove the editor's Linux desktop entry and icon.")]
internal static class EditorCommandModule
{
    private static readonly string[] Commands = ["edit", "validate", "diagnostics", "export", "report", "import", "serve",
        "desktop-entry install", "desktop-entry uninstall"];

    /// <summary>
    /// The former spelling of <c>--format</c>, from before Command Line 0.8, a hidden alias. The Runic Artifex
    /// rename keeps it as it was: scripts written for it still work (D090.1).
    /// </summary>
    internal const string FormerFormatOptionName = "--runic-output";  // rax-rename: keep

    /// <summary>
    /// Creates the single parser-neutral editor command catalog. <c>--format human|json</c> selects the output, as in
    /// every Runic tool; <see cref="FormerFormatOptionName"/>, its former spelling, is a hidden alias. Each
    /// command's human output is its result's summary or its failure, written by <see cref="PresentOutcomeAsync"/>;
    /// JSON output is the default <c>rax.commandline/1</c> envelope.
    /// </summary>
    public static CommandCatalog CreateCatalog() =>
        GeneratedCommandCatalog.Create(static builder =>
        {
            builder.OutputSelector("--format", FormerFormatOptionName);
            foreach (string command in Commands) builder.PresentOutcome<EditorCommandResult>(command, PresentOutcomeAsync);
        });

    private static ValueTask PresentOutcomeAsync(CommandOutcomePresentation<EditorCommandResult> presentation, CancellationToken cancellationToken)
    {
        CommandOutcome<EditorCommandResult> outcome = presentation.Outcome;
        CommandExecutionContext context = presentation.Context;
        return PresentAsync(
            context.OutputMode,
            context.Console,
            context.Culture,
            presentation.Command.Name,
            presentation.ExitCode,
            outcome.ExitCategory,
            outcome.Succeeded ? outcome.Value : null,
            outcome.Fault,
            presentation.Diagnostics,
            outcome.HumanOutput,
            cancellationToken);
    }

    /// <summary>Writes a completed editor command outcome through the standard command-line transport.</summary>
    public static ValueTask PresentAsync(
        CommandOutputMode outputMode,
        ICommandConsole console,
        CultureInfo culture,
        string command,
        int exitCode,
        CommandExitCategory exitCategory,
        EditorCommandResult? result,
        CommandFault? fault,
        IReadOnlyList<CommandDiagnostic> diagnostics,
        string? humanFailureOutput = null,
        CancellationToken cancellationToken = default)
    {
        CommandCatalog catalog = CreateCatalog();
        CommandDescriptor descriptor = !catalog.TryGetCommand(command, out CommandDescriptor? resolved) || resolved is null
            ? catalog.DefaultCommand ?? catalog.Commands[0]
            : resolved;
        var context = new CommandExecutionContext(
            EmptyServices.Instance,
            console,
            new CommandPath([command]),
            outputMode,
            culture,
            "rax-translations-editor");
        CommandOutcome<EditorCommandResult> outcome = fault is null
            ? CommandOutcome.Success(result!, null)
            : CommandOutcome.Failure<EditorCommandResult>(exitCategory, fault, null, humanFailureOutput);
        return new CommandOutputDispatcher().WriteAsync(
            descriptor,
            context,
            outcome,
            EditorCommandResultCodec.Instance,
            exitCode,
            diagnostics,
            cancellationToken);
    }

    /// <summary>Opens the interactive editor workspace; this is the root fallback for bare invocations.</summary>
    [Command("edit", Description = "Open the translations editor.")]
    [DefaultCommand]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Edit(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--browser")] bool browser,
        [Option("--smoke-test")] bool smokeTest,
        [Option("--native-shell-canary")] bool nativeShellCanary,
        [Option("--validate")] bool validate,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "edit",
            workspace,
            workspacePath,
            browser,
            smokeTest,
            validate,
            context.OutputMode,
            NativeShellCanary: nativeShellCanary,
            ContinueOnMainThread: MainThreadContinuation(context)));

    /// <summary>
    /// Validates one workspace headlessly without opening the editor.
    /// Editor-only options (<c>--browser</c>, <c>--smoke-test</c>) are rejected with a usage error.
    /// </summary>
    [Command("validate", Description = "Validate the selected workspace.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Validate(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "validate",
            workspace,
            workspacePath,
            false,
            false,
            false,
            context.OutputMode));

    /// <summary>Creates the privacy-bounded diagnostic ZIP for explicit local support collection.</summary>
    [Command("diagnostics", Description = "Report workspace diagnostics.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Diagnostics(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "diagnostics", workspace, workspacePath, false, false, false, context.OutputMode));

    /// <summary>Exports XLIFF documents or portable review JSON from one workspace.</summary>
    [Command("export", Description = "Export translations for review.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Export(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--interchange", Required = true)] string format,
        [Option("--output", Required = true)] string output,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "export", workspace, workspacePath, false, false, false, context.OutputMode,
            Format: format, Output: output));

    /// <summary>Reports the reviewable diff and refusals for an XLIFF or review JSON import without writing files.</summary>
    [Command("report", Description = "Preview an import without applying changes.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Report(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--interchange", Required = true)] string format,
        [Option("--source", Required = true)] string source,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "report", workspace, workspacePath, false, false, false, context.OutputMode,
            Format: format, Source: source));

    /// <summary>Previews and, only with <c>--apply</c>, commits one XLIFF or review JSON import.</summary>
    [Command("import", Description = "Apply reviewed translation changes.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Import(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--interchange", Required = true)] string format,
        [Option("--source", Required = true)] string source,
        [Option("--apply")] bool apply,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "import", workspace, workspacePath, false, false, false, context.OutputMode,
            Format: format, Source: source, Apply: apply));

    /// <summary>
    /// Hosts the same Views Window and editor session as <c>edit</c> in the Runic Desktop host's serve-only mode: the
    /// window's loopback surface serves the page to one browser, and no native window opens.
    /// </summary>
    [Command("serve", Description = "Serve the editor in a browser.")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> Serve(
        [FromServices] IEditorCommandOperations operations,
        [Argument(AllowMultipleValues = true)] IReadOnlyList<string> workspace,
        CommandExecutionContext context,
        [Option("--workspace")] string? workspacePath = null) =>
        operations.ExecuteAsync(new EditorCommandRequest(
            "serve",
            workspace,
            workspacePath,
            false,
            false,
            false,
            context.OutputMode,
            ContinueOnMainThread: MainThreadContinuation(context)));

    /// <summary>
    /// Writes the editor's Linux desktop entry and icon for the current user (<see cref="EditorDesktopEntry"/>), so the
    /// desktop shows the editor's window with its icon and lists it with the applications. Nothing else writes them.
    /// </summary>
    [Command("desktop-entry install", Description = "Install the editor's desktop entry and icon for the current user (Linux).")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> InstallDesktopEntry(
        [FromServices] IEditorCommandOperations operations,
        CommandExecutionContext context) =>
        operations.ExecuteAsync(new EditorCommandRequest("desktop-entry install", [], null, false, false, false, context.OutputMode));

    /// <summary>Removes the desktop entry and icon that <c>desktop-entry install</c> wrote.</summary>
    [Command("desktop-entry uninstall", Description = "Remove the editor's desktop entry and icon (Linux).")]
    [CommandResult("rax.editor.command/1", typeof(EditorCommandJsonContext))]
    public static Task<CommandOutcome<EditorCommandResult>> UninstallDesktopEntry(
        [FromServices] IEditorCommandOperations operations,
        CommandExecutionContext context) =>
        operations.ExecuteAsync(new EditorCommandRequest("desktop-entry uninstall", [], null, false, false, false, context.OutputMode));

    // The Runic Desktop host runs on the process main thread (GTK 4 on Linux, AppKit on macOS), which a command does not
    // run on. Under CommandApp.Run (Program.Main) the command hands the host's start back to that thread.
    private static Action<Func<int>>? MainThreadContinuation(CommandExecutionContext context) =>
        context.CanContinueOnCallingThread ? context.ContinueOnCallingThread : null;

    private sealed class EmptyServices : IServiceProvider
    {
        internal static EmptyServices Instance { get; } = new();

        public object? GetService(Type serviceType) => null;
    }
}

/// <summary>Host operation bridge for the composable generated editor command catalog.</summary>
internal interface IEditorCommandOperations
{
    /// <summary>Routes one bound editor command request to its pre-existing code path.</summary>
    Task<CommandOutcome<EditorCommandResult>> ExecuteAsync(EditorCommandRequest request);
}

/// <summary>Typed values bound by the generated catalog before host operation policy runs.</summary>
internal sealed record EditorCommandRequest(
    string Command,
    IReadOnlyList<string> Workspace,
    string? WorkspacePath,
    bool Browser,
    bool SmokeTest,
    bool Validate,
    CommandOutputMode OutputMode,
    string? Format = null,
    string? Source = null,
    string? Output = null,
    bool Apply = false,
    bool NativeShellCanary = false,
    Action<Func<int>>? ContinueOnMainThread = null);

/// <summary>Portable command payload; silent commands carry an empty summary.</summary>
internal sealed record EditorCommandResult(
    string Summary,
    EditorXliffExportResult? XliffExport = null,
    EditorReviewFileResult? ReviewExport = null,
    EditorXliffImportPlan? XliffImport = null,
    EditorReviewImportPlan? ReviewImport = null,
    bool? Applied = null,
    EditorDiagnosticBundleResult? Diagnostics = null)
{
    /// <inheritdoc />
    public override string ToString() => Summary;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EditorCommandResult))]
[JsonSerializable(typeof(EditorXliffExportResult))]
[JsonSerializable(typeof(EditorReviewFileResult))]
[JsonSerializable(typeof(EditorXliffImportPlan))]
[JsonSerializable(typeof(EditorReviewImportPlan))]
[JsonSerializable(typeof(EditorDiagnosticBundleResult))]
internal sealed partial class EditorCommandJsonContext : JsonSerializerContext;

/// <summary>Presents editor results without appending output for intentionally silent successes.</summary>
internal sealed class EditorCommandResultCodec : ICommandResultCodec<EditorCommandResult>
{
    internal static EditorCommandResultCodec Instance { get; } = new();

    public string PayloadType => "rax.editor.command/1";

    public JsonTypeInfo<EditorCommandResult> TypeInfo => EditorCommandJsonContext.Default.EditorCommandResult;

    public ValueTask WriteHumanAsync(
        EditorCommandResult value,
        ICommandConsole console,
        CultureInfo culture,
        CancellationToken cancellationToken) =>
        value.Summary.Length == 0
            ? ValueTask.CompletedTask
            : console.WriteOutAsync((value.Summary + "\n").AsMemory(), cancellationToken);
}
