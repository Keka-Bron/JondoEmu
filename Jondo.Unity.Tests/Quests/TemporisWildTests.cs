using Xunit;
using Spawn = Jondo.Unity.Server.Managers.MobSpawnManager;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisWildTests
{
    private static Spawn.MonsterData Wild() => new()
    {
        Id = 7557, Look = "{6912}", Grades = [new() {Level = 1}, new() {Level = 1}]
    };
    private static Spawn.MobMember Flame() => new()
    {
        Monster = new() {Id = 3270, Look = "{}"}, Level = 5, GradeIndex = 4
    };

    [Theory]
    [InlineData(0, 7557, 1, 1)]
    [InlineData(1, 3270, 4, 5)]
    [InlineData(2, 3270, 4, 5)]
    [InlineData(3, 3270, 4, 5)]
    [InlineData(4, 3270, 4, 5)]
    public void OneTicketPerSpecies(int roll, int id, int grade, int level)
    {
        Spawn.MobGroup group = new() { Members = [Flame()] };
        Spawn.RollOsatopiaWild(group, [3270,3271,3272,3273], Wild(), n => { Assert.Equal(5,n); return roll; });
        var member = Assert.Single(group.Members);
        Assert.Equal(id, member.Monster.Id);
        Assert.Equal(level, member.Level);
        Assert.Equal(grade, member.GradeIndex);
    }

    [Fact]
    public void EverySlotDrawnOnceButSpecialMembersSurvive()
    {
        var special = Flame();
        special.Monster.Id = 999;
        Spawn.MobGroup group = new() { Members = [special, Flame(), Flame()] };
        int i = 0;
        Spawn.RollOsatopiaWild(group, [3270], Wild(), n => { Assert.Equal(2,n); return i++; });
        Assert.Equal(2, i);
        Assert.Same(special, group.Members[0]);
        Assert.Equal(7557,group.Members[1].Monster.Id);
        Assert.Equal(3270,group.Members[2].Monster.Id);
        Spawn.RollOsatopiaWild(group, [3270], Wild(), _ => throw new System.Exception("Duplicate roll"));
    }

    [Theory]
    [InlineData(20663,444)]
    [InlineData(444,444)]
    [InlineData(445,445)]
    [InlineData(0,0)]
    public void ClientFields(int current, int historical)
        => Assert.Equal(historical,Jondo.Unity.Server.Managers.OsatopiaSeason.Habitat(current));

    [Fact]
    public void NoQuestGroupOrIncompleteData()
    {
        var old = Flame();
        Spawn.MobGroup group = new() { QuestSpawn = true, Members = [old] };
        static int Fail(int _) => throw new System.Exception("Unexpected roll");
        Spawn.RollOsatopiaWild(group, [3270], Wild(), Fail);
        group.QuestSpawn = false;
        Spawn.RollOsatopiaWild(group, [], Wild(), Fail);
        var invalid = Wild();
        invalid.Grades.Clear();
        Spawn.RollOsatopiaWild(group, [3270], invalid, Fail);
        Assert.Same(old,Assert.Single(group.Members));
    }
}
