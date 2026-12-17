"""Framing of the game's battle view, in Blender axes (Z up). No bpy: testable with plain Python."""
import math

CAM_LOC = (0.0, -10.61, 12.64)
CAM_ROT_X_DEG = 40.0
# Measured in a running battle: the game tilts the battleground to (0, 0, 15) / -50 deg in front of a level 33 deg camera,
# which in the battleground's own space is the camera above.
VFOV_DEG = 33.0
# game UI over a 16:9 screen, as fractions of its height from the top
UI_TOP = 107 / 1080       # the top bar ends
BARS_BOTTOM = 650 / 1080  # the heroes' health bars end
UI_BOTTOM = 800 / 1080    # the hand of cards starts

GROUND_Z = 1.2
CLEAR_X = (-6.55, 7.25)       # where the sprites stand and lean back
CLEAR_Y = (-2.2, 1.6)        # the sprites lean back no further than y = 0.3

HERO_X = (-5.8, -4.0, -2.3, -0.6, 1.9, 3.5, 5.0, 6.5)
HERO_FEET = tuple((x, -1.5, GROUND_Z) for x in HERO_X)
HERO_SIZE = (1.45, 2.3)         # width, height of a hero sprite
HERO_UP = (0.0, 0.766, 0.643)   # game-world "up": sprites face the camera


def project(point, width, height):
    """Pixel position (origin top left) of a point seen by the game camera."""
    pitch = math.radians(CAM_ROT_X_DEG)
    dx, dy, dz = (p - c for p, c in zip(point, CAM_LOC))
    depth = dy * math.sin(pitch) - dz * math.cos(pitch)
    up = dy * math.cos(pitch) + dz * math.sin(pitch)
    tan_v = math.tan(math.radians(VFOV_DEG) / 2)
    tan_h = tan_v * width / height
    return (width / 2 * (1 + dx / depth / tan_h), height / 2 * (1 - up / depth / tan_v))


def hero_box(i, width, height):
    """Screen rectangle (x0, y0, x1, y1) covered by hero sprite i."""
    fx, fy, fz = HERO_FEET[i]
    w, h = HERO_SIZE
    pts = [project((fx + sx * w / 2, fy + t * h * HERO_UP[1], fz + t * h * HERO_UP[2]), width, height)
           for sx in (-1, 1) for t in (0, 1)]
    xs, ys = zip(*pts)
    return (min(xs), min(ys), max(xs), max(ys))
