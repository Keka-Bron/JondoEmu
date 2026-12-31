using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Launcher.UI.News;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>
/// No text without one of the launcher's languages. The tables that take one argument per language do not compile without
/// it; these find the rest: the switches, the catalogue's properties and the manifests of the mods.
/// </summary>
public class EveryLanguageTests
{
    private static readonly Regex Cyrillic = new("[А-Яа-яЁё]");
    /// <summary>The source tree: the variable's when the tests run from a folder of their own.</summary>
    private static string Root => Environment.GetEnvironmentVariable("JONDO_EMULATOR_ROOT") is { Length: > 0 } set && Directory.Exists(Path.Combine(set, "ModSources"))
        ? set : LauncherShotTests.RaizDeLaSolucion();
    private static string[] Holes(string text) => Regex.Matches(text, @"\{\w+[^}]*\}").Select(m => m.Value).Distinct().Order().ToArray();

    [Fact]
    public void The_shared_catalogue_has_every_text_in_every_language()
    {
        var english = LauncherTexts.Get(Language.En);
        foreach (var language in Enum.GetValues<Language>())
        {
            Assert.Equal(language, LauncherTexts.Parse(LauncherTexts.Code(language)));
            foreach (var property in typeof(LauncherTexts).GetProperties().Where(p => p.PropertyType == typeof(string)))
            {
                string text = (string)property.GetValue(LauncherTexts.Get(language))!;
                Assert.True(text.Trim().Length > 0, $"{property.Name} in {language}");
                Assert.Equal(Holes((string)property.GetValue(english)!), Holes(text));
            }
        }
        Assert.Equal(Enum.GetValues<Language>().Length, Enum.GetValues<Language>().Select(LauncherTexts.Code).Distinct().Count());
    }

    /// <summary>Every text that needs nothing but words and numbers, asked for in Russian: none comes out in Spanish.</summary>
    [Theory]
    [InlineData("SetupTexts")]
    [InlineData("Textos")]
    [InlineData("VersionTexts")]
    [InlineData("GameDataTexts")]
    [InlineData("ModsText")]
    public void Nothing_of_the_launcher_falls_back_to_another_language(string name)
    {
        var table = new[] { typeof(SetupTexts), typeof(Textos), typeof(VersionTexts), typeof(GameDataTexts), typeof(ModsText) }.Single(t => t.Name == name);
        int asked = 0;
        foreach (var method in table.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var parameters = method.GetParameters();
            if (method.Name == "T" || method.ReturnType != typeof(string) || parameters.Length == 0 || parameters[0].ParameterType != typeof(Language)) continue;
            var values = parameters.Skip(1).Select(Sample).ToArray();
            if (values.Contains(null)) continue;
            string In(Language language) => (string)method.Invoke(null, values.Prepend(language).ToArray())!;
            asked++;
            if (In(Language.Es).Length == 0) continue;
            string russian = In(Language.Ru);
            // The names of the file, of the game and of the systems are the same in all of them.
            if (In(Language.Es) == In(Language.En) && russian == In(Language.En)) continue;
            Assert.True(Cyrillic.IsMatch(russian), $"{name}.{method.Name}: {russian}");
            foreach (string value in values.OfType<string>().Where(v => In(Language.En).Contains(v))) Assert.Contains(value, russian);
        }
        Assert.True(asked > 2, $"{name}: {asked}");

        static object? Sample(ParameterInfo p)
        {
            var type = p.ParameterType;
            if (type == typeof(string)) return p.Name switch { "platform" => "windows", "stage" => "cpp2il", _ => "<" + p.Name + ">" };
            if (type == typeof(int)) return 3;
            if (type == typeof(double)) return 0.5;
            if (type == typeof(bool) || type == typeof(bool?)) return true;
            if (type == typeof(DateTime)) return new DateTime(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
            if (type == typeof(GameVersion)) return GameVersion.Experimental;
            return type.IsEnum ? Enum.GetValues(type).GetValue(0) : null;
        }
    }

    [Fact]
    public void The_roadmap_and_the_account_services_speak_Russian()
    {
        Assert.Equal(Roadmap.For(Language.En).Count, Roadmap.For(Language.Ru).Count);
        Assert.All(Roadmap.For(Language.Ru), step => Assert.Matches(Cyrillic, step.When + step.Text));
        var texts = new AccountServicesTexts(Language.Ru);
        var properties = typeof(AccountServicesTexts).GetProperties(BindingFlags.Instance | BindingFlags.NonPublic).Where(p => p.PropertyType == typeof(string)).ToArray();
        Assert.NotEmpty(properties);
        Assert.All(properties, property => Assert.Matches(Cyrillic, (string)property.GetValue(texts)!));
        Assert.Contains("декабря", Textos.Publicada(Language.Ru, new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc)));
    }

    /// <summary>The switches by language, in the code: where Portuguese is told apart, Russian is too.</summary>
    [Fact]
    public void Where_the_code_tells_Portuguese_apart_it_tells_Russian()
    {
        string root = Root;
        var portuguese = new Regex(@"Language\.Pt\b|""pt""\s*(=>|\])");
        var russian = new Regex(@"Language\.Ru\b|""ru""\s*(=>|\])");
        // The games with a client of their own have their own tables of texts.
        var others = new[] { "Dofus2", "Wakfu", "bin", "obj", "Tests" };
        var files = new[] { "Jondo.Unity.Contract", "Jondo.Unity.Launcher", "Jondo.Unity.Server", "ModSources", "JondoFix" }
            .Select(folder => Path.Combine(root, folder)).Where(Directory.Exists)
            .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
            .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Intersect(others).Any())
            // Its own test asks for every text; the server does not stop for one that is missing.
            .Where(file => Path.GetFileName(file) != "CommandTexts.cs").ToArray();
        Assert.True(files.Length > 100);
        Assert.Empty(files.Where(file =>
        {
            string code = File.ReadAllText(file);
            return portuguese.Matches(code).Count > russian.Matches(code).Count;
        }).Select(file => Path.GetRelativePath(root, file)));
    }

    [Fact]
    public void Every_text_of_the_mods_manifests_is_in_Russian_too()
    {
        string root = Root;
        var manifests = Directory.EnumerateFiles(Path.Combine(root, "ModSources"), "*manifest.json", SearchOption.AllDirectories)
            .Append(Path.Combine(root, "JondoOpenWorld", "manifest.json"))
            .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Intersect(new[] { "bin", "obj" }).Any()).ToArray();
        Assert.True(manifests.Length >= 7);
        foreach (string file in manifests)
        {
            using var manifest = JsonDocument.Parse(File.ReadAllText(file));
            Walk(manifest.RootElement, Path.GetRelativePath(root, file));
        }

        static void Walk(JsonElement element, string where)
        {
            if (element.ValueKind == JsonValueKind.Array)
                foreach (var one in element.EnumerateArray()) Walk(one, where);
            if (element.ValueKind != JsonValueKind.Object) return;
            if (element.TryGetProperty("en", out var english) && english.ValueKind == JsonValueKind.String)
            {
                Assert.True(element.TryGetProperty("ru", out var russian) && russian.GetString()!.Trim().Length > 0, $"{where}: {english}");
                Assert.Equal(Holes(english.GetString()!), Holes(russian.GetString()!));
                return;
            }
            foreach (var property in element.EnumerateObject()) Walk(property.Value, where + "/" + property.Name);
        }
    }
}
