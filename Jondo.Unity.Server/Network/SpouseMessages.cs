using System.Runtime.CompilerServices;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class SpouseMessages
{
    private sealed record Follow(long Owner, long Partner);
    private static readonly ConditionalWeakTable<GameSession, Follow> Following = new();

    private static bool Tracks(GameSession session, long id)
        => Following.TryGetValue(session, out var link) && link.Owner == session.CharacterId && link.Partner == id;

    internal static async Task ClearAsync(GameSession session)
    {
        if (Following.Remove(session))
            await session.SendAsync(new CompassResetEvent(CompassType.Spouse, CompassType.Spouse));
    }

    internal static async Task FollowAsync(GameSession session, bool enabled)
    {
        long id = Marriages.SpouseOf(session.CharacterId);
        if (!enabled || id == 0 || SessionRegistry.FindByCharacter(id) is not { IsInWorld: true } other)
            await ClearAsync(session);
        else
        {
            Following.AddOrUpdate(session, new(session.CharacterId, id));
            await PointAsync(session, other);
        }
        await SendAsync(session);
    }

    private static Task PointAsync(GameSession session, GameSession other)
    {
        var map = MapManager.GetMapInfo(other.MapId);
        return map == null || !MapManager.OnTheWorldMap(other.MapId) ? ClearAsync(session)
            : session.SendAsync(CompassItemHandler.PointAt(map.PosX, map.PosY, CompassType.Spouse));
    }

    internal static async Task MovedAsync(GameSession other)
    {
        foreach (var pair in Following)
        {
            if (pair.Value.Partner != other.CharacterId || !pair.Key.IsInWorld || !Tracks(pair.Key, other.CharacterId)) continue;
            if (Marriages.SpouseOf(other.CharacterId) == pair.Key.CharacterId)
                await PointAsync(pair.Key, other);
            else await ClearAsync(pair.Key);
        }
    }

    // MapInformationFlags.CapabilityAllowTeleportFrom and CapabilityAllowTeleportTo in 3.6.
    internal static bool WithinReach(MapInfo from, MapInfo to)
        => from.MapId != to.MapId && from.Outdoor && to.Outdoor
        && (from.Flags & 8) != 0 && (to.Flags & 4) != 0
        && from.WorldMap > 0 && from.WorldMap == to.WorldMap
        && Math.Abs(from.PosX - to.PosX) + Math.Abs(from.PosY - to.PosY) < 20;

    private static bool Available(GameSession s) => s.IsInWorld && SessionRegistry.StandsOnTheMap(s)
        && s.State.PendingMovementCellId < 0 && !Phantoms.Is(s.CharacterId)
        && DungeonManager.OfRoom(s.MapId) == null && !Merkasako.IsHavenBag(s.MapId)
        && MapManager.OnTheWorldMap(s.MapId);

    internal static async Task JoinAsync(GameSession session)
    {
        long id = Marriages.SpouseOf(session.CharacterId);
        if (id > 0 && SessionRegistry.FindByCharacter(id) is { } other && Available(session) && Available(other)
            && MapManager.GetMapInfo(session.MapId) is { } from && MapManager.GetMapInfo(other.MapId) is { } to
            && WithinReach(from, to) && MapManager.WalkableCells.TryGetValue(to.MapId, out var cells))
        {
            var taken = SessionRegistry.OnMap(to.MapId).Select(p => p.State.CellId).Concat(Npcs.CellsOn(to.MapId)).ToHashSet();
            int cell = cells.FirstOrDefault(c => !taken.Contains(c)
                && Jondo.Unity.World.Maps.MapGeometry.Distance(other.State.CellId, c) == 1, -1);
            if (cell >= 0)
            {
                await TeleportHandler.ToMapAsync(session, to.MapId, cell);
                return;
            }
        }
        await session.SendAsync(InfoMessages.Notice(session.State.Language switch
        {
            "fr" => "Impossible de rejoindre votre conjoint pour le moment.",
            "es" => "No puedes reunirte con tu pareja en este momento.",
            "pt" => "Você não pode se juntar ao seu cônjuge agora.",
            "ru" => "Сейчас вы не можете переместиться к супругу или супруге.",
            _ => "You cannot join your spouse right now."
        }));
    }

    internal static async Task SendAsync(GameSession session)
    {
        long id = Marriages.SpouseOf(session.CharacterId);
        if (id == 0 || DatabaseManager.GetCharacterById(id) is not { } character) return;
        var other = SessionRegistry.FindByCharacter(id);
        var guild = GuildStore.GuildOf(id);
        var alliance = AllianceStore.AllianceOf(id);
        var online = other is { IsInWorld: true }
            ? new SpouseOnlineInformation(MapManager.GetMapInfo(other.MapId)?.SubAreaId ?? 0,
                Tracks(session, id), Alignments.Of(id).Grade, other.MapId, other.State.IsInFight)
            : null;
        await session.SendAsync(new SpouseInformationEvent((Alignment)Alignments.Of(id).Side, online, character.Name,
            CharacterLookBuilder.Build(other, character), character.Breed, (Gender)character.Sex, id,
            alliance == null ? null : MapActorMessages.Alliance(alliance), character.Level, character.AccountId,
            guild == null ? null : GuildStateMessages.Information(guild)));
    }
}
