using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace RunicArtifex.Translations.Tool;

internal static class SchemaResources
{
    private static readonly (string FileName, string ResourceName)[] Schemas =
    [
        ("locale-artifact-v5.schema.json", "RunicArtifex.Translations.Tool.Schemas.locale-artifact-v5.schema.json"),
        ("external-pack-v5.schema.json", "RunicArtifex.Translations.Tool.Schemas.external-pack-v5.schema.json"),
        ("asset-manifest-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.asset-manifest-v1.schema.json"),
        ("web-module-manifest-v3.schema.json", "RunicArtifex.Translations.Tool.Schemas.web-module-manifest-v3.schema.json"),
        ("message-ast-v5.schema.json", "RunicArtifex.Translations.Tool.Schemas.message-ast-v5.schema.json"),
        ("capabilities-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.capabilities-v1.schema.json"),
        ("capabilities-v2.schema.json", "RunicArtifex.Translations.Tool.Schemas.capabilities-v2.schema.json"),
        ("project-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.project-v1.schema.json"),
        ("translations-tool-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.translations-tool-v1.schema.json"),
        ("translations-support-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.translations-support-v1.schema.json"),
        ("translations-status-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.translations-status-v1.schema.json"),
        ("translations-serve-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.translations-serve-v1.schema.json"),
        ("interchange-review-v2.schema.json", "RunicArtifex.Translations.Tool.Schemas.interchange-review-v2.schema.json"),
        ("review-sources-v1.schema.json", "RunicArtifex.Translations.Tool.Schemas.review-sources-v1.schema.json"),
    ];

    internal static IReadOnlyList<ToolArtifact> Read()
    {
        Assembly assembly = typeof(SchemaResources).Assembly;
        var artifacts = new List<ToolArtifact>(Schemas.Length);
        for (int index = 0; index < Schemas.Length; index++)
        {
            (string fileName, string resourceName) = Schemas[index];
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                throw new InvalidOperationException($"bundled schema resource '{resourceName}' is missing.");
            }

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            artifacts.Add(new ToolArtifact(fileName, buffer.ToArray()));
        }

        return ArtifactFiles.Normalize(artifacts);
    }
}
