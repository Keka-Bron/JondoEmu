using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Fight
{
    private Fighter? _patient;
    private int _lastDrink = -1;

    internal void OpenQuarantine()
    {
        if (Arena.World != 720 || Against?.Ordeal.Starts is not { Count: > 0 }
            || _fighters.Find(f => f.Team == 1 && f.Who.Breed == 2803) is not { } patient
            || patient.Castable.FirstOrDefault(s => s.Id == 4014) is not { } rules
            || rules.AreaOf(630) is not { } barrel)
            return;

        _patient = patient;
        var run = new SpellRun(this, rules);
        // Keep the approach clear. These are destructible ground areas, not monsters.
        foreach (var (x, y) in new[] { (0,-33), (0,-31), (1,-33), (1,-31), (2,-33), (2,-31) })
            if (Arena.At(x, y) is { Altitude: 72 } cell && IsFree(cell))
            {
                var zone = Leave(run, Puzzle.Marking, barrel, patient, cell, 1, 0, null, null);
                zone.Body.SetHealth((int)barrel.Values[1], most: true);
            }
    }

    private void BreakBarrel(Zone barrel)
    {
        // Area 630 grants one level of 2365 in its 3x3 square. At level three
        // the client's own effect 107114 ends the infected Bwork's fight.
        if (_patient is { Present: true } patient && _lastDrink != Round
            && Math.Abs(patient.Cell.X - barrel.Cell.X) <= 1 && Math.Abs(patient.Cell.Y - barrel.Cell.Y) <= 1)
        {
            _lastDrink = Round;
            barrel.Run.Act(barrel, patient);
        }
        Clear(barrel);
    }
}
