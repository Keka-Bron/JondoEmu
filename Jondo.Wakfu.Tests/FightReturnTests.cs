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

    /// <summary>Two players in a duel whose first turn has begun.</summary>
    private async Task<(FakeClient First, long FirstId, FakeClient Second, long SecondId)> DuelAsync()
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
            await each.SayAsync("FightReadyRequest", WorldChannel, new WireWriter().Bool(true).ToArray());
        }

        return (first, firstId, second, secondId);
    }

    private static async Task<long> TurnAsync(FakeClient client)
    {
        WireReader turn = await client.WaitForAsync("FighterTurnStart");
        turn.Int();
        turn.Long();
        return turn.Long();
    }

    private static async Task<(long Who, int Points)> TurnEndAsync(FakeClient client)
    {
        WireReader end = await client.WaitForAsync("FighterTurnEnd");
        end.Int();
        end.Long();
        return (end.Long(), end.Int());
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
            Assert.InRange(back.Int(), 0, 30);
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

    [Fact]
    public async Task A_turn_begins_once_everybody_has_seen_the_end_of_the_last()
    {
        if (MapTests.Client is null)
            return;
        (FakeClient first, long firstId, FakeClient second, long secondId) = await DuelAsync();
        using (first)
        using (second)
        {
            async Task<(int State, int Current)> StandAsync()
            {
                await first.SayAsync("FightRecoveryRequest", WorldChannel, []);
                WireReader now = await first.WaitForAsync("FightTimelineNow");
                now.Int();
                now.Short();
                var turns = new WireReader(SerialParts.Unpack(now.Rest())[0]);
                turns.Short();
                (_, _, int state) = (turns.Short(), turns.Int(), turns.Byte());
                turns.Long();
                foreach (int _ in Enumerable.Range(0, 2))
                    turns.Raw(8 * turns.Byte());
                turns.Raw(10 * turns.Byte());
                return (state, turns.Byte());
            }

            const int inTurn = 1, between = 2;
            long turn = await TurnAsync(first);
            WakfuConnection side = _server.Parts.Population.Everybody().First(each => each.Character?.Id == turn);
            FightSpell fist = Assert.Single(_server.Parts.Fights.Of(side)!.FighterOf(side)!.Who.Weapons); // whoever has no weapon has its hands
            Assert.Equal((-1, 3, 1, 1), (fist.Uid, fist.Cost, fist.MaxRange, fist.Effects.Count));
            Assert.Equal((inTurn, 0), await StandAsync());
            await (turn == firstId ? first : second).SayAsync("FighterTurnEndRequest", WorldChannel, []);
            await first.WaitForAsync("FighterTurnEnd");
            Assert.Equal((between, 0), await StandAsync());
            await second.SayShownAsync();
            Assert.Equal(turn == firstId ? secondId : firstId, await TurnAsync(first));
            Assert.Equal((inTurn, 1), await StandAsync());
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
