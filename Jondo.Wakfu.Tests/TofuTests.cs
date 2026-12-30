using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The cry of the Royal Tofu and of Claud Sharpe, its archmonster, which their own state casts.</summary>
public sealed class TofuTests
{
    private const int Cry = 1155, Ultra = 4414;

    /// <summary>
    /// The client draws a spell when it is told that somebody casts it, and does nothing by itself with an effect that casts one (426): with
    /// only the blows told, nobody was seen to cry. By the client's own condition it takes two of the others within three cells.
    /// </summary>
    [Theory]
    [InlineData(1259, 2, true)]
    [InlineData(4101, 2, true)]
    [InlineData(1259, 9, false)]
    public void A_spell_that_a_state_casts_is_shown_before_its_blows(int kind, int second, bool cries)
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var spells = new FightSpells(new SpellBook(folder), kinds);
        var place = new Place(1, 0, 0, 0);
        List<IToClient> told = [];
        Challenger[] players = [.. Enumerable.Range(1, 2).Select(id => new Challenger(id, ActorKind.Player, 1, 23, place) { Health = 5_000, ActionPoints = 6, MovementPoints = 3 })];
        var fight = new Fight(1, new Arena(place, null), players, [spells.Of(kinds[kind], 23, -1, place)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = told.Add };
        Fighter tofu = fight.Fighters.Single(each => each.Id == -1);
        (tofu.Cell, fight.Fighters.Single(each => each.Id == 1).Cell, fight.Fighters.Single(each => each.Id == 2).Cell) = (new Cell(0, 0, 0), new Cell(1, 0, 0), new Cell(0, second, 0));
        new SpellRun(fight, spells.Being(Ultra, 1)).Stand(tofu);
        told.Clear();
        fight.Raise(FightEvent.TurnStart, tofu);

        int shown = told.FindIndex(each => each is SpellCast { SpellId: Cry, CasterId: -1 }), hit = told.FindIndex(each => each is EffectExecution { Kind: EffectKind.AirDamage });
        Assert.Equal(cries, hit >= 0);
        Assert.Equal(cries, shown >= 0 && shown < hit);
        Assert.Equal(cries ? 1 : 0, told.Count(each => each is SpellCast));
        Assert.Equal(cries ? tofu.Who.ActionPoints - 4 : tofu.Who.ActionPoints, tofu.ActionPoints);       // and it is paid for

        // Back beside it, as with a wall behind them, they do not hear it twice in the same turn.
        (fight.Fighters.Single(each => each.Id == 1).Cell, fight.Fighters.Single(each => each.Id == 2).Cell) = (new Cell(1, 0, 0), new Cell(0, second, 0));
        MonsterMind.Play(fight, tofu);
        Assert.Equal(cries ? 1 : 0, told.Count(each => each is SpellCast { SpellId: Cry }));
    }
}
