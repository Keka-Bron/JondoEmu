using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>Bilbyza, dimension Citron. Only the player collects orbs. A bite ends
/// the game even if a jelly has been defeated earlier (tooltip.Pacgelax.PopUp).</summary>
internal sealed class Pacgelax
{
    internal const int Bonus = 426, Point = 427;
    private readonly Dictionary<Cell, int> _orbs = [];
    private int _frightenedThrough;
    internal bool Bitten { get; private set; }
    internal bool Won => !Bitten && _orbs.Count == 0;
    internal bool Frightened(int round) => round > 0 && round <= _frightenedThrough;
    internal IReadOnlyDictionary<Cell, int> Orbs => _orbs;

    private Pacgelax() { }

    internal static Pacgelax? Create(Arena maze, Cell start)
    {
        if (maze.At(start.X, start.Y) != start) return null;
        Pacgelax game = new();
        foreach (var cell in maze.All)
        {
            if (cell == start) continue;
            // World 479 is centred on (-1, 0). Keep the four large orbs
            // at its corners. Never create an orb on a wall or another floor.
            game._orbs[cell] = (cell.X is -8 or 6 && cell.Y is -7 or 7) ? Bonus : Point;
        }
        return game._orbs.Values.Count(id => id == Bonus) == 4 ? game : null;
    }

    internal int Collect(Cell cell, int round)
    {
        if (Bitten || !_orbs.Remove(cell, out int glyph)) return 0;
        if (glyph == Bonus) _frightenedThrough = round + 1;
        return glyph;
    }

    internal void Bite(int round)
    {
        if (!Won && !Frightened(round)) Bitten = true;
    }

    // Follow the corridors. Straight-line distance can favour a dead end
    // on the other side of a wall. Other jellies cannot share the same cell.
    internal Cell? Step(Arena maze, Cell jelly, Cell player, int round, Func<Cell, bool> free)
    {
        if (Won || Bitten) return null;
        var distances = new Dictionary<Cell, int> { [player] = 0 };
        Queue<Cell> queue = new();
        queue.Enqueue(player);
        while (queue.TryDequeue(out var here))
            foreach (var next in maze.Around(here))
                if (distances.TryAdd(next, distances[here] + 1)) queue.Enqueue(next);
        if (!distances.TryGetValue(jelly, out int current)) return null;
        int sign = Frightened(round) ? -1 : 1;
        return maze.Around(jelly).Where(c => c != player && distances.TryGetValue(c, out int d)
            && d * sign < current * sign && free(c)).Select(c => (Cell?)c).FirstOrDefault();
    }
}

public sealed partial class Fight
{
    private Pacgelax? _citron;

    private void OpenCitron()
    {
        Fighter player = _fighters[0];
        if (player.Who.Passives is not [var deck] || deck.Id != 92064 ||
            deck.AreaOf(Pacgelax.Point) is not { } point || deck.AreaOf(Pacgelax.Bonus) is not { } bonus ||
            Pacgelax.Create(Arena, player.Cell) is not { } game) return;
        var run = new SpellRun(this, deck);
        run.Go(player, player.Cell);
        _citron = game;
        foreach (var (cell, glyph) in game.Orbs)
            Leave(run, Puzzle.Marking, glyph == Pacgelax.Bonus ? bonus : point, player, cell, 1, 0, null, null);
    }

    private void TakeOrb(Fighter player, Zone zone)
    {
        int glyph = _citron!.Collect(player.Cell, _round);
        if (glyph == 0) return;
        Clear(zone);
        var deck = player.Who.Passives[0];
        if (deck.EffectOf(glyph == Pacgelax.Bonus ? 95020 : 95021) is { } score)
            new SpellRun(this, deck with { Effects = [score] }).Go(player, player.Cell);
        if (glyph == Pacgelax.Bonus) ChangeJellies(true);
    }

    // Presse-Gelee (3723) explicitly tests the target breed. Replace the actor
    // on its current cell for both the client and the server.
    private void ChangeJellies(bool scared)
    {
        Fighter player = _fighters[0];
        var deck = player.Who.Passives[0];
        int from = scared ? 2534 : 2451;
        if (deck.EffectOf(scared ? 95195 : 95194) is not { } call ||
            deck.SummonOf(scared ? 2451 : 2534, 0) is not { } body ||
            deck.EffectOf(95638) is not { } remove) return;
        foreach (var jelly in _fighters.Where(f => f.Present && f.Team == 1 && f.Who.Breed == from).ToList())
        {
            Kill(player, jelly, remove, quiet: true);
            Summon(player, call, body, jelly.Cell, 1, jelly.Direction);
        }
    }

    private void MoveJelly(Fighter jelly)
    {
        if (jelly.Team != 1) return;
        var player = _fighters[0];
        var path = new List<Cell> { jelly.Cell };
        for (int i = 0; i < jelly.MovementPoints; i++)
        {
            if (_citron!.Step(Arena, path[^1], player.Cell, _round, IsFree) is not { } next) break;
            path.Add(next);
        }
        if (path.Count > 1) Walk(jelly, path);
        if (jelly.Present && Arena.Around(jelly.Cell).Contains(player.Cell))
            _citron!.Bite(_round);
    }
}
