# Localized command replies

Administrator chat commands answer in the language selected by the launcher: Spanish, English or
French. Command words that have no translated alias stay the same (`.level`, `.item`,
`.teleport`, and so on); usage, validation, permission and result messages are localized.
The chat's unknown-command list and the staff console's `help` group commands by category and
show just one spelling in the client's language for commands with translated names. Every existing
spelling remains accepted. Package commands appear under Mods; package aliases of built-in commands
remain accepted but do not duplicate them in the list. The list continues to include commands
regardless of role; the server checks permissions when they are run.

## How the language reaches a game session

The launcher already sends its two-letter language code when it requests a client launch. Dofus
then presents that language during authentication. The connection server stores the normalized
code (`es`, `en`, `fr`, `pt` or `ru`) in the same single-use ticket that carries the account and server ids.

When the second socket redeems the ticket, `GameSession.BindAccount` copies the language to that
session's `SessionState`. It is deliberately per-session: two connected accounts can use different
languages without changing one another or reading desktop preferences on the server machine.

Unknown and empty language codes fall back to Spanish, which preserves the behavior of existing
clients. The former empty-language fallback to French in `ClientLaunchRegistry` is corrected to
Spanish as well.

## Catalogue scope

`Jondo.Unity.Server/Handlers/CommandTexts.cs` contains the catalogues, and `CommandTexts.Ru.cs` the Russian
one, where a key that is missing is said in English. It covers all
player-facing replies produced by `CommandHandler`:

- command usage, unknown-command, permission and failure messages;
- kamas, level, spell and size results;
- teleport, relative-map and shop results;
- item and item-set validation and creation;
- unknown-packet summaries and row labels;
- the staff's commands (`.who`, `.jail`, `.mute`, `.ban`, `.announce`, `.quest`, ... -- see
  `admin-menu.md`). What a command says to ANOTHER player (a mute or warning notice, an announcement)
  is written in that player's language (`CommandTexts.Get(language, ...)`), not the staff's.

Server-console diagnostics are not translated. They are operational logs rather than text shown to
a player, and keeping them stable makes searches and support instructions predictable.

## Adding or changing a command

Add every new player-facing format under the same key in the `Es`, `En` and `Fr` dictionaries, then
call `CommandTexts.Get` through the `Text` helper in `CommandHandler`. Keep dynamic values in numbered
placeholders so each language can reorder the sentence.

Assign each new command usage key to one category in `CommandHandler.CommandCategories`. Commands
sharing a usage key are shown once; when they have language-specific spellings, add the selection
in `CommandGroups`. The command's accepted names and permissions remain in the dispatch tables.

The catalogue checks that every language has the same nonempty keys and placeholder sets. Tests also
check that every registered built-in command has a usage text in each language. Package commands
provide their own replies and translations.
