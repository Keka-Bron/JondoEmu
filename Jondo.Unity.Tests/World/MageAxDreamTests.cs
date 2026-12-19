using System.Linq;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class MageAxDreamTests
{
    [Theory]
    [InlineData(2, 4, true, false, true, false)]
    [InlineData(3, 3, true, false, true, false)]
    [InlineData(3, 4, false, false, true, false)]
    [InlineData(3, 4, true, true, true, false)]
    [InlineData(3, 4, true, false, false, false)]
    [InlineData(3, 4, true, false, true, true)]
    public void The_fragment_requires_a_cleared_tier_two_combat_and_the_pending_objective(
        int difficulty, int row, bool cleared, bool souvenir, bool pending, bool expected)
    {
        var dream = new Dreams.Sueno
        {
            CharacterId = 1, Nombre = "Test", Dificultad = difficulty, Seed = "ABCDEFGH", FromSouvenir = souvenir
        };
        bool visible = Enumerable.Range(1, 40).Any(id =>
        {
            var room = new Dreams.Sala { Id = id, Fila = row, Hecha = cleared };
            room.Miembros.Add((492, 1));
            return Dreams.MageAxFragmentOf(dream, room, objective => pending && objective == 14949) == 4901;
        });
        Assert.Equal(expected, visible);
    }
}
