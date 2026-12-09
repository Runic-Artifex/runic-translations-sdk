using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Xml.Linq;
using RunicArtifex.Translations;
using RunicArtifex.Translations.PackageConsumer;

namespace RunicArtifex.Translations.PackageTests;

internal static class Program
{
    private const string Fingerprint = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string RepositoryUrl = "https://github.com/Runic-Artifex/translations";
    private static readonly Guid SourceLinkKind = new("CC110556-A091-4D38-9FEC-25AB9A351A6A");
    // Source Link takes the repository from the git remote: Runic-Artifex/translations since the repository rename, and
    // Runic-Artifex/translations in a clone whose remote still has the old URL (rename plan §6.5, R1).
    private static readonly string[] SourceLinkRepositories = ["translations", "translations"];
    private static readonly string PackageVersion =
        Environment.GetEnvironmentVariable("RAX_PACKAGE_VERSION") ??
        typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .Cast<System.Reflection.AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RaxPackageVersion").Value!;
    private static readonly string CommandLineVersion = typeof(Program).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
        .Cast<System.Reflection.AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RaxCommandLineVersion").Value!;
    private static int _passed;

    public static async Task<int> Main(string[] args)
    {
        try
        {
            string? feed = ParseFeed(args);
            if (feed is not null)
            {
                InspectPackages(feed);
            }

            await ExerciseRuntimePackageAsync().ConfigureAwait(false);
            Console.WriteLine($"PASS: {_passed} package-consumer checks");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    private static string? ParseFeed(string[] args)
    {
        if (args.Length == 0)
        {
            return null;
        }

        if (args.Length != 2 || !string.Equals(args[0], "--feed", StringComparison.Ordinal))
        {
            throw new ArgumentException("Usage: RunicArtifex.Translations.PackageTests [--feed <directory>]");
        }

        string feed = Path.GetFullPath(args[1]);
        Assert(Directory.Exists(feed), "the isolated package feed exists");
        return feed;
    }

    private static void InspectPackages(string feed)
    {
        AssertExactFeedContents(feed);
        string runtime = RequireSingle(feed, $"RunicArtifex.Translations.{PackageVersion}.nupkg");
        string tooling = RequireSingle(feed, $"RunicArtifex.Translations.Tooling.{PackageVersion}.nupkg");
        string commandLine = RequireSingle(feed, $"RunicArtifex.Translations.CommandLine.{PackageVersion}.nupkg");
        string hosting = RequireSingle(feed, $"RunicArtifex.Translations.Hosting.{PackageVersion}.nupkg");
        string build = RequireSingle(feed, $"RunicArtifex.Translations.Build.{PackageVersion}.nupkg");
        string wpf = RequireSingle(feed, $"RunicArtifex.Translations.Wpf.{PackageVersion}.nupkg");
        string tool = RequireSingle(feed, $"RunicArtifex.Translations.Tool.{PackageVersion}.nupkg");
        string templates = RequireSingle(feed, $"RunicArtifex.Translations.Templates.{PackageVersion}.nupkg");

        AssertPackageShape(runtime,
            "RunicArtifex.Translations.nuspec",
            "README.md",
            "THIRD-PARTY-NOTICES.md",
            "licenses/LICENSE",
            "lib/net10.0/RunicArtifex.Translations.dll",
            "lib/net10.0/RunicArtifex.Translations.xml");
        AssertPackageShape(tooling,
            "RunicArtifex.Translations.Tooling.nuspec",
            "README.md",
            "THIRD-PARTY-NOTICES.md",
            "licenses/LICENSE",
            "lib/net10.0/RunicArtifex.Translations.Tooling.dll",
            "lib/net10.0/RunicArtifex.Translations.Authoring.dll",
            "lib/net10.0/RunicArtifex.Translations.Compiler.dll",
            "schemas/project-v1.schema.json",
            "schemas/message-ast-v5.schema.json",
            "schemas/locale-artifact-v5.schema.json",
            "schemas/external-pack-v5.schema.json",
            "schemas/web-module-manifest-v3.schema.json",
            "schemas/interchange-review-v2.schema.json",
            "schemas/review-sources-v1.schema.json");
        AssertPackageShape(commandLine,
            "RunicArtifex.Translations.CommandLine.nuspec",
            "README.md",
            "lib/net10.0/RunicArtifex.Translations.CommandLine.dll",
            "lib/net10.0/RunicArtifex.Translations.CommandLine.xml",
            // RaxTranslationsPackCatalog: applications override rax-command-line at build time.
            "buildTransitive/RunicArtifex.Translations.CommandLine.props",
            "runic/rax-command-line/catalog.props",
            "runic/rax-command-line/contract.json",
            "runic/rax-command-line/de.ramf2",
            "runic/rax-command-line/en.ramf2",
            "runic/rax-command-line/rax.json");
        AssertPackageShape(hosting,
            "RunicArtifex.Translations.Hosting.nuspec",
            "README.md",
            "lib/net10.0/RunicArtifex.Translations.Hosting.dll",
            "lib/net10.0/RunicArtifex.Translations.Hosting.xml");
        AssertPackageShape(build,
            "RunicArtifex.Translations.Build.nuspec",
            "README.md",
            "THIRD-PARTY-NOTICES.md",
            "build/RunicArtifex.Translations.Build.props",
            "build/RunicArtifex.Translations.Build.targets",
            "build/RunicArtifex.Translations.Build.Pack.targets",
            "build/RunicArtifex.Translations.Build.Locales.targets",
            "build/RunicArtifex.Translations.RenamedNames.targets",
            "buildMultiTargeting/RunicArtifex.Translations.Build.targets",
            "analyzers/dotnet/cs/RunicArtifex.Translations.Generator.dll",
            "analyzers/dotnet/cs/RunicArtifex.Translations.Compiler.dll",
            // The packing task (RaxTranslationsPackCatalog) loads the compiler from analyzers/dotnet/cs.
            "tools/net10.0/RunicArtifex.Translations.Build.dll");
        AssertPackageShape(wpf,
            "RunicArtifex.Translations.Wpf.nuspec",
            "README.md",
            "THIRD-PARTY-NOTICES.md",
            "licenses/LICENSE",
            "lib/net10.0-windows7.0/RunicArtifex.Translations.Wpf.dll",
            "lib/net10.0-windows7.0/RunicArtifex.Translations.Wpf.xml");
        AssertPackageShape(tool,
            "RunicArtifex.Translations.Tool.nuspec",
            "README.md",
            "THIRD-PARTY-NOTICES.md",
            "licenses/LICENSE",
            "tools/net10.0/any/DotnetToolSettings.xml",
            "tools/net10.0/any/RunicArtifex.Translations.Tool.deps.json",
            "tools/net10.0/any/RunicArtifex.Translations.Tool.dll",
            "tools/net10.0/any/RunicArtifex.Translations.Tool.runtimeconfig.json",
            "tools/net10.0/any/RunicArtifex.Translations.Authoring.dll",
            "tools/net10.0/any/RunicArtifex.Translations.Compiler.dll",
            "tools/net10.0/any/RunicArtifex.Translations.Tooling.dll",
            "tools/net10.0/any/RunicArtifex.Translations.dll",
            "tools/net10.0/any/RunicArtifex.Translations.xml",
            "tools/net10.0/any/RunicArtifex.CommandLine.dll",
            "tools/net10.0/any/RunicArtifex.CommandLine.xml",
            "tools/net10.0/any/RunicArtifex.CommandLine.Spectre.dll",
            "tools/net10.0/any/RunicArtifex.CommandLine.Spectre.xml",
            "tools/net10.0/any/Spectre.Console.dll",
            "tools/net10.0/any/Spectre.Console.xml",
            "tools/net10.0/any/Spectre.Console.Ansi.dll",
            "tools/net10.0/any/Spectre.Console.Ansi.xml");
        AssertPackageShape(templates,
            "RunicArtifex.Translations.Templates.nuspec",
            "README.md",
            "content/templates/item/.template.config/dotnetcli.host.json",
            "content/templates/item/.template.config/template.json",
            "content/templates/item/translations/_defaultLocale_.ramf2",
            "content/templates/item/translations/rax.json",
            "content/templates/project/.config/dotnet-tools.json",
            "content/templates/project/.template.config/dotnetcli.host.json",
            "content/templates/project/.template.config/template.json",
            "content/templates/project/translations/_defaultLocale_.ramf2",
            "content/templates/project/translations/rax.json",
            "content/templates/project/RaxTranslationsProject.csproj");

        AssertDependencies(runtime, Array.Empty<string>());
        // AddRaxCommandLineTranslations() registers through RunicArtifex.Translations.Hosting.
        AssertDependencies(commandLine, ["Microsoft.Extensions.DependencyInjection.Abstractions", "RunicArtifex.CommandLine", "RunicArtifex.Translations", "RunicArtifex.Translations.Hosting"]);
        AssertDependencies(tooling, Array.Empty<string>());
        // A project that adds only the adapter must restore the fixed command-line runtime, within its tested minor
        // (lockstep, D061.1), with the same -0.0 bound as every cross-repository range (D061.13); the tooling has no
        // RunicArtifex.CommandLine dependency (the command plumbing is internal to the tool).
        AssertDependencyRange(commandLine, "RunicArtifex.CommandLine", $"[{CommandLineVersion}, {NextBreaking(CommandLineVersion)})");
        // Version rule: code generated by release N runs on runtime N or later within the same minor before 1.0 and the
        // same major from 1.0, so the Build package gives a packed library's RunicArtifex.Translations dependency the range
        // [N, next minor-0.0) or [N, next major-0.0); the -0.0 bound keeps the next breaking release's previews out, and
        // nuget.org accepts it (it rejected 0.9.0's -0 bound).
        AssertDependencyRange(commandLine, "RunicArtifex.Translations", $"[{PackageVersion}, {NextBreaking(PackageVersion)})");
        AssertDependencyRange(commandLine, "RunicArtifex.Translations.Hosting", $"[{PackageVersion}, {NextBreaking(PackageVersion)})");
        // Hosting and Wpf are consumed next to other repositories' packages, so they are bounded to the minor too (D061.16).
        AssertDependencyRange(hosting, "RunicArtifex.Translations", $"[{PackageVersion}, {NextBreaking(PackageVersion)})");
        AssertDependencyRange(wpf, "RunicArtifex.Translations", $"[{PackageVersion}, {NextBreaking(PackageVersion)})");
        AssertDependencies(hosting, ["Microsoft.Extensions.DependencyInjection.Abstractions", "RunicArtifex.Translations"]);
        AssertDependencies(build, Array.Empty<string>());
        AssertDependencies(wpf, ["RunicArtifex.Translations"]);
        AssertDependencies(tool, Array.Empty<string>());
        AssertDependencies(templates, Array.Empty<string>());

        AssertLicense(runtime);
        AssertLicense(tooling);
        AssertLicense(commandLine);
        AssertLicense(build);
        AssertLicense(wpf);
        AssertLicense(tool);
        AssertLicense(templates);

        AssertRepositoryMetadata(runtime);
        AssertRepositoryMetadata(tooling);
        AssertRepositoryMetadata(commandLine);
        AssertRepositoryMetadata(build);
        AssertRepositoryMetadata(wpf);
        AssertRepositoryMetadata(tool);
        AssertRepositoryMetadata(templates);

        AssertEmbeddedSourceLink(runtime, "lib/net10.0/RunicArtifex.Translations.dll");
        AssertEmbeddedSourceLink(tooling, "lib/net10.0/RunicArtifex.Translations.Tooling.dll");
        AssertEmbeddedSourceLink(tooling, "lib/net10.0/RunicArtifex.Translations.Authoring.dll");
        AssertEmbeddedSourceLink(tooling, "lib/net10.0/RunicArtifex.Translations.Compiler.dll");
        AssertToolingSchemaClosure(tooling);
        AssertEmbeddedSourceLink(commandLine, "lib/net10.0/RunicArtifex.Translations.CommandLine.dll");
        AssertEmbeddedSourceLink(hosting, "lib/net10.0/RunicArtifex.Translations.Hosting.dll");
        AssertEmbeddedSourceLink(build, "analyzers/dotnet/cs/RunicArtifex.Translations.Generator.dll");
        AssertEmbeddedSourceLink(build, "tools/net10.0/RunicArtifex.Translations.Build.dll");
        AssertEmbeddedSourceLink(wpf, "lib/net10.0-windows7.0/RunicArtifex.Translations.Wpf.dll");
        AssertEmbeddedSourceLink(tool, "tools/net10.0/any/RunicArtifex.Translations.Tool.dll");
    }

    private static async Task ExerciseRuntimePackageAsync()
    {
        ITranslationManager generatedManager = await ConsumerTextCatalog.CreateManagerAsync().ConfigureAwait(false);
        var generatedText = new ConsumerText(generatedManager);
        Assert(string.Equals(generatedText.r_4772656574696e67("Ada"), "Hello Ada", StringComparison.Ordinal),
            "typed generated accessor compiles and formats through the packed runtime");
        Assert(string.Equals(generatedText.Messages.Greeting(name: "Ada"), "Hello Ada", StringComparison.Ordinal),
            "readable generated accessor compiles and formats through the packed runtime");

        CompiledTranslationCatalog catalog = CreateCatalog();
        var provider = new CompiledTranslationProvider(catalog);
        ITranslationSnapshot initial = await provider.GetSnapshotAsync("en").ConfigureAwait(false);
        var manager = new TranslationManager(provider, initial);

        var greeting = new TranslationKey("app", 0, "greeting");
        var title = new TranslationKey("app", 1, "title");
        string formatted = manager.Current.Format(greeting, [new TextArgument("name", "Ada")]);
        Assert(string.Equals(formatted, "Hello Ada", StringComparison.Ordinal), "compiled snapshot formats a typed argument");

        int transitions = 0;
        manager.LocaleChanged += (_, change) =>
        {
            Assert(string.Equals(change.OldLocale, "en", StringComparison.Ordinal), "locale event reports the old snapshot");
            Assert(string.Equals(change.NewLocale, "de", StringComparison.Ordinal), "locale event reports the new snapshot");
            transitions++;
        };
        await manager.SetLocaleAsync("de").ConfigureAwait(false);
        Assert(string.Equals(manager.CurrentLocale, "de", StringComparison.Ordinal), "manager atomically swaps locale snapshots");
        Assert(transitions == 1, "one successful swap raises one event");
        Assert(string.Equals(manager.Current.Get(title), "Application", StringComparison.Ordinal), "compiled locale fallback resolves default text");

        const string MarkupContract = "{\"version\":2,\"contracts\":{},\"messages\":{\"title\":{\"slots\":{},\"structured\":false,\"contentLocales\":{\"de\":\"de\"},\"content\":\"inline\",\"skeletons\":[]}}}";
        TranslationPackContract contract = RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreatePackContract(
            "app", "de", Fingerprint, [new TranslationPackMessageContract(title)], MarkupContract);
        byte[] packBytes = Encoding.UTF8.GetBytes(
            "{\"artifactVersion\":5,\"messageGrammarVersion\":5,\"profile\":\"ramf2-execution-v2\",\"catalog\":\"app\",\"locale\":\"de\"," +
            "\"contractFingerprint\":\"" + Fingerprint + "\",\"messages\":{\"title\":{\"contentLocale\":\"de\",\"ast\":{" +
            "\"astVersion\":5,\"profile\":\"ramf2-execution-v2\",\"inputs\":[],\"declarations\":[],\"selectors\":[]," +
            "\"variants\":[{\"keys\":[],\"nodes\":[{\"kind\":\"text\",\"value\":\"External title\"}]}]}}},\"markupContract\":" + MarkupContract + "}");
        VerifiedExternalTranslationPack verified = await TranslationPackLoader.VerifyAsync(
            new ExternalTranslationPack(packBytes),
            contract,
            integrityVerifier: static (content, _) => ValueTask.FromResult(content.Length > 0)).ConfigureAwait(false);
        Assert(verified.Messages.Count == 1 && verified.Messages[0].Key.Equals(title),
            "verified external pack contains the generated key");
        Assert(string.Equals(verified.Messages[0].Message.Ramf2V5!.Format(Array.Empty<TextArgument>(), "de"),
            "External title", StringComparison.Ordinal), "external pack preserves the verified v5 message");
    }

    private static CompiledTranslationCatalog CreateCatalog() => new(
        "app",
        "en",
        [
            new CompiledTranslationDefinition("greeting",
                [new TranslationPlaceholderDescriptor("name", TextArgumentType.String, TextArgumentFormat.None)]),
            new CompiledTranslationDefinition("title", Array.Empty<TranslationPlaceholderDescriptor>()),
        ],
        [
            new CompiledTranslationLocale("de", "en", [new CompiledTranslationValue(0, "Hallo {name}")]),
            new CompiledTranslationLocale("en", null,
                [new CompiledTranslationValue(0, "Hello {name}"), new CompiledTranslationValue(1, "Application")]),
        ]);

    private static void AssertExactFeedContents(string feed)
    {
        string[] actual = Directory.GetFiles(feed, "*.nupkg")
            .Select(static path => Path.GetFileName(path)!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        string[] approved =
        [
            $"RunicArtifex.Translations.Tooling.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.Build.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.CommandLine.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.Hosting.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.Wpf.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.Templates.{PackageVersion}.nupkg",
            $"RunicArtifex.Translations.Tool.{PackageVersion}.nupkg",
        ];
        Assert(actual.SequenceEqual(approved.OrderBy(name => name, StringComparer.Ordinal), StringComparer.Ordinal),
            "feed contains exactly the approved package set");
    }

    private static string RequireSingle(string feed, string fileName)
    {
        string[] matches = Directory.GetFiles(feed, fileName);
        Assert(matches.Length == 1, $"feed contains exactly one {fileName}");
        return matches.Single();
    }

    private static void AssertPackageShape(string package, params string[] expectedEntries)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        var expected = new HashSet<string>(expectedEntries, StringComparer.OrdinalIgnoreCase);
        expected.Add("icon.png");
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string name = entry.FullName;
            if (IsNuGetInfrastructure(name))
            {
                continue;
            }

            Assert(expected.Remove(name), $"{Path.GetFileName(package)} contains only approved payload entry {name}");
        }

        Assert(expected.Count == 0,
            $"{Path.GetFileName(package)} contains every approved payload entry ({string.Join(", ", expected)})");
    }

    private static bool IsNuGetInfrastructure(string entry) =>
        string.Equals(entry, "_rels/.rels", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(entry, "[Content_Types].xml", StringComparison.OrdinalIgnoreCase) ||
        (entry.StartsWith("package/services/metadata/core-properties/", StringComparison.OrdinalIgnoreCase) &&
         entry.EndsWith(".psmdcp", StringComparison.OrdinalIgnoreCase));

    private static void AssertDependencies(string package, IReadOnlyCollection<string> approvedDependencies)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        ZipArchiveEntry nuspec = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        XDocument document;
        using (Stream stream = nuspec.Open())
        {
            document = XDocument.Load(stream, LoadOptions.None);
        }

        string[] actual = document.Descendants()
            .Where(element => string.Equals(element.Name.LocalName, "dependency", StringComparison.Ordinal))
            .Select(element => (string?)element.Attribute("id") ?? string.Empty)
            .OrderBy(identity => identity, StringComparer.Ordinal)
            .ToArray();
        string[] approved = approvedDependencies.OrderBy(identity => identity, StringComparer.Ordinal).ToArray();
        Assert(actual.SequenceEqual(approved, StringComparer.Ordinal),
            $"{Path.GetFileName(package)} has exactly the approved dependency set");
    }

    // The lowest SemVer 2.0 prerelease of the next breaking release: 0.9.1 becomes 0.10.0-0.0, 1.2.0-rc.1 becomes 2.0.0-0.0.
    private static string NextBreaking(string version)
    {
        string[] parts = version.Split('.', '-', '+');
        int major = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
        return major == 0
            ? $"0.{int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) + 1}.0-0.0"
            : $"{major + 1}.0.0-0.0";
    }

    private static void AssertDependencyRange(string package, string dependency, string range)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        ZipArchiveEntry nuspec = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        XDocument document;
        using (Stream stream = nuspec.Open())
        {
            document = XDocument.Load(stream, LoadOptions.None);
        }

        // NuGet writes both bounds of a range in full, [0.8.0, 0.9.0).
        string[] ranges = document.Descendants()
            .Where(element => string.Equals(element.Name.LocalName, "dependency", StringComparison.Ordinal) && (string?)element.Attribute("id") == dependency)
            .Select(element => (string?)element.Attribute("version") ?? string.Empty)
            .ToArray();
        Assert(ranges.SequenceEqual([range], StringComparer.Ordinal),
            $"{Path.GetFileName(package)} requires {dependency} {range} (found {string.Join(", ", ranges)})");
    }

    private static void AssertToolingSchemaClosure(string package)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        var entries = new HashSet<string>(archive.Entries.Select(static entry => entry.FullName), StringComparer.Ordinal);
        foreach (ZipArchiveEntry schema in archive.Entries.Where(static entry => entry.FullName.StartsWith("schemas/", StringComparison.Ordinal) && entry.FullName.EndsWith(".json", StringComparison.Ordinal)))
        {
            using Stream stream = schema.Open();
            using JsonDocument document = JsonDocument.Parse(stream);
            AssertSchemaReferences(document.RootElement, schema.FullName, entries);
        }
    }

    private static void AssertSchemaReferences(JsonElement element, string source, ISet<string> entries)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in element.EnumerateObject())
            {
                if (property.NameEquals("$ref") && property.Value.ValueKind == JsonValueKind.String)
                {
                    string reference = property.Value.GetString()!;
                    if (!reference.StartsWith('#'))
                    {
                        string target = "schemas/" + reference.Split('#')[0];
                        Assert(entries.Contains(target), $"{source} has its referenced schema {target} in the tooling package");
                    }
                }
                AssertSchemaReferences(property.Value, source, entries);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray()) AssertSchemaReferences(item, source, entries);
        }
    }

    private static void AssertLicense(string package)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        ZipArchiveEntry nuspec = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        XDocument document;
        using (Stream stream = nuspec.Open())
        {
            document = XDocument.Load(stream, LoadOptions.None);
        }

        XElement license = document.Descendants()
            .Single(element => string.Equals(element.Name.LocalName, "license", StringComparison.Ordinal));
        Assert(
            string.Equals((string?)license.Attribute("type"), "expression", StringComparison.Ordinal) &&
            string.Equals(license.Value, "MIT", StringComparison.Ordinal),
            $"{Path.GetFileName(package)} declares the MIT SPDX license expression");
    }

    private static void AssertRepositoryMetadata(string package)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        ZipArchiveEntry nuspec = archive.Entries.Single(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));
        XDocument document;
        using (Stream stream = nuspec.Open())
        {
            document = XDocument.Load(stream, LoadOptions.None);
        }

        XElement repository = document.Descendants()
            .Single(element => string.Equals(element.Name.LocalName, "repository", StringComparison.Ordinal));
        string commit = (string?)repository.Attribute("commit") ?? string.Empty;
        Assert(
            string.Equals((string?)repository.Attribute("type"), "git", StringComparison.Ordinal) &&
            string.Equals((string?)repository.Attribute("url"), RepositoryUrl, StringComparison.Ordinal) &&
            commit.Length == 40 && commit.All(Uri.IsHexDigit),
            $"{Path.GetFileName(package)} identifies its Git repository and source commit");
    }

    private static void AssertEmbeddedSourceLink(string package, string assemblyPath)
    {
        using ZipArchive archive = ZipFile.OpenRead(package);
        ZipArchiveEntry assembly = archive.GetEntry(assemblyPath)
            ?? throw new InvalidOperationException($"FAIL: {Path.GetFileName(package)} contains {assemblyPath}");
        using var assemblyBytes = new MemoryStream();
        using (Stream stream = assembly.Open())
        {
            stream.CopyTo(assemblyBytes);
        }

        assemblyBytes.Position = 0;
        using var peReader = new PEReader(assemblyBytes);
        DebugDirectoryEntry embeddedPdb = peReader.ReadDebugDirectory()
            .Single(entry => entry.Type == DebugDirectoryEntryType.EmbeddedPortablePdb);
        using MetadataReaderProvider provider = peReader.ReadEmbeddedPortablePdbDebugDirectoryData(embeddedPdb);
        MetadataReader reader = provider.GetMetadataReader();
        CustomDebugInformation sourceLink = reader.GetCustomDebugInformation(MetadataTokens.EntityHandle(0x00000001))
            .Select(reader.GetCustomDebugInformation)
            .Single(information => reader.GetGuid(information.Kind) == SourceLinkKind);
        string documentMap = Encoding.UTF8.GetString(reader.GetBlobBytes(sourceLink.Value));
        Assert(
            SourceLinkRepositories.Any(name => documentMap.Contains($"raw.githubusercontent.com/Runic-Artifex/{name}/", StringComparison.Ordinal)),
            $"{Path.GetFileName(package)} embeds Source Link metadata for the organization repository");
    }

    private static void Assert(bool condition, string description)
    {
        if (!condition)
        {
            throw new InvalidOperationException("FAIL: " + description);
        }

        _passed++;
    }

    private sealed class MemoryPackSource(string catalog, string locale, byte[] bytes) : IExternalTranslationSource
    {
        public ValueTask<ExternalTranslationPack?> LoadAsync(
            string requestedCatalog,
            string requestedLocale,
            System.Threading.CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExternalTranslationPack? pack =
                string.Equals(requestedCatalog, catalog, StringComparison.Ordinal) &&
                string.Equals(requestedLocale, locale, StringComparison.Ordinal)
                    ? new ExternalTranslationPack(bytes)
                    : null;
            return ValueTask.FromResult(pack);
        }
    }
}
