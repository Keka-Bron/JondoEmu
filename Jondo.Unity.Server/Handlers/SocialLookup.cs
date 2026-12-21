using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

internal static class SocialLookup
{
    internal static long Account(PlayerSearch? target)
    {
        switch (target?.PlayerSearchCase)
        {
            case PlayerSearchCaseSearchByCharacterName character:
                string name = character.Value.Name.Trim();
                if (name.Length == 0) return 0;
                return SessionRegistry.FindByName(name)?.AccountId ?? DatabaseManager.AccountIdOfCharacterName(name);
            case PlayerSearchCaseSearchByAccount account:
                return Account(account.Value.Name, account.Value.Tag);
            default:
                return 0;
        }
    }

    private static long Account(string nickname, string tag)
    {
        if (string.IsNullOrWhiteSpace(nickname)) return 0;
        long id = DatabaseManager.AccountIdOfNickname(nickname.Trim());
        tag = tag.Trim();
        return id > 0 && (tag.Length == 0 || tag == GameServerProxy.BuildAccountTag(id)) ? id : 0;
    }

    internal static GameSession? Playing(long accountId) => accountId <= 0 ? null
        : SessionRegistry.InWorld().FirstOrDefault(s => s.AccountId == accountId);

    internal static GameSession? Playing(AccountTag tag) => Playing(Account(tag.Nickname, tag.Tag));

    // A name can identify an offline character; an account only identifies its active character.
    internal static DbCharacter? Character(PlayerSearch? target)
    {
        long id;
        if (target?.PlayerSearchCase is PlayerSearchCaseSearchByCharacterName character)
        {
            string name = character.Value.Name.Trim();
            if (name.Length == 0) return null;
            id = SessionRegistry.FindByName(name)?.CharacterId ?? DatabaseManager.CharacterIdOfName(name);
        }
        else id = Playing(Account(target))?.CharacterId ?? 0;
        return id > 0 ? DatabaseManager.GetCharacterById(id) : null;
    }

    internal static AccountTag Tag(long accountId)
    {
        var (name, tag) = HouseHandler.AccountTagOf(accountId);
        return new(name, tag);
    }
}
