namespace Jondo.Unity.Protocol.Game;

public sealed record EmotePlayEvent(long ActorId, int EmoteId, int AccountId, string Animation) : GameEvent;
public sealed record SmileyRequest(int SmileyId) : GameRequest;
public sealed record SmileyEvent(int? CellId, long EntityId, long? AccountId, int SmileyId) : GameEvent;
public sealed record SetMoodRequest(int SmileyId) : GameRequest;
public enum SetMoodResult { Ok, ErrorUnknown, ErrorFlood }
public sealed record SetMoodEvent(SetMoodResult Result, int SmileyId) : GameEvent;
