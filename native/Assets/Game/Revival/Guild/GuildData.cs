// REVIVAL guilds: the server's guild messages (9120-9139, server/src/guild.ts) as plain classes. They replace the decoded Lua tables
// of content/lua/Guild.lua (its PROTO text; field numbers below are the ones of that text). Every From() reads a PbMsg: a missing
// field is the proto3 default, a missing sub message gives an empty object.
using System.Collections.Generic;
using Revival.Game.Core;

namespace Revival.Game.Guilds
{
    /// <summary>GuildBrief: a guild in a list (Find, ranking) or the head of a full guild.</summary>
    public sealed class GuildBrief
    {
        public int Id;
        public string Name = "";
        public string Desc = "";
        public int Icon;
        public int Members;
        public int Max;
        public int JoinMode;
        public int MinLevel;
        public string Leader = "";
        /// <summary>0 join, 1 apply, 2 full, 3 level too low.</summary>
        public int CanJoin;

        public static GuildBrief From(PbMsg m)
        {
            GuildBrief b = new GuildBrief();
            b.Id = m.Int(1);
            b.Name = m.Str(2);
            b.Desc = m.Str(3);
            b.Icon = m.Int(4);
            b.Members = m.Int(5);
            b.Max = m.Int(6);
            b.JoinMode = m.Int(7);
            b.MinLevel = m.Int(8);
            b.Leader = m.Str(9);
            b.CanJoin = m.Int(10);
            return b;
        }

        public static List<GuildBrief> List(List<PbMsg> msgs)
        {
            List<GuildBrief> list = new List<GuildBrief>();
            for (int i = 0; i < msgs.Count; i++)
            {
                list.Add(From(msgs[i]));
            }
            return list;
        }
    }

    /// <summary>GuildMember (also an applicant in the Requests list: Role is then set to -1 by the screen).</summary>
    public sealed class GuildMember
    {
        public int UserId;
        public string Name = "";
        public int Level;
        /// <summary>0 member, 1 officer, 2 leader.</summary>
        public int Role;
        public string Rank = "";
        public int WeekCheese;
        public int Online;
        public int LastSeen;
        public int Avatar;
        public string AvatarIcon = "";
        public string FrameIcon = "";
        public string RankIcon = "";

        public static GuildMember From(PbMsg m)
        {
            GuildMember g = new GuildMember();
            g.UserId = m.Int(1);
            g.Name = m.Str(2);
            g.Level = m.Int(3);
            g.Role = m.Int(4);
            g.Rank = m.Str(5);
            g.WeekCheese = m.Int(6);
            g.Online = m.Int(7);
            g.LastSeen = m.Int(8);
            g.Avatar = m.Int(9);
            g.AvatarIcon = m.Str(10);
            g.FrameIcon = m.Str(11);
            g.RankIcon = m.Str(12);
            return g;
        }

        public static List<GuildMember> List(List<PbMsg> msgs)
        {
            List<GuildMember> list = new List<GuildMember>();
            for (int i = 0; i < msgs.Count; i++)
            {
                list.Add(From(msgs[i]));
            }
            return list;
        }
    }

    /// <summary>GuildChest: the weekly (type 1) and monthly (type 2) chest.</summary>
    public sealed class GuildChest
    {
        public int Type;
        public string Period = "";
        public int Cheese;
        public int Target;
        public int EndTime;
        public int Full;
        public int Mine;
        /// <summary>1 claimable, 2 claimed, 3 closed.</summary>
        public int State;
        public int ClaimUntil;

        public static GuildChest From(PbMsg m)
        {
            GuildChest c = new GuildChest();
            c.Type = m.Int(1);
            c.Period = m.Str(2);
            c.Cheese = m.Int(3);
            c.Target = m.Int(4);
            c.EndTime = m.Int(5);
            c.Full = m.Int(6);
            c.Mine = m.Int(7);
            c.State = m.Int(8);
            c.ClaimUntil = m.Int(9);
            return c;
        }
    }

    /// <summary>GuildFull: a guild with its members and chests.</summary>
    public sealed class GuildFull
    {
        public GuildBrief Brief = new GuildBrief();
        public List<GuildMember> Members = new List<GuildMember>();
        public int MyRole;
        public List<GuildChest> Chests = new List<GuildChest>();
        public int Applications;
        public int MyWeekCheese;
        public int MyRankWeek;
        public int Created;
        public int SeasonWins;

        public static GuildFull From(PbMsg m)
        {
            GuildFull g = new GuildFull();
            g.Brief = GuildBrief.From(m.Msg(1));
            g.Members = GuildMember.List(m.Msgs(2));
            g.MyRole = m.Int(3);
            List<PbMsg> chests = m.Msgs(4);
            for (int i = 0; i < chests.Count; i++)
            {
                g.Chests.Add(GuildChest.From(chests[i]));
            }
            g.Applications = m.Int(5);
            g.MyWeekCheese = m.Int(6);
            g.MyRankWeek = m.Int(7);
            g.Created = m.Int(8);
            g.SeasonWins = m.Int(9);
            return g;
        }
    }

    /// <summary>GuildTask: one guild task (period 1 daily, 2 weekly).</summary>
    public sealed class GuildTask
    {
        public int Id;
        public int Period;
        public int Kind;
        public int Target;
        public int Step;
        public int Cheese;
        public int Claimed;
        public int Para;

        public static GuildTask From(PbMsg m)
        {
            GuildTask t = new GuildTask();
            t.Id = m.Int(1);
            t.Period = m.Int(2);
            t.Kind = m.Int(3);
            t.Target = m.Int(4);
            t.Step = m.Int(5);
            t.Cheese = m.Int(6);
            t.Claimed = m.Int(7);
            t.Para = m.Int(8);
            return t;
        }
    }

    /// <summary>GuildRankRow</summary>
    public sealed class GuildRankRow
    {
        public int Rank;
        public GuildBrief Guild = new GuildBrief();
        public int Score;

        public static GuildRankRow From(PbMsg m)
        {
            GuildRankRow r = new GuildRankRow();
            r.Rank = m.Int(1);
            r.Guild = GuildBrief.From(m.Msg(2));
            r.Score = m.Int(3);
            return r;
        }
    }

    /// <summary>response9120: my guild state.</summary>
    public sealed class GuildMine
    {
        public int InGuild;
        /// <summary>Null when I am in no guild.</summary>
        public GuildFull Guild;
        public int CreateCost;
        public List<GuildBrief> Browse = new List<GuildBrief>();
        public int MaxMembers;
        public int SeasonEnd;

        public bool In
        {
            get { return InGuild == 1; }
        }

        public static GuildMine From(PbMsg m)
        {
            GuildMine g = new GuildMine();
            g.InGuild = m.Int(1);
            g.Guild = m.Has(2) ? GuildFull.From(m.Msg(2)) : null;
            g.CreateCost = m.Int(3);
            g.Browse = GuildBrief.List(m.Msgs(4));
            g.MaxMembers = m.Int(5);
            g.SeasonEnd = m.Int(6);
            return g;
        }
    }

    /// <summary>response9135: the guild of the profile that was just opened (the profile's guild box).</summary>
    public sealed class GuildBadge
    {
        public int UserId;
        public int GuildId;
        public string Name = "";
        public int Icon;

        public static GuildBadge From(PbMsg m)
        {
            GuildBadge b = new GuildBadge();
            b.UserId = m.Int(1);
            b.GuildId = m.Int(2);
            b.Name = m.Str(3);
            b.Icon = m.Int(4);
            return b;
        }
    }

    /// <summary>The create / settings form's result (request9123 / request9124).</summary>
    public sealed class GuildRequest
    {
        public string Name = "";
        public string Desc = "";
        public int Icon;
        public int JoinMode;
        public int MinLevel;

        public PbWriter ToWriter()
        {
            return new PbWriter().String(1, Name).String(2, Desc).Int(3, Icon).Int(4, JoinMode).Int(5, MinLevel);
        }
    }
}
