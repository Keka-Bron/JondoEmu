using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroesAiControlTests
{
    private static JsonDocument Ask(HeroesAiTestWorld world, string route, object body, int expected = 200)
    {
        var response = ControlApi.Responder("/api/heroes/" + route, "POST", JsonSerializer.Serialize(body),
            "", world.Catalog, world.Routes);
        Assert.NotNull(response);
        Assert.Equal(expected, response.Value.Codigo);
        return JsonDocument.Parse(response.Value.Json);
    }

    private static void Error(HeroesAiTestWorld world, object body, int status, string error)
    {
        using var reply = Ask(world, "ai-play", body, status);
        Assert.Equal(error, reply.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Toggle_uses_native_authentication_strict_boolean_and_current_master()
    {
        await using var world = await HeroesAiTestWorld.Open(12, 2);
        long master = world.Pipe.Session.CharacterId;
        long stranger = world.AddForeign();
        Error(world, new { enabled = true, masterId = master }, 401, "sesion");
        Error(world, new { token = "not-a-session", enabled = true, masterId = master }, 401, "sesion");

        string offline = Guid.NewGuid().ToString("N");
        ClientLaunchRegistry.RegisterToken(world.Account + 100_000, offline);
        Error(world, new { token = offline, enabled = true, masterId = master }, 409, "world");

        foreach (object? bad in new object?[] { null, 0, 1, "true", "false", new object[] { true }, new { value = true } })
            Error(world, new { token = world.Token, masterId = master, enabled = bad }, 400, "request");
        Error(world, new { token = world.Token, masterId = master }, 400, "request");
        Error(world, new { token = world.Token, enabled = true }, 400, "request");
        foreach (object? bad in new object?[] { null, master.ToString(), true, 1.5, new[] { master } })
            Error(world, new { token = world.Token, masterId = bad, enabled = true }, 400, "request");

        Error(world, new { token = world.Token, masterId = stranger, enabled = true }, 409, "master");
        Error(world, new { token = world.Token, masterId = world.Heroes[0], enabled = true }, 409, "master");
        Error(world, new { token = world.Token, accountId = world.Account + 1, masterId = stranger, enabled = true }, 409, "master");
        Assert.False(world.Groups.AiPlayEnabled(world.Account));

        long otherAccount = world.OwnerOf(stranger);
        await using (var other = await ClientPipe.OpenAsync(otherAccount, stranger, HeroesAiTestWorld.Map + 1, "QaAi-Foreign"))
        {
            string otherToken = Guid.NewGuid().ToString("N");
            ClientLaunchRegistry.RegisterToken(otherAccount, otherToken);
            Error(world, new { token = otherToken, masterId = master, enabled = true, accountId = world.Account }, 409, "master");
            using var ownToggle = Ask(world, "ai-play", new { token = otherToken, masterId = stranger, enabled = true });
            Assert.True(world.Groups.AiPlayEnabled(otherAccount));
            Assert.False(world.Groups.AiPlayEnabled(world.Account));
            using var ownOff = Ask(world, "ai-play", new { token = otherToken, masterId = stranger, enabled = false });
        }

        using var reply = Ask(world, "ai-play", new { token = world.Token, masterId = master, enabled = true });
        Assert.True(reply.RootElement.GetProperty("aiPlayEnabled").GetBoolean());
        Assert.True(world.Groups.AiPlayEnabled(world.Account));
        Assert.False(world.Groups.AiPlayEnabled(world.Account + 100_000));

        using var disabled = Ask(world, "ai-play", new { token = world.Token, masterId = master, enabled = false });
        Assert.False(disabled.RootElement.GetProperty("aiPlayEnabled").GetBoolean());
    }

    [Fact]
    public async Task List_reports_capability_and_account_preference_and_missing_package_has_no_route()
    {
        await using var world = await HeroesAiTestWorld.Open(12, 2);
        using (var list = Ask(world, "list", new { token = world.Token }))
        {
            Assert.True(list.RootElement.GetProperty("aiPlayAvailable").GetBoolean());
            Assert.False(list.RootElement.GetProperty("aiPlayEnabled").GetBoolean());
        }
        Assert.False(world.Groups.AiPlayEnabled(world.Account + 1_000_000));
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        using (var list = Ask(world, "list", new { token = world.Token }))
            Assert.True(list.RootElement.GetProperty("aiPlayEnabled").GetBoolean());

        var missing = ControlApi.Responder("/api/heroes/ai-play", "POST",
            JsonSerializer.Serialize(new { token = world.Token, masterId = world.OriginalMaster, enabled = true }),
            "", world.Catalog, null);
        Assert.NotNull(missing);
        Assert.Equal(404, missing.Value.Codigo);
        Assert.Equal("ruta", JsonDocument.Parse(missing.Value.Json).RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Only_connected_companions_are_eligible_and_autopass_takes_priority()
    {
        await using var world = await HeroesAiTestWorld.Open(12, 2);
        long master = world.OriginalMaster;
        long hero = world.Heroes[0];
        long stranger = world.AddForeign();

        Assert.False(world.Groups.ShouldPlayAutomatically(master));
        Assert.False(world.Groups.ShouldPlayAutomatically(hero));
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        Assert.False(world.Groups.ShouldPlayAutomatically(master));
        Assert.True(world.Groups.ShouldPlayAutomatically(hero));
        Assert.False(world.Groups.ShouldPlayAutomatically(stranger));
        Assert.NotEqual("ok", world.Groups.SetAiPlay(world.Groups.Find(hero)!.Session, false));
        Assert.True(world.Groups.AiPlayEnabled(world.Account));

        Assert.True(world.Groups.SetAutoPass(master, hero, true));
        Assert.True(world.Groups.ShouldPassTurn(hero));
        Assert.False(world.Groups.ShouldPlayAutomatically(hero));
        Assert.True(world.Groups.SetAutoPass(master, hero, false));
        Assert.True(world.Groups.ShouldPlayAutomatically(hero));

        Assert.True(world.Groups.Disconnect(master, hero));
        Assert.False(world.Groups.ShouldPlayAutomatically(hero));
        Assert.Equal("ok", world.Groups.Connect(world.Pipe.Session, hero));
        Assert.True(world.Groups.ShouldPlayAutomatically(hero));
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, false));
        Assert.False(world.Groups.ShouldPlayAutomatically(hero));
        Assert.False(world.Groups.ShouldPassTurn(hero));
    }

    [Fact]
    public async Task Preference_survives_switch_reload_and_reconnection_without_automating_the_new_master()
    {
        await using var world = await HeroesAiTestWorld.Open(12, 2);
        long oldMaster = world.OriginalMaster;
        long newMaster = world.Heroes[0];
        long otherHero = world.Heroes[1];
        Assert.Equal("ok", world.Groups.SetAiPlay(world.Pipe.Session, true));
        Assert.Equal("ok", await world.Groups.SwitchAsync(world.Pipe.Session, newMaster));
        Assert.Equal(newMaster, world.Pipe.Session.CharacterId);
        Assert.True(world.Groups.AiPlayEnabled(world.Account));
        Assert.False(world.Groups.ShouldPlayAutomatically(newMaster));
        Assert.True(world.Groups.ShouldPlayAutomatically(oldMaster));
        Assert.True(world.Groups.ShouldPlayAutomatically(otherHero));
        Error(world, new { token = world.Token, masterId = oldMaster, enabled = false }, 409, "master");
        Assert.True(world.Groups.AiPlayEnabled(world.Account));

        world.ReloadPackage();
        Assert.True(world.Groups.AiPlayEnabled(world.Account));
        Assert.False(world.Groups.ShouldPlayAutomatically(newMaster));
        Assert.False(world.Groups.ShouldPlayAutomatically(oldMaster));
        Assert.Equal("ok", world.Groups.Connect(world.Pipe.Session, oldMaster));
        Assert.True(world.Groups.ShouldPlayAutomatically(oldMaster));

        await SessionTeardown.LeaveAsync(world.Pipe.Session, "isolated AI reconnect test");
        Assert.False(world.Groups.ShouldPlayAutomatically(oldMaster));
        await using var back = await ClientPipe.OpenAsync(world.Account, newMaster, HeroesAiTestWorld.Map, "QaAi-Back");
        world.Groups.Regroup(back.Session);
        Assert.True(world.Groups.AiPlayEnabled(world.Account));
        Assert.False(world.Groups.ShouldPlayAutomatically(newMaster));
        Assert.True(world.Groups.ShouldPlayAutomatically(oldMaster));
        Assert.Equal("ok", world.Groups.SetAiPlay(back.Session, false));
        world.Groups.DisconnectAll(newMaster);
    }
}
