using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The end of a fight comes once the last blow has been seen, and the marks of a fight go as they came.</summary>
public sealed partial class Dofus2FightOptionsTests
{
    private const int Rogue = 13;

    /// <summary>Two characters in a fight against two monsters, begun.</summary>
    private static async Task<Dofus2Fight> TogetherAsync(Seat leader, Seat friend)
    {
        var fight = await AttackAsync(leader);
        fight.LongestBlow = TimeSpan.FromMinutes(1);
        await leader.DoAsync(new GameContextReadyMessage());
        await friend.DoAsync(Join(fight, leader.Id));
        await friend.DoAsync(new GameContextReadyMessage());
        foreach (var seat in new[] { leader, friend }) await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        foreach (var seat in new[] { leader, friend }) await seat.HeardAsync();
        return fight;
    }

    private static Task<List<NetworkMessage>> PlayedAsync(Seat seat, int action) =>
        seat.DoAsync(new GameActionAcknowledgementMessage { Valid = true, ActionId = action });

    /// <summary>The last sequence a client is given: its own character's, after everything that happened.</summary>
    private static int LastOf(Seat seat, List<NetworkMessage> heard)
    {
        int last = heard.FindLastIndex(m => m is SequenceEndMessage), death = heard.FindLastIndex(m => m is GameActionFightDeathMessage);
        Assert.True(death >= 0 && death < last);
        var end = (SequenceEndMessage)heard[last];
        Assert.Equal(seat.Id, end.AuthorId);
        Assert.DoesNotContain(heard, m => m is GameFightEndMessage or GameContextDestroyMessage);
        return (int)end.ActionId;
    }

    [Fact]
    public async Task Each_player_has_its_results_when_its_own_client_has_shown_the_last_blow()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 61);
        using var friend = await Seat.OnAsync(_map, 62);
        var fight = await TogetherAsync(leader, friend);
        await fight.WinAsync(leader.Player);
        int leaders = LastOf(leader, await leader.HeardAsync()), friends = LastOf(friend, await friend.HeardAsync());

        // What it acknowledges of before (its own last cast, a walk) is not the end yet.
        Assert.DoesNotContain(await PlayedAsync(leader, (leaders + 120) % 128), m => m is GameFightEndMessage);
        Assert.Single((await PlayedAsync(friend, friends)).OfType<GameFightEndMessage>());
        Assert.Null(friend.Player.Fight);
        Assert.DoesNotContain(await leader.HeardAsync(), m => m is GameFightEndMessage or GameContextDestroyMessage);
        Assert.Single((await PlayedAsync(leader, leaders)).OfType<GameFightEndMessage>());
        Assert.Null(leader.Player.Fight);
    }

    [Fact]
    public async Task Whoever_closes_the_game_meanwhile_neither_cuts_the_others_short_nor_keeps_them()
    {
        if (!await ReadyAsync()) return;
        var leader = await Seat.OnAsync(_map, 63);
        using var friend = await Seat.OnAsync(_map, 64);
        var fight = await TogetherAsync(leader, friend);
        await fight.WinAsync(leader.Player);
        int friends = LastOf(friend, await friend.HeardAsync());
        leader.Dispose();
        Assert.DoesNotContain(await friend.HeardAsync(), m => m is GameFightEndMessage or GameContextDestroyMessage);
        Assert.Single((await PlayedAsync(friend, friends)).OfType<GameFightEndMessage>());
    }

    [Fact]
    public async Task A_fight_that_ends_before_it_begins_ends_at_once()
    {
        if (!await ReadyAsync()) return;
        using var one = await Seat.OnAsync(_map, 69);
        using var other = await Seat.OnAsync(_map, 70);
        await Dofus2Fight.StartDuelAsync(one.Player, other.Player);
        one.Player.Fight!.LongestBlow = TimeSpan.FromMinutes(1);
        foreach (var seat in new[] { one, other }) await seat.DoAsync(new GameContextReadyMessage());
        await one.DoAsync(new GameContextQuitMessage());
        Assert.Single((await other.HeardAsync()).OfType<GameFightEndMessage>());
        Assert.Null(other.Player.Fight);
    }

    [Fact]
    public async Task A_client_that_never_says_it_is_through_has_its_results_all_the_same()
    {
        if (!await ReadyAsync()) return;
        using var leader = await Seat.OnAsync(_map, 65);
        using var friend = await Seat.OnAsync(_map, 66);
        var fight = await TogetherAsync(leader, friend);
        fight.LongestBlow = TimeSpan.FromMilliseconds(300);
        await EndAsync(fight, leader);
        Assert.Null(friend.Player.Fight);
    }

    /// <summary>The walls a client has on its ground, by the numbers it was given and told to take off.</summary>
    private static void Draw(Dictionary<int, int> ground, IEnumerable<NetworkMessage> heard)
    {
        foreach (var message in heard)
            if (message is GameActionFightMarkCellsMessage { Mark: var mark }) ground.Add(mark.MarkId, (int)Assert.Single(mark.Cells).CellId);
            else if (message is GameActionFightUnmarkCellsMessage gone) Assert.True(ground.Remove(gone.MarkId));
    }

    [Theory]
    [InlineData("set off")]
    [InlineData("killed")]
    [InlineData("pushed")]
    [InlineData("its Rogue gone")]
    public async Task However_a_bomb_goes_the_client_is_left_with_no_wall(string how)
    {
        if (!await ReadyAsync()) return;
        const int explobomba = 2808, detonator = 2778, kick = 2795;
        using var rogue = await Seat.OnAsync(_map, 67, Rogue, level: 200);
        using var friend = await Seat.OnAsync(_map, 68);
        var fight = await TogetherAsync(rogue, friend);
        var me = fight.Everybody.First(f => f.Id == rogue.Id);
        // A straight line with room for two bombs, a wall of three between them, the Rogue by one end and a cell to be pushed to.
        bool Open(int c) => c is >= 0 and < 560 && Dofus2Maps.IsWalkableInFight(_map, c) && fight.Everybody.All(f => f == me || f.Cell != c);
        int At(int cell, int dx, int dy) { var (x, y) = Dofus2Maps.Point(cell); return Dofus2Maps.CellAt(x + dx, y + dy); }
        int first = Enumerable.Range(0, 560).First(c => Enumerable.Range(0, 5).All(i => Open(At(c, i, 0))) && Enumerable.Range(-1, 5).All(j => Open(At(c, 0, j))));
        me.Cell = At(first, 0, -1);
        Task CastAsync(int spell, int cell) => fight.CastAsync(me, Dofus2Spells.Level(spell, 5)! with { CriticalFailure = 0, CriticalHit = 0 }, cell);

        var ground = new Dictionary<int, int>();
        var seer = how == "its Rogue gone" ? friend : rogue;
        await seer.HeardAsync();
        await CastAsync(explobomba, first);
        await CastAsync(explobomba, At(first, 4, 0));
        Draw(ground, await seer.HeardAsync());
        Assert.Equal(new[] { 1, 2, 3 }.Select(i => At(first, i, 0)).Order(), ground.Values.Order());

        switch (how)
        {
            case "set off": await CastAsync(detonator, first); break;
            case "killed":
                fight.Bombs.First(b => b.Cell == first).Life = 1;
                // Another Rogue's bomb thrown onto it, which hurts it.
                await fight.CastAsync(fight.Everybody.First(f => f.Team == 1), Dofus2Spells.Level(explobomba, 1)! with { CriticalFailure = 0, CriticalHit = 0 }, first);
                break;
            case "pushed":
                await CastAsync(kick, me.Cell);
                Assert.Equal(At(first, 0, 3), fight.Bombs.Single(b => b.Cell != At(first, 4, 0)).Cell);
                break;
            default: await rogue.DoAsync(new GameContextQuitMessage()); break;
        }
        Draw(ground, await seer.HeardAsync());
        Assert.Empty(ground);
        fight.LongestBlow = TimeSpan.Zero;
        await EndAsync(fight, friend);
    }
}
