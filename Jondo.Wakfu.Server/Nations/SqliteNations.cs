using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>Somebody who stands for governor, and how many have voted for it.</summary>
public sealed record Standing(long CharacterId, string Slogan, int Votes);

/// <summary>Who governs a nation since when, and what it says.</summary>
/// <param name="Title">One of the client's ways to call it, which it chooses; <see cref="NoTitle"/> until then.</param>
public sealed record InOffice(long CharacterId, DateTimeOffset Since, string Speech, int Title)
{
    public const int NoTitle = -1;
}

/// <summary>What the nations keep: what each citizen has done, who stands, who has voted and who governs.</summary>
public interface IWakfuNations
{
    IReadOnlyDictionary<int, int> ScoresOf(long characterId);

    void AddScore(long characterId, int nation, int points);

    /// <summary>Those who stand at an election, the first one first.</summary>
    IReadOnlyList<Standing> Candidates(int nation, DateTimeOffset election);

    /// <summary>False when it stands already.</summary>
    bool Stand(int nation, DateTimeOffset election, long characterId, string slogan);

    /// <summary>False when the account has voted already.</summary>
    bool Vote(int nation, DateTimeOffset election, long accountId, long candidate);

    InOffice? Governor(int nation);

    /// <summary>What a minister has to say to the citizens; it goes with whoever leaves the post.</summary>
    string SpeechOf(int nation, long rank);

    void Say(int nation, long rank, string speech);

    void Govern(int nation, InOffice? governor);

    /// <summary>The laws of a nation; null when nobody has changed those it began with.</summary>
    IReadOnlyList<long>? Laws(int nation);

    /// <param name="election">The one that whoever changes them was chosen at.</param>
    void SetLaws(int nation, IReadOnlyCollection<long> laws, DateTimeOffset election);

    /// <summary>The election that whoever last changed the laws was chosen at; null when nobody has.</summary>
    DateTimeOffset? LawsOfElection(int nation);

    /// <summary>Who has each rank of the government, but for whoever governs.</summary>
    IReadOnlyDictionary<long, long> Ministers(int nation);

    /// <param name="characterId">Null for nobody.</param>
    void Appoint(int nation, long rank, long? characterId);

    /// <summary>What those who voted when whoever governs a nation was chosen think of it.</summary>
    NationSurvey Survey(int nation);

    /// <summary>What an account did at an election, and what it says of whoever governs.</summary>
    Ballot BallotOf(int nation, DateTimeOffset election, long account);

    /// <summary>An account says what it thinks of whoever governs, which only those who voted then may.</summary>
    /// <returns>Whether that puts the governor out, and all its government.</returns>
    bool Review(int nation, long account, int opinion, DateTimeOffset now);

    /// <summary>When a governor was last put out, for the elections go by it since.</summary>
    DateTimeOffset? Recall(int nation);

    /// <summary>Whether somebody was put out less than two elections before this one.</summary>
    bool Suspended(int nation, long character, DateTimeOffset election);

    /// <summary>The government and what was thought of it are over.</summary>
    void Dissolve(int nation);

    /// <summary>Somebody is of no nation any more: all that it had done for any is forgotten, and it governs and stands no longer.</summary>
    void Leave(int nation, long characterId);

    /// <summary>What a nation is or wants to be with others, which are its enemies when nothing is said: 1 allies.</summary>
    /// <param name="wanted">What it has asked for, or what there is.</param>
    IReadOnlyDictionary<int, int> Links(int nation, bool wanted);

    /// <param name="link">Null to forget it.</param>
    void Link(int nation, int other, bool wanted, int? link);

    /// <summary>A nation has taken or spent some kamas since an election.</summary>
    void Book(int nation, DateTimeOffset election, NationAccount what, long kamas);

    IReadOnlyDictionary<NationAccount, long> Accounts(int nation, DateTimeOffset election);

    /// <summary>The territories that are no longer of the nation they began with, by the number of who looks after them.</summary>
    IReadOnlyDictionary<int, int> Conquests();

    void Conquer(int protector, int nation);
}

public sealed class SqliteNations : IWakfuNations
{
    private readonly string _connection;

    public SqliteNations(string connectionString)
    {
        _connection = connectionString;
        Run("""
            CREATE TABLE IF NOT EXISTS WakfuCitizens (Character INTEGER NOT NULL, Nation INTEGER NOT NULL, Score INTEGER NOT NULL, PRIMARY KEY (Character, Nation));
            CREATE TABLE IF NOT EXISTS WakfuCandidates (Nation INTEGER NOT NULL, Election INTEGER NOT NULL, Character INTEGER NOT NULL, Slogan TEXT NOT NULL, Votes INTEGER NOT NULL, PRIMARY KEY (Nation, Election, Character));
            CREATE TABLE IF NOT EXISTS WakfuBallots (Nation INTEGER NOT NULL, Election INTEGER NOT NULL, Account INTEGER NOT NULL, PRIMARY KEY (Nation, Election, Account));
            CREATE TABLE IF NOT EXISTS WakfuGovernors (Nation INTEGER PRIMARY KEY, Character INTEGER NOT NULL, Since INTEGER NOT NULL, Speech TEXT NOT NULL, Title INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuLaws (Nation INTEGER PRIMARY KEY, Laws TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuMinisters (Nation INTEGER NOT NULL, Rank INTEGER NOT NULL, Character INTEGER NOT NULL, PRIMARY KEY (Nation, Rank));
            CREATE TABLE IF NOT EXISTS WakfuRecalls (Nation INTEGER, Character INTEGER, At INTEGER, PRIMARY KEY(Nation, Character));
            CREATE TABLE IF NOT EXISTS WakfuOpinions (Nation INTEGER NOT NULL, Character INTEGER NOT NULL, Opinion INTEGER NOT NULL, PRIMARY KEY (Nation, Character));
            CREATE TABLE IF NOT EXISTS WakfuEconomy (Nation INTEGER NOT NULL, Election INTEGER NOT NULL, What INTEGER NOT NULL, Kamas INTEGER NOT NULL, PRIMARY KEY (Nation, Election, What));
            CREATE TABLE IF NOT EXISTS WakfuConquests (Protector INTEGER PRIMARY KEY, Nation INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuNationLinks (Nation INTEGER NOT NULL, Other INTEGER NOT NULL, Wanted INTEGER NOT NULL, Link INTEGER NOT NULL, PRIMARY KEY (Nation, Other, Wanted))
            """);
        if (Read("SELECT 1 FROM pragma_table_info('WakfuLaws') WHERE name = 'Election'", row => row.GetInt32(0)).Count == 0)
            Run("ALTER TABLE WakfuLaws ADD COLUMN Election INTEGER NOT NULL DEFAULT 0");
        if (Read("SELECT 1 FROM pragma_table_info('WakfuMinisters') WHERE name = 'Speech'", row => row.GetInt32(0)).Count == 0)
            Run("ALTER TABLE WakfuMinisters ADD COLUMN Speech TEXT NOT NULL DEFAULT ''");
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private int Run(string text, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Prepare(db, text, values);
        return command.ExecuteNonQuery();
    }

    private static SqliteCommand Prepare(SqliteConnection db, string text, (string Name, object Value)[] values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        return command;
    }

    private List<T> Read<T>(string text, Func<SqliteDataReader, T> read, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Prepare(db, text, values);
        using SqliteDataReader row = command.ExecuteReader();
        List<T> all = [];
        while (row.Read())
            all.Add(read(row));
        return all;
    }

    public IReadOnlyDictionary<int, int> ScoresOf(long characterId) =>
        Read("SELECT Nation, Score FROM WakfuCitizens WHERE Character = $character", row => (row.GetInt32(0), row.GetInt32(1)), ("$character", characterId)).ToDictionary();

    public void AddScore(long characterId, int nation, int points) => Run(
        "INSERT INTO WakfuCitizens VALUES ($character, $nation, $points) ON CONFLICT DO UPDATE SET Score = Score + $points",
        ("$character", characterId), ("$nation", nation), ("$points", points));

    public IReadOnlyList<Standing> Candidates(int nation, DateTimeOffset election) =>
        Read("SELECT Character, Slogan, Votes FROM WakfuCandidates WHERE Nation = $nation AND Election = $election ORDER BY Votes DESC, rowid",
            row => new Standing(row.GetInt64(0), row.GetString(1), row.GetInt32(2)), ("$nation", nation), ("$election", election.ToUnixTimeSeconds()));

    public bool Stand(int nation, DateTimeOffset election, long characterId, string slogan) => Run(
        "INSERT OR IGNORE INTO WakfuCandidates VALUES ($nation, $election, $character, $slogan, 0)",
        ("$nation", nation), ("$election", election.ToUnixTimeSeconds()), ("$character", characterId), ("$slogan", slogan)) > 0;

    public bool Vote(int nation, DateTimeOffset election, long accountId, long candidate)
    {
        long when = election.ToUnixTimeSeconds();
        if (Run("INSERT OR IGNORE INTO WakfuBallots SELECT $nation, $election, $account WHERE EXISTS (SELECT 1 FROM WakfuCandidates WHERE Nation = $nation AND Election = $election AND Character = $candidate)",
                ("$nation", nation), ("$election", when), ("$account", accountId), ("$candidate", candidate)) == 0)
            return false;
        return Run("UPDATE WakfuCandidates SET Votes = Votes + 1 WHERE Nation = $nation AND Election = $election AND Character = $candidate",
            ("$nation", nation), ("$election", when), ("$candidate", candidate)) > 0;
    }

    public InOffice? Governor(int nation) => Read("SELECT Character, Since, Speech, Title FROM WakfuGovernors WHERE Nation = $nation",
        row => new InOffice(row.GetInt64(0), DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(1)), row.GetString(2), row.GetInt32(3)), ("$nation", nation)).FirstOrDefault();

    public void Govern(int nation, InOffice? governor)
    {
        if (governor is null)
            Run("DELETE FROM WakfuGovernors WHERE Nation = $nation", ("$nation", nation));
        else
            Run("DELETE FROM WakfuOpinions WHERE Nation=$nation AND NOT EXISTS (SELECT 1 FROM WakfuGovernors WHERE Nation=$nation AND Since=$since AND Character=$character); INSERT OR REPLACE INTO WakfuGovernors VALUES ($nation, $character, $since, $speech, $title)", ("$nation", nation), ("$character", governor.CharacterId),
                ("$since", governor.Since.ToUnixTimeSeconds()), ("$speech", governor.Speech), ("$title", governor.Title));
    }

    public IReadOnlyList<long>? Laws(int nation) => Read("SELECT Laws FROM WakfuLaws WHERE Nation = $nation", row => row.GetString(0), ("$nation", nation)).FirstOrDefault() is { } text
        ? [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse)] : null;

    public IReadOnlyDictionary<long, long> Ministers(int nation) =>
        Read("SELECT Rank, Character FROM WakfuMinisters WHERE Nation = $nation", row => (Rank: row.GetInt64(0), Character: row.GetInt64(1)), ("$nation", nation)).ToDictionary(each => each.Rank, each => each.Character);

    public string SpeechOf(int nation, long rank) =>
        Read("SELECT Speech FROM WakfuMinisters WHERE Nation = $nation AND Rank = $rank", row => row.GetString(0), ("$nation", nation), ("$rank", rank)).FirstOrDefault() ?? "";

    public void Say(int nation, long rank, string speech) =>
        Run("UPDATE WakfuMinisters SET Speech = $speech WHERE Nation = $nation AND Rank = $rank", ("$speech", speech), ("$nation", nation), ("$rank", rank));

    public void Appoint(int nation, long rank, long? characterId)
    {
        if (characterId is { } character)
            Run("INSERT OR REPLACE INTO WakfuMinisters (Nation, Rank, Character) VALUES ($nation, $rank, $character)", ("$nation", nation), ("$rank", rank), ("$character", character));
        else
            Run("DELETE FROM WakfuMinisters WHERE Nation = $nation AND Rank = $rank", ("$nation", nation), ("$rank", rank));
    }

    public void Book(int nation, DateTimeOffset election, NationAccount what, long kamas) => Run(
        "INSERT INTO WakfuEconomy VALUES ($nation, $election, $what, $kamas) ON CONFLICT DO UPDATE SET Kamas = Kamas + $kamas",
        ("$nation", nation), ("$election", election.ToUnixTimeSeconds()), ("$what", (int)what), ("$kamas", kamas));

    public IReadOnlyDictionary<NationAccount, long> Accounts(int nation, DateTimeOffset election) =>
        Read("SELECT What, Kamas FROM WakfuEconomy WHERE Nation = $nation AND Election = $election", row => (What: (NationAccount)row.GetInt32(0), Kamas: row.GetInt64(1)),
            ("$nation", nation), ("$election", election.ToUnixTimeSeconds())).ToDictionary(each => each.What, each => each.Kamas);

    public IReadOnlyDictionary<int, int> Conquests() => Read("SELECT Protector, Nation FROM WakfuConquests", row => (row.GetInt32(0), row.GetInt32(1))).ToDictionary();

    public void Conquer(int protector, int nation) => Run("INSERT OR REPLACE INTO WakfuConquests VALUES ($protector, $nation)", ("$protector", protector), ("$nation", nation));

    /// <summary>The simulated ones have no opinion, so they do not count as if they had none against whoever governs.</summary>
    private static readonly string CountOfVoters = $"""
        SELECT COUNT(*), COALESCE(SUM(o.Opinion > 0), 0), COALESCE(SUM(o.Opinion < 0), 0) FROM WakfuGovernors g
            JOIN WakfuBallots b ON b.Nation = g.Nation AND b.Election = g.Since AND b.Account < {Bots.SimulatedAccounts.First}
            LEFT JOIN WakfuOpinions o ON o.Nation = b.Nation AND o.Character = b.Account
            WHERE g.Nation = $n
        """;

    private static NationSurvey SurveyOf(SqliteDataReader row, int nation) => new(nation, row.GetInt32(0), row.GetInt32(1), row.GetInt32(2));

    public NationSurvey Survey(int nation) => Read(CountOfVoters, row => SurveyOf(row, nation), ("$n", nation)).Single();

    public Ballot BallotOf(int nation, DateTimeOffset election, long account) => Read("""
        SELECT COALESCE((SELECT Opinion FROM WakfuOpinions WHERE Nation = $n AND Character = $a), 0) FROM WakfuBallots
            WHERE Nation = $n AND Election = $e AND Account = $a
        """, row => new Ballot(election, row.GetInt32(0)), ("$n", nation), ("$e", election.ToUnixTimeSeconds()), ("$a", account)).FirstOrDefault();

    public DateTimeOffset? Recall(int nation) => Read("SELECT At FROM WakfuRecalls WHERE Nation=$n ORDER BY At DESC LIMIT 1",
        r => (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), ("$n", nation)).FirstOrDefault();

    public bool Suspended(int nation, long character, DateTimeOffset election) =>
        Read("SELECT At FROM WakfuRecalls WHERE Nation=$n AND Character=$c",
            r => DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(0)), ("$n", nation), ("$c", character))
            .Any(at => election < at.AddDays(28));

    public bool Review(int nation, long account, int opinion, DateTimeOffset now)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        SqliteCommand Query(string sql)
        {
            var cmd = Prepare(db, sql, [("$n", nation), ("$a", account), ("$v", Math.Sign(opinion)), ("$t", now.ToUnixTimeSeconds())]);
            cmd.Transaction = tx;
            return cmd;
        }
        using var vote = Query("""
            INSERT OR REPLACE INTO WakfuOpinions
            SELECT $n,$a,$v FROM WakfuGovernors g JOIN WakfuBallots b ON b.Nation=g.Nation AND b.Election=g.Since
            WHERE g.Nation=$n AND b.Account=$a
            """);
        if (vote.ExecuteNonQuery() == 0) return false;
        bool removed;
        using (var tally = Query(CountOfVoters))
        using (var row = tally.ExecuteReader())
            removed = row.Read() && SurveyOf(row, nation).Deposes;
        if (removed)
        {
            using var remove = Query("""
                INSERT OR REPLACE INTO WakfuRecalls SELECT Nation,Character,$t FROM WakfuGovernors WHERE Nation=$n;
                UPDATE WakfuCitizens SET Score=Score/2 WHERE Nation=$n AND Score>0
                    AND Character=(SELECT Character FROM WakfuGovernors WHERE Nation=$n);
                DELETE FROM WakfuGovernors WHERE Nation=$n;
                DELETE FROM WakfuMinisters WHERE Nation=$n;
                DELETE FROM WakfuOpinions WHERE Nation=$n;
                """);
            remove.ExecuteNonQuery();
        }
        tx.Commit();
        return removed;
    }

    public void Leave(int nation, long characterId) => Run("""
        DELETE FROM WakfuMinisters WHERE Nation = $nation AND (Character = $character OR EXISTS (SELECT 1 FROM WakfuGovernors WHERE Nation = $nation AND Character = $character));
        DELETE FROM WakfuOpinions WHERE Nation = $nation AND EXISTS (SELECT 1 FROM WakfuGovernors WHERE Nation = $nation AND Character = $character);
        DELETE FROM WakfuGovernors WHERE Nation = $nation AND Character = $character;
        DELETE FROM WakfuCandidates WHERE Nation = $nation AND Character = $character;
        DELETE FROM WakfuCitizens WHERE Character = $character;
        """, ("$nation", nation), ("$character", characterId));

    public void Dissolve(int nation) =>
        Run("DELETE FROM WakfuMinisters WHERE Nation = $nation; DELETE FROM WakfuOpinions WHERE Nation = $nation", ("$nation", nation));

    public IReadOnlyDictionary<int, int> Links(int nation, bool wanted) =>
        Read("SELECT Other, Link FROM WakfuNationLinks WHERE Nation = $nation AND Wanted = $wanted", row => (Other: row.GetInt32(0), Link: row.GetInt32(1)), ("$nation", nation), ("$wanted", wanted))
            .ToDictionary(each => each.Other, each => each.Link);

    public void Link(int nation, int other, bool wanted, int? link)
    {
        if (link is { } value)
            Run("INSERT OR REPLACE INTO WakfuNationLinks VALUES ($nation, $other, $wanted, $link)", ("$nation", nation), ("$other", other), ("$wanted", wanted), ("$link", value));
        else
            Run("DELETE FROM WakfuNationLinks WHERE Nation = $nation AND Other = $other AND Wanted = $wanted", ("$nation", nation), ("$other", other), ("$wanted", wanted));
    }

    public void SetLaws(int nation, IReadOnlyCollection<long> laws, DateTimeOffset election) =>
        Run("INSERT OR REPLACE INTO WakfuLaws (Nation, Laws, Election) VALUES ($nation, $laws, $election)",
            ("$nation", nation), ("$laws", string.Join(' ', laws.Order())), ("$election", election.ToUnixTimeSeconds()));

    public DateTimeOffset? LawsOfElection(int nation) => Read("SELECT Election FROM WakfuLaws WHERE Nation = $nation",
        row => (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(0)), ("$nation", nation)).FirstOrDefault();
}
