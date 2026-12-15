using System;
using System.IO;
using System.Security.Cryptography;
using Jondo.Unity.Studio.Ui;

namespace Jondo.Unity.Studio.Data
{
    /// <summary>Detects external edits before a content editor replaces a file.</summary>
    public sealed class ContentFileSnapshot
    {
        private readonly string _path;
        private byte[]? _hash;

        public ContentFileSnapshot(string path)
        {
            _path = path;
            Refresh();
        }

        public void EnsureUnchanged()
        {
            byte[]? current = ReadHash();
            if ((_hash == null) != (current == null) ||
                (_hash != null && current != null && !CryptographicOperations.FixedTimeEquals(_hash, current)))
            {
                throw new IOException(Words.T("common.contentChanged", _path));
            }
        }

        public void Refresh() => _hash = ReadHash();

        private byte[]? ReadHash()
        {
            try
            {
                using var stream = File.OpenRead(_path);
                return SHA256.HashData(stream);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }
    }
}
