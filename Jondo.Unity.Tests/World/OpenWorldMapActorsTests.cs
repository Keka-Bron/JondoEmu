using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Combat;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// A client that draws the world around its map walks into a map already on its screen: the map's actors come a
/// few at a time after it, not all in the frame the map changes.
/// </summary>
[Collection("MapManager")]
public sealed class OpenWorldMapActorsTests
{
    private const long Character = 8_990_771, Map = 990_771_001;

    private sealed class Source(List<ActorPositionInformation> actors) : IMapInformationSource
    {
        public IReadOnlyList<ActorPositionInformation> Actors(GameSession session, DbCharacter character) => actors.ToArray();
        public int SubAreaOf(long mapId) => 1;
        public IReadOnlyList<MapObstacle> Obstacles(long mapId) => [];
        public IReadOnlyList<House> Houses(long mapId) => [];
        public (InteractiveElement[] Elements, StatedElement[] States) Interactives(GameSession session) => ([], []);
        public IReadOnlyList<FightCommonInformation> Fights(long mapId) => [];
        public MapSpecificComplementaryInformationCase Specific(GameSession session, DbCharacter character)
            => new MapSpecificComplementaryInformationCaseNone();
    }

    private static ActorPositionInformation Actor(long id) => new(new EntityDisposition(100, Direction.South, null, null), null, id);

    private static (GameSession Session, List<GamePayload> Sent) Session()
    {
        var sent = new List<GamePayload>();
        var session = new GameSession(new CombatRecordingCodec(frame => { lock (sent) sent.Add(frame.Content); }),
            CombatRecordingCodec.RequireTypedPacketAsync);
        session.BindAccount(Character, 1);
        session.State.CharacterId = Character;
        session.State.MapId = Map;
        session.EnterWorld();
        return (session, sent);
    }

    private static async Task<List<long>> ShownAsync(List<GamePayload> sent, int count)
    {
        for (int i = 0; i < 100; i++)
        {
            lock (sent)
                if (sent.OfType<GameRolePlayShowActorsEvent>().Sum(e => e.Actors.Count) >= count) break;
            await Task.Delay(20);
        }
        lock (sent) return sent.OfType<GameRolePlayShowActorsEvent>().SelectMany(e => e.Actors).Select(a => a.ActorId).ToList();
    }

    [Fact]
    public async Task An_open_world_client_gets_its_character_with_the_map_and_the_rest_a_few_at_a_time()
    {
        var actors = Enumerable.Range(0, 14).Select(i => Actor(i == 0 ? Character : -1000 - i)).ToList();
        var (session, sent) = Session();
        OpenWorldView.DrawsNeighboursNow(session);
        try
        {
            var messages = new MapInformationMessages(new Source(actors));
            await messages.SendAsync(session, new DbCharacter());
            List<long> first;
            lock (sent) first = sent.OfType<MapComplementaryInformationEvent>().Single().Actors.Select(a => a.ActorId).ToList();
            Assert.Equal(new List<long> { Character }, first);

            // One leaves before its batch goes: it does not come back.
            actors.RemoveAll(a => a.ActorId == -1013);
            var shown = await ShownAsync(sent, 12);
            Assert.Equal(actors.Skip(1).Select(a => a.ActorId).OrderBy(id => id), shown.OrderBy(id => id));
            lock (sent) Assert.All(sent.OfType<GameRolePlayShowActorsEvent>(), e => Assert.InRange(e.Actors.Count, 1, OpenWorldView.ActorsPerBatch));
        }
        finally
        {
            OpenWorldView.Forget(session);
        }
    }

    [Fact]
    public async Task A_client_that_draws_only_its_own_map_gets_every_actor_with_it()
    {
        var actors = Enumerable.Range(0, 14).Select(i => Actor(i == 0 ? Character : -1000 - i)).ToList();
        var (session, sent) = Session();
        await new MapInformationMessages(new Source(actors)).SendAsync(session, new DbCharacter());
        await Task.Delay(100);
        lock (sent)
        {
            Assert.Equal(14, sent.OfType<MapComplementaryInformationEvent>().Single().Actors.Count);
            Assert.Empty(sent.OfType<GameRolePlayShowActorsEvent>());
        }
    }

    [Fact]
    public async Task A_clients_batches_go_one_at_a_time_its_own_maps_first()
    {
        var (session, sent) = Session();
        OpenWorldView.OwnActorsStart(session);
        async Task Batches(bool own, long first)
        {
            for (long id = first; id < first + 3; id++)
            {
                long marker = id;
                await OpenWorldView.PacedAsync(session, own, () => (true, new ContextRemoveElementEvent(marker)));
            }
        }
        var neighbour = Batches(own: false, 100);
        var mine = Batches(own: true, 1);
        await mine;
        OpenWorldView.OwnActorsEnd(session);
        await neighbour;
        List<long> order;
        lock (sent) order = sent.OfType<ContextRemoveElementEvent>().Select(e => e.ElementId).ToList();
        Assert.Equal(new List<long> { 1, 2, 3, 100, 101, 102 }, order);
    }
}
