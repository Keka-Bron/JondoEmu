using System;
using System.Linq;
using System.Text.RegularExpressions;
using Jondo.Unity.Core;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Database;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Sessions;

/// <summary>Names in Cyrillic: what each kind of name takes, which two are the same one, and that they are kept and found.</summary>
public sealed class NameLettersTests
{
    [Theory]
    [InlineData("Ян", true)]
    [InlineData("Богдан", true)]
    [InlineData("Алёна", true)]
    [InlineData("Їжак", true)]
    [InlineData("Анна-мария-Я", true)]
    [InlineData("Абвгдежзийклмнопрсту", true)]
    [InlineData("Абвгдежзийклмнопрстуф", false)]
    [InlineData("Я", false)]
    [InlineData("богдан", false)]
    [InlineData("БОгдан", false)]
    [InlineData("Богдан1", false)]
    [InlineData("Богдан\n", false)]
    [InlineData("Аdmin", false)]        // a Cyrillic А
    [InlineData("Богдан-Kaloran", false)]
    [InlineData("Αθηνα", false)]
    public void A_character_of_Dofus_3_is_called_in_one_alphabet(string name, bool good) => Assert.Equal(good, CharacterNames.IsValid(name));

    [Theory]
    [InlineData("Совет старейшин", true)]
    [InlineData("Совет elders", false)]
    [InlineData("Ос", false)]
    public void A_guild_and_an_alliance_too(string name, bool good)
    {
        Assert.Equal(good, GuildHandler.IsValidGuildName(name));
        Assert.Equal(good, AllianceHandler.IsValidName(name));
    }

    [Fact]
    public void And_tags_and_mounts()
    {
        Assert.True(AllianceHandler.IsValidTag("СОВ"));
        Assert.False(AllianceHandler.IsValidTag("СOВ")); // a Latin O
        Assert.True(BreedingHandler.IsValidName("Гнедко Второй"));
        Assert.False(BreedingHandler.IsValidName("Гнедкo"));
        Assert.True(BreedingHandler.IsValidName(""));
        Assert.True(Dofus2Mounts.IsName("Гнедко"));
        Assert.True(Dofus2Mounts.IsName("Rocinante"));
        Assert.False(Dofus2Mounts.IsName("Гнедкo"));
        Assert.False(Dofus2Mounts.IsName(""));
        Assert.False(Dofus2Mounts.IsName("Абвгдежзийклмнопр"));
    }

    [Theory]
    [InlineData("Сосо", "Coco")]
    [InlineData("КЕКА", "Keka")]
    [InlineData("Нора", "Hopa")]
    [InlineData("Алёна", "Алена")]
    [InlineData("Богдан", "бОГДАН")]
    [InlineData("ΚΕΚΑ", "Keka")]
    public void These_pass_for_each_other(string one, string other)
    {
        Assert.True(NameLetters.IsAlike(one, other));
        Assert.True(NameLetters.IsAlike(other, one));
    }

    [Theory]
    [InlineData("Вова", "Boba")]        // в is drawn like no b
    [InlineData("Нина", "Huha")]
    [InlineData("Богдан", "Богдана")]
    [InlineData("Coco", "Cocó")]
    public void And_these_do_not(string one, string other) => Assert.False(NameLetters.IsAlike(one, other));

    [Theory]
    [InlineData("Аврора", true)]
    [InlineData("Аdmin", false)]
    [InlineData("Админ", false)]
    [InlineData("МОДЕРАТОР", false)]
    [InlineData("Admin", false)]
    [InlineData("Αnkama", false)]
    public void A_nickname_of_an_account_is_nobodys_of_the_staff(string name, bool good) => Assert.Equal(good, AccountPublicIdentity.ValidName(name));

    [Fact]
    public void The_dice_of_a_Russian_client_writes_a_name_that_is_taken()
    {
        for (int i = 0; i < 200; i++)
        {
            string name = NameLetters.InRussian(CharacterCreationHandler.SuggestName());
            Assert.Matches(new Regex(@"^[а-яА-Я-]+$"), name);
            Assert.True(CharacterNames.IsValid(name) || name.Length > CharacterNames.MaxLength, name);
        }
    }

    // ----- in the database ------------------------------------------------------------------------------------

    /// <summary>A name of letters that no other test has.</summary>
    private static string Fresh(string start) => start + string.Concat(Enumerable.Range(0, 10).Select(_ => "бгджзилфцчшщэюя"[Random.Shared.Next(15)]));

    private static void Run(string sql, long id, string name = "")
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.ExecuteNonQuery();
    }

    private static void Put(long id, string name) =>
        Run("INSERT INTO Characters (Id, AccountId, Name, Breed, Sex) VALUES ($id, $id + 1000, $name, 8, 0);", id, name);

    [Fact]
    public void A_character_is_kept_and_found_in_any_case_and_its_name_is_taken()
    {
        const long One = 8_935_000_001, Two = 8_935_000_002, Three = 8_935_000_003;
        string name = Fresh("Щ"), other = Fresh("Ю"), alike = "Сосоасорех";
        try
        {
            Put(One, name);
            Put(Two, other);
            Put(Three, alike);
            foreach (string typed in new[] { name, name.ToUpperInvariant(), name.ToLowerInvariant(), " " + name + " " })
            {
                Assert.Equal(One, DatabaseManager.CharacterIdOfName(typed));
                Assert.Equal(One + 1000, DatabaseManager.AccountIdOfCharacterName(typed));
            }
            Assert.True(DatabaseManager.CharacterNameTaken(name.ToUpperInvariant()));
            Assert.Contains(One + 1000, DatabaseManager.AccountsWithCharacterNamed(name[2..8].ToUpperInvariant()));

            // «Сосоасорех» is Cyrillic from end to end; this one is Latin.
            Assert.True(DatabaseManager.CharacterNameTaken("Cocoacopex"));
            Assert.Equal(0, DatabaseManager.CharacterIdOfName("Cocoacopex"));
            Assert.False(DatabaseManager.RenameCharacter(One, "Cocoacopex"));

            Assert.False(DatabaseManager.RenameCharacter(One, other.ToUpperInvariant()));
            Assert.True(DatabaseManager.RenameCharacter(One, name.ToUpperInvariant()));     // its own, in another case
        }
        finally { foreach (long id in new[] { One, Two, Three }) Run("DELETE FROM Characters WHERE Id = $id;", id); }
    }

    [Fact]
    public void Two_that_were_called_the_same_before_stay_and_each_is_found()
    {
        const long One = 8_935_000_011, Two = 8_935_000_012;
        string name = Fresh("Ж");
        try
        {
            Put(One, name);
            Put(Two, name.ToLowerInvariant());
            Assert.Equal(One, DatabaseManager.CharacterIdOfName(name));
            Assert.Equal(Two, DatabaseManager.CharacterIdOfName(name.ToLowerInvariant()));
        }
        finally { foreach (long id in new[] { One, Two }) Run("DELETE FROM Characters WHERE Id = $id;", id); }
    }

    /// <summary>The tables with a UNIQUE that ignores the case of A to Z keep the index they were made with, as SQLite itself reads it.</summary>
    [Fact]
    public void An_index_of_before_stays_good_for_any_other_program()
    {
        using var db = new SqliteConnection("Data Source=:memory:").WithNames();
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE T (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL COLLATE NOCASE UNIQUE);" +
                              "INSERT INTO T (Name) VALUES ('Иван'), ('иван'), ('Ivan'); PRAGMA integrity_check;";
        Assert.Equal("ok", command.ExecuteScalar());
        command.CommandText = $"SELECT COUNT(*) FROM T WHERE {NameFunctions.Same};";
        command.Parameters.AddWithValue("$name", "ИВАН");
        Assert.Equal(2L, command.ExecuteScalar());
    }

    [Fact]
    public void A_nickname_that_hides_whose_it_is_cannot_be_registered()
    {
        DatabaseManager.EnsureAuthDatabase();
        string tail = string.Concat(Enumerable.Range(0, 9).Select(_ => "асеорух"[Random.Shared.Next(7)]));
        string cyrillic = "К" + tail, latin = NameLetters.Look(cyrillic)[..1] + NameLetters.Look(tail).ToLowerInvariant();
        bool Register(string nickname, out string error) =>
            DatabaseManager.RegisterNewAccount("n" + Guid.NewGuid().ToString("N")[..12], Guid.NewGuid().ToString("N"), nickname, "", out error);

        Assert.True(Register(cyrillic, out string why), why);
        long account = DatabaseManager.AccountIdOfNickname(cyrillic.ToUpperInvariant());
        Assert.NotEqual(0, account);
        Assert.False(Register(latin, out _));
        Assert.False(Register("Аdmin" + tail, out _));
    }
}
