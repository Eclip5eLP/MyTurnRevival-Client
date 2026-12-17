# content/native: inputs used only by the Unity port (native/)

- `sprites/<SpriteName>.png`: replaces the picture of that sprite in the ripped CN assets (pasted into its sprite atlas at
  the sprite's rectangle, so it must have the same size). `UI_Lobby_SignIn_LOGO.png` is the English "My Turn" logo of the
  login screen, taken from the global 2.1 APK's own `ui_maincommon.bundle` (the ripped CN prefab has the Chinese logo).
- `voice_en.json`: the English hero voices, {0.7 clip: 2.1 file name} (`tools/native_voice_en.py`, docs/PORT.md "Voice languages").
- `battlegrounds/<stage>/`: battle boards of our own, listed with the game's in `Revival.Game.Battle.BattleMaps`.
  `export.py` writes `board.json` from the stage's shapes, and the Unity method `StageBoards.Build`
  (`native/Assets/Editor/StageBoards.cs`) turns it, `clean.png` and `props.png` into the prefab under `<stage>/Assets/`. Run it
  after the pictures or the meshes change.

Applied by `tools/native_import.py`.
