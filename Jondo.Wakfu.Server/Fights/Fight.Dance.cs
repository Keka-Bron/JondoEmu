namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Fight
{
    // Spell 3700 chooses one dance or beatbox for each element, in random order.
    // The eight borrowed spells use the glyph ID and state rank to check each move.
    internal static int[] DanceSequence(Random random)
    {
        int[] steps = [.. Enumerable.Range(0, 4).Select(colour => 1932 + colour + 10 * random.Next(2))];
        random.Shuffle(steps);
        return steps;
    }

    private bool _danceStarted;
    private void OpenDanceFloor()
    {
        var player = _fighters[0];
        if (player.Who.Passives.FirstOrDefault() is not { } rules)
            return;
        foreach (var effect in player.Who.Passives)
            new SpellRun(this, effect).Go(player, player.Cell);
        var run = new SpellRun(this, rules);
        var cells = Arena.Around(player.Cell).ToArray();
        if (cells.Length != 4)
            return;
        Random.Shared.Shuffle(cells);
        for (int i = 0; i < cells.Length; i++)
        {
            if (rules.AreaOf(527 + i) is not { } glyph)
                return;
            Leave(run, Puzzle.Marking, glyph, player, cells[i], 1, 0, null, null);
        }
        _danceStarted = player.Who.Passives.Skip(1).Count(s => player.InState(-s.Id) != null) == 4;
    }

    private bool DanceFinished(Fighter player, bool roundEnded)
    {
        bool done = _danceStarted && player.Present && !roundEnded && player.ActionPoints == 0 && player.Who.Passives.Skip(1).All(s => player.InState(-s.Id) == null);
        if (!done && player.Present && !roundEnded)
            return false;
        End(done ? 0 : 1);
        return true;
    }
}
