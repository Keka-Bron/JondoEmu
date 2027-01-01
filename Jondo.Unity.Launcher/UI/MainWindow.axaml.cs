using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher.UI.Widgets;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// The launcher's window.
    /// </summary>
    /// <remarks>
    /// It is the same interface as always —the login card over the background drawing, with its
    /// music— rewritten in Avalonia. What is seen does not change; what changes is that it no longer has to be
    /// painted by hand:
    ///
    ///   - layout is done by StackPanel and Grid, and with it go the 250 lines of LayOutCard
    ///     and its Px() multiplying each measure by the DPI
    ///   - the transparency is composed by Avalonia, and with it goes the shared background bitmap
    ///   - the background cropped «background-size: cover» style is Stretch="UniformToFill"
    ///
    /// What really is different are two things, and both for the better. The first: logging in and
    /// registering no longer block the window; they go through <see cref="Task.Run(Action)"/> and meanwhile
    /// the buttons grey out. Before, the HTTP call was made on the interface thread with a
    /// clock cursor, and a slow server left the window frozen. The second: the stored accounts
    /// go encrypted, see <see cref="Security.SecretStore"/>.
    /// </remarks>
    public sealed partial class MainWindow : Window
    {
        private sealed class TeamAccount
        {
            public long AccountId { get; init; }
            public string Login { get; set; } = "";
            public string Token { get; set; } = "";
            public string Nickname { get; set; } = "";
            public string RefreshToken { get; set; } = "";
            public long ExpiresAtUnix { get; set; }
            public bool Selected { get; set; }

            /// <summary>
            /// The server refused its stored session: it stays in the team, to be logged in again,
            /// but nothing is asked or launched with its token.
            /// </summary>
            public bool SessionExpired { get; set; }

            /// <summary>The character shown in the row, once the server has said so.</summary>
            public LauncherService.Character? Personaje { get; set; }

            /// <summary>Its portrait, drawn with the client's bones. Null until there is one.</summary>
            public Avalonia.Media.Imaging.Bitmap? Retrato { get; set; }
        }

        private readonly List<TeamAccount> _cuentas = new();
        private readonly DispatcherTimer _reloj = new() { Interval = TimeSpan.FromSeconds(2) };
        private CancellationTokenSource _statusStop = new();
        private CancellationTokenSource _accountsStop = new();
        private Task _statusTask = Task.CompletedTask;
        private Task _accountsTask = Task.CompletedTask;
        private bool _windowClosed;
        private bool _statusPolling;

        /// <summary>The launcher's three screens.</summary>
        /// <remarks>
        /// Before there were none: logging in, the team, the language, the music, the client's path and
        /// the server's status were stacked in the same 350-pixel column, and the
        /// screen to show was decided with an «I have logged in or not» boolean. That leaves the
        /// settings —things touched once— competing for space with the play button.
        /// </remarks>
        private enum Seccion { Jugar, Noticias, Mods, Cuentas, Ajustes }

        private Seccion _seccion = Seccion.Jugar;
        private bool _servidorEnLinea;
        private bool _modoRegistro;
        private bool _ocupado;
        private Language _idioma;
        private LauncherTexts _textos;
        private MusicPlayer? _musica;
        private string _firmaDeActivas = "";

        /// <summary>One line of the game languages' dropdown. An empty code is "the launcher's".</summary>
        private sealed record IdiomaDelJuego(string Codigo, string Bandera, string Nombre)
        {
            /// <summary>What a screen reader says for the line: its name, not the record.</summary>
            public override string ToString() => Nombre;
        }

        /// <summary>While the dropdown is being refilled, its SelectionChanged is not the player's.</summary>
        private bool _rellenandoIdiomas;

        /// <summary>The languages the launcher itself speaks, in the order its dropdown lists them.</summary>
        private static readonly Language[] IdiomasDelLanzador = { Language.Es, Language.En, Language.Fr, Language.Pt, Language.Ru };

        /// <summary>Whoever draws the portraits, taking them from the Dofus client's bones.</summary>
        /// <remarks>
        /// It is the same one Studio uses for the maps' NPCs. It keeps inside what it has already
        /// drawn, so one per window and not one per row. It is closed when the window closes.
        /// </remarks>
        private readonly Jondo.Unity.Sprites.NpcSprites _retratos = new()
        {
            // Four times the slot. The drawer smooths nothing —one sample per pixel— so
            // at the card's height the edges came out jagged; drawing big and letting
            // Avalonia shrink it, the shrinking acts as smoothing. It sets the direction on its own:
            // facing front, which is what is asked of a portrait.
            Height = 256,
        };

        public MainWindow()
        {
            _idioma = LauncherPreferences.Language;
            _textos = LauncherTexts.Get(_idioma);

            InitializeComponent();
            SizeChanged += (_, _) => RefrescarEstado();
            CampoServidorAjustes.PropertyChanged += OnServerConnectionPropertyChanged;
            HaapiPortField.PropertyChanged += OnServerConnectionPropertyChanged;
            PrepareServerSelector();
            NativeClientSettings.IsVisible = OperatingSystem.IsLinux();
            ClientConfigPath.Text = LauncherPreferences.ClientConfigDirectory;
            NativeClientMods.IsChecked = LauncherPreferences.NativeClientModsEnabled;

            // The flag and the name; the same template draws the closed box, so the chosen one
            // shows with its flag too. Both dropdowns, the launcher's and the game's, share it.
            var conBandera = new FuncDataTemplate<IdiomaDelJuego>((opcion, _) =>
                new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        new FlagIcon { Code = opcion?.Bandera ?? "", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                        new TextBlock { Text = opcion?.Nombre ?? "", FontSize = 13, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                    },
                });
            SelectorIdiomaJuego.ItemTemplate = conBandera;
            SelectorIdioma.ItemTemplate = conBandera;
            SelectorProveedor.ItemsSource = ProveedoresDeRelease;
            SelectorProveedorAjustes.ItemsSource = ProveedoresDeRelease.ToArray();
            SelectorIdioma.ItemsSource = IdiomasDelLanzador
                .Select(l => new IdiomaDelJuego(LauncherTexts.Code(l), LauncherTexts.Code(l), Textos.NombreDelIdioma(l)))
                .ToList();

            PrepararSelectorDeVersion();

            ShowBackground();
            _reloj.Tick += (_, _) => MirarElEstado();
        }

        /// <summary>
        /// Recovers the accounts from the previous time and checks with the server whether their session is valid.
        /// </summary>
        /// <remarks>
        /// This was in the constructor and there it did harm: it is up to eight HTTP requests, one per
        /// account, and the window was not drawn until they all finished. With the server off
        /// it was eight timeouts in a row —a good half-dozen seconds— with the screen
        /// black and nothing saying the launcher was alive.
        ///
        /// Now the window comes out first and the accounts appear when the server answers. What
        /// does not change is what is checked: without asking, anyone who
        /// had a stored account was taken as logged in even if the server had rejected their credential, and what was left was
        /// a window claiming to be logged in with a play button that failed.
        /// </remarks>
        private async Task CargarLasCuentasAsync(CancellationToken cancel)
        {
            string origin = Network.ControlClient.Base;
            var guardadas = await Task.Run(() => LauncherPreferences.LoadAccounts(), cancel);
            cancel.ThrowIfCancellationRequested();
            if (guardadas.Count == 0) return;

            var vivas = new HashSet<long>();
            foreach (var cuenta in guardadas)
            {
                if (await LauncherService.RememberSessionAsync(origin, cuenta.AccountId, cuenta.Token, cancel))
                    vivas.Add(cuenta.AccountId);
            }
            cancel.ThrowIfCancellationRequested();

            foreach (var guardada in guardadas)
            {
                _cuentas.Add(new TeamAccount
                {
                    AccountId = guardada.AccountId,
                    Login = guardada.Login,
                    Nickname = guardada.Nickname,
                    Token = guardada.Token,
                    RefreshToken = guardada.RefreshToken,
                    ExpiresAtUnix = guardada.ExpiresAtUnix,
                    Selected = guardada.Selected,
                    SessionExpired = !vivas.Contains(guardada.AccountId),
                });
            }

            // The window's session: one the server took, a selected one first. With none, the
            // pulse asks without a token rather than with a dead one -- which it did every two
            // seconds, and every time the server wrote that it did not know it. Not over a login
            // made while this was asking, which already set its own.
            var sesion = _cuentas.Where(a => !a.SessionExpired)
                                 .OrderByDescending(a => a.Selected)
                                 .FirstOrDefault();
            if (sesion != null && Network.ControlClient.Token.Length == 0)
                Network.ControlClient.Token = sesion.Token;

            // If the server has rejected ALL the stored sessions, one has to log in again:
            // the accounts section is shown instead of a team with a button that would fail.
            if (vivas.Count == 0)
            {
                _seccion = Seccion.Cuentas;
                Avisar(_textos.SessionExpiredError);
            }
            else
            {
                // Some of them: the team plays with the rest, and is told which to log in again.
                var caducadas = _cuentas.Where(a => a.SessionExpired)
                                        .Select(a => a.Nickname + " : " + _textos.SessionExpiredError)
                                        .ToList();
                if (caducadas.Count > 0) Avisar(string.Join(Environment.NewLine, caducadas));
            }

            RefrescarResumen();
            Recolocar();

            // And the portraits at the very end, which is what takes longest and is least needed
            // to be able to play.
            await CargarLosRetratosAsync(origin, cancel);
        }

        /// <summary>Puts in made-up accounts to be able to photograph the play screen.</summary>
        /// <remarks>
        /// Only the screenshot harness uses it. Without this, a freshly opened window without stored
        /// accounts shows the empty state, which is exactly the screen NOT to look at when
        /// working on the team's design.
        /// </remarks>
        /// <summary>A server that answers, with this protocol, for the tests.</summary>
        internal void EnLineaDeMentira(string protocol)
        {
            (_servidorEnLinea, _protocoloDelServidor) = (true, protocol);
            RefrescarEstado();
        }

        internal void MeterCuentasDeMentira(int cuantas)
        {
            _cuentas.Clear();
            for (int i = 1; i <= cuantas; i++)
            {
                _cuentas.Add(new TeamAccount
                {
                    AccountId = 188940900 + i,
                    Login = "account" + i,
                    Nickname = i == 1 ? "Keka" : "Account " + i,
                    Token = "fake",
                    Selected = i <= 2,
                });
            }

            _seccion = Seccion.Jugar;
            RefrescarResumen();
            Recolocar();
        }

        /// <summary>Asks the server for the characters and draws their portrait.</summary>
        /// <remarks>
        /// Two separate things and in two different places on purpose:
        ///
        ///   - <b>WHAT to draw</b> is said by the server. The look string is in the
        ///     database, and the launcher does not touch it: it is what is handed out to the players and only carries
        ///     the contract. That is one request per account, and it goes off the interface thread.
        ///
        ///   - <b>DRAWING IT</b> is done here, with the Dofus client's bones, just as
        ///     Studio does with the NPCs. We carry not a single portrait inside the executable.
        ///
        /// It goes at the very end and without blocking anything: the window is already on screen and the team can already
        /// be used. The portraits appear whenever they appear, and if the client is not where it is
        /// believed to be, they do not appear and the card reads the same.
        /// </remarks>
        private async Task CargarLosRetratosAsync(string origin, CancellationToken cancel)
        {
            foreach (var cuenta in _cuentas.ToArray())
            {
                if (cuenta.SessionExpired) continue;
                string token = cuenta.Token;
                var personajes = await LauncherService.CharactersOfAsync(origin, token, cancel);
                cancel.ThrowIfCancellationRequested();
                if (personajes.Count == 0) continue;

                // The highest level one: it is the one people recognise as «their» character.
                personajes.Sort((a, b) => b.Level.CompareTo(a.Level));
                cuenta.Personaje = personajes[0];

                try
                {
                    cuenta.Retrato = _retratos.Of(personajes[0].Look);
                }
                catch (Exception ex)
                {
                    // A look that cannot be drawn cannot leave the launcher without a team.
                    Program.LogDebug($"[Launcher] No portrait for {personajes[0].Name}: {ex.Message}");
                }
            }

            RefrescarFilasDeCuentas();
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  The window's life
        // ═══════════════════════════════════════════════════════════════════════

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);

            AplicarIdioma();
            Recolocar();

            // The music starts on its own, just like the web interface's autoplay.
            _musica = new MusicPlayer(LauncherSkin.AssetPath("theme.mp3") ?? Path.Combine(LauncherSkin.AssetsFolder, "theme.mp3"));
            if (_musica.Available) _musica.Play();
            RefrescarBotonDeMusica();

            MirarElEstado();
            _reloj.Start();

            AlFrente();
            PrepararElModo();

            // And the stored accounts, with the window already on screen. The setup has none yet.
            StartLoadingServerAccounts();
        }

        /// <summary>
        /// Brings the window to the front on opening.
        /// </summary>
        /// <remarks>
        /// Windows does NOT give the foreground to a window created by a process that was not the
        /// active one, so a bare <c>Activate()</c> is not enough: the window opens BEHIND whatever
        /// was on screen and the only sign that the launcher started is the music.
        /// Marking it «always on top» for an instant is what gets around that rule; it is removed
        /// right after so that from then on it behaves like any other.
        ///
        /// The Windows Forms version had this very thing and on migrating to Avalonia it was left as a
        /// loose Activate(). The result was a launcher that «does not start»: it started, opened its
        /// window, and stayed under the browser.
        /// </remarks>
        private void AlFrente()
        {
            try
            {
                if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;

                Topmost = true;
                Activate();
                Topmost = false;
                Focus();
            }
            catch
            {
                // Not being able to come to the front is no reason to fail: the window is already there,
                // just underneath.
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _windowClosed = true;
            _reloj.Stop();
            _statusStop.Cancel();
            _statusStop.Dispose();
            _accountsStop.Cancel();
            _accountsStop.Dispose();
            _serverProbeStop?.Cancel();
            _relojProgreso.Stop();
            // A pack download in flight stops here; its journal keeps what was done. An install or
            // an update too: every download resumes, and a step left halfway is done again.
            _packCancelar?.Cancel();
            _cancelarTrabajo?.Cancel();
            _musica?.Dispose();
            _retratos.Dispose();
            base.OnClosed(e);

            // Closing the window NO longer shuts down the emulator: it only ends this process. The server is
            // another program and carries on with whatever players it has inside.
            Program.RequestShutdown("the launcher window was closed");
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  What is seen at each moment
        // ═══════════════════════════════════════════════════════════════════════

        /// <summary>Shows the section due and switches off the other two.</summary>
        private void Recolocar()
        {
            // The installer and the progress of an update take the whole card.
            if (RecolocarInstalador()) return;

            PanelJugar.IsVisible = _seccion == Seccion.Jugar;
            PanelCuentas.IsVisible = _seccion == Seccion.Cuentas;
            PanelAjustes.IsVisible = _seccion == Seccion.Ajustes;
            PanelNoticias.IsVisible = _seccion == Seccion.Noticias;
            PanelMods.IsVisible = _seccion == Seccion.Mods;

            SeccionJugar.Classes.Set("on", _seccion == Seccion.Jugar);
            SeccionNoticias.Classes.Set("on", _seccion == Seccion.Noticias);
            SeccionMods.Classes.Set("on", _seccion == Seccion.Mods);
            SeccionCuentas.Classes.Set("on", _seccion == Seccion.Cuentas);
            SeccionAjustes.Classes.Set("on", _seccion == Seccion.Ajustes);

            FormularioEntrar.IsVisible = !_modoRegistro;
            FormularioRegistro.IsVisible = _modoRegistro;
            PestanaEntrar.Classes.Set("on", !_modoRegistro);
            PestanaRegistro.Classes.Set("on", _modoRegistro);

            // With no accounts yet, the play screen does not show an empty list and a button that
            // does nothing: it shows what has to be done and the shortcut to do it.
            bool hayCuentas = _cuentas.Count > 0;
            ListaDeCuentas.IsVisible = hayCuentas;
            EquipoVacio.IsVisible = !hayCuentas;
            BotonJugar.IsVisible = hayCuentas || _actualizacion != null || !_estadoVersion.Ready;
            BotonTodas.IsVisible = hayCuentas;

            // And with the team full it greys out instead of hiding, with the reason on top:
            // a button that disappears leaves one wondering whether it was ever there.
            bool cabenMas = _cuentas.Count < LauncherService.MaximumClients;
            AnadirOtra.IsVisible = hayCuentas;
            AnadirOtra.IsEnabled = cabenMas;
            AnadirOtra.Opacity = cabenMas ? 1 : 0.45;
            ToolTip.SetTip(AnadirOtra, cabenMas ? null : _textos.MaxAccountsError);

            if (hayCuentas) RefrescarFilasDeCuentas();
        }

        private void AlPulsarSeccion(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            QuitarElAviso();
            _seccion = ((remitente as Button)?.Tag as string) switch
            {
                "noticias" => Seccion.Noticias,
                "mods" => Seccion.Mods,
                "cuentas" => Seccion.Cuentas,
                "ajustes" => Seccion.Ajustes,
                _ => Seccion.Jugar,
            };
            if (_seccion == Seccion.Noticias) AbrirNoticias();
            // The packs can change behind the launcher's back (a client update, a folder
            // deleted by hand), so their rows are read again each time the settings open.
            if (_seccion == Seccion.Ajustes) RefrescarPacks();
            if (_seccion == Seccion.Mods) ReadDownloadedMods();
            Recolocar();
        }

        private void AlPulsarIrACuentas(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            _seccion = Seccion.Cuentas;
            _modoRegistro = false;
            Recolocar();
        }

        private void AplicarIdioma()
        {
            _rellenandoIdiomas = true;
            try { SelectorIdioma.SelectedIndex = Array.IndexOf(IdiomasDelLanzador, _idioma); }
            finally { _rellenandoIdiomas = false; }

            // The top bar's sections.
            TextoSeccionJugar.Text = Textos.Frase(Textos.Jugar(_idioma));
            TextoSeccionCuentas.Text = Textos.Frase(Textos.Cuentas(_idioma));
            TextoSeccionAjustes.Text = Textos.Frase(Textos.Ajustes(_idioma));
            TextoSeccionNoticias.Text = Textos.Frase(Textos.Noticias(_idioma));
            AplicarIdiomaANoticias();
            RenderMods();

            // Accounts: the heading, the two tabs, the fields.
            TituloCuentas.Text = Textos.TituloCuentas(_idioma);
            IntroCuentas.Text = Textos.IntroCuentas(_idioma);
            PieCuentas.Text = Textos.PieCuentas(_idioma);
            TextoPestanaEntrar.Text = Textos.Frase(_textos.LoginTab);
            TextoPestanaRegistro.Text = Textos.Frase(_textos.RegisterTab);

            RotuloUsuario.Text = _textos.UsernameLabel;
            RotuloClave.Text = _textos.PasswordLabel;
            RotuloNuevoUsuario.Text = _textos.NewUsernameLabel;
            RotuloNuevaClave.Text = _textos.NewPasswordLabel;
            RotuloApodo.Text = _textos.NicknameLabel;

            CampoUsuario.Watermark = _textos.UsernamePlaceholder;
            CampoClave.Watermark = "••••••••";
            CampoNuevoUsuario.Watermark = _textos.NewUsernamePlaceholder;
            CampoNuevaClave.Watermark = "••••••••";
            CampoApodo.Watermark = _textos.NicknamePlaceholder;

            TextoConectar.Text = _textos.ConnectButton;
            TextoCrear.Text = _textos.CreateButton;

            // Settings: the page, then each card's title and what it is for.
            TituloGeneral.Text = Textos.General(_idioma);
            DescGeneral.Text = Textos.DescGeneral(_idioma);
            RotuloIdioma.Text = Textos.Idioma(_idioma);
            RotuloIdiomaJuego.Text = Textos.IdiomaDelJuego(_idioma);
            ShowBackground();
            RotuloCliente.Text = Textos.Cliente(_idioma);
            DescCliente.Text = Textos.DescCliente(_idioma);
            DescServidor.Text = Textos.DescServidor(_idioma);
            RotuloCuentasGuardadas.Text = Textos.CuentasGuardadas(_idioma);
            TextoQuitarCuentas.Text = _textos.RemoveSelected;

            ToolTip.SetTip(SelectorIdiomaJuego, Textos.PieIdiomaDelJuego(_idioma));
            PieCliente.Text = Textos.PieCliente(_idioma);
            ConfigureClient.Content = Textos.ConfigurarCliente(_idioma);
            NativeClientMods.Content = Textos.ModsClienteNativo(_idioma);
            ClientConfigLabel.Text = Textos.DirectorioPreferenciasCliente(_idioma);
            PieCuentasGuardadas.Text = Textos.PieCuentasGuardadas(_idioma);

            // Play: the empty state and the shortcut beside the big button.
            TituloEquipoVacio.Text = Textos.SinCuentas(_idioma);
            TextoEquipoVacio.Text = Textos.EquipoVacio(_idioma);
            TextoPrimeraCuenta.Text = Textos.PrimeraCuenta(_idioma);
            TextoAnadirOtra.Text = Textos.AnadirCuenta(_idioma);
            TextoServiciosCuenta.Text = new AccountServicesTexts(_idioma).Title;

            // The game's language is the --langCode it starts with. That is why the path row shows
            // it, so one does not have to guess which language it will open in.
            RefrescarIdiomasDelJuego();
            RefrescarRutaDelCliente();
            RefrescarResumen();
            RefrescarBotonDeMusica();
            RefrescarEstado();
            RefrescarPacks();
            AplicarTextosInstalador();
        }

        private void RefrescarRutaDelCliente()
        {
            string ruta = LauncherService.ResolveClient();
            string guardada = LauncherPreferences.ClientExecutableRaw(LauncherPreferences.GameVersion);
            string idioma = GameLanguages.ForLaunch(_idioma, LauncherPreferences.GameLanguage, ruta).ToUpperInvariant();

            if (ruta.Length == 0)
            {
                TextoRuta.Text = guardada.Length > 0
                    ? Textos.ClientMoved(_idioma)
                    : Textos.ClientNotFound(_idioma);
                TextoRuta.Foreground = new SolidColorBrush(LauncherSkin.Danger);
            }
            else
            {
                TextoRuta.Text = Recortar(ruta) + "   ·   " + idioma;
                TextoRuta.Foreground = new SolidColorBrush(LauncherSkin.CardText);
            }
            RefrescarCdn();
            RefrescarVersion();
        }

        /// <summary>Long paths cut in the middle: the end is what identifies the file.</summary>
        private static string Recortar(string ruta)
        {
            const int tope = 40;
            if (ruta.Length <= tope) return ruta;
            return ruta.Substring(0, 12) + "…" + ruta.Substring(ruta.Length - (tope - 13));
        }

        private void RefrescarResumen()
        {
            int elegidas = _cuentas.Count(a => a.Selected);

            TituloEquipo.Text = Textos.TuEquipo(_idioma);
            TextoCuentaEquipo.Text = $"{_cuentas.Count}/{LauncherService.MaximumClients}";
            CuentaEquipo.IsVisible = _cuentas.Count > 0;
            // «2 seleccionado(s) · 0 activo(s)» did not say what «activo» was. Now it says.
            ResumenEquipo.Text = Textos.Resumen(_idioma, elegidas, LauncherService.ActiveCount);
            TextoTodas.Text = Textos.Frase(elegidas == _cuentas.Count && elegidas > 0
                ? _textos.DeselectAll
                : _textos.SelectAll);

            BotonSinActualizar.IsVisible = _actualizacion != null;
            BotonSinActualizar.IsEnabled = !_trabajando;
            IconoSinActualizar.Kind = _sinActualizar ? "download" : "play";
            TextoSinActualizar.Text = _sinActualizar ? SetupTexts.UpdateAfterAll(_idioma, _actualizacion?.Release.Tag ?? "") : SetupTexts.PlayWithoutUpdating(_idioma);

            // With a newer release out the button updates, and the one below plays without it.
            if (_actualizacion is { } nueva && ActualizarPrimero)
            {
                TextoJugar.Text = SetupTexts.UpdateButton(_idioma, nueva.Release.Tag);
                IconoJugar.Kind = "download";
                BotonJugar.IsEnabled = !_trabajando;
                return;
            }
            // Nor without its client or its server: the button gets them.
            if (!_estadoVersion.Ready)
            {
                string cual = _estadoVersion.Game.Client;
                TextoJugar.Text = !_estadoVersion.ClientReady ? VersionTexts.Download(_idioma, cual)
                                : _estadoVersion.ServerThere ? VersionTexts.Update(_idioma, cual)
                                : VersionTexts.Prepare(_idioma, cual);
                IconoJugar.Kind = "download";
                BotonJugar.IsVisible = true;
                BotonJugar.IsEnabled = !_trabajando && !_ocupado;
                return;
            }
            TextoJugar.Text = string.Format(_textos.LaunchSelected, elegidas);
            IconoJugar.Kind = "play";
            BotonJugar.IsEnabled = _servidorEnLinea && elegidas > 0 && !_ocupado;
        }

        private void RefrescarFilasDeCuentas()
        {
            FilasDeCuentas.Children.Clear();

            foreach (var cuenta in _cuentas)
            {
                var propia = cuenta;
                bool jugando = LauncherService.IsActive(cuenta.AccountId);

                var fila = new Button { Classes = { "account" } };
                fila.Classes.Set("on", cuenta.Selected);
                fila.Content = FichaDe(cuenta, jugando);
                fila.Click += (_, _) =>
                {
                    propia.Selected = !propia.Selected;
                    GuardarCuentas();
                    RefrescarResumen();
                    RefrescarFilasDeCuentas();
                };
                FilasDeCuentas.Children.Add(fila);
            }

            _firmaDeActivas = FirmaDeActivas();
        }

        /// <summary>An account's little box: portrait, name, level and the mark of whether it goes.</summary>
        /// <remarks>
        /// It was a line of text with a little square and the nickname. Now it is a card with the
        /// character drawn, because in a team of eight what one recognises at a glance is the
        /// face, not the account number.
        ///
        /// The portrait comes from the CLIENT's bones, not from any drawing we carry
        /// inside: the server says the look string and <see cref="Jondo.Unity.Sprites.NpcSprites"/>
        /// paints it. If the client is not where it is believed to be, or that string cannot be drawn, the slot
        /// keeps the name's initial and the card still reads the same.
        /// </remarks>
        private Control FichaDe(TeamAccount cuenta, bool jugando)
        {
            // The tick: a box like the rest of the launcher's, filled gold when the account goes.
            var casilla = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new Avalonia.CornerRadius(6),
                BorderThickness = new Avalonia.Thickness(1.5),
                BorderBrush = new SolidColorBrush(cuenta.Selected ? LauncherSkin.Gold : LauncherSkin.TextTertiary),
                Background = cuenta.Selected
                    ? new SolidColorBrush(LauncherSkin.Gold)
                    : new SolidColorBrush(Color.FromArgb(0xB3, 7, 4, 2)),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Child = cuenta.Selected
                    ? new Icon
                    {
                        Kind = "check", Width = 14, Height = 14, Stroke = 3,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x05)),
                    }
                    : null,
            };

            // The portraits come out at about 75 by 96, so the slot goes with that proportion and the
            // character fits WHOLE.
            var hueco = new Border
            {
                Width = 46,
                Height = 58,
                CornerRadius = new Avalonia.CornerRadius(8),
                BorderThickness = new Avalonia.Thickness(1),
                BorderBrush = new SolidColorBrush(LauncherSkin.Hairline),
                Background = new LinearGradientBrush
                {
                    StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
                    EndPoint = new Avalonia.RelativePoint(0, 1, Avalonia.RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(0x40, 0xD4, 0xAF, 0x37), 0),
                        new GradientStop(Color.FromArgb(0x80, 0, 0, 0), 1),
                    },
                },
                ClipToBounds = true,
                Margin = new Avalonia.Thickness(12, 0, 12, 0),
                Child = cuenta.Retrato != null
                    ? new Image
                    {
                        Source = cuenta.Retrato,
                        Stretch = Avalonia.Media.Stretch.Uniform,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    }
                    : (Control)new TextBlock
                    {
                        Text = Inicial(cuenta),
                        FontSize = 20,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(LauncherSkin.MutedGold),
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    },
            };

            string nombre = cuenta.Personaje?.Name is { Length: > 0 } suyo ? suyo : cuenta.Nickname;

            var letras = new StackPanel
            {
                Spacing = 3,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Children =
                {
                    new TextBlock
                    {
                        Text = nombre,
                        FontSize = 14,
                        FontWeight = FontWeight.SemiBold,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    },
                    new TextBlock
                    {
                        Text = cuenta.Personaje != null
                            ? $"{Textos.Nivel(_idioma)} {cuenta.Personaje.Level}  ·  #{cuenta.AccountId}"
                            : $"#{cuenta.AccountId}",
                        FontSize = 11.5,
                        Foreground = new SolidColorBrush(LauncherSkin.TextSecondary),
                    },
                },
            };

            var dentro = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
            Grid.SetColumn(casilla, 0);
            Grid.SetColumn(hueco, 1);
            Grid.SetColumn(letras, 2);
            dentro.Children.Add(casilla);
            dentro.Children.Add(hueco);
            dentro.Children.Add(letras);

            // What state the account is in, as a pill: playing, or a session to log in again.
            string? marca = null;
            Color color = default;
            if (jugando) (marca, color) = (_textos.InGame, LauncherSkin.OnlineGreen);
            else if (cuenta.SessionExpired) (marca, color) = (Textos.Caducada(_idioma), LauncherSkin.Warning);
            if (marca != null)
            {
                var pildora = new Border
                {
                    Classes = { "pill" },
                    Background = new SolidColorBrush(color, 0.16),
                    Margin = new Avalonia.Thickness(8, 0, 0, 0),
                    Child = new TextBlock { Text = marca, Foreground = new SolidColorBrush(color) },
                };
                Grid.SetColumn(pildora, 3);
                dentro.Children.Add(pildora);
            }

            return dentro;
        }

        /// <summary>The initial shown while there is no portrait.</summary>
        private static string Inicial(TeamAccount cuenta)
        {
            string de = cuenta.Personaje?.Name is { Length: > 0 } suyo ? suyo : cuenta.Nickname;
            return de.Length > 0 ? de.Substring(0, 1).ToUpperInvariant() : "?";
        }

        private string FirmaDeActivas()
            => string.Join(",", _cuentas.Where(a => LauncherService.IsActive(a.AccountId))
                                        .Select(a => a.AccountId));

        private void RefrescarEstado()
        {
            PuntoEstado.Online = _servidorEnLinea;
            string unity = _servidorEnLinea ? GameVersion.ByProtocol(_protocoloDelServidor)?.Client ?? "" : "";
            // One server has all the worlds: of the version chosen below, the number of its client, and not that of its Dofus 3.
            var chosen = LauncherPreferences.GameVersion;
            string juego = _servidorEnLinea && (chosen.IsFlash || chosen.IsWakfu) ? chosen.Client : unity;
            var server = _savedServers?.Active ?? LauncherPreferences.ServerForRun;
            string serverName = server.Name;
            CurrentServerName.Text = serverName;
            // The server's name only tells something to whoever has several or plays on another machine.
            FitTheBar(juego, _savedServers?.Servers.Count > 1 || _editionsUp.Length > 0 || !server.IsLocal);
            TextoEstado.Foreground = new SolidColorBrush(_servidorEnLinea ? LauncherSkin.CardText : Color.FromRgb(0xF2, 0xA4, 0x96));
            PildoraEstado.BorderBrush = new SolidColorBrush(_servidorEnLinea ? LauncherSkin.OnlineGreen : LauncherSkin.Danger, 0.35);
            ToolTip.SetTip(PildoraEstado, serverName + (unity.Length > 0 ? " · Dofus " + unity : "") + (juego != unity ? " · " + (chosen.IsWakfu ? "Wakfu " : "Dofus ") + juego : "")
                + Environment.NewLine + Network.ControlClient.Base);
        }

        /// <summary>
        /// The bar holds the sections, the flags and the status: what matters least makes way, piece by piece, until
        /// everything fits. Measured, not told by the window's width: the letters of Linux are wider than Windows'.
        /// </summary>
        private void FitTheBar(string version, bool named)
        {
            var bar = (Grid)BarraSuperior.Child!;
            string status = Textos.Estado(_idioma, _servidorEnLinea), withVersion = version.Length > 0 ? status + " · " + version : status;
            foreach (var (roomy, name, text) in new[]
                     {
                         (true, named, withVersion), (true, named, named ? status : withVersion), (false, named, named ? status : withVersion),
                         (false, false, withVersion), (false, false, status), (false, false, ""),
                     })
            {
                Secciones.Classes.Set("narrow", !roomy);
                CurrentServerName.IsVisible = name;
                TextoEstado.Text = text;
                TextoEstado.IsVisible = text.Length > 0;
                // A changed text does not tell its parents until the next layout: without this they answer the width they had.
                foreach (var inside in bar.GetVisualDescendants().OfType<Avalonia.Layout.Layoutable>()) inside.InvalidateMeasure();
                foreach (var piece in bar.Children) piece.Measure(Avalonia.Size.Infinity);
                if (bar.Children.Sum(piece => piece.DesiredSize.Width) + bar.Margin.Left + bar.Margin.Right <= Bounds.Width) break;
            }
            bar.InvalidateMeasure();
        }

        private void RefrescarBotonDeMusica()
        {
            // The tip says what pressing it DOES, not how it is.
            bool sonando = _musica?.Playing ?? false;
            IconoAltavoz.Kind = sonando ? "sound" : "mute";
            ToolTip.SetTip(BotonMusica, sonando ? Textos.ApagarMusica(_idioma) : Textos.EncenderMusica(_idioma));
            BotonMusica.Classes.Set("on", sonando);
        }

        /// <summary>What a notice is: a stop, good news, or something to do.</summary>
        private enum Tono { Error, Bien, Atencion }

        private void Avisar(string mensaje, bool bueno = false) => Avisar(mensaje, bueno ? Tono.Bien : Tono.Error);

        /// <summary>The toast at the top: the message, and in its stripe and icon what kind it is.</summary>
        private void Avisar(string mensaje, Tono tono)
        {
            TextoAviso.Text = string.IsNullOrWhiteSpace(mensaje) ? _textos.GenericError : mensaje;
            Color color = tono switch
            {
                Tono.Bien => LauncherSkin.OnlineGreen,
                Tono.Atencion => LauncherSkin.Warning,
                _ => LauncherSkin.Danger,
            };
            var brocha = new SolidColorBrush(color);
            FranjaAviso.Background = brocha;
            IconoAviso.Foreground = brocha;
            IconoAviso.Kind = tono switch { Tono.Bien => "check", Tono.Atencion => "info", _ => "alert" };
            Aviso.BorderBrush = new SolidColorBrush(color, 0.45);
            Aviso.IsVisible = true;
        }

        private void QuitarElAviso() => Aviso.IsVisible = false;

        private void AlCerrarAviso(object? remitente, Avalonia.Interactivity.RoutedEventArgs e) => QuitarElAviso();

        /// <summary>
        /// Greys out the fields while they cannot be used.
        /// </summary>
        /// <remarks>
        /// Two reasons and not one: that the server does not answer, and that there is a request in progress.
        /// The second was missing and that is why «entrar» could be pressed twice and send two requests.
        /// </remarks>
        private void HabilitarCampos()
        {
            bool se_puede = _servidorEnLinea && !_ocupado;

            CampoUsuario.IsEnabled = se_puede;
            CampoClave.IsEnabled = se_puede;
            CampoNuevoUsuario.IsEnabled = se_puede;
            CampoNuevaClave.IsEnabled = se_puede;
            CampoApodo.IsEnabled = se_puede;
            BotonConectar.IsEnabled = se_puede;
            BotonCrear.IsEnabled = se_puede;
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  The pulse
        // ═══════════════════════════════════════════════════════════════════════

        private void MirarElEstado()
        {
            // The setup has no server to ask about yet.
            if (Program.Mode == Program.LaunchMode.Setup || Program.UninstallRequested)
            {
                _musica?.KeepLooping();
                return;
            }

            if (!_serverOperation && !_statusPolling)
                _statusTask = RefreshServerStatusAsync(LauncherService.GetStatusAsync);
        }

        internal async Task RefreshServerStatusAsync(Func<CancellationToken, Task<LauncherService.ServicesStatus>> readStatus)
        {
            var source = _statusStop;
            if (_statusPolling || source.IsCancellationRequested || _windowClosed) return;
            _statusPolling = true;
            try
            {
                LauncherService.ServicesStatus servidor;
                try
                {
                    servidor = await readStatus(source.Token);
                }
                catch (OperationCanceledException) when (source.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    Program.LogDebug($"[Launcher] Status polling failed: {ex.Message}");
                    servidor = new LauncherService.ServicesStatus();
                }
                if (source.IsCancellationRequested || !ReferenceEquals(source, _statusStop) || _windowClosed) return;
                bool enLinea = servidor.Online;
                _activeMods = enLinea ? servidor.Mods : null;
                if (_seccion == Seccion.Mods) RenderMods();
                if (enLinea) _protocoloDelServidor = servidor.Protocol;

                if (enLinea != _servidorEnLinea)
                {
                    _servidorEnLinea = enLinea;
                    HabilitarCampos();
                }

                RefrescarEstado();
                _musica?.KeepLooping();

                // Somebody else's server says which version it is; there is nothing to choose.
                if (enLinea && !LauncherPreferences.ServerIsLocal && GameVersion.ByProtocol(_protocoloDelServidor) is { } suya
                    && suya != LauncherPreferences.GameVersion)
                {
                    LauncherPreferences.GameVersion = suya;
                    RefrescarIdiomasDelJuego();
                    RefrescarRutaDelCliente();
                    RefrescarPacks();
                }

                if (_cuentas.Count > 0)
                {
                    RefrescarResumen();
                    if (FirmaDeActivas() != _firmaDeActivas) RefrescarFilasDeCuentas();
                }
                await RefreshEditionsAsync(servidor.Editions, Network.ControlClient.IsEditionAsync, source.Token);
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested) { }
            finally { if (ReferenceEquals(source, _statusStop)) _statusPolling = false; }
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  What can be pressed
        // ═══════════════════════════════════════════════════════════════════════

        private void AlPulsarMusica(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            if (_musica == null || !_musica.Available) return;

            if (_musica.Playing) _musica.Pause();
            else _musica.Play();

            RefrescarBotonDeMusica();
        }

        private void AlPulsarIdioma(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            CambiarDeIdioma(LauncherTexts.Parse((remitente as Button)?.Tag as string));
        }

        private void AlElegirIdioma(object? remitente, SelectionChangedEventArgs e)
        {
            if (_rellenandoIdiomas) return;
            if (SelectorIdioma.SelectedItem is IdiomaDelJuego opcion) CambiarDeIdioma(LauncherTexts.Parse(opcion.Codigo));
        }

        private void CambiarDeIdioma(Language nuevo)
        {
            if (_idioma == nuevo) return;

            _idioma = nuevo;
            _textos = LauncherTexts.Get(nuevo);
            LauncherPreferences.Language = nuevo;
            AplicarIdioma();
            Recolocar();
        }

        /// <summary>
        /// Fills the game languages' dropdown with the packs of the client there is now.
        /// </summary>
        /// <remarks>
        /// Again with every change of the launcher's language —the first line names it— and of the
        /// client, which may bring other packs. A remembered choice the client does not have is
        /// shown as "the launcher's", which is what it would start with, but it is not forgotten:
        /// going back to the previous client brings it back.
        /// </remarks>
        private void RefrescarIdiomasDelJuego()
        {
            string cliente = LauncherService.ResolveClient();
            string codigoDelLanzador = LauncherTexts.Code(_idioma);

            var opciones = new List<IdiomaDelJuego>
            {
                new("", codigoDelLanzador, Textos.ComoElLanzador(_idioma, GameLanguages.NameOf(codigoDelLanzador))),
            };
            foreach (string codigo in GameLanguages.Available(cliente))
                opciones.Add(new(codigo, codigo, GameLanguages.NameOf(codigo)));

            string elegido = LauncherPreferences.GameLanguage;
            int cual = Math.Max(0, opciones.FindIndex(o => o.Codigo == elegido));

            _rellenandoIdiomas = true;
            try
            {
                SelectorIdiomaJuego.ItemsSource = opciones;
                SelectorIdiomaJuego.SelectedIndex = cual;
            }
            finally
            {
                _rellenandoIdiomas = false;
            }
        }

        /// <summary>The picture chosen, its name in the language of the launcher and who made it.</summary>
        private void ShowBackground()
        {
            var chosen = LauncherBackground.Of(LauncherPreferences.Background);
            Fondo.Source = LauncherSkin.LoadImage(chosen.File) ?? LauncherSkin.LoadImage(LauncherBackground.All[0].File);
            BackgroundLabel.Text = LauncherBackground.Title(_idioma);
            _fillingBackgrounds = true;
            try
            {
                BackgroundSelector.ItemsSource = LauncherBackground.All.Select(each => each.Label(_idioma)).ToList();
                BackgroundSelector.SelectedIndex = LauncherBackground.All.ToList().IndexOf(chosen);
            }
            finally
            {
                _fillingBackgrounds = false;
            }
        }

        private bool _fillingBackgrounds;

        private void OnBackgroundChosen(object? sender, SelectionChangedEventArgs e)
        {
            if (_fillingBackgrounds || BackgroundSelector.SelectedIndex is not (>= 0 and var which)) return;
            LauncherPreferences.Background = LauncherBackground.All[which].Key;
            ShowBackground();
        }

        private void AlElegirIdiomaDelJuego(object? remitente, SelectionChangedEventArgs e)
        {
            if (_rellenandoIdiomas) return;
            if (SelectorIdiomaJuego.SelectedItem is not IdiomaDelJuego opcion) return;
            if (opcion.Codigo == LauncherPreferences.GameLanguage) return;

            LauncherPreferences.GameLanguage = opcion.Codigo;
            RefrescarRutaDelCliente();
        }

        private void AlPulsarPestanaEntrar(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
            => CambiarDePestana(false);

        private void AlPulsarPestanaRegistro(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
            => CambiarDePestana(true);

        private void CambiarDePestana(bool registro)
        {
            QuitarElAviso();
            _modoRegistro = registro;
            Recolocar();
        }

        private void AlPulsarTeclaEnEntrar(object? remitente, KeyEventArgs e)
        {
            if (e.Key == Key.Return || e.Key == Key.Enter) _ = EntrarAsync();
        }

        private void AlPulsarTeclaEnRegistro(object? remitente, KeyEventArgs e)
        {
            if (e.Key == Key.Return || e.Key == Key.Enter) _ = RegistrarAsync();
        }

        private void AlPulsarConectar(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
            => _ = EntrarAsync();

        private void AlPulsarCrear(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
            => _ = RegistrarAsync();

        private void AlPulsarJugar(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
            => _ = ActualizarPrimero ? ActualizarAsync()
                 : !_estadoVersion.Ready ? PrepararLaVersionAsync()
                 : JugarAsync();

        private void AlPulsarSinActualizar(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            _sinActualizar = !_sinActualizar;
            RefrescarBotonDeJugar();
            Recolocar();
        }

        private void AlPulsarQuitarCuentas(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            int quitadas = _cuentas.RemoveAll(a => a.Selected && !LauncherService.IsActive(a.AccountId));
            if (quitadas == 0)
            {
                Avisar(_textos.SelectAccountError);
                return;
            }

            GuardarCuentas();
            RefrescarResumen();
            Recolocar();
        }

        private void AlPulsarTodas(object? remitente, Avalonia.Interactivity.RoutedEventArgs e)
        {
            bool marcar = !_cuentas.All(a => a.Selected);
            foreach (var cuenta in _cuentas) cuenta.Selected = marcar;

            GuardarCuentas();
            RefrescarResumen();
            RefrescarFilasDeCuentas();
        }

        private void AlPulsarRuta(object? remitente, Avalonia.Interactivity.RoutedEventArgs e) => _ = ElegirClienteAsync();

        /// <summary>Asks where the chosen version's client is, and takes it if it is one.</summary>
        private async Task ElegirClienteAsync()
        {
            var juego = LauncherPreferences.GameVersion;
            var opciones = new FilePickerOpenOptions
            {
                Title = Textos.WhereIsTheClient(_idioma),
                AllowMultiple = false,
                FileTypeFilter = juego.IsFlash ? TiposDeClienteFlash() : juego.IsWakfu ? TiposDeClienteWakfu() : TiposDeCliente(),
            };

            string actual = LauncherService.ResolveClient();
            if (actual.Length > 0)
            {
                string? carpeta = Path.GetDirectoryName(actual);
                if (carpeta != null)
                {
                    try
                    {
                        opciones.SuggestedStartLocation =
                            await StorageProvider.TryGetFolderFromPathAsync(carpeta);
                    }
                    catch
                    {
                        // Not being able to suggest a folder does not prevent choosing a file.
                    }
                }
            }

            var elegidos = await StorageProvider.OpenFilePickerAsync(opciones);
            string? ruta = elegidos.Count > 0 ? elegidos[0].TryGetLocalPath() : null;
            if (string.IsNullOrEmpty(ruta)) return;
            // Linux clients are often pointed at by their start script; the launcher starts what it runs.
            ruta = Setup.ClientCdn.ExecutableChosen(ruta);
            if (juego.IsFlash && Path.GetExtension(ruta).ToLowerInvariant() is ".rar" or ".zip" or ".7z")
            {
                await InstalarFlashDesdeAsync(ruta);
                return;
            }
            if (juego.IsFlash)
            {
                // Any file of its folder will do: the client is the folder with DofusInvoker.swf.
                string swf = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(ruta))!, GameVersion.FlashContent);
                if (!File.Exists(swf)) { Avisar(VersionTexts.FlashClientHow(_idioma)); return; }
                ruta = swf;
            }
            else if (juego.IsWakfu)
            {
                // Any file of its folder will do here too.
                if (ClientInstallation.InDirectory(Path.GetDirectoryName(Path.GetFullPath(ruta))!, juego) is not { } wakfu)
                { Avisar(VersionTexts.NoClient(_idioma, juego.Client)); return; }
                ruta = wakfu.Executable;
            }
            else if (!Setup.ClientCdn.RunsHere(Setup.ClientCdn.PlatformOf(ruta))) { Avisar(SetupTexts.ClientCannotRunHere(_idioma)); return; }

            string suVersion = Packs.ClientVersion.Read(Path.GetDirectoryName(Path.GetFullPath(ruta))!) ?? "";
            if (suVersion.Length > 0 && !juego.Supports(suVersion))
            { Avisar(VersionTexts.AnotherClient(_idioma, suVersion, juego.Client)); return; }
            if (!juego.UsesClientMods && Setup.VersionSetup.IsAnkamas(ruta)) { Avisar(VersionTexts.AnkamasOwn(_idioma)); return; }

            QuitarElAviso();
            LauncherPreferences.SetClientExecutable(ruta, juego);
            RefrescarIdiomasDelJuego();
            RefrescarRutaDelCliente();
            RefrescarPacks();
        }

        private async void ConfigureNativeClient(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            string executable = LauncherService.ResolveClient();
            if (executable.Length == 0) { Avisar(Textos.ClientNotFound(_idioma)); return; }
            try
            {
                await Task.Run(() => new ClientInstallation(executable).Configure());
                Avisar("ConfigUrl=" + ClientInstallation.ConfigUrl);
            }
            catch (Exception error) { Avisar(error.Message); }
        }

        private void SaveNativeClientMods(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
            => LauncherPreferences.NativeClientModsEnabled = NativeClientMods.IsChecked == true;

        private void SaveClientConfigPath(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            string path = ClientConfigPath.Text?.Trim() ?? "";
            if (path.Length == 0) return;
            try
            {
                LauncherPreferences.ClientConfigDirectory = Path.GetFullPath(path);
                ClientConfigPath.Text = LauncherPreferences.ClientConfigDirectory;
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            { Avisar(error.Message); }
        }

        // ═══════════════════════════════════════════════════════════════════════
        //  Logging in, registering and playing
        // ═══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// Logs in: through the website if there is one, and if not with username and password.
        /// </summary>
        /// <remarks>
        /// The day the website exists, <see cref="LauncherPreferences.WebSite"/> stops being empty
        /// and this method starts opening the browser without anything else having to be touched. See
        /// <see cref="Security.OAuthFlow"/>.
        /// </remarks>
        private async Task EntrarAsync()
        {
            if (!_servidorEnLinea || _ocupado) return;
            QuitarElAviso();

            if (LauncherPreferences.HasWebSite)
            {
                await EntrarPorLaWebAsync();
                return;
            }

            string usuario = CampoUsuario.Text?.Trim() ?? "";
            string clave = CampoClave.Text?.Trim() ?? "";

            Ocupado(true);
            LauncherService.SignInResult resultado;
            try
            {
                // Off the interface thread: it is a network request and it used to freeze the
                // window while it lasted.
                resultado = await Task.Run(() =>
                    LauncherService.SignIn(usuario, clave, LauncherService.LocalIp));
            }
            catch (Exception ex)
            {
                Avisar(ex.Message);
                return;
            }
            finally
            {
                Ocupado(false);
            }

            if (!resultado.Success)
            {
                Avisar(resultado.Message);
                return;
            }

            CampoUsuario.Text = "";
            CampoClave.Text = "";

            AnadirAlEquipo(resultado.AccountId, usuario,
                           string.IsNullOrEmpty(resultado.Nickname) ? usuario : resultado.Nickname,
                           resultado.Token, "", 0);
        }

        private async Task EntrarPorLaWebAsync()
        {
            Ocupado(true);
            try
            {
                var puntos = Security.OAuthFlow.Endpoints.For(LauncherPreferences.WebSite);
                var sesion = await Security.OAuthFlow.SignInAsync(puntos);

                // The website returns a voucher; the game server is the one that says which account it
                // belongs to. With that the team card can now be built.
                var quien = await Task.Run(() => LauncherService.SignInWithToken(sesion.AccessToken));
                if (!quien.Success)
                {
                    Avisar(quien.Message);
                    return;
                }

                AnadirAlEquipo(quien.AccountId, quien.Nickname, quien.Nickname, sesion.AccessToken,
                               sesion.RefreshToken, sesion.ExpiresAt.ToUnixTimeSeconds());
            }
            catch (Security.OAuthFlow.OAuthException ex)
            {
                Avisar(ex.Message);
            }
            catch (Exception ex)
            {
                Avisar(_textos.GenericError + "\n" + ex.Message);
            }
            finally
            {
                Ocupado(false);
            }
        }

        private void AnadirAlEquipo(long id, string login, string apodo, string token,
                                    string refresco, long caduca)
        {
            int yaEsta = _cuentas.FindIndex(a => a.AccountId == id);
            if (yaEsta < 0 && _cuentas.Count >= LauncherService.MaximumClients)
            {
                Avisar(_textos.MaxAccountsError);
                return;
            }

            var ficha = new TeamAccount
            {
                AccountId = id,
                Login = login,
                Nickname = apodo,
                Token = token,
                RefreshToken = refresco,
                ExpiresAtUnix = caduca,
                Selected = true,
            };

            if (yaEsta >= 0)
            {
                ficha.Selected = _cuentas[yaEsta].Selected;
                _cuentas[yaEsta] = ficha;
            }
            else _cuentas.Add(ficha);

            // Just logged in, what one wants is to play.
            _seccion = Seccion.Jugar;
            GuardarCuentas();
            RefrescarResumen();
            Recolocar();
        }

        private async Task RegistrarAsync()
        {
            if (!_servidorEnLinea || _ocupado) return;
            QuitarElAviso();

            string usuario = CampoNuevoUsuario.Text?.Trim() ?? "";
            string clave = CampoNuevaClave.Text?.Trim() ?? "";
            string apodo = CampoApodo.Text?.Trim() ?? "";

            Ocupado(true);
            LauncherService.Result resultado;
            try
            {
                resultado = await Task.Run(() =>
                    LauncherService.RegisterAccount(usuario, clave, apodo, LauncherService.LocalIp));
            }
            finally
            {
                Ocupado(false);
            }

            if (!resultado.Success)
            {
                Avisar(resultado.Message);
                return;
            }

            CampoNuevoUsuario.Text = "";
            CampoNuevaClave.Text = "";
            CampoApodo.Text = "";

            await Dialogs.ShowAsync(this, Title ?? "Jondo", _textos.AccountCreatedMessage,
                                    _textos.DialogAccept);
            CambiarDePestana(false);
        }

        private async Task JugarAsync()
        {
            var elegidas = _cuentas.Where(a => a.Selected).ToList();
            if (elegidas.Count == 0)
            {
                Avisar(_textos.SelectAccountError);
                return;
            }
            // What was said of an earlier try is over.
            QuitarElAviso();
            if (!await AbrirElServidorDeLaVersionAsync()) return;

            Ocupado(true);
            (List<string> fallos, bool launched, bool restricted) outcome;
            try
            {
                outcome = await Task.Run(() =>
                {
                    var malos = new List<string>();
                    bool launched = false, restricted = false;
                    bool ApproveMods(string host, ClientModManifest manifest, string fingerprint)
                        => Dispatcher.UIThread.InvokeAsync(() => ConfirmClientModsAsync(host, manifest, fingerprint))
                            .GetAwaiter().GetResult();

                    foreach (var cuenta in elegidas)
                    {
                        if (LauncherService.IsActive(cuenta.AccountId)) continue;
                        if (cuenta.SessionExpired)
                        {
                            malos.Add(cuenta.Nickname + " : " + _textos.SessionExpiredError);
                            continue;
                        }
                        var resultado = LauncherService.LaunchClient(cuenta.Token, ApproveMods);
                        if (resultado.ModApprovalDeclined) break;
                        if (resultado.Success)
                        {
                            launched = true;
                            restricted |= resultado.ModSessionRestricted;
                        }
                        else malos.Add(cuenta.Nickname + " : " + resultado.Message);
                    }
                    return (malos, launched, restricted);
                });
            }
            finally
            {
                Ocupado(false);
            }

            if (outcome.fallos.Count > 0) Avisar(string.Join(Environment.NewLine, outcome.fallos));
            else if (outcome.restricted)
                Avisar(_idioma switch
                {
                    Language.En => "The server mods differ from your installed kit. Heroes and other session-backed features are disabled. Update to the matching kit from the server operator, then relaunch.",
                    Language.Fr => "Les mods du serveur diffèrent de votre kit installé. Le mode Héros et les autres fonctions liées à la session sont désactivés. Installez le kit correspondant fourni par le serveur, puis relancez le jeu.",
                    Language.Pt => "Os mods do servidor diferem do kit instalado. Heróis e outros recursos de sessão estão desativados. Atualize para o kit correspondente do servidor e reinicie o jogo.",
                    Language.Ru => "Моды сервера отличаются от установленного набора. Герои и другие функции, связанные с сеансом, отключены. Установите набор, который предлагает владелец сервера, и запустите игру снова.",
                    _ => "Los mods del servidor no coinciden con el kit instalado. Héroes y otras funciones de sesión están desactivados. Instala el kit correspondiente del servidor y vuelve a iniciar el juego."
                }, Tono.Atencion);

            // Starting the client silences the launcher's music.
            if (outcome.launched && _musica != null && _musica.Playing)
            {
                _musica.Stop();
                RefrescarBotonDeMusica();
            }

            RefrescarResumen();
            RefrescarFilasDeCuentas();

            // No confirmation window: the client opening already confirms it, and a modal
            // dialog would stay on top of the game waiting for someone to close it.
        }

        private Task<bool> ConfirmClientModsAsync(string host, ClientModManifest manifest, string fingerprint)
        {
            if (!IsVisible) return Task.FromResult(false);
            var words = _idioma switch
            {
                Language.En => (
                    Title: "Approve server mods",
                    Description: "Approving these mods lets the server {0} run code on your computer with your operating system account’s permissions, including reading the sessions this launcher has saved. While they run, the game session is not handed to the client mods. Verify the fingerprint with the server operator before approving.",
                    Fingerprint: "Manifest fingerprint", Approve: "Trust and play", Cancel: "Cancel"),
                Language.Fr => (
                    Title: "Approuver les mods du serveur",
                    Description: "En approuvant ces mods, vous autorisez le serveur {0} à exécuter du code sur votre ordinateur avec les droits de votre compte système, y compris lire les sessions enregistrées par ce lanceur. Pendant qu’ils tournent, la session de jeu n’est pas transmise aux mods du client. Vérifiez l’empreinte auprès du responsable du serveur avant d’approuver.",
                    Fingerprint: "Empreinte du manifeste", Approve: "Approuver et jouer", Cancel: "Annuler"),
                Language.Pt => (
                    Title: "Aprovar mods do servidor",
                    Description: "Ao aprovar estes mods, você permite que o servidor {0} execute código no seu computador com as permissões da sua conta no sistema operacional, incluindo ler as sessões salvas por este inicializador. Enquanto eles rodam, a sessão de jogo não é passada aos mods do cliente. Confira a impressão digital com o responsável pelo servidor antes de aprovar.",
                    Fingerprint: "Impressão digital do manifesto", Approve: "Confiar e jogar", Cancel: "Cancelar"),
                Language.Ru => (
                    Title: "Разрешить моды сервера",
                    Description: "Разрешив эти моды, вы позволяете серверу {0} выполнять код на вашем компьютере с правами вашей учетной записи в системе, в том числе читать сеансы, сохраненные этим лаунчером. Пока они работают, игровой сеанс не передается модам клиента. Прежде чем разрешить, сверьте отпечаток с владельцем сервера.",
                    Fingerprint: "Отпечаток манифеста", Approve: "Доверять и играть", Cancel: "Отмена"),
                _ => (
                    Title: "Aprobar mods del servidor",
                    Description: "Al aprobar estos mods, permites que el servidor {0} ejecute código en tu ordenador con los permisos de tu cuenta del sistema operativo, incluida la lectura de las sesiones que guarda este lanzador. Mientras se ejecutan, la sesión de juego no se entrega a los mods del cliente. Verifica la huella con el responsable del servidor antes de aprobar.",
                    Fingerprint: "Huella del manifiesto", Approve: "Confiar y jugar", Cancel: "Cancelar")
            };
            var lines = new List<string>
            {
                string.Format(words.Description, host), "", $"{words.Fingerprint} (SHA-256)", fingerprint, ""
            };
            lines.AddRange(manifest.Mods.Select(entry => $"{entry.Name}{Environment.NewLine}{entry.Sha256}"));
            return Dialogs.ConfirmAsync(this, words.Title, string.Join(Environment.NewLine, lines),
                words.Approve, words.Cancel, scrollMessage: true);
        }

        private void Ocupado(bool si)
        {
            _ocupado = si;
            Cursor = new Cursor(si ? StandardCursorType.Wait : StandardCursorType.Arrow);
            HabilitarCampos();
            RefrescarResumen();
        }

        private void GuardarCuentas()
        {
            try
            {
                LauncherPreferences.SaveAccounts(_cuentas.Select(a => new LauncherPreferences.SavedAccount
                {
                    AccountId = a.AccountId,
                    Login = a.Login,
                    Nickname = a.Nickname,
                    Token = a.Token,
                    RefreshToken = a.RefreshToken,
                    ExpiresAtUnix = a.ExpiresAtUnix,
                    Selected = a.Selected,
                }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                Program.LogDebug($"[Launcher] Accounts could not be saved: {ex.Message}");
                Avisar(SetupTexts.AccountsSaveFailed(_idioma, ex.Message));
            }
        }
    }
}
