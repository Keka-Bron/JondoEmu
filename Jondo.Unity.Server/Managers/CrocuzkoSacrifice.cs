using System;
using System.Globalization;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Quest 2087: the sacrifice at the underwater altar consumes actual energy on
    /// each dance answer, and escorting Cokralcrolak requires the real Zaap journey.
    /// </summary>
    public static class CrocuzkoSacrifice
    {
        public const int Quest = 2087, Priest = 4988, Dance = 15119, Escort = 15126;
        public const long Altar = 198444040, IslandZaap = 197920772, AstrubZaap = 191105026;

        // Both answers at each authored prompt cost energy. The dialogue tree, not
        // this table, decides which answer advances and which must be retried.
        public static int EnergyCost(int npc, long map, long line, long reply)
        {
            if (npc != Priest || map != Altar) return 0;
            return (line, reply) switch
            {
                (35732, 47251 or 47252) => 500,
                (35734, 47253 or 47254) => 1500,
                (35735, 47255 or 47256) => 3000,
                (35736, 47272 or 47273) => 3000,
                _ => 0
            };
        }

        public static (int Spent, int Remaining) Charge(int energy, int cost)
        {
            int remaining = Math.Max(0, energy);
            int spent = Math.Clamp(cost, 0, remaining);
            return (spent, remaining - spent);
        }

        public static bool IsEscortTrip(int destinationKind, long from, long to)
            => destinationKind == 0 && from == IslandZaap && to == AstrubZaap;

        /// <summary>Called only for the selected, currently offered authored reply.</summary>
        internal static async Task<bool> PayForAnswerAsync(GameSession session, DialogueChoice choice)
        {
            var state = session.State;
            int cost = EnergyCost(state.OpenDialogueNpcId, state.OpenDialogueMapId,
                state.OpenDialogueMessage, choice.Reply);
            if (choice.Quest != Quest || cost == 0) return true;
            if (state.IsInFight || state.OpenDialogueMapId != session.MapId
                || Quests.Log?.Active(Quest) != true
                || !Quests.Log.ObjectiveDone(15118) || !Quests.Log.ObjectivePending(Dance))
                return false;

            return await SpendAsync(session, cost);
        }

        /// <summary>Takes energy, tells the client, and kills whoever has none left (false then).</summary>
        internal static async Task<bool> SpendAsync(GameSession session, int cost)
        {
            var (spent, remaining) = Charge(Energy.Of(session.CharacterId), cost);
            Energy.Set(session.CharacterId, remaining);
            await CharacteristicsMessages.Live.SendAsync(session);
            if (spent > 0)
                await session.SendAsync(new TextInformationEvent(TextInformationType.TextInformationMessage,
                    InfoMessages.EnergyLost, new[] { spent.ToString(CultureInfo.InvariantCulture) }));

            // Exhaustion follows the existing roleplay defeat path, and never
            // validates the dance or applies the successful reply's side effects.
            if (remaining == 0)
            {
                await NpcHandler.CloseAsync(session);
                await NpcHandler.DieAsync(session);
                return false;
            }
            return true;
        }

        /// <summary>Only invoked after the native Zaap handler has accepted and paid a journey.</summary>
        internal static async Task OnSuccessfulZaapTravelAsync(GameSession session, int kind, long from, long to)
        {
            if (!IsEscortTrip(kind, from, to) || session.MapId != to
                || Quests.Log?.Active(Quest) != true
                || !Quests.Log.ObjectiveDone(15125) || !Quests.Log.ObjectivePending(Escort))
                return;

            await Quests.CompleteByReplyAsync(session, Quest, Escort);
        }
    }
}
