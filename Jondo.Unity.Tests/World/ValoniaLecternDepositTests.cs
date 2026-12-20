using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World;

/// <summary>
/// Isolated fixture characters and in-memory catalogues only; production quest content is not changed.
/// These server-handler tests are not evidence of a played quest or of a native combat.
/// </summary>
[Collection("ValoniaEngineOptIns")]
public sealed class ValoniaLecternDepositTests : IDisposable
{
    private const long Character = 8_906_247_801, Peer = 8_906_247_802;
    private const long Library = 224658185, Imaginarium = 224923656;
    private const int Quest = 2478, Step = 3135, Victory = 18788, Entry = 18789;
    private const int Element = 529448, Book = 27766, Npc = 6938;
    private const int Deposit = -2478010, WinMark = -2478031;
    private const string BeforeVictory = "18781,18782,18783,18784,18785,18786,18787";

    private ValoniaEngineFixture? _fixture;
    public void Dispose() => _fixture?.Dispose();

    private void Initialize()
    {
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent();
        if (MapManager.GetMapInfo(Library) == null || MapManager.GetMapInfo(Imaginarium) == null)
            MapManager.Initialize();
        Npcs.Initialize(); Interactives.Initialize(); TeleportManager.Initialize();
        Resources.Initialize(); InteractiveMessages.Forget(); NpcFights.Forget();
        InteractiveRegistry.Initialize(); ScriptedFightHandler.Clear();
        _fixture = new ValoniaEngineFixture();
        var row = Assert.IsType<QuestBinding>(QuestEngine.Bindings.Of(Entry));
        Assert.Equal(QuestBindingKind.Click, row.Kind);
        Assert.True(row.OnlyGives); Assert.True(row.SpendsRequired);
        Assert.Equal(Deposit, row.UseMarks); Assert.Equal(Npc, row.ShowsNpc);
        Assert.Contains(Victory, row.AfterObjectives);
        Assert.Equal((Book, 1), Assert.Single(row.Requires));
        Assert.Empty(row.Gives); Assert.Equal(0, row.SpawnsMonster);
        Clean();
    }

    private static QuestLog Journal(GameSession session, bool won)
    {
        session.State.CharacterLevel = 200;
        var done = BeforeVictory + (won ? "," + Victory : "");
        DatabaseManager.SaveQuestProgress(session.CharacterId,
            new DatabaseManager.QuestRow(Quest, Step, done, false));
        // Production load installs CharacterFacts.Count: Ue must not be an unknown
        // criterion silently accepted by a minimal QuestLog fixture.
        QuestEngine.LoadFrom(session.CharacterId);
        var log = QuestEngine.Log!;
        Assert.NotNull(log);
        if (won)
        {
            // Fixture precondition only. The deposit mark is NEVER inserted by the test.
            session.State.ElementsUsed.Add(WinMark);
            DatabaseManager.RememberElement(session.CharacterId, WinMark);
        }
        return log;
    }

    private static void GiveBook(long character)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, character, Book, 1, 63, ""));
        Equipment.Add(SessionContext.Current, uid, Book, 1, 63, "");
    }

    private static Task Click(GameSession session) => InteractiveActionHandler.UseAsync(session,
        new InteractiveUseRequest(Interactives.SkillInstanceOf(Element), Element, null));

    private static (long Xp, long Kamas, int BookReward, int ResourceA, int ResourceB) Economy(GameSession s)
        => (s.State.Experience, s.State.Kamas, Equipment.HowMany(s, 27718),
            Equipment.HowMany(s, 27397), Equipment.HowMany(s, 27399));

    private static int StoredBooks(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems WHERE CharacterId=$c AND Gid=$g;";
        command.Parameters.AddWithValue("$c", character); command.Parameters.AddWithValue("$g", Book);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static bool ShowsBook(RecordingCodec codec)
        => codec.Frames.Select(f => f.Content).OfType<GameRolePlayShowActorsEvent>()
            .SelectMany(e => e.Actors)
            .Any(a => a.ActorInformation?.ActorCase is ActorInformationCaseRolePlayActor role &&
                role.Value.ActorCase is RolePlayActorCaseNpcStaticInformation npc && npc.Value.NpcId == Npc);

    [Theory]
    [InlineData("before-victory")]
    [InlineData("missing-book")]
    [InlineData("failed-debit")]
    [InlineData("in-fight")]
    public async Task Refused_or_failed_deposit_never_marks_shows_or_ticks(string reason)
    {
        Initialize();
        try
        {
            var codec = new RecordingCodec();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:codec);
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, reason != "before-victory");
            if (reason != "missing-book") GiveBook(Character);
            if (reason == "failed-debit")
            {
                // Inventory observation races a failed real DB debit: the old SpendAsync ignored false.
                // Delete only this fixture's row, retaining its in-memory observation for the call.
                using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
                using var command = db.CreateCommand();
                command.CommandText = "DELETE FROM CharacterItems WHERE CharacterId=$c AND Gid=$g;";
                command.Parameters.AddWithValue("$c", Character); command.Parameters.AddWithValue("$g", Book);
                command.ExecuteNonQuery();
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Book)); Assert.Equal(0, StoredBooks(Character));
            }
            if (reason == "in-fight") pipe.Session.State.IsInFight = true;
            var economy = Economy(pipe.Session);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Library, Element));
            Assert.False(log.ObjectiveDone(Entry));
            Assert.False(log.Finished(Quest));
            Assert.DoesNotContain(Deposit, pipe.Session.State.ElementsUsed);
            Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Character));
            Assert.False(ShowsBook(codec)); Assert.Equal(economy, Economy(pipe.Session));
            Assert.Equal(reason == "missing-book" ? 0 : 1, Equipment.HowMany(pipe.Session, Book));
            pipe.Session.State.IsInFight = false;
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Real_deposit_is_personal_and_reconnect_reply_enters_without_quest_reward()
    {
        Initialize();
        try
        {
            var codec = new RecordingCodec();
            var peerCodec = new RecordingCodec();
            await using (var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:codec))
            await using (var peer = await ClientPipe.OpenAsync(Peer, Peer, Library, codec:peerCodec))
            {
                using var scope = SessionContext.Push(pipe.Session);
                var log = Journal(pipe.Session, won:true);
                GiveBook(Character);
                var economy = Economy(pipe.Session);
                Assert.DoesNotContain(Npcs.OnMap(Library), s => s.NpcId == Npc);
                await Click(pipe.Session);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, Book)); Assert.Equal(0, StoredBooks(Character));
                Assert.Contains(Deposit, pipe.Session.State.ElementsUsed);
                Assert.Contains(Deposit, DatabaseManager.LoadElementsUsed(Character));
                Assert.True(ShowsBook(codec)); Assert.False(ShowsBook(peerCodec));
                Assert.DoesNotContain(Deposit, peer.Session.State.ElementsUsed);
                Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Peer));
                Assert.True(log.ObjectiveDone(Victory)); Assert.False(log.ObjectiveDone(Entry));
                Assert.False(log.Finished(Quest)); Assert.Equal(economy, Economy(pipe.Session));
                Assert.Equal(Library, pipe.Session.MapId);

                // A second owned copy proves the replay guard prevents a second debit.
                GiveBook(Character);
                int frames = codec.Frames.Count;
                Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Library, Element));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, Book)); Assert.Equal(1, StoredBooks(Character));
                Assert.Equal(frames, codec.Frames.Count);
                Assert.False(log.ObjectiveDone(Entry));
            }

            // A fresh session reloads the real persisted item, quest and mark tables.
            await using var resumed = await ClientPipe.OpenAsync(Character, Character, Library, codec:new RecordingCodec());
            using var resumedScope = SessionContext.Push(resumed.Session);
            resumed.Session.State.CharacterLevel = 200;
            Equipment.LoadFrom(resumed.Session); QuestEngine.LoadFrom(Character);
            resumed.Session.State.ElementsUsed = DatabaseManager.LoadElementsUsed(Character);
            var restored = QuestEngine.Log!;
            Assert.Contains(Deposit, resumed.Session.State.ElementsUsed);
            Assert.False(restored.ObjectiveDone(Entry)); Assert.Equal(1, Equipment.HowMany(resumed.Session, Book));
            var afterReloadEconomy = Economy(resumed.Session);
            await Click(resumed.Session);
            Assert.Equal(1, StoredBooks(Character)); Assert.False(restored.ObjectiveDone(Entry));
            var npc = Assert.Single(Npcs.OnMap(Library), s => s.NpcId == Npc);
            await NpcHandler.InteractAsync(resumed.Session,
                new NpcGenericActionRequest(Npcs.Talk, Library, checked((int)npc.ContextualId)));
            Assert.Contains(69946L, resumed.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(resumed.Session, new(69946));
            Assert.True(restored.ObjectiveDone(Entry));
            Assert.Equal(Imaginarium, resumed.Session.MapId);
            Assert.False(restored.Finished(Quest));
            Assert.Equal(afterReloadEconomy, Economy(resumed.Session));
            Assert.Equal(1, StoredBooks(Character)); // The native reply does not spend a second book.
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.ObjectiveDone(Entry));
            Assert.False(QuestEngine.Log.Finished(Quest));
            await NpcHandler.ReplyAsync(resumed.Session, new(69946));
            Assert.Equal(Imaginarium, resumed.Session.MapId);
            Assert.Equal(afterReloadEconomy, Economy(resumed.Session));
            Assert.Equal(1, StoredBooks(Character));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Stale_69946_without_real_deposit_cannot_enter_or_complete()
    {
        Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:new RecordingCodec());
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, won:true);
            GiveBook(Character);
            var economy = Economy(pipe.Session);
            Assert.DoesNotContain(Npcs.OnMap(Library), s => s.NpcId == Npc);
            // A stale dialog context is not permission to choose an unoffered guarded reply.
            pipe.Session.State.OpenDialogueNpcId = Npc;
            pipe.Session.State.OpenDialogueMapId = Library;
            pipe.Session.State.OpenDialogueMessage = 52157;
            await NpcHandler.ReplyAsync(pipe.Session, new(69946));
            Assert.False(log.ObjectiveDone(Entry)); Assert.Equal(Library, pipe.Session.MapId);
            Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Character));
            Assert.Equal(1, StoredBooks(Character)); Assert.Equal(economy, Economy(pipe.Session));
        }
        finally { Clean(); }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2478010, false)]
    [InlineData(-2478010, false)]
    public async Task Legacy_spend_is_preserved_but_malformed_opt_in_cannot_fall_back(int mark, bool expectedDebit)
    {
        Initialize();
        var original = QuestEngine.Bindings;
        var property = typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings))!;
        string path = Path.GetTempFileName();
        try
        {
            // One legacy pure spend is valid. A positive mark is invalid; a negative
            // mark with two required entries is unsupported and must fail before debit.
            var requires = mark < 0
                ? new[] { new { item=Book, count=1 }, new { item=Book, count=1 } }
                : new[] { new { item=Book, count=1 } };
            File.WriteAllText(path, JsonSerializer.Serialize(new { bindings = new[] { new {
                quest=Quest, objective=Entry, kind="click", map=Library,
                elements=new[] { new { map=Library, element=Element } },
                afterObjectives=new[] { Victory }, onlyGives=true, spends=true, useMarks=mark, requires
            } } }));
            var rows = QuestBindingContent.Load(path);
            Assert.Equal(mark, rows.Of(Entry)!.UseMarks);
            property.SetValue(null, rows);
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:new RecordingCodec());
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, won:true);
            GiveBook(Character);
            Assert.Equal(expectedDebit, await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Library, Element));
            Assert.Equal(expectedDebit ? 0 : 1, StoredBooks(Character));
            Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Character));
            Assert.False(log.ObjectiveDone(Entry)); Assert.False(log.Finished(Quest));
        }
        finally
        {
            property.SetValue(null, original);
            File.Delete(path);
            Clean();
        }
    }

    [Fact]
    public async Task Failed_mark_insert_rolls_back_the_real_item_debit()
    {
        Initialize();
        try
        {
            var codec = new RecordingCodec();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:codec);
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, won:true);
            GiveBook(Character);
            using (var db = new SqliteConnection(DatabaseManager.WorldConnectionString))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = $"CREATE TRIGGER QaLecternRejectDeposit BEFORE INSERT ON CharacterElements WHEN NEW.CharacterId={Character} AND NEW.ElementId={Deposit} BEGIN SELECT RAISE(ABORT,'fixture rejects deposit mark'); END;";
                command.ExecuteNonQuery();
            }
            var economy = Economy(pipe.Session);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Library, Element));
            Assert.Equal(1, StoredBooks(Character)); Assert.Equal(1, Equipment.HowMany(pipe.Session, Book));
            Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Character));
            Assert.DoesNotContain(Deposit, pipe.Session.State.ElementsUsed);
            Assert.False(ShowsBook(codec)); Assert.False(log.ObjectiveDone(Entry));
            Assert.Equal(economy, Economy(pipe.Session));
        }
        finally
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DROP TRIGGER IF EXISTS QaLecternRejectDeposit;";
            command.ExecuteNonQuery();
            Clean();
        }
    }

    [Fact]
    public async Task Network_failure_after_commit_reloads_the_deposit_and_native_entry_without_a_second_debit()
    {
        Initialize();
        try
        {
            var codec = new RecordingCodec { FailOnObjectDeleted = true };
            await using (var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:codec))
            {
                using var scope = SessionContext.Push(pipe.Session);
                var log = Journal(pipe.Session, won:true);
                GiveBook(Character);
                await Assert.ThrowsAsync<IOException>(() => Click(pipe.Session));
                Assert.Equal(0, StoredBooks(Character)); Assert.Equal(0, Equipment.HowMany(pipe.Session, Book));
                Assert.Contains(Deposit, DatabaseManager.LoadElementsUsed(Character));
                Assert.Contains(Deposit, pipe.Session.State.ElementsUsed);
                Assert.False(ShowsBook(codec)); Assert.False(log.ObjectiveDone(Entry));
                Assert.False(log.Finished(Quest));
            }
            await using var resumed = await ClientPipe.OpenAsync(Character, Character, Library, codec:new RecordingCodec());
            using var resumedScope = SessionContext.Push(resumed.Session);
            resumed.Session.State.CharacterLevel = 200;
            Equipment.LoadFrom(resumed.Session); QuestEngine.LoadFrom(Character);
            resumed.Session.State.ElementsUsed = DatabaseManager.LoadElementsUsed(Character);
            var logAfter = QuestEngine.Log!;
            Assert.Equal(0, Equipment.HowMany(resumed.Session, Book)); Assert.False(logAfter.ObjectiveDone(Entry));
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(resumed.Session, Library, Element));
            var economy = Economy(resumed.Session);
            var npc = Assert.Single(Npcs.OnMap(Library), s => s.NpcId == Npc);
            await NpcHandler.InteractAsync(resumed.Session,
                new NpcGenericActionRequest(Npcs.Talk, Library, checked((int)npc.ContextualId)));
            Assert.Contains(69946L, resumed.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(resumed.Session, new(69946));
            Assert.True(logAfter.ObjectiveDone(Entry)); Assert.Equal(Imaginarium, resumed.Session.MapId);
            Assert.Equal(0, StoredBooks(Character)); Assert.Equal(economy, Economy(resumed.Session));
            Assert.False(logAfter.Finished(Quest));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Follower_item_is_refused_before_any_debit_or_mark()
    {
        Initialize();
        var original = QuestEngine.Bindings;
        var property = typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings))!;
        string path = Path.GetTempFileName();
        try
        {
            const int follower = 27653;
            Assert.True(QuestFollowers.IsFollower(follower));
            File.WriteAllText(path, JsonSerializer.Serialize(new { bindings = new[] { new {
                quest=Quest, objective=Entry, kind="click", map=Library,
                elements=new[] { new { map=Library, element=Element } },
                afterObjectives=new[] { Victory }, onlyGives=true, spends=true, useMarks=Deposit,
                requires=new[] { new { item=follower, count=1 } }
            } } }));
            property.SetValue(null, QuestBindingContent.Load(path));
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Library, codec:new RecordingCodec());
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, won:true);
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, follower, 1, 63, ""));
            Equipment.Add(pipe.Session, uid, follower, 1, 63, "");
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Library, Element));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, follower));
            Equipment.LoadFrom(pipe.Session); Assert.Equal(1, Equipment.HowMany(pipe.Session, follower));
            Assert.DoesNotContain(Deposit, DatabaseManager.LoadElementsUsed(Character));
            Assert.False(log.ObjectiveDone(Entry));
        }
        finally { property.SetValue(null, original); File.Delete(path); Clean(); }
    }

    private sealed class RecordingCodec : IGameCodec
    {
        internal List<GameFrame> Frames { get; } = [];
        internal bool FailOnObjectDeleted { get; init; }
        public byte[] Encode(GameFrame frame)
        {
            Frames.Add(frame);
            if (FailOnObjectDeleted && frame.Content is ObjectDeletedEvent)
                throw new IOException("fixture disconnect after committed item debit");
            return [0x71];
        }
        public GameFrame Decode(ReadOnlySpan<byte> payload) => throw new InvalidOperationException("Unexpected fixture decode");
    }

    private static void Clean()
    {
        foreach (long character in new[] { Character, Peer })
        {
            foreach (int quest in FollowedQuests.Of(character)) FollowedQuests.Unfollow(character, quest);
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
            command.Parameters.AddWithValue("$c", character); command.ExecuteNonQuery();
        }
    }
}
