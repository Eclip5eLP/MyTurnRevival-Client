"""Where each prop's cut-out sits in props.png. No bpy, no cv2."""
import math
from functools import lru_cache

import props

WIDTH = 2048
GAP = 4


@lru_cache(maxsize=None)
def tile(prop):
    """(left, top, width, height) of the painting that the prop's mesh samples, in reference pixels."""
    xs, ys = zip(*props.mesh(prop)[1])
    left, top = math.floor(min(xs)), math.floor(min(ys))
    return left, top, math.ceil(max(xs)) - left, math.ceil(max(ys)) - top


@lru_cache(maxsize=None)
def layout():
    """((width, height), {name: (x, y)}): the tiles in shelves, tallest first."""
    places, x, y, shelf = {}, 0, 0, 0
    for prop in sorted(props.PROPS, key=lambda p: (-tile(p)[3], p.name)):
        w, h = tile(prop)[2:]
        if x + w > WIDTH:
            x, y, shelf = 0, y + shelf + GAP, 0
        places[prop.name] = (x, y)
        x, shelf = x + w + GAP, max(shelf, h)
    for height in (1024, 2048):
        if y + shelf <= height:
            return (WIDTH, height), places
    raise ValueError(f"the cut-outs need {y + shelf} rows")


def uv(prop, px, py):
    """Atlas coordinates (v up) of reference pixel (px, py) in this prop's cut-out."""
    (width, height), places = layout()
    left, top = tile(prop)[:2]
    x, y = places[prop.name]
    return (x + px - left) / width, 1 - (y + py - top) / height
