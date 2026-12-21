using System.Globalization;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Roles = Jondo.Unity.Launcher.Roles;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The staff's commands in the 2.x world: the 3.x commands that mean something here, typed in the chat with a dot
/// (".kamas 1000") or in the 2.07 client's admin console without it. Who may run each is the 3.x table
/// (<see cref="CommandHandler.RequiredRole"/>), read against the account's role every time; the help and the answers
/// are the 3.x texts, in the client's language.
/// </summary>
internal static class Dofus2Commands
{
    private const string Tag = "commands";

    /// <summary>The commands of the 2.x world; each answers with the 3.x usage text of the same name.</summary>
    private static readonly string[] Known =
    [
        ".kamas", ".level", ".teleport", ".item", ".itemset", ".heal", ".who", ".whoami", ".where", ".mapinfo",
        ".goto", ".summon", ".kick", ".announce", ".win", ".save",
    ];

    /// <summary>ConsoleMessageTypeEnum: plain text and errors.</summary>
    private const uint ConsoleText = 0, ConsoleError = 2;

    private static Dictionary<(int X, int Y), long>? _positions;

    /// <summary>Whether a chat line is a command (a dot and a word); it is then run, never said aloud.</summary>
    public static bool IsCommand(string text) => text.Length > 1 && text[0] == '.' && char.IsLetter(text[1]);

    /// <summary>The commands the console offers to complete, for an account with rights.</summary>
    public static ConsoleCommandsListMessage List(Dofus2Player player)
    {
        string language = LanguageOf(player);
        var mine = Known.Where(c => Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), CommandHandler.RequiredRole(c))).ToList();
        return new ConsoleCommandsListMessage
        {
            Aliases = mine.Select(c => c[1..]).ToList(),
            Arguments = mine.Select(_ => "").ToList(),
            Descriptions = mine.Select(c => CommandTexts.Get(language, "usage." + c[1..])).ToList(),
        };
    }

    /// <summary>Runs a command typed in the chat (".item 10784") or in the console ("item 10784").</summary>
    public static async Task RunAsync(Dofus2Player player, string text, bool console)
    {
        var parts = text.Trim().TrimStart('.').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return;
        string command = "." + parts[0].ToLowerInvariant();
        string[] args = parts[1..];
        string language = LanguageOf(player);
        Task Say(string line, bool error = false) => console
            ? player.Connection.SendAsync(new ConsoleMessage { Type = error ? ConsoleError : ConsoleText, Content = line })
            : player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 0, Parameters = [line] });
        Task Usage() => Say(CommandTexts.Get(language, "usage." + command[1..]), true);

        if (!Known.Contains(command))
        {
            await Say($"{command}: ?  " + string.Join(" ", Known), true);
            return;
        }
        int role = DatabaseManager.GetAccountRole(player.Connection.AccountId);
        if (!Roles.AlMenos(role, CommandHandler.RequiredRole(command)))
        {
            Dofus2Log.Warn(Tag, $"account {player.Connection.AccountId} ({Roles.Nombre(role)}) tried {command}");
            await Say(CommandTexts.Get(language, "command.denied", command), true);
            return;
        }
        Dofus2Log.Info(Tag, $"account {player.Connection.AccountId} runs {command} {string.Join(' ', args)}");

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
                await Say($"{player.Level}");
                break;

            case ".teleport" when TargetOf(args) is { } target && Dofus2Maps.Exists(target.Map):
                await Dofus2World.TeleportAsync(player, target.Map, target.Cell);
                break;

            case ".item" when args.Length >= 1 && int.TryParse(args[0], out int gid) && Dofus2Items.Exists(gid):
                int quantity = args.Length > 1 && int.TryParse(args[1], out int q) ? Math.Clamp(q, 1, 100_000) : 1;
                await Dofus2Inventory.GiveAsync(player, gid, quantity);
                break;

            case ".itemset" when args.Length == 1 && int.TryParse(args[0], out int set)
                                && Dofus2Items.All.Where(i => i.ItemSetId == set).ToList() is { Count: > 0 } pieces:
                foreach (var piece in pieces) await Dofus2Inventory.GiveAsync(player, piece.Id, 1);
                break;

            case ".heal":
                var healed = args.Length > 0 ? Find(args[0]) : player;
                if (healed is null) { await Usage(); break; }
                healed.Life = healed.MaxLife;
                await healed.Connection.SendAsync(Dofus2World.StatsOf(healed, healed.Life, healed.ActionPoints, healed.MovementPoints));
                break;

            case ".who":
                await Say(string.Join(", ", Dofus2World.Online.Select(p => $"{p.Character.Name} ({p.Level})")));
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

            case ".goto" when args.Length == 1 && Find(args[0]) is { } there:
                await Dofus2World.TeleportAsync(player, there.MapId, there.CellId);
                break;

            case ".summon" when args.Length == 1 && Find(args[0]) is { } brought && brought.Fight is null:
                await Dofus2World.TeleportAsync(brought, player.MapId, player.CellId);
                break;

            case ".kick" when args.Length == 1 && Find(args[0]) is { } kicked:
                kicked.Connection.Close();
                break;

            case ".announce" when args.Length > 0:
                string announcement = string.Join(' ', args);
                foreach (var someone in Dofus2World.Online)
                    await someone.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 0, Parameters = [announcement] });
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
                await Say($"{Dofus2World.Online.Count()}");
                break;

            default:
                await Usage();
                break;
        }
    }

    private static Dofus2Player? Find(string name) =>
        Dofus2World.Online.FirstOrDefault(p => string.Equals(p.Character.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The 3.x catalogues are Spanish, English and French; Portuguese reads the Spanish one.</summary>
    private static string LanguageOf(Dofus2Player player) => player.Connection.Language switch
    {
        "en" => "en",
        "fr" => "fr",
        _ => "es",
    };

    /// <summary>".teleport 88212746 [cell]" or ".teleport [x,y]" (the world map's map at those coordinates).</summary>
    private static (long Map, int Cell)? TargetOf(string[] args)
    {
        string joined = string.Join("", args);
        if (joined.StartsWith('['))
        {
            var xy = joined.Trim('[', ']').Split(',');
            if (xy.Length != 2 || !int.TryParse(xy[0], out int x) || !int.TryParse(xy[1], out int y)) return null;
            return Positions().TryGetValue((x, y), out long found) ? (found, 300) : null;
        }
        if (args.Length == 0 || !long.TryParse(args[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long map)) return null;
        return (map, args.Length > 1 && int.TryParse(args[1], out int cell) ? cell : 300);
    }

    /// <summary>The outdoor maps of the world map by their coordinates (MapPositions.d2o).</summary>
    private static Dictionary<(int, int), long> Positions()
    {
        if (_positions is { } ready) return ready;
        var positions = new Dictionary<(int, int), long>();
        if (Dofus2Maps.FindClient() is { } client)
        {
            foreach (var p in D2oFile.Open(Path.Combine(client, "data", "common", "MapPositions.d2o")).ReadAll())
            {
                if (!Convert.ToBoolean(p.GetValueOrDefault("outdoor") ?? false) || Convert.ToInt32(p.GetValueOrDefault("worldMap") ?? 1) != 1) continue;
                positions.TryAdd((Convert.ToInt32(p["posX"]), Convert.ToInt32(p["posY"])), Convert.ToInt64(p["id"]));
            }
        }
        return _positions = positions;
    }
}
