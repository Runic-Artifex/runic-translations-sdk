using System;
using System.Collections.Generic;

// RunicArtifex.Translations.Build links this file, as it links PathContainment: its source discovery task runs on every build
// and must not load the compiler, which the Build package does not ship beside the task.
#if RAX_TRANSLATIONS_BUILD
namespace RunicArtifex.Translations.Build;
#else
namespace RunicArtifex.Translations.Compiler;
#endif

/// <summary>
/// The two spellings of a catalog. <see cref="Rax"/> is the current one, since the Runic Artifex rename (D079.26,
/// D079.28, D079.29): <c>rax.json</c>, <c>*.ramf2</c>, <c>rax:</c> and <c>rax/&lt;catalog&gt;/</c>.
/// <see cref="Runic"/> is the former one, which packages built before the rename ship; the members below spell its
/// names. The content is the same.
/// </summary>
internal enum TranslationCatalogFormat
{
    Runic,
    Rax,
}

/// <summary>
/// The catalog formats a package may ship (rename plan §6.4, P6). A library catalog is read in either format: a
/// package built before the rename ships the former one, and Command Line, whose package carries the
/// <c>rax-command-line</c> catalog, moved to the new one before Translations did. Each name tells its format, so a
/// source with the former extension spells the former namespace and is read as if it spelled the current one. When a package
/// ships both, the new names are preferred (<see cref="PackagePreference"/>). Packing, the project's own catalog and
/// everything else keep <see cref="Current"/>.
/// </summary>
/// <remarks>
/// 0.16 prepared the rename with <see cref="Current"/> still <see cref="TranslationCatalogFormat.Runic"/>. The rename
/// (0.17) changed <see cref="Current"/> to <see cref="TranslationCatalogFormat.Rax"/>; a package catalog in the
/// <see cref="TranslationCatalogFormat.Runic"/> format is still read, with a warning (the build's <c>RAXTR0109</c>),
/// through 1.0.x (D080.7). The lines that spell the former names carry the rename script's keep marker.
/// </remarks>
internal static class TranslationCatalogFormats
{
    /// <summary>The format this release writes and the project's own catalog uses.</summary>
    internal const TranslationCatalogFormat Current = TranslationCatalogFormat.Rax;

    /// <summary>The order in which a package's catalog is looked for: the new names first.</summary>
    internal static readonly IReadOnlyList<TranslationCatalogFormat> PackagePreference = [TranslationCatalogFormat.Rax, TranslationCatalogFormat.Runic];

    internal static string ProjectFileName(TranslationCatalogFormat format) => format == TranslationCatalogFormat.Rax ? "rax.json" : "runic.json";  // rax-rename: keep

    internal static string SourceExtension(TranslationCatalogFormat format) => format == TranslationCatalogFormat.Rax ? ".ramf2" : ".rmf2";  // rax-rename: keep

    /// <summary>The MF2 namespace of the functions, options and markup Translations defines, with its colon.</summary>
    internal static string Namespace(TranslationCatalogFormat format) => format == TranslationCatalogFormat.Rax ? "rax:" : "runic:";  // rax-rename: keep

    /// <summary>The package folder that holds packed catalogs, <c>rax</c> or the former one.</summary>
    internal static string PackageFolder(TranslationCatalogFormat format) => format == TranslationCatalogFormat.Rax ? "rax" : "runic";  // rax-rename: keep

    /// <summary>The format of a catalog by its project file: <c>rax.json</c> is <see cref="TranslationCatalogFormat.Rax"/>, any other name <see cref="TranslationCatalogFormat.Runic"/>.</summary>
    internal static TranslationCatalogFormat OfProject(string path) =>
        string.Equals(FileName(path), ProjectFileName(TranslationCatalogFormat.Rax), StringComparison.Ordinal) ? TranslationCatalogFormat.Rax : TranslationCatalogFormat.Runic;

    /// <summary>The format of a source by its extension: <c>.ramf2</c> is <see cref="TranslationCatalogFormat.Rax"/>; the former extension and <c>.mf2</c> are <see cref="TranslationCatalogFormat.Runic"/>.</summary>
    internal static TranslationCatalogFormat OfSource(string path) =>
        path.EndsWith(SourceExtension(TranslationCatalogFormat.Rax), StringComparison.OrdinalIgnoreCase) ? TranslationCatalogFormat.Rax : TranslationCatalogFormat.Runic;

    /// <summary>Whether <paramref name="path"/> is an RAMF2 resource source in either format (<c>.ramf2</c> or the former extension).</summary>
    internal static bool IsResourceSource(string path) =>
        path.EndsWith(".rmf2", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ramf2", StringComparison.OrdinalIgnoreCase);  // rax-rename: keep

    /// <summary>Whether <paramref name="path"/> is a source of a catalog in <paramref name="format"/>: <c>.mf2</c>, or that format's resource extension.</summary>
    internal static bool IsSource(string path, TranslationCatalogFormat format) =>
        path.EndsWith(".mf2", StringComparison.OrdinalIgnoreCase) || path.EndsWith(SourceExtension(format), StringComparison.OrdinalIgnoreCase);

    /// <summary>The file name of an RAMF2 resource source without its extension (<c>en</c> for <c>en.ramf2</c> and its former spelling); null for another file.</summary>
    internal static string? ResourceStem(string fileName)
    {
        foreach (TranslationCatalogFormat format in PackagePreference)
        {
            string extension = SourceExtension(format);
            if (fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) return fileName.Substring(0, fileName.Length - extension.Length);
        }
        return null;
    }

    /// <summary>
    /// A function, option or markup name as the compiler knows it: in a source of the format that is not
    /// <see cref="Current"/>, that format's namespace becomes the current one (<c>uuid</c> in the former namespace, in a
    /// source with the former extension, reads as <c>rax:uuid</c>). Every other name is unchanged.
    /// </summary>
    internal static string CanonicalName(string name, TranslationCatalogFormat sourceFormat)
    {
        if (sourceFormat == Current) return name;
        string prefix = Namespace(sourceFormat);
        return name.StartsWith(prefix, StringComparison.Ordinal) ? string.Concat(Namespace(Current).AsSpan(), name.AsSpan(prefix.Length)) : name;
    }

    /// <summary>
    /// The end of an "unknown function" or "unknown markup" error for a name in the former namespace, which only a package
    /// catalog in the former format reads (D079.28): it names the replacement. Empty for any other name.
    /// </summary>
    internal static string FormerNamespaceHint(string name)
    {
        string former = Namespace(TranslationCatalogFormat.Runic);
        if (!name.StartsWith(former, StringComparison.Ordinal)) return string.Empty;
        string current = string.Concat(Namespace(Current).AsSpan(), name.AsSpan(former.Length));
        return " Its namespace is renamed (the Runic Artifex rename): write '" + current + "'; rax migrate rewrites a catalog.";
    }

    /// <summary>
    /// A function, option or markup name as a release from before the rename spells it: the current namespace becomes the
    /// former one (<c>rax:uuid</c> is <c>uuid</c> in the former namespace), the inverse of <see cref="CanonicalName"/>. Custom
    /// markup cannot use the current namespace, so every name in it is a built-in. Every other name is unchanged.
    /// </summary>
    internal static string FormerName(string name)
    {
        string current = Namespace(Current);
        return name.StartsWith(current, StringComparison.Ordinal) ? string.Concat(Namespace(TranslationCatalogFormat.Runic).AsSpan(), name.AsSpan(current.Length)) : name;
    }

    /// <summary>Whether a package catalog in <paramref name="format"/> is in the former format, which warns.</summary>
    internal static bool IsFormer(TranslationCatalogFormat format, TranslationCatalogFormat current = Current) =>
        format == TranslationCatalogFormat.Runic && current != TranslationCatalogFormat.Runic;

    /// <summary>
    /// The warning for a package catalog read in <paramref name="format"/>, or null when
    /// it is not the former format. From the rename (0.17) on, a package catalog in the former format gets one.
    /// </summary>
    internal static string? FormerFormatWarning(string catalog, string? package, TranslationCatalogFormat format, TranslationCatalogFormat current = Current)
    {
        if (!IsFormer(format, current)) return null;
        string from = string.IsNullOrEmpty(package) ? "A package" : "Package '" + package + "'";
        return from + " ships catalog '" + catalog + "' in the former format (" + ProjectFileName(format) + ", *" + SourceExtension(format) + ", " +
            Namespace(format) + ", " + PackageFolder(format) + "/). It is read as before; ask its author for a release built with this Translations release, " +
            "which ships " + ProjectFileName(current) + ", *" + SourceExtension(current) + " and " + Namespace(current) + ".";
    }

    /// <summary>
    /// The warning for a library catalog that <c>rax-translations generate</c> reads in the former format, named by its former
    /// project file: an npm library built before the rename, whose catalog the Vite plugin regenerates (P6 for npm).
    /// </summary>
    internal static string FormerProjectWarning(TranslationCatalogFormat current = Current) =>
        "This library catalog is in the former format (" + ProjectFileName(TranslationCatalogFormat.Runic) + ", *" + SourceExtension(TranslationCatalogFormat.Runic) + ", " +
        Namespace(TranslationCatalogFormat.Runic) + "). It is read as before; a library built with this Translations release ships " + ProjectFileName(current) + ", *" +
        SourceExtension(current) + " and " + Namespace(current) + ", and rax migrate rewrites a project's own catalog.";

    private static string FileName(string path)
    {
        int slash = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
        return slash < 0 ? path : path.Substring(slash + 1);
    }
}
