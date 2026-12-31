using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.World.Client;
using Xunit;

namespace Jondo.Unity.Tests.Launcher
{
    /// <summary>The Dofus 3 client in a language of ours: the table made from its English one, how it is started, and our files.</summary>
    [Collection("Desktop profile environment")]
    public sealed class GameTextTableTests : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "jondo-texts-" + Guid.NewGuid().ToString("N"));

        private string Packs => Path.Combine(_root, "I18n");
        private string Cache => Path.Combine(_root, "cache");

        public GameTextTableTests() => Directory.CreateDirectory(Packs);

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        /// <summary>A table as the client writes it: number and name indexes, then the texts.</summary>
        private static byte[] Table(params (string Key, string Text)[] texts)
        {
            var numbers = texts.Where(t => char.IsAsciiDigit(t.Key[0])).OrderBy(t => int.Parse(t.Key)).ToArray();
            var names = texts.Except(numbers).ToArray();
            var body = new List<byte>();
            int start = 7 + numbers.Length * 8 + 4 + names.Length * 12;
            int Put(string text)
            {
                int at = start + body.Count;
                byte[] bytes = Encoding.UTF8.GetBytes(text);
                Assert.True(bytes.Length < 128);
                body.Add((byte)bytes.Length);
                body.AddRange(bytes);
                return at;
            }

            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(new byte[] { 2, (byte)'e', (byte)'n' });
            writer.Write(numbers.Length);
            foreach (var (key, text) in numbers) { writer.Write(int.Parse(key)); writer.Write(Put(text)); }
            writer.Write(names.Length);
            foreach (var (key, text) in names) { writer.Write(GameTextTable.Hash(key)); writer.Write(Put(text)); }
            writer.Write(body.ToArray());
            return stream.ToArray();
        }

        private static string NamedText(byte[] table, string name)
        {
            int at = 7 + BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(3)) * 8;
            int count = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(at));
            for (int i = 0; i < count; i++)
                if (BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(at + 4 + i * 12)) == GameTextTable.Hash(name))
                {
                    using var reader = new BinaryReader(new MemoryStream(table), Encoding.UTF8);
                    reader.BaseStream.Position = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(at + 12 + i * 12));
                    return reader.ReadString();
                }
            throw new KeyNotFoundException(name);
        }

        private ClientText Read(byte[] table)
        {
            string path = Path.Combine(_root, "read.bin");
            File.WriteAllBytes(path, table);
            return ClientText.Open(path, GameLanguage.English)!;
        }

        [Fact]
        public void Our_texts_take_the_place_of_the_English_they_translate()
        {
            string lengthy = new('д', 200);
            byte[] merged = GameTextTable.Merge(Table(("7", "Tofu"), ("9", "Gobball"), ("12", "Boar"), ("ui.common.yes", "Yes"), ("ui.common.no", "No"), ("ui.x", "Close")),
            [
                new("7", GameTextTable.Mark("Tofu"), "Тофу"),
                new("9", GameTextTable.Mark("Another text"), "не тот текст"),
                new("12", GameTextTable.Mark("Boar"), lengthy),
                new("99", GameTextTable.Mark("Nothing"), "нет"),
                new("ui.common.yes", GameTextTable.Mark("Yes"), "Да"),
                new("#" + GameTextTable.Hash("ui.x").ToString("x16"), GameTextTable.Mark("Close"), "Закрыть"),
            ]);

            var texts = Read(merged);
            Assert.Equal("Тофу", texts.Of(7));
            Assert.Equal("Gobball", texts.Of(9));
            Assert.Equal(lengthy, texts.Of(12));
            Assert.Equal("Да", NamedText(merged, "ui.common.yes"));
            Assert.Equal("No", NamedText(merged, "ui.common.no"));
            Assert.Equal("Закрыть", NamedText(merged, "ui.x"));
        }

        [Fact]
        public void A_file_that_is_no_table_is_refused()
        {
            Assert.Throws<InvalidDataException>(() => GameTextTable.Merge(new byte[5], []));
            Assert.Throws<InvalidDataException>(() => GameTextTable.Merge(Table(("7", "Tofu"))[..12], []));
        }

        [Fact]
        public void A_language_of_ours_starts_the_client_in_English_with_our_table()
        {
            File.WriteAllBytes(Path.Combine(Packs, "en.bin"), Table(("7", "Tofu")));
            var start = new ProcessStartInfo();

            Assert.Equal("en", GameTextTable.Prepare(start, Packs, "ru", Cache));

            Assert.Equal("ru", start.Environment[GameTextTable.LanguageVariable]);
            string table = start.Environment[GameTextTable.TableVariable]!;
            Assert.StartsWith(Cache, table);
            Assert.Equal(["en.bin"], Directory.GetFiles(Packs).Select(Path.GetFileName));

            // The same table serves the next start; another one is made when the client's changes.
            Assert.Equal(table, GameTextTable.Build(Packs, "ru", Cache));
            File.WriteAllBytes(Path.Combine(Packs, "en.bin"), Table(("7", "Tofu"), ("8", "Boar")));
            Assert.NotEqual(table, GameTextTable.Build(Packs, "ru", Cache));
            Assert.Single(Directory.GetFiles(Cache));
        }

        /// <summary>The whole start, as the launcher makes it: the player chose Russian and the client is told English.</summary>
        [Fact]
        public void The_launcher_starts_the_client_with_our_table()
        {
            string client = Path.Combine(_root, "client", "Dofus.exe");
            Directory.CreateDirectory(GameLanguages.PacksFolder(client));
            File.WriteAllBytes(client, []);
            File.WriteAllBytes(Path.Combine(GameLanguages.PacksFolder(client), "en.bin"), Table(("7", "Tofu")));
            string? profile = Environment.GetEnvironmentVariable("JONDO_PROFILE_ROOT");
            try
            {
                Environment.SetEnvironmentVariable("JONDO_PROFILE_ROOT", _root);
                var start = LauncherService.ClientStartInfo(client, 1280, 720, 5, "hash", "ru", "", _root, _root);

                Assert.Equal("en", start.ArgumentList[start.ArgumentList.IndexOf("--langCode") + 1]);
                Assert.Equal("ru", start.Environment[GameTextTable.LanguageVariable]);
                // Away from Windows the client runs in Wine, which is told the path as its own drive shows it.
                string table = Assert.Single(Directory.GetFiles(Path.Combine(UserDirectories.Data, "Jondo", "texts"), "*.bin"));
                Assert.Equal(OperatingSystem.IsWindows() ? table : WineClient.WindowsPath(table), start.Environment[GameTextTable.TableVariable]);
            }
            finally { Environment.SetEnvironmentVariable("JONDO_PROFILE_ROOT", profile); }
        }

        [Fact]
        public void A_language_the_client_has_starts_as_it_is()
        {
            File.WriteAllBytes(Path.Combine(Packs, "en.bin"), Table(("7", "Tofu")));
            File.WriteAllBytes(Path.Combine(Packs, "ru.bin"), Table(("7", "Тофу")));
            var start = new ProcessStartInfo();
            start.Environment[GameTextTable.TableVariable] = "left over";

            Assert.Equal("ru", GameTextTable.Prepare(start, Packs, "ru", Cache));
            Assert.Equal("en", GameTextTable.Prepare(start, Packs, "en", Cache));

            Assert.False(start.Environment.ContainsKey(GameTextTable.TableVariable));
            Assert.False(start.Environment.ContainsKey(GameTextTable.LanguageVariable));
        }

        [Fact]
        public void Without_an_English_table_the_game_starts_in_English()
        {
            var start = new ProcessStartInfo();

            Assert.Equal("en", GameTextTable.Prepare(start, Packs, "ru", Cache));
            Assert.False(start.Environment.ContainsKey(GameTextTable.TableVariable));
        }

        [Fact]
        public void The_box_offers_our_languages_for_a_client_with_mods()
        {
            string client = Path.Combine(_root, "client", "Dofus.exe");
            Directory.CreateDirectory(GameLanguages.PacksFolder(client));
            File.WriteAllBytes(client, []);
            File.WriteAllBytes(Path.Combine(GameLanguages.PacksFolder(client), "en.bin"), []);
            Assert.DoesNotContain("ru", GameLanguages.Available(client));

            Directory.CreateDirectory(Path.Combine(_root, "client", "MelonLoader", "net6"));
            File.WriteAllBytes(Path.Combine(_root, "client", "version.dll"), []);
            File.WriteAllBytes(Path.Combine(_root, "client", "MelonLoader", "net6", "MelonLoader.dll"), []);
            Assert.Contains("ru", GameLanguages.Available(client));
            Assert.Equal("ru", GameLanguages.ForLaunch(Language.En, "ru", client));
        }

        /// <summary>
        /// The shape of our files. That a text keeps the placeholders of its English one was checked when it was
        /// written; the client's text is not here to compare with, so what can be seen without it is.
        /// </summary>
        [Fact]
        public void Every_line_of_ours_is_well_written()
        {
            var wrong = new List<string>();
            foreach (string language in GameTextTable.Languages)
            {
                var seen = new HashSet<(string, uint)>();
                foreach (var line in GameTextTable.Lines(language))
                {
                    string? fault =
                        !Regex.IsMatch(line.Key, @"^(\d+|#[0-9a-f]{16}|ui\.[\w.\-]+)$") ? "key"
                        : string.IsNullOrWhiteSpace(line.Text) ? "empty"
                        : line.Text.StartsWith("[!]") ? "a text of the client that was never translated"
                        : line.Text.Count(c => c == '{') != line.Text.Count(c => c == '}') ? "braces"
                        : !seen.Add((line.Key, line.Mark)) ? "twice" : null;
                    if (fault != null) wrong.Add($"{language} {line.Key}: {fault}");
                }
                Assert.NotEmpty(seen);
            }
            Assert.Empty(wrong.Take(20));
        }

        /// <summary>
        /// The haven bag's menu: the client sorts the names of the themes but not their ids, so the server sorts
        /// them by the name the player sees, which has to be the one of our table.
        /// </summary>
        [Fact]
        public void The_haven_bag_sorts_its_themes_by_our_names()
        {
            using var file = JsonDocument.Parse(File.ReadAllBytes(Paths.HavenBagJson));
            foreach (string language in GameTextTable.Languages)
            {
                var ours = GameTextTable.Lines(language).ToLookup(line => line.Mark, line => line.Text);
                foreach (var theme in file.RootElement.GetProperty("names").EnumerateObject())
                    Assert.Contains(theme.Value.GetProperty(language).GetString(), ours[GameTextTable.Mark(theme.Value.GetProperty("en").GetString()!)]);
            }
        }

        // Where the client's English lacks or breaks what its French has, and ours follows the French.
        private static readonly HashSet<string> BrokenEnglish = ["ui.breeding.mountCount", "ui.number.billionsShortNumber", "ui.time.dayShort", "412383", "894753"];

        /// <summary>With a client on this machine: each text of ours keeps the placeholders of the English one.</summary>
        [Theory]
        [InlineData("stable")]
        [InlineData("experimental")]
        public void Ours_keep_the_placeholders_of_the_client(string version)
        {
            if (ClientInstallation.Find(GameVersion.ByKey(version)) is not { } client) return;
            string english = Path.Combine(GameLanguages.PacksFolder(client.Executable), "en.bin");
            if (!File.Exists(english)) return;
            byte[] table = File.ReadAllBytes(english);
            foreach (string language in GameTextTable.Languages)
            {
                var wrong = new List<string>();
                int put = 0;
                GameTextTable.Merge(table, GameTextTable.Lines(language), (line, text) =>
                {
                    put++;
                    if (!BrokenEnglish.Contains(line.Key) && !Placeholders(text).SequenceEqual(Placeholders(line.Text))) wrong.Add($"{line.Key}: {line.Text}");
                });
                Assert.Empty(wrong.Take(20));
                Assert.True(put > 50_000, $"{put} texts");
            }
        }

        private static IEnumerable<string> Placeholders(string text)
            => Regex.Matches(text, @"\{\{~\d~\d|\{\{\w+[^{}~]*?(?:::|\}\})|\{\d+\}|#\d+|%\d+|\$\w+\{\d+\}|</?(?:b|u|i|a|br|color|sprite|size)\b[^<>]*>")
                .Select(match => Regex.Replace(match.Value, @"\s+", "")).Order(StringComparer.Ordinal);

        [Theory]
        [InlineData("ru", "en", "ru")]
        [InlineData("", "pt-BR", "pt")]
        [InlineData(null, null, "")]
        [InlineData("a wrong value", "de", "de")]
        public void A_mod_knows_the_language_the_launcher_started(string? variable, string? argument, string expected)
            => Assert.Equal(expected, JondoFix.ModLanguage.Launched(variable!, argument == null ? ["Dofus.exe"] : ["Dofus.exe", "--langCode", argument]));
    }
}
