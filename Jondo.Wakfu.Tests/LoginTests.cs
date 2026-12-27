using System.Collections.Concurrent;
using System.IO.Compression;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;

namespace Jondo.Wakfu.Tests;

public sealed class LoginTests : IAsyncLifetime
{
    private sealed class Accounts : IWakfuAccounts
    {
        private static readonly WakfuAccount Someone = new(7, "someone", "Some One");

        public LoginAnswer ByPassword(string login, string password, string remoteIp) =>
            login == "someone" && password == "pass"
                ? new LoginAnswer(LoginCode.Accepted, Someone)
                : new LoginAnswer(LoginCode.WrongCredentials, null);

        public LoginAnswer ByLauncherToken(string token, string remoteIp) =>
            token == "from-the-launcher"
                ? new LoginAnswer(LoginCode.Accepted, Someone)
                : new LoginAnswer(LoginCode.WrongCredentials, null);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly ConcurrentQueue<string> _log = new();
    private readonly Clock _clock = new();
    private readonly CharacterStore _characters = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new Accounts(), _characters.Storage, _log.Enqueue, _clock);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _characters.Dispose();
    }

    [Fact]
    public void The_default_world_has_illustrations_in_the_installed_client()
    {
        if (MapTests.Client is not { } client)
            return;
        int id = new WakfuSettings().ServerId;
        using ZipArchive ui = ZipFile.OpenRead(Path.Combine(client, "contents", "gui_jar", "gui.jar"));
        void Present(string name) => Assert.True(ui.GetEntry(name) is { Length: > 0 }, name);
        Present($"server/{id}.tga");
        Present($"server/serverTiles/{id}.tga");
        foreach (string size in new[] { "small", "big" })
            foreach (string variant in new[] { "", "-BackgroundOnly", "-BlackAndWhite" })
                Present($"server/background/{size}/{id}{variant}.tga");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(42)]
    public async Task An_explicit_world_id_is_preserved_in_the_list_counts_and_ticket(int id)
    {
        var settings = new WakfuSettings { ServerId = id, Port = 0, ServerName = "Local" };
        await using var server = new WakfuServer(settings, new Accounts(), _characters.Storage, _log.Enqueue, _clock);
        server.Start();
        using FakeClient login = await SignInAsync(server.Port);
        await login.SayAsync("ServerListRequest", 8, []);
        WireReader servers = (await login.HearAsync("ServerList"))!;
        Assert.Equal(1, servers.Int());
        Assert.Equal(id, servers.Int());
        Assert.False(servers.Bool());
        Assert.Equal(settings.ServerName, servers.ShortText());
        servers.Raw(6); // translations, community, second community
        Assert.Equal("127.0.0.1", servers.LongText());
        Assert.Equal(1, servers.Int());
        Assert.Equal(server.Port, servers.Int());
        servers.Raw(6); // access, population and kind
        Assert.Equal(id, servers.Int()); // tile picture
        Assert.Equal(0, servers.Byte()); // flags
        Assert.Equal(1, servers.Int());
        Assert.Equal(id, servers.Int());
        WireReader counts = (await login.HearAsync("CharacterCounts"))!;
        Assert.Equal(1, counts.Byte());
        Assert.Equal(id, counts.Int());
        Assert.NotEmpty(await login.AskTicketAsync(id));
    }

    [Fact]
    public async Task A_password_opens_the_server_list_and_the_world()
    {
        string ticket;
        using (FakeClient login = await SignInAsync())
        {
            await login.SayAsync("ServerListRequest", 8, []);
            WireReader servers = (await login.HearAsync("ServerList"))!;
            Assert.Equal(1, servers.Int());
            int id = servers.Int();
            Assert.Equal(new WakfuSettings().ServerId, id);
            WireReader counts = (await login.HearAsync("CharacterCounts"))!;
            Assert.Equal(1, counts.Byte());
            Assert.Equal(id, counts.Int());
            Assert.Equal(0, counts.Short());
            ticket = await login.AskTicketAsync(id);
        }

        using FakeClient world = await FakeClient.ConnectAsync(_server.Port);
        await world.AskKeyAsync(world: true);
        WireReader entered = await world.EnterWorldAsync(ticket);
        Assert.Equal(0, entered.Byte());
        byte[] account = entered.Raw((ushort)entered.Short());
        Assert.Equal(0, entered.Left);
        Assert.Equal(7, new WireReader(SerialParts.Unpack(account)[0]).Long());
        Assert.Equal(0, (await world.HearAsync("WorldSelectionResult"))!.Byte());
        Assert.Equal(new byte[2], (await world.WaitForAsync("CharacterList")).Rest());
    }

    [Fact]
    public async Task The_launcher_token_signs_in()
    {
        using FakeClient client = await FakeClient.ConnectAsync(_server.Port);
        var (salt, key) = await client.AskKeyAsync();
        await client.SayTokenAsync(salt, key, "from-the-launcher");
        Assert.Equal(LoginCode.Accepted, (await client.HearAsync("DispatchLoginResult"))!.Byte());
    }

    [Theory]
    [InlineData("someone", "wrong", 0)]
    [InlineData("nobody", "pass", 0)]
    [InlineData("someone", "pass", 1)]
    public async Task A_bad_login_or_a_stale_salt_is_refused(string login, string password, long drift)
    {
        using FakeClient client = await FakeClient.ConnectAsync(_server.Port);
        var (salt, key) = await client.AskKeyAsync();
        await client.SayPasswordAsync(salt + drift, key, login, password);
        WireReader answer = (await client.HearAsync("DispatchLoginResult"))!;
        Assert.Equal(LoginCode.WrongCredentials, answer.Byte());
        Assert.False(answer.Bool());
    }

    [Fact]
    public async Task A_ticket_opens_the_world_once()
    {
        string ticket = await TicketAsync();
        Assert.Equal(LoginCode.Accepted, await EnterAsync(ticket));
        Assert.Equal(LoginCode.WrongCredentials, await EnterAsync(ticket));
    }

    [Fact]
    public async Task A_ticket_does_not_last()
    {
        string ticket = await TicketAsync();
        _clock.Now += TimeSpan.FromMinutes(3);
        Assert.Equal(LoginCode.WrongCredentials, await EnterAsync(ticket));
    }

    [Fact]
    public async Task There_is_no_ticket_for_a_server_that_does_not_exist()
    {
        using FakeClient client = await SignInAsync();
        Assert.Equal("", await client.AskTicketAsync(99));
    }

    [Fact]
    public async Task An_encrypted_greeting_is_hung_up_on()
    {
        using FakeClient client = await FakeClient.ConnectAsync(_server.Port);
        await client.Stream.WriteAsync(new byte[] { 0x16, 0x03, 0x01, 0x02, 0x00, 0x01, 0x00, 0x01, 0xFC });
        int read;
        try
        {
            read = await client.Stream.ReadAsync(new byte[1]).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (IOException)
        {
            read = 0;
        }

        Assert.Equal(0, read);
    }

    private const int NobodyKnows = 11111;

    [Fact]
    public async Task A_message_nobody_knows_is_written_down_and_the_link_goes_on()
    {
        using FakeClient client = await FakeClient.ConnectAsync(_server.Port);
        await client.Stream.WriteAsync(Frames.ToServer(NobodyKnows, 3, [1, 2]));
        await client.AskKeyAsync();
        Assert.Contains(_log, line => line.Contains($"{NobodyKnows}"));
    }

    private async Task<FakeClient> SignInAsync(int? port = null)
    {
        FakeClient client = await FakeClient.ConnectAsync(port ?? _server.Port);
        var (salt, key) = await client.AskKeyAsync();
        await client.SayPasswordAsync(salt, key, "someone", "pass");
        Assert.Equal(LoginCode.Accepted, (await client.HearAsync("DispatchLoginResult"))!.Byte());
        return client;
    }

    private async Task<string> TicketAsync()
    {
        using FakeClient client = await SignInAsync();
        return await client.AskTicketAsync(new WakfuSettings().ServerId);
    }

    private async Task<int> EnterAsync(string ticket)
    {
        using FakeClient client = await FakeClient.ConnectAsync(_server.Port);
        await client.AskKeyAsync(world: true);
        return (await client.EnterWorldAsync(ticket)).Byte();
    }
}
