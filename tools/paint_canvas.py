"""The canvas the Christmas skins are painted on: an original picture, enlarged, with colour masks (paint_squire_xmas.py, xmas_brush.py)."""
from __future__ import annotations

import cv2
import numpy as np
from PIL import Image, ImageDraw


def rgba(rgb: np.ndarray, a: np.ndarray) -> Image.Image:
    return Image.fromarray(np.dstack([np.clip(rgb, 0, 255), np.clip(a, 0, 1) * 255]).astype(np.uint8), "RGBA")


def step(x, a, b):
    t = np.clip((x - a) / (b - a), 0, 1)
    return t * t * (3 - 2 * t)


def ramp(t, stops):
    xs = np.linspace(0, 1, len(stops))
    return np.dstack([np.interp(t, xs, [s[c] for s in stops]) for c in range(3)])


class Canvas:
    """A picture enlarged z times; outlines are given in original pixels."""

    def __init__(self, im: Image.Image, z: int, pad: tuple[int, int, int, int], soft: float = 1.0):
        self.soft = soft * z
        l, t, r, b = pad
        big = Image.new("RGBA", (im.width + l + r, im.height + t + b))
        big.paste(im, (l, t))
        a = np.array(big).astype(np.float32)
        a[..., :3] *= a[..., 3:] / 255
        a = cv2.resize(a, None, fx=z, fy=z, interpolation=cv2.INTER_CUBIC if z > 1 else cv2.INTER_NEAREST)
        al = np.clip(a[..., 3:], 0, 255)
        self.rgb, self.a = np.clip(a[..., :3] / np.maximum(al, 1) * 255, 0, 255), al[..., 0]
        self.z, self.o = z, np.array((l, t), float)
        self.src = self.rgb.copy()
        hi, lo = self.src.max(-1), self.src.min(-1)
        self.lum, self.sat, self.rb = self.src @ np.array((0.3, 0.59, 0.11), np.float32), (hi - lo) / np.maximum(hi, 1), self.src[..., 0] - self.src[..., 2]
        self.done = np.zeros(self.a.shape, np.float32)

    def even(self, k):
        """The texture's compression frays the borders between colours: round them off."""
        w = cv2.GaussianBlur((self.a > 40).astype(np.float32), (0, 0), self.soft)
        return step(cv2.GaussianBlur(k.astype(np.float32) * (self.a > 40), (0, 0), self.soft) / np.maximum(w, 1e-3), 0.36, 0.62)

    def pt(self, p):
        return tuple((np.asarray(p, float) + self.o) * self.z)

    def poly(self, *polys, soft=0.6):
        im = Image.new("L", self.a.shape[::-1])
        for p in polys:
            ImageDraw.Draw(im).polygon([self.pt(q) for q in p], fill=255)
        k = np.array(im).astype(np.float32) / 255
        return cv2.GaussianBlur(k, (0, 0), soft * self.z) if soft else k

    def paint(self, mask, colour, claim=True):
        """Puts colour (picture) under mask where nothing was painted before."""
        k = mask * (1 - self.done)
        self.rgb = self.rgb * (1 - k[..., None]) + colour * k[..., None]
        if claim:
            self.done = np.maximum(self.done, step(mask, 0.3, 0.7))

    def tone(self, lo, hi):
        return np.clip((self.lum - lo) / (hi - lo), 0, 1)

    # materials of the original picture
    def blue(self):
        return self.even(step(self.sat, 0.28, 0.42) * step(-self.rb, 25, 50))

    def steel(self):
        return self.even(step(-self.rb, -8, 4) * (1 - step(self.sat, 0.42, 0.55)))

    def grey(self):
        return self.even(step(self.rb, -6, 2) * (1 - step(self.sat, 0.24, 0.32)) * (1 - step(self.lum, 140, 160)))

    def coords(self):
        yy, xx = np.mgrid[0:self.a.shape[0], 0:self.a.shape[1]].astype(np.float32)
        return xx / self.z - self.o[0], yy / self.z - self.o[1]

    def image(self) -> Image.Image:
        return rgba(self.rgb, self.a / 255)

    def soften(self, im: Image.Image, width: float) -> Image.Image:
        """The drawn piece as unsharp as the picture it goes on."""
        a = np.array(im).astype(np.float32)
        a[..., :3] *= a[..., 3:] / 255
        a = cv2.GaussianBlur(a, (0, 0), im.width / width * (0.42 if self.z > 1 else 0.5))
        return rgba(a[..., :3] / np.maximum(a[..., 3:], 1) * 255, a[..., 3] / 255)

    def stamp(self, im: Image.Image, centre, width: float, angle: float, behind=False, clip=None):
        """A drawn piece, `width` original pixels wide, turned clockwise by angle."""
        s = width * self.z / im.width
        art = im.resize((round(im.width * s), round(im.height * s)), Image.LANCZOS).rotate(-angle, Image.BICUBIC, expand=True)
        x, y = self.pt(centre)
        layer = Image.new("RGBA", self.a.shape[::-1])
        layer.paste(art, (round(x - art.width / 2), round(y - art.height / 2)))
        if clip is not None:
            layer.putalpha(Image.fromarray((np.array(layer.getchannel("A")) * clip).astype(np.uint8)))
        under, over = (layer, self.image()) if behind else (self.image(), layer)
        under.alpha_composite(over)
        v = np.array(under).astype(np.float32)
        self.rgb, self.a = v[..., :3], v[..., 3]


# ---- new pieces -------------------------------------------------------------------------------------------------------------------
