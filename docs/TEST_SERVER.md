# Local test server

`server/` is a copy of the revival's real game server. Run it on your PC and test the client against it instead of the live server: login, lobby, collection, shop, tasks, events,
battles, friends, the Circle, guilds, lobbies and the admin page all work as on the live server.

What needs the live service: linking an account and signing in to the admin page go through accounts.eclip5e.com, and its return addresses only allow the live site.
`npx tsx tools/test_admin_roles.ts --serve` runs the admin page with a stand-in sign-in; `MT_ADMIN_TOKEN` (24+ characters) works as a local access token.

## Run it
Needs **Node.js 22 or newer** and the unpacked original configs in `extracted/2.1/` (`tools/fetch_apks.py`, then `tools/rebuild.py raw extracted`).
```
cd server
npm ci
npm start
```
It listens on:
| Port | What |
|---|---|
| 10819 | HTTP usercenter (server list, login, notices) |
| 10820 | game connection (raw TCP) |
| 10822 | game connection over WebSocket (`/ws`) |
| 10823 | admin page |

Player data goes to `server/data/` (delete it to start over). The log is printed to the console.

## Connect a client
- **Windows** or **Android emulator**: start the game with `-gameServer http://...` (and `-cdn` for local content); the exact commands are in [PORT.md](PORT.md) "Running and testing". After an
  in-app update the game restarts without these options and talks to the **live** server: close it and start it again with them.
- **No client at all**: `server/tools/fakeclient.ts` logs in like the real client and plays a battle:
  `npx tsx tools/fakeclient.ts --name bot1` (from `server/`).

## Settings
Environment variables (defaults in `src/config.ts`):
| Variable | Default | |
|---|---|---|
| `MT_SKIP_TUTORIAL` | `1` | `0` = new players start in the tutorial |
| `MT_PUBLIC_GAME_HOST` | `10.0.2.2` | game server address handed to clients |
| `MT_DATA_DIR` | `server/data` | where players and battles are kept |
| `MT_USERCENTER_PORT`, `MT_GAME_PORT`, `MT_CDN_PORT`, `MT_WS_PORT` | 10819–10823 (with `MT_ADMIN_PORT`) | ports |
| `MT_LOG_FRAMES` | `1` | log every decoded game message (`0` = quieter) |

## Reading it
Start at `src/index.ts` (login and wiring), `src/usercenter.ts` (HTTP), `src/game.ts` (framing), `src/players.ts` (the player
record), `src/battle.ts` (battle flow, AI) and `src/battle/engine.ts` (the rules engine that runs the game's own effect scripts
from `Cfg_SkillEffect_Json`). Message schemas: `proto_cs/Protocol.proto`.
