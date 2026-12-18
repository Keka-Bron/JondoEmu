using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Jondo.Unity.Launcher.UI.Widgets;
using SavedServer = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServer;

namespace Jondo.Unity.Launcher.UI;

public sealed partial class MainWindow
{
    internal sealed class ServerAvailability : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public bool Checking { get; private set; }
        public bool Online { get; private set; }
        public bool HasResult { get; private set; }

        internal void Set(bool checking, bool? online = null)
        {
            Checking = checking;
            Online = online == true;
            HasResult = online.HasValue;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    private readonly Dictionary<string, ServerAvailability> _serverAvailability = new();
    private CancellationTokenSource? _serverProbeStop;

    internal ServerAvailability AvailabilityOf(string id) => _serverAvailability[id];

    private void PrepareServerSelector()
    {
        ServerProfileSelector.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ServerProfileSelector.Styles.Add(new Style(selector => selector.OfType<ComboBoxItem>())
        {
            Setters = { new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) },
        });
        ServerProfileSelector.ItemTemplate = new FuncDataTemplate<SavedServer>((server, _) =>
        {
            if (server == null) return new TextBlock();
            var status = _serverAvailability[server.Id];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinWidth = 210 };
            row.Children.Add(new TextBlock
            {
                Text = server.Name, TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            });
            var indicator = new Grid { Width = 18, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(indicator, 1);
            var loading = new ProgressBar { IsIndeterminate = true, Width = 18, Height = 4 };
            loading.Bind(IsVisibleProperty, new Binding(nameof(ServerAvailability.Checking)) { Source = status });
            var dot = new StatusDot { Width = 16, Height = 16 };
            dot.Bind(StatusDot.OnlineProperty, new Binding(nameof(ServerAvailability.Online)) { Source = status });
            dot.Bind(IsVisibleProperty, new Binding(nameof(ServerAvailability.HasResult)) { Source = status });
            indicator.Children.Add(loading);
            indicator.Children.Add(dot);
            row.Children.Add(indicator);
            ToolTip.SetTip(row, server.Ports.HaapiUri(server.Host).GetLeftPart(UriPartial.Authority));
            return row;
        });
    }

    private void ResetServerAvailability(IReadOnlyList<SavedServer> servers)
    {
        _serverProbeStop?.Cancel();
        _serverAvailability.Clear();
        foreach (var server in servers) _serverAvailability.Add(server.Id, new ServerAvailability());
    }

    private async void OnServerDropdownOpened(object? sender, EventArgs e)
        => await ProbeSavedServersAsync((server, cancel) =>
            Network.ControlClient.ProbeAsync(server.Ports.HaapiUri(server.Host), cancel));

    private void OnServerDropdownClosed(object? sender, EventArgs e) => _serverProbeStop?.Cancel();

    internal async Task ProbeSavedServersAsync(Func<SavedServer, CancellationToken, Task<bool>> probe)
    {
        _serverProbeStop?.Cancel();
        if (_windowClosed || _savedServers == null) return;
        using var source = new CancellationTokenSource();
        _serverProbeStop = source;
        using var slots = new SemaphoreSlim(4);
        var servers = _savedServers.Servers.ToArray();
        foreach (var server in servers) _serverAvailability[server.Id].Set(checking: true);
        try { await Task.WhenAll(servers.Select(CheckAsync)); }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_serverProbeStop, source))
            {
                foreach (var status in _serverAvailability.Values.Where(status => status.Checking))
                    status.Set(checking: false);
                _serverProbeStop = null;
            }
        }

        async Task CheckAsync(SavedServer server)
        {
            await slots.WaitAsync(source.Token);
            try
            {
                bool online;
                try { online = await probe(server, source.Token); }
                catch (OperationCanceledException) when (source.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Launcher] Server availability check failed for {server.Host}: {ex.Message}");
                    online = false;
                }
                if (!source.IsCancellationRequested && ReferenceEquals(_serverProbeStop, source))
                    _serverAvailability[server.Id].Set(checking: false, online);
            }
            finally { slots.Release(); }
        }
    }
}
