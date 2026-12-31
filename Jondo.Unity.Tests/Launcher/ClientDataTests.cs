using System.Net.Sockets;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>A game that is played with the data of its own client: the server looks for it until it has it, and says how it is.</summary>
public sealed class ClientDataTests
{
    private readonly List<string> _log = [];

    [Fact]
    public void It_is_looked_for_until_it_is_there_and_that_is_said_once()
    {
        string? folder = null;
        var read = new List<string>();
        var data = new ClientData("Wakfu", () => folder, read.Add, _log.Add);
        Assert.Equal(GameData.Off, data.State);

        Assert.False(data.Look());
        Assert.False(data.Look());
        Assert.Equal(GameData.Missing, data.State);
        Assert.Contains("Wakfu", Assert.Single(_log));

        folder = "here";
        Assert.True(data.Look());
        Assert.True(data.Look());
        Assert.Equal(GameData.Ready, data.State);
        Assert.Equal(["here"], read);
    }

    /// <summary>The failure used to be lost, and the server went on with half a world until it was opened again.</summary>
    [Fact]
    public void One_that_cannot_be_read_is_said_and_tried_again()
    {
        bool whole = false;
        var data = new ClientData("Wakfu", () => "here", _ => { if (!whole) throw new FileNotFoundException("no 66.jar"); }, _log.Add);
        Assert.False(data.Look());
        Assert.Equal(GameData.Failed, data.State);
        Assert.Contains("no 66.jar", Assert.Single(_log));

        whole = true;
        Assert.True(data.Look());
        Assert.Equal(GameData.Ready, data.State);
    }

    [Fact]
    public void With_its_ports_taken_by_another_server_it_is_off()
    {
        var data = new ClientData("Dofus 2.07", () => "here", _ => throw new SocketException((int)SocketError.AddressAlreadyInUse), _log.Add);
        Assert.True(data.Look());
        Assert.Equal(GameData.Off, data.State);
    }

    [Fact]
    public void The_launcher_waits_for_what_is_being_read_and_gives_up_on_what_is_not_there()
    {
        var states = new Queue<string>([GameData.Missing, GameData.Loading, GameData.Loading, GameData.Ready]);
        TimeSpan waited = TimeSpan.Zero;
        string At(Func<string> state) => GameData.WaitFor(state, time => waited += time, TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1));

        Assert.Equal(GameData.Ready, At(states.Dequeue));
        Assert.Equal(TimeSpan.FromSeconds(1.5), waited);

        waited = TimeSpan.Zero;
        Assert.Equal(GameData.Missing, At(() => GameData.Missing));
        Assert.Equal(TimeSpan.FromSeconds(15), waited);

        waited = TimeSpan.Zero;
        Assert.Equal("", At(() => ""));
        Assert.Equal(TimeSpan.Zero, waited);
    }

    [Fact]
    public void The_state_is_read_from_what_the_server_says()
    {
        using var status = JsonDocument.Parse("""{"enLinea":true,"datos":{"wakfu":"missing","flash":"ready"}}""");
        Assert.Equal(GameData.Missing, GameData.Of(status.RootElement, GameVersion.Wakfu));
        Assert.Equal(GameData.Ready, GameData.Of(status.RootElement, GameVersion.Flash));
        Assert.Equal("", GameData.Of(status.RootElement, GameVersion.Stable));
        // A server of before, and none at all.
        using var old = JsonDocument.Parse("""{"enLinea":true}""");
        Assert.Equal("", GameData.Of(old.RootElement, GameVersion.Wakfu));
        Assert.Equal("", GameData.Of(null, GameVersion.Wakfu));
    }

    /// <summary>Changing the version closes the server: also for those of the 2.07 client, who are not among the launches.</summary>
    [Fact]
    public void Whoever_plays_the_flash_client_counts_when_the_server_is_to_be_closed()
    {
        using var playing = JsonDocument.Parse("""{"cuentas":[7,8],"clasicos":[8,9]}""");
        LauncherService.RefrescarQuienJuega(playing.RootElement);
        Assert.Equal((2, 3), (LauncherService.ActiveCount, LauncherService.PlayingCount));
        LauncherService.RefrescarQuienJuega(null);
        Assert.Equal(0, LauncherService.PlayingCount);
    }

    [Fact]
    public void What_is_wrong_is_told_in_every_language()
    {
        Language[] all = [Language.Es, Language.En, Language.Fr, Language.Pt, Language.Ru];
        Assert.Equal(all.Length, all.Select(language => GameDataTexts.Missing(language, "Wakfu")).Distinct().Count());
        Assert.Equal(all.Length, all.Select(language => GameDataTexts.Failed(language, "Wakfu", "C:/x")).Distinct().Count());
        Assert.Equal(all.Length, all.Select(language => GameDataTexts.NotHere(language, "Wakfu")).Distinct().Count());
        Assert.Equal(all.Length, all.Select(language => GameDataTexts.Loading(language, "Wakfu")).Distinct().Count());
    }
}
