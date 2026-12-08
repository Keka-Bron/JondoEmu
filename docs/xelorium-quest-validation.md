# Xelorium native validation — 8 December 2026

This chronological report records native gameplay on Dofus Infinite before the upstream port. Earlier incomplete or segmented checkpoints are superseded by the final continuous native completions of quests 1582 and 1601. The other 26 quests were already credited upstream. Historical fork totals below are not current upstream totals. Local QA administration, launcher, input and combat-clock changes are excluded from this contribution.

The existing ledger remains **26/28 (93%)** in Xelorium and **734/1976 (37.1%)** overall. This checkpoint does not count already credited quests twice, nor count incomplete quests as completed.

## Native client evidence

The local test character Tebesvalidation (boosted combat statistics, QA map travel shortcuts) was operated through the background native-client bridge. No quest state or quest item was directly granted for this run.

- **1591, C'est ton destin**: accepted through Doc Emiette Borgne; collected all five Tempax eggs (15870) using the actual interactive objects on five maps; returned them, with five eggs removed. Journal completion persisted. Rewards observed: 809,108 XP, 8,390 kamas, 20 Orichors (15206), five pixels (15730). Already counted by the historical ledger.
- **1592, Retour vers le present**: accepted; Docteur Hou's reply 22951 completed objective 9145 and yielded the sonic screwdriver (15871). Major Qiu was absent from map 130023939: the authored spawn required quest 2063 only. After preserving that condition and adding the exact 1592 objective window, the primary server reloaded content (1707 ms), Qiu appeared, native reply 22952 completed objective 9146, and the bag of spare parts (15872) was obtained. Both duplicate item-giving replies were removed. The next conversation at Doc Emiette Borgne was not completed in this run; the journal remains on step 2212 with objectives 9145 and 9146 done. No end-to-end claim is made for 1592.
- **1595, Aujourd'hui a jamais**: accepted via Elvis Irr (reply 22795), step 2215; not completed.

## Source correction awaiting native combat replay

For quest 1601 (Les sables du temps), Elvis Irr's fight (NPC 2687, map 143397377, reply 23175, monster 3877) is now explicitly solo, consistent with the quest walkthrough. This change is covered by a content test but its fight has not yet been replayed in the native client. Quest 1582 (La verite est au fond du puits) and 1601 remain outside the completed count.

## Regression checks

24 targeted .NET tests passed, zero failed, including the new Xelorium spawn, duplicate-dialogue and solo-fight checks, existing played-content locks, and the Silvosse and Fallanster visibility tests. Both NPC content fixes were deployed to the primary runtime and tested after the normal administrator reload. The solo fight correction is source-only at this checkpoint.

Walkthrough references: [Retour vers le present](https://www.dofuspourlesnoobs.com/retour-vers-le-preacutesent.html), [Les sables du temps](https://www.dofuspourlesnoobs.com/les-sables-du-temps.html).


## Follow-up native validation (8 December, 08:14?08:19)

Quest **1592 (Retour vers le present)** completed 5/5. A normal return to character selection and re-entry cleared the native interaction blockage, without editing quest flags. The Doc consumed the spare-parts bag (9147), two genuine victories yielded ten memory fragments (15879), and the final handovers (9148, 9149) consumed all ten. The persisted journal records completion at 08:14:30, with 1,618,217 XP, 16,780 kamas, 20 Orichors (15206) and five items 15729. This is a replay of a historically credited prerequisite, not another addition to the area or global total. The observed fragment drop was two per eligible monster in these two battles; exact loot-rate parity has not been independently established.

Quest **1595 (Aujourd'hui a jamais)**: five of 22 objectives (9158?9162) validated. The previous bindings put all three arms-crate inspections on the soap/explosives workbench 486770. The [walkthrough screenshot](https://www.dofuspourlesnoobs.com/aujourdhui-agrave-jamais.html) and the native map catalogue instead locate the crate at element 486662, cell 444. The server content was backed up and reloaded (1561 ms); the native map declared the crate with skill 114 and the first actual click completed 9158. Rita's dialogue, Elvis's report, the prison passage and the skeleton then completed 9159?9162. The second and third inspection bindings point to the same crate but still need their own native replay.

Unrelated roaming mobs were repeatedly present in the supposedly peaceful outpost rooms, intercepting NPC clicks and causing real fights. The map data labels those interiors as outdoor. A source change adds explicit spawn vetoes to four outpost rooms (145228295, 145228299, 145229319, 145229323), without suppressing outdoor hunting or scripted encounters. All 40 targeted tests passed; the veto is not yet verified in the primary native client. Xelorium remains 26/28; global coverage remains 734/1976.


## Follow-up native validation (8 December, 08:39?09:06)

- **1595, Aujourd'hui ? jamais:** all 22 objectives, including all three crate inspections, prison and portal interactions, reports and final rewards, completed in the native client. Rita (2688) overlapped Collector Sup on cell 357; moved to free cell 400, with matching actor passage 15950003 and played-content lock. Journal persisted; 2,355,863 XP, 32,280 kamas, 35 Orichors (15206), five pixels (15723).
- **1596, Tout ce qu'il te faut, c'est tuer:** all 16 objectives, both actual scripted battles, neutralizer consumption and final Elvis dialogue completed; 2,355,863 XP, 32,280 kamas, 35 Orichors and five pixels (15724). Both prerequisites were already credited; do not increment the ledger.
- **1601, Les sables du temps:** all 21 quest objectives and journal completion recorded at 09:05:45. Native quest acceptance, reports, pedestal and hiding-place interactions, the normal dungeon entry with a QA-supplied key, final solo fight against Elvis's temporal creature (3877), report and reward transfer all ran in the client. Reward delta: 5,249,999 XP, 87,960 kamas, 50 Orichors and five quest reward items (15717). **Segmented validation only:** Vortex fight #1003 was abandoned normally after the character became surrounded and repeatedly Pacifist. For testing the final segment, the dedicated QA character used its map travel command to discover the exit (9222); no boss victory was manufactured, and no quest flags or quest rewards were directly granted. This is not a continuous full-dungeon walkthrough, so 1601 is not yet added to the validated count.
- **1582, La v?rit? est au fond du puits:** still requires the separate prerequisite chain through 1581 and an actual victory against Vortex. Not credited.

### Deployment and regression

Full build gate: 8,183 passing tests before the last Rita passage regression. Fifteen subsequent focused tests passed after synchronizing Rita's spawn, passage, played-content lock and the crate/workbench test. The primary server was restarted with the corrected build and content, then the native QA client was reconnected. The outpost no longer presents the unwanted monster groups on map 145229323. The server start initially rejected the stale Rita passage referencing cell 357; updating it to 400 restored startup. No player other than the dedicated QA client was disconnected. Xelorium remains **26/28 (93%)** and the global fully validated ledger remains **734/1976 (37.1%)**.


## Follow-up native validation (8 December, 09:29-10:06)

- **1588, Anomalies temporelles:** all 14 objectives completed, including the native fight #1007 with the allied agent preserved, obtaining the broken hourglass, crafting the giant soap at the actual workshop, Grozilla and Primeval interactions, bracelet consumption and the final Caporale dialogue. The journal persisted completion at 09:51:04. Reward deltas: 1,618,217 XP, 16,780 kamas, 20 Orichors (15206), five pixels (15731).
- **1593, Prisonniers du temps:** all eight objectives completed. Accepted from Doc Emiette Borgne; museum report and temple arrival; native click on device 486714 at cell 329 yielded the Lame de Legende, and the Doc supplied the portable detector. Hyperia's normal entrance reply 23376 consumed one ordinary key (15806). Native fight in room 143138823 defeated Fraktale through all five waves; automatic transition to map 143139847 and objectives 9154/9155 confirmed the dungeon win. The detector was used in the actual inventory on the exit map, consumed, and objective 9156 persisted. The final Doc reply 22960 completed the quest at 10:06:18. Reward deltas: 3,236,435 XP, 33,560 kamas, 20 Orichors (15206), three pixels (15732).
- QA scope: dedicated boosted character Tebesvalidation, ordinary soap ingredients and dungeon key supplied via authorized QA commands, map travel shortcuts between quest locations. Quest objects, objectives, battles, dungeon entry/exit and quest rewards came from normal client interactions; no direct quest-state or reward grants. The QA client was driven by the existing native input bridge with background checks.

### Corrections and regression

- Shared soap/explosives workshop: preserve existing registered skills and merge missing skills only for the explicit shared station (element 486770), including native soap skill 279. The actual recipe consumed one each of resources 309, 389 and 997; closing the inventory validated objective 9113. Eighteen focused regressions passed, and the complete server build gate passed 8,184 tests (zero failed). The primary server was restarted with the new build.
- Hourglass 15823: the native monster drop and authored fallback were both issuing the item. Added an inventory/rolled-loot possession guard to the fallback. The regression exercises eligible, already-held and outside-quest cases; no second live replay of the completed quest was performed.
- Temple objective 9152: replaced stale element 475976 with the actual client catalogue element 486714. Twenty-one focused tests passed for the temple/hourglass corrections and related coverage. Both content patches were backed up, deployed and hot-reloaded (1676 ms). Native click and follow-up dialogue succeeded after reload.
- Fraktale's fragment (15889) was also observed twice after the dungeon victory, despite the native drop already being available. The overlap is analogous to the hourglass. Added the same possession guard to its authored fallback, with separate eligible/already-held/outside-quest regression cases. All 18 focused tests passed. The patch was backed up and hot-reloaded in the primary server (1310 ms). Both completed journals were checked again after reload. The corrected one-fragment quantity is regression-tested, not replayed in the live dungeon.

Both quest IDs were already credited historically. The two remaining fully unverified quests are still 1601 (real Vortex victory missing, despite segmented reward validation) and 1582 (prerequisite chain and Vortex). No double counting: Xelorium remains **26/28 (93%)**, global coverage **734/1976 (37.1%)**.

## Follow-up native validation (8 December, 10:15-10:23)

- Quest 1583 (Les demons de midi): all 5 objectives, four NPC interrogations and final report completed. Persisted reward: 2,355,863 XP, 32,280 kamas, 35 Orichors and five item 15724.
- Quest 1584 (Aux origines du mal): all 7 objectives, native museum entry, both genuine fights, compendium and tear interactions, report and reward completed. Persisted reward: 2,355,863 XP, 32,280 kamas, 35 Orichors and five item 15723.
- Quest 1585 (De fil en aiguille): all 9 objectives completed; Henual dialogue, ephemera leaf, four silk threads collected, three worm battles, resource handover, demon-wave victory, native passage and reports. Persisted reward: 2,355,863 XP, 32,280 kamas, 40 Orichors and one item 15733. One ordinary dimensional weft was supplied to the dedicated QA character.
- Quest 1586 (La vie, l'Hormonde et le reste): all 4 objectives completed. Normal Horologium entry consumed one QA-supplied key; all five XLII waves were won with native transition to the exit. Final NPC dialogue and report persisted 4,711,727 XP, 64,560 kamas, 35 Orichors and three item 15726.
- Quest 1579 (Juste une illusion): accepted and lab arrival (9099) persisted, 1/4 objectives. Native map 145752577 contained no NPC. The authored spawn of Doctor Lebb (2664, cell 356) requires Qa=1580, hiding the derived spawn for 1579. A source change was attempted but blocked by the remote execution safety check before execution. No correction or native replay is claimed.
- All actions used the dedicated boosted background QA client and QA map-travel shortcuts; no direct quest completion or reward grant. Four already credited prerequisite IDs were replayed. The area remains 26/28 (93%) and global coverage 734/1976 (37.1%). The Vortex victory and final 1582 chain remain outstanding.


## Native validation of quest 1579 (8 December, 10:34-10:37)

**Xelorium quest 1579 replay (8 December 2026):** Juste une illusion, all four objectives and final rewards verified. Doctor Lebb now appears for both 1579 and 1580; five distinct root interactions and their consumption were verified. The 16 focused regressions passed. The primary content was backed up and reloaded. This prerequisite was already credited, so Xelorium stays **26/28 (93%)** and overall coverage **734/1976 (37.1%)**.

The authored lab spawn (NPC 2664, map 145752577, cell 356) incorrectly required only Qa=1580; the corrected criterion also accepts active quest 1579. The 16 focused Xelorium tests passed, including both active quests and two negative cases. The primary content reload took 1235 ms. A normal QA map re-entry refreshed the NPC; the client dialogue completed 9329. The actual five root nodes (486679, 486736, 486672, 486676, 486671) yielded exactly one root each; two incidental battles were won normally. Reply 23206 consumed all five roots and completed 9330; final report 23213 completed 9331 at 10:37:17, with 2,624,999 XP, 43,980 kamas, 50 Orichors and five quest reward items (15717). Dedicated boosted QA character, QA travel commands between maps; no quest flags or quest rewards granted. The client remained in the background. Quest 1580 accepted next.


## Native validation of quests 1580 and 1581 (8 December, 10:37-10:47)

**Xelorium prerequisite chain completed (8 December 2026):** quests 1579, 1580 and 1581 fully replayed in the native client (23/23 objectives), including the required scripted victories and all final rewards. The three IDs were already credited; Xelorium remains **26/28 (93%)**, global coverage **734/1976 (37.1%)**. Vortex victory and final quest 1582 remain outstanding.

- 1580, Maboul de cristal: 4/4 objectives, accepted normally, enraged Fugitive 3899 defeated, empty vial shown, laboratory dialogue and stolen vial handed over. Completed 10:39:03: 2,624,999 XP, 43,980 kamas, 50 Orichors and five quest reward items (15716).
- 1581, L armee des 12 dingues: 15/15 objectives, dialogue resolutions plus actual scripted victories over 3901, 3911, 3913, 3914 and 3912. Native final report to Caporale Tarte completed the quest at 10:47:14, with 2,624,999 XP, 43,980 kamas, 50 Orichors and five quest reward items (15719). Dofusophobic NPC 2740 was correctly included in the live map snapshot at cell 270; its tall sprite required a higher click offset, not a server content change. Incidental roaming groups were defeated normally.
- Dedicated boosted QA character, QA map travel between locations, background native client. Quest acceptance, objective completion and final rewards all came from real dialogue and fights. Alternate item-gated dialogue paths were not tested. No new ledger credit or Vortex victory is claimed.


## Native checkpoint of quest 1582 (8 December, 10:48-10:50)

**Xelorium final-chain checkpoint (8 December 2026):** quest 1582 accepted and first three of eight objectives verified. Entered the Eye of Vortex through Tessie Oude using one ordinary key. Vortex victory and final rewards remain unverified; coverage stays **26/28 (93%)** and **734/1976 (37.1%)** overall.

Doc and Krosmoglob dialogues completed 9107 and 9349. Tessie Oude dialogue completed 9350; her normal reply 23354 consumed one ordinary key (15808) provided to the dedicated QA character, and the actual lobby transition reached map 143393281 at 10:49:59. Native snapshot confirms the Vortex group including monster 3835. Journal is still active at 3/8. No boss victory, later quest objective, or final reward is claimed. Background client verified, no quest flags granted.


## Native Vortex victory and quest 1582 completion (8 December, 10:55-11:04)

**Xelorium quest 1582 completed (8 December 2026): 27/28 (96%).** La verite est au fond du puits, all eight objectives and final rewards verified. The native Vortex fight #1023 was won on round 30 after five waves, followed by the actual exit, well passage and god Xelor dialogue. Global coverage increases to **735/1976 (37.2%)**. Quest 1601 has prior segmented objective/reward evidence and the shared Vortex victory now verified, but a continuous quest replay remains outstanding.

Fight #1023: normal entry with one ordinary key (QA-supplied); five waves appeared, all 19 non-boss group members were killed at least once, multiple same-hour re-kills and seven inert-corpse (6611) states were observed, and boss phase transition triggered at round 27 via its own spell 5060. The boosted dedicated QA character defeated Vortex on round 30. Native result VICTOIRE, automatic map transition 143393305 and persisted objective 9363 at 11:03:45. No fight result or quest flags were injected. Not every monster was independently observed becoming an inert corpse before the boss cleared the board; exact official timing of that phase remains a combat-fidelity review item.

Native Vortex replies 23381, 23392, 23391, 23389, 23390, 23388, 23387 reached map 143395329 and completed 9364. Walking onto actual cell 465 reached 143396353 and completed 9365. God Xelor dialogue 23398, 23397, 23396, 23395, 23394 completed 9366. Final Doc reply 23403 completed 9367 at 11:04:04. Reward deltas: 5,249,999 XP, 87,960 kamas, 50 Orichors (15206), three reward items (15720). Persisted journal confirms 1582 completed. Background client and QA travel between ordinary quest locations; no direct quest-state or reward grants.

The upstream content lock already counted 26 other Xelorium quests; 1582 and 1601 were the only absent IDs. Add only the completed 1582, leaving 1601 pending a continuous replay.

Regression gate: 30 focused PlayedQuestContent, XeloriumQuestContent and DimensionDungeon tests passed, zero failed. No server executable or combat timer was changed for this run.


## Continuous native replay of quest 1601 (8 December 2026)

**Xelorium complete (8 December 2026): 28/28 (100%).** Quest 1601 (Les sables du temps) replayed from acceptance through all 21 objectives, including a new Vortex victory in fight #1024 on round 47, the actual dungeon exit and the Elvis solo fight, then the final reward. Both formerly missing quests 1582 and 1601 now have continuous native completion evidence. Total validated coverage: **736/1976 (37.2%)**.

Only the dedicated QA character’s prior segmented 1601 completion was reset via the existing GM forget command; other completed quests were preserved. All 21 objectives were replayed in order using real conversations, the pedestal and hiding-place interactions, a normal key-consuming Vortex entry, five waves and a real victory (fight #1024, round 47), automatic arrival at the exit map, its dialogue passage and the native solo fight against monster 3877. Returned via the dialogue and received 5,249,999 XP, 87,960 kamas, 50 Orichors (15206) and five reward items (15717). Completion persisted at 2026-12-08T11:23:21. The dedicated QA character was boosted and one ordinary key was supplied; QA travel shortcuts were used between ordinary quest locations, not to the Vortex exit. No quest objectives, completion or rewards were injected. The exact official boss-phase timing remains a separate combat-fidelity review item.

Final replay regression gate: 30 focused PlayedQuestContent, XeloriumQuestContent and DimensionDungeon tests passed, zero failed. No server executable or combat timer was changed for this run.

## Upstream integration validation (2026-12-08)

Ported to upstream main at `aa76d34`, preserving existing upstream content. All 395 selected quest, content-lock, Xelorium, dimension dungeon, monster-veto, quest-interactive and workshop regressions passed, with zero failures or skips. Native completion of the last two missing quests (1582 and 1601) was recorded on Dofus Infinite; the upstream port has not been replayed end-to-end in the native client. The upstream quest ledger gains exactly two entries, moving Xelorium from 26/28 to 28/28 and the overall total from 843/1976 to 845/1976. Local QA administration and client automation changes are excluded.
