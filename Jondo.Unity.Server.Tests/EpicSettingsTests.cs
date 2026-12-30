using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Jondo.Unity.Launcher.UI;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.UI;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class EpicSettingsTests
{
    private static (int, int, int) Bonuses(ServerSettings s) => (s.ExperienceBonusPercent, s.JobExperienceBonusPercent, s.DropBonusPercent);

    [Theory]
    [InlineData("{}", false)]
    [InlineData("""{"EpicServer":null}""", false)]
    [InlineData("""{"EpicServer":false}""", false)]
    [InlineData("""{"EpicServer":true}""", true)]
    [InlineData("""{"epicserver":{}}""", true)]
    [InlineData("""{"EpicServer":{"Enabled":false,"TacticalFightDeath":true}}""", false)]
    public void It_is_a_switch_or_an_object(string json, bool enabled)
        => Assert.Equal(enabled, ServerSettings.Read(json).EpicServer.Enabled);

    [Fact]
    public void An_object_carries_the_rules_and_leaves_the_others_at_their_default()
    {
        var read = ServerSettings.Read("""{"EpicServer":{"tacticalFightDeath":true,"CatchUpMultiplier":3,"SecondaryCharacterBonus":true}}""").EpicServer;
        Assert.Equal(new EpicSettings { Enabled = true, TacticalFightDeath = true, CatchUpMultiplier = 3, SecondaryCharacterBonus = true }, read);
        Assert.Equal(new EpicSettings { Enabled = true, PermanentDeath = true, TacticalFightDeath = false, CatchUpMultiplier = 2, SecondaryCharacterBonus = false },
            ServerSettings.Read("""{"EpicServer":true}""").EpicServer);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"true\"")]
    [InlineData("""{"PermanentDeth":true}""")]
    [InlineData("""{"PermanentDeath":1}""")]
    [InlineData("""{"CatchUpMultiplier":0}""")]
    public void A_rule_that_cannot_be_read_is_refused(string epic)
        => Assert.Throws<JsonException>(() => ServerSettings.Read($$"""{"EpicServer":{{epic}}}"""));

    [Fact]
    public void It_is_written_as_a_switch_until_a_rule_is_changed()
    {
        string Written(EpicSettings epic) => JsonSerializer.SerializeToElement(new ServerSettings { EpicServer = epic }).GetProperty("EpicServer").GetRawText();
        Assert.Equal("false", Written(new()));
        Assert.Equal("true", Written(new() { Enabled = true }));
        var rules = new EpicSettings { Enabled = true, PermanentDeath = false, SecondaryCharacterBonus = true };
        Assert.Equal(rules, ServerSettings.Read(JsonSerializer.Serialize(new ServerSettings { EpicServer = rules })).EpicServer);
    }

    /// <summary>The bonuses nobody wrote follow the mode, and saving does not turn them into a choice.</summary>
    [Fact]
    public void Unwritten_bonuses_are_the_mode_s_and_written_ones_stand()
    {
        var epic = ServerSettings.Read("""{"EpicServer":true,"DropBonusPercent":50}""");
        Assert.Equal((200, 200, 50), Bonuses(epic));
        string saved = JsonSerializer.Serialize(epic);
        Assert.DoesNotContain("ExperienceBonusPercent", saved);
        Assert.Equal((200, 200, 50), Bonuses(ServerSettings.Read(saved)));
        Assert.Equal((0, 0, 50), Bonuses(ServerSettings.Read(saved.Replace("\"EpicServer\":true", "\"EpicServer\":false"))));
        // Written as 0 on an Epic server it is a choice, and one worth a word at startup.
        var none = ServerSettings.Read("""{"EpicServer":true,"ServerId":50,"ExperienceBonusPercent":0}""");
        Assert.Equal((0, 200, 200), Bonuses(none));
        Assert.Contains(none.EpicWarnings(), w => w.Contains("ExperienceBonusPercent"));
    }

    [Fact]
    public void A_zero_saved_before_the_mode_existed_is_no_choice()
    {
        var old = ServerSettings.Read("""{"ExperienceBonusPercent":0,"JobExperienceBonusPercent":0,"DropBonusPercent":0}""");
        old.EpicServer = new() { Enabled = true };
        Assert.Equal((200, 200, 200), Bonuses(old));
    }

#if !JONDO_MODERN_PROTOCOL
    [Theory]
    [InlineData("{}", 290, 0)]
    [InlineData("""{"EpicServer":true}""", 50, 0)]
    [InlineData("""{"EpicServer":true,"ServerId":290}""", 290, 1)]
    [InlineData("""{"EpicServer":false,"ServerId":291}""", 291, 0)]
    public void Without_a_server_id_the_epic_one_is_the_client_s(string json, int id, int warnings)
    {
        var read = ServerSettings.Read(json);
        Assert.Equal(id, read.ServerId);
        Assert.Equal(id, ServerSettings.Read(JsonSerializer.Serialize(read)).ServerId);
        Assert.Equal(warnings, read.EpicWarnings().Count());
    }

    /// <summary>A dead character is started again only by the request behind the client's own warning.</summary>
    [Fact]
    public void Replay_requests_and_the_game_over_window_have_their_letters()
    {
        var codec = new GameCodec();
        Assert.Equal("kvy", codec.ReadEnvelope(codec.Encode(new(new CharacterReplayRequest(42), 3))).Alias);
        Assert.Equal("kuc", codec.ReadEnvelope(codec.Encode(new(new GameOverEvent(), null))).Alias);
        var session = new GameSession(codec, _ => Task.CompletedTask);
        Assert.False(GameEntryDispatch.IsAllowed(session, new CharacterReplayRequest(42)));
        session.BindAccount(90_000_700, 50);
        Assert.True(GameEntryDispatch.IsAllowed(session, new CharacterReplayRequest(42)));
        session.State.CharacterId = 90_000_701;
        session.EnterWorld();
        Assert.False(GameEntryDispatch.IsAllowed(session, new CharacterReplayRequest(42)));
    }
#endif

    [AvaloniaFact]
    public void Turning_it_on_in_the_window_shows_and_keeps_the_mode_s_bonuses()
    {
        var settings = ServerSettings.Read("""{"ExperienceBonusPercent":0,"DropBonusPercent":70}""");
        var view = new ServerSettingsView(Language.Fr, settings, settings, () => { });
        var window = new Window { Content = view };
        T Find<T>(string name) where T : Control => window.GetLogicalDescendants().OfType<T>().Single(c => c.Name == name);
        try
        {
            window.Show();
            window.UpdateLayout();
            Assert.False(Find<ToggleSwitch>("EpicTactical").IsEffectivelyEnabled);
            Assert.False(Find<ToggleSwitch>("EpicTactical").IsEffectivelyVisible);
            Find<ToggleSwitch>("Epic").IsChecked = true;
            window.UpdateLayout();
            Assert.True(Find<ToggleSwitch>("EpicTactical").IsEffectivelyVisible);
            var cards = Find<SettingsCardsPanel>("SettingsCards");
            foreach (var card in cards.Children)
                Assert.DoesNotContain(cards.Children, other => other != card && card.Bounds.Intersects(other.Bounds));
            Assert.True(Find<ToggleSwitch>("EpicTactical").IsEffectivelyEnabled);
            Assert.Equal((200m, 200m, 70m), (Find<NumericUpDown>("Xp").Value, Find<NumericUpDown>("JobXp").Value, Find<NumericUpDown>("Drop").Value));
            Find<ToggleSwitch>("EpicTactical").IsChecked = true;
            Find<ToggleSwitch>("EpicSecondary").IsChecked = true;

            ServerSettings? saved = null;
            view.Editor.Save(value => saved = value.Copy());
            Assert.Equal(new EpicSettings { Enabled = true, TacticalFightDeath = true, SecondaryCharacterBonus = true }, saved!.EpicServer);
            Assert.Null(saved.WrittenExperienceBonus);
            Find<ToggleSwitch>("Epic").IsChecked = false;
            Assert.Equal((0m, 70m), (Find<NumericUpDown>("Xp").Value, Find<NumericUpDown>("Drop").Value));
        }
        finally { window.Close(); }
    }
}
