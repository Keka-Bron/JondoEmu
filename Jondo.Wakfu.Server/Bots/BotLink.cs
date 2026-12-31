using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>The client's end of a link, for a player that has no client: it says what the game says, in its order.</summary>
internal sealed class BotLink : IDisposable
{
    /// <summary>The part of the server each message is for, as the client marks it.</summary>
    public const byte Dispatch = 8, Choice = 2, World = 3;
    private const byte Connection = 1;

    /// <summary>How long it waits for an answer of the way in.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly ProtocolProfile _profile;
    private readonly TcpClient _socket = new() { NoDelay = true };
    private readonly SemaphoreSlim _saying = new(1, 1);

    private BotLink(ProtocolProfile profile) => _profile = profile;

    /// <summary>Goes through the login with a word of the launcher, and through the ticket, up to the choice of a character.</summary>
    public static async Task<BotLink> EnterAsync(IPEndPoint server, ProtocolProfile profile, string word, CancellationToken stop)
    {
        string ticket;
        using (BotLink door = await ConnectAsync(server, profile, stop))
        {
            using RSA key = RSA.Create();
            long salt = await door.AskKeyAsync(key, Dispatch, stop);
            await door.SayAsync("TokenLogin", Dispatch, new WireWriter().Block(key.Encrypt(new WireWriter().Long(salt).ShortText(word).ToArray(), RSAEncryptionPadding.Pkcs1)));
            Expect(await door.WaitForAsync("DispatchLoginResult", stop));
            await door.SayAsync("ServerListRequest", Dispatch, new WireWriter());
            WireReader servers = await door.WaitForAsync("ServerList", stop);
            servers.Int();                               // how many there are: always this one
            await door.SayAsync("WorldTokenRequest", Dispatch, new WireWriter().Int(servers.Int()).Bool(false));
            WireReader answer = await door.WaitForAsync("WorldTokenResult", stop);
            Expect(answer);
            ticket = answer.LongText();
        }

        BotLink link = await ConnectAsync(server, profile, stop);
        try
        {
            using RSA key = RSA.Create();
            await link.AskKeyAsync(key, Connection, stop);
            await link.SayAsync("WorldLogin", Connection, new WireWriter().LongText(ticket).LongText(""));
            Expect(await link.WaitForAsync("WorldLoginResult", stop));
            await link.WaitForAsync("CharacterList", stop);
            return link;
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    private static void Expect(WireReader answer)
    {
        if (answer.Byte() is not 0 and var code)
            throw new NotLetInException(code);
    }

    private static async Task<BotLink> ConnectAsync(IPEndPoint server, ProtocolProfile profile, CancellationToken stop)
    {
        var link = new BotLink(profile);
        try
        {
            await link._socket.ConnectAsync(server, stop);
            return link;
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    /// <returns>The number to send back with whatever is locked.</returns>
    private async Task<long> AskKeyAsync(RSA key, byte part, CancellationToken stop)
    {
        string[] version = _profile.Version.Split('.');
        await SayAsync("ClientVersion", part, new WireWriter().Byte(int.Parse(version[0])).Short(int.Parse(version[1])).Byte(int.Parse(version[2])).ShortText("-1"));
        await SayAsync("PublicKeyRequest", part, new WireWriter());
        WireReader answer = await WaitForAsync("ServerPublicKey", stop);
        long salt = answer.Long();
        key.ImportSubjectPublicKeyInfo(answer.Rest(), out _);
        return salt;
    }

    public async Task SayAsync(string name, byte part, WireWriter body)
    {
        byte[] frame = Frames.ToServer(_profile.ToServer[name], part, body.ToArray());
        await _saying.WaitAsync();
        try
        {
            await _socket.GetStream().WriteAsync(frame);
        }
        finally
        {
            _saying.Release();
        }
    }

    /// <summary>The next message; null once the server has hung up.</summary>
    public Task<Frame?> HearAsync(CancellationToken stop) => Frames.ReadFromServerAsync(_socket.GetStream(), stop);

    /// <summary>The next message with that name, letting any other go by.</summary>
    public async Task<WireReader> WaitForAsync(string name, CancellationToken stop)
    {
        int wanted = _profile.ToClient[name];
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(stop);
        patience.CancelAfter(Patience);
        try
        {
            while (await HearAsync(patience.Token) is { } heard)
                if (heard.Opcode == wanted)
                    return new WireReader(heard.Body);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new TimeoutException($"no {name} in {Patience.TotalSeconds} seconds");
        }

        throw new EndOfStreamException($"the server hung up before {name}");
    }

    public void Dispose() => _socket.Dispose();
}

/// <summary>The door has said no to a simulated player: what it came with is of no use any more, or never was.</summary>
internal sealed class NotLetInException(int code) : IOException($"it is not let in: {code}");
