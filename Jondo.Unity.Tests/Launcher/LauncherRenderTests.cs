using Avalonia;
using Avalonia.Controls;
using Application = Avalonia.Application;
using Color = Avalonia.Media.Color;
using Brushes = Avalonia.Media.Brushes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.Widgets;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Jondo.Unity.Tests.Launcher.LauncherRenderTests))]

namespace Jondo.Unity.Tests.Launcher
{
    /// <summary>
    /// That the Avalonia launcher really loads and draws.
    /// </summary>
    /// <remarks>
    /// The XAML is compiled by Avalonia itself on building, so the type names, the
    /// property names and the <c>x:Name</c>s are already checked when the solution compiles. What NOBODY
    /// checks until the window is opened are two things, and both blow up at
    /// run time:
    ///
    ///   - the <c>{DynamicResource}</c>s, which are resolved by name: a typo leaves the colour
    ///     unset and does not say so
    ///   - the hand drawing of the four custom controls —the title, the little flag, the status
    ///     dot and the spaced text—, which is new code
    ///
    /// With this a typo in a resource name or a drawing failure comes out here and not in the face
    /// of whoever opens the launcher.
    /// </remarks>
    public class LauncherRenderTests
    {
        /// <summary>The same application the launcher starts, without a real window.</summary>
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>()
                .UseSkia()
                // With the fake drawing -- what headless brings by default -- Render() never gets
                // called and the test would pass without drawing anything. With Skia it really
                // paints onto an in-memory canvas, which is the only thing that makes this test useful.
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

        [AvaloniaFact]
        public void Los_colores_del_xaml_existen_todos()
        {
            // Every name the XAML asks for with DynamicResource has to be set. If one is missing,
            // Avalonia does not complain: it leaves the property without a value and the button comes out grey.
            string[] pedidos =
            {
                "GreenTop", "GreenBottom", "GreenTopHover", "GreenBottomHover",
                "PurpleTop", "PurpleBottom",
                "GoldBrush", "LightGoldBrush", "SoftGoldBrush", "MutedGoldBrush",
                "GoldBorderBrush", "LightBrownBrush", "BorderBrownBrush",
                "BaseTextBrush", "CardTextBrush", "HighlightTextBrush",
                "FieldTextBrush", "FieldBackgroundBrush",
                "DisabledFieldBackgroundBrush", "DisabledFieldBorderBrush", "DisabledFieldTextBrush",
                "GreenBorderBrush", "PurpleBorderBrush",
                "CardFillBrush", "BarFillBrush", "BackgroundBrush",
                "RedBrush", "AlertBackgroundBrush", "AlertTextBrush", "LightBrownTextBrush",
            };

            foreach (string nombre in pedidos)
            {
                Assert.True(Application.Current!.Resources.ContainsKey(nombre),
                    $"The XAML asks for «{nombre}» and it is not set in App.axaml.cs.");
            }
        }

        [AvaloniaFact]
        public void El_verde_del_boton_de_jugar_es_el_de_la_paleta()
        {
            // That the resources exist is not enough: they have to bring the right colour.
            Application.Current!.Resources.TryGetValue("GreenTop", out object? arriba);
            Application.Current!.Resources.TryGetValue("GoldBrush", out object? oro);

            Assert.Equal(Color.FromUInt32(LauncherPalette.GreenTop), Assert.IsType<Color>(arriba));
            Assert.Equal(Color.FromUInt32(LauncherPalette.Gold),
                         Assert.IsType<SolidColorBrush>(oro).Color);
        }

        [AvaloniaTheory]
        [InlineData("es")]
        [InlineData("en")]
        [InlineData("fr")]
        [InlineData("ru")]
        public void Las_banderas_se_dibujan(string codigo)
        {
            Dibujar(new FlagIcon { Code = codigo });
        }

        [AvaloniaFact]
        public void El_punto_de_estado_se_dibuja_en_los_dos_estados()
        {
            Dibujar(new StatusDot { Online = true });
            Dibujar(new StatusDot { Online = false });
        }

        [AvaloniaFact]
        public void El_rotulo_pinta_algo_de_verdad()
        {
            // Not blowing up is not enough. The title was NOT BEING DRAWN since the move to
            // Avalonia and nobody noticed: the earlier test only checked that Render() did not
            // throw, and it did not throw -- it simply painted nothing. The reason was that
            // FormattedText.BuildGeometry returns an empty outline if the text carries no brush.
            //
            // So here pixels are counted: on black, the title has to leave gold.
            Assert.True(PintaAlgo(new LogoBanner(), 350, 120),
                        "The label has not painted a single pixel.");

            // And below a certain size it draws nothing ON PURPOSE: the window shrinks it
            // when it does not fit, and half a cut-off title is worse than none.
            Assert.False(PintaAlgo(new LogoBanner(), 40, 10));
        }

        /// <summary>Whether the control leaves any pixel different from the black background.</summary>
        private static unsafe bool PintaAlgo(Avalonia.Controls.Control control, double ancho, double alto)
        {
            var ventana = new Window
            {
                Width = ancho, Height = alto,
                Background = Brushes.Black,
                Content = control,
            };
            ventana.Show();

            using var lienzo = ventana.CaptureRenderedFrame();
            Assert.NotNull(lienzo);

            using var cerrojo = lienzo!.Lock();
            int distintos = 0;
            for (int y = 0; y < cerrojo.Size.Height; y++)
            {
                var fila = (byte*)cerrojo.Address + y * cerrojo.RowBytes;
                for (int x = 0; x < cerrojo.Size.Width; x++)
                {
                    // BGRA: it is enough for any of the three channels to step out of black.
                    if (fila[x * 4] > 24 || fila[x * 4 + 1] > 24 || fila[x * 4 + 2] > 24) distintos++;
                }
            }

            ventana.Close();
            return distintos > 200;
        }

        [AvaloniaFact]
        public void El_texto_espaciado_se_dibuja_con_y_sin_separacion()
        {
            // With zero spacing it is painted in one go, and with letter-by-letter spacing: they are two
            // different paths inside the same method.
            Dibujar(new SpacedText
            {
                Text = "CONECTAR", Spacing = 2, Shadow = true, FontSize = 16,
                FontFamily = LauncherSkin.Title, Foreground = Brushes.White,
            }, 300, 46);

            Dibujar(new SpacedText
            {
                Text = "CONECTAR", Spacing = 0, FontSize = 16,
                FontFamily = LauncherSkin.Title, Foreground = Brushes.White,
            }, 300, 46);

            // And the empty one does not fall over.
            Dibujar(new SpacedText { Text = "", FontSize = 16, FontFamily = LauncherSkin.Title }, 300, 46);
        }

        [AvaloniaFact]
        public void La_ventana_del_lanzador_se_construye_y_se_pinta()
        {
            // What the XAML compiler does NOT check: that the whole window is assembled and painted
            // with the styles on. It can be built here because the constructor no longer talks
            // to the server -- that is done on opening, in CargarLasCuentasAsync -- so the
            // test does not depend on there being a server nor on this machine's accounts.
            var ventana = new MainWindow { Width = 1000, Height = 660 };
            ventana.Show();
            ventana.CaptureRenderedFrame();
            ventana.Close();
        }

        [AvaloniaFact]
        public void Saved_server_dropdown_edits_the_selected_profile_without_activating_it()
        {
            var local = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Local", IsLocal = true };
            var remote = new LauncherPreferences.SavedServer
            {
                Name = "Docker", Host = "127.0.0.1", Ports = new() { Haapi = 18888 },
            };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([local, remote], local.Id));
                var selector = window.FindControl<ComboBox>("ServerProfileSelector")!;
                Assert.Equal(2, selector.ItemCount);
                Assert.False(window.FindControl<StackPanel>("PublicPortSettings")!.IsVisible);
                Assert.False(window.FindControl<Button>("UseServerProfileButton")!.IsEnabled);
                selector.SelectedItem = remote;
                Assert.Equal("Docker", window.FindControl<TextBox>("ServerProfileName")!.Text);
                Assert.Equal("127.0.0.1", window.FindControl<TextBox>("CampoServidorAjustes")!.Text);
                Assert.Equal("18888", window.FindControl<TextBox>("HaapiPortField")!.Text);
                Assert.True(window.FindControl<StackPanel>("PublicPortSettings")!.IsVisible);
                Assert.True(window.FindControl<Button>("UseServerProfileButton")!.IsEnabled);
                Assert.Contains("Local", window.FindControl<TextBlock>("ActiveServerProfileLabel")!.Text);
                Assert.Equal("Local", window.FindControl<TextBlock>("CurrentServerName")!.Text);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("es")]
        [InlineData("en")]
        [InlineData("fr")]
        [InlineData("pt")]
        [InlineData("ru")]
        public void Long_active_server_names_do_not_hide_the_status_or_overlap_header_navigation(string language)
        {
            var server = new LauncherPreferences.SavedServer { Name = new string('W', 100), Host = "one.example" };
            var window = new MainWindow { Width = 1100, Height = 700 };
            try
            {
                window.Show();
                window.DisplayServerProfiles(new([server], server.Id));
                window.HablarDeMentira(LauncherTexts.Parse(language));
                window.MostrarSeccionDeMentira("ajustes", instalado: true);
                window.CaptureRenderedFrame();
                var name = window.FindControl<TextBlock>("CurrentServerName")!;
                Assert.Equal(server.Name, name.Text);
                Assert.True(name.Bounds.Width <= 140);
                var lastTab = window.FindControl<Button>("SeccionAjustes")!;
                var pill = window.FindControl<Border>("PildoraEstado")!;
                double tabRight = lastTab.TranslatePoint(new Point(lastTab.Bounds.Width, 0), window)!.Value.X;
                double pillLeft = pill.TranslatePoint(default, window)!.Value.X;
                Assert.True(tabRight <= pillLeft, $"Navigation ends at {tabRight}, status starts at {pillLeft}.");
                Assert.True(window.FindControl<TextBlock>("TextoEstado")!.Bounds.Width > 0);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public async Task Server_dropdown_checks_show_loading_then_green_or_red_without_blocking_the_dispatcher()
        {
            var first = new LauncherPreferences.SavedServer { Name = "First", Host = "one.example" };
            var second = new LauncherPreferences.SavedServer { Name = "Second", Host = "two.example" };
            var window = new MainWindow();
            var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task checking = Task.CompletedTask;
            try
            {
                window.DisplayServerProfiles(new([first, second], first.Id));
                checking = window.ProbeSavedServersAsync(async (server, cancel) =>
                {
                    await finish.Task.WaitAsync(cancel);
                    return server.Id == first.Id;
                });
                var template = window.FindControl<ComboBox>("ServerProfileSelector")!.ItemTemplate!;
                var firstRow = Assert.IsType<Grid>(template.Build(first));
                var secondRow = Assert.IsType<Grid>(template.Build(second));
                Assert.True(firstRow.GetVisualDescendants().OfType<ProgressBar>().Single().IsVisible);
                Assert.False(firstRow.GetVisualDescendants().OfType<StatusDot>().Single().IsVisible);
                bool dispatched = false;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => dispatched = true);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(dispatched);
                Assert.False(checking.IsCompleted);
                finish.SetResult();
                await checking;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(firstRow.GetVisualDescendants().OfType<ProgressBar>().Single().IsVisible);
                var green = firstRow.GetVisualDescendants().OfType<StatusDot>().Single();
                var red = secondRow.GetVisualDescendants().OfType<StatusDot>().Single();
                Assert.True(green.IsVisible);
                Assert.True(green.Online);
                Assert.True(red.IsVisible);
                Assert.False(red.Online);
            }
            finally { finish.TrySetResult(); await checking; window.Close(); }
        }

        [AvaloniaFact]
        public async Task Dropdown_checks_cancel_old_batches_ignore_late_results_and_stop_when_the_window_closes()
        {
            var server = new LauncherPreferences.SavedServer { Name = "First", Host = "one.example" };
            var window = new MainWindow();
            window.Show();
            var finish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Task checking = Task.CompletedTask;
            try
            {
                window.DisplayServerProfiles(new([server], server.Id));
                CancellationToken oldToken = default;
                checking = window.ProbeSavedServersAsync((_, cancel) => { oldToken = cancel; return finish.Task; });
                await window.ProbeSavedServersAsync((_, _) => Task.FromResult(false));
                Assert.True(oldToken.IsCancellationRequested);
                finish.SetResult(true);
                await checking;
                Assert.True(window.AvailabilityOf(server.Id).HasResult);
                Assert.False(window.AvailabilityOf(server.Id).Online);
                CancellationToken closingToken = default;
                checking = window.ProbeSavedServersAsync((_, cancel) =>
                {
                    closingToken = cancel;
                    return Task.Delay(Timeout.Infinite, cancel).ContinueWith(_ => false, cancel);
                });
                window.Close();
                await checking;
                Assert.True(closingToken.IsCancellationRequested);
                Assert.False(window.AvailabilityOf(server.Id).Checking);
            }
            finally { finish.TrySetResult(false); await checking; if (window.IsVisible) window.Close(); }
        }

        [AvaloniaFact]
        public async Task Dropdown_checks_limit_concurrency_but_eventually_check_every_profile()
        {
            var servers = Enumerable.Range(1, 7).Select(number => new LauncherPreferences.SavedServer
                { Name = number.ToString(), Host = $"server{number}.example" }).ToArray();
            var window = new MainWindow();
            var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task checking = Task.CompletedTask;
            int running = 0, peak = 0, requests = 0;
            try
            {
                window.DisplayServerProfiles(new(servers, servers[0].Id));
                checking = window.ProbeSavedServersAsync(async (_, cancel) =>
                {
                    requests++;
                    peak = Math.Max(peak, ++running);
                    try { await finish.Task.WaitAsync(cancel); return true; }
                    finally { running--; }
                });
                Assert.Equal(4, running);
                Assert.All(servers, server => Assert.True(window.AvailabilityOf(server.Id).Checking));
                finish.SetResult();
                await checking;
                Assert.Equal(7, requests);
                Assert.Equal(4, peak);
                Assert.All(servers, server => Assert.True(window.AvailabilityOf(server.Id).Online));
            }
            finally { finish.TrySetResult(); await checking; window.Close(); }
        }

        [AvaloniaFact]
        public void Adding_a_server_starts_an_unsaved_draft_and_the_last_saved_server_cannot_be_deleted()
        {
            var local = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Local", IsLocal = true };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([local], local.Id));
                Assert.False(window.FindControl<Button>("DeleteServerProfileButton")!.IsEnabled);
                window.FindControl<Button>("AddServerProfileButton")!.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.Null(window.FindControl<ComboBox>("ServerProfileSelector")!.SelectedItem);
                Assert.Equal(1, window.FindControl<ComboBox>("ServerProfileSelector")!.ItemCount);
                Assert.Equal("", window.FindControl<TextBox>("ServerProfileName")!.Text);
                Assert.True(window.FindControl<TextBox>("CampoServidorAjustes")!.IsVisible);
                Assert.True(window.FindControl<Button>("GuardarServidor")!.IsEnabled);
                Assert.False(window.FindControl<Button>("UseServerProfileButton")!.IsEnabled);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("https://example.org/", "443")]
        [InlineData("https://example.org:8443", "8443")]
        [InlineData("http://example.org", "80")]
        public void Http_server_addresses_display_the_derived_api_port(string address, string port)
        {
            var server = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Remote", Host = "example.org" };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([server], server.Id));
                var apiPort = window.FindControl<TextBox>("HaapiPortField")!;
                Assert.True(apiPort.IsEnabled);
                window.FindControl<TextBox>("CampoServidorAjustes")!.Text = address;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(port, apiPort.Text);
                Assert.True(apiPort.IsEnabled);
                Assert.Equal(ServerPorts.Game.ToString(), window.FindControl<TextBox>("GamePortField")!.Text);
                window.FindControl<TextBox>("CampoServidorAjustes")!.Text = "example.org";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(apiPort.IsEnabled);
                Assert.Equal(ServerPorts.Haapi.ToString(), apiPort.Text);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("http://example.org")]
        [InlineData("https://example.org")]
        [InlineData("https://example.org:8443")]
        public void Editing_haapi_updates_the_url_and_saved_connection_without_changing_game_ports(string initialAddress)
        {
            var profile = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Remote", Host = initialAddress };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([profile], profile.Id));
                var address = window.FindControl<TextBox>("CampoServidorAjustes")!;
                var apiPort = window.FindControl<TextBox>("HaapiPortField")!;
                Assert.True(apiPort.IsEnabled);
                apiPort.Text = "32004";
                Assert.Equal("32004", apiPort.Text);
                Assert.Equal(new Uri(initialAddress).Scheme, new Uri(address.Text!).Scheme);
                Assert.Equal(32004, new Uri(address.Text!).Port);
                var server = window.ReadServerEditor();
                Assert.Equal(32004, server.Ports.Haapi);
                Assert.Equal(new Uri(address.Text!).GetLeftPart(UriPartial.Authority), server.Host);
                Assert.Equal(profile.Ports.Game, server.Ports.Game);
                Assert.Equal(profile.Ports.Chat, server.Ports.Chat);
                Assert.Equal(profile.Ports.Zaap, server.Ports.Zaap);
                apiPort.Text = "";
                Assert.Equal("", apiPort.Text);
                Assert.True(new Uri(address.Text!).IsDefaultPort);
                Assert.Equal(new Uri(initialAddress).Scheme, new Uri(address.Text!).Scheme);
                Assert.Equal(new Uri(address.Text!).Port, window.ReadServerEditor().Ports.Haapi);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Invalid_haapi_edits_are_not_replaced_by_the_urls_previous_port()
        {
            var profile = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Remote", Host = "http://example.org" };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([profile], profile.Id));
                var address = window.FindControl<TextBox>("CampoServidorAjustes")!;
                var apiPort = window.FindControl<TextBox>("HaapiPortField")!;
                string original = address.Text!;
                apiPort.Text = "0";
                Assert.Equal(original, address.Text);
                Assert.Throws<ArgumentException>(() => window.ReadServerEditor());
                Assert.Equal("0", apiPort.Text);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("")]
        [InlineData("32004")]
        public void Removing_an_http_url_restores_the_manually_entered_api_port(string port)
        {
            var server = new LauncherPreferences.SavedServer { Id = "legacy", Name = "NAS", Host = "nas.example" };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([server], server.Id));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var address = window.FindControl<TextBox>("CampoServidorAjustes")!;
                var apiPort = window.FindControl<TextBox>("HaapiPortField")!;
                apiPort.Text = port;
                address.Text = "https://nas.example";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(new Uri(address.Text!).Port.ToString(), apiPort.Text);
                address.Text = "http://nas.example:8443";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                address.Text = "nas.example";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(port, apiPort.Text);
                Assert.True(apiPort.IsEnabled);
            }
            finally { window.Close(); }
        }

        [AvaloniaFact]
        public void Switching_from_an_https_profile_restores_each_profiles_own_api_port()
        {
            var https = new LauncherPreferences.SavedServer
            {
                Id = "legacy", Name = "HTTPS", Host = "https://gateway.example",
                Ports = new() { Haapi = new Uri("https://gateway.example").Port },
            };
            var docker = new LauncherPreferences.SavedServer
            {
                Name = "Docker", Host = "127.0.0.1", Ports = new() { Haapi = 32004 },
            };
            var window = new MainWindow();
            try
            {
                window.DisplayServerProfiles(new([https, docker], https.Id));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var address = window.FindControl<TextBox>("CampoServidorAjustes")!;
                var apiPort = window.FindControl<TextBox>("HaapiPortField")!;
                window.FindControl<ComboBox>("ServerProfileSelector")!.SelectedItem = docker;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("32004", apiPort.Text);
                Assert.True(apiPort.IsEnabled);
                address.Text = "https://localhost";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                address.Text = "127.0.0.1";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("32004", apiPort.Text);
                window.FindControl<ComboBox>("ServerProfileSelector")!.SelectedItem = https;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                address.Text = "gateway.example";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(ServerPorts.Haapi.ToString(), apiPort.Text);
            }
            finally { window.Close(); }
        }

        [AvaloniaTheory]
        [InlineData("switch")]
        [InlineData("edit")]
        [InlineData("delete")]
        public void Active_server_changes_are_blocked_until_locally_launched_clients_exit(string action)
        {
            var local = new LauncherPreferences.SavedServer { Id = "legacy", Name = "Local", IsLocal = true };
            var remote = new LauncherPreferences.SavedServer { Name = "Remote", Host = "remote.example" };
            var launched = (System.Collections.Concurrent.ConcurrentDictionary<long, string>)typeof(LauncherService)
                .GetField("_arrancadosAqui", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .GetValue(null)!;
            const long account = 98_100;
            const string hash = "server-switch-test";
            var window = new MainWindow();
            try
            {
                launched[account] = hash;
                window.DisplayServerProfiles(new([local, remote], local.Id), action == "switch" ? remote.Id : local.Id);
                if (action == "edit")
                {
                    window.FindControl<Button>("AjusteServidorRemoto")!.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                    window.FindControl<TextBox>("CampoServidorAjustes")!.Text = "edited.example";
                }
                string button = action switch
                {
                    "switch" => "UseServerProfileButton",
                    "edit" => "GuardarServidor",
                    _ => "DeleteServerProfileButton",
                };
                window.FindControl<Button>(button)!.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.True(window.FindControl<Border>("Aviso")!.IsVisible);
                Assert.Equal(SetupTexts.ServerSwitchBlocked(LauncherPreferences.Language),
                    window.FindControl<TextBlock>("TextoAviso")!.Text);
                Assert.Contains("Local", window.FindControl<TextBlock>("ActiveServerProfileLabel")!.Text);
                Assert.True(window.FindControl<Button>("GuardarServidor")!.IsEnabled);
            }
            finally
            {
                LauncherService.LaunchCleanup(account, 1, "test-token", hash, (_, _, _) => { })();
                window.Close();
            }
        }

        /// <summary>Puts the control in a window with no screen and asks it to paint itself.</summary>
        private static void Dibujar(Avalonia.Controls.Control control, double ancho = 120, double alto = 40)
        {
            var ventana = new Window { Width = ancho, Height = alto, Content = control };
            ventana.Show();
            ventana.CaptureRenderedFrame();
            ventana.Close();
        }

        /// <summary>
        /// The installer shows everything at once: at the smallest window the launcher allows, at
        /// 1280x720, and at what a maximized window leaves on a 1920x1080 screen at 150 %, in every
        /// language, its panel has nothing to scroll.
        /// </summary>
        [AvaloniaTheory]
        [InlineData(1280, 656, "es", true)]
        [InlineData(1280, 656, "fr", true)]
        [InlineData(1280, 656, "pt", false)]
        [InlineData(1280, 720, "es", false)]
        [InlineData(1280, 720, "es", true)]
        [InlineData(1280, 720, "en", true)]
        [InlineData(1280, 720, "fr", true)]
        [InlineData(1280, 720, "pt", true)]
        [InlineData(1100, 700, "es", false)]
        [InlineData(1100, 700, "es", true)]
        [InlineData(1100, 700, "en", false)]
        [InlineData(1100, 700, "fr", false)]
        [InlineData(1100, 700, "fr", true)]
        [InlineData(1100, 700, "pt", false)]
        [InlineData(1100, 700, "pt", true)]
        [InlineData(1280, 656, "ru", false)]
        [InlineData(1280, 656, "ru", true)]
        [InlineData(1280, 720, "ru", true)]
        [InlineData(1100, 700, "ru", false)]
        [InlineData(1100, 700, "ru", true)]
        public void El_instalador_cabe_sin_desplazarse(int ancho, int alto, string idioma, bool descargar)
        {
            var ventana = new MainWindow { Width = ancho, Height = alto, MinHeight = 0 };
            ventana.Show();
            ventana.HablarDeMentira(LauncherTexts.Parse(idioma));
            ventana.MostrarInstaladorDeMentira(descargar);
            ventana.CaptureRenderedFrame();

            var desplaza = ventana.FindControl<ScrollViewer>("DesplazaInstalar")!;
            Assert.True(desplaza.Extent.Height <= desplaza.Viewport.Height + 0.5,
                        $"{desplaza.Extent.Height:0} of content in {desplaza.Viewport.Height:0} of panel");
            ventana.Close();
        }
    }
}
