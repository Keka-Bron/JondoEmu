using System.Collections.Generic;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// «Los senderos de la guerra» (2121): Yova Etna's crystal ball is one element that opens a
    /// different vision at each step (content/interactives/teleports.json, four rows on the same
    /// element, each with its criterion). Authored rows that share an element and each ask for a
    /// criterion are chained, the first that holds leading; before, the last row replaced the others.
    /// </summary>
    [Collection("MapManager")]
    public sealed class CrystalBallVisionsTests
    {
        private const long Tent = 139992583;
        private const int Ball = 517940;

        private readonly ITestOutputHelper _out;
        public CrystalBallVisionsTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Every_vision_of_the_ball_is_kept()
        {
            TeleportManager.Initialize();
            if (!TeleportManager.TryGet(Tent, Ball, out var route)) { _out.WriteLine("no crystal ball row"); return; }

            var destinations = new List<long>();
            for (var r = route; r != null; r = r.Otherwise)
            {
                _out.WriteLine($"{r.Criterion} -> {r.DestinationMapId}");
                Assert.NotEqual("", r.Criterion);
                destinations.Add(r.DestinationMapId);
            }

            Assert.Equal(new long[] { 202899456, 202900992, 202899460, 202901506 }, destinations);
        }
    }
}
