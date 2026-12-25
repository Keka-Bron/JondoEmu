using System.Security.Cryptography;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server;

/// <summary>The key the client locks its credentials with. A new pair is made each time the server starts.</summary>
public sealed class LoginKey : IDisposable
{
    private readonly RSA _rsa = RSA.Create(1024);

    public LoginKey() => Public = _rsa.ExportSubjectPublicKeyInfo();

    public byte[] Public { get; }

    /// <summary>Opens the body of a login message: a length and one locked block.</summary>
    public WireReader Open(WireReader body)
    {
        byte[] locked = body.Block();
        lock (_rsa)
            return new WireReader(_rsa.Decrypt(locked, RSAEncryptionPadding.Pkcs1));
    }

    public void Dispose() => _rsa.Dispose();
}
