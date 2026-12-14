# Playerbots and Forgelance PTS follow-up (14 Dec 2026)

This is the source/test branch for issues reported after the first Playerbots release,
not evidence that the revised build has already been deployed to the public PTS.

## Forgelance: Lake Lance (Lanca do Lago), spell 23432

The 3.6.10.11 player screenshot identifies Lake Lance. Its local shipped
SpellTemplates entry contains three boundScriptUsageData IDs:
21158 (script 18157), 21066 (script 17371) and 21067 (script 17979).
But its grade-1 SpellLevels effects carried only two immediate 3792 markers,
21067 and 21158. Missing 21066 is a plausible cause of the absent water
visual effect. A narrow, deduplicated visual-only 3792 announcement restores
the missing 21066 for a manually cast Forgelance Lake Lance. No damage,
buffs, target, level or item effects are changed. This does NOT make a
measured claim about the full client rendering until a native visual replay.

A separate complaint reports that ALL spell animations look accelerated.
The PTS integration diff did not change client animation speed, a global
Time.timeScale value or generic spell-sequence pacing. Its cause is NOT
established by this server-data test, and no global animation speed
multiplier or forced delays were added speculatively.

## Playerbots

* Identity: 10,000 stable, readable, unique character display names;
  existing bot login/account IDs remain unchanged. On next login legacy
  bot-labeled characters are renamed in place, keeping inventory, guild,
  level and quest history. Alternate suffixes handle an occupied name.
* Party combat: managed bots proactively set the game's native
  auto-join and ready flags at world entry and when accepting a group
  invitation. The code also keeps an explicit fallback join during an
  open placement phase; normal group size, map and fight admission apply.
* Following: per-member stable walkable formation cells around the
  human leader; prefer each member's reserved tile, avoid the leader's
  cell and do not shuffle onto another member's target during movement.
* Equipment: a one-time level/element-appropriate equipment kit
  made from actual craftable item templates. It is persisted in
  dedicated SQLite ledger tables per character; granted UIDs are
  excluded from bot marketplace sales to avoid kit-derived inflation.
  The cost is limited to initial bot login (retries are at least two
  minutes apart inside the existing world-work budget). Normal earned
  gear, prices, quests and game combat rules continue afterward.

The first live PTS release pts-20261214-playerbots-de77fcb27196 remains the
separately verified public release until this branch is built, checked and
explicitly installed. No other session or game client is closed by this work.


## Rollback safety

Renaming old bot characters and seeding non-market gear are persistent migrations.
Rolling back only the binary would make the old Playerbots build look for legacy
Jondobot display names and potentially create replacement characters. The
dedicated name ledger records old and new names, while the starter-kit ledger
records only item UIDs created by onboarding. If a binary rollback is needed,
stop ONLY the affected PTS service and use
2026-12-14-playerbots-safe-rollback.py --execute after a dry run. The script
takes an independent database backup, restores only migrated bot names, and
removes only tagged starter items, preserving other PTS account progress.
