# Client

Reference for the client. See the [README](../README.md) to get started.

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
  `Npcs`, `Combat`, `Spells`, `Pets`, `Resources`, `Animations`, `EventSystem`, `Quests`, `Party`, `Minigames`, `Editors`.
- `IClientCache` is what VB6 kept on disk: maps (checked by revision), data revisions and, through the optional
  `IClientContentCache`, the content records. A cache without content support makes the client ask for all content
  again at login. The default `InMemoryClientCache` keeps everything for the life of the process.
- `Editors` holds the DevSuite's editor packets, which the VB6 game client never had: opening each editor (the server
  checks the access level), saving content records, recipes, the current map and events, and editing the news. The editor windows are in
  the game client's DevSuite mode (below).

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
- `--input script.txt` plays scripted mouse and keyboard input from entering the world (`click x y`, `drag`, `type text`,
  `key Enter`, `wait 1.5`, `shot out.png`, `quit`; see `Input/InputScript.cs`), to drive windows and DevSuite editors
  without a person.
- Performance: `--perf` logs frames per second, update and draw time and the draw call count every 2 seconds
  (`--no-vsync` to see the uncapped rate). `--profile-draws` logs where the draw calls come from every 5 seconds:
  calls and sprites per section of the frame (ground layers, entity rows, each HUD window...) and the textures behind
  them, plus one frame call by call, each with the texture switch that ended it. In game, `/drawcalls` shows the
  same on screen and `/drawcalls frame` logs one frame. In the browser these are `?perf`, `?profile-draws`
  (browser console) and the same chat commands.

### DevSuite

`--devsuite` (`?devsuite` in the browser) runs the client as VB6 `DevSuite.exe`: the game with a menu bar of
Editors, Miscellaneous, Client tools and Other commands. The editors are the VB6 forms (`src/Orake.Client/DevSuite`):
`Forms/*.Designer.cs` is each `.frm` layout converted to pixels, `Forms/*.cs` its code, and `VbControls.cs` the VB6
controls with VB6's event rules (setting a value in code raises Change/Click, as VB6 did). The server checks the
access level before an editor opens.

- Map, Item, NPC, Resource, Shop, Spell, Quest, Animation, Event, Recipe, News and Pet editors, the map properties and
  the Other commands panel. Map report, guild admin, video and deathmatch are the game client's own windows.
- The map editor paints the map we stand on: Send saves it, Cancel asks the server for it again, and walking off the
  map asks whether to save first.
- `--open-window editor:item:5` opens an editor at a record (with `--screenshot`, to check a form).
- Places where VB6 was plainly broken were fixed and say so in the code, e.g. the item editor's second search box
  searched the wrong list, the event editor put the spells in the class list, and sound tiles lost their sound.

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

