using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The training fights of the gods' temples: each dopeul master lets one fight its dopeul, in the grade of the
/// character's level, and the class's daily quest pays for it. A dopeul that has fought somebody is tired until the
/// next morning. The round of every temple is a quest too, which any master gives and the fifteenth dopeul ends.
/// The masters' dialogs (content/dofus2/dialogs) say which quest and monster each one has.
/// </summary>
internal static class Dofus2Dopeuls
{
    private const string Tag = "dopeuls";

    /// <summary>The temples' dopeuls in MonsterRaces.d2o.</summary>
    public const int Race = 18;

    /// <summary>"One against fifteen": every temple's dopeul, each one an objective (Quests.d2o).</summary>
    public const int Round = 470;

    /// <summary>The evil dopeul, whose defeat makes one worthy of the Evil Forest.</summary>
    public const int Evil = 505;

    /// <summary>When the dopeuls are fit again: every day at seven, GMT+1 (the 2.6 changelog).</summary>
    private static readonly TimeSpan Morning = TimeSpan.FromHours(6);

    private static readonly string[] Characteristics = ["strength", "intelligence", "chance", "agility"];

    private sealed record Bout(long Fought, long Won);

    private sealed record Training(int Quest, int Monster, Dofus2Fight Fight);

    private static readonly ConditionalWeakTable<Dofus2Player, Training> _training = [];
    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<int, Bout>> _bouts = new();

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Whether the character may fight that dopeul: it has not since the morning.</summary>
    public static bool Rested(Dofus2Player player, int monster) => HoursLeft(player, monster) == 0;

    /// <summary>The hours the dopeul still needs, the one under way counted whole.</summary>
    public static int HoursLeft(Dofus2Player player, int monster)
    {
        long left = Of(player).GetValueOrDefault(monster) is { } bout ? FitAt(bout.Fought) - Now : 0;
        return left <= 0 ? 0 : (int)((left + 3599) / 3600);
    }

    /// <summary>The first morning after a fight, both in seconds since 1970.</summary>
    internal static long FitAt(long fought)
    {
        const long day = 24 * 3600;
        long morning = (long)Morning.TotalSeconds;
        return (fought - morning) / day * day + morning + day;
    }

    /// <summary>Whether the character has beaten that dopeul, and has not used it yet for what it opens.</summary>
    public static bool Beaten(Dofus2Player player, int monster) => Of(player).GetValueOrDefault(monster) is { Won: > 0 };

    /// <summary>What beating a dopeul opened has been used: "only this once".</summary>
    public static void Spend(Dofus2Player player, int monster)
    {
        if (Of(player).GetValueOrDefault(monster) is { Won: > 0 } bout) Store(player, monster, bout with { Won = 0 });
    }

    /// <summary>The trial of the Evil Forest: no quest, and nobody says that this dopeul gets tired.</summary>
    public static Task TrialAsync(Dofus2Player player) => FightAsync(player, 0, Evil);

    /// <summary>The training fight: its class's quest starts with it, and is done when it is won.</summary>
    public static async Task FightAsync(Dofus2Player player, int quest, int monster)
    {
        if (player.Fight is not null || (quest > 0 && !Rested(player, monster)) || Dofus2Monsters.Kind(monster) is not { Grades.Count: > 0 } kind) return;
        int grade = ResourceProtectors.GradeFor(kind.Grades.Select(g => g.Level).ToList(), player.Level);
        if (Dofus2Monsters.Ambush(player.MapId, player.CellId, quest > 0 ? MatchedTo(kind, grade, player.Level, Characteristics.Max(player.Total)) : kind, quest > 0 ? 0 : grade) is not { } group) return;
        if (quest > 0) await Dofus2Quests.StartAsync(player, quest, again: true);
        await Dofus2Fight.StartAsync(player, group);
        if (player.Fight is not { } fight) return;
        _training.AddOrUpdate(player, new Training(quest, monster, fight));
        Store(player, monster, new Bout(Now, Of(player).GetValueOrDefault(monster)?.Won ?? 0));
    }

    /// <summary>
    /// The dopeul of that grade (the client has one every twenty levels, with its life, points and spells) as its
    /// opponent finds it: of that one's level, with the life between the two grades it falls in. Its characteristics are
    /// those of a dopeul of the level or, when it has more, the best of its opponent's: INFERRED from a double being a match for whoever it copies.
    /// </summary>
    internal static Dofus2MonsterKind MatchedTo(Dofus2MonsterKind kind, int grade, int opponent, int most)
    {
        var (own, next) = (kind.Grades[grade], kind.Grades[Math.Min(grade + 1, kind.Grades.Count - 1)]);
        int level = Math.Max(own.Level, opponent);
        double way = next.Level > own.Level ? (double)(level - own.Level) / (next.Level - own.Level) : 0;
        int Of(Func<Dofus2MonsterCharacteristics, int> which) => Math.Max(most, own.Blows is { } blows ? which(blows) * level / Math.Max(1, own.Level) : 0);
        return kind with
        {
            Grades =
            [
                own with
                {
                    Level = level, Life = own.Life + (int)Math.Round((next.Life - own.Life) * way),
                    Blows = new(level, Of(b => b.Strength), Of(b => b.Intelligence), Of(b => b.Chance), Of(b => b.Agility)),
                },
            ],
        };
    }

    /// <summary>A fight is over and the character is back on its map: a training fight that was won ends its quest.</summary>
    public static async Task FightOverAsync(Dofus2Player player, Dofus2Fight fight, bool won)
    {
        if (!_training.TryGetValue(player, out var training) || training.Fight != fight) return;
        _training.Remove(player);
        if (!won) return;
        if (Of(player).GetValueOrDefault(training.Monster) is { } bout) Store(player, training.Monster, bout with { Won = Now });
        foreach (int objective in Dofus2Quests.ObjectivesOf(player, training.Quest))
            await Dofus2Quests.ValidateObjectiveAsync(player, training.Quest, objective);
        foreach (int objective in Dofus2Quests.DefeatsOf(player, Round, training.Monster))
            await Dofus2Quests.ValidateObjectiveAsync(player, Round, objective);
    }

    /// <summary>The dopeuls there are: the monsters the masters' dialogs offer to fight.</summary>
    public static IReadOnlyCollection<int> All => _all ??= Dofus2Npcs.ActionsOf("dopeul.fight")
        .Select(a => int.Parse(a.Split(':')[2])).ToHashSet();

    private static HashSet<int>? _all;

    // ----- storage --------------------------------------------------------------------------------------------

    private static ConcurrentDictionary<int, Bout> Of(Dofus2Player player) =>
        _bouts.GetOrAdd(player.Character.Id, Load);

    /// <summary>Drops what is kept in memory, so that it is read again from the database.</summary>
    internal static void Reload() => _bouts.Clear();

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(Dofus2Ledger.ConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Dopeuls (CharacterId INTEGER NOT NULL, Monster INTEGER NOT NULL, " +
                             "Fought INTEGER NOT NULL, Won INTEGER NOT NULL, PRIMARY KEY (CharacterId, Monster));";
        create.ExecuteNonQuery();
        return connection;
    }

    private static ConcurrentDictionary<int, Bout> Load(long character)
    {
        var bouts = new ConcurrentDictionary<int, Bout>();
        try
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Monster, Fought, Won FROM Dofus2Dopeuls WHERE CharacterId = $c;";
            select.Parameters.AddWithValue("$c", character);
            using var reader = select.ExecuteReader();
            while (reader.Read()) bouts[reader.GetInt32(0)] = new Bout(reader.GetInt64(1), reader.GetInt64(2));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the training fights could not be read: {ex.Message}");
        }
        return bouts;
    }

    private static void Store(Dofus2Player player, int monster, Bout bout)
    {
        Of(player)[monster] = bout;
        using var connection = Connect();
        using var upsert = connection.CreateCommand();
        upsert.CommandText = "INSERT INTO Dofus2Dopeuls (CharacterId, Monster, Fought, Won) VALUES ($c, $m, $f, $w) " +
                             "ON CONFLICT(CharacterId, Monster) DO UPDATE SET Fought = $f, Won = $w;";
        upsert.Parameters.AddWithValue("$c", player.Character.Id);
        upsert.Parameters.AddWithValue("$m", monster);
        upsert.Parameters.AddWithValue("$f", bout.Fought);
        upsert.Parameters.AddWithValue("$w", bout.Won);
        upsert.ExecuteNonQuery();
    }
}
