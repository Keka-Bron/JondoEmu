using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI.Widgets;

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
            public override string ToString() => $"{Nombre} {Juego.Title}, {Estado}";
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
                if (opcion == null) return new Grid();
                bool nueva = opcion.Juego != GameVersion.Stable;
                bool flash = opcion.Juego.IsFlash, wakfu = opcion.Juego.IsWakfu;
                var claro = flash ? Color.Parse("#FDBA74") : wakfu ? Color.Parse("#5EEAD4") : nueva ? Color.Parse("#A78BFA") : LauncherSkin.Gold;
                var oscuro = flash ? Color.Parse("#9A3412") : wakfu ? Color.Parse("#0F766E") : nueva ? Color.Parse("#5B21B6") : Color.Parse("#7A5B12");

                var fila = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                var insignia = new Border
                {
                    Width = 42, Height = 42, CornerRadius = new Avalonia.CornerRadius(11), VerticalAlignment = VerticalAlignment.Center,
                    BorderThickness = new Avalonia.Thickness(1), BorderBrush = new SolidColorBrush(claro),
                    Background = new LinearGradientBrush
                    {
                        StartPoint = new(0, 0, Avalonia.RelativeUnit.Relative), EndPoint = new(1, 1, Avalonia.RelativeUnit.Relative),
                        GradientStops = { new GradientStop(claro, 0), new GradientStop(oscuro, 1) },
                    },
                    Child = new Icon
                    {
                        Kind = flash ? "clock" : wakfu ? "globe" : nueva ? "flask" : "shield", Width = 22, Height = 22, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                var textos = new StackPanel { Spacing = 2, Margin = new Avalonia.Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                textos.Children.Add(new TextBlock { Text = opcion.Nombre, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = Brushes.White });
                textos.Children.Add(new TextBlock
                {
                    FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
                    Inlines =
                    [
                        new Run(opcion.Juego.Title) { FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(flash ? Color.Parse("#FED7AA") : wakfu ? Color.Parse("#99F6E4") : nueva ? Color.Parse("#C4B5FD") : LauncherSkin.LightGold) },
                        new Run(" · " + VersionTexts.Tagline(_idioma, opcion.Juego)) { Foreground = new SolidColorBrush(LauncherSkin.TextSecondary) },
                    ],
                });
                var tono = opcion.Lista ? LauncherSkin.OnlineGreen : LauncherSkin.Warning;
                var estado = new Border
                {
                    CornerRadius = new Avalonia.CornerRadius(20), Padding = new Avalonia.Thickness(8, 4), VerticalAlignment = VerticalAlignment.Center,
                    Background = new SolidColorBrush(Color.FromArgb(0x2E, tono.R, tono.G, tono.B)),
                    Child = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Spacing = 5,
                        Children =
                        {
                            new Icon { Kind = opcion.Lista ? "check" : "download", Width = 12, Height = 12, Foreground = new SolidColorBrush(tono), VerticalAlignment = VerticalAlignment.Center },
                            new TextBlock { Text = opcion.Estado, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = new SolidColorBrush(tono), VerticalAlignment = VerticalAlignment.Center },
                        },
                    },
                };
                Grid.SetColumn(textos, 1);
                Grid.SetColumn(estado, 2);
                fila.Children.AddRange([insignia, textos, estado]);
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
            RefrescarEstado();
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
            SelectorVersion.Classes.Set("experimental", _estadoVersion.Game != GameVersion.Stable);
            var porProbar = estados.FirstOrDefault(e => e.Game != GameVersion.Stable && !e.Game.PlayedByAnyServer && !e.ServerThere);
            BotonNovedad.IsVisible = local && _estadoVersion.Game == GameVersion.Stable && porProbar != null;
            if (porProbar != null) BotonNovedad.Content = VersionTexts.Novelty(_idioma, porProbar.Game);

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
            if (estado.Game.IsFlash) { RellenarTarjetaFlash(estado); return; }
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

        /// <summary>The Flash client is never downloaded: the player points at theirs, and the AIR it runs on comes.</summary>
        private void RellenarTarjetaFlash(VersionState estado)
        {
            string cual = estado.Game.Client;
            TextoBotonYaLoTengo.Text = VersionTexts.IHaveIt(_idioma);
            BotonYaLoTengo.IsVisible = !estado.ClientReady;
            ToolTip.SetTip(TextoFalta, null);
            if (!Setup.FlashClient.RunsHere)
            {
                TituloFalta.Text = VersionTexts.NoClient(_idioma, cual);
                TextoFalta.Text = VersionTexts.FlashRunsOnlyOnWindows(_idioma);
                BotonYaLoTengo.IsVisible = false;
            }
            else if (estado.WrongClient)
            {
                TituloFalta.Text = VersionTexts.AnotherClient(_idioma, estado.ClientVersion.Length > 0 ? estado.ClientVersion : "?", cual);
                TextoFalta.Text = VersionTexts.FlashClientHow(_idioma);
            }
            else if (!estado.ClientReady)
            {
                TituloFalta.Text = VersionTexts.NoClient(_idioma, cual);
                TextoFalta.Text = Setup.FlashClient.DownloadedArchive() != null
                    ? VersionTexts.FlashArchiveFound(_idioma, Format.Bytes(Setup.FlashClient.ClientSize))
                    : VersionTexts.FlashClientHow(_idioma);
            }
            else
            {
                TituloFalta.Text = VersionTexts.FlashRuntimeMissing(_idioma);
                TextoFalta.Text = VersionTexts.FlashRuntimeHow(_idioma);
            }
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
            if (_estadoVersion.Ready && LauncherService.PlayingCount == 0) await AbrirElServidorDeLaVersionAsync();
        }

        /// <summary>Makes the server open be the chosen version's; false when it could not or the player would rather not.</summary>
        private async Task<bool> AbrirElServidorDeLaVersionAsync()
        {
            var juego = LauncherPreferences.GameVersion;
            if (!LauncherPreferences.ServerIsLocal || (_servidorEnLinea && (_protocoloDelServidor == juego.Protocol || juego.PlayedByAnyServer))) return true;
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
            int dentro = LauncherService.PlayingCount;
            return dentro == 0 || _protocoloDelServidor == juego.Protocol || (juego.PlayedByAnyServer && _servidorEnLinea)
                   || await Dialogs.ConfirmAsync(this, VersionTexts.ChangeTitle(_idioma), VersionTexts.ChangeQuestion(_idioma, juego.Client, dentro),
                                                 VersionTexts.Change(_idioma), SetupTexts.Cancel(_idioma));
        }

        private void AlPulsarNovedad(object? remitente, Avalonia.Interactivity.RoutedEventArgs e) => SelectorVersion.IsDropDownOpen = true;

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

            if (juego.IsFlash)
            {
                await PrepararFlashAsync(estado);
                return;
            }
            string plataforma = PlataformaCdn;
            var plan = PlanearCdn(plataforma, juego);
            if (!estado.ClientReady && plan.Folder.Length == 0)
            {
                string? elegida = await PedirCarpetaDelCdnAsync(plataforma, plan.Version);
                if (elegida == null) return;
                plan = plan with { Folder = elegida, Verifies = File.Exists(Path.Combine(elegida, ClientCdn.ExecutableFor(plataforma, plan.Version))) };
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

        /// <summary>The Flash client: the player's copy pointed at, then the AIR it runs on, then a server open.</summary>
        private async Task PrepararFlashAsync(VersionState estado, string? archivo = null)
        {
            var juego = estado.Game;
            if (!Setup.FlashClient.RunsHere) { Avisar(VersionTexts.FlashRunsOnlyOnWindows(_idioma)); return; }
            if (!estado.ClientReady)
            {
                archivo ??= Setup.FlashClient.DownloadedArchive();
                if (archivo == null)
                {
                    // The archive's host lets only a browser download it: the player does, and the launcher takes it from there.
                    try { Setup.FlashClient.OpenArchivePage(); }
                    catch (Exception ex) { Console.WriteLine($"[Version] The browser could not be opened: {ex.Message}"); }
                    Avisar(VersionTexts.FlashDownloadInBrowser(_idioma), Tono.Atencion);
                    return;
                }
            }
            else archivo = null;
            bool local = LauncherPreferences.ServerIsLocal;
            var trabajo = new VersionInstaller(juego, server: false, startServer: local && !_servidorEnLinea, client: null, _idioma, archivo);
            EmpezarTrabajo(VersionTexts.Preparing(_idioma, juego.Client), trabajo.Steps, () => trabajo.Fraction, () => trabajo.Remaining);
            _alReintentar = () => _ = PrepararLaVersionAsync();
            var cancelar = _cancelarTrabajo!.Token;
            try { await Task.Run(() => trabajo.RunAsync(cancelar)); }
            catch (Exception ex)
            {
                if (trabajo.Client.Length > 0) LauncherPreferences.SetClientExecutable(trabajo.Client, juego);
                FallarTrabajo(ex);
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
            MirarElEstado();
        }

        /// <summary>The 2.07 client from an archive the player chose: checked and unpacked, then the rest it lacks.</summary>
        private async Task InstalarFlashDesdeAsync(string archivo)
        {
            if (_trabajando || _ocupado) return;
            RefrescarVersion();
            await PrepararFlashAsync(_estadoVersion with { Client = "" }, archivo);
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
