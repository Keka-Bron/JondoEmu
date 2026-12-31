using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The blows of a weapon as a client asks for them and is told of them.</summary>
public sealed partial class Dofus2FightOptionsTests
{
    [Fact]
    public async Task A_weapon_strikes_with_the_messages_of_close_combat()
    {
        if (!await ReadyAsync()) return;
        const int hammer = 6785, bow = 4780;
        using var seat = await Seat.OnAsync(_map, 31);
        var weapon = new Dofus2Item { Uid = -31, Gid = hammer, Quantity = 1, Position = Dofus2Weapons.Slot };
        seat.Player.Inventory.Add(weapon);
        var fight = await AttackAsync(seat);
        await seat.DoAsync(new GameContextReadyMessage());
        var heard = await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        int cell = heard.OfType<GameFightSynchronizeMessage>().Last().Fighters.First(f => f.ContextualId == seat.Id).Disposition.CellId;
        var (x, y) = Dofus2Maps.Point(cell);
        int beside = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }.Select(d => Dofus2Maps.CellAt(x + d.Item1, y + d.Item2))
            .First(c => c is >= 0 and < 560 && Dofus2Maps.IsWalkableInFight(_map, c));
        for (int i = 0; i < 60 && !heard.OfType<GameFightTurnStartMessage>().Any(t => t.Id == seat.Id); i++)
        {
            await Task.Delay(100);
            heard.AddRange(await seat.HeardAsync());
        }

        // Out of reach: the client gets the points of its weapon back with the spell level 0.
        var refused = One<GameActionFightNoSpellCastMessage>(await seat.DoAsync(new GameActionFightCastRequestMessage { SpellId = 0, CellId = cell }));
        Assert.Equal(0u, refused.SpellLevelId);

        // One cannot hold what asks for more than one has.
        seat.Player.Inventory.Remove(weapon);
        var asking = new Dofus2Item { Uid = -32, Gid = bow, Quantity = 1, Position = Dofus2Weapons.Slot };
        seat.Player.Inventory.Add(asking);
        Assert.False(Dofus2ItemCriteria.Meets(seat.Player, Dofus2Items.Template(bow)!));
        Assert.Equal(0u, One<GameActionFightNoSpellCastMessage>(await seat.DoAsync(new GameActionFightCastRequestMessage { SpellId = 0, CellId = beside })).SpellLevelId);
        seat.Player.Inventory.Remove(asking);
        seat.Player.Inventory.Add(weapon);

        var blow = await seat.DoAsync(new GameActionFightCastRequestMessage { SpellId = 0, CellId = beside });
        var told = One<GameActionFightCloseCombatMessage>(blow);
        Assert.Equal((303u, seat.Id, beside, (uint)hammer, false), (told.ActionId, told.SourceId, told.DestinationCellId, told.WeaponGenericId, told.SilentCast));
        Assert.InRange(told.Critical, 1u, 3u);
        Assert.Empty(blow.OfType<GameActionFightSpellCastMessage>());
        Assert.Equal(2, blow.OfType<SequenceStartMessage>().First().SequenceType);
        Assert.Equal(2, blow.OfType<SequenceEndMessage>().First().SequenceType);
        Assert.Contains(blow.OfType<GameActionFightPointsVariationMessage>(), p => p.TargetId == seat.Id && p.Delta == -4);
        await EndAsync(fight, seat);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_secondary_must_kill_and_live(bool byTheLowest)
    {
        if (!await ReadyAsync()) return;
        using var master = await Seat.OnAsync(_map, byTheLowest ? 33 : 35, level: 150);
        using var mule = await Seat.OnAsync(_map, byTheLowest ? 34 : 36, level: 20);
        int cell = master.Player.CellId;
        var (x, y) = Dofus2Maps.Point(cell);
        int beside = new[] { (1, 0), (0, 1), (-1, 0), (0, -1) }.Select(d => Dofus2Maps.CellAt(x + d.Item1, y + d.Item2))
            .First(c => c is >= 0 and < 560 && Dofus2Maps.IsWalkableInFight(_map, c));
        var high = Stand(master.Id, 0, cell, master.Player, 150);
        var low = Stand(mule.Id, 0, 0, mule.Player, 20);
        var foe = Stand(-1, 1, beside);
        var fight = Dofus2Fight.Of(_map, high, low, foe);
        fight.Give([Dofus2Challenges.MuleFirst, Dofus2Challenges.MulesAlive, Dofus2Challenges.Gift]);
        foe.Life = 1;
        await fight.CastAsync(byTheLowest ? low : high, Dofus2Spells.Level(Dofus2Spells.Punch, 1)! with { CriticalFailure = 0 }, beside);
        Assert.False(foe.Alive);
        Assert.Equal(byTheLowest ? null : false, fight.ChallengeState(Dofus2Challenges.MuleFirst));
        Assert.Null(fight.ChallengeState(Dofus2Challenges.MulesAlive));

        if (!byTheLowest) low.Life = 0;
        await fight.WinAsync(master.Player);
        for (int i = 0; i < 100 && fight.ChallengeState(Dofus2Challenges.Gift) is null; i++) await Task.Delay(100);
        Assert.True(fight.ChallengeState(Dofus2Challenges.Gift));
        Assert.Equal(byTheLowest, fight.ChallengeState(Dofus2Challenges.MuleFirst));
        Assert.Equal(byTheLowest, fight.ChallengeState(Dofus2Challenges.MulesAlive));
    }

    [Fact]
    public async Task A_won_dungeon_room_tells_what_its_challenges_add_up_to()
    {
        if (!await ReadyAsync()) return;
        var dungeon = Dofus2Dungeons.All.First(d => d.Rooms.Count > 1 && Dofus2Dungeons.At(d.Rooms[0].Map) is { Index: 0 } && Dofus2Maps.Exists(d.Rooms[0].Map));
        using var seat = await Seat.OnAsync(dungeon.Rooms[0].Map, 37);
        var fight = await AttackAsync(seat);
        await seat.DoAsync(new GameContextReadyMessage());
        await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        fight.Give([Dofus2Challenges.Gift]);
        var heard = await EndAsync(fight, seat);
        // It is told after the end itself, with what the player gets in between.
        for (int i = 0; i < 100 && !heard.OfType<ChallengeDungeonStackedBonusMessage>().Any(); i++)
        {
            await Task.Delay(100);
            heard.AddRange(await seat.HeardAsync());
        }
        var stacked = One<ChallengeDungeonStackedBonusMessage>(heard);
        Assert.Equal((uint)dungeon.Id, stacked.DungeonId);
        Assert.Equal(((uint)fight.ChallengeBonus, (uint)fight.ChallengeBonus), (stacked.XpBonus, stacked.DropBonus));
        Assert.True(stacked.XpBonus > 0);
        Dofus2DungeonBonus.Over(seat.Player.Character.Id);
    }
}
