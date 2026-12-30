using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Server.UI;

/// <summary>
/// The settings of a game that any of the servers plays, Dofus 2.07 or Wakfu. They are kept in a file of their own and count
/// at once: there is nothing to restart.
/// </summary>
internal abstract class GameRulesView<TRules> : SettingsForm where TRules : class, new()
{
    private readonly GameSettings<TRules> _store;
    private readonly TextBlock _status = ServerTheme.Text("");
    private readonly Button _save, _cancel;
    private TRules _saved;

    /// <summary>What is on the screen, saved or not.</summary>
    internal TRules Edited { get; private protected set; }

    internal bool Dirty => !Edited.Equals(_saved);

    /// <param name="only">The names of the cards to show; all of them when none is given.</param>
    /// <param name="again">Builds it anew from the file, which is how changes are thrown away.</param>
    private protected GameRulesView(Language language, GameSettings<TRules> store, string[] only, Action again) : base(language)
    {
        _store = store;
        _saved = Edited = store.Current;
        foreach (var (name, card) in Build())
            if (only.Length == 0 || only.Contains(name)) Cards.Children.Add(card());

        _status.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
        _status.Name = "RulesStatus";
        _cancel = ServerTheme.Button(T("Cancel"), again);
        _save = ServerTheme.Button(T("SaveNow"), Save, LauncherPalette.OnlineGreen);
        (_cancel.Name, _save.Name) = ("CancelRules", "SaveRules");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 6 };
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_save);
        var bar = new StackPanel { Margin = new Thickness(24, 12, 24, 18), Spacing = 12 };
        bar.Children.Add(_status);
        bar.Children.Add(buttons);

        var layout = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        layout.Children.Add(Scroll());
        Grid.SetRow(bar, 1);
        layout.Children.Add(bar);
        Content = layout;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.S || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            Save();
            e.Handled = true;
        });
        Changed();
    }

    /// <summary>The cards of the game, by name.</summary>
    private protected abstract IEnumerable<(string Name, Func<Border> Card)> Build();

    private protected override void Changed()
    {
        if (_save is null) return;
        _save.IsEnabled = Dirty && ValidNumbers();
        _cancel.IsVisible = Dirty;
        Say(Dirty ? "Unsaved" : "AtOnce");
    }

    private void Say(string key, string more = "")
    {
        _status.Text = T(key) + more;
        _status.Foreground = ServerTheme.Brush(more.Length > 0 ? LauncherPalette.Red : LauncherPalette.HighlightText);
    }

    internal void Save()
    {
        if (!Dirty || !ValidNumbers()) return;
        try { _store.Apply(Edited); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Say("SaveError", e.Message);
            return;
        }
        _saved = Edited = _store.Current;
        Changed();
        Say("SavedNow");
    }

    /// <summary>Whether what it was built from is still what the server goes by.</summary>
    internal bool IsFresh => ReferenceEquals(_saved, _store.Current) || _saved.Equals(_store.Current);

    private protected Control Percent(string label, int value, Action<int> set) => Number(label, null, value, 0, 10_000, 10, "%", v => set((int)v));

    private protected Control Whole(string label, string? hint, long value, long least, long most, int step, Action<long> set) =>
        Number(label, hint, value, least, most, step, "", v => set((long)v));

    /// <summary>The players that the server plays: whether there are any, how many, and what else they do.</summary>
    private protected Border Bots(string hint, bool on, int most, Action<bool> set, Action<int> setMost, int maximum = 200, params Control[] deeds)
    {
        var many = Whole("BotsMax", "BotsMaxHint", most, 1, maximum, 5, v => setMost((int)v));
        Control[] rest = [many, .. deeds];
        void Allow(bool some) => Array.ForEach(rest, each => each.IsEnabled = some);
        Allow(on);
        return Card("Bots", [Toggle("BotsOn", hint, on, v => { set(v); Allow(v); }), .. rest]);
    }

    private protected Border Welcome(string words, Action<string> set) =>
        Card("Welcome", CardHint("WelcomeHint"), Line("WelcomeMessage", words, "WelcomePlaceholder", set));
}
