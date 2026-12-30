using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IGameEntryBackend
{
    bool BindTicket(GameSession session, IdentificationRequest request);
    Task CloseOtherSessionsAsync(GameSession session);
    IReadOnlyList<DbCharacter> GetCharacters(GameSession session);
    bool CanResumeFight(long characterId);
    bool SelectCharacter(GameSession session, long characterId);
    bool RemodelCharacter(GameSession session, long characterId, CharacterRemodelingInformation model) => false;
    /// <summary>Whether he is dead on an Epic server and only the client's own «start again» may pick him.</summary>
    bool MustReplay(GameSession session, long characterId) => false;
    bool ResumeFight(GameSession session, long characterId);
    Task AbandonFightAsync(long characterId);
    Task SendWelcomeAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withList);
    Task SendCharacterListAsync(GameSession session, IReadOnlyList<DbCharacter> characters, bool withInitialization);
    DbCharacter? FindCharacter(long characterId);
    void LoadCharacterState(GameSession session, DbCharacter character);
    Task AnnounceMapPresenceAsync(GameSession session, DbCharacter character);
    Task SendInitialStateAsync(GameSession session, DbCharacter character);
    Task RestoreGuildRaidAsync(GameSession session);
    Task NotifyGuildConnectionAsync(long characterId);
    Task NotifyFriendsAsync(long accountId);
    Task RestoreRemodelAsync(GameSession session, DbCharacter character);
    Task SendMapInitializationAsync(GameSession session, DbCharacter character);
    Task<bool> TrySendFightMapAsync(GameSession session, GameRequest request);
    /// <summary>A request for a map that is not the character's own: whether a neighbour view took it (OpenWorldView).</summary>
    Task<bool> TryNeighbourViewAsync(GameSession session, int mapId) => Task.FromResult(false);
    /// <summary>The character asked for its own map: any neighbour view it had is over.</summary>
    void EndNeighbourView(GameSession session) { }
    Task SendMapInformationAsync(GameSession session, DbCharacter character);
    Task TickAlterationsAsync(GameSession session);
    Task SendReturnToSelectionAsync(GameSession session);
    void PrepareReturnToSelection(GameSession session);
    Task RemoveFromMapAsync(GameSession session);
    string WelcomeMessage { get; }
}

// Handled means the typed handler owns the request, including refusals and intentional no-ops.
internal enum GameEntryResult { Unhandled, Handled, Close }

/// <summary>One entry lifecycle per session: identification, selection and map readiness.</summary>
/// <remarks>The caller owns the session turn. Legacy operations run under this session's context.</remarks>
internal sealed class GameEntryService(GameSession session, IGameEntryBackend backend)
{
    // The map block goes out once per entry into the world. kqo, which used to trigger it,
    // turns out to be a heartbeat that repeats every five seconds.
    private bool _hasSentMapInitialization;

    // The welcome burst of this connection already carried the list, so the kvc the client sends
    // right behind it gets no answer, as on the real server. Answering it sent the list twice, and
    // with no character yet each list opens the creation screen: when the first one was still
    // loading, the second one stayed queued and opened the screen again over the tutorial.
    private bool _listWentInWelcome;

    public async Task<GameEntryResult> HandleAsync(GameFrame frame)
    {
        if (frame.Content is not GameRequest request || !IsReplay(request) && request is not (IdentificationRequest
            or CharacterListRequest or CharacterSelectionRequest or CharacterFirstSelectionRequest or CharacterSelectionWithRemodelRequest
            or CharacterForceSelectionReadyRequest or SequenceNumberRequest or ContextCreationRequest
             or ContextReadyRequest or MapInformationRequest or FightPingsRequest or PingRequest
             or ChatChannelSubscriptionRequest or ReloginRequest))
            return GameEntryResult.Unhandled;
        if (frame.Uid is null || !GameEntryDispatch.IsAllowed(session, request)) return GameEntryResult.Close;

        using var context = SessionContext.Push(session);
        switch (request)
        {
            case ChatChannelSubscriptionRequest subscription:
                await ChatChannelMessages.SubscribeAsync(session, subscription);
                return GameEntryResult.Handled;
            case IdentificationRequest identification:
                return await IdentifyAsync(identification);
            case ReloginRequest:
                await ReturnToSelectionAsync();
                return GameEntryResult.Handled;
            case CharacterListRequest:
                if (_listWentInWelcome)
                {
                    _listWentInWelcome = false;
                    return GameEntryResult.Handled;
                }
                await SendCharacterListAsync();
                return GameEntryResult.Handled;
            case CharacterSelectionWithRemodelRequest remodeled:
                return backend.MustReplay(session, remodeled.CharacterId) ? await RefuseAsync()
                    : await SelectRemodeledAsync(remodeled.CharacterId, remodeled.Character);
            case CharacterSelectionRequest selected:
                // Starting a dead character again takes all he carries: only the request behind the
                // client's own warning does it, where there is one.
                return backend.MustReplay(session, selected.CharacterId) ? await RefuseAsync()
                    : await SelectAsync(selected.CharacterId);
#if !JONDO_MODERN_PROTOCOL
            case CharacterReplayRequest replayed:
                return await SelectAsync(replayed.CharacterId);
            case CharacterReplayWithRemodelRequest replayed:
                return await SelectRemodeledAsync(replayed.CharacterId, replayed.Character);
#endif
            case CharacterFirstSelectionRequest first:
                // First selection's DoTutorial is decoded, not mistaken for a success flag.
                // Keep the existing saved-map entry policy.
                return await SelectAsync(first.CharacterId);
            case CharacterForceSelectionReadyRequest:
                return await ResumeAsync();
            case SequenceNumberRequest:
                // lqc is the client saying it has already digested the first block. This is where
                // it is time to give it the map.
                //
                // Before, we waited for the first kqo, which is the heartbeat and arrives every five seconds:
                // in the real client's log 4.8 s passed between choosing a character and receiving
                // the map. That gap is the flash of empty Incarnam before the fade to black:
                // the client is already in the world, does not yet know on which map, and meanwhile
                // shows its default scene, which is Incarnam's. That is why its
                // music also played on the character screen.
                await SendMapInitializationOnceAsync();
                return GameEntryResult.Handled;
            case PingRequest ping:
                // kqo is a heartbeat, not a request for the map. The client sends it every five
                // seconds for as long as it is in the world and the real server answers it with
                // kqy alone: twenty-four in a row, 5.000 ms apart, in the tutorial capture.
                //
                // Answering it with the map block is what made the client reload the world over
                // and over: the block carries jru, and jru means "load this map". So the block
                // goes out on the first kqo of the entry and the heartbeat gets its own answer
                // from then on. The block already opens with a kqy of its own, which is why the
                // first one is not answered twice.
                // The lqc has usually sent it already, so this does nothing; it stays here because
                // not everything that connects sends lqc —the test client, for one—
                // and without a map there is no world.
                if (!await SendMapInitializationOnceAsync())
                {
                    await session.SendAsync(new PongEvent(ping.Quiet));
                    await backend.TickAlterationsAsync(session);
                }
                return GameEntryResult.Handled;
            case ContextCreationRequest:
                return GameEntryResult.Handled;
            case ContextReadyRequest ready:
                if (await backend.TrySendFightMapAsync(session, request)) return GameEntryResult.Handled;
                return ready.MapId == session.MapId || session.IsSupersededMap(ready.MapId)
                    ? GameEntryResult.Handled : GameEntryResult.Close;
            case FightPingsRequest:
                // A stale readiness notification has no response, but still belongs to this handler.
                await backend.TrySendFightMapAsync(session, request);
                return GameEntryResult.Handled;
            case MapInformationRequest map:
                if (await backend.TrySendFightMapAsync(session, request)) return GameEntryResult.Handled;
                // A client that draws the maps around its own asks for theirs too (OpenWorldView).
                if (map.MapId != session.MapId)
                {
                    if (session.IsSupersededMap(map.MapId)) return GameEntryResult.Handled;
                    return await backend.TryNeighbourViewAsync(session, map.MapId) ? GameEntryResult.Handled : GameEntryResult.Close;
                }
                backend.EndNeighbourView(session);
                // Neither fighters nor spectators should receive roleplay actors into the arena.
                if (SessionRegistry.StandsOnTheMap(session) && backend.FindCharacter(session.CharacterId) is { } character)
                    await backend.SendMapInformationAsync(session, character);
                return GameEntryResult.Handled;
            default:
                return GameEntryResult.Unhandled;
        }
    }

    private async Task<GameEntryResult> IdentifyAsync(IdentificationRequest request)
    {
        // The ticket binds the account, server and launch language before any character is read.
        if (!backend.BindTicket(session, request)) return GameEntryResult.Close;
        // The same account in another connection goes, and its character is saved,
        // before this one reads its characters.
        await backend.CloseOtherSessionsAsync(session);
        var characters = backend.GetCharacters(session);
        // One of them still in a fight: the burst stops short of the list, and
        // the list goes out with the kvd behind it when the client asks (kvc).
        // Sending the list inside the burst and the kvd after it -- behind the
        // jtg -- put the client on the character screen anyway.
        // Or a companion the account asked to take in hand: picked the same way.
        bool resumable = HasAutomaticSelection(characters);
        await backend.SendWelcomeAsync(session, characters, withList: !resumable);
        _listWentInWelcome = !resumable;
        return GameEntryResult.Handled;
    }

    private async Task SendCharacterListAsync()
    {
        // On an ordinary login the client already has the list. When a character is still in a
        // fight the list is followed by the empty kvd: "do not stop here". The client answers kwb.
        var characters = backend.GetCharacters(session);
        bool resumable = HasAutomaticSelection(characters);
        await backend.SendCharacterListAsync(session, characters, withInitialization: !resumable);
        if (resumable) await session.SendAsync(new CharacterForceSelectionEvent());
    }

    private bool HasAutomaticSelection(IReadOnlyList<DbCharacter> characters)
        => characters.Any(character => backend.CanResumeFight(character.Id))
            || CompanionSessions.SwitchPending(session.AccountId);

#if !JONDO_MODERN_PROTOCOL
    private static bool IsReplay(GameRequest request) => request is CharacterReplayRequest or CharacterReplayWithRemodelRequest;
#else
    private static bool IsReplay(GameRequest request) => false;
#endif

    private async Task<GameEntryResult> RefuseAsync()
    {
        await session.SendAsync(new CharacterSelectionEventCaseError(new CharacterSelectionError()));
        return GameEntryResult.Handled;
    }

    private async Task<GameEntryResult> SelectRemodeledAsync(long characterId, Character character)
    {
        // The native client leaves the nested character id at zero; the outer id selects
        // the owned character. A nonzero, conflicting nested id is never accepted.
        if (character.Id != 0 && character.Id != characterId
            || character.ComplementCase is not CharacterComplementCaseCharacterRemodelingInformation changed
            || !backend.RemodelCharacter(session, characterId, changed.Value))
            return await RefuseAsync();
        return await SelectAsync(characterId);
    }

    private async Task<GameEntryResult> SelectAsync(long characterId)
    {
        // The client chooses the id; selection must check the owning account and ticket's server.
        // kvl is the same step immediately after creation, without stopping at the character list.
        if (!backend.SelectCharacter(session, characterId)) return GameEntryResult.Close;

        // Picking a character that is still in a fight the ordinary way -- not the
        // kwb of "go on then" -- is turning the fight down: he gives it up, the
        // others get his surrender, and he enters the world where he left it.
        await backend.AbandonFightAsync(session.CharacterId);
        return await EnterWorldAsync() ? GameEntryResult.Handled : GameEntryResult.Close;
    }

    private async Task<GameEntryResult> ResumeAsync()
    {
        // Automatic force-selection continuation: the empty request names nobody. Select only
        // an account-owned character on this server whose fight is still resumable.
        var characters = backend.GetCharacters(session);
        // Or the companion the account asked to take in hand: he enters the world as any selection does,
        // and his group comes back around him (CompanionSessions.Regroup).
        long companion = CompanionSessions.TakeSwitch(session.AccountId);
        if (companion != 0 && characters.Any(c => c.Id == companion) && !backend.CanResumeFight(companion))
        {
            if (!backend.SelectCharacter(session, companion)) return GameEntryResult.Close;
        }
        else
        {
            var character = characters.FirstOrDefault(c => backend.CanResumeFight(c.Id));
            if (character == null || !backend.ResumeFight(session, character.Id)) return GameEntryResult.Close;
        }
        return await EnterWorldAsync() ? GameEntryResult.Handled : GameEntryResult.Close;
    }

    public async Task<bool> EnterWorldAsync()
    {
        if (!session.IsAuthenticated || !session.HasCharacter || session.IsInWorld) return false;

        using var context = SessionContext.Push(session);
        var character = backend.FindCharacter(session.CharacterId);
        if (character == null)
        {
            Console.WriteLine($"[Entry] Character {session.CharacterId} is not in the database.");
            return false;
        }

        backend.LoadCharacterState(session, character);
        _hasSentMapInitialization = false;
        session.EnterWorld();

        // A returning fighter is not arriving on the roleplay map.
        if (!session.State.IsInFight)
            await backend.AnnounceMapPresenceAsync(session, character);

        await backend.SendInitialStateAsync(session, character);
        // The account's companions, back around him when he comes from another of the group.
        CompanionSessions.Regroup(session);
        await backend.RestoreGuildRaidAsync(session);
        await backend.NotifyGuildConnectionAsync(character.Id);
        await backend.NotifyFriendsAsync(session.AccountId);
        await backend.RestoreRemodelAsync(session, character);

        if (EpicMode.Enabled && ServerSettings.Current.EpicServer.PermanentDeath)
            await session.SendAsync(InfoMessages.Error(InfoMessages.EpicWelcome));

        string welcome = backend.WelcomeMessage;
        if (!string.IsNullOrWhiteSpace(welcome))
            await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage,
                InfoMessages.FreeText, new[] { welcome.Trim() }));

        return true;
    }

    private async Task<bool> SendMapInitializationOnceAsync()
    {
        if (_hasSentMapInitialization || !session.IsInWorld || session.State.SpectatingFightId != 0) return false;
        var character = backend.FindCharacter(session.CharacterId);
        if (character == null) return false;

        // The block carries a map-load instruction: repeating it reloads the world again and again.
        await backend.SendMapInitializationAsync(session, character);
        _hasSentMapInitialization = true;
        return true;
    }

    public void OnMapChange()
    {
        // Entry initialization belongs to entering the world, not to ordinary map travel.
        _hasSentMapInitialization = true;
    }

    /// <summary>A consumed name, class or sex service returns to its required selection screen before further gameplay.</summary>
    internal async Task ReturnForPendingRemodelAsync()
    {
        if (session.IsInWorld && CharacterRemodel.NeedsSelection(session.CharacterId))
            await ReturnToSelectionAsync();
    }

    private async Task ReturnToSelectionAsync()
    {
        // The client closes the socket and decides which selection screen to show.
        await backend.SendReturnToSelectionAsync(session);
        if (session.IsInWorld)
        {
            backend.PrepareReturnToSelection(session);
            await backend.RemoveFromMapAsync(session);
            session.LeaveWorld();
        }
        _hasSentMapInitialization = false;
    }
}
