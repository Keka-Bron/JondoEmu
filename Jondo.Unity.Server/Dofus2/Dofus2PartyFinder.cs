using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The dungeon party finder: who looks for people to go into which dungeon, and who is reading a dungeon's list.
/// </summary>
internal static class Dofus2PartyFinder
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Dofus2Player, HashSet<int>> Looking = [];
    private static readonly Dictionary<Dofus2Player, int> Reading = [];

    public static bool Handles(NetworkMessage message) => message is DungeonPartyFinderAvailableDungeonsRequestMessage
        or DungeonPartyFinderListenRequestMessage or DungeonPartyFinderRegisterRequestMessage;

    public static Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        DungeonPartyFinderAvailableDungeonsRequestMessage => player.Connection.SendAsync(new DungeonPartyFinderAvailableDungeonsMessage
            { DungeonIds = Dofus2Dungeons.All.Select(d => (uint)d.Id).Order().ToList() }),
        DungeonPartyFinderListenRequestMessage listen => ListenAsync(player, (int)listen.DungeonId),
        DungeonPartyFinderRegisterRequestMessage register => RegisterAsync(player, register.DungeonIds.Select(d => (int)d).ToHashSet()),
        _ => Task.CompletedTask,
    };

    private static Task ListenAsync(Dofus2Player player, int dungeonId)
    {
        if (Dofus2Dungeons.Get(dungeonId) is null)
        {
            lock (Gate) Reading.Remove(player);
            return player.Connection.SendAsync(new DungeonPartyFinderListenErrorMessage { DungeonId = (uint)Math.Max(0, dungeonId) });
        }
        List<DungeonPartyFinderPlayer> players;
        lock (Gate)
        {
            Reading[player] = dungeonId;
            players = Looking.Where(l => l.Value.Contains(dungeonId)).Select(l => LineOf(l.Key)).ToList();
        }
        return player.Connection.SendAsync(new DungeonPartyFinderRoomContentMessage { DungeonId = (uint)dungeonId, Players = players });
    }

    /// <summary>The dungeons one looks for people for; none at all, and one looks no more.</summary>
    private static async Task RegisterAsync(Dofus2Player player, HashSet<int> dungeons)
    {
        if (dungeons.Any(d => Dofus2Dungeons.Get(d) is null))
        {
            await player.Connection.SendAsync(new DungeonPartyFinderRegisterErrorMessage());
            return;
        }
        await player.Connection.SendAsync(new DungeonPartyFinderRegisterSuccessMessage { DungeonIds = dungeons.Select(d => (uint)d).ToList() });
        await ChangeAsync(player, dungeons);
    }

    private static Task ChangeAsync(Dofus2Player player, HashSet<int> dungeons)
    {
        var sends = new List<(Dofus2Player To, NetworkMessage Message)>();
        lock (Gate)
        {
            var before = Looking.GetValueOrDefault(player) ?? [];
            if (dungeons.Count == 0) Looking.Remove(player);
            else Looking[player] = dungeons;
            foreach (var (reader, dungeonId) in Reading)
            {
                bool was = before.Contains(dungeonId), now = dungeons.Contains(dungeonId);
                if (was == now) continue;
                sends.Add((reader, new DungeonPartyFinderRoomContentUpdateMessage
                {
                    DungeonId = (uint)dungeonId, AddedPlayers = now ? [LineOf(player)] : [],
                    RemovedPlayersIds = was ? [(uint)player.ActorId] : [],
                }));
            }
        }
        return Task.WhenAll(sends.Select(s => s.To.Connection.SendAsync(s.Message)));
    }

    public static Task Forget(Dofus2Player player)
    {
        lock (Gate) Reading.Remove(player);
        return ChangeAsync(player, []);
    }

    private static DungeonPartyFinderPlayer LineOf(Dofus2Player player) => new()
    {
        PlayerId = (uint)player.ActorId, PlayerName = player.Character.Name, Breed = player.Character.Breed,
        Sex = player.Character.Sex == 1, Level = (uint)player.Level,
    };
}
