using Jondo.Unity.Server.Dofus2;
using Xunit;
using Party = Jondo.Unity.Server.Dofus2.Dofus2Alignment.Party;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Who may assault whom: the rule the 2.07 client uses to offer «Assault» in a character's menu.</summary>
public class Dofus2AlignmentTests
{
    private const int Neutral = 0, Bonta = 1, Brakmar = 2, Mercenary = 3;

    [Theory]
    [InlineData(Bonta, Brakmar, true)]
    [InlineData(Bonta, Neutral, true)]
    [InlineData(Bonta, Bonta, false)]
    [InlineData(Brakmar, Brakmar, false)]
    [InlineData(Mercenary, Mercenary, true)]
    [InlineData(Neutral, Bonta, false)]
    public void Sides_decide_who_may_assault_whom(int attacker, int target, bool may) =>
        Assert.Equal(may, Dofus2Alignment.MayAttack(new Party(attacker, 200, 0), new Party(target, 200, 0), mapAllows: true));

    [Fact]
    public void Dishonour_opens_its_bearer_to_everybody_and_everywhere()
    {
        Assert.True(Dofus2Alignment.MayAttack(new Party(Neutral, 200, 0), new Party(Bonta, 200, 1), mapAllows: true));
        Assert.True(Dofus2Alignment.MayAttack(new Party(Brakmar, 200, 0), new Party(Bonta, 200, 1), mapAllows: false));
        Assert.False(Dofus2Alignment.MayAttack(new Party(Brakmar, 200, 0), new Party(Bonta, 200, 0), mapAllows: false));
    }

    [Theory]
    [InlineData(100, 150, true)]
    [InlineData(100, 151, false)]
    [InlineData(101, 200, true)]
    public void A_low_level_cannot_assault_far_above_itself(int attacker, int target, bool may) =>
        Assert.Equal(may, Dofus2Alignment.MayAttack(new Party(Bonta, attacker, 0), new Party(Brakmar, target, 0), mapAllows: true));

    /// <summary>1,-9 is open country; the castle of Amakna is not, and the client greys «Assault» there.</summary>
    [Theory]
    [InlineData(777, true)]
    [InlineData(68551681, false)]
    public void The_map_says_whether_one_may_assault_there(long map, bool allowed)
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Maps.Open(client);
        Assert.Equal(allowed, Dofus2Maps.AllowsAggression(map));
    }
}
