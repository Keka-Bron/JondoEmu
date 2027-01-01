using System.Net.Sockets;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

internal interface IMapInformationBackend
{
    Task CloseWindowsLeftBehindAsync(GameSession session);
    Task RestoreDreamAsync(GameSession session);
    void PrepareAnomaly(long mapId);
    Task SendMarksAsync(GameSession session);
    Task SendActorsAsync(GameSession session, DbCharacter character);
    Task SendFightCountAsync(GameSession session);
    bool IsHavenBag(long mapId);
    Task SendFurnitureAsync(GameSession session);
    Task RestoreRaidStagingsAsync(GameSession session);
    Task RestoreTravelersTowerAsync(GameSession session);
    Task RestoreSeasonAsync(GameSession session);
    Task RestoreAnomalyAsync(GameSession session);
    Task RestoreGargandiasAsync(GameSession session);
    Task RestoreGuildHallAsync(GameSession session);
    int SubAreaOf(long mapId);
    Task<bool> EnterQuestMapAsync(GameSession session, int subAreaId);
    Task StartEntryFightAsync(GameSession session);
    Task EnterAchievementMapAsync(GameSession session, int subAreaId);
    Task EnterConquestMapAsync(GameSession session, int subAreaId);
    Task EnterLingeringRoomAsync(GameSession session);
    Task RestorePhantomAsync(GameSession session);
    Task ShowMapStagingAsync(GameSession session);
    Task PlacePendingBonusItemsAsync(GameSession session);
}

/// <summary>
/// Repeatable roleplay-map information, under the caller's session turn. Entry phase
/// guards and fight readiness routing belong to GameEntryService, before this operation.
/// </summary>
internal sealed class MapInformationService(IMapInformationBackend backend)
{
    internal static MapInformationService Live { get; } = new(new LiveBackend());

    internal async Task SendAsync(GameSession session, DbCharacter character)
    {
        using var context = SessionContext.Push(session);
        await backend.CloseWindowsLeftBehindAsync(session);
        await backend.RestoreDreamAsync(session);
        backend.PrepareAnomaly(session.MapId);

        // Marks must precede actors, including an empty replacement. Sending them
        // after the actor list leaves the client's map quest display incomplete.
        await backend.SendMarksAsync(session);
        await backend.SendActorsAsync(session, character);
        await backend.SendFightCountAsync(session);

        // Furniture and permissions belong between the actors and the modifier
        // event. The modifier is a semantic event, not an actors-complete message.
        if (backend.IsHavenBag(session.MapId))
            await backend.SendFurnitureAsync(session);
        await session.SendAsync(new AreaFightModifierUpdateEvent([]));

        // The client has received the roleplay map snapshot. Replay the quest UI
        // changes earned in combat before any arrival hook can advance them again.
        await QuestStateService.FlushProgressAsync(session);

        // Map loads reset these displays. Keep their restoration in the same order,
        // even when a hook (Gargandias) starts a fight during the map reply.
        await backend.RestoreRaidStagingsAsync(session);
        await backend.RestoreTravelersTowerAsync(session);
        await backend.RestoreSeasonAsync(session);
        await backend.RestoreAnomalyAsync(session);
        await backend.RestoreGargandiasAsync(session);
        await backend.RestoreGuildHallAsync(session);

        // These objectives belong to every map-information reply, not just the
        // once-per-world-entry initialization or the legacy map-load request.
        int subAreaId = backend.SubAreaOf(session.MapId);
        if (await backend.EnterQuestMapAsync(session, subAreaId))
        {
            // The initial actor snapshot precedes the map-arrival objective tick. A
            // quest may reveal/hide an NPC on that *same* map (e.g. the Moguards who
            // return after 1960/13940). Replace the actors once so the player does
            // not have to leave and re-enter to see or talk to that NPC.
            await RefreshActorsAsync(session, character);
        }
        // A fight that waits on the way in (an npc_fights «enter» row, or the next of a written
        // chain) starts once the quests have seen the arrival: the brewery of «De la mano» is
        // discovered (16981) before Sumowa jumps out, or his win waits behind that objective.
        await backend.StartEntryFightAsync(session);
        await backend.EnterAchievementMapAsync(session, subAreaId);
        await backend.EnterConquestMapAsync(session, subAreaId);
        await backend.EnterLingeringRoomAsync(session);
        await backend.RestorePhantomAsync(session);
        await backend.ShowMapStagingAsync(session);
        await backend.PlacePendingBonusItemsAsync(session);
        Managers.MonsterAggression.Arrived(session);
        Console.WriteLine($"[Entry] Actors of map {session.MapId} sent: {character.Name} on cell {session.State.CellId}.");
    }

    /// <summary>
    /// Redraw current contents without replaying arrival hooks, marks, fight counts
    /// or furniture. Quest/admin refresh callers can use this independently of entry.
    /// </summary>
    internal async Task RefreshActorsAsync(GameSession session, DbCharacter character)
    {
        using var context = SessionContext.Push(session);
        await backend.SendActorsAsync(session, character);
        await session.SendAsync(new AreaFightModifierUpdateEvent([]));
    }

    private sealed class LiveBackend : IMapInformationBackend
    {
        public async Task CloseWindowsLeftBehindAsync(GameSession session)
        {
            _ = StreamOf(session);
            await OpenWindows.CloseLeftBehindAsync(session);
            Managers.CharacterSize.OnMapLoading(session.State.CharacterId, session.MapId);
        }

        public Task RestoreDreamAsync(GameSession session) => DreamHandler.OnMapLoadedAsync(session);
        public void PrepareAnomaly(long mapId) => AnomalyHandler.BeforeMapLoaded(mapId);
        public Task SendMarksAsync(GameSession session) => QuestStateService.Live.SendMarksAsync(session, session.MapId, arriving: true);

        public Task SendActorsAsync(GameSession session, DbCharacter character)
            => MapInformationMessages.Live.SendAsync(session, character);

        public Task SendFightCountAsync(GameSession session) => FightHandler.SendFightCountAsync(session, session.MapId);
        public bool IsHavenBag(long mapId) => Managers.Merkasako.IsHavenBag(mapId);
        public Task SendFurnitureAsync(GameSession session) => MerkasakoHandler.SendFurnitureAsync(session);
        public Task RestoreRaidStagingsAsync(GameSession session)
            => Managers.GuildRaidStagings.OnMapLoadedAsync(session);
        public Task RestoreTravelersTowerAsync(GameSession session) => TravelersTowerHandler.OnMapLoadedAsync(session);
        public Task RestoreSeasonAsync(GameSession session) => OsavoraSeasonHandler.OnMapLoadedAsync(session);
        public Task RestoreAnomalyAsync(GameSession session) => AnomalyHandler.OnMapLoadedAsync(session);
        public async Task RestoreGargandiasAsync(GameSession session)
        {
            await GargandiasHandler.OnMapLoadedAsync(StreamOf(session), session.MapId);
        }
        // The next fight of a written chain, back on the map after winning the one before (the
        // Xelorium chest's second ambush), or an ambush on the way in: started during the map
        // reply, as the titan's.
        public Task StartEntryFightAsync(GameSession session)
            => ScriptedFightHandler.OnMapLoadedAsync(session);
        // The guild's hall, and the guild a house of one's own is shared with.
        public async Task RestoreGuildHallAsync(GameSession session)
        {
            await GuildHallHandler.OnMapLoadedAsync(session);
            await HouseHandler.OnMapLoadedAsync(session);
        }
        public int SubAreaOf(long mapId) => MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;
        public async Task<bool> EnterQuestMapAsync(GameSession session, int subAreaId)
        {
            // Quest objectives tick after the first actor snapshot during a map
            // reply. Snapshot only NPC placements with conditional visibility and
            // reissue actors when one appears or disappears on the *same* map.
            // Otherwise players had to leave/re-enter the quarry after objective
            // 1960/13940 to make its veteran Moguards visible for the next fight.
            long enteredMap = session.MapId;
            bool conditional = Managers.Npcs.Of(enteredMap)
                .Any(npc => !string.IsNullOrEmpty(npc.Criterion));
            var previouslyVisible = conditional
                ? Managers.Npcs.OnMap(enteredMap).Select(npc => (npc.ContextualId, npc.NpcId, npc.Cell)).ToHashSet()
                : null;
            // A zone that takes a quest's alterations away as it is entered goes first: the quest
            // then sees the character as he arrives.
            using (SessionContext.Push(session))
                await Managers.FightWinAlterations.OnSubAreaEnteredAsync(session, subAreaId);
            if (Managers.OsatopiaSeason.RefreshOnArrival(session.CharacterId))
                await CharacteristicsMessages.Live.SendAsync(session);
            await Managers.Quests.OnMapEnteredAsync(session, enteredMap, subAreaId);
            if (!conditional || session.MapId != enteredMap || session.State.IsInFight)
                return false;
            var nowVisible = Managers.Npcs.OnMap(enteredMap)
                .Select(npc => (npc.ContextualId, npc.NpcId, npc.Cell)).ToHashSet();
            return !previouslyVisible!.SetEquals(nowVisible);
        }
        public async Task EnterAchievementMapAsync(GameSession session, int subAreaId)
        {
            Managers.PlayTime.OnMap(session.Id, session.MapId);
            await AlterationHandler.RefreshMercenaryAsync(session);
            await Managers.Achievements.OnMapEnteredAsync(session, session.MapId, subAreaId);
        }
        public Task EnterConquestMapAsync(GameSession session, int subAreaId)
            => ConquestHandler.OnMapEnteredAsync(session, subAreaId);
        public async Task EnterLingeringRoomAsync(GameSession session)
        {
            await Managers.LingeringRooms.OnMapEnteredAsync(StreamOf(session), session.CharacterId, session.MapId);
            await DungeonHandler.TellTheWayOutAsync(session);
        }
        public Task RestorePhantomAsync(GameSession session) => PhantomHandler.OnMapLoadedAsync(session);
        public Task ShowMapStagingAsync(GameSession session)
            => Managers.MapStagings.ShowAsync(session, Managers.MapStagings.OnArrival(session.MapId));
        public Task PlacePendingBonusItemsAsync(GameSession session) => BonusItemHandler.PlacePendingAsync(StreamOf(session));

        private static NetworkStream StreamOf(GameSession session)
            => session.Stream ?? throw new InvalidOperationException("Map information requires a connected game session.");
    }
}
