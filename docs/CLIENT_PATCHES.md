# Changes to the original client (old patched APK, retired 2026-12-06)

Reference: what was changed in the original and why. The Unity port makes these changes in its source.

`client/build.py` turns the global 2.1 APK into the revival client. Generated from `client/native_patches.py` and
`client/build.py`; each native patch is described as the C# change it stands for, so a rebuilt client can make the same
change in source.

## Build steps (client/build.py)
- **Login host** (`patch_metadata.py`): the string literals `mtlogin.feiyuapi.com`, `:10819` and `http://` in
  `global-metadata.dat` are replaced (release: the revival host, port 443, https). Literals that grow are moved to the end
  of the literal data and the table entry is re-pointed.
- **Payments** (`smali/RevivalPay.smali`): the Feiyu SDK's `FYCombine.doPay` is redirected; purchases are paid with
  in-game Crystals on the revival server. No real money.
- **User center / Contact support** (`smali/RevivalWeb.smali`): open the revival website instead of the dead SDK pages.
- **Game connection relay** (`java/com/eclip5e/myturn/RevivalNet.java`): compiled with `javac` + `d8`, added as an extra
  dex and started in `ProjectCActivity.onCreate`. It listens on 127.0.0.1:10820 and carries the game's TCP byte stream
  as binary WebSocket messages to the server (`wss://<host>/ws`), which lets the server sit behind HTTPS-only hosting.
- **SDKs removed**: Facebook, Firebase, Bugly and Google billing (code, manifest entries, permissions). The app asks only
  for INTERNET, ACCESS_NETWORK_STATE and WAKE_LOCK.
- **Android 12+**: target SDK 35; `android:exported` on the main activity; Unity's phone-state listener is disabled
  (it would block the engine without READ_PHONE_STATE).
- **Splash**: the second boot logo is replaced with a revival notice (`content/splash/`); the publisher logo stays.
- **Bundles embedded**: all content-build bundles go into the APK, stored uncompressed.
- **Package renamed** to `com.eclip5e.myturn` (`.dev` for the dev profile), label "My Turn".

## Native patches: libil2cpp.so (arm64)
Each patch checks the original bytes at its address before writing (a wrong APK fails loudly instead of corrupting).

### UISettingsLayer.Init: BtnSkipTutorial.SetActive(TutorialModel.IsTutorialLevel())
RVA `0xf21444`. The 2.1 client always hid Settings > Skip tutorial (SetActive(false)); it is shown again while the player is in the tutorial. It sends request2203, which the server answers with every tutorial reward and the normal starting deck (server/src/tutorial.ts). Code: adrp/ldr/ldr Singleton<TutorialModel>.Ref method (copied from 0xF21534, same page); bl Ref; bl IsTutorialLevel; and w1,w0,#1; ldr x0,[x19,#0x90]; mov x2,xzr; bl GameObject.SetActive (replaces the null check and SetActive(false), 9 instructions).

### Game.Model.ShopModel.ParseCollectingItem: price item = 120600 + buyType
RVA `0x107cc4c`. The shop’s limited-time Appearance offers (Cfg_Discount discountType 3) took their price currency from buyType as "2 = Crystals, anything else = Gold", so a skin could not be sold for Fantasy Plumes. Now the price item is 120600 + buyType (0 Gold, 1 Crystals, 7 Fantasy Plumes); content/cfg_patches/Cfg_Discount_Json.json sets the offers’ buyType to match and server/src/shop.ts charges the same item. Code: mov w9,#0xd718; movk w9,#1,lsl#16; add w0,w9,w8; nop (replaces cmp w8,#2; mov w8,#0xd718; movk w8,#1,lsl#16; cinc w0,w8,eq; w8 = cfg.buyType).

### Game.Model.CardModel.HeroCard.<ResetSkins>b__15_0: unowned skins Locked (4) instead of Hide (5)
RVA `0x111619c`. ParseHeroCard resets every skin before marking the owned ones (Role.skins): the base skin to Activated, all others to Hide, which overrode the Skin.ctor patch. Now the others become Locked, so they show (view only). Code: mov w9,#4 (was mov w9,#5; csel picks it for non-base skins).

### Game.UI.Logic.UISkinOverviewLayer.GenerateDataSet: list skins with status 1-4 (was 1-2)
RVA `0xfc94e0`. The hero’s skin list only took skins in use or owned (status 1-2), so with unowned skins now Locked (4, see the Skin.ctor patch) they still did not show. Now everything but Hide (5) is listed; a locked one only shows its tip. Code: cmp w8,#3 (was cmp w8,#1; w8 = status - 1).

### Game.Model.SkinModel.Skin.ctor: status Locked (4) instead of Hide (5)
RVA `0x1082d88`. Every skin starts hidden and only the owned ones (Role.skins) become visible, so the Collection and the hero’s skin menu never showed skins a player does not have. Unowned skins now show as locked: visible, not equippable. They are bought in the shop only (server/src/collects.ts refuses request1611 for skins). Code: mov w8,#4 (was mov w8,#5).

### UnityEngine.Screen.get_safeArea -> Rect(0, 0, Screen.width, Screen.height)
RVA `0x1dfe744`. Tools.UIResolutionAdapt shrinks the UI to the safe area and mirrors the margin, so on phones with a camera cut-out (and with Android 15 edge-to-edge, target 35) the game showed dark bars on both sides. The whole screen is used instead. Code: stp; bl get_width; str w0,[sp,#16]; bl get_height; scvtf s3,w0; ldr s2,[sp,#16]; scvtf s2,s2; movi d0,#0; movi d1,#0; ldp; ret (fits the 44-byte original exactly).

### Game.UI.Logic.MainScene.InitBugly -> return
RVA `0xea1364`. Tencent Bugly crash reporting (BuglyAgent.InitWithAppId) would send crash data to Tencent; its Java code is removed from the APK (client/build.py strip_sdks).

### Game.SysPlatform.IsUsingSDK -> false
RVA `0xfe3520`. Feiyu SDK login servers are dead; with the SDK off the client uses its built-in device-UUID login path.

### Game.SDK.SDKFeiyu.DoPay: always build the order and call FYCombine doPay (ignore IsUsingSDK)
RVA `0xfe485c`. With IsUsingSDK patched to false (login), DoPay returned before building the order, so purchases never left the client. The Java doPay is redirected to RevivalPay (client/smali), which pays with crystals on our server.

### Game.Manager.Net.CheckDownloadMgr.CheckObb -> false (no OBB needed)
RVA `0x117bf60`. Skip the monolithic main_<pkg>_<ver>_<svn>_Android.zip base pack; every bundle comes through the per-file hot-update list (updateFiles) from resUrl instead, which is incremental and MD5-checked.

### Game.UI.Logic.LoginLayer.CheckName -> true
RVA `0xfa1c74`. Non-SDK login reads a dev username field (only visible to whitelisted/debug builds) and rejects empty names. Accepting it lets players log in as a guest: the server identifies them by loginWeb.phoneUuid.

### Game.Manager.LoadConfigMgr.LoadAll: load configs sequentially (LoadCfg instead of LoadCfgAsync)
RVA `0x1177320`. LoadCfgAsync starts one Task per config table and each Task calls CfgMgr.Add -> Dictionary<string,CfgFileBase>.Add without a lock. Concurrent Adds corrupt the dictionary and silently lose tables (more cores = more losses); a lost Cfg_HeroSkin makes CardModel.HeroCard.InitSkin throw NRE while parsing response1002, so login never finishes. LoadCfgAsync blocks on Task.WaitAll anyway, so the sequential LoadCfg (same signature) only gives up parallel parsing.

### Game.UI.Logic.CommonCardSimple.SetGray: tolerate missing TalentIcon
RVA `0xf8b7dc`. UI prefabs come from CN 1.6, which predates the talent system: CommonCardSimple.TalentIcon (2.1 field, +0x80) is null, and SetGray throws NRE while the home scene preloads card widgets. If it is null, tint ImgCardRare (x20, already tinted with the same colour) again instead. See docs/LOG.md "UI field gap" for the general problem.

### Game.UI.UIMgr.GameSceneManager.EnableLog -> no-op (dev builds only)
RVA `0xedef40`. Release client switches Debug.unityLogger off, hiding all game logs. Keeping Unity's default (on) in dev builds makes `adb logcat -s Unity` show the game's own Debug.Log lines.

### Game.SDK.SDKFeiyu.DoUserCenter: call the Java bridge even with the SDK off
RVA `0xfe5c84`. Settings / login "User center" ended here (IsUsingSDK is patched to false). The Java side (FYCombine.bridgeCallFunc "doUserCenter") is redirected to client/smali/RevivalWeb.smali, which opens the website account page.

### Game.SDK.SDKFeiyu.ServiceShowService: call the Java bridge even with the SDK off
RVA `0xfe6708`. "Contact support" (login / settings) ended here. FYService.bridgeCallFunc "showService" is redirected to RevivalWeb.support (the website).

### Game.UI.Logic.UIShopMagicLimbecItem.Init: price label = UI_Shop_UIActivityMagicLimbec_5 instead of the recharge price
RVA `0xfc66b0`. Glowspar is earned through the Limited Set, not bought (user decision 2026-11-26), but the shop tile showed the old price of Cfg_Recharge 12 ("2.99 US dollar"; GetRechargeAmountFormat always prints "<number> <currency>", so data alone cannot change it). The tile Price text is BuyInfoModel.ExtensionField, filled here from GetRechargeAmountText; this passes the _5 text instead (x22, looked up a few lines earlier; the key is used only here, as the unused SubTitle). content/cfg_patches Cfg_Language sets _5 to "Reward".

## Native patches: libunity.so (arm64)

### UnityDefaultAllocator page table: 32 GB regions instead of 4 GB ("more that 16GB" crash)
The allocator records every allocation in a radix table with only 5 top-level slots, keyed by address >> 32. A 6th distinct 4 GB region logs "Using memoryadresses from more that 16GB of memory" and then indexes slot -1 -> SIGSEGV in libunity (pc 0x346c90 via 0x6df5fc). On x86_64 emulators with ARM translation (47-bit address space, scudo + translator mappings) the heap spans 6+ such regions, so the game crashed at random, more often with more cores/RAM. Fix: key = address >> 35 and widen the level-1 index from 7 to 10 bits (bits 25-34), so every address bit is still covered exactly; level-1 table 0x81 -> 0x401 entries, its counter moved from +0x400 to +0x2000, sized free updated. Touches the three functions that use the table: lookup 0xa0d96c, register 0xa0da38, unregister 0xa0dc90 (also checked: no other code indexes it).

