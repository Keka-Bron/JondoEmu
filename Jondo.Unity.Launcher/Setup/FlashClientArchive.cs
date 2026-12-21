using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The 2.07 client from an archive the player downloaded: Ankama serves it no more, and the launcher neither
    /// hosts it nor fetches it by itself. Whatever archive it comes in, only the files of the known build are taken,
    /// each checked by its size and SHA-256, so a changed or added file never reaches the disk as part of it.
    /// </summary>
    internal static partial class FlashClient
    {
        /// <summary>The copy kept in the community's archive since 2017; the player downloads it in their browser.</summary>
        public const string ArchivePage = "https://www.mediafire.com/file/yckv5aghr799gy6/Release_2.7.6.rar";

        public const string ArchiveName = "Release_2.7.6.rar";

        /// <summary>One file of the build: where it goes in the client's folder, its size and its hash.</summary>
        internal readonly record struct KnownFile(string Path, long Size, string Sha256);

        private static IReadOnlyDictionary<string, KnownFile>? _known;

        /// <summary>Every file of the 2.07 client (build 2.7.6.62571), from the list built into the launcher.</summary>
        internal static IReadOnlyDictionary<string, KnownFile> Known => _known ??= ReadKnown();

        private static IReadOnlyDictionary<string, KnownFile> ReadKnown()
        {
            using var resource = typeof(FlashClient).Assembly.GetManifestResourceStream("JondoAssets.Flash207Client.txt.gz")
                                 ?? throw new InvalidOperationException("The list of the 2.07 client's files is missing.");
            using var text = new StreamReader(new GZipStream(resource, CompressionMode.Decompress));
            var known = new Dictionary<string, KnownFile>(StringComparer.OrdinalIgnoreCase);
            while (text.ReadLine() is { } line)
            {
                string[] parts = line.Split(' ', 3);
                if (parts.Length == 3) known[parts[2]] = new KnownFile(parts[2], long.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), parts[0]);
            }
            return known;
        }

        /// <summary>The bytes the client takes once unpacked.</summary>
        public static long ClientSize => Known.Values.Sum(f => f.Size);

        /// <summary>Opens the archive's page in the player's browser, where they download it themselves.</summary>
        public static void OpenArchivePage()
            => Process.Start(new ProcessStartInfo(ArchivePage) { UseShellExecute = true })?.Dispose();

        /// <summary>
        /// The archive in the player's downloads folder, if it is there: browsers save it as «Release_2.7.6.rar»,
        /// «Release 2.7.6.rar» or, downloaded again, «Release_2.7.6 (1).rar»; the newest one wins.
        /// </summary>
        public static string? DownloadedArchive()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (string folder in new[] { Path.Combine(home, "Downloads"), Path.Combine(home, "Descargas"), Path.Combine(home, "Téléchargements") })
            {
                if (!Directory.Exists(folder)) continue;
                string? archive = Directory.EnumerateFiles(folder, "*.rar")
                    .Where(f => IsArchiveName(Path.GetFileName(f)))
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (archive is not null) return archive;
            }
            return null;
        }

        /// <summary>Whether a file name is the archive's, however the browser saved it.</summary>
        internal static bool IsArchiveName(string name)
        {
            string plain = name.Replace('_', ' ').Trim();
            if (!plain.EndsWith(".rar", StringComparison.OrdinalIgnoreCase)) return false;
            plain = plain[..^4].Trim();
            int copy = plain.LastIndexOf(" (", StringComparison.Ordinal);
            if (copy > 0 && plain.EndsWith(')') && int.TryParse(plain[(copy + 2)..^1], out _)) plain = plain[..copy];
            return plain.Equals(Path.GetFileNameWithoutExtension(ArchiveName).Replace('_', ' '), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The client of the archive into <paramref name="folder"/>, which must not exist yet: unpacked beside it first
        /// and moved there only once every file of the build has come out right. Answers its <c>DofusInvoker.swf</c>.
        /// </summary>
        /// <exception cref="SetupException">The archive is not the 2.07 client, or lacks some of it.</exception>
        public static string Unpack(string archivePath, string folder, IProgress<Transfer>? progress, CancellationToken cancel,
                                    IReadOnlyDictionary<string, KnownFile>? build = null)
        {
            folder = Path.GetFullPath(folder);
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                throw new SetupException($"{folder} is not empty.");
            string staging = folder + ".jondo-part";
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            var known = build ?? Known;
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long total = known.Values.Sum(f => f.Size), written = 0;
            var buffer = new byte[1 << 20];
            try
            {
                using (var archive = ArchiveFactory.OpenArchive(archivePath))
                {
                    // Where the client is inside the archive: the folder of its game file, at whatever depth.
                    string root = Root(archive.Entries.Where(e => !e.IsDirectory).Select(e => Key(e.Key)))
                                  ?? throw new SetupException($"{Path.GetFileName(archivePath)} holds no {GameVersion.FlashContent}.");
                    // A solid archive only in its own order, once; any other entry by entry.
                    if (archive.IsSolid || archive.Type == ArchiveType.SevenZip)
                    {
                        using var reader = archive.ExtractAllEntries();
                        while (reader.MoveToNextEntry()) Take(reader.Entry, reader.OpenEntryStream);
                    }
                    else
                    {
                        foreach (var entry in archive.Entries) Take(entry, entry.OpenEntryStream);
                    }

                    void Take(IEntry entry, Func<Stream> open)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (entry.IsDirectory) return;
                        string key = Key(entry.Key);
                        if (!key.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return;
                        // Only a file of the build, by the list's own name: nothing else is written, wherever it says it goes.
                        if (!known.TryGetValue(key[root.Length..], out var file) || done.Contains(file.Path)) return;
                        string path = Path.Combine(staging, file.Path.Replace('/', Path.DirectorySeparatorChar));
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long size = 0;
                        using (var source = open())
                        using (var sink = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                        {
                            int read;
                            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                size += read;
                                if (size > file.Size) break;
                                hash.AppendData(buffer, 0, read);
                                sink.Write(buffer, 0, read);
                                progress?.Report(new Transfer(written + size, total, 0));
                            }
                        }
                        if (size != file.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                        {
                            File.Delete(path);
                            throw new SetupException($"{file.Path} in {Path.GetFileName(archivePath)} is not the 2.07 client's: the archive was changed.");
                        }
                        File.SetLastWriteTimeUtc(path, entry.LastModifiedTime?.ToUniversalTime() ?? DateTime.UtcNow);
                        done.Add(file.Path);
                        written += file.Size;
                    }
                }
                int missing = known.Count - done.Count;
                if (missing > 0)
                    throw new SetupException($"{Path.GetFileName(archivePath)} lacks {missing} of the 2.07 client's {known.Count} files, such as {known.Keys.First(k => !done.Contains(k))}.");
                if (Directory.Exists(folder)) Directory.Delete(folder);
                Directory.Move(staging, folder);
                progress?.Report(new Transfer(total, total, 0));
                return Path.Combine(folder, GameVersion.FlashContent);
            }
            catch
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
                throw;
            }
        }

        private static string Key(string? key) => (key ?? "").Replace('\\', '/').TrimStart('/');

        /// <summary>The prefix the client's files have in the archive: the shallowest folder holding its game file.</summary>
        internal static string? Root(IEnumerable<string> keys)
            => keys.Where(k => k.Equals(GameVersion.FlashContent, StringComparison.OrdinalIgnoreCase)
                               || k.EndsWith("/" + GameVersion.FlashContent, StringComparison.OrdinalIgnoreCase))
                   .OrderBy(k => k.Count(c => c == '/'))
                   .Select(k => k[..^GameVersion.FlashContent.Length])
                   .FirstOrDefault();
    }
}
