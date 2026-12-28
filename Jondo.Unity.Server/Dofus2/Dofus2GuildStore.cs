using Jondo.Dofus2.Protocol;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A 2.07 guild: its name, its shield, what it has earned and what it has bought for its collectors.</summary>
internal sealed class Dofus2Guild
{
    public long Id { get; init; }
    public string Name { get; set; } = "";
    public int SymbolShape { get; set; }
    public int SymbolColor { get; set; }
    public int BackgroundShape { get; set; }
    public int BackgroundColor { get; set; }
    public long Experience { get; set; }
    public int BoostPoints { get; set; }
    public int Pods { get; set; } = Dofus2GuildRules.StartPods;
    public int Prospecting { get; set; } = Dofus2GuildRules.StartProspecting;
    public int Wisdom { get; set; }
    public int MaxCollectors { get; set; } = 1;

    /// <summary>The collectors' spells the guild has bought: spell, level.</summary>
    public Dictionary<int, int> Spells { get; init; } = [];

    public int Level => Dofus2GuildRules.LevelFor(Experience);

    public GuildEmblem Emblem => new()
    {
        SymbolShape = SymbolShape, SymbolColor = SymbolColor, BackgroundShape = BackgroundShape, BackgroundColor = BackgroundColor,
    };

    public BasicGuildInformations Basic => new() { GuildId = (uint)Id, GuildName = Name };
    public GuildInformations Informations => new() { GuildId = (uint)Id, GuildName = Name, GuildEmblem = Emblem };
}

internal sealed class Dofus2GuildMember
{
    public long CharacterId { get; init; }
    public long GuildId { get; init; }
    public int Rank { get; set; }
    public uint Rights { get; set; }
    public long GivenExperience { get; set; }
    public int ExperiencePercent { get; set; }
    public bool Warned { get; set; } = true;
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;

    public bool May(uint right) => Dofus2GuildRules.Has(Rights, right);
}

/// <summary>A collector on a map: who put it there and what it holds. Its items are in Dofus2Items, under <see cref="Bag"/>.</summary>
internal sealed class Dofus2Collector
{
    public long Id { get; init; }
    public long GuildId { get; init; }
    public long MapId { get; init; }
    public int CellId { get; init; }
    public int SubArea { get; init; }
    public int FirstName { get; init; }
    public int LastName { get; init; }
    public long HiredBy { get; init; }
    public string HirerName { get; init; } = "";
    public DateTime HiredAt { get; init; }
    public DateTime SafeUntil { get; set; }
    public long Kamas { get; set; }
    public long Experience { get; set; }

    /// <summary>The owner of its items in Dofus2Items: below any character, bank or merchant.</summary>
    public long Bag => -9_000_000_000_000L - Id;

    private Dofus2Bag? _items;
    public Dofus2Bag Items { get { lock (Dofus2Ledger.Gate) return _items ??= Dofus2Items.Load(Bag); } }
}

/// <summary>A prism of conquest: the side that holds its territory.</summary>
internal sealed record Dofus2Prism(int SubArea, long MapId, int CellId, int Side, DateTime PlacedAt, long PlacedBy);

/// <summary>
/// The guilds, collectors and prisms of the 2.07 characters, in dofus2.db under their own tables. The 3.6 stores
/// (GuildStore, TaxCollectorStore, PrismStore) carry no server id and follow later rules (twenty levels, alliances),
/// so the two versions' guilds are kept apart by where they are written. Read once, written through.
/// </summary>
internal static class Dofus2GuildStore
{
    private static readonly object Gate = Dofus2Ledger.Gate;
    private static Dictionary<long, Dofus2Guild> _guilds = [];
    private static Dictionary<long, Dofus2GuildMember> _members = [];
    private static Dictionary<long, Dofus2Collector> _collectors = [];
    private static Dictionary<int, Dofus2Prism> _prisms = [];
    private static Dictionary<(long Guild, int SubArea), DateTime> _hires = [];
    private static bool _loaded;
    private static string? _override;

    /// <summary>Another base for the tests; setting it forgets what was read.</summary>
    internal static string? ConnectionStringOverride
    {
        get => _override;
        set { lock (Gate) { _override = value; _loaded = false; } }
    }

    private static SqliteConnection Connect()
    {
        if (_override is null) return Dofus2Ledger.Open(Tables);
        var connection = new SqliteConnection(_override);
        connection.Open();
        return connection;
    }

    private static void Run(string sql, params (string Name, object Value)[] values)
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private static long Insert(string sql, params (string Name, object Value)[] values)
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql + " SELECT last_insert_rowid();";
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return (long)command.ExecuteScalar()!;
    }

    private const string Tables =
        "CREATE TABLE IF NOT EXISTS Dofus2Guilds (Id INTEGER PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, " +
        "Name TEXT NOT NULL COLLATE NOCASE, SymbolShape INTEGER NOT NULL, SymbolColor INTEGER NOT NULL, " +
        "BackgroundShape INTEGER NOT NULL, BackgroundColor INTEGER NOT NULL, Experience INTEGER NOT NULL DEFAULT 0, " +
        "BoostPoints INTEGER NOT NULL DEFAULT 0, Pods INTEGER NOT NULL, Prospecting INTEGER NOT NULL, Wisdom INTEGER NOT NULL, " +
        "MaxCollectors INTEGER NOT NULL, Spells TEXT NOT NULL DEFAULT '', UNIQUE (ServerId, Name));" +
        "CREATE TABLE IF NOT EXISTS Dofus2GuildMembers (CharacterId INTEGER PRIMARY KEY, GuildId INTEGER NOT NULL, " +
        "Rank INTEGER NOT NULL, Rights INTEGER NOT NULL, GivenExperience INTEGER NOT NULL, ExperiencePercent INTEGER NOT NULL, " +
        "Warned INTEGER NOT NULL, LastSeen TEXT NOT NULL);" +
        "CREATE TABLE IF NOT EXISTS Dofus2GuildCollectors (Id INTEGER PRIMARY KEY AUTOINCREMENT, GuildId INTEGER NOT NULL, " +
        "MapId INTEGER NOT NULL, CellId INTEGER NOT NULL, SubArea INTEGER NOT NULL, FirstName INTEGER NOT NULL, LastName INTEGER NOT NULL, " +
        "HiredBy INTEGER NOT NULL, HirerName TEXT NOT NULL, HiredAt TEXT NOT NULL, SafeUntil TEXT NOT NULL, " +
        "Kamas INTEGER NOT NULL DEFAULT 0, Experience INTEGER NOT NULL DEFAULT 0);" +
        "CREATE TABLE IF NOT EXISTS Dofus2GuildHires (GuildId INTEGER NOT NULL, SubArea INTEGER NOT NULL, At TEXT NOT NULL, PRIMARY KEY (GuildId, SubArea));" +
        "CREATE TABLE IF NOT EXISTS Dofus2Prisms (ServerId INTEGER NOT NULL, SubArea INTEGER NOT NULL, MapId INTEGER NOT NULL, " +
        "CellId INTEGER NOT NULL, Side INTEGER NOT NULL, PlacedAt TEXT NOT NULL, PlacedBy INTEGER NOT NULL, PRIMARY KEY (ServerId, SubArea));";

    private static string Text(DateTime at) => at.ToString("O");
    private static DateTime At(string text) => DateTime.Parse(text, null, System.Globalization.DateTimeStyles.RoundtripKind);

    private static void Read(SqliteConnection connection, string sql, Action<SqliteDataReader> row)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$server", Dofus2Settings.CharacterServerId);
        using var reader = command.ExecuteReader();
        while (reader.Read()) row(reader);
    }

    private static void Load()
    {
        if (_loaded) return;
        if (_override is not null) Run(Tables);
        _guilds = []; _members = []; _collectors = []; _prisms = []; _hires = [];
        using var connection = Connect();
        Read(connection, "SELECT Id, Name, SymbolShape, SymbolColor, BackgroundShape, BackgroundColor, Experience, BoostPoints, Pods, " +
            "Prospecting, Wisdom, MaxCollectors, Spells FROM Dofus2Guilds WHERE ServerId = $server;", r => _guilds[r.GetInt64(0)] = new Dofus2Guild
        {
            Id = r.GetInt64(0), Name = r.GetString(1), SymbolShape = r.GetInt32(2), SymbolColor = r.GetInt32(3),
            BackgroundShape = r.GetInt32(4), BackgroundColor = r.GetInt32(5), Experience = r.GetInt64(6), BoostPoints = r.GetInt32(7),
            Pods = r.GetInt32(8), Prospecting = r.GetInt32(9), Wisdom = r.GetInt32(10), MaxCollectors = r.GetInt32(11),
            Spells = r.GetString(12).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(':'))
                .ToDictionary(p => int.Parse(p[0]), p => int.Parse(p[1])),
        });
        Read(connection, "SELECT CharacterId, GuildId, Rank, Rights, GivenExperience, ExperiencePercent, Warned, LastSeen FROM Dofus2GuildMembers;",
            r => _members[r.GetInt64(0)] = new Dofus2GuildMember
        {
            CharacterId = r.GetInt64(0), GuildId = r.GetInt64(1), Rank = r.GetInt32(2), Rights = (uint)r.GetInt64(3),
            GivenExperience = r.GetInt64(4), ExperiencePercent = r.GetInt32(5), Warned = r.GetInt32(6) != 0, LastSeen = At(r.GetString(7)),
        });
        Read(connection, "SELECT Id, GuildId, MapId, CellId, SubArea, FirstName, LastName, HiredBy, HirerName, HiredAt, SafeUntil, Kamas, Experience " +
            "FROM Dofus2GuildCollectors;", r => _collectors[r.GetInt64(0)] = new Dofus2Collector
        {
            Id = r.GetInt64(0), GuildId = r.GetInt64(1), MapId = r.GetInt64(2), CellId = r.GetInt32(3), SubArea = r.GetInt32(4),
            FirstName = r.GetInt32(5), LastName = r.GetInt32(6), HiredBy = r.GetInt64(7), HirerName = r.GetString(8),
            HiredAt = At(r.GetString(9)), SafeUntil = At(r.GetString(10)), Kamas = r.GetInt64(11), Experience = r.GetInt64(12),
        });
        Read(connection, "SELECT GuildId, SubArea, At FROM Dofus2GuildHires;", r => _hires[(r.GetInt64(0), r.GetInt32(1))] = At(r.GetString(2)));
        Read(connection, "SELECT SubArea, MapId, CellId, Side, PlacedAt, PlacedBy FROM Dofus2Prisms WHERE ServerId = $server;", r =>
            _prisms[r.GetInt32(0)] = new Dofus2Prism(r.GetInt32(0), r.GetInt64(1), r.GetInt32(2), r.GetInt32(3), At(r.GetString(4)), r.GetInt64(5)));
        _loaded = true;
    }

    private static T With<T>(Func<T> work) { lock (Gate) { Load(); return work(); } }
    private static void With(Action work) { lock (Gate) { Load(); work(); } }

    /// <summary>A change of who is in what: all of it or none, and part of the move of goods under way if there is one.</summary>
    private static T Change<T>(Func<T> work) => Dofus2Ledger.Together(() =>
    {
        Load();
        var (guilds, members, collectors, prisms, hires) = (_guilds.ToDictionary(), _members.ToDictionary(), _collectors.ToDictionary(),
            _prisms.ToDictionary(), _hires.ToDictionary());
        Dofus2Ledger.Undo(() => (_guilds, _members, _collectors, _prisms, _hires) = (guilds, members, collectors, prisms, hires));
        return work();
    });

    // ----- guilds ---------------------------------------------------------------------------------------------

    public static Dofus2Guild? Guild(long id) => With(() => _guilds.GetValueOrDefault(id));

    public static Dofus2Guild? GuildOf(long characterId) =>
        With(() => _members.TryGetValue(characterId, out var member) ? _guilds.GetValueOrDefault(member.GuildId) : null);

    public static bool NameTaken(string name, long except = 0) =>
        With(() => _guilds.Values.Any(g => g.Id != except && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)));

    public static bool EmblemTaken(GuildEmblem e, long except = 0) => With(() => _guilds.Values.Any(g => g.Id != except
        && g.SymbolShape == e.SymbolShape && g.SymbolColor == e.SymbolColor && g.BackgroundShape == e.BackgroundShape && g.BackgroundColor == e.BackgroundColor));

    /// <summary>A new guild with its leader, or null if the leader already has one or the name went meanwhile.</summary>
    public static Dofus2Guild? Create(string name, GuildEmblem e, long leaderId) => Change(() =>
    {
        if (_members.ContainsKey(leaderId) || NameTaken(name)) return null;
        var fresh = new Dofus2Guild();
        long id = Insert("INSERT INTO Dofus2Guilds (ServerId, Name, SymbolShape, SymbolColor, BackgroundShape, BackgroundColor, Pods, Prospecting, Wisdom, MaxCollectors) " +
            "VALUES ($s, $n, $a, $b, $c, $d, $p, $r, $w, $m);", ("$s", Dofus2Settings.CharacterServerId), ("$n", name), ("$a", e.SymbolShape),
            ("$b", e.SymbolColor), ("$c", e.BackgroundShape), ("$d", e.BackgroundColor), ("$p", fresh.Pods), ("$r", fresh.Prospecting),
            ("$w", fresh.Wisdom), ("$m", fresh.MaxCollectors));
        var guild = _guilds[id] = new Dofus2Guild
        {
            Id = id, Name = name, SymbolShape = e.SymbolShape, SymbolColor = e.SymbolColor, BackgroundShape = e.BackgroundShape, BackgroundColor = e.BackgroundColor,
        };
        Join(id, leaderId, Dofus2GuildRules.LeaderRank, Dofus2GuildRules.Boss);
        return guild;
    });

    public static void Save(Dofus2Guild g) => With(() => Run("UPDATE Dofus2Guilds SET Name = $n, SymbolShape = $a, SymbolColor = $b, BackgroundShape = $c, " +
        "BackgroundColor = $d, Experience = $x, BoostPoints = $o, Pods = $p, Prospecting = $r, Wisdom = $w, MaxCollectors = $m, Spells = $l WHERE Id = $i;",
        ("$n", g.Name), ("$a", g.SymbolShape), ("$b", g.SymbolColor), ("$c", g.BackgroundShape), ("$d", g.BackgroundColor), ("$x", g.Experience),
        ("$o", g.BoostPoints), ("$p", g.Pods), ("$r", g.Prospecting), ("$w", g.Wisdom), ("$m", g.MaxCollectors),
        ("$l", SpellsOf(g)), ("$i", g.Id)));

    /// <summary>The spells as they are written, read while nobody buys one.</summary>
    private static string SpellsOf(Dofus2Guild g)
    {
        lock (g) return string.Join(',', g.Spells.Select(s => $"{s.Key}:{s.Value}"));
    }

    /// <summary>What a potion changes of a guild is put back as it is now if the move under way fails.</summary>
    public static void Keep(Dofus2Guild g)
    {
        var (name, shape, color, back, backColor) = (g.Name, g.SymbolShape, g.SymbolColor, g.BackgroundShape, g.BackgroundColor);
        var (points, pods, prospecting, wisdom, collectors) = (g.BoostPoints, g.Pods, g.Prospecting, g.Wisdom, g.MaxCollectors);
        var spells = g.Spells.ToArray();
        Dofus2Ledger.Undo(() =>
        {
            (g.Name, g.SymbolShape, g.SymbolColor, g.BackgroundShape, g.BackgroundColor) = (name, shape, color, back, backColor);
            (g.BoostPoints, g.Pods, g.Prospecting, g.Wisdom, g.MaxCollectors) = (points, pods, prospecting, wisdom, collectors);
            g.Spells.Clear();
            foreach (var (spell, level) in spells) g.Spells[spell] = level;
        });
    }

    /// <summary>The guild and everything of it: the last member has gone.</summary>
    private static void Dissolve(long guildId)
    {
        foreach (var collector in _collectors.Values.Where(c => c.GuildId == guildId).ToList()) Remove(collector);
        Run("DELETE FROM Dofus2Guilds WHERE Id = $g; DELETE FROM Dofus2GuildMembers WHERE GuildId = $g; DELETE FROM Dofus2GuildHires WHERE GuildId = $g;", ("$g", guildId));
        _guilds.Remove(guildId);
        foreach (var key in _hires.Keys.Where(k => k.Guild == guildId).ToList()) _hires.Remove(key);
    }

    // ----- members --------------------------------------------------------------------------------------------

    public static Dofus2GuildMember? Member(long characterId) => With(() => _members.GetValueOrDefault(characterId));

    public static List<Dofus2GuildMember> Members(long guildId) =>
        With(() => _members.Values.Where(m => m.GuildId == guildId).OrderBy(m => m.CharacterId).ToList());

    /// <summary>Null when the character is already in a guild, or that one has as many members as it may.</summary>
    public static Dofus2GuildMember? Join(long guildId, long characterId, int rank, uint rights, int most = int.MaxValue) => Change(() =>
    {
        if (_members.ContainsKey(characterId) || !_guilds.ContainsKey(guildId)) return null;
        if (_members.Values.Count(m => m.GuildId == guildId) >= most) return null;
        var member = new Dofus2GuildMember { CharacterId = characterId, GuildId = guildId, Rank = rank, Rights = rights };
        Run("INSERT INTO Dofus2GuildMembers (CharacterId, GuildId, Rank, Rights, GivenExperience, ExperiencePercent, Warned, LastSeen) " +
            "VALUES ($c, $g, $r, $t, 0, 0, 1, $l);", ("$c", characterId), ("$g", guildId), ("$r", rank), ("$t", (long)rights), ("$l", Text(member.LastSeen)));
        _members[characterId] = member;
        return member;
    });

    public static void Save(Dofus2GuildMember m) => With(() => Run("UPDATE Dofus2GuildMembers SET Rank = $r, Rights = $t, GivenExperience = $x, " +
        "ExperiencePercent = $p, Warned = $w, LastSeen = $l WHERE CharacterId = $c;", ("$r", m.Rank), ("$t", (long)m.Rights), ("$x", m.GivenExperience),
        ("$p", m.ExperiencePercent), ("$w", m.Warned ? 1 : 0), ("$l", Text(m.LastSeen)), ("$c", m.CharacterId)));

    /// <summary>
    /// Takes a character out of its guild. A leader that goes (only a deleted character can, with others left) hands
    /// over to the next in rank; the last one out takes the guild with it. Returns the new leader, if there is one.
    /// </summary>
    public static Dofus2GuildMember? Leave(long characterId) => Change(() =>
    {
        if (!_members.Remove(characterId, out var gone)) return null;
        Run("DELETE FROM Dofus2GuildMembers WHERE CharacterId = $c;", ("$c", characterId));
        var left = _members.Values.Where(m => m.GuildId == gone.GuildId).ToList();
        if (left.Count == 0) Dissolve(gone.GuildId);
        if (left.Count == 0 || gone.Rank != Dofus2GuildRules.LeaderRank) return null;
        var next = left.OrderBy(m => Dofus2GuildRules.OrderOf(m.Rank)).ThenByDescending(m => m.GivenExperience).First();
        var (rank, rights) = (next.Rank, next.Rights);
        Dofus2Ledger.Undo(() => (next.Rank, next.Rights) = (rank, rights));
        next.Rank = Dofus2GuildRules.LeaderRank;
        next.Rights = Dofus2GuildRules.Boss;
        Save(next);
        return next;
    });

    // ----- collectors -----------------------------------------------------------------------------------------

    public static Dofus2Collector? Collector(long id) => With(() => _collectors.GetValueOrDefault(id));
    public static List<Dofus2Collector> CollectorsOf(long guildId) => With(() => _collectors.Values.Where(c => c.GuildId == guildId).OrderBy(c => c.Id).ToList());
    public static Dofus2Collector? CollectorOn(long mapId) => With(() => _collectors.Values.FirstOrDefault(c => c.MapId == mapId));
    public static List<Dofus2Collector> CollectorsIn(int subArea) => With(() => _collectors.Values.Where(c => c.SubArea == subArea).ToList());

    /// <summary>When the guild last put a collector in the territory.</summary>
    public static DateTime? LastHire(long guildId, int subArea) => With(() => _hires.TryGetValue((guildId, subArea), out var at) ? at : (DateTime?)null);

    public static Dofus2Collector Hire(long guildId, long mapId, int cell, int subArea, int firstName, int lastName, long by, string byName, DateTime now) => Change(() =>
    {
        long id = Insert("INSERT INTO Dofus2GuildCollectors (GuildId, MapId, CellId, SubArea, FirstName, LastName, HiredBy, HirerName, HiredAt, SafeUntil) " +
            "VALUES ($g, $m, $c, $s, $f, $l, $b, $n, $a, $a);", ("$g", guildId), ("$m", mapId), ("$c", cell), ("$s", subArea), ("$f", firstName),
            ("$l", lastName), ("$b", by), ("$n", byName), ("$a", Text(now)));
        Run("INSERT OR REPLACE INTO Dofus2GuildHires (GuildId, SubArea, At) VALUES ($g, $s, $a);", ("$g", guildId), ("$s", subArea), ("$a", Text(now)));
        _hires[(guildId, subArea)] = now;
        return _collectors[id] = new Dofus2Collector
        {
            Id = id, GuildId = guildId, MapId = mapId, CellId = cell, SubArea = subArea, FirstName = firstName, LastName = lastName,
            HiredBy = by, HirerName = byName, HiredAt = now, SafeUntil = now,
        };
    });

    public static void Save(Dofus2Collector c) => With(() => Run("UPDATE Dofus2GuildCollectors SET SafeUntil = $s, Kamas = $k, Experience = $x WHERE Id = $i;",
        ("$s", Text(c.SafeUntil)), ("$k", c.Kamas), ("$x", c.Experience), ("$i", c.Id)));

    /// <summary>False when somebody has already taken it off the map: what it holds goes to one hand only.</summary>
    public static bool Remove(Dofus2Collector c) => Change(() =>
    {
        if (!_collectors.Remove(c.Id)) return false;
        Run("DELETE FROM Dofus2GuildCollectors WHERE Id = $i;", ("$i", c.Id));
        foreach (var item in c.Items) Dofus2Items.Consume(item);
        return true;
    });

    // ----- prisms ---------------------------------------------------------------------------------------------

    public static List<Dofus2Prism> Prisms => With(() => _prisms.Values.ToList());
    public static Dofus2Prism? PrismIn(int subArea) => With(() => _prisms.GetValueOrDefault(subArea));

    /// <summary>What a collector holds in kamas and experience is put back as it is now if the move under way fails.</summary>
    public static void Keep(Dofus2Collector c)
    {
        var (kamas, experience) = (c.Kamas, c.Experience);
        Dofus2Ledger.Undo(() => (c.Kamas, c.Experience) = (kamas, experience));
        Dofus2Ledger.Keep(c.Items);
    }

    public static bool Place(Dofus2Prism p) => Change(() =>
    {
        if (!_prisms.TryAdd(p.SubArea, p)) return false;
        Run("INSERT INTO Dofus2Prisms (ServerId, SubArea, MapId, CellId, Side, PlacedAt, PlacedBy) VALUES ($v, $s, $m, $c, $d, $a, $b);",
            ("$v", Dofus2Settings.CharacterServerId), ("$s", p.SubArea), ("$m", p.MapId), ("$c", p.CellId), ("$d", p.Side), ("$a", Text(p.PlacedAt)), ("$b", p.PlacedBy));
        return true;
    });

    public static bool Remove(Dofus2Prism p) => Change(() =>
    {
        if (!_prisms.Remove(p.SubArea)) return false;
        Run("DELETE FROM Dofus2Prisms WHERE ServerId = $v AND SubArea = $s;", ("$v", Dofus2Settings.CharacterServerId), ("$s", p.SubArea));
        return true;
    });
}
