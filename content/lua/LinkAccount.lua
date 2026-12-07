-- revival: the Link Account window (Settings -> "Link Account"). Shows this save and whether it is linked to a Penumbra
-- account; "Link Account" opens the website with a one-time token, the player signs in there and the result comes back here
-- by itself. When the Penumbra account already has another save, both are shown and the player picks the one to keep.
-- Server: server/src/linkwindow.ts (messages 9110-9113).
-- The login screen has the same window before any save exists (OpenLogin; C# Revival.Game.PreLink does the HTTP there, as
-- there is no game session yet): sign in on the website, and the next start plays the Penumbra account's save, or a new save
-- that is linked from the start. Built with RevivalUI.lua from parts of the Settings prefab
-- (frame, title, close button, divider, labels, buttons), so it looks like the game.
--
-- How it gets into the game: cdn/build.py stores this file in the slot of the unused LuaSocket script socket/http.lua
-- (LUA_SLOTS); Module.lua adds 'Socket/http' to the managers after 'Socket/ftp' (RevivalUI).

LinkAccount = LinkAccount or {}
local M = LinkAccount
local UI = RevivalUI

local SETTINGS = 'Assets/HotRes/UI/UI_Common/UI_Common_Setting_Prefab.prefab'

local PROTO = [[
syntax = "proto3";
package Protocol;
message LinkSave { int32 userId = 1; string nickname = 2; int32 level = 3; int32 wins = 4; string ranked = 5; int32 heroes = 6; }
message request9110 { }
message response9110 { int32 linked = 1; string penumbraName = 2; int32 userId = 3; string nickname = 4; int32 level = 5;
  int32 pending = 6; LinkSave pendLinked = 7; LinkSave pendDevice = 8; int32 result = 9; string resultName = 10; }
message request9111 { }
message response9111 { string url = 1; }
message response9112 { int32 result = 1; string username = 2; }
message request9113 { int32 choice = 1; }
message response9113 { int32 ok = 1; string error = 2; }
]]

local TEXTS = {
	en = {
		title = 'Link Account', button = 'Link Account', thisSave = 'This save', penumbra = 'Penumbra account',
		notLinked = 'Not linked', linked = 'Linked', id = 'Game ID', lv = 'Lv',
		infoOff = 'Link this save to a Penumbra account to keep it when you change or lose your phone. The website opens: sign in, and this window updates by itself.',
		infoOn = 'This save is safe. On a new phone, tap Link Account and sign in with the same Penumbra account to continue here.',
		opening = 'Opening the website…', done = 'Account linked!', switched = 'Switching to your linked save…',
		chooseTitle = 'Your Penumbra account already has a save. Which one do you want to keep?',
		chooseWarn = 'The save you don\'t keep is removed and can\'t be played again.',
		linkedSave = 'Linked save', deviceSave = 'This phone\'s save', keep = 'Keep this one', wins = 'wins',
		already = 'This save is already linked to another Penumbra account.', failed = 'Something went wrong. Try again.',
		loginButton = 'Link Account',
		loginInfo = 'Sign in with your Penumbra account before you play. If it already has a save, you continue that save; if not, your new save is linked from the start. The website opens: sign in, and this window updates by itself.',
		signIn = 'Sign in', waiting = 'Waiting for the sign-in on the website…',
		loginLinked = 'Linked to %s. Close this window and tap the screen to start: your new save is linked from the start.',
		loginSwitched = 'Linked to %s. Close this window and tap the screen to start: you continue your save.',
		loginChoose = 'This phone already has a save and %s has another one. Close this window and start the game, then choose which to keep in Settings → Link Account.',
		loginAlready = 'This phone\'s save is already linked to another Penumbra account.',
		expired = 'The link expired. Close this window and tap Link Account again.',
	},
	de = {
		title = 'Account verknüpfen', button = 'Account verknüpfen', thisSave = 'Dieser Spielstand', penumbra = 'Penumbra-Account',
		notLinked = 'Nicht verknüpft', linked = 'Verknüpft', id = 'Spiel-ID', lv = 'Lv',
		infoOff = 'Verknüpfe diesen Spielstand mit einem Penumbra-Account, damit er erhalten bleibt, wenn du dein Handy wechselst oder verlierst. Die Website öffnet sich: Melde dich an, dieses Fenster aktualisiert sich von selbst.',
		infoOn = 'Dieser Spielstand ist sicher. Tippe auf einem neuen Handy auf Account verknüpfen und melde dich mit demselben Penumbra-Account an, um hier weiterzuspielen.',
		opening = 'Website wird geöffnet …', done = 'Account verknüpft!', switched = 'Wechsle zu deinem verknüpften Spielstand …',
		chooseTitle = 'Dein Penumbra-Account hat schon einen Spielstand. Welchen möchtest du behalten?',
		chooseWarn = 'Der andere Spielstand wird entfernt und kann nicht mehr gespielt werden.',
		linkedSave = 'Verknüpfter Spielstand', deviceSave = 'Spielstand dieses Handys', keep = 'Diesen behalten', wins = 'Siege',
		already = 'Dieser Spielstand ist schon mit einem anderen Penumbra-Account verknüpft.', failed = 'Etwas ist schiefgelaufen. Versuch es noch einmal.',
		loginButton = 'Account verknüpfen',
		loginInfo = 'Melde dich vor dem Spielen mit deinem Penumbra-Account an. Hat er schon einen Spielstand, spielst du ihn weiter; wenn nicht, ist dein neuer Spielstand von Anfang an verknüpft. Die Website öffnet sich: Melde dich an, dieses Fenster aktualisiert sich von selbst.',
		signIn = 'Anmelden', waiting = 'Warte auf die Anmeldung auf der Website …',
		loginLinked = 'Mit %s verknüpft. Schließe dieses Fenster und tippe auf den Bildschirm: Dein neuer Spielstand ist von Anfang an verknüpft.',
		loginSwitched = 'Mit %s verknüpft. Schließe dieses Fenster und tippe auf den Bildschirm: Du spielst deinen Spielstand weiter.',
		loginChoose = 'Dieses Handy hat schon einen Spielstand und %s einen anderen. Schließe dieses Fenster, starte das Spiel und wähle unter Einstellungen → Account verknüpfen, welchen du behältst.',
		loginAlready = 'Der Spielstand dieses Handys ist schon mit einem anderen Penumbra-Account verknüpft.',
		expired = 'Der Link ist abgelaufen. Schließe dieses Fenster und tippe erneut auf Account verknüpfen.',
	},
	zh = {
		title = '关联账号', button = '关联账号', thisSave = '当前存档', penumbra = 'Penumbra 账号',
		notLinked = '未关联', linked = '已关联', id = '游戏 ID', lv = 'Lv',
		infoOff = '将存档关联到 Penumbra 账号，换手机或丢失手机时也能保留进度。点击后会打开网页：登录即可，本窗口会自动更新。',
		infoOn = '存档已受保护。在新手机上点击“关联账号”并登录同一个 Penumbra 账号即可继续游戏。',
		opening = '正在打开网页…', done = '账号关联成功！', switched = '正在切换到已关联的存档…',
		chooseTitle = '你的 Penumbra 账号已有一个存档。要保留哪一个？',
		chooseWarn = '未保留的存档将被移除，无法再游玩。',
		linkedSave = '已关联的存档', deviceSave = '本机存档', keep = '保留这个', confirm = '再次点击确认', wins = '胜',
		already = '此存档已关联到另一个 Penumbra 账号。', failed = '出错了，请重试。',
		loginButton = '关联账号',
		loginInfo = '开始游戏前先登录 Penumbra 账号。如果账号已有存档，将继续该存档；没有的话，新存档从一开始就会关联。点击后会打开网页：登录即可，本窗口会自动更新。',
		signIn = '登录', waiting = '正在等待网页登录…',
		loginLinked = '已关联到 %s。关闭窗口后点击屏幕开始游戏：新存档从一开始就已关联。',
		loginSwitched = '已关联到 %s。关闭窗口后点击屏幕开始游戏：将继续你的存档。',
		loginChoose = '本机已有存档，而 %s 有另一个存档。关闭窗口后点击屏幕开始游戏，然后在 设置 → 关联账号 中选择保留哪一个。',
		loginAlready = '本机存档已关联到另一个 Penumbra 账号。',
		expired = '链接已过期。请关闭窗口并再次点击“关联账号”。',
	},
	zht = {
		title = '關聯帳號', button = '關聯帳號', thisSave = '目前存檔', penumbra = 'Penumbra 帳號',
		notLinked = '未關聯', linked = '已關聯', id = '遊戲 ID', lv = 'Lv',
		infoOff = '將存檔關聯到 Penumbra 帳號，換手機或遺失手機時也能保留進度。點擊後會開啟網頁：登入即可，本視窗會自動更新。',
		infoOn = '存檔已受保護。在新手機上點擊「關聯帳號」並登入同一個 Penumbra 帳號即可繼續遊戲。',
		opening = '正在開啟網頁…', done = '帳號關聯成功！', switched = '正在切換到已關聯的存檔…',
		chooseTitle = '你的 Penumbra 帳號已有一個存檔。要保留哪一個？',
		chooseWarn = '未保留的存檔將被移除，無法再遊玩。',
		linkedSave = '已關聯的存檔', deviceSave = '本機存檔', keep = '保留這個', confirm = '再次點擊確認', wins = '勝',
		already = '此存檔已關聯到另一個 Penumbra 帳號。', failed = '出錯了，請重試。',
		loginButton = '關聯帳號',
		loginInfo = '開始遊戲前先登入 Penumbra 帳號。如果帳號已有存檔，將繼續該存檔；沒有的話，新存檔從一開始就會關聯。點擊後會開啟網頁：登入即可，本視窗會自動更新。',
		signIn = '登入', waiting = '正在等待網頁登入…',
		loginLinked = '已關聯到 %s。關閉視窗後點擊畫面開始遊戲：新存檔從一開始就已關聯。',
		loginSwitched = '已關聯到 %s。關閉視窗後點擊畫面開始遊戲：將繼續你的存檔。',
		loginChoose = '本機已有存檔，而 %s 有另一個存檔。關閉視窗後點擊畫面開始遊戲，然後在 設定 → 關聯帳號 中選擇保留哪一個。',
		loginAlready = '本機存檔已關聯到另一個 Penumbra 帳號。',
		expired = '連結已過期。請關閉視窗並再次點擊「關聯帳號」。',
	},
	ja = {
		title = 'アカウント連携', button = 'アカウント連携', thisSave = 'このデータ', penumbra = 'Penumbraアカウント',
		notLinked = '未連携', linked = '連携済み', id = 'ゲームID', lv = 'Lv',
		infoOff = 'データをPenumbraアカウントに連携すると、機種変更や紛失の時もデータを引き継げます。Webサイトが開くのでログインしてください。この画面は自動で更新されます。',
		infoOn = 'データは保護されています。新しい端末で「アカウント連携」を押し、同じPenumbraアカウントでログインすると続きから遊べます。',
		opening = 'Webサイトを開いています…', done = '連携しました！', switched = '連携済みのデータに切り替えています…',
		chooseTitle = 'このPenumbraアカウントには別のデータがあります。どちらを残しますか？',
		chooseWarn = '残さなかったデータは削除され、遊べなくなります。',
		linkedSave = '連携済みのデータ', deviceSave = 'この端末のデータ', keep = 'こちらを残す', confirm = 'もう一度押して確定', wins = '勝',
		already = 'このデータは別のPenumbraアカウントに連携済みです。', failed = 'エラーが発生しました。もう一度お試しください。',
		loginButton = 'アカウント連携',
		loginInfo = '遊ぶ前にPenumbraアカウントでログインできます。アカウントにデータがあればその続きから、なければ新しいデータが最初から連携されます。Webサイトが開くのでログインしてください。この画面は自動で更新されます。',
		signIn = 'ログイン', waiting = 'Webサイトでのログインを待っています…',
		loginLinked = '%s に連携しました。画面を閉じてからタップして開始：新しいデータは最初から連携されています。',
		loginSwitched = '%s に連携しました。画面を閉じてからタップして開始：データの続きから遊べます。',
		loginChoose = 'この端末にはデータがあり、%s には別のデータがあります。画面を閉じてからタップして開始し、設定 → アカウント連携 でどちらを残すか選んでください。',
		loginAlready = 'この端末のデータは別のPenumbraアカウントに連携済みです。',
		expired = 'リンクの有効期限が切れました。画面を閉じて、もう一度「アカウント連携」を押してください。',
	},
}
local function T(name) return UI.Pick(TEXTS, name) end
local function log(msg) UI.Log('LinkAccount', msg) end

local CD_LINKED, CD_SWITCHED, CD_ALREADY, CD_CHOOSE = 160490, 160491, 160493, 160494
local GOLD = Color.New(1, 0.85, 0.55, 1)
local INK = Color.New(0.33, 0.17, 0.07, 1)
local MUTED = Color.New(0.45, 0.3, 0.18, 1)

-- --------------------------------------------------------------------------------------------- Settings button
-- The Settings button is the prefab's own BtnAccountLink: C# (UISettingsLayer, REVIVAL) shows it outside battles, labels it
-- with ButtonText and opens the window with OpenWindow.
function M.ButtonText() return T('button') end
function M.OpenWindow()
	local ok, err = pcall(M.Open, M)
	if not ok then log('open: ' .. tostring(err)) end
end

-- ----------------------------------------------------------------------------------------------------- window
function M:Close()
	if self.layer ~= nil and not tolua.isnull(self.layer) then UnityEngine.Object.Destroy(self.layer) end
	self.layer, self.body, self.mode = nil, nil, nil
end

-- the window's frame (title, close button), from the Settings prefab; false when the prefab is not available
function M:Frame(mode)
	self:Close()
	self.state = nil
	self.mode = mode
	local t = UI.Template(SETTINGS)
	if t == nil then return false end
	local bg = UI.Path(t.transform, 'Panel/Bg')
	self.parts = {
		label = UI.Path(bg, 'SliderMusic/(txt)Label'),
		button = UI.Path(bg, 'SDK/BtnUserCenter'),
	}
	self.layer = UI.Layer('RevivalLinkAccount', 0.6, nil)
	local panel = UI.Clone(UI.Path(t.transform, 'Panel'), self.layer.transform, 'Panel')
	local frame = UI.Path(panel, 'Bg')
	-- keep the frame, title, close button and divider; everything else goes
	local keep = { ['(txt)TextTitle'] = true, BtnClose = true }
	for k = frame.childCount - 1, 0, -1 do
		local c = frame:GetChild(k)
		if not keep[c.name] then UnityEngine.Object.Destroy(c.gameObject) end
	end
	UI.SetText(frame, '(txt)TextTitle', T('title'))
	UI.OnClick(UI.Path(frame, 'BtnClose'), function() M:Close() end)
	self.frame = frame
	return true
end

function M:Open()
	if not self:Frame('game') then return end
	self:Render(nil)
	UI.Send(9110, 'Protocol.request9110', {})
end

-- ------------------------------------------------------------------------------------- login screen (before a save)
-- C# (LoginLayer's account button -> Revival.Game.PreLink) calls these: LoginButtonText labels the button, OpenLogin(url)
-- opens the window once the server gave a link, LoginOpen tells PreLink to keep asking for the result, OnLoginResult(result,
-- username) shows it (-2: the server could not be reached, -1: the link expired).
function M.LoginButtonText() return T('loginButton') end
function M.LoginOpen() return M.mode == 'login' and M.layer ~= nil and not tolua.isnull(M.layer) end

function M.OpenLogin(url)
	local ok, err = pcall(function()
		if not M:Frame('login') then return end
		M.loginUrl = url
		M:RenderLogin(nil, '')
	end)
	if not ok then log('open login: ' .. tostring(err)) end
end

function M.OnLoginResult(result, username)
	local ok, err = pcall(function()
		if result == -2 then UI.Toast(T('failed')) return end
		if not M.LoginOpen() then return end
		M:RenderLogin(result, username or '')
	end)
	if not ok then log('login result: ' .. tostring(err)) end
end

function M:RenderLogin(result, username)
	local body = self:Clear()
	local L = self.parts.label
	local name = (username ~= nil and username ~= '') and username or T('penumbra')
	if result == nil then
		UI.Label(L, body, T('loginInfo'), 0, 60, 820, 200, 26, nil, INK)
		self:Button(body, T('signIn'), 0, -150, 320, function()
			UI.Toast(T('opening'))
			UI.OpenURL(M.loginUrl)
			M:RenderLogin(0, '')
		end)
		return
	end
	if result == 0 then
		UI.Label(L, body, T('loginInfo'), 0, 60, 820, 200, 26, nil, INK)
		UI.Label(L, body, T('waiting'), 0, -80, 820, 50, 24, nil, MUTED)
		self:Button(body, T('signIn'), 0, -170, 320, function() UI.OpenURL(M.loginUrl) end)
		return
	end
	local text, color = T('failed'), Color.New(0.6, 0.15, 0.1, 1)
	if result == CD_LINKED then text, color = string.format(T('loginLinked'), name), Color.New(0.2, 0.45, 0.15, 1)
	elseif result == CD_SWITCHED then text, color = string.format(T('loginSwitched'), name), Color.New(0.2, 0.45, 0.15, 1)
	elseif result == CD_CHOOSE then text, color = string.format(T('loginChoose'), name), INK
	elseif result == CD_ALREADY then text = T('loginAlready')
	elseif result == -1 then text = T('expired') end
	UI.Label(L, body, text, 0, 20, 820, 220, 28, nil, color)
	if result == CD_LINKED or result == CD_SWITCHED then UI.Toast(T('done')) end
end

function M:Clear()
	if self.body ~= nil and not tolua.isnull(self.body) then UnityEngine.Object.Destroy(self.body) end
	local go = UnityEngine.GameObject.New('Body')
	go:AddComponent(typeof(UnityEngine.RectTransform))
	go.transform:SetParent(self.frame, false)
	UI.Stretch(go.transform)
	self.body = go
	return go.transform
end

function M:Button(parent, str, x, y, w, fn)
	local b = UI.Clone(self.parts.button, parent, 'Btn')
	UI.Place(b, x, y, w or 300, 80)
	UI.SetText(b, '(txt)Text', str)
	local txt = UI.Path(b, '(txt)Text')
	if txt ~= nil then UI.Stretch(txt) end
	UI.OnClick(b, fn)
	return b
end

-- a player / account name on one line, shrunk to fit its 420-wide box
function M:Name(parent, str, x, y)
	local tr, t = UI.Label(self.parts.label, parent, str, x, y, 420, 50, 32, nil, INK)
	t.horizontalOverflow = UI.Enum('UnityEngine.HorizontalWrapMode, UnityEngine.TextRenderingModule', 'Overflow')
	t.resizeTextForBestFit = true
	t.resizeTextMinSize = 16
	t.resizeTextMaxSize = 32
	t.verticalOverflow = UI.Enum('UnityEngine.VerticalWrapMode, UnityEngine.TextRenderingModule', 'Truncate')
	t.horizontalOverflow = UI.Enum('UnityEngine.HorizontalWrapMode, UnityEngine.TextRenderingModule', 'Wrap')
	return tr, t
end

function M:SaveBox(parent, s, x, title, choice)
	local L = self.parts.label
	UI.Label(L, parent, title, x, 112, 400, 50, 26, nil, MUTED)
	if s ~= nil then
		self:Name(parent, s.nickname or '', x, 62)
		UI.Label(L, parent, T('lv') .. ' ' .. tostring(s.level) .. '  ·  ' .. tostring(s.wins) .. ' ' .. T('wins') .. '  ·  ' .. (s.ranked or ''), x, 18, 420, 40, 22, nil, MUTED)
		UI.Label(L, parent, T('id') .. ' ' .. tostring(s.userId), x, -18, 420, 40, 22, nil, MUTED)
	end
	-- removing a save can't be undone: the first tap only arms the button
	local b
	b = self:Button(parent, T('keep'), x, -95, 280, function()
		if self.armed ~= choice then
			self.armed = choice
			UI.SetText(b, '(txt)Text', T('confirm'))
			return
		end
		self.armed = nil
		UI.Send(9113, 'Protocol.request9113', { choice = choice })
	end)
end

function M:Render(st)
	if self.frame == nil or tolua.isnull(self.frame) then return end
	local body = self:Clear()
	local L = self.parts.label
	if st == nil then return end
	self.armed = nil
	if (st.pending or 0) == 1 then
		UI.Label(L, body, T('chooseTitle'), 0, 185, 860, 60, 26, nil, INK)
		self:SaveBox(body, st.pendLinked, -230, T('linkedSave'), 1)
		self:SaveBox(body, st.pendDevice, 230, T('deviceSave'), 2)
		UI.Label(L, body, T('chooseWarn'), 0, -205, 860, 50, 22, nil, Color.New(0.6, 0.15, 0.1, 1))
		return
	end
	local linked = (st.linked or 0) == 1
	UI.Label(L, body, T('thisSave'), -230, 165, 400, 50, 26, nil, MUTED)
	self:Name(body, st.nickname or '', -230, 112)
	UI.Label(L, body, T('lv') .. ' ' .. tostring(st.level or 0) .. '  ·  ' .. T('id') .. ' ' .. tostring(st.userId or 0), -230, 62, 420, 40, 22, nil, MUTED)
	UI.Label(L, body, T('penumbra'), 230, 165, 400, 50, 26, nil, MUTED)
	local name = linked and ((st.penumbraName ~= nil and st.penumbraName ~= '') and st.penumbraName or T('linked')) or T('notLinked')
	local _, nt = self:Name(body, name, 230, 112)
	nt.color = linked and Color.New(0.2, 0.45, 0.15, 1) or Color.New(0.7, 0.35, 0.1, 1)
	UI.Label(L, body, linked and T('infoOn') or T('infoOff'), 0, -45, 820, 120, 24, nil, INK)
	if not linked then
		self:Button(body, T('button'), 0, -190, 320, function()
			UI.Toast(T('opening'))
			UI.Send(9111, 'Protocol.request9111', {})
		end)
	end
end

-- ------------------------------------------------------------------------------------------------------ server
local function sameState(a, b)
	if a == nil or b == nil then return false end
	return a.linked == b.linked and a.penumbraName == b.penumbraName and a.pending == b.pending and a.nickname == b.nickname
		and a.level == b.level
end

function M.OnState(retCode, tb)
	if retCode ~= 0 or tb == nil or M.mode == 'login' then return end
	if (tb.result or 0) ~= 0 then M.ShowResult(tb.result) end
	if sameState(M.state, tb) and M.body ~= nil and not tolua.isnull(M.body) then return end -- the poll: redraw on change only
	M.state = tb
	pcall(M.Render, M, tb)
end

function M.OnURL(retCode, tb)
	if retCode ~= 0 or tb == nil or tb.url == nil or tb.url == '' then UI.Toast(T('failed')) return end
	UI.OpenURL(tb.url)
end

function M.OnResult(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.ShowResult(tb.result or 0)
	if M.layer ~= nil and not tolua.isnull(M.layer) then UI.Send(9110, 'Protocol.request9110', {}) end
end

function M.ShowResult(r)
	if r == CD_LINKED then UI.Toast(T('done'))
	elseif r == CD_SWITCHED then UI.Toast(T('switched'))
	elseif r == CD_ALREADY then UI.Toast(T('already'))
	elseif r ~= CD_CHOOSE then UI.Toast(T('failed')) end
end

function M.OnChoice(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	if (tb.ok or 0) == 1 then
		UI.Toast(T('done'))
		M:Close()
	else
		UI.Toast(tb.error ~= nil and tb.error ~= '' and tb.error or T('failed'))
		UI.Send(9110, 'Protocol.request9110', {})
	end
end

function M:OnInit()
	if not UI.Proto(PROTO, 'revival_linkaccount.proto', { [9110] = 'response9110', [9111] = 'response9111', [9112] = 'response9112', [9113] = 'response9113' }) then return end
	UI.On('response9110', M.OnState)
	UI.On('response9111', M.OnURL)
	UI.On('response9112', M.OnResult)
	UI.On('response9113', M.OnChoice)
	self.ticks = 0
	self.timer = Timer.New(function()
		-- while the window is open, ask for the state every 3 s: the link is finished on the website, usually while the game was
		-- in the background (and disconnected), so a push alone could be missed
		M.ticks = M.ticks + 1
		if M.mode == 'game' and M.layer ~= nil and not tolua.isnull(M.layer) and M.ticks % 10 == 0 then UI.Send(9110, 'Protocol.request9110', {}) end
	end, 0.3, -1, true)
	self.timer:Start()
	log('ready')
end

http = LinkAccount -- Game:AddManager looks the manager up by the file name of its require path ('Socket/http')
return LinkAccount
