# content/native: inputs used only by the Unity port (native/)

- `sprites/<SpriteName>.png`: replaces the picture of that sprite in the ripped CN assets (pasted into its sprite atlas at
  the sprite's rectangle, so it must have the same size). `UI_Lobby_SignIn_LOGO.png` is the English "My Turn" logo of the
  login screen, taken from the global 2.1 APK's own `ui_maincommon.bundle` (the ripped CN prefab has the Chinese logo).
- `voice_en.json`: the English hero voices, {0.7 clip: 2.1 file name} (`tools/native_voice_en.py`, docs/PORT.md "Voice languages").

Applied by `tools/native_import.py`.
