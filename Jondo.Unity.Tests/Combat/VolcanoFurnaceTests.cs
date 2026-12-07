using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class VolcanoFurnaceTests
{
    [Fact]
    public async Task Native_furnace_loses_life_only_when_player_ends_turn_near_it()
    {
        Assert.Contains(SpellEffects.De(8865,1), row => row.EffectId == 144 && row.DiceNum == 600);
        var player = new Fighter { Id = 987654321, TeamId = 0, Level = 200, MaxHP = 100000, CurrentHP = 100000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Initiative = 1000 };
        var furnace = new Fighter { Id = -1, TeamId = 1, MonsterId = 4899, IsMonster = true, Level = 180, MaxHP = 4000, CurrentHP = 4000, MaxAP = 0, CurrentAP = 0, MaxMP = 0, CurrentMP = 0, Initiative = 1, Conducta = (8864,1) };
        var fight = new FightInstance(4899, 173018117);
        fight.AddPlayer(player); fight.AddMonster(furnace);
        furnace.CellId = 300; player.CellId = 100;
        fight.StartFight();
        await FightHandler.LanzarLaConductaAsync(null, fight, furnace);
        fight.CloseTheStart();
        Assert.True(SpellStates.IsInvulnerable(furnace));
        await FightHandler.DispararAsync(null, fight, player, EffectEngine.AlAcabarElTurno);
        Assert.Equal(4000,furnace.CurrentHP);
        player.CellId = MapGeometry.GetNeighbors(furnace.CellId).First(MapGeometry.IsValid);
        await FightHandler.DispararAsync(null, fight, player, EffectEngine.AlAcabarElTurno);
        Assert.Equal(3400,furnace.CurrentHP);
        Assert.True(SpellStates.IsInvulnerable(furnace));
        var blow = new SpellEffect { EffectId = 144, DiceNum = 500, DiceSide = 500, TargetMask = "A" };
        await FightHandler.UnGolpeAsync(null, fight, player, 1, blow, 0, furnace, 500, 0, false);
        Assert.Equal(3400,furnace.CurrentHP);
    }
}
