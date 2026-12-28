using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>The chat: near, private, and the channels everybody in the server shares.</summary>
public sealed class ChatHandler(Population population, StaffCommands staff)
{
    internal Func<WakfuConnection, string, Task<bool>>? Recruit { get; init; }

    /// <summary>What any player writes with a dot before; false, and it is said, when it is none of these.</summary>
    internal Func<WakfuConnection, string, Task<bool>>? Command { get; init; }

    private const int LongestText = 500;

    /// <summary>Those of the side of a player in the battle it is in.</summary>
    public Func<WakfuConnection, IReadOnlyList<WakfuConnection>> SideOf { get; init; } = _ => [];

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ModeratorRequest"] = staff.PanelAsync;
        handlers["SpokenLanguagesRequest"] = LanguagesAsync;
        handlers["VicinityChatRequest"] = NearAsync;
        handlers["TradeChatRequest"] = (client, body) =>
            SayAsync(client, ChatRequest.Read(body), (from, text) => new TradeChat(from, text), population.Everybody());
        handlers["CommunityChatRequest"] = (client, body) =>
        {
            (byte language, string said) = ChatRequest.ReadWithLanguage(body);
            return SayAsync(client, said, (from, text) => new CommunityChat(from, text, language), population.Everybody());
        };
        handlers["RecruitmentChatRequest"] = (client, body) =>
        {
            (byte language, string said) = ChatRequest.ReadWithLanguage(body);
            return SayAsync(client, said, (from, text) => new RecruitmentChat(from, text, language), population.Everybody());
        };
        handlers["PoliticsChatRequest"] = (client, body) =>
        {
            body.Bool();                                 // whether it goes to the allies too, whom the nations of here tell by themselves
            return SayAsync(client, ChatRequest.Read(body), (from, text) => new PoliticsChat(from, text),
                [.. population.Everybody().Where(each => client.Character is { Nation: not 0 } own && each.Character?.Nation == own.Nation)]);
        };
        handlers["BattleChatRequest"] = (client, body) => SayAsync(client, ChatRequest.Read(body), (from, text) => new BattleChat(from, text), SideOf(client));
        // Away, busy and the channels it listens to: the client itself does what that means.
        handlers["AwayRequest"] = handlers["DoNotDisturbRequest"] = handlers["ChatChannelsRequest"] = (_, _) => Task.CompletedTask;
        handlers["PrivateChatRequest"] = WhisperAsync;
    }

    private static Task LanguagesAsync(WakfuConnection client, WireReader body)
    {
        client.Spoken = SpokenLanguages.Read(body);
        return Task.CompletedTask;
    }

    private async Task NearAsync(WakfuConnection client, WireReader body)
    {
        string said = ChatRequest.Read(body);
        if ((Recruit is null || !await Recruit(client, said)) && (Command is null || !await Command(client, said)) && !await staff.RunAsync(client, said))
            await SayAsync(client, said, (from, text) => new VicinityChat(from, text), population.Around(client));
    }

    private async Task WhisperAsync(WakfuConnection client, WireReader body)
    {
        (string name, string said) = ChatRequest.ReadPrivate(body);
        if (population.Named(name) is not { Character: { } listener } to)
        {
            await client.SendAsync(new WhoIsResult(name, null));
            return;
        }

        await SayAsync(client, said, (from, text) => new PrivateChat(from, text, listener.Name, listener.AccountId),
            to == client ? [client] : [client, to]);
    }

    internal static Task SayAsync(
        WakfuConnection client, string said, Func<Speaker, string, IToClient> line, IReadOnlyList<WakfuConnection> listeners)
    {
        string text = said.Trim();
        if (client.Character is not { } character || text.Length is 0 or > LongestText)
            return Task.CompletedTask;
        var from = new Speaker(character.AccountId, character.Name, client.Spoken.Languages, client.Spoken.Community);
        IToClient what = line(from, text);
        return Population.TellAsync(listeners.Where(listener => !listener.Ignored.Contains(character.AccountId)).Select(listener => (listener, what)));
    }
}
