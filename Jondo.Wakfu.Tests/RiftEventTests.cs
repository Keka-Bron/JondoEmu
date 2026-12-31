using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The events with time rifts, from the offering that begins one to its archmonsters.</summary>
public sealed class RiftEventTests
{
    private const int Pirates = -2102, Beach = 33784, Boss = 5377;

    [Fact]
    public void Every_one_of_them_has_its_scenes_its_offering_and_six_players_for_a_rift()
    {
        if (MapTests.Client is not { } folder)
            return;
        Challenge[] all = [.. Challenge.All(folder).Values.Where(each => each.HasRifts)];
        Assert.True(all.Length > 15);
        Assert.All(all, each => Assert.Equal(6, each.PlayersForRift));
        Assert.All(all, each => Assert.NotNull(RiftScenes.Of(folder, each.Id)));
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        Assert.All(all, each => Assert.True(kinds.ContainsKey(each.Of("bossbreedid")), $"{each.Id}"));
        RiftScenes scenes = RiftScenes.Of(folder, Pirates)!;
        Assert.Equal((21597, 21610, 21613), (scenes.Again, scenes.Horde, scenes.Bosses));
        Assert.Equal([21604, 21605, 21606, 21607], scenes.Rifts);
    }

    [Fact]
    public void A_cell_goes_to_the_scripts_as_the_client_reads_it()
    {
        long told = ChallengeHandler.AsLong(new Place(1358, -7, 41, -51));
        Assert.Equal((-7, 41, -51), ((int)((told >> 28 & 262143) - 131071), (int)((told >> 10 & 262143) - 131071), (int)((told & 1023) - 511)));
    }

    /// <summary>What is given stays in the store; with the last of it the event begins.</summary>
    [Fact]
    public void What_an_offering_has_been_given_is_kept()
    {
        using var store = new CharacterStore();
        store.Storage.Lands.Offer(Beach, 10431, 100);
        store.Storage.Lands.Offer(Beach, 10431, 50);
        store.Storage.Lands.Offer(Beach, 30774, 6);
        Assert.Equal(new Dictionary<int, int> { [10431] = 150, [30774] = 6 }, store.Storage.Lands.OfferedTo(Beach));
        Assert.Empty(store.Storage.Lands.OfferedTo(Beach + 1));
        store.Storage.Lands.EmptyOffering(Beach);
        Assert.Empty(store.Storage.Lands.OfferedTo(Beach));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Players_open_the_rifts_until_the_archmonsters_come(bool alone)
    {
        if (MapTests.Client is not { } folder)
            return;
        var rules = new WakfuRules { EnvironmentalQuests = false, EasierCollaboration = alone };
        var clock = new LaterClock();
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0, Rules = () => rules }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        ChallengeHandler challenges = server.Challenges;
        MonsterGroups monsters = server.Parts.Population.Monsters!;
        Territories lands = monsters.Territories!;
        int land = challenges.Offerings[Beach].Protector;
        Assert.Equal(Pirates, challenges.Offerings[Beach].Challenge.Id);
        Place place = lands.Of(1358).Single(each => each.Protector.Id == land).Ground[0];
        List<FakeClient> clients = [];
        try
        {
            foreach (string login in alone ? ["one"] : new[] { "one", "four", "three", "visits", "another", "stranger" })
            {
                string name = "Belnador" + (char)('a' + clients.Count);
                long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [1, 2], place) { IsNew = false, Experience = Experience.Of(100) })!.Id;
                (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
                clients.Add(client);
                await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
                await client.WaitForAsync("EnterWorld");
                await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
                await client.WaitForAsync("TerritoryChallenge");
            }

            WakfuConnection[] sides = [.. server.Parts.Population.Everybody()];
            Assert.All(sides, side => Assert.False(challenges.TakesPart(side)));
            Assert.True(await challenges.BeginAsync(land, Pirates));
            Assert.True(challenges.IsHeld(Beach));
            Assert.All(sides, side => Assert.True(challenges.TakesPart(side)));
            await challenges.StepAsync();
            GrowingResource[] Of(int kind) => [.. server.Fields!.In(1358).Where(each => each.Kind.Id == kind && each.Step == ChallengeHandler.Open)];
            Assert.Equal(30, Of(ChallengeHandler.Fragment).Length);

            // A fragment is one level of its state for everybody.
            Assert.Null(challenges.HelpOf(sides[^1]));
            GrowingResource piece = Of(ChallengeHandler.Fragment)[0];
            await challenges.CollectedAsync(sides[0], piece);
            await server.Fields!.ClearAsync([piece]);
            Assert.All(sides, side => Assert.Equal((ChallengeHandler.FragmentState, 1), challenges.HelpOf(side)));

            async Task BeatAsync(Func<MonsterGroup, bool> which)
            {
                MonsterGroup[] all = [.. challenges.GroupsOf(land).Where(which)];
                Assert.NotEmpty(all);
                foreach (MonsterGroup group in all)
                {
                    await challenges.BeatenAsync([sides[0]], [.. group.Monsters.Select(each => each.Kind.Id)], group);
                    await monsters.BeatenAsync(group);
                }
            }

            for (int horde = 0; horde < 6; horde++)
            {
                Assert.Empty(Of(ChallengeHandler.Rift));
                await BeatAsync(_ => true);                                  // the wave: twenty-five of them
                for (int left = 50; left > 0 && Of(ChallengeHandler.Rift).Length == 0; left--)
                    await challenges.StepAsync();                            // where it falls there may be no room: it is tried again
                GrowingResource rift = Assert.Single(Of(ChallengeHandler.Rift));
                for (int each = 0; each < sides.Length; each++)
                {
                    Assert.Equal(alone || each == 5 ? null : (each + 1, 6), challenges.StillWants(sides[each], rift));
                    if (each == 0 && !alone)
                        Assert.Equal((1, 6), challenges.StillWants(sides[each], rift));      // the same player again
                }

                await challenges.StepAsync();
                Assert.Empty(Of(ChallengeHandler.Rift));
                await BeatAsync(group => group.Monsters.Any(each => each.Kind.Id == Boss));
                clock.Later += TimeSpan.FromMinutes(3.1);
                foreach (FakeClient client in clients)
                {
                    await client.SayAsync("PlayedTimeRequest", 3, []);       // who says nothing for long is taken for gone
                    await client.WaitForAsync("PlayedTime");
                }

                await challenges.StepAsync();
            }

            Assert.Empty(Of(ChallengeHandler.Fragment));
            Assert.Equal(4, challenges.GroupsOf(land).Count(group => group.Monsters.Any(each => each.Kind.Id == Boss)));
            Assert.Null(challenges.StillWants(sides[0], Of(ChallengeHandler.Fragment).FirstOrDefault() ?? server.Fields!.In(1358).First()));
            await BeatAsync(group => group.Monsters.Any(each => each.Kind.Id == Boss));
            await challenges.StepAsync();
            Assert.False(challenges.IsHeld(Beach));
        }
        finally
        {
            clients.ForEach(client => client.Dispose());
        }
    }
}
