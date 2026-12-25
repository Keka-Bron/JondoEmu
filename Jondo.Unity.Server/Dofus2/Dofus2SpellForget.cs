using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The potion a dopeul master pours: a window with the raised spells, one of which goes back to level 1 and gives
/// back what it cost.
/// </summary>
internal static class Dofus2SpellForget
{
    /// <summary>What <see cref="Dofus2Player.Dialog"/> holds while the window is open.</summary>
    public const uint Dialog = 9;

    public static Task OpenAsync(Dofus2Player player)
    {
        player.Dialog = Dialog;
        return player.Connection.SendAsync(new SpellForgetUIMessage { Open = true });
    }

    /// <summary>Level N to N+1 cost N points.</summary>
    public static int CostOf(int level) => level * (level - 1) / 2;

    public static async Task ForgetAsync(Dofus2Player player, int spellId)
    {
        if (player.Dialog != Dialog) return;
        int points = CostOf(player.Progress.SpellLevel(spellId));
        if (points == 0) return;
        player.Progress.SpellLevels.Remove(spellId);
        player.Progress.SpellsPoints += points;
        player.Progress.Save();
        player.Dialog = 0;
        await player.Connection.SendAsync(
            new SpellForgottenMessage { SpellsId = [(uint)spellId], BoostPoint = (uint)points },
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        await Dofus2World.SendSpellsAsync(player);
        await player.Connection.SendAsync(new LeaveDialogMessage { DialogType = Dialog });
    }
}
