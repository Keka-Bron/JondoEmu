using Jondo.Unity.Server.Network;
using Jondo.Unity.Launcher;
using System.Text.Json;
using Thrift;
using Thrift.Protocol;
using Thrift.Transport;
using Thrift.Transport.Client;
using Xunit;
using Zaap;

namespace Jondo.Unity.Server.Tests;

public sealed class NativeZaapTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_availability_is_a_present_boolean_even_when_false(bool available)
    {
        using var bytes = new MemoryStream();
        using var transport = new TStreamTransport(bytes, bytes, new TConfiguration());
        var protocol = new TBinaryProtocol(transport);
        var result = new ZaapService.InternalStructs.updater_isUpdateAvailable_result { Success = available };
        await result.WriteAsync(protocol, CancellationToken.None);
        // Independent Thrift binary encoding: BOOL, field 0, value, STOP.
        Assert.Equal(new byte[] { 2, 0, 0, available ? (byte)1 : (byte)0, 0 }, bytes.ToArray());
        bytes.Position = 0;
        var decoded = new ZaapService.InternalStructs.updater_isUpdateAvailable_result();
        await decoded.ReadAsync(protocol, CancellationToken.None);
        Assert.True(decoded.__isset.success);
        Assert.Equal(available, decoded.Success);
        Assert.Equal(available, decoded.DeepCopy().Success);
    }

    [Fact]
    public async Task A_desktop_notice_asked_of_the_launcher_ends_as_faded_and_not_as_an_unknown_method()
    {
        using var asked = new MemoryStream(); using var answered = new MemoryStream();
        var ask = new TBinaryProtocol(new TStreamTransport(asked, asked, new TConfiguration()));
        var none = CancellationToken.None;
        await ask.WriteMessageBeginAsync(new("addNotification", Thrift.Protocol.Entities.TMessageType.Call, 7), none);
        await ask.WriteFieldBeginAsync(new("gameSession", Thrift.Protocol.Entities.TType.String, 1), none);
        await ask.WriteStringAsync("session", none);
        await ask.WriteFieldBeginAsync(new("notificationParams", Thrift.Protocol.Entities.TType.Struct, 2), none);
        await ask.WriteFieldBeginAsync(new("body", Thrift.Protocol.Entities.TType.String, 2), none);
        await ask.WriteStringAsync("Your turn", none);
        await ask.WriteFieldBeginAsync(new("id", Thrift.Protocol.Entities.TType.String, 1), none);
        await ask.WriteStringAsync("notice-1", none);
        await ask.WriteFieldStopAsync(none); await ask.WriteFieldStopAsync(none);
        await ask.Transport.FlushAsync(none);
        asked.Position = 0;

        var answer = new TBinaryProtocol(new TStreamTransport(answered, answered, new TConfiguration()));
        Assert.True(await ZaapServer.Processor().ProcessAsync(ask, answer, none));
        answered.Position = 0;
        var message = await answer.ReadMessageBeginAsync(none);
        Assert.Equal((Thrift.Protocol.Entities.TMessageType.Reply, 7), (message.Type, message.SeqID));
        Assert.Equal(0, (await answer.ReadFieldBeginAsync(none)).ID);   // success
        Assert.Equal(1, (await answer.ReadFieldBeginAsync(none)).ID);
        Assert.Equal("notice-1", await answer.ReadStringAsync(none));
        Assert.Equal(2, (await answer.ReadFieldBeginAsync(none)).ID);
        Assert.Equal(3, await answer.ReadI32Async(none));                // FADE: a click would bring the window up
    }

    [Fact]
    public async Task Local_emulator_never_requires_an_official_client_update()
        => Assert.False(await new ZaapHandler().updater_isUpdateAvailable("local-session"));

    [Fact]
    public async Task Client_configuration_advertises_local_endpoints_not_public_destinations()
    {
        using var config = JsonDocument.Parse(HaapiServer.RouteHaapi("/config/dofus3.json", "GET", "", 0));
        var root = config.RootElement;
        Assert.Equal($"JMBouftou:127.0.0.1:{ClientPorts.Game}", root.GetProperty("connectionHosts")[0].GetString());
        Assert.Equal(ClientPorts.Chat, root.GetProperty("chatServerPort").GetInt32());
        Assert.Equal(ClientPorts.HaapiUrl + "/json/Ankama/v5/", root.GetProperty("haapiAnkamaUrl").GetString());
        Assert.Equal(ClientPorts.Game, root.GetProperty("login").GetProperty("ports")[0].GetInt32());
        Assert.Contains("{0}", root.GetProperty("avatarUrlFormat").GetString());
        Assert.Equal(ClientPorts.Game.ToString(), await new ZaapHandler().settings_get("", "connectionPort"));
    }
}
