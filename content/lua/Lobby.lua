-- revival: battle posts and custom lobbies. Server: server/src/lobbies.ts (messages 9160-9169), circle.ts (battle posts); C# side:
-- native/Assets/Game/Revival/BattleRooms.cs. Notes: docs/SOCIAL.md.
--   * the Circle gets a "Battle" button; its window is the game's own friendly match picker (battle post / lobby / code)
--   * the code window is the game's own match code window; the lobby window is the guild's screen (Guild.lua Screen / TabRow / parts)
--   * a waiting post and my lobby show in every menu: lines like the Circle's on the home screen, small at the end of the top bar elsewhere
-- In the slot of the unused LuaSocket script socket/url.lua (cdn/build.py LUA_SLOTS), after Guild.lua in Module.lua.

Lobby = Lobby or {}
local M = Lobby
local UI = RevivalUI

local PICK = 'assets/hotres/ui/ui_lobby/ui_lobby_card/ui_lobby_card_battletype_dialog_prefab.prefab'
local CODE = 'assets/hotres/ui/ui_lobby/ui_lobby_friend/ui_lobby_friendgroup/ui_lobby_friendgroup_password_prefab.prefab'
local SPR = {
	fair = 'assets/hotres/ui/ui_lobby/ui_lobby_pvp/pvp_center/ui_lobby_pvp_tabicon1.png',
	duel = 'assets/hotres/ui/ui_lobby/ui_lobby_pvp/pvp_center/ui_lobby_pvp_tabicon2.png',
	board = 'assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_modeselection.png',
	swords = 'assets/hotres/ui/ui_common/ui_common_community/ui_common_community_fighticon.png',
	people = 'assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_friendsicon.png',
	copy = 'assets/hotres/ui/ui_common/ui_common_share_copy.png',
}
local MAIN = { 'UI_Lobby_Main_Prefab', 'UI_Lobby_Main_Prefab(Clone)' }

local INK = Color.New(0.42, 0.24, 0.12, 1)
local MUTED = Color.New(0.62, 0.45, 0.3, 1)
local CREAM = Color.New(1, 0.93, 0.8, 1)
local SAND = Color.New(0.93, 0.78, 0.6, 1)
local LEFT = UnityEngine.TextAnchor.MiddleLeft

local PROTO = [[syntax = "proto3";
package Protocol;
message LobbyPlayer { int32 userId = 1; string name = 2; string avatarIcon = 3; string frameIcon = 4; int32 online = 5; int32 owner = 6;
  int32 level = 7; string rankIcon = 8; }
message LobbyTable { int32 a = 1; int32 b = 2; string aName = 3; string bName = 4; int32 state = 5; string aAvatar = 6; string aFrame = 7;
  string bAvatar = 8; string bFrame = 9; }
message LobbyLine { int32 userId = 1; string name = 2; string text = 3; int32 time = 4; int32 kind = 5; }
message LobbyFull { string code = 1; string name = 2; int32 mode = 3; int32 open = 4; int32 shared = 5; int32 max = 6;
  repeated LobbyPlayer players = 7; repeated LobbyTable tables = 8; }
message request9160 { }
message response9160 { string postId = 1; int32 postSecs = 2; int32 postStatus = 3; int32 postMode = 4; LobbyFull lobby = 5; repeated LobbyLine chat = 6;
  int32 userId = 7; }
message request9161 { string name = 1; int32 mode = 2; int32 open = 3; }
message response9161 { string err = 1; }
message request9162 { string code = 1; string postId = 2; }
message response9162 { string err = 1; }
message request9163 { }
message response9163 { string err = 1; }
message request9164 { int32 table = 1; int32 seat = 2; }
message response9164 { string err = 1; }
message request9165 { string text = 1; }
message response9165 { string err = 1; }
message request9166 { int32 action = 1; int32 userId = 2; string name = 3; int32 mode = 4; }
message response9166 { string err = 1; }
message request9167 { int32 on = 1; }
message response9167 { string err = 1; }
message response9168 { LobbyFull lobby = 1; string reason = 2; }
message response9169 { LobbyLine line = 1; }
]]

local TEXTS = {
	en = {
		battle = 'Battle', post = 'Battle post', postDesc = 'Look for an opponent in the Circle',
		create = 'Create lobby', createDesc = 'A room with tables for up to 16 players', code = 'Enter code', codeDesc = 'Join a lobby with its code',
		back = 'My lobby', backDesc = 'Go back to your lobby', cancelPost = 'Cancel battle post', cancelDesc = 'You are waiting for an opponent',
		mode = 'Battle mode', fairDesc = 'Your deck, every hero at level 10', duelDesc = 'Your deck, heroes at your own level',
		codeTitle = 'Lobby code', join = 'Join', waiting = 'Waiting', lobby = 'Lobby',
		tables = 'Tables', players = 'Players', settings = 'Settings', table = 'Table %d', free = 'Free seat', choosing = 'Choosing decks',
		watch = 'Watch', chat = 'Chat', send = 'Send', write = 'Message', codeIs = 'Code', copied = 'Code copied', share = 'Share', unshare = 'Unshare',
		shared = 'Shared to the Circle', leave = 'Leave', sure = 'Sure?', name = 'Lobby name', defName = "%s's lobby", who = 'Who can join', open = 'Everyone',
		codeOnly = 'Code only', save = 'Save', saved = 'Saved', owner = 'Owner', remove = 'Remove', handOver = 'Make owner', profile = 'Profile',
		joined = '%s joined', left = '%s left', removedLine = '%s was removed', ownerLine = '%s is the owner now',
		out_removed = 'You were removed from the lobby', out_offline = 'You were away too long and left the lobby',
		err_in_lobby = 'Leave your lobby first', err_no_name = 'Enter a name', err_gone = 'This is no longer available', err_slow = 'Please wait a moment',
		err_wrong_code = 'No lobby has this code', err_banned = 'You were removed from this lobby', err_full = 'The lobby is full', err_taken = 'This seat is taken',
		err_playing = 'Your table is playing', err_busy = 'You are in a match already', err_maintenance = 'Maintenance starts soon', err_not_owner = 'Only the owner can do this',
		err_code_only = 'This lobby is code only', err_shared = 'Already shared to the Circle',
	},
	de = {
		battle = 'Kampf', post = 'Kampf-Post', postDesc = 'Suche am Stammtisch einen Gegner',
		create = 'Lobby erstellen', createDesc = 'Ein Raum mit Tischen für bis zu 16 Spieler', code = 'Code eingeben', codeDesc = 'Tritt einer Lobby mit ihrem Code bei',
		back = 'Meine Lobby', backDesc = 'Zurück zu deiner Lobby', cancelPost = 'Kampf-Post abbrechen', cancelDesc = 'Du wartest auf einen Gegner',
		mode = 'Kampfmodus', fairDesc = 'Dein Deck, alle Helden auf Stufe 10', duelDesc = 'Dein Deck, Helden auf deiner Stufe',
		codeTitle = 'Lobby-Code', join = 'Beitreten', waiting = 'Warten', lobby = 'Lobby',
		tables = 'Tische', players = 'Spieler', settings = 'Optionen', table = 'Tisch %d', free = 'Freier Platz', choosing = 'Deckwahl',
		watch = 'Zusehen', chat = 'Chat', send = 'Senden', write = 'Nachricht', codeIs = 'Code', copied = 'Code kopiert', share = 'Teilen', unshare = 'Nicht teilen',
		shared = 'Am Stammtisch geteilt', leave = 'Verlassen', sure = 'Sicher?', name = 'Name der Lobby', defName = 'Lobby von %s', who = 'Wer beitreten darf', open = 'Alle',
		codeOnly = 'Nur mit Code', save = 'Speichern', saved = 'Gespeichert', owner = 'Leitung', remove = 'Entfernen', handOver = 'Leitung übergeben', profile = 'Profil',
		joined = '%s ist beigetreten', left = '%s ist gegangen', removedLine = '%s wurde entfernt', ownerLine = '%s leitet jetzt die Lobby',
		out_removed = 'Du wurdest aus der Lobby entfernt', out_offline = 'Du warst zu lange weg und hast die Lobby verlassen',
		err_in_lobby = 'Verlasse zuerst deine Lobby', err_no_name = 'Gib einen Namen ein', err_gone = 'Das gibt es nicht mehr', err_slow = 'Bitte warte kurz',
		err_wrong_code = 'Keine Lobby hat diesen Code', err_banned = 'Du wurdest aus dieser Lobby entfernt', err_full = 'Die Lobby ist voll', err_taken = 'Dieser Platz ist besetzt',
		err_playing = 'An deinem Tisch wird gespielt', err_busy = 'Du bist schon in einem Kampf', err_maintenance = 'Gleich beginnt die Wartung', err_not_owner = 'Das kann nur die Leitung',
		err_code_only = 'Diese Lobby geht nur mit Code', err_shared = 'Schon am Stammtisch geteilt',
	},
	ja = {
		battle = 'バトル', post = '対戦募集', postDesc = 'サークルで対戦相手を探す',
		create = 'ロビーを作る', createDesc = '最大16人が集まるテーブル付きの部屋', code = 'コード入力', codeDesc = 'コードでロビーに参加',
		back = 'マイロビー', backDesc = '自分のロビーに戻る', cancelPost = '対戦募集を取り消す', cancelDesc = '対戦相手を待っています',
		mode = '対戦モード', fairDesc = '自分のデッキ、英雄は全員レベル10', duelDesc = '自分のデッキ、英雄は自分のレベル',
		codeTitle = 'ロビーコード', join = '参加', waiting = '待機中', lobby = 'ロビー',
		tables = 'テーブル', players = 'メンバー', settings = '設定', table = 'テーブル%d', free = '空席', choosing = 'デッキ選択中',
		watch = '観戦', chat = 'チャット', send = '送信', write = 'メッセージ', codeIs = 'コード', copied = 'コードをコピーしました', share = 'シェア', unshare = 'シェア解除',
		shared = 'サークルにシェアしました', leave = '退出', sure = '本当に？', name = 'ロビー名', defName = '%sのロビー', who = '参加できる人', open = '誰でも',
		codeOnly = 'コードのみ', save = '保存', saved = '保存しました', owner = 'オーナー', remove = '退出させる', handOver = 'オーナーにする', profile = 'プロフィール',
		joined = '%sが参加しました', left = '%sが退出しました', removedLine = '%sが退出させられました', ownerLine = '%sがオーナーになりました',
		out_removed = 'ロビーから退出させられました', out_offline = '長時間離れていたためロビーから退出しました',
		err_in_lobby = '先に今のロビーから退出してください', err_no_name = '名前を入力してください', err_gone = 'すでに終了しています', err_slow = '少し待ってください',
		err_wrong_code = 'このコードのロビーはありません', err_banned = 'このロビーには参加できません', err_full = 'ロビーは満員です', err_taken = 'この席は使用中です',
		err_playing = 'テーブルは対戦中です', err_busy = 'すでに対戦中です', err_maintenance = 'まもなくメンテナンスです', err_not_owner = 'オーナーのみ可能です',
		err_code_only = 'このロビーはコードのみです', err_shared = 'すでにシェア済みです',
	},
	zh = {
		battle = '对战', post = '对战帖', postDesc = '在圈子寻找对手',
		create = '创建房间', createDesc = '最多16人、带对战桌的房间', code = '输入房间码', codeDesc = '用房间码加入房间',
		back = '我的房间', backDesc = '回到你的房间', cancelPost = '取消对战帖', cancelDesc = '正在等待对手',
		mode = '对战模式', fairDesc = '使用自己的卡组，英雄均为10级', duelDesc = '使用自己的卡组，英雄为自身等级',
		codeTitle = '房间码', join = '加入', waiting = '等待中', lobby = '房间',
		tables = '对战桌', players = '玩家', settings = '设置', table = '%d号桌', free = '空位', choosing = '选择卡组中',
		watch = '观战', chat = '聊天', send = '发送', write = '消息', codeIs = '房间码', copied = '房间码已复制', share = '分享', unshare = '取消分享',
		shared = '已分享到圈子', leave = '离开', sure = '确定？', name = '房间名', defName = '%s的房间', who = '谁可以加入', open = '所有人',
		codeOnly = '仅房间码', save = '保存', saved = '已保存', owner = '房主', remove = '移出', handOver = '转让房主', profile = '个人资料',
		joined = '%s加入了房间', left = '%s离开了房间', removedLine = '%s被移出房间', ownerLine = '%s成为了房主',
		out_removed = '你已被移出房间', out_offline = '你离开太久，已退出房间',
		err_in_lobby = '请先离开当前房间', err_no_name = '请输入名称', err_gone = '已不存在', err_slow = '请稍等',
		err_wrong_code = '没有使用此房间码的房间', err_banned = '你已被移出该房间', err_full = '房间已满', err_taken = '座位已有人',
		err_playing = '你的对战桌正在对战', err_busy = '你已在对战中', err_maintenance = '即将开始维护', err_not_owner = '仅房主可以操作',
		err_code_only = '该房间仅限房间码加入', err_shared = '已经分享过了',
	},
	zht = {
		battle = '對戰', post = '對戰貼文', postDesc = '在圈子尋找對手',
		create = '建立房間', createDesc = '最多16人、附對戰桌的房間', code = '輸入房間碼', codeDesc = '用房間碼加入房間',
		back = '我的房間', backDesc = '回到你的房間', cancelPost = '取消對戰貼文', cancelDesc = '正在等待對手',
		mode = '對戰模式', fairDesc = '使用自己的卡組，英雄均為10級', duelDesc = '使用自己的卡組，英雄為自身等級',
		codeTitle = '房間碼', join = '加入', waiting = '等待中', lobby = '房間',
		tables = '對戰桌', players = '玩家', settings = '設定', table = '%d號桌', free = '空位', choosing = '選擇卡組中',
		watch = '觀戰', chat = '聊天', send = '傳送', write = '訊息', codeIs = '房間碼', copied = '房間碼已複製', share = '分享', unshare = '取消分享',
		shared = '已分享到圈子', leave = '離開', sure = '確定？', name = '房間名稱', defName = '%s的房間', who = '誰可以加入', open = '所有人',
		codeOnly = '僅房間碼', save = '儲存', saved = '已儲存', owner = '房主', remove = '移出', handOver = '轉讓房主', profile = '個人資料',
		joined = '%s加入了房間', left = '%s離開了房間', removedLine = '%s被移出房間', ownerLine = '%s成為了房主',
		out_removed = '你已被移出房間', out_offline = '你離開太久，已退出房間',
		err_in_lobby = '請先離開目前的房間', err_no_name = '請輸入名稱', err_gone = '已不存在', err_slow = '請稍候',
		err_wrong_code = '沒有使用此房間碼的房間', err_banned = '你已被移出該房間', err_full = '房間已滿', err_taken = '座位已有人',
		err_playing = '你的對戰桌正在對戰', err_busy = '你已在對戰中', err_maintenance = '即將開始維護', err_not_owner = '僅房主可以操作',
		err_code_only = '該房間僅限房間碼加入', err_shared = '已經分享過了',
	},
}
local function T(name) return UI.Pick(TEXTS, name) end
local function log(msg) UI.Log('Lobby', msg) end
local function failed(tb)
	local e = tb ~= nil and tb.err or ''
	if e == '' then return false end
	UI.Toast(T('err_' .. e))
	return true
end

-- ----------------------------------------------------------------------------------------------------------- helpers
local function alive(x) return x ~= nil and not tolua.isnull(x) end
local function img(tr) return tr and tr:GetComponent(typeof(UnityEngine.UI.Image)) or nil end
local function txt(tr) return tr and tr:GetComponent(typeof(UnityEngine.UI.Text)) or nil end
local function show(tr, on) if tr ~= nil then tr.gameObject:SetActive(on) end end
local function sprite(path)
	local ok, s = pcall(function() return Game.Manager.AssetBundleManager.Instance:LuaLoadSprite(path) end)
	return ok and s or nil
end
local function icon(parent, path, x, y, size, color)
	local b = UI.Box(parent, 'Icon', x, y, size, size)
	local i = b.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	i.sprite = sprite(path)
	i.preserveAspect = true
	i.raycastTarget = false
	if color ~= nil then i.color = color end
	return i
end
local function clear(tr) for k = tr.childCount - 1, 0, -1 do UnityEngine.Object.Destroy(tr:GetChild(k).gameObject) end end
-- one line that shrinks to its box
local function fit(t, min)
	t.horizontalOverflow = UI.Enum('UnityEngine.HorizontalWrapMode, UnityEngine.TextRenderingModule', 'Wrap')
	t.verticalOverflow = UI.Enum('UnityEngine.VerticalWrapMode, UnityEngine.TextRenderingModule', 'Truncate')
	t.resizeTextForBestFit = true
	t.resizeTextMaxSize = t.fontSize
	t.resizeTextMinSize = min or 12
	return t
end
local function plain(s)
	local ok, r = pcall(function() return Revival.Game.NameBadges.Strip(s) end)
	return ok and r or s
end
-- what players wrote, without a chance to be read as Unity's rich text tags
local function safe(s) return (string.gsub(string.gsub(s, '<', '‹'), '>', '›')) end
local function modeName(mode)
	return UI.Text(mode == 10 and 'common_battleType_vs_standard_unlimited' or 'common_battleType_vs_standard') or ''
end
local function myId() return M.me or 0 end

-- -------------------------------------------------------------------------------------------- the Circle's Battle button
-- a copy of the Post button under it; the tabs and buttons move together to make room for a sixth of the column
function M.OnCircle(name, go)
	local bars = UI.Path(go.transform, 'Panel/Bars/Vertical Layout')
	local post = bars and bars:Find('PostMomentButton')
	if post == nil or bars:Find('BattleButton') ~= nil then return end
	local b = UI.Clone(post, bars, 'BattleButton')
	b:SetSiblingIndex(post:GetSiblingIndex() + 1)
	UI.StripLang(b)
	UI.SetText(b, '(txt)Text', T('battle'))
	UI.OnClick(b, function() M:Menu() end)
	local vl = bars:GetComponent(typeof(UnityEngine.UI.VerticalLayoutGroup))
	if vl ~= nil then vl.spacing = math.max(0, vl.spacing - 5) end
	local tabs = UI.Path(go.transform, 'Panel/TabBarPanel')
	local trt = UI.RT(tabs)
	trt.anchoredPosition = Vector2.New(trt.anchoredPosition.x, trt.anchoredPosition.y + 34)
	local brt = UI.RT(UI.Path(go.transform, 'Panel/Bars'))
	brt.anchoredPosition = Vector2.New(brt.anchoredPosition.x, brt.anchoredPosition.y + 40)
end

-- ----------------------------------------------------------------------------------------------- the game's mode picker
function M:ClosePick()
	if alive(self.pick) then UnityEngine.Object.Destroy(self.pick) end
	self.pick = nil
end
-- options: { icon, title, desc, fn }, two or three
function M:Pick(title, options)
	self:ClosePick()
	local t = UI.Template(PICK)
	if t == nil then return end
	self.pick = UI.Layer('RevivalLobbyPick', 0.6, function() M:ClosePick() end)
	local panel = UI.Clone(UI.Path(t.transform, 'Panel'), self.pick.transform, 'Panel')
	local bg = UI.Path(panel, 'Bg')
	UI.StripLang(bg)
	bg.gameObject:AddComponent(typeof(UnityEngine.UI.Button)).transition = UnityEngine.UI.Selectable.Transition.None -- a tap on it does not close
	local h = 126 + 130 * #options
	UI.RT(bg).sizeDelta = Vector2.New(630, h)
	fit(txt(UI.Path(bg, 'TxtTitle')))
	UI.SetText(bg, 'TxtTitle', title)
	UI.OnClick(UI.Path(bg, 'BtnClose'), function() M:ClosePick() end)
	for i, name in ipairs({ 'BtnTraining', 'BtnRanking', 'BtnRanking2' }) do
		local b, o = UI.Path(bg, name), options[i]
		show(b, o ~= nil)
		if o ~= nil then
			UI.Place(b, 0, h / 2 - 22 - 130 * i, 475, 104)
			UI.SetText(b, 'TxtGroup', o[2])
			UI.SetText(b, 'TxtContent', o[3])
			local im = img(UI.Path(b, 'Image'))
			im.sprite = sprite(o[1]) or im.sprite
			im.preserveAspect = true
			UI.OnClick(b, function() M:ClosePick(); o[4]() end)
		end
	end
end
function M:PickMode(fn)
	self:Pick(T('mode'), {
		{ SPR.fair, modeName(3), T('fairDesc'), function() fn(3) end },
		{ SPR.duel, modeName(10), T('duelDesc'), function() fn(10) end },
	})
end
function M:Menu()
	if Guild:Parts() == nil then return end
	local list = {}
	if self.post ~= nil then
		list[1] = { SPR.duel, T('cancelPost'), T('cancelDesc'), function() Revival.Game.BattleRooms.CancelPost() end }
	else
		list[1] = { SPR.duel, T('post'), T('postDesc'), function() M:PickMode(function(m) Revival.Game.BattleRooms.WritePost(m) end) end }
	end
	if self.lobby ~= nil then
		list[2] = { SPR.board, T('back'), T('backDesc'), function() M:Open() end }
	else
		list[2] = { SPR.board, T('create'), T('createDesc'), function() M:Create() end }
		list[3] = { SPR.copy, T('code'), T('codeDesc'), function() M:EnterCode() end }
	end
	self:Pick(T('battle'), list)
end

-- ------------------------------------------------------------------------------------------------ the game's code window
function M:CloseCode()
	if alive(self.codeWin) then UnityEngine.Object.Destroy(self.codeWin) end
	self.codeWin, self.codeField = nil, nil
end
function M:EnterCode()
	self:CloseCode()
	local t = UI.Template(CODE)
	if t == nil then return end
	self.codeWin = UI.Layer('RevivalLobbyCode', 0.6, function() M:CloseCode() end)
	local bg = UI.Path(UI.Clone(UI.Path(t.transform, 'Panel'), self.codeWin.transform, 'Panel'), 'Bg')
	UI.StripLang(bg)
	bg.gameObject:AddComponent(typeof(UnityEngine.UI.Button)).transition = UnityEngine.UI.Selectable.Transition.None
	UI.SetText(bg, 'TxtTitle', T('codeTitle'))
	UI.OnClick(UI.Path(bg, 'BtnClose'), function() M:CloseCode() end)
	self.codeField = UI.Path(bg, 'InputField'):GetComponent(typeof(UnityEngine.UI.InputField))
	self.codeField.characterLimit = 6
	self.codeField.text = ''
	self.codeCells, self.codeShown = {}, nil
	for i = 1, 6 do self.codeCells[i] = UI.Path(bg, 'Item' .. i) end
	local go = UI.Path(bg, 'BtnMatch')
	UI.SetText(go, 'Text', T('join'))
	UI.OnClick(go, function()
		local code = M.codeField.text
		if #code == 6 then UI.Send(9162, 'Protocol.request9162', { code = code, postId = '' }) end
	end)
end
-- the six boxes show what the hidden field holds
function M:PaintCode()
	if not alive(self.codeField) then return end
	local s = self.codeField.text
	if s == self.codeShown then return end
	self.codeShown = s
	for i, c in ipairs(self.codeCells) do
		local d = string.sub(s, i, i)
		c:GetComponent(typeof(UnityEngine.UI.InputField)).text = d
	end
end

-- ---------------------------------------------------------------------------------------------------- name, mode, access
function M:Form(parent, l, y0, submit, onSubmit)
	local G = Guild
	local s = { mode = l and l.mode or 3, open = l and l.open or 1 }
	local function row(y, label) fit(G:Label(parent, label, -175, y, 200, 40, 22, INK, LEFT), 14) end
	row(y0, T('name'))
	local name = G:Input(parent, T('name'), l and l.name or string.format(T('defName'), plain(M:MyName())), 100, y0, 330, 56, 24)
	row(y0 - 80, T('mode'))
	G:Switch(parent, 90, y0 - 80, modeName(3), modeName(10), s.mode == 10 and 1 or 0, function(v) s.mode = v == 1 and 10 or 3 end)
	row(y0 - 160, T('who'))
	G:Switch(parent, 90, y0 - 160, T('open'), T('codeOnly'), s.open == 1 and 0 or 1, function(v) s.open = v == 0 and 1 or 0 end)
	return G:Button(parent, submit, 0, y0 - 250, 260, 74, function() s.name = name.text; onSubmit(s) end, true)
end
function M:MyName()
	local ok, n = pcall(function() return Revival.Game.BattleRooms.MyName() end)
	return ok and n or ''
end
function M:Create()
	if Guild:Parts() == nil then return end
	local f = Guild:Dialog(T('create'), 660, 470)
	self:Form(f, nil, 100, T('create'), function(s) UI.Send(9161, 'Protocol.request9161', { name = s.name, mode = s.mode, open = s.open }) end)
end

-- ----------------------------------------------------------------------------------------------------- the lobby window
function M:Close()
	if alive(self.layer) then UnityEngine.Object.Destroy(self.layer) end
	self.layer, self.page, self.tables, self.chatList = nil, nil, nil, nil
end
function M:Open(tab)
	if self.lobby == nil or Guild:Parts() == nil then return end
	self:Close()
	self.tab = tab or 'tables'
	local s = Guild:Screen('RevivalLobby', function() M:Close() end)
	self.layer, self.title, self.tabGroup, self.right = s.layer, s.title, s.tabGroup, s.right
	self:Render()
end
function M:Render()
	if not alive(self.layer) or self.lobby == nil then return end
	local l = self.lobby
	local mine = self:Owner()
	if self.tab == 'settings' and not mine then self.tab = 'tables' end
	UI.SetText(self.title, nil, l.name)
	local keys = { 'tables', 'players' }
	if mine then keys[3] = 'settings' end
	local look = self.tab .. #keys
	if self.look ~= look or not alive(self.page) then
		self.look = look
		Guild:TabRow(self.tabGroup, keys, self.tab, T, function(key) M.tab = key; M:Render() end)
		if alive(self.page) then UnityEngine.Object.Destroy(self.page.gameObject) end
		self.page = UI.Box(self.right, 'Page', 0, 2, 969, 589)
		self.page.localScale = Vector3.New(0.94, 0.94, 1) -- inside the parchment's torn edge
		self.tables, self.chatList = nil, nil
		if self.tab == 'tables' then self:TablesPage() elseif self.tab == 'settings' then self:SettingsPage() end
	end
	if self.tab == 'tables' then self:PaintTables() elseif self.tab == 'players' then self:PlayersPage() end
end
function M:Owner()
	for _, p in ipairs(self.lobby.players or {}) do if p.owner == 1 then return p.userId == myId() end end
	return false
end

function M:TablesPage()
	local G, page = Guild, self.page
	-- code, mode, share, leave
	self.head = UI.Box(page, 'Head', 0, 252, 940, 64)
	G:Label(self.head, T('codeIs'), -418, 0, 90, 40, 22, MUTED, LEFT)
	self.codeText = G:Label(self.head, '', -315, 0, 130, 40, 30, INK, LEFT)
	local c = UI.Box(self.head, 'Copy', -232, 0, 48, 48)
	local ci = c.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	ci.sprite = sprite(SPR.copy)
	UI.OnClick(c.gameObject:AddComponent(typeof(UnityEngine.UI.Button)), function() Revival.Game.BattleRooms.Copy(M.lobby.code); UI.Toast(T('copied')) end)
	self.modeText = fit(G:Label(self.head, '', -70, 0, 240, 40, 24, INK, LEFT))
	self.shareBtn = G:Button(self.head, '', 210, 0, 190, 58, function()
		UI.Send(9167, 'Protocol.request9167', { on = M.lobby.shared == 1 and 0 or 1 })
	end)
	local b
	b = G:Button(self.head, T('leave'), 390, 0, 150, 58, function()
		if M.armed ~= b then M.armed = b; UI.SetText(b, '(txt)Text', T('sure')) return end
		M.armed = nil
		UI.Send(9163, 'Protocol.request9163', {})
	end)
	UI.Rect(page, 'Line', 0, 212, 930, 2, Color.New(0.55, 0.36, 0.2, 0.3))
	-- chat
	local x = 326
	local h = G:Header(page, T('chat'), x, 184, 466)
	h.localScale = Vector3.New(0.64, 1, 1)
	UI.Path(h, 'Text').localScale = Vector3.New(1 / 0.64, 1, 1)
	self.chatList, self.chatScroll = UI.ScrollList(page, x, -28, 296, 370, 4)
	self.chatField = G:Input(page, T('write'), '', x - 50, -252, 200, 54, 120)
	for _, part in ipairs({ 'Placeholder', 'Text' }) do
		local t = txt(UI.Child(self.chatField.transform, part))
		t.fontSize = 20
		t.alignment = LEFT
		local rt = UI.RT(t.transform)
		rt.anchorMin, rt.anchorMax = Vector2.New(0, 0), Vector2.New(1, 1)
		rt.offsetMin, rt.offsetMax = Vector2.New(12, 0), Vector2.New(-10, 0)
	end
	G:Button(page, T('send'), x + 102, -252, 96, 56, function() M:SendChat() end)
	for _, line in ipairs(self.chat or {}) do self:ChatLine(line) end
	self.chatDown = 3
end

function M:PaintTables()
	local l = self.lobby
	self.codeText.text = l.code
	self.modeText.text = modeName(l.mode)
	show(self.shareBtn, l.open == 1 and (l.shared ~= 1 or self:Owner()))
	UI.SetText(self.shareBtn, '(txt)Text', l.shared == 1 and T('unshare') or T('share'))
	if self.tables ~= nil then UnityEngine.Object.Destroy(self.tables.gameObject) end
	self.tables = UI.Box(self.page, 'Tables', -160, -44, 620, 500)
	for i, t in ipairs(l.tables or {}) do
		self:TableCard(self.tables, i, t, (i % 2 == 1) and -155 or 155, 160 - math.floor((i - 1) / 2) * 164)
	end
end
function M:TableCard(parent, i, t, x, y)
	local G = Guild
	local c = UI.Clone(UI.Path(UI.Template(PICK).transform, 'Panel/Bg/BtnTraining'), parent, 'Table' .. i)
	for k = c.childCount - 1, 0, -1 do UnityEngine.Object.DestroyImmediate(c:GetChild(k).gameObject) end
	UnityEngine.Object.DestroyImmediate(c:GetComponent(typeof(UnityEngine.UI.Button)))
	UI.Place(c, x, y, 300, 154)
	G:Label(c, string.format(T('table'), i), 0, 56, 120, 26, 18, SAND)
	for seat = 1, 2 do
		local uid = seat == 1 and t.a or t.b
		local sx = seat == 1 and -96 or 96
		local box = UI.Box(c, 'Seat' .. seat, sx, 4, 104, 146)
		local avatar, frame, name = t.aAvatar, t.aFrame, t.aName
		if seat == 2 then avatar, frame, name = t.bAvatar, t.bFrame, t.bName end
		if (uid or 0) > 0 then
			G:Avatar(UI.Box(box, 'Avatar', 0, 14, 10, 10), 70, avatar, frame, nil)
			fit(G:Label(box, plain(name), 0, -48, 110, 28, 19, CREAM), 11)
		else
			local a = G:Avatar(UI.Box(box, 'Avatar', 0, 14, 10, 10), 70, nil, nil, nil)
			show(UI.Path(a, 'Background/AvatarIcon'), false)
			a.gameObject:AddComponent(typeof(UnityEngine.CanvasGroup)).alpha = 0.45
			for _, bar in ipairs({ { 24, 6 }, { 6, 24 } }) do UI.Rect(box, 'Plus', 0, 14, bar[1], bar[2], CREAM) end -- drawn: the font's + hangs too low
			fit(G:Label(box, T('free'), 0, -48, 110, 28, 18, SAND), 11)
		end
		-- over everything else: the portrait is a button of its own and took the taps
		local hit = UI.Rect(box, 'Tap', 0, 0, 104, 146, Color.New(1, 1, 1, 0.004))
		img(hit).raycastTarget = true
		UI.OnClick(hit.gameObject:AddComponent(typeof(UnityEngine.UI.Button)), function()
			if t.state ~= 0 or ((uid or 0) > 0 and uid ~= myId()) then return UI.Profile(uid, nil) end
			UI.Send(9164, 'Protocol.request9164', { table = i, seat = seat })
		end)
	end
	icon(c, SPR.swords, 0, t.state == 0 and 6 or 20, 40, t.state == 0 and Color.New(1, 1, 1, 0.45) or nil)
	if t.state == 1 then
		fit(G:Label(c, T('choosing'), 0, -28, 90, 44, 17, CREAM), 11)
	elseif t.state == 2 then
		local w = G:Button(c, T('watch'), 0, -30, 88, 44, function() M.resume = true; Revival.Game.BattleRooms.Watch(t.a) end, true)
		show(w, t.a ~= myId() and t.b ~= myId())
	end
end

-- -------------------------------------------------------------------------------------------------------------- chat
function M:SendChat()
	local s = self.chatField.text
	if s == '' then return end
	self.sending = s
	self.chatField.text = ''
	UI.Send(9165, 'Protocol.request9165', { text = s })
end
local LINES = { 'joined', 'left', 'removedLine', 'ownerLine' }
function M:ChatLine(line)
	if not alive(self.chatList) then return end
	local name = safe(plain(line.name))
	local s, color = nil, INK
	if line.kind == 0 then s = '<b>' .. name .. '</b>  ' .. safe(line.text)
	else s, color = string.format(T(LINES[line.kind]), name), MUTED end
	local it = UI.Item(self.chatList, 26, 296)
	local t = Guild:Label(it, s, 0, 0, 284, 26, line.kind == 0 and 19 or 17, color, LEFT)
	t.supportRichText = true
	local h = math.max(24, t.preferredHeight + 2)
	UI.RT(t.transform).sizeDelta = Vector2.New(284, h)
	UI.RT(it).sizeDelta = Vector2.New(296, h)
	local le = it:GetComponent(typeof(UnityEngine.UI.LayoutElement))
	le.preferredHeight, le.minHeight = h, h
end

-- ----------------------------------------------------------------------------------------------------------- players
function M:PlayersPage()
	if self.list ~= nil and alive(self.list) then UnityEngine.Object.Destroy(self.list.gameObject) end
	self.list = UI.Box(self.page, 'Players', 0, 0, 969, 589)
	local G, ps = Guild, self.lobby.players or {}
	G:Header(self.list, T('players') .. '  ' .. #ps .. '/' .. self.lobby.max, 0, 262, 900)
	local list = UI.ScrollList(self.list, 0, -30, 940, 520, 6)
	UI.Item(list, 12, 940)
	for i = 1, #ps, 2 do
		local it = UI.Item(list, 118, 940)
		for k = 0, 1 do
			local p = ps[i + k]
			if p ~= nil then
				local r = G:MemberRow(UI.Box(it, 'Cell', -235 + k * 470, 0, 460, 115),
					{ userId = p.userId, name = p.name, avatarIcon = p.avatarIcon, frameIcon = p.frameIcon, role = p.owner == 1 and 2 or 0, level = p.level, online = p.online, rankIcon = p.rankIcon }, 460)
				UI.SetText(r, 'Apply/(txt)Text', T('owner'))
				if p.online ~= 1 then r.gameObject:AddComponent(typeof(UnityEngine.CanvasGroup)).alpha = 0.55 end
				UI.OnClick(UI.Path(r, 'Background'), function() M:PlayerActions(p) end)
			end
		end
	end
end
function M:PlayerActions(p)
	if p.userId == myId() or not self:Owner() then return UI.Profile(p.userId, nil) end
	local acts = { { 'profile' }, { 'handOver', 2 }, { 'remove', 1 } }
	local frame = Guild:Dialog(plain(p.name), 620, 140 + #acts * 84)
	for i, a in ipairs(acts) do
		local b
		b = Guild:Button(frame, T(a[1]), 0, (#acts + 1) * 42 - 20 - i * 84, 360, 70, function()
			if a[2] ~= nil and M.armed ~= b then M.armed = b; UI.SetText(b, '(txt)Text', T('sure')) return end
			M.armed = nil
			Guild:CloseDialog()
			if a[2] == nil then return UI.Profile(p.userId, nil) end
			UI.Send(9166, 'Protocol.request9166', { action = a[2], userId = p.userId, name = '', mode = 0 })
		end)
	end
end
function M:SettingsPage()
	Guild:Header(self.page, T('settings'), 0, 262, 900)
	self:Form(self.page, self.lobby, 150, T('save'), function(s)
		M.saving = true
		UI.Send(9166, 'Protocol.request9166', { action = 3, userId = 0, name = s.name, mode = s.mode })
		if s.open ~= M.lobby.open then UI.Send(9166, 'Protocol.request9166', { action = s.open == 1 and 4 or 5, userId = 0, name = '', mode = 0 }) end
	end)
end

-- --------------------------------------------------------------------------------------------- the small bar in the menus
-- the home screen's Circle line ("Circle | name: text") as a button: a waiting battle post with its time and a cross, my lobby with its players
function M:BarRow(k, tag, w)
	local row = UI.Clone(self.barLine, self.bar.transform, 'Row' .. k)
	local rt = UI.RT(row)
	rt.anchorMin, rt.anchorMax, rt.pivot = Vector2.New(0, 1), Vector2.New(0, 1), Vector2.New(0, 1)
	rt.sizeDelta = Vector2.New(w, 38)
	local bg = UI.RT(UI.Path(row, 'Background'))
	bg.sizeDelta = Vector2.New(w, 36)
	local tagText = UI.Path(row, 'Background/Icon/(txt)Tips')
	fit(txt(tagText), 11)
	UI.SetText(tagText, nil, tag)
	show(UI.Child(row, 'MomentContent'), false)
	local t = fit(Guild:Label(row, '', 27, 1, w - 66, 30, 18, SAND, LEFT), 12)
	t.raycastTarget = false
	return row, t
end
-- at the right end of the other screens' top bar: an icon and a few characters
function M:SmallRow(y, path, fn, cross)
	local row = UI.Box(self.bar.transform, 'Small', 0, 0, 104, 30)
	local rt = UI.RT(row)
	rt.anchorMin, rt.anchorMax, rt.pivot = Vector2.New(1, 1), Vector2.New(1, 1), Vector2.New(1, 1)
	rt.anchoredPosition = Vector2.New(-4, y)
	icon(row, path, -36, 0, 24)
	local t = fit(Guild:Label(row, '', 16, 0, 72, 28, 19, SAND, LEFT), 12)
	t.raycastTarget = false
	-- cross: only it takes the tap
	if cross then
		UI.Place(t.transform, 0, 0, 40, 28)
		Guild:Label(row, '×', 38, 1, 28, 28, 26, CREAM).raycastTarget = false
	end
	local tap = UI.Rect(row, 'Tap', cross and 36 or 0, 0, cross and 40 or 104, 30, Color.New(1, 1, 1, 0.004))
	img(tap).raycastTarget = true
	UI.OnClick(tap.gameObject:AddComponent(typeof(UnityEngine.UI.Button)), fn)
	return t
end
function M:PaintBar()
	local waiting = self.post ~= nil and self.post.status == 1
	local order = (waiting or self.lobby ~= nil) and Revival.Game.BattleRooms.BarOrder() or -1
	if order < 0 or alive(self.layer) then
		if alive(self.bar) then self.bar:SetActive(false) end
		return
	end
	if not alive(self.bar) then
		local main = UI.Find(MAIN)
		local line = main and UI.Path(main.transform, 'UICanvas/Top/Circle/WorldChannel_Moments_Item_1')
		if line == nil then return end
		self.bar = UI.Layer('RevivalBar', 0, nil)
		img(self.bar.transform).raycastTarget = false
		self.barLine = UI.Clone(line, UI.Holder().transform, 'BarLine')
		UI.StripCS(self.barLine.gameObject)
		self.barLook = nil
	end
	self.bar:SetActive(true)
	self.bar:GetComponent(typeof(UnityEngine.Canvas)).sortingOrder = order
	local home = Revival.Game.BattleRooms.OnHome()
	local look = (home and 'h' or 's') .. (waiting and 'p' or '') .. (self.lobby and 'l' or '')
	if look ~= self.barLook then
		self.barLook = look
		clear(self.bar.transform)
		self.postText, self.lobbyText = nil, nil
		if Guild:Parts() == nil then return end
		local cancel, open = function() Revival.Game.BattleRooms.CancelPost() end, function() M:Open() end
		if home then
			local y = -76
			if waiting then
				local row, t = self:BarRow(1, T('battle'), 236)
				UI.RT(row).anchoredPosition = Vector2.New(126, y)
				UI.Place(t.transform, 13, 1, 136, 30)
				self.postText = t
				Guild:Label(row, '×', 98, 1, 40, 36, 30, CREAM).raycastTarget = false
				local hit = UI.Rect(row, 'Cancel', 98, 0, 44, 38, Color.New(1, 1, 1, 0.004))
				img(hit).raycastTarget = true
				UI.OnClick(hit.gameObject:AddComponent(typeof(UnityEngine.UI.Button)), cancel)
				UI.OnClick(row, function() end) -- only the cross does something
				y = y - 40
			end
			if self.lobby ~= nil then
				local row, t = self:BarRow(2, T('lobby'), 236)
				UI.RT(row).anchoredPosition = Vector2.New(126, y)
				self.lobbyText = t
				UI.OnClick(row, open)
			end
		else
			local two = waiting and self.lobby ~= nil
			if waiting then self.postText = self:SmallRow(two and -1 or -14, SPR.swords, cancel, true) end
			if self.lobby ~= nil then self.lobbyText = self:SmallRow(two and -29 or -14, SPR.people, open) end
		end
	end
	if self.postText ~= nil then
		local left = math.max(0, self.post.ends - os.time())
		self.postText.text = string.format(home and T('waiting') .. ' %d:%02d' or '%d:%02d', math.floor(left / 60), left % 60)
	end
	if self.lobbyText ~= nil then
		self.lobbyText.text = string.format('%d/%d', #(self.lobby.players or {}), self.lobby.max) .. (home and '  ' .. safe(self.lobby.name) or '')
	end
end

-- ---------------------------------------------------------------------------------------------------------- server
local function setLobby(l)
	if l == nil or (l.code or '') == '' then M.lobby = nil return end
	M.lobby = l
	-- my table plays: back to the lobby window after the battle
	for _, t in ipairs(l.tables or {}) do if t.state == 2 and (t.a == myId() or t.b == myId()) then M.resume = true end end
end
function M:Refresh()
	if self.lobby == nil then self:Close() else
		local ok, err = pcall(M.Render, M)
		if not ok then log('render: ' .. tostring(err)) end
	end
end
function M.OnState(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.me = tb.userId
	M.post = (tb.postId or '') ~= '' and { status = tb.postStatus, ends = os.time() + tb.postSecs } or nil
	setLobby(tb.lobby)
	M.chat = tb.chat or {}
	if M.opening and M.lobby ~= nil then
		M.opening = false
		Guild:CloseDialog()
		M:CloseCode()
		M:Open()
	else
		M:Refresh()
	end
end
function M.OnLobby(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	if (tb.reason or '') ~= '' then
		M.lobby, M.chat, M.resume = nil, {}, false
		if tb.reason ~= 'left' then UI.Toast(T('out_' .. tb.reason)) end
	else setLobby(tb.lobby) end
	M:Refresh()
end
function M.OnLine(retCode, tb)
	if retCode ~= 0 or tb == nil or tb.line == nil then return end
	M.chat = M.chat or {}
	M.chat[#M.chat + 1] = tb.line
	if #M.chat > 50 then table.remove(M.chat, 1) end
	local ok, err = pcall(M.ChatLine, M, tb.line)
	if not ok then log('chat: ' .. tostring(err)) end
	M.chatDown = 3
end
function M.OnEnter9161(retCode, tb) -- created / joined: the state comes next
	if retCode ~= 0 then return end
	M.opening = not failed(tb)
end
function M.OnSimple(retCode, tb) if retCode == 0 then failed(tb) end end
function M.OnChat(retCode, tb)
	if retCode == 0 and failed(tb) and alive(M.chatField) and M.chatField.text == '' then M.chatField.text = M.sending or '' end
end
function M.OnOwner(retCode, tb)
	if retCode ~= 0 then return end
	if not failed(tb) and M.saving then UI.Toast(T('saved')) end
	M.saving = false
end
function M.OnShare(retCode, tb)
	if retCode == 0 and not failed(tb) and M.lobby ~= nil and M.lobby.shared ~= 1 then UI.Toast(T('shared')) end
end

function M:Tick()
	self:PaintCode()
	if (self.chatDown or 0) > 0 and alive(self.chatScroll) then
		self.chatDown = self.chatDown - 1
		self.chatScroll.verticalNormalizedPosition = 0
	end
	-- Enter on a keyboard sends
	if alive(self.chatField) and self.chatField.text ~= '' and UnityEngine.Input.GetKeyDown(UnityEngine.KeyCode.Return) then self:SendChat() end
end
function M:Slow()
	self:PaintBar()
	if self.resume and self.lobby ~= nil and not alive(self.layer) and alive(self.bar) and self.bar.activeSelf and self.away then
		self.resume, self.away = false, false
		self:Open()
	end
end

local function guard(name, fn)
	return function()
		local ok, err = pcall(fn, M)
		if not ok and M.lastErr ~= err then M.lastErr = err; log(name .. ': ' .. tostring(err)) end
	end
end
function M:OnInit()
	local ids = {}
	for id = 9160, 9169 do ids[id] = 'response' .. id end
	if not UI.Proto(PROTO, 'revival_lobby.proto', ids) then return end
	UI.On('response9160', M.OnState)
	UI.On('response9161', M.OnEnter9161)
	UI.On('response9162', M.OnEnter9161)
	UI.On('response9163', M.OnSimple)
	UI.On('response9164', M.OnSimple)
	UI.On('response9165', M.OnChat)
	UI.On('response9166', M.OnOwner)
	UI.On('response9167', M.OnShare)
	UI.On('response9168', M.OnLobby)
	UI.On('response9169', M.OnLine)
	RevivalHooks.On('LayerEnter', 'UI_Lobby_Circle_Prefab', M.OnCircle)
	RevivalHooks.On('LobbyJoin', nil, function(postId) UI.Send(9162, 'Protocol.request9162', { code = '', postId = postId }) end)
	RevivalHooks.On('SceneLoaded', nil, function() if M.resume then M.away = true end; M:Close(); M:ClosePick(); M:CloseCode() end)
	self.frame = LateUpdateBeat:CreateListener(guard('frame', M.Tick), M)
	LateUpdateBeat:AddListener(self.frame)
	self.timer = Timer.New(guard('bar', M.Slow), 0.25, -1, true)
	self.timer:Start()
	log('ready') -- the server sends 9160 after the login
end

url = Lobby -- Game:AddManager looks the manager up by the file name of its require path ('Socket/url')
return Lobby
