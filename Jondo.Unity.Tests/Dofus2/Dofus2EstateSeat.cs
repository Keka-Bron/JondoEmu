using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Alone: other tests load the client's data again, and these hold on to it.</summary>
[Xunit.CollectionDefinition("Dofus2Estates", DisableParallelization = true)]
public sealed class EstatesCollection;

/// <summary>A character in the 2.07 world over a real socket, without login: what it asks and all it is answered.</summary>
internal sealed class EstateSeat : IDisposable
{
    private static readonly object Gate = new();
    private static bool? _open;
    private static long _last = 8_900_000_000;

    private readonly TcpClient _client = new();
    private readonly TcpClient _server;
    private readonly List<byte> _pending = [];

    public Dofus2Connection Connection { get; }
    public Dofus2Player Player { get; }

    /// <summary>Loads the 2.07 client's data once; false when this machine has no such client.</summary>
    public static bool OpenData()
    {
        lock (Gate)
        {
            if (_open is { } done) return done;
            if (Dofus2Maps.FindClient() is not { } client) return (_open = false).Value;
            Dofus2Log.WarningSink = null; // A finished test's output, which throws.
            DatabaseManager.EnsureAuthDatabase();
            Dofus2Maps.Open(client);
            Dofus2Spells.Open(client);
            Dofus2SpellRows.Register();
            Dofus2Monsters.Open(client);
            Dofus2Dungeons.Open();
            Dofus2Items.Open(client);
            Dofus2Arena.Open(client);
            Dofus2Interactives.Open(client);
            Dofus2EstateData.Open(client);
            Dofus2Quests.Open(client);
            Dofus2Npcs.Open(client);
            Dofus2Shops.Open();
            _open = true;
            return true;
        }
    }

    private EstateSeat(long kamas)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        _client.Connect(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
        _server = listener.AcceptTcpClient();
        listener.Stop();
        long id = Interlocked.Increment(ref _last);
        Forget(id);
        Connection = new Dofus2Connection(_server, "estates") { AccountId = id, AccountNickname = $"Owner{id % 1000}" };
        Player = Dofus2World.Load(Connection, new DbCharacter { Id = id, AccountId = id, Name = $"Tester{id % 1000}", Breed = 8, Level = 100 });
        Connection.Player = Player;
        Dofus2Souls.Set(Player, Dofus2Souls.Most); // The ids start again with every run: one may have died in the last.
        Player.Progress.Kamas = kamas;
        Player.Progress.Save();
    }

    public long Id => Player.Character.Id;

    public static async Task<(EstateSeat Seat, List<NetworkMessage> Shown)> SitAsync(long map, int cell, long kamas = 0)
    {
        var seat = new EstateSeat(kamas);
        return (seat, await seat.GoAsync(map, cell));
    }

    /// <summary>Through the apprenticeship of an order of its city that gives a gift at that level at least.</summary>
    public void Learn(int gift, int level = 5)
    {
        Jondo.Unity.Server.Managers.Quests.Load();
        int quest = Alignments.Index().Ranks.OrderBy(r => r.Value.Rank).First(r => r.Value.Side == Dofus2Alignment.SideOf(Player)
            && Dofus2AlignmentGifts.LevelOf(r.Value.Rank, gift) >= level).Key;
        Dofus2Quests.Finish(Id, quest);
    }

    /// <summary>To a map, asking for it as the client does; answers what the map showed.</summary>
    public async Task<List<NetworkMessage>> GoAsync(long map, int cell)
    {
        await Dofus2World.TeleportAsync(Player, map, cell);
        return await ArriveAsync();
    }

    public Task<List<NetworkMessage>> ArriveAsync() => AskAsync(new MapInformationsRequestMessage { MapId = (uint)Player.MapId });

    public Task<List<NetworkMessage>> UseAsync(int element, int skill) =>
        AskAsync(new InteractiveUseRequestMessage { ElemId = (uint)element, SkillInstanceUid = Dofus2Houses.SkillUid(element, skill) });

    public async Task<List<NetworkMessage>> AskAsync(NetworkMessage message)
    {
        await Dofus2World.HandleAsync(Connection, message);
        return await ReadAsync();
    }

    /// <summary>Everything sent so far, up to a mark of its own.</summary>
    public async Task<List<NetworkMessage>> ReadAsync()
    {
        await Connection.SendAsync(new BasicPongMessage { Quiet = true });
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var all = new List<NetworkMessage>();
        var buffer = new byte[65536];
        while (true)
        {
            var frames = new List<(ushort Id, byte[] Body)>();
            _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
            foreach (var (id, body) in frames)
                if (MessageFraming.Read(id, body) is { } message) all.Add(message);
            if (all.Count > 0 && all[^1] is BasicPongMessage)
            {
                all.RemoveAt(all.Count - 1);
                return all;
            }
            int read = await _client.GetStream().ReadAsync(buffer, limit.Token);
            _pending.AddRange(buffer.AsSpan(0, read).ToArray());
        }
    }

    public Dofus2Item Give(int gid, int quantity = 1) => Dofus2Items.Give(Id, Player.Inventory, gid, quantity)!.Value.Item;

    private static void Forget(long id)
    {
        foreach (var mount in Dofus2MountStore.OfOwner(id).ToList()) Dofus2MountStore.Move(mount, MountPlace.Gone);
        foreach (var item in Dofus2Items.Load(id))
        {
            item.Quantity = 0;
            Dofus2Items.Update(item);
        }
        foreach (var deed in Dofus2HouseStore.OfAccount(id)) Dofus2HouseStore.Remove(deed.HouseId);
        Dofus2EstateDb.Run("DELETE FROM Dofus2HouseVisits WHERE CharacterId = $1;", id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Riders WHERE CharacterId = $1;", id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Quests WHERE CharacterId = $1;", id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Shortcuts WHERE CharacterId = $1;", id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Extras WHERE CharacterId = $1;", id);
        Dofus2EstateDb.Run("DELETE FROM CharacterAlignments WHERE CharacterId = $1;", id);
        Jondo.Unity.Server.Managers.Alignments.Forget(id);
        Dofus2Quests.Forget(id);
    }

    public void Dispose()
    {
        Dofus2World.Leave(Connection);
        Forget(Id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Souls WHERE CharacterId = $1;", Id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Progress WHERE CharacterId = $1;", Id);
        Dofus2EstateDb.Run("DELETE FROM Dofus2Characters WHERE CharacterId = $1;", Id);
        _client.Dispose();
        _server.Dispose();
    }
}

internal static class EstateAnswers
{
    public static T One<T>(this IEnumerable<NetworkMessage> all) where T : NetworkMessage =>
        all.OfType<T>().FirstOrDefault() ?? throw new Xunit.Sdk.XunitException(
            $"Expected {typeof(T).Name}, got: {string.Join(", ", all.Select(m => m is TextInformationMessage t ? $"text {t.MsgType}/{t.MsgId}" : m.GetType().Name))}");

    public static bool Says(this IEnumerable<NetworkMessage> all, uint type, uint id) =>
        all.OfType<TextInformationMessage>().Any(t => t.MsgType == type && t.MsgId == id);
}
