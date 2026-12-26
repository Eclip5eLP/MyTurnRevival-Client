"""Makes the board's texture plate from the painting (reference.png, a 16:9 frame from the game camera).

The painting is kept as it is. Around it the plate is padded so 21:9 phones and 4:3 tablets (which keep
the 16:9 width and see more above and below) never look past the art: the pillars carry on up their slant,
a snowy header beam joins them, and the curtain hangs on above it in long folds. Everywhere else the edges
fade into a soft, darkening reflection, like the out-of-focus world around the stage.

    python plate.py        writes plate.png
"""
import os

import cv2
import numpy as np
from PIL import Image

from stage import PAD_X, PAD_Y, REF_H, REF_W

HERE = os.path.dirname(os.path.abspath(__file__))

# the pillars at the top of the painting: (x at row 0, dx per row) for their left and right edges
PILLAR_L = ((190, 0.34), (270, 0.30))
PILLAR_R = ((1455, -0.33), (1540, -0.37))
PILLAR_ROW = 6                  # a clean row of each pillar's wood, carried up along the grain
BEAM = (-24, -2)                # the header beam's rows above the painting; it hides the cut
CLOTH_ROWS = (145, 245)         # clean curtain folds below the garland, stretched up above the beam
CLOTH_COLS = (440, 1260)        # where those folds are plain cloth, with no drape trim or pillar
WOOD_EDGE = np.array([72, 42, 30], np.float32)


def edge(e, y):
    return e[0] + e[1] * y


def ping_pong(n, size, band):
    """Source index for each of size + 2 * n padded positions: the painting inside, and outside it a mirror
    of only the outer `band` pixels, bouncing back and forth, so nothing from deeper in gets copied out."""
    i = np.arange(-n, size + n)
    out = i.copy()
    lo, hi = i < 0, i >= size
    d = np.where(lo, -i - 1, i - size)
    bounce = np.abs((d % (2 * band)) - (band - 0.5)) - 0.5          # 0..band-1, back and forth
    bounce = (band - 1 - bounce).astype(int)
    out[lo] = bounce[lo]
    out[hi] = size - 1 - bounce[hi]
    return out


def reflect(img, band=48):
    """Pads with a mirror of the painting's outer band that blurs and darkens with distance from it."""
    p = img[ping_pong(PAD_Y, REF_H, band)][:, ping_pong(PAD_X, REF_W, band)]
    h, w = p.shape[:2]
    ys, xs = np.mgrid[0:h, 0:w].astype(np.float32)
    d = np.maximum.reduce([PAD_X - xs, xs - (PAD_X + REF_W - 1), PAD_Y - ys, ys - (PAD_Y + REF_H - 1),
                           np.zeros_like(xs)])
    out = p.copy()
    for sigma, lo in ((3, 0), (8, 20), (16, 60), (28, 120)):
        blurred = cv2.GaussianBlur(p, (0, 0), sigma)
        w8 = np.clip((d - lo) / 40, 0, 1)[..., None]
        out = out * (1 - w8) + blurred * w8
    shade = 1 - 0.45 * np.clip(d / 260, 0, 1)[..., None]
    return out * shade


def pillar(img, padded, left, right):
    """Carries a pillar up past the top along its slant, its grain continuing from PILLAR_ROW."""
    ys = np.arange(-PAD_Y, 0, dtype=np.float32)[:, None]
    xs = np.arange(-PAD_X, REF_W + PAD_X, dtype=np.float32)[None, :]
    lo, hi = edge(left, ys), edge(right, ys)
    u = (xs - lo) / (hi - lo)                                   # 0..1 across the pillar
    slope = left[1] + u * (right[1] - left[1])
    src_x = (xs - slope * (ys - PILLAR_ROW)).astype(np.float32)
    src_y = np.full_like(src_x, PILLAR_ROW)
    wood = cv2.remap(img, src_x, src_y, cv2.INTER_LINEAR, borderMode=cv2.BORDER_REFLECT)
    wood *= (1 - 0.25 * np.clip(-ys / PAD_Y, 0, 1))[..., None]
    inside = np.clip(np.minimum(xs - lo, hi - xs) + 0.5, 0, 1)[..., None]
    padded[:PAD_Y] = padded[:PAD_Y] * (1 - inside) + wood * inside


def curtain(img, padded):
    """Hangs curtain cloth above the beam between the pillars: the plain folds below the garland, stretched
    up (folds hang straight, so stretching them reads as longer cloth) and shaded where they meet a pillar."""
    k = np.arange(PAD_Y, 0, -1, dtype=np.float32)[:, None]     # rows above the painting, top row first
    ys = -k
    xs = np.arange(REF_W, dtype=np.float32)[None, :]
    lo, hi = edge(PILLAR_L[1], ys) - 2, edge(PILLAR_R[0], ys) + 2
    src_y = CLOTH_ROWS[0] + (k / PAD_Y) * (CLOTH_ROWS[1] - CLOTH_ROWS[0])
    c0, c1 = CLOTH_COLS
    t = (xs - (lo + hi) / 2) + (c0 + c1) / 2 - c0               # 1:1 across, centred on the plain folds
    span = c1 - c0
    src_x = c0 + np.abs((t % (2 * span)) - span)                # mirrored back at the plain area's ends
    src_x = c0 + span - src_x + c0                              # (keep the centre unmirrored)
    cloth = cv2.remap(img, src_x.astype(np.float32), np.broadcast_to(src_y, src_x.shape).astype(np.float32),
                      cv2.INTER_LINEAR)
    near = np.minimum(xs - lo, hi - xs)
    cloth *= ((1 - 0.3 * (k / PAD_Y)) * (1 - 0.35 * np.exp(-np.maximum(near, 0) / 45)))[..., None]
    inside = np.clip(near + 0.5, 0, 1)[..., None]
    band = padded[:PAD_Y, PAD_X:PAD_X + REF_W]
    padded[:PAD_Y, PAD_X:PAD_X + REF_W] = band * (1 - inside) + cloth * inside


def header_beam(img, padded):
    """A wooden beam joins the pillars just above the painting, with snow on it and a shadow under it."""
    b0, b1 = BEAM
    bh = b1 - b0
    xs = np.arange(-PAD_X, REF_W + PAD_X, dtype=np.float32)
    mid = (b0 + b1) / 2
    lo, hi = edge(PILLAR_L[1], mid) - 3, edge(PILLAR_R[0], mid) + 3
    # wood: the left pillar's grain, turned on its side
    u = (np.arange(bh, dtype=np.float32)[:, None] + 0.5) / bh
    along = np.abs(((xs[None, :] - lo) * 0.5) % 120 - 60) + 2    # ping-pong down the pillar, rows 2..62
    px = edge(PILLAR_L[0], along) + 6 + u * (edge(PILLAR_L[1], along) - edge(PILLAR_L[0], along) - 12)
    wood = cv2.remap(img, px.astype(np.float32), np.broadcast_to(along, px.shape).astype(np.float32),
                     cv2.INTER_LINEAR)
    wood *= (1.1 - 0.3 * u)[..., None]                          # lit on top, darker underneath
    wood[:2] = wood[:2] * 0.3 + WOOD_EDGE * 0.7
    wood[-2:] = wood[-2:] * 0.3 + WOOD_EDGE * 0.7
    inside = np.clip(np.minimum(xs - lo, hi - xs) + 0.5, 0, 1)[None, :, None]
    r0, r1 = PAD_Y + b0, PAD_Y + b1
    padded[r0:r1] = padded[r0:r1] * (1 - inside) + wood * inside
    # its shadow on the cloth just under it
    fall = (1 - np.arange(10, dtype=np.float32) / 10)[:, None, None] * 0.35 * inside
    padded[r1:r1 + 10] *= 1 - fall
    # a ridge of snow along the top: soft bumps, lilac where it turns away
    rng = np.random.default_rng(3)
    bumps = cv2.GaussianBlur(rng.normal(0, 1, (1, xs.size)).astype(np.float32), (0, 0), 14)[0]
    height = 6 + 4 * bumps / (np.abs(bumps).max() + 1e-6)
    snow, rim = np.array([236, 230, 240], np.float32), np.array([182, 168, 196], np.float32)
    for i in range(12):
        cover = (np.clip(height - i, 0, 1) * inside[0, :, 0])[:, None]
        tone = np.where(i >= height - 2, 0.55, 0.0)[:, None]
        r = r0 + 1 - i
        padded[r] = padded[r] * (1 - cover) + (snow * (1 - tone) + rim * tone) * cover


def make():
    img = np.asarray(Image.open(os.path.join(HERE, "reference.png")).convert("RGB")).astype(np.float32)
    padded = reflect(img)
    pillar(img, padded, *PILLAR_L)
    pillar(img, padded, *PILLAR_R)
    curtain(img, padded)
    header_beam(img, padded)
    padded[PAD_Y:PAD_Y + REF_H, PAD_X:PAD_X + REF_W] = img     # the painting itself, untouched
    return Image.fromarray(np.clip(np.rint(padded), 0, 255).astype(np.uint8))


if __name__ == "__main__":
    make().save(os.path.join(HERE, "plate.png"))
    print("wrote plate.png")
