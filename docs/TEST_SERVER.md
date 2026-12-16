# Local test server

`server-rs/` is a local copy of the revival server for client development: build a `dev` client, run this on your PC, and test
against it instead of the live server. It is the revival's real game server with the parts that only make sense on the live
service replaced by stand-ins, so game behaviour (login, lobby, collection, shop, tasks, events, battles) matches the live
server.

## What it does and doesn't do
| Works | Not included (stand-ins) |
|---|---|
| Server list, guest login (device id), player record, lobby, profile | Admin panel, bans, maintenance mode (`src/admin.rs`) |
|  | Website accounts and account linking (the redeem-code box answers "Incorrect code") |
| Collection, card upgrades, talents, skins, shop (paid with in-game currency), mail | APK downloads |
| Tasks, sign-in rewards, Season Pass, events, tutorial | Following / fans / visitors, the Circle (posts, card trades, challenges), card comments, friend battles |
| Battles: tutorial, practice, Standard / Ranked (against the AI when nobody else is queued), Draft, event stages | Scheduled backups |

Stand-ins are in `server-rs/src` under the same file names (`admin.rs`, `social.rs`, `circle.rs`, ...); each says what it replaces.

## Run it
Needs the **Rust toolchain** (stable, `cargo`), and steps 2 and 4 of `docs/BUILDING.md` done (the server reads the game's config tables from
`build/extracted/2.1/` ).
```
cd server-rs
cargo run --release
```
It listens on:
| Port | What |
|---|---|
| 10819 | HTTP usercenter (server list, login, notices) |
| 10820 | game connection (raw TCP) |
| 10822 | game connection over WebSocket (`/ws`), what the client's relay uses |

Player data goes to `build/server-data/` (`MT_DATA_DIR`) (delete it to start over). The log is printed to the console.

## Connect a client
- **Android emulator** on the same PC: build the dev shell (`tools\native_build.ps1 -Shell -Dev`). It talks to `10.0.2.2`, which is the PC as
  seen from the emulator, so it finds the server with no further setup.
- **A phone on your network**: the `release` profile expects HTTPS on port 443 at `MT_SERVER_HOST`, so pointing it at your PC
  also needs an HTTPS proxy there (usercenter → 10819, `/ws` → 10822). The emulator is simpler.
- **No client at all**: `cargo test` (from `server-rs/`) drives the handlers in-process, and `tests/smoke.rs` starts the real binary
  and talks to it over HTTP and TCP.

## Settings
Environment variables (defaults in `src/config.rs`):
| Variable | Default | |
|---|---|---|
| `MT_SKIP_TUTORIAL` | `1` | `0` = new players start in the tutorial |
| `MT_PUBLIC_GAME_HOST` | `10.0.2.2` | game server address handed to clients; `127.0.0.1` makes the client use its WebSocket relay |
| `MT_RES_URL` | config.json `cdn.nativeUrl` | content CDN address handed to clients |
| `MT_USERCENTER_PORT`, `MT_GAME_PORT`, `MT_WS_PORT` | 10819–10820, 10822 | ports |
| `MT_LOG_FRAMES` | `1` | log every decoded game message (`0` = quieter) |

## Reading it
Start at `src/main.rs` (login and wiring), `src/usercenter.rs` (HTTP), `src/game.rs` (framing), `src/players.rs` (the player
record), `src/battle_flow.rs` (battle flow, AI) and `src/battle_engine.rs` / `script.rs` (the rules engine that runs the game's own effect scripts
from `Cfg_SkillEffect_Json`). Message schemas: `proto/Protocol.proto`.
