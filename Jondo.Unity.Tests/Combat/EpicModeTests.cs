using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

/// <summary>The Epic server's rules, on the world database: who dies, what is lost and kept, and the way back up.</summary>
[Collection("guild raids")]
public sealed class EpicModeTests : IDisposable
{
    private const long Account = 8_996_100;
    private const long Map = 191105026;
    private static readonly GameCodec Codec = new();
    private readonly List<(long Id, long Account)> _made = [];
    private readonly List<GameSession> _sessions = [];

    private static void Use(EpicSettings epic) => ServerSettings.UseForTests(new ServerSettings { EpicServer = epic, StartingScrollStats = 25 });

    public EpicModeTests() => Use(new() { Enabled = true });

    public void Dispose()
    {
        ServerSettings.UseForTests(new ServerSettings());
        foreach (var session in _sessions) SessionRegistry.Unregister(session);
        foreach (var (id, account) in _made)
        {
            DatabaseManager.DeleteCharacter(id, account);
            EpicMode.Forget(id);
        }
    }

    private long Make(int level = 60, long account = Account, params (int, int)[] items)
    {
        string name = "Epic-" + string.Concat(Guid.NewGuid().ToString("N")[..8].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));
        long id = DatabaseManager.CreateCharacter(account, EpicSettings.ClientServerId, name, 5, 0, 1, [-1, -1, -1, -1, -1], Map, level, 5000, 100, items);
        Assert.True(id > 0);
        _made.Add((id, account));
        return id;
    }

    private (GameSession Session, List<GamePayload> Sent) Enter(long id, long account = Account)
    {
        var sent = new List<GamePayload>();
        var session = new GameSession(Codec, packet => { sent.Add(Codec.Decode(packet).Content); return Task.CompletedTask; });
        session.BindAccount(account, EpicSettings.ClientServerId);
        using (SessionContext.Push(session)) Assert.True(DatabaseManager.LoadCharacter(id));
        session.EnterWorld();
        Assert.True(SessionRegistry.Register(session));
        _sessions.Add(session);
        return (session, sent);
    }

    private static FightInstance Lost(long loser, FightRules? rules = null, long fightId = 8_996_001)
    {
        var fight = new FightInstance(fightId, Map) { Reglas = rules ?? FightRules.ContraMonstruos };
        fight.AddPlayer(new Fighter { Id = loser, Breed = 5, Level = 60, MaxHP = 100, CurrentHP = 0 });
        fight.AddOpponent(new Fighter { Id = -1, IsMonster = true, MonsterId = 31, Level = 60, MaxHP = 100, CurrentHP = 100 });
        return fight;
    }

    private static object? Scalar(string sql, long id)
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", id);
        return command.ExecuteScalar();
    }

    private static long Count(string table, long id) => (long)Scalar($"SELECT COUNT(*) FROM {table} WHERE CharacterId = $c;", id)!;

    // ─── 1. Who dies ─────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Losing_to_monsters_kills_for_good_and_once()
    {
        long id = Make();
        var fight = Lost(id);
        await EpicMode.FightEndedAsync(fight);
        await EpicMode.FightEndedAsync(fight);
        Assert.Equal(new EpicMode.Record(1, 60, true), EpicMode.Of(id));
        // And it is in the base, not only in memory.
        EpicMode.Forget(id);
        Assert.Equal(new EpicMode.Record(1, 60, true), EpicMode.Of(id));
    }

    /// <summary>
    /// He fell, the hero he plays still stands, and he gives the fight up from the character screen: with
    /// nobody left to play it the fight is dropped, and never comes to an end that would settle them.
    /// </summary>
    [Theory, InlineData(0), InlineData(40)]
    public async Task Giving_up_from_the_character_screen_is_no_way_out(int life)
    {
        long id = Make(), hero = Make();
        var fight = Lost(id);
        fight.Buscar(id)!.CurrentHP = life;
        fight.AddPlayer(new Fighter { Id = hero, Breed = 5, Level = 60, MaxHP = 100, CurrentHP = 50, DrivenBy = id });
        fight.StartFight();
        var (session, _) = Enter(id);
        using (SessionContext.Push(session)) await FightHandler.AbandonFromOutsideAsync(fight, id);
        Assert.True(EpicMode.IsDead(id));
        Assert.True(EpicMode.IsDead(hero));
    }

    [Fact]
    public async Task Whoever_is_back_in_the_world_when_his_side_loses_is_told_at_once()
    {
        long id = Make();
        var (session, _) = Enter(id);
        await EpicMode.FightEndedAsync(Lost(id));
        Assert.Equal(id, session.State.GameOverSentTo);
    }

    [Fact]
    public async Task A_winner_lives_even_if_he_fell()
    {
        long fallen = Make(), standing = Make();
        var fight = Lost(fallen);
        fight.AddPlayer(new Fighter { Id = standing, Breed = 5, Level = 60, MaxHP = 100, CurrentHP = 10 });
        fight.Rojo[0].CurrentHP = 0;
        await EpicMode.FightEndedAsync(fight);
        Assert.False(EpicMode.IsDead(fallen));
        Assert.False(EpicMode.IsDead(standing));
    }

    public static TheoryData<string> Harmless => ["duel", "koliseo", "aggression", "prism", "collector", "training"];

    /// <summary>Koliseo, alliance war, an alignment's aggression and a challenge take nobody's life.</summary>
    [Theory, MemberData(nameof(Harmless))]
    public async Task No_other_fight_kills(string kind)
    {
        long id = Make();
        var rules = kind switch
        {
            "duel" => FightRules.Desafio, "koliseo" => FightRules.Koliseo, "aggression" => FightRules.Agresion,
            "prism" => FightRules.ContraPrisma, "collector" => FightRules.ContraRecaudador, _ => FightRules.Entrenamiento,
        };
        await EpicMode.FightEndedAsync(Lost(id, rules));
        Assert.False(EpicMode.IsDead(id));
    }

    [Theory]
    [InlineData(true, false, false, true)]     // an ordinary fight
    [InlineData(true, true, false, false)]     // a tactical one, spared by default
    [InlineData(true, true, true, true)]
    [InlineData(false, false, true, false)]    // no permanent death at all
    public void The_settings_say_which_defeats_are_final(bool death, bool tactical, bool tacticalDeath, bool lethal)
    {
        Use(new() { Enabled = true, PermanentDeath = death, TacticalFightDeath = tacticalDeath });
        var fight = Lost(1);
        // Most tactical fights cost nothing to lose: their own switch decides all the same.
        fight.Tactical = fight.DefeatFree = tactical;
        Assert.Equal(lethal, EpicMode.IsLethal(fight));
        Use(new());
        Assert.False(EpicMode.IsLethal(fight));
    }

    /// <summary>Whoever fights as somebody else is still the one who dies.</summary>
    [Fact]
    public async Task An_incarnation_dies_in_a_lethal_tactical_fight()
    {
        Use(new() { Enabled = true, TacticalFightDeath = true });
        long id = Make();
        var fight = Lost(id);
        fight.Tactical = true;
        fight.Azul[0].IncarnatedMonster = 3985;
        await EpicMode.FightEndedAsync(fight);
        Assert.True(EpicMode.IsDead(id));
    }

    /// <summary>The tactical fights are those played as somebody else, and no other.</summary>
    [Fact]
    public void The_quests_tactical_fights_are_those_played_as_somebody_else()
    {
        Assert.All(new long[] { 32671, 25995, 40942, 80203 },
            reply => Assert.Contains(NpcFights.Loaded, f => f.Reply == reply && f.Tactical));
        Assert.All(new long[] { 68125, 40210, 40228, 40253, 39918 },
            reply => Assert.All(NpcFights.Loaded.Where(f => f.Reply == reply), f => Assert.False(f.Tactical)));
    }

    /// <summary>A fight a quest means to be lost takes no life, whatever the settings.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void A_fight_meant_to_be_lost_never_kills(long loseMap, int loseMarks)
    {
        Use(new() { Enabled = true, TacticalFightDeath = true });
        var fight = Lost(1);
        fight.Tactical = true;
        Assert.True(EpicMode.IsLethal(fight));
        fight.LoseMapId = loseMap;
        fight.LoseMarks = loseMarks;
        Assert.False(EpicMode.IsLethal(fight));
    }

    [Fact]
    public async Task Everybody_is_told_of_a_death_with_level_and_achievement_points()
    {
        long id = Make(), other = Make(10, Account + 1);
        var (_, heard) = Enter(other, Account + 1);
        await EpicMode.FightEndedAsync(Lost(id));
        var said = Assert.Single(heard.OfType<TextInformationEvent>());
        Assert.Equal((TextInformationType.TextInformationMessage, InfoMessages.CharacterDiedForGood), (said.MessageType, said.MessageId));
        Assert.Equal([DatabaseManager.GetCharacterById(id)!.Name, id.ToString(), "60",
            (MapManager.GetMapInfo(Map)?.SubAreaId ?? 0).ToString(), "0"], said.Parameters);
    }

    [Fact]
    public void The_koliseo_pays_no_experience()
    {
        long id = Make(200);
        Enter(id);
        // One fight each time: what a fight pays is planned once.
        FightHandler.Reward Paid(long fightId)
        {
            var fight = Lost(8_996_990, FightRules.Koliseo, fightId);
            fight.KoliseoMode = 1;
            fight.AddPlayer(new Fighter { Id = id, Breed = 5, Level = 200, MaxHP = 100, CurrentHP = 100 });
            fight.Rojo[0].CurrentHP = 0;
            FightHandler.PlanRewards(fight);
            return FightHandler.RewardOf(fight, id)!;
        }
        var epic = Paid(8_996_999);
        Assert.Equal(0, epic.Xp);
        Assert.True(epic.Kamas > 0);
        Use(new());
        Assert.True(Paid(8_996_998).Xp > 0);
    }

    // ─── 2. Gains ────────────────────────────────────────────────────────────────────────

    /// <summary>x3, x6 while catching up; the other characters of the account count only if the settings say so, and add.</summary>
    [Theory]
    [InlineData(false, 59, 2, 6)]
    [InlineData(false, 60, 1, 3)]
    [InlineData(true, 59, 4, 12)]     // two higher characters (x3) and the catching up (+1), over the x3
    [InlineData(true, 60, 3, 9)]
    public void Experience_multipliers(bool secondary, int level, int multiplier, int overall)
    {
        Use(new() { Enabled = true, SecondaryCharacterBonus = secondary });
        long id = Make();
        Assert.Equal(60, EpicMode.Die(id));
        Assert.True(EpicMode.RestartIfDead(id));
        var state = new SessionState { CharacterId = id, CharacterLevel = level, AccountLevels = new() { [1] = 180, [2] = 190 } };
        Assert.Equal(multiplier, SecondaryCharacters.Multiplier(state));
        Assert.Equal(overall * 100, ServerSettings.WithBonus(100, ServerSettings.Current.ExperienceBonusPercent) * multiplier);
    }

    [Fact]
    public void Jobs_and_drops_are_tripled_and_somebody_who_never_died_has_nothing_to_catch_up()
    {
        Assert.Equal(300, ServerSettings.WithBonus(100, ServerSettings.Current.JobExperienceBonusPercent));
        Assert.Equal(30, ServerSettings.ChanceWithBonus(10, ServerSettings.Current.DropBonusPercent));
        Assert.Equal(1, SecondaryCharacters.Multiplier(new SessionState { CharacterId = Make(1), CharacterLevel = 1, AccountLevels = new() { [1] = 200 } }));
    }

    // ─── 3. What is lost and what is kept ────────────────────────────────────────────────

    [Fact]
    public void Starting_again_takes_what_he_carries_and_leaves_the_rest()
    {
        long id = Make(60, Account, (39, 1), (44, 1));
        Energy.Set(id, 500);
        Assert.True(Count("CharacterItems", id) > 0);
        DatabaseManager.SaveAchievement(id, 423, claimed: true, 60);
        DatabaseManager.SaveAchievementCounter(id, "x", 1, 5);
        DatabaseManager.SaveQuestProgress(id, new DatabaseManager.QuestRow(489, 1, "", false));
        DatabaseManager.SaveQuestProgress(id, new DatabaseManager.QuestRow(1629, 1, "", true));   // the tutorial, done
        ZaapDiscoveries(id, Map);
        Scalar("CREATE TABLE IF NOT EXISTS CharacterJobs (CharacterId INTEGER, JobId INTEGER, Experience INTEGER, PRIMARY KEY (CharacterId, JobId)); " +
               "INSERT OR REPLACE INTO CharacterJobs (CharacterId, JobId, Experience) VALUES ($c, 28, 9999);", id);
        Scalar("INSERT OR REPLACE INTO HavenBagChest (CharacterId, Uid, Gid, Quantity) VALUES ($c, $c, 44, 7);", id);
        Scalar("INSERT INTO BankItems (Uid, AccountId, Gid, Quantity) VALUES ($c, " + Account + ", 44, 9);", id);
        Assert.Equal(2, Count("CharacterQuests", id));
        try
        {
            Assert.Equal(60, EpicMode.Die(id));
            // Nothing goes until he is picked again.
            Assert.True(Count("CharacterItems", id) > 0);

            var session = GameSession.SinSocket();
            session.BindAccount(Account, EpicSettings.ClientServerId);
            using (SessionContext.Push(session))
            {
                Assert.True(CharacterSelectionHandler.SelectCharacterOnServer(id, session));
                var state = session.State;
                Assert.Equal((1, 0L, 0L, 0), (state.CharacterLevel, state.Experience, state.Kamas, state.CharacterRemainingPoints));
                // Not the hundred it was made with, but what this server gives a new character.
                Assert.Equal(25, state.ScrolledStrength);
                // Before the statue, like a new one, with the tutorial to do again.
                Assert.Equal((CharacterCreationHandler.TutorialMap, CharacterCreationHandler.TutorialCell), (state.MapId, state.CellId));
                Jondo.Unity.Server.Managers.Quests.Load();
                Jondo.Unity.Server.Managers.Quests.LoadFrom(id);
                Assert.False(Jondo.Unity.Server.Managers.Quests.Log!.Finished(1629));
                Assert.Empty(state.GetInventoryCopy());
                // Nor is a bag filled for him the next time he comes in with it empty.
                Assert.True(CharacterSelectionHandler.SelectCharacterOnServer(id, session));
                Assert.Empty(state.GetInventoryCopy());
            }
            Assert.All(new[] { "CharacterItems", "CharacterQuests", "CharacterAchievements", "CharacterAchievementCounters" },
                table => Assert.Equal(0, Count(table, id)));
            Assert.Equal(9999L, Scalar("SELECT Experience FROM CharacterJobs WHERE CharacterId = $c;", id));
            Assert.Equal(7L, Scalar("SELECT Quantity FROM HavenBagChest WHERE CharacterId = $c;", id));
            Assert.Equal(9L, Scalar("SELECT Quantity FROM BankItems WHERE Uid = $c;", id));
            Assert.Equal(1, Count("CharacterZaapDiscoveries", id));
            Assert.Equal(DefeatPenalty.MaxEnergy, Energy.Of(id));
            Assert.Equal(new EpicMode.Record(1, 60, false), EpicMode.Of(id));
            // The second death counts, and the highest level stays the highest.
            Assert.Equal(1, EpicMode.Die(id));
            Assert.Equal(new EpicMode.Record(2, 60, true), EpicMode.Of(id));
        }
        finally
        {
            Scalar("DELETE FROM BankItems WHERE Uid = $c;", id);
            Scalar("DELETE FROM CharacterJobs WHERE CharacterId = $c;", id);
        }
    }

    /// <summary>The mode is turned off, he is played, and it is turned on again: he keeps what he has.</summary>
    [Fact]
    public void A_dead_character_played_with_the_mode_off_is_not_taken_back_to_his_death()
    {
        long id = Make(60, Account, (39, 1)), left = Make();
        EpicMode.Die(id);
        EpicMode.Die(left);
        var session = GameSession.SinSocket();
        session.BindAccount(Account, EpicSettings.ClientServerId);
        using var context = SessionContext.Push(session);
        Use(new());
        Assert.True(CharacterSelectionHandler.SelectCharacterOnServer(id, session));
        Use(new() { Enabled = true });
        Assert.Equal(new EpicMode.Record(1, 60, false), EpicMode.Of(id));
        Assert.True(CharacterSelectionHandler.SelectCharacterOnServer(id, session));
        Assert.Equal(60, session.State.CharacterLevel);
        Assert.NotEmpty(session.State.GetInventoryCopy());
        // Whoever nobody played meanwhile is as he was.
        Assert.True(EpicMode.IsDead(left));
    }

    private static void ZaapDiscoveries(long id, long map) => Scalar(
        "CREATE TABLE IF NOT EXISTS CharacterZaapDiscoveries (CharacterId INTEGER NOT NULL, MapId INTEGER NOT NULL, PRIMARY KEY (CharacterId, MapId)); " +
        "INSERT INTO CharacterZaapDiscoveries (CharacterId, MapId) VALUES ($c, " + map + ");", id);

    /// <summary>Another character of the account did it: on a classic server it shows for both, here for him alone.</summary>
    [Fact]
    public void Achievements_are_each_character_s_own()
    {
        Achievements.Load();
        long did = Make(), other = Make();
        DatabaseManager.SaveAchievement(did, 423, claimed: true, 60);
        bool Shows(long id)
        {
            using var context = SessionContext.Push(GameSession.SinSocket());
            Achievements.LoadFrom(id);
            return SessionContext.State.Achievements!.Has(423);
        }
        Assert.True(Shows(did));
        Assert.False(Shows(other));
        Use(new());
        Assert.True(Shows(other));
    }

    // ─── What the client is told ─────────────────────────────────────────────────────────

    [Fact]
    public async Task A_dead_character_gets_the_window_once_and_can_only_leave()
    {
        long id = Make();
        var (session, sent) = Enter(id);
        await EpicMode.TellDeadAsync(session);
        Assert.Empty(sent);
        Assert.False(EpicMode.Refuses(session, new CharacterRenameRequest("Someone")));

        EpicMode.Die(id);
        await EpicMode.TellDeadAsync(session);
        await EpicMode.TellDeadAsync(session);
        Assert.Single(sent);
#if !JONDO_MODERN_PROTOCOL
        Assert.IsType<GameOverEvent>(sent[0]);
#endif
        Assert.True(EpicMode.Refuses(session, new CharacterRenameRequest("Someone")));
        Assert.False(EpicMode.Refuses(session, new ReloginRequest()));
        Assert.False(EpicMode.Refuses(session, new PingRequest(false)));
    }

    [Fact]
    public void The_card_tells_the_deaths_on_the_client_s_epic_server_alone()
    {
        long id = Make();
        EpicMode.Die(id);
        var card = Assert.IsType<CharacterBaseInformationComplementCaseEpicInformation>(EpicMode.CardOf(DatabaseManager.GetCharacterById(id)!));
        Assert.Equal(new CharacterEpicInformation(1, EpicDeathState.DeathStateDead, 60), card.Value);
        Assert.IsType<CharacterBaseInformationComplementCaseNone>(EpicMode.CardOf(new DbCharacter { Id = id, ServerId = 290 }));
        Use(new());
        Assert.IsType<CharacterBaseInformationComplementCaseNone>(EpicMode.CardOf(DatabaseManager.GetCharacterById(id)!));
    }
}
