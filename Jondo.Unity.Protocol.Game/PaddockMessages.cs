using System.Text.Json.Serialization;

namespace Jondo.Unity.Protocol.Game;

public sealed record PaddockStableRefreshData(IReadOnlyDictionary<string, PaddockRideData> StableRides);
public sealed record PaddockStableRefreshEvent(PaddockStableRefreshEventCase Result) : GameEvent;
[JsonDerivedType(typeof(PaddockStableRefreshEventCaseNone), "None")]
[JsonDerivedType(typeof(PaddockStableRefreshEventCaseSuccess), "Success")]
public abstract record PaddockStableRefreshEventCase;
public sealed record PaddockStableRefreshEventCaseNone : PaddockStableRefreshEventCase;
public sealed record PaddockStableRefreshEventCaseSuccess(PaddockStableRefreshData Value) : PaddockStableRefreshEventCase;
public sealed record PaddockContentData(IReadOnlyList<PaddockGaugeValue> GaugeValues, IReadOnlyList<PaddockGauge> ActiveGauges,
    IReadOnlyDictionary<string, PaddockRideData> Rides);
public sealed record PaddockGaugeValue(PaddockGauge Gauge, int Value);
public sealed record PaddockRideData(int Experience, IReadOnlyList<ObjectEffect> Effects, int Level, bool IsMale, string Name,
    IReadOnlyList<PaddockRideGaugeValue> Gauges, bool IsSenile, IReadOnlyList<PaddockRideCapacity> Capacities, bool IsInfertile, int Mood, int SpeciesId);
public sealed record PaddockRideGaugeValue(PaddockRideGauge Gauge, int Value);
public sealed record PaddockRideInsertData(PaddockRideData? Ride, string RideId);
public sealed record PaddockBreederExperiencePreview(long ExperienceGain, long NextLevelThreshold, int NewLevel, long NewLevelFloor);
public sealed record PaddockCapacityChance(float Chance, PaddockRideCapacity Capacity);
public sealed record PaddockColourChance(bool IsTarget, int SpeciesId, float Chance);
public sealed record PaddockSelectedEvent(int? PaddockNumber, PaddockSelectedCase Result) : GameEvent;
public sealed record PaddockSelectedResponse(PaddockSelectedCase Result) : GameResponse;
public sealed record PaddockSelectedData(PaddockAccessState AccessState, PaddockContentData? PaddockContent);
[JsonDerivedType(typeof(PaddockSelectedCaseNone), "None")]
[JsonDerivedType(typeof(PaddockSelectedCaseSuccess), "Success")]
[JsonDerivedType(typeof(PaddockSelectedCaseRefusal), "Refusal")]
public abstract record PaddockSelectedCase;
public sealed record PaddockSelectedCaseNone() : PaddockSelectedCase;
public sealed record PaddockSelectedCaseSuccess(PaddockSelectedData Value) : PaddockSelectedCase;
public sealed record PaddockSelectedCaseRefusal(PaddockSelectionError Value) : PaddockSelectedCase;

public enum PaddockAccessState { FullAccess, GaugeOnly }
public enum PaddockRideGauge { Love, Maturity, Stamina }
public enum PaddockRideCapacity { Chameleon, Reproducer, Wise, Tough, Lover, Grower }
public enum PaddockGaugeDisableResult { Success, Unknown1, Unknown2, Unknown3 }
public enum PaddockGaugeEnableError { Unknown0, Unknown1, Unknown2, Unknown3 }
public enum PaddockGaugeFillError { Unknown0, MissingItem, Unknown2, NoChange, Unknown4, Unknown5,
#if JONDO_MODERN_PROTOCOL
    Unknown6,
#endif
}
public enum PaddockRideMoveResult { Success, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5 }
public enum PaddockRideReturnResult { Success, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5 }
public enum PaddockRideRenameResult { Success, Unknown1, Unknown2, Unknown3, InvalidName }
public enum PaddockRideInsertError { Unknown0, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5,
#if JONDO_MODERN_PROTOCOL
    Unknown6,
#endif
}
public enum PaddockRideCloneError { RideNotFound, DifferentGenerations, InterSpecies, Senile, Unknown4, Unknown5 }
public enum PaddockRideExtractError { Unknown0, Unknown1, Unknown2 }
public enum PaddockMatingError { StableFull, Unknown1, Unknown2, Unknown3, SameSex, SterileParents, InterSpecies, NeedDistinctParents, Unknown8, MissingFillGauges }
public enum PaddockMatingPreviewError { Unknown0, Unknown1, Unknown2, Unknown3, Unknown4, Unknown5, Unknown6, Unknown7, Unknown8 }
public enum PaddockSelectionError { Unknown0, Unknown1, Unknown2 }
