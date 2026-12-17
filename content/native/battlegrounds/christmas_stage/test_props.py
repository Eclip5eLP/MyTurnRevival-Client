"""The board's props: meshes placed along the battle camera's rays.

    python -m unittest test_props
"""
import math
import unittest

import props
import stage
from stage import layout


def inside(point, outline):
    x, y = point
    hit = False
    for (ax, ay), (bx, by) in zip(outline, outline[1:] + outline[:1]):
        if (ay > y) != (by > y) and x < ax + (bx - ax) * (y - ay) / (by - ay):
            hit = not hit
    return hit


def samples(outline, step=4):
    xs, ys = zip(*outline)
    x0, y0 = min(xs) + 1.3, min(ys) + 1.7        # off the grid lines
    for j in range(int((max(ys) - y0) / step) + 1):
        for i in range(int((max(xs) - x0) / step) + 1):
            point = (x0 + i * step, y0 + j * step)
            if inside(point, outline):
                yield point


def screen_triangles(prop):
    """(screen corners, board corners) of every triangle."""
    verts, pixels, tris = props.mesh(prop)
    return [([pixels[k] for k in t], [verts[k] for k in t]) for t in tris]


def cross(a, b):
    return a[0] * b[1] - a[1] * b[0]


def depth_at(triangles, point):
    """y of the board where the battle camera looks through `point`, or None where the mesh is not."""
    px, py = point
    o, d = stage.ray(px, py)
    for (a, b, c), (va, vb, vc) in triangles:
        area = cross((b[0] - a[0], b[1] - a[1]), (c[0] - a[0], c[1] - a[1]))
        u = cross((b[0] - px, b[1] - py), (c[0] - px, c[1] - py)) / area
        v = cross((c[0] - px, c[1] - py), (a[0] - px, a[1] - py)) / area
        if min(u, v, 1 - u - v) < -1e-9:
            continue
        e1, e2 = [q - p for p, q in zip(va, vb)], [q - p for p, q in zip(va, vc)]
        n = (e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0])
        t = sum(k * (p - q) for k, p, q in zip(n, va, o)) / sum(k * q for k, q in zip(n, d))
        return o[1] + t * d[1]
    return None


class Props(unittest.TestCase):
    def test_a_prop_cut_by_the_paintings_edge_carries_on_past_it(self):
        # on 21:9 the screen shows past the painting's sides: a prop must not stop dead there
        for p in props.PROPS:
            x0, _, x1, _ = props.bounds(p.outline)
            self.assertFalse(x0 == 0 or x1 == stage.REF_W, p.name)

    def test_every_prop_in_the_spec_is_there(self):
        names = [p.name for p in props.PROPS]
        self.assertEqual(len(names), len(set(names)))
        for want in ("snowman", "reindeer", "tree", "present_", "lantern", "fence_", "right_post", "pillar_l",
                     "pillar_r", "garland", "rim_", "knob_", "mound_", "pine_"):
            self.assertTrue(any(n.startswith(want) for n in names), want)

    def test_texture_stays_put_on_every_triangle(self):
        for p in props.PROPS:
            for corners, verts in screen_triangles(p):
                centre = [sum(v[i] for v in verts) / 3 for i in range(3)]
                seen = layout.project(centre, stage.REF_W, stage.REF_H)
                want = [sum(c[i] for c in corners) / 3 for i in range(2)]
                self.assertLess(math.dist(seen, want), 1.5, p.name)

    def test_triangles_face_the_camera(self):
        for p in props.PROPS:
            for _, verts in screen_triangles(p):
                a, b, c = (layout.project(v, stage.REF_W, stage.REF_H) for v in verts)
                self.assertLess(cross((b[0] - a[0], b[1] - a[1]), (c[0] - a[0], c[1] - a[1])), 0, p.name)

    def test_the_mesh_covers_its_whole_outline(self):
        for p in props.PROPS:
            triangles = screen_triangles(p)
            for point in samples(p.outline, 8):
                self.assertIsNotNone(depth_at(triangles, point), (p.name, point))

    def test_nothing_sinks_below_the_floor_or_behind_the_wall(self):
        for p in props.PROPS:
            verts, pixels, _ = props.mesh(p)
            for v, pixel in zip(verts, pixels):
                if inside(pixel, p.outline):
                    self.assertGreaterEqual(v[2], layout.GROUND_Z - 0.01, (p.name, pixel))
                    self.assertLessEqual(v[1], stage.back_y() + 0.001, (p.name, pixel))

    def test_no_prop_covers_a_hero(self):
        boxes = [layout.hero_box(i, stage.REF_W, stage.REF_H) for i in range(8)]
        for p in props.PROPS:
            verts, pixels, _ = props.mesh(p)
            for v, (x, y) in zip(verts, pixels):
                height = v[2] - layout.GROUND_Z
                if not inside((x, y), p.outline) or height <= 0.02:
                    continue
                if any(a <= x <= c and b <= y <= d for a, b, c, d in boxes):
                    in_front_of_sprite_plane = -0.643 * (v[1] + 1.5) + 0.766 * height
                    self.assertTrue(v[1] >= 0.3 or in_front_of_sprite_plane < 0, (p.name, round(x), round(y)))

    def test_the_painted_antlers_are_inside_the_reindeer(self):
        reindeer = next(p for p in props.PROPS if p.name == "reindeer")
        for tip in ((1400, 196), (1389, 204), (1408, 207), (1409, 214), (1431, 214), (1450, 201), (1461, 214)):
            self.assertTrue(inside(tip, reindeer.outline), tip)

    def test_what_sits_on_something_is_at_its_depth(self):
        # a prop far in front of its support slides off it when the camera swings, and shows the filled-in paint
        by_name = {p.name: p for p in props.PROPS}
        rims = ("rim_front_l", "rim_front_r", "rim_back_l", "rim_back_r")
        pairs = [("lantern", "fence_mid")] + [(f"knob_{i}", rim) for i in range(1, 6) for rim in rims]
        for top, base in pairs:
            a, b = screen_triangles(by_name[top]), screen_triangles(by_name[base])
            foot = max(y for _, y in by_name[top].outline)
            for point in samples(by_name[top].outline):
                if point[1] < foot - 12:                        # where it meets its support
                    continue
                near, far = depth_at(a, point), depth_at(b, point)
                if near is not None and far is not None and inside(point, by_name[base].outline):
                    self.assertLess(far - near, 0.3, (top, base, point))

    def test_the_nearer_prop_covers_the_farther_one(self):
        meshes = [screen_triangles(p) for p in props.PROPS]
        for j, near in enumerate(props.PROPS):
            for i, far in enumerate(props.PROPS[:j]):
                for point in samples(near.outline):
                    if not inside(point, far.outline):
                        continue
                    a, b = depth_at(meshes[j], point), depth_at(meshes[i], point)
                    if a is not None and b is not None:
                        self.assertLessEqual(a, b + 0.01, f"{near.name} is behind {far.name} at {point}")


if __name__ == "__main__":
    unittest.main()
