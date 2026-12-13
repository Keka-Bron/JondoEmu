using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Perche la-haut (1836): the wind elemental in Jeanne's cave divides into two
/// independent enemies at each of its first three deaths. The client catalogue
/// supplies grades of 7500, 5000 and 2500 HP; the walkthrough describes the last
/// fragments at 1000 HP. The native 7816/7911 chain asks Jeanne on the elemental's
/// side to split it; this encounter places Jeanne among the allies and the root
/// among the foes. Keep its documented hostile family local to this world map.
/// </summary>
internal static class WindElemental
{
    internal const long Map = 175113220;
    internal const int Monster = 4738;

    // The authored fight already places the hostile root. Jeanne's native 7792
    // otherwise creates a second, allied family (10000 -> 7500 -> 5000 -> 2500).
    // Keep her other native effects, including invulnerability, and suppress only
    // this redundant summon while that authored hostile family is present.
    internal static bool InitialElementalAlreadyPlaced(FightInstance fight, Fighter caster, int monster)
        => fight.RoleplayMapId == Map && monster == Monster
            && caster is { IsMonster: true, MonsterId: 4745, TeamId: FightInstance.Azules }
            && fight.Rojo.Any(f => f.IsMonster && f.MonsterId == Monster && !f.EsInvocado);

    private sealed class State
    {
        internal readonly Dictionary<long, int> FragmentLives = new();
        internal readonly HashSet<long> Split = new();
    }

    private static readonly ConditionalWeakTable<FightInstance, State> States = new();

    internal static (int Grade, int Life)? OnDeath(FightInstance fight, Fighter fallen)
    {
        // The cave uses a separate tactical map (175244804). Scope the encounter
        // to its world origin, as the live fight does, not to that shared battle map.
        if (fight.RoleplayMapId != Map || fallen is not { IsMonster: true, EsInvocado: false }
            || fallen.MonsterId != Monster || fallen.TeamId != FightInstance.Rojos)
            return null;

        var state = States.GetOrCreateValue(fight);
        lock (state)
        {
            if (!state.Split.Add(fallen.Id)) return null;
            // Do not infer the generation from current/max HP: erosion can change both.
            int life = state.FragmentLives.TryGetValue(fallen.Id, out int fragment)
                ? fragment : fallen.GradeIndex == 2 ? 7500 : 0;
            return life switch
            {
                7500 => (2, 5000),
                5000 => (1, 2500),
                2500 => (1, 1000),
                _ => null
            };
        }
    }

    internal static void Register(FightInstance fight, Fighter fragment, int life)
    {
        var state = States.GetOrCreateValue(fight);
        lock (state) state.FragmentLives[fragment.Id] = life;
    }
}
