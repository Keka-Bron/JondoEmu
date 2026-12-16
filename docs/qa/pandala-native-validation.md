# Pandala Island validation

The Pandala tracker lists all 55 quests (55/55). The upstream baseline was 31 validated quests before PR #322. This report records the client evidence for the corrections.

## Présence d'esprits (2157): OPEN

- Client 3.6 quest catalogue: step 2813 lists the encounter objectives and the final report to Surivitna. It lists item 23307 (Diplôme spirituel) as a reward.
- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/presence-d-esprits.html) describes the 21 official encounters.
- [PR #322 review](https://github.com/Keka-Bron/JondoEmu/pull/322#issuecomment-7741433104) identifies the removed bindings for objectives 16635, 16637, 16638, 16699, 16640, 16641, 16642, 16643, 16644, 16646, 16647, 16648, 16649 and 16650.
- These objectives remain in the catalogue. They still require the official interactions before the quest can be played through to the reward.
- Reference reward in the guide: 4,311,804 XP, 44,760 kamas and the Diplome spirituel (23307 in the client catalogue). The earlier PR description reported 4,311,803 XP on its superseded route. The corrected route has no new payout verification.

## Tant de mots et si peu de temps (2203): OPEN

- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/tant-de-mots-et-si-peu-de-temps.html) identifies the offering encounters as the source for items 23892 and 23893. The reviewed rows do not supply a playable acquisition path for these items. Objectives 17075 and 17076 and the dependent exchanges remain unverified.
- Reference reward in the guide: 5,250,000 XP, 87,960 kamas, one Diplome de Poete and one Recueil de feuilles fanees. No payout was recorded after the review.

## Main dans la main (2200): WRITTEN

- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/main-dans-la-main.html) puts the priest's permission before the lemonade handoff and the conversation with the Grandapan after it. Client 3.6 attributes handoff reply 56987 to priest 5955 and wake-up reply 57369 to the Grandapan 5796.
- The two Ether visits now keep their existing dialogue branches separate. The first ends with the tavern instruction (43601, objective 16974). The second reaches the lemonade explanation (43602 and 43603, objective 16978). The guide describes the tavern instruction in the first visit and the priests' difficulty waking him in the later visit. The order of the intermediate replies was inferred from the client lines; it still needs a client replay.
- A server integration test starts at the saved prayer-room objective, closes the priest dialogue after permission and opens it again to hand over the lemonade. It checks that only one item is spent and that the Grandapan's wake-up reply stays hidden until the handoff.
- Catalogue step 2857 lists two units of item 24090 (Biere du ninjawa). The guide lists 5,250,000 XP, 87,960 kamas and two units of that item. No final payout has been replayed in the client after this review.

## Passage evidence

- The WorldGraph 2.73 data confirms the connections for elements 520117 and 520366. Their arrival cells are inferred from the reverse element.
- The Paradoxical Garden connection on element 520857 remains open for review. The guide documents the quest item's teleport to the garden. Neither that account nor the available WorldGraph row confirms the separate passage.

## Targeted client checks after the review

- Quest 2202, secret garden, map 211290112. Loaded a test character after objective 17065. The client loaded the contributor statues and the server sent Orukam (6047) on cell 472, beside the upstream statue on 471.
- Quest 2199, Grobe, map 206963205. Loaded a test character after objective 17092 and selected Vonbartroth's reply 58487 through the test harness with a client connected. The client entered fight preparation with two Noyees maudites (6581) and two Ames a la derive (6582). The check ended during preparation.
- These checks began at saved objectives. The final rewards still need to be verified in the client.
