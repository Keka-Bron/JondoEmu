using System.Globalization;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Diagnostics;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Roles = Jondo.Unity.Launcher.Roles;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The staff commands about other people: the players' reports, gifts, warnings, sanctions, forced renames, and
/// stopping the server. The sanctions and the countdown are the 3.x ones, so they hold in both clients.
/// </summary>
internal static class Dofus2StaffDesk
{
    /// <summary>TextInformationTypeEnum: the messages the client opens in a window.</summary>
    public const uint Popup = 4;

    /// <summary>The window messages (InfoMessages of type 4) the staff's commands use.</summary>
    public const uint Maintenance = 3, StoppedForMaintenance = 4, KickedBy = 18, NextTimeName = 41, NextTimeColors = 42, AlreadyWaiting = 43;

    /// <summary>How many reports ".reports" shows at once.</summary>
    public const int ReportsShown = 10;

    /// <summary>Commands only the 2.x world has, and the role each asks for; the rest are in the 3.x table.</summary>
    private static readonly Dictionary<string, int> Own = new()
    {
        [".reports"] = Roles.Moderador, [".rename"] = Roles.GameMaster, [".recolor"] = Roles.GameMaster,
        [".joblevel"] = CommandHandler.RequiredRole(".level"),
    };

    public static readonly string[] Names =
        [".reports", ".gift", ".warn", ".mute", ".unmute", ".ban", ".unban", ".bans", ".rename", ".recolor", ".shutdown"];

    /// <summary>The 2.x characters that may not speak.</summary>
    internal static readonly MuteBook Mutes = new();

    public static int RequiredRole(string command) =>
        Own.TryGetValue(command, out int role) ? role : CommandHandler.RequiredRole(command);

    /// <summary>Runs one of <see cref="Names"/>; false when what was typed does not fit its usage.</summary>
    public static Task<bool> RunAsync(Dofus2Player staff, string command, string[] args, Func<string, bool, Task> say) => command switch
    {
        ".reports" => ReportsAsync(staff, args, say),
        ".gift" => GiftAsync(staff, args, say),
        ".warn" => WarnAsync(staff, args, say),
        ".mute" => MuteAsync(staff, args, say),
        ".unmute" => UnmuteAsync(staff, args, say),
        ".ban" => BanAsync(staff, args, say),
        ".unban" => UnbanAsync(staff, args, say),
        ".bans" => BansAsync(staff, say),
        ".rename" => ChangeAsync(staff, args, Dofus2CharacterChanges.Change.Name, say),
        ".recolor" => ChangeAsync(staff, args, Dofus2CharacterChanges.Change.Colors, say),
        ".shutdown" => ShutdownAsync(staff, args, say),
        _ => Task.FromResult(false),
    };

    private static string Text(Dofus2Player to, string key, params object[] values) =>
        CommandTexts.Get(Dofus2Commands.LanguageOf(to), key, values);

    private static Task TellAsync(Dofus2Player player, string key, params object[] values) =>
        player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 0, Parameters = [Text(player, key, values)] });

    /// <summary>Who the staff may sanction: somebody else, of a lower rank.</summary>
    private static async Task<bool> MayAsync(Dofus2Player staff, Dofus2Player target, Func<string, bool, Task> say)
    {
        if (target == staff)
        {
            await say(Text(staff, "admin.self"), true);
            return false;
        }
        long mine = staff.Connection.AccountId, theirs = target.Connection.AccountId;
        if (CommandHandler.MayActOn(DatabaseManager.GetAccountRole(mine), mine, DatabaseManager.GetAccountRole(theirs), theirs)) return true;
        await say(Text(staff, "admin.outranked", (object)target.Character.Name), true);
        return false;
    }

    private static async Task<Dofus2Player?> FoundAsync(Dofus2Player staff, string name, Func<string, bool, Task> say)
    {
        if (Dofus2World.Named(name) is { } found) return found;
        await say(Text(staff, "admin.no_player", (object)name), true);
        return null;
    }

    private static void Journal(Dofus2Player staff, string what, object details) =>
        ActivityJournal.Current.Write(what, staff.Connection.AccountId, staff.Character.Id, details);

    // --- Reports and gifts ---

    private static async Task<bool> ReportsAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length == 2 && args[0].Equals("done", StringComparison.OrdinalIgnoreCase) && long.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out long id))
        {
            bool closed = Dofus2Reports.Close(id, staff.Connection.AccountId);
            await say(Text(staff, closed ? "reports.done" : "reports.unknown", (object)id), !closed);
            return true;
        }
        if (args.Length > 0) return false;
        string language = Dofus2Commands.LanguageOf(staff);
        var reports = Dofus2Reports.Pending(ReportsShown);
        if (reports.Count == 0) await say(Text(staff, "reports.none"), false);
        foreach (var report in reports)
        {
            string reporter = Dofus2Roster.Get(report.ReporterId)?.Name ?? $"#{report.ReporterId}";
            string about = report.ReportedName.Length > 0 ? report.ReportedName : $"#{report.ReportedId}";
            string line = Text(staff, "reports.line", (object)report.Id, report.AtUtc.ToLocalTime().ToString("dd/MM HH:mm", CultureInfo.InvariantCulture),
                reporter, about, Dofus2Reports.ReasonOf(report.Reason, language));
            await say(report.Line.Length > 0 ? $"{line} - \"{report.Line}\"" : line, false);
        }
        return true;
    }

    private static async Task<bool> GiftAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length is < 1 or > 3 || !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out int gid) || gid <= 0) return false;
        int quantity = 1;
        bool counted = args.Length > 1 && int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out quantity);
        if (!counted) quantity = 1;
        if (args.Length == 3 && !counted) return false;
        string name = args.Length == 3 ? args[2] : args.Length == 2 && !counted ? args[1] : staff.Character.Name;
        if (!Dofus2Items.Exists(gid))
        {
            await say(Text(staff, "gift.unknown", (object)gid), true);
            return true;
        }
        long account = Dofus2World.Named(name)?.Connection.AccountId ?? Dofus2Roster.AccountOfName(name);
        if (account <= 0)
        {
            await say(Text(staff, "admin.refused", (object)name), true);
            return true;
        }
        quantity = Math.Clamp(quantity, 1, 1000);
        int id = Dofus2Gifts.Offer(account, Text(staff, "gift.title"), Text(staff, "gift.description"), (gid, quantity));
        Journal(staff, "admin.gift", new { gift = id, account, gid, quantity });
        await say(Text(staff, "gift.sent", (object)gid, quantity, name), false);
        return true;
    }

    // --- Sanctions ---

    private static async Task<bool> WarnAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length < 2) return false;
        if (await FoundAsync(staff, args[0], say) is not { } target) return true;
        string text = string.Join(' ', args[1..]);
        // A window that names its author; its button stays off that many seconds (ten at most).
        await target.Connection.SendAsync(new PopupWarningMessage { LockDuration = 5, Author = staff.Character.Name, Content = text });
        await TellAsync(target, "warn.notice", (object)text);
        Journal(staff, "admin.warned", new { target = target.Character.Id, text });
        await say(Text(staff, "warn.sent", (object)target.Character.Name), false);
        return true;
    }

    private static async Task<bool> MuteAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length is < 1 or > 2) return false;
        var time = TimeSpan.FromMinutes(10);
        if (args.Length == 2 && (!Sanctions.TryParseDuration(args[1], out time) || time <= TimeSpan.Zero)) return false;
        if (await FoundAsync(staff, args[0], say) is not { } target || !await MayAsync(staff, target, say)) return true;
        if (time.TotalMinutes > Sanctions.MaxMuteMinutes) time = TimeSpan.FromMinutes(Sanctions.MaxMuteMinutes);
        int minutes = (int)Math.Ceiling(time.TotalMinutes);
        Mutes.Mute(target.Character.Id, time);
        await TellAsync(target, "mute.notice", (object)minutes);
        Journal(staff, "admin.muted", new { target = target.Character.Id, minutes });
        await say(Text(staff, "mute.done", (object)target.Character.Name, minutes), false);
        return true;
    }

    private static async Task<bool> UnmuteAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length != 1) return false;
        if (await FoundAsync(staff, args[0], say) is not { } target) return true;
        bool lifted = Mutes.Unmute(target.Character.Id);
        if (lifted) await TellAsync(target, "unmute.notice");
        await say(Text(staff, lifted ? "unmute.done" : "unmute.none", (object)target.Character.Name), !lifted);
        return true;
    }

    private static string Until(Dofus2Player staff, Sanctions.Ban ban) => ban.UntilUtc is not { } until
        ? Text(staff, "ban.forever")
        : Text(staff, "ban.minutes", (object)(int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));

    private static async Task<bool> BanAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length is < 1 or > 2) return false;
        TimeSpan? time = null;
        if (args.Length == 2)
        {
            if (!Sanctions.TryParseDuration(args[1], out var typed)) return false;
            if (typed > TimeSpan.Zero) time = typed;
        }
        if (await FoundAsync(staff, args[0], say) is not { } target) return true;
        long account = target.Connection.AccountId;
        string name = target.Character.Name;
        if (account == staff.Connection.AccountId || Roles.AlMenos(DatabaseManager.GetAccountRole(account), Roles.Administrador))
        {
            await say(Text(staff, "ban.protected", (object)name), true);
            return true;
        }
        var ban = Sanctions.Add(account, name, time, staff.Connection.AccountId);
        await ThrowOutAsync(target, staff.Character.Name);
        Journal(staff, "admin.banned", new { account, name, until = ban.UntilUtc });
        await say(Text(staff, "ban.done", (object)name, account, Until(staff, ban)), false);
        return true;
    }

    private static async Task<bool> UnbanAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length != 1) return false;
        bool lifted = Sanctions.Lift(args[0]);
        if (lifted) Journal(staff, "admin.unbanned", new { name = args[0] });
        await say(Text(staff, lifted ? "unban.done" : "unban.none", (object)args[0]), !lifted);
        return true;
    }

    private static async Task<bool> BansAsync(Dofus2Player staff, Func<string, bool, Task> say)
    {
        var bans = Sanctions.Bans();
        if (bans.Count == 0) await say(Text(staff, "bans.none"), false);
        foreach (var ban in bans) await say(Text(staff, "bans.line", (object)ban.Name, ban.AccountId, Until(staff, ban)), false);
        return true;
    }

    /// <summary>".kick": refused to oneself and to equals, as in the 3.x world.</summary>
    public static async Task KickAsync(Dofus2Player staff, Dofus2Player target, Func<string, bool, Task> say)
    {
        if (!await MayAsync(staff, target, say)) return;
        await ThrowOutAsync(target, staff.Character.Name);
        Journal(staff, "admin.kicked", new { target = target.Character.Id, name = target.Character.Name });
        await say(Text(staff, "kick.done", (object)target.Character.Name), false);
    }

    /// <summary>The window "%1 has kicked you%2" waits for the connection to end, and is then shown at the login screen.</summary>
    private static async Task ThrowOutAsync(Dofus2Player target, string by)
    {
        await target.Connection.SendAsync(new SystemMessageDisplayMessage { HangUp = true, MsgId = KickedBy, Parameters = [by, ""] });
        target.Connection.Close();
    }

    // --- Name and colours ---

    private static async Task<bool> ChangeAsync(Dofus2Player staff, string[] args, Dofus2CharacterChanges.Change change, Func<string, bool, Task> say)
    {
        if (args.Length != 1) return false;
        var target = Dofus2World.Named(args[0]);
        long id = target?.Character.Id ?? Dofus2Roster.IdOfName(args[0]);
        if (id <= 0)
        {
            await say(Text(staff, "admin.refused", (object)args[0]), true);
            return true;
        }
        if (!Dofus2CharacterChanges.Ask(id, change))
        {
            await staff.Connection.SendAsync(new TextInformationMessage { MsgType = Popup, MsgId = AlreadyWaiting });
            return true;
        }
        if (target is not null)
            await target.Connection.SendAsync(new TextInformationMessage
            {
                MsgType = Popup, MsgId = change == Dofus2CharacterChanges.Change.Name ? NextTimeName : NextTimeColors,
            });
        await say(Text(staff, "change.asked", (object)args[0]), false);
        return true;
    }

    // --- The server ---

    private static async Task<bool> ShutdownAsync(Dofus2Player staff, string[] args, Func<string, bool, Task> say)
    {
        if (args.Length > 1) return false;
        if (args.Length == 1 && args[0].Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            await say(Text(staff, CommandHandler.CancelShutdown() ? "shutdown.cancelled" : "shutdown.none"), false);
            return true;
        }
        int minutes = 0;
        if (args.Length == 1 && (!int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out minutes) || minutes > 24 * 60)) return false;
        Journal(staff, "admin.server.shutdown", new { minutes, via = "command" });
        await say(minutes == 0 ? Text(staff, "shutdown.now") : Text(staff, "shutdown.scheduled", (object)minutes), false);
        await CommandHandler.ScheduleShutdownAsync(minutes, staff.Character.Name);
        return true;
    }

    /// <summary>
    /// A line of the server's to every 2.x character, in each one's language; the countdown of a shutdown opens the
    /// client's own maintenance window too. Answers how many heard it.
    /// </summary>
    public static async Task<int> AnnounceAsync(string key, params object[] values)
    {
        int told = 0;
        foreach (var player in Dofus2World.People)
        {
            await TellAsync(player, key, values);
            if (key == "shutdown.announce")
                await player.Connection.SendAsync(new SystemMessageDisplayMessage { HangUp = false, MsgId = Maintenance });
            told++;
        }
        return told;
    }

    /// <summary>The server is stopping: the client shows why once the connection is gone.</summary>
    public static async Task SayGoodbyeAsync()
    {
        foreach (var player in Dofus2World.Online)
            await player.Connection.SendAsync(new SystemMessageDisplayMessage { HangUp = true, MsgId = StoppedForMaintenance });
        await Dofus2Auth.ShowStatusAsync(ServerStatusEnum.STOPING);
    }
}
