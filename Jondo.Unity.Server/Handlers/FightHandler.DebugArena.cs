using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers;

// DPLN «Le monde à l'envers», mission 19132. The three debug arenas lend
// the same tools. Keep their puzzle state confined to the actual encounter.
public static partial class FightHandler
{
    internal sealed class DebugArena
    {
        public readonly HashSet<int> Cleaned = new();
        public int Passed, LastMinion, Phase, Center, Move, Placed, Found, Selected;
        public Fighter Original;
        public static readonly int[] Sequence = { -28, -28, 28, 28, -1, 1, -1, 1 };
        public static readonly int[] Tools = { 30043, 30044, 30045, 30046, 30047, 30092, 30102, 30103, 30049, 30048 };

        public bool Ready(int template, int round) => template switch
        {
            7951 => round % 2 == 1,
            7952 => round % 2 == 0,
            7947 => Passed > 0 && round > Passed,
            7946 => LastMinion > 0 && round > LastMinion,
            7948 or 7949 or 7950 => Cleaned.Contains(template),
            7954 => Phase == 5,
            _ => false
        };

        public bool Letter(int spell)
        {
            if (Phase == 3 && spell == 30103) { Phase = 4; return true; }
            if (Phase == 4 && spell == 30102) { Phase = 5; return true; }
            return false;
        }
    }

    private static readonly ConditionalWeakTable<FightInstance, DebugArena> DebugArenas = new();

    private static void StartDebugArena(FightInstance fight)
    {
        if (fight.WinMarks is not (-2091041 or -2091042 or -2091044)) return;
        var puzzle = DebugArenas.GetValue(fight, _ => new DebugArena());
        foreach (var actor in fight.Todos)
        {
            if (actor.MonsterId == 7954) puzzle.Original = actor;
            if (!actor.IsCharacter) continue;
            actor.MaxHP = actor.CurrentHP = Math.Max(actor.MaxHP, 50000);
            actor.MaxAP = actor.CurrentAP = Math.Max(actor.MaxAP, 30);
            actor.MaxMP = actor.CurrentMP = Math.Max(actor.MaxMP, 20);
            foreach (int spell in DebugArena.Tools)
                if (!actor.GrantedSpells.Any(x => x.Spell == spell)) actor.GrantedSpells.Add((spell, 1));
        }
    }

    private static Task DebugNotice(FightInstance fight, string text)
        => ATodosAsync(fight, InfoMessages.Notice(text));

    private static async Task<bool> DebugTurnAsync(NetworkStream stream, FightInstance fight, Fighter actor)
    {
        if (!DebugArenas.TryGetValue(fight, out var puzzle)) return false;
        if (actor.MonsterId == 7953)
        {
            var near = fight.Todos.FirstOrDefault(x => x.IsCharacter && x.IsAlive
                && MapGeometry.Distance(actor.CellId, x.CellId) <= 2);
            if (near != null)
            {
                await DefeatAsync(stream, fight, near, actor);
                if (await CheckFightOverAsync(stream, fight)) return true;
            }
        }
        if (!actor.IsCharacter) return false;
        if (fight.WinMarks == -2091041)
        {
            foreach (var mob in fight.Todos.Where(m => m.IsAlive && puzzle.Ready(m.MonsterId, fight.RoundNumber)))
                await ATodosAsync(fight, new Game.ShowCellEvent(actor.Id, mob.CellId));
        }
        if (puzzle.Original is not { IsAlive: true } dog) return false;
        if (puzzle.Phase == 1 && !fight.Todos.Any(m => m.MonsterId == 7955 && m.IsAlive))
            puzzle.Phase = 2;
        if (puzzle.Phase != 2 || puzzle.Placed == fight.RoundNumber) return false;
        var centers = Enumerable.Range(28, 504).Where(c => !Occupied(fight, c) && PisableEnCombate(fight, c)
            && c % 14 is > 0 and < 13 && DebugArena.Sequence.All(k => !Occupied(fight, c + k)
                && PisableEnCombate(fight, c + k))).ToList();
        if (centers.Count == 0) return false;
        puzzle.Center = centers[Random.Shared.Next(centers.Count)];
        await TeleportNearAsync(fight, dog, puzzle.Center);
        foreach (int direction in DebugArena.Sequence.Distinct())
            await ATodosAsync(fight, new Game.ShowCellEvent(actor.Id, puzzle.Center + direction));
        string arrow = DebugArena.Sequence[puzzle.Move] switch { -28 => "↑", 28 => "↓", -1 => "←", _ => "→" };
        await DebugNotice(fight, $"Péki Péki   {arrow}   ({puzzle.Move + 1}/8)");
        return false;
    }

    private static async Task<bool> DebugSpellAsync(NetworkStream stream, FightInstance fight, Fighter caster,
                                                   int spell, Fighter victim, int cell)
    {
        if (!caster.IsCharacter || !DebugArenas.TryGetValue(fight, out var puzzle)) return false;
        // The player's own damaging spells are needed against the spiders only.
        if (!DebugArena.Tools.Contains(spell))
            return victim?.MonsterId != 7955 || victim.Buffs.TieneEstado(56);

        if (spell == 30044)
        {
            if (puzzle.Selected == 0 && victim != null)
            {
                puzzle.Selected = victim.CellId + 1;
                return true;
            }
            var moved = fight.Todos.FirstOrDefault(m => m.IsAlive && m.CellId == puzzle.Selected - 1);
            puzzle.Selected = 0;
            if (moved == null || Occupied(fight, cell) || !PisableEnCombate(fight, cell)) return true;
            await TeleportNearAsync(fight, moved, cell);
            if (moved == puzzle.Original && puzzle.Phase == 2 && puzzle.Placed != fight.RoundNumber)
            {
                puzzle.Placed = fight.RoundNumber;
                puzzle.Move = cell == puzzle.Center + DebugArena.Sequence[puzzle.Move] ? puzzle.Move + 1 : 0;
                if (puzzle.Move == 8) { puzzle.Phase = 3; await DebugNotice(fight, "Péki Péki   ●"); }
            }
            return true;
        }
        puzzle.Selected = 0;
        if (victim == null) return true;
        int monster = victim.MonsterId;
        if (spell == 30045 && monster == 7947) puzzle.Passed = fight.RoundNumber;
        if (spell == 30049 && monster == 7949) puzzle.Cleaned.Add(monster);
        if (spell == 30048 && monster is 7948 or 7950) puzzle.Cleaned.Add(monster);
        if (spell == 30043)
        {
            if (monster == 7953)
            {
                if (victim.GradeIndex == 0) await DefeatAsync(stream, fight, caster, victim);
                else
                {
                    victim.Buffs.QuitarDelHechizo(30111);
                    await DefeatAsync(stream, fight, victim, caster);
                    var copies = fight.Todos.Where(x => x.IsAlive && x.MonsterId == 7953).ToList();
                    if (copies.Count == 1 && copies[0].GradeIndex == 0)
                    {
                        // Only the authentic guardian remains. End its test without triggering the decoy trap.
                        copies[0].Buffs.QuitarDelHechizo(30111);
                        await DefeatAsync(stream, fight, copies[0], caster);
                    }
                }
            }
            else if (puzzle.Ready(monster, fight.RoundNumber))
            {
                // The native EOFF5738 removes the lethal on-death hook. The
                // generic dispel event does not fire for a zero-duration removal.
                if (monster is >= 7946 and <= 7952)
                {
                    victim.Buffs.QuitarEstadoConEmbrujos(5738);
                    victim.Buffs.QuitarDelHechizo(30117);
                }
                if (victim == puzzle.Original) victim.Buffs.QuitarDelHechizo(30077);
                await DefeatAsync(stream, fight, victim, caster);
                if (monster is >= 7947 and <= 7952 && !fight.Todos.Any(x => x.IsAlive && x.MonsterId is >= 7947 and <= 7952))
                    puzzle.LastMinion = fight.RoundNumber;
            }
            else await DebugNotice(fight, "Cette cible résiste encore au sort Doom.");
            return true;
        }

        if (puzzle.Original is not { IsAlive: true } dog || monster != 7954)
            return spell == 30092;
        if (spell == 30048 && puzzle.Phase == 0 && victim == dog)
        {
            await ClearIllusionsAsync();
            puzzle.Found = fight.RoundNumber;
            await SpawnAsync(7954, 4);
        }
        else if (spell == 30092 && puzzle.Found == fight.RoundNumber && puzzle.Phase == 0)
        {
            if (victim != dog) await DefeatAsync(stream, fight, victim, caster);
            else
            {
                await ClearIllusionsAsync();
                await SpawnAsync(7955, 8);
                puzzle.Phase = 1;
            }
        }
        else if (puzzle.Letter(spell))
            await DebugNotice(fight, puzzle.Phase == 4 ? "Péki Péki   ○" : "Péki Péki   Doom");
        return true;

        async Task ClearIllusionsAsync()
        {
            foreach (var copy in fight.Todos.Where(x => x.IsAlive && x.MonsterId == 7954 && x != dog).ToArray())
                await DefeatAsync(stream, fight, copy, caster);
        }

        async Task SpawnAsync(int type, int count)
        {
            var free = Enumerable.Range(0, 560).Where(c => PisableEnCombate(fight, c) && !Occupied(fight, c))
                .OrderBy(_ => Random.Shared.Next()).Take(count + 1).ToList();
            if (type == 7954 && free.Count > count)
                await TeleportNearAsync(fight, dog, free[count]);
            foreach (int where in free.Take(count))
            {
                var spawn = await SummonAsync(stream, fight, dog, type, 1, where);
                if (spawn == null) continue;
                // Illusions share the original template but must not fire its death
                // penalty when a Pichenette exposes them.
                if (type == 7954) spawn.Buffs.QuitarDelHechizo(30077);
                if (type == 7955 && !spawn.Buffs.TieneEstado(56)) await GiveStateAsync(fight, spawn, 56, -1);
            }
        }
    }
}
