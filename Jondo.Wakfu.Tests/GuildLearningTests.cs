using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What a guild buys with its points, as the window of the client shows it: in the queue with the time it takes, and then among the bonuses.</summary>
public sealed class GuildLearningTests : IDisposable
{
    private const byte Channel = 2, WorldChannel = 3, SocialChannel = 6;
    private const int FirstLevel = 74, HealthI = 1, TwoAtOnce = 51, ForAWhile = 72;
    private const long Best = 1_001, Worst = 1_002;

    private readonly CharacterStore _store = new();
    private readonly LaterClock _clock = new();

    public void Dispose() => _store.Dispose();

    /// <summary>A bonus as the client has it, and what it has been told to multiply the time of them all by.</summary>
    private sealed record Shown(int Points, int Level, float Factor, IReadOnlyDictionary<int, (long Bought, long Active)> Bonuses)
    {
        /// <summary>How long the queue says that it takes still, by the clock of the client; null when it is not in it (fmj.a, byM.b and bzl).</summary>
        public TimeSpan? Left(int bonus, DateTime now) =>
            Bonuses.TryGetValue(bonus, out var its) && its.Active == 0
                && DateTimeOffset.FromUnixTimeMilliseconds(its.Bought).UtcDateTime + TimeSpan.FromMinutes(GuildBonus.All[bonus].Learning) * Factor - now is { Ticks: > 0 } left ? left : null;
    }

    private DateTime ClockOfTheClient => YearOfEvents.At(_clock.GetUtcNow().UtcDateTime, WakfuCalendar.Auto);

    private WakfuServer With(Guild guild)
    {
        _store.Storage.Guilds.Save(guild);
        var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        server.UseClient(MapTests.Client!);
        server.Start();
        return server;
    }

    private long Add() => _store.Add(new WakfuCharacter(0, 5, "Selmaris", 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;

    private static Guild Of(long member, long rank = Best) => new(1, "The Loose Cogs", 7)
    {
        Points = 1_000, Ranks = [new GuildRankSheet(Best, "Best", 0, 0), new GuildRankSheet(Worst, "Worst", 0, 1)],
        Members = [new GuildMemberSheet(member, 5, "Selmaris", rank, 0, 0, 8, false)],
    };

    private static async Task<FakeClient> EnterAsync(WakfuServer server, long id)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, "other");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Selmaris").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        return client;
    }

    /// <summary>The next news of some part of a character: they all go in one message.</summary>
    private static async Task<WireReader> PartAsync(FakeClient client, CharacterForm form)
    {
        while (true)
        {
            WireReader update = await client.WaitForAsync("OwnGuild");
            update.Long();
            update.Short();
            if (update.Byte() == (byte)form)
                return update;
        }
    }

    /// <summary>What its client is told next that its guild does for the character.</summary>
    private static async Task<int[]> EffectsAsync(FakeClient client)
    {
        WireReader part = await PartAsync(client, CharacterForm.PersonalEffects);
        int[] all = [.. Enumerable.Range(0, part.Short()).Select(_ => part.Int())];
        Assert.Equal((0, 0), (part.Short(), part.Short()));
        return all;
    }

    private static async Task<Shown> GivenAsync(FakeClient client)
    {
        WireReader update = await PartAsync(client, CharacterForm.OwnNationAndGuild);
        update.Raw(4 + 27);                                                          // the nation and what it is in it
        var guild = new ProtoReader(update.Raw(update.Short()));
        return new Shown((int)(guild.Number(8) ?? 0), (int)(guild.Number(2) ?? 0), update.Float(),
            guild.Messages(15).ToDictionary(each => (int)each.Number(1)!.Value, each => (each.Number(3) ?? 0, each.Number(2) ?? 0)));
    }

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

    private static Task BuyAsync(FakeClient client, int id) =>
        client.SayAsync(id >= FirstLevel && id < 84 ? "GuildLevelRequest" : "GuildBonusRequest", SocialChannel, new WireWriter().Int(id).ToArray());

    /// <summary>A player bought the first level and saw neither a queue nor a time: the client multiplied the half an hour by a number that went as zero.</summary>
    [Fact]
    public async Task What_is_bought_goes_to_the_queue_with_its_time_and_comes_out_of_it_learnt()
    {
        if (MapTests.Client is null)
            return;
        long id = Add();
        await using WakfuServer server = With(Of(id));
        using FakeClient client = await EnterAsync(server, id);
        Assert.Equal(1_000, (await GivenAsync(client)).Points);

        await BuyAsync(client, FirstLevel);
        Shown shown = await GivenAsync(client);
        Assert.Equal(800, shown.Points);
        Assert.InRange(shown.Left(FirstLevel, ClockOfTheClient)!.Value.TotalMinutes, 29, 30);

        _clock.Later = TimeSpan.FromMinutes(20);
        await server.LookAtGuildsAsync();
        Assert.InRange(shown.Left(FirstLevel, ClockOfTheClient)!.Value.TotalMinutes, 9, 10);

        _clock.Later = TimeSpan.FromMinutes(30.1);
        await server.LookAtGuildsAsync();
        Assert.Equal(1, (await ChangeAsync(client, 11)).Short());
        shown = await GivenAsync(client);                    // with it the window asks again whether something else may be bought
        Assert.Equal((1, null), (shown.Level, shown.Left(FirstLevel, ClockOfTheClient)));
        Assert.True(shown.Bonuses[FirstLevel].Active > 0);

        await BuyAsync(client, HealthI);
        shown = await GivenAsync(client);
        Assert.InRange(shown.Left(HealthI, ClockOfTheClient)!.Value.TotalMinutes, 119, 120);
    }

    /// <summary>The year of the client goes round: from January of 2027 on its clock says 2026 again, and what was bought in another year would take one more.</summary>
    [Fact]
    public async Task The_times_go_by_the_clock_of_the_client()
    {
        if (MapTests.Client is null)
            return;
        _clock.Later = new DateTimeOffset(2027, 3, 10, 12, 0, 0, TimeSpan.Zero) - DateTimeOffset.UtcNow;
        Assert.Equal(2026, ClockOfTheClient.Year);
        long id = Add();
        await using WakfuServer server = With(Of(id));
        using FakeClient client = await EnterAsync(server, id);
        await GivenAsync(client);

        await BuyAsync(client, FirstLevel);
        long told = new ProtoReader((await ChangeAsync(client, 3)).Rest()).Number(3)!.Value;
        Assert.InRange((ClockOfTheClient - DateTimeOffset.FromUnixTimeMilliseconds(told).UtcDateTime).TotalMinutes, -0.1, 1);
        Assert.InRange((await GivenAsync(client)).Left(FirstLevel, ClockOfTheClient)!.Value.TotalMinutes, 29, 30);
        Assert.InRange((_clock.GetUtcNow() - DateTimeOffset.FromUnixTimeMilliseconds(_store.Storage.Guilds.All().Single().Bonuses.Single().Bought)).TotalMinutes, -0.1, 1);

        _clock.Later += TimeSpan.FromMinutes(31);
        await server.LookAtGuildsAsync();
        long learnt = new ProtoReader((await ChangeAsync(client, 5)).Rest()).Number(2)!.Value;
        Assert.Equal(30, TimeSpan.FromMilliseconds(learnt - told).TotalMinutes);
    }

    /// <summary>The window counts from its own clock the days since somebody was last there.</summary>
    [Fact]
    public void The_days_since_a_member_was_there_go_by_the_clock_of_the_client_too()
    {
        DateTimeOffset now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);
        DateTime shown = YearOfEvents.At(now.UtcDateTime, WakfuCalendar.Auto);
        Guild guild = Of(8);
        byte[] Told(long seen) => DateTests.Written(new GuildNews(8, [new GuildMemberChanged(guild.Members.Single() with { LastSeen = seen })]), (long)(shown - now.UtcDateTime).TotalMilliseconds);
        Assert.True(DateTests.Has(Told(now.AddDays(-3).ToUnixTimeMilliseconds()), new DateTimeOffset(shown.AddDays(-3), TimeSpan.Zero).ToUnixTimeMilliseconds()));
        Assert.False(DateTests.HasAny(Told(0), DateTimeOffset.UnixEpoch.AddYears(40), DateTimeOffset.UnixEpoch.AddYears(80)));     // of somebody that has not been there since it is kept
    }

    /// <summary>The client only adds what it is given of a guild: one that lasts six hours stayed until its player came in again, and nobody was told that it was over.</summary>
    [Fact]
    public async Task A_bonus_that_lasts_a_while_goes_when_it_is_over()
    {
        if (MapTests.Client is null)
            return;
        long id = Add(), active = _clock.GetUtcNow().AddHours(-5).ToUnixTimeMilliseconds();
        await using WakfuServer server = With(Of(id) with { Level = 10, Points = 5_000, Bonuses = [new(ForAWhile, active - 1, active)] });
        using FakeClient client = await EnterAsync(server, id);
        Assert.Equal(active, (await GivenAsync(client)).Bonuses[ForAWhile].Active);
        await server.LookAtGuildsAsync();
        Assert.True(_store.Storage.Guilds.All().Single().Active(ForAWhile));

        _clock.Later = TimeSpan.FromHours(1.1);
        await server.LookAtGuildsAsync();
        Assert.Equal(ForAWhile, (await ChangeAsync(client, 4)).Int());
        Assert.Empty((await GivenAsync(client)).Bonuses);
        Assert.Empty(await EffectsAsync(client));            // and it does nothing for it any more

        await BuyAsync(client, ForAWhile);                   // it can be bought as many times as one wants
        Assert.InRange((await GivenAsync(client)).Left(ForAWhile, ClockOfTheClient)!.Value.TotalHours, 23.9, 24);
    }

    /// <summary>
    /// What is learnt is worth something to each member at once, and to whoever comes in later: the client only writes it in the window of the guild, and was never told that it
    /// was for the character, so that its health stayed as it was until a fight.
    /// </summary>
    [Fact]
    public async Task What_the_guild_has_learnt_is_told_of_the_character_too()
    {
        if (MapTests.Client is null)
            return;
        long id = Add();
        int effect = GuildBonus.All[HealthI].Value;
        await using WakfuServer server = With(Of(id) with { Level = 1, Bonuses = [new(HealthI, _clock.GetUtcNow().AddMinutes(-119).ToUnixTimeMilliseconds(), 0)] });
        using (FakeClient client = await EnterAsync(server, id))
        {
            await client.WaitForAsync("ActorSpawnPhase");
            _clock.Later = TimeSpan.FromMinutes(2);
            await server.LookAtGuildsAsync();
            Assert.Equal([effect], await EffectsAsync(client));
            WireReader told = await client.WaitForAsync("HealthNow");
            Assert.Equal((id, CharacterSheet.HealthAt(1) + 5), (told.Long(), told.Int()));
        }

        using FakeClient again = await EnterAsync(server, id);
        byte[] sheet = again.Heard.Single(each => each.Name == FakeClient.HeardAs("CharacterInformation")).Body;
        Assert.Contains($"0001{effect:X8}00000000", Convert.ToHexString(sheet));       // the three lists: of its guild, of its haven world, and the last one
    }

    /// <summary>In a fight nothing changes for the character: its client is told once it is over.</summary>
    [Fact]
    public async Task What_is_learnt_during_a_fight_is_told_after_it()
    {
        if (MapTests.Client is null)
            return;
        long id = Add();
        await using WakfuServer server = With(Of(id) with { Level = 1, Bonuses = [new(HealthI, _clock.GetUtcNow().AddHours(-3).ToUnixTimeMilliseconds(), 0)] });
        using FakeClient client = await EnterAsync(server, id);
        await GivenAsync(client);
        bool fights = true;
        server.Guilds.IsFighting = _ => fights;
        await server.LookAtGuildsAsync();
        Assert.True((await GivenAsync(client)).Bonuses[HealthI].Active > 0);
        WakfuConnection me = server.Parts.Population.Everybody().Single();
        Assert.Empty(me.FromGuild[id]);

        fights = false;
        await server.Parts.Fights.Back(me);
        Assert.Equal([GuildBonus.All[HealthI].Value], await EffectsAsync(client));
    }

    /// <summary>What has been bought goes on with the server off and with nobody there, and lasts from when it was learnt and not from when somebody looks.</summary>
    [Fact]
    public async Task It_is_learnt_with_the_server_off_and_nobody_there()
    {
        if (MapTests.Client is null)
            return;
        long id = Add(), bought = _clock.GetUtcNow().AddHours(-26).ToUnixTimeMilliseconds();
        await using WakfuServer server = With(Of(id) with { Level = 10, Bonuses = [new(ForAWhile, bought, 0)] });
        await server.LookAtGuildsAsync();
        Assert.Equal(TimeSpan.FromDays(1).TotalMilliseconds, _store.Storage.Guilds.All().Single().Bonuses.Single().Active - bought);
        _clock.Later = TimeSpan.FromHours(4.1);              // six after it was learnt
        await server.LookAtGuildsAsync();
        Assert.Empty(_store.Storage.Guilds.All().Single().Bonuses);
    }

    /// <summary>One thing at a time, or two for whoever has learnt so; each asks for its level, its points and the right to buy.</summary>
    [Theory]
    [InlineData(Best, 1, 1_000, new int[0], new[] { HealthI }, 1)]
    [InlineData(Best, 1, 1_000, new int[0], new[] { HealthI, 75 }, 1)]
    [InlineData(Best, 1, 1_000, new[] { TwoAtOnce }, new[] { HealthI, 75 }, 2)]
    [InlineData(Best, 0, 1_000, new int[0], new[] { HealthI }, 0)]
    [InlineData(Best, 1, 199, new int[0], new[] { HealthI }, 0)]
    [InlineData(Best, 1, 1_000, new int[0], new[] { 76 }, 0)]   // the third level, with the second one still to be had
    [InlineData(Best, 1, 1_000, new[] { HealthI }, new[] { HealthI }, 0)]
    [InlineData(Worst, 1, 1_000, new int[0], new[] { HealthI }, 0)]
    public async Task It_takes_its_level_its_points_and_the_right_to_buy(long rank, int level, int points, int[] has, int[] wants, int queued)
    {
        if (MapTests.Client is null)
            return;
        long id = Add();
        await using WakfuServer server = With(Of(id, rank) with { Level = level, Points = points, Bonuses = [.. has.Select(each => new GuildBonusSheet(each, 1, 2))] });
        using FakeClient client = await EnterAsync(server, id);
        await GivenAsync(client);
        foreach (int each in wants)
            await BuyAsync(client, each);
        await client.SayAsync("GuildMoodRequest", SocialChannel, new WireWriter().Byte(3).ToArray());      // once it has kept this it has gone over the others
        Guild guild;
        for (int wait = 0; (guild = _store.Storage.Guilds.All().Single()).Members.Single().Mood != 3; wait++)
        {
            Assert.InRange(wait, 0, 400);
            await Task.Delay(25);
        }

        Assert.Equal(queued, guild.Bonuses.Count(each => each.Active == 0));
        Assert.Equal(points - guild.Bonuses.Where(each => each.Active == 0).Sum(each => GuildBonus.All[each.Id].Cost), guild.Points);
    }
}
