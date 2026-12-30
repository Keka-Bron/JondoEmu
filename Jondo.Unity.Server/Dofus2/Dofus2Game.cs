using System.Text.RegularExpressions;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.x game server: ticket from the login server, character list, creation, deletion,
/// selection and entry into the world. The world itself (maps, actors on them, movement)
/// is in <see cref="Dofus2World"/>.
/// </summary>
internal static partial class Dofus2Game
{
    private const string Tag = "game";

    /// <summary>Made on first use, so a test can pick the port before.</summary>
    public static Dofus2Listener Listener => _listener ??=
        new(Tag, Dofus2Settings.GamePort, OnConnectAsync, HandleAsync, Dofus2World.Leave);

    private static Dofus2Listener? _listener;

    private static Task OnConnectAsync(Dofus2Connection connection) => connection.SendAsync(
        new ProtocolRequired { RequiredVersion = Dofus2Settings.ProtocolBuild, CurrentVersion = Dofus2Settings.ProtocolBuild },
        new HelloGameMessage());

    /// <summary>
    /// The 2012 client shows its lag hourglass when a message it sent gets nothing back within two seconds, so
    /// a request that needs no answer gets an empty one, as Ankama's servers did.
    /// </summary>
    internal static async Task HandleAsync(Dofus2Connection connection, NetworkMessage message)
    {
        long sent = connection.Sent;
        await DispatchAsync(connection, message);
        if (connection.Sent == sent) await connection.SendAsync(new BasicNoOperationMessage());
    }

    private static Task DispatchAsync(Dofus2Connection connection, NetworkMessage message)
    {
        if (message is AuthenticationTicketMessage ticket) return TicketAsync(connection, ticket);
        if (connection.AccountId <= 0) return Task.CompletedTask;
        // Once in the world the list of characters is behind it: choosing again would put a second copy of a bag in
        // play beside the one its map, its party and its trade still hold.
        if (connection.Player is not null && message is (CharacterCreationRequestMessage or CharacterDeletionRequestMessage
            or CharacterSelectionMessage or CharacterSelectedForceReadyMessage or StartupActionsObjetAttributionMessage))
        {
            Dofus2Log.Warn("game", $"{message.GetType().Name} from inside the world");
            return Task.CompletedTask;
        }
        return message switch
        {
            CharactersListRequestMessage => SendCharacterListAsync(connection),
            CharacterNameSuggestionRequestMessage => SuggestNameAsync(connection),
            CharacterCreationRequestMessage creation => CreateAsync(connection, creation),
            CharacterDeletionRequestMessage deletion => DeleteAsync(connection, deletion),
            CharacterFirstSelectionMessage first => FirstSelectAsync(connection, first),
            CharacterSelectionWithRecolorMessage recolored => RecolorAsync(connection, recolored),
            CharacterSelectionWithRenameMessage renamed => RenameAsync(connection, renamed),
            CharacterSelectionMessage selection => SelectAsync(connection, Dofus2Ids.CharacterOf(selection.Id)),
            CharacterSelectedForceReadyMessage => SelectAsync(connection, connection.ForcedCharacter),
            StartupActionsExecuteMessage => connection.SendAsync(Dofus2Gifts.List(connection.AccountId)),
            StartupActionsObjetAttributionMessage gift => AttributeAsync(connection, gift),
            BasicPingMessage ping when connection.Player is null => connection.SendAsync(new BasicPongMessage { Quiet = ping.Quiet }),
            _ => Dofus2World.HandleAsync(connection, message),
        };
    }

    private static async Task TicketAsync(Dofus2Connection connection, AuthenticationTicketMessage message)
    {
        var ticket = Dofus2Auth.RedeemTicket(message.Ticket);
        // Or the account was banned or deactivated since the ticket was given.
        if (ticket is null || ShutOut(ticket.AccountId))
        {
            await connection.SendAsync(new AuthenticationTicketRefusedMessage());
            connection.Close();
            return;
        }
        connection.AccountId = ticket.AccountId;
        connection.AccountLogin = ticket.Login;
        connection.AccountNickname = ticket.Nickname;
        if (message.Lang.Length > 0) connection.Language = message.Lang;
        await connection.SendAsync(
            new AuthenticationTicketAcceptedMessage(),
            new BasicTimeMessage
            {
                Timestamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                TimezoneOffset = (int)TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow).TotalMinutes,
            },
            // OptionalFeatures.d2o: 2 is «pvp.arena», which the banner needs to offer the Kolizeum.
            new ServerOptionalFeaturesMessage { Features = [2] },
            new AccountCapabilitiesMessage
            {
                AccountId = (int)ticket.AccountId,
                TutorialAvailable = true,
                BreedsVisible = Dofus2Settings.BreedMask,
                BreedsAvailable = Dofus2Settings.BreedMask,
                Status = 0,
            },
            new TrustStatusMessage { Trusted = true });
        await DropOthersAsync(connection);
    }

    private static bool ShutOut(long account) => Managers.Sanctions.IsBanned(account) || !DatabaseManager.IsAccountActive(account);

    /// <summary>The last one played first: after creating a character the client enters with the first of the list.</summary>
    internal static List<DbCharacter> Characters(Dofus2Connection connection) =>
        ConnectionProtocol.MostRecentFirst(Dofus2Roster.Of(connection.AccountId));

    private static Task SendCharacterListAsync(Dofus2Connection connection)
    {
        var characters = Characters(connection);
        if (Dofus2Remodel.ChangeSexes(characters)) characters = Characters(connection);
        // Somebody is still in a fight: the client goes straight back in with that one.
        if (characters.FirstOrDefault(c => Dofus2Fight.Awaits(c.Id)) is { } fighting)
        {
            connection.ForcedCharacter = fighting.Id;
            return connection.SendAsync(new CharacterSelectedForceMessage { Id = Dofus2Ids.Of(fighting.Id) });
        }
        // Only with something to give, and once: the client waits for a list that is not empty.
        bool gifts = !connection.GiftsOffered && characters.Count > 0 && Dofus2Gifts.Of(connection.AccountId).Count > 0;
        connection.GiftsOffered |= gifts;
        return connection.SendAsync(ListOf(characters, gifts));
    }

    private static Task AttributeAsync(Dofus2Connection connection, StartupActionsObjetAttributionMessage gift)
    {
        long characterId = gift.CharacterId == 0 ? 0 : Dofus2Ids.CharacterOf((int)gift.CharacterId);
        return Dofus2Gifts.AttributeAsync(connection, (int)gift.ActionId, characterId, Characters(connection).Any(c => c.Id == characterId));
    }

    public static CharacterBaseInformations BaseInformations(DbCharacter character) => new()
    {
        Id = (uint)Dofus2Ids.Of(character.Id),
        Level = (uint)Math.Max(1, character.Level),
        Name = character.Name,
        EntityLook = Dofus2Looks.Character(character.Breed, character.Sex == 1, character.Colors),
        Breed = character.Breed,
        Sex = character.Sex == 1,
    };

    private static readonly string[] Syllables =
        ["ka", "ro", "mi", "lu", "ta", "ze", "no", "vi", "sa", "pe", "dra", "gon", "bel", "tor", "fi", "ra"];

    private static Task SuggestNameAsync(Dofus2Connection connection)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var parts = Enumerable.Range(0, Random.Shared.Next(2, 4)).Select(_ => Syllables[Random.Shared.Next(Syllables.Length)]);
            var name = string.Concat(parts);
            name = char.ToUpperInvariant(name[0]) + name[1..];
            if (!Dofus2Roster.NameTaken(name))
                return connection.SendAsync(new CharacterNameSuggestionSuccessMessage { Suggestion = name });
        }
        return connection.SendAsync(new CharacterNameSuggestionFailureMessage { Reason = 1 });
    }

    [GeneratedRegex("^[A-Z][a-z]{2,19}(-[A-Z]?[a-z]{2,19})?$")]
    private static partial Regex NameShape();

    private static async Task CreateAsync(Dofus2Connection connection, CharacterCreationRequestMessage message)
    {
        uint Result()
        {
            if (message.Breed < 1 || message.Breed > 14) return CharacterCreationResultEnum.ERR_NOT_ALLOWED;
            if (!NameShape().IsMatch(message.Name)) return CharacterCreationResultEnum.ERR_INVALID_NAME;
            if (Dofus2Roster.NameTaken(message.Name)) return CharacterCreationResultEnum.ERR_NAME_ALREADY_EXISTS;
            if (Characters(connection).Count >= Dofus2Rules.Current.CharactersPerAccount) return CharacterCreationResultEnum.ERR_TOO_MANY_CHARACTERS;
            return CharacterCreationResultEnum.OK;
        }

        var result = Result();
        if (result == CharacterCreationResultEnum.OK)
        {
            var colors = Colors(message.Colors);
            var start = Dofus2World.StartPosition;
            long id = Dofus2Roster.Create(connection.AccountId, message.Name, message.Breed, message.Sex ? 1 : 0, colors, start);
            if (id == 0) result = CharacterCreationResultEnum.ERR_NO_REASON;
            else if (!connection.Simulated) Endow(connection, id);
        }
        await connection.SendAsync(new CharacterCreationResultMessage { Result = result });
        if (result == CharacterCreationResultEnum.OK) await SendCharacterListAsync(connection);
    }

    /// <summary>What the operator gives to every new character.</summary>
    private static void Endow(Dofus2Connection connection, long id)
    {
        var rules = Dofus2Rules.Current;
        if (rules.StartingLevel > 1) Dofus2Roster.SetLevel(id, rules.StartingLevel);
        if (rules.StartingKamas <= 0 || Characters(connection).FirstOrDefault(c => c.Id == id) is not { } made) return;
        var progress = Dofus2Progress.Of(made);
        progress.Kamas = rules.StartingKamas;
        progress.Save();
    }

    private static async Task DeleteAsync(Dofus2Connection connection, CharacterDeletionRequestMessage message)
    {
        long characterId = Dofus2Ids.CharacterOf(message.CharacterId);
        if (!Characters(connection).Any(c => c.Id == characterId))
        {
            await connection.SendAsync(new CharacterDeletionErrorMessage { Reason = CharacterDeletionErrorEnum.DEL_ERR_NO_REASON });
            return;
        }
        Dofus2Roster.Delete(characterId, connection.AccountId);
        await Dofus2Guilds.CharacterDeletedAsync(characterId);
        await SendCharacterListAsync(connection);
    }

    /// <summary>One character comes into the world at a time, so that an account never has two there.</summary>
    private static readonly object Choosing = new();

    private static async Task SelectAsync(Dofus2Connection connection, long characterId)
    {
        // Banned or deactivated at the character list, where nothing else puts him out (Dofus2World.Online).
        if (ShutOut(connection.AccountId))
        {
            connection.Close();
            return;
        }
        var character = Characters(connection).FirstOrDefault(c => c.Id == characterId);
        if (character is null)
        {
            await connection.SendAsync(new CharacterSelectedErrorMessage());
            return;
        }
        // Two clients of the account may have come to the list at the same time.
        bool chosen = false;
        for (int turn = 1; !chosen; turn++)
        {
            if (await EndOthersAsync(connection)) character = Characters(connection).FirstOrDefault(c => c.Id == characterId) ?? character;
            lock (Choosing)
            {
                if (Dofus2World.Online.Any(p => p.Connection.AccountId == connection.AccountId && p.Connection != connection) && turn < 3) continue;
                connection.CharacterId = character.Id;
                Dofus2Roster.Entered(character.Id);
                connection.Player = Dofus2World.Load(connection, character);
                chosen = true;
            }
        }
        await connection.SendAsync(new CharacterSelectedSuccessMessage { Infos = BaseInformations(character) });
        await Dofus2World.SendCharacterStateAsync(connection);
    }
}
