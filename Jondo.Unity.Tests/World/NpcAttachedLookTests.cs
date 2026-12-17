using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>The fifth slot of a look, «category@index={look}»: what hangs from an NPC or a monster.</summary>
public sealed class NpcAttachedLookTests
{
    // Simple, of «Cultures et turpitudes», with his Arbabra; a mount with its rider; and a body with several pieces.
    private const string Simple = "{1|100,2157,276,316|3=12753737,4=7963691|43|1@0={266|||80}}";
    private const string Rider = "{3025||||2@0={2|30,2048|1=14854233,2=13485751|60}}";
    private const string Pieces = "{9339||||10@0={9451},11@0={9452},14@0={9455}}";

    [Fact]
    public void The_pet_of_a_look_is_read_with_its_own_bones_and_scale()
    {
        var look = Assert.Single(Npcs.Variantes(Simple));
        Assert.Equal(1, look.Bones);
        Assert.Equal(new long[] { 43 }, look.Scales);
        var pet = Assert.Single(look.Attached);
        Assert.Equal((1, 0), (pet.Category, pet.Index));
        Assert.Equal(266, pet.Look.Bones);
        Assert.Equal(new long[] { 80 }, pet.Look.Scales);
    }

    [Fact]
    public void A_rider_keeps_its_skins_and_every_piece_of_a_body_is_read()
    {
        var rider = Assert.Single(Assert.Single(Npcs.Variantes(Rider)).Attached);
        Assert.Equal(2, rider.Category);
        Assert.Equal(new long[] { 30, 2048 }, rider.Look.Skins);
        Assert.Equal(2, rider.Look.Colors.Length);
        Assert.Equal(new[] { 10, 11, 14 }, Assert.Single(Npcs.Variantes(Pieces)).Attached.Select(piece => piece.Category));
        Assert.Empty(Assert.Single(Npcs.Variantes("{58|||90}")).Attached);
    }

    [Fact]
    public void The_map_shows_what_hangs_from_the_look()
    {
        var sent = Assert.Single(MonsterMessages.Look(Simple, hardcore: false).SubEntities);
        Assert.Equal(SubEntityBindingPointCategory.HookPointCategoryPet, sent.BindingPointCategory);
        Assert.Equal(266, sent.SubEntityLook.Bones);
        Assert.Equal(SubEntityBindingPointCategory.HookPointCategoryMountDriver,
            Assert.Single(MonsterMessages.Look(Rider, hardcore: false).SubEntities).BindingPointCategory);
    }
}
