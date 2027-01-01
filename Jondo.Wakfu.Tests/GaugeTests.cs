using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What each breed gathers is drawn beside the heart, and its state has the same number on its icon.</summary>
public sealed class GaugeTests
{
    private const int Sram = 4, SramResource = 66, WeakPoint = 3114, DeadlyAttack = 4581, LethalAttack = 4583, FirstBlood = 4588, Execution = 4586, ColdBlood = 4590, Hemorrhage = 3125;

    private static readonly Lazy<(SpellBook Book, FightSpells Spells, IReadOnlyDictionary<int, Breed> Breeds)?> Client = new(() =>
        MapTests.Client is not { } folder ? null : (new SpellBook(folder), new FightSpells(new SpellBook(folder), Monster.All(folder)), Breed.All(folder)));

    /// <summary>A fight of somebody of a breed, in what its breed is always in, and what its client has of the gauge.</summary>
    private sealed class Stage
    {
        private readonly List<IToClient> _told = [];
        private readonly HashSet<long> _there = [];
        private readonly int _stat;
        private int _read;
        private long _known;

        public Fight Fight { get; }
        public Fighter Me => Fight.Fighters[0];
        public FightSpell[] Known { get; }

        /// <summary>The number on the screen of the player, which the client writes again only as something that lasts is put on it or goes.</summary>
        public long Drawn { get; private set; }

        public Stage(int breed, int stat, int level, Random lots, int passives, int health)
        {
            (_, FightSpells spells, IReadOnlyDictionary<int, Breed> breeds) = Client.Value!.Value;
            _stat = stat;
            Known = [.. spells.OfBreed(breed, level).Select(Anywhere)];
            var here = new Place(1, 0, 0, 0);
            var player = new Challenger(1, ActorKind.Player, breed, level, here)
            {
                Health = 20_000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6, Spells = Known, Stat = which => which == FighterStat.CriticalHit ? 30 : 0,
                Passives = [.. breeds[breed].States.Select(each => spells.Being(each.State, each.Level)), .. spells.PassivesOf(breed, level).OrderBy(_ => lots.Next()).Take(passives)],
            };
            Challenger Foe(int id) => new(id, ActorKind.Monster, 17, level, here) { Health = health, ActionPoints = 6 };
            Fight = new Fight(1, new Arena(here, null), [player], [Foe(-1), Foe(-2), Foe(-3)], new HandClock(), _ => Task.CompletedTask) { Lots = lots, Overheard = _told.Add };
            (Me.Cell, Fight.Fighters[1].Cell, Fight.Fighters[2].Cell, Fight.Fighters[3].Cell) = (new Cell(0, 0, 0), new Cell(2, 0, 0), new Cell(3, 1, 0), new Cell(-2, 1, 0));
            foreach (FightSpell each in player.Passives)
                new SpellRun(Fight, each).Stand(Me);
            Fight.Raise(FightEvent.FightStart, Me);                 // what its third bar has comes with it: the dial, the masks, the portals
            See();
        }

        public static FightSpell Anywhere(FightSpell spell) => spell with
        {
            Cost = Math.Min(spell.Cost, 12), MovementCost = 0, MinRange = 0, MaxRange = 40, InLineOnly = false, NeedsSight = false, PerTurn = 0, PerTarget = 0, Cooldown = 0,
        };

        public int Ours => Me.Stat((FighterStat)_stat);

        /// <summary>Goes over what has been told since the last time, as the client does (aVD, aVO and bmL.a).</summary>
        public void See()
        {
            for (; _read < _told.Count; _read++)
                switch (_told[_read])
                {
                    case EffectExecution { Kind: EffectAction.AnyGain or EffectAction.AnyLoss } change when change.TargetId == Me.Id && change.Detail.Contains((12, _stat)):
                        _known += (change.Kind == EffectAction.AnyGain ? 1 : -1) * change.Detail.Single(each => each.Field == 25).Value;
                        break;
                    case EffectExecution { Uid: > 0 } put when put.TargetId == Me.Id:   // put on as it is carried out, and not as it is announced
                        _there.Add(put.Uid);
                        Drawn = _known;
                        break;
                    case EffectRemoval gone when _there.Remove(gone.Effect.Uid):
                        Drawn = _known;
                        break;
                }
        }

        public void Cast(int spell, Fighter at)
        {
            (Me.ActionPoints, Me.WakfuPoints) = (12, 12);
            Assert.True(Fight.Cast(Me, Known.Single(each => each.Id == spell), at.Cell));
            See();
        }
    }

    /// <summary>A player saw 105 beside the heart and 5 on the icon: with an Execution the state was told first, and the gauge after it was not drawn again.</summary>
    [Fact]
    public void The_weak_points_beside_the_heart_are_those_of_the_icon()
    {
        if (Client.Value is null)
            return;
        var stage = new Stage(Sram, SramResource, 200, new Random(1), passives: 0, health: 400_000);
        Fighter foe = stage.Fight.Fighters[1];
        new SpellRun(stage.Fight, stage.Known.Single(each => each.Id == FirstBlood)).Go(stage.Me, foe.Cell);
        foreach ((int spell, int left) in new[] { (DeadlyAttack, 35), (DeadlyAttack, 60), (DeadlyAttack, 85), (LethalAttack, 105), (Execution, 5) })
        {
            stage.Cast(spell, foe);
            Assert.Equal((left, left, (long)left), (stage.Me.InState(WeakPoint)?.Level ?? 0, stage.Ours, stage.Drawn));
        }
    }

    /// <summary>Cold Blood takes the blood of its target first, which says nothing of the gauge, and then there may be no room for what would have said it.</summary>
    [Fact]
    public void Cold_Blood_fills_the_gauge_too()
    {
        if (Client.Value is not { } client)
            return;
        var stage = new Stage(Sram, SramResource, 200, new Random(1), passives: 0, health: 400_000);
        Fighter foe = stage.Fight.Fighters[1];
        for (int more = 0; more < 7; more++)
            stage.Cast(DeadlyAttack, foe);
        new SpellRun(stage.Fight, client.Spells.With(new FightSpell(1, 1, 200, 0, 0, 5, [SpellRunTests.Does(EffectAction.PutState, SpellRunTests.Enemy, Hemorrhage, 40)]))).Go(stage.Me, foe.Cell);
        Assert.Equal((175, 40), (stage.Ours, foe.InState(Hemorrhage)!.Level));
        stage.Cast(ColdBlood, foe);
        Assert.Equal((200, 200, 200L), (stage.Me.InState(WeakPoint)!.Level, stage.Ours, stage.Drawn));
    }

    /// <summary>That of an Eliotrope counts the spells that have gone by its portals, and that of a Bellaphone is the charge of its dragons, which are for who has earned them.</summary>
    /// <param name="onceMore">The row that puts one more on.</param>
    /// <param name="keeps">The state that hands the level on to the gauge.</param>
    [Theory]
    [InlineData(18, 58, 7820, 351704, 0)]
    [InlineData(20, 69, 9420, 421137, 9416)]
    public void The_gauges_that_go_up_one_by_one_are_drawn_too(int breed, int stat, int counter, int onceMore, int keeps)
    {
        if (Client.Value is not { } client)
            return;
        var stage = new Stage(breed, stat, 200, new Random(1), passives: 0, health: 400_000);
        if (keeps > 0)
            new SpellRun(stage.Fight, client.Spells.Being(keeps, 1)).Stand(stage.Me);
        foreach (int times in new[] { 1, 2 })
        {
            new SpellRun(stage.Fight, client.Spells.With(new FightSpell(1, 1, 200, 0, 0, 5, [client.Book.Effect(onceMore)! with { Criterion = "" }]))).Go(stage.Me, stage.Me.Cell);
            stage.See();
            Assert.Equal((times, times, (long)times), (stage.Me.InState(counter)?.Level ?? 0, stage.Ours, stage.Drawn));
        }
    }

    /// <summary>However its spells get mixed, and with whichever passives, the number beside the heart is what there is, and that of the icon when there is one.</summary>
    /// <param name="states">Any of them: the Eniripsa has one or the other.</param>
    [Theory]
    [InlineData(1, 54, 6345)]                                // Feca, Inner Peace
    [InlineData(2, 59)]                                      // Osamodas, how many it has summoned
    [InlineData(3, 64, 8552)]                                // Enutrof, Treasures
    [InlineData(4, 66, 3114)]                                // Sram, Weak Point
    [InlineData(5, 55, 6759)]                                // Xelor, Current Hour
    [InlineData(6, 60, 3683)]                                // Ecaflip, Lucky Day
    [InlineData(7, 65, 3869, 3878)]                          // Eniripsa, Propagator
    [InlineData(8, 67, 3442)]                                // Iop, Concentration
    [InlineData(9, 56, 7792)]                                // Cra, Precision
    [InlineData(10, 61)]                                     // Sadida, how many plants more it may have
    [InlineData(13, 57, 7919)]                               // Rogue, Powder
    [InlineData(14, 62)]                                     // Masqueraider, the turn of its mask
    [InlineData(19, 63)]                                     // Huppermage, its last rune
    public void The_gauge_of_a_breed_is_always_what_there_is(int breed, int stat, params int[] states)
    {
        if (Client.Value is null)
            return;
        int most = 0;
        for (int seed = 0; seed < 8; seed++)
        {
            var lots = new Random(seed);
            var stage = new Stage(breed, stat, seed % 2 == 0 ? 200 : 60, lots, passives: seed, health: seed < 5 ? 400_000 : 6_000);
            void Check(string after)
            {
                stage.See();
                int ours = stage.Ours;
                most = Math.Max(most, ours);
                Assert.True(stage.Drawn == ours && (states.Length == 0 || states.Sum(each => stage.Me.InState(each)?.Level ?? 0) == ours),
                    $"{after}, seed {seed}: drawn {stage.Drawn}, there are {ours}, states {string.Join(", ", states.Select(each => $"{each}: {stage.Me.InState(each)?.Level}"))}");
            }

            for (int turn = 1; turn < 25 && !stage.Fight.Over; turn++)
            {
                stage.Fight.Raise(FightEvent.RoundStart, stage.Me);
                stage.Fight.Age(stage.Me, starting: true);
                stage.Fight.Raise(FightEvent.TurnStart, stage.Me);
                Check("as a turn starts");
                for (int cast = 0; cast < 4 && stage.Fight.Fighters.Where(each => each.Team == 1 && each.Alive).OrderBy(_ => lots.Next()).FirstOrDefault() is { } foe; cast++)
                {
                    (stage.Me.ActionPoints, stage.Me.WakfuPoints) = (12, 12);
                    FightSpell[] known = [.. stage.Me.Castable.Select(Stage.Anywhere)];
                    FightSpell spell = known[lots.Next(known.Length)];
                    stage.Fight.Cast(stage.Me, spell, lots.Next(3) switch { 0 => foe.Cell, 1 => stage.Me.Cell, _ => new Cell(lots.Next(-4, 5), lots.Next(-4, 5), 0) });
                    Check($"after {spell.Id}");
                }

                stage.Fight.Raise(FightEvent.TurnEnd, stage.Me);
                stage.Fight.Age(stage.Me, starting: false);
                stage.Me.Heal(1_000_000);
                Check("as a turn ends");
            }
        }

        Assert.True(most > 0, "it has never had any");
    }
}
