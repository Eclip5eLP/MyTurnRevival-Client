"""Fill the native/ Unity project with what comes from the original game (all of it git-ignored there):

  native/Assets/hotres/<path>          the original asset bundles listed in BUNDLES, at their original asset paths
                                       (Assets/HotRes/... in the 2.1 project; the rip lowercases folder names), so the
                                       ported AssetBundleManager finds them under the original names. Lua = global 2.1
                                       + content/lua; config tables = global 2.1 + content/cfg_patches + content/lang
                                       (same rules as cdn/build.py)
  native/Assets/Ripped/<path>          everything those assets and SCENES reference that is not in a listed bundle
  native/BundleMap.json                {bundle name: [asset paths]} for NativeBuild.BuildContent
  native/Assets/Game/Generated/        the game's C# as stubs (Assembly-CSharp + firstpass), compiled into the hot-update
                                       assembly `Game`; tolua's own classes are left out (real tolua lives in native/Assets/ToLua)
  native/Assets/Plugins/Ripped/        third-party DLLs from the build (stubs), minus the ones replaced by real code

Stubs that have a port in native/Assets/Game/Ported/<same relative path> (in git, same .meta GUID so prefabs still find
the script) are left out of Generated/; tools/native_port.py moves a stub there to start porting it.

Then: TMP references -> ugui 2.0 (tools/rip_remap_dll.py) and the stub fixes (tools/rip_fix_stubs.py).
Re-running replaces those folders. Input is only read.

Usage: python -I tools/native_import.py [--rip work/rip/cn21/ExportedProject] [--lua extracted/2.1/lua/TextAsset]
                                        [--cfg extracted/2.1/cfg/TextAsset] [--unity <Unity editor dir>]
"""
import argparse
import json
import time
import hashlib
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
NATIVE = ROOT / 'native'
CONTENT = ROOT / 'content'
# Bundles imported so far (grows with the port); names as in lists/manifest_2.1_all_bundles.txt. MainScene loads the first
# seven at start, the scenes preload ui_active/ui_sdk (login) and ui_lobby (home).
BUNDLES = [
    'assets/hotres/cfg.bundle', 'assets/hotres/shaders.bundle', 'assets/hotres/ui/ui_maincommon.bundle',
    'assets/hotres/ui/ui_common.bundle', 'assets/hotres/materials.bundle', 'assets/hotres/audio.bundle',
    'assets/hotres/lua.bundle', 'assets/hotres/ui/ui_active.bundle', 'assets/hotres/ui/ui_sdk.bundle',
    'assets/hotres/ui/ui_lobby.bundle',
]
# ... and every bundle under these prefixes (one picture per bundle: the game derives the bundle name from the asset path)
# Every content folder of the 2.1 manifest except fmod (FMOD is not used; all sound goes through AudioMgr). The battle
# needs battleground/hero/char (scenes, heroes, actors and their fx), music, vocal (hero voices) and uncompressed.
BUNDLE_PREFIXES = ['assets/hotres/sglpic/', 'assets/hotres/ui/', 'assets/hotres/battleground/', 'assets/hotres/hero/',
                   'assets/hotres/char/', 'assets/hotres/music/', 'assets/hotres/vocal/', 'assets/hotres/uncompressed/',
                   'assets/hotres/fmod/']   # FMOD master bank + strings (FmodMgr loads them before any event)
# Scenes (in data.unity3d in the original; here in a scene bundle of our own because they use hot-update scripts)
# The game's scenes, loaded by name from scenes.bundle. Not Scene_Obb (no OBB: the app ships its snapshot instead).
SCENES = ['Assets/Scenes/Scene_Main/Scene_Main.unity', 'Assets/Scenes/Scene_Login/Scene_Login.unity',
          'Assets/Scenes/Scene_Home/Scene_Home.unity', 'Assets/Scenes/Scene_Loading/Scene_Loading.unity',
          'Assets/Scenes/Scene_Common/Scene_Common.unity', 'Assets/Scenes/Scene_PVP/Scene_Pvp.unity',
          'Assets/Scenes/Scene_BattleLoading/Scene_BattleLoading.unity',
          'Assets/Scenes/Scene_ReconnectBsttleLoading/Scene_ReconnectBattleLoading.unity',
          'Assets/Scenes/Scene_VS/Scene_VS.unity',
          'Assets/Scenes/Scene_Upgrade/Scene_Upgrade.unity']   # the original in-app updater's screen
SCENE_BUNDLE = 'scenes.bundle'
TMP_DLL_GUID = '67dfb1fdfb2b407222eda8e23ac8b724'   # Unity.TextMeshPro.dll in the rip
# DLLs from the rip that are not used: TMP is in ugui 2.0; CString/Debugger come with real tolua
DROP_DLLS = {'Unity.TextMeshPro.dll', 'CString.dll', 'Debugger.dll', 'System.Runtime.CompilerServices.Unsafe.dll',
             'Google.Protobuf.dll',   # real Google.Protobuf in native/Assets/Plugins/Protobuf
             'DOTween.dll', 'DOTween43.dll', 'DOTween46.dll'}   # real DOTween in native/Assets/Plugins/DOTween
# stub files replaced by real tolua (native/Assets/ToLua) or by the shell
DROP_STUB_DIRS = {'LuaInterface', 'Properties',   # Properties/AssemblyInfo.cs: two of them would clash in one assembly
                  'ICSharpCode'}   # SharpZipLib: the real library is in native/Assets/Plugins/SharpZipLib
DROP_STUB_FILES = {'LuaClient.cs', 'LuaResLoader.cs', 'LuaLooper.cs', 'LuaCoroutine.cs', 'LuaProfiler.cs', 'LuaConst.cs',
                   'DelegateFactory.cs', 'LuaBinder.cs'}
# firstpass stubs outside FMOD/ and FMODUnity/ that are FMOD for Unity scripts (timeline, resonance addon)
FMOD_STUB_FILES = {'FMODEventMixerBehaviour', 'FMODEventPlayable', 'FMODEventPlayableBehavior', 'FMODEventTrack',
                   'FmodResonanceAudio', 'FmodResonanceAudioRoom'}
GUID_RE = re.compile(r'guid: ([0-9a-f]{32})')
YAML_EXT = {'.prefab', '.unity', '.asset', '.mat', '.anim', '.controller', '.overrideController', '.spriteatlas',
            '.playable', '.fontsettings', '.renderTexture', '.cubemap', '.mask'}


def closure(src_assets: Path, roots):
    guid_to_path = {}
    for meta in src_assets.rglob('*.meta'):
        m = GUID_RE.search(meta.read_text(encoding='utf-8', errors='replace'))
        if m:
            guid_to_path[m.group(1)] = meta.with_suffix('')
    want, todo = set(), list(roots)
    while todo:
        p = todo.pop()
        if p in want or not p.is_file():
            continue
        want.add(p)
        if p.suffix in YAML_EXT:
            for g in set(GUID_RE.findall(p.read_text(encoding='utf-8', errors='replace'))):
                t = guid_to_path.get(g)
                if t is not None and 'Scripts' not in t.relative_to(src_assets).parts[:1] \
                        and 'Plugins' not in t.relative_to(src_assets).parts[:1]:
                    todo.append(t)
    return want


def copy_with_meta(f: Path, dst: Path):
    dst.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(f, dst)
    meta = Path(str(f) + '.meta')
    if meta.exists():
        shutil.copy2(meta, Path(str(dst) + '.meta'))


def mark_as_dll(p: Path):
    """AssetRipper writes its stub assemblies without IMAGE_FILE_DLL (0x2000) in the PE header. Unity then treats them as
    executables (copies them as .exe) and IL2CPP fails looking for the entry assembly. Set the flag."""
    b = bytearray(p.read_bytes())
    pe = int.from_bytes(b[0x3c:0x40], 'little')
    off = pe + 4 + 18                       # COFF header Characteristics
    ch = int.from_bytes(b[off:off + 2], 'little')
    if not ch & 0x2000:
        b[off:off + 2] = (ch | 0x2000).to_bytes(2, 'little')
        p.write_bytes(bytes(b))


_T0 = time.time()
_print = print


def print(*args, **kw):   # noqa: A001  (timestamped and flushed, so a running build's log shows where the time goes)
    _print(f'[{time.time() - _T0:5.0f}s]', *args, flush=True, **kw)


def own_boards(native: Path, content: Path, bundle_map: dict):
    """content/native/battlegrounds/<stage>/Assets/**: battle boards of our own (native/Assets/Editor/StageBoards.cs),
    copied into the project, one bundle per board folder as the rip names them."""
    n = 0
    for root in sorted((content / 'native' / 'battlegrounds').glob('*/Assets')):
        for src in sorted(p for p in root.rglob('*') if p.is_file()):
            rel = src.relative_to(root).as_posix()                     # hotres/battleground/<board>/<file>
            dst = native / 'Assets' / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(src, dst)
            if not rel.endswith('.meta'):
                bundle = 'assets/' + '/'.join(rel.split('/')[:3]).lower() + '.bundle'
                bundle_map.setdefault(bundle, []).append('Assets/' + rel)
                n += 1
    print(f'boards of our own: {n} assets (content/native/battlegrounds)')


def fresh(d: Path):
    if d.exists():
        shutil.rmtree(d)
    meta = Path(str(d) + '.meta')
    if meta.exists():
        meta.unlink()
    d.mkdir(parents=True)


def _hash(path: str) -> str:
    h = hashlib.blake2b(digest_size=16)
    with open(path, 'rb') as fh:
        for chunk in iter(lambda: fh.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()


def _index(root: Path, prev: dict) -> dict:
    """rel path -> [size, mtime_ns, hash] for every file under root; the hash is taken from prev when size and mtime
    still match (the file was not touched since), so an unchanged tree is not read again."""
    out = {}
    for dirpath, _, files in os.walk(root):
        for fn in files:
            path = os.path.join(dirpath, fn)
            st = os.stat(path)
            rel = os.path.relpath(path, root)
            old = prev.get(rel)
            h = old[2] if old and old[0] == st.st_size and old[1] == st.st_mtime_ns else _hash(path)   # [size, mtime, hash, ...]
            out[rel] = [st.st_size, st.st_mtime_ns, h]
    return out


def main():
    """The import rebuilds native/Assets from the rip (deleting and rewriting whole folders keeps it simple and leaves
    nothing stale), but Unity is shown only what really changed:
      - a file whose content comes out the same gets its old timestamp back;
      - a file Unity rewrote after the last import (the build re-saves the rip's materials in its own format, an import
        upgrades an old .meta) keeps Unity's version, as long as the import writes the same as last time: otherwise
        every build would put the rip's version back and Unity would import thousands of assets again.
    work/import_index.json: rel path -> [size, mtime_ns, hash on disk, hash of what the import wrote]."""
    t0 = time.time()
    assets = NATIVE / 'Assets'
    index_file = ROOT / 'work' / 'import_index.json'
    prev = json.loads(index_file.read_text(encoding='utf-8')) if index_file.exists() else {}
    before = _index(assets, prev)
    # files Unity changed since the last import: their current content, to put back if the import writes the same again
    keep = {}
    for rel, (size, mtime, h) in before.items():
        out = _out(prev.get(rel))
        if out is not None and out != h and size < (8 << 20):
            keep[rel] = Path(assets, rel).read_bytes()
    print(f'index: {len(before)} files, {len(keep)} changed by Unity since the last import ({time.time() - t0:.0f} s)')
    _import()
    after = _index(assets, before)   # untouched files keep their hash; rewritten ones are hashed again
    restored = kept = changed = new = 0
    index = {}
    for rel, (size, mtime, h) in after.items():
        old = before.get(rel)
        path = os.path.join(assets, rel)
        if old is None:
            new += 1
        elif rel in keep and _out(prev.get(rel)) == h:
            with open(path, 'wb') as fh:      # the import wrote what it wrote last time: Unity's version stays
                fh.write(keep[rel])
            os.utime(path, ns=(os.stat(path).st_atime_ns, old[1]))
            size, mtime = old[0], old[1]
            index[rel] = [size, mtime, old[2], h]
            kept += 1
            continue
        elif old[2] == h:
            if old[1] != mtime:
                os.utime(path, ns=(os.stat(path).st_atime_ns, old[1]))
                mtime = old[1]
                restored += 1
        else:
            changed += 1
        index[rel] = [size, mtime, h, h]
    gone = sum(1 for rel in before if rel not in after)
    index_file.parent.mkdir(parents=True, exist_ok=True)
    index_file.write_text(json.dumps(index), encoding='utf-8')
    print(f'unchanged for Unity: {restored} rewritten files kept their timestamp, {kept} kept the version Unity saved; '
          f'{changed} changed, {new} new, {gone} gone ({time.time() - t0:.0f} s in all)')


def _out(entry):
    """What the import wrote last time (index entries from before this field: the hash taken right after that import)."""
    if not entry:
        return None
    return entry[3] if len(entry) > 3 else entry[2]


def _import():
    ap = argparse.ArgumentParser()
    ap.add_argument('--rip', default=str(ROOT / 'work' / 'rip' / 'cn21' / 'ExportedProject'))
    ap.add_argument('--lua', default=str(ROOT / 'extracted' / '2.1' / 'lua' / 'TextAsset'))
    ap.add_argument('--cfg', default=str(ROOT / 'extracted' / '2.1' / 'cfg' / 'TextAsset'))
    ap.add_argument('--unity', default=r'E:\Programs\Unity\Editors\6000.3.29f1\Editor')
    a = ap.parse_args()
    rip = Path(a.rip).resolve()
    src_assets = rip / 'Assets'
    abroot = src_assets / 'AssetBundles'

    # 1. assets: the listed bundles at their original paths, the scenes, and the closure of both
    hot = NATIVE / 'Assets' / 'hotres'
    ripped = NATIVE / 'Assets' / 'Ripped'
    fresh(hot)
    fresh(ripped)
    bundle_dirs = {}                       # rip folder of a bundle -> bundle name, for every bundle in the rip
    for line in (ROOT / 'lists' / 'manifest_2.1_all_bundles.txt').read_text(encoding='utf-8').split():
        if line.endswith('.bundle') and (abroot / line[:-len('.bundle')]).is_dir():
            bundle_dirs[abroot / line[:-len('.bundle')]] = line

    renamed = {}                           # rip file -> target, for files whose path another bundle already uses

    def target(f: Path) -> Path:
        # .../AssetBundles/<bundle folder>/hotres/... -> native/Assets/hotres/... ; anything else -> Assets/Ripped/<rel>
        if f in renamed:
            return renamed[f]
        for parent in f.parents:
            if parent in bundle_dirs:
                rel = f.relative_to(parent)
                if rel.parts[0] == 'hotres':     # has its original path (Assets/HotRes/...)
                    return NATIVE / 'Assets' / rel
                # no original path (AssetRipper's type folders: Font/, Sprite/, ...): not loaded by name
                return ripped / 'Bundled' / bundle_dirs[parent][:-len('.bundle')] / rel
            if parent == src_assets:
                break
        return ripped / f.relative_to(src_assets)

    def asset_path(f: Path) -> str:
        return 'Assets/' + target(f).relative_to(NATIVE / 'Assets').as_posix()

    def bundle_files(b: str):
        d = abroot / b[:-len('.bundle')]
        if not d.is_dir():
            sys.exit(f'{b}: not in the rip')
        return [f for f in d.rglob('*') if f.is_file() and f.suffix != '.meta']

    bundles = BUNDLES + sorted(b for b in bundle_dirs.values() if b not in BUNDLES and b.startswith(tuple(BUNDLE_PREFIXES)))
    roots = [f for b in bundles for f in bundle_files(b)] + [src_assets / sc[len('Assets/'):] for sc in SCENES]
    files = closure(src_assets, roots)
    owner = {}
    for f in sorted(files):
        t = target(f)
        if t in owner and owner[t] != f:   # two bundles with an asset at the same path (different GUIDs): keep both
            renamed[f] = t.with_name(f'{t.stem}__{bundle_dirs.get(next((p for p in f.parents if p in bundle_dirs), None), "x").split("/")[-1][:-7]}{t.suffix}')
            t = renamed[f]
        owner[t] = f
        copy_with_meta(f, t)
    # 1a. a bundle holding both <X>.fbx and <X>.prefab: the rip writes the model as <X>.prefab and the real prefab as
    #     <X>_0.prefab, so the game loaded the bare model (battlegrounds without "Location", the turn button without its
    #     scripts). native/FbxPrefabSwaps.json lists them (found from the original bundles' containers); swap the two
    #     files with their .meta, so GUID references follow the content.
    for rel in json.loads((NATIVE / 'FbxPrefabSwaps.json').read_text(encoding='utf-8')):
        model = NATIVE / rel
        real = model.with_name(model.stem + '_0.prefab')
        if model.exists() and real.exists():
            tmp = model.with_name(model.stem + '__swap.prefab')
            for suffix in ('', '.meta'):
                os.replace(str(model) + suffix, str(tmp) + suffix)
                os.replace(str(real) + suffix, str(model) + suffix)
                os.replace(str(tmp) + suffix, str(real) + suffix)
    bundle_map = {b: sorted(asset_path(f) for f in bundle_files(b)) for b in bundles}
    bundle_map[SCENE_BUNDLE] = [asset_path(src_assets / sc[len('Assets/'):]) for sc in SCENES]

    # 1b. pictures the live CDN serves from CN 1.6 / the 2020 APK, which CN 2.1 has not (English rule pages, a few
    #     backgrounds): tools/native_rip_extra.py rips them to work/rip/live_extra in the same layout
    extra_list = ROOT / 'lists' / 'live_extra_bundles.txt'
    extra_root = ROOT / 'work' / 'rip' / 'live_extra' / 'ExportedProject' / 'Assets' / 'AssetBundles'
    n_extra = 0
    for line in extra_list.read_text(encoding='utf-8').splitlines() if extra_list.exists() else []:
        b = line.split('\t')[0]
        if not b or b in bundle_map:
            continue
        d = extra_root / b[:-len('.bundle')]
        if not d.is_dir():
            sys.exit(f'{b}: not in work/rip/live_extra (python -I tools/native_rip_extra.py)')
        paths = []
        for f in sorted(p for p in d.rglob('*') if p.is_file() and p.suffix != '.meta'):
            rel = f.relative_to(d)
            t = NATIVE / 'Assets' / rel if rel.parts[0] == 'hotres' else ripped / 'Bundled' / b[:-len('.bundle')] / rel
            copy_with_meta(f, t)
            paths.append('Assets/' + t.relative_to(NATIVE / 'Assets').as_posix())
        bundle_map[b] = paths
        n_extra += 1
    print(f'live extra: {n_extra} bundles from work/rip/live_extra')
    print(f'assets: {len(files)} files')

    # 2a. Lua: the rip's lua bundle is CN 2.1; the revival runs global 2.1 + content/lua (new scripts in LUA_SLOTS slots)
    sys.path.insert(0, str(ROOT / 'cdn'))
    import build as cdn_build
    over = {cdn_build.LUA_SLOTS.get(p.name, p.name): p for p in sorted((ROOT / 'content' / 'lua').glob('*.lua'))}
    n_glob = n_over = 0
    import difflib
    by_name = {}
    for f in (hot / 'lua').rglob('*.lua.bytes'):
        by_name.setdefault(f.name[:-len('.bytes')], []).append(f)
    for name, targets in sorted(by_name.items()):
        src = over.pop(name, None)
        if src is not None:
            n_over += 1
        elif (Path(a.lua) / name).is_file():
            src = Path(a.lua) / name
            n_glob += 1
        if src is None:
            continue
        if len(targets) > 1:
            # the flat 2.1 extract has one file per name (e.g. functions.lua: tolua's misc/ and the game's utility/):
            # replace the copy it is closest to, keep the other
            text = src.read_text(encoding='utf-8', errors='replace')
            targets = [max(targets, key=lambda t: difflib.SequenceMatcher(
                None, t.read_text(encoding='utf-8', errors='replace'), text).quick_ratio())]
        for f in targets:
            shutil.copy2(src, f)
    if over:
        sys.exit(f'content/lua: no such script in lua.bundle: {sorted(over)}')
    print(f'lua: {n_glob} from global 2.1, {n_over} from content/lua')

    # 2b. config tables: global 2.1 + content/cfg_patches + content/lang (cdn/build.py's rules)
    version = (ROOT / 'content' / 'res_version.txt').read_text(encoding='utf-8').strip()
    patches, lang, rules = cdn_build.cfg_sources(version)
    n_cfg = n_pat = 0
    for f in (hot / 'cfg').rglob('Cfg_*.json'):
        g = Path(a.cfg) / f.stem
        if not g.is_file():
            print(f'  cfg {f.stem}: not in global 2.1, CN version kept')
            continue
        text = g.read_text(encoding='utf-8')
        new = cdn_build.patch_cfg_table(f.stem, text, patches, lang, rules)
        n_pat += new is not None
        f.write_text(new if new is not None else text, encoding='utf-8', newline='\n')
        n_cfg += 1
    print(f'cfg: {n_cfg} tables from global 2.1, {n_pat} patched')

    # 3. C# stubs -> hot-update assembly
    gen = NATIVE / 'Assets' / 'Game' / 'Generated'
    ported = NATIVE / 'Assets' / 'Game' / 'Ported'
    fresh(gen)
    count = skipped = 0
    fmod_dir = NATIVE / 'Assets' / 'Plugins' / 'FMOD'
    if not (fmod_dir / 'FMODUnity.asmdef').exists():
        sys.exit('native/Assets/Plugins/FMOD missing: python -I tools/native_fmod.py <fmodstudio20009.unitypackage>')
    fmod_scripts = {p.stem: GUID_RE.search(Path(str(p) + '.meta').read_text(encoding='utf-8')).group(1)
                    for p in fmod_dir.rglob('*.cs')}
    stub_repoint = {}                       # rip stub script guid -> FMOD package script guid (scene/prefab references)
    for sub, name in (('Scripts/Assembly-CSharp', 'Assembly-CSharp'), ('Plugins/Assembly-CSharp-firstpass', 'firstpass')):
        base = src_assets / sub
        for f in base.rglob('*.cs'):
            rel = f.relative_to(base)
            if rel.parts[0] in DROP_STUB_DIRS or f.name in DROP_STUB_FILES or f.name.endswith('Wrap.cs'):
                continue                    # *Wrap.cs: tolua wraps, regenerated by NativeBuild.GenLua into Game/LuaWrap
            if name == 'firstpass' and (rel.parts[0] in ('FMOD', 'FMODUnity') or f.stem in FMOD_STUB_FILES):
                # FMOD for Unity itself (tools/native_fmod.py), in the player: the stub's references go to the real script
                if f.stem in fmod_scripts:
                    stub_repoint[GUID_RE.search(Path(str(f) + '.meta').read_text(encoding='utf-8')).group(1)] = fmod_scripts[f.stem]
                continue
            if name == 'firstpass' and rel.parts[0] == 'Protocol':
                continue                    # replaced by protoc output below
            if (ported / name / rel).exists():
                skipped += 1
                continue
            copy_with_meta(f, gen / name / rel)
            count += 1
    print(f'stubs: {count} files ({skipped} ported)')
    n_fmod_refs = 0
    for f in [*hot.rglob('*'), *ripped.rglob('*')]:
        if f.suffix not in YAML_EXT or not f.is_file():
            continue
        txt = f.read_text(encoding='utf-8', errors='replace')
        new = txt
        for old_g, new_g in stub_repoint.items():
            new = new.replace(f'guid: {old_g}, type: 3', f'guid: {new_g}, type: 3')
        if new != txt:
            n_fmod_refs += 1
            f.write_text(new, encoding='utf-8', newline='\n')
    print(f'fmod: {len(stub_repoint)} stub scripts replaced by FMOD for Unity, references in {n_fmod_refs} files')

    # 3-. [EventMethod("...")] event names the stubs lost (native/EventMethods.json, tools/native_eventmethods.py)
    subprocess.run([sys.executable, '-I', str(ROOT / 'tools' / 'native_eventmethods.py'), 'apply', str(gen)], check=True)

    # 3a. tolua wraps: generated by NativeBuild.GenLua (tolua's generator, the original export list in
    #     native/ToLuaTypes.txt). Until then a binder that registers nothing, so the game compiles.
    luawrap = NATIVE / 'Assets' / 'Game' / 'LuaWrap'
    luawrap.mkdir(parents=True, exist_ok=True)
    if not (luawrap / 'LuaBinder.cs').exists():
        (luawrap / 'LuaBinder.cs').write_text(
            '// Placeholder until NativeBuild.GenLua generates the wraps and the real binder here.\n'
            'using LuaInterface;\n\npublic static class LuaBinder\n{\n    public static void Bind(LuaState L)\n    {\n'
            '        L.BeginModule(null);\n        L.EndModule();\n    }\n}\n', encoding='utf-8')
    if not (luawrap / 'GameDelegateFactory.cs').exists():
        (luawrap / 'GameDelegateFactory.cs').write_text(
            "// Placeholder until NativeBuild.GenLua generates the game's Lua delegate creators here.\n"
            'public class GameDelegateFactory\n{\n    public static void Register()\n    {\n    }\n}\n', encoding='utf-8')

    # 3b. protocol classes: protoc (official Google.Protobuf.Tools 3.21.12, unpacked to tools/bin/protoc) on the schema
    #     the server uses; same class names as the original client (request1002, AddField, ...)
    protoc = ROOT / 'tools' / 'bin' / 'protoc' / 'windows_x64' / 'protoc.exe'
    proto_dir = gen / 'Protocol'
    proto_dir.mkdir(parents=True)
    client_proto = ROOT / 'work' / 'proto' / 'Protocol.proto'     # enums nested back as in the original classes
    client_proto.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run([sys.executable, '-I', str(ROOT / 'tools' / 'native_proto.py'), str(ROOT / 'server' / 'proto_cs' / 'Protocol.proto'),
                    str(src_assets / 'Plugins' / 'Assembly-CSharp-firstpass' / 'Protocol'), str(client_proto)], check=True)
    subprocess.run([str(protoc), '-I', str(client_proto.parent), '-I', str(protoc.parent.parent),
                    f'--csharp_out={proto_dir}', str(client_proto)], check=True)
    print('protocol: Protocol.cs from server/proto_cs/Protocol.proto')

    # 4. plugin DLLs
    plug = NATIVE / 'Assets' / 'Plugins' / 'Ripped'
    fresh(plug)
    for f in (src_assets / 'Plugins').glob('*.dll'):
        if f.name not in DROP_DLLS:
            copy_with_meta(f, plug / f.name)
            mark_as_dll(plug / f.name)

    # 5. fixes
    ugui_tmp = Path(a.unity) / 'Data' / 'Resources' / 'PackageManager' / 'BuiltInPackages' / 'com.unity.ugui' / 'Runtime' / 'TMP'
    py = [sys.executable, '-I']
    subprocess.run(py + [str(ROOT / 'tools' / 'rip_remap_dll.py'), str(NATIVE), TMP_DLL_GUID, str(ugui_tmp)], check=True)
    subprocess.run(py + [str(ROOT / 'tools' / 'rip_fix_stubs.py'), str(gen)], check=True)
    texture_settings(NATIVE / 'Assets')
    sprite_rects(NATIVE / 'Assets')

    # 6a. TextMesh Pro essentials (settings, default font, TMP shaders) from Unity's own .unitypackage (tar.gz of
    #     <guid>/{asset, asset.meta, pathname}); unpacked here because ImportPackage is asynchronous in batch mode
    tmp_pkg = Path(a.unity) / 'Data' / 'Resources' / 'PackageManager' / 'BuiltInPackages' / 'com.unity.ugui' / \
        'Package Resources' / 'TMP Essential Resources.unitypackage'
    if not (NATIVE / 'Assets' / 'TextMesh Pro').exists() and tmp_pkg.exists():
        unpack_unitypackage(tmp_pkg, NATIVE)

    # 6. shaders: AssetRipper exports shaders as dummies (properties only). Replace them:
    #    - by our rewrite in native/ShaderOverrides/ (same `Shader "Name"`), keeping the file and its GUID, or
    #    - by the real shader in a Unity package (TMP in ugui): materials are pointed at the package shader's GUID.
    pkg_shaders = {}
    package_shaders = list((Path(a.unity) / 'Data' / 'Resources' / 'PackageManager' / 'BuiltInPackages').rglob('*.shader'))
    package_shaders += list((NATIVE / 'Assets' / 'TextMesh Pro').rglob('*.shader'))   # from NativeBuild.Setup (TMP essentials)
    for sh in package_shaders:
        name = shader_name(sh)
        meta = Path(str(sh) + '.meta')
        if name and meta.exists():
            g = GUID_RE.search(meta.read_text(encoding='utf-8', errors='replace'))
            if g:
                pkg_shaders.setdefault(name, g.group(1))
    overrides = {shader_name(p): p for p in (NATIVE / 'ShaderOverrides').glob('*.shader')}
    # Keywords must be multi_compile: the shaders live in shaders.bundle and every material in another bundle, and Unity
    # compiles a shader_feature variant only for materials in the shader's own bundle, so all keyword variants were
    # stripped (the login dust rendered without dissolve/mask). The original compiled every combination as well.
    sf = [p.name for p in overrides.values() if re.search(r'#pragma\s+shader_feature', p.read_text(encoding='utf-8'))]
    if sf:
        sys.exit(f'native/ShaderOverrides: shader_feature strips the keyword variants out of the bundles, use multi_compile: {sf}')
    repoint = {}
    for sh in [*hot.rglob("*.shader"), *ripped.rglob("*.shader")]:
        name = shader_name(sh)
        if name in overrides:
            shutil.copy2(overrides[name], sh)
            print(f'shader {name}: our rewrite')
        elif name in pkg_shaders:
            g = GUID_RE.search(Path(str(sh) + '.meta').read_text(encoding='utf-8')).group(1)
            repoint[g] = pkg_shaders[name]
            sh.unlink()
            Path(str(sh) + '.meta').unlink()
            print(f'shader {name}: package shader')
        else:
            print(f'shader {name}: still a dummy')
    if repoint:
        for mat in [*hot.rglob("*.mat"), *ripped.rglob("*.mat")]:
            txt = mat.read_text(encoding='utf-8', errors='replace')
            new = txt
            for old, newg in repoint.items():
                new = new.replace(f'guid: {old}, type: 3', f'guid: {newg}, type: 3')
            if new != txt:
                mat.write_text(new, encoding='utf-8', newline='\n')


    # 6a. English images (content/images_en/<Asset>_en.png, as cdn/build.py ships them): Cfg_Language's en column points
    #     at <Asset>_en.png next to the Chinese <Asset>.png; the game loads it from <path>/<asset>_en.bundle. Each becomes
    #     that asset (the Chinese picture's import settings, a new GUID) in that bundle. image_translations.json "carriers":
    #     the English picture replaces an unused picture in place; "bundle_sources": the Chinese picture to copy from
    #     has another name.
    import hashlib
    spec = json.loads((ROOT / 'content' / 'image_translations.json').read_text(encoding='utf-8'))
    carriers = {k.lower(): v.lower() for k, v in spec.get('carriers', {}).items() if not k.startswith('_')}
    sources = {k.lower(): v.lower() for k, v in spec.get('bundle_sources', {}).items() if not k.startswith('_')}
    pngs = {p.stem.lower(): p for p in hot.rglob('*.png')}
    n_en = n_carried = 0
    missing_en = []
    for png in sorted((ROOT / 'content' / 'images_en').glob('*_en.png')):
        stem = png.stem.lower()                      # e.g. sglpic_event_mainad0001_en
        base = stem[:-len('_en')]
        if base in carriers:
            target = pngs.get(carriers[base])
            if target is None:
                missing_en.append(png.name)
                continue
            shutil.copy2(png, target)                # keeps the carrier's .meta / GUID: Cfg_Language points at its path
            n_carried += 1
            continue
        src = pngs.get(sources.get(stem, base))
        if src is None:
            missing_en.append(png.name)
            continue
        # next to the Chinese picture; bundle_sources: in the source's folder under the English image's own name
        dst = src.with_name(png.name) if src.stem.lower() != base else src.with_name(src.stem + '_en.png')
        shutil.copy2(png, dst)
        meta = Path(str(src) + '.meta').read_text(encoding='utf-8')
        new_guid = hashlib.md5(('revival-en:' + dst.name.lower()).encode()).hexdigest()
        Path(str(dst) + '.meta').write_text(GUID_RE.sub(f'guid: {new_guid}', meta, count=1), encoding='utf-8')
        rel = 'Assets/' + dst.relative_to(NATIVE / 'Assets').as_posix()
        bundle_map['assets/' + dst.relative_to(NATIVE / 'Assets').with_suffix('').as_posix().lower() + '.bundle'] = [rel]
        n_en += 1
    print(f'english images: {n_en} new _en bundles, {n_carried} carried' +
          (f', not found: {" ".join(missing_en)}' if missing_en else ''))


    # 6a2. content/native/sprites/<Sprite>.png: replace a sprite's picture inside its atlas (same size), e.g. the login logo
    from PIL import Image
    sprite_files = {p.stem.lower(): p for p in [*hot.rglob('*.asset'), *ripped.rglob('*.asset')]}
    tex_by_guid = {}
    for meta in [*hot.rglob('*.png.meta'), *ripped.rglob('*.png.meta')]:
        g = GUID_RE.search(meta.read_text(encoding='utf-8', errors='replace'))
        if g:
            tex_by_guid[g.group(1)] = Path(str(meta)[:-len('.meta')])
    for png in sorted((ROOT / 'content' / 'native' / 'sprites').glob('*.png')):
        sp = sprite_files.get(png.stem.lower())
        if sp is None:
            print(f'  sprite {png.stem}: not in the import')
            continue
        y = sp.read_text(encoding='utf-8')
        rect = re.search(r'm_Rect:\s*serializedVersion: \d+\s*x: ([\d.]+)\s*y: ([\d.]+)\s*width: ([\d.]+)\s*height: ([\d.]+)', y)
        tex = tex_by_guid.get(re.search(r'texture: \{fileID: \d+, guid: (\w+)', y).group(1))
        new = Image.open(png).convert('RGBA')
        x0, y0, w, h = (int(float(v)) for v in rect.groups())
        if tex is None or new.size != (w, h):
            print(f'  sprite {png.stem}: atlas not found or size {new.size} != {(w, h)}')
            continue
        atlas = Image.open(tex).convert('RGBA')
        top = atlas.height - y0 - h                  # Unity's sprite rect is bottom-up
        atlas.paste(Image.new('RGBA', (w, h)), (x0, top))
        atlas.paste(new, (x0, top))
        atlas.save(tex)
        print(f'  sprite {png.stem}: replaced in {tex.name}')

    # 6a2b. what the APK's CDN build (cdn/build.py) swaps inside bundles: content/images_replace/<bundle name>.png replaces
    #       the picture of that bundle (same size; the guild emblems), content/video_en/cinematics_N.m4v the tutorial
    #       cinematic N (English signs). Here they are plain files: the picture/video asset is overwritten, .meta kept.
    n_img = n_vid = 0
    for png in sorted((CONTENT / 'images_replace').glob('*.png')) if (CONTENT / 'images_replace').exists() else []:
        hits = [p for p in (NATIVE / 'Assets' / 'hotres').rglob('*.png') if p.stem.lower() == png.stem.lower()]
        if len(hits) != 1:
            print(f'WARNING: images_replace/{png.name}: {len(hits)} pictures named so')
            continue
        shutil.copy2(png, hits[0])
        n_img += 1
    for video in sorted((CONTENT / 'video_en').glob('cinematics_*.m4v')) if (CONTENT / 'video_en').exists() else []:
        dst = NATIVE / 'Assets' / 'hotres' / 'uncompressed' / f'UI_Tutorial_Cinematics_{video.stem.split("_")[-1]}.m4v'
        if dst.exists():
            shutil.copy2(video, dst)
            n_vid += 1
        else:
            print(f'WARNING: video_en/{video.name}: no {dst.name}')
    print(f'replaced: {n_img} pictures (content/images_replace), {n_vid} videos (content/video_en)')

    # 6a3. Spine: the port has no spine-unity runtime (licence); the one skeleton the game uses (the login KV) is played
    #      by our KvSkeleton (native/Assets/Game/Revival/Spine). Prefabs get it in place of SkeletonAnimation.
    n_spine = spine_to_kv([*hot.rglob('*.prefab'), *ripped.rglob('*.prefab')], [hot, ripped])
    print(f'spine: {n_spine} SkeletonAnimation -> KvSkeleton')

    # 6a4. the global 2.1 layout where its copy of a bundle differs from the CN rip (native/Global21Layout.json,
    #      tools/global21_layout.py): the live client runs global 2.1's ui_maincommon (login buttons 142 units lower)
    n_layout = global21_layout(hot)
    print(f'global 2.1 layout: {n_layout} RectTransforms')

    # 6b. Chinese text baked into the CN prefabs/scenes -> English, with the map the Android content build uses
    #     (tools/ui_fill_fields.text_map: content/ui_text.json over exact Cfg_Language zh->en matches). Single-line
    #     m_Text (UGUI) / m_text (TMP) values only; the game sets most texts from LanguageMgr keys at run time anyway.
    sys.path.insert(0, str(ROOT / 'tools'))
    from ui_fill_fields import text_map, CJK
    tmap = text_map()
    line_re = re.compile(r'^(\s*m_[Tt]ext: )(.*)$', re.M)

    def translate(m):
        raw = m.group(2)
        if raw.startswith('"'):
            try:
                val = json.loads(raw)
            except ValueError:
                return m.group(0)
        elif raw.startswith("'"):
            val = raw[1:-1].replace("''", "'")
        else:
            val = raw
        if not CJK.search(val):
            return m.group(0)
        en = tmap.get(val.strip())
        if en is None:
            return m.group(0)
        return m.group(1) + json.dumps(en, ensure_ascii=False)

    n_files = n_texts = 0
    for f in [*hot.rglob('*.prefab'), *ripped.rglob('*.prefab'), *ripped.rglob('*.unity')]:
        txt = f.read_text(encoding='utf-8', errors='replace')
        if not CJK.search(txt):
            continue
        new, n = line_re.subn(translate, txt)
        if new != txt:
            n_texts += sum(1 for a, b in zip(txt.splitlines(), new.splitlines()) if a != b)
            n_files += 1
            f.write_text(new, encoding='utf-8', newline='\n')
    print(f'ui text: {n_texts} Chinese texts translated in {n_files} prefabs/scenes')

    # 6c. UnityEvent arguments name their type assembly-qualified ("Game.UI.Logic.CommonCardItem, Assembly-CSharp").
    #     The game's classes live in the hot-update assembly Game now; Unity resolves the argument type by that name and,
    #     when it fails, drops the call without a word (card taps in the collection / deck editor / reward choices,
    #     ToggleButton tabs: 105 calls in 23 prefabs). Point them at the assembly each type lives in now.
    assembly_of = {'Assembly-CSharp': 'Game', 'Assembly-CSharp-firstpass': 'Game'}
    known = {'UnityEngine', 'UnityEngine.UI', 'UnityEngine.CoreModule', 'Unity.TextMeshPro', 'Game', 'FMODUnity'}
    arg_re = re.compile(r'(m_ObjectArgumentAssemblyTypeName: [^,\n]+, )([A-Za-z0-9_.-]+)')
    n_args = n_files = 0
    for f in [*hot.rglob('*'), *ripped.rglob('*')]:
        if f.suffix not in ('.prefab', '.unity', '.asset') or not f.is_file():
            continue
        txt = f.read_text(encoding='utf-8', errors='replace')
        if 'm_ObjectArgumentAssemblyTypeName' not in txt:
            continue

        def fix_arg(m):
            nonlocal n_args
            asm = m.group(2)
            if asm in assembly_of:
                n_args += 1
                return m.group(1) + assembly_of[asm]
            if asm not in known:
                sys.exit(f'{f}: UnityEvent argument type in unknown assembly {asm}: map it in step 6c')
            return m.group(0)
        new = arg_re.sub(fix_arg, txt)
        if new != txt:
            n_files += 1
            f.write_text(new, encoding='utf-8', newline='\n')
    print(f'event arguments: {n_args} types pointed at their assembly in {n_files} prefabs/scenes')

    # 6d2. InputField's End Edit event: newer UGUI reads the old key (m_OnEndEdit) as On Submit (Enter / the phone keyboard's
    #      Done only), so on PC leaving the field did nothing and the Circle's reply button stayed grey. Its new key.
    n_fields = 0
    for f in [*hot.rglob('*.prefab'), *ripped.rglob('*.prefab'), *ripped.rglob('*.unity')]:
        data = f.read_bytes()
        if b'm_OnEndEdit:' in data:
            n_fields += data.count(b'm_OnEndEdit:')
            f.write_bytes(data.replace(b'm_OnEndEdit:', b'm_OnDidEndEdit:'))
    print(f'input fields: End Edit of {n_fields} moved to its new key')

    # 6d. fonts: empty zero-width glyphs for the name-badge mark and keys (tools/native_fonts.py; Revival.Game.NameBadges),
    #     so marked names print as plain names instead of the OS fallback font's dashed boxes
    sys.path.insert(0, str(ROOT / 'tools'))
    import native_fonts
    print(f'fonts: badge characters added to {native_fonts.patch_fonts(NATIVE / "Assets")} font(s)')

    # 6e. English hero voices (the 0.7 English APK's recordings): clips + their bundles
    import native_voice_en
    native_voice_en.install(bundle_map)

    # 6f. battle boards of our own, the Battle map choices besides the rip's
    own_boards(NATIVE, CONTENT, bundle_map)

    # 7. bundle map for NativeBuild: only files that are still there (package shaders replace some), each asset in one
    #    bundle (bundles of the original share a few assets, e.g. TMP shaders; Unity allows one bundle per asset)
    seen = set()
    for b in bundle_map:
        bundle_map[b] = [p for p in bundle_map[b] if (NATIVE / p).exists() and p not in DROPPED_SPRITE_ASSETS
                         and not (p in seen or seen.add(p))]
    (NATIVE / 'BundleMap.json').write_text(json.dumps(bundle_map, indent=1), encoding='utf-8')
    print(f'bundles: {len(bundle_map)} ({sum(map(len, bundle_map.values()))} assets) -> native/BundleMap.json')

    # 7a. each asset's name in its bundle = the path the original bundle listed it under (native/OriginalAssetPaths.json,
    #     tools/native_containers.py), which is what the game loads it by. The rip changed some extensions (audio .wav ->
    #     .ogg, atlas sprites .png -> a Sprite .asset, video .mp4 -> .m4v): matched by bundle, folder and file name.
    #     NativeBuild names the assets so (addressable names) and keys assetmap.tsv by them.
    originals = json.loads((NATIVE / 'OriginalAssetPaths.json').read_text(encoding='utf-8'))
    names, n_renamed, unmatched, ambiguous = {}, 0, [], []
    for b, assets in bundle_map.items():
        orig = originals.get(b)
        if not orig:
            continue                                   # a bundle of our own: assets keep their paths
        orig_set = set(orig)
        by_stem = {}
        for o in orig:
            by_stem.setdefault(o.rsplit('.', 1)[0].strip(), []).append(o)   # some originals: "name .prefab"
        for p in assets:
            low = p.lower()
            if low in orig_set:
                continue
            cands = by_stem.get(low.rsplit('.', 1)[0].strip(), [])
            cands = [c for c in cands if c not in assets_lower(assets)]
            if len(cands) == 1:
                names[low] = cands[0]
                n_renamed += 1
            elif len(cands) > 1:
                ambiguous.append(f'{p}: {cands}')
            elif low.startswith('assets/hotres/'):
                unmatched.append(p)
    (NATIVE / 'AssetNames.json').write_text(json.dumps(names, indent=0, sort_keys=True) + '\n', encoding='utf-8')
    print(f'asset names: {n_renamed} assets named by their original path (other extension), '
          f'{len(unmatched)} hotres assets without an original path, {len(ambiguous)} ambiguous -> native/AssetNames.json')
    for a in ambiguous[:10]:
        print('  ambiguous:', a)



def assets_lower(assets):
    """lowercased asset paths of one bundle (cached per list object)"""
    key = id(assets)
    if _ASSETS_LOWER.get(key, (None,))[0] is not assets:
        _ASSETS_LOWER[key] = (assets, {a.lower() for a in assets})
    return _ASSETS_LOWER[key][1]


_ASSETS_LOWER = {}

def unpack_unitypackage(pkg: Path, project: Path):
    import tarfile
    entries = {}
    with tarfile.open(pkg, 'r:gz') as tf:
        for m in tf.getmembers():
            if not m.isfile():
                continue
            guid, _, kind = m.name.lstrip('./').partition('/')
            entries.setdefault(guid, {})[kind] = tf.extractfile(m).read()
    n = 0
    for guid, e in entries.items():
        if 'pathname' not in e:
            continue
        rel = e['pathname'].decode('utf-8').splitlines()[0].strip()
        if not rel.startswith('Assets/') or '..' in rel:
            continue
        dst = project / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        if 'asset' in e:
            dst.write_bytes(e['asset'])
            n += 1
        if 'asset.meta' in e:
            Path(str(dst) + '.meta').write_bytes(e['asset.meta'])
    print(f'unpacked {pkg.name}: {n} files')


# spine-unity.dll (stub in the rip) and its MonoBehaviours, by the fileID Unity gives a class in a DLL
SPINE_DLL_GUID = 'ebe353a9e51fc6708625f16edcb81e06'
SPINE_SKELETON_ANIMATION, SPINE_SKELETON_UTILITY, SPINE_SKELETON_UTILITY_BONE = 354902358, 982883874, 1671444937
# our replacements (native/Assets/Game/Revival/Spine/*.cs.meta)
# 5a. texture import settings as the original textures were. The rip's .meta files name the original format (top-level
#     textureFormat) but leave Unity's defaults on, which change the pictures:
#     - alphaIsTransparency fills the colour of fully transparent pixels from their neighbours. The game draws many
#       textures premultiplied or additive (Spine KV: Blend One OneMinusSrcAlpha; light effects: Blend One One), where
#       those pixels then show: fringes on the login characters, hard-edged lighting quads in the lobby. Off.
#     - every texture compressed: the game shipped some uncompressed (RGBA32/RGB24/Alpha8: the KV, gradients, lights)
#       on purpose; those stay uncompressed. The rest (ETC/ETC2/ASTC in the original) stay compressed, HQ.
UNCOMPRESSED_FORMATS = {'1', '3', '4', '5', '7', '13', '14'}   # Alpha8, RGB24, RGBA32, ARGB32, RGB565, RGBA4444, BGRA32


def texture_settings(assets: Path):
    n_alpha = n_raw = 0
    for meta in assets.rglob('*.meta'):
        if meta.name[:-5].rsplit('.', 1)[-1].lower() not in ('png', 'tga', 'jpg', 'psd', 'exr'):
            continue
        text = meta.read_text(encoding='utf-8')
        if 'TextureImporter:' not in text:
            continue
        new = text.replace('alphaIsTransparency: 1', 'alphaIsTransparency: 0')
        fmt = re.search(r'^  textureFormat: (-?\d+)', new, re.M)
        if fmt and fmt.group(1) in UNCOMPRESSED_FORMATS:
            new2 = re.sub(r'^(    textureCompression: )\d+', r'\g<1>0', new, flags=re.M)
            n_raw += new2 != new
            new = new2
        if new != text:
            n_alpha += 'alphaIsTransparency: 1' in text
            meta.write_text(new, encoding='utf-8')
    print(f'textures: alphaIsTransparency off on {n_alpha}, uncompressed as in the original: {n_raw}')


# 5b. sprite rectangles. A picture with several sprites (spriteMode 2) comes from the rip with an empty sprite sheet;
#     Unity then makes one sprite spanning the whole picture. The original sprites are exported beside it as
#     <Sprite>.asset (same texture) and cut out a part: card art (SglPic_Card/CharM/CharL/CardBack: the art without its
#     padding), units, card effects. The game loads the picture's sprite by name, so it got the uncut picture (white
#     padding around item cards, zoomed-out portraits). The sheet is written from the original sprites: name, rect,
#     pivot, border (internal IDs derived from the name, stable across imports).
SPRITE_RECT_RE = re.compile(r'm_Rect:\s*\n\s*serializedVersion: 2\s*\n\s*x: (\S+)\s*\n\s*y: (\S+)\s*\n\s*width: (\S+)\s*\n'
                            r'\s*height: (\S+)')
SHEET_RE = re.compile(r'(\n  spriteSheet:\n    serializedVersion: 2\n    sprites:)(?: \[\]|\n(?:    [- ] .*\n|      .*\n)*?)'
                      r'(?=\n?    outline:)')


DROPPED_SPRITE_ASSETS = set()   # exported sprites replaced by their picture's sub-sprite: left out of the bundles


def _sheet_entry(name, rect, pivot, border, internal_id):
    import hashlib
    h = hashlib.md5(name.encode('utf-8')).hexdigest()
    return (f'    - serializedVersion: 2\n      name: {name}\n      rect:\n        serializedVersion: 2\n'
            f'        x: {rect[0]}\n        y: {rect[1]}\n        width: {rect[2]}\n        height: {rect[3]}\n'
            f'      alignment: 9\n      pivot: {{x: {pivot[0]}, y: {pivot[1]}}}\n'
            f'      border: {{x: {border[0]}, y: {border[1]}, z: {border[2]}, w: {border[3]}}}\n'
            f'      customData: \n      outline: []\n      physicsShape: []\n      tessellationDetail: -1\n      bones: []\n'
            f'      spriteID: {h}\n      internalID: {internal_id}\n'
            f'      vertices: []\n      indices: \n      edges: []\n      weights: []\n')


def _name_file_id_table(text, ids):
    # Unity 6 takes a sprite's fileID from the sheet's nameFileIdTable, and adds one with IDs of its own when it is
    # missing (overriding the entries' internalID): write it with the IDs the repointed references use.
    table = '    nameFileIdTable:\n' + ''.join(f'      {n}: {i}\n' for n, i in ids.items())
    text = re.sub(r'    nameFileIdTable:\n(?:      .*\n)*', '', text)
    return text.replace('\n  spritePackingTag:', '\n' + table.rstrip('\n') + '\n  spritePackingTag:', 1)


def sprite_rects(assets: Path):
    # Pictures listed in native/SpriteSheets.json (the original bundles' sprites, tools/native_sprites.py): their sheet is
    # the original one: same sprites, same order (the game picks "path.png|i" = LoadAllAssets<Sprite>()[i]), original
    # rect/pivot/border/pixelsPerUnit, internal IDs 21300000 + 2*i. The rip's exported <Sprite>.asset carries the
    # tight-mesh bounds as its rect (portraits came out zoomed into part of the figure): every reference to such an
    # export is repointed to the picture's sub-sprite of that name, and the exports are left out of the bundles.
    sheets_file = NATIVE / 'SpriteSheets.json'
    sheets = json.loads(sheets_file.read_text(encoding='utf-8')) if sheets_file.exists() else {}
    by_texture = {}   # texture guid -> exported sprite assets cut from it
    for a in assets.rglob('*.asset'):
        with open(a, encoding='utf-8', errors='replace') as fh:
            head = fh.read(4096)
        if '--- !u!213 ' not in head:
            continue
        at = a.read_text(encoding='utf-8', errors='replace')
        tex = re.search(r'texture: \{fileID: \d+, guid: ([0-9a-f]{32})', at)
        name = re.search(r'm_Name: (.*)', at)
        if tex and name:
            by_texture.setdefault(tex.group(1), []).append((a, name.group(1).strip()))
    repoint = {}   # exported sprite guid -> (picture guid, internal id)
    n_pics = n_sprites = n_fallback = 0
    for meta in assets.rglob('*.png.meta'):
        text = meta.read_text(encoding='utf-8')
        if 'TextureImporter:' not in text:
            continue
        guid = GUID_RE.search(text).group(1)
        key = 'assets/' + meta.relative_to(assets).as_posix()[:-len('.meta')].lower()
        entries = sheets.get(key)
        if entries:
            ids = {}
            body = ''
            for i, e in enumerate(entries):
                iid = 21300000 + 2 * i
                ids.setdefault(e['name'], iid)
                body += _sheet_entry(e['name'], e['rect'], e['pivot'], e['border'], iid)
            new = re.sub(r'(\n  spriteMode: )\d', r'\g<1>2', text, count=1)
            new = re.sub(r'(\n  spritePixelsToUnits: )\S+', lambda m: m.group(1) + str(entries[0]['ppu']), new, count=1)
            new = re.sub(r'(\n  textureType: )\d+', r'\g<1>8', new, count=1)
            new, n = SHEET_RE.subn(lambda m: m.group(1) + '\n' + body.rstrip('\n'), new, count=1)
            new = _name_file_id_table(new, ids)
            if n:
                if new != text:
                    meta.write_text(new, encoding='utf-8')
                n_pics += 1
                n_sprites += len(entries)
                for a, name in by_texture.get(guid, []):
                    if name in ids:
                        ag = GUID_RE.search((Path(str(a) + '.meta')).read_text(encoding='utf-8')).group(1)
                        repoint[ag] = (guid, ids[name])
                        DROPPED_SPRITE_ASSETS.add('Assets/' + a.relative_to(assets).as_posix())
            continue
        # not in the original bundles' list (e.g. an atlas page): keep the exported sprites' own rects
        if 'spriteMode: 2' not in text:
            continue
        body = ''
        for i, (a, name) in enumerate(sorted(by_texture.get(guid, []))):
            at = a.read_text(encoding='utf-8', errors='replace')
            r = SPRITE_RECT_RE.search(at)
            if not r:
                continue
            pv = re.search(r'm_Pivot: \{x: (\S+), y: (\S+)\}', at)
            bd = re.search(r'm_Border: \{x: (\S+), y: (\S+), z: (\S+), w: (\S+)\}', at)
            body += _sheet_entry(name, r.groups(), pv.groups() if pv else ('0.5', '0.5'),
                                 bd.groups() if bd else ('0', '0', '0', '0'), 21300000 + 2 * i)
        if body:
            new, n = SHEET_RE.subn(lambda m: m.group(1) + '\n' + body.rstrip('\n'), text, count=1)
            if n and new != text:
                meta.write_text(new, encoding='utf-8')
                n_fallback += 1
    # repoint references (prefabs, scenes, materials, animations, atlases, other assets) to the sub-sprites
    ref = re.compile(r'\{fileID: 21300000, guid: ([0-9a-f]{32}), type: 2\}')
    n_refs = 0
    for f in assets.rglob('*'):
        if f.suffix not in YAML_EXT or not f.is_file():
            continue
        t = f.read_text(encoding='utf-8', errors='replace')
        if 'fileID: 21300000' not in t:
            continue

        def sub(m):
            nonlocal n_refs
            hit = repoint.get(m.group(1))
            if not hit:
                return m.group(0)
            n_refs += 1
            return f'{{fileID: {hit[1]}, guid: {hit[0]}, type: 3}}'
        new = ref.sub(sub, t)
        if new != t:
            f.write_text(new, encoding='utf-8')
    print(f'sprites: {n_sprites} original sprites in {n_pics} pictures, {n_fallback} other sheets from the exports, '
          f'{n_refs} references repointed, {len(DROPPED_SPRITE_ASSETS)} exports left out of the bundles')


def _script_guid(name):
    # read from the .meta (in git): a GUID hard-coded here goes stale if Unity ever regenerates the .meta
    meta = NATIVE / 'Assets' / 'Game' / 'Revival' / 'Spine' / f'{name}.cs.meta'
    return GUID_RE.search(meta.read_text(encoding='utf-8')).group(1)


KV_SKELETON_GUID = _script_guid('KvSkeleton')
KV_BONE_FOLLOWER_GUID = _script_guid('KvBoneFollower')


def global21_layout(hot: Path) -> int:
    """Apply native/Global21Layout.json ("<prefab root>/<child>/..." -> RectTransform fields) to the ripped prefabs. A moved
    anchoredPosition moves m_LocalPosition by the same amount (both are serialized; they must agree)."""
    f = NATIVE / 'Global21Layout.json'
    want = json.loads(f.read_text(encoding='utf-8')) if f.exists() else {}
    n = 0
    for root in sorted({k.split('/')[0] for k in want}):
        prefab = next(iter(hot.rglob(root + '.prefab')), None)
        if prefab is None:
            sys.exit(f'Global21Layout.json: no prefab {root}')
        text = prefab.read_text(encoding='utf-8')
        parts = re.split(r'(\n--- !u!\d+ &-?\d+[^\n]*)', text)   # body, header, body, header, body ...
        docs = {}                                                 # fileID -> (class, index of its body in parts)
        for i in range(1, len(parts), 2):
            m = re.match(r'\n--- !u!(\d+) &(-?\d+)', parts[i])
            docs[m.group(2)] = (m.group(1), i + 1)
        names = {fid: re.search(r'm_Name: (.*)', parts[j]).group(1).strip().strip("'\"") for fid, (c, j) in docs.items() if c == '1'}
        rts = {}
        for fid, (c, j) in docs.items():
            if c == '224':
                go = re.search(r'm_GameObject: \{fileID: (-?\d+)', parts[j]).group(1)
                father = re.search(r'm_Father: \{fileID: (-?\d+)', parts[j]).group(1)
                rts[fid] = (names.get(go, '?'), father, j)

        def path(fid):
            name, father, _ = rts[fid]
            return f'{path(father)}/{name}' if father in rts else name
        by_path = {path(fid): j for fid, (_, _, j) in rts.items()}
        for key, fields in want.items():
            if key.split('/')[0] != root:
                continue
            j = by_path.get(key)
            if j is None:
                sys.exit(f'Global21Layout.json: {key} not in {prefab.name}')
            body = parts[j]
            for field, v in fields.items():
                old = re.search(rf'{field}: \{{x: (\S+), y: (\S+)\}}', body)
                if field == 'm_AnchoredPosition':
                    dx, dy = v['x'] - float(old.group(1)), v['y'] - float(old.group(2))
                    lp = re.search(r'm_LocalPosition: \{x: (\S+), y: (\S+), z: (\S+)\}', body)
                    body = body.replace(lp.group(0), f'm_LocalPosition: {{x: {float(lp.group(1)) + dx:g}, '
                                                     f'y: {float(lp.group(2)) + dy:g}, z: {lp.group(3)}}}')
                body = body.replace(old.group(0), f'{field}: {{x: {v["x"]:g}, y: {v["y"]:g}}}')
            parts[j] = body
            n += 1
        new = ''.join(parts)
        if new != text:
            prefab.write_text(new, encoding='utf-8')
    return n


def spine_to_kv(prefabs, roots):
    """SkeletonAnimation -> KvSkeleton (skeleton JSON + atlas TextAssets and material from its SkeletonDataAsset and atlas
    asset, scale, animation, loop, time scale, z spacing), SkeletonUtilityBone (follow mode) -> KvBoneFollower (boneName),
    SkeletonUtility (only builds and updates those children) removed. The JSON (.json) and atlas (.txt) are TextAssets
    already and stay in the bundle they were in. Returns the number of skeletons replaced."""
    by_guid = None
    n = 0

    def asset(guid):
        nonlocal by_guid
        if by_guid is None:
            by_guid = {}
            for r in roots:
                for meta in r.rglob('*.meta'):
                    g = GUID_RE.search(meta.read_text(encoding='utf-8', errors='replace'))
                    if g:
                        by_guid[g.group(1)] = Path(str(meta)[:-len('.meta')])
        p = by_guid.get(guid)
        if p is None or not p.is_file():
            raise SystemExit(f'spine: asset {guid} not imported')
        return p.read_text(encoding='utf-8', errors='replace')

    def ref_guid(text, field):     # `field: {fileID: .., guid: X, type: ..}` or the first entry of a list under `field:`
        m = re.search(rf'^\s*{field}:\s*(?:\n\s*-\s*)?\{{fileID: -?\d+, guid: ([0-9a-f]{{32}})', text, re.M)
        if not m:
            raise SystemExit(f'spine: no {field} reference')
        return m.group(1)

    def scalar(text, field, default):
        m = re.search(rf'^\s*{field}: ?(.*)$', text, re.M)
        return m.group(1).strip() if m and m.group(1).strip() else default

    for f in prefabs:
        txt = f.read_text(encoding='utf-8', errors='replace')
        if SPINE_DLL_GUID not in txt:
            continue
        docs = re.split(r'(?m)^(?=--- !u!)', txt)
        out, dropped = [], set()
        for d in docs:
            m = re.search(rf'^  m_Script: \{{fileID: (-?\d+), guid: {SPINE_DLL_GUID}, type: 3\}}\n', d, re.M)
            if not m:
                out.append(d)
                continue
            head = d[:m.start()]
            kind = int(m.group(1))
            if kind == SPINE_SKELETON_ANIMATION:
                data = asset(ref_guid(d, 'skeletonDataAsset'))
                atlas = asset(ref_guid(data, 'atlasAssets'))
                anim = scalar(d, '_animationName', '')
                out.append(head +
                           f'  m_Script: {{fileID: 11500000, guid: {KV_SKELETON_GUID}, type: 3}}\n'
                           '  m_Name: \n  m_EditorClassIdentifier: \n'
                           f'  skeletonJson: {{fileID: 4900000, guid: {ref_guid(data, "skeletonJSON")}, type: 3}}\n'
                           f'  atlasText: {{fileID: 4900000, guid: {ref_guid(atlas, "atlasFile")}, type: 3}}\n'
                           f'  material: {{fileID: 2100000, guid: {ref_guid(atlas, "materials")}, type: 2}}\n'
                           f'  scale: {scalar(data, "scale", "0.01")}\n'
                           f'  animationName: {anim}\n'
                           f'  loop: {scalar(d, "loop", "0")}\n'
                           f'  timeScale: {scalar(d, "timeScale", "1")}\n'
                           f'  zSpacing: {scalar(d, "zSpacing", "0")}\n')
                n += 1
            elif kind == SPINE_SKELETON_UTILITY_BONE:
                if scalar(d, 'mode', '0') != '0':
                    print(f'  spine: {f.name}: SkeletonUtilityBone {scalar(d, "boneName", "")} not in follow mode, follows anyway')
                out.append(head +
                           f'  m_Script: {{fileID: 11500000, guid: {KV_BONE_FOLLOWER_GUID}, type: 3}}\n'
                           '  m_Name: \n  m_EditorClassIdentifier: \n'
                           f'  boneName: {scalar(d, "boneName", "")}\n')
            elif kind == SPINE_SKELETON_UTILITY:
                dropped.add(re.match(r'--- !u!\d+ &(\d+)', d).group(1))
            else:
                print(f'  spine: {f.name}: spine-unity component {kind} left as it is (missing script)')
                out.append(d)
        new = ''.join(out)
        for fid in dropped:
            new = new.replace(f'  - component: {{fileID: {fid}}}\n', '')
        f.write_text(new, encoding='utf-8', newline='\n')
    return n


SHADER_NAME_RE = re.compile(r'^\s*Shader\s+"([^"]+)"', re.M)


def shader_name(p: Path):
    m = SHADER_NAME_RE.search(p.read_text(encoding='utf-8', errors='replace')[:4000])
    return m.group(1) if m else None


if __name__ == '__main__':
    main()
