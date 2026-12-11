using System;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// Reusable Tier-1 editorial UI building blocks shared across all 12 screens.
    /// Eliminates duplicated styling boilerplate while preserving all test-contract node paths.
    /// </summary>
    public static class UiComponents
    {
        public static void StyleEditorialCard(Image img, bool goldAccent = false, float alphaBoost = 1f)
        {
            if (img == null) return;
            Color top = UiTheme.ObsidianLight;
            Color bot = UiTheme.ObsidianDeep;
            top.a = Mathf.Clamp01(top.a * alphaBoost);
            bot.a = Mathf.Clamp01(bot.a * alphaBoost);
            Color border = goldAccent ? UiTheme.GoldHairline : UiTheme.HairlineSubtle;
            Color bracket = goldAccent ? UiTheme.ChampagneGold : new Color(0.45f, 0.84f, 1f, 0.72f);
            img.sprite = UiTheme.GetEditorialCardSprite(top, bot, border, bracket);
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void StyleChamferedCard(Image img, Color? borderOverride = null, int chamfer = 12, bool cutAllFour = false, float alphaBoost = 1f)
        {
            if (img == null) return;
            Color top = UiTheme.ObsidianLight;
            Color bot = UiTheme.ObsidianDeep;
            top.a = Mathf.Clamp01(top.a * alphaBoost);
            bot.a = Mathf.Clamp01(bot.a * alphaBoost);
            Color border = borderOverride ?? UiTheme.HairlineSubtle;
            if (cutAllFour)
            {
                // Pill-like badges / resource chips -> silky full-rounded capsule
                int h = Mathf.Clamp(chamfer * 4 + 8, 28, 52);
                img.sprite = UiTheme.GetSmoothPillSprite(top, bot, border, h, Math.Max(160, h * 3), 1.7f);
            }
            else
            {
                // Cards / panels -> silky large-radius rounded frosted glass (zero sharp chamfer boxes)
                int r = Mathf.Clamp(chamfer * 2, 14, 28);
                img.sprite = UiTheme.GetSoftRoundedPanelSprite(top, bot, border, r, 128, 1.6f);
            }
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void StylePill(Image img, Color top, Color bot, Color border, int height = 44, int width = 180, float borderPx = 1.8f)
        {
            if (img == null) return;
            img.sprite = UiTheme.GetSmoothPillSprite(top, bot, border, height, width, borderPx);
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void StylePillButton(Button btn, Color top, Color bot, Color border, int height = 44, int width = 180, float borderPx = 1.8f, bool playClickSe = true)
        {
            if (btn == null) return;
            StylePill(btn.GetComponent<Image>(), top, bot, border, height, width, borderPx);
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.08f, 1.08f, 1.12f, 1f);
            cb.pressedColor = new Color(0.84f, 0.86f, 0.90f, 1f);
            cb.selectedColor = new Color(1.04f, 1.04f, 1.08f, 1f);
            cb.disabledColor = new Color(0.50f, 0.54f, 0.62f, 0.62f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            var fx = btn.GetComponent<UiButtonFx>() ?? btn.gameObject.AddComponent<UiButtonFx>();
            fx.PlayClickSe = playClickSe;
        }

        public static void StyleSoftPanel(Image img, Color? borderOverride = null, int radius = 24, float alphaBoost = 1f)
        {
            if (img == null) return;
            Color top = UiTheme.ObsidianLight;
            Color bot = UiTheme.ObsidianDeep;
            top.a = Mathf.Clamp01(top.a * alphaBoost);
            bot.a = Mathf.Clamp01(bot.a * alphaBoost);
            img.sprite = UiTheme.GetSoftRoundedPanelSprite(top, bot, borderOverride ?? UiTheme.HairlineSubtle, radius, 128, 1.6f);
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static void StyleCircleMedallion(Image img, Color centerCol, Color edgeCol, Color outerRim, Color innerRing, int size = 192)
        {
            if (img == null) return;
            img.sprite = UiTheme.GetCircleMedallionSprite(centerCol, edgeCol, outerRim, innerRing, size);
            img.type = Image.Type.Simple;
            img.preserveAspect = true;
            img.color = Color.white;
        }

        public static void StyleBlade(Button btn, UiTheme.BladeStyle style, int chamfer = 12, bool addShimmer = false, bool playClickSe = true)
        {
            if (btn == null) return;
            Image img = btn.GetComponent<Image>();
            if (img != null)
            {
                StyleBladeImage(img, style, chamfer);
            }
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.08f, 1.08f, 1.12f, 1f);
            cb.pressedColor = new Color(0.84f, 0.86f, 0.90f, 1f);
            cb.selectedColor = new Color(1.04f, 1.04f, 1.08f, 1f);
            cb.disabledColor = new Color(0.50f, 0.54f, 0.62f, 0.62f);
            cb.fadeDuration = 0.08f;
            btn.colors = cb;

            var fx = btn.GetComponent<UiButtonFx>() ?? btn.gameObject.AddComponent<UiButtonFx>();
            fx.PlayClickSe = playClickSe;

            if (addShimmer && btn.transform.Find("ShimmerSweep") == null)
            {
                var mask = btn.GetComponent<RectMask2D>() ?? btn.gameObject.AddComponent<RectMask2D>();
                mask.padding = new Vector4(22f, 2f, 22f, 2f);
                GameObject shGo = ProceduralUiKit.CreateUiObject("ShimmerSweep", btn.transform);
                ProceduralUiKit.ApplyStretch(shGo.GetComponent<RectTransform>(), new Vector2(-0.45f, 0f), new Vector2(-0.05f, 1f));
                Image shImg = shGo.AddComponent<Image>();
                shImg.sprite = UiTheme.GetShimmerBandSprite();
                shImg.raycastTarget = false;
                shGo.AddComponent<UiShimmerSweep>();
            }
        }

        public static void StyleBladeImage(Image img, UiTheme.BladeStyle style, int chamfer = 12)
        {
            if (img == null) return;
            img.sprite = UiTheme.GetBladeSprite(style, chamfer);
            img.type = Image.Type.Sliced;
            img.color = Color.white;
        }

        public static Image AddSoftDropShadow(Transform parent, string name = "DropShadow", float pad = 16f, float alpha = 0.52f)
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            go.transform.SetAsFirstSibling();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-pad, -pad - 4f);
            rt.offsetMax = new Vector2(pad, pad - 4f);
            Image img = go.AddComponent<Image>();
            img.sprite = UiTheme.GetSoftShadowSprite(alpha);
            img.type = Image.Type.Sliced;
            img.raycastTarget = false;
            return img;
        }

        public static Image AddDiamondDivider(Transform parent, Vector2 anchorMin, Vector2 anchorMax, Color? color = null, string name = "DiamondDivider")
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(go.GetComponent<RectTransform>(), anchorMin, anchorMax);
            Image img = go.AddComponent<Image>();
            img.sprite = UiTheme.GetDiamondDividerSprite(color ?? UiTheme.ChampagneGold);
            img.raycastTarget = false;
            return img;
        }

        public static Image AddHorizontalScrim(Transform parent, Vector2 anchorMin, Vector2 anchorMax, Color left, Color right, string name = "HScrim")
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(go.GetComponent<RectTransform>(), anchorMin, anchorMax);
            Image img = go.AddComponent<Image>();
            img.sprite = UiTheme.GetHorizontalScrimSprite(left, right);
            img.raycastTarget = false;
            return img;
        }

        public static Image AddVerticalScrim(Transform parent, Vector2 anchorMin, Vector2 anchorMax, Color top, Color bottom, string name = "VScrim")
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(go.GetComponent<RectTransform>(), anchorMin, anchorMax);
            Image img = go.AddComponent<Image>();
            img.sprite = ProceduralUiKit.GetGradientSprite(32, 128, top, bottom);
            img.raycastTarget = false;
            return img;
        }

        /// <summary>
        /// Places a radial studio spotlight + slowly rotating Astral Sigil behind a hero character.
        /// </summary>
        public static void AddHeroAstralBackdrop(Transform parent, Vector2 centerAnchor, float sigilSize, Color? sigilColor = null, Color? glowColor = null)
        {
            Color sCol = sigilColor ?? new Color(0.95f, 0.82f, 0.48f, 0.48f);
            Color gCol = glowColor ?? new Color(0.28f, 0.56f, 0.96f, 0.36f);

            GameObject glowGo = ProceduralUiKit.CreateUiObject("StudioSpotlight", parent);
            RectTransform glowRt = glowGo.GetComponent<RectTransform>();
            glowRt.anchorMin = glowRt.anchorMax = centerAnchor;
            glowRt.pivot = new Vector2(0.5f, 0.5f);
            glowRt.sizeDelta = new Vector2(sigilSize * 1.45f, sigilSize * 1.45f);
            Image glowImg = glowGo.AddComponent<Image>();
            glowImg.sprite = UiTheme.GetRadialGlowSprite(gCol);
            glowImg.raycastTarget = false;

            GameObject sigilGo = ProceduralUiKit.CreateUiObject("AstralSigil", parent);
            RectTransform sigilRt = sigilGo.GetComponent<RectTransform>();
            sigilRt.anchorMin = sigilRt.anchorMax = centerAnchor;
            sigilRt.pivot = new Vector2(0.5f, 0.5f);
            sigilRt.sizeDelta = new Vector2(sigilSize, sigilSize);
            Image sigilImg = sigilGo.AddComponent<Image>();
            sigilImg.sprite = UiTheme.GetAstralSigilSprite(sCol, gCol);
            sigilImg.raycastTarget = false;
            sigilGo.AddComponent<UiAmbientSpinner>();
        }

        public static void AddLeftAccentStrip(Transform parent, Color color, float width = 4f, float vPad = 8f)
        {
            GameObject stripGo = ProceduralUiKit.CreateUiObject("AccentStrip", parent);
            RectTransform rt = stripGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.offsetMin = new Vector2(4f, vPad);
            rt.offsetMax = new Vector2(4f + width, -vPad);
            Image img = stripGo.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        /// <summary>
        /// Seamless zero-edge feathered atmospheric sky mist header (no hard rectangular band or cut hairline).
        /// </summary>
        public static void StyleTopNavBar(GameObject barGo)
        {
            if (barGo == null) return;
            Image img = barGo.GetComponent<Image>() ?? barGo.AddComponent<Image>();
            img.sprite = ProceduralUiKit.GetGradientSprite(32, 128,
                new Color(0.025f, 0.045f, 0.110f, 0.74f),
                new Color(0.025f, 0.045f, 0.110f, 0.00f));
            img.color = Color.white;
            img.raycastTarget = false;
        }
    }
}
