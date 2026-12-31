# Server mod contract

For a complete example and the server-side dispatch path, see [Writing server mods](writing-server-mods.md).

Place each package in its own directory under `<emulator root>/mods/`. The following manifest belongs at `mods/example/manifest.json`.

```json
{
  "id": "example.greeting",
  "version": "1.0.0",
  "author": "Example Studio",
  "serverApiVersion": 2,
  "serverAssembly": "server/Example.Greeting.dll",
  "clientAsset": "client/Example.Greeting.Client.dll"
}
```

`id` identifies the mod across package renames and upgrades. It starts with an ASCII letter or digit and can also contain dots, underscores and hyphens. ID comparison ignores case. An enabled ID must identify exactly one package. `version` is a nonempty release string. `serverApiVersion` is an integer and must equal `ServerModApi.Version`.

Le champ facultatif `author` contient le nom affiché de la personne ou de l'équipe qui crée le mod. La colonne Auteur de l'onglet Mods affiche un tiret quand le champ est absent, y compris pour les DLL autonomes sans manifeste.

Le champ facultatif `description` décrit le mod avec un objet localisé, comme les libellés des paramètres : `{"es": "...", "en": "...", "fr": "...", "pt": "..."}`. Il est utilisable dans les manifests par dossier et embarqués dans une DLL. L'onglet **Mods** du launcher liste les mods déjà téléchargés (installation et cache client), avec leur titre et leur description dans sa langue, puis une langue disponible si la traduction manque. Une DLL sans métadonnées indique que sa description est indisponible.

Les mods exclusivement client et distribués en DLL autonome conservent leur fichier dans `mods/`. Leur manifest associé porte le même nom avec le suffixe `.manifest.json`, par exemple `mods/NpcPortraits.manifest.json` à côté de `mods/NpcPortraits.dll`. Son `id` est le nom de la DLL ; il contient `version`, `clientAsset`, `description` et éventuellement `settings.name` et `settings.title`, sans assembly serveur. Le launcher lit ce manifest et le serveur transmet ses métadonnées dans `/api/mods` lorsque la DLL est activée. Les projets JondoOpenWorld et NpcPortraits copient la DLL et le manifest dans `mods/` avec `-p:StageClientMod=true`.

Le statut `/api/estado` publie un objet `mods` dont les clés identifient les mods serveur réellement démarrés et les DLL client sélectionnées par le serveur. Le launcher affiche actif avec un point vert ou inactif avec un point rouge pour ses mods téléchargés ; il affiche inconnu sans point si le serveur est hors ligne ou ne publie pas cette information. Les entrées de `/api/mods` peuvent aussi fournir `id`, `title` et `description` pour conserver les métadonnées des DLL téléchargées dans le cache.

An optional `games` says which games the mod is for, so that the Mods page lists it under each: see [the games of a mod](writing-server-mods.md#say-which-games-it-is-for).

`serverAssembly` and `clientAsset` are package-relative file paths. Each declared file must exist. Use `/` for nested folders. The loader rejects absolute paths, `.` and `..` components, and links or junctions in package paths. Omit `clientAsset` or set it to `null` for a server-only mod.

A client DLL that uses the game's own assemblies serves one client only, since their scrambled names change with every version. Say which in the project: `<AssemblyMetadata Include="JondoClient" Value="3.8.2.5" />`. One that says none is taken for the stable client's (3.6.10.x); one that references only Unity and MelonLoader needs nothing. The server part of a package runs either way, but a server never gives its client a DLL of another one.

An optional `dependencies` array lists required package IDs or standalone server DLL filenames. For example, `"dependencies": ["example.audit", "Example.Shared.dll"]` requires both entries to be enabled. The loader resolves IDs case-insensitively and starts requirements before their dependents. A missing, inactive, failed, or cyclic requirement causes its dependents to be skipped.

After a package completes startup, its declared client asset contributes one entry to `GET /api/mods` if its filename meets the client DLL naming rules. Download URLs use the exact filename from that manifest. The server looks up the approved file by name. Server assemblies, private dependencies, manifests, and other package paths are private.

Configured standalone DLLs in `mods/` keep their load order. A package DLL with the same name, ignoring case, takes the standalone entry's slot. Other package DLLs follow server startup order. If multiple packages declare the same filename, the first package to start wins. If the winning file becomes unavailable, its entry is omitted until it returns.

A standalone client DLL can still load when listed in `ClientMods` and no active package supplies that filename. When switching to a package, remove the old filename from `ClientMods` if the replacement uses a different filename or if disabling the package should stop serving the old DLL. For manifest-based launches, the launcher sets aside managed copies from the game's `Mods/` folder so the game loads the versions selected by the manifest.

The launcher asks the player to approve any client DLL that does not match the copy bundled with the launcher, showing the manifest fingerprint. An approved DLL runs with the player's operating system account and can read the sessions the launcher has saved. While any such DLL is part of a launch, the launcher hands no session token to the client, so the client features that call the server for the player (the JondoFix monster group tooltip and colour palette, the Heroes and Headhunters client mods, the administrator control token) stay off for that launch. First-party mods bundled with the launcher, including those shipped as `mods/<id>/` packages, need no approval.

## Install and enable server mods

### Mod serveur en un seul fichier

Déposer la DLL dans `mods/`, puis l'activer dans l'onglet Mods. Le chargeur lit la ressource embarquée `Jondo.ServerMod.manifest.json` sans exécuter la DLL. L'identifiant déclaré sert pour l'activation, les réglages et le dossier de données, y compris si le fichier est renommé.

Le manifeste utilise les champs `id`, `version`, `serverApiVersion` et les métadonnées facultatives comme `author`. La DLL porte son propre point d'entrée `IServerMod`. Les valeurs par défaut peuvent être un objet `settings.defaults`. Le format à un fichier exclut les champs `serverAssembly`, `clientAsset` et `settings.defaultsFile`. Compiler les dépendances privées dans la DLL ou utiliser le format par dossier pour les mods qui nécessitent plusieurs fichiers.

### Mods par dossier et DLL historiques

When upgrading from an installation with a separate `server-mods/` folder, move its
packages and standalone DLLs into `mods/`. Keep the existing package IDs and DLL
filenames in `ServerMods`.

Drop a standalone server mod DLL directly into `<emulator root>/mods/`. Add its filename, including `.dll`, to `ServerMods` in `config/server_settings.json`. Use the manifest ID for a package directory. Both forms can appear in the same list.

Le chargeur réserve `mods/config/` et `mods/data/` et ignore ces dossiers lors de la découverte des mods. Un mod peut écrire ses fichiers persistants dans `host.DataDirectory`, sous `mods/data/<id>/`. Pour une DLL autonome, l'identifiant est le nom complet du fichier. Le mod crée le dossier avant d'y écrire. `host.PackageDirectory` donne accès aux fichiers installés. Un mod qui stockait ses données dans son dossier d'installation peut les déplacer à l'initialisation.

```json
{
  "ServerMods": ["Example.Audit.dll", "example.greeting"]
}
```

The server visits entries in the listed order and starts each entry once, starting any enabled requirements first. An omitted, null, or empty list enables zero mods. Restart the desktop or headless server to apply installs, updates, the mod list, or settings a running package does not take live (see [Live changes](#live-changes)). Installing a compatible mod requires no server rebuild. By default, the server logs mod failures and continues with the mods that can start. If the mods directory cannot be read, it starts without server mods. Set `"FailOnServerModError": true` in `config/server_settings.json` to abort on directory I/O errors or selected mod startup exceptions. Missing packages and unavailable dependencies are logged and skipped.

A standalone DLL must implement the same `IServerMod` entry point as a package. Use a package to declare an API version, include private dependencies or a client DLL, or expose settings in the desktop editor. A standalone mod can read settings from a JSON object keyed by its filename.

## Package settings

An optional manifest `settings` object describes the package's settings for the server desktop editor.

```json
{
  "name": "Example greeting",
  "title": { "en": "Greetings", "es": "Saludos", "fr": "Salutations" },
  "activationSetting": "Enabled",
  "fields": [
    {
      "key": "Enabled",
      "default": true,
      "label": { "en": "Enable greetings", "es": "Activar saludos", "fr": "Activer les salutations" }
    }
  ]
}
```

Add this object as the manifest's `settings` property. The Mods page shows the localized `title` in the desktop's language and falls back to `name`, then to the package ID. An optional `activationSetting` names a Boolean field. A false value skips the installed package even when its ID is listed. An entry in `ServerMods` is required for activation.

### Where the values live

Chaque mod installé conserve ses réglages dans `mods/config/<id>.json`. Au chargement, Jondo déplace les fichiers de l'ancien dossier `config/mods/` en conservant leur contenu. Un fichier déjà présent dans `mods/config/` est prioritaire et son doublon historique est conservé. Si le déplacement échoue et que le fichier est absent du nouveau dossier, Jondo tente de lire l'ancien fichier et journalise l'échec. Les sections encore inscrites sous l'identifiant du mod dans `config/server_settings.json` rejoignent un fichier dédié au prochain enregistrement. Les champs inconnus et les sections des mods absents restent dans `server_settings.json`. Le fichier du mod accepte les commentaires et les virgules finales. Jondo signale les fichiers illisibles, les préserve et applique les valeurs par défaut.

The host passes the effective values to `host.Settings`: the package's defaults with the owner's settings on top. Defaults come from an optional `defaultsFile` shipped in the package (a path inside it, such as `"config.json"`), then from each field's `default`. The owner's file keeps only what differs from the defaults, so a package update brings its new defaults without undoing the owner's choices. A value of the wrong shape falls back to the default.

### Fields

A field's `key` is a JSON path: `"buyback.minDelaySeconds"` reaches into nested objects. `type` is one of:

| Type | Value | Window |
|------|-------|--------|
| `bool` | true or false | switch |
| `integer`, `number` | number, within `minimum` and `maximum`, by `step` | numeric box, with its `unit` |
| `text` | string | text box |
| `choice` | one of `options` (`value` and localized `label`) | radio buttons up to three options, a list above |
| `multichoice` | array of option values | check boxes |
| `order` | array holding each option value once | the options in that order, with arrows that swap a line with its neighbour; `rankValues` (numbers) are shown beside the ranks |
| `list` | array of strings, or of integers with `"itemType": "integer"` | lines with add and remove |
| `table` | array of objects, or an object of objects | one row per entry; `columns` are fields of the row, a `label` column shows a value as text, and the column key `"$key"` shows the entry's name translated through its `options` |
| `note` | none | the label and hint as text |
| `status` | none | read-only lines the running package returns from `Status(key, language)` |
| `action` | none | a button that calls `RunAction(key, language)` and shows the returned message |

A field without `type` keeps the first manifests' rule: a Boolean `default`, or an integer `default` with `minimum`, `maximum` and `step`. Fields also take a localized `label` and `hint`, a `unit`, a `legacyKey` to read a former flat setting when the package has no section, a `group` (a localized title: consecutive fields with the same group share a card) and `visibleWhen` (`{ "key": "buyback.instant", "equals": true }`) to show a field only while another holds a value. An action field can take a localized `confirm` question, asked before it runs. A number can take a `scale` (`100` shows a stored fraction as a percentage). A `bool` field with a `member` value switches that value in or out of the array at its key, so several switches can share one list. A table can take `rows` (`{ "key": "stat", "in": [...] }` or `"notIn"`) to show only some of its rows; with the key `"$key"` the filter reads the names of an object's entries. In a table, a number column takes the width of its box and a long column title wraps; only the first label column stretches. An option can carry a localized `hint`, shown under its label in a table's label column. A label column with `labels` shows the text the running package returns from `Label(kind, value, language)` for the cell's value (a count, an item's name). `visibleWhen` also takes `{ "key": ..., "contains": value }` to show a field while an array holds that value. A `choice` may offer Boolean values. A table, list or check-box field without a `label` shows only its content.

### Tabs

Without `tabs` the window lists the fields in one column. With `tabs` (each an `id`, a localized `label`, an optional localized `hint` and optional sub-`tabs`; a top tab's hint shows under its title above the sub-tabs, a sub-tab's hint opens its content), it shows the tabs on the left and the sub-tabs above the content; a field's `tab` names its tab path, such as `"houses/equipment"`, and defaults to the first tab.

### Live changes

When the Mods page holds no other unsaved change, the settings window saves at once (its button reads Save); otherwise it stages the change for the page's Save (its button reads Apply). After a save, the host hands each running package whose effective settings changed to `IServerMod.ApplySettings(settings)`. A package that returns true has applied them all: the host adopts them, `host.Settings` returns them and no restart is asked for. False, the default, or an exception leaves the change for the next start and the package keeps the settings it runs with. Activating or deactivating a package always waits for a restart. Before saving, the window asks `ValidateSettings(settings, language)`: a returned message refuses the save and is shown to the owner. These calls run on the window's thread; return quickly and move long work to the package's own threads.

### Reloading a package

A manifest can declare `"reloadable": true`. When such a package cannot apply saved settings live, the host reloads it instead of asking for a restart: the running packages that depend on it stop first, then the package; each runs `Shutdown` and its registered cleanups (commands, hooks, routes), and its assemblies unload. They start again from the files on disk with the saved settings, `StartGameplay` included once the server runs. A package that fails to start again stays off with its startup issue, as at server start. Every package in the chain must declare `reloadable`, and a package with a `clientAsset` never reloads, since clients already hold its DLL.

Declare it only when `Shutdown` stops all the package's work (timers, tasks, processes) before returning and the package keeps its durable state in files: the new instance starts from them.

## Gameplay integration

Call `host.GetService<T>()` for authoritative game operations and `host.RegisterHook<T>(implementation)` to participate in a supported gameplay hook. The contract defines these interfaces by gameplay capability. Use the host to read and update world state, and keep package rules and state in the package assembly. Hook registrations are cleaned up with the package.

## Lifecycle

Target .NET 10 and reference `Jondo.Unity.Contract`. The server assembly must export exactly one concrete `Jondo.Unity.ServerMods.IServerMod` implementation with a public parameterless constructor. The server calls `Initialize(IServerModHost host)` once, after loading the database and world services and before opening network listeners or signaling readiness. `host.Log` labels messages with the package and mod ID.

The server calls the optional `StartGameplay()` in initialization order after opening listeners and starting gameplay services. Use it to begin timers and other background work that needs those services. If this call fails, the server shuts down the failed mod and any initialized dependents in reverse order before continuing. With `FailOnServerModError` enabled, it shuts down all initialized mods and aborts startup.

Use `host.RegisterCleanup(Action)` immediately after acquiring a resource so its cleanup runs even if a later step in initialization fails. On shutdown or startup rollback, the server calls `Shutdown()` on successfully initialized mods in reverse startup order, after the network listeners stop and while their host services are still available. Each mod's registered callbacks run in reverse registration order after its shutdown hook. If initialization throws, the server runs that mod's registered callbacks immediately. The server logs shutdown and callback errors and continues cleanup.

The server supplies its own `Jondo.Unity.Contract` assembly, including in single-file builds. Leave the contract DLL out of distributed packages. Each package has its own assembly load context. Put private managed DLLs beside the server assembly, or include the assembly's `.deps.json` and its referenced files within the package. Mods run with the server process's permissions.

The loader reads managed DLLs into memory so Windows can release the package files immediately. Loaded plugin assemblies have an empty `Assembly.Location`.

## Authenticated control routes

Call `host.RegisterAuthenticatedControlRoute(path, handler)` in `Initialize` to register an exact, case-sensitive path under `/api/`. Built-in routes take priority. Duplicate plugin registrations for the same path fail. The host removes a package's registrations on shutdown or failed initialization.

Before invoking the handler, the host resolves the JSON body's `token` using the same account registry as built-in control routes. Missing or invalid tokens return `401` with `{"error":"sesion"}`. The handler receives the resolved `AccountId`, HTTP method, and original body, and returns a status code and JSON body. The host applies no additional HTTP method restriction to registered paths.
