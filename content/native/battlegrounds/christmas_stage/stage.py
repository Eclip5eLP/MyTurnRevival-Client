"""Shapes of the Christmas stage board, in Blender axes. No bpy: testable with plain Python.

The painting is a view from the game's fixed battle camera, so the board is the painting carried back
along the camera's rays: everything below the curtain's foot lands on the snow floor the heroes stand on,
everything above it on an upright curtain wall. Seen from the battle camera the board is the painting.
"""
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "christmas_village"))
import layout  # noqa: E402  the game camera, shared with the village board

REF_W, REF_H = 1672, 941                       # the reference painting, a 16:9 battle screenshot
PAD_X, PAD_Y = 280, 170                        # plate pixels grown on each side for 21:9 and 4:3 screens
PLATE_W, PLATE_H = REF_W + 2 * PAD_X, REF_H + 2 * PAD_Y
BACK_ROW = 300                                 # the curtain's foot meets the snow here
COLS, FLOOR_ROWS, WALL_ROWS = 32, 16, 10       # grid: small enough triangles that the texture stays put
G = layout.GROUND_Z


def ray(px, py):
    """Camera position and the direction through pixel (px, py) of the reference."""
    pitch = math.radians(layout.CAM_ROT_X_DEG)
    tan_v = math.tan(math.radians(layout.VFOV_DEG) / 2)
    sx = (2 * px / REF_W - 1) * tan_v * REF_W / REF_H
    sy = (1 - 2 * py / REF_H) * tan_v
    fwd = (0.0, math.sin(pitch), -math.cos(pitch))
    up = (0.0, math.cos(pitch), math.sin(pitch))
    return layout.CAM_LOC, (sx, fwd[1] + sy * up[1], fwd[2] + sy * up[2])


def level_hit(px, py, z):
    """Where the ray through (px, py) is at height z."""
    o, d = ray(px, py)
    t = (z - o[2]) / d[2]
    return (o[0] + t * d[0], o[1] + t * d[1], z)


def plane_hit(px, py, y):
    """Where the ray through (px, py) is at depth y."""
    o, d = ray(px, py)
    t = (y - o[1]) / d[1]
    return (o[0] + t * d[0], y, o[2] + t * d[2])


def floor_hit(px, py):
    return level_hit(px, py, G)


def back_y():
    return floor_hit(REF_W / 2, BACK_ROW)[1]


def wall_hit(px, py):
    return plane_hit(px, py, back_y())


def swung_ray(yaw, sx, sy):
    """(origin, direction) in the board's space of a ray from the battle camera, through the view plane at tangents
    (sx right, sy up). The battle swings the camera `yaw` degrees about (0, 0, 20) of the game world."""
    c, s = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
    swing = lambda v: (v[0] * c + v[2] * s, v[1], -v[0] * s + v[2] * c)
    origin = swing((0, 0, -21.5))
    origin = (origin[0], origin[1], origin[2] + 20 - 15)     # the board stands at (0, 0, 15) ...
    ct, st_ = math.cos(math.radians(50)), math.sin(math.radians(50))     # ... tilted -50 degrees about x
    tilt = lambda v: (v[0], v[1] * ct - v[2] * st_, v[1] * st_ + v[2] * ct)
    o, d = tilt(origin), tilt(swing((sx, sy, 1)))
    return (o[0], o[2], o[1]), (d[0], d[2], d[1])            # Unity's (x, up, depth) as Blender axes


def uv(px, py):
    return ((px + PAD_X) / PLATE_W, 1 - (py + PAD_Y) / PLATE_H)


def grid(hit, row0, row1, rows):
    """A screen-aligned grid of the plate between two rows, carried onto a plane."""
    xs = [-PAD_X + (REF_W + 2 * PAD_X) * i / COLS for i in range(COLS + 1)]
    ys = [row0 + (row1 - row0) * j / rows for j in range(rows + 1)]
    verts = [hit(x, y) for y in ys for x in xs]
    uvs = [uv(x, y) for y in ys for x in xs]
    n = COLS + 1
    faces = [(j * n + i, (j + 1) * n + i, (j + 1) * n + i + 1, j * n + i + 1) for j in range(rows) for i in range(COLS)]
    return verts, uvs, faces


def parts():
    """name -> (vertices, uvs, quads); quads wind counter-clockwise seen from the camera."""
    return {
        "Floor": grid(floor_hit, BACK_ROW, REF_H + PAD_Y, FLOOR_ROWS),
        "Backdrop": grid(wall_hit, -PAD_Y, BACK_ROW, WALL_ROWS),
    }
