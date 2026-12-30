using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What players do with each other: parties, contacts and exchanges.</summary>
public sealed class SocialTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;
    private const int Straw = 4278;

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
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");         // it has been let in altogether by the time anything else is answered
        return (client, id);
    }

    private static WireWriter Name(string name) => new WireWriter().ShortText(name);

    private static async Task<(long Id, List<long> Members)> PartyAsync(FakeClient client)
    {
        WireReader update;
        long id;
        do
        {
            update = await client.WaitForAsync("PartyUpdate");
            id = update.Long();
        } while (!update.Bool());

        update.Raw(update.Short());
        List<long> members = [];
        for (int left = update.Short(); left > 0; left--)
        {
            members.Add(update.Long());
            update.Raw(update.Short());
        }

        return (id, members);
    }

    /// <summary>All the people of a world were told to whoever came to it, and its client complains of each one that is too far.</summary>
    [Fact]
    public async Task Only_the_people_around_are_told()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient client, long id) = await EnterAsync("one", 3, "Belnador");
        using (client)
        {
            Place place = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id).Character!.Place;
            const long first = -1_000_001;
            var here = _server.Residents.Everybody.Index().Where(each => each.Item.World == place.World && each.Item.When.Length == 0).ToList();
            bool Near(Npc npc) => Population.InSight(place, place with { X = npc.X, Y = npc.Y });
            Assert.Contains(here, each => Near(each.Item));
            Assert.Contains(here, each => !Near(each.Item));
            Assert.All(here, each => Assert.Equal(Near(each.Item), client.HasHeard("ActorSpawn", first - each.Index)));
        }
    }

    /// <summary>A party that stands still was told where it was every two seconds, whoever plays alone with heroes too.</summary>
    [Fact]
    public async Task A_party_is_told_where_it_is_when_that_changes()
    {
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, _) = await EnterAsync("other", 5, "Selmaris");
        using (first)
        using (second)
        {
            await first.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("selmaris").ToArray());
            await second.WaitForAsync("PartyInvitation");
            await second.SayAsync("PartyAnswerRequest", WorldChannel, new WireWriter().Byte(1).Bool(true).ShortText("Belnador").ShortText("Selmaris").Long(firstId).ToArray());
            await PartyAsync(first);
            await first.WaitForAsync("PartyUpdate");                                // where they are, once
            async Task<int> NewsAsync()
            {
                int before = first.Heard.Count(each => each.Name == "PartyUpdate");
                await Task.Delay(TimeSpan.FromSeconds(7));
                await first.SayAsync("PlayedTimeRequest", WorldChannel, []);
                await first.WaitForAsync("PlayedTime");
                return first.Heard.Count(each => each.Name == "PartyUpdate") - before;
            }

            Assert.Equal(0, await NewsAsync());
            var walk = new WireWriter().Int(1);
            new WalkPath(8, 53, 0, [new Step(2, 0)]).Write(walk);
            await second.SayAsync("WalkRequest", WorldChannel, walk.ToArray());
            Assert.Equal(1, await NewsAsync());
        }
    }

    [Fact]
    public async Task Two_go_together_talk_and_part()
    {
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        using (first)
        using (second)
        {
            await first.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("selmaris").ToArray());
            WireReader asked = await second.WaitForAsync("PartyInvitation");
            Assert.Equal((PartyUpdate.Party, (byte)8), (asked.Byte(), asked.Byte()));
            asked.Raw(8);
            Assert.Equal(firstId, asked.Long());

            byte[] yes = new WireWriter().Byte(1).Bool(true).ShortText("Belnador").ShortText("Selmaris").Long(firstId).ToArray();
            await second.SayAsync("PartyAnswerRequest", WorldChannel, yes);
            (long party, List<long> members) = await PartyAsync(first);
            Assert.Equal(PartyUpdate.Party, (byte)(party >> 56));
            Assert.Equal([firstId, secondId], members);
            Assert.Equal((party, 2), (await PartyAsync(second) is var other ? (other.Id, other.Members.Count) : default));

            await first.SayAsync("PartyInviteRequest", WorldChannel, new WireWriter().Byte(1).Long(0).Long(0).Byte(0).ShortText("Selmaris").ToArray());
            WireReader error = await first.WaitForAsync("PartyError");
            error.Byte();
            Assert.Equal(PartyError.AlreadyInParty, error.Int());

            await second.SayAsync("PartyLeadRequest", WorldChannel, new WireWriter().Long(party).Long(secondId).ToArray());
            await second.WaitForAsync("PartyError");                                 // only who leads gives it
            await first.SayAsync("PartyLeadRequest", WorldChannel, new WireWriter().Long(party).Long(secondId).ToArray());
            WireReader leader = await second.WaitForAsync("PartyLeader");
            Assert.Equal((secondId, firstId), (leader.Long(), leader.Long()));

            await first.SayAsync("PartyExcludeRequest", WorldChannel, new WireWriter().Long(party).Long(firstId).ToArray());
            Assert.Equal(party, (await first.WaitForAsync("PartyMembersLeft")).Long());
            Assert.Equal(party, (await second.WaitForAsync("PartyMembersLeft")).Long());
        }
    }

    [Fact]
    public async Task Friends_are_kept_and_heard_of()
    {
        (FakeClient first, _) = await EnterAsync("one", 3, "Belnador");
        using (first)
        {
            (FakeClient second, _) = await EnterAsync("other", 5, "Selmaris");
            await first.SayAsync("AddFriendRequest", WorldChannel, Name("Selmaris").ToArray());
            WireReader added = await first.WaitForAsync("FriendAdded");
            added.Raw(added.Byte());
            added.Raw(added.Byte());
            Assert.Equal(5, added.Long());
            second.Dispose();
            await first.WaitForAsync("FriendOffline");
            (FakeClient again, _) = await EnterAsync("other", 5, "Toralin");
            using (again)
                await first.WaitForAsync("FriendOnline");
            Assert.Single(_store.Storage.Contacts.Of(3));
            await first.SayAsync("RemoveFriendRequest", WorldChannel, new WireWriter().Long(5).ToArray());
            Assert.Equal(5, (await first.WaitForAsync("FriendRemoved")).Long());
            Assert.Empty(_store.Storage.Contacts.Of(3));
        }
    }

    [Fact]
    public async Task One_throws_dice_turns_round_and_ignores_somebody()
    {
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        using (first)
        using (second)
        {
            await second.SayAsync("DiceRequest", WorldChannel, new WireWriter().Byte(2).Short(6).ToArray());
            WireReader thrown = await first.WaitForAsync("DiceThrown");
            Assert.Equal((2, 6), (thrown.Byte(), thrown.Short()));
            Assert.All(new[] { thrown.Short(), thrown.Short() }, points => Assert.InRange(points, 1, 6));
            Assert.Equal("Selmaris", thrown.ShortText());
            await second.SayAsync("TurnRequest", WorldChannel, [5]);
            WireReader turned = await first.WaitForAsync("ActorTurns");
            Assert.Equal((secondId, 5), (turned.Long(), turned.Byte()));

            await first.SayAsync("PlayedTimeRequest", WorldChannel, []);
            Assert.InRange((await first.WaitForAsync("PlayedTime")).Long(), 0, 60_000);
            await first.SayAsync("AddIgnoredRequest", WorldChannel, new WireWriter().ShortText("Selmaris").ToArray());
            Assert.Equal((5L, "Selmaris"), (await first.WaitForAsync("IgnoredAdded")) is var ignored ? (ignored.Long(), ignored.ShortText()) : default);
            await first.SayAsync("ContactNoteRequest", WorldChannel, new WireWriter().ShortText("Selmaris").ShortText("shouts").ToArray());
            await first.SayAsync("WhoIsRequest", WorldChannel, new WireWriter().ShortText("Nobody").ToArray());
            await first.WaitForAsync("WhoIsResult");
            Assert.True(_store.Storage.Contacts.Of(3).Single() is { Ignored: true, Note: "shouts" });
            async Task WhisperAsync(string text)
            {
                await second.SayAsync("PrivateChatRequest", WorldChannel, new WireWriter().ShortText("Belnador").Text(text).ToArray());
                await second.WaitForAsync("PrivateChat");
            }

            await WhisperAsync("unheard");
            await first.SayAsync("RemoveIgnoredRequest", WorldChannel, new WireWriter().Long(5).ToArray());
            await first.WaitForAsync("IgnoredRemoved");
            await WhisperAsync("heard again");
            Assert.EndsWith("heard again", System.Text.Encoding.UTF8.GetString((await first.WaitForAsync("PrivateChat")).Rest()));
            Assert.Empty(_store.Storage.Contacts.Of(3));
        }

        for (int wait = 0; wait < 100 && _store.Storage.Characters.Played(firstId) == TimeSpan.Zero; wait++)
            await Task.Delay(20);
        Assert.True(_store.Storage.Characters.Played(firstId) > TimeSpan.Zero);
    }

    [Fact]
    public async Task What_two_agree_on_changes_hands()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync(FakeAccounts.Staff, FakeAccounts.Staff.Length, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        _store.Storage.Items.Pay(5, 100);
        using (first)
        using (second)
        {
            await first.SayAsync("VicinityChatRequest", WorldChannel, new WireWriter().Text($".item {Straw} 10").ToArray());
            await first.WaitForAsync("InventoryChanges");
            long straw = _store.Storage.Items.Of(firstId).Single(item => item.Kind == Straw).Uid;

            await first.SayAsync("ExchangeRequest", WorldChannel, new WireWriter().Long(secondId).ToArray());
            long id = (await first.WaitForAsync("ExchangeAnswer")).Long();
            WireReader asked = await second.WaitForAsync("ExchangeInvitation");
            Assert.Equal((id, firstId), (asked.Long(), asked.Long()));
            await second.SayAsync("ExchangeAnswerRequest", WorldChannel, new WireWriter().Long(id).Byte(0).ToArray());
            WireReader answer = await first.WaitForAsync("ExchangeAnswer");
            Assert.Equal((id, ExchangeAnswer.Accepted), (answer.Long(), answer.Byte()));

            await first.SayAsync("ExchangeItemAddRequest", WorldChannel, new WireWriter().Long(straw).Long(id).Short(4).ToArray());
            WireReader put = await second.WaitForAsync("ExchangeItemAdded");
            Assert.Equal((id, firstId, (byte)0, (short)4, straw, Straw), (put.Long(), put.Long(), put.Byte(), put.Short(), put.Long(), put.Int()));
            await first.SayAsync("ExchangeReadyRequest", WorldChannel, new WireWriter().Long(id).ToArray());
            await second.WaitForAsync("ExchangeReady");
            await second.SayAsync("ExchangeKamasRequest", WorldChannel, new WireWriter().Long(id).Long(5_000).ToArray());
            var reset = await second.WaitForAsync("ExchangeReady");
            Assert.Equal((id, firstId, false), (reset.Long(), reset.Long(), reset.Bool()));
            WireReader kamas = await first.WaitForAsync("ExchangeKamas");
            kamas.Raw(17);
            Assert.Equal(100, kamas.Long());
            // A delayed message from an earlier trade cannot change this offer.
            await second.SayAsync("ExchangeKamasRequest", WorldChannel, new WireWriter().Long(id - 1).Long(0).ToArray());

            await first.SayAsync("ExchangeReadyRequest", WorldChannel, new WireWriter().Long(id).ToArray());
            await second.WaitForAsync("ExchangeReady");
            await second.SayAsync("ExchangeReadyRequest", WorldChannel, new WireWriter().Long(id).ToArray());
            WireReader end = await second.WaitForAsync("ExchangeEnd");
            Assert.Equal((id, ExchangeEnd.Done), (end.Long(), end.Byte()));
            await second.WaitForAsync("PurseChanged");
            await first.WaitForAsync("PurseChanged");
            Assert.Equal((6, 4), (_store.Storage.Items.Of(firstId).Single(item => item.Kind == Straw).Quantity, _store.Storage.Items.Of(secondId).Single(item => item.Kind == Straw).Quantity));
            Assert.Equal((100L, 0L), (_store.Storage.Items.Kamas(FakeAccounts.Staff.Length), _store.Storage.Items.Kamas(5)));
        }
    }

    private static byte[] Duel(long target) => new WireWriter().Long(target).Int(8).Int(53).Short(0).Bool(false).Byte(1).ToArray();

    private static byte[] Beside(long fighter) => new WireWriter().Long(fighter).Bool(false).ToArray();

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task A_question_from_an_earlier_fight_cannot_start_or_join_the_next_one(bool join, bool outgoing)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, long thirdId) = await EnterAsync("someone", 7, "Toralin");
        using (first)
        using (second)
        using (third)
        {
            var (sender, recipient, from, to) = outgoing ? (first, third, firstId, thirdId) : (third, first, thirdId, firstId);
            async Task StartAsync()
            {
                await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
                await second.WaitForAsync("DuelInvitation");
                await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
                await first.WaitForAsync("FightCreationEnd");
                await second.WaitForAsync("FightCreationEnd");
                await third.WaitForAsync("OutsideFight");
                await first.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                await third.WaitForAsync("FightLock");
            }

            async Task AskAsync()
            {
                if (join)
                {
                    await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(firstId));
                    Assert.Equal(thirdId, (await first.WaitForAsync("FightJoinQuestion")).Long());
                }
                else
                {
                    await sender.SayAsync("DuelRequest", WorldChannel, Duel(to));
                    Assert.Equal(from, (await recipient.WaitForAsync("DuelInvitation")).Long());
                }
            }

            async Task AcceptAsync()
            {
                var answer = new WireWriter().Long(from).Bool(true);
                if (!join)
                    answer.Bool(false);
                await recipient.SayAsync(join ? "FightJoinAnswer" : "FightRequestAnswer", WorldChannel, answer.ToArray());
                await recipient.SayAsync("PlayedTimeRequest", WorldChannel, []);
                await recipient.WaitForAsync("PlayedTime");
            }

            if (!join)
                await AskAsync();
            await StartAsync();
            if (join)
                await AskAsync();
            await second.SayAsync("FightGiveUpRequest", WorldChannel, []);
            await second.WaitForAsync("FightReport");
            await first.WaitForAsync("FightReport");
            if (join)
                await StartAsync();
            var guest = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == thirdId);
            await AcceptAsync();
            Assert.False(_server.Parts.Fights.IsFighting(guest));
            await AskAsync();
            await AcceptAsync();
            Assert.True(_server.Parts.Fights.IsFighting(guest));
        }
    }

    [Fact]
    public async Task Whoever_asks_somebody_else_for_a_duel_takes_back_the_first_one()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, long thirdId) = await EnterAsync("someone", 7, "Toralin");
        using (first)
        using (second)
        using (third)
        {
            static byte[] Yes(long to) => new WireWriter().Long(to).Bool(true).Bool(false).ToArray();
            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            await second.WaitForAsync("DuelInvitation");
            await first.SayAsync("DuelRequest", WorldChannel, Duel(thirdId));
            await third.WaitForAsync("DuelInvitation");
            Assert.Equal(DuelAnswer.AskedAgain, (await first.WaitForAsync("DuelAnswer")).Byte());
            Assert.Equal(DuelAnswer.Withdrawn, (await second.WaitForAsync("DuelAnswer")).Byte());
            await second.SayAsync("FightRequestAnswer", WorldChannel, Yes(firstId));
            Assert.Equal(DuelAnswer.NoneNow, (await second.WaitForAsync("DuelAnswer")).Byte());
            await third.SayAsync("FightRequestAnswer", WorldChannel, Yes(firstId));
            await first.WaitForAsync("FightCreationEnd");

            // To whom asks for somebody that is fighting the client has no more to say than that it is not to be found.
            await second.SayAsync("DuelRequest", WorldChannel, Duel(thirdId));
            Assert.Equal(DuelAnswer.NotFound, (await second.WaitForAsync("DuelAnswer")).Byte());
        }
    }

    /// <summary>What the options of the client promise: fights that lock themselves, but for the group.</summary>
    [Fact]
    public async Task A_duel_locks_the_side_of_whoever_has_that_option()
    {
        if (MapTests.Client is null)
            return;
        const byte byItself = 2;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, long thirdId) = await EnterAsync("someone", 7, "Toralin");
        using (first)
        using (second)
        using (third)
        {
            await first.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(secondId).Int(8).Int(53).Short(0).Bool(true).Byte(1).ToArray());
            await second.WaitForAsync("DuelInvitation");
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(true).ToArray());
            await first.WaitForAsync("FightCreationEnd");
            await second.WaitForAsync("FightCreationEnd");
            foreach (var (who, side) in new[] { (firstId, (byte)0), (secondId, (byte)1) })
            {
                WireReader locked = await third.WaitForAsync("FightLock");
                locked.Int();
                Assert.Equal((byItself, who, side), (locked.Byte(), locked.Long(), locked.Byte()));
            }

            await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(firstId));
            Assert.Equal(thirdId, (await first.WaitForAsync("FightJoinQuestion")).Long());
        }
    }

    [Fact]
    public async Task Those_around_a_fight_are_told_of_each_turn_of_the_table()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, _) = await EnterAsync("someone", 7, "Toralin");
        using (first)
        using (second)
        using (third)
        {
            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            await second.WaitForAsync("DuelInvitation");
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
            int fight = (await third.WaitForAsync("OutsideFight")).Int();
            foreach (FakeClient each in new[] { first, second })
            {
                await each.WaitForAsync("FightCreationEnd");
                await each.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            }

            Assert.Equal(fight, (await third.WaitForAsync("FightRound")).Int());
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_spectator_becoming_a_fighter_can_leave_on_the_first_request(bool joinWatched)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, long thirdId) = await EnterAsync("someone", 7, "Toralin");
        (FakeClient fourth, long fourthId) = await EnterAsync("whoever8", 8, "Ondiram");
        using (first)
        using (second)
        using (third)
        using (fourth)
        {
            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            await second.WaitForAsync("DuelInvitation");
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
            int seen = (await third.WaitForAsync("OutsideFight")).Int();
            await third.SayAsync("FightWatchRequest", WorldChannel, new WireWriter().Int(seen).ToArray());
            await third.WaitForAsync("FightWatched");
            var client = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == thirdId);
            Assert.True(_server.Parts.Fights.IsWatching(client));
            if (joinWatched)
            {
                await second.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                await third.WaitForAsync("FightLock");
                await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(secondId));
                Assert.Equal(thirdId, (await second.WaitForAsync("FightJoinQuestion")).Long());
                await second.SayAsync("FightJoinAnswer", WorldChannel, new WireWriter().Long(thirdId).Bool(false).ToArray());
                Assert.Equal(FightJoinError.Locked, (await third.WaitForAsync("FightJoinError")).Int());
                Assert.True(_server.Parts.Fights.IsWatching(client));
                Assert.False(_server.Parts.Fights.IsFighting(client));
                await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(firstId));
            }
            else
            {
                await third.SayAsync("DuelRequest", WorldChannel, Duel(fourthId));
                await fourth.WaitForAsync("DuelInvitation");
                await fourth.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(thirdId).Bool(true).Bool(false).ToArray());
            }
            int joined = (await third.WaitForAsync("FightCreation")).Int();
            Assert.Equal(joinWatched, seen == joined);
            Assert.True(_server.Parts.Fights.IsFighting(client));
            Assert.False(_server.Parts.Fights.IsWatching(client));
            await third.SayAsync("LeaveFightRequest", WorldChannel, new WireWriter().Int(joined).ToArray());
            await third.WaitForAsync("FightReport");
            await third.SayAsync("PlayedTimeRequest", WorldChannel, []);
            await third.WaitForAsync("PlayedTime");
            Assert.False(_server.Parts.Fights.IsFighting(client));
        }
    }

    [Fact]
    public async Task A_duel_can_be_joined_locked_and_left()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId) = await EnterAsync("one", 3, "Belnador");
        (FakeClient second, long secondId) = await EnterAsync("other", 5, "Selmaris");
        (FakeClient third, long thirdId) = await EnterAsync("someone", 7, "Toralin");
        (FakeClient fourth, long fourthId) = await EnterAsync("whoever8", 8, "Ondiram");
        using (first)
        using (second)
        using (third)
        using (fourth)
        {
            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            Assert.Equal(firstId, (await second.WaitForAsync("DuelInvitation")).Long());
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(false).Bool(false).ToArray());
            Assert.Equal(DuelAnswer.Refused, (await first.WaitForAsync("DuelAnswer")).Byte());

            // Who asked has gone far away meanwhile: nobody is taken there.
            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            await second.WaitForAsync("DuelInvitation");
            WakfuConnection asker = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == firstId);
            Place before = asker.Character!.Place;
            asker.Character = asker.Character with { Place = before with { X = before.X + 40 } };
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
            Assert.Equal(DuelAnswer.NotAvailable, (await second.WaitForAsync("DuelAnswer")).Byte());
            Assert.Equal(DuelAnswer.NotFound, (await first.WaitForAsync("DuelAnswer")).Byte());
            asker.Character = asker.Character with { Place = before };

            await first.SayAsync("DuelRequest", WorldChannel, Duel(secondId));
            await second.WaitForAsync("DuelInvitation");
            await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
            await first.WaitForAsync("FightCreationEnd");
            await second.WaitForAsync("FightCreationEnd");
            WireReader seen = await third.WaitForAsync("OutsideFight");
            int fight = seen.Int();
            Assert.Equal((byte)FightKind.Duel, seen.Byte());

            // somebody watches all of it for a while, and is one of those around again
            await fourth.WaitForAsync("OutsideFight");
            await fourth.SayAsync("FightWatchRequest", WorldChannel, new WireWriter().Int(fight).ToArray());
            WireReader watched = await fourth.WaitForAsync("FightWatched");
            Assert.Equal((fight, (byte)FightKind.Duel), (watched.Int(), watched.Byte()));
            await first.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            WireReader ready = await fourth.WaitForAsync("FighterReady");
            Assert.Equal((fight, firstId), (ready.Int(), ready.Long()));
            await fourth.SayAsync("LeaveFightRequest", WorldChannel, new WireWriter().Int(fight).ToArray());

            // one more beside the first, whom all are told of
            await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(firstId));
            await third.WaitForAsync("FightCreation");
            foreach (FakeClient other in new[] { first, second, fourth })
            {
                WireReader joined = await other.WaitForAsync("FightJoin");
                Assert.Equal((fight, thirdId, (byte)0, (byte)0), (joined.Int(), joined.Long(), joined.Byte(), joined.Byte()));
            }

            // the other side is locked: who wants in asks for it
            await second.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
            WireReader locked = await fourth.WaitForAsync("FightLock");
            Assert.Equal((fight, true, secondId, (byte)1), (locked.Int(), locked.Bool(), locked.Long(), locked.Byte()));
            await fourth.SayAsync("FightWithActorRequest", WorldChannel, Beside(secondId));
            Assert.Equal(fourthId, (await second.WaitForAsync("FightJoinQuestion")).Long());
            await second.SayAsync("FightJoinAnswer", WorldChannel, new WireWriter().Long(fourthId).Bool(true).ToArray());
            await fourth.WaitForAsync("FightCreation");

            // it goes on without who leaves it, and ends with the last of a side
            await third.SayAsync("LeaveFightRequest", WorldChannel, new WireWriter().Int(fight).ToArray());
            await third.WaitForAsync("FightReport");
            WireReader fled = await second.WaitForAsync("FighterFled");
            fled.Raw(12);
            Assert.Equal(thirdId, fled.Long());
            // A second entry for the same fighter would duplicate its slot in the roster.
            await third.SayAsync("FightWithActorRequest", WorldChannel, Beside(firstId));
            Assert.Equal(FightJoinError.NoRoom, (await third.WaitForAsync("FightJoinError")).Int());
            await first.SayAsync("FightGiveUpRequest", WorldChannel, []);
            foreach (FakeClient other in new[] { first, second, fourth })
                await other.WaitForAsync("FightReport");
            Assert.Equal(0, _store.Of(3).Single().Experience);
        }
    }
}
