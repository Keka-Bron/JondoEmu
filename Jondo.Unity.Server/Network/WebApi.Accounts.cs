using System.Text.RegularExpressions;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

/// <summary>The accounts of the server, for an administrator: finding one and changing it for its owner.</summary>
internal static partial class WebApi
{
    private const int AccountsShown = 100;

    /// <summary>The accounts the server makes for its simulated players.</summary>
    [GeneratedRegex(@"^jondobot(207)?-\d{3,}$")]
    private static partial Regex BotLogin();

    private static Reply Accounts(Request request, string[] rest, long admin)
    {
        if (rest.Length == 0) return AccountList(Only("GET", request));
        if (!long.TryParse(rest[0], out long id) || DatabaseManager.GetAccountById(id) is not { } account) throw new Refusal(404, "account");
        try
        {
            switch (rest[1..])
            {
                case []:
                    Only("GET", request);
                    return Ok(new
                    {
                        account = DetailsOf(account), id, role = DatabaseManager.GetAccountRole(id),
                        characters = DatabaseManager.GetCharactersByAccountId(id).Select(Summary),
                    });
                case ["password"]:
                    string password = Text(BodyOf(Only("POST", request)), "password").Trim();
                    // Their own goes through account/password, which asks for the current one: a session left open is not enough.
                    if (id == admin) throw new Refusal(409, "own-account");
                    if (!DatabaseManager.ValidPassword(password)) throw new Refusal(400, "password-length");
                    int closed = ReplacePassword(id, password, keep: null);
                    ActivityJournal.Current.Write("admin.web.password", admin, details: new { account = id });
                    return Ok(new { ok = true, closed });
                case ["nickname"]:
                    var identity = AccountServicesStore.Live.Rename(id, Text(BodyOf(Only("POST", request)), "nickname"));
                    ActivityJournal.Current.Write("admin.web.nickname", admin, details: new { account = id, nickname = identity.Nickname });
                    return Ok(new { nickname = identity.Nickname, tag = identity.Tag });
                case ["logout-all"]:
                    Only("POST", request);
                    int ended = WebSessionStore.Current.CloseAll(id);
                    ActivityJournal.Current.Write("admin.web.logout", admin, details: new { account = id });
                    return Ok(new { closed = ended });
                default: throw new Refusal(404, "route");
            }
        }
        catch (ShopException refused) { throw new Refusal(refused.StatusCode, refused.Code); }
    }

    /// <summary>The first hundred by login, or those whose login, nickname or character's name holds <c>search</c>.</summary>
    private static Reply AccountList(Request request)
    {
        string search = (request.Query["search"] ?? "").Trim();
        var names = AccountPublicIdentity.All();
        var owners = search.Length == 0 ? [] : DatabaseManager.AccountsWithCharacterNamed(search);
        bool Holds(string text) => text.Contains(search, StringComparison.OrdinalIgnoreCase);

        var found = DatabaseManager.AllAccounts().Where(a => !BotLogin().IsMatch(a.Login))
            .Select(a => (Account: a, Nickname: names.GetValueOrDefault(a.Id)?.Nickname ?? a.Nickname))
            .Where(a => search.Length == 0 || Holds(a.Account.Login) || Holds(a.Nickname) || owners.Contains(a.Account.Id)).ToList();
        return Ok(new
        {
            total = found.Count,
            accounts = found.Take(AccountsShown).Select(a =>
            {
                var characters = DatabaseManager.GetCharactersByAccountId(a.Account.Id);
                return new
                {
                    id = a.Account.Id, login = a.Account.Login, nickname = a.Nickname, role = a.Account.Role, characters = characters.Count,
                    online = characters.Any(c => SessionRegistry.FindByCharacter(c.Id) is { IsInWorld: true }),
                };
            }),
        });
    }
}
