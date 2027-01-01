using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// The sound of the 2.07 client. The client plays nothing itself: it tells another program of its own, Reg, what to
    /// play, and both talk through a hub that used to be Ankama's updater. This is that hub, in a process of its own so
    /// that closing the launcher does not silence the game, and it starts and stops Reg.
    /// </summary>
    /// <remarks>
    /// Reg connects to one port and every client to another; what they say is text ended in <c>|</c>. What a client says
    /// goes to Reg as it is, and what Reg says goes to every client. Reg is an AIR program like the client, so it runs on
    /// the same captive runtime, from a folder made here with links to the player's copy.
    /// </remarks>
    internal static class FlashSound
    {
        /// <summary>The launcher's argument that makes it the hub.</summary>
        public const string Argument = "--flash-sound";

        /// <summary>Both programs take their port as an argument; their own 8080 and 8081 are often taken.</summary>
        public const int ClientPort = 28181;
        public const int RegPort = 28180;

        private static readonly TimeSpan FirstClient = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan AfterTheLast = TimeSpan.FromSeconds(20);

        private const string Descriptor = """
            <?xml version="1.0" encoding="utf-8" standalone="no"?>
            <application xmlns="http://ns.adobe.com/air/application/3.0">
            	<id>Reg</id>
            	<filename>Reg</filename>
            	<name>Reg (DOFUS Audio Subsystem)</name>
            	<versionNumber>1.0.0</versionNumber>
            	<initialWindow>
            		<content>Reg.swf</content>
            		<visible>false</visible>
            		<width>100</width>
            		<height>100</height>
            	</initialWindow>
            </application>
            """;

        /// <summary>
        /// Reg's folder inside the client's, ready to start; null when the client's copy has no sound program.
        /// </summary>
        public static string? Prepare(string folder)
        {
            string reg = Path.Combine(folder, "reg");
            if (!File.Exists(Path.Combine(reg, "Reg.swf")) || !Directory.Exists(Path.Combine(reg, "content"))) return null;
            string sound = Path.Combine(folder, ".sound");
            Directory.CreateDirectory(Path.Combine(sound, "META-INF", "AIR"));
            FlashClient.CopyIfOther(Path.Combine(folder, "Dofus.exe"), Path.Combine(sound, "Reg.exe"));
            FlashClient.CopyIfOther(Path.Combine(reg, "Reg.swf"), Path.Combine(sound, "Reg.swf"));
            FlashClient.CopyIfOther(Path.Combine(reg, "config.xml"), Path.Combine(sound, "config.xml"));
            if (File.Exists(Path.Combine(folder, "mimetype")))
                FlashClient.CopyIfOther(Path.Combine(folder, "mimetype"), Path.Combine(sound, "mimetype"));
            File.WriteAllText(Path.Combine(sound, "META-INF", "AIR", "application.xml"), Descriptor);
            FlashClient.Link(Path.Combine(sound, "Adobe AIR"), Path.Combine(folder, "Adobe AIR"));
            FlashClient.Link(Path.Combine(sound, "content"), Path.Combine(reg, "content"));
            return Path.Combine(sound, "Reg.exe");
        }

        /// <summary>Starts the hub for that folder. One already there keeps the port and serves this client too.</summary>
        public static void Start(string folder)
        {
            try
            {
                if (Prepare(folder) is not { } reg || Environment.ProcessPath is not { } self) return;
                var start = new ProcessStartInfo(self) { UseShellExecute = false, CreateNoWindow = true };
                start.ArgumentList.Add(Argument);
                start.ArgumentList.Add(reg);
                using var hub = Process.Start(start);
                // The client tries only once, as it starts.
                for (int i = 0; i < 50 && !Listening(); i++) Thread.Sleep(100);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                // The game plays without sound rather than not at all.
                Console.WriteLine($"[Launcher] The 2.07 client's sound could not be started: {ex.Message}");
            }
        }

        private static bool Listening()
            => Array.Exists(System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), e => e.Port == ClientPort);

        /// <summary>The hub's process: it lives while there is a client to serve.</summary>
        public static int RunMain(string reg)
        {
            if (Take() is not (var clients, var engine)) return 0;
            string log = Path.Combine(Path.GetDirectoryName(reg)!, "hub.log");
            using var program = new RegProgram(reg, RegPort);
            try
            {
                File.Delete(log);
                new FlashSoundHub(clients, engine, program.Start, line => Note(log, line))
                    .ServeAsync(FirstClient, AfterTheLast, CancellationToken.None).GetAwaiter().GetResult();
            }
            finally
            {
                clients.Stop();
                engine.Stop();
            }
            return 0;
        }

        /// <summary>
        /// The two ports. A hub that is there already serves this client too, unless it was about to end with the client
        /// before: this one waits for a little longer than that, to take its place.
        /// </summary>
        private static (TcpListener Clients, TcpListener Engine)? Take()
        {
            long since = Stopwatch.GetTimestamp();
            while (true)
            {
                TcpListener clients = new(IPAddress.Loopback, ClientPort), engine = new(IPAddress.Loopback, RegPort);
                try
                {
                    clients.Start();
                    engine.Start();
                    return (clients, engine);
                }
                catch (SocketException)
                {
                    clients.Stop();
                    engine.Stop();
                    if (Stopwatch.GetElapsedTime(since) > AfterTheLast * 1.5) return null;
                    Thread.Sleep(50);
                }
            }
        }

        private static void Note(string log, string line)
        {
            try { File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        /// <summary>The sound program. Started again, the one before is ended: it may hang instead of having died.</summary>
        private sealed class RegProgram(string path, int port) : IDisposable
        {
            private Process? _process;

            public void Start()
            {
                Dispose();
                var start = new ProcessStartInfo(path) { WorkingDirectory = Path.GetDirectoryName(path)!, UseShellExecute = false };
                start.ArgumentList.Add("-reg-engine-port=" + port);
                _process = Process.Start(start);
            }

            public void Dispose()
            {
                try { if (_process is { HasExited: false }) _process.Kill(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                _process?.Dispose();
                _process = null;
            }
        }
    }

    /// <summary>What passes between the clients and Reg.</summary>
    /// <remarks>
    /// Reg asks every three minutes whether anybody is still there, and ends two minutes later if nobody says so. It asks
    /// without the <c>|</c> that ends everything else, so the hub answers it itself: it knows who is there, and a client
    /// that loads something long would answer late. When Reg goes all the same, it is started again and told what it was
    /// playing, for the clients only speak of what changes.
    /// </remarks>
    /// <param name="startReg">Starts Reg, and again each time it goes; none when somebody else does.</param>
    internal sealed class FlashSoundHub(TcpListener clients, TcpListener engine, Action? startReg = null, Action<string>? log = null)
    {
        private const string Ping = "ping()", Pong = "0=>pong()|";
        private const int MostPending = 1 << 20;

        /// <summary>How long Reg may take to come, before another one is started.</summary>
        internal TimeSpan Arrival { get; init; } = TimeSpan.FromSeconds(60);

        /// <summary>How long it may take to read what it is told, before it is taken for hung.</summary>
        internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(20);

        /// <summary>Between two starts of Reg, for one that dies at once.</summary>
        internal TimeSpan Breath { get; init; } = TimeSpan.FromSeconds(3);

        private readonly List<Speaker> _clients = [];
        private readonly List<byte[]> _waiting = [];
        private readonly SemaphoreSlim _toReg = new(1, 1), _toClients = new(1, 1);
        private TcpClient? _reg;
        private bool _came;
        private volatile bool _served;
        private long _emptySince = Stopwatch.GetTimestamp(), _startedAt;

        private sealed record Speaker(TcpClient Client, FlashSoundMemory Memory);

        /// <summary>Serves until nobody has come for <paramref name="first"/>, or the last client has been gone for <paramref name="after"/>.</summary>
        public async Task ServeAsync(TimeSpan first, TimeSpan after, CancellationToken cancel)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            _ = AcceptAsync(clients, ClientAsync, stop.Token);
            _ = AcceptAsync(engine, RegAsync, stop.Token);
            StartReg("first start");
            try
            {
                while (true)
                {
                    await Task.Delay(250, stop.Token);
                    bool empty;
                    lock (_clients) empty = _clients.Count == 0;
                    if (empty && Stopwatch.GetElapsedTime(Volatile.Read(ref _emptySince)) > (_served ? after : first)) return;
                    if (Volatile.Read(ref _reg) is null && Stopwatch.GetElapsedTime(_startedAt) > (Volatile.Read(ref _came) ? Breath : Arrival))
                        StartReg("it was gone");
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                await stop.CancelAsync();
            }
        }

        private void StartReg(string why)
        {
            _startedAt = Stopwatch.GetTimestamp();
            if (startReg is null) return;
            // Until it comes, it has all the time a start needs.
            Volatile.Write(ref _came, false);
            log?.Invoke($"starting the sound program: {why}");
            try { startReg(); }
            catch (Exception ex)   // Whatever it is, the clients keep their connection: they only ever make one.
            {
                log?.Invoke($"it could not be started: {ex.Message}");
            }
        }

        private static async Task AcceptAsync(TcpListener listener, Func<TcpClient, CancellationToken, Task> serve, CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                try
                {
                    _ = serve(await listener.AcceptTcpClientAsync(cancel), cancel);
                }
                catch (SocketException) when (!cancel.IsCancellationRequested)
                {
                    await Task.Delay(50, CancellationToken.None);   // One that hung up at the door; the next may come.
                }
                catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }
            }
        }

        private async Task ClientAsync(TcpClient client, CancellationToken cancel)
        {
            var speaker = new Speaker(client, new FlashSoundMemory());
            lock (_clients) _clients.Add(speaker);
            _served = true;
            log?.Invoke("a client came");
            await PumpAsync(client, whole => ToRegAsync(whole, speaker.Memory), cancel);
            lock (_clients)
            {
                _clients.Remove(speaker);
                if (_clients.Count == 0) Volatile.Write(ref _emptySince, Stopwatch.GetTimestamp());
            }
            client.Dispose();
            log?.Invoke("a client left");
            // One that closed by force did not say so: its music would go on, and the other clients would stay mute.
            if (speaker.Memory.Goodbye() is { } goodbye) await ToRegAsync(goodbye, null);
        }

        private async Task RegAsync(TcpClient reg, CancellationToken cancel)
        {
            await _toReg.WaitAsync(CancellationToken.None);
            try
            {
                _reg?.Dispose();
                Volatile.Write(ref _reg, reg);
                Volatile.Write(ref _came, true);
                if (_told)
                {
                    List<Speaker> all;
                    lock (_clients) all = [.. _clients];
                    log?.Invoke($"the sound program is back: told again what {all.Count} client(s) had it play");
                    foreach (var speaker in all)
                        if (speaker.Memory.Said() is { Length: > 0 } said) await TellRegAsync(said);
                }
                else
                {
                    // What the clients said while Reg was starting, the login screen's music among it.
                    foreach (byte[] message in _waiting) await TellRegAsync(message);
                }
                _told = true;
                _waiting.Clear();
            }
            finally { _toReg.Release(); }
            await PumpAsync(reg, ToClientsAsync, cancel, PongAsync);
            if (Interlocked.CompareExchange(ref _reg, null, reg) == reg && !cancel.IsCancellationRequested) log?.Invoke("the sound program left");
            reg.Dispose();
        }

        /// <summary>Whether a Reg has been told something: the next one is told what there is to remember.</summary>
        private bool _told;

        private async Task PongAsync()
        {
            await _toReg.WaitAsync();
            try { await TellRegAsync(Encoding.UTF8.GetBytes(Pong)); }
            finally { _toReg.Release(); }
        }

        private async Task ToRegAsync(byte[] message, FlashSoundMemory? memory)
        {
            await _toReg.WaitAsync();
            try
            {
                try { memory?.Hear(Encoding.UTF8.GetString(message)); }
                catch (Exception ex) { log?.Invoke($"not understood: {ex.Message}"); }   // It is handed on all the same.
                if (_reg is not null) await TellRegAsync(message);
                else if (!_told) _waiting.Add(message);
            }
            finally { _toReg.Release(); }
        }

        /// <summary>One that reads nothing for so long is hung: it is let go, and another one started.</summary>
        private async Task TellRegAsync(byte[] message)
        {
            if (_reg is not { } reg) return;
            using var patience = new CancellationTokenSource(Patience);
            try { await reg.GetStream().WriteAsync(message, patience.Token); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                log?.Invoke($"the sound program does not listen: {ex.GetType().Name}");
                Interlocked.CompareExchange(ref _reg, null, reg);
                reg.Dispose();
            }
        }

        private async Task ToClientsAsync(byte[] message)
        {
            await _toClients.WaitAsync();
            try
            {
                Speaker[] all;
                lock (_clients) all = [.. _clients];
                foreach (var speaker in all) await WriteAsync(speaker.Client, message);
            }
            finally { _toClients.Release(); }
        }

        private static async Task WriteAsync(TcpClient to, byte[] message)
        {
            try { await to.GetStream().WriteAsync(message); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        /// <summary>Hands on every whole message: two clients talk to Reg over the one connection.</summary>
        /// <param name="pinged">Called for each ping, which has no end of its own and is not handed on.</param>
        private static async Task PumpAsync(TcpClient from, Func<byte[], Task> hand, CancellationToken cancel, Func<Task>? pinged = null)
        {
            var buffer = new byte[65536];
            var pending = new List<byte>();
            try
            {
                var stream = from.GetStream();
                while (true)
                {
                    int read = await stream.ReadAsync(buffer, cancel);
                    if (read == 0) return;
                    pending.AddRange(buffer.AsSpan(0, read));
                    while (pinged is not null && CollectionsMarshal.AsSpan(pending).IndexOf("ping()"u8) is >= 0 and var at)
                    {
                        pending.RemoveRange(at, Ping.Length);
                        await pinged();
                    }
                    int end = pending.LastIndexOf((byte)'|') + 1;
                    if (end == 0)
                    {
                        if (pending.Count > MostPending) pending.Clear();   // Nothing of theirs is this long.
                        continue;
                    }
                    byte[] whole = [.. pending.GetRange(0, end)];
                    pending.RemoveRange(0, end);
                    await hand(whole);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        }
    }

    /// <summary>
    /// What a client has told Reg that still holds: who it is, its volumes and options, and the music and the ambience that
    /// play. A passing sound is not kept, nor one of a place of the map, which the next map brings again.
    /// </summary>
    internal sealed class FlashSoundMemory
    {
        /// <summary>The first two digits of a sound's name say what it is (TubulSoundConfiguration): music, ambience, fight music.</summary>
        private static readonly string[] Lasting = ["20", "17", "29"];
        private const string FightMusic = "29";

        private readonly List<(string Key, string Message)> _said = [];
        private readonly Dictionary<string, string> _kindOf = [];
        private string _id = "";
        private bool _left;

        public void Hear(string messages)
        {
            foreach (string message in messages.Split('|', StringSplitOptions.RemoveEmptyEntries)) Hear1(message);
        }

        private void Hear1(string message)
        {
            int arrow = message.IndexOf("=>", StringComparison.Ordinal), open = message.IndexOf('(');
            if (arrow < 0 || open < arrow) return;
            string does = message[(arrow + 2)..open];
            string[] about = message[(open + 1)..].TrimEnd(')').Split(',');
            if (does == "sayGoodbye") _left = true;
            else if (message[..arrow] is not "0" and var id) _id = id;
            switch (does)
            {
                case "sayHello" or "optionMusicLoopValueChanged" or "setSilence" or "playIntro" or "switchIntro":
                    Keep(does, message);
                    break;
                case "stopIntro":
                    Drop(k => k is "playIntro" or "switchIntro");
                    break;
                case "setBusVolume" or "fadeBus":
                    Keep(does + about[0], message);
                    break;
                case "addSound" when about.Length > 1 && about[1].Length > 1 && Array.IndexOf(Lasting, about[1][..2]) >= 0:
                    string kind = about[1][..2];
                    Drop(k => k.StartsWith(kind + ":", StringComparison.Ordinal));
                    _kindOf[about[0]] = kind;
                    Keep($"{kind}:{does}", message);
                    break;
                case "playSound" or "setVolume" or "setFadeVolume" or "setLoops" when _kindOf.TryGetValue(about[0], out string? of)
                    && _said.Exists(s => s.Key == of + ":addSound" && s.Message.Contains($"({about[0]},", StringComparison.Ordinal)):
                    Keep($"{of}:{does}", message);
                    break;
                // Reg does not stop a music or an ambience: the next one takes its place.
                case "stopSound" when _kindOf.GetValueOrDefault(about[0]) == FightMusic:
                    Drop(k => k.StartsWith(FightMusic + ":", StringComparison.Ordinal));
                    break;
                case "removeAllSounds" or "desactivateSounds":
                    Drop(k => k.Contains(':'));
                    break;
            }
        }

        private void Keep(string key, string message)
        {
            int at = _said.FindIndex(s => s.Key == key);
            if (at >= 0) _said[at] = (key, message);
            else _said.Add((key, message));
        }

        private void Drop(Predicate<string> which) => _said.RemoveAll(s => which(s.Key));

        /// <summary>All of it, for a Reg that has just come.</summary>
        public byte[] Said() => Encoding.UTF8.GetBytes(string.Concat(_said.ConvertAll(s => s.Message + "|")));

        /// <summary>What the client should have said before it left, or null when it said it, or never spoke.</summary>
        public byte[]? Goodbye() => _left || _id.Length == 0 ? null : Encoding.UTF8.GetBytes($"0=>sayGoodbye();{_id}=>playSound(10,100)|");
    }
}
