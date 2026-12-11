using System;
using System.Collections.Generic;
using Game.Core.Localization;
using Game.Domain.MasterData;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 程序化 UI 紋理快取庫與 UGUI 節點輔助工具。
    /// 將圓角膠囊、圓形、漸層、對話氣泡、全息環與剪影等程序化紋理生成統一集中，
    /// 透過靜態字典快取生成的 Sprite 與 Texture2D，消除重複逐像素生成與記憶體洩漏 (ARCH-01)。
    /// </summary>
    public static class ProceduralUiKit
    {
        private struct CacheKey : IEquatable<CacheKey>
        {
            public readonly int ShapeType; // 0: Pill, 1: Circle, 2: Gradient, 3: SpeechBubble, 4: HoloRing, 5: Silhouette
            public readonly int W;
            public readonly int H;
            public readonly Color32 C1;
            public readonly Color32 C2;
            public readonly Color32 C3;
            public readonly int Param1;
            public readonly int Param2;
            public readonly bool HasC3;

            public CacheKey(int shapeType, int w, int h, Color32 c1, Color32 c2, Color32 c3, int param1, int param2, bool hasC3)
            {
                ShapeType = shapeType;
                W = w;
                H = h;
                C1 = c1;
                C2 = c2;
                C3 = c3;
                Param1 = param1;
                Param2 = param2;
                HasC3 = hasC3;
            }

            public bool Equals(CacheKey other)
            {
                return ShapeType == other.ShapeType &&
                       W == other.W &&
                       H == other.H &&
                       C1.r == other.C1.r && C1.g == other.C1.g && C1.b == other.C1.b && C1.a == other.C1.a &&
                       C2.r == other.C2.r && C2.g == other.C2.g && C2.b == other.C2.b && C2.a == other.C2.a &&
                       HasC3 == other.HasC3 &&
                       (!HasC3 || (C3.r == other.C3.r && C3.g == other.C3.g && C3.b == other.C3.b && C3.a == other.C3.a)) &&
                       Param1 == other.Param1 &&
                       Param2 == other.Param2;
            }

            public override bool Equals(object obj)
            {
                return obj is CacheKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = ShapeType;
                    hash = (hash * 397) ^ W;
                    hash = (hash * 397) ^ H;
                    hash = (hash * 397) ^ (C1.r | (C1.g << 8) | (C1.b << 16) | (C1.a << 24));
                    hash = (hash * 397) ^ (C2.r | (C2.g << 8) | (C2.b << 16) | (C2.a << 24));
                    if (HasC3)
                    {
                        hash = (hash * 397) ^ (C3.r | (C3.g << 8) | (C3.b << 16) | (C3.a << 24));
                    }
                    hash = (hash * 397) ^ Param1;
                    hash = (hash * 397) ^ Param2;
                    return hash;
                }
            }
        }

        private static readonly Dictionary<CacheKey, Sprite> _spriteCache = new Dictionary<CacheKey, Sprite>();
        private static Font _cachedDefaultFont;
        private static bool _cachedFontIsDynamicOs;

        private static readonly string[] PreferredOsCjkFonts =
        {
            "Microsoft JhengHei UI",
            "Microsoft JhengHei",
            "Yu Gothic UI",
            "Meiryo UI",
            "Meiryo",
            "Microsoft YaHei UI",
            "Microsoft YaHei",
            "Segoe UI Symbol",
            "Segoe UI",
            "Noto Sans CJK TC",
            "Noto Sans TC",
            "PingFang TC",
            "Arial"
        };

        /// <summary>目前已快取的 Sprite 總數。</summary>
        public static int CachedSpriteCount => _spriteCache.Count;

        /// <summary>
        /// 清空快取字典，並徹底銷毀所有快取的 Sprite 與其底層 Texture2D，防止記憶體洩漏。
        /// </summary>
        public static void ClearCache()
        {
            foreach (var kvp in _spriteCache)
            {
                if (kvp.Value != null)
                {
                    if (kvp.Value.texture != null)
                    {
                        DestroyObject(kvp.Value.texture);
                    }
                    DestroyObject(kvp.Value);
                }
            }
            _spriteCache.Clear();
            UiTheme.ClearCache();
            if (_cachedDefaultFont != null && _cachedFontIsDynamicOs)
            {
                DestroyObject(_cachedDefaultFont);
            }
            _cachedDefaultFont = null;
            _cachedFontIsDynamicOs = false;
            AssetService.ClearSharedStreamingCache();
        }

        private static void DestroyObject(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(obj);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }
        }

        /// <summary>
        /// 取得或生成圓角膠囊 Sprite（兩端為半圓形）。
        /// </summary>
        public static Sprite GetPillSprite(int w, int h, Color fill, Color border)
        {
            if (w <= 0 || h <= 0) return null;
            var key = new CacheKey(0, w, h, (Color32)fill, (Color32)border, default, 0, 0, false);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            float r = h * 0.5f;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * w;
                for (int x = 0; x < w; x++)
                {
                    float dx = x < r ? (r - x) : (x > w - r ? (x - (w - r)) : 0f);
                    float dy = y - r;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    if (dist > r)
                    {
                        pixels[rowOffset + x] = Color.clear;
                    }
                    else if (dist > r - 2f)
                    {
                        pixels[rowOffset + x] = border;
                    }
                    else
                    {
                        pixels[rowOffset + x] = fill;
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            _spriteCache[key] = sp;
            return sp;
        }

        /// <summary>
        /// 取得或生成正圓形 Sprite（含可自訂厚度的邊框）。
        /// </summary>
        public static Sprite GetCircleSprite(int size, Color fill, Color border, int borderWidth)
        {
            if (size <= 0) return null;
            var key = new CacheKey(1, size, size, (Color32)fill, (Color32)border, default, borderWidth, 0, false);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                int rowOffset = y * size;
                float dy = y - r;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - r;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);

                    if (dist > r)
                    {
                        pixels[rowOffset + x] = Color.clear;
                    }
                    else if (dist > r - borderWidth)
                    {
                        pixels[rowOffset + x] = border;
                    }
                    else
                    {
                        pixels[rowOffset + x] = fill;
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            _spriteCache[key] = sp;
            return sp;
        }

        public enum UiButtonStyle
        {
            PrimaryGold,
            SecondaryCyan,
            GlassNeutral,
            DangerRed,
            AccentPurple,
            SuccessEmerald
        }

        public static readonly Color ThemeGlassTop = new Color(0.11f, 0.16f, 0.27f, 0.90f);
        public static readonly Color ThemeGlassBottom = new Color(0.06f, 0.09f, 0.17f, 0.94f);
        public static readonly Color ThemeGlassBorder = new Color(0.38f, 0.72f, 1.00f, 0.42f);
        public static readonly Color ThemeGoldBorder = new Color(0.98f, 0.84f, 0.42f, 0.92f);
        public static readonly Color ThemeTitleGold = new Color(0.98f, 0.90f, 0.62f, 1f);
        public static readonly Color ThemeSubCyan = new Color(0.45f, 0.86f, 1.00f, 0.95f);

        /// <summary>
        /// 取得或生成支援圓角抗鋸齒與完整轉角描邊的垂直漸層 Sprite（使用精確圓角 SDF 與 9-slice 支援）。
        /// </summary>
        public static Sprite GetGradientSprite(int w, int h, Color top, Color bottom, Color? border = null, int borderWidth = 0, int radius = 0)
        {
            if (w <= 0 || h <= 0) return null;
            Color bCol = border ?? Color.clear;
            bool hasBorder = border.HasValue && borderWidth > 0;
            var key = new CacheKey(2, w, h, (Color32)top, (Color32)bottom, (Color32)bCol, borderWidth, radius, hasBorder);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color[w * h];
            float denom = h > 1 ? (h - 1) : 1f;
            float halfW = w * 0.5f;
            float halfH = h * 0.5f;
            float r = Mathf.Clamp(radius, 0f, Mathf.Min(halfW, halfH) - 1f);
            float bw = hasBorder ? Mathf.Max(1f, borderWidth) : 0f;

            for (int y = 0; y < h; y++)
            {
                float t = (float)y / denom;
                Color rowCol = Color.Lerp(bottom, top, t);
                // 頂部微妙玻璃高光帶
                if (t > 0.84f)
                {
                    float sheen = (t - 0.84f) / 0.16f;
                    rowCol = Color.Lerp(rowCol, new Color(1f, 1f, 1f, rowCol.a), sheen * 0.08f);
                }
                int rowOffset = y * w;
                float py = Mathf.Abs((y + 0.5f) - halfH) - (halfH - r);

                for (int x = 0; x < w; x++)
                {
                    float px = Mathf.Abs((x + 0.5f) - halfW) - (halfW - r);
                    float outDist = Mathf.Sqrt(Mathf.Max(px, 0f) * Mathf.Max(px, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
                    float inDist = Mathf.Min(Mathf.Max(px, py), 0f);
                    float sdf = outDist + inDist - r; // <= 0 inside, > 0 outside

                    float outerAlpha = Mathf.Clamp01(0.5f - sdf);
                    if (outerAlpha <= 0.001f)
                    {
                        pixels[rowOffset + x] = Color.clear;
                        continue;
                    }

                    Color finalCol = rowCol;
                    if (hasBorder)
                    {
                        float borderMix = Mathf.Clamp01(sdf + bw + 0.5f);
                        if (borderMix > 0.001f)
                        {
                            finalCol = Color.Lerp(rowCol, bCol, borderMix * bCol.a);
                            finalCol.a = Mathf.Max(rowCol.a, bCol.a * borderMix);
                        }
                    }

                    finalCol.a *= outerAlpha;
                    pixels[rowOffset + x] = finalCol;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            float slice = r > 0 ? Mathf.Min(Mathf.Ceil(r + bw + 1f), Mathf.Floor(Mathf.Min(w, h) * 0.45f)) : 0f;
            Vector4 borderVec = slice > 0 ? new Vector4(slice, slice, slice, slice) : Vector4.zero;
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, borderVec);
            _spriteCache[key] = sp;
            return sp;
        }

        public static void ApplyStretch(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, float padLeft = 0f, float padBottom = 0f, float padRight = 0f, float padTop = 0f)
        {
            if (rt == null) return;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = new Vector2(padLeft, padBottom);
            rt.offsetMax = new Vector2(-padRight, -padTop);
        }

        public static void StyleGlassPanel(Image img, Color? borderColor = null, int radius = 14, float alphaBoost = 1f)
        {
            if (img == null) return;
            Color top = ThemeGlassTop;
            Color bottom = ThemeGlassBottom;
            top.a = Mathf.Clamp01(top.a * alphaBoost);
            bottom.a = Mathf.Clamp01(bottom.a * alphaBoost);
            Sprite sp = GetGradientSprite(96, 96, top, bottom, borderColor ?? ThemeGlassBorder, 2, radius);
            img.sprite = sp;
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void StyleGlassPanel(Image img, int radius, Color borderColor, float alphaBoost = 1f)
        {
            StyleGlassPanel(img, (Color?)borderColor, radius, alphaBoost);
        }

        public static void StyleButton(Button btn, UiButtonStyle style, int radius = 12)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null)
            {
                StyleButtonImage(img, style, radius);
            }
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.08f, 1.08f, 1.12f, 1f);
            cb.pressedColor = new Color(0.84f, 0.86f, 0.90f, 1f);
            cb.selectedColor = new Color(1.05f, 1.05f, 1.08f, 1f);
            cb.disabledColor = new Color(0.55f, 0.58f, 0.64f, 0.65f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
        }

        public static void StyleButtonImage(Image img, UiButtonStyle style, int radius = 12)
        {
            if (img == null) return;
            Color top, bottom, border;
            switch (style)
            {
                case UiButtonStyle.PrimaryGold:
                    top = new Color(0.95f, 0.62f, 0.14f, 0.98f);
                    bottom = new Color(0.74f, 0.34f, 0.06f, 0.98f);
                    border = new Color(1.00f, 0.90f, 0.52f, 0.96f);
                    break;
                case UiButtonStyle.SecondaryCyan:
                    top = new Color(0.14f, 0.36f, 0.58f, 0.96f);
                    bottom = new Color(0.08f, 0.19f, 0.35f, 0.96f);
                    border = new Color(0.36f, 0.82f, 1.00f, 0.82f);
                    break;
                case UiButtonStyle.DangerRed:
                    top = new Color(0.52f, 0.16f, 0.24f, 0.95f);
                    bottom = new Color(0.32f, 0.09f, 0.15f, 0.96f);
                    border = new Color(1.00f, 0.48f, 0.58f, 0.78f);
                    break;
                case UiButtonStyle.AccentPurple:
                    top = new Color(0.45f, 0.20f, 0.58f, 0.96f);
                    bottom = new Color(0.26f, 0.10f, 0.38f, 0.96f);
                    border = new Color(0.84f, 0.58f, 1.00f, 0.84f);
                    break;
                case UiButtonStyle.SuccessEmerald:
                    top = new Color(0.14f, 0.54f, 0.38f, 0.96f);
                    bottom = new Color(0.08f, 0.33f, 0.24f, 0.96f);
                    border = new Color(0.44f, 0.96f, 0.72f, 0.85f);
                    break;
                default: // GlassNeutral
                    top = new Color(0.15f, 0.22f, 0.35f, 0.92f);
                    bottom = new Color(0.09f, 0.13f, 0.22f, 0.95f);
                    border = new Color(0.55f, 0.76f, 0.96f, 0.52f);
                    break;
            }
            img.sprite = GetGradientSprite(96, 64, top, bottom, border, 2, radius);
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void AddTextShadow(Text txt, float alpha = 0.75f)
        {
            if (txt == null) return;
            Shadow sh = txt.GetComponent<Shadow>();
            if (sh == null) sh = txt.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, alpha);
            sh.effectDistance = new Vector2(1.2f, -1.5f);
        }

        public static Image ApplyAtmosphericBackdrop(Transform parent, string name, Color tint)
        {
            GameObject bgGo = CreateUiObject(name, parent);
            StretchFull(bgGo.GetComponent<RectTransform>());
            Image img = bgGo.AddComponent<Image>();
            Sprite bgSp = AssetService.ResolveStreamingSprite(
                "ui_shared_observatory_bg",
                new[] { "Backgrounds/lobby_night.png", "Backgrounds/lobby_default.png", "Backgrounds/title_bg.png" },
                new Vector2(0.5f, 0.5f),
                "[ProceduralUiKit]");
            if (bgSp != null)
            {
                img.sprite = bgSp;
                img.preserveAspect = false;
                img.color = tint;
            }
            else
            {
                img.sprite = GetGradientSprite(128, 128, new Color(0.08f, 0.12f, 0.20f, 1f), new Color(0.03f, 0.05f, 0.10f, 1f));
                img.color = Color.white;
            }
            img.raycastTarget = false;
            return img;
        }

        public static Image ApplyAtmosphericBackdrop(Transform parent, Color topOverlay, Color bottomOverlay)
        {
            Image bgImg = ApplyAtmosphericBackdrop(parent, "AtmosphericBg", new Color(0.55f, 0.64f, 0.82f, 1f));
            GameObject vigGo = CreateUiObject("AtmosphericVignette", parent);
            StretchFull(vigGo.GetComponent<RectTransform>());
            Image vigImg = vigGo.AddComponent<Image>();
            vigImg.sprite = GetGradientSprite(64, 128, topOverlay, bottomOverlay);
            vigImg.raycastTarget = false;
            return bgImg;
        }

        /// <summary>
        /// 取得或生成對話氣泡 Sprite（圓角矩形，固定半徑 16px）。
        /// </summary>
        public static Sprite GetSpeechBubbleSprite(int w, int h, Color fill, Color border)
        {
            if (w <= 0 || h <= 0) return null;
            var key = new CacheKey(3, w, h, (Color32)fill, (Color32)border, default, 0, 0, false);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            float r = 16f;
            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * w;
                for (int x = 0; x < w; x++)
                {
                    float cx = x < r ? (r - x) : (x >= w - r ? (x - (w - r - 1)) : 0f);
                    float cy = y < r ? (r - y) : (y >= h - r ? (y - (h - r - 1)) : 0f);
                    float dist = Mathf.Sqrt(cx * cx + cy * cy);

                    if (dist > r)
                    {
                        pixels[rowOffset + x] = Color.clear;
                    }
                    else if (dist > r - 2f)
                    {
                        pixels[rowOffset + x] = border;
                    }
                    else
                    {
                        pixels[rowOffset + x] = fill;
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            _spriteCache[key] = sp;
            return sp;
        }

        /// <summary>
        /// 取得或生成全息地台環光 Sprite。
        /// </summary>
        public static Sprite GetHoloRingSprite(int w, int h, Color color)
        {
            if (w <= 0 || h <= 0) return null;
            var key = new CacheKey(4, w, h, (Color32)color, default, default, 0, 0, false);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];
            float rx = w * 0.5f;
            float ry = h * 0.5f;

            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * w;
                float dy = (y - ry) / ry;
                for (int x = 0; x < w; x++)
                {
                    float dx = (x - rx) / rx;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);

                    if (d > 1f || d < 0.65f)
                    {
                        pixels[rowOffset + x] = Color.clear;
                    }
                    else
                    {
                        float alpha = (1f - Mathf.Abs(d - 0.85f) / 0.15f) * color.a;
                        pixels[rowOffset + x] = new Color(color.r, color.g, color.b, alpha);
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            _spriteCache[key] = sp;
            return sp;
        }

        /// <summary>
        /// 取得或生成看板娘預設占位剪影 Sprite。
        /// </summary>
        public static Sprite GetSilhouetteSprite(int w, int h)
        {
            if (w <= 0 || h <= 0) return null;
            var key = new CacheKey(5, w, h, default, default, default, 0, 0, false);
            if (_spriteCache.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color[w * h];

            for (int y = 0; y < h; y++)
            {
                int rowOffset = y * w;
                float ty = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float tx = Mathf.Abs((float)x / w - 0.5f) * 2f;
                    float shape = 1f - ty * 0.5f;
                    if (tx < shape * 0.6f && ty < 0.95f)
                    {
                        float a = Mathf.Lerp(0.85f, 0.2f, ty);
                        pixels[rowOffset + x] = new Color(0.18f, 0.25f, 0.38f, a);
                    }
                    else
                    {
                        pixels[rowOffset + x] = Color.clear;
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            _spriteCache[key] = sp;
            return sp;
        }

        /// <summary>
        /// 建立包含 RectTransform 的 UI GameObject 並附加至 parent。
        /// </summary>
        public static GameObject CreateUiObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        /// <summary>
        /// 將 RectTransform 設定為撐滿父容器（包含可選外邊距）。
        /// </summary>
        public static void StretchFull(RectTransform rt, float margin = 0f)
        {
            if (rt == null) return;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(margin, margin);
            rt.offsetMax = new Vector2(-margin, -margin);
        }

        /// <summary>
        /// 取得支援繁中／簡中／日文／英文與常用符號的預設字型。
        /// 優先從作業系統建立多字型回退鏈的動態 CJK 字型，headless 或無系統字型時安全退回 LegacyRuntime.ttf / Arial.ttf。
        /// </summary>
        public static Font GetDefaultFont()
        {
            if (_cachedDefaultFont != null)
            {
                return _cachedDefaultFont;
            }

            try
            {
                string[] installed = Font.GetOSInstalledFontNames();
                if (installed != null && installed.Length > 0)
                {
                    var installedSet = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);
                    var matched = new List<string>(PreferredOsCjkFonts.Length);
                    for (int i = 0; i < PreferredOsCjkFonts.Length; i++)
                    {
                        if (installedSet.Contains(PreferredOsCjkFonts[i]))
                        {
                            matched.Add(PreferredOsCjkFonts[i]);
                        }
                    }

                    if (matched.Count > 0)
                    {
                        Font osFont = Font.CreateDynamicFontFromOSFont(matched.ToArray(), 24);
                        if (osFont != null)
                        {
                            _cachedDefaultFont = osFont;
                            _cachedFontIsDynamicOs = true;
                            return _cachedDefaultFont;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Headless / 測試環境若不支援 OS 動態字型，安全退回內建字型
            }

            Font fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (fallback == null) fallback = Resources.GetBuiltinResource<Font>("Arial.ttf");
            _cachedDefaultFont = fallback;
            _cachedFontIsDynamicOs = false;
            return _cachedDefaultFont;
        }

        /// <summary>
        /// 建立以比例錨點定位且包含 RectTransform 與 Image 的面板節點。
        /// </summary>
        public static GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            go.GetComponent<Image>().color = color;
            return go;
        }

        /// <summary>
        /// 建立以比例錨點定位的文字標籤節點（統一套用內建字型與預設非射線遮擋）。
        /// </summary>
        public static Text CreateText(
            Transform parent,
            string name,
            string value,
            Vector2 anchorMin,
            Vector2 anchorMax,
            int fontSize,
            Color color,
            TextAnchor alignment = TextAnchor.MiddleCenter,
            HorizontalWrapMode horizontalOverflow = HorizontalWrapMode.Wrap,
            bool raycastTarget = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var txt = go.GetComponent<Text>();
            txt.font = GetDefaultFont();
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = alignment;
            txt.SetUiText(value);
            txt.horizontalOverflow = horizontalOverflow;
            txt.raycastTarget = raycastTarget;
            return txt;
        }

        /// <summary>
        /// 建立以比例錨點定位且附帶居中文字標籤的按鈕節點。
        /// </summary>
        public static Button CreateButton(
            Transform parent,
            string name,
            string text,
            Vector2 anchorMin,
            Vector2 anchorMax,
            UnityAction onClick,
            Color bgColor,
            int fontSize = 16,
            float labelMargin = 0f,
            HorizontalWrapMode labelOverflow = HorizontalWrapMode.Wrap)
        {
            GameObject go = CreatePanel(parent, name, anchorMin, anchorMax, bgColor);
            var btn = go.AddComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(onClick);
            Text txt = CreateText(go.transform, "Label", text, Vector2.zero, Vector2.one, fontSize, Color.white, TextAnchor.MiddleCenter, labelOverflow);
            if (labelMargin > 0f) StretchFull(txt.rectTransform, labelMargin);
            return btn;
        }

        /// <summary>
        /// 透過目前安裝之 ILocalizationService（或磁碟字典備援）統一解析角色顯示名稱。
        /// </summary>
        public static string ResolveCharacterName(string charId, CharacterDef def = null)
        {
            if (def == null && !string.IsNullOrEmpty(charId))
            {
                var chars = GameServices.Core?.Master?.Characters;
                if (chars != null) chars.TryGetValue(charId, out def);
            }
            return LocalizationResolver.ResolveCharacterName(GameServices.Localization, charId, def);
        }

        /// <summary>
        /// 解析戰鬥單位（含我方與敵方）顯示名稱，無 hard-code switch。
        /// </summary>
        public static string ResolveUnitName(string unitId)
        {
            return LocalizationResolver.ResolveUnitShortName(GameServices.Localization, unitId, GameServices.Core?.Master);
        }

        /// <summary>
        /// 統一解析任意 loc: 鍵值或原文顯示字串。
        /// </summary>
        public static string ResolveDisplayText(string rawOrKey, string fallback = null)
        {
            return LocalizationResolver.Resolve(GameServices.Localization, rawOrKey, fallback);
        }
    }
}
