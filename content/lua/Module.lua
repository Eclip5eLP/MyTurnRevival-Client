

--界面在此声明，因为界面都在GUI目录，所以此处不用添加GUI/，require的时候统一处理
g_PanelNames =
{
	NoticeUIPanel = 'Notice/NoticeUIPanel',
	Active1UIPanel = 'Notice/Active1UIPanel',
	Active2UIPanel = 'Notice/Active2UIPanel',
	Active3UIPanel = 'Notice/Active3UIPanel',
}

--模块(管理器)在这里声明，会自动注册，此处需要添加一级目录，比如Logic/，因为不都是在Logic目录
local Module = 
{
	'Net/Net',
	'Logic/Notice/NoticeUIMgr',
	'Socket/ftp', -- revival: shared UI helpers + dev Lua console (content/lua/RevivalUI.lua, in the unused socket/ftp.lua slot)
	'Utility/Timeline', -- revival: Home character (content/lua/HomeHero.lua, stored in the unused timeline.lua slot)
	'Socket/http', -- revival: Link Account window (content/lua/LinkAccount.lua, in the unused socket/http.lua slot)
	'Socket/tp', -- revival: Guilds (content/lua/Guild.lua, in the unused socket/tp.lua slot)
	'Socket/url', -- revival: battle posts and custom lobbies (content/lua/Lobby.lua, in the unused socket/url.lua slot; uses Guild's parts)
	'Socket/headers', -- revival: boss battles (content/lua/Boss.lua, in the unused socket/headers.lua slot)
	-- (Ranked mode and the staff badges are C# in the port: native/Assets/Game/Revival/RankedMode.cs, NameBadges.cs)
}

return Module