# Kingdom of Amakna — native validation, 8 December 2026

This report records native Dofus Infinite gameplay, with the final linked quest completions on 9 December 2026. Historical fork totals below are not current upstream totals. The upstream contribution retains JondoEmu main at 4bd51ec, adds only 2487, 2488 and 2489 to its played-quest manifest, and excludes the local-only accelerated harvest clock and its tests. The actual public cooldown is twenty minutes.

## Cultures et turpitudes (2487): completed

- Native client, dedicated local QA character; build 7537336. Accepted the quest and completed all 24 objectives (18930–18952 plus 18987). Two protected escort encounters were won with Simple alive; the garden gnome encounter was won with its ally. The native hut interaction 534911 was successful.
- Verified Gobergine's 100,000-kama fee. Harvested all six ingredients via the actual NPC interactions and resource-protector combat. After detecting a stacked guaranteed native drop, replaced only the matching reward in the normal loot dictionary. Subsequent harvests respected the intended 1–2 direct / 2–4 victory quantities. All six families reached 20 or more; exactly 20 of each (120 total) were consumed by the gardener.
- Completed the gardener's quiz, obtained compost 28443, used it, revealed the spirit, won the final encounter and completed Silvosse's scene.
- Reconnected the native QA client after a stale hidden dialogue, preserving progress; completed the final Epuop Tik dialogue at 15:18:22 local. Journal: completed flag 1. Actual reward: +87,960 kamas and +5,249,999 XP. Inventory remainder: 28439 x1 and 28440 x1, no remaining compost.
- QA setup only: four prerequisite quests (2486, 2408, 2176, 2423) and later 2149 prepared on the dedicated test character; ordinary elixir 23598 supplied for the ghost interaction. Its actual consumption produced alteration 88. Boosted QA stats, admin travel and a separate local-only two-second harvest cooldown were used. No objectives, quest ingredients or final rewards for 2487 were granted by admin commands. Public code uses the normal 20-minute cooldown; QA acceleration is not included.
- Local full publish gate: 8,224 tests, zero failures. Server and world database were backed up before deployment. Native client inputs stayed in the background.

## Boundaries and remaining work

This verifies one complete playable route, not every optional variation or exact official timing. The alternative juice route and round-12 escort resolution were not independently replayed. Some harvest sites were visually obstructed; all six resource families were collected through accessible sites. The encounter probability remains an inferred 50%; cooldowns are in-memory and reset on server restart. The restoration draft is historical; its initial incomplete status is superseded by this observed completion.

Kingdom of Amakna: **37/38 (97%)**, total **848/1976 (42.9%)**. Quest 2488 remains incomplete and is not counted.


## Qui nous protege du Protecteur ? (2488) and Flovoraison (2489) — completed 9 December 2026

The previous partial-restoration status is superseded by the actual native completions.
- Quest 2488: 24/24 objectives, all twelve protector sigils, forge and four Almanax blessings, linked Dofus ritual, final rescue. Quest 2489: 8/8 objectives, four seed exchanges, actual mushroom pact, Belladone's five-room dungeon, two collars and both wild spirit exchanges, the calice and Dofus transformation. See [the chronological restoration report](amakna-2488-restoration-draft.md) for earlier checkpoints and fixtures.
- On 9 December the old stalled combat was abandoned through the normal UI. The new native Silvosse encounter began at 02:46:12. Converted corrupted Gnauls to real controlled allies and retained them to amplify Verdoyant healing (12,000, 18,000, 24,000 and 30,000 observed). Used the existing opt-in background client turn-intent path for controlled summons, not direct server state writes. At 02:52:35 Silvosse reached 200,000/200,000 life. The server registered victory at 02:52:41; the native result panel showed VICTOIRE and the real victory witness was persisted. The driver's initial result read was too early; the independent subsequent UI/DB check passed.
- Native Silvosse dialogue completed objectives 18973-18974. Simple's final dialogue consumed Verdoyant and completed Flovoraison at 02:53:02: +105,552 kamas, +6,299,999 XP. Silvosse's final dialogue completed 2488 at 02:53:04: +87,960 kamas, +5,249,999 XP. Both saved journals show Completed=1. No direct quest objectives, target quest rewards or victories granted.
- The installed server's release gate passed 8,271/8,271 tests before this native replay. The QA character was boosted, used travel shortcuts and prerequisite equipment/ordinary material fixtures as documented. This is a verified solo route (without Masse), not certification of every optional dialogue, exact balance or alternate route. The historical initial chest placement was corrected after its first use; that specific fresh-character replay is still not independently repeated.
- Coverage: Amakna 38/38 (100%), World Quests 80/145 (55%), all 850/1976 (43.0%). 2488 and 2489 were absent from the existing played-row manifest and are newly counted. 2446 was already present and is not added again. New dependency locks preserve authored rows needed by these routes, not a claim every optional branch was individually played.

## Upstream integration validation (2026-12-09)

Ported to JondoEmu main at `4bd51ec` with upstream content preserved. All 970 selected quest, content, Belladona, Levitrof, Silvosse and post-boss exit regression tests passed, with zero failures or skips. The played-content manifest gains exactly three quest IDs (2487, 2488 and 2489) and updates the existing 2446 dependency without double counting. Proposed coverage: Kingdom of Amakna 36/38 to 38/38; World Quests 79/145 to 80/145; overall 858/1976 to 861/1976 (43.6%). Native gameplay evidence comes from Dofus Infinite; the upstream port has not been replayed end-to-end in the native client. Local-only QA acceleration is excluded.
