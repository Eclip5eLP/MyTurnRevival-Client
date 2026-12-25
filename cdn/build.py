"""Build the hot-update CDN tree for the 2.1 client.

Output: dist/res/Assetbundles/Android/
  updateFiles                         version list read by CheckDownloadMgr (line 0 = header, then path|hash|size|crc; client checks crc as the file MD5)
  assets/hotres/...bundle             every bundle we have, under its 2.1 name
  Android                             the 2.1 AssetBundleManifest bundle

Sources, first match wins (same bundle name as in the 2.1 manifest):
  1. 2.1 APK (raw/apk_2.1_unpacked)        - exact client version
  2. CN 2.1 APK (raw/apk_cn_2.1_unpacked)  - same version (2021-09, versionCode 29917), complete: 3,315 bundles incl. 2.1 UI
  3. CN 1.6 APK (raw/apk_cn_1.6_unpacked)  - same Unity 2018.4.25f1, older content
  4. 2020 salvage (raw/apk_2020_salvaged)  - Unity 2018.4.16, oldest
Missing names are listed in dist/res/missing.txt (and placeholders will be generated later).

Delta updates: the APK embeds a full set of bundles (client/build.py). `baseline.txt` records what the APK contains
(written here as a copy of the full list when --baseline is given). `updateFiles` then lists only bundles whose md5 differs
from the baseline, so fresh installs download nothing and later updates only fetch changed files. The client requires at least
one entry, so the smallest bundle is always listed.

Content: cfg.bundle is rebuilt from content/cfg_patches + content/res_version.txt (see content/README.md); the version is
written to dist/res/resversion.txt, which the server serves as resVersion.

Usage: python -I cdn/build.py [--baseline]   (--baseline: this build becomes the APK baseline)
"""
import hashlib
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
AB = Path('assets') / 'Assetbundles' / 'Android'
SOURCES = [
    ('2.1', ROOT / 'raw' / 'apk_2.1_unpacked' / AB),
    ('cn2.1', ROOT / 'raw' / 'apk_cn_2.1_unpacked' / AB),
    ('cn1.6', ROOT / 'raw' / 'apk_cn_1.6_unpacked' / AB),
    ('2020', ROOT / 'raw' / 'apk_2020_salvaged' / AB),
    # bundles kept as files (the public client repo ships the 13 English/CHT rule pages here instead of the 2020 APK)
    ('files', ROOT / 'content' / 'bundles'),
]
OUT = ROOT / 'dist' / 'res' / 'Assetbundles' / 'Android'


def md5(p: Path) -> str:
    h = hashlib.md5()
    with open(p, 'rb') as f:
        for chunk in iter(lambda: f.read(1 << 20), b''):
            h.update(chunk)
    return h.hexdigest()


def crc_of(src: Path) -> str:
    m = src.with_name(src.name + '.manifest')
    if m.exists():
        for line in m.read_text(encoding='utf-8', errors='replace').splitlines():
            if line.startswith('CRC:'):
                return line.split(':', 1)[1].strip()
    return '0'


def place(src: Path, dst: Path):
    dst.parent.mkdir(parents=True, exist_ok=True)
    if dst.exists():
        dst.unlink()
    try:
        os.link(src, dst)  # hard link: no extra disk space, same bytes
    except OSError:
        shutil.copy2(src, dst)


CONTENT = ROOT / 'content'
CFG_NAME = 'assets/hotres/cfg.bundle'
# Tables the live server rewrites in place (server/src/live.ts): the event and season dates, and the version stamp.
LIVE_TABLES = ('Cfg_EventConfig_Json', 'Cfg_ActiveSeason_Json', 'Cfg_GlobalConfig_Json')


def cfg_sources(version: str):
    """What the config tables get on top of the 2.1 originals: content/cfg_patches, content/lang, content/cfg_tables.json.
    Shared with tools/native_import.py (the Unity port builds its cfg bundle from the same data)."""
    import json
    patches = {p.stem: json.loads(p.read_text(encoding='utf-8')) for p in sorted((CONTENT / 'cfg_patches').glob('*.json'))}
    patches.setdefault('Cfg_GlobalConfig_Json', {})['version'] = {'id': 'version', 'value': version}
    # content/lang/<column>.json: {key: text} translations (tools/lang_export.py / lang_check.py), applied after the patches
    lang = {p.stem: json.loads(p.read_text(encoding='utf-8')) for p in sorted((CONTENT / 'lang').glob('*.json'))
            if p.stem in ('en', 'zh', 'zht', 'ja', 'de', 'fr', 'es', 'ru', 'pt', 'it', 'idn', 'vi')}
    # content/lang/vlang_en.json: subtitles of the English voice recordings, as rows of their own "<key>_vlang_en" (the Unity
    # port's LanguageMgr shows them while the voices are English; the old APK never asks for them)
    vlang = CONTENT / 'lang' / 'vlang_en.json'
    if vlang.exists():
        rows = patches.setdefault('Cfg_Language_Json', {})
        for key, t in json.loads(vlang.read_text(encoding='utf-8')).items():
            rows[key + '_vlang_en'] = {'id': key + '_vlang_en', 'zh': '', 'zht': '', 'en': t, 'ja': ''}
    rules = json.loads((CONTENT / 'cfg_tables.json').read_text(encoding='utf-8'))
    return patches, lang, rules


def patch_cfg_table(name: str, text: str, patches: dict, lang: dict, rules: dict):
    """The new text of config table `name`, or None when it stays as it is."""
    import json
    empty, minify = set(rules.get('empty', [])), bool(rules.get('minify'))
    patch = patches.get(name)
    if not (patch or minify or name in empty):
        return None
    table = {} if name in empty else json.loads(text)
    for key, row in (patch or {}).items():
        if key.startswith('_'):
            continue
        if row is None:
            table.pop(key, None)
        else:
            table[key] = row
    if name == 'Cfg_Language_Json':
        n_lang = 0
        for col, texts in lang.items():
            for key, t in texts.items():
                if not key.startswith('_') and key in table:
                    table[key] = {**table[key], col: t}
                    n_lang += 1
        print(f'language: {n_lang} translated strings from content/lang')
    return (json.dumps(table, ensure_ascii=False, separators=(',', ':')) if minify
            else json.dumps(table, ensure_ascii=False, indent=2))


def build_cfg_bundle(src: Path, dst: Path, version: str) -> int:
    """Apply content/cfg_patches/*.json to the config tables in cfg.bundle and stamp Cfg_GlobalConfig.version.
    Returns the number of tables changed. Writes a NEW file (dst is unlinked first: it may be a hard link to the source)."""
    import json
    import UnityPy
    patches, lang, rules = cfg_sources(version)
    env = UnityPy.load(str(src))
    changed = 0
    before = after = 0
    slots = {}
    for obj in env.objects:
        if obj.type.name != 'TextAsset':
            continue
        data = obj.read()
        if not data.m_Name.startswith('Cfg_'):
            continue
        text = patch_cfg_table(data.m_Name, data.m_Script, patches, lang, rules)
        if text is None:
            continue
        before += len(data.m_Script.encode('utf-8'))
        data.m_Script = text
        if data.m_Name in LIVE_TABLES:
            # room for the live server to rewrite this table in place (JSON allows trailing whitespace); see server/src/live.ts
            text = data.m_Script.encode('utf-8')
            data.m_Script += ' ' * (len(text) // 2 + 4096)
            slots[data.m_Name] = {'length': len(data.m_Script.encode('utf-8')), 'prefix': data.m_Script[:48]}
        after += len(data.m_Script.encode('utf-8'))
        data.save()
        changed += 1
    print(f'cfg text: {before / 2**20:.1f} MB -> {after / 2**20:.1f} MB')
    if dst.exists():
        dst.unlink()
    dst.write_bytes(env.file.save(packer='lz4'))
    (dst.parents[4] / 'live_slots.json').write_text(json.dumps({'version': version, 'tables': slots}, ensure_ascii=False), encoding='utf-8')
    return changed


LUA_NAME = 'assets/hotres/lua.bundle'
# New scripts (revival features) go into the slot of an unused 2.1 script, so the bundle keeps its asset list:
# content/lua/<new>.lua is stored as TextAsset <slot> and required by the slot's path.
LUA_SLOTS = {
    'HomeHero.lua': 'Timeline.lua',  # utility/timeline.lua, require 'Utility/Timeline' (its require in Game.lua is commented out)
    'RevivalUI.lua': 'ftp.lua',  # socket/ftp.lua, require 'Socket/ftp' (LuaSocket's FTP client; nothing requires it)
    'LinkAccount.lua': 'http.lua',  # socket/http.lua, require 'Socket/http' (LuaSocket's HTTP client; nothing requires it)
    'Guild.lua': 'tp.lua',  # socket/tp.lua, require 'Socket/tp' (LuaSocket's protocol helper; only ftp/smtp, both replaced, require it)
    'StaffBadge.lua': 'smtp.lua',  # socket/smtp.lua, require 'Socket/smtp' (LuaSocket's mail sender; nothing requires it)
    'Lobby.lua': 'url.lua',  # socket/url.lua, require 'Socket/url' (only http / tp / ftp / smtp, all replaced, require it)
    'Boss.lua': 'headers.lua',  # socket/headers.lua, require 'Socket/headers' (only http / smtp, both replaced, require it)
    'RankedMode.lua': 'mbox.lua',  # socket/mbox.lua, require 'Socket/mbox' (LuaSocket's mailbox helper; nothing requires it)
}



IMAGES_REPLACE = CONTENT / 'images_replace'


def replace_images(lines: list[str]) -> list[str]:
    """content/images_replace/<bundle name>.png swaps the picture inside that (image) bundle, same size and names: art we
    reuse differently, e.g. the unused SglPic_Badge emblems as light guild icons that tint cleanly (tools/make_guild_emblems.py)."""
    sys.path.insert(0, str(ROOT / 'tools'))
    from en_image_bundle import replace_image
    n = 0
    for png in sorted(IMAGES_REPLACE.glob('*.png')) if IMAGES_REPLACE.exists() else []:
        name = next((l.split('|')[0] for l in lines if l.split('|')[0].endswith('/' + png.stem.lower() + '.bundle')), None)
        if not name or not (OUT / name).exists():
            print(f'WARNING: images_replace/{png.name}: no bundle {png.stem}.bundle')
            continue
        dst = OUT / name
        data = dst.read_bytes()  # dst may be a hard link to the source bundle: write a file of its own first
        dst.unlink()
        dst.write_bytes(data)
        replace_image(str(dst), str(png))
        h = md5(dst)
        lines = [f'{name}|{h}|{dst.stat().st_size}|{h}' if l.split('|')[0] == name else l for l in lines]
        n += 1
    if n:
        print(f'replaced images: {n} bundles from content/images_replace')
    return lines

def build_lua_bundle(src: Path, dst: Path) -> int:
    """content/lua/<Name>.lua replaces the TextAsset '<Name>.lua' in lua.bundle (whole-file overrides of 2.1 Lua; new
    scripts use a LUA_SLOTS slot). Returns the number of scripts replaced; writes a new file (dst may be a hard link to the source)."""
    import UnityPy
    over = {LUA_SLOTS.get(p.name, p.name): p.read_text(encoding='utf-8') for p in sorted((CONTENT / 'lua').glob('*.lua'))}
    if not over:
        return 0
    env = UnityPy.load(src.read_bytes())
    n = 0
    for obj in env.objects:
        if obj.type.name != 'TextAsset':
            continue
        data = obj.read()
        if data.m_Name in over:
            data.m_Script = over.pop(data.m_Name)
            data.save()
            n += 1
    if over:
        raise SystemExit(f'content/lua: no such script in lua.bundle: {sorted(over)}')
    if dst.exists():
        dst.unlink()
    dst.write_bytes(env.file.save(packer='lz4'))
    return n


DUMP_21 = ROOT / 'work' / 'il2cpp_2.1' / 'dump.cs'


def fix_ui_bundles(lines: list[str], sources: dict[str, str]) -> list[str]:
    """UI bundles that don't come from the 2.1 global APK: translate baked-in Chinese texts; for CN 1.6 / 2020 also add the fields
    that 2.1's C# expects as inactive placeholders
    (tools/ui_fill_fields.py). Rewrites the bundle in OUT (new file, never the hard-linked source) and its updateFiles line."""
    sys.path.insert(0, str(ROOT / 'tools'))
    from ui_fill_fields import fill_bundle
    if not DUMP_21.exists():
        print('WARNING: work/il2cpp_2.1/dump.cs missing (run Il2CppDumper, tools/README.md); UI field fill skipped')
        return lines
    out = []
    for l in lines:
        name = l.split('|')[0]
        if name.startswith('assets/hotres/ui/') and sources.get(name) != '2.1':
            dst = OUT / name
            tmp = dst.with_suffix('.tmp')
            # CN 2.1 prefabs match the 2.1 code (0 missing fields): only translate texts, keep intentionally-null references.
            st = fill_bundle(str(DUMP_21), str(dst), str(tmp), fill_null=sources.get(name) != 'cn2.1')
            if st.get('fields') or st.get('texts') or st.get('layout'):
                dst.unlink()
                tmp.rename(dst)
                h = md5(dst)
                l = f'{name}|{h}|{dst.stat().st_size}|{h}'
                print(f'ui fields: {name}: {st.get("fields", 0)} fields filled, {st.get("unsupported", 0)} unsupported, {st.get("texts", 0)} texts translated, {st.get("layout", 0)} layout overrides')
        out.append(l)
    return out


LOBBY_UI = 'assets/hotres/ui/ui_lobby.bundle'


def hide_recharge_tiles(lines: list[str]) -> list[str]:
    """No real money: switch the SHOP's crystal-pack tiles (UIRechargeItem) inactive in our copy of ui_lobby.bundle
    (tools/ui_hide_recharge.py). The original stays untouched in raw/."""
    sys.path.insert(0, str(ROOT / 'tools'))
    from ui_hide_recharge import hide_recharge
    dst = OUT / LOBBY_UI
    tmp = dst.with_suffix('.tmp')
    n = hide_recharge(str(dst), str(tmp))
    if not n:
        print('WARNING: no recharge tiles found in', LOBBY_UI)
        return lines
    dst.unlink()
    tmp.rename(dst)
    h = md5(dst)
    print(f'recharge tiles hidden: {n} in {LOBBY_UI}')
    return [f'{LOBBY_UI}|{h}|{dst.stat().st_size}|{h}' if l.split('|')[0] == LOBBY_UI else l for l in lines]


VIDEO_EN = CONTENT / 'video_en'


def replace_videos(lines: list[str]) -> list[str]:
    """content/video_en/cinematics_N.m4v (the tutorial cinematics with English signs, tools/cinematics_en.py) -> the video of
    hotres/uncompressed/ui_tutorial_cinematics_N.bundle (tools/video_bundle.py). Only the CN copies of these bundles exist."""
    sys.path.insert(0, str(ROOT / 'tools'))
    from video_bundle import replace_video
    n = 0
    for video in sorted(VIDEO_EN.glob('cinematics_*.m4v')):
        name = f'assets/hotres/uncompressed/ui_tutorial_{video.stem}.bundle'
        dst = OUT / name
        if not dst.exists():
            print(f'WARNING: {video.name}: {name} not available')
            continue
        tmp = dst.with_suffix('.tmp')
        replace_video(str(dst), str(video), str(tmp))
        dst.unlink()  # may be a hard link to the source: never write through it
        tmp.rename(dst)
        h = md5(dst)
        lines = [f'{name}|{h}|{dst.stat().st_size}|{h}' if l.split('|')[0] == name else l for l in lines]
        n += 1
    print(f'english cinematics: {n} videos from content/video_en')
    return lines


IMAGES_EN = CONTENT / 'images_en'


def build_en_images(lines: list[str], missing: list[str]) -> tuple[list[str], list[str]]:
    """content/images_en/<Asset>_en.png (translated art, see tools/make_en_images.py) -> the missing <asset>_en.bundle, cloned
    from the Chinese bundle (tools/en_image_bundle.py). Only names the 2.1 manifest lists are built."""
    sys.path.insert(0, str(ROOT / 'tools'))
    from en_image_bundle import make_en_bundle
    want = {Path(m).name: m for m in missing}
    spec = json.loads((CONTENT / 'image_translations.json').read_text(encoding='utf-8')) if (CONTENT / 'image_translations.json').exists() else {}
    sources = {k.lower(): v.lower() for k, v in spec.get('bundle_sources', {}).items() if not k.startswith('_')}
    carriers = {k.lower(): v.lower() for k, v in spec.get('carriers', {}).items() if not k.startswith('_')}
    n = 0
    for png in sorted(IMAGES_EN.glob('*_en.png')):
        en_name = want.get(png.stem.lower() + '.bundle')
        carrier = carriers.get(png.stem.lower()[:-3])
        if carrier:
            # the 2.1 manifest has no _en bundle for this image: carry the English image in an unused bundle that the manifest
            # does list (image_translations.json "carriers"; Cfg_Language en points at the carrier's asset path)
            name = next((l.split('|')[0] for l in lines if l.split('|')[0].endswith('/' + carrier + '.bundle')), None)
            if not name:
                print(f'WARNING: {png.name}: carrier {carrier} not available')
                continue
            from en_image_bundle import replace_image
            replace_image(str(OUT / name), str(png))
            h = md5(OUT / name)
            lines = [f'{name}|{h}|{(OUT / name).stat().st_size}|{h}' if l.split('|')[0] == name else l for l in lines]
            n += 1
            continue
        if not en_name:
            print(f'WARNING: {png.name}: no missing bundle of that name in the 2.1 manifest')
            continue
        zh_name = en_name[:-len('_en.bundle')] + '.bundle'
        if png.stem.lower() in sources:  # cloned from another Chinese image (see image_translations.json bundle_sources)
            zh_name = zh_name.rsplit('/', 1)[0] + '/' + sources[png.stem.lower()] + '.bundle'
        if not (OUT / zh_name).exists():
            print(f'WARNING: {png.name}: Chinese bundle {zh_name} not available')
            continue
        make_en_bundle(str(OUT / zh_name), str(png), str(OUT / en_name), en_name)
        h = md5(OUT / en_name)
        lines.append(f'{en_name}|{h}|{(OUT / en_name).stat().st_size}|{h}')
        missing.remove(en_name)
        n += 1
    print(f'english images: {n} bundles from content/images_en')
    return lines, missing


def main():
    # The endless event / Season Pass rotation (server/src/schedule.ts): dates for this build into content/cfg_patches; the live
    # server re-dates the served cfg.bundle itself when a window rolls over (server/src/live.ts, LIVE_TABLES below).
    OUT.parent.parent.mkdir(parents=True, exist_ok=True)
    if (ROOT / 'server' / 'tools' / 'schedule_write.ts').exists():
        subprocess.run(f'npx tsx tools/schedule_write.ts "{CONTENT}" "{OUT.parent.parent / "schedule_key.txt"}"', shell=True, check=True,
                       cwd=ROOT / 'server')
    else:  # client-only checkout: the event / season dates already in content/cfg_patches are used as they are
        print('no server/: event and season dates from content/cfg_patches as committed')
    version = (CONTENT / 'res_version.txt').read_text(encoding='utf-8').strip()
    header = version
    make_baseline = '--baseline' in sys.argv
    names = [l.strip() for l in open(ROOT / 'lists' / 'manifest_2.1_all_bundles.txt', encoding='utf-8') if l.strip()]
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)
    lines, missing, used = [header], [], {k: 0 for k, _ in SOURCES}
    source_of: dict[str, str] = {}
    for name in names:
        for tag, base in SOURCES:
            src = base / name
            if src.is_file():
                place(src, OUT / name)
                h = md5(src)  # 'crc' column is checked as MD5 by DownloadMgr.CheckAbCrc -> CheckAbMd5
                lines.append(f'{name}|{h}|{src.stat().st_size}|{h}')
                used[tag] += 1
                source_of[name] = tag
                break
        else:
            missing.append(name)
    place(SOURCES[0][1] / 'Android', OUT / 'Android')
    lines, missing = build_en_images(lines, missing)
    lines = replace_images(lines)
    lines = [header] + fix_ui_bundles(lines[1:], source_of)
    lines = [header] + hide_recharge_tiles(lines[1:])
    lines = [header] + replace_videos(lines[1:])
    # content: patched cfg.bundle replaces the original
    n = build_cfg_bundle(SOURCES[0][1] / CFG_NAME, OUT / CFG_NAME, version)
    h = md5(OUT / CFG_NAME)
    lines = [l if not l.startswith(CFG_NAME + '|') else f'{CFG_NAME}|{h}|{(OUT / CFG_NAME).stat().st_size}|{h}' for l in lines]
    print(f'cfg.bundle: {n} tables patched, version {version}')
    nl = build_lua_bundle(SOURCES[0][1] / LUA_NAME, OUT / LUA_NAME)
    if nl:
        h = md5(OUT / LUA_NAME)
        lines = [l if not l.startswith(LUA_NAME + '|') else f'{LUA_NAME}|{h}|{(OUT / LUA_NAME).stat().st_size}|{h}' for l in lines]
        print(f'lua.bundle: {nl} scripts replaced from content/lua')
    (OUT.parent.parent / 'resversion.txt').write_text(version + '\n', encoding='utf-8', newline='\n')
    full ='\n'.join(lines[1:]) + '\n'
    (OUT.parent.parent / 'updateFiles_full.txt').write_text(full, encoding='utf-8', newline='\n')
    base_file = OUT.parent.parent / 'baseline.txt'
    if make_baseline or not base_file.exists():
        base_file.write_text(full, encoding='utf-8', newline='\n')
    base = {l.split('|')[0]: l.split('|')[1] for l in base_file.read_text(encoding='utf-8').splitlines() if l}
    delta = [l for l in lines[1:] if base.get(l.split('|')[0]) != l.split('|')[1]]
    if not delta:  # the client needs at least one entry: re-send the smallest bundle (identical bytes)
        delta = [min(lines[1:], key=lambda l: int(l.split('|')[2]))]
    (OUT / 'updateFiles').write_text('\n'.join([header] + delta) + '\n', encoding='utf-8', newline='\n')
    print(f'updateFiles: {len(delta)} entries vs baseline')
    (OUT.parent.parent / 'missing.txt').write_text('\n'.join(missing) + '\n', encoding='utf-8', newline='\n')
    total = sum((OUT / l.split('|')[0]).stat().st_size for l in lines[1:])
    print(f'bundles: {len(lines) - 1} ({total / 2**20:.0f} MB) from {used}; missing {len(missing)}')


if __name__ == '__main__':
    main()
