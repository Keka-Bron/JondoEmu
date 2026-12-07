using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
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
    }
}
