using Change = Jondo.Unity.Server.Dofus2.Dofus2CharacterChanges.Change;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The potions of name, colours and sex. They leave a change waiting for the next time the character is chosen
/// (<see cref="Dofus2CharacterChanges"/>): the name and the colours are then asked for in the creation screen, the sex
/// has just changed.
/// </summary>
internal static class Dofus2Remodel
{
    // Effects.d2o
    public const int Name = 850, Colors = 851, Sex = 852;

    /// <summary>A potion drunk: the client has a line for each, and for a change that is waiting already.</summary>
    public static void Drink(Dofus2ItemUse.Use use, int effect)
    {
        long character = use.Player.Character.Id;
        if ((Dofus2CharacterChanges.Of(character) & (effect == Sex ? Change.Sex : Change.Name | Change.Colors)) != 0)
        {
            use.Refuse(4, effect == Sex ? 45 : 43);
            return;
        }
        Dofus2CharacterChanges.Ask(character, effect switch { Name => Change.Name, Colors => Change.Colors, _ => Change.Sex });
        use.Spent = use.Done = true;
        use.Messages.Add(Dofus2Belongings.Line(4, effect switch { Name => 41, Colors => 42, _ => 44 }));
    }

    /// <summary>The sex changes as the characters are read for the list; true when some did.</summary>
    public static bool ChangeSexes(IEnumerable<DbCharacter> characters)
    {
        bool changed = false;
        foreach (var character in characters.Where(c => Dofus2CharacterChanges.Of(c.Id).HasFlag(Change.Sex)))
        {
            changed |= DatabaseManager.SetCharacterSex(character.Id, character.Sex == 1 ? 0 : 1);
            Dofus2CharacterChanges.Done(character.Id, Change.Sex);
        }
        return changed;
    }
}
