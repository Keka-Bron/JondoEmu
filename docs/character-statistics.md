# Lifetime statistics of a character

`.statistics` (`.statistiques`, `.estadisticas`) shows a player his own figures; `.statistics records`
lists his ten biggest hits by spell and by weapon. It is open to everybody, unlike `.stats`, the
staff's command that sets a characteristic.

They are kept in world.db, one row per figure, and start at zero: what was played before the table
existed was never written down.

```
CharacterStatistics (CharacterId, Kind, Key, Value)
```

| Kind | Key | Value |
|---|---|---|
| `Wins` `Losses` `Abandons` | the kind of fight: 1 monsters, 2 PvP, 3 Koliseo, 4 challenge, 5 Infinite Dreams | how many |
| `Streak` `BestStreak` | 0 | wins in a row, now and at best; challenges do not count |
| `KnockOuts` `KnockedOutBy` | 0; the monster | times knocked out, even in a fight then won |
| `DamageDealt` `DamageTaken` `HealingDone` | 0 | totals, summons included in what is dealt |
| `SpellHit` `WeaponHit` | the spell; the weapon's template, 0 bare-handed | the biggest single hit |
| `SecondsPlayed` `SecondsInFight` `LongestFight` | 0 | seconds |
| `FightKamas` | 0 | kamas won in fights |
| `Sales` `SalesKamas` `Purchases` `PurchasesKamas` | 0 | marketplaces |
| `Harvested` `MapsEntered` `ZaapsTaken` | 0 | how many |
| `CreatedAt` | 0 | Unix seconds; characters older than the table have none |

Monsters beaten and items crafted come from `CharacterAchievementCounters`, so they include the past.

- A hit is one line of damage as the player sees it, no more than the life its target had left. During a
  cast it is put down to the spell cast, not to an inner one; glyphs and poisons to the spell that carries
  them. Pushes, shared blows and the summons' hits set no record.
- Training dummies count for nothing, nor does a fight left during its placement.
- Simulated players have no statistics.
- Time is written every minute and on leaving, so a crash loses a minute at most.
- Spell, item and monster names come from the `Translations` of world.db, which holds one language.

Code: `Managers/CharacterStatistics.cs` (storage), `Managers/PlayTime.cs` (time and maps),
`Handlers/FightLifetimeStatistics.cs` (fights), `Handlers/CommandHandler.Statistics.cs` (the command).
