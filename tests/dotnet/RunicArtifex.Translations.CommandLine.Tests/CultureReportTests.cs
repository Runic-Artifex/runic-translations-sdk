using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;
using RunicArtifex.CommandLine.Generated;
using RunicArtifex.Translations.CommandLine.Tests.Translations;
using TUnit.Core;

namespace RunicArtifex.Translations.CommandLine.Tests;

/// <summary>
/// The culture-mismatch report of a command line that is in one language on purpose (#327): German text from a
/// context built for <c>de</c>, run in <c>en-US</c>. The report goes to <see cref="Trace"/> only, never to standard error.
/// </summary>
internal sealed class CultureReportTests
{
    private static readonly CommandJsonOutputOptions QuietJson = new() { DocumentEveryOutcome = true, QuietStandardError = true };

    // Help and a usage error, each with and without the JSON output.
    private static readonly string[][] Invocations =
    [
        ["--help"],
        ["--help", "--format", "json"],
        ["greet", "Ada", "--bogus"],
        ["greet", "Ada", "--bogus", "--format", "json"],
    ];

    [Test, DisplayName("a culture mismatch writes nothing to standard error and one trace warning"), NotInParallel]
    public async Task NoStandardError()
    {
        TranslationCommandTextResolver resolver = await GermanResolverAsync();
        Assert.True(resolver.ReportCultureMismatch, "reported by default");
        (OverlayTests.Capture trace, string processError, string[] appErrors) = await RunAll(resolver);

        Assert.Equal("", processError);
        for (int index = 0; index < Invocations.Length; index++)
        {
            string invocation = string.Join(' ', Invocations[index]);
            Assert.False(appErrors[index].Contains("invocation culture", StringComparison.Ordinal), $"{invocation}: {appErrors[index]}");
            // The JSON output keeps its promise: one document on standard output, nothing on standard error.
            if (invocation.EndsWith("json", StringComparison.Ordinal)) Assert.Equal("", appErrors[index]);
        }

        Assert.Equal(1, trace.Count("the invocation culture 'en-US' differs from the translation locale 'de'"), string.Join("\n", trace.Messages));
    }

    [Test, DisplayName("ReportCultureMismatch = false: nothing on standard error or in the trace"), NotInParallel]
    public async Task OptOut()
    {
        TranslationCommandTextResolver resolver = await GermanResolverAsync(report: false);
        (OverlayTests.Capture trace, string processError, string[] appErrors) = await RunAll(resolver);

        Assert.Equal("", processError);
        Assert.Equal("", appErrors[1]);
        Assert.Equal("", appErrors[3]);
        Assert.Equal(0, trace.Count("invocation culture"), string.Join("\n", trace.Messages));
    }

    private static async Task<TranslationCommandTextResolver> GermanResolverAsync(bool report = true)
    {
        TranslationContext translations = await TranslationContext.CreateBuilder()
            .AddCatalog(TestTextCatalog.Registration)
            .AddCatalog(TranslationCommandTextResolver.CatalogRegistration)
            .BuildAsync("de");
        return new TranslationCommandTextResolver(translations, TestTextCatalog.CatalogId) { ReportCultureMismatch = report };
    }

    // Runs every invocation with one resolver, capturing the trace and the process's standard error, which TUnit
    // records per case (Console.Error, which the resolver wrote to before #327).
    private static async Task<(OverlayTests.Capture Trace, string ProcessError, string[] AppErrors)> RunAll(TranslationCommandTextResolver resolver)
    {
        var trace = new OverlayTests.Capture();
        var appErrors = new string[Invocations.Length];
        Trace.Listeners.Add(trace);
        try
        {
            for (int index = 0; index < Invocations.Length; index++)
            {
                var console = new MemoryConsole();
                await new CommandApp(GeneratedCommandCatalog.Create())
                {
                    Name = "greeter",
                    Console = console,
                    Culture = CultureInfo.GetCultureInfo("en-US"),
                    TextResolver = resolver,
                    JsonOutput = Invocations[index][^1] == "json" ? QuietJson : CommandJsonOutputOptions.Default,
                }.RunAsync(Invocations[index]);
                appErrors[index] = console.StandardError;
                // German framework text: the context's locale, not the invocation culture.
                if (Invocations[index][0] == "--help" && Invocations[index].Length == 1)
                    Assert.True(console.StandardOutput.Contains("Aufruf", StringComparison.Ordinal), console.StandardOutput);
            }
        }
        finally
        {
            Trace.Listeners.Remove(trace);
            trace.Dispose();
        }

        return (trace, TestContext.Current!.GetErrorOutput(), appErrors);
    }
}
