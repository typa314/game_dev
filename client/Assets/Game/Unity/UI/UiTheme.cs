using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// Tier-1 anime tactical RPG visual design system (Obsidian Glass + Champagne Gold + Ice Cyan).
    /// Generates and caches high-craft procedural 9-slice sprites (chamfered frames, slanted blades,
    /// editorial cards with corner brackets, astral geometric sigils, cinematic scrims, and soft shadows).
    /// </summary>
    public static class UiTheme
    {
        // ---- Core Luxury Palette ----
        public static readonly Color ObsidianDeep = new Color(0.035f, 0.050f, 0.090f, 0.94f);
        public static readonly Color ObsidianGlass = new Color(0.055f, 0.080f, 0.140f, 0.86f);
        public static readonly Color ObsidianLight = new Color(0.095f, 0.135f, 0.220f, 0.88f);
        public static readonly Color ObsidianModal = new Color(0.045f, 0.065f, 0.115f, 0.96f);

        public static readonly Color ChampagneGold = new Color(0.95f, 0.82f, 0.48f, 1.00f);
        public static readonly Color AntiqueGold = new Color(0.78f, 0.62f, 0.28f, 0.88f);
        public static readonly Color GoldHairline = new Color(0.94f, 0.80f, 0.44f, 0.58f);
        public static readonly Color GoldBright = new Color(1.00f, 0.92f, 0.68f, 1.00f);

        public static readonly Color IvoryText = new Color(0.96f, 0.97f, 1.00f, 1.00f);
        public static readonly Color SlateSubtext = new Color(0.66f, 0.74f, 0.86f, 0.94f);
        public static readonly Color MutedText = new Color(0.48f, 0.54f, 0.65f, 0.85f);

        public static readonly Color TacticalCyan = new Color(0.32f, 0.84f, 1.00f, 1.00f);
        public static readonly Color CyanHairline = new Color(0.42f, 0.76f, 0.98f, 0.34f);
        public static readonly Color CrimsonAccent = new Color(0.94f, 0.34f, 0.40f, 1.00f);
        public static readonly Color EmeraldAccent = new Color(0.32f, 0.92f, 0.62f, 1.00f);
        public static readonly Color AmethystAccent = new Color(0.76f, 0.50f, 1.00f, 1.00f);
        public static readonly Color RoseAffection = new Color(1.00f, 0.62f, 0.78f, 1.00f);

        public static readonly Color HairlineSubtle = new Color(0.78f, 0.86f, 1.00f, 0.18f);
        public static readonly Color HairlineFocus = new Color(0.96f, 0.84f, 0.50f, 0.85f);

        public enum BladeStyle
        {
            RadiantGold,
            TacticalCyan,
            ObsidianGlass,
            CrimsonDanger,
            AmethystSpecial,
            EmeraldSuccess,
            SilverIvory
        }

        private struct Key : IEquatable<Key>
        {
            public readonly int Kind;
            public readonly int W;
            public readonly int H;
            public readonly Color32 C1;
            public readonly Color32 C2;
            public readonly Color32 C3;
            public readonly int P1;
            public readonly int P2;

            public Key(int kind, int w, int h, Color32 c1, Color32 c2, Color32 c3, int p1, int p2)
            {
                Kind = kind;
                W = w;
                H = h;
                C1 = c1;
                C2 = c2;
                C3 = c3;
                P1 = p1;
                P2 = p2;
            }

            public bool Equals(Key o) =>
                Kind == o.Kind && W == o.W && H == o.H && P1 == o.P1 && P2 == o.P2 &&
                C1.r == o.C1.r && C1.g == o.C1.g && C1.b == o.C1.b && C1.a == o.C1.a &&
                C2.r == o.C2.r && C2.g == o.C2.g && C2.b == o.C2.b && C2.a == o.C2.a &&
                C3.r == o.C3.r && C3.g == o.C3.g && C3.b == o.C3.b && C3.a == o.C3.a;

            public override bool Equals(object obj) => obj is Key k && Equals(k);

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = Kind;
                    h = (h * 397) ^ W;
                    h = (h * 397) ^ H;
                    h = (h * 397) ^ P1;
                    h = (h * 397) ^ P2;
                    h = (h * 397) ^ (C1.r | (C1.g << 8) | (C1.b << 16) | (C1.a << 24));
                    h = (h * 397) ^ (C2.r | (C2.g << 8) | (C2.b << 16) | (C2.a << 24));
                    h = (h * 397) ^ (C3.r | (C3.g << 8) | (C3.b << 16) | (C3.a << 24));
                    return h;
                }
            }
        }

        private static readonly Dictionary<Key, Sprite> Cache = new Dictionary<Key, Sprite>();
        private static readonly Dictionary<(Texture2D tex, int featherPx, bool featherBottom), Sprite> FeatheredCache = new Dictionary<(Texture2D tex, int featherPx, bool featherBottom), Sprite>();

        public static void ClearCache()
        {
            foreach (var sp in Cache.Values)
            {
                if (sp == null) continue;
                var tex = sp.texture;
                SafeDestroy(sp);
                SafeDestroy(tex);
            }
            Cache.Clear();

            foreach (var sp in FeatheredCache.Values)
            {
                if (sp == null) continue;
                var tex = sp.texture;
                SafeDestroy(sp);
                SafeDestroy(tex);
            }
            FeatheredCache.Clear();
        }

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        public static Color RarityColor(string rarity)
        {
            if (string.IsNullOrEmpty(rarity)) return SlateSubtext;
            string r = rarity.ToUpperInvariant();
            if (r.Contains("UR")) return new Color(1.00f, 0.52f, 0.86f, 1f);
            if (r.Contains("SSR")) return ChampagneGold;
            if (r.Contains("SR")) return AmethystAccent;
            return TacticalCyan;
        }

        /// <summary>
        /// Chamfered tactical panel (45-deg cut corners on top-left & bottom-right, or all 4 corners),
        /// subtle vertical luxury gradient, delicate 1px hairline border, subtle top sheen & micro tech-hatch.
        /// 9-slice ready.
        /// </summary>
        public static Sprite GetChamferedSprite(
            Color top,
            Color bottom,
            Color border,
            int chamfer = 12,
            bool cutAllFour = false,
            bool techHatch = true,
            int size = 128)
        {
            int flags = (cutAllFour ? 1 : 0) | (techHatch ? 2 : 0);
            var key = new Key(10, size, size, top, bottom, border, chamfer, flags);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            int w = size;
            int h = size;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            float c = Mathf.Clamp(chamfer, 0f, size * 0.30f);
            float invSqrt2 = 0.70710678f;

            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                Color grad = Color.Lerp(bottom, top, t);
                if (t > 0.86f)
                {
                    float sheen = (t - 0.86f) / 0.14f;
                    grad = Color.Lerp(grad, new Color(1f, 1f, 1f, grad.a), sheen * 0.10f);
                }
                int row = y * w;

                for (int x = 0; x < w; x++)
                {
                    float fx = x + 0.5f;
                    float fy = y + 0.5f;

                    float dLeft = -fx;
                    float dRight = fx - w;
                    float dBottom = -fy;
                    float dTop = fy - h;
                    float dRect = Mathf.Max(Mathf.Max(dLeft, dRight), Mathf.Max(dBottom, dTop));

                    // Exact signed distance inside chamfered polygon (approx smooth near edge)
                    float dTLSigned = (c - ((h - fy) + fx)) * invSqrt2;
                    float dBRSigned = (c - (fy + (w - fx))) * invSqrt2;
                    float sdf = Mathf.Max(dRect, Mathf.Max(dTLSigned, dBRSigned));
                    if (cutAllFour)
                    {
                        float dTRSigned = (c - ((h - fy) + (w - fx))) * invSqrt2;
                        float dBLSigned = (c - (fy + fx)) * invSqrt2;
                        sdf = Mathf.Max(sdf, Mathf.Max(dTRSigned, dBLSigned));
                    }

                    float alpha = Mathf.Clamp01(0.5f - sdf);
                    if (alpha <= 0.001f)
                    {
                        px[row + x] = Color.clear;
                        continue;
                    }

                    Color col = grad;
                    if (techHatch && ((x + y) % 10 == 0))
                    {
                        col.r = Mathf.Clamp01(col.r + 0.018f);
                        col.g = Mathf.Clamp01(col.g + 0.022f);
                        col.b = Mathf.Clamp01(col.b + 0.030f);
                    }

                    // 1.5px crisp anti-aliased border
                    float borderMix = Mathf.Clamp01(sdf + 1.6f);
                    if (borderMix > 0.001f && border.a > 0.001f)
                    {
                        col = Color.Lerp(col, border, borderMix * border.a);
                        col.a = Mathf.Max(col.a, border.a * borderMix);
                    }

                    // Top hairline specular accent
                    if (y >= h - 3 && sdf < -0.5f)
                    {
                        col = Color.Lerp(col, new Color(1f, 0.98f, 0.92f, col.a), 0.14f);
                    }

                    col.a *= alpha;
                    px[row + x] = col;
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            float slice = Mathf.Min(c + 4f, size * 0.44f);
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(slice, slice, slice, slice));
            Cache[key] = sp;
            return sp;
        }

        private static int PackColor32(Color col)
        {
            Color32 c = (Color32)col;
            return c.r | (c.g << 8) | (c.b << 16) | (c.a << 24);
        }

        /// <summary>
        /// Luxury editorial frosted glass surface with silky large-radius rounded corners,
        /// subtle vertical gradient, soft top specular sheen, and delicate luminous rim (zero hard corner brackets).
        /// 9-slice ready.
        /// </summary>
        public static Sprite GetEditorialCardSprite(Color top, Color bottom, Color border, Color bracketColor, int size = 128)
        {
            size = Mathf.Max(64, size);
            var key = new Key(11, size, size, top, bottom, bracketColor, PackColor32(border), 1);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            int w = size;
            int h = size;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            float r = Mathf.Min(22f, size * 0.28f);

            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                Color grad = Color.Lerp(bottom, top, t);
                if (t > 0.72f)
                {
                    float sheen = (t - 0.72f) / 0.28f;
                    grad = Color.Lerp(grad, new Color(1f, 0.98f, 0.94f, grad.a), sheen * 0.09f);
                }
                int row = y * w;
                float py = Mathf.Abs((y + 0.5f) - h * 0.5f) - (h * 0.5f - r);

                for (int x = 0; x < w; x++)
                {
                    float pxCoord = Mathf.Abs((x + 0.5f) - w * 0.5f) - (w * 0.5f - r);
                    float outDist = Mathf.Sqrt(Mathf.Max(pxCoord, 0f) * Mathf.Max(pxCoord, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
                    float inDist = Mathf.Min(Mathf.Max(pxCoord, py), 0f);
                    float sdf = outDist + inDist - r;

                    float alpha = Mathf.Clamp01(0.5f - sdf);
                    if (alpha <= 0.001f)
                    {
                        px[row + x] = Color.clear;
                        continue;
                    }

                    Color col = grad;
                    // Delicate anti-aliased frosted rim (blending subtle accent tint near top edge)
                    float borderMix = Mathf.Clamp01((sdf + 1.6f) / 1.35f);
                    if (borderMix > 0.001f && border.a > 0.001f)
                    {
                        Color rimCol = t > 0.65f && bracketColor.a > 0.01f
                            ? Color.Lerp(border, bracketColor, (t - 0.65f) / 0.35f * 0.45f)
                            : border;
                        col = Color.Lerp(col, rimCol, borderMix * rimCol.a);
                        col.a = Mathf.Max(col.a, rimCol.a * borderMix);
                    }

                    col.a *= alpha;
                    px[row + x] = col;
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            float slice = Mathf.Min(Mathf.Ceil(r) + 4f, size * 0.42f);
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(slice, slice, slice, slice));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// High-craft organic kinetic CTA pill (silky rounded stadium silhouette, metallic diagonal sheen, luminous rim).
        /// </summary>
        public static Sprite GetBladeSprite(BladeStyle style, int chamfer = 12)
        {
            GetBladePalette(style, out Color top, out Color bottom, out Color border, out Color gloss);
            var key = new Key(12, 180, 48, top, bottom, border, chamfer, (int)style + 100);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            int w = 180;
            int h = 48;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            // chamfers >= 9 become full-stadium silky pills; smaller tags get graceful rounded corners
            float r = chamfer >= 9 ? (h * 0.5f - 1.5f) : Mathf.Clamp(chamfer * 2.2f, 9f, h * 0.5f - 2f);
            float halfW = w * 0.5f - r - 1f;
            float halfH = Mathf.Max(0f, h * 0.5f - r - 1f);

            for (int y = 0; y < h; y++)
            {
                float ty = (float)y / (h - 1);
                Color grad = Color.Lerp(bottom, top, Mathf.Pow(ty, 0.85f));
                float upperSheen = ty > 0.54f ? (ty - 0.54f) * 0.24f : 0f;
                int row = y * w;
                float py = Mathf.Abs((y + 0.5f) - h * 0.5f) - halfH;
                for (int x = 0; x < w; x++)
                {
                    float pxCoord = Mathf.Abs((x + 0.5f) - w * 0.5f) - halfW;
                    float outDist = Mathf.Sqrt(Mathf.Max(pxCoord, 0f) * Mathf.Max(pxCoord, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
                    float inDist = Mathf.Min(Mathf.Max(pxCoord, py), 0f);
                    float sdf = outDist + inDist - r;

                    float alpha = Mathf.Clamp01(0.5f - sdf);
                    if (alpha <= 0.001f)
                    {
                        px[row + x] = Color.clear;
                        continue;
                    }

                    Color col = grad;
                    col.r = Mathf.Clamp01(col.r + upperSheen);
                    col.g = Mathf.Clamp01(col.g + upperSheen);
                    col.b = Mathf.Clamp01(col.b + upperSheen);

                    // Luxury diagonal metallic sheen stripe
                    float diag = ((float)x / w) * 0.85f + ty * 0.35f;
                    float glossBand = Mathf.Exp(-Mathf.Pow((diag - 0.58f) / 0.14f, 2f));
                    col = Color.Lerp(col, new Color(gloss.r, gloss.g, gloss.b, col.a), glossBand * gloss.a);

                    // Crisp anti-aliased luminous rim border
                    float borderMix = Mathf.Clamp01((sdf + 1.85f) / 1.45f);
                    if (borderMix > 0.001f)
                    {
                        col = Color.Lerp(col, border, borderMix * border.a);
                        col.a = Mathf.Max(col.a, border.a * borderMix);
                    }

                    col.a *= alpha;
                    px[row + x] = col;
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            float capX = Mathf.Min(Mathf.Ceil(r) + 2f, w * 0.42f);
            float capY = chamfer >= 9 ? 4f : Mathf.Min(Mathf.Ceil(r) + 2f, h * 0.42f);
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(capX, capY, capX, capY));
            Cache[key] = sp;
            return sp;
        }

        public static void GetBladePalette(BladeStyle style, out Color top, out Color bottom, out Color border, out Color gloss)
        {
            switch (style)
            {
                case BladeStyle.RadiantGold:
                    top = new Color(0.98f, 0.72f, 0.22f, 0.99f);
                    bottom = new Color(0.76f, 0.40f, 0.08f, 0.99f);
                    border = new Color(1.00f, 0.93f, 0.64f, 1.00f);
                    gloss = new Color(1.00f, 0.97f, 0.84f, 0.26f);
                    break;
                case BladeStyle.TacticalCyan:
                    top = new Color(0.14f, 0.38f, 0.60f, 0.96f);
                    bottom = new Color(0.07f, 0.19f, 0.36f, 0.98f);
                    border = new Color(0.45f, 0.88f, 1.00f, 0.90f);
                    gloss = new Color(0.76f, 0.95f, 1.00f, 0.18f);
                    break;
                case BladeStyle.CrimsonDanger:
                    top = new Color(0.56f, 0.16f, 0.23f, 0.96f);
                    bottom = new Color(0.32f, 0.08f, 0.13f, 0.98f);
                    border = new Color(1.00f, 0.52f, 0.60f, 0.85f);
                    gloss = new Color(1.00f, 0.82f, 0.85f, 0.14f);
                    break;
                case BladeStyle.AmethystSpecial:
                    top = new Color(0.46f, 0.22f, 0.62f, 0.96f);
                    bottom = new Color(0.24f, 0.10f, 0.38f, 0.98f);
                    border = new Color(0.86f, 0.62f, 1.00f, 0.88f);
                    gloss = new Color(0.95f, 0.85f, 1.00f, 0.18f);
                    break;
                case BladeStyle.EmeraldSuccess:
                    top = new Color(0.14f, 0.54f, 0.38f, 0.96f);
                    bottom = new Color(0.07f, 0.30f, 0.22f, 0.98f);
                    border = new Color(0.46f, 0.96f, 0.72f, 0.88f);
                    gloss = new Color(0.82f, 1.00f, 0.90f, 0.18f);
                    break;
                case BladeStyle.SilverIvory:
                    top = new Color(0.90f, 0.93f, 0.98f, 0.96f);
                    bottom = new Color(0.70f, 0.76f, 0.86f, 0.98f);
                    border = new Color(1.00f, 1.00f, 1.00f, 0.96f);
                    gloss = new Color(1.00f, 1.00f, 1.00f, 0.24f);
                    break;
                default: // ObsidianGlass
                    top = new Color(0.11f, 0.16f, 0.26f, 0.90f);
                    bottom = new Color(0.055f, 0.085f, 0.155f, 0.94f);
                    border = new Color(0.68f, 0.80f, 0.96f, 0.42f);
                    gloss = new Color(0.84f, 0.92f, 1.00f, 0.10f);
                    break;
            }
        }

        /// <summary>
        /// Delicate sacred-geometry astral astrolabe ring (concentric hairlines, dashed inner circle,
        /// 8-point compass ticks, subtle inscribed diamond, soft radial glow) placed behind hero portraits.
        /// </summary>
        public static Sprite GetAstralSigilSprite(Color primary, Color glowColor, int size = 256)
        {
            var key = new Key(13, size, size, primary, glowColor, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[size * size];
            float half = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                float dy = (y + 0.5f - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    if (r > 1f)
                    {
                        px[row + x] = Color.clear;
                        continue;
                    }

                    float angle = Mathf.Atan2(dy, dx);
                    float a = 0f;

                    // Soft radial studio glow
                    float glow = Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f) * 0.32f;

                    // Outer primary ring (r = 0.90)
                    float ring1 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.90f) * half * 0.72f) * 0.65f;
                    // Secondary hairline ring (r = 0.84)
                    float ring2 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.84f) * half * 1.05f) * 0.35f;
                    // Dashed inner astrolabe ring (r = 0.64)
                    float dash = Mathf.Sin(angle * 24f) > 0.15f ? 1f : 0f;
                    float ring3 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.64f) * half * 0.90f) * 0.42f * dash;
                    // Inner delicate ring (r = 0.44)
                    float ring4 = Mathf.Clamp01(1f - Mathf.Abs(r - 0.44f) * half * 1.10f) * 0.25f;

                    // Inscribed rotated diamond (|dx| + |dy| = 0.86)
                    float diam = Mathf.Clamp01(1f - Mathf.Abs((Mathf.Abs(dx) + Mathf.Abs(dy)) - 0.86f) * half * 0.85f) * 0.30f;

                    // 8 cardinal ticks between r=0.84 and r=0.95
                    float sector = Mathf.Abs(Mathf.Sin(angle * 4f));
                    float tick = (r >= 0.83f && r <= 0.96f && sector < 0.032f) ? 0.55f : 0f;

                    a = Mathf.Max(Mathf.Max(ring1, ring2), Mathf.Max(Mathf.Max(ring3, ring4), Mathf.Max(diam, tick)));
                    Color col = Color.Lerp(glowColor, primary, Mathf.Clamp01(a * 1.5f));
                    col.a = Mathf.Clamp01(a * primary.a + glow * glowColor.a);
                    px[row + x] = col;
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Smooth radial studio spotlight / rim glow behind characters or focal headers.
        /// </summary>
        public static Sprite GetRadialGlowSprite(Color centerColor, int size = 128)
        {
            var key = new Key(14, size, size, centerColor, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[size * size];
            float half = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                float dy = (y + 0.5f - half) / half;
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float falloff = Mathf.Pow(Mathf.Clamp01(1f - r), 2.1f);
                    px[row + x] = new Color(centerColor.r, centerColor.g, centerColor.b, centerColor.a * falloff);
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Smooth horizontal gradient scrim (leftColor -> rightColor) for floating editorial text over full-bleed art.
        /// </summary>
        public static Sprite GetHorizontalScrimSprite(Color leftColor, Color rightColor, int width = 128)
        {
            var key = new Key(15, width, 4, leftColor, rightColor, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(width, 4, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[width * 4];
            for (int x = 0; x < width; x++)
            {
                float t = (float)x / (width - 1);
                float smooth = t * t * (3f - 2f * t);
                Color col = Color.Lerp(leftColor, rightColor, smooth);
                for (int y = 0; y < 4; y++) px[y * width + x] = col;
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, width, 4), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Ornamental hairline divider with smooth fade at both ends and a bright center diamond ornament.
        /// </summary>
        public static Sprite GetDiamondDividerSprite(Color lineColor, int width = 256, int height = 16)
        {
            var key = new Key(16, width, height, lineColor, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[width * height];
            float cx = width * 0.5f;
            float cy = height * 0.5f;

            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                float dy = Mathf.Abs(y + 0.5f - cy);
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - cx);
                    float edgeFade = Mathf.Clamp01(1f - (dx / cx));
                    edgeFade = Mathf.Pow(edgeFade, 0.65f);

                    float lineA = dy < 1.0f ? (1f - dy) * 0.65f * edgeFade : 0f;
                    float diamondDist = dx + dy;
                    float diamondA = Mathf.Clamp01(5.0f - diamondDist) * 0.95f;
                    float a = Mathf.Max(lineA, diamondA) * lineColor.a;
                    px[row + x] = new Color(lineColor.r, lineColor.g, lineColor.b, Mathf.Clamp01(a));
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Soft feathered drop shadow sprite (9-slice) placed slightly behind floating cards and modals.
        /// </summary>
        public static Sprite GetSoftShadowSprite(float maxAlpha = 0.55f, int size = 64)
        {
            int alphaByte = Mathf.RoundToInt(Mathf.Clamp01(maxAlpha) * 255f);
            var key = new Key(17, size, size, new Color32(0, 0, 0, (byte)alphaByte), default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[size * size];
            float half = size * 0.5f;
            float inner = size * 0.24f;
            float feather = half - inner;

            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                float py = Mathf.Max(0f, Mathf.Abs(y + 0.5f - half) - inner);
                for (int x = 0; x < size; x++)
                {
                    float pxCoord = Mathf.Max(0f, Mathf.Abs(x + 0.5f - half) - inner);
                    float dist = Mathf.Sqrt(pxCoord * pxCoord + py * py);
                    float t = Mathf.Clamp01(1f - dist / feather);
                    float a = t * t * maxAlpha;
                    px[row + x] = new Color(0.01f, 0.02f, 0.05f, a);
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            float slice = half - 2f;
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(slice, slice, slice, slice));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Crisp circular frame ring (transparent center, anti-aliased metallic border) for framed avatars.
        /// </summary>
        public static Sprite GetAvatarFrameSprite(Color borderColor, int size = 96, int borderPx = 3)
        {
            var key = new Key(18, size, size, borderColor, default, default, borderPx, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[size * size];
            float r = size * 0.5f - 1f;
            float half = size * 0.5f;

            for (int y = 0; y < size; y++)
            {
                int row = y * size;
                float dy = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float outerA = Mathf.Clamp01(r - dist + 0.5f);
                    float innerA = Mathf.Clamp01(dist - (r - borderPx) + 0.5f);
                    float a = outerA * innerA * borderColor.a;
                    px[row + x] = new Color(borderColor.r, borderColor.g, borderColor.b, a);
                }
            }

            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Diagonal glossy light bar for animated shimmer sweep across primary golden CTA buttons.
        /// </summary>
        public static Sprite GetShimmerBandSprite()
        {
            var key = new Key(19, 64, 64, Color.white, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[64 * 64];
            for (int y = 0; y < 64; y++)
            {
                int row = y * 64;
                float ty = (float)y / 63f;
                for (int x = 0; x < 64; x++)
                {
                    float tx = (float)x / 63f;
                    float d = Mathf.Abs((tx - 0.5f) - (ty - 0.5f) * 0.45f);
                    float a = Mathf.Exp(-Mathf.Pow(d / 0.16f, 2f)) * 0.42f;
                    px[row + x] = new Color(1f, 0.98f, 0.90f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Sculpted beveled obsidian gauge track (9-slice) for HP, Energy, Pity, and Progress bars.
        /// </summary>
        public static Sprite GetGaugeTrackSprite(Color border)
        {
            var key = new Key(20, 64, 24, border, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 64, h = 24;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            float r = 4f;
            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                Color bg = Color.Lerp(new Color(0.02f, 0.03f, 0.06f, 0.94f), new Color(0.05f, 0.08f, 0.14f, 0.94f), t);
                float py = Mathf.Abs((y + 0.5f) - h * 0.5f) - (h * 0.5f - r);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float pxC = Mathf.Abs((x + 0.5f) - w * 0.5f) - (w * 0.5f - r);
                    float sdf = Mathf.Sqrt(Mathf.Max(pxC, 0f) * Mathf.Max(pxC, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f))
                        + Mathf.Min(Mathf.Max(pxC, py), 0f) - r;
                    float alpha = Mathf.Clamp01(0.5f - sdf);
                    if (alpha <= 0.001f) { px[row + x] = Color.clear; continue; }
                    Color col = bg;
                    if (sdf > -1.35f) col = Color.Lerp(col, border, border.a);
                    else if (y == h - 2) col = Color.Lerp(col, new Color(0f, 0f, 0f, 1f), 0.35f);
                    col.a *= alpha;
                    px[row + x] = col;
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(8, 6, 8, 6));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Luminous specular gradient fill bar (white-based so Image.color tints cleanly to cyan, crimson, or gold).
        /// </summary>
        public static Sprite GetGaugeFillSprite()
        {
            var key = new Key(21, 64, 24, Color.white, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 64, h = 24;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float t = (float)y / (h - 1);
                float lum = Mathf.Lerp(0.72f, 1.0f, t);
                if (t > 0.72f) lum = Mathf.Lerp(lum, 1.18f, (t - 0.72f) / 0.28f);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float stripe = ((x + y) % 12 < 2) ? 0.05f : 0f;
                    float v = Mathf.Clamp01(lum + stripe);
                    px[row + x] = new Color(v, v, v, 1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(4, 4, 4, 4));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Architectural angled graphic ribbon slash for Gacha & Story editorial posters.
        /// </summary>
        public static Sprite GetDiagonalBannerSlashSprite(Color primary, Color accentEdge)
        {
            var key = new Key(22, 256, 128, primary, accentEdge, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 256, h = 128;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ty = (float)y / (h - 1);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float tx = (float)x / (w - 1);
                    // Diagonal parallelogram spanning center
                    float band = tx - ty * 0.28f;
                    float fade = Mathf.Clamp01(1f - Mathf.Abs(band - 0.50f) / 0.34f);
                    float a = Mathf.SmoothStep(0f, 1f, fade) * primary.a;
                    Color col = primary;
                    // Thin razor highlight lines along edges of the slash
                    float edge1 = Mathf.Abs(band - 0.22f);
                    float edge2 = Mathf.Abs(band - 0.78f);
                    if (edge1 < 0.008f || edge2 < 0.006f)
                    {
                        col = accentEdge;
                        a = Mathf.Max(a, accentEdge.a * (1f - Mathf.Min(edge1, edge2) / 0.008f));
                    }
                    px[row + x] = new Color(col.r, col.g, col.b, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Ultra-minimal soft-rounded frosted glass dock for unoccupied battle deployment slots (zero dashed rectangle wireframes).
        /// </summary>
        public static Sprite GetStandbySocketSprite()
        {
            return GetSoftRoundedPanelSprite(
                new Color(0.06f, 0.10f, 0.19f, 0.44f),
                new Color(0.03f, 0.05f, 0.11f, 0.56f),
                new Color(0.52f, 0.72f, 0.94f, 0.24f),
                20, 128, 1.3f);
        }

        /// <summary>
        /// Soft elliptical contact shadow placed directly under battle units & castles to ground them on the stone plaza.
        /// </summary>
        public static Sprite GetGroundShadowSprite()
        {
            var key = new Key(24, 64, 32, default, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 64, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = ((y + 0.5f) / h - 0.5f) * 2f;
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((x + 0.5f) / w - 0.5f) * 2f;
                    float r2 = nx * nx + ny * ny;
                    float a = r2 < 1f ? Mathf.Pow(1f - r2, 1.8f) * 0.52f : 0f;
                    px[row + x] = new Color(0.01f, 0.02f, 0.05f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Sharp glowing crescent sword-slash arc for melee attack feedback (white-based for color tinting).
        /// </summary>
        public static Sprite GetSlashArcSprite()
        {
            var key = new Key(25, 64, 64, default, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = ((y + 0.5f) / s - 0.5f) * 2f;
                int row = y * s;
                for (int x = 0; x < s; x++)
                {
                    float nx = ((x + 0.5f) / s - 0.5f) * 2f;
                    float dOuter = Mathf.Sqrt((nx + 0.25f) * (nx + 0.25f) + ny * ny);
                    float dInner = Mathf.Sqrt((nx + 0.55f) * (nx + 0.55f) + ny * ny);
                    float outerMask = Mathf.Clamp01((0.92f - dOuter) * 7f);
                    float innerMask = Mathf.Clamp01((dInner - 0.86f) * 7f);
                    float rightMask = Mathf.Clamp01((nx + 0.15f) * 3.5f);
                    float a = outerMask * innerMask * rightMask;
                    float core = Mathf.Clamp01(a * 1.4f);
                    px[row + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(core));
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Luminous energy comet projectile with tapered glowing tail (white-based for ally/enemy tinting).
        /// </summary>
        public static Sprite GetProjectileBoltSprite()
        {
            var key = new Key(26, 64, 24, default, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 64, h = 24;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = Mathf.Abs(((y + 0.5f) / h - 0.5f) * 2f);
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    float tx = (x + 0.5f) / w; // 0 = tail, 1 = tip
                    float widthAtX = tx < 0.78f ? Mathf.Lerp(0.15f, 0.82f, tx / 0.78f) : Mathf.Lerp(0.82f, 0f, (tx - 0.78f) / 0.22f);
                    float radial = widthAtX > 0.01f ? Mathf.Clamp01(1f - ny / widthAtX) : 0f;
                    float a = Mathf.Pow(radial, 1.4f) * Mathf.Clamp01(tx * 2.2f);
                    px[row + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Dynamic horizontal anime action speedlines for dramatic Skill Cut-In banners.
        /// </summary>
        public static Sprite GetSpeedlinesSprite()
        {
            var key = new Key(27, 256, 64, default, default, default, 0, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            const int w = 256, h = 64;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                // Deterministic pseudo-random streak bands per horizontal scanline
                uint hash = (uint)(y * 2654435761u);
                float streakStrength = ((hash >> 24) & 0xFF) / 255f;
                bool activeLine = streakStrength > 0.62f;
                float phase = ((hash >> 12) & 0xFF) / 255f;
                for (int x = 0; x < w; x++)
                {
                    if (!activeLine) { px[row + x] = Color.clear; continue; }
                    float tx = (float)x / (w - 1);
                    float wave = Mathf.Sin((tx * 3.5f + phase) * Mathf.PI);
                    float a = Mathf.Max(0f, wave) * (streakStrength - 0.55f) * 0.65f;
                    px[row + x] = new Color(1f, 0.94f, 0.72f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Anti-aliased SDF stadium/capsule pill sprite (true semicircular caps + glass upper sheen + 9-slice ready).
        /// </summary>
        public static Sprite GetSmoothPillSprite(Color top, Color bot, Color border, int height = 48, int width = 200, float borderPx = 1.8f)
        {
            height = Mathf.Max(10, height);
            width = Mathf.Max(height + 4, width);
            int borderTenths = Mathf.Max(0, Mathf.RoundToInt(borderPx * 10f));
            borderPx = borderTenths * 0.1f;
            var key = new Key(28, width, height, top, bot, border, borderTenths, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[width * height];

            float cx = (width - 1) * 0.5f;
            float cy = (height - 1) * 0.5f;
            float r = height * 0.5f - 1.5f;
            float halfStraight = Mathf.Max(0f, width * 0.5f - height * 0.5f);

            for (int y = 0; y < height; y++)
            {
                float ty = (float)y / Mathf.Max(1, height - 1);
                Color grad = Color.Lerp(bot, top, ty);
                float sheen = ty > 0.52f ? (ty - 0.52f) * 0.22f : 0f;
                Color body = new Color(
                    Mathf.Clamp01(grad.r + sheen),
                    Mathf.Clamp01(grad.g + sheen),
                    Mathf.Clamp01(grad.b + sheen),
                    grad.a);

                float dy = y - cy;
                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Abs(x - cx) - halfStraight);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    float edgeAlpha = Mathf.Clamp01(0.5f - dist);
                    if (edgeAlpha <= 0.001f)
                    {
                        pixels[y * width + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float bMix = Mathf.Clamp01((dist + borderPx) / Mathf.Max(0.5f, borderPx * 0.85f));
                    Color c = Color.Lerp(body, border, bMix * border.a);
                    c.a = Mathf.Lerp(body.a, Mathf.Max(body.a, border.a), bMix) * edgeAlpha;
                    pixels[y * width + x] = (Color32)c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            float cap = Mathf.Floor(height * 0.5f);
            float vBorder = Mathf.Min(4f, Mathf.Floor(height * 0.25f));
            var sp = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(cap, vBorder, cap, vBorder));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Anti-aliased SDF soft large-radius frosted glass surface (zero sharp corners, zero brackets).
        /// </summary>
        public static Sprite GetSoftRoundedPanelSprite(Color top, Color bot, Color border, int radius = 24, int size = 128, float borderPx = 1.6f)
        {
            size = Mathf.Max(64, size);
            radius = Mathf.Clamp(radius, 8, size / 3);
            int borderTenths = Mathf.Max(0, Mathf.RoundToInt(borderPx * 10f));
            borderPx = borderTenths * 0.1f;
            var key = new Key(29, size, size, top, bot, border, radius, borderTenths);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            float half = size * 0.5f;
            float r = radius;
            for (int y = 0; y < size; y++)
            {
                float ty = (float)y / (size - 1);
                Color grad = Color.Lerp(bot, top, ty);
                float sheen = ty > 0.72f ? (ty - 0.72f) * 0.16f : 0f;
                Color body = new Color(
                    Mathf.Clamp01(grad.r + sheen),
                    Mathf.Clamp01(grad.g + sheen),
                    Mathf.Clamp01(grad.b + sheen),
                    grad.a);

                float py = Mathf.Abs((y + 0.5f) - half) - (half - r - 1f);
                for (int x = 0; x < size; x++)
                {
                    float pxCoord = Mathf.Abs((x + 0.5f) - half) - (half - r - 1f);
                    float outDist = Mathf.Sqrt(Mathf.Max(pxCoord, 0f) * Mathf.Max(pxCoord, 0f) + Mathf.Max(py, 0f) * Mathf.Max(py, 0f));
                    float inDist = Mathf.Min(Mathf.Max(pxCoord, py), 0f);
                    float dist = outDist + inDist - r;
                    float edgeAlpha = Mathf.Clamp01(0.5f - dist);
                    if (edgeAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float bMix = Mathf.Clamp01((dist + borderPx) / Mathf.Max(0.5f, borderPx * 0.85f));
                    Color c = Color.Lerp(body, border, bMix * border.a);
                    c.a = Mathf.Lerp(body.a, Mathf.Max(body.a, border.a), bMix) * edgeAlpha;
                    pixels[y * size + x] = (Color32)c;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            float slice = Mathf.Min(radius + 4f, size * 0.42f);
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(slice, slice, slice, slice));
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Anti-aliased SDF 3D convex metallic circular medallion (specular crescent gloss + engraved inner ring + AA outer rim).
        /// </summary>
        public static Sprite GetCircleMedallionSprite(Color centerCol, Color edgeCol, Color outerRim, Color innerRing, int size = 256)
        {
            size = Mathf.Max(32, size);
            Color32 ir32 = (Color32)innerRing;
            int packedInner = ir32.r | (ir32.g << 8) | (ir32.b << 16) | (ir32.a << 24);
            var key = new Key(30, size, size, centerCol, edgeCol, outerRim, packedInner, 0);
            if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            var pixels = new Color32[size * size];

            float c = (size - 1) * 0.5f;
            float R = size * 0.5f - 2f;
            for (int y = 0; y < size; y++)
            {
                float ny = (y - c) / R;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - c) / R;
                    float rNorm = Mathf.Sqrt(nx * nx + ny * ny);
                    float edgeAlpha = Mathf.Clamp01((1f - rNorm) * R * 0.85f);
                    if (edgeAlpha <= 0.001f)
                    {
                        pixels[y * size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    float ldx = nx + 0.20f;
                    float ldy = ny - 0.28f;
                    float lightT = Mathf.Clamp01(Mathf.Sqrt(ldx * ldx + ldy * ldy) * 0.72f);
                    Color col = Color.Lerp(centerCol, edgeCol, lightT);

                    if (rNorm < 0.84f && ny > 0.14f)
                    {
                        float gloss = Mathf.Clamp01((ny - 0.14f) * 1.15f) * Mathf.Clamp01((0.84f - rNorm) * 4f) * 0.22f;
                        col.r = Mathf.Clamp01(col.r + gloss);
                        col.g = Mathf.Clamp01(col.g + gloss);
                        col.b = Mathf.Clamp01(col.b + gloss);
                    }

                    float innerDist = Mathf.Abs(rNorm - 0.855f);
                    float innerMask = Mathf.Clamp01(1f - innerDist / 0.015f) * innerRing.a;
                    col = Color.Lerp(col, new Color(innerRing.r, innerRing.g, innerRing.b, col.a), innerMask);

                    float rimMask = Mathf.Clamp01((rNorm - 0.935f) / 0.032f);
                    col = Color.Lerp(col, outerRim, rimMask * outerRim.a);
                    col.a = Mathf.Lerp(col.a, Mathf.Max(col.a, outerRim.a), rimMask) * edgeAlpha;

                    pixels[y * size + x] = (Color32)col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            Cache[key] = sp;
            return sp;
        }

        /// <summary>
        /// Smoothly feathers opaque pixels that touch the left/right canvas boundary of a portrait sprite
        /// so cropped hair/clothing dissolves softly instead of showing a hard vertical cut edge.
        /// Returns the original sprite untouched if its left/right edges are already transparent.
        /// </summary>
        public static Sprite FeatherCroppedEdges(Sprite source, int featherPx = 0, bool featherBottom = false)
        {
            if (source == null || source.texture == null || !source.texture.isReadable) return source;
            var srcTex = source.texture;
            int w = srcTex.width;
            int h = srcTex.height;
            if (Mathf.RoundToInt(source.rect.width) != w || Mathf.RoundToInt(source.rect.height) != h) return source;
            int resolvedFeather = featherPx <= 0
                ? Mathf.Clamp(Mathf.RoundToInt(w * 0.055f), 24, 96)
                : Mathf.Clamp(featherPx, 4, 96);
            int bottomFeather = Mathf.Clamp(Mathf.RoundToInt(h * 0.11f), 24, 180);
            if (w <= resolvedFeather * 2 || h <= bottomFeather) return source;

            var fKey = (srcTex, resolvedFeather, featherBottom);
            if (FeatheredCache.TryGetValue(fKey, out var cached))
            {
                if (ReferenceEquals(cached, null)) return source;
                if (cached != null) return cached;
            }

            Color32[] pixels = srcTex.GetPixels32();
            bool hasLeftOpaque = false;
            bool hasRightOpaque = false;
            for (int y = 0; y < h; y++)
            {
                if (pixels[y * w].a > 12) hasLeftOpaque = true;
                if (pixels[y * w + (w - 1)].a > 12) hasRightOpaque = true;
                if (hasLeftOpaque && hasRightOpaque) break;
            }
            bool hasBottomOpaque = false;
            if (featherBottom)
            {
                for (int x = 0; x < w; x++)
                {
                    if (pixels[x].a > 12) { hasBottomOpaque = true; break; }
                }
            }
            if (!hasLeftOpaque && !hasRightOpaque && !hasBottomOpaque)
            {
                FeatheredCache[fKey] = null;
                return source;
            }

            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                if (hasLeftOpaque)
                {
                    for (int x = 0; x < resolvedFeather; x++)
                    {
                        float t = (x + 0.5f) / resolvedFeather;
                        float s = t * t * (3f - 2f * t);
                        Color32 p = pixels[row + x];
                        p.a = (byte)Mathf.RoundToInt(p.a * s);
                        pixels[row + x] = p;
                    }
                }
                if (hasRightOpaque)
                {
                    for (int x = 0; x < resolvedFeather; x++)
                    {
                        float t = (x + 0.5f) / resolvedFeather;
                        float s = t * t * (3f - 2f * t);
                        int idx = row + (w - 1 - x);
                        Color32 p = pixels[idx];
                        p.a = (byte)Mathf.RoundToInt(p.a * s);
                        pixels[idx] = p;
                    }
                }
                if (hasBottomOpaque && y < bottomFeather)
                {
                    float tb = (y + 0.5f) / bottomFeather;
                    float sb = tb * tb * (3f - 2f * tb);
                    for (int x = 0; x < w; x++)
                    {
                        Color32 p = pixels[row + x];
                        if (p.a > 0)
                        {
                            p.a = (byte)Mathf.RoundToInt(p.a * sb);
                            pixels[row + x] = p;
                        }
                    }
                }
            }

            var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            outTex.wrapMode = TextureWrapMode.Clamp;
            outTex.filterMode = srcTex.filterMode;
            outTex.SetPixels32(pixels);
            outTex.Apply();
            Vector2 pivotNorm = new Vector2(source.pivot.x / w, source.pivot.y / h);
            var sp = Sprite.Create(outTex, new Rect(0, 0, w, h), pivotNorm, source.pixelsPerUnit);
            FeatheredCache[fKey] = sp;
            return sp;
        }
    }
}
