# Wakfu client catalogue survey

Run from the checkout in a fresh PowerShell 7 process. Supply the root of the installed Wakfu 1.94.3 client and a new output directory outside the checkout. The tests use temporary stores and local servers. They do not connect to a player account or start the graphical client.

```powershell
pwsh -File Jondo.Wakfu.Tests/run-survey.ps1 -Client D:/Games/wakfu -OutputPath D:/QA/run-001
```

The standard test sample is unchanged. The survey enables `JONDO_PLAY_STORIES=catalogue`. The usual six story partitions also cover visible client quests of kinds 1 through 5 missing from the named scenarios. Out-of-catalogue scenarios still run for regression coverage. Only visible IDs count in the CSV.

## Replay changed results

Compare two complete survey directories before selecting a shorter assisted rerun. Use a fresh output directory for the rerun. A numeric selection also searches the additional client catalogue entries. An empty selection would run the standard sample.

```powershell
$diff = & ./Jondo.Wakfu.Tests/compare-surveys.ps1 -Previous D:/QA/run-001 -Current D:/QA/run-002
$diff.Changes | Format-Table
if ($diff.ReplayIds) {
    $env:JONDO_PLAY_STORIES = $diff.ReplayIds
    $env:JONDO_PLAY_REPORT = (New-Item -ItemType Directory D:/QA/changed-003).FullName
    dotnet test Jondo.Wakfu.Tests -c Release --filter FullyQualifiedName~StoryPlay
}
```

The comparison checks assisted outcomes and completion receipts by ID. It excludes partial runs from the totals by requiring the full CSV and summary. A result change alone does not establish a regression. The assisted fighter retries after a defeat. After two losses against each enemy breed in the same world, it can skip that fight. These skips and the round and encounter limits are recorded in the JSONL notes.

## Rii ecosystem replay

Select `5145,5155` to exercise the two introductory ecosystem quests. In the 1.94.3 client these objectives have no waypoint. The replay looks for nearby live Wodents (actions 5097 and 5027) and ripe celestial flowers (2269). It prefers local fights when several worlds contain the same monster. It cuts flowers with an available action from 2268, 2270 or 2271 and uses seeds from the inventory for resources 823 and 825. The server decides whether the soil and planting roll allow growth.

These are assisted checks. They use staff travel, boosted combat strength and a test clock. Inspect each JSONL row for skipped harvests or planting, even when the server sent a completion after a skipped goal.

## Rii combat replay

Select `5143` to replay the seven training fights. The assisted fighter uses paths and casts to attack from behind, aim area spells at empty cells, move the dummy onto glyph 1807 and respond to positioning and color instructions. Check for the seven success moments 22540 through 22546 of scene 2543, an empty skip list and a completion receipt for 5143. Staff travel and combat boosts keep this route in the assisted column.

The sanctuary replays (5146 and 5161) omit the combat strength command. The simulator also leaves the character's health and combat stats alone against Grougaloragran in world 1387. Raising health to ten million prevented his finishing spell from ending the encounter. The tests require receipt and acknowledgement of scene 2548 at moment 22532 and the requested quest completion without skipped objectives. Travel is still assisted.

## Astrub crypt

The assisted 2161 replay in world 889 approaches the summoner (3511) within two cells before attacking. Client state 3338 negates non-melee effects, and state 3339 protects the guardian plants (3510). The simulator ignores those plants as attack targets. Look for a 2161 completion receipt and an empty skip list.

## Astrub nest

Assisted hunts preserve the configured escort pool and fixed room rosters when spawning a missing group. Earlier replays could fill every escort slot with a copy of the requested boss. Compare completion IDs and skips when reviewing results across this change.

For Koko the Nutt (3865), the player approaches the protected boss and aims at Nodkokos to turn them toward the boss. The explosion of spell 5554 can remove state 4009 within one or two cells. The player then prioritizes the exposed boss. Placement and turn order can still affect the outcome. These hunts use staff travel and boosted damage.

In Bworkball (1638), teammates look for a receiving position away from the carrier’s lane. The carrier can pass forward with spell 4025. The log records the first confirmed transfer per match. A replay may still lose a match and retry with level assistance.

For 1641 the replay lures the infected Bwork back among the barrels in world 720 and attacks adjacent barrels until the third drink. Check for completion 1641 with an empty skip list. The replay still uses staff travel and boosted strength.

For 2162 the replay selects an available starting cell near the Nanny Larva. The boss fight retains its six AP. The character takes a charge from the barrel (4622), lines up with a trap, tenderizes the larva (4535), arms it (4623) and pushes it (4624). A trap can trigger on either cell of the push. The replay still uses staff travel and boosted damage in the approach fights. Check the skip list alongside the completion receipt, since a skipped fight can still produce that receipt.

## Forgotten Lair

The isolated two-player test for dungeon 81 checks all ten Stasis levels. The first attacker cannot damage the shielded boss. A scout enters the area around a spirit marker, gains spell 4019 and removes state 2324 in melee. The second player can now deal damage. The next round restores the shield. The synthetic arena grants 30 MP for detours. This test does not count as a dungeon clear or a quest completion.

## Evidence by quest ID

The assisted run and the protocol tests can cover the same ID. The CSV keeps both results on one row. The visual ledger is maintained independently. Take a set union of the IDs for a combined count.

* `ProtocolCompleted` counts only quests with a matching successful test and evidence in the same run directory. The prayer route begins beside the altar at level 10 with three fresh characters. It never writes quest state, changes equipment or supplies items after login. The test clock advances by one day between prayers. All 50 daily payments, all 50 duplicate attempts, the fiftieth reward, three reconnects and the denial at level 9 are checked. The route covers two visible IDs, 5259 and 4249. It does not cover travel to the Bibliotemple.
* First Bounty begins beside Ruel after the verdict with 3974 active for zero, two or three characters. After reconnecting, each eligible character has gained 8,077 XP and contributed 3,000 kamas. The account receives title 518 and emote 20230. A repeated request cannot collect the bounty again. This test excludes the trip from court.
* Wikan Dewitt starts with three level 5 characters beside him. Zero, two or three characters have 2158 finished and 2159 active. The test checks the final dialogue, rejects a repeated turn-in and verifies 250 kamas, 577 XP and item 32788 per eligible character after reconnecting. The previous quest and the journey to Wikan are outside this test.
* Ullu starts beside Pappy Pal in Astrub with quest 2170 complete. Four cases check the level 21 gate, a missing prerequisite, a mixed party and three eligible characters. Only the fifth reply completes 2675. Reconnecting checks one item 18768 and 2,308 XP per eligible character. This route excludes the preceding temple run.
* The courtroom route starts at the entrance to world 1214 with three level 15 characters, 3971 and 3972 complete and 3973 active. It checks the opening scene, rejects an early accusation, then obtains the evidence through the Ouginak and Sadida dialogues. It checks the verdict scene, three completion messages, 6,235 XP per character and the start of 3974 after reconnecting. Only 3973 counts here. The trial does not cover the trip from the mine or the bounty payout.
* At the sunken temple, the party starts next to door 25603 with 2700 complete. The test checks five scene actors and waits for moment 16299 of scene 2055 before crediting 2701. Three interviews must then pay 2702–2704 in order. The earlier interview with Laura Craft (2699) has its own checkpoint.
* [The Mission](https://methodwakfu.com/quetes/principales/la-voyageuse-prelude/) (1949) begins beside Pandora in Astrub. The second answer transfers the party leader to Chillberg. The test checks the world load, connected landing cell, position after reconnect, duplicate reply, XP and 5,000 kamas per eligible character. The arrival tile follows client terrain. The guide confirms the destination but gives no tile coordinates.
* [Pandora's Directive](https://methodwakfu.com/quetes/principales/la-voyageuse-prelude/) (1955) starts with the report active after 1954. Talking to Pandora at home must give no credit. In a separate fixture beside the Bibliotemple machine, opening dialogue 2622 completes the objective. Reopening it and reconnecting must preserve a single payout per eligible character. The test does not cover travel between rooms.
* In [Ohwymi](https://methodwakfu.com/quetes/saharach/), the two final reports check the village chief with objective 3836 already completed (1859, 10,000 kamas per eligible character) and the follow-up with the clan member after 1749 and 1859 (1860). Each test starts next to the named speaker. Earlier fights and travel are outside these tests. The cemetery visit (1758) is excluded pending a complete replay of the mycelium interaction.
* The [Amakna reports](https://methodwakfu.com/quetes/principales/amakna/) cover 2705, 2707, 2709 and 2712–2714. Each visit starts with its required history and inventory. The tests check that heroes consume item 19660 at the first exchange, keep 19665 through Laura's report and turn it in at the Bibliotemple for 19661, 19799 and 500 kamas each. The last report uses the client's 5,000 base XP scaled to 5,769 by the server. The guide lists 3,846 XP. The journey between locations remains untested.
* At [Melmac’s enclosure](https://methodwakfu.com/quetes/principales/astrub/), three level 35 characters start beside Melmac with a shared permit. The mixed party has a level 34 follower. A third party has no permit. Check quest 5594 receipts, one mount per eligible character, replay rejection and persistence after reconnecting. The legacy alias 2013 adds no credit. The separate Tour of Astrub tests prepare earlier quests and do not count toward this total.
* For [Mount Zinit](https://methodwakfu.com/quetes/zinit-premiere-partie/), all three characters start next to Otomai on the Lower Slope with the report active. Zero, two or three have completed the prerequisite artifact quest. Reports 3233, 3238 and 3243 check prerequisites 1848, 1409 and 2000 respectively, dialogue replies, duplicate submissions and XP after reconnect. The alternative prerequisite 5169 for 3238 and the paths to obtain the artifacts are outside this test.
* The nine other field visits (1112, 1125, 1224, 1418, 1568, 1761, 1764, 1986 and 2963) begin beside the NPC. Each checks zero, two and three eligible heroes, the dialogue IDs, duplicate replies, XP and saved progress. The test for 1764 also checks item 18190. Starting beside the speaker leaves the trip to the location untested.
* In [Srambad](https://methodwakfu.com/quetes/srambad/), a six-step walk inside the Shadowy House leads to Chad. The party reports to him and faces two guards and their leader. The walk and report count for 1976. Starting the fight does not complete 1977. A separate test starts beside Chad with 1977 complete and checks four replies for 1978, 23,106,230 XP and 10,000 kamas per eligible character.
* In [Xelorium](https://methodwakfu.com/quetes/principales/xelorium-passe/), start beside the house with 2447 complete for zero, two or three characters. Verify the conversation credits only 4850. Using door 25093 should take the eligible leader to world 919 and complete 2448 for each eligible character. Check 54,228,600 XP each after reconnecting.
* At the [Enurado bank](https://methodwakfu.com/quetes/principales/enutrosor/), start at the counter with 1994 complete. Opening the dialogue or stopping before the last reply must not pay 1995. Check item 18601, 32,012,181 XP and 20,000 kamas per eligible character after the third reply and again after reconnecting.
* Each assisted JSONL row records the ID actually played, staff command counts, dialog IDs, scene and moment pairs, acknowledgements and quest completion messages for the leader. A timed continuation receives no acknowledgement. An unknown continuation uses the original moment and is flagged. Seeing a scene message does not establish that the screen rendered it. The counts for dialogs, scenes and completion messages are independent and may overlap.
* The Astrub prologue tests exercise the blocked exit before the conversation, the expected dialogue steps and the transition to the harbour. The Grandmeow exit tests start from saved objective fixtures, reject a stale moment and accept the native end signal. A skipped scene and a watched scene send the same signal. These partial scenarios do not earn protocol completions.
* The Ancient Egg regression starts a local encounter and strikes the egg with a synthetic two-AP spell. It checks charge, replacement, survival, inherited level, damage scaling and state 4602 across Stasis 1–10. On the next player turn, it checks that walking six cells to a shell removes protection 4599. The assisted player tries to reach a shell before using AP. A fight where a surviving second phase needs assistance is still classified as skipped. This isolates the transition from the rest of the boss fight.

## Interpreting a run

* `quests.csv` contains one row per visible entry. Every row is assisted. The story runner can move characters, change the test clock, provide levels or items and arrange prerequisites. Even an Ok result does not prove a normal player can finish. Skipped means a goal or fight rule was bypassed. Failed may indicate a defect, missing automation, inactive events or content disabled by the client. The per-story JSONL files contain the evidence.
* Astrub's arcade kitchen (2149) still uses assisted travel. The chef walks to ingredients, tenderizes and garnishes larvae, then pushes them onto ovens using the client spells. The replay checks at least 400 earned points, the exit scene signal (1844/15522) and the completion receipt. It cannot verify the visual rendering.
* `rooms.ndjson` records three-character deployments across supported Stasis levels with one sampled pack per encounter. It checks bodies, starts, boss counts and scaling against the server's tables. MonsterTests separately checks the multipliers against the client. No victory or AI behaviour is inferred. Approximate plans and insufficient documented positions need review against independent sources. A nonstandard map is listed separately.
* `rooms.turns.ndjson` records a separate opening probe for each deployment. It applies the monster passives and the fight and round start events, then runs the boss or first monster against three stationary characters. The probe omits the full turn order, player tactics and room scripts. A turn with no movement, net AP cost or player damage can be valid. Inspect states and passives, especially for stationary bosses such as the Giant Moon. The dedicated Moon test breaks seven fragments and checks that protection drops and returns at every difficulty.
* TerrainChecks counts deployments where a flood fill examined walking routes from the first player to all starting positions and back. NoRoundTrip flags any disconnected start on the bare arena. This check ignores occupants and special movement. The [Hoodlum dungeon](https://methodwakfu.com/pvm/lampionaute/) regression also draws 24 starting cells with each of 100 random seeds in room six. Before the fix seed 2 selected a ledge at (-55, -150).
* The [Bilby Queen](https://wakfulabs.com/dungeons/larene-dansante/) tests check the distance rule and alternating attack sectors at 35% health across Stasis 1–10. Damage expectations use the server's Stasis scaling.
* The report checks for gaps in each sampled group’s difficulty range and requires one opening probe per deployment. Older reports without the difficulty field can still be read with `-ReportOnly`. Random encounters can change individual outcomes between runs.
* In `quests.csv`, CreditedQuests lists subquests credited by the simulator, CreditedGoals lists individual objectives credited in other quests, FightBoostLevels records level increases after defeats and AdjustedKillGoals lists objectives whose remaining kills were credited. The corresponding AssistedOkWith counts overlap. They count successful assisted rows with these notes, once per category. Empty fields do not rule out other assistance such as staff travel. These diagnostics never grant protocol credit.
* `inspect.csv` lists anomalies and exclusions. `tests.trx` includes the individual JourneyTests. Protocol journeys start from declared level and location fixtures and use ordinary player messages after login. The reset test is a schedule check. None of these tests is a visual completion.
* `summary.json` is produced only after test results and catalogue coverage are checked. Test success means no regression against the repository baseline, not that every quest is supported. Never add automated counts to the visual ledger.

For focused replays, set `JONDO_PLAY_STORIES` to a comma-separated list of quest IDs in named stories. Re-run the full survey after changing a shared rule. Use a fresh directory for each run. Rebuild a report from an existing successful run by passing `-ReportOnly`.

### Schnek Queen

At Stasis 1–10, a two-character synthetic arena isolates the shield mechanic. Spell 6011 places glyph 1173. The first character ends a turn on it, transforms at the next turn start and casts 6007 at the nearest cell of the queen. The second character targets the same edge cell before and after the shield breaks. This checks damage immunity and removal without counting a dungeon clear.

### Abraknelle

The [dungeon 125](https://wakfuli.com/encyclopedia/dungeons/125) regression uses a synthetic arena at Stasis 1–10. It applies the effects of spell 6091 directly to zero, one or two characters, then resolves spell 6092. The ring hits targets one and two cells away and leaves the third cell untouched. Damage to the first character stays the same with a single mark and more than doubles with two. A separate directional test checks the shell's front, side and rear modifiers. These tests exercise effects independently of AI choices, AP costs and cooldowns.
