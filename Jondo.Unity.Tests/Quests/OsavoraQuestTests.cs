using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public class OsavoraQuestTests
{
    private static NpcFights.Fight Fight(int npc, int reply)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Paths.ContentDir, "fights", "npc_fights.json")));
        var row = doc.RootElement.GetProperty("fights").EnumerateArray().Single(r =>
            r.TryGetProperty("npc", out var n) && n.GetInt32() == npc &&
            r.TryGetProperty("reply", out var a) && a.GetInt32() == reply);
        return NpcFights.Parse(row);
    }

    [Fact]
    public void The_commander_leads_forty_attackers_in_five_waves()
    {
        var attack = Fight(7770, 80567);
        Assert.Equal(234751491L, attack.MapId);
        Assert.Equal("Qa=2534&Qo<19446", attack.Criterion);
        Assert.False(attack.Solo);
        Assert.Equal(new[] { 8188, 8188, 8189, 8190, 8190, 8191, 8191, 8192 },
            attack.Monsters.Select(m => m.Monster).OrderBy(i => i).ToArray());
        Assert.Equal(4, attack.Waves.Count);
        Assert.All(attack.Waves, wave =>
        {
            Assert.Equal(4, wave.Turns);
            Assert.Equal(new[] { 8188, 8188, 8189, 8189, 8190, 8190, 8191, 8191 },
                wave.Monsters.Select(m => m.Monster).OrderBy(i => i).ToArray());
        });

        var book = QuestBindingContent.Load(Path.Combine(Paths.ContentDir, "quests", "objectives.json"));
        var victory = book.Of(19446)!;
        Assert.Equal(attack.MapId, victory.MapId);
        Assert.True(victory.ClosesOnWin);
        Assert.False(victory.NamesOneOf(id => id != 8192));
        Assert.False(victory.NamesOneOf(id => id == 8192));
        Assert.True(victory.NamesOneOf(id => attack.Monsters.Any(m => m.Monster == id)));
    }
}
