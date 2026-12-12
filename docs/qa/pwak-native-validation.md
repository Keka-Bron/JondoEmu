# Fleaster Island native validation

The existing ledger credited five of the sixteen quests before this pass. This contribution adds eleven newly completed quests. Quest 2066 was also replayed, and the other four previously credited quests retain their existing coverage. The seasonal event was opened on the isolated server. Testing used a boosted level-200 character with travel shortcuts between quest maps.

| Quest | Native verification | Reward |
| --- | --- | --- |
| 2066 | Accepted at Ding Dong, used both winged bells, and talked to Lilivonne Kah. Previously counted. | 721,874 XP, 10,995 kamas, 2 coupons (20917) |
| 2071 | Accepted from the guard, defeated the Waddict leader in a solo encounter, and reported back. | 721,874 XP, 10,995 kamas, 5 coupons (20917) |
| 2076 | Accepted from Lilivonne, defeated all three Croquants in distinct solo encounters, and reported back. | 721,874 XP, 10,995 kamas, 3 coupons (20917) |
| 2067 | Accepted from Apou Lhin, looted all ten pictures in two native fights, and delivered them in the museum. | 1,443,749 XP, 21,990 kamas, 3 coupons (20917) |
| 2070 | Harvested the rare ear of wheat, used it to lure Shokipik, defeated it, and delivered the chocolate. | 1,443,749 XP, 21,990 kamas, 3 coupons (20917) |
| 2077 | Looted the proof of combat, gathered the prepared ordinary ingredients, crafted three rations in the vat, delivered a ration to each guard, and reported back. | 1,443,749 XP, 21,990 kamas, 5 coupons (20917) |
| 2057 | Accepted from Lilivonne, fought Kadillak, escorted Brig to Mama Ayuto, and reported to Brig. | 2,887,499 XP, 43,980 kamas, 5 coupons (20917) |
| 2068 | Accepted at level 200, defeated the Priestess of Kao, and reported to Lilivonne. | 5,774,999 XP, 87,960 kamas, 5 coupons (20917) |
| 2065 | Started the hide-and-seek round, found the real Charli, collected the reward, and checked that a second round is unavailable on the same day. | 1,443,749 XP, 21,990 kamas, 3 coupons (20917) |
| 2058 | Looted and handed in ten eggs, performed four oriented emotes, received the first Cacao Dofus, interviewed three workers, defeated the Priestess of Kao, delivered the steward's list items, and passed the gate in disguise. | 5,774,999 XP, 87,960 kamas, 8 coupons (20917) |
| 2059 | Joined the meeting, hid with the Rikiki Wand equipped, solved the floor tiles, accompanied Dadi, escorted Emile out, and defeated both guards. | 2,887,499 XP, 43,980 kamas, 5 coupons (20917) |
| 2060 | Completed the interviews, found the hair, crafted Kole, reached Dadi and read the report, invoked the ritual, met both forms of Kao, and returned to the priestess. | 2,887,499 XP, 43,980 kamas, 5 coupons (20917), 1 blessed candy (20857), 1 final Cacao Dofus (20987) |

The picture fights ran with a temporary loot bonus on the isolated server. The new encounter NPCs for 2071 and 2076 use inferred walkable cells on the quest objective maps.

For 2077, the four ordinary recipe ingredients were prepared on the test character. The fight drop, workshop output, consumption of each ration, and final reward were verified in the client.

The already-counted prerequisite 2056 was prepared in the isolated quest journal for the 2057 test. The new quest itself was completed in the client.

The 2068 test used travel directly to the final room. The lower-level dungeon branches are wired by level and were not played in this pass.

A separate native run selected a decoy, received the failure token, and showed only the wait reply at the starting NPC. The cooldown is held in memory for the server process.

For 2058, the test character received the three ordinary attitudes and the four ordinary resource types as setup. All ten eggs and the three locks of hair were obtained in the client. The disguise uses an existing anonymous Chocomancien look because appearance 1450 is absent from the shipped catalogue. The level-200 dungeon branch was played.

The 2059 test used a prepared Rikiki Wand and 20 ordinary hazelnuts. The native client was reconnected once to recover a dialogue after switching the disguise, and one return to the prison used the isolated travel shortcut after its tile route had been tested. The guard route also accepts walking up to the guard with the required disguise after the first admission.

For 2060, ordinary craft and trade ingredients were prepared. The glue recipe, passage to Dadi, notebook use, chocolate exchange, ritual, destruction of the first Cacao Dofus and award of the final Dofus were verified. One native reconnection resumed the quest after an idle disconnect. The dialogue now also consumes the temporary chocolate marker after invoking the ritual.
