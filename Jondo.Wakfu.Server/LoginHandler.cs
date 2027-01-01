using System.Security.Cryptography;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server;

/// <summary>
/// The way in: key, credentials, server list, and the ticket that opens the world. The client closes the link after
/// the ticket and opens another one, where it asks for a key again and shows the ticket.
/// </summary>
public sealed class LoginHandler(
    WakfuSettings settings, IWakfuAccounts accounts, IWakfuCharacters characters, CharacterHandler choice,
    LoginKey key, WorldTickets tickets, Action<string> log)
{
    /// <summary>Whether somebody of the staff has asked for the client's own tools for this time.</summary>
    internal Func<long, bool> Moderates { get; init; } = _ => false;

    /// <summary>Whether there is a world to come into.</summary>
    internal Func<bool> IsOpen { get; init; } = () => true;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ClientVersion"] = VersionAsync;
        handlers["PublicKeyRequest"] = KeyAsync;
        handlers["PasswordLogin"] = PasswordAsync;
        handlers["TokenLogin"] = TokenAsync;
        handlers["ServerListRequest"] = ServersAsync;
        handlers["WorldTokenRequest"] = TicketAsync;
        handlers["WorldLogin"] = WorldAsync;
        handlers["ServerPingRequest"] = PingAsync;
        handlers["HaapiApiKeyRequest"] = (client, _) =>
        {
            if (!settings.HasShop || client.Account is not { IsSimulated: false } || !client.InWorld)
                return Task.CompletedTask;
            long expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeMilliseconds();
            return client.SendAsync(new CatalogSession(expires, settings.Store?.Issue(client, expires) ?? "jondo-catalog-preview"));
        };
        if (settings.Store is { } shop)
            handlers["StonePurchase"] = (client, body) => settings.HasShop && body.Left == 16 ? shop.BuyAsync(client, body.Long(), body.Long()) : Task.CompletedTask;
        handlers["KeepAlive"] = (_, _) => Task.CompletedTask;
    }

    private Task VersionAsync(WakfuConnection client, WireReader body)
    {
        client.Version = ClientVersion.Read(body);
        return Task.CompletedTask;
    }

    private static Task PingAsync(WakfuConnection client, WireReader body)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return client.SendAsync(new PingResult(ServerPingRequest.Read(body), now, now));
    }

    private Task KeyAsync(WakfuConnection client, WireReader body)
    {
        client.Salt = BitConverter.ToInt64(RandomNumberGenerator.GetBytes(8));
        return client.SendAsync(new ServerPublicKey(client.Salt, key.Public));
    }

    private Task PasswordAsync(WakfuConnection client, WireReader body)
    {
        PasswordLogin login = PasswordLogin.Read(key.Open(body));
        return AnswerAsync(client, login.Salt, () => accounts.ByPassword(login.Login, login.Password, client.RemoteIp));
    }

    private Task TokenAsync(WakfuConnection client, WireReader body)
    {
        TokenLogin login = TokenLogin.Read(key.Open(body));
        return AnswerAsync(client, login.Salt, () => accounts.ByLauncherToken(login.Token, client.RemoteIp));
    }

    private Task AnswerAsync(WakfuConnection client, long salt, Func<LoginAnswer> ask)
    {
        if (!IsOpen())
        {
            client.Salt = 0;
            log("login refused: the worlds of the client have not been read");
            return client.SendAsync(new DispatchLoginResult(LoginCode.Maintenance, null));
        }

        LoginAnswer answer = salt == client.Salt ? ask() : new LoginAnswer(LoginCode.WrongCredentials, null);
        client.Salt = 0;
        client.Account = answer.Account;
        if (answer.Account is not { } account)
        {
            log($"login refused with code {answer.Code}");
            return client.SendAsync(new DispatchLoginResult(answer.Code, null));
        }

        log($"account {account.Id} signed in");
        return client.SendAsync(new DispatchLoginResult(
            LoginCode.Accepted,
            new DispatchAccount(account.Id, account.Id, (int)settings.Community, account.Nickname)));
    }

    private async Task ServersAsync(WakfuConnection client, WireReader body)
    {
        if (client.Account is not { } account)
            return;

        var server = new GameServer(
            settings.ServerId, settings.ServerName, settings.Community, client.LocalIp, [settings.Port]) { Picture = settings.ServerId };
        var world = new WorldInfo(settings.ServerId, client.Version?.ToBytes() ?? [], WorldRules);
        await client.SendAsync(new ServerList([server], [world]));
        await client.SendAsync(new CharacterCounts(
            new Dictionary<int, int> { [settings.ServerId] = characters.Of(account.Id).Count }));
    }

    private Task TicketAsync(WakfuConnection client, WireReader body)
    {
        if (client.Account is not { } account)
            return Task.CompletedTask;

        WorldTokenRequest request = WorldTokenRequest.Read(body);
        return client.SendAsync(request.ServerId == settings.ServerId
            ? new WorldTokenResult(LoginCode.Accepted, tickets.Issue(account))
            : new WorldTokenResult(LoginCode.WrongCredentials, ""));
    }

    private async Task WorldAsync(WakfuConnection client, WireReader body)
    {
        WorldLogin login = WorldLogin.Read(body);
        if (!IsOpen())
        {
            log("world login refused: the worlds of the client have not been read");
            await client.SendAsync(new WorldLoginResult(LoginCode.Maintenance, null));
            return;
        }

        if (tickets.Redeem(login.Token) is not { } account)
        {
            log("world login refused: no such ticket");
            await client.SendAsync(new WorldLoginResult(LoginCode.WrongCredentials, null));
            return;
        }

        var benefits = settings.HasShop && !account.IsSimulated ? settings.Store?.Benefits(account.Id) ?? default : default;
        client.Account = account;
        client.InWorld = true;
        client.Moderates = account is { Staff: true, IsSimulated: false } && Moderates(account.Id);
        log($"account {account.Id} came in");
        client.GoBy(WorldEntry.ClockOf(settings.Rules().Calendar, choice.Clock.GetUtcNow()));     // until when it has a booster goes before its clock
        await client.SendAsync(new WorldLoginResult(
            LoginCode.Accepted,
            new WorldAccount(account.Id, account.Login, account.Nickname, (int)settings.Community) { Staff = client.Moderates, SubscriptionEnd = benefits.Until }));
        await client.SendAsync(new WorldSelectionResult(LoginCode.Accepted));
        await choice.SendListAsync(client, account);
    }

    /// <summary>What the world tells the client about itself; everything left out keeps the client's own default.</summary>
    private static readonly IReadOnlyDictionary<WorldProperty, string> WorldRules =
        new Dictionary<WorldProperty, string>();
}
