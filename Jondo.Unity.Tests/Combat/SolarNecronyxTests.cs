using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class SolarNecronyxTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solar_death_effect_only_strikes_players_when_necronyx_is_absent(bool mark)
    {
        // Use the installed 3.6.10.11 spell rows, not a mock or a newer client patch.
        Assert.Contains(SpellEffects.De(9348,1),row=>row.EffectId==1031);
        Assert.Contains(SpellEffects.De(9415,3),row=>row.EffectId==141);
        var fight=new FightInstance(1,990_005_101);
        var player=new Fighter{Id=1,TeamId=0,CellId=214,MaxHP=10000,CurrentHP=10000,Level=200,MaxAP=12,CurrentAP=12};
        var ally=new Fighter{Id=2,TeamId=0,CellId=215,MaxHP=10000,CurrentHP=10000,Level=200,MaxAP=12,CurrentAP=12};
        var boss=new Fighter{Id=-1,TeamId=1,CellId=200,MaxHP=19000,CurrentHP=19000,Level=200,IsMonster=true,MonsterId=5100};
        fight.AddPlayer(player);fight.AddPlayer(ally);fight.AddMonster(boss);fight.StartFight();
        if(mark)
        {
            var outcomes=EffectEngine.Resolver(fight,player,9348,1,boss,EffectEngine.AlLanzar,fight.RoundNumber,celdaApuntada:boss.CellId);
            Assert.Contains(outcomes,o=>o.AcabaElTurno);
            Assert.Contains(571,boss.Buffs.Estados);
        }
        var death=EffectEngine.Resolver(fight,boss,9415,3,boss,EffectEngine.AlLanzar,fight.RoundNumber,celdaApuntada:boss.CellId);
        var struck=death.Where(o=>o.Fulmina).Select(o=>o.Sobre.Id).ToArray();
        if(mark) Assert.Empty(struck);
        else
        {
            Assert.Contains(player.Id,struck);
            Assert.Contains(ally.Id,struck);
        }
    }
}
