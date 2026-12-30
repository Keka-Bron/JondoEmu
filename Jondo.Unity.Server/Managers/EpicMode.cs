using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The Epic server's permanent death (<see cref="EpicSettings"/>): who is dead, how often and at
/// what level at most, and the new start of whoever is picked again.
/// </summary>
/// <remarks>
/// <para>
/// No capture is of an Epic server: this is what the client 3.6.10.11 does and says.
///   - Its character screen draws the Epic cards only for a server of ITS OWN data's game type 4,
///     which is number 50 alone, and only the characters that carry a CharacterEpicInformation:
///     deaths, state and highest level. It puts x6 on whoever is under that level, x3 on the rest.
///   - Picking a dead one asks «Voulez-vous vraiment recommencer ce personnage ?» and sends the kvy.
///   - The empty kuc opens the «Vous êtes mort !» window in the world, whose button goes back to
///     the character screen (kqq).
/// </para>
/// <para>
/// A dead character keeps his sheet and his belongings in the base until he is picked again: that is
/// when they go, all in one transaction, with nobody holding them in memory. The rules are the
/// server owner's list: gone are the level, what he carries with its kamas, the scrolls'
/// characteristics (back to what the server gives a new character), and the quests and achievements,
/// to be done and paid again; kept are the bank, the haven bag, the houses, the jobs and the zaaps.
/// </para>
/// <code>
///   CharacterEpicDeaths (CharacterId, Deaths, MaxLevel, Dead)
/// </code>
/// </remarks>
public static class EpicMode
{
    internal readonly record struct Record(int Deaths, int MaxLevel, bool Dead);

    private static readonly ConcurrentDictionary<long, Record> _known = new();
    private static readonly ConditionalWeakTable<FightInstance, HashSet<long>> _settled = new();
    private static readonly object _lock = new();
    private static string _readyFor;

    private static EpicSettings Rules => ServerSettings.Current.EpicServer;

    public static bool Enabled => Rules.Enabled;

    /// <summary>
    /// Whether a character of that server is picked on the client's Epic screen, which has a request
    /// of its own to start a dead one again. Elsewhere picking him is all there is.
    /// </summary>
    internal static bool HasEpicScreen(int serverId) => Enabled && serverId == EpicSettings.ClientServerId;

    /// <summary>Whether he died for good and has not been started again.</summary>
    public static bool IsDead(long characterId) => Enabled && Of(characterId).Dead;

    /// <summary>Whether he has ever died: an empty bag is then what death left, not a character to fill one for.</summary>
    internal static bool HasDied(long characterId) => Enabled && Of(characterId).Deaths > 0;

    /// <summary>Whether the higher characters of an account raise the experience of the others.</summary>
    internal static bool SecondaryBonus => !Enabled || Rules.SecondaryCharacterBonus;

    /// <summary>
    /// What catching up adds to the multiplier of his experience: added to what the higher characters
    /// of his account give (<see cref="SecondaryCharacters"/>), never one times the other.
    /// </summary>
    public static int CatchUpExtra(long characterId, int level)
        => Enabled && Rules.CatchUpMultiplier > 1 && level < Of(characterId).MaxLevel ? Rules.CatchUpMultiplier - 1 : 0;

    /// <summary>What his card on the character screen says of his deaths; nothing off the Epic screen.</summary>
    internal static CharacterBaseInformationComplementCase CardOf(DbCharacter character)
    {
        if (!HasEpicScreen(character.ServerId)) return new CharacterBaseInformationComplementCaseNone();
        var record = Of(character.Id);
        return new CharacterBaseInformationComplementCaseEpicInformation(new CharacterEpicInformation(record.Deaths,
            record.Dead ? EpicDeathState.DeathStateDead : EpicDeathState.DeathStateAlive, record.MaxLevel));
    }

    // ─── Dying ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether losing this fight is final: against the world's monsters. Never in a challenge, the
    /// koliseo, a training fight, a dream, against players or what they put up, nor in a fight a quest
    /// means to be lost; and in a tactical one, only by <see cref="EpicSettings.TacticalFightDeath"/>.
    /// </summary>
    internal static bool IsLethal(FightInstance fight)
    {
        if (!Enabled || !Rules.PermanentDeath || fight.Reglas != FightRules.ContraMonstruos) return false;
        if (fight.LoseMapId != 0 || fight.LoseMarks != 0 || Dreams.IsDreamMap(fight.RoleplayMapId)) return false;
        return fight.Tactical ? Rules.TacticalFightDeath : !fight.DefeatFree;
    }

    /// <summary>
    /// A fight is over: every character of the side that lost it dies, in the world or not, and the
    /// heroes a player brought like himself. Whoever left it before was settled then.
    /// </summary>
    internal static Task FightEndedAsync(FightInstance fight)
        => LostAsync(fight, fight.Azul.Concat(fight.Rojo).Where(f => !fight.HaGanado(f.Id)));

    /// <summary>Those characters lost that fight, at its end or by giving it up. Each is settled once per fight.</summary>
    internal static async Task LostAsync(FightInstance fight, IEnumerable<Fighter> losers)
    {
        if (!IsLethal(fight)) return;
        var settled = _settled.GetOrCreateValue(fight);
        // Not Fighter.IsCharacter, which leaves out whoever fights as somebody else: a tactical fight's player.
        foreach (var fighter in losers.Where(f => f.Id > 0 && !f.IsMonster && !f.EsInvocado && !f.IsCompanion).ToList())
        {
            lock (settled)
                if (!settled.Add(fighter.Id)) continue;
            if (Die(fighter.Id) is not int level) continue;
            await AnnounceAsync(fighter.Id, level, fight.RoleplayMapId);
            // He may be back in the world already, having left a fight his side went on with: no map of his comes to tell him.
            if (SessionRegistry.FindByCharacter(fighter.Id) is { IsInWorld: true } back) await TellDeadAsync(back);
        }
    }

    /// <summary>Marks a character dead: the level he dies at, or null if he was already, does not exist or is the server's own (a simulated player).</summary>
    internal static int? Die(long characterId)
    {
        var character = DatabaseManager.GetCharacterById(characterId);
        if (character == null || Bots.SimulatedPlayers.IsSimulated(character.AccountId)) return null;
        int level = Math.Max(character.Level, SessionRegistry.FindByCharacter(characterId)?.State.CharacterLevel ?? 0);
        lock (_lock)
        {
            var before = Of(characterId);
            if (before.Dead) return null;
            var now = new Record(before.Deaths + 1, Math.Max(before.MaxLevel, level), true);
            using var connection = Open();
            Write(connection, null, characterId, now);
            _known[characterId] = now;
        }
        Console.WriteLine($"[Epic] {character.Name} ({characterId}) died for good at level {level}.");
        return level;
    }

    /// <summary>
    /// «{{player,{0},{1}}}, niveau {2}, est mort dans la zone… Il avait {4} points de succès» (info 0/490),
    /// in the information channel of everybody in the world.
    /// </summary>
    private static async Task AnnounceAsync(long characterId, int level, long mapId)
    {
        var message = InfoMessages.Message(InfoMessages.CharacterDiedForGood,
            DatabaseManager.GetCharacterById(characterId)?.Name ?? "", characterId.ToString(), level.ToString(),
            (MapManager.GetMapInfo(mapId)?.SubAreaId ?? 0).ToString(), Achievements.PointsOf(characterId).ToString());
        foreach (var session in SessionRegistry.InWorld())
        {
            try { await session.SendAsync(message); }
            catch (Exception ex) { Program.LogDebug($"[Epic] {session.CharacterId} was not told of a death: {ex.Message}"); }
        }
    }

    // ─── Dead in the world ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether a request is one a dead character has no business making. All that is left to him is
    /// to have his map drawn and to go back to the character screen.
    /// </summary>
    internal static bool Refuses(GameSession session, GameRequest request)
        => session.IsInWorld && request is not (PingRequest or ReloginRequest or SequenceNumberRequest
               or ContextCreationRequest or ContextReadyRequest or MapInformationRequest or FightPingsRequest)
           && IsDead(session.CharacterId);

    /// <summary>
    /// The «Vous êtes mort !» window, once, behind the map he comes back to: before it, the client
    /// may still be on the fight's screen.
    /// </summary>
    internal static async Task TellDeadAsync(GameSession session)
    {
        long characterId = session.CharacterId;
        if (session.State.GameOverSentTo == characterId || session.State.IsInFight || !IsDead(characterId)) return;
        session.State.GameOverSentTo = characterId;
#if !JONDO_MODERN_PROTOCOL
        await session.SendAsync(new GameOverEvent());
#else
        // The 3.8 letters of the window's event are not known: the client's own line in the chat.
        await session.SendAsync(InfoMessages.Error(InfoMessages.YourCharacterDied, session.State.CharacterName ?? ""));
#endif
    }

    // ─── Starting again ─────────────────────────────────────────────────────────────────────

    /// <summary>What a death empties. Every other table of a character's is kept.</summary>
    private static readonly string[] LostTables =
    {
        // What he carries, and what points at it.
        "CharacterItems", "CharacterInventoryBoxItems", "CharacterItemShortcuts", "CharacterAlterations",
        // The bar of a higher level: a level 1 gets his own drawn up.
        "CharacterSpellBar", "CharacterSpellBarLevel", "CharacterSpellChoices",
        // The quests, with the marks and the dungeon rooms they read, and the city they swore him to:
        // its quests could not be done again by somebody who is at their end.
        "CharacterQuests", "CharacterFollowedQuests", "CharacterElements", "CharacterAlignments",
        "CharacterDungeonProgress", "CharacterDungeonHubWins", "CharacterDungeonPuddles",
        // The achievements and what they count.
        "CharacterAchievements", "CharacterAchievementCounters", "CharacterChallenges",
    };

    /// <summary>
    /// A dead character back at level 1 where a new one wakes up, in the tutorial, with nothing on him. To be
    /// called before his sheet is loaded, once nobody else has it. False if he was not dead.
    /// </summary>
    internal static bool RestartIfDead(long characterId)
    {
        if (!IsDead(characterId)) return false;
        lock (_lock)
        {
            var record = Of(characterId);
            if (!record.Dead) return false;
            var alive = record with { Dead = false };
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            // His kamas go with the bag: the bank has its own.
            Run(connection, transaction, characterId, """
                UPDATE Characters SET Level = 1, Experience = 0, RemainingPoints = $points, Kamas = 0,
                    Vitality = 0, Wisdom = 0, Strength = 0, Intelligence = 0, Chance = 0, Agility = 0,
                    ScrolledVitality = $scroll, ScrolledWisdom = $scroll, ScrolledStrength = $scroll,
                    ScrolledIntelligence = $scroll, ScrolledChance = $scroll, ScrolledAgility = $scroll,
                    MapId = $map, CellId = $cell
                WHERE Id = $c;
                """, ("$scroll", ServerSettings.Current.StartingScrollStats), ("$points", CharacteristicRules.TotalCapitalForLevel(1)), ("$map", Handlers.CharacterCreationHandler.TutorialMap), ("$cell", Handlers.CharacterCreationHandler.TutorialCell));
            foreach (string table in LostTables)
                if (Exists(connection, transaction, table))
                    Run(connection, transaction, characterId, $"DELETE FROM {table} WHERE CharacterId = $c;");
            Write(connection, transaction, characterId, alive);
            transaction.Commit();
            _known[characterId] = alive;
        }
        Energy.Set(characterId, DefeatPenalty.MaxEnergy);
        RestingLife.Clear(characterId);
        Alignments.Forget(characterId);
        Alterations.Forget(characterId);
        SessionContext.State.GameOverSentTo = 0;
        Console.WriteLine($"[Epic] Character {characterId} starts again at level 1.");
        return true;
    }

    /// <summary>
    /// A character played with the mode off is dead no more: turned on again, it would start him again and take what he
    /// has earned since. A world that was never Epic has no table, and is left without one.
    /// </summary>
    internal static void PlayedWithoutTheMode(long characterId)
    {
        if (Enabled || characterId <= 0) return;
        lock (_lock)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            if (!Exists(connection, null, "CharacterEpicDeaths")) return;
            Run(connection, null, characterId, "UPDATE CharacterEpicDeaths SET Dead = 0 WHERE CharacterId = $c AND Dead <> 0;");
            Forget(characterId);
        }
    }

    // ─── The table ──────────────────────────────────────────────────────────────────────────

    internal static Record Of(long characterId)
    {
        if (characterId <= 0) return default;
        if (_known.TryGetValue(characterId, out var known)) return known;
        // Not caught: taking an unreadable record for a living character would undo a death.
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Deaths, MaxLevel, Dead FROM CharacterEpicDeaths WHERE CharacterId = $c;";
        command.Parameters.AddWithValue("$c", characterId);
        using var reader = command.ExecuteReader();
        var read = reader.Read() ? new Record(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2) != 0) : default;
        return _known.GetOrAdd(characterId, read);
    }

    /// <summary>For the tests, and for a character deleted: the next read goes to the base.</summary>
    internal static void Forget(long characterId) => _known.TryRemove(characterId, out _);

    private static void Write(SqliteConnection connection, SqliteTransaction transaction, long characterId, Record record)
        => Run(connection, transaction, characterId,
            "INSERT INTO CharacterEpicDeaths (CharacterId, Deaths, MaxLevel, Dead) VALUES ($c, $deaths, $level, $dead) " +
            "ON CONFLICT(CharacterId) DO UPDATE SET Deaths = excluded.Deaths, MaxLevel = excluded.MaxLevel, Dead = excluded.Dead;",
            ("$deaths", record.Deaths), ("$level", record.MaxLevel), ("$dead", record.Dead ? 1 : 0));

    private static void Run(SqliteConnection connection, SqliteTransaction transaction, long characterId, string sql,
        params (string Name, object Value)[] values)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", characterId);
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private static bool Exists(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $t;";
        command.Parameters.AddWithValue("$t", table);
        return command.ExecuteScalar() != null;
    }

    private static SqliteConnection Open()
    {
        string file = DatabaseManager.WorldConnectionString;
        var connection = new SqliteConnection(file);
        connection.Open();
        if (_readyFor == file) return connection;
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS CharacterEpicDeaths (CharacterId INTEGER PRIMARY KEY, " +
                             "Deaths INTEGER NOT NULL, MaxLevel INTEGER NOT NULL, Dead INTEGER NOT NULL);";
        create.ExecuteNonQuery();
        _readyFor = file;
        return connection;
    }
}
