using System.Net;
using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The Advent Calendar of Kwismas, played from the first delivery to the last with the messages of a client.</summary>
public sealed class KwismasTests
{
    private const int First = 5742, Last = 5765, Tree = 834, Sebsokk = 5662, LastGift = 31400;
    private const long Fair = 337, Talking = 1335;
    private static readonly int[] Talks = [6265, 6263];
    private static readonly Place Beside = new(Fair, 52, -125, 0), FarAway = new(527, 8, 53, 0);

    /// <summary>What each of his replies asks for, by the client: the quest, its goal, and how many of what.</summary>
    private static (int Dialog, int Reply, int Quest, int Goal, int Item, int Quantity)[] Deliveries(string folder) =>
    [
        .. Dialog.All(folder).Values.Where(dialog => Talks.Contains(dialog.Id)).SelectMany(dialog => dialog.Replies.Select(reply => (dialog.Id, Reply: reply.Id, Asks: Regex.Match(
                reply.Criterion, @"Running\((\d+)\)\s*and not \w+\((\d+)\)\s*and GetItemQuantity\((\d+)\) >= (\d+)")))).Where(each => each.Asks.Success)
            .Select(each => (each.Id, each.Reply, Number(each.Asks, 1), Number(each.Asks, 2), Number(each.Asks, 3), Number(each.Asks, 4))).OrderBy(each => each.Item3).ThenBy(each => each.Item2),
    ];

    private static int Number(Match match, int group) => int.Parse(match.Groups[group].Value);

    private sealed class Visit(CharacterStore store, WakfuServer server, FakeClient wire, long id) : IAsyncDisposable
    {
        private int _pings;
        public WakfuConnection Player => field ??= server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);

        public static async Task<Visit> AtAsync(string folder, DateTimeOffset now, int level, Place place)
        {
            var clock = new HandClock();
            clock.Ahead = now - clock.GetUtcNow();
            var store = new CharacterStore();
            var server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
            server.UseClient(folder);
            const string login = "kwismas", name = "Liorane";
            long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(level) })!.Id;
            server.Start();
            (FakeClient wire, _) = await FakeClient.ArriveAsync(server.Port, login);
            await wire.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await wire.WaitForAsync("EnterWorld");
            await wire.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            await wire.WaitForAsync("ActorSpawnPhase");
            var visit = new Visit(store, server, wire, id);
            await visit.SyncAsync();
            return visit;
        }

        /// <summary>Until the server has done all that it was asked for.</summary>
        private async Task SyncAsync()
        {
            await wire.SayAsync("ServerPingRequest", 3, new WireWriter().Byte(1).Int(++_pings).Long(0).ToArray());
            WireReader back;
            do
            {
                back = await wire.WaitForAsync("PingResult");
                back.Byte();
            } while (back.Int() != _pings);
        }

        /// <summary>Goes to Sebsokk with something and says that it is here.</summary>
        public async Task GiveAsync(int dialog, int reply, int item, int quantity)
        {
            Player.Belongings!.Add(item, quantity, out _);
            await wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(server.Parts.Residents.Find(Fair, Sebsokk)!.Value.Id).Long(Talking).ToArray());
            Assert.Equal(dialog, (await wire.WaitForAsync("DialogOpen")).Int());
            await wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(dialog).Int(reply).ToArray());
            await SyncAsync();
        }

        public async ValueTask DisposeAsync()
        {
            wire.Dispose();
            await server.DisposeAsync();
            store.Dispose();
        }
    }

    private static DateTimeOffset On(int year, int month, int day) => new(year, month, day, 12, 0, 0, TimeSpan.Zero);

    /// <summary>The client asks for nothing but to have done the day before, and he takes what is of any day that has come: who begins late does them all at once.</summary>
    [Fact]
    public async Task Who_begins_in_January_can_still_do_all_of_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        var deliveries = Deliveries(folder);
        Assert.Equal((27, First, Last), (deliveries.Length, deliveries[0].Quest, deliveries[^1].Quest));
        await using var visit = await Visit.AtAsync(folder, On(2027, 1, 2), 25, Beside);
        foreach (var (dialog, reply, quest, goal, item, quantity) in deliveries)
        {
            Assert.Contains(quest, visit.Player.Quests!.Started.Keys);
            await visit.GiveAsync(dialog, reply, item, quantity + 1);
            Assert.Contains(goal, visit.Player.Quests.Goals);
            Assert.Equal(1, visit.Player.Belongings!.Count(item));                           // he keeps what he asked for, and no more
            visit.Player.Belongings.Take(item, 1);
        }

        Assert.All(Enumerable.Range(First, Last - First + 1), quest => Assert.Contains(quest, visit.Player.Quests!.Finished.Keys));
        Assert.Equal(1, visit.Player.Belongings!.Count(LastGift) + visit.Player.Waiting.Count(each => each.Kind == LastGift));
    }

    [Fact]
    public async Task He_takes_nothing_of_a_day_that_has_not_come()
    {
        if (MapTests.Client is not { } folder)
            return;
        await using var visit = await Visit.AtAsync(folder, On(2026, 12, 5), 25, Beside);
        foreach (var (dialog, reply, quest, goal, item, quantity) in Deliveries(folder).Where(each => each.Quest <= First + 5))
        {
            await visit.GiveAsync(dialog, reply, item, quantity);
            bool come = quest < First + 5;
            Assert.Equal((come, come ? 0 : quantity), (visit.Player.Quests!.Goals.Contains(goal), visit.Player.Belongings!.Count(item)));
        }
    }

    /// <summary>Their words call from afar, "jump into a boat and sail on over"; and nobody gives them.</summary>
    [Theory]
    [InlineData(2026, 11, 30, 25, false)]
    [InlineData(2026, 12, 2, 24, false)]
    [InlineData(2026, 12, 2, 25, true)]
    [InlineData(2027, 1, 9, 200, true)]
    [InlineData(2027, 1, 11, 200, false)]
    public async Task It_calls_whoever_is_of_its_level_wherever_it_is_while_it_lasts(int year, int month, int day, int level, bool calls)
    {
        if (MapTests.Client is not { } folder)
            return;
        await using var visit = await Visit.AtAsync(folder, On(year, month, day), level, FarAway);
        Assert.Equal((calls, calls), (visit.Player.Quests!.Started.ContainsKey(First), visit.Player.Quests.Started.ContainsKey(Tree)));
    }

    /// <summary>"The machine just next to Father Kwismas", says his token; and what he lost is with "the monsters scattered around here".</summary>
    [Fact]
    public void The_island_has_him_and_the_creatures_that_what_is_asked_for_comes_from()
    {
        if (StoryBook.Shipped is not { } book)
            return;
        const int father = 2226, machine = 71;
        const long island = 472;
        Npc him = Assert.Single(book.People.Npcs, npc => npc.Kind == father && npc.World == island);
        var (_, beside) = Assert.Single(book.Where.Values, each => each.World == island && each.Element.Kind == ElementKind.ExchangeMachine && each.Element.Parameter == machine.ToString());
        Assert.InRange(Math.Abs(him.X - beside.X) + Math.Abs(him.Y - beside.Y), 1, 3);
        Assert.True(book.Maps.CanStand(new Place(island, him.X, him.Y, him.Altitude)));

        var near = book.Areas.Where(area => area.World == island).ToArray();
        Assert.All(near, area => Assert.NotNull(book.Maps.Nearest(island, area.X, area.Y, 2, book.Maps.IsForMonsters)));
        HashSet<int> living = [.. near.SelectMany(area => area.Monsters).SelectMany(kind => book.Monsters[kind].Drops).Select(drop => drop.Item)];
        int[] only = [15088, 10591, 10592, 10593, 10594, 10595, 10598, 10636, 15136, 15137, 15138, 15139];
        Assert.All(only, item => Assert.Contains(item, living));
        Assert.All(book.Recipes[10597], recipe => Assert.All(recipe.Ingredients, each => Assert.Contains(each.Item, living)));      // the wreath is made of his holly
    }
}
