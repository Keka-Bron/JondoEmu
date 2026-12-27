using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What a simulated player does with its time: strolls, sits, eats, hunts, and fights whoever challenges it.</summary>
internal sealed partial class Dofus2Bot
{
    private const int Sit = 1;
    private const int MostStepsInATurn = 14;

    /// <summary>A fight that nobody real is in and does not end is given up after this long.</summary>
    private static readonly TimeSpan LongestFight = TimeSpan.FromMinutes(12);

    private bool Called => _fighting || _duel != 0;

    private async Task PlayAsync()
    {
        while (Me is { } me)
        {
            if (_fighting) await FightAsync();
            else if (_duel != 0) await AcceptAsync();
            else if (_leaving || DateTime.UtcNow >= _leaveAt)
            {
                _leaving = true;
                return;
            }
            else
            {
                if (_grown) await GrowAsync(me);
                else await (Dofus2Bots.Orders?.Invoke(this, me) ?? ActAsync(me));
                await PauseAsync(Dofus2Bots.Between(Dofus2Bots.Breath, _dice), () => Called || _leaving || _grown);
            }
        }
    }

    // ----- between fights -------------------------------------------------------------------------------------

    /// <summary>One thing to do, drawn, each giving way to the next when it cannot be done here.</summary>
    private async Task ActAsync(Dofus2Player me)
    {
        if (Dofus2Souls.IsDead(me))
        {
            await RiseAsync(me);
            return;
        }
        if (await RecoverAsync(me)) return;
        int roll = _dice.Next(100);
        if (roll < 40 && await HuntAsync(me)) return;
        if (roll < 65 && await TravelAsync(me)) return;
        if (roll < 90) await StrollAsync(me);
        else await GestureAsync(me);
    }

    /// <summary>
    /// What came with its level: the points go to its element, with a part for its life, and to that element's spells;
    /// then it puts on what it brought to wear. The client sends the same, a request each.
    /// </summary>
    private async Task GrowAsync(Dofus2Player me)
    {
        _grown = false;
        int points = me.Progress.StatsPoints, health = points / 4;
        if (health > 0) await _wire.SendAsync(new StatsUpgradeRequestMessage { StatId = Dofus2BotKit.Vitality, BoostPoint = (uint)health });
        if (points > health) await _wire.SendAsync(new StatsUpgradeRequestMessage { StatId = (uint)_element.Stat, BoostPoint = (uint)(points - health) });

        int left = me.Progress.SpellsPoints;
        var spells = Dofus2Belongings.SpellsOf(me).OrderByDescending(id => Dofus2Spells.Level(id, 1)!.Damages.Any(d => _element.Damages.Contains(d.EffectId))).ToList();
        foreach (int id in spells)
        {
            int top = Math.Min(Dofus2Spells.LevelCount(id), me.Level >= 100 ? 6 : 5);
            for (int level = me.Progress.SpellLevel(id); level < top && left >= level && Dofus2Spells.Level(id, level + 1)!.MinPlayerLevel <= me.Level; level++)
            {
                await _wire.SendAsync(new SpellUpgradeRequestMessage { SpellId = (uint)id });
                left -= level;
            }
        }
        foreach (var (item, slot) in Dofus2BotKit.ToWear(me))
            await _wire.SendAsync(new ObjectSetPositionMessage { ObjectUID = (uint)item.Uid, Position = (uint)slot, Quantity = 1 });
    }

    /// <summary>With little life left it eats, or sits down until some is back. True while it has to wait.</summary>
    private async Task<bool> RecoverAsync(Dofus2Player me)
    {
        if (Dofus2Souls.EnergyOf(me) < Dofus2Souls.Most / 2) await EatAsync(me, energy: true);
        if (me.Life >= me.MaxLife * 6 / 10) return false;
        if (await EatAsync(me, energy: false)) return true;
        if (Dofus2Social.Of(me).Emote != Sit) await _wire.SendAsync(new EmotePlayRequestMessage { EmoteId = Sit });
        return true;
    }

    private async Task<bool> EatAsync(Dofus2Player me, bool energy)
    {
        if (Dofus2BotKit.Remedy(me, energy) is not { } remedy) return false;
        await _wire.SendAsync(new ObjectUseMultipleMessage { ObjectUID = (uint)remedy.Item.Uid, Quantity = (uint)remedy.Quantity });
        return true;
    }

    /// <summary>A tomb lets its soul go, and the soul asks the phoenix it finds itself at to live again.</summary>
    private Task RiseAsync(Dofus2Player me)
    {
        if (Dofus2Souls.IsTomb(me)) return _wire.SendAsync(new GameRolePlayFreeSoulRequestMessage());
        foreach (var statue in Dofus2Interactives.On(me.MapId))
            for (int i = 0; i < statue.Skills.Count; i++)
                if (statue.Skills[i].Skill == Dofus2Souls.RiseSkill)
                    return _wire.SendAsync(new InteractiveUseRequestMessage { ElemId = (uint)statue.Id, SkillInstanceUid = Dofus2Interactives.SkillUid(statue.Id, i) });
        // Nothing to rise at here: the next visit begins alive or at another phoenix.
        _leaving = true;
        return Task.CompletedTask;
    }

    /// <summary>It sits down or gets up, makes one of its gestures, or just turns round.</summary>
    private Task GestureAsync(Dofus2Player me)
    {
        var emotes = Dofus2Social.EmotesOf(me);
        return _dice.Next(3) switch
        {
            0 => _wire.SendAsync(new GameMapChangeOrientationRequestMessage { Direction = (uint)(_dice.Next(4) * 2 + 1) }),
            1 when emotes.Count > 0 => _wire.SendAsync(new EmotePlayRequestMessage { EmoteId = (uint)emotes[_dice.Next(emotes.Count)] }),
            _ => _wire.SendAsync(new EmotePlayRequestMessage { EmoteId = Sit }),
        };
    }

    // ----- walking --------------------------------------------------------------------------------------------

    private const int StrollLength = 14;

    /// <summary>A few steps to some cell near by.</summary>
    internal async Task StrollAsync(Dofus2Player me)
    {
        long map = me.MapId;
        var near = Dofus2Maps.Reachable(map, me.CellId).Where(c => c != me.CellId && Dofus2Maps.Distance(c, me.CellId) <= StrollLength
                                                                   && Dofus2BotPaths.MayStop(map, c)).ToList();
        if (near.Count > 0) await WalkAsync(me, near[_dice.Next(near.Count)]);
    }

    /// <summary>To the border and over it, staying in its region more often than not.</summary>
    internal async Task<bool> TravelAsync(Dofus2Player me)
    {
        int region = Dofus2Maps.SubAreaOf(me.MapId);
        var ways = Dofus2BotPaths.WaysOut(me.MapId);
        if (ways.Count == 0) return false;
        bool strays = _dice.Next(4) == 0;
        var reached = Dofus2Maps.Reachable(me.MapId, me.CellId);
        foreach (var (to, cells) in ways.OrderByDescending(w => strays || Dofus2Maps.SubAreaOf(w.To) == region).ThenBy(_ => _dice.Next()))
        {
            var doors = cells.Where(reached.Contains).ToList();
            if (doors.Count == 0) continue;
            int door = doors.OrderBy(c => Dofus2Maps.Distance(c, me.CellId)).ElementAt(_dice.Next(Math.Min(3, doors.Count)));
            if (door != me.CellId && !await WalkAsync(me, door)) return true;
            int before = _arrivals;
            await _wire.SendAsync(new ChangeMapMessage { MapId = (uint)to });
            await PauseAsync(Patience, () => _arrivals > before || Called);
            return true;
        }
        return false;
    }

    /// <summary>
    /// The walk is asked for, takes the time the client's character would, and is confirmed. Somebody's challenge, or a
    /// fight, stops it where it has got to. True once it is there.
    /// </summary>
    private async Task<bool> WalkAsync(Dofus2Player me, int target)
    {
        var path = Dofus2BotPaths.Find(me.MapId, me.CellId, target);
        if (path.Count < 2) return false;
        _blocked = false;
        await _wire.SendAsync(new GameMapMovementRequestMessage { MapId = (uint)me.MapId, KeyMovements = Dofus2BotPaths.Corners(path) });
        bool runs = path.Count > Dofus2BotPaths.ShortWalk;
        var times = path.Zip(path.Skip(1), (a, b) => Dofus2BotPaths.StepTime(a, b, runs)).ToList();
        long began = Environment.TickCount64;
        if (await PauseAsync(TimeSpan.FromMilliseconds(times.Sum()), () => Called || _blocked))
        {
            if (_blocked || _fighting) return false;
            long gone = Environment.TickCount64 - began;
            int steps = times.TakeWhile(t => (gone -= t) >= 0).Count();
            await _wire.SendAsync(new GameMapMovementCancelMessage { CellId = (uint)path[steps] });
            return false;
        }
        await _wire.SendAsync(new GameMapMovementConfirmMessage());
        await PauseAsync(250, 500);
        return me.CellId == target;
    }

    // ----- fights ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Walks onto a group of about its own strength. With somebody real on the map it leaves them a group at least: the
    /// monsters are there for them first.
    /// </summary>
    internal async Task<bool> HuntAsync(Dofus2Player me)
    {
        // Losing this one would leave it dead: it has to get its energy back first.
        if (Dofus2Souls.EnergyOf(me) <= 10 * me.Level) return false;
        long map = me.MapId;
        if (Dofus2Dungeons.IsRoom(map) || Dofus2Monsters.IsLair(map) || Dofus2Tutorial.Is(map)) return false;
        var groups = Dofus2Monsters.On(map);
        var reached = Dofus2Maps.Reachable(map, me.CellId);
        List<int> prey;
        lock (groups)
        {
            if (groups.Count < 2 && Dofus2World.HasPeople(map)) return false;
            prey = groups.Where(g => g is { Called: false, Owner: null } && reached.Contains(g.CellId) && IsMatch(g, me.Level)).Select(g => g.CellId).ToList();
        }
        if (prey.Count == 0) return false;
        int cell = prey[_dice.Next(prey.Count)];
        if (cell == me.CellId || !await WalkAsync(me, cell)) return true;
        await PauseAsync(TimeSpan.FromSeconds(3), () => _fighting);
        return true;
    }

    /// <summary>Not more than it can beat by itself, nor what is far beneath it.</summary>
    internal static bool IsMatch(Dofus2MonsterGroup group, int level)
    {
        int together = group.Monsters.Sum(m => Dofus2Monsters.GradeOf(m.Kind, m.Grade).Level);
        return together <= Math.Max(8, level * 12 / 10) && together >= level / 4;
    }

    /// <summary>It never says no to a challenge.</summary>
    private async Task AcceptAsync()
    {
        await PauseAsync(800, 2200);
        int duel = _duel;
        _duel = 0;
        if (duel == 0 || _fighting) return;
        await _wire.SendAsync(new GameRolePlayPlayerFightFriendlyAnswerMessage { FightId = duel, Accept = true });
        await PauseAsync(TimeSpan.FromSeconds(3), () => _fighting);
    }

    /// <summary>From the placement to being back on its map. Between its turns it only waits to be told.</summary>
    private async Task FightAsync()
    {
        var began = DateTime.UtcNow;
        while (_fighting)
        {
            if (_myTurn) await TurnAsync();
            else if (!await PauseAsync(TimeSpan.FromSeconds(60), () => _myTurn || !_fighting)
                     && DateTime.UtcNow - began > LongestFight && Me?.Fight is { HasPeople: false })
                await _wire.SendAsync(new GameContextQuitMessage());
        }
        await PauseAsync(1000, 3500);
    }

    private async Task TurnAsync()
    {
        await PauseAsync(600, 1400);
        int refused = -1;
        for (int step = 0; step < MostStepsInATurn && _myTurn && _fighting; step++)
        {
            if (Me is not { Fight: { } fight } me || await fight.AdviseAsync(me, refused) is not { } move) break;
            _refused = false;
            await _wire.SendAsync(move.IsWalk
                ? new GameMapMovementRequestMessage { MapId = (uint)_map, KeyMovements = [.. move.Walk] }
                : new GameActionFightCastRequestMessage { SpellId = (uint)move.Spell, CellId = move.Cell });
            // The time the others' clients need to show it.
            await PauseAsync(TimeSpan.FromMilliseconds(move.IsWalk ? 400 + 250 * move.Walk.Count : _dice.Next(1200, 2100)), () => !_myTurn || !_fighting || _refused);
            refused = _refused ? move.Spell : -1;
        }
        if (!_myTurn || !_fighting) return;
        _myTurn = false;
        await _wire.SendAsync(new GameFightTurnFinishMessage());
    }
}
