"""Ship Lua and config changes to the Unity port without Unity (seconds instead of a ~20 minute content build).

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

Not for: C# changes (Game.dll), new or changed pictures/prefabs, a new Lua file in a new slot (Module.lua's list changes
are fine: Module.lua is a content/lua script), the global 2.1 Lua. Those need tools/native_build.py.

  python -I tools/native_fast_update.py --version 3.1.0-p1.90              patch both platforms, list what changed
  python -I tools/native_fast_update.py --version 3.1.0-p1.90 --dry-run    only list what would change
  python -I tools/native_fast_update.py --version 3.1.0-p1.90 --upload     also upload (changed files, then lists,
                                                                           manifests last) and check the public URL
Upload settings (environment): MT_DEPLOY_SSH (user@host), MT_DEPLOY_KEY (ssh key file), MT_DEPLOY_SUDO (run as this user
on the server, optional), MT_NATIVE_DIR (the website's native/ folder on the server), MT_NATIVE_URL (its public URL).
"""
import argparse
import difflib
import hashlib
import os
import re
import subprocess
import sys
import urllib.request
from pathlib import Path

import UnityPy

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'cdn'))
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


def update_platform(folder: str, version: str, dry: bool) -> list:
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
    if not plan:
        print(f'  {folder}: nothing changed')
        return []
    if dry:
        return list(plan)
    uf = (ab / 'updateFiles').read_text(encoding='utf-8').split('\n')
    snap = (root / 'snapshot.txt').read_text(encoding='utf-8').split('\n')
    for bundle, (env, ch) in plan.items():
        data = patch_bundle(env, ch)
        (ab / bundle).write_bytes(data)
        set_line(uf, bundle, data)
        if any(l.startswith(bundle + '|') for l in snap):
            set_line(snap, bundle, data)
        changed.append(f'Assetbundles/Android/{bundle}')
        for path, text in ch.items():  # the Unity project gets the same text (next full build)
            hot_file(path).write_text(text, encoding='utf-8', newline='\n')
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


def check(folder: str, changed: list):
    url = os.environ.get('MT_NATIVE_URL', 'https://myturn.eclip5e.com/native/').rstrip('/') + f'/{folder}/'
    nocache = f'?t={os.getpid()}'
    uf = urllib.request.urlopen(url + 'Assetbundles/Android/updateFiles' + nocache, timeout=30).read().decode('utf-8')
    want = {l.split('|')[0]: l.split('|')[1] for l in uf.split('\n')[1:] if '|' in l}
    for f in changed:
        name = f[len('Assetbundles/Android/'):]
        got = md5(urllib.request.urlopen(url + f, timeout=120).read())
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
    ap.add_argument('--cdn', help='content folder to patch (default native/Build/cdn/native; for tests)')
    a = ap.parse_args()
    if a.cdn:
        global CDN
        CDN = Path(a.cdn).resolve()
    for p in a.platforms.split(','):
        folder = PLATFORMS[p.strip()]
        changed = update_platform(folder, a.version, a.dry_run)
        if changed and not a.dry_run and a.upload:
            upload(folder, changed)
            check(folder, changed)


if __name__ == '__main__':
    main()
