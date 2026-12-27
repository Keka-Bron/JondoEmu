using System;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Network
{
    /// <summary>
    /// The launcher's side of the control channel: it talks to the server over HTTP.
    ///
    /// Everything goes through here, even when the server is on this same machine. A single path instead of
    /// two —«if it is local I call the method, and if not, over the wire»— because the path only
    /// used sometimes is the one that breaks without anyone noticing.
    ///
    /// Commands retain their synchronous API for existing background callers. Periodic status
    /// requests use the asynchronous, cancellable API so network delays never block the window.
    /// </summary>
    public static class ControlClient
    {
        // ─── The timeouts, each with its name and its reason ────────────────────
        //
        // There was a single one, of four seconds, for everything. Four seconds are plenty to
        // ask for the status and are TOO FEW to log in while the server is reading the maps:
        // that was the «el servidor no responde» that came out when logging in right after starting it,
        // with a server that was perfectly fine. A timeout without a name ends up used for everything and
        // being wrong for almost everything.

        /// <summary>Probing whether anyone is there. Short on purpose: it only asks and hangs up.</summary>
        public static readonly TimeSpan PlazoDeSondeo = TimeSpan.FromSeconds(2);

        /// <summary>A normal order —log in, create an account, launch—, which touches the database.</summary>
        public static readonly TimeSpan PlazoDeOrden = TimeSpan.FromSeconds(15);

        /// <summary>
        /// How long to wait for a freshly started server to answer for the first time.
        /// </summary>
        /// <remarks>
        /// Ninety seconds, which is what it takes from cold: it reads the base, the managers and the maps
        /// before opening a single port. It is not the timeout of a request but that of the loop that
        /// insists; each attempt inside uses <see cref="PlazoDeSondeo"/>.
        /// </remarks>
        public static readonly TimeSpan PlazoDeArranque = TimeSpan.FromSeconds(90);

        /// <summary>
        /// Each timeout, its client.
        /// </summary>
        /// <remarks>
        /// HttpClient fixes the timeout on being built and does not allow changing it once
        /// something has been sent, so there is one per timeout. They are two objects for the whole life of the process,
        /// not one per request, which is what has to be avoided with HttpClient.
        /// </remarks>
        private static readonly HttpClient ClienteDeSondeo = new HttpClient { Timeout = PlazoDeSondeo };
        private static readonly HttpClient ClienteDeOrden = new HttpClient { Timeout = PlazoDeOrden };

        /// <summary>The verbs that only ask, and that is why they go with the short timeout.</summary>
        private static readonly System.Collections.Generic.HashSet<string> SóloPreguntan =
            new(StringComparer.OrdinalIgnoreCase) { "estado", "activos", "recordar-token" };

        /// <summary>
        /// The session one talks with, or an empty string if nobody has logged in yet.
        ///
        /// It goes in every request: since the server checks roles, it is what says WHO asks
        /// for things. Before, this was done by a machine secret, which is no use as soon as the
        /// launcher is on someone else's computer.
        /// </summary>
        public static string Token { get; set; } = "";

        /// <summary>
        /// No server at all: every request comes back as silence, as with the server down.
        /// </summary>
        /// <remarks>
        /// For the tests that open the window. Opening it asks for the status, the stored sessions
        /// and their characters, and those tests asked whatever server was running on the machine
        /// -- with the player's own stored sessions, which it then logged as unknown.
        /// </remarks>
        internal static bool Offline { get; set; }

        /// <summary>
        /// Which server one talks to.
        ///
        /// It comes from the preferences, not from a literal: by default this same machine —playing
        /// locally— and if not, the address put in the drop-down, which can be that of
        /// another computer over Hamachi or that of a VPS.
        /// </summary>
        public static string Base => UI.LauncherPreferences.ServerApiUri
            .GetLeftPart(UriPartial.Authority);

        /// <summary>What the server answered, or silence if nobody was there.</summary>
        public readonly struct Respuesta
        {
            public Respuesta(bool llego, int codigo, string json)
            {
                Llego = llego; Codigo = codigo; Json = json;
            }

            /// <summary>False when there was no answer: there is no server, or it does not answer in time.</summary>
            public bool Llego { get; }
            public int Codigo { get; }
            public string Json { get; }

            public bool Bien => Llego && Codigo == 200;

            public JsonElement? Cuerpo()
            {
                if (!Bien || Json.Length == 0) return null;
                try { return JsonDocument.Parse(Json).RootElement.Clone(); }
                catch { return null; }
            }
        }

        /// <summary>
        /// Sends an order using the supplied account token or the window's current session.
        /// </summary>
        public static Respuesta Pedir(string verbo, object? cuerpo = null)
            => PedirEn(Base, verbo, cuerpo);

        // A paid operation stays bound to the server selected when its dialog was opened.
        internal static Respuesta PedirEn(string origin, string verbo, object? cuerpo = null)
        {
            if (Offline) return new Respuesta(false, 0, "");
            try
            {
                using var peticion = CrearPeticion(origin, verbo, cuerpo);
                var cliente = SóloPreguntan.Contains(verbo) ? ClienteDeSondeo : ClienteDeOrden;
                using var respuesta = cliente.Send(peticion);
                string texto = respuesta.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return new Respuesta(true, (int)respuesta.StatusCode, texto);
            }
            catch
            {
                // There is no server on the other side, or it has not answered in time. It is not an error to
                // shout about: it is the normal situation while the server starts.
                return new Respuesta(false, 0, "");
            }
        }

        public static Task<Respuesta> PedirAsync(string verbo, object? cuerpo = null,
            CancellationToken cancel = default)
            => Offline ? Task.FromResult(new Respuesta(false, 0, "")) : PedirEnAsync(Base, verbo, cuerpo, cancel);

        internal static async Task<Respuesta> PedirEnAsync(string origin, string verbo, object? cuerpo = null,
            CancellationToken cancel = default, bool includeSession = true)
        {
            try
            {
                using var peticion = CrearPeticion(origin, verbo, cuerpo, includeSession);
                var cliente = SóloPreguntan.Contains(verbo) ? ClienteDeSondeo : ClienteDeOrden;
                using var respuesta = await cliente.SendAsync(peticion, cancel).ConfigureAwait(false);
                string texto = await respuesta.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
                return new Respuesta(true, (int)respuesta.StatusCode, texto);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                Program.LogDebug($"[Launcher] Control request {verbo} timed out.");
                return new Respuesta(false, 0, "");
            }
            catch (HttpRequestException ex)
            {
                Program.LogDebug($"[Launcher] Control request {verbo} failed: {ex.Message}");
                return new Respuesta(false, 0, "");
            }
        }

        private static HttpRequestMessage CrearPeticion(string origin, string verbo, object? cuerpo, bool includeSession = true)
            => new(HttpMethod.Post, origin + Contract.Prefijo + verbo)
            {
                Content = new StringContent(ConElToken(cuerpo, includeSession), Encoding.UTF8, "application/json"),
            };

        /// <summary>
        /// The request's body, with the session token put inside.
        ///
        /// It is put here and not in each call so that it cannot be forgotten in any: if it is missing, the
        /// server answers 401 and the launcher is left dumbfounded without saying why. If the caller already
        /// brings its own token —the case of starting a client of a specific account of the
        /// team— it sends its own, which need not be the window's session one.
        /// </summary>
        private static string ConElToken(object? cuerpo, bool includeSession)
        {
            var campos = new System.Collections.Generic.Dictionary<string, object?>();
            if (cuerpo != null)
            {
                using var doc = JsonDocument.Parse(JsonSerializer.Serialize(cuerpo));
                foreach (var campo in doc.RootElement.EnumerateObject())
                {
                    campos[campo.Name] = campo.Value.ValueKind switch
                    {
                        JsonValueKind.String => campo.Value.GetString(),
                        JsonValueKind.Number => campo.Value.GetInt64(),
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => campo.Value.ToString(),
                    };
                }
            }

            if (!campos.ContainsKey("token") || campos["token"] is not string suyo || suyo.Length == 0)
            {
                campos["token"] = includeSession ? Token : "";
            }
            return JsonSerializer.Serialize(campos);
        }

        internal static async Task<bool> ProbeAsync(Uri server, CancellationToken cancel)
        {
            var response = await PedirEnAsync(server.GetLeftPart(UriPartial.Authority), "estado",
                cancel: cancel, includeSession: false).ConfigureAwait(false);
            var body = response.Cuerpo();
            return body.HasValue && body.Value.ValueKind == JsonValueKind.Object
                && body.Value.TryGetProperty("enLinea", out var online)
                && online.ValueKind == JsonValueKind.True;
        }

        /// <summary>
        /// Is anyone on the other side? It is the check before starting a client.
        ///
        /// It matters more than it seems: the client mod decides ONLY once, on starting, whether
        /// to redirect to the emulator, and it decides by probing this very port with 100 ms of patience.
        /// If it does not answer, the client gives no error: it goes to Ankama's servers. So
        /// before launching one has to know that 8888 is really answering.
        /// </summary>
        public static bool ServidorVivo()
        {
            var estado = Pedir("estado");
            return estado.Bien;
        }

        /// <summary>Whether that address on this machine is the edition it should be, up and answering.</summary>
        internal static async Task<bool> IsEditionAsync(int season, CancellationToken cancel)
        {
            var body = await ReadStatusAsync(TemporisEditions.PortsOf(season).HaapiUri(Contract.LocalIp), cancel).ConfigureAwait(false);
            return body.HasValue && body.Value.TryGetProperty("temporis", out var said)
                && said.ValueKind == JsonValueKind.Number && said.TryGetInt32(out int which) && which == season;
        }

        /// <summary>The editions the classic server of this machine says it has open.</summary>
        internal static async Task<int[]> EditionsHereAsync(CancellationToken cancel)
            => EditionsIn(await ReadStatusAsync(PublicServerPorts.Default.HaapiUri(Contract.LocalIp), cancel).ConfigureAwait(false));

        internal static int[] EditionsIn(JsonElement? status)
        {
            if (status is not { ValueKind: JsonValueKind.Object } body || !body.TryGetProperty("ediciones", out var list)
                || list.ValueKind != JsonValueKind.Array) return [];
            return list.EnumerateArray().Where(one => one.ValueKind == JsonValueKind.Number)
                .Select(one => one.TryGetInt32(out int season) ? season : 0)
                .Where(TemporisEditions.All.Contains).Distinct().Order().ToArray();
        }

        private static async Task<JsonElement?> ReadStatusAsync(Uri server, CancellationToken cancel)
        {
            if (Offline) return null;
            var response = await PedirEnAsync(server.GetLeftPart(UriPartial.Authority), "estado",
                cancel: cancel, includeSession: false).ConfigureAwait(false);
            return response.Cuerpo() is { ValueKind: JsonValueKind.Object } body ? body : null;
        }

        /// <summary>
        /// Whether the server this machine starts is up: the one in use, or for an edition the classic one it is a
        /// child of, which is what has to be started for the edition to open.
        /// </summary>
        public static bool HostAlive()
            => UI.LauncherPreferences.ServerForRun.Edition == 0 ? ServidorVivo()
                : ReadStatusAsync(PublicServerPorts.Default.HaapiUri(Contract.LocalIp), CancellationToken.None)
                    .GetAwaiter().GetResult() != null;

        /// <summary>Waits for this machine's server to answer, up to a cap. Returns whether it managed to.</summary>
        public static bool EsperarAlServidor(TimeSpan tope)
        {
            var hasta = DateTime.UtcNow + tope;
            while (DateTime.UtcNow < hasta)
            {
                if (HostAlive()) return true;
                System.Threading.Thread.Sleep(250);
            }
            return false;
        }
    }
}
