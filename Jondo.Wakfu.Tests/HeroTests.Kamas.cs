using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The kamas of the monsters that are beaten.</summary>
public sealed partial class HeroTests
{
    private static readonly IReadOnlyList<(Monster Kind, int Level)> TwoOfThem = [(new Monster(1, 1, 20, 20), 20), (new Monster(2, 1, 25, 25), 25)];

    [Theory]
    [InlineData(20, 1, 45)]
    [InlineData(20, 2, 22)]
    [InlineData(55, 1, 45)]
    [InlineData(56, 1, 25)]                              // too far above the first one
    [InlineData(61, 1, 0)]
    [InlineData(20, 0, 0)]                               // nobody is left standing
    public void Each_level_of_a_monster_is_worth_about_a_kama_shared_by_those_left_standing(int level, int standing, long kamas) =>
        Assert.Equal(kamas, FightRewards.KamasOf(TwoOfThem, level, standing));

    private (long Kamas, int Players) OnTheSheet(WireReader report)
    {
        report.Raw(sizeof(int) * 3);                     // the fight, its number and what set it off
        const int team = 5, player = 2, gained = 9;
        byte[] all = report.Rest();
        ProtoReader[] players = [.. new ProtoReader(all).Messages(team).Concat(new ProtoReader(all).Messages(team + 1)).SelectMany(each => each.Messages(player))];
        return (players.Sum(each => each.Number(gained) ?? 0), players.Length);
    }

    private async Task<(MonsterGroup Group, long Kamas, int Players, long Paid)> BeatSomebodyAsync(FakeClient client)
    {
        int breed = Monster.All(MapTests.Client!).Values.First(kind => kind.MinLevel is > 20 and < 30 && kind.ExperienceAt(20) > 0).Id;
        var area = new MonsterArea(Here.World, Here.X, Here.Y, 1, 1, [breed]) { Smallest = 3, Biggest = 3 };
        MonsterGroup group = (await _server.Parts.Population.Monsters!.BringAsync(area))[0];
        long before = _store.Storage.Items.Kamas(Player);
        await _server.Parts.Fights.AttackAsync(Of(Player), group.Monsters[0].Id);
        await client.WaitForAsync("FightCreationEnd");
        await WinAsync();
        var (kamas, players) = OnTheSheet(await client.WaitForAsync("FightReport"));
        await SettleAsync(client);
        return (group, kamas, players, _store.Storage.Items.Kamas(Player) - before);
    }

    [Fact]
    public async Task The_monsters_of_the_world_give_kamas_to_the_purse_and_the_sheet_says_how_many()
    {
        if (MapTests.Client is null)
            return;
        _rules = new WakfuRules { KamasBonusPercent = 100 };
        using FakeClient client = await EnterWithHeroAsync();
        var (group, kamas, players, paid) = await BeatSomebodyAsync(client);
        Assert.Equal(2, players);
        Assert.True(kamas > 0);
        Assert.Equal(kamas, paid);
        Assert.InRange(kamas, 2 * (group.Monsters.Sum(each => each.Level) - 2), 2 * group.Monsters.Sum(each => each.Level));  // twice, and what a share leaves over is lost
    }

    [Fact]
    public async Task The_fights_of_a_story_give_no_kamas_of_their_own()
    {
        if (MapTests.Client is not { } folder)
            return;
        using FakeClient client = await EnterAsync("one", _first, "Belnador");
        long before = _store.Storage.Items.Kamas(Player);
        await _server.Parts.Fights.MeetAsync(Of(Player), [Monster.All(folder).Values.First(kind => kind.MinLevel is > 5 and <= 10 && kind.ExperienceAt(6) > 0).Id], new Ordeal(), (_, _) => Task.CompletedTask);
        await client.WaitForAsync("FightCreationEnd");
        await WinAsync();
        Assert.Equal(0, OnTheSheet(await client.WaitForAsync("FightReport")).Kamas);
        await SettleAsync(client);
        Assert.Equal(before, _store.Storage.Items.Kamas(Player));
    }

    /// <summary>
    /// The client lowers its music for the sound of each of these and puts it back to what it was when the sound began. So they have to come together, the ends of the quests
    /// before all the rest: with the rewards of one between them, each quest of a party left the music at less than half of what it was.
    /// </summary>
    [Fact]
    public async Task What_a_party_ends_together_is_told_together_and_before_its_rewards()
    {
        if (MapTests.Client is null)
            return;
        const int reefs = 2687, crossing = 5306;
        foreach (long id in new[] { _first, _hero })
        {
            QuestLog log = _store.Storage.Quests.Of(id);
            log.Finished[2684] = log.Started[2684] = log.Started[reefs] = 1;
            _store.Storage.Quests.Save(id, log);
        }

        using FakeClient client = await EnterWithHeroAsync();
        await SettleAsync(client);
        client.Heard.Clear();
        await _server.Parts.Quests.DoneAsync(Of(Player), [crossing]);
        await SettleAsync(client);
        string[] told = [.. client.Heard.Select(each => each.Name)];
        Assert.Equal(["QuestDone", "QuestDone"], told.Take(2));
        Assert.True(client.HasHeard("QuestDone", _first) && client.HasHeard("QuestDone", _hero));
        Assert.True(client.HasHeard("QuestGoalDone", _first) && client.HasHeard("QuestGoalDone", _hero));
        Assert.True(client.HasHeard("QuestStarted", _first) && client.HasHeard("QuestStarted", _hero));     // the one of the beach, for both
        int last = Array.FindLastIndex(told, each => each is "QuestGoalDone" or "QuestStarted");
        Assert.All(told.Take(last), each => Assert.Contains(each, new[] { "QuestDone", "QuestGoalDone", "QuestStarted" }));
        Assert.True(told.Length > last + 2);                                                        // its experience, its kamas…
    }
}
