using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// Plays the 2.07 Flash client with no AIR installed: a folder of the launcher's own holds a captive AIR runtime
    /// and the client's files, linked from the player's copy, which is never written to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The runtime is HARMAN's AIR packaged around the client's <c>DofusInvoker.swf</c> (<c>adt -target bundle</c>):
    /// <c>Dofus.exe</c>, the <c>Adobe AIR</c> folder and an application descriptor of the emulator's own. It holds
    /// nothing of Ankama's, and it comes from a release of the emulator's repository, the same for every player.
    /// </para>
    /// <para>
    /// Everything else in the folder is the player's client: its folders are linked (junctions on Windows), its few
    /// loose files copied, and its <c>config.xml</c> written anew with the server and the language the launcher has.
    /// </para>
    /// </remarks>
    internal static partial class FlashClient
    {
        /// <summary>The release of the repository that carries the runtime, kept apart from the emulator's own.</summary>
        public const string RuntimeTag = "dofus-2.07-runtime";
        public const string RuntimeAsset = "dofus207-air-win64.zip";
        private const long RuntimeSize = 7985695;
        private const string RuntimeSha256 = "1d682f2503f57e5a06467ab0a9598cdd950ac104cb227732900ec35b80413270";

        /// <summary>What the runtime brings; never linked from the client nor removed when it changes.</summary>
        private static readonly HashSet<string> Runtime = new(StringComparer.OrdinalIgnoreCase)
        {
            "Dofus.exe", "Adobe AIR", "META-INF", "mimetype",
        };

        /// <summary>The client's own start, which needs an installed AIR, and its settings, which are written here.</summary>
        private static readonly HashSet<string> Left = new(StringComparer.OrdinalIgnoreCase)
        {
            "DofusMod.exe", "config.xml",
        };

        /// <summary>The 2.x login port the server listens on for it (Dofus2Settings.AuthPort).</summary>
        public const int LoginPort = 444;

        /// <summary>Only the Windows runtime is packaged for now.</summary>
        public static bool RunsHere => OperatingSystem.IsWindows() && Environment.Is64BitOperatingSystem;

        /// <summary>The launcher's folder for it, inside the emulator's.</summary>
        public static string Folder => Path.Combine(VersionSetup.LayoutOf(GameVersion.Stable).Root, "Dofus " + GameVersion.Flash.Client);

        public static string Executable => Path.Combine(Folder, "Dofus.exe");

        public static bool RuntimeThere => RuntimeIn(Folder);

        internal static bool RuntimeIn(string folder)
            => File.Exists(Path.Combine(folder, "Dofus.exe")) && Directory.Exists(Path.Combine(folder, "Adobe AIR"))
               && File.Exists(Path.Combine(folder, "META-INF", "AIR", "application.xml"));

        /// <summary>The runtime from the repository's release into <see cref="Folder"/>, checked against its known hash.</summary>
        public static async Task DownloadRuntimeAsync(SetupStep step, CancellationToken cancel, Action<DownloadRetry>? retrying = null)
        {
            var state = Program.Installation?.Load() ?? new InstallState();
            string repository = state.Repository.Length > 0 && ReleaseFeed.IsGitHubRepository(state.Repository)
                ? state.Repository
                : ReleaseFeed.IsGitHubRepository(ReleaseFeed.DefaultRepository) ? ReleaseFeed.DefaultRepository
                : ReleaseFeed.OfficialRepository;
            string url = $"https://github.com/{repository}/releases/download/{RuntimeTag}/{RuntimeAsset}";
            string downloads = Path.Combine(Folder, ".download");
            Directory.CreateDirectory(downloads);
            string zip = Path.Combine(downloads, RuntimeAsset);
            try
            {
                await Downloader.DownloadAsync(url, zip, RuntimeSize, RuntimeSha256,
                    new Progress<Transfer>(t => step.Report(0.9 * t.Fraction, $"{RuntimeAsset} · {Format.Bytes(t.Done)} / {Format.Bytes(t.Total)}")), cancel, retrying: retrying);
                await Task.Run(() => ArchiveExtractor.Extract(zip, Folder, ArchiveExtractor.CommonRoot(zip), null, cancel), cancel);
            }
            finally
            {
                if (Directory.Exists(downloads)) Directory.Delete(downloads, recursive: true);
            }
            if (!RuntimeThere) throw new SetupException($"{RuntimeAsset} did not bring the AIR runtime.");
        }

        /// <summary>
        /// The folder made ready to play the client whose <c>DofusInvoker.swf</c> that is: its files there, and its
        /// settings pointing at <paramref name="host"/> in <paramref name="language"/>. Answers the executable to start.
        /// </summary>
        public static string Prepare(string clientContent, string language, string host, string? into = null)
        {
            string folder = into ?? Folder;
            if (!RuntimeIn(folder)) throw new InvalidOperationException("The AIR runtime of the 2.07 client is missing.");
            string client = Path.GetDirectoryName(Path.GetFullPath(clientContent))!;
            var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in Directory.EnumerateFileSystemEntries(client))
            {
                string name = Path.GetFileName(entry);
                if (Runtime.Contains(name) || Left.Contains(name)) continue;
                wanted.Add(name);
                string here = Path.Combine(folder, name);
                if (Directory.Exists(entry)) Link(here, entry);
                else if (!name.Equals("DofusInvoker.swf", StringComparison.OrdinalIgnoreCase) || !CorrectedProgram(entry, here)) CopyIfOther(entry, here);
            }
            // What an earlier client left that this one does not have.
            foreach (string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                string name = Path.GetFileName(entry);
                if (Runtime.Contains(name) || Left.Contains(name) || wanted.Contains(name) || name.StartsWith('.')) continue;
                if (Directory.Exists(entry))
                {
                    // A link goes alone; a real folder there is not the launcher's to empty.
                    if (new DirectoryInfo(entry).LinkTarget != null) Directory.Delete(entry);
                }
                else File.Delete(entry);
            }
            string settings = Path.Combine(client, "config.xml");
            string configured = Configured(File.ReadAllText(settings), host, LoginPort, language);
            if (CorrectedTexts(client, folder, language)) configured = Entry(configured, "data.path.i18n.list", "[config.root.path].texts/data.meta");
            File.WriteAllText(Path.Combine(folder, "config.xml"), configured);
            return Path.Combine(folder, "Dofus.exe");
        }

        /// <summary>
        /// The client's program with one fault of its own put right. The box a window draws a character in asks for a
        /// direction through a step that refuses it while the character has no animation yet, so any pose but the
        /// standing one is never drawn: the level-up window came without its portrait. The direction is set directly
        /// instead, as the standing pose does, in the same room.
        /// </summary>
        /// <returns>False when the program is not the one known, and it goes as it came.</returns>
        internal static bool CorrectedProgram(string from, string to)
        {
            byte[] packed = File.ReadAllBytes(from);
            // "CWS": the first eight bytes as they are and the rest deflated.
            if (packed.Length < 8 || packed[0] != 'C' || packed[1] != 'W' || packed[2] != 'S') return false;
            using var body = new MemoryStream();
            using (var inflate = new ZLibStream(new MemoryStream(packed, 8, packed.Length - 8), CompressionMode.Decompress)) inflate.CopyTo(body);
            byte[] program = body.ToArray();
            int at = program.AsSpan().IndexOf(DirectionByStep);
            if (at < 0 || program.AsSpan(at + 1).IndexOf(DirectionByStep) >= 0) return false;
            // 0x02 does nothing: it fills what the shorter call leaves.
            program.AsSpan(at, DirectionByStep.Length).Fill(0x02);
            DirectionAtOnce.CopyTo(program.AsSpan(at));
            using var corrected = new MemoryStream();
            corrected.Write(packed, 0, 8);
            using (var deflate = new ZLibStream(corrected, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(program);
            corrected.Write(Seal(corrected.ToArray()));
            byte[] made = corrected.ToArray();
            // A client already playing from there keeps its file.
            if (!File.Exists(to) || !File.ReadAllBytes(to).AsSpan().SequenceEqual(made)) File.WriteAllBytes(to, made);
            return true;
        }

        /// <summary>
        /// What the client's program ends with: the MD5 of everything before it in hexadecimal, each letter crossed
        /// with <see cref="SealKey"/>, and its length in one byte. Once in the world the client works it out again,
        /// and when it does not match it turns the mouse off for the whole window some seconds later.
        /// </summary>
        internal static byte[] Seal(ReadOnlySpan<byte> program)
        {
            string sum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(program)).ToLowerInvariant();
            var seal = new byte[sum.Length + 1];
            // The client goes round the key without its last letter.
            for (int i = 0; i < sum.Length; i++) seal[i] = (byte)(sum[i] ^ SealKey[i % (SealKey.Length - 1)]);
            seal[^1] = (byte)sum.Length;
            return seal;
        }

        private static ReadOnlySpan<byte> SealKey => "A bas les kanigrou !"u8;

        /// <summary><c>steps.addStep(new SetDirectionStep(TiphonSprite(_entity), _direction))</c> in <c>EntityDisplayer</c>.</summary>
        internal static ReadOnlySpan<byte> DirectionByStep =>
        [
            0xD3, 0x5D, 0xFF, 0x23, 0x5D, 0x27, 0xD0, 0x66, 0xD6, 0x14, 0x46, 0x27, 0x01, 0xD0, 0x66, 0xD8, 0x14,
            0x4A, 0xFF, 0x23, 0x02, 0x4F, 0xB8, 0x24, 0x01,
        ];

        /// <summary><c>TiphonSprite(_entity).setDirection(_direction)</c>, with that program's own names.</summary>
        internal static ReadOnlySpan<byte> DirectionAtOnce =>
        [
            0x5D, 0x27, 0xD0, 0x66, 0xD6, 0x14, 0x46, 0x27, 0x01, 0xD0, 0x66, 0xD8, 0x14, 0x4F, 0x84, 0x16, 0x01,
        ];

        /// <summary>
        /// The client's texts with the faults they came with put right, in a copy beside the links: the title of the
        /// Spanish tutorial window says "Turorial", and in every language but French each text that was still to be
        /// translated (one in eight of the Russian ones) is the English one behind a "[!]" for the translators.
        /// </summary>
        /// <returns>False when there is nothing to correct and the client reads its own.</returns>
        private static bool CorrectedTexts(string client, string folder, string language)
        {
            string name = $"i18n_{language}.d2i";
            string from = Path.Combine(client, "data", "i18n", name), list = Path.Combine(client, "data", "i18n", "data.meta");
            if (!File.Exists(from) || !File.Exists(list)) return false;
            byte[] texts = File.ReadAllBytes(from);
            // Every text goes behind its length in two bytes; the same length keeps the file's index right.
            ReadOnlySpan<byte> wrong = "\0\bTurorial"u8, right = "\0\bTutorial"u8;
            int at = language == "es" ? texts.AsSpan().IndexOf(wrong) : -1;
            if (at >= 0) right.CopyTo(texts.AsSpan(at));
            if (!WithoutMarks(texts) && at < 0) return false;
            string corrected = Path.Combine(folder, ".texts");
            Directory.CreateDirectory(corrected);
            // A client already playing keeps its texts open: the same ones are not written again.
            string copy = Path.Combine(corrected, name);
            if (!File.Exists(copy) || !File.ReadAllBytes(copy).AsSpan().SequenceEqual(texts)) File.WriteAllBytes(copy, texts);
            File.Copy(list, Path.Combine(corrected, "data.meta"), overwrite: true);
            return true;
        }

        /// <summary>
        /// Takes the "[!]" off the texts of an i18n file, in place. The file ends with an index, (number, offset) pairs
        /// and then (key, offset) ones, and each offset is that of a text behind its length in two bytes: the new
        /// length goes over the end of the mark, the offset moves to it, and nothing else changes place.
        /// </summary>
        /// <returns>False when no text had it, or that is not an i18n file.</returns>
        internal static bool WithoutMarks(byte[] texts)
        {
            if (texts.Length < 8) return false;
            int index = BinaryPrimitives.ReadInt32BigEndian(texts);
            if (index < 4 || index > texts.Length - 4) return false;
            int numbered = BinaryPrimitives.ReadInt32BigEndian(texts.AsSpan(index)), at = index + 4;
            if (numbered < 0 || numbered % 8 != 0 || numbered > texts.Length - at) return false;
            // The same text may be in the index by its number and by its key.
            var moved = new Dictionary<int, int>();
            void Unmark(int entry)
            {
                int text = BinaryPrimitives.ReadInt32BigEndian(texts.AsSpan(entry));
                if (!moved.TryGetValue(text, out int now))
                {
                    if (text < 4 || text > index - 2) return;
                    int length = BinaryPrimitives.ReadUInt16BigEndian(texts.AsSpan(text));
                    if (text + 2 + length > index) return;
                    var words = texts.AsSpan(text + 2, length);
                    if (!words.StartsWith("[!]"u8)) return;
                    int mark = words.Length > 3 && words[3] == ' ' ? 4 : 3;
                    now = moved[text] = text + mark;
                    BinaryPrimitives.WriteUInt16BigEndian(texts.AsSpan(now), (ushort)(length - mark));
                }
                BinaryPrimitives.WriteInt32BigEndian(texts.AsSpan(entry), now);
            }
            for (int end = at + numbered; at < end; at += 8) Unmark(at + 4);
            while (at <= texts.Length - 2)
            {
                at += 2 + BinaryPrimitives.ReadUInt16BigEndian(texts.AsSpan(at));
                if (at > texts.Length - 4) break;
                Unmark(at);
                at += 4;
            }
            return moved.Count > 0;
        }

        /// <summary>The client's settings with the server and language set; everything else as it came.</summary>
        internal static string Configured(string xml, string host, int port, string language)
        {
            xml = Entry(xml, "connection.host", host);
            xml = Entry(xml, "connection.port", port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return Entry(xml, "lang.current", language);
        }

        private static string Entry(string xml, string key, string value)
        {
            var entry = new Regex($"(<entry key=\"{Regex.Escape(key)}\">)[^<]*(</entry>)");
            string escaped = System.Security.SecurityElement.Escape(value) ?? "";
            return entry.IsMatch(xml) ? entry.Replace(xml, m => m.Groups[1].Value + escaped + m.Groups[2].Value, 1)
                                      : xml.Replace("</config>", $"\t<entry key=\"{key}\">{escaped}</entry>\n</config>");
        }

        internal static void CopyIfOther(string from, string to)
        {
            if (!Same(from, to)) File.Copy(from, to, overwrite: true);
        }

        private static bool Same(string from, string to)
        {
            if (!File.Exists(to)) return false;
            var a = new FileInfo(from);
            var b = new FileInfo(to);
            return a.Length == b.Length && a.LastWriteTimeUtc == b.LastWriteTimeUtc;
        }

        /// <summary>A link to the client's folder, made again when it points elsewhere.</summary>
        internal static void Link(string link, string target)
        {
            if (Directory.Exists(link) || File.Exists(link))
            {
                var info = new DirectoryInfo(link);
                string? now = info.LinkTarget;
                if (now != null && Path.GetFullPath(now).TrimEnd('\\', '/').Equals(Path.GetFullPath(target).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
                    return;
                // Only a link is taken away: a folder of files there is left and the client plays with it.
                if (now == null) return;
                Directory.Delete(link);
            }
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateSymbolicLink(link, target);
                return;
            }
            // A junction needs no rights a symbolic link would.
            var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add("/c");
            start.ArgumentList.Add("mklink");
            start.ArgumentList.Add("/J");
            start.ArgumentList.Add(link);
            start.ArgumentList.Add(target);
            using var mklink = Process.Start(start) ?? throw new IOException("mklink did not start.");
            string error = mklink.StandardError.ReadToEnd();
            mklink.WaitForExit();
            if (mklink.ExitCode != 0 || !Directory.Exists(link))
                throw new IOException($"The link {link} could not be made: {error.Trim()}");
        }

        /// <summary>Starts the client from its folder.</summary>
        /// <param name="ticket">The launcher's session token: the client logs in with it (its own -ticket=), no password typed.</param>
        public static Process? Start(string executable, string? ticket = null)
        {
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = false,
            };
            if (!string.IsNullOrWhiteSpace(ticket)) start.ArgumentList.Add("-ticket=" + ticket);
            start.ArgumentList.Add("-reg-client-port=" + FlashSound.ClientPort);
            var client = Process.Start(start);
            if (client != null) FitWhenReady(client);
            return client;
        }

        // The 2012 client makes its window 80 % of the screen's height in physical pixels, and the AIR of today
        // scales that window with the screen's DPI: on a scaled screen it grows past the screen's edges, title bar
        // and all. Maximized it fits any screen, and restored it comes back to 80 % of the screen it is on.
        private static void FitWhenReady(Process client)
        {
            if (!OperatingSystem.IsWindows()) return;
            Task.Run(async () =>
            {
                try
                {
                    // The runtime's own splash ("Adobe AIR") comes first: the game's window is the one called Dofus.
                    var deadline = DateTime.UtcNow.AddSeconds(90);
                    while (DateTime.UtcNow < deadline && !client.HasExited)
                    {
                        client.Refresh();
                        if (client.MainWindowHandle != IntPtr.Zero && client.MainWindowTitle.StartsWith("Dofus", StringComparison.Ordinal))
                            break;
                        await Task.Delay(250);
                    }
                    // The client sizes its window as it starts, and once more when it has loaded: what is done
                    // before is undone, so it is looked at again for a few seconds.
                    for (int look = 0; look < 6 && !client.HasExited; look++)
                    {
                        await Task.Delay(1500);
                        client.Refresh();
                        var window = client.MainWindowHandle;
                        if (window != IntPtr.Zero && !IsZoomed(window)) Fit(window);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    // The client went before its window was there.
                }
            });
        }

        private static void Fit(IntPtr window)
        {
            var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(window, MonitorDefaultToNearest), ref monitor)) return;
            var work = monitor.Work;
            int height = (work.Bottom - work.Top) * 8 / 10, width = Math.Min(work.Right - work.Left, height * 5 / 4);
            int left = work.Left + (work.Right - work.Left - width) / 2, top = work.Top + (work.Bottom - work.Top - height) / 2;
            var placement = new WindowPlacement
            {
                Length = Marshal.SizeOf<WindowPlacement>(),
                ShowCommand = ShowMaximized,
                Normal = new Rect { Left = left, Top = top, Right = left + width, Bottom = top + height },
            };
            if (!SetWindowPlacement(window, ref placement)) ShowWindow(window, ShowMaximized);
            Console.WriteLine("[Launcher] 2.07 client window fitted to the screen.");
        }

        private const int ShowMaximized = 3;
        private const uint MonitorDefaultToNearest = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct Point { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowPlacement
        {
            public int Length, Flags, ShowCommand;
            public Point Minimized, Maximized;
            public Rect Normal;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }

        [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr window, ref WindowPlacement placement);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    }
}
