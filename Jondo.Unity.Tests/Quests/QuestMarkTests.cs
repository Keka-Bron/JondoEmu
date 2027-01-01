using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>The quest marks over the NPCs' heads, and on the client's map: whose they are and when they are told.</summary>
[Collection("MapManager")]
public sealed class QuestMarkTests
{
    private const long Character = 8_965_101_001, Astrub = 191105026;

    /// <summary>He hands over 536 to 541 one after another: each reply waits for the quest before it.</summary>
    private const int Hunter = 1253;

    private sealed class Client : IGameCodec
    {
        private readonly GameCodec _profile = new();
        internal readonly List<NpcsMapQuestStatusUpdateEvent> Marks = [];
        public byte[] Encode(GameFrame frame)
        {
            if (frame.Content is NpcsMapQuestStatusUpdateEvent marks) Marks.Add(marks);
            return _profile.Encode(frame);
        }
        public GameFrame Decode(ReadOnlySpan<byte> packet) => _profile.Decode(packet);
    }

    private static void Load()
    {
        MapManager.Initialize();
        Npcs.Initialize();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
    }

    private static long MapOf(int npc) => Npcs.Maps.First(map => Npcs.Of(map).Any(spawn => spawn.NpcId == npc));

    [Fact]
    public async Task Only_the_quest_whose_reply_he_offers_is_marked()
    {
        Load();
        long map = MapOf(Hunter);
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, map);
        using var context = SessionContext.Push(pipe.Session);
        try
        {
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            pipe.Session.State.CharacterLevel = 89;
            Assert.Empty(QuestEngine.OfferedRightNowBy(Hunter, map));

            // The quests themselves ask for the level and that no other of them is in hand: all but the
            // higher ones may be taken, and he has the first one alone to give.
            pipe.Session.State.CharacterLevel = 200;
            Assert.True(log.CanStart(537, out _));
            Assert.Equal([536], QuestEngine.OfferedRightNowBy(Hunter, map));

            log.Restore(536, 0, null, true, DateTime.UtcNow);
            Assert.Equal([537], QuestEngine.OfferedRightNowBy(Hunter, map));
        }
        finally { Forget(); }
    }

    [Fact]
    public async Task The_marks_of_the_whole_subarea_go_together_and_the_same_from_any_of_its_maps()
    {
        Load();
        var codec = new Client();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, Astrub, codec: codec);
        using var context = SessionContext.Push(pipe.Session);
        try
        {
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            await QuestEngine.SendMarksAsync(pipe.Session, Astrub);
            var marks = Assert.Single(codec.Marks);
            int subArea = MapManager.GetMapInfo(Astrub).SubAreaId;
            Assert.True(marks.MapInformation.Count > 3, $"{marks.MapInformation.Count} maps");
            Assert.All(marks.MapInformation, map => Assert.Equal(subArea, MapManager.GetMapInfo(map.MapId).SubAreaId));
            Assert.Equal(marks.MapInformation.Count, marks.MapInformation.Select(map => map.MapId).Distinct().Count());
            Assert.All(marks.MapInformation, map => Assert.NotEmpty(map.NpcsWithQuests));

            static string[] Written(NpcsMapQuestStatusUpdateEvent all) => all.MapInformation.SelectMany(map => map.NpcsWithQuests
                .Select(npc => $"{map.MapId} {npc.NpcId} {string.Join(',', npc.QuestsToStart)} {string.Join(',', npc.QuestsToValidate)}")).Order().ToArray();
            long next = marks.MapInformation.Select(map => map.MapId).First(map => map != Astrub);
            pipe.Session.State.MapId = next;
            Assert.Equal(Written(marks), Written(QuestEngine.MarksSnapshot(pipe.Session, next)!));
            Assert.Equal(0, pipe.Session.State.AskedOfMap);
        }
        finally { Forget(); }
    }

    [Fact]
    public async Task A_level_or_a_quest_given_up_changes_them_without_leaving_the_map()
    {
        Load();
        long map = MapOf(Hunter);
        var codec = new Client();
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, map, codec: codec);
        var session = pipe.Session;
        using var context = SessionContext.Push(session);
        bool Offers(NpcsMapQuestStatusUpdateEvent marks) => marks.MapInformation.Any(one => one.MapId == map && one.NpcsWithQuests.Any(npc => npc.QuestsToStart.Contains(536)));
        try
        {
            session.State.CharacterLevel = 89;
            QuestEngine.LoadFrom(Character);

            // Nothing before the map's own, and nothing again while nothing changes.
            await session.SendAsync(new CharacterLevelUpEvent(89));
            await QuestStateService.Live.MarkOwedAsync(session);
            Assert.Empty(codec.Marks);
            await QuestEngine.SendMarksAsync(session, map);
            await session.SendAsync(new CharacterLevelUpEvent(89));
            await QuestStateService.Live.MarkOwedAsync(session);
            Assert.False(Offers(Assert.Single(codec.Marks)));

            // Outside any request of his, as a harvest or somebody else's trade: the server's own clock tells it.
            session.State.CharacterLevel = 90;
            await session.SendAsync(new CharacterLevelUpEvent(90));
            await QuestStateService.LookAtAllAsync();
            Assert.Equal(2, codec.Marks.Count);
            Assert.True(Offers(codec.Marks[^1]));

            Assert.True(await QuestEngine.StartAsync(session, 536));
            Assert.False(Offers(codec.Marks[^1]));
            await QuestEngine.AbandonAttemptAsync(session, 536);
            await QuestStateService.Live.MarkOwedAsync(session);
            Assert.True(Offers(codec.Marks[^1]));
        }
        finally { Forget(); }
    }

    [Fact]
    public async Task What_is_handed_in_is_marked_where_he_takes_it_and_not_where_he_only_stands_at_another_moment()
    {
        Load();
        // Objective 16042 names 202899464, where he only stands during another quest; he has it done at home.
        const int martalo = 4822, quest = 2133, objective = 16042;
        const long home = 203688196, elsewhere = 202899464;
        await using var pipe = await ClientPipe.OpenAsync(Character, Character, home);
        using var context = SessionContext.Push(pipe.Session);
        try
        {
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var step = QuestEngine.Book!.Of(quest)!.Steps.First(one => one.Objectives.Any(o => o.Id == objective));
            Assert.Equal(elsewhere, step.Objectives.First(o => o.Id == objective).MapId);
            Assert.Contains(Npcs.Of(elsewhere), npc => npc.NpcId == martalo);
            var run = QuestEngine.Log!.Restore(quest, step.Id, null, false);
            run.Done.UnionWith(step.Objectives.TakeWhile(o => o.Id != objective).Select(o => o.Id));
            Assert.Contains(quest, QuestEngine.InProgressWith(martalo, home));
            run.Done.UnionWith(step.Objectives.Select(o => o.Id));
            Assert.DoesNotContain(quest, QuestEngine.InProgressWith(martalo, home));
        }
        finally { Forget(); }
    }

    [Fact]
    public async Task The_day_s_offering_is_marked_over_Ontoral_until_it_is_made()
    {
        Load();
        Almanax.Load();
        var clock = Almanax.Clock;
        Almanax.Clock = () => new DateTime(2026, 9, 26, 12, 0, 0);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, AlmanaxTemple.Sanctuary);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            Achievements.LoadFrom(Character);
            int today = Almanax.TodaysOffering();
            Assert.NotEqual(0, today);
            Assert.Equal([today], QuestEngine.OfferedRightNowBy(Almanax.Giver, AlmanaxTemple.Sanctuary));
            Achievements.SetTally(Almanax.OfferingKind, today, Almanax.DayKey(Almanax.Clock()));
            Assert.Empty(QuestEngine.OfferedRightNowBy(Almanax.Giver, AlmanaxTemple.Sanctuary));
        }
        finally
        {
            Almanax.Clock = clock;
            Almanax.Reset();
            Forget();
        }
    }

    private static void Forget()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        foreach (string table in new[] { "CharacterQuests", "CharacterAchievements", "CharacterAchievementCounters" })
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"DELETE FROM {table} WHERE CharacterId = {Character};";
            try { command.ExecuteNonQuery(); } catch (Microsoft.Data.Sqlite.SqliteException) { }
        }
    }
}
