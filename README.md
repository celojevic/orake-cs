# Orake (C#)

C# / .NET 8 port of the VB6 engine in `orake-classic`. The port goes one program at a time and stays
**wire- and file-compatible** with the VB6 programs, so ported and unported servers can run side by side.

## Status

| VB6 project | C# project | Status |
|---|---|---|
| Main Server | `src/Orake.MainServer` | Ported |
| Server 1 PVE (game server) | `src/Orake.GameServer` | Ported (all 4 phases) |
| Client (networking and game state) | `src/Orake.Client.Core` | Ported (see "Client core") |
| Client (rendering, input, windows) | `src/Orake.Client` (KNI) | Ported (see "Game client") |
| Desktop client | `src/Orake.Client.Desktop` | Ported |
| Browser client | `src/Orake.Client.Web` | Plays; sound untested (see "Browser client") |
| DevSuite (editors) | – | Later |
| Other tools | – | As needed |

### Game server phases

The VB6 game server is about 41k lines and 317 packet types, so it is ported in phases. Each phase builds
and passes its tests.

1. **Foundation (done):** every data file format (accounts, banks, items, NPCs, maps, spells, shops, resources,
   animations, quests, recipes, pets, events, guilds, market, classes/switches/variables .ini), storage
   interfaces with a legacy-file backend, the client listener (connect rules, packet size and flood limits),
   the main server link, and the packet id enums.
2. **Login and world (done):** account creation and login (through a pluggable authenticator), the character
   screen (create, select, delete), entering the world with all content and player data, map loading, warps and
   map edges, movement with tile rules, map/global/private chat, who's online, quitting and saving.
3. **Gameplay**, in slices:
   - **3a items (done):** inventory, equipping and unequipping (two-handed weapons, requirements, random-stat
     items), consumables (potions with cooldowns, buffs, experience, badges, world blessings, membership),
     spell books, containers, name-change items, map items (tile spawns, drops, pickups, ownership and despawn
     timers), experience and levelling, buff timers, redeemed codes.
   - **3b NPCs and melee combat (done):** NPC spawning (spawn tiles, day/night, two-stage bosses), the half-second
     NPC logic (aggro by range and moral, guards, BFS pathfinding, big NPCs, NPC-vs-NPC fights, respawns),
     melee and rage attacks on NPCs, NPC melee/ranged attacks on players, drops (lucky rings), boss kill
     counters, death and respawn with VB6's item-loss rules, resource gathering and respawn, targeting, the game
     clock, HP/MP regeneration.
   - **3b part 2 and 3c PvP, ranged combat and spells (done):** player-vs-player melee and shooting (safe zones,
     single-attacker maps, level range, arenas, PK status, counters), ammo, line of sight, rage projectiles,
     spell casting (cast times, cooldowns, self/targeted/area/linear spells, heals, mana drain, buffs and
     debuffs, transformations, counters, alchemy, warps), weapon area spells, damage and healing over time,
     stuns, spell ranks, hotbar, NPC spells and heals.
   - **3d shops, banks, trade and parties (done):** buying and selling, bank tabs (regular and member, noted and
     random-stat items), trading with anti-dupe checks, parties (invites, chat, vitals, loot rolls).
   - **3e the rest (done):** the event engine (all commands, menus, switches/variables, NPC conversations) and
     quests (all task types, rewards, repeatables); crafting; pets (summoning by item, AI, combat, pet spells);
     guilds (all guild commands, guild chat, leader panel), friends and blocks; the market; group dungeon warps;
     deathmatch and capture the flag; Poison Wars; instanced warps; highscores; custom event scripts; redeem
     codes; password/e-mail changes, bug reports and content requests; slide/threshold tiles; auto-save.
   - Each slice's fixed VB6 bugs and deliberately kept quirks are listed under "Behaviour changes from VB6".
4. **Admin tooling and editors.**

The `status` console command shows how many client packets have handlers so far.

## Layout

```
src/Orake.Common              shared code
  Networking/                 PacketReader/Writer (legacy byte layout), FrameDecoder, PacketConnection over a
                              TCP or WebSocket transport
  Protocol/                   packet ids (main server and game client) and the relayed account/bank/guild layouts
  Game/                       data models: Account, Character, Bank, Guild, content definitions, constants
  Persistence/                VB6 binary record format (Put/Get) and .ini files
  Storage/                    storage interfaces (+ in-memory implementations)
  Text/VbString               VB6 string semantics (String * N padding, Trim$, TrimToNull)
src/Orake.Storage.LegacyFiles storage backend: the VB6 data folder, byte-compatible
src/Orake.MainServer          main server
src/Orake.GameServer          game server
src/Orake.Client.Core         the game client without a renderer: connection, packet handlers, senders, state
src/Orake.Client              the game client's front end (KNI, an XNA implementation): screens, drawing, windows
src/Orake.Client.Desktop      the desktop client (Windows, Linux, macOS through SDL2)
src/Orake.Client.Web          the browser client (Blazor WebAssembly, WebGL)
src/Orake.Client.WebHost      serves the browser client and a local Data Files folder
tools/Orake.DevServer         a game server with a small sample world and a ready account, for running the client
tests/Orake.Tests             unit tests and end-to-end tests over real sockets
```

Each saved VB6 record implements `IVb6Record`. Its one `Visit` method lists the fields in file order and is
used for both reading and writing, so the two can't drift apart. The tests check every record's size against
the size worked out from the VB6 type.

## Running

```
dotnet run --project src/Orake.MainServer
dotnet run --project src/Orake.GameServer
```

Settings live in each program's `appsettings.json` (`MainServer` / `GameServer` sections), and any of them can
be overridden from the command line (`--GameServer:Port=8091`) or with environment variables
(`GameServer__Port=8091`). To use an existing VB6 data folder, point `DataDirectory` at it. The game server's
settings replace the VB6 `network.ini` and the static parts of `options.ini`.

The game server takes clients two ways:

- **TCP** on `GameServer:Port` (8090), for the VB6 client.
- **WebSocket** on `ws://host:8467/game` (`GameServer:WebSocket`), for browser clients, which can't open raw TCP
  sockets. It carries the same bytes as TCP: binary messages hold the length-prefixed packets, and a packet may
  be split across messages or share one with other packets. Text messages disconnect the client. These
  clients go through the same connect rules, packet limits and handlers as TCP clients.

The WebSocket endpoint is plain `ws://`. A page served over HTTPS must connect with `wss://`, so in production
put a reverse proxy (Caddy, nginx) in front of it for TLS. Behind a proxy, every client appears to come from the
proxy's address, so IP bans and the connection log see the proxy, not the player.

Type `help` in either console for admin commands.

Both servers listen on every network interface by default. Set `ListenAddress` (`GameServer:ListenAddress`,
`MainServer:ListenAddress`) to `127.0.0.1` to accept connections from this machine only; the tests and the dev server
do, so Windows doesn't ask for a firewall rule when they run.

The game server is headless; its console replaces the VB6 server form. Players are named by character name or by
connection slot (`#3`). Commands run on the game loop, so they are safe while players are online.

| Command | VB6 form equivalent |
|---|---|
| `status`, `players`, `network` | status labels, player list, network online list |
| `say <message>` | chat box (global message) |
| `kick <player> [reason]`, `disconnect <player>`, `captcha <player>` | player list menu: Kick, Disconnect, Send Captcha |
| `botcheck <player>` | the anti-bot challenge (VB6 `WarnPlayerBot`, which had no caller): the player's map chat is blocked until they type the code |
| `ban` / `permban <player> [reason]` | player list menu: Ban (temporary / permanent) |
| `access <player> <0-4>` | Make Moderator / Mapper / Developer / Admin, Remove Admin |
| `member <player> month\|year`, `mute <player> [reason]`, `unmute <player>` | membership and mute menu items |
| `bless1 <minutes>\|off`, `bless2 <minutes>\|off`, `bless` | World Bless 1 / 2 check boxes and sliders (1-1440 minutes) |
| `maintenance [on\|off]` | Maintenance Mode (runtime only; set `MaintenanceMode` in appsettings to keep it) |
| `shutdown [seconds]`, `shutdown cancel` | Shut Down / Cancel (30-second countdown by default) |
| `save`, `updateall` | save everyone online and the market; Update All Data (content revisions) |
| `blockip <ip>`, `unblockip <ip>`, `blockedips` | Block IP / Rmv B.IP (`blockip.txt`) |
| `netremove <login>` | Remove (a stuck entry on the network online list) |
| `account <login> [show\|inv <char>\|bank <tab>]` | account editor: view |
| `account <login> access\|member\|freeze\|password ...` | account editor: account details |
| `account <login> setinv <char> <slot> <item> <amount>`, `setbank <tab> <slot> <item> <amount>` | account editor: inventory and bank |
| `account <login> char <char> sprite\|pk\|pos ...` | (new) basic character fields, offline accounts only |
| `highscores <column> [count]`, `highscores update` | highscores window |
| `logs [events\|inventory\|respond] [on\|off]` | Event Logs / Player Inv Log / Respond Log check boxes |
| `time`, `cps` | Game Time and CPS labels |
| `deathmatch [force]` | (new) launch a deathmatch; VB6 had no way to start one |
| `quit` | close the window (stops at once; players are saved) |

## Client core

`src/Orake.Client.Core` is the VB6 game client without its renderer, input handling or windows: the connection
(`GameClient`), a handler for every packet the VB6 client handled (all 129 in `modHandleData`), the senders from
`modClientTCP` and the other modules that built packets, and the state the client kept in globals (`ClientState`).
It is the base for a new front end (KNI or another renderer), and for bots and load tests.

- Packets are queued as they arrive and handled only in `GameClient.ProcessIncoming()`, on the caller's thread, the
  way VB6 handled socket data on its UI thread. A front end calls it once per frame and then draws from `State`.
- Everything VB6 did to the UI (message boxes, opening windows, sounds, chat lines) is a C# event, either on
  `GameClient.Events` (login, map loading) or on the feature that owns it (`client.Chat`, `client.Trade`,
  `client.Quests`, ...).
- Features: `Login`, `World` (maps, players, movement), `Chat`, `Social` (friends, blocks, guilds), `Admin`,
  `Session` (ping, clock, sounds, effects, captcha, news), `Items`, `ShopBank`, `Trade`, `Market`, `Crafting`,
  `Npcs`, `Combat`, `Spells`, `Pets`, `Resources`, `Animations`, `EventSystem`, `Quests`, `Party`, `Minigames`.
- `IClientCache` is what VB6 kept on disk: maps (checked by revision), data revisions and, through the optional
  `IClientContentCache`, the content records. A cache without content support makes the client ask for all content
  again at login. The default `InMemoryClientCache` keeps everything for the life of the process.
- The DevSuite's editor packets (item, NPC, map, event editors ...) are not part of the game client and aren't
  handled yet.

The client's packet layouts were written from the VB6 *client* source, independently of the server port, and the
`Client*Tests` run it against the real game server, so they also check the server's layouts. That found these
mismatches:

- ClientTime: the VB6 server wrote hour, second, minute and the VB6 client read hour, minute, second, so a new
  player's clock had minutes and seconds swapped. The server now writes the order the client reads.
- Leaving a deathmatch team: the VB6 client sends the team without the game mode. VB6's server read the missing
  value as 0; the port dropped the packet as truncated, so leaving never worked. The game mode is now optional.
- FriendsList: the servers send only the friends that are set, while the VB6 client read 50 entries. The client
  stops at the end of the packet.
- MarketData: the VB6 client's `MAX_MARKET_DATA` was 7000 and the server's 1000, so the client read past the end
  of the packet. The client reads 1000.
- NPC definitions: the VB6 client's `NpcRec` lacked `Animated` and had 18 stat requirements instead of 15 (same total
  size), so it misread `Stage2Npc2` and the requirements. The client uses the server's layout.

## Game client

`src/Orake.Client` is the playable client: [KNI](https://github.com/kniEngine/kni) (an XNA implementation, like
MonoGame, that also runs in the browser) on top of `Orake.Client.Core`. `src/Orake.Client.Desktop` runs it on the
desktop. It reads the VB6 client's
`Data Files` folder unchanged: the numbered PNGs under `graphics` (including the byte-swapped "encrypted" ones), the
bitmap fonts in `graphics\fonts`, `sound` and `music`, and it keeps maps, content and data revisions in the same files
as VB6 (`maps\mapN.map`, `data_revision.ini`, `cache\`). Options (`config.ini`) and key bindings (`keybinds.ini`) are
read from and written next to the executable. All file access goes through `Platform/ClientPlatform`.

```
dotnet run --project src/Orake.Client.Desktop -- --data "<game folder>\Data Files" --host 127.0.0.1 --port 8090
```

The drawing code is ported routine for routine from `modDirectDraw7` (`Render_Graphics`, `DrawGUI` and the window
routines) onto a `SpriteBatch` with the same `RenderTexture`/`RenderText` primitives, into a fixed 800x600 (or the
resolution chosen in the options) image that is scaled to the window.

| Area | Where |
|---|---|
| Textures, fonts, colours, drawing primitives | `Graphics/` |
| Camera, map layers and autotiles, weather, fog, tint, night, minimap, map sounds | `Rendering/MapRenderer*`, `Autotiles`, `WeatherSystem`, `MapSounds` |
| Players, NPCs, pets, items, resources, projectiles, animations, names, bars, bubbles, movement | `Rendering/EntityRenderer*`, `EntityRules` |
| Fades, flashes, thunder, death screen | `Rendering/ScreenEffects` |
| Login, registration, character screens | `Screens/MenuScreen` |
| GUI layout and buttons (`InitialiseGUI`), chat and commands, key bindings, movement and attack input | `Ui/GuiLayout`, `Ui/Hud*`, `Ui/Chat*`, `Input/`, `Ui/WorldInput` |
| Every in-game window and the VB6 forms (admin panel, guild admin, DM, captcha, key bindings, bug report) | `Ui/Windows/` |

Without the game's art (it isn't in this repository) every texture is a generated placeholder grid, so the client runs
and can be tested anywhere. For testing:

- `dotnet run --project tools/Orake.DevServer` starts a game server on a temporary sample world and prints its port
  and WebSocket URL (for the browser client's `ws=`);
  the account `dev`/`dev` has a character ready.
- `--login dev --password dev --character 1` logs in and enters the world; `--screenshot out.png --screenshot-after 2`
  saves the screen and exits (without `--character`, it waits on the character screen instead);
  `--open-window inventory,character:2` opens windows on entering; `--hover 570,392` keeps the mouse at a window
  position, to capture tooltips and other hover-only drawing; `--ws ws://127.0.0.1:8467/game` connects to the game
  server's WebSocket endpoint instead of TCP, as the browser does; `--mute` silences sound and music.
- Performance: `--perf` logs frames per second, update and draw time and the draw call count every 2 seconds
  (`--no-vsync` to see the uncapped rate). `--profile-draws` logs where the draw calls come from every 5 seconds:
  calls and sprites per section of the frame (ground layers, entity rows, each HUD window...) and the textures behind
  them, plus one frame call by call, each with the texture switch that ended it. In game, `/drawcalls` shows the
  same on screen and `/drawcalls frame` logs one frame. In the browser these are `?perf`, `?profile-draws`
  (browser console) and the same chat commands.

### Browser client

`src/Orake.Client.Web` runs the same client in the browser (KNI's Blazor WebAssembly platform, drawing with WebGL).
Browsers can't open TCP sockets, so it connects to the game server's WebSocket endpoint (`WebSocket:Enabled` in the
game server's settings, port 8467 by default). The art isn't part of the app: `src/Orake.Client.WebHost` serves the
app together with a local `Data Files` folder.

To play, compile the client ahead of time to WebAssembly (needs `dotnet workload install wasm-tools` once; the
publish takes several minutes) and serve that:

```
dotnet publish src/Orake.Client.Web -c Release -o out/web
dotnet run -c Release --project src/Orake.Client.WebHost -- --app out/web/wwwroot --data "<game folder>\Data Files" --urls http://localhost:5747
```

Then open `http://localhost:5747/`. Without `--app` the host serves the client from its build output, which is quick
to rebuild while working on it but runs .NET interpreted: in Firefox a town map drew at 6 frames per second from a
Debug build, 40 from a Release build and 140+ compiled ahead of time. Query string options match the desktop command
line without the dashes, e.g.
`?login=dev&password=dev&character=1`; `ws=ws://host:8467/game` picks the server (by default port 8467 on the host
that served the page).

- The content cache (`cache\`, thousands of small records the client reads all at start-up) and the `.ini` files
  come in one zip, `data/preload.zip`, before the game starts.
- Other game files are fetched when first used, one synchronous request each (the game reads them in the middle of a
  frame), so a new area can stutter briefly the first time. `data/files.txt` lists what exists, so checking for a
  file costs nothing.
- Downloaded maps and content are kept in memory for the session; options and key bindings are kept in the
  browser's local storage.
- Textures taller than 4096 pixels (some tilesets) are cut into pages, since WebGL on many devices allows no more.
- Draw calls are what costs most in the browser (each goes through JavaScript), and the sprite batch needs a new
  one whenever the texture changes. So images up to 512 pixels (GUI, fonts, items, characters, resources...) are
  packed onto shared 2048 pixel atlas pages as they load (`Graphics/TextureAtlas`), and each map layer is drawn
  grouped by tileset: a town map takes about 23 draw calls a frame instead of 500.

The VB6 behaviour each part changes on purpose (fixed bugs, dead code left out) is noted in the code comments where
it happens.

## Storage backends

All persistence goes through interfaces in `Orake.Common/Storage`:

| Interface | Holds |
|---|---|
| `IAccountStore` | accounts and bank tabs |
| `ICharacterNameRegistry` | taken character names |
| `IGuildStore` | guilds |
| `ISecurityList` | IP/MAC/HDID bans, account locks, warnings |
| `IGameContentStores` | items, NPCs, maps, spells, ... |
| `IRedeemCodeStore` | redeem codes (main server) |

`Orake.Storage.LegacyFiles` implements all of them on the VB6 data folder. The provider setting
(`GameServer:StorageProvider`, `MainServer:Storage:Provider`) chooses the backend.

Account files come in two layouts, and the store tells them apart by size (a layout only fits a file when it
accounts for every byte):

- **2.1.0**: 400 quests, 15 equipment slots, 70 spells, 500 event switches and variables. This is what the port
  writes.
- **Before 2.1.0** (e.g. the January 2020 backup): 300 quests, 12 equipment slots, 35 spells, 1000 switches and
  variables. These are converted on load, as the VB6 Account Converter did, and saved in the 2.1.0 layout. A
  file that uses switches or variables above 500 is refused, not truncated.

An account file in neither layout is never loaded: the player gets "Your account could not be loaded" and the
error is logged, because loading zeros and saving would overwrite the real data. Items, NPCs and spells from
before 2.1.0 load as they are: 2.1.0 only added `Element` at the end of those records, which reads as 0.

To add a backend such as PlayFab:

1. Create a project (e.g. `src/Orake.Storage.PlayFab`) that references `Orake.Common` and the PlayFab SDK.
2. Implement the interfaces you want to move. You can mix backends, for example accounts in PlayFab and game
   content still on disk.
3. Register it in the provider switch (`GameServerSetup.AddStorage`, `Orake.MainServer/Program.cs`) and bind
   its settings (title id, secret key) from configuration. Don't commit the secret.

Stores must snapshot data synchronously in their `Save*` methods (before the first `await`), because the game
keeps changing the live objects. The game loop never waits for a save to finish: saves go through
`PendingSaves`, which runs the rest of each save on the thread pool, and shutdown waits for the saves still
writing (players, banks, guilds, the market, content edits, highscores, reports and event names).

## Login providers

Login is separate from storage. `GameServer:AuthProvider` picks an `IAuthenticator` (`Orake.Common/Auth`), which
only checks credentials and registers new logins. The account data still comes from `IAccountStore`, so you can,
for example, log in through PlayFab and keep characters on disk.

- `LegacyFiles`: the VB6 behaviour. The password is stored in plain text in the account file.

To add PlayFab:

1. Implement `IAuthenticator` in a PlayFab project. `AuthenticateAsync` can call PlayFab with the username and
   password the existing client already sends, so the VB6 client works unchanged. To use session tickets instead,
   the client has to be updated to send the ticket in the password field.
2. `RegisterAsync` creates the PlayFab user and leaves `Account.Password` blank.
3. Add a case in `GameServerSetup.AddAuthentication`.

Calls to the authenticator don't block the server. The game loop resumes the login when PlayFab answers.

Operations that must not run twice need care in a networked backend. `IRedeemCodeStore.TryClaimAsync` must be
atomic, which with PlayFab usually means a CloudScript/Azure Function that does the check-and-remove.

The legacy account format stores **passwords in plain text** (as VB6 did). A new backend should store hashes;
the store interface hides this from game code.

## Conventions for the port

- **Arrays sized by game constants are 1-based** (length N + 1, index 0 unused), as in the VB6 code. Porting
  `For i = 1 To MAX_X` loops then doesn't need any index shifting.
- VB6 `Integer` is `short` (Int16) and `Long` is `int` (Int32). Wire and file data is little-endian.
- VB6 `String * N` fields stay as `string` padded to N; use `VbString` helpers. Strings are encoded as
  Latin-1 so every byte survives a round trip.
- Each program keeps its state on one event loop, matching VB6's single-threaded model. Network and console
  threads only post events to it.
- Naming follows Microsoft conventions: PascalCase public members, `_camelCase` private fields.

## Behaviour changes from VB6

These are bug fixes. The wire format and the data files are unchanged.

### Game server

- **Relayed bank tabs no longer overwrite each other.** VB6 wrote every bank tab received from the main server
  at the start of the bank file, so a player's tab 3 replaced tab 1 (and tab 4 replaced tab 2) on every other
  game server. Each tab is now saved in its own place.
- **Banned IPs are disconnected.** VB6 sent the "you have been banned" message but never closed the connection.
- The main server link reconnects automatically. VB6 refused to start without the main server and never
  reconnected.
- Saves are atomic (temp file + replace), so a crash can't leave a half-written account.
- Logins used as file names are validated, so a crafted name can't reach files outside the data folder.
- Oversized or flooding clients are disconnected but not auto-banned by IP (VB6 also banned them). This can be
  added back if wanted.
- Missing data files load as cleared defaults instead of being created at startup.
- Content updates are sent when the client's **item** revision is stale. VB6 checked the NPC revision before
  sending items, so changed items only reached clients when NPCs changed too.
- Map chat strips disallowed characters. VB6's filter (`Mid$(Msg, i, 1) = ""`) never removed anything.
- Player data for a guild member whose guild isn't loaded no longer skips a byte, which used to corrupt the
  rest of the packet for the client.
- A resource tile without a resource no longer stops the map's whole resource list from being built.
- The map's resource list is sent once on entering a map, not once per resource node.
- Picking a character sprite outside the class's list is ignored instead of crashing.
- An invisible player's data no longer hits VB6's Byte overflow.
- Item tiles spawn once at startup. VB6 spawned them twice, because the 5-minute respawn also ran on the first
  loop.
- Currency on item tiles spawns with the amount set by the mapper. VB6's operator precedence made it always 1.
- HP and MP potions no longer heal past the maximum.
- Learning a spell your class can't use shows a message instead of hitting VB6's runtime error, and the spell
  animation check looks at the right item.
- When membership expires, only members-only items are unequipped. VB6 also stripped staff of everything, and
  its bank fallback used the wrong bank slot and tab.
- The legacy container picker no longer double-counts rare entries, which could hand out an empty item.
- **NPCs regenerate HP on every map.** VB6 kept one regen timer for all maps and reset it after map 1, so only
  map 1's NPCs ever healed; it also never cleared an NPC's "recently hit" flag, so a hit NPC never healed again.
  NPCs now heal every 10 seconds, starting 5 seconds after their last hit (like players).
- NPCs that can't find a path wander instead of walking up. VB6's pathfinder returned "up" when the target was
  more than 40 steps away or at the map edge; it is now a breadth-first search.
- An NPC hitting another NPC subtracts the victim NPC's defence. VB6 used the defence of the *player* whose
  slot number matched the NPC.
- NPC critical hits roll with the NPC's own stats. VB6 rolled them with the target player's slot number as the
  NPC number.
- NPCs that only appear by day or night are despawned once. VB6 re-sent "NPC died" for the empty slot every
  half second while the time of day stayed wrong.
- A respawned NPC starts without the previous NPC's stun, single-attacker lock or "recently hit" state.

- **PvP rules are applied the same way everywhere.** VB6 repeated the safe-zone / single-attacker / level-range
  checks in six places with small differences. Notably, its check for "the weapon casts a helpful spell" could
  never be true, so a weapon with *any* cast spell could shoot players in safe zones; only helpful spells skip
  the rules now.
- Killing a player clears other players' targets on them (VB6 compared the target number with the target type).
- The party drop bonus from lucky rings counts party members on the map (VB6 counted player slots 1-4).
- A damage-over-time spell cast by an NPC keeps track of that; VB6 treated a player caster whose PvP check
  failed as an NPC slot.
- NPC healing (spells and heal-over-time) is capped at the NPC's maximum HP.
- Spell sounds for NPC targets are sent to the map (VB6 used the NPC's slot number as a player number).
- An NPC "line" heal heals the caster (VB6 changed the NPC whose slot matched a player's).
- Linear spells send each tile's animation once (VB6 re-sent the whole line range² times).
- A targeted area spell out of range is not cast (VB6 showed "Target not in range" and cast it anyway).
- Projectiles and rage hits ignore empty NPC slots and players on other maps.

#### Shops and banks
- The shop "reset action" packet goes to the trading player only. VB6 sent it to everyone online, which reset
  every other player's buy/sell mode.
- Buying a random-stat item rolls its stats like a map drop. VB6 gave it whatever random stats were left in the
  inventory slot from an earlier item (for example a sold epic item).
- Selling part of a stack with a full inventory and no coin stack is refused ("Your inventory is full."). VB6 took
  the items and then had nowhere to put the coins, so they were lost. Large sales no longer overflow VB6's Long
  price arithmetic.
- Depositing several random-stat items at once puts each into its own bank slot with its stats. VB6 put them all
  in one slot, stacked, and dropped their stats. Withdrawing a random item with an amount above 1 keeps its stats
  (VB6 only copied them for an amount of exactly 1), and every withdrawn item gets the bank slot's stats instead
  of stale ones from the inventory slot.
- Depositing 0 of a stackable item does nothing. VB6 deposited 0 and still took one item from the inventory.
- Deposits and withdrawals can't overflow a stack past the Long limit. VB6 checked only plain deposits into an
  existing bank stack; noted deposits and withdrawals overflowed (a runtime error, or negative amounts here).
- A noted withdrawal checks for room for the noted item that is handed out. VB6 checked for the bank item, so the
  noted item could fail to fit and be lost.
- Switching bank tabs needs an open bank and stays within it (tabs 1/3 at a bank, 2/4 at a member bank, tab 4
  for members only). VB6 answered any tab request, even away from a bank, so a regular bank could open the member
  tabs and non-members could open tab 4.
- Every bank change saves and relays all four tabs. VB6's saves after deposits, withdrawals, closing the bank and
  switching tabs only wrote tabs 1 and 3, so member-tab changes waited for the periodic or logout save.
- Kept: asking to deposit more of a stackable item than the stack holds deposits nothing; asking for more of a
  non-stackable item deposits that many copies from the whole inventory.
- Kept: an item whose sell price rounds below 1 coin sells for 1 coin, for the whole stack at once (stackables) or
  per item (others); a non-member at a member bank tile uses member tab 2 (the tile itself has no membership check).
- Kept: a full inventory makes a withdrawal do nothing, without a message. Shopkeeper NPCs open shops only through
  events.
#### Trade and parties
- **Trade offers are checked again when both players accept.** VB6 trusted the offer, so a stack that shrank after
  it was offered (e.g. by depositing it in the bank during the trade) was paid out in full while only the rest was
  taken: a currency dupe. An offer whose slot no longer holds the offered item or amount is now removed, both
  players are told the offer changed, and both have to accept again.
- Offering 0 of a currency/stackable item is ignored. VB6 accepted it and then took the whole stack in the trade.
- Accepting a trade request from a player who meanwhile started another trade (or opened a bank/shop) is refused
  with "That player is busy."; VB6 put that player in two trades at once.
- The "accepted" flag is cleared when a trade starts and ends. VB6 never cleared it, so an old acceptance could
  complete a later trade without the player pressing accept.
- Trade requests and party invitations from a player who logged out are dropped. VB6 kept the slot number, so the
  next player in that slot could be traded with or invited by accident, and stale requests kept players "busy".
- The trade window's total worth uses the offered item's own type (VB6 used the inventory slot number as the item
  number for the currency check), the last inventory slot shows its random stats, and an overflowing total is
  capped instead of the whole update being dropped.
- Joining an existing party, or finding it full, clears the invitation. VB6 left it set, which blocked the player
  from sending party invitations even after becoming leader.
- Party chat checks each member's whole block list (VB6 checked one entry, at the member's party position).
- There is room for a party per two players. VB6 had 35 parties for 95 players; the 36th wrote into party 0.
- When the leader leaves, the "... You have left the party." message names the new leader (VB6 named whoever was
  in the player slot equal to the loop counter).
- Kept: dying takes the player out of their party (a two-player party is disbanded), as VB6 `KillPlayer` did.
- Kept: party members share no experience (VB6's `Party_ShareExp` is never called). Party loot is rolled for any
  member, wherever they are.
- Kept: a new member's vitals go to the party, but the new member only sees the others' vitals when they change.
#### Events and quests
- **An event that loops on itself no longer freezes the server.** VB6 ran events with `GoTo`, so a conditional
  branch or "go to" that led back to itself spun forever on the game loop (a fix for this was committed and then
  reverted). A run now stops after 1,000 commands without waiting for the player; the event ends and a warning is
  logged.
- The client can only pick the next step after a message or one of the shown menu's choices. VB6 ran any step
  the client named, so a modified client could skip conditions and jump straight to a reward.
- An NPC whose event doesn't start (conditions not met, or the player is already in an event) no longer stays
  frozen facing the player, and NPCs turn back to their old direction when a conversation ends (VB6 never did).
- Quest-giving NPCs check the status of their own quest. VB6 looked at quest number 1, so once quest 1 was
  completed every quest giver went silent (or, if quest 1 was repeatable, talking to any of them reopened it).
- Accepting a quest checks its requirements (level, items, previous quest). VB6 skipped them, so a modified
  client could accept any quest. If the start items don't fit, the ones already handed out are taken back (VB6
  kept them, so "accepting" again gave more).
- Only quests in progress can be cancelled. VB6 also "cancelled" quests that were never started and took their
  start items from players who happened to own them.
- Party slay and kill tasks only count for members who have the quest in progress. VB6 counted any member on the
  same task number, including members who had cancelled it, who could then complete it and get the rewards.
- A quest whose 10th task isn't marked as its end no longer crashes task checks with a subscript error.
- Killing a two-stage boss counts once for slay tasks (VB6 counted the first stage twice), "reach" tasks are
  checked once per warp (VB6 checked twice), and dropping an item checks "gather" tasks for that item (VB6
  passed the inventory slot number).
- The "change graphic" command for the map or everyone sets each player's own character data for the event on
  the triggering player's map. VB6 wrote into the character slot the triggering player was using and looked the
  event up on each player's own map. With a tile in row or column 0 it now does nothing instead of leaving the
  player stuck in the event.
- Out-of-range event data (missing values, event, switch, variable, stat or vital numbers, tiles off the map) is
  ignored where VB6 hit runtime errors.
- Saving the switch and variable names needs developer access (VB6 accepted it from any client).
- Kept: "open event" for the map or everyone only opens the door for the triggering player, although the others
  are told it opened.
- Kept: a non-stackable quest reward is given once whatever its amount, while the space check counts one slot
  per amount; a stack sets a "gather" count to its own amount; required classes are never checked; 16 quests
  can be in progress (VB6 refused only above 15).
- Kept: an event's sprite change is undone when the player logs out (the saved sprite is restored).
#### Crafting and pets
- `CAcceptAlchy` is ignored. It answered `SAlchyQuestion`, which the server no longer sends; it trusted the
  inventory slot from the last Cast packet, so a forged packet sold any stack anywhere for a quarter of its price
  without the alchemy spell, mana or cooldown.
- The crafting space check no longer compares inventory slot numbers with item numbers (VB6 counted unrelated slots
  as free, so the ingredients could be taken and the product lost for lack of space).
- Pet spells use the pet's spell for the cast time (VB6 read the owner's spell in the same slot; with no spell
  there the cast never went off and the pet, which can't move or attack while casting, was stuck for good).
- "Do nothing" makes the pet follow its owner (VB6 set its target to player slot 1, so it attacked that player).
- Pets check the tile above them for players when moving up (VB6 checked the tile up and to the right).
- Attack-on-sight pets only consider live pets (VB6 also "saw" the empty pet of petless players at 0,0, which
  kept them from looking for NPCs).
- A pet whose target pet's owner logged out drops the target (VB6 kept it and the pet stood still forever).
- Pet mana heals restore mana (VB6 added them to health); targeted pet heals and mana drains cost mana and start the
  cooldown (VB6 never counted them as cast, so they were free and unlimited); a heal on another pet sends that pet's
  HP/MP (VB6 sent a malformed vital packet).
- A targeted-area pet spell out of range is not cast (as for players).
- A pet killing another pet clears the targets of pets aimed at it (VB6 instead cleared everyone's target on the
  victim's owner, who was still alive).
- A pet killing an NPC that turns into its stage 2 runs the quest "slay" check once (VB6 ran it twice).
- NPC critical hits on pets use the NPC's stats (VB6 used the owner's slot number as the NPC number).
- A pet item with a 0 max HP/MP does nothing (VB6 divided by zero).
- Kept: there is no pet spell type in CastSpell: pets come only from pet items (Data1 = pet number). Players can't
  target or hurt pets (no packet targets one, and pet damage/heal over time is stored but never ticked), so those
  parts of VB6 are not ported.
- Kept: summoned pets have all stats 0 (VB6 copies the stats and then zeroes them), so they hit for level / 5; a
  map change releases and re-summons the pet at full health; pets don't regenerate.
- Kept: attack-on-sight pets look for other players' pets only, never players (VB6 tested the wrong pet's Alive flag);
  a pet following its owner doesn't look for NPCs; a targeted pet spell without a target aims at the pet itself.
- Kept: pet area heals and mana drains reach every player and pet in range; a heal aimed at an NPC heals the
  caster's pet; pets only damage players on a PvP server; killing a non-PK's pet makes the owner a player killer.
- Kept: tile recipes also need and use their second item (VB6 `Not TileRecipe` on a Byte is only false for 255);
  a non-stackable product gives one item whatever the recipe's count; Slayer recipes give no experience; recipes
  needing the dragged item as a tool are offered at any station.
#### Guilds, friends and the market
- Guild kicks need the rank's "Can Kick" permission (VB6 never checked it, so any member could kick anyone but
  the founder), and the founder can't be kicked while offline either.
- Founder status can only be handed to a member of the same guild. VB6 accepted any guild member online, leaving
  one guild without a founder and the other with two.
- Accepting a guild invitation while already in a guild is refused. VB6 joined the new guild and left a ghost
  member (possibly the founder) in the old one.
- The guild admin panel ignores member and rank numbers outside the tables, ranks above 6 and recruit ranks below
  1 (VB6 hit runtime errors, or gave new members a rank with no permissions entry). Admin changes and founder
  transfers are saved right away; VB6 only wrote them when the guild was unloaded.
- The guild panel sends members' online flag as 1 (VB6 passed the Boolean to `WriteByte`, which overflows).
- A guild member's tag shows after login: the player data is re-sent once the guild is loaded (VB6 had sent it
  before, without the guild part).
- Commands and guild chat from a member whose guild couldn't be loaded (no free guild slot) are ignored instead of
  reading guild slot 0. VB6's logout also returned early for such a player, skipping the save.
- When the last online member leaves the guild, it is unloaded (VB6 kept it loaded until restart).
- Guild and market files are written one save at a time, in order. Two members logging in at once share one
  loaded copy of their guild, and a disbanded guild can't come back through a load that was still running; its
  file id is not reused until restart. Two players founding guilds at the same time can't get the same file id.
- Adding a friend checks the whole list for duplicates (VB6 stopped at the first empty entry).
- **Market duplication:** a non-stackable item is always listed as 1. VB6 listed the inventory slot's value as the
  amount, took one item and gave the buyer that many copies.
- The market saves itself and the player's account on every listing, purchase, take-back and payment. VB6 saved
  the market only on auto-save and shutdown, so a crash could leave an item both on the market and in the seller's
  inventory, or a bought item without the gold being gone.
- A seller has at most one listing per market slot (slot 2 for members). VB6's limit check counted nothing (the
  count was commented out), so a modified client could list any number of items; the real client already
  allowed only one per slot.
- Buying, taking back and collecting payment need room for the items (one free slot per non-stackable item) and
  refuse a stack that would pass 2,147,483,647. VB6 checked for one free slot, lost the extra copies and wrapped
  gold to a negative amount.
- Market dates are written as `M/d/yyyy` whatever the server's locale; an unreadable date counts as today (VB6
  hit a runtime error in `DateDiff`).
- Kept: the `GuildWarp`/`GuildCreateWarp` tiles (VB6 `TILE_TYPE_GWARP`/`GCWARP`) are dungeon warps, not guild
  features: they copy the target map onto the first empty map 301-400 (401-500 from inside that range) and warp
  the player or the whole party (everyone must stand on the tile); the second kind first needs the map cleared of
  NPCs. The copy keeps the source map's revision, so a client with an older cache of that map number may show it.
- Kept: founding a guild costs 100,000 gold and needs level 10; invitations never expire (a pending one blocks new
  ones until accepted or declined); a member with "Can Edit Users" can set any member's rank, including their own.
- Kept: disbanding doesn't tell the other game servers, which keep their copy of the guild file (VB6 even sent
  them a fresh copy right before deleting its own).
- Kept: market packets work anywhere (the market tile only opens the window and never sets `InMarket`); listings
  belong to a character name; a sold item's payment is lost if not collected within 30 days; buying a free listing
  needs some gold and takes 1; the auction packets (`AddAuct`, `Bid`, `RemoveBid`) do nothing.
#### Deathmatch, CTF, Poison Wars, instances and misc

- VB6 never started a deathmatch: `LaunchMatch` had no callers (the LaunchCtf handler is commented out) and nothing counted the match time down. The match flow is ported for a later admin command: a running match counts down once per second and ends after 3 minutes, and kills between opposing teams in a running deathmatch score through VB6's otherwise unused `AwardPointToTeam`. LaunchCtf stays a no-op.
- Ending a match no longer stops at the first team slot whose player has no character (VB6 then never reset the teams, so they stayed full).
- The deathmatch checks on warping (warp spells blocked in a running match; losing the team place when changing maps) look at the player's map. VB6 compared the map of the NPC the player last talked to.
- Poison Wars arrows of a player who logged out are dropped; VB6 credited their kills to whoever took the player slot. The respawn of the Poison Wars map sends the cleared item list once instead of 500 packets. A Poison Wars cooldown saved on the account restarts at login (VB6 compared tick counts from another server run).
- Kept: Poison Wars arrows clamp a pixel position to the tile count at the right/bottom edge, the first arrow removed ends that tick's pass, and the "inventory full" message says +4 Grak Tokens although a kill gives 6.
- Warp tiles with VB6's instanced-map bit (1 << 24) warp to the original map (the whole party for party members). VB6 copied the map above MAX_MAPS, where `PlayerMove` refused to move anyone; supporting real copies would need every per-map array to grow.
- Highscores are kept in `highscores.txt` (tab-separated, same columns as VB6's `tblHighscores`). VB6 used an Access database at a hard-coded path, which .NET can't open portably; export the table as tab-separated text with headers to keep old scores. A highscore request for an unknown column, or with an empty table, sends nothing, as in VB6 (where the query failed).
- Changing the password goes through the authenticator, which compares the old password like a login does. VB6 ignored case.
- Bug reports and suggestions are written to `Bugs\{name}.ini` / `Suggestions\{name}.ini` next to the data folder, as in VB6.
- Kept: the auto-disconnect of idle players is not ported; VB6's "Auto DC" box was off by default.

#### Admin commands

- Admin commands need the sender in game. VB6 also accepted them from the character screen, where the sender has no name or position.
- A mapper can no longer ban permanently. VB6 refused only the value 1 for "permanent" but banned permanently for any non-zero value.
- Muting stores the character's full name. VB6 stored the name as typed, and a shortened name (which finds the player) never matched in the mute check, so the player could keep talking.
- Mute, Mark and RMark apply the same "same or higher access" rule as the other commands (VB6 let any staff member mute or mark higher staff, and remove their own marks). The RMark admin log names the unmarked player (VB6 logged the admin's name twice).
- Bans and account locks skip empty keys: VB6 wrote a security entry with an empty MAC or hard disk id, which banned every client that sends an empty value.
- The ban list command shows nothing when `banlist.txt` is missing (VB6 hit a file error).
- The anti-bot challenge code has 9 characters. VB6 replaced the code on each of its 9 rounds, so it was a single character.
- SetAccess works again. Its body was commented out in VB6; it is restored with the checks VB6 meant to have
  (its range check let any number through and its same-level check was commented out): creators can grant
  access 0-3 to players below their own level, and the change is saved. Kept: SetMotd is empty in VB6 too.
- Kept: jailing only sends the messages; the player is not moved.
- Kept: the Developer Suite packet only acts for non-staff, who get an alert and are disconnected.
- Kept: captchas have no reason (VB6 never reads it) and no server-side answer check; the client handles the captcha. The automatic captcha at 3 marks stays commented out.
- Kept: nothing in VB6 sends the anti-bot challenge and nothing happens when its 60 seconds run out. `WarnBotService.WarnBot` sends it, for later admin tools.
- Kept: player names in commands match by prefix (VB6 `FindPlayer`), a temporary ban without a reason says "banned from Orake" (with one, "Orake Classic") and its admin log names the admin's login, the messages say "have been muted/marked", WarpTo answers "You have been warped to map #n." even for a map that doesn't exist, and staff chat reaches staff on the character screen too.

#### Content editors
- The editor saves (items, NPCs, shops, spells, resources, animations, quests, pets) read the record from the
  VB6 in-memory layout with `Vb6MemoryReader`, the reverse of `Vb6MemoryWriter`. Fixed strings now go through
  code page 1252 both ways (bytes 0x80-0x9F were sent as raw control characters before), so text such as `€`
  survives the editor round trip.
- VB6 accepted index 0 (the unused entry, saved as e.g. `item0.dat`) and short packets; both are ignored now.
- VB6 took the content revision the editor sends but never wrote it to `data_revision.ini` (its
  `SaveDataRevision` read the file instead of writing it), so after a restart clients kept their cached copy of the
  old content. The revision is now saved with every edit.
- A recipe with a type above 255 raised an overflow in VB6 after the name had already been changed; the save is
  now ignored as a whole.
- `EditNews` had no access check, so any player could overwrite `news.txt`; it now needs developer access.
  `news.txt` is created if missing (VB6's `Kill` failed when the file did not exist).
- `NewClass` was accepted at any time from any player, so a player could pick classes over and over and stack the
  class stats each time (VB6 never sends `SNewClass`, so no real client asks legitimately). It now only works once
  after the server offers a choice (`ContentEditorFeature.OfferNewClass`, VB6 `SendNewClass`). VB6 also gave the
  start spells to the player whose slot number equalled the spell's position in the class list instead of the
  sender; they now go to the sender.
- Kept: the editors need developer access (`ADMIN_DEVELOPER`); the edit requests are logged to `Orake.AdminLog`
  with VB6's texts, except the recipe and pet editor requests, which VB6 did not log. Saves are logged too.
- Kept: the revision comes from the editor (it is not incremented by the server), and 0 or less becomes 1.
- Kept: after a save nothing else is refreshed (map NPCs and resource nodes read the definitions live, as in VB6).
#### Map and event editors
- Mappers (and above) who are in game may again send packets of 1000 bytes or more, as in VB6: the port dropped every client packet over 999 bytes, so a whole map could never be saved. Other clients are still disconnected for such packets.
- A map save is read into a new map and only replaces the old one when the packet is complete. VB6 cleared the map first and kept whatever a truncated packet left behind; it also ReDim'd tile and sub-event arrays to whatever size the client claimed, so impossible counts are now refused before allocating.
- Autotile values arrive as Longs and are stored as Bytes; values above 255 are truncated instead of raising VB6's overflow error.
- Saving an event sends the new definition to every player in game. VB6 only stored it, so players kept the old event until they logged in again.
- Kept: a map save "warps" everyone on the map (the mapper included) to where they stand, so their clients see the new revision and reload the map; NPCs and map items respawn from the new map.
#### Server console
- The VB6 server form, account editor and highscores window are console commands (see "Running"). Players are
  picked by exact character name or slot instead of from a list.
- A cancelled shutdown starts over at the full countdown next time. VB6 kept its seconds counter, so a second
  shutdown resumed where the first stopped and skipped the first warning. The countdown length can be given
  (`shutdown 60`); players are kicked 5 seconds before the end, or at once for a shorter countdown.
- Kept: the "Server Shutdown." message is sent after everyone has been kicked, so nobody sees it.
- Switching a world blessing off sends the blessing timers to the clients. VB6 sent nothing, so clients kept
  showing the old timer (check with a real client that a 0-second timer hides it).
- Account editor: edits of an account online on this server change the live account and save it, like VB6
  `SaveEditPlayer` (with the "edited by an administrator" message). VB6's other save path looked the account up by
  *character* name, so an online player whose character name differed from the login had the file written under
  them and the edit was lost at logout. Offline accounts are loaded, changed and saved through the account store
  and relayed to the main server like any save; accounts in game on another server are refused.
- The account editor can no longer rename the login (VB6 let the login text box be edited, which split the
  account from its file). Passwords are changed through the login provider. Membership needs an explicit end date
  (`member on 12/31/2030`), `month` or `year`; VB6 pre-filled today's date, which expired at once.
- Changing an inventory or bank slot to a different item clears the old item's random stats (VB6 kept them).
- Access changes from the console are saved right away (VB6 changed them in memory until the next save).
- Blocked IPs use VB6's `blockip.txt` and are dropped without a message on every connection, as in VB6. The
  automatic block after 8 connections from one IP is still not ported.
- The code editor (`frmCode`) is not ported: the game server's `Data\Codes` list was never used for redeeming
  (codes are redeemed on the main server, whose console has the `code` commands).
- `highscores update` saves the rows of everyone in game. VB6 rebuilt its Access table from every account file;
  highscores are kept current on level-ups and logouts, and the account store does not list accounts.
- The log check boxes switch logger categories at runtime: event logs = `Orake.EventLog`, player inventory log =
  `Orake.PlayerLog` and `Orake.Market`, respond log = Debug level for `Orake.GameServer.*`. Event and inventory
  logs start on (VB6's boxes started unchecked).
- CPS shows game loop ticks per second (40 when healthy) and the slowest gap between ticks. VB6's CPS lock, timer
  log (commented out in VB6), ping "Check" button (the ping is in `status`), Auto DC and Discord announcements are
  not ported. VB6 could not set the game clock either; `time` only shows it.

Kept on purpose, because they decide game balance (flag them if they should change):

- Blocking adds 1 damage (VB6 subtracted the Boolean `True`, which is -1).
- Players get no endurance experience for taking hits from NPCs below their total level.
- On death, the equipment step looks up the item whose *number* equals the equipment slot instead of the
  equipped item, so it rarely unequips anything; the whole inventory is still dropped.
- Resources on the outermost row/column of a map can't be harvested.
- Player dodge and parry, and NPC parry, never succeed (the VB6 functions always returned False).
- Area spells from weapons cost no mana and only hit players standing on the centre tile.
- Rage projectiles go through the melee attack, so they only hit targets right in front.
- NPCs cast a random spell slot each time (which may be empty), and area NPC spells hit one player.
- Area debuffs do nothing outside "single" and safe maps (VB6 had no branch for them).
- Aggressive NPCs attack half as often as their 1-second timer allows (VB6 flips a coin each tick between
  casting a spell and attacking, even for NPCs without spells).

### Client

- Moving: the move packet carries the tile being left, then the player steps (as VB6 did). VB6's "stepped on a warp"
  check after a move tested for zero offsets right after setting them, so it never fired; it isn't ported, since the
  server's CheckForMap does the job.
- InGame reset the logout timer of player 1 (the handler's unused `Index` argument) instead of our own.
- Bad packets (out-of-range slots and indexes, truncated data) are ignored instead of crashing or applying half.
- Chat bubbles: ClearChatBubble clears NPC bubbles only (VB6 could clear a player's bubble with the same number).
  Flash checks player targets against the player limit (VB6 used the map NPC limit). Sounds on map row 0 play.
- Captcha: a third wrong answer logs out, as running out of time does (VB6 stopped the game loop but kept the socket
  open).
- SwitchesAndVariables no longer pops up an empty "Guild Invitation" (a copy-paste leftover). The Threshold value is
  stored (its assignment was commented out). A QuestMessage without an offer clears the previous offer.
- CloseTrade clears the offers and their worth. Blood can appear on tile (0,0). Projectiles with an invalid attacker
  or target are dropped before taking a slot. NpcDead only cancels auto-attack when the target is an NPC.
- Left to the front end: collision checks before moving, slash commands, attack speed and other render-loop
  timers, sprite sizes for click targeting, sound file lookup, and how chat and messages are shown.

## Needs checking with a real client

Some packets copy VB6 records straight from memory (`CopyMemory ... LenB(udt)`): items, NPCs, spells, shops,
resources, animations, quests and pet definitions. `Vb6MemoryWriter` reproduces the layout from VB6's rules
(4-byte packing, Doubles aligned to 4, Booleans 2 bytes, fixed strings as 2-byte Unicode characters). The tests
check sizes worked out by hand from those rules, but the rules themselves can only be confirmed by a real VB6
client:

- If the client shows garbled item, NPC or spell data, the alignment rule is the first thing to check.
- Quests have one fixed string (`TipSpeech`) directly after a Byte, so its offset depends on whether VB6 aligns
  fixed strings to 1 or 2 bytes. 2 is used here.
- Characters 0x80-0x9F in names are converted with Latin-1, VB6 used code page 1252 (e.g. "€").

### Main server

- Bad input no longer crashes the server or leaves it stuck: out-of-range player slots, truncated packets
  and unknown packet ids are logged and dropped, and an invalid frame length closes only that connection
  (VB6 stalled the socket forever).
- Relayed account data used to go through one global record, so an empty field in one player's packet could
  carry over the previous player's value. Each packet is now parsed into a fresh record.
- An empty redeem code no longer matches an empty slot.
- Redeem codes are generated with a cryptographic RNG.
- Code edits are saved right away (VB6 waited for a Save click, except on redeem). Missing code files are
  created when needed, instead of 3,000 empty files being written at startup.
- A connection that arrives while all slots are full is accepted and closed with a log entry, instead of
  being left pending.

## License

The code is released under the [MIT License](LICENSE). The game's art, music and sound are not included and are not covered by it.
