"""Shared pieces of the character art tools (make_xmas_skins.py, make_xmas_fx.py, make_xmas_banner.py, paint_*.py): GUIDs, .meta files
and pictures in the layout the game loads. The .meta and prefab templates come from the imported project (native/Assets/hotres,
git-ignored: run the Import first).

Set H (art number, "H012") and OUT (content/native/heroes/<hero>/Assets/hotres) before using renamed_meta / save_png.
"""
from __future__ import annotations

import hashlib
import re
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
HOT = ROOT / "native/Assets/hotres"
H = ""
OUT = Path()


def guid_of(rel: str) -> str:
    return hashlib.md5(("revival hero " + rel).encode()).hexdigest()


def sprite_id(key: str) -> str:
    return hashlib.md5(("revival sprite " + key).encode()).hexdigest()


def write_text(p: Path, s: str) -> None:
    p.parent.mkdir(parents=True, exist_ok=True)
    p.write_text(s.replace("\r\n", "\n"), encoding="utf-8", newline="\n")


def fit(im: Image.Image, w: int, h: int) -> Image.Image:
    box = im.getbbox()
    im = im.crop(box)
    s = min(w / im.width, h / im.height)
    return im.resize((max(1, round(im.width * s)), max(1, round(im.height * s))), Image.LANCZOS)


# ---- meta files ------------------------------------------------------------------------------------------------------
def tmpl(p: str) -> str:
    """A file of the imported project. Its .meta may carry the per-platform overrides the build's compression pass wrote (Standalone
    DXT1 + crunch: a sprite with transparent corners then renders with a black box), so those blocks are dropped."""
    s = (HOT / p).read_text(encoding="utf-8")
    return re.sub(r"  - serializedVersion: \d+\n    buildTarget: (?:Standalone|Android)\n(?:    .*\n)+", "", s)


def single_meta(rel: str, bundle: str, name: str, rect: tuple[int, int, int, int], ppu: float) -> str:
    """A one-sprite TextureImporter .meta from the card template."""
    s = tmpl("sglpic/sglpic_card/SglPic_Card_H001C1.png.meta")
    s = re.sub(r"^guid: \w+", "guid: " + guid_of(rel), s, count=1, flags=re.M)
    s = re.sub(r"(rect:\n\s+serializedVersion: 2\n\s+x: )[\d.]+(\n\s+y: )[\d.]+(\n\s+width: )[\d.]+(\n\s+height: )[\d.]+",
               lambda m: f"{m[1]}{rect[0]}.0{m[2]}{rect[1]}.0{m[3]}{rect[2]}.0{m[4]}{rect[3]}.0", s, count=1)
    s = s.replace("SglPic_Card_H001S1_0", name)
    s = re.sub(r"spriteID: [0-9a-f]{32}", "spriteID: " + sprite_id(rel), s, count=1)
    s = re.sub(r"spritePixelsToUnits: [\d.]+", f"spritePixelsToUnits: {ppu}", s)
    s = re.sub(r"assetBundleName: \S+", "assetBundleName: " + bundle, s)
    s = re.sub(r"timeCreated: \d+", "timeCreated: 1796648728", s)
    return s


def renamed_meta(src: str, old: str, rel: str) -> str:
    """Copy a multi-sprite .meta of another hero: new GUID, sprite names, sprite IDs, bundle name."""
    s = tmpl(src)
    s = re.sub(r"^guid: \w+", "guid: " + guid_of(rel), s, count=1, flags=re.M)
    s = s.replace(old, H).replace(old.lower(), H.lower())
    n = [0]

    def sid(m):
        n[0] += 1
        return "spriteID: " + sprite_id(f"{rel}#{n[0]}")

    return re.sub(r"spriteID: [0-9a-f]{32}", sid, s)


def save_png(im: Image.Image, rel: str) -> Path:
    p = OUT / rel
    p.parent.mkdir(parents=True, exist_ok=True)
    im.save(p, optimize=True)
    return p
