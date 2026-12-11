using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public class TalKashaResurrectionTests
{
    private const long Room = 176164864, Arena = 176164868;
    private const int Curse = 7868, Glyph = 8145;
    private sealed record Setup(FightInstance Fight, Fighter Player, Fighter Boss, Fighter[] Companions);

    private static async Task<Setup> StartAsync(int companions)
    {
        Assert.NotEmpty(SpellEffects.De(Curse, 1));
        MobSpawnManager.EnsureMonsterData();
        if (MapManager.GetFightWalkable(Arena) == null) MapManager.Initialize();
        Assert.NotNull(MapManager.GetFightWalkable(Arena));
        var fight = new FightInstance(9_918_330 + companions, Room, Arena);
        var player = new Fighter
        {
            Id = 13825569, TeamId = 0, CellId = 387, Level = 200,
            MaxHP = 100000, CurrentHP = 100000, MaxAP = 15, CurrentAP = 15,
            MaxMP = 10, CurrentMP = 10, Initiative = 10000,
        };
        Fighter Monster(int template, long id, int cell)
        {
            var data = MobSpawnManager.GetMonsterData(template);
            Assert.NotNull(data);
            return FightHandler.BuildMonsterFighter(new MobSpawnManager.MobMember
                { Monster = data, GradeIndex = 0 }, id, cell);
        }
        var boss = Monster(4744, -1, 203);
        var templates = new[] { 4741, 4743, 4739 };
        var mobs = Enumerable.Range(0, companions).Select(i => Monster(templates[i], -2 - i, 205 + i)).ToArray();
        fight.AddPlayer(player); fight.AddMonster(boss);
        foreach (var mob in mobs) fight.AddMonster(mob);
        fight.StartFight();
        foreach (var mob in fight.Todos.Where(f => f.IsMonster).ToList())
            await FightHandler.LanzarLaConductaAsync(null, fight, mob);
        fight.CloseTheStart();
        Assert.True(boss.Buffs.TieneEstado(56));
        return new(fight, player, boss, mobs);
    }

    private static async Task KillAsync(Setup s, Fighter target)
    {
        await FightHandler.HurtAsync(null, s.Fight, s.Player, 1, 1, target, target.CellId,
            tirada: new[] { new SpellEffect
            {
                EffectId = 100, EffectUid = 91833001, DiceNum = 100000, DiceSide = 100000,
                Element = 0, TargetMask = "a,A",
            } });
        Assert.False(target.IsAlive);
        Assert.Contains(target, s.Fight.Muertos);
    }

    private static Task ReviveAsync(Setup s) =>
        FightHandler.AplicarEfectosAsync(null, s.Fight, s.Boss, Curse, 6, s.Boss,
            EffectEngine.AlLanzar, s.Boss.CellId, conducta: true);

    [Fact]
    public async Task Native_resurrection_state_fires_the_preserved_hook_as_the_revived_monster()
    {
        var s = await StartAsync(1);
        var mob = s.Companions.Single();
        var row = Assert.Single(SpellEffects.De(Curse, 1).Where(r =>
            r.EffectId == 792 && r.DiceNum == Glyph && r.DiceSide == 1 && r.RespondeA("EON74")));
        Assert.True(row.Dispellable >= Buffs.DispellableByStrongDispelOnly);
        var hook = Assert.Single(mob.Buffs.ActiveSpells.Where(h => h.Hechizo == Curse && h.Grado == 1));
        Assert.Equal(s.Boss.Id, hook.Lanzador);
        int putInRound = hook.PuestoEnRonda, expires = hook.CaducaEnRonda;
        await KillAsync(s, mob);
        await ReviveAsync(s);
        Assert.True(mob.IsAlive);
        Assert.True(mob.Buffs.TieneEstado(74));
        Assert.Contains(hook, mob.Buffs.ActiveSpells);
        Assert.Equal(s.Boss.Id, hook.Lanzador);
        Assert.Equal(putInRound, hook.PuestoEnRonda);
        Assert.Equal(expires, hook.CaducaEnRonda);
        var glyph = Assert.Single(s.Fight.Glifos.Where(g => g.HechizoQueLoPuso == Glyph));
        Assert.Equal(mob.Id, glyph.Dueno);
        Assert.NotEqual(s.Boss.Id, glyph.Dueno);
        Assert.Equal(Curse, glyph.Hechizo);
        Assert.Equal(4, glyph.Grado);
        Assert.True(s.Boss.Buffs.TieneEstado(56));
    }

    [Fact]
    public async Task Three_distinct_revived_owners_are_required_to_remove_invulnerability()
    {
        var s = await StartAsync(3);
        foreach (var mob in s.Companions) await KillAsync(s, mob);
        for (int i = 0; i < 3; i++) await ReviveAsync(s);
        Assert.All(s.Companions, mob => Assert.True(mob.IsAlive && mob.Buffs.TieneEstado(74)));
        var glyphs = s.Fight.Glifos.Where(g => g.HechizoQueLoPuso == Glyph).ToArray();
        Assert.Equal(3, glyphs.Length);
        Assert.Equal(s.Companions.Select(m => m.Id).OrderBy(i => i), glyphs.Select(g => g.Dueno).OrderBy(i => i));
        for (int i = 0; i < glyphs.Length; i++)
        {
            var glyph = glyphs[i];
            s.Fight.Buscar(glyph.Dueno).CellId = 400 + i;
            s.Boss.CellId = glyph.Centro;
            await FightHandler.DispararLosGlifosAsync(null, s.Fight, s.Boss, alPisar: false);
            Assert.Equal(i < 2, s.Boss.Buffs.TieneEstado(56));
            Assert.DoesNotContain(s.Fight.Glifos, g => g.HechizoQueLoPuso == Glyph && g.Dueno == glyph.Dueno);
            await FightHandler.DispararLosGlifosAsync(null, s.Fight, s.Boss, alPisar: false);
            Assert.Equal(i < 2, s.Boss.Buffs.TieneEstado(56));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mixed_hook_keeps_only_armed_persistent_rows_without_refreshing_metadata(bool critical)
    {
        var rows = critical ? EffectEngine.EfectosDeLaTirada(Curse, 5, true) : SpellEffects.De(Curse, 5);
        var durable = rows.First(r => r.Dispellable >= Buffs.DispellableByStrongDispelOnly);
        var transient = rows.First(r => r.Dispellable < Buffs.DispellableByStrongDispelOnly);
        Assert.True(durable.EffectUid > 0 && transient.EffectUid > 0);
        var fighter = new Fighter();
        var ids = new HashSet<int> { durable.EffectUid, transient.EffectUid, int.MaxValue };
        var hook = new Buffs.ActiveSpell
        {
            Hechizo = Curse, Grado = 5, Lanzador = -123, Filas = ids, CaducaEnRonda = 7,
            PuestoEnRonda = 2, Critico = critical, ThroughPortal = true, Celda = 207, Veces = 3,
            FallsAtItsCastersTurn = true, HeldThroughItsCastersTurn = true, FallsAtTheNextStart = true,
        };
        fighter.Buffs.ActiveSpells.Add(hook);
        FightHandler.KeepDeathPersistentHooks(fighter, 7);
        Assert.Same(hook, Assert.Single(fighter.Buffs.ActiveSpells));
        Assert.Same(ids, hook.Filas);
        Assert.Equal(new[] { durable.EffectUid }, hook.Filas);
        Assert.Equal(-123, hook.Lanzador);
        Assert.Equal(5, hook.Grado);
        Assert.Equal(7, hook.CaducaEnRonda);
        Assert.Equal(2, hook.PuestoEnRonda);
        Assert.Equal(critical, hook.Critico);
        Assert.True(hook.ThroughPortal && hook.FallsAtItsCastersTurn && hook.HeldThroughItsCastersTurn && hook.FallsAtTheNextStart);
        Assert.Equal(207, hook.Celda);
        Assert.Equal(3, hook.Veces);
    }

    [Fact]
    public void Expired_unknown_unarmed_and_transient_hooks_do_not_survive()
    {
        var rows = SpellEffects.De(Curse, 5);
        int durable = rows.First(r => r.Dispellable >= Buffs.DispellableByStrongDispelOnly).EffectUid;
        int transient = rows.First(r => r.Dispellable < Buffs.DispellableByStrongDispelOnly).EffectUid;
        var fighter = new Fighter();
        fighter.Buffs.ActiveSpells.AddRange(new[]
        {
            new Buffs.ActiveSpell { Hechizo = Curse, Grado = 5, CaducaEnRonda = 2, Filas = new() { durable } },
            new Buffs.ActiveSpell { Hechizo = Curse, Grado = 5, CaducaEnRonda = -1, Filas = null },
            new Buffs.ActiveSpell { Hechizo = Curse, Grado = 5, CaducaEnRonda = -1, Filas = new() },
            new Buffs.ActiveSpell { Hechizo = Curse, Grado = 5, CaducaEnRonda = -1, Filas = new() { int.MaxValue } },
            new Buffs.ActiveSpell { Hechizo = Curse, Grado = 5, CaducaEnRonda = -1, Filas = new() { transient } },
        });
        FightHandler.KeepDeathPersistentHooks(fighter, 3);
        Assert.Empty(fighter.Buffs.ActiveSpells);
    }
}
