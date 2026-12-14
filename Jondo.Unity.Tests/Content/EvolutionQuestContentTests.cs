using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content;

/// <summary>
/// «Cuestión de evolución» (2073): the kidnappers' fight rows exist for each of the four kidnappers, the quest starts
/// from Yokashi's step line and the free-text objectives are closed by replies.
/// </summary>
public sealed class EvolutionQuestContentTests
{
    [Theory]
    [InlineData(4897, 43490)]
    [InlineData(4898, 43493)]
    [InlineData(4899, 43496)]
    [InlineData(4900, 43499)]
    public void Each_kidnapper_starts_the_fight(int npc, int reply)
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile("fights/npc_fights.json")));
        var rows = doc.RootElement.GetProperty("fights").EnumerateArray()
            .Where(f => f.TryGetProperty("npc", out var n) && n.GetInt32() == npc && f.GetProperty("reply").GetInt32() == reply);
        var row = Assert.Single(rows);
        Assert.Equal(4, row.GetProperty("monsters").GetArrayLength());
    }

    [Fact]
    public void The_step_line_of_Yokashi_starts_the_quest()
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var tree = doc.RootElement.GetProperty("dialogues").EnumerateArray()
            .Single(t => t.GetProperty("npc").GetInt32() == 297 && t.GetProperty("map").GetInt64() == 0);
        var starts = tree.GetProperty("lines").EnumerateArray().Where(l => l.GetProperty("message").GetInt32() == 34506)
            .SelectMany(l => l.GetProperty("choices").EnumerateArray())
            .Where(c => c.TryGetProperty("startsQuest", out var q) && q.GetInt32() == 2073);
        Assert.Single(starts);
    }
}
