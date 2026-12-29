using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

public sealed partial class Fight
{
    internal static (int Kind, int X, int Y)[] Lineup(int match) => match switch
    {
        1 => [(2781, 5, -2), (2782, 6, 2)],
        2 => [(2781, 4, -2), (2780, 6, 0), (2782, 5, 2)],
        _ => [(2781, 4, -2), (2781, 4, 2), (2780, 6, 3), (2782, 5, 0)]
    };

    private Fighter? _ball, _holder;
    internal Fighter? Ball => _ball;
    internal Fighter? BallHolder => _holder;
    private int? _touchdown;

    internal static bool InGoal(int team, Cell cell) =>
        cell.Altitude == 0 && Math.Abs(cell.Y) <= 4 && (team == 0 ? cell.X is 7 or 8 : cell.X is -7 or -8);

    internal void OpenField()
    {
        Fighter captain = _fighters[0];
        _ball = _fighters.Single(f => f.Who.Breed == 2783);
        FightSpell rules = captain.Who.Passives[0];
        var run = new SpellRun(this, rules);
        void Mark(int id, int x, int y)
        {
            if (rules.AreaOf(id) is { } area && Arena.At(x, y) is { } cell)
                Leave(run, Puzzle.Marking, area, captain, cell, 1, 0, null, null);
        }
        for (int y = -4; y <= 4; y++)
        {
            Mark(625, 7, y);
            Mark(625, 8, y);
            Mark(626, -7, y);
            Mark(626, -8, y);
            Mark(635, -5, y);
        }
    }

    private bool LegalPlay(Fighter actor, int spell, Cell cell)
    {
        if (_ball is null)
            return true;
        return spell switch
        {
            4025 => _holder == actor && StandingAt(cell) is { } mate && mate != _ball && mate.Team == actor.Team && Arena.Around(cell).Any(IsFree),
            4026 => cell == _ball.Cell && actor != _holder,
            4044 => actor == _holder && cell == _ball.Cell && InGoal(actor.Team, cell),
            4045 => actor == _holder && InGoal(actor.Team, actor.Cell),
            _ => true
        };
    }

    // Keep an adjacent cell for the ball when the runner moves or passes.
    private void FollowBall(Fighter actor)
    {
        if (_ball is not { Present: true } || _holder != actor)
            return;
        if (!actor.Present)
        {
            _holder = null;
            return;
        }
        PlaceBall(actor);
    }

    private void PlaceBall(Fighter runner)
    {
        Fighter ball = _ball!;
        int forward = runner.Team == 0 ? 1 : -1;
        var choices = Arena.Around(runner.Cell).Where(c => c == ball.Cell || IsFree(c))
            .OrderByDescending(c => InGoal(runner.Team, c)).ThenBy(c => c.X * forward).ThenBy(c => Arena.Distance(c, ball.Cell)).ToList();
        if (choices.Count == 0)
        {
            _holder = null;
            return;
        }
        _holder = runner;
        Cell old = ball.Cell;
        if (choices[0] == old)
            return;
        ball.Cell = choices[0];
        Tell(new FighterMove(Id, NextNumber(), ball.Id, Towards(old, ball.Cell), [old, ball.Cell]));
        Moved(ball, old);
    }

    private bool PlayBall(Fighter actor, int spell, Cell target)
    {
        if (_ball is null)
            return false;
        switch (spell)
        {
            case 4026:
                _holder = actor;
                return true;
            case 4025:
                PlaceBall(StandingAt(target)!);
                return true;
            case 4044 or 4045:
                _touchdown = actor.Team;
                return true;
            default:
                return false;
        }
    }
}
