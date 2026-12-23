#if JONDO_PROTOCOL_DECEMBER
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

[Collection("MapManager")]
public sealed class SourceSistersEndingTests
{
    private static async Task<(FightInstance Fight, Fighter Tiama, Fighter Utu)> Scene(long character = 9_970_8403)
    {
        MapManager.Initialize();
        var cells = MapManager.GetFightWalkable(243540996)!.OrderBy(c => c).ToArray();
        Assert.True(cells.Length >= 6);
        var fight = new FightInstance(9_970_8403, 243540992, 243540996) { DefeatFree = true };
        var tiama = new Fighter { Id = character, TeamId = 0, Name = "Tiama-QA", Level = 200,
            CurrentHP = 35000, MaxHP = 35000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            IncarnatedMonster = 8428, Initiative = 1000 };
        fight.AddPlayer(tiama);
        tiama.CellId = cells[0];
        foreach (var (monster, i) in new[] { 8402, 8403, 8404, 8405, 8406 }.Select((m, i) => (m, i)))
        {
            var sister = new Fighter { Id = -i - 1, TeamId = 1, MonsterId = monster, IsMonster = true,
                Name = "Sister-QA", Level = 200, MaxHP = 5500, CurrentHP = 5500,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6 };
            fight.AddMonster(sister);
            sister.CellId = cells[i + 1];
        }
        FightHandler.ApplyRules(fight, tiama, new FightInstance.QuestRules([], [], [], 0) { EndsWhenOnly = [8403] }, _ => 0);
        fight.StartFight();
        var utu = fight.Rojo.Single(f => f.MonsterId == 8403);
        utu.Buffs.PonerActitud(33142);
        await FightHandler.AplicarEfectosAsync(null, fight, utu, 33142, 1, utu,
            EffectEngine.AlLanzar, utu.CellId, armar: false, conducta: true);
        Assert.Contains(utu.Buffs.Puestos, b => b.EffectId == EffectEngine.Umbral && b.HechizoOrigen == 33143);
        return (fight, tiama, utu);
    }

    private static Task Hit(FightInstance fight, Fighter caster, Fighter target, int damage)
        => FightHandler.UnGolpeAsync(null, fight, caster, 32445,
            SpellEffects.De(32445, 1).First(e => e.EffectId == 99), 2, target, damage, 0, false);

    [Fact]
    public async Task Utu_keeps_her_floor_across_repeated_lethal_hits_and_heals_living_sisters()
    {
        var (fight, tiama, utu) = await Scene();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            foreach (var sister in fight.Rojo) sister.CurrentHP = 100;
            int tiamaBefore = tiama.CurrentHP;
            await Hit(fight, tiama, utu, 100000);
            Assert.True(utu.IsAlive);
            Assert.Equal(utu.MaxHP, utu.CurrentHP);
            Assert.All(fight.Rojo, sister => Assert.Equal(sister.MaxHP, sister.CurrentHP));
            Assert.Equal(tiamaBefore, tiama.CurrentHP);
            Assert.Contains(utu.Buffs.Puestos, b => b.EffectId == EffectEngine.Umbral && b.HechizoOrigen == 33143);
            Assert.False(await FightHandler.TryEndSourceSistersAsync(null, fight));
        }
    }

    [Fact]
    public async Task The_last_other_sister_triggers_native_defeat_once_and_keeps_Utu_alive()
    {
        var (fight, tiama, utu) = await Scene();
        var others = fight.Rojo.Where(f => f != utu).ToArray();
        foreach (var sister in others.Take(3)) sister.CurrentHP = 0;
        Assert.False(await FightHandler.TryEndSourceSistersAsync(null, fight));
        others[3].CurrentHP = 0;
        Assert.True(await FightHandler.CheckFightOverAsync(null, fight));
        Assert.True(fight.SourceSistersEndingStarted);
        Assert.NotEqual(0, fight.FinPendiente);
        Assert.True(utu.IsAlive);
        Assert.False(tiama.IsAlive);
        Assert.False(fight.HaGanado(tiama.Id));
        Assert.False(FightHandler.DefeatCostsIn(fight));
        Assert.False(await FightHandler.TryEndSourceSistersAsync(null, fight));
    }

    [Fact]
    public async Task A_different_fight_does_not_run_the_sisters_ending()
    {
        var (fight, tiama, utu) = await Scene();
        tiama.IncarnatedMonster = 0;
        foreach (var sister in fight.Rojo.Where(f => f != utu)) sister.CurrentHP = 0;
        Assert.False(await FightHandler.TryEndSourceSistersAsync(null, fight));
        Assert.True(tiama.IsAlive);
        Assert.False(fight.SourceSistersEndingStarted);
    }

    [Fact]
    public async Task Utu_still_holds_at_one_when_incurable_blocks_her_heal()
    {
        var (fight, tiama, utu) = await Scene();
        utu.Buffs.PonerEstado(76);
        Assert.True(SpellStates.IsIncurable(utu));
        utu.CurrentHP = 100;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await Hit(fight, tiama, utu, 100000);
            Assert.Equal(1, utu.CurrentHP);
            Assert.True(utu.IsAlive);
            Assert.Contains(utu.Buffs.Puestos, b => b.EffectId == EffectEngine.Umbral && b.HechizoOrigen == 33143);
        }
    }

    [Fact]
    public Task The_native_defeat_credits_the_memory_once_without_finishing_the_quest()
        => Jondo.Unity.Tests.World.SourceFrescoTests.WithCharacter(243540992, async (s, frames) =>
        {
            s.State.Quests!.Restore(2552, 3235, "19651,19652,19653,19654,19655,19656,19657,19658,19659,19660", false);
            var (fight, tiama, utu) = await Scene(s.CharacterId);
            foreach (var sister in fight.Rojo.Where(f => f != utu)) sister.CurrentHP = 0;
            Assert.True(await FightHandler.CheckFightOverAsync(null, fight, esperarAcuse: 123, alreadyAsked: true));
            Assert.Equal(FightInstance.WaitsForTheJwz, fight.FinPendiente); // Wait for the whole final scene.
            Assert.False(tiama.IsAlive);
            await QuestWatcher.FightEndedAsync(s, fight, false);
            Assert.True(s.State.Quests.ObjectiveDone(19661));
            Assert.False(s.State.Quests.Run(2552)!.Finished);
            await QuestWatcher.FightEndedAsync(s, fight, false);
            Assert.Single(frames.OfType<Jondo.Unity.Protocol.Game.QuestObjectiveValidatedEvent>(), e => e.ObjectiveId == 19661);
        });

    [Fact]
    public void The_authored_memory_returns_to_the_temple_after_its_free_defeat()
    {
        MapManager.Initialize();
        var row = Assert.Single(NpcFights.Loaded, f => f.NpcId == 8036 && f.MapId == 243540992 && f.Reply == 94263);
        Assert.True(row.DefeatFree);
        Assert.Equal(242221316, row.LoseMapId);
        Assert.Equal(450, row.LoseCellId);
        Assert.Equal(new[] { 8403 }, row.Rules.EndsWhenOnly);
        Assert.Equal(8428, row.Incarnates);
    }
}
#endif
