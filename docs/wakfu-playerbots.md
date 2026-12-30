# Wakfu simulated players

Enable `SimulatedPlayers` and set `SimulatedPlayersMax` in the Wakfu rules. The client data directory must be available to the server. The existing ceiling covers both ambient players and party recruits. Disabling the setting disconnects both.

## What else they do

Each of these changes the world of the people who play, so each is off until its switch is turned on in the settings of Wakfu (or in `config/wakfu_settings.json`). A change counts at once.

| Setting | Effect |
| --- | --- |
| `SimulatedTrade` | Up to eight merchants sell common materials at the market boards. Each begins with 900 kamas and three piles of goods, once. An order for goods that nobody sells is paid by the merchant, at most one in ten minutes. They buy from a player only what has been for sale for over a day, five units at most. |
| `SimulatedPolitics` | From six on. Up to three delegates per nation stand, vote, make a speech, name a deputy and change laws and alliances. They only fill a post that nobody wants: a player who stands wins whatever the votes, a player who governs is not replaced by them, and their votes do not count in what the citizens think of a governor. Turned off, a simulated governor leaves at once. |
| `SimulatedPatrols` | From 36 on. Four workers plant and cut by the wishes of the territory, never what a player has planted, and four rangers arrest simulated outlaws. |
| `SimulatedBattles` | From ten on. Two volunteers at most on each side of a battle. They attack each other only and leave places free. A territory changes hands only when a player has attacked it. |

A fight with simulated players gives no merit and no spoils of pacts.

## Large populations

`SimulatedPlayersMax` goes up to 10,000. Above 200 the server simulates a crowd on walkable cells and runs 36 regular sessions plus 12 rotating sessions. A promoted walker uses the same saved character, equipment, appearance and position. While walking in lightweight mode it does not accept interactions, start fights or claim quest rewards. Its next full session can use the normal game handlers.

The public world sends at most 64 nearby walkers per viewer, with preference for those already in sight. No lightweight walkers appear inside party copies. New equipment favors matching set pieces and some characters leave the costume off to show their gear. The population grows in batches after startup. Check the PlayerBots lines in the service log for movement and session counts.

## Recruiting for a dungeon

Stand within six cells of a public dungeon entrance. Use vicinity chat as the party leader, or start solo.

| Command | Effect |
| --- | --- |
| `.bots` | Request enough simulated members to fill the party. |
| `.bots 2` | Request a total of two simulated members. The accepted range is 1–5. |
| `.bots cancel` | Cancel pending recruitment. Remove existing recruits through the party menu. |

Wait for the party list to fill before entering. Requests expire after 90 seconds or when the leader leaves the meeting point. One recruit can log in per population tick. Heroes and companions count towards party capacity. Volunteers reuse characters originally created at the upper end of the leader's five-level bracket. Ten volunteers are available per bracket across all parties.

Recruits accept an invitation only from their assigned leader. They follow on foot, use the normal entrance request and try to join the leader's PvE fights during placement. Let them arrive before readying up. They cannot open a locked entrance, supply missing keys, solve puzzles or lead a run. They leave on dismissal, loss of their leader, prolonged separation or after two hours outside combat. Ordinary simulated players still decline direct invitations.

## Exploring and questing

New characters get a costume from the installed item tables. Roamers walk towards landmarks and look for suitable monsters away from people. Slots ending in 0 or 5 start at level six on the starting island and retain their location across sessions. Slots ending in 4 or 9 look for local objectives while roaming.

The island route covers Otomai, the dojo, Kheperalia, the sanctuary and the onward trip to Astrub. Hooly's upper plateau is disconnected from the starting path in the 1.94.3 ground data. The route leaves optional objectives open. Elsewhere bots can pursue local talk, reach and kill goals where matching data and a path exist. They do not automatically finish every quest or bypass dialogue conditions.

## Verification

Set `JONDO_WAKFU_CLIENT` to a Wakfu 1.94.3 installation and run `dotnet test Jondo.Wakfu.Tests --filter FullyQualifiedName~SimulatedPlayerTests`. The client-dependent tests return early without that data.
