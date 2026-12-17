using System;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers;

public static partial class FightHandler
{
    // Spell 31348 (2200) selects a server-side group as 31596 changes phase.
    // The client has the templates and spells but not the group compositions.
    // Counts and families from https://www.dofuspourlesnoobs.com/temple-de-gargandyas.html
    // Repeated templates and their order within each family are inferred.
    internal static int[] TitanGroup(int season, int wave)
    {
        if (wave == 4) return new[] { 8119 };
        var (family, guardian) = season switch
        {
            OsavoraFights.NaissanceState => (new[] { 8094, 8095, 8096, 8097, 8098 }, 8103),
            OsavoraFights.ChasseState => (new[] { 8100, 8101, 8102 }, 8093),
            OsavoraFights.ReposState => (new[] { 8085, 8087, 8089, 8091 }, 8099),
            _ => throw new ArgumentOutOfRangeException(nameof(season))
        };
        var monsters = Enumerable.Range(0, Math.Min(wave + 2, 5)).Select(i => family[i % family.Length]);
        return (wave == 5 ? monsters.Prepend(guardian) : monsters).ToArray();
    }

    // Run after the current cast has finished, so that a threshold crossed in
    // the middle of a spell cannot let one blow clear two waves.
    internal static async Task AdvanceTempleAsync(NetworkStream stream, FightInstance fight)
    {
        if (fight.RoleplayMapId != Gargandias.GraogarmRoom || fight.WaveNumber >= 5) return;
        var titan = fight.Todos.FirstOrDefault(x => x.MonsterId == Gargandias.Titan && x.IsAlive);
        if (titan == null || fight.Rojo.Any(x => x != titan && x.IsAlive && !x.EsInvocado)) return;
        var season = fight.SceneStates.FirstOrDefault(OsavoraFights.IsSeason);
        if (season == 0) return;
        bool Has(int state) => titan.Buffs.TieneEstado(state);
        int wave = fight.WaveNumber;
        if (wave is 1 or 2 && Has(6282 + wave))
        {
            // 31277 normally arms 31303 on the last death. Only members of
            // this wave count. The titan's own seals are unrelated summons.
            int threshold = wave == 1 ? 50000 : 1000;
            if (titan.CurrentHP > threshold)
            {
                if (!Has(6380))
                    await LanzarLaConductaAsync(stream, fight, titan, (31303, 2));
                return;
            }
            await LanzarLaConductaAsync(stream, fight, titan, (31303, wave + 2));
        }
        if (wave == 3 && !fight.SceneStates.Contains(6315))
            await LanzarLaConductaAsync(stream, fight, titan, (31311, 2));
        if (wave == 4 && !Has(6286))
            await LanzarLaConductaAsync(stream, fight, titan, (31517, 1));
        if (wave < 3 && !Has(6283 + wave)) return;
        if (wave == 4 && !Has(6286)) return;

        int next = wave + 1;
        var templates = TitanGroup(season, next);
        var group = MobSpawnManager.ComposeOffMap(templates.Select(id => (id, 0)).ToArray());
        if (group == null || group.Members.Count != templates.Length)
            throw new InvalidOperationException($"Incomplete Gargandias group {next}.");
        int count = await BringWaveAsync(stream, fight, group, next, 0, _ => { });
        if (count != templates.Length)
            throw new InvalidOperationException($"Missing Gargandias placements for wave {next}.");
        fight.WaveNumber = next;
        foreach (var member in fight.Rojo.Where(x => x.Wave == next).ToArray())
            await LaTemporadaParaElQueLlegaAsync(fight, member);
        if (next is 2 or 3 or 5)
        {
            fight.WaveArrivalState = 56;
            await ShieldArrivalsAsync(fight, next);
        }
        if (next == 4)
        {
            titan.TurnsOnTheOtherSide = 0;
            fight.SwitchSide(titan, FightInstance.Azules);
            await ReenviarLaListaAsync(stream, fight);
        }
        await ChallengeWatcher.WaveArrivedAsync(stream, fight, next);
        Program.LogDebug($"[Gargandias] Wave {next}: {count} arrivals.");
    }
}
