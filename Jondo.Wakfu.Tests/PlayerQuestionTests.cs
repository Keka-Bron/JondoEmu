using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What the client's tables ask about a player: whatever the server does not know counts as no, and nothing happens where the client shows that it would.</summary>
public sealed class PlayerQuestionTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    /// <summary>The questions that are left without an answer, each with why.</summary>
    private static readonly Dictionary<string, string> _left = new()
    {
        ["getwakfugauge"] = "the balance of wakfu and stasis of a character (message 13273), of which the client does not say what moves it",
        ["getstasisgauge"] = "the same",
        ["hasanothersameequipment"] = "asked by the client of what one puts on",
        ["getcharac"] = "asked by the client of what one puts on",
        ["getcharacmax"] = "asked by the client of what one puts on",
        ["getcharacteristic"] = "out of a fight everybody is whole, so that what heals is never of use",
        ["getcharacteristicmax"] = "the same",
        ["scenariovar"] = "what the scenes of the client remember; ours are told by the stories",
        ["hasnationjob"] = "nobody can be a soldier of a nation yet",
        ["ischallengeuser"] = "asked of what grows for a challenge",
        ["isbrave"] = "whoever wears one thing that opens one door",
        ["getglobalvariable"] = "but for whether Ogrest has fallen: the only other one is of the servers that begin anew",
        ["faux"] = "never, in French",
    };

    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    /// <summary>The six quests that give a picture for the marks of the map: the client only takes them with the rest of its character.</summary>
    [Fact]
    public void The_marks_that_quests_give_come_with_the_character()
    {
        if (MapTests.Client is null)
            return;
        long id = _store.Add(new WakfuCharacter(0, 4, "Belnador", 8, [1, 2], new Place(527, 0, 0, 0)) { IsNew = false })!.Id;
        Assert.Empty(_server.Parts.Quests.MapMarksOf(id));
        _store.Storage.Quests.Save(id, new QuestLog { Finished = { [264] = 1, [268] = 1, [269] = 1 } });
        Assert.Equal([14, 21, 42], _server.Parts.Quests.MapMarksOf(id));

        CharacterSheet none = new(id, 4, "Belnador", 8, [1, 2]), three = none with { MapMarks = [14, 21, 42] };
        byte[] before = none.ForItsPlayer(), after = three.ForItsPlayer();
        int at = Enumerable.Range(0, before.Length).First(each => before[each] != after[each]);
        Assert.Equal((before.Length + 3, 3, "0E152A"), (after.Length, after[at], Convert.ToHexString(after, at + 1, 3)));
    }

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

    private async Task<FakeClient> ComeInAsync(long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        return client;
    }

    private WakfuConnection Player(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);

    private PlayerQuestions Asked(long id) => _server.Parts.Quests.QuestionsOf(Player(id))!;

    /// <summary>Every condition of the machines, chests, doors, devices, conversations, quests, recipes, resources and items.</summary>
    private static IEnumerable<(string Table, string When)> Conditions(string client) =>
    [
        .. ExchangeMachine.All(client).Values.SelectMany(each => each.Exchanges.Values).Select(each => ("machine", each.When)),
        .. LootChest.All(client).Values.Select(each => ("chest", each.When)),
        .. Teleporter.All(client).Values.SelectMany(each => each.Exits).Select(each => ("door", each.Criterion)),
        .. Activable.All(client).Values.SelectMany(each => each.Actions).SelectMany(each => each.Groups).SelectMany(each => each.Steps.Select(step => step.When).Append(each.When)).Select(each => ("device", each)),
        .. Dialog.All(client).Values.SelectMany(each => each.Replies.Select(reply => reply.Criterion).Append(each.When)).Select(each => ("conversation", each)),
        .. Quest.All(client).Values.Select(each => ("quest", each.When)),
        .. Recipe.All(client).Values.Select(each => ("recipe", each.When)),
        .. Resource.All(client).Values.SelectMany(each => each.Steps.Values).SelectMany(each => each).Select(each => ("resource", each.When)),
        .. new ItemBook(client).Items.Values.SelectMany(each => each.Actions.Select(action => action.Criterion).Append(each.ToUse).Concat(each.Criteria.Chunk(2).Select(pair => pair[^1]))).Select(each => ("item", each)),
    ];

    [Fact]
    public async Task Every_question_of_every_table_has_an_answer_or_a_reason()
    {
        if (MapTests.Client is not { } folder)
            return;
        long id = _store.Add(new WakfuCharacter(0, 3, "Ordavin", 8, [1, 2], new Place(527, 72, -11, 0)) { IsNew = false })!.Id;
        using FakeClient client = await ComeInAsync(id, "Ordavin");
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.WaitForAsync("ActorSpawnPhase");
        await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
        HashSet<string> unknown = [];
        PlayerQuestions asked = Asked(id), listening = new(Player(id), _server.Parts.Quests.Book!, _store.Storage.Quests.Of(id), () => 0, DateTime.UtcNow, DateTime.UtcNow)
        {
            Unknown = name => unknown.Add(name),
        };
        Dictionary<string, string> where = [];
        foreach (var (table, when) in Conditions(folder).Where(each => each.When.Length > 0).Distinct())
            Criterion.Holds(when, (name, given) =>
            {
                int before = unknown.Count;
                double answer = listening.Answer(name, given);
                if (unknown.Count > before)
                    where[name] = $"{table}: {when}";
                return answer;
            }, inspectAll: true);
        Assert.True(where.Count > 5, "the tables were not read");
        Assert.Empty(where.Where(each => !_left.ContainsKey(each.Key)).Select(each => $"{each.Key} ({each.Value})"));
        Assert.Empty(_left.Keys.Except(unknown));            // and none is left in the list that has an answer by now
        Assert.True(asked.Holds("GetBooleanSystemConfiguration(\"companions.enabled\") and not GetBooleanSystemConfiguration(\"beta.mode\") and not IsNeoServer()"));
        Assert.True(asked.Holds("GetTerritoryId() > 0 and not IsHavenWorld() and not IsBattleground() and not HasUnlockedCompanion(2827)"));
    }

    /// <summary>Some islands let everybody out into the nation it came from, by the world that the client is told it was in before.</summary>
    [Fact]
    public async Task The_world_one_comes_from_is_told_and_kept()
    {
        if (MapTests.Client is null)
            return;
        const long library = 436, temple = 1089, tavern = 527;
        long id = _store.Add(new WakfuCharacter(0, 3, "Ordavin", 8, [1, 2], new Place(library, -2, -2, 0)) { IsNew = false })!.Id;
        static long CameFrom(WireReader entered) => new WireReader(entered.Raw(entered.Short())[^sizeof(long)..]).Long();     // the sheet ends with it
        using (FakeClient client = await ComeInAsync(id, "Ordavin"))
        {
            Assert.Equal(library, CameFrom(await client.WaitForAsync("EnterWorld")));             // in no other yet
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
            WakfuConnection player = Player(id);
            await _server.Parts.World.TravelAsync(player, new Place(temple, 4, 1, 25));
            Assert.Equal(library, CameFrom(await client.WaitForAsync("EnterWorld")));
            Assert.True(_server.Parts.Quests.QuestionsOf(player)!.Holds("GetLastInstanceId() == 436"));
        }

        await Task.Delay(300);
        using (FakeClient client = await ComeInAsync(id, "Ordavin"))
        {
            Assert.Equal(library, CameFrom(await client.WaitForAsync("EnterWorld")));             // also after leaving the game
            await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            await client.WaitForAsync("ActorSpawnPhase");             // once it is all told
            WakfuConnection player = Player(id);
            await _server.Parts.World.TravelAsync(player, new Place(9, 0, 0, 0));                 // a bag is no other world
            await client.WaitForAsync("EnterWorld");
            Assert.True(_server.Parts.Quests.QuestionsOf(player)!.Holds("GetLastInstanceId() == 436"));
            await _server.Parts.World.TravelAsync(player, new Place(tavern, 72, -11, 0));
            await client.WaitForAsync("EnterWorld");
            Assert.True(_server.Parts.Quests.QuestionsOf(player)!.Holds("GetLastInstanceId() == 436"));
        }
    }

    /// <summary>Whoever looks after the trees sells five cuttings, where the territory wants trees.</summary>
    [Fact]
    public async Task Seeds_are_sold_where_the_territory_wants_them()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int account = 3, greets = 3641, whatIsThere = 9210, goods = 3647, price = 5_000;
        Place seller = new(527, -219, -46, 5);
        long id = _store.Add(new WakfuCharacter(0, account, "Ordavin", 8, [1, 2], seller) { IsNew = false, Experience = Experience.Of(30) })!.Id;
        _store.Storage.Items.Pay(account, 3 * price);
        using FakeClient client = await ComeInAsync(id, "Ordavin");
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(greets).Int(whatIsThere).ToArray());
        Assert.Equal(goods, (await client.WaitForAsync("DialogStep")).Int());

        var replies = Dialog.All(folder)[goods].Replies.Where(each => each.Criterion.Length > 0).ToList();
        var deeds = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds;
        Assert.All(replies, each => Assert.True(deeds[each.Id] is { Pays: price } deed && deed.Gives.Values.Single() == 5, $"{each.Id}"));
        DialogReply sold = replies.First(each => Asked(id).Holds(each.Criterion)), refused = replies.First(each => !Asked(id).Holds(each.Criterion));
        foreach (DialogReply reply in new[] { refused, sold })
            await client.SayAsync("DialogReplyRequest", WorldChannel, new WireWriter().Int(goods).Int(reply.Id).ToArray());
        await client.WaitForAsync("InventoryChanges");
        Assert.Equal((5, 0), (_store.Storage.Items.Of(id).Where(each => each.Kind == deeds[sold.Id].Gives.Keys.Single()).Sum(each => each.Quantity), _store.Storage.Items.Of(id).Count(each => each.Kind == deeds[refused.Id].Gives.Keys.Single())));
        Assert.Equal(2 * price, _store.Storage.Items.Kamas(account));
    }
}
