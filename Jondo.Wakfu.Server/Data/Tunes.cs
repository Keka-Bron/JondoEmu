using System.IO.Compression;

namespace Jondo.Wakfu.Server.Data;

/// <summary>The music of each part of the worlds (<c>contents/sounds/sounds.jar!/playlists.dat</c>), which is what the orchestrion of a haven bag plays.</summary>
public sealed class Tunes
{
    /// <summary>By day, by night, in a fight and against a boss.</summary>
    private const int Moments = 4;

    private readonly HashSet<(short List, long Tune)> _all = [];

    /// <summary>Whether the client knows a tune of a list: it fails with those it does not.</summary>
    public bool Has(short list, long tune) => _all.Contains((list, tune));

    public IReadOnlyCollection<(short List, long Tune)> All => _all;

    public static Tunes Read(string clientFolder)
    {
        var tunes = new Tunes();
        string file = Path.Combine(clientFolder, "contents", "sounds", "sounds.jar");
        if (!File.Exists(file))
            return tunes;
        using ZipArchive archive = ZipFile.OpenRead(file);
        if (archive.GetEntry("playlists.dat") is not { } entry)
            return tunes;
        using var bytes = new BinaryReader(entry.Open());
        for (int lists = bytes.ReadInt16(); lists > 0; lists--)
        {
            short list = bytes.ReadInt16();
            bytes.ReadInt64();                           // the world, and the part of it
            bytes.ReadInt32();
            for (int moment = 0; moment < Moments; moment++)
                for (int each = bytes.ReadInt16(); each > 0; each--)
                {
                    tunes._all.Add((list, bytes.ReadInt64()));
                    bytes.ReadBytes(8 + 1 + 2 + 1 + 4);  // the one that comes after it, how loud, its silence, its order and how many times
                }
            bytes.ReadBoolean();
        }

        return tunes;
    }
}
