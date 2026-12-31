using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Battles;
using Jondo.Wakfu.Server.Bots;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Nations;
using Jondo.Wakfu.Server.Trade;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the simulated players leave to the people: the posts, the territories, the cheap goods and the server as it was.</summary>
public sealed class SimulatedCitizenTests : IAsyncLifetime
{
    private const int Bonta = 31;
    private static readonly DateTimeOffset Election = new(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    /// <summary>A clock that only goes on when the test says so.</summary>
    private sealed class Still : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = Election.AddHours(12);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly CharacterStore _store = new();
    private readonly Still _clock = new();
    private volatile WakfuRules _rules = new() { SimulatedPlayers = true, SimulatedPolitics = true };
    private WakfuServer _server = null!;

    private IWakfuNations Nations => _store.Storage.Nations;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => _rules }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private long Citizen(string name, long account)
    {
        long id = _store.Add(new WakfuCharacter(0, account, name, 8, [], new Place(527, 8, 53, 0)) { IsNew = false, Nation = Bonta })!.Id;
        Nations.AddScore(id, Bonta, 1500);
        return id;
    }

    /// <summary>One stands, with as many votes as asked for, by accounts from a number on.</summary>
    private void Stand(long id, int votes, long voters)
    {
        Assert.True(Nations.Stand(Bonta, Election, id, "Words"));
        for (int vote = 0; vote < votes; vote++)
            Assert.True(Nations.Vote(Bonta, Election, voters + vote, id));
    }

    private Task CountAsync()
    {
        _clock.Now = Election.AddDays(3);
        return _server.Parts.Nations.SettleAsync();
    }

    [Fact]
    public void A_server_that_had_them_on_goes_on_as_it_was_until_somebody_says_otherwise()
    {
        var before = new WakfuRules { SimulatedPlayers = true, SimulatedPlayersMax = 200 };
        Assert.False(before.SimulatedTrade || before.SimulatedPolitics || before.SimulatedPatrols || before.SimulatedBattles || new WakfuRules().SimulatedPlayers);
        foreach (int most in new[] { 20, 36, 200 })
            Assert.All(Enumerable.Range(1, most), slot => Assert.Equal(SimulatedAccounts.First + slot, CitizenProfile.Identity(slot, most, before)));
        Assert.Contains(Enumerable.Range(1, 36), slot => CitizenProfile.Merchant(CitizenProfile.Identity(slot, 36, before with { SimulatedTrade = true })));
        Assert.DoesNotContain(Enumerable.Range(1, 36), slot => CitizenProfile.Delegate(CitizenProfile.Identity(slot, 36, before with { SimulatedTrade = true })));
    }

    [Fact]
    public async Task A_person_who_stands_wins_over_them_whatever_the_votes()
    {
        long bot = Citizen("Vebros", SimulatedAccounts.First + 7001), person = Citizen("Belnador", 5);
        Stand(bot, 3, SimulatedAccounts.First + 7000);
        Stand(person, 1, 5);
        await CountAsync();
        Assert.Equal(person, Nations.Governor(Bonta)!.CharacterId);
    }

    [Fact]
    public async Task They_only_govern_where_no_person_does()
    {
        long bot = Citizen("Vebros", SimulatedAccounts.First + 7001), person = Citizen("Belnador", 5);
        Nations.Govern(Bonta, new InOffice(person, Election.AddDays(-14), "Mine", InOffice.NoTitle));
        Stand(bot, 3, SimulatedAccounts.First + 7000);
        await CountAsync();
        Assert.Equal(person, Nations.Governor(Bonta)!.CharacterId);     // who did not stand again, and nobody else wanted it

        Nations.Leave(Bonta, person);
        await _server.Parts.Nations.SettleAsync();
        Assert.Equal(bot, Nations.Governor(Bonta)!.CharacterId);

        // And not a moment longer than they are allowed to.
        Nations.Appoint(Bonta, Minister.Deputy, bot);
        _rules = _rules with { SimulatedPolitics = false };
        await _server.Parts.Nations.SettleAsync();
        Assert.Null(Nations.Governor(Bonta));
        Assert.Empty(Nations.Ministers(Bonta));
    }

    [Fact]
    public void Their_votes_do_not_keep_a_governor_that_the_people_do_not_want()
    {
        long bot = Citizen("Vebros", SimulatedAccounts.First + 7001);
        Stand(bot, 3, SimulatedAccounts.First + 7000);
        Assert.True(Nations.Vote(Bonta, Election, 5, bot));
        Nations.Govern(Bonta, new InOffice(bot, Election, "", InOffice.NoTitle));
        Assert.Equal(1, Nations.Survey(Bonta).Voters);
        Assert.True(Nations.Review(Bonta, 5, -1, Election.AddDays(4)));
        Assert.Null(Nations.Governor(Bonta));
    }

    [Theory]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("pt")]
    [InlineData("ru")]
    [InlineData("en")]
    public async Task Everybody_reads_what_they_say_in_its_own_language(string language)
    {
        long account = SimulatedAccounts.First + 7001, me = Citizen("Belnador", FakeAccounts.Staff.Length);
        Stand(Citizen("Vebros", account), 0, 0);
        string words = NationHandler.Platform(CitizenProfile.For(account), language);
        Assert.Equal(5, new[] { "es", "fr", "pt", "en", "ru" }.Select(each => NationHandler.Platform(CitizenProfile.For(account), each)).Distinct().Count());
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using (client)
        {
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(me).LongText("Belnador").ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, System.Text.Encoding.UTF8.GetBytes(language));
            await client.WaitForAsync("ActorSpawnPhase");
            await client.SayAsync("CandidateListRequest", 3, new WireWriter().Int(0).ToArray());
            byte[] list = (await client.WaitForAsync("CandidateList")).Rest().ToArray();
            Assert.True(list.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(words)) >= 0, words);
        }
    }

    [Fact]
    public void What_goes_cheap_is_for_the_people_first()
    {
        long now = Election.ToUnixTimeMilliseconds(), hour = (long)TimeSpan.FromHours(1).TotalMilliseconds;
        Entry Listed(long account, MarketTime time, int days, int hours) =>
            new(1, account, "", new OwnedItem(1, 0, 1723), 5, 1, time, now - hours * hour + days * 24 * hour);
        foreach (var (time, days) in new[] { (MarketTime.SevenDays, 7), (MarketTime.FourteenDays, 14), (MarketTime.TwentyEightDays, 28) })
        {
            Assert.False(MarketHandler.MayBuy(Listed(5, time, days, 23), now));
            Assert.True(MarketHandler.MayBuy(Listed(5, time, days, 25), now));
        }
        Assert.False(MarketHandler.MayBuy(Listed(SimulatedAccounts.First + 6006, MarketTime.SevenDays, 7, 25), now));
    }

    [Fact]
    public void A_territory_only_changes_hands_for_people()
    {
        BattlePlayer Player(int side, int nation, int score, bool simulated) => new(side + nation, side, nation) { Score = score, IsSimulated = simulated };
        BattlePlayer bot = Player(Battle.Attackers, 32, 90, true), person = Player(Battle.Attackers, 33, 10, false), owner = Player(Battle.Defenders, Bonta, 0, false);
        Assert.Equal((false, Bonta), Battle.Outcome([90, 0], [bot], Bonta));
        Assert.Equal((false, Bonta), Battle.Outcome([90, 0], [bot, owner], Bonta));
        Assert.Equal((true, 33), Battle.Outcome([100, 0], [bot, person, owner], Bonta));
        Assert.Equal((false, Bonta), Battle.Outcome([10, 10], [person, owner], Bonta));
    }
}
