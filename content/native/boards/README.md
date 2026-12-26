# Battle maps with a 3D scene of their own

One folder per map: `board.prefab`, its meshes, materials, pictures and shader, with their `.meta` files. `tools/native_board.py <Name>` builds
them into `content/native/maps/<Name>/<platform>.bundle` (needs Unity, about 30 seconds); a fast update ships those.

- `Christmas2026`: "Christmas Stage" by CrauxZahard (pull request 3 of this repository, 17 December 2026). The painting it is cut from is
  computer-generated.
  Since 26 December 2026 the board shows one painting, continued to all sides (`clean.png`); its cut-out props are switched off in `board.prefab`.
