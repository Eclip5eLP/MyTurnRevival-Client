// REVIVAL: texts in languages 2.1 did not have.
//
// 1. The TextMeshPro font (UI_Common_Font_Bold_SC_SDF: card names, hero names, some titles) is a 2018 font asset with 875 letters and an
//    atlas that can't take more, so umlauts, accents, Cyrillic and many kanji showed as gaps. It gets a fallback made from its own source
//    font with an empty, writable atlas: TextMeshPro adds the missing letters to that one when they are needed.
// 2. The boxes are sized for Chinese and English. Where one word is wider than its box, UGUI breaks it in the middle ("Wöchentlic / h"):
//    such a text gets smaller until the word fits. Only for languages with spaces other than English; those stay as they were.
using System.Collections.Generic;
using Game.Manager;
using TMPro;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Revival.Game
{
    public class TextFit : MonoBehaviour
    {
        private const float Interval = 0.25f;
        private const float MinScale = 0.55f;
        private static readonly char[] Breaks = { ' ', '\n', '\r', '\t', '-', '/' };

        private class Seen
        {
            public string text;
            public float width;
            public int size;      // the text's own size
            public int set;       // the size it has now (ours or its own)
        }

        private readonly Dictionary<int, Seen> _seen = new Dictionary<int, Seen>();
        private readonly HashSet<int> _fonts = new HashSet<int>();
        private float _next;

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + Interval;
            AddFallbackFonts();
            if (Active()) FitTexts();
        }

        private static bool Active()
        {
            LanguageMgr mgr = Singleton<LanguageMgr>.Ref();
            return mgr.SupportLangShot != null && mgr.SupportLangShot.Count > 0 && LanguageMgr.WordsHaveSpaces()
                && mgr.GetLanguage() != SystemLanguage.English;
        }

        // ---------------------------------------------------------------------------------------------- fonts
        private void AddFallbackFonts()
        {
            foreach (Object o in Resources.FindObjectsOfTypeAll(typeof(TMP_FontAsset)))
            {
                TMP_FontAsset font = (TMP_FontAsset)o;
                if (!_fonts.Add(font.GetInstanceID()) || font.sourceFontFile == null) continue;
                TMP_FontAsset more = Instantiate(font);
                more.name = font.name + " more";
                _fonts.Add(more.GetInstanceID());
                Texture2D atlas = new Texture2D(1, 1, TextureFormat.Alpha8, false) { name = more.name };
                more.atlasTextures = new[] { atlas };
                more.material = new Material(font.material) { name = more.name, mainTexture = atlas };
                more.isMultiAtlasTexturesEnabled = true;
                more.atlasPopulationMode = AtlasPopulationMode.Dynamic;
                more.fallbackFontAssetTable = new List<TMP_FontAsset>();
                more.ClearFontAssetData(false);
                font.atlasPopulationMode = AtlasPopulationMode.Static;   // its own atlas is full and not writable
                font.fallbackFontAssetTable = new List<TMP_FontAsset> { more };
                Debug.Log($"[Game] font {font.name}: fallback added");
            }
        }

        // ---------------------------------------------------------------------------------------------- size
        private void FitTexts()
        {
            if (_seen.Count > 4000) _seen.Clear();
            foreach (Object o in FindObjectsByType(typeof(Text), FindObjectsSortMode.None))
            {
                Text text = (Text)o;
                if (text.horizontalOverflow != HorizontalWrapMode.Wrap || text.font == null || string.IsNullOrEmpty(text.text)) continue;
                float width = text.rectTransform.rect.width;
                int id = text.GetInstanceID();
                int now = text.resizeTextForBestFit ? text.resizeTextMaxSize : text.fontSize;
                if (!_seen.TryGetValue(id, out Seen s))
                {
                    _seen[id] = s = new Seen { size = now, set = now };
                }
                else if (now != s.set)   // the game changed it (its own scaling after loading)
                {
                    s.size = s.set = now;
                    s.text = null;
                }
                if (s.text == text.text && Mathf.Approximately(s.width, width)) continue;
                s.text = text.text;
                s.width = width;
                int size = Size(text, s.size, width);
                if (size != now)
                {
                    if (text.resizeTextForBestFit)
                    {
                        text.resizeTextMinSize = Mathf.Min(text.resizeTextMinSize, size);
                        text.resizeTextMaxSize = size;
                    }
                    else
                    {
                        text.fontSize = size;
                    }
                }
                s.set = size;
            }
        }

        private static int Size(Text text, int size, float width)
        {
            if (width < 8f) return size;   // not laid out yet
            string word = LongestWord(text.text, text.supportRichText);
            if (word.Length < 5) return size;
            TextGenerationSettings settings = text.GetGenerationSettings(Vector2.zero);
            settings.fontSize = size;
            settings.resizeTextForBestFit = false;
            settings.richText = false;
            settings.horizontalOverflow = HorizontalWrapMode.Overflow;
            float wide = text.cachedTextGeneratorForLayout.GetPreferredWidth(word, settings) / text.pixelsPerUnit;
            if (wide <= width) return size;
            return Mathf.Max(Mathf.FloorToInt(size * MinScale), Mathf.FloorToInt(size * width / wide * 0.98f));
        }

        private static string LongestWord(string s, bool rich)
        {
            string best = "";
            int start = 0;
            bool tag = false;
            var plain = new System.Text.StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (rich && c == '<') tag = true;
                if (!tag) plain.Append(c);
                if (c == '>') tag = false;
            }
            string p = plain.ToString();
            while (start <= p.Length)
            {
                int end = p.IndexOfAny(Breaks, start);
                if (end < 0) end = p.Length;
                if (end - start > best.Length) best = p.Substring(start, end - start);
                start = end + 1;
            }
            return best;
        }
    }
}
