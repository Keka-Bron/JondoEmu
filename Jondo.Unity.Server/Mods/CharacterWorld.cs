using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Mods;

internal sealed partial class CharacterWorld : ICharacterWorld, ICompanionWorld, IPartyWorld, IMovementWorld, IHarvestWorld, IQuestWorld, ICompanionFightAutomation
{
    public ICharacterSession? FindSelectedSession(long accountId) => ControlApi.InTheWorld(accountId);

    public bool OwnsCharacter(ICharacterSession master, long characterId)
        => DatabaseManager.CharacterBelongsToAccount(characterId, master.AccountId);

    public bool IsClientOnline(long characterId) => SessionRegistry.FindByCharacter(characterId) != null;

    public ICharacterSession? LoadFollower(ICharacterSession master, long characterId)
    {
        var owner = (GameSession)master;
        var session = GameSession.SinSocket();
        session.BindAccount(owner.AccountId, owner.ServerId, owner.State.Language);
        using var context = SessionContext.Push(session);
        return CharacterSelectionHandler.LoadForCompanion(characterId) ? session : null;
    }

    public void SaveFollower(ICharacterSession follower)
    {
        var session = (GameSession)follower;
        using var context = SessionContext.Push(session);
        session.State.IsInFight = false;
        DatabaseManager.SaveCurrentCharacter();
    }

    public void NotifyPresence(long characterId)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await GuildHandler.TellConnectionAsync(characterId, SessionRegistry.IsOnline(characterId));
                await AllianceHandler.NotifyCharacterConnectionAsync(characterId);
            }
            catch (Exception ex) { Program.LogDebug($"[Character world] {characterId}'s guild and alliance not told: {ex.Message}"); }
        });
    }

    public async Task SaveAndRemoveActorAsync(ICharacterSession master, bool reloadMap)
    {
        var session = (GameSession)master;
        using var context = SessionContext.Push(session);
        // A harvest belongs to the one who leaves: it ends here, or the next one inherits it.
        await GatheringHandler.StopAsync(session);
        DatabaseManager.SaveCurrentCharacter();
        await MapPresenceService.Live.RemoveAsync(session.Map, session.CharacterId, reloadMap ? session.Id : Guid.Empty);
    }

    public async Task<bool> SwitchCharacterAsync(ICharacterSession master, long characterId, CharacterPosition position, bool reload)
    {
        var session = (GameSession)master;
        using var context = SessionContext.Push(session);
        var backend = new GameEntryBackend();
        long formerId = session.CharacterId;
        var previousActors = reload ? [] : JudgedActors(session.MapId);
        // The selection drops the harvest under way, and the client stays on the map waiting for its end: it could
        // no longer walk nor gather until it connected again.
        var harvested = session.State.Harvest?.Resource;
        await GatheringHandler.CancelAsync(session);
        if (!backend.SelectCharacter(session, characterId))
        {
            if (harvested != null) await GatheringHandler.ShowReleasedAsync(session, harvested);
            return false;
        }

        var state = session.State;
        // Where the controller stood: use the target position supplied by the caller.
        state.MapId = position.MapId;
        state.CellId = position.CellId;
        state.Orientation = position.Orientation;
        var character = backend.FindCharacter(characterId);
        if (character == null) return false;
        backend.LoadCharacterState(session, character);
        DatabaseManager.SaveCurrentCharacter();

        if (!reload) ZaapDiscoveries.Discover(characterId, position.MapId);
        await backend.SendInitialStateAsync(session, character);
        if (harvested != null) await GatheringHandler.ShowReleasedAsync(session, harvested);
        await backend.AnnounceMapPresenceAsync(session, character);
        // The full map load is optional for a hero switch.
        if (reload) await backend.SendMapInitializationAsync(session, character);
        // His look told as a change of gear tells it: an inventory left open kept drawing the
        // one played before over the new one's bag.
        await session.SendAsync(WardrobeMessages.LookChanged(session, character));
        // His journal, the quests he follows, the NPCs' marks his quests put on this map and his
        // achievements: the map's block sends them, and with no map loaded again the client kept
        // showing the journal and the achievements of the one played before until the next login.
        if (!reload)
        {
            await Quests.SendSwitchedJournalAsync(session, formerId);
            await Quests.SendMarksAsync(session, position.MapId);
            // A same-map snapshot adds actors but does not remove omitted ones. Remove the former
            // character's now-hidden NPCs and monster groups before drawing this character's own forms.
            previousActors.ExceptWith(JudgedActors(position.MapId));
            foreach (long id in previousActors)
                await session.SendAsync(new ContextRemoveElementEvent(id));
            await MapInformationService.Live.RefreshActorsAsync(session, character);
#if !JONDO_MODERN_PROTOCOL
            // The snapshot takes away what lies on the ground, too.
            await GroundItemHandler.ShowAsync(session);
#endif
            await Achievements.SendListAsync(session);
        }

        // The wardrobe's draft belongs to the one played before. His wardrobe, spells and bar
        // come with the map's block; with no map loaded again they are sent here, or the
        // client keeps the former character's outfits and spells. His look went just above.
        session.State.IsWardrobeDraftLoaded = false;
        if (!reload)
        {
            // His attitudes too, before the collection as on entering: without them the client has none
            // for the new character and answers even «sit» with its conditions not being met.
            await Emotes.SendListAsync(session);
            await WardrobeStateService.Live.SendOwnedAsync(session);
            await session.SendAsync(SpellMessages.Live.Snapshot(session));
            await ShortcutBarMessages.Live.SendSpellAsync(session);
        }
        return true;
    }

    /// <summary>The NPCs and the monster groups with a criterion that the character in session sees on a map.</summary>
    private static HashSet<long> JudgedActors(long mapId)
        => Npcs.Of(mapId).Where(Npcs.VisibleNow).Select(npc => npc.ContextualId)
            .Concat(MobSpawnManager.GetMobsForMap(mapId)
                .Where(group => !string.IsNullOrWhiteSpace(group.Criterion) && MobSpawnManager.SeenBy(group, mapId))
                .Select(group => group.MobId))
            .ToHashSet();

    public int? PartyOf(long characterId) => Parties.Of(characterId)?.Id;
    public bool IsInParty(long characterId) => Parties.IsInParty(characterId);
    public Task AddPartyMemberAsync(ICharacterSession master, long followerId, int? partyId)
        => PartyHandler.AddMemberAsync((GameSession)master, followerId, partyId);
    public Task RemovePartyMemberAsync(long characterId) => PartyHandler.RemoveMemberAsync(characterId);
    public (int Id, long Leader)? JoinedParty(long characterId)
        => Parties.IsInParty(characterId) && Parties.Of(characterId) is { } party ? (party.Id, party.LeaderId) : null;
    public Task PromotePartyLeaderAsync(ICharacterSession session, int partyId)
        => PartyHandler.PromoteAndNotifyAsync((GameSession)session, partyId);
    public Task SendPartyAsync(ICharacterSession session, int partyId)
        => PartyHandler.SendPartyAsync((GameSession)session, partyId);

    public GroupPlace PlaceOf(long mapId)
        => Merkasako.IsHavenBag(mapId) || Houses.IsInterior(mapId) ? GroupPlace.Private
            : DungeonManager.IsApart(mapId) ? GroupPlace.Open
            : DungeonManager.IsRoom(mapId) || Expeditions.IsExpeditionRoom(mapId) || AnomalyPlaces.ByRoom(mapId) != null
                || Dreams.IsDreamMap(mapId) || GuildRaidManager.IsRaidMap(mapId) ? GroupPlace.Together
            : GroupPlace.Open;

    public CharacterPosition WayOut(ICharacterSession character)
    {
        var at = character.Position;
        var (map, cell) = (0L, 0);
        if (Merkasako.IsHavenBag(at.MapId)) (map, cell) = HavenBagStore.EntryOf(character.CharacterId);
        else if (Houses.TryGetWayBack(at.MapId, out var door)) (map, cell) = (door.MapId, door.Cell);
        else return at;
        // As MerkasakoHandler.LeaveAsync: with no way in kept, out to the starting point rather than locked in.
        if (map == 0 || PlaceOf(map) == GroupPlace.Private) (map, cell) = (DatabaseManager.StartingMap, DatabaseManager.StartingCell);
        return new(map, MapManager.GetNearestWalkableCell(map, cell), at.Orientation);
    }

    public IReadOnlyCollection<int>? WalkableCells(long mapId)
        => MapManager.WalkableCells.GetValueOrDefault(mapId);
    public int CellDistance(int from, int to) => MapGeometry.Distance(from, to);
    public IReadOnlyList<int> FindPath(int from, int to, HashSet<int> walkable)
        => MapGeometry.FindShortestPath(from, to, walkable);

    public async Task DrawFollowerAsync(ICharacterSession master, ICharacterSession follower)
    {
        var position = follower.Position;
        var character = DatabaseManager.GetCharacterById(follower.CharacterId);
        if (character == null || follower.IsInFight || master.IsInFight) return;
        FollowerWalks.Live.Forget(follower.CharacterId);
        try
        {
            await SessionRegistry.BroadcastToMapAsync(position.MapId,
                MapActorMessages.Refreshed(follower as GameSession, character, position.CellId, position.Orientation, master.AccountId), Guid.Empty);
        }
        catch (Exception ex) { Program.LogDebug($"[Character world] {follower.CharacterId} could not be drawn: {ex.Message}"); }
    }

    public async Task RemoveActorAsync(long mapId, long characterId)
    {
        FollowerWalks.Live.Forget(characterId);
        if (mapId <= 0) return;
        try { await MapPresenceService.Live.RemoveAsync(SessionRegistry.OnMap(mapId), characterId); }
        catch (Exception ex) { Program.LogDebug($"[Character world] {characterId} could not be taken off map {mapId}: {ex.Message}"); }
    }

    public int FollowerCell(ICharacterSession follower)
        => FollowerWalks.Live.Next(follower.CharacterId, follower.Position.MapId, follower.Position.CellId).Cell;

    public TimeSpan FollowerArrivesIn(ICharacterSession follower)
        => FollowerWalks.Live.ArrivesIn(follower.CharacterId, follower.Position.MapId, follower.Position.CellId);

    public Task WalkFollowerAsync(ICharacterSession master, ICharacterSession follower, IReadOnlyList<int> path)
    {
        if (path.Count == 0) return Task.CompletedTask;
        var position = follower.Position;
        long id = follower.CharacterId;
        var session = (GameSession)follower;
        var gait = FollowerWalks.GaitOf(session, path.Count);
        follower.Position = position with { CellId = path[^1] };
        var going = FollowerWalks.Live.SetOffAsync(id, master.CharacterId, position.MapId, position.CellId, path, gait, async () =>
        {
            // Either may have gone while the follower was getting to where it sets off from.
            if (follower.IsInFight || master.IsInFight || follower.Position.MapId != position.MapId || master.Position.MapId != position.MapId) return;
            if (path.Count > 1) await ((GameSession)master).Map.SendAsync(new GameMapMovementEvent(path, id, false));
            else await DrawFollowerAsync(master, follower);
        });
        if (going.IsCompleted) return going;
        _ = going.ContinueWith(late => Program.LogDebug($"[Character world] {id} could not go on: {late.Exception?.GetBaseException().Message}"),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        return Task.CompletedTask;
    }

    public void DiscoverZaap(long characterId, long mapId) => ZaapDiscoveries.Discover(characterId, mapId);

    public Task UpdateAchievementsAsync(ICharacterSession master, ICharacterSession follower)
    {
        long map = master.Position.MapId;
        return Achievements.ForCompanionAsync((GameSession)master, (GameSession)follower, map,
            MapManager.GetMapInfo(map)?.SubAreaId ?? 0);
    }
}
