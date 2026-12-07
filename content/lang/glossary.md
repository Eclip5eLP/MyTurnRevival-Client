# English glossary (translation from the Chinese source)

All English text is re-translated from the Chinese (`zh`) column, not edited from the shipped English, which was mostly machine
translation. Use these terms everywhere so that card texts, status tooltips and menus agree. Changes to a term must be made
here first and then everywhere it is used.

Workflow: `python -I tools/lang_export.py` -> batches in `work/lang/todo/` -> translations into `content/lang/en.json`
(`{key: text}`) -> `python -I tools/lang_check.py en` (placeholders, colour tags, line breaks) -> bump
`content/res_version.txt` -> `cdn/build.py` applies `content/lang/*.json` to Cfg_Language (the server applies it too).

## Rules
- Keep every `{0}`, `{1}`, `%s`, `%d`, `<color=#xxxxxx>…</color>`, `<size=…>`, `<b>` and every line break (`\n`) of the source.
  A keyword inside a colour tag stays inside it.
- Card and skill texts are short and imperative, like a card game: "Deal {0} damage. Gain 1 Taunt."
  Use title case for keywords (Taunt, Shield), sentence case for everything else.
- Menus and buttons: short, plain, sentence case ("Summon x10", "Claim", "Not enough gold").
- Numbers stay digits. "x10" for multiples, "Lv. 5" for levels.
- Names of heroes, skins and items keep the established English name unless it is wrong (list below). Story text, lore and
  dialogue are translated for meaning and tone, not word for word.
- `我的回合` is the game's name: **My Turn**.

## Game terms
| Chinese | English | Note |
|---|---|---|
| 攻击卡 / 技能卡 / 道具卡 | Attack card / Skill card / Item card | card types |
| 超必杀 | EX skill (short: EX) | |
| 英雄 / 装备 / 天赋 | Hero / Gear / Talent | |
| 卡组 / 牌库 / 手牌 / 弃牌堆 | Deck / Draw pile / Hand / Discard pile | 卡组 in menus is the player's deck |
| 抽牌 / 弃牌 | Draw / Discard | |
| 回合 / 回合开始时 / 回合结束时 | Turn / At the start of your turn / At the end of your turn | |
| 能量 | Energy | |
| 生命 / 生命上限 | HP / Max HP | |
| 伤害 / 治疗 / 驱散 | Damage / Heal / Dispel | |
| 友方 / 敌方 / 全体 | Ally / Enemy / All | "all enemies", "an ally" |
| 随机 | random | "Deal 2 damage to a random enemy" |
| 召唤 | Summon | gacha |
| 星辰召唤 / 万象召唤 / 神兵宝库 | Star Summon / Cosmic Summon / Divine Armory | pools |
| 星辰 / 万象 | Star / Cosmic | card sets, keys |
| 星辰钥匙 / 万象钥匙 | Star Key / Cosmic Key | |
| 水晶 | Crystal(s) | premium currency |
| 金币 | Gold | |
| 魔尘 / 万象魔尘 | Madust / Cosmic Madust | |
| 芝士 / 奶酪 | Cheese | battle-pass XP |
| 套餐 / 套餐等级 | Set / Set level | the battle pass |
| 精选套餐 | Limited Set | its premium track (every revival player owns it; shipped English misspelled "Limitted") |
| 魂光棱镜 | Soul Prism | duplicate heroes convert to it |
| 老板娘 | Tavern Keeper | |
| 星光之路 | Star Road | |
| 酒馆 | Tavern | the lobby; 万象酒馆 = Cosmic Tavern |
| 卡牌大师 | Card Master | how the game addresses the player |
| 标准模式 / 排位 / 巅峰 | Standard / Ranked / Peak | modes |
| 赛季 | Season | |
| 辉晶凝萃 | Glowspar Extraction | |
| 新手问候 / 每日问候 | Newcomer Greetings / Daily Greeting | sign-in |
| 体验关卡 | Trial Stage | |

## Status keywords (Cfg_SkillState names)
| Chinese | English | Chinese | English |
|---|---|---|---|
| 嘲讽 | Taunt | 昏迷 | Stun |
| 死斗 | Deathmatch | 缠绕 | Entangle |
| 阻挡 | Block | 冰霜 | Frost |
| 虚弱 | Weaken | 加固 | Bolster |
| 易伤 | Vulnerable (was "Break") | 火焰 | Burn (was "Fire") |
| 护盾 | Shield | 强化 | Empower |
| 疲劳 | Fatigue | 反击 | Counter |
| 延迟能量 / 延迟 | Delayed Energy / Delay | 蓄力 | Charge |
| 空虚 | Hollow | 咏唱 | Chant |
| 贯穿 | Pierce | 诅咒 | Curse |
| 复活 | Revive | 流血 | Bleed |
| 封印 | Seal | 冻伤 | Frostbite |
| 失衡 | Imbalance | 腐坏 | Decay |
| 奇妙正面效果 / 奇妙负面效果 | Wondrous Buff / Wondrous Debuff | 猩红印记 | Scarlet Mark |

## Hero names
Kept as shipped (players know them), except the obvious misspellings, to be confirmed: 艾德文 Edwiin -> **Edwin**,
伊格娜蒂丝 Ignativs -> **Ignatis**, 拉娜 Lara -> **Lana**. Open questions: 瑟拉 Sela, 克里丝塔 Christal, 阿基德 Agito, 素女 Sue.

## Decisions from the full translation pass (2026-11-27)
| Chinese | English | Note |
|---|---|---|
| 法力 / 能量 | Mana / Energy | card cost vs. the EX bar |
| 轮选模式 / 预组 / 休闲 | Draft mode / Standard (preset decks) / Casual | |
| 黄金 / 白银 / 青铜 (cards) | Gold / Silver / Bronze | |
| 绮梦之羽 | Fantasy Plume(s) | |
| 表情 / 表情盲盒 | Emote / Emote Box | |
| 琴师 | Musician | Sue's title |
| 麒麟 | Kylin | Kylin Valley faction |
| 黎明守望 / 蛮荒岭 | Dawn Church / Barbarous Ridge | established faction names |
| 瑟拉 | Sera | |
| 钻石 (old mails) | Diamonds | the pre-2.0 currency |
| Event / pool names | as on the English art | content/image_translations.json; e.g. Dance of Wind and Blade, Silver Bullet's Lament, Cosmic Renewal |

## Audit of 2026-12-07 (English as the source for other languages)
All English was read against the Chinese; about 310 texts fixed. Settled: on cards "this hero" = the hero playing the card, "you" = the
player; "to random enemies" (never "at random"); Delayed damage / Delayed Energy; Burn damage (火焰伤害); Knight(s) of Dawn (拂晓骑士);
Goddess of Radiance (光辉女神); Chaos Demon God (混沌魔神); magic seal (刻印); black magic (黑魔法); Hopeland (赫普兰德); Wright (莱特); Wan (宛儿);
the Barbarous Ridge, the Kylin Valley, Winterveil Fort; password match; card trade; "Miss X" for 姐姐. Musashi, Catarina (the "Boss" of the pirates)
are women. Where the revival changed the meaning, translate the English, not the Chinese: UI_BattleType_Info3/4, UI_Lobby_General_Shop_Prefab_12,
UI_MainProfile_Tips09, UI_Shop_UIActivityMagicLimbec_*, UI_MagicDistiller_06, skillDesc_H017SP2C3, skillDesc_H027SPEX. UI_GameRule_Detail* and webViewUrl
are not texts. ui_lobby_teamlineup_8 is glued to a colour name: keep its leading space.
Fallbacks for new languages (user): text and images -> English, voices -> Japanese, else none.
Names chosen by the user (2026-12-07, work/names): 31 renames applied, kept as they were: Asn Dagger, Anger Spirit, Quick Shot, Sister's Mercy, Volcanic Hammer,
Cosmic Summon (card), Quartermaster, Leah the Tavernkeep. Own choices: Auto Gramophone, Enhance Armor, Love and Healing. Other languages use the original meaning.
