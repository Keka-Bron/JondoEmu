using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Wakfu;
using Jondo.Wakfu.Server;

namespace Jondo.Unity.Server.UI.Pages;

/// <summary>
/// A page that each game of the emulator has its own of: a row of buttons with the versions, and under it that of the chosen
/// one. The server's own version keeps the page it always had.
/// </summary>
internal sealed class GamesPage : UserControl, IServerPage
{
    /// <summary>What a page shows of the games other than the server's own.</summary>
    internal sealed record Sources(
        Func<GameVersion, GameBuild> Build, GameSettings<Dofus2Rules> Flash, GameSettings<WakfuRules> Wakfu, Func<DateTime> Clock)
    {
        internal static Sources Live(Func<DateTime> clock) => new(GameBuild.Of, Dofus2Rules.Settings, WakfuFrontend.Rules, clock);
    }

    private readonly Control _own;
    private readonly Sources _from;
    private readonly bool _events;
    private readonly ContentControl _shown = new();
    private readonly Dictionary<GameVersion, Button> _buttons = new();
    private readonly Dictionary<GameVersion, Control> _built = new();
    private Language _language;

    internal GameVersion Game { get; private set; } = GameVersion.Compiled;

    /// <param name="own">The page of the server's own version.</param>
    /// <param name="events">Whether it is the page of the events, and not that of all the settings.</param>
    internal GamesPage(Language language, Control own, Sources from, bool events)
    {
        (_language, _own, _from, _events) = (language, own, from, events);
        var row = new StackPanel { Name = "Games", Orientation = Orientation.Horizontal, Margin = new Thickness(events ? 0 : 24, 0, 0, 14) };
        for (int i = 0; i < GameVersion.Offered.Count; i++)
        {
            var game = GameVersion.Offered[i];
            var button = new Button
            {
                Name = "Game." + game.Key, Padding = new Thickness(20, 9), FontSize = 13, FontWeight = FontWeight.Bold,
                Content = TitleOf(game), BorderThickness = new Thickness(1), BorderBrush = ServerTheme.Brush(LauncherPalette.BorderBrown),
                CornerRadius = i == 0 ? new CornerRadius(6, 0, 0, 6) : i == GameVersion.Offered.Count - 1 ? new CornerRadius(0, 6, 6, 0) : new CornerRadius(0),
                Margin = new Thickness(i == 0 ? 0 : -1, 0, 0, 0),
            };
            button.Click += (_, _) => Show(game);
            _buttons[game] = button;
            row.Children.Add(button);
        }

        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        layout.Children.Add(row);
        _shown.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _shown.VerticalContentAlignment = VerticalAlignment.Stretch;
        Grid.SetRow(_shown, 1);
        layout.Children.Add(_shown);
        Content = layout;
        Show(Game);
    }

    private static string TitleOf(GameVersion game) => game.IsWakfu ? game.Protocol : game.IsFlash ? $"Dofus {game.Client} (Flash)"
        : "Dofus " + string.Join('.', game.Client.Split('.').Take(2));

    internal void Show(GameVersion game)
    {
        Game = game;
        foreach (var (each, button) in _buttons)
        {
            button.Background = ServerTheme.Brush(each == game ? 0xFF4A3A16u : LauncherPalette.BarFill);
            button.Foreground = ServerTheme.Brush(each == game ? LauncherPalette.BaseText : LauncherPalette.TextTertiary);
            button.Classes.Set("selected", each == game);
        }

        // What is half edited stays as it was left; the rest shows the files as they are now.
        if (game != GameVersion.Compiled && !(_built.GetValueOrDefault(game) is { } kept && IsDirty(kept))) _built[game] = Make(game);
        _shown.Content = game == GameVersion.Compiled ? _own : _built[game];
    }

    private void Again(GameVersion game)
    {
        _built.Remove(game);
        if (Game == game) Show(game);
    }

    private static bool IsDirty(Control page) => page switch
    {
        Dofus2RulesView view => view.Dirty,
        WakfuRulesView view => view.Dirty,
        ServerSettingsView view => view.Editor.Dirty,
        _ => false,
    };

    private Control Make(GameVersion game)
    {
        string[] only = _events ? ["Events"] : [];
        if (game.IsFlash) return new Dofus2RulesView(_language, _from.Flash, only, () => Again(game));
        if (game.IsWakfu) return new WakfuRulesView(_language, _from.Wakfu, only, () => Again(game));
        var build = _from.Build(game);
        if (!build.There) return Word("NotInstalled", game);
        try
        {
            if (_events) return new EventsPage(_language, build.Events, build.Save, _from.Clock);
            var saved = build.Settings();
            return new ServerSettingsView(_language, saved, saved, () => Again(game), embedded: true, latest: build.Settings, here: false) { Write = build.Save };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return Word("Unreadable", game, e.Message);
        }
    }

    private TextBlock Word(string key, GameVersion game, string more = "")
    {
        var words = ServerTheme.Text(string.Format(ServerSettingsTexts.Get(_language, key), TitleOf(game), more), 14, LauncherPalette.MutedGold);
        words.Name = key;
        words.TextWrapping = TextWrapping.Wrap;
        words.Margin = new Thickness(24, 10);
        return words;
    }

    public void ApplyLanguage(Language language)
    {
        ((IServerPage)_own).ApplyLanguage(language);
        if (language == _language) return;
        _language = language;
        foreach (var game in _built.Where(b => !IsDirty(b.Value)).Select(b => b.Key).ToList()) _built.Remove(game);
        Show(Game);
    }

    public void Tick()
    {
        if (Game == GameVersion.Compiled) ((IServerPage)_own).Tick();
        else (_built.GetValueOrDefault(Game) as IServerPage)?.Tick();
    }
}
