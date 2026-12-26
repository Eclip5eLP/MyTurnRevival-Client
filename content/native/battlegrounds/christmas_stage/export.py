"""Writes board.json: the stage's meshes as Unity takes them (x, up, depth; clockwise front faces).

    python export.py

StageBoards (native/Assets/Editor/Pipeline) turns it into the battleground prefab.
"""
import json
import os

import atlas
import props
import stage

HERE = os.path.dirname(os.path.abspath(__file__))
SKIRT = 60   # plate pixels past the painting's edge, for the camera's swing on wide and 4:3 screens


def skirt(verts, uvs, quads, hit):
    """A ring of cells outside the grid's outer edges (not the fold), showing the painting's edge pixels again."""
    cols = stage.COLS
    n = cols + 1
    rows = len(verts) // n - 1
    pixel = [(u * stage.PLATE_W - stage.PAD_X, (1 - v) * stage.PLATE_H - stage.PAD_Y) for u, v in uvs]
    top = -1 if pixel[0][1] < 0 else 0                      # the wall goes on upwards
    bottom = rows + 1 if pixel[-1][1] > stage.REF_H else rows   # the floor goes on towards the camera
    verts, uvs, quads, made = list(verts), list(uvs), list(quads), {}

    def at(j, i):
        jj, ii = min(max(j, 0), rows), min(max(i, 0), cols)
        edge = jj * n + ii
        if (jj, ii) == (j, i):
            return edge
        if (j, i) not in made:
            px, py = pixel[edge]
            made[(j, i)] = len(verts)
            verts.append(hit(px + (i - ii) * SKIRT, py + (j - jj) * SKIRT))
            uvs.append(uvs[edge])
        return made[(j, i)]

    for j in range(top, bottom):
        for i in range(-1, cols + 1):
            if not (0 <= i < cols and 0 <= j < rows):
                quads.append((at(j, i), at(j + 1, i), at(j + 1, i + 1), at(j, i + 1)))
    return verts, uvs, quads


def part(name, texture, verts, uvs, triangles):
    """A mesh in Unity axes (x, up, depth); triangles come counter-clockwise from the camera and leave clockwise."""
    return {
        "name": name,
        "texture": texture,
        "vertices": [[round(x, 5), round(z, 5), round(y, 5)] for x, y, z in verts],
        "uvs": [[round(u, 6), round(v, 6)] for u, v in uvs],
        "triangles": [i for a, b, c in triangles for i in (a, c, b)],
    }


def board():
    parts = []
    hits = {"Floor": stage.floor_hit, "Backdrop": stage.wall_hit}
    for name, grid in stage.parts().items():
        verts, uvs, quads = skirt(*grid, hits[name])
        parts.append(part(name, "clean", verts, uvs, [t for a, b, c, d in quads for t in ((a, b, c), (a, c, d))]))
    for prop in props.PROPS:
        verts, pixels, triangles = props.mesh(prop)
        parts.append(part(prop.name, "props", verts, [atlas.uv(prop, *pixel) for pixel in pixels], triangles))
    return {"parts": parts}


if __name__ == "__main__":
    with open(os.path.join(HERE, "board.json"), "w", newline="\n") as f:
        json.dump(board(), f, separators=(",", ":"))
    print("wrote board.json")
