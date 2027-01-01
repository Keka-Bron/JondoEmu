using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>The 2.07 Flash client in the launcher: how it is named, found and made ready, never touching the player's copy.</summary>
public class FlashVersionTests
{
    private static readonly GameVersion Flash = GameVersion.Flash;

    [Fact]
    public void Its_Spanish_misprint_is_corrected_in_a_copy_and_its_sound_program_gets_a_folder()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        string folder = Path.Combine(root, "Dofus 2.07"), client = Path.Combine(root, "Cliente 2.07");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Adobe AIR"));
            File.WriteAllText(Path.Combine(folder, "Dofus.exe"), "air");
            Directory.CreateDirectory(Path.Combine(folder, "META-INF", "AIR"));
            File.WriteAllText(Path.Combine(folder, "META-INF", "AIR", "application.xml"), "<application/>");
            Directory.CreateDirectory(Path.Combine(client, "data", "i18n"));
            Directory.CreateDirectory(Path.Combine(client, "reg", "content"));
            File.WriteAllText(Path.Combine(client, "reg", "Reg.swf"), "reg");
            File.WriteAllText(Path.Combine(client, "reg", "config.xml"), "sound");
            byte[] texts = "xx\0\bTurorial\0\u0004Util"u8.ToArray();
            string spanish = Path.Combine(client, "data", "i18n", "i18n_es.d2i");
            File.WriteAllBytes(spanish, texts);
            File.WriteAllText(Path.Combine(client, "data", "i18n", "data.meta"), "<meta/>");
            File.WriteAllText(Path.Combine(client, GameVersion.FlashContent), "swf");
            File.WriteAllText(Path.Combine(client, "config.xml"), "<config>\n</config>");

            FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "es", "127.0.0.1", folder);
            Assert.Equal("xx\0\bTutorial\0\u0004Util"u8.ToArray(), File.ReadAllBytes(Path.Combine(folder, ".texts", "i18n_es.d2i")));
            Assert.Equal(texts, File.ReadAllBytes(spanish));
            Assert.Contains("[config.root.path].texts/data.meta", File.ReadAllText(Path.Combine(folder, "config.xml")));
            FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "fr", "127.0.0.1", folder);
            Assert.DoesNotContain(".texts", File.ReadAllText(Path.Combine(folder, "config.xml")));

            string reg = FlashSound.Prepare(folder)!;
            Assert.Equal(reg, FlashSound.Prepare(folder));
            Assert.Equal("air", File.ReadAllText(reg));
            Assert.Equal("reg", File.ReadAllText(Path.Combine(folder, ".sound", "Reg.swf")));
            Assert.True(Directory.Exists(Path.Combine(folder, ".sound", "Adobe AIR")));
            Assert.Contains("<id>Reg</id>", File.ReadAllText(Path.Combine(folder, ".sound", "META-INF", "AIR", "application.xml")));
        }
        finally
        {
            foreach (string from in new[] { Path.Combine(folder, ".sound"), folder })
                foreach (string entry in Directory.Exists(from) ? Directory.GetDirectories(from) : [])
                    if (new DirectoryInfo(entry).LinkTarget != null) Directory.Delete(entry);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task The_sound_hub_hands_whole_messages_on_and_ends_after_the_last_client()
    {
        var clients = new TcpListener(IPAddress.Loopback, 0);
        var engine = new TcpListener(IPAddress.Loopback, 0);
        clients.Start();
        engine.Start();
        try
        {
            var serving = new FlashSoundHub(clients, engine).ServeAsync(TimeSpan.FromSeconds(20), TimeSpan.FromMilliseconds(200), CancellationToken.None);
            using var one = new TcpClient();
            await one.ConnectAsync((IPEndPoint)clients.LocalEndpoint);
            // Said before the sound program is there, and cut in two.
            await one.GetStream().WriteAsync("1=>PLAY(a)|1=>ST"u8.ToArray());
            await Task.Delay(100);
            using var reg = new TcpClient();
            await reg.ConnectAsync((IPEndPoint)engine.LocalEndpoint);
            Assert.Equal("1=>PLAY(a)|", await Read(reg, 11));
            using var two = new TcpClient();
            await two.ConnectAsync((IPEndPoint)clients.LocalEndpoint);
            await two.GetStream().WriteAsync("2=>PLAY(b)|"u8.ToArray());
            Assert.Equal("2=>PLAY(b)|", await Read(reg, 11));
            await one.GetStream().WriteAsync("OP()|"u8.ToArray());
            Assert.Equal("1=>STOP()|", await Read(reg, 10));
            await reg.GetStream().WriteAsync("1=>END()|"u8.ToArray());
            Assert.Equal("1=>END()|", await Read(one, 9));
            Assert.Equal("1=>END()|", await Read(two, 9));
            one.Close();
            two.Close();
            await serving.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            clients.Stop();
            engine.Stop();
        }

        static async Task<string> Read(TcpClient from, int length)
        {
            var bytes = new byte[length];
            await from.GetStream().ReadExactlyAsync(bytes).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
            return Encoding.UTF8.GetString(bytes);
        }
    }

    /// <summary>A hub with its two doors, and what it is asked to start.</summary>
    private sealed class Hub : IDisposable
    {
        private readonly TcpListener _clients = new(IPAddress.Loopback, 0), _engine = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private int _starts;

        public Hub()
        {
            _clients.Start();
            _engine.Start();
            _ = new FlashSoundHub(_clients, _engine, () => Interlocked.Increment(ref _starts)) { Breath = TimeSpan.FromMilliseconds(100) }
                .ServeAsync(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1), _stop.Token);
        }

        public int Starts => Volatile.Read(ref _starts);
        public Task<TcpClient> Client() => Come(_clients);
        public Task<TcpClient> Reg() => Come(_engine);

        private static async Task<TcpClient> Come(TcpListener door)
        {
            var one = new TcpClient();
            await one.ConnectAsync((IPEndPoint)door.LocalEndpoint);
            return one;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _clients.Stop();
            _engine.Stop();
        }
    }

    private static ValueTask Say(TcpClient from, string text) => from.GetStream().WriteAsync(Encoding.UTF8.GetBytes(text));

    private static async Task Hears(TcpClient who, string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text)];
        await who.GetStream().ReadExactlyAsync(bytes).AsTask().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(text, Encoding.UTF8.GetString(bytes));
    }

    /// <summary>Reg asks without the sign that ends a message, and ends by itself two minutes later when nobody answers.</summary>
    [Fact]
    public async Task The_sound_program_is_told_at_once_that_somebody_is_still_there()
    {
        using var hub = new Hub();
        using var client = await hub.Client();
        using var reg = await hub.Reg();
        await Say(reg, "ping()");
        await Hears(reg, "0=>pong()|");
        // Stuck to another message, and cut in two.
        await Say(reg, "ping()main_client_is():7|pi");
        await Hears(reg, "0=>pong()|");
        await Hears(client, "main_client_is():7|");
        await Say(reg, "ng()");
        await Hears(reg, "0=>pong()|");
    }

    [Fact]
    public async Task A_sound_program_that_goes_is_started_again_and_told_what_it_was_playing()
    {
        using var hub = new Hub();
        using var client = await hub.Client();
        const string hello = "5=>sayHello(5,c)|", volume = "5=>setBusVolume(0,0.4)|", music = "5=>addSound(9,20103,true)|5=>playSound(9,20103,true,-1)|";
        using (var first = await hub.Reg())
        {
            const string passing = "5=>addSound(3,20001,true)|5=>playSound(3,20001,true,-1)|5=>setBusVolume(0,0.9)|5=>addSound(4,15001,true)|5=>playSound(4,15001,false,0)|";
            await Say(client, hello + passing + volume + music);
            await Hears(first, hello + passing + volume + music);
            Assert.Equal(1, hub.Starts);
        }
        for (int i = 0; i < 100 && hub.Starts < 2; i++) await Task.Delay(50);
        Assert.Equal(2, hub.Starts);
        using var second = await hub.Reg();
        // The last volume and the last music, and no sound that had passed.
        await Hears(second, hello + volume + music);
        await Say(client, "5=>stopIntro(5,true)|");
        await Hears(second, "5=>stopIntro(5,true)|");
    }

    /// <summary>The client only ever connects once: a hub that ended would leave it silent for good.</summary>
    [Fact]
    public async Task Nothing_that_a_client_sends_ends_the_hub()
    {
        using var hub = new Hub();
        using var client = await hub.Client();
        string[] odd = ["|||", "=>|", "1=>|", "1=>addSound(|", "1=>addSound(,)|", "1=>addSound(1,2)|", "1=>playSound()|", ")(=>|", "1=>stopSound(|", "=>sayGoodbye|"];
        using (var reg = await hub.Reg())
        {
            foreach (string text in odd)
            {
                await Say(client, text);
                await Hears(reg, text);
            }
            await client.GetStream().WriteAsync(new byte[3 << 20]);   // No end to it.
            await Say(client, "|1=>Quit()|");
            await Task.Delay(200);
        }
        // Reg does as it is told and goes; the hub brings it back and the client is still heard.
        for (int i = 0; i < 100 && hub.Starts < 2; i++) await Task.Delay(50);
        using var again = await hub.Reg();
        await Say(client, "1=>clearCache()|");
        await Hears(again, "1=>clearCache()|");
    }

    [Fact]
    public async Task A_client_closed_by_force_does_not_keep_the_sound_of_the_others()
    {
        using var hub = new Hub();
        using var reg = await hub.Reg();
        using var stays = await hub.Client();
        using (var falls = await hub.Client())
        {
            await Say(falls, "8=>sayHello(8,c)|");
            await Hears(reg, "8=>sayHello(8,c)|");
        }
        await Hears(reg, "0=>sayGoodbye();8=>playSound(10,100)|");
        using (var leaves = await hub.Client())
        {
            await Say(leaves, "9=>sayHello(9,c)|0=>sayGoodbye();9=>playSound(10,100)|");
            await Hears(reg, "9=>sayHello(9,c)|0=>sayGoodbye();9=>playSound(10,100)|");
        }
        await Say(stays, "6=>clearCache()|");
        await Hears(reg, "6=>clearCache()|");
    }

    [Fact]
    public void It_is_offered_as_2_07_with_its_date_and_plays_on_the_usual_servers_folder()
    {
        Assert.Contains(Flash, GameVersion.Offered);
        Assert.Equal("2.07 (August 2012)", Flash.Title);
        Assert.Equal("3.8.2.5", GameVersion.Experimental.Title);
        Assert.Same(Flash, GameVersion.ByKey("flash"));
        Assert.Same(GameVersion.Stable, GameVersion.ByProtocol(GameVersion.Stable.Protocol));
        Assert.NotEqual(GameVersion.Stable.ClientPreference, Flash.ClientPreference);
        string root = Path.Combine(Path.GetTempPath(), "jondo-versions");
        Assert.Equal(root, VersionSetup.LayoutOf(Flash, root).Root);
        Assert.True(VersionSetup.ServerThere(Flash) && VersionSetup.ServerReady(Flash));
        Assert.True(new VersionState(Flash, "x", "2.07", true, true).Ready);
        Assert.True(new VersionState(Flash, "x", "", true, true).WrongClient);
    }

    [Fact]
    public void Its_client_is_the_folder_with_DofusInvoker_and_the_build_of_August_2012()
    {
        string root = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        try
        {
            string client = Path.Combine(root, "Cliente 2.7.6");
            Directory.CreateDirectory(client);
            Assert.Null(ClientInstallation.Find(null, [root], "", Flash));
            string swf = Path.Combine(client, GameVersion.FlashContent);
            File.WriteAllText(swf, "swf");
            Assert.Equal(swf, ClientInstallation.Find(null, [root], "", Flash)!.Executable);
            Assert.Null(ClientVersion.Read(client));
            File.WriteAllText(Path.Combine(client, "uplauncherComponents.xml"), "<component version=\"2.7.6.62571.1\"/>");
            Assert.Equal("2.07", ClientVersion.Read(client));
            File.WriteAllText(Path.Combine(client, "uplauncherComponents.xml"), "<component version=\"2.10.0.1\"/>");
            Assert.Null(ClientVersion.Read(client));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Its_settings_get_the_server_and_language_and_keep_the_rest()
    {
        const string xml = "<config>\n\t<entry key=\"connection.host\">dofus.example</entry>\n\t<entry key=\"connection.port\">5555</entry>\n" +
                           "\t<entry key=\"lang.current\">fr</entry>\n\t<entry key=\"lang.usingIME\">ja</entry>\n</config>";
        string done = FlashClient.Configured(xml, "127.0.0.1", 444, "es");
        Assert.Contains("<entry key=\"connection.host\">127.0.0.1</entry>", done);
        Assert.Contains("<entry key=\"connection.port\">444</entry>", done);
        Assert.Contains("<entry key=\"lang.current\">es</entry>", done);
        Assert.Contains("<entry key=\"lang.usingIME\">ja</entry>", done);
        Assert.Contains("<entry key=\"lang.current\">pt</entry>", FlashClient.Configured("<config>\n</config>", "h", 444, "pt"));
    }

    [Fact]
    public void Its_folder_links_the_players_copy_and_writes_nothing_there()
    {
        if (!OperatingSystem.IsWindows()) return;
        string root = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        string folder = Path.Combine(root, "Dofus 2.07"), client = Path.Combine(root, "Cliente 2.07");
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "Adobe AIR"));
            Directory.CreateDirectory(Path.Combine(folder, "META-INF", "AIR"));
            File.WriteAllText(Path.Combine(folder, "Dofus.exe"), "air");
            File.WriteAllText(Path.Combine(folder, "META-INF", "AIR", "application.xml"), "ours");
            Directory.CreateDirectory(Path.Combine(client, "data", "i18n"));
            Directory.CreateDirectory(Path.Combine(client, "META-INF", "AIR"));
            File.WriteAllText(Path.Combine(client, "META-INF", "AIR", "application.xml"), "theirs");
            File.WriteAllText(Path.Combine(client, "data", "i18n", "i18n_es.d2i"), "texts");
            File.WriteAllText(Path.Combine(client, GameVersion.FlashContent), "swf");
            File.WriteAllText(Path.Combine(client, "DofusMod.exe"), "stub");
            const string settings = "<config>\n\t<entry key=\"lang.current\">fr</entry>\n</config>";
            File.WriteAllText(Path.Combine(client, "config.xml"), settings);

            string executable = FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "es", "127.0.0.1", folder);

            Assert.Equal(Path.Combine(folder, "Dofus.exe"), executable);
            Assert.Equal("texts", File.ReadAllText(Path.Combine(folder, "data", "i18n", "i18n_es.d2i")));
            Assert.NotNull(new DirectoryInfo(Path.Combine(folder, "data")).LinkTarget);
            Assert.Equal("swf", File.ReadAllText(Path.Combine(folder, GameVersion.FlashContent)));
            Assert.Equal("ours", File.ReadAllText(Path.Combine(folder, "META-INF", "AIR", "application.xml")));
            Assert.False(File.Exists(Path.Combine(folder, "DofusMod.exe")));
            Assert.Contains("<entry key=\"lang.current\">es</entry>", File.ReadAllText(Path.Combine(folder, "config.xml")));
            Assert.Equal(settings, File.ReadAllText(Path.Combine(client, "config.xml")));

            // Made again, and with a folder the client no longer has, it stays right and leaves the copy alone.
            Directory.Delete(Path.Combine(client, "data", "i18n"), recursive: true);
            Directory.Move(Path.Combine(client, "data"), Path.Combine(client, "content"));
            FlashClient.Prepare(Path.Combine(client, GameVersion.FlashContent), "en", "127.0.0.1", folder);
            Assert.False(Directory.Exists(Path.Combine(folder, "data")));
            Assert.NotNull(new DirectoryInfo(Path.Combine(folder, "content")).LinkTarget);
            Assert.True(Directory.Exists(Path.Combine(client, "content")));
        }
        finally
        {
            foreach (string entry in Directory.Exists(folder) ? Directory.GetDirectories(folder) : [])
                if (new DirectoryInfo(entry).LinkTarget != null) Directory.Delete(entry);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Its_languages_are_the_packs_it_has_and_Russian_starts_it_in_Russian()
    {
        string client = Directory.CreateTempSubdirectory("jondo-flash-").FullName;
        try
        {
            string game = Path.Combine(client, GameVersion.FlashContent), packs = Path.Combine(client, "data", "i18n");
            Directory.CreateDirectory(packs);
            foreach (string code in new[] { "es", "en", "ru" }) File.WriteAllText(Path.Combine(packs, $"i18n_{code}.d2i"), "");
            Assert.Contains("ru", Jondo.Unity.Launcher.UI.GameLanguages.Available(game));
            Assert.Equal("ru", Jondo.Unity.Launcher.UI.GameLanguages.ForLaunch(Jondo.Unity.Launcher.UI.Language.En, "ru", game));
        }
        finally { Directory.Delete(client, recursive: true); }
    }

    /// <summary>
    /// The texts Ankama left in English are read without the mark they carry, and all the others as they came. It needs
    /// the client's files (JONDO_FLASH_CLIENT) and checks nothing without them.
    /// </summary>
    [Theory]
    [InlineData("ru")]
    [InlineData("pt")]
    [InlineData("fr")]
    public void Its_untranslated_texts_lose_the_translators_mark(string code)
    {
        string pack = Path.Combine(Environment.GetEnvironmentVariable("JONDO_FLASH_CLIENT") ?? "", "data", "i18n", $"i18n_{code}.d2i");
        if (!File.Exists(pack)) return;
        byte[] texts = File.ReadAllBytes(pack);
        var before = Jondo.Dofus2.Data.D2iFile.Parse((byte[])texts.Clone());
        bool marked = FlashClient.WithoutMarks(texts);
        Assert.Equal(code != "fr", marked);
        Assert.False(FlashClient.WithoutMarks(texts));
        var after = Jondo.Dofus2.Data.D2iFile.Parse(texts);
        static string? Clean(string? text) => text is null || !text.StartsWith("[!]") ? text : text.StartsWith("[!] ") ? text[4..] : text[3..];
        Assert.Equal(before.TextIds.Count, after.TextIds.Count);
        Assert.Equal(before.Keys.Count, after.Keys.Count);
        foreach (int id in before.TextIds) if (Clean(before.GetText(id)) != after.GetText(id)) Assert.Fail($"text {id}");
        foreach (string key in before.Keys) if (Clean(before.GetNamedText(key)) != after.GetNamedText(key)) Assert.Fail($"text {key}");
    }

    [Fact]
    public void A_file_that_is_no_text_pack_is_left_alone()
    {
        foreach (byte[] file in new[] { [], "texts"u8.ToArray(), "xx\0\bTurorial\0\u0004Util"u8.ToArray(), new byte[64] })
        {
            byte[] same = (byte[])file.Clone();
            Assert.False(FlashClient.WithoutMarks(same));
            Assert.Equal(file, same);
        }
    }

    /// <summary>
    /// The seal is the one Ankama's program came with, and the program corrected from it has its own. It needs the
    /// client's files (JONDO_FLASH_CLIENT) and checks nothing without them.
    /// </summary>
    [Fact]
    public void The_seal_is_the_clients_own()
    {
        string client = Path.Combine(Environment.GetEnvironmentVariable("JONDO_FLASH_CLIENT") ?? "", GameVersion.FlashContent);
        if (!File.Exists(client)) return;
        byte[] program = File.ReadAllBytes(client);
        Assert.Equal(program[^33..], FlashClient.Seal(program[..^33]));

        string to = Path.GetTempFileName();
        try
        {
            Assert.True(FlashClient.CorrectedProgram(client, to));
            byte[] made = File.ReadAllBytes(to);
            Assert.NotEqual(program, made);
            Assert.Equal(made[^33..], FlashClient.Seal(made[..^33]));
        }
        finally { File.Delete(to); }
    }

    /// <summary>The level-up window's portrait: the program's one call is changed in place and the rest stays; another program goes as it came.</summary>
    [Fact]
    public void The_clients_program_draws_a_posed_character()
    {
        string folder = Directory.CreateTempSubdirectory("jondo-program").FullName;
        try
        {
            string from = Path.Combine(folder, "from.swf"), to = Path.Combine(folder, "to.swf");
            byte[] program = [1, 2, 3, .. FlashClient.DirectionByStep, 4, 5];
            File.WriteAllBytes(from, Swf(program));
            Assert.True(FlashClient.CorrectedProgram(from, to));
            byte[] made = File.ReadAllBytes(to);
            Assert.Equal(File.ReadAllBytes(from)[..8], made[..8]);
            using var body = new MemoryStream();
            using (var inflate = new ZLibStream(new MemoryStream(made, 8, made.Length - 8), CompressionMode.Decompress)) inflate.CopyTo(body);
            int left = FlashClient.DirectionByStep.Length - FlashClient.DirectionAtOnce.Length;
            Assert.Equal([1, 2, 3, .. FlashClient.DirectionAtOnce, .. Enumerable.Repeat((byte)2, left), 4, 5], body.ToArray());

            // It ends sealed over what it now is, read as the client reads it: with another sum it turns the mouse off.
            int length = made[^1];
            Assert.Equal(32, length);
            byte[] key = "A bas les kanigrou "u8.ToArray();
            string sum = string.Concat(made[^(length + 1)..^1].Select((letter, i) => (char)(letter ^ key[i % key.Length])));
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.MD5.HashData(made[..^(length + 1)])).ToLowerInvariant(), sum);

            File.Delete(to);
            File.WriteAllBytes(from, Swf([1, 2, 3]));
            Assert.False(FlashClient.CorrectedProgram(from, to));
            Assert.False(File.Exists(to));
        }
        finally { Directory.Delete(folder, recursive: true); }

        static byte[] Swf(byte[] program)
        {
            using var packed = new MemoryStream();
            packed.Write("CWS\u000f\0\0\0\0"u8);
            using (var deflate = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) deflate.Write(program);
            return packed.ToArray();
        }
    }
}
