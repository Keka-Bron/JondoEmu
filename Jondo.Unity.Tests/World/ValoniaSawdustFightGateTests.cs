using System.Reflection;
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

/// <summary>Isolated test character only. Never points at the live QA character.</summary>
[Collection(ReplacedServerTables.Name)]
public sealed class ValoniaSawdustFightGateTests
{
    private const long Character = 8_906_246_301, Map = 225972993;
    private const int Quest = 2463, Step = 3119, Sweep = 18620, Report = 18622;
    private const int GuardedPile = 529098, WinMark = -2463001, Broom = 27645;
    private const string Earlier = "18613,18618,18619,18621";

    private static void Initialize()
    {
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent();
        if (MapManager.GetMapInfo(Map) == null) MapManager.Initialize();
        Npcs.Initialize(); Interactives.Initialize(); TeleportManager.Initialize();
        Resources.Initialize(); InteractiveMessages.Forget(); NpcFights.Forget();
        InteractiveRegistry.Initialize(); ScriptedFightHandler.Clear();
        Clean();
    }

    private static QuestLog Journal(GameSession session, bool legacyComplete = false)
    {
        session.State.CharacterLevel = 200;
        var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
        session.State.Quests = log;
        log.Restore(Quest, Step, Earlier + (legacyComplete ? "," + Sweep : ""), false);
        return log;
    }

    private static void EquipBroom()
    {
        var uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, Broom, 1, 1, ""));
        Equipment.Add(SessionContext.Current, uid, Broom, 1, 1, "");
    }

    [Fact]
    public async Task Failed_guard_start_cannot_fall_through_and_complete_the_third_pile()
    {
        Initialize();
        var field = typeof(NpcFights).GetField("_fights", BindingFlags.Static | BindingFlags.NonPublic)!;
        NpcFights.OnMap(Map).ToList();
        var previous = field.GetValue(null);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "ValoniaSawdustGate");
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session);
            EquipBroom();
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529096));
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529097));
            int before = log.Run(Quest)!.Counted[Sweep];
            Assert.Equal(3, before);
            // Empty encounter composition makes StartAsync return false; the configured
            // guard must still own the click and never lend it to the quest counter.
            field.SetValue(null, new List<NpcFights.Fight>
            {
                new() { MapId=Map, ElementId=GuardedPile, BeforeQuest=true,
                        WinElement=GuardedPile, Marks=WinMark, Monsters=Array.Empty<(int,int)>() }
            });
            InteractiveRegistry.Initialize();
            await InteractiveActionHandler.UseAsync(pipe.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(GuardedPile), GuardedPile, null));
            Assert.False(log.ObjectiveDone(Sweep));
            Assert.Equal(before, log.Run(Quest)!.Counted[Sweep]);
            Assert.Equal(0, pipe.Session.State.FightId);
            Assert.DoesNotContain(WinMark, pipe.Session.State.ElementsUsed);
        }
        finally
        {
            field.SetValue(null, previous);
            InteractiveRegistry.Initialize();
            Clean();
        }
    }


    [Fact]
    public async Task Broom_in_the_bag_cannot_start_the_guarded_fight_or_credit_a_pile()
    {
        Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "ValoniaSawdustGate");
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session);
            var uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, Broom, 1, 63, ""));
            Equipment.Add(pipe.Session, uid, Broom, 1, 63, "");
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Broom));
            Assert.Equal(0, Equipment.HowManyWorn(pipe.Session, Broom));
            Assert.Null(NpcFights.ForElement(Map, GuardedPile, pipe.Session.State.ElementsUsed.Contains));
            await InteractiveActionHandler.UseAsync(pipe.Session,
                new InteractiveUseRequest(Interactives.SkillInstanceOf(GuardedPile), GuardedPile, null));
            Assert.False(log.ObjectiveDone(Sweep));
            Assert.Empty(log.Run(Quest)!.Counted);
            Assert.Equal(0, pipe.Session.State.FightId);
            Assert.False(pipe.Session.State.IsInFight);
            Assert.DoesNotContain(WinMark, pipe.Session.State.ElementsUsed);
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Distinct_piles_survive_reconnect_and_only_persisted_victory_credits_original_use()
    {
        Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "ValoniaSawdustGate");
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529096));
            Assert.Empty(log.Run(Quest)!.Counted); // no broom cannot clean a pile
            EquipBroom();
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529096));
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529096));
            Assert.Equal(1, log.Run(Quest)!.Counted[Sweep]);
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(pipe.Session, Map, 529097));
            Assert.False(log.ObjectiveDone(Sweep));
            QuestEngine.LoadFrom(Character); log = QuestEngine.Log!;
            Assert.Equal(3, log.Run(Quest)!.Counted[Sweep]);
            pipe.Session.State.ElementsUsed.Add(GuardedPile);
            DatabaseManager.RememberElement(Character, GuardedPile);

            // A failed/lost fight has no win mark; map return and reconnect do nothing.
            ScriptedFightHandler.FightEnded(Character, 999, won:false);
            await ScriptedFightHandler.OnMapLoadedAsync(pipe.Session);
            Assert.False(log.ObjectiveDone(Sweep));
            Assert.Equal(3, log.Run(Quest)!.Counted[Sweep]);
            QuestEngine.LoadFrom(Character); log = QuestEngine.Log!;
            await ScriptedFightHandler.OnMapLoadedAsync(pipe.Session);
            Assert.False(log.ObjectiveDone(Sweep));

            // Model the persisted consequence of an actual victory in this isolated fixture.
            // Live verification must obtain this mark from FightHandler's native result.
            pipe.Session.State.ElementsUsed.Add(WinMark);
            DatabaseManager.RememberElement(Character, WinMark);
            await ScriptedFightHandler.OnMapLoadedAsync(pipe.Session);
            Assert.True(log.ObjectiveDone(Sweep));
            Assert.False(log.ObjectiveDone(Report));
            int finished = log.Run(Quest)!.Done.Count;
            QuestEngine.LoadFrom(Character); log = QuestEngine.Log!;
            await ScriptedFightHandler.OnMapLoadedAsync(pipe.Session);
            Assert.Equal(finished, log.Run(Quest)!.Done.Count);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Broom));
            Assert.False(log.Finished(Quest));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Legacy_premature_sweep_cannot_report_until_the_real_fight_win_is_present()
    {
        Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map, "ValoniaSawdustGate");
            using var scope = SessionContext.Push(pipe.Session);
            var log = Journal(pipe.Session, legacyComplete:true);
            EquipBroom();
            await QuestEngine.OnTalkingToAsync(pipe.Session, 6806);
            Assert.False(log.ObjectiveDone(Report));
            async Task ReportReply()
            {
                pipe.Session.State.OpenDialogueNpcId=6806;
                pipe.Session.State.OpenDialogueMapId=Map;
                pipe.Session.State.OpenDialogueMessage=51243;
                await NpcHandler.ReplyAsync(pipe.Session,new(68797));
            }
            await ReportReply();
            Assert.False(log.ObjectiveDone(Report));
            Assert.True(log.ObjectiveDone(Sweep)); // no reset of previously stored progress
            var pendingFight=NpcFights.ForElement(Map, GuardedPile, pipe.Session.State.ElementsUsed.Contains);
            Assert.NotNull(pendingFight);
            Assert.True(pendingFight!.BeforeQuest);
            pipe.Session.State.ElementsUsed.Add(WinMark);
            DatabaseManager.RememberElement(Character,WinMark);
            Assert.Null(NpcFights.ForElement(Map, GuardedPile, pipe.Session.State.ElementsUsed.Contains));
            await ReportReply();
            Assert.True(log.ObjectiveDone(Report));
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        foreach (int quest in FollowedQuests.Of(Character)) FollowedQuests.Unfollow(Character,quest);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText="DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c",Character);cmd.ExecuteNonQuery();
    }
}
