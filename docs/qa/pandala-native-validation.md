# Pandala Island validation

The tracker records the upstream baseline of 31/55 pending a sourced client replay of the quests proposed in PR #322.

## Présence d'esprits (2157): OPEN

- Client 3.6 quest catalogue: step 2813 lists the encounter objectives and the final report to Surivitna. It lists item 23307 (Diplôme spirituel) as a reward.
- [Dofus pour les noobs guide](https://www.dofuspourlesnoobs.com/presence-d-esprits.html) describes the 21 official encounters.
- [PR #322 review](https://github.com/Keka-Bron/JondoEmu/pull/322#issuecomment-7741433104) identifies the removed bindings for objectives 16635, 16637, 16638, 16699, 16640, 16641, 16642, 16643, 16644, 16646, 16647, 16648, 16649 and 16650.
- These objectives remain in the catalogue. They still require the official interactions before the quest can be played through to the reward.
- Not tested in the client after this change: the quest from acceptance through rewards.

## Targeted client checks after the review

- Quest 2202, secret garden, map 211290112. Loaded a test character after objective 17065. The client loaded the contributor statues and the server sent Orukam (6047) on cell 472, beside the upstream statue on 471.
- Quest 2199, Grobe, map 206963205. Loaded a test character after objective 17092 and selected Vonbartroth's reply 58487 through the test harness with a client connected. The client entered fight preparation with two Noyees maudites (6581) and two Ames a la derive (6582). The check ended during preparation.
- These checks began at saved objectives. The tracker remains at 31/55.
