using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Json.Schema;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

internal sealed class SchemaTests
{
    [Test, DisplayName("project schema rejects retired RAMF2 selectors")]
    public void ProjectExecutionProfileBoundary()
    {
        JsonSchema schema = JsonSchema.FromFile(ReadSchemaPath("project-v1.schema.json"),
            new BuildOptions { Dialect = Dialect.Draft202012 });
        const string Prefix = "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\"";
        AssertProject(Prefix + "}", true, "canonical project");
        AssertProject(Prefix + ",\"executionProfile\":\"ramf2-execution-v2\"}", false, "retired execution selector");
        AssertProject(Prefix + ",\"sourceLayout\":\"ramf2-v1\"}", false, "retired grouped layout selector");
        AssertProject(Prefix + ",\"sourceLayout\":\"mf2-v1\"}", false, "retired direct layout selector");

        void AssertProject(string json, bool expected, string context)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            EvaluationResults result = schema.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.Equal(expected, result.IsValid, context + ": " + result);
        }
    }

    // The VS Code extension bundles this schema (package-assets.mjs) and rax.json files reference its published copy,
    // so every member the compiler accepts must be in it, for completion and validation (L5-14).
    [Test, DisplayName("project schema declares every rax.json member the compiler accepts")]
    public void ProjectSchemaCoversCompilerMembers()
    {
        using JsonDocument schema = ReadSchema("project-v1.schema.json");
        JsonElement root = schema.RootElement, definitions = root.GetProperty("$defs");
        AssertMembers(root, TranslationCompiler.Mf2ProjectMembers, "rax.json");
        AssertMembers(definitions.GetProperty("code"), TranslationCompiler.CodeMembers, "code");
        AssertMembers(definitions.GetProperty("locale"), TranslationCompiler.LocaleMembers, "locales[]");
        AssertMembers(definitions.GetProperty("runtime"), TranslationCompiler.RuntimeMembers, "runtime");
        AssertMembers(definitions.GetProperty("validation"), ValidationMembers.All, "validation");
        AssertMembers(root.GetProperty("properties").GetProperty("formats"), TranslationCompiler.FormatsMembers, "formats");
        AssertMembers(root.GetProperty("properties").GetProperty("overrides").GetProperty("items"), TranslationCompiler.OverrideMembers, "overrides[]");

        static void AssertMembers(JsonElement schemaObject, string[] accepted, string context)
        {
            string[] declared = schemaObject.GetProperty("properties").EnumerateObject().Select(static property => property.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(string.Join(",", accepted.Order(StringComparer.Ordinal)), string.Join(",", declared),
                context + ": the schema's members differ from those the compiler accepts");
        }
    }

    // The frozen version 1 matrix lists language-script locales such as az-Arab, which the version 1 schema's tag pattern
    // rejected until translations#316; its pattern now matches version 2's, and a tag the pattern never accepted still fails.
    [Test, DisplayName("capability matrix v1 validates against its own schema")]
    public void CapabilityMatrixV1()
    {
        JsonSchema schema = JsonSchema.FromFile(ReadSchemaPath("capabilities-v1.schema.json"), new BuildOptions { Dialect = Dialect.Draft202012 });
        string matrix = File.ReadAllText(RepositoryPaths.Resolve("specs", "translations", "capabilities-v1.json"));
        AssertMatrix(matrix, true, "the generated matrix");
        System.Text.Json.Nodes.JsonObject root = System.Text.Json.Nodes.JsonNode.Parse(matrix)!.AsObject();
        Assert.True(root["locales"]!.AsArray().Any(static locale => (string?)locale!["tag"] == "az-Arab"), "the matrix lists no language-script locale");
        foreach (string tag in new[] { "az-arab", "en-US", "az-Arab-IR", "AZ" })
        {
            System.Text.Json.Nodes.JsonObject badTag = System.Text.Json.Nodes.JsonNode.Parse(matrix)!.AsObject();
            badTag["locales"]![0]!["tag"] = tag;
            AssertMatrix(badTag.ToJsonString(), false, "the locale tag " + tag);
        }

        void AssertMatrix(string json, bool expected, string context)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            EvaluationResults result = schema.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.Equal(expected, result.IsValid, context + ": " + result);
        }
    }

    // Capability matrix version 2 lists implementations as an open set of keys (specs/translations/capabilities.md), so a
    // matrix that adds one, such as rust, still validates; version 1's backends tuple stays closed (R7 T1-9, F17).
    [Test, DisplayName("capability matrix v2 validates with an open set of implementation keys")]
    public void CapabilityMatrixV2()
    {
        JsonSchema schema = JsonSchema.FromFile(ReadSchemaPath("capabilities-v2.schema.json"), new BuildOptions { Dialect = Dialect.Draft202012 });
        string matrix = File.ReadAllText(RepositoryPaths.Resolve("specs", "translations", "capabilities-v2.json"));
        AssertMatrix(matrix, true, "the generated matrix");
        System.Text.Json.Nodes.JsonObject withRust = System.Text.Json.Nodes.JsonNode.Parse(matrix)!.AsObject();
        withRust["implementations"]!["rust"] = System.Text.Json.Nodes.JsonNode.Parse(
            """{"name":"rax-translations (Rust)","status":"preview","dateTimeSource":"ICU4X compiled data","formatterProfile":{"date":{"localized":"semantic"}}}""");
        AssertMatrix(withRust.ToJsonString(), true, "a matrix with a rust implementation");
        System.Text.Json.Nodes.JsonObject badStatus = System.Text.Json.Nodes.JsonNode.Parse(matrix)!.AsObject();
        badStatus["implementations"]!["dotnet"]!["status"] = "beta";
        AssertMatrix(badStatus.ToJsonString(), false, "an unknown status");
        System.Text.Json.Nodes.JsonObject badKey = System.Text.Json.Nodes.JsonNode.Parse(matrix)!.AsObject();
        badKey["implementations"]!["Rust"] = withRust["implementations"]!["rust"]!.DeepClone();
        AssertMatrix(badKey.ToJsonString(), false, "an implementation key outside the pattern");

        void AssertMatrix(string json, bool expected, string context)
        {
            using JsonDocument document = JsonDocument.Parse(json);
            EvaluationResults result = schema.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.Equal(expected, result.IsValid, context + ": " + result);
        }
    }

    [Test, DisplayName("schemas contain only resolvable local references")]
    public void LocalReferencesResolve()
    {
        AssertReferencesResolve(ReadSchemaPath("message-ast-v5.schema.json"));
        AssertReferencesResolve(ReadSchemaPath("web-module-manifest-v3.schema.json"));
        AssertReferencesResolve(ReadSchemaPath("capabilities-v1.schema.json"));
        AssertReferencesResolve(ReadSchemaPath("capabilities-v2.schema.json"));
        AssertReferencesResolve(ReadSchemaPath("project-v1.schema.json"));
    }

    [Test, DisplayName("valid corpus sources are strict JSON")]
    public void ValidCorpusSourcesAreStrictJson()
    {
        string validRoot = RepositoryPaths.Resolve("specs", "translations", "corpus", "valid");
        Assert.True(Directory.Exists(validRoot), "The version 1 valid corpus directory is missing.");

        string[] paths = Directory.GetFiles(validRoot, "*.json", SearchOption.AllDirectories);
        Assert.True(paths.Length != 0, "The version 1 valid corpus is empty.");
        Array.Sort(paths, StringComparer.Ordinal);

        foreach (string path in paths)
        {
            byte[] utf8 = File.ReadAllBytes(path);
            JsonDocumentOptions options = new()
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 64,
            };
            using JsonDocument document = JsonDocument.Parse(utf8, options);
            Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind, path);
            Assert.Equal(1, document.RootElement.GetProperty("schemaVersion").GetInt32(), path);
        }
    }

    [Test, DisplayName("semantic schemas publish closed v5 profile boundaries")]
    public void V3SchemaBoundaries()
    {
        using JsonDocument ast = ReadSchema("message-ast-v5.schema.json");
        using JsonDocument artifact = ReadSchema("locale-artifact-v5.schema.json");
        using JsonDocument manifest = ReadSchema("web-module-manifest-v3.schema.json");
        Assert.Equal(5, ast.RootElement.GetProperty("properties").GetProperty("astVersion").GetProperty("const").GetInt32());
        Assert.Equal("ramf2-execution-v2", ast.RootElement.GetProperty("properties").GetProperty("profile").GetProperty("const").GetString());
        Assert.Equal(5, artifact.RootElement.GetProperty("properties").GetProperty("artifactVersion").GetProperty("const").GetInt32());
        Assert.Equal(4, manifest.RootElement.GetProperty("properties").GetProperty("esmAbiVersion").GetProperty("const").GetInt32());
    }

    [Test, DisplayName("published schema identifiers match their bundled file names")]
    public void CanonicalIdentifiersMatchFiles()
    {
        string directory = RepositoryPaths.Resolve("specs", "translations", "schemas");
        string[] paths = Directory.GetFiles(directory, "*.schema.json", SearchOption.TopDirectoryOnly);
        Array.Sort(paths, StringComparer.Ordinal);
        Assert.True(paths.Length != 0, "No published schemas were found.");
        Assert.Equal(
            "asset-manifest-v1.schema.json,capabilities-v1.schema.json,capabilities-v2.schema.json,external-pack-v5.schema.json,interchange-review-v2.schema.json,locale-artifact-v5.schema.json,message-ast-v5.schema.json,project-v1.schema.json,review-sources-v1.schema.json,translations-serve-v1.schema.json,translations-status-v1.schema.json,translations-support-v1.schema.json,translations-tool-v1.schema.json,web-module-manifest-v3.schema.json",
            string.Join(',', Array.ConvertAll(paths, Path.GetFileName)),
            "The published schema set must match the selected translation contract");
        foreach (string path in paths)
        {
            using JsonDocument schema = ReadSchema(Path.GetFileName(path));
            Assert.Equal(
                "https://runic-artifex.eu/schemas/translations/" + Path.GetFileName(path),
                schema.RootElement.GetProperty("$id").GetString(),
                path);
        }
    }

    private static JsonDocument ReadSchema(string fileName)
    {
        JsonDocumentOptions options = new()
        {
            AllowTrailingCommas = false,
            CommentHandling = JsonCommentHandling.Disallow,
            MaxDepth = 128,
        };
        return JsonDocument.Parse(File.ReadAllBytes(ReadSchemaPath(fileName)), options);
    }

    private static string ReadSchemaPath(string fileName) =>
        RepositoryPaths.Resolve("specs", "translations", "schemas", fileName);

    private static void AssertReferencesResolve(string schemaPath)
    {
        using JsonDocument schema = ReadSchema(Path.GetFileName(schemaPath));
        bool hasDefinitions = schema.RootElement.TryGetProperty("$defs", out JsonElement definitions);
        Visit(schema.RootElement);

        void Visit(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (System.Text.Json.JsonProperty property in element.EnumerateObject())
                {
                    if (property.NameEquals("$ref"))
                    {
                        string reference = property.Value.GetString() ?? string.Empty;
                        const string prefix = "#/$defs/";
                        Assert.True(reference.StartsWith(prefix, StringComparison.Ordinal),
                            $"Only local $defs references are allowed in {schemaPath}: {reference}");
                        Assert.True(hasDefinitions && definitions.TryGetProperty(reference.AsSpan(prefix.Length), out _),
                            $"Unresolved schema reference in {schemaPath}: {reference}");
                    }

                    Visit(property.Value);
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Visit(item);
                }
            }
        }
    }
}
