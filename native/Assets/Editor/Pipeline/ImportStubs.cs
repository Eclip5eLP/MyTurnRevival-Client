// Import steps 3 - 6a and 6: the C# stubs (hot-update assembly), protocol classes, plugin DLLs, the TMP and mechanical fixes,
// TextMesh Pro essentials from Unity's package and the shaders. See Import.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;

namespace Revival.Pipeline
{
    public static partial class Import
    {
        /// <summary>The guid in a .meta that has to be there.</summary>
        static string MetaGuid(string path)
        {
            string g = File.Exists(path) ? ImportIo.FirstGuid(path) : null;
            if (g == null) Pipe.Fail("no guid in " + path);
            return g;
        }

        static List<string> YamlFiles(params string[] roots)
        {
            var res = new List<string>();
            foreach (string r in roots)
                foreach (string f in ImportIo.Walk(r))
                    if (YAML_EXT.Contains(ImportIo.Suffix(ImportIo.Name(f)))) res.Add(f);
            return res;
        }

        // ---- 3. C# stubs -> hot-update assembly ----
        static string StepStubs()
        {
            string gen = ASSETS + "/Game/Generated";
            string ported = ASSETS + "/Game/Ported";
            FreshDir(gen);
            int count = 0, skipped = 0;
            string fmodDir = ASSETS + "/Plugins/FMOD";
            if (!File.Exists(fmodDir + "/FMODUnity.asmdef"))
                Pipe.Fail("native/Assets/Plugins/FMOD missing: import the FMOD for Unity package first (the FMOD pipeline step)");
            var fmodScripts = new Dictionary<string, string>();
            foreach (string p in ImportIo.Rglob(fmodDir, ".cs"))
                fmodScripts[ImportIo.Stem(ImportIo.Name(p))] = MetaGuid(p + ".meta");
            var stubRepoint = new Dictionary<string, string>();                // rip stub script guid -> FMOD package script guid (scene/prefab references)
            var jobs = new List<KeyValuePair<string, string>>();
            foreach (var sn in new[] { ("Scripts/Assembly-CSharp", "Assembly-CSharp"), ("Plugins/Assembly-CSharp-firstpass", "firstpass") })
            {
                string sub = sn.Item1, name = sn.Item2;
                string bas = SrcAssets + "/" + sub;
                foreach (string f in ImportIo.Rglob(bas, ".cs"))
                {
                    string rel = ImportIo.Rel(bas, f);
                    string fname = ImportIo.Name(f);
                    if (DROP_STUB_DIRS.Contains(ImportIo.First(rel)) || DROP_STUB_FILES.Contains(fname) || fname.EndsWith("Wrap.cs"))
                        continue;                    // *Wrap.cs: tolua wraps (Lua is gone)
                    string first = ImportIo.First(rel);
                    string stem = ImportIo.Stem(fname);
                    if (name == "firstpass" && (first == "FMOD" || first == "FMODUnity" || FMOD_STUB_FILES.Contains(stem)))
                    {
                        // FMOD for Unity itself (the FMOD pipeline step), in the player: the stub's references go to the real script
                        if (fmodScripts.TryGetValue(stem, out string fg)) stubRepoint[MetaGuid(f + ".meta")] = fg;
                        continue;
                    }
                    if (name == "firstpass" && first == "Protocol")
                        continue;                    // replaced by protoc output below
                    string pp = ported + "/" + name + "/" + rel;
                    if (File.Exists(pp) || Directory.Exists(pp))
                    {
                        skipped++;
                        continue;
                    }
                    jobs.Add(new KeyValuePair<string, string>(f, gen + "/" + name + "/" + rel));
                    count++;
                }
            }
            ImportIo.Par(jobs, j => ImportIo.CopyWithMeta(j.Key, j.Value));
            Pipe.Log($"stubs: {count} files ({skipped} ported)");

            int nFmodRefs = 0;
            if (stubRepoint.Count > 0)
                ImportIo.Par(YamlFiles(HOT, RIPPED), f =>
                {
                    byte[] data = File.ReadAllBytes(f);
                    bool hit = false;
                    ImportIo.ScanGuids(data, g => { if (stubRepoint.ContainsKey(g)) hit = true; });
                    if (!hit) return;
                    string txt = ImportIo.RdBytes(data), nw = txt;
                    foreach (var kv in stubRepoint) nw = nw.Replace($"guid: {kv.Key}, type: 3", $"guid: {kv.Value}, type: 3");
                    if (nw != txt)
                    {
                        Interlocked.Increment(ref nFmodRefs);
                        ImportIo.Wr(f, nw);
                    }
                });
            Pipe.Log($"fmod: {stubRepoint.Count} stub scripts replaced by FMOD for Unity, references in {nFmodRefs} files");

            // 3-. [EventMethod("...")] event names the stubs lost (native/EventMethods.json, EventMethods)
            EventMethods.Apply(new[] { gen });

            // 3b. protocol classes: protoc (official Google.Protobuf.Tools 3.21.12, unpacked to tools/bin/protoc) on the schema
            //     the server uses; same class names as the original client (request1002, AddField, ...)
            string protoDir = gen + "/Protocol";
            Directory.CreateDirectory(protoDir);
            ProtoGen.Generate(ROOT + "/server/proto_cs/Protocol.proto", SrcAssets + "/Plugins/Assembly-CSharp-firstpass/Protocol",
                              ROOT + "/build/work/proto/Protocol.proto", protoDir);     // client_proto: enums nested back as in the original classes
            Pipe.Log("protocol: Protocol.cs from server/proto_cs/Protocol.proto");
            return gen;
        }

        // ---- 4. plugin DLLs ----
        static void StepPlugins()
        {
            string plug = ASSETS + "/Plugins/Ripped";
            FreshDir(plug);
            foreach (string f in ImportIo.Glob(SrcAssets + "/Plugins", ".dll"))
            {
                string name = ImportIo.Name(f);
                if (DROP_DLLS.Contains(name)) continue;
                ImportIo.CopyWithMeta(f, plug + "/" + name);
                MarkAsDll(plug + "/" + name);
            }
        }

        /// <summary>AssetRipper writes its stub assemblies without IMAGE_FILE_DLL (0x2000) in the PE header. Unity then treats them as
        /// executables (copies them as .exe) and IL2CPP fails looking for the entry assembly. Set the flag.</summary>
        static void MarkAsDll(string p)
        {
            byte[] b = File.ReadAllBytes(p);
            int pe = (int)BitConverter.ToUInt32(b, 0x3c);
            int off = pe + 4 + 18;                       // COFF header Characteristics
            int ch = BitConverter.ToUInt16(b, off);
            if ((ch & 0x2000) == 0)
            {
                ch |= 0x2000;
                b[off] = (byte)(ch & 0xff);
                b[off + 1] = (byte)((ch >> 8) & 0xff);
                File.WriteAllBytes(p, b);
            }
        }

        // ---- 5. fixes ----
        static void StepFixes(string gen)
        {
            string uguiTmp = UnityDir + "/Data/Resources/PackageManager/BuiltInPackages/com.unity.ugui/Runtime/TMP";
            RemapDll.Apply(NATIVE, TMP_DLL_GUID, new[] { uguiTmp }, false);
            StubFixes.Apply(gen);
            TextureSettings(ASSETS);
            SpriteRects(ASSETS);
        }

        // ---- 6a. TextMesh Pro essentials (settings, default font, TMP shaders) from Unity's own .unitypackage (tar.gz of
        //      <guid>/{asset, asset.meta, pathname}); unpacked here because ImportPackage is asynchronous in batch mode ----
        static void StepTmpEssentials()
        {
            string tmpPkg = UnityDir + "/Data/Resources/PackageManager/BuiltInPackages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage";
            string tmpDir = ASSETS + "/TextMesh Pro";
            if (!(File.Exists(tmpDir) || Directory.Exists(tmpDir)) && File.Exists(tmpPkg))
                UnpackUnityPackage(tmpPkg, NATIVE);
        }

        static void UnpackUnityPackage(string pkg, string project)
        {
            var entries = new List<KeyValuePair<string, Dictionary<string, byte[]>>>();     // guid -> {asset, asset.meta, pathname, ...}, in file order
            var byGuid = new Dictionary<string, Dictionary<string, byte[]>>();
            using (var fs = File.OpenRead(pkg))
            using (var gz = new GZipInputStream(fs))
            using (var tar = new TarInputStream(gz, Encoding.UTF8))
            {
                TarEntry e;
                while ((e = tar.GetNextEntry()) != null)
                {
                    byte tf = e.TarHeader.TypeFlag;
                    if (e.IsDirectory || !(tf == (byte)'0' || tf == 0 || tf == (byte)'7')) continue;
                    string nm = e.Name.TrimStart('.', '/');
                    int slash = nm.IndexOf('/');
                    string guid = slash < 0 ? nm : nm.Substring(0, slash);
                    string kind = slash < 0 ? "" : nm.Substring(slash + 1);
                    var ms = new MemoryStream();
                    tar.CopyEntryContents(ms);
                    if (!byGuid.TryGetValue(guid, out var d))
                    {
                        byGuid[guid] = d = new Dictionary<string, byte[]>();
                        entries.Add(new KeyValuePair<string, Dictionary<string, byte[]>>(guid, d));
                    }
                    d[kind] = ms.ToArray();
                }
            }
            int n = 0;
            foreach (var kv in entries)
            {
                var d = kv.Value;
                if (!d.TryGetValue("pathname", out byte[] pn)) continue;
                string rel = Encoding.UTF8.GetString(pn).Split('\n', '\r')[0].Trim();
                if (!rel.StartsWith("Assets/", StringComparison.Ordinal) || rel.Contains("..")) continue;
                string dst = project + "/" + rel;
                Directory.CreateDirectory(ImportIo.Dir(dst));
                if (d.TryGetValue("asset", out byte[] asset))
                {
                    File.WriteAllBytes(dst, asset);
                    n++;
                }
                if (d.TryGetValue("asset.meta", out byte[] meta)) File.WriteAllBytes(dst + ".meta", meta);
            }
            Pipe.Log($"unpacked {ImportIo.Name(pkg)}: {n} files");
        }

        // ---- 6. shaders: AssetRipper exports shaders as dummies (properties only). Replace them:
        //    - by our rewrite in native/ShaderOverrides/ (same `Shader "Name"`), keeping the file and its GUID, or
        //    - by the real shader in a Unity package (TMP in ugui): materials are pointed at the package shader's GUID. ----
        static readonly Regex ShaderNameRe = new Regex("^\\s*Shader\\s+\"([^\"]+)\"", RegexOptions.Multiline);

        static string ShaderName(string p)
        {
            char[] buf = new char[4000];
            int n;
            using (var sr = new StreamReader(p, ImportIo.Utf8, false)) n = sr.ReadBlock(buf, 0, buf.Length);
            Match m = ShaderNameRe.Match(new string(buf, 0, n));
            return m.Success ? m.Groups[1].Value : null;
        }

        static void StepShaders()
        {
            var pkgShaders = new Dictionary<string, string>();
            var packageShaders = ImportIo.Rglob(UnityDir + "/Data/Resources/PackageManager/BuiltInPackages", ".shader").ToList();
            packageShaders.AddRange(ImportIo.Rglob(ASSETS + "/TextMesh Pro", ".shader"));   // from NativeBuild.Setup (TMP essentials)
            foreach (string sh in packageShaders)
            {
                string name = ShaderName(sh);
                if (name != null && File.Exists(sh + ".meta"))
                {
                    string g = ImportIo.FirstGuid(sh + ".meta");
                    if (g != null && !pkgShaders.ContainsKey(name)) pkgShaders[name] = g;
                }
            }
            var overrides = new Dictionary<string, string>();
            foreach (string p in ImportIo.Glob(NATIVE + "/ShaderOverrides", ".shader"))
            {
                string name = ShaderName(p);
                if (name != null) overrides[name] = p;
            }
            // Keywords must be multi_compile: the shaders live in shaders.bundle and every material in another bundle, and Unity
            // compiles a shader_feature variant only for materials in the shader's own bundle, so all keyword variants were
            // stripped (the login dust rendered without dissolve/mask). The original compiled every combination as well.
            var featureRe = new Regex(@"#pragma\s+shader_feature");
            var sf = overrides.Values.Where(p => featureRe.IsMatch(ImportIo.Rd(p))).Select(p => ImportIo.Name(p)).ToList();
            if (sf.Count > 0)
                Pipe.Fail("native/ShaderOverrides: shader_feature strips the keyword variants out of the bundles, use multi_compile: [" +
                          string.Join(", ", sf.Select(s => "'" + s + "'")) + "]");
            var repoint = new Dictionary<string, string>();
            foreach (string sh in ImportIo.Rglob(HOT, ".shader").Concat(ImportIo.Rglob(RIPPED, ".shader")))
            {
                string name = ShaderName(sh);
                if (name != null && overrides.TryGetValue(name, out string ov))
                {
                    ImportIo.Copy(ov, sh);
                    Pipe.Log($"shader {name}: our rewrite");
                }
                else if (name != null && pkgShaders.TryGetValue(name, out string pg))
                {
                    repoint[MetaGuid(sh + ".meta")] = pg;
                    File.Delete(sh);
                    File.Delete(sh + ".meta");
                    Pipe.Log($"shader {name}: package shader");
                }
                else Pipe.Log($"shader {name ?? "None"}: still a dummy");
            }
            if (repoint.Count > 0)
                ImportIo.Par(ImportIo.Rglob(HOT, ".mat").Concat(ImportIo.Rglob(RIPPED, ".mat")), mat =>
                {
                    byte[] data = File.ReadAllBytes(mat);
                    bool hit = false;
                    ImportIo.ScanGuids(data, g => { if (repoint.ContainsKey(g)) hit = true; });
                    if (!hit) return;
                    string txt = ImportIo.RdBytes(data), nw = txt;
                    foreach (var kv in repoint) nw = nw.Replace($"guid: {kv.Key}, type: 3", $"guid: {kv.Value}, type: 3");
                    if (nw != txt) ImportIo.Wr(mat, nw);
                });
        }
    }
}
