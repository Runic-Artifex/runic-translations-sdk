using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;
using RunicArtifex.CommandLine.Spectre;
using RunicArtifex.Translations.Tooling;
using RunicArtifex.Translations.Authoring;
using RunicArtifex.Translations.Compiler;
using RunicArtifex.Translations.Compiler.Generation;
using RunicArtifex.Translations.Internal;

namespace RunicArtifex.Translations.Tool;

internal static class Program
{
    private static readonly ICommandConsole PresentationConsole = new SpectreCommandConsole();
    // Exit codes, shared by every Runic Artifex tool and RunicArtifex.CommandLine's defaults since 0.8.
    internal const int Success = CommandExitCodes.Success;
    /// <summary>The command failed, such as a verify difference or an I/O failure, or a resource was unavailable.</summary>
    internal const int CommandFailure = CommandExitCodes.CommandFailure;
    /// <summary>An invalid invocation, or input that failed validation, such as translation diagnostics.</summary>
    internal const int UsageFailure = CommandExitCodes.Usage;
    /// <summary>An internal or host failure.</summary>
    internal const int InternalFailure = CommandExitCodes.HostFailure;
    // Run's result: not successful; the category in ToolOperationResult decides the exit code.
    private const int Failed = 1;
    // The package version (the Translations release), which --version, serve and SARIF reports carry. The informational
    // version is that version plus "+<commit>" from SourceLink.
    private static readonly string ToolVersion = PackageVersion(typeof(Program).Assembly);

    internal static string PackageVersion(System.Reflection.Assembly assembly)
    {
        string? informational = System.Reflection.CustomAttributeExtensions
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>(assembly)?.InformationalVersion;
        if (string.IsNullOrEmpty(informational)) return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        int metadata = informational.IndexOf('+', StringComparison.Ordinal);
        return metadata < 0 ? informational : informational[..metadata];
    }

    /// <summary>Selects human or JSON output, as in every Runic Artifex tool.</summary>
    internal const string FormatOptionName = "--format";
    /// <summary>
    /// The former spelling of <see cref="FormatOptionName"/>, from before Command Line 0.8, a hidden alias until
    /// 2.0. The Runic Artifex rename keeps it as it was: scripts written for it still work (D090.1).
    /// </summary>
    internal const string FormerFormatOptionName = "--runic-output";  // rax-rename: keep

    /// <summary>A library catalog in the former format, which <c>generate</c> reads as before (the build's code for a package's).</summary>
    private const string FormerFormatCode = "RAXTR0109";

    /// <summary>The translations commands and <c>support</c>.</summary>
    internal static CommandCatalog CreateCatalog() =>
        SupportCommandModule.CreateCatalog();

    public static int Main(string[] arguments)
    {
        try
        {
            // D079.25, D099.4: a variable of a former name, which the tool no longer reads, stops the language server and
            // the compile server before they start; the error goes to standard error, as standard output is the protocol.
            if (arguments is ["lsp"] or ["serve"] && RenamedEnvironment.Fault(Environment.GetEnvironmentVariable) is { } renamed)
            {
                Console.Error.WriteLine(RenamedEnvironment.ErrorLine(renamed));
                return UsageFailure;
            }
            if (arguments.Length == 1 && arguments[0] == "lsp") return new Ramf2LanguageServer(Console.OpenStandardInput(), Console.OpenStandardOutput(),
                settleDiagnostics: Environment.GetEnvironmentVariable(Ramf2LanguageServer.SettleDiagnosticsVariable) == "1").Run();
            if (arguments.Length == 1 && arguments[0] == "serve") return CompileServer.RunOnStandardStreams(ToolVersion);
            if (arguments is [ExtensionInfo.Option]) return ExtensionInfo.Write(Console.Out, ToolVersion);
            // The catalog declares response files, so CommandApp expands @file arguments before parsing.
            return CreateApp(CreateCatalog(), PresentationConsole).RunAsync(arguments).GetAwaiter().GetResult();
        }
        catch (ToolOutputException exception)
        {
            return Fatal(ToolCodes.Output, "tool-output", $"error {exception.Message}", CommandFailure);
        }
        catch (ToolDiagnosticException exception)
        {
            return Fatal(ToolCodes.Diagnostic, "tool-diagnostic", exception.Message, CommandFailure);
        }
        catch (ToolUsageException exception)
        {
            return Fatal(ToolCodes.Usage, "tool-usage", exception.Message, UsageFailure, true);
        }
        catch (TranslationAuthoringException exception)
        {
            return Fatal(ToolCodes.Authoring, "authoring", exception.Message, UsageFailure);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Fatal(ToolCodes.Io, "io", exception.Message, ExitCodeOf(IoCategory(exception)));
        }
        catch (Exception exception)
        {
            return Fatal(ToolCodes.Internal, "internal", $"internal failure: {exception.Message}", InternalFailure);
        }
    }

    /// <summary>
    /// The tool's application. It sets no <see cref="ParseSettings"/>, so <see cref="CommandApp"/> captures the process
    /// environment: <c>RAX_COMMANDLINE_OUTPUT</c>, <c>RAX_COMMANDLINE_NO_INPUT</c> and option fallbacks. The
    /// output selector and its hidden alias, response files and the translation commands' human output are declared on
    /// the catalog; the outcome sink and the exit codes are the defaults.
    /// </summary>
    internal static CommandApp CreateApp(CommandCatalog catalog, ICommandConsole console) =>
        new(catalog)
        {
            Name = "rax-translations",
            Version = ToolVersion,
            Console = console,
            ScopeFactory = ToolExecutionScopeFactory.Instance,
            PresentFrameworkRequest = static (parsed, _, _) => ValueTask.FromResult(PresentFramework(parsed)),
        };

    internal static int ExitCodeOf(CommandExitCategory category) => CommandExitCodes.GetDefault(category);

    // An inaccessible file is a command failure; an invalid path argument is a usage failure.
    private static CommandExitCategory IoCategory(Exception exception) =>
        exception is ArgumentException ? CommandExitCategory.Usage : CommandExitCategory.CommandFailure;

    private static int PresentFramework(ParseOutcome parsed)
    {
            if (parsed.Kind == ParseOutcomeKind.Help)
            {
                Present(parsed, "rax-translations", Success, new(CommandHelpFormatter.Format(CreateCatalog(), "rax-translations", parsed.HelpRequest!.Path), string.Empty), null, []);
                return Success;
            }

            if (parsed.Kind == ParseOutcomeKind.Version)
            {
                Present(parsed, "rax-translations", Success, new("rax-translations " + ToolVersion, string.Empty), null, []);
                return Success;
            }

            if (parsed.Kind == ParseOutcomeKind.Error)
            {
                CommandDiagnostic original = parsed.Diagnostics[0];
                if (IsUnknownSupportMode(original)) return PresentUnknownSupportMode(parsed);
                string message = FormatDiagnostic(original);
                CommandDiagnostic diagnostic = new(
                    original.Code,
                    original.Kind,
                    message,
                    original.Phase,
                    original.Severity,
                    original.TokenIndex,
                    original.Arguments,
                    original.Path,
                    original.MessageKey);

                Present(
                    parsed,
                    "rax-translations",
                    UsageFailure,
                    null,
                    new CommandFault(diagnostic.Code, diagnostic.Message),
                    [diagnostic],
                    $"rax-translations: {message}\n{UsageText(original.Path)}\n",
                    TranslationsToolFailurePresentation.ErrorOnly);
                return UsageFailure;
            }

        return UsageFailure;
    }

    // `support <mode>` names its mode as a subcommand; an unknown mode keeps the code of the former
    // dotnet rax support --mode, RAXTRSUP001. `support` alone prints the group's help.
    private static bool IsUnknownSupportMode(CommandDiagnostic diagnostic) =>
        diagnostic.Code == "RAXCLI1002" && diagnostic.Path.Count >= 1 && diagnostic.Path[0] == SupportCommandModule.Group;

    private static int PresentUnknownSupportMode(ParseOutcome parsed)
    {
        CommandOutcome<SupportCommandResult> outcome = SupportCommandModule.Failure(
            CommandExitCategory.Usage, "RAXTRSUP001", "Use support preview, collect, or remove.");
        var context = new CommandExecutionContext(
            EmptyServices.Instance,
            PresentationConsole,
            new CommandPath([SupportCommandModule.Group]),
            OutputMode(parsed),
            CultureInfo.InvariantCulture,
            "rax-translations");
        int exitCode = ExitCodeOf(outcome.ExitCategory);
        CommandDescriptor command = CreateCatalog().Commands.First(descriptor => descriptor.Name == SupportCommandModule.Group);
        new CommandOutputDispatcher().WriteAsync(command, context, outcome, SupportResultCodec.Instance, exitCode, [], CancellationToken.None)
            .AsTask().GetAwaiter().GetResult();
        return exitCode;
    }

    private sealed class EmptyServices : IServiceProvider
    {
        internal static EmptyServices Instance { get; } = new();
        public object? GetService(Type serviceType) => null;
    }

    private sealed class SupportResultCodec : ICommandResultCodec<SupportCommandResult>
    {
        internal static SupportResultCodec Instance { get; } = new();
        public string PayloadType => SupportCommandModule.PayloadType;
        public System.Text.Json.Serialization.Metadata.JsonTypeInfo<SupportCommandResult> TypeInfo => SupportCommandJsonContext.Default.SupportCommandResult;
        public ValueTask WriteHumanAsync(SupportCommandResult value, ICommandConsole console, CultureInfo culture, CancellationToken cancellationToken) =>
            console.WriteOutAsync((value.ToHumanOutput() + "\n").AsMemory(), cancellationToken);
    }

    private static string FormatDiagnostic(CommandDiagnostic diagnostic) => diagnostic.Code switch
    {
        "RAXCLI1001" when diagnostic.Path.ToString() == "validate" && diagnostic.Arguments.Count >= 1 && diagnostic.Arguments[0] == "--output" => "validate does not accept --output.",
        "RAXCLI1001" when diagnostic.Path.ToString() == "validate" && diagnostic.Arguments.Count >= 1 && IsEmitSwitch(diagnostic.Arguments[0]) => "validate does not accept emit switches.",
        "RAXCLI1001" when diagnostic.Path.ToString() == "analyze" && diagnostic.Arguments.Count >= 1 && IsEmitSwitch(diagnostic.Arguments[0]) => "analyze does not accept emit switches.",
        "RAXCLI1001" when diagnostic.Path.ToString() == "schema" && diagnostic.Arguments.Count >= 1 && IsSchemaForbiddenOption(diagnostic.Arguments[0]) => "schema accepts only --output <directory>.",
        "RAXCLI1001" when diagnostic.Arguments.Count >= 1 => $"unknown option or positional argument '{diagnostic.Arguments[0]}'.",
        "RAXCLI1001" => "unknown option or positional argument.",
        "RAXCLI1002" when diagnostic.Arguments.Count >= 1 => $"unknown command '{diagnostic.Arguments[0]}'.",
        "RAXCLI1002" => "a command is required.",
        "RAXCLI1003" when diagnostic.Arguments.Count >= 1 => $"{diagnostic.Arguments[0]} requires exactly one value.",
        "RAXCLI1003" => "an option requires a value.",
        "RAXCLI1005" => "a required argument is missing.",
        "RAXCLI1007" when diagnostic.Arguments.Count >= 1 => $"{diagnostic.Arguments[0]} may be specified only once.",
        "RAXCLI1007" => "an option may be specified only once.",
        "RAXCLI1012" when diagnostic.Arguments.Count >= 2 => $"{diagnostic.Arguments[1]} requires {diagnostic.Arguments[0]} {ExpectedValueShape(diagnostic.Arguments[0])}.",
        "RAXCLI1013" => "help does not accept additional arguments.",
        // A response file that cannot be read or expanded keeps RunicArtifex.CommandLine's message, which names the file.
        "RAXCLI1017" or "RAXCLI1018" or "RAXCLI1019" or "RAXCLI1020" or "RAXCLI1021" => diagnostic.Message,
        _ => "invalid command invocation.",
    };

    private static bool IsEmitSwitch(string option) => option is
        "--emit-csharp" or "--emit-json" or "--emit-esm";

    private static bool IsSchemaForbiddenOption(string option) =>
        option == "--project" || IsEmitSwitch(option);

    private static int Fatal(string code, string kind, string message, int exitCode, bool usage = false)
    {
        var diagnostic = new CommandDiagnostic(code, kind, message, CommandDiagnosticPhase.Execution, CommandDiagnosticSeverity.Error);
        string humanOutput = usage
            ? $"rax-translations: {message}\n{UsageText(CommandPath.Root)}\n"
            : code is ToolCodes.Output or ToolCodes.Diagnostic
                ? message + "\n"
                : $"rax-translations: {message}\n";
        TranslationsToolCommandModule.PresentAsync(
            CommandOutputMode.Human,
            PresentationConsole,
            CultureInfo.InvariantCulture,
            "rax-translations",
            exitCode,
            null,
            new CommandFault(code, message),
            [diagnostic],
            humanOutput,
            TranslationsToolFailurePresentation.ErrorOnly).AsTask().GetAwaiter().GetResult();
        return exitCode;
    }

    private static string ExpectedValueShape(string option) => option switch
    {
        "--output" or "--directory" => "<directory>",
        "--default-locale" => "<tag>",
        _ => "<value>",
    };

    private static void Present(
        ParseOutcome parsed,
        string command,
        int exitCode,
        TranslationsToolCommandResult? result,
        CommandFault? fault,
        IReadOnlyList<CommandDiagnostic> diagnostics,
        string? humanFailureOutput = null,
        TranslationsToolFailurePresentation failurePresentation = TranslationsToolFailurePresentation.Standard) =>
        TranslationsToolCommandModule.PresentAsync(
            OutputMode(parsed),
            PresentationConsole,
            CultureInfo.InvariantCulture,
            command,
            exitCode,
            result,
            fault,
            diagnostics,
            humanFailureOutput,
            failurePresentation).AsTask().GetAwaiter().GetResult();

    private static CommandOutputMode OutputMode(ParseOutcome parsed)
    {
        if (parsed.OutputClassification is { IsValid: true, Mode: CommandOutputMode mode })
        {
            return mode;
        }

        return CommandOutputMode.Human;
    }

    // Usage failures print the same help as --help for the command, so there is one help text.
    private static string UsageText(CommandPath path) =>
        CommandHelpFormatter.Format(CreateCatalog(), "rax-translations", path).TrimEnd();

    private static CommandPath PathOf(ToolCommand command) => command switch
    {
        ToolCommand.Help => CommandPath.Root,
        ToolCommand.ImportText => new CommandPath(["import-text"]),
        ToolCommand.Import => new CommandPath(["import"]),
        ToolCommand.XliffExport => new CommandPath(["xliff", "export"]),
        ToolCommand.XliffImport => new CommandPath(["xliff", "import"]),
        ToolCommand.ReviewMark => new CommandPath(["review", "mark"]),
        ToolCommand.LocaleAdd => new CommandPath(["locale", "add"]),
        ToolCommand.LocaleRemove => new CommandPath(["locale", "remove"]),
        ToolCommand.OverridesAdd => new CommandPath(["overrides", "add"]),
        ToolCommand.OverridesList => new CommandPath(["overrides", "list"]),
        _ => new CommandPath([command.ToString().ToLowerInvariant()]),
    };


    internal static ToolOperationResult Execute(ToolInvocation invocation, SourceUnitCache? units = null) =>
        Execute(invocation.Command, result => Run(invocation, result, units));

    /// <summary>Runs one command with the tool's failure policy: exceptions become their categories and codes.</summary>
    internal static ToolOperationResult Execute(ToolCommand command, Func<ToolOperationResult, int> run)
    {
        var result = new ToolOperationResult();
        ToolInvocation invocation = new(command, null, ToolEmission.None, null);
        try
        {
            // A failed run is a validation failure (translation diagnostics) unless it chose another category.
            if (run(result) == Success) result.ExitCategory = CommandExitCategory.Success;
            else if (result.ExitCategory == CommandExitCategory.Success) result.ExitCategory = CommandExitCategory.Validation;
        }
        catch (ToolOutputException exception) { result.SetHumanOutput($"error {exception.Message}\n"); result.AddDiagnostic(ToolCodes.Output, "tool-output", SafeDomainMessage(exception.Message, "The requested output could not be written."), CommandDiagnosticSeverity.Error); result.ExitCategory = CommandExitCategory.CommandFailure; }
        catch (ToolDiagnosticException exception) { result.SetHumanOutput(exception.Message + "\n"); result.AddDiagnostic(ToolCodes.Diagnostic, "tool-diagnostic", SafeDomainMessage(exception.Message, "The translations operation reported diagnostics."), CommandDiagnosticSeverity.Error); result.ExitCategory = CommandExitCategory.CommandFailure; }
        catch (ToolUsageException exception) { result.SetHumanOutput($"rax-translations: {exception.Message}\n{UsageText(PathOf(invocation.Command))}\n"); result.AddDiagnostic(ToolCodes.Usage, "tool-usage", SafeDomainMessage(exception.Message, "The translations command arguments are invalid."), CommandDiagnosticSeverity.Error); result.ExitCategory = CommandExitCategory.Usage; }
        catch (TranslationAuthoringException exception)
        {
            string message = exception.Message.Contains("already exists; no files were written", StringComparison.Ordinal)
                ? "already exists; no files were written."
                : exception.Message;
            result.SetHumanOutput($"rax-translations: {exception.Message}\n");
            result.AddDiagnostic(ToolCodes.Authoring, "authoring", message, CommandDiagnosticSeverity.Error);
            result.ExitCategory = CommandExitCategory.Usage;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { result.SetHumanOutput($"rax-translations: {exception.Message}\n"); result.AddDiagnostic(ToolCodes.Io, "io", "The translations input or output could not be accessed.", CommandDiagnosticSeverity.Error); result.ExitCategory = IoCategory(exception); }
        catch (Exception) { result.AddDiagnostic(ToolCodes.Internal, "internal", "The translations command encountered an internal failure.", CommandDiagnosticSeverity.Error); result.ExitCategory = CommandExitCategory.HostFailure; }
        result.ExitCode = ExitCodeOf(result.ExitCategory);
        return result;
    }

    internal static ToolOperationResult ExecuteInit(string directory, string catalog, string defaultLocale, string codeNamespace, string className, IReadOnlyList<string> locales, bool noStarter)
    {
        try
        {
            return Execute(new ToolInvocation(ToolCommand.Init, null, ToolEmission.None,
                new TranslationProjectCreationRequest(directory, catalog, defaultLocale, codeNamespace, className,
                    ParseLocales(locales), !noStarter)));
        }
        catch (ToolUsageException exception)
        {
            return Usage(exception.Message, ToolCommand.Init);
        }
    }

    internal static ToolEmission Emission(bool csharp, bool json, bool esm)
    {
        ToolEmission result = ToolEmission.None;
        if (csharp) result |= ToolEmission.CSharp;
        if (json) result |= ToolEmission.Json;
        if (esm) result |= ToolEmission.Esm;
        return result;
    }

    internal static ToolOperationResult Usage(string message, ToolCommand command)
    {
        var result = new ToolOperationResult { ExitCode = UsageFailure, ExitCategory = CommandExitCategory.Usage };
        result.AddDiagnostic(ToolCodes.Usage, "tool-usage", message, CommandDiagnosticSeverity.Error);
        result.SetHumanOutput($"rax-translations: {message}\n{UsageText(PathOf(command))}\n");
        return result;
    }

    private static List<TranslationProjectLocale> ParseLocales(IReadOnlyList<string> values)
    {
        var locales = new List<TranslationProjectLocale>(values.Count);
        foreach (string value in values)
        {
            int separator = value.IndexOf(':');
            if (separator < 0) locales.Add(new TranslationProjectLocale(value));
            else if (separator > 0 && separator < value.Length - 1 && value.IndexOf(':', separator + 1) < 0) locales.Add(new TranslationProjectLocale(value[..separator], value[(separator + 1)..]));
            else throw new ToolUsageException("--locale expects <tag> or <tag>:<fallback>.");
        }
        return locales;
    }

    private static string SafeDomainMessage(string message, string fallback)
    {
        int marker = message.IndexOf("RAXTR", StringComparison.Ordinal);
        if (marker >= 0 && message.Length >= marker + 7 &&
            char.IsDigit(message[marker + 3]) && char.IsDigit(message[marker + 4]) &&
            char.IsDigit(message[marker + 5]) && char.IsDigit(message[marker + 6]))
        {
            string code = message.Substring(marker, 7);
            if (code == "RAXTR0022")
            {
                string limit = LongestDigits(message);
                return limit.Length == 0
                    ? $"{code}: The requested translations input exceeded its supported size."
                    : $"{code}: The requested translations input exceeded the supported size of {limit} bytes.";
            }

            return message.Contains("reparse point", StringComparison.OrdinalIgnoreCase)
                ? $"{code}: A reparse point was rejected."
                : $"{code}: The requested translations operation was rejected.";
        }

        return message.Contains("reparse point", StringComparison.OrdinalIgnoreCase)
            ? $"A reparse point was rejected{SafeRelativePath(message)}."
            : fallback;
    }

    private static string LongestDigits(string value)
    {
        ReadOnlySpan<char> candidate = default;
        int start = 0;
        while (start < value.Length)
        {
            while (start < value.Length && !char.IsDigit(value[start])) start++;
            int end = start;
            while (end < value.Length && char.IsDigit(value[end])) end++;
            if (end - start > candidate.Length) candidate = value.AsSpan(start, end - start);
            start = end + 1;
        }

        return candidate.ToString();
    }

    private static string SafeRelativePath(string value)
    {
        const string prefix = "documents/";
        int start = value.LastIndexOf(prefix, StringComparison.Ordinal);
        if (start < 0) return string.Empty;
        int end = start;
        while (end < value.Length && value[end] is not '\'' and not '"' and not '\r' and not '\n') end++;
        return $" at {value.Substring(start, end - start)}";
    }

    /// <summary>Runs one invocation into a shared result, for commands that run several projects.</summary>
    internal static int RunInto(ToolInvocation invocation, ToolOperationResult result) => Run(invocation, result, null);

    internal static string Version => ToolVersion;

    private static int Run(ToolInvocation invocation, ToolOperationResult result, SourceUnitCache? units)
    {
        if (invocation.Command == ToolCommand.Help)
        {
            result.WriteOutput(UsageText(CommandPath.Root));
            return Success;
        }

        if (invocation.Command == ToolCommand.Schema)
        {
            IReadOnlyList<ToolArtifact> schemas = SchemaResources.Read();
            ArtifactFiles.WriteAtomically(invocation.OutputPath!, schemas);
            result.WriteOutputLine($"wrote {schemas.Count} schemas.");
            return Success;
        }

        if (invocation.Command == ToolCommand.Init)
        {
            TranslationProjectPlan plan = TranslationProjectScaffolder.Render(invocation.ProjectCreation!);
            string target = TranslationProjectWriter.Create(plan);
            result.WriteOutputLine($"created {plan.Files.Count} translation file(s) in {target}.");
            return Success;
        }

        if (invocation.Command == ToolCommand.ImportText)
            return TextCatalogImport.Run(invocation.ProjectPath!, invocation.TextImport!, invocation.DryRun, result,
                planned => RunSemanticV5(invocation with { Command = ToolCommand.Validate }, planned, result, units));

        CompilerInputs inputs = InputFiles.ReadProject(invocation.ProjectPath!, formerLibrary: invocation.Command == ToolCommand.Generate);
        if (invocation.Command is ToolCommand.Validate or ToolCommand.Generate or ToolCommand.Verify)
            return RunSemanticV5(invocation, inputs, result, units);

        throw new ToolUsageException("The translations command is not supported.");
    }

    private static int RunSemanticV5(ToolInvocation invocation, CompilerInputs inputs, ToolOperationResult result, SourceUnitCache? units)
    {
        // generate --overrides/--locales: a library catalog regenerated for an application (the Vite plugin's dependencies),
        // with the application's override sources and only the locales it needs.
        Ramf2ProjectCompilation compilation = invocation.OverridesPath is not null || invocation.Locales is not null
            ? TranslationCompiler.CompileRamf2OverlayV5(inputs.Project, inputs.Messages, InputFiles.ReadOverrides(invocation.OverridesPath), null, invocation.Locales)
            : units is null
            ? TranslationCompiler.CompileRamf2ProjectV5(inputs.Project, inputs.Messages, null, invocation.PseudoLocales)
            : TranslationCompiler.CompileRamf2ProjectV5(inputs.Project, units.Resolve(inputs.Messages), units.Options, invocation.PseudoLocales);
        compilation = TranslationManifestReader.WithManifestErrors(compilation, inputs.Project.Path, inputs.ManifestError);
        // generate of a library's catalog in the former format (an npm library built with 0.16 or earlier, which the Vite
        // plugin regenerates): read as before, with RAXTR0109.
        if (TranslationCatalogFormats.OfProject(inputs.Project.Path) != TranslationCatalogFormats.Current)
            WriteDiagnostics([new TranslationDiagnostic(FormerFormatCode, TranslationDiagnosticSeverity.Warning, TranslationCatalogFormats.FormerProjectWarning(),
                new TextSourceLocation(inputs.Project.Path, 0, 0, 1, 1, 1, 1))], result);
        // In a build whose source generator reports the same compilation diagnostics, they are
        // omitted here so each appears once, with its help link, from the generator.
        if (!invocation.OmitSourceDiagnostics) WriteDiagnostics(compilation.Diagnostics, result);
        if (!compilation.Success || compilation.Project is null)
        {
            if (invocation.OmitSourceDiagnostics)
                result.SetHumanOutput("rax-translations: translation artifacts were not generated; the C# compilation reports the translation errors.\n");
            return Failed;
        }
        if (invocation.Command == ToolCommand.Validate)
        {
            // The optional review file: translations that predate a source change (RAXTR0090).
            WriteDiagnostics(ReviewFile.Check(inputs, compilation), result);
            result.WriteOutputLine($"validated 1 project(s) and {inputs.Messages.Count} source document(s).");
            return Success;
        }

        if (!Ramf2ProjectV5EmissionEligibility.CanEmit(compilation.Project))
        {
            WriteDiagnostics([new TranslationDiagnostic(
                Ramf2ProjectV5EmissionEligibility.DiagnosticId,
                TranslationDiagnosticSeverity.Error,
                Ramf2ProjectV5EmissionEligibility.Message,
                new TextSourceLocation(inputs.Project.Path, 0, 0, 1, 1, 1, 1))], result);
            return Failed;
        }

        IReadOnlyList<ToolArtifact> artifacts;
        try
        {
            if (invocation.ContractPath is null) artifacts = CompilerOutputAdapter.Render(compilation.Project, invocation.Emission, invocation.SharedRuntime, invocation.OutputPath);
            else
            {
                Ramf2ShippedContractV5 shipped;
                try { shipped = Ramf2ShippedContractV5.Parse(File.ReadAllBytes(invocation.ContractPath)); }
                catch (Exception exception) when (exception is FormatException or IOException or UnauthorizedAccessException)
                {
                    result.AddDiagnostic(ToolCodes.UnsupportedOutput, "unsupported-output", "--contract " + invocation.ContractPath + ": " + exception.Message, CommandDiagnosticSeverity.Error);
                    return Failed;
                }
                if (!string.Equals(shipped.Catalog, compilation.Project.Id, StringComparison.Ordinal))
                {
                    result.AddDiagnostic(ToolCodes.UnsupportedOutput, "unsupported-output", $"--contract {invocation.ContractPath} is of catalog '{shipped.Catalog}', not '{compilation.Project.Id}'.", CommandDiagnosticSeverity.Error);
                    return Failed;
                }
                var skipped = new List<Ramf2ContractPackSkipV5>();
                artifacts = CompilerOutputAdapter.RenderForContract(compilation.Project, shipped, skipped, out IReadOnlyList<string> omittedLocales,
                    out IReadOnlyList<string> droppedLocales);
                // What the shipped release keeps showing its own text for.
                result.WriteOutputLine($"contract: the shipped release is taken to accept the message features of {Ramf2ReleaseFeaturesV5.Release(shipped.FeatureLevel)}, the newest its artifact uses; messages that need a later release are left out.");
                foreach (string locale in omittedLocales) result.WriteOutputLine($"contract: {locale}: the shipped release does not declare this locale; no pack written.");
                foreach (string locale in droppedLocales) result.WriteOutputLine($"contract: {locale}: the current sources no longer declare this locale; the shipped release keeps its own text for it.");
                foreach (Ramf2ContractPackSkipV5 skip in skipped)
                    result.WriteOutputLine($"contract: {skip.Locale} {skip.Key}: {skip.Reason}" + (skip.Detail is null ? "." : $" ({skip.Detail})."));
            }
        }
        catch (ToolDiagnosticException exception)
        {
            result.AddDiagnostic(ToolCodes.UnsupportedOutput, "unsupported-output", exception.Message, CommandDiagnosticSeverity.Error);
            return Failed;
        }
        if (invocation.Command == ToolCommand.Generate)
        {
            ArtifactFiles.WriteAtomically(invocation.OutputPath!, artifacts);
            result.WriteOutputLine($"generated {artifacts.Count} artifact(s).");
            // A dependency catalog (--overrides, --locales, --shared-runtime) owns its <catalog>.esm-v5/ directory: modules of
            // keys or locales an earlier generation had are removed, so nothing stale can satisfy an import.
            if ((invocation.OverridesPath is not null || invocation.Locales is not null || invocation.SharedRuntime) && (invocation.Emission & ToolEmission.Esm) != 0)
            {
                int removed = ArtifactFiles.RemoveStale(invocation.OutputPath!, compilation.Project.Id + ".esm-v5", artifacts);
                if (removed != 0) result.WriteOutputLine($"removed {removed} stale file(s) from {compilation.Project.Id}.esm-v5.");
            }
            return Success;
        }

        IReadOnlyList<string> differences = ArtifactFiles.Verify(invocation.OutputPath!, artifacts);
        if (differences.Count == 0)
        {
            result.WriteOutputLine($"verified {artifacts.Count} artifact(s).");
            return Success;
        }
        for (int index = 0; index < differences.Count; index++)
            result.AddDiagnostic(ToolCodes.Verify, "verify", $"verify: {differences[index]}", CommandDiagnosticSeverity.Error);
        // The sources are valid; the retained output is stale, so the check failed.
        result.ExitCategory = CommandExitCategory.CommandFailure;
        return Failed;
    }

    internal static void ReportDiagnostics(IReadOnlyList<TranslationDiagnostic> diagnostics, ToolOperationResult result) =>
        WriteDiagnostics(diagnostics, result);

    internal static void WriteDiagnostics(IReadOnlyList<TranslationDiagnostic> diagnostics, ToolOperationResult result)
    {
        // Reported under their own RAXTR codes with structured locations, not as RAXCLI diagnostics.
        for (int index = 0; index < diagnostics.Count; index++)
        {
            TranslationDiagnostic diagnostic = diagnostics[index];
            TextSourceLocation location = diagnostic.Location;
            result.AddTranslationDiagnostic(new TranslationsToolDiagnostic(
                diagnostic.Id,
                diagnostic.Severity switch { TranslationDiagnosticSeverity.Error => "error", TranslationDiagnosticSeverity.Warning => "warning", _ => "info" },
                diagnostic.Message,
                location.Path.Replace('\\', '/'),
                location.Line,
                location.Column,
                location.EndLine,
                location.EndColumn,
                RaxReleaseLinks.Diagnostic(diagnostic.Id)));
        }
    }
}

/// <summary>
/// The human output of the translation commands' outcomes. RunicArtifex.CommandLine calls it only in human mode; JSON output
/// stays the default, with the translation diagnostics in the payload or <c>fault.data</c> under their RAXTR codes.
/// </summary>
internal static class ToolOutcomePresenter
{
    internal static async ValueTask PresentAsync(CommandOutcomePresentation<TranslationsToolCommandResult> presentation, CancellationToken cancellationToken)
    {
        CommandDescriptor command = presentation.Command;
        CommandExecutionContext context = presentation.Context;
        CommandOutcome<TranslationsToolCommandResult> outcome = presentation.Outcome;
        int exitCode = presentation.ExitCode;
        IReadOnlyList<CommandDiagnostic> diagnostics = presentation.Diagnostics;
        IReadOnlyList<TranslationsToolDiagnostic> translation = ToolHostOperations.TranslationDiagnostics(outcome);
        if (translation.Count != 0)
            await context.Console.WriteErrorAsync(ToolOperationResult.FormatHuman(translation).AsMemory(), cancellationToken).ConfigureAwait(false);
        await TranslationsToolCommandModule.PresentAsync(
            context.OutputMode,
            context.Console,
            context.Culture,
            context.Path.Count == 0 ? command.Name : context.Path.ToString(),
            exitCode,
            outcome.Succeeded ? outcome.Value : null,
            outcome.Fault,
            diagnostics,
            outcome.HumanOutput,
            SelectFailurePresentation(outcome, diagnostics, translation.Count != 0),
            cancellationToken).ConfigureAwait(false);
    }

    private static TranslationsToolFailurePresentation SelectFailurePresentation(
        CommandOutcome<TranslationsToolCommandResult> outcome,
        IReadOnlyList<CommandDiagnostic> diagnostics,
        bool hasTranslationDiagnostics)
    {
        if (outcome.Succeeded) return TranslationsToolFailurePresentation.Standard;
        // A verify difference is a command failure that reports its differences like diagnostics.
        if (outcome.ExitCategory != CommandExitCategory.Validation && !HasApplicationDiagnostic(diagnostics)) return TranslationsToolFailurePresentation.ErrorOnly;
        // Translation diagnostics are the report; the generic fault line would only repeat them.
        if (hasTranslationDiagnostics) return TranslationsToolFailurePresentation.DiagnosticsOnly;
        if (diagnostics.Count == 0 && outcome.HumanOutput is { Length: > 0 }) return TranslationsToolFailurePresentation.OutputOnly;
        return diagnostics.Count != 0 && HasApplicationDiagnostic(diagnostics)
            ? TranslationsToolFailurePresentation.DiagnosticsOnly
            : TranslationsToolFailurePresentation.Standard;
    }

    private static bool HasApplicationDiagnostic(IReadOnlyList<CommandDiagnostic> diagnostics)
    {
        foreach (CommandDiagnostic diagnostic in diagnostics)
        {
            if (diagnostic.Code is ToolCodes.Verify or ToolCodes.UnsupportedOutput or ToolCodes.Import or ToolCodes.InterchangeDocument) return true;
        }

        return false;
    }
}

internal sealed class ToolExecutionScopeFactory : ICommandExecutionScopeFactory
{
    internal static ToolExecutionScopeFactory Instance { get; } = new();
    public ICommandExecutionScope CreateScope() => ToolExecutionScope.Instance;

    private sealed class ToolExecutionScope : ICommandExecutionScope
    {
        internal static ToolExecutionScope Instance { get; } = new();
        public IServiceProvider Services { get; } = ToolServices.Instance;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ToolServices : IServiceProvider
    {
        internal static ToolServices Instance { get; } = new();
        public object? GetService(Type serviceType) => serviceType == typeof(ITranslationsToolCommandOperations) ? ToolHostOperations.Instance : null;
    }
}

internal sealed class ToolHostOperations : ITranslationsToolCommandOperations
{
    internal static ToolHostOperations Instance { get; } = new();

    public CommandOutcome<TranslationsToolCommandResult> Execute(TranslationsToolCommandRequest request)
    {
        // D079.25, D099.4: a variable of a former name, which the tool no longer reads, fails the command before it starts.
        ToolOperationResult result = RenamedEnvironment.Failure(Environment.GetEnvironmentVariable) ?? (request.Command switch
        {
            "init" => Program.ExecuteInit(request.Directory!, request.Catalog!, request.DefaultLocale!, request.Namespace!, request.ClassName!, request.Locales ?? [], request.NoStarter),
            "validate" => ExecuteValidate(request),
            "generate" or "verify" when request.Contract is not null && request.EmitCSharp | request.EmitEsm | !request.EmitJson =>
                Program.Usage("--contract builds locale-v5 JSON for a shipped release; pass --emit-json and no other --emit-* option.", request.Command == "generate" ? ToolCommand.Generate : ToolCommand.Verify),
            "generate" => ExecuteCompilation(request, ToolCommand.Generate, request.Output, Program.Emission(request.EmitCSharp, request.EmitJson, request.EmitEsm), OmitSourceDiagnostics()),
            "verify" => ExecuteCompilation(request, ToolCommand.Verify, request.Output, Program.Emission(request.EmitCSharp, request.EmitJson, request.EmitEsm), OmitSourceDiagnostics()),
            "schema" => Program.Execute(new ToolInvocation(ToolCommand.Schema, request.Output, ToolEmission.None, null)),
            "import-text" => ExecuteImport(request),
            "import" => ExecuteInterchange(request, ToolCommand.Import, (project, result) =>
                CatalogImport.Run(project, new TranslationCatalogImportRequest(request.From!, request.Source!, request.Locales ?? [], request.Group, request.Overwrite), request.DryRun, result)),
            "xliff export" => ExecuteInterchange(request, ToolCommand.XliffExport, (project, result) =>
                InterchangeOperations.Export(project, request.Output!, request.Locales ?? [], request.Review, result)),
            "xliff import" when request.Source is not null && request.FormerSource is not null =>
                Program.Usage("--input and --source name the same XLIFF document; pass --input only.", ToolCommand.XliffImport),
            "xliff import" when (request.Source ?? request.FormerSource) is null =>
                Program.Usage("xliff import requires --input <path>, the XLIFF document to import.", ToolCommand.XliffImport),
            "xliff import" => ExecuteInterchange(request, ToolCommand.XliffImport, (project, result) =>
                InterchangeOperations.Import(project, (request.Source ?? request.FormerSource)!, request.SourceChanged, request.WriteReview, request.DryRun, result, request.FailOn)),
            "review mark" => ExecuteInterchange(request, ToolCommand.ReviewMark, (project, result) =>
                InterchangeOperations.Mark(project, request.Keys ?? [], request.Locales![0], request.State!, request.Note, result)),
            "locale add" => ExecuteInterchange(request, ToolCommand.LocaleAdd, (project, result) =>
                LocaleOperations.Add(project, request.Tag!, request.Fallback, request.DryRun, result)),
            "locale remove" => ExecuteInterchange(request, ToolCommand.LocaleRemove, (project, result) =>
                LocaleOperations.Remove(project, request.Tag!, request.DryRun, result)),
            "overrides add" => ExecuteInterchange(request, ToolCommand.OverridesAdd, (project, result) =>
                OverridesOperations.Add(project, request.Catalog!, request.Tag!, request.Keys ?? [], request.DryRun, result)),
            "overrides list" => ExecuteInterchange(request, ToolCommand.OverridesList, OverridesOperations.List),
            _ => new ToolOperationResult { ExitCode = Program.UsageFailure, ExitCategory = CommandExitCategory.Usage },
        });
        var report = new TranslationsToolCommandResult(result.Output, string.Empty) { Diagnostics = result.TranslationDiagnostics, Interchange = result.Interchange };
        if (result.ExitCode == 0) return CommandOutcome.Success(report, result.Diagnostics);
        var fault = result.Fault ?? new CommandFault(ToolCodes.CommandFailed, "The translations command could not be completed.");
        string? humanOutput = result.HumanOutput ?? (result.Output.Length == 0 ? null : result.Output + Environment.NewLine);
        return result.TranslationDiagnostics.Count == 0 && result.Interchange is null
            ? CommandOutcome.Failure<TranslationsToolCommandResult>(result.ExitCategory, fault, result.Diagnostics, humanOutput)
            : CommandOutcome.Failure<TranslationsToolCommandResult>(
                result.ExitCategory,
                fault,
                result.Diagnostics,
                humanOutput,
                failureData: CommandFailureData.Create(PayloadType, report, TranslationsToolCommandJsonContext.Default.TranslationsToolCommandResult));
    }

    private const string PayloadType = "rax.translations.tool/1";

    // validate: every --project into one result, then the optional SARIF report of all their diagnostics.
    private static ToolOperationResult ExecuteValidate(TranslationsToolCommandRequest request)
    {
        IReadOnlyList<string> projects = request.Projects is { Count: > 0 } several ? several
            : DefaultProject() is { } found ? [found] : [];
        if (projects.Count == 0)
            return Program.Usage("no rax.json in the current directory or in ./translations; pass --project <directory>.", ToolCommand.Validate);
        return Program.Execute(ToolCommand.Validate, result =>
        {
            int exit = Program.Success;
            var faults = new List<string>();
            try
            {
                foreach (string project in projects)
                {
                    try
                    {
                        if (Program.RunInto(new ToolInvocation(ToolCommand.Validate, null, ToolEmission.None, null, project, PseudoLocales: request.PseudoLocales), result) != Program.Success) exit = 1;
                    }
                    // A project that cannot be read (no rax.json, an inaccessible file) does not stop the others: with
                    // several projects it is reported, and the SARIF report records it as a run-level notification.
                    catch (Exception exception) when (exception is ToolUsageException or IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        faults.Add($"The project '{project}' could not be validated: {exception.Message}");
                        if (projects.Count == 1) throw;
                        result.WriteOutputLine($"rax-translations: {faults[^1]}");
                        result.AddDiagnostic(exception is ToolUsageException ? ToolCodes.Usage : ToolCodes.Io, exception is ToolUsageException ? "tool-usage" : "io", faults[^1], CommandDiagnosticSeverity.Error);
                        if (result.ExitCategory is CommandExitCategory.Success or CommandExitCategory.Validation)
                            result.ExitCategory = exception is ToolUsageException or ArgumentException ? CommandExitCategory.Usage : CommandExitCategory.CommandFailure;
                        exit = 1;
                    }
                }
            }
            finally
            {
                if (request.Sarif is { Length: > 0 } sarif)
                {
                    string currentDirectory = Path.GetFullPath(Environment.CurrentDirectory);
                    string path = Path.GetFullPath(sarif, currentDirectory);
                    InterchangeOperations.WriteFile(path, SarifReport.Render(result.AllTranslationDiagnostics, Program.Version, currentDirectory, faults));
                    result.WriteOutputLine($"wrote {InputFiles.DisplayPath(path, currentDirectory)} ({result.AllTranslationDiagnostics.Count} result(s)).");
                }
            }
            return exit;
        });
    }

    private static ToolOperationResult ExecuteImport(TranslationsToolCommandRequest request)
    {
        string? project = string.IsNullOrWhiteSpace(request.Project) ? DefaultProject() : request.Project;
        if (project is null)
            return Program.Usage("no rax.json in the current directory or in ./translations; pass --project <directory>.", ToolCommand.ImportText);
        return Program.Execute(new ToolInvocation(ToolCommand.ImportText, null, ToolEmission.None, null, project, request.DryRun,
            TextImport: new TextImportRequest(request.Group ?? string.Empty, request.Tables ?? [], request.BaseTexts)));
    }

    private static ToolOperationResult ExecuteInterchange(TranslationsToolCommandRequest request, ToolCommand command, Func<string, ToolOperationResult, int> run)
    {
        string? project = string.IsNullOrWhiteSpace(request.Project) ? DefaultProject() : request.Project;
        if (project is null)
            return Program.Usage("no rax.json in the current directory or in ./translations; pass --project <directory>.", command);
        return Program.Execute(command, result => run(project, result));
    }

    // The translation diagnostics of a result: the payload of a success, fault.data of a failure.
    internal static IReadOnlyList<TranslationsToolDiagnostic> TranslationDiagnostics(CommandOutcome<TranslationsToolCommandResult> outcome)
    {
        if (outcome.Succeeded) return outcome.Value?.Diagnostics ?? [];
        return outcome.FailureData is { } data && data.TryGet(PayloadType, TranslationsToolCommandJsonContext.Default.TranslationsToolCommandResult, out TranslationsToolCommandResult? report) && report is not null
            ? report.Diagnostics
            : [];
    }

    private static ToolOperationResult ExecuteCompilation(
        TranslationsToolCommandRequest request,
        ToolCommand command,
        string? output,
        ToolEmission emission,
        bool omitSourceDiagnostics = false)
    {
        string? project = string.IsNullOrWhiteSpace(request.Project) ? DefaultProject() : request.Project;
        if (project is null)
            return Program.Usage("no rax.json in the current directory or in ./translations; pass --project <directory>.", command);
        if ((request.Overrides is not null || request.TargetLocales is not null || request.SharedRuntime) && request.Contract is not null)
            return Program.Usage("--overrides, --locales and --shared-runtime cannot be combined with --contract.", command);
        if (request.TargetLocales is { } targetLocales)
        {
            // A typo would otherwise ship the library's base text only.
            if (targetLocales.Count == 0) return Program.Usage("--locales needs at least one locale tag.", command);
            foreach (string locale in targetLocales)
                if (!TranslationCompiler.TryCanonicalizeLocale(locale, out _))
                    return Program.Usage($"--locales: '{locale}' is not a valid BCP 47 locale tag.", command);
        }
        return Program.Execute(new ToolInvocation(command, output, emission, null, project, OmitSourceDiagnostics: omitSourceDiagnostics, PseudoLocales: request.PseudoLocales,
            ContractPath: request.Contract, OverridesPath: request.Overrides, Locales: request.TargetLocales, SharedRuntime: request.SharedRuntime));
    }

    // RunicArtifex.Translations.Build sets this when its source generator reports the same compilation
    // diagnostics, so a build shows each one once, with its help link.
    internal const string OmitSourceDiagnosticsVariable = "RAX_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS";

    private static bool OmitSourceDiagnostics() => Environment.GetEnvironmentVariable(OmitSourceDiagnosticsVariable) == "true";

    // Without --project: the current directory when it holds rax.json, else the conventional
    // ./translations directory that the templates, init and RunicArtifex.Translations.Build use.
    internal static string? DefaultProject()
    {
        if (File.Exists("rax.json")) return ".";
        return File.Exists(Path.Combine("translations", "rax.json")) ? "translations" : null;
    }
}

/// <summary>
/// The tool's own codes. Diagnostics use rax-translations' block <c>RCLI82xx</c> of the
/// RunicArtifex.CommandLine application range; the fault of a failed command is an <c>RAXTR</c> code. Each has an entry in
/// docs/guides/translations/diagnostics.md.
/// </summary>
internal static class ToolCodes
{
    /// <summary>The fault of a failed translations command; its diagnostics name the cause.</summary>
    internal const string CommandFailed = "RAXTR0087";
    /// <summary>The fault of an <c>import-text</c> whose input cannot be imported; <see cref="Import"/> lists the problems.</summary>
    internal const string ImportRejected = "RAXTR0088";
    internal const string Output = "RAXCLI8201";
    internal const string Diagnostic = "RAXCLI8202";
    internal const string Usage = "RAXCLI8203";
    internal const string Authoring = "RAXCLI8204";
    internal const string Io = "RAXCLI8205";
    internal const string Internal = "RAXCLI8206";
    internal const string Verify = "RAXCLI8211";
    internal const string UnsupportedOutput = "RAXCLI8213";
    internal const string Import = "RAXCLI8214";
    /// <summary>The fault of an <c>xliff</c> or <c>review</c> command whose document cannot be used; <see cref="InterchangeDocument"/> names the problem.</summary>
    internal const string InterchangeRejected = "RAXTR0092";
    /// <summary>An XLIFF document or review file that cannot be exported, imported or read, with its interchange code.</summary>
    internal const string InterchangeDocument = "RAXCLI8215";
    /// <summary>A warning: one XLIFF unit was refused and the rest of the document applied.</summary>
    internal const string InterchangeUnit = "RAXCLI8216";
    /// <summary>The fault of a <c>status</c> whose locale is below its <c>--min-coverage</c>.</summary>
    internal const string CoverageBelowThreshold = "RAXTR0099";
}

internal sealed class ToolDiagnosticException : Exception
{
    internal ToolDiagnosticException(string message)
        : base(message)
    {
    }
}
