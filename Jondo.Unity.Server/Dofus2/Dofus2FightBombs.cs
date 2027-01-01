using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A Rogue's bomb as the client's SpellBombs.d2o has it: the spells it plays, by what makes it go off.</summary>
internal sealed record Dofus2BombKind(int Monster, int Explosion, int Instant, int Wall);

internal sealed partial class Dofus2Fighter
{
    /// <summary>What it explodes with; null for whatever is no bomb.</summary>
    public Dofus2BombKind? Bomb { get; init; }

    /// <summary>The turns of its Rogue it has seen start: each brings the next step of its combo and of its size.</summary>
    public int BombAge { get; set; }

    /// <summary>The turn of its Rogue it goes off at the end of (3, 2, 1...), the spell that lit it and what that adds to its combo.</summary>
    public int? Fuse { get; set; }
    public int FuseSpell { get; set; }
    public int FuseCombo { get; set; }

    /// <summary>The turn of its Rogue it was baited on (Cebo).</summary>
    public int? Bait { get; set; }
}

/// <summary>
/// The Rogue's bombs. The rows and spells are the client's; what its data leaves out (that the combo grows each turn and
/// counts as power, how far apart two bombs join, who a wall takes) comes from the class guides of those years.
/// </summary>
internal sealed partial class Dofus2Fight
{
    private const int PutsBomb = 1008, Explodes = 1009, BombCombo = 1027;

    /// <summary>Encendimiento: what a bomb gains each turn, its combo (1027) and its size (1060), a step after another and for good.</summary>
    internal const int Ignition = 2928;

    /// <summary>Under Pólvora nothing moves a bomb or sets it off, except dying.</summary>
    private const int Powder = 97;

    /// <summary>Kabúm: neither explosions nor walls hurt, and an explosion gives its bonus instead.</summary>
    private const int BlastProof = 92;

    /// <summary>Damage taken off every blow (265), and the push that Remisión answers a blow from the next cell with.</summary>
    private const int Lessens = 265, Remission = 2552;

    private const int MostBombs = 3, BlastReach = 2, WallFrom = 2, WallTo = 7;

    /// <summary>A bomb's spell being played: what its combo adds to the power, where from, and which bomb it is.</summary>
    private sealed record Blast(int Power, int Center, Dofus2Fighter? Bomb, bool Fades);

    private Blast? _blast;

    /// <summary>The bombs set off and not gone off yet.</summary>
    private readonly List<Dofus2Fighter> _lit = [];

    private IEnumerable<Dofus2Fighter> BombsOf(Dofus2Fighter rogue) => SummonsOf(rogue).Where(s => s.Bomb is not null);

    internal IEnumerable<Dofus2Fighter> Bombs => _fighters.Where(f => f.Alive && f.Bomb is not null);

    private static bool Fixed(Dofus2Fighter fighter) => Holds(fighter, Rooted) || Holds(fighter, Powder);

    /// <summary>
    /// Neither the client's data nor the guides say how much life a bomb has: the monsters come with none. This is
    /// ours, in the range of the other summons that stand still.
    /// </summary>
    internal static int BombLife(int grade, int level) => 10 * grade + level;

    /// <summary>A bomb on a free cell; on somebody, it goes off there and then with its weaker spell.</summary>
    private void PutBomb(Dofus2Fighter caster, Dofus2EffectRow row, int cell, List<NetworkMessage> messages)
    {
        if (Dofus2Monsters.Bomb(row.DiceNum) is not { } bomb) return;
        if (At(cell) is null)
        {
            if (BombsOf(caster).Count() < MostBombs) SummonAt(caster, row, cell, messages);
            return;
        }
        if (Dofus2Spells.Level(bomb.Instant, row.DiceSide) is { } spell)
            Play(new Blast(0, cell, null, true), caster, spell, cell, messages);
    }

    private void Play(Blast blast, Dofus2Fighter rogue, Dofus2SpellLevel spell, int cell, List<NetworkMessage> messages)
    {
        var before = _blast;
        _blast = blast;
        try { Apply(rogue, spell, cell, false, messages); }
        finally { _blast = before; }
    }

    /// <summary>A Rogue's turn starts: its bombs grow. What the clients are told of it, in a sequence of its own.</summary>
    internal List<NetworkMessage> GrowBombs(Dofus2Fighter rogue)
    {
        var steps = (Dofus2Spells.Level(Ignition, 1)?.Effects.Select(Dofus2Effects.Row) ?? []).ToLookup(r => r.EffectId);
        var messages = new List<NetworkMessage>();
        foreach (var bomb in BombsOf(rogue))
        {
            foreach (int effect in new[] { BombCombo, Grows })
                foreach (var step in steps[effect].Skip(bomb.BombAge).Take(1))
                    Set(rogue, bomb, Ignition, step, null, 0, effect, 0, messages);
            bomb.BombAge++;
        }
        return messages.Count == 0 ? [] :
        [
            new SequenceStartMessage { SequenceType = SpellSequence, AuthorId = rogue.Id }, .. messages,
            new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = rogue.Id, SequenceType = SpellSequence },
        ];
    }

    /// <summary>
    /// The rows to play. A bomb's spells carry each of theirs twice with nothing in the data to tell the two apart:
    /// one of each is played.
    /// </summary>
    private List<Dofus2EffectRow> Rows(IEnumerable<Dofus2EffectRow> rows) => _blast is null ? [.. rows] : [.. rows.Distinct()];

    /// <summary>
    /// Whether a row is for this fighter where the client's data does not say so: pushes and pulls that come three
    /// to a ring (the first for bombs, the next for anyone else) and what an explosion does.
    /// </summary>
    private bool Meant(IReadOnlyList<Dofus2EffectRow> rows, int index, Dofus2Fighter caster, Dofus2Fighter target)
    {
        var row = rows[index];
        if (_blast is null)
        {
            // The kick's bonus is for allies: its text says so, its row does not.
            if (row.EffectId == 112 && rows.Any(r => r.EffectId == 1103)) return target.Team == caster.Team;
            // So are the damage and the power that come with a bomb's combo (Último Aliento; 3, 2, 1...), and the shelter of Kabúm.
            if (row.EffectId is 112 or 138 && rows.Any(r => r.EffectId == BombCombo) || row.EffectId == 950 && row.Value == BlastProof)
                return target.Team == caster.Team;
            // So are the range of whoever is carried and the state of whoever will go back.
            if (row.EffectId == 117 && rows.Any(r => r.EffectId == Carries)) return target.Team == caster.Team;
            if (row.EffectId == 950 && rows.Any(r => r.EffectId == 1099)) return target.Team == caster.Team;
            // What grows with a combo is the bomb, and only on a bomb does Remisión take from the blows that come from afar.
            if (row.EffectId == Grows) return target.Bomb is not null && target.Summoner == caster;
            if (row.EffectId == Lessens && rows.Any(r => r.EffectId == OnBlow && r.DiceNum == Remission)) return target.Bomb is not null;
            // Cofre Animado kills over the whole map, for no one in particular, and then summons: only its caster's last chest goes.
            if (row.EffectId == 141 && row.Mask == 0 && rows.Any(r => r.EffectId == Summon))
                return target.Summoner == caster && target.Kind?.Id == rows.First(r => r.EffectId == Summon).DiceNum;
            if (row.EffectId is not (6 or 1103)) return true;
            bool Same(Dofus2EffectRow r) => (r.EffectId, r.Shape, r.Size, r.MinSize) == (row.EffectId, row.Shape, row.Size, row.MinSize);
            if (rows.Count(Same) != 3) return true;
            return rows.Take(index).Count(Same) == (target.Bomb is not null ? 0 : 1);
        }
        if (row.EffectId == 141) return target == _blast.Bomb;
        // The bombs of one Rogue set each other off; they do not hurt each other.
        if (target.Bomb is not null && target.Summoner == caster) return false;
        bool proof = Holds(target, BlastProof);
        if (row.EffectId is 111 or 128 or 138) return proof;
        if (proof) return false;
        // Cebo: nothing on the turn it is cast, then one turn off, two, three.
        if (row.EffectId == 1075) return _blast.Bomb?.Bait is { } since && row.DiceNum == Math.Min(3, caster.Turns - since);
        return true;
    }

    /// <summary>A blast loses a tenth for each cell past the first.</summary>
    private int Faded(int damage, Dofus2Fighter target) => _blast is not { Fades: true } blast ? damage
        : damage * (100 - 10 * Math.Max(0, Dofus2Maps.Distance(blast.Center, target.Cell) - 1)) / 100;

    /// <summary>What a spell does to a bomb: sets it off, now or later, or makes it stronger. False when it is no bomb of the caster's.</summary>
    private bool OnBomb(Dofus2Fighter caster, Dofus2Fighter bomb, Dofus2SpellLevel spell, Dofus2EffectRow row, List<NetworkMessage> messages)
    {
        if (bomb.Bomb is null || bomb.Summoner != caster) return false;
        var rows = spell.Effects.Select(Dofus2Effects.Row).ToList();
        bool fuse = rows.Any(r => r.EffectId == Explodes && r.Duration != 0) && !rows.Any(r => r.EffectId == 950 && r.Value == Powder);
        switch (row.EffectId)
        {
            case Explodes when row.Duration == 0:
                if (!Holds(bomb, Powder) && !_lit.Contains(bomb)) _lit.Add(bomb);
                return true;
            case Explodes when fuse:
                // One that is lit already goes off when it was going to.
                (bomb.Fuse, bomb.FuseSpell) = (bomb.Fuse ?? caster.Turns + 1, spell.SpellId);
                break;
            case BombCombo when fuse:
                bomb.FuseCombo += row.DiceNum;
                break;
            case 950 when row.Value is >= 121 and <= 123:
                bomb.Bait ??= caster.Turns;
                return true;
        }
        Add(caster, bomb, spell, row, messages);
        return true;
    }

    /// <summary>What a fighter's shelters take off a blow; a bomb's, only when the blow comes from farther than the next cell.</summary>
    private static int LessOf(Dofus2Fighter attacker, Dofus2Fighter target) =>
        target.Bomb is not null && Dofus2Maps.Distance(attacker.Cell, target.Cell) <= 1 ? 0 : target.Bonus("reduction");

    // What 3, 2, 1... adds is kept on the bomb: the effect itself is over before the bomb goes off.
    internal static int ComboOf(Dofus2Fighter bomb) => bomb.FuseCombo
        + bomb.Buffs.Where(b => b.EffectId == BombCombo && (bomb.Fuse is null || b.SpellId != bomb.FuseSpell)).Sum(b => b.Row.DiceNum);

    /// <summary>The bombs one takes with it: its Rogue's others within its blast or joined to it by a wall, and theirs.</summary>
    private List<Dofus2Fighter> Chain(Dofus2Fighter first)
    {
        var rogue = first.Summoner!;
        var others = BombsOf(rogue).Where(b => b != first && !Holds(b, Powder)).ToList();
        var chain = new List<Dofus2Fighter> { first };
        for (int i = 0; i < chain.Count; i++)
            foreach (var bomb in others.Where(b => !chain.Contains(b)
                         && (Dofus2Maps.Distance(chain[i].Cell, b.Cell) <= BlastReach || Between(chain[i], b) is not null)).ToList())
                chain.Add(bomb);
        return chain;
    }

    /// <summary>The bombs set off go off, each in a sequence of its own, all with the combo of the whole chain.</summary>
    private async Task BlowAsync()
    {
        while (_lit.Count > 0 && !Decided)
        {
            var first = _lit[0];
            _lit.RemoveAt(0);
            // One whose life ran out under Pólvora is still to fall; any other that is dead has fallen already.
            if (!first.Alive && !Holds(first, Powder)) continue;
            var chain = Chain(first);
            int combo = chain.Sum(ComboOf);
            foreach (var bomb in chain)
            {
                bool falling = bomb == first && !first.Alive;
                if (Decided || !bomb.Alive && !falling) continue;
                _lit.Remove(bomb);
                var rogue = bomb.Summoner!;
                var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = 1, AuthorId = bomb.Id } };
                if (Dofus2Spells.Level(bomb.Bomb!.Explosion, bomb.Grade) is { } spell)
                {
                    messages.Add(new GameActionFightSpellCastMessage
                    {
                        ActionId = 300, SourceId = bomb.Id, TargetId = bomb.Id, DestinationCellId = bomb.Cell, Critical = 1,
                        SilentCast = false, SpellId = (uint)spell.SpellId, SpellLevel = (uint)spell.Level,
                    });
                    Play(new Blast(combo, bomb.Cell, bomb, true), rogue, spell, bomb.Cell, messages);
                }
                if (bomb.Alive || falling)
                {
                    bomb.Life = 0;
                    messages.Add(new GameActionFightKillMessage { ActionId = 141, SourceId = rogue.Id, TargetId = bomb.Id });
                    Died(rogue, bomb, messages);
                }
                messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = bomb.Id, SequenceType = 1 });
                await SendAsync([.. messages]);
            }
        }
    }

    /// <summary>3, 2, 1...: at the end of its Rogue's next turn.</summary>
    internal async Task FusesAsync(Dofus2Fighter rogue)
    {
        foreach (var bomb in BombsOf(rogue).Where(b => b.Fuse <= rogue.Turns).ToList())
            if (!Holds(bomb, Powder)) _lit.Add(bomb);
        if (_lit.Count > 0) await SpringAsync();
    }

    // ----- walls ----------------------------------------------------------------------------------------------

    /// <summary>The cells of the wall between two bombs; null when they are not of a kind, in line or at the right distance.</summary>
    private static List<int>? Between(Dofus2Fighter a, Dofus2Fighter b)
    {
        if (a.Bomb is null || a.Bomb != b.Bomb || a.Summoner != b.Summoner || a.CarriedBy is not null || b.CarriedBy is not null) return null;
        var (x, y) = Dofus2Maps.Point(a.Cell);
        var (toX, toY) = Dofus2Maps.Point(b.Cell);
        if (x != toX && y != toY) return null;
        int distance = Math.Abs(toX - x) + Math.Abs(toY - y);
        if (distance is < WallFrom or > WallTo) return null;
        return [.. Enumerable.Range(1, distance - 1).Select(i => Dofus2Maps.CellAt(x + Math.Sign(toX - x) * i, y + Math.Sign(toY - y) * i))];
    }

    /// <summary>The walls there should be. Of three bombs in a row, each joins the next one only.</summary>
    private List<(Dofus2Fighter A, Dofus2Fighter B, List<int> Cells)> Walls()
    {
        var walls = new List<(Dofus2Fighter, Dofus2Fighter, List<int>)>();
        var bombs = _fighters.Where(f => f.Alive && f.Bomb is not null && f.Summoner is not null).ToList();
        for (int i = 0; i < bombs.Count; i++)
            for (int j = i + 1; j < bombs.Count; j++)
                if (Between(bombs[i], bombs[j]) is { } cells
                    && Dofus2Spells.Level(bombs[i].Bomb!.Wall, Math.Min(bombs[i].Grade, bombs[j].Grade)) is not null
                    && !bombs.Any(b => cells.Contains(b.Cell) && b.Bomb == bombs[i].Bomb && b.Summoner == bombs[i].Summoner))
                    walls.Add((bombs[i], bombs[j], [.. cells.Where(Walkable.Contains)]));
        return walls;
    }

    private static bool Stands(Dofus2Mark wall, List<(Dofus2Fighter A, Dofus2Fighter B, List<int> Cells)> walls) =>
        walls.Any(w => wall.Ends == (w.A, w.B) && wall.Cells.SetEquals(w.Cells));

    private bool WallsStale()
    {
        var walls = Walls();
        var marks = _marks.Where(m => m.IsWall).ToList();
        return marks.Count != walls.Count || marks.Any(m => !Stands(m, walls));
    }

    /// <summary>Everyone but the bombs that make it and whoever is under Kabúm.</summary>
    private static bool Catches(Dofus2Mark wall, Dofus2Fighter fighter) =>
        !(fighter.Bomb is not null && fighter.Summoner == wall.Author) && !Holds(fighter, BlastProof);

    /// <summary>The walls follow the bombs, and take whoever they appear on and whoever has come onto them.</summary>
    private async Task WallsAsync(IReadOnlyList<Dofus2Fighter> moved)
    {
        var walls = Walls();
        foreach (var gone in _marks.Where(m => m.IsWall && !Stands(m, walls)).GroupBy(m => m.Author).ToList())
            await SendAsync([.. Lift([.. gone], gone.Key)]);
        var risen = new List<Dofus2Mark>();
        foreach (var (a, b, cells) in walls)
        {
            if (_marks.Any(m => m.IsWall && m.Ends == (a, b))) continue;
            if (Dofus2Spells.Level(a.Bomb!.Wall, Math.Min(a.Grade, b.Grade)) is not { } spell) continue;
            var wall = new Dofus2Mark
            {
                Id = ++_markId, Author = a.Summoner!, SpellId = spell.SpellId, Row = new Dofus2EffectRow { EffectId = LayGlyph }, Spell = spell,
                Cell = a.Cell, Cells = [.. cells], Ends = (a, b),
            };
            // Each of its cells has a number.
            _markId += Math.Max(0, cells.Count - 1);
            _marks.Add(wall);
            risen.Add(wall);
            // A client only takes a mark while a cast is open: the first message, about a mark it does not know, opens it.
            await SendAsync(
            [
                new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = wall.Author.Id }, Trigger(wall, a), .. Shown(wall),
                new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = wall.Author.Id, SequenceType = (int)MarkSequence },
            ]);
        }
        foreach (var fighter in _fighters.Where(f => f.Alive).ToList())
            foreach (var wall in _marks.Where(m => m.IsWall && m.Cells.Contains(fighter.Cell)).ToList())
                if (!Decided && fighter.Alive && (risen.Contains(wall) || moved.Contains(fighter)) && Catches(wall, fighter))
                    await WallHitsAsync(wall, fighter);
    }

    /// <summary>A wall hits with the combo of the two bombs that hold it.</summary>
    private async Task WallHitsAsync(Dofus2Mark wall, Dofus2Fighter fighter)
    {
        var (a, b) = wall.Ends!.Value;
        var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = fighter.Id }, Trigger(wall, fighter) };
        Play(new Blast(ComboOf(a) + ComboOf(b), fighter.Cell, null, false), wall.Author, wall.Spell, fighter.Cell, messages);
        messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = (int)MarkSequence });
        await SendAsync([.. messages]);
    }
}
