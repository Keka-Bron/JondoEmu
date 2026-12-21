using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// The levers of the plate gates (content/maps/gates.json «lever») are clicked in the client:
    /// each must reach it declared once, with something to do on it, or the click sends nothing.
    /// </summary>
    [Collection("MapManager")]
    public sealed class PlateGateLeverTests
    {
        [Theory]
        [InlineData(0, false, false, 2)]
        [InlineData(1, false, false, 1)]
        [InlineData(2, false, false, 0)]
        [InlineData(1, true, false, 0)]
        [InlineData(0, false, true, 1)]
        [InlineData(1, false, true, 0)]
        public void Sacred_water_has_a_portion_for_each_delivery(int carried, bool transmuted, bool forged, int missing)
            => Assert.Equal(missing, Jondo.Unity.Server.Managers.Quests.SacredWaterNeeded(carried, transmuted, forged));

        [Theory]
        [InlineData(539599, 2)]
        [InlineData(539605, 36)]
        [InlineData(539609, 41)]
        [InlineData(539612, 28)]
        [InlineData(539615, 26)]
        [InlineData(501591, 0)]
        public void The_cauldron_needs_five_distinct_trades(int element, int job)
            => Assert.Equal(job, Jondo.Unity.Server.Handlers.InteractiveActionHandler.CauldronStationJob(element));

        [Fact]
        public void Underground_plates_require_both_helpers_to_stay_above()
        {
            var gate = new PlateGates.Gate { MapId = 12, Plates = [1, 2, 3, 4], RemoteMap = 34, RemotePlates = [1, 2] };
            Assert.False(gate.Covered([(12,1,1), (12,2,2), (12,3,3), (12,4,4), (34,1,5)]));
            Assert.False(gate.Covered([(12,1,1), (12,2,2), (12,3,3), (12,4,4), (34,1,5), (34,2,4)]));
            Assert.True(gate.Covered([(12,1,1), (12,2,2), (12,3,3), (12,4,4), (34,1,5), (34,2,6)]));
        }

        [Fact]
        public void A_letter_only_counts_on_its_own_plate()
        {
            var gate = new PlateGates.Gate { Plates = [352, 270, 414, 426], PlateCriteria = ["PO=17277", "PO=17278", "PO=17279", "PO=17278"] };
            bool HasA(string condition) => condition == "PO=17278";
            Assert.True(gate.Accepts(270, HasA));
            Assert.True(gate.Accepts(426, HasA));
            Assert.False(gate.Accepts(352, HasA));
            Assert.False(gate.Accepts(414, HasA));
            Assert.False(gate.Accepts(1, HasA));
            Assert.False(new PlateGates.Gate { Plates = [1, 2], PlateCriteria = ["PO=17278"] }.Accepts(1, HasA));
            Assert.True(new PlateGates.Gate { Plates = [1] }.Accepts(1, _ => false));
        }

        private readonly ITestOutputHelper _out;
        public PlateGateLeverTests(ITestOutputHelper output) => _out = output;

        [Theory]
        [InlineData(99094017L, 474833)]
        [InlineData(33818112L, 446294)]
        [InlineData(33819648L, 446296)]
        public void The_lever_is_declared_usable(long map, int lever)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            if (MapManager.GetMapInfo(map) == null) { _out.WriteLine("no world data"); return; }
            var session = GameSession.SinSocket();
            session.State.CharacterLevel = 200;
            using var context = SessionContext.Push(session);
            Interactives.Initialize();
            TeleportManager.Initialize();
            Resources.Initialize();
            InteractiveWays.Forget();
            InteractiveRegistry.Initialize();
            InteractiveMessages.Load();

            var (elements, states) = MapInteractiveMessages.Snapshot(map, 0);
            foreach (var e in elements)
                _out.WriteLine($"declared {e.ElementId} type {e.ElementTypeId} enabled "
                               + string.Join(", ", e.EnabledSkills.Select(s => $"{s.SkillId}/{s.SkillInstanceUid}"))
                               + " disabled " + string.Join(", ", e.DisabledSkills.Select(s => s.SkillId)));
            foreach (var s in states) _out.WriteLine($"placed {s.ElementId} on {s.CellId} state {s.State}");

            var declared = Assert.Single(elements, e => e.ElementId == lever);
            Assert.NotEmpty(declared.EnabledSkills);
        }

        [Fact]
        public async Task Interactive_lever_updates_other_maps_and_their_later_snapshots()
        {
            const long map = 34475272, otherMap = 34475270, thirdMap = 34474246;
            const int lever = 442478, firstDoor = 442493, secondDoor = 442498;
            MapManager.Initialize();
            Interactives.Initialize();
            InteractiveTriggers.Forget();
            InteractiveRegistry.Initialize();
            var session = GameSession.SinSocket();
            using var context = SessionContext.Push(session);
            try
            {
                var declaration = Assert.Single(MapInteractiveMessages.Snapshot(map, 0).Elements, e => e.ElementId == lever);
                Assert.Contains(declaration.EnabledSkills, skill => skill.SkillId == InteractiveTriggers.LeverSkill);
                Assert.Equal(0, Assert.Single(MapInteractiveMessages.Snapshot(otherMap, 0).States,
                    state => state.ElementId == firstDoor).State);

                Assert.True(await InteractiveTriggers.ActivateAsync(map, lever));
                Assert.Equal(1, Assert.Single(MapInteractiveMessages.Snapshot(otherMap, 0).States,
                    state => state.ElementId == firstDoor).State);
                Assert.Equal(1, Assert.Single(MapInteractiveMessages.Snapshot(thirdMap, 0).States,
                    state => state.ElementId == secondDoor).State);
                await Task.Delay(1500);
                Assert.Equal(0, Assert.Single(MapInteractiveMessages.Snapshot(map, 0).States,
                    state => state.ElementId == lever).State);
                Assert.Equal(1, Assert.Single(MapInteractiveMessages.Snapshot(otherMap, 0).States,
                    state => state.ElementId == firstDoor).State);
            }
            finally { InteractiveTriggers.Forget(); }
        }

        [Fact]
        public async Task Interactive_use_broadcasts_the_door_change_to_players_on_the_other_map()
        {
            const long map = 34475272, otherMap = 34475270;
            const int lever = 442478, door = 442493;
            MapManager.Initialize();
            Interactives.Initialize();
            InteractiveTriggers.Forget();
            InteractiveRegistry.Initialize();
            await using var actor = await ClientPipe.OpenAsync(8853290001, 8853290001, map);
            await using var viewer = await ClientPipe.OpenAsync(8853290002, 8853290002, otherMap);
            actor.Session.State.ElementsUsed.Add(lever);
            using var context = SessionContext.Push(actor.Session);
            try
            {
                var registered = Assert.Single(InteractiveRegistry.OnMap(map), e => e.Element.Id == lever);
                var skill = Assert.Single(registered.Actions, a => a.Kind == InteractiveActionKind.MapTrigger);
                await actor.DispatchAsync(new InteractiveUseRequest(skill.SkillInstanceId, lever, null),
                    new GameEntryService(actor.Session, new GameEntryBackend()));

                var changed = await viewer.NextEvent<StatedElementUpdatedEvent>();
                Assert.Equal(door, changed.StatedElement!.ElementId);
                Assert.Equal(1, changed.StatedElement.State);
            }
            finally { InteractiveTriggers.Forget(); }
        }
    }
}
