using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content;

/// <summary>Content fixes for two player reports of 13/12: Rathrosk standing twice, and the Sidekick Inn bar with no shop.</summary>
public sealed class BugReports1312ContentTests
{
    private const long RestingField = 190843396;
    private const int Rathrosk = 4418;

    /// <summary>
    /// «Légende d'automne» (1991): the derived row (cell 231, any time the quest is under way) and the
    /// authored one (cell 276, after the dragon flees) both showed once the dragon had fled: two Rathrosks.
    /// </summary>
    [Fact]
    public void Rathrosk_stands_once_at_the_knights_tomb()
    {
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile), null,
            Paths.WorldNpcsDerivedJson, Paths.ContentFile(NpcSpawnContent.OfficialFile));

        var rows = store.Rows.Where(r => r.Key.MapId == RestingField && r.Key.NpcId == Rathrosk).ToList();

        Assert.Single(rows);
        Assert.Equal(276, rows[0].Key.Cell);
        Assert.Equal("Qa=1991&Qo>14071", rows[0].Value.Value.Criterion);
    }

    /// <summary>Gobswallop (7092), the Sidekick Inn's bartender: trade opened an empty shop, so nothing opened.</summary>
    [Fact]
    public void Gobswallop_sells_the_two_beers_the_client_names()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/shops.json")));
        var shop = doc.RootElement.GetProperty("shops").EnumerateArray()
            .Single(s => s.GetProperty("npc").GetInt32() == 7092);

        var gids = shop.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("gid").GetInt32()).ToList();

        Assert.Equal(new[] { 28331, 28332 }, gids);   // Sidekick Ale, Non-Alcoholic Half-Pint
    }
}
