using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace Jondo.Wakfu.Server.Quests;

/// <summary>
/// A table that several threads use at once: each change is done whole before the next, and whoever goes over it goes over it as it was when it began. It is kept in the
/// database as any other table is, for something there is changed without reading it (see Neutrality).
/// </summary>
public sealed class SharedMap<TKey, TValue> : IDictionary<TKey, TValue>, IReadOnlyDictionary<TKey, TValue> where TKey : notnull
{
    private readonly Lock _turn = new();
    private readonly Dictionary<TKey, TValue> _all;
    private KeyValuePair<TKey, TValue>[]? _seen;

    public SharedMap() => _all = [];

    /// <summary>The same with other rules for its names; of two that are then the same, the last one stays.</summary>
    public SharedMap(IEqualityComparer<TKey> comparer, IEnumerable<KeyValuePair<TKey, TValue>> from)
    {
        _all = new(comparer);
        foreach (var (key, value) in from)
            _all[key] = value;
    }

    private KeyValuePair<TKey, TValue>[] Seen
    {
        get
        {
            using var turn = _turn.EnterScope();
            return _seen ??= [.. _all];
        }
    }

    public int Count
    {
        get
        {
            using var turn = _turn.EnterScope();
            return _all.Count;
        }
    }

    public IReadOnlyList<TKey> Keys => [.. Seen.Select(each => each.Key)];
    public IReadOnlyList<TValue> Values => [.. Seen.Select(each => each.Value)];
    public bool IsReadOnly => false;

    public TValue this[TKey key]
    {
        get
        {
            using var turn = _turn.EnterScope();
            return _all[key];
        }
        set
        {
            using var turn = _turn.EnterScope();
            _all[key] = value;
            _seen = null;
        }
    }

    public bool ContainsKey(TKey key)
    {
        using var turn = _turn.EnterScope();
        return _all.ContainsKey(key);
    }

    public bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TValue value)
    {
        using var turn = _turn.EnterScope();
        return _all.TryGetValue(key, out value);
    }

    public TValue? GetValueOrDefault(TKey key)
    {
        using var turn = _turn.EnterScope();
        return _all.TryGetValue(key, out TValue? value) ? value : default;
    }

    public TValue GetValueOrDefault(TKey key, TValue otherwise)
    {
        using var turn = _turn.EnterScope();
        return _all.TryGetValue(key, out TValue? value) ? value : otherwise;
    }

    public void Add(TKey key, TValue value)
    {
        using var turn = _turn.EnterScope();
        _all.Add(key, value);
        _seen = null;
    }

    /// <returns>False when it was there already, and then nothing changes: of two that come at once, only one is told that it was the first.</returns>
    public bool TryAdd(TKey key, TValue value)
    {
        using var turn = _turn.EnterScope();
        if (!_all.TryAdd(key, value))
            return false;
        _seen = null;
        return true;
    }

    /// <summary>Makes another value out of the one there is, with nobody in between.</summary>
    /// <returns>The new one.</returns>
    public TValue Change(TKey key, Func<TValue?, TValue> how)
    {
        using var turn = _turn.EnterScope();
        TValue now = _all[key] = how(_all.TryGetValue(key, out TValue? was) ? was : default);
        _seen = null;
        return now;
    }

    public bool Remove(TKey key)
    {
        using var turn = _turn.EnterScope();
        if (!_all.Remove(key))
            return false;
        _seen = null;
        return true;
    }

    public void Clear()
    {
        using var turn = _turn.EnterScope();
        _all.Clear();
        _seen = null;
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() => ((IEnumerable<KeyValuePair<TKey, TValue>>)Seen).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    ICollection<TKey> IDictionary<TKey, TValue>.Keys => [.. Keys];
    ICollection<TValue> IDictionary<TKey, TValue>.Values => [.. Values];
    IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;
    IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;
    void ICollection<KeyValuePair<TKey, TValue>>.Add(KeyValuePair<TKey, TValue> each) => Add(each.Key, each.Value);
    bool ICollection<KeyValuePair<TKey, TValue>>.Contains(KeyValuePair<TKey, TValue> each) => Seen.Contains(each);
    bool ICollection<KeyValuePair<TKey, TValue>>.Remove(KeyValuePair<TKey, TValue> each) => ((ICollection<KeyValuePair<TKey, TValue>>)this).Contains(each) && Remove(each.Key);
    void ICollection<KeyValuePair<TKey, TValue>>.CopyTo(KeyValuePair<TKey, TValue>[] to, int at) => Seen.CopyTo(to, at);
}

/// <summary>A set that several threads use at once, in the same way.</summary>
public sealed class SharedSet<T> : ICollection<T>, IReadOnlyCollection<T> where T : notnull
{
    private readonly Lock _turn = new();
    private readonly HashSet<T> _all = [];
    private T[]? _seen;

    private T[] Seen
    {
        get
        {
            using var turn = _turn.EnterScope();
            return _seen ??= [.. _all];
        }
    }

    public int Count
    {
        get
        {
            using var turn = _turn.EnterScope();
            return _all.Count;
        }
    }

    public bool IsReadOnly => false;

    public bool Contains(T each)
    {
        using var turn = _turn.EnterScope();
        return _all.Contains(each);
    }

    /// <returns>False when it was there already: of two that come at once, only one is told that it was the first.</returns>
    public bool Add(T each)
    {
        using var turn = _turn.EnterScope();
        if (!_all.Add(each))
            return false;
        _seen = null;
        return true;
    }

    public bool Remove(T each)
    {
        using var turn = _turn.EnterScope();
        if (!_all.Remove(each))
            return false;
        _seen = null;
        return true;
    }

    /// <summary>What is added is worked out before it takes its turn, for that may look at this same set.</summary>
    public void UnionWith(IEnumerable<T> others)
    {
        T[] more = [.. others];
        using var turn = _turn.EnterScope();
        _all.UnionWith(more);
        _seen = null;
    }

    public void ExceptWith(IEnumerable<T> others)
    {
        T[] less = [.. others];
        using var turn = _turn.EnterScope();
        _all.ExceptWith(less);
        _seen = null;
    }

    public bool IsSupersetOf(IEnumerable<T> others)
    {
        T[] all = [.. others];
        using var turn = _turn.EnterScope();
        return _all.IsSupersetOf(all);
    }

    public void Clear()
    {
        using var turn = _turn.EnterScope();
        _all.Clear();
        _seen = null;
    }

    public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)Seen).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    void ICollection<T>.Add(T each) => Add(each);
    void ICollection<T>.CopyTo(T[] to, int at) => Seen.CopyTo(to, at);
}
