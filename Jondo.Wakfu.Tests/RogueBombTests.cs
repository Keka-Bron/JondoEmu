using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The bombs of a rogue among what the others of its team have called.</summary>
public sealed class RogueBombTests
{
    private const int Rogue = 13, Xelor = 5, Tofu = 4, Bomb = 7923, ShotOfAir = 6473, SinistroSpell = 777, Sinistro = 1422, Highest = 10;
    private static readonly int[] Bombs = [3795, 3796, 3797];

    private readonly List<IToClient> _told = [];

    /// <summary>
    /// A bomb evolves as the next turn of its rogue begins, with twice as much damage: it gains as many levels as it has. In everybody else's turn what that one had called
    /// became a bomb as well, of the level of ours, and as big.
    /// </summary>
    [Fact]
    public void A_bomb_grows_in_the_turn_of_its_rogue_and_the_creatures_of_others_do_not()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, rogue, xelor) = Begin(folder);
        fight.Raise(FightEvent.RoundStart, rogue);       // it gets the powder that its bombs are made of
        StartOf(fight, rogue);
        foreach (Cell at in new Cell[] { new(4, 4, 0), new(4, 4, 0), new(4, 4, 0), new(2, 2, 0) })
            Cast(fight, rogue, ShotOfAir, at);
        Fighter bomb = fight.Fighters.Single(each => Bombs.Contains(each.Who.Breed));
        Cast(fight, xelor, SinistroSpell, new Cell(-3, 2, 0));
        Fighter sinistro = fight.Fighters.Single(each => each.Who.Breed == Sinistro);
        int level = Level(bomb);
        Assert.InRange(level, 1, Highest / 2);

        for (int turn = 0; turn < 2; turn++)
        {
            StartOf(fight, xelor);
            Assert.Equal((level, 0), (Level(bomb), Level(sinistro)));
        }

        StartOf(fight, rogue);
        Assert.Equal((2 * level, 0), (Level(bomb), Level(sinistro)));
        Assert.DoesNotContain(_told.OfType<EffectApplication>(), each => each.Effect.TargetId == sinistro.Id && each.Effect.EffectUid is > 358000 and < 358040);   // its size
    }

    private static int Level(Fighter fighter) => fighter.InState(Bomb)?.Level ?? 0;

    private static void StartOf(Fight fight, Fighter fighter)
    {
        fight.Age(fighter, starting: true);
        fight.Raise(FightEvent.AnyTurnStart, fighter);
        fight.Raise(FightEvent.TurnStart, fighter);
    }

    private static void Cast(Fight fight, Fighter who, int spell, Cell at)
    {
        (who.ActionPoints, who.WakfuPoints) = (12, 12);
        FightSpell known = who.Who.Spells.First(each => each.Id == spell);
        Assert.True(fight.Cast(who, known with { MovementCost = 0, MinRange = 0, MaxRange = 40, InLineOnly = false, NeedsSight = false, PerTurn = 0, PerTarget = 0 }, at));
    }

    private (Fight Fight, Fighter Rogue, Fighter Xelor) Begin(string folder)
    {
        var spells = new FightSpells(new SpellBook(folder), Monster.All(folder));
        var breeds = Breed.All(folder);
        var here = new Place(1, 0, 0, 0);
        Challenger Player(int breed, int id) => new(id, ActorKind.Player, breed, 200, here)
        {
            Health = 200_000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6, Spells = [.. spells.OfBreed(breed, 200)], Stat = which => which == FighterStat.Control ? 3 : 0,
            Passives = [.. breeds[breed].States.Select(each => spells.Being(each.State, each.Level))],
        };
        var fight = new Fight(1, new Arena(here, null), [Player(Rogue, 1), Player(Xelor, 2)], [new Challenger(-1, ActorKind.Monster, Tofu, 200, here) { Health = 9_000_000 }],
            new HandClock(), _ => Task.CompletedTask) { Overheard = _told.Add, Lots = new Random(1) };
        Fighter rogue = fight.Fighters[0], xelor = fight.Fighters[1];
        (rogue.Cell, xelor.Cell, fight.Fighters[2].Cell) = (new Cell(0, 0, 0), new Cell(-3, 0, 0), new Cell(4, 4, 0));
        foreach (Fighter each in new[] { rogue, xelor })
            foreach (FightSpell passive in each.Who.Passives)
                new SpellRun(fight, passive).Stand(each);
        fight.Raise(FightEvent.FightStart, rogue);
        return (fight, rogue, xelor);
    }
}
