using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal sealed partial class CharacterWorld
{
    public void Refresh(ICharacterSession controller)
    {
        if (controller is GameSession session)
            _ = FightHandler.RefreshCompanionAutomationAsync(session);
    }
}
