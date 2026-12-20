using System.Reflection;
using System.Text.Json;
using Jondo.Unity.Launcher;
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

namespace Jondo.Unity.Tests.Quests;

/// <summary>Real selectors and FightEndedAsync, against a separate QA database and fixture character.</summary>
[Collection(ReplacedServerTables.Name)]
public sealed class ValoniaNascheriteGuardTests
{
    private const long Character = 8_906_247_101, Training = 225968645, House = 225968899;
    private const int Quest = 2471, Step = 3128, Duel = 18704, BeforeDuel = 18703, Stove = 529206;
    private static readonly PropertyInfo BindingProperty = typeof(QuestEngine).GetProperty(nameof(QuestEngine.Bindings), BindingFlags.Static | BindingFlags.Public)!;
    private static readonly FieldInfo FightsField = typeof(NpcFights).GetField("_fights", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static void Initialize()
    {
        // As with TestDatabases, the runner supplies an isolated emulator root before
        // module initialization. Verify that neither database falls back to another root.
        string root = Path.GetFullPath(Paths.Root);
        Assert.True(File.Exists(Path.Combine(root, ".jondo-root")));
        Assert.True(string.Equals(Path.GetFullPath(Path.Combine(root, "bases", "world.db")),
                                  Path.GetFullPath(Paths.WorldDb), StringComparison.OrdinalIgnoreCase));
        Assert.True(string.Equals(Path.GetFullPath(Path.Combine(root, "bases", "auth.db")),
                                  Path.GetFullPath(Paths.AuthDb), StringComparison.OrdinalIgnoreCase));
        Assert.True(File.Exists(Paths.WorldDb));
        DatabaseManager.EnsureProgressionTables();
        QuestEngine.Load(); QuestEngine.ReloadContent();
        Clean();
    }

    [Fact]
    public async Task Exact_active_Flamiche_is_required_by_all_real_encounter_selectors()
    {
        Initialize();
        var previous = FightsField.GetValue(null);
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, House, "FlamicheGuard");
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            p.Session.State.Breed = 7;
            using var doc = JsonDocument.Parse("""
                { "map":225968899, "element":529206, "beforeQuest":true,
                  "activeSpell":350, "criterion":"PT=350", "monsters":[{"id":7282,"grade":1}] }
                """);
            var element = NpcFights.Parse(doc.RootElement);
            Assert.Equal(350, element.ActiveSpell);
            var npc = new NpcFights.Fight { MapId=House, NpcId=6842, Reply=1, ActiveSpell=350 };
            var entry = new NpcFights.Fight { MapId=House, OnEnter=true, ActiveSpell=350 };
            FightsField.SetValue(null, new List<NpcFights.Fight> { element, npc, entry });
            Assert.Null(NpcFights.ForElement(House, Stove, _ => false));
            Assert.Null(NpcFights.For(6842, House, 1));
            Assert.Null(NpcFights.ForEntry(House, _ => false));
            Assert.Null(NpcFights.EntryAmong(new[] { entry }, House, _ => false, _ => true));

            var pair = SpellTable.CommonPairOf(350);
            Assert.NotNull(pair);
            Assert.True(pair!.Holds(350));
            int other = pair.Base == 350 ? pair.Variant : pair.Base;
            Assert.NotEqual(350, other);
            Assert.True(LearnedSpells.Learn(Character, 350));
            Assert.True(SpellChoices.Choose(other));
            Assert.True(PlayerCriteria.Met("PT=350", House)); // knowing the pair is intentionally broader
            Assert.Null(NpcFights.ForElement(House, Stove, _ => false));
            Assert.Null(NpcFights.For(6842, House, 1));
            Assert.Null(NpcFights.ForEntry(House, _ => false));

            Assert.True(SpellChoices.Choose(350));
            Assert.Same(element, NpcFights.ForElement(House, Stove, _ => false));
            Assert.Same(npc, NpcFights.For(6842, House, 1));
            Assert.Same(entry, NpcFights.ForEntry(House, _ => false));
            Assert.Same(entry, NpcFights.EntryAmong(new[] { entry }, House, _ => false, _ => true, spell => spell == 350));
            // Old encounter rows do not acquire a spell requirement by default.
            FightsField.SetValue(null, new List<NpcFights.Fight> { new() { MapId=House, ElementId=Stove } });
            Assert.True(SpellChoices.Choose(other));
            Assert.NotNull(NpcFights.ForElement(House, Stove, _ => false));
        }
        finally { FightsField.SetValue(null, previous); Clean(); }
    }

    [Theory]
    [InlineData("ordinary-defeat")]
    [InlineData("state-without-row")]
    [InlineData("missing-mani")]
    [InlineData("foreign-state-owner")]
    [InlineData("foreign-mani-owner")]
    [InlineData("split-teachers")]
    [InlineData("summoned-teacher")]
    [InlineData("wrong-spell")]
    [InlineData("wrong-grade")]
    [InlineData("pending-state")]
    [InlineData("disabled-state")]
    [InlineData("wrong-summon")]
    [InlineData("alive-player")]
    [InlineData("other-player")]
    [InlineData("wrong-map")]
    [InlineData("soul-stone")]
    [InlineData("missing-instruction")]
    [InlineData("victory")]
    public async Task Incomplete_or_misattributed_phase_cannot_credit_the_duel(string defect)
    {
        Initialize();
        var previous = QuestEngine.Bindings;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Training, "NascheriteGuard");
            using var scope = SessionContext.Push(p.Session);
            InstallDuelBinding();
            var log = Journal(p.Session, defect != "missing-instruction");
            var fight = PhaseFixture(defect == "wrong-map" ? Training + 1 : Training);
            var player = fight.Azul.Single();
            var teacher = fight.Rojo.Single(f => f.MonsterId == 7229);
            var mani = fight.Rojo.Single(f => f.MonsterId == 7263);
            var mark = player.Buffs.Puestos.Single();
            switch (defect)
            {
                case "ordinary-defeat": player.Buffs.Vaciar(); fight.Rojo.Remove(mani); break;
                case "state-without-row": player.Buffs.Vaciar(); player.Buffs.PonerEstado(3661); break;
                case "missing-mani": fight.Rojo.Remove(mani); break;
                case "foreign-state-owner": mark.Quien = player.Id; break;
                case "foreign-mani-owner": mani.Invocador = player.Id; break;
                case "split-teachers":
                    fight.AddMonster(new Fighter { Id=-3, MonsterId=7229, IsMonster=true, CurrentHP=100, MaxHP=100 });
                    mani.Invocador = -3; break;
                case "summoned-teacher": teacher.Invocador = -9; break;
                case "wrong-spell": mark.HechizoOrigen = 24482; break;
                case "wrong-grade": mark.NivelOrigen = 1; break;
                case "pending-state": mark.Pendiente = true; break;
                case "disabled-state":
                    player.Buffs.Poner(new Buff { EffectId=952, Estado=3661, CaducaEnRonda=-1 }, fight.SiguienteEmbrujo); break;
                case "wrong-summon": mani.MonsterId = 7262; break;
                case "alive-player": player.CurrentHP = 1; break;
                case "other-player": fight.AddPlayer(new Fighter { Id=Character+1, MaxHP=100, CurrentHP=0 }); break;
                case "soul-stone": fight.SoulStoneFight = true; break;
                case "victory": player.CurrentHP=100; teacher.CurrentHP=0; mani.CurrentHP=0; break;
            }
            string before = QuestLog.Pack(log.Run(Quest)!);
            await QuestWatcher.FightEndedAsync(p.Session, fight, won: defect == "victory");
            Assert.False(log.ObjectiveDone(Duel));
            Assert.Equal(before, QuestLog.Pack(log.Run(Quest)!));
        }
        finally { BindingProperty.SetValue(null, previous); Clean(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Attributed_phase_defeat_credits_once_and_survives_reconnect(bool deadMani)
    {
        Initialize();
        var previous = QuestEngine.Bindings;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Training, "NascheriteGuard");
            using var scope = SessionContext.Push(p.Session);
            InstallDuelBinding();
            var log = Journal(p.Session);
            var fight = PhaseFixture(Training);
            if (deadMani)
            {
                var mani = fight.Rojo.Single(f => f.MonsterId == 7263);
                mani.CurrentHP=0; fight.Rojo.Remove(mani); fight.Muertos.Add(mani);
            }
            await QuestWatcher.FightEndedAsync(p.Session, fight, won:false);
            Assert.True(log.ObjectiveDone(Duel));
            Assert.False(log.ObjectiveDone(18705));
            Assert.False(log.Finished(Quest));
            string after = QuestLog.Pack(log.Run(Quest)!);
            await QuestWatcher.FightEndedAsync(p.Session, fight, won:false);
            Assert.Equal(after, QuestLog.Pack(log.Run(Quest)!));
            QuestEngine.LoadFrom(Character);
            Assert.Equal(after, QuestLog.Pack(QuestEngine.Log!.Run(Quest)!));
        }
        finally { BindingProperty.SetValue(null, previous); Clean(); }
    }

    [Fact]
    public async Task Native_24483_grade_two_produces_the_required_player_state_and_owned_Mani()
    {
        Initialize();
        var previous = QuestEngine.Bindings;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Training, "NascheriteNativePhase");
            using var scope = SessionContext.Push(p.Session);
            InstallDuelBinding();
            var log = Journal(p.Session);
            var fight = new FightInstance(Character, Training);
            var player = new Fighter { Id=Character, Level=200, MaxHP=40, CurrentHP=40 };
            var teacher = new Fighter { Id=-1, MonsterId=7229, IsMonster=true, Level=190, MaxHP=10000, CurrentHP=1 };
            fight.AddPlayer(player); fight.AddMonster(teacher);
            player.CellId=300; teacher.CellId=315;
            Assert.NotEmpty(SpellEffects.De(24483, 2));
            await FightHandler.AplicarEfectosAsync(null, fight, teacher, 24483, 2, null, EffectEngine.AlLanzar, teacher.CellId);
            Assert.True(player.Buffs.TieneEstado(3661));
            var mark = Assert.Single(player.Buffs.Puestos, b => b.Estado == 3661 && b.EffectId == 950);
            Assert.Equal(teacher.Id, mark.Quien);
            Assert.Equal(24483, mark.HechizoOrigen);
            Assert.Equal(2, mark.NivelOrigen);
            var mani = Assert.Single(fight.Rojo, f => f.MonsterId == 7263 && f.Invocador == teacher.Id);
            // Go through native bare-handed damage, triggers and the real death dispatcher.
            // No assignment of zero HP and no replacement of the player's native state.
            for (int blows=0; player.IsAlive && blows<8; blows++)
                await FightHandler.HurtAsync(null, fight, mani, 0, 1, player, player.CellId);
            Assert.False(player.IsAlive);
            Assert.Contains(player, fight.Muertos);
            Assert.True(player.Buffs.TieneEstado(3661));
            Assert.Contains(player.Buffs.Puestos, b => b == mark && b.Dispellable == 3 && b.CaducaEnRonda == -1);
            await QuestWatcher.FightEndedAsync(p.Session, fight, won:false);
            Assert.True(log.ObjectiveDone(Duel));
        }
        finally { BindingProperty.SetValue(null, previous); Clean(); }
    }

    [Fact]
    public async Task Stove_encounter_still_closes_on_its_ordinary_defeat()
    {
        Initialize();
        var previous = QuestEngine.Bindings;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, House, "StoveOutcome");
            using var scope = SessionContext.Push(p.Session);
            var bindings = new QuestBindingBook();
            bindings.Add(new QuestBinding { QuestId=Quest, ObjectiveId=18698, Kind=QuestBindingKind.Beat,
                MonsterId=7282, MapId=House, OrDefeat=true, AfterObjectives=new[] { 18697 } });
            BindingProperty.SetValue(null, bindings);
            var log = new QuestLog(QuestEngine.Book!, () => 200, () => House);
            p.Session.State.Quests=log;
            log.Restore(Quest, Step, "18694,18695,18696,18697", false);
            var fight = new FightInstance(Character, House);
            fight.AddPlayer(new Fighter { Id=Character, MaxHP=100, CurrentHP=0 });
            fight.AddMonster(new Fighter { Id=-1, MonsterId=7282, IsMonster=true, MaxHP=100, CurrentHP=100 });
            await QuestWatcher.FightEndedAsync(p.Session, fight, won:false);
            Assert.True(log.ObjectiveDone(18698));
            Assert.False(log.ObjectiveDone(Duel));
        }
        finally { BindingProperty.SetValue(null, previous); Clean(); }
    }

    private static void InstallDuelBinding()
    {
        var bindings = new QuestBindingBook();
        bindings.Add(new QuestBinding { QuestId=Quest, ObjectiveId=Duel, Kind=QuestBindingKind.Beat,
            MonsterId=7229, MapId=Training, Lost=true, Alone=true, AfterObjectives=new[] { BeforeDuel } });
        BindingProperty.SetValue(null, bindings);
    }

    private static QuestLog Journal(GameSession session, bool instructed=true)
    {
        session.State.CharacterLevel=200;
        var log = new QuestLog(QuestEngine.Book!, () => 200, () => session.State.MapId);
        session.State.Quests=log;
        var previous = QuestEngine.Book!.Step(Step)!.Objectives.TakeWhile(o => o.Id != Duel)
            .Where(o => instructed || o.Id != BeforeDuel).Select(o => o.Id);
        log.Restore(Quest, Step, string.Join(",", previous), false);
        return log;
    }

    private static FightInstance PhaseFixture(long map)
    {
        var f = new FightInstance(Character, map);
        var p = new Fighter { Id=Character, MaxHP=1000, CurrentHP=0, Level=200 };
        var n = new Fighter { Id=-1, MonsterId=7229, IsMonster=true, MaxHP=10000, CurrentHP=1, Level=190 };
        f.AddPlayer(p); f.AddMonster(n);
        f.AddMonster(new Fighter { Id=-2, MonsterId=7263, IsMonster=true, Invocador=n.Id, MaxHP=100000, CurrentHP=100000 });
        p.Buffs.Poner(new Buff { EffectId=950, Estado=3661, HechizoOrigen=24483, NivelOrigen=2,
            Quien=n.Id, CaducaEnRonda=-1, Dispellable=3 }, f.SiguienteEmbrujo);
        p.Buffs.PonerEstado(3661);
        return f;
    }

    private static void Clean()
    {
        LearnedSpells.Forget(Character);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        foreach (var table in new[] { "CharacterQuests", "CharacterSpellChoices", "CharacterLearnedSpells", "CharacterElements" })
        {
            using var exists = db.CreateCommand();
            exists.CommandText="SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$t";
            exists.Parameters.AddWithValue("$t", table);
            if (Convert.ToInt64(exists.ExecuteScalar()) == 0) continue;
            using var cmd = db.CreateCommand(); cmd.CommandText=$"DELETE FROM {table} WHERE CharacterId=$c";
            cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
        }
    }
}
