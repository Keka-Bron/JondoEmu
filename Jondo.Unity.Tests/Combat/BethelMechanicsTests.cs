using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class BethelMechanicsTests
{
    private const int Bethel = 5110, Monolith = 5121, Dagon = 5123;
    private const int Necronyx = 9348, ContractDeath = 9543, MonolithBehaviour = 9559;
    private const int WarmBreath = 9568, OrdinaryAttack = 12993;

    private static Fighter Actor(long id, int cell, int monster = 0) => new()
    {
        Id = id, CellId = cell, IsMonster = monster != 0, MonsterId = monster,
        MaxHP = 19000, CurrentHP = 19000, Level = 200, MaxAP = 12, CurrentAP = 12,
        MaxMP = 6, CurrentMP = 6, Intelligence = 300
    };

    private static int AtDistance(int cell, int distance) => Enumerable.Range(0, 560)
        .First(c => MapGeometry.IsValid(c) && MapGeometry.Distance(cell, c) == distance);

    private static Task Cast(FightInstance fight, Fighter caster, int spell, Fighter target, int grade = 1)
        => FightHandler.CastEffectsAsync(null, fight, caster, spell, grade, target, target.CellId,
            false, EffectEngine.EfectosSorteados(spell, grade, false));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bethel_death_wipes_the_party_only_without_necronyx(bool marked)
    {
        Assert.Contains(SpellEffects.De(ContractDeath, 1), row => row.EffectId == 141);
        var f = new FightInstance(1, 990_005_110);
        var p = Actor(1, 300); var ally = Actor(2, 301); var boss = Actor(-1, 302, Bethel);
        f.AddPlayer(p); f.AddPlayer(ally); f.AddMonster(boss); f.StartFight();
        if (marked)
        {
            var outcomes = EffectEngine.Resolver(f, p, Necronyx, 1, boss, EffectEngine.AlLanzar,
                f.RoundNumber, celdaApuntada: boss.CellId);
            Assert.Contains(outcomes, o => o.AcabaElTurno);
            Assert.Contains(571, boss.Buffs.Estados);
        }
        var death = EffectEngine.Resolver(f, boss, ContractDeath, 1, boss, EffectEngine.AlLanzar,
            f.RoundNumber, celdaApuntada: boss.CellId);
        var killed = death.Where(o => o.Fulmina).Select(o => o.Sobre.Id).ToArray();
        if (marked) Assert.Empty(killed);
        else { Assert.Contains(p.Id, killed); Assert.Contains(ally.Id, killed); }
    }

    [Fact]
    public async Task The_monolith_shields_against_ranged_but_not_melee_damage()
    {
        var f = new FightInstance(1, 990_005_111);
        var p = Actor(1, 300); var monolith = Actor(-1, 302, Monolith);
        f.AddPlayer(p); f.AddMonster(monolith); f.StartFight();
        await Cast(f, monolith, MonolithBehaviour, monolith);
        Assert.True(SpellStates.ShieldsFromBlow(monolith, 3));
        Assert.False(SpellStates.ShieldsFromBlow(monolith, 1));
    }

    [Fact]
    public async Task The_real_dagon_template_is_controllable_and_can_use_warm_breath()
    {
        var recipe = Summons.De(Dagon, 1);
        Assert.NotNull(recipe);
        Assert.Contains((WarmBreath, 1), recipe.Hechizos);
        Assert.Contains((9570, 2), recipe.Hechizos);
        var fight = new FightInstance(1, 990_005_113);
        var owner = Actor(1, 300);
        var boss = Actor(-1, 302, Bethel);
        var dagon = Actor(-2, 303, Dagon);
        Summons.Characteristics(dagon, recipe, owner);
        dagon.Invocador = owner.Id;
        fight.AddPlayer(owner);
        fight.AddMonster(boss);
        fight.JoinBeside(dagon);
        fight.StartFight();
        owner.CellId = AtDistance(boss.CellId, 2);
        dagon.CellId = AtDistance(boss.CellId, 1);
        Assert.True(dagon.JuegaTurno);
        Assert.True(dagon.ControlledBy(owner.Id));
        Assert.False(dagon.ControlledBy(2));
        Assert.Equal(recipe.Hechizos, dagon.HechizosDeInvocado);
        Assert.Equal(10, dagon.MaxAP);
        Assert.Equal(4, dagon.MaxMP);
        Assert.Equal(1600, dagon.MaxHP);
        boss.Buffs.PonerEstado(56);
        int before = boss.CurrentHP;
        await Cast(fight, dagon, WarmBreath, boss);
        Assert.True(boss.CurrentHP < before);
        Assert.True(SpellStates.ShieldsFromBlow(boss, 1));
    }

    [Fact]
    public async Task Single_target_eniripsa_heal_does_not_strike_adjacent_bethel()
    {
        var fight = new FightInstance(1, 990_005_114);
        var healer = Actor(1, 300);
        healer.Agility = 100000;
        healer.Chance = 100000;
        var boss = Actor(-1, 302, Bethel);
        var dagon = Actor(-2, 303, Dagon);
        Summons.Characteristics(dagon, Summons.De(Dagon, 1), healer);
        dagon.Invocador = healer.Id;
        fight.AddPlayer(healer);
        fight.AddMonster(boss);
        fight.JoinBeside(dagon);
        fight.StartFight();
        healer.CellId = AtDistance(boss.CellId, 2);
        dagon.CellId = AtDistance(boss.CellId, 1);
        boss.Buffs.PonerEstado(56);
        int bossLife = boss.CurrentHP, healerLife = healer.CurrentHP;
        dagon.CurrentHP = 100;
        // Mot plaisantin: single-cell air damage on enemies, healing on allies.
        await Cast(fight, healer, 25879, dagon, 3);
        Assert.Equal(dagon.MaxHP, dagon.CurrentHP);
        Assert.Equal(bossLife, boss.CurrentHP);
        Assert.Equal(healerLife, healer.CurrentHP);
        Assert.True(SpellStates.ShieldsFromBlow(boss, 1));
    }

    [Fact]
    public async Task Warm_breath_from_the_allied_dagon_damages_invulnerable_bethel()
    {
        var f = new FightInstance(1, 990_005_112);
        var p = Actor(1, 300); var boss = Actor(-1, 302, Bethel); var dagon = Actor(-2, 303, Dagon);
        dagon.Invocador = p.Id;
        f.AddPlayer(p); f.AddMonster(boss); f.JoinBeside(dagon); f.StartFight();
        p.CellId = AtDistance(boss.CellId, 2); dagon.CellId = AtDistance(boss.CellId, 1);
        boss.Buffs.PonerEstado(56);
        Assert.True(SpellStates.ShieldsFromBlow(boss, 1));
        int before = boss.CurrentHP;
        await Cast(f, p, OrdinaryAttack, boss, 3);
        Assert.Equal(before, boss.CurrentHP);
        await Cast(f, dagon, WarmBreath, boss);
        Assert.True(boss.CurrentHP < before, "The actual Dagon breath must pass Bethel's invulnerability.");
        Assert.True(SpellStates.ShieldsFromBlow(boss, 1), "Bethel must remain protected after the breath.");
        int after = boss.CurrentHP;
        await Cast(f, p, OrdinaryAttack, boss, 3);
        Assert.Equal(after, boss.CurrentHP);
    }
}
