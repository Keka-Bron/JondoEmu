using System.Net.Sockets;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The data a game takes from its player's client, which may come with the server already open: it is looked for until it
/// is there and has been read whole. What went wrong is said once, not at every look.
/// </summary>
internal sealed class ClientData(string game, Func<string?> find, Action<string> read, Action<string> log)
{
    /// <summary>The client is looked for as often as this; the launcher waits for it before it starts the game.</summary>
    internal static readonly TimeSpan LookAgainEvery = TimeSpan.FromSeconds(5);

    private string _said = "";

    /// <summary>What <c>estado</c> tells the launcher (<see cref="GameData"/>).</summary>
    public string State { get; private set; } = GameData.Off;

    /// <returns>Whether there is nothing more to look for.</returns>
    public bool Look()
    {
        if (State == GameData.Ready) return true;
        string? folder = find();
        if (folder is null)
        {
            State = GameData.Missing;
            Say(GameDataTexts.Missing(UI.ServerPreferences.Language, game));
            return false;
        }

        State = GameData.Loading;
        try { read(folder); }
        // Another server of this machine has its ports, and plays that game.
        catch (SocketException e)
        {
            State = GameData.Off;
            Say($"{game} is off here, its ports are taken: {e.SocketErrorCode}");
            return true;
        }
        // Whatever it is, the game stays shut and it is tried again: a file still being written, one that is not there yet.
        catch (Exception e)
        {
            State = GameData.Failed;
            Say(GameDataTexts.Failed(UI.ServerPreferences.Language, game, folder) + $" ({e.GetType().Name}: {e.Message})");
            return false;
        }
        State = GameData.Ready;
        return true;
    }

    public async Task LookUntilReadAsync(Func<bool> wanted)
    {
        // One it cannot read costs some seconds of work every time.
        while (wanted() && !Look()) await Task.Delay(State == GameData.Failed ? 6 * LookAgainEvery : LookAgainEvery);
        if (!wanted()) State = GameData.Off;
    }

    private void Say(string line)
    {
        if (line == _said) return;
        _said = line;
        log(line);
    }
}
