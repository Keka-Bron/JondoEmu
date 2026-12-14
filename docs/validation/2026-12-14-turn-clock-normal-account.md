# Dofus Infinite - turn-clock verification with a normal player account (14 December 2026)

## Provenance and isolation

Tested a **private, loopback-only Windows QA server**, compiled from the follow-up
branch with the current official turn-time formula applied. The production PTS was
**not** restarted or modified by this test. Test database and game processes used
separate paths/ports (49371-49375); other sessions remained untouched.

A native Unity 3.6 client reached its title screen on a *non-input* desktop with
audio disabled, but the memory guard stopped **only that QA client** when free RAM
fell to 2.75 GiB. Consequently, this report must **not** be presented as a
completed graphical-client combat test. The complete fight-clock validation below
instead uses genuine authenticated game sockets via Jondo's headless client:
character selection, entering the roleplay world, attacking real monster groups,
accepting placement, start-of-turn notification, expiration and combat sequence.
The headless client transmits the same native binary protocol through the normal
game handlers but does not render Unity visuals.

The isolated test API requires a secret key, but its activation normally grants
all QA accounts admin. **For this QA build only**, slot 1 was explicitly set to
Roles.Jugador=1, slot 2 to Roles.Administrador=5, and the test-key-specific
one-hour turn extension was suppressed at the real ConfirmAsync call site.
Neither QA-only change is part of the production patch. Both roles were checked
independently in the test auth database.

## Actual in-game PvM fights: player vs administrator

| Account | Role in database | Level | Base AP/MP | Fight | Server jzc | Timed jyt | Measured elapsed |
| --- | ---: | ---: | --- | ---: | --- | --- | ---: |
| Horlogeur | **1 - normal player** | 30 | 6 / 3 | 1001, real 2-monster field group | jzc f2=400 | jyt, no carried time | **40.043 s** |
| Thermion | **5 - administrator** | 30 | 6 / 3 | 1002, real 5-monster field group | jzc f2=400 | jyt, no carried time | **40.005 s** |

The normal player had the ordinary in-world game session, non-bot fighter, and
two monsters. The administrator had the same level/base AP/MP and a separate
real field fight. Both turns expired server-side after almost exactly 40 seconds.
There is no role-specific branch in TurnDeciseconds.

The current official PvM formula for level 30 with 6 AP and 3 MP is
15 + 6 + 3 + floor(30/20) + 15 = 40 seconds. The first +15 is the
original base, the level bonus was introduced in 3.1, and the final PvM-only +15
was introduced in 3.7. PvP omits the final +15, so the same build gives
25 seconds for the same level and stats (automated rule tests).

### Carry-over observed on real game sockets

On ending an administrator turn early, the actual outgoing frame was
jyt f1=86 f2=13825567; the next native jzc included f4=86
with f2=400, hence **48.6 seconds** on the next turn. A later early
admin finish carried **126 deciseconds**. The normal player likewise carried
**82 deciseconds**, and its next jzc included f4=82. This confirms
that both ordinary and admin accounts use native time carry packets, with no
admin-only override. Automated rule tests also exercise the **60-second
ordinary cap**, PvP timings, special Dreams turns (90 seconds), the guided
tutorial exception and monster/summon durations.

## Test status

- **31/31** focused dynamic-formula and turn-wire regression tests passed.
- **1179/1179** server tests and **126/126** related combat tests passed on
  the Playerbots/Forgelance follow-up revision before this formula amendment.
- Real role 1 and role 5 authenticated game-session clock expirations measured
  **40.043 s** and **40.005 s**, respectively.
- The PTS itself still runs the earlier playerbot release unless separately deployed.
- These results are for **actual game sockets, not a fully rendered Unity fight**.
  The graphical client was stopped by the protective RAM guard before combat.

## References

- 2015 official mechanic, base 15 s + 1 s per base AP and PM, half unused
  time carried, 60 s cap: https://dofusbycalinette.wordpress.com/category/evenements/mises-a-jour/page/4/
- Dofus Unity 3.1 (April 2025): +1 s every 20 levels up to +10:
  https://guidactik.com/dofus/resume-de-la-mise-a-jour-3-1-de-dofus-unity/
- Dofus 3.7 (October 2026): +15 s only in PvM, excluding summons and Dreams:
  https://www.dofuspourlesnoobs.com/mise-a-jour-307.html

The PTS client is **3.6.10.11**, preceding the 3.7 timing increase. The formula
above deliberately follows current official live rules as requested, rather
than preserving every 3.6-era timing value.
