using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// What the launcher remembers from one time to the next.
    ///
    /// It lives in <c>%APPDATA%\Jondo\lanzador.cfg</c>, outside the emulator's folder on purpose:
    /// they are the user's preferences, not the emulator's data, and that way they neither dirty the directory nor
    /// go to the repository. The format is <c>key=value</c>, one per line, so it can be opened and
    /// fixed by hand if something goes wrong.
    ///
    ///   idioma=es|en|fr|pt  the launcher's language, and the game's while idiomaJuego is empty
    ///   idiomaJuego=de|...  the language the game starts in; empty means the launcher's
    ///   juego=stable|experimental  the version of the game chosen; empty means the usual one
    ///   cliente=C:\...\Dofus.exe   where the client is, if it is not where it is supposed to be
    ///   cliente-3.8.2.5=...  the same for the experimental version's client
    ///   serverProfiles=...   saved servers (JSON), including mode, address and public ports
    ///   activeServerProfile=...  ID of the server selected for the next launcher start
    ///   servidor=host-or-ip  legacy mirror of the active server address; empty means loopback
    ///   servidorModo=local|externo  legacy mirror of the active server mode
    ///   web=https://...      the website one logs in on; empty means there is none yet
    ///   cuentas.id=...       each server's accounts, ENCRYPTED (see SecretStore)
    ///   cuentas=...          legacy mirror of the active server's encrypted accounts
    ///   packHd=0|1           start the client with --hdReady when the HD pack is installed
    ///   pack4k=0|1           start the client with --4kReady when the 4K pack is installed
    /// </summary>
    internal static partial class LauncherPreferences
    {
        private const string ClaveIdioma = "idioma";
        private const string ClaveWeb = "web";
        private const string ClaveJuego = "juego";
        private const string ClaveCuentas = "cuentas";
        private static readonly object WriteLock = new();

        internal sealed class SavedAccount
        {
            public long AccountId { get; set; }
            public string Login { get; set; } = "";
            public string Nickname { get; set; } = "";
            public string Token { get; set; } = "";
            public bool Selected { get; set; }

            /// <summary>The website's refresh token, when one logged in that way.</summary>
            /// <remarks>
            /// Empty while logging in with username and password, which is what is done today. It exists
            /// already so that the day there is a website the stored format does not have to change and
            /// throw out of the launcher everyone who had remembered accounts.
            /// </remarks>
            public string RefreshToken { get; set; } = "";

            /// <summary>When the access token expires, in Unix seconds. Zero if not known.</summary>
            public long ExpiresAtUnix { get; set; }
        }

        public static string Path => ClientInstallation.PreferencesFile;

        public static string ClientConfigDirectory
        {
            get => Leer().GetValueOrDefault("clientConfig", System.IO.Path.Combine(
                UserDirectories.Data, "Jondo", "client-config"));
            set => Escribir("clientConfig", value);
        }

        public static bool NativeClientModsEnabled
        {
            get => Leer().GetValueOrDefault("nativeClientMods", "1") == "1";
            set => Escribir("nativeClientMods", value ? "1" : "0");
        }

        private static Dictionary<string, string> Leer(string? file = null, bool strict = false)
        {
            var valores = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                file ??= Path;
                if (!File.Exists(file)) return valores;
                foreach (string linea in File.ReadAllLines(file))
                {
                    int igual = linea.IndexOf('=');
                    if (igual <= 0) continue;
                    valores[linea.Substring(0, igual).Trim()] = linea.Substring(igual + 1).Trim();
                }
            }
            catch when (!strict) { }
            return valores;
        }

        private static void Escribir(string clave, string valor)
        {
            try { WriteValues(Path, new Dictionary<string, string> { [clave] = valor }); }
            catch { }
        }

        private static void WriteValues(string file, IReadOnlyDictionary<string, string> changes,
            IEnumerable<string>? removedKeys = null)
        {
            lock (WriteLock)
            {
                var valores = Leer(file, strict: true);
                if (removedKeys != null)
                    foreach (string key in removedKeys) valores.Remove(key);
                foreach (var change in changes) valores[change.Key] = change.Value;

                string? carpeta = System.IO.Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(carpeta) && !Directory.Exists(carpeta)) Directory.CreateDirectory(carpeta);

                var lineas = new List<string>();
                foreach (var par in valores) lineas.Add(par.Key + "=" + par.Value);
                string pending = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllLines(pending, lineas);
                    File.Move(pending, file, overwrite: true);
                }
                finally { File.Delete(pending); }
            }
        }

        // ─── Language ───────────────────────────────────────────────────────────

        public static Language Language
        {
            get => LanguageIn(Leer());
            set => Escribir(ClaveIdioma, LauncherTexts.Code(value));
        }

        private static Language LanguageIn(System.Collections.Generic.Dictionary<string, string> values)
            => values.TryGetValue(ClaveIdioma, out string? v) ? LauncherTexts.Parse(v) : DelSistema();

        /// <summary>
        /// The first time, before anyone has chosen: the system's language when the launcher speaks
        /// it, so the installer greets a Brazilian in Portuguese; Spanish otherwise, as always.
        /// </summary>
        private static Language DelSistema()
        {
            string sistema = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return LauncherTexts.Parse(sistema);
        }

        // ─── The game's language ────────────────────────────────────────────────
        //
        // Apart from the launcher's: the client brings more languages than the launcher has. Empty
        // is "the same as the launcher", which is what there was before this existed, and it keeps
        // following the launcher when that one changes. See GameLanguages.

        private const string ClaveIdiomaJuego = "idiomaJuego";

        /// <summary>The pack code chosen for the game, or empty to follow the launcher's language.</summary>
        public static string GameLanguage
        {
            get
            {
                string codigo = Leer().TryGetValue(ClaveIdiomaJuego, out string? v) ? v.Trim().ToLowerInvariant() : "";
                return GameLanguages.EsCodigo(codigo) ? codigo : "";
            }
            set => Escribir(ClaveIdiomaJuego, value ?? "");
        }

        /// <summary>The key of the picture behind the launcher (<see cref="LauncherBackground"/>); empty for its own.</summary>
        public static string Background
        {
            get => Leer().GetValueOrDefault("background", "").Trim();
            set => Escribir("background", value ?? "");
        }

        // ─── Where the client is ────────────────────────────────────────────────

        /// <summary>The version of the game that is played: its server is the one started and its client the one opened.</summary>
        public static GameVersion GameVersion
        {
            get => GameVersion.ByKey(Leer().GetValueOrDefault(ClaveJuego, ""));
            set => Escribir(ClaveJuego, value.Key);
        }

        /// <summary>Save a version's chosen executable; ClientInstallation owns validation and discovery.</summary>
        public static void SetClientExecutable(string executable, GameVersion game) => Escribir(game.ClientPreference, executable ?? "");

        /// <summary>What is stored as is, whether it exists or not. To be able to warn that it is no longer there.</summary>
        public static string ClientExecutableRaw(GameVersion game)
            => Leer().TryGetValue(game.ClientPreference, out string? v) ? v : "";

        // ─── Where the server is ───────────────────────────────────────────────
        //
        // By default the launcher manages a local server. An external server may use any address,
        // including loopback for Docker. Old settings without a mode retain their address-based behavior.

        private const string ClaveServidor = "servidor";
        private const string ClaveModoServidor = "servidorModo";

        /// <summary>The server's address; empty resolves to loopback.</summary>
        public static string ServerHost
        {
            get => ServerApiUri.IdnHost;
            set => SaveServerConnection(ServerIsLocal, value, ports: ServerPorts);
        }

        public static string ServerAddress => ServerForRun.Host;
        public static Uri ServerApiUri
        {
            get
            {
                var server = ServerForRun;
                return server.Ports.HaapiUri(server.Host);
            }
        }

        public static string TrustedModManifest(string host)
            => Leer().GetValueOrDefault(ModTrustKey(host), "");

        public static void TrustModManifest(string host, string fingerprint)
            => Escribir(ModTrustKey(host), fingerprint);

        private static string ModTrustKey(string host)
            => "modTrust." + Convert.ToHexString(Encoding.UTF8.GetBytes(host.Trim().ToLowerInvariant()));

        /// <summary>
        /// The texts in the language the launcher has set.
        ///
        /// It lives here and not in LauncherTexts because the catalogue is shared by the launcher and the
        /// server, and each remembers its language on its own: they can be on different machines
        /// and belong to different people.
        /// </summary>
        public static LauncherTexts Textos => LauncherTexts.Get(Language);

        /// <summary>Whether the launcher manages the server process, independently of its address.</summary>
        public static bool ServerIsLocal => ServerForRun.IsLocal;

        public static PublicServerPorts ServerPorts => ServerForRun.IsLocal ? PublicServerPorts.Default : ServerForRun.Ports;

        internal static PublicServerPorts ReadPublicPorts(string file)
            => ReadPublicPorts(Leer(file, strict: true));

        private static PublicServerPorts ReadPublicPorts(Dictionary<string, string> values)
        {
            int Port(string key, int fallback) => PublicServerPorts.Parse(values.GetValueOrDefault(key), fallback, key);
            var ports = new PublicServerPorts
            {
                Game = Port("serverPortGame", PublicServerPorts.Default.Game),
                GameNode = Port("serverPortGameNode", PublicServerPorts.Default.GameNode),
                Chat = Port("serverPortChat", PublicServerPorts.Default.Chat),
                Haapi = Port("serverPortHaapi", PublicServerPorts.Default.Haapi),
                Zaap = Port("serverPortZaap", PublicServerPorts.Default.Zaap),
            };
            ports.Validate();
            return ports;
        }

        internal static (bool IsLocal, string Host) ReadServerConnection(string file)
        {
            var active = ReadSavedServers(file).Active;
            return (active.IsLocal, active.Host);
        }

        private static (bool IsLocal, string Host) ReadLegacyServerConnection(Dictionary<string, string> values)
        {
            string host = values.GetValueOrDefault(ClaveServidor, "").Trim();
            if (host.Length == 0) host = Contract.LocalIp;
            bool local = values.TryGetValue(ClaveModoServidor, out string? mode)
                ? mode switch
                {
                    "local" => true,
                    "externo" => false,
                    _ => throw new InvalidDataException($"Invalid {ClaveModoServidor}: {mode}"),
                }
                : IsThisMachine(host);
            return (local, host);
        }

        internal static void SaveServerConnection(bool isLocal, string host, string? file = null,
            PublicServerPorts? ports = null)
        {
            lock (WriteLock)
            {
                var active = ReadSavedServers(file).Active;
                SaveServerProfile(active with
                {
                    IsLocal = isLocal,
                    Host = host,
                    Ports = ports ?? PublicServerPorts.Default,
                }, file);
            }
        }

        /// <summary>Whether an address is this machine: empty (the default), 127.0.0.1 or localhost.</summary>
        public static bool IsThisMachine(string host)
        {
            string donde = (host ?? "").Trim();
            return donde.Length == 0 || donde == Contract.LocalIp || donde.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        }

        // ─── Texture packs ─────────────────────────────────────────────────────
        //
        // Whether the player wants each pack offered to the client. Wanting it is not enough: the
        // flag is only passed while the pack is installed and verified for the client's version,
        // see Packs.TexturePackService.LaunchFlags.

        private const string KeyPackHd = "packHd";
        private const string KeyPack4k = "pack4k";

        public static bool PackHd
        {
            get => Leer().TryGetValue(KeyPackHd, out string? v) && v.Trim() == "1";
            set => Escribir(KeyPackHd, value ? "1" : "0");
        }

        public static bool Pack4k
        {
            get => Leer().TryGetValue(KeyPack4k, out string? v) && v.Trim() == "1";
            set => Escribir(KeyPack4k, value ? "1" : "0");
        }

        // ─── Where one logs in ─────────────────────────────────────────────────

        /// <summary>The website where one signs in. Empty while it does not exist.</summary>
        /// <remarks>
        /// As soon as it has a value, the launcher stops asking for the password in its own window and
        /// opens the browser: see <see cref="Security.OAuthFlow"/>. It is a preference and not a
        /// constant to be able to point to a test website without recompiling.
        /// </remarks>
        public static string WebSite
        {
            get => Leer().TryGetValue(ClaveWeb, out string? v) ? v.Trim() : "";
            set => Escribir(ClaveWeb, (value ?? "").Trim());
        }

        /// <summary>Whether there is already a website to log in against.</summary>
        /// <remarks>
        /// https is required, except on loopback to be able to test against a local website. Sending
        /// people to type their password over http would be worse than the text box this is here
        /// to replace.
        /// </remarks>
        public static bool HasWebSite
        {
            get
            {
                string donde = WebSite;
                return donde.Length > 0
                       && Uri.TryCreate(donde, UriKind.Absolute, out var uri)
                       && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback);
            }
        }

        // ─── The multi-account team ────────────────────────────────────────────

        /// <summary>How many accounts are remembered at most.</summary>
        /// <remarks>
        /// Eight, which is the multi-account launcher's cap. It was written by hand in four places of
        /// this same file; with a constant one of the four cannot be left behind.
        /// </remarks>
        public const int MaxAccounts = 8;

        public static List<SavedAccount> LoadAccounts() => LoadAccounts(null);

        internal static List<SavedAccount> LoadAccounts(string? file)
        {
            try
            {
                string guardado = ReadEncryptedAccounts(file);
                if (string.IsNullOrWhiteSpace(guardado)) return new List<SavedAccount>();

                // The previous version's was plain Base64 —that is, nothing— and it is still read
                // once so as not to throw out of the launcher whoever already had it. As soon as it is saved,
                // it comes back encrypted.
                bool sinCifrar = Security.SecretStore.LooksUnprotected(guardado);
                string json = Security.SecretStore.Unprotect(guardado);
                if (json.Length == 0) return new List<SavedAccount>();

                var validas = (System.Text.Json.JsonSerializer.Deserialize<List<SavedAccount>>(json)
                               ?? new List<SavedAccount>())
                    .FindAll(a => a.AccountId > 0 && !string.IsNullOrWhiteSpace(a.Token));
                if (validas.Count > MaxAccounts) validas.RemoveRange(MaxAccounts, validas.Count - MaxAccounts);

                if (sinCifrar && validas.Count > 0)
                {
                    SaveAccounts(validas, file);
                    Console.WriteLine("[Launcher] The saved accounts were unencrypted; " +
                                      "they have been saved again encrypted.");
                }

                return validas;
            }
            catch (Exception ex)
            {
                Program.LogDebug($"[Launcher] Saved accounts could not be loaded: {ex.Message}");
                return new List<SavedAccount>();
            }
        }

        public static void SaveAccounts(IEnumerable<SavedAccount> accounts) => SaveAccounts(accounts, null);

        internal static void SaveAccounts(IEnumerable<SavedAccount> accounts, string? file)
        {
            var seguras = new List<SavedAccount>();
            foreach (var account in accounts)
            {
                if (seguras.Count == MaxAccounts) break;
                if (account.AccountId <= 0 || string.IsNullOrWhiteSpace(account.Token)) continue;
                seguras.Add(account);
            }

            string json = System.Text.Json.JsonSerializer.Serialize(seguras);

            // If it could not be encrypted, Protect returns empty and here whatever was there is erased. It is not
            // stored in the clear: it is better to ask for the session again than to leave credentials
            // readable in the player's profile.
            SaveEncryptedAccounts(Security.SecretStore.Protect(json), file);
        }
    }
}
