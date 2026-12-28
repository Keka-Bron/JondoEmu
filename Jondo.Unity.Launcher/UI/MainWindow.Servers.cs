using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Jondo.Unity.Launcher.Setup;
using SavedServer = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServer;
using SavedServers = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServers;

namespace Jondo.Unity.Launcher.UI;

public sealed partial class MainWindow
{
    private SavedServers? _savedServers;
    private SavedServer? _editingServer;
    private bool _fillingServers;
    private bool _newServer;
    private bool _ajusteRemoto;
    private bool _serverOperation;
    private bool _apiPortFromUrl;
    private bool _syncingApiFields;
    private string _manualApiPort = PublicServerPorts.Default.Haapi.ToString();

    /// <summary>The Temporis editions open on this machine, each offered as one more server while it is.</summary>
    private int[] _editionsUp = [];

    /// <summary>The saved servers and, after them, the editions open that are not saved.</summary>
    private SavedServer[] ListedServers(SavedServers state)
        => [.. state.Servers, .. _editionsUp.Select(LauncherPreferences.EditionServer)
            .Where(edition => state.Servers.All(server => server.Id != edition.Id && server.Edition != edition.Edition))];

    /// <summary>Asks each edition the server says it has open whether it answers yet, and offers those that do.</summary>
    internal async Task RefreshEditionsAsync(int[] open, Func<int, CancellationToken, Task<bool>> answers, CancellationToken cancel)
    {
        if (open.Length == 0 && _editionsUp.Length == 0) return;
        bool[] up = await Task.WhenAll(open.Select(season => answers(season, cancel)));
        if (cancel.IsCancellationRequested || _windowClosed) return;
        ShowEditions(open.Where((_, index) => up[index]).ToArray());
    }

    private void ShowEditions(int[] up)
    {
        // Not under the player's hand: the next pulse does it.
        if (_savedServers == null || _serverOperation || ServerProfileSelector.IsDropDownOpen || up.SequenceEqual(_editionsUp)) return;
        _editionsUp = up;
        var listed = ListedServers(_savedServers);
        var selected = _newServer ? null : listed.FirstOrDefault(server => server.Id == _editingServer?.Id);
        // The one being looked at has closed: back to the one in use.
        if (!_newServer && selected == null)
        {
            DisplayServerProfiles(_savedServers);
            return;
        }
        ResetServerAvailability(listed);
        _fillingServers = true;
        try
        {
            ServerProfileSelector.ItemsSource = listed;
            ServerProfileSelector.SelectedItem = selected;
        }
        finally { _fillingServers = false; }
        UpdateServerProfileButtons();
        RefrescarEstado();
    }

    private void RefreshServerProfiles()
    {
        ServerProfileNameLabel.Text = SetupTexts.ServerName(_idioma);
        AddServerProfileButton.Content = SetupTexts.AddServer(_idioma);
        UseServerProfileButton.Content = SetupTexts.UseServer(_idioma);
        PublicPortsLabel.Text = SetupTexts.PublicPorts(_idioma);
        GamePortLabel.Text = SetupTexts.GamePort(_idioma);
        ChatPortLabel.Text = SetupTexts.ChatPort(_idioma);
        var defaults = PublicServerPorts.Default;
        GamePortField.Watermark = defaults.Game.ToString();
        GameNodePortField.Watermark = defaults.GameNode.ToString();
        ChatPortField.Watermark = defaults.Chat.ToString();
        HaapiPortField.Watermark = defaults.Haapi.ToString();
        ZaapPortField.Watermark = defaults.Zaap.ToString();
        if (_savedServers == null)
        {
            try { DisplayServerProfiles(LauncherPreferences.ReadSavedServers()); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Program.LogDebug($"[Launcher] Saved servers could not be read: {ex.Message}");
                Avisar(SetupTexts.ConnectionSaveFailed(_idioma, ex.Message));
            }
        }
        UpdateServerProfileButtons();
        UpdateServerApiPort();
    }

    internal void DisplayServerProfiles(SavedServers state, string? selectedId = null)
    {
        var listed = ListedServers(state);
        ResetServerAvailability(listed);
        _savedServers = state;
        _fillingServers = true;
        try
        {
            ServerProfileSelector.ItemsSource = listed;
            ServerProfileSelector.SelectedItem = listed.First(server => server.Id == (selectedId ?? state.ActiveId));
        }
        finally { _fillingServers = false; }
        _newServer = false;
        LoadServerEditor((SavedServer)ServerProfileSelector.SelectedItem!);
        RefrescarEstado();
    }

    private void LoadServerEditor(SavedServer server)
    {
        _editingServer = server;
        _syncingApiFields = true;
        try
        {
            ServerProfileName.Text = server.Name;
            _apiPortFromUrl = false;
            _manualApiPort = server.Host.Contains("://", StringComparison.Ordinal)
                ? PublicServerPorts.Default.Haapi.ToString() : server.Ports.Haapi.ToString();
            HaapiPortField.Text = _manualApiPort;
            CampoServidorAjustes.Text = server.IsLocal ? "" : server.Host;
            _ajusteRemoto = !server.IsLocal;
            GamePortField.Text = server.Ports.Game.ToString();
            GameNodePortField.Text = server.Ports.GameNode.ToString();
            ChatPortField.Text = server.Ports.Chat.ToString();
            ZaapPortField.Text = server.Ports.Zaap.ToString();
        }
        finally { _syncingApiFields = false; }
        UpdateServerApiPort();
        UpdateServerMode();
        UpdateServerProfileButtons();
    }

    private void UpdateServerMode()
    {
        AjusteServidorLocal.Classes.Set("on", !_ajusteRemoto);
        AjusteServidorRemoto.Classes.Set("on", _ajusteRemoto);
        CampoServidorAjustes.IsVisible = _ajusteRemoto;
        PublicPortSettings.IsVisible = _ajusteRemoto;
    }

    private void UpdateServerProfileButtons()
    {
        ActiveServerProfileLabel.Text = _savedServers == null ? "" : SetupTexts.ActiveServer(_idioma, _savedServers.Active.Name);
        ServerProfileHint.Text = SetupTexts.ServerProfileHint(_idioma);
        DeleteServerProfileButton.Content = _newServer ? SetupTexts.Cancel(_idioma) : SetupTexts.DeleteServer(_idioma);
        bool editable = !_serverOperation && _savedServers != null;
        ServerProfileSelector.IsEnabled = editable;
        AddServerProfileButton.IsEnabled = editable;
        GuardarServidor.IsEnabled = editable && _editingServer != null;
        bool saved = _savedServers?.Servers.Any(server => server.Id == _editingServer?.Id) == true;
        DeleteServerProfileButton.IsEnabled = editable && (_newServer || (saved && _savedServers!.Servers.Count > 1));
        ToolTip.SetTip(DeleteServerProfileButton, !_newServer && _savedServers?.Servers.Count == 1 ? SetupTexts.KeepOneServer(_idioma) : null);
        UseServerProfileButton.IsEnabled = editable && !_newServer && _editingServer?.Id != _savedServers!.ActiveId;
    }

    private void OnServerProfileSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_fillingServers || ServerProfileSelector.SelectedItem is not SavedServer server) return;
        _newServer = false;
        LoadServerEditor(server);
    }

    private void OnAddServerProfile(object? sender, RoutedEventArgs e)
    {
        if (_serverOperation || _ocupado || _trabajando) return;
        _fillingServers = true;
        try { ServerProfileSelector.SelectedItem = null; }
        finally { _fillingServers = false; }
        _newServer = true;
        LoadServerEditor(new SavedServer { Host = "" });
        ServerProfileName.Focus();
    }

    private void AlElegirServidorAjustes(object? sender, RoutedEventArgs e)
    {
        _ajusteRemoto = (sender as Button)?.Tag as string == "remoto";
        UpdateServerMode();
    }

    private void OnServerConnectionPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != TextBox.TextProperty || _syncingApiFields) return;
        if (ReferenceEquals(sender, HaapiPortField)) UpdateServerAddressFromApiPort();
        else UpdateServerApiPort();
    }

    private void UpdateServerApiPort()
    {
        if (_syncingApiFields) return;
        _syncingApiFields = true;
        try
        {
            string address = (CampoServidorAjustes.Text ?? "").Trim();
            bool url = address.Contains("://", StringComparison.Ordinal);
            if (url && !_apiPortFromUrl) _manualApiPort = HaapiPortField.Text ?? "";
            else if (!url && _apiPortFromUrl) HaapiPortField.Text = _manualApiPort;
            _apiPortFromUrl = url;
            ToolTip.SetTip(HaapiPortField, url ? SetupTexts.ApiPortSync(_idioma) : null);
            HaapiPortField.Watermark = PublicServerPorts.Default.Haapi.ToString();
            if (url && Uri.TryCreate(address, UriKind.Absolute, out var api)
                && (api.Scheme == Uri.UriSchemeHttp || api.Scheme == Uri.UriSchemeHttps) && api.Port > 0)
            {
                HaapiPortField.Text = api.Port.ToString();
                HaapiPortField.Watermark = new UriBuilder(api.Scheme, api.IdnHost).Uri.Port.ToString();
            }
        }
        finally { _syncingApiFields = false; }
    }

    private void UpdateServerAddressFromApiPort()
    {
        _manualApiPort = HaapiPortField.Text ?? "";
        string address = (CampoServidorAjustes.Text ?? "").Trim();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var api)
            || (api.Scheme != Uri.UriSchemeHttp && api.Scheme != Uri.UriSchemeHttps)) return;
        int port = -1;
        if (!string.IsNullOrWhiteSpace(_manualApiPort)
            && (!int.TryParse(_manualApiPort.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || port < 1 || port > 65535)) return;
        _syncingApiFields = true;
        try { CampoServidorAjustes.Text = new UriBuilder(api) { Port = port }.Uri.AbsoluteUri; }
        finally { _syncingApiFields = false; }
    }

    internal SavedServer ReadServerEditor()
    {
        if (_editingServer == null) throw new InvalidOperationException("No server is selected.");
        if (string.IsNullOrWhiteSpace(ServerProfileName.Text))
            throw new ArgumentException(SetupTexts.ServerNameRequired(_idioma));
        var defaults = PublicServerPorts.Default;
        var ports = !_ajusteRemoto ? defaults : new PublicServerPorts
        {
            Game = PublicServerPorts.Parse(GamePortField.Text, defaults.Game, SetupTexts.GamePort(_idioma)),
            GameNode = PublicServerPorts.Parse(GameNodePortField.Text, defaults.GameNode, "Game node"),
            Chat = PublicServerPorts.Parse(ChatPortField.Text, defaults.Chat, SetupTexts.ChatPort(_idioma)),
            Haapi = PublicServerPorts.Parse(HaapiPortField.Text, defaults.Haapi, "HAAPI"),
            Zaap = PublicServerPorts.Parse(ZaapPortField.Text, defaults.Zaap, "Zaap"),
        };
        string host = _ajusteRemoto ? (CampoServidorAjustes.Text ?? "").Trim() : Contract.LocalIp;
        if (host.Length == 0) throw new ArgumentException(SetupTexts.BadAddress(_idioma));
        var server = LauncherPreferences.ValidateServer(_editingServer with
        {
            Name = ServerProfileName.Text.Trim(), IsLocal = !_ajusteRemoto, Host = host, Ports = ports,
        });
        if (_ajusteRemoto) Network.RemoteRelay.RoutesFor(server.Host, server.Ports, OperatingSystem.IsWindows());
        return server;
    }

    private async Task RunServerOperationAsync(Func<Task> action)
    {
        if (_serverOperation || _ocupado || _trabajando) return;
        _serverOperation = true;
        Contenido.IsEnabled = false;
        Ocupado(true);
        UpdateServerProfileButtons();
        QuitarElAviso();
        try { await action(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or AggregateException or System.Net.Sockets.SocketException)
        {
            Program.LogDebug($"[Launcher] Saved server operation failed: {ex.Message}");
            Avisar(SetupTexts.ConnectionSaveFailed(_idioma, ex.Message));
        }
        finally
        {
            _serverOperation = false;
            Contenido.IsEnabled = true;
            Ocupado(false);
            UpdateServerProfileButtons();
        }
    }

    private async void AlGuardarServidor(object? sender, RoutedEventArgs e)
        => await RunServerOperationAsync(async () =>
        {
            var server = ReadServerEditor();
            bool changesEndpoint = !_newServer && !server.SameConnection(_editingServer!);
            bool changesActive = changesEndpoint && server.Id == _savedServers!.ActiveId;
            if (changesActive && !await PrepareServerSwitchAsync(server, resetSessions: true)) return;
            if (changesEndpoint && !changesActive && !await Dialogs.ConfirmAsync(this, Title ?? "Jondo",
                SetupTexts.ResetServerSessions(_idioma), SetupTexts.Save(_idioma), SetupTexts.Cancel(_idioma))) return;
            if (changesActive)
                await ChangeServerConnectionAsync(server, () => LauncherPreferences.SaveServerProfile(server));
            else
            {
                LauncherPreferences.SaveServerProfile(server);
                if (server.Id == _savedServers!.ActiveId) LauncherPreferences.UseServerForRun(server);
                DisplayServerProfiles(LauncherPreferences.ReadSavedServers(), server.Id);
            }
            Avisar(SetupTexts.ServerProfileSaved(_idioma), bueno: true);
        });

    private async void OnUseServerProfile(object? sender, RoutedEventArgs e)
        => await RunServerOperationAsync(async () =>
        {
            if (_newServer || _editingServer == null || _editingServer.Id == _savedServers!.ActiveId) return;
            if (ReadServerEditor() != _editingServer)
            {
                Avisar(SetupTexts.SaveServerFirst(_idioma));
                return;
            }
            if (!await PrepareServerSwitchAsync(_editingServer)) return;
            var target = _editingServer;
            await ChangeServerConnectionAsync(target, () => LauncherPreferences.UseServerProfile(target));
        });

    private async void OnDeleteServerProfile(object? sender, RoutedEventArgs e)
        => await RunServerOperationAsync(async () =>
        {
            if (_newServer)
            {
                DisplayServerProfiles(LauncherPreferences.ReadSavedServers());
                return;
            }
            if (_editingServer == null || _savedServers!.Servers.Count <= 1) return;
            bool active = _editingServer.Id == _savedServers.ActiveId;
            if (active && LauncherService.HasLocallyLaunchedClients)
            {
                Avisar(SetupTexts.ServerSwitchBlocked(_idioma));
                return;
            }
            if (!await Dialogs.ConfirmAsync(this, Title ?? "Jondo", SetupTexts.DeleteServerQuestion(_idioma, _editingServer.Name),
                SetupTexts.DeleteServer(_idioma), SetupTexts.Cancel(_idioma))) return;
            if (active && !await PrepareServerSwitchAsync(_savedServers.Servers.First(server => server.Id != _editingServer.Id))) return;
            string deletedId = _editingServer.Id;
            if (active)
            {
                var next = _savedServers.Servers.First(server => server.Id != deletedId);
                await ChangeServerConnectionAsync(next, () => LauncherPreferences.DeleteServerProfile(deletedId));
            }
            else
            {
                LauncherPreferences.DeleteServerProfile(deletedId);
                DisplayServerProfiles(LauncherPreferences.ReadSavedServers());
            }
        });

    private async Task<bool> PrepareServerSwitchAsync(SavedServer target, bool resetSessions = false)
    {
        if (LauncherService.HasLocallyLaunchedClients)
        {
            Avisar(SetupTexts.ServerSwitchBlocked(_idioma));
            return false;
        }
        string question = SetupTexts.SwitchServerQuestion(_idioma, target.Name);
        if (resetSessions) question += "\n\n" + SetupTexts.ResetServerSessions(_idioma);
        if (!await Dialogs.ConfirmAsync(this, Title ?? "Jondo", question,
            SetupTexts.UseServer(_idioma), SetupTexts.Cancel(_idioma), peligro: false)) return false;
        // The relay listens on the classic ports, which this machine's server holds; an edition needs neither.
        if (LauncherPreferences.ServerForRun.RunsHere && Program.NeedsRelay(target)
            && await Task.Run(Network.ControlClient.HostAlive))
        {
            if (!await Dialogs.ConfirmAsync(this, Title ?? "Jondo", SetupTexts.LocalServerStops(_idioma, target.Host),
                SetupTexts.UseServer(_idioma), SetupTexts.Cancel(_idioma), peligro: false)) return false;
            await Task.Run(async () =>
            {
                if (Program.Installation is { } layout && Updater.ServersOf(layout.ServerExecutable).Count > 0)
                    await Updater.StopServerAsync(layout, CancellationToken.None);
                else Contract.RequestStop("JondoEmuServidor");
                var deadline = DateTime.UtcNow.AddMinutes(1);
                while (Network.ControlClient.HostAlive() && DateTime.UtcNow < deadline) await Task.Delay(300);
                if (Network.ControlClient.HostAlive())
                    throw new InvalidOperationException("The local server did not stop; the saved server was not changed.");
            });
        }
        return true;
    }

    private void StartLoadingServerAccounts(bool onlyPortraits = false)
    {
        if (_windowClosed || Program.Mode == Program.LaunchMode.Setup || Program.UninstallRequested) return;
        _accountsTask = LoadServerAccountsAsync(_accountsStop.Token, onlyPortraits);
    }

    private async Task LoadServerAccountsAsync(CancellationToken cancel, bool onlyPortraits)
    {
        try
        {
            if (onlyPortraits) await CargarLosRetratosAsync(Network.ControlClient.Base, cancel);
            else await CargarLasCuentasAsync(cancel);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Program.LogDebug($"[Accounts] Could not load server accounts: {ex}");
            if (!cancel.IsCancellationRequested) Avisar(SetupTexts.AccountsLoadFailed(_idioma, ex.Message));
        }
    }

    internal async Task PauseServerActivitiesAsync()
    {
        _reloj.Stop();
        _statusStop.Cancel();
        _accountsStop.Cancel();
        await Task.WhenAll(_statusTask, _accountsTask);
    }

    private void ResumeServerActivities(bool reloadAccounts)
    {
        if (_windowClosed) return;
        _statusStop.Dispose();
        _accountsStop.Dispose();
        _statusStop = new();
        _accountsStop = new();
        _statusPolling = false;
        StartLoadingServerAccounts(onlyPortraits: !reloadAccounts && _cuentas.Count > 0);
        _reloj.Start();
        if (Program.Mode != Program.LaunchMode.Setup)
            _statusTask = RefreshServerStatusAsync(LauncherService.GetStatusAsync);
    }

    private async Task ChangeServerConnectionAsync(SavedServer next, Action persist)
    {
        await PauseServerActivitiesAsync();
        if (_windowClosed) return;
        var previous = LauncherPreferences.ServerForRun;
        try
        {
            await Task.Run(() => ServerConnectionSwitch.Apply(previous, next, persist,
                Program.ConfigureServerRelay, server =>
                {
                    LauncherService.ResetServerState();
                    LauncherPreferences.UseServerForRun(server);
                }));
        }
        catch
        {
            try
            {
                if (previous.RunsHere && Program.RelayError.Length == 0)
                    await Task.Run(Program.AsegurarQueHayServidor);
            }
            finally { ResumeServerActivities(reloadAccounts: false); }
            throw;
        }

        try
        {
            _cuentas.Clear();
            CampoUsuario.Text = CampoClave.Text = CampoNuevoUsuario.Text = CampoNuevaClave.Text = CampoApodo.Text = "";
            _servidorEnLinea = false;
            _activeMods = null;
            if (_seccion == Seccion.Mods) RenderMods();
            _protocoloDelServidor = "";
            _firmaDeActivas = "";
            DisplayServerProfiles(LauncherPreferences.ReadSavedServers(), next.Id);
            RefrescarFilasDeCuentas();
            RefrescarResumen();
            HabilitarCampos();
            if (next.RunsHere) await Task.Run(Program.AsegurarQueHayServidor);
        }
        finally { ResumeServerActivities(reloadAccounts: true); }
    }
}
