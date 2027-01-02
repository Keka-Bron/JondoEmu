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
using Jondo.Unity.Server.UI;
using Jondo.Unity.Server.UI.Pages;
using Jondo.Wakfu.Server;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>The settings and the events of each game of the emulator, chosen with the buttons over the page.</summary>
public sealed class GamesPageTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("jondo-games-");
    private readonly GameSettings<Dofus2Rules> _flash;
    private readonly GameSettings<WakfuRules> _wakfu;
    private ServerSettings _own = new() { ExperienceBonusPercent = 20 };

    private string OtherRoot => Path.Combine(_root.FullName, "other");
    private static GameVersion Other => GameVersion.Compiled == GameVersion.Stable ? GameVersion.Experimental : GameVersion.Stable;

    public GamesPageTests()
    {
        _flash = new("dofus2_settings.json", r => r.Sound()) { Folder = _root.FullName };
        _wakfu = new("wakfu_settings.json", r => r.Sound()) { Folder = _root.FullName };
        Directory.CreateDirectory(OtherRoot);
        File.WriteAllText(Path.Combine(OtherRoot, "Jondo Server.exe"), "");
    }

    public void Dispose() => _root.Delete(recursive: true);

    private void With(bool events, Language language, Action<GamesPage, Window> check)
    {
        Control own = events ? new EventsPage(language, () => new EventSettings(), _ => { }, () => new DateTime(2026, 12, 25))
            : new SettingsPage(language, () => _own, () => _own) { Write = s => _own = s };
        var page = new GamesPage(language, own, new GamesPage.Sources(game => new GameBuild(game, OtherRoot), _flash, _wakfu, () => new DateTime(2026, 12, 25)), events);
        var window = new Window { Width = 1040, Height = 660, Content = page };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            check(page, window);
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

    [AvaloniaTheory]
    [InlineData(Language.Es)]
    [InlineData(Language.En)]
    [InlineData(Language.Fr)]
    [InlineData(Language.Pt)]
    [InlineData(Language.Ru)]
    public void Every_control_of_the_flash_game_reaches_its_settings_at_once(Language language) => With(false, language, (page, window) =>
    {
        Click(page, "Game.flash");
        foreach (var (name, value) in new (string, decimal)[]
        {
            ("Xp", 110), ("JobXp", 120), ("Drop", 130), ("Kamas", 140), ("CharacterSlots", 7), ("MaxAp", 11), ("MaxMp", 5), ("MonsterStrength", 65),
            ("StartingLevel", 60), ("StartingKamas", 5000),
        }) Find<NumericUpDown>(page, name).Value = value;
        Assert.False(Find<NumericUpDown>(page, "Chance").IsEffectivelyEnabled);
        Assert.False(Find<NumericUpDown>(page, "BotsMax").IsEffectivelyEnabled);
        foreach (string name in new[] { "RandomLoot", "NoEnergy", "Hardcore", "EventMonstersOut", "BotsOn" }) Find<ToggleSwitch>(page, name).IsChecked = true;
        Find<NumericUpDown>(page, "Chance").Value = 25.5m;
        Find<NumericUpDown>(page, "EventChance").Value = 80;
        Find<NumericUpDown>(page, "BotsMax").Value = 45;
        Find<ComboBox>(page, "Event.kwismas").SelectedIndex = 2;
        Find<ComboBox>(page, "Event.vulkania").SelectedIndex = 0;
        Find<TextBox>(page, "WelcomeMessage").Text = " Hello ";
        Assert.Equal(new Dofus2Rules(), _flash.Current);
        Click(page, "SaveRules");
        var wanted = new Dofus2Rules
        {
            ExperienceBonusPercent = 110, JobExperienceBonusPercent = 120, DropBonusPercent = 130, KamasBonusPercent = 140, CharactersPerAccount = 7,
            MaxActionPoints = 11, MaxMovementPoints = 5, StartingLevel = 60, StartingKamas = 5000, RandomLoot = true, RandomLootChancePercent = 25.5,
            NoEnergyLoss = true, Hardcore = true, MonsterStrengthPercent = 65, EventMonsters = true, EventMonsterChance = 80, Nowel = EventMode.Off, Vulkania = EventMode.Auto,
            SimulatedPlayers = true, SimulatedPlayersMax = 45, WelcomeMessage = "Hello",
        };
        Assert.Equal(wanted, _flash.Current);
        Assert.Equal(wanted, _flash.Load());                                               // and at the next start
        Assert.False(Find<Button>(page, "SaveRules").IsEnabled);
        Assert.Equal(20, _own.ExperienceBonusPercent);                                    // the other games keep theirs
        Assert.Equal(new WakfuRules(), _wakfu.Current);
    });

    [AvaloniaFact]
    public void Every_control_of_wakfu_reaches_its_settings_at_once() => With(false, Language.En, (page, window) =>
    {
        Click(page, "Game.wakfu");
        foreach (var (name, value) in new (string, decimal)[]
        {
            ("Xp", 110), ("JobXp", 120), ("Drop", 130), ("Kamas", 140), ("CharacterSlots", 7), ("StartingLevel", 60), ("StartingKamas", 5000), ("ChestTabs", 24), ("RareResources", 5), ("RareFish", 30), ("GatheringSpeed", 250),
        }) Find<NumericUpDown>(page, name).Value = value;
        Find<ToggleSwitch>(page, "Hardcore").IsChecked = Find<ToggleSwitch>(page, "BotsOn").IsChecked = true;
        Assert.False(Find<ToggleSwitch>(page, "WakfuShop").IsChecked == true || Find<ToggleSwitch>(page, "AscensionSeed").IsChecked == true);
        Find<ToggleSwitch>(page, "WakfuShop").IsChecked = Find<ToggleSwitch>(page, "AscensionSeed").IsChecked = true;
        foreach (string name in new[] { "BotsTrade", "BotsPolitics", "BotsPatrols", "BotsBattles" })
        {
            var deed = Find<ToggleSwitch>(page, name);
            Assert.False(deed.IsChecked);                                                   // a server that had them on goes on as it was
            deed.IsChecked = true;
        }

        Assert.True(Find<ToggleSwitch>(page, "EnvironmentalQuests").IsChecked);
        Find<ToggleSwitch>(page, "EnvironmentalQuests").IsChecked = false;
        Assert.False(Find<ToggleSwitch>(page, "PlantsComeBack").IsChecked);                    // as in the game
        Find<ToggleSwitch>(page, "PlantsComeBack").IsChecked = true;
        Assert.False(Find<ToggleSwitch>(page, "EasierCollaboration").IsChecked);
        Find<ToggleSwitch>(page, "EasierCollaboration").IsChecked = true;
        foreach (string name in new[] { "OgrestCalm", "RegenerationPotion" })
        {
            Assert.False(Find<ToggleSwitch>(page, name).IsChecked);
            Find<ToggleSwitch>(page, name).IsChecked = true;
        }
        Find<NumericUpDown>(page, "BotsMax").Value = 45;
        Find<ComboBox>(page, "Calendar").SelectedIndex = (int)WakfuCalendar.Season3;
        Find<TextBox>(page, "WelcomeMessage").Text = "Hello";
        Click(page, "SaveRules");
        Assert.Equal(new WakfuRules
        {
            ExperienceBonusPercent = 110, CraftExperienceBonusPercent = 120, DropBonusPercent = 130, KamasBonusPercent = 140, CharactersPerAccount = 7,
            StartingLevel = 60, StartingKamas = 5000, Hardcore = true, Calendar = WakfuCalendar.Season3, SimulatedPlayers = true, SimulatedPlayersMax = 45,
            SimulatedTrade = true, SimulatedPolitics = true, SimulatedPatrols = true, SimulatedBattles = true,
            WelcomeMessage = "Hello", ChestTabs = 24, RareResourcePercent = 5, RareFishPercent = 30, Shop = true, AscensionSeed = true, EnvironmentalQuests = false, EasierCollaboration = true, PlantsComeBack = true,
            GatheringSpeedPercent = 250, OgrestCalm = true, RegenerationPotion = true,
        }, _wakfu.Load());

        // A file from before there was a number for the fish says how much oftener than usual both came.
        WakfuRules old = _wakfu.Read("""{ "RareBonusPercent": 900 }""");
        Assert.Equal((0, 20, 100), (old.RareBonusPercent, old.RareResourcePercent, old.RareFishPercent));
        Assert.Equal(100, old.GatheringSpeedPercent);                                       // nor did it say how fast they gather
    });

    [AvaloniaFact]
    public void Changes_wait_for_their_game_and_can_be_thrown_away() => With(false, Language.En, (page, window) =>
    {
        Click(page, "Game.wakfu");
        Find<NumericUpDown>(page, "Xp").Value = 70;
        Click(page, "Game.flash");
        Assert.Equal(0, Find<NumericUpDown>(page, "Xp").Value);
        Click(page, "Game.wakfu");
        Assert.Equal(70, Find<NumericUpDown>(page, "Xp").Value);
        Click(page, "CancelRules");
        Assert.Equal(0, Find<NumericUpDown>(page, "Xp").Value);
        Assert.Equal(new WakfuRules(), _wakfu.Current);

        // A number that is no number is not saved.
        Find<NumericUpDown>(page, "Xp").Text = "abc";
        Assert.False(Find<Button>(page, "SaveRules").IsEnabled);
    });

    [AvaloniaFact]
    public void The_other_unity_version_is_edited_in_its_own_folder()
    {
        With(false, Language.En, (page, window) =>
        {
            Click(page, "Game." + Other.Key);
            Find<NumericUpDown>(page, "Xp").Value = 90;
            Assert.False(Find<Button>(page, "RestartServer").IsVisible);                      // that server is not this one
            Click(page, "SaveSettings");
        });
        using (var kept = JsonDocument.Parse(File.ReadAllText(Path.Combine(OtherRoot, "config", "server_settings.json"))))
            Assert.Equal(90, kept.RootElement.GetProperty("ExperienceBonusPercent").GetInt32());
        Assert.Equal(20, _own.ExperienceBonusPercent);

        With(true, Language.En, (page, window) =>
        {
            Click(page, "Game." + Other.Key);
            Click(page, "Mode.vulkania.On");
        });
        Assert.Equal(EventMode.On, new GameBuild(Other, OtherRoot).Events().Vulkania);
    }

    [AvaloniaFact]
    public void A_version_that_is_not_installed_says_so() => With(false, Language.En, (page, window) =>
    {
        File.Delete(Path.Combine(OtherRoot, "Jondo Server.exe"));
        Click(page, "Game." + Other.Key);
        Assert.Contains("not installed", Find<TextBlock>(page, "NotInstalled").Text);
    });

    [AvaloniaFact]
    public void The_events_page_shows_only_the_events_of_each_game() => With(true, Language.En, (page, window) =>
    {
        Click(page, "Game.flash");
        Assert.Single(Find<SettingsCardsPanel>(page, "SettingsCards").Children);
        Find<ComboBox>(page, "Event.kwismas").SelectedIndex = 0;
        Click(page, "SaveRules");
        Assert.Equal(EventMode.Auto, _flash.Current.Nowel);
        Click(page, "Game.wakfu");
        Assert.Single(Find<SettingsCardsPanel>(page, "SettingsCards").Children);
        Find<ComboBox>(page, "Calendar").SelectedIndex = 1;
        Click(page, "SaveRules");
        Assert.Equal(WakfuCalendar.Kwismas, _wakfu.Current.Calendar);
    });

    /// <summary>Each game's page is drawn; JONDO_WINDOW_SHOTS keeps the pictures in a folder, to look at them.</summary>
    [AvaloniaTheory]
    [InlineData(false, Language.Es)]
    [InlineData(true, Language.Es)]
    [InlineData(false, Language.Ru)]
    [InlineData(true, Language.Ru)]
    public void Every_games_page_can_be_drawn(bool events, Language language) => With(events, language, (page, window) =>
    {
        foreach (var game in GameVersion.Offered)
        {
            Click(page, "Game." + game.Key);
            window.UpdateLayout();
            Assert.Empty(ServerWindowTextsTests.Cut(window));
            using var picture = new RenderTargetBitmap(new PixelSize((int)window.Width, (int)window.Height));
            picture.Render(window);
            if (Environment.GetEnvironmentVariable("JONDO_WINDOW_SHOTS") is { Length: > 0 } folder)
                picture.Save(Path.Combine(folder, $"{(events ? "events" : "settings")}-{game.Key}-{language}.png"));
        }
    });

    [Fact]
    public void The_folder_of_the_emulator_is_found_from_that_of_the_other_version()
    {
        string root = _root.FullName;
        Assert.Equal(root, GameBuild.EmulatorRoot(Path.Combine(root, GameVersion.Experimental.Folder)));
        Assert.Equal(root, GameBuild.EmulatorRoot(root + Path.DirectorySeparatorChar));
    }
}
