# Battle (P3): what is left to port

Measured 2026-12-03 with a (removed) porting helper on the battle prefabs (main layer, card, hero bar, results, choose
card, card library), call depth 3: **83 stub classes, ~292 KB arm64 (~73,000 instructions)**. For scale: the Friends
screen was ~3,400 instructions.

Groups with no overlapping files, so they can be ported side by side, each verified by the headless battle run
afterwards (the local test server in `server/` plays the opponent):

| Group | Classes | ~KB arm64 |
|---|---|---|
| A. Card views | PvpCardView, PvpBaseCardView, PvpCardViewPointer, UIBattleSimpleCardView, HistoryCardView, ColorAnimation, UIAnims, HurtValueNormal | 66 |
| B. Battle main layer | PvpControlUILayer, PvpCardControlLayer, PvpEnemyCardControlLayer, PVPRoundTimer, UIBattleTurnAnim, UIBattleTips, EmojiTips, UIBattleEmojiView, UIEmojiIcon, UIBattleEmojiIcon, TouchEvent, ServerState, GameSystemInfo, AvgFPSCounter, LanguageSkinnedMeshRendererlTools, CameraController | 75 |
| C. Hero bars | HeroBar, HeroBarHp, HeroBarMp, HeroPanelBuff, SuperSkillTap, MeshImage, MeshMask, Ux_Battle_HeroBarBuff, UIBattleHeroTalentBarBuff, HeroVoiceAndTips | 33 |
| D. Battle controllers/models | PvpSceneController, PvpNCardController, PvpCardController, PvpBuffController, PvpCardBuffController, PvpHistoryCardController, PvpChooseCardController, PvpInitCardController, PVPCardSortController, PvpFightRoot, HeroPos, HeroVoiceTipsController, HeroChatTipsController, FightController, StoryController, Team, Role, Card, StateType, PvpCardModel, PvpSuperSkillModel, PvpDirectivitySkillModel, FightModel, SkillDescExpression, ExpressionParam, BattleStatusModel, BaseModel, DebugModel, CardLibraryItemHandlerParam, PvpScene | 72 |
| E. Results, dialogs, card library | UxBattleResultLayer, UI_Battle_Result_WinFailAnim, UIBattleResultInfoLayer, UIBattleResultInfoHeroPos, ChooseCardDialogLayer, UIBattleCardLibraryLayer/ColumnItem/GroupItem, UIItemMergeLayer, SystemOpen, UITutorialLevelEquipProfileLayer | 47 |
| Later | TutorialController (15 KB; the tutorial battles) | 15 |

SharpZipLib (`ICSharpCode.SharpZipLib.*`, ~2 KB reached) is a third-party library: use the real one (MIT, NuGet
SharpZipLib 1.x) as a plugin instead of porting it.
