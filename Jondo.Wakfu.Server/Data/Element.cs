namespace Jondo.Wakfu.Server.Data;

/// <summary>The element of a spell or of a blow, by the client's numbers.</summary>
public enum Element
{
    Neutral = 0,
    Fire = 1,
    Water = 2,
    Earth = 3,
    Air = 4,
    Stasis = 5,
    Light = 6,

    /// <summary>Not an element: a spell that helps instead of hitting.</summary>
    Support = 9,
}
