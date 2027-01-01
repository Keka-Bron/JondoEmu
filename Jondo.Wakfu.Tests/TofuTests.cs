using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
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

    [Fact]
    public void Royal_tofu_checks_the_crowd_before_moving_and_tears_at_eighty_percent_across_stasis()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[27];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 1259);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[1259], 23, origin)]);
        var challengers = Challengers.From(folder);
        var hero = new Challenger(1, ActorKind.Player, 1, 23, origin) { Health = 5000, ActionPoints = 6, MovementPoints = 3 };
        for (int level = 1; level <= Stasis.Highest; level++)
        foreach (var (distance, extra) in new[] { (2, 1), (6, 1), (6, 0) })
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, dungeon.AlwaysCompetitive));
            List<IToClient> told = [];
            var fight = new Fight(1, new Arena(origin, null), [hero, hero with { Id = 2 }], challengers.Of(group, run),
                new HandClock(), _ => Task.CompletedTask)
                { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level), Overheard = told.Add };
            Fighter bird = fight.Fighters.Single(f => f.Who.Breed == 1259);
            bird.Cell = new Cell(0, 0, 0);
            fight.Fighters[0].Cell = new Cell(1, 0, 0);
            fight.Fighters[1].Cell = new Cell(0, distance, 0);
            foreach (var passive in bird.Who.Passives) new SpellRun(fight, passive).Stand(bird);
            fight.Broadcast(FightEvent.FightStart);
            bird.Rise(4 * bird.MostHealth / 5 + extra);
            fight.NewRound();
            bird.StartTurn();
            told.Clear();
            fight.Raise(FightEvent.TurnStart, bird);
            Assert.Equal(distance == 2 ? 1 : 0, told.Count(m => m is SpellCast { SpellId: Cry }));
            MonsterMind.Play(fight, bird);
            Assert.Equal(distance == 2 ? 1 : 0, told.Count(m => m is SpellCast { SpellId: Cry }));
            Assert.Equal(extra == 0, told.Any(m => m is SpellCast { SpellId: 5786 }));
            Assert.True(fight.Fighters[0].Health < fight.Fighters[0].MostHealth, $"S{level}, distance {distance}, extra {extra}: {string.Join(',', told.OfType<SpellCast>().Select(c => c.SpellId))}");
        }
    }
}
