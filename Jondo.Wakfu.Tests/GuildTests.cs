using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Items;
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
            Assert.Equal((int)GuildProblem.NoFee, (await first.WaitForAsync("GuildError")).Int());
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text(".kamas 10000").ToArray());
            await first.WaitForAsync("PurseChanged");
            await first.SayAsync("FoundGuildRequest", WorldChannel, charter);
            Assert.Equal("The Loose Cogs", (await first.WaitForAsync("GuildCreated")).ShortText());
            ProtoReader guild = (await GuildOfAsync(first))!;
            Assert.Equal(("The Loose Cogs", 2, 1), (guild.Text(5), guild.Messages(13).Count(), guild.Messages(14).Count()));
            Assert.Equal(0, _store.Storage.Items.Kamas(staff));
            WireReader seen = await second.WaitForAsync("GuildSeen");
            Assert.Equal(firstId, seen.Long());

            await first.SayAsync("GuildInviteRequest", SocialChannel, new WireWriter().ShortText("Selmaris").ToArray());
            WireReader invitation = await second.WaitForAsync("GuildInvitation");
            Assert.Equal(("Belnador", "The Loose Cogs"), (invitation.LongText(), invitation.LongText()));
            await second.SayAsync("GuildAnswerRequest", SocialChannel, new WireWriter().Bool(true).ToArray());
            Assert.Equal(2, (await GuildOfAsync(second))!.Messages(14).Count());
            Assert.Equal("Selmaris", new ProtoReader((await ChangeAsync(first, 0)).Rest()).Text(11));

            await second.SayAsync("GuildChatRequest", WorldChannel, new WireWriter().Long(1).Text("hello all").ToArray());
            Assert.Equal("Selmaris", (await first.WaitForAsync("GuildChat")).ShortText());

            await second.SayAsync("GuildMessageRequest", SocialChannel, new WireWriter().LongText("mine now").ToArray());       // it may not
            await first.SayAsync("GuildMessageRequest", SocialChannel, new WireWriter().LongText("Be kind").ToArray());
            Assert.Equal("Be kind", (await ChangeAsync(second, 13)).LongText());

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
