using System.Collections;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server;

/// <summary>Generated cell tables. A missing row is different from a row emptied by an editor patch.</summary>
internal sealed class MapCellData
{
    internal Dictionary<long, IReadOnlySet<int>> Walkable { get; private set; } = new();
    internal Dictionary<long, IReadOnlySet<int>> Fight { get; private set; } = new();
    internal Dictionary<long, IReadOnlySet<int>> Sight { get; private set; } = new();
    internal Dictionary<long, IReadOnlySet<int>> Edge { get; private set; } = new();

    internal void ReadWalkable(ReadOnlySpan<byte> json) => (Walkable, _) = Read(json, false);
    internal void ReadEdges(ReadOnlySpan<byte> json) => (Edge, _) = Read(json, false);
    internal void ReadFight(ReadOnlySpan<byte> json) => (Fight, Sight) = Read(json, true);

    // The input is either {map:[cells]} or {map:{f:[floor], b:[opaque]}}. Only publish
    // complete files: a malformed document must not replace a table with its first few maps.
    private static (Dictionary<long, IReadOnlySet<int>>, Dictionary<long, IReadOnlySet<int>>)
        Read(ReadOnlySpan<byte> json, bool fight)
    {
        var floor = new Dictionary<long, IReadOnlySet<int>>();
        var sight = new Dictionary<long, IReadOnlySet<int>>();
        if (json.StartsWith(System.Text.Encoding.UTF8.Preamble)) json = json[3..];
        var reader = new Utf8JsonReader(json);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            if (!long.TryParse(reader.GetString(), out long map))
            {
                reader.Skip();
                continue;
            }
            if (!reader.Read()) throw new JsonException();
            if (!fight)
            {
                ReadCells(ref reader, floor, map);
                continue;
            }
            if (reader.TokenType != JsonTokenType.StartObject) throw new JsonException();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                var table = reader.ValueTextEquals("f"u8) ? floor : reader.ValueTextEquals("b"u8) ? sight : null;
                if (!reader.Read()) throw new JsonException();
                if (table == null) reader.Skip();
                else ReadCells(ref reader, table, map);
            }
        }
        if (reader.Read()) throw new JsonException();
        return (floor, sight);
    }

    private static void ReadCells(ref Utf8JsonReader reader, Dictionary<long, IReadOnlySet<int>> table, long map)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException();
        var mask = new CellMask();
        HashSet<int>? ordered = null;
        int previous = -1;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            int cell = reader.GetInt32();
            // Generated arrays are ascending. Keep input order for other catalogues:
            // the first of two equally near cells wins a landing or placement.
            if (cell < previous || !MapGeometry.IsValid(cell)) ordered ??= new HashSet<int>(mask);
            if (ordered != null) ordered.Add(cell);
            else if (cell != previous) mask.Add(cell);
            previous = cell;
        }
        if (ordered != null) table[map] = ordered;
        else if (mask.Count != 0) table[map] = mask;
    }

    internal void Apply(IEnumerable<CellPatch> patches)
    {
        var changes = patches.ToArray();
        if (changes.Length == 0) return;
        var maps = changes.Select(p => p.MapId).Distinct().ToArray();

        // Use the same overlay as Studio, but only unpack the handful of edited maps.
        // Keep the resulting sets' iteration order, including additions on previously absent maps.
        Dictionary<long, HashSet<int>> Editable(Dictionary<long, IReadOnlySet<int>> source)
            => maps.Where(source.ContainsKey).ToDictionary(id => id, id => new HashSet<int>(source[id]));

        var walkable = Editable(Walkable);
        var fight = Editable(Fight);
        var sight = Editable(Sight);
        var edge = Editable(Edge);
        CellContent.Apply(changes, walkable, fight, sight);
        CellContent.Apply(changes.Where(p => Edge.ContainsKey(p.MapId)), edge,
            new Dictionary<long, HashSet<int>>(), new Dictionary<long, HashSet<int>>());
        foreach (var (id, cells) in walkable) Walkable[id] = cells;
        foreach (var (id, cells) in fight) Fight[id] = cells;
        foreach (var (id, cells) in sight) Sight[id] = cells;
        foreach (var (id, cells) in edge) Edge[id] = cells;
    }

    /// <summary>One bit per cell, stored inline. Only the reader writes the mask.</summary>
    private sealed class CellMask : IReadOnlySet<int>
    {
        private const int WordCount = (MapGeometry.MaxCells + 63) / 64;

        [InlineArray(WordCount)]
        private struct Words { private ulong _first; }

        private Words _bits;
        public int Count { get; private set; }

        public void Add(int cell)
        {
            _bits[cell >> 6] |= 1UL << (cell & 63);
            Count++;
        }

        public bool Contains(int cell)
            => MapGeometry.IsValid(cell) && (_bits[cell >> 6] & (1UL << (cell & 63))) != 0;

        public bool SetEquals(IEnumerable<int> other)
        {
            if (other is CellMask mask)
                return ((ReadOnlySpan<ulong>)_bits).SequenceEqual(mask._bits);
            return new HashSet<int>(other).SetEquals(this);
        }

        public bool Overlaps(IEnumerable<int> other) => other.Any(Contains);
        public bool IsSupersetOf(IEnumerable<int> other) => other.All(Contains);
        public bool IsSubsetOf(IEnumerable<int> other) => new HashSet<int>(other).IsSupersetOf(this);
        public bool IsProperSubsetOf(IEnumerable<int> other) => new HashSet<int>(other).IsProperSupersetOf(this);
        public bool IsProperSupersetOf(IEnumerable<int> other) => new HashSet<int>(other).IsProperSubsetOf(this);

        public IEnumerator<int> GetEnumerator()
        {
            for (int i = 0; i < WordCount; i++)
            {
                ulong word = _bits[i];
                while (word != 0)
                {
                    yield return i * 64 + BitOperations.TrailingZeroCount(word);
                    word &= word - 1;
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
