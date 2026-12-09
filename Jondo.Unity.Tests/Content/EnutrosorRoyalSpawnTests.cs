using Jondo.Unity.Launcher;
using Jondo.Unity.World.Content;
using Xunit;

namespace Jondo.Unity.Tests.Content;

public sealed class EnutrosorRoyalSpawnTests
{
    [Theory]
    [InlineData(2366, 384, 283)]
    [InlineData(2367, 370, 312)]
    [InlineData(2368, 371, 341)]
    public void MineBanditHasOneAccessibleConditionalAuthoredPlacement(int npc, int oldCell, int cell)
    {
        const long map = 131859969;
        var store = NpcSpawnContent.Load(null, Paths.ContentFile(NpcSpawnContent.AuthoredFile));
        Assert.Contains(new NpcSpawnKey(map, npc, oldCell), store.ErasedKeys);
        Assert.False(store.TryGet(new NpcSpawnKey(map, npc, oldCell), out _));
        Assert.True(store.TryGet(new NpcSpawnKey(map, npc, cell), out var row));
        Assert.Equal("Qa=1493&Qo>8395&Qo<8401", row.Value.Criterion);
        Assert.Equal(cell, row.Value.Cell);
    }
}
