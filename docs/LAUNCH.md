# Launching the port

The port replaces the live APK (same package `com.eclip5e.myturn`, signed with the live APK's release key, so it installs as an
update and keeps the player's account) and adds a Windows version. Both talk to the live server `https://myturn.eclip5e.com`
and download their content from `https://myturn.eclip5e.com/native/`.

## 1. Build (this repo)

```
python -I tools/native_build.py --version 3.1.0-<n> --shell --server https://myturn.eclip5e.com --cdn https://myturn.eclip5e.com/native/ --package com.eclip5e.myturn --sign
```

- No `--dev`: release builds (no log console, not debuggable).
- `--sign` re-signs the APK with the release key the live client build uses (`MyTurnRevival/client/keys/release_keystore.txt`,
  password in `<keystore>.password`); the log prints the signer (`CN=My Turn Revival, O=Eclip5e`).
- The app version is `3.1.<shell>` with version code `31000 + shell` (`Boot.ShellVersion`), above the live APK's 30105.
- Outputs: `native/Build/shell/Android/MyTurnRevival.apk`, `native/Build/shell/StandaloneWindows64/` (the Windows game) and
  `native/Build/cdn/native/<Platform>/` (the content).
- Every app ships a snapshot of the content it was built with (code, Lua, login screen, Settings prefab: `snapshot.txt`), so
  the login screen, its Link Account button and window work before the first download.

## 2. Server (live)

Deploy `server/` with these changes since the last deploy (the live-server session):

- `linkwindow.ts`, `usercenter.ts`, `accounts.ts`: `preLink` / `preLinkState` (the login screen's Link Account button).
  Without them the button only says "Something went wrong".
- `download.ts`: `/usercenter/download/<name>.zip` for the Windows game (besides `.apk`).
- Run `npx tsx tools/test_link_window.ts` (from `server/`) before deploying.

## 3. Content (`https://myturn.eclip5e.com/native/`)

Upload `native/Build/cdn/native/Android/` and `native/Build/cdn/native/StandaloneWindows64/` so that
`https://myturn.eclip5e.com/native/Android/manifest.json` and `.../StandaloneWindows64/manifest.json` are reachable, served as
plain static files.

- `manifest.json` and `Assetbundles/Android/updateFiles` must not be cached (`Cache-Control: no-cache`, also on Cloudflare):
  they say which version is current. Everything else can be cached for a long time: a changed file gets a new md5 in
  `updateFiles` and is fetched again.
- Upload the bundles first and `manifest.json` last, so no client sees a version whose files are not there yet.

## 4. Apps

- Android: put `MyTurnRevival.apk` in the website's download folder (`MT_DOWNLOAD_DIR`) under the name the page links to.
  Players install it over the old APK: account, settings and language stay; the old app's downloaded content is replaced
  by the port's (one ~540 MB download at first start).
- Windows: zip `native/Build/shell/StandaloneWindows64/` without `*_BackUpThisFolder_ButDontShipItWithYourGame` (done for
  this build: `native/Build/dist/MyTurnRevival-Windows.zip`, next to a copy of the APK) and offer it as
  `/usercenter/download/<name>.zip`. It is not code-signed: Windows SmartScreen asks once ("More info" -> "Run anyway").
- PC players have no device link to an old save: they use Link Account (login screen or Settings) with the Penumbra account
  their phone save is linked to.

## 5. Check after the launch

1. A phone with the old APK: install the new APK over it -> same account, lobby opens, a battle starts.
2. A fresh phone: logos (Feiyu, Eclip5e) -> login screen with Link Account -> link -> the linked save loads.
3. Windows: start, download, log in, Settings shows Quit Game.
4. Old APK users (not updated yet) still play on the same server.

## Later updates

- **Lua, config and C#** (content/lua, content/cfg_patches, content/lang; C# with `--code` after raising `Entry.GameCodeVersion`): no Unity. From the content as last built and
  uploaded (`native/Build/cdn/native/`, i.e. what is live):
  `python -I tools/native_fast_update.py --version 3.1.0-<n> --upload` (MT_DEPLOY_SSH / MT_DEPLOY_KEY / MT_DEPLOY_SUDO for
  the server, see the tool's header; without `--upload` it only patches, `--dry-run` only lists). It puts the changed
  scripts and tables into lua.bundle / cfg.bundle with UnityPy (seconds), updates versions and file lists, uploads
  bundles -> lists -> manifests and checks the public files. Players download only those bundles (a few hundred KB); the
  app restarts once after the download (code p1-89+) so the new Lua/config is active at once. It also writes the changes into `native/Assets/hotres` so the next
  full build has them. Not for pictures/prefabs or new Lua slots.
- Content (game code, assets; also when Lua/config changes come with them): `python -I tools/native_build.py --version 3.1.0-<n> --server https://myturn.eclip5e.com`
  (always with `--server`: without it the content points at the local test server), then upload as in 3. Running games
  see the update dialog in the lobby within ~2 minutes (or at the next start); code, Lua and config changes restart the
  app once after the download.
- App (shell) changes: bump `Boot.ShellVersion`, build as in 1 and ship new apps; content built with it carries the new
  `minShell`, and older apps then stop with "this version of the app is too old" and the website's address.
