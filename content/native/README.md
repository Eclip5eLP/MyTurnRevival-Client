# content/native: art and data of our own

Put into the game by `tools/native_fast_update.py` (all but `sprites/`, which the import applies).

- `sprites/<SpriteName>.png`: replaces the picture of that sprite in the ripped CN assets (pasted into its sprite atlas at
  the sprite's rectangle, so it must have the same size). `UI_Lobby_SignIn_LOGO.png` is the English "My Turn" logo of the
  login screen, taken from the global 2.1 APK's own `ui_maincommon.bundle` (the ripped CN prefab has the Chinese logo).
- `voice_en.json`: the English hero voices, {0.7 clip: 2.1 file name} (`tools/native_voice_en.py`, docs/PORT.md "Voice languages").

- `heroes/<H###_S#>/`: hero art and skins of our own (`tools/native_heroes.py`). `H001_S2`, `H002_S2`, `H007_S1`, `H011_S1`, `H012_S2` and `H020_S1` are
  Christmas skins by CrauxZahard (pull request 4), taken over with `tools/native_skin_import.py`.
- `effects/<Name>/`: battle effects made from an original one (`tools/native_effects.py`).
- `maps/<Name>/`: battle maps (an original map repainted, `tools/native_maps.py`); `boards/`: maps with a 3D scene of their own ([README](boards/README.md)).
- `pictures/<folder>/<Name>.png`: new pictures of any size (`tools/native_pictures.py`).
