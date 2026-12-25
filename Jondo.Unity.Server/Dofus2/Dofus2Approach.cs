using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What goes on around the character list besides the plain choice: the tutorial offered to a new character, the name
/// or colours the staff asked to change, and an account that was already playing.
/// </summary>
internal static partial class Dofus2Game
{
    /// <summary>The list, with the characters that must choose a name or colours before they come in.</summary>
    internal static CharactersListMessage ListOf(List<DbCharacter> characters, bool gifts)
    {
        var shown = characters.Select(BaseInformations).Cast<CharacterBaseInformations>().ToList();
        var changes = characters.Select(c => (Character: c, Change: Dofus2CharacterChanges.Of(c.Id)))
            .Where(c => (c.Change & (Dofus2CharacterChanges.Change.Name | Dofus2CharacterChanges.Change.Colors)) != 0).ToList();
        if (changes.Count == 0) return new CharactersListMessage { HasStartupActions = gifts, Characters = shown };
        return new CharactersListWithModificationsMessage
        {
            HasStartupActions = gifts,
            Characters = shown,
            CharactersToRecolor = changes.Where(c => c.Change.HasFlag(Dofus2CharacterChanges.Change.Colors)).Select(c => new CharacterToRecolorInformation
            {
                Id = (uint)Dofus2Ids.Of(c.Character.Id),
                Colors = Dofus2Looks.Character(c.Character.Breed, c.Character.Sex == 1, c.Character.Colors).IndexedColors,
            }).ToList(),
            CharactersToRename = changes.Where(c => c.Change.HasFlag(Dofus2CharacterChanges.Change.Name)).Select(c => Dofus2Ids.Of(c.Character.Id)).ToList(),
        };
    }

    private static async Task FirstSelectAsync(Dofus2Connection connection, CharacterFirstSelectionMessage selection)
    {
        await SelectAsync(connection, Dofus2Ids.CharacterOf(selection.Id));
        if (selection.DoTutorial && connection.Player is { } player) Dofus2Tutorial.BeginAt(player);
    }

    private static async Task RecolorAsync(Dofus2Connection connection, CharacterSelectionWithRecolorMessage selection)
    {
        long id = Dofus2Ids.CharacterOf(selection.Id);
        if (Characters(connection).Any(c => c.Id == id) && Dofus2CharacterChanges.Of(id).HasFlag(Dofus2CharacterChanges.Change.Colors))
        {
            DatabaseManager.SaveCharacterColors(id, CharacterColors.FromRgb(Colors(selection.IndexedColor)));
            Dofus2CharacterChanges.Done(id, Dofus2CharacterChanges.Change.Colors);
            // With both waiting the client asks for the colours first, and for the name only out of a new list.
            if (Dofus2CharacterChanges.Of(id).HasFlag(Dofus2CharacterChanges.Change.Name))
            {
                await SendCharacterListAsync(connection);
                return;
            }
        }
        await SelectAsync(connection, id);
    }

    private static async Task RenameAsync(Dofus2Connection connection, CharacterSelectionWithRenameMessage selection)
    {
        long id = Dofus2Ids.CharacterOf(selection.Id);
        var character = Characters(connection).FirstOrDefault(c => c.Id == id);
        if (character is not null && Dofus2CharacterChanges.Of(id).HasFlag(Dofus2CharacterChanges.Change.Name))
        {
            uint result = !NameShape().IsMatch(selection.Name) ? CharacterCreationResultEnum.ERR_INVALID_NAME
                : selection.Name == character.Name ? CharacterCreationResultEnum.OK
                : DatabaseManager.CharacterNameTaken(selection.Name) || !DatabaseManager.RenameCharacter(id, selection.Name)
                    ? CharacterCreationResultEnum.ERR_NAME_ALREADY_EXISTS
                    : CharacterCreationResultEnum.OK;
            if (result != CharacterCreationResultEnum.OK)
            {
                // The window is the creation one: this answer unlocks it and says what is wrong with the name.
                await connection.SendAsync(new CharacterCreationResultMessage { Result = result });
                return;
            }
            Dofus2CharacterChanges.Done(id, Dofus2CharacterChanges.Change.Name);
        }
        await SelectAsync(connection, id);
    }

    /// <summary>An account plays on one client: the one it was on closes, and the new one is told.</summary>
    private static async Task DropOthersAsync(Dofus2Connection connection)
    {
        if (await EndOthersAsync(connection)) await connection.SendAsync(new AlreadyConnectedMessage());
    }

    /// <summary>How long the old connection has to end on its own.</summary>
    private static readonly TimeSpan OthersEnd = TimeSpan.FromSeconds(5);

    /// <summary>Takes the account's other characters out of the world; false when there was none.</summary>
    internal static async Task<bool> EndOthersAsync(Dofus2Connection connection, TimeSpan? patience = null)
    {
        var others = Dofus2World.Online.Where(p => p.Connection.AccountId == connection.AccountId && p.Connection != connection).ToList();
        if (others.Count == 0) return false;
        foreach (var other in others) other.Connection.Close();
        // Its character is saved as the old connection ends: the list and the choice wait for that.
        await Task.WhenAny(Task.WhenAll(others.Select(o => o.Gone)), Task.Delay(patience ?? OthersEnd));
        foreach (var other in others.Where(o => !o.Gone.IsCompleted))
        {
            // Its connection is stuck in something: two of one character would be worse than cutting that short.
            Dofus2Log.Warn("game", $"the old connection of character {other.Character.Id} does not end: it is taken out of the world");
            await Task.WhenAny(Task.Run(() => Dofus2World.Leave(other.Connection)), Task.Delay(patience ?? OthersEnd));
        }
        return true;
    }

    /// <summary>The colours as the creation window sends them, five at most; -1 is the class's own.</summary>
    private static List<long> Colors(IEnumerable<int> sent) => sent.Take(5).Select(c => c < 0 ? -1L : c & 0xFFFFFF).ToList();
}
