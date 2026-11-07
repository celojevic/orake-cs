# Orake (C#)

C# / .NET 8 port of the VB6 engine in `orake-classic`. The port goes one program at a time and stays
**wire- and file-compatible** with the VB6 programs, so ported and unported servers can run side by side.

## Status

| VB6 project | C# project | Status |
|---|---|---|
| Main Server | `src/Orake.MainServer` | Ported |
| Server 1 PVE (game server) | – | Next |
| Client & DevSuite | – | Later (needs a new renderer, e.g. MonoGame) |
| Other tools | – | As needed |

## Layout

```
src/Orake.Common        shared code: wire format, game data models, storage interfaces
  Networking/           PacketReader/PacketWriter (legacy byte layout), FrameDecoder (length-prefixed TCP framing)
  Protocol/             packet ids and the relayed account/bank/guild layouts
  Game/                 data models (Account, Character, Guild, ...) and constants
  Storage/              storage interfaces + in-memory implementation
  Text/VbString         VB6 string semantics (String * N padding, Trim$, TrimToNull)
src/Orake.MainServer    main server: hub, admin console, storage backends
tests/Orake.Tests       unit tests and end-to-end tests over real sockets
```

## Running the main server

```
dotnet run --project src/Orake.MainServer
```

Settings live in `appsettings.json` under `MainServer`, and any of them can be overridden from the
command line (`--MainServer:Port=7091`) or with environment variables (`MainServer__Port=7091`).
To use an existing VB6 data folder, point `DataDirectory` at it.

Type `help` in the console for admin commands. They replace the old server and code-editor forms.

## Storage backends

All persistence goes through interfaces in `Orake.Common/Storage` (for now `IRedeemCodeStore`).
`MainServer:Storage:Provider` picks the implementation:

- `LegacyFiles`: the VB6 `data/codes/CodeN.dat` files, byte-compatible.
- `InMemory`: nothing is saved (tests and local experiments).

To add a backend such as PlayFab:

1. Create a project (e.g. `src/Orake.Storage.PlayFab`) that references `Orake.Common` and the PlayFab SDK.
2. Implement the interface. `TryClaimAsync` must be atomic, so a code can't be redeemed twice. With PlayFab that
   usually means a CloudScript/Azure Function that does the check-and-remove, not a read followed by a write
   from the server.
3. Add a case for it in the provider switch in `Orake.MainServer/Program.cs` and bind its settings
   (title id, secret key) from configuration. Don't commit the secret.

Account saves follow the same pattern when the game server is ported: an `IAccountStore` with
a legacy `.bin` implementation and room for PlayFab or a database.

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
