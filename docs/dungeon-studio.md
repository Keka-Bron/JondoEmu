# Dungeon Studio

The dungeon catalogue combines `datos/dungeons.json` with content in
`content/world/dungeons.json`. The base file is never edited. Existing numeric entries in
the content file remain whole-record replacements, with their written room order and last
room. They are not migrated. New dungeon IDs also use that format.

Edits to catalogue records instead write only changed fields under `_overrides`, e.g.
`"_overrides": { "1": { "exit": 123 } }`. Before deriving room order, expedition bosses
and `LastRoom`, the server overlays these fields on the current catalogue and keeps the
record's catalogue semantics. A whole-record entry for the same ID wins. Fields in a patch
replace whole values; null removes a field. Other fields, including new base defaults, remain
unfrozen. Studio permits only fields read from catalogue records by the server (`name`,
`minLevel`, `optimalLevel`, `difficulty`, `entrance`, `exit`, `rooms`, `bosses`, `keyring`,
`required`, `autoGroup`, `quarry`, `roster`). Authored-only rules such as `door`, `hub` and
`next` still require an explicitly authored whole record. Existing unknown patch metadata
is retained. The editor displays raw catalogue order, not the server's computed state.
The server must be updated before using these edits: older versions ignore `_overrides`.
Malformed override data, invalid numeric IDs and IDs absent from the base catalogue fail
the load rather than falling back to different dungeon data. A failed reload leaves the
previously published dungeon tables in place. Studio also rejects orphaned override IDs.
If the content file is unreadable or malformed, the server cannot determine whether it
contains overrides and fails closed.

Post-boss routes are shown on their dungeon's page by dungeon ID and saved separately in
`content/world/dungeon_exits.json`. Studio allows one route per dungeon. If existing data
contains several, it reports the conflict and leaves them untouched. The server itself can
read multiple routes, indexed by boss room and exit room. A route
requires the dungeon, boss room, exit room and landing cell. NPC and reply IDs describe
existing content; the editor does not create NPC placements or dialogues. Studio sets the
dungeon ID from the selected page. Newly duplicated boss or exit rooms are rejected; some
existing data already shares exit rooms and should be reviewed independently.
The exit form searches existing maps and NPCs, previews cell data, and offers the selected
NPC's template replies. Manually entered IDs remain possible when catalogue data is
unavailable; unknown reply IDs are retained. The grid warns about missing or non-walkable
cells but cannot prove an in-game landing is correct. NPC markers come from the merged
placement data; some base placements are inferred rather than measured.
Click a template reply to add or remove it; selected replies are highlighted. The list shows
up to ten replies at once and scrolls, with full text on hover. The editable reply ID field
remains available for IDs absent from the NPC template.

Dungeon records use individual fields; map selectors support searching and map lists show
ID chips, with names and coordinates on hover. Click an ID to copy it, or its cross to remove it.
Click a single map's displayed description to copy its ID. For a single map, press Enter to use a
typed ID, including one absent from the catalogue; the cross in the search field clears an optional map.
Bosses and the roster, quarry and alone room rules
support monster searches by name or ID, including manual entry of an unknown positive ID. Empty rooms and new rule maps are selected from the current
room list; existing maps outside that list remain visible until explicitly removed. An empty roster
uses the server's usual monsters. Next-room links require a destination before saving. Hub, colours
and lingering remain editable as JSON. The translated dungeon name appears in the list and is
searchable when client texts can be matched unambiguously to the catalogue name; otherwise it is
marked unavailable on the dungeon page. Clear an optional field to remove it. Fields the server cannot override on a
catalogue record are read-only. Dungeon and exit edits have separate save/discard controls,
and unsaved edits block switching dungeons. Unknown fields and other records are retained.
External file changes block saving, rather than silently
overwriting them. Restart Studio to pick up external changes. Restart the server for
dungeon replacements; its content reload also refreshes post-boss exits.

Required items can be searched by name or ID, added with a quantity, and removed individually.
Unknown positive IDs can be entered manually. Existing entries without a quantity retain their
implicit quantity of one until edited; quantities must be positive integers to save.
