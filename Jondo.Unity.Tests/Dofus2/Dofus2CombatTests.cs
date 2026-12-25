using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Weapon blows, the states that rule them, the Zobal's masks, the challenges about secondary characters and
/// what a dungeon run adds up to, with the 2.07 client's own data.</summary>
public sealed class Dofus2CombatTests
{
    // Items of the client: a hammer nobody is refused, a staff, a sword that takes action points, a bow with criteria.
    private const int Hammer = 6785, Staff = 4035, Sword = 7199, Bow = 4780;
    private const int Potion = 6965, HammerSkill = 393, BowSkill = 392;
    private const int Incurable = 76, Zobal = 98, Psychopath = 99, Coward = 100, Archer = 101;
    private const int CowardMask = 2879, PsychopathMask = 2880, ZobalMask = 2872;

    private static long _map;
    private static int _middle;

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        Dofus2Items.Open(client);
        Dofus2Challenges.Open(client);
        foreach (long map in Enumerable.Range(0, 2000).Select(i => 80216064L + i).Where(Dofus2Maps.Exists))
            for (int cell = 0; cell < 560; cell++)
            {
                (_map, _middle) = (map, cell);
                if (Enumerable.Range(-2, 5).All(x => Enumerable.Range(-2, 5).All(y => Cell(x, y) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c))))
                    return true;
            }
        Assert.Fail("no clear square on any map looked at");
        return false;
    }

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 9000, Ap = 100, MaxAp = 12, Mp = 6,
        Bot = new Dofus2ArenaBot(id, $"Fighter {id}", 13, 100, 0, [], new EntityLook()),
    };

    private static Dofus2Item Item(int gid) => new() { Uid = gid, Gid = gid, Quantity = 1, Position = Dofus2Weapons.Slot };

    private static Dofus2SpellLevel Blow(int gid) =>
        Dofus2Weapons.BlowOf(Item(gid))! with { CriticalHit = 0, CriticalFailure = 0 };

    private static Dofus2SpellLevel Spell(int id, int level = 6) =>
        (Dofus2Spells.Level(id, level) ?? Dofus2Spells.Level(id, 1))! with { CriticalFailure = 0, CriticalHit = 0 };

    private static void InState(Dofus2Fighter fighter, int state) => fighter.Buffs.Add(new Dofus2Buff
    {
        Uid = (uint)(9000 + state), SpellId = 1, EffectId = 950, State = state, AliveSource = fighter.Id, Turns = -1, Row = new Dofus2EffectRow(950, 0, 0, state, -1, 0, 'P', 0, 0, 0), Source = fighter,
    });

    [Fact]
    public void ABlowHasTheCostRangeCriticalsAndLinesOfItsWeapon()
    {
        if (!Ready()) return;
        var bow = Dofus2Weapons.BlowOf(Item(Bow))!;
        Assert.Equal((0, Bow, 2), (bow.SpellId, bow.WeaponGid, bow.WeaponType));
        Assert.Equal((4, 2, 6), (bow.ApCost, bow.MinRange, bow.Range));
        Assert.Equal((30, 50), (bow.CriticalHit, bow.CriticalFailure));
        Assert.True(bow.NeedsSight);
        Assert.True(bow.CriticalFailureEndsTurn);
        Assert.False(bow.InLine);
        Assert.False(bow.RangeBoosts);
        var hit = Dofus2Effects.Row(Assert.Single(bow.Effects));
        Assert.Equal((100, 6, 14, 'P'), (hit.EffectId, hit.DiceNum, hit.DiceSide, hit.Shape));
        var critical = Dofus2Effects.Row(Assert.Single(bow.Criticals));
        Assert.Equal((12, 20), (critical.DiceNum, critical.DiceSide));
        Assert.Null(Dofus2Weapons.BlowOf(Item(Potion)));
    }

    [Fact]
    public void ASmithmagicPotionTurnsTheBlow()
    {
        if (!Ready()) return;
        var item = Item(Hammer);
        item.Effects.Add((Dofus2ForgedEffects.Converted, 55 * 1000 + 50));
        var hit = Dofus2Effects.Row(Assert.Single(Dofus2Weapons.BlowOf(item)!.Effects));
        Assert.Equal((99, 3, 5), (hit.EffectId, hit.DiceNum, hit.DiceSide));
    }

    [Fact]
    public async Task AHammerHitsTheCrossAndNeverItsWielder()
    {
        if (!Ready()) return;
        var me = Fighter(1, 0, Cell(0, 0));
        var (at, behind, beside, far) = (Fighter(2, 1, Cell(1, 0)), Fighter(3, 1, Cell(2, 0)), Fighter(4, 0, Cell(1, 1)), Fighter(5, 1, Cell(2, 1)));
        var fight = Dofus2Fight.Of(_map, me, at, behind, beside, far);
        await fight.CastAsync(me, Blow(Hammer), at.Cell);
        Assert.All(new[] { at, behind, beside }, f => Assert.InRange(f.Life, 4980, 4994));
        Assert.Equal((5000, 5000, 96), (me.Life, far.Life, me.Ap));
        Assert.False(fight.EndsTurn);
    }

    [Fact]
    public async Task AStaffHitsAcrossTheWayItIsAimed()
    {
        if (!Ready()) return;
        var me = Fighter(1, 0, Cell(0, 0));
        var (at, behind, left, right) = (Fighter(2, 1, Cell(1, 0)), Fighter(3, 1, Cell(2, 0)), Fighter(4, 1, Cell(1, 1)), Fighter(5, 1, Cell(1, -1)));
        await Dofus2Fight.Of(_map, me, at, behind, left, right).CastAsync(me, Blow(Staff), at.Cell);
        Assert.All(new[] { at, left, right }, f => Assert.True(f.Life < 5000));
        Assert.Equal((5000, 5000), (me.Life, behind.Life));
    }

    [Fact]
    public async Task ASwordThatTakesActionPointsHitsWithEachLineFirst()
    {
        if (!Ready()) return;
        var (me, foe) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(1, 0)));
        var fight = Dofus2Fight.Of(_map, me, foe);
        var sword = Blow(Sword);
        Assert.Equal(new[] { 100, 98, 101 }, sword.Effects.Select(e => Dofus2Effects.Row(e).EffectId));
        await Until(() => fight.CastAsync(me, sword, foe.Cell), () => foe.Bonus("ap") < 0);
        Assert.True(foe.Life <= 5000 - 22);
    }

    [Fact]
    public async Task AMasteryAddsToTheWeaponsOfItsTypeAndToNothingElse()
    {
        if (!Ready()) return;
        var (me, foe) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(1, 0)));
        var fight = Dofus2Fight.Of(_map, me, foe);
        // Always the same damage: 100 becomes 100 plus the percent.
        var hammer = Blow(Hammer);
        hammer = hammer with { Effects = [new(hammer.Effects[0]) { ["diceNum"] = 100, ["diceSide"] = 0 }] };
        async Task<int> Hit(Dofus2SpellLevel blow) { int before = foe.Life; await fight.CastAsync(me, blow, foe.Cell); return before - foe.Life; }
        Assert.Equal(100, await Hit(hammer));
        await fight.CastAsync(me, Spell(BowSkill), me.Cell);
        Assert.Equal(100, await Hit(hammer));
        await fight.CastAsync(me, Spell(HammerSkill), me.Cell);
        int percent = Assert.Single(me.Buffs, b => b.EffectId == Dofus2Weapons.Mastery && b.Row.DiceNum == 7).Row.DiceSide;
        Assert.True(percent > 0);
        Assert.Equal(100 + percent, await Hit(hammer));
        Assert.Equal(100, await Hit(hammer with { WeaponGid = 0, WeaponType = 0 }));
    }

    [Fact]
    public void StatesStopBlowsAsTheClientDoes()
    {
        if (!Ready()) return;
        var punch = Dofus2Spells.Level(Dofus2Spells.Punch, 1)!;
        Assert.True(Holding().StatesAllow(punch));
        // 42 keeps from hitting, 41 from casting: the client refuses its spell 0 with either.
        Assert.False(Holding(42).StatesAllow(Blow(Hammer)));
        Assert.False(Holding(41).StatesAllow(Blow(Hammer)));
        Assert.False(Holding(41).StatesAllow(punch));
        Assert.True(Holding(Archer).StatesAllow(Blow(Bow)));
        Assert.False(Holding(Archer).StatesAllow(Blow(Hammer)));
        Assert.False(Holding(Archer).StatesAllow(punch));
        Assert.True(Holding(Archer).StatesAllow(Spell(HammerSkill)));

        static Dofus2Fighter Holding(params int[] states)
        {
            var fighter = Fighter(1, 0, Cell(0, 0));
            foreach (int state in states) InState(fighter, state);
            return fighter;
        }
    }

    [Fact]
    public async Task NothingHealsAnIncurable()
    {
        if (!Ready()) return;
        var (me, foe) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(1, 0)));
        var fight = Dofus2Fight.Of(_map, me, foe);
        // A blow that steals life and one that gives it.
        var steal = With(95);
        var heal = With(108);
        await fight.CastAsync(me, steal, foe.Cell);
        Assert.True(me.Life > 5000);
        int hurt = foe.Life;
        await fight.CastAsync(me, heal, foe.Cell);
        Assert.True(foe.Life > hurt);
        InState(me, Incurable);
        InState(foe, Incurable);
        var (mine, its) = (me.Life, foe.Life);
        await fight.CastAsync(me, heal, foe.Cell);
        Assert.Equal(its, foe.Life);
        await fight.CastAsync(me, steal, foe.Cell);
        Assert.True(foe.Life < its);
        Assert.Equal(mine, me.Life);

        static Dofus2SpellLevel With(int effect)
        {
            var blow = Blow(Hammer);
            return blow with { Effects = [new(blow.Effects[0]) { ["effectId"] = effect, ["diceNum"] = 40, ["diceSide"] = 0 }] };
        }
    }

    [Fact]
    public async Task PuttingOnAMaskTakesTheOtherOff()
    {
        if (!Ready()) return;
        var me = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, me, Fighter(2, 1, Cell(2, 0)));
        foreach (var (mask, state) in new[] { (ZobalMask, Zobal), (CowardMask, Coward), (PsychopathMask, Psychopath), (CowardMask, Coward), (ZobalMask, Zobal) })
        {
            await fight.CastAsync(me, Spell(mask), me.Cell);
            Assert.Equal([state], new[] { Zobal, Psychopath, Coward }.Where(me.Holds));
            // The coward does not strike.
            Assert.Equal(state != Coward, me.StatesAllow(Blow(Hammer)));
        }
    }

    [Theory]
    [InlineData(new[] { 2881, 2882, 2883, 2890, 2893 }, true, false, false)]
    [InlineData(new[] { 2885, 2886, 2891, 2894, 2899 }, false, false, true)]
    [InlineData(new[] { 2887, 2888, 2889, 2892, 2895 }, false, true, false)]
    public void EachMaskHasItsSpells(int[] spells, bool zobal, bool psychopath, bool coward)
    {
        if (!Ready()) return;
        foreach (int id in spells)
            foreach (var (state, allowed) in new[] { (Zobal, zobal), (Psychopath, psychopath), (Coward, coward) })
            {
                var fighter = Fighter(1, 0, Cell(0, 0));
                InState(fighter, state);
                Assert.True(allowed == fighter.StatesAllow(Spell(id)), $"spell {id} in state {state}");
            }
    }

    private static Dofus2Challenges.Member Member(int level) => new(level, 8, false, []);

    [Fact]
    public void ChallengesAboutSecondariesNeedAWideGapOfLevels()
    {
        if (!Ready()) return;
        Dofus2Challenges.Member[] wide = [Member(150), Member(30)], close = [Member(150), Member(31)];
        Assert.True(Dofus2Challenges.Suits(Dofus2Challenges.MuleFirst, wide, [10, 10]));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.MuleFirst, wide, [10]));
        Assert.True(Dofus2Challenges.Suits(Dofus2Challenges.MulesAlive, wide, [10]));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.MuleFirst, close, [10, 10]));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.MulesAlive, close, [10]));
        Assert.False(Dofus2Challenges.Suits(Dofus2Challenges.MulesAlive, [Member(150)], [10]));
        var random = new Random(1);
        var drawn = Enumerable.Range(0, 3000).Select(_ => Assert.Single(Dofus2Challenges.Draw(1, wide, [10, 10], random))).ToList();
        Assert.Contains(Dofus2Challenges.MuleFirst, drawn);
        Assert.Contains(Dofus2Challenges.MulesAlive, drawn);
        Assert.InRange(drawn.Count(id => id == Dofus2Challenges.Gift), 1, 90);
        Assert.All(new[] { Dofus2Challenges.MuleFirst, Dofus2Challenges.MulesAlive, Dofus2Challenges.Gift }, id => Assert.True(Dofus2Challenges.PercentOf(id) > 0));
        Assert.True(Dofus2Challenges.PercentOf(Dofus2Challenges.Gift) < Dofus2Challenges.PercentOf(Dofus2Challenges.MuleFirst));
    }

    [Fact]
    public void ADungeonRunAddsItsChallengesUp()
    {
        const long who = 990_000_901;
        Assert.Null(Dofus2DungeonBonus.Won(who, 5, 0, 0));
        Assert.Equal((5u, 30u, 30u), Told(Dofus2DungeonBonus.Won(who, 5, 1, 30)));
        Assert.Equal((5u, 75u, 75u), Told(Dofus2DungeonBonus.Won(who, 5, 2, 45)));
        // A room without a challenge keeps the sum; another dungeon, or the first room again, begins it.
        Assert.Equal((5u, 75u, 75u), Told(Dofus2DungeonBonus.Won(who, 5, 3, 0)));
        Assert.Equal((6u, 10u, 10u), Told(Dofus2DungeonBonus.Won(who, 6, 2, 10)));
        Assert.Equal((6u, 20u, 20u), Told(Dofus2DungeonBonus.Won(who, 6, 0, 20)));
        Dofus2DungeonBonus.Over(who);
        Assert.Null(Dofus2DungeonBonus.Won(who, 6, 1, 0));
        Dofus2DungeonBonus.Over(who);

        static (uint, uint, uint) Told(ChallengeDungeonStackedBonusMessage? told) => (told!.DungeonId, told.XpBonus, told.DropBonus);
    }

    private static async Task Until(Func<Task> act, Func<bool> done)
    {
        for (int i = 0; i < 60 && !done(); i++) await act();
        Assert.True(done());
    }
}

/// <summary>The incompatibilities of the shared table that name the challenges only the 2.07 has.</summary>
[Collection("Challenges table")]
public sealed class Dofus2CombatClashTests
{
    [Fact]
    public void ASecondaryChallengeIsNotDrawnWithItsLike()
    {
        if (Challenges.Get(Dofus2Challenges.SmallFirst) is null) Challenges.Initialize();
        if (Challenges.Get(Dofus2Challenges.SmallFirst) is null) return;
        Assert.True(Dofus2Challenges.Clash(Dofus2Challenges.MuleFirst, Dofus2Challenges.SmallFirst));
        Assert.True(Dofus2Challenges.Clash(Dofus2Challenges.MulesAlive, Dofus2Challenges.Survivor));
    }
}
