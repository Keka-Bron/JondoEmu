using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public class WindElementalTests
{
    private static Fighter Elemental(long id, int grade = 2, int team = FightInstance.Rojos) =>
        new() { Id = id, IsMonster = true, MonsterId = WindElemental.Monster,
                TeamId = team, GradeIndex = grade, MaxHP = 100, CurrentHP = 0 };

    [Fact]
    public void The_elemental_divides_through_three_generations_even_after_erosion()
    {
        var fight = new FightInstance(1, WindElemental.Map);
        var root = Elemental(-1);
        Assert.Equal((2, 5000), WindElemental.OnDeath(fight, root));
        Assert.Null(WindElemental.OnDeath(fight, root));
        for (int i = 0; i < 2; i++)
        {
            var half = Elemental(-10-i, 1);
            WindElemental.Register(fight, half, 5000);
            Assert.Equal((1, 2500), WindElemental.OnDeath(fight, half));
            for (int j = 0; j < 2; j++)
            {
                var quarter = Elemental(-20-2*i-j, 0);
                WindElemental.Register(fight, quarter, 2500);
                Assert.Equal((1, 1000), WindElemental.OnDeath(fight, quarter));
                for (int k = 0; k < 2; k++)
                {
                    var eighth = Elemental(-30-4*i-2*j-k, 0);
                    WindElemental.Register(fight, eighth, 1000);
                    Assert.Null(WindElemental.OnDeath(fight, eighth));
                }
            }
        }
    }

    [Theory]
    [InlineData(WindElemental.Map)]
    [InlineData(175244804L)]
    public async Task Death_cleanup_preserves_the_fragments_and_victory_waits_for_the_last_one(long combatMap)
    {
        Assert.NotNull(Summons.De(WindElemental.Monster, 1));
        Assert.NotNull(Summons.De(WindElemental.Monster, 2));
        var fight = new FightInstance(1836001, combatMap) { RoleplayMapId = WindElemental.Map };
        var player = new Fighter { Id = 1836001001, CellId = 300, MaxHP = 5000,
                                   CurrentHP = 5000, Level = 200 };
        var root = Elemental(-2);
        root.Conducta = (7816, 2);
        root.CellId = 200;
        root.MaxHP = root.CurrentHP = 7500;
        var jeanne = new Fighter { Id = -1, IsMonster = true, MonsterId = 4745,
            TeamId = FightInstance.Azules, CellId = 270, MaxHP = 1, CurrentHP = 1,
            Conducta = (7792, 1) };
        fight.AddPlayer(player);
        fight.AddPlayer(jeanne);
        fight.AddMonster(root);
        fight.StartFight();
        Assert.NotEmpty(SpellEffects.De(7792, 1));
        Assert.NotEmpty(SpellEffects.De(7816, 2));
        await FightHandler.LanzarLaConductaAsync(null, fight, jeanne);
        await FightHandler.LanzarLaConductaAsync(null, fight, root);
        Assert.True(jeanne.Buffs.TieneEstado(56));
        Assert.Equal(2, fight.Azul.Count);
        Assert.Single(fight.Rojo);

        foreach (var generation in new[] { (Count: 1, Life: 7500), (Count: 2, Life: 5000),
                                           (Count: 4, Life: 2500), (Count: 8, Life: 1000) })
        {
            var living = fight.Rojo.Where(f => f.IsAlive).ToArray();
            Assert.Equal(generation.Count, living.Length);
            Assert.Equal(living.Length, living.Select(f => f.CellId).Distinct().Count());
            Assert.All(living, f =>
            {
                Assert.Equal(generation.Life, f.MaxHP);
                Assert.False(f.EsInvocado);
                Assert.Contains(f, fight.TurnOrder);
            });
            foreach (var fallen in living)
            {
                // Real death dispatch first fires native X reactions; those must
                // not duplicate the hostile family created by our local hook.
                await FightHandler.TestKillAsync(null, fight, fallen, player);
                int countAfterDeath = fight.Rojo.Count;
                await FightHandler.CaenSusInvocadosAsync(null, fight, fallen);
                Assert.Equal(countAfterDeath, fight.Rojo.Count);
                fight.CheckFightEnd();
                if (fight.Rojo.Any(f => f.IsAlive)) Assert.Equal(-1, fight.WinnerTeamId);
            }
        }
        Assert.Equal(2, fight.Azul.Count);
        Assert.Equal(15, fight.Rojo.Count);
        Assert.DoesNotContain(fight.Rojo, f => f.IsAlive);
        Assert.Equal(FightInstance.Azules, fight.WinnerTeamId);
    }

    [Fact]
    public void No_other_map_monster_or_ally_splits()
    {
        var fight = new FightInstance(2, WindElemental.Map);
        Assert.Null(WindElemental.OnDeath(new FightInstance(3, 1), Elemental(-1)));
        Assert.Null(WindElemental.OnDeath(
            new FightInstance(4, WindElemental.Map) { RoleplayMapId = 1 }, Elemental(-1)));
        Assert.Null(WindElemental.OnDeath(fight, Elemental(-2, team: FightInstance.Azules)));
        Assert.Null(WindElemental.OnDeath(fight, Elemental(-3, grade: 1)));
        var other = Elemental(-4);
        other.MonsterId = 4745;
        Assert.Null(WindElemental.OnDeath(fight, other));
        var summon = Elemental(-5);
        summon.Invocador = -6;
        Assert.Null(WindElemental.OnDeath(fight, summon));
        Assert.Equal((2, 5000), WindElemental.OnDeath(fight, Elemental(-1)));

        var jeanne = new Fighter { IsMonster = true, MonsterId = 4745, TeamId = FightInstance.Azules };
        Assert.False(WindElemental.InitialElementalAlreadyPlaced(fight, jeanne, WindElemental.Monster));
        fight.AddMonster(Elemental(-10));
        Assert.False(WindElemental.InitialElementalAlreadyPlaced(fight, jeanne, 4740));
        fight.RoleplayMapId = 1;
        Assert.False(WindElemental.InitialElementalAlreadyPlaced(fight, jeanne, WindElemental.Monster));
    }
}
