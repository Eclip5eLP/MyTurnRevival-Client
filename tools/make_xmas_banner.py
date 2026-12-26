r"""Pictures of the Christmas event: the summon banner "Winter Carol" (background, title, ribbon) and the boss window of the Dread Evergreen.

Reads  the imported project (the castle of the first featured banner, original titles, ribbon and font) and the portraits of
       paint_xmas_event.py.
Writes content/native/pictures/SglPic_DrawCard/SglPic_DrawCard_XMAS_*.png and SglPic_Event/SglPic_Event_{Role,Floor}_10000025.png;
       tools\pipeline.ps1 own copies them into the Unity project.

    python tools/make_xmas_banner.py
"""
from __future__ import annotations

import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_char_art as m  # noqa: E402
from paint_canvas import step  # noqa: E402

NATIVE = m.ROOT / "content/native"
OUT = NATIVE / "pictures"
DRAW = m.HOT / "sglpic/sglpic_drawcard"
EVENT = m.HOT / "sglpic/sglpic_event"
FONT = m.HOT / "ui/ui_maincommon/UI_Common_Font_Bold_SC.ttf"
BOSS = "10000025"
TITLES = {"": "冬夜颂歌", "_en": "Winter Carol"}  # the client shows every other language the English pictures (LanguageMgr.GetLanguage)
TIPS = {"": "30 / 60 / 90 次召唤赠送圣诞皮肤!", "_en": "Free skin at 30 / 60 / 90 summons!"}


# ---- the castle on a winter's night -----------------------------------------------------------------------------------------------------
def castle() -> np.ndarray:
    """The castle scene at banner size without its hero: the left part comes from the event picture of the same painting."""
    big = np.array(Image.open(DRAW / "SglPic_DrawCard_EP1_BG.png").convert("RGB"))
    small = np.array(Image.open(EVENT / "SglPic_Event_Floor_10000001.png").convert("RGB"))[8:-8, 8:-8]
    s = cv2.SIFT_create(4000)
    gray = lambda a: cv2.cvtColor(a, cv2.COLOR_RGB2GRAY)
    (ks, ds), (kb, db) = s.detectAndCompute(gray(small), None), s.detectAndCompute(gray(big), None)
    q = [x for x, y in cv2.BFMatcher().knnMatch(ds, db, k=2) if x.distance < 0.7 * y.distance]
    M, _ = cv2.estimateAffinePartial2D(np.float32([ks[x.queryIdx].pt for x in q]), np.float32([kb[x.trainIdx].pt for x in q]), ransacReprojThreshold=2)
    h, w = big.shape[:2]
    fill = cv2.warpAffine(small, M, (w, h), flags=cv2.INTER_CUBIC, borderMode=cv2.BORDER_REFLECT).astype(np.float32)
    part = (slice(150, 560), slice(980, 1500))                                       # same light on both
    fill = np.clip((fill - fill[part].mean((0, 1))) / fill[part].std((0, 1)) * big[part].std((0, 1)) + big[part].mean((0, 1)), 0, 255)
    k = np.clip((np.mgrid[0:h, 0:w][1] - 900) / 120, 0, 1)[..., None]
    return fill * (1 - k) + big * k


def winter(a: np.ndarray, seed: int = 24) -> np.ndarray:
    """Night, snow on what faces up, light in the windows."""
    h, w = a.shape[:2]
    rng = np.random.default_rng(seed)
    lum = a @ np.array((0.3, 0.59, 0.11))
    soft = cv2.GaussianBlur(lum, (0, 0), 1.6)
    low = cv2.GaussianBlur(lum, (0, 0), 24)
    up = cv2.GaussianBlur(np.clip(np.roll(soft, -3, 0) - np.roll(soft, 5, 0), -60, 60), (0, 0), 1.0)
    yy, xx = np.mgrid[0:h, 0:w]
    ground = np.clip((yy / h - 0.16) / 0.2, 0, 1)
    edge = step(-up, 7, 24) * ground                                                  # lighter above, darker below: an upper edge
    roof = step(a[..., 2] - a[..., 0], 34, 74) * step(soft - low, -10, 26) * ground    # the blue roofs
    snow = np.clip(edge * 0.55 + roof * 0.72, 0, 0.86)[..., None]
    grade = lum[..., None] / 255
    night = np.array((22, 26, 62)) * (1 - grade) + (np.array((96, 124, 190)) * (1 - grade) + np.array((226, 232, 246)) * grade) * grade * 1.12
    out = night * 0.66 + a * np.array((0.7, 0.8, 1.04)) * 0.34
    out = 255 * (out / 255) ** 1.32 * 1.16
    out = out * (1 - snow) + (np.array((112, 142, 206)) * (1 - grade) + np.array((240, 246, 255)) * grade) * snow
    glow = np.zeros((h, w), np.float32)                                               # small warm windows where the walls are
    wall = (step(np.abs(up), 0, 9) < 0.7) & (soft > 96) & (soft < 196) & (yy > h * 0.24) & (yy < h * 0.92) & (roof < 0.25)
    ys, xs = np.nonzero(wall)
    for i in rng.choice(len(ys), 240, replace=False):
        x, y, s = int(xs[i]), int(ys[i]), 1 + 1.6 * ys[i] / h
        cv2.rectangle(glow, (x, y), (x + round(s), y + round(2.2 * s)), float(rng.uniform(0.6, 1)), -1)
    halo = np.clip(cv2.GaussianBlur(glow, (0, 0), 9) * 5 + cv2.GaussianBlur(glow, (0, 0), 3) * 1.6, 0, 1)[..., None]
    out = out + np.array((250, 150, 60)) * halo * 0.55
    k = np.clip(cv2.GaussianBlur(glow, (0, 0), 0.7) * 1.2, 0, 1)[..., None]
    return np.clip(out * (1 - k) + np.array((255, 214, 130)) * k, 0, 255)


def flakes(w: int, h: int, n: int, size: float, seed: int, blur: float) -> np.ndarray:
    rng = np.random.default_rng(seed)
    a = np.zeros((h, w), np.uint8)
    for x, y, r in zip(rng.uniform(0, w, n), rng.uniform(0, h, n), size * (0.35 + 0.65 * rng.random(n) ** 2)):
        cv2.circle(a, (int(x * 16), int(y * 16)), int(r * 16), int(rng.uniform(120, 240)), -1, cv2.LINE_AA, 4)
    return cv2.GaussianBlur(a.astype(np.float32) / 255, (0, 0), blur)


def hero(name: str, scale: float, light=(1, 1, 1)) -> Image.Image:
    im = Image.open(NATIVE / f"{name}_xmas_portrait.png").convert("RGBA")
    im = im.resize((round(im.width * scale), round(im.height * scale)), Image.LANCZOS)
    a = np.array(im).astype(np.float32)
    a[..., :3] *= np.array(light)
    return Image.fromarray(a.clip(0, 255).astype(np.uint8))


def background() -> Image.Image:
    a = winter(castle())
    h, w = a.shape[:2]
    yy, xx = np.mgrid[0:h, 0:w]
    a = a * (1 - 0.34 * step(np.hypot((xx - w * 0.6) / w, (yy - h * 0.45) / h * 0.8), 0.24, 0.62))[..., None]    # vignette
    shine = np.exp(-(((xx - 560) / 420) ** 2 + ((yy - 300) / 300) ** 2))[..., None]     # warm light behind the hero
    a = a + np.array((190, 96, 50)) * shine * 0.42
    k = flakes(w, h, 190, 4, 3, 1.4)[..., None] * 0.75
    a = a * (1 - k) + np.array((236, 242, 255)) * k
    out = Image.fromarray(a.clip(0, 255).astype(np.uint8)).convert("RGBA")
    # one hero in the left third, as on every original banner: the title, the cards and the buttons lie over the rest.
    # The tree stands behind her as scenery (and covers the part of the painting that had to be made up)
    for name, s, x, y, light in (("forestwarden", 0.84, -120, -44, (0.66, 0.68, 0.86)), ("druid", 1.04, -130, 34, (1, 0.98, 0.98))):
        im = hero(name, s, light)
        layer = Image.new("RGBA", out.size)
        layer.paste(im, (x, y))
        shadow = Image.new("RGBA", out.size, (16, 10, 34, 0))
        shadow.putalpha(layer.getchannel("A").filter(ImageFilter.GaussianBlur(16)).point(lambda v: v * 55 // 100))
        out.alpha_composite(shadow)
        out.alpha_composite(layer)
    a = np.array(out.convert("RGB")).astype(np.float32)
    a *= (1 - 0.5 * step(yy / h, 0.78, 1.06) - 0.22 * step(-xx / w, -0.07, 0.0))[..., None]
    k = np.clip(flakes(w, h, 46, 8, 9, 2.6) * 0.8 + flakes(w, h, 90, 3.4, 10, 0.8) * 0.8, 0, 1)[..., None]
    a = a * (1 - k) + np.array((246, 249, 255)) * k
    return Image.fromarray(a.clip(0, 255).astype(np.uint8))


# ---- lettering ----------------------------------------------------------------------------------------------------------------------------
def letters(size: tuple[int, int], text: str, box: tuple[int, int, int, int], px: int, fill, line=None, glow=None, space: float = 0.0, slant: float = 0.0, heavy: float = 0.0, tall: float = 1.0) -> Image.Image:
    """Text centred in box (at most px high letters, smaller if it does not fit). fill: colours from top to bottom; line: (colour, width); glow: (colour, blur, strength, dy)."""
    z = 4
    while True:
        f = ImageFont.truetype(str(FONT), px * z)
        gap = space * px * z
        wide = sum(f.getlength(ch) for ch in text) + gap * (len(text) - 1)
        if wide + (line[1] * 2 * z if line else 0) <= (box[2] - box[0]) * z:
            break
        px -= 1
    im = Image.new("L", (size[0] * z, size[1] * z))
    d = ImageDraw.Draw(im)
    x = (box[0] + box[2]) / 2 * z - wide / 2
    for ch in text:
        d.text((x, (box[1] + box[3]) / 2 * z), ch, font=f, fill=255, anchor="lm", stroke_width=round(heavy * z))
        x += f.getlength(ch) + gap
    a = np.array(im)
    if slant or tall != 1:
        cy = (box[1] + box[3]) / 2 * z
        a = cv2.warpAffine(a, np.float32([[1, -slant, slant * cy], [0, tall, cy * (1 - tall)]]), (a.shape[1], a.shape[0]), flags=cv2.INTER_LINEAR)
    ys = np.nonzero(a.max(1) > 128)[0]
    t = np.clip((np.arange(a.shape[0]) - ys[0]) / max(1, ys[-1] - ys[0]), 0, 1)
    col = np.column_stack([np.interp(t, np.linspace(0, 1, len(fill)), [c[i] for c in fill]) for i in range(3)])[:, None].repeat(a.shape[1], 1)
    down = lambda q: cv2.resize(q.astype(np.float32), size, interpolation=cv2.INTER_AREA)
    k = down(a) / 255
    layers = []
    if line:
        r = round(line[1] * z)
        layers.append((down(cv2.dilate(a, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1, 2 * r + 1)))) / 255, np.array(line[0], np.float32)))
    if glow:
        base = layers[0][0] if layers else k
        g = np.clip(cv2.GaussianBlur(np.roll(base, glow[3], 0), (0, 0), glow[1]) * glow[2], 0, 1)
        layers.insert(0, (g, np.array(glow[0], np.float32)))
    layers.append((k, down(col)))
    rgb, al = np.zeros((size[1], size[0], 3), np.float32), np.zeros((size[1], size[0]), np.float32)
    for q, c in layers:
        o = q + al * (1 - q)
        rgb = (c * q[..., None] + rgb * (al * (1 - q))[..., None]) / np.maximum(o, 1e-4)[..., None]
        al = o
    return Image.fromarray(np.dstack([rgb.clip(0, 255), al * 255]).astype(np.uint8))


def title(lang: str) -> Image.Image:
    """The original title picture with another name; its second line ("every 10 summons: Silver Hero") stays."""
    size, cut = (482, 175), 122
    out = Image.new("RGBA", size)
    red = ((112, 14, 26), (176, 22, 32), (226, 40, 44))
    if not lang:
        out.alpha_composite(letters(size, TITLES[lang], (8, 6, 474, 114), 104, red, ((255, 252, 250), 2.6), ((20, 8, 14), 4, 0.75, 2), 0.03, heavy=1.7, tall=1.08))
    else:
        out.alpha_composite(letters(size, TITLES[lang], (10, 20, 472, 104), 62, red, ((240, 238, 240), 2.6), ((10, 8, 14), 4, 0.8, 3), 0.04, heavy=0.6))
    old = Image.open(DRAW / f"SglPic_DrawCard_EP6_6_Title{lang}.png").convert("RGBA")
    out.alpha_composite(old.crop((0, cut, *size)), (0, cut))
    return out


def ribbon(lang: str) -> Image.Image:
    """The orange ribbon under the featured cards with a line of its own."""
    im = np.array(Image.open(DRAW / "SglPic_DrawCard_UP_Tip.png").convert("RGBA")).astype(np.float32)
    x0, x1 = 34, im.shape[1] - 34
    rows = im[6:36]                                                                  # the band without its writing: its brightest column mix per row
    clean = np.percentile(rows[:, x0:x1, :3], 66, axis=1)[:, None]
    along = cv2.GaussianBlur(np.percentile(rows[..., :3], 80, axis=0)[None].astype(np.float32), (0, 0), 26)
    band = clean * (along / along.mean((0, 1)))
    k = np.zeros((30, im.shape[1], 1), np.float32)
    k[:, x0 + 20:x1 - 20] = 1
    k = cv2.GaussianBlur(k, (0, 0), 5)[..., None] * (rows[..., 3:] / 255)
    im[6:36, :, :3] = rows[..., :3] * (1 - k) + band * k
    out = Image.fromarray(im.clip(0, 255).astype(np.uint8))
    out.alpha_composite(letters(out.size, TIPS[lang], (68, 3, 370, 38), 21, ((150, 62, 14), (120, 44, 10)), None, ((255, 236, 170), 1.2, 0.9, 1), 0.0, heavy=0.1))
    return out


# ---- the boss's window --------------------------------------------------------------------------------------------------------------------
def boss() -> None:
    w, h = 976, 596
    frame = np.array(Image.open(EVENT / "SglPic_Event_Floor_10000001.png").convert("RGBA")).astype(np.float32)
    part = winter(frame[..., :3], 31)
    k = np.clip(flakes(w, h, 120, 3, 5, 0.9) + flakes(w, h, 26, 7, 6, 2.2) * 0.7, 0, 1)[..., None]
    part = part * (1 - k) + np.array((244, 248, 255)) * k
    out = frame.copy()                                                                # the original's border stays
    out[7:-7, 7:-7, :3] = part[7:-7, 7:-7]
    Image.fromarray(out.clip(0, 255).astype(np.uint8)).save(OUT / f"SglPic_Event/SglPic_Event_Floor_{BOSS}.png")
    im = Image.open(NATIVE / "forestwarden_xmas_portrait.png").convert("RGBA")
    im = im.crop(im.getbbox())
    s = 690 / im.height
    im = im.resize((round(im.width * s), 690), Image.LANCZOS)
    role = Image.new("RGBA", (792, 660))
    role.paste(im, ((792 - im.width) // 2, 0))
    role.save(OUT / f"SglPic_Event/SglPic_Event_Role_{BOSS}.png")


if __name__ == "__main__":
    (OUT / "SglPic_DrawCard").mkdir(parents=True, exist_ok=True)
    background().save(OUT / "SglPic_DrawCard/SglPic_DrawCard_XMAS_BG.png", optimize=True)
    for lang_ in TITLES:
        title(lang_).save(OUT / f"SglPic_DrawCard/SglPic_DrawCard_XMAS_Title{lang_}.png")
        ribbon(lang_).save(OUT / f"SglPic_DrawCard/SglPic_DrawCard_XMAS_Tip{lang_}.png")
    boss()
