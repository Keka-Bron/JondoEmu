using System.Globalization;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>What the staff writes in the chat with a dot before: <c>.goto WORLD [X Y]</c>,
/// <c>.item ID [N]</c>, <c>.kamas N</c>, <c>.strength N</c>, <c>.battle [KIND]</c>.</summary>
public sealed class StaffCommands(WorldEntry worlds, WalkHandler walks, ItemHandler items, Action<string> log)
{
    /// <summary>Begins a battle for the territory where somebody is.</summary>
    public Func<WakfuConnection, BattleKind?, bool> Battle { get; set; } = (_, _) => false;

    private const string ServerName = "Jondo";

    /// <summary>False when it is not a command, or not of somebody who may give them: then it is said as any other text.</summary>
    public async Task<bool> RunAsync(WakfuConnection client, string text)
    {
        if (client.Account is not { Staff: true } || client.Character is not { } character || !text.StartsWith('.'))
            return false;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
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
