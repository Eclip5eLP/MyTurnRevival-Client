# My Turn Revival: client

Fan revival of **My Turn: Infinite Magic Duel** (Feiyu / Face Slap Studio, 2019–2022), a card-duel game whose official servers shut down. The game is live at
https://myturn.eclip5e.com for **Android and Windows**.

This repository holds the client: the original game rebuilt in Unity 6.3 from its own assets and code (`native/`), the content it ships, the tools that build and update it, and a copy
of the game server to test against.

## Where to start
| You want to | Read |
|---|---|
| Understand how the client works, build, change and test it | [docs/PORT.md](docs/PORT.md) ("Starting from scratch" lists every step on a new PC) |
| Run a local server | [docs/TEST_SERVER.md](docs/TEST_SERVER.md) |
| Change Lua, config, texts, pictures or code and ship it without Unity | [docs/LAUNCH.md](docs/LAUNCH.md) "Updates", header of `tools/native_fast_update.py` |
| Look up a server message | [docs/SERVER_API.md](docs/SERVER_API.md) |
| Write Lua for it | [docs/LUA_MODS.md](docs/LUA_MODS.md) |
| Port or check a method against the original | [native/PORTING.md](native/PORTING.md) |
| Know how the original is put together | [docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md), [docs/ASSET_RIP.md](docs/ASSET_RIP.md), [docs/VOICE_EN.md](docs/VOICE_EN.md) |

## Layout
| Path | What |
|---|---|
| `native/` | The Unity project (Android and Windows from one source), see [native/README.md](native/README.md) |
| `content/` | What the game ships: config patches, texts, Lua, English pictures; `content/native/`: our own hero art, effects, maps and pictures |
| `server/` | Copy of the revival's game server (Node.js / TypeScript); `server/proto_cs/Protocol.proto` = all network messages |
| `tools/` | Import, build and update tools |
| `lists/` | The 2.1 client's list of all 3,642 asset bundles |
| `client/`, `docs/CLIENT_PATCHES.md`, `docs/BUILDING.md` | The patched original APK that ran until 6 December 2026. Reference only; the server no longer lets it in. `cdn/build.py` is still used by the update tool |

Folders the tools create (`original/`, `raw/`, `extracted/`, `work/`, `dist/`, `server/data/`, the imported assets in `native/`) are not in git.

## Legal
See [NOTICE.md](NOTICE.md). The game and its assets belong to their owners; this is a non-commercial fan preservation project.
