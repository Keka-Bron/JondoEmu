using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The fonts of Wakfu's titles and names have no Cyrillic, and the client draws nothing for a letter that is missing: whatever its language, a player
    /// called Щёголь would have no name. They are written again in the launcher's folder with the letters they lack, taken from others of the client's.
    /// </summary>
    internal static class WakfuFonts
    {
        private const string Fonts = "theme/fonts/", Kind = "fonts-*.jar";

        /// <summary>How the client's address of a font is put together: its folder, its name and the ending.</summary>
        private const string Address = "\u0001\u0001.ttf";

        /// <summary>Those that lack letters, and which has them: in bold where the font is as thick.</summary>
        private static readonly (string Font, string Other)[] Short = [("bagnard", "ibmplexsansb"), ("fondamento", "ibmplexsans")];

        /// <summary>The jar that goes before the client's classes; null if this client has nothing of the kind, for then it plays as it comes.</summary>
        public static string? For(string clientRoot, string folder)
        {
            string client = Path.Combine(clientRoot, "lib", "wakfu-client.jar"), looks = Path.Combine(clientRoot, "contents", "gui_jar", "gui.jar");
            if (!File.Exists(client) || !File.Exists(looks)) return null;
            try
            {
                string full = Path.GetFullPath(folder);
                // The class says where the jar is, so in another folder it is another.
                string name = $"fonts-{WakfuTexts.Mark(client, WakfuTexts.Mark(looks, full))}.jar", jar = Path.Combine(full, name);
                WakfuTexts.Once(full, Kind, name, zip => Write(client, looks, WakfuTexts.AddressOf(jar), zip));
                return jar;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or IndexOutOfRangeException)
            {
                // Titles without some letters are better than no game.
                Console.WriteLine($"[Launcher] Wakfu keeps its own fonts: {problem.Message}");
                return null;
            }
        }

        private static void Write(string client, string looks, string own, ZipArchive into)
        {
            using (var source = ZipFile.OpenRead(client))
            {
                byte[] address = Constant(Address), sign = Constant("AWT_FILE_FONT");
                var entry = source.Entries.FirstOrDefault(entry => entry.Name.EndsWith(".class", StringComparison.Ordinal) && Read(entry) is var bytes
                    && bytes.AsSpan().IndexOf(sign) >= 0 && bytes.AsSpan().IndexOf(address) >= 0) ?? throw new InvalidDataException("the class that opens them is not there.");
                byte[] from = Read(entry);
                int at = from.AsSpan().IndexOf(address);
                // Java reads up to the first «!/»: what follows, the client's whole address, is the name of the font in our jar.
                Put(into, entry.FullName, [.. from[..at], .. Constant(own + Address), .. from[(at + address.Length)..]]);
            }

            using var theirs = ZipFile.OpenRead(looks);
            byte[] Font(string name) => Read(theirs.GetEntry($"{Fonts}{name}.ttf") ?? throw new InvalidDataException($"{name} is not there."));
            foreach (var entry in theirs.Entries.Where(entry => entry.FullName.StartsWith(Fonts, StringComparison.Ordinal) && entry.Name.EndsWith(".ttf", StringComparison.Ordinal)))
            {
                string name = Path.GetFileNameWithoutExtension(entry.Name);
                string? other = Short.FirstOrDefault(each => each.Font == name).Other;
                Put(into, Theirs + entry.FullName, other == null ? Read(entry) : FontWithMore.Make(Read(entry), Font(other)));
            }
        }

        /// <summary>The address of the client's looks, as its settings have it.</summary>
        private const string Theirs = "jar:file:./contents/gui_jar/gui.jar!/";

        /// <summary>A text as a class file keeps it: its kind, its length and its letters.</summary>
        internal static byte[] Constant(string text) => [1, (byte)(text.Length >> 8), (byte)text.Length, .. Encoding.ASCII.GetBytes(text)];

        private static byte[] Read(ZipArchiveEntry entry)
        {
            var bytes = new byte[entry.Length];
            using var stream = entry.Open();
            stream.ReadExactly(bytes);
            return bytes;
        }

        private static void Put(ZipArchive into, string name, byte[] bytes)
        {
            using var to = into.CreateEntry(name, CompressionLevel.Fastest).Open();
            to.Write(bytes);
        }
    }
}
