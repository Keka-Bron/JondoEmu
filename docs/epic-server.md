# Epic server

`"EpicServer": true` in `config/server_settings.json`, or the *Epic server* card of the settings
window, turns the server into an Epic one, like the official Ombre. It applies at the next start.

```json
{ "EpicServer": true }
```

```json
{
  "EpicServer": {
    "PermanentDeath": true,
    "TacticalFightDeath": false,
    "CatchUpMultiplier": 2,
    "SecondaryCharacterBonus": false
  }
}
```

An object turns the mode on unless it says `"Enabled": false`; what it leaves out keeps the value
above. A misspelt or invalid rule stops the server at startup.

| Rule | |
|---|---|
| `PermanentDeath` | A fight lost against monsters is final |
| `TacticalFightDeath` | So is a lost tactical fight, even one that costs nothing to lose elsewhere |
| `CatchUpMultiplier` | Experience up to the highest level reached before a death: 2 turns x3 into x6, 1 is none |
| `SecondaryCharacterBonus` | The higher characters of the account raise the experience of the others, as on a classic server. It adds to the catching up |

`ExperienceBonusPercent`, `JobExperienceBonusPercent` and `DropBonusPercent` are 200 each when the
file does not name them. They are what comes on top, so 200 is x3. A value written in the file
stands, 0 included; the server says so at startup.

## Deaths

A defeat, a surrender or a fight given up against monsters kills: groups, dungeons, resource
protectors, aggressive monsters, treasure hunts, quests. The heroes a player brought die like him.
These do not kill: challenges, the Kolossium, aggressions and conquests, prisms and tax collectors,
training fights, dreams, the fights a quest means to be lost and those marked `defeatFree`. Leaving
a group during the placement does not either, unless nobody is left. The Kolossium pays no
experience. Simulated players and playerbots never die for good.

A **tactical fight** is one the character plays as somebody else: a row of
`content/fights/npc_fights.json` with `incarnates`. A puzzle played with one's own spells is an
ordinary fight, and final. A fight meant to be lost is a row with `loseMap` or `loseMarks`: it never
kills, whatever the settings.

Everybody in the world reads the death, with the level and the achievement points (info message 490).
The dead character gets the client's window and can only go back to the character screen.

## Starting again

Nothing is taken until the dead character is picked again. It then wakes up where a new one does, at
the start of the tutorial, and in the same transaction:

- **Lost**: level, spent points, everything carried and worn, kamas, alterations, quests and the
  alignment they gave, dungeon progress, achievements. Scrolled characteristics go back to `StartingScrollStats`.
- **Kept**: bank, haven bag, houses, jobs, zaaps, mounts in the stable, titles, emotes, ornaments
  and spells learnt from scrolls.

Achievements belong to each character, not to the account, and pay each of them.

With the mode turned off again a dead character plays on as it was, with all it had. Once played that way it is no
longer dead: turning the mode on again takes nothing from it.

## The client's Epic screens

The client decides by the server's number: only 50 (Ombre) has the Epic character cards, with the
deaths, x3 and x6, and the «start this character again?» question. So **without a `ServerId` in the
file, an Epic server is 50**, and every character of the world moves to it at the next start, as
described in [server-ids.md](server-ids.md). With another `ServerId` written, the rules apply all the
same, picking a dead character starts it again at once, and the server says so at startup.

The x3 and x6 of the cards are drawn by the client and do not follow other values of the settings.

Read in the code of client 3.6.10.11, with no capture of an Epic server:

| | Message |
|---|---|
| `kvy` { 1: character } | start a dead character again |
| `kvo` { 1: character, 2: remodel } | the same, with a purchased remodel |
| `kuc` {} | opens the «you are dead» window |

The 3.8 clients' letters for these three are not known: there the number stays 290, the dead character
reads a line in the chat, and picking it starts it again.
