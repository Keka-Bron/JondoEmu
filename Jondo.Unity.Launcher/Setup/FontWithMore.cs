using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// A TrueType font with the letters it lacks taken from another. Its own are not touched, nor its measures: what it could already write looks the same.
    /// </summary>
    internal static class FontWithMore
    {
        public static byte[] Make(byte[] font, byte[] other)
        {
            Font own = new(font), more = new(other);
            int scale = own.UnitsPerEm / more.UnitsPerEm;
            if (scale < 1 || more.UnitsPerEm * scale != own.UnitsPerEm) throw new InvalidDataException("The two fonts measure in units that do not fit.");

            // The letters that are missing, and then the pieces they are made of (й is и and its mark).
            var letters = new SortedDictionary<int, int>(own.Letters);
            var numbers = new Dictionary<int, int>();
            var taken = new List<int>();
            int NumberOf(int glyph)
            {
                if (numbers.TryGetValue(glyph, out int number)) return number;
                taken.Add(glyph);
                return numbers[glyph] = own.Glyphs + taken.Count - 1;
            }
            foreach (var (letter, glyph) in more.Letters)
                if (!letters.ContainsKey(letter)) letters[letter] = NumberOf(glyph);
            var drawings = Enumerable.Range(0, own.Glyphs).Select(glyph => own.Drawing(glyph).ToArray()).ToList();
            for (int at = 0; at < taken.Count; at++) drawings.Add(Redrawn(more.Drawing(taken[at]), scale, NumberOf));
            if (drawings.Count > ushort.MaxValue) throw new InvalidDataException("Too many letters for one font.");

            using var shapes = new MemoryStream();
            var places = new Big();
            foreach (byte[] drawing in drawings)
            {
                places.Int((int)shapes.Length);
                shapes.Write(drawing);
                while (shapes.Length % 4 != 0) shapes.WriteByte(0);
            }
            places.Int((int)shapes.Length);

            var widths = new Big();
            for (int glyph = 0; glyph < own.Glyphs; glyph++) widths.Short(own.Width(glyph).Advance).Short(own.Width(glyph).Left);
            foreach (int glyph in taken) widths.Short(more.Width(glyph).Advance * scale).Short(more.Width(glyph).Left * scale);

            byte[] head = own.Table("head").ToArray(), across = own.Table("hhea").ToArray(), most = own.Table("maxp").ToArray(), names = own.Table("post")[..32].ToArray();
            BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(8), 0);
            BinaryPrimitives.WriteInt16BigEndian(head.AsSpan(50), 1);
            BinaryPrimitives.WriteUInt16BigEndian(across.AsSpan(34), (ushort)drawings.Count);
            BinaryPrimitives.WriteUInt16BigEndian(most.AsSpan(4), (ushort)drawings.Count);
            // The most points and outlines of a letter, and of one made of pieces, how many of these and how deep.
            foreach (int field in new[] { 6, 8, 10, 12, 28, 30 })
                BinaryPrimitives.WriteUInt16BigEndian(most.AsSpan(field), Math.Max(Font.Number(most, field), Font.Number(more.Table("maxp"), field)));
            // No names for the letters: there would have to be one for each.
            BinaryPrimitives.WriteInt32BigEndian(names, 0x00030000);

            var tables = own.Names.Where(name => name is not "FFTM").ToDictionary(name => name, name => own.Table(name).ToArray());
            (tables["head"], tables["hhea"], tables["maxp"], tables["post"]) = (head, across, most, names);
            (tables["glyf"], tables["loca"], tables["hmtx"], tables["cmap"]) = (shapes.ToArray(), places.ToArray(), widths.ToArray(), Letters(letters));
            return Written(tables);
        }

        /// <summary>A letter without the instructions that only make sense in its own font, at the size of the new one.</summary>
        private static byte[] Redrawn(ReadOnlySpan<byte> from, int scale, Func<int, int> numberOf)
        {
            if (from.Length == 0) return [];
            var to = new Big();
            int outlines = Signed(from, 0);
            to.Short(outlines);
            for (int side = 0; side < 4; side++) to.Short(Signed(from, 2 + 2 * side) * scale);
            int at = 10;
            if (outlines < 0)
            {
                const int words = 1, places = 2, oneScale = 8, more = 32, twoScales = 64, fourScales = 128, instructions = 256;
                for (int kind = more; (kind & more) != 0;)
                {
                    kind = Font.Number(from, at);
                    int piece = Font.Number(from, at + 2);
                    at += 4;
                    if ((kind & places) == 0) throw new InvalidDataException("A letter whose pieces are joined by their points.");
                    int x, y;
                    if ((kind & words) != 0) (x, y, at) = (Signed(from, at), Signed(from, at + 2), at + 4);
                    else (x, y, at) = ((sbyte)from[at], (sbyte)from[at + 1], at + 2);
                    to.Short((kind | words) & ~instructions).Short(numberOf(piece)).Short(x * scale).Short(y * scale);
                    int left = (kind & oneScale) != 0 ? 2 : (kind & twoScales) != 0 ? 4 : (kind & fourScales) != 0 ? 8 : 0;
                    to.Raw(from.Slice(at, left));
                    at += left;
                }
                return to.ToArray();
            }

            int points = outlines == 0 ? 0 : Font.Number(from, at + 2 * (outlines - 1)) + 1;
            to.Raw(from.Slice(at, 2 * outlines)).Short(0);
            at += 2 * outlines;
            at += 2 + Font.Number(from, at);
            const int onCurve = 1, shortX = 2, shortY = 4, repeats = 8, sameX = 16, sameY = 32;
            var kinds = new List<byte>(points);
            while (kinds.Count < points)
            {
                byte kind = from[at++];
                for (int times = (kind & repeats) != 0 ? from[at++] + 1 : 1; times > 0; times--) kinds.Add(kind);
            }
            foreach (byte kind in kinds) to.Byte((byte)(kind & (onCurve | 64)));
            foreach (var (small, same) in new[] { (shortX, sameX), (shortY, sameY) })
                foreach (byte kind in kinds)
                {
                    int step = 0;
                    if ((kind & small) != 0) step = (kind & same) != 0 ? from[at++] : -from[at++];
                    else if ((kind & same) == 0) (step, at) = (Signed(from, at), at + 2);
                    to.Short(step * scale);
                }
            return to.ToArray();
        }

        /// <summary>Which drawing each letter has, as Windows and Unicode ask for it.</summary>
        private static byte[] Letters(SortedDictionary<int, int> letters)
        {
            var runs = new List<(int From, int To, int Glyph)>();
            foreach (var (letter, glyph) in letters)
                if (runs.Count > 0 && runs[^1] is var last && letter == last.To + 1 && glyph == last.Glyph + letter - last.From) runs[^1] = last with { To = letter };
                else runs.Add((letter, letter, glyph));
            runs.Add((0xFFFF, 0xFFFF, 0x10000));
            int power = (int)Math.Log2(runs.Count), search = 2 << power;
            var list = new Big().Short(4).Short(16 + 8 * runs.Count).Short(0).Short(2 * runs.Count).Short(search).Short(power).Short(2 * runs.Count - search);
            foreach (var run in runs) list.Short(run.To);
            list.Short(0);
            foreach (var run in runs) list.Short(run.From);
            foreach (var run in runs) list.Short(run.Glyph - run.From);
            foreach (var _ in runs) list.Short(0);
            return new Big().Short(0).Short(2).Short(0).Short(3).Int(20).Short(3).Short(1).Int(20).Raw(list.ToArray()).ToArray();
        }

        private static byte[] Written(Dictionary<string, byte[]> tables)
        {
            var sorted = tables.OrderBy(table => table.Key, StringComparer.Ordinal).ToList();
            int power = (int)Math.Log2(sorted.Count), search = 16 << power, place = 12 + 16 * sorted.Count;
            var file = new Big().Int(0x00010000).Short(sorted.Count).Short(search).Short(power).Short(16 * sorted.Count - search);
            foreach (var (name, bytes) in sorted)
            {
                file.Raw(Encoding.ASCII.GetBytes(name)).Int((int)Sum(bytes)).Int(place).Int(bytes.Length);
                place += (bytes.Length + 3) & ~3;
            }
            foreach (var (_, bytes) in sorted) file.Raw(bytes).Raw(new byte[-bytes.Length & 3]);
            byte[] all = file.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(all.AsSpan(new Font(all).Start("head") + 8), 0xB1B0AFBA - Sum(all));
            return all;
        }

        private static uint Sum(byte[] bytes)
        {
            uint sum = 0;
            for (int at = 0; at < bytes.Length; at++) sum += (uint)bytes[at] << (24 - 8 * (at % 4));
            return sum;
        }

        private static int Signed(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt16BigEndian(bytes[at..]);

        /// <summary>Writes numbers the way fonts keep them.</summary>
        private sealed class Big
        {
            private readonly MemoryStream _bytes = new();

            public Big Byte(byte value) { _bytes.WriteByte(value); return this; }
            public Big Short(int value) { _bytes.WriteByte((byte)(value >> 8)); return Byte((byte)value); }
            public Big Int(int value) => Short(value >> 16).Short(value);
            public Big Raw(ReadOnlySpan<byte> bytes) { _bytes.Write(bytes); return this; }
            public byte[] ToArray() => _bytes.ToArray();
        }

        /// <summary>What is read of a font.</summary>
        internal sealed class Font
        {
            private readonly byte[] _bytes;
            private readonly Dictionary<string, (int At, int Length)> _tables = [];
            private readonly bool _long;
            private readonly int _widths;

            public Font(byte[] bytes)
            {
                _bytes = bytes;
                if (bytes.Length < 12 || BinaryPrimitives.ReadInt32BigEndian(bytes) != 0x00010000) throw new InvalidDataException("Not a TrueType font.");
                for (int table = 0; table < Number(bytes, 4); table++)
                {
                    var entry = bytes.AsSpan(12 + 16 * table, 16);
                    _tables[Encoding.ASCII.GetString(entry[..4])] = (BinaryPrimitives.ReadInt32BigEndian(entry[8..]), BinaryPrimitives.ReadInt32BigEndian(entry[12..]));
                }
                UnitsPerEm = Number(Table("head"), 18);
                _long = Number(Table("head"), 50) != 0;
                Glyphs = Number(Table("maxp"), 4);
                _widths = Number(Table("hhea"), 34);
                Letters = Read();
            }

            public int UnitsPerEm { get; }
            public int Glyphs { get; }
            public SortedDictionary<int, int> Letters { get; }
            public IEnumerable<string> Names => _tables.Keys;

            public static ushort Number(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt16BigEndian(bytes[at..]);
            public int Start(string name) => _tables[name].At;
            public ReadOnlySpan<byte> Table(string name) => _bytes.AsSpan(_tables[name].At, _tables[name].Length);

            public ReadOnlySpan<byte> Drawing(int glyph)
            {
                var places = Table("loca");
                int Place(ReadOnlySpan<byte> all, int which) => _long ? BinaryPrimitives.ReadInt32BigEndian(all[(4 * which)..]) : 2 * Number(all, 2 * which);
                return Table("glyf")[Place(places, glyph)..Place(places, glyph + 1)];
            }

            /// <summary>The last width is that of all those that follow.</summary>
            public (int Advance, int Left) Width(int glyph)
            {
                var all = Table("hmtx");
                return glyph < _widths ? (Number(all, 4 * glyph), Signed(all, 4 * glyph + 2)) : (Number(all, 4 * _widths - 4), Signed(all, 4 * _widths + 2 * (glyph - _widths)));
            }

            private SortedDictionary<int, int> Read()
            {
                var letters = new SortedDictionary<int, int>();
                var all = Table("cmap");
                for (int list = 0; list < Number(all, 2); list++)
                {
                    if ((Number(all, 4 + 8 * list), Number(all, 6 + 8 * list)) is not ((0, 3) or (3, 1))) continue;
                    var from = all[BinaryPrimitives.ReadInt32BigEndian(all[(8 + 8 * list)..])..];
                    if (Number(from, 0) != 4) continue;
                    int runs = Number(from, 6);
                    for (int run = 0; run < runs; run += 2)
                    {
                        int last = Number(from, 14 + run), first = Number(from, 16 + runs + run), step = Number(from, 16 + 2 * runs + run), at = 16 + 3 * runs + run, jump = Number(from, at);
                        for (int letter = first; letter <= last && letter < 0xFFFF; letter++)
                        {
                            int glyph = jump == 0 ? letter + step : Number(from, at + jump + 2 * (letter - first));
                            if (jump != 0 && glyph != 0) glyph += step;
                            if ((glyph & 0xFFFF) != 0) letters[letter] = glyph & 0xFFFF;
                        }
                    }
                    break;
                }
                return letters;
            }
        }
    }
}
