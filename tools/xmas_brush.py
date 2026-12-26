"""Drawing kit of the Christmas event (paint_xmas_event.py, make_xmas_banner.py): small pieces in the style of the game's battle sprites -
flat colour, one hard shadow tone, a small light, a thin dark-brown ink line. Everything is drawn large and scaled down onto the picture.
"""
from __future__ import annotations

import cv2
import numpy as np
from PIL import Image, ImageDraw

from paint_canvas import Canvas, ramp, step

INK = (50, 34, 40)
FIR = ((20, 44, 46), (34, 78, 64), (62, 116, 80), (98, 152, 98))
CRIMSON = ((66, 20, 36), (124, 34, 48), (176, 52, 56), (206, 88, 78))
WINE = ((36, 14, 28), (72, 24, 40), (112, 36, 50))
GOLD = ((122, 74, 44), (190, 132, 66), (236, 190, 104), (252, 230, 168))
SNOW = ((132, 150, 182), (190, 204, 222), (238, 242, 246), (252, 252, 250))
ICE = ((36, 84, 150), (62, 146, 206), (140, 216, 240), (240, 253, 255))
PLUM = ((40, 34, 66), (70, 62, 112), (112, 106, 160), (160, 156, 200))
CANDY_W = ((120, 112, 128), (192, 186, 194), (240, 236, 232))
CANDY_R = ((74, 22, 36), (150, 40, 50), (202, 70, 68))


class Look:
    """How the pieces are finished: battle sprites have a dark thin line and hard shadows, the big portraits a warm brown line and blended tones."""
    ink, tone = INK, 0.0


def look(big: bool) -> None:
    Look.ink, Look.tone = ((98, 52, 50), 1.0) if big else (INK, 0.0)


def blank(n: int, m: int | None = None) -> np.ndarray:
    return np.zeros((m or n, n), np.uint8)


def compose(size, layers) -> Image.Image:
    """[(mask 0..1, colour)] from back to front."""
    h, w = size
    rgb, a = np.zeros((h, w, 3), np.float32), np.zeros((h, w), np.float32)
    for m_, col in layers:
        m_ = m_.astype(np.float32)
        out = m_ + a * (1 - m_)
        rgb = (np.array(col, np.float32) * m_[..., None] + rgb * (a * (1 - m_))[..., None]) / np.maximum(out, 1e-4)[..., None]
        a = out
    return Image.fromarray(np.dstack([np.clip(rgb, 0, 255), a * 255]).astype(np.uint8), "RGBA")


def aa(m: np.ndarray, s: float = 1.2) -> np.ndarray:
    return cv2.GaussianBlur(m.astype(np.float32) / max(1, m.max()), (0, 0), s)


def ta(m: np.ndarray, body: np.ndarray, k: float = 0.05) -> np.ndarray:
    """A light or shadow tone inside `body`: hard edge, or blended in the portraits."""
    if not Look.tone:
        return aa(m)
    return cv2.GaussianBlur(m.astype(np.float32) / 255, (0, 0), m.shape[0] * k) * aa(body)


def grow(m: np.ndarray, r: int) -> np.ndarray:
    return cv2.dilate(m, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (2 * r + 1, 2 * r + 1)))


def bauble(stops=CRIMSON, n: int = 260, band=None) -> Image.Image:
    c, r, ink = n // 2, int(n * 0.36), int(n * 0.045)
    cy = int(n * 0.56)
    ball, lit, glint, cap = blank(n), blank(n), blank(n), blank(n)
    cv2.circle(ball, (c, cy), r, 255, -1, cv2.LINE_AA)
    cv2.circle(lit, (c + int(r * 0.2), cy - int(r * 0.2)), int(r * 0.86), 255, -1, cv2.LINE_AA)
    lit = cv2.bitwise_and(lit, ball)
    cv2.ellipse(glint, (c + int(r * 0.34), cy - int(r * 0.42)), (int(r * 0.24), int(r * 0.13)), 40, 0, 360, 255, -1, cv2.LINE_AA)
    cv2.rectangle(cap, (c - int(r * 0.26), cy - int(r * 1.24)), (c + int(r * 0.26), cy - int(r * 0.88)), 255, -1)
    L = [(aa(grow(cv2.bitwise_or(ball, cap), ink)), Look.ink), (aa(cap), GOLD[2]), (aa(ball), stops[1]), (ta(lit, ball), stops[2])]
    if band:
        b = blank(n)
        cv2.ellipse(b, (c, cy - int(r * 0.12)), (int(r * 1.05), int(r * 0.34)), 0, 10, 170, 255, int(r * 0.2), cv2.LINE_AA)
        b = cv2.bitwise_and(b, ball)
        L += [(aa(b), band[1]), (aa(cv2.bitwise_and(b, lit)), band[2])]
    return compose((n, n), L + [(aa(glint) * 0.9, (255, 246, 236))])


def star(n: int = 420) -> Image.Image:
    c, R, r = n / 2, n * 0.43, n * 0.2
    pt = [(c + (R if i % 2 == 0 else r) * np.sin(i * np.pi / 5), c + n * 0.02 - (R if i % 2 == 0 else r) * np.cos(i * np.pi / 5)) for i in range(10)]
    body = blank(n)
    cv2.fillPoly(body, [np.int32(pt)], 255, cv2.LINE_AA)
    L = [(aa(grow(body, int(n * 0.034))), Look.ink), (aa(body), GOLD[2])]
    for i in range(10):                                                              # facets: the side away from the light is darker
        f = blank(n)
        cv2.fillPoly(f, [np.int32([(c, c + n * 0.02), pt[i], pt[(i + 1) % 10]])], 255, cv2.LINE_AA)
        L.append((aa(f, 0.8), GOLD[3] if i in (0, 2) else GOLD[2] if i in (1, 8, 4) else GOLD[1]))
    return compose((n, n), L)


def bell(n: int = 260) -> Image.Image:
    c = n // 2
    ys = np.linspace(0, 1, 40)
    prof = n * (0.09 + 0.17 * np.sqrt(ys) + 0.13 * ys ** 6)
    y = n * (0.2 + 0.5 * ys)
    body = blank(n)
    cv2.fillPoly(body, [np.int32([*zip(c - prof, y), *zip((c + prof)[::-1], y[::-1])])], 255, cv2.LINE_AA)
    cl, sh, rim, lg = blank(n), blank(n), blank(n), blank(n)
    cv2.circle(cl, (c, int(n * 0.75)), int(n * 0.085), 255, -1, cv2.LINE_AA)
    cv2.circle(cl, (c, int(n * 0.17)), int(n * 0.055), 255, -1, cv2.LINE_AA)
    cv2.fillPoly(sh, [np.int32([*zip(c - prof, y), *zip((c - prof * 0.15)[::-1], y[::-1])])], 255, cv2.LINE_AA)
    cv2.rectangle(rim, (0, int(n * 0.6)), (n, int(n * 0.64)), 255, -1)
    cv2.line(lg, (int(c + n * 0.1), int(n * 0.3)), (int(c + n * 0.15), int(n * 0.52)), 255, int(n * 0.035), cv2.LINE_AA)
    return compose((n, n), [(aa(grow(cv2.bitwise_or(body, cl), int(n * 0.045))), Look.ink), (aa(cl), GOLD[1]), (aa(body), GOLD[2]), (ta(sh, body), GOLD[1]),
                            (aa(cv2.bitwise_and(rim, body)), GOLD[0]), (aa(lg), GOLD[3])])


def flower(n: int = 300, stops=CRIMSON) -> Image.Image:
    """Poinsettia: six pointed petals, a darker row behind."""
    c, L, all_ = n / 2, [], blank(n)

    def petal(a, R, w):
        m_ = blank(n)
        u, v = np.array((np.cos(a), np.sin(a))), np.array((-np.sin(a), np.cos(a)))
        p = [c + u * R * t + v * w * s for t, s in ((0.05, 0), (0.35, 0.8), (0.55, 1), (0.78, 0.62), (1, 0), (0.78, -0.62), (0.55, -1), (0.35, -0.8))]
        cv2.fillPoly(m_, [np.int32(p)], 255, cv2.LINE_AA)
        half = blank(n)
        cv2.fillPoly(half, [np.int32([p[0], p[1], p[2], p[3], p[4]])], 255, cv2.LINE_AA)
        return m_, half
    for ring, (R, w, k) in enumerate(((n * 0.45, n * 0.12, 0), (n * 0.34, n * 0.11, 1))):
        for i in range(6):
            m_, half = petal(i * np.pi / 3 + ring * np.pi / 6 - 0.3, R, w)
            all_ = cv2.bitwise_or(all_, m_)
            L += [(aa(grow(m_, 3)), stops[0]), (aa(m_), stops[1 + k]), (aa(half), stops[k] if k == 0 else stops[1])]
    for dx, dy in ((-0.045, 0), (0.04, -0.03), (0.02, 0.045)):
        d = blank(n)
        cv2.circle(d, (int(c + n * dx), int(c + n * dy)), int(n * 0.045), 255, -1, cv2.LINE_AA)
        L += [(aa(grow(d, 3)), GOLD[0]), (aa(d), GOLD[2])]
    return compose((n, n), [(aa(grow(all_, int(n * 0.035))), Look.ink), *L])


def holly(n: int = 300, berries: int = 3) -> Image.Image:
    leaf = [(0, 0), (0.09, -0.12), (0.2, -0.08), (0.3, -0.17), (0.4, -0.1), (0.52, -0.1), (0.4, 0.03), (0.36, 0.12), (0.26, 0.07), (0.16, 0.13), (0.09, 0.05)]
    L, all_ = [], blank(n)
    for s, ang in ((-1, 0.25), (1, 0.25)):
        p = [(n * (0.5 + s * (x * np.cos(ang) - y * np.sin(ang)) * 0.92), n * (0.55 + (-x * np.sin(ang) + y * np.cos(ang)) * 0.92)) for x, y in leaf]
        m_, h = blank(n), blank(n)
        cv2.fillPoly(m_, [np.int32(p)], 255, cv2.LINE_AA)
        cv2.fillPoly(h, [np.int32(p[:6])], 255, cv2.LINE_AA)
        all_ = cv2.bitwise_or(all_, m_)
        L += [(aa(m_), FIR[1]), (aa(h), FIR[2] if s < 0 else FIR[3])]
    for x, y in ((0.43, 0.6), (0.56, 0.61), (0.5, 0.5))[:berries]:
        b, g = blank(n), blank(n)
        cv2.circle(b, (int(n * x), int(n * y)), int(n * 0.078), 255, -1, cv2.LINE_AA)
        cv2.circle(g, (int(n * (x + 0.022)), int(n * (y - 0.026))), int(n * 0.024), 255, -1, cv2.LINE_AA)
        all_ = cv2.bitwise_or(all_, b)
        L += [(aa(grow(b, 4)), Look.ink), (aa(b), CRIMSON[2]), (aa(g), (250, 206, 190))]
    return compose((n, n), [(aa(grow(all_, int(n * 0.03))), Look.ink), *L])


def bow(n: int = 320, stops=CRIMSON) -> Image.Image:
    f = lambda pts: [np.int32([(n * x, n * y) for x, y in pts])]
    parts = [([(0.48, 0.5), (0.3, 0.92), (0.4, 0.86), (0.47, 0.94), (0.54, 0.54)], 1), ([(0.52, 0.5), (0.7, 0.92), (0.6, 0.86), (0.53, 0.94), (0.46, 0.54)], 1),
             ([(0.5, 0.46), (0.3, 0.24), (0.1, 0.26), (0.06, 0.46), (0.12, 0.62), (0.3, 0.62)], 2), ([(0.5, 0.46), (0.7, 0.24), (0.9, 0.26), (0.94, 0.46), (0.88, 0.62), (0.7, 0.62)], 2),
             ([(0.48, 0.47), (0.3, 0.36), (0.19, 0.42), (0.2, 0.54), (0.32, 0.55)], 1), ([(0.52, 0.47), (0.7, 0.36), (0.81, 0.42), (0.8, 0.54), (0.68, 0.55)], 1),
             ([(0.42, 0.38), (0.58, 0.38), (0.6, 0.57), (0.4, 0.57)], 3)]
    L, all_ = [], blank(n)
    for p, t in parts:
        m_ = blank(n)
        cv2.fillPoly(m_, f(p), 255, cv2.LINE_AA)
        all_ = cv2.bitwise_or(all_, m_)
        L += [(aa(grow(m_, 3)), stops[0]), (aa(m_), stops[t])]
    return compose((n, n), [(aa(grow(all_, int(n * 0.03))), Look.ink), *L])


# ---- strokes that follow the figure ------------------------------------------------------------------------------------------------
def curve(pts, n: int = 200) -> np.ndarray:
    """Catmull-Rom through the points, evenly spaced."""
    p = np.array([2 * np.subtract(pts[0], 0) - pts[1], *pts, 2 * np.subtract(pts[-1], 0) - pts[-2]], float)
    out = []
    for i in range(1, len(p) - 2):
        t = np.linspace(0, 1, 40, endpoint=False)[:, None]
        a, b, c, d = p[i - 1:i + 3]
        out.append(0.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t ** 2 + (3 * b - a - 3 * c + d) * t ** 3))
    q = np.vstack([*out, p[-2:-1]])
    s = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(q, axis=0).T))])
    u = np.linspace(0, s[-1], n)
    return np.column_stack([np.interp(u, s, q[:, k]) for k in (0, 1)])


class Fig(Canvas):
    """Canvas with hue masks and the event's strokes; positions and widths are in original pixels."""

    def __init__(self, *a, **k):
        super().__init__(*a, **k)
        h = cv2.cvtColor(np.clip(self.src, 0, 255).astype(np.uint8), cv2.COLOR_RGB2HSV)
        self.hue = h[..., 0].astype(np.float32) * 2

    def hues(self, a, b, sat=0.2, soft=10):
        return self.even(step(self.hue, a - soft, a) * (1 - step(self.hue, b, b + soft)) * step(self.sat, sat - 0.06, sat + 0.04))

    def lay(self, layers, clip=None):
        """Composites [(mask, colour)] over the picture (canvas pixels), as soft as the picture itself."""
        rgb, a = self.rgb, self.a / 255
        for m_, col in layers:
            m_ = cv2.GaussianBlur(m_.astype(np.float32), (0, 0), 0.32 * self.soft)
            if clip is not None:
                m_ = m_ * clip
            out = m_ + a * (1 - m_)
            rgb = (np.asarray(col, np.float32) * m_[..., None] + rgb * (a * (1 - m_))[..., None]) / np.maximum(out, 1e-4)[..., None]
            a = out
        self.rgb, self.a = rgb, a * 255

    def snow(self, pts, r, seed=0, over=0.35, ink=Look.ink):
        """A lying heap of snow along the points: round lumps, flat blue shadow at its lower edge."""
        rng = np.random.default_rng(seed)
        q = curve(pts, 160)
        ln = np.hypot(*np.diff(q, axis=0).T).sum()
        m_ = np.zeros(self.a.shape, np.uint8)
        k = max(3, int(ln / (r * 0.95)))
        for i in range(k + 1):
            t = i / k
            x, y = q[int(t * 159)]
            rr = r * (0.55 + 0.45 * np.sin(np.pi * np.clip(t * 0.9 + 0.05, 0, 1)) ** 0.6) * rng.uniform(0.86, 1.16)
            px, py = self.pt((x, y - r * over))
            cv2.ellipse(m_, (int(px * 16), int(py * 16)), (int(rr * 1.1 * self.z * 16), int(rr * 0.82 * self.z * 16)), 0, 0, 360, 255, -1, cv2.LINE_AA, 4)
            if rng.random() < 0.42 and 0.12 < t < 0.88:                               # a tongue hanging over the edge
                w, h = rr * rng.uniform(0.36, 0.5), rr * rng.uniform(0.9, 1.35)
                px, py = self.pt((x, y + h * 0.35))
                cv2.ellipse(m_, (int(px * 16), int(py * 16)), (int(w * self.z * 16), int(h * self.z * 16)), 0, 0, 360, 255, -1, cv2.LINE_AA, 4)
        up = np.zeros_like(m_)
        d = max(1, int(r * 0.42 * self.z))
        up[:-d] = m_[d:]
        up = cv2.bitwise_and(up, m_)
        line = max(1, round(self.z * (0.75 if self.z > 1 else 1.8)))
        up = up / 255
        if self.z == 1:                                                               # portraits: blended, with a bluish line
            up = cv2.GaussianBlur(up, (0, 0), r * 0.22) * (m_ / 255)
        self.lay([(grow(m_, line) / 255, ink or ((104, 104, 142) if self.z == 1 else Look.ink)), (m_ / 255, SNOW[1]), (up, SNOW[2])])

    def fur(self, pts, r, seed=0, clip=None):
        """A band of white fur along the points: short pointed tufts, thinner towards both ends."""
        rng = np.random.default_rng(seed)
        q = curve(pts, 600)
        d = np.gradient(q, axis=0)
        nrm = np.column_stack([-d[:, 1], d[:, 0]]) / np.maximum(np.hypot(*d.T), 1e-6)[:, None]
        ln = np.hypot(*np.diff(q, axis=0).T).sum()
        u = np.linspace(0, ln, 600)
        taper = np.clip(np.minimum(u, ln - u) / (2.6 * r), 0, 1) ** 0.5

        def side(sgn, k):
            f, t = np.zeros(600), 0.0
            while t < ln:                                                             # one tuft: rises slowly, ends in a point
                w, h = r * rng.uniform(1.1, 2.0), rng.uniform(0.16, 0.42)
                i = (u >= t) & (u < t + w)
                f[i] = h * ((u[i] - t) / w) ** 1.6
                t += w
            return q + sgn * nrm * (r * taper * (k + f))[:, None]
        mask = lambda x, y: cv2.fillPoly(np.zeros(self.a.shape, np.uint8), [np.int32(np.array([self.pt(v) for v in np.vstack([x, y[::-1]])]) * 16)], 255, cv2.LINE_AA, 4)
        m_ = mask(side(1, 0.8), side(-1, 0.8))
        off = np.array((0.16 * r, -0.3 * r))
        up = mask(side(1, 0.5) + off, side(-1, 0.5) + off) / 255 * (m_ / 255)
        if self.z == 1:
            up = cv2.GaussianBlur(up, (0, 0), r * 0.3) * (m_ / 255)
        line = max(1, round(self.z * (0.55 if self.z > 1 else 1.2)))
        self.lay([(grow(m_, line) / 255, (150, 118, 124) if self.z == 1 else (92, 66, 76)), (m_ / 255, (218, 212, 218)), (up, (248, 245, 241))], clip)

    def ribbon(self, pts, w, stops=CRIMSON, edge=GOLD, clip=None, ink=Look.ink):
        q = curve(pts, 220)
        P = np.int32(np.array([self.pt(p) for p in q]) * 16)[None]
        up = np.int32(np.array([self.pt((p[0], p[1] - w * 0.18)) for p in q]) * 16)[None]
        def line(p, width):
            m_ = np.zeros(self.a.shape, np.uint8)
            cv2.polylines(m_, p, False, 255, max(1, round(width * self.z)), cv2.LINE_AA, 4)
            return m_ / 255
        extra = 1.6 if self.z > 1 else 5
        L = [(line(P, w + extra), ink or Look.ink)]
        if edge:
            L += [(line(P, w), edge[1])]
        L += [(line(P, w * (0.62 if edge else 1)), stops[1]), (line(up, w * 0.3), stops[2])]
        self.lay(L, clip)

    def beads(self, pts, r, stops=GOLD, gap=2.0, clip=None, ink=Look.ink):
        q = curve(pts, 400)
        ln = np.hypot(*np.diff(q, axis=0).T).sum()
        k = max(2, int(ln / (r * gap)))
        ms = [np.zeros(self.a.shape, np.uint8) for _ in range(3)]
        for i in range(k + 1):
            x, y = self.pt(q[int(i / k * 399)])
            for m_, dx, dy, rr in ((ms[0], 0, 0, r + (0.7 if self.z > 1 else 1.7)), (ms[1], 0, 0, r), (ms[2], r * 0.18, -r * 0.2, r * 0.66)):
                cv2.circle(m_, (int((x + dx * self.z) * 16), int((y + dy * self.z) * 16)), int(rr * self.z * 16), 255, -1, cv2.LINE_AA, 4)
        lit = ms[2] / 255
        if self.z == 1:
            lit = cv2.GaussianBlur(lit, (0, 0), r * 0.25) * (ms[1] / 255)
        self.lay([(ms[0] / 255, ink or Look.ink), (ms[1] / 255, stops[1]), (lit, stops[2])], clip)

    def lights(self, pts, r, gap=9.0, colours=(CRIMSON, GOLD, FIR, ICE)):
        """A cord with little bulbs that hang from it."""
        q = curve(pts, 400)
        ln = np.hypot(*np.diff(q, axis=0).T).sum()
        cord = np.zeros(self.a.shape, np.uint8)
        cv2.polylines(cord, np.int32(np.array([self.pt(p) for p in q]) * 16)[None], False, 255, max(1, round(self.z * (0.9 if self.z > 1 else 3))), cv2.LINE_AA, 4)
        self.lay([(cord / 255, (30, 48, 44))])
        k = max(1, int(ln / gap))
        for i in range(k):
            x, y = q[int((i + 0.5) / k * 399)]
            s = colours[i % len(colours)]
            a, b, g = (np.zeros(self.a.shape, np.uint8) for _ in range(3))
            px, py = self.pt((x, y + r * 0.9))
            e = 0.7 if self.z > 1 else 1.7
            for m_, dx, dy, w, h in ((a, 0, 0, r * 0.78 + e, r * 1.1 + e), (b, 0, 0, r * 0.78, r * 1.1), (g, 0.2 * r, -0.2 * r, r * 0.34, r * 0.5)):
                cv2.ellipse(m_, (int((px + dx * self.z) * 16), int((py + dy * self.z) * 16)), (int(w * self.z * 16), int(h * self.z * 16)), 0, 0, 360, 255, -1, cv2.LINE_AA, 4)
            self.lay([(a / 255, Look.ink), (b / 255, s[2]), (g / 255, tuple(min(255, v + 60) for v in s[3]))])

    def put(self, im, centre, width, angle=0.0, behind=False, clip=None, shadow=None):
        """A drawn piece with (portraits) the picture's black offset shadow where it sticks out of the figure."""
        if shadow is not None:
            sh = np.dstack([np.zeros((im.height, im.width, 3), np.uint8), np.array(im.getchannel("A"))])
            self.stamp(Image.fromarray(sh, "RGBA"), np.add(centre, shadow), width, angle, behind=True)
        self.stamp(self.soften(im, width), centre, width, angle, behind=behind, clip=clip)

    def tint(self, mask, mul):
        k = mask * (1 - self.done)
        self.rgb = self.rgb * (1 - k[..., None]) + np.clip(self.rgb * np.array(mul, np.float32), 0, 255) * k[..., None]
