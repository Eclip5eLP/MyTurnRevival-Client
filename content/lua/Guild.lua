-- revival: Guilds (the 2.1 client only had a "Guilds aren't available yet" toast behind the lobby's Guild button).
-- Server: server/src/guild.ts (9120-9139), guild board posts in server/src/circle.ts. Plan: docs/plans/guilds.html.
-- Built with RevivalUI.lua from the game's own screens, so it looks and feels like them:
--   * the guild screen is the profile screen (desk background, wooden tabs, parchment page); Overview is the profile overview
--     (avatar disc, name + ID, description, the social boxes, section headers, the hero pedestal); members are friend list rows;
--     tasks are battle pass task cards; the ranking is the leaderboard board; the chests use the Limited Set's cheese bar;
--   * the guild board is the Circle's own Guild tab (real Circle posts);
--   * the profile shows the guild as a fourth box next to views / follows / likes.
--
-- How it gets into the game: cdn/build.py stores this file in the slot of the unused LuaSocket script socket/tp.lua
-- (LUA_SLOTS); Module.lua adds 'Socket/tp' to the managers after 'Socket/ftp' (RevivalUI).

Guild = Guild or {}
local M = Guild
local UI = RevivalUI

local P = {
	profile = 'assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_mainprofilelayer_prefab.prefab',
	info = 'assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_profile_infopanel_prefab.prefab',
	topbars = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_topbars_prefab.prefab',
	settings = 'assets/hotres/ui/ui_common/ui_common_setting_prefab.prefab',
	rename = 'assets/hotres/ui/ui_lobby/ui_lobby_card/ui_lobby_teamlineup_renamelayer_prefab.prefab',
	taskItem = 'assets/hotres/ui/ui_lobby/ui_lobby_battlepasstask/ui_lobby_battlepasstaskitem_prefab.prefab',
	rank = 'assets/hotres/ui/ui_lobby/ui_lobby_pvp/pvp_center/ui_lobby_pvp_merge_normalrank_prefab.prefab',
	friendItem = 'assets/hotres/ui/ui_lobby/ui_lobby_friend/ui_lobby_friend_item.prefab',
	avatar = 'assets/hotres/ui/ui_common/ui_common_avatar_prefab.prefab',
}
-- sprites the C# screens load themselves (found with tools/sprite_paths.py)
local SPR = {
	background = 'Assets/HotRes/SglPic/SglPic_Bg/SglPic_ProfileBG.png',
	cheese = 'assets/hotres/ui/ui_common/ui_common_icon/ui_common_icon_cheese.png',
	crystal = 'Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_Diamond.png',
	fans = 'assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_fansicon.png',
	victory = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_victory.png',
	medal1 = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_1sticon.png',
	medal2 = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_2ndicon.png',
	medal3 = 'assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_3rdicon.png',
	chest = 'assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_mainui_chesticon.png',
	chestBg = 'assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_friendinfobg.png',
	barBg = 'assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_cheeseprogressbg.png',
	bar = 'assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_cheeseprogressbar.png',
	red = 'assets/hotres/ui/ui_common/ui_common_reddot.png',
	wins = 'assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_1icon1.png', -- the profile's trophy
	frame = 'Assets/HotRes/SglPic/SglPic_PortraitFrame/SglPic_PortraitFrame_000.png',
	portrait = 'Assets/HotRes/SglPic/SglPic_Portrait/SglPic_Portrait_085.png', -- what the game's avatars show then
}
local LOBBY_NAMES = { 'UI_Lobby_Main_Prefab', 'UI_Lobby_Main_Prefab(Clone)' }
local GUILD_BTN = 'UICanvas/TopBars/UI_Lobby_Basic_TopBars_Prefab(Clone)/BtnInfo/BtnGuild'
local CIRCLE_BTN = 'UICanvas/TopBars/UI_Lobby_Basic_TopBars_Prefab(Clone)/BtnInfo/BtnCircle'
local RESULT_NAMES = { 'UI_Battle_ResultInfoLayer_Prefab', 'UI_Battle_ResultInfoLayer_Prefab(Clone)' }
local TV_NAMES = { 'UI_Lobby_Friend_WatchTv_Prefab', 'UI_Lobby_Friend_WatchTv_Prefab(Clone)' }
local CIRCLE_NAMES = { 'UI_Lobby_Circle_Prefab', 'UI_Lobby_Circle_Prefab(Clone)' }
local PROFILE_NAMES = { 'UI_Lobby_MainProfileLayer_Prefab', 'UI_Lobby_MainProfileLayer_Prefab(Clone)', 'UI_NewProfileLayer_Prefab', 'UI_NewProfileLayer_Prefab(Clone)' }

local PROTO = [[
syntax = "proto3";
package Protocol;
message GuildBrief { int32 id = 1; string name = 2; string desc = 3; int32 icon = 4; int32 members = 5; int32 max = 6;
  int32 joinMode = 7; int32 minLevel = 8; string leader = 9; int32 canJoin = 10; }
message GuildMember { int32 userId = 1; string name = 2; int32 level = 3; int32 role = 4; string rank = 5; int32 weekCheese = 6;
  int32 online = 7; int32 lastSeen = 8; int32 avatar = 9; string avatarIcon = 10;
  string frameIcon = 11; string rankIcon = 12; }
message GuildChest { int32 type = 1; string period = 2; int32 cheese = 3; int32 target = 4; int32 endTime = 5; int32 full = 6;
  int32 mine = 7; int32 state = 8; int32 claimUntil = 9; }
message GuildFull { GuildBrief brief = 1; repeated GuildMember members = 2; int32 myRole = 3; repeated GuildChest chests = 4;
  int32 applications = 5; int32 myWeekCheese = 6; int32 myRankWeek = 7; int32 created = 8;
  int32 seasonWins = 9; }
message GuildTask { int32 id = 1; int32 period = 2; int32 kind = 3; int32 target = 4; int32 step = 5; int32 cheese = 6;
  int32 claimed = 7; int32 para = 8; }
message GuildRankRow { int32 rank = 1; GuildBrief guild = 2; int32 score = 3; }
message request9120 { }
message response9120 { int32 inGuild = 1; GuildFull guild = 2; int32 createCost = 3; repeated GuildBrief browse = 4; int32 maxMembers = 5; int32 seasonEnd = 6; }
message request9121 { string search = 1; }
message response9121 { repeated GuildBrief list = 1; }
message request9122 { int32 guildId = 1; }
message response9122 { GuildFull guild = 1; }
message request9123 { string name = 1; string desc = 2; int32 icon = 3; int32 joinMode = 4; int32 minLevel = 5; }
message response9123 { string err = 1; int32 guildId = 2; }
message request9124 { string name = 1; string desc = 2; int32 icon = 3; int32 joinMode = 4; int32 minLevel = 5; }
message response9124 { string err = 1; }
message request9125 { int32 guildId = 1; }
message response9125 { string err = 1; int32 result = 2; }
message request9126 { }
message response9126 { string err = 1; }
message request9127 { int32 userId = 1; int32 action = 2; }
message response9127 { string err = 1; }
message request9128 { }
message response9128 { repeated GuildMember list = 1; }
message request9129 { int32 userId = 1; int32 accept = 2; }
message response9129 { string err = 1; }
message request9130 { }
message response9130 { repeated GuildTask tasks = 1; int32 dayEnd = 2; int32 weekEnd = 3; }
message request9131 { int32 id = 1; }
message response9131 { string err = 1; int32 cheese = 2; }
message request9132 { int32 type = 1; string period = 2; }
message response9132 { string err = 1; }
message request9133 { int32 scope = 1; int32 by = 2; }
message response9133 { repeated GuildRankRow rows = 1; int32 myRank = 2; int32 myScore = 3; }
message response9135 { int32 userId = 1; int32 guildId = 2; string name = 3; int32 icon = 4; }
message response9134 { int32 tasks = 1; int32 chests = 2; int32 requests = 3; }
message request9137 { string text = 1; int32 kind = 2; }
message response9137 { string err = 1; }
message request9139 { int32 on = 1; }
message response9139 { int32 on = 1; }
]]

-- ------------------------------------------------------------------------------------------------------------- texts
local TEXTS = {
	en = {
		firstFree = 'Your first guild is free',
		rankPoints = 'Rank points',
		guilds = 'Guilds', find = 'Find a guild', search = 'Name or ID', shuffle = 'Shuffle', searchBtn = 'Search',
		startOwn = 'Start your own', startInfo = 'Up to 50 members, a guild board in the Circle, weekly and monthly guild chests.',
		create = 'Create guild', free = 'Free', join = 'Join', apply = 'Apply', full = 'Full', applied = 'Applied',
		members = 'members', lv = 'Lv', anyone = 'Anyone can join', byApp = 'By application', minLevel = 'Minimum level',
		name = 'Name (3-16 characters)', desc = 'Description (up to 120)', icon = 'Icon', joining = 'Joining', cancel = 'Cancel',
		none = 'No guilds yet. Be the first to create one!', noResult = 'No guild found.',
		overview = 'Overview', tasks = 'Tasks', memberTab = 'Members', board = 'Board', ranking = 'Ranking', requests = 'Requests',
		settings = 'Settings', leave = 'Leave', leader = 'Leader', officer = 'Officer', member = 'Member',
		weekly = 'Weekly chest', monthly = 'Monthly chest', resetsWeek = 'resets Monday 00:00 UTC', resetsMonth = 'resets on the 1st',
		cheese = 'points', claim = 'Claim', claimed = 'Claimed', left = 'left', yourWeek = 'Your points this week',
		about = 'About', save = 'Save', confirmLeave = 'Tap again to leave the guild',
		err_name_length = 'The name needs 3 to 16 characters.', err_name_taken = 'That name is taken.',
		err_no_crystals = 'Not enough crystals.', err_in_guild = 'You are in a guild already.', err_full = 'This guild is full.',
		err_level = 'Your level is too low for this guild.', err_not_member = 'You are not in this guild.',
		err_not_allowed = 'You are not allowed to do that.', err_not_found = 'Not found.', err_too_many_apps = 'You have 5 open applications already.',
		err_claimed = 'Already claimed.', err_claimed_elsewhere = 'You already claimed this chest in another guild.',
		err_no_cheese = 'Give at least 1 points to claim this chest.', err_not_full = 'The chest is not full yet.',
		err_expired = 'This chest has expired.', err_not_done = 'Not finished yet.',
		created = 'Guild created!', joined = 'Welcome to the guild!', appliedToast = 'Application sent.', leftToast = 'You left the guild.',
		mkOfficer = 'Officer', mkMember = 'Member', remove = 'Remove', mkLeader = 'Leader', sure = 'Sure?',
		daily = 'Daily tasks', weeklyTasks = 'Weekly tasks', tasksInfo = 'Points from guild tasks fill the guild chests. They do not count for your own pass.',
		season = 'This season', allTime = 'All time', points = 'Points', wins = 'Wins', yourGuild = 'Your guild',
		accept = 'Accept', decline = 'Decline', noRequests = 'No applications right now.', claimedToast = 'Chest claimed!',
		taskClaimed = 'Points added!', board = 'Board', post = 'Post', writePost = 'Write to your guild...', noPosts = 'No posts yet.',
		delete = 'Delete', won = 'won', lost = 'lost', shared = 'Shared with your guild!', joinFirst = 'Join a guild first.',
		err_empty = 'Write something first.', err_too_fast = 'Not so fast.', err_no_battle = 'There is no battle to share.', err_already_shared = 'Already shared.', err_no_guild = 'Join a guild first.', shareToGuild = 'Share to guild',
		guildTab = 'Guild', yours = 'yours:',
		online = 'online', t_win = 'Win %d battles', t_play = 'Play %d battles', t_damage = 'Deal %d damage', t_heal = 'Heal %d',
		t_defeat = 'Defeat %d heroes', t_shield = 'Shield %d', t_summon = 'Summon %d times', t_login = 'Log in', t_post = 'Post on the guild board',
		createTab = 'Create',
		d = 'd',
		h = 'h',
		m = 'm',
		noDesc = 'No description yet.',
		chests = 'Guild chests',
		guildCrest = 'Guild crest',
		claimWithin = 'Claim within',
		resetsIn = 'resets in',
		anyoneShort = 'Anyone', founded = 'Founded', guildInfo = 'Guild info', yourRank = 'Weekly rank', notEligible = 'No points added', claimedElsewhere = 'Claimed in another guild',
		applyShort = 'Apply',
		applies = 'Applies',
		guildRanking = 'Guild ranking',
		seasonEnds = 'Season ends in',
	},
	de = {
		firstFree = 'Deine erste Gilde ist gratis',
		rankPoints = 'Rangpunkte',
		guilds = 'Gilden', find = 'Gilde finden', search = 'Name oder ID', shuffle = 'Mischen', searchBtn = 'Suchen',
		startOwn = 'Eigene Gilde gründen', startInfo = 'Bis zu 50 Mitglieder, eine Gildenwand am Stammtisch, wöchentliche und monatliche Gildentruhen.',
		create = 'Gilde gründen', free = 'Gratis', join = 'Beitreten', apply = 'Bewerben', full = 'Voll', applied = 'Beworben',
		members = 'Mitglieder', lv = 'Lv', anyone = 'Alle können beitreten', byApp = 'Mit Bewerbung', minLevel = 'Mindestlevel',
		name = 'Name (3-16 Zeichen)', desc = 'Beschreibung (bis 120)', icon = 'Wappen', joining = 'Beitritt', cancel = 'Abbrechen',
		none = 'Noch keine Gilden. Gründe die erste!', noResult = 'Keine Gilde gefunden.',
		overview = 'Übersicht', tasks = 'Aufgaben', memberTab = 'Mitglieder', board = 'Pinnwand', ranking = 'Ranking', requests = 'Anfragen',
		settings = 'Optionen', leave = 'Verlassen', leader = 'Leitung', officer = 'Offizier', member = 'Mitglied',
		weekly = 'Wochentruhe', monthly = 'Monatstruhe', resetsWeek = 'Reset: Montag 00:00 UTC', resetsMonth = 'Reset: am 1. des Monats',
		cheese = 'Punkte', claim = 'Abholen', claimed = 'Abgeholt', left = 'übrig', yourWeek = 'Deine Punkte diese Woche',
		about = 'Info', save = 'Speichern', confirmLeave = 'Tippe erneut, um die Gilde zu verlassen',
		err_name_length = 'Der Name braucht 3 bis 16 Zeichen.', err_name_taken = 'Der Name ist schon vergeben.',
		err_no_crystals = 'Nicht genug Kristalle.', err_in_guild = 'Du bist schon in einer Gilde.', err_full = 'Diese Gilde ist voll.',
		err_level = 'Dein Level ist zu niedrig für diese Gilde.', err_not_member = 'Du bist nicht in dieser Gilde.',
		err_not_allowed = 'Das darfst du nicht.', err_not_found = 'Nicht gefunden.', err_too_many_apps = 'Du hast schon 5 offene Bewerbungen.',
		err_claimed = 'Schon abgeholt.', err_claimed_elsewhere = 'Du hast diese Truhe schon in einer anderen Gilde abgeholt.',
		err_no_cheese = 'Sammle mindestens 1 Punkt, um diese Truhe abzuholen.', err_not_full = 'Die Truhe ist noch nicht voll.',
		err_expired = 'Diese Truhe ist abgelaufen.', err_not_done = 'Noch nicht fertig.',
		created = 'Gilde gegründet!', joined = 'Willkommen in der Gilde!', appliedToast = 'Bewerbung gesendet.', leftToast = 'Du hast die Gilde verlassen.',
		mkOfficer = 'Offizier', mkMember = 'Mitglied', remove = 'Entfernen', mkLeader = 'Leitung', sure = 'Sicher?',
		daily = 'Tagesaufgaben', weeklyTasks = 'Wochenaufgaben', tasksInfo = 'Punkte aus Gildenaufgaben füllen die Gildentruhen. Sie zählen nicht für dein eigenes Set.',
		season = 'Diese Saison', allTime = 'Gesamt', points = 'Punkte', wins = 'Siege', yourGuild = 'Deine Gilde',
		accept = 'Annehmen', decline = 'Ablehnen', noRequests = 'Gerade keine Bewerbungen.', claimedToast = 'Truhe abgeholt!',
		taskClaimed = 'Punkte erhalten!', post = 'Posten', writePost = 'Schreib deiner Gilde ...', noPosts = 'Noch keine Beiträge.',
		delete = 'Löschen', won = 'gewonnen', lost = 'verloren', shared = 'Mit deiner Gilde geteilt!', joinFirst = 'Tritt zuerst einer Gilde bei.',
		err_empty = 'Schreib zuerst etwas.', err_too_fast = 'Nicht so schnell.', err_no_battle = 'Es gibt keinen Kampf zum Teilen.', err_already_shared = 'Schon geteilt.', err_no_guild = 'Tritt zuerst einer Gilde bei.', shareToGuild = 'Mit Gilde teilen',
		guildTab = 'Gilde', yours = 'deine:',
		online = 'online', t_win = 'Gewinne %d Kämpfe', t_play = 'Spiele %d Kämpfe', t_damage = 'Verursache %d Schaden', t_heal = 'Heile %d HP',
		t_defeat = 'Besiege %d Helden', t_shield = 'Erhalte %d Schild', t_summon = 'Beschwöre %d-mal', t_login = 'Logge dich ein', t_post = 'Poste auf der Gildenwand',
		createTab = 'Gründen',
		d = 'T',
		h = 'Std.',
		m = 'Min.',
		noDesc = 'Noch keine Beschreibung.',
		chests = 'Gildentruhen',
		guildCrest = 'Gildenwappen',
		claimWithin = 'Abholen in',
		resetsIn = 'Reset in',
		anyoneShort = 'Alle', founded = 'Gegründet', guildInfo = 'Gildeninfo', yourRank = 'Wochenrang', notEligible = 'Keine Punkte', claimedElsewhere = 'In anderer Gilde abgeholt',
		applyShort = 'Bewerbung',
		applies = 'Bewirbt sich',
		guildRanking = 'Gilden-Bestenliste',
		seasonEnds = 'Saison endet in',
	},
	zh = {
		firstFree = '第一个公会免费',
		rankPoints = '段位积分',
		guilds = '公会', find = '寻找公会', search = '名称或ID', shuffle = '换一批', searchBtn = '搜索',
		startOwn = '创建自己的公会', startInfo = '最多50名成员，圈子里的公会留言板，以及每周和每月的公会宝箱。',
		create = '创建公会', free = '免费', join = '加入', apply = '申请', full = '已满', applied = '已申请',
		members = '名成员', lv = 'Lv', anyone = '任何人可加入', byApp = '需要申请', minLevel = '最低等级',
		name = '名称（3-16个字）', desc = '简介（最多120字）', icon = '徽章', joining = '加入方式', cancel = '取消',
		none = '还没有公会，来创建第一个吧！', noResult = '没有找到公会。',
		overview = '总览', tasks = '任务', memberTab = '成员', board = '留言板', ranking = '排行', requests = '申请',
		settings = '设置', leave = '退出', leader = '会长', officer = '干部', member = '成员',
		weekly = '每周宝箱', monthly = '每月宝箱', resetsWeek = '每周一 00:00 (UTC) 重置', resetsMonth = '每月1日重置',
		cheese = '积分', claim = '领取', claimed = '已领取', left = '后', yourWeek = '你本周的积分',
		about = '关于', save = '保存', confirmLeave = '再次点击确认退出公会',
		err_name_length = '名称需要3到16个字。', err_name_taken = '该名称已被使用。',
		err_no_crystals = '水晶不足。', err_in_guild = '你已经在一个公会中。', err_full = '该公会已满。',
		err_level = '你的等级不足以加入该公会。', err_not_member = '你不在该公会中。',
		err_not_allowed = '你没有权限这样做。', err_not_found = '未找到。', err_too_many_apps = '你已有5个待处理的申请。',
		err_claimed = '已领取过了。', err_claimed_elsewhere = '你已在其他公会领取过本期宝箱。',
		err_no_cheese = '至少贡献1个积分才能领取宝箱。', err_not_full = '宝箱还没装满。',
		err_expired = '该宝箱已过期。', err_not_done = '尚未完成。',
		created = '公会创建成功！', joined = '欢迎加入公会！', appliedToast = '申请已发送。', leftToast = '你已退出公会。',
		mkOfficer = '设为干部', mkMember = '设为成员', remove = '移出', mkLeader = '转让会长', sure = '确定？',
		daily = '每日任务', weeklyTasks = '每周任务', tasksInfo = '公会任务获得的积分会装进公会宝箱，不计入你自己的通行证。',
		season = '本赛季', allTime = '历史总榜', points = '积分', wins = '胜场', yourGuild = '你的公会',
		accept = '同意', decline = '拒绝', noRequests = '暂无申请。', claimedToast = '宝箱已领取！',
		taskClaimed = '积分已加入！', post = '发布', writePost = '给公会留言……', noPosts = '还没有留言。',
		delete = '删除', won = '胜利', lost = '失败', shared = '已分享到公会！', joinFirst = '请先加入一个公会。',
		err_empty = '请先写点什么。', err_too_fast = '太快了，请稍等。', err_no_battle = '没有可分享的对战。', err_already_shared = '已经分享过了。', err_no_guild = '请先加入一个公会。', shareToGuild = '分享到公会',
		guildTab = '公会', yours = '我的：', online = '在线',
		t_win = '获胜%d场', t_play = '进行%d场对战', t_damage = '造成%d点伤害', t_heal = '治疗%d点', t_defeat = '击败%d名英雄',
		t_shield = '获得%d点护盾', t_summon = '召唤%d次', t_login = '登录游戏', t_post = '在公会留言板留言',
		createTab = '创建',
		d = '天',
		h = '小时',
		m = '分',
		noDesc = '暂无简介。',
		chests = '公会宝箱',
		guildCrest = '公会徽章',
		claimWithin = '领取剩余',
		resetsIn = '重置剩余',
		anyoneShort = '任何人', founded = '创建于', guildInfo = '公会信息', yourRank = '你的本周排名', notEligible = '未贡献积分', claimedElsewhere = '已在其他公会领取',
		applyShort = '申请',
		applies = '申请加入',
		guildRanking = '公会排行',
		seasonEnds = '赛季剩余',
	},
	zht = {
		firstFree = '第一個公會免費',
		rankPoints = '段位積分',
		guilds = '公會', find = '尋找公會', search = '名稱或ID', shuffle = '換一批', searchBtn = '搜尋',
		startOwn = '建立自己的公會', startInfo = '最多50名成員，圈子裡的公會留言板，以及每週和每月的公會寶箱。',
		create = '建立公會', free = '免費', join = '加入', apply = '申請', full = '已滿', applied = '已申請',
		members = '名成員', lv = 'Lv', anyone = '任何人可加入', byApp = '需要申請', minLevel = '最低等級',
		name = '名稱（3-16個字）', desc = '簡介（最多120字）', icon = '徽章', joining = '加入方式', cancel = '取消',
		none = '還沒有公會，來建立第一個吧！', noResult = '沒有找到公會。',
		overview = '總覽', tasks = '任務', memberTab = '成員', board = '留言板', ranking = '排行', requests = '申請',
		settings = '設定', leave = '退出', leader = '會長', officer = '幹部', member = '成員',
		weekly = '每週寶箱', monthly = '每月寶箱', resetsWeek = '每週一 00:00 (UTC) 重置', resetsMonth = '每月1日重置',
		cheese = '積分', claim = '領取', claimed = '已領取', left = '後', yourWeek = '你本週的積分',
		about = '關於', save = '儲存', confirmLeave = '再次點擊確認退出公會',
		err_name_length = '名稱需要3到16個字。', err_name_taken = '該名稱已被使用。',
		err_no_crystals = '水晶不足。', err_in_guild = '你已經在一個公會中。', err_full = '該公會已滿。',
		err_level = '你的等級不足以加入該公會。', err_not_member = '你不在該公會中。',
		err_not_allowed = '你沒有權限這樣做。', err_not_found = '未找到。', err_too_many_apps = '你已有5個待處理的申請。',
		err_claimed = '已領取過了。', err_claimed_elsewhere = '你已在其他公會領取過本期寶箱。',
		err_no_cheese = '至少貢獻1個積分才能領取寶箱。', err_not_full = '寶箱還沒裝滿。',
		err_expired = '該寶箱已過期。', err_not_done = '尚未完成。',
		created = '公會建立成功！', joined = '歡迎加入公會！', appliedToast = '申請已送出。', leftToast = '你已退出公會。',
		mkOfficer = '設為幹部', mkMember = '設為成員', remove = '移出', mkLeader = '轉讓會長', sure = '確定？',
		daily = '每日任務', weeklyTasks = '每週任務', tasksInfo = '公會任務獲得的積分會裝進公會寶箱，不計入你自己的通行證。',
		season = '本賽季', allTime = '歷史總榜', points = '積分', wins = '勝場', yourGuild = '你的公會',
		accept = '同意', decline = '拒絕', noRequests = '暫無申請。', claimedToast = '寶箱已領取！',
		taskClaimed = '積分已加入！', post = '發佈', writePost = '給公會留言……', noPosts = '還沒有留言。',
		delete = '刪除', won = '勝利', lost = '失敗', shared = '已分享到公會！', joinFirst = '請先加入一個公會。',
		err_empty = '請先寫點什麼。', err_too_fast = '太快了，請稍等。', err_no_battle = '沒有可分享的對戰。', err_already_shared = '已經分享過了。', err_no_guild = '請先加入一個公會。', shareToGuild = '分享到公會',
		guildTab = '公會', yours = '我的：', online = '在線',
		t_win = '獲勝%d場', t_play = '進行%d場對戰', t_damage = '造成%d點傷害', t_heal = '治療%d點', t_defeat = '擊敗%d名英雄',
		t_shield = '獲得%d點護盾', t_summon = '召喚%d次', t_login = '登入遊戲', t_post = '在公會留言板留言',
		createTab = '建立',
		d = '天',
		h = '小時',
		m = '分',
		noDesc = '暫無簡介。',
		chests = '公會寶箱',
		guildCrest = '公會徽章',
		claimWithin = '領取剩餘',
		resetsIn = '重置剩餘',
		anyoneShort = '任何人', founded = '建立於', guildInfo = '公會資訊', yourRank = '你的本週排名', notEligible = '未貢獻積分', claimedElsewhere = '已在其他公會領取',
		applyShort = '申請',
		applies = '申請加入',
		guildRanking = '公會排行',
		seasonEnds = '賽季剩餘',
	},
	ja = {
		firstFree = '最初のギルドは無料',
		rankPoints = 'ランクポイント',
		guilds = 'ギルド', find = 'ギルドを探す', search = '名前またはID', shuffle = '入れ替え', searchBtn = '検索',
		startOwn = 'ギルドを作る', startInfo = '最大50人。サークルのギルド掲示板と、週間・月間のギルド宝箱があります。',
		create = 'ギルド作成', free = '無料', join = '加入', apply = '申請', full = '満員', applied = '申請済み',
		members = '人', lv = 'Lv', anyone = '誰でも加入可', byApp = '申請制', minLevel = '最低レベル',
		name = '名前（3～16文字）', desc = '紹介文（120文字まで）', icon = 'エンブレム', joining = '加入方法', cancel = 'キャンセル',
		none = 'まだギルドがありません。最初のギルドを作りましょう！', noResult = 'ギルドが見つかりません。',
		overview = '概要', tasks = 'タスク', memberTab = 'メンバー', board = '掲示板', ranking = 'ランキング', requests = '申請',
		settings = '設定', leave = '脱退', leader = 'マスター', officer = 'サブマスター', member = 'メンバー',
		weekly = '週間宝箱', monthly = '月間宝箱', resetsWeek = '毎週月曜 00:00 (UTC) リセット', resetsMonth = '毎月1日リセット',
		cheese = 'ポイント', claim = '受取', claimed = '受取済み', left = '', yourWeek = '今週のあなたのポイント',
		about = '情報', save = '保存', confirmLeave = 'もう一度押して脱退',
		err_name_length = '名前は3～16文字にしてください。', err_name_taken = 'その名前は使われています。',
		err_no_crystals = 'クリスタルが足りません。', err_in_guild = 'すでにギルドに所属しています。', err_full = 'このギルドは満員です。',
		err_level = 'レベルが足りません。', err_not_member = 'このギルドのメンバーではありません。',
		err_not_allowed = '権限がありません。', err_not_found = '見つかりません。', err_too_many_apps = '申請中のギルドがすでに5つあります。',
		err_claimed = '受取済みです。', err_claimed_elsewhere = '今期の宝箱は別のギルドで受け取りました。',
		err_no_cheese = 'ポイントを1つ以上集めると受け取れます。', err_not_full = '宝箱はまだいっぱいではありません。',
		err_expired = 'この宝箱は期限切れです。', err_not_done = 'まだ達成していません。',
		created = 'ギルドを作成しました！', joined = 'ギルドへようこそ！', appliedToast = '申請しました。', leftToast = 'ギルドを脱退しました。',
		mkOfficer = 'サブマスターに', mkMember = 'メンバーに', remove = '除名', mkLeader = 'マスター譲渡', sure = '本当に？',
		daily = 'デイリータスク', weeklyTasks = 'ウィークリータスク', tasksInfo = 'ギルドタスクのポイントはギルド宝箱に貯まります。自分のパスには加算されません。',
		season = '今シーズン', allTime = '累計', points = 'ポイント', wins = '勝利数', yourGuild = 'あなたのギルド',
		accept = '承認', decline = '拒否', noRequests = '申請はありません。', claimedToast = '宝箱を受け取りました！',
		taskClaimed = 'ポイントを追加しました！', post = '投稿', writePost = 'ギルドに書き込む…', noPosts = 'まだ投稿がありません。',
		delete = '削除', won = '勝利', lost = '敗北', shared = 'ギルドに共有しました！', joinFirst = '先にギルドに加入してください。',
		err_empty = '何か書いてください。', err_too_fast = '少し待ってください。', err_no_battle = '共有できる対戦がありません。', err_already_shared = '共有済みです。', err_no_guild = '先にギルドに加入してください。', shareToGuild = 'ギルドにシェア',
		guildTab = 'ギルド', yours = '自分：', online = 'オンライン',
		t_win = '%d回勝利', t_play = '%d回対戦', t_damage = '%dダメージを与える', t_heal = '%d回復', t_defeat = '英雄を%d体倒す',
		t_shield = 'シールド%d', t_summon = '%d回召喚', t_login = 'ログイン', t_post = 'ギルド掲示板に投稿',
		createTab = '作成',
		d = '日',
		h = '時間',
		m = '分',
		noDesc = '紹介文はまだありません。',
		chests = 'ギルド宝箱',
		guildCrest = 'ギルドエンブレム',
		claimWithin = '受取期限',
		resetsIn = 'リセットまで',
		anyoneShort = '誰でも', founded = '設立', guildInfo = 'ギルド情報', yourRank = '今週の順位', notEligible = 'ポイント未貢献', claimedElsewhere = '別のギルドで受取済み',
		applyShort = '申請制',
		applies = '加入申請',
		guildRanking = 'ギルドランキング',
		seasonEnds = 'シーズン終了まで',
	},
}

local function T(name) return UI.Pick(TEXTS, name) end
local function E(err) return TEXTS[UI.Lang()] and TEXTS[UI.Lang()]['err_' .. err] or TEXTS.en['err_' .. err] or err end
local function log(msg) UI.Log('Guild', msg) end

-- text colours of the profile screen
local INK = Color.New(0.42, 0.24, 0.12, 1) -- names, values on parchment
local MUTED = Color.New(0.62, 0.45, 0.3, 1) -- IDs, captions
local TAB_ON = Color.New(0.996, 1, 0.725, 1)
local TAB_OFF = Color.New(0.72, 0.48, 0.29, 1)
local WHITE = Color.New(1, 1, 1, 1)

-- guild icons: tint * 100 + emblem (server/src/guild.ts cleanIcon); emblems = the unused 2.1 SglPic_Badge1..13, shipped light grey
local EMBLEMS = 13
local TINTS = {
	Color.New(1.00, 0.84, 0.45, 1), Color.New(0.92, 0.92, 0.95, 1), Color.New(0.95, 0.42, 0.35, 1), Color.New(0.45, 0.70, 1.00, 1),
	Color.New(0.55, 0.88, 0.45, 1), Color.New(0.80, 0.55, 1.00, 1), Color.New(0.40, 0.90, 0.85, 1), Color.New(1.00, 0.62, 0.30, 1),
}

-- ----------------------------------------------------------------------------------------------------------- helpers
M.sprites = M.sprites or {}
local function sprite(path)
	if path == nil or path == '' then return nil end
	if M.sprites[path] == nil then
		local ok, sp = pcall(function() return Game.Manager.AssetBundleManager.Instance:LuaLoadSprite(path) end)
		M.sprites[path] = ok and sp or false
	end
	return M.sprites[path] or nil
end
local function emblemPath(i) return 'Assets/HotRes/SglPic/SglPic_Badge/SglPic_Badge' .. tostring(i) .. '.png' end

local function destroyChildren(tr, keep)
	for k = tr.childCount - 1, 0, -1 do
		local c = tr:GetChild(k)
		if keep == nil or not keep[c.name] then UnityEngine.Object.Destroy(c.gameObject) end
	end
end
local function img(tr) return tr and tr:GetComponent(typeof(UnityEngine.UI.Image)) or nil end
local function txt(tr) return tr and tr:GetComponent(typeof(UnityEngine.UI.Text)) or nil end
local function setImg(tr, path, color)
	local i = img(tr)
	if i == nil then return end
	local sp = sprite(path)
	if sp ~= nil then i.sprite = sp end
	if color ~= nil then i.color = color end
end
local function setTxt(tr, s, color, size)
	local t = txt(tr)
	if t == nil then return end
	t.text = s
	if color ~= nil then t.color = color end
	if size ~= nil then t.fontSize = size end
end
local function fit(tr, minSize)
	local t = txt(tr)
	if t == nil then return end
	t.horizontalOverflow = UI.Enum('UnityEngine.HorizontalWrapMode, UnityEngine.TextRenderingModule', 'Wrap')
	t.verticalOverflow = UI.Enum('UnityEngine.VerticalWrapMode, UnityEngine.TextRenderingModule', 'Truncate')
	t.resizeTextForBestFit = true
	t.resizeTextMinSize = minSize or 12
	t.resizeTextMaxSize = math.max(t.fontSize, minSize or 12)
end
local function show(tr, on) if tr ~= nil then tr.gameObject:SetActive(on) end end
-- a player name without the server's badge mark (C# Revival.Game.NameBadges; the fonts draw the mark as nothing anyway)
local function plainName(s)
	local ok, r = pcall(function() return Revival.Game.NameBadges.Strip(s) end)
	return ok and r or s
end
local function now() return os.time() end
local function fmtLeft(secs)
	secs = math.max(0, secs)
	local d, h = math.floor(secs / 86400), math.floor(secs % 86400 / 3600)
	if d > 0 then return d .. T('d') .. ' ' .. h .. T('h') end
	return h .. T('h') .. ' ' .. math.floor(secs % 3600 / 60) .. T('m')
end

-- ------------------------------------------------------------------------------------------------------------ parts
-- template parts (RevivalUI.Template strips their C# logic, only the look stays)
function M:Parts()
	if self.parts ~= nil and not tolua.isnull(self.parts.label) then return self.parts end
	local t = {}
	for k, path in pairs(P) do
		t[k] = UI.Template(path)
		if t[k] == nil then log('template missing: ' .. k) return nil end
	end
	local sbg = UI.Path(t.settings.transform, 'Panel/Bg')
	self.parts = {
		profile = t.profile.transform, info = t.info.transform, topbars = t.topbars.transform, rank = t.rank.transform,
		friendItem = t.friendItem.transform, taskItem = t.taskItem.transform, avatar = t.avatar.transform,
		label = UI.Path(sbg, 'SliderMusic/(txt)Label'),
		button = UI.Path(sbg, 'SDK/BtnUserCenter'),
		frame = UI.Path(t.settings.transform, 'Panel'),
		switch = UI.Path(sbg, 'SwitchFps'),
		input = UI.Path(t.rename.transform, 'Panel/InputField'),
	}
	return self.parts
end

-- a guild emblem image (tinted) on a dark outline copy; returns the front Image
function M:Icon(parent, icon, x, y, size)
	local go = UI.Box(parent, 'GuildIcon', x, y, size, size)
	local back = UI.Box(go, 'Outline', 0, 0, size, size)
	UI.Stretch(back)
	back.localScale = Vector3.New(1.1, 1.1, 1)
	local bimg = back.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	bimg.raycastTarget = false
	local front = UI.Box(go, 'Emblem', 0, 0, size, size)
	UI.Stretch(front)
	local i = front.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	i.raycastTarget = false
	M.SetIcon(i, icon)
	return i
end
function M.SetIcon(i, icon)
	icon = tonumber(icon) or 1
	local emblem, tint = icon % 100, math.floor(icon / 100)
	if emblem < 1 or emblem > EMBLEMS then emblem = 1 end
	i.sprite = sprite(emblemPath(emblem))
	i.color = TINTS[tint + 1] or TINTS[1]
	i.preserveAspect = true
	local back = i.transform.parent:Find('Outline')
	if back ~= nil then
		local b = img(back)
		b.sprite = i.sprite
		b.color = Color.New(0.18, 0.08, 0.03, 0.95)
		b.preserveAspect = true
	end
end

-- the game's avatar (background disc, picture, frame) with a guild emblem or a player's portrait
function M:Avatar(parent, size, portrait, frame, emblem)
	local a = UI.Clone(self.parts.avatar, parent, 'Avatar')
	UI.Place(a, 0, 0, size, size)
	-- the prefab: an 80 disc and picture, the frame stretched over the 109 root (it covers the picture's corners)
	local s = size / 84
	a.localScale = Vector3.New(s, s, 1)
	UI.RT(a).sizeDelta = Vector2.New(109, 109)
	if emblem ~= nil then
		show(UI.Path(a, 'AvatarIcon'), false)
		self:Icon(a, emblem, 0, 0, 58)
	else
		local icon = UI.Path(a, 'AvatarIcon')
		-- a portrait whose picture we do not have (e.g. the default 126085's SglPic_Portrait_159): the game's default portrait
		setImg(icon, (portrait ~= nil and portrait ~= '' and sprite(portrait)) and portrait or SPR.portrait)
		-- the portrait cut to the round disc (square pictures reach past the frame's ring otherwise)
		local disc = UI.Path(a, 'Background')
		if disc ~= nil and disc:GetComponent(typeof(UnityEngine.UI.Mask)) == nil then
			disc.gameObject:AddComponent(typeof(UnityEngine.UI.Mask)).showMaskGraphic = true
			icon:SetParent(disc, false)
		end
	end
	local f = UI.Path(a, 'AvatarFrameIcon')
	setImg(f, (frame ~= nil and frame ~= '') and frame or SPR.frame)
	for _, part in ipairs({ 'Background', 'AvatarIcon', 'Background/AvatarIcon', 'AvatarFrameIcon' }) do
		local gr = UI.Path(a, part) and UI.Path(a, part):GetComponent(typeof(UnityEngine.UI.Graphic))
		if gr ~= nil then gr.enabled = true end
	end
	return a
end

function M:Label(parent, str, x, y, w, h, size, color, align)
	local _, t = UI.Label(self.parts.label, parent, str, x, y, w, h, size, align, color or INK)
	return t
end

-- the Settings dialog's brown button; yellow = the game's yellow action button
function M:Button(parent, str, x, y, w, h, fn, yellow)
	local b = UI.Clone(self.parts.button, parent, 'Btn')
	UI.Place(b, x, y, w or 240, h or 70)
	local t = UI.Path(b, '(txt)Text')
	if t ~= nil then
		-- the template's text box has its pivot on the left: centred over the button, a little inset, shrinks to fit
		local rt = UI.RT(t)
		rt.anchorMin = Vector2.New(0, 0)
		rt.anchorMax = Vector2.New(1, 1)
		rt.pivot = Vector2.New(0.5, 0.5)
		rt.offsetMin = Vector2.New(8, 0)
		rt.offsetMax = Vector2.New(-8, 0)
		txt(t).alignment = UnityEngine.TextAnchor.MiddleCenter
		fit(t, 12)
	end
	UI.SetText(b, '(txt)Text', str)
	if yellow then
		setImg(b, 'assets/hotres/ui/ui_common/ui_common_window/ui_common_btn_yellow.png')
		local tx = txt(t)
		if tx ~= nil then tx.color = Color.New(0.45, 0.2, 0.05, 1) end
	end
	UI.OnClick(b, fn)
	return b
end
function M:Disable(btn)
	btn:GetComponent(typeof(UnityEngine.UI.Button)).interactable = false
	local i = img(btn)
	if i ~= nil then i.color = Color.New(0.65, 0.65, 0.65, 0.8) end
end

function M:Input(parent, placeholder, value, x, y, w, h, limit)
	local tr = UI.Clone(self.parts.input, parent, 'Input')
	UI.Place(tr, x, y, w, h or 60)
	local f = tr:GetComponent(typeof(UnityEngine.UI.InputField))
	f.characterLimit = limit or 0
	f.text = value or ''
	UI.SetText(tr, 'Placeholder', placeholder or '')
	return f
end

-- the Settings dialog's switch between two choices (value 0 left / 1 right)
function M:Switch(parent, x, y, left, right, value, onChange)
	local sw = UI.Clone(self.parts.switch, parent, 'Switch')
	UI.Place(sw, x, y, 221, 60)
	sw.localScale = Vector3.New(1.4, 1, 1)
	UI.StripLang(sw)
	show(UI.Path(sw, '(txt)Label'), false)
	local A, B = UI.Path(sw, 'ToggleFpsA'), UI.Path(sw, 'ToggleFpsB')
	local function paint()
		show(UI.Path(B, 'Background/Checkmark'), value == 0)
		show(UI.Path(A, 'Background/Checkmark'), value == 1)
		setTxt(UI.Path(B, '(txt)Label'), left, value == 0 and WHITE or TAB_OFF, 18)
		setTxt(UI.Path(A, '(txt)Label'), right, value == 1 and WHITE or TAB_OFF, 18)
	end
	for _, tg in ipairs({ A, B }) do
		local t = tg:GetComponent(typeof(UnityEngine.UI.Toggle))
		if t ~= nil then UnityEngine.Object.DestroyImmediate(t) end
		local bt = tg.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
		UI.OnClick(bt, function() value = (tg == A) and 1 or 0; paint(); onChange(value) end)
		UI.Path(tg, '(txt)Label').localScale = Vector3.New(1 / 1.4, 1, 1)
	end
	paint()
	return sw
end

-- the cheese icon + a number (guild points)
function M:Points(parent, n, x, y, size, color)
	local box = UI.Box(parent, 'Points', x, y, 160, size)
	local i = UI.Box(box, 'Icon', -50, 0, size, size)
	local im = i.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
	im.sprite = sprite(SPR.cheese)
	im.preserveAspect = true
	im.raycastTarget = false
	self:Label(box, tostring(n), -50 + size / 2 + 8 + 60, 0, 120, size, math.floor(size * 0.8), color or INK, UnityEngine.TextAnchor.MiddleLeft)
	return box
end

-- a section header strip (the profile's "Career achievements" bar)
function M:Header(parent, str, x, y, w)
	local h = UI.Clone(UI.Path(self.parts.info, 'AchieveObj/LineBg_01'), parent, 'Header')
	UI.Place(h, x, y, w or 466, 30)
	UI.StripLang(h)
	local t = UI.Path(h, 'Text')
	UI.SetText(t, nil, str)
	return h
end

-- ----------------------------------------------------------------------------------------------------- the screen
function M:Close()
	if self.layer ~= nil and not tolua.isnull(self.layer) then UnityEngine.Object.Destroy(self.layer) end
	self.layer, self.page = nil, nil
	self:CloseDialog()
end

-- the profile screen (desk background, wooden tabs on the left, the parchment page) with our top bar
function M:Open(tab)
	if self:Parts() == nil then return end
	self:Close()
	self.tab = tab
	local s = self:Screen('RevivalGuild', function() M:Close() end)
	self.layer, self.title, self.tabGroup, self.right = s.layer, s.title, s.tabGroup, s.right
	self:SetTitle(T('guilds'))
	UI.Send(9120, 'Protocol.request9120', {})
end

-- that screen, empty: { layer, title (Text), tabGroup, right (the parchment) }; also the lobby window's (Lobby.lua)
function M:Screen(name, onBack)
	local s = { layer = UI.Layer(name, 1, nil) }
	local panel = UI.Clone(UI.Path(self.parts.profile, 'Panel'), s.layer.transform, 'Panel')
	setImg(UI.Path(panel, 'Background'), SPR.background)
	-- top bar: the strip and the back button with the title (resources and player info are C#-driven: left out)
	local root = UI.Path(panel, 'TopFrameRoot')
	local bar = UI.Clone(self.parts.topbars, root, 'TopBar')
	destroyChildren(bar, { Background = true, BtnBack = true })
	local back = UI.Path(bar, 'BtnBack')
	show(back, true)
	s.title = UI.Path(back, 'ChangeNameObj/Title')
	show(UI.Path(back, 'ChangeNameObj/Sign'), false)
	UI.OnClick(back, onBack)
	s.tabGroup = UI.Path(panel, 'Panel/LeftPanel/LeftTapGroup/UITabGroup')
	-- the profile's own tabs came with the clone: hidden until the guild tabs are built (9120's answer), so they never show
	if s.tabGroup ~= nil then for k = 0, s.tabGroup.childCount - 1 do show(s.tabGroup:GetChild(k), false) end end
	s.right = UI.Path(panel, 'Panel/RightPanel')
	destroyChildren(s.right)
	return s
end

function M:SetTitle(s)
	if self.title ~= nil and not tolua.isnull(self.title) then setTxt(self.title, s) end
end

-- the left tabs (the profile's Tab01..05 look: TabDefault, TabActive highlight, title colours)
function M:Tabs(keys, active)
	self:TabRow(self.tabGroup, keys, active, T, function(key) M:ShowTab(key) end)
	self:TabDots()
end
function M:TabRow(g, keys, active, label, onTab)
	if g == nil or tolua.isnull(g) then return end
	local tmpl = g:GetChild(0)
	for k = g.childCount - 1, 1, -1 do
		local old = g:GetChild(k).gameObject
		old.name = 'Old' -- it stays until the end of the frame: TabDots must not find it
		UnityEngine.Object.Destroy(old)
	end
	show(tmpl, false)
	for i, key in ipairs(keys) do
		local e = UI.Clone(tmpl, g, 'Tab_' .. key)
		UI.StripLang(e)
		for _, part in ipairs({ 'TabBg', 'Highlight', 'Title' }) do
			local x = UI.Path(e, part)
			local gr = x and x:GetComponent(typeof(UnityEngine.UI.Graphic))
			if gr ~= nil then gr.enabled = true end
		end
		local on = key == active
		show(UI.Path(e, 'Highlight'), on)
		local title = UI.Path(e, 'Title')
		setTxt(title, label(key), on and TAB_ON or TAB_OFF)
		fit(title, 11)
		UI.OnClick(e, function() onTab(key) end)
	end
	tmpl:SetAsLastSibling()
end

-- red dots (response9134): what can be claimed or decided, on the lobby's Guild button and on the window's tabs
function M:Dot(parent, x, y, size, on)
	local dot = parent:Find('Red')
	if dot == nil then
		if not on then return end
		dot = UI.Box(parent, 'Red', x, y, size, size)
		local di = dot.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
		di.sprite = sprite(SPR.red)
		di.raycastTarget = false
	end
	show(dot, on)
end
function M:TabDots()
	local g, d = self.tabGroup, self.dots or {}
	if g == nil or tolua.isnull(g) then return end
	for key, n in pairs({ overview = d.chests or 0, tasks = d.tasks or 0, requests = d.requests or 0 }) do
		local tab = g:Find('Tab_' .. key)
		if tab ~= nil then self:Dot(tab, 40, 26, 22, n > 0) end
	end
end

-- the parchment's content, cleared for each page
function M:Page()
	if self.page ~= nil and not tolua.isnull(self.page) then UnityEngine.Object.Destroy(self.page.gameObject) end
	self.page = UI.Box(self.right, 'Page', 0, 0, 969, 589)
	return self.page
end

local IN_TABS = { 'overview', 'memberTab', 'tasks', 'board', 'ranking', 'requests' }
local OUT_TABS = { 'find', 'createTab', 'ranking' }

function M:ShowTab(key)
	if key == 'board' then M:OpenBoard() return end
	if key == 'ranking' then M:OpenRanking() return end
	self.tab = key
	local inGuild = self.mine ~= nil and (self.mine.inGuild or 0) == 1
	if inGuild then
		local g = self.mine.guild
		-- Requests is for officers and the leader (e.g. still open after a hand-over): Overview instead
		if key == 'requests' and (g.myRole or 0) < 1 then key = 'overview'; self.tab = key end
		local keys = {}
		for _, k in ipairs(IN_TABS) do if k ~= 'requests' or g.myRole >= 1 then keys[#keys + 1] = k end end
		self:Tabs(keys, key)
		self:SetTitle(g.brief.name)
		if key == 'overview' then self:RenderOverview(g)
		elseif key == 'memberTab' then self:RenderMembers(g)
		elseif key == 'tasks' then self:Page(); UI.Send(9130, 'Protocol.request9130', {})
		elseif key == 'requests' then self:Page(); UI.Send(9128, 'Protocol.request9128', {}) end
	else
		self:Tabs(OUT_TABS, key)
		self:SetTitle(T('guilds'))
		if key == 'find' then self:RenderFind(self.browse or {}) elseif key == 'createTab' then self:RenderCreate() end
	end
end

-- ---------------------------------------------------------------------------------------------------- overview
local function leaderId(g)
	for _, m in ipairs(g.members or {}) do if m.role == 2 then return m.userId end end
	return 0
end

-- the profile's overview page, its parts holding the guild: emblem in the avatar disc, name + ID, description; members /
-- your points / season wins in the three social boxes; the two chests under "Guild chests"; the emblem on the hero pedestal
-- with leader, joining and minimum level in the three hero boxes. Leader and officers edit through the pencils.
function M:RenderOverview(g)
	local page = self:Page()
	local info = UI.Clone(self.parts.info, page, 'Info')
	UI.Place(info, 0, 0, 969, 589)
	local b = g.brief
	local canEdit = (g.myRole or 0) >= 1
	-- head
	local head = UI.Path(info, 'HeadInfoObj')
	local av = UI.Path(head, 'EditAvatar/Avatar')
	self:Avatar(av, 85, nil, nil, b.icon)
	show(UI.Path(head, 'EditAvatar/EditIcon'), canEdit)
	UI.OnClick(UI.Path(head, 'EditAvatar/EditAvatarButton'), function() if canEdit then M:OpenSettings(b) end end)
	show(UI.Path(head, 'AvatarRedPoint'), false)
	local nameBtn = UI.Path(head, 'EditNameButton')
	local nameObj = UI.Path(nameBtn, 'EditNameObj')
	show(UI.Path(nameObj, 'EditIcon'), canEdit)
	local nm = self:Label(nameBtn, b.name, -25, 0, 300, 45, 30, INK, UnityEngine.TextAnchor.MiddleLeft)
	nm.fontStyle = UI.Enum('UnityEngine.FontStyle, UnityEngine.TextRenderingModule', 'Bold')
	fit(nm.transform, 18)
	local w = math.min(300, nm.preferredWidth)
	self:Label(nameBtn, 'ID:' .. tostring(b.id), -175 + w + 72, 0, 110, 45, 22, MUTED, UnityEngine.TextAnchor.MiddleLeft)
	UI.OnClick(nameBtn, function() if canEdit then M:OpenSettings(b) end end)
	local sign = UI.Path(head, 'EditSignButton')
	setTxt(UI.Path(sign, 'Text'), (b.desc or '') ~= '' and b.desc or T('noDesc'))
	show(UI.Path(sign, 'EditIcon'), canEdit)
	UI.OnClick(sign, function() if canEdit then M:OpenSettings(b) end end)
	-- social boxes: members, your points this week, season wins
	local soc = UI.Path(info, 'SocialObj')
	local boxes = { { 'view (1)', SPR.fans, tostring(b.members) .. '/' .. tostring(b.max) },
		{ 'view', SPR.cheese, tostring(g.myWeekCheese or 0) }, { 'view (2)', SPR.wins, tostring(g.seasonWins or 0) } }
	for _, x in ipairs(boxes) do
		local v = UI.Path(soc, x[1])
		setImg(UI.Path(v, 'Image'), x[2])
		img(UI.Path(v, 'Image')).preserveAspect = true
		setTxt(UI.Path(v, 'Text'), x[3])
		-- no click (the profile's opens visitors / fans / likes); not interactable = false, which draws them faded
		local bt = v:GetComponent(typeof(UnityEngine.UI.Button))
		if bt ~= nil then UI.OnClick(bt, function() end); bt.transition = UnityEngine.UI.Selectable.Transition.None end
	end
	show(UI.Path(soc, 'view (3)'), false)
	-- chests: the achievements header, two chest rows over the achievements and battle record blocks
	local ach = UI.Path(info, 'AchieveObj')
	for k = 1, 4 do show(UI.Path(ach, 'StatisticItem_' .. k), false) end
	UI.StripLang(ach)
	setTxt(UI.Path(ach, 'LineBg_01/Text'), T('chests'))
	show(UI.Path(info, 'BattleRecordObj'), false)
	local y = 30
	for _, ch in ipairs(g.chests or {}) do
		if y > -260 then self:ChestCard(info, ch, -184, y) end
		y = y - 134
	end
	-- the right column (the profile's hero pedestal): guild facts as label / value rows; the emblem is already in the head
	local hero = UI.Path(info, 'HeroObj')
	UI.StripLang(hero)
	for k = 0, hero.childCount - 1 do local c = hero:GetChild(k); if c.name ~= 'TitleBg' then show(c, false) end end
	setTxt(UI.Path(hero, 'TitleBg/Text'), T('guildInfo'))
	local founded = (g.created or 0) > 0 and os.date('%Y-%m-%d', g.created) or '-'
	local rows = {
		{ T('leader'), b.leader or '' },
		{ T('joining'), b.joinMode == 1 and T('byApp') or T('anyone') },
		{ T('minLevel'), T('lv') .. ' ' .. tostring(b.minLevel) },
		{ T('founded'), founded },
		{ T('yourRank'), (g.myRankWeek or 0) > 0 and ('#' .. tostring(g.myRankWeek)) or '-' },
	}
	local y = 150
	for k, r in ipairs(rows) do
		local l = self:Label(hero, r[1], -65, y, 180, 34, 20, MUTED, UnityEngine.TextAnchor.MiddleLeft)
		fit(l.transform, 13)
		local v = self:Label(hero, r[2], 65, y, 180, 34, 22, INK, UnityEngine.TextAnchor.MiddleRight)
		fit(v.transform, 13)
		if k == 1 then UI.ProfileArea(hero, 0, y, 320, 50, leaderId(g), function() M:Close() end) end
		if k < #rows then UI.Rect(hero, 'Line', 0, y - 28, 300, 2, Color.New(0.55, 0.36, 0.2, 0.3)) end
		y = y - 56
	end
end

-- a guild chest as a battle pass task card (like the Tasks page): the points icon, "Weekly chest · time left", the points bar,
-- the chest in the reward slot; a full chest glows (the card's finished look) and claims on tap; claimed ones are dimmed
function M:ChestCard(parent, ch, x, y)
	local c = UI.Clone(self.parts.taskItem, parent, 'Chest')
	UI.Place(c, x, y, 424, 122)
	local s = 460 / 424
	c.localScale = Vector3.New(s, s, 1)
	local claimable = ch.state == 1
	show(UI.Path(c, 'Tasks/UnFinishTask'), not claimable)
	show(UI.Path(c, 'Tasks/FinishTask'), claimable)
	show(UI.Path(c, 'Tasks/UI_Lobby_Main_Task_Effect'), claimable)
	local icon = UI.Path(c, 'Tasks/ImgIcon/AwatarIcon')
	if icon ~= nil then setImg(icon, SPR.cheese); img(icon).preserveAspect = true end
	local award = UI.Path(c, 'Tasks/AwardObj/TaskAward')
	setImg(award, SPR.chest)
	img(award).preserveAspect = true
	if ch.type == 2 then img(award).color = Color.New(1, 0.85, 0.55, 1) end
	setTxt(UI.Path(c, 'Tasks/AwardObj/TaskAwardNum'), '')
	local past = ch.endTime <= now()
	local when = past and (T('claimWithin') .. ' ' .. fmtLeft(ch.claimUntil - now())) or fmtLeft(ch.endTime - now())
	UI.StripLang(c)
	setTxt(UI.Path(c, 'Tasks/TaskDes'), (ch.type == 1 and T('weekly') or T('monthly')) .. '  ·  ' .. when)
	local prog = UI.Path(c, 'Tasks/ProgressBG/Progress')
	img(prog).fillAmount = ch.target > 0 and math.min(1, ch.cheese / ch.target) or 0
	local over = ch.state == 2 or ch.state == 3
	show(UI.Path(prog, 'TextProgress'), not over)
	setTxt(UI.Path(prog, 'TextProgress'), tostring(ch.cheese) .. '/' .. tostring(ch.target))
	show(UI.Path(prog, 'FinishTxt'), over)
	setTxt(UI.Path(prog, 'FinishTxt'), ch.state == 2 and T('claimed') or ((ch.mine or 0) > 0 and T('claimedElsewhere') or T('notEligible')))
	if over then c.gameObject:AddComponent(typeof(UnityEngine.CanvasGroup)).alpha = 0.6 end
	UI.OnClick(c, function()
		if claimable then UI.Send(9132, 'Protocol.request9132', { type = ch.type, period = ch.period }) end
	end)
	return c
end

-- ------------------------------------------------------------------------------------------------------ members
-- friend list rows (two columns): avatar, name, role tag, level, rank icon, this week's points (cheese), online dot
local ROLE_KEY = { [2] = 'leader', [1] = 'officer', [0] = 'member' }
function M:MemberRow(parent, m, w)
	local r = UI.Clone(self.parts.friendItem, parent, 'Member')
	UI.Place(r, 0, 0, 487, 122)
	local sc = w / 487
	r.localScale = Vector3.New(sc, sc, 1)
	self:Avatar(UI.Path(r, 'Avatar'), 84, m.avatarIcon, m.frameIcon, nil)
	local nick = UI.Path(r, 'NameObj/NickName')
	show(nick, true)
	setTxt(nick, plainName(m.name), INK)
	fit(nick, 14)
	-- role tag: the yellow / green labels of the friend row
	UI.StripLang(r)
	show(UI.Path(r, 'Apply'), m.role == 2)
	show(UI.Path(r, 'Recommend'), m.role == 1)
	setTxt(UI.Path(r, 'Apply/(txt)Text'), T('leader'))
	setTxt(UI.Path(r, 'Recommend/(txt)Text'), T('officer'))
	-- status line: level, online / last seen
	show(UI.Path(r, 'PlayerId'), false)
	show(UI.Path(r, 'StatusIcon'), true)
	local st = UI.Path(r, 'Status')
	show(st, true)
	setTxt(st, T('lv') .. ' ' .. m.level .. (m.online == 1 and ('  ' .. T('online')) or ''), MUTED)
	-- the right box: this week's points under the rank icon
	show(UI.Path(r, 'Stars'), false)
	show(UI.Path(r, 'MaxRankObj'), false)
	show(UI.Path(r, 'Fighting'), false)
	local rank = UI.Path(r, 'Rank')
	if (m.rankIcon or '') ~= '' then setImg(rank, m.rankIcon); img(rank).preserveAspect = true else show(rank, false) end
	if m.weekCheese ~= nil and m.role ~= -1 then
		-- this week's points at the end of the status line (a child of it, so they share its anchors)
		-- in one column for every row: after the widest status ("Lv 99  online")
		local stw = UI.RT(st).sizeDelta.x
		local t = txt(st)
		local shown = t.text
		t.text = T('lv') .. ' 99  ' .. T('online')
		local col = t.preferredWidth
		t.text = shown
		self:Points(st, m.weekCheese, -stw / 2 + col + 110, 0, 52, MUTED) -- the status text is drawn at half scale
	end
	UI.ProfileArea(UI.Path(r, 'Avatar'), 0, 0, 100, 100, m.userId, function() M:Close() end)
	return r
end

function M:RenderMembers(g)
	local page = self:Page()
	self:Header(page, T('memberTab') .. '  ' .. tostring(#(g.members or {})) .. '/' .. tostring(g.brief.max), 0, 262, 900)
	local list = UI.ScrollList(page, 0, -30, 940, 520, 6)
	UI.Item(list, 12, 940) -- room for the role tags that stick out above the first row
	local ms = g.members or {}
	for i = 1, #ms, 2 do
		local it = UI.Item(list, 118, 940)
		for k = 0, 1 do
			local m = ms[i + k]
			if m ~= nil then
				local cell = UI.Box(it, 'Cell', -235 + k * 470, 0, 460, 115)
				local r = self:MemberRow(cell, m, 460)
				local bg = UI.Path(r, 'Background')
				UI.OnClick(bg, function() M:MemberActions(g, m) end)
			end
		end
	end
	-- leave: at the end of the list
	local it = UI.Item(list, 90, 940)
	local leaveBtn
	leaveBtn = self:Button(it, T('leave'), 0, 0, 260, 64, function()
		if self.armed ~= leaveBtn then self.armed = leaveBtn; UI.SetText(leaveBtn, '(txt)Text', T('confirmLeave')) return end
		self.armed = nil
		UI.Send(9126, 'Protocol.request9126', {})
	end)
end

-- what the leader / an officer may do with a member: a small dialog in the Settings frame
function M:MemberActions(g, m)
	local me = g.myRole
	local acts = {}
	if me == 2 and m.role == 0 then acts[#acts + 1] = { 'mkOfficer', 1 } end
	if me == 2 and m.role == 1 then acts[#acts + 1] = { 'mkMember', 2 } end
	if me == 2 and m.role < 2 then acts[#acts + 1] = { 'mkLeader', 4 } end
	if (me == 2 and m.role < 2) or (me == 1 and m.role == 0) then acts[#acts + 1] = { 'remove', 3 } end
	if #acts == 0 then return UI.Profile(m.userId, function() M:Close() end) end
	table.insert(acts, 1, { 'profile' })
	local frame = self:Dialog(plainName(m.name), 620, 140 + #acts * 84)
	local y = (#acts - 1) * 42 - 20
	for _, a in ipairs(acts) do
		local b
		b = self:Button(frame, a[2] and T(a[1]) or UI.Text('profile_1') or 'Profile', 0, y, 360, 70, function()
			if a[2] == nil then
				M:CloseDialog()
				return UI.Profile(m.userId, function() M:Close() end)
			end
			if self.armed ~= b then self.armed = b; UI.SetText(b, '(txt)Text', T('sure')) return end
			self.armed = nil
			M:CloseDialog()
			UI.Send(9127, 'Protocol.request9127', { userId = m.userId, action = a[2] })
		end)
		y = y - 84
	end
end

-- ---------------------------------------------------------------------------------------------------------- tasks
-- the battle pass task cards: description, progress bar, the cheese reward; a finished one lights up and is claimed by a tap
local TASK_KEY = { [7] = 't_damage', [9] = 't_heal', [1] = 't_defeat', [8] = 't_shield', [12] = 't_summon', [103] = 't_login', [901] = 't_post' }
local function taskText(t)
	local key = t.kind == 13 and (t.para == 1 and 't_win' or 't_play') or TASK_KEY[t.kind]
	if key == nil then return '#' .. t.id end
	local f = T(key)
	return string.find(f, '%d', 1, true) and string.format(f, t.target) or f
end
function M:TaskCard(parent, t, x, y)
	local c = UI.Clone(self.parts.taskItem, parent, 'Task')
	UI.Place(c, x, y, 424, 122)
	local done = t.step >= t.target
	local claimable = done and t.claimed ~= 1
	show(UI.Path(c, 'Tasks/UnFinishTask'), not claimable)
	show(UI.Path(c, 'Tasks/FinishTask'), claimable)
	show(UI.Path(c, 'Tasks/UI_Lobby_Main_Task_Effect'), claimable)
	local icon = UI.Path(c, 'Tasks/ImgIcon/AwatarIcon')
	if icon ~= nil then
		local ic = img(icon)
		ic.sprite = sprite(self.mine and self.mine.guild and emblemPath(self.mine.guild.brief.icon % 100) or emblemPath(1))
		ic.color = TINTS[math.floor((self.mine and self.mine.guild and self.mine.guild.brief.icon or 0) / 100) + 1] or TINTS[1]
		ic.preserveAspect = true
	end
	setImg(UI.Path(c, 'Tasks/AwardObj/TaskAward'), SPR.cheese)
	img(UI.Path(c, 'Tasks/AwardObj/TaskAward')).preserveAspect = true
	setTxt(UI.Path(c, 'Tasks/AwardObj/TaskAwardNum'), tostring(t.cheese))
	setTxt(UI.Path(c, 'Tasks/TaskDes'), taskText(t))
	local prog = UI.Path(c, 'Tasks/ProgressBG/Progress')
	img(prog).fillAmount = t.target > 0 and math.min(1, t.step / t.target) or 0
	show(UI.Path(prog, 'TextProgress'), t.claimed ~= 1)
	setTxt(UI.Path(prog, 'TextProgress'), tostring(math.min(t.step, t.target)) .. '/' .. tostring(t.target))
	show(UI.Path(prog, 'FinishTxt'), t.claimed == 1)
	UI.StripLang(c)
	setTxt(UI.Path(prog, 'FinishTxt'), T('claimed'))
	if t.claimed == 1 then
		local cg = c.gameObject:AddComponent(typeof(UnityEngine.CanvasGroup))
		cg.alpha = 0.6
	end
	UI.OnClick(c, function() if claimable then UI.Send(9131, 'Protocol.request9131', { id = t.id }) end end)
	return c
end
function M:RenderTasks(tb)
	local page = self:Page()
	for _, period in ipairs({ 1, 2 }) do
		local cx = period == 1 and -228 or 228
		local left = period == 1 and (tb.dayEnd or 0) or (tb.weekEnd or 0)
		self:Header(page, (period == 1 and T('daily') or T('weeklyTasks')) .. '  ·  ' .. T('resetsIn') .. ' ' .. fmtLeft(left - now()), cx, 262, 440)
		local y = 175
		for _, t in ipairs(tb.tasks or {}) do
			if t.period == period then
				self:TaskCard(page, t, cx, y)
				y = y - 132
			end
		end
	end
	self:Label(page, T('tasksInfo'), 0, -215, 900, 40, 19, MUTED)
end

-- -------------------------------------------------------------------------------------------------------- requests
function M:RenderRequests(tb)
	local page = self:Page()
	self:Header(page, T('requests'), 0, 262, 900)
	if #(tb.list or {}) == 0 then self:Label(page, T('noRequests'), 0, 60, 800, 50, 24, MUTED) return end
	local list = UI.ScrollList(page, 0, -30, 940, 520, 6)
	UI.Item(list, 12, 940) -- room for the tag that sticks out above the first row
	for _, m in ipairs(tb.list) do
		local it = UI.Item(list, 118, 940)
		local cell = UI.Box(it, 'Cell', -170, 0, 600, 115)
		m.role = -1
		local r = self:MemberRow(cell, m, 560)
		show(UI.Path(r, 'Stars'), false)
		show(UI.Path(r, 'Apply'), true)
		setTxt(UI.Path(r, 'Apply/(txt)Text'), T('applies'))
		UI.OnClick(UI.Path(r, 'Background'), function() UI.Profile(m.userId, function() M:Close() end) end)
		self:Button(it, T('accept'), 225, 0, 150, 60, function() UI.Send(9129, 'Protocol.request9129', { userId = m.userId, accept = 1 }) end, true)
		self:Button(it, T('decline'), 375, 0, 140, 60, function() UI.Send(9129, 'Protocol.request9129', { userId = m.userId, accept = 0 }) end)
	end
end

-- ------------------------------------------------------------------------------------------------------- not in one
-- Find: search field, guild rows from the leaderboard (List1 row, emblem in the avatar disc, name, members / level), Join
function M:GuildRow(parent, b)
	-- the leaderboard row at its own size: the emblem in the rank column, name + description (or leader), the member count in
	-- the score slot; Join / Apply beside it
	local it = UI.Clone(UI.Path(self.parts.rank, 'Panel/ImageBg/Center/Scroll View/Viewport/Content/Item'), parent, 'Guild')
	UI.Place(it, -130, 0, 587, 103)
	UI.StripLang(it)
	show(UI.Path(it, 'rank/img_rank'), false)
	setTxt(UI.Path(it, 'rank/text_rank'), '')
	local rk = UI.Path(it, 'rank')
	self:Icon(rk, b.icon, 0, 0, 58)
	local icon = UI.Path(it, 'icon')
	local ip = UI.RT(icon).anchoredPosition
	show(icon, false)
	local info = UI.Path(it, 'info')
	local fp = UI.RT(info).anchoredPosition
	UI.RT(info).anchoredPosition = Vector2.New(fp.x - 80, fp.y) -- into the avatar slot's room
	show(UI.Path(info, 'text_name'), true)
	setTxt(UI.Path(info, 'text_name'), b.name)
	local lvl = T('lv') .. ' ' .. b.minLevel .. '+  ·  ' .. (b.joinMode == 1 and T('byApp') or T('anyone'))
	setTxt(UI.Path(info, 'text_sign'), ((b.desc or '') ~= '' and b.desc or (T('leader') .. ': ' .. b.leader)) .. '\n' .. lvl)
	fit(UI.Path(info, 'text_sign'), 12)
	show(UI.Path(it, 'img_grade'), false)
	local sc = UI.Path(it, 'Score')
	show(sc, true)
	setTxt(sc:GetChild(1), T('memberTab'))
	setTxt(UI.Path(sc, 'Text'), tostring(b.members) .. '/' .. tostring(b.max))
	fit(UI.Path(sc, 'Text'), 14)
	local label, can = T('join'), true
	if b.canJoin == 1 then label = T('apply') elseif b.canJoin == 2 then label, can = T('full'), false elseif b.canJoin == 3 then label, can = T('lv') .. ' ' .. b.minLevel .. '+', false end
	local btn = self:Button(parent, label, 315, 0, 170, 66, function() if can then UI.Send(9125, 'Protocol.request9125', { guildId = b.id }) end end, can)
	if not can then self:Disable(btn) end
	UI.OnClick(it, function() M:OpenPublic(b.id) end)
	return it
end

function M:RenderFind(list)
	local page = self:Page()
	self.searchField = self:Input(page, T('search'), self.lastSearch or '', -160, 250, 520, 56, 20)
	self:Button(page, T('searchBtn'), 185, 250, 150, 58, function()
		self.lastSearch = self.searchField.text
		UI.Send(9121, 'Protocol.request9121', { search = self.searchField.text })
	end, true)
	self:Button(page, T('shuffle'), 345, 250, 150, 58, function()
		self.lastSearch = ''
		UI.Send(9121, 'Protocol.request9121', { search = '' })
	end)
	if list == nil or #list == 0 then
		self:Label(page, (self.lastSearch or '') ~= '' and T('noResult') or T('none'), 0, 40, 800, 60, 26, MUTED)
		self:Button(page, T('create'), 0, -60, 300, 72, function() M:ShowTab('createTab') end, true)
		return
	end
	local sl = UI.ScrollList(page, 0, -35, 900, 500, 6)
	for _, b in ipairs(list) do
		local it = UI.Item(sl, 108, 900)
		self:GuildRow(it, b)
	end
end

-- Create (and the leader's settings): the same form; on the page, or in a dialog for an existing guild
function M:Form(parent, g, x0, submitLabel, onSubmit)
	local s = { icon = g and g.icon or 1, joinMode = g and g.joinMode or 0, minLevel = g and g.minLevel or 1 }
	local L = x0 - 200
	self:Label(parent, T('name'), L, 215, 400, 34, 22, MUTED, UnityEngine.TextAnchor.MiddleLeft)
	local name = self:Input(parent, T('name'), g and g.name or '', L, 175, 400, 56, 16)
	self:Label(parent, T('desc'), L, 125, 400, 34, 22, MUTED, UnityEngine.TextAnchor.MiddleLeft)
	local desc = self:Input(parent, T('desc'), g and g.desc or '', L, 70, 400, 84, 120)
	desc.lineType = UI.Enum('UnityEngine.UI.InputField+LineType, UnityEngine.UI', 'MultiLineSubmit')
	-- joining: the Settings switch (two options)
	self:Label(parent, T('joining'), L, 0, 400, 34, 22, MUTED, UnityEngine.TextAnchor.MiddleLeft)
	self:Switch(parent, L + 40, -45, T('anyoneShort'), T('applyShort'), s.joinMode, function(v) s.joinMode = v end)
	-- minimum level: - value +
	local lvl = self:Label(parent, T('minLevel') .. ': ' .. s.minLevel, L, -115, 240, 40, 22, INK)
	self:Button(parent, '-', L - 160, -115, 70, 56, function() s.minLevel = math.max(1, s.minLevel == 5 and 1 or s.minLevel - 5); lvl.text = T('minLevel') .. ': ' .. s.minLevel end)
	self:Button(parent, '+', L + 160, -115, 70, 56, function() s.minLevel = math.min(200, s.minLevel == 1 and 5 or s.minLevel + 5); lvl.text = T('minLevel') .. ': ' .. s.minLevel end)
	-- emblem: preview, 13 emblems, 8 tints
	local R = x0 + 230
	self:Label(parent, T('icon'), R, 215, 400, 34, 22, MUTED)
	local preview = self:Icon(parent, s.icon, R, 145, 110)
	self.emblemCells, self.tintCells = {}, {}
	local function mark()
		local emblem, tint = s.icon % 100, math.floor(s.icon / 100)
		M.SetIcon(preview, s.icon)
		for i, c in ipairs(self.emblemCells) do
			M.SetIcon(c, tint * 100 + i)
			c.transform.parent.localScale = (i == emblem) and Vector3.New(1.25, 1.25, 1) or Vector3.New(1, 1, 1)
			if i ~= emblem then local col = c.color; c.color = Color.New(col.r, col.g, col.b, 0.55) end
		end
		for t, c in ipairs(self.tintCells) do
			M.SetIcon(c, (t - 1) * 100 + emblem)
			c.transform.parent.localScale = (t - 1 == tint) and Vector3.New(1.3, 1.3, 1) or Vector3.New(1, 1, 1)
		end
	end
	local function cell(icon, x, y, size, fn)
		local i = self:Icon(parent, icon, x, y, size)
		local root = i.transform.parent
		local hit = root.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
		hit.color = Color.New(1, 1, 1, 0.004)
		local bt = root.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
		UI.OnClick(bt, function() fn(); mark() end)
		return i
	end
	for i = 1, EMBLEMS do
		local col, row = (i - 1) % 7, math.floor((i - 1) / 7)
		self.emblemCells[i] = cell(i, R + (col - 3) * 60, 45 - row * 62, 52, function() s.icon = math.floor(s.icon / 100) * 100 + i end)
	end
	for t = 1, #TINTS do
		self.tintCells[t] = cell((t - 1) * 100 + 1, R + (t - 4.5) * 54, -85, 44, function() s.icon = (t - 1) * 100 + s.icon % 100 end)
	end
	mark()
	local btn = self:Button(parent, submitLabel, R, -190, 330, 74, function()
		onSubmit({ name = name.text, desc = desc.text, icon = s.icon, joinMode = s.joinMode, minLevel = s.minLevel })
	end, true)
	return btn
end

function M:RenderCreate()
	local page = self:Page()
	local cost = self.mine and self.mine.createCost or 0
	local btn = self:Form(page, nil, 0, T('create'), function(req) UI.Send(9123, 'Protocol.request9123', req) end)
	-- the price under the button: free for your first guild, then crystals
	local bp = UI.RT(btn).anchoredPosition
	if cost > 0 then
		local d = UI.Box(page, 'Crystal', bp.x - 30, bp.y - 58, 34, 34)
		local di = d.gameObject:AddComponent(typeof(UnityEngine.UI.Image))
		di.sprite = sprite(SPR.crystal)
		di.preserveAspect = true
		self:Label(page, tostring(cost), bp.x + 25, bp.y - 58, 80, 34, 24, INK, UnityEngine.TextAnchor.MiddleLeft)
	else
		self:Label(page, T('firstFree'), bp.x, bp.y - 58, 330, 34, 20, MUTED)
	end
	self:Label(page, T('startInfo'), -230, -230, 440, 60, 18, MUTED)
end

-- ---------------------------------------------------------------------------------------------------------- dialogs
function M:CloseDialog()
	if self.dialog ~= nil and not tolua.isnull(self.dialog) then UnityEngine.Object.Destroy(self.dialog) end
	self.dialog = nil
end
-- a dialog in the Settings frame (title, close button), w x h; returns the frame to fill
function M:Dialog(title, w, h)
	self:CloseDialog()
	self.dialog = UI.Layer('RevivalGuildDialog', 0.6, function() M:CloseDialog() end)
	local panel = UI.Clone(self.parts.frame, self.dialog.transform, 'Panel')
	local frame = UI.Path(panel, 'Bg')
	destroyChildren(frame, { ['(txt)TextTitle'] = true, BtnClose = true })
	if w ~= nil then UI.RT(frame).sizeDelta = Vector2.New(w, h) end
	-- a tap on the frame must not close the dialog
	local fb = frame.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
	fb.transition = UnityEngine.UI.Selectable.Transition.None
	UI.SetText(frame, '(txt)TextTitle', title)
	UI.OnClick(UI.Path(frame, 'BtnClose'), function() M:CloseDialog() end)
	return frame
end
function M:OpenSettings(g)
	if self:Parts() == nil then return end
	local frame = self:Dialog(T('settings'))
	self:Form(frame, g, 0, T('save'), function(req) UI.Send(9124, 'Protocol.request9124', req) end)
end

-- another guild's page (a profile's guild box, a row in Find): emblem, name, description, leader, Join / Apply
function M:OpenPublic(guildId)
	UI.Send(9122, 'Protocol.request9122', { guildId = guildId })
end
function M.OnPublic(retCode, tb)
	if retCode ~= 0 or tb == nil or tb.guild == nil or tb.guild.brief == nil then return end
	if M:Parts() == nil then return end
	local b = tb.guild.brief
	if M.mine ~= nil and (M.mine.inGuild or 0) == 1 and M.mine.guild.brief.id == b.id then M:Open('overview') return end
	local frame = M:Dialog(b.name, 900, 520)
	local av = UI.Box(frame, 'Avatar', -300, 60, 160, 160)
	M:Avatar(av, 160, nil, nil, b.icon)
	M:Label(frame, (b.desc or '') ~= '' and b.desc or T('noDesc'), 110, 110, 520, 110, 24, INK)
	M:Label(frame, T('leader') .. ': ' .. b.leader, 110, 20, 520, 36, 22, MUTED)
	UI.ProfileArea(frame, 110, 20, 520, 44, leaderId(tb.guild), function() M:CloseDialog(); M:Close() end)
	M:Label(frame, b.members .. '/' .. b.max .. ' ' .. T('members') .. '   ·   ' .. (b.joinMode == 1 and T('byApp') or T('anyone')) ..
		'   ·   ' .. T('lv') .. ' ' .. b.minLevel .. '+', 110, -25, 600, 36, 20, MUTED)
	local inGuild = M.mine ~= nil and (M.mine.inGuild or 0) == 1
	if not inGuild then
		local label, can = T('join'), true
		if b.canJoin == 1 then label = T('apply') elseif b.canJoin == 2 then label, can = T('full'), false elseif b.canJoin == 3 then label, can = T('lv') .. ' ' .. b.minLevel .. '+', false end
		local btn = M:Button(frame, label, 0, -170, 300, 76, function()
			if can then UI.Send(9125, 'Protocol.request9125', { guildId = b.id }); M:CloseDialog() end
		end, can)
		if not can then M:Disable(btn) end
	end
end

-- ---------------------------------------------------------------------------------------------------------- ranking
-- the game's leaderboard board: Points / Wins on the side tabs, This season / All time in the date box, rows with medals,
-- the emblem in the avatar disc, the score in the row's score slot; my guild pinned at the bottom
function M:OpenRanking()
	if self:Parts() == nil then return end
	self:CloseDialog()
	self.dialog = UI.Layer('RevivalGuildRanking', 0.6, function() M:CloseDialog() end)
	local panel = UI.Clone(UI.Path(self.parts.rank, 'Panel'), self.dialog.transform, 'Panel')
	local bg = UI.Path(panel, 'ImageBg')
	local fb = bg.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
	fb.transition = UnityEngine.UI.Selectable.Transition.None
	UI.StripLang(bg)
	self.rankUI = bg
	setTxt(UI.Path(bg, 'Top/Title'), T('guildRanking'))
	-- the board has no close button of its own (it sits in the PvP screen): the dialog frame's X at its top right corner
	local x = UI.Clone(UI.Path(self.parts.frame, 'Bg/BtnClose'), bg, 'BtnClose')
	local xr, br = UI.RT(x), UI.RT(bg)
	xr.anchorMin, xr.anchorMax = Vector2.New(1, 1), Vector2.New(1, 1)
	xr.anchoredPosition = Vector2.New(-10, -10)
	UI.OnClick(x, function() M:CloseDialog() end)
	show(UI.Path(bg, 'Left/Btn2'), false)
	for key, path in pairs({ [1] = 'Left/Btn1', [2] = 'Left/Btn3' }) do
		local b = UI.Path(bg, path)
		local tg = b:GetComponent(typeof(UnityEngine.UI.Toggle))
		if tg ~= nil then UnityEngine.Object.DestroyImmediate(tg) end
		local bt = b.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
		UI.OnClick(bt, function() self.rankBy = key; self:RequestRanking() end)
	end
	-- the date box: This season <-> All time
	local dd = UI.Path(bg, 'Top/Dropdown')
	show(UI.Path(dd, 'Template'), false)
	local ddb = dd.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
	UI.OnClick(ddb, function() self.rankScope = (self.rankScope or 1) == 1 and 2 or 1; self:RequestRanking() end)
	self:RequestRanking()
end
function M:RequestRanking()
	UI.Send(9133, 'Protocol.request9133', { scope = self.rankScope or 1, by = self.rankBy or 1 })
end
function M:RankRow(it, row, score, label)
	show(UI.Path(it, 'rank/img_rank'), row.rank <= 3)
	if row.rank <= 3 then setImg(UI.Path(it, 'rank/img_rank'), SPR['medal' .. row.rank]) end
	setTxt(UI.Path(it, 'rank/text_rank'), row.rank <= 3 and '' or tostring(row.rank > 0 and row.rank or '-'))
	self:Avatar(UI.Path(it, 'icon'), 84, nil, nil, row.guild.icon)
	local info = UI.Path(it, 'info')
	show(UI.Path(info, 'text_name'), true)
	setTxt(UI.Path(info, 'text_name'), row.guild.name)
	setTxt(UI.Path(info, 'text_sign'), tostring(row.guild.members) .. ' ' .. T('members') .. '   ' .. T('leader') .. ': ' .. row.guild.leader)
	show(UI.Path(it, 'img_grade'), false)
	local sc = UI.Path(it, 'Score')
	show(sc, true)
	setTxt(sc:GetChild(1), label)
	setTxt(UI.Path(sc, 'Text'), tostring(score))
end
function M.OnRanking(retCode, tb)
	if retCode ~= 0 or tb == nil or M.rankUI == nil or tolua.isnull(M.rankUI) then return end
	local ok, err = pcall(function()
		local bg = M.rankUI
		local by, scope = M.rankBy or 1, M.rankScope or 1
		show(UI.Path(bg, 'Left/Btn1/Background/Checkmark'), by == 1)
		show(UI.Path(bg, 'Left/Btn3/Background/Checkmark'), by == 2)
		setTxt(UI.Path(bg, 'Left/Btn1/Label'), T('rankPoints'), by == 1 and TAB_ON or TAB_OFF)
		fit(UI.Path(bg, 'Left/Btn1/Label'), 14)
		setTxt(UI.Path(bg, 'Left/Btn3/Label'), T('wins'), by == 2 and TAB_ON or TAB_OFF)
		setTxt(UI.Path(bg, 'Top/Dropdown/Label'), scope == 1 and T('season') or T('allTime'))
		local ends = M.mine and M.mine.seasonEnd or 0
		setTxt(UI.Path(bg, 'Top/Panel/Text'), scope == 1 and T('seasonEnds') or '')
		setTxt(UI.Path(bg, 'Top/Panel/TextDate'), scope == 1 and ends > 0 and ('  ' .. fmtLeft(ends - now())) or '')
		local label = by == 1 and T('rankPoints') or T('wins')
		local center = UI.Path(bg, 'Center')
		local old = center:Find('Rows')
		if old ~= nil then UnityEngine.Object.Destroy(old.gameObject) end
		local sv = UI.Path(center, 'Scroll View')
		show(sv, false)
		local svp = UI.RT(sv).anchoredPosition
		local holder = UI.Box(center, 'Rows', svp.x, svp.y, 590, 463)
		local hr = UI.RT(holder)
		hr.anchorMin, hr.anchorMax, hr.pivot = UI.RT(sv).anchorMin, UI.RT(sv).anchorMax, UI.RT(sv).pivot
		local list = UI.ScrollList(holder, 0, 0, 590, 463, 4)
		local tmpl = UI.Path(center, 'Scroll View/Viewport/Content/Item')
		for _, row in ipairs(tb.rows or {}) do
			local it = UI.Item(list, 105, 590)
			local r = UI.Clone(tmpl, it, 'Row')
			UI.Place(r, 0, 0, 587, 103)
			M:RankRow(r, row, row.score, label)
			UI.OnClick(r, function() M:OpenPublic(row.guild.id) end)
		end
		if #(tb.rows or {}) == 0 then M:Label(holder, T('none'), 0, 0, 500, 60, 24, MUTED) end
		local me = UI.Path(bg, 'Bottom/SelfInfo')
		if (tb.myRank or 0) > 0 and M.mine and M.mine.guild then
			show(me, true)
			M:RankRow(me, { rank = tb.myRank, guild = M.mine.guild.brief }, tb.myScore, label)
		else
			show(me, false)
		end
	end)
	if not ok then log('ranking: ' .. tostring(err)) end
end

-- ----------------------------------------------------------------------------------------------------------- board
-- the guild board is the Circle's Guild tab (real Circle posts: likes, comments, replays); from here: open the Circle there
-- The guild view goes on first (9139), then the Circle opens once, already on the guild board: opening it on World and then
-- again on Guild made it jump. Closing that Circle brings the guild screen back on the tab it was opened from.
function M:OpenBoard()
	local lob = UI.Find(LOBBY_NAMES)
	if lob == nil or lob.transform:Find(CIRCLE_BTN) == nil then return end
	self.boardOpening = true
	self:EnterGuildView()
end
function M:OpenCircle(guildOn)
	local lob = UI.Find(LOBBY_NAMES)
	local b = lob and lob.transform:Find(CIRCLE_BTN)
	if b == nil then return end
	self.boardReturn = self.tab or 'overview'
	self:Close()
	self.reopening = { guild = guildOn }
	b:GetComponent(typeof(UnityEngine.UI.Button)).onClick:Invoke()
end

-- -------------------------------------------------------------------------------------------- the Circle's Guild tab
-- The Guild tab (off in the prefab; C# only toasts "not open yet") shows the guild board in the Circle's own World view, so
-- posts, comments, likes and replays work as in the Circle. The World view loads its posts once, when the Circle opens, so:
-- Guild switches my guild view on (9139) and opens the Circle again (layer animation off for that moment); the World view's
-- 1933 then gets the guild's posts (circle.ts), and the Guild entry carries the highlight. World (while the guild view is on)
-- switches it off and opens the Circle again the same way; the other tabs switch it off and then run their own C# click.
local CIRCLE_TABS = { 'WorldChannel', 'Friends', 'Official', 'Mine' }
local LM = function() return Game.UI.UIMgr.LayerManager end

function M:ReopenCircle(guildOn, tab)
	self.reopening = { guild = guildOn, tab = tab }
	local anim = true
	pcall(function() anim = LM().GetEnableLayerAnim(); LM().SetEnableLayerAnim(false) end)
	pcall(function() LM().CloseLayer() end)
	local lob = UI.Find(LOBBY_NAMES)
	local b = lob and lob.transform:Find(CIRCLE_BTN)
	if b ~= nil then b:GetComponent(typeof(UnityEngine.UI.Button)).onClick:Invoke() end
	pcall(function() LM().SetEnableLayerAnim(anim) end)
end

function M:PatchCircle()
	local layer = UI.Find(CIRCLE_NAMES)
	if layer == nil then
		if self.circleGuild and self.reopening == nil then self.circleGuild = false; UI.Send(9139, 'Protocol.request9139', { on = 0 }) end
		-- the Circle opened from the guild screen was closed: back to the guild screen
		if self.circleTab ~= nil and self.reopening == nil and self.boardReturn ~= nil then
			local tab = self.boardReturn
			self.boardReturn = nil
			self:Open(tab)
		end
		self.circleTab = nil
		return
	end
	local group = UI.Path(layer.transform, 'Panel/TabBarPanel/UITabGroup')
	local tab = group and group:Find('Guild')
	if tab == nil then return end
	if tab ~= self.circleTab then
		self.circleTab = tab
		self.circleOrig = {}
		tab.gameObject:SetActive(true)
		UI.StripLang(tab)
		UI.SetText(tab, '(txt)Title', T('guildTab'))
		-- five entries in the room of four (the Post button sits right below the bar): 70 high instead of 84
		local panel = UI.Path(layer.transform, 'Panel/TabBarPanel')
		for k = 0, group.childCount - 1 do local rt = UI.RT(group:GetChild(k)); rt.sizeDelta = Vector2.New(rt.sizeDelta.x, 70) end
		for _, part in ipairs({ panel, UI.Path(panel, 'Background'), group }) do local rt = UI.RT(part); rt.sizeDelta = Vector2.New(rt.sizeDelta.x, 354) end
		local hi = UI.Path(panel, 'Highlight')
		if hi ~= nil then local rt = UI.RT(hi); rt.sizeDelta = Vector2.New(rt.sizeDelta.x, 70) end
		for _, name in ipairs(CIRCLE_TABS) do
			local b = group:Find(name)
			if b ~= nil then
				local bt = b:GetComponent(typeof(UnityEngine.UI.Button))
				self.circleOrig[name] = bt.onClick -- the C# click (the tab group's listener), kept to run it ourselves
				UI.OnClick(bt, function()
					if M.circleGuild then
						M.pendingCircleTab = name
						UI.Send(9139, 'Protocol.request9139', { on = 0 })
					else
						M.circleOrig[name]:Invoke()
					end
				end)
			end
		end
		UI.OnClick(tab, function() if not M.circleGuild then M:EnterGuildView() end end)
		-- a Circle we just opened again
		local r = self.reopening
		self.reopening = nil
		self.circleGuild = r ~= nil and r.guild or false
		self.activeTitle = nil
		if r ~= nil and r.tab ~= nil and r.tab ~= 'WorldChannel' and self.circleOrig[r.tab] ~= nil then self.circleOrig[r.tab]:Invoke() end
	end
	-- while the guild view is on: the highlight and the title colours on the Guild entry, not World
	if self.circleGuild then
		local panel = UI.Path(layer.transform, 'Panel/TabBarPanel')
		local hi = UI.Path(panel, 'Highlight')
		if hi ~= nil then
			local ty = UI.RT(tab).position.y
			local p = hi.position
			if math.abs(p.y - ty) > 0.001 then hi.position = Vector3.New(p.x, ty, p.z) end
		end
		local world = txt(UI.Path(group, 'WorldChannel/(txt)Title'))
		local mine = txt(UI.Path(tab, '(txt)Title'))
		local other = txt(UI.Path(group, 'Official/(txt)Title'))
		if world ~= nil and mine ~= nil and other ~= nil then
			if self.activeTitle == nil then self.activeTitle = world.color end
			mine.color = self.activeTitle
			world.color = other.color
		end
	end
end
function M:EnterGuildView()
	-- the server checks the guild (my guild may not be loaded yet: the guild screen was not opened this session)
	if self.mine ~= nil and (self.mine.inGuild or 0) ~= 1 then
		UI.Toast(T('joinFirst'))
		return
	end
	self.enteringGuild = true
	UI.Send(9139, 'Protocol.request9139', { on = 1 })
end
function M.OnGuildView(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	if (tb.on or 0) == 1 and M.enteringGuild then
		M.enteringGuild = false
		if M.boardOpening then M.boardOpening = false; M:OpenCircle(true) else M:ReopenCircle(true, nil) end
	elseif (tb.on or 0) == 0 and M.enteringGuild then
		M.enteringGuild = false
		M.boardOpening = false
		UI.Toast(T('joinFirst'))
	elseif (tb.on or 0) == 0 and M.pendingCircleTab ~= nil then
		local name = M.pendingCircleTab
		M.pendingCircleTab = nil
		M:ReopenCircle(false, name)
	end
end

-- -------------------------------------------------------------------------------------------- share, profile, lobby
local function findDeep(tr, name)
	if tr.name == name then return tr end
	for k = 0, tr.childCount - 1 do
		local x = findDeep(tr:GetChild(k), name)
		if x ~= nil then return x end
	end
	return nil
end

-- "Share to guild" (result screen: my last battle; replay dialog: the replay I opened); the C# methods were empty
function M:PatchShare(names, kind)
	local layer = UI.Find(names)
	if layer == nil then return end
	local b = findDeep(layer.transform, 'ShareToGuildButton')
	if b == nil then return end
	if not b.gameObject.activeSelf then b.gameObject:SetActive(true) end
	-- the game only has the grey (unavailable) guild share art; tinted copper it matches the Copy / Circle buttons beside it
	local bi = img(b)
	if bi ~= nil and bi.color.b > 0.5 then bi.color = Color.New(1, 0.72, 0.45, 1) end
	if self.shareBtns[kind] == b then return end
	self.shareBtns[kind] = b
	UI.OnClick(b, function()
		M.shareKind = kind
		if kind == 2 then M.redirectAt = os.time() end
		UI.Send(9137, 'Protocol.request9137', { text = '', kind = kind })
		-- a replay dialog: the server cannot tell which battle it shows, but the dialog's own Circle share sends it (1931 with the
		-- battle id); 9137 kind 2 makes the server put that share on the guild board instead (circle.ts redirect), so press it
		if kind == 2 then
			local circle = b.parent ~= nil and b.parent:Find('ShareMomentButton') or nil
			local cb = circle ~= nil and circle:GetComponent(typeof(UnityEngine.UI.Button)) or nil
			if cb ~= nil then cb.onClick:Invoke() end
		end
	end)
end

-- the profile: the guild as one more box after views / follows / likes (emblem, name); a tap opens the guild's page. The fourth
-- box (view (3)) is the game's Follow button on other players' profiles (hidden on mine), so the guild gets a box of its own: a
-- copy of the likes box; with Follow showing, five boxes share the row (a little wider, drawn at 90%).
function M.OnBadge(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.badge = tb
	M.badgeTries = 20
end
function M:PatchProfile()
	local layer = UI.Find(PROFILE_NAMES)
	if layer == nil then
		if self.badge ~= nil then self.badgeTries = (self.badgeTries or 0) - 1; if self.badgeTries <= 0 then self.badge = nil end end
		return
	end
	local soc = findDeep(layer.transform, 'SocialObj')
	if soc == nil then return end
	local box = soc:Find('GuildBox')
	-- the row: five boxes when Follow shows (C# switches it after the profile data arrived, so this runs every tick)
	if box ~= nil and box.gameObject.activeSelf then
		local follow = soc:Find('view (3)')
		local five = follow ~= nil and follow.gameObject.activeSelf
		local rt = UI.RT(soc)
		self.socW = self.socW or rt.sizeDelta.x
		local w = five and self.socW + 44 or self.socW
		if math.abs(rt.sizeDelta.x - w) > 0.5 then
			local grow = w - rt.sizeDelta.x
			rt.sizeDelta = Vector2.New(w, rt.sizeDelta.y)
			rt.anchoredPosition = Vector2.New(rt.anchoredPosition.x - grow * (1 - rt.pivot.x), rt.anchoredPosition.y) -- right edge stays
		end
		local sc = five and 0.9 or 1
		for k = 0, soc.childCount - 1 do soc:GetChild(k).localScale = Vector3.New(sc, sc, 1) end
	end
	if self.badge == nil then return end
	local b = self.badge
	self.badge = nil
	if self:Parts() == nil then return end
	if (b.guildId or 0) == 0 then if box ~= nil then box.gameObject:SetActive(false) end return end
	if box == nil then
		box = UI.Clone(soc:Find('view (2)'), soc, 'GuildBox')
		box:SetAsLastSibling()
		UI.StripLang(box)
	end
	box.gameObject:SetActive(true)
	local old = box:Find('GuildIcon')
	if old ~= nil then UnityEngine.Object.Destroy(old.gameObject) end
	show(UI.Path(box, 'Image'), false)
	local ip = UI.RT(UI.Path(box, 'Image')).anchoredPosition
	self:Icon(box, b.icon, ip.x, ip.y, 44)
	local t = UI.Path(box, 'Text')
	setTxt(t, b.name)
	fit(t, 10)
	local bt = box:GetComponent(typeof(UnityEngine.UI.Button)) or box.gameObject:AddComponent(typeof(UnityEngine.UI.Button))
	UI.OnClick(bt, function() M:OpenPublic(b.guildId) end)
end

-- the lobby's Guild button: C# greys its icon (UI_Common_GrayHightLight material, purple tint) and toasts "not open yet"
function M:PatchLobby()
	local lob = UI.Find(LOBBY_NAMES)
	if lob == nil then return end
	local b = lob.transform:Find(GUILD_BTN)
	if b == nil then return end
	local icon = img(b:Find('Icon'))
	if icon ~= nil and (icon.material ~= icon.defaultMaterial or icon.color.r < 0.99) then
		icon.material = nil
		icon.color = WHITE
	end
	local d = self.dots
	if d ~= nil then self:Dot(UI.Path(b, 'RedPointTran'), 0, 0, 31, d.tasks + d.chests + d.requests > 0) end
	if b == self.lobbyBtn then return end
	self.lobbyBtn = b
	UI.OnClick(b, function() M:Open() end)
end

-- the game's share window after a replay dialog's "share to guild": titled for the guild; closed without sharing, the
-- redirect is cancelled (9137 kind 3), so a later Circle share goes to the Circle again
local SHARE_NAMES = { 'UI_Common_Share_FightMoment_Prefab', 'UI_Common_Share_FightMoment_Prefab(Clone)' }
function M:PatchShareWindow()
	if self.redirectAt == nil then return end
	local w = UI.Find(SHARE_NAMES)
	if w ~= nil and os.time() - self.redirectAt < 120 then
		self.redirectWin = w
		local title = UI.Path(w.transform, 'Panel/Background/(txt)Title_AutoReSize')
		if title ~= nil and txt(title).text ~= T('shareToGuild') then
			UI.StripLang(title)
			setTxt(title, T('shareToGuild'))
		end
	elseif self.redirectWin ~= nil or os.time() - self.redirectAt >= 120 then
		self.redirectWin = nil
		self.redirectAt = nil
		self.shareKind = 3
		UI.Send(9137, 'Protocol.request9137', { text = '', kind = 3 })
	end
end

function M:Tick()
	self.shareBtns = self.shareBtns or {}
	pcall(M.PatchShareWindow, M)
	pcall(M.PatchLobby, M)
	pcall(M.PatchShare, M, RESULT_NAMES, 1)
	pcall(M.PatchShare, M, TV_NAMES, 2)
	local ok, err = pcall(M.PatchCircle, M)
	if not ok then log('circle: ' .. tostring(err)) end
	ok, err = pcall(M.PatchProfile, M)
	if not ok then log('profile: ' .. tostring(err)) end
end

function M:Late()
	local root = self.root
	if root == nil or tolua.isnull(root) then
		local ok, r = pcall(function() return Game.UI.UIMgr.LayerManager.GetInstance():GetRootCanvas() end)
		root = ok and r or nil
		self.root = root
	end
	if root == nil then return end
	local n = root.childCount
	if n == self.rootCount and not self.circleGuild then return end
	self.rootCount = n
	M:Tick()
end

-- ---------------------------------------------------------------------------------------------------------- server
local function result(tb, okText)
	if tb == nil then return false end
	if (tb.err or '') ~= '' then UI.Toast(E(tb.err)) return false end
	if okText then UI.Toast(okText) end
	return true
end
local function refresh() UI.Send(9120, 'Protocol.request9120', {}) end

function M.OnMine(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.mine = tb
	M.browse = tb.browse
	if M.layer == nil or tolua.isnull(M.layer) then return end
	local inGuild = (tb.inGuild or 0) == 1
	local tab = M.tab
	if inGuild and (tab == nil or tab == 'find' or tab == 'createTab') then tab = 'overview' end
	if not inGuild and (tab == nil or tab == 'overview' or tab == 'memberTab' or tab == 'tasks' or tab == 'requests') then tab = 'find' end
	local ok, err = pcall(M.ShowTab, M, tab)
	if not ok then log('show: ' .. tostring(err)) end
end
function M.OnDots(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.dots = { tasks = tb.tasks or 0, chests = tb.chests or 0, requests = tb.requests or 0 }
	M:TabDots()
end
function M.OnList(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	M.browse = tb.list
	if M.tab == 'find' and M.layer ~= nil and not tolua.isnull(M.layer) then
		local ok, err = pcall(M.RenderFind, M, tb.list)
		if not ok then log('find: ' .. tostring(err)) end
	end
end
function M.OnTasks(retCode, tb)
	if retCode ~= 0 or tb == nil or M.tab ~= 'tasks' then return end
	local ok, err = pcall(M.RenderTasks, M, tb)
	if not ok then log('tasks: ' .. tostring(err)) end
end
function M.OnRequests(retCode, tb)
	if retCode ~= 0 or tb == nil or M.tab ~= 'requests' then return end
	local ok, err = pcall(M.RenderRequests, M, tb)
	if not ok then log('requests: ' .. tostring(err)) end
end
function M.OnCreate(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, T('created')) then M.tab = 'overview'; refresh() end
end
function M.OnEdit(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, nil) then M:CloseDialog(); refresh() end
end
function M.OnJoin(retCode, tb)
	if retCode ~= 0 or tb == nil then return end
	if result(tb, tb.result == 1 and T('joined') or T('appliedToast')) then
		if tb.result == 1 then M.tab = 'overview' end
		refresh()
	end
end
function M.OnLeave(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, T('leftToast')) then M.tab = 'find'; refresh() end
end
function M.OnSimple(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, nil) then refresh() end
end
function M.OnDecide(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, nil) then UI.Send(9128, 'Protocol.request9128', {}); refresh() end
end
function M.OnTaskClaim(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, T('taskClaimed')) then UI.Send(9130, 'Protocol.request9130', {}); refresh() end
end
function M.OnChest(retCode, tb)
	if retCode ~= 0 then return end
	if result(tb, nil) then refresh() end
end
function M.OnShare(retCode, tb)
	if retCode ~= 0 then return end
	-- a replay dialog's share (kind 2) only armed the redirect: the game's own "Shared" toast follows; errors still show
	if (M.shareKind == 2 or M.shareKind == 3) and tb ~= nil and (tb.err or '') == '' then return end
	result(tb, T('shared'))
end

function M:OnInit()
	local ids = {}
	for _, id in ipairs({ 9120, 9121, 9122, 9123, 9124, 9125, 9126, 9127, 9128, 9129, 9130, 9131, 9132, 9133, 9134, 9135, 9137, 9139 }) do ids[id] = 'response' .. id end
	if not UI.Proto(PROTO, 'revival_guild.proto', ids) then return end
	UI.On('response9120', M.OnMine)
	UI.On('response9121', M.OnList)
	UI.On('response9122', M.OnPublic)
	UI.On('response9123', M.OnCreate)
	UI.On('response9124', M.OnEdit)
	UI.On('response9125', M.OnJoin)
	UI.On('response9126', M.OnLeave)
	UI.On('response9127', M.OnSimple)
	UI.On('response9128', M.OnRequests)
	UI.On('response9129', M.OnDecide)
	UI.On('response9130', M.OnTasks)
	UI.On('response9131', M.OnTaskClaim)
	UI.On('response9132', M.OnChest)
	UI.On('response9133', M.OnRanking)
	UI.On('response9134', M.OnDots)
	UI.On('response9135', M.OnBadge)
	UI.On('response9137', M.OnShare)
	UI.On('response9139', M.OnGuildView)
	self.rootCount = -1
	self.late = LateUpdateBeat:CreateListener(M.Late, M)
	LateUpdateBeat:AddListener(self.late)
	-- share buttons can be switched off again by C#, the profile fills in later: a light timer as well
	self.timer = Timer.New(function() M:Tick() end, 0.25, -1, true)
	self.timer:Start()
	refresh() -- my guild state (share buttons, the Circle's Guild tab)
	log('ready')
end

tp = Guild -- Game:AddManager looks the manager up by the file name of its require path ('Socket/tp')
return Guild
