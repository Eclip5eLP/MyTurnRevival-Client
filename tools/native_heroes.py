"""Hero art of our own (battle poses, character art, portrait) in the hero's bundles, without Unity.

content/native/heroes/<H###_S#>/ holds any of these (a new skin: hero.json, charl.png and charm.png at least)
  hero.json   {"units": <picture pixels per game unit in battle: 96 = as the originals, more = smaller on the board>,
               "head": [x, y], "middle": [x, y]    where head effects / hits land, in units from the spot on the ground,
               "poses": {"Idle": [x, y], ...},     only with new poses: the anchor of <Pose>.png in pixels from its left / lower edge
               "windows": [[x, y, w, h], ...],     only if the face in charl.png is not at 515, 285: its own WINDOWS['charl']
               "charm_windows": the same for charm.png
  fx.json, fx/<Texture>.png   optional: changes to the hero's skill effects (values by place in the prefab, materials that become alpha blended, textures of any
               size, named as in the hero's own bundle), written by tools/native_skin_import.py
  charl.png   1024 x 1024: hero page and EX picture (head about 140 px high, face at 515, 285 from the top left)
  charm.png   256 x 256: portrait (head about 125 px high, hair top to chin, face at 131, 108)
               "glow": [r, g, b]}                   the attack (and Hlokk's cast) effect flashes the figure's outline in this colour (0-1): made from that pose.
                                                   A copied effect flashes the hero it was copied from.
  Idle.png Atk.png Cast.png Hit.png   the figure's four battle poses, optional
               "attack": {"scale": [x, y], "life": seconds, "at": [x, y]}, optional: what flies off in an attack. Fixed values, never factors:
               a skin 0 is made from its own last build, factors would add up with every build
  attack.png  1024 x 1024, optional: what flies off in an attack, 6 x 6 frames, Sue's 6 x 5 (the main repo's tools/effect_art.py)
  illustration.png   600 x 780, optional: a hero that has none (face and chest inside the window x 115-481, y 125-555 from the top)
  SglPic_Card_*.png  512 x 256, optional: skill cards the game does not have; the art fills x 102-409, y 24-232 from the top
A folder of an original skin changes its three bundles (char, sglpic_charl, sglpic_charm). Any other folder makes a new skin with bundles
of its own, from the hero's S0 ones; the config rows (Cfg_HeroSkin ...) are the main repo's tools/content_own_skins.py.

The game stands every pose on the lower edge of its picture (GameActor.SetAction), so nothing may be left below the soles. The head and
middle anchors do not follow the picture (official heroes: about 2.2 and 1.4 high).

tools/native_fast_update.py calls this for new and changed heroes. Every value written is absolute, so it can run on its own result.
A full content build brings the originals back; the fast update after it puts these in again.
"""
import hashlib
import json
import struct
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SRC = ROOT / 'content' / 'native' / 'heroes'
POSES = ('Idle', 'Atk', 'Cast', 'Hit')
KINDS = {'char': 'assets/hotres/char/char_{}.bundle', 'charl': 'assets/hotres/sglpic/sglpic_charl/sglpic_charl_multiple_{}_x0.bundle',
         'charm': 'assets/hotres/sglpic/sglpic_charm/sglpic_charm_multiple_{}_x0.bundle'}
# pictures made from another hero's bundle of the same kind
OTHERS = {'illustration': 'assets/hotres/sglpic/sglpic_illustration/sglpic_illustration_{}_x0.bundle', 'card': 'assets/hotres/sglpic/sglpic_card/{}.bundle'}
TEMPLATES = {'illustration': 'assets/hotres/sglpic/sglpic_illustration/sglpic_illustration_h049_s0_x0.bundle', 'card': 'assets/hotres/sglpic/sglpic_card/sglpic_card_h022c1a.bundle'}
# the windows the game cuts out of the pictures (x, y from the lower left, width, height); index = sprite number
WINDOWS = {'charl': [(0, 304, 1024, 720), (341, 421, 366, 430), (0, 573, 1024, 256), (258, 572, 766, 256), (439, 361, 153, 546), (261, 572, 537, 256), (0, 0, 1024, 1024)],
           'charm': [(0, 0, 256, 256), (0, 53, 256, 160), (53, 64, 160, 160), (35, 0, 200, 256), (30, 95, 192, 96)],
           'illustration': [(0, 0, 600, 780), (115, 225, 366, 430)], 'card': [(102, 24, 307, 208)]}
# the effects that flash the figure's outline: the outline's object, its texture and pose for each effect; the texture of what flies off in an attack
ATTACK = {'H038': ('juese_guang1', {'Texture001': 'Atk'}, 'Texture000'), 'H051': ('juese_guang1', {'Texture001': 'Atk'}, 'Texture000'),
          'H048': ('fanguang', {'Texture024': 'Atk', 'Texture011': 'Cast'}, None)}
SIZES = {'charl': (1024, 1024), 'charm': (256, 256), 'illustration': (600, 780), 'card': (512, 256)}


def base_of(name: str) -> str:
    return name.split('_')[0] + '_S0'


def heroes() -> dict:
    """{bundle: (kind, source folder or picture)}"""
    out = {}
    for d in sorted(p for p in SRC.iterdir() if p.is_dir()):
        out.update({path.format(d.name.lower()): (kind, d) for kind, path in KINDS.items() if (d / ('hero.json' if kind == 'char' else f'{kind}.png')).exists()})
        if (d / 'illustration.png').exists():
            out[OTHERS['illustration'].format(d.name.lower())] = ('illustration', d / 'illustration.png')
        out.update({OTHERS['card'].format(c.stem.lower()): ('card', c) for c in sorted(d.glob('SglPic_Card_*.png'))})
    return out


def like(kind: str, src: Path) -> str:
    """The bundle it is made from."""
    if kind in TEMPLATES:
        return TEMPLATES[kind]
    return KINDS[kind].format(base_of(src.name).lower())


def spec_of(src: Path) -> dict:
    f = src / 'hero.json'
    return json.loads(f.read_text(encoding='utf-8')) if f.exists() else {}


def source_hash(kind: str, src: Path) -> str:
    if kind in TEMPLATES:
        return hashlib.md5(Path(__file__).read_bytes().replace(b'\r\n', b'\n') + f'{kind}:{src.parent.name}:{src.name}'.encode() + src.read_bytes()).hexdigest()
    spec = spec_of(src)
    h = hashlib.md5(Path(__file__).read_bytes().replace(b'\r\n', b'\n') + f'{kind}:{src.name}'.encode())  # a change of this tool makes them anew
    if kind != 'charm':
        h.update(json.dumps({k: v for k, v in spec.items() if (k == 'windows') == (kind == 'charl') and k != 'charm_windows'}, sort_keys=True).encode())
    elif 'charm_windows' in spec:
        h.update(json.dumps(spec['charm_windows']).encode())
    if kind == 'char' and (src / 'fx.json').exists():
        for f in (src / 'fx.json', *sorted((src / 'fx').glob('*.png'))):
            h.update(f.name.encode() + f.read_bytes())
    files = [f'{p}.png' for p in spec.get('poses', {})] + (['attack.png'] if (src / 'attack.png').exists() else []) if kind == 'char' else [f'{kind}.png']
    for f in files:
        h.update((src / f).read_bytes())
    return h.hexdigest()


def outdated(content: Path, bundle: str, kind: str, src: Path) -> bool:
    import UnityPy
    path = content / bundle
    if not path.exists():
        return True
    return next(k for k in UnityPy.load(str(path)).file.files if '.' not in k) != 'CAB-' + source_hash(kind, src)


def quad(t: dict, rect, ax: float, ay: float, units: float, size) -> None:
    """The sprite typetree t as a plain rectangle `rect` of its texture, anchored at ax, ay (pixels from its lower left)."""
    x, y, w, h = map(float, rect)
    corners = ((0, 0), (0, 1), (1, 1), (1, 0))
    pos = b''.join(struct.pack('<3f', (i * w - ax) / units, (j * h - ay) / units, 0) for i, j in corners)   # 48 bytes: the second stream starts at a multiple of 16
    uv = b''.join(struct.pack('<2f', (x + i * w) / size[0], (y + j * h) / size[1]) for i, j in corners)
    r = {'x': x, 'y': y, 'width': w, 'height': h}
    t.update(m_Rect=r, m_Pivot={'x': ax / w, 'y': ay / h}, m_Offset={'x': 0.0, 'y': 0.0}, m_PixelsToUnits=units, m_PhysicsShape=[])
    rd = t['m_RD']
    rd['m_VertexData'].update(m_VertexCount=4, m_DataSize=pos + uv)
    index = struct.pack('<6H', 0, 1, 2, 0, 2, 3)
    rd['m_IndexBuffer'] = index if isinstance(rd['m_IndexBuffer'], (bytes, bytearray)) else list(index)
    rd['m_SubMeshes'] = [{**rd['m_SubMeshes'][0], 'firstByte': 0, 'indexCount': 6, 'firstVertex': 0, 'baseVertex': 0, 'vertexCount': 4}]
    rd.update(textureRect=dict(r), textureRectOffset={'x': 0.0, 'y': 0.0}, uvTransform={'x': units, 'y': x + ax, 'z': units, 'w': y + ay})


def resize(t: dict, units: float) -> None:
    """The sprite as it is, at another size on the board."""
    k = t['m_PixelsToUnits'] / units
    v = t['m_RD']['m_VertexData']
    data = bytearray(v['m_DataSize'])
    for i in range(v['m_VertexCount'] * 3):
        struct.pack_into('<f', data, i * 4, struct.unpack_from('<f', data, i * 4)[0] * k)
    v['m_DataSize'] = bytes(data)
    t['m_PixelsToUnits'] = units
    t['m_RD']['uvTransform'].update(x=units, z=units)


def pack(src: Path, poses: dict):
    """(atlas, {pose: rectangle}): 1024 x 1024, or the smallest sheet that holds them"""
    pics = {n: Image.open(src / f'{n}.png').convert('RGBA') for n in poses}
    best = None
    for wide in range(1024, 2049, 128):
        place, x, y, row = {}, 2, 2, 0
        for n in sorted(pics, key=lambda q: -pics[q].height):
            w, h = pics[n].size
            if x + w + 2 > wide:
                x, y, row = 2, y + row + 4, 0
            place[n] = (x, y, w, h)
            x, row = x + w + 4, max(row, h)
        high = max(1024, (y + row + 2 + 3) // 4 * 4)
        if high <= 2048 and max(p.width for p in pics.values()) + 4 <= wide and (best is None or wide * high < best[0] * best[1]):
            best = wide, high, place
    if best is None:
        raise SystemExit(f'{src.name}: the poses do not fit into 2048 x 2048')
    wide, high, place = best
    atlas = Image.new('RGBA', (wide, high))
    for n, (x, y, w, h) in place.items():
        atlas.paste(pics[n], (x, y))
    return atlas, {n: (x, high - y - h, w, h) for n, (x, y, w, h) in place.items()}


def renamed(v, old: str, new: str):
    """v with the skin's name replaced in every string."""
    if isinstance(v, str):
        return v.replace(old, new).replace(old.lower(), new.lower())
    if isinstance(v, dict):
        return {k: renamed(x, old, new) for k, x in v.items()}
    if isinstance(v, list):
        return [renamed(x, old, new) for x in v]
    if isinstance(v, tuple):
        return tuple(renamed(x, old, new) for x in v)
    return v


def outline(pose: Image.Image, colour) -> Image.Image:
    """The lit parts of a pose in one colour, 256 x 256 (the effect stretches it back to the pose's shape)."""
    from PIL import ImageChops, ImageFilter
    a = pose.getchannel('A')
    light = pose.convert('L').filter(ImageFilter.GaussianBlur(1.5))
    lit = light.point(lambda v: 60 if v < 70 else 140 if v < 140 else 255)                    # three steps, as the originals' brush look
    rim = ImageChops.subtract(a, a.filter(ImageFilter.GaussianBlur(5))).point(lambda v: min(255, v * 4))
    v = ImageChops.multiply(ImageChops.lighter(lit, rim), a)
    out = Image.merge('RGBA', (*[v.point(lambda q, c=c: min(255, round(q * c + max(0, q - 200) * (1 - c)))) for c in colour], v))
    return out.resize((256, 256), Image.LANCZOS)


def attack_glow(env, src: Path, poses: dict, colour) -> tuple:
    """({path_id: new picture}, {path_id: (position, scale)}) of the attack and cast effects: the outline lies exactly over its pose."""
    obj, glows, sheet = ATTACK[src.name.split('_')[0]]
    objects = {o.path_id: o for o in env.objects}
    tex = {o.read().m_Name.rsplit('_', 1)[1]: o.path_id for o in env.objects if o.type.name == 'Texture2D' and 'Atlas' not in o.read().m_Name and '_' in o.read().m_Name}
    out, box, moved = {}, {}, {}
    for glow, name in glows.items():
        packed = [o for o in env.objects if o.type.name == 'Sprite' and o.read().m_Name.endswith(f'_X0_{name}')]
        packed = next((o for o in packed if o.read_typetree()['m_RD']['settingsRaw'] & 1), packed[0])   # the packed one: cut out without its neighbours
        t = packed.read_typetree()
        if poses:
            pose, (ax, ay) = Image.open(src / f'{name}.png').convert('RGBA'), poses[name]
            ay += (Image.open(src / 'Idle.png').height - pose.height) / 2   # effects start at the middle of the standing pose, every pose stands on the ground
        else:
            pose = packed.read().image.convert('RGBA')
            ax, ay = t['m_Pivot']['x'] * pose.width, t['m_Pivot']['y'] * pose.height
        u = spec_of(src).get('units') or t['m_PixelsToUnits']
        box[tex[glow]] = pose.width / u, pose.height / u, (pose.width / 2 - ax) / u, (pose.height / 2 - ay) / u   # the effect's origin is the sprite's anchor
        out[tex[glow]] = outline(pose, colour)
    for o in env.objects:
        if o.type.name != 'GameObject' or o.read_typetree()['m_Name'] != obj:
            continue
        parts = {objects[c['component']['m_PathID']].type.name: objects[c['component']['m_PathID']] for c in o.read_typetree()['m_Component']}
        look = objects[parts['ParticleSystemRenderer'].read_typetree()['m_Materials'][0]['m_PathID']].read_typetree()['m_SavedProperties']['m_TexEnvs']
        shown = dict(look)['_MainTex']['m_Texture']['m_PathID']
        if shown not in box:
            raise SystemExit(f'{src.name}: the outline {obj} shows a picture ATTACK does not name')
        w, h, cx, cy = box[shown]
        size = parts['ParticleSystem'].read_typetree()['InitialModule']['startSize']['scalar']
        tr = parts['Transform'].read_typetree()
        up, x, y, sx, sy = tr['m_Father']['m_PathID'], 0.0, 0.0, 1.0, 1.0
        while up:                                                                                # where its parents put it
            p = objects[up].read_typetree()
            x, y = p['m_LocalPosition']['x'] + x * p['m_LocalScale']['x'], p['m_LocalPosition']['y'] + y * p['m_LocalScale']['y']
            sx, sy, up = sx * p['m_LocalScale']['x'], sy * p['m_LocalScale']['y'], p['m_Father']['m_PathID']
        moved[parts['Transform'].path_id] = ((cx - x) / sx, (cy - y) / sy), (w / size / sx, h / size / sy)
    if sheet and (src / 'attack.png').exists():
        out[tex[sheet]] = Image.open(src / 'attack.png').convert('RGBA')
    return out, moved


def put(t: dict, at: str, value) -> None:
    *way, last = [int(k) if k.isdigit() else k for k in at.split('.')]
    for k in way:
        t = t[k]
    t[last] = type(t[last])(value)   # KeyError: not a value of this object


def changed_effects(env, src: Path) -> dict:
    """{path_id: {'path.to.value': new value}} of fx.json, and {path_id: picture} of the textures."""
    if not (src / 'fx.json').exists():
        return {}, {}
    spec, hero = json.loads((src / 'fx.json').read_text(encoding='utf-8')), base_of(src.name)
    objects = {o.path_id: o for o in env.objects}
    names, trees = {}, {}
    tree = lambda i: trees.setdefault(i, objects[i].read_typetree())
    parts = lambda go: {objects[c['component']['m_PathID']].type.name: c['component']['m_PathID'] for c in tree(go)['m_Component']}
    for o in env.objects:
        if o.type.name == 'Transform' and not tree(o.path_id)['m_Father']['m_PathID']:
            names.setdefault(tree(tree(o.path_id)['m_GameObject']['m_PathID'])['m_Name'], []).append(o.path_id)
    values = {}
    for effect, rows in spec['effects'].items():
        roots = names.get(f'Char_{hero}_X0_{effect}') or []
        if not roots:
            raise SystemExit(f'{src.name}: no effect {effect}')
        for root in roots:
            for at, kind, change in rows:
                k = root
                for i in filter(None, at.split('/')):
                    k = tree(k)['m_Children'][int(i)]['m_PathID']
                values[parts(tree(k)['m_GameObject']['m_PathID'])[kind]] = change
    blended = next(o.path_id for o in env.objects if o.type.name == 'Shader' and o.read_typetree()['m_ParsedForm']['m_Name'] == 'Legacy Shaders/Particles/Alpha Blended')
    left, textures = set(spec['blend']), {}
    for o in env.objects:
        if o.type.name == 'Material' and tree(o.path_id)['m_Name'] in spec['blend']:
            values[o.path_id] = {'m_Shader.m_FileID': 0, 'm_Shader.m_PathID': blended}
            left.discard(tree(o.path_id)['m_Name'])
        elif o.type.name == 'Texture2D' and (src / 'fx' / f'{o.read().m_Name}.png').exists():
            textures[o.path_id] = Image.open(src / 'fx' / f'{o.read().m_Name}.png').convert('RGBA')
    gone = left | {p.stem for p in (src / 'fx').glob('*.png')} - {objects[i].read().m_Name for i in textures}
    if gone:
        raise SystemExit(f'{src.name}: not in the bundle: {sorted(gone)}')
    return values, textures


def picture(content: Path, kind: str, png: Path) -> bytes:
    """An illustration or a card in a bundle of its own: another hero's one with the texture, the names and the windows replaced."""
    import UnityPy
    from UnityPy.enums import TextureFormat
    from UnityPy.export.Texture2DConverter import image_to_texture2d
    art = Image.open(png).convert('RGBA')
    if art.size != SIZES[kind]:
        raise SystemExit(f'{png}: {art.size}, not {SIZES[kind]}')
    name = png.stem if kind == 'card' else f'SglPic_Illustration_{png.parent.name}_X0'
    path = f'assets/hotres/sglpic/sglpic_{kind}/{name.lower()}'
    env = UnityPy.load(str(content / TEMPLATES[kind]))
    for o in env.objects:
        t = o.read_typetree()
        if o.type.name == 'Texture2D':
            fmt = TextureFormat(t['m_TextureFormat'])
            if fmt == TextureFormat.ETC_RGB4 and art.getchannel('A').getextrema()[0] < 255:
                fmt = TextureFormat.ETC2_RGBA8
            data, fmt = image_to_texture2d(art, fmt)
            t.update({'m_Name': name, 'm_Width': art.width, 'm_Height': art.height, 'm_TextureFormat': int(fmt), 'm_CompleteImageSize': len(data), 'm_MipCount': 1,
                      'image data': data, 'm_StreamData': {'offset': 0, 'size': 0, 'path': ''}})
        elif o.type.name == 'Sprite':
            n = t['m_Name'].rsplit('_', 1)[1]
            w = WINDOWS[kind][int(n)]
            quad(t, w, w[2] / 2, w[3] / 2, 120.0, art.size)
            t['m_Name'] = f'{name}_{n}'
        elif o.type.name == 'AssetBundle':
            t['m_Name'] = t['m_AssetBundleName'] = f'{path}.bundle'
            t['m_Container'] = [(f'{path}.png', v) for _, v in t['m_Container']]
        o.save_typetree(t)
    (_, inner), = [(k, v) for k, v in env.file.files.items() if '.' not in k]
    env.file.files.clear()
    env.file.files['CAB-' + source_hash(kind, png)] = inner
    return env.file.save(packer='lz4')


def bundle(content: Path, kind: str, src: Path) -> bytes:
    if kind in TEMPLATES:
        return picture(content, kind, src)
    import UnityPy
    from UnityPy.enums import TextureFormat
    from UnityPy.export.Texture2DConverter import image_to_texture2d
    from UnityPy.helpers.ResourceReader import get_resource_data
    spec = spec_of(src)
    windows = content.parent.parent.name.startswith('Standalone')  # content = <platform>/Assetbundles/Android
    base, name = base_of(src.name), src.name
    env = UnityPy.load(str(content / like(kind, src)))
    sprites = [o for o in env.objects if o.type.name == 'Sprite']
    # the look itself (X0); a hero's S0 bundle may hold its colour variants X1 and X2, too, with atlases of their own
    pose = lambda o: o.read().m_Name.rsplit('_', 1)[1] if kind != 'char' or '_X0_' in o.read().m_Name else ''
    poses = spec.get('poses', {}) if kind == 'char' else {}
    art, place, target = None, {}, None
    if kind != 'char':
        art = Image.open(src / f'{kind}.png').convert('RGBA')
        if art.size != SIZES[kind]:
            raise SystemExit(f'{name}/{kind}.png: {art.size}, not {SIZES[kind]}')
        target = next(o.path_id for o in env.objects if o.type.name == 'Texture2D')
    elif poses:
        art, place = pack(src, poses)
        target = next(o.read_typetree()['m_RD']['texture']['m_PathID'] for o in sprites if pose(o) == 'Idle')
    anchors = {k: spec[k] for k in ('head', 'middle') if k in spec} if kind == 'char' else {}
    effects, moved = attack_glow(env, src, poses, spec['glow']) if kind == 'char' and 'glow' in spec else ({}, {})
    values, repainted = changed_effects(env, src) if kind == 'char' else ({}, {})
    effects.update(repainted)

    flying = {c['component']['m_PathID'] for o in env.objects if kind == 'char' and 'attack' in spec and o.type.name == 'GameObject'
              and o.read_typetree()['m_Name'].startswith('pugong') for c in o.read_typetree()['m_Component']}

    for o in env.objects:
        what = o.type.name
        if what == 'Shader':
            continue
        t = o.read_typetree()
        for at, value in values.get(o.path_id, {}).items():
            put(t, at, value)
        if what == 'Texture2D' and (o.path_id == target or o.path_id in effects):
            art_ = effects.get(o.path_id, art)
            data, fmt = image_to_texture2d(art_, TextureFormat.BC7 if windows else TextureFormat.ETC2_RGBA8)
            t.update({'m_Width': art_.width, 'm_Height': art_.height, 'm_TextureFormat': int(fmt), 'm_CompleteImageSize': len(data), 'm_MipCount': 1,
                      'image data': data, 'm_StreamData': {'offset': 0, 'size': 0, 'path': ''}})
        elif what == 'Texture2D' and t['m_StreamData']['path']:  # into the file itself: the skin's bundle and its base's may both be loaded
            s = t['m_StreamData']
            t['image data'] = get_resource_data(s['path'], o.assets_file, s['offset'], s['size'])
            t['m_StreamData'] = {'offset': 0, 'size': 0, 'path': ''}
        elif what == 'Sprite':
            n = pose(o)
            if kind != 'char':
                w = (spec.get({'charl': 'windows', 'charm': 'charm_windows'}.get(kind)) or WINDOWS[kind])[int(n)]
                quad(t, w, w[2] / 2, w[3] / 2, 120.0, art.size)
            elif n in poses:
                quad(t, place[n], *poses[n], spec['units'], art.size)
            elif n in POSES and 'units' in spec:
                resize(t, spec['units'])
        elif what == 'MonoBehaviour' and anchors:  # the prefab's frames and the _Bip_Asset, which replaces them in battle
            for frame in t.get('ActorPosActionFrames') or t.get('ActorFrame') or ():
                for k, (x, y) in anchors.items():
                    frame[f'{k.capitalize()}BipPos'].update(x=x, y=y)
        elif what == 'ParticleSystem' and o.path_id in flying and 'life' in spec.get('attack', {}):
            t['InitialModule']['startLifetime'].update(scalar=spec['attack']['life'], minScalar=spec['attack']['life'])
        elif what == 'Transform' and o.path_id in flying:
            t['m_LocalScale'].update(zip('xy', spec['attack'].get('scale', [t['m_LocalScale'][k] for k in 'xy'])))
            t['m_LocalPosition'].update(zip('xy', spec['attack'].get('at', [t['m_LocalPosition'][k] for k in 'xy'])))
        elif what == 'Transform' and o.path_id in moved:
            (x, y), (sx, sy) = moved[o.path_id]
            t['m_LocalPosition'].update(x=x, y=y)
            t['m_LocalScale'].update(x=sx, y=sy)
        elif what == 'Transform' and anchors:
            k = o.read().m_GameObject.read().m_Name.removesuffix('BipObj').lower()
            if k in anchors:
                t['m_LocalPosition'].update(zip('xy', anchors[k]))
        o.save_typetree(renamed(t, base, name) if name != base else t)
    (_, inner), = [(k, v) for k, v in env.file.files.items() if '.' not in k]
    env.file.files.clear()
    env.file.files['CAB-' + source_hash(kind, src)] = inner  # a file name of its own, and what it was made from
    return env.file.save(packer='lz4')
