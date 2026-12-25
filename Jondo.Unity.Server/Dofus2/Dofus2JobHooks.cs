namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the items need from the trades (their levels, a scroll that teaches one); the trades fill it in.</summary>
internal static class Dofus2JobHooks
{
    /// <summary>The level of a character's trade, 0 when it does not have it.</summary>
    public static Func<Dofus2Player, int, int> LevelOf { get; set; } = Dofus2Jobs.LevelOf;

    public static Func<Dofus2Player, int, Task<bool>>? Learn { get; set; } = Dofus2Jobs.LearnAsync;
    public static Func<Dofus2Player, int, Task<bool>>? Forget { get; set; } = Dofus2Jobs.ForgetAsync;
    public static Func<Dofus2Player, int, int, Task>? Gain { get; set; } = Dofus2Jobs.GainAsync;
    public static Func<Dofus2Player, Task>? ToolChanged { get; set; } = Dofus2Jobs.ToolChangedAsync;
}
