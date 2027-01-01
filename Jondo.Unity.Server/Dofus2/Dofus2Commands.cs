using System.Globalization;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Roles = Jondo.Unity.Launcher.Roles;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The staff's commands in the 2.x world: the 3.x commands that mean something here, typed in the chat with a dot
/// (".kamas 1000") or in the 2.07 client's admin console without it. Who may run each is the 3.x table
/// (<see cref="Dofus2StaffDesk.RequiredRole"/> adds the few that are only of this world), read against the account's role every time; the help and the answers
/// are the 3.x texts, in the client's language.
/// </summary>
internal static class Dofus2Commands
{
    private const string Tag = "commands";

    /// <summary>The commands of the 2.x world; each answers with the 3.x usage text of the same name.</summary>
    private static readonly string[] Known =
    [
        ".kamas", ".level", ".joblevel", ".teleport", ".item", ".itemset", ".heal", ".who", ".whoami", ".where", ".mapinfo",
        ".goto", ".summon", ".kick", ".announce", ".win", ".save", ".shop", .. Dofus2StaffDesk.Names,
    ];

    /// <summary>ConsoleMessageTypeEnum: plain text and errors.</summary>
    private const uint ConsoleText = 0, ConsoleError = 2;

    /// <summary>Whether a chat line is a command (a dot and a word); it is then run, never said aloud.</summary>
    public static bool IsCommand(string text) => text.Length > 1 && text[0] == '.' && char.IsLetter(text[1]);

    /// <summary>The commands the console offers to complete, for an account with rights.</summary>
    public static ConsoleCommandsListMessage List(Dofus2Player player)
    {
        string language = LanguageOf(player);
        var mine = Known.Where(c => Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), Dofus2StaffDesk.RequiredRole(c))).ToList();
        return new ConsoleCommandsListMessage
        {
            Aliases = mine.Select(c => c[1..]).ToList(),
            Arguments = mine.Select(_ => "").ToList(),
            Descriptions = mine.Select(c => Shown(CommandTexts.Get(language, "usage." + c[1..]))).ToList(),
        };
    }

    /// <summary>
    /// Runs a command typed in the chat (".item 10784") or in the console ("item 10784"). The commands the client sends
    /// by itself (a click on the staff's map) are quiet: only what went wrong is written.
    /// </summary>
    public static async Task RunAsync(Dofus2Player player, string text, bool console, bool quiet = false)
    {
        var parts = text.Trim().TrimStart('.').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        string command = "." + parts[0].ToLowerInvariant();
        string[] args = parts[1..];
        string language = LanguageOf(player);
        Task Say(string line, bool error = false) => quiet && !error ? Task.CompletedTask : console
            ? player.Connection.SendAsync(new ConsoleMessage { Type = error ? ConsoleError : ConsoleText, Content = Shown(line) })
            : player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 0, Parameters = [Shown(line)] });
        Task Usage() => Say(CommandTexts.Get(language, "usage." + command[1..]), true);

        if (!Known.Contains(command))
        {
            await Say($"{command}: ?  " + string.Join(" ", Known), true);
            return;
        }
        int role = DatabaseManager.GetAccountRole(player.Connection.AccountId);
        if (!Roles.AlMenos(role, Dofus2StaffDesk.RequiredRole(command)))
        {
            Dofus2Log.Warn(Tag, $"account {player.Connection.AccountId} ({Roles.Nombre(role)}) tried {command}");
            await Say(CommandTexts.Get(language, "command.denied", command), true);
            return;
        }
        Dofus2Log.Info(Tag, $"account {player.Connection.AccountId} runs {command} {string.Join(' ', args)}");

        if (Dofus2StaffDesk.Names.Contains(command))
        {
            if (!await Dofus2StaffDesk.RunAsync(player, command, args, Say)) await Usage();
            return;
        }

        switch (command)
        {
            case ".kamas" when args.Length == 1 && long.TryParse(args[0], out long amount):
                player.Progress.Kamas = Math.Max(0, player.Progress.Kamas + amount);
                player.Progress.Save();
                await player.Connection.SendAsync(new KamasUpdateMessage { KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue) });
                await Say($"{player.Progress.Kamas:N0} K");
                break;

            case ".level" when args.Length == 1 && int.TryParse(args[0], out int level) && level > player.Level:
                await Dofus2World.GainExperienceAsync(player, Dofus2Experience.Floor(level) - player.Progress.Experience);
                break;

            case ".joblevel" when args.Length == 2 && int.TryParse(args[0], out int job) && Dofus2JobData.Jobs.ContainsKey(job)
                                  && int.TryParse(args[1], out int rank) && rank is >= 1 and <= Dofus2JobData.MaxLevel:
                // Without room for the job, the game's own refusal has already been written.
                if (Dofus2Jobs.Of(player, job) is null && !await Dofus2Jobs.LearnAsync(player, job)) break;
                await Dofus2Jobs.RaiseAsync(player, job, rank);
                await Say($"job {job}: {Dofus2Jobs.Of(player, job)?.Level}");
                break;

            case ".teleport" when player.Fight is null && CoordinatesOf(string.Join(' ', args), Dofus2Maps.Exists) is { } at:
                if (Dofus2Maps.MapAt(at.X, at.Y, player.MapId) is { } found)
                    await Dofus2World.TeleportAsync(player, found, 300);
                else
                    await Say(CommandTexts.Get(language, "teleport.no_map", at.X, at.Y), error: true);
                break;

            case ".teleport" when player.Fight is null && args.Length > 0 && long.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long map):
                if (Dofus2Maps.Exists(map))
                    await Dofus2World.TeleportAsync(player, map, args.Length > 1 && int.TryParse(args[1], out int cell) ? cell : 300);
                else
                    await Say(CommandTexts.Get(language, "teleport.no_such_map", map), error: true);
                break;

            case ".shop" when player.Fight is not null:
                await Say(CommandTexts.Get(language, "teleport.in_fight"), error: true);
                break;

            case ".shop":
                if (Dofus2Shops.Market is not { } market || !Dofus2Maps.Exists(market.Map))
                {
                    await Say(CommandTexts.Get(language, "shop.no_npcs"), error: true);
                    break;
                }
                int beside = Dofus2Maps.NearestWalkable(market.Map, 300);
                await Dofus2World.TeleportAsync(player, market.Map, beside);
                await Say(CommandTexts.Get(language, "shop.result", market.Map,
                    Dofus2Maps.PlaceOf(market.Map) is { } spot ? $"[{spot.X},{spot.Y}]" : CommandTexts.Get(language, "shop.unknown_place"), market.Sellers, beside));
                break;

            case ".item" when args.Length >= 1 && int.TryParse(args[0], out int gid) && Dofus2Items.Exists(gid):
                // As in the 3.x worlds: "random" as the last word rolls each characteristic; "max", or nothing, gives the best of every one.
                bool random = CommandHandler.TryParseStatMode(args[^1], out bool asked) && asked;
                int quantity = args.Length > 1 && int.TryParse(args[1], out int q) ? Math.Clamp(q, 1, 100_000) : 1;
                await Dofus2Inventory.GiveAsync(player, gid, quantity, best: !random);
                break;

            case ".itemset" when args.Length == 1 && int.TryParse(args[0], out int set)
                                && Dofus2Items.All.Where(i => i.ItemSetId == set).ToList() is { Count: > 0 } pieces:
                foreach (var piece in pieces) await Dofus2Inventory.GiveAsync(player, piece.Id, 1, best: true);
                break;

            case ".heal":
                var healed = args.Length > 0 ? Find(args[0]) : player;
                if (healed is null) { await Usage(); break; }
                // A tomb or a soul comes back to life first: its life alone would leave it unable to walk.
                await Dofus2Souls.RiseAsync(healed, Dofus2Souls.Most);
                healed.Life = healed.MaxLife;
                await healed.Connection.SendAsync(Dofus2World.StatsOf(healed, healed.Life, healed.ActionPoints, healed.MovementPoints));
                await Dofus2Social.RestAsync(healed);
                break;

            case ".who":
                await Say(string.Join(", ", Dofus2World.People.Select(p => $"{p.Character.Name} ({p.Level})")));
                if (Dofus2World.Online.Count(p => p.Connection.Simulated) is > 0 and var simulated)
                    await Say(string.Format(Dofus2BotTexts.Get(player.Connection.Language, "online"), simulated));
                break;

            case ".whoami":
                await Say($"{player.Character.Name} ({player.Character.Id}), {Roles.Nombre(role)}");
                break;

            case ".where":
                var located = args.Length > 0 ? Find(args[0]) : player;
                if (located is null) { await Usage(); break; }
                await Say($"{located.Character.Name}: {located.MapId} @ {located.CellId}");
                break;

            case ".mapinfo":
                var (top, bottom, left, right) = Dofus2Maps.Neighbours(player.MapId);
                await Say($"{player.MapId} @ {player.CellId}, subarea {Dofus2Maps.SubAreaOf(player.MapId)}; " +
                          $"top {top}, bottom {bottom}, left {left}, right {right}");
                break;

            case ".goto" when player.Fight is null && args.Length == 1 && Find(args[0]) is { } there:
                await Dofus2World.TeleportAsync(player, there.MapId, there.CellId);
                break;

            case ".summon" when args.Length == 1 && Find(args[0]) is { } brought && brought.Fight is null:
                await Dofus2World.TeleportAsync(brought, player.MapId, player.CellId);
                break;

            case ".kick" when args.Length == 1 && Find(args[0]) is { } kicked:
                await Dofus2StaffDesk.KickAsync(player, kicked, Say);
                break;

            case ".announce" when args.Length > 0:
                int told = await CommandHandler.AnnounceToAllAsync("announce.line", string.Join(' ', args));
                await Say(CommandTexts.Get(language, "announce.sent", (object)told));
                break;

            case ".win" when player.Fight is { } fight:
                await fight.WinAsync(player);
                break;

            case ".save":
                foreach (var someone in Dofus2World.Online)
                {
                    Dofus2World.Save(someone);
                    someone.Progress.Save();
                }
                await Say($"{Dofus2World.People.Count()}");
                break;

            default:
                await Usage();
                break;
        }
    }

    /// <summary>The chat and the console of the client read markup: "&lt;character&gt;" as it is would not be seen at all.</summary>
    internal static string Shown(string line) => line.Replace("<", "&lt;");

    private static Dofus2Player? Find(string name) =>
        Dofus2World.Online.FirstOrDefault(p => string.Equals(p.Character.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The language of our own texts for that player: the client's, or Spanish when we do not write in it.</summary>
    internal static string LanguageOf(Dofus2Player player) => player.Connection.Language switch
    {
        "en" or "fr" or "pt" or "ru" => player.Connection.Language,
        _ => "es",
    };

    /// <summary>
    /// ".teleport 88212746 [cell]", or coordinates: "[x,y]", "x,y", "x y", and "{map,x,y}", which is what the
    /// client's chat turns a typed "[x,y]" into.
    /// </summary>
    internal static (int X, int Y)? CoordinatesOf(string text, Func<long, bool> isMap)
    {
        var match = System.Text.RegularExpressions.Regex.Match(text.Trim(),
            @"^(?:\{map,\s*(-?\d+)\s*,\s*(-?\d+)[^}]*\}|\[?\s*(-?\d+)\s*(,|\s)\s*(-?\d+)\s*\]?)$");
        if (!match.Success) return null;
        int first = match.Groups[1].Success ? 1 : 3;
        if (!int.TryParse(match.Groups[first].Value, out int x) || !int.TryParse(match.Groups[first == 1 ? 2 : 5].Value, out int y)) return null;
        // "88212746 300" is a map and a cell.
        return first == 3 && match.Groups[4].Value != "," && !text.Contains('[') && isMap(x) ? null : (x, y);
    }
}
