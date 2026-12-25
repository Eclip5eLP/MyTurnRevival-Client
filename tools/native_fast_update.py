"""Ship Lua, config and C# changes to the Unity port without Unity (seconds instead of a ~20 minute content build).

The port's Lua scripts and config tables are plain TextAssets in two asset bundles (assets/hotres/lua.bundle and
assets/hotres/cfg.bundle). This tool takes the content as last built (native/Build/cdn/native/<Platform>/, which must be
what is live), puts every content/lua script and every config table (global 2.1 + content/cfg_patches + content/lang, the
rules of cdn/build.py and tools/native_import.py) that differs from those bundles into them with UnityPy, and updates
the content's version, updateFiles, snapshot.txt and both manifest.json. Everything else (Game.dll, the other bundles,
the bundle index) stays byte for byte, so players download only the changed bundle(s). Running games show the update dialog in the lobby within ~2 minutes;
after the download the app restarts once (Entry.NeedsAppRestart, code p1-89+) so the new Lua/config is active at once.

The same changes are written into the Unity project (native/Assets/hotres/lua, native/Assets/hotres/cfg), so the next
full content build (tools/native_build.py) contains them too.

Revival scripts the port does not load (not required by content/lua/Module.lua, e.g. RankedMode.lua and StaffBadge.lua,
which are C# there) are left out.

With --code it also compiles Game.dll: Unity's own C# compiler with the exact inputs of the last Unity content build of that
platform (native/Library/Bee/artifacts/<...>e00d0P.dag/Game.rsp) and the .cs files as they are now, ~7 s per platform. The result is
what Unity makes but for build ids and paths. Entry.GameCodeVersion must have been raised (else it refuses). New assembly
references, defines or package updates need a Unity build first (they change the .rsp).

Pictures: content/images_replace/<picture>.png replaces that picture where it already is (same size, e.g. art with a stamp
removed): the texture inside its bundle is re-encoded with UnityPy in the bundle's own format (ETC on Android, BC7 on
Windows), same mipmaps, and the png is copied over the project's picture (next full build). A picture the bundle already
holds (compared by look, see looks_different) is left alone.

New pictures (any size): content/native/pictures/<folder>/<Name>.png becomes Assets/HotRes/SglPic/<folder>/<Name>.png in a bundle of
its own (tools/native_pictures.py), listed in the bundle index and the file lists. A changed one is made anew.

Battle effects of our own: content/native/effects/<Name>/ (tools/native_effects.py): an original effect with other pictures and colours.

Battle maps of our own: content/native/maps/<Name>/ (tools/native_maps.py): an original map repainted, with props hidden or moved,
or one with a scene of its own (content/native/boards/<Name>, built by tools/native_board.py).

Hero art of our own: content/native/heroes/<H###_S#>/ (tools/native_heroes.py): a hero's battle poses, their size, hero page and portrait
pictures, for an original skin or a new one.

Not for: replacing an original picture by one of another size, new 3D models, other prefabs, a new Lua file in a new slot (Module.lua's list changes
are fine: Module.lua is a content/lua script), the global 2.1 Lua. Those need tools/native_build.py.

  python -I tools/native_fast_update.py --version 3.1.0-p1.90              patch both platforms, list what changed
  python -I tools/native_fast_update.py --version 3.1.0-p1.90 --dry-run    only list what would change
  python -I tools/native_fast_update.py --version 3.1.0-p1.90 --upload     also upload (changed files, then lists,
                                                                           manifests last) and check the public URL
  python -I tools/native_fast_update.py --version 3.1.0-p1.90 --stage DIR  put the files that differ from the live ones into
                                                                           DIR/native/ instead (a release for a planned maintenance)
Upload settings (environment): MT_DEPLOY_SSH (user@host), MT_DEPLOY_KEY (ssh key file), MT_DEPLOY_SUDO (run as this user
on the server, optional), MT_NATIVE_DIR (the website's native/ folder on the server), MT_NATIVE_URL (its public URL).
"""
import argparse
import json
import difflib
import hashlib
import os
import re
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

import UnityPy
from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'cdn'))
sys.path.insert(0, str(ROOT / 'tools'))
import native_effects  # noqa: E402
import native_heroes  # noqa: E402
import native_maps  # noqa: E402
import native_pictures  # noqa: E402
import build as cdn_build  # noqa: E402  (LUA_SLOTS, cfg_sources, patch_cfg_table)

CDN = ROOT / 'native' / 'Build' / 'cdn' / 'native'
HOT = ROOT / 'native' / 'Assets' / 'hotres'
PLATFORMS = {'android': 'Android', 'win64': 'StandaloneWindows64'}
LUA_BUNDLE = 'assets/hotres/lua.bundle'
CFG_BUNDLE = 'assets/hotres/cfg.bundle'
GLOBAL_CFG = ROOT / 'extracted' / '2.1' / 'cfg' / 'TextAsset'


def norm(s: str) -> str:
    return s.replace('\r\n', '\n')


def md5(b: bytes) -> str:
    return hashlib.md5(b).hexdigest()


def lua_changes(env) -> dict:
    """{container path: new text} for content/lua scripts that differ from the bundle."""
    by_name: dict[str, list[str]] = {}
    for path in env.container:
        if path.endswith('.lua.bytes'):
            by_name.setdefault(path.rsplit('/', 1)[-1][:-len('.bytes')].lower(), []).append(path)
    # a revival module in a borrowed slot (LUA_SLOTS) only matters if the port's Module.lua requires that slot (RankedMode
    # and StaffBadge are C# in the port); scripts that replace an original one (Module.lua, NoticeUIPanel.lua) always do
    module = norm((ROOT / 'content' / 'lua' / 'Module.lua').read_text(encoding='utf-8'))
    required = {req.rsplit('/', 1)[-1].lower() for line in module.split(chr(10))
                for req in re.findall(r"'([^']+)'", line.split('--', 1)[0])}
    out = {}
    for src in sorted((ROOT / 'content' / 'lua').glob('*.lua')):
        name = cdn_build.LUA_SLOTS.get(src.name, src.name)
        if src.name in cdn_build.LUA_SLOTS and Path(name).stem.lower() not in required:
            continue  # not loaded by the port
        targets = by_name.get(name.lower())
        if not targets:
            sys.exit(f'content/lua/{src.name}: no script {name} in the lua bundle (a new slot needs a full build)')
        text = norm(src.read_text(encoding='utf-8'))
        if len(targets) > 1:  # the same rule as native_import.py: the copy it is closest to
            targets = [max(targets, key=lambda t: difflib.SequenceMatcher(None, norm(env.container[t].read().m_Script), text).quick_ratio())]
        cur = norm(env.container[targets[0]].read().m_Script)
        if cur != text:
            out[targets[0]] = text
    return out


def cfg_changes(env) -> dict:
    """{container path: new text} for config tables whose built text differs from the bundle."""
    version = (ROOT / 'content' / 'res_version.txt').read_text(encoding='utf-8').strip()
    patches, lang, rules = cdn_build.cfg_sources(version)
    out = {}
    for path in env.container:
        if not path.endswith('.json'):
            continue
        obj = env.container[path].read()
        name = obj.m_Name
        if not name.startswith('Cfg_'):
            continue  # e.g. version.json: not a config table (native_import.py only builds Cfg_*.json)
        g = GLOBAL_CFG / name
        if not g.is_file():
            continue  # not in global 2.1: the import keeps the CN version
        text = g.read_text(encoding='utf-8')
        new = cdn_build.patch_cfg_table(name, text, patches, lang, rules)
        new = text if new is None else new
        if norm(obj.m_Script) != norm(new):
            out[path] = new
    return out


def patch_bundle(env, changes: dict) -> bytes:
    for path, text in changes.items():
        obj = env.container[path].read()
        obj.m_Script = text
        obj.save()
    return env.file.save(packer='lz4')


IMAGES = ROOT / 'content' / 'images_replace'


def image_changes(ab: Path, uf: list) -> dict:
    """{bundle: (env, png path)} for content/images_replace pictures whose re-encoded texture differs from the bundle's."""
    out = {}
    names = [l.split('|')[0] for l in uf[1:] if '|' in l]
    for png in sorted(IMAGES.glob('*.png')) if IMAGES.exists() else []:
        hits = [n for n in names if n.endswith('/' + png.stem.lower() + '.bundle')]
        if len(hits) != 1:
            print(f'  images_replace/{png.name}: {len(hits)} bundles named so, skipped')
            continue
        env = UnityPy.load(str(ab / hits[0]))
        texs = [o.read() for o in env.objects if o.type.name == 'Texture2D']
        if len(texs) != 1:
            sys.exit(f'{hits[0]}: {len(texs)} textures (only single-picture bundles)')
        tex = texs[0]
        img = Image.open(png).convert('RGBA')
        if img.size != (tex.m_Width, tex.m_Height):
            sys.exit(f'images_replace/{png.name}: size {img.size} != {(tex.m_Width, tex.m_Height)} in {hits[0]} (needs a full build)')
        if not looks_different(tex.image, img):
            continue  # already in the bundle (Unity's encoder and UnityPy's give other bytes for the same picture)
        tex.set_image(img, target_format=tex.m_TextureFormat, mipmap_count=tex.m_MipCount)
        out[hits[0]] = (env, tex, png)
    return out


def own_pictures(ab: Path) -> dict:
    """{bundle: png} for content/native/pictures that the content has not, or has as another picture."""
    out = {}
    for name, png in native_pictures.pictures().items():
        if (ab / name).exists():
            tex = next(o.read() for o in UnityPy.load(str(ab / name)).objects if o.type.name == 'Texture2D')
            img = Image.open(png).convert('RGBA')
            if img.size == (tex.m_Width, tex.m_Height) and not looks_different(tex.image, img):
                continue
        out[name] = png
    return out


def looks_different(cur, img) -> bool:
    """Whether the bundle's picture is another picture than the png, not the same one through a texture encoder: more
    than 0.3 % of the visible pixels off by over 60 in a colour channel (encoding the same picture: 0-0.01 %; the
    Blizzard Heart / Goddess Tear art without its stamp: 2-3 %)."""
    import numpy as np
    a = np.asarray(cur.convert('RGB'), dtype=np.int16)
    b = np.asarray(img, dtype=np.int16)
    off = (np.abs(a - b[..., :3]).max(axis=-1) > 60) & (b[..., 3] > 0)
    return off.mean() > 0.003


def patch_image(env, tex) -> bytes:
    """The bundle with the new texture stored inline (its .resS stream, which held only this texture, is dropped)."""
    sd = tex.m_StreamData
    streamed = bool(sd and sd.path)
    if streamed:
        sd.path, sd.offset, sd.size = '', 0, 0
    tex.save()
    if streamed:
        for k in [k for k in env.file.files if k.endswith('.resS')]:
            env.file.files.pop(k)
    return env.file.save(packer='lz4')


def hot_picture(png: Path) -> Path | None:
    hits = [p for p in HOT.rglob('*.png') if p.stem.lower() == png.stem.lower()]
    return hits[0] if len(hits) == 1 else None


def hot_file(container_path: str) -> Path:
    """The Unity project file a bundle asset comes from (container paths are lowercased: match case-insensitively)."""
    rel = container_path[len('assets/hotres/'):]
    p = HOT
    for part in rel.split('/'):
        hit = [c for c in p.iterdir() if c.name.lower() == part.lower()] if p.is_dir() else []
        if not hit:
            sys.exit(f'{container_path}: not in native/Assets/hotres')
        p = hit[0]
    return p


def set_line(lines: list, name: str, data: bytes):
    m = md5(data)
    for i, l in enumerate(lines):
        if l.startswith(name + '|'):
            lines[i] = f'{name}|{m}|{len(data)}|{m}'
            return
    sys.exit(f'updateFiles has no line for {name}')


def add_line(lines: list, name: str, data: bytes):
    """As set_line, for a file that may be new: the list is sorted by name."""
    if not any(l.startswith(name + '|') for l in lines):
        at = next((i for i, l in enumerate(lines) if i and (not l or l.split('|')[0] > name)), len(lines))
        lines.insert(at, name + '|')
    set_line(lines, name, data)


def code_version(dll: bytes) -> str:
    """The p<major>-<n> literal (Entry.GameCodeVersion) in a Game.dll: user strings are UTF-16."""
    found = {m.group().decode('utf-16-le') for m in re.finditer(rb'p' + bytes([0]) + rb'(?:[0-9]' + bytes([92]) + rb'x00)+-' + bytes([92]) + rb'x00(?:[0-9]' + bytes([92]) + rb'x00)+', dll)}
    return max(found, key=lambda s: [int(x) for x in s[1:].split('-')], default='')


def compile_code(folder: str) -> bytes:
    """Game.dll of a platform, compiled as its last Unity content build did, from the .cs files as they are now."""
    native = ROOT / 'native'
    define = {'Android': '-define:UNITY_ANDROID', 'StandaloneWindows64': '-define:UNITY_STANDALONE_WIN'}[folder]
    rsps = [p for p in native.glob('Library/Bee/artifacts/*e00d0P.dag/Game.rsp') if define in p.read_text(encoding='utf-8').splitlines()]
    if len(rsps) != 1:
        sys.exit(f'{folder}: {len(rsps)} compile recipes in native/Library/Bee (run a Unity content build once)')
    lines = rsps[0].read_text(encoding='utf-8').splitlines()
    out = ROOT / 'work' / 'fast_code' / folder
    out.mkdir(parents=True, exist_ok=True)
    keep = [l for l in lines if not (l.startswith('-out:') or l.startswith('-refout:') or (l.startswith('"') and l.endswith('.cs"')))]
    was = [l.strip('"') for l in lines if l.startswith('"') and l.endswith('.cs"')]
    roots = {x.split('/')[0] + '/' + x.split('/')[1] for x in was}
    if roots != {'Assets/Game'}:
        sys.exit(f'{folder}: unexpected source folders {sorted(roots)}')
    sub = [d.parent for d in (native / 'Assets' / 'Game').rglob('*.asmdef') if d.parent != native / 'Assets' / 'Game']
    now = [f.relative_to(native).as_posix() for f in sorted((native / 'Assets' / 'Game').rglob('*.cs')) if not any(s in f.parents for s in sub)]
    for what, fs in (('new', set(now) - set(was)), ('gone', set(was) - set(now))):
        if fs:
            print(f'  {folder}: {len(fs)} {what} source file(s): {", ".join(sorted(fs)[:5])}')
    rsp = out / 'Game.rsp'
    # no folder names of this machine in the DLL (the path of the debug file, caller file paths)
    nomap = [l for l in keep if not l.lower().startswith(('-pathmap:', '/pathmap:'))]
    maps = [f'-pathmap:"{native}"=.,"{out}"=.', f'-pdb:"{out / "Game.pdb"}"']
    rsp.write_text('\n'.join([f'-out:"{(out / "Game.dll").as_posix()}"', *nomap, *maps, *(f'"{f}"' for f in now)]) + '\n', encoding='utf-8')
    version = (native / 'ProjectSettings' / 'ProjectVersion.txt').read_text(encoding='utf-8').split('m_EditorVersion: ')[1].split()[0]
    data = next((d / version / 'Editor' / 'Data' for d in (Path('E:/Programs/Unity/Editors'), Path('C:/Program Files/Unity/Hub/Editor')) if (d / version).is_dir()), None)
    if data is None:
        sys.exit(f'Unity {version} not found')
    dotnet = next(data.glob('*/**/dotnet.exe'))
    res = subprocess.run([str(dotnet), 'exec', str(data / 'DotNetSdkRoslyn' / 'csc.dll'), '-nostdlib', '-noconfig', f'@{rsp.as_posix()}'], cwd=native, text=True,
                         encoding='utf-8', stdout=subprocess.PIPE, stderr=subprocess.STDOUT, creationflags=getattr(subprocess, 'CREATE_NO_WINDOW', 0))
    if res.returncode:
        sys.exit('\n'.join(l for l in res.stdout.splitlines() if 'error' in l) or res.stdout[-2000:])
    return (out / 'Game.dll').read_bytes()


def update_platform(folder: str, version: str, dry: bool, dll=None, take=None) -> list:
    root = CDN / folder
    ab = root / 'Assetbundles' / 'Android'
    changed = []
    plan = {}
    for bundle, find in ((LUA_BUNDLE, lua_changes), (CFG_BUNDLE, cfg_changes)):
        env = UnityPy.load(str(ab / bundle))
        ch = find(env)
        if ch:
            plan[bundle] = (env, ch)
            for p in ch:
                print(f'  {folder}: {bundle} <- {p}')
    uf_names = (ab / 'updateFiles').read_text(encoding='utf-8').split(chr(10))
    images = image_changes(ab, uf_names)
    for bundle, (_, _, png) in images.items():
        print(f'  {folder}: {bundle} <- images_replace/{png.name}')
    own = own_pictures(ab)
    for bundle, png in own.items():
        print(f'  {folder}: {bundle} <- {png.relative_to(native_pictures.SRC).as_posix()} ({"changed" if (ab / bundle).exists() else "new"})')
    maps = {b: src for b, src in native_maps.maps().items() if native_maps.outdated(ab, b, src)}
    for b, src in maps.items():
        print(f'  {folder}: {b} <- maps/{src.name} ({"changed" if (ab / b).exists() else "new"})')
    fx = {b: src for b, src in native_effects.effects().items() if native_effects.outdated(ab, b, src)}
    for b, src in fx.items():
        print(f'  {folder}: {b} <- effects/{src.name} ({"changed" if (ab / b).exists() else "new"})')
    skins = {b: h for b, h in native_heroes.heroes().items() if native_heroes.outdated(ab, b, *h)}
    for b, (_, src) in skins.items():
        print(f'  {folder}: {b} <- heroes/{src.name} ({"changed" if (ab / b).exists() else "new"})')
    taken = {}
    if take:
        src, names = take
        for b in names:
            data = (src / folder / 'Assetbundles' / 'Android' / b).read_bytes()
            if data != (ab / b).read_bytes():
                taken[b] = data
                print(f'  {folder}: {b} <- {src} ({len(data)} B)')
    if dll is not None:
        old, new = code_version((ab / 'Game.dll.bytes').read_bytes()), code_version(dll)
        print(f'  {folder}: Game.dll {old} -> {new} ({len(dll)} B)')
        if old == new:
            sys.exit(f'Entry.GameCodeVersion is still {new}: raise it, so the log tells the two apart')
    if not plan and not images and not own and not maps and not fx and not skins and not taken and dll is None:
        print(f'  {folder}: nothing changed')
        return []
    if dry:
        return list(plan) + list(images) + list(own) + list(maps) + list(fx) + list(skins) + list(taken) + (['Game.dll.bytes'] if dll is not None else [])
    uf = (ab / 'updateFiles').read_text(encoding='utf-8').split('\n')
    snap = (root / 'snapshot.txt').read_text(encoding='utf-8').split('\n')
    try:
        for bundle, (env, ch) in plan.items():
            data = patch_bundle(env, ch)
            (ab / bundle).write_bytes(data)
            set_line(uf, bundle, data)
            if any(l.startswith(bundle + '|') for l in snap):
                set_line(snap, bundle, data)
            changed.append(f'Assetbundles/Android/{bundle}')
            for path, text in ch.items():  # the Unity project gets the same text (next full build)
                hot_file(path).write_text(text, encoding='utf-8', newline='\n')
        for bundle, (env, tex, png) in images.items():
            data = patch_image(env, tex)
            (ab / bundle).write_bytes(data)
            set_line(uf, bundle, data)
            if any(l.startswith(bundle + '|') for l in snap):
                set_line(snap, bundle, data)
            changed.append(f'Assetbundles/Android/{bundle}')
            hot = hot_picture(png)  # the Unity project gets the same picture (next full build)
            if hot and hot.read_bytes() != png.read_bytes():
                hot.write_bytes(png.read_bytes())
        for b, data in taken.items():
            (ab / b).write_bytes(data)
            set_line(uf, b, data)
            if any(l.startswith(b + '|') for l in snap):
                set_line(snap, b, data)
            changed.append(f'Assetbundles/Android/{b}')
        if own or maps or fx or skins:
            files = {b: native_pictures.bundle(ab, b, png, folder.startswith('Standalone')) for b, png in own.items()}
            files.update({b: native_maps.bundle(ab, src) for b, src in maps.items()})
            files.update({b: native_effects.bundle(ab, src) for b, src in fx.items()})
            files.update({b: native_heroes.bundle(ab, *h) for b, h in skins.items()})
            files.update(native_pictures.add_to_index(ab, list(files), {b: native_maps.assets(files[b]) for b in (*maps, *fx, *skins)},
                                                      {**{b: o for src in maps.values() for b, o in native_maps.like(src).items()}, **{b: o for src in fx.values() for b, o in native_effects.like(src).items()},
                                                       **{b: native_heroes.like(*h) for b, h in skins.items()}}))
            for name, data in files.items():
                (ab / name).parent.mkdir(parents=True, exist_ok=True)
                (ab / name).write_bytes(data)
                add_line(uf, name, data)
                if any(l.startswith(name + '|') for l in snap):
                    set_line(snap, name, data)
                changed.append(f'Assetbundles/Android/{name}')
            bm = json.loads(native_pictures.BUNDLE_MAP.read_text(encoding='utf-8'))  # and the Unity project (next full build)
            native_pictures.install(bm)
            native_pictures.BUNDLE_MAP.write_text(json.dumps(bm, indent=1), encoding='utf-8')
        if dll is not None:
            (ab / 'Game.dll.bytes').write_bytes(dll)
            set_line(uf, 'Game.dll.bytes', dll)
            if any(l.startswith('Game.dll.bytes|') for l in snap):
                set_line(snap, 'Game.dll.bytes', dll)
            changed.append('Assetbundles/Android/Game.dll.bytes')
    except BaseException:  # stopped half way (a picture that does not fit ...): the lists must still match the files already written
        (ab / 'updateFiles').write_text('\n'.join(uf), encoding='utf-8', newline='\n')
        (root / 'snapshot.txt').write_text('\n'.join(snap), encoding='utf-8', newline='\n')
        raise
    man = re.sub(r'"version": "[^"]*"', f'"version": "{version}"', (root / 'manifest.json').read_text(encoding='utf-8'))
    (root / 'manifest.json').write_text(man, encoding='utf-8', newline='\n')
    (ab / 'manifest.json').write_text(man, encoding='utf-8', newline='\n')
    set_line(uf, 'manifest.json', man.encode('utf-8'))
    if any(l.startswith('manifest.json|') for l in snap):
        set_line(snap, 'manifest.json', man.encode('utf-8'))
    uf[0] = version
    snap[0] = version
    (ab / 'updateFiles').write_text('\n'.join(uf), encoding='utf-8', newline='\n')
    (root / 'snapshot.txt').write_text('\n'.join(snap), encoding='utf-8', newline='\n')
    return changed


def upload(folder: str, changed: list):
    ssh, key = os.environ.get('MT_DEPLOY_SSH'), os.environ.get('MT_DEPLOY_KEY')
    dest = os.environ.get('MT_NATIVE_DIR', '~/docker/penumbra/www/development/MyTurn/native')
    sudo = os.environ.get('MT_DEPLOY_SUDO')
    if not ssh:
        sys.exit('--upload needs MT_DEPLOY_SSH (user@host)')
    remote = f"cd {dest} && tar -xf -"
    remote = f"sudo -n -u {sudo} -H bash -lc '{remote}'" if sudo else remote
    cmd = ['ssh', '-o', 'BatchMode=yes'] + (['-i', key] if key else []) + [ssh, remote]

    def send(files):
        tar = subprocess.Popen(['tar', '-cf', '-'] + [f'{folder}/{f}' for f in files], cwd=CDN, stdout=subprocess.PIPE)
        subprocess.run(cmd, stdin=tar.stdout, check=True)
        if tar.wait() != 0:
            sys.exit('tar failed')
    send(changed)                                                                         # 1. the bundles
    send(['Assetbundles/Android/manifest.json', 'Assetbundles/Android/updateFiles', 'snapshot.txt'])  # 2. the lists
    send(['manifest.json'])                                                               # 3. what makes it current


LISTS = ['Assetbundles/Android/manifest.json', 'Assetbundles/Android/updateFiles', 'snapshot.txt', 'manifest.json']


def live_url(folder: str) -> str:
    return os.environ.get('MT_NATIVE_URL', 'https://myturn.eclip5e.com/native/').rstrip('/') + f'/{folder}/'


def not_live(folder: str) -> list:
    """The files of this content that the live file list does not have like this: more than the last change when an earlier version was
    only staged."""
    req = urllib.request.Request(live_url(folder) + f'Assetbundles/Android/updateFiles?t={os.getpid()}', headers={'User-Agent': 'curl/8'})
    entries = lambda text: {tuple(l.split('|')[:2]) for l in text.split('\n')[1:] if '|' in l}
    live = entries(urllib.request.urlopen(req, timeout=120).read().decode('utf-8'))
    mine = entries((CDN / folder / 'Assetbundles/Android/updateFiles').read_text(encoding='utf-8'))
    return sorted(f'Assetbundles/Android/{name}' for name, _ in mine - live if name != 'manifest.json')


def stage(folder: str, dst: Path):
    files = not_live(folder)
    shutil.rmtree(dst / 'native' / folder, ignore_errors=True)
    for f in files + LISTS:
        (dst / 'native' / folder / f).parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(CDN / folder / f, dst / 'native' / folder / f)
    print(f'  {folder}: {len(files)} files staged in {dst}')


def check(folder: str, changed: list):
    url = live_url(folder)
    nocache = f'?t={os.getpid()}'

    def get(path):   # Cloudflare answers Python's default User-Agent with 403
        return urllib.request.urlopen(urllib.request.Request(url + path, headers={'User-Agent': 'curl/8'}), timeout=120)

    uf = get('Assetbundles/Android/updateFiles' + nocache).read().decode('utf-8')
    want = {l.split('|')[0]: l.split('|')[1] for l in uf.split('\n')[1:] if '|' in l}
    for f in changed:
        name = f[len('Assetbundles/Android/'):]
        got = md5(get(f).read())
        print(f'  {folder}: {name} {"ok" if got == want.get(name) else "MISMATCH"}')
        if got != want.get(name):
            sys.exit(1)
    print(f'  {folder}: live version {uf.split(chr(10))[0]}')


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--version', required=True, help='new content version, e.g. 3.1.0-p1.90')
    ap.add_argument('--platforms', default='android,win64')
    ap.add_argument('--dry-run', action='store_true')
    ap.add_argument('--upload', action='store_true')
    ap.add_argument('--stage', metavar='DIR', help='collect what differs from the live content there instead of uploading')
    ap.add_argument('--code', action='store_true', help='also compile and ship Game.dll (C# changes)')
    ap.add_argument('--cdn', help='content folder to patch (default native/Build/cdn/native; for tests)')
    ap.add_argument('--take', nargs='+', metavar=('FOLDER', 'BUNDLE'), help='also ship these bundles (prefabs) as a Unity content build made them: its '
                    'content folder (native_build.py output, kept aside), then bundle names like assets/hotres/ui/ui_lobby.bundle')
    a = ap.parse_args()
    if a.cdn:
        global CDN
        CDN = Path(a.cdn).resolve()
    folders = [PLATFORMS[p.strip()] for p in a.platforms.split(',')]
    dlls = {f: compile_code(f) for f in folders} if a.code else {}   # all first: a compile error leaves everything untouched
    for folder in folders:
        changed = update_platform(folder, a.version, a.dry_run, dlls.get(folder), (Path(a.take[0]), a.take[1:]) if a.take else None)
        if changed and not a.dry_run and a.upload:
            changed = sorted({*changed, *not_live(folder)})
            upload(folder, changed)
            check(folder, changed)
        if a.stage and not a.dry_run:
            stage(folder, Path(a.stage))


if __name__ == '__main__':
    main()
