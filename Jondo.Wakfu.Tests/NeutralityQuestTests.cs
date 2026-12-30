using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Pacts;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class NeutralityQuestTests
{
    [Theory]
    [InlineData(50, 5000)]
    [InlineData(51, 25000)]
    [InlineData(100, 25000)]
    [InlineData(101, 50000)]
    [InlineData(150, 50000)]
    [InlineData(151, 100000)]
    public void Fee_matches_the_dialogue(int level, int price) =>
        Assert.Equal(price, SqliteQuests.NeutralityFee(level));

    [Fact]
    public void Only_a_paid_confirmation_can_clear_citizenship_and_complete_the_journal()
    {
        using var store = new CharacterStore();
        var db = store.Storage;
        var citizen = store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Place(527, 85, 5, 0)) { Nation = 30 })!;
        long id = citizen.Id;
        var journal = new QuestLog();
        journal.Started[1323] = 100;
        db.Quests.Save(id, journal);
        db.Nations.AddScore(id, 30, 42);
        db.Pacts.Save(new MeritRecord(id) { Nation = 30, Merit = 50, Best = 80 });
        db.Items.Pay(3, 4999);
        Assert.Null(db.Quests.Renounce(citizen, 100, 200));
        Assert.Equal(30, store.Find(id)!.Nation);
        Assert.Equal(42, db.Nations.ScoresOf(id)[30]);
        Assert.Empty(db.Quests.Of(id).Finished);
        db.Items.Pay(3, 10001);
        Assert.Null(db.Quests.Renounce(citizen, 99, 200));
        Assert.Equal(10000L, db.Quests.Renounce(citizen, 100, 200));
        Assert.Null(db.Quests.Renounce(citizen, 100, 201));
        Assert.Equal(10000L, db.Items.Kamas(3));
        Assert.Equal(0, store.Find(id)!.Nation);
        Assert.Empty(db.Nations.ScoresOf(id));
        var merit = Assert.Single(db.Pacts.Ladder());
        Assert.Equal((0, 0, 80), (merit.Nation, merit.Merit, merit.Best));
        var saved = db.Quests.Of(id);
        Assert.Equal(200, saved.Finished[1323]);
        Assert.Contains(2440, saved.Goals);
    }
}
