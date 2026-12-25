using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

internal sealed partial class Dofus2Fighter
{
    /// <summary>Who summoned it; null for the fighters the fight started with.</summary>
    public Dofus2Fighter? Summoner { get; init; }

    /// <summary>A double: its summoner's own looks and stats, and it can walk but not attack.</summary>
    public bool Double { get; init; }

    /// <summary>A Rogue's mirror image: it stands there until something hurts it or its Rogue, or its Rogue plays again.</summary>
    public bool Image { get; init; }

    /// <summary>A summon that never plays (a tree): it stands there, out of the turn order.</summary>
    public bool Still { get; init; }

    /// <summary>It takes one of its summoner's summon slots.</summary>
    public bool TakesSlot { get; init; }

    /// <summary>Whose name and class it shows: a double's are its summoner's.</summary>
    private Dofus2Fighter Original => Double && Summoner is not null ? Summoner.Original : this;
}

/// <summary>What the 2.x spells bring into a fight: summons, doubles and what stands without playing.</summary>
internal sealed partial class Dofus2Fight
{
    /// <summary>Effects that put a new fighter on a cell: a double, a summon, a still one, one in a fighter's place.</summary>
    private const int SummonDouble = 180, Summon = 181, SummonStill = 185, SummonInstead = 405;

    /// <summary>A character's images and a monster's: the same trick under two numbers.</summary>
    private const int MirrorImages = 1097, MonsterImages = 1024;

    /// <summary>Someone came in during the cast: the turn order goes out again after it.</summary>
    private bool _newcomers;

    /// <summary>The fighters the fight is between: a team without them has lost, whatever it had summoned.</summary>
    private IEnumerable<Dofus2Fighter> Main => _fighters.Where(f => f.Summoner is null);

    internal static bool Summons(int effect) => effect is SummonDouble or Summon or SummonStill or SummonInstead;

    internal IEnumerable<Dofus2Fighter> SummonsOf(Dofus2Fighter fighter) => _fighters.Where(f => f.Alive && f.Summoner == fighter);

    /// <summary>One summon at a time, and one more for each the character's items and spells give it.</summary>
    private bool HasSlotFor(Dofus2Fighter fighter, Dofus2SpellLevel spell) =>
        (BombsOf(fighter).Count() < MostBombs || !spell.Effects.Any(e => Dofus2Effects.Row(e).EffectId == PutsBomb))
        && (!spell.Effects.Select(Dofus2Effects.Row).Any(r => r.EffectId is Summon or SummonInstead
            && Dofus2Monsters.Kind(r.DiceNum) is { TakesSlot: true })
        || SummonsOf(fighter).Count(s => s.TakesSlot) < 1 + Math.Max(0, Stat(fighter, "summons")));

    private void SummonAt(Dofus2Fighter caster, Dofus2EffectRow row, int cell, List<NetworkMessage> messages)
    {
        if (row.EffectId == SummonInstead)
        {
            if (At(cell) is not { } replaced || !Dofus2Effects.Takes(row, caster, replaced)) return;
            replaced.Life = 0;
            messages.Add(new GameActionFightKillMessage { ActionId = 141, SourceId = caster.Id, TargetId = replaced.Id });
            Died(caster, replaced, messages);
            if (!caster.Alive || Decided) return;
        }
        if (!Free(cell)) return;
        int id = Math.Min(0, _fighters.Min(f => f.Id)) - 1;
        Dofus2Fighter summon;
        if (row.EffectId is SummonDouble or MirrorImages or MonsterImages)
        {
            summon = new Dofus2Fighter
            {
                Id = id, Team = caster.Team, Level = caster.Level, Look = caster.CurrentLook, Cell = cell, Direction = caster.Direction,
                Life = caster.Life, MaxLife = caster.MaxLife, MaxAp = caster.MaxAp, MaxMp = caster.MaxMp, Resist = caster.Resist,
                Initiative = caster.Initiative, Summoner = caster, Double = true,
                Kind = caster.Kind, Grade = caster.Grade, Image = row.EffectId != SummonDouble, Still = row.EffectId != SummonDouble,
            };
        }
        else
        {
            if (Dofus2Monsters.Kind(row.DiceNum) is not { } kind) return;
            var g = Dofus2Monsters.GradeOf(kind, row.DiceSide);
            // A character's summons are the tougher the higher its level: so many percent more life as it has levels.
            int life = caster.Kind is null ? g.Life + g.Life * caster.Level / 100 : g.Life;
            var bomb = row.EffectId == PutsBomb ? Dofus2Monsters.Bomb(kind.Id) : null;
            if (bomb is not null) life = BombLife(g.Grade, caster.Level);
            summon = new Dofus2Fighter
            {
                Id = id, Team = caster.Team, Bomb = bomb, Kind = kind, Grade = g.Grade, Level = g.Level, Look = kind.Look,
                Cell = cell, Direction = caster.Direction, Life = life, MaxLife = life,
                // The data writes -1 for what cannot move.
                MaxAp = Math.Max(0, g.ActionPoints), MaxMp = Math.Max(0, g.MovementPoints),
                Resist = (g.Neutral, g.Earth, g.Water, g.Air, g.Fire), Initiative = g.Level, Summoner = caster,
                Still = row.EffectId == SummonStill || !kind.CanPlay,
                TakesSlot = row.EffectId != SummonStill && kind.TakesSlot,
            };
        }
        summon.Ap = summon.MaxAp;
        summon.Mp = summon.MaxMp;
        // It plays after its summoner and what that one had already summoned.
        int place = _fighters.IndexOf(caster) + 1;
        while (place < _fighters.Count && _fighters[place].Summoner == caster) place++;
        _fighters.Insert(place, summon);
        if (place <= _turn) _turn++;
        _newcomers = true;
        messages.Add(new GameActionFightSummonMessage { ActionId = (uint)row.EffectId, SourceId = caster.Id, Summon = summon.Informations() });
        Begin(summon, messages);
    }

    private const int RaisesLast = 780, RaisesLastToo = 1034;

    /// <summary>Who died in this fight, summons aside, the last one at the end.</summary>
    private readonly List<Dofus2Fighter> _fallen = [];

    private Dofus2Fighter? LastFallen(int team) => _fallen.LastOrDefault(f => f.Team == team && !f.Alive && !f.Gone);

    /// <summary>The last ally that died comes back on the cell with so much of its life, in its old place in the turns.</summary>
    private void Raise(Dofus2Fighter caster, Dofus2EffectRow row, int cell, List<NetworkMessage> messages)
    {
        if (!Free(cell) || LastFallen(caster.Team) is not { } ally) return;
        _fallen.Remove(ally);
        ally.Cell = cell;
        (ally.Eroded, ally.Shield, ally.Forgiven) = (0, 0, 0);
        ally.Life = Math.Max(1, ally.MaxLife * Math.Min(100, row.Roll()) / 100);
        ally.Ap = ally.MaxAp;
        ally.Mp = ally.MaxMp;
        _newcomers = true;
        messages.Add(new GameActionFightSummonMessage { ActionId = (uint)row.EffectId, SourceId = caster.Id, Summon = ally.Informations() });
    }

    /// <summary>
    /// The Rogue goes to the cell it aimed at, and its images appear as far from where it stood in the other three
    /// directions, on the cells somebody could stand on.
    /// </summary>
    private void Mirror(Dofus2Fighter caster, Dofus2EffectRow row, int from, int cell, List<NetworkMessage> messages)
    {
        if (!Free(cell)) return;
        Teleport(caster, caster, cell, messages);
        foreach (int image in ImageCells(row, from, cell)) SummonAt(caster, row, image, messages);
    }

    private static IEnumerable<int> ImageCells(Dofus2EffectRow row, int from, int cell)
    {
        var (x, y) = Dofus2Maps.Point(from);
        var (toX, toY) = Dofus2Maps.Point(cell);
        var (dx, dy) = (toX - x, toY - y);
        return new[] { (-dy, dx), (-dx, -dy), (dy, -dx) }.Take(row.DiceNum)
            .Select(i => Dofus2Maps.CellAt(x + i.Item1, y + i.Item2));
    }

    private void Vanish(Dofus2Fighter rogue, IEnumerable<Dofus2Fighter> images, List<NetworkMessage> messages)
    {
        foreach (var image in images.ToList())
        {
            image.Life = 0;
            messages.Add(new GameActionFightVanishMessage { ActionId = (uint)(rogue.Kind is null ? MirrorImages : MonsterImages), SourceId = rogue.Id, TargetId = image.Id });
            Forget(image);
        }
    }

    internal IEnumerable<Dofus2Fighter> Images => _fighters.Where(f => f.Alive && f.Image);

    private IEnumerable<Dofus2Fighter> ImagesOf(Dofus2Fighter rogue) => SummonsOf(rogue).Where(s => s.Image);

    /// <summary>The turn order, without what never plays.</summary>
    private GameFightTurnListMessage TurnList()
    {
        var order = _fighters.Where(f => !f.Still).ToList();
        return new GameFightTurnListMessage
        {
            Ids = [.. order.Where(f => f.Alive).Select(f => f.Id)], DeadsIds = [.. order.Where(f => !f.Alive).Select(f => f.Id)],
        };
    }

    /// <summary>What a fighter summoned falls with it.</summary>
    private void SummonsFall(Dofus2Fighter dead, List<NetworkMessage> messages)
    {
        foreach (var summon in SummonsOf(dead).ToList())
        {
            summon.Life = 0;
            Died(dead, summon, messages);
        }
        // Its bombs that were still to go off under Pólvora are never going to.
        foreach (var bomb in _lit.Where(b => !b.Alive && b.Summoner == dead).ToList())
        {
            _lit.Remove(bomb);
            Died(dead, bomb, messages);
        }
    }
}
