"""Cuts the plate into the board's two pictures.

    clean.png   the plate with every prop filled in: the snow floor and the curtain
    props.png   one cut-out per prop (atlas.py says where), see-through outside its outline

    python textures.py
"""
import os

import cv2
import numpy as np
from PIL import Image, ImageDraw

import atlas
import plate
import props
from stage import PAD_X, PAD_Y, REF_H, REF_W

HERE = os.path.dirname(os.path.abspath(__file__))
GROW = 3        # pixels the fill reaches past an outline, over the painted edge
RADIUS = 8
SPILL = 2       # pixels each tile carries on into the gap round it (atlas.GAP is twice this)


def raster(outline, size, left, top):
    """A (width, height) mask of the outline, for a picture whose corner is at reference pixel (left, top)."""
    im = Image.new("L", size, 0)
    ImageDraw.Draw(im).polygon([(x - left, y - top) for x, y in outline], fill=255)
    return np.asarray(im).copy()


def grown(mask):
    return cv2.dilate(mask, np.ones((2 * GROW + 1, 2 * GROW + 1), np.uint8))


def fill(picture, holes):
    return cv2.inpaint(picture, holes, RADIUS, cv2.INPAINT_TELEA)


def clean():
    picture = np.asarray(plate.make()).copy()
    size = (picture.shape[1], picture.shape[0])
    holes = np.zeros(picture.shape[:2], np.uint8)
    beams = holes.copy()
    for prop in props.PROPS:
        mask = raster(prop.outline, size, -PAD_X, -PAD_Y)
        holes |= mask
        if prop.kind == "beam":
            beams |= mask
    holes, beams = grown(holes), grown(beams)
    # past the props' mirrored halves (props.EDGE) only the rim goes on: the rest stays the plate's surroundings
    far = np.s_[:, :PAD_X - props.EDGE], np.s_[:, PAD_X + REF_W + props.EDGE:]
    for side in far:
        holes[side] = beams[side]
    inside = np.s_[PAD_Y:PAD_Y + REF_H, PAD_X:PAD_X + REF_W]
    painting = fill(picture[inside].copy(), holes[inside].copy())       # from the painting alone, not its mirror
    picture = fill(picture, holes)
    picture[inside] = painting
    return Image.fromarray(picture)


def sheet():
    picture = np.asarray(plate.make())
    (width, height), places = atlas.layout()
    out = np.zeros((height, width, 4), np.uint8)
    for i, prop in enumerate(props.PROPS):
        left, top, w, h = atlas.tile(prop)
        own = raster(prop.outline, (w, h), left, top)
        seen = own.copy()
        for later in props.PROPS[i + 1:]:
            seen[grown(raster(later.outline, (w, h), left, top)) > 0] = 0       # its painted edge too
        crop = picture[top + PAD_Y:top + PAD_Y + h, left + PAD_X:left + PAD_X + w].copy()
        x, y = places[prop.name]
        # everything that is not this prop's own visible paint is filled from it: what a nearer prop covers, and
        # the see-through texels, whose colour would otherwise fringe the edge when filtered or compressed
        cut_out = np.dstack((fill(crop, np.where(seen > 0, 0, 255).astype(np.uint8)), own))
        wide = np.pad(cut_out, ((SPILL, SPILL), (SPILL, SPILL), (0, 0)), mode="edge")
        y0, x0 = max(y - SPILL, 0), max(x - SPILL, 0)
        y1, x1 = min(y + h + SPILL, height), min(x + w + SPILL, width)
        out[y0:y1, x0:x1] = wide[y0 - y + SPILL:y1 - y + SPILL, x0 - x + SPILL:x1 - x + SPILL]
    return Image.fromarray(out)     # four channels: RGBA


if __name__ == "__main__":
    clean().save(os.path.join(HERE, "clean.png"))
    sheet().save(os.path.join(HERE, "props.png"))
    print("wrote clean.png and props.png")
