using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Tests;

/// <summary>Says what the real client says, in the order it says it.</summary>
internal sealed class FakeClient : IDisposable
{
    private const byte Dispatch = 8;
    private const byte World = 1;

    private static readonly ProtocolProfile Profile = ProtocolProfile.For("1.94.3");

    private readonly TcpClient _socket = new();

    public static async Task<FakeClient> ConnectAsync(int port)
    {
        var client = new FakeClient();
        await client._socket.ConnectAsync(IPAddress.Loopback, port);
        return client;
    }

    public Stream Stream => _socket.GetStream();

    /// <summary>All it has been told since the test last cleared it.</summary>
    public List<(string Name, byte[] Body)> Heard { get; } = [];

    /// <summary>The name a message has among those heard: several of ours may be the same one of the client.</summary>
    public static string HeardAs(string name) => Profile.ToClient.First(pair => pair.Value == Profile.ToClient[name]).Key;

    /// <summary>Whether it has been told something with somebody in it.</summary>
    public bool HasHeard(string name, long who) =>
        Heard.Any(each => each.Name == name && each.Body.AsSpan().IndexOf(new WireWriter().Long(who).ToArray()) >= 0);

    public Task SayAsync(string name, byte channel, byte[] body) =>
        Stream.WriteAsync(Frames.ToServer(Profile.ToServer[name], channel, body)).AsTask();

    /// <summary>The next message, which has to be the one named; null when the server hung up.</summary>
    public async Task<WireReader?> HearAsync(string name)
    {
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Frame? frame = await Frames.ReadFromServerAsync(Stream, patience.Token);
        if (frame is not { } heard)
            return null;
        Assert.Contains(name, Profile.ToClient.Where(pair => pair.Value == heard.Opcode).Select(pair => pair.Key));
        await ShowAsync(heard);
        return new WireReader(heard.Body);
    }

    /// <summary>The next message with that name, letting any other go by.</summary>
    public Task<WireReader> WaitForAsync(string name) => WaitForAnyAsync(name);

    /// <summary>The next news of the guild and the nation of a character, after whom and how long they are. Its orbs, and other parts of it, come in the same message.</summary>
    public async Task<WireReader> WaitForGuildAsync()
    {
        const byte ofNationAndGuild = 22;
        while (true)
        {
            byte[] heard = (await WaitForAsync("OwnGuild")).Rest();
            if (heard[10] == ofNationAndGuild)
                return new WireReader(heard[10..]);
        }
    }

    /// <summary>Something it has been given: it comes among the changes of the bags, or of what is for quests.</summary>
    public Task<WireReader> WaitForItemAsync() => WaitForAnyAsync("InventoryChanges", "QuestItemChanges", "AccountItemChanged");

    internal async Task<WireReader> WaitForAnyAsync(params string[] names)
    {
        int[] wanted = [.. names.Select(name => (int)Profile.ToClient[name])];
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            while (await Frames.ReadFromServerAsync(Stream, patience.Token) is { } heard)
            {
                await ShowAsync(heard);
                if (wanted.Contains((int)heard.Opcode))
                    return new WireReader(heard.Body);
            }
        }
        catch (OperationCanceledException) when (!ClockWatch.Found.IsEmpty)
        {
            throw new TimeoutException($"no {string.Join(" nor ", names)}; {string.Join("; ", ClockWatch.Found.Distinct())}");
        }

        throw new EndOfStreamException($"the server hung up before {string.Join(" or ", names)}; {string.Join("; ", ClockWatch.Found.Distinct())}");
    }

    /// <summary>Says that it has shown the end of a turn, as the client does by itself.</summary>
    private async Task ShowAsync(Frame heard)
    {
        Heard.Add((Profile.ToClient.First(pair => pair.Value == heard.Opcode).Key, heard.Body));
        if (heard.Opcode == Profile.ToClient["FighterTurnEnd"])
            await SayShownAsync();
    }

    /// <summary>The same for somebody the test does not read from meanwhile.</summary>
    public Task SayShownAsync()
    {
        const byte fight = 3;
        return SayAsync("FightActionGroupEnd", fight, new WireWriter().Int(0).ToArray());
    }

    /// <summary>Clients of the tests that nobody reads show nothing: they are not waited for as long as real ones.</summary>
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void WaitLess() =>
        (Jondo.Wakfu.Server.Fights.Fight.ShowTime, Jondo.Wakfu.Server.Fights.Fight.BuryingTime) = (TimeSpan.FromSeconds(0.5), TimeSpan.Zero);

    /// <summary>Goes through the login and the ticket, up to the screen with the characters.</summary>
    public static async Task<(FakeClient Client, WireReader Characters)> ArriveAsync(int port, string login)
    {
        FakeClient client = await EnterAsync(port, login);
        return (client, await client.WaitForAsync("CharacterList"));
    }

    /// <summary>The same, with all that the server says before its characters still to be heard.</summary>
    public static async Task<FakeClient> EnterAsync(int port, string login)
    {
        string ticket;
        using (FakeClient door = await ConnectAsync(port))
        {
            var (salt, key) = await door.AskKeyAsync();
            await door.SayPasswordAsync(salt, key, login, "");
            await door.HearAsync("DispatchLoginResult");
            await door.SayAsync("ServerListRequest", Dispatch, []);
            WireReader servers = (await door.HearAsync("ServerList"))!;
            Assert.Equal(1, servers.Int());
            int serverId = servers.Int();
            await door.HearAsync("CharacterCounts");
            ticket = await door.AskTicketAsync(serverId);
        }

        FakeClient client = await ConnectAsync(port);
        await client.AskKeyAsync(world: true);
        await client.EnterWorldAsync(ticket);
        return client;
    }

    public async Task<(long Salt, RSA Key)> AskKeyAsync(bool world = false)
    {
        byte channel = world ? World : Dispatch;
        await SayAsync("ClientVersion", channel,
            new WireWriter().Byte(1).Short(94).Byte(3).ShortText("-1").ToArray());
        await SayAsync("PublicKeyRequest", channel, []);
        WireReader answer = (await HearAsync("ServerPublicKey"))!;
        long salt = answer.Long();
        var key = RSA.Create();
        key.ImportSubjectPublicKeyInfo(answer.Rest(), out _);
        return (salt, key);
    }

    public Task SayPasswordAsync(long salt, RSA key, string login, string password) =>
        SayAsync("PasswordLogin", Dispatch, Locked(key,
            new WireWriter().Long(salt).ShortText(login).ShortText(password)));

    public Task SayTokenAsync(long salt, RSA key, string token) =>
        SayAsync("TokenLogin", Dispatch, Locked(key, new WireWriter().Long(salt).ShortText(token)));

    public async Task<string> AskTicketAsync(int serverId)
    {
        await SayAsync("WorldTokenRequest", Dispatch, new WireWriter().Int(serverId).Bool(false).ToArray());
        WireReader answer = (await HearAsync("WorldTokenResult"))!;
        return answer.Byte() == 0 ? answer.LongText() : "";
    }

    /// <summary>What the world said when it came in.</summary>
    internal byte[] Welcome { get; private set; } = [];

    public async Task<WireReader> EnterWorldAsync(string ticket)
    {
        await SayAsync("WorldLogin", World, new WireWriter().LongText(ticket).LongText("").ToArray());
        WireReader answer = (await HearAsync("WorldLoginResult"))!;
        Welcome = answer.Rest();
        return new WireReader(Welcome);
    }

    private static byte[] Locked(RSA key, WireWriter clear) =>
        new WireWriter().Block(key.Encrypt(clear.ToArray(), RSAEncryptionPadding.Pkcs1)).ToArray();

    public void Dispose() => _socket.Dispose();
}
