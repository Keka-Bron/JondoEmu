using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

/// <summary>Old faces cannot be rendered on another breed/sex after remodeling.</summary>
public sealed class AppearanceHeadSafetyTests
{
    [Fact]
    public void Mismatched_faces_resolve_to_the_current_breed_and_gender_default()
    {
        const int pandawa = 12, sacrier = 11;
        int femalePanda = HeadTable.DefaultHeadId(pandawa, 1);
        int malePanda = HeadTable.DefaultHeadId(pandawa, 0);
        int femaleSacrier = HeadTable.DefaultHeadId(sacrier, 1);

        Assert.True(HeadTable.Fits(femalePanda, pandawa, 1));
        Assert.False(HeadTable.Fits(femalePanda, pandawa, 0));
        Assert.False(HeadTable.Fits(femalePanda, sacrier, 1));

        int pandaFemaleSkin = HeadTable.SkinFor(femalePanda, pandawa, 1);
        int pandaMaleSkin = HeadTable.SkinFor(malePanda, pandawa, 0);
        int sacrierFemaleSkin = HeadTable.SkinFor(femaleSacrier, sacrier, 1);
        Assert.True(pandaFemaleSkin > 0);
        Assert.True(pandaMaleSkin > 0);
        Assert.True(sacrierFemaleSkin > 0);
        Assert.Equal(pandaMaleSkin, HeadTable.SkinFor(femalePanda, pandawa, 0));
        Assert.Equal(sacrierFemaleSkin, HeadTable.SkinFor(femalePanda, sacrier, 1));
        Assert.Equal(sacrierFemaleSkin, HeadTable.SkinFor(-1, sacrier, 1));
        Assert.Equal(sacrierFemaleSkin, HeadTable.SkinFor(int.MaxValue, sacrier, 1));
    }

    [Fact]
    public void Rebuilt_appearance_keeps_the_correct_body_and_head_when_saved_head_is_stale()
    {
        int incorrectHead = HeadTable.DefaultHeadId(12, 1);
        var character = new DbCharacter
        {
            Id = 0, Name = "Palette-Guard-Test", Breed = 11, Sex = 1,
            Level = 80, HeadId = incorrectHead
        };
        var body = CharacterLookBuilder.Build(character, CharacterLookPurpose.Bare);
        var breed = BreedLookCatalog.Get(11, 1);
        Assert.NotNull(breed);
        Assert.Equal(2, body.Skins.Count);
        Assert.Equal((int)breed!.Skins[0], body.Skins[0]);
        Assert.Equal(HeadTable.SkinFor(HeadTable.DefaultHeadId(11, 1), 11, 1), body.Skins[1]);
        Assert.DoesNotContain(HeadTable.SkinFor(incorrectHead, 12, 1), body.Skins);
    }

    [Fact]
    public void Pure_black_skin_color_remains_valid_when_explicitly_chosen()
    {
        var colors = CharacterColors.FromRgb([0, 0xFFFFFF, -1, -1, -1, -1]);
        int[] resolved = colors.Resolve(BreedLookCatalog.Get(12, 1)!.Colors);
        Assert.Equal(0, resolved[0]);
        Assert.Equal(0xFFFFFF, resolved[1]);
        Assert.Equal((int)BreedLookCatalog.Get(12, 1)!.Colors[2], resolved[2]);
    }
}
