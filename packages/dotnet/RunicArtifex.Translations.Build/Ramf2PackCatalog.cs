using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using Microsoft.Build.Framework;
using RunicArtifex.Translations.Compiler;
using RunicArtifex.Translations.Compiler.Generation;

namespace RunicArtifex.Translations.Build;

/// <summary>
/// Packs a library's catalog for application tooling (<c>RaxTranslationsPackCatalog</c>): <c>rax/&lt;catalog&gt;/</c> holds
/// its rax.json, its sources and <c>contract.json</c> (the base locale's locale artifact v5, which describes every key's
/// inputs and markup), and <c>buildTransitive/&lt;PackageId&gt;.props</c> declares it to a consuming project, whose
/// rax.json <c>overrides</c> are then validated against it.
/// </summary>
/// <remarks>
/// <para>
/// RAXTR0105 warns when the catalog ID is not the package ID in lower case; RAXTR0106 rejects a <c>rax-</c> catalog ID (or a
/// former one, before the Runic Artifex rename) outside the first-party <c>RunicArtifex.</c> packages. RAXTR0106 is a check of
/// the author's own pack: it relies on nuget.org's reservation of the <c>RunicArtifex.</c> ID prefix (D079.15), so only the
/// Runic Artifex organization can publish a package that passes it.
/// </para>
/// <para>
/// NuGet imports one props file per package and prefers <c>buildTransitive/</c> over <c>build/</c>, so the generated
/// <c>buildTransitive/&lt;PackageId&gt;.props</c> imports the library's own <c>build/&lt;PackageId&gt;.props</c> when the
/// project packs one (its settings then reach transitive consumers as well). A project that packs its own
/// <c>buildTransitive/&lt;PackageId&gt;.props</c> must set <c>RaxTranslationsPackCatalogProps</c> to false and import
/// <c>rax/&lt;catalog&gt;/catalog.props</c> from it (RAXTR0104).
/// </para>
/// </remarks>
public sealed class Ramf2PackCatalog : ITask
{
    // The package ships RunicArtifex.Translations.Compiler once, beside the source generator in analyzers/dotnet/cs; MSBuild loads
    // this task from tools/net10.0, so its load context resolves the compiler there. A source build has it beside this
    // assembly, where the load context finds it first.
    static Ramf2PackCatalog()
    {
        Assembly task = typeof(Ramf2PackCatalog).Assembly;
        if (AssemblyLoadContext.GetLoadContext(task) is not { } context) return;
        string directory = Path.GetDirectoryName(task.Location) ?? "";
        context.Resolving += (loadContext, name) =>
        {
            if (!string.Equals(name.Name, "RunicArtifex.Translations.Compiler", StringComparison.Ordinal) || directory.Length == 0) return null;
            string path = Path.GetFullPath(Path.Combine(directory, "..", "..", "analyzers", "dotnet", "cs", "RunicArtifex.Translations.Compiler.dll"));
            return File.Exists(path) ? loadContext.LoadFromAssemblyPath(path) : null;
        };
    }

    [Required]
    public ITaskItem? Project { get; set; }
    [Required]
    public string PackageId { get; set; } = string.Empty;
    [Required]
    public string OutputDirectory { get; set; } = string.Empty;
    /// <summary>Whether to write <c>buildTransitive/&lt;PackageId&gt;.props</c>; false when the library packs its own, which then imports <c>rax/&lt;catalog&gt;/catalog.props</c>.</summary>
    public bool EmitPackageProps { get; set; } = true;
    /// <summary>The project's packed files (<c>None</c> and <c>Content</c> items with <c>Pack</c> true), to find its own build props.</summary>
    public ITaskItem[] PackItems { get; set; } = Array.Empty<ITaskItem>();
    [Output]
    public ITaskItem[] PackageFiles { get; set; } = Array.Empty<ITaskItem>();
    public IBuildEngine BuildEngine { get; set; } = null!;
    public ITaskHost HostObject { get; set; } = null!;

    public bool Execute()
    {
        string config = Path.GetFullPath(Project!.ItemSpec), root = Path.GetDirectoryName(config)!;
        try
        {
            var files = new SortedSet<string>(StringComparer.Ordinal);
            using (var json = JsonDocument.Parse(File.ReadAllBytes(config)))
            {
                if (json.RootElement.TryGetProperty("sourceRoots", out JsonElement mounts) && mounts.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement mount in mounts.EnumerateArray())
                        if (mount.ValueKind == JsonValueKind.Object && mount.TryGetProperty("path", out JsonElement path) && path.ValueKind == JsonValueKind.String)
                            Ramf2SourceDiscovery.Discover(Path.GetFullPath(path.GetString()!, root), root, files);
                }
                else Ramf2SourceDiscovery.Discover(root, root, files);
                // The library's own overrides of other catalogs are compiled into its assembly, not part of its catalog.
                if (json.RootElement.TryGetProperty("overrides", out _))
                    files.RemoveWhere(file => Ramf2SourceDiscovery.IsWithin(Path.Combine(root, "overrides"), file));
            }
            foreach (string file in files)
                if (!Ramf2SourceDiscovery.IsWithin(root, file))
                {
                    Error("RAXTR0104", config, "A packed catalog needs its sources beneath its rax.json directory; '" + file + "' is outside it.");
                    return false;
                }

            TranslationSource project = Read(config, config);
            Ramf2ProjectCompilation compilation = TranslationCompiler.CompileRamf2ProjectV5(project, files.Select(file => Read(file, file)).ToArray());
            if (compilation.Project is not { } linked || !compilation.Success)
            {
                TranslationDiagnostic? first = compilation.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == TranslationDiagnosticSeverity.Error);
                Error(first?.Id ?? "RAXTR0104", first?.Location.Path ?? config, "The catalog cannot be packed because it does not compile" + (first is null ? "." : ": " + first.Message));
                return false;
            }

            string catalog = linked.Id;
            // rax-* catalog IDs belong to the first-party RunicArtifex packages (D055.3), and so do the former `runic-*` IDs of  // rax-rename: keep
            // packages packed before the Runic Artifex rename. nuget.org reserves the RunicArtifex. ID prefix for the
            // organization (D079.15), so a package that passes this check is first-party; npm packages are checked by their
            // @runic-artifex scope in the Vite plugin.
            if (IsReservedCatalog(catalog) && !PackageId.StartsWith("RunicArtifex.", StringComparison.OrdinalIgnoreCase))
            {
                Error("RAXTR0106", config, "Catalog ID '" + catalog + "' is reserved: 'rax-' catalogs belong to the Runic Artifex packages. Name the catalog after the package, such as '" +
                    PackageId.ToLowerInvariant() + "'.");
                return false;
            }
            if (!IsReservedCatalog(catalog) && !string.Equals(catalog, PackageId.ToLowerInvariant(), StringComparison.Ordinal))
                BuildEngine.LogWarningEvent(new BuildWarningEventArgs("translations", "RAXTR0105", config, 0, 0, 0, 0,
                    "Catalog ID '" + catalog + "' is not the package ID '" + PackageId + "' in lower case ('" + PackageId.ToLowerInvariant() +
                    "'). Catalog IDs are global: two libraries with one ID cannot be loaded together, and an application overrides a catalog by its ID.",
                    "RAXTR0105", nameof(Ramf2PackCatalog)));

            string output = Path.Combine(Path.GetFullPath(OutputDirectory), catalog);
            Directory.CreateDirectory(output);
            string contract = Path.Combine(output, "contract.json");
            WriteIfChanged(contract, Ramf2LocaleArtifactV5.Render(linked, linked.DefaultLocale).Text);
            string catalogProps = Path.Combine(output, "catalog.props");
            WriteIfChanged(catalogProps, "<Project>\n" +
                "  <!-- Generated by RunicArtifex.Translations.Build (RaxTranslationsPackCatalog): declares the packed catalog to a consuming project's rax.json \"overrides\". -->\n" +
                "  <ItemGroup>\n" +
                "    <RaxTranslationsPackedCatalog Include=\"$(MSBuildThisFileDirectory)rax.json\" Catalog=\"" + catalog + "\" Package=\"" + Escape(PackageId) + "\" />\n" +
                "  </ItemGroup>\n" +
                "</Project>\n");

            // The current format's package folder (rax/ since the Runic Artifex rename); consumers read the former one too (P6).
            string packageRoot = TranslationCatalogFormats.PackageFolder(TranslationCatalogFormats.Current) + "/" + catalog + "/";
            var items = new List<ITaskItem>
            {
                Item(config, packageRoot + "rax.json"),
                Item(contract, packageRoot + "contract.json"),
                Item(catalogProps, packageRoot + "catalog.props"),
            };
            foreach (string file in files)
                items.Add(Item(file, packageRoot + Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')));
            if (EmitPackageProps)
            {
                string buildProps = "build/" + PackageId + ".props", transitiveProps = "buildTransitive/" + PackageId + ".props";
                var packed = new HashSet<string>(PackItems.SelectMany(PackagePaths), StringComparer.OrdinalIgnoreCase);
                if (packed.Contains(transitiveProps))
                {
                    Error("RAXTR0104", config, "The project packs its own " + transitiveProps + ", where RaxTranslationsPackCatalog writes the props that declare catalog '" +
                        catalog + "'. Set RaxTranslationsPackCatalogProps to false and import '$(MSBuildThisFileDirectory)../" + packageRoot + "catalog.props' from your props file.");
                    return false;
                }
                // NuGet imports buildTransitive/<id>.props instead of build/<id>.props, so the library's own props are imported from it.
                string ownProps = packed.Contains(buildProps)
                    ? "  <Import Project=\"$(MSBuildThisFileDirectory)../" + buildProps + "\" Condition=\"Exists('$(MSBuildThisFileDirectory)../" + buildProps + "')\" />\n"
                    : "";
                string props = Path.Combine(Path.GetFullPath(OutputDirectory), "buildTransitive", PackageId + ".props");
                Directory.CreateDirectory(Path.GetDirectoryName(props)!);
                WriteIfChanged(props, "<Project>\n" + ownProps + "  <Import Project=\"$(MSBuildThisFileDirectory)../" + packageRoot + "catalog.props\" />\n</Project>\n");
                items.Add(Item(props, transitiveProps));
            }
            PackageFiles = items.ToArray();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or ArgumentException)
        {
            Error("RAXTR0104", config, exception.Message);
            return false;
        }
    }

    // The package paths of a packed item, as NuGet's pack computes them: PackagePath may list several paths; one that ends
    // with a separator or lacks the file's extension is a folder, which gets the file name appended.
    private static IEnumerable<string> PackagePaths(ITaskItem item)
    {
        if (!string.Equals(item.GetMetadata("Pack"), "true", StringComparison.OrdinalIgnoreCase)) yield break;
        string fileName = Path.GetFileName(item.ItemSpec), extension = Path.GetExtension(item.ItemSpec);
        foreach (string raw in item.GetMetadata("PackagePath").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string path = raw.Replace('\\', '/').TrimStart('/');
            if (path.Length == 0) continue;
            if (path.EndsWith('/')) path += fileName;
            else if (!string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase)) path += "/" + fileName;
            yield return path;
        }
    }

    private static TranslationSource Read(string path, string name) => new(name.Replace('\\', '/'), File.ReadAllBytes(path));

    private static TaskItem Item(string path, string packagePath)
    {
        var item = new TaskItem(path);
        item.SetMetadata("PackagePath", packagePath);
        return item;
    }

    private static string Escape(string value) => value.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;");

    private static void WriteIfChanged(string path, string content)
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes(content);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        File.WriteAllBytes(path, bytes);
    }

    private void Error(string code, string file, string message) =>
        BuildEngine.LogErrorEvent(new BuildErrorEventArgs("translations", code, file, 0, 0, 0, 0, message, code, nameof(Ramf2PackCatalog)));

    // The catalog IDs of the first-party packages: rax-, and the former runic- of a package packed before the rename.
    private static bool IsReservedCatalog(string catalog) =>
        catalog.StartsWith("rax-", StringComparison.Ordinal) || catalog.StartsWith("runic-", StringComparison.Ordinal);  // rax-rename: keep
}
