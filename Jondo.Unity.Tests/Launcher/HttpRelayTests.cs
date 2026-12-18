using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Network;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

public sealed class HttpRelayTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Http_relay_preserves_requests_and_responses_with_the_upstream_host_and_verified_tls(bool https)
    {
        using var root = RootCertificate();
        using var certificate = ServerCertificate(root);
        using var destination = new TcpListener(IPAddress.Loopback, 0);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        destination.Start();
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var api = new UriBuilder(https ? Uri.UriSchemeHttps : Uri.UriSchemeHttp, "localhost",
            ((IPEndPoint)destination.LocalEndpoint).Port).Uri;
        var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
        policy.CustomTrustStore.Add(root);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
        var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
        Task relay = RemoteRelay.ForwardHttpAsync(accepted, api, timeout.Token,
            new SslClientAuthenticationOptions { CertificateChainPolicy = policy });
        const string body = "{\"test\":42}";
        const string responseBody = "{\"enLinea\":true}";
        Task serving = Task.Run(async () =>
        {
            using var upstream = await destination.AcceptTcpClientAsync(timeout.Token);
            using NetworkStream network = upstream.GetStream();
            using SslStream? tls = https ? new SslStream(network, leaveInnerStreamOpen: true) : null;
            if (tls != null)
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token);
            Stream stream = tls ?? (Stream)network;
            string headers = await ReadHeadersAsync(stream, timeout.Token);
            Assert.StartsWith("POST /api/estado?test=true HTTP/1.1\r\n", headers);
            Assert.Contains($"\r\nHost: {api.Authority}\r\n", headers);
            Assert.DoesNotContain("Host: 127.0.0.1", headers);
            Assert.Contains("\r\nConnection: close\r\n", headers);
            Assert.Contains("\r\nX-Test: caf\u00e9\r\n", headers);
            byte[] received = new byte[Encoding.UTF8.GetByteCount(body)];
            await stream.ReadExactlyAsync(received, timeout.Token);
            Assert.Equal(body, Encoding.UTF8.GetString(received));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 200 OK\r\nContent-Length: {responseBody.Length}\r\nConnection: close\r\n\r\n{responseBody}"), timeout.Token);
        }, timeout.Token);
        try
        {
            await client.GetStream().WriteAsync(Encoding.Latin1.GetBytes(
                $"POST /api/estado?test=true HTTP/1.1\r\nHost: 127.0.0.1:{ClientPorts.Haapi}\r\n"
                + $"Content-Length: {body.Length}\r\nX-Test: caf\u00e9\r\nConnection: keep-alive\r\n\r\n{body}"), timeout.Token);
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII, leaveOpen: true);
            string response = await reader.ReadToEndAsync(timeout.Token);
            Assert.StartsWith("HTTP/1.1 200 OK", response);
            Assert.EndsWith(responseBody, response);
            await Task.WhenAll(relay, serving).WaitAsync(timeout.Token);
        }
        finally
        {
            timeout.Cancel();
            await Task.WhenAll(relay, serving);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_https_certificates_are_rejected_before_forwarding_http_credentials(bool wrongHostname)
    {
        using var root = RootCertificate();
        using var certificate = ServerCertificate(root);
        using var destination = new TcpListener(IPAddress.Loopback, 0);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        destination.Start();
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var api = new UriBuilder(Uri.UriSchemeHttps, wrongHostname ? "127.0.0.1" : "localhost",
            ((IPEndPoint)destination.LocalEndpoint).Port).Uri;
        SslPolicyErrors? observedErrors = null;
        var options = new SslClientAuthenticationOptions
        {
            RemoteCertificateValidationCallback = (_, _, _, errors) =>
            {
                observedErrors = errors;
                return errors == SslPolicyErrors.None;
            },
        };
        if (wrongHostname)
        {
            var policy = new X509ChainPolicy { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck };
            policy.CustomTrustStore.Add(root);
            options.CertificateChainPolicy = policy;
        }
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, timeout.Token);
        var accepted = await listener.AcceptTcpClientAsync(timeout.Token);
        Task relay = RemoteRelay.ForwardHttpAsync(accepted, api, timeout.Token, options);
        Task<int> applicationBytes = Task.Run(async () =>
        {
            using var upstream = await destination.AcceptTcpClientAsync(timeout.Token);
            using var tls = new SslStream(upstream.GetStream());
            try
            {
                await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, timeout.Token);
                return await tls.ReadAsync(new byte[1], timeout.Token);
            }
            catch (Exception ex) when (ex is AuthenticationException or IOException) { return 0; }
        }, timeout.Token);
        try
        {
            await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(
                "POST /api/login HTTP/1.1\r\nHost: localhost\r\nAuthorization: Bearer private-token\r\nContent-Length: 0\r\n\r\n"),
                timeout.Token);
            await relay.WaitAsync(timeout.Token);
            Assert.Equal(wrongHostname ? SslPolicyErrors.RemoteCertificateNameMismatch : SslPolicyErrors.RemoteCertificateChainErrors,
                observedErrors);
            Assert.Equal(0, await applicationBytes.WaitAsync(timeout.Token));
        }
        finally
        {
            timeout.Cancel();
            await Task.WhenAll(relay, applicationBytes);
        }
    }

    private static async Task<string> ReadHeadersAsync(Stream stream, CancellationToken stop)
    {
        using var data = new MemoryStream();
        byte[] next = new byte[1];
        while (data.Length < 4096)
        {
            await stream.ReadExactlyAsync(next, stop);
            data.WriteByte(next[0]);
            if (data.Length >= 4 && data.GetBuffer().AsSpan((int)data.Length - 4, 4).SequenceEqual("\r\n\r\n"u8))
                return Encoding.Latin1.GetString(data.ToArray());
        }
        throw new InvalidDataException("Test request headers exceeded the limit.");
    }

    private static X509Certificate2 RootCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Jondo HTTP relay tests", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static X509Certificate2 ServerCertificate(X509Certificate2 root)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using var issued = request.Create(root, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(1),
            RandomNumberGenerator.GetBytes(16));
        using var withKey = issued.CopyWithPrivateKey(key);
        return X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.DefaultKeySet);
    }
}
