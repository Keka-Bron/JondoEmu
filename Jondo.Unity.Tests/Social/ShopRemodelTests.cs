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
    private const int ClassPotion = 16147, ClassFortyPotion = 29132, SexPotion = 10862;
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
            _ = KoliseoLadder.Of(character, 1, 200);
            Sql(character, "UPDATE KoliseoRatings SET Rating=2500, League=3, BestLeague=3, PlacementLeft=0 WHERE CharacterId=$c;");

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
            foreach (string table in new[] { "CharacterSpellChoices", "CharacterSpellBar", "CharacterSpellBarLevel", "KoliseoRatings" })
                Assert.Equal(0, Count(character, $"SELECT COUNT(*) FROM {table} WHERE CharacterId=$c;"));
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
            Equipment.LoadFrom(character);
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
        if (mirror) Equipment.Add(uid, gid, 1, Equipment.Bag, "");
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
