using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

public sealed class NightWatchTests
{
    [Theory]
    [InlineData(3813, 3837, true)]
    [InlineData(3813, 3836, false)]
    [InlineData(3836, 3837, true)]
    [InlineData(3836, 18, false)]
    [InlineData(17, 3837, false)]
    public void Only_the_larvas_released_parasite_survives_its_host(int host, int breed, bool survives)
    {
        var (fight, larva, other, player) = Party();
        larva.Who = larva.Who with { Breed = host };
        var call = Does(EffectAction.Summon, EffectTargets.InArea, breed);
        var child = fight.Summon(larva, call, other.Who with { Breed = breed }, new Cell(1, 0, 0), larva.Team, null)!;
        Assert.False(child.ReleasedParasite);
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, Enemy, 200))).Go(player, larva.Cell);
        Assert.False(larva.Alive);
        Assert.Equal(survives, child.Present);
        Assert.Equal(survives, child.ReleasedParasite);
        Assert.Same(larva, child.Summoner);
    }
}
