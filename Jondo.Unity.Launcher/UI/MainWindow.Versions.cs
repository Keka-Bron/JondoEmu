using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// The version of the game played: the dropdown above the play button, what the chosen one still lacks, and the
    /// work of getting it and of changing from one server to the other.
    /// </summary>
    /// <remarks>
    /// The big button always does the next thing: it plays when all is there, and while something is missing it gets it.
    /// A card above it says what and from where, with the way to point at a client already on the disk.
    /// </remarks>
    public sealed partial class MainWindow
    {
        /// <summary>A row of the dropdown: its name, the client's number and how it stands.</summary>
        private sealed record OpcionDeVersion(GameVersion Juego, string Nombre, string Estado, bool Lista)
        {
            public override string ToString() => $"{Nombre} {Juego.Client}, {Estado}";
        }

        private bool _rellenandoVersiones;
        private VersionState _estadoVersion = new(GameVersion.Stable, "", "", true, true);

        /// <summary>The protocol of the server that answered last; empty while none has.</summary>
        private string _protocoloDelServidor = "";

        /// <summary>What each version's client weighs, once Ankama's file list has said it.</summary>
        private readonly Dictionary<GameVersion, long> _tamanoDelCliente = new();
        private bool _midiendoVersion;

        private void PrepararSelectorDeVersion()
        {
            SelectorVersion.ItemTemplate = new FuncDataTemplate<OpcionDeVersion>((opcion, _) =>
            {
                var fila = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
                var nombre = new TextBlock { Text = opcion?.Nombre ?? "", FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                var numero = new TextBlock
                {
                    Text = opcion?.Juego.Client ?? "", FontSize = 13, Margin = new Avalonia.Thickness(8, 0, 0, 0),
                    Foreground = new SolidColorBrush(LauncherSkin.TextSecondary), VerticalAlignment = VerticalAlignment.Center,
                };
                var estado = new TextBlock
                {
                    Text = opcion?.Estado ?? "", FontSize = 12, Margin = new Avalonia.Thickness(12, 0, 4, 0),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
                    Foreground = new SolidColorBrush(opcion?.Lista == true ? LauncherSkin.OnlineGreen : LauncherSkin.Warning),
                };
                Grid.SetColumn(numero, 1);
                Grid.SetColumn(estado, 2);
                fila.Children.AddRange([nombre, numero, estado]);
                return fila;
            });
            SelectorVersion.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        }

        /// <summary>Looks again at what there is of each version and shows it: the dropdown, the card and the button.</summary>
        private void RefrescarVersion()
        {
            bool local = LauncherPreferences.ServerIsLocal;
            var elegido = LauncherPreferences.GameVersion;
            var estados = GameVersion.Offered.Select(v => VersionState.Look(v, local)).ToList();
            _estadoVersion = estados.First(e => e.Game == elegido);
            MostrarVersiones(estados, local);
        }

        private void MostrarVersiones(IReadOnlyList<VersionState> estados, bool local)
        {
            RotuloVersion.Text = VersionTexts.Label(_idioma);
            var opciones = estados.Select(e => new OpcionDeVersion(e.Game, VersionTexts.Name(_idioma, e.Game),
                e.Ready ? VersionTexts.Ready(_idioma)
                : e is { ClientReady: true, ServerThere: true } ? VersionTexts.ToUpdate(_idioma)
                : e.ClientReady ? VersionTexts.ToPrepare(_idioma)
                : VersionTexts.ToDownload(_idioma), e.Ready)).ToList();
            _rellenandoVersiones = true;
            try
            {
                SelectorVersion.ItemsSource = opciones;
                SelectorVersion.SelectedIndex = opciones.FindIndex(o => o.Juego == _estadoVersion.Game);
            }
            finally { _rellenandoVersiones = false; }
            // Somebody else's server has the version it has.
            SelectorVersion.IsEnabled = local;

            string nota = VersionTexts.Note(_idioma, _estadoVersion.Game);
            NotaVersion.Text = nota;
            NotaVersion.IsVisible = nota.Length > 0 && _estadoVersion.Ready;

            TarjetaVersion.IsVisible = !_estadoVersion.Ready && _actualizacion == null;
            if (TarjetaVersion.IsVisible) RellenarTarjetaDeVersion();
            RefrescarResumen();
        }

        private void RellenarTarjetaDeVersion()
        {
            var estado = _estadoVersion;
            string cual = estado.Game.Client, carpeta = estado.ClientReady ? "" : PlanearCdn(PlataformaCdn, estado.Game).Folder;
            bool aMedias = estado.Halfway || (carpeta.Length > 0 && !estado.WrongClient && Directory.Exists(Path.Combine(carpeta, ClientCdn.WorkFolder)));
            TituloFalta.Text = estado.WrongClient ? VersionTexts.AnotherClient(_idioma, estado.ClientVersion.Length > 0 ? estado.ClientVersion : "?", cual)
                             : aMedias ? VersionTexts.HalfClient(_idioma, cual)
                             : !estado.ClientReady ? VersionTexts.NoClient(_idioma, cual)
                             : estado.ServerThere ? VersionTexts.OldServer(_idioma, cual)
                             : VersionTexts.NoServer(_idioma, cual);
            TextoBotonYaLoTengo.Text = VersionTexts.IHaveIt(_idioma);
            BotonYaLoTengo.IsVisible = !estado.ClientReady;
            ToolTip.SetTip(TextoFalta, carpeta.Length > 0 ? carpeta : null);
            if (estado.ClientReady)
            {
                TextoFalta.Text = VersionTexts.ServerHow(_idioma);
                return;
            }
            string tamano = _tamanoDelCliente.TryGetValue(estado.Game, out long bytes) ? Format.Bytes(bytes) : "";
            TextoFalta.Text = VersionTexts.ClientHow(_idioma, tamano, CarpetaCorta(carpeta));
            if (tamano.Length == 0) _ = MedirElClienteDeLaVersionAsync(estado.Game);
        }

        /// <summary>A folder in a line of the card: a deep one keeps its drive and where it ends; the tip has it whole.</summary>
        private static string CarpetaCorta(string carpeta)
        {
            string[] partes = carpeta.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            return carpeta.Length <= 48 || partes.Length < 4 ? carpeta
                : string.Join(Path.DirectorySeparatorChar, Path.GetPathRoot(carpeta)!.TrimEnd(Path.DirectorySeparatorChar), "…", partes[^2], partes[^1]);
        }

        /// <summary>How much the client to download is, by Ankama's own list of its files, which the download uses afterwards.</summary>
        private async Task MedirElClienteDeLaVersionAsync(GameVersion juego)
        {
            // The window drawn in the tests has no network to ask.
            if (_midiendoVersion || !_reloj.IsEnabled) return;
            _midiendoVersion = true;
            try
            {
                string plataforma = PlataformaCdn;
                long tamano = await Task.Run(async () =>
                    await ClientCdn.IsServedAsync(Http.Shared, juego.Client, plataforma, CancellationToken.None)
                        ? ClientCdn.Size(await ClientCdn.ManifestAsync(Http.Shared, juego.Client, plataforma, null, CancellationToken.None))
                        : 0L);
                if (tamano > 0) _tamanoDelCliente[juego] = tamano;
            }
            catch (Exception ex) { Console.WriteLine($"[Version] The size of client {juego.Client} could not be read: {ex.Message}"); }
            finally { _midiendoVersion = false; }
            if (_tamanoDelCliente.ContainsKey(juego) && _estadoVersion.Game == juego && !_estadoVersion.ClientReady) RellenarTarjetaDeVersion();
        }

        private async void AlElegirVersion(object? remitente, SelectionChangedEventArgs e)
        {
            if (_rellenandoVersiones || SelectorVersion.SelectedItem is not OpcionDeVersion opcion) return;
            if (opcion.Juego == LauncherPreferences.GameVersion) return;
            if (_ocupado || _trabajando) { RefrescarVersion(); return; }

            QuitarElAviso();
            LauncherPreferences.GameVersion = opcion.Juego;
            // Its client, its languages and its texture packs are others.
            _plataformaCdn = "";
            RefrescarIdiomasDelJuego();
            RefrescarRutaDelCliente();
            RefrescarPacks();
            // The server changes at once, unless somebody is playing: then not before they press play and say so.
            if (_estadoVersion.Ready && LauncherService.ActiveCount == 0) await AbrirElServidorDeLaVersionAsync();
        }

        /// <summary>Makes the server open be the chosen version's; false when it could not or the player would rather not.</summary>
        private async Task<bool> AbrirElServidorDeLaVersionAsync()
        {
            var juego = LauncherPreferences.GameVersion;
            if (!LauncherPreferences.ServerIsLocal || (_servidorEnLinea && _protocoloDelServidor == juego.Protocol)) return true;
            if (!await ConfirmarElCambioAsync(juego)) return false;

            bool abierto;
            Ocupado(true);
            Avisar(VersionTexts.Opening(_idioma, juego.Client), Tono.Atencion);
            try { abierto = await Task.Run(() => VersionSetup.OpenServerAsync(juego)); }
            catch (Exception ex)
            {
                Console.WriteLine($"[Version] The {juego.Client} server could not be opened: {ex.Message}");
                abierto = false;
            }
            finally { Ocupado(false); }

            MirarElEstado();
            if (abierto) QuitarElAviso();
            else Avisar(VersionTexts.ServerDidNotOpen(_idioma, juego.Client));
            return abierto;
        }

        /// <summary>Changing closes the server open, and whoever plays on it with it: they are asked first.</summary>
        private async Task<bool> ConfirmarElCambioAsync(GameVersion juego)
        {
            int dentro = LauncherService.ActiveCount;
            return dentro == 0 || _protocoloDelServidor == juego.Protocol
                   || await Dialogs.ConfirmAsync(this, VersionTexts.ChangeTitle(_idioma), VersionTexts.ChangeQuestion(_idioma, juego.Client, dentro),
                                                 VersionTexts.Change(_idioma), SetupTexts.Cancel(_idioma));
        }

        private void AlPulsarYaLoTengo(object? remitente, Avalonia.Interactivity.RoutedEventArgs e) => _ = ElegirClienteAsync();

        /// <summary>Gets whatever the chosen version lacks: its server, its client, and leaves the server open.</summary>
        private async Task PrepararLaVersionAsync()
        {
            if (_trabajando || _ocupado) return;
            if (_packEnMarcha != null) { Avisar(SetupTexts.CdnBusy(_idioma)); return; }
            QuitarElAviso();

            RefrescarVersion();
            var estado = _estadoVersion;
            var juego = estado.Game;
            if (estado.Ready) { await AbrirElServidorDeLaVersionAsync(); return; }

            string plataforma = PlataformaCdn;
            var plan = PlanearCdn(plataforma, juego);
            if (!estado.ClientReady && plan.Folder.Length == 0)
            {
                string? elegida = await PedirCarpetaDelCdnAsync(plataforma, plan.Version);
                if (elegida == null) return;
                plan = plan with { Folder = elegida, Verifies = File.Exists(Path.Combine(elegida, ClientCdn.ExecutableFor(plataforma))) };
            }
            // The usual version's client comes with its mods: the settings' own download, which ends offering them.
            if (juego == GameVersion.Stable) { await DescargarDelCdnAsync(plataforma, plan); return; }

            bool local = LauncherPreferences.ServerIsLocal;
            if (local && !await ConfirmarElCambioAsync(juego)) return;

            var trabajo = new VersionInstaller(juego, server: !estado.ServerReady, startServer: local,
                client: estado.ClientReady ? null : new(plataforma, plan.Folder, plan.Verifies), _idioma);
            EmpezarTrabajo(VersionTexts.Preparing(_idioma, juego.Client), trabajo.Steps, () => trabajo.Fraction, () => trabajo.Remaining);
            _alReintentar = () => _ = PrepararLaVersionAsync();
            var cancelar = _cancelarTrabajo!.Token;
            try { await Task.Run(() => trabajo.RunAsync(cancelar)); }
            catch (Exception ex)
            {
                // The client may have come even if the server did not start: it is not downloaded twice.
                if (trabajo.Client.Length > 0) LauncherPreferences.SetClientExecutable(trabajo.Client, juego);
                FallarTrabajo(ex);
                RefrescarRutaDelCliente();
                return;
            }

            if (trabajo.Client.Length > 0) LauncherPreferences.SetClientExecutable(trabajo.Client, juego);
            TerminarTrabajo(VersionTexts.Prepared(_idioma, juego.Client), VersionTexts.Note(_idioma, juego), SetupTexts.BackToLauncher(_idioma), () =>
            {
                MostrarVista(Vista.Normal);
                Recolocar();
            });
            RefrescarIdiomasDelJuego();
            RefrescarRutaDelCliente();
            RefrescarPacks();
            MirarElEstado();
        }

        /// <summary>For the tests: the dropdown and the card as they would be with those versions on the machine.</summary>
        internal void MostrarVersionesDeMentira(GameVersion elegida, params VersionState[] estados)
        {
            _estadoVersion = estados.First(e => e.Game == elegida);
            MostrarVersiones(estados, local: true);
            Recolocar();
        }

        /// <summary>For the tests: the size of a client as if Ankama's list had said it.</summary>
        internal void MedirDeMentira(GameVersion juego, long bytes) => _tamanoDelCliente[juego] = bytes;
    }
}
