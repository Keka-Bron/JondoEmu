using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

// What is told to the whole server would be heard by the characters of the other tests.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class Dofus2MsgsCollection
{
    public const string Name = "dofus2 msgs";
}

/// <summary>A character of a new account in the 2.07 world over a real socket, and everything its client has been sent.</summary>
internal sealed class MsgsSeat : IDisposable
{
    private readonly TcpClient _client = new();
    private readonly List<byte> _pending = [];

    public Dofus2Player Player { get; }
    public string Name => Player.Character.Name;
    public long Account => Player.Connection.AccountId;
    public int Id => (int)Player.ActorId;

    /// <summary>Lower case letters nobody else has.</summary>
    public static string Letters(int count = 9) =>
        string.Concat(Enumerable.Range(0, count).Select(_ => (char)('a' + RandomNumberGenerator.GetInt32(26))));

    public static (long Id, string Login, string Password) NewAccount(int role = -1)
    {
        string tail = Letters(), password = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        Assert.True(DatabaseManager.RegisterNewAccount("m" + tail, password, "k" + tail, "127.0.0.1", out var error), error);
        if (role >= 0) DatabaseManager.SetAccountRole("m" + tail, role, out _);
        return (DatabaseManager.AccountIdOfNickname("k" + tail), "m" + tail, password);
    }

    public static long NewCharacter(long account)
    {
        string name = Letters();
        var start = Dofus2World.StartPosition;
        long id = DatabaseManager.CreateCharacter(account, Dofus2Settings.CharacterServerId, char.ToUpperInvariant(name[0]) + name[1..],
            8, 0, 0, [-1, -1, -1, -1, -1], start.MapId, 1, 0, 0, [], start.CellId);
        Assert.NotEqual(0, id);
        return id;
    }

    /// <summary>In the world on that map (0: where characters start), with nothing left to read.</summary>
    public static async Task<MsgsSeat> ComeAsync(long map = 0, int role = -1, long character = 0, bool enter = true)
    {
        long account = character > 0 ? DatabaseManager.GetCharacterById(character)!.AccountId : NewAccount(role).Id;
        if (character == 0) character = NewCharacter(account);
        var seat = new MsgsSeat(account, character);
        if (map > 0) (seat.Player.MapId, seat.Player.CellId) = (map, Dofus2Maps.NearestWalkable(map, 300));
        if (!enter) return seat;
        await seat.EnterAsync();
        await seat.HeardAsync();
        return seat;
    }

    private MsgsSeat(long account, long character)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        var connection = new Dofus2Connection(listener.AcceptTcpClient(), "test") { AccountId = account, AccountNickname = $"k{account}" };
        listener.Stop();
        Player = connection.Player = Dofus2World.Load(connection, DatabaseManager.GetCharacterById(character)!);
    }

    public async Task EnterAsync()
    {
        await Dofus2World.HandleAsync(Player.Connection, new GameContextCreateRequestMessage());
        await Dofus2World.HandleAsync(Player.Connection, new MapInformationsRequestMessage { MapId = (uint)Player.MapId });
    }

    /// <summary>Sends that, and answers all the client has been sent since it last read.</summary>
    public async Task<List<NetworkMessage>> DoAsync(NetworkMessage message)
    {
        await Dofus2World.HandleAsync(Player.Connection, message);
        return await HeardAsync();
    }

    public async Task<List<NetworkMessage>> HeardAsync()
    {
        const string end = "end of what was sent";
        await Player.Connection.SendAsync(new BasicWhoIsNoMatchMessage { Search = end });
        var heard = await ReadAsync(h => h.LastOrDefault() is BasicWhoIsNoMatchMessage { Search: end });
        return heard[..^1];
    }

    /// <summary>What came until the server hung up.</summary>
    public Task<List<NetworkMessage>> LastWordsAsync() => ReadAsync(_ => false);

    private async Task<List<NetworkMessage>> ReadAsync(Func<List<NetworkMessage>, bool> done)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var heard = new List<NetworkMessage>();
        var buffer = new byte[65536];
        while (!done(heard))
        {
            int read;
            try { read = await _client.GetStream().ReadAsync(buffer, limit.Token); }
            catch (System.IO.IOException) { return heard; }
            if (read == 0) return heard;
            _pending.AddRange(buffer.AsSpan(0, read).ToArray());
            var frames = new List<(ushort Id, byte[] Body)>();
            _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
            heard.AddRange(frames.Select(f => MessageFraming.Read(f.Id, f.Body)).OfType<NetworkMessage>());
        }
        return heard;
    }

    public void Dispose()
    {
        if (Dofus2World.Online.Contains(Player)) Dofus2World.Leave(Player.Connection);
        Player.Connection.Close();
        _client.Dispose();
    }
}
