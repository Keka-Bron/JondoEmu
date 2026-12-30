using System;
using System.Net;
using System.IO;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Mods;

namespace Jondo.Unity.Server.Network
{
    public static class HaapiServer
    {
        private static HttpListener? _listener;
        private static bool _isRunning;

        public static void Start(int port)
        {
            var clientMods = new ClientModCatalog(Paths.ModsDirectory, ServerSettings.Current.ServedClientMods());
            Start(port, () => clientMods);
        }

        internal static void Start(int port, Func<ClientModCatalog> clientMods, ServerModControlRoutes? modRoutes = null)
        {
            if (_isRunning) return;
            _isRunning = true;

            var listener = new HttpListener();
            _listener = listener;
            if (ServerBinding.Public)
            {
                listener.Prefixes.Add($"http://+:{port}/");
            }
            else
            {
                listener.Prefixes.Add($"http://localhost:{port}/");
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            }
            listener.Start();

            Console.WriteLine($"[+] HAAPI HTTP Server listening on port {port}");

            _ = Task.Run(async () =>
            {
                while (_isRunning && _listener == listener)
                {
                    try
                    {
                        var ctx = await listener.GetContextAsync();

                        // With a ceiling. Before, it was dispatched bare with «_ = ...», with no queue or limit,
                        // so N simultaneous requests added up their bodies in memory and their
                        // PBKDF2 in threads. The semaphore rejects nobody: it makes them wait.
                        _ = AtenderSinRuidoAsync(ctx, clientMods(), modRoutes);
                    }
                    catch (Exception ex)
                    {
                        if (!_isRunning || _listener != listener) break;
                        Console.WriteLine($"[HAAPI Error] {ex.Message}");
                    }
                }
            });
        }

        public static void Stop()
        {
            if (!_isRunning) return;
            _isRunning = false;
            _listener?.Stop();
            _listener?.Close();
            _listener = null;
        }

        /// <summary>
        /// The launcher's heartbeat: «are you there?» and «who has a client open?».
        ///
        /// The launcher window asks it every two seconds, and each round wrote four
        /// lines —the request and the body, for two routes—. That is a hundred and twenty lines per
        /// minute that say nothing, and now that the log is only seen on the server they bury
        /// what does matter: who logs in, which map is loaded, which fight starts. They are handled
        /// exactly the same; they are simply not logged.
        /// </summary>
        private static bool EsLatido(string path)
            => WebApi.Handles(path) || path == Contract.Prefijo + "estado" || path == Contract.Prefijo + "activos"
               // Reading the log, or a headless client's frames, writes nothing to it: a tool that
               // polls them would otherwise read mostly its own polling.
               || path == Contract.Prefijo + "test/logs" || path == Contract.Prefijo + "test/headless/frames";

        /// <summary>The largest thing accepted as a body. The biggest JSON of these routes does not reach 1 KB.</summary>
        private const int TopeDelCuerpo = 64 * 1024;

        /// <summary>How many requests are handled at once.</summary>
        /// <remarks>
        /// Each one can cost a PBKDF2 —210,000 rounds, some 400 ms measured— so without a ceiling
        /// a handful of simultaneous requests takes everyone's thread. Eight is ample for a
        /// control channel used by a launcher.
        /// </remarks>
        private static readonly SemaphoreSlim _aLaVez = new SemaphoreSlim(8, 8);

        /// <summary>
        /// A request whose caller hung up before the answer (HttpListenerException 64) is nobody's
        /// fault and nothing to do: it is dropped quietly instead of surfacing as an unobserved task
        /// exception, thirteen thousand of which buried the log in one afternoon.
        /// </summary>
        private static async Task AtenderSinRuidoAsync(HttpListenerContext ctx, ClientModCatalog clientMods, ServerModControlRoutes? modRoutes)
        {
            try { await AtenderConTechoAsync(ctx, clientMods, modRoutes); }
            catch (HttpListenerException) { try { ctx.Response.Abort(); } catch { } }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Console.WriteLine($"[HAAPI Error] {ex.GetType().Name}: {ex.Message}"); }
        }

        private static async Task AtenderConTechoAsync(HttpListenerContext ctx, ClientModCatalog clientMods, ServerModControlRoutes? modRoutes)
        {
            // The test routes do not wait behind the ceiling, nor hold it: a fight's «end turn» lasts
            // as long as the monsters' turns, and a few of them at once took all eight places, so a
            // client starting up waited behind them until it gave up («Failed to receive data»).
            // They cost no PBKDF2 and only answer with the test key.
            string path = ctx.Request.Url?.AbsolutePath ?? "";
            if (path.StartsWith(Contract.Prefijo + "test/", StringComparison.Ordinal))
            {
                await HandleHaapiRequestAsync(ctx, clientMods, modRoutes);
                return;
            }
            await _aLaVez.WaitAsync();
            try { await HandleHaapiRequestAsync(ctx, clientMods, modRoutes); }
            finally { _aLaVez.Release(); }
        }

        /// <summary>
        /// The body, without going over <see cref="TopeDelCuerpo"/>. Empty string if it goes over.
        /// </summary>
        /// <remarks>
        /// Looking at Content-Length is not enough: a request with Transfer-Encoding: chunked does not
        /// bring it, and then the ceiling above sees nothing to compare. Here what is really read
        /// is counted and cut.
        /// </remarks>
        private static async Task<string> LeerAcotadoAsync(HttpListenerRequest req)
        {
            var buffer = new byte[8192];
            using var acumulado = new MemoryStream();

            while (acumulado.Length <= TopeDelCuerpo)
            {
                int leidos = await req.InputStream.ReadAsync(buffer, 0, buffer.Length);
                if (leidos == 0) break;
                acumulado.Write(buffer, 0, leidos);
            }

            if (acumulado.Length > TopeDelCuerpo) return "";
            return (req.ContentEncoding ?? System.Text.Encoding.UTF8).GetString(acumulado.ToArray());
        }

        internal static async Task HandleHaapiRequestAsync(HttpListenerContext ctx, ClientModCatalog clientMods,
            ServerModControlRoutes? modRoutes = null)
        {
            var req = ctx.Request;
            var resp = ctx.Response;
            string path = req.Url?.AbsolutePath ?? "/";
            string clientIp = TrustedProxies.Current.ClientOf(req.RemoteEndPoint.Address, req.Headers["X-Forwarded-For"]);
            if (req.HttpMethod == "GET" && path.StartsWith("/ascension/seed.", StringComparison.Ordinal)
                && path.EndsWith(".png", StringComparison.Ordinal) && Mods.AscensionMod.Enabled)
            {
                using var icon = typeof(Mods.AscensionMod).Assembly.GetManifestResourceStream("Jondo.Ascension.png")!;
                resp.ContentType = "image/png";
                resp.ContentLength64 = icon.Length;
                resp.Headers["Cache-Control"] = "public, max-age=86400";
                await icon.CopyToAsync(resp.OutputStream);
                resp.Close();
                return;
            }
            bool latido = EsLatido(path);
            if (path != "/" && !latido)
            {
                Console.WriteLine($"[HAAPI] {req.HttpMethod} {path} from {clientIp}");
            }

            // The launcher is no longer a web page: it is the native window in the UI folder. All
            // that is left here are the icons, which a stray request still asks for.
            if (path == "/favicon.ico" || path == "/icon.ico")
            {
                await ServeLauncherIconAsync(path == "/icon.ico" ? "icon.ico" : "favicon.ico", resp);
                return;
            }

            // The body, with a ceiling and BEFORE deciding whether the route asks for a token. That order cannot be
            // changed —there are routes that ask for none, like /api/estado— so the ceiling is the only
            // defence: without it, ReadToEndAsync swallows whatever it is sent. HttpListener does not bound the
            // body on its own (http.sys's MaxRequestBytes is for the request line and
            // the headers, not for the entity), and ReadToEndAsync accumulates in a StringBuilder and
            // then does ToString(), so the memory peak is on the order of four times what was
            // sent. 64 KB is more than enough for the biggest JSON of these routes.
            string body = "";
            if (req.HasEntityBody)
            {
                if (req.ContentLength64 > TopeDelCuerpo)
                {
                    Console.WriteLine($"[HAAPI] Body of {req.ContentLength64} bytes from {clientIp}: " +
                                      $"over the cap of {TopeDelCuerpo}. 413.");
                    resp.StatusCode = 413;
                    resp.Close();
                    return;
                }

                body = await LeerAcotadoAsync(req);
                if (body.Length == 0 && req.ContentLength64 != 0)
                {
                    resp.StatusCode = 413;
                    resp.Close();
                    return;
                }

                if (body.Length > 0 && body.Length < 1000 && !latido)
                    Console.WriteLine($"[HAAPI]  body: {Censura.Cuerpo(body)}");
            }

            // The launcher's control routes. They were here, were deleted when moving to the native
            // window —"dead weight with an open door on top"— and come back now that the launcher
            // is another process and cannot call anyone through memory.
            //
            // Account tokens authorize session routes; ConRol also checks the administrator role.
            if (path.StartsWith(ClientModManifest.Route + "/", StringComparison.Ordinal))
            {
                await ServeClientModAsync(path[(ClientModManifest.Route.Length + 1)..], req.HttpMethod, resp, clientMods);
                return;
            }

            if (WebApi.Handles(path))
            {
                var web = await WebApi.RespondAsync(WebApi.Read(req.HttpMethod, path, req.QueryString,
                    req.Headers["Authorization"], body, clientIp));
                byte[] webBody = System.Text.Encoding.UTF8.GetBytes(web.Json);
                resp.StatusCode = web.Status;
                resp.ContentType = "application/json; charset=utf-8";
                resp.Headers["Cache-Control"] = "no-store";
                resp.ContentLength64 = webBody.Length;
                await resp.OutputStream.WriteAsync(webBody);
                resp.Close();
                return;
            }

            var deControl = ControlApi.Responder(path, req.HttpMethod, body, clientIp, clientMods, modRoutes);
            if (deControl != null)
            {
                byte[] cuerpo = System.Text.Encoding.UTF8.GetBytes(deControl.Value.Json);
                resp.StatusCode = deControl.Value.Codigo;
                resp.ContentType = "application/json; charset=utf-8";
                if (path == ClientModManifest.Route)
                {
                    resp.Headers["Cache-Control"] = "no-store";
                    if (resp.StatusCode == 405) resp.AddHeader("Allow", "GET");
                }
                resp.ContentLength64 = cuerpo.Length;
                await resp.OutputStream.WriteAsync(cuerpo, 0, cuerpo.Length);
                resp.Close();
                return;
            }

            try
            {
                if (BakHttpApi.Handles(path))
                {
                    // The native Bourse aux Kamas belongs to the authenticated launch;
                    // never accept caller-supplied account IDs as authorization.
                    long bakAccount = ResolveRequestAccount(req, "", out _);
                    var bak = await BakHttpApi.RespondAsync(path, req.HttpMethod, body, req.QueryString,
                        bakAccount);
                    byte[] bakBody = System.Text.Encoding.UTF8.GetBytes(bak.Json);
                    resp.StatusCode = bak.StatusCode;
                    resp.ContentType = "application/json; charset=utf-8";
                    resp.Headers["Cache-Control"] = "no-store";
                    resp.ContentLength64 = bak.StatusCode == 204 ? 0 : bakBody.Length;
                    if (bak.StatusCode != 204) await resp.OutputStream.WriteAsync(bakBody);
                    return;
                }
                if (ShopHttpApi.Handles(path))
                {
                    // Shop identity comes from a registered native/launcher token, never a body
                    // account id or a guessed default. An unauthenticated catalogue also fails closed.
                    long shopAccount = ResolveRequestAccount(req, "", out string shopToken);
                    var shop = await ShopHttpApi.RespondAsync(path, req.HttpMethod, body, req.QueryString,
                        shopAccount, authenticatedToken: shopToken);
                    byte[] shopBody = System.Text.Encoding.UTF8.GetBytes(shop.Json);
                    resp.StatusCode = shop.StatusCode;
                    resp.ContentType = "application/json; charset=utf-8";
                    resp.Headers["Cache-Control"] = "no-store";
                    resp.ContentLength64 = shop.StatusCode == 204 ? 0 : shopBody.Length;
                    if (shop.StatusCode != 204) await resp.OutputStream.WriteAsync(shopBody);
                    return;
                }
                long accountId = ResolveRequestAccount(req, body);
                string json = RouteHaapi(path, req.HttpMethod, body, accountId, req.QueryString[Launcher.LaunchPorts.OffsetQuery]);
                byte[] buf = System.Text.Encoding.UTF8.GetBytes(json);
                resp.StatusCode = 200;
                resp.ContentType = "application/json; charset=utf-8";
                resp.ContentLength64 = buf.Length;
                
                resp.AddHeader("Access-Control-Allow-Origin", "*");
                resp.AddHeader("Access-Control-Allow-Headers", "Content-Type, Authorization, apikey");
                await resp.OutputStream.WriteAsync(buf, 0, buf.Length);
            }
            catch (NotImplementedException nie)
            {
                Console.WriteLine($"[HAAPI]  !! Unhandled endpoint: {nie.Message}");
                resp.StatusCode = 404;
                byte[] buf = System.Text.Encoding.UTF8.GetBytes($"{{\"error\":\"Not implemented: {nie.Message}\"}}");
                resp.ContentLength64 = buf.Length;
                await resp.OutputStream.WriteAsync(buf, 0, buf.Length);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[HAAPI]  !! Error: {ex.Message}");
                resp.StatusCode = 500;
            }
            finally
            {
                resp.OutputStream.Close();
            }
        }

        private static async Task ServeClientModAsync(string name, string method, HttpListenerResponse response,
            ClientModCatalog clientMods)
        {
            bool streaming = false;
            try
            {
                if (method != "GET")
                {
                    response.StatusCode = 405;
                    response.AddHeader("Allow", "GET");
                    return;
                }

                using var file = clientMods.OpenDownload(name);
                if (file == null)
                {
                    response.StatusCode = 404;
                    return;
                }

                response.ContentType = "application/octet-stream";
                response.ContentLength64 = file.Length;
                response.Headers["Cache-Control"] = "no-store";
                streaming = true;
                await file.CopyToAsync(response.OutputStream);
                streaming = false;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or HttpListenerException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[Control] Client mod download interrupted: {ex.Message}");
                if (streaming) response.Abort();
                else response.StatusCode = 503;
            }
            finally
            {
                if (!streaming) response.Close();
            }
        }

        /// <summary>
        /// One of the two icons, out of launcher_assets. The caller names it with a literal, never
        /// with the path asked for, so nothing from the request reaches the disk.
        /// </summary>
        private static async Task ServeLauncherIconAsync(string filename, HttpListenerResponse resp)
        {
            string assetsDir = Path.Combine(Paths.Root, "launcher_assets");
            string filePath = Path.Combine(assetsDir, filename);
            if (!File.Exists(filePath))
            {
                filePath = Path.Combine(assetsDir, "favicon.ico");
            }

            if (File.Exists(filePath))
            {
                byte[] fileBytes = await File.ReadAllBytesAsync(filePath);
                resp.StatusCode = 200;
                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                resp.ContentType = ext switch
                {
                    ".html" => "text/html; charset=utf-8",
                    ".png" => "image/png",
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".css" => "text/css",
                    ".js" => "application/javascript",
                    _ => "application/octet-stream"
                };
                resp.ContentLength64 = fileBytes.Length;
                resp.AddHeader("Access-Control-Allow-Origin", "*");
                await resp.OutputStream.WriteAsync(fileBytes, 0, fileBytes.Length);
            }
            else
            {
                resp.StatusCode = 404;
            }
            resp.OutputStream.Close();
        }

        internal static string RouteHaapi(string path, string method, string body, long accountId, string? portOffset = null)
        {
            if (method == "OPTIONS") return "{}";

            if (method == "GET" && path == "/config/dofus3.json")
                return Dofus3ConfigResponse(TemporisHost.PortsForClient(Launcher.LaunchPorts.ReadOffset(portOffset)));

            if (method == "POST" && (path == "/json/Ankama/v5/Api/Connect" || path == "/json/Ankama/v5/Account/ApiKey" || path == "/json/Ankama/v5/Account/CreateApiKey"))
                return TokenResponse(accountId);

            if (method == "GET" && path.StartsWith("/json/Ankama/v5/Account/GetAccount"))
                return AccountResponse(accountId);

            if (method == "GET" && path == "/json/Ankama/v5/Game/ServerList")
                return GameServerListResponse(accountId);

            if (method == "POST" && path == "/json/Ankama/v5/Api/GameToken")
                return GameTokenResponse(accountId);

            if (method == "POST" && path == "/json/Ankama/v5/Game/SelectServer")
                return SelectServerResponse(accountId);

            // The polls and the news of the game are lists: with an object in their place the client
            // logs an error for each on every login. There are none here.
            if (method == "GET" && (path == "/json/Ankama/v5/Cms/PollInGame/Get" || path == "/json/Ankama/v5/Cms/Items/GetFeeds"))
                return "[]";

            // Return a tolerant empty JSON response for any other unhandled endpoint
            // (e.g. telemetries like SendEvent) to prevent client-side promise rejection crashes.
            return "{}";
        }

        /// <summary>
        /// The configuration the client reads before it talks to anything else.
        /// </summary>
        /// <remarks>
        /// shopiDofusUrl used to point at the real https://shop-api.ankama.com, which this client
        /// cannot reach. It is aimed at our own HAAPI so that nothing here depends on a host that
        /// is not there, and it stays that way, but it settles nothing: it went in as a probe and
        /// the probe came back empty.
        ///
        /// The idea was that the tooltip on the greyed "create a character" button offers to sell
        /// extra character slots in the shop, so the client might ask the shop which slots the
        /// account owns. It does not. With the url pointing here, a full run from the launcher to
        /// the character screen asked for seven routes and not one of them was a shop route:
        ///
        /// <code>
        ///   GET  /config/dofus3.json            POST /api/lanzamiento
        ///   POST /api/recordar-token            POST /api/fin-de-lanzamiento
        ///   POST /json/Ankama/v5/Game/SendEvent
        ///   GET  /json/Ankama/v5/Cms/PollInGame/Get
        ///   GET  /json/Ankama/v5/Cms/Items/GetFeeds
        /// </code>
        ///
        /// Which is worth more than the hypothesis it killed: the client asks HTTP for no account
        /// state at all -- not GetAccount, not ServerList, not GameToken. Every number it has about
        /// the account arrives over 5555, and that message is already equivalent to the real one.
        ///
        /// What has been ruled out by measurement, all against the captures in
        /// "Wireshark captures from real game/Autenticacion-Servidor-Personaje": the authentication
        /// reply is now equivalent to the real one field for field -- the same fourteen servers
        /// with the same types (290 is type 1, "classic", not a mono-account type), the same slot
        /// table of types 0 to 6 with five each, a subscription date the client accepts, and a kvi
        /// that in every real capture carries character records and nothing else. The real account
        /// holds ten characters across six servers with the button ACTIVE.
        /// </remarks>
        /// <param name="ports">The loopback ports of the client that asks (<see cref="TemporisHost.PortsForClient(long)"/>).</param>
        internal static string Dofus3ConfigResponse(Launcher.LaunchPorts ports) => $$"""
        {
            "gameAppId": 1,
            "connectionHosts": [
                "JMBouftou:127.0.0.1:{{ports.Game}}"
            ],
            "buildType": "release",
            "chatAppId": 99,
            "chatServerHost": "127.0.0.1",
            "chatServerPort": {{ports.Chat}},
            "versionFileUrl": "",
            "haapiAnkamaUrl": "{{ports.HaapiUrl}}/json/Ankama/v5/",
            "haapiDofusUrl": "{{ports.HaapiUrl}}/json/Dofus/v3/",
            "shopiDofusUrl": "{{ports.HaapiUrl}}/json/Shop/v1",
            "webShopDofusUrl": "https://store.ankama.com/",
            "gamesActivityDescriptorUrl": "https://launcher.cdn.ankama.com/configs/useractivities.json",
            "avatarUrlFormat": "https://avatar.ankama.lan/users/{0}.png",
            "dofusWebsiteUrl": "https://www.dofus.com",
            "local": {
                "build_override": "3.6.4",
                "cdn_override": "https://dofus2.cdn.ankama.com",
                "client_override": "es"
            },
            "login": {
                "ports": [{{ports.Game}}],
                "hosts": ["127.0.0.1"]
            }
        }
        """;

        private static string TokenResponse(long accountId)
        {
            string token = Guid.NewGuid().ToString("N");
            ClientLaunchRegistry.RegisterToken(accountId, token);
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                token,
                key = token,
                expiration = "2035-01-01T00:00:00Z"
            });
        }

        private static string AccountResponse(long accountId)
        {
            var account = DatabaseManager.GetAccountById(accountId);
            long accId = account?.Id ?? 0;
            string login = account?.Login ?? "unknown";
            string nick = account?.Nickname ?? "Jondo";

            return $@"{{
                ""id"": {accId},
                ""login"": ""{login}"",
                ""nickname"": ""{nick}"",
                ""tag"": ""2026"",
                ""security"": [],
                ""added_date"": ""2026-06-22T00:00:00Z"",
                ""locked"": false,
                ""parental_control"": false,
                ""avatar"": ""0"",
                ""fb_id"": null,
                ""anonymous"": false,
                ""steam_id"": null,
                ""google_id"": null,
                ""apple_id"": null,
                ""email"": ""{login}@emulator.com"",
                ""lang"": ""es"",
                ""country"": ""ES"",
                ""pioneer"": false
            }}";
        }

        /// <summary>
        /// Server list over HTTP. It comes from the same table as the protocol one, so that both
        /// say the same thing: this one used to advertise a server the other did not even have.
        /// The status here is what decides how each server is drawn on the selection screen; only
        /// the open one is reported as online.
        /// </summary>
        private static string GameServerListResponse(long accountId)
        {
            var characters = DatabaseManager.GetCharactersByAccountId(accountId);

            var servers = new List<object>();
            foreach (var server in DatabaseManager.ServersShownTo(DatabaseManager.GetServers(), characters))
            {
                int charactersOnServer = 0;
                foreach (var c in characters)
                {
                    if (c.ServerId == server.Id) charactersOnServer++;
                }

                servers.Add(new
                {
                    id = server.Id,
                    name = server.Name,
                    type = server.Type,
                    status = server.Status,
                    completion = 1,
                    is_mono = false,
                    characters = charactersOnServer,
                    date = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ")
                });
            }

            return System.Text.Json.JsonSerializer.Serialize(new { servers });
        }

        private static string GameTokenResponse(long accountId)
        {
            if (accountId <= 0) throw new InvalidOperationException("No account token was supplied to HAAPI.");
            string token = Guid.NewGuid().ToString("N");
            DatabaseManager.SetGameToken(accountId, token);
            ClientLaunchRegistry.RegisterToken(accountId, token);

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                token = token,
                server = new { host = "127.0.0.1", port = ClientLaunchRegistry.PortsOf(accountId).Game }
            });
        }

        /// <summary>
        /// Choosing a server: returns the token the client will connect to the game server with.
        /// </summary>
        /// <remarks>
        /// THE TOKEN IS REGISTERED, which is what was missing here. It is the same bug the kqr of
        /// going back had: an identifier was minted, sent to the client and not stored
        /// anywhere, so when the client presented it nobody recognised it and its
        /// connection was closed.
        ///
        /// That one was discovered because the player stepped on it; this one NOBODY steps on with this
        /// client -in the 6,803 lines of the log and its twenty starts, this route and the
        /// GameToken one have zero visits; the only /json/ it asks for are Cms/PollInGame/Get,
        /// Cms/Items/GetFeeds and Game/SendEvent-. So it is the same broken door waiting for
        /// someone to open it, not a bug being seen. It is fixed the same way.
        ///
        /// With the account at zero nothing is registered: it would be leaving a valid token with no owner.
        /// </remarks>
        private static string SelectServerResponse(long accountId)
        {
            string token = Guid.NewGuid().ToString("N");

            if (accountId > 0)
            {
                DatabaseManager.SetGameToken(accountId, token);
                ClientLaunchRegistry.RegisterToken(accountId, token);
            }
            else
            {
                Console.WriteLine("[HAAPI] SelectServer without an identified account: the token " +
                                  "returned is not registered and the connection will be rejected.");
            }

            return System.Text.Json.JsonSerializer.Serialize(new
            {
                token,
                server = new { host = "127.0.0.1", port = ClientLaunchRegistry.PortsOf(accountId).Game }
            });
        }

        private static long ResolveRequestAccount(HttpListenerRequest request, string body)
            => ResolveRequestAccount(request, body, out _);

        private static long ResolveRequestAccount(HttpListenerRequest request, string body, out string authenticatedToken)
        {
            authenticatedToken = "";
            var candidates = new List<string?>
            {
                request.Headers["Authorization"],
                request.Headers["apikey"],
                request.QueryString["token"],
                request.QueryString["apikey"]
            };

            foreach (string? raw in candidates)
            {
                string candidate = raw?.Trim() ?? "";
                if (candidate.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                    candidate = candidate.Substring(7).Trim();
                long accountId = ClientLaunchRegistry.ResolveToken(candidate);
                if (accountId > 0)
                {
                    authenticatedToken = candidate;
                    return accountId;
                }
            }

            // Some HAAPI calls carry their token in a small JSON body rather than a header.
            if (!string.IsNullOrWhiteSpace(body))
            {
                try
                {
                    using var document = System.Text.Json.JsonDocument.Parse(body);
                    foreach (var property in document.RootElement.EnumerateObject())
                    {
                        if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String) continue;
                        if (!property.Name.Contains("token", StringComparison.OrdinalIgnoreCase) &&
                            !property.Name.Contains("key", StringComparison.OrdinalIgnoreCase)) continue;
                        string candidate = property.Value.GetString() ?? "";
                        long accountId = ClientLaunchRegistry.ResolveToken(candidate);
                        if (accountId > 0)
                        {
                            authenticatedToken = candidate;
                            return accountId;
                        }
                    }
                }
                catch { }
            }
            return 0;
        }
    }
}
