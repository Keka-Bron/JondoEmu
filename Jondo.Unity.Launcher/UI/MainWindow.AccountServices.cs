using System;
using System.Linq;
using Avalonia.Interactivity;
using Jondo.Unity.Launcher.Network;

namespace Jondo.Unity.Launcher.UI;

public partial class MainWindow
{
    private AccountServicesWindow? _accountServicesWindow;

    private async void AlPulsarServiciosCuenta(object? sender, RoutedEventArgs e)
    {
        if (_accountServicesWindow is not null) return;
        var texts = new AccountServicesTexts(_idioma);
        var accounts = _cuentas
            .Where(account => !account.SessionExpired && !string.IsNullOrWhiteSpace(account.Token))
            .OrderByDescending(account => account.Selected)
            .Select(account => new AccountServicesAccount(account.AccountId,
                account.Nickname + " · #" + account.AccountId, account.Token))
            .ToArray();
        if (accounts.Length == 0)
        {
            _seccion = Seccion.Cuentas;
            _modoRegistro = false;
            Recolocar();
            Avisar(texts.NoAccounts);
            return;
        }

        var window = new AccountServicesWindow(_idioma, accounts);
        _accountServicesWindow = window;
        window.NicknameChanged += (accountId, nickname) =>
        {
            var openedAccount = accounts.FirstOrDefault(account => account.AccountId == accountId);
            var current = _cuentas.FirstOrDefault(account => account.AccountId == accountId
                && account.Token == openedAccount?.Token && !account.SessionExpired);
            if (current is null) return;
            current.Nickname = nickname;
            GuardarCuentas();
            RefrescarFilasDeCuentas();
        };
        try
        {
            await window.ShowDialog(this);
            if (window.Changed)
            {
                Ocupado(true);
                try
                {
                    await CargarLosRetratosAsync(ControlClient.Base, _accountsStop.Token);
                    RefrescarFilasDeCuentas();
                    RefrescarResumen();
                }
                finally { Ocupado(false); }
            }
        }
        catch (OperationCanceledException) when (_accountsStop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Program.LogDebug($"[Accounts] Could not refresh account services: {ex.Message}");
            Avisar(texts.Error("service_unavailable"));
        }
        finally { _accountServicesWindow = null; }
    }
}
