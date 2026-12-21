// REVIVAL: the Circle's filter button (all / posts / replays / trades). A copy of the Post button between Post and Trade; each tap goes
// to the next filter. The server filters the feeds (server/src/circle.ts, revival-only message 9150 {1 filter} -> {1 filter}), so the
// pages stay full; it is sent when the Circle opens and on every change, then the open lists load again.
// Filter: 0 everything, 1 posts (text, lineups, challenges), 2 replays, 3 card trades. Texts: circleFilter_label / circleFilter_0..3.
using System.IO;
using Game.Manager;
using Game.Manager.Net;
using Google.Protobuf;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Revival.Game
{
    public static class CircleFilter
    {
        public const string ChangedEvent = "CircleFilter.ChangedEvent";

        const int Pid = 9150;

        static PBNetMgr _registered;

        /// <summary>The filter while the game runs (a new start shows everything again).</summary>
        public static int Current { get; private set; }

        /// <summary>The Circle opens: the server gets the filter before the lists are asked for.</summary>
        public static void Send()
        {
            PBNetMgr net = Singleton<PBNetMgr>.Ref();
            if (_registered != net)
            {
                _registered = net;
                net.RegMessage(Pid, (ext, stream) => true);
            }
            var ms = new MemoryStream();
            var o = new CodedOutputStream(ms);
            o.WriteTag(1, WireFormat.WireType.Varint);
            o.WriteInt32(Current);
            o.Flush();
            net.LuaSendMessage(Pid, ms.ToArray(), null, false);
        }

        /// <summary>Adds the button next to the Post button (its sibling in the same layout).</summary>
        public static void AddButton(Transform trade)
        {
            Transform layout = trade != null ? trade.parent : null;
            Transform post = layout != null ? layout.Find("PostMomentButton") : null;
            if (post == null || layout.Find("FilterButton") != null) return;
            GameObject copy = Object.Instantiate(post.gameObject, layout, false);
            copy.name = "FilterButton";
            copy.transform.SetSiblingIndex(post.GetSiblingIndex() + 1);
            Button button = copy.GetComponent<Button>();
            button.onClick = new Button.ButtonClickedEvent(); // the copy would open the post window too
            Text label = copy.GetComponentInChildren<Text>(true);
            foreach (LanguageTextTools t in copy.GetComponentsInChildren<LanguageTextTools>(true)) t.enabled = false;
            Paint(label);
            button.onClick.AddListener(() =>
            {
                Current = (Current + 1) % 4;
                Paint(label);
                Send();
                UITools.DispatchMessage(ChangedEvent);
            });
        }

        static void Paint(Text label)
        {
            if (label != null) label.text = string.Format(LanguageMgr.LanguageUI("circleFilter_label"), LanguageMgr.LanguageUI("circleFilter_" + Current));
        }
    }
}
