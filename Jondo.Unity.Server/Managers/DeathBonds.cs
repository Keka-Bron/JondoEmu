using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Monsters that lose something each time one of their side of another kind dies, with no spell
    /// of theirs in the client data that says so: content/fights/death_bonds.json names who dies,
    /// who loses and the row they take. The Sectarians (4886) of «The Artists' Entrance» (1862) start
    /// at 100 % resistance everywhere and lose 25 % of it to each Shushu Rav (4887) killed:
    /// «à chaque Shushu tué, les Sectateurs perdent 25% de résistance» (Dofus pour les noobs).
    /// </summary>
    /// <remarks>
    /// The row is cast by each bound monster on itself, under its own first spell, so the client
    /// shows it on him like any other buff; a duration below 0 keeps it for the rest of the fight
    /// and a maxStack of -1 lets each death add its own row.
    /// </remarks>
    public static class DeathBonds
    {
        public const string AuthoredFile = "fights/death_bonds.json";

        public sealed record Bond(int Dies, int Bound, int Effect, int Amount);

        private static List<Bond>? _bonds;
        private static readonly object _lock = new();

        /// <summary>The bonds content declares.</summary>
        public static IReadOnlyList<Bond> All
        {
            get
            {
                lock (_lock)
                {
                    return _bonds ??= Load();
                }
            }
        }

        /// <summary>The row a bound monster takes when one it is bound to dies.</summary>
        public static SpellEffect RowOf(Bond bond) => new()
        {
            EffectId = bond.Effect, DiceNum = bond.Amount, Value = bond.Amount, Duration = -1, MaxStack = -1,
            TargetMask = "C", Triggers = "I",
        };

        /// <summary>
        /// A fighter has died: every living monster of his side bound to his kind takes its row.
        /// </summary>
        public static async Task OnDeathAsync(NetworkStream stream, FightInstance fight, Fighter fallen)
        {
            if (fallen is not { IsMonster: true } || fight == null) return;
            foreach (var bond in All)
            {
                if (bond.Dies != fallen.MonsterId) continue;
                foreach (var bound in fight.Todos.Where(f => f.IsAlive && f.IsMonster && f.MonsterId == bond.Bound
                                                             && f.TeamId == fallen.TeamId).ToList())
                {
                    int spell = bound.SpellIds?.FirstOrDefault() ?? 0;
                    await Handlers.FightHandler.AplicarEfectosAsync(stream, fight, bound, spell, 1, bound,
                        EffectEngine.AlLanzar, bound.CellId, tirada: new List<SpellEffect> { RowOf(bond) },
                        soloAlObjetivo: true);
                    Program.LogDebug($"[Fight] Fight #{fight.FightId}: {fallen.MonsterId} died, {bound.Id} " +
                                     $"({bond.Bound}) takes effect {bond.Effect} of {bond.Amount}.");
                }
            }
        }

        private static List<Bond> Load()
        {
            var bonds = new List<Bond>();
            try
            {
                string path = Paths.ContentFile(AuthoredFile);
                if (!File.Exists(path)) return bonds;
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                if (!doc.RootElement.TryGetProperty("bonds", out var rows)) return bonds;
                foreach (var row in rows.EnumerateArray())
                {
                    int dies = row.TryGetProperty("dies", out var d) ? d.GetInt32() : 0;
                    int bound = row.TryGetProperty("bound", out var b) ? b.GetInt32() : 0;
                    int effect = row.TryGetProperty("effect", out var e) ? e.GetInt32() : 0;
                    int amount = row.TryGetProperty("amount", out var a) ? a.GetInt32() : 0;
                    if (dies <= 0 || bound <= 0 || effect <= 0 || amount == 0)
                    {
                        Console.WriteLine($"[Content] {AuthoredFile}: a bond lacks dies, bound, effect or amount.");
                        continue;
                    }
                    bonds.Add(new Bond(dies, bound, effect, amount));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
            }
            return bonds;
        }
    }
}
