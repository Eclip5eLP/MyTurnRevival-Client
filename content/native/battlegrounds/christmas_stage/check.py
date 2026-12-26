"""Renders christmas_stage.blend from the battle camera and checks it against the plate.

    blender --background christmas_stage.blend --python-exit-code 1 --python check.py

At rest, 16:9 must reproduce the painting. 16:9, 21:9 phones and 4:3 tablets (the game keeps the 16:9 width there,
see PerspectiveResolutionAdapt.cs) must never see past the board, also while the camera swings. The renders are kept
in build/work/stage3d to look at.
"""
import math
import os
import sys

import bpy
import mathutils
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import stage  # noqa: E402
from stage import layout  # noqa: E402

OUT = os.path.abspath(os.path.join(HERE, "..", "..", "..", "..", "build", "work", "stage3d"))
VOID = (1.0, 0.0, 1.0)
SCREENS = (("16x9", 1672, 941), ("21x9", 2100, 900), ("4x3", 1200, 900))
failures = []


def place_camera(cam, yaw):
    origin, forward = (mathutils.Vector(v) for v in stage.swung_ray(yaw, 0, 0))
    right = mathutils.Vector(stage.swung_ray(yaw, 1, 0)[1]) - forward
    up = mathutils.Vector(stage.swung_ray(yaw, 0, 1)[1]) - forward
    matrix = mathutils.Matrix((right, up, -forward)).transposed().to_4x4()
    matrix.translation = origin
    cam.matrix_world = matrix


def render(name, w, h, yaw):
    scene = bpy.context.scene
    cam = scene.camera.data
    scene.render.resolution_x, scene.render.resolution_y = w, h
    scene.render.resolution_percentage = 100
    tan_v = math.tan(math.radians(layout.VFOV_DEG) / 2)
    if w / h >= 16 / 9 - 0.01:
        cam.sensor_fit, cam.angle_y = "VERTICAL", math.radians(layout.VFOV_DEG)
    else:  # keep the 16:9 width, like the game does on narrower screens
        cam.sensor_fit, cam.angle_x = "HORIZONTAL", 2 * math.atan(tan_v * 16 / 9)
    place_camera(scene.camera, yaw)
    path = os.path.join(OUT, f"{name}_yaw{yaw:+d}.png")
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    img = bpy.data.images.load(path)
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)[::-1, :, :3]
    bpy.data.images.remove(img)
    return px


def against_the_painting(got):
    plate = bpy.data.images.load(os.path.join(HERE, "plate.png"))
    pw, ph = plate.size
    want = np.array(plate.pixels[:], dtype=np.float32).reshape(ph, pw, 4)[::-1, :, :3]
    want = want[stage.PAD_Y:stage.PAD_Y + stage.REF_H, stage.PAD_X:stage.PAD_X + stage.REF_W]
    off = np.abs(got - want)
    mean = off.mean() * 255
    bad = (off.mean(axis=2) * 255 > 40).mean()
    print(f"16:9 render differs from the painting by {mean:.2f} levels on average, {bad * 100:.2f}% of pixels badly")
    np.save(os.path.join(OUT, "difference.npy"), (off.mean(axis=2) * 255).astype(np.uint8))
    if mean > 4:
        failures.append(f"16:9 render is not the painting ({mean:.1f} levels)")
    if bad > 0.005:
        failures.append(f"16:9 render has {bad * 100:.2f}% of its pixels far from the painting")


def main():
    os.makedirs(OUT, exist_ok=True)
    bpy.context.scene.world.color = VOID
    for name, w, h in SCREENS:
        for yaw in (-5, 0, 5):
            px = render(name, w, h, yaw)
            void = (np.abs(px - VOID).sum(axis=2) < 0.05).mean()
            print(f"{name} yaw {yaw:+d}: {void * 100:.3f}% void")
            if void > 0:
                failures.append(f"{name} yaw {yaw:+d} sees past the board ({void * 100:.3f}%)")
            if name == "16x9" and yaw == 0:
                against_the_painting(px)
    for f in failures:
        print("FAIL:", f)
    print(f"check: {len(failures)} failure(s)")
    if failures:
        sys.exit(1)


main()
