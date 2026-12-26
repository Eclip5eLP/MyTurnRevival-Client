"""The board's two pictures: clean.png (the plate with the props filled in) and props.png (one cut-out each).

    python -m unittest test_textures
"""
import unittest

import cv2
import numpy as np
from PIL import Image, ImageDraw

import atlas
import plate
import props
import textures
from stage import PAD_X, PAD_Y, REF_H, REF_W


def mask(outline, size, left, top, grow=0):
    """The outline rasterized into a (width, height) picture whose corner is at (left, top)."""
    im = Image.new("L", size, 0)
    ImageDraw.Draw(im).polygon([(x - left, y - top) for x, y in outline], fill=255)
    out = np.asarray(im)
    if grow:
        out = cv2.dilate(out, np.ones((2 * grow + 1, 2 * grow + 1), np.uint8))
    return out > 0


class Textures(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.plate = np.asarray(plate.make()).astype(int)
        cls.clean = np.asarray(textures.clean()).astype(int)
        cls.sheet = np.asarray(textures.sheet()).astype(int)

    def tiles(self):
        (width, height), places = atlas.layout()
        for i, p in enumerate(props.PROPS):
            px0, py0, w, h = atlas.tile(p)
            x, y = places[p.name]
            own = mask(p.outline, (w, h), px0, py0)
            covered = np.zeros_like(own)
            for later in props.PROPS[i + 1:]:
                covered |= mask(later.outline, (w, h), px0, py0, grow=3)     # its painted edge too
            source = self.plate[py0 + PAD_Y:py0 + PAD_Y + h, px0 + PAD_X:px0 + PAD_X + w]
            yield p, self.sheet[y:y + h, x:x + w], source, own, covered

    def test_a_prop_cut_by_the_edge_leaves_no_mirror_half_behind(self):
        cut = np.zeros((REF_H, REF_W), bool)
        for p in props.PROPS:
            x0, _, x1, _ = props.bounds(p.outline)
            if p.kind != "beam" and (x0 < 0 or x1 > REF_W):
                cut |= mask(p.outline, (REF_W, REF_H), 0, 0)
        cols = plate.ping_pong(PAD_X, REF_W, 48)
        halves = cut[:, cols]                           # the plate's sides mirror the painting's edges
        halves[:, PAD_X:PAD_X + REF_W] = False
        halves[:, :PAD_X - 48] = halves[:, PAD_X + REF_W + 48:] = False     # further out it is blurred
        self.assertGreater(int(halves.sum()), 1000)
        marked = np.asarray(plate.make()).copy()
        marked[PAD_Y:PAD_Y + REF_H][halves] = (255, 0, 255)
        real, plate.make = plate.make, lambda: Image.fromarray(marked)
        try:
            out = np.asarray(textures.clean()).astype(int)
        finally:
            plate.make = real
        left = (out[..., 0] > 200) & (out[..., 1] < 60) & (out[..., 2] > 200)
        self.assertEqual(int(left.sum()), 0)

    def test_tiles_fit_and_do_not_overlap(self):
        (width, height), places = atlas.layout()
        self.assertEqual(width, 2048)
        self.assertIn(height, (1024, 2048))
        boxes = [(*places[p.name], *atlas.tile(p)[2:]) for p in props.PROPS]
        for i, (x, y, w, h) in enumerate(boxes):
            self.assertTrue(x >= 0 and y >= 0 and x + w <= width and y + h <= height, props.PROPS[i].name)
            for x2, y2, w2, h2 in boxes[:i]:
                self.assertTrue(x >= x2 + w2 + 4 or x2 >= x + w + 4 or y >= y2 + h2 + 4 or y2 >= y + h + 4)

    def test_uv_lands_in_the_tile_on_the_same_painted_pixel(self):
        (width, height), places = atlas.layout()
        for p in props.PROPS:
            px0, py0 = atlas.tile(p)[:2]
            x, y = places[p.name]
            for px, py in props.mesh(p)[1]:
                u, v = atlas.uv(p, px, py)
                self.assertAlmostEqual(u * width, x + px - px0, places=3)
                self.assertAlmostEqual((1 - v) * height, y + py - py0, places=3)

    def test_clean_is_the_plate_away_from_the_props(self):
        covered = np.zeros(self.plate.shape[:2], bool)
        size = (self.plate.shape[1], self.plate.shape[0])
        for p in props.PROPS:
            covered |= mask(p.outline, size, -PAD_X, -PAD_Y, grow=3)
        self.assertEqual(self.clean.shape, self.plate.shape)
        np.testing.assert_array_equal(self.clean[~covered], self.plate[~covered])

    def test_clean_has_the_props_filled_in(self):
        changed = np.abs(self.clean - self.plate).sum(axis=2) > 30
        size = (self.plate.shape[1], self.plate.shape[0])
        snowman = next(p for p in props.PROPS if p.name == "snowman")
        self.assertGreater(changed[mask(snowman.outline, size, -PAD_X, -PAD_Y)].mean(), 0.5)

    def test_tile_shows_the_painting_where_nothing_covers_it(self):
        for p, tile, source, own, covered in self.tiles():
            np.testing.assert_array_equal(tile[..., 3], np.where(own, 255, 0), p.name)
            seen = own & ~covered
            np.testing.assert_array_equal(tile[..., :3][seen], source[seen], p.name)

    def test_tiles_carry_on_into_the_gap(self):
        # sampling a tile's very edge must not pick up its neighbour or nothing: that shows as a line in the board
        (width, height), places = atlas.layout()
        for p in props.PROPS:
            w, h = atlas.tile(p)[2:]
            x, y = places[p.name]
            for step in (1, 2):
                if y - step >= 0:
                    np.testing.assert_array_equal(self.sheet[y - step, x:x + w], self.sheet[y, x:x + w], p.name)
                if y + h - 1 + step < height:
                    np.testing.assert_array_equal(self.sheet[y + h - 1 + step, x:x + w], self.sheet[y + h - 1, x:x + w], p.name)
                if x - step >= 0:
                    np.testing.assert_array_equal(self.sheet[y:y + h, x - step], self.sheet[y:y + h, x], p.name)
                if x + w - 1 + step < width:
                    np.testing.assert_array_equal(self.sheet[y:y + h, x + w - 1 + step], self.sheet[y:y + h, x + w - 1], p.name)

    def test_covered_parts_are_filled_not_copied(self):
        for p, tile, source, own, covered in self.tiles():
            if p.name == "fence_mid":                           # the lantern stands in front of its top
                px0, py0, w, h = atlas.tile(p)
                lantern = next(q for q in props.PROPS if q.name == "lantern")
                hidden = own & mask(lantern.outline, (w, h), px0, py0)
                self.assertGreater(hidden.sum(), 50)
                self.assertGreater(np.abs(tile[..., :3][hidden] - source[hidden]).mean(), 8)


if __name__ == "__main__":
    unittest.main()
