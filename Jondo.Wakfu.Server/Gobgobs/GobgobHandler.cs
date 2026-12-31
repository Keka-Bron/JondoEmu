using System.Collections.Concurrent;
using Jondo.Unity.Core;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server.Gobgobs;

/// <summary>The window of the Gobgob: naming its creatures, choosing the one to call and letting them go.</summary>
public sealed class GobgobHandler(IWakfuGobgobs store, IWakfuCharacters characters, Action<string> log)
{
    public const int Osamodas = 2;

    /// <summary>Ours: the window has no limit of its own.</summary>
    private const int LongestName = 50;

    /// <summary>One for each character, the same for its window and for its fights.</summary>
    private readonly ConcurrentDictionary<long, Gobgob> _all = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["GobgobNameRequest"] = (client, body) =>
        {
            GobgobNameRequest asked = GobgobNameRequest.Read(body);
            string name = asked.Name.Trim();
            return Change(client, asked.CharacterId, asked.Place, gobgob => name.Length is > 0 and <= LongestName && NameLetters.IsOneAlphabet(name) && !name.Any(char.IsControl)
                && (asked.ByPlayer || gobgob.At(asked.Place)?.Name == "") && gobgob.Rename(asked.Place, name));
        };
        handlers["GobgobChooseRequest"] = (client, body) =>
        {
            GobgobChooseRequest asked = GobgobChooseRequest.Read(body);
            return Change(client, asked.CharacterId, asked.Place, gobgob => gobgob.Choose(asked.Place));
        };
        handlers["GobgobReleaseRequest"] = (client, body) =>
        {
            GobgobReleaseRequest asked = GobgobReleaseRequest.Read(body);
            return Change(client, asked.CharacterId, asked.Place, gobgob => gobgob.Release(asked.Place));
        };
    }

    /// <summary>The Gobgob of a character; no other breed has one.</summary>
    public Gobgob? Of(WakfuCharacter character) => character.Breed == Osamodas ? _all.GetOrAdd(character.Id, store.Of) : null;

    /// <summary>Out of a fight every creature is ready again.</summary>
    public async Task RestAsync(WakfuConnection client)
    {
        if (client.Character is { } character && Of(character) is not null)
            await client.SendAsync(new GobgobUpdate(character.Id, [.. Enumerable.Repeat((true, GobgobUpdate.Nobody), Gobgob.Places)]));
    }

    /// <summary>The client has already changed its own and waits for no answer.</summary>
    private Task Change(WakfuConnection client, long id, int place, Func<Gobgob, bool> change)
    {
        if (client.Character is not { } playing)
            return Task.CompletedTask;
        WakfuCharacter? whose = id == playing.Id ? playing : characters.Of(playing.AccountId).FirstOrDefault(each => each.Id == id); // it may be of one of its heroes
        if (whose is null || Of(whose) is not { } gobgob || !change(gobgob))
            log($"character {playing.Id} cannot change the creature {place} of the Gobgob of {id}");
        return Task.CompletedTask;
    }
}
