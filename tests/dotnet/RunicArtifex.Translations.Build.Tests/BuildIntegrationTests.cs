using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using TUnit.Core;

namespace RunicArtifex.Translations.Build.Tests;

internal sealed class BuildIntegrationTests
{
    [Test, DisplayName("build props and targets expose stable import sentinels")]
    public void ImportsExposeSentinels()
    {
        using TemporaryDirectory temporary = CreateConsumer(false);
        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Consumer.csproj", "/nologo", "/t:DumpTranslationItems", "/v:minimal");
        Assert.Equal(0, result.ExitCode, result.Combined);
        string dump = File.ReadAllText(temporary.Resolve("dump.txt"), Encoding.UTF8).Replace('\\', '/');
        Assert.Contains("PropsImported=true", dump); Assert.Contains("TargetsImported=true", dump); Assert.Contains("Hello|Mf2", dump);
    }

    [Test, DisplayName("build tracks the nearest tool manifest above the project")]
    public void RepositoryToolManifestIsTracked()
    {
        using TemporaryDirectory temporary = new();
        Directory.CreateDirectory(temporary.Resolve(".config")); Directory.CreateDirectory(temporary.Resolve("src", "App"));
        File.WriteAllText(temporary.Resolve(".config", "dotnet-tools.json"), "{\"version\":1,\"isRoot\":true,\"tools\":{}}\n", new UTF8Encoding(false));
        string props = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.props"));
        File.WriteAllText(temporary.Resolve("src", "App", "Probe.proj"), $"""<Project><Import Project="{props}" /></Project>""", new UTF8Encoding(false));
        ProcessResult result = Processes.DotNet(temporary.Resolve("src", "App"), "msbuild", "Probe.proj", "/nologo", "-getItem:RaxTranslationsToolInput");
        Assert.Equal(0, result.ExitCode, result.Combined);
        Assert.Contains(temporary.Path.Replace('\\', '/') + "/.config/dotnet-tools.json", result.StandardOutput.Replace("\\\\", "/").Replace('\\', '/'));
    }

    // The editor runs the source-built tool through dotnet run, which no tool manifest describes. Without its sources as
    // generation inputs, a compiler change (such as the generated ESM runtime) left the editor's catalog stale under obj/.
    [Test, DisplayName("the editor regenerates its catalog when the source-built tool changes")]
    public void EditorTracksSourceToolInputs()
    {
        ProcessResult result = Processes.DotNet(RepositoryPaths.Resolve("apps", "translations-editor"), "msbuild", "RunicArtifex.Translations.Editor.csproj", "/nologo", "-getItem:RaxTranslationsToolInput");
        Assert.Equal(0, result.ExitCode, result.Combined);
        string items = result.StandardOutput.Replace("\\\\", "/").Replace('\\', '/');
        foreach (string input in new[] { "tools/RunicArtifex.Translations.Compiler/Generation/Ramf2EsmRuntimeV5.js", "tools/RunicArtifex.Translations.Compiler/Generation/Ramf2EsmOutputRendererV5.cs",
            "tools/RunicArtifex.Translations.Tool/Program.cs", "tools/RunicArtifex.Translations.Tool/TranslationsToolCommandModule.cs", "packages/dotnet/RunicArtifex.Translations.Tooling/TranslationInterchange.cs" })
            Assert.Contains(RepositoryPaths.Resolve(input.Split('/')).Replace('\\', '/'), items);
        Assert.True(!items.Contains("/bin/", StringComparison.Ordinal) && !items.Contains("/obj/", StringComparison.Ordinal), "Build output is a tool input.");
    }

    [Test, DisplayName("build discovers direct MF2 sources and generates semantic artifacts")]
    public void DirectMf2GenerationIsIncremental()
    {
        using TemporaryDirectory temporary = CreateConsumer(true);
        byte[] projectBefore = File.ReadAllBytes(temporary.Resolve("translations", "rax.json"));
        byte[] sourceBefore = File.ReadAllBytes(temporary.Resolve("translations", "en", "Hello.mf2"));
        ProcessResult first = Build(temporary);
        Assert.Equal(0, first.ExitCode, first.Combined);
        string output = FindGeneratedDirectory(temporary, "minimal.en.locale-v5.json");
        Assert.True(File.Exists(Path.Combine(output, "minimal.asset-manifest-v1.json")), "Default build omitted semantic asset manifest.");
        Assert.True(File.Exists(Path.Combine(output, "minimal.esm-v5", "web-module-manifest-v3.json")), "Default build omitted semantic ESM output.");
        Assert.False(File.Exists(Path.Combine(output, "minimal.translations-v1.d.ts")), "Default build emitted retired TypeScript output.");
        Assert.True(projectBefore.AsSpan().SequenceEqual(File.ReadAllBytes(temporary.Resolve("translations", "rax.json"))), "Build changed the project source.");
        Assert.True(sourceBefore.AsSpan().SequenceEqual(File.ReadAllBytes(temporary.Resolve("translations", "en", "Hello.mf2"))), "Build changed the direct MF2 source.");
        string stamp = Path.Combine(output, ".generate.stamp"); DateTime firstWrite = File.GetLastWriteTimeUtc(stamp);
        ProcessResult unchanged = Build(temporary, true); Assert.Equal(0, unchanged.ExitCode, unchanged.Combined); Assert.Equal(firstWrite, File.GetLastWriteTimeUtc(stamp), "Unchanged semantic build regenerated.");
        File.WriteAllText(temporary.Resolve("translations", "en", "Hello.mf2"), "Hello again {$name}\n", new UTF8Encoding(false));
        ProcessResult changed = Build(temporary, true); Assert.Equal(0, changed.ExitCode, changed.Combined);
        Assert.Contains("Hello again", File.ReadAllText(Path.Combine(output, "minimal.en.locale-v5.json")));
    }

    [Test, DisplayName("build discovers mounted grouped RAMF2 sources and membership changes")]
    public void MountedRamf2MembershipIsIncremental()
    {
        using TemporaryDirectory temporary = CreateConsumer(true);
        Directory.Delete(temporary.Resolve("translations", "en"), true); Directory.CreateDirectory(temporary.Resolve("feature"));
        File.WriteAllText(temporary.Resolve("translations", "rax.json"), "{\"schemaVersion\":1,\"catalog\":\"minimal\",\"code\":{\"namespace\":\"Example\",\"className\":\"MinimalText\"},\"baseLocale\":\"en\",\"sourceRoots\":[{\"path\":\"../feature\",\"namespace\":[\"shop\"]}]}\n", new UTF8Encoding(false));
        File.WriteAllText(temporary.Resolve("feature", "en.ramf2"), "greeting = Hello\n", new UTF8Encoding(false));
        ProcessResult first = Build(temporary); Assert.Equal(0, first.ExitCode, first.Combined);
        string output = FindGeneratedDirectory(temporary, "minimal.en.locale-v5.json"); string german = temporary.Resolve("feature", "de.ramf2");
        File.WriteAllText(german, "greeting = Hallo\n", new UTF8Encoding(false));
        ProcessResult added = Build(temporary, true); Assert.Equal(0, added.ExitCode, added.Combined);
        Assert.True(File.Exists(Path.Combine(output, "minimal.de.locale-v5.json")), "Mounted RAMF2 addition was not discovered.");
        File.Delete(german); ProcessResult removed = Build(temporary, true); Assert.Equal(0, removed.ExitCode, removed.Combined);
        Assert.False(File.Exists(Path.Combine(output, "minimal.de.locale-v5.json")), "Deleted mounted RAMF2 artifact survived.");
    }

    [Test, DisplayName("build emit properties select v5 groups and reject retired outputs")]
    public void EmitFlagsAreExact()
    {
        foreach ((string property, string expected) in new[] { ("<RaxTranslationsEmitJson>true</RaxTranslationsEmitJson>", "minimal.en.locale-v5.json"), ("<RaxTranslationsEmitEsm>true</RaxTranslationsEmitEsm>", "web-module-manifest-v3.json") })
        {
            using TemporaryDirectory temporary = CreateConsumer(false, extraProperties: property); ProcessResult result = Build(temporary); Assert.Equal(0, result.ExitCode, result.Combined);
            string output = FindGeneratedDirectory(temporary, expected); string[] files = GeneratedArtifacts(output);
            if (expected == "web-module-manifest-v3.json") Assert.True(files.Contains("web-module-manifest-v3.json", StringComparer.Ordinal) &&
                files.All(static path => !path.EndsWith(".locale-v5.json", StringComparison.Ordinal) && !path.EndsWith(".g.cs", StringComparison.Ordinal)),
                "ESM selection emitted another output group: " + string.Join('|', files));
            else Assert.Equal("minimal.asset-manifest-v1.json|minimal.en.locale-v5.json", string.Join('|', files));
        }
        foreach (string property in new[] { "TranslationsEmitTypeScript", "TranslationsEmitTemplateManifest", "TranslationsEmitCpp" })
        {
            using TemporaryDirectory temporary = CreateConsumer(false, extraProperties: $"<{property}>true</{property}>"); ProcessResult result = Build(temporary);
            Assert.True(result.ExitCode != 0, "Build accepted retired output selection " + property);
            Assert.Contains("RAXTR0086", result.Combined); Assert.Contains($"The MSBuild property '{property}' was removed", result.Combined);
        }
    }

    [Test, DisplayName("build generates the rax.json pseudo-locales in Debug only, unless RaxTranslationsPseudoLocales says otherwise")]
    public void PseudoLocalesFollowTheConfiguration()
    {
        using TemporaryDirectory temporary = PseudoConsumer();
        foreach ((string arguments, string expected) in new[]
        {
            ("-p:Configuration=Debug", "true"), ("-p:Configuration=Release", "false"),
            ("-p:Configuration=Release -p:RaxTranslationsPseudoLocales=true", "true"), ("-p:Configuration=Debug -p:RaxTranslationsPseudoLocales=false", "false"),
        })
        {
            ProcessResult property = Processes.DotNet(temporary.Path, ["msbuild", "Consumer.csproj", "/nologo", .. arguments.Split(' '), "-getProperty:RaxTranslationsPseudoLocales"]);
            Assert.Equal(0, property.ExitCode, property.Combined);
            Assert.Equal(expected, property.StandardOutput.Trim(), arguments);
        }

        // One directory per configuration: the consumer's intermediate output lies below the project.
        foreach ((string configuration, string expected) in new[]
        {
            ("Debug", "minimal.asset-manifest-v1.json|minimal.en-XA.locale-v5.json|minimal.en.locale-v5.json"),
            ("Release", "minimal.asset-manifest-v1.json|minimal.en.locale-v5.json"),
        })
        {
            using TemporaryDirectory build = PseudoConsumer();
            ProcessResult result = Processes.DotNet(build.Path, "build", "Consumer.csproj", "--configuration", configuration, "/nologo", "/v:minimal");
            Assert.Equal(0, result.ExitCode, result.Combined);
            Assert.Equal(expected, string.Join('|', GeneratedArtifacts(FindGeneratedDirectory(build, "minimal.en.locale-v5.json"))), configuration);
        }
    }

    private static TemporaryDirectory PseudoConsumer()
    {
        TemporaryDirectory temporary = CreateConsumer(false, extraProperties: "<RaxTranslationsEmitJson>true</RaxTranslationsEmitJson>");
        File.WriteAllText(temporary.Resolve("translations", "rax.json"), "{\"schemaVersion\":1,\"catalog\":\"minimal\",\"code\":{\"namespace\":\"Example\",\"className\":\"MinimalText\"},\"baseLocale\":\"en\",\"pseudoLocales\":[\"en-XA\"]}\n", new UTF8Encoding(false));
        return temporary;
    }

    // Permanent guard: a name from before the Runic prefix fails with RAXTR0086 naming its replacement, instead of being ignored.
    [Test, DisplayName("build rejects the MSBuild names from before the Runic prefix with RAXTR0086")]
    [Arguments("<TranslationsEmitEsm>true</TranslationsEmitEsm>", "", "property 'TranslationsEmitEsm' was renamed to 'RaxTranslationsEmitEsm'")]
    [Arguments("<TranslationsOutputPath>obj/custom/</TranslationsOutputPath>", "", "property 'TranslationsOutputPath' was renamed to 'RaxTranslationsOutputPath'")]
    [Arguments("<TranslationsToolCommand>dotnet tool run rax-translations --</TranslationsToolCommand>", "", "property 'TranslationsToolCommand' was renamed to 'RaxTranslationsToolCommand'")]
    [Arguments("", "<TranslationProject Include=\"translations/rax.json\" />", "item 'TranslationProject' was renamed to 'RaxTranslationProject'")]
    [Arguments("", "<TranslationsToolInput Include=\"translations/rax.json\" />", "item 'TranslationsToolInput' was renamed to 'RaxTranslationsToolInput'")]
    public void RetiredNamesFailWithTheirReplacement(string property, string item, string message)
    {
        using TemporaryDirectory temporary = CreateConsumer(false, extraProperties: property, extraItems: item); ProcessResult result = Build(temporary);
        Assert.True(result.ExitCode != 0, "Build accepted a retired MSBuild name: " + property + item);
        Assert.Contains("error RAXTR0086", result.Combined); Assert.Contains(message, result.Combined);
    }

    [Test, DisplayName("build rejects an output path outside the intermediate root")]
    public void OutputContainmentIsEnforced()
    {
        using TemporaryDirectory temporary = CreateConsumer(true, "escaped-output/"); ProcessResult result = Build(temporary);
        Assert.True(result.ExitCode != 0, "Build unexpectedly accepted an output path outside IntermediateOutputPath."); Assert.Contains("RAXTR0020", result.Combined); Assert.False(Directory.Exists(temporary.Resolve("escaped-output")), "Rejected output path was created.");
    }

    [Test, DisplayName("build reports each translation diagnostic once, with its help link")]
    public void DiagnosticsAppearOnce()
    {
        using TemporaryDirectory temporary = CreateConsumer(true);
        // With the source generator present, as in a package consumer, it owns the compilation diagnostics.
        AddSourceGenerator(temporary);
        File.WriteAllText(temporary.Resolve("translations", "en", "Hello.mf2"), ".local $a = {$name}\n.input {$name :string}\n{{Hello {$a}}}\n", new UTF8Encoding(false));

        ProcessResult failed = Build(temporary);
        Assert.True(failed.ExitCode != 0, failed.Combined);
        string[] errors = failed.Combined.Split('\n').Select(line => line.Trim()).Where(line => line.Contains(": error ", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToArray();
        Assert.True(errors.Length == 1, "Expected one distinct translation error:\n" + failed.Combined);
        Assert.Contains("error RAXTR0067:", errors[0]);
        Assert.Contains("Hello.mf2(", errors[0]);
        Assert.Contains("docs/guides/translations/diagnostics.md#raxtr0067", errors[0]);
        Assert.False(failed.Combined.Contains("RAXCLI9012", StringComparison.Ordinal) || failed.Combined.Contains("MSB3073", StringComparison.Ordinal), failed.Combined);

        File.WriteAllText(temporary.Resolve("translations", "en", "Hello.mf2"), "Hello {$name}\n", new UTF8Encoding(false));
        ProcessResult fixedBuild = Build(temporary, true);
        Assert.Equal(0, fixedBuild.ExitCode, fixedBuild.Combined);
        Assert.True(File.Exists(Path.Combine(FindGeneratedDirectory(temporary, "minimal.en.locale-v5.json"), "minimal.asset-manifest-v1.json")), "The fixed build did not generate.");
    }

    [Test, DisplayName("build fails when the tool reports translation errors without the source generator")]
    public void ToolErrorsFailWithoutGenerator()
    {
        using TemporaryDirectory temporary = CreateConsumer(true);
        File.WriteAllText(temporary.Resolve("translations", "en", "Hello.mf2"), ".local $a = {$name}\n.input {$name :string}\n{{Hello {$a}}}\n", new UTF8Encoding(false));
        ProcessResult failed = Build(temporary);
        Assert.True(failed.ExitCode != 0, "Build succeeded although the tool reported a translation error:\n" + failed.Combined);
        Assert.Contains("error RAXTR0067:", failed.Combined);
        Assert.False(failed.Combined.Contains("exited with code", StringComparison.Ordinal) || failed.Combined.Contains("MSB3073", StringComparison.Ordinal), failed.Combined);
        Assert.False(Directory.EnumerateFiles(temporary.Path, ".generate.stamp", SearchOption.AllDirectories).Any(), "A failed generation wrote its stamp.");
    }

    // A tool that fails without logging a canonical error must not leave a successful build, whether or
    // not the source generator is present to report deferred diagnostics.
    [Test, DisplayName("build fails when the tool exits with $exitCode and logs no error (generator: $withGenerator)")]
    [Arguments(2, false)]
    [Arguments(3, false)]
    [Arguments(1, true)]
    [Arguments(2, true)]
    public void SilentToolFailureFailsTheBuild(int exitCode, bool withGenerator)
    {
        bool windows = OperatingSystem.IsWindows();
        string tool = windows ? "cmd /d /c &quot;$(MSBuildProjectDirectory)\\failing-tool.cmd&quot;" : "sh &quot;$(MSBuildProjectDirectory)/failing-tool.sh&quot;";
        using TemporaryDirectory temporary = CreateConsumer(true, extraProperties: $"<RaxTranslationsToolCommand>{tool}</RaxTranslationsToolCommand>");
        File.WriteAllText(temporary.Resolve(windows ? "failing-tool.cmd" : "failing-tool.sh"), windows ? $"@exit /b {exitCode}\r\n" : $"exit {exitCode}\n", new UTF8Encoding(false));
        if (withGenerator) AddSourceGenerator(temporary);
        ProcessResult failed = Build(temporary);
        Assert.True(failed.ExitCode != 0, $"Build succeeded although the tool exited with {exitCode}:\n" + failed.Combined);
        Assert.Contains(withGenerator && exitCode == 2 ? "The Runic Artifex Translations tool reported translation errors" : $"The Runic Artifex Translations tool exited with code {exitCode}.", failed.Combined);
        Assert.False(failed.Combined.Contains("MSB3073", StringComparison.Ordinal), failed.Combined);
    }

    [Test, DisplayName("RaxTranslationsCldrSubset embeds the catalog languages' CLDR data and sets the switch; the default build is unchanged")]
    public void CldrSubset()
    {
        foreach (bool subset in new[] { true, false })
        {
            using TemporaryDirectory temporary = CreateConsumer(false, extraProperties: subset ? "<RaxTranslationsCldrSubset>true</RaxTranslationsCldrSubset>" : null,
                extraItems: subset ? "<RaxTranslationsCldrLocale Include=\"nb\" />" : null);
            AddSourceGenerator(temporary);
            Directory.Delete(temporary.Resolve("translations", "en"), recursive: true);
            File.WriteAllText(temporary.Resolve("translations", "rax.json"), "{\"schemaVersion\":1,\"catalog\":\"minimal\",\"code\":{\"namespace\":\"Example\",\"className\":\"MinimalText\"},\"baseLocale\":\"en\",\"locales\":[\"en\",\"de\"]}\n", new UTF8Encoding(false));
            File.WriteAllText(temporary.Resolve("translations", "en.ramf2"), "amount = Amount: {$amount :number}\n", new UTF8Encoding(false));
            File.WriteAllText(temporary.Resolve("translations", "de.ramf2"), "amount = Betrag: {$amount :number}\n", new UTF8Encoding(false));
            File.WriteAllText(temporary.Resolve("Program.cs"), """
                using Example;
                foreach (string locale in new[] { "en", "de", "de-CH" })
                    System.Console.WriteLine(new MinimalText(await MinimalTextCatalog.CreateManagerAsync(locale)).Messages.amount(amount: 1234567.5m));
                """, new UTF8Encoding(false));

            ProcessResult build = Build(temporary);
            Assert.Equal(0, build.ExitCode, build.Combined);
            string[] subsetFiles = Directory.GetFiles(temporary.Resolve("artifacts", "obj"), "RaxTranslations.CldrSubset.bin", SearchOption.AllDirectories);
            string runtimeConfig = File.ReadAllText(Directory.GetFiles(temporary.Resolve("artifacts", "bin"), "Consumer.runtimeconfig.json", SearchOption.AllDirectories).Single());
            Assert.Equal(subset, runtimeConfig.Contains("\"RunicArtifex.Translations.CldrSubset\": true", StringComparison.Ordinal), runtimeConfig);
            Assert.Equal(subset ? 1 : 0, subsetFiles.Length, "subset files");
            if (subset)
            {
                // en, de and, for the nb item, no (its CLDR parent, which holds its data) and nn (no's other child); and CLDR
                // root's lists and relative times, for a locale outside the subset. Nothing else.
                using var inflater = new DeflateStream(File.OpenRead(subsetFiles[0]), CompressionMode.Decompress);
                using JsonDocument data = JsonDocument.Parse(inflater);
                string[] sections = data.RootElement.EnumerateObject().Select(section => section.Name).ToArray();
                Assert.Equal("numbers|weekdays|dayPeriods|list|relativeTime", string.Join('|', sections));
                string[] languages = data.RootElement.EnumerateObject().SelectMany(section => section.Value.EnumerateObject())
                    .Select(record => record.Name.Split('-')[0]).Distinct().Order(StringComparer.Ordinal).ToArray();
                Assert.Equal("de|en|nn|no|root", string.Join('|', languages));
                Assert.Equal("{0}, {1}", data.RootElement.GetProperty("list").GetProperty("root")[2].GetString());
                Assert.True(data.RootElement.GetProperty("numbers").TryGetProperty("de-CH", out _), "The subset lacks de-CH's number formats.");
                Assert.True(new FileInfo(subsetFiles[0]).Length < 4096, "The subset is larger than expected: " + new FileInfo(subsetFiles[0]).Length);
            }

            ProcessResult run = Processes.DotNet(temporary.Path, Directory.GetFiles(temporary.Resolve("artifacts", "bin"), "Consumer.dll", SearchOption.AllDirectories).Single());
            Assert.Equal(0, run.ExitCode, run.Combined);
            // de-CH users reading German text see Swiss separators (Ramf2LocalizedFormats.FormattingLocale), from the subset too.
            Assert.Equal("Amount: 1,234,567.5|Betrag: 1.234.567,5|Betrag: 1'234'567.5", string.Join('|', run.StandardOutput.Trim().Split('\n').Select(line => line.Trim())), subset ? "subset" : "full");
        }
    }

    [Test, DisplayName("build overrides a library catalog packed in the rax format, preferred to the former one, and in the former format (runic.json, .rmf2, runic:) with RAXTR0109")]  // rax-rename: keep
    public void PackedCatalogFormats()
    {
        using TemporaryDirectory temporary = new();
        string former = temporary.Resolve("packages", "acme.grid", "1.0.0", "runic", "acme-grid"), rax = temporary.Resolve("packages", "acme.grid", "1.0.0", "rax", "acme-grid");  // rax-rename: keep
        const string Library = "{\"schemaVersion\":1,\"catalog\":\"acme-grid\",\"code\":{\"namespace\":\"Acme.Grid\",\"className\":\"GridText\"},\"baseLocale\":\"en\",\"locales\":[\"en\"]}\n";
        Directory.CreateDirectory(former); Directory.CreateDirectory(rax);
        // Only the rax spelling has help, which the application overrides: the build fails with RAXTR0103 if it reads `runic/`.  // rax-rename: keep
        File.WriteAllText(Path.Combine(former, "runic.json"), Library, new UTF8Encoding(false));  // rax-rename: keep
        File.WriteAllText(Path.Combine(former, "en.rmf2"), "title = Grid\n", new UTF8Encoding(false));  // rax-rename: keep
        File.WriteAllText(Path.Combine(rax, "rax.json"), Library, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(rax, "en.ramf2"), "title = Grid\nhelp = Read {#rax:link}the guide{/rax:link}\n", new UTF8Encoding(false));
        string Item(string name, string path) => $"<{name} Include=\"{XmlPath(path)}\" Catalog=\"acme-grid\" Package=\"Acme.Grid\" />";
        string both = Item("RunicTranslationsPackedCatalog", Path.Combine(former, "runic.json")) + Item("RaxTranslationsPackedCatalog", Path.Combine(rax, "rax.json"));  // rax-rename: keep

        foreach ((string items, string expected) in new[] { (both, "rax.json"), (Item("RunicTranslationsPackedCatalog", Path.Combine(former, "runic.json")), "runic.json") })  // rax-rename: keep
        {
            using TemporaryDirectory consumer = CreateConsumer(false, extraItems: items);
            AddSourceGenerator(consumer);
            UsePackedTaskLayout(consumer);
            Directory.Delete(consumer.Resolve("translations", "en"), recursive: true);
            File.WriteAllText(consumer.Resolve("translations", "rax.json"), "{\"schemaVersion\":1,\"catalog\":\"minimal\",\"code\":{\"namespace\":\"Example\",\"className\":\"MinimalText\"},\"baseLocale\":\"en\",\"overrides\":[{\"catalog\":\"acme-grid\",\"from\":\"Acme.Grid\"}]}\n", new UTF8Encoding(false));
            File.WriteAllText(consumer.Resolve("translations", "en.ramf2"), "greeting = Hello\n", new UTF8Encoding(false));
            // The project's own catalog is rax.json, so a source in the former format beside it is not one of its sources.
            File.WriteAllText(consumer.Resolve("translations", "xx.rmf2"), "not { a catalog\n", new UTF8Encoding(false));  // rax-rename: keep
            Directory.CreateDirectory(consumer.Resolve("translations", "overrides", "acme-grid"));
            File.WriteAllText(consumer.Resolve("translations", "overrides", "acme-grid", "en.ramf2"),
                expected == "rax.json" ? "help = See {#rax:link}the manual{/rax:link}\n" : "title = Table\n", new UTF8Encoding(false));

            ProcessResult build = Build(consumer);
            Assert.Equal(0, build.ExitCode, build.Combined);
            // A package catalog read in the former format warns, once; the rax/ one, read when the package ships both, does not.
            bool warned = build.Combined.Contains("warning RAXTR0109", StringComparison.Ordinal) &&
                build.Combined.Contains("Package 'Acme.Grid' ships catalog 'acme-grid' in the former format", StringComparison.Ordinal);
            Assert.Equal(expected != "rax.json", warned, build.Combined);
            ProcessResult dump = Processes.DotNet(consumer.Path, ["msbuild", "Consumer.csproj", "-t:DumpTranslationItems", "-p:Configuration=" + BuildConfiguration, "/nologo", "/v:minimal"]);
            Assert.Equal(0, dump.ExitCode, dump.Combined);
            string files = File.ReadAllText(consumer.Resolve("dump.txt"));
            Assert.Contains((expected == "rax.json" ? "rax" : "runic") + "|PackedCatalogProject", files);  // rax-rename: keep
            Assert.Contains("en|PackedCatalogSource", files);
            Assert.False(files.Contains(expected == "rax.json" ? "runic|PackedCatalogProject" : "rax|PackedCatalogProject", StringComparison.Ordinal), files);  // rax-rename: keep
            Assert.False(files.Contains("xx|", StringComparison.Ordinal), "A former-format source joined the rax.json catalog: " + files);
        }
    }

    /// <summary>
    /// Imports the build files from a copy of the RunicArtifex.Translations.Build package's layout: build/ and
    /// tools/net10.0/RunicArtifex.Translations.Build.dll alone, as the package ships the task. Source discovery runs on every
    /// build, so a task that needs an assembly the package does not put beside it (the compiler ships in
    /// analyzers/dotnet/cs) fails here as it fails for a packed package (MSB4018), not only in the packed-editor CI job.
    /// </summary>
    private static void UsePackedTaskLayout(TemporaryDirectory consumer)
    {
        string source = RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build");
        string layout = consumer.Resolve("package");
        Directory.CreateDirectory(Path.Combine(layout, "build"));
        foreach (string file in Directory.EnumerateFiles(Path.Combine(source, "build")))
            File.Copy(file, Path.Combine(layout, "build", Path.GetFileName(file)));
        Directory.CreateDirectory(Path.Combine(layout, "tools", "net10.0"));
        File.Copy(Path.Combine(source, "bin", BuildConfiguration, "net10.0", "RunicArtifex.Translations.Build.dll"), Path.Combine(layout, "tools", "net10.0", "RunicArtifex.Translations.Build.dll"));
        string project = File.ReadAllText(consumer.Resolve("Consumer.csproj"));
        string repository = XmlPath(Path.Combine(source, "build")), packed = XmlPath(Path.Combine(layout, "build"));
        Assert.Contains(repository, project);
        File.WriteAllText(consumer.Resolve("Consumer.csproj"), project.Replace(repository, packed, StringComparison.Ordinal), new UTF8Encoding(false));
    }

    private static void AddSourceGenerator(TemporaryDirectory temporary)
    {
        string generator = Path.Combine(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build"), "bin", BuildConfiguration, "net10.0");
        string import = "<Import Project=\"" + XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.targets")) + "\" />";
        string items = $"""<ItemGroup><Reference Include="RunicArtifex.Translations" HintPath="{XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations", "bin", BuildConfiguration, "net10.0", "RunicArtifex.Translations.dll"))}" /><Analyzer Include="{XmlPath(Path.Combine(generator, "RunicArtifex.Translations.Generator.dll"))}" /><Analyzer Include="{XmlPath(Path.Combine(generator, "RunicArtifex.Translations.Compiler.dll"))}" /></ItemGroup>{import}""";
        string project = File.ReadAllText(temporary.Resolve("Consumer.csproj"));
        Assert.Contains(import, project);
        File.WriteAllText(temporary.Resolve("Consumer.csproj"), project.Replace(import, items, StringComparison.Ordinal), new UTF8Encoding(false));
    }

    private static TemporaryDirectory CreateConsumer(bool generationEnabled, string? outputPath = null, string? extraProperties = null, string? extraItems = null)
    {
        TemporaryDirectory temporary = new(); Directory.CreateDirectory(temporary.Resolve("translations", "en"));
        File.WriteAllText(temporary.Resolve("translations", "rax.json"), "{\"schemaVersion\":1,\"catalog\":\"minimal\",\"code\":{\"namespace\":\"Example\",\"className\":\"MinimalText\"},\"baseLocale\":\"en\"}\n", new UTF8Encoding(false));
        File.WriteAllText(temporary.Resolve("translations", "en", "Hello.mf2"), "Hello {$name}\n", new UTF8Encoding(false)); File.WriteAllText(temporary.Resolve("Program.cs"), "internal static class Program { private static void Main() { } }\n", new UTF8Encoding(false));
        string props = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.props")); string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.targets")); string tool = $"dotnet &quot;{XmlPath(RepositoryPaths.ToolAssembly)}&quot;"; string output = outputPath is null ? string.Empty : $"<RaxTranslationsOutputPath>{outputPath}</RaxTranslationsOutputPath>";
        string project = $$"""<Project Sdk="Microsoft.NET.Sdk"><Import Project="{{props}}" /><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><IntermediateOutputPath>artifacts/obj/$(Configuration)/</IntermediateOutputPath><BaseOutputPath>artifacts/bin/</BaseOutputPath><RestorePackagesPath>{{XmlPath(RepositoryPaths.Resolve(".packages"))}}</RestorePackagesPath><RaxTranslationsGenerateOnBuild>{{generationEnabled.ToString().ToLowerInvariant()}}</RaxTranslationsGenerateOnBuild><RaxTranslationsToolCommand>{{tool}}</RaxTranslationsToolCommand>{{output}}{{extraProperties}}</PropertyGroup><ItemGroup>{{extraItems}}</ItemGroup><Import Project="{{targets}}" /><Target Name="DumpTranslationItems" DependsOnTargets="_RaxTranslationsDiscoverTranslationSources"><WriteLinesToFile File="dump.txt" Overwrite="true" Lines="PropsImported=$(_RaxTranslationsBuildPropsImported);TargetsImported=$(_RaxTranslationsBuildTargetsImported);@(AdditionalFiles->'%(Filename)|%(RaxTranslationKind)')" /></Target></Project>""";
        File.WriteAllText(temporary.Resolve("Consumer.csproj"), project, new UTF8Encoding(false)); return temporary;
    }

    private static ProcessResult Build(TemporaryDirectory temporary, bool noRestore = false) => Processes.DotNet(temporary.Path, noRestore ? ["build", "Consumer.csproj", "--configuration", BuildConfiguration, "--no-restore", "/nologo", "/v:minimal"] : ["build", "Consumer.csproj", "--configuration", BuildConfiguration, "/nologo", "/v:minimal"]);
    private static string FindGeneratedDirectory(TemporaryDirectory temporary, string artifactName) => Path.GetDirectoryName(Directory.EnumerateFiles(temporary.Resolve("artifacts", "obj"), artifactName, SearchOption.AllDirectories).Single())!;
    private static string[] GeneratedArtifacts(string output) => TestFixture.RelativeFiles(output).Where(path => !Path.GetFileName(path).StartsWith(".generate.", StringComparison.Ordinal)).ToArray();
    private static string XmlPath(string path) => path.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);
    private static string BuildConfiguration => new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Debug";
}
