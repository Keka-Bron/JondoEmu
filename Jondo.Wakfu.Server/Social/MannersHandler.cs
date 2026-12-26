using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>Small things that players do and ask: throwing dice, turning round, how long they have played and who somebody is.</summary>
public sealed class MannersHandler(IWakfuCharacters characters, Population population, TimeProvider clock)
{
    /// <summary>The most the client itself lets one throw.</summary>
    private const int MostDice = 100, MostSides = 1000, Directions = 8;

    private readonly ConcurrentDictionary<WakfuConnection, (long Character, DateTimeOffset Since)> _playing = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["DiceRequest"] = (client, body) => ThrowAsync(client, body.Byte(), body.Short());
        handlers["TurnRequest"] = (client, body) => TurnAsync(client, body.Byte());
        handlers["PlayedTimeRequest"] = (client, _) => client.Character is not { } character ? Task.CompletedTask
            : client.SendAsync(new PlayedTime(characters.Played(character.Id) + SinceThen(client)));
        handlers["WhoIsRequest"] = (client, body) =>
        {
            string name = body.ShortText();
            return client.SendAsync(new WhoIsResult(name, population.Named(name)?.Character?.Name));
        };
    }

    private TimeSpan SinceThen(WakfuConnection client) => _playing.TryGetValue(client, out var playing) ? clock.GetUtcNow() - playing.Since : TimeSpan.Zero;

    public Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is { } character && !(_playing.TryGetValue(client, out var before) && before.Character == character.Id))
        {
            Leave(client);
            _playing[client] = (character.Id, clock.GetUtcNow());
        }

        return Task.CompletedTask;
    }

    /// <summary>Keeps how long somebody has played, now that it goes.</summary>
    public void Leave(WakfuConnection client)
    {
        TimeSpan more = SinceThen(client);
        if (_playing.TryRemove(client, out var playing))
            characters.Play(playing.Character, more);
    }

    private async Task ThrowAsync(WakfuConnection client, int dice, int sides)
    {
        if (client.Character is not { } character || dice is < 1 or > MostDice || sides is < 1 or > MostSides)
            return;
        var thrown = new DiceThrown(character.Name, sides, [.. Enumerable.Range(0, dice).Select(_ => Random.Shared.Next(sides) + 1)]);
        await Population.TellAsync(population.Around(client).Select(each => (each, (IToClient)thrown)));
    }

    private async Task TurnAsync(WakfuConnection client, int direction)
    {
        if (client.Character is not { } character || direction is < 0 or >= Directions)
            return;
        client.Character = character with { Direction = direction };
        await population.TellAroundAsync(client, new ActorTurns(character.Id, direction));
    }
}
