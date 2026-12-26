"""A skin made as Unity assets (a contributor's folder of prefabs, materials and pictures) -> a folder of content/native/heroes, without Unity.

The skin must be a copy of the hero's S0 assets with changed values, as its prefabs then have the same objects: the poses, character art and portrait are
taken over, of the effects only what differs from the original: repainted textures (fx/<Texture>.png), changed values and materials that became
alpha blended (fx.json). tools/native_heroes.py puts them into a copy of the hero's bundle. No code or prefab of the contribution is used.

Usage: python -I tools/native_skin_import.py <folder with char/ and sglpic/> H012_S2 [pixels per unit, default 192] [units above the ground, default 0]
The originals come from the imported project (native/Assets/hotres). Needs PyYAML. Written for pull request 4 (December 2026)."""
import json
import re
import shutil
import sys
from pathlib import Path

import yaml
from PIL import Image, ImageChops

ROOT = Path(__file__).resolve().parent.parent
HOT = ROOT / 'native' / 'Assets' / 'hotres'
KINDS = {'198': 'ParticleSystem', '199': 'ParticleSystemRenderer'}
BLENDED = '{fileID: 203, guid: 0000000000000000f000000000000000, type: 0}'   # Legacy Shaders/Particles/Alpha Blended


def docs(path: Path) -> dict:
    out = {}
    for m in re.finditer(r'--- !u!(\d+) &(-?\d+).*\n((?:(?!--- ).*\n?)*)', path.read_text(encoding='utf-8')):
        out[m[2]] = (m[1], next(iter(yaml.load(m[3], getattr(yaml, 'CSafeLoader', yaml.SafeLoader)).values())))
    return out


def places(d: dict) -> dict:
    """{game object: its place}: child numbers from the root, '' = the root."""
    tr = {k: v for k, (kind, v) in d.items() if kind in ('4', '224')}
    out = {}

    def walk(k, at):
        out[str(tr[k]['m_GameObject']['fileID'])] = at
        for i, c in enumerate(tr[k]['m_Children']):
            walk(str(c['fileID']), f'{at}/{i}'.lstrip('/'))
    walk(next(k for k, v in tr.items() if not v['m_Father']['fileID']), '')
    return out


def differ(a, b, at='') -> dict:
    """{'path.to.value': new value}"""
    if isinstance(a, dict) and isinstance(b, dict):
        if set(a) != set(b):
            raise SystemExit(f'{at}: other fields')
        if set(a) & {'fileID', 'guid'}:   # references: the copies' own
            return {}
        return {k: v for x in a for k, v in differ(a[x], b[x], f'{at}.{x}'.lstrip('.')).items()}
    if isinstance(a, list) and isinstance(b, list):
        if len(a) != len(b):
            raise SystemExit(f'{at}: {len(a)} entries, now {len(b)}')
        return {k: v for i, (x, y) in enumerate(zip(a, b)) for k, v in differ(x, y, f'{at}.{i}').items()}
    return {} if a == b else {at: b}


def picture(p: Path) -> Image.Image:
    return Image.open(p).convert('RGBA')


def windows(art: str, kind: str) -> list:
    """The parts of the picture the game shows, as the hero's own (his face sits at another place than other heroes')."""
    import UnityPy
    b = ROOT / f'native/Build/cdn/native/StandaloneWindows64/Assetbundles/Android/assets/hotres/sglpic/sglpic_{kind}/sglpic_{kind}_multiple_{art.lower()}_s0_x0.bundle'
    r = {}
    for o in UnityPy.load(str(b)).objects:
        if o.type.name == 'Sprite':
            t = o.read_typetree()
            r[int(t['m_Name'].rsplit('_', 1)[1])] = [round(t['m_Rect'][k]) for k in ('x', 'y', 'width', 'height')]
    return [r[i] for i in range(len(r))]


def main():
    src, name = Path(sys.argv[1]), sys.argv[2]
    units, lift = float(sys.argv[3]) if len(sys.argv) > 3 else 192, float(sys.argv[4]) if len(sys.argv) > 4 else 0
    art = name.split('_')[0]
    new, old = f'{name}_X0', f'{art}_S0_X0'
    char, base = src / 'char' / f'char_{name.lower()}', HOT / 'char' / f'char_{art.lower()}_s0'
    out = ROOT / 'content' / 'native' / 'heroes' / name
    if out.exists():
        shutil.rmtree(out)
    (out / 'fx').mkdir(parents=True)

    poses = {}
    for p in ('Idle', 'Atk', 'Cast', 'Hit'):
        cell = picture(char / f'Char_{new}_{p}.png')
        x0, y0, x1, y1 = cell.getchannel('A').point(lambda v: 255 if v > 6 else 0).getbbox()
        cell.crop((x0, y0, x1, y1)).save(out / f'{p}.png', optimize=True)
        poses[p] = [cell.width / 2 - x0, (y1 - y0) / 2 - lift * units]
    for kind in ('CharL', 'CharM'):
        picture(src / 'sglpic' / f'sglpic_{kind.lower()}' / f'SglPic_{kind}_Multiple_{new}.png').save(out / f'{kind.lower()}.png', optimize=True)
    hero = {'poses': poses, 'units': units, 'windows': windows(art, 'charl'), 'charm_windows': windows(art, 'charm')}
    (out / 'hero.json').write_text(json.dumps(hero, indent=1) + '\n', encoding='utf-8', newline='\n')

    seen = set()
    for p in sorted(char.rglob('*')):
        if p.suffix not in ('.png', '.tga') or p.stem.endswith(('_Idle', '_Atk', '_Cast', '_Hit')):
            continue
        q = base / p.relative_to(char).as_posix().replace(new, old)
        q = next(x for x in (q, q.with_suffix('.tga'), q.with_suffix('.png')) if x.exists())
        a, b = picture(p), picture(q)
        if a.size != b.size or ImageChops.difference(a, b).getbbox(alpha_only=False):
            a.save(out / 'fx' / f'{q.stem}.png', optimize=True)
            seen.add(q.stem)
    blend = [m.stem.replace(new, old) for m in sorted((char / 'materials').glob('*.mat')) if BLENDED in m.read_text(encoding='utf-8')
             and BLENDED not in (base / 'materials' / m.name.replace(new, old)).read_text(encoding='utf-8')]
    effects = {}
    for p in sorted(char.glob('*VFX.prefab')):
        a, b = docs(base / p.name.replace(new, old)), docs(p)
        if {k: v[0] for k, v in a.items()} != {k: v[0] for k, v in b.items()}:
            raise SystemExit(f'{p.name}: other objects than the original')
        at, rows = places(a), []
        for k, (kind, v) in a.items():
            if kind == '1':
                continue
            d = differ(v, b[k][1])
            if d and kind not in KINDS:
                raise SystemExit(f'{p.name}: changes a component of type {kind}')
            if d:
                rows.append([at[str(v['m_GameObject']['fileID'])], KINDS[kind], d])
        effects[p.stem.replace(f'Char_{new}_', '')] = rows
    (out / 'fx.json').write_text(json.dumps({'blend': blend, 'effects': effects}, separators=(',', ':')) + '\n', encoding='utf-8', newline='\n')
    print(f'{name}: {len(seen)} textures, {len(blend)} materials, ' + ', '.join(f'{k} {len(v)}' for k, v in effects.items()))


if __name__ == '__main__':
    main()
