using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

public sealed class AbraknydeTests
{
    [Theory]
    [InlineData(0, 70)]
    [InlineData(2, 70)]
    [InlineData(4, 130)]
    public void The_Abraknelle_shell_depends_on_the_side_of_the_hit(int turn, int loss)
    {
        if (MapTests.Client is not { } folder)
            return;
        var spells = new FightSpells(new SpellBook(folder));
        var hit = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 100) with { ByFacing = false });
        var me = new Challenger(1, ActorKind.Player, 1, 42, new Place(1091, 27, 3, 0)) { Health = 805, ActionPoints = 8, Spells = [hit] };
        // Keep the client's passives, isolating the shell from critical hits, block and elemental resistances.
        var boss = spells.Of(Monster.All(folder)[4107], 38, -2, new Place(1091, 27, 4, 0)) with { Stat = _ => 0 };
        var fight = new Fight(1, new Arena(me.Place, null), [me], [boss], new HandClock(), _ => Task.CompletedTask);
        Fighter player = fight.Fighters[0], target = fight.Fighters[1];
        (player.Cell, target.Cell) = (new Cell(27, 3, 0), new Cell(27, 4, 0));
        target.Direction = (Fight.Towards(target.Cell, player.Cell) + turn) % 8;
        foreach (var passive in boss.Passives)
            new SpellRun(fight, passive).Stand(target);
        int before = target.Health;
        Assert.True(fight.Cast(player, hit, target.Cell));
        Assert.Equal(loss, before - target.Health);
    }
}
