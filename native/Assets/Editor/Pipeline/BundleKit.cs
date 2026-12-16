// BundleKit: a thin wrapper over AssetsTools.NET 3 (native/Assets/Plugins/Editor/AssetsTools) that replaces UnityPy in the pipeline.
// It opens a Unity asset bundle (UnityFS) or a loose serialized file, lists every asset (path id, type name, name), gives the
// container (AssetBundle.m_Container: asset path -> asset), reads and replaces TextAsset contents (raw bytes), reads any asset's
// fields through its type tree, and saves a modified bundle LZ4-compressed (what UnityPy's env.file.save(packer='lz4') did).
//
//   using (var b = BundleKit.Open(path))
//   {
//       foreach (var a in b.Assets) if (a.TypeName == "TextAsset") Use(a.Name, a.TextBytes());
//       foreach (var c in b.Container()) ...                 // c.Path, c.Asset (null when it lives in a file that is not part of the bundle)
//       b.Assets.First(...).SetText("new text");
//       b.Save(path);                                        // the BundleKit is closed afterwards
//   }
//
// The game's bundles are Unity 2018.4 ones and carry type trees. A serialized file without a type tree needs a class package
// (classdata.tpk): set BundleKit.ClassPackagePath, else reading fields of such an asset fails with a clear message.
// TextAsset and the name of the usual asset types do not need a type tree (they are read from the raw bytes).
//
// Also in this file: PyJson, the JSON text of Python's json.dumps(indent=N, sort_keys=...) with ensure_ascii, which the old tools'
// output files (native/*.json) used; Json.cs writes the other flavour.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Revival.Pipeline
{
    public sealed class BundleKit : IDisposable
    {
        /// <summary>Optional classdata.tpk (AssetsTools.NET class package) for serialized files that lack a type tree. Null: none.</summary>
        public static string ClassPackagePath;

        // Type trees of classes seen in files that carry them, for files that do not (the player's data.unity3d of the same engine
        // build has none): key "<engine version>|<class id>". Filled by every BundleKit opened, so open a bundle of the same build first.
        static readonly Dictionary<string, TypeTreeType> Donors = new Dictionary<string, TypeTreeType>();

        readonly AssetsManager _am = new AssetsManager();
        BundleFileInstance _bundle;                         // null for a loose serialized file
        readonly List<AssetsFileInstance> _files = new List<AssetsFileInstance>();
        readonly HashSet<AssetsFileInstance> _dirty = new HashSet<AssetsFileInstance>();
        readonly Dictionary<AssetFileInfo, Asset> _wrapped = new Dictionary<AssetFileInfo, Asset>();
        List<Asset> _assets;
        bool _closed;

        /// <summary>The file this was opened from.</summary>
        public string Path { get; }
        /// <summary>True for a UnityFS bundle, false for a loose serialized file.</summary>
        public bool IsBundle => _bundle != null;
        /// <summary>The serialized files inside (a bundle usually has one, "CAB-...").</summary>
        public IReadOnlyList<AssetsFileInstance> Files => _files;
        /// <summary>The engine version the first serialized file was written by (e.g. "2018.4.36f1").</summary>
        public string UnityVersion => _files.Count > 0 ? _files[0].file.Metadata.UnityVersion : "";

        BundleKit(string path) { Path = path; }

        /// <summary>Opens a bundle or a loose serialized file; throws when it is neither (or unsupported, e.g. a pre-UnityFS web bundle).</summary>
        public static BundleKit Open(string path)
        {
            var k = new BundleKit(path);
            try { k.Load(); }
            catch { k.Dispose(); throw; }
            return k;
        }

        void Load()
        {
            _am.UseQuickLookup = true;
            _am.UseTemplateFieldCache = true;
            byte[] magic = new byte[8];
            using (var fs = File.OpenRead(Path)) fs.Read(magic, 0, magic.Length);
            string sig = Encoding.ASCII.GetString(magic);
            if (sig.StartsWith("Unity"))
            {
                _bundle = _am.LoadBundleFile(Path, true);
                var dirs = _bundle.file.BlockAndDirInfo.DirectoryInfos;
                // the directory flag marks serialized files; IsAssetsFile() only sniffs the first bytes and can mistake a .resS for one
                bool flagged = false;
                foreach (var d in dirs) flagged |= d.IsSerialized;
                for (int i = 0; i < dirs.Count; i++)
                {
                    string n = dirs[i].Name;
                    bool ser = flagged ? dirs[i].IsSerialized
                        : !n.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) && !n.EndsWith(".resource", StringComparison.OrdinalIgnoreCase) && _bundle.file.IsAssetsFile(i);
                    if (ser) _files.Add(_am.LoadAssetsFileFromBundle(_bundle, i, false));
                }
            }
            else _files.Add(_am.LoadAssetsFile(Path, false));
            foreach (var f in _files)
                if (f.file.Metadata.TypeTreeEnabled)
                {
                    foreach (TypeTreeType t in f.file.Metadata.TypeTreeTypes)
                        if (t.TypeId != (int)AssetClassID.MonoBehaviour && t.Nodes.Count > 0)
                        {
                            string key = f.file.Metadata.UnityVersion + "|" + t.TypeId;
                            if (!Donors.ContainsKey(key)) Donors[key] = t;
                        }
                }
                else if (ClassPackagePath != null && File.Exists(ClassPackagePath) && _am.ClassPackage == null)
                {
                    _am.LoadClassPackage(ClassPackagePath);
                    _am.LoadClassDatabaseFromPackage(f.file.Metadata.UnityVersion);
                }
        }

        // ---- assets ----

        /// <summary>Every asset of every serialized file, in file order (UnityPy's env.objects).</summary>
        public IReadOnlyList<Asset> Assets
        {
            get
            {
                if (_assets == null)
                {
                    _assets = new List<Asset>();
                    foreach (var f in _files)
                        foreach (AssetFileInfo info in f.file.AssetInfos) _assets.Add(Wrap(f, info));
                }
                return _assets;
            }
        }

        Asset Wrap(AssetsFileInstance f, AssetFileInfo info)
        {
            if (!_wrapped.TryGetValue(info, out Asset a)) _wrapped[info] = a = new Asset(this, f, info);
            return a;
        }

        /// <summary>The asset with this path id in a serialized file (the first file when none is given), or null.</summary>
        public Asset Find(long pathId, AssetsFileInstance file = null)
        {
            file = file ?? (_files.Count > 0 ? _files[0] : null);
            AssetFileInfo info = file?.file.GetAssetInfo(pathId);
            return info == null ? null : Wrap(file, info);
        }

        /// <summary>The asset a PPtr field ({m_FileID, m_PathID}) of an asset points to; null for a null pointer or a target outside this bundle.</summary>
        public Asset Deref(Asset from, AssetTypeValueField pptr)
        {
            if (pptr == null || pptr.IsDummy) return null;
            long pid = Convert.ToInt64(pptr["m_PathID"].AsObject);
            if (pid == 0) return null;
            try
            {
                AssetExternal ext = _am.GetExtAsset(from.File, Convert.ToInt32(pptr["m_FileID"].AsObject), pid, true, AssetReadFlags.None);
                return ext.info == null ? null : Wrap(ext.file, ext.info);
            }
            catch (Exception) { return null; }
        }

        // ---- container ----

        /// <summary>One entry of an AssetBundle's m_Container.</summary>
        public sealed class ContainerEntry
        {
            /// <summary>The asset path as the game loads it (lowercase, "assets/hotres/...").</summary>
            public string Path;
            /// <summary>The asset, or null when it is in a file that is not part of this bundle.</summary>
            public Asset Asset;
            public int FileId;
            public long PathId;
        }

        /// <summary>
        /// The container of all AssetBundle objects, entries in file order. Several entries can have the same path (the sprites of
        /// one picture are listed under the picture's path), exactly as UnityPy's env.container.items().
        /// </summary>
        public List<ContainerEntry> Container()
        {
            var res = new List<ContainerEntry>();
            foreach (var f in _files)
                foreach (AssetFileInfo info in f.file.GetAssetsOfType(AssetClassID.AssetBundle))
                {
                    AssetTypeValueField bf = _am.GetBaseField(f, info, AssetReadFlags.None);
                    AssetTypeValueField cont = bf["m_Container"]["Array"];
                    if (cont.IsDummy) throw new PipelineException(Path + ": AssetBundle object without m_Container");
                    foreach (AssetTypeValueField pair in cont.Children)
                    {
                        AssetTypeValueField ptr = pair["second"]["asset"];
                        var e = new ContainerEntry { Path = pair["first"].AsString, FileId = ptr["m_FileID"].AsInt, PathId = ptr["m_PathID"].AsLong };
                        try
                        {
                            AssetExternal ext = _am.GetExtAsset(f, e.FileId, e.PathId, true, AssetReadFlags.None);
                            if (ext.info != null) e.Asset = Wrap(ext.file, ext.info);
                        }
                        catch (Exception) { /* a dependency outside this bundle: Asset stays null */ }
                        res.Add(e);
                    }
                }
            return res;
        }

        /// <summary>The distinct container paths (UnityPy's env.container.keys()).</summary>
        public List<string> ContainerPaths()
        {
            var seen = new HashSet<string>();
            var res = new List<string>();
            foreach (var e in Container()) if (seen.Add(e.Path)) res.Add(e.Path);
            return res;
        }

        // ---- streamed data (.resS) ----

        /// <summary>Bytes of a resource file of the bundle (a Texture2D's / AudioClip's "archive:/CAB-xxx/CAB-xxx.resS" at offset, size), or of a file next to a loose file.</summary>
        public byte[] ReadStream(string streamPath, long offset, long size)
        {
            string name = streamPath.Replace('\\', '/');
            name = name.Substring(name.LastIndexOf('/') + 1);
            if (_bundle != null)
            {
                int idx = _bundle.file.GetFileIndex(name);
                if (idx < 0)
                {
                    var names = _bundle.file.GetAllFileNames();
                    for (int i = 0; i < names.Count && idx < 0; i++)
                        if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) idx = i;
                }
                if (idx < 0) throw new PipelineException(Path + ": stream file " + name + " not in the bundle");
                _bundle.file.GetFileRange(idx, out long start, out long length);
                if (offset + size > length) throw new PipelineException(Path + ": " + name + " is shorter than the requested range");
                var r = _bundle.file.DataReader;
                lock (_bundle.file.DataReader) { r.Position = start + offset; return r.ReadBytes((int)size); }
            }
            string p = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path)), name);
            if (!File.Exists(p)) throw new PipelineException(Path + ": stream file " + name + " not found");
            using (var fs = File.OpenRead(p))
            {
                fs.Position = offset;
                byte[] b = new byte[size];
                int got = 0;
                while (got < b.Length) { int n = fs.Read(b, got, b.Length - got); if (n <= 0) throw new PipelineException(p + ": too short"); got += n; }
                return b;
            }
        }

        // ---- saving ----

        /// <summary>
        /// Writes the bundle (with the modifications made through Asset.Set...) to outPath, LZ4-compressed. outPath may be the file the
        /// bundle was opened from. The BundleKit is closed afterwards.
        /// </summary>
        public void Save(string outPath, bool lz4 = true)
        {
            if (_bundle == null) throw new PipelineException(Path + ": only bundles can be saved");
            string full = System.IO.Path.GetFullPath(outPath);
            string dir = System.IO.Path.GetDirectoryName(full);
            Directory.CreateDirectory(dir);
            string tmpRaw = full + ".unpacked.tmp", tmpOut = full + ".new.tmp";
            try
            {
                foreach (var f in _dirty)
                {
                    int idx = _bundle.file.GetFileIndex(f.name);
                    if (idx < 0) throw new PipelineException(Path + ": serialized file " + f.name + " not found in the bundle");
                    _bundle.file.BlockAndDirInfo.DirectoryInfos[idx].SetNewData(f.file);
                }
                using (var w = new AssetsFileWriter(tmpRaw)) _bundle.file.Write(w);
                Dispose();                                              // releases the source (outPath may be it)
                if (!lz4) { Replace(tmpRaw, full); tmpRaw = null; return; }
                var am2 = new AssetsManager();
                try
                {
                    BundleFileInstance b2 = am2.LoadBundleFile(tmpRaw, true);
                    using (var w = new AssetsFileWriter(tmpOut)) b2.file.Pack(w, AssetBundleCompressionType.LZ4, false, null);
                }
                finally { am2.UnloadAll(true); }
                Replace(tmpOut, full);
                tmpOut = null;
            }
            finally
            {
                if (tmpRaw != null && File.Exists(tmpRaw)) File.Delete(tmpRaw);
                if (tmpOut != null && File.Exists(tmpOut)) File.Delete(tmpOut);
            }
        }

        static void Replace(string from, string to)
        {
            if (File.Exists(to)) File.Delete(to);
            File.Move(from, to);
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            try { _am.UnloadAll(true); } catch (Exception) { }
        }

        // ---- one asset ----

        public sealed class Asset
        {
            public readonly BundleKit Bundle;
            public readonly AssetsFileInstance File;
            public readonly AssetFileInfo Info;
            /// <summary>Unity's class id (28 = Texture2D, 49 = TextAsset, 213 = Sprite, ...).</summary>
            public readonly int ClassId;
            /// <summary>The class name as UnityPy's obj.type.name ("Texture2D", "TextAsset", "Sprite", "AudioClip", "Font", "GameObject", ...).</summary>
            public readonly string TypeName;
            string _name;
            byte[] _newData;

            internal Asset(BundleKit b, AssetsFileInstance f, AssetFileInfo info)
            {
                Bundle = b; File = f; Info = info;
                ClassId = info.TypeId;
                TypeName = Enum.IsDefined(typeof(AssetClassID), ClassId) ? ((AssetClassID)ClassId).ToString() : "Class" + ClassId;
            }

            public long PathId => Info.PathId;

            /// <summary>m_Name ("" when the type has none or it cannot be read).</summary>
            public string Name => _name ?? (_name = ReadName());

            // types whose first serialized field is m_Name (NamedObject): read without a type tree
            static readonly HashSet<int> Named = new HashSet<int> { 21, 28, 43, 48, 49, 74, 83, 89, 91, 93, 115, 117, 128, 142, 152, 187, 188, 213, 329 };

            string ReadName()
            {
                try
                {
                    if (Named.Contains(ClassId))
                    {
                        byte[] raw = Raw();
                        if (raw.Length < 4) return "";
                        int n = Int32At(raw, 0);
                        if (n < 0 || n > raw.Length - 4) return "";
                        return Encoding.UTF8.GetString(raw, 4, n);
                    }
                    AssetTypeValueField f = Fields();
                    AssetTypeValueField nm = f["m_Name"];
                    return nm.IsDummy ? "" : nm.AsString ?? "";
                }
                catch (Exception) { return ""; }
            }

            bool BigEndian => File.file.Reader.BigEndian;

            int Int32At(byte[] b, int o)
            {
                return BigEndian ? (b[o] << 24) | (b[o + 1] << 16) | (b[o + 2] << 8) | b[o + 3]
                                 : b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24);
            }

            void PutInt32(byte[] b, int o, int v)
            {
                if (BigEndian) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
                else { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
            }

            /// <summary>The asset's serialized bytes (as replaced when it was modified).</summary>
            public byte[] Raw()
            {
                if (_newData != null) return _newData;
                var r = File.file.Reader;
                lock (File.LockReader)
                {
                    r.Position = Info.GetAbsoluteByteOffset(File.file);
                    return r.ReadBytes((int)Info.ByteSize);
                }
            }

            /// <summary>All fields through the type tree (like UnityPy's read_typetree()). Throws when the file has no type tree.</summary>
            public AssetTypeValueField Fields()
            {
                if (!File.file.Metadata.TypeTreeEnabled && Bundle._am.ClassDatabase == null)
                {
                    if (Donors.TryGetValue(File.file.Metadata.UnityVersion + "|" + ClassId, out TypeTreeType donor))
                    {
                        var tmpl = new AssetTypeTemplateField();
                        tmpl.FromTypeTree(donor);
                        lock (File.LockReader) return tmpl.MakeValue(File.file.Reader, Info.GetAbsoluteByteOffset(File.file), null);
                    }
                    throw new PipelineException(Bundle.Path + ": " + TypeName + " " + PathId + ": the file has no type tree (set BundleKit.ClassPackagePath to a classdata.tpk)");
                }
                AssetTypeValueField f = Bundle._am.GetBaseField(File, Info, AssetReadFlags.None);
                if (f == null) throw new PipelineException(Bundle.Path + ": cannot read " + TypeName + " " + PathId);
                return f;
            }

            /// <summary>Replaces the asset by a modified field tree (from Fields()).</summary>
            public void SetFields(AssetTypeValueField f)
            {
                Info.SetNewData(f);
                _newData = f.WriteToByteArray(BigEndian);
                Bundle._dirty.Add(File);
            }

            // ---- TextAsset: m_Name, m_Script (raw bytes, any content), then whatever follows (m_PathName) ----

            // [name][script][tail] offsets: name = int32 length + bytes + pad to 4; same for the script
            void TextLayout(byte[] raw, out int scriptLenAt, out int scriptLen, out int tailAt)
            {
                if (ClassId != 49) throw new PipelineException(TypeName + " " + PathId + " is not a TextAsset");
                scriptLenAt = scriptLen = tailAt = 0;
                if (raw.Length < 8) throw new PipelineException("TextAsset " + PathId + ": too short");
                long n = Int32At(raw, 0);
                long at = (4 + n + 3) & ~3L;
                if (n < 0 || at + 4 > raw.Length) throw new PipelineException("TextAsset " + PathId + ": bad name length");
                scriptLenAt = (int)at;
                long len = Int32At(raw, scriptLenAt);
                if (len < 0 || scriptLenAt + 4 + len > raw.Length) throw new PipelineException("TextAsset " + PathId + ": bad script length");
                scriptLen = (int)len;
                tailAt = (int)Math.Min(raw.Length, (scriptLenAt + 4L + len + 3) & ~3L);
            }

            /// <summary>The TextAsset's m_Script as raw bytes (text assets may hold binary data).</summary>
            public byte[] TextBytes()
            {
                byte[] raw = Raw();
                TextLayout(raw, out int at, out int len, out _);
                byte[] s = new byte[len];
                Buffer.BlockCopy(raw, at + 4, s, 0, len);
                return s;
            }

            /// <summary>The TextAsset's m_Script decoded as UTF-8.</summary>
            public string Text() => Encoding.UTF8.GetString(TextBytes());

            public void SetText(string text) => SetTextBytes(new UTF8Encoding(false).GetBytes(text));

            /// <summary>Replaces the TextAsset's m_Script (no re-encoding; the rest of the asset is kept).</summary>
            public void SetTextBytes(byte[] data)
            {
                byte[] raw = Raw();
                TextLayout(raw, out int at, out int len, out int tail);
                int padded = (data.Length + 3) & ~3;
                byte[] res = new byte[at + 4 + padded + (raw.Length - tail)];
                Buffer.BlockCopy(raw, 0, res, 0, at);                       // m_Name unchanged
                PutInt32(res, at, data.Length);
                Buffer.BlockCopy(data, 0, res, at + 4, data.Length);        // padding stays 0
                Buffer.BlockCopy(raw, tail, res, at + 4 + padded, raw.Length - tail);
                Info.SetNewData(res);
                _newData = res;
                Bundle._dirty.Add(File);
            }

            // ---- field helpers ----

            /// <summary>The bytes of a byte-array field (TypelessData or a vector of UInt8), e.g. Texture2D "image data", Font m_FontData.</summary>
            public static byte[] Bytes(AssetTypeValueField f)
            {
                if (f.IsDummy) return null;
                if (f.Value != null && f.Value.ValueType == AssetValueType.ByteArray) return f.AsByteArray;
                var arr = f["Array"];
                if (!arr.IsDummy && arr.Value != null && arr.Value.ValueType == AssetValueType.ByteArray) return arr.AsByteArray;
                var list = arr.IsDummy ? f.Children : arr.Children;
                byte[] b = new byte[list.Count];
                for (int i = 0; i < b.Length; i++) b[i] = unchecked((byte)list[i].AsInt);   // elements may be typed as signed chars
                return b;
            }

            public override string ToString() => TypeName + " " + PathId + (string.IsNullOrEmpty(Name) ? "" : " '" + Name + "'");
        }
    }

    /// <summary>JSON text as Python's json.dumps(value, indent=N, sort_keys=...) wrote it (ensure_ascii on, floats as repr). Values: JObj, List, string, bool, null, int/long, float/double.</summary>
    public static class PyJson
    {
        public static string Dump(object v, int indent, bool sortKeys, bool ensureAscii = true)
        {
            var sb = new StringBuilder();
            Write(sb, v, 0, indent, sortKeys, ensureAscii);
            return sb.ToString();
        }

        static void NewLine(StringBuilder sb, int level, int indent) { sb.Append('\n'); sb.Append(' ', level * indent); }

        static void Write(StringBuilder sb, object v, int level, int indent, bool sort, bool ascii)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string s: Quote(sb, s, ascii); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case float f: sb.Append(PyFloat(f)); break;
                case double d: sb.Append(PyFloat(d)); break;
                case JObj o:
                    {
                        if (o.Count == 0) { sb.Append("{}"); break; }
                        var keys = new List<string>(o.Keys);
                        if (sort) keys.Sort(string.CompareOrdinal);
                        sb.Append('{');
                        for (int k = 0; k < keys.Count; k++)
                        {
                            if (k > 0) sb.Append(',');
                            NewLine(sb, level + 1, indent);
                            Quote(sb, keys[k], ascii);
                            sb.Append(": ");
                            Write(sb, o[keys[k]], level + 1, indent, sort, ascii);
                        }
                        NewLine(sb, level, indent);
                        sb.Append('}');
                        break;
                    }
                case System.Collections.IList a:
                    {
                        if (a.Count == 0) { sb.Append("[]"); break; }
                        sb.Append('[');
                        for (int k = 0; k < a.Count; k++)
                        {
                            if (k > 0) sb.Append(',');
                            NewLine(sb, level + 1, indent);
                            Write(sb, a[k], level + 1, indent, sort, ascii);
                        }
                        NewLine(sb, level, indent);
                        sb.Append(']');
                        break;
                    }
                default: throw new ArgumentException("PyJson: cannot write " + v.GetType());
            }
        }

        /// <summary>Python's repr(float): the shortest text that reads back as the same double ("1.0", "0.5", "1e-05").</summary>
        public static string PyFloat(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsInfinity(d)) return d > 0 ? "Infinity" : "-Infinity";
            string s = null;
            for (int p = 1; p <= 17; p++)
            {
                s = d.ToString("G" + p, CultureInfo.InvariantCulture);
                if (double.Parse(s, CultureInfo.InvariantCulture) == d) break;
            }
            int e = s.IndexOf('E');
            if (e >= 0)
            {
                string mant = s.Substring(0, e);
                int exp = int.Parse(s.Substring(e + 1), CultureInfo.InvariantCulture);
                return mant + "e" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", CultureInfo.InvariantCulture);
            }
            return s.IndexOf('.') < 0 ? s + ".0" : s;
        }

        static void Quote(StringBuilder sb, string s, bool ascii)
        {
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || (ascii && c > 0x7e)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
