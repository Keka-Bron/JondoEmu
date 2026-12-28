using System.Globalization;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>What the staff writes in the chat with a dot before: <c>.goto WORLD [X Y]</c>,
/// <c>.item ID [N]</c>, <c>.kamas N</c>, <c>.strength N</c>, <c>.battle [KIND]</c>, <c>.moderation</c>.</summary>
public sealed class StaffCommands(WorldEntry worlds, WalkHandler walks, ItemHandler items, Action<string> log, Population population, Looks.LooksHandler looks)
{
    /// <summary>Begins a battle for the territory where somebody is.</summary>
    public Func<WakfuConnection, BattleKind?, bool> Battle { get; set; } = (_, _) => false;

    internal Func<WakfuConnection, bool> Fighting { get; init; } = _ => false;

    /// <summary>The accounts that will have the client's own tools for the staff the next time they come in.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, byte> _moderating = new();

    /// <summary>Whether an account has asked for them, which is good for one time only.</summary>
    internal bool TakesTools(long account) => _moderating.TryRemove(account, out _);

    // The moderation menu requests a panel operation, never a line of executable chat.
    internal async Task PanelAsync(WakfuConnection client, WireReader body)
    {
        if (!client.Moderates || client.Character is not { } actor || body.Left < 4)
            return;
        short command = body.Short();
        if (body.Short() != body.Left)
            return;
        WireWriter result = new();
        if (command == OnPlayer)
        {
            // Its other buttons ask for more than this server lets the staff do.
            if (body.Left < 4 || body.Short() != GoTo || body.Short() is var size && size != body.Left)
                return;
            if (population.Named(System.Text.Encoding.UTF8.GetString(body.Rest())) is { Character: { } selected } there && MayJoin(client, there))
            {
                log($"staff: {actor.Id} joined {selected.Id}");
                await worlds.TravelAsync(client, selected.Place);
            }
            return;
        }
        if (command == 393 && body.Left >= 4 && body.Byte() is var scope && scope <= 1 && body.Byte() == 0)
        {
            int length = body.Short();
            if (length != body.Left || length is < 1 or > 128)
                return;
            string name = System.Text.Encoding.UTF8.GetString(body.Rest());
            var target = population.Named(name);
            if (target?.Character is { } player && target.Account is { } account)
            {
                log($"staff: {actor.Id} inspected {player.Id}");
                Place at = player.Place;
                byte[] info = new ProtoWriter().Text(1, player.Name).Number(2, account.Id).Number(3, player.Id)
                    .Flag(4, true).Text(5, account.Nickname).Number(7, player.Breed)
                    .Number(8, Data.Experience.LevelAt(player.Experience)).Number(10, at.X).Number(11, at.Y)
                    .Number(12, at.Altitude).Number(13, at.World).Text(14, ServerName).ToArray();
                result.Short(1).Short(0).Byte(scope).Short(info.Length).Raw(info);
            }
            else
                result.Short(0);
        }
        else if (command == 1 && body.Left == 0)
            result.Text($"{actor.Place.World} ({actor.Place.X}, {actor.Place.Y})");
        else if (command == 274 && body.Left == 0)
        {
            var moderators = population.Everybody().Where(c => c.Account is { Staff: true, IsSimulated: false })
                .Select(c => c.Character?.Name).OfType<string>().ToArray();
            result.Int(moderators.Length);
            foreach (var moderator in moderators)
                result.Text(moderator);
        }
        else
            return;
        await client.SendAsync(new ModeratorResult(command, result.ToArray()));
    }

    /// <summary>What the panel does to the player it shows, by its name, and which of those things is to go where it is.</summary>
    private const short OnPlayer = 190, GoTo = 196;

    private bool MayJoin(WakfuConnection client, WakfuConnection there) =>
        there != client && there.Character?.Place is { Copy: 0 } && !client.Changes && !Fighting(client);

    private const string ServerName = "Jondo";

    /// <summary>False when it is not a command, or not of somebody who may give them: then it is said as any other text.</summary>
    public async Task<bool> RunAsync(WakfuConnection client, string text)
    {
        if (client.Account is not { Staff: true, IsSimulated: false } || client.Character is not { } character || !text.StartsWith('.'))
            return false;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words is [".moderation"])
        {
            // Its client only hears of what it may do when it comes in.
            bool on = !client.Moderates && _moderating.TryAdd(client.Account.Id, 0);
            if (!on)
                _moderating.TryRemove(client.Account.Id, out _);
            log($"staff: {character.Id} moderation {on}");
            await SayAsync(client, Texts.Moderation(client.Language, on));
            return true;
        }

        if (words is [".lion"])
        {
            await looks.SetModeratorAsync(client, client.ModeratorId != character.Id);
            return true;
        }

        if (words is [".whois" or ".join" or ".kick", var name])
        {
            var target = population.Named(name);
            if (target?.Character is not { } other || target.Account is not { } account)
            {
                await SayAsync(client, Texts.NoPlayer(client.Language));
                return true;
            }
            log($"staff: {character.Id} {words[0]} {other.Id}");
            if (words[0] == ".whois")
                await SayAsync(client, $"{other.Name} #{other.Id} · {Data.Experience.LevelAt(other.Experience)} · {other.Place.World} ({other.Place.X}, {other.Place.Y})");
            else if (words[0] == ".kick" && !account.Staff && !account.IsSimulated && target != client)
                target.HangUp();
            else if (words[0] == ".join" && MayJoin(client, target))
                await worlds.TravelAsync(client, other.Place);
            else
                await SayAsync(client, Texts.StaffUsage(client.Language));
            return true;
        }

        int[] numbers = [.. words.Skip(1).Select(word => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : 0)];
        if (words[0] == ".item" && numbers.Length is 1 or 2)
        {
            log($"staff: character {character.Id} gets item {numbers[0]}");
            await items.GiveAsync(client, numbers[0], numbers.ElementAtOrDefault(1) is > 0 and var many ? many : 1);
            return true;
        }

        if (words[0] == ".kamas" && numbers.Length == 1)
        {
            await items.PayAsync(client, numbers[0]);
            return true;
        }

        if (words[0] == ".strength" && numbers.Length == 1)
        {
            log($"staff: character {character.Id} strikes {numbers[0]} for each 100");
            client.Strength = Math.Clamp(numbers[0], 1, 1_000_000);
            return true;
        }

        if (words[0] == ".battle" && Battle(client, numbers.Length == 1 ? (BattleKind)numbers[0] : null))
            return true;

        if (words[0] != ".goto" || words.Length is not (2 or 4))
        {
            await SayAsync(client, Texts.StaffUsage(client.Language));
            return true;
        }

        if (!words.Skip(1).All(word => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            || await Task.Run(() => PlaceOf([.. words.Skip(1).Select(int.Parse)])) is not { } place)
        {
            await SayAsync(client, Texts.NoGround(client.Language));
            return true;
        }

        if (place.World == character.Place.World)
            place = place with { Copy = character.Place.Copy };
        log($"staff: character {character.Id} goes to {place}");
        await worlds.TravelAsync(client, place);
        return true;
    }

    /// <summary>The nearest place to stand to what was asked; without a cell, around the middle of the world.</summary>
    private Place? PlaceOf(int[] asked)
    {
        if (walks.Maps is not { } maps || !maps.Exists(asked[0]))
            return null;
        (int x, int y) = asked.Length == 3 ? (asked[1], asked[2]) : maps.MiddleOf(asked[0]);
        return maps.Nearest(asked[0], x, y);
    }

    /// <summary>A line of the server's own in the chat of one player.</summary>
    internal static Task SayAsync(WakfuConnection client, string text) =>
        client.SendAsync(new VicinityChat(new Speaker(0, ServerName, 0, 0), text));
}
