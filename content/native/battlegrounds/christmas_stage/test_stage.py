"""The board's shapes: the plate seen from the game camera, laid on a snow floor and a curtain wall."""
import math
import unittest

import stage
from stage import layout


class Stage(unittest.TestCase):
    def test_unproject_is_the_inverse_of_the_game_camera(self):
        for px, py in ((0, 0), (836, 470), (1672, 941), (-280, 1111), (1952, -170)):
            for plane in (stage.floor_hit, stage.wall_hit):
                p = plane(px, py)
                x, y = layout.project(p, stage.REF_W, stage.REF_H)
                self.assertAlmostEqual(x, px, places=3)
                self.assertAlmostEqual(y, py, places=3)

    def test_the_swung_camera_at_rest_is_the_battle_camera(self):
        tan_v = math.tan(math.radians(layout.VFOV_DEG) / 2)
        for sx, sy in ((0, 0), (1, 1), (-1, -1), (0.3, -0.7)):
            o, d = stage.swung_ray(0, sx * tan_v * 16 / 9, sy * tan_v)
            want_o, want_d = stage.ray((sx + 1) / 2 * stage.REF_W, (1 - sy) / 2 * stage.REF_H)
            for got, want in zip(o + d, want_o + want_d):
                self.assertAlmostEqual(got, want, delta=0.01)

    def test_floor_is_where_heroes_stand_and_wall_is_behind_them(self):
        parts = stage.parts()
        floor = parts["Floor"][0]
        wall = parts["Backdrop"][0]
        self.assertTrue(all(abs(v[2] - layout.GROUND_Z) < 1e-6 for v in floor))
        self.assertTrue(all(abs(v[1] - stage.back_y()) < 1e-6 for v in wall))
        tops = [f[1] + layout.HERO_SIZE[1] * layout.HERO_UP[1] for f in layout.HERO_FEET]
        self.assertGreater(stage.back_y(), max(tops) + 0.5)

    def test_heroes_stand_on_the_painted_snow(self):
        for f in layout.HERO_FEET:
            x, y = layout.project(f, stage.REF_W, stage.REF_H)
            self.assertTrue(stage.BACK_ROW < y < 660, y)  # between the curtain and the front beam

    def test_uvs_cover_the_whole_plate(self):
        uvs = [uv for verts, uvs, faces in stage.parts().values() for uv in uvs]
        us, vs = zip(*uvs)
        self.assertAlmostEqual(min(us), 0.0)
        self.assertAlmostEqual(max(us), 1.0)
        self.assertAlmostEqual(min(vs), 0.0)
        self.assertAlmostEqual(max(vs), 1.0)

    def test_uv_at_a_vertex_is_where_the_camera_sees_it(self):
        for verts, uvs, faces in stage.parts().values():
            for v, (u, t) in list(zip(verts, uvs))[::37]:
                x, y = layout.project(v, stage.REF_W, stage.REF_H)
                self.assertAlmostEqual(u, (x + stage.PAD_X) / stage.PLATE_W, places=4)
                self.assertAlmostEqual(t, 1 - (y + stage.PAD_Y) / stage.PLATE_H, places=4)


if __name__ == "__main__":
    unittest.main()
