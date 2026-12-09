# Kingdom of Amakna — quest 2487 restoration draft (2026-12-08)

Historical development notes. Earlier incomplete checkpoints are superseded by the native completion report [amakna-quest-validation.md](amakna-quest-validation.md). Local-only QA accelerators mentioned in these notes are not part of the upstream contribution.

Baseline: JondoEmu v1.0.61, public merge 95462b9. Kingdom of Amakna remains **36/38** and overall coverage **847/1976**. No played-quest lock or README completion counter changed. This branch is a reviewable draft, not a production deployment.

## Implemented in the draft

Quest 2487, Cultures et turpitudes: acceptance and temple dialogue; three field escort maps; two protected wave fights, including retry replies; Gobergine's 100,000-kama and alternative juice paths, with inventory/payment checks and character-specific phase marks; the return conversation with Simple; Grobe gardener introduction; a candidate hut interaction; six independent deliveries of twenty resources; gardener's quiz, five-minute wrong-answer penalty and compost grant; the return to Simple, spirit reveal, controllable ally in the garden gnome fight, Silvosse's judgement and the final temple report.

A reusable NPC harvest handler and content file implement 30 sites across six regions. It reserves a site before granting anything, uses the real inventory system for 1–2 resources or a solo encounter with 2–4 resources on victory, releases a site after a lost fight, prevents a duplicate fight reward, and imposes a 20-minute character/map/NPC-specific cooldown. Grobe sites require alteration 88. The content is disabled by the quest's actual objective/phase gates for other characters.

## Regression evidence

- Content/Quests tests: 928 passed, 0 failed (including three new harvest tests).
- Harvest tests cover independent characters/sites, the exact cooldown boundary, duplicate fight completion, loss recovery, all 30 configured sites and six item IDs, and the ghost alteration requirement.
- The primary server was not restarted or modified. The existing background native QA client was reachable, but all four dedicated Tebes QA characters lacked the prerequisite quest records. No quest progression was injected.

## Outstanding native validation / known draft limitations

- All reply ordering and inferred NPC cells must be checked in the native client. In particular, hut candidate 534911 and the mine floor at 207619084 are not visually verified.
- Exact harvest encounter probability is not captured: 50% is a draft parameter. Cooldowns are kept in process memory, survive relog, and reset on a server restart. Reappearance currently relies on a refreshed actor snapshot; automatic appearance while standing still and pact hints are not implemented.
- Simple's round-12 victory behavior in the protection fights is not explicitly implemented by this patch; the native starting spell may provide it, which must be checked. All three combat outcomes, actual reward 7015, persistence and reconnect paths require end-to-end testing.
- Quest 2488 (Qui nous protège du Protecteur ?) remains to be restored and tested, with prerequisites 2487 and 2423.
- Do not merge this draft as a completed area or raise coverage until both quests have been completed with observed rewards in the native client. No claims of native completion are made here.

Reference for the mechanics: https://www.dofuspourlesnoobs.com/cultures-et-turpitudes.html . Template IDs are derived from the local client catalogue and read-only world database; no guide images or dialogue text are included.

## Primary integration and native QA follow-up (2026-12-08)

- The 2487 restoration was integrated into the primary source without replacing unrelated content. The first deployment passed the full publish gate (8,214 tests, zero failures), and the previous server/database were backed up before restarting.
- Four prerequisite quest records (2486, 2408, 2176, 2423) were prepared solely on the dedicated local QA character, without granting their rewards. Quest 2487 itself was accepted and played through the native client.
- Ten objectives have been observed: 18930 through 18938, and 18987. Both protected escort fights were won with Simple alive. Gobergine's 100,000-kama payment was verified against the character balance. The native hut interaction 534911 was successful.
- Direct harvest and actual resource-protector combat were observed. One Terrdala combat awarded five items because the native guaranteed drop stacked with the custom reward. The corrected reward is inserted in the normal combat-loot dictionary, replacing only the matching resource drop and preserving other rewards. The six targeted tests passed before introducing the QA clock.
- An optional loopback-only, account-and-character-scoped harvest clock has been added for native regression runs. Without its separate explicit local configuration the delay remains twenty minutes. This does not bypass the native dialogue, actual combat, random quantities, inventory delivery or objectives.
- Quest 2487 is still in progress; the final delivery, quiz, encounter and reward are not yet certified. Do not advance the public coverage counter. Quest 2488 has a separate draft branch, not deployed or native-certified.
