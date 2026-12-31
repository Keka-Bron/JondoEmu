using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.UI;
using Jondo.Unity.Server.UI.Pages;
using Jondo.Wakfu.Server;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>The mods of each game under its own button, as their manifests say, and the settings that each game has of a mod that is for two.</summary>
public sealed class ModsByGameTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("jondo-mods-by-game-");
    private ServerSettings _saved = new() { ServerMods = ["old", "both", "spells"] };

    private static GameVersion Own => GameVersion.Compiled;
    private static GameVersion Other => Own == GameVersion.Stable ? GameVersion.Experimental : GameVersion.Stable;
    private string Here => Path.Combine(_root.FullName, "here");
    private string There => Path.Combine(_root.FullName, "there");

    public ModsByGameTests()
    {
        // One of before there was such a field, one that names a game nobody knows, one for Wakfu alone and one for two games.
        Put(Path.Combine(Here, "old"), "old", "Old one", "");
        Put(Path.Combine(Here, "odd"), "odd", "Odd one", "\"games\": [\"tetris\"],");
        Put(Path.Combine(Here, "spells"), "spells", "Wakfu spells", "\"games\": \"wakfu\",");
        Put(Path.Combine(Here, "both"), "both", "Rates for all", $"\"games\": [\"{ModGames.NameOf(Own)}\", \"Wakfu\"],", """
            "fields": [
              { "key": "greeting", "type": "text", "default": "hi", "label": { "es": "Saludo", "en": "Greeting", "fr": "Salut", "pt": "Saudação" } },
              { "key": "minutes", "games": ["dofus"], "default": 15, "minimum": 1, "maximum": 120, "step": 5 },
              { "key": "wakfu.minutes", "games": ["wakfu"], "default": 30, "minimum": 1, "maximum": 120, "step": 5 }
            ]
            """);
        Put(Path.Combine(There, "mods", "elsewhere"), "elsewhere", "Of the other server", "");
        File.WriteAllText(Path.Combine(There, "Jondo Server.exe"), "");
        new GameBuild(Other, There).Save(new ServerSettings { ServerMods = [] });
    }

    public void Dispose() => _root.Delete(recursive: true);

    private static void Put(string folder, string id, string name, string games, string fields = "\"fields\": []")
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "manifest.json"), $$"""
            { "id": "{{id}}", {{games}} "version": "1.0", "author": "Example", "serverApiVersion": 2, "serverAssembly": "{{id}}.dll", "settings": { "name": "{{name}}", {{fields}} } }
            """);
    }

    private void With(Language language, Action<GamesPage, ModsPage, Window> check)
    {
        var mods = new ModsPage(language, () => _saved, () => _saved, () => ServerModLoader.ListInstalled(Here), () => []) { Write = settings => _saved = settings };
        var from = new GamesPage.Sources(game => new GameBuild(game, There), new("dofus2_settings.json", r => r.Sound()) { Folder = _root.FullName },
            new("wakfu_settings.json", r => r.Sound()) { Folder = _root.FullName }, () => new DateTime(2026, 12, 31));
        mods.EnsureBuilt();
        var page = new GamesPage(language, mods, from, events: false);
        var window = new Window { Width = 1040, Height = 520, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            check(page, mods, window);
        }
        finally { window.Close(); }
    }

    private static T Find<T>(Control root, string name) where T : Control => root.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Click(Control root, string name)
    {
        var button = Find<Button>(root, name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static string[] Listed(Control page) =>
        [.. page.GetLogicalDescendants().OfType<ToggleSwitch>().Select(each => each.Name!).Where(name => name.StartsWith("Active.")).Select(name => name.Split('.', 3)[2]).Order()];

    [Theory]
    [InlineData(null, "stable experimental")]
    [InlineData("", "stable experimental")]
    [InlineData("tetris", "stable experimental")]
    [InlineData("dofus", "stable experimental")]
    [InlineData("dofus-3.6", "stable")]
    [InlineData("DOFUS-3.8", "experimental")]
    [InlineData("dofus-2.07", "flash")]
    [InlineData("wakfu", "wakfu")]
    [InlineData("wakfu,dofus", "stable experimental wakfu")]
    [InlineData("wakfu,tetris", "wakfu")]
    public void A_mod_is_for_the_games_that_it_says(string? games, string wanted) =>
        Assert.Equal(wanted, string.Join(' ', GameVersion.Offered.Where(game => ModGames.IsFor(games?.Split(','), game)).Select(game => game.Key)));

    [Theory]
    [InlineData("""{ "id": "a" }""", null)]
    [InlineData("""{ "games": "wakfu" }""", "wakfu")]
    [InlineData("""{ "games": ["dofus-3.6", 7, "wakfu"] }""", "dofus-3.6,wakfu")]
    [InlineData("""{ "games": 7 }""", null)]
    public void A_manifest_says_one_or_several_or_nothing(string manifest, string? wanted) =>
        Assert.Equal(wanted, ModGames.Read(JsonDocument.Parse(manifest).RootElement) is { } games ? string.Join(',', games) : null);

    [AvaloniaTheory]
    [InlineData(Language.Es, "No hay mods para Dofus 2.07 (Flash).")]
    [InlineData(Language.En, "No mods for Dofus 2.07 (Flash).")]
    [InlineData(Language.Fr, "Aucun mod pour Dofus 2.07 (Flash).")]
    [InlineData(Language.Pt, "Não há mods para Dofus 2.07 (Flash).")]
    public void Each_game_lists_its_own(Language language, string none) => With(language, (page, mods, window) =>
    {
        // The same names as over the settings.
        Assert.Equal(GameVersion.Offered.Select(GamesPage.TitleOf), Find<StackPanel>(page, "Games").Children.Cast<Button>().Select(each => (string)each.Content!));
        Assert.Equal(["both", "odd", "old"], Listed(page));
        Photo(window, $"mods_by_game_{language}_{Own.Key}");
        Click(page, "Game.wakfu");
        Assert.Equal(["both", "spells"], Listed(page));
        Photo(window, $"mods_by_game_{language}_wakfu");
        Click(page, "Game.flash");
        Assert.Empty(Listed(page));
        Assert.StartsWith(none, Find<TextBlock>(page, "NoMods").Text);
        Photo(window, $"mods_by_game_{language}_flash");
        // The other version of Unity has a server of its own, with its folder.
        Click(page, "Game." + Other.Key);
        Assert.Equal(["elsewhere"], Listed(page));
        Photo(window, $"mods_by_game_{language}_{Other.Key}");
    });

    /// <summary>What is changed under one button waits with the rest, and none of it is lost when all is saved.</summary>
    [AvaloniaFact]
    public void All_the_games_of_this_server_are_saved_together_and_the_other_server_apart()
    {
        With(Language.En, (page, mods, window) =>
        {
            Find<ToggleSwitch>(page, "Active.Server.odd").IsChecked = true;
            Click(page, "Game.wakfu");
            Assert.True(mods.Editor!.Dirty);
            // Up goes past what is not seen here: the one before it among those of Wakfu.
            Click(page, "Up.Server.spells");
            Assert.Equal(["old", "spells", "both", "odd"], mods.Editor.Edited.ServerMods);
            Find<ToggleSwitch>(page, "Active.Server.both").IsChecked = false;
            Click(page, "SaveMods");
            Assert.Equal(["old", "spells", "odd"], _saved.ServerMods);
            Click(page, "Game." + Own.Key);
            Assert.False(Find<ToggleSwitch>(page, "Active.Server.both").IsChecked);          // one mod, one switch

            Click(page, "Game." + Other.Key);
            Find<ToggleSwitch>(page, "Active.Server.elsewhere").IsChecked = true;
            Click(page, "SaveMods");
            Assert.False(Find<Button>(page, "RestartMods").IsVisible);
            Assert.Equal(["old", "spells", "odd"], _saved.ServerMods);
        });
        Assert.Equal(["elsewhere"], new GameBuild(Other, There).Settings().ServerMods);
    }

    /// <summary>The settings of each game are shown under its button only, and saving those of one leaves the others and a file from before as they were.</summary>
    [AvaloniaFact]
    public void The_settings_of_each_game_are_kept_apart()
    {
        _saved = ServerSettings.Read("""{ "ServerMods": ["both"], "both": { "minutes": 40 } }""");
        With(Language.En, (page, mods, window) =>
        {
            Click(page, "Game.wakfu");
            Click(page, "Settings.Server.both");
            var dialog = Assert.IsType<ModSettingsDialog>(Assert.Single(window.OwnedWindows));
            Assert.Equal(["both_wakfu.minutes"], dialog.GetLogicalDescendants().OfType<NumericUpDown>().Select(each => each.Name));
            Assert.NotNull(Find<TextBox>(dialog, "both_greeting"));                            // of both
            Find<NumericUpDown>(dialog, "both_wakfu.minutes").Text = "60";
            Click(dialog, "ApplyModSettings");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("""{"minutes":40,"wakfu":{"minutes":60}}""", _saved.ModSettings["both"].GetRawText());

            Click(page, "Game." + Own.Key);
            Click(page, "Settings.Server.both");
            dialog = Assert.IsType<ModSettingsDialog>(Assert.Single(window.OwnedWindows));
            Assert.Equal(40, Find<NumericUpDown>(dialog, "both_minutes").Value);
            Assert.DoesNotContain(dialog.GetLogicalDescendants(), each => each is NumericUpDown { Name: "both_wakfu.minutes" });
            Find<NumericUpDown>(dialog, "both_minutes").Text = "15";
            Click(dialog, "ApplyModSettings");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("""{"wakfu":{"minutes":60}}""", _saved.ModSettings["both"].GetRawText());
        });
    }

    [Fact]
    public void Only_the_tabs_that_a_game_has_something_in_are_shown()
    {
        var schema = ServerModConfiguration.Read(JsonDocument.Parse("""
            { "id": "tabs", "settings": { "tabs": [ { "id": "dofus" }, { "id": "all", "tabs": [ { "id": "x" }, { "id": "y" } ] } ],
              "fields": [ { "key": "a", "type": "bool", "games": ["dofus"] }, { "key": "b", "type": "bool", "tab": "all/x" }, { "key": "c", "type": "bool", "tab": "all/y", "games": ["wakfu"] } ] } }
            """).RootElement)!;
        string Of(ServerModConfiguration shown) => string.Join(' ', shown.Tabs!.Select(tab => $"{tab.Id}({string.Join(',', tab.Tabs?.Select(sub => sub.Id) ?? [])})")) + " " + string.Concat(shown.Fields.Select(field => field.Key));
        Assert.Equal("dofus() all(x) ab", Of(schema.For(GameVersion.Stable)));
        Assert.Equal("all(x,y) bc", Of(schema.For(GameVersion.Wakfu)));
        Assert.Same(schema, schema.For(null));
    }

    /// <summary>One that is for none of the games of the server that has it is still on or off there: it is not hidden.</summary>
    [Fact]
    public void A_mod_out_of_its_place_is_listed_all_the_same()
    {
        string[] games = [ModGames.NameOf(Other)];
        Assert.True(ModGames.IsListed(games, Own, Own));
        Assert.False(ModGames.IsListed(games, GameVersion.Wakfu, Own));
        Assert.False(ModGames.IsListed(["wakfu"], Own, Own));
    }

    [Fact]
    public void Our_own_mods_say_it()
    {
        var root = new DirectoryInfo(Environment.GetEnvironmentVariable("JONDO_EMULATOR_ROOT") is { Length: > 0 } set ? set : AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "ModSources"))) root = root.Parent;
        if (root is null) return;
        string[] all = [.. Directory.GetFiles(Path.Combine(root.FullName, "ModSources"), "*manifest.json", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))];
        Assert.True(all.Length >= 6);
        Assert.All(all, file => Assert.NotEmpty(ModGames.Read(JsonDocument.Parse(File.ReadAllText(file)).RootElement)!));
    }

    private static void Photo(Window window, string name)
    {
        window.UpdateLayout();
        using var picture = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height));
        picture.Render(window);
        if (Environment.GetEnvironmentVariable("JONDO_WINDOW_SHOTS") is { Length: > 0 } folder) picture.Save(Path.Combine(folder, name.ToLowerInvariant() + ".png"));
    }
}
