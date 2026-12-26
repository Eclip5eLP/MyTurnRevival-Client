// Test helper for NativeBuild.ApplyCompressionSettings (not part of any build): -executeMethod CompressionTestTools.Reset [-compressionRoot Assets/...]
// clears the settings the pass sets (platform overrides of textures, the vocal sample-rate override, model mesh compression) under the root,
// so the pass has work to do and its result can be compared before/after a change (tools\snapshot_meta.ps1 + tools\compare_lists.ps1).
using UnityEditor;
using UnityEngine;

public static class CompressionTestTools
{
    public static void Reset()
    {
        string root = NativeBuild.Arg("-compressionRoot", "Assets/hotres");
        int textures = 0, audios = 0, models = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string guid in AssetDatabase.FindAssets("", new[] { root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AssetImporter imp = AssetImporter.GetAtPath(path);
                if (imp is TextureImporter tex)
                {
                    if (tex.textureType == TextureImporterType.NormalMap || tex.textureCompression == TextureImporterCompression.Uncompressed) continue;
                    foreach (string platform in new[] { "Android", "Standalone" })
                    {
                        var s = tex.GetPlatformTextureSettings(platform);
                        s.overridden = false;
                        s.crunchedCompression = false;
                        tex.SetPlatformTextureSettings(s);
                    }
                    tex.SaveAndReimport();
                    textures++;
                }
                else if (imp is AudioImporter aud && path.ToLowerInvariant().Contains("/vocal/"))
                {
                    var s = aud.defaultSampleSettings;
                    s.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                    aud.defaultSampleSettings = s;
                    aud.forceToMono = false;
                    aud.SaveAndReimport();
                    audios++;
                }
                else if (imp is ModelImporter model)
                {
                    model.meshCompression = ModelImporterMeshCompression.Off;
                    model.SaveAndReimport();
                    models++;
                }
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        Debug.Log($"[CompressionTestTools] reset under {root}: {textures} textures, {audios} vocal clips, {models} models");
    }
}
