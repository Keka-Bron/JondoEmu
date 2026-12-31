using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Dofus2;
using Xunit;
using Xunit.Abstractions;
using Change = Jondo.Unity.Server.Dofus2.Dofus2CharacterChanges.Change;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The staff's commands of the 2.07 world and what those they are about see. They check nothing without a 2.07 client.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2MsgsDeskTests(ITestOutputHelper output)
{
    private const int Rune = 519;

    private async Task<bool> ReadyAsync()
    {
        if (await Dofus2FrontendTests.StartAsync())
        {
            DatabaseManager.EnsureAuthDatabase();
            return true;
        }
        output.WriteLine("No 2.07 client found; nothing checked.");
        return false;
    }

    private static T One<T>(IEnumerable<NetworkMessage> heard) => Assert.Single(heard.OfType<T>());

    /// <summary>The lines the console shows for a command.</summary>
    private static async Task<List<ConsoleMessage>> SayAsync(MsgsSeat staff, string command) =>
        (await staff.DoAsync(new AdminCommandMessage { Content = command })).OfType<ConsoleMessage>().ToList();

    private static string Text(MsgsSeat to, string key, params object[] values) =>
        CommandTexts.Get(Dofus2Commands.LanguageOf(to.Player), key, values);

    [Fact]
    public async Task The_staff_reads_the_reports_and_closes_them()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Moderador);
        using var player = await MsgsSeat.ComeAsync();
        using var rude = await MsgsSeat.ComeAsync();
        string line = "line " + MsgsSeat.Letters();
        await player.DoAsync(new ChatMessageReportMessage { SenderName = rude.Name, Content = line, Reason = 2, Channel = 5 });
        var report = Dofus2Reports.Pending(50).Single(r => r.Line == line);
        Assert.Equal((player.Player.Character.Id, rude.Player.Character.Id, rude.Name, 2, 5),
            (report.ReporterId, report.ReportedId, report.ReportedName, report.Reason, report.Channel));
        // The reason is the client's own text, not a number.
        Assert.False(int.TryParse(Dofus2Reports.ReasonOf(2, "es"), out _));

        var shown = Assert.Single(await SayAsync(staff, "reports"), l => l.Content.Contains(line)).Content;
        Assert.Contains($"#{report.Id} ", shown);
        Assert.Contains(player.Name, shown);
        Assert.Contains(rude.Name, shown);

        Assert.Equal(Text(staff, "reports.done", (object)report.Id), Assert.Single(await SayAsync(staff, $"reports done {report.Id}")).Content);
        Assert.DoesNotContain(Dofus2Reports.Pending(50), r => r.Id == report.Id);
        Assert.Equal(Text(staff, "reports.unknown", (object)report.Id), Assert.Single(await SayAsync(staff, $"reports done {report.Id}")).Content);
        // Nobody else reads them.
        Assert.Equal(Text(player, "command.denied", (object)".reports"), Assert.Single(await SayAsync(player, "reports")).Content);
    }

    [Fact]
    public async Task The_staff_gives_a_gift_that_waits_at_the_character_list()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        using var player = await MsgsSeat.ComeAsync();
        Assert.True(Dofus2Items.Exists(Rune));
        Assert.Equal(Text(staff, "gift.sent", (object)Rune, 3, player.Name), Assert.Single(await SayAsync(staff, $"gift {Rune} 3 {player.Name}")).Content);
        var gift = Assert.Single(Dofus2Gifts.Of(player.Account));
        var item = Assert.Single(Assert.Single(Dofus2Gifts.List(player.Account).Actions).Items);
        Assert.Equal((uint)Rune, item.ObjectGID);
        Assert.Equal(3u, item.Quantity);
        Assert.True(gift.Id > 0);
        Assert.Equal(Text(staff, "gift.unknown", (object)99999999), Assert.Single(await SayAsync(staff, "gift 99999999")).Content);
        Assert.Equal(Dofus2Commands.Shown(Text(staff, "usage.gift")), Assert.Single(await SayAsync(staff, "gift")).Content);
        Assert.Empty(Dofus2Gifts.Of(staff.Account));
    }

    [Fact]
    public async Task A_warning_opens_a_window_and_a_mute_silences()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        using var player = await MsgsSeat.ComeAsync();
        await SayAsync(staff, $"warn {player.Name} be kind");
        var warning = One<PopupWarningMessage>(await player.HeardAsync());
        Assert.Equal((staff.Name, "be kind"), (warning.Author, warning.Content));

        await SayAsync(staff, $"mute {player.Name} 5m");
        Assert.True(Dofus2StaffDesk.Mutes.IsMuted(player.Player.Character.Id));
        One<TextInformationMessage>(await player.HeardAsync());
        await SayAsync(staff, $"unmute {player.Name}");
        Assert.False(Dofus2StaffDesk.Mutes.IsMuted(player.Player.Character.Id));
        // Not to oneself.
        Assert.Equal(Text(staff, "admin.self"), Assert.Single(await SayAsync(staff, $"mute {staff.Name}")).Content);
    }

    [Fact]
    public async Task Whoever_is_banned_or_kicked_reads_who_did_it()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        foreach (string command in new[] { "kick", "ban" })
        {
            using var player = await MsgsSeat.ComeAsync();
            await SayAsync(staff, $"{command} {player.Name}");
            var window = One<SystemMessageDisplayMessage>(await player.LastWordsAsync());
            Assert.Equal((true, Dofus2StaffDesk.KickedBy, staff.Name), (window.HangUp, window.MsgId, window.Parameters[0]));
            Assert.Equal(command == "ban", Sanctions.IsBanned(player.Account));
            if (command == "ban") await SayAsync(staff, $"unban {player.Name}");
            Assert.False(Sanctions.IsBanned(player.Account));
        }
    }

    [Fact]
    public async Task A_new_name_is_offered_once_and_the_player_is_told()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        using var player = await MsgsSeat.ComeAsync();
        await SayAsync(staff, $"rename {player.Name}");
        var told = One<TextInformationMessage>(await player.HeardAsync());
        Assert.Equal((Dofus2StaffDesk.Popup, Dofus2StaffDesk.NextTimeName), (told.MsgType, told.MsgId));
        var again = await staff.DoAsync(new AdminCommandMessage { Content = $"rename {player.Name}" });
        Assert.Equal(Dofus2StaffDesk.AlreadyWaiting, One<TextInformationMessage>(again).MsgId);
        await SayAsync(staff, $"recolor {player.Name}");
        Assert.Equal(Dofus2StaffDesk.NextTimeColors, One<TextInformationMessage>(await player.HeardAsync()).MsgId);
        Assert.Equal(Change.Name | Change.Colors, Dofus2CharacterChanges.Of(player.Player.Character.Id));
    }

    [Fact]
    public async Task A_quiet_command_answers_only_what_went_wrong()
    {
        if (!await ReadyAsync()) return;
        using var staff = await MsgsSeat.ComeAsync(role: Roles.Administrador);
        Assert.Empty((await staff.DoAsync(new AdminQuietCommandMessage { Content = $"gift {Rune}" })).OfType<ConsoleMessage>());
        Assert.Single(Dofus2Gifts.Of(staff.Account));
        Assert.Single((await staff.DoAsync(new AdminQuietCommandMessage { Content = "gift 99999999" })).OfType<ConsoleMessage>());
    }

    [Fact]
    public async Task The_server_says_that_it_will_stop_and_why_it_stopped()
    {
        if (!await ReadyAsync()) return;
        using var player = await MsgsSeat.ComeAsync();
        Assert.True(await Dofus2StaffDesk.AnnounceAsync("shutdown.announce", (object)5) >= 1);
        var heard = await player.HeardAsync();
        Assert.Contains(heard.OfType<TextInformationMessage>(), t => t.Parameters.SequenceEqual([Text(player, "shutdown.announce", (object)5)]));
        Assert.Contains(heard.OfType<SystemMessageDisplayMessage>(), s => !s.HangUp && s.MsgId == Dofus2StaffDesk.Maintenance);

        await Dofus2StaffDesk.SayGoodbyeAsync();
        Assert.Contains((await player.HeardAsync()).OfType<SystemMessageDisplayMessage>(), s => s.HangUp && s.MsgId == Dofus2StaffDesk.StoppedForMaintenance);
    }
}
