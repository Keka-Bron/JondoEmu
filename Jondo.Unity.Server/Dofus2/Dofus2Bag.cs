using System.Collections;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The items in a bag, a chest, a shop or on the ground. A job that ends on its own, a fight or another player's
/// connection may look through it while its owner changes it, so every change makes a new list and whoever is reading
/// goes on with the one it began. It is no ICollection on purpose: LINQ would ask it for its count first and copy
/// afterwards, two looks between which it can change.
/// </summary>
internal sealed class Dofus2Bag : IReadOnlyCollection<Dofus2Item>
{
    private readonly object _writing = new();
    private volatile Dofus2Item[] _items;

    public Dofus2Bag(IEnumerable<Dofus2Item> items) => _items = [.. items];

    public Dofus2Bag() : this([]) { }

    public int Count => _items.Length;

    public Dofus2Item this[int index] => _items[index];

    public void Add(Dofus2Item item)
    {
        lock (_writing) _items = [.. _items, item];
    }

    public bool Remove(Dofus2Item item)
    {
        lock (_writing)
        {
            int at = Array.IndexOf(_items, item);
            if (at < 0) return false;
            _items = [.. _items[..at], .. _items[(at + 1)..]];
            return true;
        }
    }

    public int RemoveAll(Predicate<Dofus2Item> gone)
    {
        lock (_writing)
        {
            int before = _items.Length;
            _items = Array.FindAll(_items, i => !gone(i));
            return before - _items.Length;
        }
    }

    public void Clear() => Become([]);

    /// <summary>Holds these from now on, and nothing else.</summary>
    public void Become(IEnumerable<Dofus2Item> items)
    {
        lock (_writing) _items = [.. items];
    }

    public IEnumerator<Dofus2Item> GetEnumerator() => ((IEnumerable<Dofus2Item>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
