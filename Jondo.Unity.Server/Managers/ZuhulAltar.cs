using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Zuhul's altar on the summit of the terrace (map 243139584): the reinforcements a party
    /// takes into the final fight, one per Revancha held.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The client's data: choice 112, «Elige uno o varios fortalecimientos:» (1197620), offers six
    /// options, 688-693, whose reward is alteration 907-912 (rewardType 2), the «Fortalecimiento»
    /// Turquesa, Púrpura, Esmeralda, Ocre, Ébano and Marfil, each lasting one fight (effect 811).
    /// The six «Revancha» items, 34630-34635, are named by the same colours, in the same order;
    /// nothing else in the data ties them together. Each reinforcement lends its fight spell,
    /// 33093-33098 (content/fights/alteration_spells.json).
    /// </para>
    /// <para>
    /// The altar is element 542525 (cell 286, gfx 157178): the one element of the summit no
    /// terrace has, in the middle of the map. INFERRED from the map data and the guide (Dofus pour
    /// les noobs, «Zuhul, gardien de la Source»: the altar in the middle of the map; the Revanches are spent when the
    /// fight is launched, won or lost).
    /// </para>
    /// <para>
    /// A world without the summit, the element or the choice (any client before 3.8) has no altar:
    /// <see cref="Stands"/> is false and nothing here is used.
    /// </para>
    /// </remarks>
    public static class ZuhulAltar
    {
        /// <summary>The summit of Zuhul's terrace, where the final fight is launched.</summary>
        public const long Map = 243139584;

        /// <summary>The altar's element on <see cref="Map"/>.</summary>
        public const int Element = 542525;

        /// <summary>The choice of reinforcements the altar offers.</summary>
        public const int Choice = 112;

        /// <summary>An option's reward: an alteration, its id in the reward's value.</summary>
        public const int AlterationReward = 2;

        /// <summary>Each reinforcement alteration and the Revancha it spends, paired by colour.</summary>
        public static readonly IReadOnlyDictionary<int, int> RevanchaOf = new Dictionary<int, int>
        {
            [907] = 34630, // Turquesa
            [908] = 34631, // Púrpura
            [909] = 34632, // Esmeralda
            [910] = 34633, // Ocre
            [911] = 34634, // Ébano
            [912] = 34635, // Marfil
        };

        /// <summary>Whether this world has the altar: the element on the summit and the choice in the data.</summary>
        public static bool Stands()
            => Interactives.ByElementId(Map, Element).Id != 0 && TravelData.ChoiceOf(Choice) is { Options.Count: > 0 };

        /// <summary>Whether <paramref name="elementId"/> of <paramref name="mapId"/> is the altar of this world.</summary>
        public static bool Is(long mapId, int elementId) => mapId == Map && elementId == Element && Stands();

        /// <summary>The reinforcements among a character's alterations.</summary>
        public static IReadOnlyList<int> Borne(long characterId)
            => Alterations.Of(characterId).Select(a => a.Id).Where(RevanchaOf.ContainsKey).Distinct().ToList();

        /// <summary>
        /// The alterations an answer to the choice picks, or null when the answer is not to it: by
        /// option id (the 3.8 client's multiple pick), or by position (an older client's single one).
        /// </summary>
        public static IReadOnlyList<int>? Chosen(TravelData.Choice choice, Jondo.Unity.Protocol.Game.ChoiceAnswerRequest answer)
        {
            IEnumerable<TravelData.ChoiceOption> options;
            if (answer is Jondo.Unity.Protocol.Game.ChoiceSelectedByIdRequest byId)
            {
                if (byId.SelectionId != choice.Id) return null;
                options = choice.Options.Where(o => byId.SelectedChoiceIds.Contains(o.Id));
            }
            else if (answer is Jondo.Unity.Protocol.Game.ChoiceSelectedRequest legacy)
            {
                if ((uint)legacy.Position >= (uint)choice.Options.Count) return null;
                options = new[] { choice.Options[legacy.Position] };
            }
            else return null;
            var alterations = new List<int>();
            foreach (var option in options)
                if (option.RewardType == AlterationReward && int.TryParse(option.RewardValue, out int alteration)
                    && RevanchaOf.ContainsKey(alteration) && !alterations.Contains(alteration))
                    alterations.Add(alteration);
            return alterations;
        }

        /// <summary>
        /// What an answer changes: the reinforcements chosen whose Revancha is held are borne, and
        /// the ones borne but not chosen are taken off. INFERRED: the summit's stagings name a
        /// choice and a removal («Choix_Boost», «Retirer_Boost»), so the choice is read as the
        /// whole set the character goes in with.
        /// </summary>
        public static (IReadOnlyList<int> Gain, IReadOnlyList<int> Lose) Settle(IReadOnlyCollection<int> chosen,
            IReadOnlyCollection<int> borne, Func<int, int> held)
        {
            var wanted = chosen.Where(a => RevanchaOf.TryGetValue(a, out int item) && held(item) > 0).Distinct().ToList();
            return (wanted.Where(a => !borne.Contains(a)).ToList(), borne.Where(a => !wanted.Contains(a)).ToList());
        }

        /// <summary>
        /// What the launch of the fight does with each reinforcement borne: its Revancha is spent,
        /// or, with none left to spend, the reinforcement is taken off.
        /// </summary>
        public static (IReadOnlyList<int> Spend, IReadOnlyList<int> Drop) AtLaunch(IReadOnlyCollection<int> borne, Func<int, int> held)
        {
            var spend = new List<int>();
            var drop = new List<int>();
            foreach (int alteration in borne.Distinct())
            {
                if (!RevanchaOf.TryGetValue(alteration, out int item)) continue;
                if (held(item) > 0) spend.Add(item);
                else drop.Add(alteration);
            }
            return (spend, drop);
        }
    }
}
