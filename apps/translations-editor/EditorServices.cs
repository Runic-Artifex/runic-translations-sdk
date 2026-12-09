using Microsoft.Extensions.DependencyInjection;
using ReactiveUI;
using ReactiveUI.Primitives.Concurrency;
using RunicArtifex.Application.Views;
using RunicArtifex.Application.Views.Desktop;
using RunicArtifex.Application.Views.ReactiveUI;
using RunicArtifex.Navigation;
using RunicArtifex.Platform;
using Splat;

namespace RunicArtifex.Translations.Editor;

/// <summary>The services of the editor's window: its session and ViewModel per window scope, and the Views.</summary>
/// <remarks>Outside Program.cs, so the frontend bootstrap build (a library without Program.cs) and the smoke test use
/// the same registrations as <c>edit</c> and <c>serve</c>.</remarks>
internal static class EditorServices
{
    /// <param name="workspacePath">The workspace each window's session opens.</param>
    /// <param name="closeQuestionTimeout">How long the page may take to answer the close question; the default otherwise
    /// (<see cref="EditorViewModel.DefaultCloseQuestionTimeout"/>).</param>
    /// <param name="configure">Further registrations after the editor's, such as the smoke test's platform fakes.</param>
    internal static ServiceProvider Create(string workspacePath, TimeSpan? closeQuestionTimeout = null,
        Action<IServiceCollection>? configure = null)
    {
        AppLocator.CurrentMutable.RegisterConstant(new NullLogger(), typeof(ILogger));
        AppLocator.CurrentMutable.RegisterConstant(new DefaultLogManager(AppLocator.Current), typeof(ILogManager));
        var services = new ServiceCollection();
        services.AddRaxReactiveModelContext();
        services.AddScoped(_ => new EditorSession(workspacePath));
        // The spell checker belongs to the process: every window shares its dictionaries, checkers and downloads.
        services.AddSingleton(_ => new EditorSpelling());
        services.AddScoped(provider => new EditorViewModel(provider.GetRequiredService<EditorSession>(),
            provider.GetRequiredService<IRaxModelContext>(), provider.GetRequiredService<ISequencer>(),
            provider.GetRequiredService<IRaxWindowLocale>(), provider.GetRequiredService<IRaxWindowContext>(),
            provider.GetRequiredService<IFileDialogs>(), provider.GetRequiredService<EditorSpelling>(), closeQuestionTimeout));
        var locator = new DefaultViewLocator();
        locator.CreateMappingBuilder()
            .Map<EditorWorkspaceViewModel>(() => new EditorWorkspaceView())
            .Map<EditorDocumentToolsViewModel>(() => new EditorDocumentToolsView())
            .Map<EditorReviewViewModel>(() => new EditorReviewView())
            .Map<EditorInterchangeViewModel>(() => new EditorInterchangeView())
            .Map<EditorDiagnosticsViewModel>(() => new EditorDiagnosticsView())
            .Map<EditorLocalStateViewModel>(() => new EditorLocalStateView())
            .Map<EditorProjectViewModel>(() => new EditorProjectView())
            .Map<EditorLibrariesViewModel>(() => new EditorLibrariesView())
            .Map<EditorSpellingViewModel>(() => new EditorSpellingView())
            .Map<EditorDocumentViewModel>(() => new EditorDocumentView());
        services.AddScoped<IRaxViewLocator>(_ => new ReactiveRaxViewLocator(locator));
        services.AddRaxWindowService();
        // Runic SDK 0.24's name, which the editor builds on until it adopts SDK 0.25 (rename T2).
        services.AddRaxViews();
        // The window's native services, bound to its owner when it opens: the workspace folder dialog belongs to the
        // editor window (EditorWorkspacePicker).
        services.AddRaxPlatformServices();
        configure?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }
}
