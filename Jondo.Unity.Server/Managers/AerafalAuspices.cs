using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The six feathers of the Emerald season. The client has a single notebook
/// (33640) and twenty documents. Keep the page in the reader's saved marks, so
/// two people working on the same clue can never change each other's book.
/// </summary>
internal static class AerafalAuspices
{
    internal const int Season = 705, Notebook = 33640, Green = 853, LastAudience = 99018168;
    internal const long GuildTemple = 185863169;
    internal static int Note(int document) => 99070000 + document;

    // A one-off season, not a yearly festival. Operators can run a local
    // replay with their own closing date. Do not grant a permanent +200 HP
    // when there is no end date.
    internal static bool Active(DateTimeOffset now) => EventSettings.Current.AerafalUntil is { } end && now < end;

    // 732 is the LAST clue of part VI. 733-735 belong to parts IV and V.
    internal static readonly int[] Pages =
        [719, 720, 721, 722, 723, 724, 725, 726, 727, 728, 729, 730, 731, 733, 734, 735, 736, 737, 732, 738];

    internal static int Page(IReadOnlySet<int> marks)
    {
        if (marks.Contains(LastAudience)) return 738;
        for (int i = Pages.Length - 2; i > 0; --i)
            if (marks.Contains(Note(Pages[i]))) return Pages[i];
        return Pages[0];
    }

    private readonly record struct Clue(int From, int To, int Element = 0, int Item = 0);
    private static readonly Dictionary<long, Clue> Clues = new()
    {
        [217055240] = new(719, 720, Item: 1889), // Bonta, roof above Elviana Tirips
        [95683075]  = new(720, 721, Item: 2247), // Allister's throne
        [68420098]  = new(722, 723, 540627),     // crate, Madrestam
        [88085773]  = new(723, 724, Item: 379),  // Moon cannon
        [156500737] = new(724, 725, 540632),     // boots under the statue
        [211291138] = new(726, 727),             // wrapping workshop upstairs
        [167379461] = new(727, 728, 540623),     // the four paper birds, in order
        [173409283] = new(728, 729, 540624),
        [73533443]  = new(729, 730, 540625),
        [54160681]  = new(730, 731, 540626),
        [183763976] = new(734, 735),             // Xelor's temple, at the statue
        [88083217]  = new(736, 737),
        [88083206]  = new(737, 732),
    };

    // Optional guild temple clue. Indexed by breed, not by the order in
    // which the client presents the classes in character creation.
    internal static char Letter(int breed) => breed switch
    {
        1 or 5 or 6 or 9 => '4',
        2 or 3 or 4 or 14 => 'O',
        7 => '3', 8 => '6', 10 => 'N', 11 or 12 => 'M', 13 => 'K',
        15 => 'I', 16 => '2', 17 => 'N', 18 => '5', 19 => 'G',
        _ => ' ',
    };

    internal static int Next(long map, int element, int page, Func<int, bool> owns, bool wearing)
    {
        if (!Clues.TryGetValue(map, out var clue) || clue.Element != element || page != clue.From
            || !owns(Notebook) || (clue.Item != 0 && !owns(clue.Item))
            || (page == 719 && wearing)) return 0;
        return clue.To;
    }

    private static int Next(GameSession session, long map, int element) =>
        Next(map, element, Page(session.State.ElementsUsed), id => Equipment.HowMany(session, id) > 0,
            map == 217055240 && Equipment.All(session).Any(i => Equipment.IsWorn(i.Position)
                                                            || i.Position == Equipment.CompanionSlot));

    private static async Task RecordAsync(GameSession session, int page)
    {
        if (page == 0 || !session.State.ElementsUsed.Add(Note(page))) return;
        DatabaseManager.RememberElement(session.CharacterId, Note(page));
        await session.SendAsync(InfoMessages.Notice(CommandTexts.Get("aerafal.notebook")));
    }

    internal static async Task EnterAsync(GameSession session, long map)
    {
        if (map != GuildTemple && !Clues.ContainsKey(map)) return;
        if (!Active(DateTimeOffset.UtcNow)) return;
        if (map == GuildTemple)
        {
            char letter = Letter(session.State.Breed);
            if (letter != ' ' && Page(session.State.ElementsUsed) == 733
                && Equipment.HowMany(session, Notebook) > 0 && Equipment.HowMany(session, 1575) > 0)
                await session.SendAsync(InfoMessages.Notice(letter.ToString()));
            return;
        }
        await RecordAsync(session, Next(session, map, 0));
    }

    internal static void Declare(long map, List<InteractiveElement> elements, List<StatedElement> states)
    {
        if (!Clues.TryGetValue(map, out var clue) || clue.Element == 0) return;
        var session = SessionContext.Current;
        if (session == null || !Active(DateTimeOffset.UtcNow) || Next(session, map, clue.Element) == 0) return;
        int id = clue.Element;
        var site = Interactives.ByElementId(map, id);
        if (site.Id == 0 || elements.Any(e => e.ElementId == id && e.EnabledSkills.Count > 0)) return;
        elements.RemoveAll(e => e.ElementId == id);
        states.RemoveAll(s => s.ElementId == id);
        elements.Add(MapInteractiveMessages.Declaration(id, QuestBinding.DefaultType,
            [new(InteractiveMessages.Skill, Interactives.SkillInstanceOf(id), null)], true));
        states.Add(MapInteractiveMessages.Placement(site, (int)ResourceState.Full));
    }

    internal static async Task<bool> TryUseAsync(GameSession session, long map, int element)
    {
        if (element == 0 || !Clues.TryGetValue(map, out var clue) || element != clue.Element) return false;
        int page = Active(DateTimeOffset.UtcNow) ? Next(session, map, element) : 0;
        if (page == 0)
        {
            await session.SendAsync(new InteractiveUseErrorEvent(element));
            return true;
        }
        await session.SendAsync(InteractiveUseMessages.Started(session, element, InteractiveMessages.Skill));
        await RecordAsync(session, page);
        await session.SendAsync(InteractiveUseMessages.Ended(element));
        await session.SendAsync(new InteractiveElementUpdatedEvent(MapInteractiveMessages.Declaration(element,
            QuestBinding.DefaultType, [new(InteractiveMessages.Skill, Interactives.SkillInstanceOf(element), null)], false)));
        return true;
    }

    internal static async Task RewardAsync(GameSession session)
    {
        var end = EventSettings.Current.AerafalUntil;
        if (end == null || end <= DateTimeOffset.UtcNow) return;
        if (await AlterationHandler.GainAsync(session, Green, end.Value.ToUnixTimeMilliseconds()) != null)
            await CharacteristicsMessages.Live.SendAsync(session);
    }
}
