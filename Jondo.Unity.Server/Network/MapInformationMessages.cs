using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal interface IMapInformationSource
{
    IReadOnlyList<ActorPositionInformation> Actors(GameSession session, DbCharacter character);
    int SubAreaOf(long mapId);
    IReadOnlyList<MapObstacle> Obstacles(long mapId);
    IReadOnlyList<House> Houses(long mapId);
    (InteractiveElement[] Elements, StatedElement[] States) Interactives(GameSession session);
    IReadOnlyList<FightCommonInformation> Fights(long mapId);
    MapSpecificComplementaryInformationCase Specific(GameSession session, DbCharacter character);
}

/// <summary>Direct, viewer-owned complementary map information; no serialization or projection.</summary>
internal sealed class MapInformationMessages(IMapInformationSource source)
{
    internal static MapInformationMessages Live { get; } = new(new LiveSource());

    /// <summary>
    /// The map's information. A client that draws the world around its map (OpenWorldView.DrawsNeighbours) walks
    /// into a map that is already on its screen, and built every entity of the list in the frame the map changed
    /// (a monster group is one for each monster): 16 to 24 were a 40-110 ms frame at the crossing. It gets its own
    /// character in the list and the rest a few entities at a time, as a neighbour's actors come
    /// (OpenWorldView.Batch); each batch is read again when it goes, so an actor that left
    /// or went into a fight meanwhile does not come back.
    /// </summary>
    internal async Task SendAsync(GameSession session, DbCharacter character)
    {
        var snapshot = Snapshot(session, character);
        if (snapshot.Actors.Count <= FirstActors || !OpenWorldView.DrawsNeighbours(session))
        {
            await session.SendAsync(snapshot);
            return;
        }
        int sending = NextMapSend(session);
        await session.SendAsync(snapshot with { Actors = snapshot.Actors.Take(FirstActors).ToArray() });
        var rest = snapshot.Actors.Skip(FirstActors).Select(actor => actor.ActorId).ToHashSet();
        _ = ShowTheRestAsync(session, character, snapshot.MapId, sending, rest);
    }

    /// <summary>The character's own actor, which the client needs with the map.</summary>
    internal const int FirstActors = 1;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameSession, System.Runtime.CompilerServices.StrongBox<int>> MapSends = new();

    private static int NextMapSend(GameSession session)
    {
        var box = MapSends.GetOrCreateValue(session);
        return Interlocked.Increment(ref box.Value);
    }

    private static bool StillSending(GameSession session, int sending)
        => MapSends.TryGetValue(session, out var box) && Volatile.Read(ref box.Value) == sending;

    private async Task ShowTheRestAsync(GameSession session, DbCharacter character, long mapId, int sending, HashSet<long> rest)
    {
        OpenWorldView.OwnActorsStart(session);
        try
        {
            // The map's own list went just now: the first batch a gap later, as the next ones.
            await Task.Delay(OpenWorldView.BatchGap);
            while (rest.Count > 0)
            {
                bool more = await OpenWorldView.PacedAsync(session, own: true, () =>
                {
                    if (!StillSending(session, sending) || !session.IsInWorld || session.MapId != mapId
                        || !SessionRegistry.StandsOnTheMap(session)) return (false, null);
                    ActorPositionInformation[] batch;
                    using (SessionContext.Push(session))
                        batch = OpenWorldView.Batch(source.Actors(session, character).Where(actor => rest.Contains(actor.ActorId)));
                    if (batch.Length == 0) return (false, null);
                    foreach (var actor in batch) rest.Remove(actor.ActorId);
                    return (true, new GameRolePlayShowActorsEvent(batch));
                });
                if (!more) return;
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[OpenWorld] actors of map {mapId}: {ex.Message}");
        }
        finally
        {
            OpenWorldView.OwnActorsEnd(session);
        }
    }

    internal MapComplementaryInformationEvent Snapshot(GameSession session, DbCharacter character)
    {
        using var context = SessionContext.Push(session);
        long mapId = session.MapId;
        var specific = source.Specific(session, character);
        var actors = source.Actors(session, character).ToArray();
        int subArea = source.SubAreaOf(mapId);
        var houses = source.Houses(mapId).ToArray();
        var (interactives, states) = source.Interactives(session);
        var obstacles = source.Obstacles(mapId).ToArray();
        var fights = source.Fights(mapId).ToArray();
        return new(mapId, actors, subArea, obstacles, houses, [], interactives.ToArray(), fights, states.ToArray(), specific);
    }

    internal static GameSession[] OtherPlayers(GameSession session, long characterId)
    {
        var scope = MapAudienceScope.Capture(session.State);
        return SessionRegistry.All().Where(other => scope.Contains(other) && other.CharacterId > 0
            && other.CharacterId != characterId && SessionRegistry.StandsOnTheMap(other)).ToArray();
    }

    private sealed class LiveSource : IMapInformationSource
    {
        public IReadOnlyList<ActorPositionInformation> Actors(GameSession session, DbCharacter character)
        {
            var actors = new List<ActorPositionInformation>
            {
                MapActorMessages.Player(character, session.State.CellId, session.State.Orientation, session.AccountId, session),
            };
            foreach (var other in OtherPlayers(session, character.Id))
            {
                if (DatabaseManager.GetCharacterById(other.CharacterId) is { } player)
                    actors.Add(MapActorMessages.Player(player, other.State.CellId, other.State.Orientation, other.AccountId, other));
            }
            foreach (var companion in CompanionPresence.On(session.MapId))
                if (companion.Character.Id != character.Id)
                    actors.Add(MapActorMessages.Player(companion.Character, companion.Cell, companion.Facing, companion.AccountId, companion.Session));
            foreach (var group in MobSpawnManager.GetMobsForMap(session.MapId))
                if (group.Members.Count > 0 && !FightHandler.IsGroupFighting(group.MobId)
                    && MobSpawnManager.SeenBy(session, group, session.MapId))
                    actors.Add(MapActorMessages.MonsterGroup(group));
            Jondo.Unity.World.Content.Criterion.Resolver? resolver = null;
            foreach (var npc in Npcs.Of(session.MapId))
                if (Npcs.VisibleNow(npc)) actors.Add(MapActorMessages.Npc(session, npc, session.MapId, ref resolver));
            if (TaxCollectorStore.OnMap(session.MapId) is { } collector && !FightHandler.IsGroupFighting(collector.ContextId)
                && AllianceStore.ById(collector.AllianceId) is { } collectorAlliance)
                actors.Add(MapActorMessages.TaxCollector(collector, collectorAlliance));
            if (PrismStore.OnMap(session.MapId) is { } prism && !FightHandler.IsGroupFighting(prism.ContextId)
                && AllianceStore.ById(prism.AllianceId) is { } prismAlliance)
                actors.Add(MapActorMessages.Prism(prism, prismAlliance, own: AllianceStore.AllianceOf(session.CharacterId)?.Id == prismAlliance.Id));
            foreach (var portal in DimensionPortals.OnMap(session.MapId))
                if (MapActorMessages.Portal(portal) is { } actor) actors.Add(actor);
#if !JONDO_MODERN_PROTOCOL
            if (session.MapId == 81788928)
            {
                foreach (var (mode, place, winner) in KoliseoLadder.Podium())
                {
                    if (DatabaseManager.GetCharacterById(winner) is not { } champion) continue;
                    // The three rows of plinths are staggered on the isometric grid.
                    int cell = (mode, place) switch
                    {
                        (0, 1) => 283, (0, 2) => 268, (0, 3) => 297,
                        (1, 1) => 384, (1, 2) => 370, (1, 3) => 399,
                        (2, 1) => 486, (2, 2) => 471, (2, 3) => 500,
                        _ => -1
                    };
                    if (cell < 0) continue;
                    long contextId = -817889280L - mode * 3 - place;
                    var look = CharacterLookBuilder.Build(champion, CharacterLookPurpose.AppearancePreview);
                    actors.Add(MapActorMessages.Roleplay(contextId, cell, 3, look,
                        new RolePlayActorCaseNpcStaticInformation(new(champion.Name, null, champion.Sex == 1 ? Gender.Female : Gender.Male, 0, 0, []))));
                }
            }
#endif
            foreach (var statue in ContributorStatues.OnMap(session.MapId))
                actors.Add(MapActorMessages.Statue(statue, ContributorStatues.Current));
            return actors.ToArray();
        }

        // The database subarea drives the client's map name, coordinates and minimap
        // marker; a fabricated zero on a known map breaks MapInfoUI initialization.
        public int SubAreaOf(long mapId) => MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0;
        public IReadOnlyList<MapObstacle> Obstacles(long mapId)
        {
            var obstacles = PlateGates.On(mapId) is { } gate && PlateGates.IsOpen(mapId)
                ? gate.Obstacles.Select(cell => new MapObstacle(cell, MapObstacleState.ObstacleOpened)).ToList() : [];
            foreach (var (target, state) in InteractiveTriggers.TargetsOn(mapId))
                obstacles.AddRange(InteractiveTriggers.ObstacleUpdates(target, state));
            obstacles.AddRange(LinkedPlateCircuits.Obstacles(mapId));
            obstacles.AddRange(VictoryRespawnGates.Obstacles(mapId));
            return obstacles;
        }
        public IReadOnlyList<House> Houses(long mapId)
            => MapHouseMessages.OnMap(mapId, SessionContext.Current.AccountId);
        public (InteractiveElement[] Elements, StatedElement[] States) Interactives(GameSession session)
            => MapInteractiveMessages.Snapshot(session.MapId, session.AccountId);
        public IReadOnlyList<FightCommonInformation> Fights(long mapId)
            => FightHandler.PlacementFightsOnMap(mapId).Select(FightHandler.MapSnapshotOf).ToArray();

        public MapSpecificComplementaryInformationCase Specific(GameSession session, DbCharacter character)
        {
            if (Merkasako.IsHavenBag(session.MapId))
            {
                long visited = session.State.HavenBagOwnerId;
                var owner = visited != 0 && visited != character.Id ? DatabaseManager.GetCharacterById(visited) ?? character : character;
                return new MapSpecificComplementaryInformationCaseHavenBagInformation(new(Merkasako.ThemeOfMap(session.MapId),
                    HavenBagStore.CurrentRoom(owner.Id), new(owner.Id,
                        new CharacterComplementCaseCharacterBasicInformation(new(owner.Name, owner.Level, new CharacterBasicInformationComplementCaseNone())))));
            }
            if (MapHouseMessages.Inside(session) is { } inside) return new MapSpecificComplementaryInformationCaseInHouseInformation(inside);
            if (GuildHalls.Visit(session.MapId, character.Id) is { } visit)
                return new MapSpecificComplementaryInformationCaseGuildInformation(new(visit.Own
                    ? new MapComplementaryGuildInformationCaseGuildHallInformation(new(new(visit.Theme, visit.Themes.ToArray())))
                    : new MapComplementaryGuildInformationCaseGuildHallSelectionInformation(new())));
            return new MapSpecificComplementaryInformationCaseNone();
        }
    }
}
