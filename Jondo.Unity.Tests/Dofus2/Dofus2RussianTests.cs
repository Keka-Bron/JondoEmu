using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Handlers;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The 2.07 world for the player of the Russian client: our own texts, names and what is typed in Russian letters.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2RussianTests(ITestOutputHelper output)
{
    private async Task<bool> ReadyAsync()
    {
        if (await Dofus2FrontendTests.StartAsync()) return true;
        output.WriteLine("No 2.07 client found; nothing checked.");
        return false;
    }

    private static List<string> Placeholders(string text) => Regex.Matches(text, @"\{\d+[^}]*\}").Select(m => m.Value).Order().ToList();

    /// <summary>A name nobody has, in Russian letters.</summary>
    private static string RussianName(int count = 9) =>
        string.Concat(MsgsSeat.Letters(count).Select((c, i) => (char)((i == 0 ? 'А' : 'а') + (c - 'a'))));

    [Fact]
    public void Every_text_of_ours_is_in_Russian_with_the_same_places()
    {
        foreach (string key in Dofus2BotTexts.Keys)
        {
            string russian = Dofus2BotTexts.Get("ru", key);
            Assert.Matches("[а-я]", russian);
            Assert.Equal(Placeholders(Dofus2BotTexts.Get("en", key)), Placeholders(russian));
        }
        // The commands' own: what the 2.07 server says of the catalogue it shares with the 3.x.
        object[] values = ["1", "2", "3", "4", "5", "6"];
        foreach (string key in new[]
                 {
                     "arena.reselect", "teleport.no_map", "teleport.no_such_map", "announce.line", "announce.sent", "command.denied", "admin.no_player",
                     "admin.self", "admin.outranked", "admin.refused", "gift.title", "gift.description", "gift.sent", "gift.unknown", "warn.notice", "warn.sent",
                     "mute.notice", "mute.done", "unmute.notice", "unmute.done", "unmute.none", "sanction.muted_now", "jail.channel", "kick.done",
                     "ban.done", "ban.forever", "ban.minutes", "ban.protected", "bans.line", "bans.none", "unban.done", "unban.none", "change.asked",
                     "reports.line", "reports.none", "reports.done", "reports.unknown", "shutdown.announce", "shutdown.now", "shutdown.scheduled",
                     "shutdown.cancelled", "shutdown.none", "usage.kamas", "usage.level", "usage.joblevel", "usage.teleport", "usage.item", "usage.itemset",
                     "usage.heal", "usage.who", "usage.whoami", "usage.where", "usage.mapinfo", "usage.goto", "usage.summon", "usage.kick", "usage.announce",
                     "usage.win", "usage.save", "usage.reports", "usage.gift", "usage.warn", "usage.mute", "usage.unmute", "usage.ban", "usage.unban",
                     "usage.bans", "usage.rename", "usage.recolor", "usage.shutdown",
                 })
        {
            string russian = CommandTexts.Get("ru", key), english = CommandTexts.Get("en", key);
            Assert.Matches("[а-я]", russian);
            Assert.Equal(Placeholders(english), Placeholders(russian));
            Assert.DoesNotContain("{", CommandTexts.Get("ru", key, values));
        }
    }

    /// <summary>The client reads what is said to it as markup, and would show nothing of a "&lt;character&gt;".</summary>
    [Fact]
    public async Task The_help_of_a_command_keeps_its_angle_brackets()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Jondo.Unity.Launcher.Roles.Administrador);
        staff.Player.Connection.Language = "ru";
        string help = CommandTexts.Get("ru", "usage.mute");
        Assert.Contains("<", help);
        string shown = Assert.Single((await staff.DoAsync(new ChatClientMultiMessage { Channel = 0, Content = ".mute" })).OfType<TextInformationMessage>()).Parameters[0];
        Assert.DoesNotContain("<", shown);
        Assert.Equal(help, System.Net.WebUtility.HtmlDecode(shown));
    }

    [Theory]
    [InlineData("Борис", true)]
    [InlineData("Алёна", true)]
    [InlineData("Анна-Мария", true)]
    [InlineData("Анна-мария", true)]
    [InlineData("Annabel", true)]
    [InlineData("борис", false)]
    [InlineData("БОРИС", false)]
    [InlineData("Бо", false)]
    [InlineData("Бoрис", false)] // a Latin o
    [InlineData("Анна-Maria", false)]
    [InlineData("Борис\n", false)]
    [InlineData("Борис2", false)]
    public void A_name_is_in_one_alphabet(string name, bool good) => Assert.Equal(good, Dofus2Names.IsName(name));

    [Fact]
    public void The_dice_name_in_the_letters_of_the_client()
    {
        for (int i = 0; i < 200; i++)
        {
            Assert.Matches("^[А-Я][а-я]+$", Dofus2Names.Suggest("ru"));
            Assert.Matches("^[A-Z][a-z]+$", Dofus2Names.Suggest("en"));
            Assert.True(Dofus2Names.IsName(Dofus2Names.Suggest("ru")));
        }
    }

    [Fact]
    public async Task A_Russian_name_is_found_and_taken_however_it_is_typed()
    {
        if (!await ReadyAsync()) return;
        string name = RussianName() + "-Я" + RussianName().ToLowerInvariant();
        long account = MsgsSeat.NewAccount().Id;
        long id = Dofus2Roster.Create(account, name, 8, 0, [-1, -1, -1, -1, -1], Dofus2World.StartPosition);
        Assert.NotEqual(0, id);
        foreach (string typed in new[] { name, name.ToLowerInvariant(), name.ToUpperInvariant(), $" {name} " })
        {
            Assert.Equal(id, Dofus2Roster.IdOfName(typed));
            Assert.Equal(account, Dofus2Roster.AccountOfName(typed));
            Assert.True(Dofus2Roster.NameTaken(typed));
        }
        Assert.False(Dofus2Roster.NameTaken(RussianName(12)));

        // In the world: its card, and a whisper there and back.
        using var russian = await MsgsSeat.ComeAsync(character: id);
        using var other = await MsgsSeat.ComeAsync();
        var card = Assert.Single((await other.DoAsync(new BasicWhoIsRequestMessage { Search = name.ToLowerInvariant() })).OfType<BasicWhoIsMessage>());
        Assert.Equal(name, card.CharacterName);
        await russian.HeardAsync();
        const string words = "Привет! Ёжик, где заап?";
        var copy = Assert.Single((await other.DoAsync(new ChatClientPrivateMessage { Receiver = name.ToUpperInvariant(), Content = words })).OfType<ChatServerCopyMessage>());
        Assert.Equal((name, words), (copy.ReceiverName, copy.Content));
        Assert.Equal(words, Assert.Single((await russian.HeardAsync()).OfType<ChatServerMessage>()).Content);
    }

    [Fact]
    public async Task What_is_said_in_Russian_is_heard_the_same_and_the_reasons_of_a_report_are_in_Russian()
    {
        if (!await ReadyAsync()) return;
        using var me = await MsgsSeat.ComeAsync();
        me.Player.Connection.Language = "ru";
        Assert.Equal("ru", Dofus2Commands.LanguageOf(me.Player));
        const string words = "Продаю шляпу бараглота — 100 кам";
        Assert.Equal(words, Assert.Single((await me.DoAsync(new ChatClientMultiMessage { Channel = 0, Content = words })).OfType<ChatServerMessage>()).Content);
        Assert.Matches("[а-я]", Dofus2Reports.ReasonOf(2, "ru"));
    }
}
