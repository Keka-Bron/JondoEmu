# Osavora client checks

The [reward checkpoints](osavora-client-checkpoints.csv) compare the character immediately before hand-in and after payout. Combat drops are excluded. The isolated Windows client used a prepared high-level Feca, enhanced gear and an existing save with Voyage, voyage complete. Travel between ordinary linked maps used the local test service. Combat used the character's spell bar, with the local end-turn control when the background client reported AFK. No quest completion command was used.

| Quest | XP | Kamas | Orichor | Other items |
| --- | ---: | ---: | ---: | --- |
| 2515 [Ça barde là-haut](https://www.dofuspourlesnoobs.com/ca-barde-la-haut.html) | 1,574,999 | 26,388 | 20 | Blessing |
| 2520 [Un problème de taille](https://www.dofuspourlesnoobs.com/un-probleme-de-taille.html) | 2,355,863 | 32,280 | 20 | 31494 and 5 of 31584 |
| 2521 [Des petites bêtes qui font bzzzbz](https://www.dofuspourlesnoobs.com/des-petites-betes-qui-font-bzzzbz.html) | 2,355,863 | 32,280 | 35 | 2 each of 31524–31527 |
| 2529 [Une petite démangeaison](https://www.dofuspourlesnoobs.com/une-petite-demangeaison.html) | 1,049,999 | 0 | 20 | Chasse marker 31581 |
| 2534 [Quarante rugissants](https://www.dofuspourlesnoobs.com/quarante-rugissants.html) | 2,624,999 | 43,980 | 50 | 2 each of 31624, 31629, 31630 |

- **2520** and **2521** were already counted. The replay covered the prototype, a fight, the three nests, the four hunting proofs earned during Osavane encounters, the three-Orichor plate purchase and repair. The repaired equipment opened the nest for [Le vol des bourdons](https://www.dofuspourlesnoobs.com/le-vol-des-bourdons.html).
- The native client could not target Quadrabz at the generated position behind the probe. After moving that placement, a single NPC appeared and offered 2521. The replay covered all four conversations, both passages through the mound, the lift, the exchange and the Krakhbz battle. Turning in 2521 credited objective 19300 of 2516. Individual speakers within a scene are not all mandatory in this implementation. See also [Dofuserie](https://www.dofuserie.com/quetes/des-petites-betes-qui-font-bzzzbz/).

## What was observed

- **2515** was already counted. The captain offered the quest at the outpost. During Chasse the priestess took three 31481 obtained in combat. The Voice was selectable on the statue after adjusting its anchor to account for the sprite offset. Reply 79176 advanced the journal and 79122 closed the quest.
- **2534** adds one completion. The captain offered the defense after 2515. The commander appeared for the assault and left after the victory. The same fight ran for 23 rounds, with eight initial opponents and four reinforcements of eight. The server recorded 40 enemy deaths. The test driver reattached to the ongoing battle in round 17. Objective 19446 was complete before the captain paid on reply 80736. Dofus pour les Noobs lists 2,625,000 XP. The actual award differs by one point under the shared reward formula. This patch leaves that formula unchanged.

- **2529** was played in Chasse. The character arrived from the adjacent map, repelled three waves at the tail, closed the rift, reported back and collected three portions before hunting the three remaining groups. Combat counters advanced once per victory. The client took the teleporter at [10,11] to [15,9] and continued along the connected maps to [18,7]. Placing a portion, pressing plus twice and sending it worked three times. Only the last portion completed 19426. Blair removed the six hunt markers, paid the reward and no longer offered the quest. [Dofuserie](https://www.dofuserie.com/quetes/une-petite-demangeaison/) also lists 20 Orichor and 1,050,000 XP, one XP above the observed payout. The assignments within the six candidate sites and small-group compositions are inferred. The reverse teleporter and other seasonal variants were not exercised in this run.

The quest catalogue supplies the objective IDs, reward data and starting criteria. The linked guides supply the routes. Cell placement and links between client dialogue IDs are inferred. Combat grades use the server defaults. The prepared character tests progression and payouts. These runs do not measure encounter balance.
