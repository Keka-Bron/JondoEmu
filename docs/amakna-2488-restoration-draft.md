# Kingdom of Amakna — quest 2488 restoration draft

Historical development notes. Earlier incomplete checkpoints are superseded by the native completion report [amakna-quest-validation.md](amakna-quest-validation.md). Local-only QA accelerators mentioned in these notes are not part of the upstream contribution.

This is an incomplete extension of the 2487 restoration. The initial draft status is preserved below; see the native QA follow-up for the actual deployed and tested stages. Kingdom of Amakna is now 37/38.

Implemented: quest acceptance from Epuop Tik using the actual step dialogue 54032; Amine's directions; lunar-pebble-gated book interaction (candidate element 534954); Maïmane's invocation and actual sigil item 28688; all eleven sigil objectives marked independent after the introduction; Rosal's invocation through Wanakotoba with prerequisite 2164 and the rose's dialogue, including refusal and the grant of item 28693.

Known outstanding work: exact visual identification of the book, all inferred actor cells and dialogue edges, the remaining ten sigil routes and their distinct mechanics, Ménologium crafting and blessings, the healing Dofus and astral Silvosse encounter, reward 7014 and complete native testing. The book requires possession of item 13366; whether it is consumed still needs verification. No placeholder sigils are awarded.

Regression run on this draft: 928 Content/Quests tests passed, zero failed. No native completion credit.

References: https://www.dofuspourlesnoobs.com/qui-nous-protege-du-protecteur.html and https://www.dofuspourlesnoobs.com/qui-nous-protege-du-protecteur-p2.html . Native template IDs from the local client catalogue.
## Additional sigil routes (2026-12-08)

- Jiva: all three alignment-specific pledges with real marker items 29000/29001/29002 and the native 100%-drop rows of Brulame monsters. Handover requires and consumes 50/25/100 pains respectively; a persistent pending-reward mark protects reconnect and removes the pledge marker when awarding sigil 28689. Sphere element 535036 remains an inferred visual location; its activation and the post-click actor refresh need native verification.
- Sumens: the native dialogue and actual sigil 28694 in the Nidas exit room; the normal dungeon route must be replayed to confirm access.
- Silouate: the six catalogue maps, the pet's matching regional hint, the actual sigil 28692 and three warming potions. Four-hour rotation intervals are provisional pending native timing evidence.
- Pouchecot: Josette's real key exchange and saved repeat shortcut, and the native successful pek joke route yielding sigil 28696. Alternative joke routes remain incomplete; verify that the shortcut coexists with the ordinary dungeon door in the client.

The intro plus five sigil routes (Rosal and the four above) are authored on the draft branch. The remaining six sigils, shield reconstruction, blessing, Dofus and final encounter remain incomplete. No area percentage was changed on this draft. Content/Quests suite passed 939/939 before the minor unsupported-joke pruning. No native completion claims.

## Native QA follow-up (8 December 2026)

The 2488 content was deployed to the primary local server with an authored-content reload after backup. The completed 2487 restoration has been published on main (57e148d); Amakna is 37/38.

The native quest was accepted from Epuop Tik at 15:24:28. Its journal at the end of this run was step 3145, objectives 18953, 18954, 18955, 18960, 18959 and 18963 completed, with the quest completion flag still 0 (6/24). Actual item delivery and inventory were checked:

- Amine's direction dialogue and book element 534954 (cell 274) worked. The required lunar pebble 13366 remained in the inventory. Ma?mane's complete conversation granted his sigil 28688.
- Rosal: Wanakotoba and rose invocation worked. The actual sigil 28693 was received (objective 18960).
- Silouate: the pet gave the regional hint 72805; Silouate appeared on map 139464197 and granted sigil 28692 and three potions 29015 (objective 18959). The four-hour rotation interval is still provisional; only the observed region was replayed.
- Pouchecot: Josette consumed a real key 8436 and transferred the character to map 149428224. The successful native pek joke granted sigil 28696 (objective 18963). Alternative jokes and repeat shortcut still require testing.
- Jiva: sphere 535036 was successfully activated via native interaction, Jiva appeared after revisiting the map, and the neutral pledge delivered marker 29000 for the 50 Br?l?mes requirement. No Br?l?me delivery or Jiva sigil was credited.
- Sumens: the native Nidas fight was attempted. The pilot initially targeted the controllable Boubourse incorrectly; a revised QA-only driver excluded it and handled its turn. The encounter ended in native defeat. No Sumens sigil, exit validation or victory credit.

Test setup: dedicated boosted QA character, admin travel, ordinary lunar pebble and key supplied, prerequisite quest 2164 prepared only for this test. No 2488 objectives or sigils were granted by admin commands. The source integration passed 14 targeted played-quest and protector tests. The native test client remained in the background. This is a partial restoration, not a completion; the other six sigil routes, shield construction, blessings and final battle/reward remain to be implemented and tested.


## Native continuation (8 December 2026, 16:55)

- Jiva: 50 Brulame pains collected through native combat victories, then all 50 consumed and neutral pledge marker removed in the real handover; item 28689 awarded and objective 18956 verified.
- Brumaire: authored the commission, Clothurd's dialogue exchange, persistent retry marker and actual claw delivery. Prepared QA prerequisite chain 1316, 1317, 1318, 1326, 1327 and the ordinary appearance dagger 28248. Native exchange consumed the dagger and yielded claw 14028; Brumaire consumed the claw and gave sigil 28698 (objective 18965).
- Gnaughra: four actual cuttings received; four distinct scripted Champa victories delivered the native scale item 29419, one per fight. Repositioned brown Champa on map 88080642 from cell 300 to 387 after visually confirming obstruction by a tree. Four original planting elements consumed one cutting and one scale each; the last cutting granted item 28690 (objective 18957). The optional random Malter ambush and exact alternative plant order still need verification; persistent hidden marker IDs are inferred from the client catalogue.
- All target quest objectives and sigils were acquired via native game interactions, not admin grants. The QA client was driven without taking foreground. Ordinary QA preparation items and travel shortcuts are disclosed above.

Quest 2488 is now 9/24 native objectives, not completed. Kingdom of Amakna remains 37/38; no coverage increase.

## Native continuation (8 December 2026, 20:07)

- Ulgrude: restored the agent's persistent 1,000-kama commission, the protector briefing, Fedar Tifis's consultation and the native pyrotechnic bench (map 14421249, element 455978). All three conversations were played; the fee was deducted exactly once. The protector appeared after re-entering the map. Using the actual workshop, the QA character crafted item 29010 and spent all five ingredient quantities (12/12/12/2/2). The storm-fairy item conversion handler is implemented and covered by a focused test; the actual use and sigil handover remain unverified. The visual firework effect is not yet reproduced.
- Raval: restored the challenge and 500-nugget exchange plus the catalogue's post-boss room. Entered Crimson Dawn through the guardian using real key 26039; won rooms 1-4 and observed their native transitions. Accepted Raval's challenge in room 4. The final boss fight exceeded the pilot's bounded attempt; no final victory or sigil credited. The post-boss route, exact inferred dialogue variants and nugget exchange still need native validation.
- QA shortcuts: ordinary crafting materials, key and nuggets provided to the dedicated QA character; map travel shortcuts used outside the dungeon. No quest objective or sigil was granted. Native input stayed in the background.
- 12/12 targeted Amakna protector tests passed. The full publish regression reported GiftTests.A_gift_is_listed_and_handed_to_whoever_takes_it failing; the new executable has not been deployed. Authored content was hot-reloaded after backup. No claim of full regression success.

Quest 2488 remains 9/24 objectives verified, with no completion credit. Amakna remains 37/38. No README coverage increase. Draft only.

## Native continuation (8 December 2026, 20:28)

- Raval: won all five dungeon rooms through native combat, including final fight 1052 against the Eternal Conflict. The two vulnerability counters reached their actual thresholds. Entered post-boss room 220468224, accepted the dialogue exchange, consumed exactly 500 nuggets and obtained sigil 28697. Objective 18964 was present in the native journal before shutdown; the actor disappeared after award so the optional goodbye was not replayed.
- Hecate: authored forest prerequisite and blessing, equipped genuine weapon 29024, scripted mosquito victory and thunder-sigil condition for the actual reward 28695. Exact mosquito composition is provisional; no native completion credit.
- Djaul: authored all three alignment pledges and authentic soul-stone/marker rewards, 50/100/25 soul handovers, persistent pending mark and Solar witness dialogue before final sigil 28699. Native dialogue and combat route remain unverified.
- Sumens: actual guardian dialogue request returned the expected replies on map 129499136, but the client did not render the dialogue. No entry or victory credit.
- Release retry: all 8,247 tests passed (7,001 + 36 + 232 + 978), including the previously failing gift test; the later Hecate/Djaul content passed all 17 focused protector tests. Primary executable and new authored content deployed after file and SQLite backups. Server health and replacement hashes checked. The isolated QA client hung on graceful shutdown and was terminated before restart. No unrelated client was targeted.

Quest 2488: 10/24 objectives verified, incomplete. No change to Amakna 37/38 or global coverage.

## Native continuation (8 December 2026, 20:35)

- The QA client recovered on a bounded launcher retry, retaining the native Raval reward. Its input bridge reported focused=False. The primary server remained healthy.
- Ulgrude: selected the quest-item inventory tab and used the previously crafted storm fairy 29010 natively at map 54161193. Verified fairy consumption and actual marker 29011 grant. Played replies 72791 and 72790; marker 29011 was consumed, sigil 28691 appeared in the bag, and objective 18958 was saved in the quest journal. The visual firework remains unverified. No direct sigil or objective grant.
- Djaul: actor appeared on the intended map 215744780; its initial question 23560 returned the correct neutral reply 73131. After the preceding reward actor disappeared, the next dialogue window was not rendered by the client. The pledge, fee, soul capture and Solar route are not yet certified. The cause of the missing UI is not proven.

Native quest 2488 is now 11/24 objectives, incomplete. The quest count remains 37/38 for Amakna and 848/1976 overall.


## Native continuation (8 December 2026, 21:00)

- Djaul: recovered the neutral pledge dialogue, observed the exact 666-kama fee and items 29100/29102. Equipped the actual quest stone through the native inventory. Obtained 50 souls (29101) by fighting Possessed groups in the client; the complete handover consumed exactly 50 and removed the neutral marker, granting marker 29105. No quest item, objective or combat victory was injected.
- Solar: entered the dungeon through the guardian with real key 19514; verified consumption and all four preceding room wins and native transitions. The final fight is not certified: the damage-only pilot did not handle the resurrection/Necro­nyx mechanic. The QA character knows the spell, but its native shortcut has not been operated reliably. No Solar witness, final sigil 28699 or objective 18966 credited. The QA automation was stopped.
- Forge draft: added conditional access to the Clock, atomic exchange of all twelve genuine sigils, persistent handover and chest gates, actual recipe ingredients and twelve fragments, native workshop skill 417, and the crafted-item objective 18967. Preserved the ordinary Clock interaction. The workshop type, placement and dialogue routing are provisional until played in the client.
- Blessing draft: added four distinct persistent season prayers across all sixteen Almanax room variants, conditional actor visibility and exchange of the crafted Menologium for its blessed form (objective 18968). Ordinary daily offerings remain separate. These two new stages have not been deployed or played in the native client because the preceding sigils remain incomplete.
- Build succeeded and all 71 targeted tests passed (AmaknaProtector, AlmanaxTempleTests, AlmanaxOfferingTests, InteractiveMessagesTests). Full regression was not rerun for this draft. The dedicated boosted QA character used travel shortcuts and an ordinary dungeon key fixture; quest interactions and combat wins were native and background-only.

Quest 2488 remains at 11/24 objectives verified in the native journal, with additional verified Djaul substeps. Kingdom of Amakna remains 37/38, overall 848/1976. No README coverage increase. Draft only.

## Native QA continuation — 2026-12-08, 21:23

- Djaul (18966) completed in the native client. Solar fight #1014 ended in victory at 21:07:20 after the real Necronyx spell (9348) was selected from the second spell-bar page; all five rooms were played. The Solar/Djaul dialogue sequence consumed pending item 29105 and awarded sigil 28699 at 21:07:27. The saved quest journal now contains 12/24 objectives. No target objective or sigil was granted by an admin command.
- Nidas: entered via guardian 2351 and consumed key 15280. Fight #1015 reached reinforcement wave 3, but a dead Levitrof (-13) executed the QA character via delayed spell 4521 at 21:15:51. Corrected the specific delayed execution cleanup on Levitrof death while preserving other pending effects. Regression tests passed; a new native fight after deployment remains required.
- Sumens: corrected the spawn and dialogue map to 129500160, the actual post-victory Nidas room in this emulator. The new persistent victory mark -2488097 requires a real Nidas dungeon victory, not an arena fight. Only the dialogue then grants sigil 28694 and completes objective 18961. Cell 342 is walkable but its visual placement still needs native confirmation.
- Forge: objective 18967 now completes on the post-craft dialogue with Maimane, requiring the actual crafted shield 29110 and the preceding exchange/chest marks, rather than on crafting alone. Native replay is pending.
- Hecate prerequisite 2446 remains at 2/8 objectives. The dedicated QA character received two preparation consumables 26710 and spoke with Hell Mina (68005); inventory UI was not accessible at the current window layout. No Hecate sigil or target objective was granted. The client was operated in the background, with QA travel and equipment shortcuts disclosed in prior sections.
- Targeted combined regression: 50 passed, 0 failed (AmaknaProtector, LevitrofDeathTests, DelayedEffectsTests, SectarianDeathTests, FightOutcomeTests). Full release regression and deployment of this patch are still pending.

Amakna remains 37/38 and overall coverage 848/1976. Do not count quest 2488 as complete until the remaining objectives and final rewards have been played and verified.

## Native QA continuation — 2026-12-08, 22:04

- Hecate prerequisite 2446 (Pas de fumee sans feu) completed 8/8 at 21:50:50, final rewards +2,658,599 XP, +30,576 kamas, 3 Truk divin (26264). The true puppet template 6921 (6200 HP) replaces its summoned copy 6942 in both encounter and objective binding; native melee on the copy removed the boss's invulnerability before victory. Real Enchanterelle consumption, the three purified ambers, both fights and the passage to the fire spirit were checked.
- Hecate: crafted flyswatter 29024 at the smith workshop, checked all eight material deltas, equipped through inventory; the three native Moskitos 7608 received vulnerability state 5160 through actual weapon attacks, then fight #1002 ended in victory. Sigil 28695 and objective 18962 awarded at 21:55:13.
- Sumens: after consuming Nidas key 15280, fight #1003 ended with all reinforcement waves defeated at 22:00:02. The earlier delayed-execution fix survived native replay. The allied Boubourse was not targeted. The actual victory mark and five replies of Sumens in the final room were checked, yielding sigil 28694 and objective 18961 at 22:00:06.
- Forge: actual clock passage, exact consumption of all 12 sigils and actual 12-piece delivery verified. The chest and anvil element assignments were corrected after visual inspection (chest 534982, central anvil 534983). The first fragment delivery occurred before the element correction; the corrected chest has not been replayed on a fresh character. The revised anvil opened skill 417, crafted 29110 using all eight ingredient stacks, and Maimane's dialogue completed objective 18967 at 22:03:39.
- Almanax: traversed the sanctuary and all four doors, used the real altar in each room (101450245, 101451271, 101452295, 101453319), verified distinct persistent marks, and accepted Mahiya's actual transformation into blessed shield 29133 (18968, 22:04:40).
- The full release regression passed 8256 tests before the puppet/forge coordinate corrections; 36 focused tests passed after the puppet correction and 75 focused tests passed after the forge correction. Primary server deployment and hot reloads used rollback backups. Dedicated boosted QA character, ordinary crafting-material, profession and dungeon-key fixtures, and travel shortcuts only; no target quest items, victories, or objective grants via administration. The client remained in the background. One actor needed map re-entry to render.

Quest 2488 now has 16/24 persisted objectives, all twelve sigils and a blessed shield acquired by native interactions. The Flovoraison ritual, healing encounter and final reward remain outstanding. Amakna remains 37/38; total 848/1976 is retained pending verification of the historical World Quests overlap for 2446.


## Native continuation (8 December 2026, 22:44)

- Elya Wood: the actual temple conversation awarded objective 18969 and started Flovoraison 2489. Used pre-existing equipment and three ordinary QA prerequisite fixtures (Emerald Dofus 737, Ebony Dofus 7114, Dom de Pin 27803). Entered the Sylve Celeste through the statue; completed both divine conversations (18977, 18978).
- Albuera: four separate seed exchanges granted 4 genuine seeds 29165. The hydromiellerie basement's paired interactives 529204/529205 had invalid or immediate return landings; the revised two directions were played. Moved the obscured third pine actor to a walkable visible cell and the fourth pine/three animal actors out of overlapping scenery. The fourth seed was earned only after actual victory over all three animals (7692, 7693, 7694), then accepted at 22:28:41 (18979).
- Mushroom pact: native Girol and library dialogue, real book 29172 grant and consumption, Ocre worn and three-wave scripted battle with three allied creatures. Actual victory at 22:30:54; Huskri's purification completed objective 18980 at 22:30:58.
- Belladone: relocated obscured entry guardian 6929; genuine key 27404 consumed on entry at 22:34:19. Four native room victories at 22:34:37, 22:35:05, 22:35:28, 22:35:52. The fifth room reached the second resurrection phase. A damage-first driver wasted turns on the invulnerable boss; corrected target priority and killed the resurrected monsters. The attempt nevertheless ended in defeat at 22:39:21: spell 23815 exchanged the player onto island glyph 1 (24116 grade 2), causing a lethal hit. The isolated phase-dispeI regression still passes; no evidence yet of the cause of the incorrect live island transition. No boss witness, collars or spirit progress credited.
- Remaining content authored as draft: two spirit exchanges with separate collar consumption, ritual requiring four real seeds and Dom de Pin plus worn Purple/Turquoise, reentry after the handover, Sadida/Eniripsa/Ivory exchanges, cross-quest Dofus Sylvestre and cauldron conversion, Maimane and solo Silvosse encounter, four seasonal shield spells and Verdant healing spell, post-fight Simple exchange and final acceptance. All require native replay; in particular the healing victory mechanics and optional Masse companion are not certified. No final content deployment in this pass. Native dialogue transitions and map cells were inferred from the client catalogue and walkthrough, not packet captures; verify them during replay. Sources: https://www.dofuspourlesnoobs.com/flovoraison.html and https://www.dofuspourlesnoobs.com/qui-nous-protege-du-protecteur-p2.html.
- Regression: 59 targeted tests passed including 8 new Flovoraison content checks. Full 8,256-suite passed earlier in the same session before later content changes; not claimed for the final draft. All played interactions and victories used the dedicated boosted background QA client; travel shortcuts and ordinary key/gear/profession/material fixtures only, no target objective, quest-item reward or victory injection. Source content and live content differ in the untested final draft.

Saved native journal: 2488 17/24, 2489 4/8. Quest 2446 complete, verified rewards; historical overlap uncertain. Amakna remains 37/38; global 848/1976. No premature count or reward credit.


## Belladone regression and Flovoraison handover (8 December 2026, 22:53)

- Reproduced the lethal island swap from the preceding native defeat using the real arena 223875078, player cell 233, boss cell 165. The existing grade-2 phase spell 23793 could not leave the island when the direct path was obstructed. A regression test failed before the fix (boss remained at 165).
- Restricted the correction to Belladone's phase teleport: select an available adjacent cell in clockwise priority around the targeted opponent (247 in the reproduced scenario), retain the player's position and ordinary end-of-turn vulnerability. No invulnerability or instant-kill glyph was removed.
- 36/36 focused combat and quest tests passed after the correction. The first full publish attempt then exposed an authored dialogue failure: Elya Wood's quest 2489 handover was only available on 54575, rather than also on the declared line 54708. Added the declared alternate re-entry line with the same guarded quest start; preserved the already-played initial dialogue. 32/32 authored dialogue, binding and Flovoraison tests passed afterward.
- Clockwise landing and alternate dialogue are tested in the engine/content, not yet replayed live. The first full release attempt is not green; deployment requires a new complete passing gate and native replay. Coverage remains 848/1976 globally, Amakna 37/38. No final quest or reward claim.

## Belladone exit-room correction (8 December 2026, 23:01)

- The full gate initially reported 7017/7020 passing in its main suite. The authored handover and exit-room regressions were confirmed. The independent Pepinobus named-cell test passed on isolated rerun; no unrelated combat change was made.
- Native NPC 6946 has ordinary greeting 51962, actual exit reply 69743 and stay reply 69744. Reply 73343 is exclusively the Flovoraison collar handover, not a dungeon exit. The ordinary spawn is no longer quest-gated; the Flovoraison conversation opens through guarded reply 73338 only after a real boss victory and with Ebony Dofus equipped. The final handover uses the regular dialogue handler, including its persistent marker, without teleporting the player. Ordinary exit remains available to every winner.
- Added a socket-level integration test: ordinary winner can leave without quest reward; eligible winner receives exactly two collars, remains in the room and has the persistent handover mark; repeat dialogue cannot duplicate the collars; ordinary exit still works. 39/39 focused tests passed. Native replay and the full release gate remain necessary. No coverage change.
### Native validation, 2026-12-08, late session
- Full publish gate passed: 8270/8270 tests. Deployed matching executable to the main server with backup.
- Belladone: native room-five victory at 23:22:27, two collars obtained, normal exit and both spirit exchanges verified; objective 18981 persisted.
- Flovoraison: native calice consumed four seeds and Dom de Pin; Sadida, Eniripsa and Ivoire ritual dialogues played. Conditional ritual actors 7206 and 7367 moved to accessible cells 235 and 319. Native Sylvestre reward 29134 obtained, converted into Verdoyant 29135; main objectives 18970-18972 persisted. Quest 2488 currently 20/24 objectives and 2489 7/8.
- Native Silvosse encounter began at 23:31:03. The equipped Verdoyant spell 28357 appeared on the bar but was refused at range 1 because cast resolution selected a higher internal triggered grade (range zero) rather than the equipment-lent grade 1. Resolve the equipped grade for the owning player only. Regression checks grade and actual range when equipped and when moved to bag. Focused gate: 14/14 passed. Full publish and native victory still pending; neither unfinished quest is counted as completed.

### Second full gate and live Silvosse confirmation, 23:46
- Full release gate passed 8,271/8,271 (7,025 general + 36 connection + 232 game protocol + 978 server). Deployed to primary PID 389288, backed up world DB and prior executable in Maintenance/Backups/silvosse-grade-20261208-234321; verified deployed hash and API health. Client relaunched unfocused.
- Native Silvosse fight #1001: spell 28357 now has actual range 0–4; at 23:44:25 it restored 6,000 life for 2 AP. Defeating corrupted Gnaul 7685 spawned allied purified Gnaul 7728. Its real controlled spell 28409 restored 10,000 life for 5 AP at 23:45:24, then sacrificed itself. Repeated healing/purification casts succeeded.
- Victory is not yet demonstrated: periodic losses of life remain significant (e.g. at 23:46:05, 2,560 and 8,000). Investigate additional conditional Verdoyant subcasts and seasonal tactics before claiming completion. At 23:46:37 the QA pilot was stopped; quest journals still show 20/24 and 7/8, both items equipped, client unfocused. No objective or reward injected. Coverage unchanged.


## Native completion (9 December 2026, 02:53)

- 200,000/200,000 HP healing encounter, actual native victory, followed by both final dialogues and both completed journals. Final rewards: 2488 +87,960 kamas/+5,249,999 XP; 2489 +105,552 kamas/+6,299,999 XP.
- Retaining purified Gnauls rather than sacrificing them every turn resolved the earlier tactical blocker; no new boss nerf or quest bypass was required. The native background driver used the opt-in explicit turn handling for controlled summons with its same-turn private click fallback. The equipped spell grade fix was already deployed and verified.
- Supersedes the previous incomplete checkpoints. See the final validation report for QA boundaries and exact coverage: 38/38 Amakna, 80/145 World Quests, 850/1976 globally.
