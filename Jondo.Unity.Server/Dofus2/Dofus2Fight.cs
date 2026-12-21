using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Someone in a 2.x fight: the player, or one of the monsters of the group.</summary>
internal sealed class Dofus2Fighter
{
    public required int Id { get; init; }
    public required int Team { get; init; }
    public required EntityLook Look { get; init; }
    public required int Level { get; init; }
    public int Cell { get; set; }
    public int Direction { get; set; } = 1;
    public int Life { get; set; }
    public int MaxLife { get; init; }
    public int Ap { get; set; }
    public int MaxAp { get; init; }
    public int Mp { get; set; }
    public int MaxMp { get; init; }
    public bool Alive => Life > 0;
    public Dofus2Player? Player { get; init; }
    public Dofus2MonsterKind? Kind { get; init; }
    public int Grade { get; init; }
    public (int Neutral, int Earth, int Water, int Air, int Fire) Resist { get; init; }

    public GameFightMinimalStats Stats() => new()
    {
        LifePoints = (uint)Math.Max(0, Life),
        MaxLifePoints = (uint)MaxLife,
        BaseMaxLifePoints = (uint)MaxLife,
        ActionPoints = Ap,
        MaxActionPoints = MaxAp,
        MovementPoints = Mp,
        MaxMovementPoints = MaxMp,
        NeutralElementResistPercent = Resist.Neutral,
        EarthElementResistPercent = Resist.Earth,
        WaterElementResistPercent = Resist.Water,
        AirElementResistPercent = Resist.Air,
        FireElementResistPercent = Resist.Fire,
        // The client foresees tackles on its own path; without a rule of ours for them, nobody tackles.
        TackleEvade = (uint)(Player is null ? 0 : 1000),
        InvisibilityState = 3,
    };

    public GameFightFighterInformations Informations() => Player is { } player
        ? new GameFightCharacterInformations
        {
            ContextualId = Id, Look = Look,
            Disposition = new EntityDispositionInformations { CellId = Cell, Direction = (uint)Direction },
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            Name = player.Character.Name, Level = (uint)Level,
            AlignmentInfos = new ActorAlignmentInformations(), Breed = player.Character.Breed,
        }
        : new GameFightMonsterInformations
        {
            ContextualId = Id, Look = Look,
            Disposition = new EntityDispositionInformations { CellId = Cell, Direction = (uint)Direction },
            TeamId = (uint)Team, Alive = Alive, Stats = Stats(),
            CreatureGenericId = (uint)Kind!.Id, CreatureGrade = (uint)Grade,
        };
}

/// <summary>
/// A 2.x fight of one player against a group of monsters, in the order the 2012 client needs it (see
/// JondoPlayRoot/agents/results/flash207_fight_flow.md): entering, placement, turns with their sequences and the
/// client's turn-ready handshake, the monsters' turns, and the end with its results.
/// </summary>
internal sealed class Dofus2Fight
{
    private const string Tag = "fight";
    private const int FightTypePvM = 4;
    private static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(45);

    private enum Phase { Entering, Placement, PlayerTurn, WaitingReady, Ending, Ended }

    private readonly Dofus2Player _player;
    private readonly Dofus2MonsterGroup _group;
    private readonly List<Dofus2Fighter> _fighters = [];
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly DateTime _started = DateTime.UtcNow;
    private readonly List<int> _challengerCells;
    private readonly List<int> _defenderCells;
    private Phase _phase = Phase.Entering;
    private int _turn = -1;
    private int _round;
    private int _turnNumber;
    private int _action;

    private Dofus2Fighter Me => _fighters[0];
    private long MapId => _player.MapId;

    private Dofus2Fight(Dofus2Player player, Dofus2MonsterGroup group)
    {
        _player = player;
        _group = group;
        (_challengerCells, _defenderCells) = PlacementCells(player.MapId, player.CellId);
        int level = player.Level;
        _fighters.Add(new Dofus2Fighter
        {
            Id = player.ActorId, Team = 0, Player = player, Level = level,
            Look = Dofus2World.LookOf(player),
            Cell = _challengerCells[0], Life = Math.Max(1, player.Life), MaxLife = player.MaxLife,
            Ap = player.ActionPoints, MaxAp = player.ActionPoints, Mp = player.MovementPoints, MaxMp = player.MovementPoints,
        });
        int n = 0;
        foreach (var (kind, grade) in group.Monsters)
        {
            var g = Dofus2Monsters.GradeOf(kind, grade);
            _fighters.Add(new Dofus2Fighter
            {
                Id = -(++n), Team = 1, Kind = kind, Grade = g.Grade, Level = g.Level, Look = kind.Look,
                Cell = _defenderCells[(n - 1) % _defenderCells.Count], Direction = 5,
                Life = g.Life, MaxLife = g.Life, Ap = g.ActionPoints, MaxAp = g.ActionPoints,
                Mp = g.MovementPoints, MaxMp = g.MovementPoints,
                Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire),
            });
        }
    }

    // ----- entering -------------------------------------------------------------------------------------------

    /// <summary>The player walked onto a group: the fight starts, the group leaves the map.</summary>
    public static async Task StartAsync(Dofus2Player player, Dofus2MonsterGroup group)
    {
        if (player.Fight is not null || !Dofus2Monsters.Take(group)) return;
        var fight = new Dofus2Fight(player, group);
        player.Fight = fight;
        await Dofus2World.LeaveMapForFightAsync(player, group);
        Dofus2Log.Info(Tag, $"{player.Character.Name} attacks {string.Join(", ", group.Monsters.Select(m => $"{m.Kind.Id}/{m.Grade}"))} on {player.MapId}");
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.FIGHT },
            new GameFightStartingMessage { FightType = FightTypePvM },
            new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = Dofus2World.MapKey });
    }

    public async Task HandleAsync(NetworkMessage message)
    {
        await _lock.WaitAsync();
        try
        {
            switch (message)
            {
                case GameContextReadyMessage when _phase == Phase.Entering:
                    await JoinAsync();
                    break;
                case GameFightPlacementPositionRequestMessage place when _phase == Phase.Placement:
                    await PlaceAsync((int)place.CellId);
                    break;
                case GameFightReadyMessage { IsReady: true } when _phase == Phase.Placement:
                    await BeginAsync();
                    break;
                case GameMapMovementRequestMessage move when MyTurn:
                    await MoveAsync(move);
                    break;
                case GameActionFightCastRequestMessage cast when MyTurn:
                    await CastAsync((int)cast.SpellId, (int)cast.CellId);
                    break;
                case GameActionFightCastOnTargetRequestMessage cast when MyTurn:
                    if (_fighters.FirstOrDefault(f => f.Id == cast.TargetId && f.Alive) is { } target)
                        await CastAsync((int)cast.SpellId, target.Cell);
                    break;
                case GameFightTurnFinishMessage when MyTurn:
                    await EndTurnAsync();
                    break;
                case GameFightTurnReadyMessage when _phase == Phase.WaitingReady:
                    await NextTurnAsync();
                    break;
                case GameActionAcknowledgementMessage when _phase == Phase.Ending:
                    // The client played the blow that decided the fight: now the results.
                    await EndedAsync();
                    break;
            }
        }
        finally { _lock.Release(); }
    }

    private bool MyTurn => _phase == Phase.PlayerTurn && _fighters[_turn] == Me;

    private async Task JoinAsync()
    {
        _phase = Phase.Placement;
        var messages = new List<NetworkMessage>
        {
            new GameFightJoinMessage
            {
                CanBeCancelled = false, CanSayReady = true, IsSpectator = false, IsFightStarted = false,
                TimeMaxBeforeFightStart = 0, FightType = FightTypePvM,
            },
            new GameFightPlacementPossiblePositionsMessage
            {
                PositionsForChallengers = _challengerCells.Select(c => (uint)c).ToList(),
                PositionsForDefenders = _defenderCells.Select(c => (uint)c).ToList(),
                TeamNumber = 0,
            },
        };
        messages.AddRange(_fighters.Select(f => (NetworkMessage)new GameFightShowFighterMessage { Informations = f.Informations() }));
        await _player.Connection.SendAsync([.. messages]);
    }

    private async Task PlaceAsync(int cell)
    {
        if (!_challengerCells.Contains(cell) || _fighters.Any(f => f.Cell == cell))
        {
            await _player.Connection.SendAsync(new GameEntityDispositionErrorMessage());
            return;
        }
        Me.Cell = cell;
        await _player.Connection.SendAsync(new GameEntitiesDispositionMessage
        {
            Dispositions = [new IdentifiedEntityDispositionInformations { CellId = cell, Direction = (uint)Me.Direction, Id = Me.Id }],
        });
    }

    private async Task BeginAsync()
    {
        await _player.Connection.SendAsync(
            new GameFightHumanReadyStateMessage { CharacterId = (uint)Me.Id, IsReady = true },
            new GameFightStartMessage(),
            new GameFightTurnListMessage { Ids = _fighters.Select(f => f.Id).ToList(), DeadsIds = [] },
            new GameFightSynchronizeMessage { Fighters = _fighters.Select(f => f.Informations()).ToList() });
        _turn = -1;
        await NextTurnAsync();
    }

    // ----- turns ----------------------------------------------------------------------------------------------

    private async Task NextTurnAsync()
    {
        if (await EndedAsync()) return;
        do
        {
            _turn++;
            if (_turn >= _fighters.Count)
            {
                _turn = 0;
            }
            if (_turn == 0)
            {
                _round++;
                await _player.Connection.SendAsync(new GameFightNewRoundMessage { RoundNumber = (uint)_round });
            }
        } while (!_fighters[_turn].Alive);

        var fighter = _fighters[_turn];
        fighter.Ap = fighter.MaxAp;
        fighter.Mp = fighter.MaxMp;
        int turnNumber = ++_turnNumber;
        if (fighter == Me)
        {
            _phase = Phase.PlayerTurn;
            await _player.Connection.SendAsync(
                Dofus2World.StatsOf(_player, Me.Life, Me.Ap, Me.Mp),
                new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = (uint)(TurnTime.TotalSeconds * 10) });
            _ = Task.Delay(TurnTime).ContinueWith(async _ =>
            {
                await _lock.WaitAsync();
                try
                {
                    if (_turnNumber == turnNumber && _phase == Phase.PlayerTurn) await EndTurnAsync();
                }
                finally { _lock.Release(); }
            });
            return;
        }
        await _player.Connection.SendAsync(new GameFightTurnStartMessage { Id = fighter.Id, WaitTime = 0 });
        await MonsterTurnAsync(fighter);
        if (Decided)
        {
            // No acknowledgement comes for a monster's actions: give the client time to play the last one.
            EndLater(TimeSpan.FromSeconds(2));
            return;
        }
        await EndTurnAsync();
    }

    private async Task EndTurnAsync()
    {
        var fighter = _fighters[_turn];
        _phase = Phase.WaitingReady;
        await _player.Connection.SendAsync(
            new GameFightTurnEndMessage { Id = fighter.Id },
            new GameFightTurnReadyRequestMessage { Id = fighter.Id });
    }

    // ----- moving ---------------------------------------------------------------------------------------------

    private async Task MoveAsync(GameMapMovementRequestMessage move)
    {
        var cells = move.KeyMovements.Select(k => (int)(k & 0xFFF)).ToList();
        if (cells.Count < 2 || cells[0] != Me.Cell)
        {
            await _player.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        // The keys are the corners of the path: every stretch between two of them is a straight line.
        int steps = 0;
        for (int i = 1; i < cells.Count; i++) steps += Dofus2Maps.Distance(cells[i - 1], cells[i]);
        int end = cells[^1];
        if (steps == 0 || steps > Me.Mp || !Free(end))
        {
            await _player.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        await SendMoveAsync(Me, move.KeyMovements, end, steps);
    }

    private async Task SendMoveAsync(Dofus2Fighter fighter, List<uint> keys, int end, int steps)
    {
        fighter.Cell = end;
        fighter.Direction = (int)(keys[^1] >> 12 & 7);
        fighter.Mp -= steps;
        int action = NextAction();
        await _player.Connection.SendAsync(
            new SequenceStartMessage { SequenceType = 5, AuthorId = fighter.Id },
            new GameMapMovementMessage { KeyMovements = keys, ActorId = fighter.Id },
            new GameActionFightPointsVariationMessage { ActionId = 129, SourceId = fighter.Id, TargetId = fighter.Id, Delta = -steps },
            new SequenceEndMessage { ActionId = (uint)action, AuthorId = fighter.Id, SequenceType = 5 });
    }

    private bool Free(int cell) =>
        Dofus2Maps.IsWalkableInFight(MapId, cell) && !_fighters.Any(f => f.Alive && f.Cell == cell);

    // ----- spells ---------------------------------------------------------------------------------------------

    private async Task CastAsync(int spellId, int cell)
    {
        var spell = Dofus2Spells.Level(spellId, _player.Progress.SpellLevel(spellId));
        bool known = spellId == Dofus2Spells.Punch || Dofus2Spells.Known(_player.Character.Breed, Me.Level).Contains(spellId);
        int distance = Dofus2Maps.Distance(Me.Cell, cell);
        if (spell is null || !known || spell.ApCost > Me.Ap || distance < spell.MinRange || distance > spell.Range)
        {
            if (spell is not null) await _player.Connection.SendAsync(new GameActionFightNoSpellCastMessage { SpellLevelId = (uint)spell.Id });
            return;
        }
        await CastAsync(Me, spell, cell);
        // The results wait until the client has played this cast (its acknowledgement), or a few seconds at most.
        if (Decided) EndLater(TimeSpan.FromSeconds(4));
    }

    private bool Decided => !Me.Alive || _fighters.Where(f => f.Team == 1).All(f => !f.Alive);

    private void EndLater(TimeSpan atMost)
    {
        _phase = Phase.Ending;
        _ = Task.Delay(atMost).ContinueWith(async _ =>
        {
            await _lock.WaitAsync();
            try { await EndedAsync(); }
            finally { _lock.Release(); }
        });
    }

    private async Task CastAsync(Dofus2Fighter caster, Dofus2SpellLevel spell, int cell)
    {
        var target = _fighters.FirstOrDefault(f => f.Alive && f.Cell == cell);
        caster.Ap -= spell.ApCost;
        caster.Direction = Dofus2Maps.Direction(caster.Cell, cell);
        var messages = new List<NetworkMessage>
        {
            new SequenceStartMessage { SequenceType = 1, AuthorId = caster.Id },
            new GameActionFightSpellCastMessage
            {
                ActionId = 300, SourceId = caster.Id, TargetId = target?.Id ?? 0, DestinationCellId = cell,
                Critical = 1, SilentCast = false, SpellId = (uint)spell.SpellId, SpellLevel = (uint)spell.Level,
            },
            new GameActionFightPointsVariationMessage { ActionId = 102, SourceId = caster.Id, TargetId = caster.Id, Delta = -spell.ApCost },
        };
        if (target is not null)
        {
            foreach (var damage in spell.Damages)
            {
                int roll = Random.Shared.Next(damage.Min, damage.Max + 1);
                // A character's characteristic raises its blows: strength for earth and neutral, intelligence
                // fire, chance water, agility air (base damage * (100 + characteristic) / 100).
                if (caster.Player is { } attacker)
                {
                    int stat = attacker.Total(damage.EffectId switch { 96 => "chance", 98 => "agility", 99 => "intelligence", _ => "strength" });
                    roll = roll * (100 + Math.Max(0, stat + attacker.Gear.GetValueOrDefault("power"))) / 100
                           + attacker.Gear.GetValueOrDefault("damage");
                }
                int resist = damage.EffectId switch
                {
                    96 => target.Resist.Water, 97 => target.Resist.Earth, 98 => target.Resist.Air, 99 => target.Resist.Fire,
                    _ => target.Resist.Neutral,
                };
                int loss = Math.Clamp(roll * (100 - Math.Clamp(resist, -100, 100)) / 100, 0, target.Life);
                if (loss <= 0) continue;
                target.Life -= loss;
                messages.Add(new GameActionFightLifePointsLostMessage
                {
                    ActionId = 100, SourceId = caster.Id, TargetId = target.Id, Loss = (uint)loss, PermanentDamages = 0,
                });
                if (!target.Alive)
                {
                    messages.Add(new GameActionFightDeathMessage { ActionId = 103, SourceId = caster.Id, TargetId = target.Id });
                    break;
                }
            }
        }
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = caster.Id, SequenceType = 1 });
        await _player.Connection.SendAsync([.. messages]);
    }

    private int NextAction() => _action = (_action + 1) % 128;

    // ----- the monsters ---------------------------------------------------------------------------------------

    /// <summary>A plain monster: it walks toward the player and punches while it has the AP.</summary>
    private async Task MonsterTurnAsync(Dofus2Fighter monster)
    {
        if (!Me.Alive) return;
        if (Dofus2Maps.Distance(monster.Cell, Me.Cell) > 1 && monster.Mp > 0)
        {
            var path = PathNextTo(monster.Cell, Me.Cell, monster.Mp);
            if (path.Count > 1)
            {
                var keys = new List<uint>();
                for (int i = 0; i < path.Count; i++)
                {
                    int dir = i + 1 < path.Count ? Dofus2Maps.Direction(path[i], path[i + 1]) : Dofus2Maps.Direction(path[i - 1], path[i]);
                    keys.Add((uint)(dir << 12 | path[i]));
                }
                await SendMoveAsync(monster, keys, path[^1], path.Count - 1);
            }
        }
        var punch = Dofus2Spells.Level(Dofus2Spells.Punch, Math.Clamp(monster.Grade, 1, 5));
        while (punch is not null && Me.Alive && monster.Ap >= punch.ApCost && Dofus2Maps.Distance(monster.Cell, Me.Cell) == 1)
            await CastAsync(monster, punch, Me.Cell);
    }

    /// <summary>The shortest walk (no diagonals, around fighters and holes) toward a cell next to the target.</summary>
    private List<int> PathNextTo(int from, int target, int maxSteps)
    {
        var previous = new Dictionary<int, int> { [from] = -1 };
        var queue = new Queue<int>();
        queue.Enqueue(from);
        int best = from, bestDistance = Dofus2Maps.Distance(from, target);
        while (queue.Count > 0)
        {
            int cell = queue.Dequeue();
            int steps = 0;
            for (int c = cell; previous[c] >= 0; c = previous[c]) steps++;
            int distance = Dofus2Maps.Distance(cell, target);
            if (distance < bestDistance) (best, bestDistance) = (cell, distance);
            if (distance == 1 || steps >= maxSteps) continue;
            var (x, y) = Dofus2Maps.Point(cell);
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int next = Dofus2Maps.CellAt(x + dx, y + dy);
                if (next < 0 || previous.ContainsKey(next) || !Free(next)) continue;
                previous[next] = cell;
                queue.Enqueue(next);
            }
        }
        var path = new List<int>();
        for (int c = best; c >= 0; c = previous[c]) path.Add(c);
        path.Reverse();
        return path;
    }

    // ----- the end --------------------------------------------------------------------------------------------

    private async Task<bool> EndedAsync()
    {
        if (_phase == Phase.Ended) return true;
        if (!Decided) return false;
        bool won = _fighters.Where(f => f.Team == 1).All(f => !f.Alive);
        bool lost = !Me.Alive;
        _phase = Phase.Ended;
        _player.Life = lost ? 1 : Me.Life;
        _player.Fight = null;

        // A win gives the monsters' experience (their grade's, from the client's data), raised by wisdom.
        long experience = won
            ? _fighters.Where(f => f.Team == 1).Sum(f => Dofus2Monsters.GradeOf(f.Kind!, f.Grade).Experience)
              * (100 + Math.Max(0, _player.Total("wisdom"))) / 100
            : 0;
        int levels = Dofus2World.AddExperience(_player, experience);
        var loot = won
            ? Dofus2Inventory.Roll(_player, _fighters.Where(f => f.Team == 1 && f.Kind is not null).Select(f => (f.Kind!.Id, f.Grade)))
            : [];
        int level = _player.Level;
        var me = new FightResultPlayerListEntry
        {
            Outcome = (uint)(won ? 2 : 0), Id = Me.Id, Alive = Me.Alive,
            // The loot as the results window lists it: item, quantity, item, quantity...
            Rewards = new FightLoot { Objects = loot.SelectMany(l => new[] { (uint)l.Key, (uint)l.Value }).ToList() },
            Level = (uint)Math.Clamp(level, 1, 200),
        };
        me.Additional.Add(new FightResultExperienceData
        {
            Experience = _player.Progress.Experience, ShowExperience = true,
            ExperienceLevelFloor = Dofus2Experience.Floor(level), ShowExperienceLevelFloor = true,
            ExperienceNextLevelFloor = Dofus2Experience.NextFloor(level), ShowExperienceNextLevelFloor = true,
            ExperienceFightDelta = (int)Math.Min(experience, int.MaxValue), ShowExperienceFightDelta = true,
        });
        var results = new List<FightResultListEntry> { me };
        results.AddRange(_fighters.Where(f => f.Team == 1).Select(f => (FightResultListEntry)new FightResultFighterListEntry
        {
            Outcome = (uint)(won ? 0 : 2), Rewards = new FightLoot(), Id = f.Id, Alive = f.Alive,
        }));
        Dofus2Log.Info(Tag, $"{_player.Character.Name} {(won ? "wins" : "loses")} on {MapId} after {_round} rounds, +{experience} xp"
                            + (loot.Count > 0 ? ", loot " + string.Join(' ', loot.Select(l => $"{l.Key}x{l.Value}")) : ""));
        await _player.Connection.SendAsync(
            new GameFightEndMessage
            {
                Duration = (uint)(DateTime.UtcNow - _started).TotalMilliseconds, AgeBonus = 0, LootShareLimitMalus = 0,
                Results = results,
            },
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            new CurrentMapMessage { MapId = (uint)MapId, MapKey = Dofus2World.MapKey },
            // The client spent AP and MP on its own side during the fight: the sheet comes back full.
            Dofus2World.StatsOf(_player, _player.Life, _player.ActionPoints, _player.MovementPoints));
        foreach (var (gid, quantity) in loot) await Dofus2Inventory.GiveAsync(_player, gid, quantity);
        if (levels > 0)
        {
            await _player.Connection.SendAsync(new CharacterLevelUpMessage { NewLevel = (uint)level });
            // Spells that open at the new level join the book and the bar.
            await Dofus2World.SendSpellsAsync(_player);
        }
        return true;
    }

    // ----- placement cells ------------------------------------------------------------------------------------

    /// <summary>Eight cells for each side: the player's around where it stood, the monsters' three to six cells off.</summary>
    private static (List<int> Challengers, List<int> Defenders) PlacementCells(long mapId, int around)
    {
        var walkable = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkableInFight(mapId, c)).ToList();
        var challengers = walkable.OrderBy(c => Dofus2Maps.Distance(c, around)).ThenBy(c => c).Take(8).ToList();
        var defenders = walkable.Where(c => !challengers.Contains(c))
            .Select(c => (Cell: c, Distance: Dofus2Maps.Distance(c, around)))
            .Where(c => c.Distance is >= 5 and <= 9)
            .OrderBy(c => c.Distance).ThenBy(c => c.Cell).Select(c => c.Cell).Take(8).ToList();
        if (defenders.Count == 0)
            defenders = walkable.Where(c => !challengers.Contains(c)).OrderByDescending(c => Dofus2Maps.Distance(c, around)).Take(8).ToList();
        return (challengers, defenders);
    }
}
