using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The quests of the two cities and of their orders, played from the first to the last. Needs the 2.07 client.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2AlignQuestTests(ITestOutputHelper output) : IDisposable
{
    private const int Bonta = 1, Brakmar = 2;

    public void Dispose() => (Dofus2AlignFights.Begin, Dofus2AlignSpots.Hour) = (Dofus2Fight.StartAsync, () => DateTime.Now.Hour);

    private static async Task<(MsgsSeat Seat, AlignWalker Walker)> ComeAsync(int side, int sex = 0, bool loses = false)
    {
        var seat = await MsgsSeat.ComeAsync();
        seat.Player.Character.Sex = sex;
        seat.Player.Progress.Kamas = 10_000_000;
        await Dofus2Alignment.SwearAsync(seat.Player, side);
        var walker = new AlignWalker(seat, loses);
        Dofus2AlignFights.Begin = walker.SettleAsync;
        return (seat, walker);
    }

    [Theory]
    [InlineData(Bonta, 0, false)]
    [InlineData(Bonta, 1, true)]
    [InlineData(Brakmar, 0, false)]
    [InlineData(Brakmar, 1, true)]
    public async Task A_city_leads_from_its_first_quest_to_its_last(int side, int sex, bool loses)
    {
        if (!EstateSeat.OpenData()) return;
        var (seat, walker) = await ComeAsync(side, sex, loses);
        using var _ = seat;
        var stuck = new List<string>();
        var city = Dofus2AlignQuests.All.Values.Where(q => q.Side == side && q.Rank == 0).ToList();
        while (true)
        {
            // What another quest has opened goes first, then the one the city gives.
            int next = city.FirstOrDefault(q => Dofus2Quests.IsActive(seat.Player, q.Quest))?.Quest
                ?? city.Where(q => Dofus2AlignQuests.Next(seat.Player, q.Quest)).OrderBy(q => q.Value).FirstOrDefault()?.Quest ?? 0;
            if (next == 0) break;
            string? left = await walker.TakeAsync(next) ? await walker.FinishAsync(next) : $"{next}: nobody gives it";
            if (left is null) continue;
            stuck.Add(left);
            output.WriteLine(left);
            Dofus2Quests.Finish(seat.Player.Character.Id, next);
        }
        var undone = city.Where(q => !q.Sequel && !Dofus2Quests.IsFinished(seat.Player, q.Quest)).Select(q => q.Quest).ToList();
        output.WriteLine($"{city.Count} quests, undone {string.Join(' ', undone)}, sequels undone "
            + string.Join(' ', city.Where(q => q.Sequel && !Dofus2Quests.IsFinished(seat.Player, q.Quest)).Select(q => q.Quest)) + $", value {Dofus2Alignment.ValueOf(seat.Player)}");
        Assert.Empty(stuck);
        Assert.Empty(undone);
        Assert.Equal(city.Where(q => !q.Sequel).Max(q => q.Value) + 1, Dofus2Alignment.ValueOf(seat.Player));
    }

    [Theory]
    [InlineData(Bonta, 433, 109, 120, 4)]
    [InlineData(Bonta, 434, 111, 121, 9)]
    [InlineData(Bonta, 435, 110, 122, 15)]
    [InlineData(Brakmar, 436, 112, 123, 21)]
    [InlineData(Brakmar, 437, 114, 124, 26)]
    [InlineData(Brakmar, 438, 113, 125, 31)]
    public async Task An_order_takes_its_own_through_three_apprenticeships(int side, int first, int second, int third, int rank)
    {
        if (!EstateSeat.OpenData()) return;
        var (seat, walker) = await ComeAsync(side);
        using var _ = seat;
        Assert.False(Dofus2AlignQuests.Next(seat.Player, first));
        foreach (var quest in Dofus2AlignQuests.All.Values.Where(q => q.Side == side && q.Rank == 0)) Dofus2Quests.Finish(seat.Player.Character.Id, quest.Quest);
        foreach (int quest in new[] { first, second, third })
        {
            Assert.True(await walker.TakeAsync(quest), $"nobody gives {quest}");
            await PlayAsync(walker, quest);
            Assert.Equal((uint)Dofus2AlignQuests.All[quest].Gives, Dofus2Alignment.RankOf(seat.Player));
        }
        Assert.Equal((uint)rank, Dofus2Alignment.RankOf(seat.Player));
        // The others are closed, and what the rank opens can be worn.
        Assert.DoesNotContain(Dofus2AlignQuests.All.Values, q => q.Rank > 0 && Dofus2AlignQuests.Next(seat.Player, q.Quest));
        var gated = Dofus2Items.All.Where(i => i.Criteria.Contains("Pg")).ToList();
        Assert.NotEmpty(gated);
        Assert.Contains(gated, i => Dofus2ItemCriteria.Meets(seat.Player, i));

        // Left once, and another joined at once; that one not before a week.
        await Dofus2AlignOrders.LeaveAsync(seat.Player);
        Assert.False(Dofus2AlignOrders.HasOrder(seat.Player));
        Assert.DoesNotContain(gated, i => Dofus2ItemCriteria.Meets(seat.Player, i));
        Assert.True(await walker.TakeAsync(first));
        await PlayAsync(walker, first);
        Assert.True(Dofus2AlignOrders.HasOrder(seat.Player));
        Assert.False(Dofus2AlignOrders.MayLeave(seat.Player));
    }

    [Fact]
    public async Task A_slow_errand_opens_the_other_sequel()
    {
        if (!EstateSeat.OpenData()) return;
        var (seat, walker) = await ComeAsync(Brakmar);
        using var _ = seat;
        long id = seat.Player.Character.Id;
        foreach (var quest in Dofus2AlignQuests.All.Values.Where(q => q is { Side: Brakmar, Rank: 0, Sequel: false } && q.Value < Dofus2AlignQuests.All[310].Value))
            Dofus2Quests.Finish(id, quest.Quest);
        Assert.True(await walker.TakeAsync(310));
        Dofus2AlignQuests.Age(seat.Player, 310, TimeSpan.FromHours(1));
        // The server starts again: the hour that has gone by still counts.
        Dofus2AlignQuests.ForgetClocks(seat.Player);
        Assert.True(Dofus2AlignQuests.Late(seat.Player, 310, 59));
        Assert.False(Dofus2AlignQuests.Late(seat.Player, 310, 61));
        await PlayAsync(walker, 310);
        output.WriteLine(string.Join(' ', new[] { 311, 312 }.Where(q => Dofus2Quests.IsActive(seat.Player, q) || Dofus2Quests.IsFinished(seat.Player, q))));
        Assert.True(Dofus2Quests.IsActive(seat.Player, 312) || Dofus2Quests.IsFinished(seat.Player, 312));
        if (Dofus2Quests.IsActive(seat.Player, 312)) await PlayAsync(walker, 312);
    }

    [Theory]
    [InlineData(249)]
    [InlineData(254)]
    [InlineData(272)]
    [InlineData(273)]
    [InlineData(274)]
    [InlineData(311)]
    [InlineData(312)]
    public async Task A_sequel_ends_and_leads_on(int quest)
    {
        if (!EstateSeat.OpenData()) return;
        var (seat, walker) = await ComeAsync(Brakmar);
        using var _ = seat;
        var sequel = Dofus2AlignQuests.All[quest];
        foreach (var before in Dofus2AlignQuests.All.Values.Where(q => q is { Side: Brakmar, Rank: 0, Sequel: false } && q.Value <= sequel.Value && !q.Any.Contains(quest)))
            Dofus2Quests.Finish(seat.Player.Character.Id, before.Quest);
        await Dofus2Quests.StartAsync(seat.Player, quest);
        await PlayAsync(walker, quest);
        Assert.True(Dofus2AlignQuests.Next(seat.Player, Assert.Single(Dofus2AlignQuests.All.Values, q => q.Any.Contains(quest)).Quest));
    }

    [Theory]
    [InlineData(Bonta, 310, 1210)]
    [InlineData(Brakmar, 305, 1176)]
    public async Task A_master_sends_the_other_city_away(int side, int master, int message)
    {
        if (!EstateSeat.OpenData()) return;
        var (seat, _) = await ComeAsync(side);
        using var __ = seat;
        var (map, npc) = Dofus2Npcs.PlacesOf(master)[0];
        seat.Player.MapId = map;
        var heard = await seat.DoAsync(new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)map });
        Assert.Equal((uint)message, Assert.Single(heard.OfType<NpcDialogQuestionMessage>()).MessageIdValue);
    }

    [Theory]
    [InlineData(280, 1101, 0)]
    [InlineData(266, 1073, 10009)]
    public async Task A_foe_of_a_quest_is_met_and_fought_for_real(int quest, int objective, int follower)
    {
        if (!EstateSeat.OpenData()) return;
        using var seat = await MsgsSeat.ComeAsync();
        await Dofus2Alignment.SwearAsync(seat.Player, Bonta);
        await Dofus2Quests.StartAsync(seat.Player, quest);
        while (!Dofus2Quests.Awaits(seat.Player, quest, objective))
            await Dofus2Quests.ValidateObjectiveAsync(seat.Player, quest, Dofus2Quests.ObjectivesOf(seat.Player, quest)[0]);
        var spot = Dofus2AlignSpots.All.Single(s => s.Fight is not null && (s.Quest, s.Objective) == (quest, objective));
        seat.Player.MapId = spot.Map;
        seat.Player.CellId = Dofus2Maps.NearestWalkable(spot.Map, 300);
        await seat.EnterAsync();
        await seat.HeardAsync();
        var foe = Enumerable.Range(0, 560).Select(cell =>
        {
            seat.Player.CellId = cell;
            return Dofus2AlignSpots.FoeAt(seat.Player);
        }).First(g => g is not null)!;
        await Dofus2AlignFights.Begin(seat.Player, foe);
        var fight = Assert.IsType<Dofus2Fight>(seat.Player.Fight);
        await seat.DoAsync(new GameContextReadyMessage());
        await seat.DoAsync(new GameFightReadyMessage { IsReady = true });
        await fight.WinAsync(seat.Player);
        for (int i = 0; i < 100 && seat.Player.Fight is not null; i++) await Task.Delay(100);
        for (int i = 0; i < 20 && Dofus2Quests.Awaits(seat.Player, quest, objective); i++) await Task.Delay(100);
        Assert.False(Dofus2Quests.Awaits(seat.Player, quest, objective));
        if (follower > 0) Assert.Equal(1, Dofus2AlignFights.Held(seat.Player, follower));
    }

    [Fact]
    public void Its_value_and_ranks_are_those_of_the_later_world()
    {
        global::Jondo.Unity.Server.Managers.Quests.Load();
        var later = Alignments.Index();
        foreach (var quest in Dofus2AlignQuests.All.Values.Where(q => q.Gives > 0))
            Assert.Equal(later.Rank(quest.Side, [quest.Quest]), Dofus2AlignQuests.RankOf(quest.Side, [quest.Quest]));
    }

    [Fact]
    public async Task Spots_fights_and_drops_name_what_the_client_has()
    {
        if (Dofus2Maps.FindClient() is not { } client || !EstateSeat.OpenData()) return;
        HashSet<int> Ids(string file) => D2oFile.Open(Path.Combine(client, "data", "common", file)).ReadAll().Select(o => Convert.ToInt32(o["id"])).ToHashSet();
        var quests = Ids("Quests.d2o");
        var items = Ids("Items.d2o");
        Assert.Equal(165, Dofus2AlignQuests.All.Count);
        Assert.All(Dofus2AlignQuests.All.Values, q => Assert.True(quests.Contains(q.Quest) && q.After.Concat(q.Any).All(Dofus2AlignQuests.All.ContainsKey), $"{q.Quest}"));
        using var seat = await MsgsSeat.ComeAsync();
        foreach (var spot in Dofus2AlignSpots.All)
        {
            Assert.True(Dofus2Maps.Exists(spot.Map), $"{spot}");
            Assert.All(spot.Take.Concat(spot.Give), i => Assert.True(items.Contains(i.Item), $"{i}"));
            if (spot.Fight is null) continue;
            seat.Player.MapId = spot.Map;
            Assert.True(Dofus2AlignFights.GroupFor(seat.Player, spot.Fight, 300) is not null, $"{spot.Fight} has no room on {spot.Map}");
        }
        // Whoever sets a fight stands on a map with room for one.
        foreach (var file in Directory.GetFiles(Jondo.Unity.Launcher.Paths.ContentFile("dofus2/dialogs"), "*.json"))
        foreach (System.Text.RegularExpressions.Match fight in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"align\.fight:([^""]+)"))
        foreach (var (map, _) in Dofus2Npcs.PlacesOf(int.Parse(Path.GetFileNameWithoutExtension(file))))
        {
            seat.Player.MapId = map;
            Assert.True(Dofus2AlignFights.GroupFor(seat.Player, fight.Groups[1].Value, 300) is not null, $"{fight.Value} has no room on {map}");
        }
    }

    private static async Task PlayAsync(AlignWalker walker, int quest)
    {
        if (await walker.FinishAsync(quest) is { } left) Assert.Fail(left);
    }
}
