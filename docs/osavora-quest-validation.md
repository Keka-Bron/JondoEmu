# Osavora client checks

The [reward checkpoints](osavora-client-checkpoints.csv) compare the character immediately before hand-in and after payout. Combat drops are excluded. The isolated Windows client used a prepared high-level Feca, enhanced gear and an existing save with Voyage, voyage complete. Travel between ordinary linked maps used the local test service. Combat used the character's spell bar, with the local end-turn control when the background client reported AFK. No quest completion command was used.

| Quest | XP | Kamas | Orichor | Other items |
| --- | ---: | ---: | ---: | --- |
| 2515 [Ça barde là-haut](https://www.dofuspourlesnoobs.com/ca-barde-la-haut.html) | 1,574,999 | 26,388 | 20 | Blessing |
| 2534 [Quarante rugissants](https://www.dofuspourlesnoobs.com/quarante-rugissants.html) | 2,624,999 | 43,980 | 50 | 2 each of 31624, 31629, 31630 |

## What was observed

- **2515** was already counted. The captain offered the quest at the outpost. During Chasse the priestess took three 31481 obtained in combat. The Voice was selectable on the statue after adjusting its anchor to account for the sprite offset. Reply 79176 advanced the journal and 79122 closed the quest.
- **2534** adds one completion. The captain offered the defense after 2515. The commander appeared for the assault and left after the victory. The same fight ran for 23 rounds, with eight initial opponents and four reinforcements of eight. The server recorded 40 enemy deaths. The test driver reattached to the ongoing battle in round 17. Objective 19446 was complete before the captain paid on reply 80736. Dofus pour les Noobs lists 2,625,000 XP. The actual award differs by one point under the shared reward formula. This patch leaves that formula unchanged.

The quest catalogue supplies the objective IDs, reward data and starting criteria. The linked guides supply the routes. Cell placement and links between client dialogue IDs are inferred and were checked in the client. Combat grades use the server defaults. The prepared character is suitable for testing progression and payouts, not encounter balance.
