using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«La dernière pierre» (1782): the elements that ask something of whoever presses them.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class LastStoneTests
{
    const long Character = 8_900_178_202;
    const int Quest = 1782, Step = 2419, Miner = 24;
    const long Mallets = 139724802, Workshop = 88606724;
    const int IopMallet = 537622, Grindstone = 509446, Stone = 18241;
    const string ToTheMallet = "11467,11466,11468,11469,11470,11471,11472,11473,11474,11475,11695,11476,11477,11478,11479,11480,11481,11482";
    const string ToTheGrindstone = ToTheMallet + ",11484,11485,11486,11487,11488,11489,11490,11491,11492,11493,11494,11495,11496";

    static readonly (int Item, int Count)[] Components =
    {
        (18234, 5), (18235, 5), (18236, 5), (18237, 5), (18238, 1), (18240, 1), (31521, 25), (12743, 5), (12734, 5),
    };

    [Fact]
    public async Task The_Iop_mallet_only_rings_for_more_than_600_strength()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Mallets);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, ToTheMallet, finished: false);

            p.Session.State.StatStrength = 600;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session, Mallets, IopMallet));
            Assert.False(log.ObjectiveDone(11484));
            var said = await p.NextEvent<Game.TextInformationEvent>();
            Assert.Equal(Game.TextInformationType.TextInformationMessage, said.MessageType);
            Assert.Equal(706, said.MessageId);

            p.Session.State.StatStrength = 601;
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session, Mallets, IopMallet));
            Assert.True(log.ObjectiveDone(11484));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task The_grindstone_takes_every_component_from_a_miner_and_gives_the_stone()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Workshop);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, ToTheGrindstone, finished: false);
            foreach (var (item, count) in Components) Add(item, count);

            // Handled: the same element is a miner's workshop, which must not open after the refusal.
            SetMiner(p, 19);
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session, Workshop, Grindstone));
            var said = await p.NextEvent<Game.TextInformationEvent>();
            Assert.Equal(Game.TextInformationType.TextInformationError, said.MessageType);
            Assert.Equal(InfoMessages.JobLevelTooLow, said.MessageId);
            Assert.All(Components, c => Assert.Equal(c.Count, Equipment.HowMany(p.Session, c.Item)));

            SetMiner(p, 20);
            await Equipment.TakeAsync(p.Session, 18240, 1);
            Assert.False(await QuestEngine.OnInteractiveUsedAsync(p.Session, Workshop, Grindstone));
            Assert.Equal(0, Equipment.HowMany(p.Session, Stone));
            Assert.Equal(25, Equipment.HowMany(p.Session, 31521));

            Add(18240, 1);
            Assert.True(await QuestEngine.OnInteractiveUsedAsync(p.Session, Workshop, Grindstone));
            Assert.True(log.ObjectiveDone(11498));
            Assert.Equal(1, Equipment.HowMany(p.Session, Stone));
            Assert.All(Components, c => Assert.Equal(0, Equipment.HowMany(p.Session, c.Item)));
        }
        finally { Clean(); }
    }

    /// <summary>The errands that follow the council are open side by side, each chain in its own order.</summary>
    [Fact]
    public async Task The_components_wait_for_nobody_and_the_machine_waits_for_the_Bworker()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Mallets);
            using var scope = SessionContext.Push(p.Session);
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "11467,11466,11468,11469", finished: false);
            foreach (int open in new[] { 11470, 11493, 11494, 11495, 11496 }) Assert.False(QuestEngine.NotYetRevealed(open), $"{open}");
            foreach (int shut in new[] { 11471, 11476, 11480, 11489, 11481, 11488, 11498, 11499 }) Assert.True(QuestEngine.NotYetRevealed(shut), $"{shut}");
            log.Restore(Quest, Step, "11467,11466,11468,11469,11470,11471,11472,11473,11474,11475,11695,11476,11477,11478,11479", finished: false);
            foreach (int open in new[] { 11480, 11489, 11490, 11491, 11492, 11493 }) Assert.False(QuestEngine.NotYetRevealed(open), $"{open}");
            foreach (int shut in new[] { 11481, 11482, 11484, 11488, 11498 }) Assert.True(QuestEngine.NotYetRevealed(shut), $"{shut}");
        }
        finally { Clean(); }
    }

    static void SetMiner(ClientPipe p, int level)
        => p.Session.State.Jobs[Miner] = new() { JobId = Miner, Experience = JobExperience.Floor(level) };

    static void Add(int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, Equipment.Bag, "");
    }

    static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
