using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class Valonia2471SpawnTests
{
    [Fact]
    public void Layered_content_keeps_one_real_Gidrud_Viggo_Erika_and_all_five_new_quest_placements()
    {
        var messages = new List<string>();
        var content = NpcSpawnContent.Load(Paths.WorldNpcsJson,
            Paths.ContentFile(NpcSpawnContent.AuthoredFile), messages.Add,
            Paths.WorldNpcsDerivedJson, Paths.ContentFile(NpcSpawnContent.OfficialFile));
        Assert.Empty(messages);
        (int Npc, long Map, int Cell, ContentLayer Layer)[] expected =
        [
            (6842, 225968897, 369, ContentLayer.Base),
            (6845, 225968899, 371, ContentLayer.Base),
            (6846, 225968899, 384, ContentLayer.Base),
            (6843, 226492929, 313, ContentLayer.Authored),
            (6843, 225968645, 315, ContentLayer.Authored),
            (6843, 226493185, 315, ContentLayer.Authored),
            (6843, 226496003, 358, ContentLayer.Authored),
            (6883, 223346688, 148, ContentLayer.Authored)
        ];
        foreach (var placement in expected)
        {
            var row = Assert.Single(content.Rows.Where(r =>
                r.Key.NpcId == placement.Npc && r.Key.MapId == placement.Map));
            Assert.Equal(placement.Cell, row.Value.Value.Cell);
            Assert.Equal(placement.Layer, row.Value.From.Layer);
        }
        var gidrud = Assert.Single(content.Values.Where(r => r.NpcId == 6842 && r.MapId == 225968897));
        Assert.Contains("Qa=2471", gidrud.Criterion);
    }
}
