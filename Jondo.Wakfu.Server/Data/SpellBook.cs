using System.Collections.Concurrent;

namespace Jondo.Wakfu.Server.Data;

/// <summary>Spells, their effects and their states, read from the client one by one as they are asked for.</summary>
public sealed class SpellBook(string clientFolder)
{
    private readonly Shelf<Spell> _spells = new(clientFolder, TableId.Spell, Data.Spell.Read);
    private readonly Shelf<SpellEffect> _effects = new(clientFolder, TableId.StaticEffect, SpellEffect.Read);
    private readonly Shelf<SpellState> _states = new(clientFolder, TableId.State, SpellState.Read);
    private readonly Shelf<GroundArea> _areas = new(clientFolder, TableId.AreaEffect, GroundArea.Read);
    private readonly Shelf<int[]> _groups = new(clientFolder, TableId.EffectGroup, row => { row.Int(); return row.Ints(); });

    private readonly Lazy<ILookup<int, Spell>> _byBreed = new(() =>
        GameTable.Open(clientFolder, TableId.Spell).Rows(Data.Spell.Read).Where(spell => spell.Breed is > 0 or OfAll)
            .OrderBy(spell => spell.FromLevel).ThenBy(spell => spell.Order).ThenBy(spell => spell.Id)
            .ToLookup(spell => spell.Breed));

    public Spell? Spell(int id) => _spells.Get(id);

    public SpellEffect? Effect(int id) => _effects.Get(id);

    public SpellState? State(int id) => _states.Get(id);

    public GroundArea? Area(int id) => _areas.Get(id);

    /// <summary>What a spell does at a level, with a critical hit or without one.</summary>
    public IEnumerable<SpellEffect> EffectsOf(Spell spell, int level, bool critical) =>
        spell.Effects.Select(Effect).OfType<SpellEffect>().Where(effect => effect.Critical == critical && effect.IsAt(level));

    /// <summary>The effects inside another one: the actions that only gather others.</summary>
    public IEnumerable<SpellEffect> Within(SpellEffect effect) =>
        (_groups.Get(effect.Id) ?? []).Select(Effect).OfType<SpellEffect>();

    /// <summary>The spells a breed has at a level, passive ones included: its own, and then those of all the breeds.</summary>
    public IEnumerable<Spell> Of(int breed, int level) => _byBreed.Value[breed].Concat(_byBreed.Value[OfAll]
        .Where(spell => breed != Bellaphone || !spell.LearnCriterion.Contains("not IsBreed(\"Bellaphone\")", StringComparison.Ordinal)))
        .Where(spell => spell.FromLevel <= level);

    /// <summary>What the client has for breed of the spells that all have, but for some that one is left without.</summary>
    private const int OfAll = -2, Bellaphone = 20;

    private sealed class Shelf<T>(string folder, TableId table, Func<RowReader, T> read) where T : class
    {
        private readonly Lazy<GameTable> _table = new(() => GameTable.Open(folder, table));
        private readonly ConcurrentDictionary<int, T?> _read = new();

        public T? Get(int id) => _read.GetOrAdd(id, wanted => _table.Value.Find(wanted, read));
    }
}
