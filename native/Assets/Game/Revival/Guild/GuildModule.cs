// REVIVAL guilds: the module (messages and state). C# port of the server side of content/lua/Guild.lua, which replaces it.
// Server: server/src/guild.ts (9120-9139), guild board posts in server/src/circle.ts. Plan: docs/plans/guilds.html.
//   9120 my guild (and the guilds to browse)   9121 search / shuffle        9122 another guild's page   9123 create
//   9124 edit (leader / officers)              9125 join / apply            9126 leave                  9127 member action
//   9128 applications                          9129 accept / decline        9130 tasks                  9131 claim a task
//   9132 claim a chest                         9133 ranking                 9135 (pushed) the guild of the profile just opened
//   9137 share to the guild board              9139 the Circle's guild view on / off
// The screens are in GuildScreen.cs / GuildBrowse.cs / GuildBoard.cs, the reusable parts in GuildParts.cs (also for the Boss screens).
//
using System;
using UnityEngine;
using Revival.Game.Core;

namespace Revival.Game.Guilds
{
    [RevivalModule(Order = 100)]
    public sealed class GuildModule : RevivalModule
    {
        /// <summary>The guild module works (every handler and tick checks it).</summary>
        internal static bool Active
        {
            get { return true; }
        }

        public override string Name
        {
            get { return "Guild"; }
        }

        public override void OnInit()
        {
            RevivalLoop.Tick += LateTick;
            // share buttons can be switched off again by C#, the profile fills in later: a light timer as well
            RevivalLoop.Every(0.25f, TimerTick);
            if (!Active)
            {
                GuildParts.Log("Lua Guild still runs: the C# guilds stay off");
                return;
            }
            Refresh();   // my guild state (share buttons, the Circle's Guild tab)
            GuildParts.Log("ready");
        }

        public override void Reset()
        {
            GuildScreen.Forget();
        }

        static void LateTick()
        {
            if (Active)
            {
                GuildScreen.Late();
            }
        }

        static void TimerTick()
        {
            if (Active)
            {
                GuildScreen.Tick();
            }
        }

        /// <summary>Asks the server for my guild state (9120).</summary>
        internal static void Refresh()
        {
            try
            {
                RevivalMsgs.Send(9120);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Guild] refresh: " + e.Message);
            }
        }

        // an answer with an error text shows it and fails; the ok text (when given) is toasted
        static bool Result(string err, string okText)
        {
            if (!string.IsNullOrEmpty(err))
            {
                RevivalUI.Toast(GuildTexts.Err(err));
                return false;
            }
            if (okText != null)
            {
                RevivalUI.Toast(okText);
            }
            return true;
        }

        // ---------------------------------------------------------------------------------------------------- server
        [RevivalMsg(9120)]
        void OnMine(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            GuildMine mine = GuildMine.From(msg);
            GuildScreen.Mine = mine;
            GuildScreen.Browse = mine.Browse;
            if (!GuildScreen.IsOpen)
            {
                return;
            }
            bool inGuild = mine.InGuild == 1;
            string tab = GuildScreen.Tab;
            if (inGuild && (tab == null || tab == "find" || tab == "createTab"))
            {
                tab = "overview";
            }
            if (!inGuild && (tab == null || tab == "overview" || tab == "memberTab" || tab == "tasks" || tab == "requests"))
            {
                tab = "find";
            }
            try
            {
                GuildScreen.ShowTab(tab);
            }
            catch (Exception e)
            {
                GuildParts.Log("show: " + e);
            }
        }

        [RevivalMsg(9121)]
        void OnList(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            GuildScreen.Browse = GuildBrief.List(msg.Msgs(1));
            if (GuildScreen.Tab == "find" && GuildScreen.IsOpen)
            {
                try
                {
                    GuildScreen.RenderFind(GuildScreen.Browse);
                }
                catch (Exception e)
                {
                    GuildParts.Log("find: " + e);
                }
            }
        }

        [RevivalMsg(9122)]
        void OnPublic(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0 || !msg.Has(1) || !msg.Msg(1).Has(1))
            {
                return;
            }
            GuildScreen.ShowPublic(GuildBrief.From(msg.Msg(1).Msg(1)));
        }

        [RevivalMsg(9123)]
        void OnCreate(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), GuildTexts.T("created")))
            {
                GuildScreen.Tab = "overview";
                Refresh();
            }
        }

        [RevivalMsg(9124)]
        void OnEdit(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), null))
            {
                GuildParts.CloseDialog();
                Refresh();
            }
        }

        [RevivalMsg(9125)]
        void OnJoin(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            int joined = msg.Int(2);
            if (Result(msg.Str(1), joined == 1 ? GuildTexts.T("joined") : GuildTexts.T("appliedToast")))
            {
                if (joined == 1)
                {
                    GuildScreen.Tab = "overview";
                }
                Refresh();
            }
        }

        [RevivalMsg(9126)]
        void OnLeave(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), GuildTexts.T("leftToast")))
            {
                GuildScreen.Tab = "find";
                Refresh();
            }
        }

        [RevivalMsg(9127)]
        void OnSimple(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), null))
            {
                Refresh();
            }
        }

        [RevivalMsg(9128)]
        void OnRequests(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0 || GuildScreen.Tab != "requests")
            {
                return;
            }
            try
            {
                GuildScreen.RenderRequests(GuildMember.List(msg.Msgs(1)));
            }
            catch (Exception e)
            {
                GuildParts.Log("requests: " + e);
            }
        }

        [RevivalMsg(9129)]
        void OnDecide(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), null))
            {
                RevivalMsgs.Send(9128);
                Refresh();
            }
        }

        [RevivalMsg(9130)]
        void OnTasks(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0 || GuildScreen.Tab != "tasks")
            {
                return;
            }
            try
            {
                System.Collections.Generic.List<GuildTask> tasks = new System.Collections.Generic.List<GuildTask>();
                System.Collections.Generic.List<PbMsg> raw = msg.Msgs(1);
                for (int i = 0; i < raw.Count; i++)
                {
                    tasks.Add(GuildTask.From(raw[i]));
                }
                GuildScreen.RenderTasks(tasks, msg.Int(2), msg.Int(3));
            }
            catch (Exception e)
            {
                GuildParts.Log("tasks: " + e);
            }
        }

        [RevivalMsg(9131)]
        void OnTaskClaim(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), GuildTexts.T("taskClaimed")))
            {
                RevivalMsgs.Send(9130);
                Refresh();
            }
        }

        [RevivalMsg(9132)]
        void OnChest(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            if (Result(msg.Str(1), null))
            {
                Refresh();
            }
        }

        [RevivalMsg(9133)]
        void OnRanking(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            System.Collections.Generic.List<GuildRankRow> rows = new System.Collections.Generic.List<GuildRankRow>();
            System.Collections.Generic.List<PbMsg> raw = msg.Msgs(1);
            for (int i = 0; i < raw.Count; i++)
            {
                rows.Add(GuildRankRow.From(raw[i]));
            }
            GuildScreen.ShowRanking(rows, msg.Int(2), msg.Int(3));
        }

        [RevivalMsg(9135)]
        void OnBadge(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            GuildScreen.SetBadge(GuildBadge.From(msg));
        }

        [RevivalMsg(9137)]
        void OnShare(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            // a replay dialog's share (kind 2) only armed the redirect: the game's own "Shared" toast follows; errors still show
            string err = msg.Str(1);
            int kind = GuildScreen.ShareKind;
            if ((kind == 2 || kind == 3) && err == "")
            {
                return;
            }
            Result(err, GuildTexts.T("shared"));
        }

        [RevivalMsg(9139)]
        void OnGuildView(int retCode, PbMsg msg)
        {
            if (!Active || retCode != 0)
            {
                return;
            }
            GuildScreen.OnGuildView(msg.Int(1));
        }
    }
}
