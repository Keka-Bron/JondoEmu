using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Brings the 2.x characters out of the world of a 3.x version, where they used to be kept, into the database that
/// every version opens (dofus2.db). Each version had its own, so the same account may have characters in two: those of
/// the second world to come are added to the first, with other numbers where theirs are taken. What it was brought from
/// is left as it was.
/// </summary>
internal static class Dofus2WorldMove
{
    private const string Characters = "Dofus2Roster", Moved = "Dofus2Moved";

    /// <summary>Tables of the characters alone, by the column that says whose the row is.</summary>
    private static readonly (string Table, string Whose)[] OfCharacters =
    [
        .. new[]
        {
            "Dofus2AlignClocks", "Dofus2Arena", "Dofus2CharacterChanges", "Dofus2ChatChannels", "Dofus2Dopeuls", "Dofus2Extras", "Dofus2HouseVisits",
            "Dofus2Jobs", "Dofus2MarriageNotices", "Dofus2Marriages", "Dofus2MerchantStock", "Dofus2Merchants", "Dofus2Notices", "Dofus2OrdersLeft",
            "Dofus2Presets", "Dofus2Progress", "Dofus2QuestMemory", "Dofus2Quests", "Dofus2Riders", "Dofus2SavePoints", "Dofus2Shortcuts",
            "Dofus2Souls", "CharacterAlignments", "CharacterEmotes",
        }.Select(table => (table, "CharacterId")),
    ];

    /// <summary>Tables of the accounts, where what is already there stays.</summary>
    private static readonly string[] OfAccounts = ["Dofus2LevelWarnings", "AccountContacts", "AccountConnectionWarnings"];

    /// <summary>The effects of an item that are the number of a name (<see cref="Dofus2JobStore.SignatureOf"/>).</summary>
    private static readonly HashSet<int> Signed =
        [Forgemagic.CraftedBy, Forgemagic.ModifiedBy, Dofus2Wraps.WrappedBy, Dofus2Wraps.For, Dofus2Bounties.Target];

    /// <summary>Everybody there has been: the rows of those deleted since the move wait with them.</summary>
    private const string Everybody = "(SELECT Id FROM Dofus2Roster UNION SELECT Id FROM Dofus2Deleted)";

    /// <param name="simulated">Whether an account is a simulated player's.</param>
    /// <param name="worth">What a house costs.</param>
    /// <returns>How many characters came; none when that world had been brought before or had nobody.</returns>
    public static int Bring(string fromConnection, string toConnection, Func<long, bool> simulated, Func<int, long> worth)
    {
        using SqliteConnection from = Open(fromConnection), to = Open(toConnection);
        if (!Exists(from, "Characters") || Number(from, "SELECT COUNT(*) FROM Characters WHERE ServerId = $0;", Dofus2Settings.CharacterServerId) == 0) return 0;

        // Written there before anything is brought: with it, a world is known wherever its folder goes.
        Run(from, $"CREATE TABLE IF NOT EXISTS {Moved} (World TEXT PRIMARY KEY);");
        Run(from, $"INSERT INTO {Moved} SELECT $0 WHERE NOT EXISTS (SELECT 1 FROM {Moved});", Guid.NewGuid().ToString("N"));
        string world = Rows(from, $"SELECT World FROM {Moved};").Select(r => (string)r["World"]!).First();

        using var all = to.BeginTransaction();
        Run(to, Dofus2Roster.Tables + $"CREATE TABLE IF NOT EXISTS {Moved} (World TEXT PRIMARY KEY);");
        if (Number(to, $"SELECT COUNT(*) FROM {Moved} WHERE World = $0;", world) > 0) return 0;
        bool alone = Rows(to, $"SELECT DISTINCT AccountId FROM {Characters};").All(r => simulated((long)r["AccountId"]!));
        int came = alone ? CopyAll(from, to) : new Joining(from, to, simulated, worth).Run();
        Sweep(to);
        Run(to, $"INSERT INTO {Moved} VALUES ($0);", world);
        all.Commit();
        return came;
    }

    private static IEnumerable<Row> CharactersOf(SqliteConnection from)
    {
        const string wanted = "Id, AccountId, Name, Breed, Sex, Level, MapId, CellId, LastConnection, Color1, Color2, Color3, Color4, Color5, Color6";
        string known = string.Join(", ", wanted.Split(", ").Intersect(ColumnsOf(from, "Characters")));
        foreach (var row in Rows(from, $"SELECT {known} FROM Characters WHERE ServerId = {Dofus2Settings.CharacterServerId} ORDER BY Id;"))
        {
            // The old table let these be nothing, and the new one has a value for each.
            foreach (string column in row.Where(c => c.Value is null && !c.Key.StartsWith("Color", StringComparison.Ordinal)).Select(c => c.Key).ToList()) row.Remove(column);
            yield return row;
        }
    }

    /// <summary>Nobody is there yet: everything goes as it is, politics, guilds and simulated players too.</summary>
    private static int CopyAll(SqliteConnection from, SqliteConnection to)
    {
        var tables = Rows(from, "SELECT name FROM sqlite_master WHERE type = 'table' AND name LIKE 'Dofus2%';").Select(r => (string)r["name"]!)
            .Where(t => t is not (Moved or Characters or "Dofus2Deleted")).ToList();
        foreach (string table in tables.Concat(["CharacterAlignments", "CharacterEmotes", "AccountContacts", "AccountConnectionWarnings"]))
        {
            Run(to, $"DROP TABLE IF EXISTS {table};");
            if (!Exists(from, table)) continue;
            Create(from, to, table);
            foreach (var row in Rows(from, $"SELECT * FROM {table};")) Insert(to, table, row);
        }
        if (Exists(from, "sqlite_sequence") && Exists(to, "sqlite_sequence"))
            foreach (var row in Rows(from, "SELECT name, seq FROM sqlite_sequence WHERE name LIKE 'Dofus2%';"))
            {
                Run(to, "DELETE FROM sqlite_sequence WHERE name = $0;", row["name"]);
                Run(to, "INSERT INTO sqlite_sequence (name, seq) VALUES ($0, $1);", row["name"], row["seq"]);
            }

        Run(to, $"DELETE FROM {Characters};");
        int came = 0;
        foreach (var row in CharactersOf(from))
        {
            row["Name"] = FreeName(to, (string)row["Name"]!);
            Insert(to, Characters, row);
            came++;
        }
        return came;
    }

    /// <summary>A name is of one only, and has the shape the client asks for: Name-bis, Name-ter, Name-aa...</summary>
    private static string FreeName(SqliteConnection to, string name)
    {
        const string letters = "abcdefghijklmnopqrstuvwxyz";
        bool Taken(string wanted) => Number(to, $"SELECT COUNT(*) FROM {Characters} WHERE Name = $0;", wanted) > 0;
        return !Taken(name) ? name
            : new[] { "bis", "ter" }.Concat(letters.SelectMany(_ => letters, (a, b) => $"{a}{b}"))
                .Select(end => name.Contains('-') ? name + end : $"{name}-{end}").First(wanted => !Taken(wanted));
    }

    /// <summary>
    /// What is left of somebody or something that is no longer there, as the deletions of before left it, does not come:
    /// every row in the new database is somebody's. A mount whose owner is gone is whose certificate it is.
    /// </summary>
    private static void Sweep(SqliteConnection to)
    {
        foreach (var (table, whose) in OfCharacters.Append(("Dofus2Characters", "CharacterId")).Append(("Dofus2GuildMembers", "CharacterId")).Append(("Dofus2Marriages", "SpouseId")))
            if (Exists(to, table)) Run(to, $"DELETE FROM {table} WHERE {whose} NOT IN {Everybody};");
        if (!Exists(to, "Dofus2Items")) return;
        Run(to, $"DELETE FROM Dofus2Items WHERE CharacterId > 0 AND CharacterId NOT IN {Everybody};");
        long shops = Dofus2CommerceStore.ShopOf(0);
        Run(to, $"DELETE FROM Dofus2Items WHERE CharacterId <= {shops} AND CharacterId > {Dofus2CommerceStore.Lots} AND {shops} - CharacterId NOT IN {Everybody};");
        if (Exists(to, "Dofus2Mounts"))
        {
            foreach (var mount in Rows(to, $"SELECT Id FROM Dofus2Mounts WHERE OwnerId NOT IN {Everybody};").ToList())
            {
                long holder = Holder(Dofus2MountItems.MountEffect, (long)mount["Id"]!);
                if (holder == 0 && Exists(to, "Dofus2Presents"))
                    holder = Rows(to, $"SELECT Id FROM Dofus2Presents WHERE Content LIKE '%[{Dofus2MountItems.MountEffect},{mount["Id"]}]%';")
                        .Select(p => Holder(Dofus2Wraps.Contents, (long)p["Id"]!)).FirstOrDefault();
                long owner = holder >= 0 ? holder
                    : holder <= shops ? shops - holder
                    : Number(to, $"SELECT Id FROM {Characters} WHERE AccountId = $0 ORDER BY Id;", Dofus2CommerceStore.BankOf(0) - holder);
                if (owner > 0) Run(to, "UPDATE Dofus2Mounts SET OwnerId = $1 WHERE Id = $0;", mount["Id"], owner);
                else Run(to, "DELETE FROM Dofus2Mounts WHERE Id = $0;", mount["Id"]);
            }
            Run(to, $"DELETE FROM Dofus2Items WHERE CharacterId <= {Stock(0)} AND CharacterId > {Stock(Trillion)} AND {Stock(0)} - CharacterId NOT IN (SELECT Id FROM Dofus2Mounts);");
        }
        foreach (string sold in new[] { "Dofus2MerchantStock", "Dofus2BidLots" })
            if (Exists(to, sold)) Run(to, $"DELETE FROM {sold} WHERE Uid NOT IN (SELECT Uid FROM Dofus2Items);");

        // The character, bank or shop that has the thing with that effect.
        long Holder(int effect, long value) => Number(to, $"SELECT CharacterId FROM Dofus2Items WHERE CharacterId > {Dofus2CommerceStore.Lots} AND ',' || Effects || ',' LIKE $0;",
            $"%,{effect}:{value},%");
    }

    /// <summary>The owners of things that are no character are each in a trillion of their own, below nothing.</summary>
    private const long Trillion = 1_000_000_000_000;

    private static long Stock(long mount) => new Dofus2Mount { Id = mount, Model = 0, Sheet = new MountSheet() }.StockKey;

    private static long Chest(long id) => new HouseChest { Id = id }.Key;

    /// <summary>
    /// The players of a world added to those of another: characters, what they have, what they have done and what their
    /// account has. Not its guilds, politics, market, paddocks, what lies on the ground, reports nor simulated players.
    /// </summary>
    private sealed class Joining(SqliteConnection from, SqliteConnection to, Func<long, bool> simulated, Func<int, long> worth)
    {
        /// <summary>By the number each had: the characters, the chests and the presents.</summary>
        private readonly Dictionary<long, long> _characters = [], _chests = [], _presents = [];

        /// <summary>The first character of each account, and the account whose bank gets what was in a chest.</summary>
        private readonly Dictionary<long, long> _firstOf = [], _bankOfChest = [];

        private readonly Dictionary<string, string> _renamed = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The mounts that come, each with whose it is now.</summary>
        private readonly Dictionary<long, long> _mounts = [];

        private Dictionary<long, long> _sellers = [];

        /// <summary>What is added to the numbers of the things and of the mounts.</summary>
        private long _uids, _mountIds;

        public int Run()
        {
            _uids = Highest("Dofus2Items", "Uid");
            _mountIds = Highest("Dofus2Mounts", "Id");
            BringCharacters();
            BringHouses();
            _sellers = Both("Dofus2BidLots").ToDictionary(l => (long)l["Uid"]!, l => (long)l["SellerAccount"]!);

            var items = Both("Dofus2Items").Where(i => OwnerOf(i) is not null || IsStock(i)).ToList();
            var mounts = Both("Dofus2Mounts").ToDictionary(m => (long)m["Id"]!);
            Follow(items, mounts);
            foreach (var (id, owner) in _mounts) BringMount(mounts[id], id, owner);
            foreach (var item in items) BringItem(item);

            foreach (var (table, whose) in OfCharacters)
                foreach (var row in Both(table))
                    if (_characters.TryGetValue((long)row[whose]!, out long now))
                    {
                        row[whose] = now;
                        if (Renumber(table, row)) Insert(to, table, row, "INSERT OR REPLACE");
                    }
            BringAccounts();
            return _characters.Count;
        }

        private bool Comes(long account) => !simulated(account);

        /// <summary>What both know of a table; one of an older server may lack some of its columns.</summary>
        private List<Row> Both(string table)
        {
            if (!Exists(from, table)) return [];
            if (!Exists(to, table)) Create(from, to, table);
            return [.. Rows(from, $"SELECT {string.Join(", ", ColumnsOf(from, table).Intersect(ColumnsOf(to, table)))} FROM {table};")];
        }

        /// <summary>The highest number given there so far, even to what is gone.</summary>
        private long Highest(string table, string number) => !Exists(to, table) ? 0
            : Math.Max(Number(to, $"SELECT COALESCE(MAX({number}), 0) FROM {table};"), Number(to, "SELECT COALESCE(MAX(seq), 0) FROM sqlite_sequence WHERE name = $0;", table));

        private void BringCharacters()
        {
            foreach (var row in CharactersOf(from).ToList())
            {
                long account = (long)row["AccountId"]!, before = (long)row["Id"]!;
                if (!Comes(account)) continue;
                long now = Number(to, $"SELECT COUNT(*) FROM {Everybody} WHERE Id = $0;", before) == 0 ? before : Dofus2Roster.NextId(to);
                string name = (string)row["Name"]!, free = FreeName(to, name);
                if (free != name) _renamed[name] = free;
                (row["Id"], row["Name"]) = (now, free);
                Insert(to, Characters, row);
                _characters[before] = now;
                _firstOf.TryAdd(account, now);
            }
            foreach (var row in Both("Dofus2Characters"))
            {
                if (!_characters.TryGetValue((long)row["CharacterId"]!, out long now)) continue;
                row["CharacterId"] = now;
                if (Number(to, "SELECT COUNT(*) FROM Dofus2Characters WHERE WireId = $0;", row["WireId"]) > 0) row.Remove("WireId");
                Insert(to, "Dofus2Characters", row);
            }
        }

        /// <summary>A house that is somebody's there already is paid to whoever had it here, and what its chests held goes to the bank.</summary>
        private void BringHouses()
        {
            var chests = Both("Dofus2HouseChests").ToLookup(c => (long)c["HouseId"]!);
            foreach (var deed in Both("Dofus2Houses"))
            {
                long house = (long)deed["HouseId"]!, account = (long)deed["AccountId"]!;
                if (!Comes(account)) continue;
                bool free = _firstOf.TryGetValue(account, out long first) && Number(to, "SELECT COUNT(*) FROM Dofus2Houses WHERE HouseId = $0;", house) == 0;
                if (free)
                {
                    deed["CharacterId"] = _characters.GetValueOrDefault((long)deed["CharacterId"]!, first);
                    (deed["GuildId"], deed["GuildRights"]) = (0L, 0L);
                    Insert(to, "Dofus2Houses", deed);
                }
                else Pay(account, worth((int)house));
                foreach (var chest in chests[house])
                {
                    long before = (long)chest["Id"]!, kamas = (long)chest["Kamas"]!;
                    if (!free)
                    {
                        _bankOfChest[before] = account;
                        Pay(account, kamas);
                        continue;
                    }
                    Execute("INSERT INTO Dofus2HouseChests (HouseId, Element, Code, Kamas) VALUES ($0, $1, $2, $3) " +
                            "ON CONFLICT (HouseId, Element) DO UPDATE SET Code = $2, Kamas = Kamas + $3;", house, chest["Element"], chest["Code"], kamas);
                    _chests[before] = Number(to, "SELECT Id FROM Dofus2HouseChests WHERE HouseId = $0 AND Element = $1;", house, chest["Element"]);
                }
            }
        }

        private void Pay(long account, long kamas)
        {
            if (kamas <= 0) return;
            Both("Dofus2BankKamas");
            Execute("INSERT INTO Dofus2BankKamas (AccountId, Kamas) VALUES ($0, $1) ON CONFLICT (AccountId) DO UPDATE SET Kamas = Kamas + $1;", account, kamas);
        }

        /// <summary>Whose a thing is from now on, and null for what does not come. What was on sale goes back to its seller's bank.</summary>
        private long? OwnerOf(Row item)
        {
            long owner = (long)item["CharacterId"]!;
            if (owner >= 0) return _characters.TryGetValue(owner, out long character) ? character : null;
            switch (-owner / Trillion)
            {
                case 1:
                    return Comes(Dofus2CommerceStore.BankOf(0) - owner) ? owner : null;
                case 2:
                    return _characters.TryGetValue(Dofus2CommerceStore.ShopOf(0) - owner, out long merchant) ? Dofus2CommerceStore.ShopOf(merchant) : null;
                case 3:
                    return _sellers.TryGetValue((long)item["Uid"]!, out long seller) && Comes(seller) ? Dofus2CommerceStore.BankOf(seller) : null;
                case 4:
                    long chest = Chest(0) - owner;
                    return _chests.TryGetValue(chest, out long kept) ? Chest(kept)
                        : _bankOfChest.TryGetValue(chest, out long account) ? Dofus2CommerceStore.BankOf(account) : null;
                case 5:
                    long mount = Stock(0) - owner;
                    return _mounts.ContainsKey(mount) ? Stock(mount + _mountIds) : null;
                default:
                    // A guild's collector, or the ground of a map.
                    return null;
            }
        }

        private static bool IsStock(Row item) => -(long)item["CharacterId"]! / Trillion == 5;

        /// <summary>The mounts of those who come, and those of the certificates they have, which may be in another's name.</summary>
        private void Follow(List<Row> items, Dictionary<long, Row> mounts)
        {
            foreach (var (id, mount) in mounts)
                if (_characters.TryGetValue((long)mount["OwnerId"]!, out long owner)) _mounts[id] = owner;
            for (int before = -1; before != _mounts.Count;)
            {
                before = _mounts.Count;
                foreach (var item in items)
                    foreach (int mount in MountsIn(EffectsOf((string)item["Effects"]!)))
                        if (mounts.ContainsKey(mount) && !_mounts.ContainsKey(mount) && HolderOf(item) is > 0 and var holder) _mounts[mount] = holder;
            }
        }

        /// <summary>The character who has a thing, wherever it keeps it.</summary>
        private long HolderOf(Row item) => OwnerOf(item) switch
        {
            null => 0,
            > 0 and var character => character,
            { } owner => (-owner / Trillion) switch
            {
                1 => _firstOf.GetValueOrDefault(Dofus2CommerceStore.BankOf(0) - owner),
                2 => Dofus2CommerceStore.ShopOf(0) - owner,
                4 => Number(to, "SELECT CharacterId FROM Dofus2Houses JOIN Dofus2HouseChests USING (HouseId) WHERE Id = $0;", Chest(0) - owner),
                _ => _mounts.GetValueOrDefault(Stock(0) - owner - _mountIds),
            },
        };

        private IEnumerable<int> MountsIn(IEnumerable<(int Id, int Value)> effects)
        {
            foreach (var (id, value) in effects)
            {
                if (id == Dofus2MountItems.MountEffect) yield return value;
                if (id != Dofus2Wraps.Contents) continue;
                foreach (int inside in ContentOf(value).SelectMany(i => MountsIn(i.Effects.Select(e => (e[0], e[1]))))) yield return inside;
            }
        }

        private void BringMount(Row mount, long id, long owner)
        {
            var sheet = JsonSerializer.Deserialize<MountSheet>((string)mount["Data"]!) ?? new MountSheet();
            sheet.OwnerName = _renamed.GetValueOrDefault(sheet.OwnerName, sheet.OwnerName);
            // Its paddock is not in this world, or is another guild's.
            if ((MountPlace)(long)mount["Place"]! == MountPlace.Paddock) (mount["Place"], sheet.Cell) = ((long)MountPlace.Shed, 0);
            (mount["Id"], mount["OwnerId"], mount["Map"], mount["Data"]) = (id + _mountIds, owner, 0L, JsonSerializer.Serialize(sheet));
            Insert(to, "Dofus2Mounts", mount);
        }

        private void BringItem(Row item)
        {
            if (OwnerOf(item) is not { } owner) return;
            // Out of a shop or a chest into the bank.
            if (owner < 0 && owner != (long)item["CharacterId"]! && -owner / Trillion == 1) item["Position"] = (long)Dofus2Items.Bag;
            (item["CharacterId"], item["Uid"]) = (owner, (long)item["Uid"]! + _uids);
            item["Effects"] = string.Join(',', EffectsOf((string)item["Effects"]!).Select(e => $"{e.Id}:{Renumbered(e.Id, e.Value)}"));
            Insert(to, "Dofus2Items", item);
        }

        private static IEnumerable<(int Id, int Value)> EffectsOf(string text) => text.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Split(':')).Where(e => e.Length == 2 && int.TryParse(e[0], out _) && int.TryParse(e[1], out _)).Select(e => (int.Parse(e[0]), int.Parse(e[1])));

        /// <summary>An effect that is the number of a mount, a name or a present, as it is from now on.</summary>
        private long Renumbered(int effect, int value) => value <= 0 ? value
            : effect == Dofus2MountItems.MountEffect ? value + _mountIds
            : effect == Dofus2Wraps.Contents ? PresentOf(value)
            : Signed.Contains(effect) ? SignatureOf(value) : value;

        private long SignatureOf(int before)
        {
            if (!Exists(from, "Dofus2Signatures")) return 0;
            if (Rows(from, $"SELECT Name FROM Dofus2Signatures WHERE Id = {before};").Select(r => (string)r["Name"]!).FirstOrDefault() is not { } name) return 0;
            if (!Exists(to, "Dofus2Signatures")) Create(from, to, "Dofus2Signatures");
            name = _renamed.GetValueOrDefault(name, name);
            Execute("INSERT OR IGNORE INTO Dofus2Signatures (Name) VALUES ($0);", name);
            return Number(to, "SELECT Id FROM Dofus2Signatures WHERE Name = $0;", name);
        }

        /// <summary>What a present holds, as <see cref="Dofus2Wraps"/> writes it.</summary>
        private sealed record Inside(int Gid, int Quantity, int[][] Effects);

        private List<Inside> ContentOf(int present) => !Exists(from, "Dofus2Presents") ? []
            : Rows(from, $"SELECT Content FROM Dofus2Presents WHERE Id = {present};").Select(r => JsonSerializer.Deserialize<List<Inside>>((string)r["Content"]!)!).FirstOrDefault() ?? [];

        private long PresentOf(int before)
        {
            if (_presents.TryGetValue(before, out long known)) return known;
            var content = ContentOf(before).Select(i => i with { Effects = [.. i.Effects.Select(e => new[] { e[0], (int)Renumbered(e[0], e[1]) })] }).ToList();
            if (!Exists(to, "Dofus2Presents")) Create(from, to, "Dofus2Presents");
            return _presents[before] = Insert(to, "Dofus2Presents", new Row { ["Content"] = JsonSerializer.Serialize(content) });
        }

        /// <summary>The numbers and names that a character's row has inside; false when it does not come.</summary>
        private bool Renumber(string table, Row row)
        {
            switch (table)
            {
                case "Dofus2Marriages":
                    if (!_characters.TryGetValue((long)row["SpouseId"]!, out long spouse)) return false;
                    row["SpouseId"] = spouse;
                    row["Name"] = _renamed.GetValueOrDefault((string)row["Name"]!, (string)row["Name"]!);
                    break;
                case "Dofus2Merchants":
                    // It leaves the map, where another may be by now: the kamas wait for its owner, and the goods in the stock.
                    row["MapId"] = 0L;
                    row["Name"] = _renamed.GetValueOrDefault((string)row["Name"]!, (string)row["Name"]!);
                    break;
                case "Dofus2MerchantStock":
                    row["Uid"] = (long)row["Uid"]! + _uids;
                    break;
                case "Dofus2Shortcuts" when (long)row["Kind"]! == 0 && (long)row["Value"]! > 0:
                    row["Value"] = (long)row["Value"]! + _uids;
                    break;
                case "Dofus2Presets":
                    row["Items"] = string.Join(',', ((string)row["Items"]!).Split(',', StringSplitOptions.RemoveEmptyEntries)
                        .Select(i => i.Split(':')).Select(i => $"{i[0]}:{i[1]}:{long.Parse(i[2]) + _uids}"));
                    break;
            }
            return true;
        }

        private void BringAccounts()
        {
            foreach (var row in Both("Dofus2BankKamas").Where(r => Comes((long)r["AccountId"]!))) Pay((long)row["AccountId"]!, (long)row["Kamas"]!);
            foreach (string table in new[] { "Dofus2Gifts", "Dofus2CommerceNews" })
                foreach (var row in Both(table).Where(r => Comes((long)r["AccountId"]!)))
                {
                    row.Remove("Id");
                    if (row.TryGetValue("CharacterId", out var who) && who is long and not 0)
                    {
                        if (!_characters.TryGetValue((long)who, out long now)) continue;
                        row["CharacterId"] = now;
                    }
                    Insert(to, table, row);
                }
            foreach (string table in OfAccounts)
                foreach (var row in Both(table).Where(r => Comes((long)r["AccountId"]!))) Insert(to, table, row, "INSERT OR IGNORE");
        }

        private void Execute(string sql, params object?[] values) => Dofus2WorldMove.Run(to, sql, values);
    }

    // ----- the databases --------------------------------------------------------------------------------------

    private static SqliteConnection Open(string connection)
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }

    private static bool Exists(SqliteConnection db, string table) => Number(db, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $0;", table) > 0;

    private static void Create(SqliteConnection from, SqliteConnection to, string table) =>
        Run(to, (string)Rows(from, $"SELECT sql FROM sqlite_master WHERE type = 'table' AND name = '{table}';").Single()["sql"]!);

    private static List<string> ColumnsOf(SqliteConnection db, string table) =>
        [.. Rows(db, $"SELECT name FROM pragma_table_info('{table}');").Select(r => (string)r["name"]!)];

    private static IEnumerable<Row> Rows(SqliteConnection db, string sql)
    {
        using var command = Command(db, sql, []);
        using var row = command.ExecuteReader();
        while (row.Read())
            yield return Enumerable.Range(0, row.FieldCount).ToDictionary(row.GetName, at => row.IsDBNull(at) ? null : row.GetValue(at));
    }

    /// <returns>The number of the row.</returns>
    private static long Insert(SqliteConnection db, string table, Row row, string how = "INSERT")
    {
        Run(db, $"{how} INTO {table} ({string.Join(", ", row.Keys)}) VALUES ({string.Join(", ", row.Keys.Select((_, at) => $"${at}"))});", [.. row.Values]);
        return Number(db, "SELECT last_insert_rowid();");
    }

    private static long Number(SqliteConnection db, string sql, params object?[] values)
    {
        using var command = Command(db, sql, values);
        return command.ExecuteScalar() is long number ? number : 0;
    }

    private static void Run(SqliteConnection db, string sql, params object?[] values)
    {
        using var command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, object?[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        for (int at = 0; at < values.Length; at++) command.Parameters.AddWithValue($"${at}", values[at] ?? DBNull.Value);
        return command;
    }
}
