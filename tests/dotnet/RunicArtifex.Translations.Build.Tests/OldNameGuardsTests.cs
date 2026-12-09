using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Tool;
using System.Threading.Tasks;
using TUnit.Core;

namespace RunicArtifex.Translations.Build.Tests;

// The old-name guards of the Runic Artifex rename (D079.11): build/RunicArtifex.Translations.RenamedNames.targets is generated
// by eng/rename/old-names.mjs from eng/rename/old-names.json. 0.16 shipped the lists empty; 0.17, the rename release, filled the
// package and MSBuild lists, and 0.18 the environment list (D099.4), which the tool also reports from the generated
// RenamedEnvironmentVariables.g.cs. These cases run the generator (with Bun) on the shipped input and on a test-only list, and
// the tool with former variables set.
internal sealed class OldNameGuardsTests
{
    private static readonly string Input = RepositoryPaths.Resolve("eng", "rename", "old-names.json");
    private static readonly string Generator = RepositoryPaths.Resolve("eng", "rename", "old-names.mjs");
    private static readonly string[] Kinds = ["packages", "msbuild", "environment"];
    private static readonly string[] QuietBuilds = ["-p:DesignTimeBuild=true", "-p:_TargetAssemblyProjectName=App"];

    [Test, DisplayName("old-name guards: the shipped guard files match eng/rename/old-names.json, which lists the names 0.16 shipped")]
    public void ShippedFileIsCurrent()
    {
        ProcessResult check = Run(RepositoryPaths.Root, "bun", [Generator, "--check"]);
        Assert.Equal(0, check.ExitCode, "Regenerate with bun eng/rename/old-names.mjs:\n" + check.Combined);
        JsonNode input = JsonNode.Parse(File.ReadAllText(Input))!;
        Assert.Equal(8, input["packages"]!.AsArray().Count, "0.17 lists the 8 package IDs that 0.16 shipped");
        Assert.Equal(33, input["msbuild"]!.AsArray().Count, "0.17 lists 33 public build properties and items of 0.16");
        // A library packed before the rename declares its catalog with the former item, which the build still reads (P6).
        Assert.False(input["msbuild"]!.AsArray().Any(entry => (string)entry!["new"]! == "RaxTranslationsPackedCatalog"), "the packed-catalog item is not guarded");
        // The two variables 0.16 read that 0.17 reads only by their RAX_ names (D099.4). Not listed: the in-page editing
        // allow list removed in 0.13, which the Vite plugin still reads under its former name to warn, and the editor's
        // manifest variable, which only this repository's editor build reads (eng/rename/README.md, the review).
        Assert.Equal("RUNIC_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS>RAX_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS|RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS>RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS", // rax-rename: keep
            string.Join('|', input["environment"]!.AsArray().Select(entry => $"{entry!["old"]}>{entry!["new"]}")));
        Assert.Equal(input["environment"]!.AsArray().Count, RenamedEnvironmentVariables.Names.Length, "the tool's list is generated from the input");
        Assert.Equal(Ramf2LanguageServer.SettleDiagnosticsVariable, RenamedEnvironmentVariables.Names[1].New);
        Assert.Equal("RAXTR0110|RAXTR0086|RAXTR0111",
            string.Join('|', Kinds.Select(kind => (string)input["family"]!["diagnostics"]![kind]!)));
        string targets = File.ReadAllText(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.targets"));
        Assert.Contains("<Import Project=\"RunicArtifex.Translations.RenamedNames.targets\" Condition=\"'$(_RaxTranslationsRenamedNamesImported)' != 'true'\" />", targets);
    }

    [Test, DisplayName("old-name guards: empty lists report nothing")]
    public void EmptyListsReportNothing()
    {
        using TemporaryDirectory temporary = Fixture(packages: [], msbuild: [], environment: []);
        ProcessResult result = Build(temporary);
        Assert.Equal(0, result.ExitCode, result.Combined);
        Assert.False(result.Combined.Contains("RAXTR0", StringComparison.Ordinal), result.Combined);
    }

    [Test, DisplayName("old-name guards: a test-only list reports each old name once and names the new one")]
    public void ListedNamesAreReportedOnce()
    {
        using TemporaryDirectory temporary = Fixture(
            packages: [("Runic.Example.Direct", "RunicArtifex.Example.Direct", null), ("Runic.Example.Transitive", "RunicArtifex.Example.Transitive", null),
                ("Runic.Example.Absent", "RunicArtifex.Example.Absent", null)],
            msbuild: [("RunicExampleProperty", "RaxExampleProperty", "property"), ("RunicExampleItem", "RaxExampleItem", "item"),
                ("RunicExampleUnset", "RaxExampleUnset", "property")],
            environment: [("RUNIC_EXAMPLE_SET", "RAX_EXAMPLE_SET", null), ("RUNIC_EXAMPLE_UNSET", "RAX_EXAMPLE_UNSET", null)]);
        ProcessResult result = Build(temporary);
        Assert.True(result.ExitCode != 0, result.Combined);
        string[] errors = result.Combined.Split('\n').Select(line => line.Trim()).Where(line => line.Contains(": error ", StringComparison.Ordinal)).ToArray();
        // The file is imported twice, as two packages could ship it; the import guard keeps one copy.
        Assert.Equal(5, errors.Length, result.Combined);
        string[] expected =
        [
            "error RAXTR0086: The Runic Artifex Translations build property RunicExampleProperty is renamed to RaxExampleProperty. The old name no longer applies; rename it in App.proj, its imports or the command line.",
            "error RAXTR0086: The Runic Artifex Translations build item RunicExampleItem is renamed to RaxExampleItem.",
            "error RAXTR0111: The environment variable RUNIC_EXAMPLE_SET is renamed to RAX_EXAMPLE_SET. The old name no longer applies; set RAX_EXAMPLE_SET instead",
            "error RAXTR0110: App references the package Runic.Example.Direct, directly or through another package. It is renamed to RunicArtifex.Example.Direct, and packages of the old and the new names do not work together. Run rax migrate",
            "error RAXTR0110: App references the package Runic.Example.Transitive, directly or through another package. It is renamed to RunicArtifex.Example.Transitive,",
        ];
        foreach (string text in expected)
            Assert.Equal(1, errors.Count(line => line.Contains(text, StringComparison.Ordinal)), $"{text}\n{result.Combined}");
    }

    [Test, DisplayName("old-name guards: WPF's temporary markup project and a design-time build report nothing")]
    public void TemporaryAndDesignTimeBuildsReportNothing()
    {
        using TemporaryDirectory temporary = Fixture(packages: [("Runic.Example.Direct", "RunicArtifex.Example.Direct", null)],
            msbuild: [("RunicExampleProperty", "RaxExampleProperty", "property")], environment: [("RUNIC_EXAMPLE_SET", "RAX_EXAMPLE_SET", null)]);
        foreach (string argument in QuietBuilds)
        {
            ProcessResult result = Build(temporary, argument);
            Assert.Equal(0, result.ExitCode, argument + "\n" + result.Combined);
        }
    }

    [Test, DisplayName("old-name guards: a former variable set beside its new name, or empty, reports nothing")]
    public void FormerVariableBesideItsNewNameIsQuiet()
    {
        using TemporaryDirectory temporary = Fixture(packages: [], msbuild: [], environment: [("RUNIC_EXAMPLE_SET", "RAX_EXAMPLE_SET", null)]);
        foreach (var environment in new[]
        {
            new Dictionary<string, string> { ["RUNIC_EXAMPLE_SET"] = "1", ["RAX_EXAMPLE_SET"] = "1" },
            new Dictionary<string, string> { ["RUNIC_EXAMPLE_SET"] = "" },
        })
        {
            ProcessResult result = Run(temporary.Path, "dotnet", BuildArguments, environment);
            Assert.Equal(0, result.ExitCode, result.Combined);
            Assert.False(result.Combined.Contains("RAXTR0111", StringComparison.Ordinal), result.Combined);
        }
    }

    private const string Settle = "RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS"; // rax-rename: keep
    private const string Omit = "RUNIC_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS"; // rax-rename: keep

    [Test, DisplayName("old-name guards: the tool names the new variable for one or several former ones, never a value, and is quiet beside the new name")]
    public void ToolMessageNamesTheNewVariables()
    {
        Assert.Equal(null, RenamedEnvironment.Fault(_ => null));
        Assert.Equal(null, RenamedEnvironment.Fault(name => name == Settle ? "" : null));
        Assert.Equal(null, RenamedEnvironment.Fault(name => name is Settle or "RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS" ? "1" : null));
        string one = RenamedEnvironment.Fault(name => name == Settle ? "secret-value" : null)!;
        Assert.Contains($"The environment variable {Settle} is set, but Translations 0.17 renamed it to RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS", one);
        Assert.Contains("rax migrate --include-scripts", one);
        Assert.False(one.Contains("secret-value", StringComparison.Ordinal), one);
        string both = RenamedEnvironment.Fault(name => name is Settle or Omit ? "1" : null)!;
        Assert.Contains($"{Omit} (now RAX_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS), {Settle} (now RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS)", both);
    }

    [Test, DisplayName("old-name guards: a former variable fails a tool command with RAXTR0111 and exit code 2, as human or JSON output")]
    public void ToolCommandFailsOnAFormerVariable()
    {
        using TemporaryDirectory temporary = new();
        var former = new Dictionary<string, string> { [Settle] = "1" };
        ProcessResult human = Tool(temporary, former, "validate");
        Assert.Equal(2, human.ExitCode, human.Combined);
        Assert.Contains($"rax-translations: error RAXTR0111: The environment variable {Settle} is set, but Translations 0.17 renamed it to RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS", human.Combined);

        ProcessResult json = Tool(temporary, former, "--format", "json", "validate");
        Assert.Equal(2, json.ExitCode, json.Combined);
        using JsonDocument envelope = JsonDocument.Parse(json.StandardOutput);
        Assert.Equal(false, envelope.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal("RAXTR0111", envelope.RootElement.GetProperty("fault").GetProperty("code").GetString());

        // Beside its new name the former one is quiet: validate fails only for the missing project.
        ProcessResult beside = Tool(temporary, new Dictionary<string, string> { [Settle] = "1", ["RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS"] = "1" }, "validate");
        Assert.False(beside.Combined.Contains("RAXTR0111", StringComparison.Ordinal), beside.Combined);
        Assert.Contains("no rax.json", beside.Combined);
    }

    [Test, DisplayName("old-name guards: help, version and --extension-info run with a former variable; lsp and serve stop before they start")]
    public void ToolMetadataRunsAndServersStop()
    {
        using TemporaryDirectory temporary = new();
        var former = new Dictionary<string, string> { [Omit] = "true" };
        foreach (string[] arguments in new[] { new[] { "--help" }, ["--version"], ["--extension-info"] })
        {
            ProcessResult result = Tool(temporary, former, arguments);
            Assert.Equal(0, result.ExitCode, string.Join(' ', arguments) + "\n" + result.Combined);
        }

        foreach (string server in new[] { "lsp", "serve" })
        {
            ProcessResult result = Tool(temporary, former, server);
            Assert.Equal(2, result.ExitCode, server + "\n" + result.Combined);
            Assert.Equal(string.Empty, result.StandardOutput, "standard output is the protocol");
            Assert.Contains($"rax-translations: error RAXTR0111: The environment variable {Omit} is set", result.StandardError);
        }
    }

    // The tool, with standard input closed, so a server that started would see the end of its input and stop.
    private static ProcessResult Tool(TemporaryDirectory temporary, IReadOnlyDictionary<string, string> environment, params string[] arguments)
    {
        Assert.True(File.Exists(RepositoryPaths.ToolAssembly), $"Tool assembly is missing: {RepositoryPaths.ToolAssembly}");
        return Run(temporary.Path, "dotnet", [RepositoryPaths.ToolAssembly, .. arguments], environment);
    }

    // A project that sets old names of every kind (RunicExampleProperty, the RunicExampleItem item, a direct and, as NuGet
    // resolves it, a transitive package reference, and RUNIC_EXAMPLE_SET) and imports the guard file of the given lists twice.
    private static TemporaryDirectory Fixture(
        (string Old, string New, string? Kind)[] packages, (string Old, string New, string? Kind)[] msbuild, (string Old, string New, string? Kind)[] environment)
    {
        TemporaryDirectory temporary = new();
        JsonObject input = JsonNode.Parse(File.ReadAllText(Input))!.AsObject();
        JsonObject family = input["family"]!.AsObject();
        family["root"] = temporary.Path;
        family["outputs"] = new JsonArray("first/RunicArtifex.Translations.RenamedNames.targets", "second/RunicArtifex.Translations.RenamedNames.targets");
        family.Remove("environmentSource"); // the tool's C# list; these builds read only the targets
        static JsonArray List((string Old, string New, string? Kind)[] entries) => new(entries.Select(entry =>
        {
            JsonObject item = new() { ["old"] = entry.Old, ["new"] = entry.New };
            if (entry.Kind is not null) item["kind"] = entry.Kind;
            return (JsonNode)item;
        }).ToArray());
        input["packages"] = List(packages);
        input["msbuild"] = List(msbuild);
        input["environment"] = List(environment);
        Directory.CreateDirectory(temporary.Resolve("first"));
        Directory.CreateDirectory(temporary.Resolve("second"));
        File.WriteAllText(temporary.Resolve("old-names.json"), input.ToJsonString(), new UTF8Encoding(false));
        ProcessResult generated = Run(temporary.Path, "bun", [Generator, "--input", temporary.Resolve("old-names.json")]);
        Assert.Equal(0, generated.ExitCode, generated.Combined);
        File.WriteAllText(temporary.Resolve("App.proj"), """
            <Project>
              <PropertyGroup>
                <RunicExampleProperty>old</RunicExampleProperty>
              </PropertyGroup>
              <ItemGroup>
                <RunicExampleItem Include="one;two" />
                <PackageReference Include="runic.example.direct" Version="1.0.0" />
                <PackageDependencies Include="Runic.Example.Transitive" />
              </ItemGroup>
              <Import Project="first/RunicArtifex.Translations.RenamedNames.targets" Condition="'$(_RaxTranslationsRenamedNamesImported)' != 'true'" />
              <Import Project="second/RunicArtifex.Translations.RenamedNames.targets" Condition="'$(_RaxTranslationsRenamedNamesImported)' != 'true'" />
              <Target Name="PrepareForBuild" />
              <Target Name="ResolvePackageAssets" />
            </Project>
            """, new UTF8Encoding(false));
        return temporary;
    }

    private static readonly string[] BuildArguments =
        ["msbuild", "App.proj", "-t:PrepareForBuild;ResolvePackageAssets", "-nologo", "-noAutoResponse", "-nodeReuse:false", "-v:m", "-clp:NoSummary"];

    private static ProcessResult Build(TemporaryDirectory temporary, params string[] arguments) => Run(temporary.Path, "dotnet",
        [.. BuildArguments, .. arguments], new Dictionary<string, string> { ["RUNIC_EXAMPLE_SET"] = "1" });

    private static ProcessResult Run(string directory, string command, string[] arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        ProcessStartInfo start = new(command)
        {
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        start.Environment["DOTNET_NOLOGO"] = "1";
        foreach ((string name, string value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {command}.");
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"{command} did not finish: {string.Join(' ', arguments)}");
        }

        Task.WaitAll(output, error);
        return new ProcessResult(process.ExitCode, output.Result, error.Result);
    }
}
