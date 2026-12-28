namespace Jondo.Unity.ServerMods;

/// <summary>Character storage, real-session selection, party operations and map output.</summary>
public interface ICharacterWorld
{
    ICharacterSession? FindSelectedSession(long accountId);
    IReadOnlyList<CharacterSummary> CharactersOf(ICharacterSession master);
    int CharacterSlotsLeft(ICharacterSession master);
    (long Id, string Error) CreateCharacter(ICharacterSession master, string name, int breed, int sex, int head, IReadOnlyList<long> colors);
    string SuggestName();
    bool CharacterNameTaken(string name);
    bool AccountOwnsCharacter(long accountId, long characterId);
    string PreviewLook(int breed, int sex, int head);
    string? PortraitLook(long id);
    void WarmPortraits(IEnumerable<string> looks);
    byte[]? RenderPortrait(string look);
    int CharacterLevel(ICharacterSession session);
    CharacterVitals CharacterVitals(ICharacterSession session);
    CharacterSheet ReadCharacterSheet(ICharacterSession session);
}

public interface IQuestWorld
{
    bool NpcPresent(int npcId);
    int QuestProgress(ICharacterSession session, int questId);
    int QuestStep(ICharacterSession session, int questId);
    string LanguageOf(ICharacterSession session);
    Task DeliverQuestAchievementsAsync(ICharacterSession master, ICharacterSession follower);
    Task SendQuestNoticeAsync(ICharacterSession recipient, string text);
    int QuestItemCount(ICharacterSession session, int item);
    int SpareQuestItems(ICharacterSession session, int item, int keeps);
    Task<int> MoveQuestItemsAsync(ICharacterSession source, ICharacterSession destination, int item, int count);
}

public interface ICompanionWorld
{
    bool OwnsCharacter(ICharacterSession master, long characterId);
    bool IsClientOnline(long characterId);
    ICharacterSession? LoadFollower(ICharacterSession master, long characterId);
    void SaveFollower(ICharacterSession follower);
    void NotifyPresence(long characterId);
    Task SaveAndRemoveActorAsync(ICharacterSession master, bool reloadMap);
    Task<bool> SwitchCharacterAsync(ICharacterSession master, long characterId, CharacterPosition position, bool reloadMap);
}

public interface IPartyWorld
{
    int? PartyOf(long characterId);
    bool IsInParty(long characterId);
    Task AddPartyMemberAsync(ICharacterSession master, long followerId, int? partyId);
    Task RemovePartyMemberAsync(long characterId);
    (int Id, long Leader)? JoinedParty(long characterId);
    Task PromotePartyLeaderAsync(ICharacterSession session, int partyId);
    Task SendPartyAsync(ICharacterSession session, int partyId);
}

public interface IMovementWorld
{
    IReadOnlyCollection<int>? WalkableCells(long mapId);
    int CellDistance(int from, int to);
    IReadOnlyList<int> FindPath(int from, int to, HashSet<int> walkable);
    Task DrawFollowerAsync(ICharacterSession master, ICharacterSession follower);
    Task RemoveActorAsync(long mapId, long characterId);
    Task WalkFollowerAsync(ICharacterSession master, long characterId, IReadOnlyList<int> path);
    void DiscoverZaap(long characterId, long mapId);
    Task UpdateAchievementsAsync(ICharacterSession master, ICharacterSession follower);
}

/// <summary>
/// Gathering by a character with no client of his own. The host keeps the rules every player gathers by:
/// the resource's reservation, the job's level, the reach, the duration, and what it all gives.
/// </summary>
public interface IHarvestWorld
{
    /// <summary>
    /// The resource of this element of the controller's map, or null when it cannot be gathered now by a
    /// plain harvest: taken, not a resource, or an element a quest or a scripted fight answers first.
    /// </summary>
    HarvestSpot? FindHarvest(ICharacterSession controller, int elementId);

    /// <summary>Whether the character's own job level is enough.</summary>
    bool CanHarvest(ICharacterSession follower, HarvestSpot spot);

    bool InReach(HarvestSpot spot, int cell);

    /// <summary>
    /// The follower gathers from where he stands, start to end. Takes the controller's turn itself, at the start
    /// and at the end, so it must not be called with that turn held. His controller's client sees the gesture;
    /// the items, the experience and the quests are the follower's alone. A resource's protector attacks the controller.
    /// </summary>
    Task<HarvestResult> HarvestAsync(ICharacterSession controller, ICharacterSession follower, int elementId, CancellationToken stop);
}

public readonly record struct HarvestSpot(long MapId, int ElementId, int CellId);

public enum HarvestResult { Harvested, Unavailable, Cancelled }

