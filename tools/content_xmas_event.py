"""Config rows of the Christmas event -> content/cfg_patches (rows of the same id are replaced, everything else in the files stays):

  skins   Forestwarden "Dread Evergreen" (H011_S1_X0), Druid "Reindeer Carol" (H007_S1_X0), Priest "Snowbunny" (H002_S2_X0)
  boss    Cfg_ArenaNPC 990005, the Dread Evergreen (server/src/boss.ts 'evergreen')
  summon  pool 61 "Winter Carol": featured Dawnsaber, Chilling Claw, Frostmage and Winter Guard. The tables are those of pool 60 with
          other featured cards; the rate text is computed from them. When it is offered: server/src/shop.ts FESTIVE_POOLS.

    python tools/content_xmas_event.py
"""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
PATCH = ROOT / "content/cfg_patches"
BASE = ROOT / "build/extracted/2.1/cfg/TextAsset"
LANG = ROOT / "content/lang"
LANGS = ("zh", "zht", "en", "ja", "de")
NOTE = "Christmas event (tools/content_xmas_event.py): "

SKINS = [
    dict(code="H011_S1_X0", hero=110005, skin=1100053, item=120474, order=29, index=(3, 1, 0), chapter=3, gm="Forestwarden skin Dread Evergreen",
         name=("惊魂圣诞树", "驚魂聖誕樹", "Dread Evergreen", "戦慄のモミの木", "Schreckenstanne"),
         owner=("园林看守", "園林看守", "Forestwarden", "森の守護者", "Waldhüter"),
         tips=("有人把它拖进屋里，挂上了彩球。\n它记住了每一张脸。", "有人把它拖進屋裡，掛上了彩球。\n它記住了每一張臉。",
               "Someone dragged it indoors and hung baubles on it.\nIt remembers every face.",
               "誰かが家へ運びこみ、オーナメントを飾りつけた。\nその顔は、ひとつ残らず覚えている。", "Jemand hat ihn ins Haus gezerrt und mit Kugeln behängt.\nEr hat sich jedes Gesicht gemerkt.")),
    dict(code="H007_S1_X0", hero=110010, skin=1100103, item=120475, order=59, index=(3, 1, 0), chapter=3, gm="Druid skin Reindeer Carol",
         name=("驯鹿颂歌", "馴鹿頌歌", "Reindeer Carol", "トナカイのキャロル", "Rentierlied"),
         owner=("德鲁伊", "德魯伊", "Druid", "ドルイド", "Druidin"),
         tips=("鹿角上的灯会照亮回家的路。\n雪橇？她可不拉雪橇。", "鹿角上的燈會照亮回家的路。\n雪橇？她可不拉雪橇。",
               "The lights on her antlers show the way home.\nPull a sleigh? Certainly not.",
               "角にともる灯りが、帰り道を照らしてくれる。\nそり？ それは引きません。", "Die Lichter in ihrem Geweih weisen den Weg nach Hause.\nEinen Schlitten ziehen? Ganz sicher nicht.")),
    dict(code="H002_S2_X0", hero=110002, skin=1100026, item=120476, order=13, index=(6, 2, 0), chapter=6, gm="Priest skin Snowbunny",
         name=("雪兔", "雪兔", "Snowbunny", "雪うさぎ", "Schneehase"),
         owner=("牧师", "牧師", "Priest", "牧師", "Priesterin"),
         tips=("披风很暖，耳朵更暖。\n愿今晚无人受冻。", "披風很暖，耳朵更暖。\n願今晚無人受凍。", "The cloak is warm. The ears are warmer.\nMay nobody be cold tonight.",
               "マントは暖かい。耳はもっと暖かい。\n今夜、凍える人がいませんように。", "Der Umhang ist warm, die Ohren sind wärmer.\nMöge heute Nacht niemand frieren.")),
]
UNLOCK = ("「冬夜颂歌」召唤的赠礼，也可在商店购买。", "「冬夜頌歌」召喚的贈禮，也可在商店購買。", "A gift of the Winter Carol summon. Also sold in the shop.",
          "召喚「冬夜のキャロル」の贈り物。ショップでも購入できます。", "Ein Geschenk der Beschwörung „Winterlied“. Auch im Shop erhältlich.")
OF = ("{}皮肤：{}", "{}造型：{}", "{} skin: {}", "{}のスキン：{}", "{}-Skin: {}")

POOL, LIKE = 61, 60
UP = [120242, 120419, 120216, 120209]                                  # gold hero, gold gear, two silver heroes
# drop groups of pool 60 (10601..10604 the others, 10605..10608 the featured) with their cards; the featured ones of pool 60 join the others where they
# are not limited to their own banner (as in the older pools), ours leave
OTHERS = {10601: [], 10602: [120415], 10603: [120220], 10604: [120440]}
FEATURED = {10605: [120242], 10606: [120419], 10607: [120216, 120209]}
RATE = {10601: 2.5, 10602: 2.5, 10603: 14.0, 10604: 14.0}              # with the guarantees, as in the text of pool 60
HEAD = (
    ("【冬夜颂歌】限时召唤", "※除了可获得【万象召唤】中的卡牌外，在持续期间内，黄金卡牌「{}」、「{}」以及白银卡牌「{}」、「{}」的召唤概率将得到<color=#BB3D1E>大幅提升！</color>",
     "※ 圣诞赠礼：在本召唤中累计召唤 30 / 60 / 90 次，将通过邮件获得皮肤「{}」、「{}」、「{}」"),
    ("【冬夜頌歌】限時召喚", "※除了可獲得【萬象召喚】中的卡牌外，在持續期間內，黃金卡牌「{}」、「{}」以及白銀卡牌「{}」、「{}」的召喚概率將得到<color=#BB3D1E>大幅提升！</color>",
     "※ 聖誕贈禮：在本召喚中累計召喚 30 / 60 / 90 次，將透過郵件獲得造型「{}」、「{}」、「{}」"),
    ("[Winter Carol] Limited-time Summon", "※ Besides the cards from [Cosmic Summon], during the event the Gold cards \"{}\" and \"{}\" and the Silver cards \"{}\" and \"{}\" have <color=#BB3D1E>greatly increased rates!</color>",
     "※ Christmas gifts: after 30 / 60 / 90 summons here you get the skins \"{}\", \"{}\" and \"{}\" by mail"),
    ("[冬夜のキャロル]期間限定召喚", "※ [万象召喚]のカードに加え、期間限定でゴールドカード「{}」「{}」とシルバーカード「{}」「{}」の<color=#BB3D1E>出現確率が大幅UP！</color>",
     "※ クリスマスの贈り物：この召喚を30・60・90回行うと、スキン「{}」「{}」「{}」がメールで届きます"),
    ("[Winterlied] Limitierte Beschwörung", "※ Neben den Karten der [Kosmosbeschwörung] haben für begrenzte Zeit die Goldkarten \"{}\" und \"{}\" sowie die Silberkarten \"{}\" und \"{}\" eine <color=#BB3D1E>stark erhöhte Rate!</color>",
     "※ Weihnachtsgeschenke: Nach 30 / 60 / 90 Beschwörungen hier erhältst du die Skins \"{}\", \"{}\" und \"{}\" per Post"),
)
GIFTS = (120476, 120475, 120474)                                       # as in shop.ts FESTIVE_POOLS


class Table:
    """One patch file: rows of base + patch to read, put() to write. The file keeps its own layout."""

    def __init__(self, name: str):
        self.path = PATCH / f"Cfg_{name}_Json.json"
        raw = self.path.read_bytes().decode("utf-8")
        self.nl = "\r\n" if "\r\n" in raw else "\n"
        self.end = raw.endswith(self.nl)
        self.patch = json.loads(raw)
        assert self.text() == raw, f"{self.path.name}: another layout than expected"
        base = BASE / f"Cfg_{name}_Json"
        self.rows = json.loads(base.read_text(encoding="utf-8-sig")) if base.exists() else {}
        for k, v in self.patch.items():
            if k.startswith("_"):
                continue
            if v is None:
                self.rows.pop(k, None)
            else:
                self.rows[k] = v

    def text(self) -> str:
        return json.dumps(self.patch, ensure_ascii=False, indent=1).replace("\n", self.nl) + (self.nl if self.end else "")

    def put(self, key, row: dict) -> None:
        self.patch[str(key)] = self.rows[str(key)] = row

    def save(self, what: str) -> None:
        old = str(self.patch.get("_comment", ""))
        if NOTE not in old:
            self.patch = {"_comment": f"{old} {NOTE}{what}".strip(), **{k: v for k, v in self.patch.items() if k != "_comment"}}
        self.path.write_bytes(self.text().encode("utf-8"))


def squire(row: dict, code: str) -> dict:
    """A row of the Squire's Christmas skin (H001_S2_X0) for another skin."""
    return json.loads(json.dumps(row, ensure_ascii=False).replace("H001_S2", code[:7]).replace("H001", code[:4]))


def skins(lang: Table) -> None:
    skin, item, story = Table("HeroSkin"), Table("Item"), Table("HeroStory")
    for s in SKINS:
        c, hero = s["code"], s["code"][:4]
        own = min((r for r in skin.rows.values() if r["heroId"] == s["hero"]), key=lambda r: r["id"])
        row = {**own, **squire({k: v for k, v in skin.rows["1100016"].items() if "H001_S2_X0" in str(v)}, c)}
        row.update(id=s["skin"], order=s["order"], isActive=1, itemId=s["item"], resourceType=120607, consume=150, resourceType2=120601, consume2=150, profile=2,
                   skillIndex=s["index"][0], skillIndex1=s["index"][1], skillIndex2=s["index"][2], beginDate=0)
        assert "H001" not in json.dumps(row) and hero in row["thinkingVoice_vlanguage"], row
        skin.put(s["skin"], row)
        item.put(s["item"], {**squire(item.rows["120473"], c), "itemId": s["item"], "itemName_gm": s["gm"], "para1": s["skin"]})
        if str(s["skin"]) not in story.rows:
            story.put(s["skin"], {"id": s["skin"], "heroId": s["hero"], "chapterId": s["chapter"], "desc_language": ""})
        for key, texts in (("skinName_", s["name"]), ("itemName_", s["name"]), ("skinTips_", s["tips"]), ("itemUnlock_", UNLOCK),
                           ("itemDesc_", [f.format(o, n) for f, o, n in zip(OF, s["owner"], s["name"])])):
            lang.put(key + c, {"id": key + c, **dict(zip(LANGS, texts))})
    skin.save("skins 1100053, 1100103, 1100026.")
    item.save("skin items 120474-120476.")
    story.save("story card of skin 1100026.") if "_comment" in story.patch else story.path.write_bytes(story.text().encode("utf-8"))


def boss() -> None:
    npc = Table("ArenaNPC")
    npc.put(990005, {**npc.rows["990033"], "id": 990005, "portrait": 120474, "name_language": "itemName_H011_S1_X0", "heroId1": 110005, "heroSkin1": 1100053})
    npc.save("boss 990005.")


def summon(lang: Table) -> None:
    shop, draw, award, drop = Table("DrawShop"), Table("Draw"), Table("Award"), Table("Drop")
    items = Table("Item").rows
    new = lambda i: i + 10 if 10601 <= i <= 10608 else i
    gone = set(UP)
    groups = {}
    for d, more in OTHERS.items():
        cards = [r["itemId"] for r in sorted(drop.rows.values(), key=lambda r: r["id"]) if r["dropId"] == d]
        groups[d] = [i for i in dict.fromkeys(cards + more) if i not in gone]
    groups.update(FEATURED)
    for d, cards in groups.items():
        for i, card in enumerate(cards):
            assert str(card) in items
            key = new(d) * 1000 + 101 + i
            drop.put(key, {"id": key, "dropId": new(d), "itemId": card, "dropWeight": 100, "itemNum": 1, "ownFilter": 0, "levelFilter": 0, "needOwnItem": 0})
    for a in (10601, 10602, 10603, 10604, 10606):
        row = {**award.rows[str(a)], "id": new(a)}
        for i in (1, 2, 3):
            if row[f"dropId{i}"] == 10608:                             # no featured silver gear: every one the same
                row[f"dropId{i}"], row[f"dropRate{i}"], row["dropRate1"] = 0, 0, 10000
            row[f"dropId{i}"] = new(row[f"dropId{i}"])
        award.put(new(a), row)
    for r in list(draw.rows.values()):
        if r["drawId"] in (1060, 2060, 3060):
            key = r["id"] + 100
            draw.put(key, {**r, "id": key, "drawId": r["drawId"] + 1, "award": new(r["award"]) if r["award"] != 10605 else r["award"]})
    shop.put(POOL, {**shop.rows[str(LIKE)], "id": POOL, "tips_language": "cardPoolProDesc_XMAS", "upItems": UP, "back_icon_language": "drawShop_BG_XMAS",
                    "icon_language": "drawShop_Title_XMAS", "icon2_language": "drawShop_upTips_XMAS", "showPriority": 95, "singDraw": 1061, "ensureGoldDraw": 2061,
                    "ensureSilverDraw": 3061, "upGoldList": [120242, 127242], "beginDate": 1797292800, "duration": 22 * 86400})
    pic = "Assets/HotRes/SglPic/SglPic_DrawCard/SglPic_DrawCard_XMAS_"
    for key, name, en in (("drawShop_BG_XMAS", "BG", "BG"), ("drawShop_Title_XMAS", "Title", "Title_en"), ("drawShop_upTips_XMAS", "Tip", "Tip_en")):
        lang.put(key, {"id": key, "zh": f"{pic}{name}.png", "zht": f"{pic}{name}.png", "en": f"{pic}{en}.png", "ja": f"{pic}{en}.png"})
    lang.put("cardPoolProDesc_XMAS", {"id": "cardPoolProDesc_XMAS", **{g: rates(g, i, groups, lang, items) for i, g in enumerate(LANGS)}})
    shop.save("pool 61.")
    draw.save("draw tables 1061, 2061, 3061 of pool 61.")
    award.save("awards 10611-10616 of pool 61.")
    drop.save("drop groups 10611-10617 of pool 61.")


def rates(g: str, i: int, groups: dict, lang: Table, items: dict) -> str:
    """The text of pool 60 with our head and our cards."""
    extra = json.loads((LANG / f"{g}.json").read_text(encoding="utf-8")) if (LANG / f"{g}.json").exists() else {}
    def text(key: str) -> str:
        return extra.get(key) or lang.rows[key][g]
    name = lambda item: text(items[str(item)]["itemName_language"])
    lines = text("cardPoolProDesc_EP11").rstrip("\n").split("\n")
    card = re.compile(r"^ ·(.+?)( ?[(（][^()（）]+[)）][:：] ?)([\d.]+)%(.*)$")
    at = [k for k, x in enumerate(lines) if card.match(x)]
    assert len(at) == 4 + 11 + 17 + 9 + 11 + 10 + 12 and at[-1] == len(lines) - 1 and at[-1] - at[0] == len(at) - 1, (g, len(at))
    m = [card.match(lines[k]) for k in at]
    gold, silver, up = m[0][2], m[2][2], m[0][4]
    row = lambda item, grade, rate, tail="": f" ·{name(item)}{grade}{rate:.2f}%{tail}"
    out = [row(UP[0], gold, RATE[10601] * 2 / 3, up), row(UP[1], gold, RATE[10602] / 2, up)] + [row(x, silver, RATE[10603] / 4, up) for x in UP[2:]]
    for d, grade, share in ((10601, gold, 1 / 3), (10602, gold, 1 / 2), (10603, silver, 1 / 2), (10604, silver, 1)):
        out += [row(x, grade, RATE[d] * share / len(groups[d])) for x in groups[d]]
    title, more, gifts = HEAD[i]
    skin = {s["item"]: s["name"][i] for s in SKINS}
    head = [f"<size=25>{title}</size>", more.format(*map(name, UP)), gifts.format(*(skin[x] for x in GIFTS))]
    return "\n".join(head + lines[2:at[0]] + out + lines[at[-22]:]) + "\n"


if __name__ == "__main__":
    language = Table("Language")
    skins(language)
    boss()
    summon(language)
    language.save("names and texts of the skins and of pool 61.")
    for f in sorted(PATCH.glob("*.json")):
        json.loads(f.read_text(encoding="utf-8"))
    print("Christmas event rows written to", PATCH.relative_to(ROOT).as_posix())
