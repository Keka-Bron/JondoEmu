using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The 2.x characters of the world of each version, brought to one database for all of them.</summary>
public sealed class Dofus2WorldMoveTests : IDisposable
{
    private const long Account = 3, Bot = 90, Bank = -1_000_000_000_000, Shop = -2_000_000_000_000, Lots = -3_000_000_000_000,
        Chest = -4_000_000_000_000, Stock = -5_000_000_000_000, Collector = -9_000_000_000_000;

    private const int Hat = 2021, Certificate = 7806, Present = 9000, House = 435491, Worth = 5000;

    private readonly string _folder = Directory.CreateTempSubdirectory("dofus2-move").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, true);
    }

    private string At(string file) => "Data Source=" + Path.Combine(_folder, file).Replace('\\', '/');

    private static SqliteConnection Open(string db)
    {
        var connection = new SqliteConnection(db);
        connection.Open();
        return connection;
    }

    private static void Run(string db, string sql)
    {
        using var connection = Open(db);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    /// <summary>Each row as its values with a bar between.</summary>
    private static List<string> Read(string db, string sql)
    {
        using var connection = Open(db);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var row = command.ExecuteReader();
        var rows = new List<string>();
        while (row.Read()) rows.Add(string.Join('|', Enumerable.Range(0, row.FieldCount).Select(i => row.IsDBNull(i) ? "" : row.GetValue(i))));
        return rows;
    }

    private static string One(string db, string sql) => Assert.Single(Read(db, sql));

    private int Bring(string world) => Dofus2WorldMove.Bring(world, At("dofus2.db"), account => account == Bot, house => house == House ? Worth : 0);

    private const string Tables = """
        CREATE TABLE Characters (Id INTEGER PRIMARY KEY, AccountId INTEGER, Name TEXT, Breed INTEGER, Sex INTEGER, Level INTEGER, Experience INTEGER,
            MapId INTEGER, CellId INTEGER, ServerId INTEGER, HeadId INTEGER, LastConnection TEXT, Color1 INTEGER, Color2 INTEGER, Color3 INTEGER,
            Color4 INTEGER, Color5 INTEGER, Color6 INTEGER);
        CREATE TABLE CharacterAlignments (CharacterId INTEGER PRIMARY KEY, Side INTEGER NOT NULL, Grade INTEGER NOT NULL DEFAULT 0,
            ChangedMs INTEGER NOT NULL DEFAULT 0, Pvp INTEGER NOT NULL DEFAULT 0, Honour INTEGER NOT NULL DEFAULT 0, Dishonour INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE CharacterEmotes (CharacterId INTEGER NOT NULL, EmoteId INTEGER NOT NULL, PRIMARY KEY (CharacterId, EmoteId));
        CREATE TABLE AccountContacts (AccountId INTEGER NOT NULL, OtherId INTEGER NOT NULL, Kind INTEGER NOT NULL, PRIMARY KEY (AccountId, OtherId, Kind));
        CREATE TABLE Dofus2Characters (WireId INTEGER PRIMARY KEY AUTOINCREMENT, CharacterId INTEGER NOT NULL UNIQUE);
        CREATE TABLE Dofus2Items (Uid INTEGER PRIMARY KEY AUTOINCREMENT, CharacterId INTEGER NOT NULL, Gid INTEGER NOT NULL, Quantity INTEGER NOT NULL,
            Position INTEGER NOT NULL, Effects TEXT NOT NULL DEFAULT '');
        CREATE TABLE Dofus2Progress (CharacterId INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL DEFAULT 0, Spells TEXT NOT NULL DEFAULT '');
        CREATE TABLE Dofus2Jobs (CharacterId INTEGER NOT NULL, JobId INTEGER NOT NULL, Experience INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (CharacterId, JobId));
        CREATE TABLE Dofus2Signatures (Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL UNIQUE);
        CREATE TABLE Dofus2Presents (Id INTEGER PRIMARY KEY AUTOINCREMENT, Content TEXT NOT NULL);
        CREATE TABLE Dofus2Quests (CharacterId INTEGER NOT NULL, QuestId INTEGER NOT NULL, StepId INTEGER NOT NULL, Done TEXT NOT NULL DEFAULT '',
            Finished INTEGER NOT NULL DEFAULT 0, PRIMARY KEY (CharacterId, QuestId));
        CREATE TABLE Dofus2Souls (CharacterId INTEGER PRIMARY KEY, Energy INTEGER NOT NULL, State INTEGER NOT NULL, LeftAt TEXT);
        CREATE TABLE Dofus2Presets (CharacterId INTEGER NOT NULL, PresetId INTEGER NOT NULL, SymbolId INTEGER NOT NULL, Items TEXT NOT NULL, PRIMARY KEY (CharacterId, PresetId));
        CREATE TABLE Dofus2Shortcuts (CharacterId INTEGER NOT NULL, Bar INTEGER NOT NULL, Slot INTEGER NOT NULL, Kind INTEGER NOT NULL, Value INTEGER NOT NULL,
            Gid INTEGER NOT NULL, PRIMARY KEY (CharacterId, Bar, Slot));
        CREATE TABLE Dofus2BankKamas (AccountId INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL);
        CREATE TABLE Dofus2BidLots (Uid INTEGER PRIMARY KEY, House INTEGER NOT NULL, SellerAccount INTEGER NOT NULL, Price INTEGER NOT NULL, ListedAt INTEGER NOT NULL);
        CREATE TABLE Dofus2MerchantStock (Uid INTEGER PRIMARY KEY, CharacterId INTEGER NOT NULL, Price INTEGER NOT NULL);
        CREATE TABLE Dofus2Merchants (CharacterId INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, MapId INTEGER NOT NULL, Name TEXT NOT NULL, Kamas INTEGER NOT NULL);
        CREATE TABLE Dofus2CommerceNews (Id INTEGER PRIMARY KEY AUTOINCREMENT, AccountId INTEGER NOT NULL, CharacterId INTEGER NOT NULL, MsgId INTEGER NOT NULL, Parameters TEXT NOT NULL);
        CREATE TABLE Dofus2Houses (HouseId INTEGER PRIMARY KEY, AccountId INTEGER NOT NULL, CharacterId INTEGER NOT NULL, Owner TEXT NOT NULL,
            Price INTEGER NOT NULL DEFAULT 0, Code TEXT NOT NULL DEFAULT '', GuildId INTEGER NOT NULL DEFAULT 0, GuildRights INTEGER NOT NULL DEFAULT 0);
        CREATE TABLE Dofus2HouseChests (Id INTEGER PRIMARY KEY AUTOINCREMENT, HouseId INTEGER NOT NULL, Element INTEGER NOT NULL, Code TEXT NOT NULL DEFAULT '',
            Kamas INTEGER NOT NULL DEFAULT 0, UNIQUE (HouseId, Element));
        CREATE TABLE Dofus2Mounts (Id INTEGER PRIMARY KEY AUTOINCREMENT, Model INTEGER NOT NULL, OwnerId INTEGER NOT NULL, Place INTEGER NOT NULL,
            Map INTEGER NOT NULL DEFAULT 0, Data TEXT NOT NULL);
        CREATE TABLE Dofus2Marriages (CharacterId INTEGER PRIMARY KEY, SpouseId INTEGER NOT NULL, AccountId INTEGER NOT NULL, Name TEXT NOT NULL);
        CREATE TABLE Dofus2Guilds (Id INTEGER PRIMARY KEY AUTOINCREMENT, ServerId INTEGER NOT NULL, Name TEXT NOT NULL COLLATE NOCASE, UNIQUE (ServerId, Name));
        CREATE TABLE Dofus2GuildMembers (CharacterId INTEGER PRIMARY KEY, GuildId INTEGER NOT NULL);
        """;

    /// <summary>
    /// A world of two players of an account, a simulated one and somebody of the 3.x game, where the first has something
    /// of everything. The same numbers in every world that is made.
    /// </summary>
    private string World(string file, string name = "Belnador", int house = House)
    {
        string db = At(file), sheet = $$"""{"OwnerName":"{{name}}","Cell":9}""", plain = "{}",
            wrapped = $$"""[{"Gid":{{Certificate}},"Quantity":1,"Effects":[[995,3],[988,6]]}]""";
        Run(db, Tables + $"""
            INSERT INTO Characters (Id, AccountId, Name, Breed, Sex, Level, Experience, MapId, CellId, ServerId, LastConnection, Color1) VALUES
                (1000001, {Account}, 'Newer', 1, 0, 200, 0, 1, 1, 290, '', NULL),
                (1000002, {Account}, '{name}', 8, 1, 60, 0, 80216580, 300, 2706, '2026-12-01T10:00:00.000+01:00', 7),
                (1000003, {Account}, 'Amistela', 9, 0, 12, 0, 80216068, 283, 2706, NULL, NULL),
                (1000004, {Bot}, 'Jondobot-Aaa', 3, 0, 40, 0, 1, 1, 2706, '', NULL);
            INSERT INTO CharacterAlignments (CharacterId, Side, Honour) VALUES (1000001, 4, 9), (1000002, 3, 500);
            INSERT INTO CharacterEmotes VALUES (1000001, 88), (1000002, 7);
            INSERT INTO AccountContacts VALUES ({Account}, 4, 0);
            INSERT INTO Dofus2Characters VALUES (1, 1000002), (2, 1000003), (3, 1000004), (4, 1999999);
            INSERT INTO Dofus2Signatures VALUES (5, 'Amistela'), (6, '{name}');
            INSERT INTO Dofus2Presents VALUES (2, '{wrapped}');
            INSERT INTO Dofus2Items (Uid, CharacterId, Gid, Quantity, Position, Effects) VALUES
                (1, 1000002, {Hat}, 1, 6, '118:5,988:6'), (2, 1000002, {Certificate}, 1, 63, '995:2'), (3, 1000002, {Present}, 1, 63, '1082:5,-21:2,1086:6'),
                (4, {Bank - Account}, 100, 7, 63, ''), (5, {Shop - 1000002}, 101, 2, 63, ''), (6, {Lots}, 102, 3, 63, ''), (7, {Lots}, 103, 3, 63, ''),
                (8, {Chest - 9}, 104, 4, 63, ''), (9, {Stock - 1}, 105, 5, 63, ''), (10, {Collector - 1}, 106, 6, 63, ''),
                (11, 1000004, 107, 1, 63, ''), (12, 1999999, 108, 1, 63, ''), (13, 1000003, 109, 1, 63, ''), (14, -80216580, 110, 1, 317, '');
            INSERT INTO Dofus2Progress VALUES (1000002, 1234, '141:3'), (1000003, 5, ''), (1000004, 1, '');
            INSERT INTO Dofus2Jobs VALUES (1000002, 28, 20030);
            INSERT INTO Dofus2Quests VALUES (1000002, 183, 0, '', 1);
            INSERT INTO Dofus2Souls VALUES (1000002, 6400, 0, NULL);
            INSERT INTO Dofus2Presets VALUES (1000002, 0, 1, '6:{Hat}:1');
            INSERT INTO Dofus2Shortcuts VALUES (1000002, 0, 0, 0, 1, {Hat}), (1000002, 1, 0, 4, 141, 0);
            INSERT INTO Dofus2BankKamas VALUES ({Account}, 50), ({Bot}, 7);
            INSERT INTO Dofus2BidLots VALUES (6, 1, {Account}, 10, 0), (7, 1, {Bot}, 10, 0);
            INSERT INTO Dofus2MerchantStock VALUES (5, 1000002, 33);
            INSERT INTO Dofus2Merchants VALUES (1000002, {Account}, 4242, '{name}', 77);
            INSERT INTO Dofus2CommerceNews VALUES (1, {Account}, 0, 65, '1'), (2, {Account}, 1000002, 226, '2');
            INSERT INTO Dofus2Houses VALUES ({house}, {Account}, 1000002, 'nick', 0, '', 1, 3);
            INSERT INTO Dofus2HouseChests VALUES (9, {house}, 11, '42', 600);
            INSERT INTO Dofus2Mounts VALUES (1, 6, 1000002, 3, 297, '{sheet}'), (2, 6, 1000004, 1, 0, '{plain}'), (3, 6, 1999999, 1, 0, '{plain}'),
                (4, 6, 1000004, 2, 0, '{plain}'), (5, 6, 1999999, 2, 0, '{plain}');
            INSERT INTO Dofus2Marriages VALUES (1000002, 1000003, {Account}, '{name}'), (1000003, 1000002, {Account}, 'Amistela');
            INSERT INTO Dofus2Guilds VALUES (1, 2706, 'Guild');
            INSERT INTO Dofus2GuildMembers VALUES (1000002, 1), (1999999, 1);
            """);
        return db;
    }

    private const string Everybody = "SELECT Id FROM Dofus2Roster";

    /// <summary>Every row that says whose it is, or what thing, says somebody or something that is there.</summary>
    private void NothingHangs()
    {
        string now = At("dofus2.db");
        foreach (string table in Read(now, "SELECT m.name FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type = 'table' AND p.name = 'CharacterId';")
                     .Where(t => t is not ("Dofus2Items" or "Dofus2CommerceNews")))
            Assert.Empty(Read(now, $"SELECT CharacterId FROM {table} WHERE CharacterId NOT IN ({Everybody});"));
        Assert.Empty(Read(now, $"SELECT Id FROM Dofus2CommerceNews WHERE CharacterId <> 0 AND CharacterId NOT IN ({Everybody});"));
        Assert.Empty(Read(now, $"SELECT Id FROM Dofus2Mounts WHERE OwnerId NOT IN ({Everybody});"));
        Assert.Empty(Read(now, $"SELECT CharacterId FROM Dofus2Marriages WHERE SpouseId NOT IN ({Everybody});"));
        Assert.Empty(Read(now, "SELECT Uid FROM Dofus2MerchantStock WHERE Uid NOT IN (SELECT Uid FROM Dofus2Items);"));
        Assert.Empty(Read(now, "SELECT Uid FROM Dofus2BidLots WHERE Uid NOT IN (SELECT Uid FROM Dofus2Items);"));
        var mounts = Read(now, "SELECT Id FROM Dofus2Mounts;").Select(long.Parse).ToHashSet();
        var chests = Read(now, "SELECT Id FROM Dofus2HouseChests;").Select(long.Parse).ToHashSet();
        var people = Read(now, Everybody).Select(long.Parse).ToHashSet();
        foreach (long owner in Read(now, "SELECT DISTINCT CharacterId FROM Dofus2Items;").Select(long.Parse))
            Assert.True(owner switch
            {
                > 0 => people.Contains(owner),
                <= Collector => true,
                <= Stock => mounts.Contains(Stock - owner),
                <= Chest => chests.Contains(Chest - owner),
                <= Lots => true,
                <= Shop => people.Contains(Shop - owner),
                _ => true,
            }, $"{owner} is nobody");
        foreach (string effects in Read(now, "SELECT Effects FROM Dofus2Items WHERE Effects <> '';"))
            foreach (var (id, value) in effects.Split(',').Select(e => e.Split(':')).Select(e => (int.Parse(e[0]), long.Parse(e[1]))))
                if (id == 995) Assert.Contains(value, mounts);
                else if (id == -21) Assert.Single(Read(now, $"SELECT Id FROM Dofus2Presents WHERE Id = {value};"));
                else if (id is 988 or 1082 or 1086) Assert.Single(Read(now, $"SELECT Id FROM Dofus2Signatures WHERE Id = {value};"));
    }

    [Fact]
    public void The_first_world_comes_as_it_is_and_only_once()
    {
        string world = World("world.db"), now = At("dofus2.db");

        Assert.Equal(3, Bring(world));
        Assert.Equal(0, Bring(world));

        // The simulated one too, and nobody of the 3.x game.
        Assert.Equal(["1000002|3|Belnador|8|1|60|80216580|300|7", "1000003|3|Amistela|9|0|12|80216068|283|", "1000004|90|Jondobot-Aaa|3|0|40|1|1|"],
            Read(now, "SELECT Id, AccountId, Name, Breed, Sex, Level, MapId, CellId, Color1 FROM Dofus2Roster ORDER BY Id;"));
        Assert.Equal("1000002|3|500", One(now, "SELECT CharacterId, Side, Honour FROM CharacterAlignments;"));
        Assert.Equal("1000002|7", One(now, "SELECT * FROM CharacterEmotes;"));
        Assert.Equal("3|4|0", One(now, "SELECT * FROM AccountContacts;"));
        Assert.Equal(["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "13", "14"], Read(now, "SELECT Uid FROM Dofus2Items ORDER BY Uid;"));
        Assert.Equal("118:5,988:6", One(now, "SELECT Effects FROM Dofus2Items WHERE Uid = 1;"));
        Assert.Equal("1000002|4242|77", One(now, "SELECT CharacterId, MapId, Kamas FROM Dofus2Merchants;"));
        Assert.Equal("1000002|1", One(now, "SELECT * FROM Dofus2GuildMembers;"));
        // Of the two mounts of somebody deleted before, the one whose certificate is in a present is now whose the present is.
        Assert.Equal(["1|1000002", "2|1000004", "3|1000002", "4|1000004"], Read(now, "SELECT Id, OwnerId FROM Dofus2Mounts ORDER BY Id;"));
        Assert.Equal("14", One(now, "SELECT seq FROM sqlite_sequence WHERE name = 'Dofus2Items';"));

        // What it came from stays there.
        Assert.Equal("4", One(world, "SELECT COUNT(*) FROM Characters;"));
        Assert.Equal("14", One(world, "SELECT COUNT(*) FROM Dofus2Items;"));
    }

    [Fact]
    public void A_world_with_nobody_brings_nothing_and_is_asked_again()
    {
        string world = World("world.db");
        Run(world, "UPDATE Characters SET ServerId = 1 WHERE ServerId = 2706;");
        Assert.Equal(0, Bring(world));
        Run(world, "UPDATE Characters SET ServerId = 2706 WHERE ServerId = 1;");
        Assert.Equal(3, Bring(world));
    }

    [Fact]
    public void The_players_of_a_second_world_join_those_of_the_first()
    {
        string now = At("dofus2.db");
        string first = World("a.db"), second = World("b.db");
        Assert.Equal(3, Bring(first));
        Assert.Equal(2, Bring(second));
        Assert.Equal(0, Bring(second));
        Assert.Equal(0, Bring(first));

        var ids = Read(now, $"SELECT Id FROM Dofus2Roster WHERE AccountId = {Account} ORDER BY Id;").Select(long.Parse).ToList();
        Assert.Equal([1000002, 1000003, Dofus2Roster.FirstId + 1, Dofus2Roster.FirstId + 2], ids);
        long mine = ids[2], wife = ids[3];
        Assert.Equal([$"{mine}|Belnador-bis|60", $"{wife}|Amistela-bis|12"], Read(now, $"SELECT Id, Name, Level FROM Dofus2Roster WHERE Id >= {mine} ORDER BY Id;"));
        Assert.Equal("90", One(now, "SELECT AccountId FROM Dofus2Roster WHERE Name LIKE 'Jondobot%';"));
        NothingHangs();

        // What they are and have done.
        foreach (long id in new[] { 1000002, mine })
        {
            Assert.Equal("1234|141:3", One(now, $"SELECT Kamas, Spells FROM Dofus2Progress WHERE CharacterId = {id};"));
            Assert.Equal("28|20030", One(now, $"SELECT JobId, Experience FROM Dofus2Jobs WHERE CharacterId = {id};"));
            Assert.Equal("183|1", One(now, $"SELECT QuestId, Finished FROM Dofus2Quests WHERE CharacterId = {id};"));
            Assert.Equal("6400", One(now, $"SELECT Energy FROM Dofus2Souls WHERE CharacterId = {id};"));
            Assert.Equal("500", One(now, $"SELECT Honour FROM CharacterAlignments WHERE CharacterId = {id};"));
            Assert.Equal("7", One(now, $"SELECT EmoteId FROM CharacterEmotes WHERE CharacterId = {id};"));

            // The preset and the bar still mean the same hat.
            string hat = One(now, $"SELECT Uid FROM Dofus2Items WHERE CharacterId = {id} AND Gid = {Hat};");
            Assert.Equal($"6:{Hat}:{hat}", One(now, $"SELECT Items FROM Dofus2Presets WHERE CharacterId = {id};"));
            Assert.Equal([hat, "141"], Read(now, $"SELECT Value FROM Dofus2Shortcuts WHERE CharacterId = {id} ORDER BY Bar;"));
            Assert.Equal("33", One(now, $"SELECT Price FROM Dofus2MerchantStock JOIN Dofus2Items USING (Uid) WHERE Dofus2Items.CharacterId = {Shop - id} AND Gid = 101;"));
        }
        Assert.Equal([$"{mine}|{wife}|Belnador-bis", $"{wife}|{mine}|Amistela-bis"], Read(now, $"SELECT CharacterId, SpouseId, Name FROM Dofus2Marriages WHERE CharacterId >= {mine} ORDER BY 1;"));
        Assert.Equal($"{mine}|0|Belnador-bis|77", One(now, $"SELECT CharacterId, MapId, Name, Kamas FROM Dofus2Merchants WHERE CharacterId = {mine};"));

        // Signed by whom it was signed, by the name each has now.
        string Signer(string gid, int effect) => One(now, $"SELECT Name FROM Dofus2Signatures WHERE Id = {
            One(now, $"SELECT Effects FROM Dofus2Items WHERE CharacterId = {mine} AND Gid = {gid};").Split(',').First(e => e.StartsWith(effect + ":")).Split(':')[1]};");
        Assert.Equal(("Belnador-bis", "Amistela-bis", "Belnador-bis"), (Signer($"{Hat}", 988), Signer($"{Present}", 1082), Signer($"{Present}", 1086)));

        // Its mount out of the paddock with what it carries, the one of the certificate, and the one inside the present.
        var mounts = Read(now, $"SELECT Id FROM Dofus2Mounts WHERE OwnerId = {mine} ORDER BY Id;").Select(long.Parse).ToList();
        Assert.Equal(3, mounts.Count);
        Assert.Equal("2|0", One(now, $"SELECT Place, Map FROM Dofus2Mounts WHERE Id = {mounts[0]};"));
        Assert.Contains("\"OwnerName\":\"Belnador-bis\"", One(now, $"SELECT Data FROM Dofus2Mounts WHERE Id = {mounts[0]};"));
        Assert.Equal("105", One(now, $"SELECT Gid FROM Dofus2Items WHERE CharacterId = {Stock - mounts[0]};"));
        Assert.Equal($"995:{mounts[1]}", One(now, $"SELECT Effects FROM Dofus2Items WHERE CharacterId = {mine} AND Gid = {Certificate};"));
        Assert.Contains($"[995,{mounts[2]}]", Read(now, "SELECT Content FROM Dofus2Presents ORDER BY Id;")[1]);

        // The bank has both, what was on sale, and the price of the house that the first already had, with what its chest held.
        Assert.Equal($"{50 + 50 + 600 + Worth}", One(now, $"SELECT Kamas FROM Dofus2BankKamas WHERE AccountId = {Account};"));
        Assert.Equal(["100", "100", "102", "104"], Read(now, $"SELECT Gid FROM Dofus2Items WHERE CharacterId = {Bank - Account} ORDER BY Gid;"));
        Assert.Equal("1000002", One(now, "SELECT CharacterId FROM Dofus2Houses;"));
        Assert.Equal("3", One(now, $"SELECT COUNT(*) FROM Dofus2CommerceNews WHERE CharacterId <> {mine};"));

        // Neither its simulated player nor its guild, nor what lay on the ground.
        Assert.Equal("1", One(now, "SELECT COUNT(*) FROM Dofus2Items WHERE Gid = 110;"));
        Assert.Equal("7", One(now, $"SELECT Kamas FROM Dofus2BankKamas WHERE AccountId = {Bot};"));
        Assert.Equal("1000002", One(now, "SELECT CharacterId FROM Dofus2GuildMembers;"));
        Assert.Equal("106", One(now, $"SELECT Gid FROM Dofus2Items WHERE CharacterId <= {Collector};"));
    }

    [Fact]
    public void A_house_nobody_has_there_comes_with_its_chest_and_without_its_guild()
    {
        string now = At("dofus2.db");
        Bring(World("a.db"));
        Assert.Equal(2, Bring(World("b.db", "Mirandel", House + 1)));

        long owner = long.Parse(One(now, "SELECT Id FROM Dofus2Roster WHERE Name = 'Mirandel';"));
        Assert.Equal($"{owner}|0|0", One(now, $"SELECT CharacterId, GuildId, GuildRights FROM Dofus2Houses WHERE HouseId = {House + 1};"));
        var chest = One(now, $"SELECT Id, Code, Kamas FROM Dofus2HouseChests WHERE HouseId = {House + 1};").Split('|');
        Assert.Equal(["42", "600"], chest[1..]);
        Assert.Equal("104", One(now, $"SELECT Gid FROM Dofus2Items WHERE CharacterId = {Chest - long.Parse(chest[0])};"));
        NothingHangs();
    }

    [Fact]
    public void Only_the_simulated_were_there_so_the_players_take_their_place()
    {
        string first = World("a.db");
        Run(first, $"DELETE FROM Characters WHERE AccountId = {Account};");
        Bring(first);
        Assert.Equal(3, Bring(World("b.db")));
        Assert.Equal("1000002", One(At("dofus2.db"), "SELECT Id FROM Dofus2Roster WHERE Name = 'Belnador';"));
        NothingHangs();
    }

    // ----- the characters of this server ----------------------------------------------------------------------

    [Fact]
    public void A_character_of_this_game_is_nobody_of_the_other()
    {
        DatabaseManager.EnsureAuthDatabase();
        string name = MsgsSeat.Letters();
        name = char.ToUpperInvariant(name[0]) + name[1..];
        long account = Random.Shared.NextInt64(50_000_000_000, 60_000_000_000);
        long id = Dofus2Roster.Create(account, name, 8, 1, [0x112233, -1, -1, -1, -1], (80216580, 300));
        Assert.True(id > Dofus2Roster.FirstId);
        Assert.Equal((account, name, 8, 1, 1), Dofus2Roster.Get(id) is { } made ? (made.AccountId, made.Name, made.Breed, made.Sex, made.Level) : default);
        Assert.Equal((80216580L, 300), Dofus2Roster.PlaceOf(id));

        // The other game knows neither the character nor its name.
        Assert.Null(DatabaseManager.GetCharacterById(id));
        Assert.Empty(DatabaseManager.GetCharactersByAccountId(account));
        Assert.False(DatabaseManager.CharacterNameTaken(name));

        // Here the name is only once, whatever its letters' case.
        Assert.Equal(0, Dofus2Roster.Create(account, name.ToUpperInvariant(), 8, 0, [], (1, 1)));
        long other = Dofus2Roster.Create(account, name + "a", 8, 0, [-1, -1, -1, -1, -1], (1, 1));
        Assert.False(Dofus2Roster.Rename(other, name));
        Assert.Equal((id, account), (Dofus2Roster.IdOfName(name.ToLowerInvariant()), Dofus2Roster.AccountOfName(name)));

        // Deleted by its own account only: its name is free, and its number nobody's.
        Assert.False(Dofus2Roster.Delete(other, account + 1));
        Assert.True(Dofus2Roster.Delete(other, account));
        Assert.True(Dofus2Roster.Rename(id, name + "a"));
        long next = Dofus2Roster.Create(account, name, 8, 0, [-1, -1, -1, -1, -1], (1, 1));
        Assert.True(next > other);
        Assert.True(Dofus2Roster.Delete(next, account) && Dofus2Roster.Delete(id, account));
        Assert.Empty(Dofus2Roster.Of(account));
    }

    [Fact]
    public void A_mute_of_one_game_is_not_the_others()
    {
        Dofus2StaffDesk.Mutes.Mute(987_654_321, TimeSpan.FromMinutes(5));
        Assert.False(Jondo.Unity.Server.Managers.Sanctions.IsMuted(987_654_321));
        Assert.True(Dofus2StaffDesk.Mutes.Unmute(987_654_321));
    }
}
