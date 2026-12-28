# How the original game is built, and what the revival changes

This describes the original 2.1 client. The Unity port keeps its structure (same Lua, configs, bundles, protocol): [PORT.md](PORT.md).

## Engine
- **Unity 2018.4.25f1**, scripting backend **IL2CPP** for **arm64** Android. The C# game code exists only as native code in
  `lib/arm64-v8a/libil2cpp.so`; `assets/bin/Data/Managed/Metadata/global-metadata.dat` holds type names, method names and string
  literals. Il2CppDumper turns the two into a readable class list (`dump.cs`): names, fields, offsets, method addresses, but no
  method bodies.
- **Lua** (tolua / LuaJIT) runs a large part of the game logic and UI flow. The scripts are plain text in `lua.bundle`.
- **Configs**: about 200 tables as JSON text assets (`Cfg_Hero_Json`, `Cfg_SkillDefine_Json`, `Cfg_Language_Json`, ...) in
  `cfg.bundle`. Cards, heroes, gear, shop, events, texts are all data.
- **Protobuf** for the network: message classes exist in C# (`Protocol.*`) and as `.pb` descriptors in the Lua bundle.
- **FMOD** for music and sound effects (voices are plain audio clips), **Spine** for one animation on the login screen, **TextMeshPro** and UGUI for UI, **DOTween** for tweens.

## Asset bundles
Everything visual lives in Unity AssetBundles named after their asset path, e.g.
`assets/hotres/ui/ui_lobby.bundle`, `assets/hotres/sglpic/sglpic_card/sglpic_card_h004c1.bundle`. The 2.1 client knows 3,642 of
them (`lists/manifest_2.1_all_bundles.txt`). At runtime a bundle is read from the app's data folder if it was downloaded, else
from the APK.

The global 2.1 APK shipped only 6 bundles and downloaded the rest from Feiyu's CDN, which is gone. The Chinese 2.1 release (same
version, same code, same protocol) shipped almost all of them inside its APK. That is why both APKs are in `original/`: the
global one is the client, the Chinese one supplies the bundles. Its UI prefabs carry Chinese text baked in, which the content
build translates.

UnityPy (Python) reads and writes these bundles; `tools/dump_unity_assets.py` dumps them, `tools/ui_fill_fields.py` edits UI
prefabs.

## Start-up and login
1. **Server list**: HTTP POST `http://<loginUrl>:10819/usercenter/getSvrList` (one form field `data` = JSON).
   `loginUrl` is a string literal in `global-metadata.dat` (`mtlogin.feiyuapi.com` originally).
2. **Hot update**: the client fetches `resUrl/.../updateFiles` (list of bundle name, MD5, size) and `resversion`, downloads
   whatever differs, then loads `cfg.bundle` and `lua.bundle`.
3. **Login**: `usercenter/loginWeb` returns the game server's `ip`/`port`, a user id and token.
4. **Game connection**: one TCP connection, framed messages (below). Everything after login (lobby, shop, battles) goes over it.

## Network protocol
Frame: `[int32 big-endian LENGTH][payload]`, LENGTH includes its own 4 bytes. Payload = protobuf `Lv1Msg`:
```proto
message Lv1Msg   { AddField fields = 1; bytes lv2Msg = 2; }
message AddField { int64 uid = 1; int32 pyrid = 2; int32 errcode = 3; int32 secretkey = 4;
                   int32 cmdid = 5; bool iszip = 6; int32 tm = 7; }
```
`cmdid` = message number; `lv2Msg` = `Protocol.requestNNNN` (client → server) or `Protocol.responseNNNN` (server → client,
replies echo the request's `uid`; pushes use their own). `iszip` = LZ4-compressed `lv2Msg`, `secretkey` = its unpacked length.
All message schemas: `server/proto_cs/Protocol.proto` (generated from the client's own C# protobuf classes, so it matches exactly). The
id → name map is `PBMap.lua` in the Lua bundle (`extracted/2.1/lua/TextAsset/PBMap.lua` after `tools/rebuild.py`).

Examples: `request1001`/`response1001` handshake, `request1002`/`response1002` player login (returns the whole player record),
`request1112`/`response1112` battle events. Battles are run by the server: the client sends its actions (play a card, end turn,
choose) as events and receives the resulting event stream (damage, states, new cards, turns), which it only animates.

## What the revival changes
- **Server**: a new server replaces Feiyu's login, game and update servers. A copy is in `server/` ([TEST_SERVER.md](TEST_SERVER.md)).
- **Client**: rebuilt in Unity 6.3 for Android and Windows; the game code was ported from the original binary and is itself updated in the game ([PORT.md](PORT.md)). Until December 2026 the
  original APK ran with patches ([CLIENT_PATCHES.md](CLIENT_PATCHES.md)).
- **Content** (`content/`): English, Japanese and German texts, config changes (economy, events, seasons, heroes, items), Lua screens of our own (guilds, lobbies, Boss Battles), English versions
  of Chinese-only pictures, our own hero art, effects and battle maps (`content/native/`).
