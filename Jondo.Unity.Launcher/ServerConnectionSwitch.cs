using System;
using SavedServer = Jondo.Unity.Launcher.UI.LauncherPreferences.SavedServer;

namespace Jondo.Unity.Launcher;

internal static class ServerConnectionSwitch
{
    internal static void Apply(SavedServer previous, SavedServer next, Action persist,
        Action<SavedServer> configureRelay, Action<SavedServer> activate)
    {
        if (LauncherService.HasLocallyLaunchedClients)
            throw new InvalidOperationException("Close locally launched game clients before changing servers.");
        try
        {
            configureRelay(next);
            persist();
        }
        catch (Exception changeError)
        {
            try { configureRelay(previous); }
            catch (Exception restoreError)
            {
                throw new AggregateException("Changing servers failed, and the previous relay could not be restored.",
                    changeError, restoreError);
            }
            throw;
        }
        activate(next);
    }
}
