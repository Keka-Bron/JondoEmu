using System.Globalization;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>What the staff writes in the chat with a dot before: <c>.goto WORLD [X Y]</c>.</summary>
public sealed class StaffCommands(WorldEntry worlds, WalkHandler walks, Action<string> log)
{
    private const string ServerName = "Jondo";

    /// <summary>False when it is not a command, or not of somebody who may give them: then it is said as any other text.</summary>
    public async Task<bool> RunAsync(WakfuConnection client, string text)
    {
        if (client.Account is not { Staff: true } || client.Character is not { } character || !text.StartsWith('.'))
            return false;

        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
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
