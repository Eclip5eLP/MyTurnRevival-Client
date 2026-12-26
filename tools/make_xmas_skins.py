"""Christmas skins of the game's own heroes: Winter Guard (H012) "Yuletide Guard", Frostmage (H020) "Silent Night", Squire (H001)
"Nutcracker Guard", and the event's Forestwarden, Druid and Priest.

Reads  content/native/<name>_xmas_{sheet,portrait,card}.png (painted over the heroes' own pictures by paint_squire_xmas.py and
       paint_xmas_event.py), the Christmas Stage painting (background of the Squire's illustration) and, as templates, the heroes' own
       files in the imported project (native/Assets/hotres, git-ignored: run the Import first).
Writes content/native/heroes/h012, h020 and h001 (committed); the Import copies them into native/Assets.

The skins get folders of their own (Char_H012_S2, Char_H020_S1, Char_H001_S2): the Import registers a hero folder as a whole bundle, so files
added to char_h012_s0 would replace the original bundle. Their skill effects come from make_xmas_fx.py.

    python tools/make_xmas_skins.py [H001 ...]
"""
from __future__ import annotations

import re
import shutil
import sys
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageOps

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_char_art as m  # noqa: E402
import make_xmas_fx  # noqa: E402

ROOT = m.ROOT
PLATE = ROOT / "content/native/battlegrounds/christmas_stage/plate.png"
QUAD = {"TL": (0, 0), "TR": (1, 0), "BL": (0, 1), "BR": (1, 1)}

# poses: quadrant and the x (sheet pixels) that stands on the hero's spot. flip: the sheet faces left, the game's heroes face right.
# ppu: sheet pixels per unit (higher = smaller): about the height of the hero's own idle pose, hat included, so neighbours overlap little.
# lift: units above the ground (the Frostmage floats).
# portrait: pose, face centre in the sheet; with portrait_sheet a picture of its own (then: None, face centre in that picture). charl / charm / ill: (scale, x, y of the face in the picture).
SKINS = (
    dict(hero="H012", skin="S2_X0", sheet="winterguard_xmas_sheet.png", flip=False, ppu=192, cell=(720, 640),
         poses={"Idle": ("TL", 267), "Hit": ("TR", 993), "Atk": ("BL", 357), "Cast": ("BR", 905)}, portrait_sheet="winterguard_xmas_portrait.png",
         portrait=(None, 490, 300), charl=(1.0, 490, 300), charm=(0.88, 115.2, 82), card="winterguard_xmas_card.png"),
    dict(hero="H020", skin="S1_X0", sheet="frostmage_xmas_sheet.png", flip=False, ppu=192, cell=(700, 600), lift=0.46,
         poses={"Idle": ("TL", 155), "Hit": ("TR", 707), "Atk": ("BL", 261), "Cast": ("BR", 753)}, portrait_sheet="frostmage_xmas_portrait.png",
         portrait=(None, 570, 330), charl=(1.0, 570, 330), charm=(0.965, 140, 114.5), card="frostmage_xmas_card.png"),
    dict(hero="H001", skin="S2_X0", sheet="squire_xmas_sheet.png", flip=False, ppu=192, cell=(660, 600),
         poses={"Idle": ("TL", 214), "Hit": ("TR", 912), "Atk": ("BL", 384), "Cast": ("BR", 836)}, portrait_sheet="squire_xmas_portrait.png",
         portrait=(None, 525, 310), charl=(1.0, 525, 310), charm=(0.72, 128, 166), ill=(0.76, 306, 300), plate_x=640),
    # Winter Guard, Frostmage, Forestwarden "Dread Evergreen" (the Christmas boss), Druid "Reindeer Carol", Priest "Snowbunny": painted by paint_xmas_event.py, which also
    # repaints the hero's own story card (card). charl and charm frame the portrait like the original one.
    dict(hero="H011", skin="S1_X0", sheet="forestwarden_xmas_sheet.png", flip=False, ppu=192, cell=(960, 640),
         poses={"Idle": ("TL", 287), "Hit": ("TR", 1108), "Atk": ("BL", 249), "Cast": ("BR", 1066)}, portrait_sheet="forestwarden_xmas_portrait.png",
         portrait=(None, 520, 300), charl=(1.0, 520, 300), charm=(0.7114, 126.5, 103), card="forestwarden_xmas_card.png"),
    dict(hero="H007", skin="S1_X0", sheet="druid_xmas_sheet.png", flip=False, ppu=192, cell=(640, 540),
         poses={"Idle": ("TL", 209), "Hit": ("TR", 747), "Atk": ("BL", 251), "Cast": ("BR", 829)}, portrait_sheet="druid_xmas_portrait.png",
         portrait=(None, 492, 334), charl=(1.0, 492, 334), charm=(0.9212, 112.6, 104), card="druid_xmas_card.png"),
    dict(hero="H002", skin="S2_X0", sheet="priest_xmas_sheet.png", flip=False, ppu=192, cell=(620, 500),
         poses={"Idle": ("TL", 181), "Hit": ("TR", 549), "Atk": ("BL", 251), "Cast": ("BR", 667)}, portrait_sheet="priest_xmas_portrait.png",
         portrait=(None, 502, 330), charl=(1.0, 502, 330), charm=(0.87, 133.5, 118), card="priest_xmas_card.png"),
)


def pose_of(sheet: Image.Image, quad: str) -> tuple[Image.Image, int, int]:
    """The pose whose body lies in that quadrant (whole pieces: they spill over the grid lines), cropped, with its sheet position."""
    a = np.array(sheet)
    k, lab, st, cen = cv2.connectedComponentsWithStats((cv2.dilate((a[..., 3] > 8).astype(np.uint8), np.ones((5, 5), np.uint8))), connectivity=8)
    bodies = sorted(range(1, k), key=lambda i: -st[i, cv2.CC_STAT_AREA])[:4]
    qx, qy = QUAD[quad]
    body = next(i for i in bodies if (cen[i][0] > sheet.width / 2, cen[i][1] > sheet.height / 2) == (bool(qx), bool(qy)))

    def gap(i: int, j: int) -> float:
        (x, y, w, h), (u, v, s, t) = st[i][:4], st[j][:4]
        return max(0, u - x - w, x - u - s) + max(0, v - y - h, y - v - t)

    mine = [i for i in range(1, k) if i == body or (i not in bodies and min(bodies, key=lambda j: gap(i, j)) == body)]
    a[..., 3] = np.where(np.isin(lab, mine), a[..., 3], 0)
    im = Image.fromarray(a)
    x0, y0, x1, y1 = im.getbbox()
    return im.crop((x0, y0, x1, y1)), x0, y0


def place(size: tuple[int, int], im: Image.Image, face: tuple[float, float], scale: float, at: tuple[int, int]) -> Image.Image:
    """im scaled and put so that its point `face` lands on `at`; what sticks out is cut."""
    out = Image.new("RGBA", size, (0, 0, 0, 0))
    art = im.resize((round(im.width * scale), round(im.height * scale)), Image.LANCZOS)
    out.paste(art, (round(at[0] - face[0] * scale), round(at[1] - face[1] * scale)))
    return out


def illustration(im: Image.Image, face: tuple[float, float], spec: tuple, plate_x: int) -> Image.Image:
    plate = Image.open(PLATE).convert("RGB")
    w = round(plate.height * 600 / 780)
    bg = plate.crop((plate_x, 0, plate_x + w, plate.height)).resize((600, 780), Image.LANCZOS).filter(ImageFilter.GaussianBlur(1.6))
    out = bg.convert("RGBA")
    art = place((600, 780), im, face, spec[0], spec[1:])
    shade = Image.new("RGBA", (600, 780), (20, 16, 48, 0))
    shade.putalpha(art.getchannel("A").filter(ImageFilter.GaussianBlur(14)).point(lambda v: v * 45 // 100))
    out.alpha_composite(shade)
    out.alpha_composite(art)
    snow = Image.new("RGBA", (600, 780), (255, 255, 255, 0))
    d = ImageDraw.Draw(snow)
    rng = np.random.default_rng(1225)
    for x, y, r in zip(rng.uniform(0, 600, 90), rng.uniform(0, 780, 90), rng.uniform(1, 4, 90)):
        d.ellipse((x - r, y - r, x + r, y + r), fill=(255, 255, 255, int(110 + 30 * r)))
    out.alpha_composite(snow.filter(ImageFilter.GaussianBlur(0.8)))
    return out


def build(c: dict) -> None:
    hero, skin = c["hero"], c["skin"]
    m.H = hero
    m.OUT = out = ROOT / f"content/native/heroes/{hero.lower()}/Assets/hotres"
    if out.parent.parent.exists():
        shutil.rmtree(out.parent.parent)
    sheet = Image.open(ROOT / "content/native" / c["sheet"]).convert("RGBA")
    old, new = f"Char_{hero}_S0_X0", f"Char_{hero}_{skin}"
    src_dir = f"char/char_{hero.lower()}_s0"
    char_dir = f"char/char_{hero.lower()}_{skin[:2].lower()}"
    cw, ch = c["cell"]

    # ---- pose sprites at the sheet's own size, the feet 4 px above the cell's bottom ------------------------------------------
    arts, guids = {}, {}
    for pose, (quad, ax) in c["poses"].items():
        im, x0, y0 = pose_of(sheet, quad)
        ax -= x0
        if c["flip"]:
            im, ax = ImageOps.mirror(im), im.width - ax
        arts[pose] = (im, x0, y0)
        px, py = cw // 2 - ax, ch - 4 - im.height
        assert px >= 0 and py >= 0 and px + im.width <= cw, f"{new}_{pose} does not fit the cell: {px}, {py}, {im.size}"
        cell = Image.new("RGBA", (cw, ch), (0, 0, 0, 0))
        cell.paste(im, (px, py))
        rel = f"{char_dir}/{new}_{pose}.png"
        m.save_png(cell, rel)
        guids[pose] = m.guid_of(rel)
        m.write_text(out / (rel + ".meta"), m.single_meta(rel, f"assets/hotres/{char_dir}", f"{new}_{pose}", (0, 0, cw, ch), c["ppu"]))

    # ---- Bip prefab: the hero's own (head and body anchors stay), new sprites, sprite centre at half the cell's height ---------------
    prefab = m.tmpl(f"{src_dir}/{old}_Bip.prefab").replace(old, new)
    for pose in arts:
        g = re.search(r"guid: (\w+)", m.tmpl(f"{src_dir}/{old}_{pose}.asset.meta"))[1]
        assert g in prefab, f"{pose} sprite is not in the {hero} prefab"
        # type 3: the sprite is part of an imported PNG (the original ones are .asset files, type 2; Unity finds nothing with that)
        prefab = prefab.replace(f"guid: {g}, type: 2", f"guid: {guids[pose]}, type: 3")
        assert g not in prefab, f"{pose} sprite reference"
    sprite = re.search(r"--- !u!1 &(\d+)\nGameObject:(?:(?!--- ).*\n)*?  m_Name: Sprite\n", prefab)[1]
    prefab, n = re.subn(r"(m_GameObject: \{fileID: " + sprite + r"\}\n  m_LocalRotation: .*\n  m_LocalPosition: \{x: 0, y: )[\d.]+",
                        lambda k: f"{k[1]}{ch / 2 / c['ppu'] + c.get('lift', 0):.5f}", prefab)
    assert n == 1, "sprite transform"
    for name, text in ((f"{new}_Bip.prefab", prefab), (f"{new}_Bip_Asset.asset", m.tmpl(f"{src_dir}/{old}_Bip_Asset.asset").replace(old, new))):
        rel = f"{char_dir}/{name}"
        m.write_text(out / rel, text)
        meta = m.tmpl(f"{src_dir}/{name.replace(new, old)}.meta").replace(src_dir.split("/")[1], char_dir.split("/")[1])
        m.write_text(out / (rel + ".meta"), re.sub(r"^guid: \w+", "guid: " + m.guid_of(rel), meta, count=1, flags=re.M))

    # ---- portraits: the hero's own sprite rects, so the face sits where theirs does ---------------------------------------------
    pose, fx, fy = c["portrait"]
    im, x0, y0 = arts[pose] if pose else (Image.open(ROOT / "content/native" / c["portrait_sheet"]).convert("RGBA"), 0, 0)
    face = (im.width - (fx - x0) if c["flip"] else fx - x0, fy - y0)
    pics = (("sglpic_charl/SglPic_CharL_Multiple", place((1024, 1024), im, face, c["charl"][0], c["charl"][1:])),
            ("sglpic_charm/SglPic_CharM_Multiple", place((256, 256), im, face, c["charm"][0], c["charm"][1:])),
            ("sglpic_illustration/SglPic_Illustration",
             Image.open(ROOT / "content/native" / c["card"]).convert("RGBA") if "card" in c else illustration(im, face, c["ill"], c["plate_x"])))
    for stem, pic in pics:
        rel = f"sglpic/{stem}_{hero}_{skin}.png"
        m.save_png(pic, rel)
        meta = m.renamed_meta(f"sglpic/{stem}_{hero}_S0_X0.png.meta", hero, rel)
        m.write_text(out / (rel + ".meta"), meta.replace("_S0_X0", f"_{skin}").replace("_s0_x0", f"_{skin.lower()}"))
    print(new, {p: a[0].size for p, a in arts.items()})
    make_xmas_fx.build(hero, skin, out)


if __name__ == "__main__":
    for spec in SKINS:
        if len(sys.argv) < 2 or spec["hero"] in sys.argv[1:]:                          # e.g. make_xmas_skins.py H001
            build(spec)
