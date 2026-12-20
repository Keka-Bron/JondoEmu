using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.World.Fights
{
    /// <summary>
    /// The zones a fighter carries around with him (client 3.8): a Beliade's belaura. Nothing on the
    /// board holds them. They are rows on the fighter, and both ends read them from there: the client
    /// draws the zone off the buffs it is told, and the fight works out who stands in it.
    /// </summary>
    /// <remarks>
    /// Read the way the client reads the rows (its EntityHaloInfo, built by ecf.vpy in 3.8.2.5): a
    /// halo is a number and the caster who put it, and every row of that pair on the bearer gives it
    /// a status, of which the highest counts -- the order the rows came in does not:
    /// <code>
    ///   403 in force   1  on, with one zone of the row's shape
    ///   404 in force   2  off
    ///   408            3  on again
    ///   409            4  held: off
    ///   434            -  its shape, whatever the 403 said (the last one)
    /// </code>
    /// So a halo switched off by a 404 stays off under a later 403; only a 408 switches it back on,
    /// or the 404 going. It is on at 1 or 3, and has a zone for each 403 in force. The 403 and the 404
    /// count only in force (begun, not waiting); the 408, 409 and 434 count as they are. The 432 and
    /// 433, one shape up or down, only come for the client's preview (they are flagged so) and are
    /// not read here.
    /// </remarks>
    public static class Halos
    {
        public const int Shape = 403;
        public const int Off = 404;
        public const int On = 408;
        public const int Held = 409;
        public const int SetShape = 434;

        public static bool IsRow(int effect) => effect is Shape or Off or On or Held or SetShape;

        /// <param name="Id">The client's halo (spell_halos.json).</param>
        /// <param name="Caster">Who put it: whose allies and enemies it tells apart.</param>
        /// <param name="ShapeIndex">Which of its shapes it has.</param>
        public readonly record struct Halo(int Id, long Caster, int ShapeIndex);

        /// <summary>The client's status of a halo, the highest of its rows'.</summary>
        private const int StatusOn = 1, StatusOff = 2, StatusOnAgain = 3, StatusHeld = 4;

        /// <summary>One halo of one caster on the bearer, as its rows add up.</summary>
        private sealed class Reading(int id, long caster)
        {
            public readonly int Id = id;
            public readonly long Caster = caster;
            public readonly List<int> Shapes = new();
            public int Status;
            public int Forced = -1;

            public void Raise(int status) => Status = Math.Max(Status, status);
            public bool IsOn => Status is StatusOn or StatusOnAgain;
        }

        /// <summary>
        /// The halos a fighter carries that are on, one for each zone the client draws: a halo with
        /// two 403 in force of two shapes has two.
        /// </summary>
        public static List<Halo> Of(Buffs buffs, int round)
        {
            List<Reading>? all = null;
            foreach (var row in buffs.Puestos)
            {
                if (!IsRow(row.EffectId) || row.Dado <= 0) continue;
                all ??= new();
                var halo = all.Find(h => h.Id == row.Dado && h.Caster == row.Quien);
                if (halo == null) all.Add(halo = new Reading(row.Dado, row.Quien));
                bool inForce = row.Vivo(round);
                switch (row.EffectId)
                {
                    case Shape when inForce && row.Cara >= 0:
                        halo.Raise(StatusOn);
                        halo.Shapes.Add(row.Cara);
                        break;
                    case Off when inForce:
                        halo.Raise(StatusOff);
                        break;
                    case On:
                        halo.Raise(StatusOnAgain);
                        break;
                    case Held:
                        halo.Raise(StatusHeld);
                        break;
                    case SetShape:
                        halo.Forced = row.Cara;
                        break;
                }
            }
            if (all == null) return [];
            var on = new List<Halo>();
            foreach (var halo in all.Where(h => h.IsOn))
                foreach (int shape in halo.Shapes)
                {
                    var zone = new Halo(halo.Id, halo.Caster, halo.Forced >= 0 ? halo.Forced : shape);
                    if (!on.Contains(zone)) on.Add(zone);
                }
            return on;
        }
    }

    /// <summary>
    /// The counters a spell keeps on a fighter (client 3.8): the size of a Beliade's belaura, how many
    /// allies and enemies stand in it. A counter has the number of the spell that opened it (4070, with
    /// where it starts, its bottom and its top), and others add to it (4071), take from it (4072) or
    /// send it back to its start, its bottom or its top (4073).
    /// </summary>
    /// <remarks>
    /// Rows on the bearer as well, since the client works its value out of them for the masks of its
    /// previews. What has been added so far is kept in a single row, the 4071 or the 4072 that makes
    /// the sum, rather than in one more each time.
    /// </remarks>
    public static class Counters
    {
        public const int Open = 4070;
        public const int Add = 4071;
        public const int Take = 4072;
        public const int Reset = 4073;

        /// <summary>The bounds of a counter whose row writes none.</summary>
        public const int Bottom = -10000, Top = 10000;

        public static bool IsRow(int effect) => effect is Open or Add or Take or Reset;

        /// <summary>What a counter stands at on a fighter, or null when he has none of that number.</summary>
        public static int? Of(Buffs buffs, int counter, int round)
        {
            var opened = Opened(buffs, counter, round);
            if (opened == null) return null;
            int value = opened.Dado;
            foreach (var row in buffs.Puestos)
                if (IsTheSum(row, counter)) value += row.EffectId == Add ? row.Valor : -row.Valor;
            return Within(opened, value);
        }

        /// <summary>The row that opened the counter.</summary>
        public static Buff? Opened(Buffs buffs, int counter, int round)
            => buffs.Puestos.LastOrDefault(row => row.EffectId == Open && row.HechizoOrigen == counter && row.Vivo(round));

        /// <summary>Whether a row is what has been added to that counter since it was opened.</summary>
        public static bool IsTheSum(Buff row, int counter)
            => row.EffectId is Add or Take && row.Dado == counter;

        /// <summary>Where the counter goes with one more row of it, from where it stands.</summary>
        /// <param name="toTheBottom">A 4073's #2.</param>
        /// <param name="amount">What a 4071 adds and a 4072 takes; a 4073's #3, for its top.</param>
        public static int After(Buff opened, int value, int effect, int toTheBottom, int amount) => Within(opened, effect switch
        {
            Add => value + amount,
            Take => value - amount,
            _ => amount == 1 ? TopOf(opened) : toTheBottom == 1 ? BottomOf(opened) : opened.Dado,
        });

        private static int BottomOf(Buff opened) => opened.Cara == 0 ? Bottom : opened.Cara;
        private static int TopOf(Buff opened) => opened.Valor == 0 ? Top : opened.Valor;
        private static int Within(Buff opened, int value)
            => Math.Clamp(value, BottomOf(opened), Math.Max(BottomOf(opened), TopOf(opened)));
    }

    /// <summary>
    /// The halos and the counters of a fight as one cast found them. Its masks are judged against this
    /// and not against what its own rows do: handing the belaura over (33268 grade 3) switches the
    /// caster's off and gives it to the target "if the caster carries it", in that order.
    /// </summary>
    public sealed class HalosFound
    {
        private readonly Dictionary<Fighter, List<Halos.Halo>> _halos = new();
        private readonly Dictionary<Fighter, Dictionary<int, int>> _counters = new();

        public HalosFound(IEnumerable<Fighter> fighters, int round)
        {
            foreach (var fighter in fighters)
            {
                if (fighter == null || !fighter.Buffs.Puestos.Any(row => Halos.IsRow(row.EffectId) || Counters.IsRow(row.EffectId))) continue;
                var halos = Halos.Of(fighter.Buffs, round);
                if (halos.Count > 0) _halos[fighter] = halos;
                foreach (int counter in fighter.Buffs.Puestos.Where(row => row.EffectId == Counters.Open && row.Vivo(round))
                                               .Select(row => row.HechizoOrigen).Distinct())
                {
                    if (!_counters.TryGetValue(fighter, out var his)) _counters[fighter] = his = new();
                    his[counter] = Counters.Of(fighter.Buffs, counter, round) ?? 0;
                }
            }
        }

        public bool Any => _halos.Count > 0;

        /// <summary>Who carries a halo that is on, and which.</summary>
        public IEnumerable<(Fighter Bearer, Halos.Halo Halo)> All
            => _halos.SelectMany(one => one.Value.Select(halo => (one.Key, halo)));

        public IReadOnlyList<Halos.Halo> On(Fighter fighter)
            => _halos.TryGetValue(fighter, out var his) ? his : [];

        /// <summary>A fighter's counter, or null when he has none of that number.</summary>
        public int? Counter(Fighter fighter, int counter)
            => _counters.TryGetValue(fighter, out var his) && his.TryGetValue(counter, out int value) ? value : null;
    }
}
