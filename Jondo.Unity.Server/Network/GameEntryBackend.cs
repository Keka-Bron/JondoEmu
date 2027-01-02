using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;

namespace Jondo.Unity.Server.Network;

/// <summary>Adapts character storage, sessions and existing feature handlers to the entry lifecycle.</summary>
internal sealed class GameEntryBackend : IGameEntryBackend
{
    private static readonly GameEntryMapInitialization MapInitialization = new(new MapBackend());

    public bool BindTicket(GameSession session, IdentificationRequest request)
    {
        if (!GameEntryDispatch.BindTicket(session, request)) return false;
        // A banned account's ticket is refused as an unknown one: the connection closes (".ban").
        // So is a ticket given just before its account was deactivated.
        bool banned = Managers.Sanctions.IsBanned(session.AccountId);
        if (!banned && DatabaseManager.IsAccountActive(session.AccountId)) return true;
        Console.WriteLine($"[Entry] Account {session.AccountId} is {(banned ? "banned" : "not active")}: connection refused.");
        return false;
    }

    public async Task CloseOtherSessionsAsync(GameSession session)
    {
        int replaced = await SessionRegistry.CloseOthersOfAsync(session, TimeSpan.FromSeconds(10));
        if (replaced > 0)
            Console.WriteLine($"[Entry] Account {session.AccountId} came in again: {replaced} older connection(s) closed.");
    }

    public IReadOnlyList<DbCharacter> GetCharacters(GameSession session)
        => DatabaseManager.GetCharactersByAccountId(session.AccountId, session.ServerId);

    public bool CanResumeFight(long characterId) => FightHandler.FightToRejoin(characterId) != null;

    public bool SelectCharacter(GameSession session, long characterId)
        => CharacterSelectionHandler.SelectCharacterOnServer(characterId, session);

    public bool RemodelCharacter(GameSession session, long characterId, CharacterRemodelingInformation model)
    {
        if (!session.IsAuthenticated || session.IsInWorld
            || FightHandler.FightToRejoin(characterId, includeControlled: true) != null
            || Managers.CompanionSessions.SessionOf(characterId) != null) return false;
        var active = SessionRegistry.FindByCharacter(characterId);
        if (active != null && active.IsInWorld) return false;
        return Managers.CharacterRemodel.Apply(session.AccountId, session.ServerId, characterId, model);
    }

    public bool MustReplay(GameSession session, long characterId)
        => Managers.EpicMode.HasEpicScreen(session.ServerId) && Managers.EpicMode.IsDead(characterId);

    public bool ResumeFight(GameSession session, long characterId)
    {
        var fight = FightHandler.FightToRejoin(characterId);
        if (fight == null || !SelectCharacter(session, characterId)) return false;
        FightHandler.RejoinState(fight);
        return true;
    }

    public async Task AbandonFightAsync(long characterId)
    {
        var fight = FightHandler.FightToRejoin(characterId, includeControlled: true);
        if (fight != null) await FightHandler.AbandonFromOutsideAsync(fight, characterId);
    }

    public Task SendWelcomeAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withList)
        => ConnectionProtocol.SendWelcomeAsync(session, characters, withList);

    public Task SendCharacterListAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withInitialization)
        => CharacterListService.Live.SendAsync(session, characters, withInitialization);

    public DbCharacter? FindCharacter(long characterId)
        => DatabaseManager.GetCharacterById(characterId);

    public void LoadCharacterState(GameSession session, DbCharacter character)
    {
        Managers.Equipment.LoadFrom(session);
        Managers.SpellChoices.LoadFrom(character.Id);
        Managers.Quests.LoadFrom(character.Id);
        Managers.Achievements.LoadFrom(character.Id);
        Managers.Emotes.LoadFrom(character.Id);
        Managers.Equipment.TakeOffReserved(session, Managers.ItemCriteria.Holds);
        session.State.ElementsUsed = DatabaseManager.LoadElementsUsed(character.Id);
    }

    public Task AnnounceMapPresenceAsync(GameSession session, DbCharacter character)
        => MapPresenceService.Live.AnnounceAsync(session, character);

    public Task SendInitialStateAsync(GameSession session, DbCharacter character)
    {
        // What wears off with time is looked at by the server's clock, not only the client's heartbeat.
        AlterationHandler.EnsureClock();
        return WorldEntry.SendInitialStateAsync(session, character);
    }

    public Task RestoreGuildRaidAsync(GameSession session)
        => GuildRaidHandler.OnEnterWorldAsync(session);

    public Task NotifyGuildConnectionAsync(long characterId)
        => GuildHandler.TellConnectionAsync(characterId, online: true);

    public Task NotifyFriendsAsync(long accountId)
        => FriendsHandler.AnnouncePresenceAsync(accountId);

    public Task RestoreRemodelAsync(GameSession session, DbCharacter character)
        => RemodelHandler.OnEnterWorldAsync(session, character);

    public Task SendMapInitializationAsync(GameSession session, DbCharacter character)
    {
        // The character and the map go in the trace on purpose: when two clients enter at
        // once, it is the first thing to look at to know whether they have crossed.
        Console.WriteLine($"[Entry] Sending map initialization: {character.Name} on map {session.MapId}.");
        return MapInitialization.SendAsync(session, character);
    }

    private sealed class MapBackend : IGameEntryMapBackend
    {
        public Task SendMapAsync(GameSession session, DbCharacter character)
            => WorldEntry.SendMapEntryStateAsync(session, character, session.MapId,
                session.State.IsInFight ? FightHandler.FightOf(session.CharacterId) : null);
        // Available titles and ornaments, and which one is worn.
        public Task SendWardrobeAsync(GameSession session) => WardrobeHandler.SendOwnedAsync(session);
        public Task SendHousesAsync(GameSession session) => HouseHandler.SendAccountHousesAsync(session);
        public Task SendJournalAsync(GameSession session) => Managers.Quests.SendJournalAsync(session, box: true);
        public Task SendAchievementsAsync(GameSession session) => Managers.Achievements.SendListAsync(session);
        public Task SendPresetsAsync(GameSession session) => PresetHandler.SendListAsync(session);
        public Task SendMarksAsync(GameSession session) => Managers.Quests.SendMarksAsync(session, session.MapId);
    }

    public async Task<bool> TrySendFightMapAsync(GameSession session, GameRequest request)
    {
        if (request is FightPingsRequest or ContextReadyRequest)
        {
            // A spectator's client has the arena: the fight as it stands, once.
            if (FightHandler.PendingSpectatorBoard(session) is { } watched)
            {
                if (request is ContextReadyRequest { MapId: var mapId } && mapId != 0 && mapId != watched.MapId)
                    return true; // Readiness from the map just left does not consume the board.

                await FightHandler.InTurnAsync(watched, () => FightHandler.SendSpectatorBoardAsync(session, watched));
                return true;
            }
            // Back into a fight already running: the board as it is now, once. Placement
            // goes through preparation below, from scratch, as the capture does.
            if (FightHandler.PendingResume(session) is { } resumed)
            {
                if (request is ContextReadyRequest { MapId: var mapId } && mapId != 0 && mapId != resumed.MapId)
                    return true; // A late notification from the last map does not consume the board.

                long character = session.CharacterId;
                await FightHandler.InTurnAsync(resumed, () => session.CharacterId == character
                    ? FightHandler.ResumeForOneAsync(session, resumed) : Task.CompletedTask);
                return true;
            }
        }

        // A jrh for map 0 is not the fight asking: the open-world mod sends it on leaving a map, to
        // end its neighbour views. Taken as the fight's request, it sent the whole placement before
        // the client had entered the fight, which then never built its timeline (no turn carousel,
        // no turn counter) and once dropped to the login screen. It goes on to the entry service.
        if ((request is MapInformationRequest { MapId: not 0 } or ContextReadyRequest)
            && FightHandler.PendingPreparation(session) is { } prepared)
        {
            long requestedMap = request switch
            {
                MapInformationRequest map => map.MapId,
                ContextReadyRequest ready => ready.MapId,
                _ => 0,
            };
            if (requestedMap != 0 && requestedMap != prepared.MapId)
            {
                // A late request for the room left behind must not consume placement
                // or fall through to the entry service's roleplay-map validation.
                Program.LogDebug($"[Fight] The client asks for a map other than fight #{prepared.FightId}'s; " +
                                 "the placement waits for the fight's own.");
                return true;
            }

            // In a fight, who is on the map is not sent with a jss: it is the preparation's jxg,
            // and only when the client asks for them. That is the capture's
            // order, and sending them before the map change makes it discard them.
            //
            // And it asks for them with kmv, not with jrh. On loading a normal map the client sends
            // both, so hooking the jrh was enough there; but on entering a fight it sends
            // ijm and kmv and nothing else, and kmv was on the list of messages ignored without
            // a word. That is why the fight appeared in the server log and on screen
            // nothing happened.
            long character = session.CharacterId;
            await FightHandler.InTurnAsync(prepared, async () =>
            {
                if (session.CharacterId != character || FightHandler.PendingPreparation(session) != prepared) return;
                await FightHandler.SendPreparationAsync(session, prepared);
                await session.SendAsync(new AreaFightModifierUpdateEvent([]));
                prepared.MarkPrepared(character);
                session.State.FightRejoinPending = false;
            });
            return true;
        }
        return false;
    }

    public async Task SendMapInformationAsync(GameSession session, DbCharacter character)
    {
        await MutationHandler.UpdateMapMutationAsync(session);
        await MapInformationService.Live.SendAsync(session, character);
        if (session.State.SpellBarOwed)
        {
            session.State.SpellBarOwed = false;
            await ShortcutBarMessages.Live.SendSpellAsync(session);
        }
#if !JONDO_MODERN_PROTOCOL
        await GroundItemHandler.ShowAsync(session);
#endif
        await Managers.EpicMode.TellDeadAsync(session);
    }

    public Task<bool> TryNeighbourViewAsync(GameSession session, int mapId) => OpenWorldView.RequestAsync(session, mapId);

    public void EndNeighbourView(GameSession session) => OpenWorldView.Arrived(session);

    public Task TickAlterationsAsync(GameSession session) => AlterationHandler.TickAsync(session);

    public Task SendReturnToSelectionAsync(GameSession session)
    {
        // Connection identification must recognize the same dashed token as soon as the client reconnects.
        string token = Guid.NewGuid().ToString("D");
        ClientLaunchRegistry.RegisterToken(session.AccountId, token);
        return session.SendAsync(new ReloginTokenEvent(token, ValidToken: true));
    }

    public void PrepareReturnToSelection(GameSession session)
    {
        // If he leaves while in a fight, return him to the surface map. The fight itself stays,
        // as when the socket dies: the next character list carries kvd and he can come back.
        // LeaveFight -- which throws the fight away -- is only for a fight he could not rejoin.
        if (CanResumeFight(session.CharacterId))
        {
            FightHandler.BackToRoleplayMap(session);
            session.State.IsInFight = false;
            session.State.FightId = 0;
            // One still in its placement has no turn to run out: it opens without him.
            if (FightHandler.FightOf(session.CharacterId) is { } fight) _ = FightHandler.LeftThePlacementAsync(session, fight);
        }
        else FightHandler.LeaveFight(session);
    }

    public async Task RemoveFromMapAsync(GameSession session)
    {
        await GatheringHandler.StopAsync(session);
        await MapPresenceService.Live.RemoveAsync(session.Map, session.CharacterId, session.Id);
    }

    public string WelcomeMessage => ServerSettings.Current.WelcomeMessage;
}
