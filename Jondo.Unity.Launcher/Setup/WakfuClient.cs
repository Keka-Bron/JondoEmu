using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// Plays the Wakfu client as Ankama ships it: its own Java starts it, with settings of the launcher's that send it
    /// to the emulator. The player's copy is only read; settings, preferences and cache live in the launcher's folder.
    /// </summary>
    internal static class WakfuClient
    {
        private const string MainClass = "com.ankamagames.wakfu.client.WakfuClient";

        /// <summary>Nobody listens there, so what the client asks of Ankama's web fails at once and stays on this machine.</summary>
        private const string Nowhere = "127.0.0.1:9";

        /// <summary>The launcher's folder for it, inside the emulator's.</summary>
        public static string Folder => Path.Combine(VersionSetup.LayoutOf(GameVersion.Stable).Root, "Wakfu " + GameVersion.Wakfu.Client);

        /// <summary>The Java the client brings, by the platform it was downloaded for.</summary>
        public static string Java(string clientRoot)
            => Path.Combine(clientRoot, "jre", "bin", OperatingSystem.IsWindows() ? "javaw.exe" : "java");

        /// <summary>What sends the client to a server; the rest of its settings stay as they came.</summary>
        internal static IReadOnlyDictionary<string, string> Settings(string host) => new Dictionary<string, string>
        {
            ["dispatchAddresses"] = $"{host}:{ServerPorts.Wakfu}",
            // For whose day it is in the Almanax, and for the shop where the server has one: it answers both at its own port, and nothing else.
            ["haapiAnkamaUrl"] = $"http://{host}:{ServerPorts.Wakfu}/json/Ankama/v5",
            ["haapiWakfuUrl"] = $"http://{Nowhere}/json/Wakfu/v3",
            ["shopiUrl"] = $"http://{host}:{ServerPorts.Wakfu}",
            ["interChatUrl"] = Nowhere,
            // Where the client opens the browser for the player to pay or to make an account of Ankama's: a page of our server says how it is here.
            ["shopBuyOgrinesUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/shop/%s",
            ["webShopArticleUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/shop/%s",
            ["payementHandleUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/shop/%s",
            ["shopServices"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/shop/%s",
            ["accountCreationUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/account/%s",
            ["accountValidationUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/account/%s",
            ["forgottenPasswordUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/account/%s",
            ["linkSteamAccountUrl"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/account/%s",
            ["antiAddictionAccountCheckURL"] = $"http://{host}:{ServerPorts.Wakfu}/jondo/account/%s",
            // How the machine and the game do, sent to Ankama every so often.
            ["metricsUrl"] = $"http://{Nowhere}",
        };

        /// <summary>The client's own settings with some of them changed, and those it lacked at the end.</summary>
        internal static string Configured(string original, IReadOnlyDictionary<string, string> changes)
        {
            var left = new Dictionary<string, string>(changes);
            var lines = original.ReplaceLineEndings("\n").Split('\n').Select(line =>
            {
                int equals = line.IndexOf('=');
                return equals > 0 && !line.StartsWith('#') && left.Remove(line[..equals].Trim(), out string? value)
                    ? line[..equals].Trim() + "=" + value : line;
            }).ToList();
            lines.AddRange(left.Select(setting => setting.Key + "=" + setting.Value));
            return string.Join("\n", lines);
        }

        /// <summary>Gigabytes for the game's memory, as Ankama's launcher gives them.</summary>
        internal static (string From, string UpTo) Memory(long machineBytes) => (machineBytes / (double)(1L << 30)) switch
        {
            >= 15.5 => ("2G", "4G"),
            >= 7.5 => ("2G", "2G"),
            _ => ("1G", "2G"),
        };

        /// <summary>
        /// How the client clears its memory; Ankama's launcher (zaap.yml) offers both ways. The usual one stops the game for 85 to 230 ms every
        /// minute after a while. The other never for more than a frame, but it keeps more than 3 GB, and Windows has it since its version 1803.
        /// </summary>
        internal static string[] Collector(long machineBytes, bool able) => able && machineBytes >= 15.5 * (1L << 30)
            ? ["-XX:+UseZGC", "-XX:+ZGenerational"]
            // Room kept for what is new, so that each stop is shorter.
            : ["-XX:+UseG1GC", "-XX:G1NewSizePercent=20", "-XX:G1ReservePercent=20"];

        /// <summary>The client's list of classes; with something of ours before it, written out, for Java takes only one list.</summary>
        internal static string[] Classes(string clientRoot, string? first)
        {
            string list = Path.Combine(clientRoot, "classpath");
            if (first == null || !File.Exists(list)) return ["@classpath"];
            string own = File.ReadAllText(list).Trim();
            return ["-cp", first + Path.PathSeparator + own[(own.StartsWith("-cp", StringComparison.Ordinal) ? 3 : 0)..].Trim()];
        }

        /// <summary>What goes before the classes of the client: the letters its fonts lack, and names in Cyrillic.</summary>
        private static string? Ours(string clientRoot, string texts, string folder)
        {
            string[] jars = [.. new[] { WakfuFonts.For(clientRoot, texts), WakfuNames.For(clientRoot, Path.Combine(folder, "names")) }.OfType<string>()];
            return jars.Length > 0 ? string.Join(Path.PathSeparator, jars) : null;
        }

        /// <summary>The client made ready to start, with the launch the server gave for the account.</summary>
        public static ProcessStartInfo StartInfo(string clientRoot, string host, string language, int instanceId, string hash,
                                                 string? into = null)
        {
            string folder = into ?? Folder, java = Java(clientRoot);
            if (!File.Exists(java)) throw new FileNotFoundException("The Java of the Wakfu client is missing.", java);
            string preferences = Path.Combine(folder, "preferences"), cache = Path.Combine(folder, "cache");
            Directory.CreateDirectory(preferences);
            Directory.CreateDirectory(cache);
            string settings = Path.Combine(folder, GameVersion.WakfuContent);
            var changes = new Dictionary<string, string>(Settings(host));
            string own = Path.Combine(folder, "i18n");
            if (WakfuTexts.For(clientRoot, own, language) is { } texts) changes["i18nPath"] = texts;
            File.WriteAllText(settings, Configured(File.ReadAllText(Path.Combine(clientRoot, GameVersion.WakfuContent)), changes));

            var start = new ProcessStartInfo(java) { WorkingDirectory = clientRoot, UseShellExecute = false };
            start.Environment["WAKFU_LANGUAGE"] = language;
            start.Environment["WAKFU_PREF_FILE_DIRECTORY"] = preferences;
            start.Environment["WAKFU_CACHE_FILE_DIRECTORY"] = cache;
            start.Environment["ZAAP_PORT"] = ClientPorts.Zaap.ToString();
            start.Environment["ZAAP_HASH"] = hash;
            start.Environment["ZAAP_GAME"] = GameVersion.Wakfu.Cdn.Game;
            start.Environment["ZAAP_RELEASE"] = GameVersion.Wakfu.Cdn.Release;
            start.Environment["ZAAP_INSTANCE_ID"] = instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.Environment["ZAAP_CAN_AUTH"] = "true";
            start.Environment["ZAAP_LOGS_PATH"] = folder;
            start.Environment.Remove("_JAVA_OPTIONS");

            long machine = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            var (from, upTo) = Memory(machine);
            string[] arguments =
            [
                "-Xms" + from, "-Xmx" + upTo, "-XX:+UnlockExperimentalVMOptions",
                .. Collector(machine, !OperatingSystem.IsWindows() || OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)),
                "-Djava.net.preferIPv4Stack=true", "-Dsun.awt.noerasebackground=true", "-Dsun.java2d.noddraw=true",
                "-Djogl.disable.openglarbcontext", "-Dsun.java2d.d3d=false", "-Dsun.java2d.opengl=true",
                // The game sizes its interface by itself; scaled by Java too it does not fit the window.
                "-Dsun.java2d.uiScale.enabled=false",
                // Its error reports would go to Ankama, about a server that is not theirs.
                "-Dsentry.dsn=noop://localhost",
                "--add-opens=java.desktop/sun.awt=ALL-UNNAMED", "-Djava.library.path=natives", .. Classes(clientRoot, Ours(clientRoot, own, folder)), MainClass,
                "--install-folder", ".", "--config-file-path", settings,
            ];
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            return start;
        }
    }
}
