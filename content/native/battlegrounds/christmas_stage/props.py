"""The painted props as meshes of their own. No bpy: testable with plain Python.

A prop is its outline traced on the painting (reference.png pixels) and a way of standing it up. Every vertex lies on
the battle camera's ray through the pixel it samples, so from that camera the board is still the painting, whatever
depth the vertex is given.

    upright  stands on the floor at row `foot` (None: hangs on the curtain), bulging `depth` toward the camera
    box      upright below row `lid`, a flat top going back above it
    lying    on the floor, `depth` high in the middle
    beam     lying, with its height changing only from front to back (so two halves meet without a notch)
"""
import math
from dataclasses import dataclass, replace

import stage
from stage import layout

CELL = 32           # pixels: small enough that the texture stays put
ON_WALL = 0.02      # in front of the curtain
ON_FLOOR = 0.01     # above the snow


@dataclass(frozen=True)
class Prop:
    name: str
    kind: str
    outline: tuple
    foot: float = None
    depth: float = 0.0
    lid: float = None


def band(top, bottom, left=-stage.PAD_X, right=stage.REF_W + stage.PAD_X):
    return ((left, top), (right, top), (right, bottom), (left, bottom))


PILLAR_L = ((132, -170), (219, -170), (359, 298), (291, 298))     # plate.py's pillar edges
PILLAR_R = ((1511, -170), (1603, -170), (1430, 298), (1357, 298))

EDGE = 48       # how far past the painting's sides the plate mirrors it sharply (plate.reflect's band)


def carried_on(outline):
    """An outline that stops at a side of the painting, mirrored on past it over the plate's mirror of the painting:
    the prop then takes its mirror image with it when the camera swings. Other outlines come back as they are."""
    n = len(outline)
    for i in range(n):
        x = outline[i][0]
        if x in (0, stage.REF_W) and outline[(i + 1) % n][0] == x:
            chain = [outline[(i + 1 + j) % n] for j in range(n)]        # from one end of the cut round to the other
            whole = chain + [(2 * x - px, py) for px, py in reversed(chain)][1:-1]
            return clipped(whole, x + EDGE if x else -EDGE, 1 if x else -1)
    return outline


def clipped(outline, limit, side):
    """The part of the outline on the painting's side of x = limit (side +1: the right edge, -1: the left)."""
    out = []
    for (ax, ay), (bx, by) in zip(outline, outline[1:] + outline[:1]):
        keep_a, keep_b = (limit - ax) * side >= 0, (limit - bx) * side >= 0
        if keep_a:
            out.append((ax, ay))
        if keep_a != keep_b:
            out.append((limit, ay + (by - ay) * (limit - ax) / (bx - ax)))
    return tuple(out)


# far to near: a later prop covers an earlier one
_PAINTED = (
    Prop("pine_l", "upright", ((0, 0), (95, 0), (100, 40), (95, 90), (75, 112), (60, 132), (45, 152), (40, 200),
                               (30, 232), (0, 232)), depth=0.3),
    Prop("pine_r", "upright", ((1600, 0), (1672, 0), (1672, 232), (1650, 225), (1625, 190), (1622, 160), (1602, 130),
                               (1594, 100), (1590, 30)), depth=0.1),
    Prop("pillar_l", "upright", PILLAR_L, depth=0.35),
    Prop("pillar_r", "upright", PILLAR_R, depth=0.35),
    Prop("garland", "upright", (
        (278, 18), (300, 38), (360, 55), (420, 68), (480, 72), (540, 60), (590, 38), (590, 5), (620, 0), (660, 10),
        (695, 5), (695, 40), (730, 62), (800, 80), (870, 92), (900, 88), (960, 68), (1030, 40), (1037, 12),
        (1070, 0), (1100, 0), (1140, 15), (1140, 45), (1190, 68), (1260, 60), (1330, 40), (1400, 28), (1449, 10),
        (1428, 75), (1380, 110), (1300, 130), (1220, 126), (1145, 110), (1110, 95), (1095, 118), (1070, 100),
        (1045, 118), (1030, 95), (990, 110), (915, 135), (840, 138), (760, 126), (700, 105), (670, 118), (650, 95),
        (620, 118), (600, 100), (570, 88), (490, 118), (415, 126), (340, 112), (293, 70)), depth=0.25),
    Prop("back_rail", "upright", (
        (282, 262), (300, 255), (302, 272), (345, 270), (358, 256), (395, 258), (412, 268), (418, 282), (430, 296),
        (425, 308), (405, 305), (385, 290), (372, 290), (372, 305), (366, 305), (362, 290), (302, 285), (302, 315),
        (285, 322), (282, 290)), foot=322, depth=0.1),
    Prop("tree", "upright", (
        (1569, 39), (1576, 61), (1597, 63), (1581, 77), (1586, 98), (1569, 90), (1562, 108), (1580, 118), (1592, 125),
        (1602, 133), (1598, 145), (1618, 158), (1622, 170), (1608, 178), (1628, 190), (1625, 215), (1640, 222),
        (1652, 232), (1640, 240), (1625, 240), (1643, 255), (1648, 268), (1628, 270), (1640, 285), (1628, 295),
        (1600, 298), (1570, 300), (1520, 298), (1490, 285), (1465, 283), (1448, 262), (1470, 255), (1492, 232),
        (1468, 215), (1492, 207), (1478, 200), (1500, 195), (1515, 180), (1492, 165), (1515, 160), (1500, 150),
        (1520, 135), (1545, 128), (1522, 118), (1545, 105), (1552, 90), (1540, 96), (1546, 78), (1537, 63),
        (1558, 61)), foot=312, depth=0.3),
    Prop("snowman", "upright", (
        (152, 147), (200, 123), (220, 123), (224, 152), (256, 158), (257, 172), (248, 180), (252, 188), (264, 194),
        (252, 200), (262, 218), (262, 240), (272, 246), (288, 218), (306, 214), (306, 220), (290, 232), (300, 236),
        (290, 244), (276, 254), (270, 262), (280, 282), (285, 305), (282, 330), (270, 345), (245, 352), (200, 352),
        (170, 345), (156, 325), (153, 300), (156, 275), (162, 265), (150, 268), (120, 262), (118, 254), (135, 250),
        (120, 230), (122, 214), (134, 218), (145, 232), (150, 222), (155, 224), (156, 246), (166, 250), (166, 222),
        (172, 214), (170, 204), (150, 204), (150, 194), (160, 185), (168, 168)), foot=352, depth=0.22),
    Prop("present_small", "box", ((1466, 302), (1478, 297), (1474, 288), (1486, 287), (1495, 292), (1505, 288),
                                  (1512, 292), (1506, 298), (1522, 303), (1520, 353), (1502, 356), (1466, 346)),
         foot=356, lid=302),
    Prop("reindeer", "upright", (
        (1392, 224), (1398, 228), (1397, 222), (1389, 219), (1385, 209), (1385, 202), (1390, 201), (1393, 205),
        (1393, 198), (1397, 193), (1403, 192), (1406, 198), (1404, 206), (1410, 204), (1412, 208), (1408, 212),
        (1413, 213), (1413, 218), (1407, 222), (1407, 228), (1416, 229), (1424, 232), (1429, 226), (1426, 216),
        (1428, 211), (1435, 211), (1438, 217), (1438, 209), (1441, 209), (1444, 212), (1444, 200), (1448, 196),
        (1454, 197), (1456, 204), (1455, 214), (1459, 211), (1464, 213), (1464, 219), (1459, 227), (1450, 230),
        (1444, 232), (1453, 235), (1456, 240), (1449, 249), (1440, 252), (1436, 250), (1434, 268), (1436, 276),
        (1452, 280), (1462, 282), (1470, 273), (1474, 282), (1468, 294), (1466, 330), (1468, 345), (1462, 358),
        (1450, 355), (1452, 340), (1448, 325), (1444, 345), (1434, 348), (1433, 328), (1428, 322), (1425, 345),
        (1424, 359), (1413, 358), (1412, 326), (1406, 322), (1406, 350), (1396, 350), (1398, 320), (1397, 305),
        (1389, 318), (1390, 298), (1394, 282), (1392, 274), (1384, 266), (1383, 252), (1388, 244), (1383, 232),
        (1383, 225)), foot=359, depth=0.12),
    Prop("fence_far", "box", ((97, 298), (108, 290), (102, 275), (112, 265), (137, 268), (140, 285), (151, 290),
                              (152, 310), (142, 318), (145, 368), (122, 368), (122, 360), (97, 368), (97, 350),
                              (110, 340), (110, 318), (97, 322)), foot=368, lid=280),
    Prop("present_big", "box", ((1570, 300), (1595, 292), (1594, 280), (1608, 272), (1618, 282), (1626, 292),
                                (1640, 278), (1656, 276), (1660, 288), (1655, 300), (1672, 312), (1672, 360),
                                (1665, 370), (1640, 378), (1612, 378), (1612, 375), (1600, 360), (1572, 345),
                                (1570, 320)), foot=378, lid=300),   # its foot is hidden by the boxes
    Prop("present_green", "box", ((1504, 325), (1524, 318), (1522, 313), (1536, 312), (1540, 318), (1546, 310),
                                  (1562, 308), (1570, 312), (1576, 318), (1585, 330), (1585, 340), (1578, 342),
                                  (1576, 383), (1540, 393), (1505, 380), (1503, 340)), foot=393, lid=328),
    Prop("present_front", "box", ((1563, 368), (1582, 360), (1583, 352), (1590, 349), (1598, 357), (1608, 355),
                                  (1612, 362), (1604, 367), (1618, 374), (1617, 385), (1612, 388), (1610, 408),
                                  (1588, 412), (1564, 400)), foot=412, lid=382),
    Prop("fence_mid", "box", ((7, 255), (15, 240), (50, 233), (90, 240), (101, 250), (100, 268), (96, 272), (97, 330),
                              (101, 420), (80, 433), (62, 420), (55, 350), (20, 340), (12, 275), (8, 268)),
         foot=433, lid=268),
    Prop("lantern", "upright", ((66, 130), (70, 115), (84, 112), (90, 127), (112, 140), (130, 152), (120, 162),
                                (118, 175), (113, 222), (118, 226), (112, 234), (100, 240), (52, 240), (48, 222),
                                (42, 165), (32, 160), (32, 153), (50, 145)), foot=408, depth=0.1),
    Prop("side_board_l", "lying", ((184, 389), (199, 389), (150, 458), (122, 490), (86, 528), (70, 560), (30, 605),
                                   (0, 630), (0, 590), (40, 545), (70, 505), (115, 450)), depth=0.12),
    Prop("side_board_r", "lying", ((1475, 393), (1490, 392), (1540, 432), (1574, 465), (1590, 490), (1622, 515),
                                   (1645, 540), (1672, 565), (1672, 615), (1650, 600), (1600, 550), (1570, 505),
                                   (1540, 470), (1500, 430)), depth=0.05),
    Prop("mound_l", "lying", ((202, 412), (215, 393), (250, 388), (300, 392), (352, 412), (345, 432), (300, 445),
                              (230, 452), (202, 440)), depth=0.2),
    Prop("mound_r", "lying", ((1405, 520), (1425, 505), (1455, 498), (1470, 480), (1500, 465), (1540, 470),
                              (1565, 495), (1560, 525), (1525, 540), (1480, 535), (1440, 535)), depth=0.08),   # the last hero's feet
    Prop("fence_near", "box", ((0, 345), (15, 342), (42, 355), (58, 347), (62, 362), (43, 378), (43, 400), (60, 410),
                               (62, 428), (50, 436), (52, 498), (38, 505), (15, 495), (8, 430), (0, 428)),
         foot=505, lid=358),
    Prop("right_post", "box", ((1632, 380), (1640, 372), (1660, 366), (1672, 368), (1672, 470), (1668, 505),
                               (1650, 507), (1628, 495), (1634, 455), (1636, 420), (1632, 405)), foot=507, lid=395),
    Prop("mound_fl", "lying", ((0, 655), (30, 610), (60, 590), (100, 586), (135, 605), (170, 622), (190, 600),
                               (225, 586), (255, 595), (285, 625), (300, 645), (325, 655), (300, 668), (270, 680),
                               (300, 688), (335, 705), (250, 705), (150, 690), (100, 668), (40, 668), (0, 690)),
         depth=0.45),
    Prop("mound_fr", "lying", ((1236, 706), (1290, 700), (1340, 682), (1385, 668), (1420, 650), (1440, 622),
                               (1470, 608), (1500, 612), (1530, 590), (1565, 585), (1605, 600), (1640, 628),
                               (1672, 640), (1672, 700), (1640, 685), (1615, 678), (1590, 686), (1582, 706),
                               (1500, 706), (1450, 700), (1400, 706), (1330, 706)), depth=0.45),
    Prop("rim_back_l", "beam", band(708, 746, right=836), depth=0.05),
    Prop("rim_back_r", "beam", band(708, 746, left=836), depth=0.05),
    Prop("rim_front_l", "beam", band(746, 826, right=836), depth=0.1),
    Prop("rim_front_r", "beam", band(746, 826, left=836), depth=0.1),
    Prop("knob_1", "upright", ((33, 702), (38, 685), (65, 668), (93, 674), (108, 690), (109, 702), (100, 706),
                               (98, 722), (84, 756), (74, 756), (36, 735), (28, 703)), foot=762, depth=0.35),
    Prop("knob_2", "upright", ((253, 725), (256, 712), (268, 700), (290, 698), (306, 706), (314, 718), (312, 736),
                               (296, 746), (270, 740), (256, 728)), foot=752, depth=0.3),
    Prop("knob_3", "upright", ((1137, 727), (1144, 710), (1162, 700), (1184, 702), (1198, 714), (1204, 724),
                               (1196, 730), (1194, 745), (1178, 754), (1157, 753), (1143, 744)), foot=760, depth=0.3),
    Prop("knob_4", "upright", ((1423, 723), (1432, 708), (1448, 701), (1468, 703), (1484, 714), (1495, 724),
                               (1484, 728), (1484, 746), (1466, 755), (1447, 756), (1430, 745)), foot=762, depth=0.3),
    Prop("knob_5", "upright", ((1583, 705), (1590, 690), (1613, 676), (1636, 678), (1652, 692), (1660, 712),
                               (1656, 716), (1657, 736), (1634, 752), (1620, 762), (1597, 763), (1586, 740)),
         foot=769, depth=0.35),
)


PROPS = tuple(replace(p, outline=carried_on(p.outline)) for p in _PAINTED)


def bounds(outline):
    xs, ys = zip(*outline)
    return min(xs), min(ys), max(xs), max(ys)


def edges(outline):
    return zip(outline, outline[1:] + outline[:1])


def inside(x, y, outline):
    hit = False
    for (ax, ay), (bx, by) in edges(outline):
        if (ay > y) != (by > y) and x < ax + (bx - ax) * (y - ay) / (by - ay):
            hit = not hit
    return hit


def to_edge(x, y, outline):
    """Distance from (x, y) to the outline."""
    best = float("inf")
    for (ax, ay), (bx, by) in edges(outline):
        dx, dy = bx - ax, by - ay
        t = max(0.0, min(1.0, ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy)))
        best = min(best, math.hypot(x - ax - t * dx, y - ay - t * dy))
    return best


def crosses(a, b, c, d):
    def side(p, q, r):
        return (q[0] - p[0]) * (r[1] - p[1]) - (q[1] - p[1]) * (r[0] - p[0])
    return side(a, b, c) * side(a, b, d) < 0 and side(c, d, a) * side(c, d, b) < 0


def touches(cell, outline):
    """Whether the rectangle (x0, y0, x1, y1) and the outline have anything in common."""
    x0, y0, x1, y1 = cell
    corners = ((x0, y0), (x1, y0), (x1, y1), (x0, y1))
    if any(inside(x, y, outline) for x, y in corners + (((x0 + x1) / 2, (y0 + y1) / 2),)):
        return True
    if any(x0 <= x <= x1 and y0 <= y <= y1 for x, y in outline):
        return True
    return any(crosses(a, b, c, d) for a, b in edges(outline) for c, d in edges(corners))


def cuts(lo, hi):
    n = max(1, math.ceil((hi - lo) / CELL))
    return [lo + (hi - lo) * i / n for i in range(n + 1)]


def placer(prop):
    """pixel -> the point of the board that shows it."""
    x0, top, x1, bottom = bounds(prop.outline)
    half = min(x1 - x0, bottom - top) / 2

    def bulge(px, py):
        if prop.kind == "beam":
            d, r = min(py - top, bottom - py), (bottom - top) / 2
        else:
            d, r = to_edge(px, py, prop.outline) if inside(px, py, prop.outline) else 0.0, half
        return math.sqrt(max(0.0, min(1.0, d / r)))

    if prop.kind in ("lying", "beam"):
        return lambda px, py: stage.level_hit(px, py, layout.GROUND_Z + ON_FLOOR + prop.depth * bulge(px, py))
    y0 = stage.back_y() - ON_WALL if prop.foot is None else stage.floor_hit((x0 + x1) / 2, prop.foot)[1]
    if prop.kind == "box":
        lid_z = stage.plane_hit((x0 + x1) / 2, prop.lid, y0)[2]
        return lambda px, py: stage.plane_hit(px, py, y0) if py >= prop.lid else stage.level_hit(px, py, lid_z)
    return lambda px, py: stage.plane_hit(px, py, y0 - prop.depth * bulge(px, py))


def mesh(prop):
    """(vertices, the reference pixel each one samples, triangles), counter-clockwise seen from the camera."""
    x0, top, x1, bottom = bounds(prop.outline)
    xs = cuts(x0, x1)
    ys = cuts(top, prop.lid)[:-1] + cuts(prop.lid, bottom) if prop.kind == "box" else cuts(top, bottom)
    place = placer(prop)
    verts, pixels, tris, made = [], [], [], {}

    def at(i, j):
        if (i, j) not in made:
            made[i, j] = len(verts)
            pixels.append((xs[i], ys[j]))
            verts.append(place(xs[i], ys[j]))
        return made[i, j]

    for j in range(len(ys) - 1):
        for i in range(len(xs) - 1):
            if touches((xs[i], ys[j], xs[i + 1], ys[j + 1]), prop.outline):
                a, b, c, d = at(i, j), at(i, j + 1), at(i + 1, j + 1), at(i + 1, j)
                tris += [(a, b, c), (a, c, d)]
    return verts, pixels, tris
