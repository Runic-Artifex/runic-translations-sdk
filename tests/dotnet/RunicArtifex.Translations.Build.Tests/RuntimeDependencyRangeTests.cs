using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NuGet.Versioning;
using TUnit.Core;

namespace RunicArtifex.Translations.Build.Tests;

// The version rule's dependency range (T1g), run through MSBuild with the shipped Pack.targets: [N, next minor-0.0) before
// 1.0 and [N, next major-0.0) from 1.0, written into the .nupkg, .snupkg and .nuspec of a pack.
internal sealed class RuntimeDependencyRangeTests
{
    [Test, DisplayName("packing stamps the RunicArtifex.Translations range into the nupkg, snupkg and nuspec and warns about other formats once")]
    public void StampsPackOutputs()
    {
        using TemporaryDirectory temporary = new();
        string[] versions = ["0.9.0", "0.9.0-preview.1", "1.2.0", "0.9.0.1", "[0.8.0, 0.9.0)", "0.9.*"];
        string nuspec = Nuspec(versions);
        WritePackage(temporary.Resolve("Library.1.0.0.nupkg"), nuspec);
        WritePackage(temporary.Resolve("Library.1.0.0.snupkg"), nuspec);
        File.WriteAllText(temporary.Resolve("Library.nuspec"), nuspec, new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
            <Project>
              <Import Project="{{targets}}" />
              <ItemGroup>
                <NuGetPackOutput Include="Library.1.0.0.nupkg;Library.1.0.0.snupkg;Library.nuspec" />
              </ItemGroup>
              <Target Name="GenerateNuspec" />
            </Project>
            """, new UTF8Encoding(false));

        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:GenerateNuspec", "/v:minimal",
            "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly());
        Assert.Equal(0, result.ExitCode, result.Combined);
        Assert.Equal(1, Regex.Count(result.Combined, "warning RAXTR0093"), "one warning for the floating version: " + result.Combined);
        Assert.Contains("'0.9.*'", result.Combined);

        string expected = string.Join("|", "[0.9.0, 0.10.0-0.0)", "[0.9.0-preview.1, 0.10.0-0.0)", "[1.2.0, 2.0.0-0.0)", "[0.9.0.1, 0.10.0-0.0)",
            "[0.8.0, 0.9.0)", "0.9.*");
        Assert.Equal(expected, Ranges(ReadPackage(temporary.Resolve("Library.1.0.0.nupkg"))), "nupkg");
        Assert.Equal(expected, Ranges(ReadPackage(temporary.Resolve("Library.1.0.0.snupkg"))), "snupkg");
        Assert.Equal(expected, Ranges(File.ReadAllText(temporary.Resolve("Library.nuspec"), Encoding.UTF8)), "nuspec file");
    }

    [Test, DisplayName("the stamped upper bound is one nuget.org accepts and sorts below every prerelease of the next breaking release it can host")]
    public void UpperBoundOrdersBelowNextBreakingPrereleases()
    {
        using TemporaryDirectory temporary = new();
        File.WriteAllText(temporary.Resolve("Library.nuspec"), Nuspec(["0.9.1", "1.2.0"]), new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
            <Project>
              <Import Project="{{targets}}" />
              <ItemGroup><NuGetPackOutput Include="Library.nuspec" /></ItemGroup>
              <Target Name="GenerateNuspec" />
            </Project>
            """, new UTF8Encoding(false));
        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:GenerateNuspec", "/v:minimal",
            "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly());
        Assert.Equal(0, result.ExitCode, result.Combined);
        string[] ranges = Ranges(File.ReadAllText(temporary.Resolve("Library.nuspec"), Encoding.UTF8)).Split('|');
        Assert.Equal("[0.9.1, 0.10.0-0.0)|[1.2.0, 2.0.0-0.0)", string.Join("|", ranges), "stamped ranges");

        foreach ((string text, string next, string[] inside) in new[]
        {
            (ranges[0], "0.10.0", new[] { "0.9.1", "0.9.2", "0.9.2-preview.1", "0.9.99" }),
            (ranges[1], "2.0.0", new[] { "1.2.0", "1.2.1", "1.99.0", "1.99.0-rc.1" }),
        })
        {
            VersionRange range = VersionRange.Parse(text);
            // nuget.org (ManifestValidator) accepts a bound that is SemVer 2.0 without metadata, or whose prerelease label
            // starts with a letter; 0.9.0's 0.10.0-0 was neither, so nuget.org rejected the packages that carried it.
            Assert.True(range.MaxVersion!.IsSemVer2 && !range.MaxVersion.HasMetadata, text + ": upper bound accepted by nuget.org");
            Assert.True(!range.IsMaxInclusive && range.IsMinInclusive, text + ": [N, bound)");
            foreach (string version in inside)
                Assert.True(range.Satisfies(NuGetVersion.Parse(version)), $"{text} admits {version}");
            foreach (string label in new[] { "-0.0", "-0.1", "-0.0.1", "-1", "-a", "-alpha", "-beta.1", "-preview.1", "-rc.1", "" })
                Assert.False(range.Satisfies(NuGetVersion.Parse(next + label)), $"{text} excludes {next}{label}");
            // Only next-0 sorts below the bound (SemVer 2.0: a label with more identifiers sorts higher). nuget.org cannot
            // host it, since it is not SemVer 2.0 and its label starts with a digit, and no Runic release uses it.
            NuGetVersion lowest = NuGetVersion.Parse(next + "-0");
            Assert.True(range.Satisfies(lowest) && !lowest.IsSemVer2, $"{text} admits only {lowest}, which nuget.org rejects");
        }
    }

    [Test, DisplayName("RaxTranslationsStampRuntimeRange=false keeps the open range")]
    public void StampCanBeDisabled()
    {
        using TemporaryDirectory temporary = new();
        File.WriteAllText(temporary.Resolve("Library.nuspec"), Nuspec(["0.9.0"]), new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
            <Project>
              <Import Project="{{targets}}" />
              <ItemGroup><NuGetPackOutput Include="Library.nuspec" /></ItemGroup>
              <Target Name="GenerateNuspec" />
            </Project>
            """, new UTF8Encoding(false));
        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:GenerateNuspec", "/v:minimal",
            "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly(), "/p:RaxTranslationsStampRuntimeRange=false");
        Assert.Equal(0, result.ExitCode, result.Combined);
        Assert.Equal("0.9.0", Ranges(File.ReadAllText(temporary.Resolve("Library.nuspec"), Encoding.UTF8)), "unchanged");
    }

    [Test, DisplayName("a package the range cannot be written into fails the pack with RAXTR0089")]
    public void UnwritablePackageFails()
    {
        using TemporaryDirectory temporary = new();
        // Not a zip archive, so the package cannot be opened for update.
        File.WriteAllText(temporary.Resolve("Library.1.0.0.nupkg"), "not a package", new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
            <Project>
              <Import Project="{{targets}}" />
              <ItemGroup><NuGetPackOutput Include="Library.1.0.0.nupkg" /></ItemGroup>
              <Target Name="GenerateNuspec" />
            </Project>
            """, new UTF8Encoding(false));
        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:GenerateNuspec", "/v:minimal",
            "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly());
        Assert.True(result.ExitCode != 0, "the pack fails: " + result.Combined);
        Assert.Equal(1, Regex.Count(result.Combined, "error RAXTR0089"), "one RAXTR0089 error: " + result.Combined);
    }

    [Test, DisplayName("packing removes the dependency on RunicArtifex.Translations.Build, also with the range stamp off")]
    [Arguments(true)]
    [Arguments(false)]
    public void RemovesBuildDependency(bool stampRange)
    {
        using TemporaryDirectory temporary = new();
        File.WriteAllText(temporary.Resolve("Library.nuspec"),
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>Library</id><version>1.0.0</version><dependencies>" +
            "<group targetFramework=\"net10.0\">\n  <dependency id=\"RunicArtifex.Translations\" version=\"0.9.0\" exclude=\"Build,Analyzers\" />\n" +
            "  <dependency id=\"RunicArtifex.Translations.Build\" version=\"0.9.0\" exclude=\"Build,Analyzers\" />\n</group></dependencies></metadata></package>", new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
            <Project>
              <Import Project="{{targets}}" />
              <ItemGroup><NuGetPackOutput Include="Library.nuspec" /></ItemGroup>
              <Target Name="GenerateNuspec" />
            </Project>
            """, new UTF8Encoding(false));
        ProcessResult result = Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:GenerateNuspec", "/v:minimal",
            "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly(), "/p:RaxTranslationsStampRuntimeRange=" + (stampRange ? "true" : "false"));
        Assert.Equal(0, result.ExitCode, result.Combined);
        string nuspec = File.ReadAllText(temporary.Resolve("Library.nuspec"), Encoding.UTF8);
        Assert.Equal(stampRange ? "[0.9.0, 0.10.0-0.0)" : "0.9.0", Ranges(nuspec), "range");
        Assert.True(!nuspec.Contains("RunicArtifex.Translations.Build", StringComparison.Ordinal), nuspec);
    }

    [Test, DisplayName("RaxTranslationsPackCatalog packs runic/<catalog>/ and buildTransitive props, and checks the catalog ID")]
    public void PacksCatalog()
    {
        using TemporaryDirectory temporary = new();
        Directory.CreateDirectory(temporary.Resolve("translations", "text"));
        Directory.CreateDirectory(temporary.Resolve("translations", "overrides", "other"));
        void Project(string catalog) => File.WriteAllText(temporary.Resolve("translations", "rax.json"),
            "{ \"schemaVersion\": 1, \"catalog\": \"" + catalog + "\", \"code\": { \"namespace\": \"Acme.Grid\", \"className\": \"GridText\" }, \"baseLocale\": \"en\", " +
            "\"sourceRoots\": [{ \"path\": \"text\", \"namespace\": [\"grid\"] }], \"overrides\": [{ \"catalog\": \"other\", \"from\": [\"Other\", \"@acme/other\"] }] }", new UTF8Encoding(false));
        File.WriteAllText(temporary.Resolve("translations", "text", "en.ramf2"), "empty = No rows\n", new UTF8Encoding(false));
        File.WriteAllText(temporary.Resolve("translations", "text", "de.ramf2"), "empty = Keine Zeilen\n", new UTF8Encoding(false));
        File.WriteAllText(temporary.Resolve("translations", "overrides", "other", "en.ramf2"), "title = Other\n", new UTF8Encoding(false));
        string targets = XmlPath(RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "build", "RunicArtifex.Translations.Build.Pack.targets"));
        ProcessResult Pack(string catalog, string package, string ownProps = "")
        {
            Project(catalog);
            File.WriteAllText(temporary.Resolve("Probe.proj"), $$"""
                <Project>
                  <PropertyGroup><BaseIntermediateOutputPath>obj/</BaseIntermediateOutputPath><RaxTranslationsPackCatalog>true</RaxTranslationsPackCatalog></PropertyGroup>
                  <ItemGroup>{{ownProps}}</ItemGroup>
                  <Import Project="{{targets}}" />
                  <Target Name="_GetPackageFiles">
                    <Message Importance="high" Text="PACKED %(None.PackagePath)" Condition="'%(None.Pack)' == 'true'" />
                  </Target>
                </Project>
                """, new UTF8Encoding(false));
            return Processes.DotNet(temporary.Path, "msbuild", "Probe.proj", "/nologo", "/t:_GetPackageFiles", "/v:minimal",
                "/p:_RaxTranslationsPackTaskAssembly=" + BuildTaskAssembly(), "/p:PackageId=" + package);
        }

        ProcessResult packed = Pack("acme.grid", "Acme.Grid");
        Assert.Equal(0, packed.ExitCode, packed.Combined);
        string paths = string.Join("|", Regex.Matches(packed.Combined, "PACKED (\\S+)").Select(static match => match.Groups[1].Value).Order(StringComparer.Ordinal));
        Assert.Equal("buildTransitive/Acme.Grid.props|runic/acme.grid/catalog.props|runic/acme.grid/contract.json|runic/acme.grid/rax.json|runic/acme.grid/text/de.ramf2|runic/acme.grid/text/en.ramf2",
            paths, "packed files, without the library's own overrides");
        Assert.True(!packed.Combined.Contains("RAXTR0105", StringComparison.Ordinal), packed.Combined);
        string contract = File.ReadAllText(temporary.Resolve("obj", "rax-pack", "acme.grid", "contract.json"), Encoding.UTF8);
        Assert.True(contract.Contains("\"locale\":\"en\"", StringComparison.Ordinal) && contract.Contains("\"grid_empty\"", StringComparison.Ordinal), contract);
        string props = File.ReadAllText(temporary.Resolve("obj", "rax-pack", "acme.grid", "catalog.props"), Encoding.UTF8);
        Assert.True(props.Contains("Catalog=\"acme.grid\" Package=\"Acme.Grid\"", StringComparison.Ordinal), props);

        ProcessResult renamed = Pack("grid", "Acme.Grid");
        Assert.Equal(0, renamed.ExitCode, renamed.Combined);
        Assert.Equal(1, Regex.Count(renamed.Combined, "warning RAXTR0105"), renamed.Combined);

        ProcessResult reserved = Pack("rax-grid", "Acme.Grid");
        Assert.True(reserved.ExitCode != 0 && reserved.Combined.Contains("error RAXTR0106", StringComparison.Ordinal), reserved.Combined);
        ProcessResult formerReserved = Pack("runic-grid", "Acme.Grid");  // rax-rename: keep
        Assert.True(formerReserved.ExitCode != 0 && formerReserved.Combined.Contains("error RAXTR0106", StringComparison.Ordinal), "the former first-party prefix stays reserved: " + formerReserved.Combined);
        ProcessResult firstParty = Pack("rax-grid", "RunicArtifex.Grid");
        Assert.Equal(0, firstParty.ExitCode, firstParty.Combined);
        Assert.True(!firstParty.Combined.Contains("RAXTR0105", StringComparison.Ordinal), "first-party catalogs keep their rax- ID: " + firstParty.Combined);

        // NuGet imports buildTransitive/<id>.props instead of build/<id>.props, so the generated props import the library's own.
        string generated = temporary.Resolve("obj", "rax-pack", "buildTransitive", "Acme.Grid.props");
        Assert.True(!File.ReadAllText(generated, Encoding.UTF8).Contains("../build/", StringComparison.Ordinal), "no build props to import");
        ProcessResult importsBuild = Pack("acme.grid", "Acme.Grid", "<None Include=\"Acme.Grid.props\" Pack=\"true\" PackagePath=\"build/\" />");
        Assert.Equal(0, importsBuild.ExitCode, importsBuild.Combined);
        string transitive = File.ReadAllText(generated, Encoding.UTF8);
        Assert.True(transitive.Contains("<Import Project=\"$(MSBuildThisFileDirectory)../build/Acme.Grid.props\"", StringComparison.Ordinal) &&
            transitive.IndexOf("../build/", StringComparison.Ordinal) < transitive.IndexOf("catalog.props", StringComparison.Ordinal), transitive);
        ProcessResult importsNamed = Pack("acme.grid", "Acme.Grid", "<None Include=\"Acme.Grid.props\" Pack=\"true\" PackagePath=\"build\\Acme.Grid.props\" />");
        Assert.Equal(0, importsNamed.ExitCode, importsNamed.Combined);
        Assert.True(File.ReadAllText(generated, Encoding.UTF8).Contains("../build/Acme.Grid.props", StringComparison.Ordinal), "a file PackagePath");
        // A library's own buildTransitive/<id>.props would collide with the generated one.
        ProcessResult collides = Pack("acme.grid", "Acme.Grid", "<None Include=\"Acme.Grid.props\" Pack=\"true\" PackagePath=\"buildTransitive\" />");
        Assert.True(collides.ExitCode != 0 && collides.Combined.Contains("error RAXTR0104", StringComparison.Ordinal) &&
            collides.Combined.Contains("RaxTranslationsPackCatalogProps", StringComparison.Ordinal), collides.Combined);
    }

    private static string Nuspec(string[] versions)
    {
        var builder = new StringBuilder("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>Library</id><version>1.0.0</version><dependencies>");
        for (int index = 0; index < versions.Length; index++)
            builder.Append("<group targetFramework=\"net10.0").Append(index == 0 ? "" : "-g" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append("\"><dependency id=\"RunicArtifex.Translations\" version=\"").Append(versions[index]).Append("\" exclude=\"Build,Analyzers\" /></group>");
        return builder.Append("</dependencies></metadata></package>").ToString();
    }

    private static string Ranges(string nuspec) =>
        string.Join("|", Regex.Matches(nuspec, "id=\"RunicArtifex.Translations\" version=\"([^\"]*)\"").Select(static match => match.Groups[1].Value));

    private static void WritePackage(string path, string nuspec)
    {
        using ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using (var writer = new StreamWriter(archive.CreateEntry("Library.nuspec").Open(), new UTF8Encoding(false))) writer.Write(nuspec);
        using (var writer = new StreamWriter(archive.CreateEntry("lib/net10.0/readme.txt").Open(), new UTF8Encoding(false))) writer.Write("x");
    }

    private static string ReadPackage(string path)
    {
        using ZipArchive archive = ZipFile.OpenRead(path);
        Assert.Equal(2, archive.Entries.Count, "the package keeps its entries");
        using var reader = new StreamReader(archive.GetEntry("Library.nuspec")!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // The Build task assembly of the configuration these tests were built in (bin/<configuration>/net10.0).
    private static string BuildTaskAssembly()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent!.Name;
        string path = RepositoryPaths.Resolve("packages", "dotnet", "RunicArtifex.Translations.Build", "bin", configuration, "net10.0", "RunicArtifex.Translations.Build.dll");
        Assert.True(File.Exists(path), "Build task assembly missing: " + path);
        return path;
    }

    private static string XmlPath(string path) => path.Replace("&", "&amp;", StringComparison.Ordinal).Replace("\"", "&quot;", StringComparison.Ordinal);
}
