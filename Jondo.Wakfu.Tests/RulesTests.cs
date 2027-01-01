using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the operator of the server changes from its settings window.</summary>
public sealed class RulesTests
{
    [Theory]
    [InlineData("2026-12-27", WakfuCalendar.Auto, "2026-12-27")]
    [InlineData("2027-01-10", WakfuCalendar.Auto, "2027-01-10")]
    [InlineData("2027-01-20", WakfuCalendar.Auto, "2026-01-20")]                       // the year goes round
    [InlineData("2027-12-05", WakfuCalendar.Auto, "2026-12-05")]
    [InlineData("2028-01-08", WakfuCalendar.Auto, "2027-01-08")]
    [InlineData("2027-07-26", WakfuCalendar.Auto, "2026-07-26")]
    [InlineData("2027-07-27", WakfuCalendar.Auto, "2027-07-27")]                       // the client dates La Mädrague in 2027
    [InlineData("2027-08-30", WakfuCalendar.Auto, "2027-08-30")]
    [InlineData("2027-09-01", WakfuCalendar.Auto, "2026-09-01")]
    [InlineData("2028-08-01", WakfuCalendar.Auto, "2027-08-01")]
    [InlineData("2026-08-01", WakfuCalendar.Auto, "2026-08-01")]
    [InlineData("2028-02-29", WakfuCalendar.Auto, "2026-02-28")]
    [InlineData("2026-12-27", WakfuCalendar.Kwismas, "2026-12-27")]
    [InlineData("2027-06-15", WakfuCalendar.WithoutKwismas, "2026-06-15")]
    [InlineData("2027-06-15", WakfuCalendar.Season3, "2026-06-15")]
    [InlineData("2026-12-27", WakfuCalendar.Season6, "2026-12-27")]
    public void The_world_goes_by_the_date_it_is_held_at(string today, WakfuCalendar held, string date) =>
        Assert.Equal(DateTime.Parse(date), YearOfEvents.At(DateTime.Parse(today).AddHours(12), held).Date);

    [Theory]
    [InlineData("2027-06-15", WakfuCalendar.Kwismas, "2026-12-25", "2027-01-11")]
    [InlineData("2026-12-10", WakfuCalendar.Kwismas, "2026-12-25", "2027-01-11")]       // every present, not only those of ten days
    [InlineData("2026-12-27", WakfuCalendar.WithoutKwismas, "2026-11-04", "2026-12-01")]
    [InlineData("2026-12-27", WakfuCalendar.Season3, "2026-05-06", "2026-07-07")]
    [InlineData("2027-08-20", WakfuCalendar.Season6, "2026-11-04", "2027-01-05")]
    public void Days_go_by_where_the_date_is_held(string today, WakfuCalendar held, string from, string until)
    {
        DateTime first = DateTime.Parse(from), last = DateTime.Parse(until).AddDays(-1), start = DateTime.Parse(today).AddHours(23);
        for (int each = 0; each < 5; each++)
        {
            DateTime day = YearOfEvents.At(start.AddDays(each), held), next = YearOfEvents.At(start.AddDays(each + 1), held);
            Assert.InRange(day.Date, first, last);
            Assert.True(next == day.AddDays(1) || day.Date == last && next.Date == first, $"{day} and then {next}");
        }
    }

    [Fact]
    public void The_chest_of_an_account_has_as_many_tabs_as_it_is_told_and_none_with_something_in_it_goes()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int acorn = 2340;
        Assert.Equal((1, 50, 10), (new WakfuRules { ChestTabs = 0 }.Sound().ChestTabs, new WakfuRules { ChestTabs = 99 }.Sound().ChestTabs, new WakfuRules().Sound().ChestTabs));
        using var store = new CharacterStore();
        var book = new ItemBook(folder);
        AccountChest Of(int tabs) => new(7, store.Storage.Items, store.Storage.Chests, book, tabs);
        AccountChest many = Of(12);
        Assert.Equal(12, many.Sheets.Count);
        many.Put("12", 4, new OwnedItem(store.Storage.Items.NextUid(), -7, acorn));
        many.Changes();
        AccountChest few = Of(3);
        Assert.Equal(["1", "2", "3", "12"], few.Sheets.Select(tab => tab.Id));
        few.Take("12", 4, 1);
        few.Changes();
        Assert.Equal(3, Of(3).Sheets.Count);
    }

    [Fact]
    public async Task Conditions_of_the_season_go_by_that_date_and_the_rest_by_the_clock()
    {
        using var door = new TcpListener(IPAddress.Loopback, 0);
        door.Start();
        using var socket = new TcpClient();
        await socket.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)door.LocalEndpoint).Port);
        var client = new WakfuConnection(socket, ProtocolProfile.For("1.94.3")) { Character = new WakfuCharacter(1, 1, "Belnador", 8, [], new Place(527, 0, 0, 0)) };
        var questions = new PlayerQuestions(client, null!, null!, () => 0, new DateTime(2026, 12, 27, 23, 0, 0), new DateTime(2026, 5, 12, 23, 0, 0));
        double Ask(string name, params double[] given) => questions.Answer(name, [.. given.Select(each => new CriterionValue(each, null))]);
        Assert.True(Ask("getdate") >= Ask("getdate", 5, 5, 2026, 9, 0, 0) && Ask("getdate") <= Ask("getdate", 7, 7, 2026, 8, 59, 59));
        Assert.Equal(5, Ask("getmonth"));
        Assert.Equal(11, Ask("getdayintervalsince", 1, 5, 2026, 0, 0, 0));
        Assert.Equal(0, Ask("isday"));
    }

    [Fact]
    public void An_amount_has_so_many_hundredths_more()
    {
        Assert.Equal((100, 150, 400, 0), (WakfuRules.More(100, 0), WakfuRules.More(100, 50), WakfuRules.More(100, 300), WakfuRules.More(0, 300)));
        Assert.Equal(101_000_000_000_000, WakfuRules.More(1_000_000_000_000, 10_000));
    }

    [Fact]
    public void Hard_monsters_have_three_times_their_health_and_their_blows()
    {
        var kind = new Monster(17, 1, 30, 30)
        {
            Characteristics = new Dictionary<FighterStat, PerLevel> { [FighterStat.Health] = new(500, 0) },
        };
        var monsters = new Dictionary<int, Monster> { [17] = kind };
        var book = new SpellBook("");
        bool hard = false;
        var challengers = new Challengers(book, new FightSpells(book, monsters), new Dictionary<int, Breed>(), null!, null!, monsters)
            { TimesStronger = () => hard ? WakfuRules.HardcoreFactor : 1 };
        var start = new Place(1, 0, 0, 0);
        var group = new MonsterGroup(-2, new MonsterArea(1, 0, 0, 1, 1, [17]), [new WorldMonster(-1, kind, 30, start)]);
        (int, int) Now() => Assert.Single(challengers.Of(group)) is var one ? (one.Health, one.Strength) : default;
        Assert.Equal((500, 100), Now());
        hard = true;
        Assert.Equal((1500, 300), Now());
    }

    [Fact]
    public void What_makes_no_sense_is_brought_back()
    {
        WakfuRules sound = new WakfuRules { ExperienceBonusPercent = -5, StartingLevel = 900, StartingKamas = -1, CharactersPerAccount = 0, WelcomeMessage = null!, Calendar = (WakfuCalendar)99 }.Sound();
        Assert.Equal(new WakfuRules { StartingLevel = WakfuRules.MostLevel, CharactersPerAccount = 1 }, sound);
    }
}
