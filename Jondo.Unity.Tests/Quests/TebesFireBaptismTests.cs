using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("MapManager")]
public sealed class TebesFireBaptismTests
{
    [Fact]
    public void Native_chain_preserves_talk_delivery_and_discovery_types()
    {
        QuestEngine.Load(); QuestEngine.ReloadContent();
        Assert.All(Enumerable.Range(12422,12),o=>Assert.Equal(1864,QuestEngine.Bindings.Of(o)!.QuestId));
        Assert.All(new[]{12422,12423,12424,12425,12427,12430,12433},o=>Assert.Equal(QuestBindingKind.Order,QuestEngine.Bindings.Of(o)!.Kind));
        Assert.Equal(18850,QuestEngine.Book!.Objective(12424)!.ItemId);
        Assert.Equal(2,QuestEngine.Book!.Objective(12424)!.ItemCount);
        Assert.True(QuestEngine.Book!.Objective(12424)!.ConsumesItems);
        Assert.Equal(0,NpcDialogues.For(3885,181143562)!.Line(27513)!.Choice(33024)!.Takes);
        Assert.Equal(new[]{(18849,1)},QuestEngine.Bindings.Of(12424)!.Gives);
    }
    [Fact]
    public void Sword_fishing_requires_rod_and_uses_native_water_props()
    {
        var b=QuestEngine.Bindings.Of(12426)!;
        Assert.Equal(QuestBindingKind.Click,b.Kind);
        Assert.Equal(new[]{(18849,1)},b.Requires);
        Assert.Equal(new[]{(18852,1)},b.Gives);
        Assert.Equal(new[]{(181144586L,510360),(181144586L,510361)},b.Elements);
        Assert.Equal(352,b.SkillId);
    }
    [Fact]
    public void Furnace_and_cart_transform_sword_once_in_native_order()
    {
        var b=QuestEngine.Bindings.Of(12430)!;
        Assert.Equal(new[]{12429},b.AfterObjectives);
        Assert.True(b.SpendsRequired);
        Assert.Equal(new[]{(18852,1)},b.Requires);
        Assert.Equal(new[]{(19105,1)},b.Gives);
        var cart=QuestEngine.Bindings.Of(12432)!;
        Assert.Equal(new[]{(180486656L,510920)},cart.Elements);
        Assert.Equal(new[]{(19105,1)},cart.Requires);
        Assert.Equal(new[]{(18853,1)},cart.Gives);
        Assert.True(cart.SpendsRequired);
        Assert.Equal(new[]{12431},cart.AfterObjectives);
        var finish=NpcDialogues.For(3895,181145610)!.Line(27509)!.Choice(33033)!;
        Assert.Equal(12433,finish.Completes);
        Assert.Equal(18853,finish.Holds);
        Assert.Equal(0,finish.Takes);
    }
}
