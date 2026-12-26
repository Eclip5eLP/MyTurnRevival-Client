"""Battle effects of our own: an original effect (hit, state) with other pictures and colours, without Unity.

content/native/effects/<Name>/effect.json
  {"base": "Hero_Com_Hit_HealWhite",            the original it is made from (bundles assets/hotres/hero/<name>.bundle)
   "textures": {"Hero_Com_Hit_Object_087_png": "note.png"},     its pictures to replace: files here or in effects/_shared
   "tint": [r, g, b],                           every particle's colours moved to this one (their brightness and fading stay), optional
   "trail": [[r, g, b], [r, g, b]],             the ribbons' colours, from the head to the tail (their fading stays), optional; one of its own (or null) under systems
   "systems": {"fuwen": {"tint": [...] or null, "size": 1.3, "life": 1.5, "still": true, "once": true, "hide": true}}}     single particle systems by name: own tint (null = as
                                                it was), size and life as factors, without turning (a picture with an up side), one
                                                particle instead of several on top of each other, or off
The game shows the pictures mirrored: they are stored the other way round.
It becomes assets/hotres/hero/<name>.bundle with Assets/HotRes/Hero/<Name>/<Name>.prefab for hitFx / skillFx / lastingFx in the config.
tools/native_fast_update.py calls this for new and changed effects.
"""
import hashlib
import json
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / 'content' / 'native' / 'effects'


def bundle_name(name: str) -> str:
    return f'assets/hotres/hero/{name.lower()}.bundle'


def effects() -> dict:
    """{bundle: source folder}"""
    return {bundle_name(p.parent.name): p.parent for p in sorted(SRC.glob('*/effect.json'))}


def spec_of(src: Path) -> dict:
    return json.loads((src / 'effect.json').read_text(encoding='utf-8'))


def picture(src: Path, name: str) -> Path:
    return next((p for p in (src / name, SRC / '_shared' / name) if p.exists()), src / name)


def source_hash(src: Path) -> str:
    h = hashlib.md5(Path(__file__).read_bytes().replace(b'\r\n', b'\n') + src.name.encode() + (src / 'effect.json').read_bytes().replace(b'\r\n', b'\n'))
    for f in spec_of(src).get('textures', {}).values():
        h.update(picture(src, f).read_bytes())
    return h.hexdigest()


def outdated(content: Path, name: str, src: Path) -> bool:
    import UnityPy
    path = content / name
    return not path.exists() or next(k for k in UnityPy.load(str(path)).file.files if '.' not in k) != 'CAB-' + source_hash(src)


def like(src: Path) -> dict:
    return {bundle_name(src.name): bundle_name(spec_of(src)['base'])}


def tinted(c: dict, tint) -> dict:
    v = max(c['r'], c['g'], c['b'])
    return {**c, 'r': v * tint[0], 'g': v * tint[1], 'b': v * tint[2]}


def recolour(g: dict, tint) -> None:
    """A MinMaxGradient."""
    for k in ('minColor', 'maxColor'):
        g[k] = tinted(g[k], tint)
    for k in ('minGradient', 'maxGradient'):
        for i in range(8):
            g[k][f'key{i}'] = tinted(g[k][f'key{i}'], tint)


def grow(curve: dict, k: float) -> None:
    curve['scalar'] *= k
    curve['minScalar'] *= k


def bundle(content: Path, src: Path) -> bytes:
    import UnityPy
    from UnityPy.enums import TextureFormat
    from UnityPy.export.Texture2DConverter import image_to_texture2d
    from UnityPy.helpers.ResourceReader import get_resource_data
    spec, name = spec_of(src), src.name
    base = spec['base']
    windows = content.parent.parent.name.startswith('Standalone')
    rename = lambda s: s.replace(base, name).replace(base.lower(), name.lower())
    env = UnityPy.load(str(content / bundle_name(base)))
    objects = {o.path_id: o for o in env.objects}
    textures, systems, seen = dict(spec.get('textures', {})), spec.get('systems', {}), set()
    for o in env.objects:
        what = o.type.name
        if what == 'Shader':
            continue
        t = o.read_typetree()
        if what == 'Texture2D':
            if t['m_Name'] in textures:
                seen.add(t['m_Name'])
                art = Image.open(picture(src, textures[t['m_Name']])).convert('RGBA')
                data, fmt = image_to_texture2d(art, TextureFormat.BC7 if windows else TextureFormat.ETC2_RGBA8)
                t.update({'m_Width': art.width, 'm_Height': art.height, 'm_TextureFormat': int(fmt), 'm_CompleteImageSize': len(data), 'm_MipCount': 1,
                          'image data': data, 'm_StreamData': {'offset': 0, 'size': 0, 'path': ''}})
            elif t['m_StreamData']['path']:  # into the file itself: the base's bundle may be loaded as well
                s = t['m_StreamData']
                t['image data'] = get_resource_data(s['path'], o.assets_file, s['offset'], s['size'])
                t['m_StreamData'] = {'offset': 0, 'size': 0, 'path': ''}
        elif what == 'ParticleSystem':
            s = systems.get(objects[t['m_GameObject']['m_PathID']].read().m_Name.strip(), {})
            tint = s['tint'] if 'tint' in s else spec.get('tint')
            if tint:
                recolour(t['InitialModule']['startColor'], tint)
                recolour(t['ColorModule']['gradient'], tint)
            if s.get('still'):
                t['RotationModule']['enabled'] = False
                for k in ('startRotation', 'startRotationX', 'startRotationY'):
                    t['InitialModule'][k].update(minMaxState=0, scalar=0.0, minScalar=0.0)
            if s.get('once'):
                t['EmissionModule']['m_Bursts'] = t['EmissionModule']['m_Bursts'][:1]
                t['EmissionModule']['m_BurstCount'] = len(t['EmissionModule']['m_Bursts'])
                for u in t['EmissionModule']['m_Bursts']:
                    u['cycleCount'] = 1
                    u['countCurve'].update(minMaxState=0, scalar=1.0, minScalar=1.0)
            if 'life' in s:
                grow(t['InitialModule']['startLifetime'], s['life'])
            if 'size' in s:
                for k in ('startSize', 'startSizeY', 'startSizeZ'):
                    grow(t['InitialModule'][k], s['size'])
        elif what == 'TrailRenderer':
            colours = systems.get(objects[t['m_GameObject']['m_PathID']].read().m_Name.strip(), {}).get('trail', spec.get('trail'))
            if not colours:
                continue
            g = t['m_Parameters']['colorGradient']
            for i, colour in enumerate(colours):
                g[f'key{i}'].update(zip('rgb', colour))
        elif what == 'GameObject':
            n = t['m_Name'].strip()
            if n in systems:
                seen.add(n)
                if systems[n].get('hide'):
                    t['m_IsActive'] = False
            t['m_Name'] = rename(t['m_Name'])
        elif what == 'AssetBundle':
            t['m_Name'] = t['m_AssetBundleName'] = bundle_name(name)
            t['m_Container'] = [(rename(k), v) for k, v in t['m_Container']]
        else:
            continue
        o.save_typetree(t)
    missing = (textures.keys() | systems.keys()) - seen
    if missing:
        raise SystemExit(f'{name}/effect.json: no {", ".join(sorted(missing))} in {base}')
    (_, inner), = [(k, v) for k, v in env.file.files.items() if '.' not in k]
    env.file.files.clear()
    env.file.files['CAB-' + source_hash(src)] = inner
    return env.file.save(packer='lz4')


def assets(data: bytes) -> list:
    import UnityPy
    t = next(o.read_typetree() for o in UnityPy.load(data).objects if o.type.name == 'AssetBundle')
    return [k for k, _ in t['m_Container']]
