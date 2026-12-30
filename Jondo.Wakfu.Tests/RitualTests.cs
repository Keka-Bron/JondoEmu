using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

public sealed class RitualTests
{
    private static FightSpell From(SpellBook book, int id, bool critical = false) =>
        new(1, id, 57, 3, 1, 4, [.. book.EffectsOf(book.Spell(id)!, 57, critical)])
        { Inside = book.Within, StateOf = book.State };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Fright_leaves_the_target_looking_away(bool critical)
    {
        if (MapTests.Client is not { } client) return;
        var spell = From(new SpellBook(client), 4596, critical);
        var (fight, me, target, _) = Met(spell, (0, 1), (4, 0));
        target.Direction = Fight.Towards(target.Cell, me.Cell);
        Assert.True(fight.Cast(me, spell, target.Cell));
        Assert.Equal(Fight.Towards(me.Cell, target.Cell), target.Direction);
        Assert.True(target.Health < 100);
    }

    [Theory]
    [InlineData(8217, 5)]
    [InlineData(8200, 0)]
    public void The_ritual_uses_the_sadidas_health_around_the_tree_only(int state, int armor)
    {
        if (MapTests.Client is not { } client) return;
        var book = new SpellBook(client);
        var spell = From(book, 8140);
        var (fight, owner, tree, enemy) = Met(spell, (1, 0), (1, 1));
        tree.Team = owner.Team;
        var doll = fight.Summon(owner, Does(EffectAction.Summon, Enemy), owner.Who with { Health = 260 },
            new Cell(3, 0, 0), owner.Team, null)!;
        var mark = Spell(Does(EffectAction.PutState, EffectTargets.InArea, state, 1, -1)) with { StateOf = book.State };
        new SpellRun(fight, mark).Go(owner, tree.Cell);
        Assert.NotNull(tree.InState(state));
        new SpellRun(fight, spell).Go(doll, tree.Cell);
        Assert.Equal(armor, owner.Armor);
        Assert.Equal(0, enemy.Armor);
        Assert.Equal(0, doll.Armor);
        Assert.Equal(state == 8200 ? 3 : 1, tree.Cell.X);
    }
}
