using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A marker held for so many minutes (items/lifetimes.json) leaves the bag once they are up, on
    /// the heartbeat or on the server's own clock: what it hid comes back.
    /// </summary>
    [Collection("MapManager")]
    public sealed class ItemLifetimeTickTests : IDisposable
    {
        private const int Marker = 23631;

        public void Dispose() => ItemLifetimes.Forget();

        [Fact]
        public async Task The_server_s_clock_takes_a_marker_whose_hour_is_up_with_no_heartbeat()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            ItemLifetimes.Use(new Dictionary<int, int> { [Marker] = 60 });
            const long account = 8_900_000_317;
            long character = DatabaseManager.CreateCharacter(account, 1, "Marca-Uno", 4, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, 191105026, 100, 0, 0, Array.Empty<(int, int)>());
            Assert.True(character > 0);
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(account, character, 990_100_177, "Marca-Uno");
                using (SessionContext.Push(pipe.Session))
                {
                    Assert.True(await Equipment.GiveAsync(pipe.Session, Marker, 1));
                    var marker = Equipment.All(pipe.Session).Single(i => i.Template == Marker);
                    long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    Assert.Contains(marker.Effects, e => e.Effect == Equipment.ReceivedOn);

                    // Still held within its hour...
                    await AlterationHandler.TickAsync(pipe.Session);
                    Assert.Contains(Equipment.All(pipe.Session), i => i.Template == Marker);

                    // ...and gone once it is up, by the server's own clock: a client in the background
                    // sends no heartbeat.
                    var old = marker.Effects.Select(e => e.Effect == Equipment.ReceivedOn
                        ? new Equipment.ItemEffect(e.Effect, now - 3601, 0, 0) : e).ToList();
                    Assert.True(Equipment.Rewrite(pipe.Session, marker, marker.Quantity, old));
                    await AlterationHandler.TickAllAsync();
                    Assert.DoesNotContain(Equipment.All(pipe.Session), i => i.Template == Marker);
                }
            }
            finally
            {
                DatabaseManager.DeleteCharacter(character, account);
            }
        }
    }
}
