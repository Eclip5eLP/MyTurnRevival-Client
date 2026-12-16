# Revival modules (C#)

The game logic the revival adds lives in `native/Assets/Game/Revival/` as plain C# (namespace `Revival.Game...`). There is no
Lua any more: the original game's Lua bootstrap (`Main`, `Game`, `Net`, `Module`) is replaced by `Revival/Core/`, and every
revival Lua module (Boss, Guild, HomeHero, LinkAccount, RankedMode, StaffBadge, Notice board, RevivalUI) is a C# module.

## A module

```csharp
using Revival.Game.Core;

[RevivalModule(Order = 300)]          // lower Order starts first
public sealed class MyModule : RevivalModule
{
    public override string Name => "My";
    public override void OnInit() { /* once, at boot: register hooks, timers */ }
    public override void Reset() { /* when the game resets its managers (logout) */ }

    [RevivalMsg(9120)]                // a server message: (PbMsg) | (Protocol.response9120) | (byte[]), optionally (int retCode, ...)
    void OnState(PbMsg msg) { }
}
```

`RevivalModules.Boot()` (called from `MainScene.LoadAssetBundleFInish`) scans the `Game` assembly for `RevivalModule`
subclasses in namespaces starting with `Revival`, orders them, creates one instance each and calls `OnInit`. Nothing needs
registering by hand. A module that throws is logged and skipped.

| Core file | What |
|---|---|
| `RevivalModules.cs` | module registry, `Boot()`, `Get<T>()`, `Device`, `IsDebug` |
| `RevivalMsgs.cs` | `[RevivalMsg]` handlers, `RevivalMsgs.On(id, fn)`, `RevivalMsgs.Send(id, body, showLoading, onReply)` |
| `Pb.cs` | `PbWriter` (encode) / `PbMsg` (decode) for the revival messages 9100-9199 (no protoc class needed) |
| `RevivalHooks.cs` | screen events (below) |
| `RevivalLoop.cs` | `Every(seconds, fn)`, `After(seconds, fn)`, `Tick` (per frame) |
| `RevivalUI.cs` | helpers for screens built in code: templates from the game's prefabs, labels, buttons, lists, toasts, `Pick` (language) |
| `CoreData.cs` | `MapDefine`, `EventID`, `EventBus`, `CoreUtil` (the original's shared tables/helpers) |

## Screen events: `RevivalHooks`

Raised by `LayerEvents.cs`, which `LayerManager` / `BaseLayer` call. No timers or scanning needed to notice a screen.

```csharp
RevivalHooks.On(RevivalHooks.LayerEnter, "UI_Lobby_Main_Prefab", (name, go) => { /* go: the screen's GameObject */ });
RevivalHooks.On(RevivalHooks.LayerExit, null, (name, go) => { });   // null: every screen
```

| Event | When |
|---|---|
| `LayerEnter` | a screen/dialog opened (after its own setup, same frame, before drawing) |
| `LayerPause` / `LayerResume` | covered by another screen / on top again |
| `LayerExit` | closed (the GameObject goes at the end of the frame) |
| `LayerDestroy` | its GameObject is destroyed |
| `SceneLoaded` | a Unity scene finished loading (`name` = scene name, `go` = null) |

Names are the prefab names (`UI_Common_Setting_Prefab`, `UI_Battle_ResultLayer_Prefab`, ...); the client log prints them
(`BaseLayer OnEnter:<name>`). A handler that throws is logged and the rest go on.

## Name badges: `Revival.Game.NameBadges`

The server appends a mark to a badge wearer's name (U+2063 + one key character, `server-rs/src/names.rs`). The fonts draw the
mark as nothing; `StaffBadges.cs` finds the labels and `NameBadges` shows the icon. Built in: developer U+200B, moderator
U+200C, tester U+200D, official U+2060. Free keys for new badges: U+2061, U+2062, U+2064, U+206A to U+206F (only these are in
the fonts).

```csharp
NameBadges.Register("\u2061", "halloween", sprite, new Color(1f, 0.55f, 0.2f));
NameBadges.Unregister("\u2061");
NameBadges.Strip(name);      // name without marks
NameBadges.BadgeOf(name);    // "developer", "halloween", ... or null
```

The server side of a new badge: give `names.rs` the key character for it (who wears it is the server's decision).

## Messages

Revival messages use ids 9100-9199, one handler per id (the game's `PBNetMgr` keeps one callback per id). Encode with
`PbWriter` and send with `RevivalMsgs.Send(id, body, showLoading, onReply)`; receive with `[RevivalMsg(id)]` and read with
`PbMsg`. The server side is in [SERVER_API.md](SERVER_API.md).

| Ids | Module |
|---|---|
| 9101-9102 | HomeHero |
| 9103-9104 | RankedMode |
| 9110-9113 | LinkAccount |
| 9120-9139 | Guild |
| 9140-9142 | Boss |
