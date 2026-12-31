using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher.Network;
using Jondo.Unity.Launcher.Setup;

namespace Jondo.Unity.Launcher
{
    /// <summary>
    /// Launcher logic, independent of the user interface.
    ///
    /// The desktop window calls these methods; server operations go through ControlClient's HTTP
    /// control channel. Database state and launch registration belong to the server process.
    /// </summary>
    public static class LauncherService
    {
        /// <summary>Emulator version published in the service status.</summary>
        public const string Version = "3.6.10.10";

        /// <summary>Address used as the origin when the request comes from this very machine.</summary>
        public const string LocalIp = "127.0.0.1";

        // ─── Result types ───────────────────────────────────────────────────────

        /// <summary>Generic result of a launcher operation.</summary>
        public class Result
        {
            public bool Success { get; set; }
            public string Message { get; set; } = "";
            public bool ModApprovalDeclined { get; init; }
            public bool ModSessionRestricted { get; init; }
        }

        /// <summary>Result of a successful login.</summary>
        public sealed class SignInResult : Result
        {
            public string Token { get; set; } = "";
            public string Nickname { get; set; } = "";
            public long AccountId { get; set; }
        }

        /// <summary>Status of the emulation services.</summary>
        public sealed class ServicesStatus
        {
            public bool Online { get; set; }
            public bool DatabaseOk { get; set; }
            public bool ServicesListening { get; set; }
            public string Version { get; set; } = LauncherService.Version;

            /// <summary>The protocol it speaks; a server from before it said so speaks the usual one.</summary>
            public string Protocol { get; set; } = GameVersion.Stable.Protocol;

            /// <summary>The Temporis editions this machine's own server says it has open.</summary>
            public int[] Editions { get; set; } = [];
            public Dictionary<string, bool>? Mods { get; set; }
        }

        // ─── Operations ─────────────────────────────────────────────────────────

        /// <summary>
        /// Validates an account's credentials and generates a launcher token. There is
        /// deliberately no process-wide "active account".
        /// </summary>
        public static SignInResult SignIn(string username, string password, string clientIp)
        {
            var respuesta = ControlClient.Pedir("entrar", new
            {
                usuario = username,
                clave = password,
                ip = clientIp.Length > 0 ? clientIp : LocalIp,
            });

            var cuerpo = respuesta.Cuerpo();
            if (cuerpo == null)
            {
                return new SignInResult { Success = false, Message = MensajeDeSilencio(respuesta) };
            }

            if (!cuerpo.Value.GetProperty("bien").GetBoolean())
            {
                return new SignInResult
                {
                    Success = false,
                    Message = cuerpo.Value.TryGetProperty("motivo", out var m) ? (m.GetString() ?? "") : "",
                };
            }

            // The session stays set for everything that comes after: it is what says who asks
            // for things, and what the server takes the role from.
            Network.ControlClient.Token = cuerpo.Value.GetProperty("token").GetString() ?? "";
            EsAdministrador = cuerpo.Value.TryGetProperty("rol", out var rolDicho) && rolDicho.GetInt32() >= Roles.Administrador;

            return new SignInResult
            {
                Success = true,
                Token = cuerpo.Value.GetProperty("token").GetString() ?? "",
                Nickname = cuerpo.Value.GetProperty("apodo").GetString() ?? "",
                AccountId = cuerpo.Value.GetProperty("cuenta").GetInt64(),
            };
        }

        /// <summary>
        /// Logs in with a voucher from the website instead of with username and password.
        /// </summary>
        /// <remarks>
        /// It is the other half of <see cref="Security.OAuthFlow"/>: the website says whoever logged in
        /// can be trusted and gives a voucher, and the game server is the one that translates that voucher into an account and
        /// returns the usual session credential. From there on everything works the same,
        /// which was the idea: the team, the play button and the rest do not notice which way one
        /// came in.
        ///
        /// <b>This does not work yet, and it is worth saying plainly.</b> The verb <c>entrar-con-vale</c>
        /// is NOT written on the server, and it cannot be: one needs to know who signs the
        /// vouchers and with what key, and that is decided by the website the day it exists. While
        /// <see cref="UI.LauncherPreferences.WebSite"/> stays empty, the launcher never calls here.
        /// What is done and tested is everything on this side: the loopback server, the
        /// PKCE, the state check and the code exchange.
        /// </remarks>
        public static SignInResult SignInWithToken(string accessToken)
        {
            var respuesta = ControlClient.Pedir("entrar-con-vale", new { vale = accessToken });

            var cuerpo = respuesta.Cuerpo();
            if (cuerpo == null)
            {
                return new SignInResult { Success = false, Message = MensajeDeSilencio(respuesta) };
            }

            if (!cuerpo.Value.GetProperty("bien").GetBoolean())
            {
                return new SignInResult
                {
                    Success = false,
                    Message = cuerpo.Value.TryGetProperty("motivo", out var m) ? (m.GetString() ?? "") : "",
                };
            }

            Network.ControlClient.Token = cuerpo.Value.GetProperty("token").GetString() ?? "";
            EsAdministrador = cuerpo.Value.TryGetProperty("rol", out var rolDicho)
                              && rolDicho.GetInt32() >= Roles.Administrador;

            return new SignInResult
            {
                Success = true,
                Token = cuerpo.Value.GetProperty("token").GetString() ?? "",
                Nickname = cuerpo.Value.GetProperty("apodo").GetString() ?? "",
                AccountId = cuerpo.Value.GetProperty("cuenta").GetInt64(),
            };
        }

        /// <summary>
        /// The main screen's working area, without the taskbar.
        /// </summary>
        /// <remarks>
        /// The launcher's window is asked, which is what knows which screen it is on. If
        /// there is no window yet —or no screens to ask, which happens when starting without a
        /// graphical session— 1920 by 1080 is returned, which is the same fallback the
        /// Windows Forms version had.
        /// </remarks>
        private static (int Width, int Height) PantallaDeTrabajo()
        {
            try
            {
                var vida = Avalonia.Application.Current?.ApplicationLifetime
                    as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime;
                var ventana = vida?.MainWindow;

                var pantalla = ventana?.Screens?.ScreenFromWindow(ventana)
                               ?? ventana?.Screens?.Primary;
                if (pantalla != null)
                {
                    return (pantalla.WorkingArea.Width, pantalla.WorkingArea.Height);
                }
            }
            catch
            {
                // Asking about the screen cannot stop the game from starting.
            }

            return (1920, 1080);
        }

        /// <summary>
        /// What the user is told when the server has not answered.
        ///
        /// THREE faults are told apart, because each one is fixed differently and naming the wrong
        /// one sends the user round in circles:
        ///
        ///   401  the session is no longer valid: one has to log in again
        ///   403  the account does not have permission for the operation
        ///   none nobody is listening: one has to wait for the server to start
        ///
        /// The 401 came out as «el servidor no responde», which was false and misleading too: the
        /// server answered wonderfully, and what it answered was that the session was dead.
        /// </summary>
        private static string MensajeDeSilencio(Network.ControlClient.Respuesta respuesta)
            => respuesta.Llego && respuesta.Codigo == 401
                ? UI.LauncherPreferences.Textos.SessionExpiredError
                : respuesta.Llego && respuesta.Codigo == 403
                    ? UI.LauncherPreferences.Textos.PermissionDenied
                    : UI.LauncherPreferences.Textos.ServidorSinResponder;

        /// <summary>Creates a new account with its nickname. The server writes it, not the launcher.</summary>
        public static Result RegisterAccount(string username, string password, string nickname, string clientIp)
        {
            var respuesta = ControlClient.Pedir("crear-cuenta", new
            {
                usuario = username,
                clave = password,
                apodo = nickname,
                ip = clientIp.Length > 0 ? clientIp : LocalIp,
            });

            var cuerpo = respuesta.Cuerpo();
            if (cuerpo == null) return new Result { Success = false, Message = MensajeDeSilencio(respuesta) };

            bool bien = cuerpo.Value.GetProperty("bien").GetBoolean();
            return new Result
            {
                Success = bien,
                Message = bien
                    ? UI.LauncherPreferences.Textos.AccountCreated
                    : (cuerpo.Value.TryGetProperty("motivo", out var m) ? (m.GetString() ?? "") : ""),
            };
        }

        /// <summary>
        /// Accepts again a session the launcher had stored from the previous time.
        ///
        /// The server only accepts it if the token is still in the base under that account's name:
        /// the launcher cannot claim to be whoever it fancies.
        ///
        /// It does not make the token the window's session: that was set before asking, one account
        /// after another, so the window was left with the last stored token whether the server took
        /// it or not, and its two-second pulse kept presenting a dead one. The window picks its
        /// session among the accepted ones.
        /// </summary>
        public static bool RememberSession(long accountId, string token)
        {
            var cuerpo = ControlClient.Pedir("recordar-token",
                new { cuenta = accountId, token }).Cuerpo();

            // If the server has NOT answered, nothing is known: this runs in the window's
            // constructor and the server may still be loading maps. It is given the benefit of
            // the doubt and it will be seen on pressing play. The session is only considered dead when the
            // server answers that it is not valid, which is when one really has to log in again.
            if (cuerpo == null) return true;

            return cuerpo.Value.GetProperty("bien").GetBoolean();
        }

        internal static async Task<bool> RememberSessionAsync(string origin, long accountId, string token, CancellationToken cancel)
        {
            if (ControlClient.Offline) return true;
            var response = await ControlClient.PedirEnAsync(origin, "recordar-token", new { cuenta = accountId, token }, cancel);
            var body = response.Cuerpo();
            return body == null || body.Value.GetProperty("bien").GetBoolean();
        }

        /// <summary>A character of the account, as the server tells it.</summary>
        public sealed class Character
        {
            public long Id { get; init; }
            public string Name { get; init; } = "";
            public int Level { get; init; }
            public int Breed { get; init; }
            public int Sex { get; init; }

            /// <summary>The look string, which is what the launcher draws.</summary>
            public string Look { get; init; } = "";
        }

        /// <summary>
        /// The characters of a stored account.
        /// </summary>
        /// <remarks>
        /// The only thing the launcher cannot take from the client's assets: the look string
        /// is in the database and here there is no database. The portrait is drawn here, with
        /// the client's own bones.
        ///
        /// The server returns those of the TOKEN's account, not those of the number it is sent, so
        /// this is no use for looking at someone else's team.
        /// </remarks>
        public static List<Character> CharactersOf(string token)
            => ReadCharacters(ControlClient.Pedir("personajes", new { token }).Cuerpo());

        internal static async Task<List<Character>> CharactersOfAsync(string origin, string token, CancellationToken cancel)
            => ControlClient.Offline ? new() :
                ReadCharacters((await ControlClient.PedirEnAsync(origin, "personajes", new { token }, cancel)).Cuerpo());

        private static List<Character> ReadCharacters(JsonElement? cuerpo)
        {
            var salida = new List<Character>();
            if (cuerpo == null || !cuerpo.Value.TryGetProperty("personajes", out var lista)) return salida;

            foreach (var uno in lista.EnumerateArray())
            {
                salida.Add(new Character
                {
                    Id = uno.TryGetProperty("id", out var id) ? id.GetInt64() : 0,
                    Name = uno.TryGetProperty("nombre", out var n) ? (n.GetString() ?? "") : "",
                    Level = uno.TryGetProperty("nivel", out var l) ? l.GetInt32() : 1,
                    Breed = uno.TryGetProperty("raza", out var r) ? r.GetInt32() : 0,
                    Sex = uno.TryGetProperty("sexo", out var x) ? x.GetInt32() : 0,
                    Look = uno.TryGetProperty("aspecto", out var a) ? (a.GetString() ?? "") : "",
                });
            }

            return salida;
        }

        /// <summary>Whether whoever logged in is an administrator. COSMETIC: the server decides.</summary>
        public static bool EsAdministrador { get; private set; }

        /// <summary>Asks the server to shut down. It only works if the account is an administrator.</summary>
        public static bool StopServer() => ControlClient.Pedir("apagar").Bien;

        /// <summary>
        /// The code the server sends, said in the launcher's language.
        ///
        /// This is the border: the server says WHAT happened and here it is decided HOW to tell it. Before,
        /// the server built the sentence, and for that it had to read the user's language preferences
        /// from %APPDATA%; a server should not know that a desktop exists.
        /// </summary>
        private static string EnCristiano(string codigo) => codigo switch
        {
            Contract.MotivoSesionCaducada => UI.LauncherPreferences.Textos.SessionExpiredError,
            Contract.MotivoCuentaYaAbierta => UI.LauncherPreferences.Textos.AccountAlreadyRunning,
            Contract.MotivoTopeDeClientes => UI.LauncherPreferences.Textos.MaxClientsError,
            _ => codigo.Length > 0 ? codigo : UI.LauncherPreferences.Textos.GenericError,
        };

        /// <summary>
        /// Starts the Dofus client executable, pointing it at the local emulator.
        /// The token identifies the account that has just logged in; if it is not recognized we
        /// reject the launch instead of silently using another account.
        /// </summary>
        public static Result LaunchClient(string? token, Func<string, ClientModManifest, string, bool>? approveMods = null)
        {
            if (string.IsNullOrWhiteSpace(token))
                return new Result { Success = false, Message = UI.LauncherPreferences.Textos.SessionExpiredError };
            if (Program.RelayError.Length != 0)
                return new Result
                {
                    Success = false,
                    Message = UI.SetupTexts.RelayFailed(UI.LauncherPreferences.Language,
                        UI.LauncherPreferences.ServerHost, Program.RelayError),
                };
            try
            {
                string clientPath = ResolveClient();
                if (clientPath.Length == 0)
                {
                    return new Result
                    {
                        Success = false,
                        Message = UI.LauncherPreferences.Textos.ClientNotFound
                    };
                }
                var game = UI.LauncherPreferences.GameVersion;
                var ports = LaunchPorts.At(TemporisEditions.OffsetOf(UI.LauncherPreferences.ServerForRun.Edition));
                if (game.IsFlash) return LaunchFlash(clientPath, token);
                if (game.IsWakfu) return LaunchWakfu(clientPath, token ?? "");
                var installation = new ClientInstallation(clientPath);
                // Without mods to send it here, the client's own settings do.
                if (!game.UsesClientMods && installation.Setting("ConfigUrl") != ClientInstallation.ConfigUrl) installation.Configure();
                if (OperatingSystem.IsLinux()) installation.ValidateNativeLaunch(game);

                // BEFORE anything, that the server is really answering.
                //
                // It is not paranoia: the client mod decides only once, on initialising, whether
                // to redirect to the emulator, and it decides by probing 8888 with 100 ms of patience
                // (JondoFix/Class1.cs:471). If at that instant nobody is there, the client gives NO
                // error: it connects to Ankama's servers. With a single process this could not
                // happen because the services were up before the window existed; now it can,
                // so it is checked.
                if (!ControlClient.ServidorVivo())
                {
                    return new Result
                    {
                        Success = false,
                        Message = UI.LauncherPreferences.Textos.ServidorSinResponder
                    };
                }

                // A version played without the emulator's mods may have come with its own, built for its client.
                string? ownMod = installation.IsWindows && installation.HasMelonLoader ? Setup.VersionSetup.OwnModRoot(game) : null;
                string modRoot = ownMod ?? Paths.Root;
                var modPlan = Setup.VersionSetup.UsesBundledMods(game) || (ownMod != null && Setup.VersionSetup.HasModLoader(ownMod))
                    ? ClientModSync.Prepare(UI.LauncherPreferences.ServerAddress, installation,
                        ownMod == null && UI.LauncherPreferences.NativeClientModsEnabled, approveMods, game, modRoot)
                    : null;
                bool preloadNativeMods = modPlan != null && !installation.IsWindows;

                // The game's language, which may be one the launcher has no texts for: the server
                // keeps it for the Zaap's "language" setting and answers its own messages in the
                // closest it has.
                string language = UI.GameLanguages.ForLaunch(
                    UI.LauncherPreferences.Language, UI.LauncherPreferences.GameLanguage, clientPath);

                // The start is handed out by the server: it sets the instanceId and the hash, and it is the one that will
                // check them when the client presents itself to the Zaap. Before, the launcher invented them
                // and recorded them in a dictionary in its own memory; that was the knot
                // that made separating the processes impossible.
                var respuesta = ControlClient.Pedir("lanzamiento", new { token = token ?? "", idioma = language, portOffset = ports.Offset });
                var cuerpo = respuesta.Cuerpo();
                if (cuerpo == null) return new Result { Success = false, Message = MensajeDeSilencio(respuesta) };

                if (!cuerpo.Value.GetProperty("bien").GetBoolean())
                {
                    string motivo = cuerpo.Value.TryGetProperty("motivo", out var m) ? (m.GetString() ?? "") : "";
                    return new Result { Success = false, Message = EnCristiano(motivo) };
                }

                long accountId = cuerpo.Value.GetProperty("cuenta").GetInt64();
                int instanceId = cuerpo.Value.GetProperty("instancia").GetInt32();
                string hash = cuerpo.Value.GetProperty("hash").GetString() ?? "";
                int accountRole = cuerpo.Value.TryGetProperty("rol", out var roleValue)
                    ? roleValue.GetInt32()
                    : Roles.Jugador;

                Action release = LaunchCleanup(accountId, instanceId, token, hash, Devolver);
                try
                {
                    // Unity rebuilds its window between screens and reapplies saved dimensions,
                    // so give it the working area up front as well as maximizing on Windows.
                    var area = PantallaDeTrabajo();

                    // A flag only for a pack the player enabled and verified for this client.
                    string packFlags = Packs.TexturePackService.ForClient(clientPath)
                        .LaunchFlags(UI.LauncherPreferences.PackHd, UI.LauncherPreferences.Pack4k);
                    if ((UI.LauncherPreferences.PackHd || UI.LauncherPreferences.Pack4k) && packFlags.Length == 0)
                    {
                        Console.WriteLine("[Launcher] A texture pack is turned on but not installed and verified " +
                                          "for this client version; starting without it.");
                    }

                    var startInfo = ClientStartInfo(clientPath, area.Width, area.Height, instanceId,
                        hash, language, packFlags, UI.LauncherPreferences.ClientConfigDirectory, Paths.LogsDir,
                        preloadNativeMods, ports);
                    if (cuerpo.Value.TryGetProperty("temporis", out var season) && season.TryGetInt32(out int edition)
                        && TemporisEditions.All.Contains(edition))
                        SetEditionEnvironment(startInfo, Paths.Root, edition);
                    if (ownMod != null) startInfo.Environment["JONDO_EMULATOR_ROOT"] = ownMod;
                    if (modPlan != null)
                    {
                        if (!modPlan.UsesManifest && ownMod == null) InstallMod(clientPath);
                        if (preloadNativeMods) installation.LinkDataFolderForMelonLoader();
                        ClientModSync.Activate(installation, modPlan, startInfo, game, modRoot);
                        SetClientAccountEnvironment(startInfo, modPlan, accountRole, token);
                        if (!modPlan.BundledOnly)
                            Console.WriteLine("[Launcher] Server mod contents differ from the installed bundle; session-backed features such as Heroes and Headhunters stay disabled. Install the matching server release kit.");
                    }
                    else if (ownMod != null)
                    {
                        BundledClientMods.InstallRequiredClientDll(ownMod, installation.Root);
                        SetClientAccountEnvironment(startInfo, bundledOnly: true, accountRole, token);
                    }

                    var client = System.Diagnostics.Process.Start(startInfo);

                    if (client == null)
                    {
                        release();
                        return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ClientStartFailed };
                    }

                    // Track before enabling exit notifications, including an already-exited client.
                    // The server's stale-launch sweep covers a launcher that closes before the client.
                    _arrancadosAqui[accountId] = hash;
                    client.Exited += (s, e) => release();
                    client.EnableRaisingEvents = true;
                    if (client.HasExited)
                    {
                        release();
                        return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ClientStartFailed };
                    }
                    MaximizeWhenReady(client);
                    Console.WriteLine($"[Launcher] Client {instanceId} launched for account {accountId} (PID {client.Id}).");
                    return new Result { Success = true, ModSessionRestricted = modPlan is { BundledOnly: false } };
                }
                catch
                {
                    release();
                    throw;
                }
            }
            catch (ClientModDeployment.ApprovalDeclinedException)
            {
                return new Result { ModApprovalDeclined = true };
            }
            catch (Exception ex)
            {
                return new Result { Success = false, Message = $"Error starting the client: {ex.Message}" };
            }
        }

        internal static void SetClientAccountEnvironment(System.Diagnostics.ProcessStartInfo start,
            ClientModDeployment.Plan modPlan, int accountRole, string token)
            => SetClientAccountEnvironment(start, modPlan.BundledOnly, accountRole, token);

        /// <param name="bundledOnly">Whether every mod of the client came with the emulator: the player's session is for those alone.</param>
        internal static void SetClientAccountEnvironment(System.Diagnostics.ProcessStartInfo start,
            bool bundledOnly, int accountRole, string token)
        {
            start.Environment["JONDO_ACCOUNT_ROLE"] = accountRole.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!bundledOnly) return;
            if (Roles.AlMenos(accountRole, Roles.Administrador))
                start.Environment["JONDO_CONTROL_TOKEN"] = token;
            start.Environment["JONDO_PLAYER_TOKEN"] = token;
        }

        private static readonly string[] EditionAssets = ["icons", "bones", "frames"];
        private const string EditionVariable = "JONDO_OSATOPIA_";

        /// <summary>What JondoFix shows of an edition, from the files the player prepared for it (AssetImport/Osatopia).</summary>
        internal static void SetEditionEnvironment(System.Diagnostics.ProcessStartInfo start, string root, int season)
        {
            string folder = TemporisEditions.HomeOf(root, season);
            string catalogue = Path.Combine(folder, "catalogue.json");
            if (!File.Exists(catalogue)) throw new FileNotFoundException($"Missing local Temporis {season} catalogue.", catalogue);
            start.Environment[EditionVariable + "CATALOGUE"] = catalogue;
            foreach (string asset in EditionAssets)
            {
                string path = Path.Combine(folder, asset);
                if (Directory.Exists(path)) start.Environment[EditionVariable + asset.ToUpperInvariant()] = path;
            }
        }

        /// <summary>The Dofus client's process settings and platform-specific arguments.</summary>
        /// <param name="packFlags">From <see cref="Packs.TexturePackService.LaunchFlags"/>; may be empty.</param>
        /// <param name="ports">The loopback ports it talks to; the classic ones when not given.</param>
        internal static System.Diagnostics.ProcessStartInfo ClientStartInfo(string executable, int width,
            int height, int instanceId, string hash, string language, string packFlags,
            string configDirectory, string logRoot, bool preloadNativeMods = false, LaunchPorts? ports = null)
        {
            ports ??= LaunchPorts.Classic;
            var installation = new ClientInstallation(executable);
            var start = new System.Diagnostics.ProcessStartInfo(installation.Executable)
            {
                WorkingDirectory = installation.Root,
                UseShellExecute = false,
            };
            start.Environment["ZAAP_PORT"] = ports.Zaap.ToString();
            start.Environment["ZAAP_HASH"] = hash;
            start.Environment["ZAAP_GAME"] = "dofus";
            start.Environment["ZAAP_RELEASE"] = "dofus3";
            start.Environment["ZAAP_INSTANCE_ID"] = instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            start.Environment["ZAAP_CAN_AUTH"] = "true";
            start.Environment.Remove("JONDO_CONTROL_TOKEN");
            start.Environment.Remove("JONDO_ACCOUNT_ROLE");
            start.Environment.Remove("JONDO_PLAYER_TOKEN");
            start.Environment.Remove(ClientModManifest.LaunchManifestEnvironmentVariable);
            // What only an edition's client gets, in case this launcher was started with it set.
            foreach (string name in EditionAssets.Append("catalogue")) start.Environment.Remove(EditionVariable + name.ToUpperInvariant());
            start.Environment.Remove(LaunchPorts.OffsetVariable);
            if (ports.Offset != 0)
                start.Environment[LaunchPorts.OffsetVariable] = ports.Offset.ToString(System.Globalization.CultureInfo.InvariantCulture);
            // The mods find the emulator's data here: an installed client is not beside the
            // emulator's folder, where JondoFix used to look for it.
            start.Environment["JONDO_EMULATOR_ROOT"] = Paths.Root;
            language = Setup.GameTextTable.Prepare(start, UI.GameLanguages.PacksFolder(installation.Executable), language,
                Path.Combine(UserDirectories.Data, "Jondo", "texts"));
            if (installation.IsWindows) start.ArgumentList.Add("-force-d3d11");
            foreach (string argument in new[] { "-screen-fullscreen", "0", "-screen-width",
                width.ToString(System.Globalization.CultureInfo.InvariantCulture), "-screen-height",
                height.ToString(System.Globalization.CultureInfo.InvariantCulture) }) start.ArgumentList.Add(argument);
            if (installation.IsWindows || preloadNativeMods)
            {
                start.ArgumentList.Add("--melonloader.hideconsole");
                start.ArgumentList.Add("--melonloader.disablestartscreen");
            }
            if (preloadNativeMods)
            {
                // Linux has no version.dll to hijack: the loader is preloaded. Relative to the
                // working directory, the client's folder, because LD_PRELOAD splits on spaces and
                // the client's folder is «Cliente 3.6.10.11». Whatever was preloaded already stays.
                string preloaded = start.Environment.TryGetValue("LD_PRELOAD", out string? other) ? other ?? "" : "";
                start.Environment["LD_PRELOAD"] = ("./" + ClientInstallation.LinuxMelonLoader + " " + preloaded).Trim();
            }
            foreach (string argument in new[] { "--port", ports.Zaap.ToString(), "--gameName", "dofus", "--gameRelease", "dofus3",
                "--instanceId", instanceId.ToString(System.Globalization.CultureInfo.InvariantCulture), "--hash", hash,
                "--canLogin", "true", "--langCode", language, "--autoConnectType", "1", "--connectionPort", ports.Game.ToString() })
                start.ArgumentList.Add(argument);
            foreach (string flag in packFlags.Split(' ', StringSplitOptions.RemoveEmptyEntries)) start.ArgumentList.Add(flag);
            if (WineClient.Runs(installation))
                WineClient.Wrap(start, installation, $"Jondo{instanceId}", width, height);
            else if (installation.IsWindows && WineClient.Hosted)
                WineClient.PrepareHosted(start);
            if (!installation.IsWindows)
            {
                string config = Path.GetFullPath(configDirectory);
                string logs = Path.GetFullPath(Path.Combine(logRoot, $"client-{instanceId}-{Guid.NewGuid():N}"));
                Directory.CreateDirectory(config);
                Directory.CreateDirectory(logs);
                start.Environment["XDG_CONFIG_HOME"] = config;
                start.Environment["ZAAP_LOGS_PATH"] = logs;
                // On a Wayland session the client's screen plugin (libScreenManagerNativeProxy) takes
                // its Wayland path when it sees WAYLAND_DISPLAY, while Unity itself draws through X11.
                // Wayland never tells a client where its window is, so TryGetCurrentDisplayIndex
                // fails, the options load asks DisplayConfiguration for display -1 and the client
                // stops on its loading screen. Without it the plugin uses X11 (XWayland) like Unity.
                start.Environment.Remove("WAYLAND_DISPLAY");
                start.ArgumentList.Add("-logFile");
                start.ArgumentList.Add(Path.Combine(logs, "player.log"));
            }
            return start;
        }

        /// <summary>
        /// The emulator's mods into the client's Mods, each when it differs from the one there.
        /// </summary>
        /// <remarks>A loaded DLL can be set aside as .old before replacing it.</remarks>
        internal static void InstallMod(string clientPath, string? emulatorRoot = null)
        {
            string clientDir = Path.GetDirectoryName(clientPath) ?? "";
            if (!Directory.Exists(Path.Combine(clientDir, "MelonLoader"))) return;
            foreach (var update in BundledClientMods.Install(emulatorRoot ?? Paths.Root, clientDir))
            {
                if (update.Error != null)
                    Console.WriteLine($"[Launcher] {update.Name} could not be updated now: {update.Error}");
                else
                    Console.WriteLine($"[Launcher] {update.Name} updated in {Path.Combine(clientDir, "Mods")}.");
            }
        }

        /// <summary>
        /// Where the Dofus client executable is, or an empty string if it does not show up.
        ///
        /// What has been chosen by hand rules, because the client need not be next to the
        /// emulator: whoever has it on another disk points to it once and that is it. If nothing is
        /// chosen —or what was chosen no longer exists— it is looked for where it has always been looked for, alongside.
        /// </summary>
        /// <param name="game">The version of the game; the one chosen in the launcher when not given.</param>
        /// <summary>
        /// The 2.07 Flash client: its folder made ready with the server and the language, and started. It asks for the
        /// account and password itself, so it takes no launch from the server.
        /// </summary>
        /// <summary>
        /// Why the server cannot have anybody play a game it reads from the client's files; null when it can. It is told
        /// where the client is and given time to read it, which it needs when it has just been opened.
        /// </summary>
        private static string? WhyNotYet(GameVersion game, string clientPath)
        {
            string State() => GameData.Of(ControlClient.Pedir("estado").Cuerpo(), game);
            bool local = UI.LauncherPreferences.ServerIsLocal;
            // A server of this machine looks for the client where the launcher says it is.
            if (local && State() is GameData.Missing && UI.LauncherPreferences.ClientExecutableRaw(game) != clientPath)
                UI.LauncherPreferences.SetClientExecutable(clientPath, game);
            string state = GameData.WaitFor(State, System.Threading.Thread.Sleep,
                missing: local ? TimeSpan.FromSeconds(15) : TimeSpan.Zero, loading: TimeSpan.FromMinutes(1));
            var language = UI.LauncherPreferences.Language;
            string name = game.IsWakfu ? "Wakfu" : "Dofus " + game.Client;
            return state switch
            {
                GameData.Missing or GameData.Failed when !local => GameDataTexts.NotHere(language, name),
                GameData.Missing => GameDataTexts.Missing(language, name),
                GameData.Failed => GameDataTexts.Failed(language, name, ""),
                GameData.Loading => GameDataTexts.Loading(language, name),
                _ => null,
            };
        }

        private static Result LaunchFlash(string clientPath, string? token)
        {
            if (!Setup.FlashClient.RunsHere)
                return new Result { Success = false, Message = UI.VersionTexts.FlashRunsOnlyOnWindows(UI.LauncherPreferences.Language) };
            if (!Setup.FlashClient.RuntimeThere)
                return new Result { Success = false, Message = UI.VersionTexts.FlashRuntimeMissing(UI.LauncherPreferences.Language) };
            if (UI.LauncherPreferences.ServerIsLocal && !ControlClient.ServidorVivo())
                return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ServidorSinResponder };
            if (WhyNotYet(GameVersion.Flash, clientPath) is { } notYet) return new Result { Success = false, Message = notYet };
            string language = UI.GameLanguages.ForLaunch(UI.LauncherPreferences.Language, UI.LauncherPreferences.GameLanguage, clientPath);
            string host = UI.LauncherPreferences.ServerIsLocal ? "127.0.0.1" : UI.LauncherPreferences.ServerHost;
            string executable = Setup.FlashClient.Prepare(clientPath, language, host);
            Setup.FlashSound.Start(System.IO.Path.GetDirectoryName(executable)!);
            var client = Setup.FlashClient.Start(executable, token);
            if (client == null) return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ClientStartFailed };
            Console.WriteLine($"[Launcher] 2.07 client started ({language}, {host}).");
            return new Result { Success = true };
        }

        /// <summary>The Wakfu client, with a launch of the server's: it takes the session from it and asks for no account.</summary>
        private static Result LaunchWakfu(string clientPath, string token)
        {
            if (!ControlClient.ServidorVivo())
                return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ServidorSinResponder };
            if (WhyNotYet(GameVersion.Wakfu, clientPath) is { } notYet) return new Result { Success = false, Message = notYet };
            string language = UI.GameLanguages.ForLaunch(UI.LauncherPreferences.Language, UI.LauncherPreferences.GameLanguage, clientPath);
            var answer = ControlClient.Pedir("lanzamiento", new { token, idioma = language });
            if (answer.Cuerpo() is not { } launch) return new Result { Success = false, Message = MensajeDeSilencio(answer) };
            if (!launch.GetProperty("bien").GetBoolean())
                return new Result { Success = false, Message = EnCristiano(launch.TryGetProperty("motivo", out var why) ? why.GetString() ?? "" : "") };

            long accountId = launch.GetProperty("cuenta").GetInt64();
            int instanceId = launch.GetProperty("instancia").GetInt32();
            string hash = launch.GetProperty("hash").GetString() ?? "";
            Action release = LaunchCleanup(accountId, instanceId, token, hash, Devolver);
            try
            {
                string host = UI.LauncherPreferences.ServerIsLocal ? "127.0.0.1" : UI.LauncherPreferences.ServerHost;
                var client = System.Diagnostics.Process.Start(Setup.WakfuClient.StartInfo(
                    System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(clientPath))!, host, language, instanceId, hash));
                if (client == null)
                {
                    release();
                    return new Result { Success = false, Message = UI.LauncherPreferences.Textos.ClientStartFailed };
                }
                _arrancadosAqui[accountId] = hash;
                client.Exited += (s, e) => release();
                client.EnableRaisingEvents = true;
                MaximizeWhenReady(client);
                Console.WriteLine($"[Launcher] Wakfu client {instanceId} started ({language}, {host}).");
                return new Result { Success = true };
            }
            catch
            {
                release();
                throw;
            }
        }

        public static string ResolveClient(GameVersion? game = null)
        {
            return ClientInstallation.Find(game ?? UI.LauncherPreferences.GameVersion)?.Executable ?? "";
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        private const int ShowMaximized = 3;

        /// <summary>
        /// Maximizes the client once it has a window. It opens at whatever size Unity has saved,
        /// which is often smaller than the screen, and the game lays its interface out against
        /// the window: part of the bottom bar ends up off the visible area.
        ///
        /// It has to be done from here rather than through a launch argument because the window
        /// does not exist yet when the process starts.
        /// </summary>
        private static void MaximizeWhenReady(System.Diagnostics.Process client)
        {
            if (!OperatingSystem.IsWindows()) return;
            System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    var deadline = DateTime.UtcNow.AddSeconds(90);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (client.HasExited) return;
                        client.Refresh();
                        if (client.MainWindowHandle != IntPtr.Zero)
                        {
                            // The window appears before Unity finishes sizing it; maximizing too
                            // early gets undone.
                            await System.Threading.Tasks.Task.Delay(2500);
                            client.Refresh();
                            if (!client.HasExited && client.MainWindowHandle != IntPtr.Zero)
                            {
                                ShowWindow(client.MainWindowHandle, ShowMaximized);
                                Console.WriteLine("[Launcher] Client window maximized.");
                            }
                            return;
                        }
                        await System.Threading.Tasks.Task.Delay(500);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Launcher] Could not maximize the client window: {ex.Message}");
                }
            });
        }

        /// <summary>Failure and exit notifications share one cleanup for this specific launch.</summary>
        internal static Action LaunchCleanup(long accountId, int instanceId, string token, string hash,
            Action<string, int, string> release)
        {
            int released = 0;
            return () =>
            {
                if (System.Threading.Interlocked.Exchange(ref released, 1) != 0) return;
                _arrancadosAqui.TryRemove(new KeyValuePair<long, string>(accountId, hash));
                release(token, instanceId, hash);
            };
        }

        /// <summary>Release with the launched account's token, never the window's current account.</summary>
        private static void Devolver(string token, int instanceId, string hash)
        {
            try { ControlClient.Pedir("fin-de-lanzamiento", new { token, instancia = instanceId, hash }); }
            catch { }
        }

        // ─── Who is playing ─────────────────────────────────────────────────────
        //
        // The window asks this many times while repainting —each row's "En juego"
        // dot, the team counter, whether a button can be pressed— and it cannot go over the wire
        // for each one. What the server said in the last status probe is kept, which is every
        // two seconds, and the reads go against that.

        private static volatile System.Collections.Generic.HashSet<long> _jugando = new();
        private static volatile int _tope = 8;

        /// <summary>How many clients the server admits at once.</summary>
        public static int MaximumClients => _tope;

        /// <summary>
        /// The clients THIS launcher has started that are still alive.
        /// </summary>
        /// <remarks>
        /// The probe arrives every two seconds and a double click does not wait two seconds. Pressing
        /// «Jugar» twice in a row ran the start twice: the second still saw the
        /// account free —because the probe had not come back yet—, launched another client, and the
        /// server rejected it with «cuenta-ya-abierta»; the launcher showed that as if the
        /// player had done something wrong.
        ///
        /// This knows it on the spot and without asking anyone: it is recorded on starting the process and
        /// removed when the process dies, which is the same event that already told the server.
        /// </remarks>
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, string> _arrancadosAqui
            = new System.Collections.Concurrent.ConcurrentDictionary<long, string>();

        /// <summary>Whether that account has a client open: what the probe said, or what we already know.</summary>
        public static bool IsActive(long accountId)
            => _jugando.Contains(accountId) || _arrancadosAqui.ContainsKey(accountId);

        public static bool HasLocallyLaunchedClients => !_arrancadosAqui.IsEmpty;

        internal static void ResetServerState()
        {
            ControlClient.Token = "";
            EsAdministrador = false;
            _jugando = new();
            _tope = UI.LauncherPreferences.MaxAccounts;
        }

        /// <summary>How many accounts are playing, without counting twice those that appear in both places.</summary>
        public static int ActiveCount
        {
            get
            {
                var todas = new System.Collections.Generic.HashSet<long>(_jugando);
                foreach (var cuenta in _arrancadosAqui.Keys) todas.Add(cuenta);
                return todas.Count;
            }
        }

        /// <summary>How many would be thrown out if the server were closed: also those who play the 2.07 client, which counts apart.</summary>
        public static int PlayingCount => new System.Collections.Generic.HashSet<long>([.. _jugando, .. _arrancadosAqui.Keys, .. _clasicos]).Count;

        private static System.Collections.Generic.HashSet<long> _clasicos = new();

        internal static void RefrescarQuienJuega(JsonElement? cuerpo)
        {
            _clasicos = cuerpo is { } answer && answer.TryGetProperty("clasicos", out var classic)
                ? [.. classic.EnumerateArray().Select(account => account.GetInt64())] : [];
            if (cuerpo == null)
            {
                // Without a server nobody is playing, and above all: not keeping the previous list, which
                // would make the window keep painting accounts "en juego" from a dead session.
                _jugando = new System.Collections.Generic.HashSet<long>();
                return;
            }

            var vistas = new System.Collections.Generic.HashSet<long>();
            if (cuerpo.Value.TryGetProperty("cuentas", out var lista))
            {
                foreach (var una in lista.EnumerateArray()) vistas.Add(una.GetInt64());
            }
            _jugando = vistas;
            if (cuerpo.Value.TryGetProperty("maximo", out var maximo)) _tope = maximo.GetInt32();
        }

        /// <summary>
        /// Whether the server is up, and in passing who is playing.
        ///
        /// It looked at two static flags —ZaapServer.IsRunning and GameServerProxy.IsRunning— which belong
        /// to the process that raised them. In the launcher they would always be false and the traffic light would say
        /// "fuera de línea" with the server perfectly alive.
        /// </summary>
        public static ServicesStatus GetStatus() => GetStatusAsync().GetAwaiter().GetResult();

        public static async Task<ServicesStatus> GetStatusAsync(CancellationToken cancel = default)
        {
            var server = UI.LauncherPreferences.ServerForRun;
            var status = await GetStatusAsync((verb, stop) => ControlClient.PedirAsync(verb, cancel: stop), cancel).ConfigureAwait(false);
            // An edition knows nothing of the other one: the classic server that opened both is asked. And the
            // editions of a server on another machine, or in a container, are not on this one's ports.
            bool here = server.IsLocal || (UI.LauncherPreferences.IsThisMachine(server.Host) && server.Ports == PublicServerPorts.Default);
            if (server.Edition != 0) status.Editions = await ControlClient.EditionsHereAsync(cancel).ConfigureAwait(false);
            else if (!here) status.Editions = [];
            return status;
        }

        internal static async Task<ServicesStatus> GetStatusAsync(
            Func<string, CancellationToken, Task<ControlClient.Respuesta>> request, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var cuerpo = (await request("estado", cancel).ConfigureAwait(false)).Cuerpo();
            cancel.ThrowIfCancellationRequested();
            var active = cuerpo == null ? null
                : (await request("activos", cancel).ConfigureAwait(false)).Cuerpo();
            cancel.ThrowIfCancellationRequested();
            RefrescarQuienJuega(active);
            if (cuerpo == null)
            {
                return new ServicesStatus { Online = false, DatabaseOk = false, ServicesListening = false };
            }

            return new ServicesStatus
            {
                Online = cuerpo.Value.GetProperty("enLinea").GetBoolean(),
                DatabaseOk = cuerpo.Value.GetProperty("base_").GetBoolean(),
                ServicesListening = cuerpo.Value.GetProperty("servicios").GetBoolean(),
                Version = cuerpo.Value.TryGetProperty("version", out var v) ? (v.GetString() ?? Version) : Version,
                Protocol = cuerpo.Value.TryGetProperty("protocolo", out var p) ? (p.GetString() ?? "") : GameVersion.Stable.Protocol,
                Editions = ControlClient.EditionsIn(cuerpo),
                Mods = cuerpo.Value.TryGetProperty("mods", out var mods) && mods.ValueKind == JsonValueKind.Object
                    ? mods.Deserialize<Dictionary<string, bool>>() : null,
            };
        }

    }
}
