using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.UI.Pages;

/// <summary>
/// The mods in the folder of a server, those of one game at a time: a server plays more than one, and all it holds is edited and saved together,
/// whichever is shown.
/// </summary>
internal sealed class ModsPage : UserControl, IServerPage
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private readonly Func<ServerSettings> _saved, _running;
    private readonly Func<ServerModDescription[]> _packages;
    private readonly Func<string[]> _clientFiles;
    private readonly Func<string, string?> _otherClientOf;
    private readonly Func<string, string[]?> _clientGames;
    private readonly GameVersion _server;
    private readonly bool _here;
    private readonly Func<IReadOnlyDictionary<string, ServerModStartupIssue>>? _startupIssues;
    private IReadOnlyDictionary<string, ServerModStartupIssue>? _shownIssues;
    private readonly StackPanel _rows = new() { Name = "ModRows", Spacing = 4 };
    private readonly Grid _layout = new() { RowDefinitions = new RowDefinitions("*,Auto") };
    private Language _language;
    private ServerSettingsActions? _actions;
    private ServerModDescription[] _installed = [];
    private HashSet<string> _packagedAssets = new(Ids);
    private HashSet<string> _serverFiles = new(Ids);
    private string[] _standalone = [];
    private bool _openWorldInstalled;
    // «Open world» as the page was built or last saved: the row writes it only when changed here.
    private bool _openWorldBase;

    /// <summary>Display names (text keys) of the client mods Jondo ships, which carry no manifest of their own.</summary>
    private static readonly Dictionary<string, string> ClientModNames = new(Ids)
    {
        [ServerSettings.OpenWorldClientDll] = "OpenWorld",
        ["NpcPortraits.dll"] = "NpcPortraits",
    };

    private static bool IsOpenWorld(string name) => Ids.Equals(name, ServerSettings.OpenWorldClientDll);

    /// <summary>Whose mods are shown.</summary>
    internal GameVersion Game { get; private set; }

    internal void Show(GameVersion game)
    {
        if (game == Game) return;
        Game = game;
        if (Editor != null) Render();
    }

    internal ServerSettingsEditor? Editor { get; private set; }
    internal Action<ServerSettings> Write { get; set; } = settings => settings.Save();

    internal ModsPage(Language language, Func<ServerSettings> saved, Func<ServerSettings> running,
        Func<ServerModDescription[]>? packages = null, Func<string[]>? clientFiles = null,
        Func<IReadOnlyDictionary<string, ServerModStartupIssue>>? startupIssues = null,
        Func<string, string?>? otherClientOf = null, Func<string, string[]?>? clientGames = null, GameBuild? build = null)
    {
        // Another version's server is not running this window: its mods are in its own folder, and it reads them when it starts.
        _server = Game = build?.Game ?? GameVersion.Compiled;
        _here = build?.IsHere != false;
        string folder = build is { IsHere: false } ? build.Mods : Paths.ModsDirectory;
        if (!_here) LiveLoader = () => null;
        _language = language;
        _saved = saved;
        _running = running;
        _startupIssues = startupIssues;
        _packages = packages ?? (() => ServerModLoader.ListInstalled(folder, _server));
        _clientFiles = clientFiles ?? (() => ClientModCatalog.ListAvailable(folder));
        _otherClientOf = otherClientOf ?? (name => ClientModCatalog.OtherClientOf(Path.Combine(folder, name), _server));
        _clientGames = clientGames ?? (name => ModGames.OfClientFile(Path.Combine(folder, name)));
        var card = ServerTheme.Card(_rows);
        card.Padding = new Thickness(18, 14);
        card.Background = ServerTheme.Brush(0xE61A130C);
        _layout.Children.Add(new ScrollViewer
        {
            Content = card, Margin = new Thickness(0, 0, 12, 12),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
        });
        Content = _layout;
        ServerSettingsActions.AttachShortcuts(this, () => _actions);
    }

    internal void EnsureBuilt()
    {
        if (Editor?.Dirty == true) return;
        Rebuild();
    }

    private void Rebuild()
    {
        _installed = _packages();
        _packagedAssets = _installed.Select(mod => mod.ClientAsset).OfType<string>().ToHashSet(Ids);
        var saved = _saved();
        var available = _clientFiles();
        // The open-world mod is not a ClientMods entry: its row is ServerSettings.OpenWorld, the Settings page's switch.
        _openWorldInstalled = available.Any(IsOpenWorld);
        _openWorldBase = saved.OpenWorld;
        var looseFiles = available.Where(name => !ClientModManifest.IsRequiredClientDll(name) && !IsOpenWorld(name)).ToArray();
        _serverFiles = _installed.Select(mod => mod.ServerFile ?? (mod.IsStandalone ? mod.Id : null)).OfType<string>()
            .Concat(looseFiles.Intersect(saved.ServerMods, Ids)).ToHashSet(Ids);
        _standalone = looseFiles.Except(_packagedAssets, Ids).Except(_serverFiles, Ids).ToArray();
        Editor = new ServerSettingsEditor(saved, _running());
        if (_actions != null) _layout.Children.Remove(_actions);
        _actions = new ServerSettingsActions(_language, Editor, Save, Rebuild, () => true, embedded: true, "Mods", _here);
        Grid.SetRow(_actions, 1);
        _layout.Children.Add(_actions);
        Render();
    }

    public void ApplyLanguage(Language language)
    {
        _language = language;
        _actions?.ApplyLanguage(language);
        if (Editor != null) Render();
    }

    public void Tick()
    {
        if (Editor != null && !ReferenceEquals(_shownIssues, _startupIssues?.Invoke())) Render();
    }

    private string T(string key) => ServerSettingsTexts.Get(_language, key);

    private void Save(ServerSettings edited)
    {
        var next = _saved().Copy();
        next.CopyModsFrom(edited);
        // The open-world row is the Settings page's switch: written only when changed here, so a value
        // saved there meanwhile stays; the row then shows what was saved.
        if (edited.OpenWorld != _openWorldBase) next.OpenWorld = edited.OpenWorld;
        // Installed packages own their client assets. Their order follows server startup.
        next.ClientMods = next.ClientMods.Where(name => !ClientModManifest.IsRequiredClientDll(name) &&
            !_packagedAssets.Contains(name) && !IsOpenWorld(name)).ToArray();
        Write(next);
        bool shownStale = Editor!.Edited.OpenWorld != next.OpenWorld;
        _openWorldBase = edited.OpenWorld = Editor.Edited.OpenWorld = next.OpenWorld;
        if (shownStale) Render();
        // Running packages take what they can at once; only the rest waits for a restart.
        var running = _running();
        if (ServerModLiveSettings.Apply(next, running, LiveLoader(), _installed).Length > 0) Editor!.AdoptRunning(running);
    }

    /// <summary>The loader settings are handed to; the running one unless a test injects another.</summary>
    internal Func<ServerModLoader?> LiveLoader { get; set; } = () => ServerModLoader.Running;

    private void Render(string? focusName = null)
    {
        _shownIssues = _startupIssues?.Invoke();
        _rows.Children.Clear();
        var settings = Editor!.Edited;
        var serverOrder = settings.ServerMods.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(Ids).ToArray();
        var clientOrder = settings.ClientMods.Where(id => !string.IsNullOrWhiteSpace(id) &&
                !ClientModManifest.IsRequiredClientDll(id) && !_packagedAssets.Contains(id) && !IsOpenWorld(id))
            .Distinct(Ids).ToArray();
        var packages = _installed.ToDictionary(mod => mod.Id, Ids);
        var clientFiles = _standalone.ToHashSet(Ids);
        var serverIds = serverOrder.Union(packages.Keys.Order(Ids), Ids)
            .Union((_shownIssues?.Keys ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Order(Ids), Ids).ToArray();
        bool Shows(string[]? games) => ModGames.IsListed(games, Game, _server);
        serverIds = [.. serverIds.Where(id => Shows(packages.GetValueOrDefault(id)?.Games))];
        var clientIds = clientOrder.Union(_standalone, Ids).Where(id => Shows(_clientGames(id))).ToArray();
        bool openWorldRow = (_openWorldInstalled || settings.OpenWorld) && Shows(null);
        if (serverIds.Length + clientIds.Length == 0 && !openWorldRow)
        {
            var none = ServerTheme.Text(string.Format(T("NoMods"), GamesPage.TitleOf(Game)), 13, LauncherPalette.TextTertiary);
            none.Name = "NoMods";
            _rows.Children.Add(none);
            return;
        }

        var headings = RowGrid();
        headings.Margin = new Thickness(15, 4, 15, 4);
        string[] columns = ["ModActive", "ModName", "ModVersion", "ModAuthor", "NavSettings", "ModLoadOrder"];
        for (int i = 0; i < columns.Length; i++)
        {
            var heading = ServerTheme.Text(T(columns[i]).ToUpperInvariant(), 11, LauncherPalette.MutedGold);
            heading.FontWeight = FontWeight.Bold;
            AddCell(headings, heading, i);
        }
        _rows.Children.Add(headings);

        var activeServerIds = serverOrder.Where(id => !packages.TryGetValue(id, out var mod) ||
            ServerModConfiguration.IsActive(mod.Configuration,
                ServerModConfiguration.Resolve(settings, id, mod.Configuration))).ToArray();
        // The arrows go past those of other games, which are not seen here.
        string[] activeHere = [.. activeServerIds.Intersect(serverIds, Ids)];
        if (serverIds.Length > 0) AddGroup("ServerMods");
        foreach (string id in activeHere.Union(serverIds, Ids))
        {
            packages.TryGetValue(id, out var mod);
            AddRow(id, mod, mod != null || _serverFiles.Contains(id), server: true, serverOrder,
                activeHere, canEnable: true, focusName);
        }

        int servedClients = clientOrder.Count(clientFiles.Contains) + (settings.OpenWorld && _openWorldInstalled ? 1 : 0);
        bool canEnableClient = servedClients < ClientModManifest.MaxEntries;
        if (clientIds.Length > 0 || openWorldRow) AddGroup("ClientMods");
        foreach (string id in clientIds)
            AddRow(id, null, clientFiles.Contains(id), server: false, clientOrder, [.. clientOrder.Intersect(clientIds, Ids)], canEnableClient, focusName);
        // Served after the others (ServerSettings.ServedClientMods), so it has no place of its own to move.
        if (openWorldRow)
        {
            string[] openWorld = [ServerSettings.OpenWorldClientDll];
            AddRow(ServerSettings.OpenWorldClientDll, null, _openWorldInstalled, server: false, openWorld,
                settings.OpenWorld ? openWorld : [], canEnableClient, focusName, enabled => settings.OpenWorld = enabled);
        }
    }

    private void AddGroup(string key)
    {
        var label = ServerTheme.Text(T(key), 12, LauncherPalette.SoftGold);
        label.Margin = new Thickness(15, 8, 15, 2);
        _rows.Children.Add(label);
    }

    /// <param name="set">For a row that stands for a setting instead of a place in the load order: what its switch sets.</param>
    private void AddRow(string id, ServerModDescription? mod, bool installed, bool server,
        string[] order, string[] activeOrder, bool canEnable, string? focusName, Action<bool>? set = null)
    {
        var grid = RowGrid();
        string name = ModSettingsDialog.Localize(mod?.Configuration?.Title, _language)
                      ?? (!string.IsNullOrWhiteSpace(mod?.Name) ? mod.Name
                          : !server && ClientModNames.TryGetValue(id, out var textKey) ? T(textKey) : id);
        int index = Array.FindIndex(activeOrder, item => Ids.Equals(item, id));
        bool active = index >= 0;
        // Built for another version's client: the server part of a package still runs, the game is not given the rest.
        string? forClient = server ? mod?.ForClient : installed ? _otherClientOf(id) : null;
        if (!server && forClient != null) canEnable = false;
        string rowId = (server ? "Server." : "Client.") + id;
        var toggle = new ToggleSwitch
        {
            Name = "Active." + rowId, IsChecked = active, IsEnabled = active || (installed && canEnable),
            OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(toggle, $"{T("ModActive")} {name}");
        toggle.IsCheckedChanged += (_, _) =>
        {
            bool enabled = toggle.IsChecked == true;
            if (set != null)
            {
                set(enabled);
                Changed(toggle.Name);
                return;
            }
            var next = order.Where(item => !Ids.Equals(item, id));
            if (enabled && mod?.Configuration is { ActivationSetting: { } activation } schema &&
                !ServerModConfiguration.IsActive(schema, ServerModConfiguration.Resolve(Editor!.Edited, id, schema)))
                ServerModConfiguration.Set(Editor!.Edited, schema, activation, true);
            SetOrder(server, enabled ? next.Append(id) : next, toggle.Name);
        };
        AddCell(grid, toggle, 0);

        // Ours and not in this version's folder: nobody lost it, there is none for this client.
        bool notMade = !server && !installed && _server != GameVersion.Stable && ClientModNames.ContainsKey(id);
        var title = ServerTheme.Text(installed ? name : $"{name} ({Clients(notMade ? "ModNotMade" : "ModMissing")})", 13, LauncherPalette.CardText);
        title.FontWeight = FontWeight.SemiBold;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(title, title.Text);
        if (server && _shownIssues?.TryGetValue(id, out var issue) == true)
        {
            var status = ServerTheme.Text(T(issue.Skipped ? "ModSkipped" : "ModFailed"), 12,
                issue.Skipped ? LauncherPalette.SoftGold : LauncherPalette.Danger);
            ToolTip.SetTip(status, issue.Message);
            AutomationProperties.SetHelpText(status, issue.Message);
            AddCell(grid, new StackPanel { Children = { title, status } }, 1);
        }
        else if (forClient != null)
        {
            var note = ServerTheme.Text(Clients("ModOtherClient"), 12, LauncherPalette.SoftGold);
            note.TextWrapping = TextWrapping.Wrap;
            AddCell(grid, new StackPanel { Children = { title, note } }, 1);
        }
        else AddCell(grid, title, 1);
        var version = ServerTheme.Text(mod?.Version ?? "—", 12, LauncherPalette.TextSecondary);
        version.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(version, version.Text);
        AddCell(grid, version, 2);

        string? authorName = mod?.Author;
        var author = ServerTheme.Text(string.IsNullOrWhiteSpace(authorName) ? "—" : authorName,
            12, LauncherPalette.TextSecondary);
        author.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(author, author.Text);
        AddCell(grid, author, 3);

        var settings = RowButton(T("NavSettings"), "NavSettings", "Settings." + rowId,
            mod?.Configuration is { } configuration && ModSettingsDialog.HasFields(configuration, Game),
            () => _ = EditSettings(name, mod?.Configuration));
        settings.HorizontalAlignment = HorizontalAlignment.Left;
        AddCell(grid, settings, 4);
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var up = RowButton("↑", "ModUp", "Up." + rowId, index > 0, () => Move(index - 1, "Up." + rowId));
        var down = RowButton("↓", "ModDown", "Down." + rowId, active && index < activeOrder.Length - 1,
            () => Move(index + 1, "Down." + rowId));
        arrows.Children.Add(up);
        arrows.Children.Add(down);
        AddCell(grid, arrows, 5);
        _rows.Children.Add(ServerTheme.TableRow(grid));

        var focused = new Control[] { toggle, up, down }.FirstOrDefault(control => control.Name == focusName);
        if (focused != null) (focused.IsEnabled ? focused : toggle).Focus();

        string Clients(string key) => string.Format(T(key), forClient, _server.Client);

        Button RowButton(string text, string key, string buttonId, bool enabled, Action click)
        {
            var button = ServerTheme.Button(text, click);
            button.Name = buttonId;
            button.IsEnabled = enabled;
            button.Padding = new Thickness(12, 4);
            button.FontSize = 12;
            string description = $"{T(key)} {name}";
            AutomationProperties.SetName(button, description);
            ToolTip.SetTip(button, description);
            return button;
        }

        void Move(int target, string focus)
        {
            if (!active || target < 0 || target >= activeOrder.Length) return;
            string other = activeOrder[target];
            int from = Array.FindIndex(order, item => Ids.Equals(item, id));
            int to = Array.FindIndex(order, item => Ids.Equals(item, other));
            var next = (string[])order.Clone();
            (next[from], next[to]) = (next[to], next[from]);
            SetOrder(server, next, focus);
        }
    }

    private void SetOrder(bool server, IEnumerable<string> order, string? focus)
    {
        var settings = Editor!.Edited;
        if (server) settings.ServerMods = order.ToArray();
        else settings.ClientMods = order.ToArray();
        Changed(focus);
    }

    private void Changed(string? focus)
    {
        Render(focus);
        _actions?.Refresh();
    }

    private async Task EditSettings(string name, ServerModConfiguration? schema)
    {
        if (schema == null || TopLevel.GetTopLevel(this) is not Window owner) return;
        // With nothing else waiting on the page, the window saves at once: the package takes what it can live.
        bool direct = !Editor!.Dirty;
        var dialog = new ModSettingsDialog(_language, name, schema, Editor.Edited, LiveLoader, saves: direct, Game);
        if (!await dialog.ShowDialog<bool>(owner)) return;
        if (direct) _actions?.SaveNow();
        else _actions?.Refresh();
    }

    private static Grid RowGrid() => new()
    {
        MinWidth = 640,
        ColumnDefinitions = new ColumnDefinitions("76,10,2*,10,78,10,*,10,104,10,144"),
    };

    private static void AddCell(Grid row, Control cell, int column)
    {
        Grid.SetColumn(cell, column * 2);
        row.Children.Add(cell);
    }
}
