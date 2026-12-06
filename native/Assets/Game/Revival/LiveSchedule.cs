// REVIVAL: the endless event / Season Pass rotation runs by itself. The dates of an event or season are read from the config
// tables, which are part of the (static) content; the server computes the rotation (server/src/schedule.ts) and loginWeb
// carries the running or next window of each row. They go into the loaded tables here, at every login and reconnect, before
// the game asks for its events: no content update, download or deploy when a window rolls over. Without the field (older
// server) or on bad data the dates of the content stay.
//   "e:<eventId>:<start>:<end>;...;s:<season>:<begin>:<end>:<year>:<month>;..."   (unix seconds, UTC)
// Rows are changed in place: ActivityModel keeps references to them.
using System;
using Game.Config;
using Game.Manager;
using Tools;
using UnityEngine;

namespace Revival.Game
{
    public static class LiveSchedule
    {
        public static void Apply(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                var events = Singleton<CfgMgr>.Ref().GetFile("Cfg_EventConfig_Json.json") as Cfg_EventConfig_JsonReader;
                var seasons = Singleton<CfgMgr>.Ref().GetFile("Cfg_ActiveSeason_Json.json") as Cfg_ActiveSeason_JsonReader;
                int changed = 0, rows = 0;
                foreach (string part in text.Split(';'))
                {
                    string[] f = part.Split(':');
                    if (f.Length < 4 || !int.TryParse(f[1], out int id) || !int.TryParse(f[2], out int start)
                        || !int.TryParse(f[3], out int end) || start <= 0 || end <= start) continue;
                    if (f[0] == "e" && events != null && events.DataInFile.TryGetValue(id, out Cfg_EventConfig_JsonData e))
                    {
                        rows++;
                        if (e.startDate != start || e.endDate != end) changed++;
                        e.startDate = start;
                        e.endDate = end;
                        e.bufferDate = end;
                    }
                    else if (f[0] == "s" && f.Length >= 6 && int.TryParse(f[4], out int year) && int.TryParse(f[5], out int month)
                        && seasons != null && seasons.DataInFile.TryGetValue(id, out Cfg_ActiveSeason_JsonData s))
                    {
                        rows++;
                        if (s.beginDate != start || s.endDate != end) changed++;
                        s.beginDate = start;
                        s.endDate = end;
                        s.year = year;
                        s.month = month;
                    }
                }
                Debug.Log($"[Game] schedule from the server: {rows} events and seasons, {changed} re-dated");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Game] schedule: " + e.Message);
            }
        }
    }
}
