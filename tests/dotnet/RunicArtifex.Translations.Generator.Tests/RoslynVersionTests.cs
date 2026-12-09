using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TUnit.Core;

namespace RunicArtifex.Translations.Generator.Tests;

/// <summary>
/// A Roslyn component (source generator, analyzer or code fix) runs inside the consumer's compiler. One built against
/// a newer Roslyn than that compiler's is skipped with CS9057, so the typed catalog goes missing. Translations accepts every
/// .NET 10 SDK band (sdk#1454, D088.6), including 10.0.1xx, whose compiler is Roslyn 5.0: every shipped component
/// builds against Roslyn 5.0 or older, while the tests keep the repository's newer Roslyn.
/// </summary>
internal sealed class RoslynVersionTests
{
    private static readonly Version Oldest = new(5, 0, 0, 0);
    // The folders whose projects ship in a package; tests/ and apps/ keep the repository's Roslyn.
    private static readonly string[] ShippedFolders = ["packages", "tools"];

    [Test]
    [DisplayName("the generator assembly references Roslyn 5.0 or older")]
    public void GeneratorReferencesOldRoslyn()
    {
        var references = typeof(TranslationsGenerator).Assembly.GetReferencedAssemblies()
            .Where(reference => reference.Name is not null && reference.Name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            .ToArray();
        Assert.True(references.Length > 0, "the generator references no Microsoft.CodeAnalysis assembly");
        foreach (var reference in references)
            Assert.True(reference.Version is not null && reference.Version <= Oldest,
                $"RunicArtifex.Translations.Generator references {reference.Name} {reference.Version}, newer than Roslyn 5.0 of the .NET SDK 10.0.1xx band; pin it in its Directory.Packages.props");
    }

    [Test]
    [DisplayName("every shipped project that references Roslyn pins it to 5.0 or older")]
    public void ShippedProjectsPinOldRoslyn()
    {
        string root = RepositoryRoot();
        var projects = ShippedFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*.csproj", SearchOption.AllDirectories))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "node_modules"))
            .Where(path => RoslynReferences(XDocument.Load(path)).Length > 0)
            .ToArray();
        Assert.True(projects.Any(path => Path.GetFileName(path) == "RunicArtifex.Translations.Generator.csproj"),
            "the generator project was not found among the projects that reference Roslyn");
        foreach (string project in projects)
        {
            string name = Path.GetFileName(project);
            string pins = Path.Combine(Path.GetDirectoryName(project)!, "Directory.Packages.props");
            Assert.True(File.Exists(pins),
                $"{name} references Roslyn, which resolves to the repository's version; add a Directory.Packages.props beside it that pins Roslyn 5.0 or older, as the generator's does");
            var versions = XDocument.Load(pins).Descendants("PackageVersion")
                .Where(item => RoslynPackage().IsMatch((string?)item.Attribute("Update") ?? (string?)item.Attribute("Include") ?? ""))
                .ToDictionary(item => (string?)item.Attribute("Update") ?? (string)item.Attribute("Include")!, item => (string)item.Attribute("Version")!);
            foreach (string package in RoslynReferences(XDocument.Load(project)))
            {
                Assert.True(versions.TryGetValue(package, out string? version), $"{name} references {package}, which {pins} does not pin");
                Assert.True(Version.Parse(version!.Split('-')[0]) <= new Version(5, 0, 0),
                    $"{name} builds against {package} {version}, newer than Roslyn 5.0 of the .NET SDK 10.0.1xx band");
            }
        }
    }

    private static string[] RoslynReferences(XDocument project) => project.Descendants("PackageReference")
        .Select(item => (string?)item.Attribute("Include") ?? "")
        .Where(id => RoslynPackage().IsMatch(id))
        .ToArray();

    // The compiler's own API packages; the analyzer packages (PublicApiAnalyzers, Analyzers) are not referenced as APIs.
    private static Regex RoslynPackage() => new(@"^Microsoft\.CodeAnalysis(\.CSharp|\.VisualBasic|\.Common|\.Workspaces\.Common|\.CSharp\.Workspaces)?$");

    private static string RepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "RunicArtifex.Translations.slnx"))) return current.FullName;
        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
