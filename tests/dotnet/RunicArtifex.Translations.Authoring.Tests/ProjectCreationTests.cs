using System;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using System.Text;
using RunicArtifex.Translations.Authoring;
using TUnit.Core;

namespace RunicArtifex.Translations.Authoring.Tests;

internal sealed class ProjectCreationTests
{
    [Test, DisplayName("German-only project is compiler-valid")]
    public void GermanOnlyIsValid()
    {
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(Request("unused", "de"));
        Assert.True(plan.IsValid, "Generated project did not compile.");
        Assert.Equal(2, plan.Files.Count);
        Assert.Equal("de", plan.Locales[0].Tag);
        Assert.True(Utf8(plan, "de.ramf2").Contains("ProductText", StringComparison.Ordinal), "Starter message is missing.");
    }

    [Test, DisplayName("Three-locale project canonicalizes tags and fallbacks")]
    public void ThreeLocalesAreCanonical()
    {
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
            "unused",
            "product",
            "de-de",
            "Customer.Product",
            "ProductText",
            [new("en-us"), new("zh-hans-cn", "EN-us")]));

        Assert.True(plan.IsValid, "Generated project did not compile.");
        Assert.Equal("de-DE|en-US:de-DE|zh-Hans-CN:en-US", string.Join('|', plan.Locales.Select(LocaleText)));
        Assert.Equal(
            "de-DE.ramf2|en-US.ramf2|rax.json|zh-Hans-CN.ramf2",
            string.Join('|', plan.Files.Select(file => file.RelativePath)));
    }

    [Test, DisplayName("Equivalent project requests render byte-identically")]
    public void RenderingIsDeterministic()
    {
        TranslationProjectPlan first = TranslationProjectScaffolder.Render(Request("first", "en"));
        TranslationProjectPlan second = TranslationProjectScaffolder.Render(Request("second", "EN"));
        Assert.Equal(first.Files.Count, second.Files.Count);
        for (int index = 0; index < first.Files.Count; index++)
        {
            Assert.Equal(first.Files[index].RelativePath, second.Files[index].RelativePath);
            Assert.True(
                first.Files[index].GetUtf8Bytes().AsSpan().SequenceEqual(second.Files[index].GetUtf8Bytes()),
                $"Rendered bytes differ for {first.Files[index].RelativePath}.");
        }
    }

    [Test, DisplayName("Unknown and cyclic fallbacks are rejected")]
    public void InvalidFallbacksAreRejected()
    {
        Assert.Throws<TranslationAuthoringException>(
            () => TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
                "unused", "product", "de", "Customer.Product", "ProductText", [new("fr", "es")])),
            "is not declared");
        Assert.Throws<TranslationAuthoringException>(
            () => TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
                "unused", "product", "de", "Customer.Product", "ProductText", [new("en", "fr"), new("fr", "en")])),
            "Fallback cycle");
    }

    [Test, DisplayName("Cancelled creation commits nothing")]
    public async Task CancelledCreationCommitsNothing()
    {
        using TemporaryDirectory temporary = new();
        string target = Path.Combine(temporary.Path, "Resources");
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(Request(target, "en"));
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        bool cancelled = false;
        try { await TranslationProjectWriter.CreateAsync(plan, cancellation.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Assert.True(cancelled, "A cancelled creation did not throw OperationCanceledException.");
        Assert.True(!Directory.Exists(target) && Directory.GetFileSystemEntries(temporary.Path).Length == 0,
            "A cancelled creation left files behind.");
    }

    [Test, DisplayName("Creation commits the complete rendered project")]
    public async Task CreationCommitsCompleteProject()
    {
        using TemporaryDirectory temporary = new();
        string target = Path.Combine(temporary.Path, "Resources");
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(Request(target, "en"));
        string result = await TranslationProjectWriter.CreateAsync(plan);
        Assert.Equal(Path.GetFullPath(target), result);
        Assert.Equal(
            string.Join('|', plan.Files.Select(file => file.RelativePath)),
            string.Join('|', Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(target, file).Replace('\\', '/')).Order(StringComparer.Ordinal)));
        for (int index = 0; index < plan.Files.Count; index++)
        {
            Assert.True(
                plan.Files[index].GetUtf8Bytes().AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(target, plan.Files[index].RelativePath))),
                $"Committed bytes differ for {plan.Files[index].RelativePath}.");
        }
    }

    [Test, DisplayName("Conflicting target remains unchanged")]
    public void ConflictDoesNotWrite()
    {
        using TemporaryDirectory temporary = new();
        string target = Path.Combine(temporary.Path, "Resources");
        Directory.CreateDirectory(target);
        string sentinel = Path.Combine(target, "customer.txt");
        File.WriteAllText(sentinel, "keep", new UTF8Encoding(false));
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(Request(target, "en"));
        Assert.Throws<TranslationAuthoringException>(() => TranslationProjectWriter.Create(plan), "already exists");
        Assert.Equal("keep", File.ReadAllText(sentinel, Encoding.UTF8));
        Assert.Equal("customer.txt", string.Join('|', Directory.EnumerateFiles(target).Select(Path.GetFileName)));
    }

    [Test, DisplayName("Creation permits a real parent beneath an ancestor alias")]
    public void AncestorAliasIsAllowed()
    {
        using TemporaryDirectory temporary = new();
        string real = Path.Combine(temporary.Path, "real");
        string alias = Path.Combine(temporary.Path, "alias");
        Directory.CreateDirectory(Path.Combine(real, "projects"));
        if (!TryCreateDirectoryLink(alias, real)) return;

        string target = Path.Combine(alias, "projects", "Resources");
        string result = TranslationProjectWriter.Create(TranslationProjectScaffolder.Render(Request(target, "en")));
        Assert.Equal(Path.GetFullPath(target), result);
        Assert.True(File.Exists(Path.Combine(real, "projects", "Resources", "en.ramf2")), "Project was not created beneath the resolved ancestor.");
    }

    [Test, DisplayName("Creation rejects a linked target parent")]
    public void LinkedParentIsRejected()
    {
        using TemporaryDirectory temporary = new();
        string real = Path.Combine(temporary.Path, "real");
        string alias = Path.Combine(temporary.Path, "alias");
        Directory.CreateDirectory(real);
        if (!TryCreateDirectoryLink(alias, real)) return;

        string target = Path.Combine(alias, "Resources");
        Assert.Throws<TranslationAuthoringException>(
            () => TranslationProjectWriter.Create(TranslationProjectScaffolder.Render(Request(target, "en"))),
            "symbolic link or reparse point");
        Assert.False(Directory.Exists(Path.Combine(real, "Resources")), "Rejected creation wrote through the linked parent.");
    }

    [Test, DisplayName("Project without starter messages remains compiler-valid")]
    public void NoStarterIsValid()
    {
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
            "unused",
            "product",
            "de",
            "Customer.Product",
            "ProductText",
            includeStarterMessage: false));
        Assert.True(plan.IsValid, "Empty RAMF2 project did not compile.");
        Assert.Equal("de.ramf2|rax.json", string.Join('|', plan.Files.Select(file => file.RelativePath)));
    }

    [Test, DisplayName("Project config carries its editor schema declaration")]
    public void ProjectConfigDeclaresSchema()
    {
        TranslationProjectPlan plan = TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
            "unused",
            "product",
            "en",
            "Customer.Product",
            "ProductText"));
        string config = Utf8(plan, "rax.json");
        Assert.True(config.Contains("project-v1.schema.json", StringComparison.Ordinal), "Project schema declaration is missing.");
        Assert.True(!config.Contains("sourceLayout", StringComparison.Ordinal), "New projects must not retain a source-layout selector.");
    }

    [Test, DisplayName("Explicit RAMF2 project is compiler-valid")]
    public void Ramf2ProjectIsValid()
    {
        TranslationProjectPlan plan = TranslationProjectPlanBuilder.Build();
        Assert.True(plan.IsValid, "Generated RAMF2 project did not compile.");
        Assert.Equal("en.ramf2|rax.json", string.Join('|', plan.Files.Select(file => file.RelativePath)));
        Assert.True(!Utf8(plan, "rax.json").Contains("sourceLayout", StringComparison.Ordinal), "RAMF2 projects must not retain a source-layout selector.");
        Assert.True(Utf8(plan, "en.ramf2").Contains("application_title = ProductText", StringComparison.Ordinal), "RAMF2 starter resource is missing.");
    }

    private sealed class TranslationProjectPlanBuilder
    {
        public static TranslationProjectPlan Build() => TranslationProjectScaffolder.Render(new TranslationProjectCreationRequest(
            "unused", "product", "en", "Customer.Product", "ProductText",
            additionalLocales: null, includeStarterMessage: true));
    }

    private static TranslationProjectCreationRequest Request(string directory, string locale) => new(
        directory,
        "product",
        locale,
        "Customer.Product",
        "ProductText");

    private static string Utf8(TranslationProjectPlan plan, string name) => Encoding.UTF8.GetString(
        plan.Files.Single(file => file.RelativePath == name).GetUtf8Bytes());

    private static string LocaleText(TranslationProjectLocale locale) =>
        locale.Fallback is null ? locale.Tag : $"{locale.Tag}:{locale.Fallback}";

    private static bool TryCreateDirectoryLink(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"rax-authoring-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
