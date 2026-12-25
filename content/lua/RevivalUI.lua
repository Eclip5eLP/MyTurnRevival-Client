-- revival: shared helpers for the revival's Lua-built UI (Link Account window, Guilds) and the development Lua console.
--
-- How it gets into the game: cdn/build.py stores this file in the slot of the unused LuaSocket script socket/ftp.lua
-- (LUA_SLOTS), our Module.lua adds 'Socket/ftp' to the managers (before the modules that use it), so Game:AddManager loads it
-- at boot and calls OnInit. Other modules use the global RevivalUI.
--
-- Helpers (all pcall-safe where they touch C#):
--   RevivalUI.Log(tag, msg)                         Debugger.Log with a [tag]
--   RevivalUI.Proto(text, name, { [id] = 'responseN' })   load a .proto text and map message ids to names
--   RevivalUI.On('responseN', fn)                   register a response / push handler (fn(retCode, tb)) once
--   RevivalUI.Send(id, 'Protocol.requestN', tbl)    encode and send
--   RevivalUI.Text(key)                             Cfg_Language text in the client language (nil when missing)
--   RevivalUI.Lang()                                'zh' | 'zht' | 'ja' | 'en' (the client's text language)
--   RevivalUI.Find(names) / Child(tr, name) / SetText(tr, name, s) / StripLang(tr)
--   RevivalUI.OnClick(button, fn)                   replace a Button's whole click event (persistent C# listeners too)
--   RevivalUI.Toast(s)                              the game's toast
--   RevivalUI.OpenURL(url)
--
-- Development console (server/src/devlua.ts, tools/devlua.py): push 9199 {id, code} runs `code` here and answers request9199
-- {id, out}. Only a server started with MT_DEV_EVAL=1 (the local pc/dev.py server) ever sends 9199.

RevivalUI = RevivalUI or {}
local M = RevivalUI

-- ------------------------------------------------------------------------------------------------------------ hooks
-- RevivalHooks: events from C# (native/Assets/Game/Revival/LuaHooks.cs), so a module can change a screen the moment it opens
-- instead of polling for it:
--   RevivalHooks.On(event, layerName or nil, fn)   fn(name, gameObject); returns a handle for RevivalHooks.Off(handle)
--   events: LayerEnter (set up, not drawn yet), LayerPause, LayerResume, LayerExit, LayerDestroy, SceneLoaded (go = nil)
--   layerName: the prefab name, e.g. 'UI_Lobby_Main_Prefab', 'UI_Common_Setting_Prefab'; nil = every layer
-- Each handler runs in a pcall: one broken module does not stop the others or the game.
RevivalHooks = RevivalHooks or { handlers = {} }
local H = RevivalHooks

function H.On(event, name, fn)
	local list = H.handlers[event]
	if list == nil then list = {} H.handlers[event] = list end
	local handle = { event = event, name = name, fn = fn }
	list[#list + 1] = handle
	return handle
end

function H.Off(handle)
	local list = handle and H.handlers[handle.event]
	if list == nil then return end
	for i = #list, 1, -1 do
		if list[i] == handle then table.remove(list, i) end
	end
end

function H.Fire(event, name, go)
	local list = H.handlers[event]
	if list == nil then return end
	for i = 1, #list do
		local h = list[i]
		if h ~= nil and (h.name == nil or h.name == name) then
			local ok, err = pcall(h.fn, name, go)
			if not ok then pcall(Debugger.Log, '[RevivalHooks] ' .. event .. ' ' .. tostring(name) .. ': ' .. tostring(err)) end
		end
	end
end

local PROTO = [[
syntax = "proto3";
package Protocol;
message request9199 { int32 id = 1; string out = 2; }
message response9199 { int32 id = 1; string code = 2; }
]]

function M.Log(tag, msg)
	pcall(Debugger.Log, '[' .. tostring(tag) .. '] ' .. tostring(msg))
end
local function log(msg) M.Log('RevivalUI', msg) end

function M.Proto(text, name, ids)
	local ok, err = pcall(function()
		local protoc = require 'protoc'
		protoc.new():load(text, name)
	end)
	if not ok then log('proto ' .. tostring(name) .. ': ' .. tostring(err)) return false end
	for id, msg in pairs(ids or {}) do PBID2Name[id] = msg end
	return true
end

function M.On(msg, fn)
	if g_MsgCallback[msg] == nil then Net:Register(msg, fn) end
end

function M.Send(id, msg, tbl)
	local data = require('pb').encode(msg, tbl or {})
	Tools.Singleton_Game_Manager_PBNetMgr.Ref():LuaSendMessage(id, data, nil, false)
end

-- ------------------------------------------------------------------------------------------------------------ text
local PROBE_KEY = 'UI_Battle_ResultInfoLayer_Prefab_5' -- "Ranked" in the four Cfg_Language columns
local PROBE = { ['排位赛'] = 'zh', ['排位賽'] = 'zht', ['ランク戦'] = 'ja' }

function M.Text(key)
	local ok, s = pcall(Game.Manager.LanguageMgr.Language, key)
	if ok and s ~= nil and s ~= '' and s ~= key then return s end
	return nil
end

function M.Lang()
	-- Cfg_Language row RevivalLang (content/cfg_patches): the column's own name, whatever languages there are
	return M.Text('RevivalLang') or PROBE[M.Text(PROBE_KEY) or ''] or 'en'
end

-- a text from a { en = {...}, zh = {...}, ... } table in the client language, English as the fallback
function M.Pick(texts, name)
	local t = texts[M.Lang()] or texts.en
	return t[name] or texts.en[name] or name
end

-- --------------------------------------------------------------------------------------------------------- objects
function M.Find(names)
	for _, n in ipairs(names) do
		local go = UnityEngine.GameObject.Find(n)
		if go ~= nil then return go end
	end
	return nil
end

-- direct child by name; the client renames some objects at runtime ('Text' -> 'Text_AutoReSize'), so name .. '_*' counts too
function M.Child(tr, name)
	if tr == nil then return nil end
	local c = tr:Find(name)
	if c ~= nil then return c end
	local prefix = name .. '_'
	for k = 0, tr.childCount - 1 do
		local x = tr:GetChild(k)
		if string.sub(x.name, 1, #prefix) == prefix then return x end
	end
	return nil
end

-- a path of M.Child steps ('Panel/Bg/Text')
function M.Path(tr, path)
	for part in string.gmatch(path, '[^/]+') do
		tr = M.Child(tr, part)
		if tr == nil then return nil end
	end
	return tr
end

function M.SetText(tr, name, str)
	local t = name and M.Path(tr, name) or tr
	if t == nil then return end
	local txt = t:GetComponent(typeof(UnityEngine.UI.Text))
	if txt ~= nil and txt.text ~= str then txt.text = str end
end

-- LanguageTextTools (no tolua wrap) writes its language text into the Text again and again: remove it from tr and its children
function M.StripLang(tr)
	local comps = tr.gameObject:GetComponentsInChildren(typeof(UnityEngine.MonoBehaviour), true)
	for i = 0, comps.Length - 1 do
		local c = comps[i]
		if c ~= nil and string.find(tostring(c), 'LanguageTextTools', 1, true) then UnityEngine.Object.Destroy(c) end
	end
end

-- replace the button's whole click event: RemoveAllListeners keeps the C# (persistent) listeners, a new event drops them
function M.OnClick(btn, fn)
	if btn == nil then return end
	btn = btn:GetComponent(typeof(UnityEngine.UI.Button)) -- a Transform, GameObject or the Button itself
	if btn == nil then return end
	btn.onClick = UnityEngine.UI.Button.ButtonClickedEvent.New()
	btn.onClick:AddListener(function()
		local ok, err = pcall(fn)
		if not ok then log('click: ' .. tostring(err)) end
	end)
end

-- the game's toast; its panel is a root canvas of its own at order 0, under our screens: lifted above them
function M.Toast(s)
	pcall(Tools.ToastManage.MakeUIText, s)
	pcall(function()
		local go = UnityEngine.GameObject.Find('UI_Common_Toast_ToastPanel_Prefab(Clone)')
		if go == nil then return end
		local cv = go:GetComponent(typeof(UnityEngine.Canvas))
		if cv ~= nil and cv.sortingOrder < 30000 then cv.sortingOrder = 30000 end
	end)
end

-- a player's profile (C# Revival.Game.ProfileTap; the server's user id). It opens above our screens; closeFn closes ours when a profile
-- is open below them already (the guild opened from a profile): the new one takes the old one's place, under our screen
function M.Profile(userId, closeFn)
	if (userId or 0) < 10000 then return end
	if closeFn ~= nil and M.Find({ 'UI_Lobby_MainProfileLayer_Prefab', 'UI_Lobby_MainProfileLayer_Prefab(Clone)' }) ~= nil then closeFn() end
	local ok, err = pcall(function() Revival.Game.ProfileTap.Open(userId) end)
	if not ok then log('profile: ' .. tostring(err)) end
end
-- an invisible button of w x h at x, y in parent that opens it
function M.ProfileArea(parent, x, y, w, h, userId, closeFn)
	if (userId or 0) < 10000 then return end
	local b, im = M.Rect(parent, 'ProfileTap', x, y, w, h, Color.New(1, 1, 1, 0))
	im.raycastTarget = true
	local btn = b.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
	btn.transition = UnityEngine.UI.Selectable.Transition.None
	M.OnClick(btn, function() M.Profile(userId, closeFn) end)
	return b
end

function M.OpenURL(url)
	pcall(UnityEngine.Application.OpenURL, url)
end

-- ------------------------------------------------------------------------------------------------- building UI
-- Our screens are built from parts of the game's own prefabs. AssetBundleManager.LuaLoadPrefabNotPool returns a live copy
-- (its C# Awake has run, Start has not): it is switched off at once, parked under a hidden holder, and its C# screen logic
-- (Game.* MonoBehaviours other than plain helpers) is removed, so only the look is left. Parts are cloned from there.
local KEEP_CS = { ['Tools.UIResolutionAdapt'] = true, ['Tools.AutoScaleText'] = true }

function M.TypeOf(fullName)
	local ok, t = pcall(function() return System.Type.GetType(fullName) end)
	if ok then return t end
	return nil
end

-- an enum value of a type without a tolua wrap (by assembly-qualified name), e.g. HorizontalWrapMode.Wrap
M.enums = M.enums or {}
function M.Enum(typeName, value)
	local key = typeName .. '.' .. value
	if M.enums[key] == nil then M.enums[key] = System.Enum.Parse(M.TypeOf(typeName), value) end
	return M.enums[key]
end

function M.Holder()
	if M.holder ~= nil and not tolua.isnull(M.holder) then return M.holder end
	local go = UnityEngine.GameObject.New('RevivalUI_Templates')
	go:SetActive(false)
	UnityEngine.Object.DontDestroyOnLoad(go)
	M.holder = go
	return go
end

-- remove C# screen logic from a (switched off) copy: Game.* / Tools.* behaviours except KEEP_CS and LanguageTextTools'
-- relatives are dropped; UnityEngine ones stay
function M.StripCS(go)
	local comps = go:GetComponentsInChildren(typeof(UnityEngine.MonoBehaviour), true)
	for i = 0, comps.Length - 1 do
		local c = comps[i]
		if c ~= nil then
			local tn = tostring(c:GetType())
			if not string.find(tn, '^UnityEngine') and not KEEP_CS[tn] then UnityEngine.Object.DestroyImmediate(c) end
		end
	end
end

M.templates = M.templates or {}
function M.Template(path)
	local t = M.templates[path]
	if t ~= nil and not tolua.isnull(t) then return t end
	local ok, go = pcall(function() return Game.Manager.AssetBundleManager.Instance:LuaLoadPrefabNotPool(path) end)
	if not ok or go == nil then log('template ' .. path .. ': ' .. tostring(go)) return nil end
	go:SetActive(false)
	go.transform:SetParent(M.Holder().transform, false)
	M.StripCS(go)
	M.templates[path] = go
	return go
end

-- a copy of `tr` (any transform, e.g. a template part) under `parent`, keeping its local layout
function M.Clone(tr, parent, name)
	local go = UnityEngine.Object.Instantiate(tr.gameObject)
	go.transform:SetParent(parent, false)
	if name ~= nil then go.name = name end
	go:SetActive(true)
	return go.transform
end

function M.RT(tr) return tr:GetComponent(typeof(UnityEngine.RectTransform)) end

function M.Place(tr, x, y, w, h)
	local rt = M.RT(tr)
	rt.anchorMin = Vector2.New(0.5, 0.5)
	rt.anchorMax = Vector2.New(0.5, 0.5)
	rt.anchoredPosition = Vector2.New(x, y)
	if w ~= nil then rt.sizeDelta = Vector2.New(w, h) end
end

function M.Stretch(tr)
	local rt = M.RT(tr)
	rt.anchorMin = Vector2.New(0, 0)
	rt.anchorMax = Vector2.New(1, 1)
	rt.offsetMin = Vector2.New(0, 0)
	rt.offsetMax = Vector2.New(0, 0)
end

-- a Text copy styled from `tmpl` (a Text part) with new text, size, alignment and colour
function M.Label(tmpl, parent, str, x, y, w, h, size, align, color)
	local tr = M.Clone(tmpl, parent, 'Label')
	for k = tr.childCount - 1, 0, -1 do UnityEngine.Object.Destroy(tr:GetChild(k).gameObject) end
	M.Place(tr, x, y, w, h)
	local t = tr:GetComponent(typeof(UnityEngine.UI.Text))
	t.text = str
	if size ~= nil then t.fontSize = size end
	t.alignment = align or UnityEngine.TextAnchor.MiddleCenter
	if color ~= nil then t.color = color end
	t.horizontalOverflow = M.Enum('UnityEngine.HorizontalWrapMode, UnityEngine.TextRenderingModule', 'Wrap')
	t.verticalOverflow = M.Enum('UnityEngine.VerticalWrapMode, UnityEngine.TextRenderingModule', 'Overflow')
	return tr, t
end

-- a plain rectangle (Image without sprite) in a colour: bars, plates, dividers
function M.Rect(parent, name, x, y, w, h, color)
	local go = UnityEngine.GameObject.New(name or 'Rect')
	go:AddComponent(typeof(UnityEngine.RectTransform))
	go.transform:SetParent(parent, false)
	M.Place(go.transform, x, y, w, h)
	local img = go:AddComponent(typeof(UnityEngine.UI.Image))
	img.color = color or Color.New(0, 0, 0, 0.3)
	img.raycastTarget = false
	return go.transform, img
end

-- an empty RectTransform box
function M.Box(parent, name, x, y, w, h)
	local go = UnityEngine.GameObject.New(name or 'Box')
	go:AddComponent(typeof(UnityEngine.RectTransform))
	go.transform:SetParent(parent, false)
	M.Place(go.transform, x, y, w, h)
	return go.transform
end

-- a progress bar: dark track and a fill from the left (0..1)
function M.Bar(parent, x, y, w, h, value, fillColor)
	local track = M.Rect(parent, 'Bar', x, y, w, h, Color.New(0.16, 0.08, 0.03, 0.85))
	local fill, img = M.Rect(track, 'Fill', 0, 0, w, h, fillColor or Color.New(0.95, 0.72, 0.25, 1))
	local rt = M.RT(fill)
	rt.anchorMin = Vector2.New(0, 0)
	rt.anchorMax = Vector2.New(math.max(0, math.min(1, value or 0)), 1)
	rt.offsetMin = Vector2.New(0, 0)
	rt.offsetMax = Vector2.New(0, 0)
	return track, img
end

-- a vertical scrolling list at x, y (w x h); returns the content transform to fill (children laid out top to bottom with
-- `spacing`; each child needs a LayoutElement height or its own size). Mask + ScrollRect are wrapped; the layout parts too.
function M.ScrollList(parent, x, y, w, h, spacing)
	local view = M.Box(parent, 'Scroll', x, y, w, h)
	local vimg = view.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	vimg.color = Color.New(1, 1, 1, 0.004) -- catches drags; the Mask needs a graphic
	local mask = view.gameObject:AddComponent(typeof(UnityEngine.UI.Mask))
	mask.showMaskGraphic = false
	local content = M.Box(view, 'Content', 0, 0, w, h)
	local crt = M.RT(content)
	crt.anchorMin = Vector2.New(0, 1)
	crt.anchorMax = Vector2.New(1, 1)
	crt.pivot = Vector2.New(0.5, 1)
	crt.anchoredPosition = Vector2.New(0, 0)
	crt.sizeDelta = Vector2.New(0, 0)
	local vl = content.gameObject:AddComponent(typeof(UnityEngine.UI.VerticalLayoutGroup))
	vl.spacing = spacing or 8
	vl.childAlignment = UnityEngine.TextAnchor.UpperCenter
	vl.childControlHeight = false
	vl.childControlWidth = false
	vl.childForceExpandHeight = false
	vl.childForceExpandWidth = false
	local fit = content.gameObject:AddComponent(typeof(UnityEngine.UI.ContentSizeFitter))
	fit.verticalFit = M.Enum('UnityEngine.UI.ContentSizeFitter+FitMode, UnityEngine.UI', 'PreferredSize')
	local sr = view.gameObject:AddComponent(typeof(UnityEngine.UI.ScrollRect))
	sr.content = crt
	sr.horizontal = false
	sr.vertical = true
	sr.movementType = M.Enum('UnityEngine.UI.ScrollRect+MovementType, UnityEngine.UI', 'Elastic')
	sr.scrollSensitivity = 30
	return content, sr
end

-- a list item of height h for a ScrollList (its width is the list's)
function M.Item(content, h, w)
	local tr = M.Box(content, 'Item', 0, 0, w or M.RT(content.parent).sizeDelta.x, h)
	local le = tr.gameObject:AddComponent(typeof(UnityEngine.UI.LayoutElement))
	le.preferredHeight = h
	le.minHeight = h
	return tr
end

-- the top sorting order among the open screens (each screen is a Canvas child of the root canvas, 10 apart)
function M.TopOrder()
	local root = Game.UI.UIMgr.LayerManager.GetInstance():GetRootCanvas()
	local top = 0
	for k = 0, root.childCount - 1 do
		local c = root:GetChild(k)
		local cv = c:GetComponent(typeof(UnityEngine.Canvas))
		if cv ~= nil and cv.overrideSorting and cv.sortingOrder > top and string.sub(c.name, 1, 7) ~= 'Revival' then top = cv.sortingOrder end
	end
	return top
end

-- a new screen of our own on top of everything: full-screen dim (taps on it call onBack, if given) with its own Canvas and
-- GraphicRaycaster (no tolua wrap: added by type name), like the game's layers
function M.Layer(name, dim, onBack)
	local root = Game.UI.UIMgr.LayerManager.GetInstance():GetRootCanvas()
	local go = UnityEngine.GameObject.New(name)
	go.layer = root.gameObject.layer
	go:AddComponent(typeof(UnityEngine.RectTransform))
	go.transform:SetParent(root, false)
	M.Stretch(go.transform)
	local cv = go:AddComponent(typeof(UnityEngine.Canvas))
	cv.overrideSorting = true
	-- +5, not +10: a screen the game opens later (the award popup, a dialog) gets the next step of 10 and lands on top of ours;
	-- and above our own open layers (a dialog over our screen: the same order let taps through to the screen below)
	local order = M.TopOrder() + 5
	for k = 0, root.childCount - 1 do
		local c = root:GetChild(k)
		local ocv = c:GetComponent(typeof(UnityEngine.Canvas))
		if ocv ~= nil and c.gameObject ~= go and string.sub(c.name, 1, 7) == 'Revival' and ocv.sortingOrder >= order then order = ocv.sortingOrder + 1 end
	end
	cv.sortingOrder = order
	local gr = M.TypeOf('UnityEngine.UI.GraphicRaycaster, UnityEngine.UI')
	if gr ~= nil then go:AddComponent(gr) end
	local img = go:AddComponent(typeof(UnityEngine.UI.Image))
	img.color = Color.New(0, 0, 0, dim or 0.6)
	if onBack ~= nil then
		local b = go:AddComponent(typeof(UnityEngine.UI.Button))
		b.transition = UnityEngine.UI.Selectable.Transition.None
		M.OnClick(b, onBack)
	end
	return go
end

-- ------------------------------------------------------------------------------------------------- dev console
local function dump(v, depth)
	depth = depth or 0
	local t = type(v)
	if t == 'string' then return v end
	if t ~= 'table' or depth > 2 then return tostring(v) end
	local parts = {}
	for k, x in pairs(v) do
		parts[#parts + 1] = tostring(k) .. '=' .. dump(x, depth + 1)
		if #parts > 60 then parts[#parts + 1] = '...' break end
	end
	return '{' .. table.concat(parts, ', ') .. '}'
end

function M.OnEval(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	local lines = {}
	local env = setmetatable({ out = function(...)
		local a = {}
		for i = 1, select('#', ...) do a[#a + 1] = dump((select(i, ...))) end
		lines[#lines + 1] = table.concat(a, '\t')
	end }, { __index = _G, __newindex = _G })
	local fn, err = loadstring(tb.code or '', 'devlua')
	if fn == nil then
		lines[#lines + 1] = 'compile: ' .. tostring(err)
	else
		setfenv(fn, env)
		local res = { pcall(fn) }
		if not res[1] then
			lines[#lines + 1] = 'error: ' .. tostring(res[2])
		else
			for i = 2, #res do lines[#lines + 1] = dump(res[i]) end
		end
	end
	M.Send(9199, 'Protocol.request9199', { id = tb.id, out = table.concat(lines, '\n') })
end

-- the tree under a transform as text (dev console: out(RevivalUI.Tree(go.transform, 3)))
function M.Tree(tr, depth, ind)
	ind = ind or ''
	depth = depth or 2
	local s = ind .. tr.name .. (tr.gameObject.activeSelf and '' or ' (off)')
	local lines = { s }
	if depth > 0 then
		for k = 0, tr.childCount - 1 do lines[#lines + 1] = M.Tree(tr:GetChild(k), depth - 1, ind .. '  ') end
	end
	return table.concat(lines, '\n')
end

-- ------------------------------------------------------------------------------------------------ small UI fixes
-- Long English names in labels the layout sized for short Chinese ones. FitWidth scales a label down to `room` (its own units) and
-- shifts it so the edge it hangs from stays put (keepRight: the right edge, else the left one); back to full size when it fits.
M.fitBase = M.fitBase or setmetatable({}, { __mode = 'k' })
function M.FitWidth(tr, room, keepRight)
	local rt = M.RT(tr)
	local w = rt.sizeDelta.x
	local s = (w > room and room > 40) and room / w or 1
	if math.abs(tr.localScale.x - s) <= 0.001 then return end
	local base = M.fitBase[tr]
	if base == nil then base = rt.anchoredPosition; M.fitBase[tr] = base end
	tr.localScale = Vector3.New(s, s, 1)
	local shift = keepRight and (1 - rt.pivot.x) * w * (1 - s) or -rt.pivot.x * w * (1 - s)
	rt.anchoredPosition = Vector2.New(base.x + shift, base.y)
end
local function edges(tr)
	local rt = M.RT(tr)
	local w = rt.sizeDelta.x * tr.lossyScale.x
	local l = tr.position.x - rt.pivot.x * w
	return l, l + w
end

-- Profile > Battle log / Recent: the opponent's name (a PlayerName label under PlayerNameRoot, right-aligned, growing to the left)
-- ran into the time ("8h agBack-End Dev Turned Street Racer"): fit between the time and the row's right edge.
local PROFILE_NAMES = { 'UI_Lobby_MainProfileLayer_Prefab', 'UI_Lobby_MainProfileLayer_Prefab(Clone)', 'UI_NewProfileLayer_Prefab', 'UI_NewProfileLayer_Prefab(Clone)' }
local function fitNames(t)
	if not t.gameObject.activeInHierarchy then return end
	local time, root = t:Find('Time_AutoReSize'), t:Find('PlayerNameRoot')
	if time ~= nil and root ~= nil then
		local pn = root.childCount > 0 and root:GetChild(0) or nil
		if pn ~= nil then M.FitWidth(pn, (root.position.x - time.position.x) / root.lossyScale.x - 12, true) end
		return
	end
	for k = 0, t.childCount - 1 do fitNames(t:GetChild(k)) end
end
function M.FixBattleLogNames()
	local layer = M.Find(PROFILE_NAMES)
	if layer ~= nil then fitNames(layer.transform) end
end

-- The battle result screen: (1) the players' names in the header ran into the WIN / DEFEAT emblem (long AI names): fit into
-- their Name box, the left one hangs from its left edge, the right one from its right edge; (2) Continue covered the Follow
-- button (Respect / Follow sit at a fixed spot right of the middle): the pair moves left until it clears Continue.
local RESULT_NAMES = { 'UI_Battle_ResultInfoLayer_Prefab', 'UI_Battle_ResultInfoLayer_Prefab(Clone)' }
function M.FixResultScreen()
	local layer = M.Find(RESULT_NAMES)
	if layer == nil then return end
	local panel = layer.transform:Find('Panel')
	if panel == nil then return end
	for _, side in ipairs({ 'PanelLeft', 'PanelRight' }) do
		local box = panel:Find(side .. '/PanelHeroInfo/Name')
		local root = box and box:Find('PlayerNameRoot')
		local pn = root and root.childCount > 0 and root:GetChild(0) or nil
		if pn ~= nil then
			local l, r = edges(box)
			M.FitWidth(pn, (r - l) / root.lossyScale.x - 40, side == 'PanelRight') -- 40: clear of the emblem's points
		end
	end
	local social, exit = panel:Find('PanelBottom/Social'), panel:Find('BtnExit')
	if social ~= nil and exit ~= nil and social.gameObject.activeInHierarchy then
		local rt = M.RT(social)
		local base = M.fitBase[social]
		if base == nil then base = rt.anchoredPosition; M.fitBase[social] = base end
		rt.anchoredPosition = base
		local _, sr = edges(social)
		local el = edges(exit)
		local over = (sr - el) / social.lossyScale.x + 16
		if over > 0 then rt.anchoredPosition = Vector2.New(base.x - over, base.y) end
	end
end
M.fixes = { M.FixBattleLogNames, M.FixResultScreen }
function M.RunFixes()
	for _, f in ipairs(M.fixes) do
		local ok, err = pcall(f)
		if not ok and not M.fixErr then M.fixErr = true; log('fix: ' .. tostring(err)) end
	end
end

function M:OnInit()
	if M.Proto(PROTO, 'revival_ui.proto', { [9199] = 'response9199' }) then
		M.On('response9199', M.OnEval)
	end
	if M.fixTimer then M.fixTimer:Stop() end
	M.fixTimer = Timer.New(M.RunFixes, 0.5, -1, true)
	M.fixTimer:Start()
	log('ready')
end

ftp = RevivalUI -- Game:AddManager looks the manager up by the file name of its require path ('Socket/ftp')
return RevivalUI
