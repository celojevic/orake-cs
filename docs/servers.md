# Servers

Reference for the main and game servers. See the [README](../README.md) to get started.

## Settings and the console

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

