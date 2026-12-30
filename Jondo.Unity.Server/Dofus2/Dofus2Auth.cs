using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.x login server. The client receives a salt and an RSA public key in HelloConnectMessage,
/// sends RSA(salt + password), then gets the server list and a ticket for the game server.
/// The 2.07 client takes whatever key it is sent (no signature check), so the server makes its own.
/// Accounts are the same ones the 3.x clients use.
/// </summary>
internal static partial class Dofus2Auth
{
    private const string Tag = "auth";
    private static readonly RSA Key = RSA.Create(1024);
    private static readonly ConcurrentDictionary<string, Ticket> Tickets = new();
    private static readonly ConcurrentDictionary<Dofus2Connection, string> Salts = new();
    /// <summary>Who gave its right password but has no nickname yet: its window is open.</summary>
    private static readonly ConcurrentDictionary<Dofus2Connection, (DatabaseManager.DbAccount Account, IdentificationMessage Message)> Waiting = new();
    private static readonly TimeSpan TicketLife = TimeSpan.FromMinutes(2);

    internal sealed record Ticket(long AccountId, string Login, string Nickname, DateTime Expires);

    /// <summary>Made on first use, so a test can pick the port before.</summary>
    public static Dofus2Listener Listener => _listener ??=
        new(Tag, Dofus2Settings.AuthPort, OnConnectAsync, HandleAsync, c => { Salts.TryRemove(c, out _); Waiting.TryRemove(c, out _); });

    private static Dofus2Listener? _listener;

    /// <summary>Takes a ticket out of the store: each one opens one game connection.</summary>
    public static Ticket? RedeemTicket(string ticket)
    {
        if (!Tickets.TryRemove(ticket, out var found)) return null;
        return found.Expires > DateTime.UtcNow ? found : null;
    }

    private static async Task OnConnectAsync(Dofus2Connection connection)
    {
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Salts[connection] = salt;
        var der = Key.ExportSubjectPublicKeyInfo();
        await connection.SendAsync(
            new ProtocolRequired { RequiredVersion = Dofus2Settings.ProtocolBuild, CurrentVersion = Dofus2Settings.ProtocolBuild },
            new HelloConnectMessage { Salt = salt, Key = der.Select(b => (int)(sbyte)b).ToList() });
    }

    private static Task HandleAsync(Dofus2Connection connection, NetworkMessage message) => message switch
    {
        IdentificationMessage identification => IdentifyAsync(connection, identification),
        ServerSelectionMessage selection => SelectServerAsync(connection, selection),
        NicknameChoiceRequestMessage choice => ChooseNicknameAsync(connection, choice.Nickname),
        AcquaintanceSearchMessage search => connection.SendAsync(
            Dofus2Social.Acquaintance(connection.AccountId, search.Nickname, Dofus2Settings.ServerId)),
        _ => Task.CompletedTask,
    };

    private static async Task IdentifyAsync(Dofus2Connection connection, IdentificationMessage message)
    {
        if (!Salts.TryGetValue(connection, out var salt))
        {
            await FailAsync(connection, IdentificationFailureReasonEnum.TIME_OUT);
            return;
        }
        if (RefusalOf(message) is { } refused)
        {
            await connection.SendAsync(refused);
            return;
        }
        if (message.UseCertificate)
        {
            // Ankama certificates are not used by this server.
            await FailAsync(connection, IdentificationFailureReasonEnum.WRONG_CREDENTIALS);
            return;
        }
        string password;
        try
        {
            var plain = Key.Decrypt(message.Credentials.Select(b => (byte)b).ToArray(), RSAEncryptionPadding.Pkcs1);
            var text = Encoding.UTF8.GetString(plain);
            if (!text.StartsWith(salt, StringComparison.Ordinal))
            {
                await FailAsync(connection, IdentificationFailureReasonEnum.WRONG_CREDENTIALS);
                return;
            }
            password = text[salt.Length..];
        }
        catch (CryptographicException)
        {
            await FailAsync(connection, IdentificationFailureReasonEnum.WRONG_CREDENTIALS);
            return;
        }

        DatabaseManager.DbAccount? account;
        if (message.UseLoginToken)
        {
            // The client started with -ticket=...: the launcher's token (or the harness's), never a password.
            long accountId = ClientLaunchRegistry.ResolveToken(password);
            account = accountId > 0 ? DatabaseManager.GetAccountById(accountId) : null;
            if (account is null)
            {
                Dofus2Log.Info(Tag, "login refused: unknown ticket");
                await FailAsync(connection, IdentificationFailureReasonEnum.WRONG_CREDENTIALS);
                return;
            }
            account.Role = DatabaseManager.GetAccountRole(account.Id);
        }
        else if (!DatabaseManager.ValidateAccountCredentials(message.Login, password, connection.RemoteIp,
                                                             out account, out var error) || account is null)
        {
            Dofus2Log.Info(Tag, $"login refused: {error}");
            await FailAsync(connection, IdentificationFailureReasonEnum.WRONG_CREDENTIALS);
            return;
        }

        if (BanOf(account.Id) is { } banned)
        {
            await connection.SendAsync(banned);
            return;
        }
        if (!DatabaseManager.IsAccountActive(account.Id))
        {
            Dofus2Log.Info(Tag, $"login refused: account {account.Id} is not active");
            await FailAsync(connection, IdentificationFailureReasonEnum.EMAIL_UNVALIDATED);
            return;
        }
        if (string.IsNullOrEmpty(account.Nickname))
        {
            Waiting[connection] = (account, message);
            await connection.SendAsync(new NicknameRegistrationMessage());
            return;
        }
        await AcceptAsync(connection, account, message);
    }

    private static async Task AcceptAsync(Dofus2Connection connection, DatabaseManager.DbAccount account, IdentificationMessage message)
    {
        connection.AccountId = account.Id;
        connection.AccountLogin = account.Login;
        connection.AccountNickname = account.Nickname;
        // «Change character» comes back with this token instead of the account's name and password.
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        ClientLaunchRegistry.RegisterToken(account.Id, token);
        await connection.SendAsync(
            new IdentificationSuccessWithLoginTokenMessage
            {
                Login = account.Login,
                Nickname = connection.AccountNickname,
                AccountId = (uint)account.Id,
                CommunityId = 0,
                HasRights = account.Role >= Jondo.Unity.Launcher.Roles.Moderador,
                LoginToken = token,
                SecretQuestion = "",
                SubscriptionEndDate = DateTimeOffset.UtcNow.AddYears(10).ToUnixTimeMilliseconds(),
                WasAlreadyConnected = Dofus2World.Online.Any(p => p.Connection.AccountId == account.Id),
                AccountCreation = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            },
            ServerList(account.Id));

        if (message.Autoconnect && message.ServerId == Dofus2Settings.ServerId)
            await SelectServerAsync(connection, new ServerSelectionMessage { ServerId = message.ServerId });
    }

    // «Automatic selection» only takes a server whose announced population is the one its own data gives it.
    private static uint _population;

    public static void Open(string clientFolder)
    {
        var row = D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Servers.d2o")).ReadAll()
            .FirstOrDefault(s => Convert.ToInt64(s["id"]) == Dofus2Settings.ServerId);
        _population = Convert.ToUInt32(row?.GetValueOrDefault("populationId") ?? 0);
    }

    internal static ServersListMessage ServerList(long accountId) => new() { Servers = [ServerOf(accountId, ServerStatusEnum.ONLINE)] };

    private static GameServerInformations ServerOf(long accountId, uint status) => new()
    {
        Id = Dofus2Settings.ServerId,
        Status = status,
        Completion = _population,
        IsSelectable = status == ServerStatusEnum.ONLINE,
        CharactersCount = (uint)Dofus2Roster.Of(accountId).Count,
        Date = 0,
    };

    private static async Task SelectServerAsync(Dofus2Connection connection, ServerSelectionMessage message)
    {
        if (connection.AccountId <= 0) return;
        if (message.ServerId != Dofus2Settings.ServerId)
        {
            await connection.SendAsync(new SelectedServerRefusedMessage
            {
                ServerId = message.ServerId, Error = 1, ServerStatus = ServerStatusEnum.OFFLINE,
            });
            return;
        }
        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        Tickets[ticket] = new Ticket(connection.AccountId, connection.AccountLogin, connection.AccountNickname,
                                     DateTime.UtcNow + TicketLife);
        await connection.SendAsync(new SelectedServerDataMessage
        {
            ServerId = message.ServerId,
            Address = connection.LocalIp,
            Port = (uint)Dofus2Settings.GamePort,
            CanCreateNewCharacter = true,
            Ticket = ticket,
        });
        connection.Close();
    }

    private static Task FailAsync(Dofus2Connection connection, uint reason) =>
        connection.SendAsync(new IdentificationFailedMessage { Reason = reason });
}
