"""English hero voices: the 0.7.0 English APK's recordings (2019, the only build with English voices) in the Unity port.

  python -I tools/native_voice_en.py            import the clips into the Unity project (also a step of native_import.py)
  python -I tools/native_voice_en.py --cfg      ... and rebuild the two config tables in native/Assets/hotres/cfg
  python -I tools/native_voice_en.py --data     rewrite content/native/voice_en.json + content/lang/vlang_en.json from the
                                                two games' tables (overwrites hand edits), and the report
  python -I tools/native_voice_en.py --report   rewrite docs/VOICE_EN.md only

Sources (../MyTurnRevival/extracted/350015): vocal/vocal_en (420 WAVs: 45 heroes), cfg (the 0.7 tables).
- content/native/voice_en.json: {0.7 clip: 2.1 file name}. think/hurry/cannot/ready/dead kept their names; D001 (the line
  before a battle) is 2.1's Talk_Common; D002-D005 are conversations between two heroes, which 2.1 names by the partner
  (H001_D002, said to H002 -> H001_Talk_H002). Only conversations 2.1 still has are used, both halves or none.
- content/lang/vlang_en.json: {Cfg_Language key: the official 0.7 English line}, the subtitle while the English clip plays.
  cdn/build.py puts them into Cfg_Language as rows "<key>_vlang_en" (LanguageMgr.cs reads them).
Lines without a clip play in Japanese (LanguageMgr.GetLanguageVoice).
"""
import argparse
import hashlib
import json
import re
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
NATIVE = ROOT / 'native'
OLD = ROOT.parent / 'MyTurnRevival' / 'extracted' / '350015'
CFG = ROOT / 'extracted' / '2.1' / 'cfg' / 'TextAsset'          # the untouched global 2.1 tables
CLIPS = ROOT / 'content' / 'native' / 'voice_en.json'
SUBTITLES = ROOT / 'content' / 'lang' / 'vlang_en.json'
REPORT = ROOT / 'docs' / 'VOICE_EN.md'

# Conversations both games have but that open with the other hero in 2.1, and whose 0.7 lines make no sense that way round.
SKIP_PAIRS = {('H016', 'H017'): '"Let me see the violence of the Holy Light" / "Power, not violence!"',
              ('H007', 'H045'): '"What is so fun about flowers?" / "Want to have some fruit?"'}

# Where the recording says something else than its line in the 0.7 table (checked with Windows' offline speech recognizer;
# the table has this sentence at the unused H056_D003).
SPOKEN = {'Vocal_EN_H044_Cannot': "Can you wait a while? I've been waiting long enough!"}

META = """fileFormatVersion: 2
guid: {guid}
AudioImporter:
  externalObjects: {{}}
  serializedVersion: 7
  defaultSettings:
    serializedVersion: 2
    loadType: 0
    sampleRateSetting: 0
    sampleRateOverride: 44100
    compressionFormat: 1
    quality: 0.5
    conversionMode: 0
    preloadAudioData: 1
  platformSettingOverrides: {{}}
  forceToMono: 0
  normalize: 0
  loadInBackground: 0
  ambisonic: 0
  3D: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def table(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def wavs():
    return {p.stem: p for p in sorted((OLD / 'vocal' / 'vocal_en').rglob('*.wav'))}


def hero(name):
    return re.search(r'_(H\d+)_', name)[1]


def voice_files():
    """2.1: {voice file without language: [Cfg_LanguageVoice ids]}, and the folder each lies in"""
    ids, folder = {}, {}
    for k, r in table(CFG / 'Cfg_LanguageVoice_Json').items():
        parts = r['voice_path'].split('/')
        name = parts[-1].rsplit('.', 1)[0]
        ids.setdefault(name, []).append(k)
        folder[name] = '/'.join(parts[1:-1])
    return ids, folder


def make_data():
    have, (ids, _) = wavs(), voice_files()
    old = lambda n: table(OLD / 'cfg' / f'Cfg_{n}_Json')
    stem = lambda path: path.rsplit('/', 1)[-1].rsplit('.', 1)[0]
    text, pairs = {}, {}                     # clip -> official English (the hero's own skin first), speakers -> clips
    for r in sorted(old('HeroSkin').values(), key=lambda r: r['id']):
        for f, v in r.items():
            if f.endswith('Voice_vlang_en') and v:
                text.setdefault(stem(v), r[f[:-len('Voice_vlang_en')] + 'Words_lang_en'].strip())
    for r in sorted(old('BattleChat').values(), key=lambda r: r['skinID1']):
        for i in '12':
            if r[f'voice{i}_vlang_en']:
                text.setdefault(stem(r[f'voice{i}_vlang_en']), r[f'content{i}_lang_en'].strip())
        if r['voice1_vlang_en'] and r['voice2_vlang_en']:
            a, b = stem(r['voice1_vlang_en']), stem(r['voice2_vlang_en'])
            pairs[tuple(sorted((hero(a), hero(b))))] = (a, b)

    text.update(SPOKEN)

    target = {}                              # 0.7 clip -> 2.1 file (with {0} for the language)
    for c in have:
        h, line = c.split('_')[2:4]
        if not re.match(r'D\d', line):
            target[c] = f'Vocal_{{0}}_{h}_{line}'
        elif line == 'D001':
            target[c] = f'Vocal_{{0}}_{h}_Talk_Common'
    for r in table(CFG / 'Cfg_BattleChat_Json').values():
        a, b = r['voice1_vlanguage'], r['voice2_vlanguage']
        if not b:
            continue
        key = tuple(sorted((hero(a), hero(b))))
        if key not in pairs or key in SKIP_PAIRS:
            continue
        for c in pairs[key]:
            other = key[1] if hero(c) == key[0] else key[0]
            target[c] = f'Vocal_{{0}}_{hero(c)}_Talk_{other}'
    bad = sorted((c, t) for c, t in target.items() if t not in ids or c not in have)
    assert not bad, bad
    assert len(set(target.values())) == len(target)

    subtitles = {k: text[c] for c, t in sorted(target.items()) for k in ids[t]}
    clips = {c: t.format('EN') for c, t in sorted(target.items())}
    CLIPS.write_text(json.dumps(clips, indent=1) + '\n', encoding='utf-8', newline='\n')
    SUBTITLES.write_text(json.dumps(subtitles, indent=1, ensure_ascii=False) + '\n', encoding='utf-8', newline='\n')
    print(f'{len(clips)} of {len(have)} clips used, {len(subtitles)} subtitles')


def install(bundle_map):
    """Copy the mapped clips into Assets/hotres/vocal/vocal_en and add their bundles (one per clip, like vocal_ja) to
    bundle_map (bundle name -> asset paths). Meta GUIDs come from the asset path, so a re-import changes nothing."""
    have, (_, folder) = wavs(), voice_files()
    clips = table(CLIPS)
    if not have:
        print(f'WARNING: no English voices: {OLD} is missing (the main repository)')
        return
    hot = NATIVE / 'Assets' / 'hotres'
    shutil.rmtree(hot / 'vocal' / 'vocal_en', ignore_errors=True)
    for b in [b for b in bundle_map if b.startswith('assets/hotres/vocal/vocal_en/')]:
        del bundle_map[b]
    for clip, name in clips.items():
        # the path the game asks for ("Assets/HotRes/Vocal/Vocal_EN/Vocal_EN_H001/..."), folders in the project's lower case
        sub = folder[name.replace('_EN_', '_{0}_')].format('EN').lower()[len('hotres/'):]
        dst = hot / sub / f'{name}.wav'
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(have[clip], dst)
        rel = dst.relative_to(NATIVE).as_posix()
        guid = hashlib.md5(('revival voice ' + rel).encode()).hexdigest()
        Path(str(dst) + '.meta').write_text(META.format(guid=guid), encoding='utf-8', newline='\n')
        bundle_map[rel.rsplit('.', 1)[0].lower() + '.bundle'] = [rel]
    print(f'English voices: {len(clips)} clips in vocal_en')


def report():
    have, (ids, _) = wavs(), voice_files()
    clips, subs = table(CLIPS), table(SUBTITLES)
    en = {t.replace('_EN_', '_{0}_') for t in clips.values()}
    lang = table(CFG / 'Cfg_Language_Json')
    names = {}
    for r in table(CFG / 'Cfg_Hero_Json').values():
        m = re.search(r'H\d+$', r['hero_name_language'])
        if m:
            names.setdefault(m[0], lang.get(r['hero_name_language'], {}).get('en', ''))
    ours = json.loads((ROOT / 'content' / 'lang' / 'en.json').read_text(encoding='utf-8'))
    for k, v in ours.items():
        m = re.fullmatch(r'itemName_(H\d+)', k)
        if m:
            names[m[1]] = v
    rows, none = {}, {}
    for f in ids:
        m = re.match(r'Vocal_\{0\}_(H\d+)_(.+)', f)
        if m:
            (rows if f in en else none).setdefault(m[1], []).append(m[2])
    out = ['# English hero voices: which lines', '',
           'Generated by `tools/native_voice_en.py --report`; how it works: [PORT.md](PORT.md) "Voice languages".', '',
           f'- {len(clips)} of the {len(have)} English recordings of the 2019 English version (0.7.0) are used, for '
           f'{len(rows)} heroes; 2.1 has {len(ids)} voice files, the others play in Japanese.',
           f'- Subtitles: {len(subs)} lines with the official 0.7 wording (`content/lang/vlang_en.json`), shown with the game in '
           'English and the voices in English.', '',
           '| Hero | In English | Only in Japanese |', '|---|---|---|']
    for h in sorted(rows):
        talk = lambda l: l.replace('Talk_Common', 'battle start').replace('Talk_', 'to ')
        out.append(f'| {h} {names.get(h, "")} | {", ".join(talk(l) for l in sorted(rows[h]))} | '
                   f'{", ".join(talk(l) for l in sorted(none.get(h, [])))} |')
    rest = sorted(h for h in none if h not in rows)
    out += ['', f'Heroes (and special voices) with no English recording: {", ".join((h + " " + names.get(h, "")).strip() for h in rest)}.',
            '', '## Recordings not used', '',
            'Conversations between two heroes that 2.1 no longer has, except:', '']
    out += [f'- {a} and {b}: 2.1 has the conversation, but the other hero opens it and the lines make no sense that way '
            f'round ({why}).' for (a, b), why in SKIP_PAIRS.items()]
    out += ['- H005_D004 and H011_D002: never used in 0.7 either (no text).', '',
            ', '.join(sorted(c[len('Vocal_EN_'):] for c in have if c not in clips)) + '.', '']
    REPORT.write_text('\n'.join(out), encoding='utf-8', newline='\n')
    print(f'report -> {REPORT}')


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    ap = argparse.ArgumentParser()
    ap.add_argument('--data', action='store_true')
    ap.add_argument('--report', action='store_true')
    ap.add_argument('--cfg', action='store_true')
    a = ap.parse_args()
    if a.data:
        make_data()
    if a.data or a.report:
        report()
        return
    f = NATIVE / 'BundleMap.json'
    m = json.loads(f.read_text(encoding='utf-8'))
    install(m)
    f.write_text(json.dumps(m, indent=1), encoding='utf-8')
    if a.cfg:
        sys.path.insert(0, str(ROOT / 'cdn'))
        import build as cdn_build
        patches, lang, rules = cdn_build.cfg_sources((ROOT / 'content' / 'res_version.txt').read_text(encoding='utf-8').strip())
        for n in ('Cfg_Language_Json', 'Cfg_GlobalConfig_Json'):
            new = cdn_build.patch_cfg_table(n, (CFG / n).read_text(encoding='utf-8'), patches, lang, rules)
            (NATIVE / 'Assets' / 'hotres' / 'cfg' / f'{n}.json').write_text(new, encoding='utf-8', newline='\n')


if __name__ == '__main__':
    main()
