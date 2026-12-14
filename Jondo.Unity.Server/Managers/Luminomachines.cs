using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Where the luminomachines stand, and what happens when salt goes into one.
    ///
    /// The two machines on a floor share its <c>nX_worldlight</c> variable, so a machine
    /// only does anything for someone who is actually inside a running raid. Outside one there is
    /// no instance to light, and the machine says nothing it could not deliver.
    /// </summary>
    /// <remarks>
    /// The rules of the thing are in <see cref="Luminomachine"/>, read off the client's data. What
    /// is here is the two halves that need a server: where the machines are, and the inventory.
    /// </remarks>
    public static class Luminomachines
    {
        /// <summary>A machine, on the map it was put on.</summary>
        public readonly record struct Placement(int Floor, int SubArea, long MapId, int Cell);

        // Swapped whole, never edited in place: the NPCs are seeded again (Npcs.Initialize) while
        // somebody may be reading the list, and a list cleared and refilled under him reads ten.
        private static IReadOnlyList<Placement> _placed = Array.Empty<Placement>();
        private static readonly ConditionalWeakTable<RaidInstance, object> DepositLocks = new();

        // The two documented machine maps on each lit floor, in floor order.
        private static readonly long[][] MachineMaps =
        {
            [239080718, 239081229], // [3,2] and [4,3]
            [239081225, 239080199], // [4,5] and [2,7]
            [239080707, 239080960], // [2,9] and [3,12]
            [239079430, 239080966], // [5,11] and [8,11]
            [239079946, 239079947], // [10,13] and [10,14]
        };

        /// <summary>The machines, in floor order.</summary>
        public static IReadOnlyList<Placement> Placed => _placed;

        /// <summary>
        /// Places the machines by their map panels and remembers their floors.
        /// </summary>
        /// <remarks>
        /// The sixth floor of the Abyss gets none: it has no light variable of its own, which is
        /// the data's way of saying the boss's floor is not lit with salt.
        /// </remarks>
        /// <returns>The machines this call placed, which <see cref="Placed"/> then answers too.</returns>
        public static IReadOnlyList<Placement> Place()
        {
            var placed = new List<Placement>();
            var abyss = Raids.Of(Raids.Gigalodon);
            if (abyss == null || !abyss.HasLight) return _placed = placed;

            for (int floor = 1; floor <= MachineMaps.Length && floor <= abyss.Floors.Count; floor++)
            {
                int subArea = abyss.Floors[floor - 1];
                var maps = DatabaseManager.MapsOfSubArea(subArea);
                foreach (long map in MachineMaps[floor - 1])
                {
                    if (!maps.Contains(map)) continue;
                    var panel = GuildRaidStagings.ElementsOf(map)
                        .FirstOrDefault(element => element.Name == "T_light_machine_ecran");
                    int near = panel.Name == null ? Handlers.TeleportHandler.MapCentre : panel.Cell;
                    int cell = MapManager.GetNearestWalkableCell(map, near);
                    if (cell >= 0) placed.Add(new Placement(floor, subArea, map, cell));
                }
            }

            Console.WriteLine($"[Luminomachines] {placed.Count} placed.");
            return _placed = placed;
        }

        /// <summary>The floor whose machine stands on this map, or zero if none does.</summary>
        public static int FloorOn(long mapId)
        {
            foreach (var placement in _placed)
            {
                if (placement.MapId == mapId) return placement.Floor;
            }

            return 0;
        }

        /// <summary>
        /// How lit that floor is for this character: his raid's own number, and nothing when he is
        /// not in one.
        /// </summary>
        public static int LightOn(long characterId, int floor)
        {
            var raid = GuildRaidManager.RaidOf(characterId);
            if (raid == null) return -1;
            return Math.Clamp(raid.LightAt(floor, DateTimeOffset.UtcNow), 0, Luminomachine.MostLight);
        }

        /// <summary>
        /// Puts the salt in: raises the floor's light and returns how bright it left it, or -1 when
        /// the deposit could not be made.
        /// </summary>
        /// <remarks>
        /// The salt is taken by whoever pays, and the light belongs to the raid, so the whole team
        /// sees the floor brighten off one player's bag. That is the point of the thing.
        /// </remarks>
        public static int Deposit(long characterId, int floor, int from, int to)
        {
            var raid = GuildRaidManager.RaidOf(characterId);
            if (raid == null) return -1;

            lock (DepositLocks.GetValue(raid, _ => new object()))
            {
                var now = DateTimeOffset.UtcNow;
                if (raid.LightAt(floor, now) != from || to <= from || to > Luminomachine.MostLight) return -1;
                raid.SetLight(floor, to, now);
            }

            Console.WriteLine($"[Luminomachines] Floor {floor} from {from} to {to} bands of light, " +
                              $"{Luminomachine.Cost(from, to)} salts from {characterId}.");
            return to;
        }
    }
}
