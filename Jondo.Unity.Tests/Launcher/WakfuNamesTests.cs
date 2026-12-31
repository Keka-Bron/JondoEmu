using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>The Wakfu client checks the names by itself: its rules have to know the Cyrillic letters.</summary>
public sealed class WakfuNamesTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wakfu names " + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static string? Client() => new[] { Environment.GetEnvironmentVariable("JONDO_WAKFU_CLIENT"), Path.Combine(Paths.Root, "..", "Cliente Wakfu 1.94.3") }
        .FirstOrDefault(each => each != null && File.Exists(Path.Combine(each, "lib", "wakfu-client.jar")));

    [Fact]
    public void The_class_that_checks_names_goes_before_the_client_with_more_letters()
    {
        if (Client() is not { } client)
        {
            output.WriteLine("No Wakfu client found; nothing checked.");
            return;
        }

        string jar = WakfuNames.For(client, _folder)!;
        Assert.NotNull(jar);
        Assert.Equal(jar, WakfuNames.For(client, _folder));         // made once
        Assert.Single(Directory.GetFiles(_folder));
        output.WriteLine(jar);

        string[] classes = WakfuClient.Classes(client, jar);
        Assert.Equal("-cp", classes[0]);
        Assert.StartsWith(jar + Path.PathSeparator + "lib", classes[1]);
        Assert.Contains("wakfu-client.jar", classes[1]);

        using var made = ZipFile.OpenRead(jar);
        byte[] after = Bytes(made.Entries.Single());
        using var theirs = ZipFile.OpenRead(Path.Combine(client, "lib", "wakfu-client.jar"));
        byte[] before = Bytes(theirs.GetEntry(made.Entries.Single().FullName)!);
        Assert.False(WakfuNames.IsIt(after));                       // no letter is refused for being past ÿ
        // 15 vowels and signs and 23 consonants, seven bytes each in both lists, and the length of the method says so.
        Assert.Equal(38 * 7, after.Length - before.Length);
        int method = after.AsSpan().IndexOf((ReadOnlySpan<byte>)[0x11, 5, 0, 0xbc, 10]);
        Assert.Equal(38 * 7, BinaryPrimitives.ReadInt32BigEndian(after.AsSpan(method - 4)) - BinaryPrimitives.ReadInt32BigEndian(before.AsSpan(method - 4)));
        Assert.Equal(38 * 7, BinaryPrimitives.ReadInt32BigEndian(after.AsSpan(method - 12)) - BinaryPrimitives.ReadInt32BigEndian(before.AsSpan(method - 12)));
    }

    [Fact]
    public void A_client_without_it_starts_as_it_comes()
    {
        Assert.Null(WakfuNames.For(_folder, _folder));
        Assert.Equal(["@classpath"], WakfuClient.Classes(_folder, null));
    }

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var from = entry.Open();
        using var into = new MemoryStream();
        from.CopyTo(into);
        return into.ToArray();
    }
}
