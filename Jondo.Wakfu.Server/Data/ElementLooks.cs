using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// The states that the client can draw of what there is to use in the worlds. It has a still picture for each one it knows
/// (<c>1_AnimStatique_2</c> in <c>contents/animations/interactives</c>, by aeR.a) and draws nothing at all for the others.
/// </summary>
public sealed class ElementLooks
{
    private const string Still = "1_AnimStatique_";

    private readonly string _archive;
    private readonly Lazy<IReadOnlyDictionary<int, int>> _drawings;
    private readonly ConcurrentDictionary<int, IReadOnlyDictionary<short, string>> _stills = new();

    public ElementLooks(string clientFolder)
    {
        _archive = Path.Combine(clientFolder, "contents", "animations", "interactives", "interactives.jar");
        _drawings = new(() => GameTable.Open(clientFolder, TableId.ElementView).Rows(row =>
        {
            int id = row.Int();
            row.Short();
            return (Id: id, Drawing: row.Int());
        }).ToDictionary(view => view.Id, view => view.Drawing));
    }

    /// <summary>The number of the file of each drawing that something is made of.</summary>
    public IEnumerable<int> DrawingsOf(WorldElement element) => element.Views.Select(view => _drawings.Value.GetValueOrDefault(view)).Where(drawing => drawing != 0);

    /// <summary>
    /// Whether something is seen in a state, and not just as it is made: some of the gates have the bars down in all of
    /// their states, and only by not being there do they look open.
    /// </summary>
    public bool HasItsOwn(WorldElement element, short state) => DrawingsOf(element).Select(StillsOf)
        .Any(stills => stills.TryGetValue(state, out string? look) && look.Length > 0 && look != stills.GetValueOrDefault(element.State));

    /// <summary>What each state of a drawing is made of; empty when there is a state with nothing in it.</summary>
    public IReadOnlyDictionary<short, string> StillsOf(int drawing) => _stills.GetOrAdd(drawing, Read);

    private IReadOnlyDictionary<short, string> Read(int drawing)
    {
        if (!File.Exists(_archive))
            return new Dictionary<short, string>();
        using ZipArchive archive = ZipFile.OpenRead(_archive);
        if (archive.GetEntry($"{drawing}.anm") is not { } entry)
            return new Dictionary<short, string>();
        byte[] bytes = new byte[entry.Length];
        using (Stream stream = entry.Open())
            stream.ReadExactly(bytes);
        var file = new Drawing(bytes);
        Dictionary<short, string> stills = [];
        foreach (string name in file.Names.Where(name => name.StartsWith(Still, StringComparison.Ordinal)))
            if (short.TryParse(name.AsSpan(Still.Length), NumberStyles.None, CultureInfo.InvariantCulture, out short state))
                stills[state] = file.MakeOf(name);
        return stills;
    }

    /// <summary>One of the client's animation files (Dz): what it has in it, and what each thing is made of.</summary>
    private sealed class Drawing
    {
        private const int HasScale = 1, HasFiles = 2, HasColours = 4, HasRadius = 8, HasParts = 64, HasMore = 128, Named = 64;

        private readonly byte[] _bytes;
        private readonly Dictionary<ushort, string> _pictures = [];
        private int _at;

        public List<string> Names { get; } = [];

        public Drawing(byte[] bytes)
        {
            _bytes = bytes;
            _at = 1 + 2 + 1;                             // which kind of file, its check and how fast it goes
            int has = Byte();
            if ((has & HasScale) != 0)
                _at += 4;
            if ((has & HasRadius) != 0)
                _at += 4;
            if ((has & HasFiles) != 0)
                for (int left = Short(); left > 0; left--)
                    Text();
            if ((has & HasColours) != 0)
                _at += Byte() * 8;
            if ((has & HasParts) != 0)
                for (int left = Byte(); left > 0; left--)
                {
                    Text();
                    _at += 4;
                }

            if ((has & HasMore) != 0)
            {
                int more = Int();
                if ((more & 1) != 0)
                    _at += Short() * 5;
                if ((more & 2) != 0)
                    _at += 4 * 3;
            }

            for (int left = Short(); left > 0; left--)
            {
                Names.Add(Text());
                _at += 4 + 2;
            }

            if (Short() == 1)                            // the sheet with all its pictures
            {
                Text();
                _at += 4;
            }

            for (int left = Short(); left > 0; left--)
            {
                ushort id = Short();
                _pictures[id] = Convert.ToHexString(bytes, _at, 22);   // where on the sheet, how big and how far from its middle
                _at += 22;
            }
        }

        /// <summary>The pictures of something and how each one is placed, which is the same text for two that look the same.</summary>
        public string MakeOf(string name)
        {
            byte[] called = [.. Encoding.UTF8.GetBytes(name), 0];
            for (int found = _at; (found = _bytes.AsSpan(found).IndexOf(called) is >= 0 and var next ? found + next : -1) >= 0; found += called.Length)
                if (found >= 4 && _bytes[found - 4] is var kind and >= 1 and <= 4 && (_bytes[found - 1] & Named) != 0)
                {
                    _at = found + called.Length + 4 + 4;
                    int start = _at;
                    try
                    {
                        return Make(kind);
                    }
                    catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException)
                    {
                        return $"{start}";               // another way of writing it: it is not as any other
                    }
                }

            return name;                                 // it is in another file
        }

        private string Make(int kind)
        {
            const int oneThatActs = 1, one = 2, several = 3;
            string frames = kind is oneThatActs or one or several ? "" : string.Join(',', Many(Int));
            List<ushort> parts = kind is oneThatActs or one ? [Short()] : Many(Short);
            if (kind != one)
                Many(Short);                             // what it sets off
            int size = Byte(), count = Int();
            return parts.Count == 0 ? "" : $"{frames}:{string.Join(',', parts.Select(part => _pictures.GetValueOrDefault(part, $"{part}")))}:{Convert.ToHexString(_bytes, _at, size * count)}";
        }

        private List<T> Many<T>(Func<T> each) => [.. Enumerable.Range(0, Short()).Select(_ => each())];

        private byte Byte() => _bytes[_at++];

        private ushort Short() => BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan((_at += 2) - 2));

        private int Int() => BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan((_at += 4) - 4));

        private string Text()
        {
            int start = _at;
            while (_bytes[_at++] != 0)
            {
            }

            return Encoding.UTF8.GetString(_bytes, start, _at - 1 - start);
        }
    }
}
