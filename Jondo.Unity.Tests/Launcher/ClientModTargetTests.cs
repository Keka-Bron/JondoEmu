using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>A mod built for one client never goes into another: the game's names change with every version.</summary>
public sealed class ClientModTargetTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jondo-mod-target-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Put(string path, byte[] contents)
    {
        path = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, contents);
        return path;
    }

    [Fact]
    public void A_mod_says_its_client_and_one_that_does_not_is_the_usual_ones_when_it_uses_the_game()
    {
        string newer = Put("newer.dll", ClientModDll.For("3.8.2.5")), usual = Put("usual.dll", ClientModDll.For("3.6.10.11")),
            unsaid = Put("unsaid.dll", ClientModDll.For(null)), any = Put("any.dll", ClientModDll.For(null, usesTheGame: false)),
            noAssembly = Put("bytes.dll", [1, 2, 3]);
        Assert.Equal("3.8.2.5", ClientModTarget.Of(newer));
        Assert.Equal("3.6.10.11", ClientModTarget.Of(usual));
        Assert.Equal("3.6.10.11", ClientModTarget.Of(unsaid));
        Assert.Null(ClientModTarget.Of(any));
        Assert.Null(ClientModTarget.Of(noAssembly));

        Assert.Equal([true, false, false, true], new[] { newer, usual, unsaid, any }.Select(dll => ClientModTarget.Fits(dll, GameVersion.Experimental)));
        Assert.Equal([false, true, true, true], new[] { newer, usual, unsaid, any }.Select(dll => ClientModTarget.Fits(dll, GameVersion.Stable)));
    }

    [Fact]
    public void A_launch_leaves_out_what_was_built_for_another_client_and_sets_aside_the_copies_made_by_hand()
    {
        byte[] heroes = ClientModDll.For("3.8.2.5"), hunters = ClientModDll.For(null), older = ClientModDll.For("3.6.10.11");
        Put("bundle/JondoFix/JondoFix.dll", [1]);
        Put("bundle/JondoModLoader/JondoModLoader.dll", [2]);
        string client = Path.Combine(_root, "client"), mods = Path.Combine(client, "Mods");
        Directory.CreateDirectory(Path.Combine(client, "MelonLoader", "net6"));
        File.Copy(typeof(HttpStatusCode).Assembly.Location, Path.Combine(client, "MelonLoader", "net6", "MelonLoader.dll"));
        foreach (string name in new[] { "Heroes.dll", "NpcPortraits.dll", "Theirs.dll" }) Put("client/Mods/" + name, older);

        using var http = new HttpClient(new Feed(("Heroes.dll", heroes), ("Headhunters.dll", hunters)));
        var plan = ClientModDeployment.Prepare(http, new Uri("http://mods.test:8888"), Path.Combine(_root, "bundle"),
            Path.Combine(_root, "cache"), "", hasMelonLoader: true, (_, _, _) => true, GameVersion.Experimental);
        var launched = JsonSerializer.Deserialize<ClientModManifest>(File.ReadAllBytes(plan.ManifestPath))!;
        Assert.Equal("Heroes.dll", Assert.Single(launched.Mods).Name);

        ClientModDeployment.Activate(client, Path.Combine(_root, "bundle"), plan, new System.Diagnostics.ProcessStartInfo(), game: GameVersion.Experimental);
        // What the player put there and is not ours is theirs to mind.
        Assert.Equal(["JondoFix.dll", "Theirs.dll"], Directory.GetFiles(mods, "*.dll").Select(Path.GetFileName).Order());
    }

    /// <summary>Who had copied the usual version's mods into the other's folder is left with that version's own by the update.</summary>
    [Fact]
    public async Task An_update_replaces_the_mods_copied_by_hand_with_the_versions_own()
    {
        byte[] own = ClientModDll.For("3.8.2.5"), usual = ClientModDll.For(null);
        Put("emulator/mods/heroes/Heroes.dll", usual);
        Put("emulator/mods/heroes/Heroes.Server.dll", [7]);
        Put("emulator/Experimental 3.8.2.5/mods/heroes/Heroes.dll", usual);
        Put("emulator/Experimental 3.8.2.5/mods/heroes/Heroes.Server.dll", [6]);
        Put("emulator/Experimental 3.8.2.5/mods/NpcPortraits.dll", usual);
        Put("zip/JondoEmu-3.8.2.5-win-x64/mods/heroes/Heroes.dll", own);
        Put("zip/JondoEmu-3.8.2.5-win-x64/mods/heroes/Heroes.Server.dll", [7]);
        string zip = Path.Combine(_root, "experimental.zip");
        System.IO.Compression.ZipFile.CreateFromDirectory(Path.Combine(_root, "zip"), zip);
        ManifestFile Entry(string path, byte[] contents)
            => new() { Path = path, Size = contents.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(contents)) };
        var manifest = new ReleaseManifest
        {
            Version = "v2", Full = "experimental.zip", Files = { Entry("mods/heroes/Heroes.dll", own), Entry("mods/heroes/Heroes.Server.dll", [7]) },
        };
        using var listener = new GameVersionTests.OneFileServer(zip);
        var target = VersionSetup.LayoutOf(GameVersion.Experimental, Path.Combine(_root, "emulator"));
        await VersionInstaller.InstallAsync(Path.Combine(_root, "emulator"), target, manifest,
            new Release("v2", "", "", DateTime.Now, [new ReleaseAsset("experimental.zip", listener.Url, new FileInfo(zip).Length)]),
            new ReleaseFeed("owner/name"), new SetupStep("version-files", "", 1, TimeSpan.FromSeconds(1)), CancellationToken.None);

        var bundled = BundledClientMods.Discover(target.Root);
        Assert.True(ClientModTarget.Fits(Path.Combine(target.Root, "mods/heroes/Heroes.dll"), GameVersion.Experimental));
        Assert.Equal([7], File.ReadAllBytes(Path.Combine(target.Root, "mods/heroes/Heroes.Server.dll")));
        // Not the version's: it stays, and neither the server gives it out nor the launcher loads it.
        Assert.False(ClientModTarget.Fits(bundled["NpcPortraits.dll"], GameVersion.Experimental));
    }

    private sealed class Feed(params (string Name, byte[] Dll)[] mods) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string asked = Path.GetFileName(request.RequestUri!.AbsolutePath);
            byte[] answer = mods.FirstOrDefault(mod => mod.Name == asked).Dll ?? JsonSerializer.SerializeToUtf8Bytes(new ClientModManifest(
                mods.Select(mod => new ClientModEntry(mod.Name, mod.Dll.Length, Convert.ToHexStringLower(SHA256.HashData(mod.Dll)))).ToArray()));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(answer) };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(Send(request, cancellationToken));
    }
}
