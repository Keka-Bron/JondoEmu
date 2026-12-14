# Playerbots and Forgelance follow-up (14 December 2026)

## Forgelance: Lake Lance, spell 23432

The client's SpellTemplates entry for Lake Lance binds three visual scripts:
21158 (script 18157), 21066 (script 17371, the water effect) and 21067 (script 17979).
Its grade-1 SpellLevels effects announce only two of them as 3792 markers, 21067 and
21158, so the water effect was never played.

When a Forgelance casts Lake Lance on a cell and the cast announces 21067 but not 21066,
the server now also sends the missing 3792 script action for 21066. It is a visual action
only: no damage, buff, state, target or item effect is added, and it is not sent twice if
the data ever carries 21066 itself (`ForgelanceTests`). Whether the client renders the
whole water effect still needs a check in the client.

No client animation speed, time scale or spell-sequence pacing was changed.

## Playerbots

- Names: each managed bot gets a generated, readable character name (three syllables from
  fixed lists, 10,000 unique names, no "bot" in them). Login accounts stay the same. A bot
  character still under its old label (`Jondobot-Aa`, `JondoBot-001`) on the bot's own
  account is renamed once, in place, keeping its id, inventory, guild, level and quests.
  If the name is taken, a lettered suffix is tried.
- Party combat: managed bots turn on the game's own auto-join and auto-ready options when
  they enter the world and when they accept a group invitation, and join their leader's
  fight only against monsters, through the ordinary admission checks.
- Following: each party bot keeps a stable walkable cell around the human leader, never the
  leader's own cell, and does not move onto another member's cell.
- Equipment: a bot gets one level- and element-appropriate outfit, once, from real item
  templates. It is recorded per character in its own tables, and the bot never lists those
  items on a marketplace.

Rolling these changes back is described in `docs/playerbots.md`.
