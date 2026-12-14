# DOFUS Unity — Discord bug reports (14 Dec 2026)

This is a focused contribution based on upstream `main`, without any PTS account,
database, native client binary, temporary QA ports, test access keys or private
runtime configuration. Production/PTS game processes were never replaced.

## Corrections

- **Party HP display:** emit updated native group member sheets after combat
  damage, healing and deaths, using current fighter HP/max HP rather than the
  pre-combat value; outside combat use the character's current resting HP.
  This fixes the party portrait life bar staying at full health.
- **Real equipped pet visibility:** when a pet is actually equipped in inventory
  slot 8 and there is no cosmetic pet override, compose a companion subentity.
  Respect hidden pet appearances. Refresh the actor look after completing
  movement, when the client may lose that subentity.
- **Equipment sets:** requesting preset information is read-only. Browsing
  another saved set must not silently overwrite its equipment with the
  currently worn set. Explicit save/use routes retain their semantics.
- **Astrub silver Dofus:** after earning the four prerequisites to achievement
  1679, talking to NPC Rathrosk (4443) in the council room [4,-19] sets a
  durable, specific criterion for the final objective 5379. The standard
  achievement claim is still used to receive the silver Dofus (item 19629).
  Rathrosk is visible for this eligible final conversation.
- **Pandala → Aerdala:** restore both directions of the two neighboring
  Village/Aerdala transition edges at x=19 and x=20; original targets in
  the captured map scrolls do not exist in current MapPositions.

## Validation in isolated QA

- Builds: compiled the server successfully on the pinned clean upstream PR
  branch; focused xUnit/QA suite results are kept outside the repository.
- Native private DOFUS client, normal-role QA character, separate SQLite
  databases, separate Windows desktop, no foreground stealing:
  * Wore a real pet; its subentity appeared beside the player.
  * Fed a pet with 3 enriched croquettes through the real wire endpoint;
    its experience/level increased and the croquettes were consumed. The
    *existing* feeding implementation passed; this did not require a separate
    production feeding patch.
  * On [8,-18], killed two enemies, ended the turn and returned to the world
    without reconnecting. The reported intermittent freeze **did not
    reproduce** with this two-enemy case; it is not claimed as fixed.
  * Tested Pandala Village -> Aerdala using the native map-change protocol.
    A physical staircase click was not independently confirmed.
  * All four prerequisite Astrub achievements and real NPC talk: server logged
    "earns 1679"; native chat displayed the unlocked achievement. The silver
    Dofus is obtained by separately claiming the achievement, not by an
    immediate NPC item grant. Full GUI reward-claim replay remains to do.
- Automated tests cover the saved-set switch/read-only retrieval, pet
  appearance precedence, Pandala borders, pet growth and silver achievement
  criterion/reward one-time claim.

## Not in this PR

This contribution does not declare global combat freeze resolution or any
upstream parity percentage. Intermittent combat bugs and every native client
animation/interaction require additional reproduction.