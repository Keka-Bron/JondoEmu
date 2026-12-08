# Sufokia quest validation


## Native validation of profession contracts (8 December 2026)

- Quest 943: profession 28, native acceptance, 15 quest items (13288) from actual harvests, delivery and consumption, completion at 2026-12-08T11:28:22; reward 20,009 XP, 552 kamas and item 10403 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.

Regression gate: 15 PlayedQuestContent and TebesDailyProfessionQuest tests passed, zero failed.


## Native validation of profession contracts (8 December 2026)

- Quest 944: profession 2, native acceptance, 15 quest items (13290) from actual harvests, delivery and consumption, completion at 2026-12-08T11:33:05; reward 20,009 XP, 552 kamas and item 695 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.


## Native validation of profession contracts (8 December 2026)

- Quest 945: profession 24, native acceptance, 10 quest items (13289) from actual harvests, delivery and consumption, completion at 2026-12-08T11:41:25; reward 20,009 XP, 552 kamas and item 10398 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.


## Native validation of profession contracts (8 December 2026)

- Quest 946: profession 26, native acceptance, 15 quest items (13292) from actual harvests, delivery and consumption, completion at 2026-12-08T11:45:30; reward 20,009 XP, 552 kamas and item 10402 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.


## Native validation of profession contracts (8 December 2026)

- Quest 947: profession 36, native acceptance, 10 quest items (13291) from actual harvests, delivery and consumption, completion at 2026-12-08T11:51:35; reward 20,009 XP, 552 kamas and item 10405 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.


## Native validation of profession contracts (8 December 2026)

- Quest 948: profession 41, native acceptance, 10 quest items (13293) from actual monster victories, delivery and consumption, completion at 2026-12-08T11:53:22; reward 20,009 XP, 552 kamas and item 10404 x1.

Dedicated boosted QA character; profession levels set to meet eligibility, ordinary QA map travel between locations. No quest items or completion/rewards granted by commands. Actual harvest and battle loot, item delivery and persisted journal verified.

## Upstream integration validation (2026-12-08)

Sufokia is already recorded as 57/57 in JondoEmu main at `aa76d34`; the six profession quests (943-948) already have played-content lock entries. This contribution preserves both the upstream quest counts and those entries. It adds the independent native-client replay evidence above and dedicated regression coverage, not new completion credits or changes to the runtime implementation.

The new SufokiaProfessionQuestTests exercise the existing profession-level requirement, contract selection and acceptance handlers, rejection of incomplete deliveries, harvest location rules and quotas, actual item consumption, XP/kamas/item rewards, journal persistence, duplicate-reward prevention and next-day eligibility. For quest 948, the test checks the extracted native monster drop declaration and uses an isolated inventory fixture for deterministic handover rather than depending on random combat loot. The live Dofus Infinite replay obtained the quest items from actual monster victories.

On this upstream-based branch, all 9 selected SufokiaProfessionQuestTests and PlayedQuestContentTests cases passed, with zero failures or skips. This includes six new profession-contract cases. Native gameplay was recorded on Dofus Infinite, not repeated in the upstream client. No private QA or administrator changes are included.
