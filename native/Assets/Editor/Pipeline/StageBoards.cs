// Builds the battleground prefabs of our own from content/native/battlegrounds/<stage>: board.json (meshes, made by the
// stage's export.py), clean.png (the floor and curtain), props.png (the cut-outs) and Board.shader. The result is committed under <stage>/Assets and copied
// into the project by the import (ImportHeroes). Run it after the pictures or the meshes change:
//
//   Unity.exe -batchmode -quit -projectPath native -executeMethod Revival.Pipeline.StageBoards.Build -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Revival.Pipeline
{
    public static class StageBoards
    {
        // stage folder under content/native/battlegrounds, prefab name
        static readonly string[][] Stages =
        {
            new[] { "christmas_stage", "Battleground_ChristmasStage" },
        };

        [MenuItem("Revival/Pipeline/Build Stage Boards")]
        public static void Build()
        {
            foreach (string[] stage in Stages) BuildStage(Pipe.Content + "/native/battlegrounds/" + stage[0], stage[1]);
        }

        static void BuildStage(string source, string name)
        {
            string folder = "Assets/hotres/battleground/" + name.ToLowerInvariant();
            string full = Pipe.Native + "/" + folder;
            string store = source + "/" + folder;
            Directory.CreateDirectory(full);
            // the committed copy first: its .meta files keep the GUIDs the same from one build to the next
            if (Directory.Exists(store))
                foreach (string f in Directory.GetFiles(store)) File.Copy(f, full + "/" + Path.GetFileName(f), true);
            File.Copy(source + "/Board.shader", full + "/Board.shader", true);
            var board = (JObj)Json.Parse(File.ReadAllText(source + "/board.json"));
            Vector2Int cleanSize = SavePicture(source + "/clean.png", full + "/clean.png", TextureFormat.RGB24);
            Vector2Int propsSize = SavePicture(source + "/props.png", full + "/props.png", TextureFormat.RGBA32);
            var keep = new HashSet<string> { "Board.shader", "Board.mat", "Props.mat", "clean.png", "props.png", name + ".prefab" };
            foreach (object o in board.Arr("parts")) keep.Add(((JObj)o).Str("name") + ".asset");
            DeleteOthers(full, keep);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var materials = new Dictionary<string, Material>
            {
                { "clean", SaveMaterial(folder, "Board.mat", Import(folder + "/clean.png", false)) },
                { "props", SaveMaterial(folder, "Props.mat", Import(folder + "/props.png", true)) },
            };
            // a raised prop must never hide a hero or an effect: only the floor and the curtain write depth, as before
            materials["props"].SetFloat("_ZWrite", 0f);

            var root = new GameObject(name);
            try
            {
                List<object> parts = board.Arr("parts");
                for (int i = 0; i < parts.Count; i++)
                {
                    var part = (JObj)parts[i];
                    var go = new GameObject(part.Str("name"));
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = SaveMesh(part, folder + "/" + go.name + ".asset");
                    var renderer = go.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = materials[part.Str("texture")];
                    // board.json lists the parts far to near: drawn in that order, all before anything else (order 0),
                    // so the props cover each other without writing depth
                    renderer.sortingOrder = i - parts.Count;
                }
                // where PvpScene.InitBattleBg hangs a curtain (same place as the original boards)
                var location = new GameObject("Location");
                location.transform.SetParent(root.transform, false);
                location.transform.localPosition = new Vector3(0f, 1f, 1.5f);
                PrefabUtility.SaveAsPrefabAsset(root, folder + "/" + name + ".prefab");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
            AssetDatabase.SaveAssets();

            Check(folder + "/" + name + ".prefab", board.Arr("parts").Count);
            CheckSize(folder + "/clean.png", cleanSize);
            CheckSize(folder + "/props.png", propsSize);

            Directory.CreateDirectory(store);
            DeleteOthers(store, keep);
            foreach (string f in Directory.GetFiles(full)) File.Copy(f, store + "/" + Path.GetFileName(f), true);
            Pipe.Log($"stage board {name}: {Directory.GetFiles(store).Length} files -> {store}");
        }

        // Files of an earlier build (and their .meta) that this board no longer has
        static void DeleteOthers(string folder, HashSet<string> keep)
        {
            if (!Directory.Exists(folder)) return;
            foreach (string f in Directory.GetFiles(folder))
            {
                string file = Path.GetFileName(f);
                if (file.EndsWith(".meta")) file = file.Substring(0, file.Length - ".meta".Length);
                if (!keep.Contains(file)) File.Delete(f);
            }
        }

        static Texture2D Import(string path, bool cutOut)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 4096;
            importer.alphaIsTransparency = cutOut;
            // NativeBuild's compression pass keeps each platform's own size limit (2048 unless set here); these are the settings
            // it wants, so it leaves them alone
            foreach (string platform in new[] { "Standalone", "Android" })
            {
                TextureImporterPlatformSettings s = importer.GetPlatformTextureSettings(platform);
                s.overridden = true;
                s.maxTextureSize = 4096;
                s.crunchedCompression = true;
                s.compressionQuality = 50;
                if (platform == "Standalone") s.format = cutOut ? TextureImporterFormat.DXT5 : TextureImporterFormat.DXT1;
                importer.SetPlatformTextureSettings(s);
            }
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material SaveMaterial(string folder, string file, Texture2D picture)
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(folder + "/Board.shader");
            Material material = AssetDatabase.LoadAssetAtPath<Material>(folder + "/" + file);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, folder + "/" + file);
            }
            material.shader = shader;
            material.mainTexture = picture;
            EditorUtility.SetDirty(material);
            return material;
        }

        // A picture with its sides rounded up to multiples of 4 (DXT and ETC need that; the meshes' UVs are fractions of
        // the picture, so the few resampled pixels change nothing on screen).
        static Vector2Int SavePicture(string from, string to, TextureFormat format)
        {
            var source = new Texture2D(2, 2);
            source.LoadImage(File.ReadAllBytes(from));
            source.wrapMode = TextureWrapMode.Clamp;
            var size = new Vector2Int((source.width + 3) / 4 * 4, (source.height + 3) / 4 * 4);
            var pixels = new Color[size.x * size.y];
            for (int y = 0; y < size.y; y++)
                for (int x = 0; x < size.x; x++)
                    pixels[y * size.x + x] = source.GetPixelBilinear((x + 0.5f) / size.x, (y + 0.5f) / size.y);
            var picture = new Texture2D(size.x, size.y, format, false);
            picture.SetPixels(pixels);
            File.WriteAllBytes(to, picture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(source);
            UnityEngine.Object.DestroyImmediate(picture);
            return size;
        }

        static Mesh SaveMesh(JObj part, string path)
        {
            var vertices = new List<Vector3>();
            foreach (List<object> v in part.Arr("vertices")) vertices.Add(new Vector3(F(v[0]), F(v[1]), F(v[2])));
            var uvs = new List<Vector2>();
            foreach (List<object> v in part.Arr("uvs")) uvs.Add(new Vector2(F(v[0]), F(v[1])));
            var triangles = new List<int>();
            foreach (object i in part.Arr("triangles")) triangles.Add((int)Convert.ToInt64(i));

            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();
            mesh.Clear();
            mesh.name = Path.GetFileNameWithoutExtension(path);
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static float F(object number) => Convert.ToSingle(number);

        static void Check(string prefabPath, int parts)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab == null) Pipe.Fail(prefabPath + ": no prefab");
            if (prefab.transform.Find("Location") == null) Pipe.Fail(prefabPath + ": no Location child");
            MeshRenderer[] renderers = prefab.GetComponentsInChildren<MeshRenderer>();
            if (renderers.Length != parts) Pipe.Fail(prefabPath + ": " + renderers.Length + " renderers, want " + parts);
            foreach (MeshRenderer r in renderers)
                if (r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_Color") || r.sharedMaterial.mainTexture == null)
                    Pipe.Fail(prefabPath + ": " + r.name + " material without _Color or picture");
        }

        static void CheckSize(string path, Vector2Int size)
        {
            var picture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (picture.width != size.x || picture.height != size.y)
                Pipe.Fail($"{path} is {picture.width}x{picture.height}, want {size.x}x{size.y}");
        }
    }
}
