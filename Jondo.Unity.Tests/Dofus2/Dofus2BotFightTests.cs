using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// A simulated player of every class against something a third of its level, grown and dressed as one is, its turns
/// played by the same advice. No pauses: the test answers the fight at once. Without that client's files nothing is checked.
/// </summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2BotFightTests(ITestOutputHelper output)
{
    private const int MostRounds = 18;

    public static IEnumerable<object[]> Classes() => from breed in Enumerable.Range(1, 14) from level in new[] { 60, 178 } select new object[] { breed, level };

    [Theory]
    [MemberData(nameof(Classes))]
    public async Task It_beats_a_monster_a_third_of_its_level(int breed, int level)
    {
        if (!await Dofus2FrontendTests.StartAsync()) return;
        DatabaseManager.EnsureAuthDatabase();
        var kind = Enumerable.Range(1, 3000).Select(Dofus2Monsters.Kind).OfType<Dofus2MonsterKind>().Where(k => k.Look.BonesId > 0 && !k.Boss)
            .Select(k => (Kind: k, k.Grades[0].Level)).Where(k => k.Level <= level * 12 / 10 && k.Level >= level / 4)
            .MinBy(k => Math.Abs(k.Level - level / 3)).Kind;
        var failed = new List<string>();
        // Every element a bot of this class may live by.
        foreach (var element in Enumerable.Range(1, 60).Select(n => Dofus2BotKit.ElementOf(breed, n)).Distinct().OrderBy(e => e.Stat))
        {
            var (won, rounds, casts) = await FightAsync(breed, level, element, kind);
            string line = $"breed {breed} level {level} {element.Name} against {kind.Id}: {(won ? "won" : "not won")} in {rounds} rounds; " + casts;
            output.WriteLine(line);
            if (!won) failed.Add(line);
        }
        Assert.True(failed.Count == 0, string.Join('\n', failed));
    }

    private static async Task<(bool Won, int Rounds, string Casts)> FightAsync(int breed, int level, Dofus2BotKit.Element element, Dofus2MonsterKind kind)
    {
        long account = MsgsSeat.NewAccount().Id;
        string name = MsgsSeat.Letters();
        var start = Dofus2World.StartPosition;
        long character = Dofus2Roster.Create(account, char.ToUpperInvariant(name[0]) + name[1..], breed, 0, [-1, -1, -1, -1, -1], start);
        Assert.NotEqual(0, character);
        Dofus2Roster.SetLevel(character, level);
        Dofus2BotKit.Pack(character, breed, level, element, new Random(breed * 1000 + level));
        long map = Dofus2Interactives.Zaaps[0].Map;
        using var seat = await MsgsSeat.ComeAsync(map, character: character);
        var me = seat.Player;
        foreach (var message in Dofus2BotKit.Growth(me, element).ToList()) await seat.DoAsync(message);

        int cell = Dofus2Maps.Reachable(map, me.CellId).First(c => c != me.CellId && Dofus2BotPaths.MayStop(map, c));
        var group = new Dofus2MonsterGroup { Id = -987_653, MapId = map, CellId = cell, Monsters = [(kind, kind.Grades[0].Grade)] };
        var groups = Dofus2Monsters.On(map);
        lock (groups)
        {
            groups.Clear();
            groups.Add(group);
        }
        await Dofus2Fight.StartAsync(me, group);
        Assert.NotNull(me.Fight);

        var casts = new Dictionary<uint, int>();
        int rounds = 0;
        int played = 0;
        bool? won = null;
        var clock = Stopwatch.StartNew();
        var queue = new Queue<NetworkMessage>();
        await seat.DoAsync(new GameContextReadyMessage { MapId = (uint)map });
        await Dofus2World.HandleAsync(me.Connection, new GameFightReadyMessage { IsReady = true });
        while (won is null && rounds <= MostRounds && clock.Elapsed.TotalSeconds < 60)
        {
            if (queue.Count == 0) await HearAsync();
            if (queue.Count == 0)
            {
                if (me.Fight is not null) await Dofus2World.HandleAsync(me.Connection, new GameActionAcknowledgementMessage { Valid = true, ActionId = played });
                await Task.Delay(5);
                continue;
            }
            switch (queue.Dequeue())
            {
                case GameFightNewRoundMessage round:
                    rounds = (int)round.RoundNumber;
                    break;
                case GameFightTurnReadyRequestMessage:
                    await Dofus2World.HandleAsync(me.Connection, new GameFightTurnReadyMessage { IsReady = true });
                    break;
                case GameFightTurnStartMessage turn when turn.Id == me.ActorId:
                    await TurnAsync();
                    break;
                case GameFightEndMessage end:
                    won = end.Results.Any(r => r is FightResultFighterListEntry { Outcome: 2 } mine && mine.Id == me.ActorId);
                    break;
            }
        }
        if (me.Fight is not null) await Dofus2World.HandleAsync(me.Connection, new GameContextQuitMessage());
        return (won == true, rounds, string.Join(' ', casts.Select(c => $"{c.Key}x{c.Value}")));

        async Task<bool> HearAsync()
        {
            bool refused = false;
            foreach (var message in await seat.HeardAsync())
            {
                if (message is GameActionFightSpellCastMessage cast && cast.SourceId == me.ActorId) casts[cast.SpellId] = casts.GetValueOrDefault(cast.SpellId) + 1;
                if (message is SequenceEndMessage end && end.AuthorId == me.ActorId) played = (int)end.ActionId;
                refused |= message is GameActionFightNoSpellCastMessage;
                queue.Enqueue(message);
            }
            return refused;
        }

        // As the bot's own turn, without the time it takes.
        async Task TurnAsync()
        {
            int refused = -1;
            for (int step = 0; step < 14; step++)
            {
                if (me.Fight is not { } fight || await fight.AdviseAsync(me, refused) is not { } move) break;
                await Dofus2World.HandleAsync(me.Connection, move.IsWalk
                    ? new GameMapMovementRequestMessage { MapId = (uint)me.MapId, KeyMovements = [.. move.Walk] }
                    : new GameActionFightCastRequestMessage { SpellId = (uint)move.Spell, CellId = move.Cell });
                refused = await HearAsync() ? move.Spell : -1;
            }
            await Dofus2World.HandleAsync(me.Connection, new GameFightTurnFinishMessage());
        }
    }
}
