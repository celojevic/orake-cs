# Orake (C#)

A C# / .NET 8 port of [Orake Classic](https://github.com/GodKingToro/orake-classic), a VB6 online RPG: the main
server, the game server and the client, for the desktop and the browser. The servers stay wire- and file-compatible
with the VB6 programs and read the original data folders unchanged.

**Try it:** a free sample runs in the browser at [goonby.itch.io/orake](https://goonby.itch.io/orake) (page password:
`gooby`), with the server hosted on [Player.IO](https://playerio.com). Register a new account to play.

## Status

| Part | Project | Status |
|---|---|---|
| Main server | `src/Orake.MainServer` | Ported |
| Game server | `src/Orake.GameServer` | Ported |
| Game server on Player.IO | `src/Orake.PlayerIO` | Runs the sample |
| Client (networking and state) | `src/Orake.Client.Core` | Ported |
| Client (drawing, input, windows) | `src/Orake.Client` ([KNI](https://github.com/kniEngine/kni)) | Ported |
| Desktop client | `src/Orake.Client.Desktop` | Ported |
| Browser client | `src/Orake.Client.Web` | Plays; no touch controls yet |
| DevSuite (editors) | `src/Orake.Client` (`--devsuite`) | Every editor; each tested on desktop by editing and saving real game data (not yet tested in the browser) |

The Player.IO sample is a demo, not a continuation of the original game:

- Old accounts aren't carried over. Everyone starts with a new account.
- The whole world is one Player.IO room, and Player.IO allows 45 players in a room.
- Passwords are stored in plain text, as VB6 did. Use one you don't use anywhere else.

## Running locally

Needs the .NET 8 SDK. The game's art, music and sound aren't in this repository: they come with the original
Orake Classic download, whose `Data Files` folder the client reads unchanged. The sample's copy on Player.IO is only
there so the sample can run. Without the files the client draws placeholder graphics, which is enough to develop and
test with.

```
dotnet run --project tools/Orake.DevServer        # game server with a sample world; account dev/dev
dotnet run --project src/Orake.Client.Desktop -- --port <port from the dev server> --login dev --password dev
```

With the original game files:

```
dotnet run --project src/Orake.MainServer
dotnet run --project src/Orake.GameServer         # point GameServer:DataDirectory at the VB6 data folder
dotnet run --project src/Orake.Client.Desktop -- --data "<game folder>\Data Files" --host 127.0.0.1 --port 8090
```

Browser client (the publish compiles to WebAssembly ahead of time; run `dotnet workload install wasm-tools` once):

```
dotnet publish src/Orake.Client.Web -c Release -o out/web
dotnet run -c Release --project src/Orake.Client.WebHost -- --app out/web/wwwroot --data "<game folder>\Data Files" --urls http://localhost:5747
```

## Hosting

The game logic doesn't depend on where it runs, so it can move to another host:

- `src/Orake.GameServer` is the standalone server (TCP and WebSocket, data on disk).
- `src/Orake.PlayerIO` builds the same game code into a Player.IO room. Only its `Host/` (game loop, connections,
  saves) and `Storage/` (BigDB) are Player.IO-specific, and they show what a new host has to provide.
- Storage and login sit behind interfaces (`Orake.Common/Storage`, `Orake.Common/Auth`). See
  [docs/servers.md](docs/servers.md).

### Player.IO and itch.io

- `src/Orake.PlayerIO` builds the game server as Player.IO room code: one .NET Framework 4.5 DLL with the game
  content packed in (`dotnet run --project tools/Orake.PlayerIO.Generator -- content <data folder>` first). The
  Player.IO SDK is downloaded on the first build.
- The clients connect to it with `--playerio` (desktop) or `?playerio` (browser). For the sample, the art, music and
  sound from the original download are hosted on Player.IO's GameFS.
- `tools/package-itch.ps1` packages the browser client for itch.io, to push with `butler`.
- `tools/Orake.PlayerIO.Ops` runs operator commands against the live room, and `tools/Orake.PlayerIO.Stress`
  runs a load test with bots.

## Tests

```
dotnet test tests/Orake.Tests
```

## More

- [docs/servers.md](docs/servers.md): settings, console commands, storage backends and login providers
- [docs/client.md](docs/client.md): the client's structure, command-line options, profiling and the browser build
- [docs/porting-notes.md](docs/porting-notes.md): conventions, and every deliberate change from VB6

## License

The code is released under the [MIT License](LICENSE). The game's art, music and sound are not included and are not
covered by it; get them from the original game's download.
