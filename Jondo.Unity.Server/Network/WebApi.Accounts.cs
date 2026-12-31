using System.Text.Json;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Wakfu;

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
                        active = DatabaseManager.IsAccountActive(id),
                        ban = Sanctions.Of(id) is { } ban ? new { until = ban.UntilUtc } : null,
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
                case ["gift"]:
                    if (!GameOf(Only("POST", request)).IsWakfu) throw new Refusal(404, "game");
                    var gift = BodyOf(request);
                    int quantity = gift["quantity"] is { } many ? ValueOf<int>("quantity", many) : 1;
                    var sent = WakfuFrontend.SendGiftAsync(id, account.Login, gift["item"]?.ToString() ?? "", quantity, request.Query["language"] ?? "en").GetAwaiter().GetResult();
                    if (sent.Text == "GiftSeveral")
                        return new(409, JsonSerializer.Serialize(new { error = "several-items", items = sent.Items.Take(AccountsShown).Select(i => new { id = i.Id, name = i.Name }) }, Json));
                    if (sent.Text != "GiftSent") throw new Refusal(sent.Text == "GiftNoWorld" ? 409 : 400, sent.Text switch { "GiftNoWorld" => "not-running", "GiftNoItem" => "item", _ => "invalid" });
                    ActivityJournal.Current.Write("admin.web.gift", admin, details: new { account = id, game = "wakfu", item = sent.Items[0].Id, quantity });
                    return Ok(new { item = sent.Items[0].Id, name = sent.Items[0].Name, quantity });
                case ["logout-all"]:
                    Only("POST", request);
                    int ended = WebSessionStore.Current.CloseAll(id);
                    ActivityJournal.Current.Write("admin.web.logout", admin, details: new { account = id });
                    return Ok(new { closed = ended });
                case ["activate"]:
                    Only("POST", request);
                    DatabaseManager.SetAccountActive(id, true);
                    ActivityJournal.Current.Write("admin.web.activate", admin, details: new { account = id });
                    return Ok(new { ok = true });
                case ["deactivate"]:
                    Only("POST", request);
                    NotAnAdministrator(id);
                    DatabaseManager.SetAccountActive(id, false);
                    PutOut(id);
                    ActivityJournal.Current.Write("admin.web.deactivate", admin, details: new { account = id });
                    return Ok(new { ok = true });
                case ["ban"]:
                    Only("POST", request);
                    NotAnAdministrator(id);
                    // Under the nickname, for the game's ".unban", and never the login.
                    Sanctions.Add(id, account.Nickname, null, admin);
                    PutOut(id);
                    ActivityJournal.Current.Write("admin.banned", admin, details: new { account = id, name = account.Nickname, source = "web" });
                    return Ok(new { ok = true });
                case ["unban"]:
                    Only("POST", request);
                    if (Sanctions.Lift(id)) ActivityJournal.Current.Write("admin.unbanned", admin, details: new { account = id, source = "web" });
                    return Ok(new { ok = true });
                default: throw new Refusal(404, "route");
            }
        }
        catch (ShopException refused) { throw new Refusal(refused.StatusCode, refused.Code); }
    }

    /// <summary>As the game's ".ban": neither oneself nor another administrator is shut out.</summary>
    private static void NotAnAdministrator(long id)
    {
        if (Roles.AlMenos(DatabaseManager.GetAccountRole(id), Roles.Administrador)) throw new Refusal(409, "protected-account");
    }

    /// <summary>Ends what an account has open: the site, the launcher and every game.</summary>
    private static void PutOut(long id)
    {
        WebSessionStore.Current.CloseAll(id);
        ClientLaunchRegistry.EndLaunches(id);
        ClientLaunchRegistry.ForgetTokens(id);
        foreach (var session in SessionRegistry.All().Where(s => s.AccountId == id))
            try { session.Stream?.Dispose(); } catch { /* already gone */ }
        foreach (var player in Dofus2.Dofus2World.Online.Where(p => p.Connection.AccountId == id).ToList()) player.Connection.Close();
        WakfuFrontend.Disconnect(id);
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
                    active = a.Account.Active, banned = Sanctions.IsBanned(a.Account.Id),
                    online = characters.Any(c => SessionRegistry.FindByCharacter(c.Id) is { IsInWorld: true }),
                };
            }),
        });
    }
}
