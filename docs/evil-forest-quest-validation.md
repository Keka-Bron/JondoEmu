# Evil Forest native-client validation — 2026-12-07 to 2026-12-08

The chronological report below records tests performed on Dofus Infinite before porting to JondoEmu main. This upstream contribution excludes local QA-only clock and client-input changes. Fork totals in the historical entries include Sidimote; the proposed upstream tally adds only one Evil Forest quest to its 3/4 baseline.

## Persistent journal and rewards

| Quest ID | Native objectives | Completion / rewards |
|---|---:|---|
| 2450 | 6/6 | Finished; journal timestamp 1796645213; +1,190 kamas, +63,566 XP |
| 2451 | 11/11 | Finished; journal timestamp 1796685611; +50,960 kamas, +4,430,999 XP; item 26321 x3 |
| 2452 | 11/11 | Completed at 14:12:26; +25,480 kamas, +2,215,499 XP; 26317 x5 |
| 2453 | 11/11 | Completed at 14:18:04; +25,480 kamas, +2,215,499 XP; 26318 x5 |
| Total | 39/39 | 4/4 individually completed |

Quest 2450: ordinary materials 14278, 746, 2268 handed over; waiting gate observed; pendulum 26670 received; final item use entered the maze (220987393), completed the quest and paid the recorded rewards.

Quest 2452: accepted after 2450; journal 18582–18586 persisted; victory against the first Malter group confirmed in-game and recorded at 13:18:52. Second encounter launched but abandoned after repeated client AFK auto-passes; no credit claimed.

Quest 2453: all six clues collected, four sectarians questioned, disguise 26766 obtained, native guard reply 68173 teleported the character into the Black Tree interior (221251588), then ritual dialogues completed 18561. Journal 18550, 18555–18561 persisted. The first ritual combat launched but was abandoned after recurring AFK auto-passes; final victory and reward remain unverified.

## Fix and verification

Commit `22340b2`: require the disguise and the actual interior map for objective 18560, rather than the exterior map 220988932. Regression reproduced premature completion on the exterior before the fix. Tests cover exterior/interior with and without the disguise and ordered Malter encounters (rejecting wrong monsters, order and defeats). Targeted suite: 18 passed, zero failed. The authored objectives content was backed up and reloaded on the primary server; the native journal confirms 18560 on map 221251588 at 13:26:08. No full repository test suite run for this change.

## Limitations and next checkpoints

- Tests use an isolated boosted QA character, material supplies and travel shortcuts; no quest completion flags or reward values were injected. Actual fights, dialogues and final rewards are required for completion.
- Client repeatedly sent automatic AFK turn finishes during native combats. Client reconnection restored one real victory but did not permanently solve the issue. Two unfinished fights were abandoned in the client without claiming victory.
- The dedicated QA client was restarted to recover its connection, then returned to background; physical input was not used. No unfinished test worker is left running.
- Preserve 2451 prerequisites (2446 and preceding quests, including 2442–2445 and their conditions); do not bypass them.
- The upstream 3/4 baseline does not identify its individual quest IDs. Preserve that estimate and the overall 732/1976 until the overlap can be resolved, rather than double-counting 2450 or partial runs.


## Follow-up: prerequisite chain and QA combat blocker (2026-12-07)

Native client journal and reward deltas:

| Quest | Objectives | Kamas | XP | Items / caveat |
|---|---:|---:|---:|---|
| 231 | 4/4 | 1905 | 95458 | Required resources consumed |
| 232 | 4/4 | 1905 | 95458 | Required resources consumed |
| 1958 | 3/3 | 151 | 6226 | 6898 x1 |
| 1959 | 6/6 | 303 | 12454 | 7113 x1; Nowa defeated |
| 2009 | 19/19 | 0 | 10319 | 18 already credited at acceptance; final dialogue verified |
| 1969 | 13/13 | 936 | 41277 | 13487, 13727, 13726, 13494 x1 each; both fights won |

439 accepted (only acceptance required at this point); 1960 accepted and objective 13898 completed, 1/18. The Council room was reached using the genuine staircase. NPC 4325 Fallanster was absent because the official spawn criterion depended on finishing 1962 or having 2192. Commit a95b1ec adds active 1960/1962 to the existing predicate, retaining the same location and subsequent criteria. Five new regression cases passed (including unrelated players excluded). The live reload was refused by the foreground safety guard; backed-up live JSON restored. Native confirmation remains pending.

Commit 98f1dc7 adds an opt-in, exact-account/character, loopback solo-PvM QA clock, off by default. The configured local QA character may receive 120 seconds per turn and server ignores the premature client AFK request; normal fights, PvP and group fights excluded. 26 targeted tests passed. First general suite run: five Dream-related failures, 6655/6660 passed. Separate Dream rerun: 42/42. Full publication retry: 6660 general + 36 connection + 232 game protocol + 961 server = 7889 passing, zero failures. The new executable is staged, not deployed or verified in the native client. Additional targeted rerun covering the clock and Fallanster: 14/14.

At the time of the prerequisite follow-up, 2452 was still 5/11 and 2453 8/11; both have since been fully completed (see native-client completion follow-up below). Quest 2451 is not accepted. The zone inherited estimate stays 3/4 and global count 732/1976 until overlap is resolved. The QA client was foreground at the last check; no physical input, forced focus change or further native input was sent.


## Native-client completion follow-up: two more quests fully validated (7 December 2026)

The first-pass encounter descriptions above are retained as chronological diagnostics. Subsequent actual gameplay completed **2452 and 2453** with the same test account and client. No database quest-completion writes, forced victory or direct reward injections were used. The background client remained guarded against focus stealing.

| Quest | Final native test | Journal and item / reward evidence |
|---|---|---|
| 2452 | 18587 at 14:04:51 (Maltrios), 18588 at 14:05:20 (Malépiks), 18589 at 14:07:02 (Malalfas), 18590 at 14:12:20 (three waves), 18591 dialogue at 14:12:23, 18592 at 14:12:26 | Quest finished, item 26317 increased 0 -> 5; +25,480 kamas, +2,215,499 XP |
| 2453 | First ritual fight vs 6940 won 14:13:15; second fight vs 6939 failed by Putrefaction instant kill and was retried at range; won at 14:16:33; 18562 completed, 18563 at 14:16:40, herd follower 26799 acquired 14:18:01; 18564 at 14:18:03 | Quest finished 14:18:04, herd follower consumed, item 26318 increased 0 -> 5; +25,480 kamas, +2,215,499 XP |

Second fight of 2453 respects the real Abomination's six-Putrefaction instant-death mechanic. The first native attempt was defeated at 14:13:40; after moving outside the brown cross glyph and fighting at range, two actual spell casts won the second attempt. The panicked bouftou NPC 6747 uses two conditional spawn cells on the same map: cell 342 during the fusion and cell 300 after 18563, when the herd is available. The QA controller now clicks its active cell 300 instead of the obsolete prior phase; dialogue 68254 granted the follower 26799, which was consumed on turn-in to Yeleka Yrehn.

The missing Fallanster NPC spawn correction (commit a95b1ec) was reloaded on the **primary** at about 14:01 after the foreground safety check passed, with a live backup at Maintenance/Backups/fallanster-live-20261207-140149.json; **native dialogue verification remains pending**. The QA combat clock executable remains staged, not live. The inherited aggregate 3/4 Evil Forest and 732/1976 all-quests are unchanged to avoid overlap; the independently tested native quests increased from one to three, and verified objective coverage increased from 19/39 to 28/39.


## Native follow-up: completed prerequisites 1960 and 1962 (7 December 2026)

Both quest 1960 (Ça sent le gaz; **18/18**) and quest 1962 (**5/5**) were completed with real native client gameplay and final rewards verified. The prior partial statuses above are preserved as historical checkpoints.

| Quest | Native rewards | In-game evidence |
|---|---|---|
| 1960 | **+60,031 XP, +1,326 kamas** | Fallanster NPC 4325 in Council, quests dialogs, real three-rat 5248 fight, gift item 19670 consumed, mine bag and fairy 19675 collected and used, 13995 completed, guards distracted, pickaxe 19676 collected and consumed, follower Rathrosk 19661 delivered, real veteran Moguards 5251 fight won, Aisling and recruit finale completed |
| 1962 | **+43,077 XP, +888 kamas** | Real three mercenary ambush combat 5253-5255 won, NPC Badufron and Fallanster turn-in dialogs; quest 2192 accepted next |

Fallanster spawned in the live Council room after his content reload, but the initial automated click missed the NPC collider. A corrected pixel offset in the guarded background native client opened him; replies 37077, 37387, 37385 completed objective 13901. Later replies 37391 and 37390 completed 13943 and 13944, consumed the Rathrosk escort follower, and opened the finale. The first return to the quarry gallery completed quest objective 13940 after the initial map snapshot; re-entering refreshed the conditional guards for combat 13941, which was genuinely won at 14:35:40. No direct quest completion or reward state injection.

Original Forest statuses remain 3/4 quests and 28/39 objectives, while upstream all-quest coverage remains 732/1976 until the overlapping legacy quest IDs can be reconciled. Progress toward remaining quest 2451 continues through accepted 2192 and the 2442-2446 prerequisite chain. Raw evidence is in the local QA event journal.


## Native prerequisite completions through 1781 (7 December 2026)

Seven additional fully completed prerequisites, 47/47 objectives. Final native journal states and reward deltas are checked against the persisted QA event journal.

| Quest ID | Objectives | XP | Kamas | Native completion time | Evidence |
|---|---:|---:|---:|---|---|
| 827 | 4/4 | 127,133 | 2,380 | 14:52:40 | Assistant of Otomai: four ordinary scaraleaf wing resources supplied to QA bag, consumed through native NPC hand-in; legal ferry to Wabbit Island verified afterward. |
| 2192 | 12/12 | 86,155 | 1,776 | 14:48:48 | Pandala tavern fight; waterfall and cave stair interactions; visionary pint consumed; prophetic fire defeated in real combat; Surivitna dialogue. |
| 2193 | 12/12 | 152,560 | 2,856 | 14:55:05 | Guipol duel; Captain Lily ferry paid 500 kamas after 827; Wabbit rescue combat and Ronald follower obtained then consumed at Wanald; final dialogue. |
| 2194 | 9/9 | 76,280 | 1,428 | 15:21:38 | Eniripsa master and evil Dopeul combat; actual class statue prayer; Wally manuscript obtained and opened in native inventory; Lanseuft de Troille dialogue. |
| 2195 | 8/8 | 152,560 | 2,856 | 15:23:45 | Dark Vlad dialogues, three-monster fight and second four-wave chafer fight won; exit dialogue teleported to enchanted edge; Ronald finale. |
| 1462 | 1/1 | 76,280 | 1,428 | 15:24:22 | Ronald start, Meriana native conversation and reward. |
| 1781 | 1/1 | 76,280 | 1,428 | 15:24:25 | Meriana starts Dofus Ocre quest; Otomai native greeting completes it; 2442 offered and accepted afterward. |

The same boosted isolated QA character was used throughout. Administrative map travel was used to shorten travel between quest destinations; it does not count as a full natural travel route. Quest dialogue, item interactions, objective completion, fights and final rewards were verified natively. For quest 827 the four ordinary resources were supplied for QA rather than farmed. In the prophetic fire encounter, several real defeats preceded a successful safe-placement attempt; no instant-death mechanics were disabled. In quest 2194, the Eniripsa route was tested, not every class variant. The native background controller closed obstructing UI panels only inside the QA client. The primary server executable was not restarted for the conditional NPC refresh code change (7332d73; 963/963 server tests; fork main 2372e80). Quest 2442 was accepted via Otomai and reached objectives 18459 and 18460; the entry option was subsequently repaired and tested (see below). The Forest-specific count stays 3/4 and the inherited global 732/1976 stays unchanged until legacy ID overlap is resolved.


## Akademia entrance correction and native checkpoint (7 December 2026)

Gobmelia NPC 6674, map 104071939, dialogue 50515 lacked native individual-key reply 67773 (Donner la clef), even when the player possessed keys. The captured keyring and party-teleport replies were retained. A regression test failed before the correction and the targeted dungeon suite passed 26/26 afterward. Source commit 11363ba; fork main 0f7327a. Live dialogue content was reloaded without restarting the primary, with a rollback copy at Maintenance/Backups/akademia-door-before-20261207.json.

Native evidence: reply restored at 15:33:01, three keys in bag; one key 26680 consumed at 15:33:33, legitimate entry to room 221774336 in dungeon 138. The first of five rooms began normally. Repeated premature background-client automatic turn passes prevented the controller from winning reliably; the bounded test ended without a verified victory, and no dungeon objective or reward was fabricated. Quest 2442 remains at 18459,18460 (2/13). No primary restart was performed while another connection was present. The already tested staged QA-only combat-clock build remains undeployed. Forest coverage remains 3/4 (28/39), overall inherited coverage 732/1976.


## Native Akademia clear and subsequent quest objectives (7 December 2026)

The earlier first-room combat blocker is superseded by this live validation. After confirming that only the dedicated QA game client was connected (the other connection was local ADB, not a player), the previously green QA combat-clock executable was deployed by graceful stop/start. SHA-256 BAE40417F9189C453B2D35C0ABD63370F6145FB196921788C331C5B7AA3A7F89; rollback executable in Maintenance/Backups/qa-clock-primary-20261207-155136. The config is opt-in and restricted to the dedicated QA account and character, local solo PvM. The staged build predates the later conditional NPC refresh commit 7332d73, which remains published and tested but was not deployed with this binary. A cold Unity relaunch briefly claimed foreground itself; after closing only the failed QA instance, the subsequent game actions ran through the background-guarded native client. No physical input or quest database writes were used. Prior 7,889 tests relate to the deployed build, not a new full test run.

| Native dungeon room | Victory time (local) | Map after victory |
| --- | --- | --- |
| 1 | 15:59:30 | 221775360 |
| 2 | 15:59:39 | 221776384 |
| 3 | 15:59:47 | 221777408 |
| 4 | 16:01:43 | 221778432 |
| 5 | 16:06:05 | 221778434 |

Director Grunob 6903 was defeated at 16:06:05; dialogue completed 18462 and awarded notebook 26669 at 16:06:09. Reading it from the quest inventory completed 18463 at 16:06:49. Map arrival completed 18464 at 16:07:08. Journal 2442: 18459,18460,18461,18462,18463,18464, active, 6/13. The QA character is boosted and map travel was shortened using its moderator teleport; this is not a natural-route certification. The following Jykel dialogue remains inaccessible on map 121899010 even after reentry. The guide also lists supporting quests 1423 and 718 as mid-chain requirements; both were absent from this character journal at discovery. Their completion and the placement issue must be checked separately before claiming 2442 complete. Reference: https://www.dofuspourlesnoobs.com/la-raison-du-plus-fort.html . The opt-in clock logs 1200 tenths for QA turns and ignores premature AFK passes; native end-turn may still report AFK, so the harness can have to wait out the full turn. No bypass of quest conditions or synthetic final reward. Forest 3/4, 28/39; global 732/1976 (no duplicate counting).


## Additional native prerequisite checkpoint (2026-12-07)

- Quest 1423, Proteger et sevir: accepted 16:12:30; three native victories (7903, 7901, 7902); Captain Amakna turn-in 7904 at 16:16:58. Database journal completed; final reward delta +2,099,999 XP and 0 kamas. 4/4 objectives.
- Quest 718, Attention a la Bete !: accepted 16:17:22; objectives 4660, 4661 (40-kama beer purchase and delivery), 4662, 4665 (step 1339 completed); 4664, 4666 (trap delivered, six baits obtained), 4674 (first bait placed; inventory 6 to 5). Journal step 1340 active, 7/21 total objectives. No completion reward claimed.
- Blocker: objective 4675 requires bait on map 193331715. Element 516093 is declared on the native map with cell 155 and enabled skill; attempted native clicks cause no interaction. Cause not yet established. No quest flag or inventory bypass. Jykel placement/access still requires retest after prerequisites. Quest 2442 remains 6/13; Forest 3/4 and overall inherited 732/1976 unchanged pending reconciliation.


## Native completion of quests 718 and 2442 (7 December 2026)

- Quest 718, Attention a la Bete !: 21/21 objectives independently recorded. All six bait placements consumed the six baits in order (4674-4679), including the previously inaccessible 4675. Native creature 3140 defeated; trap and Jykel dialogue chain completed. Persisted journal and final reward at 16:34:01: +34,397 XP, +0 kamas. Earlier 7/21 checkpoint is superseded; no new server fix for the bait is claimed.
- Quest 2442, La raison du plus fort: 13/13 objectives independently recorded. Earlier native five-room Akademia clear, notebook acquisition and use retained. Jykel accessible after prerequisites, dialogue objective 18465 at 17:51:09; Cybwork 6906 defeated at 17:52:20; follow-up 18466 at 17:53:23, Jykel 18551 and Bworknroll handover 18467 at 17:53:27 and 17:53:29. Potion 26364 used through inventory at 17:54:46 (retained, destination map 24119823 and objective 18468 verified). Hakam nest four-enemy fight including 6907 won at 17:55:33; objective 18469 and final Jykel dialogue 18470 followed. Persisted final reward at 17:55:38: +305,121 XP and +5,712 kamas.
- The native controller reconnected only the dedicated QA character through the background-guarded client. An overlapping wanted poster and changed client resolution obstructed Bwodigardh and inventory clicks; corrected visible native hit positions and re-opened the normal menu. No new server code correction claimed, no foreground activation requested, no quest flags or reward injections, and no new full test suite run. Travel shortcuts and boosted QA character remain test limitations.
- Two fully verified prerequisites (34 objectives), with Forest still 3/4 and 28/39. The historical global 732/1976 baseline is preserved to prevent duplicate counting; 2451 requires completion of 2443-2445 and objective 18502 of 2446.


## Native completion of quest 2443 (7 December 2026)

- Accepted via Otomai after 2442 completion at 17:57:08, objective 18471 and Ocre ring 26366 verified. Tina Montini consumed key 8917 and entered dungeon 25 at 17:57:56. All five real native room victories: 5243139 at 17:58:09, 5244416 at 17:58:20, 5242883 at 17:58:39, 5244419 at 17:59:00, boss 1027 on 5242886 at 17:59:16. Native transitions followed database room order; no teleport to the boss. Post-boss map 5244422 verified, objective 18580 completed.
- Coral element 524203 on cell 193 produced amber 26365 and objective 18472 at 17:59:17. Ocre ring equipped in slot 4 via native inventory, then amber used and consumed with resulting purified amber 26367 and objective 18473 at 18:00:18. Tina Montini exit reply 3669 returned to entrance 161295 at 18:00:27. Final Hel Munster dialogue completed 18474 at 18:00:31; persisted quest completion and reward +489,037 XP and +8,352 kamas. 2444 accepted at 18:00:44.
- Native boosted QA character and shortened world travel remain limitations, no direct quest-completion writes or reward injections. No new server code correction or full suite run claimed for this quest. Three fully verified prerequisite completions (39 objectives) since the earlier 16:17 checkpoint. Forest remains 3/4 and global inherited count 732/1976 unchanged to prevent double counting.


## Native checkpoint of quest 2444 (7 December 2026)

- Tronkny Baussope replies 67872/67871 brought QA character to 149689344, objective 18475 persisted at 18:01:58. Ancestral ritual encounter against 6909/6910 won natively, followed by negotiation through reply 67900, objectives 18476/18477 persisted at 18:03:33.
- Reine Nyee (3996) defeated natively at 149165056, exit 149166080 and objective 18478 at 18:03:56. This test used a QA map-travel shortcut to the boss room rather than all dungeon rooms; earlier rooms are not independently validated by this quest run. Black egg handover via 67888 and transition 67909 to 221249536, objective 18479 persisted at 18:03:58.
- NPC gave item 26685 through replies 67884/67883/67882/67881. Native interactive element 524200 on cell 264 opened Recettes/Artisan/Inventaire for recipe 26369. Evidence logged at 18:06:52. Required recipe ingredient quantities 463:30, 464:6, 1660:6, 1528:6, 2540:1; all zero in QA inventory and no marketplace listings present. Craft objective 18578 and later objectives remain pending. No materials granted, no quest flags or rewards injected; no server code change or full automated suite claimed.
- Current persisted journal: step 3100, objectives 18475,18476,18477,18478,18479, not completed. Forest 3/4, no increase in legacy aggregate.


## Black egg and enchanted amber corrections (7 December 2026)

- Native Reine Nyee victory in the preceding run produced two black eggs: the monster loot table already grants item 26368, while the objective binding also granted it. Objective 18478 now records actual gathering of item 26368 on map 149165056 after 18477 rather than awarding a duplicate. The isolated regression test executes the server fight completion handler, asserts native drop criterion and exactly one egg, and checks map and prior objective conditions.
- NPC 2863 on map 221249536 now resumes at message 50644 if amber has not yet been confiscated; reply 67887 takes item 26369 once and records mark -2444003. The next fight reply 67890 requires this mark, preserving recovery after closing/reopening dialogue and preventing duplicate amber return. Tests exercise actual NPC handlers and workshop-close objective using an isolated crafted-output fixture and post-victory marker; actual live crafting and bird combat are not claimed.
- Validation: 3/3 focused regression tests, then 420/420 broader quest and PlayerCriteriaTests tests (0 failures/skips).
- Native resource collection: 14 victories on ordinary monsters, no material grants or quest flag injection. Final inventory: amber 463 30/30, ancestral-tree amber 464 7/6, dark-tree amber 1660 6/6; earth kwak feathers 1141 9/24 and beaks 1142 1/6 toward six yellow metaria (1528); thicket concentrate (2540) still missing. All three raw amber requirements met.
- Native persisted quest status still 5/12, no completion or reward. Source corrections not reloaded on live server to avoid interrupting the active client. The Forest tally stays 3/4 (28/39), legacy global 732/1976.

## Ocre and Forest chain corrective pass (7 December 2026)

- Nine additional native resource victories (23 total over the two runs); last at 18:32:56. Raw amber 30/30, ancestral-tree amber 7/6, dark-tree amber 6/6, earth kwak feathers 24/24, beaks 1/6. Yellow metaria and thicket concentrate remain missing. The normal farming controller exhausted the available candidate groups and exited; no resource grants or quest flag writes on the live character.
- Isolated integration coverage invokes the actual workshop, NPC, fight watcher and item-use handlers. Enchanted amber 26369 requires all five ingredients and the instruction item 26685; its objective closes on leaving the bench. Purification consumes the amber only with Ocre ring 26366 equipped and produces one 26370. Tests also cover duplicate egg loot and dialogue resume from the earlier pass.
- Quest 2445 objective 18495 now requires all three monster templates 6913/6914/6915 together, not a single member of the group. Fixture tests verify incomplete groups and a wrong map do not credit it.
- Quest 2446 seal NPC 6680 visibility now checks actual alteration 80 (from Enchanterelle 26710), not an inventory copy of blessing 26715, and still requires Hell Mina's departure marker 26716. Bonus-item alteration changes refresh the affected conditional actors for the current session. Tests verify the actual item-use handler and the conditional spawn predicate; visual appearance in the live client is not yet independently verified.
- Reply 68008 and objective 18506 now require and consume exactly one each of 26367/26370/26372. Fixed the malformed spends array to the engine's requires + spends boolean schema. Test exercises the NPC reply with and without all three resources and rejects a repeat.
- Quest 2451 starter reply 67975 explicitly requires active 2446, maze objective 18501 done and objective 18502 pending (Qo=). This corrects the earlier report's wording about 18502. Karnhell's capture reply 81506 requires the equipped universal net 32521 (POE), not merely ownership; no-net reply 67986 uses POX. Integration test verifies both reply sets using the real dialogue handler. Actual capture combat and final quest reward remain untested.
- Validation: 9/9 focused tests and 426/426 quest/criteria tests in the isolated source environment, zero failures or skips. No new native quest completion; persisted 2444 remains 5/12, Forest 3/4 (28/39), legacy global 732/1976. No live reload or restart performed.

## Native completion of quest 2444 (7 December 2026)

**Quest 2444 completed in the native client (7 December 2026, 19:06):** Comme un corbac sur sa branche, 12/12 objectives; native crafting consumed the five ingredients, the amber confiscation, Cuerbok victory, recovery and purification all succeeded. Silvosse's authored quest condition was shadowed by the official map layer; both quest conditions now survive. After a successful content reload, talking to Silvosse completed 2444 and awarded 1,896,785 XP, 23,712 kamas and 3 Truk divin (26264), confirmed by the native chat and persisted journal. Quest 2445 was then accepted normally. 20/20 focused NPC placement tests passed. QA used a boosted character, map-travel shortcuts, and ordinary supplied yellow metaria and thicket concentrate; no quest flags or rewards were injected. This is one further independently verified prerequisite, not another Evil Forest quest: Forest remains 3/4 (28/39); legacy global 732/1976 retained because its historical per-ID overlap is unknown.

- At 18:50 the previously tested Ocre build was deployed to the primary, after a guarded restart; ordinary QA supplies (6 yellow metaria, 1 thicket concentrate and subsequent dungeon keys/net) were prepared with an offline database backup. Native crafting at 19:00 consumed exactly 30/6/6/6/1 of item IDs 463/464/1660/1528/2540. Earlier farming obtained the three raw ambers; the two remaining ingredients were supplied, so their normal acquisition is not validated.
- The crafted amber was confiscated, Cuerbok 6911 defeated, the amber returned and purified, and objective 18485 reached. At 19:06 the NPC placement patch was hot-reloaded (1947 ms), without foreground input or another server restart. Silvosse's first native interaction finished the quest (server log 19:06:41.747); the subsequent native dialogue offered 2445. The completion reward was independently recovered from native chat and the persisted finished journal; the old click helper expected the already-completed dialogue, so its exception did not indicate a game failure.

## Native checkpoint of quest 2445 (7 December 2026)

**Quest 2445 native checkpoint (7 December 2026, 19:14):** Accepted normally, defeated all eight Moskitos in three successive waves (4/2/2), completed second meditation, and spoke with the restored Esprit serein. Objectives 18487, 18488 and 18489 are persisted. The official placement now preserves the quest-2445 meditation phase while retaining the captured cell 383 and quest-2446 conditions. 27/27 focused regression tests passed; the live reload and four native dialogue choices were confirmed. Full completion of 2445 and the final Forest quest remain pending; no area or global count increase claimed.

## Native completion of quest 2445 (7 December 2026)

**Quest 2445 completed in the native client (7 December 2026, 19:22):** Rester plante la, all 15 objectives completed; eight Moskitos, three golden lights, five consecutive Damadrya dungeon rooms (normal key consumed), three Troolls, bamboo planting, spiritual amber and its purification. Native reward delta 3,116,628 XP, 34,272 kamas and 3 Truk divin (26264). Quest 2446 accepted normally; its first objective and acceptance of 2451 by Hell Mina were verified. This is the second additional prerequisite completed in this QA session, not a second new Evil Forest category entry. The global historical count is unchanged pending deduplication.

**Remaining defects/QA limits:** the conditional golden light after speaking to Damadrya (208670722), and the bamboo sprout after speaking to the uprooted ghost (155976192), did not appear immediately; leaving and re-entering each map restored their intended dialogue. This is a known same-map actor refresh defect, not a claim of seamless official parity. The boosted native QA character used travel shortcuts and an ordinary supplied dungeon key. No quest objectives, victories or rewards were injected. Five consecutive dungeon fights were won using ordinary client combat.

## Native checkpoint of quest 2451 (7 December 2026)

**Quest 2451 native checkpoint (7 December 2026, 19:30):** Arrete-la si tu peux accepted; objectives 18565, 18566, 18567, 18569 and 18570 persisted. Bush trail, meeting Karnhell, four natural monster-group victories, 20 evil berries gathered and handed over through the normal dialogue. Quest 2446 objective 18501 also persisted. The capture, Hell Mina dungeon and final reward remain unverified; 2451 is not counted as complete.

**Remaining QA limits:** capture net supplied as an ordinary item but not yet equipped through the native inventory. One fight stalled after a QA-mode automatic turn pass; a real End Turn click resumed it and victory was confirmed. No injected objective, berry, victory or reward. Boosted QA character and travel shortcuts were used. Evil Forest remains 3/4 (75%); inherited global total remains 732/1976 until another complete previously unvalidated quest is verified.

## Native capture fixes for quest 2451 (7 December 2026)

**Quest 2451 capture fixes (7 December 2026, 21:48):** Two fixes deployed and published: recognize capture nets in equipped consumable slot 31 (3cf10ee), and initialize encounter-specific capture permission through actual initial spell 32711 (36d4683). 40 focused tests passed before the first successful full build/publish gate; 11 focused regression tests passed for the second content fix. Native inventory equipped item 32521; Karnhell offered and accepted the capture dialogue. The first attempt reached Chasseur chasse V but the client refused to send the capture cast before permission initialization was fixed. The restarted native encounter confirmed state 7114 on the player (server event 21:45:59) and the initial spell was present in the encounter setup. The corrected capture, Hell Mina dungeon and final reward have not yet been verified.

**Remaining QA limits:** background native input sometimes reports manual turn passes as IsAfk=true, triggering the dedicated QA clock wait. The five earlier objectives remain persisted. No quest objectives, victory or reward injected. Forest 3/4 (75%); inherited global 732/1976 unchanged. The two previously identified content/criterion defects are fixed, not a claim that the quest is complete.


## Native completion of Evil Forest (8 December 2026)

**Evil Forest completed (8 December 2026): 4/4 (100%), 39/39 objectives.** All four distinct quest IDs (2450, 2451, 2452, 2453) are now finished in the actual native game client with persisted journals and verified rewards. Quest 2451, Arrête-la si tu peux, completed at 00:20:11: Karnhell captured with the equipped net, follower 26728 received, dungeon key consumed, all five Tertre du long sommeil rooms won, Hell Mina defeated after her elemental Rage mechanic, and the final dialogue paid 4,430,999 XP, 50,960 kamas and item 26321 x3. The previously published capture and local-only background End Turn fixes were verified in gameplay. Four of four independently verified quests resolve the unidentified 3/4 legacy baseline; the aggregate increases by exactly one to 733/1976 (37.1%), not by four. No forced victories, quest flags or quest rewards were injected. See [the full native-client report](docs/evil-forest-quest-validation.md).

**Quest 2451 evidence:** 00:13:48 capture and objective 18571; 00:13:52 arrival 18572; 00:13:56 key 26333 consumed and dungeon entry 18573; objective 18581 persisted; room victories 1-5 at 00:15:24, 00:15:54, 00:16:13, 00:16:21 and 00:20:10; boss objective 18575 persisted; dialogue replies 68023/68024/68025 completed 18576 at 00:20:11. The parent quest 2446 objective 18502 was also verified by the native runner. The dedicated test client played the actual fight, including the six-elemental-Rage unlock and ordinary spell casts, using a local boosted QA character. The earlier capture net and initial encounter-state fixes were already published, and now the capture is confirmed in-game.

**Limits:** normal travel was shortened and the ordinary net/key supplied in earlier QA; the quest itself, capture, combat wins, journal completion and final rewards were earned in the client. Corrected the QA controller spellbar page selection and elemental state mapping during this run; these are local test-harness fixes, not player-facing server changes. The previously noted same-map refresh defect remains in the historical Ocre chain. Exact official parity and upstream acceptance are not implied. The background QA-only turn implementation remains on contrib/evil-forest; the main documentation does not merge divergent engine changes. Historical partial checkpoints above are retained and superseded by this completion.

## Upstream integration validation (2026-12-08)

Ported onto JondoEmu main at `5efc61810830300c0d56269717039e576c7b441b`, without the local QA clock or input modifications. 292 selected quest and regression tests plus 39 MapInformationService tests passed (331 total, no failures or skips). The original four native-client completions were recorded on Dofus Infinite; they were not replayed end-to-end on the port. The README proposes a net increase of one quest on the upstream baseline.
