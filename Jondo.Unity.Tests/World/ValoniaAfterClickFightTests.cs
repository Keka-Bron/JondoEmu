using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

[CollectionDefinition("After-click quest fights", DisableParallelization = true)]
public sealed class AfterClickQuestFightCollection { }

/// <summary>Actual handler and native monster composition in the runner's isolated databases.
/// In-memory quest/fight declarations are test fixtures, never gameplay proof or authored content.</summary>
[Collection("After-click quest fights")]
public sealed class ValoniaAfterClickFightTests
{
    private const long Character = 8_906_247_801, Map = 224658185;
    private const int Quest = 2478, Step = 3135, Deposit = 18787, Victory = 18788;
    private const int Lectern = 529448, Other = 529449, WinMark = -2478031, Gift = 27619;
    private const string Criterion = "Qa=2478&Qo>18787&Qo<18788";
    private static readonly Jondo.Unity.Protocol.Game.Wire.GameCodec Codec = new();

    [Theory]
    [InlineData(18787, 18787)]
    [InlineData(0, 0)]
    [InlineData(-1, 0)]
    public void Optional_after_click_id_is_parsed_and_defaults_closed(int declared, int expected)
    {
        var fight = Row(after: declared);
        var property = typeof(NpcFights.Fight).GetProperty("AfterClickObjective");
        Assert.NotNull(property);
        Assert.Equal(expected, (int)property!.GetValue(fight)!);
        Assert.Equal(Map, fight.ArenaMapId);
        Assert.Equal(new[] { (7302, 0), (7303, 0), (7304, 0), (7305, 0) }, fight.Monsters);
    }

    [Fact]
    public async Task First_real_completion_starts_the_exact_native_roster_on_the_same_plateau()
    {
        using var fixture = new Fixture(Binding(), Row());
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session);
        Assert.False(log.ObjectiveDone(Deposit));
        Assert.Null(NpcFights.ForElement(Map, Lectern, pipe.Session.State.ElementsUsed.Contains));
        await Click(pipe.Session, Lectern);
        var frames = await Frames(pipe);
        Assert.True(log.Run(Quest)!.Done.Contains(Deposit));
        Assert.False(log.ObjectiveDone(Victory));
        AssertNativeFight(pipe.Session);
        Assert.Equal(1, Count(frames, new QuestObjectiveValidatedEvent(Quest, Deposit)));
        Assert.True(Index(frames, new QuestObjectiveValidatedEvent(Quest, Deposit)) <
                    Index(frames, new ContextCreationEvent(GameContext.Fight)));
    }

    [Theory]
    [InlineData("absent-opt-in")]
    [InlineData("other-objective")]
    [InlineData("other-element")]
    [InlineData("refused-criterion")]
    public async Task Closing_an_objective_does_not_start_an_unrelated_or_unavailable_fight(string kind)
    {
        var row = Row(after: kind == "absent-opt-in" ? 0 : kind == "other-objective" ? Victory : Deposit,
                      element: kind == "other-element" ? Other : Lectern,
                      criterion: kind == "refused-criterion" ? "Qa!2478" : Criterion);
        using var fixture = new Fixture(Binding(), row);
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session);
        await Click(pipe.Session, Lectern);
        Assert.True(log.ObjectiveDone(Deposit));
        Assert.False(log.ObjectiveDone(Victory));
        Assert.Equal(0, pipe.Session.State.FightId);
        Assert.Null(FightHandler.FightOf(Character));
    }

    [Fact]
    public async Task OnlyGives_callback_and_its_repeat_never_mean_objective_completion()
    {
        // Empty criterion intentionally proves that the new objective gate itself protects
        // every dispatch path, including the normal retry path on the second accepted use.
        using var fixture = new Fixture(Binding(onlyGives: true), Row(criterion: ""));
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session);
        for (int i = 0; i < 2; i++)
        {
            await Click(pipe.Session, Lectern);
            Assert.False(log.ObjectiveDone(Deposit));
            Assert.Equal(0, pipe.Session.State.FightId);
            Assert.Null(FightHandler.FightOf(Character));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Gift));
        }
    }

    [Fact]
    public async Task Partial_allElements_and_repeating_the_same_prop_cannot_start_a_fight()
    {
        using var fixture = new Fixture(Binding(allElements: true), Row(criterion: ""));
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session);
        for (int i = 0; i < 2; i++)
        {
            await Click(pipe.Session, Lectern);
            Assert.False(log.ObjectiveDone(Deposit));
            Assert.Equal(1, log.Run(Quest)!.Counted[Deposit]);
            Assert.Equal(0, pipe.Session.State.FightId);
            Assert.Null(FightHandler.FightOf(Character));
        }
    }

    [Fact]
    public async Task Last_distinct_element_closes_once_and_then_starts_its_own_fight()
    {
        using var fixture = new Fixture(Binding(allElements: true), Row());
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session);
        await Click(pipe.Session, Other);
        Assert.False(log.ObjectiveDone(Deposit));
        Assert.Equal(0, pipe.Session.State.FightId);
        await Click(pipe.Session, Lectern);
        Assert.True(log.ObjectiveDone(Deposit));
        Assert.False(log.ObjectiveDone(Victory));
        AssertNativeFight(pipe.Session);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_or_contradictory_click_cannot_complete_or_start(bool wrongInstance)
    {
        using var fixture = new Fixture(Binding(), Row(criterion: ""));
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session, priorReady: wrongInstance);
        var instance = Interactives.SkillInstanceOf(Lectern) + (wrongInstance ? 1 : 0);
        await InteractiveActionHandler.UseAsync(pipe.Session, new InteractiveUseRequest(instance, Lectern, null));
        Assert.False(log.ObjectiveDone(Deposit));
        Assert.Equal(0, pipe.Session.State.FightId);
        Assert.Null(FightHandler.FightOf(Character));
    }

    [Fact]
    public async Task A_completed_deposit_retries_through_the_existing_element_path_without_reticking()
    {
        using var fixture = new Fixture(Binding(), Row());
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session, depositDone: true);
        int before = log.Run(Quest)!.Done.Count;
        await Click(pipe.Session, Lectern);
        var frames = await Frames(pipe);
        Assert.Equal(before, log.Run(Quest)!.Done.Count);
        Assert.Equal(0, Count(frames, new QuestObjectiveValidatedEvent(Quest, Deposit)));
        Assert.False(log.ObjectiveDone(Victory));
        AssertNativeFight(pipe.Session);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_persisted_win_or_completed_victory_cannot_restart(bool victoryDone)
    {
        using var fixture = new Fixture(Binding(), Row());
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session, depositDone: true, victoryDone: victoryDone);
        if (!victoryDone) pipe.Session.State.ElementsUsed.Add(WinMark);
        Assert.Null(NpcFights.ForElement(Map, Lectern, pipe.Session.State.ElementsUsed.Contains));
        await Click(pipe.Session, Lectern);
        Assert.Equal(0, pipe.Session.State.FightId);
        Assert.Null(FightHandler.FightOf(Character));
        Assert.True(log.ObjectiveDone(Deposit));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, false, false)]
    public async Task Native_result_credit_requires_a_win_all_four_original_monsters_and_the_right_map(
        bool won, bool partial, bool wrongMap)
    {
        using var fixture = new Fixture(Binding(), Row());
        QuestEngine.Bindings.Add(new QuestBinding
        {
            QuestId = Quest, ObjectiveId = Victory, Kind = QuestBindingKind.Beat, MapId = Map,
            AnyOfMonsters = new[] { 7302, 7303, 7304, 7305 }, AllMonsters = true,
            AfterObjectives = new[] { Deposit }, WinMarks = WinMark
        });
        await using var pipe = await OpenAsync();
        using var scope = SessionContext.Push(pipe.Session);
        var log = Journal(pipe.Session, depositDone: true);
        // Result fixture through the actual QuestWatcher; this does not claim that a combat was played.
        var result = new FightInstance(8_906_247_899, wrongMap ? Map + 1 : Map, Map);
        result.AddPlayer(new Fighter { Id = Character, TeamId = 0, CurrentHP = won ? 100 : 0, MaxHP = 100 });
        var ids = partial ? new[] { 7302 } : new[] { 7302, 7303, 7304, 7305 };
        int actor = -1;
        foreach (var member in MobSpawnManager.ComposeMembers(ids.Select(id => (id, 0))))
        {
            var monster = FightHandler.BuildMonsterFighter(member, actor--, 220);
            monster.CurrentHP = won ? 0 : monster.MaxHP;
            result.AddMonster(monster);
        }
        await QuestWatcher.FightEndedAsync(pipe.Session, result, won);
        bool complete = won && !partial && !wrongMap;
        Assert.Equal(complete, log.ObjectiveDone(Victory));
        Assert.Equal(complete, pipe.Session.State.ElementsUsed.Contains(WinMark));
        Assert.Equal(!complete, NpcFights.ForElement(Map, Lectern, pipe.Session.State.ElementsUsed.Contains) != null);
    }

    private static QuestBinding Binding(bool onlyGives = false, bool allElements = false) => new()
    {
        QuestId = Quest, ObjectiveId = Deposit, Kind = QuestBindingKind.Click,
        MapId = Map, Elements = allElements ? new[] { (Map, Lectern), (Map, Other) } : new[] { (Map, Lectern) },
        AfterObjectives = new[] { 18786 }, StayOnMap = true, AllElements = allElements,
        OnlyGives = onlyGives, Gives = onlyGives ? new[] { (Gift, 1) } : Array.Empty<(int, int)>()
    };

    private static NpcFights.Fight Row(int after = Deposit, int element = Lectern, string criterion = Criterion)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            map = Map, element, arena = Map, afterClickObjective = after, criterion,
            marks = WinMark, solo = false,
            monsters = new[] { 7302, 7303, 7304, 7305 }.Select(id => new { monster = id, grade = 0 }).ToArray()
        }));
        return NpcFights.Parse(doc.RootElement);
    }

    private static async Task<ClientPipe> OpenAsync()
    {
        var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "AfterClickFixture");
        pipe.Session.State.CharacterLevel = 200;
        pipe.Session.State.Breed = 7;
        pipe.Session.State.CellId = 344;
        return pipe;
    }

    private static QuestLog Journal(GameSession session, bool priorReady = true,
                                    bool depositDone = false, bool victoryDone = false)
    {
        var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
        session.State.Quests = log;
        var earlier = Enumerable.Range(18781, priorReady ? 6 : 5).ToList();
        if (depositDone) earlier.Add(Deposit);
        if (victoryDone) earlier.Add(Victory);
        log.Restore(Quest, Step, string.Join(",", earlier), false);
        return log;
    }

    private static Task Click(GameSession session, int element)
        => InteractiveActionHandler.UseAsync(session,
            new InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    private static void AssertNativeFight(GameSession session)
    {
        var fight = FightHandler.FightOf(Character);
        Assert.NotNull(fight);
        Assert.True(session.State.FightId > 0);
        Assert.Equal(Map, fight!.RoleplayMapId);
        Assert.Equal(Map, fight.ArenaMapId);
        Assert.Equal(new[] { 7302, 7303, 7304, 7305 }, fight.Rojo.Select(f => f.MonsterId).OrderBy(id => id));
        Assert.All(fight.Rojo, f => { Assert.Equal(0, f.GradeIndex); Assert.Equal(200, f.Level); Assert.False(f.EsInvocado); });
        Assert.Single(fight.Azul, f => f.Id == Character);
        Assert.DoesNotContain(WinMark, session.State.ElementsUsed);
        fight.CancelPlacementTimer();
    }

    private static (string Opcode, byte[] Payload) Encoded(GameEvent value)
    {
        byte[] frame = Codec.Encode(new(value, null));
        string opcode = ConnectionProtocol.ReadOpcode(frame) ?? "";
        return (opcode, ConnectionProtocol.ReadPayload(frame, opcode) ?? []);
    }
    private static int Count(List<(string Opcode, byte[] Payload)> frames, GameEvent value)
    {
        var e = Encoded(value); return frames.Count(f => f.Opcode == e.Opcode && f.Payload.SequenceEqual(e.Payload));
    }
    private static int Index(List<(string Opcode, byte[] Payload)> frames, GameEvent value)
    {
        var e = Encoded(value); int i = frames.FindIndex(f => f.Opcode == e.Opcode && f.Payload.SequenceEqual(e.Payload));
        Assert.True(i >= 0, "Expected native event is absent: " + value.GetType().Name); return i;
    }
    private static async Task<List<(string Opcode, byte[] Payload)>> Frames(ClientPipe pipe)
    {
        var sentinel = new DocumentReadingBeginEvent(247800001); var end = Encoded(sentinel);
        await pipe.Session.SendAsync(sentinel); var frames = new List<(string, byte[])>();
        for (int i = 0; i < 256; i++)
        {
            var frame = await pipe.NextAny();
            if (frame.Opcode == end.Opcode && frame.Payload.SequenceEqual(end.Payload)) return frames;
            frames.Add(frame);
        }
        throw new InvalidOperationException("Fixture sentinel not received");
    }

    private sealed class Fixture : IDisposable
    {
        private readonly PropertyInfo _bindings = typeof(QuestEngine).GetProperty("Bindings")!;
        private readonly FieldInfo _fights = typeof(NpcFights).GetField("_fights", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object _oldBindings, _oldFights;
        public Fixture(QuestBinding binding, NpcFights.Fight fight)
        {
            Assert.True(File.Exists(Paths.WorldDb) && File.Exists(Paths.AuthDb));
            DatabaseManager.EnsureProgressionTables(); QuestEngine.Load(); QuestEngine.ReloadContent();
            if (MapManager.GetMapInfo(Map) == null) MapManager.Initialize();
            Npcs.Initialize(); Interactives.Initialize(); TeleportManager.Initialize(); Resources.Initialize();
            MobSpawnManager.EnsureMonsterData(); InteractiveMessages.Forget(); NpcFights.Forget();
            NpcFights.OnMap(Map).ToList();
            _oldBindings = _bindings.GetValue(null)!; _oldFights = _fights.GetValue(null)!;
            Clean();
            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open(); using var cmd = db.CreateCommand();
                cmd.CommandText = "INSERT INTO Characters(Id,AccountId,Name,Breed,Sex,Level,MapId,CellId) VALUES($c,$c,'AfterClickFixture',7,0,200,$m,344);";
                cmd.Parameters.AddWithValue("$c", Character); cmd.Parameters.AddWithValue("$m", Map); cmd.ExecuteNonQuery();
            }
            var book = new QuestBindingBook(); book.Add(binding); _bindings.SetValue(null, book);
            _fights.SetValue(null, new List<NpcFights.Fight> { fight });
            InteractiveRegistry.Initialize();
        }
        public void Dispose()
        {
            var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            foreach (var pair in active.Where(p => p.Value.EquipoDe(Character) >= 0).ToArray())
            {
                pair.Value.CancelPlacementTimer(); pair.Value.CancelTurnTimer(); active.TryRemove(pair.Key, out _);
            }
            _bindings.SetValue(null, _oldBindings); _fights.SetValue(null, _oldFights);
            InteractiveRegistry.Initialize(); Clean();
        }
    }

    private static void Clean()
    {
        foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character, quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; "
                        + "DELETE FROM CharacterElements WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; "
                        + "DELETE FROM Characters WHERE Id=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
