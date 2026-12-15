using Jondo.Unity.Studio.Data;
using Jondo.Unity.Studio.Ui;
using Jondo.Unity.World.Client;
using Xunit;

namespace Jondo.Unity.Tests.Studio;

public sealed class StudioDefaultLanguageTests
{
    [Theory]
    [InlineData("DEFAULT_LANG=fr", GameLanguage.French)]
    [InlineData("DEFAULT_LANG = 'EN' # comment", GameLanguage.English)]
    [InlineData("export DEFAULT_LANG=\"es\"", GameLanguage.Spanish)]
    [InlineData("DEFAULT_LANG=es\nDEFAULT_LANG=fr", GameLanguage.French)]
    public void Reads_the_default_and_uses_it_for_game_texts(string setting, GameLanguage expected)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "# comment\nOTHER=ignored\n" + setting);
            var problems = new List<string>();
            var language = StudioLanguage.ReadDefault(path, problems.Add);
            Assert.Equal(expected, language);
            Assert.Empty(problems);
            GameLanguage? requested = null;
            var world = new WorldData(lang => { requested = lang; return path + ".missing"; });
            world.UseLanguage(language);
            Assert.Equal(expected, world.Language);
            Assert.Equal(expected, requested);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("DEFAULT_LANG=de")]
    [InlineData("DEFAULT_LANG=")]
    [InlineData("DEFAULT_LANG=\"fr")]
    public void Invalid_settings_are_reported_and_use_spanish(string setting)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, setting);
            var problems = new List<string>();
            Assert.Equal(GameLanguage.Spanish, StudioLanguage.ReadDefault(path, problems.Add));
            Assert.Single(problems);
            Assert.Contains("DEFAULT_LANG", problems[0]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Missing_file_or_setting_keeps_spanish_without_a_warning()
    {
        string path = Path.Combine(Path.GetTempPath(), $"jondo-language-{Guid.NewGuid():N}");
        var problems = new List<string>();
        Assert.Equal(GameLanguage.Spanish, StudioLanguage.ReadDefault(path, problems.Add));
        try
        {
            File.WriteAllText(path, "OTHER=ignored");
            Assert.Equal(GameLanguage.Spanish, StudioLanguage.ReadDefault(path, problems.Add));
            Assert.Empty(problems);
        }
        finally { File.Delete(path); }
    }
}
