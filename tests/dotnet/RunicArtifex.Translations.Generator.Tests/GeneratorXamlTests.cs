using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using TUnit.Core;

namespace RunicArtifex.Translations.Generator.Tests;

internal sealed class GeneratorXamlTests
{
    private const string Project = """
        { "schemaVersion": 1, "catalog": "app", "code": { "namespace": "Example", "className": "AppText" }, "baseLocale": "en" }
        """;
    private const string English = """
        application {
          title = App
        }
        greeting = Hello {$name}
        pair = {$first} and {$second}
        heading = Editing {$name} ({$email})
        badge = {$user-name}
        help = Read {#link ref=guide}this{/link}.
        notice =
          {#p}Document{/p}
        """;

    [Test, DisplayName("XAML skips mc:Ignorable design-time content and mc:AlternateContent")]
    public void DesignTimeContent()
    {
        const string Compatibility = """xmlns:d="http://schemas.microsoft.com/expression/blend/2008" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d" """;
        Assert.Equal(0, Run("<StackPanel " + Compatibility + """
            d:Tag="{rt:Message typo}" d:DataContext="{d:DesignInstance other:Model}">
              <TextBlock d:Text="{rt:Message typo}" Text="{rt:Message application_title}"/>
              <d:Designer><TextBlock Text="{rt:Message typo}"/><rt:Message Key="typo"/></d:Designer>
              <rt:Message Key="greeting" Arg0="{Binding Name}"><d:Note>design</d:Note></rt:Message>
              <mc:AlternateContent>
                <mc:Choice Requires="d"><TextBlock Text="{rt:Message typo}"/></mc:Choice>
                <mc:Fallback><TextBlock Text="{rt:Message typo}"/></mc:Fallback>
              </mc:AlternateContent>
            </StackPanel>
            """, catalog: null, defaultCatalog: "app").Length, "design-time content");
        Assert.Equal("RAXTR0081", Run("<StackPanel " + Compatibility + """
            d:Tag="{rt:Message outside, Source={StaticResource External}}"><TextBlock Text="{rt:Message typo}"/></StackPanel>
            """, catalog: null, defaultCatalog: "app").Single().Id, "a design-time source does not disable default-catalog checks");
        Assert.Equal("RAXTR0081", Run("""
            <TextBlock xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="rt" Text="{rt:Message typo}"/>
            """).Single().Id, "the Runic namespace is understood and stays checked");
        Assert.Equal("RAXTR0081", Run("""<TextBlock xmlns:o="urn:other" o:Tag="{rt:Message typo}"/>""").Single().Id, "non-ignorable attached namespaces stay checked");
    }

    [Test, DisplayName("XAML checks keys against the catalogs of referenced projects without generating them")]
    public void ReferencedCatalogs()
    {
        const string CoreProject = "C:/core/translations/rax.json", SharedProject = "C:/shared/translations/rax.json";
        const string Shared = """
            { "schemaVersion": 1, "catalog": "shared", "code": { "namespace": "Shared", "className": "SharedText" }, "baseLocale": "en" }
            """;
        TestInput[] referenced =
        [
            new(CoreProject, "XamlCatalogProject", Project), new("C:/core/translations/en.ramf2", "XamlCatalogSource", English, Owner: CoreProject),
            new(SharedProject, "XamlCatalogProject", Shared), new("C:/shared/translations/en.ramf2", "XamlCatalogSource", "ok = OK\n", Owner: SharedProject),
        ];
        GeneratorRun Check(string content, string? catalog = null, params TestInput[] extra) => GeneratorTestHost.Run([.. referenced, .. extra,
            new TestInput("C:/repo/Views/Main.xaml", "Xaml", """
                <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:rt="clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf">
                """ + content + "</Window>", catalog, DefaultCatalog: "app")]);

        GeneratorRun valid = Check("<TextBlock Text=\"{rt:Message application_title}\"/><TextBlock Text=\"{rt:Message greeting, Arg0={Binding Name}}\"/>");
        Assert.Equal(0, valid.SingleResult.Diagnostics.Length, string.Join("\n", valid.SingleResult.Diagnostics));
        Assert.Equal(0, valid.SingleResult.GeneratedSources.Length, "referenced catalogs generate no code");
        Diagnostic typo = Check("<TextBlock Text=\"{rt:Message applicaton_title}\"/>").SingleResult.Diagnostics.Single();
        Assert.Equal("RAXTR0081", typo.Id, typo.ToString());
        Assert.True(typo.GetMessage(CultureInfo.InvariantCulture).Contains("Did you mean 'application_title'", StringComparison.Ordinal), typo.ToString());
        Assert.Equal("RAXTR0082", Check("<TextBlock Text=\"{rt:Message greeting}\"/>").SingleResult.Diagnostics.Single().Id, "inputs");
        Assert.Equal(0, Check("<TextBlock Text=\"{rt:Message ok}\"/>", catalog: "shared").SingleResult.Diagnostics.Length, "per-file referenced catalog");
        Diagnostic unknown = Check("<TextBlock Text=\"{rt:Message ok}\"/>", catalog: "other").SingleResult.Diagnostics.Single();
        Assert.Equal("RAXTR0080", unknown.Id, unknown.ToString());
        Assert.True(unknown.GetMessage(CultureInfo.InvariantCulture).Contains("('app', 'shared')", StringComparison.Ordinal), unknown.ToString());

        // The local catalog wins over a referenced one with the same ID; it alone is generated.
        GeneratorRun local = Check("<TextBlock Text=\"{rt:Message ok}\"/>", null,
            new TestInput("C:/repo/translations/rax.json", "Project", Project), new TestInput("C:/repo/translations/en.ramf2", "Ramf2", "ok = Local\n"));
        Assert.Equal(5, local.SingleResult.GeneratedSources.Length, "local catalog generated");
        Assert.Equal(0, local.SingleResult.Diagnostics.Length, string.Join("\n", local.SingleResult.Diagnostics));
        Assert.Equal("RAXTR0081", Check("<TextBlock Text=\"{rt:Message greeting, Arg0={Binding Name}}\"/>", null,
            new TestInput("C:/repo/translations/rax.json", "Project", Project), new TestInput("C:/repo/translations/en.ramf2", "Ramf2", "ok = Local\n")).SingleResult.Diagnostics.Single().Id, "local catalog wins");

        // A referenced catalog that does not link is left to its own build: nothing is reported here.
        GeneratorRun broken = GeneratorTestHost.Run(new TestInput(CoreProject, "XamlCatalogProject", Project),
            new TestInput("C:/core/translations/en.ramf2", "XamlCatalogSource", "broken = {$\n", Owner: CoreProject),
            new TestInput("C:/repo/Views/Main.xaml", "Xaml", "<TextBlock xmlns:rt=\"clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf\" Text=\"{rt:Message typo}\"/>", DefaultCatalog: "app"));
        Assert.Equal(0, broken.SingleResult.Diagnostics.Length, string.Join("\n", broken.SingleResult.Diagnostics));
    }

    [Test, DisplayName("XAML is not checked without the readable surface; only RAXTR0068 is reported")]
    public void WithoutReadableSurface()
    {
        GeneratorRun run = GeneratorTestHost.Run(RuntimeReferenceMode.Ramf2V3, new TestInput("C:/repo/translations/rax.json", "Project", Project),
            new TestInput("C:/repo/translations/en.ramf2", "Ramf2", English),
            new TestInput("C:/repo/Views/Main.xaml", "Xaml", """
                <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:rt="clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf">
                  <TextBlock Text="{rt:Message application_title}"/><TextBlock Text="{rt:Message greeting, Arg0={Binding Name}}"/>
                </Window>
                """, "app"));
        Diagnostic diagnostic = run.SingleResult.Diagnostics.Single();
        Assert.Equal("RAXTR0068", diagnostic.Id, diagnostic.ToString());
    }

    private static Diagnostic[] Run(string content, string? catalog = "app", string? defaultCatalog = null, bool raw = false)
    {
        string xaml = raw ? content : """
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:rt="clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf"
                    xmlns:other="clr-namespace:Example">
            """ + "\n" + content + "\n</Window>";
        GeneratorRun run = GeneratorTestHost.Run(new TestInput("C:/repo/translations/rax.json", "Project", Project),
            new TestInput("C:/repo/translations/en.ramf2", "Ramf2", English), new TestInput("C:/repo/Views/Main.xaml", "Xaml", xaml, catalog, defaultCatalog));
        Assert.Equal(5, run.SingleResult.GeneratedSources.Length, string.Join("\n", run.SingleResult.Diagnostics));
        return run.SingleResult.Diagnostics.Where(static diagnostic => diagnostic.Id.StartsWith("RAXTR008", StringComparison.Ordinal)).ToArray();
    }

    [Test, DisplayName("XAML accepts positional/named bindings, aliases, namespace scopes and nested markup")]
    public void ValidDeclarations()
    {
        Diagnostic[] diagnostics = Run("""
            <TextBlock Text="{rt:Message application_title}"/>
            <TextBlock Text="{rt:Message application_title, Arg0={x:Null}}"/>
            <rt:Message Key="application_title"><rt:Message.Arg0><x:Null/></rt:Message.Arg0></rt:Message>
            <TextBlock Text="{rt:MessageExtension Key='greeting', Arg0={Binding Name, FallbackValue='Doe, Ada'}}"/>
            <TextBlock Text="{rt:Message greeting, Arg0={Binding Two, ConverterParameter={other:Extension A,B}}}"/>
            <TextBlock rt:TranslationProperties.RichMessage="help"/>
            <TextBlock Text="{Binding Name, ConverterParameter={rt:Message greeting, Arg0={Binding Name}}}"/>
            <TextBlock><TextBlock.Text><rt:Message Key="pair">
              <rt:MessageInput Name="second" Value="{Binding Two}"/>
              <rt:MessageInput Name="first"><rt:MessageInput.Value><Binding Path="One"/></rt:MessageInput.Value></rt:MessageInput>
            </rt:Message></TextBlock.Text></TextBlock>
            <TextBlock><TextBlock.Text><rt:Message Key="badge"><rt:Message.Inputs><rt:MessageInput Name="r_757365722d6e616d65" Value="{Binding Name}"/></rt:Message.Inputs></rt:Message></TextBlock.Text></TextBlock>
            <TextBlock xmlns:t="clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf" Text="{t:Message application_title}"/>
            <TextBlock xmlns:u="https://runic-artifex.eu/xaml/translations" Text="{u:Message application_title}"/>
            <rt:Message><rt:Message.Key><x:String>greeting</x:String></rt:Message.Key><rt:Message.Arg0><Binding Path="Name"/></rt:Message.Arg0></rt:Message>
            <rt:MessageExtension Key="greeting"><rt:Message.Arg0><Binding Path="Name"/></rt:Message.Arg0></rt:MessageExtension>
            """);
        Assert.Equal(0, diagnostics.Length, string.Join("\n", diagnostics.Select(static diagnostic => diagnostic.ToString())));
    }

    [Test, DisplayName("XAML reports unknown readable keys and exact source locations")]
    public void UnknownKeys()
    {
        Diagnostic diagnostic = Run("<TextBlock Text=\"{rt:Message applicaton_title}\"/>").Single();
        Assert.Equal("RAXTR0081", diagnostic.Id, diagnostic.ToString());
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity, "severity");
        Assert.Equal("Views/Main.xaml", diagnostic.Location.GetLineSpan().Path, "path");
        Assert.Equal(4, diagnostic.Location.GetLineSpan().StartLinePosition.Line, "line");
        Assert.Equal(11, diagnostic.Location.GetLineSpan().StartLinePosition.Character, "attribute column");
        Assert.Equal("RAXTR0081", Run("<TextBlock Text=\"{rt:Message application.title}\"/>").Single().Id, "flattened name");
    }

    [Test, DisplayName("XAML checks named input identifiers, arity, duplicates, gaps and mixed forms")]
    public void InvalidInputs()
    {
        foreach (string content in new[]
        {
            "<TextBlock Text=\"{rt:Message greeting}\"/>",
            "<TextBlock Text=\"{rt:Message greeting, Arg1={Binding Name}}\"/>",
            "<TextBlock Text=\"{rt:Message greeting, Arg0={Binding Name}, Arg1={Binding Other}}\"/>",
            "<rt:Message Key=\"greeting\"><rt:MessageInput Name=\"typo\" Value=\"{Binding Name}\"/></rt:Message>",
            "<rt:Message Key=\"greeting\" Arg0=\"{Binding Name}\"><rt:MessageInput Name=\"name\" Value=\"{Binding Name}\"/></rt:Message>",
            "<rt:Message Key=\"pair\"><rt:MessageInput Name=\"first\" Value=\"{Binding One}\"/><rt:MessageInput Name=\"first\" Value=\"{Binding Two}\"/></rt:Message>",
            "<rt:Message Key=\"greeting\"><rt:MessageInput Name=\"name\"/></rt:Message>",
            "<rt:Message Key=\"greeting\"><rt:MessageInput Name=\"name\" Value=\"{x:Null}\"/></rt:Message>",
            "<rt:Message Key=\"badge\"><rt:MessageInput Name=\"user-name\" Value=\"{Binding Name}\"/></rt:Message>"
        }) Assert.Equal("RAXTR0082", Run(content).Single().Id, content);
        Assert.Equal("RAXTR0082", Run("<TextBlock Text=\"{rt:Message external, Arg2={Binding Name}}\"/>", catalog: null).Single().Id, "provable gap without catalog");
    }

    // An explicit source hides the default-catalog check of its scope and says so once, as information.
    private static void AssertSkipped(Diagnostic[] diagnostics, string message)
    {
        Assert.Equal(1, diagnostics.Length, message + ": " + string.Join("\n", diagnostics.AsEnumerable()));
        Diagnostic diagnostic = diagnostics[0];
        Assert.Equal("RAXTR0085", diagnostic.Id, message + ": " + diagnostic);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity, message);
    }

    [Test, DisplayName("XAML warns when several inputs bind by position and names the positional order")]
    public void PositionalInputs()
    {
        // heading = Editing {$name} ({$email}): the generated parameters are (email, name).
        Diagnostic swapped = Run("<TextBlock Text=\"{rt:Message heading, Arg0={Binding Name}, Arg1={Binding Email}}\"/>").Single();
        Assert.Equal("RAXTR0084", swapped.Id, swapped.ToString());
        Assert.Equal(DiagnosticSeverity.Warning, swapped.Severity, "positional severity");
        Assert.True(swapped.GetMessage(CultureInfo.InvariantCulture).Contains("Arg0=email, Arg1=name", StringComparison.Ordinal), swapped.GetMessage(CultureInfo.InvariantCulture));
        Assert.True(swapped.GetMessage(CultureInfo.InvariantCulture).Contains("MessageInput", StringComparison.Ordinal), swapped.GetMessage(CultureInfo.InvariantCulture));
        Assert.Equal("RAXTR0084", Run("<rt:Message Key=\"pair\" Arg0=\"{Binding One}\" Arg1=\"{Binding Two}\"/>").Single().Id, "object form");
        Assert.Equal(0, Run("""
            <TextBlock><TextBlock.Text><rt:Message Key="heading">
              <rt:MessageInput Name="name" Value="{Binding Name}"/>
              <rt:MessageInput Name="email" Value="{Binding Email}"/>
            </rt:Message></TextBlock.Text></TextBlock>
            <TextBlock Text="{rt:Message greeting, Arg0={Binding Name}}"/>
            """).Length, "named form and a single positional input");
        Assert.Equal(0, Run("<TextBlock Text=\"{rt:Message pair, Arg0={Binding One}, Arg1={Binding Two}}\"/>", catalog: null).Length, "order unknown without a catalog");
    }

    [Test, DisplayName("XAML input diagnostics name the problem and the expected inputs")]
    public void InputMessages()
    {
        (string Content, string Expected)[] cases =
        [
            ("<TextBlock Text=\"{rt:Message greeting}\"/>", "Message 'greeting' takes 1 input: Arg0=name, but no Arg is set."),
            ("<TextBlock Text=\"{rt:Message application_title, Arg0={Binding Name}}\"/>", "Message 'application_title' takes no inputs, but Arg0 is set."),
            ("<TextBlock Text=\"{rt:Message heading, Arg0={Binding Name}}\"/>", "Message 'heading' takes 2 inputs: Arg0=email, Arg1=name, but Arg0 is set."),
            ("<TextBlock Text=\"{rt:Message greeting, Arg0={Binding Name}, Arg1={Binding Other}}\"/>", "takes 1 input: Arg0=name, but Arg0..Arg1 are set."),
            ("<rt:Message Key=\"greeting\"><rt:MessageInput Name=\"nmae\" Value=\"{Binding Name}\"/></rt:Message>", "Message 'greeting' has no input 'nmae' and is missing 'name'; it takes 1 input: name."),
            ("<rt:Message Key=\"pair\"><rt:MessageInput Name=\"first\" Value=\"{Binding One}\"/></rt:Message>", "Message 'pair' is missing 'second'; it takes 2 inputs: first, second."),
            ("<rt:Message Key=\"badge\"><rt:MessageInput Name=\"user-name\" Value=\"{Binding Name}\"/></rt:Message>", "has no input 'user-name' (use its readable name 'r_757365722d6e616d65')"),
            ("<TextBlock Text=\"{rt:Message pair, Arg1={Binding Two}}\"/>", "Positional inputs must start at Arg0 without gaps; Arg0 is not set."),
            ("<rt:Message Key=\"greeting\" Arg0=\"{Binding Name}\"><rt:MessageInput Name=\"name\" Value=\"{Binding Name}\"/></rt:Message>", "sets both Arg0..Arg3 and MessageInput entries"),
            ("<rt:Message Key=\"pair\"><rt:MessageInput Name=\"first\" Value=\"{Binding One}\"/><rt:MessageInput Name=\"first\" Value=\"{Binding Two}\"/></rt:Message>", "MessageInput 'first' is set more than once."),
        ];
        foreach ((string content, string expected) in cases)
        {
            Diagnostic diagnostic = Run(content).Single();
            Assert.Equal("RAXTR0082", diagnostic.Id, content);
            Assert.True(diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains(expected, StringComparison.Ordinal), content + ": " + diagnostic.GetMessage(CultureInfo.InvariantCulture));
            Assert.True(!diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains(": .", StringComparison.Ordinal), diagnostic.GetMessage(CultureInfo.InvariantCulture));
        }
    }

    [Test, DisplayName("XAML suggests the closest readable key for an unknown key")]
    public void KeySuggestions()
    {
        foreach ((string key, string suggestion) in new[] { ("applicaton_title", "application_title"), ("application.title", "application_title"),
            ("Application_Title", "application_title"), ("greting", "greeting"), ("pairs", "pair") })
        {
            Diagnostic diagnostic = Run("<TextBlock Text=\"{rt:Message " + key + "}\"/>").Single();
            Assert.Equal("RAXTR0081", diagnostic.Id, key);
            Assert.True(diagnostic.GetMessage(CultureInfo.InvariantCulture).Contains("Did you mean '" + suggestion + "'?", StringComparison.Ordinal), diagnostic.GetMessage(CultureInfo.InvariantCulture));
        }
        Diagnostic unrelated = Run("<TextBlock Text=\"{rt:Message checkout_summary}\"/>").Single();
        Assert.True(!unrelated.GetMessage(CultureInfo.InvariantCulture).Contains("Did you mean", StringComparison.Ordinal), unrelated.GetMessage(CultureInfo.InvariantCulture));
        Assert.True(unrelated.GetMessage(CultureInfo.InvariantCulture).Contains("flattened readable name", StringComparison.Ordinal), unrelated.GetMessage(CultureInfo.InvariantCulture));
    }

    [Test, DisplayName("XAML narrows explicit sources to their scope and reports what is not checked")]
    public void SourceNarrowing()
    {
        // The WPF trial's case: one Message with its own Source no longer hides a typo elsewhere in the file.
        Diagnostic[] own = Run("""
            <TextBlock Text="{rt:Message outside, Source={x:Static other:Catalogs.External}}"/>
            <TextBlock Text="{rt:Message typo}"/>
            """, catalog: null, defaultCatalog: "app");
        Assert.Equal("RAXTR0081", own.Single(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Id, string.Join("\n", own.AsEnumerable()));
        Diagnostic info = own.Single(static diagnostic => diagnostic.Id == "RAXTR0085");
        Assert.Equal(4, info.Location.GetLineSpan().StartLinePosition.Line, "info at the source's line");
        Assert.True(info.GetMessage(CultureInfo.InvariantCulture).Contains("Message 'outside' sets its own Source", StringComparison.Ordinal) &&
            info.GetMessage(CultureInfo.InvariantCulture).Contains("Catalog=\"app\"", StringComparison.Ordinal), info.GetMessage(CultureInfo.InvariantCulture));

        // An attached source covers its element's content and the file's reusable content, nothing else.
        Diagnostic[] attached = Run("""
            <Window.Resources><DataTemplate x:Key="Row"><TextBlock Text="{rt:Message template_key}"/></DataTemplate></Window.Resources>
            <StackPanel>
              <StackPanel rt:TranslationProperties.Source="{StaticResource External}"><TextBlock Text="{rt:Message outside}"/><TextBlock Text="{rt:Message other_outside}"/></StackPanel>
              <TextBlock Text="{rt:Message typo}"/>
            </StackPanel>
            """, catalog: null, defaultCatalog: "app");
        Assert.Equal(2, attached.Length, string.Join("\n", attached.AsEnumerable()));
        Assert.True(attached.Single(static diagnostic => diagnostic.Id == "RAXTR0081").GetMessage(CultureInfo.InvariantCulture).StartsWith("'typo'", StringComparison.Ordinal), "sibling typo is checked");
        Diagnostic scoped = attached.Single(static diagnostic => diagnostic.Id == "RAXTR0085");
        Assert.Equal(6, scoped.Location.GetLineSpan().StartLinePosition.Line, "one info at the attached source");
        Assert.True(scoped.GetMessage(CultureInfo.InvariantCulture).Contains("this element's content and in this file's templates", StringComparison.Ordinal) &&
            scoped.GetMessage(CultureInfo.InvariantCulture).Contains("'template_key' at line 5", StringComparison.Ordinal), scoped.GetMessage(CultureInfo.InvariantCulture));

        Diagnostic[] property = Run("""
            <StackPanel><rt:TranslationProperties.Source><StaticResource ResourceKey="External"/></rt:TranslationProperties.Source><TextBlock Text="{rt:Message outside}"/></StackPanel>
            <TextBlock Text="{rt:Message typo}"/>
            """, catalog: null, defaultCatalog: "app");
        Assert.Equal("RAXTR0081,RAXTR0085", string.Join(",", property.Select(static diagnostic => diagnostic.Id).Order(StringComparer.Ordinal)), "property element source");

        // A style setter can apply anywhere, so the whole file stays unchecked and says why.
        Diagnostic setter = Run("""
            <Window.Resources><Style TargetType="StackPanel"><Setter Property="rt:TranslationProperties.Source" Value="{StaticResource External}"/></Style></Window.Resources>
            <TextBlock Text="{rt:Message typo}"/>
            """, catalog: null, defaultCatalog: "app").Single();
        Assert.Equal("RAXTR0085", setter.Id, setter.ToString());
        Assert.True(setter.GetMessage(CultureInfo.InvariantCulture).Contains("whole file", StringComparison.Ordinal) && setter.GetMessage(CultureInfo.InvariantCulture).Contains("'typo' at line 6", StringComparison.Ordinal), setter.GetMessage(CultureInfo.InvariantCulture));

        Assert.Equal(0, Run("<TextBlock Text=\"{rt:Message outside, Source={StaticResource External}}\"/>", catalog: null).Length, "no default catalog, nothing to report");
        Assert.Equal(0, Run("<TextBlock Text=\"{rt:Message application_title, Source={StaticResource App}}\"/>", catalog: "app").Length, "file assertion checks explicit sources");
    }

    [Test, DisplayName("XAML checks a message's Catalog and a {rt:CatalogSource} scope against the named catalog")]
    public void NamedCatalogs()
    {
        const string SharedProject = "C:/shared/translations/rax.json";
        const string Shared = """
            { "schemaVersion": 1, "catalog": "shared", "code": { "namespace": "Shared", "className": "SharedText" }, "baseLocale": "en" }
            """;
        Diagnostic[] Check(string content, string? catalog = null)
        {
            GeneratorRun run = GeneratorTestHost.Run(
                new TestInput("C:/repo/translations/rax.json", "Project", Project), new TestInput("C:/repo/translations/en.ramf2", "Ramf2", English),
                new TestInput(SharedProject, "XamlCatalogProject", Shared), new TestInput("C:/shared/translations/en.ramf2", "XamlCatalogSource", "ok = OK\nrows = {$count :integer} rows\n", Owner: SharedProject),
                new TestInput("C:/repo/Themes/Generic.xaml", "Xaml", """
                    <ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                        xmlns:rt="https://runic-artifex.eu/xaml/translations">
                    """ + "\n" + content + "\n</ResourceDictionary>", catalog, DefaultCatalog: "app"));
            return run.SingleResult.Diagnostics.Where(static diagnostic => diagnostic.Id.StartsWith("RAXTR008", StringComparison.Ordinal)).ToArray();
        }
        string Ids(Diagnostic[] diagnostics) => string.Join(",", diagnostics.Select(static diagnostic => diagnostic.Id).Order(StringComparer.Ordinal));

        // Catalog= checks against the named catalog, including the file's own or a referenced one, whatever the default.
        Assert.Equal("", Ids(Check("""<ControlTemplate x:Key="T"><TextBlock Text="{rt:Message ok, Catalog=shared}"/></ControlTemplate>""")), "referenced");
        Assert.Equal("", Ids(Check("""<ControlTemplate x:Key="T"><TextBlock Text="{rt:Message application_title, Catalog=app}"/></ControlTemplate>""", catalog: "shared")), "own over the file assertion");
        Diagnostic typo = Check("""<ControlTemplate x:Key="T"><TextBlock Text="{rt:Message okk, Catalog=shared}"/></ControlTemplate>""").Single();
        Assert.True(typo.Id == "RAXTR0081" && typo.GetMessage(CultureInfo.InvariantCulture).Contains("catalog 'shared'", StringComparison.Ordinal), typo.ToString());
        Assert.Equal("RAXTR0082", Ids(Check("""<TextBlock x:Key="T" Text="{rt:Message rows, Catalog=shared}"/>""")), "inputs of the named catalog");
        Assert.Equal("", Ids(Check("""<rt:Message x:Key="M" Key="rows" Catalog="shared"><rt:MessageInput Name="count" Value="{Binding Rows}"/></rt:Message>""")), "long form");
        // An unknown catalog is not checked and says so once.
        Diagnostic[] external = Check("""<TextBlock x:Key="A" Text="{rt:Message anything, Catalog=acme-grid}"/><TextBlock x:Key="B" Text="{rt:Message other, Catalog=acme-grid}"/>""");
        Assert.True(external.Length == 1 && external[0].Id == "RAXTR0085" && external[0].Severity == DiagnosticSeverity.Info &&
            external[0].GetMessage(CultureInfo.InvariantCulture).Contains("Catalog 'acme-grid' (first: 'anything')", StringComparison.Ordinal), string.Join("\n", external.AsEnumerable()));
        Assert.Equal("RAXTR0080", Ids(Check("""<TextBlock x:Key="T" Text="{rt:Message ok, Catalog=shared, Source={x:Static x:Null}}"/>""")), "Source and Catalog");
        Assert.Equal("", Ids(Check("""<TextBlock x:Key="T" Text="{rt:Message whatever, Catalog={Binding Id}}"/>""")), "a bound catalog is a run-time value");

        // {rt:CatalogSource id} on a template root checks its content against that catalog, rich messages included.
        Assert.Equal("", Ids(Check("""
            <ControlTemplate x:Key="T"><StackPanel rt:TranslationProperties.Source="{rt:CatalogSource shared}">
              <TextBlock Text="{rt:Message ok}"/><TextBlock Text="{rt:Message rows, Arg0={Binding Rows}}"/>
            </StackPanel></ControlTemplate>
            """)), "scope");
        Assert.Equal("RAXTR0081", Ids(Check("""<StackPanel x:Key="P" rt:TranslationProperties.Source="{rt:CatalogSource Catalog=shared}"><TextBlock Text="{rt:Message application_title}"/></StackPanel>""")),
            "a key of another catalog in the scope");
        Assert.Equal("RAXTR0083", Ids(Check("""<StackPanel x:Key="P" rt:TranslationProperties.Source="{rt:CatalogSource app}"><TextBlock rt:TranslationProperties.RichMessage="application_title"/></StackPanel>""")),
            "rich kind in the scope");
        Assert.Equal("", Ids(Check("""<StackPanel x:Key="P"><rt:TranslationProperties.Source><rt:CatalogSource Catalog="shared"/></rt:TranslationProperties.Source><TextBlock Text="{rt:Message ok}"/></StackPanel>""")),
            "property element form");
        Assert.Equal("RAXTR0085", Ids(Check("""<StackPanel x:Key="P" rt:TranslationProperties.Source="{rt:CatalogSource acme-grid}"><TextBlock Text="{rt:Message anything}"/></StackPanel>""")),
            "an unknown catalog scope");
        // A message's own Catalog wins over the scope.
        Assert.Equal("", Ids(Check("""<StackPanel x:Key="P" rt:TranslationProperties.Source="{rt:CatalogSource shared}"><TextBlock Text="{rt:Message application_title, Catalog=app}"/></StackPanel>""")),
            "Catalog over scope");
    }

    [Test, DisplayName("XAML checks plain, inline rich and document content kinds")]
    public void MessageKinds()
    {
        (string Content, string Expected)[] wording =
        [
            ("<TextBlock Text=\"{rt:Message help}\"/>", "Use rt:TranslationProperties.RichMessage=\"help\""),
            ("<TextBlock Text=\"{rt:Message notice}\"/>", "Render it with WpfDocumentRenderer."),
            ("<TextBlock rt:TranslationProperties.RichMessage=\"application_title\"/>", "Use {rt:Message application_title} instead."),
            ("<TextBlock rt:TranslationProperties.RichMessage=\"notice\"/>", "is a document"),
        ];
        foreach ((string content, string expected) in wording)
            Assert.True(Run(content).Single().GetMessage(CultureInfo.InvariantCulture).Contains(expected, StringComparison.Ordinal), content + ": " + Run(content).Single().GetMessage(CultureInfo.InvariantCulture));
        foreach (string content in new[] { "<TextBlock Text=\"{rt:Message help}\"/>", "<TextBlock Text=\"{rt:Message notice}\"/>",
            "<TextBlock rt:TranslationProperties.RichMessage=\"application_title\"/>", "<TextBlock rt:TranslationProperties.RichMessage=\"notice\"/>" })
            Assert.Equal("RAXTR0083", Run(content).Single().Id, content);
    }

    [Test, DisplayName("XAML preserves dynamic keys and external/inherited sources without catalog assumptions")]
    public void UnresolvedDeclarations()
    {
        Assert.Equal(0, Run("<TextBlock Text=\"{rt:Message outside}\"/>", catalog: null).Length, "unknown catalog");
        AssertSkipped(Run("<TextBlock Text=\"{rt:Message outside, Source={StaticResource External}}\"/>", catalog: null, defaultCatalog: "app"), "external resource source");
        AssertSkipped(Run("<TextBlock Text=\"{rt:Message outside, Source = {Binding Catalog}}\"/>", catalog: null, defaultCatalog: "app"), "dynamic source");
        AssertSkipped(Run("<StackPanel rt:TranslationProperties.Source=\"{StaticResource External}\"><TextBlock Text=\"{rt:Message outside}\"/></StackPanel>", catalog: null, defaultCatalog: "app"), "inherited source");
        Assert.Equal(0, Run("<rt:Message Key=\"{x:Static other:Keys.Greeting}\"/>").Length, "static C# key remains unresolved");
        Assert.Equal(0, Run("<rt:Message Key=\"greeting\"><rt:MessageInput Value=\"{Binding Name}\"><rt:MessageInput.Name><x:Static Member=\"other:Keys.Name\"/></rt:MessageInput.Name></rt:MessageInput></rt:Message>").Length, "runtime-valued input name");
        Assert.Equal(0, Run("<TextBlock rt:TranslationProperties.RichMessage=\"{Binding Key}\"/>").Length, "bound rich key");
        Assert.Equal("RAXTR0081", Run("<TextBlock Text=\"{rt:Message typo}\"/>", catalog: null, defaultCatalog: "app").Single().Id, "known default catalog");
        Assert.Equal("RAXTR0081", Run("<TextBlock Text=\"{rt:Message typo, Source={StaticResource App}}\"/>").Single().Id, "file assertion covers explicit sources");
        Assert.Equal("RAXTR0080", Run("<TextBlock Text=\"{rt:Message greeting}\"/>", catalog: "external").Single().Id, "incorrect local catalog assertion");
    }

    [Test, DisplayName("XAML distinguishes binding data sources from Message and attached catalog sources")]
    public void SourceScope()
    {
        foreach (string content in new[]
        {
            """<TextBlock Text="{rt:Message typo, Arg0={Binding Source={StaticResource User}, Path=Name}}"/>""",
            """<TextBlock Text="{rt:Message typo, Arg0={Binding Name, FallbackValue='Source=literal'}}"/>""",
            """<TextBlock Text="{rt:Message typo}" Tag="{Binding Source = {StaticResource User}}"/>""",
            """<TextBlock Text="{rt:Message typo}"/><Binding Source="{StaticResource User}" Path="Name"/>"""
        }) Assert.Equal("RAXTR0081", Run(content, catalog: null, defaultCatalog: "app").Single().Id, content);

        foreach (string property in new[]
        {
            "rt:TranslationProperties.Source",
            "{x:Static rt:TranslationProperties.SourceProperty}",
            "{x:Static Member = 'rt:TranslationProperties.SourceProperty'}",
            "{ x:StaticExtension Member = 'rt:TranslationProperties.SourceProperty' }"
        })
        {
            string content = "<Style><Setter Property=\"" + property + "\" Value=\"{StaticResource External}\"/></Style><TextBlock Text=\"{rt:Message outside}\"/>";
            AssertSkipped(Run(content, catalog: null, defaultCatalog: "app"), content);
            Assert.Equal("RAXTR0081", Run(content).Single().Id, "per-file assertion still checks " + property);
        }
        AssertSkipped(Run("""
            <Style><Setter Value="{StaticResource External}"><Setter.Property><x:Static Member="rt:TranslationProperties.SourceProperty"/></Setter.Property></Setter></Style>
            <TextBlock Text="{rt:Message outside}"/>
            """, catalog: null, defaultCatalog: "app"), "object x:Static source setter");
        AssertSkipped(Run("""
            <TextBlock xmlns:y="http://schemas.microsoft.com/winfx/2006/xaml" xmlns:t="clr-namespace:RunicArtifex.Translations.Wpf;assembly=RunicArtifex.Translations.Wpf">
              <TextBlock.Style><Style><Setter Property="{y:Static Member='t:TranslationProperties.SourceProperty'}" Value="{StaticResource External}"/></Style></TextBlock.Style>
              <TextBlock.Text><rt:Message Key="outside"/></TextBlock.Text>
            </TextBlock>
            """, catalog: null, defaultCatalog: "app"), "namespace aliases on x:Static source setter");
        AssertSkipped(Run("""
            <p:Style xmlns:p="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns="http://schemas.microsoft.com/winfx/2006/xaml">
              <p:Setter Property="{Static rt:TranslationProperties.SourceProperty}" Value="{p:StaticResource External}"/>
            </p:Style><TextBlock Text="{rt:Message outside}"/>
            """, catalog: null, defaultCatalog: "app"), "default XAML namespace on static source setter");
        AssertSkipped(Run("""<TextBlock Text="{ rt:Message outside, Source = '{StaticResource External}' }"/>""", catalog: null, defaultCatalog: "app"), "quoted and spaced Message.Source");
        Assert.Equal("RAXTR0081", Run("""<Setter Property="{x:Static other:Properties.BackgroundProperty}"/><TextBlock Text="{rt:Message typo}"/>""", catalog: null, defaultCatalog: "app").Single().Id, "unrelated dependency property");
    }

    [Test, DisplayName("XAML validates only the Runic namespace and explicitly marked files")]
    public void NamespaceAndOptIn()
    {
        Assert.Equal(0, Run("<TextBlock Text=\"{other:Message typo}\"/><TextBlock Text=\"{}{rt:Message typo}\"/><TextBlock xmlns:rt=\"clr-namespace:Other;assembly=Other\" Text=\"{rt:Message typo}\"/>").Length, "namespace/escaped literals");
        GeneratorRun run = GeneratorTestHost.Run(new TestInput("C:/repo/translations/rax.json", "Project", Project),
            new TestInput("C:/repo/translations/en.ramf2", "Ramf2", English), new TestInput("C:/repo/unmarked.xaml", "None", "not XML", "app"));
        Assert.Equal(0, run.SingleResult.Diagnostics.Length, "unmarked input ignored");
    }

    [Test, DisplayName("XAML reports malformed XML and declarations without crashing or resolving entities")]
    public void InvalidDeclarations()
    {
        foreach (string content in new[] { "<rt:Message/>", "<TextBlock Text=\"{rt:Message greeting, Key=application_title}\"/>",
            "<TextBlock Text=\"{rt:Message greeting, Arg0={Binding Name}\"/>", "<rt:Message Key=\"\"/>",
            "<rt:Message Key=\"greeting\"><rt:Message.Key>application_title</rt:Message.Key></rt:Message>" })
            Assert.Equal("RAXTR0080", Run(content).Single().Id, content);
        Assert.Equal("RAXTR0080", Run("<Window>", raw: true).Single().Id, "malformed XML");
        Assert.Equal("RAXTR0080", Run("<!DOCTYPE Window [<!ENTITY injected SYSTEM 'file:///etc/passwd'>]><Window>&injected;</Window>", raw: true).Single().Id, "DTD forbidden");
    }
}
