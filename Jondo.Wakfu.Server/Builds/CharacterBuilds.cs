using System.Collections.Immutable;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>The builds of one character with the items they share. There is always one, and always one in use.</summary>
public sealed class CharacterBuilds
{
    /// <summary>How many a player can make: the client counts neither the first one nor those of the brackets of levels.</summary>
    public const int Most = 24;

    private readonly WakfuCharacter _character;
    private readonly IWakfuBuilds _store;
    private readonly Belongings? _belongings;

    /// <summary>Its player changes them on one thread, and on another it goes up a level at the end of a fight: one at a time, and whoever looks at them has them whole.</summary>
    private readonly Lock _turn = new();
    private volatile ImmutableSortedDictionary<int, Build> _all;

    public CharacterBuilds(WakfuCharacter character, IWakfuBuilds store, Belongings? belongings)
    {
        (_character, _store, _belongings) = (character, store, belongings);
        (IReadOnlyList<Build> builds, InUse) = store.Of(character.Id);
        _all = builds.ToImmutableSortedDictionary(build => build.Index, build => build);
        if (!_all.ContainsKey(0))
            _all = _all.Add(0, new Build(0, character.Name));
        if (!_all.ContainsKey(InUse))
            InUse = 0;
        _before = store.Before(character.Id);
    }

    private int? _before;

    /// <summary>How many of them its player has made.</summary>
    public int Made => _all.Values.Count(build => !build.Stays);

    /// <summary>The first number that no build has, which is the one the client gives to the next.</summary>
    public int NextIndex => Enumerable.Range(1, _all.Count).First(index => !_all.ContainsKey(index));

    /// <summary>Plays the build of a bracket of levels for a while.</summary>
    public bool Lower(Build build)
    {
        using var turn = _turn.EnterScope();
        int now = InUse;
        if (now == build.Index || !Use(build.Index))
            return false;
        if (_before is null)
        {
            _store.Save(_character.Id, _all[now]);       // it may have been there only by itself
            _store.Remember(_character.Id, _before = now);
        }

        return true;
    }

    /// <summary>Whether it plays the build of a bracket only for a while.</summary>
    public bool IsLowered => _before is not null;

    /// <summary>Plays again what it had before it was lowered; false when nothing has lowered it.</summary>
    public bool Rise()
    {
        using var turn = _turn.EnterScope();
        if (_before is not { } before)
            return false;
        _store.Remember(_character.Id, _before = null);
        return Use(_all.ContainsKey(before) ? before : 0);
    }

    /// <summary>Whether its builds of the brackets are taken as copies of its own one only now.</summary>
    public bool CopiesForTheFirstTime() => _store.MarkCopied(_character.Id);

    /// <summary>The effects it has from others, whatever its build.</summary>
    public Func<IReadOnlyList<int>> Shared { get; init; } = () => [];

    /// <summary>The level of what the territories of its nation give it, which its client adds by itself.</summary>
    public Func<int> FromLands { get; init; } = () => 0;

    private const int LandsState = 5355;

    public IReadOnlyList<Build> All => [.. _all.Values];
    public int InUse { get; private set; }
    public Build Current => _all[InUse];

    public Build? Find(int index) => _all.TryGetValue(index, out Build? build) ? build : null;

    /// <summary>What it wears now: each item with its position.</summary>
    public IEnumerable<(int Position, OwnedItem Item)> Worn =>
        Current.Worn.Select(each => (each.Key, _belongings?.Find(each.Value))).Where(each => each.Item2 is not null).Select(each => (each.Key, each.Item2!));

    /// <summary>What it looks like in what it wears.</summary>
    public Func<IReadOnlyList<WornPiece>, IReadOnlyList<WornPiece>> Dressed { get; init; } = worn => worn;

    public IReadOnlyList<WornPiece> Seen => Dressed([.. Worn.Select(each => new WornPiece(each.Position, each.Item.Kind, each.Item.Look))]);

    public BuildSheets Sheets => new(InUse, [.. All.Select(build => build.Sheet)]);
    public byte[] Aptitudes => AptitudeSheet.PackAll(All.Select(build => build.Aptitudes));

    public bool Use(int index)
    {
        using var turn = _turn.EnterScope();
        if (!_all.ContainsKey(index))
            return false;
        if (index == 0)
            _store.Save(_character.Id, _all[0]);         // it may have been there only by itself
        InUse = index;
        _store.Use(_character.Id, index);
        return true;
    }

    /// <summary>Keeps a build and moves its items: those it now has leave the bags, and those that no build has go back.</summary>
    /// <returns>What changes in the bags.</returns>
    public IReadOnlyList<ItemChange> Save(Build build)
    {
        using var turn = _turn.EnterScope();
        _all = _all.SetItem(build.Index, build);
        _store.Save(_character.Id, build);
        return Settle();
    }

    /// <summary>Forgets a build; null when it is the one in use, which the client changes first, or one that everybody has.</summary>
    public IReadOnlyList<ItemChange>? Delete(int index)
    {
        using var turn = _turn.EnterScope();
        if (index == InUse || Find(index) is not { Stays: false })
            return null;
        _all = _all.Remove(index);
        _store.Delete(_character.Id, index);
        return Settle();
    }

    /// <summary>Takes an item off every build.</summary>
    public IReadOnlyList<ItemChange> TakeOff(long uid)
    {
        using var turn = _turn.EnterScope();
        foreach (Build build in All.Where(build => build.Worn.Values.Contains(uid)))
        {
            _all = _all.SetItem(build.Index, build with { Worn = build.Worn.Where(each => each.Value != uid).ToDictionary() });
            _store.Save(_character.Id, _all[build.Index]);
        }

        return Settle();
    }

    private IReadOnlyList<ItemChange> Settle()
    {
        if (_belongings is null)
            return [];
        HashSet<long> wanted = [.. All.SelectMany(build => build.Worn.Values)];
        List<ItemChange> news = [];
        foreach (long uid in wanted)
            if (_belongings.Find(uid) is { Bag: > 0 } && _belongings.Wear(uid) is { } gone)
                news.Add(gone);
        foreach (OwnedItem item in _belongings.Equipment.Where(item => !wanted.Contains(item.Uid) && !LevelBracket.IsEmblem(item.Kind)).ToList())
            if (_belongings.TakeOff(item.Uid) is { } back)
                news.Add(back);
        return news;
    }

    internal IEnumerable<OwnedItem> EquipmentAt(ItemEffects items, int level) =>
        Worn.Select(each => each.Item).Where(item => items.Fits(item, level));

    /// <summary>All that the build in use adds to the character.</summary>
    public Bonuses Bonuses(ItemEffects items, AbilityBook abilities, SpellBook effects, int? level = null)
    {
        var all = new Bonuses();
        items.AddTo(all, level is int at ? EquipmentAt(items, at) : Worn.Select(each => each.Item));
        // Older builds may have been saved above their budget. Keep the allocation for later edits.
        IEnumerable<KeyValuePair<int, int>> allocation = level is null || abilities.Allows(Current.Points, level.Value) ? Current.Points : [];
        foreach (var (ability, points) in allocation.Where(each => each.Value > 0 && abilities.Abilities.ContainsKey(each.Key)))
        {
            List<SpellEffect> waiting = [.. abilities.Abilities[ability].Effects.Select(effects.Effect).OfType<SpellEffect>()
                .Where(effect => !all.Add(effect, points, effects.Within))];
            if (waiting.Count > 0)
                all.Passives.Add(new Fights.FightSpell(ability, ability, points, 0, 0, 0, waiting));
        }

        foreach (SpellEffect effect in Shared().Select(effects.Effect).OfType<SpellEffect>())
            all.Add(effect, 1, effects.Within);
        if (FromLands() is > 0 and var lands)
            foreach (SpellEffect effect in (effects.State(LandsState)?.Effects ?? []).Select(effects.Effect).OfType<SpellEffect>().Where(effect => effect.IsAt(lands)))
                all.Add(effect, lands, effects.Within);
        return all;
    }
}
