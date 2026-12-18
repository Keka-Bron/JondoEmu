# Frigost review 347

[Review and source links](https://github.com/Keka-Bron/JondoEmu/pull/347#issuecomment-7742823547) for the changes relative to main at c6e95196. The README tracks 228/228 quests in scope. See [verification boundary](#verification-boundary) for the scope of the client runs.

## Changes to replay

- 2011 and 2013. Follow the end of 2012 through Dourak, Volkaragnar, the dragon, both library books, the buyer, the Sram fight, the note and Brikke's forge. Check both pours, the retry path, item 19939 and Dazak's replies. Start 2013 at objective 14288 on that same character. The earlier library and forge checks used prepared characters. A regression test at 14287 reproduced an early start on the book. Both visibility and activation now check the authored start criterion. On both dialogue branches the server test checks refusal without the hammer, then provides the repaired hammer as a fixture. Dazak takes it on 38726. The book (516415) starts 2013 while 2011 waits at 14288.
- 1324, 1910, 2015 and 1322. The fight rows now follow the enemy cards and counts cited in the review. The three 1910 victory checks use the corresponding species. Quest 1320 also uses the photographed groups, including the second Mecanofoux in the final fight.
- 2019. Clicking element 516412 consumes the metal and triggers the ambush after 14299. The enemy roster includes two 5327 and one 5331. Ally 5352 appears in the [guide](https://www.dofuspourlesnoobs.com/les-ennemis-de-mes-ennemis-sont-mes-ennemis.html). The hammer ally 5351 is inferred from spells 10341 and 10342. The axe ally uses 10343 through 10345. Client templates give 9300 HP, which differs from the older picture.
- 592. The [ambush picture](https://www.dofuspourlesnoobs.com/uploads/1/3/0/1/13010384/3025070_orig.png) and [named portraits](https://www.dofuspourlesnoobs.com/epave-du-grolandais-violent.html) identify Harpirate, Fantomalamere, Vigie pirate and Fantimonier. The win mark prevents another ambush.
- 616. The [third trip](https://www.dofuspourlesnoobs.com/faire-le-tas-de-pin.html) gives an example. The [picture](https://www.dofuspourlesnoobs.com/uploads/1/3/0/1/13010384/107997_orig.png) shows one Kaniglou and two Sanglaciers. Both 592 and 616 reproduce the pictured group. Official selection rules and grades remain unknown.
- 656. Check all six bet choices with sufficient and insufficient funds. Verify a single double payout on a win and the loss of the wager on defeat. All six opponents are available. The draw weights and grade selection remain inferred.
- 598. Check that either result ends Maya's quest and only a win grants scarf 12077. For 678 test 14601 on objective 4186. For 1333 test the entrance dial after a previous crossing and on a first visit. Its exact placement and the test for an earlier crossing remain inferred.
- 1318. Judas Sticau's message 14703 supports returning item 14028 on reply 17214 after objective 7269. The claw is needed for 1327.
- 679. Client step 1268 gives objectives 4258 through 4261 with items 11304, 11305, 11901 and 11902, followed by Lesson on 4262. The review confirms the four client drops. No separate guide was used.

## Mechanics requiring client verification

### [L'ombre et la glace (583)](https://www.dofuspourlesnoobs.com/lombre-et-la-glace.html)

The guide requires pure ice and describes six optional exchanges at five NPCs. The client supplies replies 16508 through 16526 and item pairs 13951/13952, 13953/13954, 13955/13956, 13957/13958, 13959/13960 and 13963/13964. The offer uses the full requested stack of four or one fur. Al Shab accepts the two fats separately. The placement on 313 duplicated the existing Mac on 272 in datos/npc_spawns_derived.json. Only the existing actor is needed.

Mac checks the materials on 16507 and collects them on 16506. Closing before confirmation leaves the items intact. If a former version already consumed the first five stacks he accepts the ice and fur alone. That path preserves the prior 13966 baseline and gives 13967 for tanned fur. Mel accepts all six suits on 16527 and leaves the suit available for 1286.

The following thresholds are provisional. The guide links quality to Craquelure. The six increasing client suit qualities are paired by rank with the six SpellLevels for 3449. No source specifies the thresholds.

| Upgraded stacks | Suit | Craquelure grade | Spell level ID |
| --- | --- | --- | --- |
| 0 | 13965 | 1 | 20556 |
| 1 | 13966 | 2 | 20623 |
| 2 | 13967 | 3 | 20624 |
| 3 | 13968 | 4 | 20625 |
| 4 or 5 | 13969 | 5 | 20626 |
| 6 | 13970 | 6 | 20627 |

Server tests check the seven totals, a refusal at three units, interruption, a saved partial hand-in and the spell grade on a wearer fighting beside a helper with no suit. Verify the exchange menus and the actual spell effects in a client replay.

### Convoy delivery (632)

[Albert Lioz](https://www.dofuspourlesnoobs.com/convoi-humanitaire.html) checks the absence of the [cave bounty](https://www.dofuspourlesnoobs.com/on-recherche-fuji-givrefoux.html) and of the four village Givrefoux before reply 8246. The roaming group's defeat suspends replacement of those groups. The [3.1 update](https://www.dofuspourlesnoobs.com/mise-a-jour-301.html) describes the one-hour despawn. The server applies it on a village map load or a presence check, leaving active fights alone. The wanted poster's return restores one group per cleared map. This state lasts for the running world, like the existing bounty timers. A server restart starts a new invasion cycle. A full client replay with other connected players is outstanding.

## Givretest on the isolated graphical client, 16-17 December

The private QA server used the Frigost d16a8cf3 snapshot and separate local ports. The level 200 Cra was prepared with prerequisite quests 624 and 2010. The test tools provided transport between distant maps, dialogue selection, combat commands and raised vitality, strength and intelligence. The character started 2011 from Plenie on reply 38528, passed the gate on element 516269, met Brikke and took 2019 on 38559.

- **2019.** The test supplied the eight monster drops 19936. Mina took them and gave the enchanted metal through her replies. After the first fight the client used 516412. The ambush had eight opponents and the three scouts alongside allies 5351 and 5352, each with 9300 HP. Both fights ended in victory. The server recorded 2,624,999 XP and 43,980 kamas on 2669. The original drops remain unverified.
- **2012.** Brikke continued 2011 on 38569 and 38568, the general offered 38575 and sent the character to the runway on 38576. The kitchen fight gave hot meat. Element 516414 gave the blankets. Junlak accepted both before the three-minute expiry. The last fight completed after three reinforcement waves. Reply 38784 closed 2012 with 2,624,999 XP and 43,980 kamas.
- **2011.** The same journal marked 14272 and talking to Dourak marked 14273. He still had the captive greeting on this run. The later correction uses opening 31883 with two tested branches. The 1869 and 1991 prerequisite chains were prepared through the QA tools. Plenie offered 38541. Kerubim completed 14383, anvil 510497 led to Volkaragnar and 38593 started the conversation that completed 14275. The conversation with Rathrosk and Aisling led to the library. Using 516373 and 516374 opened the two books and credited 14278 and 14384. After returning to Aisling and talking to Rene Gossian, passage 511744 led to the temple room, where 38617 began the five-enemy fight.

The five temple opponents fell on turn five. The bag held exactly one broken hammer (19934) and one note (19989). Using the note completed 14385. Brikke accepted the first bucket via 38635 and asked for two more on 38646. After using 516411 twice, the second attempt ended on 38701. The bag then held one repaired hammer (19939), no broken hammer and no quenching water. Entering the brewery approach credited 14285. Triboulette opened room one on keyring reply 38447. For the dungeon we raised the Cra's stats including MP removal, then played all four rooms through to victory (4, 3, 3 and 3 turns). Dazak won the first attempt in round 13. The defeated character returned to the guardian on map 194779138. The journal was still on 14286, with the same single hammer. Before the rematch, test tools supplied equipment (948, 323, 2469, 7754, 16333, 7245, 6980, 13830), raised vitality, chance, wisdom and MP removal, and restored health. The client equipped the gear for 12 AP and 6 MP. Triboulette offered 38441 to resume in the fifth room.

The client log reported launcher ZaapError messages and a Unity EntityDisplay null reference during the return from the library. Neither blocked this run. Their cause is unconfirmed.

The rematch ended in round 9. Explosive Arrow took out the three guards, the Cra reduced MP and moved away, then pushed Dazak during state 697 and used water spells. The win credited 14286. The 38735 branch through 38726 consumed 19939 and credited 14287. Reading 516415 opened [La bible des rancunes](https://www.dofuspourlesnoobs.com/la-bible-des-rancunes.html) with 14288 pending.

- **2013, 14316 to 14318.** Plenie, the mayor and the banker accepted replies 38740, 38805 and 38807.
- **14324 to 14331.** Met Ystrion, returned Shea's keepsake, checked the crate, collected the tools and used 516413 again. The original map had two Ystrions. After reloading the corrected placements the client clicked the single NPC on cell 371 from cell 356, then selected 38823. The server changed actors but the screen kept the old actor. Leaving via 516406 and returning via 516407 made the crate clickable. The later server fix has a wire test for removal followed by appearance. Picking up the crate gave 19947 and Deor accepted it on 38749.
- **14319 to 14323 and 14315.** Test tools supplied twenty each of bought provisions 11510, 11503, 11568 and 11370 and monster drop 19942. The entrance ambush ended in round 2. Triboulette offered 38624. Opening Umo's dialogue had already taken the bread and credited 14321 through 14323, so 38813 failed on 14320. The treasurer took the chest on 38811 and the king accepted 38739 but could not yet offer 38738. After reloading the corrected rows, Umo credited the remaining 14320 on 38813 and step 2663 paid 2,624,999 XP and 43,980 kamas. No replacement bread was supplied. The old run still had pizza and drink. Fresh delivery, rejection at 19 drinks and previously credited bread are covered by protocol tests.
- **2011, 14288 to 14290.** Finishing 2013 credited 14288. The king accepted 38738 and 38737. Leaving on 38736 and talking to Plenie through 38743 completed 2011. Step 2661 paid 5,249,999 XP and 87,960 kamas. The journal then listed 2011, 2012, 2013 and 2019 as finished.

### [Retour vers le present](https://www.dofuspourlesnoobs.com/retour-vers-le-preacutesent.html) (1592)

Prepared prerequisite 1591 and used QA transport between the outpost, Sufokia and Major Qiu. Doc accepted 22949, 22948 and 22947. Hou supplied screwdriver 15871 on 22951 and Qiu supplied bag 15872 on 22952. Doc took the bag on 22953. Test tools supplied ten monster drops 15879. Doc took all ten on 22954. Reopening the dialogue and choosing 22955 finished the quest with 1,618,217 XP and 16,780 kamas. The screwdriver remained in the bag despite message 19258. The fix is covered by a server test for nine and ten fragments. A fresh client verification of that removal is pending.

### [Un ami qui ne vous veut pas que du bien](https://www.dofuspourlesnoobs.com/un-ami-qui-ne-vous-veut-pas-que-du-bien.html) (597)

Prepared prerequisites through 596 and 624. Used QA travel to the village, dungeon entrance and gathering maps. Baka started the quest through 8660 and 8661. Professeur Xa opened the caverns on keyring reply 8475, also starting 625. The equipped Cra won each of the four elemental rooms in one round after using lobby doors 458477, 458478, 458480 and 458481. Walked through the empty rooms to Francis, selected 8662, then returned to the village for 8663.

Albert was absent with 4421 done and neither 632 nor 683 active. Reloading the corrected spawn allowed 8666 on the same save, followed by Asselo's 8667. With the lumberjack trade raised to 200 the character harvested 41 aspen wood on six maps. QA supplied ten of each monster drop 12047 to 12053. Asselo accepted 8668 first, then 8665 consumed exactly 35 wood and the leather. Both delivery orders also pass server tests.

Xa offered 8976, resuming in the second room. After walking to the fourth room and giving Francis the supplies on 8669, entering the fifth credited 4433. The client retained a dialogue panel from Xa after the QA dialogue calls. Clicking its reply cleared it. Left without fighting the optional Kolosso. Moira and Grobidet accepted 8670 and 8671. Step 1286 paid 5,053,943 XP and 79,760 kamas. The journal marked 597 finished.

### [Maya la belle](https://www.dofuspourlesnoobs.com/maya-la-belle.html) (598)

After 597 the test tools finished prerequisite 625, which had started during the rescue. This skips the Kolosso for that prerequisite. Albert offered 8691 and 8692. Used QA travel to the hive exterior, the honey outlet and the village. From the entrance at 54165323 the client went inside on 458485 and used the internal passages to reach Willy on 62129672. Replies 8693 and 8694 led to the pipes.

- Used 458776, 458778, 458777, 458780, 458779, 458782 and 458781. The journal credited all fourteen discovery and interaction objectives. A batched return trip sent one use too early. The same passage worked when used again from its own map.
- Maya accepted 8696. Using the controller on 458783 credited 4453. The outside map credited 4454. Albert took 8697, then Willy took 8698 and credited 4457. Used 458360 to reach the summit.
- Maya's reply 8699 started a solo fight against three 8241 with 3,800 HP each. In round one the equipped Cra moved from 304 to 301, cast 32465 and hit all three with 32445 on 268. The journal marked 598 finished and the bag held one scarf 12077. Step 1289 paid 5,053,943 XP and 79,760 kamas. Only the server tests exercised the defeat branch.

### [Gromeo et Ginette](https://www.dofuspourlesnoobs.com/gromeacuteo-et-ginette.html) (634)

The level 200 Cra opened 8024 and 8023 with Ginette in the evening, then spoke to the captain, the sailor, Ginette again and Eric. Used QA travel to outdoor maps and the doors to reach the lighthouse, the alchemist and the dispensary. After 8035, the six-monster group in the forest on 54169911 included a Kaniglou. The Cra won in round three with 32437, 32445, 32438 and 32456. Item 34276 equipped itself in position 27 and was gone after 8036. Paisse gave 11406, 457722 gave 11407 and the alchemist trade raised to 200 yielded three snowdrops on 457662. QA supplied bought catnip 1324. Eric accepted 8038. Found Ginette at 54170408 after 21:00, met Alit and entered the Capoue home. Returning after 8045 started the three-brigand fight, won in one round with 32445 and 32435.

Gromeo accepted 8046. From the library entrance on 212862982, used 523133, 523134 and the newly connected 523137. A stale dialogue bubble from the captain and a Unity NpcDialog.PositionBubble error prompted a reconnect on the same save. The paper on the right wall sent InteractiveUseRequest 539678 and credited 3949 with one file 11412. Used 523136, 523135 and 523132 to leave. The server test also checks that descending first cannot give the file.

Robin accepted 8048. After entering the prison through 459536, Heike and Gemfe offered 8049, 81734, 81736 and 81735. Used 480938 to free Heike. Met her at the boat, gave her papers to Gromeo, visited 54166846 and started the Kanimodo fight through 8055. The Cra used 32465 and 32435 in round one, taking all 3,700 HP. Ginette closed the quest with 7846 at 54170408. Step 1192 paid 3,971,945 XP and 38,960 kamas.

### Mine de Sakai (648)

Used QA transport to 54159661. Hywan's keyring choice 8146 entered the mine on 57934593 and automatically started 648 at step 1207 with 4009 pending. The equipped Cra won each of the first four rooms in round one, using 32445 on cells 270, 289, 258 and 221 respectively, with 32435 or 32437 for the remainder.

In [Grolloum's room](https://www.dofuspourlesnoobs.com/donjon-de-la-mine-de-sakaiuml.html), 32445 on cell 176 eliminated the three escorts. After moving out of melee, the boss cast 2403 to revive 2932, then 2401. In round ten Pas chasse (32464) took the Cra to 369. Fleche de barrage (32443) moved Grolloum from 354 to 340 beside the zombie on 326. Fleche d'immobilisation (32436) killed the zombie, then Fleche glacee (32435) removed the boss's 15,000 HP. The victory took the client to 57939713, cell 297. Hywan offered 8147 on line 8154. Choosing it finished 648 and returned the character to 54159661, cell 268. No separate step payout appeared in the log.

### [Piwates des sept mers et demies](https://www.dofuspourlesnoobs.com/piwates-des-sept-mers-et-demies.html) (697)

QA set Bonta on the test character, prepared alignment quests 55 through 84 for level 30 and used travel to the agent and the wreck. Michele offered 8672 for 694, then 16269 and 16267 for 697. The client catalogue requires 621, alignment above 19 and 4519 pending. The server allowed that offer before 696, which the guide lists as a prerequisite. QA prepared 695 and 696 before the dungeon. These preparations left 4517 and 4518 unchecked. No objective of 697 was prepared.

The guardian's 8215 used the keyring and also started 688. All four rooms ended in round one, using Explosive Arrow on 242, 256, 329 and 242 respectively. In the last room it took out the three escorts on 185. The Cra moved to 244. Hamrack cast 2618 from 202 on Ben at 187. In round two the Cra moved to 202 and 32435 removed Ben's 10,000 HP. The journal credited 4531 and 4532 on arrival at 56365058. Returned on 8216 and gave the report on 16263. Step 1312 paid 4,430,999 XP and 50,960 kamas. The journal showed 697 finished and 4519 credited in 694.

### [Pour qui sonne le glagla](https://www.dofuspourlesnoobs.com/pour-qui-sonne-le-glagla.html) (698)

After 697, Michele offered 16272 and 16270. Prerequisite 622 and the Bonta level were prepared. Used QA travel to the outside of the cave, entered through 458095 and used the keyring on 8219. This also started 689. The five preliminary fights ended in the first round, using 32445 on 218, 93, 214, 176 and 178.

In the [Obsidiantre fight](https://www.dofuspourlesnoobs.com/hypogeacutee-de-lobsidiantre.html), 32445 on cell 183 took out the three escorts. In round two the Cra moved to 199 and cast Fleche de dispersion on 172 to push himself against the boss at 212. The collision triggered 676 and 32435 finished the boss's remaining 10,967 HP. The journal showed 689 finished and both 4534 and 4535 credited on 57157377. Left on 8220, returned to the agent via QA travel and reported on 16263. Step 1313 paid 4,564,055 XP and 57,560 kamas. The journal showed 698 finished and 4520 credited in 694.

### [Chaud du S.L.I.P.](https://www.dofuspourlesnoobs.com/chaud-du-slip.html) (678)

QA reset the prepared prerequisite 596 and credited only its earlier objectives 4170 through 4176. Entering through 458095 and 504265 at night credited 4177 in 596. Surlah offered 8422. No objective of 678 was prepared. Talked to Lulu, Lebar and Lesson. Bowisse took the seven QA-supplied stacks on 8425, then gave 11849 on the second visit via 8426. Used 519885, went through 510227 and used 510226. The journal showed 4180 and 4181 and the bag held two 11847.

Used the keyring on 7703. The four preliminary rooms ended in round one, using 32445 on 242, 344, 330 and 270. Removed all eight pieces of gear in the client and equipped only a QA-supplied Slipwaii (14601, slot 3). The Cra entered the Royalmouth fight with 7 AP and 3 MP. The first push against a wall killed the Cra. Objective 4186 stayed pending and the guardian offered 8964 to resume in the last room. On the retry, 32445 on 243 killed the three escorts. In round three the Cra moved to 398 and used 32443 to push the boss from 354 to 340 without a collision. Spell 32435 removed its 7,200 HP. The journal credited 4186 and finished 686. Restored the original equipment before using a QA-supplied key (11177) on 8218.

In the Hypogee the five preliminary wins followed the same route as 698. In round two of the boss fight the Cra pushed himself into the boss from 199 with 32428 on 172, then needed two casts of 32435 on 212 for 10,454 and 513 damage. Picked the third plant with 458363 on the exit map. Asselo took the three plants for the perfume on 8423. Returned to 57279745 at night via 458095 and 504265. Gave the perfume to Lulu on 8424, spoke to Lebar, delivered the new model to Lesson on 8427 and reported to Surlah on 8428. Step 1260 paid 4,874,771 XP and 71,960 kamas. The journal showed 678 finished and 4178 credited in 596.

### [Mutinerie chez les Armutins](https://www.dofuspourlesnoobs.com/mutinerie-chez-les-armutins.html) (1322)

Prepared 626 after the earlier 598 run. Started 1325 with Mina on 17176. Spoke to Darwin, Karla, the Baron and Mina for 7233 through 7236. Started 1322 via 17448, 17447 and 17446. QA travel took the Cra between maps. Followed Merrin's three replies, took the candle from Karla and used 480615. Merrin let the Cra keep the crate on 17456, then took it on 17460 after Judas's replies 17458 and 17457. Reopened the conversation for 17461. The ghost returned the crate on 17462. Found Kasper on 163082, returned to the site, handed the crate to him on 17472 and reopened for 17476.

Kasper (3433) faced Stalak, Karkanik, Verglasseur, Ventrublion and Frimaraudeur, all grade zero. The first attempt ended in defeat in round eight. The journal kept 7404 through 7414. After a QA heal and travel back, Kasper offered 17476 again without another crate. Placed the Cra on 387 and moved to 371 to draw attacks away from Kasper. Used Liberation, Survival Beacon on 385 and 275, Dispersion Arrow on 328 and Cawwot on 285. The Cra had 1,566 HP at the start of round eleven. Fight 1050 logged the protected ally reaching his turn that round and the journal credited 7415. Spoke to Kasper on 17477 and Mina on 17478. Step 1949 paid 5,249,999 XP and 87,960 kamas. The journal showed 1322 finished and 7240 credited in 1325.

### Au-dela du mur (1323)

After the four subquests of 1325, spoke to Mina for 7241 and to Hazieff for 7243 during 1326. Accepted 17564 and 17563. Reported to the Baron on 17566. Used Andre's 16964 for the first visit to [Nileza's Laboratory](https://www.dofuspourlesnoobs.com/laboratoire-de-nileza.html). This also started 1309. Both 1323 and 1326 were active. The four preliminary fights ended in round one, using Explosive Arrow on 243, 297, 241 and 216. Used 480678 before attacking the last group and checked 7470 in the journal. Cast 32437 on 243. Nileza lost 6,544 HP and swapped cells with the Cra (214 and 328). Killed the remaining escort on 217 and finished the boss using 32438 on 328 in round one. Talked to Nileza on 17567 and completed the separate dialogue for 7318. Left via 17538.

Hiroze gave the next lead on 17574. Searched the warehouse with 480679, spoke to Domie and the Baron, and used the suit and 480582 for Hazieff. Took the invitation on 17621 and used 17984 and 17983. Interviewed 2063 through 2066 and left on 17863. Noo's conversation led to the bastion. Used 17652 on 108004876. Defeated 3438 with 32435 and 32436 on 431, then 3437 with 32437 on 471 and a second-round 32435 on 402. Spoke to the spirit on 17653, reached the phoenix on 111150345 and used 17655 and 17654. Reentered the furnaces via 480582 and reported on 17656. Step 1950 paid 5,249,999 XP and 87,960 kamas. The journal showed 1323 finished and 7244 credited in 1325.

### [Crise d'ex-Emma](https://www.dofuspourlesnoobs.com/crise-dex-emma.html) (1324)

Talking to the Baron credited 7245. Replies 17832 and 17833 started 1324. Collected Mina's biscuits, gave them to Eric and spoke to him again. Reported to Mina, found Idrissa, reported to the Baron and questioned Ness, Darwin and Karla before returning on 17846. QA travel went directly to 112461066 and 112592142. Quest 1309 was still underway, so this run does not verify the normal tower access prerequisite. Picked up the notes with 480692.

On 17847 the board showed Emma (3440) and one each of 3441 through 3444. In round one, used 32445 on 213, 32435 on 202 and 32437 on 269. The last hit killed 3444 but took no HP from Emma. In round two 32435 removed the new summon 3445 and the remaining Granduk. Emma still had state 56, which expired before round three. Spell 32435 then removed her 5,500 HP on 188. The bag held one 14253. Two Emma sprites were visible on the return map. Spoke to 2034 through 17854, then handed the evidence to the Baron on 17859. Step 1951 paid 5,249,999 XP and 87,960 kamas.

### Les derniers rescapes (1325)

Started this quest before 1322 as described above. No subquest of 1325 was credited by the QA prerequisite tool. In 1319, took Darwin's 17211 and 17210, used 480579 and read item 14173 before speaking to Imagarihs. Biofiente (3423) fell to two casts of 32435 on cell 205 in round three. Collected the leaves with 480580, got the petals from Bisale and supplied five 14174 drops via QA. Eric took the ingredients on 17245 and Imagarihs accepted the antidote on 17247. Darwin's 17248 credited 7237. QA saw two copies of 2031 on 110892036, at 329 and 356. The duplicate did not block the hand-in.

In [Moteur a explosion](https://www.dofuspourlesnoobs.com/moteur-agrave-explosion.html) (1320), Karla offered 17263 and 17262. Escorted Idrissa after 17264. Entering 108796187 started the pictured Merulor and Mecanofoux fight. Used 32438 on 148 and 32437 on 118 in round one, then searched with 480584. Freed Idrissa via 17267 with 32445 on 402 and 32435 on 385 in round one. Used 480587 and 480586 and brought both crates back on 17270. On 17290 the final board showed two Mecanofoux and one Merulor. Spells 32438 on 174 and 32445 on 128 removed two. The last Mecanofoux fell to 32456 on 172 in round two. Karla took the report on 17292. The journal credited 7238.

In 1321, spoke to the Baron, Ness, the pilot, the tannery witness and the pilot again. Questioned Walter, Germain and Valy, entered the cellar, searched via 17435 and chose 17439 after talking to the servant. Took the stuffed cat on 17443, handed it to the Baron on 17444 and saw 7239 credited. The journal now held all four of 7237 through 7240.

Mina credited 7241 after the four returns. The client runs of 1323 and 1324 above credited 7243 through 7246. Mina's 17860 then closed 1325. Step 1925 paid 6,299,999 XP and 105,552 kamas. The journal showed both 1324 and 1325 finished.

### [L'ombre et la glace](https://www.dofuspourlesnoobs.com/lombre-et-la-glace.html) (583), prerequisite run

Prepared 581 and 582, then started at Mac on 16505, 16504 and 16502. Supplied four of each monster drop (13951, 13953, 13955, 13957 and 13959) and three each of 11248 and 11229. Took the fur via 480512 and made pure ice with the second recipe at 480511. Completed all six exchanges with 1280, 1278 (twice), 1360, 1253 and 1298. Mac took the ingredients on 16507 and 16506 and gave 13970. Selected Mel in the client because the dialogue helper targeted a different instance of 1273. Reply 16527 credited 7149. Waldos accepted 17340 and 17339 and 583 moved to finished. This checks the maximum tier. The thresholds remain inferred.

### [Chaud et froid](https://www.dofuspourlesnoobs.com/chaud-et-froid.html) (1326)

Prepared Bonta prerequisites 710, 1317 and 1318 by QA. Cantile offered 17221, 17220, 17224 and 17223. After Mina, arriving on 111284486 credited 7275. Took the damaged suit via 480581, spoke to Liymenske and supplied three of each drop (14031 through 14033) via QA. Returned through 17254, 17253 and 17252. Element 480582 refused entry while 14030 was in the bag. Equipped the suit in the client (slot 6), used the same element and arrived on 111286022 at 430. Hazieff's conversation credited 7281 and 7243 in 1325. Returned to Mina, then used the cross 480583 on 111150348. Spell 32435 on 310 killed the 11,000 HP spirit (3424) in round one, and the bag held one 14034.

Collected six shoots via 480589, 480591, 480590, 480588, 480593 and 480592. The bear gave the wax on 17278. Mina took it and the shroud on 17280. Entered via 480582 again, delivered the earplugs and finished Hazieff's dialogue through 17291. Returned to Mina on 17294. QA travel took the character to 111673344 for the first conversation through 17299. Leaving via 505527 before weaving incorrectly credited 7303 and locked out the character. Changed the arrival to require 14038 without consuming it. The guardian now reopens for that older state. After the content reload, reentered via 17069, supplied five stacks of three materials via QA and opened 480598. Selected the recipe and crafted the veil using the client. The bag held one 14038. Exited via 505527 and got Cantile's message on 17307. Read 14193. The negative and positive exit cases are covered by server tests. The client run used the recovery path.

Reached Nileza after the dungeon in 1323. Replies 17319 through 17309 credited 7318. Left through 17538 and spoke with Andre. The original conversation lacked a return option. Reloaded the corrected content on the same save. Reply 17334 returned to 109577731, then exited again via 17538. Entered Sylargh's first room via 16969. Used QA travel to leave the room and QA supplied the three monster drops (14039, 14040 and 14041). Their acquisition from the bosses was not tested. Went back through 17334 and handed them over on 17320. The journal listed 1326 as finished and Nileza offered 1327.

### [La machine a demonter le temps](https://www.dofuspourlesnoobs.com/la-machine-agrave-deacutemonter-le-temps.html) (1333)

Started through 17570, 17571, 17569 and 17568, then completed Docteur Hou's conversation on 17575. Used 474854 and 474855. The session disconnected, and a return to 99090955 still had 7418 pending while the client screen was black. Completed both tile rooms with simulated players (five then six) on the plates, using 474861 / 474860 and 474862 / 474857. Dismissed the helpers. Henual was absent with 7418 still pending. Reconnected in the entrance and 7418 registered, then the unlocked dial took 81523 to 99094027. Henual accepted 17581, 17584 and 17583. Supplied the monster drops via QA (one 14236, twelve 14237 and two 14238). Handed them over through 17589 to 17585.

Entered the tower via 480680, 486800 and 486798. Placed the stabilizer with 480683. Used QA travel between tower floors. Won all three fights solo in round one, each with 32465 and 32437. On 112592134 walked to 233 and targeted 333 for 8200. On 112461068 targeted 166 for 9900. On 112461062 walked to 369 and targeted 477 for 8661, then 32445 on 477 for the remaining 2339. Activated 480683 and returned to Hazieff through 480582 with the suit equipped. Reply 17573 moved 1333 to finished.

### [Le givre des revelations](https://www.dofuspourlesnoobs.com/le-givre-des-reacuteveacutelations.html) (1327)

Restored the carryovers 14018, 14165 and 14028 from QA-prepared prerequisites 1317 and 1318. Used the veil crafted during 1326. Accepted the quest from Nileza through 17328, 17326, 17327 and 17325. Took 480680 at the foot of the tower, then 486800 to 112460034 with 1309 still active. Returned via 486799, read 480684, used QA travel to the upper floor and read 480685. Returned via Andre on 17334. Nileza accepted the readings on 17490. Used the suit and 480582 for Hazieff, who supplied 14146 on 17491. Reconnected with 7459 complete. Waldos opened 14802 for 1286 instead of offering 17336 for the mine. Added a more specific opening before that optional quest and reloaded. Reply 17336 took the character to 111674368 without starting 1286. Equipped the pick in slot 1 and mined via 480677. Delivered to Hazieff on 17495. Returned through 17334 and got the flask on 17499. Used 17069, then spoke to all three Nordes through 17503, 17510 and 17519. Left through 505527. Completed 1333 before continuing here.

Dorléans accepted 17822 at the dungeon entrance. The emulator sent the character through fourteen preliminary rooms in sequence. Won them all in round one, using 32437 and 32435 with 32465 or 32445 on the first nine boards, three casts of 32435 plus 32455 when surrounded on the tenth, and area attacks in the last four. On 112203523 the first attempt ended on the Count's glyph. Resumed via 17824. In the second attempt the switch at one cell removed invulnerability but 3651 killed the Cra. Resumed again through 17824.

On the winning attempt 32435 killed the three attendants on 160, 161 and 281. Moved to 260 in round two. In round three, with the Count in state 7153, stepped to 272, summoned 32474 on 298 and hit 246 with 32436. The Count switched with the beacon and lost invulnerability. Moved to 260 and dealt 14946 with 32438. The carrot in round five missed the reflection cell. In round seven walked to 318 and summoned 32474 on 316 opposite the Count at 320. Hit him with 32436 and finished him with 32435 on 316 for 6531. The journal credited 7497.

On 112204547 used 17547, 17546 and 17545, took the sample with 480689 and continued through 17549. The Bonta character got 7488 automatically. The dialogue helper then selected the hidden Djaul instance for 2049. Consolidated the two overlapping sets of summit spawns and reloaded. Djaul at 342 accepted the conversations ending with 17625 and 17610. Jiva at 329 accepted 17686, 17685 and the conversation through 17669. Both the journal and the server recorded completion. The other alignment was not replayed.

## Verification boundary

The server tests exercise individual transitions from prepared quest states. The run above never restored steps in 2011 or 2013. Repeat with all fixes loaded from the start to verify the new Dourak dialogue, the immediate crate appearance and a clean banquet hand-in together. The [15 earlier revalidation cases](../frigost-targeted-revalidation.json) all reached completion on this test character. The records above include preparation and recovery steps. In particular 1324 used direct travel into the tower, and 1327 later used its entrance. These are assisted runs across several content revisions. The README count describes coverage of the island, not a fresh replay of all 228 quests.
