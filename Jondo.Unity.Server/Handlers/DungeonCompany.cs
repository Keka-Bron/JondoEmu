using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>
/// The simulated players of a person's party in the dungeon their leader goes into: they come to the room he is in
/// from wherever they are, and go out when he does.
/// </summary>
/// <remarks>
/// As a player accepts the keeper's «Teletransportar a los miembros del grupo.» and goes in behind. They were left
/// outside: they looked for a way on foot to a door that is on an island nothing leads to on foot, and once
/// at it stopped at a key that nobody sells. The key of whoever leads opens it for them; the level the dungeon asks
/// is the only thing that keeps them out, and the leader is told.
/// </remarks>
internal static class DungeonCompany
{
    /// <summary>The dungeon each one has been left out of already, so that it is said once.</summary>
    private static readonly ConcurrentDictionary<long, int> Told = new();

    /// <summary>
    /// Whether this one's place is settled by the leader's dungeon: moved, or staying where it is for a reason. False
    /// when neither of them is in one, and it follows on foot.
    /// </summary>
    internal static async Task<bool> FollowAsync(GameSession companion, GameSession leader)
    {
        long room = RoomOf(leader);
        var dungeon = DungeonManager.OfRoom(room);
        if (dungeon == null)
        {
            Told.TryRemove(companion.CharacterId, out _);
            if (DungeonManager.OfRoom(companion.MapId) == null) return false;
            using var leaving = await companion.TryEnterTurnAsync(TimeSpan.FromSeconds(5));
            return leaving != null && Together(companion, leader) && await DungeonHandler.LeaveAsync(companion);
        }
        if (companion.MapId == room) return await TakeSlabAsync(companion, leader);

        if (companion.State.CharacterLevel < dungeon.MinLevel
            || ZaapTravelHandler.ClosedToLevel(DatabaseManager.SubAreaOfMap(dungeon.EntranceMapId), companion.State.CharacterLevel))
        {
            if (!Told.TryGetValue(companion.CharacterId, out int told) || told != dungeon.Id)
            {
                Told[companion.CharacterId] = dungeon.Id;
                await leader.SendAsync(InfoMessages.Notice(CommandTexts.Get(leader.State.Language, "dungeon.company_level",
                    (object)(companion.State.CharacterName ?? ""), dungeon.MinLevel)));
            }
            return true;
        }

        using var turn = await companion.TryEnterTurnAsync(TimeSpan.FromSeconds(5));
        if (turn == null || !companion.IsInWorld || !companion.HasTransport || companion.State.IsInFight
            || RoomOf(leader) != room || !Together(companion, leader)) return true;
        if (GuildRaidManager.ClosedFloorNotice(companion.CharacterId, room, companion.State.Language) != null) return true;
        if (await TeleportHandler.ToMapAsync(companion, room, leader.State.CellId) < 0) return true;
        DungeonProgress.SetRoom(companion.CharacterId, dungeon, room);
        return true;
    }

    /// <summary>
    /// In a room whose gates want somebody on each slab (<see cref="RoomGates"/>) it takes one, on whichever side: put
    /// there as it is put in the room. False where there is none for it, and it stands beside the leader.
    /// </summary>
    private static async Task<bool> TakeSlabAsync(GameSession companion, GameSession leader)
    {
        long room = companion.MapId;
        int slab = RoomGates.SlabFor(room, companion.CharacterId);
        if (slab < 0) return false;
        if (slab == companion.State.CellId) return true;
        using (var turn = await companion.TryEnterTurnAsync(TimeSpan.FromSeconds(5)))
            if (turn == null || !companion.IsInWorld || companion.State.IsInFight || companion.MapId != room || leader.MapId != room
                || !Together(companion, leader) || await TeleportHandler.ToMapAsync(companion, room, slab) < 0) return true;
        await PlateGates.SteppedAsync(room, companion.State.CellId);
        return true;
    }

    /// <summary>To the door the leader called it to, once it is free; false when he is there no more.</summary>
    internal static async Task<bool> ComeToDoorAsync(GameSession companion, GameSession leader, long door)
    {
        if (leader.MapId != door || companion.MapId == door) return false;
        using var turn = await companion.TryEnterTurnAsync(TimeSpan.FromSeconds(5));
        return turn != null && companion.IsInWorld && !companion.State.IsInFight && leader.MapId == door && Together(companion, leader)
            && await TeleportHandler.ToMapAsync(companion, door, leader.State.CellId) >= 0;
    }

    /// <summary>Whether a fight of its own keeps it from a leader who is in a dungeon already.</summary>
    internal static bool IsMissed(GameSession companion, GameSession leader)
        => companion.State.IsInFight && DungeonManager.OfRoom(RoomOf(leader)) is { } dungeon
           && companion.State.CharacterLevel >= dungeon.MinLevel
           && FightHandler.FightOf(companion.CharacterId) is { } fight && !dungeon.Rooms.Contains(fight.RoleplayMapId);

    /// <summary>The room he is in, also while he fights on a board of its own.</summary>
    private static long RoomOf(GameSession leader) => FightHandler.FightOf(leader.CharacterId)?.RoleplayMapId is > 0 and var room ? room : leader.MapId;

    private static bool Together(GameSession one, GameSession other)
        => Parties.Of(one.CharacterId) is { } party && Parties.Of(other.CharacterId) == party
           && Parties.IsInParty(one.CharacterId) && Parties.IsInParty(other.CharacterId);
}
