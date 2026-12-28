-- revival: boss battles (server/src/bossmode.ts): the boss window (this week's boss, the ranking, Fight) and the score after a fight.
-- An event's boss (event ~= 0) has the same window with a ranking of its own, and a short ranking on the event's page (EventPage).
-- Opened by C# (Revival.Game.BossMode: the lobby banner and the mode panel's card) with Boss.OpenWindow. Built with RevivalUI and the
-- Guild module's parts (avatars, buttons, the dialog frame). The score is the damage dealt.
Boss = Boss or {}
local M = Boss
local UI = RevivalUI

local PROTO = [[
syntax = "proto3";
package Protocol;
message BossRow { int32 rank = 1; int32 userId = 2; string name = 3; int32 score = 4; string avatarIcon = 5; string frameIcon = 6; }
message BossReward { int32 upTo = 1; int32 crystals = 2; int32 star = 3; int32 cosmic = 4; }
message request9140 { int32 event = 1; }
message response9140 { string boss = 1; string nameKey = 2; string role = 3; string floor = 4; int32 endTime = 5; int32 tries = 6; int32 maxTries = 7;
  int32 best = 8; int32 rank = 9; int32 players = 10; repeated BossRow rows = 11;
  int32 event = 12; repeated BossReward rewards = 13; int32 cleanse = 14; }
message request9141 { int32 event = 1; }
message response9141 { string err = 1; }
message response9142 { int32 score = 1; int32 best = 2; int32 record = 3; int32 rank = 4; int32 tries = 5; int32 event = 6; }
]]

local TEXTS = {
	en = { cleanse = ' This boss can remove its debuffs.', title = 'Boss Battle', fight = 'Fight', tries = 'Tries left today: %d/%d', ends = 'New boss in %s', best = 'Your best: %s  (rank %d)',
		noBest = "You haven't fought this boss yet", none = 'Nobody has fought this boss yet. Be the first!', damage = 'damage', rules = 'Rewards',
		ranking = 'Ranking', err_tries = 'No tries left today. Come back tomorrow!', err_busy = 'You are in a battle already.',
		err_deck = 'You need a full deck to fight.', dealt = 'Damage dealt', record = 'New best this week!', yourBest = 'Your best: %s', place = 'Rank %d',
		rank = 'Rank', others = 'Everyone else', d = 'd', h = 'h', m = 'min',
		info = "Fight with your current deck. The boss can't be defeated: deal as much damage as you can in 10 turns. From turn 6 it gets stronger every turn. Stun doesn't work on it. Your best fight of the week counts; rewards come by mail after Monday, 00:00 UTC.",
		eventEnds = 'Event ends in %s', eventRecord = 'New best!', err_over = 'This event is over.',
		eventInfo = "Fight with your current deck. The boss can't be defeated: deal as much damage as you can in 10 turns. From turn 6 it gets stronger every turn. Stun doesn't work on it. Your best fight of the event counts; rewards come by mail after the event." },
	de = { cleanse = ' Dieser Boss kann seine Debuffs bannen.', title = 'Bosskampf', fight = 'Kämpfen', tries = 'Versuche heute: %d/%d', ends = 'Neuer Boss in %s', best = 'Dein Bestwert: %s  (Platz %d)',
		noBest = 'Du hast noch nicht gegen diesen Boss gekämpft', none = 'Noch niemand hat gegen diesen Boss gekämpft. Sei der Erste!', damage = 'Schaden',
		rules = 'Belohnungen', ranking = 'Bestenliste', err_tries = 'Keine Versuche mehr heute. Komm morgen wieder!', err_busy = 'Du bist schon in einem Kampf.',
		err_deck = 'Du brauchst ein vollständiges Deck.', dealt = 'Verursachter Schaden', record = 'Neuer Wochenbestwert!', yourBest = 'Dein Bestwert: %s',
		place = 'Platz %d', rank = 'Platz', others = 'Alle anderen', d = ' T', h = ' Std', m = ' Min',
		info = 'Kämpfe mit deinem aktuellen Deck. Der Boss ist unbesiegbar: Richte in 10 Zügen so viel Schaden an wie möglich. Ab Zug 6 wird er jeden Zug stärker. Betäubung wirkt nicht. Dein bester Kampf der Woche zählt; Belohnungen kommen nach Montag, 00:00 UTC per Post.',
		eventEnds = 'Event endet in %s', eventRecord = 'Neuer Bestwert!', err_over = 'Dieses Event ist vorbei.',
		eventInfo = 'Kämpfe mit deinem aktuellen Deck. Der Boss ist unbesiegbar: Richte in 10 Zügen so viel Schaden an wie möglich. Ab Zug 6 wird er jeden Zug stärker. Betäubung wirkt nicht. Dein bester Kampf im Event zählt; Belohnungen kommen nach dem Event per Post.' },
	ja = { cleanse = 'このボスは自身のデバフを解除できます。', title = 'ボスバトル', fight = '挑戦', tries = '本日の残り回数：%d/%d', ends = '次のボスまで %s', best = '自己ベスト：%s（%d位）',
		noBest = 'まだこのボスに挑戦していません', none = 'まだ誰も挑戦していません。一番乗りしよう！', damage = 'ダメージ', rules = '報酬', ranking = 'ランキング',
		err_tries = '本日の挑戦回数を使い切りました。また明日！', err_busy = 'すでにバトル中です。', err_deck = '完成したデッキが必要です。', dealt = '与えたダメージ',
		record = '今週の自己ベスト更新！', yourBest = '自己ベスト：%s', place = '%d位', rank = '順位', others = 'その他の参加者', d = '日', h = '時間', m = '分',
		info = '現在のデッキで戦います。ボスは倒せません。10ターンでできるだけ多くのダメージを与えましょう。6ターン目から毎ターン強くなります。スタンは効きません。今週一番のバトルが記録され、報酬は月曜0:00（UTC）以降にメールで届きます。',
		eventEnds = 'イベント終了まで %s', eventRecord = '自己ベスト更新！', err_over = 'このイベントは終了しました。',
		eventInfo = '現在のデッキで戦います。ボスは倒せません。10ターンでできるだけ多くのダメージを与えましょう。6ターン目から毎ターン強くなります。スタンは効きません。イベント中で一番のバトルが記録され、報酬はイベント終了後にメールで届きます。' },
	zh = { cleanse = '该首领可以驱散自身的负面状态。', title = '首领战', fight = '挑战', tries = '今日剩余次数：%d/%d', ends = '下个首领：%s', best = '最佳：%s（第%d名）', noBest = '你还没有挑战过这个首领',
		none = '还没有人挑战过，来当第一个吧！', damage = '伤害', rules = '奖励', ranking = '排行', err_tries = '今日次数已用完，明天再来吧！', err_busy = '你已在战斗中。',
		err_deck = '需要完整的卡组。', dealt = '造成伤害', record = '本周新纪录！', yourBest = '最佳：%s', place = '第%d名', rank = '排名', others = '其他参与者', d = '天', h = '小时', m = '分',
		info = '使用当前卡组战斗。首领无法被击败：在10回合内尽可能造成伤害。第6回合起首领每回合变强。昏迷对其无效。取本周最佳成绩，奖励在周一00:00（UTC）后通过邮件发放。',
		eventEnds = '活动剩余：%s', eventRecord = '新纪录！', err_over = '活动已结束。',
		eventInfo = '使用当前卡组战斗。首领无法被击败：在10回合内尽可能造成伤害。第6回合起首领每回合变强。昏迷对其无效。取活动期间最佳成绩，奖励在活动结束后通过邮件发放。' },
	zht = { cleanse = '該首領可以驅散自身的負面狀態。', title = '首領戰', fight = '挑戰', tries = '今日剩餘次數：%d/%d', ends = '下個首領：%s', best = '最佳：%s（第%d名）', noBest = '你還沒有挑戰過這個首領',
		none = '還沒有人挑戰過，來當第一個吧！', damage = '傷害', rules = '獎勵', ranking = '排行', err_tries = '今日次數已用完，明天再來吧！', err_busy = '你已在戰鬥中。',
		err_deck = '需要完整的卡組。', dealt = '造成傷害', record = '本週新紀錄！', yourBest = '最佳：%s', place = '第%d名', rank = '排名', others = '其他參與者', d = '天', h = '小時', m = '分',
		info = '使用目前卡組戰鬥。首領無法被擊敗：在10回合內盡可能造成傷害。第6回合起首領每回合變強。昏迷對其無效。取本週最佳成績，獎勵在週一00:00（UTC）後透過郵件發放。',
		eventEnds = '活動剩餘：%s', eventRecord = '新紀錄！', err_over = '活動已結束。',
		eventInfo = '使用目前卡組戰鬥。首領無法被擊敗：在10回合內盡可能造成傷害。第6回合起首領每回合變強。昏迷對其無效。取活動期間最佳成績，獎勵在活動結束後透過郵件發放。' },
}
local ICONS = { 'Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_Diamond1.png', 120637, 120608 }

local INK, MUTED = Color.New(0.36, 0.19, 0.09, 1), Color.New(0.52, 0.34, 0.2, 1)
local GOOD = Color.New(0.2, 0.42, 0.12, 1)
local LEFT, CENTER, RIGHT = UnityEngine.TextAnchor.MiddleLeft, UnityEngine.TextAnchor.MiddleCenter, UnityEngine.TextAnchor.MiddleRight
local ART = 'Assets/HotRes/SglPic/SglPic_Event/SglPic_Event_'
local MEDAL = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_'

local function T(name) return UI.Pick(TEXTS, name) end
local function log(msg) UI.Log('Boss', msg) end
local function alive(x) return x ~= nil and not tolua.isnull(x) end
local function try(what, fn) local ok, err = pcall(fn) if not ok then log(what .. ': ' .. tostring(err)) end end

local function num(n)
	local s = tostring(math.floor(n or 0))
	local k
	repeat s, k = string.gsub(s, '^(%d+)(%d%d%d)', '%1,%2') until k == 0
	return s
end
local function left(secs)
	secs = math.max(0, secs)
	local d, h = math.floor(secs / 86400), math.floor(secs % 86400 / 3600)
	if d > 0 then return d .. T('d') .. ' ' .. h .. T('h') end
	return h .. T('h') .. ' ' .. math.floor(secs % 3600 / 60) .. T('m')
end
local function plain(s)
	local ok, r = pcall(function() return Revival.Game.NameBadges.Strip(s) end)
	return ok and r or s
end
local function sprite(path)
	local ok, sp = pcall(function() return Game.Manager.AssetBundleManager.Instance:LuaLoadSprite(path) end)
	return ok and sp or nil
end
-- the picture's own size (its sprite's; Rect has no Lua wrap)
local function native(box, i)
	i:SetNativeSize()
	local d = UI.RT(box).sizeDelta
	return d.x, d.y
end
local function image(parent, path, x, y, w, h)
	local sp = sprite(path)
	local box = UI.Box(parent, 'Image', x, y, w, h)
	local i = box.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	i.raycastTarget = false
	if sp ~= nil then i.sprite = sp else i.enabled = false end
	return box, i, sp ~= nil
end

-- ------------------------------------------------------------------------------------------------------------ window
function M.OpenWindow(event)
	try('open', function()
		if Guild:Parts() == nil then return end
		M:Close()
		M.event = event or 0
		M.page = 'ranking'
		M.layer = UI.Layer('RevivalBossWindow', 0.6, function() M:Close() end)
		local panel = UI.Clone(Guild.parts.frame, M.layer.transform, 'Panel')
		local frame = UI.Path(panel, 'Bg')
		for k = frame.childCount - 1, 0, -1 do
			local c = frame:GetChild(k)
			if c.name ~= '(txt)TextTitle' and c.name ~= 'BtnClose' then UnityEngine.Object.Destroy(c.gameObject) end
		end
		UI.RT(frame).sizeDelta = Vector2.New(1180, 640)
		local fb = frame.gameObject:AddComponent(typeof(UnityEngine.UI.Button)) -- a tap on the frame must not close it
		fb.transition = UnityEngine.UI.Selectable.Transition.None
		UI.SetText(frame, '(txt)TextTitle', T('title'))
		UI.OnClick(UI.Path(frame, 'BtnClose'), function() M:Close() end)
		M.frame = frame
		UI.Send(9140, 'Protocol.request9140', { event = M.event or 0 })
	end)
end

function M:Close()
	if alive(self.layer) then UnityEngine.Object.Destroy(self.layer) end
	self.layer, self.frame, self.body = nil, nil, nil
end

-- the boss over its scene
function M:Picture(parent, st, x, y, w, h)
	local box = UI.Box(parent, 'Picture', x, y, w, h)
	box.gameObject:AddComponent(UI.TypeOf('UnityEngine.UI.RectMask2D, UnityEngine.UI'))
	local f, fi, fs = image(box, ART .. 'Floor_' .. st.floor .. '.png', 0, 0, w, h)
	if fs then
		local fw, fh = native(f, fi)
		local k = math.max(w / fw, h / fh) * 1.06
		UI.RT(f).sizeDelta = Vector2.New(fw * k, fh * k)
		fi.color = Color.New(0.8, 0.8, 0.8, 1)
	end
	local r, ri, rs = image(box, ART .. 'Role_' .. st.role .. '.png', 0, 0, w, h)
	if rs then
		local rw, rh = native(r, ri)
		local k = h * 0.86 / rh
		UI.Place(r, 0, -h * 0.07, rw * k, rh * k)
	end
	UI.Rect(box, 'Shade', 0, -h / 2 + 40, w, 80, Color.New(0, 0, 0, 0.5))
	Guild:Label(box, UI.Text(st.nameKey) or '', 0, -h / 2 + 40, w - 20, 70, 40, Color.New(1, 0.9, 0.72, 1))
end

function M:Row(list, row, me)
	local it = UI.Item(list, 62, 640)
	UI.Rect(it, 'Bg', 0, 0, 640, 58, me and Color.New(1, 0.86, 0.5, 0.75) or Color.New(1, 0.95, 0.83, row.rank % 2 == 1 and 0.55 or 0.3))
	if row.rank <= 3 then
		local _, i = image(it, MEDAL .. ({ '1st', '2nd', '3rd' })[row.rank] .. 'icon.png', -285, 0, 50, 50)
		i.preserveAspect = true
	else
		Guild:Label(it, tostring(row.rank), -285, 0, 60, 50, 26, INK)
	end
	Guild:Avatar(UI.Box(it, 'Av', -222, 0, 50, 50), 46, row.avatarIcon, row.frameIcon, nil)
	local t = Guild:Label(it, plain(row.name), -20, 0, 320, 46, 26, INK, LEFT)
	t.resizeTextForBestFit = true
	t.resizeTextMinSize = 14
	t.resizeTextMaxSize = 26
	Guild:Label(it, num(row.score), 225, 0, 170, 46, 28, INK, RIGHT)
	UI.ProfileArea(it, 0, 0, 640, 58, row.userId, function() M:Close() end)
end

function M:Rewards(body)
	local L = Guild
	local info = T((self.event or 0) ~= 0 and 'eventInfo' or 'info')
	if (self.state.cleanse or 0) == 1 then info = info .. T('cleanse') end
	L:Label(body, info, 190, 112, 640, 140, 21, INK, LEFT)
	local first = 1
	for i, w in ipairs(self.state.rewards or {}) do
		local upTo = w.upTo or 0
		local r = { upTo > 0 and (first == upTo and tostring(upTo) or first .. '-' .. upTo) or nil, w.crystals or 0, w.star or 0, w.cosmic or 0 }
		first = upTo + 1
		local y = -10 - (i - 1) * 50
		UI.Rect(body, 'Bg', 190, y, 640, 46, Color.New(1, 0.95, 0.83, i % 2 == 1 and 0.55 or 0.3))
		L:Label(body, r[1] and (T('rank') .. ' ' .. r[1]) or T('others'), 20, y, 270, 44, 24, INK, LEFT)
		for k = 1, 3 do
			if r[k + 1] > 0 then
				local icon = ICONS[k]
				if type(icon) == 'number' then icon = self:ItemIcon(icon) end
				local _, im = image(body, icon or '', 200 + (k - 1) * 110, y, 40, 40)
				im.preserveAspect = true
				L:Label(body, 'x' .. r[k + 1], 258 + (k - 1) * 110, y, 70, 44, 24, INK, LEFT)
			end
		end
	end
end
function M:ItemIcon(id)
	local ok, path = pcall(function() return Game.Config.Cfg_Item_JsonReader.GetConfig(id).icon end)
	return ok and path or (id == 120608 and 'Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_DrawKey1.png' or 'Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_DrawKey2.png')
end

function M:Render()
	local st = self.state
	if not alive(self.frame) or st == nil then return end
	if alive(self.body) then UnityEngine.Object.Destroy(self.body) end
	self.body = UI.Box(self.frame, 'Body', 0, 0, 1180, 640).gameObject
	local b, L = self.body.transform, Guild
	self:Picture(b, st, -362, -28, 400, 526)
	-- right: when the week ends, my best, then the ranking or the rewards, then Fight
	local onRank = self.page == 'ranking'
	L:Label(b, string.format(T((self.event or 0) ~= 0 and 'eventEnds' or 'ends'), left((st.endTime or 0) - os.time())), 80, 215, 420, 36, 22, MUTED, LEFT)
	L:Button(b, onRank and T('rules') or T('ranking'), 425, 212, 170, 50, function()
		M.page = onRank and 'rewards' or 'ranking'
		M:Render()
	end)
	if onRank then
		local mine = (st.rank or 0) > 0
		L:Label(b, mine and string.format(T('best'), num(st.best), st.rank) or T('noBest'), 190, 168, 640, 40, 26, mine and GOOD or INK, LEFT)
		local list = UI.ScrollList(b, 190, -25, 640, 330, 4)
		for _, row in ipairs(st.rows or {}) do self:Row(list, row, row.rank == st.rank) end
		if #(st.rows or {}) == 0 then L:Label(b, T('none'), 190, 0, 600, 80, 24, MUTED) end
	else
		self:Rewards(b)
	end
	local can = (st.tries or 0) > 0
	L:Label(b, string.format(T('tries'), st.tries or 0, st.maxTries or 3), 60, -240, 380, 50, 26, can and INK or Color.New(0.65, 0.15, 0.1, 1), LEFT)
	local btn = L:Button(b, T('fight'), 400, -240, 220, 76, function()
		if not can then UI.Toast(T('err_tries')) return end
		-- the deck chooser first, as the other modes' Start (its Fight calls M.StartFight); clients from before 3.1.0-p1.108 have
		-- no Revival.Game.BossDeck and fight at once
		local ok = pcall(function() Revival.Game.BossDeck.Choose(T('title')) end)
		if not ok then M.StartFight() end
	end, true)
	if not can then Guild:Disable(btn) end
end

-- ------------------------------------------------------------------------------------------------------ event page
-- list: the (hidden) task list of the event page, 474 wide; the ranking goes in its place, the button below
function M.EventPage(list, event)
	try('event page', function()
		if Guild:Parts() == nil then return end
		M.pageList, M.pageEvent = list, event
		UI.Send(9140, 'Protocol.request9140', { event = event })
	end)
end

local function clearPage(list)
	local old = list.parent:Find('RevivalBossPage')
	if old ~= nil then old.name = 'gone' old.gameObject:SetActive(false) UnityEngine.Object.Destroy(old.gameObject) end
end

-- the page object goes on to another event
function M.LeaveEventPage(list)
	try('leave page', function()
		M.pageList, M.pageEvent = nil, nil
		if alive(list) then clearPage(list) end
	end)
end

function M:RenderPage(st)
	if not alive(self.pageList) then return end
	local parent = self.pageList.parent
	clearPage(self.pageList)
	local rt = UI.RT(self.pageList)
	local box = UI.Box(parent, 'RevivalBossPage', 0, 0, 640, 384)
	local b = UI.RT(box)
	b.anchorMin, b.anchorMax, b.pivot, b.anchoredPosition = rt.anchorMin, rt.anchorMax, rt.pivot, rt.anchoredPosition
	box.localScale = Vector3.New(0.74, 0.74, 1)
	local mine = (st.rank or 0) > 0
	UI.Rect(box, 'Bg', 0, 0, 660, 384, Color.New(1, 0.93, 0.8, 0.9))
	Guild:Label(box, mine and string.format(T('best'), num(st.best), st.rank) or T('noBest'), 0, 164, 620, 44, 27, mine and GOOD or INK)
	local list = UI.ScrollList(box, 0, -24, 640, 330, 4)
	for _, row in ipairs(st.rows or {}) do self:Row(list, row, row.rank == st.rank) end
	if #(st.rows or {}) == 0 then Guild:Label(box, T('none'), 0, -10, 600, 80, 26, MUTED) end
end

-- ------------------------------------------------------------------------------------------------------ result screen
-- the stats screen after a boss fight: the enemy's side has one card, the score goes next to it
function M.OnResultLayer(name, go)
	local r = M.result
	M.result = nil
	if r == nil or Guild:Parts() == nil then return end
	try('result', function()
		local box = UI.Box(go.transform, 'RevivalBossScore', 300, -10, 330, 260)
		local L = Guild
		L:Label(box, T('dealt'), 0, 90, 330, 40, 26, Color.New(1, 0.85, 0.7, 1))
		L:Label(box, num(r.score), 0, 30, 330, 80, 64, Color.New(1, 0.93, 0.6, 1))
		L:Label(box, r.record == 1 and T((r.event or 0) ~= 0 and 'eventRecord' or 'record') or string.format(T('yourBest'), num(r.best)), 0, -35, 330, 40, 24,
			r.record == 1 and Color.New(0.6, 1, 0.5, 1) or Color.New(1, 0.85, 0.7, 1))
		if (r.rank or 0) > 0 then L:Label(box, string.format(T('place'), r.rank), 0, -75, 330, 40, 26, Color.New(1, 0.85, 0.7, 1)) end
	end)
end

-- ------------------------------------------------------------------------------------------------------------ server
function M.OnState(retCode, tb)
	if retCode ~= 0 or tb == nil then
		if alive(M.layer) and (M.event or 0) ~= 0 then UI.Toast(T('err_over')) M:Close() end
		return
	end
	if (tb.event or 0) ~= 0 and M.pageEvent == tb.event then try('page', function() M:RenderPage(tb) end) end
	if (tb.event or 0) ~= (M.event or 0) then return end
	M.state = tb
	try('render', function() M:Render() end)
end
function M.StartFight()
	UI.Send(9141, 'Protocol.request9141', { event = M.event or 0 })
end
function M.OnFight(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	if (tb.err or '') ~= '' then
		UI.Toast(T('err_' .. tb.err))
		UI.Send(9140, 'Protocol.request9140', { event = M.event or 0 })
		return
	end
	M.result = nil
	pcall(function() Revival.Game.BossDeck.Close() end)
	M:Close()
end
function M.OnResult(retCode, tb)
	if retCode == 0 and tb ~= nil then M.result = tb end
end

function M:OnInit()
	if not UI.Proto(PROTO, 'revival_boss.proto', { [9140] = 'response9140', [9141] = 'response9141', [9142] = 'response9142' }) then return end
	UI.On('response9140', M.OnState)
	UI.On('response9141', M.OnFight)
	UI.On('response9142', M.OnResult)
	RevivalHooks.On('LayerEnter', 'UI_Battle_ResultInfoLayer_Prefab', M.OnResultLayer)
	log('ready')
end

headers = Boss -- Game:AddManager looks the manager up by the file name of its require path ('Socket/headers')
return Boss
