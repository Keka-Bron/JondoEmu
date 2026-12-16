# Pandala Island validation

The Pandala tracker lists all 55 quests (55/55). The upstream baseline was 31 validated quests before PR #322. This report records the client evidence for the corrections.

## Présence d'esprits (2157): OPEN

- Client 3.6 quest catalogue: step 2813 lists the encounter objectives and the final report to Surivitna. It lists item 23307 (Diplôme spirituel) as a reward.
- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/presence-d-esprits.html) describes the 21 official encounters.
- [PR #322 review](https://github.com/Keka-Bron/JondoEmu/pull/322#issuecomment-7741433104) identifies the removed bindings for objectives 16635, 16637, 16638, 16699, 16640, 16641, 16642, 16643, 16644, 16646, 16647, 16648, 16649 and 16650.
- These objectives remain in the catalogue. They still require the official interactions before the quest can be played through to the reward.
- On the private server, the real client opened the quest through Surivitna and completed the initial objective 16630 at the library. It received item 23317 from Dikoyokai. Reconnecting with the same test character confirmed one notebook in the inventory.
- Reference reward in the guide: 4,311,804 XP, 44,760 kamas and the Diplome spirituel (23307 in the client catalogue). The earlier PR description reported 4,311,803 XP on its superseded route. The corrected route has no new payout verification.

## Tant de mots et si peu de temps (2203): OPEN

- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/tant-de-mots-et-si-peu-de-temps.html) identifies the offering encounters as the source for items 23892 and 23893. The reviewed rows do not supply a playable acquisition path for these items. Objectives 17075 and 17076 and the dependent exchanges remain unverified.
- On the private server, the test character entered the Paper Kingdom, used the prepared Kirim and received transformation item 23556. Kigob started the quest through his existing conversation. The journal showed eight open objectives.
- The client catalogue identifies all eight collection objectives in step 2861. The source notes on the existing ordering rows cover all eight objectives, including 17075 and 17076. The collection ordering does not provide either item.
- Existing reply 58360 of NPC 6013 takes item 23892. Reply 58378 of NPC 6121 takes item 23893. Both exchanges are part of objective 17079. The missing offerings therefore also block completion of the samurai collection.
- Reference reward in the guide: 5,250,000 XP, 87,960 kamas, one Diplome de Poete and one Recueil de feuilles fanees. No payout was recorded after the review.

## Main dans la main (2200): WRITTEN

- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/main-dans-la-main.html) puts the priest's permission before the lemonade handoff and the conversation with the Grandapan after it. Client 3.6 attributes handoff reply 56987 to priest 5955 and wake-up reply 57369 to the Grandapan 5796.
- The two Ether visits now keep their existing dialogue branches separate. The first ends with the tavern instruction (43601, objective 16974). The second reaches the lemonade explanation (43602 and 43603, objective 16978). The guide describes the tavern instruction in the first visit and the priests' difficulty waking him in the later visit. The intermediate replies were inferred from the client lines and then replayed in the client through both Ether visits.
- A server integration test starts at the saved prayer-room objective, closes the priest dialogue after permission and opens it again to hand over the lemonade. It checks that only one item is spent and that the Grandapan's wake-up reply stays hidden until the handoff.
- A fresh character on the private server entered the real client. The prerequisite chain ending in quest 2180 was completed with the test tools, the two prerequisite items were supplied, and the character was moved to the Ether. The character accepted 2200 through the Imagiro and Orukam conversations. The first Grandapan conversation displayed the tavern instruction and completed only objective 16974.
- The guard and Anatakwa conversations ran on their own maps. In a separate client session, the tester selected the challenge panel and clicked Ready in the client. The Yokai entered its first turn at 1 HP. The test tools provided the equipped healing weapon and moved the character into range. A weapon attack raised the Yokai from 1 to 111 HP. A later test with raised Vitality and Intelligence won in 16 turns using the same weapon. After the client acknowledged the end of the fight, the server awarded one engraved mug (23735). The guard accepted it, the client loaded the tavern, and objective 16975 completed. With map travel assisted by the test tools, the Grandapan and priest dialogues in the prayer room and the second Grandapan dialogue in the Ether then completed objectives 16976 through 16978. With one test-supplied lemonade in the bag, the client replay reopened the priest dialogue, consumed exactly one unit, woke the Grandapan and received the strong beer recipe (objective 17078). With test-assisted travel, entering the brewery then completed objective 16981 and put the native client in placement for the solo fight against Sumowa. That fight was not completed in this replay.
- The catalogue lists objective 16995 between the Grandapan's handoff and speaking to the goddess. There was no binding to complete it. The new objective binding requires objective 16994 and completion of Deux souffles, une inspiration (2201). The engine checks that criterion after later progress and on map arrival, including for a character who already finished 2201. The source is the guide's two-breaths section and the existing 2201 handoff.
- In the prayer room, the goddess now becomes visible during 2200 only after the two breaths objective 16995. An automated test checks visibility before and after that objective and covers the existing post-quest and 2202 appearances. The client replay also confirmed the goddess was absent during the early prayer-room visit. The guide places Keltra's appearance after the player speaks to the goddess.
- A second headless server check loaded an older journal with 2201 already finished and objective 16995 still pending. Entering the prayer room ticked 16995 and showed the goddess. Without 2158, her last dialogue refused to proceed and 2200 stayed active.
- In a headless server replay, a separate level-200 character started just before Grandapan's last dialogue in 2201. The earlier objectives and the 2158 prerequisite were preloaded, and four inventory items were supplied. Closing 2201 automatically ticked 16995, made the goddess visible and kept Keltra hidden until the first goddess dialogue. The last goddess dialogue finished 2200. The balance rose by 87,960 kamas and the bag gained two units of item 24090. Step 2857 logged 5,249,999 XP. The guide lists 5,250,000 XP, 87,960 kamas and two beers. The single-XP difference follows the shared reward formula's float bonus and truncation, which also matches captured rewards elsewhere. The native client startup timed out during this pass. Sumowa's victory, the intermediate brewery objectives and the final payout in the client remain unverified.

## Passage evidence

- The WorldGraph 2.73 data confirms the connections for elements 520117 and 520366. Their arrival cells are inferred from the reverse element.
- The Paradoxical Garden connection on element 520857 remains open for review. The guide documents the quest item's teleport to the garden. Neither that account nor the available WorldGraph row confirms the separate passage.

## Targeted client checks after the review

- Quest 2202, secret garden, map 211290112. Loaded a test character after objective 17065. The client loaded the contributor statues and the server sent Orukam (6047) on cell 472, beside the upstream statue on 471.
- Quest 2199, Grobe, map 206963205. Loaded a test character after objective 17092 and selected Vonbartroth's reply 58487 through the test harness with a client connected. The client entered fight preparation with two Noyees maudites (6581) and two Ames a la derive (6582). The check ended during preparation.
- These checks began at saved objectives. The final rewards still need to be verified in the client.
