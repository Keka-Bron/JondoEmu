using Jondo.Unity.Launcher;
using System;
using System.Collections.Immutable;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Mods;

namespace Jondo.Unity.Server
{
    class Program
    {
        /// <summary>The desktop owns the main thread; the same server can run without a desktop.</summary>
        [STAThread]
        static void Main(string[] args)
        {
            ConsoleLogBuffer.Initialize();

            // Started again by the one before it, to apply its settings: it waits for that one to be gone.
            WaitForThePreviousRun(args);

            TemporisHost.Identify(args);
            if (!Contract.CogerElSitio(TemporisHost.InstanceName))
            {
                Console.WriteLine("[!] There is already a Jondo server running in this session. This one closes.");
                Thread.Sleep(2500);
                return;
            }

            // The launcher's updater asks it to close this way before replacing its files.
            using var stopSignal = Contract.ListenForStop(TemporisHost.InstanceName, () => RequestShutdown("the updater asked"));

            try
            {
                TemporisHost.WatchParent();
                _headless = TemporisHost.Season != 0 || UI.ServerLaunch.Headless(args);
                // A last stop when the process ends another way (a closed console window, a kill).
                AppDomain.CurrentDomain.ProcessExit += (_, _) => StopServices();
                Console.CancelKeyPress += (_, e) =>
                {
                    e.Cancel = true;
                    RequestShutdown("Ctrl+C");
                };
                var headlessStopped = OperatingSystem.IsWindows() && _headless ? new TaskCompletionSource() : null;
                using var sigterm = OperatingSystem.IsWindows() && headlessStopped == null ? null :
                    PosixSignalRegistration.Create(PosixSignal.SIGTERM, HandleTerminationSignal);
                using var sighup = headlessStopped == null ? null :
                    PosixSignalRegistration.Create(PosixSignal.SIGHUP, HandleTerminationSignal);

                if (_headless)
                {
                    try { RunServerAsync().GetAwaiter().GetResult(); }
                    finally { headlessStopped?.SetResult(); }
                }
                else UI.ServerApp.Run(args);

                void HandleTerminationSignal(PosixSignalContext context)
                {
                    context.Cancel = true;
                    RequestShutdown(context.Signal.ToString());
                    // Windows can terminate the process as soon as the console callback returns.
                    headlessStopped?.Task.GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                string failure = StartupFailure(ex);
                Console.WriteLine(failure);
                LogFile.Debug.WriteLine(failure);
            }
            finally
            {
                if (UI.ServerApp.BackendTask is { IsCompleted: false } backend)
                {
                    RequestShutdown("desktop ended");
                    backend.GetAwaiter().GetResult();
                }
                Contract.SoltarElSitio();
            }
        }

        private static bool _headless;
        private static volatile bool _ready;
        private static volatile string _failure;
        internal static bool Ready => _ready && !IsShuttingDown;
        internal static string Failure => _failure;
        private static volatile ImmutableDictionary<string, ServerModStartupIssue> _modStartupIssues =
            ImmutableDictionary.Create<string, ServerModStartupIssue>(StringComparer.OrdinalIgnoreCase);
        internal static ImmutableDictionary<string, ServerModStartupIssue> ModStartupIssues => _modStartupIssues;

        internal static async Task RunServerAsync()
        {
            try { await StartServicesAndWaitAsync(); }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                _failure = StartupFailure(ex);
                Console.WriteLine(Failure);
                LogFile.Debug.WriteLine(Failure);
            }
            finally
            {
                _ready = false;
            }
            if (_restartRequested != 0 && Failure == null)
            {
                if (UI.ServerLaunch.RestartByExit())
                {
                    // The supervisor (Docker's restart policy) starts the next run.
                    Environment.ExitCode = UI.ServerLaunch.RestartExitCode;
                    Console.WriteLine("[+] The server exits so that its supervisor starts it again with its new settings.");
                }
                else StartTheNextRun();
            }
        }

        /// <summary>The complete failure written before a WinExe exits during startup.</summary>
        internal static string StartupFailure(Exception error)
            => $"[!] Fatal error while starting Jondo Server:{Environment.NewLine}{error}";

        private static async Task StartServicesAndWaitAsync()
        {
            try { Console.Clear(); } catch { }
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("======================================================================");
            Console.WriteLine("                         JONDO — SERVER                              ");
            Console.WriteLine("======================================================================");
            Console.ResetColor();

            // A task let go without being awaited -- a clock, a background release, a send -- that
            // fails takes its exception with it, and some twenty of them are started that way. They
            // reach the log here instead of vanishing.
            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                Console.WriteLine($"[!] A background task failed: {e.Exception.GetBaseException().Message}");
                LogDebug(e.Exception.ToString());
                e.SetObserved();
            };

            // 0. Resolved data paths. Everything the emulator needs now lives inside its own
            //    folder; the root is derived from the assembly location, not hardcoded.
            Paths.LogResolvedPaths();
            Console.WriteLine($"[Protocol] Game profile: {Jondo.Unity.Protocol.Game.Wire.GameCodec.JondoVersion}");
            // Freeze this run's settings before the desktop can save edits for the next run.
            ServerSettings.LoadAtStartup();

            // 1. Initialize Database and Map Manager
            Console.WriteLine("[+] Initializing Database...");
            // Either database seeding or monster placement can be the first to need the maps.
            var cells = new MapManager.CellPreload();
            DatabaseManager.Initialize(cells);

            Console.WriteLine("[+] Initializing MobSpawnManager...");
            // In front of the monsters on purpose, and this was a real bug: the
            // seeder reads DungeonRooms so as not to empty the dungeons with the indoor
            // ban, and whoever writes that table is DungeonManager. Being behind, what
            // it read was what the PREVIOUS start had left written. Now it also puts the
            // boss in his last room, which without this does not exist.
            Managers.DungeonManager.Initialize();
            Managers.MobSpawnManager.InitializeAndSpawnAll(cells);

            Console.WriteLine("[+] Initializing Map Manager...");
            MapManager.Initialize();
            ExperienceTable.Initialize();
            Managers.SpellTable.Initialize();
            Managers.BreedStatCost.Initialize();
            Managers.EffectTable.Initialize();
            Managers.ItemSets.Initialize();
            Managers.EffectFields.Initialize();
            Managers.JobManager.Initialize();
            Managers.SkillManager.Initialize();
            Managers.RecipeManager.Initialize();
            Managers.Interactives.Initialize();
            Managers.HavenBagStore.Initialize();
            Managers.StorageStacks.Initialize();
            Managers.Bank.Initialize();
            Managers.CosmeticCollection.Initialize();
            Managers.Wardrobe.Initialize();
            Managers.Outfits.Initialize();
            Managers.Titles.Initialize();
            Managers.Cosmetics.Initialize();
            Managers.EquipmentSkins.Initialize();
            Managers.KoliseoMaps.Initialize();
            Managers.DungeonPlacements.Initialize();
            // The jail's sentences still running, and the clock that ends them.
            Managers.Jail.Initialize();
            // The bans of the staff's ".ban", kept across restarts (the mutes are not).
            Managers.Sanctions.Initialize();
            Managers.Dreams.Initialize();
            Managers.Merkasako.Initialize();
            Managers.Zaapis.Initialize();
            Managers.Transports.Initialize();
            Managers.Companions.Initialize();
            Managers.Bins.Initialize();
            Managers.Anomalies.Initialize();
            Managers.AnomalyZones.Start();
            Managers.Houses.Initialize();
            Managers.HouseStore.Initialize();
            Managers.GuildChests.Initialize();
            // After Houses on purpose: TeleportManager rejects the routes that fall on a
            // house door, and for that the houses have to be loaded already.
            Managers.TeleportManager.Initialize();
            Managers.Resources.Initialize();
            Managers.Workshops.Initialize();
            // Before the registry, which declares their counters; the book of lots on sale with
            // them, and what ran out of time while the server was down goes back to its sellers.
            Managers.Marketplaces.Initialize();
            Managers.MarketplaceListings.Initialize();
            Handlers.MarketplaceHandler.SweepExpiredAsync().GetAwaiter().GetResult();
            Managers.Forgemagic.Initialize();
            Managers.InfoMessages.Initialize();
            Managers.Challenges.Initialize();
            Managers.Challenges.OnlyOffer(Handlers.ChallengeWatcher.Watched);
            Managers.InteractiveRegistry.Initialize();
            Managers.Mounts.Initialize();
            // Vendors goes FIRST: Npcs already needs to know whom not to seed, and NpcShops
            // on whom to pile whose catalogue.
            Network.UnknownPackets.Initialize();
            Managers.Vendors.Initialize();
            Managers.Npcs.Initialize();
            // The groups seeded in the scenery or in the middle of the map, spread over cells one can stand
            // on, away from the NPCs (maps, interactives and NPCs read).
            Managers.MobSpawnManager.PlaceOnWalkableCells();

            // After the NPCs on purpose: it reads their templates to know with which reply
            // each guardian offers the bundle and with which the key.
            var replyTexts = Managers.NpcReplyTexts.Load();
            Managers.DungeonDoor.Initialize(replyTexts);
            // Elmer's expeditions: his template and the catalogue, both read by now.
            Managers.Expeditions.Initialize();
            // Behind the NPCs too, and for the same reason: the bankers are found in their templates.
            Managers.Bankers.Initialize(replyTexts);
            Managers.NpcShops.Initialize();
            // After Npcs because the quests hang from their dialogues, and the catalogue is
            // Ankama's and does not change: it is read once and all the sessions share it.
            Managers.Quests.Load();
            Managers.Readables.Load();
            Managers.HourItems.Load();
            Managers.InteractiveMessages.Load();
            Managers.FloorRiddles.Load();
            Managers.DungeonExitRooms.Load();
            Managers.FightWinAlterations.Load();
            Managers.IdolRules.Load();
            // After the quests: 259 achievements are earned by finishing one, and the catalogue is indexed
            // by quest when loaded.
            Managers.Achievements.Load();
            // The alliances' and guilds' members whose character was deleted before a deletion took
            // them out: out now, a leader's rank handed on and an emptied alliance dissolved.
            Handlers.AllianceHandler.SweepGoneMembers();
            Handlers.GuildHandler.SweepGoneMembers();
            // Behind the quests as well: the Almanax offerings are quests, and the calendar finds
            // their giver in the quest catalogue.
            Managers.Almanax.Load();
            // And today's saint in the temple, before anyone walks the NPCs' maps.
            Managers.AlmanaxTemple.Prepare();
            Managers.Emotes.Load();
            Managers.TokenShops.Initialize();

            RegressionGuardTests.Run();

            await RunEmulationAsync(Paths.ModsDirectory, ServerSettings.Current, ShutdownRequested,
                RunEmulationServicesAsync, StopServices, Console.WriteLine, issues => _modStartupIssues = issues);

            // The backend has stopped. Give the process a bounded time to exit.
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                Console.WriteLine("[!] The graceful shutdown did not finish in time. Forcing the exit.");
                Environment.Exit(0);
            });
        }

        internal static async Task RunEmulationAsync(string modsDirectory, ServerSettings settings, Task shutdown,
            Func<Mods.ServerModLoader, ClientModCatalog, Task> serve, Action stopServices, Action<string> log,
            Action<ImmutableDictionary<string, ServerModStartupIssue>>? publishIssues = null)
        {
            if (shutdown.IsCompleted) return;
            Mods.ServerModLoader? mods = null;
            try
            {
                mods = Mods.ServerModLoader.LoadConfigured(modsDirectory, settings, log, publishIssues: publishIssues);
                Mods.ServerModLoader.Running = mods;
                if (!shutdown.IsCompleted)
                    await serve(mods, new ClientModCatalog(modsDirectory, settings.ServedClientMods(), mods.ClientAssets));
            }
            finally
            {
                if (ReferenceEquals(Mods.ServerModLoader.Running, mods)) Mods.ServerModLoader.Running = null;
                // The network goes first, so no handler reaches a mod that has already stopped.
                try { stopServices(); }
                finally { mods?.Dispose(); }
            }
        }

        private static async Task RunEmulationServicesAsync(Mods.ServerModLoader mods, ClientModCatalog clientMods)
        {
            var activeClientMods = new ClientModCatalog(Paths.ModsDirectory, ServerSettings.Current.ServedClientMods());
            Console.WriteLine("[+] Starting services...");
            try
            {
                Console.WriteLine($"[+] Network binding: {ServerBinding.Description}.");
                if (ServerBinding.Public)
                {
                    Console.WriteLine("[!] Public binding does not encrypt traffic. Use it only on " +
                                      "a trusted network or behind a VPN/tunnel.");
                }
                var ports = TemporisHost.Ports;
                HaapiServer.Start(ports.Haapi, () => Volatile.Read(ref activeClientMods), mods.ControlRoutes);
                ZaapServer.Start(ports.Zaap);
                GameServerProxy.Start(ports.Game);
                GameNodeProxy.Start(ports.GameNode);
                ChatServer.Start(ports.Chat);
                if (TemporisHost.Season == 0)
                {
                    Dofus2.Dofus2Frontend.Start();
                    Wakfu.WakfuFrontend.Start();
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[!] Critical Error starting servers: {ex.Message}");
                Console.ResetColor();
                throw;
            }

            // Here too one was invited to type /help. There is nowhere to: this is a WinExe with no
            // console and nobody reads standard input —not a single Console.ReadLine is left in the
            // server—. The real commands are those of the game chat, and
            // CommandHandler hands them out according to the role of whoever types them.

            // The launches that are left hanging.
            //
            // A client that starts and never gets to connect to 5555 —or a launcher that closes
            // right in the middle— left the account marked as busy FOREVER, and the registry
            // rejected it on every later attempt. CreatedAtUtc had been set from the start
            // without anyone reading it; now it is what releases them.
            await using var launchCleanup = new System.Threading.Timer(
                _ => { try { Network.ClientLaunchRegistry.SoltarLosCaducados(TimeSpan.FromMinutes(5)); } catch { } },
                null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

            // The Koliseo's queues, looked at again every few seconds: the rating window widens
            // with the wait, so a match that was not possible at enrolment may be now.
            await using var matchmaking = new System.Threading.Timer(
                _ =>
                {
                    if (Interlocked.Exchange(ref _koliseoTicking, 1) != 0) return;
                    try { Handlers.KoliseoHandler.TickAsync().GetAwaiter().GetResult(); }
                    catch (Exception ex) { Console.WriteLine($"[Koliseo] The queue tick failed: {ex.Message}"); }
                    finally { Interlocked.Exchange(ref _koliseoTicking, 0); }
                },
                null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

            // The prisms' clock: weakened ones turning vulnerable, the conquests' minutes, the
            // pacified going back to normal (Handlers.ConquestHandler).
            await using var conquests = new System.Threading.Timer(
                _ =>
                {
                    if (Interlocked.Exchange(ref _conquestTicking, 1) != 0) return;
                    try { Handlers.ConquestHandler.TickAsync().GetAwaiter().GetResult(); }
                    catch (Exception ex) { Console.WriteLine($"[Conquest] The clock failed: {ex.Message}"); }
                    finally { Interlocked.Exchange(ref _conquestTicking, 0); }
                },
                null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

            // Osavora's seasons, one a week (OsavoraSeasonHandler).
            Handlers.OsavoraSeasonHandler.Start();
            Network.QuestStateService.StartClock();

            // The simulated players, when the settings ask for them: they come in through the
            // ports just opened, as clients do (Bots.SimulatedPlayers).
            Bots.SimulatedPlayers.Start(ServerSettings.Current);

            var initializationIssues = mods.StartupIssues;
            mods.StartGameplay();
            if (mods.StartupIssues != initializationIssues)
                clientMods = new ClientModCatalog(Paths.ModsDirectory, ServerSettings.Current.ServedClientMods(), mods.ClientAssets);
            Volatile.Write(ref activeClientMods, clientMods);

            await using var monsterWalks = new System.Threading.Timer(
                _ =>
                {
                    if (Interlocked.Exchange(ref _mobRoamingTicking, 1) != 0) return;
                    try { Managers.MobSpawnManager.RoamAsync().GetAwaiter().GetResult(); }
                    catch (Exception ex) { Console.WriteLine($"[Mob movement] {ex.Message}"); }
                    finally { Interlocked.Exchange(ref _mobRoamingTicking, 0); }
                },
                null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));

            if (!IsShuttingDown)
            {
                _ready = true;
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("\n[+] ALL EMULATION SERVICES ONLINE AND READY!");
                Console.ResetColor();
            }

            await using var seasons = IsShuttingDown ? null : TemporisHost.Start(ServerSettings.Current, Paths.Root);
            await ShutdownRequested;
        }

        private static readonly TaskCompletionSource _shutdown =
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        internal static Task ShutdownRequested => _shutdown.Task;

        /// <summary>Whether shutdown has already been asked for, so the window does not ask again.</summary>
        public static bool IsShuttingDown => Volatile.Read(ref _shutdownRequested) != 0;

        private static int _shutdownRequested;

        /// <summary>
        /// Shuts down like <see cref="RequestShutdown"/> and starts the server again, which is how
        /// the settings saved from the window take effect.
        /// </summary>
        public static void RequestRestart(string reason)
        {
            Interlocked.Exchange(ref _restartRequested, 1);
            RequestShutdown(reason);
        }

        private static int _restartRequested;

        /// <summary>
        /// One Koliseo tick at a time: the timer fires every five seconds whatever the last tick is
        /// doing, and each one held a pool thread blocked behind the one before.
        /// </summary>
        private static int _koliseoTicking;
        private static int _conquestTicking;
        private static int _mobRoamingTicking;

        /// <summary>The argument a restarted run gets: the process id of the run it replaces.</summary>
        private const string RestartAfter = "--restart-after";

        private static void StartTheNextRun()
        {
            try
            {
                var start = UI.ServerLaunch.Restart(Environment.ProcessPath!,
                    Environment.GetCommandLineArgs()[0], Environment.ProcessId, _headless);
                System.Diagnostics.Process.Start(start);
                Console.WriteLine("[+] The server starts again with its new settings.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[!] The server could not start again: {ex.Message}");
            }
        }

        /// <summary>Waits, for half a minute at most, for the run this one replaces to end.</summary>
        private static void WaitForThePreviousRun(string[] args)
        {
            int at = Array.IndexOf(args, RestartAfter);
            if (at < 0 || at + 1 >= args.Length || !int.TryParse(args[at + 1], out int previous)) return;
            try
            {
                using var process = System.Diagnostics.Process.GetProcessById(previous);
                process.WaitForExit(30_000);
            }
            catch (ArgumentException) { }       // already gone
            catch (InvalidOperationException) { }
        }

        /// <summary>
        /// Requests a graceful shutdown of the emulator. The server window calls it when closing.
        /// It is idempotent: it does not matter how many times it is called.
        /// </summary>
        public static void RequestShutdown(string reason)
        {
            if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0) return;
            Console.WriteLine($"[+] Shutting down the emulator ({reason})...");
            _shutdown.TrySetResult();
        }

        private static int _servicesStopped;

        private static void StopServices()
        {
            if (Interlocked.Exchange(ref _servicesStopped, 1) != 0) return;
            Console.WriteLine("[+] Stopping services...");
            try { Managers.PlayTime.WriteAll(); } catch { }
            try { Bots.SimulatedPlayers.Stop(); } catch { }
            try { Dofus2.Dofus2Bots.Stop(); } catch { }
            try { Wakfu.WakfuFrontend.Stop(); } catch { }
            try { HaapiServer.Stop(); } catch { }
            try { ZaapServer.Stop(); } catch { }
            try { GameServerProxy.Stop(); } catch { }
            try { GameNodeProxy.Stop(); } catch { }
            try { ChatServer.Stop(); } catch { }
            Console.WriteLine("[+] Services stopped.");
        }

        /// <summary>
        /// A line in the debug log.
        ///
        /// It wrote with File.AppendAllText, which opens the file, writes and closes it, on EVERY
        /// line; and the path was resolved every time, with its Directory.Exists inside. This is called
        /// constantly during a fight. Now the handle stays open and the path is
        /// resolved only once, but it is still flushed line by line: a debug log
        /// has to have written the last thing that happened right when the server dies.
        /// </summary>
        public static void LogDebug(string message)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
            Console.WriteLine(line);
            LogFile.Debug.WriteLine(line);
        }
    }
}
