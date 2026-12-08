# Cania quest validation

This chronological report records native gameplay on Dofus Infinite before the upstream port. Earlier incomplete checkpoints are superseded by the final completion of quest 1481. The current upstream already counts quest 1480, but not 494 or 1481. This contribution adds exactly those two IDs and preserves all other played-content entries except the verified relocation of Ripley Scott in 1480. Historical fork totals below are not current upstream totals.

**Cania native validation (8 December 2026): 24/26 (92%).** Manitou quests 2484 and 494 replayed through real victories, item consumption and rewards. Fixed Bob the Enutrof selecting a finished predecessor over active quest 494. One new credit (494); 2484 was already recorded. Global coverage **743/1976 (37.6%)**. [Validation report](docs/cania-quest-validation.md).

## Native Manitou replay

- Quest 2484 accepted through Bob, genuine victory against monster 2802 in arena 166855170, native drop of item 10902 and consumption on reply 70392. Completed at 11:55:29, 3,323,249 XP and item 28276 x1. Already credited historically.
- Quest 494 accepted through Bob after 2484 via reply 7602. A second real victory yielded item 10902. On returning, Bob wrongly opened message 7599 (completed 2484) rather than 7601 (active 494), preventing hand-in. Reordered his existing opening rules so both active quests precede the finished predecessor. No general dialogue semantics changed. Primary dialogue content backed up and reloaded in 2338 ms. Native message 7601 then offered 70392, consumed item 10902, and completed objective 3532 at 11:56:57. Reward: 3,323,249 XP and item 28276 x1.
- Dedicated boosted QA character, QA travel to Bob; no quest items, objective completion or rewards injected. Client remained in background.
- The historical README had 23/26 while content lock had 24/26. Add only the newly verified, previously unlocked 494; leave the discrepancy for separate reconciliation, and do not claim area complete.

Regression gate: 7 CaniaManitouQuestContent and PlayedQuestContent tests passed, zero failed, including the active 494 with finished 2484.


## Cania ritual quest chain replay

**Cania (8 December 2026): 25/26 (96%).** Six prerequisites of quest 1481 replayed from acceptance to native rewards (93 objectives). Quest 1480 was missing from the public content lock and is now credited once. Repositioned Ripley Scott to free the candle and doll interactions; fixed Gralahad to the ritual monster grade, confirmed initial invulnerability and native casts of his ritual axe. Quest 1481 is still in progress (10/13); no completion credit. Global coverage **744/1976 (37.7%)**. [Validation report](docs/cania-quest-validation.md).

- Quest 1473: 15/15 objectives; completion at 2026-12-08T12:10:23; reward 4,430,999 XP, 50,960 kamas and items {'15043': 5}.
- Quest 1476: 15/15 objectives; completion at 2026-12-08T12:11:17; reward 2,247,873 XP, 27,105 kamas and items {'15045': 5}.
- Quest 1477: 20/20 objectives; completion at 2026-12-08T12:13:49; reward 2,247,873 XP, 27,105 kamas and items {'15049': 5}.
- Quest 1478: 7/7 objectives; completion at 2026-12-08T12:15:40; reward 1,123,936 XP, 13,552 kamas and items {'15043': 3}.
- Quest 1479: 16/16 objectives; completion at 2026-12-08T12:29:11; reward 2,247,873 XP, 27,105 kamas and items {'15041': 3}.
- Quest 1480: 20/20 objectives; completion at 2026-12-08T12:34:08; reward 2,247,873 XP, 27,105 kamas and items {'15047': 5}.
- QA character Tebesvalidation, boosted equipment; administrative map travel and provision of ordinary ingredients were used. Quest-specific props, loot, fights, hand-ins and final rewards were obtained normally. Client remained in background.
- Ripley Scott (2316) moved from cell 399 to 426 on map 126616576. The old actor obscured element 484885 (candle, cell 371); after hot reload the real click gave 3 candles and completed objective 8294. His absence at objective 8313 and doll 484912 (cell 387) at objective 8331 were replayed.
- Public lock previously lacked 1480 and 1481; local lock had 1480. Published the missing 1480 rows and revalidated the count against category 5 (26 quests). The 1481 chain is authored but not credited.
- Quest 1481 accepted, objectives 8324-8333 completed by real interactions. Gralahad (3356) was incorrectly grade 1 (zero-based 0), which lacked ritual spells 4438/4439 and initial invulnerability. Grade 2 (zero-based 1) confirmed initial behaviour 4440 and native ally casts of 4439; the boss and ally-must-live rule are unchanged. The final fight attempts were not victories; remaining objectives 8334-8336 and reward still need native validation.

Regression gate: 14/14 CaniaQuestChainContent, PlayedQuestContent and CaniaManitouQuestContent tests passed (0 failures) after the two fixes.


## Boulétisation: final native victory

**Cania completed (8 December 2026): 26/26 (100%).** Quest 1481 (Boulétisation) completed with a native victory against Belxénobuth on round 6, Gralahad alive, all 13 objectives and final rewards verified. Global coverage **745/1976 (37.7%)**. [Validation report](docs/cania-quest-validation.md).

Fight #1049 on 8 December 2026: Gralahad (3356, grade 2) used spell 4439 at 12:54:12, removing state 56 from Belxénobuth (3644) and himself for the vulnerability window. Round 6 began at 12:54:13; the boosted QA character used its equipped ranged weapon (native spell 0, 3 AP) at 12:54:14, dealing 19,000 actual damage; the server ended the fight as victory at 12:54:15. Objective 8334 was then recorded, and the final two NPC replies 20874 and 20876 completed the quest. Native quest rewards at 12:54:19: 2,282,027 XP, 28,780 kamas, item 15044 x1. The player kept Gralahad alive and used his real vulnerability spell; no boss stats, quest state, or rewards were injected. Earlier unsuccessful attempts remain documented. The same boosted QA character and administrative travel/ordinary ingredient provisioning were used for the earlier objectives.

Final regression gate: 14/14 focused content tests passed (0 failures).

## Upstream integration validation (2026-12-08)

Ported onto JondoEmu main at `997455c`. All 392 selected quest, Cania, NPC content and played-quest lock regression tests passed, with zero failures or skips. The upstream lock already contains quest 1480; only quests 494 and 1481 are added. Ripley Scott placement in the existing 1480 lock is updated to the natively verified cell. The proposed upstream count moves from 854/1976 to 856/1976 and Cania from 24/26 to 26/26. Native gameplay evidence comes from Dofus Infinite; the upstream port has not been replayed end-to-end in the native client. No private QA or administrator changes are included.
