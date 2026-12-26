"""The board as the game gets it: Unity axes (x, up, depth) and clockwise front faces."""
import math
import unittest

import atlas
import export
import props
import stage
from stage import layout


def to_blender(v):
    return (v[0], v[2], v[1])


FLAT = ("Floor", "Backdrop")


class Export(unittest.TestCase):
    def test_every_part_has_its_texture(self):
        parts = export.board()["parts"]
        self.assertEqual([p["name"] for p in parts], list(FLAT) + [p.name for p in props.PROPS])
        self.assertEqual([p["texture"] for p in parts], ["clean"] * 2 + ["props"] * len(props.PROPS))

    def test_board_stays_in_budget(self):
        self.assertLess(sum(len(p["triangles"]) // 3 for p in export.board()["parts"]), 5000)

    def test_props_are_wound_clockwise_and_sample_their_own_cut_out(self):
        for part, prop in zip(export.board()["parts"][2:], props.PROPS):
            t = part["triangles"]
            for i in range(0, len(t), 3):
                a, b, c = (layout.project(to_blender(part["vertices"][k]), 1672, 941) for k in t[i:i + 3])
                self.assertGreater((b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]), 0, prop.name)
            for got, pixel in zip(part["uvs"], props.mesh(prop)[1]):
                for a, b in zip(got, atlas.uv(prop, *pixel)):
                    self.assertAlmostEqual(a, b, places=5)

    def test_vertices_are_the_stage_with_y_and_z_swapped(self):
        for part in export.board()["parts"][:2]:
            want = stage.parts()[part["name"]][0]
            self.assertGreaterEqual(len(part["vertices"]), len(want))   # the grid first, then the skirt
            for got, w in zip(part["vertices"], want):
                for a, b in zip(to_blender(got), w):
                    self.assertAlmostEqual(a, b, places=4)

    def test_both_parts_keep_their_uvs(self):
        parts = {p["name"]: p for p in export.board()["parts"][:2]}
        self.assertEqual(sorted(parts), ["Backdrop", "Floor"])
        for name, part in parts.items():
            for got, want in zip(part["uvs"], stage.parts()[name][1]):
                self.assertAlmostEqual(got[0], want[0], places=5)
                self.assertAlmostEqual(got[1], want[1], places=5)

    def test_every_triangle_is_clockwise_on_screen(self):  # Unity's front face
        for part in export.board()["parts"][:2]:
            t = part["triangles"]
            rows = len(stage.parts()[part["name"]][0]) // (stage.COLS + 1) - 1
            self.assertEqual(len(t), 6 * (stage.COLS + 2) * (rows + 1))      # grid + one ring on three sides
            for i in range(0, len(t), 3):
                a, b, c = (layout.project(to_blender(part["vertices"][k]), 1672, 941) for k in t[i:i + 3])
                area = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
                self.assertGreater(area, 0)  # pixel y points down



def seen(yaw, width, height, sx, sy):
    """What the battle camera sees at screen point (sx, sy) in -1..1: a point of the board, in Blender axes.
    The battle swings the camera `yaw` degrees each turn; narrower screens than 16:9 keep its width."""
    tan_v = math.tan(math.radians(layout.VFOV_DEG) / 2)
    tan_h = tan_v * max(width / height, 16 / 9)
    if width / height < 16 / 9:
        tan_v = tan_h * height / width
    o, d = stage.swung_ray(yaw, sx * tan_h, sy * tan_v)
    t = (layout.GROUND_Z - o[2]) / d[2]
    if o[1] + t * d[1] > stage.back_y():
        t = (stage.back_y() - o[1]) / d[1]
    return tuple(o[i] + t * d[i] for i in range(3))


class Edges(unittest.TestCase):
    def test_no_screen_sees_past_the_board_while_the_camera_swings(self):
        low, high = {}, {}
        for part in export.board()["parts"]:
            points = [layout.project(to_blender(v), stage.REF_W, stage.REF_H) for v in part["vertices"]]
            low[part["name"]] = (min(p[0] for p in points), min(p[1] for p in points))
            high[part["name"]] = (max(p[0] for p in points), max(p[1] for p in points))
        steps = [i / 50 - 1 for i in range(101)]
        border = [(s, e) for s in steps for e in (-1, 1)] + [(e, s) for s in steps for e in (-1, 1)]
        for width, height in ((16, 9), (20, 9), (21, 9), (4, 3)):
            for yaw in (-5, 0, 5):
                for sx, sy in border:
                    p = seen(yaw, width, height, sx, sy)
                    x, y = layout.project(p, stage.REF_W, stage.REF_H)
                    name = "Backdrop" if abs(p[1] - stage.back_y()) < 1e-6 else "Floor"
                    inside = low[name][0] - 0.5 <= x <= high[name][0] + 0.5 and y <= high["Floor"][1] + 0.5 \
                        and y >= low["Backdrop"][1] - 0.5
                    self.assertTrue(inside, f"{width}:{height} yaw {yaw} at {sx},{sy}: plate pixel {x:.0f},{y:.0f}")


if __name__ == "__main__":
    unittest.main()
