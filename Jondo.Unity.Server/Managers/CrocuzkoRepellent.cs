using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>Quest 2090: the native rock's named ingredient actions, followed by five separate clutches.</summary>
    public static class CrocuzkoRepellent
    {
        public const int Quest = 2090, Preparation = 15142, EmptyVial = 21306, FullVial = 21307;
        public const long RockMap = 198447106;
        public const int Rock = 517391, Collect = 71, Pour = 72;
        public readonly record struct Ingredient(int Name, int Item, int Count);

        // SkillNamesDataRoot 61..72, client 3.6; sequence and amounts from the quest guide.
        public static IReadOnlyList<Ingredient> Recipe { get; } = Array.AsReadOnly(new[]
        {
            new Ingredient(69, 2318, 5), // dark rose leaves, left
            new Ingredient(68, 15076, 4), // truchon beaks, right
            new Ingredient(63, 17992, 20), // salikrone, left
            new Ingredient(61, 17995, 15), // sea foam, left
            new Ingredient(66, 13942, 2), // dodox beaks, right
        });

        public static IReadOnlyList<(int Objective, long Map, int Element)> Eggs { get; } =
            Array.AsReadOnly(new (int, long, int)[]
            {
                (15143, 198575104, 517392), (15144, 198575106, 517393),
                (15145, 198443266, 517396), (15146, 198446338, 517394),
                (15147, 198447104, 517403),
            });

        // Use the existing persistent quest-mark namespace. Quests.Forget clears these on replay.
        public static int Mark(int index) => -(Quest * 1000 + index + 1);
        public static int Stage(Func<int, bool> has)
        {
            int stage = 0;
            while (stage < Recipe.Count && has(Mark(stage))) stage++;
            return stage;
        }

        public static bool CanMix(int stage, int action, Func<int, int> held)
            => stage >= 0 && stage < Recipe.Count && Recipe[stage].Name == action
                && held(EmptyVial) > 0 && held(FullVial) == 0
                && held(Recipe[stage].Item) >= Recipe[stage].Count;

        public static bool CanCollect(int stage, Func<int, int> held)
            => stage == Recipe.Count && held(EmptyVial) > 0 && held(FullVial) == 0;

        public static IEnumerable<(long Map, int Element, int[] Names, InteractiveActionKind Kind)> Declarations()
        {
            yield return (RockMap, Rock, Enumerable.Range(61, 11).ToArray(), InteractiveActionKind.RepellentRecipe);
            foreach (var egg in Eggs)
                yield return (egg.Map, egg.Element, new[] { Pour }, InteractiveActionKind.RepellentEgg);
        }

        private static bool Preparing => Quests.Log?.Active(Quest) == true
            && Quests.Log.ObjectivePending(Preparation);

        public static IReadOnlyList<InteractiveAction>? VisibleActions(RegisteredInteractive interactive)
        {
            if (interactive.MapId == RockMap && interactive.Element.Id == Rock)
            {
                if (!Preparing || Equipment.HowMany(SessionContext.Current, FullVial) != 0)
                    return Array.Empty<InteractiveAction>();
                int stage = Stage(SessionContext.State.ElementsUsed.Contains);
                // Offer both sides rather than revealing the solution; collection only after all five.
                return interactive.Actions.Where(a => a.Kind == InteractiveActionKind.RepellentRecipe
                    && (stage == Recipe.Count ? a.SkillNameId == Collect : a.SkillNameId != Collect)).ToArray();
            }

            foreach (var egg in Eggs)
            {
                if (interactive.MapId != egg.Map || interactive.Element.Id != egg.Element) continue;
                bool ready = Quests.Log?.Active(Quest) == true && Quests.Log.ObjectiveDone(Preparation)
                    && Quests.Log.ObjectivePending(egg.Objective) && Equipment.HowMany(SessionContext.Current, FullVial) > 0;
                return ready ? interactive.Actions.Where(a => a.Kind == InteractiveActionKind.RepellentEgg).ToArray()
                    : Array.Empty<InteractiveAction>();
            }
            return null;
        }

        public static async Task UseAsync(GameSession session, RegisteredInteractive interactive, InteractiveAction action)
        {
            using var scope = SessionContext.Push(session);
            if (session.MapId != RockMap || interactive.Element.Id != Rock || session.State.IsInFight
                || !Preparing || !VisibleActions(interactive)!.Contains(action)) return;
            int stage = Stage(session.State.ElementsUsed.Contains);
            int name = action.SkillNameId;
            await session.SendAsync(InteractiveUseMessages.Started(session, Rock, action.SkillId));
            try
            {
                if (CanMix(stage, name, gid => Equipment.HowMany(session, gid)))
                {
                    var ingredient = Recipe[stage];
                    if (!await Equipment.TakeAsync(session, ingredient.Item, ingredient.Count)) return;
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, ingredient.Count, ingredient.Item));
                    int mark = Mark(stage);
                    session.State.ElementsUsed.Add(mark);
                    DatabaseManager.RememberElement(session.CharacterId, mark);
                }
                else if (name == Collect && CanCollect(stage, gid => Equipment.HowMany(session, gid)))
                {
                    if (!await Equipment.TakeAsync(session, EmptyVial, 1)) return;
                    if (!await Equipment.GiveAsync(session, FullVial, 1))
                    {
                        await Equipment.GiveAsync(session, EmptyVial, 1);
                        return;
                    }
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemLost, 1, EmptyVial));
                    await session.SendAsync(InfoMessages.ItemChange(InfoMessages.ItemGained, 1, FullVial));
                }
                else
                {
                    // The exact official incorrect-mixture consequence is unverified. Refuse without
                    // charging the character or advancing the recipe rather than destroy resources.
                    await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationError,
                        InfoMessages.RequirementsNotMet, []));
                }
            }
            finally
            {
                await InteractiveUseMessages.ReleaseAsync(session, Rock, action.SkillId, interactive.Element.Cell, interactive.Type);
            }
        }
    }
}
