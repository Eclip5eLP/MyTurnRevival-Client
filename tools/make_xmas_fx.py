"""Christmas versions of the skill effects of the heroes in FX (Winter Guard, Frostmage, Squire, Forestwarden, Druid, Priest); run by
make_xmas_skins.py.

Every effect prefab of the hero's default look is copied into the skin's own folder with all it uses (materials, textures, meshes,
animations; new GUIDs, so the originals stay as they are). Then the copies are changed: textures are repainted (candy canes, gifts,
trees, baubles), the ice blue of the particle colours becomes `col`, and single layers are switched off or re-posed.
Timing, size and movement stay those of the original effects.

The game finds them by name: Char_H012_S0_X0_C1_CastVFX -> Char_H012_S<skillIndex1>_X<skillIndex2>_C1_CastVFX (SkinModel.FindSkinForCfg),
as long as skillIndex points at an empty or missing entry of the skill's effect list.
"""
from __future__ import annotations

import colorsys
import re
import shutil
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageOps

import make_char_art as m
import xmas_brush as brush

RED, DEEP, GREEN, GOLD, WHITE = (214, 32, 44), (120, 10, 28), (38, 128, 62), (255, 196, 72), (255, 250, 244)
INK = (58, 16, 28)


# ---- drawing: every piece is a square RGBA picture -------------------------------------------------------------------------------
def rgba(rgb: np.ndarray, a: np.ndarray) -> Image.Image:
    return Image.fromarray(np.dstack([np.clip(rgb, 0, 255), np.clip(a, 0, 1) * 255]).astype(np.uint8), "RGBA")


def outlined(im: Image.Image, w: int = 7, ink=INK) -> Image.Image:
    a = np.array(im.getchannel("A"))
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * w + 1, 2 * w + 1))
    out = Image.new("RGBA", im.size, ink + (0,))
    out.putalpha(Image.fromarray(cv2.GaussianBlur(cv2.dilate(a, k), (0, 0), 1)))
    out.alpha_composite(im)
    return out


def tube(path: np.ndarray, r: float, n: int = 512, stripe: float = 46) -> Image.Image:
    """A red and white candy tube along the points of `path`."""
    yy, xx = np.mgrid[0:n, 0:n].astype(np.float32)
    seg = np.diff(path, axis=0)
    ln = np.hypot(*seg.T)
    start = np.concatenate([[0], np.cumsum(ln)[:-1]])
    best, arc, side = np.full((n, n), 1e9, np.float32), np.zeros((n, n), np.float32), np.zeros((n, n), np.float32)
    for p, d, l, s in zip(path, seg, ln, start):
        u = d / l
        t = np.clip((xx - p[0]) * u[0] + (yy - p[1]) * u[1], 0, l)
        dx, dy = xx - p[0] - t * u[0], yy - p[1] - t * u[1]
        dist = np.hypot(dx, dy)
        near = dist < best
        best = np.where(near, dist, best)
        arc = np.where(near, s + t, arc)
        side = np.where(near, dx * -u[1] + dy * u[0], side)
    red = ((arc + side * 0.9) % stripe < stripe * 0.52)[..., None]
    v = np.clip(side / r, -1, 1)[..., None]
    light = 0.70 + 0.34 * np.sqrt(np.clip(1 - (v - 0.25) ** 2, 0, 1))
    col = np.where(red, np.array(RED), np.array(WHITE)) * light
    col += 90 * np.exp(-((v - 0.45) / 0.13) ** 2)
    return outlined(rgba(col, r - best + 0.5))


def cane(n: int = 512) -> Image.Image:
    a = np.linspace(0, np.pi * 1.05, 22)
    hook = np.stack([256 + 82 * np.cos(np.pi - a) + 10, 140 - 82 * np.sin(a)], 1)
    return tube(np.concatenate([[[184, 482]], hook]), 34, n)


def pole(n: int = 512) -> Image.Image:
    im = tube(np.array([[256, 500], [256, 60]], float), 34, n)
    im.alpha_composite(bow().resize((230, 230), Image.LANCZOS), (141, 70))
    return im


def bow(col=GOLD) -> Image.Image:
    im = Image.new("RGBA", (512, 512))
    d = ImageDraw.Draw(im)
    dark = tuple(int(c * 0.66) for c in col)
    for s in (-1, 1):
        x = lambda v: 256 + s * v
        d.polygon([(x(10), 270), (x(60), 270), (x(140), 440), (x(95), 425), (x(75), 465)], fill=dark)
        d.polygon([(x(0), 256), (x(90), 165), (x(190), 150), (x(215), 250), (x(180), 330), (x(90), 320)], fill=col)
        d.polygon([(x(40), 256), (x(110), 215), (x(160), 212), (x(168), 262), (x(110), 285)], fill=dark)
    d.ellipse((212, 205, 300, 310), fill=tuple(min(255, int(c * 1.1)) for c in col))
    return outlined(im.filter(ImageFilter.GaussianBlur(1.5)), 9)


def gift(box=RED, ribbon=GOLD) -> Image.Image:
    im = Image.new("RGBA", (512, 512))
    d = ImageDraw.Draw(im)
    sh = lambda c, f: tuple(min(255, int(v * f)) for v in c)
    d.polygon([(76, 262), (330, 262), (330, 492), (76, 492)], fill=box)
    d.polygon([(330, 262), (436, 238), (436, 452), (330, 492)], fill=sh(box, 0.66))
    d.polygon([(58, 204), (340, 204), (340, 270), (58, 270)], fill=sh(box, 1.16))
    d.polygon([(340, 204), (456, 182), (456, 244), (340, 270)], fill=sh(box, 0.78))
    d.polygon([(58, 204), (176, 170), (456, 182), (340, 204)], fill=sh(box, 1.3))
    d.polygon([(172, 204), (226, 204), (226, 492), (172, 492)], fill=ribbon)
    d.polygon([(372, 198), (404, 192), (404, 464), (372, 476)], fill=sh(ribbon, 0.75))
    im = outlined(im, 8)
    im.alpha_composite(bow(ribbon).resize((270, 270), Image.LANCZOS), (100, 8))
    return im


def bauble(col=RED) -> Image.Image:
    yy, xx = np.mgrid[0:512, 0:512].astype(np.float32)
    d = np.hypot(xx - 256, yy - 290)
    light = 0.55 + 0.75 * np.clip(1 - np.hypot(xx - 200, yy - 225) / 260, 0, 1)[..., None]
    band = (np.abs(yy - 290 - 14 * np.sin(xx / 17)) < 24)[..., None]
    c = np.where(band, np.array(GOLD if col != GOLD else RED), np.array(col)) * light
    c += 200 * np.exp(-(((xx - 185) / 34) ** 2 + ((yy - 205) / 24) ** 2))[..., None]
    im = rgba(c, 186 - d)
    cap = Image.new("RGBA", (512, 512))
    q = ImageDraw.Draw(cap)
    q.arc((228, 14, 284, 78), 0, 360, fill=GOLD, width=12)
    q.rounded_rectangle((212, 64, 300, 118), 12, fill=GOLD)
    cap.alpha_composite(im)
    return outlined(cap, 8)


def star(col=GOLD, points: int = 5, inner: float = 0.45, r: float = 225) -> Image.Image:
    im = Image.new("RGBA", (512, 512))
    d = ImageDraw.Draw(im)
    p = [(256 + (r if i % 2 == 0 else r * inner) * np.sin(i * np.pi / points), 262 - (r if i % 2 == 0 else r * inner) * np.cos(i * np.pi / points))
         for i in range(points * 2)]
    for i in range(points * 2):
        f = 1.12 if i % 2 else 0.78
        d.polygon([(256, 262), p[i], p[(i + 1) % (points * 2)]], fill=tuple(min(255, int(c * f)) for c in col))
    return outlined(im, 8, (120, 62, 10))


def snowflake(col=(255, 232, 170), n: int = 512) -> Image.Image:
    im = Image.new("RGBA", (n, n), col + (0,))
    d = ImageDraw.Draw(im)
    for k in range(6):
        a = k * np.pi / 3
        u, v = np.array([np.sin(a), -np.cos(a)]), np.array([np.cos(a), np.sin(a)])
        c = np.array([n / 2, n / 2])
        d.line([tuple(c), tuple(c + u * n * 0.44)], fill=col, width=n // 18)
        for t, l in ((0.18, 0.09), (0.29, 0.12), (0.38, 0.07)):
            for s in (-1, 1):
                d.line([tuple(c + u * n * t), tuple(c + u * n * (t + l) + v * s * n * l)], fill=col, width=n // 22)
    glow = im.filter(ImageFilter.GaussianBlur(n / 40))
    glow.putalpha(glow.getchannel("A").point(lambda v: v * 6 // 10))
    glow.alpha_composite(im)
    return glow


def tree(seed: int = 1) -> Image.Image:
    rng = np.random.default_rng(seed)
    im = Image.new("RGBA", (512, 512))
    d = ImageDraw.Draw(im)
    d.rectangle((228, 430, 284, 500), fill=(104, 62, 36))
    for top, bot, w, g in ((270, 456, 200, 0.72), (175, 345, 158, 0.9), (84, 235, 112, 1.1)):
        teeth = 7
        edge = [(256 - w + 2 * w * i / (teeth * 2), bot - (26 if i % 2 else 0) - 26 * (abs(i - teeth) / teeth) ** 2) for i in range(teeth * 2 + 1)]
        d.polygon([(256, top)] + edge[::-1], fill=tuple(int(c * g) for c in GREEN))
        d.polygon([(256, top)] + [(256 + (x - 256) * 0.96, y) for x, y in edge if x > 262][::-1], fill=tuple(int(c * g * 0.78) for c in GREEN))
        snow = [(256, top - 2)] + [(256 - (bot - top) * 0.52 * w / (bot - top) * t, top + (bot - top) * 0.52 * t) for t in (0.4, 0.75, 1)]
        snow += [(256 + w * 0.52 * t, top + (bot - top) * (0.40 + 0.12 * (i % 2))) for i, t in enumerate((-0.6, -0.25, 0.1, 0.45, 0.8))]
        snow += [(256 + w * 0.52, top + (bot - top) * 0.52)]
        d.polygon(snow, fill=(244, 249, 255))
        for i in range(4):
            x, y = 256 + (i - 1.5) * w * 0.42 + rng.uniform(-8, 8), bot - 48 + rng.uniform(-8, 8)
            c = (RED, GOLD, (96, 176, 255), RED)[(i + seed) % 4]
            d.ellipse((x - 14, y - 14, x + 14, y + 14), fill=c)
            d.ellipse((x - 8, y - 9, x - 1, y - 2), fill=WHITE)
    im = outlined(im, 7, (16, 48, 38))
    im.alpha_composite(star().resize((116, 116), Image.LANCZOS), (198, 14))
    return im


def greens(points: np.ndarray, normal: np.ndarray, size: tuple[int, int], length: float, seed: int = 5, ball: float = 15) -> Image.Image:
    """A fir garland along `points`, with berries, lights and baubles."""
    rng = np.random.default_rng(seed)
    im = Image.new("RGBA", size)
    d = ImageDraw.Draw(im)
    for layer in range(3):
        for p, q in zip(points, normal):
            for _ in range(3):
                a = np.arctan2(q[1], q[0]) + rng.choice([0, np.pi]) + rng.uniform(-0.9, 0.9)
                g = tuple(int(c * (0.55 + 0.27 * layer + rng.uniform(-0.1, 0.1))) for c in GREEN)
                e = p + length * (1 - 0.2 * layer) * rng.uniform(0.6, 1) * np.array([np.cos(a), np.sin(a)])
                d.line([tuple(p), tuple(e)], fill=g, width=max(3, int(length / 9)))
    im = outlined(im, max(2, int(length / 14)), (12, 44, 30))
    d = ImageDraw.Draw(im)
    for i, p in enumerate(points[::max(1, len(points) // 22)]):
        x, y = p + rng.uniform(-length / 3, length / 3, 2)
        c = (RED, GOLD, WHITE)[i % 3]
        r = ball * (1 if i % 3 else 1.25)
        d.ellipse((x - r - 2, y - r - 2, x + r + 2, y + r + 2), fill=INK)
        d.ellipse((x - r, y - r, x + r, y + r), fill=c)
        d.ellipse((x - r * 0.6, y - r * 0.65, x - r * 0.05, y - r * 0.1), fill=WHITE)
    return im


def wreath() -> Image.Image:
    a = np.linspace(0, 2 * np.pi, 150, endpoint=False)
    u = np.stack([np.cos(a), np.sin(a)], 1)
    im = greens(256 + u * 165, u, (512, 512), 62)
    im.alpha_composite(bow(RED).resize((210, 210), Image.LANCZOS), (151, 316))
    return im


# ---- textures: (original picture) -> new picture with the same layout -------------------------------------------------------------
def ramp(*stops):
    """Brightness of the original -> colour; alpha stays."""
    def f(im: Image.Image) -> Image.Image:
        a = np.array(im.convert("RGBA")).astype(np.float32)
        v = a[..., :3].max(-1)
        lo, hi = np.percentile(v[a[..., 3] > 20], (3, 99)) if (a[..., 3] > 20).any() else (0, 255)
        t = np.clip((a[..., :3].mean(-1) - lo * 0.5) / max(1, hi - lo * 0.5), 0, 1)
        xs = np.linspace(0, 1, len(stops))
        a[..., :3] = np.dstack([np.interp(t, xs, [s[c] for s in stops]) for c in range(3)])
        return Image.fromarray(a.astype(np.uint8), "RGBA")
    return f


def golden(im: Image.Image) -> Image.Image:
    """Glows on black (added to the picture, no alpha): the same light in gold; black must stay black."""
    a = np.array(im.convert("RGBA")).astype(np.float32)
    a[..., :3] = a[..., :3].max(-1, keepdims=True) * np.array((1, 0.76, 0.34))
    return Image.fromarray(a.astype(np.uint8), "RGBA")


def peppermint(width: float, tiles: int = 1):
    """Ice crystals -> the same crystals of red and white candy: stripes across each piece's long axis, facets kept."""
    def f(im: Image.Image) -> Image.Image:
        a = np.array(im.convert("RGBA")).astype(np.float32)
        h, w = a.shape[0] // tiles, a.shape[1] // tiles
        for ty in range(tiles):
            for tx in range(tiles):
                c = a[ty * h:(ty + 1) * h, tx * w:(tx + 1) * w]
                ys, xs = np.nonzero(c[..., 3] > 60)
                if len(xs) < 20:
                    continue
                pts = np.stack([xs, ys], 1).astype(np.float32)
                mid = pts.mean(0)
                _, vec = np.linalg.eigh(np.cov((pts - mid).T))
                ax, up = vec[:, 1], vec[:, 0]
                yy, xx = np.mgrid[0:h, 0:w]
                s = (xx - mid[0]) * ax[0] + (yy - mid[1]) * ax[1] + 0.7 * ((xx - mid[0]) * up[0] + (yy - mid[1]) * up[1])
                lum = c[..., :3].mean(-1)
                lo, hi = np.percentile(lum[ys, xs], (4, 97))
                t = np.clip((lum - lo) / max(1, hi - lo), 0, 1)[..., None]
                red = (s % width < width * 0.5)[..., None]
                c[..., :3] = np.clip(np.where(red, np.array(DEEP) * (1 - t) + np.array((255, 84, 88)) * t,
                                              np.array((206, 176, 196)) * (1 - t) + np.array((255, 255, 255)) * t), 0, 255)
        return Image.fromarray(a.astype(np.uint8), "RGBA")
    return f


def sheet(size: tuple[int, int], cols: int, rows: int, cells: dict, fill: float = 0.92, keep: int = 1):
    """New pictures in the cells of a sprite sheet; cells that are not named keep the original (scaled up)."""
    def f(im: Image.Image) -> Image.Image:
        out = im.convert("RGBA").resize(size, Image.LANCZOS) if keep else Image.new("RGBA", size)
        w, h = size[0] // cols, size[1] // rows
        for i, art in cells.items():
            x, y = i % cols * w, i // cols * h
            out.paste((0, 0, 0, 0), (x, y, x + w, y + h))
            s = round(min(w, h) * fill)
            out.alpha_composite(art().resize((s, s), Image.LANCZOS), (x + (w - s) // 2, y + (h - s) // 2))
        return out
    return f


def standing(art, k: float):
    """The piece at k of its size, on the same foot line."""
    def f() -> Image.Image:
        n = round(512 * k)
        out = Image.new("RGBA", (512, 512))
        out.alpha_composite(art().resize((n, n), Image.LANCZOS), ((512 - n) // 2, 506 - n))
        return out
    return f


def ult_sheet(dim: float):
    """Frostmage's ultimate: 3x3 sheet of ice pieces. The small dot of the 9x9 layers sits in the corner of cell 0: it stays."""
    def f(im: Image.Image) -> Image.Image:
        big = im.convert("RGBA").resize((1024, 1024), Image.LANCZOS)
        n = 1024 // 9
        dot = big.crop((2 * n, 0, 3 * n, n))
        out = sheet((1024, 1024), 3, 3, {0: tree, 1: cane, 2: pole, 3: standing(gift, 0.76),
                                         4: standing(lambda: gift(GREEN, RED), 0.76), 5: standing(bauble, 0.62), 6: star,
                                         7: snowflake})(im)
        a = np.array(out).astype(np.float32)
        a[:682, :, :3] = a[:682, :, :3] * dim + np.array((70, 84, 150)) * (1 - dim)   # the back row is dimmer
        out = Image.fromarray(a.astype(np.uint8), "RGBA")
        out.paste(GILD(dot), (2 * n, 0))
        return out
    return f


def forest(im: Image.Image) -> Image.Image:
    """Frost Nova: a row of snowy trees with gifts instead of the ice crystals."""
    out = Image.new("RGBA", (1024, 512))
    base = im.convert("RGBA").resize((1024, 512), Image.LANCZOS)
    a = np.array(base).astype(np.float32)
    a[..., :3] = 214 + a[..., :3].mean(-1, keepdims=True) * 0.16 * np.array((0.8, 0.95, 1.0))
    yy = np.mgrid[0:512, 0:1024][0]
    a[..., 3] *= np.clip((yy - 330) / 45, 0, 1)                                    # only the spray at the foot stays, as snow
    snow = Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")

    def put(art: Image.Image, x: int, foot: int, s: int) -> None:
        out.alpha_composite(art.resize((s, s), Image.LANCZOS), (max(0, min(1024 - s, x - s // 2)), foot - s))

    for i, (x, s) in enumerate(((205, 250), (405, 330), (640, 345), (835, 245))):
        put(tree(i + 2), x, 420, s)
    for i, (x, s) in enumerate(((95, 190), (300, 285), (520, 370), (745, 290), (935, 180))):
        put(tree(i + 7), x, 450, s)
    out.alpha_composite(snow)
    for art, x, s in ((cane(), 175, 185), (gift(), 285, 130), (gift(GREEN, RED), 420, 120), (cane().transpose(Image.FLIP_LEFT_RIGHT), 625, 205),
                      (gift(GOLD, RED), 735, 135), (gift(), 860, 105)):
        put(art, x, 468, s)
    return out


def garland(im: Image.Image) -> Image.Image:
    """The ring on the floor -> a fir garland with lights, on the same ellipse."""
    a = np.array(im.convert("RGBA").resize((1024, 512), Image.LANCZOS))[..., 3] > 90
    ys, xs = np.nonzero(a)
    x0, x1, y0, y1 = xs.min(), xs.max(), ys.min(), ys.max()
    t = np.linspace(0, 2 * np.pi, 260, endpoint=False)
    u = np.stack([np.cos(t), np.sin(t)], 1)
    p = np.array([(x0 + x1) / 2, (y0 + y1) / 2]) + u * np.array([(x1 - x0) / 2 - 32, (y1 - y0) / 2 - 26])
    return greens(p, u, (1024, 512), 30, ball=11)


def twinkle(im: Image.Image) -> Image.Image:
    """4x2 frames of a spark -> gold stars and snowflakes that grow and fade."""
    out = Image.new("RGBA", (512, 256))
    for i, s in enumerate((0.35, 0.8, 1.0, 0.9, 0.95, 0.8, 0.5, 0.3)):
        n = round(120 * s)
        art = star() if i % 4 < 2 else snowflake((255, 226, 150))
        out.alpha_composite(art.resize((n, n), Image.LANCZOS), (i % 4 * 128 + 64 - n // 2, i // 4 * 128 + 64 - n // 2))
    return out


def painted(im: Image.Image, soft: float = 0.045) -> Image.Image:
    """Takes the flat look off a drawn toy: round shading with light from the upper left, calmer colours, softer lines."""
    a = np.array(im).astype(np.float32)
    k = a[..., 3] / 255
    round_ = sum(cv2.GaussianBlur(k, (0, 0), im.width * soft * f) for f in (0.5, 1.0, 1.8)) / 3
    gy, gx = np.gradient(round_)
    light = (gx * 0.45 + gy * 0.9) * im.width * soft * 2.2                              # > 0 where the form turns to the light
    rgb = a[..., :3]
    rgb = rgb * 0.84 + (rgb @ np.array((0.3, 0.59, 0.11), np.float32))[..., None] * 0.16
    up, down = np.clip(light, 0, 1)[..., None] * 0.35, np.clip(-light, 0, 1)[..., None] * 0.62
    rgb = rgb * (1 - up) + np.array((255, 240, 214)) * up * (rgb.max(-1, keepdims=True) > 90) + rgb * up * (rgb.max(-1, keepdims=True) <= 90)
    rgb = rgb * (1 - down) + rgb * np.array((0.42, 0.3, 0.42)) * down
    out = np.dstack([np.clip(rgb, 0, 255) * k[..., None], a[..., 3]])
    out = cv2.GaussianBlur(out.astype(np.float32), (0, 0), im.width / 420)
    return rgba(out[..., :3] / np.maximum(out[..., 3:], 1) * 255, out[..., 3] / 255)


# ---- Squire ----------------------------------------------------------------------------------------------------------------------
def slash(im: Image.Image) -> Image.Image:
    """4x4 frames of the sword's arc -> the same arc as a candy cane."""
    a = np.array(im.convert("RGBA")).astype(np.float32)
    h, w = a.shape[0] // 4, a.shape[1] // 4
    yy, xx = np.mgrid[0:a.shape[0], 0:a.shape[1]]
    ang = np.arctan2(yy % h - 0.2 * h, xx % w - 0.72 * w)
    far = np.hypot(yy % h - 0.2 * h, xx % w - 0.72 * w) / h
    red = np.clip((np.abs((ang * 2.2 + far * 2.4) % 1 - 0.5) - 0.2) / 0.1, 0, 1)[..., None]
    v = (a[..., :3].max(-1) / 255)[..., None]
    core = np.clip((a[..., 0] / 255 - 0.55) / 0.4, 0, 1)[..., None]                   # white hot middle of the blue arc
    candy = np.array((206, 52, 58)) * red + np.array((255, 244, 234)) * (1 - red)
    rgb = candy * (0.55 + 0.45 * v)
    g = a[..., 1] * a[..., 3] / 255                                                     # the blue glow round the arc goes, the arc stays
    top = g.reshape(4, h, 4, w).max(axis=(1, 3)).repeat(h, 0).repeat(w, 1)
    solid = np.clip((g / np.maximum(top, 1) - 0.34) / 0.22, 0, 1)
    return rgba(rgb * (1 - 0.35 * core) + 255 * 0.35 * core, a[..., 3] / 255 * solid)


def horse() -> Image.Image:
    """A rocking horse, facing left. 640x560."""
    im = Image.new("RGBA", (640, 560))
    d = ImageDraw.Draw(im)
    wood, dark, pale = (240, 226, 206), (206, 178, 150), (255, 246, 232)
    d.ellipse((196, 158, 330, 258), fill=RED)                                          # mane and tail behind
    d.polygon([(486, 236), (560, 214), (604, 270), (598, 366), (566, 402), (560, 330), (520, 296)], fill=RED)
    for leg in ([(440, 300), (500, 300), (540, 452), (504, 458)], [(214, 290), (270, 300), (212, 456), (178, 448)]):
        d.polygon(leg, fill=dark)
    for leg in ([(410, 300), (476, 290), (490, 462), (454, 464)], [(236, 290), (300, 306), (266, 464), (230, 462)]):
        d.polygon(leg, fill=wood)
    d.ellipse((206, 206, 512, 346), fill=wood)
    d.polygon([(206, 280), (148, 170), (170, 92), (236, 84), (296, 158), (330, 236)], fill=wood)
    d.polygon([(170, 92), (92, 158), (72, 196), (88, 224), (124, 222), (172, 190), (226, 160), (236, 84)], fill=wood)
    d.polygon([(196, 96), (206, 40), (236, 92)], fill=wood)
    d.ellipse((240, 214, 480, 262), fill=pale)
    for i in range(7):                                                                 # mane
        t = i / 6
        x, y = 206 + 104 * t, 74 + 128 * t
        d.ellipse((x - 4, y - 22, x + 50, y + 36), fill=RED if i % 2 else (236, 74, 74))
    d.polygon([(300, 206), (420, 206), (432, 290), (290, 290)], fill=(28, 112, 66))   # saddle
    d.line([(290, 290), (432, 290)], fill=GOLD, width=12)
    d.chord((292, 176, 430, 238), 0, 360, fill=(190, 28, 40))
    d.line([(104, 150), (134, 214)], fill=GOLD, width=11)                             # bridle
    d.line([(118, 178), (190, 130), (300, 214)], fill=GOLD, width=11, joint="curve")
    d.ellipse((160, 118, 184, 144), fill=INK)
    d.ellipse((165, 121, 173, 129), fill=(255, 255, 255))
    d.ellipse((84, 192, 96, 204), fill=INK)
    for k, col in ((0, (172, 22, 36)), (12, RED)):                                    # rockers
        d.arc((-60, -330 - k, 700, 520 - k), 40, 140, fill=col, width=30)
    d.arc((-52, -326, 692, 500), 42, 138, fill=GOLD, width=7)
    return painted(outlined(im, 7, INK))


def charge(im: Image.Image) -> Image.Image:
    """5x4 frames of a glowing shield that rams the enemy and breaks up -> a rocking horse that crumbles into golden sparks."""
    src = np.array(im.convert("RGBA").getchannel("A")).astype(np.float32)
    ch, cw = src.shape[0] // 4, src.shape[1] // 5
    cover = [src[i // 5 * ch:(i // 5 + 1) * ch, i % 5 * cw:(i % 5 + 1) * cw].sum() for i in range(20)]
    art = ImageOps.mirror(horse())
    art = art.resize((404, round(404 * art.height / art.width)), Image.LANCZOS)
    noise = np.random.default_rng(12).random((22, 26)).astype(np.float32)
    noise = np.array(Image.fromarray(noise).resize(art.size, Image.BICUBIC))
    noise = (noise - noise.min()) / (noise.max() - noise.min())
    out = Image.new("RGBA", (2048, 2048))
    for i in range(20):
        left = 1.0 if i < 10 else min(1.0, cover[i] / cover[9]) * (19 - i) / 9
        a = np.array(art).astype(np.float32)
        edge = np.clip(1 - np.abs(noise - left) / 0.09, 0, 1)[..., None] * (left < 1)   # glowing rim where it breaks
        a[..., :3] = a[..., :3] * (1 - edge) + np.array((255, 214, 110)) * edge
        a[..., 3] *= np.clip((left - noise) / 0.04 + (left >= 1) * 9, 0, 1)
        cell = Image.fromarray(a.clip(0, 255).astype(np.uint8)).rotate((0, 5, 8, 5, 0, -5, -8, -5)[i % 8], Image.BICUBIC)
        out.paste(cell, (round(2048 * (i % 5) / 5) + 3, round(512 * (i // 5) + 256 - cell.height / 2)))
    return out


def drum() -> Image.Image:
    im = Image.new("RGBA", (300, 260))
    d = ImageDraw.Draw(im)
    d.rectangle((40, 80, 260, 200), fill=RED)
    d.ellipse((40, 160, 260, 240), fill=RED)
    d.rectangle((40, 80, 96, 210), fill=(168, 20, 34))
    pts = [(40 + 36.7 * i, 100 if i % 2 else 200) for i in range(7)]
    d.line([(x, y + 28 * np.sin((x - 40) / 220 * np.pi)) for x, y in pts], fill=(255, 250, 240), width=9, joint="curve")
    for y in (0, 118):
        d.arc((36, 42 + y, 264, 122 + y), 0, 180, fill=GOLD, width=20)
    d.ellipse((40, 40, 260, 120), fill=(255, 248, 236), outline=GOLD, width=10)
    d.line([(96, 20), (160, 84)], fill=(150, 96, 52), width=11)
    d.line([(210, 14), (150, 80)], fill=(150, 96, 52), width=11)
    for x, y in ((160, 84), (150, 80)):
        d.ellipse((x - 11, y - 11, x + 11, y + 11), fill=(214, 160, 100))
    return painted(outlined(im, 6, INK))


def parade(k: float):
    """A golden snowflake (at k of its size) with a row of toy drums at its foot."""
    def draw() -> Image.Image:
        im = Image.new("RGBA", (512, 512))
        n = round(470 * k)
        im.alpha_composite(snowflake(GOLD).resize((n, n), Image.LANCZOS), ((512 - n) // 2, (470 - n) // 2))
        a = drum().resize((138, 120), Image.LANCZOS)
        for x in (16, 358, 187):
            im.alpha_composite(a, (x, 388))
        return im
    return draw


def candy() -> Image.Image:
    im = Image.new("RGBA", (256, 256))
    d = ImageDraw.Draw(im)
    for i in range(12):
        d.pieslice((28, 28, 228, 228), i * 30, i * 30 + 30, fill=RED if i % 2 else (255, 250, 244))
    return painted(outlined(im, 7, INK))


one = lambda art: lambda im: art().resize((256, 256), Image.LANCZOS)
RIBBON = ramp((130, 8, 26), (222, 34, 46), (255, 244, 240))
GILD = ramp((150, 84, 10), (255, 190, 60), (255, 250, 220))
SNOW = ramp((196, 206, 232), (236, 242, 255), (255, 255, 255))

SHADE = lambda stops: ramp(*stops)
FROST, PINE = SHADE(brush.ICE), SHADE(brush.FIR)
CANDLE = ramp((150, 84, 10), (255, 176, 58), (255, 226, 130), (255, 252, 232))
BALLS = {0: lambda: brush.bauble(brush.CRIMSON, band=brush.GOLD), 1: lambda: brush.bauble(brush.GOLD), 2: lambda: brush.bauble(brush.PLUM, band=brush.SNOW), 3: lambda: brush.bauble(brush.CRIMSON)}

# hue: which colours become `col` (default: the ice blues). tex: texture -> painter. blend: textures whose material goes from additive to alpha blended (red on snow is invisible when added).
# col: what the ice blue of the particle colours becomes. off: layers that are not shown (glows in the outline of the hero's own pose).
# layers: name or (name, n-th of that name) -> frame (sheet cell), tiles, flat (billboard instead of mesh), tint (whites too), alpha, life (seconds), order (sorting).
FX = {
    "H012": dict(
        tex={"Texture007": RIBBON, "Texture008": RIBBON, "Texture001": GILD, "Texture000": one(gift),
             "Texture_3": peppermint(74), "Texture_11": peppermint(38, 2),
             "Texture_8": sheet((512, 512), 2, 2, {0: gift, 1: lambda: gift(GREEN, RED), 2: bauble, 3: lambda: bauble(GOLD)}),
             "Texture_7": sheet((512, 512), 2, 2, {0: bauble, 1: lambda: bauble(GREEN), 2: star, 3: lambda: bauble(GOLD)}),
             "Texture017": one(wreath), "Texture019": golden, "Texture012": twinkle},
        blend={"Texture000", "Texture003", "Texture001", "Texture017"},
        prefabs={
            "C1_CastVFX": dict(col=(1, 0.16, 0.18), off={"player"}),
            "C2_HitVFX": dict(col=(1, 0.72, 0.42)),
            "C5_AreaVFX": dict(col=(1, 0.66, 0.26), off={"dun"}, keep={"bao", "quan_kuo", "hanqi"}, layers={"fuwen": dict(flat=1, tint=(1, 1, 1))}),
            "CastVFX": dict(col=(1, 0.3, 0.2), layers={"smoke": dict(tint=(1, 0.32, 0.3)), "smoke 2": dict(tint=(0.42, 0.85, 0.45))}),
        }),
    "H001": dict(
        tex={"Texture001": slash, "Texture000": SNOW, "Texture012": twinkle, "Texture013": ramp((255, 196, 120), (255, 226, 170), (255, 250, 235)),
             "Texture010": sheet((1024, 1024), 2, 2, {0: parade(0.6), 1: parade(0.8), 2: parade(0.95), 3: parade(1.0)}, 1.0, 0),
             "Texture014": GILD,
             "Char_H012_S0_Texture00_4": charge, "Char_H012_S0_Texture00_7": one(candy), "Char_H012_S0_Texture00_14": one(lambda: painted(star()))},
        blend={"Texture010", "Char_H012_S0_Texture00_14", "Char_H012_S0_Texture00_4"},
        prefabs={
            "C1_CastVFX": dict(col=(1, 0.16, 0.18), off={"guang1"}),
            "C2_HitVFX": dict(col=(1, 0.72, 0.42), layers={"huanban": dict(tint=(1, 1, 1))}),
            "CastVFX": dict(col=(1, 0.3, 0.2), layers={"xuli_shi": dict(tint=(1, 1, 1), alpha=1, life=0.8, order=-1),
                                                     "smoke": dict(tint=(1, 0.32, 0.3)), "smoke 2": dict(tint=(0.42, 0.85, 0.45))}),
        }),
    "H020": dict(
        tex={"Texture003": RIBBON, "Texture000": RIBBON, "Texture004": one(star), "Texture005": one(snowflake),
             "Texture023": ult_sheet(1.0), "Texture033": ult_sheet(0.8), "Texture027": RIBBON, "Texture034": GILD, "Texture032": garland,
             "Texture014": forest, "Texture016": SNOW, "Texture020": one(snowflake), "Texture037": GILD, "Texture019": golden,
             "Texture021": sheet((256, 256), 2, 2, {0: bauble, 1: gift, 2: lambda: bauble(GOLD), 3: lambda: gift(GREEN, RED)}, keep=0),
             "Texture011": twinkle},
        blend={"Texture003", "Texture000", "Texture004", "Texture005", "Texture020", "Texture021"},
        prefabs={
            "C1_CastVFX": dict(col=(1, 0.42, 0.3), off={"renwu"}),
            "C2_AreaVFX": dict(col=(1, 0.78, 0.45), keep={"an", "di_an", "huanjing_an", "di_liang", "hanqi"}, layers={
                "zuoda": dict(frame=0, tiles=(3, 3)), "zuojian3": dict(frame=2), "qian_": dict(frame=1), ("qian_zuo", 0): dict(frame=3),
                "qian_xiao": dict(frame=4), ("qian_zuo", 1): dict(frame=1), ("qian_you", 0): dict(frame=0), ("qian_you", 1): dict(frame=4),
                "qian_zhong": dict(frame=3), "hou_jian": dict(frame=0), "hou_jian2": dict(frame=2), "houxiao": dict(frame=5),
                "hou_zhong": dict(frame=0), "posui": dict(frame=6)}),
            "C5_AreaVFX": dict(col=(1, 0.8, 0.5)),
            "CastVFX": dict(col=(1, 0.24, 0.26), layers={"smoke": dict(tint=(1, 0.42, 0.42)), "smoke 2": dict(tint=(1, 0.8, 0.5))}),
        }),
    # the evergreen: candy cane thorns, needles instead of leaves, baubles instead of clods, frost instead of green fire
    "H011": dict(
        hue=(0.19, 0.5),
        tex={"Texture025_7": peppermint(34), "Texture025_6": FROST, "Texture_26": peppermint(30), "Texture_4": peppermint(44), "Texture006": FROST, "Texture_1": FROST,
             "Texture_27": PINE, "Texture_11": PINE, "Texture_9": PINE, "Texture_8": sheet((256, 256), 2, 2, BALLS, 0.6, 0), "Texture025_8": SNOW, "Texture003": twinkle},
        blend=set(),
        prefabs={
            "C1_CastVFX": dict(col=(0.42, 0.78, 1), off={"player"}), "C2_AreaVFX": dict(col=(0.42, 0.78, 1)), "C2_HitVFX": dict(col=(0.42, 0.78, 1)),
            "C3_HitVFX": dict(col=(0.42, 0.78, 1)), "CastVFX": dict(col=(0.42, 0.78, 1), layers={"smoke": dict(tint=(1, 0.36, 0.34)), "smoke 2": dict(tint=(0.42, 0.85, 0.45))}),
        }),
    # the reindeer: candle light instead of green magic, snowflakes among her golden butterflies
    "H007": dict(
        hue=(0.19, 0.65),
        tex={**{t: CANDLE for t in ("Texture027", "Texture028", "Texture029", "Texture020", "Char_H007_S0_Texture_5", "Char_H007_S0_Texture_1", "Char_H007_S0_Texture_3")},
             "Texture016": sheet((256, 256), 2, 2, {i: snowflake for i in range(4)}, 0.8, 0), "Texture019": twinkle},
        blend=set(),
        prefabs={
            "C1_CastVFX": dict(col=(1, 0.7, 0.32)), **{f"C2_{k}_HitVFX": dict(col=(1, 0.5, 0.26)) for k in "abc"}, "CastVFX": dict(col=(1, 0.72, 0.36)),
        }),
    # the snow bunny: her blessing falls as snow inside a wreath
    "H002": dict(
        hue=(0.05, 0.2),
        tex={"Texture001": one(snowflake), "Texture005": FROST, "Texture026": FROST, "Texture027": FROST, "Texture025": FROST, "Texture009": one(wreath), "Texture011": FROST,
             "Texture010": one(snowflake), "Texture019": twinkle},
        blend={"Texture009"},
        prefabs={
            "C1_CastVFX": dict(col=(0.6, 0.86, 1)), "C2_HitVFX": dict(col=(0.62, 0.86, 1)),
            "CastVFX": dict(col=(0.6, 0.86, 1), layers={"smoke": dict(tint=(1, 0.36, 0.34)), "smoke 2": dict(tint=(0.42, 0.85, 0.45))}),
        }),
}


# ---- prefabs ---------------------------------------------------------------------------------------------------------------------
COLOR = re.compile(r"\{r: ([\d.e-]+), g: ([\d.e-]+), b: ([\d.e-]+), a: ([\d.e-]+)\}")


def recolour(text: str, col, tint, hue=(0.42, 0.78)) -> str:
    def f(k):
        r, g, b, a = (float(v) for v in k.groups())
        h, s, v = colorsys.rgb_to_hsv(min(r, 1), min(g, 1), min(b, 1))
        if s > 0.06 and hue[0] < h < hue[1]:
            s = min(1, s * 1.15)
            r, g, b = (v * (1 - s + s * c) for c in col)
        if tint:
            v = max(r, g, b)
            r, g, b = (v * c for c in tint)
        return f"{{r: {r:.6g}, g: {g:.6g}, b: {b:.6g}, a: {a:.6g}}}"
    return COLOR.sub(f, text)


def restyle(prefab: str, spec: dict, hue=(0.42, 0.78)) -> str:
    head, *docs = re.split(r"(?=^--- !u!)", prefab, flags=re.M)
    kind = [re.match(r"--- !u!(\d+) &(-?\d+)", d) for d in docs]
    name = {k[2]: re.search(r"m_Name: (.*)", d)[1].strip("' ") for k, d in zip(kind, docs) if k[1] == "1"}
    count: dict[str, int] = {}
    key: dict[str, tuple[str, int]] = {}
    for k, d in zip(kind, docs):
        if k[1] == "198":
            g = re.search(r"m_GameObject: \{fileID: (-?\d+)", d)[1]
            key[g] = (name[g], count.get(name[g], 0))
            count[name[g]] = count.get(name[g], 0) + 1
    layers, used = spec.get("layers", {}), set()
    for i, (k, d) in enumerate(zip(kind, docs)):
        if k[1] not in ("198", "199"):
            continue
        n = key[re.search(r"m_GameObject: \{fileID: (-?\d+)", d)[1]]
        w = next((q for q in (n, n[0]) if q in layers), None)
        used.update({w, n[0]})
        o = layers.get(w, {})
        if k[1] == "198":
            if n[0] not in spec.get("keep", ()):
                d = recolour(d, spec["col"], o.get("tint"), hue)
            if "alpha" in o:
                d, c = re.subn(r"(startColor:\n(?:.*\n){3}      maxColor: \{r: [\d.]+, g: [\d.]+, b: [\d.]+, a: )[\d.]+", rf"\g<1>{o['alpha']}", d)
                assert c == 1, n
            if "life" in o:
                d, c = re.subn(r"(startLifetime:\n(?:.*\n){2}\s+scalar: )[\d.]+", rf"\g<1>{o['life']}", d)
                assert c == 1, n
            tiles = o.get("tiles")
            if tiles:
                d, c = re.subn(r"(\n    tilesX: )\d+(\n    tilesY: )\d+", rf"\g<1>{tiles[0]}\g<2>{tiles[1]}", d)
                assert c == 1
            if o.get("flat"):   # stands upright: no start angle, no spin
                d, c = re.subn(r"(\n    startRotation:\n      serializedVersion: 2\n      minMaxState: 0\n      scalar: )[\d.]+", r"\g<1>0", d)
                d, e = re.subn(r"(\n  RotationModule:\n    enabled: )1", r"\g<1>0", d)
                assert c == e == 1, n
            if "frame" in o:
                uv = d.index("\n  UVModule:")
                part, c = re.subn(r"(frameOverTime:\n      serializedVersion: 2\n      minMaxState: )\d(\n      scalar: )[\d.]+",
                                  rf"\g<1>0\g<2>{(o['frame'] + 0.02) / 9:.7f}", d[uv:], count=1)
                assert c == 1, n
                d = d[:uv] + part
        else:
            if n[0] in spec.get("off", ()):
                d = d.replace("  m_Enabled: 1\n", "  m_Enabled: 0\n", 1)
            if "order" in o:   # -1: behind the hero
                d, c = re.subn(r"m_SortingOrder: -?\d+", f"m_SortingOrder: {o['order']}", d)
                assert c == 1, n
            if o.get("flat"):
                d = re.sub(r"m_RenderMode: \d", "m_RenderMode: 0", d)
        docs[i] = d
    missing = {q for q in (*layers, *spec.get("off", ()), *spec.get("keep", ())) if q not in used}
    assert not missing, f"no such layers: {missing}"
    return head + "".join(docs)


def build(hero: str, skin: str, out: Path) -> None:
    """Writes the skin's effects into its own folder below `out` (content/native/heroes/<hero>/Assets/hotres)."""
    spec = FX[hero]
    old, new = f"Char_{hero}_S0_X0", f"Char_{hero}_{skin}"
    src_rel, dst_rel = f"char/char_{hero.lower()}_s0", f"char/char_{hero.lower()}_{skin[:2].lower()}"
    src = m.HOT / src_rel
    files = {re.search(r"^guid: (\w+)", p.read_text(encoding="utf-8"), re.M)[1]: p.with_suffix("") for p in src.rglob("*.meta")}
    done: dict[str, str] = {}
    painted, blended = set(), set()

    def clone(guid: str) -> str:
        if guid in done:
            return done[guid]
        p = files[guid]
        stem = p.stem.replace(old + "_", "")
        paint = spec["tex"].get(stem) if p.suffix in (".png", ".tga") else None
        rel = f"{dst_rel}/{p.relative_to(src).as_posix().replace(old, new)}"
        if paint:
            rel = rel.rsplit(".", 1)[0] + ".png"
        done[guid] = m.guid_of(rel)
        to = out / rel
        to.parent.mkdir(parents=True, exist_ok=True)
        if paint:
            painted.add(stem)
            paint(Image.open(p)).save(to, optimize=True)
        elif p.suffix in (".png", ".tga"):
            shutil.copyfile(p, to)
        else:
            s = p.read_text(encoding="utf-8")
            if p.suffix == ".prefab":
                s = restyle(s, spec["prefabs"].get(stem, dict(col=(1, 1, 1))), spec.get("hue", (0.42, 0.78)))
            if p.suffix == ".mat" and stem.rsplit("_", 1)[0] in spec["blend"]:
                s, n = re.subn(r"m_Shader: \{fileID: (200, guid: \w+|4800000, guid: d47d6863e06b05c40b8ebd2e81dd2aad), type: \d\}",   # both additive
                               "m_Shader: {fileID: 203, guid: 0000000000000000f000000000000000, type: 0}", s)   # Particles/Alpha Blended
                assert n == 1, stem
                blended.add(stem.rsplit("_", 1)[0])
            s = re.sub(r"guid: (\w{32})", lambda k: "guid: " + (clone(k[1]) if k[1] in files else k[1]), s)
            m.write_text(to, s.replace(old, new))
        meta = m.tmpl(f"{src_rel}/{p.relative_to(src).as_posix()}.meta").replace(old, new)
        meta = re.sub(r"^guid: \w+", "guid: " + done[guid], meta, count=1, flags=re.M)
        m.write_text(to.with_name(to.name + ".meta"), meta.replace("assets/hotres/" + src_rel, "assets/hotres/" + dst_rel))
        return done[guid]

    for fx in spec["prefabs"]:
        clone(next(g for g, p in files.items() if p.name == f"{old}_{fx}.prefab"))
    assert painted == set(spec["tex"]) and blended == spec["blend"], (set(spec["tex"]) - painted, spec["blend"] - blended)
    print(f"{new}: {len(spec['prefabs'])} effects, {len(done)} files, {len(painted)} repainted textures")
