using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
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
            TcpListener clients = new(IPAddress.Loopback, ClientPort), engine = new(IPAddress.Loopback, RegPort);
            try
            {
                clients.Start();
                engine.Start();
            }
            catch (SocketException)
            {
                return 0;   // Another hub is there already.
            }
            var start = new ProcessStartInfo(reg) { WorkingDirectory = Path.GetDirectoryName(reg)!, UseShellExecute = false };
            start.ArgumentList.Add("-reg-engine-port=" + RegPort);
            using var program = Process.Start(start);
            try
            {
                new FlashSoundHub(clients, engine).ServeAsync(FirstClient, AfterTheLast, CancellationToken.None).GetAwaiter().GetResult();
            }
            finally
            {
                clients.Stop();
                engine.Stop();
                try { if (program is { HasExited: false }) program.Kill(); }
                catch (InvalidOperationException) { }
            }
            return 0;
        }
    }

    /// <summary>What passes between the clients and Reg.</summary>
    internal sealed class FlashSoundHub(TcpListener clients, TcpListener engine)
    {
        private readonly List<TcpClient> _clients = [];
        private readonly List<byte[]> _waiting = [];
        private readonly SemaphoreSlim _toReg = new(1, 1), _toClients = new(1, 1);
        private TcpClient? _reg;
        private volatile bool _served;
        private long _emptySince = Stopwatch.GetTimestamp();

        /// <summary>Serves until nobody has come for <paramref name="first"/>, or the last client has been gone for <paramref name="after"/>.</summary>
        public async Task ServeAsync(TimeSpan first, TimeSpan after, CancellationToken cancel)
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            _ = AcceptAsync(clients, ClientAsync, stop.Token);
            _ = AcceptAsync(engine, RegAsync, stop.Token);
            try
            {
                while (true)
                {
                    await Task.Delay(250, stop.Token);
                    bool empty;
                    lock (_clients) empty = _clients.Count == 0;
                    if (empty && Stopwatch.GetElapsedTime(Volatile.Read(ref _emptySince)) > (_served ? after : first)) return;
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                await stop.CancelAsync();
            }
        }

        private static async Task AcceptAsync(TcpListener listener, Func<TcpClient, CancellationToken, Task> serve, CancellationToken cancel)
        {
            try
            {
                while (true) _ = serve(await listener.AcceptTcpClientAsync(cancel), cancel);
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        }

        private async Task ClientAsync(TcpClient client, CancellationToken cancel)
        {
            lock (_clients) _clients.Add(client);
            _served = true;
            await PumpAsync(client, ToRegAsync, cancel);
            lock (_clients)
            {
                _clients.Remove(client);
                if (_clients.Count == 0) Volatile.Write(ref _emptySince, Stopwatch.GetTimestamp());
            }
            client.Dispose();
        }

        private async Task RegAsync(TcpClient reg, CancellationToken cancel)
        {
            await _toReg.WaitAsync(cancel);
            try
            {
                _reg = reg;
                // What the clients said while Reg was starting, the login screen's music among it.
                foreach (byte[] message in _waiting) await WriteAsync(reg, message);
                _waiting.Clear();
            }
            finally { _toReg.Release(); }
            await PumpAsync(reg, ToClientsAsync, cancel);
        }

        private async Task ToRegAsync(byte[] message)
        {
            await _toReg.WaitAsync();
            try
            {
                if (_reg is { } reg) await WriteAsync(reg, message);
                else _waiting.Add(message);
            }
            finally { _toReg.Release(); }
        }

        private async Task ToClientsAsync(byte[] message)
        {
            await _toClients.WaitAsync();
            try
            {
                TcpClient[] all;
                lock (_clients) all = [.. _clients];
                foreach (var client in all) await WriteAsync(client, message);
            }
            finally { _toClients.Release(); }
        }

        private static async Task WriteAsync(TcpClient to, byte[] message)
        {
            try { await to.GetStream().WriteAsync(message); }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }

        /// <summary>Hands on every whole message: two clients talk to Reg over the one connection.</summary>
        private static async Task PumpAsync(TcpClient from, Func<byte[], Task> hand, CancellationToken cancel)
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
                    int end = pending.LastIndexOf((byte)'|') + 1;
                    if (end == 0) continue;
                    byte[] whole = [.. pending.GetRange(0, end)];
                    pending.RemoveRange(0, end);
                    await hand(whole);
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { }
        }
    }
}
