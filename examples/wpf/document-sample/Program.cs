using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using RunicArtifex.Translations;
using RunicArtifex.Translations.Wpf;
using RunicArtifex.Translations.Wpf.Tests;

/// <summary>
/// The interactive Windows sample: renders the #15 example in a FlowDocumentScrollViewer.
/// Its messages are the document fixture of the WPF tests. Run with
/// <c>dotnet run --project examples/wpf/document-sample</c>.
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main()
    {
        CompiledTranslationSnapshot snapshot = DocumentFixture.CreateSnapshot(), rightToLeft = DocumentFixture.CreateSnapshot("he");
        var status = new TextBlock { Margin = new Thickness(8), Text = "Tab to the link and the action, press Enter, select text and copy it." };
        var viewer = new FlowDocumentScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var renderer = new WpfDocumentRenderer(DocumentFixture.MarkupContract, uri => status.Text = "Navigate to " + uri);
        int renders = 0, checks = 0;
        void Render(CompiledTranslationSnapshot? source = null)
        {
            int generation = ++renders;
            var content = new LocalizedDocumentContent<BackupSlots>(DocumentFixture.Backup(source ?? snapshot, "<report>.txt"));
            renderer.SetContent(viewer, content.Bind(new BackupSlots(
                new InlineActionBinding(() => status.Text = "Check activated " + ++checks + " time(s) from render " + generation + "."),
                new InlineLinkBinding(new Uri("https://example.test/guide")))));
        }
        var again = new Button { Content = "_Render again", Margin = new Thickness(8, 0, 0, 0) };
        again.Click += (_, _) => { Render(); status.Text = "Rendered again; the previous link and action are retired."; };
        // The lists message has a heading (Narrator H key) and an ordered list numbered y, z, aa.
        var lists = new Button { Content = "_Lists and heading", Margin = new Thickness(8, 0, 0, 0) };
        lists.Click += (_, _) =>
        {
            ++renders;
            renderer.SetContent(viewer, "lists", DocumentFixture.Lists(snapshot), new Dictionary<string, MarkupBinding> { ["star"] = DocumentFixture.Star() });
            status.Text = "Rendered the heading and lists.";
        };
        var mirrored = new Button { Content = "Right-to-_left", Margin = new Thickness(8, 0, 0, 0) };
        mirrored.Click += (_, _) => { Render(rightToLeft); status.Text = "Rendered the example under the he locale (RightToLeft)."; };
        var clear = new Button { Content = "_Clear", Margin = new Thickness(8, 0, 0, 0) };
        clear.Click += (_, _) => { WpfDocumentRenderer.ClearContent(viewer); status.Text = "Cleared."; };
        var copied = new Button { Content = "Show c_lipboard", Margin = new Thickness(8, 0, 0, 0) };
        copied.Click += (_, _) => status.Text = "Clipboard: " + (Clipboard.ContainsText() ? Clipboard.GetText().Replace("\r\n", "⏎", StringComparison.Ordinal) : "(no text)");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(again); buttons.Children.Add(lists); buttons.Children.Add(mirrored); buttons.Children.Add(clear); buttons.Children.Add(copied);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Top); DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(buttons); root.Children.Add(status); root.Children.Add(viewer);
        Render();
        var window = new Window { Title = "Runic Artifex RAMF2 document sample", Width = 640, Height = 420, Content = root };
        return new Application().Run(window);
    }
}
