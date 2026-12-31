using Jondo.Unity.Core;
using Jondo.Unity.Launcher;
using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using Microsoft.Data.Sqlite;
using Google.Protobuf;
using Jondo.Unity.Protocol.Messages;
using Jondo.Unity.Server.Database.Migrations;
using Jondo.Unity.Server.Database;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server
{
    public static class DatabaseManager
    {
        private static readonly string AuthConnectionString = Paths.AuthConnectionString;
        public static readonly string WorldConnectionString = Paths.WorldConnectionString;

        public static void Initialize()
            => Initialize(null);

        internal static void Initialize(MapManager.CellPreload? cells)
        {
            var timing = StartupTimings.Begin("db");
            _ = DefaultServerId;
            Console.WriteLine("[SQLite] Initializing databases...");

            // 1. Repair world.db before anything else touches it.
            //
            // This block was AFTER the backup, and that order broke the self-repair that
            // already worked: DatabaseBackups.CreateBeforeMigration() opens both databases to
            // verify the copy, so with a corrupt, truncated or half-extracted world.db it blew
            // up and aborted the whole Initialize() -- and the server, which until then healed
            // itself by taking it out of datos/world.zip again, stopped starting --.
            //
            // First repair, then copy, and then migrate. That way the copy is made of a healthy
            // database and still comes before every migration, which is what the PR wanted.
            string dbPath = Paths.WorldDb;
            bool needsExtraction = !File.Exists(dbPath);
            if (!needsExtraction)
            {
                try
                {
                    using (var checkConn = new SqliteConnection(WorldConnectionString))
                    {
                        checkConn.Open();
                        using var checkCmd = checkConn.CreateCommand();
                        checkCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='ItemTemplates';";
                        long hasItemTemplates = Convert.ToInt64(checkCmd.ExecuteScalar() ?? 0L);
                        if (hasItemTemplates == 0) needsExtraction = true;
                        checkConn.Close();
                    }
                    SqliteConnection.ClearAllPools();
                }
                catch { needsExtraction = true; }
            }

            if (needsExtraction)
            {
                string zipPath = Paths.WorldZip;
                if (File.Exists(zipPath))
                {
                    try
                    {
                        SqliteConnection.ClearAllPools();
                        Console.WriteLine("[SQLite] Auto-extracting full world.db from world.zip...");
                        System.IO.Compression.ZipFile.ExtractToDirectory(zipPath, Path.GetDirectoryName(Paths.WorldDb)!, true);
                        Console.WriteLine("[SQLite] Successfully extracted world.db from world.zip.");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"[SQLite] Zip extraction skipped (file in use or active): {ex.Message}");
                    }
                }
            }

            // 2. And only now the backup, with both databases sound and before a single migration.
            timing?.Mark("world_check_and_repair");
            if (cells == null) DatabaseBackups.CreateBeforeMigration();
            else cells.DuringBackup(() => DatabaseBackups.CreateBeforeMigration());
            timing?.Mark("backup");

            // 3. Initialize auth.db
            EnsureAuthDatabase();
            timing?.Mark("auth");

            using (var worldConnection = new SqliteConnection(WorldConnectionString))
            {
                worldConnection.Open();

                using (var pragmaCmd = worldConnection.CreateCommand())
                {
                    pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
                    pragmaCmd.ExecuteNonQuery();
                }

                var createCharacters = worldConnection.CreateCommand();
                createCharacters.CommandText = @"
                    CREATE TABLE IF NOT EXISTS Characters (
                        Id INTEGER PRIMARY KEY,
                        AccountId INTEGER NOT NULL,
                        Name TEXT NOT NULL,
                        Breed INTEGER NOT NULL,
                        Sex INTEGER NOT NULL,
                        Level INTEGER NOT NULL DEFAULT 1,
                        MapId INTEGER NOT NULL DEFAULT 154010884,
                        CellId INTEGER NOT NULL DEFAULT 315,
                        RemainingPoints INTEGER NOT NULL DEFAULT 0,
                        Vitality INTEGER NOT NULL DEFAULT 0,
                        Wisdom INTEGER NOT NULL DEFAULT 0,
                        Strength INTEGER NOT NULL DEFAULT 0,
                        Intelligence INTEGER NOT NULL DEFAULT 0,
                        Chance INTEGER NOT NULL DEFAULT 0,
                        Agility INTEGER NOT NULL DEFAULT 0,
                        Color1 INTEGER CHECK (Color1 IS NULL OR (typeof(Color1) = 'integer' AND Color1 BETWEEN 0 AND 16777215)),
                        Color2 INTEGER CHECK (Color2 IS NULL OR (typeof(Color2) = 'integer' AND Color2 BETWEEN 0 AND 16777215)),
                        Color3 INTEGER CHECK (Color3 IS NULL OR (typeof(Color3) = 'integer' AND Color3 BETWEEN 0 AND 16777215)),
                        Color4 INTEGER CHECK (Color4 IS NULL OR (typeof(Color4) = 'integer' AND Color4 BETWEEN 0 AND 16777215)),
                        Color5 INTEGER CHECK (Color5 IS NULL OR (typeof(Color5) = 'integer' AND Color5 BETWEEN 0 AND 16777215)),
                        Color6 INTEGER CHECK (Color6 IS NULL OR (typeof(Color6) = 'integer' AND Color6 BETWEEN 0 AND 16777215)),
                        Orientation INTEGER NOT NULL DEFAULT 1,
                        Kamas INTEGER NOT NULL DEFAULT 0
                    );
                ";
                createCharacters.ExecuteNonQuery();

                Managers.ZaapDiscoveries.EnsureTable(worldConnection);

                // Migration: Ensure Orientation column exists
                try
                {
                    var addColCmd = worldConnection.CreateCommand();
                    addColCmd.CommandText = "ALTER TABLE Characters ADD COLUMN Orientation INTEGER NOT NULL DEFAULT 1;";
                    addColCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Added Orientation column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Column already exists, ignore
                }

                // Migration: the character's accumulated experience column.
                try
                {
                    var addXpCmd = worldConnection.CreateCommand();
                    addXpCmd.CommandText = "ALTER TABLE Characters ADD COLUMN Experience INTEGER NOT NULL DEFAULT 0;";
                    addXpCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added Experience column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Already exists.
                }

                // Migration: Ensure Kamas column exists
                try
                {
                    var addKamasCmd = worldConnection.CreateCommand();
                    addKamasCmd.CommandText = "ALTER TABLE Characters ADD COLUMN Kamas INTEGER NOT NULL DEFAULT 0;";
                    addKamasCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added Kamas column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Column already exists, ignore
                }

                // Servers table. Until now the list came from a fixed binary template, so there
                // was no way to tell which character lived on which server.
                //
                //   Type     what the protocol sends in the server list. It groups servers by
                //            category; the values come from the real capture.
                //   Status   what is advertised over HTTP, and what decides the server's colour
                //            on the selection screen.
                //   Joinable whether the server accepts connections. Checked here too, not only
                //            on the client.
                var createServers = worldConnection.CreateCommand();
                createServers.CommandText = @"
                    CREATE TABLE IF NOT EXISTS Servers (
                        Id INTEGER PRIMARY KEY,
                        Name TEXT NOT NULL,
                        Type INTEGER NOT NULL DEFAULT 1,
                        Status INTEGER NOT NULL DEFAULT 3,
                        Joinable INTEGER NOT NULL DEFAULT 0,
                        IsDefault INTEGER NOT NULL DEFAULT 0
                    );
                ";
                createServers.ExecuteNonQuery();

                foreach (string column in new[]
                         {
                             "Type INTEGER NOT NULL DEFAULT 1",
                             "Status INTEGER NOT NULL DEFAULT 3",
                             "Joinable INTEGER NOT NULL DEFAULT 0"
                         })
                {
                    try
                    {
                        var addCmd = worldConnection.CreateCommand();
                        addCmd.CommandText = $"ALTER TABLE Servers ADD COLUMN {column};";
                        addCmd.ExecuteNonQuery();
                    }
                    catch (Microsoft.Data.Sqlite.SqliteException)
                    {
                        // Already exists.
                    }
                }

                // Migration: which server each character belongs to.
                try
                {
                    var addServerCmd = worldConnection.CreateCommand();
                    addServerCmd.CommandText =
                        "ALTER TABLE Characters ADD COLUMN ServerId INTEGER NOT NULL DEFAULT 290;";
                    addServerCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added ServerId column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Already exists.
                }

                SeedServers(worldConnection, DefaultServerId, EpicMode.Enabled);

                // Migration: last connection, shown per server on the character list.
                try
                {
                    var addLastConnCmd = worldConnection.CreateCommand();
                    addLastConnCmd.CommandText = "ALTER TABLE Characters ADD COLUMN LastConnection TEXT;";
                    addLastConnCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added LastConnection column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Already exists.
                }

                // Migration: head chosen at creation. Its skin travels in the look, and a
                // character without it is drawn with no face.
                try
                {
                    var addHeadCmd = worldConnection.CreateCommand();
                    addHeadCmd.CommandText = "ALTER TABLE Characters ADD COLUMN HeadId INTEGER;";
                    addHeadCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added HeadId column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Already exists.
                }

                // Migration: how big the character is, as a percentage of how big his breed is.
                // A hundred is the usual size, so the ones that already existed do not change look
                // when the column appears.
                try
                {
                    var addSizeCmd = worldConnection.CreateCommand();
                    addSizeCmd.CommandText = "ALTER TABLE Characters ADD COLUMN Size INTEGER NOT NULL DEFAULT 100;";
                    addSizeCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added Size column to Characters table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Already exists.
                }

                // Migration: what the scrolls gave, apart from the points spent.
                //
                // It starts at 100 for everybody who already existed, which is this server's policy --
                // every character is created with the scrolls done -- and what the captures show of real
                // characters: each characteristic's f3 is 100 in 156 captures and 4,815 times, and 101
                // does not come up once. And then the 101 the creation put there are taken out of the
                // database, which is what left a freshly made level 200 with 183 points instead of
                // 995: it counted the scrolls as points spent.
                MoveScrollsOutOfTheBase(worldConnection);

                FillMissingHeads(worldConnection);

                // A character with no date leaves the server-selection screen empty, so no row is
                // allowed to stay without one. This covers the characters that already existed
                // when the column was added.
                try
                {
                    var fillLastConn = worldConnection.CreateCommand();
                    fillLastConn.CommandText =
                        "UPDATE Characters SET LastConnection = $now " +
                        "WHERE LastConnection IS NULL OR LastConnection = '';";
                    fillLastConn.Parameters.AddWithValue("$now",
                        DateTimeOffset.Now.ToString(Network.Connection.ConnectionAccountProjection.DateFormat));
                    int filled = fillLastConn.ExecuteNonQuery();
                    if (filled > 0)
                    {
                        Console.WriteLine($"[SQLite] Migration: filled in the last connection of {filled} character(s).");
                    }
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex)
                {
                    Console.WriteLine($"[SQLite] Could not fill in the last connection: {ex.Message}");
                }

                var createItems = worldConnection.CreateCommand();
                createItems.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterItems (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        CharacterId INTEGER NOT NULL,
                        Uid INTEGER NOT NULL,
                        Gid INTEGER NOT NULL,
                        Quantity INTEGER NOT NULL DEFAULT 1,
                        Position INTEGER NOT NULL DEFAULT 63,
                        Effects TEXT
                    );

                    -- The uid is unique across the WHOLE server, not per character: new uids are
                    -- handed out with a global MAX(Uid) (NpcHandler, Lottery) and several INSERTs use
                    -- ON CONFLICT(Uid), which needs a unique index even to compile.
                    --
                    -- It used to be created inside SeedInventory, so the invariant depended on
                    -- somebody happening to seed the capture's inventory. In a database
                    -- born without going through there, the ON CONFLICTs failed and two characters
                    -- could end up with the same uid. It goes here, with the table, which is where it stops
                    -- being a coincidence.
                    CREATE UNIQUE INDEX IF NOT EXISTS idx_items_uid ON CharacterItems(Uid);

                    -- And per character, which is how it is asked when drawing somebody: the look
                    -- of each actor on a map needs to know what its owner is wearing, and without an
                    -- index that is a walk over the whole table per actor.
                    CREATE INDEX IF NOT EXISTS idx_items_character ON CharacterItems(CharacterId);
                ";
                createItems.ExecuteNonQuery();

                // The client stores the inventory uid in 32 bits. Characters whose id is large were
                // seeded with `characterId * 1000`: for example 13825561032 reached the client as
                // 940659144. On sending that number back to equip, the server did not find the
                // original item and left the sheet without its effects. Reassigns once any uid that
                // cannot make the round trip without being truncated.
                RepairClientItemUids(worldConnection);
                RepairWeaponDamageRanges(worldConnection);

                // Migration: Ensure Effects column exists in CharacterItems
                try
                {
                    var addColCmd = worldConnection.CreateCommand();
                    addColCmd.CommandText = "ALTER TABLE CharacterItems ADD COLUMN Effects TEXT;";
                    addColCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added Effects column to CharacterItems table.");
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    // Column already exists, ignore
                }

                // Which of each spell pair the character carries. It is the only thing about spells
                // that does not come from the client's data: the pairs and the levels are its own, but
                // the choice is the player's and has to survive from one session to the next.
                var createSpellChoices = worldConnection.CreateCommand();
                createSpellChoices.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterSpellChoices (
                        CharacterId INTEGER NOT NULL,
                        PairId INTEGER NOT NULL,
                        SpellId INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, PairId)
                    );
                ";
                createSpellChoices.ExecuteNonQuery();

                // Legacy per-character profession table kept for migration/rollback; authoritative
                // progress lives in AccountJobs keyed by (AccountId, ServerId, JobId).
                var createJobs = worldConnection.CreateCommand();
                createJobs.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterJobs (
                        CharacterId INTEGER NOT NULL,
                        JobId INTEGER NOT NULL,
                        Experience INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, JobId)
                    );
                    CREATE TABLE IF NOT EXISTS AccountJobs (
                        AccountId INTEGER NOT NULL,
                        ServerId INTEGER NOT NULL,
                        JobId INTEGER NOT NULL,
                        Experience INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (AccountId, ServerId, JobId)
                    );
                ";
                createJobs.ExecuteNonQuery();

                // What each character says of itself as an artisan, job by job: the minimum
                // level of a customer, crafting for free, and being in the public directory.
                var createCrafter = worldConnection.CreateCommand();
                createCrafter.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterCrafterSettings (
                        CharacterId INTEGER NOT NULL,
                        JobId INTEGER NOT NULL,
                        MinLevel INTEGER NOT NULL DEFAULT 1,
                        Free INTEGER NOT NULL DEFAULT 1,
                        Listed INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, JobId)
                    );
                ";
                createCrafter.ExecuteNonQuery();

                // The Infinite Dream each character has going, whole, as JSON: it outlives a
                // disconnection and a restart, and it is what the well offers to continue.
                var createDream = worldConnection.CreateCommand();
                createDream.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterDreams (
                        CharacterId INTEGER PRIMARY KEY,
                        Json TEXT NOT NULL,
                        UpdatedAt TEXT NOT NULL
                    );
                ";
                createDream.ExecuteNonQuery();

                Marriages.Initialize(worldConnection);

                // The dungeon challenges already achieved. They carry an achievement, and an achievement
                // is done ONCE: once the challenge is met, it is never offered to that character again.
                // Normal challenges do not go through here, those always come up.
                var createChallenges = worldConnection.CreateCommand();
                createChallenges.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterChallenges (
                        CharacterId INTEGER NOT NULL,
                        ChallengeId INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, ChallengeId)
                    );
                ";
                createChallenges.ExecuteNonQuery();

                // Where each character has got to on each quest. StepId zero with Completed 1 is a
                // quest that is over; Objectives is the comma-separated list of the ones already
                // ticked off ON THE STEP IN HAND, which is why it is emptied whenever the step
                // changes: the client is only ever told about the current step's objectives.
                var createQuests = worldConnection.CreateCommand();
                createQuests.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterQuests (
                        CharacterId INTEGER NOT NULL,
                        QuestId INTEGER NOT NULL,
                        StepId INTEGER NOT NULL DEFAULT 0,
                        Objectives TEXT NOT NULL DEFAULT '',
                        Completed INTEGER NOT NULL DEFAULT 0,
                        CompletedAt INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, QuestId)
                    );
                ";
                createQuests.ExecuteNonQuery();
                EnsureQuestCompletedAtColumn();

                // The achievements earned, and whether what they give has already been collected. They
                // are two facts and not one: the client asks for the reward with a separate packet -- the
                // Logros capture is exactly that -- and whoever merged them would pay twice or never.
                var createAchievements = worldConnection.CreateCommand();
                createAchievements.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterAchievements (
                        CharacterId INTEGER NOT NULL,
                        AchievementId INTEGER NOT NULL,
                        Claimed INTEGER NOT NULL DEFAULT 0,
                        Level INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, AchievementId)
                    );
                ";
                createAchievements.ExecuteNonQuery();

                // And the tallies and emotes that go with them, created the same way.
                EnsureProgressionTables();

                // The keyring's free entry, spent or not, per character and per dungeon. One row for
                // both because the keyring gives "a free entry in EACH dungeon, once a week" --
                // translation 1189621, the client's own help page --, so using it at one door does not
                // close the others.
                //
                // Week is the Tuesday the week starts on, not the day it was used: the keyring "resets
                // every Tuesday", which is not the same as seven days later. Whoever goes in on a Monday
                // has it again the next day.
                DungeonKeyring.EnsureTable(worldConnection);
                DungeonProgress.EnsureTable(worldConnection);
                DungeonPuddles.EnsureTable(worldConnection);
                Expeditions.EnsureTable(worldConnection);

                // The interactives this character has ever used.
                //
                // It is needed for the quests that start by reading something. The Incarnam tavern's
                // job offer is not an objective -- the quest has a single step and the notice does not
                // appear in it --, it is the CONDITION for the tavern keeper to offer «He visto el
                // anuncio que has puesto»: without having read it that answer should not exist. Without
                // remembering it there is no way of knowing, because a click leaves no trace.
                //
                // All of them are stored, not just the notice: it costs one row and avoids having to
                // decide beforehand which ones matter, which is a decision that is always made too late.
                var createElements = worldConnection.CreateCommand();
                createElements.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterElements (
                        CharacterId INTEGER NOT NULL,
                        ElementId INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, ElementId)
                    );
                ";
                createElements.ExecuteNonQuery();

                // The guilds and their members. The base of everything about the guild; see GuildStore.
                Managers.GuildStore.EnsureTables(worldConnection);

                // The keyring for everybody who already had a character. New ones receive it with the
                // adventurer's set -- see CharacterCreationHandler --, but those already there would be
                // left without it, and without the keyring one gets into none of the 107 dungeons that
                // accept it except by crafting their key.
                //
                // It is checked before giving, so starting twice does not hand out two.
                DarElManojoALosQueYaEstaban(worldConnection);

                // And which bar slot each spell was put in, for the same reason.
                var createSpellBar = worldConnection.CreateCommand();
                createSpellBar.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterSpellBar (
                        CharacterId INTEGER NOT NULL,
                        Slot INTEGER NOT NULL,
                        SpellId INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, Slot)
                    );
                ";
                createSpellBar.ExecuteNonQuery();

                // And up to which level the bar has been given its spells: a spell unlocked above
                // it goes on the bar by itself, one the player took off below it stays off.
                var createSpellBarLevel = worldConnection.CreateCommand();
                createSpellBarLevel.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterSpellBarLevel (
                        CharacterId INTEGER PRIMARY KEY,
                        Level INTEGER NOT NULL
                    );
                ";
                createSpellBarLevel.ExecuteNonQuery();
                timing?.Mark("world_schema");

                // The weapon is saved on the bar now; the bars saved without it get it once.
                if (WeaponOnSpellBarMigration.Apply(worldConnection))
                    Console.WriteLine("[SQLite] Migration: the weapon is on every saved spell bar.");

                if (ShortcutRowsMigration.Apply(worldConnection))
                    Console.WriteLine("[SQLite] Migration: general shortcuts are stored in typed rows.");

                if (InventoryBoxesMigration.Apply(worldConnection))
                    Console.WriteLine("[SQLite] Migration: the inventory's sorting boxes are saved.");

                // Complete the colour migration before inserting any new characters:
                // old databases still have a NOT NULL Look column to backfill and remove.
                // Initialize's verified backup has already completed; failures propagate.
                if (CharacterColorsMigration.Apply(worldConnection))
                    Console.WriteLine("[SQLite] Migration: Character colour storage is up to date.");

                if (ColorPalettePalettesMigration.Apply(worldConnection))
                    Console.WriteLine("[SQLite] Migration: Character color palette storage is up to date.");
                timing?.Mark("migrations");

                if (AccountJobsPerServerMigration.Apply(worldConnection, DefaultServerId))
                    Console.WriteLine("[SQLite] Migration: profession experience is shared per account and server.");

                // Seed default character if empty
                var checkChar = worldConnection.CreateCommand();
                checkChar.CommandText = "SELECT COUNT(*) FROM Characters WHERE Id = 13825558;";
                long count = (long)checkChar.ExecuteScalar();
                if (count == 0 && TemporisHost.Season == 0)
                {
                    var seedChar = worldConnection.CreateCommand();
                    seedChar.CommandText = @"
                        INSERT INTO Characters (
                            Id, AccountId, Name, Breed, Sex, Level, MapId, CellId, 
                            RemainingPoints, Vitality, Wisdom, Strength, Intelligence, Chance, Agility, Kamas,
                            Color1, Color2, Color3, Color4, Color5, Color6, ServerId
                        ) VALUES (
                            13825558, 188940901, $name, 9, 1, 40, 154010884, 280, 
                            195, 0, 0, 0, 0, 0, 0, 50000,
                            0xE6C5A2, 0xBDB2CB, 0x2E70A4, 0x121312, 0x080608, 0x92DBF5, $serverId
                        );
                    ";
                    seedChar.Parameters.AddWithValue("$name", "[#KEKA-BRON#]");
                    seedChar.Parameters.AddWithValue("$serverId", DefaultServerId);
                    seedChar.ExecuteNonQuery();
                }

                // 3. Initialize NpcSpawns table
                var createNpcSpawns = worldConnection.CreateCommand();
                createNpcSpawns.CommandText = @"
                    CREATE TABLE IF NOT EXISTS NpcSpawns (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        MapId INTEGER NOT NULL,
                        NpcId INTEGER NOT NULL,
                        CellId INTEGER NOT NULL,
                        Orientation INTEGER NOT NULL,
                        BoneId INTEGER NOT NULL,
                        Look TEXT
                    );
                    CREATE TABLE IF NOT EXISTS MapPositions (
                        MapId INTEGER PRIMARY KEY,
                        PosX INTEGER NOT NULL DEFAULT 0,
                        PosY INTEGER NOT NULL DEFAULT 0,
                        SubAreaId INTEGER NOT NULL DEFAULT 1,
                        Outdoor INTEGER NOT NULL DEFAULT 1,
                        Name TEXT
                    );
                    CREATE TABLE IF NOT EXISTS MapScrolls (
                        MapId INTEGER PRIMARY KEY,
                        RightMapId INTEGER NOT NULL DEFAULT 0,
                        BottomMapId INTEGER NOT NULL DEFAULT 0,
                        LeftMapId INTEGER NOT NULL DEFAULT 0,
                        TopMapId INTEGER NOT NULL DEFAULT 0
                    );
                    CREATE TABLE IF NOT EXISTS Dungeons (
                        Id INTEGER PRIMARY KEY,
                        Name TEXT,
                        MinLevel INTEGER NOT NULL DEFAULT 1,
                        OptimalLevel INTEGER NOT NULL DEFAULT 1,
                        Difficulty INTEGER NOT NULL DEFAULT 0,
                        EntranceMapId INTEGER NOT NULL DEFAULT 0,
                        ExitMapId INTEGER NOT NULL DEFAULT 0,
                        Bosses TEXT
                    );
                    CREATE TABLE IF NOT EXISTS DungeonRooms (
                        DungeonId INTEGER NOT NULL,
                        Position INTEGER NOT NULL,
                        MapId INTEGER NOT NULL,
                        PRIMARY KEY (DungeonId, Position)
                    );
                    CREATE INDEX IF NOT EXISTS idx_dungeon_rooms_map ON DungeonRooms(MapId);

                    /* The spells' indexes, which are NOT decoration: they are the difference between
                       a smooth fight and a jerky one.

                       SpellLevels has 34,823 rows and its two effects columns add up to 67 MB of
                       text, almost two kilobytes per row. The primary key is Id, but ALL the
                       fight's queries look up by SpellId —a spell's effects, its
                       grade, its cost, its cooldowns—, so each one walked the whole table:
                       measured, 37 milliseconds per query and four queries per cast.
                       That is the 47 to 138 millisecond stall that was felt when casting.

                       With the index, the same query goes from SCAN to SEARCH and drops to four
                       thousandths of a millisecond. Creating them costs 92 milliseconds, only once. */
                    CREATE INDEX IF NOT EXISTS idx_spelllevels_hechizo ON SpellLevels(SpellId, Grade);
                    CREATE INDEX IF NOT EXISTS idx_spelllevels_nivel ON SpellLevels(SpellId, MinPlayerLevel);
                ";
                createNpcSpawns.ExecuteNonQuery();

                // Incarnam's first NPC (2892 on 154010883, cell 329) was seeded here before the official
                // spawns came from content/npcs/official.json, which has him too: both stood on the
                // same cell, two actors offering the same quest. The old seed row goes.
                var dropSeededNpc = worldConnection.CreateCommand();
                dropSeededNpc.CommandText = "DELETE FROM NpcSpawns WHERE NpcId = 2892 AND MapId = 154010883 AND CellId = 329;";
                dropSeededNpc.ExecuteNonQuery();

                // 4. Initialize Monsters and MapMobs tables
                var createMonsters = worldConnection.CreateCommand();
                createMonsters.CommandText = @"
                    CREATE TABLE IF NOT EXISTS Monsters (
                        Id INTEGER PRIMARY KEY,
                        NameId INTEGER,
                        Look TEXT,
                        Grades TEXT,
                        Spells TEXT DEFAULT '[]'
                    );
                    CREATE TABLE IF NOT EXISTS Subareas (
                        Id INTEGER PRIMARY KEY,
                        Monsters TEXT
                    );
                    CREATE TABLE IF NOT EXISTS MapSubareas (
                        MapId INTEGER PRIMARY KEY,
                        SubAreaId INTEGER
                    );
                    /* MapsOfSubArea reads a whole floor in MapId order. MapId is the rowid,
                       so the index already orders equal subareas by map. */
                    CREATE INDEX IF NOT EXISTS IX_MapSubareas_SubAreaId ON MapSubareas(SubAreaId);
                    CREATE TABLE IF NOT EXISTS MapMobs (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        MapId INTEGER NOT NULL,
                        MobId INTEGER NOT NULL,
                        CellId INTEGER NOT NULL,
                        MembersJson TEXT NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS Spells (
                        Id INTEGER PRIMARY KEY,
                        NameId INTEGER,
                        DescriptionId INTEGER,
                        IconId INTEGER,
                        TypeId INTEGER
                    );
                    CREATE TABLE IF NOT EXISTS SpellLevels (
                        Id INTEGER PRIMARY KEY,
                        SpellId INTEGER,
                        Grade INTEGER,
                        MinPlayerLevel INTEGER,
                        APCost INTEGER,
                        MinRange INTEGER,
                        MaxRange INTEGER,
                        CastInLine INTEGER,
                        MaxCastPerTurn INTEGER,
                        MaxCastPerTarget INTEGER,
                        EffectsJson TEXT
                    );
                    CREATE TABLE IF NOT EXISTS SpellVariants (
                        BreedId INTEGER PRIMARY KEY,
                        SpellIdsJson TEXT
                    );
                ";
                createMonsters.ExecuteNonQuery();

                EnsureProfessionCatalogSchema(worldConnection);
                EnsureInteractiveTeleportSchema(worldConnection);
                timing?.Mark("seed_character_and_catalogue_schema");

                // 5. Ensure Monsters, Mobs, Spells, and SpellLevels are seeded
                EnsureMobsSeeded(worldConnection, cells);
                timing?.Mark("ensure_mobs");
                EnsureSpellsSeeded(worldConnection);
                timing?.Mark("ensure_spells");

                if (count == 0 && TemporisHost.Season == 0)
                {
                    Console.WriteLine("[SQLite] Seeded the default character.");
                }
                else if (TemporisHost.Season == 0)
                {
                    // Migration: strip the leftover bracket/hash markers from the seeded name
                    using (var updateCmd = worldConnection.CreateCommand())
                    {
                        updateCmd.CommandText = "UPDATE Characters SET Name = 'CADERNIS' WHERE Name = '[#CADERNIS#]' OR Name = '#CADERNIS#';";
                        int affected = updateCmd.ExecuteNonQuery();
                        if (affected > 0)
                        {
                            Console.WriteLine("[SQLite] Migration: Normalized the seeded character name.");
                        }
                    }

                    // Migration: Unstick character from CellId 116
                    using (var updateCellCmd = worldConnection.CreateCommand())
                    {
                        updateCellCmd.CommandText = "UPDATE Characters SET CellId = 320 WHERE CellId = 116 OR CellId <= 0;";
                        int cellAffected = updateCellCmd.ExecuteNonQuery();
                        if (cellAffected > 0)
                        {
                            Console.WriteLine("[SQLite] Migration: Unstuck character, moved to Cell 320.");
                        }
                    }

                    // Migration: Ensure character Breed is 9 (Cra)
                    using (var updateBreedCmd = worldConnection.CreateCommand())
                    {
                        updateBreedCmd.CommandText = "UPDATE Characters SET Breed = 9 WHERE Id = 13825558 AND Breed <> 9;";
                        int breedAffected = updateBreedCmd.ExecuteNonQuery();
                        if (breedAffected > 0)
                        {
                            Console.WriteLine("[SQLite] Migration: Updated character Breed to 9 (Cra).");
                        }
                    }
                }
            }
            // Migration: Add Spells column to Monsters table if missing
            {
                using var wConn = new SqliteConnection(WorldConnectionString);
                wConn.Open();
                var pragmaCmd = wConn.CreateCommand();
                pragmaCmd.CommandText = "PRAGMA table_info(Monsters);";
                bool hasSpells = false;
                using (var pragmaReader = pragmaCmd.ExecuteReader())
                {
                    while (pragmaReader.Read())
                    {
                        if (pragmaReader.GetString(1) == "Spells") { hasSpells = true; break; }
                    }
                }

                if (!hasSpells)
                {
                    var alterCmd = wConn.CreateCommand();
                    alterCmd.CommandText = "ALTER TABLE Monsters ADD COLUMN Spells TEXT DEFAULT '[]';";
                    alterCmd.ExecuteNonQuery();
                    Console.WriteLine("[SQLite] Migration: Added Spells column to Monsters table.");

                    // Re-seed Monsters to populate Spells column
                    var deleteCmd = wConn.CreateCommand();
                    deleteCmd.CommandText = "DELETE FROM Monsters;";
                    deleteCmd.ExecuteNonQuery();
                    PopulateMonstersFromJSON(wConn);
                    Console.WriteLine("[SQLite] Migration: Re-populated Monsters with spell data.");
                }
            }

            timing?.Mark("character_and_monster_repairs");
            Console.WriteLine("[SQLite] Databases initialized successfully.");
        }

        /// <summary>
        /// Creates auth.db's tables and runs its migrations when missing (the test account included); the server does it at
        /// start, and the tests that log in through a frontend call it on a fresh base.
        /// </summary>
        public static void EnsureAuthDatabase()
        {
            using (var authConnection = new SqliteConnection(AuthConnectionString))
            {
                authConnection.Open();

                using (var pragmaCmd = authConnection.CreateCommand())
                {
                    pragmaCmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
                    pragmaCmd.ExecuteNonQuery();
                }

                var createAccounts = authConnection.CreateCommand();
                createAccounts.CommandText = @"
                    CREATE TABLE IF NOT EXISTS Accounts (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Login TEXT NOT NULL UNIQUE,
                        Password TEXT NOT NULL,
                        Nickname TEXT NOT NULL,
                        GameToken TEXT,
                        Role INTEGER NOT NULL DEFAULT 1
                    );
                ";
                createAccounts.ExecuteNonQuery();

                // The Role column, for databases that already existed before there were roles.
                //
                // SQLite has no ADD COLUMN IF NOT EXISTS, so the table is looked at first. Without
                // this, whoever already had his auth.db could not sign in: every account query
                // already asks for the column.
                bool tieneRol = false;
                var mirar = authConnection.CreateCommand();
                mirar.CommandText = "PRAGMA table_info(Accounts);";
                using (var lector = mirar.ExecuteReader())
                {
                    while (lector.Read())
                    {
                        if (string.Equals(lector.GetString(1), "Role", StringComparison.OrdinalIgnoreCase))
                        {
                            tieneRol = true;
                            break;
                        }
                    }
                }
                if (!tieneRol)
                {
                    var anadir = authConnection.CreateCommand();
                    anadir.CommandText = "ALTER TABLE Accounts ADD COLUMN Role INTEGER NOT NULL DEFAULT 1;";
                    anadir.ExecuteNonQuery();
                    Console.WriteLine("[DatabaseManager] Role column added to Accounts; everybody starts as a player.");
                }

                // The role scale stopped at 4, which meant administrator. Giny and Dofus's rights
                // criteria use the whole scale from 1 to 5: 3 is padawan, 4 game master and 5
                // administrator.
                //
                // Renumbering changes what TWO values mean, so both have to be moved. 4 becomes 5 --
                // those who were administrators still are -- and 3 becomes 4, because whoever was game
                // master with 3 would otherwise be left as padawan. The order matters: first 4 and then
                // 3, or those going up from 3 would go up again.
                //
                // And it is done ONCE, noted in JondoMigrations. A loose UPDATE on every start would
                // silently promote every future game master to administrator.
                var createMigrations = authConnection.CreateCommand();
                createMigrations.CommandText = @"
                    CREATE TABLE IF NOT EXISTS JondoMigrations (
                        Name TEXT PRIMARY KEY,
                        AppliedAt TEXT NOT NULL
                    );
                ";
                createMigrations.ExecuteNonQuery();

                const string roleScaleMigration = "roles-giny-1-to-5";
                var migrationDone = authConnection.CreateCommand();
                migrationDone.CommandText = "SELECT 1 FROM JondoMigrations WHERE Name = $name LIMIT 1;";
                migrationDone.Parameters.AddWithValue("$name", roleScaleMigration);
                if (migrationDone.ExecuteScalar() == null)
                {
                    using var transaction = authConnection.BeginTransaction();

                    var migrarAdministradores = authConnection.CreateCommand();
                    migrarAdministradores.Transaction = transaction;
                    migrarAdministradores.CommandText =
                        "UPDATE Accounts SET Role = $admin WHERE Role = 4;";
                    migrarAdministradores.Parameters.AddWithValue("$admin", Roles.Administrador);
                    int administradores = migrarAdministradores.ExecuteNonQuery();

                    var migrarGameMasters = authConnection.CreateCommand();
                    migrarGameMasters.Transaction = transaction;
                    migrarGameMasters.CommandText =
                        "UPDATE Accounts SET Role = $gm WHERE Role = 3;";
                    migrarGameMasters.Parameters.AddWithValue("$gm", Roles.GameMaster);
                    int gameMasters = migrarGameMasters.ExecuteNonQuery();

                    var rememberMigration = authConnection.CreateCommand();
                    rememberMigration.Transaction = transaction;
                    rememberMigration.CommandText =
                        "INSERT INTO JondoMigrations (Name, AppliedAt) VALUES ($name, $when);";
                    rememberMigration.Parameters.AddWithValue("$name", roleScaleMigration);
                    rememberMigration.Parameters.AddWithValue("$when", DateTimeOffset.UtcNow.ToString("O"));
                    rememberMigration.ExecuteNonQuery();

                    transaction.Commit();
                    Console.WriteLine($"[DatabaseManager] Role scale 1..5 applied: " +
                                      $"{administradores} administrator(s) from 4 to 5 and " +
                                      $"{gameMasters} game master(s) from 3 to 4.");
                }

                // The game's session, for an accounts table made without it: changing a password clears it.
                using (var column = authConnection.CreateCommand())
                {
                    column.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Accounts') WHERE name = 'GameToken' COLLATE NOCASE;";
                    if (Convert.ToInt32(column.ExecuteScalar()) == 0)
                    {
                        column.CommandText = "ALTER TABLE Accounts ADD COLUMN GameToken TEXT;";
                        column.ExecuteNonQuery();
                        Console.WriteLine("[DatabaseManager] GameToken column added to Accounts.");
                    }
                }

                // The LAUNCHER's session, which until now was the same token as the game's.
                //
                // And that broke by itself: on starting a client, the Zaap and the HAAPI give the
                // account a new GameToken, so the one the launcher had stored stopped being valid.
                // The next time the launcher opened with the account set, the server no longer
                // recognised its token, and on pressing play «the server does not respond» came up --
                // which was a lie too, the server answered perfectly well that the session was not
                // valid --. With a column of its own, rotating the game's no longer touches the launcher's.
                bool tieneSesion = false;
                var mirarSesion = authConnection.CreateCommand();
                mirarSesion.CommandText = "PRAGMA table_info(Accounts);";
                using (var lector = mirarSesion.ExecuteReader())
                {
                    while (lector.Read())
                    {
                        if (string.Equals(lector.GetString(1), "LauncherToken", StringComparison.OrdinalIgnoreCase))
                        {
                            tieneSesion = true;
                            break;
                        }
                    }
                }
                if (!tieneSesion)
                {
                    var anadir = authConnection.CreateCommand();
                    anadir.CommandText = "ALTER TABLE Accounts ADD COLUMN LauncherToken TEXT;";
                    anadir.ExecuteNonQuery();
                    Console.WriteLine("[DatabaseManager] LauncherToken column added to Accounts.");
                }

                // Until when each account is subscribed. It did not exist before: the date was worked
                // out on the fly, the same for all, and that was the same as having the data written in
                // the code. With a column of its own, one account can expire and another not, which is
                // what the client expects to be able to tell apart.
                //
                // It is stored in the format that travels -- ISO 8601 with a numeric offset, never with
                // Z -- so that what is in the database is exactly what is sent and there is no
                // conversion in between to lose it in.
                bool tieneAbono = false;
                var mirarAbono = authConnection.CreateCommand();
                mirarAbono.CommandText = "PRAGMA table_info(Accounts);";
                using (var lector = mirarAbono.ExecuteReader())
                {
                    while (lector.Read())
                    {
                        if (string.Equals(lector.GetString(1), "SubscriptionEnd", StringComparison.OrdinalIgnoreCase))
                        {
                            tieneAbono = true;
                            break;
                        }
                    }
                }
                if (!tieneAbono)
                {
                    var anadir = authConnection.CreateCommand();
                    anadir.CommandText = "ALTER TABLE Accounts ADD COLUMN SubscriptionEnd TEXT;";
                    anadir.ExecuteNonQuery();
                    Console.WriteLine("[DatabaseManager] SubscriptionEnd column added to Accounts.");
                }

                // And those without a date -- the ones from before the column, and those created before
                // this start -- begin with a year. Only the empty ones: a date already written, even if
                // expired, is data and is not overwritten.
                var rellenar = authConnection.CreateCommand();
                rellenar.CommandText =
                    "UPDATE Accounts SET SubscriptionEnd = $hasta " +
                    "WHERE SubscriptionEnd IS NULL OR SubscriptionEnd = '';";
                rellenar.Parameters.AddWithValue("$hasta", Network.Subscription.DefaultEndDate());
                int puestas = rellenar.ExecuteNonQuery();
                if (puestas > 0)
                    Console.WriteLine($"[DatabaseManager] {puestas} account(s) with no subscription date; " +
                                      $"they are given a year.");

                EnsureActiveColumn(authConnection);

                // The test account, keka / test, administrator, on every installation (kept on purpose,
                // 04/10/2026 and 12/12/2026): the bundled demo characters belong to it, and with it
                // whoever downloads the emulator can try the administration commands and the admin
                // window. Its password is published in this repository (README, "The test account").
                // It is made an administrator only when it is created, and no other login is promoted
                // at start: whoever runs a server for others lowers its role or changes its password by
                // hand, and that stays (a deleted one comes back at the next start).
                // A Temporis edition is an installation too, with accounts of its own.
                if (!AccountExists(TestAccountLogin))
                {
                    if (RegisterNewAccount(TestAccountLogin, TestAccountPassword, "Keka", "", out string reason,
                                           id: TestAccountId))
                    {
                        var admin = authConnection.CreateCommand();
                        admin.CommandText = "UPDATE Accounts SET Role = $admin WHERE Id = $id;";
                        admin.Parameters.AddWithValue("$admin", Roles.Administrador);
                        admin.Parameters.AddWithValue("$id", TestAccountId);
                        admin.ExecuteNonQuery();
                        Console.WriteLine("[DatabaseManager] Test account created, administrator.");
                    }
                    else
                        Console.WriteLine($"[DatabaseManager] Could not create the test account: {reason}");
                }
            }
        }

        /// <summary>
        /// Static profession catalogue from the 3.6.10.10 client data. Variable-length arrays
        /// are normalized so recipes and skill capabilities can be queried directly by handlers.
        /// This is catalogue data only; character job levels will belong to a separate table.
        /// </summary>
        private static void EnsureProfessionCatalogSchema(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Jobs (
                    Id INTEGER PRIMARY KEY,
                    NameId INTEGER NOT NULL,
                    IconId INTEGER NOT NULL,
                    HasLegendaryCraft INTEGER NOT NULL DEFAULT 0
                );

                CREATE TABLE IF NOT EXISTS Skills (
                    Id INTEGER PRIMARY KEY,
                    NameId INTEGER NOT NULL,
                    ParentJobId INTEGER NOT NULL,
                    ElementActionId INTEGER NOT NULL,
                    LevelMin INTEGER NOT NULL,
                    GatheredResourceItem INTEGER NOT NULL,
                    Cursor INTEGER NOT NULL,
                    Range INTEGER NOT NULL,
                    UseAnimation TEXT NOT NULL DEFAULT '',
                    UseRangeInClient INTEGER NOT NULL DEFAULT 0,
                    ClientDisplay INTEGER NOT NULL DEFAULT 0,
                    AvailableInHouse INTEGER NOT NULL DEFAULT 0,
                    AllowMarking INTEGER NOT NULL DEFAULT 0,
                    IsForgemagus INTEGER NOT NULL DEFAULT 0,
                    FOREIGN KEY (ParentJobId) REFERENCES Jobs(Id)
                );

                CREATE TABLE IF NOT EXISTS SkillCraftableItems (
                    SkillId INTEGER NOT NULL,
                    ItemId INTEGER NOT NULL,
                    Position INTEGER NOT NULL,
                    PRIMARY KEY (SkillId, Position),
                    FOREIGN KEY (SkillId) REFERENCES Skills(Id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS SkillModifiableItemTypes (
                    SkillId INTEGER NOT NULL,
                    ItemTypeId INTEGER NOT NULL,
                    Position INTEGER NOT NULL,
                    PRIMARY KEY (SkillId, Position),
                    FOREIGN KEY (SkillId) REFERENCES Skills(Id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS Recipes (
                    ResultId INTEGER PRIMARY KEY,
                    ResultNameId INTEGER NOT NULL,
                    ResultTypeId INTEGER NOT NULL,
                    ResultLevel INTEGER NOT NULL,
                    JobId INTEGER NOT NULL,
                    SkillId INTEGER NOT NULL,
                    FOREIGN KEY (JobId) REFERENCES Jobs(Id),
                    FOREIGN KEY (SkillId) REFERENCES Skills(Id)
                );

                CREATE TABLE IF NOT EXISTS RecipeIngredients (
                    ResultId INTEGER NOT NULL,
                    Position INTEGER NOT NULL,
                    IngredientId INTEGER NOT NULL,
                    Quantity INTEGER NOT NULL,
                    PRIMARY KEY (ResultId, Position),
                    FOREIGN KEY (ResultId) REFERENCES Recipes(ResultId) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS IX_Skills_ParentJobId ON Skills(ParentJobId);
                CREATE INDEX IF NOT EXISTS IX_Skills_ElementActionId ON Skills(ElementActionId);
                CREATE INDEX IF NOT EXISTS IX_Recipes_JobId ON Recipes(JobId);
                CREATE INDEX IF NOT EXISTS IX_Recipes_SkillId ON Recipes(SkillId);
                CREATE INDEX IF NOT EXISTS IX_RecipeIngredients_IngredientId
                    ON RecipeIngredients(IngredientId);
            ";
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// The passages between maps imported from the normalised catalogue.
        ///
        /// The key carries the destination inside so that the ambiguous candidates can be stored too -- the
        /// ones that give two destinations for the same element -- which necessarily stay switched off. The
        /// game only loads the rows with Enabled=1.
        ///
        /// Criterion is what whoever takes the passage has to meet, as the catalogue writes it:
        /// the world graph's transitions carry one (135 of the 2.73 routes, «(Qa=1938|Qf=1938)»,
        /// «PO&lt;17277,1»...). It came last, so it is added to a table that lacks it -- the one in
        /// datos/world.zip, or a base made before it -- and goes last in a new one too.
        /// </summary>
        internal static void EnsureInteractiveTeleportSchema(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS InteractiveTeleports (
                    SourceMapId INTEGER NOT NULL,
                    ElementId INTEGER NOT NULL,
                    SourceCellId INTEGER NOT NULL,
                    GfxId INTEGER NOT NULL,
                    InteractiveType INTEGER NOT NULL,
                    SkillId INTEGER NOT NULL,
                    DestinationMapId INTEGER NOT NULL,
                    DestinationCellId INTEGER NOT NULL,
                    SourceVersion TEXT NOT NULL,
                    Confidence TEXT NOT NULL,
                    ValidationStatus TEXT NOT NULL,
                    Enabled INTEGER NOT NULL DEFAULT 0,
                    Criterion TEXT NOT NULL DEFAULT '',
                    PRIMARY KEY (SourceMapId, ElementId, DestinationMapId, DestinationCellId)
                );

                CREATE INDEX IF NOT EXISTS IX_InteractiveTeleports_Source
                    ON InteractiveTeleports(SourceMapId, ElementId);
                CREATE INDEX IF NOT EXISTS IX_InteractiveTeleports_EnabledMap
                    ON InteractiveTeleports(Enabled, SourceMapId);
            ";
            command.ExecuteNonQuery();

            // SQLite has no ADD COLUMN IF NOT EXISTS, so the table is looked at first.
            using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA table_info(InteractiveTeleports);";
                using var reader = check.ExecuteReader();
                while (reader.Read())
                    if (string.Equals(reader.GetString(1), "Criterion", StringComparison.OrdinalIgnoreCase))
                        return;
            }
            using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE InteractiveTeleports ADD COLUMN Criterion TEXT NOT NULL DEFAULT '';";
            add.ExecuteNonQuery();
            Console.WriteLine("[SQLite] Criterion column added to InteractiveTeleports.");
        }

        /// <summary>
        /// The same, on a connection of its own: for <see cref="TeleportManager"/>, which a test can
        /// start on a base <see cref="Initialize"/> never went through.
        /// </summary>
        internal static void EnsureInteractiveTeleportSchema()
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            EnsureInteractiveTeleportSchema(connection);
        }

        public static void EnsureMobsSeeded(SqliteConnection connection)
            => EnsureMobsSeeded(connection, null);

        private static void EnsureMobsSeeded(SqliteConnection connection, MapManager.CellPreload? cells)
        {
            var timing = StartupTimings.Begin("seed");
            var checkCmd = connection.CreateCommand();
            checkCmd.CommandText = "SELECT COUNT(*) FROM MapMobs;";
            long count = (long)checkCmd.ExecuteScalar();
            timing?.Mark("count", count);
            if (count > 0)
            {
                // The subareas a newer client brings have their monsters and not one group yet.
                var bare = SubareasWithoutGroups(connection);
                timing?.Mark("subareas_without_groups", bare.Count);
                if (bare.Count == 0) return;
                MapManager.Initialize(cells);
                timing?.Mark("maps");
                PopulateMapMobs(connection, bare);
                timing?.Mark("populate_missing");
                return;
            }

            Console.WriteLine("[DatabaseManager] Auto-seeding Monsters, Subareas, MapSubareas, and MapMobs from JSON...");

            string basePath = Paths.DataDir;
            if (!Directory.Exists(basePath))
            {
                basePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dofus3_data");
            }

            if (!Directory.Exists(basePath))
            {
                Console.WriteLine($"[DatabaseManager] Warning: JSON directory not found at {basePath}. Skipping auto-seeding.");
                return;
            }

            var checkMonsters = connection.CreateCommand();
            checkMonsters.CommandText = "SELECT COUNT(*) FROM Monsters;";
            long mCount = (long)checkMonsters.ExecuteScalar();
            if (mCount == 0)
            {
                using var transaction = connection.BeginTransaction();
                try
                {
                    string monstersPath = Path.Combine(basePath, "monsters.json");
                    if (File.Exists(monstersPath))
                    {
                        using var fs = new FileStream(monstersPath, FileMode.Open, FileAccess.Read);
                        using var doc = System.Text.Json.JsonDocument.Parse(fs);
                        var refsArr = doc.RootElement.GetProperty("references").GetProperty("RefIds");
                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO Monsters (Id, NameId, Look, Grades) VALUES ($id, $nameId, $look, $grades);";
                        insertCmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
                        insertCmd.Parameters.Add("$nameId", Microsoft.Data.Sqlite.SqliteType.Integer);
                        insertCmd.Parameters.Add("$look", Microsoft.Data.Sqlite.SqliteType.Text);
                        insertCmd.Parameters.Add("$grades", Microsoft.Data.Sqlite.SqliteType.Text);
                        int countM = 0;
                        for (int i = 0; i < refsArr.GetArrayLength(); i++)
                        {
                            if (!refsArr[i].TryGetProperty("data", out var data)) continue;
                            int monsterId = data.TryGetProperty("id", out var mid) ? mid.GetInt32() : 0;
                            if (monsterId == 0) continue;
                            int nameId = data.TryGetProperty("nameId", out var nid) ? nid.GetInt32() : 0;
                            string look = data.TryGetProperty("look", out var lk) ? lk.GetString() ?? "" : "";
                            string grades = data.TryGetProperty("grades", out var gr) ? gr.GetRawText() : "[]";
                            insertCmd.Parameters["$id"].Value = monsterId;
                            insertCmd.Parameters["$nameId"].Value = nameId;
                            insertCmd.Parameters["$look"].Value = look;
                            insertCmd.Parameters["$grades"].Value = grades;
                            insertCmd.ExecuteNonQuery();
                            countM++;
                        }
                        Console.WriteLine($"[DatabaseManager] Inserted {countM} monsters into DB.");
                    }

                    string subareasPath = Path.Combine(basePath, "subareas.json");
                    if (File.Exists(subareasPath))
                    {
                        using var fs = new FileStream(subareasPath, FileMode.Open, FileAccess.Read);
                        using var doc = System.Text.Json.JsonDocument.Parse(fs);
                        var refsArr = doc.RootElement.GetProperty("references").GetProperty("RefIds");
                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO Subareas (Id, Monsters) VALUES ($id, $monsters);";
                        insertCmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
                        insertCmd.Parameters.Add("$monsters", Microsoft.Data.Sqlite.SqliteType.Text);
                        for (int i = 0; i < refsArr.GetArrayLength(); i++)
                        {
                            if (!refsArr[i].TryGetProperty("data", out var data)) continue;
                            int subAreaId = data.TryGetProperty("id", out var sid) ? sid.GetInt32() : 0;
                            if (subAreaId == 0) continue;
                            string monsters = data.TryGetProperty("monsters", out var mst) ? mst.GetRawText() : "[]";
                            insertCmd.Parameters["$id"].Value = subAreaId;
                            insertCmd.Parameters["$monsters"].Value = monsters;
                            insertCmd.ExecuteNonQuery();
                        }
                    }

                    string mapsPath = Path.Combine(basePath, "maps_information.json");
                    if (File.Exists(mapsPath))
                    {
                        using var fs = new FileStream(mapsPath, FileMode.Open, FileAccess.Read);
                        using var doc = System.Text.Json.JsonDocument.Parse(fs);
                        var refsArr = doc.RootElement.GetProperty("references").GetProperty("RefIds");
                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO MapSubareas (MapId, SubAreaId) VALUES ($id, $subid);";
                        insertCmd.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Integer);
                        insertCmd.Parameters.Add("$subid", Microsoft.Data.Sqlite.SqliteType.Integer);
                        for (int i = 0; i < refsArr.GetArrayLength(); i++)
                        {
                            if (!refsArr[i].TryGetProperty("data", out var data)) continue;
                            long mapId = data.TryGetProperty("id", out var mid) ? mid.GetInt64() : 0;
                            if (mapId == 0) continue;
                            int subAreaId = data.TryGetProperty("subAreaId", out var sid) ? sid.GetInt32() : 0;
                            insertCmd.Parameters["$id"].Value = mapId;
                            insertCmd.Parameters["$subid"].Value = subAreaId;
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    transaction.Commit();
                }
                catch (Exception ex)
                {
                    transaction.Rollback();
                    Console.WriteLine("[DatabaseManager] Error seeding JSON data: " + ex.Message);
                }
            }

            timing?.Mark("import");
            PopulateMapMobs(connection);
            timing?.Mark("populate_all");
        }

        /// <summary>The subareas with monsters of their own and maps, none of which has a single group.</summary>
        private static HashSet<int> SubareasWithoutGroups(SqliteConnection connection)
        {
            using var command = connection.CreateCommand();
            // Subtract occupied subareas once, rather than searching their maps again for every candidate map.
            command.CommandText = """
                SELECT s.Id FROM Subareas s JOIN MapSubareas m ON m.SubAreaId = s.Id
                WHERE s.Monsters NOT IN ('[]', '{"Array":[]}')
                EXCEPT
                SELECT m.SubAreaId FROM MapSubareas m JOIN MapMobs g ON g.MapId = m.MapId;
                """;
            using var reader = command.ExecuteReader();
            var bare = new HashSet<int>();
            while (reader.Read()) bare.Add(reader.GetInt32(0));
            return bare;
        }

        /// <param name="only">The subareas to fill; every one of them when left out.</param>
        private static void PopulateMapMobs(SqliteConnection connection, IReadOnlySet<int>? only = null)
        {
            var monsters = new Dictionary<int, Managers.MobSpawnManager.MonsterData>();
            var subareas = new Dictionary<int, List<int>>();
            var mapSubareas = new Dictionary<long, int>();

            var cmdMonsters = connection.CreateCommand();
            cmdMonsters.CommandText = "SELECT Id, NameId, Look, Grades FROM Monsters;";
            using (var reader = cmdMonsters.ExecuteReader())
            {
                while (reader.Read())
                {
                    var data = new Managers.MobSpawnManager.MonsterData
                    {
                        Id = reader.GetInt32(0),
                        NameId = reader.GetInt32(1),
                        Look = reader.GetString(2)
                    };
                    string gradesJson = reader.GetString(3);
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(gradesJson);
                        var root = doc.RootElement;
                        if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("Array", out var arrProp))
                        {
                            root = arrProp;
                        }
                        if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var g in root.EnumerateArray())
                            {
                                int lvl = g.TryGetProperty("level", out var l) ? l.GetInt32() : 1;
                                data.Grades.Add(new Managers.MobSpawnManager.MonsterGrade { Level = lvl });
                            }
                        }
                    }
                    catch { }
                    monsters[data.Id] = data;
                }
            }

            var cmdSubareas = connection.CreateCommand();
            cmdSubareas.CommandText = "SELECT Id, Monsters FROM Subareas;";
            using (var reader = cmdSubareas.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetInt32(0);
                    var list = new List<int>();
                    string monstersJson = reader.GetString(1);
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(monstersJson);
                        if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var m in doc.RootElement.EnumerateArray()) list.Add(m.GetInt32());
                        }
                        else if (doc.RootElement.TryGetProperty("Array", out var arrProp))
                        {
                            foreach (var m in arrProp.EnumerateArray()) list.Add(m.GetInt32());
                        }
                    }
                    catch { }
                    subareas[id] = list;
                }
            }

            var cmdMapSubareas = connection.CreateCommand();
            cmdMapSubareas.CommandText = "SELECT MapId, SubAreaId FROM MapSubareas;";
            using (var reader = cmdMapSubareas.ExecuteReader())
            {
                while (reader.Read()) mapSubareas[reader.GetInt64(0)] = reader.GetInt32(1);
            }

            using var lowest = connection.CreateCommand();
            lowest.CommandText = "SELECT COALESCE(MIN(MobId) - 1, -1000000) FROM MapMobs;";
            long currentMobId = Math.Min(-1000000, Convert.ToInt64(lowest.ExecuteScalar()));
            Random rand = new Random();

            using var transaction = connection.BeginTransaction();
            var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = transaction;
            insertCmd.CommandText = "INSERT INTO MapMobs (MapId, MobId, CellId, MembersJson) VALUES ($mapId, $mobId, $cellId, $json);";
            insertCmd.Parameters.Add("$mapId", Microsoft.Data.Sqlite.SqliteType.Integer);
            insertCmd.Parameters.Add("$mobId", Microsoft.Data.Sqlite.SqliteType.Integer);
            insertCmd.Parameters.Add("$cellId", Microsoft.Data.Sqlite.SqliteType.Integer);
            insertCmd.Parameters.Add("$json", Microsoft.Data.Sqlite.SqliteType.Text);

            int totalSpawns = 0;
            foreach (var kvp in mapSubareas)
            {
                long mapId = kvp.Key;
                int subAreaId = kvp.Value;
                if (only != null && !only.Contains(subAreaId)) continue;

                if (!subareas.TryGetValue(subAreaId, out var allowedMonsters) || allowedMonsters.Count == 0) continue;
                var validMonsters = MobSpawnManager.RoamingRoster(allowedMonsters, monsters)
                    .Where(id => !MobSpawnManager.BossOutsideItsDungeon(mapId, id)).ToList();
                if (validMonsters.Count == 0) continue;

                int numMobs = rand.Next(2, 5); // 2 to 4 groups
                var validCells = Managers.MobSpawnManager.GetInnerWalkableCells(mapId);
                var usedCells = new HashSet<int>();

                for (int i = 0; i < numMobs; i++)
                {
                    int groupSize = rand.Next(1, 9); // 1 to 8 members (official Dofus range)
                    int cellId = validCells[rand.Next(validCells.Count)];
                    while (usedCells.Contains(cellId) && usedCells.Count < validCells.Count)
                    {
                        cellId = validCells[rand.Next(validCells.Count)];
                    }
                    usedCells.Add(cellId);

                    long mobId = currentMobId--;

                    var members = new List<object>();
                    for (int m = 0; m < groupSize; m++)
                    {
                        int monsterId = validMonsters[rand.Next(validMonsters.Count)];
                        var mData = monsters[monsterId];
                        int gradeIdx = 0;
                        int lvl = 1;
                        if (mData.Grades.Count > 0)
                        {
                            gradeIdx = rand.Next(mData.Grades.Count);
                            lvl = mData.Grades[gradeIdx].Level;
                        }
                        members.Add(new { id = monsterId, grade = gradeIdx, level = lvl });
                    }

                    insertCmd.Parameters["$mapId"].Value = mapId;
                    insertCmd.Parameters["$mobId"].Value = mobId;
                    insertCmd.Parameters["$cellId"].Value = cellId;
                    insertCmd.Parameters["$json"].Value = System.Text.Json.JsonSerializer.Serialize(members);
                    insertCmd.ExecuteNonQuery();
                    totalSpawns++;
                }
            }
            transaction.Commit();
            Console.WriteLine($"[DatabaseManager] Successfully auto-seeded {totalSpawns} mobs into MapMobs table.");
        }

        // --- Auth Operations & Security (Anti-SQL Injection & Anti-DDoS) ---

        public class DbAccount
        {
            public long Id { get; set; }
            public string Login { get; set; } = "";
            public string Nickname { get; set; } = "";

            /// <summary>What this account can do. See <see cref="Roles"/>.</summary>
            public int Role { get; set; } = Roles.PorDefecto;

            /// <summary>Whether it may sign in. Only <see cref="AllAccounts"/> fills it; elsewhere, <see cref="IsAccountActive"/>.</summary>
            public bool Active { get; set; } = true;
        }

        /// <summary>Whether each account may sign in. Those from before the column could, and still can.</summary>
        internal static void EnsureActiveColumn(SqliteConnection connection)
        {
            using var look = connection.CreateCommand();
            look.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Accounts') WHERE name = 'Active';";
            if ((long)look.ExecuteScalar()! > 0) return;
            using var add = connection.CreateCommand();
            add.CommandText = "ALTER TABLE Accounts ADD COLUMN Active INTEGER NOT NULL DEFAULT 1;";
            add.ExecuteNonQuery();
            Console.WriteLine("[DatabaseManager] Active column added to Accounts; every account is active.");
        }

        /// <summary>Whether an account may sign in. False only when the database says so.</summary>
        public static bool IsAccountActive(long accountId)
        {
            if (accountId <= 0) return true;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Active FROM Accounts WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", accountId);
                return command.ExecuteScalar() is not 0L;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read whether account {accountId} is active: {ex.Message}");
                return true;
            }
        }

        /// <summary>
        /// Activates an account, or deactivates it and ends the launcher's and the game's stored sessions, in one write.
        /// It throws when it cannot: whoever asked must not believe it was done.
        /// </summary>
        internal static void SetAccountActive(long accountId, bool active)
        {
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = active
                ? "UPDATE Accounts SET Active = 1 WHERE Id = $id;"
                : "UPDATE Accounts SET Active = 0, LauncherToken = NULL, GameToken = NULL WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", accountId);
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("No such account.");
        }

        public static bool ValidateAccountCredentials(string login, string password, string clientIp, out DbAccount? account, out string errorMessage)
        {
            account = null;
            errorMessage = "";

            // Shape of the name first, so the throttle counts "keka" and "Keka" as one account and
            // so a request with nothing in it never books an attempt against anybody.
            login = (login ?? "").Trim().ToLowerInvariant();
            password = (password ?? "").Trim();

            if (string.IsNullOrEmpty(login) || string.IsNullOrEmpty(password))
            {
                errorMessage = "Please enter a username and a password.";
                return false;
            }

            // Booked BEFORE the query and before Claves.Comprueba, which is a PBKDF2 on purpose.
            // The old check read the counter here and incremented at the bottom of the method, so
            // parallel attempts all walked past a limit that had not been written yet and each one
            // bought its own hash. See LoginThrottle for the other three holes.
            if (!Managers.LoginThrottle.TryBegin(clientIp, login, DateTime.UtcNow, out errorMessage))
            {
                return false;
            }

            if (!System.Text.RegularExpressions.Regex.IsMatch(login, @"^[a-zA-Z0-9_@.-]{3,32}$"))
            {
                errorMessage = "The username contains invalid characters or has the wrong length (3-32 characters).";
                return false;
            }

            // 3. Parametrized Query against auth.db
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                // The password is no longer compared in the SQL. Before this was «AND Password = $pass»,
                // which forces having the password stored in clear to be able to match it; now what is
                // stored is fetched and Claves checks it, which knows both the hashed ones and the old
                // ones.
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Login, Nickname, Role, Password FROM Accounts " +
                                      "WHERE LOWER(Login) = $login;";
                command.Parameters.AddWithValue("$login", login);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    string guardada = reader.IsDBNull(4) ? "" : reader.GetString(4);
                    if (Managers.Claves.Comprueba(password, guardada, out bool reescribir))
                    {
                        account = new DbAccount
                        {
                            Id = reader.GetInt64(0),
                            Login = reader.GetString(1),
                            Nickname = AccountPublicIdentity.NicknameOf(reader.GetInt64(0), reader.GetString(2)),
                            Role = reader.IsDBNull(3) ? Roles.PorDefecto : reader.GetInt32(3),
                        };

                        // It is the only moment the password is in hand and it is known to be the right one,
                        // so this is where the one stored in clear is converted. The old database hashes
                        // itself as each one signs in.
                        if (reescribir) ReescribirClave(account.Id, password);

                        Managers.LoginThrottle.Succeeded(clientIp, login);
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager Error] Authentication error: {ex.Message}");
            }

            // No counting here: the attempt was already booked at the top, which is the whole
            // point. Reaching this line just means it stays booked.
            errorMessage = "Wrong username or password.";
            return false;
        }

        /// <summary>
        /// What that account can do.
        ///
        /// The database is asked every time, it is not kept in the session: that way taking a role away from
        /// somebody takes effect at once and not whenever he feels like reconnecting. They are accounts, not
        /// millions of rows, and the query goes by primary key.
        /// </summary>
        public static int GetAccountRole(long accountId)
        {
            return TryGetAccountRole(accountId, out int role) ? role : Roles.PorDefecto;
        }

        /// <summary>Reads an account's role, distinguishing unavailable data from the default player role.</summary>
        public static bool TryGetAccountRole(long accountId, out int role)
        {
            role = Roles.PorDefecto;
            if (accountId <= 0) return false;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Role FROM Accounts WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", accountId);
                object? valor = command.ExecuteScalar();
                if (valor == null || valor == DBNull.Value) return false;
                role = Convert.ToInt32(valor);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the role of {accountId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>Changes an account's role by its name. Returns false if it does not exist.</summary>
        public static bool SetAccountRole(string login, int role, out int cuantas)
        {
            cuantas = 0;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "UPDATE Accounts SET Role = $role WHERE LOWER(Login) = $login;";
                command.Parameters.AddWithValue("$role", Math.Clamp(role, Roles.Jugador, Roles.Administrador));
                command.Parameters.AddWithValue("$login", (login ?? "").Trim().ToLowerInvariant());
                cuantas = command.ExecuteNonQuery();
                return cuantas > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not change the role of {login}: {ex.Message}");
                return false;
            }
        }

        /// <summary>The test account every installation comes with: see where Initialize creates it.</summary>
        public const string TestAccountLogin = "keka", TestAccountPassword = "test";

        /// <summary>
        /// Its id: the one the characters of keka that datos/world.zip carries belong to, and the
        /// one the account always had (the first of the two the old seed wrote, 188940901).
        /// </summary>
        public const long TestAccountId = 188940901;

        /// <summary>Whether an account still has the password that every installation comes with, which anybody can read.</summary>
        internal static bool HasTestPassword(long accountId)
        {
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Password FROM Accounts WHERE Id = $id AND LOWER(Login) = $login;";
            command.Parameters.AddWithValue("$id", accountId);
            command.Parameters.AddWithValue("$login", TestAccountLogin);
            return command.ExecuteScalar() is string stored && Managers.Claves.Comprueba(TestAccountPassword, stored, out _);
        }

        /// <summary>Whether an account with that login exists, whatever its case.</summary>
        public static bool AccountExists(string login)
        {
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM Accounts WHERE LOWER(Login) = $login;";
            command.Parameters.AddWithValue("$login", (login ?? "").Trim().ToLowerInvariant());
            return (long)(command.ExecuteScalar() ?? 0L) > 0;
        }

        /// <summary>The id of the account with that login, whatever its case; 0 when there is none.</summary>
        public static long AccountIdOf(string login)
        {
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id FROM Accounts WHERE LOWER(Login) = $login;";
            command.Parameters.AddWithValue("$login", (login ?? "").Trim().ToLowerInvariant());
            return command.ExecuteScalar() is long id ? id : 0;
        }

        internal static bool ValidPassword(string password) => password.Length is >= 3 and <= 32;

        /// <summary>
        /// Gives an account another password and ends the launcher's and the game's stored sessions, in one write.
        /// It throws when it cannot: whoever asked must not believe it was changed.
        /// </summary>
        internal static void ChangePassword(long accountId, string password)
        {
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Accounts SET Password = $pass, LauncherToken = NULL, GameToken = NULL WHERE Id = $id;";
            // Trimmed as when signing up and signing in.
            command.Parameters.AddWithValue("$pass", Managers.Claves.Cifrar(password.Trim()));
            command.Parameters.AddWithValue("$id", accountId);
            if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("No such account.");
        }

        /// <param name="id">
        /// The account's id, for the test account only: its characters in the shipped world.db
        /// belong to it. Zero, as for anybody who signs up, lets the table pick; one already taken
        /// does too.
        /// </param>
        /// <param name="active">Whether it may sign in at once: <see cref="ServerSettings.NewAccountsActive"/> for somebody who signs up.</param>
        public static bool RegisterNewAccount(string login, string password, string nickname, string clientIp, out string errorMessage,
                                              long id = 0, bool active = true)
        {
            errorMessage = "";

            login = (login ?? "").Trim().ToLowerInvariant();
            password = (password ?? "").Trim();
            nickname = (nickname ?? "").Trim();

            if (!System.Text.RegularExpressions.Regex.IsMatch(login, @"^[a-zA-Z0-9_@.-]{3,32}$"))
            {
                errorMessage = "The username may only contain letters, digits and the characters _ @ . - (3-32 characters).";
                return false;
            }

            if (!ValidPassword(password))
            {
                errorMessage = "The password must be between 3 and 32 characters long.";
                return false;
            }

            if (string.IsNullOrEmpty(nickname)) nickname = login;

            lock (AccountPublicIdentity.Gate)
            {
            if (!NameLetters.IsOneAlphabet(nickname))
            {
                errorMessage = "The public nickname must not mix the letters of two alphabets.";
                return false;
            }
            if (AccountPublicIdentity.ProtectedNickname(nickname) || AccountPublicIdentity.PassesForAnother(nickname))
            {
                errorMessage = "That public nickname is already used or reserved.";
                return false;
            }
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                var checkCmd = connection.CreateCommand();
                checkCmd.CommandText = "SELECT COUNT(*) FROM Accounts WHERE LOWER(Login) = $login;";
                checkCmd.Parameters.AddWithValue("$login", login);
                if ((long)(checkCmd.ExecuteScalar() ?? 0L) > 0)
                {
                    errorMessage = "That username is already registered.";
                    return false;
                }

                // The subscription is written here, not left for the next start's filling. An account
                // created with the server already running was born with the column empty and used the
                // default value until somebody restarted: it worked, but then the date the player sees
                // is nowhere and cannot be changed for him.
                if (id > 0)
                {
                    var taken = connection.CreateCommand();
                    taken.CommandText = "SELECT COUNT(*) FROM Accounts WHERE Id = $id;";
                    taken.Parameters.AddWithValue("$id", id);
                    if ((long)(taken.ExecuteScalar() ?? 0L) > 0) id = 0;
                }

                var insertCmd = connection.CreateCommand();
                insertCmd.CommandText = id > 0
                    ? "INSERT INTO Accounts (Id, Login, Password, Nickname, SubscriptionEnd, Active) " +
                      "VALUES ($id, $login, $pass, $nick, $hasta, $active);"
                    : "INSERT INTO Accounts (Login, Password, Nickname, SubscriptionEnd, Active) " +
                      "VALUES ($login, $pass, $nick, $hasta, $active);";
                insertCmd.Parameters.AddWithValue("$active", active ? 1 : 0);
                if (id > 0) insertCmd.Parameters.AddWithValue("$id", id);
                insertCmd.Parameters.AddWithValue("$login", login);
                insertCmd.Parameters.AddWithValue("$pass", Managers.Claves.Cifrar(password));
                insertCmd.Parameters.AddWithValue("$nick", nickname);
                insertCmd.Parameters.AddWithValue("$hasta", Network.Subscription.DefaultEndDate());
                insertCmd.ExecuteNonQuery();

                return true;
            }
            catch (Exception ex)
            {
                errorMessage = $"Error registering the account: {ex.Message}";
                return false;
            }
            }
        }

        /// <summary>
        /// Writes an account's password again, now hashed.
        ///
        /// It is only called from inside a sign-in that went well, that is with the password verified. If it
        /// fails nothing is said to whoever signs in -- he is already in -- but it is noted: that it cannot
        /// be converted is the database's business, not his.
        /// </summary>
        private static void ReescribirClave(long cuenta, string clave)
        {
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "UPDATE Accounts SET Password = $pass WHERE Id = $id;";
                command.Parameters.AddWithValue("$pass", Managers.Claves.Cifrar(clave));
                command.Parameters.AddWithValue("$id", cuenta);
                command.ExecuteNonQuery();
                Console.WriteLine($"[Auth] The password of account {cuenta} is already encrypted.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Auth] Could not encrypt the password of {cuenta}: {ex.Message}");
            }
        }

        /// <summary>
        /// Until when an account is subscribed, as it travels. Empty string if there is nothing.
        /// </summary>
        /// <remarks>
        /// With try/catch for the same reason as its neighbours: this is asked on the authentication path and
        /// on every client launch, and a half-made database -- a first start, the continuous integration,
        /// which only unzips the world -- answers «no such table: Accounts» by throwing. That exception would
        /// rise up to the connection handler, which is code that runs for EVERYBODY who shows up. It already
        /// happened once with GetAccountIdByToken and took down the whole continuous integration.
        /// </remarks>
        public static string GetSubscriptionEnd(long accountId)
            => Managers.ShopStore.Live.SubscriptionEnd(accountId, GetRawSubscriptionEnd(accountId));

        // The shop extends the entitlement atomically in world.db and never edits auth.db.
        internal static string GetRawSubscriptionEnd(long accountId)
        {
            if (accountId <= 0) return "";
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT SubscriptionEnd FROM Accounts WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", accountId);
                return command.ExecuteScalar() as string ?? "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the subscription of {accountId}: {ex.Message}");
                return "";
            }
        }

        /// <summary>
        /// Stores the LAUNCHER's session. It is a token separate from the game's on purpose: the game's is
        /// rotated by the client every time it starts, and if they were the same, opening a client would
        /// leave the launcher without a session for the next time.
        /// </summary>
        public static void SetLauncherToken(long accountId, string token)
        {
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "UPDATE Accounts SET LauncherToken = $token WHERE Id = $id;";
                command.Parameters.AddWithValue("$token", token);
                command.Parameters.AddWithValue("$id", accountId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not save the launcher session: {ex.Message}");
            }
        }

        /// <summary>Whose launcher session this is, or zero if nobody recognises it.</summary>
        public static long GetAccountIdByLauncherToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return 0;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM Accounts WHERE LauncherToken = $token;";
                command.Parameters.AddWithValue("$token", token);
                var result = command.ExecuteScalar();
                return result != null ? (long)result : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the launcher session: {ex.Message}");
                return 0;
            }
        }

        /// <summary>Stores an account's game token, overwriting the previous one.</summary>
        /// <remarks>
        /// With its net for the same reason as <see cref="GetAccountIdByToken"/>: four places call it --
        /// HAAPI twice, the Zaap and the control channel --, all of them while serving a request, and without
        /// an authentication database SQLite throws instead of answering. Not being able to store the token
        /// is bad; taking the whole request down with it is worse.
        /// </remarks>
        public static void SetGameToken(long accountId, string token)
        {
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = @"
                    UPDATE Accounts
                    SET GameToken = $token
                    WHERE Id = $id;
                ";
                command.Parameters.AddWithValue("$token", token);
                command.Parameters.AddWithValue("$id", accountId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not save the token of account " +
                                  $"{accountId}: {ex.Message}");
            }
        }

        /// <summary>Every account by login, with the nickname of its own row (see <see cref="AccountPublicIdentity.All"/>).</summary>
        internal static List<DbAccount> AllAccounts()
        {
            var all = new List<DbAccount>();
            using var connection = new SqliteConnection(AuthConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Login, Nickname, Role, Active FROM Accounts ORDER BY LOWER(Login);";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                all.Add(new DbAccount { Id = reader.GetInt64(0), Login = reader.GetString(1), Nickname = reader.GetString(2), Role = reader.GetInt32(3), Active = reader.GetInt64(4) != 0 });
            return all;
        }

        /// <summary>The accounts with a character whose name holds this text.</summary>
        internal static HashSet<long> AccountsWithCharacterNamed(string text)
        {
            var owners = new HashSet<long>();
            using var connection = new SqliteConnection(WorldConnectionString).WithNames();
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT DISTINCT AccountId FROM Characters WHERE INSTR(name_fold(Name), name_fold($text)) > 0;";
            command.Parameters.AddWithValue("$text", text);
            using var reader = command.ExecuteReader();
            while (reader.Read()) owners.Add(reader.GetInt64(0));
            return owners;
        }

        public static DbAccount? GetAccountById(long accountId)
        {
            if (accountId <= 0) return null;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Login, Nickname FROM Accounts WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", accountId);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    return new DbAccount
                    {
                        Id = reader.GetInt64(0),
                        Login = reader.GetString(1),
                        Nickname = AccountPublicIdentity.NicknameOf(accountId, reader.GetString(2))
                    };
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error reading account {accountId}: {ex.Message}");
            }
            return null;
        }

        /// <summary>
        /// A game token's account. Zero if it belongs to nobody.
        /// </summary>
        /// <remarks>
        /// With its net, the same as <see cref="GetAccountIdByLauncherToken"/>, which is right next to it
        /// and did have one. This one did not, and it was no detail: if the authentication database does not
        /// exist yet -- first start, or the file deleted -- SQLite throws «no such table: Accounts» and the
        /// exception rises through ResolveToken up to the connection handler, which is code that runs for
        /// EVERY client that shows up.
        ///
        /// Zero means «I do not know it», which is the right answer when there is nowhere to look. The
        /// continuous integration uncovered it, since there is no auth.db there.
        /// </remarks>
        public static long GetAccountIdByToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return 0;

            try
            {
                using var connection = new SqliteConnection(AuthConnectionString);
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM Accounts WHERE GameToken = $token;";
                command.Parameters.AddWithValue("$token", token);
                var result = command.ExecuteScalar();
                return result != null ? (long)result : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not look up the game token: {ex.Message}");
                return 0;
            }
        }

        // --- Servers ---

        /// <summary>
        /// The server the emulated world lives on. The client resolves each server's name and
        /// artwork by id against its own data, so we use one it already knows about.
        /// </summary>
        public static int DefaultServerId => ServerSettings.Current.ClientServerId;

        /// <summary>Where a character starts, and where one goes back to if it ends up nowhere.
        /// The same values the Characters table gives a new row.</summary>
        public const long StartingMap = 154010884L;
        public const int StartingCell = 315;

        /// <summary>Status advertised over HTTP for a server that can be joined.</summary>
        public const int ServerStatusOnline = 3;

        /// <summary>
        /// Status of a server that shows up in the list but does not accept connections. This is
        /// the most likely value according to the classic Dofus enum, where 3 means online; it
        /// could not be verified against a capture because that traffic is encrypted. If the
        /// client does not render it as expected, change it with an UPDATE on the Servers table.
        /// </summary>
        public const int ServerStatusNoJoin = 4;

        public class DbServer
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            /// <summary>Server category, exactly as it travels in the protocol's server list.</summary>
            public int Type { get; set; } = 1;
            /// <summary>Status advertised over HTTP; decides the colour on the selection screen.</summary>
            public int Status { get; set; } = ServerStatusOnline;
            /// <summary>Whether it accepts connections. Checked here, not only on the client.</summary>
            public bool Joinable { get; set; }
            public bool IsDefault { get; set; }
        }

        /// <summary>
        /// The servers on offer. Only one of them is open: the rest show up in the list but
        /// cannot be joined, so the screen looks populated without promising worlds that do not
        /// exist. The ids and their category come from the real capture; the client resolves
        /// each server's name against its own data.
        /// </summary>
        internal static void SeedServers(SqliteConnection connection, int serverId, bool epic = false)
        {
            if (serverId <= 0) throw new ArgumentOutOfRangeException(nameof(serverId));
            string language = ServerNames.ServerLanguage;
            if (!Enum.IsDefined(typeof(ServerId), serverId))
                Console.WriteLine($"[SQLite] ServerId {serverId} is absent from the known client catalogue; using a generic server name.");
            using var transaction = connection.BeginTransaction();
            using var read = connection.CreateCommand();
            read.Transaction = transaction;
            read.CommandText = "SELECT Id, Joinable FROM Servers ORDER BY Id;";
            var servers = new List<(int Id, bool Joinable)>();
            using (var reader = read.ExecuteReader())
                while (reader.Read()) servers.Add((reader.GetInt32(0), reader.GetInt32(1) != 0));
            var active = servers.Where(server => server.Joinable).Select(server => server.Id).ToArray();
            if (active.Length > 1)
                throw new InvalidOperationException("More than one server is joinable; resolve the active servers before changing ServerId.");

            int? oldId = active.Length == 1 ? active[0] : servers.Count == 0 ? 290 : null;
            if (oldId == null)
                EnsureNoOtherServerData(connection, transaction, serverId);

            var known = new (int Id, int Type)[]
            {
                (290, 1), (291, 1), (292, 1), (293, 1), (294, 1), (295, 0),
                (350, 3), (351, 3), (352, 3),
                (353, 2), (354, 2), (355, 2),
                (99, 4), (50, 5)
            };
            foreach (var (id, type) in known.Append((serverId, 1)))
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = transaction;
                cmd.CommandText =
                    "INSERT OR IGNORE INTO Servers (Id, Name, Type, Status, Joinable, IsDefault) " +
                    "VALUES ($id, $name, $type, $status, 0, 0);";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$name", ServerNames.Name(id, language));
                cmd.Parameters.AddWithValue("$type", type);
                cmd.Parameters.AddWithValue("$status", ServerStatusNoJoin);
                cmd.ExecuteNonQuery();
            }

            if (oldId.HasValue && oldId.Value != serverId)
                MigrateServer(connection, transaction, oldId.Value, serverId);

            using var activate = connection.CreateCommand();
            activate.Transaction = transaction;
            activate.CommandText = """
                UPDATE Servers SET Joinable=0, IsDefault=0, Status=$closed
                    WHERE Id<>$id AND (Joinable<>0 OR IsDefault<>0);
                UPDATE Servers SET Joinable=1, IsDefault=1, Status=$open, Name=$name, Type=$type WHERE Id=$id;
                """;
            activate.Parameters.AddWithValue("$type", epic ? 5 : 1);
            // The open server is a classic one (category 1), or Epic (5) by its settings, whatever its ID: 295 is mono-account in the
            // capture, and a mono-account server limits how many accounts play at once.
            activate.Parameters.AddWithValue("$id", serverId);
            activate.Parameters.AddWithValue("$closed", ServerStatusNoJoin);
            activate.Parameters.AddWithValue("$open", ServerStatusOnline);
            activate.Parameters.AddWithValue("$name", ServerNames.Name(serverId, language));
            activate.ExecuteNonQuery();
            transaction.Commit();
            if (oldId.HasValue && oldId.Value != serverId)
                Console.WriteLine($"[SQLite] Migrated server {oldId.Value} to {serverId}.");
        }

        private static readonly HashSet<string> MigratedServerTables = new(StringComparer.OrdinalIgnoreCase)
        {
            "Characters", "DeletedCharacterArchives", "BakKamaBuffers", "BakBids", "BakSales", "BakBuyReceipts",
            // An account's on that server: its jobs and its bank.
            "AccountJobs", "BankAccounts", "BankItems"
        };

        private static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

        private static List<(string Table, string Column)> ServerIdColumns(SqliteConnection connection, SqliteTransaction transaction)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                SELECT m.name, p.name FROM sqlite_master m, pragma_table_info(m.name) p
                WHERE m.type='table' AND m.name NOT LIKE 'sqlite_%'
                  AND (lower(p.name)='serverid' OR lower(p.name)='server_id');
                """;
            using var reader = command.ExecuteReader();
            var columns = new List<(string, string)>();
            while (reader.Read()) columns.Add((reader.GetString(0), reader.GetString(1)));
            return columns;
        }

        private static void EnsureNoOtherServerData(SqliteConnection connection, SqliteTransaction transaction, int serverId)
        {
            foreach (var (table, column) in ServerIdColumns(connection, transaction))
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = $"SELECT EXISTS(SELECT 1 FROM {QuoteIdentifier(table)} WHERE {QuoteIdentifier(column)}<>$id);";
                command.Parameters.AddWithValue("$id", serverId);
                if (Convert.ToInt64(command.ExecuteScalar()) != 0)
                    throw new InvalidOperationException($"No server is joinable but {table}.{column} contains data for another server; choose the old active server before migrating.");
            }
        }

        internal static void MigrateServer(SqliteConnection connection, SqliteTransaction transaction, int oldId, int newId)
        {
            var columns = ServerIdColumns(connection, transaction);
            foreach (var (table, column) in columns)
            {
                using var check = connection.CreateCommand();
                check.Transaction = transaction;
                check.CommandText = $"SELECT EXISTS(SELECT 1 FROM {QuoteIdentifier(table)} WHERE {QuoteIdentifier(column)}=$new);";
                check.Parameters.AddWithValue("$new", newId);
                if (Convert.ToInt64(check.ExecuteScalar()) != 0)
                    throw new InvalidOperationException($"Cannot migrate server {oldId} to {newId}: {table}.{column} already contains destination data.");
                if (MigratedServerTables.Contains(table) && column.Equals("ServerId", StringComparison.OrdinalIgnoreCase)) continue;
                check.CommandText = $"SELECT EXISTS(SELECT 1 FROM {QuoteIdentifier(table)} WHERE {QuoteIdentifier(column)}=$old);";
                check.Parameters.AddWithValue("$old", oldId);
                if (Convert.ToInt64(check.ExecuteScalar()) != 0)
                    throw new InvalidOperationException($"Cannot migrate server {oldId}: unsupported data in {table}.{column}.");
            }

            CharacterArchives.MigrateServer(connection, transaction, oldId, newId);
            BakExchangeStore.MigrateServerReceipts(connection, transaction, oldId, newId);
            foreach (var (table, column) in columns.Where(c => MigratedServerTables.Contains(c.Table)
                         && c.Column.Equals("ServerId", StringComparison.OrdinalIgnoreCase)))
            {
                using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = $"UPDATE {QuoteIdentifier(table)} SET {QuoteIdentifier(column)}=$new WHERE {QuoteIdentifier(column)}=$old;";
                update.Parameters.AddWithValue("$old", oldId);
                update.Parameters.AddWithValue("$new", newId);
                update.ExecuteNonQuery();
            }
        }

        /// <summary>Name of the configured server in the server interface's language.</summary>
        public static string DefaultServerName => ServerNames.Name(DefaultServerId, ServerNames.ServerLanguage);

        public static List<DbServer> GetServers()
        {
            var list = new List<DbServer>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT Id, Name, Type, Status, Joinable, IsDefault FROM Servers ORDER BY IsDefault DESC, Id;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    list.Add(new DbServer
                    {
                        Id = reader.GetInt32(0),
                        Name = reader.GetString(1),
                        Type = reader.GetInt32(2),
                        Status = reader.GetInt32(3),
                        Joinable = reader.GetInt32(4) != 0,
                        IsDefault = reader.GetInt32(5) != 0
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error reading the server list: {ex.Message}");
            }

            // With no table (an old database) we at least offer the open server, which is where
            // the migration left every character.
            if (list.Count == 0)
            {
                list.Add(new DbServer
                {
                    Id = DefaultServerId,
                    Name = DefaultServerName,
                    Type = 1,
                    Status = ServerStatusOnline,
                    Joinable = true,
                    IsDefault = true
                });
            }
            if (Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion.StartsWith("3.6.", StringComparison.Ordinal))
                OfferLinkedClassic(list, ServerSettings.Current.LinkedClassicServerId);
            return list;
        }

        /// <summary>
        /// The servers an account is told of: those that can be joined and those that hold a character of
        /// its own. The rest are rows of the official list with nothing behind them, and the client may open
        /// on one of those, offline and with a dead play button. All of them if none can be joined.
        /// </summary>
        internal static List<DbServer> ServersShownTo(IReadOnlyList<DbServer> servers, IReadOnlyList<DbCharacter> characters)
            => servers.Any(s => s.Joinable)
                ? servers.Where(s => s.Joinable || characters.Any(c => c.ServerId == s.Id)).ToList()
                : servers.ToList();

        // Do not persist a second Joinable flag. SeedServers uses the single
        // persisted default as its migration source on subsequent boots.
        internal static void OfferLinkedClassic(List<DbServer> servers, int linked)
        {
            if (linked is < 290 or > 294 || !servers.Any(s => s.IsDefault && s.Joinable)) return;
            var extra = servers.FirstOrDefault(s => s.Id == linked && !s.IsDefault && s.Type == 1);
            if (extra == null) return;
            extra.Joinable = true;
            extra.Status = ServerStatusOnline;
        }

        /// <summary>Checks that a server exists and accepts connections.</summary>
        public static bool IsServerJoinable(int serverId)
        {
            foreach (var server in GetServers())
            {
                if (server.Id == serverId) return server.Joinable;
            }
            return false;
        }

        // --- Character Operations ---

        /// <summary>
        /// The characters on an account. If a server is given, only the ones on that server.
        ///
        /// There is no fallback of any kind: if the account has no characters, the list comes
        /// back empty. The fallback that used to be here returned another account's characters
        /// whenever the query found nothing, which with several accounts meant showing one
        /// player the characters of another.
        /// </summary>
        public static List<DbCharacter> GetCharactersByAccountId(long accountId, int serverId = 0)
        {
            if (accountId <= 0) return new List<DbCharacter>();

            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            return GetCharactersByAccountId(connection, accountId, serverId);
        }

        /// <summary>
        /// The rows of the 2.x characters stay in Characters since they went to a database of their own
        /// (<see cref="Dofus2.Dofus2WorldMove"/>), and say what they were then: nobody is told of them.
        /// </summary>
        internal static readonly string NotOf2x = $"ServerId IS NOT {Dofus2.Dofus2Settings.CharacterServerId}";

        internal static List<DbCharacter> GetCharactersByAccountId(SqliteConnection connection, long accountId, int serverId = 0)
        {
            var list = new List<DbCharacter>();
            if (accountId <= 0) return list;
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT Id, Name, Breed, Sex, Level, " +
                "COALESCE(ServerId, $defaultServer), COALESCE(LastConnection, ''), " +
                "COALESCE(HeadId, 0), Color1, Color2, Color3, Color4, Color5, Color6 " +
                "FROM Characters WHERE AccountId = $accId" +
                (serverId > 0 ? " AND COALESCE(ServerId, $defaultServer) = $serverId" : " AND " + NotOf2x) +
                " ORDER BY Id;";
            command.Parameters.AddWithValue("$accId", accountId);
            command.Parameters.AddWithValue("$defaultServer", DefaultServerId);
            if (serverId > 0) command.Parameters.AddWithValue("$serverId", serverId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new DbCharacter
                {
                    Id = reader.GetInt64(0),
                    AccountId = accountId,
                    Name = reader.GetString(1),
                    Breed = reader.GetInt32(2),
                    Sex = reader.GetInt32(3),
                    Level = reader.GetInt32(4),
                    ServerId = reader.GetInt32(5),
                    LastConnection = reader.GetString(6),
                    HeadId = reader.GetInt32(7),
                    Colors = CharacterColorStorage.Read(reader, 8)
                });
            }

            return list;
        }

        /// <summary>One character by id, or null when there is no such character.</summary>
        public static DbCharacter? GetCharacterById(long characterId)
        {
            if (characterId <= 0) return null;

            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            return GetCharacterById(connection, characterId);
        }

        internal static DbCharacter? GetCharacterById(SqliteConnection connection, long characterId)
        {
            if (characterId <= 0) return null;
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT Id, AccountId, Name, Breed, Sex, Level, " +
                "COALESCE(ServerId, $defaultServer), COALESCE(LastConnection, ''), " +
                "COALESCE(HeadId, 0), Color1, Color2, Color3, Color4, Color5, Color6 " +
                "FROM Characters WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$defaultServer", DefaultServerId);

            using var reader = command.ExecuteReader();
            if (!reader.Read()) return null;

            return new DbCharacter
            {
                Id = reader.GetInt64(0),
                AccountId = reader.GetInt64(1),
                Name = reader.GetString(2),
                Breed = reader.GetInt32(3),
                Sex = reader.GetInt32(4),
                Level = reader.GetInt32(5),
                ServerId = reader.GetInt32(6),
                LastConnection = reader.GetString(7),
                HeadId = reader.GetInt32(8),
                Colors = CharacterColorStorage.Read(reader, 9)
            };
        }

        /// <summary>
        /// The six scroll columns, and the one-off that takes the scrolls back out of the base.
        /// </summary>
        /// <remarks>
        /// The columns default to 100 -- every character on this server is born scrolled, and 100
        /// is what the captures show on every real one -- so a row that existed before them is
        /// scrolled the moment they appear. What has to be undone by hand is what creation did
        /// before: it wrote 101 into all six base characteristics to stand in for the scrolls,
        /// and the base is where spent points live. A row with exactly 101 in all six is one of
        /// those and nothing else -- no spread of points a player chose lands on 101 six times --
        /// so it goes back to zero, and its points to spend go back to being its whole capital.
        /// The columns already being there means the second half has already run: it is keyed
        /// on the ALTER succeeding, so it runs once.
        /// </remarks>
        internal static void MoveScrollsOutOfTheBase(SqliteConnection connection)
        {
            string[] columns =
            {
                "ScrolledVitality", "ScrolledWisdom", "ScrolledStrength",
                "ScrolledIntelligence", "ScrolledChance", "ScrolledAgility",
            };

            bool added = false;
            foreach (string column in columns)
            {
                try
                {
                    var add = connection.CreateCommand();
                    add.CommandText = $"ALTER TABLE Characters ADD COLUMN {column} INTEGER NOT NULL DEFAULT " +
                                      $"{Handlers.CharacterCreationHandler.ScrolledStat};";
                    add.ExecuteNonQuery();
                    added = true;
                }
                catch (SqliteException)
                {
                    // Already there.
                }
            }

            if (!added) return;
            Console.WriteLine("[SQLite] Migration: Added the six Scrolled columns to Characters.");

            try
            {
                var fix = connection.CreateCommand();
                fix.CommandText = @"
                    UPDATE Characters
                    SET Vitality = 0, Wisdom = 0, Strength = 0, Intelligence = 0, Chance = 0, Agility = 0,
                        RemainingPoints = 5 * (MIN(Level, 200) - 1)
                    WHERE Vitality = 101 AND Wisdom = 101 AND Strength = 101
                      AND Intelligence = 101 AND Chance = 101 AND Agility = 101;";
                int moved = fix.ExecuteNonQuery();
                if (moved > 0)
                {
                    Console.WriteLine($"[SQLite] Migration: {moved} character(s) had the scrolls inside " +
                                      "the base; moved out, with their capital back to spend.");
                }
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[SQLite] Could not move the scrolls out of the base: {ex.Message}");
            }
        }

        /// <summary>
        /// Gives a head to the characters that have none. They predate the column, so the one
        /// their player picked is not recorded anywhere: each gets the first head the creation
        /// screen offers for its breed and sex, which is what the real client defaults to.
        /// </summary>
        private static void FillMissingHeads(SqliteConnection connection)
        {
            try
            {
                var pending = new List<(long Id, int Breed, int Sex)>();

                var query = connection.CreateCommand();
                query.CommandText =
                    "SELECT Id, Breed, Sex FROM Characters WHERE HeadId IS NULL OR HeadId = 0;";
                using (var reader = query.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        pending.Add((reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2)));
                    }
                }

                int assigned = 0;
                foreach (var (id, breed, sex) in pending)
                {
                    int headId = Managers.HeadTable.DefaultHeadId(breed, sex);
                    if (headId <= 0) continue;

                    var update = connection.CreateCommand();
                    update.CommandText = "UPDATE Characters SET HeadId = $head WHERE Id = $id;";
                    update.Parameters.AddWithValue("$head", headId);
                    update.Parameters.AddWithValue("$id", id);
                    update.ExecuteNonQuery();
                    assigned++;
                }

                if (assigned > 0)
                {
                    Console.WriteLine($"[SQLite] Migration: assigned a head to {assigned} character(s).");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not assign the missing heads: {ex.Message}");
            }
        }

        /// <summary>When and from where he connected the PREVIOUS time. Null the first time.</summary>
        public sealed class LastVisit
        {
            public DateTimeOffset When { get; init; }
            public string Ip { get; init; } = "";
        }

        /// <summary>
        /// Last time's, READ BEFORE overwriting it.
        ///
        /// The order matters: if it is updated first, what the player is shown is the connection of right
        /// now, which tells him nothing. That is why this goes before the Touch.
        /// </summary>
        public static LastVisit? ReadLastVisit(long characterId)
        {
            try
            {
                EnsureLastIpColumn();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT LastConnection, LastIp FROM Characters WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                using var reader = command.ExecuteReader();
                if (!reader.Read()) return null;

                string cuando = reader.IsDBNull(0) ? "" : reader.GetString(0);
                string ip = reader.IsDBNull(1) ? "" : reader.GetString(1);
                if (string.IsNullOrWhiteSpace(cuando)) return null;
                if (!DateTimeOffset.TryParse(cuando, out var fecha)) return null;

                return new LastVisit { When = fecha, Ip = ip };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the last connection: {ex.Message}");
                return null;
            }
        }

        /// <summary>The column is new, so it adds itself in databases that come from before.</summary>
        private static void EnsureLastIpColumn()
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var check = connection.CreateCommand();
                check.CommandText = "PRAGMA table_info(Characters);";
                using var reader = check.ExecuteReader();
                while (reader.Read())
                {
                    if (string.Equals(reader.GetString(1), "LastIp", StringComparison.OrdinalIgnoreCase))
                        return;
                }
                reader.Close();

                using var add = connection.CreateCommand();
                add.CommandText = "ALTER TABLE Characters ADD COLUMN LastIp TEXT;";
                add.ExecuteNonQuery();
                Console.WriteLine("[SQLite] LastIp column added to Characters.");
            }
            catch (Exception) { }
        }

        /// <summary>Records when a character last entered the world.</summary>
        public static void TouchLastConnection(long characterId, string ip = "")
        {
            try
            {
                EnsureLastIpColumn();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText =
                    "UPDATE Characters SET LastConnection = $now, LastIp = $ip WHERE Id = $id;";
                command.Parameters.AddWithValue("$now",
                    DateTimeOffset.Now.ToString(Network.Connection.ConnectionAccountProjection.DateFormat));
                command.Parameters.AddWithValue("$ip", ip ?? "");
                command.Parameters.AddWithValue("$id", characterId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not update the last connection: {ex.Message}");
            }
        }

        /// <summary>Notes that this character has used that interactive. Repeating does no harm.</summary>
        public static void RememberElement(long characterId, int elementId)
        {
            if (characterId <= 0 || elementId == 0) return;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText =
                    "INSERT OR IGNORE INTO CharacterElements (CharacterId, ElementId) " +
                    "VALUES ($c, $e);";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$e", elementId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not note down element {elementId}: {ex.Message}");
            }
        }

        /// <summary>The marks between two ids this character had, wiped: a quest's, when it is forgotten.</summary>
        public static void ForgetElements(long characterId, int from, int to)
        {
            if (characterId <= 0) return;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText =
                    "DELETE FROM CharacterElements WHERE CharacterId = $c AND ElementId BETWEEN $from AND $to;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$from", from);
                command.Parameters.AddWithValue("$to", to);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not wipe elements {from} to {to}: {ex.Message}");
            }
        }

        /// <summary>The interactives this character has already used.</summary>
        public static HashSet<int> LoadElementsUsed(long characterId)
        {
            var usados = new HashSet<int>();
            if (characterId <= 0) return usados;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT ElementId FROM CharacterElements WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) usados.Add(reader.GetInt32(0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the used elements: {ex.Message}");
            }
            return usados;
        }

        /// <summary>
        /// Every table a character owns a row in. Deleting one has to empty all of them.
        /// </summary>
        /// <remarks>
        /// Read off the schema rather than remembered, and kept as a list so that adding a table
        /// without adding it here is a visible omission instead of a silent orphan. Rows left
        /// behind would be handed to whoever inherits the id.
        /// </remarks>
        private static readonly string[] CharacterOwnedTables =
        {
            "CharacterItems", "CharacterSpellChoices", "CharacterSpellBar",
            "HavenBag", "HavenBagFurniture", "HavenBagChest",
            "CharacterWardrobe", "CharacterAppearance", "CharacterOutfits", "CharacterCrafterSettings",
            "CharacterDreams",
            "CharacterChallenges", "CharacterQuests", "CharacterAchievements",
            "CharacterKeyring", "CharacterDungeonProgress", "CharacterElements",
            "CharacterEnergy", "CharacterEpicDeaths", "CharacterExperienceLimit",
            "CharacterSavedPositions", "CharacterZaapDiscoveries", "CharacterPresets", "CharacterItemShortcuts", "CharacterPendingChanges",
            "CharacterColorSlots", "CharacterColorPalettes", "CharacterInventoryBoxes", "CharacterInventoryBoxItems",
        };

        /// <summary>The ids of deleted characters, so that none is ever handed out again.</summary>
        private const string RetiredIdsTable = "RetiredCharacterIds";

        /// <summary>The tables of the schema with a CharacterId column, whoever they belong to.</summary>
        private static List<string> TablesKeyedByCharacter(SqliteConnection connection, SqliteTransaction? transaction = null)
        {
            var tables = new List<string>();
            var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT m.name FROM sqlite_master m JOIN pragma_table_info(m.name) p " +
                                  "WHERE m.type = 'table' AND p.name = 'CharacterId' ORDER BY m.name;";
            using var reader = command.ExecuteReader();
            while (reader.Read()) tables.Add(reader.GetString(0));
            return tables;
        }

        /// <summary>
        /// What a deletion empties: the list above, and every table the schema has now that is the
        /// character's own -- named after characters or the haven bag, and the jail. The list
        /// alone had fallen behind: the alignment, the emotes, the alterations, the mounts, the
        /// learned spells and a dozen more stayed behind. Guilds, alliances and ladders are shared
        /// with others and keep their rows.
        /// </summary>
        private static List<string> OwnedTables(SqliteConnection connection, SqliteTransaction transaction)
        {
            var owned = new List<string>(CharacterOwnedTables);
            foreach (string table in TablesKeyedByCharacter(connection, transaction))
            {
                bool his = table.StartsWith("Character", StringComparison.Ordinal)
                           || table.StartsWith("HavenBag", StringComparison.Ordinal) || table == "Jail";
                if (his && !owned.Contains(table)) owned.Add(table);
            }
            return owned;
        }

        /// <summary>
        /// The id for a new character: past every id ever handed out, not only past those still
        /// in Characters.
        /// </summary>
        /// <remarks>
        /// It used to be the largest in Characters plus one: deleting the newest character and
        /// making another gave the newcomer the same id, and with it whatever the deletion left
        /// -- his predecessor's alignment above all, so he came out of the creation sworn to Bonta
        /// with his wings out, and the wings took the ornament's place. Deleted ids are kept now
        /// (<see cref="RetiredIdsTable"/>), and the rows an older deletion left in any table keep
        /// theirs taken too.
        /// </remarks>
        private static long NextCharacterId(SqliteConnection connection)
        {
            var queries = new List<string> { "SELECT MAX(Id) FROM Characters" };
            foreach (string table in TablesKeyedByCharacter(connection))
                queries.Add($"SELECT MAX(CharacterId) FROM \"{table}\"");
            queries.Add($"SELECT MAX(Id) FROM {RetiredIdsTable}");

            long highest = 1000000;
            foreach (string query in queries)
            {
                var command = connection.CreateCommand();
                command.CommandText = query;
                try
                {
                    if (command.ExecuteScalar() is long value && value > highest) highest = value;
                }
                catch (SqliteException)
                {
                    // The retired ids' table before the first deletion: nothing retired yet.
                }
            }
            return highest + 1;
        }

        /// <summary>
        /// Deletes a character and everything hanging off it. Returns its name, or "" if nothing
        /// was deleted.
        /// </summary>
        /// <remarks>
        /// The account is a parameter and not a courtesy: the id arrives over the wire and the only
        /// thing standing between it and someone else's character is this check. It runs inside the
        /// transaction, against the same connection, so it cannot be answered by a row that is
        /// about to change.
        ///
        /// All or nothing. A half-deleted character -- gone from Characters, still owning items --
        /// is worse than one that is still there, and a transaction is what keeps the thirteen
        /// tables and the character itself on the same side of the outcome.
        /// </remarks>
        public static string DeleteCharacter(long characterId, long accountId, bool archiveForRestoration = false)
        {
            if (characterId <= 0 || accountId <= 0) return "";

            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();

                var owner = connection.CreateCommand();
                owner.Transaction = transaction;
                owner.CommandText = "SELECT Name FROM Characters WHERE Id = $id AND AccountId = $accId;";
                owner.Parameters.AddWithValue("$id", characterId);
                owner.Parameters.AddWithValue("$accId", accountId);
                string name = owner.ExecuteScalar() as string ?? "";

                if (name.Length == 0)
                {
                    Console.WriteLine($"[DatabaseManager] Character {characterId} is not on account " +
                                      $"{accountId}; nothing deleted.");
                    return "";
                }

                var owned = OwnedTables(connection, transaction);
                if (archiveForRestoration)
                    CharacterArchives.Capture(connection, transaction, characterId, accountId, owned, DateTimeOffset.UtcNow);
                foreach (string table in owned)
                {
                    var cleanup = connection.CreateCommand();
                    cleanup.Transaction = transaction;
                    // The table names come from the list above and the schema, never from the wire.
                    cleanup.CommandText = $"DELETE FROM \"{table}\" WHERE CharacterId = $id;";
                    cleanup.Parameters.AddWithValue("$id", characterId);
                    try
                    {
                        cleanup.ExecuteNonQuery();
                    }
                    catch (SqliteException ex)
                    {
                        // A table an older database does not have yet. Nothing to empty in it, and
                        // it must not take the deletion down with it.
                        Console.WriteLine($"[DatabaseManager] Skipping {table}: {ex.Message}");
                    }
                }

                var remove = connection.CreateCommand();
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM Characters WHERE Id = $id AND AccountId = $accId;";
                remove.Parameters.AddWithValue("$id", characterId);
                remove.Parameters.AddWithValue("$accId", accountId);
                int gone = remove.ExecuteNonQuery();

                if (gone == 0)
                {
                    transaction.Rollback();
                    return "";
                }

                // His id is retired: no character made later gets it (NextCharacterId).
                var retire = connection.CreateCommand();
                retire.Transaction = transaction;
                retire.CommandText = $"CREATE TABLE IF NOT EXISTS {RetiredIdsTable} (Id INTEGER PRIMARY KEY); " +
                                     $"INSERT OR IGNORE INTO {RetiredIdsTable} (Id) VALUES ($id);";
                retire.Parameters.AddWithValue("$id", characterId);
                retire.ExecuteNonQuery();

                transaction.Commit();
                Console.WriteLine($"[DatabaseManager] Deleted character {name} ({characterId}) " +
                                  $"and its rows in {owned.Count} tables.");
                return name;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error deleting character {characterId}: {ex.Message}");
                return "";
            }
        }

        /// <summary>The memberships a deletion leaves alone, which it takes out through their own handlers.</summary>
        private static readonly HashSet<string> MembershipTables = new() { "AllianceMembers", "GuildMembers" };

        /// <summary>
        /// The characters a membership table still names that Characters has not got: deleted
        /// while the deletion kept those rows. Empty for a table that is not one, or not there.
        /// </summary>
        public static List<long> GoneCharactersIn(string table)
        {
            var gone = new List<long>();
            if (!MembershipTables.Contains(table)) return gone;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                // A fresh world may not yet have initialized its alliance tables.
                command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
                command.Parameters.AddWithValue("$name", table);
                if (command.ExecuteScalar() == null) return gone;
                command.Parameters.Clear();
                // The table's name is one of the two above, never anything from outside.
                command.CommandText = $"SELECT m.CharacterId FROM \"{table}\" m " +
                                      "WHERE NOT EXISTS (SELECT 1 FROM Characters c WHERE c.Id = m.CharacterId);";
                using var reader = command.ExecuteReader();
                while (reader.Read()) gone.Add(reader.GetInt64(0));
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not look for the gone members of {table}: {ex.Message}");
            }
            return gone;
        }

        /// <summary>Checks that a character really does belong to the account asking for it.</summary>
        public static bool CharacterBelongsToAccount(long characterId, long accountId)
        {
            if (characterId <= 0 || accountId <= 0) return false;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM Characters WHERE Id = $id AND AccountId = $accId;";
                command.Parameters.AddWithValue("$id", characterId);
                command.Parameters.AddWithValue("$accId", accountId);
                return Convert.ToInt64(command.ExecuteScalar() ?? 0L) > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error checking character ownership: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// The account a character belongs to (Characters.AccountId), or zero when there is no such
        /// character. What a marketplace pays a seller's bank through, connected or not.
        /// </summary>
        public static long AccountIdOfCharacter(long characterId)
        {
            if (characterId <= 0) return 0;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT AccountId FROM Characters WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteScalar() is long accountId ? accountId : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the account of {characterId}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The account and the server of a character, or zeros when there is no such character.</summary>
        internal static (long AccountId, int ServerId) AccountAndServerOf(long characterId)
        {
            if (characterId <= 0) return default;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT AccountId, IFNULL(ServerId, 0) FROM Characters WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", characterId);
                using var reader = command.ExecuteReader();
                return reader.Read() ? (reader.GetInt64(0), reader.GetInt32(1)) : default;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the account and server of {characterId}: {ex.Message}");
                return default;
            }
        }

        /// <summary>
        /// The server an account has the most characters on, as an SQL expression over its id; $server, the
        /// default one, breaks a tie and stands for an account without characters.
        /// </summary>
        internal static string MainServerSql(string accountId)
            => $"IFNULL((SELECT owned.ServerId FROM Characters owned WHERE owned.AccountId = {accountId} AND owned.ServerId > 0 " +
               "GROUP BY owned.ServerId ORDER BY COUNT(*) DESC, owned.ServerId = $server DESC, owned.ServerId LIMIT 1), $server)";

        internal static int MainServerOf(long accountId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = $"SELECT {MainServerSql("$account")};";
                command.Parameters.AddWithValue("$account", accountId);
                command.Parameters.AddWithValue("$server", DefaultServerId);
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the server of account {accountId}: {ex.Message}");
                return DefaultServerId;
            }
        }

        /// <summary>A character's head, the face the appearance window picked.</summary>
        public static bool SetCharacterHead(long characterId, int headId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "UPDATE Characters SET HeadId = $h WHERE Id = $id;";
                command.Parameters.AddWithValue("$h", headId);
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not change the head of {characterId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>A character's sex, changed by its potion.</summary>
        public static bool SetCharacterSex(long characterId, int sex)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "UPDATE Characters SET Sex = $s WHERE Id = $id;";
                command.Parameters.AddWithValue("$s", sex);
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not change the sex of {characterId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>A character's new name; false when it is somebody else's, names being unique.</summary>
        public static bool RenameCharacter(long characterId, string name)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString).WithNames();
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "UPDATE Characters SET Name = $name WHERE Id = $id AND NOT EXISTS " +
                                      $"(SELECT 1 FROM Characters WHERE {NameFunctions.Alike} AND Id <> $id);";
                command.Parameters.AddWithValue("$name", name);
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not rename {characterId}: {ex.Message}");
                return false;
            }
        }

        /// <summary>The character so named, connected or not; zero if nobody bears it.</summary>
        public static long CharacterIdOfName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString).WithNames();
                connection.Open();
                var command = connection.CreateCommand();
                // Where two were called the same before, whoever is called exactly so.
                command.CommandText = $"SELECT Id FROM Characters WHERE {NameFunctions.Same} ORDER BY Name <> $name LIMIT 1;";
                command.Parameters.AddWithValue("$name", name.Trim());
                return command.ExecuteScalar() is long id ? id : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not look up the character «{name}»: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The account of the character so named, connected or not; zero if nobody bears it.</summary>
        public static long AccountIdOfCharacterName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return 0;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString).WithNames();
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = $"SELECT AccountId FROM Characters WHERE {NameFunctions.Same} ORDER BY Name <> $name LIMIT 1;";
                command.Parameters.AddWithValue("$name", name.Trim());
                return command.ExecuteScalar() is long accountId ? accountId : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not look up the character «{name}»: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// The account that goes by that nickname, ignoring case; zero if none does. Only the id and the
        /// nickname are read: what the friends window searches with is what other players see.
        /// </summary>
        public static long AccountIdOfNickname(string nickname)
        {
            if (string.IsNullOrWhiteSpace(nickname)) return 0;
            try
            {
                using var connection = new SqliteConnection(AuthConnectionString).WithNames();
                connection.Open();
                string sought = nickname.Trim();
                long renamed = AccountPublicIdentity.Resolve(sought);
                if (renamed > 0) return renamed;
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id,Nickname FROM Accounts WHERE name_fold(Nickname) = name_fold($n);";
                command.Parameters.AddWithValue("$n", sought);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    long accountId = reader.GetInt64(0);
                    string effective = AccountPublicIdentity.NicknameOf(accountId, reader.GetString(1));
                    if (AccountPublicIdentity.Normalize(effective) == AccountPublicIdentity.Normalize(sought)) return accountId;
                }
                return 0;
            }
            catch (Exception)
            {
                // No auth.db yet (first start, or the CI): nobody to find.
                return 0;
            }
        }

        public static bool LoadCharacter(long characterId)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Name, Level, MapId, CellId, RemainingPoints, Vitality, Wisdom, Strength, Intelligence, Chance, Agility, Breed, Sex, Orientation, Kamas, Experience,
                       ScrolledVitality, ScrolledWisdom, ScrolledStrength, ScrolledIntelligence, ScrolledChance, ScrolledAgility,
                       AccountId, COALESCE(ServerId, $defaultServer)
                FROM Characters
                WHERE Id = $charId;
            ";
            command.Parameters.AddWithValue("$charId", characterId);
            command.Parameters.AddWithValue("$defaultServer", DefaultServerId);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                Jondo.Unity.Server.Network.SessionContext.State.CharacterId = characterId;
                Jondo.Unity.Server.Network.SessionContext.State.CharacterName = reader.GetString(0);
                Jondo.Unity.Server.Network.SessionContext.State.CharacterLevel = reader.GetInt32(1);
                Jondo.Unity.Server.Network.SessionContext.State.AccountLevels = SecondaryCharacters.OthersOf(connection, characterId);
                // Load actual position from the database
                Jondo.Unity.Server.Network.SessionContext.State.MapId = reader.GetInt64(2);
                Jondo.Unity.Server.Network.SessionContext.State.CellId = reader.GetInt32(3);

                // A map the world data does not know is a map the client cannot load either: it
                // gets the jru, finds nothing, and the character never appears anywhere. It should
                // not be possible to be standing on one, but a character that got there once stays
                // there for good, so it is worth catching on the way in.
                if (MapManager.GetMapInfo(Jondo.Unity.Server.Network.SessionContext.State.MapId) == null && MapManager.Maps.Count > 0)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"[SQLite] {Jondo.Unity.Server.Network.SessionContext.State.CharacterName} is on map {Jondo.Unity.Server.Network.SessionContext.State.MapId}, " +
                                      "which is not in the world data. Sending it back to the start.");
                    Console.ResetColor();
                    Jondo.Unity.Server.Network.SessionContext.State.MapId = StartingMap;
                    Jondo.Unity.Server.Network.SessionContext.State.CellId = StartingCell;
                }

                // Nor is an arena a place to come back to: a sheet saved on one before the fight
                // kept the map it was left from (PlaceToSave) stands on a board with no way out.
                // Back to the map the arena is fought from when a capture measured it -- the
                // Kanojedo's --, to his save point otherwise. A fight he goes back into puts him on
                // its arena again (FightHandler.RejoinState).
                if (MapManager.IsArena(Jondo.Unity.Server.Network.SessionContext.State.MapId))
                {
                    var sheet = Jondo.Unity.Server.Network.SessionContext.State;
                    long arena = sheet.MapId;
                    long from = Managers.MeasuredArenas.MapOf(arena);
                    var (map, cell) = from != 0 && MapManager.GetMapInfo(from) != null
                        ? (from, MapManager.GetNearestWalkableCell(from, Handlers.TeleportHandler.MapCentre))
                        : Handlers.FightHandler.SavePointOf(characterId);
                    sheet.MapId = map;
                    sheet.CellId = cell;
                    Console.WriteLine($"[SQLite] {sheet.CharacterName} was saved on arena {arena}; back to map {map}, cell {cell}.");
                }

                // And the cell, for the same reason and for a specific one: until it was fixed, the end
                // of a fight stored the ARENA's cell as if it were the roleplay map's. In the Incarnam
                // workshop that was 189 on a map whose 34 cells go from 244 to 414, that is a cell that
                // does not exist there, and the client drew the character nowhere. The fix keeps it
                // from happening again; this cleans the sheets that already have it stored, which would
                // otherwise enter invisible until taking a step.
                var suyo = Jondo.Unity.Server.Network.SessionContext.State;
                // An older border arrival could select a valid but disconnected cage.
                // Repair only documented saved traps, on the same map, and never interfere
                // with the jail's own prisoner restrictions.
                if (Managers.MeasuredArrivals.TryRecover(suyo.MapId, suyo.CellId,
                        Managers.Jail.IsJailed(characterId), out int recovered)
                    && MapManager.IsCellWalkable(suyo.MapId, recovered))
                {
                    Console.WriteLine($"[SQLite] {suyo.CharacterName} was stranded on {suyo.MapId}/{suyo.CellId}; recovered on {recovered}.");
                    suyo.CellId = recovered;
                }
                if (suyo.CellId > 0 && MapManager.WalkableCells.Count > 0
                    && !MapManager.IsCellWalkable(suyo.MapId, suyo.CellId))
                {
                    int buena = MapManager.GetNearestWalkableCell(suyo.MapId, suyo.CellId);
                    Console.WriteLine($"[SQLite] {suyo.CharacterName} was saved on cell " +
                                      $"{suyo.CellId} of map {suyo.MapId}, which cannot be walked on. " +
                                      $"They are put on {buena}.");
                    suyo.CellId = buena;
                }
                Jondo.Unity.Server.Network.SessionContext.State.Orientation = reader.IsDBNull(13) ? 1 : reader.GetInt32(13);
                Jondo.Unity.Server.Network.SessionContext.State.Kamas = reader.IsDBNull(14) ? 0 : reader.GetInt64(14);

                // If the character predates the column, give it the minimum experience that
                // matches its level so the bar does not show up empty.
                long storedXp = reader.IsDBNull(15) ? 0 : reader.GetInt64(15);
                long levelFloor = ExperienceTable.LevelFloor(Jondo.Unity.Server.Network.SessionContext.State.CharacterLevel);
                Jondo.Unity.Server.Network.SessionContext.State.Experience = Math.Max(storedXp, levelFloor);
                Jondo.Unity.Server.Network.SessionContext.State.CharacterRemainingPoints = reader.GetInt32(4);
                Jondo.Unity.Server.Network.SessionContext.State.StatVitality = reader.GetInt32(5);
                Jondo.Unity.Server.Network.SessionContext.State.StatWisdom = reader.GetInt32(6);
                Jondo.Unity.Server.Network.SessionContext.State.StatStrength = reader.GetInt32(7);
                Jondo.Unity.Server.Network.SessionContext.State.StatIntelligence = reader.GetInt32(8);
                Jondo.Unity.Server.Network.SessionContext.State.StatChance = reader.GetInt32(9);
                Jondo.Unity.Server.Network.SessionContext.State.StatAgility = reader.GetInt32(10);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledVitality = reader.GetInt32(16);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledWisdom = reader.GetInt32(17);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledStrength = reader.GetInt32(18);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledIntelligence = reader.GetInt32(19);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledChance = reader.GetInt32(20);
                Jondo.Unity.Server.Network.SessionContext.State.ScrolledAgility = reader.GetInt32(21);
                Jondo.Unity.Server.Network.SessionContext.State.Breed = reader.GetInt32(11);
                Jondo.Unity.Server.Network.SessionContext.State.Sex = reader.GetInt32(12);

                // Professions are shared per account and server (as in Dofus 3).
                long jobAccountId = reader.GetInt64(22);
                int jobServerId = reader.GetInt32(23);
                var estado = Jondo.Unity.Server.Network.SessionContext.State;
                estado.Jobs.Clear();
                foreach (var par in LoadJobExperience(jobAccountId, jobServerId))
                {
                    estado.Jobs[par.Key] = new Managers.JobExperience.Progress
                    {
                        JobId = par.Key,
                        Experience = par.Value,
                    };
                }

                estado.CrafterSettings.Clear();
                foreach (var setting in LoadCrafterSettings(estado.CharacterId))
                    estado.CrafterSettings[setting.Key] = setting.Value;

                Console.WriteLine($"[SQLite] Successfully loaded character: {Jondo.Unity.Server.Network.SessionContext.State.CharacterName} (Level {Jondo.Unity.Server.Network.SessionContext.State.CharacterLevel}), {estado.Jobs.Count} jobs.");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Where the sheet says a character stands: where he is, or -- while a fight keeps him on
        /// its arena -- the map he left to fight, which the fight noted on entering it
        /// (<see cref="SessionState.RoleplayMapId"/>).
        /// </summary>
        /// <remarks>
        /// An arena is an instance with no way out. Whatever saved the character in the middle of
        /// a fight -- a level, kamas, an achievement, the server closing -- wrote the arena, and if
        /// the fight was not there to end the next login stood him on the Kanojedo's tactical map,
        /// monsters around him and only the haven bag to leave by.
        /// </remarks>
        internal static (long Map, int Cell) PlaceToSave(SessionState state)
        {
            if (state.RoleplayMapId == 0 || state.MapId == state.RoleplayMapId)
                return (state.MapId, state.CellId);
            int cell = state.RoleplayCellId > 0 ? state.RoleplayCellId : Handlers.TeleportHandler.MapCentre;
            return (state.RoleplayMapId, MapManager.GetNearestWalkableCell(state.RoleplayMapId, cell));
        }

        /// <summary>
        /// A character out of the world put at a level: its experience at that level's floor and
        /// the capital the level gives, unspent. A simulated player is born at its level so
        /// (Bots.SimulatedPlayers) and spends the capital itself once in the world, as a player does.
        /// </summary>
        public static void SetLevelOffline(long characterId, int level)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Characters SET Level = $level, Experience = $xp, RemainingPoints = $points " +
                                  "WHERE Id = $id;";
            command.Parameters.AddWithValue("$level", level);
            command.Parameters.AddWithValue("$xp", ExperienceTable.IsLoaded ? ExperienceTable.LevelFloor(level) : 0L);
            command.Parameters.AddWithValue("$points", CharacteristicRules.TotalCapitalForLevel(level));
            command.Parameters.AddWithValue("$id", characterId);
            command.ExecuteNonQuery();
        }

        /// <summary>The map and cell a character out of the world is kept on; (0, -1) if there is no such character.</summary>
        public static (long MapId, int CellId) PlaceOfOffline(long characterId)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT MapId, CellId FROM Characters WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            using var reader = command.ExecuteReader();
            return reader.Read() ? (reader.GetInt64(0), reader.IsDBNull(1) ? -1 : reader.GetInt32(1)) : (0, -1);
        }

        /// <summary>The map a character out of the world is kept on; 0 if there is no such character.</summary>
        public static long MapOfOffline(long characterId)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT MapId FROM Characters WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", characterId);
            return command.ExecuteScalar() is long map ? map : 0;
        }

        /// <summary>
        /// A character out of the world put on a map's cell: a simulated player sworn to a city
        /// comes in on the war ground (Bots.SimulatedPlayer.War), as one that logged out there.
        /// </summary>
        public static void SetPlaceOffline(long characterId, long mapId, int cellId)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Characters SET MapId = $map, CellId = $cell WHERE Id = $id;";
            command.Parameters.AddWithValue("$map", mapId);
            command.Parameters.AddWithValue("$cell", cellId);
            command.Parameters.AddWithValue("$id", characterId);
            command.ExecuteNonQuery();
        }

        public static void SaveCurrentCharacter()
            => SaveCharacter(Jondo.Unity.Server.Network.SessionContext.State);

        internal static void SaveCharacter(SessionState state)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            var (savedMap, savedCell) = PlaceToSave(state);

            var command = connection.CreateCommand();
            command.CommandText = @"
                UPDATE Characters
                SET MapId = $mapId, CellId = $cellId, Orientation = $orientation,
                    RemainingPoints = $pts, Vitality = $vit, Wisdom = $wis,
                    Strength = $str, Intelligence = $int, Chance = $cha, Agility = $agi,
                    ScrolledVitality = $svit, ScrolledWisdom = $swis, ScrolledStrength = $sstr,
                    ScrolledIntelligence = $sint, ScrolledChance = $scha, ScrolledAgility = $sagi,
                    Level = $lvl, Kamas = $kamas, Experience = $xp
                WHERE Id = $charId;
            ";
            command.Parameters.AddWithValue("$charId", state.CharacterId);
            command.Parameters.AddWithValue("$mapId", savedMap);
            command.Parameters.AddWithValue("$cellId", savedCell);
            command.Parameters.AddWithValue("$orientation", state.Orientation);
            command.Parameters.AddWithValue("$pts", state.CharacterRemainingPoints);
            command.Parameters.AddWithValue("$vit", state.StatVitality);
            command.Parameters.AddWithValue("$wis", state.StatWisdom);
            command.Parameters.AddWithValue("$str", state.StatStrength);
            command.Parameters.AddWithValue("$int", state.StatIntelligence);
            command.Parameters.AddWithValue("$cha", state.StatChance);
            command.Parameters.AddWithValue("$agi", state.StatAgility);
            command.Parameters.AddWithValue("$svit", state.ScrolledVitality);
            command.Parameters.AddWithValue("$swis", state.ScrolledWisdom);
            command.Parameters.AddWithValue("$sstr", state.ScrolledStrength);
            command.Parameters.AddWithValue("$sint", state.ScrolledIntelligence);
            command.Parameters.AddWithValue("$scha", state.ScrolledChance);
            command.Parameters.AddWithValue("$sagi", state.ScrolledAgility);
            command.Parameters.AddWithValue("$lvl", state.CharacterLevel);
            command.Parameters.AddWithValue("$kamas", state.Kamas);
            command.Parameters.AddWithValue("$xp", state.Experience);
            command.ExecuteNonQuery();
        }

        public static void SaveCharacterColors(long characterId, CharacterColors colors)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            CharacterColorStorage.Save(connection, characterId, colors);
        }

        // --- Inventory Operations ---

        public static List<PlayerItem> LoadInventory(long characterId)
        {
            var list = new List<PlayerItem>();
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT Uid, Gid, Quantity, Position, Effects FROM CharacterItems WHERE CharacterId = $charId;";
            command.Parameters.AddWithValue("$charId", characterId);

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var item = new PlayerItem
                {
                    Uid = reader.GetInt64(0),
                    ItemId = reader.GetInt32(1),
                    Quantity = reader.GetInt32(2),
                    Position = reader.GetInt32(3)
                };

                // Effects are stored as the client sends them, a list of lists:
                // [[effect, value, die, side], ...]. Here they were read as if they were a dictionary
                // {"138": 80}, which is SOMETHING ELSE: System.Text.Json choked, the catch swallowed
                // the exception and ALL items were left without effects. With that, the equipment sum
                // was zero for everything -- power, damage, strength, critical, AP and MP --, which is
                // why the character fought with 6 AP and 3 MP and hit as if naked, while the client's
                // panel did show the items fine, because it reads them elsewhere
                // (Managers.Equipment.ParseEffects).
                //
                // It is read with that same parser, which is the one that already knew the right shape.
                // The old dictionary shape is still accepted in case something was left stored that way.
                string jsonEffects = reader.IsDBNull(4) ? "" : reader.GetString(4);
                item.RawEffects = jsonEffects;
                if (!string.IsNullOrEmpty(jsonEffects))
                {
                    var parsed = Managers.Equipment.ParseEffects(jsonEffects);
                    if (parsed.Count > 0)
                    {
                        foreach (var effect in parsed)
                        {
                            // An item can repeat an effect; they are added, not overwritten.
                            item.Effects.TryGetValue(effect.Effect, out int already);
                            item.Effects[effect.Effect] = already + (int)effect.Value;
                        }
                    }
                    else
                    {
                        try
                        {
                            var dict = System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, int>>(jsonEffects);
                            if (dict != null)
                            {
                                foreach (var kvp in dict) item.Effects[kvp.Key] = kvp.Value;
                            }
                        }
                        catch (Exception) { }
                    }
                }

                list.Add(item);
            }
            return list;
        }

        /// <summary>
        /// An item's effects ready to store, in the shape everybody expects:
        /// [[effect, value, die, side], ...].
        ///
        /// If the item came from the database they are returned as they arrived, without rebuilding them, so
        /// as not to lose the dice along the way. The list is only built when the item is new.
        /// </summary>
        private static string EffectsForStorage(PlayerItem item)
        {
            if (!string.IsNullOrEmpty(item.RawEffects)) return item.RawEffects;

            var lista = new List<int[]>();
            foreach (var kvp in item.Effects) lista.Add(new[] { kvp.Key, kvp.Value, 0, 0 });
            return System.Text.Json.JsonSerializer.Serialize(lista);
        }

        public static void SaveInventoryItem(long characterId, PlayerItem item)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            string jsonEffects = EffectsForStorage(item);

            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects)
                VALUES ($charId, $uid, $gid, $qty, $pos, $effects)
                ON CONFLICT(Uid) DO UPDATE SET
                    Gid = $gid,
                    Quantity = $qty,
                    Position = $pos,
                    Effects = $effects
                WHERE CharacterItems.CharacterId = $charId;
            ";
            // The WHERE at the end is what keeps this from taking down ANOTHER character's row.
            // With the uid allocator fixed it should never collide, but if it ever collides again,
            // nothing happening is much better than turning somebody's Dofus into a piwi feather
            // without a peep.
            command.Parameters.AddWithValue("$charId", characterId);
            command.Parameters.AddWithValue("$uid", item.Uid);
            command.Parameters.AddWithValue("$gid", item.ItemId);
            command.Parameters.AddWithValue("$qty", item.Quantity);
            command.Parameters.AddWithValue("$pos", item.Position);
            command.Parameters.AddWithValue("$effects", jsonEffects);
            command.ExecuteNonQuery();
        }

        /// <summary>Is there already somebody with that name, or with one that passes for it? Names are unique across the whole server.</summary>
        public static bool CharacterNameTaken(string name)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString).WithNames();
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = $"SELECT COUNT(*) FROM Characters WHERE {NameFunctions.Alike};";
                command.Parameters.AddWithValue("$name", name);
                return command.ExecuteScalar() is long n && n > 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// Creates a character with what comes factory fitted: level 1, the adventurer's set equipped, a
        /// million kamas and the characteristics the scrolls give.
        ///
        /// The identifier is the largest there is plus one. The uids of his items come from a band of their
        /// own per character, so that they do not collide with anybody's.
        /// </summary>
        /// <remarks>
        /// Two creations at once read the same largest id, and the second one's INSERT failed on the
        /// key: «no se ha podido crear». One at a time, then, and again with the next id when the one
        /// read was taken meanwhile by something else that writes characters.
        /// </remarks>
        public static long CreateCharacter(long accountId, int serverId, string name, int breed,
                                           int sex, int headId, IReadOnlyList<long> colors,
                                           long mapId, int level, long kamas, int stat,
                                           IReadOnlyList<(int Gid, int Slot)> starterSet,
                                           int cellId = -1)
        {
            lock (CharacterIdGate)
            {
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    long id = InsertCharacter(accountId, serverId, name, breed, sex, headId, colors,
                                              mapId, level, kamas, stat, starterSet, cellId, out bool idTaken);
                    if (id != 0 || !idTaken) return id;
                }
                return 0;
            }
        }

        private static readonly object CharacterIdGate = new();

        private static long InsertCharacter(long accountId, int serverId, string name, int breed,
                                            int sex, int headId, IReadOnlyList<long> colors,
                                            long mapId, int level, long kamas, int stat,
                                            IReadOnlyList<(int Gid, int Slot)> starterSet, int cellId,
                                            out bool idTaken)
        {
            idTaken = false;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                CharacterSlotEntitlements.EnsureSchema(connection);
                long id = NextCharacterId(connection);

                // The cell: the one asked for, or next to the map's zaap, not on it.
                int cell = cellId >= 0
                    ? cellId
                    : MapManager.GetNearestWalkableCell(mapId, Managers.Interactives.ZaapOf(mapId).Cell);

                // Persist only the six nullable RGB choices; looks are built at send time.
                var palette = CharacterColors.FromRgb(colors);

                // They are reserved before opening the transaction: NextItemUid queries the same
                // database with another connection the first time and SQLite must not find it locked here.
                var starterUids = new List<long>();
                foreach (var _ in starterSet) starterUids.Add(NextItemUid());

                using var transaction = connection.BeginTransaction();
                // Creation and paid restoration enforce the same allowance under the world write transaction.
                using (var count = connection.CreateCommand())
                {
                    count.Transaction = transaction;
                    count.CommandText = "SELECT COUNT(*) FROM Characters WHERE AccountId=$account AND ServerId=$server;";
                    count.Parameters.AddWithValue("$account", accountId);
                    count.Parameters.AddWithValue("$server", serverId);
                    int limit = CharacterSlotEntitlements.LimitFor(connection, transaction, accountId,
                        CharacterSlotEntitlements.BaseSlots);
                    if (Convert.ToInt64(count.ExecuteScalar()) >= limit) return 0;
                }

                // The scrolls go in THEIR columns and the base starts at zero: the base is the points
                // the player spends, and a freshly made character has spent none. What it has to
                // spend is the capital of its level, and its experience the level's floor: nothing
                // at level 1, and for one made at a higher level (the test harness's) what reaching
                // it would have given, so its characteristics window is not left with no points.
                var insertar = connection.CreateCommand();
                insertar.CommandText = @"
                    INSERT INTO Characters
                        (Id, AccountId, Name, Breed, Sex, Level, Experience, MapId, CellId, RemainingPoints,
                         Vitality, Wisdom, Strength, Intelligence, Chance, Agility,
                         ScrolledVitality, ScrolledWisdom, ScrolledStrength,
                         ScrolledIntelligence, ScrolledChance, ScrolledAgility,
                         Orientation, Kamas, LastConnection, Color1, Color2, Color3, Color4, Color5, Color6)
                    VALUES ($id, $acc, $name, $breed, $sex, $level, $xp, $map, $cell, $points,
                            0, 0, 0, 0, 0, 0,
                            $stat, $stat, $stat, $stat, $stat, $stat,
                            1, $kamas, $now, $color1, $color2, $color3, $color4, $color5, $color6);";
                CharacterColorStorage.Bind(insertar, palette);
                insertar.Parameters.AddWithValue("$xp", ExperienceTable.IsLoaded ? ExperienceTable.LevelFloor(level) : 0L);
                insertar.Parameters.AddWithValue("$points", CharacteristicRules.TotalCapitalForLevel(level));
                insertar.Parameters.AddWithValue("$id", id);
                insertar.Parameters.AddWithValue("$acc", accountId);
                insertar.Parameters.AddWithValue("$name", name);
                insertar.Parameters.AddWithValue("$breed", breed);
                insertar.Parameters.AddWithValue("$sex", sex);
                insertar.Parameters.AddWithValue("$level", level);
                insertar.Parameters.AddWithValue("$map", mapId);
                insertar.Parameters.AddWithValue("$cell", cell);
                insertar.Parameters.AddWithValue("$stat", stat);
                insertar.Parameters.AddWithValue("$kamas", kamas);
                // Dated at its creation, as the real server's are: it is the newest, and so the
                // first of the character list.
                insertar.Parameters.AddWithValue("$now",
                    DateTimeOffset.Now.ToString(Network.Connection.ConnectionAccountProjection.DateFormat));
                insertar.ExecuteNonQuery();

                SetServerAndHead(connection, id, serverId, headId);

                int uidIndex = 0;
                foreach (var (gid, slot) in starterSet)
                {
                    var objeto = connection.CreateCommand();
                    objeto.CommandText = "INSERT INTO CharacterItems " +
                                         "(CharacterId, Uid, Gid, Quantity, Position, Effects) " +
                                         "VALUES ($id, $uid, $gid, 1, $pos, $e);";
                    objeto.Parameters.AddWithValue("$id", id);
                    objeto.Parameters.AddWithValue("$uid", starterUids[uidIndex++]);
                    objeto.Parameters.AddWithValue("$gid", gid);
                    objeto.Parameters.AddWithValue("$pos", slot);
                    objeto.Parameters.AddWithValue("$e", EffectsOfTemplate(connection, gid));
                    objeto.ExecuteNonQuery();
                }

                transaction.Commit();
                CharacterStatistics.Add(id, CharacterStatistics.CreatedAt, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                return id;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19 && ex.Message.Contains("Characters.Id"))
            {
                idTaken = true;
                return 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not create the character: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The server and the face, which do have a column of their own.</summary>
        private static void SetServerAndHead(SqliteConnection connection, long characterId,
                                             int serverId, int headId)
        {
            var command = connection.CreateCommand();
            command.CommandText = "UPDATE Characters SET ServerId = $s, HeadId = $h WHERE Id = $id;";
            command.Parameters.AddWithValue("$s", serverId);
            command.Parameters.AddWithValue("$h", headId);
            command.Parameters.AddWithValue("$id", characterId);
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// A template's factory effects, in the shape CharacterItems stores.
        ///
        /// They are not loose: the template carries in its Data a list of `rid` and each one points at an
        /// ItemEffects row with the effect, the value and the pair of dice. Without this, the adventurer's
        /// set would come out without a single characteristic.
        ///
        /// From the adventurer's hat come 118 (strength), 126 (intelligence), 119 (agility) and 123
        /// (chance), all four with die 5, which is "from 1 to 5". It is given the maximum, which is what a
        /// brand-new item should carry.
        /// </summary>
        /// <summary>«Gana x#2 #3» with the item rolled: a box's, a candy's.</summary>
        private const int GainsOneItem = 193;

        /// <summary>
        /// One factory effect as a brand-new item carries it, in the shape CharacterItems stores:
        /// for every item born from its template -- a command, a reward, a purchase from an NPC.
        /// </summary>
        /// <param name="category">The effect's category in the Effects table.</param>
        internal static string FreshEffect(int id, int diceNum, int diceSide, int value, int category)
        {
            // A weapon's damage keeps its range, as a crafted one does (Forgemagic.Roll):
            // it is a range on the wire, and as a lone number the client drew the Arco de
            // vueloceronte's four lines as "0 de daños" three times and "15" once -- and the Hacha
            // Jazo bought from an NPC as "0 de daños de agua", hitting for nothing.
            if (category == WeaponDamageCategory && diceSide > diceNum)
                return $"[{id},0,{diceNum},{diceSide}]";

            // The compound ones the captures show whole keep their three numbers: a job
            // scroll's job is in the third, and a single number lost it (EffectFields.TravelsWhole).
            if (Managers.EffectFields.TravelsWhole(id))
                return $"[{id},{value},{diceNum},{diceSide}]";

            // The brand-new value: the die's top if there is one, and if not, the fixed one.
            int fijo = value != 0 ? value : (diceSide != 0 ? diceSide : diceNum);

            // «Recibido el #1» (805): the moment it is received, in seconds -- what the
            // criterion «DD>7,31582» counts the days from and what travels as its date.
            if (id == Managers.Equipment.ReceivedOn)
                return $"[{id},{DateTimeOffset.UtcNow.ToUnixTimeSeconds()},0,0]";

            // «Gana x#2 #3» rolled (193): the item in the first number and the one it gives in
            // the third, «f6 { f1: the item, f3: 1 }» in the eight captured.
            if (id == GainsOneItem)
                return $"[{id},{fijo},0,1]";

            return $"[{id},{fijo},0,0]";
        }

        /// <summary>The effects an item of this template is born with, as every road that makes one rolls them.</summary>
        internal static string FreshEffectsOf(int gid)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();
            return EffectsOfTemplate(connection, gid);
        }

        private static string EffectsOfTemplate(SqliteConnection connection, int gid)
        {
            // A ride is born at level 1, its sex and serenity drawn, its characteristics those of its
            // level (Managers.Rides): its template carries them at level 200.
            if (Managers.Rides.IsRide(gid)) return Managers.Forgemagic.Serialize(Managers.Rides.Fresh(gid, Random.Shared));

            try
            {
                var leer = connection.CreateCommand();
                leer.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $gid;";
                leer.Parameters.AddWithValue("$gid", gid);
                if (leer.ExecuteScalar() is not string data) return "[]";

                using var doc = System.Text.Json.JsonDocument.Parse(data);
                if (!doc.RootElement.TryGetProperty("possibleEffects", out var posibles)) return "[]";
                if (!posibles.TryGetProperty("Array", out var lista)) return "[]";

                var salida = new List<string>();
                foreach (var entrada in lista.EnumerateArray())
                {
                    if (!entrada.TryGetProperty("rid", out var rid)) continue;

                    var efecto = connection.CreateCommand();
                    efecto.CommandText = "SELECT ie.EffectId, ie.DiceNum, ie.DiceSide, ie.Value, " +
                                         "COALESCE(e.Category, 0) FROM ItemEffects ie " +
                                         "LEFT JOIN Effects e ON e.Id = ie.EffectId WHERE ie.Rid = $rid;";
                    efecto.Parameters.AddWithValue("$rid", rid.GetInt64());

                    using var reader = efecto.ExecuteReader();
                    if (!reader.Read()) continue;

                    int id = reader.GetInt32(0);
                    if (id == 0) continue;
                    salida.Add(FreshEffect(id, reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4)));
                }
                return salida.Count > 0 ? "[" + string.Join(",", salida) + "]" : "[]";
            }
            catch { }
            return "[]";
        }

        /// <summary>
        /// The level needed to wear an item. Zero if it is not known.
        /// </summary>
        /// <remarks>
        /// It comes from the template's <c>level</c> field, which ALL 21,748 carry: it does not have to be
        /// guessed for any. Eleven thousand two hundred and seventy-five ask for level 1 and the cap is 200.
        ///
        /// It returns zero when the template is not there or cannot be read, and whoever calls should treat it
        /// as "no requirement": refusing to equip because the lookup could not be done would leave somebody
        /// without his equipment over a database failure.
        /// </remarks>
        public static int ItemLevelRequirement(int gid)
        {
            if (gid <= 0) return 0;

            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $gid;";
                command.Parameters.AddWithValue("$gid", gid);

                if (command.ExecuteScalar() is not string data || data.Length == 0) return 0;

                using var doc = System.Text.Json.JsonDocument.Parse(data);
                return doc.RootElement.TryGetProperty("level", out var level)
                       && level.TryGetInt32(out int cuanto)
                    ? Math.Max(0, cuanto)
                    : 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the level of item {gid}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Looks up an item template and rolls its factory effects at their maximum value.
        /// Returning false distinguishes a real effect-less item from an unknown template id.
        /// </summary>
        public static bool TryGetItemTemplateEffects(int gid, out string effects)
        {
            effects = "[]";
            if (gid <= 0) return false;

            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var exists = connection.CreateCommand();
                exists.CommandText = "SELECT 1 FROM ItemTemplates WHERE Id = $gid LIMIT 1;";
                exists.Parameters.AddWithValue("$gid", gid);
                if (exists.ExecuteScalar() == null) return false;

                effects = EffectsOfTemplate(connection, gid);
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read template {gid}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Puts a new item into somebody's inventory. The haven bag lottery uses it, which is the only thing
        /// that makes items out of nothing.
        /// </summary>
        public static bool InsertCharacterItem(long uid, long characterId, int gid, int quantity,
                                               int position, string? effects)
            => TryInsertCharacterItem(uid, characterId, gid, quantity, position, effects, out _);

        private static bool TryInsertCharacterItem(long uid, long characterId, int gid, int quantity,
                                                   int position, string? effects, out bool uidTaken)
        {
            uidTaken = false;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                using var command = NewCharacterItem(connection, uid, characterId, gid, quantity, position, effects);
                command.ExecuteNonQuery();
                return true;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == UniqueConstraint && ex.Message.Contains("CharacterItems.Uid"))
            {
                uidTaken = true;
                Console.WriteLine($"[SQLite] Could not create item {uid}: the uid is already taken.");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not create item {uid}: {ex.Message}");
                return false;
            }
        }

        private static SqliteCommand NewCharacterItem(SqliteConnection connection, long uid, long characterId,
                                                      int gid, int quantity, int position, string? effects)
        {
            var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects) " +
                                  "VALUES ($id, $uid, $gid, $n, $pos, $e);";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$uid", uid);
            command.Parameters.AddWithValue("$gid", gid);
            command.Parameters.AddWithValue("$n", Math.Max(1, quantity));
            command.Parameters.AddWithValue("$pos", position);
            command.Parameters.AddWithValue("$e", (object?)effects ?? DBNull.Value);
            return command;
        }

        internal static bool BuyWithTokens(long characterId, long uid, int gid, int quantity, string effects,
                                           long tokenUid, int tokenGid, int price, int expectedBalance)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using var debit = connection.CreateCommand();
                debit.Transaction = transaction;
                debit.CommandText = """
                    UPDATE CharacterItems SET Quantity = Quantity - $price
                    WHERE CharacterId = $id AND Uid = $token AND Gid = $currency
                      AND Position = $bag AND Quantity = $balance AND Quantity >= $price
                    RETURNING Quantity;
                    """;
                debit.Parameters.AddWithValue("$price", price);
                debit.Parameters.AddWithValue("$id", characterId);
                debit.Parameters.AddWithValue("$token", tokenUid);
                debit.Parameters.AddWithValue("$currency", tokenGid);
                debit.Parameters.AddWithValue("$bag", Equipment.Bag);
                debit.Parameters.AddWithValue("$balance", expectedBalance);
                if (debit.ExecuteScalar() is not long balance) return false;
                if (balance == 0)
                {
                    using var empty = connection.CreateCommand();
                    empty.Transaction = transaction;
                    empty.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $id AND Uid = $token AND Quantity = 0;";
                    empty.Parameters.AddWithValue("$id", characterId);
                    empty.Parameters.AddWithValue("$token", tokenUid);
                    empty.ExecuteNonQuery();
                }

                using var item = NewCharacterItem(connection, uid, characterId, gid, quantity, Equipment.Bag, effects);
                item.Transaction = transaction;
                item.ExecuteNonQuery();
                transaction.Commit();
                return true;
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[SQLite] Token purchase of item {gid} could not be saved: {ex.Message}");
                return false;
            }
        }

        /// <summary>SQLite's error 19, a constraint: here, a uid already in CharacterItems.</summary>
        private const int UniqueConstraint = 19;

        /// <summary>
        /// A new item into somebody's inventory, with a uid of its own: the uid it got, or zero
        /// when it could not be written.
        /// </summary>
        /// <remarks>
        /// The uids come from a counter read once, at the first one, from the highest uid in
        /// CharacterItems (<see cref="NextItemUid"/>): it holds while this server is the only one
        /// writing there. When another writes too -- a second process on the same base, a test run
        /// pointed at it, a base restored under the server's feet -- the counter hands out a uid
        /// already taken. The insert was refused and the item lost without a word: a dropped hat
        /// never reached the bag, and the loot's log still said «added to the inventory». The
        /// counter is now set above the highest uid in the base again, and the insert tried once more.
        /// </remarks>
        public static long InsertNewCharacterItem(long characterId, int gid, int quantity, int position, string? effects)
        {
            long uid = NextItemUid();
            if (TryInsertCharacterItem(uid, characterId, gid, quantity, position, effects, out bool uidTaken)) return uid;
            if (!uidTaken) return 0;

            KeepUidsAbove(MayorUidEnUso());
            uid = NextItemUid();
            Console.WriteLine($"[SQLite] Item uids set above the base's highest again; item {gid} tried as {uid}.");
            return TryInsertCharacterItem(uid, characterId, gid, quantity, position, effects, out _) ? uid : 0;
        }

        /// <summary>
        /// Rewrites how many there are of an item and what it carries: a crafted stack that grows,
        /// a rune that changes an item, a signature. Only on the owner's row, like every write here.
        /// </summary>
        public static bool UpdateCharacterItem(long characterId, long uid, int quantity, string effects)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "UPDATE CharacterItems SET Quantity = $n, Effects = $e " +
                                      "WHERE Uid = $uid AND CharacterId = $id;";
                command.Parameters.AddWithValue("$n", Math.Max(1, quantity));
                command.Parameters.AddWithValue("$e", effects);
                command.Parameters.AddWithValue("$uid", uid);
                command.Parameters.AddWithValue("$id", characterId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not rewrite item {uid}: {ex.Message}");
                return false;
            }
        }

        internal static bool ApplySoulStoneChanges(long characterId, IReadOnlyList<SoulCapture.StoneChange> changes)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();
                foreach (var change in changes)
                {
                    var original = change.Original;
                    using (var read = connection.CreateCommand())
                    {
                        read.Transaction = transaction;
                        read.CommandText = "SELECT Gid, Quantity, Position, Effects FROM CharacterItems WHERE CharacterId=$id AND Uid=$uid;";
                        read.Parameters.AddWithValue("$id", characterId);
                        read.Parameters.AddWithValue("$uid", original.Uid);
                        using var row = read.ExecuteReader();
                        if (!row.Read() || row.GetInt32(0) != original.Template
                            || (row.IsDBNull(1) ? 1 : row.GetInt32(1)) != original.Quantity
                            || (row.IsDBNull(2) ? Equipment.Bag : row.GetInt32(2)) != original.Position
                            || !Equipment.ParseEffects(row.IsDBNull(3) ? null : row.GetString(3)).SequenceEqual(original.Effects))
                        {
                            Console.WriteLine($"[Quests] Soul stone {original.Uid} changed before handover.");
                            return false;
                        }
                    }

                    using var update = connection.CreateCommand();
                    update.Transaction = transaction;
                    update.Parameters.AddWithValue("$id", characterId);
                    update.Parameters.AddWithValue("$uid", original.Uid);
                    if (change.Remaining.Count == 0)
                        update.CommandText = "DELETE FROM CharacterItems WHERE CharacterId=$id AND Uid=$uid;";
                    else
                    {
                        var first = change.Remaining[0];
                        update.CommandText = "UPDATE CharacterItems SET Quantity=$n, Effects=$e WHERE CharacterId=$id AND Uid=$uid;";
                        update.Parameters.AddWithValue("$n", first.Quantity);
                        update.Parameters.AddWithValue("$e", Forgemagic.Serialize(first.Effects));
                    }
                    if (update.ExecuteNonQuery() != 1) return false;

                    foreach (var part in change.Remaining.Skip(1))
                    {
                        using var insert = NewCharacterItem(connection, part.Uid, characterId, original.Template,
                            part.Quantity, part.Position, Forgemagic.Serialize(part.Effects));
                        insert.Transaction = transaction;
                        insert.ExecuteNonQuery();
                    }
                }
                transaction.Commit();
                return true;
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Quests] Could not commit soul handover: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Destroys an inventory item, whole or by units. Returns whether anything was done.
        /// </summary>
        public static bool DestroyCharacterItem(long characterId, long uid, int quantity)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                return DestroyCharacterItem(connection, null, characterId, uid, quantity);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not destroy item {uid}: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Commits one ordinary item-template deposit and its negative quest-use mark together.
        /// Existing marks, stale ownership/quantity and any SQL failure debit nothing.
        /// Only the explicit useMarks path calls this; ordinary inventory takes are unchanged.
        /// </summary>
        internal static bool SpendItemAndRememberUse(long characterId, int template, int count, int mark,
            IReadOnlyList<(long Uid, int Quantity)> taking)
        {
            if (characterId <= 0 || template <= 0 || count <= 0 || mark >= 0 || taking.Count == 0) return false;
            long total = 0;
            var uids = new HashSet<long>();
            foreach (var item in taking)
            {
                if (item.Uid <= 0 || item.Quantity <= 0 || !uids.Add(item.Uid)) return false;
                total += item.Quantity;
            }
            if (total != count) return false;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();
                using var note = connection.CreateCommand();
                note.Transaction = transaction;
                note.CommandText = "INSERT OR IGNORE INTO CharacterElements (CharacterId, ElementId) VALUES ($c, $e);";
                note.Parameters.AddWithValue("$c", characterId);
                note.Parameters.AddWithValue("$e", mark);
                if (note.ExecuteNonQuery() != 1) return false; // A persisted replay never spends twice.
                foreach (var item in taking)
                {
                    using var owned = connection.CreateCommand();
                    owned.Transaction = transaction;
                    owned.CommandText = "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Uid=$u AND Gid=$g AND Quantity >= $n;";
                    owned.Parameters.AddWithValue("$c", characterId);
                    owned.Parameters.AddWithValue("$u", item.Uid);
                    owned.Parameters.AddWithValue("$g", template);
                    owned.Parameters.AddWithValue("$n", item.Quantity);
                    if (Convert.ToInt64(owned.ExecuteScalar()) != 1 ||
                        !DestroyCharacterItem(connection, transaction, characterId, item.Uid, item.Quantity))
                        return false;
                }
                transaction.Commit();
                return true;
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not commit quest use {mark}: {ex.Message}");
                return false;
            }
        }

        internal static bool SpendDungeonAdmission(int dungeonId, DateTime now,
            IReadOnlyList<(long CharacterId, long Uid, int Quantity)> keys,
            IReadOnlyList<long> keyrings)
        {
            if (keys.Count == 0 && keyrings.Count == 0) return true;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var transaction = connection.BeginTransaction();
                foreach (var key in keys)
                {
                    if (!DestroyCharacterItem(connection, transaction, key.CharacterId, key.Uid, key.Quantity))
                        return false;
                }
                foreach (long characterId in keyrings)
                {
                    if (!DungeonKeyring.TrySpendFreeEntry(connection, transaction, characterId, dungeonId, now))
                        return false;
                }
                transaction.Commit();
                return true;
            }
            catch (SqliteException ex)
            {
                Console.WriteLine($"[Dungeon] Could not spend admission for dungeon {dungeonId}: {ex.Message}");
                return false;
            }
        }

        private static bool DestroyCharacterItem(SqliteConnection connection, SqliteTransaction? transaction,
            long characterId, long uid, int quantity)
        {
            // The count is judged by the statement that takes it, not read first: a stack read
            // at ten and halved by somebody else's trade before the write was deleted whole
            // and answered «done» to a caller that then paid for ten. Asked for more than there
            // is, nothing is taken and it says so.
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            if (quantity <= 0)
            {
                command.CommandText = "DELETE FROM CharacterItems WHERE Uid = $uid AND CharacterId = $id;";
            }
            else
            {
                command.CommandText = "UPDATE CharacterItems SET Quantity = Quantity - $n " +
                                      "WHERE Uid = $uid AND CharacterId = $id AND Quantity > $n;";
                command.Parameters.AddWithValue("$n", quantity);
            }
            command.Parameters.AddWithValue("$uid", uid);
            command.Parameters.AddWithValue("$id", characterId);
            if (command.ExecuteNonQuery() > 0) return true;
            if (quantity <= 0) return false;

            using var last = connection.CreateCommand();
            last.Transaction = transaction;
            last.CommandText = "DELETE FROM CharacterItems WHERE Uid = $uid AND CharacterId = $id AND IFNULL(Quantity, 1) = $n;";
            last.Parameters.AddWithValue("$uid", uid);
            last.Parameters.AddWithValue("$id", characterId);
            last.Parameters.AddWithValue("$n", quantity);
            return last.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// Moves an item to another slot.
        ///
        /// Before this was «UPDATE CharacterItems SET Position = $pos WHERE Uid = $uid», without looking whose
        /// it is. The uid is unique across the whole server -- there is a unique index and they are handed out
        /// with a global MAX -- so it did not touch half the world's item, but it did let ANOTHER's be moved:
        /// the uid is chosen by the client and nothing was checked here, so an iuk with the number of somebody
        /// else's item moved it to another slot all the same. With the owner in front, a uid that is not yours
        /// finds no row and nothing happens.
        ///
        /// The owner is required on purpose -- it has no default value -- so that a new call that forgets to
        /// pass it does not even compile.
        /// </summary>
        public static bool SaveItemPosition(long uid, int position, long characterId, string? wornEffects = null)
        {
            if (characterId <= 0) return false;

            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "UPDATE CharacterItems SET Position = $pos " +
                                  (wornEffects == null ? "" : ", Effects = $worn ") +
                                  "WHERE Uid = $uid AND CharacterId = $id;";
            if (wornEffects != null) command.Parameters.AddWithValue("$worn", wornEffects);
            command.Parameters.AddWithValue("$pos", position);
            command.Parameters.AddWithValue("$uid", uid);
            command.Parameters.AddWithValue("$id", characterId);
            return command.ExecuteNonQuery() > 0;
        }

        /// <summary>
        /// What an item weighs, in pods. It is asked once per template and that is it.
        ///
        /// A template's weight never changes -- it comes from the client dump -- and this worked it out every
        /// time: it opened a SQLite connection, ran the query and parsed the template's whole JSON to get ONE
        /// number. Since the caller walks the inventory, dragging a single item opened 1,737 connections and
        /// parsed 1,737 JSONs, and the player felt the jolt.
        ///
        /// The dictionary is concurrent because several sessions touch it at once. Two may ask for the same
        /// template at the same instant and both go to the database: no harm, it is the same answer and the
        /// same is written. What cannot happen is the dictionary breaking inside, and ConcurrentDictionary
        /// takes care of that.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int> _pesoPorPlantilla
            = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();

        /// <summary>Reads an item template's realWeight (pods) from the ItemTemplates Data JSON.</summary>
        public static int GetItemRealWeight(int gid)
        {
            if (_pesoPorPlantilla.TryGetValue(gid, out int guardado)) return guardado;

            int peso = LeerPesoDeLaBase(gid);
            _pesoPorPlantilla[gid] = peso;
            return peso;
        }

        private static int LeerPesoDeLaBase(int gid)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $gid;";
            command.Parameters.AddWithValue("$gid", gid);
            if (command.ExecuteScalar() is not string data || string.IsNullOrEmpty(data))
                return 0;

            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(data);
                if (doc.RootElement.TryGetProperty("realWeight", out var weight))
                    return weight.TryGetInt32(out int w) ? w : (int)weight.GetDouble();
            }
            catch (Exception) { }
            return 0;
        }

        public static void SeedInventory(long characterId, List<PlayerItem> items)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            using var transaction = connection.BeginTransaction();
            try
            {
                // Create UNIQUE index on Uid to support INSERT ... ON CONFLICT
                var createIndex = connection.CreateCommand();
                createIndex.Transaction = transaction;
                createIndex.CommandText = "CREATE UNIQUE INDEX IF NOT EXISTS idx_items_uid ON CharacterItems(Uid);";
                createIndex.ExecuteNonQuery();

                foreach (var item in items)
                {
                    string jsonEffects = EffectsForStorage(item);
                    var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = @"
                        INSERT OR REPLACE INTO CharacterItems (CharacterId, Uid, Gid, Quantity, Position, Effects)
                        VALUES ($charId, $uid, $gid, $qty, $pos, $effects);
                    ";
                    command.Parameters.AddWithValue("$charId", characterId);
                    command.Parameters.AddWithValue("$uid", item.Uid);
                    command.Parameters.AddWithValue("$gid", item.ItemId);
                    command.Parameters.AddWithValue("$qty", item.Quantity);
                    command.Parameters.AddWithValue("$pos", item.Position);
                    command.Parameters.AddWithValue("$effects", jsonEffects);
                    command.ExecuteNonQuery();
                }
                transaction.Commit();
                Console.WriteLine($"[SQLite] Successfully seeded {items.Count} items into database for Character {characterId}.");
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                Console.WriteLine($"[-] Error seeding inventory: {ex.Message}");
            }
        }

        // --- Helpers ---

        public static List<long> GetItemTemplatePossibleEffects(int itemId)
        {
            var rids = new List<long>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $itemId;";
                command.Parameters.AddWithValue("$itemId", itemId);
                var data = command.ExecuteScalar();
                if (data != null && data != DBNull.Value)
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(data.ToString()!);
                    if (doc.RootElement.TryGetProperty("possibleEffects", out var possibleEffects))
                    {
                        if (possibleEffects.TryGetProperty("Array", out var arr) && arr.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var element in arr.EnumerateArray())
                            {
                                if (element.TryGetProperty("rid", out var ridProp))
                                {
                                    rids.Add(ridProp.GetInt64());
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[-] Error parsing ItemTemplate {itemId} for possibleEffects: {ex.Message}");
            }
            return rids;
        }

        /// <summary>
        /// What an item asks of whoever uses it, in the client's criterion language: the template's
        /// "criterions" -- «Ox=10&amp;(SL&gt;40&amp;SL&lt;61)» for the 60 tax collector potion. Empty when it
        /// asks nothing.
        /// </summary>
        public static string GetItemTemplateCriterion(int itemId) => GetItemTemplateCriterion(itemId, "criterions");

        /// <summary>
        /// One of a template's criteria by its field: "criterions" to use it, "craftFeasibleCriterion"
        /// to craft it -- «Qa=1660&amp;PO!28444», the idol of Viti only while its blessing is under way
        /// and only one at a time. Empty when it asks nothing.
        /// </summary>
        public static string GetItemTemplateCriterion(int itemId, string field)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Data FROM ItemTemplates WHERE Id = $itemId;";
                command.Parameters.AddWithValue("$itemId", itemId);
                var data = command.ExecuteScalar();
                if (data == null || data == DBNull.Value) return "";
                using var doc = System.Text.Json.JsonDocument.Parse(data.ToString()!);
                return doc.RootElement.TryGetProperty(field, out var criterion)
                       && criterion.ValueKind == System.Text.Json.JsonValueKind.String
                    ? criterion.GetString() ?? ""
                    : "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[-] Error reading the {field} of ItemTemplate {itemId}: {ex.Message}");
                return "";
            }
        }

        /// <summary>An item template's type -- 173 «Pergamino de actitud», 76 «Pergamino de característica» --, or 0.</summary>
        public static int GetItemTemplateType(int itemId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Type FROM ItemTemplates WHERE Id = $itemId;";
                command.Parameters.AddWithValue("$itemId", itemId);
                return command.ExecuteScalar() is long type ? (int)type : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>Every item template of one type: the spell scrolls are type 75.</summary>
        public static List<int> ItemTemplatesOfType(int type)
        {
            var ids = new List<int>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Id FROM ItemTemplates WHERE Type = $type ORDER BY Id;";
                command.Parameters.AddWithValue("$type", type);
                using var reader = command.ExecuteReader();
                while (reader.Read()) ids.Add(reader.GetInt32(0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not list the items of type {type}: {ex.Message}");
            }
            return ids;
        }

        public class ItemEffectData
        {
            public int EffectId { get; set; }
            public int DiceNum { get; set; }
            public int DiceSide { get; set; }
            public int Value { get; set; }
        }

        public static List<ItemEffectData> GetItemEffectsData(List<long> rids)
        {
            var results = new List<ItemEffectData>();
            if (rids == null || rids.Count == 0) return results;

            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var parameters = string.Join(",", rids.Select((_, i) => $"$p{i}"));
                var command = connection.CreateCommand();
                command.CommandText = $"SELECT EffectId, DiceNum, DiceSide, Value FROM ItemEffects WHERE Rid IN ({parameters})";

                for (int i = 0; i < rids.Count; i++)
                {
                    command.Parameters.AddWithValue($"$p{i}", rids[i]);
                }

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    results.Add(new ItemEffectData
                    {
                        EffectId = reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                        DiceNum = reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                        DiceSide = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                        Value = reader.IsDBNull(3) ? 0 : reader.GetInt32(3)
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[-] Error fetching ItemEffectsData: {ex.Message}");
            }
            return results;
        }
        private static string? FindDataFile(string filename)
        {
            string[] candidates = new string[]
            {
                Path.Combine(Paths.DataDir, filename),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "dofus3_data", filename),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dofus3_data", filename),
                Path.Combine(@"..\dofus3_data", filename),
                filename
            };
            foreach (var path in candidates)
            {
                try { if (File.Exists(path)) return path; } catch { }
            }
            return null;
        }

        public static void PopulateMonstersFromJSON(SqliteConnection connection)
        {
            var checkCmd = connection.CreateCommand();
            checkCmd.CommandText = "SELECT COUNT(*) FROM Monsters;";
            long count = (long)checkCmd.ExecuteScalar();
            if (count > 0) return; // Already populated

            Console.WriteLine("[SQLite] Populating Monsters, Subareas, and MapSubareas from JSON. This may take a moment...");

            using var transaction = connection.BeginTransaction();
            try
            {
                // Monsters
                string? monstersPath = FindDataFile("monsters.json");
                if (!string.IsNullOrEmpty(monstersPath) && File.Exists(monstersPath))
                {
                    using var fs = new FileStream(monstersPath, FileMode.Open, FileAccess.Read);
                    var doc = System.Text.Json.JsonDocument.Parse(fs);

                    var insertCmd = connection.CreateCommand();
                    insertCmd.Transaction = transaction;
                    insertCmd.CommandText = "INSERT OR REPLACE INTO Monsters (Id, NameId, Look, Grades, Spells) VALUES ($id, $nameId, $look, $grades, $spells);";
                    insertCmd.Parameters.Add("$id", SqliteType.Integer);
                    insertCmd.Parameters.Add("$nameId", SqliteType.Integer);
                    insertCmd.Parameters.Add("$look", SqliteType.Text);
                    insertCmd.Parameters.Add("$grades", SqliteType.Text);
                    insertCmd.Parameters.Add("$spells", SqliteType.Text);

                    if (doc.RootElement.TryGetProperty("references", out var refsObj) && refsObj.TryGetProperty("RefIds", out var refIdsArr))
                    {
                        foreach (var item in refIdsArr.EnumerateArray())
                        {
                            if (!item.TryGetProperty("data", out var data)) continue;
                            int monsterId = data.TryGetProperty("id", out var mid) ? mid.GetInt32() : 0;
                            if (monsterId <= 0) continue;

                            int nameId = data.TryGetProperty("nameId", out var nid) ? nid.GetInt32() : 0;
                            string look = data.TryGetProperty("look", out var lk) ? lk.GetString() : "";
                            string grades = data.TryGetProperty("grades", out var gr) ? gr.GetRawText() : "[]";

                            string spellsJson = "[]";
                            if (data.TryGetProperty("spells", out var spellsProp))
                            {
                                if (spellsProp.ValueKind == System.Text.Json.JsonValueKind.Object && spellsProp.TryGetProperty("Array", out var spellArr))
                                    spellsJson = spellArr.GetRawText();
                                else if (spellsProp.ValueKind == System.Text.Json.JsonValueKind.Array)
                                    spellsJson = spellsProp.GetRawText();
                            }

                            insertCmd.Parameters["$id"].Value = monsterId;
                            insertCmd.Parameters["$nameId"].Value = nameId;
                            insertCmd.Parameters["$look"].Value = look ?? "";
                            insertCmd.Parameters["$grades"].Value = grades;
                            insertCmd.Parameters["$spells"].Value = spellsJson;
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    else if (doc.RootElement.TryGetProperty("objectsById", out var objById))
                    {
                        var mValuesArr = objById.GetProperty("m_values").GetProperty("Array");
                        var mKeysArr = objById.GetProperty("m_keys").GetProperty("Array");

                        for (int i = 0; i < mKeysArr.GetArrayLength(); i++)
                        {
                            var monsterId = mKeysArr[i].GetInt32();
                            var data = mValuesArr[i].TryGetProperty("data", out var d) ? d : mValuesArr[i];
                            int nameId = data.TryGetProperty("nameId", out var nid) ? nid.GetInt32() : 0;
                            string look = data.TryGetProperty("look", out var lk) ? lk.GetString() : "";
                            string grades = data.TryGetProperty("grades", out var gr) ? gr.GetRawText() : "[]";

                            string spellsJson = "[]";
                            if (data.TryGetProperty("spells", out var spellsProp))
                            {
                                if (spellsProp.ValueKind == System.Text.Json.JsonValueKind.Object && spellsProp.TryGetProperty("Array", out var spellArr))
                                    spellsJson = spellArr.GetRawText();
                                else if (spellsProp.ValueKind == System.Text.Json.JsonValueKind.Array)
                                    spellsJson = spellsProp.GetRawText();
                            }

                            insertCmd.Parameters["$id"].Value = monsterId;
                            insertCmd.Parameters["$nameId"].Value = nameId;
                            insertCmd.Parameters["$look"].Value = look ?? "";
                            insertCmd.Parameters["$grades"].Value = grades;
                            insertCmd.Parameters["$spells"].Value = spellsJson;
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                }

                // Subareas
                string? subareasPath = FindDataFile("subareas.json");
                if (!string.IsNullOrEmpty(subareasPath) && File.Exists(subareasPath))
                {
                    using var fs = new FileStream(subareasPath, FileMode.Open, FileAccess.Read);
                    var doc = System.Text.Json.JsonDocument.Parse(fs);
                    var mValuesArr = doc.RootElement.GetProperty("objectsById").GetProperty("m_values").GetProperty("Array");
                    var mKeysArr = doc.RootElement.GetProperty("objectsById").GetProperty("m_keys").GetProperty("Array");

                    var insertCmd = connection.CreateCommand();
                    insertCmd.Transaction = transaction;
                    insertCmd.CommandText = "INSERT OR REPLACE INTO Subareas (Id, Monsters) VALUES ($id, $monsters);";
                    insertCmd.Parameters.Add("$id", SqliteType.Integer);
                    insertCmd.Parameters.Add("$monsters", SqliteType.Text);

                    for (int i = 0; i < mKeysArr.GetArrayLength(); i++)
                    {
                        var subAreaId = mKeysArr[i].GetInt32();
                        var data = mValuesArr[i].GetProperty("data");
                        string monsters = data.TryGetProperty("monsters", out var mst) ? mst.GetRawText() : "[]";

                        insertCmd.Parameters["$id"].Value = subAreaId;
                        insertCmd.Parameters["$monsters"].Value = monsters;
                        insertCmd.ExecuteNonQuery();
                    }
                }

                // MapSubareas
                string? mapsPath = FindDataFile("maps_information.json");
                if (!string.IsNullOrEmpty(mapsPath) && File.Exists(mapsPath))
                {
                    using var fs = new FileStream(mapsPath, FileMode.Open, FileAccess.Read);
                    var doc = System.Text.Json.JsonDocument.Parse(fs);
                    var mValuesArr = doc.RootElement.GetProperty("objectsById").GetProperty("m_values").GetProperty("Array");
                    var mKeysArr = doc.RootElement.GetProperty("objectsById").GetProperty("m_keys").GetProperty("Array");

                    var insertCmd = connection.CreateCommand();
                    insertCmd.Transaction = transaction;
                    insertCmd.CommandText = "INSERT OR REPLACE INTO MapSubareas (MapId, SubAreaId) VALUES ($id, $subid);";
                    insertCmd.Parameters.Add("$id", SqliteType.Integer);
                    insertCmd.Parameters.Add("$subid", SqliteType.Integer);

                    for (int i = 0; i < mKeysArr.GetArrayLength(); i++)
                    {
                        long mapId = mKeysArr[i].GetInt64();
                        var data = mValuesArr[i].GetProperty("data");
                        int subAreaId = data.TryGetProperty("subAreaId", out var sid) ? sid.GetInt32() : 0;

                        insertCmd.Parameters["$id"].Value = mapId;
                        insertCmd.Parameters["$subid"].Value = subAreaId;
                        insertCmd.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
                Console.WriteLine("[SQLite] Successfully populated JSON data.");
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                Console.WriteLine($"[-] Error populating from JSON: {ex.Message}");
            }
        }

        public static void EnsureSpellsSeeded(SqliteConnection connection)
        {
            var checkCmd = connection.CreateCommand();
            checkCmd.CommandText = "SELECT COUNT(*) FROM Spells;";
            long count = (long)checkCmd.ExecuteScalar();
            if (count > 0) return;

            Console.WriteLine("[DatabaseManager] Auto-seeding Spells, SpellLevels, and SpellVariants from JSON...");

            string basePath = Paths.DataDir;
            if (!Directory.Exists(basePath))
            {
                basePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dofus3_data");
            }

            if (!Directory.Exists(basePath)) return;

            // Seed Spells
            string spellsPath = Path.Combine(basePath, "spells.json");
            if (File.Exists(spellsPath))
            {
                using var transaction = connection.BeginTransaction();
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(spellsPath));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("references", out var refs) && refs.TryGetProperty("RefIds", out var refIds))
                    {
                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO Spells (Id, NameId, DescriptionId, IconId, TypeId) VALUES ($id, $nid, $did, $iid, $tid);";
                        insertCmd.Parameters.Add("$id", SqliteType.Integer);
                        insertCmd.Parameters.Add("$nid", SqliteType.Integer);
                        insertCmd.Parameters.Add("$did", SqliteType.Integer);
                        insertCmd.Parameters.Add("$iid", SqliteType.Integer);
                        insertCmd.Parameters.Add("$tid", SqliteType.Integer);

                        foreach (var item in refIds.EnumerateArray())
                        {
                            if (!item.TryGetProperty("data", out var d)) continue;
                            int id = d.TryGetProperty("id", out var sid) ? sid.GetInt32() : 0;
                            if (id <= 0) continue;
                            insertCmd.Parameters["$id"].Value = id;
                            insertCmd.Parameters["$nid"].Value = d.TryGetProperty("nameId", out var nid) ? nid.GetInt32() : 0;
                            insertCmd.Parameters["$did"].Value = d.TryGetProperty("descriptionId", out var did) ? did.GetInt32() : 0;
                            insertCmd.Parameters["$iid"].Value = d.TryGetProperty("iconId", out var iid) ? iid.GetInt32() : 0;
                            insertCmd.Parameters["$tid"].Value = d.TryGetProperty("typeId", out var tid) ? tid.GetInt32() : 0;
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    transaction.Commit();
                }
                catch { transaction.Rollback(); }
            }

            // Seed SpellLevels
            string slPath = Path.Combine(basePath, "spell_levels.json");
            if (File.Exists(slPath))
            {
                using var transaction = connection.BeginTransaction();
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(slPath));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("references", out var refs) && refs.TryGetProperty("RefIds", out var refIds))
                    {
                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO SpellLevels (Id, SpellId, Grade, MinPlayerLevel, APCost, MinRange, MaxRange, CastInLine, MaxCastPerTurn, MaxCastPerTarget, EffectsJson) VALUES ($id, $sid, $grade, $mpl, $ap, $minr, $maxr, $cil, $mcpt, $mcptg, $fx);";
                        insertCmd.Parameters.Add("$id", SqliteType.Integer);
                        insertCmd.Parameters.Add("$sid", SqliteType.Integer);
                        insertCmd.Parameters.Add("$grade", SqliteType.Integer);
                        insertCmd.Parameters.Add("$mpl", SqliteType.Integer);
                        insertCmd.Parameters.Add("$ap", SqliteType.Integer);
                        insertCmd.Parameters.Add("$minr", SqliteType.Integer);
                        insertCmd.Parameters.Add("$maxr", SqliteType.Integer);
                        insertCmd.Parameters.Add("$cil", SqliteType.Integer);
                        insertCmd.Parameters.Add("$mcpt", SqliteType.Integer);
                        insertCmd.Parameters.Add("$mcptg", SqliteType.Integer);
                        insertCmd.Parameters.Add("$fx", SqliteType.Text);

                        foreach (var item in refIds.EnumerateArray())
                        {
                            if (!item.TryGetProperty("data", out var d)) continue;
                            int id = d.TryGetProperty("id", out var slid) ? slid.GetInt32() : 0;
                            if (id <= 0) continue;

                            string fxJson = "[]";
                            if (d.TryGetProperty("effects", out var fxObj) && fxObj.TryGetProperty("Array", out var fxArr))
                            {
                                fxJson = fxArr.GetRawText();
                            }

                            insertCmd.Parameters["$id"].Value = id;
                            insertCmd.Parameters["$sid"].Value = d.TryGetProperty("spellId", out var sid) ? sid.GetInt32() : 0;
                            insertCmd.Parameters["$grade"].Value = d.TryGetProperty("grade", out var g) ? g.GetInt32() : 1;
                            insertCmd.Parameters["$mpl"].Value = d.TryGetProperty("minPlayerLevel", out var mpl) ? mpl.GetInt32() : 0;
                            insertCmd.Parameters["$ap"].Value = d.TryGetProperty("apCost", out var ap) ? ap.GetInt32() : 3;
                            insertCmd.Parameters["$minr"].Value = d.TryGetProperty("minRange", out var minr) ? minr.GetInt32() : 0;
                            insertCmd.Parameters["$maxr"].Value = d.TryGetProperty("range", out var maxr) ? maxr.GetInt32() : 1;
                            insertCmd.Parameters["$cil"].Value = d.TryGetProperty("castInLine", out var cil) && cil.GetBoolean() ? 1 : 0;
                            insertCmd.Parameters["$mcpt"].Value = d.TryGetProperty("maxCastPerTurn", out var mcpt) ? mcpt.GetInt32() : 0;
                            insertCmd.Parameters["$mcptg"].Value = d.TryGetProperty("maxCastPerTarget", out var mcptg) ? mcptg.GetInt32() : 0;
                            insertCmd.Parameters["$fx"].Value = fxJson;
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    transaction.Commit();
                }
                catch { transaction.Rollback(); }
            }

            // Seed SpellVariants
            string svPath = Path.Combine(basePath, "spell_variants.json");
            if (File.Exists(svPath))
            {
                using var transaction = connection.BeginTransaction();
                try
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(svPath));
                    var root = doc.RootElement;
                    if (root.TryGetProperty("references", out var refs) && refs.TryGetProperty("RefIds", out var refIds))
                    {
                        var breedMap = new Dictionary<int, List<int>>();
                        foreach (var item in refIds.EnumerateArray())
                        {
                            if (!item.TryGetProperty("data", out var d)) continue;
                            int bid = d.TryGetProperty("breedId", out var b) ? b.GetInt32() : 0;
                            if (bid <= 0) continue;
                            if (!breedMap.ContainsKey(bid)) breedMap[bid] = new List<int>();

                            if (d.TryGetProperty("spellIds", out var sObj) && sObj.TryGetProperty("Array", out var sArr))
                            {
                                foreach (var sid in sArr.EnumerateArray()) breedMap[bid].Add(sid.GetInt32());
                            }
                        }

                        var insertCmd = connection.CreateCommand();
                        insertCmd.Transaction = transaction;
                        insertCmd.CommandText = "INSERT OR REPLACE INTO SpellVariants (BreedId, SpellIdsJson) VALUES ($bid, $json);";
                        insertCmd.Parameters.Add("$bid", SqliteType.Integer);
                        insertCmd.Parameters.Add("$json", SqliteType.Text);

                        foreach (var kvp in breedMap)
                        {
                            insertCmd.Parameters["$bid"].Value = kvp.Key;
                            insertCmd.Parameters["$json"].Value = System.Text.Json.JsonSerializer.Serialize(kvp.Value.Distinct().ToList());
                            insertCmd.ExecuteNonQuery();
                        }
                    }
                    transaction.Commit();
                }
                catch { transaction.Rollback(); }
            }
        }

        // =========================================================================
        // COMBAT DATA QUERIES
        // =========================================================================

        /// <summary>
        /// The first monster -- the lowest id, the original before its dream or chaotic copies --
        /// whose spells hold every one of <paramref name="spells"/>, from MonsterTemplates; 0 if none.
        /// A trial's guardian is found so from the spells its choice gives.
        /// </summary>
        public static int MonsterWithSpells(IReadOnlyCollection<int> spells)
        {
            if (spells.Count == 0) return 0;
            foreach (var monster in MonsterCatalogue.Current.All)
                if (spells.All(monster.HasSpell)) return monster.Id;
            return 0;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, int[]> _spellGrades = new();

        /// <summary>
        /// The grade a monster casts a spell at, among the grades SpellLevels holds for it: the
        /// template's own when it is there, else the highest one under it, else the lowest. 189
        /// templates name grades their spells do not have -- the Tofu nevado (868) casts its
        /// Caída de Nieve (861, grade 1 only) at grade 6 and its Lavado de Cara (878, grade 1 only)
        /// at its own grade, 1 to 5 --, and a grade with no rows is a spell with no effects: the
        /// tactics weighed it as nothing and it was never cast, nor would it have done anything.
        /// </summary>
        internal static int ExistingSpellGrade(SqliteConnection connection, int spell, int grade)
        {
            var grades = _spellGrades.GetOrAdd(spell, id =>
            {
                var found = new List<int>();
                try
                {
                    var cmd = connection.CreateCommand();
                    cmd.CommandText = "SELECT Grade FROM SpellLevels WHERE SpellId = $sid ORDER BY Grade;";
                    cmd.Parameters.AddWithValue("$sid", id);
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read()) found.Add(reader.GetInt32(0));
                }
                catch { }
                return found.ToArray();
            });
            if (grades.Length == 0 || Array.IndexOf(grades, grade) >= 0) return grade;
            int below = 0;
            foreach (int g in grades) if (g < grade && g > below) below = g;
            return below > 0 ? below : grades[0];
        }

        /// <summary>A fresh, mutable sheet. Monsters supplies the placed grade and may add spells of its own.</summary>
        public static MonsterGradeStats? GetMonsterGradeStats(int monsterId, int gradeIndex)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Grades, Spells FROM Monsters WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", monsterId);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            string gradesJson = reader.GetString(0);
            string spellsRaw = reader.IsDBNull(1) ? "[]" : reader.GetString(1);

            var stats = new MonsterGradeStats();

            // Parse Grades JSON
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(gradesJson);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.Object && root.TryGetProperty("Array", out var arrProp))
                    root = arrProp;

                if (root.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    var grades = root.EnumerateArray().ToList();
                    int idx = Math.Clamp(gradeIndex, 0, grades.Count - 1);
                    var g = grades[idx];

                    stats.Level = g.TryGetProperty("level", out var l) ? l.GetInt32() : 1;
                    stats.LifePoints = g.TryGetProperty("lifePoints", out var hp) ? hp.GetInt32() : 50;
                    stats.ActionPoints = g.TryGetProperty("actionPoints", out var ap) ? ap.GetInt32() : 6;
                    stats.MovementPoints = g.TryGetProperty("movementPoints", out var mp) ? mp.GetInt32() : 3;
                    stats.Strength = g.TryGetProperty("strength", out var str) ? str.GetInt32() : 0;
                    stats.Intelligence = g.TryGetProperty("intelligence", out var intl) ? intl.GetInt32() : 0;
                    stats.Chance = g.TryGetProperty("chance", out var cha) ? cha.GetInt32() : 0;
                    stats.Agility = g.TryGetProperty("agility", out var agi) ? agi.GetInt32() : 0;
                    stats.Wisdom = g.TryGetProperty("wisdom", out var wis) ? wis.GetInt32() : 0;
                    stats.PaDodge = g.TryGetProperty("paDodge", out var pad) ? pad.GetInt32() : 0;
                    stats.PmDodge = g.TryGetProperty("pmDodge", out var pmd) ? pmd.GetInt32() : 0;
                    if (g.TryGetProperty("bonusCharacteristics", out var bonus))
                    {
                        stats.TackleEvadeBonus = bonus.TryGetProperty("tackleEvade", out var te) ? te.GetInt32() : 0;
                        stats.TackleBlockBonus = bonus.TryGetProperty("tackleBlock", out var tb) ? tb.GetInt32() : 0;
                    }
                    stats.NeutralResistance = g.TryGetProperty("neutralResistance", out var nr) ? nr.GetInt32() : 0;
                    stats.EarthResistance = g.TryGetProperty("earthResistance", out var er) ? er.GetInt32() : 0;
                    stats.FireResistance = g.TryGetProperty("fireResistance", out var fr) ? fr.GetInt32() : 0;
                    stats.WaterResistance = g.TryGetProperty("waterResistance", out var wr) ? wr.GetInt32() : 0;
                    stats.AirResistance = g.TryGetProperty("airResistance", out var ar) ? ar.GetInt32() : 0;
                    stats.GradeXp = g.TryGetProperty("gradeXp", out var xp) ? xp.GetInt32() : 100;
                    // The startingSpellId does NOT go here, and putting it in cost 2,051 monsters their
                    // spells.
                    //
                    // It is a SpellLevels.Id -- a spell LEVEL id -- and not a Spells.Id. The repository
                    // itself has it written right in Summons.cs:209, which translates it with
                    // «SELECT SpellId, Grade FROM SpellLevels WHERE Id = $id».
                    //
                    // Put in raw, two things happened, and the second is the poisonous one: GetSpellCombatData
                    // did not find that number and returned null, and above all the list stopped being
                    // empty, so the fallback further down -- the one that reads the REAL spells from
                    // MonsterTemplates -- no longer ran. A useless id cancelled the ones that were good.
                    //
                    // Measured: 2,133 of 5,134 monsters carry startingSpellId, and 1,975 of those match no
                    // spell. In total 2,051 of 5,134 -- 40% -- were left unable to cast anything. The Royal
                    // Jalamut was one.
                    //
                    // And even translated properly, it is not its attack list either: it is the behaviour
                    // spell it starts with. The attacks are MonsterTemplates.spells. It is kept apart in
                    // case it is ever needed, and not mixed in.
                    if (g.TryGetProperty("startingSpellId", out var ssp) && ssp.GetInt32() > 0)
                    {
                        stats.StartingSpellLevelId = ssp.GetInt32();
                    }
                }
            }
            catch { }

            // Parse Spells (can be in the Monsters row or from the grades)
            try
            {
                // Spells are stored as a JSON string, could be "[626, 4195]" or similar
                if (!string.IsNullOrEmpty(spellsRaw))
                {
                    using var spellDoc = System.Text.Json.JsonDocument.Parse(spellsRaw);
                    var spellRoot = spellDoc.RootElement;
                    if (spellRoot.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var s in spellRoot.EnumerateArray())
                        {
                            if (s.ValueKind == System.Text.Json.JsonValueKind.Number)
                                stats.SpellIds.Add(s.GetInt32());
                        }
                    }
                }
            }
            catch { }

            // Always merge the template attacks, even when Monsters.Spells was populated.
            // A startingSpellId is a behaviour level, not one of these spell ids.
            if (MonsterCatalogue.Current.Find(monsterId) is { } template)
            {
                foreach (var spell in template.Spells)
                {
                    if (spell.Id <= 0) continue;
                    int grade = spell.At(gradeIndex);
                    if (grade == 0) stats.SpellsAbsentAtGrade.Add(spell.Id);
                    if (!stats.SpellIds.Contains(spell.Id)) stats.SpellIds.Add(spell.Id);
                    stats.SpellGrades[spell.Id] = ExistingSpellGrade(connection, spell.Id, Math.Max(1, grade));
                }
            }

            if (stats.SpellIds.Count == 0)
            {
                Program.LogDebug($"[DatabaseManager] WARN: monster {monsterId} has no spells in Monsters nor in MonsterTemplates.");
            }

            return stats;
        }

        // Effect catalogue (Effects table, imported from data_assets_effectsdataroot). It says
        // which characteristic each effectId touches; without it nothing but damage can be applied.
        private static Dictionary<int, int>? _effectCharacteristics;

        /// <summary>
        /// For each effect, which characteristic it touches and with what sign, according to the client's
        /// catalogue.
        ///
        /// The sign comes from the DESCRIPTION, not from the BonusType. It looks cruder and it is the other
        /// way round: the BonusType cannot be trusted. 1079, which is the one that steals AP -- "-#1 to -#2
        /// AP" --, has it at ZERO, the same as 101; with that rule Flecha Helada stole nothing. The
        /// description, on the other hand, is the template the client itself writes the effect on screen
        /// with, and the ones that subtract all start with a hyphen: 1079, range's 116 and MP's 169.
        ///
        /// And category 2 ones are left out, which are the WEAPON's: 101 points at action points, but it is
        /// what hitting with it costs, not points that are earned.
        /// </summary>
        public static (int Characteristic, int Sign) EffectMeta(int effectId)
        {
            LoadEffectCatalogue();
            return _effectMeta!.TryGetValue(effectId, out var meta) ? meta : (0, 0);
        }

        private static Dictionary<int, (int Characteristic, int Sign)>? _effectMeta;

        /// <summary>
        /// An effect's FAMILY: its category and whether it is a bonus, exactly as the client's catalogue
        /// declares them.
        ///
        /// With these two numbers the client decides whether a buff is drawn in the effects panel or whether
        /// it is internal machinery that is not shown. They go in their own dictionary, without filtering by
        /// characteristic, because the ones needed here -- 950 that sets a state, 792 that chains spells, 293
        /// of basic damage -- have no characteristic of their own.
        /// </summary>
        public static (int Category, int Boost) EffectFamily(int effectId)
        {
            if (_effectFamily == null)
            {
                var mapa = new Dictionary<int, (int, int)>();
                try
                {
                    using var conn = new SqliteConnection(WorldConnectionString);
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT Id, Category, Boost FROM Effects;";
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read())
                    {
                        mapa[rd.GetInt32(0)] = (rd.IsDBNull(1) ? 0 : rd.GetInt32(1),
                                                rd.IsDBNull(2) ? 0 : rd.GetInt32(2));
                    }
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[DatabaseManager] Could not read the effects' family: {ex.Message}");
                }
                _effectFamily = mapa;
            }
            return _effectFamily.TryGetValue(effectId, out var familia) ? familia : (0, 0);
        }

        private static Dictionary<int, (int Category, int Boost)>? _effectFamily;

        /// <summary>
        /// Which element an effect hits with, according to the catalogue: 0 neutral, 1 earth, 2 fire, 3
        /// water and 4 air. Minus one when the effect hits with no element.
        /// </summary>
        public static int EffectElement(int effectId)
        {
            if (_effectElement == null)
            {
                var mapa = new Dictionary<int, int>();
                try
                {
                    using var conn = new SqliteConnection(WorldConnectionString);
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT Id, ElementId FROM Effects;";
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read()) mapa[rd.GetInt32(0)] = rd.IsDBNull(1) ? -1 : rd.GetInt32(1);
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[DatabaseManager] Could not read the effects' element: {ex.Message}");
                }
                _effectElement = mapa;
            }
            return _effectElement.TryGetValue(effectId, out int elemento) ? elemento : -1;
        }

        private static Dictionary<int, int>? _effectElement;

        /// <summary>The category of the effects that describe the weapon, not the character.</summary>
        private const int WeaponEffectCategory = Jondo.Unity.World.Combat.EffectSupport.WeaponCategory;

        // ─── The ones that MULTIPLY ────────────────────────────────────────────

        private static HashSet<int>? _multiplicadores;

        /// <summary>
        /// Whether an effect multiplies instead of adding.
        /// </summary>
        /// <remarks>
        /// They are recognised by their description, which has the shape "… x#1%": 1163 is "Daños sufridos
        /// x#1%" (damage taken) and 1159 "Curas recibidas x#1%" (heals received). Neither has a
        /// characteristic in the catalogue, because the client resolves them by their number, and that is why
        /// they do not fit the engine's ordinary path.
        /// </remarks>
        public static bool EsMultiplicador(int effectId)
        {
            if (_multiplicadores == null)
            {
                var lista = new HashSet<int>();
                try
                {
                    using var conn = new SqliteConnection(WorldConnectionString);
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = "SELECT Id FROM Effects WHERE Description LIKE '% x#1%';";
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read()) lista.Add(rd.GetInt32(0));
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[DatabaseManager] Could not read the multipliers: {ex.Message}");
                }
                _multiplicadores = lista;
            }
            return _multiplicadores.Contains(effectId);
        }

        private static void LoadEffectCatalogue()
        {
            if (_effectMeta != null) return;
            var meta = new Dictionary<int, (int, int)>();
            try
            {
                using var conn = new SqliteConnection(WorldConnectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Id, Characteristic, Category, Description FROM Effects " +
                                  "WHERE Characteristic > 0;";
                using var rd = cmd.ExecuteReader();
                while (rd.Read())
                {
                    int category = rd.IsDBNull(2) ? 0 : rd.GetInt32(2);
                    if (category == WeaponEffectCategory) continue;

                    string description = rd.IsDBNull(3) ? "" : rd.GetString(3);
                    // The minus is the description's first character, or right after its name:
                    // "Tamaño: -#1%" (2871) is the one row of both catalogues written so, and
                    // read as a plus its "-35 %" counted as +35 on the size (140).
                    int sign = description.TrimStart().StartsWith("-") || description.Contains(": -#1") ? -1 : 1;
                    int characteristic = rd.GetInt32(1);
                    // A resistance in percent to spells, weapons, melee or range LOWERS the
                    // multiplier the fighter takes damage by (DamagePercentages).
                    if (Managers.DamagePercentages.IsTaken(characteristic)) sign = -sign;
                    meta[rd.GetInt32(0)] = (characteristic, sign);
                }
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[DatabaseManager] Could not read the effects catalogue: {ex.Message}");
            }
            _effectMeta = meta;
        }

        private static int GetEffectCharacteristic(int effectId)
        {
            if (_effectCharacteristics == null)
            {
                var map = new Dictionary<int, int>();
                try
                {
                    using var conn = new SqliteConnection(WorldConnectionString);
                    conn.Open();
                    using var cmd = conn.CreateCommand();
                    // No filtering by UseInFight: that column is 0 for exactly the effects we care
                    // about (1079, which removes AP, and 116, which removes range) and only 31
                    // rows in the whole table have it set to 1, so it does not mean "used in
                    // combat". With the filter in place, Frozen Arrow never took the 2 AP away.
                    cmd.CommandText = "SELECT Id, Characteristic FROM Effects WHERE Characteristic > 0;";
                    using var rd = cmd.ExecuteReader();
                    while (rd.Read()) map[rd.GetInt32(0)] = rd.IsDBNull(1) ? 0 : rd.GetInt32(1);
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[DatabaseManager] Could not load the Effects table: {ex.Message}");
                }
                _effectCharacteristics = map;
            }
            return _effectCharacteristics.TryGetValue(effectId, out int c) ? c : 0;
        }

        /// <summary>«#1 a #2 de daños del mejor elemento», a weapon damage line like 96 to 100.</summary>
        private const int BestElementDamage = 2822;

        /// <summary>«#1 a #2 de daños del peor elemento».</summary>
        private const int WorstElementDamage = 2832;

        /// <summary>«#1 a #2 de robo del mejor elemento»: Tijeras del destino's hit.</summary>
        private const int BestElementSteal = 2828;

        internal static bool IsWeaponDamageEffect(int effect)
            => effect is >= 91 and <= 100 or BestElementDamage or WorstElementDamage or BestElementSteal;

        /// <summary>
        /// The equipped weapon, expressed as if it were a spell, so that a weapon hit goes down
        /// the same path as a regular cast.
        ///
        /// AP cost and range come from the item template; damage comes from the effects rolled on
        /// that particular instance. Effects 91-95 (steal) and 96-100 (damage) carry their element
        /// in the client's own effect table, so no hand-written mapping is needed.
        /// </summary>
        public static SpellCombatData? GetEquippedWeaponAsSpell(long characterId)
        {
            const int WeaponSlot = 1;
            var weapon = LoadInventory(characterId).FirstOrDefault(i => i.Position == WeaponSlot);
            return weapon == null ? null : WeaponFromTemplate(weapon.ItemId, weapon.RawEffects);
        }

        /// <summary>
        /// A weapon as a spell, out of its template and the effects one instance of it rolled:
        /// what <see cref="GetEquippedWeaponAsSpell"/> reads for the hand, and what every weapon of
        /// the catalogue is checked through (WeaponCatalogueTests). Null when the template is not a
        /// weapon or carries nothing a hit does.
        /// </summary>
        internal static SpellCombatData? WeaponFromTemplate(int templateId, string? rawEffects)
            => WeaponFromEffects(templateId, Managers.Equipment.ParseEffects(rawEffects));

        internal static SpellCombatData? WeaponFromEffects(int templateId, IReadOnlyList<Managers.Equipment.ItemEffect> effects)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Data, Type FROM ItemTemplates WHERE Id = $id;";
            cmd.Parameters.AddWithValue("$id", templateId);
            string? json = null;
            int weaponType = 0;
            using (var template = cmd.ExecuteReader())
            {
                if (template.Read())
                {
                    json = template.IsDBNull(0) ? null : template.GetString(0);
                    weaponType = template.IsDBNull(1) ? 0 : template.GetInt32(1);
                }
            }
            if (string.IsNullOrEmpty(json)) return null;

            var data = new SpellCombatData
            {
                SpellId = 0,
                SpellLevelId = 0,
                APCost = 3,
                MinRange = 1,
                MaxRange = 1,
                BaseDamageMin = 0,
                BaseDamageMax = 0,
                NeedsLineOfSight = true,
                WeaponType = weaponType,
            };

            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.TryGetProperty("apCost", out var ap)) data.APCost = ap.GetInt32();
                if (root.TryGetProperty("minRange", out var mr)) data.MinRange = mr.GetInt32();
                if (root.TryGetProperty("range", out var r)) data.MaxRange = r.GetInt32();
                if (root.TryGetProperty("criticalHitProbability", out var cp)) data.CriticalHitProbability = cp.GetInt32();
                if (root.TryGetProperty("criticalHitBonus", out var cb)) data.CriticalHitBonus = cb.GetInt32();
                if (root.TryGetProperty("maxCastPerTurn", out var pt)) data.MaxCastPerTurn = pt.GetInt32();
                if (root.TryGetProperty("castInLine", out var line)) data.CastInLine = line.GetInt32() != 0;
                if (root.TryGetProperty("castInDiagonal", out var diagonal)) data.CastInDiagonal = diagonal.GetInt32() != 0;
                if (root.TryGetProperty("castTestLos", out var los)) data.NeedsLineOfSight = los.GetInt32() != 0;
            }
            catch { }

            // The damage of the weapon he wears.
            //
            // CAREFUL WITH WHERE IT COMES FROM. In the stored instance, a damage effect is
            // «[96, 0, 9, 13]»: 96 is the effect, 0 is the VALUE -- which for damage goes empty --
            // and 9 and 13 are the DICE, which is where the real damage is.
            //
            // This read weapon.Effects, which is an effect→value dictionary and so has already lost
            // the dice along the way. With the value at zero, the condition «kv.Value <= 0» discarded
            // ALL the damage effects, the weapon was left with zero, and GolpeDelArma returned an
            // empty list: that is why attacking with the sword came out as a punch.
            //
            // Both the live equipment and the parsed RawEffects preserve the dice.
            //
            // And ALL the lines are kept, not only the one doing most damage. There used to be an
            // «if (maximo <= data.BaseDamageMax) continue;» that kept the largest and threw away the
            // others, so a three-line weapon hit only once. Cangrancio's Lanzapinza has
            // [[96,0,9,13],[96,0,9,13],[91,0,27,33]] and only the last survived: ONE figure came
            // out in the chat where three should have.
            //
            // The real server sends one hit per line, each with ITS effect number: the critical
            // Cocobur sends three (2822, 91, 93), the Lavacha two (97, 92) and the Claws two (96, 94).
            //
            // The loose fields -- Element, BaseDamageMin and BaseDamageMax -- are still filled with
            // the biggest line, because they are the ones the AI looks at to estimate damage and the
            // largest is fine for that.
            foreach (var efecto in effects)
            {
                // 91 to 100, and the best and worst element's damage, which Cocobur, Garra de
                // Gargandias and Fervor de Amayiro hit with: left out, they had no damage at all.
                bool deDano = IsWeaponDamageEffect(efecto.Effect);

                // The rest of what the weapon does on a hit -- the catalogue's weapon category: its
                // AP or MP taken (101, 127), its MP stolen (77), its push or pull (5, 6), its heal
                // (108), its step forward (1042). 116 of the 767 weapons carry one, and none of them
                // did anything: the Kaiser's "-1 a -2 PA" took nobody's.
                if (!deDano)
                {
                    if (EffectFamily(efecto.Effect).Category == WeaponDamageCategory)
                    {
                        int desde = (int)(efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value);
                        int hasta = (int)(efecto.DiceSide != 0 ? efecto.DiceSide : desde);
                        if (desde > 0 || hasta > 0) data.WeaponSideLines.Add((efecto.Effect, desde, Math.Max(desde, hasta)));
                    }
                    continue;
                }

                int minimo = (int)(efecto.DiceNum != 0 ? efecto.DiceNum : efecto.Value);
                int maximo = (int)(efecto.DiceSide != 0 ? efecto.DiceSide : minimo);
                if (minimo <= 0 && maximo <= 0) continue;
                if (maximo < minimo) maximo = minimo;

                var elemCmd = connection.CreateCommand();
                elemCmd.CommandText = "SELECT ElementId FROM Effects WHERE Id = $id;";
                elemCmd.Parameters.AddWithValue("$id", efecto.Effect);
                object? elem = elemCmd.ExecuteScalar();
                if (elem == null || elem == DBNull.Value) continue;

                int elemento = Convert.ToInt32(elem);
                data.WeaponLines.Add((efecto.Effect, elemento, minimo, maximo));

                if (maximo <= data.BaseDamageMax) continue;
                data.Element = elemento;
                data.BaseDamageMin = minimo;
                data.BaseDamageMax = maximo;
            }

            // A weapon that only heals or only takes points is a weapon still: read as the bare
            // hand, its hit was a punch and its lines did nothing.
            return data.BaseDamageMin > 0 || data.WeaponSideLines.Count > 0 ? data : null;
        }

        /// <summary>
        /// The spells the character has available at its level.
        ///
        /// SpellVariants.SpellIdsJson comes INTERLEAVED: base spell, its variant, base spell, its
        /// variant... (checked against the localized spell names, which alternate between a base
        /// arrow spell and its variant). We keep the even indices and filter by each spell's
        /// minimum level.
        ///
        /// Both the combat jvn and the roleplay shortcut bar use this, so the player sees the
        /// same list in either place.
        /// </summary>
        public static List<int> GetPlayerAvailableSpells(int breedId, int level)
        {
            return GetBreedSpellIds(breedId)
                .Where((_, index) => index % 2 == 0)
                .Where(id => GetSpellMinPlayerLevel(id) <= level)
                .ToList();
        }

        /// <summary>
        /// A monster's «souls»: its named capture stone or a quest-specific soul item, and
        /// the criterion it is given under (MonsterTemplates.Data → souls[]). Of the 409 monsters
        /// that have one, 103 carry a criterion -- the plants of «Plantas contra mediomuertos»
        /// (1951): «Alma capturada: Girasol salvaje» (34209) under «Qa=1951&amp;Qo&gt;13679&amp;...».
        /// An empty criterion comes back empty, for the caller to decide on.
        /// </summary>
        public static List<(int ObjectId, string Criterion)> GetMonsterSouls(int monsterId)
        {
            return MonsterCatalogue.Current.Find(monsterId)?.Souls.ToList() ?? [];
        }

        /// <summary>
        /// A fresh loot table for the grade. Leave receiver criteria to PlayerCriteria;
        /// a database reader does not know the player.
        /// </summary>
        public static List<MonsterDrop> GetMonsterDrops(int monsterId, int gradeIndex)
        {
            var drops = new List<MonsterDrop>();
            if (MonsterCatalogue.Current.Find(monsterId) is not { } template) return drops;
            foreach (var row in template.Drops)
            {
                if (row.Criterion == null) continue;
                double pct = row.Criterion.Length > 0 && AlmanaxActivityLoot.IsGuaranteed(monsterId, row.ObjectId)
                    ? 100 : row.Percent(gradeIndex);
                if (pct > 0)
                    drops.Add(new MonsterDrop { ObjectId = row.ObjectId, PercentDrop = pct,
                        ReceiverCriterion = row.Criterion, NoProspecting = row.NoProspecting });
            }
            return drops;
        }

        /// <summary>
        /// A drop row's chance for one grade (0-based), in either shape the client writes it.
        /// </summary>
        /// <remarks>
        /// 3.6.10.10 writes one key per grade, <c>percentDropForGrade1..5</c>, and a grade past the
        /// fifth reuses the fifth. 3.8.2.5 writes a single <c>percentDropsForGrades</c> array with
        /// a value per grade -- 5 for most rows, up to 20, never fewer than the monster's grades
        /// (772 rows carry more) --, so the grade reads its own entry; one past the end reuses the
        /// last, as on 3.6. La Source's monsters have six, and their sixth grade is the adventure
        /// one, which drops only its own items (8374's 34735 at 2 there, 0 at the other five).
        /// Twelve 3.8 rows still carry the old keys, which is why both are read.
        /// </remarks>
        internal static double DropPercentForGrade(System.Text.Json.JsonElement drop, int gradeIndex)
        {
            var chances = MonsterTemplate.Chances(drop);
            return chances[Math.Clamp(gradeIndex, 0, chances.Length - 1)];
        }

        /// <summary>
        /// The other loot table a monster has: the global one, the same for every grade.
        /// </summary>
        /// <remarks>
        /// A monster carries two lists and they are not the same thing. <c>drops</c> is its own,
        /// with a percentage per grade; <c>globalDrops</c> is what it hands out on top of that, one
        /// percentage for everyone, and it is where the seasonal and the RAID loot lives -- every
        /// one of the Abyss monsters carries its salt and its gems here and nothing at all in the
        /// other list, so a raid where nothing drops is a raid that never read this.
        ///
        /// Each row brings a criterion saying who may receive it, and it is left for the caller to
        /// answer rather than filtered here: the criterion asks where the player is standing and
        /// what raid he is in, and that is not something a database reader knows.
        ///
        /// MEASURED: 55 raid-resource rows across nine monsters, all of them with min and max
        /// alike and none of them with a criterion, so the two ends are the same number and the
        /// minimum is what goes out. Where the two ends differ -- the anomaly fragment, at 1 to
        /// 20 -- the row always carries a criterion we cannot satisfy, so nothing is decided here
        /// on a guess.
        /// </remarks>
        public static List<MonsterDrop> GetMonsterGlobalDrops(int monsterId)
        {
            var drops = new List<MonsterDrop>();
            if (MonsterCatalogue.Current.Find(monsterId) is not { } template) return drops;
            foreach (var row in template.GlobalDrops)
                drops.Add(new MonsterDrop { ObjectId = row.ObjectId, PercentDrop = row.Percent, ReceiverCriterion = row.Criterion });
            return drops;
        }

        /// <summary>
        /// Stores a profession's experience for an account on a server and returns the
        /// authoritative stored value. Normal gains pass <paramref name="allowDecrease"/> = false
        /// so concurrent updates on the same account never regress progress.
        /// </summary>
        public static long SaveJobExperience(long accountId, int serverId, int jobId, long experience, bool allowDecrease = false)
        {
            if (accountId <= 0) return experience;
            if (serverId <= 0) serverId = DefaultServerId;
            try
            {
                EnsureProgressionTables();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = allowDecrease
                    ? @"
                        INSERT INTO AccountJobs (AccountId, ServerId, JobId, Experience)
                        VALUES ($a, $s, $j, $e)
                        ON CONFLICT(AccountId, ServerId, JobId) DO UPDATE SET Experience = $e
                        RETURNING Experience;"
                    : @"
                        INSERT INTO AccountJobs (AccountId, ServerId, JobId, Experience)
                        VALUES ($a, $s, $j, $e)
                        ON CONFLICT(AccountId, ServerId, JobId) DO UPDATE SET Experience = MAX(AccountJobs.Experience, $e)
                        RETURNING Experience;";
                command.Parameters.AddWithValue("$a", accountId);
                command.Parameters.AddWithValue("$s", serverId);
                command.Parameters.AddWithValue("$j", jobId);
                command.Parameters.AddWithValue("$e", experience);
                return command.ExecuteScalar() is long saved ? saved : experience;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not save job {jobId}: {ex.Message}");
                return experience;
            }
        }

        /// <summary>A character's dream, as JSON, over the one it had.</summary>
        public static void SaveDream(long characterId, string json)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterDreams (CharacterId, Json, UpdatedAt) VALUES ($c, $j, $t)
                    ON CONFLICT(CharacterId) DO UPDATE SET Json = $j, UpdatedAt = $t;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$j", json);
                command.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not save the dream of {characterId}: {ex.Message}");
            }
        }

        /// <summary>A character's dream, over: won, or lost with no arena left.</summary>
        public static void DeleteDream(long characterId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM CharacterDreams WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not delete the dream of {characterId}: {ex.Message}");
            }
        }

        /// <summary>A character's dream as JSON, or null when it has none.</summary>
        public static string? LoadDream(long characterId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Json FROM CharacterDreams WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                return command.ExecuteScalar() as string;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the dream of {characterId}: {ex.Message}");
                return null;
            }
        }

        /// <summary>One job's artisan settings, written as they change.</summary>
        public static void SaveCrafterSetting(long characterId, int jobId, Handlers.ArtisanHandler.Setting setting)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterCrafterSettings (CharacterId, JobId, MinLevel, Free, Listed)
                    VALUES ($c, $j, $m, $f, $l)
                    ON CONFLICT(CharacterId, JobId) DO UPDATE SET MinLevel = $m, Free = $f, Listed = $l;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$j", jobId);
                command.Parameters.AddWithValue("$m", setting.MinLevel);
                command.Parameters.AddWithValue("$f", setting.Free ? 1 : 0);
                command.Parameters.AddWithValue("$l", setting.Listed ? 1 : 0);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not save the artisan settings of job {jobId}: {ex.Message}");
            }
        }

        /// <summary>A character's artisan settings, job by job.</summary>
        public static Dictionary<int, Handlers.ArtisanHandler.Setting> LoadCrafterSettings(long characterId)
        {
            var settings = new Dictionary<int, Handlers.ArtisanHandler.Setting>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT JobId, MinLevel, Free, Listed FROM CharacterCrafterSettings WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                    settings[reader.GetInt32(0)] = new Handlers.ArtisanHandler.Setting(
                        reader.GetInt32(1), reader.GetInt32(2) != 0, reader.GetInt32(3) != 0);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the artisan settings: {ex.Message}");
            }
            return settings;
        }

        /// <summary>One quest's progress as the database holds it.</summary>
        public readonly struct QuestRow
        {
            public QuestRow(int questId, int stepId, string objectives, bool completed, long completedAt = 0)
            {
                QuestId = questId;
                StepId = stepId;
                Objectives = objectives;
                Completed = completed;
                CompletedAt = completedAt;
            }

            public int QuestId { get; }
            public int StepId { get; }

            /// <summary>The ticked objectives of the step in hand, comma separated.</summary>
            public string Objectives { get; }

            public bool Completed { get; }

            /// <summary>When it was last finished, in Unix seconds; 0 when not known.</summary>
            public long CompletedAt { get; }
        }

        /// <summary>
        /// Writes where a character has got to on one quest.
        /// </summary>
        /// <remarks>
        /// Write-through, called in the same breath as the in-memory change, the way
        /// <see cref="SaveJobExperience"/> is. There is no periodic autosave anywhere in this
        /// server and <c>SaveCurrentCharacter</c> only writes the Characters row, so anything that
        /// waits for logout is lost on a crash — and losing a quest people have spent an evening on
        /// is worse than losing a few kamas.
        /// </remarks>
        /// <summary>A quest taken out of a character's log.</summary>
        public static void DeleteQuestProgress(long characterId, int questId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId = $c AND QuestId = $q;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$q", questId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Quest {questId} could not be removed: {ex.Message}");
            }
        }

        public static void SaveQuestProgress(long characterId, QuestRow quest)
        {
            try
            {
                EnsureQuestCompletedAtColumn();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterQuests (CharacterId, QuestId, StepId, Objectives, Completed, CompletedAt)
                    VALUES ($c, $q, $s, $o, $d, $t)
                    ON CONFLICT(CharacterId, QuestId) DO UPDATE
                        SET StepId = $s, Objectives = $o, Completed = $d, CompletedAt = $t;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$q", quest.QuestId);
                command.Parameters.AddWithValue("$s", quest.StepId);
                command.Parameters.AddWithValue("$o", quest.Objectives ?? "");
                command.Parameters.AddWithValue("$d", quest.Completed ? 1 : 0);
                command.Parameters.AddWithValue("$t", quest.CompletedAt);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Quest {quest.QuestId} could not be saved: {ex.Message}");
            }
        }

        private static volatile bool _questCompletedAt;

        /// <summary>
        /// When each quest was last finished, which says when a daily or weekly one comes back: a
        /// column that bases from before it lack, added once.
        /// </summary>
        private static void EnsureQuestCompletedAtColumn()
        {
            if (_questCompletedAt) return;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using (var check = connection.CreateCommand())
                {
                    check.CommandText = "PRAGMA table_info(CharacterQuests);";
                    using var reader = check.ExecuteReader();
                    bool table = false;
                    while (reader.Read())
                    {
                        table = true;
                        if (string.Equals(reader.GetString(1), "CompletedAt", StringComparison.OrdinalIgnoreCase))
                        {
                            _questCompletedAt = true;
                            return;
                        }
                    }
                    if (!table) return;
                }
                using var add = connection.CreateCommand();
                add.CommandText = "ALTER TABLE CharacterQuests ADD COLUMN CompletedAt INTEGER NOT NULL DEFAULT 0;";
                add.ExecuteNonQuery();
                _questCompletedAt = true;
                Console.WriteLine("[SQLite] CompletedAt column added to CharacterQuests.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] CharacterQuests.CompletedAt could not be added: {ex.Message}");
            }
        }

        /// <summary>A character's quest log, for putting back on when they come in.</summary>
        public static List<QuestRow> LoadQuestProgress(long characterId)
        {
            var salida = new List<QuestRow>();
            try
            {
                EnsureQuestCompletedAtColumn();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT QuestId, StepId, Objectives, Completed, CompletedAt FROM CharacterQuests " +
                    "WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    salida.Add(new QuestRow(
                        reader.GetInt32(0),
                        reader.GetInt32(1),
                        reader.IsDBNull(2) ? "" : reader.GetString(2),
                        reader.GetInt32(3) != 0,
                        reader.IsDBNull(4) ? 0 : reader.GetInt64(4)));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the quests: {ex.Message}");
            }
            return salida;
        }

        private static volatile bool _progressionTables;

        /// <summary>
        /// The tables achievements and emotes keep, created if they are not there.
        /// </summary>
        /// <remarks>
        /// Its own method, and called by the readers and writers below as well as by
        /// <see cref="Initialize"/>, because a base fresh out of <c>datos/world.zip</c> has none of
        /// them: that is the schema the continuous integration tests against.
        ///
        /// CharacterAchievementCounters holds the tallies the achievement data counts and nothing
        /// else keeps: monsters beaten (EM), monsters beaten with a challenge won (Ef), subareas
        /// entered (Xs), items crafted (Xc) and the day of the last Almanax offering (Ax). Kind is
        /// the operator the achievement data uses, or a two-letter key of ours where it names none.
        ///
        /// CharacterEmotes holds the emotes a character has learned beyond the four every
        /// character starts with.
        /// </remarks>
        public static void EnsureProgressionTables()
        {
            if (_progressionTables) return;
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CharacterAchievements (
                        CharacterId INTEGER NOT NULL,
                        AchievementId INTEGER NOT NULL,
                        Claimed INTEGER NOT NULL DEFAULT 0,
                        Level INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, AchievementId)
                    );
                    CREATE TABLE IF NOT EXISTS CharacterAchievementCounters (
                        CharacterId INTEGER NOT NULL,
                        Kind TEXT NOT NULL,
                        Key INTEGER NOT NULL,
                        Count INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (CharacterId, Kind, Key)
                    );
                    CREATE TABLE IF NOT EXISTS CharacterEmotes (
                        CharacterId INTEGER NOT NULL,
                        EmoteId INTEGER NOT NULL,
                        PRIMARY KEY (CharacterId, EmoteId)
                    );
                    CREATE TABLE IF NOT EXISTS AccountJobs (
                        AccountId INTEGER NOT NULL,
                        ServerId INTEGER NOT NULL,
                        JobId INTEGER NOT NULL,
                        Experience INTEGER NOT NULL DEFAULT 0,
                        PRIMARY KEY (AccountId, ServerId, JobId)
                    );";
                command.ExecuteNonQuery();

                // Migration: the level the character had when he earned it, which his reward is
                // reckoned at (0 on the rows from before it was kept).
                try
                {
                    using var addLevel = connection.CreateCommand();
                    addLevel.CommandText = "ALTER TABLE CharacterAchievements ADD COLUMN Level INTEGER NOT NULL DEFAULT 0;";
                    addLevel.ExecuteNonQuery();
                }
                catch (SqliteException)
                {
                    // Already there.
                }

                _progressionTables = true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] The achievements and attitudes tables could not be created: {ex.Message}");
            }
        }

        /// <summary>A character's achievement tallies, by kind and key.</summary>
        public static Dictionary<(string Kind, long Key), long> LoadAchievementCounters(long characterId)
        {
            EnsureProgressionTables();
            var tallies = new Dictionary<(string, long), long>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT Kind, Key, Count FROM CharacterAchievementCounters WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) tallies[(reader.GetString(0), reader.GetInt64(1))] = reader.GetInt64(2);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the achievement counters: {ex.Message}");
            }
            return tallies;
        }

        /// <summary>Writes one tally as it now stands.</summary>
        public static void SaveAchievementCounter(long characterId, string kind, long key, long count)
        {
            EnsureProgressionTables();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterAchievementCounters (CharacterId, Kind, Key, Count)
                    VALUES ($c, $k, $key, $n)
                    ON CONFLICT(CharacterId, Kind, Key) DO UPDATE SET Count = $n;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$k", kind);
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$n", count);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Counter {kind}/{key} could not be saved: {ex.Message}");
            }
        }

        /// <summary>The emotes a character has learned, beyond the starting ones.</summary>
        public static HashSet<int> LoadEmotes(long characterId)
        {
            EnsureProgressionTables();
            var emotes = new HashSet<int>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT EmoteId FROM CharacterEmotes WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) emotes.Add(reader.GetInt32(0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the attitudes: {ex.Message}");
            }
            return emotes;
        }

        /// <summary>Writes down that a character has learned an emote; failure propagates before ownership is granted.</summary>
        public static void SaveEmote(long characterId, int emoteId)
        {
            EnsureProgressionTables();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterEmotes (CharacterId, EmoteId) VALUES ($c, $e)
                    ON CONFLICT(CharacterId, EmoteId) DO NOTHING;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$e", emoteId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Attitude {emoteId} could not be saved: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Writes down that a character has an achievement, and whether it was paid; with
        /// <paramref name="level"/>, the level he had when he earned it (kept when 0).
        /// </summary>
        public static void SaveAchievement(long characterId, int achievementId, bool claimed, int level = 0)
        {
            EnsureProgressionTables();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterAchievements (CharacterId, AchievementId, Claimed, Level)
                    VALUES ($c, $a, $d, $l)
                    ON CONFLICT(CharacterId, AchievementId) DO UPDATE SET Claimed = $d,
                        Level = CASE WHEN $l > 0 THEN $l ELSE Level END;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$a", achievementId);
                command.Parameters.AddWithValue("$d", claimed ? 1 : 0);
                command.Parameters.AddWithValue("$l", level);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Achievement {achievementId} could not be saved: {ex.Message}");
            }
        }

        /// <summary>A character's achievements: the id and whether the reward was taken.</summary>
        public static List<(int Achievement, bool Claimed)> LoadAchievements(long characterId)
        {
            EnsureProgressionTables();
            var salida = new List<(int, bool)>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT AchievementId, Claimed FROM CharacterAchievements WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) salida.Add((reader.GetInt32(0), reader.GetInt32(1) != 0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the achievements: {ex.Message}");
            }
            return salida;
        }

        /// <summary>
        /// The achievements of every character of an account: who did it, which, and whether it was
        /// paid. Achievements are the account's in Dofus 3: the list the client gets on entering
        /// names, entry by entry, the character of the account that achieved it.
        /// </summary>
        public static List<(long CharacterId, int Achievement, bool Claimed, int Level)> LoadAccountAchievements(long accountId)
        {
            EnsureProgressionTables();
            var all = new List<(long, int, bool, int)>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    SELECT a.CharacterId, a.AchievementId, a.Claimed, a.Level
                    FROM CharacterAchievements a JOIN Characters c ON c.Id = a.CharacterId
                    WHERE c.AccountId = $a
                    ORDER BY a.rowid;";
                command.Parameters.AddWithValue("$a", accountId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) all.Add((reader.GetInt64(0), reader.GetInt32(1), reader.GetInt32(2) != 0, reader.GetInt32(3)));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the account's achievements: {ex.Message}");
            }
            return all;
        }

        /// <summary>Every character's achievements at once: the character and the achievement.</summary>
        public static List<(long CharacterId, int Achievement)> LoadAllAchievements()
        {
            EnsureProgressionTables();
            var all = new List<(long, int)>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT CharacterId, AchievementId FROM CharacterAchievements;";
                using var reader = command.ExecuteReader();
                while (reader.Read()) all.Add((reader.GetInt64(0), reader.GetInt32(1)));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the achievements: {ex.Message}");
            }
            return all;
        }

        /// <summary>An account's shared professions on a server, to leave them in place on entering.</summary>
        public static Dictionary<int, long> LoadJobExperience(long accountId, int serverId)
        {
            var salida = new Dictionary<int, long>();
            if (accountId <= 0) return salida;
            if (serverId <= 0) serverId = DefaultServerId;
            try
            {
                EnsureProgressionTables();
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT JobId, Experience FROM AccountJobs WHERE AccountId = $a AND ServerId = $s;";
                command.Parameters.AddWithValue("$a", accountId);
                command.Parameters.AddWithValue("$s", serverId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) salida[reader.GetInt32(0)] = reader.GetInt64(1);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the jobs: {ex.Message}");
            }
            return salida;
        }

        /// <summary>
        /// The achievement challenges this character has already met, so as not to offer them again.
        ///
        /// Today it always returns empty, and that is correct: there is still nothing checking during the
        /// fight whether a challenge is met, so there is nobody to note anything for yet. The table already
        /// exists so that the day that check is in place only <see cref="MarkChallengeDone"/> has to be called.
        /// </summary>
        public static HashSet<int> LoadChallengesDone(long characterId)
        {
            var salida = new HashSet<int>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT ChallengeId FROM CharacterChallenges WHERE CharacterId = $c;";
                command.Parameters.AddWithValue("$c", characterId);
                using var reader = command.ExecuteReader();
                while (reader.Read()) salida.Add(reader.GetInt32(0));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the challenges met: {ex.Message}");
            }
            return salida;
        }

        /// <summary>Notes an achievement challenge as met. It will not be offered to him again.</summary>
        public static void MarkChallengeDone(long characterId, int challengeId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = @"
                    INSERT INTO CharacterChallenges (CharacterId, ChallengeId)
                    VALUES ($c, $r)
                    ON CONFLICT(CharacterId, ChallengeId) DO NOTHING;";
                command.Parameters.AddWithValue("$c", characterId);
                command.Parameters.AddWithValue("$r", challengeId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not note down challenge {challengeId}: {ex.Message}");
            }
        }

        /// <summary>
        /// The next free uid. One for the WHOLE server, and atomic.
        ///
        /// This fixed a bug that ate items. The uid is unique across the whole table -- there is a unique index
        /// and SaveInventoryItem does ON CONFLICT(Uid) DO UPDATE -- but it was handed out looking at ONE
        /// character's inventory: «the largest uid I have, plus one». With two new characters that gives 1 to
        /// both, and the second to loot does not add his item: he OVERWRITES the first one's. Checked on a copy
        /// of the database: Ana loots a feather and gets uid 1; Beto loots a seed, uid 1 comes out again, and
        /// the row becomes «Ana's character, Beto's item». Ana loses the feather and Beto gets nothing, and not
        /// a single error fires.
        ///
        /// The other two allocators there were -- NpcHandler and Lottery -- read MAX(Uid) from the database each
        /// time, which was correct but had its own race: two purchases at the same instant read the same
        /// maximum and return the same number. Now all three go through here, the database is asked ONCE and
        /// from then on it is a counter.
        ///
        /// The floor is in case the table is empty; if there is something, it carries on above whatever
        /// exists, whatever band it is in.
        /// </summary>
        private const long PrimerUidRepartido = 1_000_000_000L;

        /// <summary>
        /// The 3.6 client reduces the inventory uid to 32 bits. We also stay in the positive half so that no
        /// layer treating it as a signed int can change it.
        /// </summary>
        public const long MaxClientItemUid = int.MaxValue;

        private static long _ultimoUidRepartido;
        private static readonly object _candadoDelUid = new object();

        /// <summary>
        /// Puts the keyring in the bag of every character who does not have it.
        /// </summary>
        /// <remarks>
        /// New characters receive it with the adventurer's set. This is for those who already existed: without
        /// the keyring one gets into none of the 107 dungeons that accept it except by crafting its loose key,
        /// and that part of the game stayed closed to them.
        ///
        /// Idempotent on purpose: it looks at who does NOT have it before giving anything, so starting the
        /// server twice does not hand out two keyrings. And if somebody throws it away, the next start gives
        /// it back, which for a quest item that is not spent is the right thing.
        /// </remarks>
        private static void DarElManojoALosQueYaEstaban(SqliteConnection connection)
        {
            const int Manojo = Handlers.DungeonHandler.Keyring;

            try
            {
                var faltan = new List<long>();

                using (var buscar = connection.CreateCommand())
                {
                    buscar.CommandText =
                        "SELECT c.Id FROM Characters c WHERE NOT EXISTS " +
                        "(SELECT 1 FROM CharacterItems i WHERE i.CharacterId = c.Id AND i.Gid = $gid);";
                    buscar.Parameters.AddWithValue("$gid", Manojo);

                    using var reader = buscar.ExecuteReader();
                    while (reader.Read()) faltan.Add(reader.GetInt64(0));
                }

                if (faltan.Count == 0) return;

                string efectos = EffectsOfTemplate(connection, Manojo);

                foreach (long personaje in faltan)
                {
                    using var dar = connection.CreateCommand();
                    dar.CommandText = "INSERT INTO CharacterItems " +
                                      "(CharacterId, Uid, Gid, Quantity, Position, Effects) " +
                                      "VALUES ($id, $uid, $gid, 1, $pos, $e);";
                    dar.Parameters.AddWithValue("$id", personaje);
                    dar.Parameters.AddWithValue("$uid", NextItemUid());
                    dar.Parameters.AddWithValue("$gid", Manojo);
                    dar.Parameters.AddWithValue("$pos", Managers.Equipment.Bag);
                    dar.Parameters.AddWithValue("$e", efectos);
                    dar.ExecuteNonQuery();
                }

                Console.WriteLine($"[SQLite] Keyring handed out to {faltan.Count} character(s) " +
                                  "that did not have it.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not hand out the keyring: {ex.Message}");
            }
        }

        public static long NextItemUid()
        {
            if (System.Threading.Interlocked.Read(ref _ultimoUidRepartido) == 0)
            {
                lock (_candadoDelUid)
                {
                    if (_ultimoUidRepartido == 0)
                        _ultimoUidRepartido = Math.Max(MayorUidEnUso(), PrimerUidRepartido);
                }
            }

            long next = System.Threading.Interlocked.Increment(ref _ultimoUidRepartido);
            if (next > MaxClientItemUid)
                throw new InvalidOperationException("There are no item uids left that the client can take.");
            return next;
        }

        /// <summary>The largest uid written in the database. The regression guard uses it.</summary>
        public static long MayorUidGuardado() => MayorUidEnUso();

        /// <summary>
        /// Makes sure no uid handed out from now on is at or below <paramref name="highest"/>.
        /// </summary>
        /// <remarks>
        /// For the tables that keep items outside CharacterItems, the bank's first: the dispenser
        /// starts above the highest uid in CharacterItems and nothing else, so an item that went
        /// into the bank with the highest uid of all would have its number handed out again on the
        /// next start. Whoever owns such a table tells the dispenser its highest uid once.
        /// </remarks>
        public static void KeepUidsAbove(long highest)
        {
            if (highest <= 0) return;

            if (System.Threading.Interlocked.Read(ref _ultimoUidRepartido) == 0)
            {
                lock (_candadoDelUid)
                {
                    if (_ultimoUidRepartido == 0)
                        _ultimoUidRepartido = Math.Max(MayorUidEnUso(), PrimerUidRepartido);
                }
            }

            long seen;
            do
            {
                seen = System.Threading.Interlocked.Read(ref _ultimoUidRepartido);
                if (seen >= highest) return;
            }
            while (System.Threading.Interlocked.CompareExchange(ref _ultimoUidRepartido, highest, seen) != seen);
        }

        private static long MayorUidEnUso()
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT MAX(Uid) FROM CharacterItems " +
                                      "WHERE Uid > 0 AND Uid <= $max;";
                command.Parameters.AddWithValue("$max", MaxClientItemUid);
                long inventory = command.ExecuteScalar() is long max ? max : 0;
                // Deleted inventory keeps its UIDs reserved across restarts until it can be restored.
                return Math.Max(inventory, CharacterArchives.MaximumReservedUid(connection));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not read the highest uid in use: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The client's effect category for weapon damage: 96 to 100 and their kin.</summary>
        internal const int WeaponDamageCategory = 2;

        /// <summary>
        /// Gives back their range to the weapon damage lines stored as a lone number.
        /// </summary>
        /// <remarks>
        /// Items made from a template -- a command, a quest reward -- had every line rolled to its
        /// top, weapon damage included: the Arco de vueloceronte came out as "[97,15,0,0]" four
        /// times where its template says 11 to 15, and the client drew three of its lines as "0 de
        /// daños". Only a line the template gives a range is touched, and only while it has no dice,
        /// so it is done once and a fixed damage stays fixed. The bank and the storages hold items
        /// too, and are looked at when they exist.
        /// </remarks>
        private static void RepairWeaponDamageRanges(SqliteConnection connection)
        {
            try
            {
                var weaponDamage = new HashSet<int>();
                using (var read = connection.CreateCommand())
                {
                    read.CommandText = "SELECT Id FROM Effects WHERE Category = $category;";
                    read.Parameters.AddWithValue("$category", WeaponDamageCategory);
                    using var reader = read.ExecuteReader();
                    while (reader.Read()) weaponDamage.Add(reader.GetInt32(0));
                }
                if (weaponDamage.Count == 0) return;

                var ranges = new Dictionary<int, Dictionary<int, (long Min, long Max)>>();
                Dictionary<int, (long Min, long Max)> RangesOf(int gid)
                {
                    if (ranges.TryGetValue(gid, out var known)) return known;
                    var found = new Dictionary<int, (long Min, long Max)>();
                    foreach (var line in GetItemEffectsData(GetItemTemplatePossibleEffects(gid)))
                        if (weaponDamage.Contains(line.EffectId) && line.DiceSide > line.DiceNum)
                            found[line.EffectId] = (line.DiceNum, line.DiceSide);
                    return ranges[gid] = found;
                }

                int repaired = 0;
                foreach (var (table, key) in new[] { ("CharacterItems", "Id"), ("BankItems", "Uid"), ("StorageItems", "Uid") })
                {
                    using (var exists = connection.CreateCommand())
                    {
                        exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
                        exists.Parameters.AddWithValue("$name", table);
                        if (exists.ExecuteScalar() == null) continue;
                    }

                    var broken = new List<(long Key, int Gid, string Old, string New)>();
                    using (var read = connection.CreateCommand())
                    {
                        read.CommandText = $"SELECT {key}, Gid, Effects FROM {table} WHERE Effects IS NOT NULL;";
                        using var reader = read.ExecuteReader();
                        while (reader.Read())
                        {
                            int gid = reader.GetInt32(1);
                            string old = reader.GetString(2);
                            if (!weaponDamage.Any(e => old.Contains("[" + e + ","))) continue;
                            string repairedEffects = WithWeaponDamageRanges(old, RangesOf(gid));
                            if (repairedEffects != null) broken.Add((reader.GetInt64(0), gid, old, repairedEffects));
                        }
                    }
                    if (broken.Count == 0) continue;

                    using var transaction = connection.BeginTransaction();
                    foreach (var row in broken)
                    {
                        using var update = connection.CreateCommand();
                        update.Transaction = transaction;
                        update.CommandText = $"UPDATE {table} SET Effects = $new " +
                                             $"WHERE {key} = $key AND Gid = $gid AND Effects = $old;";
                        update.Parameters.AddWithValue("$new", row.New);
                        update.Parameters.AddWithValue("$key", row.Key);
                        update.Parameters.AddWithValue("$gid", row.Gid);
                        update.Parameters.AddWithValue("$old", row.Old);
                        repaired += update.ExecuteNonQuery();
                    }
                    transaction.Commit();
                }

                if (repaired > 0)
                    Console.WriteLine($"[SQLite] {repaired} item(s) with weapon damage stored as a lone number, given back their range.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not repair the weapon damage ranges: {ex.Message}");
            }
        }

        /// <summary>
        /// An item's stored effects with every weapon damage line that is a lone number and has a
        /// range in <paramref name="templateRanges"/> written back as that range; null when there is
        /// nothing to change. Every other line goes through as it was written.
        /// </summary>
        internal static string WithWeaponDamageRanges(string effects,
                                                      IReadOnlyDictionary<int, (long Min, long Max)> templateRanges)
        {
            if (string.IsNullOrEmpty(effects) || templateRanges == null || templateRanges.Count == 0) return null;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(effects);
                if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array) return null;

                var lines = new List<string>();
                bool changed = false;
                foreach (var entry in doc.RootElement.EnumerateArray())
                {
                    if (IsALoneWeaponDamage(entry, templateRanges, out int effect, out var range))
                    {
                        lines.Add($"[{effect},0,{range.Min},{range.Max}]");
                        changed = true;
                        continue;
                    }
                    lines.Add(entry.GetRawText());
                }
                return changed ? "[" + string.Join(",", lines) + "]" : null;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }

        private static bool IsALoneWeaponDamage(System.Text.Json.JsonElement entry,
                                                IReadOnlyDictionary<int, (long Min, long Max)> templateRanges,
                                                out int effect, out (long Min, long Max) range)
        {
            effect = 0;
            range = default;
            if (entry.ValueKind != System.Text.Json.JsonValueKind.Array || entry.GetArrayLength() < 2) return false;
            if (!entry[0].TryGetInt32(out effect) || !templateRanges.TryGetValue(effect, out range)) return false;
            if (!entry[1].TryGetInt64(out long value) || value == 0) return false;
            for (int i = 2; i < Math.Min(4, entry.GetArrayLength()); i++)
                if (!entry[i].TryGetInt64(out long dice) || dice != 0) return false;
            return true;
        }

        /// <summary>
        /// Fixes the uids that came from `characterId * 1000` and do not fit in the 32 bits the client keeps.
        ///
        /// Measured on our own database: 10 of 1,777 items were like that, all from the three characters whose
        /// id goes over two million. Item 13,825,560,000 reached the client as 940,658,112 -- which is the same
        /// number cut to 32 bits -- and on sending it back to equip it the server did not recognise it. The
        /// sheet was left without that piece's effects and the log said «not one of ours».
        ///
        /// And it was not only the past: since NextItemUid started at the largest uid of the table, with a
        /// 13,825,560,013 written the next item the server made -- a loot, a purchase, the haven bag -- was born
        /// already broken. That is why the largest uid query is now bounded to the client's range.
        ///
        /// The row changes neither owner, nor template, nor place, nor effects: the only thing changed is the
        /// number it travels with.
        /// </summary>
        private static void RepairClientItemUids(SqliteConnection connection)
        {
            var invalidRows = new List<(long Id, long CharacterId)>();
            var find = connection.CreateCommand();
            find.CommandText = "SELECT Id, CharacterId FROM CharacterItems " +
                               "WHERE Uid <= 0 OR Uid > $max ORDER BY Id;";
            find.Parameters.AddWithValue("$max", MaxClientItemUid);
            using (var reader = find.ExecuteReader())
            {
                while (reader.Read()) invalidRows.Add((reader.GetInt64(0), reader.GetInt64(1)));
            }

            if (invalidRows.Count == 0) return;

            var highest = connection.CreateCommand();
            highest.CommandText = "SELECT MAX(Uid) FROM CharacterItems " +
                                  "WHERE Uid > 0 AND Uid <= $max;";
            highest.Parameters.AddWithValue("$max", MaxClientItemUid);
            long next = highest.ExecuteScalar() is long used
                ? Math.Max(used, PrimerUidRepartido)
                : PrimerUidRepartido;

            if (next + invalidRows.Count > MaxClientItemUid)
                throw new InvalidOperationException(
                    "There are no free 32-bit uids left to repair CharacterItems.");

            using var transaction = connection.BeginTransaction();
            foreach (var row in invalidRows)
            {
                var update = connection.CreateCommand();
                update.Transaction = transaction;
                // The CharacterId stays in the filter even though the Id is already unique: that way
                // every inventory write keeps the ownership condition the guard checks at start-up, and
                // nobody who copies this query later can forget it.
                update.CommandText = "UPDATE CharacterItems SET Uid = $uid " +
                                     "WHERE Id = $id AND CharacterId = $character;";
                update.Parameters.AddWithValue("$uid", ++next);
                update.Parameters.AddWithValue("$id", row.Id);
                update.Parameters.AddWithValue("$character", row.CharacterId);
                update.ExecuteNonQuery();
            }
            transaction.Commit();

            // If the allocator had already been queried, it has to carry on behind the numbers this
            // repair has just used.
            System.Threading.Interlocked.Exchange(ref _ultimoUidRepartido, next);
            Console.WriteLine($"[SQLite] {invalidRows.Count} item uids that did not fit in 32 bits, repaired.");
        }

        /// <summary>
        /// How many items are written with a uid the client cannot give back whole.
        ///
        /// The regression guard uses it. It always has to be zero: the ones there were got fixed by
        /// <see cref="RepairClientItemUids"/> at start-up, and new ones come from <see cref="NextItemUid"/>,
        /// which does not hand out above the cap. If this grows, somebody is writing uids on his own.
        /// </summary>
        public static int ObjetosConUidFueraDelCliente()
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT COUNT(*) FROM CharacterItems " +
                                      "WHERE Uid <= 0 OR Uid > $max;";
                command.Parameters.AddWithValue("$max", MaxClientItemUid);
                return Convert.ToInt32(command.ExecuteScalar());
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[SQLite] Could not count the out-of-range uids: {ex.Message}");
                return 0;
            }
        }

        /// <summary>
        /// Several items at once, reading the inventory ONCE.
        ///
        /// AddItemToInventory loads the whole inventory to know whether you already have one of those and stack
        /// it. That is fine for a loose item, but a fight's loot calls once per different item, so a fight that
        /// drops five things loaded the complete inventory five times -- 1,737 rows on the capture's account --
        /// right at the moment the player is waiting for the reward screen.
        /// </summary>
        public static List<PlayerItem> AddItemsToInventory(long characterId,
                                                           IReadOnlyDictionary<int, int> items)
        {
            var tocados = new List<PlayerItem>();
            if (items == null || items.Count == 0) return tocados;

            var inventory = LoadInventory(characterId);

            foreach (var kv in items)
            {
                var existing = inventory.FirstOrDefault(i => i.ItemId == kv.Key && i.Position == 63);
                if (existing != null)
                {
                    existing.Quantity += kv.Value;
                    SaveInventoryItem(characterId, existing);
                    tocados.Add(existing);
                    continue;
                }

                // A new stack is INSERTED, not saved: SaveInventoryItem's ON CONFLICT on a uid that
                // is another character's writes nothing and says nothing, and the client was then
                // told about an item that was not there (InsertNewCharacterItem).
                long uid = InsertNewCharacterItem(characterId, kv.Key, kv.Value, 63, "[]");
                if (uid == 0)
                {
                    Console.WriteLine($"[SQLite] Item {kv.Key} x{kv.Value} could not be put in the inventory of {characterId}.");
                    continue;
                }
                var nuevo = new PlayerItem
                {
                    Uid = uid,
                    ItemId = kv.Key,
                    Quantity = kv.Value,
                    Position = 63
                };

                // To the list in memory as well: if the same loot brings the same item twice -- it does
                // not happen today, but the dictionary does not prevent it -- the second has to stack on
                // the first and not create another row.
                inventory.Add(nuevo);
                tocados.Add(nuevo);
            }

            // They are returned with the uid and the quantity THAT IS LEFT, which is what is needed
            // to tell the client they have dropped: without the uid the notice cannot be built, and
            // without it the item stays invisible until the next login.
            return tocados;
        }

        /// <summary>
        /// A worn item into the bag as a piece of its own, with the effects given: it never stacks,
        /// because two pieces of the same hat roll differently.
        /// </summary>
        public static PlayerItem AddPieceToInventory(long characterId, int gid, string effects)
        {
            long uid = InsertNewCharacterItem(characterId, gid, 1, 63, effects);
            if (uid == 0) return null;
            return new PlayerItem { Uid = uid, ItemId = gid, Quantity = 1, Position = 63, RawEffects = effects };
        }

        /// <summary>
        /// Puts an item into the inventory. If one of the same kind is already loose in the bag,
        /// it adds to that stack instead of creating another entry. Returns the resulting item.
        /// </summary>
        public static PlayerItem AddItemToInventory(long characterId, int itemGid, int quantity)
        {
            var inventory = LoadInventory(characterId);
            var existing = inventory.FirstOrDefault(i => i.ItemId == itemGid && i.Position == 63);

            if (existing != null)
            {
                existing.Quantity += quantity;
                SaveInventoryItem(characterId, existing);
                return existing;
            }

            var item = new PlayerItem
            {
                Uid = NextItemUid(),
                ItemId = itemGid,
                Quantity = quantity,
                Position = 63
            };
            SaveInventoryItem(characterId, item);
            return item;
        }

        /// <summary>
        /// What a spell does at a grade: cost, range, damage, effects.
        ///
        /// It is kept per (spell, grade), as SpellEffects already did. The SpellLevels table does not change
        /// while the server is up, and this is asked MANY times: every time a monster decides what to cast it
        /// walks all its spells, and each pass opened a SQLite connection and parsed two JSONs -- the normal one
        /// and the critical one -- to get exactly the same again.
        ///
        /// The null is kept too: a spell that is not in the table will not appear later either, and without
        /// that the bad case -- the one asked most often -- kept going to the database on every turn.
        ///
        /// CAREFUL: what comes out of here is shared by everybody, so it is NOT TOUCHED. The four places that
        /// use it only read, and there is a guard (SecurityGuardTests) that fires if somebody starts writing to
        /// the returned object: changing one's cost would change it for everybody, in every fight at once, and
        /// that would give no error anywhere.
        /// </summary>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<(int, int), SpellCombatData?> _hechizoPorGrado
            = new System.Collections.Concurrent.ConcurrentDictionary<(int, int), SpellCombatData?>();

        public static SpellCombatData? GetSpellCombatData(int spellId, int grade = 1)
        {
            if (_hechizoPorGrado.TryGetValue((spellId, grade), out var guardado)) return guardado;

            var leido = LeerHechizoDeLaBase(spellId, grade);
            _hechizoPorGrado[(spellId, grade)] = leido;
            return leido;
        }

        private static SpellCombatData? LeerHechizoDeLaBase(int spellId, int grade)
        {
            using var connection = new SqliteConnection(WorldConnectionString);
            connection.Open();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT Id, APCost, MinRange, MaxRange, EffectsJson, CastTestLos, CastInLine, MaxCastPerTurn, MaxCastPerTarget, CriticalHitProbability, CriticalEffectsJson FROM SpellLevels WHERE SpellId = $sid AND Grade = $g LIMIT 1;";
            cmd.Parameters.AddWithValue("$sid", spellId);
            cmd.Parameters.AddWithValue("$g", grade);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read())
            {
                // Fallback: try grade 1
                cmd.Parameters["$g"].Value = 1;
                reader.Close();
                using var reader2 = cmd.ExecuteReader();
                if (!reader2.Read()) return null;
                return ParseSpellCombatData(reader2);
            }
            return ParseSpellCombatData(reader);
        }

        private static SpellCombatData ParseSpellCombatData(SqliteDataReader reader)
        {
            var data = new SpellCombatData
            {
                SpellLevelId = reader.GetInt32(0),
                APCost = reader.GetInt32(1),
                MinRange = reader.GetInt32(2),
                MaxRange = reader.GetInt32(3),
                NeedsLineOfSight = reader.IsDBNull(5) || reader.GetInt32(5) == 1,
                CastInLine = !reader.IsDBNull(6) && reader.GetInt32(6) == 1,
                MaxCastPerTurn = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                MaxCastPerTarget = reader.IsDBNull(8) ? 0 : reader.GetInt32(8),
                CriticalHitProbability = reader.IsDBNull(9) ? 0 : reader.GetInt32(9)
            };

            // Critical hit damage. It comes in its own effect list: Frozen Arrow does 12-14 water
            // normally and 15-17 on a critical, with the same -2 AP.
            try
            {
                string critJson = reader.IsDBNull(10) ? "" : reader.GetString(10);
                if (!string.IsNullOrEmpty(critJson))
                {
                    using var critDoc = System.Text.Json.JsonDocument.Parse(critJson);
                    if (critDoc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                    {
                        foreach (var e in critDoc.RootElement.EnumerateArray())
                        {
                            int eid = e.TryGetProperty("effectId", out var ce) ? ce.GetInt32() : 0;
                            if (eid < 96 || eid > 100) continue;
                            data.CriticalDamageMin = e.TryGetProperty("diceNum", out var cdn) ? cdn.GetInt32() : 0;
                            data.CriticalDamageMax = e.TryGetProperty("diceSide", out var cds) ? cds.GetInt32() : 0;
                            break;
                        }
                    }
                }
            }
            catch { }

            string effectsJson = reader.IsDBNull(4) ? "[]" : reader.GetString(4);
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(effectsJson);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var e in doc.RootElement.EnumerateArray())
                    {
                        int effectId = e.TryGetProperty("effectId", out var eid) ? eid.GetInt32() : 0;
                        // effectIds 96-100 are damage effects (96=Water, 97=Earth, 98=Air, 99=Fire, 100=Neutral),
                        // and 91-95 the same as life steals (91=Water ... 95=Neutral). Left out, a steal
                        // was weighed at the class's default 5 to 10: the Kralamoure's Primary Tentacle
                        // never cast its 900 of air steal on the summon in its reach. A die with no
                        // side is its number: 900, not an average of 900 and nothing.
                        if (effectId >= 91 && effectId <= 100)
                        {
                            data.BaseDamageMin = e.TryGetProperty("diceNum", out var dn) ? dn.GetInt32() : 5;
                            data.BaseDamageMax = e.TryGetProperty("diceSide", out var ds) && ds.GetInt32() != 0
                                ? ds.GetInt32() : data.BaseDamageMin;

                            // The element is given by the effect itself (effectElement). It is the
                            // same number the client expects in the damage packet: spell 13425
                            // carries effectElement=2 and the official capture sends f25.f1=2.
                            // The switch on effectId is only used when the field is missing.
                            data.Element = e.TryGetProperty("effectElement", out var ee)
                                ? ee.GetInt32()
                                : effectId switch
                                {
                                    91 or 96 => 3,  // Water
                                    92 or 97 => 1,  // Earth
                                    93 or 98 => 4,  // Air
                                    94 or 99 => 2,  // Fire
                                    _ => 0,         // Neutral
                                };
                            continue; // keep going: a spell can deal damage and push as well
                        }

                        int dice = e.TryGetProperty("diceNum", out var dnum) ? dnum.GetInt32() : 0;
                        int dur = e.TryGetProperty("duration", out var dur0) ? dur0.GetInt32() : 0;

                        // 5 = push, 6 = pull; the number of cells travels in diceNum.
                        // Repelling Arrow (32426) is 98 (air 15-17) + 5 (push of 2).
                        if (effectId == 5 || effectId == 6)
                        {
                            if (dice > 0) data.PushDistance = effectId == 5 ? dice : -dice;
                            continue;
                        }

                        // Effect 293: raises the base damage of one specific spell for a few turns
                        // ("Frozen Arrow: +4 base damage - 3 turns"). The affected spell travels
                        // in diceNum, the bonus in value and the turns in duration.
                        if (effectId == 293)
                        {
                            int affectedSpellId = dice;
                            int bonus = e.TryGetProperty("value", out var val293) ? val293.GetInt32() : 0;
                            if (affectedSpellId > 0 && bonus != 0)
                            {
                                data.DamageBuffs.Add(new SpellDamageBuff
                                {
                                    SpellId = affectedSpellId,
                                    Bonus = bonus,
                                    Duration = dur > 0 ? dur : 1
                                });
                            }
                            continue;
                        }

                        // Any other effect that touches a characteristic of the target. The
                        // characteristic comes from the client's effect catalogue, not from a
                        // hand-written list: Frozen Arrow's 1079 removes AP (characteristic 1)
                        // and the piwi's 116 removes range (characteristic 19).
                        int characteristic = GetEffectCharacteristic(effectId);
                        if (characteristic > 0 && dice != 0)
                        {
                            // The sign is the catalogue's own, read off the description: a bonus adds, a "-" row
                            // takes away. Everything was a removal before, and a monster's own
                            // buffs -- +MP, +damage, power -- never counted as buffs to it.
                            data.StatEffects.Add(new SpellStatEffect
                            {
                                EffectId = effectId,
                                Characteristic = characteristic,
                                Value = EffectMeta(effectId).Sign < 0 ? -dice : dice,
                                Duration = dur
                            });
                        }
                    }
                }
            }
            catch { }

            return data;
        }

        public static List<int> GetBreedSpellIds(int breedId)
        {
            var spells = new List<int>();
            try
            {
                using var conn = new SqliteConnection(WorldConnectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT SpellIdsJson FROM SpellVariants WHERE BreedId = @breedId;";
                cmd.Parameters.AddWithValue("@breedId", breedId);
                var result = cmd.ExecuteScalar()?.ToString();
                if (!string.IsNullOrEmpty(result))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(result);
                    foreach (var elem in doc.RootElement.EnumerateArray())
                    {
                        spells.Add(elem.GetInt32());
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error fetching breed spells for breed {breedId}: {ex.Message}");
            }

            if (spells.Count == 0)
            {
                // No made-up fallback: if the breed has no spells in the database that is a data
                // problem and it has to be visible, not papered over with another class's ids.
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[DatabaseManager][WARN] Breed {breedId} has no spells in SpellVariants. " +
                                  "The character will end up with no spells in combat.");
                Console.ResetColor();
            }
            return spells;
        }

        /// <summary>
        /// Minimum character level at which a spell unlocks, per SpellLevels.
        /// Returns 1 when there is no record, so that missing data does not hide spells.
        /// </summary>
        public static int GetSpellMinPlayerLevel(int spellId)
        {
            try
            {
                using var conn = new SqliteConnection(WorldConnectionString);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT MIN(MinPlayerLevel) FROM SpellLevels WHERE SpellId = @sid;";
                cmd.Parameters.AddWithValue("@sid", spellId);
                var result = cmd.ExecuteScalar();
                if (result != null && result != DBNull.Value && int.TryParse(result.ToString(), out int lvl) && lvl > 0)
                {
                    return lvl;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Error reading MinPlayerLevel of spell {spellId}: {ex.Message}");
            }
            return 1;
        }

        /// <summary>
        /// The map where the vendors are: the one with the most NPCs placed.
        ///
        /// It is looked up instead of written in. Today the Amakna Village wins (88212759) with 52 rows in
        /// NpcSpawns against a single one for the next, so there is no tie to break; but if another map is
        /// populated tomorrow, the one coming out of here will be the right one without having to touch the
        /// command. It returns (0, 0) when there is no NPC placed.
        /// </summary>
        public static (long MapId, int Npcs) GetMapWithMostNpcSpawns()
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText =
                    "SELECT MapId, COUNT(*) AS c FROM NpcSpawns " +
                    "GROUP BY MapId ORDER BY c DESC, MapId ASC LIMIT 1;";

                using var reader = command.ExecuteReader();
                if (reader.Read()) return (reader.GetInt64(0), reader.GetInt32(1));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not look up the map with the most NPCs: {ex.Message}");
            }
            return (0, 0);
        }

        /// <summary>The subarea a map falls in, or zero. It is what the «PB» criterion asks.</summary>
        public static int SubAreaOfMap(long mapId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var query = connection.CreateCommand();
                query.CommandText = "SELECT SubAreaId FROM MapSubareas WHERE MapId = $m LIMIT 1;";
                query.Parameters.AddWithValue("$m", mapId);
                var value = query.ExecuteScalar();
                return value == null || value is DBNull ? 0 : Convert.ToInt32(value);
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[DatabaseManager] Could not read the subarea of map {mapId}: {ex.Message}");
                return 0;
            }
        }

        /// <summary>The maps of a subarea, in order. Empty when there are none.</summary>
        public static List<long> MapsOfSubArea(int subAreaId)
        {
            var fuera = new List<long>();
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();
                var query = connection.CreateCommand();
                query.CommandText = "SELECT MapId FROM MapSubareas WHERE SubAreaId = $s ORDER BY MapId;";
                query.Parameters.AddWithValue("$s", subAreaId);
                using var reader = query.ExecuteReader();
                while (reader.Read()) fuera.Add(reader.GetInt64(0));
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[DatabaseManager] Could not read the maps of subarea {subAreaId}: {ex.Message}");
            }
            return fuera;
        }

        /// <summary>
        /// A monster's aggression immunity criterion, as its template carries it. It is what governs the
        /// raids' light: the Sima's carry <c>(PB=1131&amp;RV!7,n1_worldlight,0)|…</c> and stop being immune
        /// in the dark.
        /// </summary>
        public static string MonsterAggressiveImmunity(int monsterTemplate)
            => MonsterAggression.ProfileOf(monsterTemplate).Immunity ?? "";

        /// <summary>
        /// A subarea's name, in the client's language.
        ///
        /// It goes in two hops, the same as spell names: SubAreaTemplates stores a JSON with a nameId inside,
        /// and that nameId is the Translations key. It comes out empty when there is no translation, and
        /// whoever calls will decide what to show in its place.
        /// </summary>
        public static string GetSubAreaName(int subAreaId)
        {
            try
            {
                using var connection = new SqliteConnection(WorldConnectionString);
                connection.Open();

                var command = connection.CreateCommand();
                command.CommandText = "SELECT Data FROM SubAreaTemplates WHERE Id = $id;";
                command.Parameters.AddWithValue("$id", subAreaId);

                string? data = command.ExecuteScalar() as string;
                if (string.IsNullOrEmpty(data)) return "";

                using var doc = System.Text.Json.JsonDocument.Parse(data);
                if (!doc.RootElement.TryGetProperty("nameId", out var nameId)) return "";

                var translation = connection.CreateCommand();
                translation.CommandText = "SELECT Text FROM Translations WHERE Key = $key;";
                translation.Parameters.AddWithValue("$key", nameId.GetInt64().ToString());

                return translation.ExecuteScalar() as string ?? "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DatabaseManager] Could not read the name of subarea " +
                                  $"{subAreaId}: {ex.Message}");
                return "";
            }
        }
    }

    // =========================================================================
    // COMBAT DATA TRANSFER OBJECTS
    // =========================================================================

    public class MonsterGradeStats
    {
        /// <summary>
        /// The behaviour spell the monster starts with, as the client's data carries it: a
        /// <c>SpellLevels.Id</c>, NOT a <c>Spells.Id</c>. It is not its attack list and that is why it goes
        /// apart from <see cref="SpellIds"/>. Nobody reads it today.
        /// </summary>
        public int StartingSpellLevelId { get; set; }

        public int Level { get; set; } = 1;
        public int LifePoints { get; set; } = 50;
        public int ActionPoints { get; set; } = 6;
        public int MovementPoints { get; set; } = 3;
        public int Strength { get; set; }
        public int Intelligence { get; set; }
        public int Chance { get; set; }
        public int Agility { get; set; }
        public int Wisdom { get; set; }

        /// <summary>The grade's own AP and MP dodge ("paDodge", "pmDodge"), on top of what its wisdom gives.</summary>
        public int PaDodge { get; set; }
        public int PmDodge { get; set; }

        /// <summary>
        /// The grade's own escape and tackle ("bonusCharacteristics.tackleEvade" and
        /// "tackleBlock"), on top of the tenth of its agility both come from. 75 grades carry one.
        /// </summary>
        public int TackleEvadeBonus { get; set; }
        public int TackleBlockBonus { get; set; }

        public int NeutralResistance { get; set; }
        public int EarthResistance { get; set; }
        public int FireResistance { get; set; }
        public int WaterResistance { get; set; }
        public int AirResistance { get; set; }
        public int GradeXp { get; set; } = 100;
        public List<int> SpellIds { get; set; } = new List<int>();

        /// <summary>Grade (level) of each of the monster's spells, keyed by spell id.</summary>
        public Dictionary<int, int> SpellGrades { get; set; } = new Dictionary<int, int>();

        /// <summary>
        /// The spells whose spellGrades entry for this grade says level 0: not the monster's at this
        /// grade. «Reflejo de Prismaradona» (3577) has six spells and its 4317 is «0,100» at grade 1;
        /// the mutation into it at that grade brings the other five alone (Mutations).
        /// </summary>
        public HashSet<int> SpellsAbsentAtGrade { get; } = new HashSet<int>();
    }

    public class MonsterDrop
    {
        public int ObjectId { get; set; }
        /// <summary>Drop chance, as a percentage, for the monster's grade.</summary>
        public double PercentDrop { get; set; }

        /// <summary>
        /// The row's «disableDropModificator»: prospecting does not raise its chance (309 of the
        /// monsters' 13,561 rows, the client's DropResult.disableDropModificator).
        /// </summary>
        public bool NoProspecting { get; set; }

        /// <summary>
        /// What the receiver has to satisfy to get it, in the client's own criterion language, or
        /// empty when anybody does.
        /// </summary>
        /// <remarks>
        /// In the global table it is what keeps a raid's treasures inside the raid and the season's
        /// fragments inside the season; in the monster's own, what keeps a quest's items to whoever
        /// is on it.
        /// </remarks>
        public string ReceiverCriterion { get; set; } = "";
    }

    public class SpellCombatData
    {
        /// <summary>
        /// A weapon's damage lines, one per effect: the effect number, its element and its dice. Empty for a
        /// spell.
        ///
        /// A weapon hits once PER LINE, and the real server sends one hit for each with its own effect number.
        /// The loose fields down here carry the biggest line, which is what the AI needs to estimate.
        /// </summary>
        /// <summary>
        /// The rest of a weapon's hit, one entry per line: the effect and its dice. Points taken or
        /// stolen, a push, a pull, a heal -- what is not damage. Empty for a spell.
        /// </summary>
        public List<(int Effect, int Min, int Max)> WeaponSideLines { get; } = new();

        public List<(int Effect, int Element, int Min, int Max)> WeaponLines { get; } =
            new List<(int, int, int, int)>();

        public long SpellId { get; set; }
        public int SpellLevelId { get; set; }
        public int APCost { get; set; } = 3;
        public int MinRange { get; set; } = 1;
        public int MaxRange { get; set; } = 1;
        public int BaseDamageMin { get; set; } = 5;
        public int BaseDamageMax { get; set; } = 10;
        public int Element { get; set; } = 0; // 0=Neutral, 1=Earth, 2=Fire, 3=Water, 4=Air

        /// <summary>
        /// Whether the spell requires line of sight (castTestLos in the client's data).
        /// </summary>
        public bool NeedsLineOfSight { get; set; } = true;

        /// <summary>Can only be cast in a straight line.</summary>
        public bool CastInLine { get; set; }

        /// <summary>Can be cast along a diagonal, each diagonal step counting one (a weapon's castInDiagonal).</summary>
        public bool CastInDiagonal { get; set; }

        public int MaxCastPerTurn { get; set; }

        /// <summary>Casts allowed per turn on the SAME target. 0 = no limit.</summary>
        public int MaxCastPerTarget { get; set; }

        /// <summary>
        /// Base critical hit chance, as a percentage. The critical granted by the equipment is
        /// added on top: Frozen Arrow brings 10 and the Turquoise Dofus another 10, which is
        /// where the 20 % shown in the spell description comes from.
        /// </summary>
        public int CriticalHitProbability { get; set; }

        /// <summary>
        /// A weapon's «Bonus de críticos»: added to both ends of each of its damage lines on a
        /// critical hit. The Arco de vueloceronte carries 3, so its 11 to 15 is 14 to 18.
        /// </summary>
        public int CriticalHitBonus { get; set; }

        /// <summary>A weapon's item type, which says the zone it hits in (WeaponZones).</summary>
        public int WeaponType { get; set; }

        public int CriticalDamageMin { get; set; }
        public int CriticalDamageMax { get; set; }

        /// <summary>Cells of displacement: positive pushes, negative pulls. 0 = does not move.</summary>
        public int PushDistance { get; set; }

        /// <summary>
        /// Effects that modify a characteristic of the target (removing AP, removing range,
        /// bonuses...). Each one already carries the characteristic it maps to according to the
        /// client's effect catalogue.
        /// </summary>
        public List<SpellStatEffect> StatEffects { get; set; } = new List<SpellStatEffect>();

        /// <summary>Base damage bonuses that this spell leaves in place once cast.</summary>
        public List<SpellDamageBuff> DamageBuffs { get; set; } = new List<SpellDamageBuff>();
    }

    public class SpellDamageBuff
    {
        /// <summary>The spell whose base damage goes up.</summary>
        public int SpellId { get; set; }
        public int Bonus { get; set; }
        /// <summary>How many turns it lasts from the moment it is applied.</summary>
        public int Duration { get; set; } = 1;
    }

    public class SpellStatEffect
    {
        public int EffectId { get; set; }
        public int Characteristic { get; set; }
        public int Value { get; set; }
        public int Duration { get; set; }
    }
}
