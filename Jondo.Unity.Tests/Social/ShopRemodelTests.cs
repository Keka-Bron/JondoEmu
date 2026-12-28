using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Social;

[Collection("forgemagic")]
public sealed class ShopRemodelTests
{
    private const long Account = 8_910_000_084;
    private const int ClassPotion = 16147, ClassFortyPotion = 29132, SexPotion = 10862, NamePotion = 10860;
    private const long Map = 191105026;

    [Theory]
    [InlineData(8)]
    [InlineData(20)] // Forgelance is a valid native class; 19 is the common-spell bucket.
    public void Class_change_keeps_progression_scrolls_inventory_and_palettes_but_resets_class_state(int targetBreed)
    {
        long character = Create(Account, "Shop-Remodeler", 200);
        long oldSeason = KoliseoLadder.LastSeasonNumber();
        try
        {
            long potion = Give(character, ClassPotion);
            long equipment = Give(character, 23);
            var pair = SpellTable.PairsOf(11).First();
            // A fresh world.zip predates CompletedAt; use the quest loader's own migration
            // before inserting fixture rows, independently of other test collections.
            _ = DatabaseManager.LoadQuestProgress(character);
            Sql(character, """
                CREATE TABLE IF NOT EXISTS CharacterSpellBarLevel(CharacterId INTEGER PRIMARY KEY, Level INTEGER NOT NULL);
                UPDATE Characters SET Experience=123456789, Strength=100, Intelligence=120, RemainingPoints=300 WHERE Id=$c;
                INSERT INTO CharacterSpellChoices(CharacterId,PairId,SpellId) VALUES($c,900001,900002);
                INSERT INTO CharacterSpellBar(CharacterId,Slot,SpellId) VALUES($c,0,900002);
                INSERT INTO CharacterSpellBarLevel(CharacterId,Level) VALUES($c,200);
                INSERT INTO CharacterQuests(CharacterId,QuestId,StepId,Objectives,Completed,CompletedAt)
                    VALUES($c,2009,999,'unchanged',0,0),($c,1938,0,'',1,12345);
                """);
            var preset = CharacterPresets.Create(character, new()
            {
                Name = "Existing", Items = new() { [1] = equipment },
                Spells = new() { [pair.Base] = [0] }, Points = new() { [10] = 100 },
            })!;
            Assert.NotEmpty(CharacterPresets.ForEdit(character, preset.Uuid)!.Spells);
            using (var connection = Open())
                ColorPaletteManager.SavePaletteDirect(connection, character, 1, [1, 2, 3, 4, 5, 6]);
            // Of() does not persist a fresh standing. Seed two real rows, including a demotion.
            int season = KoliseoLadder.Current().Number;
            Sql(character, $"""
                INSERT INTO KoliseoRatings (CharacterId,Mode,Season,Rating,League,BestLeague,
                    PlacementLeft,SeasonWins,SeasonFights,DayWins,DayFights,Day)
                VALUES ($c,1,{season},2500,8,9,0,8,11,0,0,''),
                       ($c,2,{season},1300,7,7,0,5,7,0,0,'');
                """);

            Assert.True(CharacterRemodel.RequestAndSpend(Account, character, potion, ClassPotion, CharacterRemodel.Change.Class));
            Assert.Equal(0, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=16147;"));
            var old = DatabaseManager.GetCharacterById(character)!;
            var offered = CharacterRemodel.SelectionFor(old)!;
            Assert.Equal(8, offered.CharacterToRemodelInformation!.MandatoryChangeMask);
            Assert.Equal(31, offered.CharacterToRemodelInformation.PossibleChangeMask);
            Assert.False(CharacterSelectionHandler.SelectCharacter(character, Account)); // cannot skip the native screen
            var model = Target(old, targetBreed, 1) with { Name = "Shop-Remodeled", Colors = [0x01112233, 0x02445566] };
            Assert.True(CharacterRemodel.Apply(Account, 1, character, model));
            Assert.False(CharacterRemodel.Apply(Account, 1, character, model)); // consumed entitlement is not replayable

            var changed = DatabaseManager.GetCharacterById(character)!;
            Assert.Equal(("Shop-Remodeled", targetBreed, 1, 200), (changed.Name, changed.Breed, changed.Sex, changed.Level));
            Assert.Equal(0x112233, changed.Colors.Color1);
            Assert.Equal(0x445566, changed.Colors.Color2);
            Assert.Equal(model.BodyId, Wardrobe.BodyOf(character));
            Assert.Equal(123456789, Count(character, "SELECT Experience FROM Characters WHERE Id=$c;"));
            Assert.Equal(123456, Count(character, "SELECT Kamas FROM Characters WHERE Id=$c;"));
            Assert.Equal(600, Count(character, """
                SELECT ScrolledVitality+ScrolledWisdom+ScrolledStrength+ScrolledIntelligence+ScrolledChance+ScrolledAgility
                FROM Characters WHERE Id=$c;
                """));
            Assert.Equal(0, Count(character, "SELECT Vitality+Wisdom+Strength+Intelligence+Chance+Agility FROM Characters WHERE Id=$c;"));
            Assert.Equal(CharacteristicRules.TotalCapitalForLevel(200), Count(character, "SELECT RemainingPoints FROM Characters WHERE Id=$c;"));
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=23;"));
            Assert.Equal(2, Count(character, "SELECT COUNT(*) FROM CharacterQuests WHERE CharacterId=$c;"));
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterQuests WHERE CharacterId=$c AND QuestId=1938 AND CompletedAt=12345;"));
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterColorPalettes WHERE CharacterId=$c AND PaletteIndex=1 AND ColorsJson='[1,2,3,4,5,6]';"));
            foreach (string table in new[] { "CharacterSpellChoices", "CharacterSpellBar", "CharacterSpellBarLevel" })
                Assert.Equal(0, Count(character, $"SELECT COUNT(*) FROM {table} WHERE CharacterId=$c;"));
            foreach (int mode in new[] { 1, 2 })
            {
                var standing = KoliseoLadder.Of(character, mode, 200);
                Assert.Equal(KoliseoLadder.StartingRating(200), standing.Rating);
                Assert.Equal(KoliseoLeagues.None, standing.League);
                Assert.Equal(KoliseoLadder.PlacementFights, standing.PlacementLeft);
                Assert.Equal(mode == 1 ? 9 : 7, standing.BestLeague);
                Assert.Equal(mode == 1 ? 8 : 5, standing.SeasonWins);
                Assert.Equal(mode == 1 ? 11 : 7, standing.SeasonFights);
            }
            Assert.Equal(9, KoliseoLadder.HighestLeague(character, 200));
            var retained = CharacterPresets.Find(character, preset.Uuid)!;
            Assert.Equal(equipment, retained.Items[1]);
            Assert.Empty(retained.Spells);
            Assert.Empty(CharacterPresets.ForEdit(character, preset.Uuid)!.Spells);

            using var actor = SessionContext.Push(new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask));
            Assert.True(DatabaseManager.LoadCharacter(character));
            SpellChoices.LoadFrom(character);
            Assert.Equal(targetBreed, SessionContext.State.Breed);
            var known = SpellTable.KnownFor(SessionContext.State.Breed, SessionContext.State.CharacterLevel,
                SpellChoices.Chosen, Array.Empty<int>());
            Assert.NotEmpty(known);
            Assert.All(known, spell => Assert.Equal(targetBreed, SpellTable.PairOf(spell.SpellId)!.BreedId));
            Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
        }
        finally
        {
            CharacterRemodel.Clear(character);
            KoliseoLadder.Erase(character);
            KoliseoLadder.EraseSeasonsAfter((int)oldSeason);
            DatabaseManager.DeleteCharacter(character, Account);
        }
    }

    /// <summary>
    /// The plain class potion (effects 854 and 983, no level criterion) drunk from the inventory at
    /// any level: spent, popup 63, the class change pending and the client sent back to the
    /// selection screen, where its own remodel window (CharacterToRemodelWrapper) asks the class.
    /// </summary>
    [Fact]
    public async Task Drinking_the_class_potion_spends_it_and_sends_the_client_to_the_class_choice()
    {
        long character = Create(Account + 3, "Shop-Class", 200);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account + 3, character, Map);
            using var actor = SessionContext.Push(pipe.Session);
            Assert.True(DatabaseManager.LoadCharacter(character));
            Equipment.LoadFrom(pipe.Session);
            long potion = Give(character, ClassPotion, mirror: true);
            Assert.Equal(0, RemodelHandler.MaximumClassLevel(ClassPotion));
            await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), new(pipe.Session, new GameEntryBackend()));
            Assert.Equal(potion, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
            await pipe.NextEvent<InventoryWeightEvent>();
            var popup = await pipe.NextEvent<TextInformationEvent>();
            Assert.Equal((TextInformationType.TextInformationPopup, 63), (popup.MessageType, popup.MessageId));
            Assert.Equal(CharacterRemodel.Change.Class, CharacterRemodel.PendingOf(character));
            Assert.True((await pipe.NextEvent<ReloginTokenEvent>()).ValidToken);
            Assert.Equal(0, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=16147;"));
        }
        finally { CharacterRemodel.Clear(character); DatabaseManager.DeleteCharacter(character, Account + 3); }
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(41, false)]
    public async Task Tier_is_checked_before_the_potion_is_spent(int level, bool accepted)
    {
        long character = Create(Account + 1, "Shop-Tier", level);
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Account + 1, character, Map);
            using var actor = SessionContext.Push(pipe.Session);
            Assert.True(DatabaseManager.LoadCharacter(character));
            Equipment.LoadFrom(pipe.Session);
            long potion = Give(character, ClassFortyPotion, mirror: true);
            await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), new(pipe.Session, new GameEntryBackend()));
            Assert.Equal(40, RemodelHandler.MaximumClassLevel(ClassFortyPotion));
            if (accepted)
            {
                Assert.Equal(potion, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
                await pipe.NextEvent<InventoryWeightEvent>();
                var popup = await pipe.NextEvent<TextInformationEvent>();
                Assert.Equal((TextInformationType.TextInformationPopup, 63), (popup.MessageType, popup.MessageId));
                Assert.Equal(CharacterRemodel.Change.Class, CharacterRemodel.PendingOf(character));
                var relog = await pipe.NextEvent<ReloginTokenEvent>();
                Assert.True(relog.ValidToken);
                Assert.False(pipe.Session.IsInWorld); // no extra fight/level before the required selection
                Assert.False(GameEntryDispatch.IsAllowed(pipe.Session, new ObjectUseRequest(checked((int)potion))));
                Assert.False(CharacterSelectionHandler.SelectCharacter(character, Account + 1));
                Assert.False(CharacterSelectionHandler.LoadForCompanion(character));
                Assert.Equal(CharacterRemodel.Change.Class, CharacterRemodel.PendingOf(character));
            }
            else
            {
                Assert.Equal(TextInformationType.TextInformationError, (await pipe.NextEvent<TextInformationEvent>()).MessageType);
                Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
            }
            Assert.Equal(accepted ? 0 : 1, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=29132;"));
        }
        finally { CharacterRemodel.Clear(character); DatabaseManager.DeleteCharacter(character, Account + 1); }
    }

    [Fact]
    public void A_stale_or_foreign_potion_cannot_grant_a_service_and_duplicate_use_keeps_the_other_potion()
    {
        long character = Create(Account + 2, "Shop-Atomic", 200);
        try
        {
            long potion = Give(character, ClassPotion);
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 99, character, potion, ClassPotion, CharacterRemodel.Change.Class));
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 2, character, potion + 9999, ClassPotion, CharacterRemodel.Change.Class));
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 2, character, potion, SexPotion, CharacterRemodel.Change.Sex));
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 2, character, potion, ClassPotion, CharacterRemodel.Change.Class, maximumLevel: 40));
            Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c;"));
            Assert.True(CharacterRemodel.RequestAndSpend(Account + 2, character, potion, ClassPotion, CharacterRemodel.Change.Class));
            long second = Give(character, SexPotion);
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 2, character, second, SexPotion, CharacterRemodel.Change.Sex));
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=10862;"));
        }
        finally { CharacterRemodel.Clear(character); DatabaseManager.DeleteCharacter(character, Account + 2); }
    }

    [Fact]
    public async Task Sex_service_rejects_class_escalation_invalid_appearance_foreign_owner_and_live_character()
    {
        long character = Create(Account + 3, "Shop-Sex", 70);
        try
        {
            long potion = Give(character, SexPotion);
            Assert.True(CharacterRemodel.RequestAndSpend(Account + 3, character, potion, SexPotion, CharacterRemodel.Change.Sex));
            var original = DatabaseManager.GetCharacterById(character)!;
            var model = Target(original, 11, 1);
            Assert.False(CharacterRemodel.Apply(Account + 99, 1, character, model));
            Assert.False(CharacterRemodel.Apply(Account + 3, 999, character, model));
            Assert.False(CharacterRemodel.Apply(Account + 3, 1, character, Target(original, 8, 1)
                with { CharacterToRemodelInformation = new(8, 127) }));
            Assert.False(CharacterRemodel.Apply(Account + 3, 1, character, model with { Head = int.MaxValue }));
            Assert.False(CharacterRemodel.Apply(Account + 3, 1, character, model with { Colors = [0x01112233, 0x01445566] }));
            Assert.False(CharacterRemodel.Apply(Account + 3, 1, character, model with { Name = "invalid name" }));
            Assert.False(CharacterRemodel.Apply(Account + 3, 1, character, model with { BreedId = 19 }));
            Assert.Equal(11, DatabaseManager.GetCharacterById(character)!.Breed);
            Assert.Equal(CharacterRemodel.Change.Sex, CharacterRemodel.PendingOf(character));

            await using var pipe = await ClientPipe.OpenAsync(Account + 3, character, Map);
            var backend = new GameEntryBackend();
            var selecting = new GameSession(new Jondo.Unity.Protocol.Game.Wire.GameCodec(), _ => Task.CompletedTask);
            selecting.BindAccount(Account + 3, 1);
            Assert.False(backend.RemodelCharacter(selecting, character, model)); // another live socket owns the character
            pipe.Session.LeaveWorld();
            Assert.True(backend.RemodelCharacter(selecting, character, model));
            Assert.Equal(1, DatabaseManager.GetCharacterById(character)!.Sex);
        }
        finally { CharacterRemodel.Clear(character); DatabaseManager.DeleteCharacter(character, Account + 3); }
    }

    [Fact]
    public async Task Name_potion_requires_native_name_selection_and_preserves_every_other_field()
    {
        long character = Create(Account + 4, "Shop-Rename", 200);
        try
        {
            Wardrobe.Initialize();
            _ = DatabaseManager.LoadQuestProgress(character);
            Sql(character, """
                UPDATE Characters SET Experience=123456789, Strength=100, Intelligence=120, RemainingPoints=300,
                    Color1=0, Color2=1122867, Color3=4478310 WHERE Id=$c;
                INSERT INTO CharacterSpellChoices(CharacterId,PairId,SpellId) VALUES($c,900001,900002);
                INSERT INTO CharacterSpellBar(CharacterId,Slot,SpellId) VALUES($c,0,900002);
                INSERT INTO CharacterQuests(CharacterId,QuestId,StepId,Objectives,Completed,CompletedAt)
                    VALUES($c,2009,999,'unchanged',0,0);
                """);
            long equipment = Give(character, 23);
            var pair = SpellTable.PairsOf(11).First();
            _ = CharacterPresets.Create(character, new()
            {
                Name = "Keep", Items = new() { [1] = equipment },
                Spells = new() { [pair.Base] = [0] }, Points = new() { [10] = 100 },
            });
            using (var connection = Open())
                ColorPaletteManager.SavePaletteDirect(connection, character, 1, [0, 2, 3, 4, 5, 6]);

            await using var pipe = await ClientPipe.OpenAsync(Account + 4, character, Map);
            using var actor = SessionContext.Push(pipe.Session);
            Assert.True(DatabaseManager.LoadCharacter(character));
            Equipment.LoadFrom(pipe.Session);
            long potion = Give(character, NamePotion, mirror: true);
            await pipe.DispatchAsync(new ObjectUseRequest(checked((int)potion)), new(pipe.Session, new GameEntryBackend()));
            Assert.Equal(potion, (await pipe.NextEvent<ObjectDeletedEvent>()).ObjectUid);
            await pipe.NextEvent<InventoryWeightEvent>();
            var popup = await pipe.NextEvent<TextInformationEvent>();
            Assert.Equal((TextInformationType.TextInformationPopup, 41), (popup.MessageType, popup.MessageId));
            Assert.True((await pipe.NextEvent<ReloginTokenEvent>()).ValidToken);
            Assert.False(pipe.Session.IsInWorld);
            Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));
            Assert.Equal(0, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=10860;"));
            Assert.False(CharacterSelectionHandler.SelectCharacter(character, Account + 4));
            Assert.False(CharacterSelectionHandler.LoadForCompanion(character));

            long second = Give(character, NamePotion);
            Assert.False(CharacterRemodel.RequestAndSpend(Account + 4, character, second, NamePotion, CharacterRemodel.Change.Name));
            var original = DatabaseManager.GetCharacterById(character)!;
            var offered = CharacterRemodel.SelectionFor(original)!;
            Assert.Equal(new CharacterToRemodelInformation(1, 1), offered.CharacterToRemodelInformation);
            var before = Snapshot(character, "SELECT * FROM Characters WHERE Id=$c;", "Name");
            string[] tables = ["CharacterItems", "CharacterColorPalettes", "CharacterSpellChoices",
                "CharacterSpellBar", "CharacterQuests", "CharacterPresets", "CharacterWardrobe"];
            var related = tables.Select(table => Snapshot(character, $"SELECT * FROM {table} WHERE CharacterId=$c;")).ToArray();
            // A request mask and unrelated fields never expand the purchased name-only right.
            var forged = offered with { Name = "Shop-Renamed", BreedId = 19, Gender = Gender.Female,
                Head = int.MaxValue, BodyId = int.MaxValue, Colors = [0x01112233, 0x01445566],
                CharacterToRemodelInformation = new(31, 127) };
            Assert.True(CharacterRemodel.Apply(Account + 4, 1, character, forged));
            Assert.Equal("Shop-Renamed", DatabaseManager.GetCharacterById(character)!.Name);
            Assert.Equal(before, Snapshot(character, "SELECT * FROM Characters WHERE Id=$c;", "Name"));
            Assert.Equal(related, tables.Select(table => Snapshot(character, $"SELECT * FROM {table} WHERE CharacterId=$c;")).ToArray());
            Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
            Assert.False(CharacterRemodel.NeedsSelection(character));
            Assert.Null(CharacterRemodel.SelectionFor(DatabaseManager.GetCharacterById(character)!));
            Assert.False(CharacterRemodel.Apply(Account + 4, 1, character, forged with { Name = "Shop-Replayed" }));
            Assert.Equal("Shop-Renamed", DatabaseManager.GetCharacterById(character)!.Name);
            Assert.Equal(1, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=10860;"));
        }
        finally { CharacterRemodel.Clear(character); DatabaseManager.DeleteCharacter(character, Account + 4); }
    }

    [Fact]
    public void Name_service_keeps_its_right_for_invalid_taken_unchanged_or_foreign_requests()
    {
        long character = Create(Account + 5, "Shop-Waiting", 200);
        long other = Create(Account + 6, "Shop-Blocked", 70);
        try
        {
            long potion = Give(character, NamePotion);
            Assert.True(CharacterRemodel.RequestAndSpend(Account + 5, character, potion, NamePotion, CharacterRemodel.Change.Name));
            var model = CharacterRemodel.SelectionFor(DatabaseManager.GetCharacterById(character)!)!;
            string before = Snapshot(character, "SELECT * FROM Characters WHERE Id=$c;");
            foreach (string name in new[] { "", "invalid name", "Shop-Waiting", "Shop-Blocked", "Shop-blocked" })
            {
                Assert.False(CharacterRemodel.Apply(Account + 5, 1, character, model with { Name = name }));
                Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));
                Assert.Equal(before, Snapshot(character, "SELECT * FROM Characters WHERE Id=$c;"));
            }
            var valid = model with { Name = "Shop-Recovered" };
            Assert.False(CharacterRemodel.Apply(Account + 99, 1, character, valid));
            Assert.False(CharacterRemodel.Apply(Account + 5, 999, character, valid));
            Assert.False(CharacterRemodel.Apply(Account + 6, 1, other, valid));
            Assert.Equal(before, Snapshot(character, "SELECT * FROM Characters WHERE Id=$c;"));
            Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));
            Assert.Equal("Shop-Blocked", DatabaseManager.GetCharacterById(other)!.Name);
            Assert.Equal(0, Count(character, "SELECT COUNT(*) FROM CharacterItems WHERE CharacterId=$c AND Gid=10860;"));
            Assert.True(CharacterRemodel.Apply(Account + 5, 1, character, valid));
            Assert.Equal("Shop-Recovered", DatabaseManager.GetCharacterById(character)!.Name);
            Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
        }
        finally
        {
            CharacterRemodel.Clear(character);
            DatabaseManager.DeleteCharacter(character, Account + 5);
            DatabaseManager.DeleteCharacter(other, Account + 6);
        }
    }

    [Fact]
    public void Name_and_pending_right_commit_together_or_both_rollback()
    {
        long character = Create(Account + 7, "Shop-Rollback", 200);
        try
        {
            long potion = Give(character, NamePotion);
            Assert.True(CharacterRemodel.RequestAndSpend(Account + 7, character, potion, NamePotion, CharacterRemodel.Change.Name));
            var model = CharacterRemodel.SelectionFor(DatabaseManager.GetCharacterById(character)!)! with { Name = "Shop-Retry" };
            Sql(character, $"""
                CREATE TRIGGER ShopNamePendingFailure BEFORE DELETE ON CharacterPendingChanges
                WHEN OLD.CharacterId={character} BEGIN SELECT RAISE(ABORT, 'synthetic pending failure'); END;
                """);
            Assert.False(CharacterRemodel.Apply(Account + 7, 1, character, model));
            Assert.Equal("Shop-Rollback", DatabaseManager.GetCharacterById(character)!.Name);
            Assert.Equal(CharacterRemodel.Change.Name, CharacterRemodel.PendingOf(character));
            Sql(character, "DROP TRIGGER ShopNamePendingFailure;");
            Assert.True(CharacterRemodel.Apply(Account + 7, 1, character, model));
            Assert.Equal("Shop-Retry", DatabaseManager.GetCharacterById(character)!.Name);
            Assert.Equal(CharacterRemodel.Change.None, CharacterRemodel.PendingOf(character));
            Assert.False(CharacterRemodel.Apply(Account + 7, 1, character, model));
        }
        finally
        {
            Sql(character, "DROP TRIGGER IF EXISTS ShopNamePendingFailure;");
            CharacterRemodel.Clear(character);
            DatabaseManager.DeleteCharacter(character, Account + 7);
        }
    }

    private static string Snapshot(long character, string sql, params string[] omitted)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", character);
        using var reader = command.ExecuteReader();
        var rows = new List<SortedDictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new SortedDictionary<string, object?>(StringComparer.Ordinal);
            for (int column = 0; column < reader.FieldCount; column++)
                if (!omitted.Contains(reader.GetName(column)))
                    row.Add(reader.GetName(column), reader.IsDBNull(column) ? null : reader.GetValue(column));
            rows.Add(row);
        }
        return System.Text.Json.JsonSerializer.Serialize(rows);
    }

    private static long Create(long account, string name, int level)
    {
        long id = DatabaseManager.CreateCharacter(account, 1, name, 11, 0, HeadTable.DefaultHeadId(11, 0),
            [-1, -1, -1, -1, -1, -1], Map, level, 123456, 100, []);
        Assert.True(id > 0);
        return id;
    }

    private static CharacterRemodelingInformation Target(DbCharacter original, int breed, int sex)
        => new(original.Name, HeadTable.DefaultHeadId(breed, sex), [],
            null, BodyTable.BaseOf(breed, sex), sex == 1 ? Gender.Female : Gender.Male, breed);

    private static long Give(long character, int gid, bool mirror = false)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, character, gid, 1, Equipment.Bag, ""));
        if (mirror) Equipment.Add(SessionContext.Current, uid, gid, 1, Equipment.Bag, "");
        return uid;
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        return connection;
    }

    private static void Sql(long character, string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", character);
        command.ExecuteNonQuery();
    }

    private static long Count(long character, string sql)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", character);
        return Convert.ToInt64(command.ExecuteScalar());
    }
}
