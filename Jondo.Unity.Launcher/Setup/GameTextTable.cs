using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The Dofus 3 client in a language it has no text table for. Its English table is read, our texts are put
    /// over it and the result is written outside the client's folder; the client is started in English and
    /// JondoFix (<c>GameTexts.cs</c>) gives it that table instead. What we have not translated stays in English.
    /// </summary>
    /// <remarks>
    /// Our texts are <c>content/i18n/{code}/dofus3/*.tsv</c>, inside the launcher: a line is the client's key
    /// (a number, a name such as <c>ui.common.yes</c>, or <c>#</c> and the hash the client keeps when nobody
    /// knows the name), the <see cref="Mark"/> of the English text it translates, and the translation. The mark
    /// is what makes one set of files good for every version: a key whose English changed is left in English.
    /// </remarks>
    internal static class GameTextTable
    {
        internal const string LanguageVariable = "JONDO_GAME_LANGUAGE", TableVariable = "JONDO_GAME_TEXTS";
        internal const string Base = "en";
        private const string Resources = "JondoAssets.i18n.";
        private const int Header = 7;

        internal readonly record struct Line(string Key, uint Mark, string Text);

        /// <summary>The languages there are texts of ours for.</summary>
        internal static readonly IReadOnlyList<string> Languages = Assembly.GetExecutingAssembly().GetManifestResourceNames()
            .Where(name => name.StartsWith(Resources, StringComparison.Ordinal))
            .Select(name => name[Resources.Length..].Split('.')[0]).Distinct().OrderBy(code => code, StringComparer.Ordinal).ToArray();

        /// <summary>Those a client can be played in besides its own: with an English table and no table of that language.</summary>
        internal static IEnumerable<string> For(string packsFolder)
            => File.Exists(PathOf(packsFolder, Base)) ? Languages.Where(code => !File.Exists(PathOf(packsFolder, code))) : [];

        /// <summary>
        /// Readies the start of a client in <paramref name="language"/> and answers the code to give the client,
        /// which is the same one unless the language is ours.
        /// </summary>
        internal static string Prepare(ProcessStartInfo start, string packsFolder, string language, string cache)
        {
            start.Environment.Remove(LanguageVariable);
            start.Environment.Remove(TableVariable);
            if (File.Exists(PathOf(packsFolder, language)) || !Languages.Contains(language)) return language;
            try
            {
                start.Environment[TableVariable] = Build(packsFolder, language, cache);
                start.Environment[LanguageVariable] = language;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Console.WriteLine($"[Launcher] The game's texts in «{language}» could not be prepared, it starts in English: {ex.Message}");
            }
            return Base;
        }

        /// <summary>The table of a client and a language, written once for each version of the client's table and of ours.</summary>
        internal static string Build(string packsFolder, string language, string cache)
        {
            var english = new FileInfo(PathOf(packsFolder, Base));
            string own = $"{language}-{Short(english.FullName.ToLowerInvariant())}-";
            string path = Path.Combine(cache, own + Short($"{english.Length} {english.LastWriteTimeUtc.Ticks} {Assembly.GetExecutingAssembly().ManifestModule.ModuleVersionId}") + ".bin");
            if (File.Exists(path)) return path;

            Directory.CreateDirectory(cache);
            string unfinished = path + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(unfinished, Merge(File.ReadAllBytes(english.FullName), Lines(language)));
            File.Move(unfinished, path, overwrite: true);
            foreach (string old in Directory.EnumerateFiles(cache, own + "*").Where(file => file != path))
                try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a client has it open */ }
            return path;
        }

        /// <summary>The client's table with the lines that translate what it says, in the client's own format (see ClientText).</summary>
        internal static byte[] Merge(byte[] table, IEnumerable<Line> lines, Action<Line, string>? put = null)
        {
            // Two indexes, one by number and one by the hash of a name; each entry ends in where its text is.
            int numbers = Count(table, Header - 4), names = Header + numbers * 8;
            int named = Count(table, names), first = names + 4;
            if (first + (long)named * 12 > table.Length) throw new InvalidDataException("the client's text table is cut short");

            var at = new Dictionary<ulong, int>(numbers + named);
            var byName = new Dictionary<ulong, int>(named);
            for (int i = 0; i < numbers; i++) at[BinaryPrimitives.ReadUInt32LittleEndian(table.AsSpan(Header + i * 8))] = Header + i * 8 + 4;
            for (int i = 0; i < named; i++) byName[BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(first + i * 12))] = first + i * 12 + 8;

            using var merged = new MemoryStream(table.Length + table.Length / 4);
            merged.Write(table);
            var written = new Dictionary<string, int>();
            foreach (var line in lines)
            {
                int entry;
                if (char.IsAsciiDigit(line.Key[0]) ? !at.TryGetValue(ulong.Parse(line.Key), out entry)
                    : !byName.TryGetValue(line.Key[0] == '#' ? Convert.ToUInt64(line.Key[1..], 16) : Hash(line.Key), out entry)) continue;
                string english = TextAt(table, BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(entry)));
                if (Mark(english) != line.Mark) continue;
                put?.Invoke(line, english);
                if (!written.TryGetValue(line.Text, out int where))
                {
                    written[line.Text] = where = (int)merged.Position;
                    byte[] text = Encoding.UTF8.GetBytes(line.Text);
                    uint left = (uint)text.Length;
                    for (; left > 127; left >>= 7) merged.WriteByte((byte)(left | 128));
                    merged.WriteByte((byte)left);
                    merged.Write(text);
                }
                BinaryPrimitives.WriteInt32LittleEndian(merged.GetBuffer().AsSpan(entry), where);
            }
            return merged.ToArray();
        }

        internal static IEnumerable<Line> Lines(string language)
        {
            var assembly = Assembly.GetExecutingAssembly();
            foreach (string name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(Resources + language + ".", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!, Encoding.UTF8);
                while (reader.ReadLine() is { } line)
                    if (line.Length > 0) yield return Read(line);
            }
        }

        internal static Line Read(string line)
        {
            string[] parts = line.Split('\t');
            if (parts.Length != 3) throw new InvalidDataException($"a line of our texts has {parts.Length} parts: {line}");
            var text = new StringBuilder(parts[2].Length);
            for (int i = 0; i < parts[2].Length; i++)
                text.Append(parts[2][i] != '\\' ? parts[2][i] : parts[2][++i] switch { 'n' => '\n', 'r' => '\r', 't' => '\t', var other => other });
            return new Line(parts[0], Convert.ToUInt32(parts[1], 16), text.ToString());
        }

        /// <summary>What stands in our files for the English text a line translates.</summary>
        internal static uint Mark(string english)
        {
            ulong hash = Hash(english);
            return (uint)(hash >> 32) ^ (uint)hash;
        }

        /// <summary>The client's own hash of a name: FNV-1a over its UTF-16 letters.</summary>
        internal static ulong Hash(string text)
        {
            ulong hash = 14695981039346656037;
            foreach (char letter in text) hash = (hash ^ letter) * 0x100000001B3;
            return hash;
        }

        private static string PathOf(string packsFolder, string code) => Path.Combine(packsFolder, code + ".bin");

        private static int Count(byte[] table, int at)
        {
            int count = at + 4 <= table.Length ? BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(at)) : -1;
            return count >= 0 && at + 4 + (long)count * 8 <= table.Length ? count : throw new InvalidDataException("not a text table of the client");
        }

        private static string TextAt(byte[] table, int at)
        {
            int length = 0;
            for (int shift = 0; ; shift += 7)
            {
                byte part = table[at++];
                length |= (part & 127) << shift;
                if (part < 128) return Encoding.UTF8.GetString(table, at, length);
            }
        }

        private static string Short(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 6).ToLowerInvariant();
    }
}
