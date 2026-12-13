using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Xunit;

namespace Jondo.Unity.Tests.Content;

/// <summary>
/// The ghost form of «El silencio es áureo» (2051): Thanatena hands over «Muerte aparente» (20341, a roleplay
/// buff that does not count fights, so a fight takes it away), whose appearance 1398 has a look.
/// </summary>
public sealed class GhostFormContentTests
{
    private const int GhostItem = 20341;

    [Fact]
    public void The_ghost_appearance_has_a_look()
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile("world/appearance_looks.json")));
        Assert.True(doc.RootElement.GetProperty("looks").TryGetProperty("1398", out var entry));
        Assert.False(string.IsNullOrEmpty(entry.GetProperty("look").GetString()));
        Assert.False(doc.RootElement.GetProperty("unresolved").TryGetProperty("1398", out _));
    }

    [Theory]
    [InlineData(40041)]
    [InlineData(40040)]
    public void Thanatena_hands_over_the_ghost_form(int reply)
    {
        using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Paths.ContentFile("npcs/dialogues.json")));
        var tree = doc.RootElement.GetProperty("dialogues").EnumerateArray()
            .Single(t => t.GetProperty("npc").GetInt32() == 4076 && t.GetProperty("map").GetInt64() == 195300364);
        var gives = tree.GetProperty("lines").EnumerateArray()
            .SelectMany(l => l.GetProperty("choices").EnumerateArray())
            .Where(c => c.GetProperty("reply").GetInt32() == reply && c.TryGetProperty("gives", out var g) && g.GetInt32() == GhostItem);
        Assert.NotEmpty(gives);
    }
}
