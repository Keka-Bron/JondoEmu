using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.UI;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>The words of the server's window: all of them in every language, and none cut in the longest.</summary>
public sealed class ServerWindowTextsTests
{
    [Fact]
    public void Every_text_is_in_every_language_with_the_same_placeholders()
    {
        static string[] Holes(string text) => Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Distinct().Order().ToArray();
        Assert.NotEmpty(ServerSettingsTexts.Keys);
        foreach (string key in ServerSettingsTexts.Keys)
            foreach (var language in Enum.GetValues<Language>())
            {
                string text = ServerSettingsTexts.Get(language, key);
                Assert.True(text.Trim().Length > 0, $"{key} in {language}");
                Assert.Equal(Holes(ServerSettingsTexts.Get(Language.En, key)), Holes(text));
            }
        // What is not in Cyrillic is a name.
        Assert.Equal(new[] { "TemporisVII", "TemporisVIII" },
            ServerSettingsTexts.Keys.Where(key => !Regex.IsMatch(ServerSettingsTexts.Get(Language.Ru, key), "[А-Яа-я]")).ToArray());
    }

    [AvaloniaTheory]
    [InlineData(Language.Es, 640, 480)]
    [InlineData(Language.Ru, 640, 480)]
    [InlineData(Language.Ru, 1000, 750)]
    [InlineData(Language.Ru, 1264, 713)]
    public void No_label_of_the_settings_is_cut(Language language, double width, double height)
    {
        var settings = new ServerSettings();
        var view = new ServerSettingsView(language, settings, settings, () => { });
        var window = new Window { Width = width, Height = height, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Empty(Cut(window));
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// The window of a mod's settings, tab by tab, with its real manifest: Russian has the longest words of all.
    /// JONDO_WINDOW_SHOTS keeps the pictures in a folder, to look at them.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("DynamicEconomy.Server/Jondo.ServerMod.manifest.json")]
    [InlineData("Playerbots.Server/manifest.json")]
    [InlineData("Heroes.Server/manifest.json")]
    [InlineData("Headhunters.Server/manifest.json")]
    public void No_label_of_a_mod_s_settings_is_cut_in_Russian(string manifest)
    {
        string file = Path.Combine(Paths.Root, "ModSources", manifest);
        using var read = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        var schema = ServerModConfiguration.Read(read.RootElement, Path.GetDirectoryName(file))!;
        var owner = new Window();
        owner.Show();
        try
        {
            var dialog = new ModSettingsDialog(Language.Ru, "Mod", schema, new ServerSettings());
            dialog.Show(owner);
            var tabs = (schema.Tabs ?? []).SelectMany(tab => tab.Tabs is { Length: > 0 } inside
                ? inside.Select(sub => (string[])[tab.Label!.Ru!, sub.Label!.Ru!]) : [[tab.Label!.Ru!]]).DefaultIfEmpty([]).ToArray();
            for (int i = 0; i < tabs.Length; i++)
            {
                foreach (var (at, label) in tabs[i].Index())
                {
                    // The tabs stand before the sub-tabs, should two of them have one name.
                    var named = dialog.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == label);
                    (at == 0 ? named.First() : named.Last())
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    dialog.UpdateLayout();
                }
                if (Environment.GetEnvironmentVariable("JONDO_WINDOW_SHOTS") is { Length: > 0 } folder)
                {
                    using var picture = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)dialog.Bounds.Width, (int)dialog.Bounds.Height));
                    picture.Render(dialog);
                    picture.Save(Path.Combine(folder, $"mod-{schema.Id}-{i:00}.png"));
                }
                Assert.True(Cut(dialog).Length == 0, string.Join(" > ", tabs[i]) + ": " + string.Join("; ", Cut(dialog)));
            }
        }
        finally { owner.Close(); }
    }

    /// <summary>The words that do not fit where they are drawn: wider than their place, or off the window's side.</summary>
    internal static string[] Cut(Window window) => window.GetVisualDescendants().OfType<TextBlock>()
        .Where(text => text.IsEffectivelyVisible && !string.IsNullOrWhiteSpace(text.Text) && text.TextLayout.TextLines.Count > 0)
        .Where(text =>
        {
            double needs = text.TextLayout.TextLines.Max(line => line.Width);
            if (text.TextLayout.TextLines.Any(line => line.HasCollapsed) || needs > text.Bounds.Width + 1.5) return true;
            return text.TranslatePoint(default, window) is { } corner && (corner.X < -0.5 || corner.X + needs > window.ClientSize.Width + 1);
        })
        .Select(text => $"«{text.Text}» {text.TextLayout.TextLines.Max(line => line.Width):0} in {text.Bounds.Width:0}").ToArray();
}
