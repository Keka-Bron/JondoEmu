# Follower delivery and optional encounter harvests

This change fixes a stale recovery NPC after a real follower grant and adds an explicit harvest option for an existing interactive encounter. It does not validate quest 2482 as played, change quest coverage, award a victory, or install the remaining quest dialogue and objective catalogue.

## Follower visibility

Quest completion can make a recovery NPC visible before the following dialogue effect grants its follower item. A criterion such as `PO!27751` becomes false only after that grant. The item was correct in authoritative inventory while the client could retain the recovery actor.

After a successful walking-follower grant, the server now re-evaluates only NPC criteria naming that item for the current character. This covers the equipped follower and the bag when another follower already occupies the native slot. It does not re-enter the map or close the dialogue merely because an actor disappeared. The normal explicit dialogue close still sends `DialogLeaveEvent`.

## Encounter harvest

The optional file `content/interactives/scripted_harvests.json` declares three native thorn elements. A configured element takes ownership of its click after normal element and skill-instance resolution, before scenery or quest-click credit. Its existing encounter criteria remain authoritative.

A reservation prevents simultaneous clicks on one site. A failed encounter start releases that reservation and sends the native interaction error. Once an encounter really starts, the site is spent before any bonus is delivered. A transport failure after fight creation or inventory delivery cannot make the same click reusable. The bonus is independent of normal monster drops, uses the real inventory handler, and never completes crafting or a quest.

Normal map declarations show availability for the configured scope. Each site has an independent cooldown. Definition reload preserves active reservations and cooldowns. Timers may expire only their own reservation; an old timer cannot reset a later harvest. State is held in memory across reconnects and reloads, and resets on server restart, following the existing resource manager's lifecycle.

## Source limits

The element, item and monster identifiers come from the client catalogue. The optional thorn settings are an explicit reconstruction based on the [Les risques du métier guide](https://www.dofuspourlesnoobs.com/les-risques-du-metier.html):

- The 50% click bonus is described by the guide; a quest-specific primary probability rule has not been recovered.
- The configured 300 seconds implement the guide's approximate five-minute regrowth. The exact official timing is unverified.
- World scope, starting the cooldown after encounter creation, and persistence across server restarts are not established by primary quest data.
- The existing resource protocol is reused for depleted and restored appearance. Automated protocol checks do not certify the actual client's rendering.

These qualifications remain separate from any later native quest proof.

## Reproducible checks

The repository's normal four-suite publish gate runs the new tests without a local machine path or an alternative production content tree. The existing portable Valonia fixture accepts an optional private catalogue; its previous default catalogue and all previous cases remain intact.

The new checks use the repository's isolated test databases and loopback sessions:

- Real Serpyn handover through the NPC handler, exact serpe consumption, inventory-add-before-recovery-removal ordering, occupied follower slot, Marthos nonregression, refused prerequisites, stale repeats and explicit dialogue close.
- Real encounter creation with eight living native enemies, four deterministic bonus boundaries, no guaranteed victory loot, no quest payment or craft shortcut.
- Ineligible and contradictory clicks, native interaction errors, failure before or after actual creation/delivery, and refusal to restart or reroll a spent site.
- Atomic contention, independent sites, explicit character scope, the exact 300-second boundary using an isolated clock, stale timer ownership, definition reload and real dispatch.

Fixture progress and deterministic random values are confined to tests. They are not native gameplay evidence. A separate QA run on the combined compiled runtime also observed the unchanged wall-clock timer after more than 300 seconds; that result is not used to increase quest coverage.
