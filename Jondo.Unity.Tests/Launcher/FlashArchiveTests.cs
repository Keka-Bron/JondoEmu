using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>The 2.07 client from an archive the player downloaded: only the build's files, each checked, or nothing.</summary>
public class FlashArchiveTests
{
    [Fact]
    public void The_launcher_knows_every_file_of_the_build()
    {
        var known = FlashClient.Known;
        Assert.Equal(7586, known.Count);
        Assert.Equal(2587030, known[GameVersion.FlashContent].Size);
        Assert.Contains("data/i18n/i18n_es.d2i", known.Keys);
        Assert.Contains("data/i18n/i18n_pt.d2i", known.Keys);
        Assert.True(FlashClient.ClientSize > 1_000_000_000);
    }

    [Fact]
    public void The_client_is_found_at_any_depth_of_the_archive()
    {
        Assert.Equal("Release_2.7.6/", FlashClient.Root(["Release_2.7.6/data/a.d2o", "Release_2.7.6/DofusInvoker.swf", "x/y/DofusInvoker.swf"]));
        Assert.Equal("", FlashClient.Root(["DofusInvoker.swf"]));
        Assert.Null(FlashClient.Root(["readme.txt"]));
    }

    [Fact]
    public void Only_the_builds_files_come_out_and_a_changed_one_leaves_nothing_behind()
    {
        string root = Directory.CreateTempSubdirectory("jondo-flash-archive-").FullName;
        try
        {
            var files = new Dictionary<string, string> { [GameVersion.FlashContent] = "game", ["data/i18n/i18n_es.d2i"] = "textos" };
            var build = files.ToDictionary(f => f.Key, f => Known(f.Key, f.Value), StringComparer.OrdinalIgnoreCase);

            string good = Zip(root, "good.zip", files.Select(f => ("Release_2.7.6/" + f.Key, f.Value))
                .Append(("Release_2.7.6/extra.exe", "not the client's")).Append(("../outside.txt", "no")));
            string client = Path.Combine(root, "Cliente 2.07");
            string swf = FlashClient.Unpack(good, client, null, CancellationToken.None, build);
            Assert.Equal(Path.Combine(client, GameVersion.FlashContent), swf);
            Assert.Equal("textos", File.ReadAllText(Path.Combine(client, "data", "i18n", "i18n_es.d2i")));
            Assert.False(File.Exists(Path.Combine(client, "extra.exe")));
            Assert.False(File.Exists(Path.Combine(root, "outside.txt")));
            Assert.False(Directory.Exists(client + ".jondo-part"));

            string changed = Zip(root, "changed.zip", [("Release_2.7.6/" + GameVersion.FlashContent, "GAME"), ("Release_2.7.6/data/i18n/i18n_es.d2i", "textos")]);
            string other = Path.Combine(root, "Otro");
            Assert.Throws<SetupException>(() => FlashClient.Unpack(changed, other, null, CancellationToken.None, build));
            Assert.False(Directory.Exists(other) || Directory.Exists(other + ".jondo-part"));

            string partial = Zip(root, "partial.zip", [("Release_2.7.6/" + GameVersion.FlashContent, "game")]);
            Assert.Throws<SetupException>(() => FlashClient.Unpack(partial, other, null, CancellationToken.None, build));
            Assert.False(Directory.Exists(other) || Directory.Exists(other + ".jondo-part"));

            // Never over a client already there.
            Assert.Throws<SetupException>(() => FlashClient.Unpack(good, client, null, CancellationToken.None, build));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static FlashClient.KnownFile Known(string path, string content)
        => new(path, Encoding.UTF8.GetByteCount(content), Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content))));

    private static string Zip(string folder, string name, IEnumerable<(string Key, string Content)> entries)
    {
        string path = Path.Combine(folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (key, content) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(key).Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
        return path;
    }
}
