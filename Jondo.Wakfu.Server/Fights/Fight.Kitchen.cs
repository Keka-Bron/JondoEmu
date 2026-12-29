using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Fight
{
    // Scenario 1719. The spells, orders, oven recipes, failures and score
    // are effects in the client. The server lays out the lanes and runs them.
    private static readonly int[] Recipes = [3051, 3053, 3054, 3055, 3056, 3057, 3058, 3059, 3060];
    private static readonly (Cell Start, Cell Exit)[] Lanes =
    [
        (new(-4, -12, 0), new(-4, 0, 0)),
        (new(-6, -4, 0), new(6, -4, 0)),
        (new(2, -12, 0), new(2, 0, 0)),
        (new(-6, -10, 0), new(6, -10, 0))
    ];
    private readonly Dictionary<Fighter, Cell> _exits = [];
    private int _nextLane;
    private int _kitchenScore;

    internal const int NannyLarva = 2819;
    internal static int KitchenLimit(int round) => round < 6 ? 1 : round < 10 ? 2 : 3;

    /// <summary>
    /// The nest of the Nanny Larva. The spells of the adepts, the barrel and the trap that takes whoever is garnished are the
    /// client's; where they lie is ours, since the client has no layout of it: a trap two cells from her on each side, so
    /// that a push takes her there, and a barrel beside each player.
    /// </summary>
    internal void OpenNest(FightSpell lesson, Fighter nanny)
    {
        if (lesson.AreaOf(789) is not { } barrel || lesson.AreaOf(790) is not { } trap)
            return;
        var run = new SpellRun(this, lesson);
        Cell centre = nanny.Cell;
        foreach (Cell side in Arena.Around(centre))
            if (Arena.At(2 * side.X - centre.X, 2 * side.Y - centre.Y) is { } end && IsFree(end))
            {
                // The trap has no picture of its own on this ground: the red tile of the same lesson shows where it is.
                if (lesson.AreaOf(1102) is { } warning)
                    Leave(run, Puzzle.Marking, warning, nanny, end, 1, 0, null, null);
                Leave(run, Puzzle.Marking, trap, nanny, end, 1, 0, null, null);
            }

        foreach (Fighter pupil in _fighters.Where(f => f.Team == 0 && f.Present && (f.Who.Kind == ActorKind.Player || f.Who.Hero != null)).ToList())
        {
            new SpellRun(this, lesson).Stand(pupil);
            foreach (Cell cell in Arena.Around(pupil.Cell).OrderByDescending(c => Arena.Distance(c, centre)))
                if (IsFree(cell) && Arena.Distance(cell, centre) >= 2 && !_zones.Exists(z => z.Cell == cell))
                {
                    Leave(run, Puzzle.Marking, barrel, pupil, cell, 1, 0, null, null);
                    break;
                }
        }
    }

    private void OpenKitchen()
    {
        Fighter chef = _fighters[0];
        FightSpell rules = chef.Who.Passives[0];
        var run = new SpellRun(this, rules);
        void Tile(int id, Cell at)
        {
            if (rules.AreaOf(id) is { } area && Arena.At(at.X, at.Y) == at && !_zones.Exists(z => z.Cell == at))
                Leave(run, Puzzle.Marking, area, chef, at, 1, 0, null, null);
        }

        Tile(769, new(-2, -7, 0));
        Tile(770, new(-1, -7, 0));
        Tile(771, new(0, -7, 0));
        foreach (var (start, exit) in Lanes)
        {
            bool vertical = start.X == exit.X;
            // The death script 120749 summons replacements on every 767/787
            // marker. Only the round scheduler may fill a vacant lane.
            Tile(768, exit);
            for (int step = 3; step <= 9; step += 3)
                foreach (int side in new[] { -1, 1 })
                    Tile(772, vertical ? new(start.X + side, start.Y + step, 0) : new(start.X + step, start.Y + side, 0));
        }
        _exits.Add(_fighters[1], Lanes[0].Exit);
        _nextLane = 1;
    }

    // One uncooked larva can satisfy one order of its colour. Several toppings
    // may use the same breed. A larva in an oven has already been scored.
    internal static List<int> NeededColours(IEnumerable<int> recipes, IEnumerable<int> onLane)
    {
        List<int> colours = [.. recipes.Select(id => id <= 3054 ? 0 : id <= 3057 ? 1 : 2)];
        foreach (int breed in onLane)
            colours.Remove(breed switch { 3206 => 0, 3239 => 1, 3240 => 2, _ => -1 });
        return colours;
    }

    private void SendLarva()
    {
        foreach (var larva in _exits.Keys.Where(f => !f.Present).ToArray())
            _exits.Remove(larva);
        if (_exits.Count >= KitchenLimit(_round))
            return;

        Fighter chef = _fighters[0];
        FightSpell rules = chef.Who.Passives[0];
        var pending = NeededColours(Recipes.Where(id => chef.InState(id) != null),
            _exits.Keys.Where(larva => larva.InState(3123) == null).Select(larva => larva.Who.Breed));
        if (pending.Count == 0)
            return;
        int colour = pending[Random.Shared.Next(pending.Count)];
        for (int i = 0; i < Lanes.Length; i++)
        {
            var (start, exit) = Lanes[_nextLane++ % Lanes.Length];
            if (!IsFree(start) || _exits.ContainsValue(exit))
                continue;
            int[] rows = start.X == exit.X ? [118953, 119966, 119967] : [120740, 120741, 120742];
            if (rules.EffectOf(rows[colour]) is { } call
                && rules.SummonOf((int)call.Values[0].At(1), (int)call.Values[1].At(1)) is { } kind)
            {
                var added = new Fighter(kind with
                {
                    Id = -(SummonIds | (uint)NextNumber()), FromWave = true,
                    Place = Middle with { X = start.X, Y = start.Y, Altitude = start.Altitude }
                }, 1, start) { Direction = Towards(start, exit) };
                _fighters.Add(added);
                _order.Add(added);
                _exits.Add(added, exit);
                Tell(new ActorSpawn([added.Arrival(Arena.World)!]), outside: true);
                Tell(new FightJoin(Id, added.Id, NumberOf(added.Team), added.Sheet(Id, Arena.World).Pack(_fighters.Count - 1 + _zones.Count(z => z.Row.Kind == "FAKE_FIGHTER"))), outside: true);
                foreach (var passive in added.Who.Passives)
                    new SpellRun(this, passive).Stand(added);
                Tell(new FightActionsEnd(Id));
                Tell(new FightTimelineNow(Id, Timeline(NobodyYet) with { Between = true }));
            }
            break;
        }
    }

    private void CrossKitchen(Fighter larva, bool tender)
    {
        if (!_exits.TryGetValue(larva, out var exit) || larva.InState(3123) != null)
            return;
        List<Cell> path = [larva.Cell];
        int steps = tender ? Math.Min(1, (int)larva.MovementPoints) : larva.MovementPoints;
        for (int i = 0; i < steps; i++)
        {
            var at = path[^1];
            if (at == exit)
                break;
            Cell next = new(at.X + Math.Sign(exit.X - at.X), at.Y + Math.Sign(exit.Y - at.Y), 0);
            if (!IsFree(next))
                break;
            path.Add(next);
        }
        if (path.Count > 1)
            Walk(larva, path);
    }

    internal static bool KitchenWon(int mode, bool alive, bool gone, int points) =>
        !gone && (mode == 1 ? alive : mode == 2 && points >= 400);

    private bool KitchenFinished(Fighter chef)
    {
        // The score display uses five points per state level (effect 119003).
        // On the third failure 120463 kills the chef and clears its states.
        if (chef.Present && chef.InState(3050) is { } score)
            _kitchenScore = score.Level * 5;
        bool normal = _puzzle!.Kitchen == 1;
        if (chef.Present && !(normal && _kitchenScore > 0 && Recipes.All(id => chef.InState(id) == null)))
            return false;
        End(KitchenWon(_puzzle.Kitchen, chef.Alive, chef.Gone, _kitchenScore) ? 0 : 1);
        return true;
    }
}
