# Map gate editing

The Studio map-events page edits the current server's plate gates in
`content/maps/gates.json`. Select a map, enter element IDs or pick client elements, and
click cells to toggle plates or obstacles. Apply the draft, then save. Other gate
properties (including criteria, shape, inside/outside and announcements) are retained
and shown read-only. Conflicting entries for the same map must be resolved separately.
External changes to the plate or either cross-map file cause saving to fail instead of
overwriting them or validating against stale data.

Both tabs offer map searches by ID, coordinates or area name. Cross-map fields use
the same compact search and selected-map description as the dungeon editor; Enter
accepts a manually entered map ID, and the clear button restores the target's
source-map default. Interactive elements can be searched by element ID, cell or gfx
on the selected map (source for levers, destination for targets). Picking an element
fills its ID; plate gates use the add-element/use-as-lever buttons. Manual element
IDs remain editable when the client catalogue has no matching entry.

The server requires at least one plate and at least one gate element or obstacle. A
lever is optional; when supplied, it also needs an interactive declaration in
`content/interactives/messages.json` and may be intercepted by another action. Reload
server content after saving.

The cross-map tab edits `content/interactives/interactive_triggers.json` and
`interactive_gates.json`, not the former `map_events.json` format. A trigger has a
source map and lever element and one or more targets. Each target has a target map
(defaulting to the source map), element, non-negative state and optional timeout in
seconds. State 0 is initial/closed; a positive timeout returns a changed state to 0.
Repeating an already active state does not restart its timer. States are shared by all
players and reset on content reload or restart.

Separate gate entries associate a target map and element with cells. A closed gate blocks
movement and passages through those cells; opening it restores their original walkability.
The older inline `obstacles` field instead explicitly opens its cells. A cell cannot belong
to different targets, and a target with cells or obstacles only supports states 0 and 1.
The editor validates both files together, preserves unedited fields, checks both files for
external modifications, and saves one file at a time. It also checks the plate file for
external changes and rejects conflicts with it before saving. Create the gate first when needed.
Delete an action explicitly; deleting its final action deletes the trigger and its metadata.
Changing an entry's identifying map or element IDs creates another entry; remove the old one
explicitly when moving it.
Discard restores the last loaded form; selecting another row or deleting is blocked while a
draft is pending.

The server rejects cross-map content that overlaps a plate gate's elements, lever, plates or obstacles.
Levers already used by another registered action, a readable, a message or a plate gate
are not registered as cross-map levers. Quests and other earlier handlers can still consume
a lever click. IDs must identify real client elements; Studio does not verify this.
Malformed or conflicting authored cross-map content is reported as an error rather than
silently discarded. No example map data is imported.
