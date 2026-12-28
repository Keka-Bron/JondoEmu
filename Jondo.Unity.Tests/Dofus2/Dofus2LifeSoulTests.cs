using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Soul stones filled and opened, soul gems, potions of the cities (raise, free, heal) and the hunt with scrolls.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2LifeSoulTests
{
    private const int Arena = 4981250, Hand = 1, Tofu = 98, SmallStone = 6987, PerfectStone = 9686, KraloveStone = 9718, GiantKralove = 423;

    private static async Task<EstateSeat> SitAsync(int side = Dofus2Alignment.Neutral, long at = 0)
    {
        var (map, cell) = Dofus2Maps.Start;
        var seat = (await EstateSeat.SitAsync(at == 0 ? map : at, at == 0 ? cell : Dofus2Maps.NearestWalkable(at, 280))).Seat;
        await Dofus2Alignment.SwearAsync(seat.Player, side);
        if (side != Dofus2Alignment.Neutral)
        {
            Dofus2Alignment.Oaths.AddHonour(seat.Id, Honour.Most);
            Dofus2Alignment.Oaths.SetPvp(seat.Id, true);
        }
        Dofus2Souls.Set(seat.Player, Dofus2Souls.Most);
        await seat.ReadAsync();
        return seat;
    }

    private static Task<List<NetworkMessage>> UseAsync(EstateSeat seat, Dofus2Item item) =>
        seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)item.Uid });

    private static Task<List<NetworkMessage>> UseOnAsync(EstateSeat seat, Dofus2Item item, EstateSeat target) =>
        seat.AskAsync(new ObjectUseOnCharacterMessage { ObjectUID = (uint)item.Uid, CharacterId = (uint)target.Player.ActorId });

    // ----- soul stones ----------------------------------------------------------------------------------------

    [Fact]
    public void A_stone_takes_what_its_power_reaches_and_the_kralove_only_its_own()
    {
        if (!EstateSeat.OpenData()) return;
        var strong = Dofus2Monsters.Kind(GiantKralove)!;
        Assert.True(Dofus2Captures.Takes(SmallStone, [(Tofu, 1), (Tofu, 5)]));
        Assert.False(Dofus2Captures.Takes(PerfectStone, []));
        Assert.False(Dofus2Captures.Takes(Tofu, [(Tofu, 1)]));
        Assert.True(Dofus2Captures.Takes(KraloveStone, [(strong.Id, 1), (Tofu, 1)]));
        Assert.False(Dofus2Captures.Takes(9690, [(strong.Id, 1)]));
        Assert.False(Dofus2Captures.Takes(KraloveStone, [(Tofu, 1)]));

        var high = Dofus2Dungeons.All.SelectMany(d => d.Rooms).SelectMany(r => r.Monsters).Select(m => m.Kind)
            .First(k => k.Id != GiantKralove && Dofus2Monsters.GradeOf(k, 1).Level > 100);
        Assert.False(Dofus2Captures.Takes(PerfectStone, [(Tofu, 1), (high.Id, 1)]));
        Assert.True(Dofus2Captures.Takes(9690, [(Tofu, 1), (high.Id, 1)]));

        // A guardian's group has a stone of its own name.
        Assert.Equal(Dofus2Captures.FullStone, Dofus2Captures.FullStoneFor([(Tofu, 1)]));
        var boss = Dofus2Dungeons.All.SelectMany(d => d.Rooms).SelectMany(r => r.Monsters).First(m => m.Kind.Boss).Kind;
        Assert.Equal(Dofus2Captures.GuardianStone, Dofus2Captures.FullStoneFor([(Tofu, 1), (boss.Id, 1)]));
    }

    [Fact]
    public async Task A_group_is_captured_once_and_comes_back_in_the_arena_for_its_owner()
    {
        if (!EstateSeat.OpenData()) return;
        long wild = Dofus2Maps.Start.MapId;
        Assert.True(Dofus2Captures.MayCapture(wild));
        using var seat = await SitAsync();
        using var rival = await SitAsync();
        seat.Give(PerfectStone, 1).Position = Hand;
        rival.Give(PerfectStone, 1).Position = Hand;
        List<Dictionary<int, int>> loot = [[], []];
        Task Try(long map, bool seeks = true, bool called = false) => Dofus2Captures.SettleAsync(map,
            [new Dofus2Captures.Hunter(seat.Player, seeks, false, loot[0]), new Dofus2Captures.Hunter(rival.Player, seeks, false, loot[1])],
            [(Tofu, 3), (Tofu, 2)], called, new Dofus2LifeEstatesTests.Rolls(99));

        await Try(wild, seeks: false);
        await Try(wild, called: true);
        Assert.All(loot, Assert.Empty);
        await seat.ReadAsync();
        await Try(wild);
        Assert.Equal(Dofus2Captures.FullStone, Assert.Single(loot[0]).Key);
        Assert.Empty(loot[1]);
        (await seat.ReadAsync()).One<ObjectDeletedMessage>();
        Assert.Contains(rival.Player.Inventory, i => i.Gid == PerfectStone);

        // The full stone names the monster and its grade the way the client reads them.
        var stone = seat.Give(Dofus2Captures.FullStone);
        var souls = stone.ToObjectItem().Effects.OfType<ObjectEffectDice>().Where(e => e.ActionId == Dofus2Captures.SoulEffect).ToList();
        Assert.Equal([(3u, (uint)Tofu), (2u, (uint)Tofu)], souls.Select(e => (e.DiceNum, e.DiceConst)));

        var refused = await UseAsync(seat, stone);
        Assert.True(refused.Says(1, 13));
        Assert.Contains(stone, seat.Player.Inventory);
        await seat.GoAsync(Arena, Dofus2Maps.NearestWalkable(Arena, 280));
        var before = Dofus2Monsters.On(Arena).ToList();
        var shown = await UseAsync(seat, stone);
        Assert.DoesNotContain(stone, seat.Player.Inventory);
        var group = Assert.Single(Dofus2Monsters.On(Arena).Except(before));
        shown.One<GameRolePlayShowActorMessage>();
        Assert.Equal(2, group.Monsters.Count);
        Assert.True(group.OpenTo(seat.Player));
        Assert.False(group.OpenTo(rival.Player));
        group.Owner = (seat.Id, DateTime.UtcNow.AddSeconds(-1));
        Assert.True(group.OpenTo(rival.Player));
        Dofus2Monsters.Take(group);
    }

    [Fact]
    public async Task A_gem_calls_its_boss_with_the_room_it_waits_in()
    {
        if (!EstateSeat.OpenData()) return;
        var gems = Dofus2Items.All.Where(i => i.TypeId == Dofus2Captures.FullStoneType)
            .Select(i => (i.Id, Line: Dofus2ItemUse.LinesOf(i).FirstOrDefault(l => l.Id == Dofus2ItemUseMore.SoulGem))).Where(g => g.Line.Value > 0).ToList();
        Assert.NotEmpty(gems);
        var (gid, line) = gems.First(g => Dofus2ItemUseMore.RoomWith(g.Line.Value) is { } room && room.Monsters.Count > 1);
        var souls = Dofus2ItemUseMore.SoulsOf(line.Value);
        Assert.Contains(souls, s => s.Monster == line.Value);
        Assert.All(souls, s => Assert.Equal(5, s.Grade));

        using var seat = await SitAsync(at: Arena);
        var gem = seat.Give(gid);
        var before = Dofus2Monsters.On(Arena).ToList();
        await UseAsync(seat, gem);
        var group = Assert.Single(Dofus2Monsters.On(Arena).Except(before));
        Assert.Equal(souls.Count, group.Monsters.Count);
        Dofus2Monsters.Take(group);
    }

    // ----- the potions of the cities --------------------------------------------------------------------------

    /// <summary>Dies: without energy left, a defeat leaves a tomb.</summary>
    private static async Task DieAsync(EstateSeat seat)
    {
        Dofus2Souls.Set(seat.Player, 1);
        await Dofus2Souls.DefeatedAsync(seat.Player, true);
        Assert.True(Dofus2Souls.IsTomb(seat.Player));
        await seat.ReadAsync();
    }

    [Theory]
    [InlineData(1741, 5000)]
    [InlineData(1742, 9999)]
    public async Task Phoenix_blood_raises_the_dead_with_energy(int potion, int energy)
    {
        if (!EstateSeat.OpenData()) return;
        using var healer = await SitAsync(Dofus2Alignment.Bonta);
        healer.Learn(23);
        using var dead = await SitAsync();
        var blood = healer.Give(potion);
        Assert.True((await UseOnAsync(healer, blood, dead)).Says(1, 238)); // Alive.
        await DieAsync(dead);
        await UseOnAsync(healer, blood, dead);
        Assert.False(Dofus2Souls.IsDead(dead.Player));
        Assert.Equal(energy, Dofus2Souls.EnergyOf(dead.Player));
        Assert.Equal(0u, (await dead.ReadAsync()).One<GameRolePlayPlayerLifeStatusMessage>().State);
        Assert.DoesNotContain(blood, healer.Player.Inventory);
    }

    [Fact]
    public async Task The_cities_raise_their_own_and_send_the_others_to_the_phoenix()
    {
        if (!EstateSeat.OpenData()) return;
        using var angel = await SitAsync(Dofus2Alignment.Bonta);
        using var friend = await SitAsync(Dofus2Alignment.Bonta);
        using var demon = await SitAsync(Dofus2Alignment.Brakmar);
        angel.Learn(23);
        await DieAsync(friend);
        await DieAsync(demon);
        const int raiseAllies = 7496, freeEnemies = 7497, freeEnemy = 9897;

        await UseAsync(angel, angel.Give(raiseAllies));
        Assert.False(Dofus2Souls.IsDead(friend.Player));
        Assert.Equal(1000, Dofus2Souls.EnergyOf(friend.Player));
        Assert.True(Dofus2Souls.IsTomb(demon.Player));

        await DieAsync(friend);
        await UseAsync(angel, angel.Give(freeEnemies));
        Assert.True(Dofus2Souls.IsGhost(demon.Player));
        Assert.True(Dofus2Souls.IsTomb(friend.Player));
        Assert.Equal(2u, (await demon.ReadAsync()).One<GameRolePlayPlayerLifeStatusMessage>().State);

        var one = angel.Give(freeEnemy);
        Assert.True((await UseOnAsync(angel, one, friend)).Says(1, 238)); // One of its own.
        Assert.Contains(one, angel.Player.Inventory);
    }

    [Fact]
    public async Task The_healing_potion_of_a_city_is_for_everybody_of_it_on_the_map()
    {
        if (!EstateSeat.OpenData()) return;
        const int half = 9898;
        using var angel = await SitAsync(Dofus2Alignment.Bonta);
        using var friend = await SitAsync(Dofus2Alignment.Bonta);
        using var demon = await SitAsync(Dofus2Alignment.Brakmar);
        angel.Learn(23);
        foreach (var one in new[] { angel, friend, demon }) one.Player.Life = one.Player.MaxLife;
        var potion = angel.Give(half);
        Assert.True((await UseAsync(angel, potion)).Says(0, 225)); // Nobody is hurt.

        friend.Player.Life = demon.Player.Life = 1;
        await friend.ReadAsync();
        await UseAsync(angel, potion);
        Assert.Equal(1 + friend.Player.MaxLife / 2, friend.Player.Life);
        Assert.Equal(1, demon.Player.Life);
        Assert.True((await friend.ReadAsync()).Says(0, 1));
        Assert.DoesNotContain(potion, angel.Player.Inventory);
    }

    // ----- the hunt -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_blank_scroll_marks_an_enemy_and_its_scrolls_find_it()
    {
        if (!EstateSeat.OpenData()) return;
        const int blank = 7412, linked = 7400, compass = 3;
        using var angel = await SitAsync(Dofus2Alignment.Bonta);
        using var friend = await SitAsync(Dofus2Alignment.Bonta);
        using var demon = await SitAsync(Dofus2Alignment.Brakmar);
        var scroll = angel.Give(blank);
        Assert.True((await UseOnAsync(angel, scroll, friend)).Says(1, 238));
        Assert.True((await UseOnAsync(angel, scroll, demon)).Says(0, 21));
        Assert.DoesNotContain(scroll, angel.Player.Inventory);
        var marked = Assert.Single(angel.Player.Inventory, i => i.Gid == linked);
        Assert.Equal(100, marked.Quantity);
        Assert.Equal(Dofus2Alignment.Brakmar, Dofus2ItemEffects.Get(marked, Dofus2Bounties.Side));

        var found = (await UseAsync(angel, marked)).One<CompassUpdatePvpSeekMessage>();
        Assert.Equal((compass, demon.Player.Character.Name), ((int)found.Type, found.MemberName));
        Assert.Equal(Dofus2Interactives.PositionOf(demon.Player.MapId), (found.WorldX, found.WorldY));
        Assert.Equal(99, marked.Quantity);

        Dofus2World.Leave(demon.Connection);
        Assert.True((await UseAsync(angel, marked)).Says(1, 198));
        Assert.Equal(99, marked.Quantity);
    }

    [Theory]
    [InlineData(true, 175)]
    [InlineData(false, 179)]
    public async Task An_execution_order_lasts_until_the_fight_with_its_target(bool won, int line)
    {
        if (!EstateSeat.OpenData()) return;
        using var angel = await SitAsync(Dofus2Alignment.Bonta);
        var order = angel.Give(Dofus2Bounties.ExecutionOrder);
        Assert.True((await UseAsync(angel, order)).Says(1, 198)); // No enemy in the game.
        using var demon = await SitAsync(Dofus2Alignment.Brakmar);
        using var stranger = await SitAsync();
        var named = await UseAsync(angel, order);
        named.One<ObjectModifiedMessage>();
        Assert.Equal(demon.Player.Character.Name, named.One<CompassUpdatePvpSeekMessage>().MemberName);
        Assert.Contains(order, angel.Player.Inventory);

        await Dofus2Bounties.SettleAsync([angel.Player], [stranger.Player]);
        Assert.Contains(order, angel.Player.Inventory);
        await angel.ReadAsync();
        if (won) await Dofus2Bounties.SettleAsync([angel.Player], [demon.Player]);
        else await Dofus2Bounties.SettleAsync([demon.Player], [angel.Player]);
        var over = await angel.ReadAsync();
        Assert.Equal(3u, over.One<CompassResetMessage>().Type);
        Assert.True(over.Says(0, (uint)line));
        Assert.DoesNotContain(order, angel.Player.Inventory);
    }
}
