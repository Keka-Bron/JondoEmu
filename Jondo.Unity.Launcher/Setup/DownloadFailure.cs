using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>What went wrong with a download, the most telling first: an error often carries several.</summary>
    internal enum DownloadFault { Dns, Proxy, Secure, DiskFull, Disk, Refused, Busy, Damaged, NoAnswer, Connection, Other }

    /// <summary>A try that failed and is about to be made again.</summary>
    internal readonly record struct DownloadRetry(string What, int Attempt, int Of, Exception Why);

    /// <summary>Tells what stopped a client's download: to the player in their language, and to us in one line of a log.</summary>
    internal static class DownloadFailure
    {
        public static DownloadFault Of(Exception ex)
        {
            var fault = DownloadFault.Other;
            foreach (var one in Chain(ex).Select(OfOne)) if (one < fault) fault = one;
            return fault;
        }

        private static IEnumerable<Exception> Chain(Exception? ex)
        {
            for (; ex != null; ex = ex.InnerException) yield return ex;
        }

        private static DownloadFault OfOne(Exception ex) => ex switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } => DownloadFault.Proxy,
            HttpRequestException { StatusCode: { } code } => IsBusy(code) ? DownloadFault.Busy : DownloadFault.Refused,
            HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => DownloadFault.Dns,
            HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } or AuthenticationException => DownloadFault.Secure,
            HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } => DownloadFault.Proxy,
            SocketException { SocketErrorCode: SocketError.HostNotFound or SocketError.NoData or SocketError.TryAgain } => DownloadFault.Dns,
            HttpRequestException or SocketException or EndOfStreamException => DownloadFault.Connection,
            TimeoutException or OperationCanceledException => DownloadFault.NoAnswer,
            PackException { Error: PackError.NotEnoughSpace } => DownloadFault.DiskFull,
            PackException { Error: PackError.DiskError } or UnauthorizedAccessException => DownloadFault.Disk,
            PackException { Error: PackError.VerifyFailed or PackError.ManifestCorrupt or PackError.BadManifest or PackError.FragmentMissing }
                or InvalidDataException or PackDownloader.CorruptChunkException => DownloadFault.Damaged,
            // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL and Linux's ENOSPC; ERROR_SHARING_VIOLATION.
            IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) or 28 } => DownloadFault.DiskFull,
            IOException { HResult: unchecked((int)0x80070020) } => DownloadFault.Disk,
            _ => DownloadFault.Other,
        };

        /// <summary>An answer that may be another one in a while.</summary>
        public static bool IsBusy(HttpStatusCode code)
            => (int)code >= 500 || code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;

        /// <summary>Worth asking again: the network or a server with too much to do. Not a refusal, nor the disk.</summary>
        public static bool IsTransient(Exception ex)
            => ex is HttpRequestException or IOException or OperationCanceledException
               && Of(ex) is not (DownloadFault.Refused or DownloadFault.Proxy or DownloadFault.DiskFull or DownloadFault.Disk);

        public static HttpStatusCode? StatusOf(Exception ex)
            => Chain(ex).OfType<HttpRequestException>().Select(h => h.StatusCode).FirstOrDefault(s => s != null);

        public const string AnkamaHost = "cytrus.cdn.ankama.com", GitHubHost = "github.com";

        /// <summary>
        /// Runs a client's download. What stops it becomes an error the player can read, and a line in the
        /// <see cref="DownloadLog"/>; only the player's own cancelling comes out as one.
        /// </summary>
        public static async Task<T> ToldAsync<T>(Language language, string version, string platform, CancellationToken cancel, Func<Task<T>> work,
                                                  string host = AnkamaHost)
        {
            try
            {
                return await work();
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { throw; }
            catch (SetupException ex) when (ex.InnerException == null)
            {
                DownloadLog.Write(version, platform, host, "stopped", ex);
                throw;
            }
            catch (Exception ex)
            {
                DownloadLog.Write(version, platform, host, "stopped", ex);
                throw new SetupException(SetupTexts.DownloadStopped(language, ex, host) + " " + SetupTexts.DownloadLogIs(language, DownloadLog.Shown), ex);
            }
        }

        /// <summary>Says each new try in the step's line, and writes it down.</summary>
        public static Action<DownloadRetry> Telling(SetupStep step, Language language, string version, string platform,
                                                     string host = AnkamaHost) => retry =>
        {
            step.Say(SetupTexts.DownloadRetrying(language, retry));
            DownloadLog.Write(version, platform, host, $"retry {retry.What} {retry.Attempt}/{retry.Of}", retry.Why);
        };
    }

    /// <summary>
    /// The lines a player can send us when a client does not download. Codes and types only: an exception's own
    /// words name folders, and those the player.
    /// </summary>
    internal static class DownloadLog
    {
        private const long Most = 256 << 10;
        private static readonly object Gate = new();

        public static string File { get; internal set; } = Path.Combine(UserDirectories.Data, "Jondo", "downloads.log");

        /// <summary>Where it is, as it can be pasted in the file explorer, without the player's name in it.</summary>
        public static string Shown => Environment.GetEnvironmentVariable("JONDO_PROFILE_ROOT") is { Length: > 0 } ? File
            : OperatingSystem.IsWindows() ? @"%LOCALAPPDATA%\Jondo\downloads.log" : "~/.local/share/Jondo/downloads.log";

        public static string Line(string version, string platform, string host, string what, Exception why)
        {
            var causes = new List<string>();
            for (Exception? ex = why; ex != null; ex = ex.InnerException)
                causes.Add(ex.GetType().Name + ex switch
                {
                    HttpRequestException { StatusCode: { } code } => $"({(int)code})",
                    HttpRequestException http => $"({http.HttpRequestError})",
                    SocketException socket => $"({socket.SocketErrorCode})",
                    PackException pack => $"({pack.Error})",
                    IOException io => $"(0x{io.HResult:X8})",
                    _ => "",
                });
            return $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z launcher={typeof(DownloadLog).Assembly.GetName().Version} os=\"{RuntimeInformation.OSDescription}\" "
                   + $"client={version} platform={platform} host={host} what=\"{what}\" "
                   + $"fault={DownloadFailure.Of(why)} cause={string.Join(">", causes)}";
        }

        public static void Write(string version, string platform, string host, string what, Exception why)
        {
            string line = Line(version, platform, host, what, why);
            Console.WriteLine("[Download] " + line);
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(File)!);
                    if (new FileInfo(File) is { Exists: true, Length: > Most }) System.IO.File.Delete(File);
                    System.IO.File.AppendAllText(File, line + Environment.NewLine);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
