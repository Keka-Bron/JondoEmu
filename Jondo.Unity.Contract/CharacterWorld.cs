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

/// <summary>How a group whose heroes stay where they are goes in and out of a map.</summary>
public enum GroupPlace
{
    /// <summary>Open ground: whoever stays, stays.</summary>
    Open,
    /// <summary>A dungeon's room and the like: those beside their master pass its doors with him, in, on and out.</summary>
    Together,
    /// <summary>A haven bag or a house's inside: they wait outside, and nobody is left in it.</summary>
    Private,
}

public interface IMovementWorld
{
    GroupPlace PlaceOf(long mapId) => GroupPlace.Open;
    /// <summary>Where a character comes out of the private place he is in; his own position anywhere else.</summary>
    CharacterPosition WayOut(ICharacterSession character) => character.Position;
    IReadOnlyCollection<int>? WalkableCells(long mapId);
    int CellDistance(int from, int to);
    IReadOnlyList<int> FindPath(int from, int to, HashSet<int> walkable);
    Task DrawFollowerAsync(ICharacterSession master, ICharacterSession follower);
    Task RemoveActorAsync(long mapId, long characterId);
    /// <summary>
    /// The cell a follower steps on next: where it really is, when it is still walking to its position. A path from anywhere
    /// else would put it there at once.
    /// </summary>
    int FollowerCell(ICharacterSession follower);
    /// <summary>How long a follower still takes to get to its position.</summary>
    TimeSpan FollowerArrivesIn(ICharacterSession follower);
    /// <summary>
    /// Has a follower go along a path and gives it the last cell of it for its position. It sets off from the first one when it
    /// gets there, if it is walking; a path of one cell stops it there. It does not wait for the follower.
    /// </summary>
    Task WalkFollowerAsync(ICharacterSession master, ICharacterSession follower, IReadOnlyList<int> path);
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

