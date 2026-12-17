"""The plate: the board painting (reference.png) with its edges carried on for wider and taller screens.

    python -m unittest test_plate
"""
import os
import unittest

import numpy as np
from PIL import Image

import plate
from stage import PAD_X, PAD_Y, REF_H, REF_W

HERE = os.path.dirname(os.path.abspath(__file__))


def leaves(px):
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    return (g > r + 8) & (g > b + 8)


def is_wood(px):
    r, g, b = px[..., 0], px[..., 1], px[..., 2]
    return (r > b + 30) & (g > 0.52 * r)          # brown, lit or shaded; the curtain's red is far less green


class Plate(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.ref = np.asarray(Image.open(os.path.join(HERE, "reference.png")).convert("RGB")).astype(int)
        cls.img = np.asarray(plate.make()).astype(int)

    def core(self):
        return self.img[PAD_Y:PAD_Y + REF_H, PAD_X:PAD_X + REF_W]

    def test_plate_is_the_painting_padded_on_every_side(self):
        self.assertEqual(self.img.shape, (REF_H + 2 * PAD_Y, REF_W + 2 * PAD_X, 3))

    def test_painting_is_kept_exactly(self):
        self.assertEqual(int(np.abs(self.core() - self.ref).max()), 0)

    def test_no_hard_seam_where_the_painting_ends(self):
        rows, cols = slice(PAD_Y, PAD_Y + REF_H), slice(PAD_X, PAD_X + REF_W)
        steps = [
            np.abs(self.img[rows, PAD_X - 1] - self.img[rows, PAD_X]).mean(),
            np.abs(self.img[rows, PAD_X + REF_W] - self.img[rows, PAD_X + REF_W - 1]).mean(),
            np.abs(self.img[PAD_Y + REF_H, cols] - self.img[PAD_Y + REF_H - 1, cols]).mean(),
        ]
        for s in steps:
            self.assertLess(s, 6, steps)
        # between the pillars the top edge is hidden under the header beam; outside them it must be soft
        outer = np.r_[0:PAD_X + 150, PAD_X + 1580:REF_W + 2 * PAD_X]
        self.assertLess(np.abs(self.img[PAD_Y - 1, outer] - self.img[PAD_Y, outer]).mean(), 6)

    def test_snowman_and_reindeer_are_not_mirrored_into_the_padding(self):
        # the reflection only mirrors a thin band at each edge, so nothing from inside the painting repeats
        # (above the beam there is only wood and cloth: any white is a copied snowman or reindeer's muzzle)
        for x0, x1 in ((PAD_X + 200, PAD_X + 320), (PAD_X + 1360, PAD_X + 1520)):  # inside the pillars
            pad = self.img[0:PAD_Y - 40, x0:x1]
            grey = (pad.max(axis=2) - pad.min(axis=2) < 45) & (pad.mean(axis=2) > 120)   # snow white, even shaded
            self.assertLess(grey.mean(), 0.001, x0)

    def test_curtain_carries_on_above_the_garland(self):
        # above the beam: red curtain cloth, not a reflection of the garland and its bows
        above = self.img[10:PAD_Y - 40, PAD_X + 420:PAD_X + 1330]
        r, g, b = above[..., 0], above[..., 1], above[..., 2]
        self.assertGreater(((r > g + 35) & (r > b + 30)).mean(), 0.85)
        self.assertLess(leaves(above).mean(), 0.003)

    def test_curtain_above_has_folds_not_a_blur(self):
        above = self.img[20:PAD_Y - 40, PAD_X + 420:PAD_X + 1330].mean(axis=2)
        below = self.ref[150:240, 420:1330].mean(axis=2)
        detail = lambda a: np.abs(np.diff(a, axis=1)).mean()
        self.assertGreater(detail(above), 0.6 * detail(below))

    def test_pillars_carry_on_up_their_slant(self):
        for (x0, s0), (x1, s1) in (plate.PILLAR_L, plate.PILLAR_R):
            y = -100
            mid = int(PAD_X + ((x0 + s0 * y) + (x1 + s1 * y)) / 2)
            wood = self.img[PAD_Y + y, mid - 8:mid + 8]
            self.assertGreater(is_wood(wood).mean(), 0.8, (x0, wood.mean(axis=0)))

    def test_header_beam_joins_the_pillars(self):
        y0, y1 = plate.BEAM
        beam = self.img[PAD_Y + (y0 + y1) // 2, PAD_X + 400:PAD_X + 1350]
        self.assertGreater(is_wood(beam).mean(), 0.9)


if __name__ == "__main__":
    unittest.main()
