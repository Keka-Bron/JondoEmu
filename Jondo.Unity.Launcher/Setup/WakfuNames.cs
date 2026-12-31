using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The class of the Wakfu client that checks the names of characters, guilds and creatures knows which letters are vowels and which consonants up
    /// to ÿ, and refuses any other before it asks the server. It is written again in the launcher's folder with the Cyrillic ones besides, so that its
    /// rules (how many vowels together, one in each part...) hold for them too. The player's client is not touched.
    /// </summary>
    internal static class WakfuNames
    {
        // The signs only soften the letter before: with the vowels they part consonants, as they do when read.
        private const string Vowels = "аеёиоуыэюяіїєьъ", Consonants = "бвгґджзйклмнпрстўфхцчшщ";

        /// <summary>Past the last of those letters.</summary>
        private const int Letters = 0x500;

        private const byte Sipush = 0x11, Bipush = 0x10, Dup = 0x59, Castore = 0x55, NewArray = 0xbc, OfChar = 5, FullFrame = 255;

        /// <summary>A table of 256 numbers, which only that class has together with three questions of whether a letter is under 256.</summary>
        private static readonly byte[] Table = [Sipush, 1, 0, NewArray, 10], Under = [Sipush, 1, 0, 0xa1, 0, 5];

        /// <summary>The jar that goes before the client's classes; null if this client has nothing of the kind, for then it plays as it comes.</summary>
        public static string? For(string clientRoot, string folder)
        {
            string client = Path.Combine(clientRoot, "lib", "wakfu-client.jar");
            if (!File.Exists(client)) return null;
            try
            {
                var file = new FileInfo(client);
                string mark = Convert.ToHexStringLower(SHA256.HashData(BitConverter.GetBytes(file.Length).Concat(BitConverter.GetBytes(file.LastWriteTimeUtc.Ticks)).ToArray()))[..12];
                string jar = Path.Combine(Path.GetFullPath(folder), $"names-{mark}.jar");
                if (File.Exists(jar)) return jar;
                Directory.CreateDirectory(folder);
                string half = jar + "." + Environment.ProcessId;
                using (var source = ZipFile.OpenRead(client))
                using (var into = ZipFile.Open(half, ZipArchiveMode.Create))
                {
                    var entry = source.Entries.FirstOrDefault(entry => entry.Name.EndsWith(".class", StringComparison.Ordinal) && IsIt(Read(entry)))
                                ?? throw new InvalidDataException("the class that checks the names is not there.");
                    using var to = into.CreateEntry(entry.FullName).Open();
                    to.Write(WithCyrillic(Read(entry)));
                }
                File.Move(half, jar, true);
                return jar;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                Console.WriteLine($"[Launcher] Wakfu keeps its own rules of names: {problem.Message}");
                return null;
            }
        }

        private static byte[] Read(ZipArchiveEntry entry)
        {
            var bytes = new byte[entry.Length];
            using var stream = entry.Open();
            stream.ReadExactly(bytes);
            return bytes;
        }

        internal static bool IsIt(ReadOnlySpan<byte> code) => code.IndexOf(Table) >= 0 && code.Count(Under) == 3;

        /// <summary>The class with a longer table, and the letters at the end of its lists of vowels and of consonants.</summary>
        internal static byte[] WithCyrillic(byte[] from)
        {
            byte[] code = [.. from];
            // The method begins by making the table; before its code go the lengths of all that comes with it and of itself.
            int method = code.AsSpan().IndexOf(Table), whole = method - 12, own = method - 4;
            foreach (byte[] what in new[] { Table, Under })
                for (int at; (at = code.AsSpan().IndexOf(what)) >= 0;)
                    (code[at + 1], code[at + 2]) = (Letters >> 8, Letters & 255);

            // The first two lists it makes: the vowels, and the consonants.
            int vowels = ListFrom(code, method), consonants = ListFrom(code, vowels + 1);
            code = Longer(Longer(code, consonants, Consonants), vowels, Vowels);
            int more = code.Length - from.Length;
            Add(code, whole, more, 4);
            Add(code, own, more, 4);

            // Where its jumps land is counted from the first of them, which is further on now.
            int notes = method + (code[own + 2] << 8 | code[own + 3]) + 4;
            while (code[notes + 8] != FullFrame) notes += 6 + (code[notes + 4] << 8 | code[notes + 5]);
            Add(code, notes + 9, more, 2);
            return code;
        }

        private static int ListFrom(byte[] code, int from)
        {
            while (code[from] != Bipush || code[from + 2] != NewArray || code[from + 3] != OfChar) from++;
            return from;
        }

        private static byte[] Longer(byte[] code, int list, string letters)
        {
            int count = code[list + 1], end = list + 4;
            for (int each = 0; each < count; each++)
            {
                if (code[end] != Dup) throw new InvalidDataException("the lists of letters are of another shape.");
                end += 1 + Long(code, end + 1);
                end += Long(code, end) + 1;
            }
            code[list + 1] += (byte)letters.Length;
            return [.. code[..end], .. letters.SelectMany((letter, at) => new byte[] { Dup, Bipush, (byte)(count + at), Sipush, (byte)(letter >> 8), (byte)letter, Castore }), .. code[end..]];
        }

        /// <summary>How long the order is that puts a number there.</summary>
        private static int Long(byte[] code, int at) => code[at] switch { Bipush => 2, Sipush => 3, _ => 1 };

        private static void Add(byte[] code, int at, int more, int size)
        {
            for (int digit = at + size - 1; digit >= at; digit--, more >>= 8)
            {
                more += code[digit];
                code[digit] = (byte)more;
            }
        }
    }
}
