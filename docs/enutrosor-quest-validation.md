# Enutrosor — native validation, 9 December 2026

Native gameplay evidence below comes from Dofus Infinite. The historical fork total is not the current upstream total. This contribution adds the six missing Enutrosor quest IDs to upstream main at 4bd51ec without importing other areas or private QA modifications. The Nidas replay used the shared Levitrof delayed-execution correction already proposed in the Kingdom of Amakna contribution (PR #302); that combat change is not duplicated here. Review and integrate it alongside this contribution for the same combat behavior. The native route has not been replayed on the isolated upstream branch.

## Scope

Six previously uncredited quests (1500, 1492–1496) have actual completed journals and reward-payment log entries. The previously credited prerequisites 1504, 1505, 1506, 1497, 1498 and 1499 were replayed, but not counted twice.

| Quest | Native completion | XP | Kamas |
|---|---|---:|---:|
| 1500 | 03:24:36 | 4,430,999 | 50,960 |
| 1492 | 03:25:05 | 1,312,499 | 21,990 |
| 1493 | 03:30:34 | 2,624,999 | 43,980 |
| 1494 | 03:31:42 | 2,624,999 | 43,980 |
| 1495 | 03:49:01 | 5,249,999 | 87,960 |
| 1496 | 03:50:04 | 2,624,999 | 43,980 |
| **Total** | | **18,868,494** | **292,850** |

## Restoration and evidence

- Quest 1497: restored quest-scoped groups of 1, 3 and 5 poachers, native wins and drops confirmed. The three group restoration tests are included in the preceding commit d8d0b39. The final dialogue consumed one tusk; eight remained. Exact original spawn positions and the expected number of consumed tusks have not been independently established.
- 1500: authentic dungeon entrance, Phossile encounter and native victory, exit dialogue and professor's final reward.
- 1492: calculator quest, two royal guards defeated, banker dialogue, the treasurer reached on his retreat map, final delivery and actual reward.
- 1493: both encounters completed. Three mine bandits relocated from overlapping monster-group cells to accessible cells 283, 312 and 341; the old placements are tombstoned and their replacements are visible only in the correct active quest phase. Actual NPC conversations, fight victory and recovered watch handover verified.
- 1494: four barrel interactions and the counterfeit ambush at the fifth, followed by actual item drop and final reward. The guaranteed ambush at that barrel is a provisional implementation of the unmeasured official random encounters, not a claim of exact encounter probabilities.
- 1495: initial defeat in the native Nidas fight due to the pilot targeting the controlled Boubourse and leaving a delayed lethal enemy alive. Replayed using observed actor teams, prioritizing Levitrofs, preserving the allied summon and completing the four reinforcement waves. The original enemy Boubourse was the last hostile actor and was defeated to obtain the actual native victory. The nose hair (15292) dropped and was handed to Richard; reward paid.
- 1496: royal seal obtained through dialogue, real private audience entrance and exit, four confrerie leaders investigated, Paperus defeated, second royal audience completed, professor's final dialogue and reward.
- No direct quest completion, reward or fight-state injection was used. Dedicated boosted local QA character, admin travel shortcuts and ordinary dungeon-key fixtures were used. The full route is not certification of ordinary-character difficulty, all alternate dialogue choices, or every official spawn coordinate.
- New played-row locks protect the authored dependencies of these six completed quests, including the three changed bandit placements. This is a structural regression guard, not evidence that every optional branch was played.
- Progress: Enutrosor (Enurado) **33/33 (100%)**; global **856/1976 (43.3%)**. The 27 historical Enutrosor entries are retained, rather than counted again.

## Regression gate

- Primary source: 45/45 targeted tests passed.
- Fork release tree: 56/56 targeted tests passed. The first gate caught an already-local Srambad ambush visibility fix (1555) that had not been synchronized; the exact three existing dialogue/spawn changes were ported and the gate then passed. No new Srambad completion is counted.

## Upstream integration validation (2026-12-09)

The first integration run identified missing royal-chain content (932 passed, one played-content lock failure). The relevant Enutrosor dependencies from the earlier restoration were then ported: eight fight declarations, fifteen objective bindings, thirteen additional dialogue blocks, two updated dialogue blocks and six additional NPC placements, plus the four royal-chain integration tests. Unrelated Srambad changes remain excluded. All 24 focused tests and all 937 selected quest, content and dimension-dungeon/post-boss regression tests passed on the resulting branch, zero failures or skips. The six new played-quest entries are preserved exactly, with every upstream entry retained. Proposed upstream coverage at 4bd51ec: Enurado 27/33 to 33/33; overall 858/1976 to 864/1976 (43.7%). Reconcile the aggregate if the pending Amakna PR #302 is merged first.
