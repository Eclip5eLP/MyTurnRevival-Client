# My Turn Revival: client

Fan revival of **My Turn: Infinite Magic Duel** (Feiyu / Face Slap Studio, 2019–2022), a card-duel game whose official servers
shut down. This repository has everything needed to build the revival's game client from the original game files:

- a script that downloads the original Android packages it is built from (`tools\pipeline.ps1 fetch`, from the revival server),
- the native Unity project (`native/`): one project that builds both the Android and the Windows client,
- the revival's game content: translations, config changes, English images (`content/`),
- the revival's content (`content/`): translations, config patches and images the native import applies,
- a **local test server** to run the client against (`server/`, see `docs/TEST_SERVER.md`),
- the protocol schema the client speaks (`server/proto_cs/Protocol.proto`),
- notes for a **native Windows version** (`docs/WINDOWS_PORT.md`).

A `release` build talks to the public revival server (`myturn.eclip5e.com`); a `dev` build talks to the test server on
your PC.

## Quick start (Windows)
See [docs/PORT.md](docs/PORT.md) for the full order (Unity, FMOD, the rip). In short:

```
git lfs install
git clone <this repo>
tools\pipeline.ps1 fetch                                   # the original APKs -> build\original\ (~600 MB)
tools\pipeline.ps1 unpack                                  # unpack the APKs and dump their configs
tools\pipeline.ps1 rip                                     # AssetRipper export -> build\work\rip
tools\native_build.ps1 -Version 3.1.0-1 -Import -Shell -Dev   # Android + Windows, one project (native/)
cd server && npm ci && cd .. && tools\server.ps1               # local test server (docs/TEST_SERVER.md)
```

## Documentation
| File | What |
|---|---|
| [docs/BUILDING.md](docs/BUILDING.md) | Tools to install, every build step, what each produces |
| [docs/HOW_IT_WORKS.md](docs/HOW_IT_WORKS.md) | How the game is put together (engine, bundles, configs, login, hot update, network protocol) and how the revival changes it |
| [docs/TEST_SERVER.md](docs/TEST_SERVER.md) | The local test server: what it covers, how to run it and connect a client |
| [docs/WINDOWS_PORT.md](docs/WINDOWS_PORT.md) | What a native Windows build involves and where to start |
| [docs/PORT.md](docs/PORT.md) | The Unity port (Android + Windows): how it works, where things are, how to build, test and change it |
| [docs/SERVER_API.md](docs/SERVER_API.md) | Every server call: usercenter HTTP, website API, game-socket framing and every message (request, reply, effects) |
| [docs/LAUNCH.md](docs/LAUNCH.md) | Releasing the port: build, server deploy, content upload, apps, checks |
| [docs/MODULES.md](docs/MODULES.md) | The revival modules (C#): module system, screen hooks, name badges, messages |
| [docs/ASSET_RIP.md](docs/ASSET_RIP.md) | Turning the original build into a Unity project with AssetRipper (`tools\pipeline.ps1 rip`) and what comes out |

## Layout
| Path | What |
|---|---|
| `build/` | Everything the tools generate, in one folder (not in git): `original/` (the two original APKs from `tools\pipeline.ps1 fetch`), `raw/` and `extracted/` (unpacked APKs and their dumped configs/Lua), `work/` (rips, logs), `native/{cdn,shell}/<Platform>/` (the Android and Windows build outputs) and `server-data/` (the test server's players) |
| `content/` | The revival's content: `cfg_patches/` (config tables), `lang/` (translations), `images_en/` (English images), `bundles/` (13 rule-page bundles only found in a 2020 build), UI text and layout data |
| `lists/` | The 2.1 client's list of all 3,642 asset bundles |
| `tools/` | Python tools used by the builds (unpacking, Unity asset dumping, bundle editing, IL2CPP disassembly) |
| `server/` | Local test server (Node.js/TypeScript); `server/proto_cs/Protocol.proto` = all network messages, generated from the client's own protobuf classes |
| `config.json` | Deployment URLs (CDN links, game server, download page) in one place — edit here to use your own CDN/server; the build tools and server read it (command-line flags / `MT_*` env vars override) |

Everything generated lives in `build/` (not in git).

## Legal
See [NOTICE.md](NOTICE.md). The game and its assets belong to their owners; this is a non-commercial fan preservation project.
