using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// RECONSTRUCTED_SERVER_BEHAVIOR: keeping the forged amulet is inferred from its
/// later presentation in quest 2477. Its native effects and criterion are unchanged.
/// These are isolated handler tests, not evidence of a native client quest replay.
/// </summary>
[Collection("MapManager")]
public sealed class ValoniaNascheriteAmuletTests
{
    private const int Amulet = 27618, Pickaxe = 27619, Alteration = 82, Quest = 2472, Step = 3130;
    private const long Account = 8_906_247_201, Map = 223085059;

    private static DatabaseManager.ItemEffectData Effect(int id, int dice = 0, int side = 0, int value = 0)
        => new() { EffectId = id, DiceNum = dice, DiceSide = side, Value = value };

    [Fact]
    public void The_reconstruction_keeps_the_native_effects_and_is_limited_to_the_exact_amulet()
    {
        var native = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(Amulet));
        Assert.Equal(2, native.Count);
        Assert.True(BonusItemHandler.KeepsNascheriteAmulet(Amulet, native));
        Assert.False(BonusItemHandler.KeepsItself(native, Amulet));
        Assert.False(BonusItemHandler.GivesAlterations(native, Amulet));
        Assert.Equal(new[] { (Pickaxe, 1) }, BonusItemHandler.GivenItems(native, Amulet));
        Assert.Equal("Qa=2472&Qo>18716&HA!82&PO!27639&PO!27640&PO!27641&PO!27642",
                     DatabaseManager.GetItemTemplateCriterion(Amulet));
        Assert.True(BonusItemHandler.KeepsNascheriteAmulet(Amulet, Enumerable.Reverse(native).ToArray()));
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(Pickaxe, native));
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(Amulet, new[] { Effect(2892, 83), Effect(193, Pickaxe) }));
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(Amulet, new[] { Effect(2892, Alteration), Effect(193, Amulet) }));
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(Amulet, new[] { Effect(2892, Alteration), Effect(193, Pickaxe, 2) }));
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(Amulet, native.Concat(new[] { Effect(192, Amulet) }).ToArray()));
        var relic = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(9544));
        Assert.NotEmpty(relic);
        Assert.False(BonusItemHandler.KeepsNascheriteAmulet(9544, relic));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Native_use_retains_the_same_stack_blocks_repeated_use_and_allows_retry_after_a_lost_fight(int quantity)
    {
        long character = Create();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, character, Map, "AmuletCycle");
            using var scope = SessionContext.Push(pipe.Session);
            SetJournal(pipe.Session, ready: true);
            long uid = Add(character, Amulet, quantity);
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            AssertStack(character, uid, Amulet, quantity);
            Assert.True(Alterations.Has(character, Alteration));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Pickaxe));

            // HA!82 is the native immediate repeat guard; no special test bypass.
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            AssertStack(character, uid, Amulet, quantity);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, Pickaxe));
            Assert.Single(Alterations.Of(character), a => a.Id == Alteration);

            // Use the ordinary alteration lifecycle. The synthetic fight result is a unit
            // fixture only, and is never represented as a native player fight.
            var (_, spent) = Alterations.CountFight(character, won: false);
            Assert.Contains(spent, a => a.Id == Alteration);
            Assert.False(Alterations.Has(character, Alteration));
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            AssertStack(character, uid, Amulet, quantity);
            Assert.True(Alterations.Has(character, Alteration));
            // Preserve effect 193 as exported, including a second legitimate pickaxe.
            Assert.Equal(2, Equipment.HowMany(pipe.Session, Pickaxe));
        }
        finally { Clean(character); }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(27639, true)]
    [InlineData(27640, true)]
    [InlineData(27641, true)]
    [InlineData(27642, true)]
    public async Task The_native_quest_and_disguise_guards_still_refuse_without_granting(int disguise, bool active)
    {
        long character = Create();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, character, Map, "AmuletRefusal");
            using var scope = SessionContext.Push(pipe.Session);
            SetJournal(pipe.Session, ready: disguise != 0, active: active);
            long uid = Add(character, Amulet, 1);
            if (disguise != 0) Add(character, disguise, 1); // Bag possession is enough for native PO!.
            await ItemUseHandler.UseAsync(pipe.Session, new(checked((int)uid)));
            AssertStack(character, uid, Amulet, 1);
            Assert.False(Alterations.Has(character, Alteration));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, Pickaxe));
        }
        finally { Clean(character); }
    }

    [Fact]
    public async Task A_stale_amulet_reference_cannot_grant_anything_after_its_uid_is_removed()
    {
        long character = Create();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account, character, Map, "AmuletStaleUid");
            using var scope = SessionContext.Push(pipe.Session);
            SetJournal(pipe.Session, ready: true);
            long uid = Add(character, Amulet, 1);
            var stale = Equipment.ByUid(pipe.Session, uid)!;
            Assert.True(DatabaseManager.DestroyCharacterItem(character, uid, 1));
            Equipment.Remove(pipe.Session, uid, 1);
            Assert.True(await BonusItemHandler.TryUseAsync(pipe.Session, stale));
            Assert.Null(Equipment.ByUid(pipe.Session, uid));
            Assert.False(Alterations.Has(character, Alteration));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, Pickaxe));
        }
        finally { Clean(character); }
    }

    private static long Create()
    {
        // The runner must use its copied fixture databases before module initialization,
        // as with every handler test. No test may silently run against Source or Live.
        string root = Path.GetFullPath(Paths.Root);
        Assert.True(File.Exists(Path.Combine(root, ".jondo-root")));
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "bases", "world.db")), Path.GetFullPath(Paths.WorldDb));
        Assert.Equal(Path.GetFullPath(Path.Combine(root, "bases", "auth.db")), Path.GetFullPath(Paths.AuthDb));
        Assert.False(root.TrimEnd(Path.DirectorySeparatorChar).Equals(@"D:\DofusInfinite\Source", StringComparison.OrdinalIgnoreCase));
        Assert.False(root.TrimEnd(Path.DirectorySeparatorChar).Equals(@"D:\DofusInfinite\Dofus\Server", StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load();
        Assert.NotNull(QuestEngine.Book?.Of(Quest));
        Assert.NotNull(AlterationCatalogue.Of(Alteration));
        long character = DatabaseManager.CreateCharacter(Account, 1, "Nascherite-Amulet", 4, 0, 1,
            new long[] { -1, -1, -1, -1, -1 }, Map, 315, 0, 0, Array.Empty<(int, int)>());
        Assert.True(character > 0);
        return character;
    }

    private static void SetJournal(GameSession session, bool ready, bool active = true)
    {
        session.State.CharacterLevel = 200;
        var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
        session.State.Quests = log;
        if (active) log.Restore(Quest, Step, ready ? "18712,18713,18715,18716" : "18712,18713,18715", false);
    }

    private static long Add(long character, int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, character, template, quantity, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, Equipment.Bag, "");
        return uid;
    }

    private static void AssertStack(long character, long uid, int template, int quantity)
    {
        var held = Equipment.ByUid(SessionContext.Current, uid);
        Assert.NotNull(held);
        Assert.Equal((template, quantity, Equipment.Bag), (held!.Template, held.Quantity, held.Position));
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Gid,Quantity,Position FROM CharacterItems WHERE CharacterId=$c AND Uid=$u";
        command.Parameters.AddWithValue("$c", character); command.Parameters.AddWithValue("$u", uid);
        using var reader = command.ExecuteReader(); Assert.True(reader.Read());
        Assert.Equal((template, quantity, Equipment.Bag), (reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2)));
        Assert.False(reader.Read());
    }

    private static void Clean(long character)
    {
        Alterations.Lose(character, Alteration); Alterations.Forget(character);
        DatabaseManager.DeleteCharacter(character, Account);
    }
}
