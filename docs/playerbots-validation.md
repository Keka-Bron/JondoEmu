# Playerbots validation — 14 December 2026

This report separates automated checks from native gameplay observations. The implementation
and configuration are documented in [Playerbots](playerbots.md). Times below use Europe/Paris;
the private observation files retain their original UTC timestamps.

## Revisions and test setup

The first isolated native run used `1215f218773679804b1011c5d0bdbe0661ee9788`. Its economy,
guild and population observations are identified separately from the follow-up run of
`10733826d57d20b5d887fb1e0ea9e3611fba66a8`, which corrects movement from native map borders.
The final implementation is `1c18579b755dd3f70037fbdb84524c20cb945c4f`, adding reachable
exit selection and serialized combat-turn ownership. Observations retain their own revision
instead of being silently attributed to the last build.

The test server used its own databases, ports and process identities. The native Unity client
ran on an inactive desktop with its own profile and muted audio. The private harness changes
ports and observes or invokes native UI controls; it does not insert combat victories or
quest rewards. Four bots had assigned test goals: two quests, one key purchase and one guild
founding. Their actions still used normal game connections, movement, dialogs and transactions.
The other bots chose their activities through the package's agendas.

The fixture seller started with exactly three Fields Dungeon keys and one Guildalogem. No
additional stock was granted to bots for the marketplace scenarios. Public evidence omits
account names, credentials and raw protocol captures.

## Automated checks

| Suite | Passed | Failed | Skipped |
| --- | ---: | ---: | ---: |
| Package settings, lifecycle and agenda planner | 19 | 0 | 0 |
| Host Playerbot and connection-capacity tests | 111 | 0 | 0 |
| Quest, movement, game entry and fight preparation regressions | 59 | 0 | 0 |
| **Total distinct cases** | **189** | **0** | **0** |

The movement tests round-trip corner encodings through the native decoder. Two additional
cases reproduce the exact map arrivals that stranded live quest bots and submit the resulting
paths to `ConfirmMovementAsync`. Reconnection tests use local TCP frames and verify a single
fight-continuation request without a competing ordinary character selection. The fight-opening
race test pauses a follower's actual transport and verifies that preparation waits for the
complete final party and monster roster.

A further real-map case rejects the three nearest but disconnected exit cells and validates
the reachable exit through movement, movement completion and the native map-change handler.
Eight combat-control cases cover buff ownership changes, simultaneous announcements and
ineligible turns. The real background control-buff exception found during QA led to moving
that ownership read under the fight lock and observing the complete asynchronous turn task.

The tests use the world data from `datos/world.zip`, extracted into `bases/`, as in the normal
test setup. The targeted commands are:

```sh
dotnet test ModSources/Playerbots.Server/Tests/Playerbots.Server.Tests.csproj -m:1 -nr:false
dotnet test Jondo.Unity.Server.Tests/Jondo.Unity.Server.Tests.csproj -m:1 -nr:false --filter "FullyQualifiedName~Playerbot|FullyQualifiedName~ConnectionTests"
dotnet test Jondo.Unity.Tests/Jondo.Unity.Tests.csproj -m:1 -nr:false -p:UseSharedCompilation=false --filter 'FullyQualifiedName~Opening_finishes_automatic_entries|FullyQualifiedName~Failed_opening_releases|FullyQualifiedName~Opening_sends_own_teams|FullyQualifiedName~Own_opening_failure|FullyQualifiedName~Dungeon_regrowth_sends|FullyQualifiedName~Party_leader_follows_a_members_opening|FullyQualifiedName~Queued_board_is_not_sent|FullyQualifiedName~Late_roleplay_map_requests|FullyQualifiedName~SimulatedPlayerTests|FullyQualifiedName~PlayerbotQuestTests'
```

These are targeted regression suites, not a claim that the repository's entire test suite or
every quest and dungeon has been exercised.

## Native marketplace and guild results

| Scenario | Observed result |
| --- | --- |
| Key purchase | One key 8143 bought for 100 kamas; bot wallet 1,000,000→999,900; item delivered and offer removed. |
| Guildalogem purchase | One gem 1575 bought for 10 kamas; bot wallet 1,000,000→999,990; item delivered and offer removed. |
| Seller payment | Bank 0→110; wallet remained 999,993 after the seven kamas of original listing taxes. |
| Guild founding | Buyer reached the guild temple and consumed the purchased gem to create the guild; founder and rank persisted. |
| Guild recruitment | A second bot independently joined through native automatic recruitment; both memberships and the recruitment profile persisted. |
| Autonomous listings | Six bots each moved one owned starting-equipment item into one native listing and paid exactly one kama of listing tax. |

The six autonomous asking prices were 37, 41, 39, 48, 39 and 38 kamas. Each receipt compared an
inventory baseline with the later inventory, listing quantity and wallet. No test goal forced
these six sales and no items were invented. These are verified listings; a subsequent purchase
of each of those six particular offers was not observed in that window.

The low fixture prices make conservation easy to verify. They do not establish that pricing
is calibrated for every item in a populated server economy. The guild join used the normal
automatic recruitment mechanism; it is not presented as a direct-invitation test.

After restarting on 10733826, twelve persistence checks passed in a read-only snapshot and follow-up:
the same purchased key, consumed gem, purchase records, seller bank and wallet, six listings,
two guild memberships, ranks and membership dates were preserved. The reconnect did not
repeat a purchase, restore the consumed gem or grant another payment.

## Native dungeon and quest results

In the native client scenario, a level 30 human's dungeon-search request was followed by an
accepted ready check with three eligible bots about 20 seconds later. This observed interval
includes UI observation and the human's acceptance; it is not a guaranteed recruitment latency.
The group entered the Fields Dungeon through the normal ready check and keyring flow.
All five rooms, including the Famished Sunflower, were won with the same three bots taking
turns and receiving native XP, kamas and item rewards alongside the human. The bots followed,
cast damage and healing spells, and used summons.

The host's free memory subsequently crossed the private harness's 3 GiB floor. The harness
stopped only its own test processes during room 3. That interrupted fight is not counted as a
victory; the four characters' room 3 checkpoint was preserved. After restarting with the border
correction, the same characters were invited through the native party interface and continued
from that checkpoint. Their XP and kamas were exactly unchanged between the second-room
victory and that resumption. Rooms 1–2 were therefore validated on 1215f218 and rooms 3–5 on 10733826.

| Participant | Total native XP gained | Kamas gained | Net inventory units gained |
| --- | ---: | ---: | ---: |
| Human, level 30 | 46,838 | 612 | 40 |
| Bot, level 29 | 45,277 | 678 | 37 |
| Bot, level 30 | 46,838 | 612 | 35 |
| Bot, level 31 | 48,396 | 612 | 39 |

The engine cleared all four dungeon checkpoints after the boss victory. The human used the
exit NPC's normal dialog and all three bots joined the human outside. A separate native party
check confirmed that a level 34 bot accepts a level 30 human's invitation while a level 35 bot
refuses; the temporary test party was then left normally.

Quest 1994 and quest 1958 were both accepted through native NPC dialogs and each advanced a
real objective. Their next routes exposed the border-floor defect fixed in 10733826.

Both quests subsequently completed through native finish events, with the following verified
reward deltas:

| Quest | XP | Kamas | Item rewards |
| --- | ---: | ---: | --- |
| 1958 — Les enseignements d'Archie | 6,226 | 151 | One item 6898 |
| 1994 — Les deux font l'impair | 10,497 | 370 | Two items 393 and two items 881 |

Each began with an empty journal, produced native acceptance, objective and completion events,
and ended with its completion flag saved. Intermediate objectives survived the first restart.
After the final restart on 1c18579b, the completion dates, XP, kamas and reward quantities were
unchanged and both bots rested because their assigned goals were complete. No reward was doubled.
These were QA-selected quest goals; the run does not establish an additional independently
selected quest completion by another bot.

After starting the final 1c18579b server with no human client connected, at least 14 autonomous
monster fights reached native victories within the first few minutes. This separately checks
ordinary autonomous combat after the turn-ownership correction.

Two additional 1v1 Koliseum matches completed on this final build, with native end events,
persisted match/win/placement counters and native reward logs. Those logs reported 315,957 XP
and 4,935 XP respectively, alongside the normal native currency rewards. This PvP observation
does not include a separate before/after inventory and wallet comparison or reward check after
reconnection. A duel also produced
both its winner's and loser's native end events. These were bot decisions and fights after the
final server start, without a human client or an injected result.

## Population and resource observations

The final measurement used `1c18579b` on 14 December, from **01:53:38 to 01:59:08 CET**.
It contains 12 samples at 30-second intervals over 330 seconds, including **180 continuous
seconds with 700 connected bots and 700 characters in the world**. The private Unity client
was closed during this window. The earlier human-group dungeon scenarios have separate receipts.

| Measure | Final observed result |
| --- | ---: |
| CPU average over intervals wholly at 700/700 | **0.153 equivalent core** |
| CPU maximum over those full-population intervals | 0.171 core |
| CPU average over the complete measurement window | 0.224 core |
| Full-population CPU average as a share of the 32-logical-processor host | 0.478% |
| Maximum sampled working set | 857.8 MiB |
| Windows lifetime peak working set | **908.9 MiB** |
| Maximum sampled private memory | 739.9 MiB |
| Minimum host physical memory available | 11.16 GiB |
| Maximum sampled bots in combat | 19 |
| Counted activity/turn exceptions | 0 |
| Observation read errors | 0 |

![Native population, CPU and memory during the final measurement](validation/playerbots-700.svg)

The exception counter covers managed activity exceptions and caught managed fight-turn
exceptions; it is not a claim that every possible task exception is covered. CPU and memory
refer to the **complete server process**, not an isolated marginal cost per bot. Expensive
activities are bounded: 700 sessions do not imply 700 concurrent tactical planners.

This is a short observation window, not an endurance test or a test with 10,000 connected
sessions. It measures restored persistent characters; first-time creation of a large roster
is not isolated in these figures. Human-group behaviour was exercised separately and is not
included in the final no-client resource window.

The [anonymized evidence summary](validation/playerbots-20261214.json) records exact resource
values, revision provenance, automated counts, dungeon rewards, quest rewards and economy
conservation checks. The observations from earlier builds are not relabelled as final-build tests.

## Scope and limits

- 10,000 is covered by configuration, unique-identity and in-memory planner tests. Only 700 native
  sessions were measured in this validation.
- The dungeon reserve can use available bots beyond its warm standby target, but still needs
  eligible levels, legitimate keys and real access. Fully committed or ineligible characters
  cannot fill every possible search immediately.
- The quest planner defers unsupported bespoke puzzles, special battles and complex prerequisite
  chains. A planner decision or saved agenda never counts as a completed quest.
- The tested server gives new characters 1,000,000 kamas. Creating 700 new bots therefore introduces
  700 million kamas; 10,000 would introduce 10 billion. The package never refills this balance,
  but an owner must account for the initial capital when choosing server defaults.
