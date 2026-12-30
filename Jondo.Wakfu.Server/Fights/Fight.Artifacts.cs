using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>A rift pickup, with its persistent state and one-time cost kept separate.</summary>
internal sealed record RiftArtifact(GroundArea Area, FightSpell Gift, FightSpell? Cost, int State, bool Legendary)
{
    internal static RiftArtifact[] Read(SpellBook book, FightSpells spells)
    {
        List<RiftArtifact> result = [];
        // The area table also has unrelated ARTIFACT rows for other encounters.
        foreach (int id in Enumerable.Range(1561, 11).Concat(Enumerable.Range(1581, 22)).Concat(Enumerable.Range(1613, 25)))
        {
            if (book.Area(id) is not { Kind: "ARTIFACT" } area)
                continue;
            var effects = area.Effects.Select(book.Effect).OfType<SpellEffect>().SelectMany(book.Within)
                .SelectMany(book.Within).ToArray();
            if (effects.FirstOrDefault(e => e.Action == EffectAction.PutState) is not { Values.Count: >= 2 } grant)
                continue;
            int state = grant.Values[0].Whole(1), level = grant.Values[1].Whole(1);
            if (book.State(state) is null || level <= 0)
                continue;
            var gift = spells.Being(state, level);
            // The costs are single-target children of the team effect.
            SpellEffect[] cost = [.. effects.Where(e => e.Action is 1 or EffectAction.Property or EffectAction.MovementPointsLoss)
                .Select(e => e with { Targets = EffectTargets.Caster })];
            result.Add(new(area, gift, cost.Length == 0 ? null : gift with { Effects = cost }, state, id >= 1613));
        }
        return [.. result];
    }
}

public sealed partial class Fight
{
    internal IReadOnlyList<RiftArtifact> Artifacts { get; init; } = [];
    private readonly Dictionary<Zone, RiftArtifact> _offers = [];
    private readonly List<RiftArtifact> _enemyGifts = [];

    // A bot may plan a detour only in a party it controls. It must not choose
    // a shared pickup for a human or volunteer another member to pay a cost.
    internal bool MayChooseArtifact(Fighter who) => _offers.Count > 0 && who.Team == 0
        && who.Summoner == null && who.Who.Kind == ActorKind.Player && who.MovementPoints > 0
        && !who.Has(FightProperty.DoesNotMove) && !_fighters.Any(f => f.Team == 0 && f.Who.Client is { IsSimulated: false });

    internal bool SafeArtifact(Cell cell) => _offers.Any(pair => pair.Key.Cell == cell && pair.Value.Cost == null
        && !pair.Value.Legendary) && !_zones.Any(z => !_offers.ContainsKey(z) && z.Covers(cell));

    /// <param name="cleared">How many waves have been beaten: the first ones are there from the first turn.</param>
    internal void OfferArtifacts(int cleared)
    {
        if (RiftBattle is not { } rift || Artifacts.Count == 0 || _offers.Count > 0)
            return;
        var leader = _fighters.FirstOrDefault(f => f.Team == 0 && f.Present && f.Summoner == null);
        if (leader is null)
            return;
        bool legendary = cleared > 0 && cleared % 5 == 0;
        var choices = Artifacts.Where(a => a.Legendary == legendary).ToList();
        var cells = Arena.All.Where(cell => IsFree(cell) && !_zones.Any(z => z.Covers(cell))).ToList();
        int count = Math.Min(rift.Ultimate ? 4 : 2, Math.Min(cells.Count, choices.Select(a => a.State).Distinct().Count())) / 2 * 2;
        for (int i = 0; i < count; ++i)
        {
            var choice = choices[Next(choices.Count)];
            choices.RemoveAll(a => a.State == choice.State);
            int index = Next(cells.Count);
            var zone = Leave(new SpellRun(this, choice.Gift), Puzzle.Marking, choice.Area, leader, cells[index], 1, 0, null, null);
            cells.RemoveAt(index);
            _offers.Add(zone, choice);
        }
    }

    private void PickArtifact(Zone selected)
    {
        if (!_offers.Remove(selected, out var ours))
            return;
        Clear(selected);
        if (_offers.Count == 0)
            return;
        var other = _offers.Keys.ElementAt(Next(_offers.Count));
        var theirs = _offers[other];
        _offers.Remove(other);
        Clear(other);
        _enemyGifts.Add(theirs);
        foreach (var member in _fighters.Where(f => f.Present && f.Summoner == null).ToArray())
        {
            var artifact = member.Team == 0 ? ours : theirs;
            new SpellRun(this, artifact.Gift).Go(member, member.Cell);
            if (artifact.Cost is { } cost && member.Present)
                new SpellRun(this, cost).Go(member, member.Cell);
        }
    }

    internal void FinishArtifacts()
    {
        while (_offers.Count > 0)
            PickArtifact(_offers.Keys.ElementAt(Next(_offers.Count)));
    }

    private void InheritArtifacts(Fighter enemy)
    {
        // Later waves inherit the bonuses, without paying earlier waves' costs again.
        foreach (var gift in _enemyGifts)
            new SpellRun(this, gift.Gift).Go(enemy, enemy.Cell);
    }
}
