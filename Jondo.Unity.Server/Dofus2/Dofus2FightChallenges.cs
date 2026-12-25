using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The challenges of a fight against monsters: given as it begins, judged as things happen, paid at the end. Only the
/// characters are judged, not their summons; a summon's kill counts as its owner's.
/// </summary>
internal sealed partial class Dofus2Fight
{
    private sealed class Trial(int id)
    {
        public int Id { get; } = id;
        public int Percent { get; } = Dofus2Challenges.PercentOf(id);
        public Dofus2Fighter? Target { get; set; }
        public bool? Won { get; set; }
    }

    private readonly List<Trial> _trials = [];
    private readonly List<NetworkMessage> _news = [];

    // What has been done so far, for the challenges that look back.
    private readonly HashSet<(int Fighter, int Spell)> _castEver = [], _castThisTurn = [];
    private readonly Dictionary<int, int> _onlySpell = [], _onlyElement = [], _doomed = [];
    private readonly Dictionary<int, int> _attackers = [];
    private readonly HashSet<int> _killers = [], _readyWanted = [];
    private Dofus2Fighter? _focus, _casting;
    private int _killsThisTurn, _stepsThisTurn;

    /// <summary>The experience and loot the challenges won add, in percent.</summary>
    internal int ChallengeBonus => _trials.Where(t => t.Won == true).Sum(t => t.Percent);

    private static Dofus2Fighter Owner(Dofus2Fighter fighter)
    {
        while (fighter.Summoner is { } summoner) fighter = summoner;
        return fighter;
    }

    private static bool Judged(Dofus2Fighter fighter) => fighter is { Player: not null, Summoner: null, Team: 0 };

    private List<Dofus2Fighter> Prey => Main.Where(f => f.Team == 1 && f.Alive).ToList();

    private Trial? Open(int id) => _trials.FirstOrDefault(t => t.Id == id && t.Won is null);

    // ----- giving them ----------------------------------------------------------------------------------------

    /// <summary>One challenge in an ordinary fight, two in a dungeon.</summary>
    private void DrawChallenges()
    {
        if (_fightType != FightTypePvM || Id == 0) return;
        var side = Humans.Where(h => h.Team == 0 && !h.Gone).Select(h => new Dofus2Challenges.Member(h.Level, h.Player!.Character.Breed,
            h.Player.Character.Sex != 0, Dofus2Spells.Known(h.Player.Character.Breed, h.Level).ToHashSet())).ToList();
        Give(Dofus2Challenges.Draw(Dofus2Dungeons.IsRoom(_mapId) ? 2 : 1, side, [.. Prey.Select(m => m.Level)], Random.Shared));
    }

    /// <summary>The fight's challenges are these.</summary>
    internal void Give(IEnumerable<int> ids)
    {
        foreach (int id in ids)
        {
            var trial = new Trial(id);
            if (id is Dofus2Challenges.Volunteer or Dofus2Challenges.Reprieve or Dofus2Challenges.Elitist or Dofus2Challenges.HiredKiller) trial.Target = AnyPrey();
            _trials.Add(trial);
            _news.Add(Shown(trial));
            _news.Add(Info(165, id.ToString()));
        }
    }

    private Dofus2Fighter? AnyPrey() => Prey is { Count: > 0 } prey ? prey[Random.Shared.Next(prey.Count)] : null;

    private static ChallengeInfoMessage Shown(Trial trial) => new()
    {
        ChallengeId = (uint)trial.Id, TargetId = trial.Target?.Id ?? 0,
        BaseXpBonus = (uint)trial.Percent, ExtraXpBonus = 0, BaseDropBonus = (uint)trial.Percent, ExtraDropBonus = 0,
    };

    /// <summary>The challenges as they stand, for somebody who comes to a fight already begun.</summary>
    private IEnumerable<NetworkMessage> ChallengesShown() => _trials.SelectMany(t => t.Won is { } won
        ? new NetworkMessage[] { Shown(t), new ChallengeResultMessage { ChallengeId = (uint)t.Id, Success = won } }
        : [Shown(t)]);

    /// <summary>Who a challenge is about, for the player who clicked on it.</summary>
    private async Task ShowTargetsAsync(Dofus2Player player, int challengeId)
    {
        var trial = Open(challengeId);
        List<Dofus2Fighter> targets = trial?.Id switch
        {
            null => [],
            Dofus2Challenges.Cruel => [.. Prey.Where(p => p.Level == Prey.Min(q => q.Level))],
            Dofus2Challenges.Orderly => [.. Prey.Where(p => p.Level == Prey.Max(q => q.Level))],
            Dofus2Challenges.SmallFirst or Dofus2Challenges.MuleFirst => [.. Humans.Where(h => h.Team == 0 && h.Alive && h.Level == LowestLevel)],
            Dofus2Challenges.Focus when _focus is { Alive: true } focus => [focus],
            _ => trial.Target is { Alive: true } target ? [target] : [],
        };
        await player.Connection.SendAsync(new ChallengeTargetsListMessage
        {
            TargetIds = [.. targets.Select(t => t.Id)],
            // Nobody sees where an invisible fighter stands.
            TargetCells = [.. targets.Select(t => t.Visibility == 1 && t.Team == 1 ? -1 : t.Cell)],
        });
    }

    private int LowestLevel => Humans.Where(h => h.Team == 0).Min(h => h.Level);

    // ----- judging --------------------------------------------------------------------------------------------

    private void Settle(Trial trial, bool won, Dofus2Fighter? because = null)
    {
        trial.Won = won;
        _news.Add(new ChallengeResultMessage { ChallengeId = (uint)trial.Id, Success = won });
        _news.Add(won ? Info(167)
            : because is null ? Info(166) : Info(188, NameOf(Owner(because)), trial.Id.ToString()));
    }

    private void Fail(int id, Dofus2Fighter because)
    {
        if (Open(id) is { } trial) Settle(trial, false, because);
    }

    private void Aim(Trial trial, Dofus2Fighter? target)
    {
        if (target is null || target == trial.Target) return;
        trial.Target = target;
        _news.Add(new ChallengeTargetUpdateMessage { ChallengeId = (uint)trial.Id, TargetId = target.Id });
    }

    private void TurnStarted(Dofus2Fighter fighter)
    {
        if (_trials.Count == 0) return;
        _castThisTurn.Clear();
        _readyWanted.Clear();
        _killsThisTurn = _stepsThisTurn = 0;
        if (fighter.Team == 1 && _attackers.ContainsKey(fighter.Id)) Fail(Dofus2Challenges.Blitzkrieg, fighter);
        if (!Judged(fighter)) return;
        if (_doomed.TryGetValue(fighter.Id, out int left))
        {
            if (left == 0) Fail(Dofus2Challenges.Contamination, fighter);
            _doomed[fighter.Id] = left - 1;
        }
        if (Open(Dofus2Challenges.Unpredictable) is { } chosen) Aim(chosen, AnyPrey());
        foreach (var (id, spellId) in Dofus2Challenges.Wanted)
            if (Open(id) is not null && Dofus2Spells.Known(fighter.Player!.Character.Breed, fighter.Level).Contains(spellId)
                && fighter.Player.SpellOf(spellId) is { } spell && fighter.Ready(spell) && HasSlotFor(fighter, spell))
                _readyWanted.Add(id);
    }

    /// <summary>A character's turn is over, its points not yet given back.</summary>
    private void TurnOver(Dofus2Fighter fighter)
    {
        if (_trials.Count == 0 || !fighter.Alive || !Judged(fighter) || fighter.Buffs.Any(b => b.EffectId == 140)) return;
        if (_stepsThisTurn != 1) Fail(Dofus2Challenges.Zombie, fighter);
        if (fighter.Cell != fighter.TurnCell) Fail(Dofus2Challenges.Statue, fighter);
        if (fighter.Mp > 0) Fail(Dofus2Challenges.Nomad, fighter);
        if (fighter.Ap > 0) Fail(Dofus2Challenges.Impetuous, fighter);
        bool Beside(int team) => _fighters.Any(f => f != fighter && f.Alive && f.Team == team && Dofus2Maps.Distance(f.Cell, fighter.Cell) == 1);
        if (!Beside(1)) Fail(Dofus2Challenges.Bold, fighter);
        if (Beside(1)) Fail(Dofus2Challenges.Coward, fighter);
        if (!Beside(0)) Fail(Dofus2Challenges.Sticky, fighter);
        if (Beside(0)) Fail(Dofus2Challenges.Anchorite, fighter);
        if (_killsThisTurn is not (0 or 2)) Fail(Dofus2Challenges.TwoForOne, fighter);
        foreach (int id in _readyWanted)
            if (!_castThisTurn.Contains((fighter.Id, Dofus2Challenges.Wanted[id]))) Fail(id, fighter);
    }

    private void Walked(Dofus2Fighter fighter, int steps)
    {
        if (_turn >= 0 && _fighters[_turn] == fighter) _stepsThisTurn += steps;
    }

    private void WasCast(Dofus2Fighter fighter, int spell)
    {
        if (_trials.Count == 0 || !Judged(fighter)) return;
        if (spell == Dofus2Spells.Punch) Fail(Dofus2Challenges.Mystic, fighter);
        else Fail(Dofus2Challenges.Barbarian, fighter);
        if (!_castEver.Add((fighter.Id, spell))) Fail(Dofus2Challenges.Thrifty, fighter);
        if (!_castThisTurn.Add((fighter.Id, spell))) Fail(Dofus2Challenges.Versatile, fighter);
        if (_onlySpell.TryAdd(fighter.Id, spell) || _onlySpell[fighter.Id] == spell) return;
        Fail(Dofus2Challenges.Limited, fighter);
    }

    /// <summary>A character's damage reached an enemy, straight from its cast or from something it left behind.</summary>
    private void Attacked(Dofus2Fighter by, Dofus2Fighter target, int element)
    {
        if (_trials.Count == 0 || !Judged(by) || target.Team == by.Team) return;
        if (_casting == by) Fail(Dofus2Challenges.CleanHands, by);
        if (!_onlyElement.TryAdd(0, element) && _onlyElement[0] != element) Fail(Dofus2Challenges.Elemental, by);
        if (_focus is { Alive: true } focus && focus != target) Fail(Dofus2Challenges.Focus, by);
        _focus = target;
        if (Open(Dofus2Challenges.Elitist)?.Target is { Alive: true } elite && elite != target) Fail(Dofus2Challenges.Elitist, by);
        if (Open(Dofus2Challenges.Unpredictable)?.Target is { } chosen && chosen != target) Fail(Dofus2Challenges.Unpredictable, by);
        if (!_attackers.TryAdd(target.Id, by.Id) && _attackers[target.Id] != by.Id && target.Summoner is null)
        {
            Fail(Dofus2Challenges.Duel, by);
            Fail(Dofus2Challenges.OneEach, by);
        }
    }

    private void Hurt(Dofus2Fighter target, int lost)
    {
        if (_trials.Count == 0 || lost <= 0 || !Judged(target)) return;
        Fail(Dofus2Challenges.Untouchable, target);
        _doomed.TryAdd(target.Id, 3);
    }

    private void Healed(Dofus2Fighter by, Dofus2Fighter target)
    {
        if (_trials.Count == 0 || target.Team != 0) return;
        if (by.Team == 0) Fail(Dofus2Challenges.Incurable, by);
        if (Judged(target) && _turn >= 0 && _fighters[_turn] == target) Fail(Dofus2Challenges.Selfless, target);
    }

    private void TookFrom(Dofus2Fighter by, Dofus2Fighter target, string? stat)
    {
        if (_trials.Count == 0 || !Judged(by) || target.Team == by.Team) return;
        if (stat == "mp") Fail(Dofus2Challenges.MoveAlong, by);
        else if (stat == "ap") Fail(Dofus2Challenges.TimeFlies, by);
        else if (stat == "range") Fail(Dofus2Challenges.OutOfSight, by);
    }

    private void Fell(Dofus2Fighter by, Dofus2Fighter target)
    {
        if (_trials.Count == 0 || target.Summoner is not null) return;
        if (target.Team == 0)
        {
            _doomed.Remove(target.Id);
            Fail(Dofus2Challenges.Survivor, target);
            return;
        }
        var killer = Owner(by);
        _killers.Add(killer.Id);
        _killsThisTurn++;
        var left = Prey;
        if (left.Any(p => p.Level < target.Level)) Fail(Dofus2Challenges.Cruel, killer);
        if (left.Any(p => p.Level > target.Level)) Fail(Dofus2Challenges.Orderly, killer);
        if (killer.Player is { } player)
        {
            if (player.Character.Sex == 0) Fail(Dofus2Challenges.Females, killer);
            else Fail(Dofus2Challenges.Males, killer);
            if (killer.Level > LowestLevel)
            {
                Fail(Dofus2Challenges.SmallFirst, killer);
                Fail(Dofus2Challenges.MuleFirst, killer);
            }
        }
        if (Open(Dofus2Challenges.Volunteer) is { } first) Settle(first, first.Target == target, killer);
        if (Open(Dofus2Challenges.Reprieve) is { } last && last.Target == target && left.Count > 0) Settle(last, false, killer);
        if (Open(Dofus2Challenges.Elitist) is { } elite && elite.Target == target) Settle(elite, true);
        if (Open(Dofus2Challenges.HiredKiller) is { } hired)
        {
            if (hired.Target != target) Settle(hired, false, killer);
            else Aim(hired, AnyPrey());
        }
    }

    /// <summary>The fight is over: whatever was not failed by then is won, if the fight is.</summary>
    private void JudgeEnd(bool won)
    {
        if (won && _turn >= 0 && Judged(_fighters[_turn]) && _killsThisTurn == 1) Fail(Dofus2Challenges.TwoForOne, _fighters[_turn]);
        if (won && Humans.FirstOrDefault(h => Judged(h) && !h.Gone && !_killers.Contains(h.Id)) is { } idle)
        {
            Fail(Dofus2Challenges.Sharing, idle);
            Fail(Dofus2Challenges.OneEach, idle);
        }
        // Somebody who fell and was raised again does count as alive.
        if (won && Humans.FirstOrDefault(h => h.Team == 0 && !h.Alive) is { } dead) Fail(Dofus2Challenges.MulesAlive, dead);
        foreach (var trial in _trials.Where(t => t.Won is null).ToList()) Settle(trial, won);
    }

    /// <summary>What the challenges have to tell, to everybody in the fight.</summary>
    private async Task TellNewsAsync()
    {
        if (_news.Count == 0) return;
        var news = _news.ToArray();
        _news.Clear();
        await SendAsync(news);
    }

    /// <summary>How the fight's challenges stand (for the tests): true won, false failed, null still open.</summary>
    internal bool? ChallengeState(int id) => _trials.FirstOrDefault(t => t.Id == id)?.Won;
}
