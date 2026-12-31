using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Dofus2;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;
using Change = Jondo.Unity.Server.Dofus2.Dofus2CharacterChanges.Change;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What the 2.07 client is told before it is in the world. They check nothing without a 2.07 client.</summary>
[Collection(Dofus2MsgsCollection.Name)]
public sealed class Dofus2MsgsLoginTests(ITestOutputHelper output)
{
    private async Task<bool> ReadyAsync()
    {
        if (await Dofus2FrontendTests.StartAsync())
        {
            DatabaseManager.EnsureAuthDatabase();
            return true;
        }
        output.WriteLine("No 2.07 client found; nothing checked.");
        return false;
    }

    private static async Task<Dofus2FrontendTests.Wire> IdentifyAsync(string login, string password, uint minor = 7)
    {
        var auth = new Dofus2FrontendTests.Wire();
        await auth.ConnectAsync(Dofus2Settings.AuthPort);
        var hello = await auth.ExpectAsync<HelloConnectMessage>();
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(hello.Key.Select(b => (byte)b).ToArray(), out _);
        await auth.SendAsync(new IdentificationMessage
        {
            Version = new VersionExtended { Major = 2, Minor = minor, Release = 6 }, Lang = "es", Login = login, ServerId = 0,
            Credentials = rsa.Encrypt(Encoding.UTF8.GetBytes(hello.Salt + password), RSAEncryptionPadding.Pkcs1).Select(b => (int)(sbyte)b).ToList(),
        });
        return auth;
    }

    /// <summary>As far as the character list.</summary>
    private static async Task<(Dofus2FrontendTests.Wire Game, CharactersListMessage List)> ToListAsync(string login, string password, string lang = "es")
    {
        using var auth = await IdentifyAsync(login, password);
        await auth.SendAsync(new ServerSelectionMessage { ServerId = (int)(await auth.ExpectAsync<ServersListMessage>()).Servers.Single().Id });
        var selected = await auth.ExpectAsync<SelectedServerDataMessage>();
        var game = new Dofus2FrontendTests.Wire();
        await game.ConnectAsync(Dofus2Settings.GamePort);
        await game.ExpectAsync<HelloGameMessage>();
        await game.SendAsync(new AuthenticationTicketMessage { Lang = lang, Ticket = selected.Ticket });
        await game.ExpectAsync<AuthenticationTicketAcceptedMessage>();
        await game.SendAsync(new CharactersListRequestMessage());
        return (game, await game.ExpectAsync<CharactersListMessage>());
    }

    [Fact]
    public async Task A_player_of_the_Russian_client_makes_a_character_with_a_Russian_name()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        var (game, _) = await ToListAsync(account.Login, account.Password, "ru");
        using (game)
        {
            await game.SendAsync(new CharacterNameSuggestionRequestMessage());
            string name = (await game.ExpectAsync<CharacterNameSuggestionSuccessMessage>()).Suggestion;
            Assert.Matches("^[А-Я][а-я]+$", name);
            // Letters of two alphabets in one name are nobody's language.
            await game.SendAsync(new CharacterCreationRequestMessage { Name = name[..^1] + "a", Breed = 8, Colors = [-1, -1, -1, -1, -1] });
            Assert.Equal(CharacterCreationResultEnum.ERR_INVALID_NAME, (await game.ExpectAsync<CharacterCreationResultMessage>()).Result);
            await game.SendAsync(new CharacterCreationRequestMessage { Name = name, Breed = 8, Colors = [-1, -1, -1, -1, -1] });
            Assert.Equal(CharacterCreationResultEnum.OK, (await game.ExpectAsync<CharacterCreationResultMessage>()).Result);
            var made = Assert.Single((await game.ExpectAsync<CharactersListMessage>()).Characters);
            Assert.Equal(name, made.Name);
        }
    }

    [Fact]
    public async Task Another_version_and_a_banned_account_are_refused_with_their_own_window()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        using (var old = await IdentifyAsync(account.Login, account.Password, minor: 6))
        {
            var refused = await old.ExpectAsync<IdentificationFailedForBadVersionMessage>();
            Assert.Equal((2u, 7u, 6u), (refused.RequiredVersion.Major, refused.RequiredVersion.Minor, refused.RequiredVersion.Release));
        }
        Sanctions.Add(account.Id, account.Login, TimeSpan.FromHours(2), 0);
        try
        {
            using var banned = await IdentifyAsync(account.Login, account.Password);
            var until = DateTimeOffset.FromUnixTimeMilliseconds((long)(await banned.ExpectAsync<IdentificationFailedBannedMessage>()).BanEndDate);
            Assert.InRange((until - DateTimeOffset.UtcNow).TotalMinutes, 110, 121);
        }
        finally { Sanctions.Lift(account.Login); }
        Sanctions.Add(account.Id, account.Login, null, 0);
        try { Assert.Equal(0, Assert.IsType<IdentificationFailedBannedMessage>(Dofus2Auth.BanOf(account.Id)).BanEndDate); }
        finally { Sanctions.Lift(account.Login); }
        Assert.Null(Dofus2Auth.BanOf(account.Id));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task An_account_shut_out_at_the_character_list_does_not_enter_the_world(bool banned)
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        long character = MsgsSeat.NewCharacter(account.Id);
        var (game, _) = await ToListAsync(account.Login, account.Password);
        using (game)
        {
            if (banned) Sanctions.Add(account.Id, account.Login, null, 0);
            else DatabaseManager.SetAccountActive(account.Id, false);
            try
            {
                await game.SendAsync(new CharacterSelectionMessage { Id = Dofus2Ids.Of(character) });
                await Assert.ThrowsAsync<System.IO.IOException>(() => game.ExpectAsync<CharacterSelectedSuccessMessage>());
            }
            finally { Sanctions.Lift(account.Id); }
        }
    }

    [Fact]
    public async Task An_account_without_a_nickname_chooses_one_before_it_goes_on()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        var taken = MsgsSeat.NewAccount();
        using (var connection = new SqliteConnection(DatabaseManager.WorldConnectionString))
        {
            connection.Open();
            AccountPublicIdentity.EnsureSchema(connection);
            using var transaction = connection.BeginTransaction();
            AccountPublicIdentity.Apply(connection, transaction, account.Id, "", AccountPublicIdentity.TagOf(account.Id), 0);
            transaction.Commit();
        }
        using var auth = await IdentifyAsync(account.Login, account.Password);
        await auth.ExpectAsync<NicknameRegistrationMessage>();
        async Task<uint> Refused(string nickname)
        {
            await auth.SendAsync(new NicknameChoiceRequestMessage { Nickname = nickname });
            return (await auth.ExpectAsync<NicknameRefusedMessage>()).Reason;
        }
        Assert.Equal((uint)NicknameErrorEnum.INVALID_NICK, await Refused("a!"));
        Assert.Equal((uint)NicknameErrorEnum.SAME_AS_LOGIN, await Refused(account.Login));
        Assert.Equal((uint)NicknameErrorEnum.TOO_SIMILAR_TO_LOGIN, await Refused(account.Login + "xx"));
        Assert.Equal((uint)NicknameErrorEnum.ALREADY_USED, await Refused("k" + taken.Login[1..]));

        string mine = "z" + MsgsSeat.Letters();
        await auth.SendAsync(new NicknameChoiceRequestMessage { Nickname = mine });
        await auth.ExpectAsync<NicknameAcceptedMessage>();
        Assert.Equal(mine, (await auth.ExpectAsync<IdentificationSuccessMessage>()).Nickname);
        await auth.ExpectAsync<ServersListMessage>();
        Assert.Equal(account.Id, DatabaseManager.AccountIdOfNickname(mine));

        // While it chooses a server it hears that this one is stopping.
        await Dofus2Auth.ShowStatusAsync(ServerStatusEnum.STOPING);
        Assert.Equal((uint)ServerStatusEnum.STOPING, (uint)(await auth.ExpectAsync<ServerStatusUpdateMessage>()).Server.Status);
    }

    [Fact]
    public async Task The_list_asks_for_the_name_and_the_colours_the_staff_reopened()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        long renamed = MsgsSeat.NewCharacter(account.Id), recoloured = MsgsSeat.NewCharacter(account.Id);
        Assert.True(Dofus2CharacterChanges.Ask(renamed, Change.Name));
        Assert.False(Dofus2CharacterChanges.Ask(renamed, Change.Name));
        Assert.True(Dofus2CharacterChanges.Ask(recoloured, Change.Colors));

        string name = "Z" + MsgsSeat.Letters();
        var (game, list) = await ToListAsync(account.Login, account.Password);
        using (game)
        {
            var changes = Assert.IsType<CharactersListWithModificationsMessage>(list);
            Assert.Equal(2, changes.Characters.Count);
            Assert.Equal([Dofus2Ids.Of(renamed)], changes.CharactersToRename);
            Assert.Equal((uint)Dofus2Ids.Of(recoloured), Assert.Single(changes.CharactersToRecolor).Id);

            await game.SendAsync(new CharacterSelectionWithRenameMessage { Id = Dofus2Ids.Of(renamed), Name = "9 9" });
            Assert.Equal((uint)CharacterCreationResultEnum.ERR_INVALID_NAME, (uint)(await game.ExpectAsync<CharacterCreationResultMessage>()).Result);
            await game.SendAsync(new CharacterSelectionWithRenameMessage { Id = Dofus2Ids.Of(renamed), Name = Dofus2Roster.Get(recoloured)!.Name });
            Assert.Equal((uint)CharacterCreationResultEnum.ERR_NAME_ALREADY_EXISTS, (uint)(await game.ExpectAsync<CharacterCreationResultMessage>()).Result);
            await game.SendAsync(new CharacterSelectionWithRenameMessage { Id = Dofus2Ids.Of(renamed), Name = name });
            Assert.Equal(name, (await game.ExpectAsync<CharacterSelectedSuccessMessage>()).Infos.Name);
        }
        Assert.Equal(name, Dofus2Roster.Get(renamed)!.Name);
        Assert.Equal(Change.None, Dofus2CharacterChanges.Of(renamed));

        var (again, second) = await ToListAsync(account.Login, account.Password);
        using (again)
        {
            Assert.Empty(Assert.IsType<CharactersListWithModificationsMessage>(second).CharactersToRename);
            await again.SendAsync(new CharacterSelectionWithRecolorMessage { Id = Dofus2Ids.Of(recoloured), IndexedColor = [0x112233, -1, 0x445566, -1, -1] });
            var look = (await again.ExpectAsync<CharacterSelectedSuccessMessage>()).Infos.EntityLook;
            Assert.Contains(look.IndexedColors, c => (c & 0xFFFFFF) == 0x112233);
        }
        Assert.Equal(Change.None, Dofus2CharacterChanges.Of(recoloured));

        // Both at once: the colours are asked for first, and the name out of a new list.
        Assert.True(Dofus2CharacterChanges.Ask(recoloured, Change.Name));
        Assert.True(Dofus2CharacterChanges.Ask(recoloured, Change.Colors));
        var (both, _) = await ToListAsync(account.Login, account.Password);
        using (both)
        {
            await both.SendAsync(new CharacterSelectionWithRecolorMessage { Id = Dofus2Ids.Of(recoloured), IndexedColor = [0x112233, -1, -1, -1, -1] });
            var left = await both.ExpectAsync<CharactersListWithModificationsMessage>();
            Assert.Empty(left.CharactersToRecolor);
            Assert.Equal([Dofus2Ids.Of(recoloured)], left.CharactersToRename);
        }
    }

    [Fact]
    public async Task A_first_character_may_begin_in_the_tutorial()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        long id = MsgsSeat.NewCharacter(account.Id);
        var (game, list) = await ToListAsync(account.Login, account.Password);
        using (game)
        {
            Assert.IsNotType<CharactersListWithModificationsMessage>(list);
            await game.SendAsync(new CharacterFirstSelectionMessage { Id = Dofus2Ids.Of(id), DoTutorial = true });
            await game.ExpectAsync<CharacterSelectedSuccessMessage>();
            await game.SendAsync(new GameContextCreateRequestMessage());
            Assert.True(Dofus2Tutorial.Is((await game.ExpectAsync<CurrentMapMessage>()).MapId));
        }
    }

    [Fact]
    public async Task An_account_that_comes_in_again_takes_its_place()
    {
        if (!await ReadyAsync()) return;
        var account = MsgsSeat.NewAccount();
        long id = MsgsSeat.NewCharacter(account.Id);
        var (first, _) = await ToListAsync(account.Login, account.Password);
        using (first)
        {
            await first.SendAsync(new CharacterSelectionMessage { Id = Dofus2Ids.Of(id) });
            await first.ExpectAsync<CharacterSelectedSuccessMessage>();
            using var auth = await IdentifyAsync(account.Login, account.Password);
            Assert.True((await auth.ExpectAsync<IdentificationSuccessMessage>()).WasAlreadyConnected);
            await auth.SendAsync(new ServerSelectionMessage { ServerId = (int)Dofus2Settings.ServerId });
            string ticket = (await auth.ExpectAsync<SelectedServerDataMessage>()).Ticket;
            using var second = new Dofus2FrontendTests.Wire();
            await second.ConnectAsync(Dofus2Settings.GamePort);
            await second.SendAsync(new AuthenticationTicketMessage { Lang = "es", Ticket = ticket });
            await second.ExpectAsync<AlreadyConnectedMessage>();
        }
    }
}
