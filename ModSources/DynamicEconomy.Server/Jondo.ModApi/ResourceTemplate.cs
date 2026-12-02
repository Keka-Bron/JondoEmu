namespace Jondo.ModApi;

public record ResourceTemplate(int Id, int Type, int Level, int Flags, int EffectsCount, bool HasBoundMarker = false);
