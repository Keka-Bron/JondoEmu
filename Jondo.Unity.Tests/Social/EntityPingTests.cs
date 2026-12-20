using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social;

public sealed class EntityPingTests
{
    [Fact]
    public async Task Only_the_sender_and_same_map_party_receive_the_mark_then_the_pinger()
    {
        const long map = 8_873_555_001, sender = 300000000192, target = 290000000003;
        await using var a = await ClientPipe.OpenAsync(8_873_000_001, sender, map, "Ping-Uno");
        await using var b = await ClientPipe.OpenAsync(8_873_000_002, target, map, "Ping-Dos");
        await using var c = await ClientPipe.OpenAsync(8_873_000_003, 8_873_100_003, map, "Ping-Tres");
        var party = Parties.Create(sender);
        try
        {
            Assert.True(Parties.Invite(party, target, sender));
            Assert.True(Parties.Accept(party, target));
            await a.DispatchAsync(new EntityPingRequest(9, target));
            await a.DispatchAsync(new EntityPingRequest(4, 0));
            await a.DispatchAsync(new EntityPingRequest(4, target));
            foreach (var reader in new[] { a, b })
            {
                var mark = await reader.NextEvent<FightPingsEvent>();
                Assert.Empty(mark.PingsByCells);
                Assert.Equal(new KeyValuePair<long, int>(target, 4), Assert.Single(mark.PingsByEntities));
                Assert.Equal(new EntityPingedEvent(target, sender), await reader.NextEvent<EntityPingedEvent>());
            }
            b.Session.State.MapId++;
            await a.DispatchAsync(new EntityPingRequest(0, target));
            Assert.Equal(0, (await a.NextEvent<FightPingsEvent>()).PingsByEntities[target]);
            await a.NextEvent<EntityPingedEvent>();
            await Task.WhenAll(a.Quiet(), b.Quiet(), c.Quiet());
        }
        finally { Parties.Dissolve(party); }
    }
}
