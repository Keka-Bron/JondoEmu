using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What becomes of a fight when the link of a player is cut, and the bonuses for playing fast.</summary>
public sealed class FightReturnTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private readonly HandClock _clock = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, _clock);
        if (MapTests.Client is { } folder)
            _server.UseClient(folder);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private long Add(long account, string name) =>
        _store.Add(new WakfuCharacter(0, account, name, 8, [1, 2], new Place(527, 8, 53, 0)) { IsNew = false })!.Id;

    private async Task<FakeClient> PlayAsync(string login, long id, string name)
    {
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, login);
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText(name).ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
        return client;
    }

    private static async Task SettleAsync(FakeClient client)
    {
        await client.SayAsync("PlayedTimeRequest", WorldChannel, []);
        await client.WaitForAsync("PlayedTime");
    }

    /// <summary>Two players in a duel, optionally waiting in placement.</summary>
    private async Task<(FakeClient First, long FirstId, FakeClient Second, long SecondId)> DuelAsync(bool ready = true)
    {
        (long firstId, long secondId) = (Add(3, "Belnador"), Add(5, "Selmaris"));
        FakeClient first = await PlayAsync("one", firstId, "Belnador");
        await SettleAsync(first);
        FakeClient second = await PlayAsync("other", secondId, "Selmaris");
        await SettleAsync(second);
        await first.SayAsync("DuelRequest", WorldChannel, new WireWriter().Long(secondId).Int(8).Int(53).Short(0).Bool(false).Byte(1).ToArray());
        await second.WaitForAsync("DuelInvitation");
        await second.SayAsync("FightRequestAnswer", WorldChannel, new WireWriter().Long(firstId).Bool(true).Bool(false).ToArray());
        foreach (FakeClient each in new[] { first, second })
        {
            await each.WaitForAsync("FightCreationEnd");
            if (ready)
                await each.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        }

        return (first, firstId, second, secondId);
    }

    [Fact]
    public async Task Placement_build_edits_wait_until_the_world_has_loaded()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long id, FakeClient second, _) = await DuelAsync(ready: false);
        using (second)
        {
            first.Dispose();
            await second.WaitForAsync("FighterReady");
            (FakeClient again, _) = await FakeClient.ArriveAsync(_server.Port, "one");
            using (again)
            {
                await again.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
                await again.WaitForAsync("EnterWorld");
                var sheet = new ProtoWriter().Number(1, 0).Text(2, "New").Number(3, BuildSheet.OwnLevel);
                var save = new WireWriter().Long(id).Block(sheet.ToArray()).Block([]).Block([]).Block([]).ToArray();
                var deck = new WireWriter().Int(0).Long(id).Int(0).Int(0).ToArray();
                async Task CheckAsync(BuildSaved expected, string message)
                {
                    await again.SayAsync("BuildSaveRequest", WorldChannel, save);
                    var reply = await again.WaitForAsync("BuildNow");
                    Assert.Equal((id, 0, expected), (reply.Long(), reply.Int(), (BuildSaved)reply.Byte()));
                    await again.SayAsync("DeckSpellRequest", WorldChannel, deck);
                    await again.WaitForAsync(message);
                }

                await CheckAsync(BuildSaved.InFight, "DeckRefused");
                await again.SayAsync("FightHelpRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                await again.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                await again.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
                await again.WaitForAsync("FightCreationEnd");
                await CheckAsync(BuildSaved.Ok, "DeckNow");
                await again.SayAsync("FightHelpRequest", WorldChannel, new WireWriter().Bool(false).ToArray());
                await again.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(false).ToArray());
                await again.SayAsync("FightLockRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
                var call = await second.WaitForAsync("FightHelpCall");
                int fight = call.Int();
                Assert.Equal((id, false), (call.Long(), call.Bool()));
                var locked = await second.WaitForAsync("FightLock");
                Assert.Equal((fight, true, id), (locked.Int(), locked.Bool(), locked.Long()));
            }
        }
    }

    private static async Task<long> TurnAsync(FakeClient client, TimeSpan? duration = null)
    {
        WireReader turn = await client.WaitForAsync("FighterTurnStart");
        turn.Int();
        turn.Long();
        long who = turn.Long();
        if (duration is { } expected)
            Assert.Equal((long)expected.TotalMilliseconds, turn.Long());
        return who;
    }

    private static async Task<(long Who, int Points)> TurnEndAsync(FakeClient client)
    {
        WireReader end = await client.WaitForAsync("FighterTurnEnd");
        end.Int();
        end.Long();
        return (end.Long(), end.Int());
    }

    /// <summary>The seconds of those who fight here: half of one for each of their ten points, and thirty more in the first round.</summary>
    private const int OneTurn = 30 + 5, FirstTurn = OneTurn + 30;

    [Theory]
    [InlineData(false, false, FirstTurn - 7)]
    [InlineData(true, false, FirstTurn - 1)]            // nobody is left to wait: the turn is a whole one
    [InlineData(true, true, FirstTurn)]
    [InlineData(false, false, 0)]
    public async Task The_return_clock_and_timeline_agree_on_time_left(bool dropActive, bool returnActive, int seconds)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            long turn = await TurnAsync(first);
            WakfuConnection Side(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var active = Side(turn);
            var other = Side(turn == firstId ? secondId : firstId);
            var fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(active));
            await fight.DropAsync(other);
            _clock.Advance(TimeSpan.FromSeconds(seconds == 0 ? FirstTurn + 1 : 6));
            if (dropActive)
                await fight.DropAsync(active);
            _clock.Advance(TimeSpan.FromSeconds(1));
            var returning = returnActive ? active : other;
            FakeClient reader = returning == Side(firstId) ? first : second;
            await fight.ReturnAsync(returning);
            byte[] creation = (await reader.WaitForAsync("FightCreation")).Rest();
            WireReader back = await reader.WaitForAsync("FightReturn");
            back.Int();
            Assert.Equal((byte)FightStage.Going, back.Byte());
            Assert.Equal(seconds, back.Int());
            long at = back.Long();
            back.Raw(back.Int());
            Assert.Equal(0, back.Byte());
            Assert.Equal(10, back.Int());                // room for what waits for a turn, or its client stops in the middle
            Assert.True(creation.AsSpan().IndexOf(new WireWriter().Byte(1).Long(at + seconds * 1000L).ToArray()) > 0);
        }
    }

    [Fact]
    public async Task Returning_to_a_duel_sends_the_current_armor_and_point_limits()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long id, FakeClient second, _) = await DuelAsync();
        using (first)
        using (second)
        {
            await TurnAsync(first);
            var side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
            await fight.DropAsync(side);
            var fighter = fight.FighterOf(side)!;
            fighter.Armor = 11;
            fighter.SetPoints(true, 9, true);
            fighter.SetPoints(true, 3, false);
            await fight.ReturnAsync(side);
            WireReader creation = await first.WaitForAsync("FightCreation");
            Assert.Equal(fight.Id, creation.Int());
            creation.Raw(1 + 3 * sizeof(long)); // kind, fight and border ids
            creation.Block();
            creation.Raw(creation.Short()); // timeline
            creation.Raw(2 * sizeof(long) + 1);
            Assert.Equal((2, id), (creation.Byte(), creation.Long()));
            creation.Raw(3); // member flags
            var sheet = new WireReader(creation.Raw(creation.Short()));
            sheet.Byte();
            Cell.Read(sheet);
            sheet.Raw(sizeof(long) + 2);
            Cell.Read(sheet);
            sheet.Long();
            Assert.Equal(fight.Id, sheet.Int());
            sheet.Raw(6); // status, slot and summon flags
            Dictionary<Characteristic, (int Now, int Most)> gauges = [];
            for (int left = sheet.Short(); left > 0; left--)
            {
                var stat = (Characteristic)sheet.Byte();
                int now = sheet.Int();
                sheet.Int();
                gauges.Add(stat, (now, sheet.Int()));
                sheet.Int();
            }
            Assert.Equal((3, 9), gauges[Characteristic.ActionPoints]);
            Assert.Equal((11, 11 + fighter.RoomForArmor), gauges[Characteristic.Armor]);
        }
    }

    /// <summary>
    /// The row of the class, the third one of the bar, is made of spells that its own effects lend at the start of the fight: without
    /// what is on each one, whoever comes back never gets it again. Neither does it see what lies on the ground.
    /// </summary>
    [Fact]
    public async Task Whoever_comes_back_is_told_what_is_on_everybody_and_on_the_ground()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, _, FakeClient second, long id) = await DuelAsync();
        using (first)
        using (second)
        {
            await TurnAsync(first);
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
            Fighter me = fight.FighterOf(side)!;
            FightSpell[] row = [.. me.Lasting.Select(each => each.Lends).OfType<FightSpell>()];
            Assert.True(row.Length >= 2);
            var book = new Jondo.Wakfu.Server.Data.SpellBook(MapTests.Client);
            FightSpell dial = new FightSpells(book, Jondo.Wakfu.Server.Data.Monster.All(MapTests.Client)).Of(book.Spell(5345)!, 200);
            Assert.Contains(fight.Arena.Nearest(me.Cell), cell => fight.Cast(me, dial, cell));
            Assert.NotEmpty(fight.Zones);

            await fight.DropAsync(side);
            await fight.ReturnAsync(side);
            WireReader creation = await second.WaitForAsync("FightCreation");
            creation.Raw(sizeof(int) + 1 + 3 * sizeof(long));
            creation.Block();
            creation.Raw(creation.Short());
            creation.Raw(2 * sizeof(long) + 1);
            List<(int Kind, byte[] Body)> on = [];
            for (int left = creation.Byte(); left > 0; left--)
            {
                long who = creation.Long();
                creation.Raw(3);
                creation.Raw(creation.Short());
                var effects = new WireReader(creation.Raw(creation.Short()));
                for (int each = effects.Short(); each > 0; each--)
                {
                    (int kind, byte[] body) = (effects.Int(), effects.Raw(effects.Short()));
                    Assert.Equal(0, effects.Int());
                    if (who == id)
                        on.Add((kind, body));
                }

                Assert.Equal(0, effects.Left);
            }

            Assert.Equal(row.Length, on.Count(each => each.Kind == Jondo.Wakfu.Server.Data.EffectAction.LendSpell));
            Assert.Equal(me.Lasting.Count(each => each.Shown), on.Count);
            creation.Raw(3);
            Assert.Equal(fight.Zones.Count, creation.Int());
            foreach (Zone zone in fight.Zones)
            {
                var thing = new WireReader(creation.Block());
                Assert.Equal((zone.Row.Id, zone.Uid, zone.Cell, id), (thing.Long(), thing.Long(), Cell.Read(thing), thing.Long()));
                Assert.Equal((zone.Level, zone.Facing, 255, 0L), (thing.Int(), thing.Int(), thing.Byte(), thing.Long()));
                Assert.Equal(("HOUR", 2), (zone.Row.Kind, thing.Left)); // its client loses it when it is any shorter
            }

            Assert.Equal(0, creation.Left);
        }
    }

    /// <summary>Without all of it the client takes it for a monster of the server's, and refuses its turn because it has sorted everybody again.</summary>
    [Fact]
    public async Task Whoever_comes_back_still_plays_the_one_it_has_called_and_in_its_turn()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, _, FakeClient second, long id) = await DuelAsync();
        using (first)
        using (second)
        {
            await TurnAsync(first);
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
            Fighter me = fight.FighterOf(side)!;
            var book = new Jondo.Wakfu.Server.Data.SpellBook(MapTests.Client);
            FightSpell mask = new FightSpells(book, Jondo.Wakfu.Server.Data.Monster.All(MapTests.Client)).Of(book.Spell(8559)!, 200);
            new SpellRun(fight, mask).Go(me, fight.Arena.Nearest(me.Cell).First(fight.IsFree));
            Fighter spirit = Assert.Single(fight.Fighters, each => each.Summoner == me);
            Assert.Same(me, Fight.PlayerOf(spirit) is { } by ? me.Who.Client == by ? me : null : null);

            FighterSheet sheet = spirit.Sheet(fight.Id, 1);
            Assert.False(sheet.ActsAlone);
            Assert.Equal((spirit.Id, me.Who.Name), (sheet.Called!.Id, sheet.Called.Name));
            Assert.NotNull(sheet.Called.Copy);           // it is made as a double again, with its own spells

            await fight.DropAsync(side);
            await fight.ReturnAsync(side);
            WireReader now = await second.WaitForAsync("FightTimelineNow");
            Assert.Equal(fight.Id, now.Int());
            byte[] order = now.Raw(now.Left);
            byte[] together = new WireWriter().Long(me.Id).Long(spirit.Id).ToArray();
            Assert.True(order.AsSpan().IndexOf(together) >= 0, "its turn comes right after the one of who has called it");

            WireReader back = await second.WaitForAsync("FightReturn");
            back.Raw(sizeof(int) + 1 + sizeof(int) + sizeof(long));
            back.Block();
            Assert.Equal(0, back.Byte());
            back.Block();
            var played = new WireReader(back.Block());
            Assert.Equal((1, spirit.Id), (played.Short(), played.Long()));
            var how = new WireReader(played.Block());
            Assert.Equal((FightMember.InPlay, me.Team, me.Team, true), (how.Byte(), how.Byte(), how.Byte(), how.Bool()));
            Assert.Equal((me.Id, false, me.Id), (how.Long(), how.Bool(), how.Long()));
            Assert.Equal((0, 0), (how.Left, played.Left));
        }
    }

    [Fact]
    public async Task A_player_whose_link_is_cut_comes_back_to_its_fight()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (second)
        {
            long turn = await TurnAsync(second);
            second.Heard.Clear();
            first.Dispose();
            await _clock.UntilAsync(Task.Run(async () =>
            {
                while (turn != secondId)                 // the turn of who is not there goes by
                    turn = await TurnAsync(second);
            }).ContinueWith(_ => 0), Fight.AbsentTurn);

            using FakeClient again = await PlayAsync("one", firstId, "Belnador");
            WireReader fight = await again.WaitForAsync("FightCreation");
            int id = fight.Int();
            await again.WaitForAsync("FightCreationEnd");
            WireReader back = await again.WaitForAsync("FightReturn");
            Assert.Equal((id, (byte)FightStage.Going), (back.Int(), back.Byte()));
            Assert.InRange(back.Int(), 0, FirstTurn);
            back.Long();
            var speed = new WireReader(back.Raw(back.Int()));
            Assert.Equal(SpeedGauge.Full, speed.Int());
            Assert.Equal(0, back.Byte());                // nobody carries anybody
            Assert.True(back.Raw(back.Int()).Length > 0);

            // it plays again as if nothing had happened
            await second.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await second.SayShownAsync();
            Assert.Equal(firstId, await TurnAsync(again));
            await again.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            Assert.Equal((firstId, 2), await TurnEndAsync(again) is var end && end.Who == secondId ? await TurnEndAsync(again) : end);

            // For the other it has been there all along: a client that is told otherwise takes the fighter off its ground.
            while (await TurnAsync(second) != secondId) { }
            Assert.False(second.HasHeard("ActorDespawn", firstId) || second.HasHeard("ActorSpawn", firstId));
        }
    }

    /// <summary>
    /// Its client keeps drawing the room of the fight, and no other, until it sees the end of one: whoever went to choose a character in
    /// the middle of a fight came back shut in a house whose door it was not shown.
    /// </summary>
    [Fact]
    public async Task Whoever_goes_to_choose_a_character_comes_back_to_its_fight_by_the_same_link()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            await TurnAsync(second);
            await SettleAsync(second);
            second.Heard.Clear();
            await first.SayAsync("LeaveWorldRequest", WorldChannel, []);
            await first.WaitForAsync("CharacterList");
            Assert.Empty(_server.Parts.Population.Everybody().Where(client => client.Character?.Id == firstId));
            await first.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(firstId).LongText("Belnador").ToArray());
            await first.WaitForAsync("EnterWorld");
            await first.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await first.WaitForAsync("FightCreationEnd");
            Assert.Equal((byte)FightStage.Going, (await first.WaitForAsync("FightReturn")).Raw(5)[4]);
            Assert.True(_server.Parts.Fights.IsFighting(_server.Parts.Population.Everybody().Single(client => client.Character?.Id == firstId)));
            await SettleAsync(second);
            Assert.False(second.HasHeard("ActorDespawn", firstId) || second.HasHeard("ActorSpawn", firstId));

            // It is of this link again for good: the time its place was kept goes by with it there.
            await _clock.UntilAsync(Task.Delay(400).ContinueWith(_ => 0), FightHandler.Keeping + TimeSpan.FromSeconds(1));
            Assert.All(_server.Parts.Population.Everybody(), client => Assert.True(_server.Parts.Fights.IsFighting(client)));
        }
    }

    /// <summary>With another character there is no fight to come back to: its client is shown the end of one, so that it draws every room again.</summary>
    [Fact]
    public async Task Another_character_after_leaving_a_fight_is_shown_the_end_of_one()
    {
        if (MapTests.Client is null)
            return;
        long other = Add(3, "Tilvena");
        (FakeClient first, _, FakeClient second, _) = await DuelAsync();
        using (first)
        using (second)
        {
            await first.SayAsync("LeaveWorldRequest", WorldChannel, []);
            await first.WaitForAsync("CharacterList");
            await first.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(other).LongText("Tilvena").ToArray());
            await first.WaitForAsync("EnterWorld");
            await first.SayAsync("PlayerLanguage", WorldChannel, "en"u8.ToArray());
            await first.WaitForAsync("FightWatched");
            await first.WaitForAsync("FightEnd");
            Assert.False(_server.Parts.Fights.IsFighting(_server.Parts.Population.Everybody().Single(client => client.Character?.Id == other)));
        }
    }

    [Fact]
    public async Task A_player_who_does_not_come_back_is_beaten_in_the_end()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, _, FakeClient second, long secondId) = await DuelAsync();
        using (second)
        {
            await TurnAsync(second);
            first.Dispose();
            Task<WireReader> over = Task.Run(async () =>
            {
                while (true)
                {
                    Frame? heard = await Frames.ReadFromServerAsync(second.Stream, default);
                    if (heard is { } frame && frame.Opcode == Jondo.Wakfu.Protocol.ProtocolProfile.For("1.94.3").ToClient["FightEnd"])
                        return new WireReader(frame.Body);
                }
            });
            WireReader end = await _clock.UntilAsync(over, TimeSpan.FromSeconds(20));
            end.Int();
            end.Long();
            if (end.Bool())
                Assert.Equal(secondId, end.Short() == 1 ? end.Long() : 0);
            Assert.True(_clock.GetElapsedTime(0) >= FightHandler.Keeping);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_skipped_turn_needs_no_player_input_and_earns_no_speed_points(bool reconnect)
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            long active = await TurnAsync(first);
            FakeClient player = active == firstId ? first : second;
            long next = active == firstId ? secondId : firstId;
            WakfuConnection side = _server.Parts.Population.Everybody().Single(each => each.Character?.Id == next);
            Fight fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(side));
            Fighter skipped = Assert.IsType<Fighter>(fight.FighterOf(side));
            Challenger normal = skipped.Who;
            skipped.Who = normal with { Properties = [.. normal.Properties, FightProperty.SkipsTurn] };
            await player.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await second.WaitForAsync("FighterTurnEnd");
            Assert.Equal(next, await TurnAsync(first, Fight.AbsentTurn));
            if (reconnect)
            {
                await fight.DropAsync(side);
                await fight.ReturnAsync(side);
            }
            await fight.PassAsync(side);
            Assert.Same(skipped, fight.Current);
            _clock.Advance(Fight.AbsentTurn);
            Assert.Equal((next, 0), await TurnEndAsync(first));
            await second.WaitForAsync("FighterTurnEnd");
            Assert.Equal(active, await TurnAsync(first));
            skipped.Who = normal;
            await player.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await second.WaitForAsync("FighterTurnEnd");
            Assert.Equal(next, await TurnAsync(first, TimeSpan.FromSeconds(OneTurn)));
            await fight.PassAsync(side);
            Assert.Equal((next, 2), await TurnEndAsync(first));
        }
    }

    private const int InTurn = 1, Between = 2;

    private static async Task<(int State, int Current)> TimelineAsync(FakeClient reader)
    {
        await reader.SayAsync("FightRecoveryRequest", WorldChannel, []);
        WireReader now = await reader.WaitForAsync("FightTimelineNow");
        now.Int();
        now.Short();
        var turns = new WireReader(SerialParts.Unpack(now.Rest())[0]);
        turns.Short();
        (_, _, int state) = (turns.Short(), turns.Int(), turns.Byte());
        turns.Long();
        foreach (int _ in Enumerable.Range(0, 2))
            turns.Raw(8 * turns.Byte());
        turns.Raw(10 * turns.Byte());
        return (state, (sbyte)turns.Byte());
    }

    [Fact]
    public async Task Returning_between_turns_does_not_restart_the_finished_turn()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            long turn = await TurnAsync(first);
            Assert.Equal(turn, await TurnAsync(second));
            var (played, waiting, next) = turn == firstId ? (first, second, secondId) : (second, first, firstId);
            WakfuConnection Side(long id) => _server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);
            var active = Side(turn);
            var other = Side(next);
            var fight = Assert.IsType<Fight>(_server.Parts.Fights.Of(active));

            async Task<int> ReturnTimeAsync(WakfuConnection side, FakeClient reader)
            {
                await fight.ReturnAsync(side);
                await reader.WaitForAsync("FightCreationEnd");
                var back = await reader.WaitForAsync("FightReturn");
                back.Int();
                Assert.Equal((byte)FightStage.Going, back.Byte());
                return back.Int();
            }

            await played.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await played.WaitForAsync("FighterTurnEnd");
            // Only the player who just acted has acknowledged the end of the turn.
            await fight.DropAsync(active);
            Assert.Equal(0, await ReturnTimeAsync(active, played));
            Assert.Equal((Between, -1), await TimelineAsync(played));

            // Losing the last outstanding acknowledgement releases the next turn immediately.
            await fight.DropAsync(other);
            Assert.Equal(next, await TurnAsync(played, Fight.AbsentTurn));
            Assert.Equal(FirstTurn, await ReturnTimeAsync(other, waiting));
            _clock.Advance(Fight.AbsentTurn + TimeSpan.FromSeconds(1));
            Assert.Equal((InTurn, 1), await TimelineAsync(waiting));
            await waiting.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            Assert.Equal(next, (await TurnEndAsync(played)).Who);
        }
    }

    [Fact]
    public async Task A_turn_begins_once_everybody_has_seen_the_end_of_the_last()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            long turn = await TurnAsync(first);
            WakfuConnection side = _server.Parts.Population.Everybody().First(each => each.Character?.Id == turn);
            FightSpell fist = Assert.Single(_server.Parts.Fights.Of(side)!.FighterOf(side)!.Who.Weapons); // whoever has no weapon has its hands
            Assert.Equal((-1, 3, 1, 1), (fist.Uid, fist.Cost, fist.MaxRange, fist.Effects.Count));
            Assert.Equal((InTurn, 0), await TimelineAsync(first));
            await (turn == firstId ? first : second).SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await first.WaitForAsync("FighterTurnEnd");
            Assert.Equal((Between, -1), await TimelineAsync(first));
            await second.SayShownAsync();
            Assert.Equal(turn == firstId ? secondId : firstId, await TurnAsync(first));
            Assert.Equal((InTurn, 1), await TimelineAsync(first));
        }
    }

    [Fact]
    public async Task Who_plays_fast_chooses_a_bonus_once_its_gauge_is_full()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {

            for (int turns = 0; turns < 4; turns++)      // two each: three points are one bonus
            {
                await (await TurnAsync(first) == firstId ? first : second).SayAsync("FighterTurnEndRequest", WorldChannel, []);
                await first.WaitForAsync("FighterTurnEnd");
                await second.SayShownAsync();
            }

            FakeClient now = await TurnAsync(first) == firstId ? first : second;
            WireReader offer = await now.WaitForAsync("SpeedBonusOffer");
            offer.Int();
            long who = offer.Long();
            Assert.Equal(now == first ? firstId : secondId, who);
            WireReader seen = await (now == first ? second : first).WaitForAsync("SpeedBonusOffer"); // the others see it choose
            seen.Int();
            Assert.Equal(who, seen.Long());
            IReadOnlyList<int> bonuses = Jondo.Wakfu.Server.Data.SpeedBonus.ForAll(MapTests.Client);
            Assert.Equal(6, bonuses.Count);
            await now.SayAsync("SpeedBonusRequest", WorldChannel, new WireWriter().Long(who).Int(bonuses[0]).ToArray());
            WireReader taken = await now.WaitForAsync("SpeedBonusTaken");
            taken.Int();
            Assert.Equal((bonuses[0], who), (taken.Int(), taken.Long()));
            await now.WaitForAsync("EffectExecution");   // and it works at once

            // a cell is shown to one's own side
            await now.SayAsync("CellShowRequest", WorldChannel, new WireWriter().Int(8).Int(53).Short(0).ToArray());
            WireReader cell = await now.WaitForAsync("CellShown");
            cell.Int();
            Assert.Equal((8, 53), (cell.Int(), cell.Int()));

            // it cannot be taken twice
            await now.SayAsync("SpeedBonusRefusal", WorldChannel, new WireWriter().Long(who).ToArray());
            await now.SayAsync("FighterTurnEndRequest", WorldChannel, []);
            WireReader end = await now.WaitForAsync("FighterTurnEnd");
            end.Int();
            end.Long();
            Assert.Equal(who, end.Long());
        }
    }
}
