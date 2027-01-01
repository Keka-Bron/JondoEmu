using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The cells of a room that nobody has told are drawn by lot, but once: they are the same in every fight there.</summary>
/// <param name="Lot">What the draw goes by.</param>
/// <param name="Middle">A place of the room.</param>
/// <param name="First">Who always stands in the same one of them: a boss, or an archmonster; 0 is nobody.</param>
public sealed record RoomDraw(int Lot, Place Middle, int First);
