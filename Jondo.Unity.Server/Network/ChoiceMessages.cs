using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class ChoiceMessages
{
    internal static ChoiceSelectionEvent Offer(TravelData.Choice choice, bool several = false) => new(
        choice.Options.Select((option, position) => new Choice(option.Id, position)).ToArray(), true, choice.Id, several);

    // Both ankla and combat prompts offer exactly one reward. Resolve against what was shown,
    // not every option in the data: combat can show a shuffled subset.
    internal static int? Position(TravelData.Choice offered, ChoiceAnswerRequest answer)
    {
        if (answer is ChoiceSelectedRequest legacy)
            return (uint)legacy.Position < (uint)offered.Options.Count ? legacy.Position : null;
        if (answer is ChoiceSelectedByIdRequest { SelectedChoiceIds: [var id] } selected && selected.SelectionId == offered.Id)
            for (int i = 0; i < offered.Options.Count; i++)
                if (offered.Options[i].Id == id) return i;
        return null;
    }
}
