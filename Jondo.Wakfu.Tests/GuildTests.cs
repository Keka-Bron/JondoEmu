using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The life of a guild, from its charter to its end.</summary>
public sealed class GuildTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3, SocialChannel = 6;
    private const int Charter = 16942, LastRankOfAll = 2;

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private async Task<(FakeClient Client, long Id)> EnterAsync(string login, long account, string name)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        return (client, id);
    }

    private static async Task<ProtoReader?> GuildOfAsync(FakeClient client)
    {
        WireReader update = await client.WaitForAsync("OwnGuild");
        update.Long();
        update.Short();
        update.Raw(1 + 4 + 27);                                                      // its form, the nation and what it is in it
        byte[] guild = update.Raw(update.Short());
        return guild.Length == 0 ? null : new ProtoReader(guild);
    }

    /// <summary>The next change of some kind that a guild tells of.</summary>
    private static async Task<WireReader> ChangeAsync(FakeClient client, byte kind)
    {
        while (true)
        {
            WireReader news = await client.WaitForAsync("GuildNews");
            news.Long();
            for (int left = news.Int(); left > 0; left--)
            {
                int length = news.Int();
                byte each = news.Byte();
                var what = new WireReader(news.Raw(length));
                if (each == kind)
                    return what;
            }
        }
    }

    [Fact]
    public async Task A_guild_may_be_called_in_Cyrillic_and_its_name_is_taken_in_every_alphabet()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, _) = await EnterAsync(FakeAccounts.Staff, FakeAccounts.Staff.Length, "Belnador");
        (FakeClient second, _) = await EnterAsync("other", 5, "Selmaris");
        using (first)
        using (second)
        {
            static byte[] Charter(string name) => new WireWriter().Long(0x0102).LongText(name).LongText("Best").LongText("Worst").ToArray();
            async Task<int> RefusedAsync(string name)
            {
                await second.SayAsync("FoundGuildRequest", WorldChannel, Charter(name));
                return (await second.WaitForAsync("GuildError")).Int();
            }

            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {GuildTests.Charter} 1").ToArray());
            await first.WaitForAsync("InventoryChanges");
            await first.SayAsync("FoundGuildRequest", WorldChannel, Charter("Сосо Рех"));
            Assert.Equal("Сосо Рех", (await first.WaitForAsync("GuildCreated")).ShortText());

            Assert.Equal((int)GuildProblem.NameTaken, await RefusedAsync("СОСО РЕХ"));
            Assert.Equal((int)GuildProblem.NameTaken, await RefusedAsync("Coco Pex"));      // in Latin letters
            Assert.Equal((int)GuildProblem.WrongName, await RefusedAsync("Совет elders"));
        }
    }

    [Fact]
    public async Task A_guild_is_founded_grows_and_ends()
    {
        if (MapTests.Client is null)
            return;
        long staff = FakeAccounts.Staff.Length;
        (FakeClient first, long firstId) = await EnterAsync(FakeAccounts.Staff, staff, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        using (first)
        using (second)
        {
            byte[] charter = new WireWriter().Long(0x0102).LongText("The Loose Cogs").LongText("Best").LongText("Worst").ToArray();
            await first.SayAsync("FoundGuildRequest", WorldChannel, charter);
            Assert.Equal((int)GuildProblem.NoItem, (await first.WaitForAsync("GuildError")).Int());
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Charter} 1").ToArray());
            await first.WaitForAsync("InventoryChanges");
            await first.SayAsync("FoundGuildRequest", WorldChannel, charter);
            Assert.Equal("The Loose Cogs", (await first.WaitForAsync("GuildCreated")).ShortText());
            ProtoReader guild = (await GuildOfAsync(first))!;
            Assert.Equal(("The Loose Cogs", 2, 1), (guild.Text(5), guild.Messages(13).Count(), guild.Messages(14).Count()));
            Assert.Equal((7500L, 0L), (guild.Number(10), guild.Number(11) ?? 0));              // what it can earn in a week, and has
            WireReader seen = await second.WaitForAsync("GuildSeen");
            Assert.Equal(firstId, seen.Long());

            // one of the quests of the day, that only members can take, gives it points
            const int dungeon = 1391, other = 1;
            await second.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(dungeon).ToArray());
            await first.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(other).ToArray());
            await first.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(dungeon).ToArray());
            WireReader begun = await first.WaitForAsync("QuestStarted");
            Assert.Equal((firstId, dungeon), (begun.Long(), begun.Int()));
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character!.Id == firstId);
            var quests = _server.Parts.Quests;
            await quests.ClearedAsync(side, 5, false, false, new FightFacts { Levels = new Dictionary<long, int> { [firstId] = 100 }, Boss = 49 });
            Assert.False(side.Quests!.Finished.ContainsKey(dungeon));
            await quests.ClearedAsync(side, 5, false, false, new FightFacts { Levels = new Dictionary<long, int> { [firstId] = 100 }, Boss = 50 });
            int afterBoss = _store.Storage.Guilds.All().Single().Points;
            Assert.True(afterBoss >= 20);

            async Task StartDaily(int id)
            {
                await first.SayAsync("QuestStartRequest", WorldChannel, new WireWriter().Int(id).ToArray());
                var started = await first.WaitForAsync("QuestStarted");
                Assert.Equal((firstId, id), (started.Long(), started.Int()));
            }
            await StartDaily(1389);
            await StartDaily(1390);
            var original = side.Guild;
            side.Guild = original with { Id = original.Id + 1 };
            FightFacts Beating(int near, int far) => new() { Levels = new Dictionary<long, int> { [firstId] = 100 }, Beaten = [.. Enumerable.Repeat(65, near), .. Enumerable.Repeat(136, far)] };
            await quests.BeatenAsync(side, [1], Beating(1, 0));
            Assert.Equal(0, side.Quests.Variables.GetValueOrDefault("nbGuildMonsterKilled"));
            side.Guild = original;
            await quests.BeatenAsync(side, [.. Enumerable.Repeat(1, 10)], Beating(9, 1));
            Assert.Equal(9, side.Quests.Variables["nbGuildMonsterKilled"]);
            Assert.False(side.Quests.Finished.ContainsKey(1389));
            await quests.BeatenAsync(side, [1, 1], Beating(2, 0));
            Assert.True(side.Quests.Finished.ContainsKey(1389));
            var recipe = new Jondo.Wakfu.Server.Data.Recipe(1, 1, 10, 1, 0) { Products = [(4278, 10)] };
            await quests.MadeAsync(side, recipe, 46);
            Assert.False(side.Quests.Finished.ContainsKey(1390));
            await quests.MadeAsync(side, recipe, 45);
            Assert.True(side.Quests.Finished.ContainsKey(1390));
            await quests.MadeAsync(side, recipe, 45);
            Assert.Equal(afterBoss + 30, _store.Storage.Guilds.All().Single().Points);

            await first.SayAsync("GuildInviteRequest", SocialChannel, new WireWriter().ShortText("Selmaris").ToArray());
            WireReader invitation = await second.WaitForAsync("GuildInvitation");
            Assert.Equal(("Belnador", "The Loose Cogs"), (invitation.LongText(), invitation.LongText()));
            await second.SayAsync("GuildAnswerRequest", SocialChannel, new WireWriter().Bool(false).ToArray());
            WireReader declined = await first.WaitForAsync("GuildInvitationDeclined");
            Assert.Equal((500, "Selmaris"), (declined.Short(), declined.Text()));
            await first.SayAsync("GuildInviteRequest", SocialChannel, new WireWriter().ShortText("Selmaris").ToArray());
            await second.WaitForAsync("GuildInvitation");
            await second.SayAsync("GuildAnswerRequest", SocialChannel, new WireWriter().Bool(true).ToArray());
            Assert.Equal(2, (await GuildOfAsync(second))!.Messages(14).Count());
            Assert.Equal("Selmaris", new ProtoReader((await ChangeAsync(first, 0)).Rest()).Text(11));

            await second.SayAsync("GuildChatRequest", WorldChannel, new WireWriter().Long(1).Text("hello all").ToArray());
            Assert.Equal("Selmaris", (await first.WaitForAsync("GuildChat")).ShortText());

            await second.SayAsync("GuildMessageRequest", SocialChannel, new WireWriter().LongText("mine now").ToArray());       // it may not
            await first.SayAsync("GuildMessageRequest", SocialChannel, new WireWriter().LongText("Be kind").ToArray());
            Assert.Equal("Be kind", (await ChangeAsync(second, 13)).LongText());
            await first.SayAsync("GuildMoodRequest", SocialChannel, [3]);
            Assert.Equal(firstId, new ProtoReader((await ChangeAsync(second, 2)).Rest()).Number(1));
            Assert.Equal(3, _store.Storage.Guilds.All().Single().Members.Single(member => member.Id == firstId).Mood);

            await first.SayAsync("GuildAddRankRequest", SocialChannel, new WireWriter().ShortText("Officer").Long(1L << (int)GuildRight.ChangeMessage).ToArray());
            var rank = new ProtoReader((await ChangeAsync(second, 6)).Rest());
            await first.SayAsync("GuildGiveRankRequest", SocialChannel, new WireWriter().Long(secondId).Long(rank.Number(1)!.Value).ToArray());
            WireReader given = await second.WaitForAsync("GuildRankOfCharacter");
            given.Raw(16);
            Assert.Equal(rank.Number(1), given.Long());
            await second.SayAsync("GuildMessageRequest", SocialChannel, new WireWriter().LongText("Be quick").ToArray());
            Assert.Equal("Be quick", (await ChangeAsync(second, 13)).LongText());

            await second.SayAsync("GuildExcludeRequest", SocialChannel, new WireWriter().Long(secondId).ToArray());
            Assert.Equal("The Loose Cogs", (await second.WaitForAsync("GuildLeft")).ShortText());
            Assert.Null(await GuildOfAsync(second));
            Assert.Single(_store.Storage.Guilds.All().Single().Members);
            await first.SayAsync("GuildDisbandRequest", SocialChannel, []);
            await first.WaitForAsync("GuildDisbanded");
            Assert.Empty(_store.Storage.Guilds.All());
        }
    }

    [Fact]
    public async Task What_is_bought_takes_its_time()
    {
        if (MapTests.Client is null)
            return;
        var clock = new LaterClock();
        long id = _store.Add(new WakfuCharacter(0, 5, "Selmaris", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;
        var master = new GuildRankSheet(1_001, "Best", 0, 0);
        _store.Storage.Guilds.Save(new Guild(1, "The Loose Cogs", 7)
        {
            Points = 1_000, Ranks = [master, new GuildRankSheet(1_002, "Worst", 0, 1)], Members = [new GuildMemberSheet(id, 5, "Selmaris", 1_001, 0, 0, 8, false)],
        });
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, clock);
        server.UseClient(MapTests.Client);
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "other");
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Selmaris").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            Assert.Equal("The Loose Cogs", (await GuildOfAsync(client))!.Text(5));

            await client.SayAsync("GuildLevelRequest", SocialChannel, new WireWriter().Int(74).ToArray());
            Assert.Equal(74, new ProtoReader((await ChangeAsync(client, 3)).Rest()).Number(1));
            Assert.Equal(800, _store.Storage.Guilds.All().Single().Points);
            await server.LookAtGuildsAsync();
            Assert.Equal(0, _store.Storage.Guilds.All().Single().Level);
            clock.Later = TimeSpan.FromMinutes(31);
            await server.LookAtGuildsAsync();
            Assert.Equal(1, (await ChangeAsync(client, 11)).Short());
            Assert.Equal(74, (await client.WaitForAsync("GuildBonusLearnt")).Int());

            await client.SayAsync("GuildBonusRequest", SocialChannel, new WireWriter().Int(1).ToArray());
            await ChangeAsync(client, 3);
            clock.Later = TimeSpan.FromMinutes(31 + 121);
            await server.LookAtGuildsAsync();
            Assert.Equal(1, (await client.WaitForAsync("GuildBonusLearnt")).Int());
            Assert.True(_store.Storage.Guilds.All().Single().Active(1));
            // Two hours after it was asked for, whenever somebody looked: what lasts a while is not longer for a server that was off.
            GuildBonusSheet learnt = _store.Storage.Guilds.All().Single().Bonuses.Single(each => each.Id == 1);
            Assert.Equal(TimeSpan.FromMinutes(GuildBonus.All[1].Learning), TimeSpan.FromMilliseconds(learnt.Active - learnt.Bought));
        }
    }

    [Fact]
    public async Task The_chest_opens_with_what_the_guild_has_learnt()
    {
        if (MapTests.Client is null)
            return;
        const int firstTab = 11, straw = 4278;
        const long bank = 14719;
        long staff = FakeAccounts.Staff.Length;
        long id = _store.Add(new WakfuCharacter(0, staff, "Belnador", 8, [1, 2], new Place(235, -113, -17, 37)) { IsNew = false })!.Id;
        _store.Storage.Guilds.Save(new Guild(1, "The Loose Cogs", 7)
        {
            Ranks = [new(1_001, "Best", 0, 0), new(1_002, "Worst", 0, 1)], Members = [new(id, staff, "Belnador", 1_001, 0, 0, 8, false)], Bonuses = [new(firstTab, 1, 2)],
        });
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { });
        server.UseClient(MapTests.Client);
        server.Start();
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await GuildOfAsync(client);
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {straw} 10").ToArray());
            await client.WaitForAsync("InventoryChanges");
            await client.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".kamas 500").ToArray());
            await client.WaitForAsync("PurseChanged");
            OwnedItem item = _store.Storage.Items.Of(id).Single(each => each.Kind == straw);

            await client.SayAsync("ElementActionRequest", WorldChannel, new WireWriter().Long(bank).Short(12).ToArray());
            WireReader opened = await client.WaitForAsync("GuildChestOpened");
            Assert.Equal((4, 0, true, 1, false), (opened.Int(), opened.Int(), opened.Bool(), opened.Int(), opened.Bool()));

            byte[] Put(int tab, int quantity) => new WireWriter().Int(tab).Byte(0).Long(item.Uid).Int(straw).Short(quantity).Byte(3).ToArray();
            await client.SayAsync("GuildChestRequest", WorldChannel, Put(1, 4));                   // a tab it has not got
            await client.SayAsync("GuildChestRequest", WorldChannel, Put(0, 6));
            var content = new ProtoReader((await client.WaitForAsync("GuildChestContent")).Rest());
            ProtoReader kept = content.Messages(1).Single().Messages(3).Single();
            Assert.Equal((3L, 6L), (kept.Number(2), kept.Messages(1).Single().Number(3)));
            Assert.Empty(content.Messages(2).Single().Messages(1));                                // only what is taken is remembered

            long uid = kept.Messages(1).Single().Number(1)!.Value;
            await client.SayAsync("GuildChestRequest", WorldChannel, new WireWriter().Int(0).Byte(1).Long(uid).Int(straw).Short(2).Long(item.Bag).Byte(item.Place).ToArray());
            content = new ProtoReader((await client.WaitForAsync("GuildChestContent")).Rest());
            Assert.Equal(("Belnador", 2L), (content.Messages(2).Single().Messages(1).Single().Text(1), content.Messages(2).Single().Messages(1).Single().Number(4)));
            Assert.Equal(6, _store.Storage.Items.Of(id).Single(each => each.Kind == straw).Quantity);

            await client.SayAsync("GuildMoneyRequest", WorldChannel, new WireWriter().Long(300).ToArray());
            Assert.Equal(300, (await client.WaitForAsync("GuildChestMoney")).Long());
            await client.SayAsync("GuildMoneyRequest", WorldChannel, new WireWriter().Long(-1_000).ToArray());
            Assert.Equal(300, (await client.WaitForAsync("GuildChestMoney")).Long());                 // there is not so much
            Assert.Equal(200, _store.Storage.Items.Kamas(staff));
        }
    }

    [Fact]
    public void Ranks_only_reach_those_below()
    {
        var guild = new Guild(1, "The Loose Cogs", 7)
        {
            Ranks = [new(1, "Best", 0, 0), new(2, "Worst", 0, LastRankOfAll), new(3, "Officer", 1L << (int)GuildRight.RemoveMember, 1)],
            Members = [new(10, 1, "One", 1, 0, 0, 8, true), new(20, 2, "Two", 3, 0, 0, 8, true), new(30, 3, "Three", 2, 0, 0, 8, true)],
        };
        Assert.True(guild.May(10, GuildRight.BuyBonus));
        Assert.True(guild.May(20, GuildRight.RemoveMember, 30));
        Assert.False(guild.May(20, GuildRight.RemoveMember, 10));
        Assert.False(guild.May(20, GuildRight.AddMember));
        Assert.False(guild.May(30, GuildRight.RemoveMember, 20));
        Assert.Equal((1L, 2L), (guild.MasterRank, guild.FirstRank));
    }
}
