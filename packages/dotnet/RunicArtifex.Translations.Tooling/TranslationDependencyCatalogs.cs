using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using RunicArtifex.Translations.Compiler;

namespace RunicArtifex.Translations.Tooling;

/// <summary>Where a library catalog comes from.</summary>
internal enum TranslationDependencyOrigin
{
    /// <summary>A NuGet package that packs <c>rax/&lt;catalog&gt;/</c> (<c>RaxTranslationsPackCatalog</c>), or the former folder.</summary>
    NuGet,
    /// <summary>An npm package whose <c>package.json#raxTranslations</c> names its packed rax.json, or the former declaration.</summary>
    Npm,
}

/// <summary>
/// A library catalog that an application can override: the packed <c>rax.json</c> of an installed package, with the
/// sources beside it (<c>rax/&lt;catalog&gt;/</c>, or the former folder). Found from the restore output and <c>node_modules</c>, as the build
/// and the Vite plugin find it; nothing is downloaded or restored.
/// </summary>
/// <param name="Catalog">The catalog ID.</param>
/// <param name="Package">The package ID (NuGet) or name (npm).</param>
/// <param name="Version">The installed version.</param>
/// <param name="ProjectPath">The absolute path of the packed rax.json.</param>
internal sealed record TranslationDependencyCatalog(string Catalog, string Package, string Version, TranslationDependencyOrigin Origin, string ProjectPath)
{
    /// <summary>The directory of the packed catalog.</summary>
    internal string Root => Path.GetDirectoryName(ProjectPath)!;

    /// <summary>The packed <c>contract.json</c> (the base locale's locale artifact v5), or null when the package has none (npm).</summary>
    internal string? ContractPath => File.Exists(Path.Combine(Root, "contract.json")) ? Path.Combine(Root, "contract.json") : null;

    /// <summary>Whether one of <paramref name="packages"/> (rax.json <c>overrides[].from</c>) names this package.</summary>
    internal bool IsFrom(IReadOnlyList<string>? packages) => packages is null ||
        packages.Any(package => string.Equals(package, Package, Origin == TranslationDependencyOrigin.NuGet ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>"Acme.Grid 1.2.0" or "@acme/grid@1.2.0".</summary>
    internal string Display => Origin == TranslationDependencyOrigin.NuGet ? Package + " " + Version : Package + "@" + Version;
}

/// <summary>
/// A library catalog an application overrides: an entry of rax.json <c>overrides</c>, or a directory under
/// <c>translations/overrides/</c> that rax.json does not list (<see cref="Listed"/> false; the build ignores it).
/// </summary>
/// <param name="Directory">The absolute path of <c>translations/overrides/&lt;catalog&gt;/</c>, whether it exists or not.</param>
/// <param name="Dependency">The installed catalog, or null when no restored package ships it.</param>
/// <param name="Problem">Why <see cref="Dependency"/> is null or the target is not built, as the build reports it (<c>RAXTR0104</c>); null when usable.</param>
internal sealed record TranslationOverrideTarget(string Catalog, string? From, string Directory, TranslationDependencyCatalog? Dependency, string? Problem)
{
    /// <summary>Whether rax.json lists the catalog in <c>overrides</c>.</summary>
    internal bool Listed { get; init; } = true;

    /// <summary>The review file that records the library text each override was written for: <c>overrides/&lt;catalog&gt;/&lt;catalog&gt;.review.json</c>.</summary>
    internal string ReviewPath => Path.Combine(Directory, Catalog + ".review.json");

    /// <summary>The override source of a locale: <c>overrides/&lt;catalog&gt;/&lt;locale&gt;.ramf2</c>.</summary>
    internal string SourcePath(string locale) => Path.Combine(Directory, locale + ".ramf2");
}

/// <summary>The library catalogs a translation project can use and the ones its rax.json overrides.</summary>
/// <param name="ProjectPath">The absolute path of the application's rax.json.</param>
/// <param name="OverridesRoot">The absolute path of <c>overrides/</c> beside rax.json when it declares <c>overrides</c>, else null.</param>
/// <param name="Catalogs">Every installed library catalog, by catalog ID.</param>
/// <param name="Overrides">The overridden catalogs, in rax.json order, then unlisted directories by name.</param>
/// <param name="Warnings">Problems that left catalogs out (an unreadable restore output, an invalid npm declaration).</param>
internal sealed record TranslationDependencyResolution(string ProjectPath, string? OverridesRoot, IReadOnlyList<TranslationDependencyCatalog> Catalogs,
    IReadOnlyList<TranslationOverrideTarget> Overrides, IReadOnlyList<string> Warnings)
{
    /// <summary>
    /// The files the resolution read besides rax.json (restore outputs, the application's package.json and
    /// <c>node_modules/.package-lock.json</c>): a cache of the resolution is valid while they are unchanged.
    /// </summary>
    internal IReadOnlyList<string> Inputs { get; init; } = [];

    /// <summary>The override target of a catalog ID, or null.</summary>
    internal TranslationOverrideTarget? Override(string catalog) => Overrides.FirstOrDefault(target => string.Equals(target.Catalog, catalog, StringComparison.Ordinal));

    /// <summary>
    /// The override target of a catalog: the rax.json entry, an unlisted directory, or for an installed catalog rax.json
    /// does not override yet a new unlisted target (<see cref="TranslationOverrideChanges.Declare"/> lists it). Null when no
    /// installed package ships the catalog and rax.json does not name it.
    /// </summary>
    internal TranslationOverrideTarget? TargetFor(string catalog)
    {
        if (Override(catalog) is { } target) return target;
        TranslationDependencyCatalog? installed = Catalogs.FirstOrDefault(item => item.Catalog == catalog);
        if (installed is null || !TranslationReviewFile.IsFileName(catalog)) return null;
        string directory = Path.Combine(OverridesRoot ?? Path.Combine(Path.GetDirectoryName(ProjectPath)!, "overrides"), catalog);
        return new TranslationOverrideTarget(catalog, installed.Package, directory, installed,
            $"Catalog '{catalog}' is not listed in rax.json \"overrides\".") { Listed = false };
    }

    /// <summary>The override target whose directory holds <paramref name="path"/>, or null when the file is not an override source.</summary>
    internal TranslationOverrideTarget? OverrideOf(string path)
    {
        if (OverridesRoot is null) return null;
        string full = Path.GetFullPath(path);
        string? relative = PathContainment.RelativeWithin(OverridesRoot, full);
        if (relative is null || relative == ".") return null;
        int separator = relative.IndexOf('/');
        return separator <= 0 ? null : Override(relative[..separator]);
    }
}

/// <summary>
/// The names an npm library declares its catalog under: <see cref="Current"/>, or <see cref="Former"/>, which a library built
/// with Translations 0.16 or earlier ships (P6 for npm, #335): its packed project is read in the former format by its file
/// name (<see cref="TranslationCatalogFormats.OfProject"/>), as a NuGet package's is, through 1.0.x. The Vite plugin's
/// discovery (<c>dependencies.ts</c>) reads the same names.
/// </summary>
/// <param name="Field">The member of package.json that declares the catalog.</param>
/// <param name="ManifestExport">The <c>exports</c> key of the prebuilt web module manifest.</param>
/// <param name="Project">The file name of the packed project.</param>
internal sealed record NpmDeclaration(string Field, string ManifestExport, string Project)
{
    internal static readonly NpmDeclaration Current = new("raxTranslations", "./rax-translations", TranslationCatalogFormats.ProjectFileName(TranslationCatalogFormat.Rax));
    internal static readonly NpmDeclaration Former = new(FormerField, FormerManifestExport, TranslationCatalogFormats.ProjectFileName(TranslationCatalogFormat.Runic));

    private const string FormerField = "runicTranslations";  // rax-rename: keep
    private const string FormerManifestExport = "./runic-translations";  // rax-rename: keep

    /// <summary>
    /// The warning for a package that declares its catalog in the former format, the build's <c>RAXTR0109</c> for npm; the
    /// Vite plugin reports the same text.
    /// </summary>
    internal static string FormerFormatWarning(string package, string catalog) =>
        "RAXTR0109: Package '" + package + "' ships catalog '" + catalog + "' in the former format (package.json#" + Former.Field + ", " + Former.Project + ", *" +
        TranslationCatalogFormats.SourceExtension(TranslationCatalogFormat.Runic) + ", " + TranslationCatalogFormats.Namespace(TranslationCatalogFormat.Runic) +
        "). It is read as before; ask its author for a release built with this Translations release, which declares package.json#" + Current.Field + " and ships " +
        Current.Project + ", *" + TranslationCatalogFormats.SourceExtension(TranslationCatalogFormats.Current) + " and " + TranslationCatalogFormats.Namespace(TranslationCatalogFormats.Current) + ".";
}

/// <summary>
/// Finds the library catalogs of an application's dependencies and the catalogs its rax.json overrides, for the
/// Translations Editor, the language server and <c>rax-translations overrides</c>. NuGet catalogs come from the
/// project's restore output (<c>obj/project.assets.json</c>): every package whose files include
/// <c>rax/&lt;catalog&gt;/rax.json</c>, which is what <c>RaxTranslationsPackCatalog</c> packs (or the former names). npm catalogs come
/// from <c>node_modules</c> by the Vite plugin's rules: the dependencies of the nearest package.json that declare
/// <c>raxTranslations</c> (or the former declaration, <see cref="NpmDeclaration.Former"/>), and transitively theirs. Nothing is
/// restored or installed; a project that was not restored shows no NuGet catalogs.
/// </summary>
internal static class TranslationDependencyCatalogs
{
    private const long MaximumAssetsBytes = 64L * 1024 * 1024;
    private const long MaximumManifestBytes = 1024 * 1024;
    private const int MaximumSourceBytes = 8 * 1024 * 1024;
    private const int MaximumSources = 10_000;
    private const int MaximumNpmPackages = 5_000;
    private static readonly string[] ProjectExtensions = [".csproj", ".fsproj", ".vbproj"];
    private static readonly string[] ApplicationFields = ["dependencies", "devDependencies", "peerDependencies", "optionalDependencies"];
    private static readonly string[] LibraryFields = ["dependencies", "peerDependencies", "optionalDependencies"];
    // Missing optional and peer dependencies are normal (the Vite plugin warns about the others).
    private static readonly string[] RequiredFields = ["dependencies", "devDependencies"];
    // The catalog ID pattern of rax.json, which the Vite plugin and the pack task check.
    private static readonly System.Text.RegularExpressions.Regex CatalogPattern = new("^[a-z][a-z0-9.-]*$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    // What an install rewrites at the application's (or a workspace's) root, besides node_modules itself.
    private static readonly string[] NpmStateFiles = [Path.Combine("node_modules", ".package-lock.json"), Path.Combine("node_modules", ".modules.yaml"),
        Path.Combine("node_modules", ".yarn-state.yml"), "package-lock.json", "npm-shrinkwrap.json", "pnpm-lock.yaml", "yarn.lock", "bun.lock", "bun.lockb"];

    /// <summary>Resolves the library catalogs of the project whose rax.json is <paramref name="projectPath"/>.</summary>
    /// <param name="projectBytes">The rax.json content to use instead of the file (an unsaved buffer), or null.</param>
    internal static TranslationDependencyResolution Resolve(string projectPath, byte[]? projectBytes = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(projectPath);
        string fullProject = Path.GetFullPath(projectPath);
        string directory = Path.GetDirectoryName(fullProject)!;
        var warnings = new List<string>();
        byte[] bytes = projectBytes ?? (File.Exists(fullProject) ? File.ReadAllBytes(fullProject) : []);
        IReadOnlyList<Ramf2OverrideV5> declared = bytes.Length == 0 ? [] : TranslationCompiler.ReadOverridesV5(new TranslationSource(fullProject, bytes));
        bool declaresOverrides = DeclaresOverrides(bytes);
        string? overridesRoot = declaresOverrides ? Path.Combine(directory, "overrides") : null;

        var catalogs = new List<TranslationDependencyCatalog>();
        // Every restore output the search would read, existing or not, so a first restore invalidates a cached resolution.
        var inputs = new List<string>(AssetsCandidates(directory));
        if (FindApplicationRoot(directory) is { } npmRoot)
        {
            inputs.Add(Path.Combine(npmRoot, "package.json"));
            // npm workspaces, pnpm and Yarn install at a root above the application: the node_modules directories and the
            // install state of every directory up to the repository root.
            for (string? current = npmRoot; current is not null; current = Path.GetDirectoryName(current))
            {
                inputs.Add(Path.Combine(current, "node_modules"));
                inputs.AddRange(NpmStateFiles.Select(file => Path.Combine(current, file)));
                if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))) break;
            }
        }
        var conflicts = new Dictionary<string, string>(StringComparer.Ordinal);
        catalogs.AddRange(DiscoverNuGet(directory, warnings, cancellationToken));
        catalogs.AddRange(DiscoverNpm(directory, warnings, conflicts, cancellationToken));
        catalogs.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Catalog, right.Catalog) is var order and not 0 ? order : left.Origin.CompareTo(right.Origin));

        var targets = new List<TranslationOverrideTarget>();
        string overridesDirectory = overridesRoot ?? Path.Combine(directory, "overrides");
        foreach (Ramf2OverrideV5 item in declared)
        {
            if (!TranslationReviewFile.IsFileName(item.Catalog) || targets.Any(target => target.Catalog == item.Catalog)) continue;
            TranslationDependencyCatalog[] shipped = catalogs.Where(catalog => catalog.Catalog == item.Catalog).ToArray();
            TranslationDependencyCatalog[] from = shipped.Where(catalog => catalog.IsFrom(item.From)).ToArray();
            string named = "'" + string.Join("' or '", item.From) + "'";
            string? problem = null;
            if (from.Length == 0)
                problem = shipped.Length == 0
                    ? $"Catalog '{item.Catalog}' to override is not packed by any installed package; reference {named} and restore (dotnet restore, npm install). " +
                      "Library catalogs are found in the restore output obj/project.assets.json (or artifacts/obj/<project>/ with UseArtifactsOutput) and in node_modules; " +
                      "a custom BaseIntermediateOutputPath, MSBuildProjectExtensionsPath or ArtifactsPath, and Yarn Plug'n'Play, are not searched."
                    : $"Catalog '{item.Catalog}' comes from package '{string.Join("', '", shipped.Select(static catalog => catalog.Package))}', not {named}; correct \"from\" in rax.json.";
            else if (conflicts.TryGetValue(item.Catalog, out string? conflict))
                problem = conflict;
            targets.Add(new TranslationOverrideTarget(item.Catalog, string.Join(", ", item.From), Path.Combine(overridesDirectory, item.Catalog), from.FirstOrDefault(), problem));
        }
        if (overridesRoot is not null && Directory.Exists(overridesRoot))
            foreach (string child in Directory.EnumerateDirectories(overridesRoot).Order(StringComparer.Ordinal))
            {
                string name = Path.GetFileName(child);
                if (targets.Any(target => target.Catalog == name) || !TranslationReviewFile.IsFileName(name)) continue;
                targets.Add(new TranslationOverrideTarget(name, null, child, catalogs.FirstOrDefault(catalog => catalog.Catalog == name),
                    $"translations/overrides/{name} is not listed in rax.json \"overrides\"; its sources are ignored.") { Listed = false });
            }
        return new TranslationDependencyResolution(fullProject, overridesRoot, catalogs, targets, warnings) { Inputs = inputs };
    }

    private static bool DeclaresOverrides(byte[] bytes)
    {
        if (bytes.Length == 0) return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = false });
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("overrides", out _);
        }
        catch (JsonException) { return false; }
    }

    /// <summary>The library catalogs of the NuGet packages the .NET project that holds <paramref name="directory"/> restored.</summary>
    internal static IReadOnlyList<TranslationDependencyCatalog> DiscoverNuGet(string directory, List<string> warnings, CancellationToken cancellationToken = default)
    {
        var result = new List<TranslationDependencyCatalog>();
        foreach (string assets in AssetsFiles(directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (new FileInfo(assets).Length > MaximumAssetsBytes) { warnings.Add($"'{assets}' is larger than 64 MiB; its packages were not searched for catalogs."); continue; }
                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(assets));
                JsonElement root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                var folders = new List<string>();
                if (root.TryGetProperty("packageFolders", out JsonElement packageFolders) && packageFolders.ValueKind == JsonValueKind.Object)
                    foreach (System.Text.Json.JsonProperty folder in packageFolders.EnumerateObject()) folders.Add(folder.Name);
                if (!root.TryGetProperty("libraries", out JsonElement libraries) || libraries.ValueKind != JsonValueKind.Object) continue;
                // The build sees a packed catalog only through the buildTransitive props NuGet imports, which a restore lists
                // as "build" assets of the package in some target framework; ExcludeAssets="build" (or buildTransitive) drops them.
                HashSet<string>? imported = null;
                if (root.TryGetProperty("targets", out JsonElement targets) && targets.ValueKind == JsonValueKind.Object)
                {
                    imported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (System.Text.Json.JsonProperty framework in targets.EnumerateObject())
                        if (framework.Value.ValueKind == JsonValueKind.Object)
                            foreach (System.Text.Json.JsonProperty package in framework.Value.EnumerateObject())
                                if (package.Value.ValueKind == JsonValueKind.Object && package.Value.TryGetProperty("build", out JsonElement build) &&
                                    build.ValueKind == JsonValueKind.Object && build.EnumerateObject().Any())
                                    imported.Add(package.Name);
                }
                foreach (System.Text.Json.JsonProperty library in libraries.EnumerateObject())
                {
                    JsonElement value = library.Value;
                    if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("type", out JsonElement type) || type.ValueKind != JsonValueKind.String ||
                        type.GetString() != "package" || !value.TryGetProperty("path", out JsonElement path) || path.ValueKind != JsonValueKind.String ||
                        !value.TryGetProperty("files", out JsonElement files) || files.ValueKind != JsonValueKind.Array) continue;
                    int slash = library.Name.IndexOf('/');
                    if (slash <= 0) continue;
                    string package = library.Name[..slash], version = library.Name[(slash + 1)..];
                    // A package's catalog under the former names (built before the rename) or as
                    // rax/<catalog>/rax.json; the new format first when a package ships both (TranslationCatalogFormats).
                    var packedFiles = new List<(TranslationCatalogFormat Format, string Catalog)>();
                    foreach (JsonElement file in files.EnumerateArray())
                    {
                        if (file.ValueKind != JsonValueKind.String) continue;
                        string[] segments = file.GetString()!.Split('/');
                        if (segments.Length != 3 || !TranslationReviewFile.IsFileName(segments[1])) continue;
                        foreach (TranslationCatalogFormat format in TranslationCatalogFormats.PackagePreference)
                            if (segments[0] == TranslationCatalogFormats.PackageFolder(format) && segments[2] == TranslationCatalogFormats.ProjectFileName(format))
                                packedFiles.Add((format, segments[1]));
                    }
                    packedFiles.Sort((left, right) => left.Format == right.Format ? 0 : left.Format == TranslationCatalogFormats.PackagePreference[0] ? -1 : 1);
                    foreach ((TranslationCatalogFormat format, string catalog) in packedFiles)
                    {
                        string[] segments = [TranslationCatalogFormats.PackageFolder(format), catalog, TranslationCatalogFormats.ProjectFileName(format)];
                        foreach (string folder in folders)
                        {
                            string candidate = Path.GetFullPath(Path.Combine(folder, path.GetString()!, segments[0], segments[1], segments[2]));
                            if (!File.Exists(candidate)) continue;
                            if (imported is not null && !imported.Contains(library.Name))
                            {
                                warnings.Add($"Package '{package}' {version} packs catalog '{segments[1]}', but the restore excludes its build assets (ExcludeAssets or PrivateAssets with \"build\" or \"buildTransitive\"), so the build does not use the catalog or overrides of it.");
                                break;
                            }
                            if (!result.Any(item => item.Catalog == segments[1] && string.Equals(item.Package, package, StringComparison.OrdinalIgnoreCase)))
                            {
                                result.Add(new TranslationDependencyCatalog(segments[1], package, version, TranslationDependencyOrigin.NuGet, candidate));
                                if (TranslationCatalogFormats.FormerFormatWarning(segments[1], package, format) is { } former) warnings.Add(former);
                            }
                            break;
                        }
                    }
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            {
                warnings.Add($"The restore output '{assets}' cannot be read: {error.Message}");
            }
        }
        return result;
    }

    // The restore outputs AssetsFiles would read, whether they exist yet or not.
    private static IEnumerable<string> AssetsCandidates(string directory)
    {
        for (string? current = Path.GetFullPath(directory); current is not null; current = Path.GetDirectoryName(current))
        {
            string[] projects;
            try { projects = Directory.EnumerateFiles(current).Where(file => ProjectExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
            if (projects.Length == 0)
            {
                if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))) yield break;
                continue;
            }
            yield return Path.Combine(current, "obj", "project.assets.json");
            foreach (string project in projects)
                for (string? above = current; above is not null; above = Path.GetDirectoryName(above))
                {
                    yield return Path.Combine(above, "artifacts", "obj", Path.GetFileNameWithoutExtension(project), "project.assets.json");
                    if (Directory.Exists(Path.Combine(above, ".git")) || File.Exists(Path.Combine(above, ".git"))) break;
                }
            yield break;
        }
    }

    // obj/project.assets.json of the nearest directory at or above the rax.json directory that holds a project file, and
    // artifacts/obj/<project>/project.assets.json (UseArtifactsOutput) in a directory above it.
    private static IEnumerable<string> AssetsFiles(string directory)
    {
        for (string? current = Path.GetFullPath(directory); current is not null; current = Path.GetDirectoryName(current))
        {
            string[] projects;
            try { projects = Directory.EnumerateFiles(current).Where(file => ProjectExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { yield break; }
            if (projects.Length == 0)
            {
                // A repository root ends the search; a rax.json is never part of a project above it.
                if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))) yield break;
                continue;
            }
            string local = Path.Combine(current, "obj", "project.assets.json");
            if (File.Exists(local)) { yield return local; yield break; }
            foreach (string project in projects)
                for (string? above = current; above is not null; above = Path.GetDirectoryName(above))
                {
                    string artifacts = Path.Combine(above, "artifacts", "obj", Path.GetFileNameWithoutExtension(project), "project.assets.json");
                    if (File.Exists(artifacts)) { yield return artifacts; break; }
                }
            yield break;
        }
    }

    /// <summary>
    /// The library catalogs of the npm dependencies of the nearest package.json at or above <paramref name="directory"/>, as
    /// the Vite plugin's <c>dependencies: "auto"</c> finds them; none without a package.json.
    /// </summary>
    /// <param name="conflicts">Receives, per catalog ID, why the Vite plugin rejects it: two versions of it, or two packages that ship it.</param>
    internal static IReadOnlyList<TranslationDependencyCatalog> DiscoverNpm(string directory, List<string> warnings, Dictionary<string, string>? conflicts = null,
        CancellationToken cancellationToken = default)
    {
        string? root = FindApplicationRoot(directory);
        var result = new List<TranslationDependencyCatalog>();
        if (root is null) return result;
        JsonElement? application = ReadPackage(Path.Combine(root, "package.json"), warnings);
        if (application is null) return result;
        if (PlugAndPlay(root) is { } marker)
        {
            warnings.Add($"Yarn Plug'n'Play ({marker}) installs no node_modules, so npm library catalogs are not found here, and the Vite plugin's dependencies: \"auto\" rejects it. " +
                "Set \"nodeLinker: node-modules\" in .yarnrc.yml to override library catalogs.");
            return result;
        }
        var queue = new List<(string Name, string From, string DeclaredBy, bool Required)>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        Enqueue(application.Value, root, "the application", ApplicationFields);
        for (int index = 0; index < queue.Count && visited.Count < MaximumNpmPackages; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            (string name, string from, string declaredBy, bool required) = queue[index];
            string? packageJson = FindPackage(from, name);
            if (packageJson is null)
            {
                if (required) warnings.Add($"Dependency '{name}' of {declaredBy} is not installed in node_modules, so its catalog (if it has one) is not found; run the package manager's install.");
                continue;
            }
            string packageRoot = Path.GetDirectoryName(Path.GetFullPath(packageJson))!;
            try { packageRoot = new DirectoryInfo(packageRoot).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? packageRoot; }
            catch (IOException) { }
            if (!visited.Add(packageRoot)) continue;
            if (ReadPackage(packageJson, warnings) is not { } description) continue;
            // package.json#raxTranslations, else the former declaration of a library built with 0.16 or earlier.
            NpmDeclaration spelling = !description.TryGetProperty(NpmDeclaration.Current.Field, out _) && description.TryGetProperty(NpmDeclaration.Former.Field, out _)
                ? NpmDeclaration.Former : NpmDeclaration.Current;
            if (!description.TryGetProperty(spelling.Field, out JsonElement declared)) continue;
            if (declared.ValueKind != JsonValueKind.Object || !declared.TryGetProperty("catalog", out JsonElement catalogValue) || catalogValue.ValueKind != JsonValueKind.String ||
                !declared.TryGetProperty("project", out JsonElement projectValue) || projectValue.ValueKind != JsonValueKind.String)
            {
                warnings.Add($"Dependency '{name}' ({packageRoot}) declares an invalid {spelling.Field} catalog; it needs \"catalog\" and \"project\".");
                continue;
            }
            string catalog = catalogValue.GetString()!, project = projectValue.GetString()!;
            string projectPath = Path.GetFullPath(project, packageRoot);
            // The Vite plugin's checks of a declaration; it fails the build on each, so the package is left out here with a warning.
            if (!CatalogPattern.IsMatch(catalog) || !TranslationReviewFile.IsFileName(catalog))
            {
                warnings.Add($"Dependency '{name}' ({packageRoot}) declares an invalid {spelling.Field} catalog: '{catalog}' is not a catalog ID such as 'acme.grid'.");
                continue;
            }
            // rax-* and the former `runic-*` catalog IDs belong to the first-party packages, as in the Vite plugin.  // rax-rename: keep
            if ((catalog.StartsWith("rax-", StringComparison.Ordinal) || catalog.StartsWith("runic-", StringComparison.Ordinal)) && !name.StartsWith("@runic-artifex/", StringComparison.Ordinal))  // rax-rename: keep
            {
                warnings.Add($"Dependency '{name}' ({packageRoot}) declares catalog ID '{catalog}', which is reserved for the Runic Artifex packages (RAXTR0106).");
                continue;
            }
            if (Path.IsPathRooted(project) || !IsWithin(packageRoot, projectPath) || !File.Exists(projectPath))
            {
                warnings.Add($"Dependency '{name}' ({packageRoot}) declares {spelling.Field}.project '{project}', which is not a {spelling.Project} inside the package.");
                continue;
            }
            if (ExportedManifest(description, spelling.ManifestExport) is not { } exported || Path.IsPathRooted(exported) || !IsWithin(packageRoot, Path.GetFullPath(exported, packageRoot)) ||
                !File.Exists(Path.GetFullPath(exported, packageRoot)))
            {
                warnings.Add($"Dependency '{name}' ({packageRoot}) declares catalog '{catalog}' but does not export '{spelling.ManifestExport}' as an existing web module manifest inside the package, which the Vite plugin requires.");
                continue;
            }
            string version = description.TryGetProperty("version", out JsonElement versionValue) && versionValue.ValueKind == JsonValueKind.String ? versionValue.GetString()! : "";
            // Breadth first: the copy nearest the application is the one the plugin regenerates. Copies of the same package
            // and version share it; two versions, or two packages, that ship one catalog ID fail the Vite build.
            if (result.FirstOrDefault(item => item.Catalog == catalog) is not { } existing)
            {
                result.Add(new TranslationDependencyCatalog(catalog, name, version, TranslationDependencyOrigin.Npm, projectPath));
                if (spelling == NpmDeclaration.Former) warnings.Add(NpmDeclaration.FormerFormatWarning(name, catalog));
            }
            else if (existing.Package != name || existing.Version != version)
            {
                string conflict = existing.Package != name
                    ? $"Dependencies '{existing.Package}' and '{name}' both ship catalog '{catalog}'; catalog IDs must be unique, and the Vite plugin fails the build."
                    : $"Catalog '{catalog}' is installed in two versions, '{name}@{existing.Version}' and '{name}@{version}' ({packageRoot}); the Vite plugin fails the build. Install one version (npm dedupe, or \"overrides\"/\"resolutions\" in package.json).";
                if (conflicts?.TryAdd(catalog, conflict) != false) warnings.Add(conflict);
            }
            Enqueue(description, packageRoot, $"'{name}'", LibraryFields);
        }
        return result;

        void Enqueue(JsonElement manifest, string from, string declaredBy, string[] fields)
        {
            var names = new SortedDictionary<string, bool>(StringComparer.Ordinal);
            foreach (string field in fields)
                if (manifest.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.Object)
                    foreach (System.Text.Json.JsonProperty dependency in value.EnumerateObject())
                        names[dependency.Name] = names.GetValueOrDefault(dependency.Name) || RequiredFields.Contains(field);
            foreach (var name in names) queue.Add((name.Key, from, declaredBy, name.Value));
        }
    }

    // exports["./rax-translations"] (or the former key): a path, or a conditions object whose "import" or "default" is one (as the
    // Vite plugin reads it).
    private static string? ExportedManifest(JsonElement description, string key)
    {
        if (!description.TryGetProperty("exports", out JsonElement exports) || exports.ValueKind != JsonValueKind.Object ||
            !exports.TryGetProperty(key, out JsonElement entry)) return null;
        if (entry.ValueKind == JsonValueKind.String) return entry.GetString();
        if (entry.ValueKind == JsonValueKind.Object)
            foreach (string condition in new[] { "import", "default" })
                if (entry.TryGetProperty(condition, out JsonElement value) && value.ValueKind == JsonValueKind.String) return value.GetString();
        return null;
    }

    // Yarn Plug'n'Play: a .pnp.cjs (or .pnp.js) with no node_modules between the application and the directory that holds it.
    private static string? PlugAndPlay(string root)
    {
        for (string? current = root; current is not null; current = Path.GetDirectoryName(current))
        {
            if (Directory.Exists(Path.Combine(current, "node_modules"))) return null;
            foreach (string file in new[] { ".pnp.cjs", ".pnp.js" })
                if (File.Exists(Path.Combine(current, file))) return Path.Combine(current, file);
        }
        return null;
    }

    // The nearest directory at or above directory with a package.json, as the Vite plugin finds the application.
    private static string? FindApplicationRoot(string directory)
    {
        for (string? current = Path.GetFullPath(directory); current is not null; current = Path.GetDirectoryName(current))
            if (File.Exists(Path.Combine(current, "package.json"))) return current;
        return null;
    }

    private static JsonElement? ReadPackage(string path, List<string> warnings)
    {
        try
        {
            if (new FileInfo(path).Length > MaximumManifestBytes) return null;
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            warnings.Add($"'{path}' cannot be read: {error.Message}");
            return null;
        }
    }

    // Node's lookup of a package directory: node_modules/<name> from the importing directory upward.
    private static string? FindPackage(string from, string name)
    {
        if (name.Length == 0 || name.Contains("..", StringComparison.Ordinal) || name.Contains('\\')) return null;
        for (string? directory = Path.GetFullPath(from); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            string candidate = Path.Combine([directory, "node_modules", .. name.Split('/'), "package.json"]);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    internal static bool IsWithin(string root, string path) => PathContainment.IsBelow(root, path);

    /// <summary>The packed rax.json of a library catalog and every <c>.ramf2</c>/<c>.mf2</c> file below it, as the build reads them.</summary>
    /// <exception cref="IOException">A file cannot be read, is larger than 8 MiB, or the catalog has more than 10,000 sources.</exception>
    internal static (TranslationSource Project, IReadOnlyList<TranslationSource> Sources) ReadLibrary(TranslationDependencyCatalog catalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var project = new TranslationSource(catalog.ProjectPath, ReadBounded(catalog.ProjectPath));
        var sources = new List<TranslationSource>();
        foreach (string file in EnumerateSources(catalog.Root, TranslationCatalogFormats.OfProject(catalog.ProjectPath), cancellationToken))
            sources.Add(new TranslationSource(file, ReadBounded(file)));
        return (project, sources);
    }

    /// <summary>
    /// A stamp of the packed rax.json and the sources <see cref="ReadLibrary"/> reads (path, size and write time of each):
    /// it changes when the installed catalog does, so a compilation of the library can be reused while it is the same.
    /// </summary>
    internal static string LibraryStamp(TranslationDependencyCatalog catalog, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var stamp = new System.Text.StringBuilder();
        foreach (string file in EnumerateSources(catalog.Root, TranslationCatalogFormats.OfProject(catalog.ProjectPath), cancellationToken).Prepend(catalog.ProjectPath))
        {
            var information = new FileInfo(file);
            stamp.Append(file).Append('|').Append(information.Exists ? information.Length : -1).Append('|')
                .Append(information.Exists ? information.LastWriteTimeUtc.Ticks : 0).Append('\n');
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(stamp.ToString())));
    }

    /// <summary>
    /// The override sources of a target (<c>&lt;locale&gt;.ramf2</c> files below its directory), with <paramref name="buffers"/>
    /// (absolute path → unsaved content) in place of the files and added when they are new.
    /// </summary>
    internal static IReadOnlyList<TranslationSource> ReadOverrides(TranslationOverrideTarget target, IReadOnlyDictionary<string, byte[]>? buffers = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        var sources = new SortedDictionary<string, TranslationSource>(StringComparer.Ordinal);
        if (Directory.Exists(target.Directory))
            foreach (string file in EnumerateSources(target.Directory, TranslationCatalogFormats.Current, cancellationToken))
                sources[new TranslationSource(file, []).Path] = new TranslationSource(file, ReadBounded(file));
        if (buffers is not null)
            foreach (var buffer in buffers)
                if (IsWithin(target.Directory, Path.GetFullPath(buffer.Key)) && TranslationCatalogFormats.IsSource(buffer.Key, TranslationCatalogFormats.Current))
                    sources[new TranslationSource(Path.GetFullPath(buffer.Key), []).Path] = new TranslationSource(Path.GetFullPath(buffer.Key), buffer.Value);
        return sources.Values.ToArray();
    }

    // The sources of a catalog in a format: .mf2, and .ramf2 or, for a package catalog in the rax format, .ramf2. Override
    // sources are the application's own, in the current format.
    private static List<string> EnumerateSources(string root, TranslationCatalogFormat format, CancellationToken cancellationToken)
    {
        var found = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count != 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                else if (TranslationCatalogFormats.IsSource(entry, format))
                {
                    if (found.Count >= MaximumSources) throw new IOException($"'{root}' holds more than {MaximumSources} translation sources.");
                    found.Add(entry);
                }
            }
        }
        found.Sort(StringComparer.Ordinal);
        return found;
    }

    private static byte[] ReadBounded(string path)
    {
        var information = new FileInfo(path);
        if (information.Length > MaximumSourceBytes) throw new IOException($"'{path}' is larger than 8 MiB.");
        return File.ReadAllBytes(path);
    }
}
