using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>A connection gone, or back to the character list, in the middle of a harvest.</summary>
    [Collection("MapManager")]
    public sealed class GatheringInterruptedTests
    {
        private static Resources.Resource AResource(int skip)
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            Interactives.Initialize();
            Resources.Initialize();
            return MapManager.Maps.Keys.OrderBy(id => id).SelectMany(Resources.On)
                .Where(r => !r.IsCopy && r.LevelMin <= 1 && r.Yield == 0 && r.JobId != WorkshopHandler.BaseJob)
                .Skip(skip).First();
        }

        private static GameSession Player(long account, Resources.Resource resource, List<GameEvent> events)
        {
            var codec = new GameCodec();
            var session = new GameSession(codec, bytes =>
            {
                lock (events) if (codec.Decode(bytes).Content is GameEvent sent) events.Add(sent);
                return Task.CompletedTask;
            });
            session.BindAccount(account, 1);
            session.State.CharacterId = account + 1_000_000;
            session.State.MapId = resource.MapId;
            session.State.CellId = Enumerable.Range(0, 560).First(cell => GatheringHandler.InReach(cell, resource));
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            return session;
        }

        private static Task Gather(GameSession session, Resources.Resource resource)
            => GatheringHandler.GatherAsync(session, resource.ElementId, resource.SkillId,
                Interactives.SkillInstanceOf(resource.ElementId));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task The_resource_is_free_at_once_and_anybody_can_gather_it(bool backToTheList)
        {
            var resource = AResource(backToTheList ? 1 : 0);
            var seen = new List<GameEvent>();
            var leaver = Player(8_968_000_001 + (backToTheList ? 10 : 0), resource, new());
            var other = Player(8_968_000_002 + (backToTheList ? 10 : 0), resource, seen);
            try
            {
                await Gather(leaver, resource);
                Assert.Equal(ResourceState.Busy, Resources.StateOf(resource.MapId, resource.ElementId));
                lock (seen) seen.Clear();

                if (backToTheList) await new GameEntryBackend().RemoveFromMapAsync(leaver);
                else await SessionTeardown.LeaveAsync(leaver, "Test");

                Assert.Null(leaver.State.Harvest);
                Assert.Equal(ResourceState.Full, Resources.StateOf(resource.MapId, resource.ElementId));
                lock (seen)
                    Assert.Contains(seen.OfType<StatedElementUpdatedEvent>(),
                        e => e.StatedElement!.ElementId == resource.ElementId && e.StatedElement.State == (int)ResourceState.Full);

                await Gather(other, resource);
                Assert.NotNull(other.State.Harvest);
                Assert.Equal(ResourceState.Busy, Resources.StateOf(resource.MapId, resource.ElementId));
            }
            finally
            {
                other.State.CancelHarvest();
                leaver.State.CancelHarvest();
                SessionRegistry.Unregister(other);
                SessionRegistry.Unregister(leaver);
            }
        }
    }
}
