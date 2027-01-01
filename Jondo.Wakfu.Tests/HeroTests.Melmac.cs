using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed partial class HeroTests
{
    [Fact]
    public async Task Enclosure_entry_does_not_finish_the_training_before_capture()
    {
        if (MapTests.Client is not { } folder) return;
        long third = Keep(Player, "Lanoria", 8, Experience.Of(35), Here);
        long[] party = [_first, _hero, third];
        foreach (long id in party)
        {
            _store.Save(Kept(id) with { Place = new Place(527, -87, -55, 0), Experience = Experience.Of(35) });
            var log = new Server.Quests.QuestLog();
            log.Finished[2013] = 1;
            log.Started[2014] = 2;
            _store.Storage.Quests.Save(id, log);
        }
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(third).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        var gate = new WorldElements(folder).Of(527)[22995];
        var exit = Assert.Single(Teleporter.All(folder)[int.Parse(gate.Parameter)].Exits);
        await client.SayAsync("TeleporterUseRequest", WorldChannel, new WireWriter().Long(22995).Int(exit.Id).Bool(false).Int(0).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "fr"u8.ToArray());
        await SettleAsync(client);
        Assert.Equal(879, Of(Player).Character!.Place.World);
        var fight = Assert.IsType<Server.Fights.Fight>(_server.Parts.Fights.Of(Of(Player)));
        Assert.Equal(3173, Assert.Single(fight.Fighters, f => f.Team == 1).Who.Breed);
        foreach (long id in party)
        {
            var log = _store.Storage.Quests.Of(id);
            Assert.Contains(4103, log.Goals);
            Assert.DoesNotContain(4074, log.Goals);
            Assert.DoesNotContain(2014, log.Finished.Keys);
        }
    }

    [Theory]
    [InlineData(true, 35)]
    [InlineData(true, 34)]
    [InlineData(false, 35)]
    public async Task Melmac_accepts_a_shared_permit_without_replaying_the_tour(bool permit, int heroLevel)
    {
        if (MapTests.Client is null) return;
        var start = new Place(527, -88, -57, 0);
        long third = Keep(Player, "Lanoria", 8, Experience.Of(35), start);
        long[] party = [_first, _hero, third];
        foreach (long id in party)
            _store.Save(Kept(id) with { Place = start, Experience = Experience.Of(id == _hero ? heroLevel : 35) });
        var items = _store.Storage.Items;
        if (permit) items.Save([new OwnedItem(items.NextUid(), OwnedItem.OwnerOfShared(Player), 32777)
            { Bag = OwnedItem.ForQuests, Quantity = 1 }], []);
        bool Ready(long id) => permit && (id != _hero || heroLevel >= 35);
        using var client = await EnterWithHeroAsync();
        await client.SayAsync("HeroFollowRequest", WorldChannel, new WireWriter().Long(third).ToArray());
        Assert.Equal(FollowerAnswer.Ok, (await client.WaitForAsync("FollowerAnswer")).Byte());
        await SettleAsync(client);
        foreach (long id in party)
        {
            var log = _store.Storage.Quests.Of(id);
            Assert.DoesNotContain(5569, log.Finished.Keys);
            Assert.Equal(Ready(id), log.Started.ContainsKey(5594));
            Assert.DoesNotContain(2013, log.Started.Keys);
        }
        Assert.False(Of(Player).Account!.Staff);
        if (!permit)
        {
            CheckRewards();
            Report([]);
            return;
        }
        var melmac = NpcContent.Load(new Server.WakfuSettings().ContentFolder).Npcs.Index()
            .Single(pair => pair.Item.World == 527 && pair.Item.Kind == 2622);
        await client.SayAsync("NpcActionRequest", WorldChannel, new WireWriter().Long(-1_000_001 - melmac.Index).Long(1).ToArray());
        Assert.Equal(2166, (await client.WaitForAsync("DialogOpen")).Int());
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2166).Int(6483).ToArray());
        Assert.Equal(2705, (await client.WaitForAsync("DialogStep")).Int());
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2705).Int(6487).ToArray());
        Assert.Equal(2707, (await client.WaitForAsync("DialogStep")).Int());
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2707).Int(6489).ToArray());
        Assert.Equal(DialogStep.End, (await client.WaitForAsync("DialogStep")).Int());
        await SettleAsync(client);
        CheckRewards();
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(2166).Int(6483).ToArray());
        await SettleAsync(client);
        long[] receipts = client.Heard.Where(m => m.Name == "QuestDone").Select(m =>
        {
            var body = new WireReader(m.Body);
            return (Who: body.Long(), Quest: body.Int());
        }).Where(p => p.Quest == 5594).Select(p => p.Who).Order().ToArray();
        Assert.Equal(party.Where(Ready).Order(), receipts);
        CheckRewards();
        client.Dispose();
        for (int wait = 0; wait < 100 && _server.Parts.Population.Everybody().Any(each => each.Account?.Id == Player); wait++)
            await Task.Delay(20);
        using var back = await EnterAsync("one", _first, "Belnador");
        CheckRewards();

        Report(receipts);

        void Report(long[] paid)
        {
            if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is not { Length: > 0 } directory) return;
            var evidence = new
            {
                Test = nameof(Melmac_accepts_a_shared_permit_without_replaying_the_tour),
                Quest = 5594, Start = start, HeroLevel = heroLevel, Permit = Of(Player).Belongings!.Count(32777),
                Receipts = paid, Completed = party.Where(id => _store.Storage.Quests.Of(id).Finished.ContainsKey(5594)).Order().ToArray(),
                Mounts = party.Sum(id => items.Of(id).Where(item => item.Kind == 18682).Sum(item => item.Quantity))
            };
            File.WriteAllText(Path.Combine(directory, $"journey-melmac-{paid.Length}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }

        void CheckRewards()
        {
            foreach (long id in party)
            {
                var log = _store.Storage.Quests.Of(id);
                Assert.Equal(Ready(id), log.Finished.ContainsKey(5594));
                Assert.Equal(Ready(id), log.Finished.ContainsKey(2013));
                Assert.Equal(Ready(id), log.Started.ContainsKey(2014));
                Assert.Equal(Ready(id) ? 1 : 0, items.Of(id).Where(item => item.Kind == 18682).Sum(item => item.Quantity));
            }
            Assert.Equal(permit ? 1 : 0, Of(Player).Belongings!.Count(32777));
        }
    }
}
