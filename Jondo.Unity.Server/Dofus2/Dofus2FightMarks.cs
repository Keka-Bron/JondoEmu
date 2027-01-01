using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A trap or a glyph on the ground of a fight.</summary>
internal sealed class Dofus2Mark
{
    public required int Id { get; init; }
    public required Dofus2Fighter Author { get; init; }
    public required int SpellId { get; init; }

    /// <summary>The row that laid it: its effect tells a trap from a glyph and when a glyph acts, its mask on whom.</summary>
    public required Dofus2EffectRow Row { get; init; }

    /// <summary>What it casts on whoever sets it off.</summary>
    public required Dofus2SpellLevel Spell { get; init; }

    public required int Cell { get; init; }
    public required HashSet<int> Cells { get; init; }

    /// <summary>The turns of its author it still lasts; negative for as long as the fight.</summary>
    public int Left { get; set; }

    public bool IsTrap => Row.EffectId == Dofus2Fight.LayTrap;

    /// <summary>The two bombs that hold a Rogue's wall up; null for any other mark.</summary>
    public (Dofus2Fighter A, Dofus2Fighter B)? Ends { get; init; }

    public bool IsWall => Ends is not null;

    /// <summary>
    /// What the clients know it as. A wall is a mark for each of its cells, one number after another: a client keeps one
    /// drawing for a mark, and would leave the rest of a longer one on the ground (MarkedCellsManager.addGlyph).
    /// </summary>
    public IEnumerable<(int Id, IEnumerable<int> Cells)> Parts => IsWall ? Cells.Select((c, i) => (Id + i, (IEnumerable<int>)[c])) : [(Id, Cells)];

    /// <summary>The number of the part that lies under a cell.</summary>
    public int PartAt(int cell) => Parts.Where(p => p.Cells.Contains(cell)).Select(p => p.Id).FirstOrDefault(Id);
}

/// <summary>
/// Traps, which one side does not see and which go off when somebody comes onto them, and glyphs, which act on
/// whoever starts its turn on them (401) or ends it there (402). A bomb wall acts on both.
/// </summary>
internal sealed partial class Dofus2Fight
{
    internal const int LayTrap = 400, LayGlyph = 401, LayEndGlyph = 402;

    /// <summary>SequenceTypeEnum.SEQUENCE_GLYPH_TRAP.</summary>
    private const uint MarkSequence = 3;

    private readonly List<Dofus2Mark> _marks = [];
    private int _markId;

    /// <summary>What was laid while the turn began: whoever stands on it has not started a turn there yet.</summary>
    private readonly HashSet<Dofus2Mark> _fresh = [];
    private bool _beginning;

    internal IReadOnlyList<Dofus2Mark> Marks => _marks;

    /// <summary>Who has come onto another cell since the traps were last looked at.</summary>
    private readonly HashSet<Dofus2Fighter> _moved = [];

    private bool Trapped(int cell, Dofus2Fighter by) => _marks.Any(m => (m.IsTrap || m.IsWall && Catches(m, by)) && m.Cells.Contains(cell));

    private void Lay(Dofus2Fighter author, Dofus2SpellLevel by, Dofus2EffectRow row, int from, int cell, List<NetworkMessage> messages)
    {
        if (Dofus2Spells.Level(row.DiceNum, Math.Max(1, row.DiceSide)) is not { } spell) return;
        // Two traps never share their middle cell.
        if (row.EffectId == LayTrap && _marks.Any(m => m.IsTrap && m.Cell == cell)) return;
        var mark = new Dofus2Mark
        {
            Id = ++_markId, Author = author, SpellId = by.SpellId, Row = row, Spell = spell, Cell = cell,
            Cells = [.. Dofus2Effects.Cells(row, from, cell).Where(Walkable.Contains)], Left = row.Duration,
        };
        _marks.Add(mark);
        if (_beginning) _fresh.Add(mark);
        messages.AddRange(Shown(mark));
    }

    private static IEnumerable<GameActionFightMarkCellsMessage> Shown(Dofus2Mark mark) => mark.Parts.Select(part => new GameActionFightMarkCellsMessage
    {
        ActionId = (uint)mark.Row.EffectId, SourceId = mark.Author.Id,
        Mark = new GameActionMark
        {
            // GameActionMarkTypeEnum: 1 glyph, 2 trap, 3 wall. Cell by cell, so that any shape is drawn as it is.
            MarkAuthorId = mark.Author.Id, MarkSpellId = (uint)mark.SpellId, MarkId = part.Id, MarkType = mark.IsWall ? 3 : mark.IsTrap ? 2 : 1,
            Cells = [.. part.Cells.Select(c => new GameActionMarkedCell { CellId = (uint)c, ZoneSize = 0, CellColor = mark.Row.Value, CellsType = 0 })],
        },
    });

    /// <summary>
    /// The same messages as the players of one side get them (null: whoever watches): an invisible fighter still shows
    /// faintly to its own side (state 2 of GameActionFightInvisibilityStateEnum, which the client draws half through).
    /// </summary>
    internal NetworkMessage[] ToSide(int? team, IReadOnlyList<NetworkMessage> messages) => [.. messages.Select(m =>
        m is GameActionFightInvisibilityMessage { State: 1 } gone && _fighters.Any(f => f.Id == gone.TargetId && f.Team == team)
            ? new GameActionFightInvisibilityMessage { ActionId = gone.ActionId, SourceId = gone.SourceId, TargetId = gone.TargetId, State = 2 }
            : m switch
            {
                GameFightShowFighterMessage { Informations: { Stats.InvisibilityState: 1 } hidden } when FriendOf(hidden, team) is { } own
                    => new GameFightShowFighterMessage { Informations = own },
                GameFightRefreshFighterMessage { Informations: GameFightFighterInformations { Stats.InvisibilityState: 1 } hidden } when FriendOf(hidden, team) is { } own
                    => new GameFightRefreshFighterMessage { Informations = own },
                _ => m,
            })];

    /// <summary>An invisible fighter as its own side sees it, or null for the other side.</summary>
    private GameFightFighterInformations? FriendOf(GameFightFighterInformations hidden, int? team)
        => InformationsFor(team).FirstOrDefault(i => i.ContextualId == hidden.ContextualId && i.Stats.InvisibilityState == 2);

    /// <summary>The fighters as one side sees them, for whoever comes into a fight already going on.</summary>
    private IEnumerable<GameFightFighterInformations> InformationsFor(int? team) => _fighters.Select(f =>
    {
        var shown = f.Informations();
        if (shown.Stats.InvisibilityState == 1 && f.Team == team) shown.Stats.InvisibilityState = 2;
        return shown;
    });

    /// <summary>The same messages as one player gets them: the other side is not told where a trap was laid.</summary>
    internal static NetworkMessage[] SeenBy(Dofus2Fighter? human, Dofus2Fighter caster, IReadOnlyList<NetworkMessage> messages)
    {
        if (human?.Team == caster.Team || !messages.Any(m => m is GameActionFightMarkCellsMessage { Mark.MarkType: 2 })) return [.. messages];
        return [.. messages.Where(m => m is not GameActionFightMarkCellsMessage { Mark.MarkType: 2 }).Select(m => m is GameActionFightSpellCastMessage cast
            ? new GameActionFightSpellCastMessage
            {
                ActionId = cast.ActionId, SourceId = cast.SourceId, TargetId = 0, DestinationCellId = -1, Critical = cast.Critical,
                SilentCast = cast.SilentCast, SpellId = cast.SpellId, SpellLevel = cast.SpellLevel,
            }
            : m)];
    }

    /// <summary>The traps somebody has come onto go off, and those their pushes lead onto, until everyone is still.</summary>
    private async Task SpringAsync()
    {
        while ((_moved.Count > 0 || _lit.Count > 0 || WallsStale()) && !Decided)
        {
            var moved = _moved.Where(f => f.Alive).ToList();
            _moved.Clear();
            await WallsAsync(moved);
            var sprung = _marks.Where(m => m.IsTrap && moved.Any(f => m.Cells.Contains(f.Cell)))
                .Select(m => (Mark: m, By: moved.First(f => m.Cells.Contains(f.Cell)))).ToList();
            foreach (var (mark, _) in sprung) _marks.Remove(mark);
            foreach (var (mark, by) in sprung)
            {
                if (Decided) break;
                // A client only plays a mark it knows. The first message fails there but opens the cast the mark needs.
                foreach (var human in Present.Where(h => h.Team != mark.Author.Team).Select(h => h.Player!).Concat(Watching).ToList())
                    await human.Connection.SendAsync(
                    [
                        new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = by.Id }, Trigger(mark, by), .. Shown(mark),
                        new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = by.Id, SequenceType = (int)MarkSequence },
                    ]);
                var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = by.Id }, Trigger(mark, by) };
                messages.AddRange(Gone(mark));
                _trapBlow = mark.IsTrap;
                try { Apply(mark.Author, mark.Spell, mark.Cell, false, messages, mark); }
                finally { _trapBlow = false; }
                messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = by.Id, SequenceType = (int)MarkSequence });
                await SendAsync([.. messages]);
            }
            await BlowAsync();
        }
        _moved.Clear();
        _lit.Clear();
    }

    private static GameActionFightTriggerGlyphTrapMessage Trigger(Dofus2Mark mark, Dofus2Fighter by) => new()
    {
        ActionId = mark.IsTrap ? 306u : 307u, SourceId = mark.Author.Id, MarkId = mark.PartAt(by.Cell), TriggeringCharacterId = by.Id,
        TriggeredSpellId = (uint)mark.Spell.SpellId,
    };

    private static IEnumerable<GameActionFightUnmarkCellsMessage> Gone(Dofus2Mark mark) =>
        mark.Parts.Select(p => new GameActionFightUnmarkCellsMessage { ActionId = (uint)mark.Row.EffectId, SourceId = mark.Author.Id, MarkId = p.Id });

    /// <summary>The glyphs a fighter starts its turn on (401), or ends it on (402).</summary>
    internal async Task GlyphsAsync(Dofus2Fighter fighter, int effect)
    {
        foreach (var mark in _marks.Where(m => m.IsWall || m.Row.EffectId == effect && !(effect == LayGlyph && _fresh.Contains(m))).ToList())
        {
            if (Decided || !fighter.Alive) return;
            if (!_marks.Contains(mark) || !mark.Cells.Contains(fighter.Cell) || mark.IsWall && !Catches(mark, fighter)) continue;
            if (mark.IsWall)
            {
                await WallHitsAsync(mark, fighter);
                await SpringAsync();
                continue;
            }
            if (!Dofus2Effects.Takes(mark.Row, mark.Author, fighter)) continue;
            var messages = new List<NetworkMessage> { new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = fighter.Id }, Trigger(mark, fighter) };
            Apply(mark.Author, mark.Spell, fighter.Cell, false, messages, mark);
            messages.Add(new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = fighter.Id, SequenceType = (int)MarkSequence });
            await SendAsync([.. messages]);
            await SpringAsync();
        }
    }

    /// <summary>One turn less for what the fighter has laid, and off the ground with whatever has none left.</summary>
    internal List<NetworkMessage> CountDownMarks(Dofus2Fighter author)
    {
        var over = _marks.Where(m => m.Author == author && !m.IsTrap && m.Left > 0 && --m.Left == 0).ToList();
        return Lift(over, author);
    }

    private List<NetworkMessage> Lift(List<Dofus2Mark> marks, Dofus2Fighter author)
    {
        if (marks.Count == 0) return [];
        foreach (var mark in marks) _marks.Remove(mark);
        return
        [
            new SequenceStartMessage { SequenceType = (int)MarkSequence, AuthorId = author.Id },
            .. marks.SelectMany(Gone),
            new SequenceEndMessage { ActionId = (uint)NextAction(), AuthorId = author.Id, SequenceType = (int)MarkSequence },
        ];
    }

    /// <summary>
    /// A path goes no further than the first trap or bomb wall on it: the cells walked, one by one, with the way each is left.
    /// </summary>
    private List<int> UpToTrap(IReadOnlyList<int> corners, Dofus2Fighter by)
    {
        var path = new List<int> { corners[0] };
        for (int i = 1; i < corners.Count; i++)
        {
            var (x, y) = Dofus2Maps.Point(corners[i - 1]);
            var (toX, toY) = Dofus2Maps.Point(corners[i]);
            while ((x, y) != (toX, toY))
            {
                x += Math.Sign(toX - x);
                y += Math.Sign(toY - y);
                path.Add(Dofus2Maps.CellAt(x, y));
                if (Trapped(path[^1], by)) return path;
            }
        }
        return path;
    }
}
