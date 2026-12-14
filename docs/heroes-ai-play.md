# Automatic companion play

In **Heroes Mode** (`Ctrl + Tab`), the **Enable AI play** control at the top
right enables automatic combat turns for connected companions. The checkbox,
colour and **ON / OFF** indicator reflect the server's confirmed setting.
Administrator privileges are not required.

## Behaviour

- The setting is **off by default** and saved **per account**. It survives
  reconnection, server restarts and changes of the character being played.
- The main character remains under the player's control. Only attached heroes
  belonging to the same account, and their controlled summons, are eligible.
  The main character and its own summons are excluded from this feature.
- A hero's **automatic turn pass (AutoPass)** takes precedence. Enabling AI
  does not replace that individual choice.
- The control works during combat. Enabling AI can take effect in an eligible
  companion's current turn. Disabling it stops automation at the next action
  boundary, after an action already in progress; it does not end the player's
  turn.
- Disconnecting a hero, changing the main character or finishing the fight
  removes the corresponding eligibility. A pending toggle reply made stale by
  a character switch is ignored, and the group is refreshed.

The control is temporarily disabled while the setting is being saved. A
persistence failure retains the previous state and displays a retry message.
A server without this capability displays **N/A** with an explanation on hover.

## Actions and limits

The server reuses the native `MonsterTactics.PlanTurn` tactical planner.
Movement, spells and turn completion go through ordinary combat actions
(`WalkAsync`, `CastAsync` and `PassTurnOfAsync`), including their normal
validation. The turn, controller, group membership and preference are checked
again before every action. Locks are released between actions.

Administration and debug powers are excluded from AI choices, including on an
administrator account. Common spells must have been learned by the hero;
normal abilities lent by equipment, summons, incarnations or combat remain
available. The manual spellbook is unchanged.

Tactical choices remain heuristic. The feature does not guarantee an optimal
rotation for every class, dungeon strategy, or complete use of positioning and
summon combinations. It does not automate movement outside combat, starting a
fight, or the main character's choices.

The current bounds are **12 attempts per actor per turn**, **250 ms per planning
calculation**, **1,500 ms of cumulative planning** and a **15-second worker loop
budget**. The 250 ms budget is checked cooperatively between planner nodes;
it is not a hard interruption of a calculation. Reaching 1,500 ms prevents
another planning calculation, while an existing valid plan may continue.
Toggling OFF and ON within the same turn does not reset attempts or cumulative
planning time. A refused spell is not retried during that turn.

The loop budget does not bound the duration of a native action already in
progress. At the end of processing, AI may reposition and pass the turn only
while it remains enabled and the same companion remains eligible. **OFF never
performs this final pass.** An exception leaves manual controls and the normal
combat clock available. Summons that already act autonomously retain their
native behaviour.

## Summon capacity

Summon capacity belongs to the actual summoner (`Invocador`). The server sums
`SummonCost` for that owner's living summons; sharing a Heroes controller does
not pool their capacity. Three Osamodas summons costing two points each use all
six capacity points, even though only three creatures are visible. A summon
releases its cost when it dies.

The localized warning may say "6 summons", but that number means capacity
points, not a headcount. AI play uses the existing native capacity check; this
feature does not change the summon limit.

## Compatibility and API

Update the **host server**, **Heroes server module** and **client Heroes.dll**
together. The new combat contract and control route do not exist in earlier
versions.

| Authenticated route | Contract |
| --- | --- |
| `POST /api/heroes/list` | Adds `aiPlayAvailable` and `aiPlayEnabled`. A missing field is treated as `false` by the client. |
| `POST /api/heroes/ai-play` | Body: boolean `enabled` and the current main character's `masterId`. Success: `{ "aiPlayEnabled": true }` or `{ "aiPlayEnabled": false }`. |

The server rejects an invalid body (`400`), a stale main character or an
account outside the game (`409`), and reports a persistence failure (`500`).
Normal authentication remains required. The client waits for confirmation
and then refreshes the list; only one toggle can be pending at a time.

## Persistence

The module stores accounts that enabled AI in `ai-play.json` under its
`DataDirectory`, normally `mods/data/heroes/ai-play.json`. Saving replaces the
file from a temporary file; a failure preserves the previous setting. If the
file is missing or unreadable at startup, AI initially remains disabled.

The module's data directory must stay writable by the server and be preserved
when replacing binaries.

Implementation: `ModSources/Heroes/HeroesMod.cs`,
`ModSources/Heroes.Server/HeroGroups.AiPlay.cs`,
`ModSources/Heroes.Server/HeroesMod.AiPlay.cs` and
`Jondo.Unity.Server/Handlers/FightCompanionAutomation.cs`.

## Isolated verification

The focused test script copies the committed `datos/world.zip` and the checkout's
authored `content` definitions into a separate QA data root, sets the profile and
data paths before test module initialization, and disables deployment into a
live installation:

```powershell
pwsh -File .github/scripts/Test-HeroesAiIsolated.ps1 -QaRoot C:\jondo-qa\heroes-ai
```

Choose a normalized absolute path outside the source checkout and its parents.
The script refuses to reuse an unmarked directory. The fixtures use disposable
account IDs and ephemeral loopback sockets without starting `ServerProgram`.
