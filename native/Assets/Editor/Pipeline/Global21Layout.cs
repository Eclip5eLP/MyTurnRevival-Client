// Global21Layout: native/Global21Layout.json, where the global 2.1 APK's copy of a bundle lays out UI differently from the CN 2.1 copy
// the rip comes from (port of tools/global21_layout.py).
//
// The global APK ships only six bundles (cfg, lua, shaders, fmod master x2, ui_maincommon); the live client takes those from global.
// cfg comes from global anyway (import step 2b), shaders and fmod are identical, and in ui_maincommon only the login layer differs: four
// buttons sit 142 units lower (plus a BtnUserAge icon that 2.1's LoginLayer.SetUserAgeIcon always hides). This writes the RectTransforms
// that differ, keyed by hierarchy path, for the import step to apply to the ripped prefabs.
// Reads <raw>/apk_2.1_unpacked and <raw>/apk_cn_2.1_unpacked (raw = build/raw, -raw <dir> to change).
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.Global21Layout.Run
using System;
using System.Collections.Generic;
using System.IO;
using AssetsTools.NET;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class Global21Layout
    {
        const string AB = "assets/Assetbundles/Android/assets/hotres/";
        static readonly string[] Bundles = { "ui/ui_maincommon.bundle" };
        static readonly string[] Fields = { "m_AnchorMin", "m_AnchorMax", "m_AnchoredPosition", "m_SizeDelta", "m_Pivot" };

        sealed class Rt
        {
            public long GameObject, Father;
            public float[][] V;        // the Fields, each {x, y}
        }

        // path id -> asset, over every serialized file of the bundle
        static Dictionary<long, BundleKit.Asset> Objects(BundleKit kit)
        {
            var d = new Dictionary<long, BundleKit.Asset>();
            foreach (BundleKit.Asset a in kit.Assets) d[a.PathId] = a;
            return d;
        }

        static Rt Read(BundleKit.Asset a)
        {
            AssetTypeValueField f = a.Fields();
            var rt = new Rt { GameObject = f["m_GameObject"]["m_PathID"].AsLong, Father = f["m_Father"]["m_PathID"].AsLong, V = new float[Fields.Length][] };
            for (int i = 0; i < Fields.Length; i++) rt.V[i] = new[] { f[Fields[i]]["x"].AsFloat, f[Fields[i]]["y"].AsFloat };
            return rt;
        }

        [MenuItem("Revival/Pipeline/Write Global21Layout.json")]
        public static void Run()
        {
            string raw = Pipe.Arg("raw", Path.Combine(Pipe.Build, "raw"));
            var result = new JObj();
            foreach (string b in Bundles)
            {
                using (BundleKit gk = BundleKit.Open(Path.Combine(raw, "apk_2.1_unpacked", AB, b)))
                using (BundleKit ck = BundleKit.Open(Path.Combine(raw, "apk_cn_2.1_unpacked", AB, b)))
                {
                    Dictionary<long, BundleKit.Asset> g = Objects(gk), c = Objects(ck);
                    var names = new Dictionary<long, string>();
                    var rts = new Dictionary<long, Rt>();
                    var order = new List<long>();
                    foreach (var kv in g)
                    {
                        if (kv.Value.TypeName == "GameObject") names[kv.Key] = kv.Value.Fields()["m_Name"].AsString;
                        else if (kv.Value.TypeName == "RectTransform") { rts[kv.Key] = Read(kv.Value); order.Add(kv.Key); }
                    }

                    string Path_(long pid)
                    {
                        Rt t = rts[pid];
                        string name = names.TryGetValue(t.GameObject, out string n) ? n : "?";
                        return rts.ContainsKey(t.Father) ? Path_(t.Father) + "/" + name : name;
                    }

                    foreach (long pid in order)
                    {
                        if (!c.TryGetValue(pid, out BundleKit.Asset ca) || ca.TypeName != "RectTransform") continue;
                        Rt t = rts[pid], tc = Read(ca);
                        JObj diff = null;
                        for (int i = 0; i < Fields.Length; i++)
                        {
                            if (t.V[i][0] == tc.V[i][0] && t.V[i][1] == tc.V[i][1]) continue;
                            var v = new JObj();
                            v["x"] = (double)t.V[i][0];
                            v["y"] = (double)t.V[i][1];
                            if (diff == null) diff = new JObj();
                            diff[Fields[i]] = v;
                        }
                        if (diff != null) result[Path_(pid)] = diff;
                    }
                }
            }
            string f = Path.Combine(Pipe.Native, "Global21Layout.json");
            Pipe.WriteText(f, PyJson.Dump(result, 1, true) + "\n");
            Pipe.Log(result.Count + " RectTransforms -> " + f);
        }
    }
}
