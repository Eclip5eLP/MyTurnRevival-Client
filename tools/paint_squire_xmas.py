"""Paints "Nutcracker Guard", the Christmas skin of Squire (H001), over the hero's own pictures: battle poses and the big portrait.

Reads  the imported project (native/Assets, git-ignored: run the Import first).
Writes content/native/squire_xmas_sheet.png (2x2 poses, 4 px per original pixel / 2) and squire_xmas_portrait.png, which
       make_xmas_skins.py turns into the skin.

Cloth, steel and leather are told apart by colour inside hand-drawn outlines (original pixels), recoloured with their shading kept;
hat, key, stripes and snowflake are drawn new.

    python tools/paint_squire_xmas.py
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageOps

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_char_art as m  # noqa: E402
import make_xmas_fx as fx  # noqa: E402
from paint_canvas import Canvas, ramp, step  # noqa: E402

GREEN = ((20, 38, 42), (44, 98, 74), (92, 150, 104))
WOOL = ((66, 54, 66), (168, 150, 156), (226, 214, 204), (250, 244, 232))
BOOT = ((22, 18, 26), (56, 50, 62), (134, 130, 146))
CRIMSON = ((52, 18, 32), (142, 40, 50), (196, 78, 76))
CANDY = ((70, 24, 40), (168, 46, 54), (222, 96, 88))
GILT = ((112, 72, 50), (196, 146, 86), (246, 222, 160))
FELT = ((34, 28, 42), (66, 58, 76), (112, 104, 124))
SAGE = ((132, 164, 132), (186, 204, 168), (222, 230, 200))
INK = (58, 46, 56)


def layer(size, draw, blur: float) -> np.ndarray:
    im = Image.new("L", size)
    draw(ImageDraw.Draw(im))
    return cv2.GaussianBlur(np.array(im).astype(np.float32) / 255, (0, 0), blur)


def hat(soft: float) -> Image.Image:
    """A felt soldier's hat, seen like the hero's head from the right front. 800x800, 16 px per original pixel; the middle of its lower edge is
    at (400, 560). soft: 0 = two flat tones like the battle sprites, 1 = blended like the portrait."""
    size, k = (800, 800), 3 + 16 * soft
    yy, xx = np.mgrid[0:800, 0:800].astype(np.float32)
    ink = 13
    crown = [(124, 540), (104, 250), (112, 226), (160, 204), (260, 188), (400, 182), (540, 190), (640, 208), (686, 230), (694, 254), (668, 540),
             (560, 588), (400, 606), (240, 590)]
    top = [(112, 236), (200, 202), (400, 184), (600, 202), (688, 238), (600, 262), (400, 276), (200, 262)]
    visor = [(392, 584), (520, 574), (640, 520), (672, 512), (742, 586), (752, 622), (716, 650), (620, 664), (500, 654), (420, 622)]
    rgb, a = np.zeros((800, 800, 3), np.float32), np.zeros((800, 800), np.float32)

    def put(poly, t, stops, line=ink):
        """A piece in three tones (t: brightness picture) with an ink line round it."""
        nonlocal rgb, a
        body = layer(size, lambda d: d.polygon(poly, fill=255), 1.5)
        rim = layer(size, lambda d: (d.polygon(poly, fill=255), d.line([*poly, poly[0], poly[1]], fill=255, width=line * 2, joint="curve")), 1.5)
        for m_, c in ((rim, np.ones_like(rgb) * np.array(INK)), (body, ramp(np.clip(t, 0, 1), stops))):
            rgb = rgb * (1 - m_[..., None]) + c * m_[..., None]
            a = np.maximum(a, m_)

    def tones(*steps):
        """Light from the right front: (edge, brightness) from left to right, edges bent with the hat's round side."""
        x = (xx - 400) / 290 + 0.05 * np.cos((yy - 380) / 200)
        t = np.full_like(xx, steps[0][1])
        for e, v in steps[1:]:
            t += (v - t) * step(x, e - 0.02 - 0.22 * soft, e + 0.02 + 0.22 * soft)
        return t

    feather = [(476, 262), (440, 196), (430, 120), (452, 56), (490, 10), (520, 60), (540, 130), (536, 200), (516, 262)]
    f = 0.62 - 0.4 * step(-(xx - 482 - (yy - 130) * 0.05), -6 - 20 * soft, 6 + 20 * soft)
    f += 0.12 * (np.abs(((yy + np.abs(xx - 486) * 0.9) / 34) % 1 - 0.5) < 0.12) * (yy < 230)
    put(feather, f, CANDY)
    put(crown, tones((-1, 0.2), (-0.42, 0.42), (0.36, 0.66), (0.62, 0.45)), FELT)
    put(top, 0.62 + 0.12 * step(xx, 300, 500), FELT, 5)
    bend = lambda y, x0, x1, dip: [(x, y + dip * (1 - ((x - 400) / 290) ** 2)) for x in np.linspace(x0, x1, 24)]
    gilt = tones((-1, 0.3), (-0.42, 0.55), (0.3, 0.9), (0.62, 0.6))
    for y, x0, x1, dip, w in ((250, 104, 694, 26, 30), (490, 122, 670, 62, 40)):
        put([*bend(y, x0, x1, dip), *bend(y + w, x0, x1, dip)[::-1]], gilt, GILT, 6)
    plate = [(470, 330), (540, 372), (536, 446), (478, 500), (416, 456), (408, 380)]
    put(plate, 0.45 + 0.45 * step(xx - 474 + (yy - 415) * 0.3, -4 - 30 * soft, 4 + 30 * soft), GILT, 8)
    put([(474, 368), (508, 412), (476, 462), (440, 418)], 0.75 - 0.35 * step(yy, 410, 420 + 20 * soft), CANDY, 5)
    put(visor, 0.3 + 0.36 * step(-(yy - 604 + (xx - 580) * 0.12), -6 - 20 * soft, 6 + 20 * soft), FELT)
    return fx.rgba(rgb, a)


def holly() -> Image.Image:
    """Two leaves and three berries. 400x260."""
    im = Image.new("RGBA", (400, 260))
    d = ImageDraw.Draw(im)
    leaf = [(0, 0), (30, -34), (58, -22), (88, -48), (112, -28), (170, -34), (122, 2), (112, 30), (84, 20), (56, 40), (32, 20)]
    for s, lit, dim in ((-1, (76, 134, 90), (44, 92, 68)), (1, (92, 150, 100), (54, 108, 76))):
        pts = [(200 + s * x, 130 + y - 0.2 * x) for x, y in leaf]
        d.polygon(pts, fill=dim)
        d.polygon([pts[0], *pts[1:6]], fill=lit)
    for x, y in ((178, 146), (220, 150), (200, 116)):
        d.ellipse((x - 25, y - 25, x + 25, y + 25), fill=(150, 38, 48))
        d.ellipse((x - 17, y - 23, x + 21, y + 13), fill=(200, 66, 66))
        d.ellipse((x - 4, y - 16, x + 8, y - 6), fill=(244, 200, 186))
    return fx.outlined(im, 10, INK)


def shadow(im: Image.Image) -> Image.Image:
    return fx.rgba(np.zeros((im.height, im.width, 3)), np.array(im.getchannel("A")) / 255.0)


def cloth(c: Canvas, s: dict) -> None:
    """The portrait's cloth, by exact outlines: the strap and the sleeves stay the black leather and wool they are."""
    r, g, bl = (c.src[..., i] for i in range(3))
    lum = cv2.bilateralFilter(c.lum.astype(np.float32), 9, 16, 4)                     # without the blocks of the texture's compression
    tone = lambda lo, hi: np.clip((lum - lo) / (hi - lo), 0, 1)
    keep = c.poly(*s["straps"], soft=0.3) * (1 - step(-c.rb, 1, 8))                 # (the plate is bluish, leather and wool are not)
    plate = c.poly(*s["shield"], soft=0.4) * (1 - keep) * (1 - step(c.rb, 12, 32)) * step(c.lum + 30 * step(-c.rb, 0, 6), 64, 84) * (1 - step(c.sat, 0.4, 0.5))
    edge = cv2.dilate((plate > 0.5).astype(np.float32), np.ones((3, 3))) * c.poly(*s["shield"], soft=0.4)   # half plate, half ink line
    plate = np.maximum(plate, edge * step(c.lum, 80, 92) * (1 - step(c.rb, 30, 44)))
    c.paint(plate, ramp(tone(50, 200), CRIMSON))
    dim = 26 * c.poly(s["neck"], soft=0.4)                                            # the scarf's shadow under the chin is a warmer khaki
    khaki = c.poly(s["scarf"], soft=0.4) * step(g - (r + bl) / 2, 1, 8) * (1 - step(c.rb - dim, 80, 92)) * step(c.lum, 50, 80)
    khaki = np.maximum(khaki, cv2.morphologyEx(khaki, cv2.MORPH_CLOSE, np.ones((9, 9))) * (dim > 13))
    c.paint(khaki, ramp(tone(70, 205), WOOL))
    crest = c.poly(s["crest"], soft=0.3) * step(-c.rb, 6, 18)                         # the eagle: one pale tone on the green, as it was on the blue
    e = step(c.lum, 136, 162)[..., None]
    c.paint(crest, ramp(tone(*s["coat"]), GREEN) * (1 - e) + ramp(np.clip((c.lum - 140) / 75, 0, 1), SAGE) * e)
    s["tunic_mask"] = c.poly(*s["tunic"], soft=0.4) * step(-c.rb, 4, 16) * step(c.sat, 0.2, 0.3)


def trousers(c: Canvas, s: dict) -> None:
    """White cloth with a thin ink line of its own; the line under the fur belongs to it."""
    lum = cv2.bilateralFilter(c.lum.astype(np.float32), 7, 7, 3)
    body = c.poly(*s["pants"], soft=0.35)
    gold = step(c.sat, 0.34, 0.44) * step(c.rb, 38, 52) * step(c.lum, 60, 84)
    c.paint(body * (1 - gold), ramp(np.clip((lum - 34) / 74, 0, 1), WOOL))
    inside = cv2.distanceTransform((c.poly(*s["pants"], soft=0) > 0.5).astype(np.uint8), cv2.DIST_L2, 5)
    rim = body * (1 - step(inside, 1.0, 2.6)) * (1 - gold) * 0.85
    fur = (s["fur_mask"] > 0.35).astype(np.uint8)
    ring = cv2.dilate(fur, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))) - cv2.erode(fur, np.ones((2, 2), np.uint8))
    ring = cv2.GaussianBlur(ring * (1 - step(cv2.GaussianBlur(s["coat_mask"] * (1 - s["fur_mask"]), (0, 0), 1.6), 0.12, 0.3)), (0, 0), 0.7)
    rim = np.maximum(rim, np.clip(ring * 1.2, 0, 0.92) * step(c.a, 60, 160))[..., None]
    c.rgb = c.rgb * (1 - rim) + np.array(INK) * rim


# ---- the figure ------------------------------------------------------------------------------------------------------------------
def dress(c: Canvas, s: dict) -> None:
    xx, yy = c.coords()
    face = c.poly(s["face"])
    if s.get("big"):
        cloth(c, s)
    # sword: candy cane
    blade = c.poly(s["blade"], soft=0.25 * c.soft / c.z) * (1 - c.even(step(c.rb, 15, 35)))
    ax = np.subtract(s["blade_to"], s["blade_from"]).astype(float)
    ax /= np.hypot(*ax)
    along = (xx - s["blade_from"][0]) * ax[0] + (yy - s["blade_from"][1]) * ax[1]
    across = (yy - s["blade_from"][1]) * ax[0] - (xx - s["blade_from"][0]) * ax[1]
    w = s["stripe"]
    red = step(np.abs(((along + 0.7 * across + 0.3 * np.abs(across)) / w) % 1 - 0.5), 0.27, 0.33)[..., None]
    lit = c.tone(*s.get("steel", (70, 226)))
    candy = ramp(lit, CANDY) * red + ramp(lit, WOOL) * (1 - red)
    depth = cv2.distanceTransform((c.poly(s["blade"], soft=0) > 0.5).astype(np.uint8), cv2.DIST_L2, 5) / w   # steel edge, inlay, a dark line between
    c.paint(blade * step(depth, 0.17, 0.2), candy * (1 - 0.35 * (1 - step(depth, 0.21, 0.26)))[..., None])
    c.done = np.maximum(c.done, blade)
    # shield: crimson, on the front a snowflake
    if not s.get("big"):
        c.paint(c.poly(s["shield"], soft=0.25) * c.steel(), ramp(c.tone(50, 200), CRIMSON))
    # scarf: white wool
    sc = 0 if s.get("big") else c.poly(s["scarf"]) * (1 - step(c.rb, *s.get("scarf_rb", (38, 50)))) * (1 - step(-c.rb, 8, 20)) * step(c.lum, 78, 112)
    c.paint(sc, ramp(c.tone(70, 205), WOOL))
    # coat, hem of white fur (the sleeves stay black)
    coat = c.blue() * (1 - face)
    if s.get("big"):
        coat = np.maximum(coat, s["tunic_mask"])
    hem = Image.new("L", c.a.shape[::-1])
    pts = np.array([c.pt(p) for p in s["hem"]])
    t = np.linspace(0, 1, 160)
    seg = np.linspace(0, 1, len(pts))
    hx, hy = np.interp(t, seg, pts[:, 0]), np.interp(t, seg, pts[:, 1])
    hd = ImageDraw.Draw(hem)
    for i, (x, y) in enumerate(zip(hx, hy)):
        r = c.z * s["fur"] * (1 + 0.12 * np.sin(i * 1.9))
        hd.ellipse((x - r, y - r, x + r, y + r), fill=255)
    fur = cv2.GaussianBlur(np.array(hem) / 255.0, (0, 0), 0.3 * c.soft + 0.4)
    line = cv2.dilate(fur.astype(np.float32), np.ones((3, 3)), iterations=max(1, round(c.z * s["fur"] * 0.16))) - fur
    region = step(cv2.GaussianBlur(coat, (0, 0), c.z * 0.4), 0.3, 0.6)
    c.paint(fur * region, ramp(np.clip(c.tone(20, 135) + 0.3, 0, 1), WOOL))
    c.paint(line * region, np.ones_like(c.rgb) * np.array((36, 62, 56)))
    s["fur_mask"], s["coat_mask"] = fur * region, coat
    c.paint(coat, ramp(c.tone(*s.get("coat", (28, 135))), GREEN))
    # legs: black boots, white trousers
    if s.get("big"):
        trousers(c, s)
    legs = c.poly(*s["legs"])
    c.paint(legs * c.steel(), ramp(c.tone(50, 205), BOOT))
    if not s.get("big"):
        c.paint(c.poly(*s["pants"]) * c.grey(), ramp(c.tone(40, 128), WOOL))
    for p in s["cheeks"]:                                                            # painted cheeks
        g = np.exp(-(((xx - p[0]) ** 2 + (yy - p[1]) ** 2) / p[2] ** 2) ** 2) * 0.22 * step(c.rb, 25, 45)
        c.paint(g, np.ones_like(c.rgb) * np.array((236, 84, 84)), claim=False)
    if not s.get("big"):                                                             # ink line round the figure, lost where cloth became white
        inner = cv2.GaussianBlur((c.a > 128).astype(np.float32), (0, 0), 0.8 * c.z)
        c.rgb = c.rgb * (1 - (0.85 * step(1 - inner, 0.2, 0.42))[..., None]) + np.array(INK) * (0.85 * step(1 - inner, 0.2, 0.42))[..., None]
    x, y, wide, ang = s["hat"]
    art = hat(1.0 if s.get("big") else 0.0)
    if s.get("big"):
        art = ImageOps.mirror(art)
    r, turn = np.radians(ang), -1 if s.get("big") else 1                             # u to the hero's front, v up, in hat widths of 1
    dx, dy = (xx - x) / wide, (yy - y) / wide
    u, v = (dx * np.cos(r) + dy * np.sin(r)) * turn, dx * np.sin(r) - dy * np.cos(r)
    at = np.array((x + 0.2 * wide * np.sin(r), y - 0.2 * wide * np.cos(r)))          # (x, y) is the middle of the lower edge
    if not s.get("hat_off"):
        head = step(0.62 - np.abs(u), 0, 0.02) * (1 - c.poly(s["keep"]) if "keep" in s else 1)
        edge = -0.075 * (1 - np.clip(u / 0.42, -1, 1) ** 2)                          # the hat's lower edge
        shade = step(v, edge - 0.17, edge - 0.05) * step(0.5 - np.abs(u), 0, 0.12) * head * step(c.a, 100, 200)
        c.rgb = c.rgb * (1 - np.array((0.34, 0.42, 0.34)) * shade[..., None])         # its shadow on hair and forehead
        c.a = c.a * (1 - step(v, 0.02, 0.05) * head)
    if s.get("big"):
        c.stamp(shadow(art), at + SHADOW, wide, ang, behind=True)
    c.stamp(c.soften(art, wide), at, wide, ang)
    h = np.array((-0.3, 0.05)) * wide                                                # holly behind the ear, over band and hair
    at = (x + turn * h[0] * np.cos(r) + h[1] * np.sin(r), y + turn * h[0] * np.sin(r) - h[1] * np.cos(r))
    c.stamp(c.soften(holly(), wide * 0.36), at, wide * 0.36, ang)


POSES = {
    "Idle": dict(face=[(97, 30), (122, 28), (121, 52), (100, 54), (92, 40)],
                 blade=[(48.5, 122.5), (75, 140), (102, 157.5), (125, 170), (141, 191), (118, 187.5), (95, 171), (41, 136.5)],
                 blade_from=(46, 130), blade_to=(140, 190), stripe=14,
                 shield=[(126, 76), (143, 76), (158, 101), (150, 125), (133, 137), (122, 104)],
                 scarf=[(82, 42), (96, 42), (108, 54), (120, 52), (120, 62), (108, 72), (96, 70), (84, 62)],
                 hem=[(46, 119), (56, 129), (67, 134), (77, 136), (90, 129), (102, 119)], fur=3.0,
                 legs=[[(3, 219), (3, 196), (24, 160), (34, 152), (62, 147), (62, 166), (34, 198), (33, 219)],
                       [(88, 219), (88, 196), (96, 162), (105, 150), (130, 144), (130, 165), (110, 185), (110, 196), (130, 219)]],
                 pants=[[(38, 128), (62, 128), (125, 122), (125, 150), (98, 156), (40, 152)]],
                 cheeks=[(102.5, 44.5, 3.4), (116.5, 45.5, 2.4)], hat=(103.5, 18.5, 45, 9)),
    "Hit": dict(face=[(88, 38), (116, 36), (114, 56), (96, 58), (86, 48)],
                blade=[(50, 105.5), (75, 122), (100, 137), (128, 146), (145, 163.5), (122, 162), (100, 150), (74, 134), (42, 119.5)],
                blade_from=(46, 113), blade_to=(143, 163), stripe=14,
                shield=[(138, 34.5), (153, 38.5), (159, 65), (157, 94.5), (139, 84), (127, 60)],
                scarf=[(78, 40), (88, 40), (96, 54), (110, 52), (118, 62), (104, 68), (92, 69), (80, 62)],
                hem=[(44, 116), (60, 122), (80, 124), (92, 112), (103, 101)], fur=2.8,
                legs=[[(66, 178), (66, 160), (76, 154), (82, 158), (88, 138), (106, 146), (106, 180), (118, 205), (146, 228), (100, 228), (74, 184)],
                      [(96, 140), (98, 128), (112, 122.5), (140, 122), (138, 134), (118, 142)]],
                pants=[[(50, 122), (84, 116), (100, 100), (136, 114), (134, 126), (100, 130), (88, 140), (84, 162), (72, 162)]],
                cheeks=[(98, 50, 3.2)], hat=(60, -10, 45, -34), hat_off=1),
    "Atk": dict(face=[(196, 30), (222, 24), (221, 50), (200, 52), (192, 42)],
                blade=[(92, 75), (99, 86), (60, 111), (25, 139), (0, 145), (14, 123.5), (45, 108)],
                blade_from=(96, 80), blade_to=(2, 144), stripe=14,
                shield=[(236, 46), (248, 65), (246, 90), (236, 111), (226, 82), (228, 56)],
                scarf=[(181, 40), (194, 40), (204, 52), (214, 50), (216, 60), (200, 69), (190, 66), (181, 58)],
                hem=[(135, 113), (145, 120), (160, 124), (176, 122), (190, 117), (206, 109)], fur=3.0,
                legs=[[(68, 198), (68, 176), (100, 156), (118, 144), (130, 144), (156, 150), (156, 170), (120, 174), (100, 186), (100, 198)],
                      [(204, 134), (236, 126), (236, 154), (230, 176), (254, 194), (212, 194), (212, 176), (204, 158)]],
                pants=[[(126, 116), (150, 122), (206, 106), (230, 128), (222, 138), (200, 136), (176, 126), (164, 126), (152, 153), (128, 150)]],
                cheeks=[(203, 44.5, 3.2), (216.5, 44, 2.2)], hat=(202.5, 18.5, 45, 9)),
    "Cast": dict(face=[(64, 44), (86, 34), (85, 58), (70, 62), (60, 52)],
                 blade=[(59.5, 137.5), (80, 149), (105, 164), (136, 179), (150.5, 197), (128, 192), (100, 174), (55, 147.5)],
                 blade_from=(58, 143), blade_to=(149, 196), stripe=14,
                 shield=[(102, 18), (123, 12.5), (146, 26), (154, 43), (124, 45), (102, 36)],
                 scarf=[(55, 58), (66, 60), (78, 62), (89, 56), (91, 66), (84, 77), (70, 74), (58, 66)],
                 hem=[(50, 134), (62, 141), (75, 145), (86, 144.5), (94, 136), (96, 126)], fur=3.0,
                 legs=[[(0, 237), (0, 218), (28, 174), (36, 158), (54, 152), (54, 178), (36, 206), (32, 237)],
                       [(84, 170), (90, 162), (108, 156), (108, 200), (132, 226), (94, 226), (94, 200)]],
                 pants=[[(38, 144), (56, 144), (66, 150), (82, 144), (100, 128), (106, 162), (96, 168), (52, 178), (42, 158)]],
                 cheeks=[(69.5, 54, 3.2), (83, 53, 2.0)], hat=(69.5, 35.5, 45, -3),
                 keep=[(92, 0), (170, 0), (170, 60), (92, 60)]),
}
PORTRAIT = dict(
    big=1, face=[(466, 270), (560, 262), (592, 300), (572, 345), (545, 362), (520, 356), (480, 340), (462, 300)],
    blade=[(190, 253), (290, 291), (400, 349), (480, 394), (530, 424), (562, 440), (540, 452), (537, 478), (484, 460), (470, 440), (440, 425), (330, 366), (234, 311)],
    blade_from=(545, 455), blade_to=(191, 254), stripe=50,
    shield=[[(348.5, 374.5), (394, 401), (438, 426.5), (437, 450), (434, 468), (424, 470), (440, 520), (440, 540), (404, 552), (326, 573), (309, 492), (307, 455)],
            [(403, 355), (455, 359), (465, 373), (463, 386), (443, 375.5), (410, 359)]],
    straps=[[(371, 463), (398, 445), (409, 454), (412, 463), (427, 467), (434, 470), (424, 520), (396, 498), (378, 478)],
            [(365, 433), (340, 447), (319, 476), (319, 489), (352, 496), (363, 474), (372, 456), (379, 438)],
            [(449, 465), (431, 469), (426, 479), (417, 489), (405, 498), (394, 505), (385, 510), (379, 517), (383, 529), (388, 538), (394, 543), (402, 536), (408, 530), (416, 525), (426, 516),
             (434, 508), (441, 499), (447, 487), (451, 476)]],
    scarf=[(496, 380), (508, 364), (520, 354), (545, 358), (560, 343), (575, 320), (583, 309), (600, 308), (601, 322), (589, 341), (573, 368), (561, 400), (557, 432), (548, 429), (530, 421), (505, 408), (493, 401)],
    crest=[(479, 456), (484, 459), (500, 461), (514, 466), (526, 472), (537, 479), (534, 487), (531, 498), (520, 501), (517, 514), (500, 506), (499, 526), (476, 524), (476, 484), (478, 470)],
    tunic=[[(477, 452), (484, 460), (537, 480), (545, 426), (640, 426), (662, 480), (640, 530), (628, 640), (616, 662), (480, 700), (393, 650), (418, 560), (446, 545), (446, 524), (470, 505)],
           [(488, 384), (508, 384), (505, 412), (488, 408)]],
    coat=(16, 178),
    hem=[(400, 641), (425, 657), (455, 679), (480, 690), (500, 689), (530, 674), (565, 657), (590, 649), (611, 651)], fur=11,
    legs=[[(322, 745), (400, 790), (450, 800), (490, 850), (490, 1024), (300, 1024)], [(572, 832), (592, 784), (606, 800), (655, 812), (690, 830), (780, 1024), (640, 1024)]],
    pants=[[(403, 646), (420, 656), (440, 673), (458, 686), (479, 694), (478, 698), (470, 706), (463, 716), (456, 728), (446, 742), (438, 750), (437, 770), (433, 778), (425, 783), (412, 787),
            (402, 791), (396, 785), (384, 775), (372, 769), (360, 764), (363, 745), (372, 722), (384, 690)],
           [(512, 683), (530, 673), (555, 662), (575, 655), (591, 651), (598, 660), (606, 684), (616, 712), (622, 735), (636, 765), (648, 778), (660, 790), (660, 798), (655, 802), (640, 797), (622, 792),
            (605, 783), (589, 777), (589, 812), (587, 820), (577, 818), (576, 800), (572, 782), (560, 762), (540, 735), (524, 710)]],
    neck=[(512, 350), (546, 350), (543, 367), (530, 373), (512, 375)],
    cheeks=[(553, 326, 12), (490, 338, 7)], hat=(529, 258, 184, -8), keep=[(0, 262), (400, 262), (400, 600), (0, 600)])
SHADOW = (-10, 6)
SHEET = {"Idle": (0, 0), "Hit": (1, 0), "Atk": (0, 1), "Cast": (1, 1)}


def pose(name: str) -> Image.Image:
    """The hero's original battle sprite, cut out of its atlas (neighbours that reach into the rectangle are dropped)."""
    s = (m.HOT / f"char/char_h001_s0/Char_H001_S0_X0_{name}.asset").read_text(encoding="utf-8")
    atlas = next((m.HOT.parent / "Ripped/Bundled/assets/hotres/char/char_h001_s0/Texture2D").glob("*Char_H001_S0_X0_Atlas*.png"))
    im = Image.open(atlas).convert("RGBA")
    x, y, w, h = (float(v) for v in re.search(r"m_Rect:\n.*\n\s+x: (.*)\n\s+y: (.*)\n\s+width: (.*)\n\s+height: (.*)", s).groups())
    x0, y0, x1, y1 = int(x), int(y), int(x + w + 0.99), int(y + h + 0.99)
    a = np.array(im.crop((x0, im.height - y1, x1, im.height - y0)))
    _, lab, st, _ = cv2.connectedComponentsWithStats((a[..., 3] > 0).astype(np.uint8), connectivity=8)
    a[lab != 1 + np.argmax(st[1:, cv2.CC_STAT_AREA])] = 0
    return Image.fromarray(a)


def figure(name: str) -> Image.Image:
    c = Canvas(pose(name), 4, (30, 70, 12, 6))
    dress(c, POSES[name])
    return c.image()


def portrait() -> Image.Image:
    c = Canvas(Image.open(m.HOT / "sglpic/sglpic_charl/SglPic_CharL_Multiple_H001_S0_X0.png").convert("RGBA"), 1, (0, 0, 0, 0), 1.6)
    dress(c, PORTRAIT)
    return c.image()


if __name__ == "__main__":
    out = m.ROOT / "content/native"
    grid = Image.new("RGBA", (1300, 1280))
    for name, (qx, qy) in SHEET.items():
        im = figure(name)
        a = np.array(im).astype(np.float32)                                          # half size, colours weighted by alpha
        a[..., :3] *= a[..., 3:] / 255
        a = cv2.resize(a, (im.width // 2, im.height // 2), interpolation=cv2.INTER_AREA)
        im = fx.rgba(a[..., :3] / np.maximum(a[..., 3:], 1) * 255, a[..., 3] / 255)
        grid.paste(im, (qx * 650 + 20, (qy + 1) * 640 - im.height))
    grid.save(out / "squire_xmas_sheet.png", optimize=True)
    portrait().save(out / "squire_xmas_portrait.png", optimize=True)
