// Checks of the battle map list, the saved choice and the previews (BattleMaps, BattleMapPreview). Editor only, and part of
// the Game assembly: the editor assembly cannot use game code (the import runs with it switched off).
//   Unity.exe -batchmode -quit -projectPath native -executeMethod Revival.Game.Battle.BattleMapChecks.Run -logFile <log>
#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Revival.Game.Battle
{
    public static class BattleMapChecks
    {
        const string Stage = "Assets/hotres/battleground/battleground_christmasstage/";

        [MenuItem("Revival/Checks/Battle Maps")]
        public static void Run()
        {
            Equal("basic,christmas,christmas_stage", string.Join(",", BattleMaps.All.Select(m => m.Id)), "ids");
            Equal("Basic,Christmas,Christmas Stage", string.Join(",", BattleMaps.All.Select(m => m.Title)), "titles");
            Equal("basic", BattleMaps.Find(null).Id, "no id");
            Equal("basic", BattleMaps.Find("battleground_magic").Id, "unknown id");
            foreach (BattleMap m in BattleMaps.All)
            {
                Exists(m.ScenePath);
                if (m.CurtainPath.Length > 0) Exists(m.CurtainPath);
            }

            bool had = PlayerPrefs.HasKey(BattleMaps.PrefsKey);
            string before = PlayerPrefs.GetString(BattleMaps.PrefsKey);
            try
            {
                PlayerPrefs.DeleteKey(BattleMaps.PrefsKey);
                Equal("basic", BattleMaps.Selected.Id, "nothing saved");
                BattleMaps.Select("christmas_stage");
                Equal("christmas_stage", BattleMaps.Selected.Id, "saved");
                BattleMaps.Select("christmas");
                Equal("christmas", BattleMaps.For("1000002").Id, "a player's battle");
                Equal("christmas", BattleMaps.For(null).Id, "no opponent known");
                Equal("christmas_stage", BattleMaps.For("990005").Id, "the Christmas boss");
                BattleMaps.Select("nope");
                Equal("basic", BattleMaps.Selected.Id, "unknown selection");
                PlayerPrefs.SetString(BattleMaps.PrefsKey, "gone");
                Equal("basic", BattleMaps.Selected.Id, "saved map that no longer exists");
            }
            finally
            {
                if (had) PlayerPrefs.SetString(BattleMaps.PrefsKey, before);
                else PlayerPrefs.DeleteKey(BattleMaps.PrefsKey);
                PlayerPrefs.Save();
            }
            TexturesShipAtFullSize();
            Previews();
            DarkensAllOfTheStage();
            SpritesDrawOverTheProps();
            Debug.Log("battle map checks: passed");
        }

        // Each board through the preview camera (saved to build/work/preview_<id>.png to look at). The Christmas Stage is a
        // painting carried onto its meshes, so from the battle camera it must come out as the painting again.
        static void Previews()
        {
            foreach (BattleMap m in BattleMaps.All)
            {
                GameObject board = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Real(m.ScenePath)));
                if (m.CurtainPath.Length > 0)
                    Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Real(m.CurtainPath)))
                        .transform.SetParent(board.transform.Find("Location"), false);
                Texture2D shot = Read(BattleMapPreview.Render(board, 1672, 941));
                File.WriteAllBytes(Application.dataPath + "/../../build/work/preview_" + m.Id + ".png", shot.EncodeToPNG());
                if (board != null) Fail("battle maps: the preview left the board behind");
                if (m.Id == "christmas_stage") IsThePainting(shot);
                Object.DestroyImmediate(shot);
            }
        }

        // The build's compression pass keeps each platform's size limit, and the GPU block formats need sides that are
        // multiples of 4: without both, the pictures ship scaled down. The cut-outs also need their colour carried into the
        // see-through texels, or compression draws a halo round them.
        static void TexturesShipAtFullSize()
        {
            ShipsAtFullSize("clean", 2232, 1281);
            ShipsAtFullSize("props", 2048, 1024);
            var props = (TextureImporter)AssetImporter.GetAtPath(Stage + "props.png");
            if (!props.alphaIsTransparency) Fail("battle maps: props.png is not imported as see-through");
        }

        static void ShipsAtFullSize(string name, int width, int height)
        {
            string path = Stage + name + ".png";
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) Fail("battle maps: no file " + path);
            foreach (string platform in new[] { "Standalone", "Android" })
            {
                TextureImporterPlatformSettings s = importer.GetPlatformTextureSettings(platform);
                if (!s.overridden || s.maxTextureSize < width) Fail($"battle maps: {name}.png is limited to {s.maxTextureSize} on {platform}");
            }
            var picture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (picture.width < width || picture.height < height || picture.width % 4 != 0 || picture.height % 4 != 0)
                Fail($"battle maps: {name}.png imports as {picture.width}x{picture.height} {picture.format}");
            Debug.Log($"battle maps: {name}.png {picture.width}x{picture.height} {picture.format}");
        }

        // A skill blacks the board out through each renderer's material colour (FightSkillPerformPlayer): no part may stay lit
        static void DarkensAllOfTheStage()
        {
            BattleMap map = BattleMaps.Find("christmas_stage");
            GameObject board = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Real(map.ScenePath)));
            foreach (MeshRenderer r in board.GetComponentsInChildren<MeshRenderer>())
                r.sharedMaterial = new Material(r.sharedMaterial) { color = Color.black };
            Texture2D shot = Read(BattleMapPreview.Render(board, 1672, 941));
            int lit = shot.GetPixels32().Count(p => p.r > 8 || p.g > 8 || p.b > 8);
            Object.DestroyImmediate(shot);
            if (lit > 0) Fail($"battle maps: {lit} pixels of the Christmas Stage stay lit when a skill darkens the board");
        }

        // Heroes and effects are depth-tested sprites. The board was once flat and could not get in front of them; its
        // raised props must not either: with them or without them, a sprite standing on the board shows the same.
        static void SpritesDrawOverTheProps()
        {
            // board space: ground at height 1.2 (christmas_village/layout.py), the heroes' line at depth -1.5
            foreach (float depth in new[] { -1f, 0.8f })
            {
                int with = SpritePixels(depth, true), without = SpritePixels(depth, false);
                if (with != without)
                    Fail($"battle maps: the Christmas Stage props hide {without - with} pixels of a sprite at depth {depth}");
            }
        }

        static int SpritePixels(float depth, bool props)
        {
            BattleMap map = BattleMaps.Find("christmas_stage");
            GameObject board = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Real(map.ScenePath)));
            foreach (MeshRenderer r in board.GetComponentsInChildren<MeshRenderer>())
                r.enabled = props || r.name == "Floor" || r.name == "Backdrop";
            var sprite = GameObject.CreatePrimitive(PrimitiveType.Quad);       // wide and hero-high
            var material = new Material(Shader.Find("Sprites/Default")) { color = Color.magenta };
            sprite.GetComponent<MeshRenderer>().sharedMaterial = material;
            sprite.transform.SetParent(board.transform, false);
            sprite.transform.localPosition = new Vector3(0f, 1.2f + 1.25f, depth);
            sprite.transform.localScale = new Vector3(30f, 2.5f, 1f);
            Texture2D shot = Read(BattleMapPreview.Render(board, 1672, 941));
            int seen = shot.GetPixels32().Count(p => p.r > 247 && p.g < 8 && p.b > 247);
            Object.DestroyImmediate(shot);
            Object.DestroyImmediate(material);
            if (seen == 0) Fail("battle maps: the test sprite is not in the picture");
            return seen;
        }

        static void IsThePainting(Texture2D shot)
        {
            var plate = new Texture2D(2, 2);
            plate.LoadImage(File.ReadAllBytes(Application.dataPath + "/../../content/native/battlegrounds/christmas_stage/plate.png"));
            // the 16:9 painting sits 280 / 170 pixels inside the plate (stage.py PAD_X, PAD_Y)
            Color[] want = plate.GetPixels(280, 170, shot.width, shot.height);
            Color[] got = shot.GetPixels();
            double diff = 0;
            for (int i = 0; i < got.Length; i++)
                diff += Mathf.Abs(got[i].r - want[i].r) + Mathf.Abs(got[i].g - want[i].g) + Mathf.Abs(got[i].b - want[i].b);
            diff = diff / (got.Length * 3) * 255;
            Object.DestroyImmediate(plate);
            Debug.Log($"battle maps: Christmas Stage preview differs from the painting by {diff:0.00} levels");
            if (diff > 6) Fail($"battle maps: the Christmas Stage preview is not the painting ({diff:0.0} levels)");
        }

        static Texture2D Read(RenderTexture rt)
        {
            RenderTexture before = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = before;
            rt.Release();
            Object.DestroyImmediate(rt);
            return tex;
        }

        // the table's paths are written as the game asks for them; the project folder is lower-case "hotres"
        static string Real(string path) => path.Replace("Assets/HotRes/", "Assets/hotres/");

        static void Exists(string path)
        {
            if (!File.Exists(Application.dataPath + "/../" + path)) Fail("battle maps: no file " + path);
        }

        static void Fail(string message) => throw new System.Exception(message);

        static void Equal(string want, string got, string what)
        {
            if (want != got) Fail($"battle maps, {what}: want '{want}', got '{got}'");
        }
    }
}
#endif
