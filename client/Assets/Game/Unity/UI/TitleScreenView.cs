#if UNITY_2021_1_OR_NEWER
using System;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 遊戲標題啟動畫面 (design/14_ui_screens.md §1、Task M3-2)。
    /// 包含主視覺標題、版本號，以及進入遊戲、系統設定與結束遊戲。
    /// 整合首次啟動 DLC 年齡確認閘門檢查。
    /// </summary>
    public sealed class TitleScreenView : UnityScreenBase
    {
        private Image _bgImage;
        private Text _titleText;
        private Text _versionText;

        private Button _btnStart;
        private Button _btnSettings;
        private Button _btnExit;

        private SettingsModalView _settingsModal;

        public Button BtnStart => _btnStart;
        public Button BtnSettings => _btnSettings;
        public Button BtnExit => _btnExit;

        public override string ScreenId => "TitleScreenUI";
        public override Selectable DefaultFocus => _btnStart;

        public void Initialize(SettingsModalView settingsModal = null)
        {
            _settingsModal = settingsModal;
            EnsureUIHierarchy();
        }

        private void Awake()
        {
            EnsureUIHierarchy();
        }

        public void EnsureUIHierarchy()
        {
            if (_bgImage != null) return;

            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;
                gameObject.AddComponent<GraphicRaycaster>();
            }
            _canvas = canvas;

            RectTransform root = GetComponent<RectTransform>();
            if (root == null) root = gameObject.AddComponent<RectTransform>();
            ProceduralUiKit.StretchFull(root);

            // 1. 背景層 (全滿版主視覺 + 左側電影漸層暗幕，完整展現天空聖殿)
            GameObject bgGo = ProceduralUiKit.CreateUiObject("Background", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            _bgImage = bgGo.AddComponent<Image>();
            Sprite titleBg = GameServices.Assets != null
                ? GameServices.Assets.LoadSprite("ui/bg/title")
                : AssetService.ResolveStreamingSprite("ui_bg_title", new[] { "Backgrounds/title_bg.png" }, new Vector2(0.5f, 0.5f), "[TitleScreenView]");
            if (titleBg != null && (GameServices.Assets == null || titleBg != GameServices.Assets.Placeholder))
            {
                _bgImage.sprite = titleBg;
                _bgImage.color = Color.white;
                _bgImage.preserveAspect = false;

                UiComponents.AddHorizontalScrim(bgGo.transform, new Vector2(0f, 0f), new Vector2(0.58f, 1f),
                    new Color(0.02f, 0.035f, 0.075f, 0.86f), new Color(0.02f, 0.035f, 0.075f, 0f), "LeftEditorialScrim");
                UiComponents.AddVerticalScrim(bgGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.24f),
                    new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.72f), "BottomVignette");
            }
            else
            {
                _bgImage.color = new Color(0.04f, 0.05f, 0.10f, 1f);
            }

            // 1.5 右側主視覺看板英雄與旋轉星象法陣（移除局部 x=0.62 垂直暗帶，並對邊緣裁切髮絲做平滑羽化）
            UiAmbientParticles.Attach(bgGo.transform,
                new Color(1f, 0.90f, 0.56f, 0.62f),
                new Color(0.45f, 0.85f, 1f, 0.48f), 16);
            UiComponents.AddHeroAstralBackdrop(transform, new Vector2(0.74f, 0.50f), 640f,
                new Color(0.98f, 0.86f, 0.52f, 0.44f), new Color(0.32f, 0.64f, 1f, 0.28f));
            Sprite heroSp = AssetService.ResolveStreamingSprite(
                "title_hero_elysia",
                new[] { "Portraits/char04_elysia_s1.png", "Portraits/char04_elysia.png", "Portraits/char18_sakura.png" },
                new Vector2(0.5f, 0f),
                "[TitleScreenView]");
            if (heroSp != null)
            {
                GameObject heroGo = ProceduralUiKit.CreateUiObject("TitleHeroPortrait", transform);
                ProceduralUiKit.ApplyStretch(heroGo.GetComponent<RectTransform>(), new Vector2(0.49f, 0.00f), new Vector2(0.99f, 1.00f));
                Image heroImg = heroGo.AddComponent<Image>();
                heroImg.sprite = UiTheme.FeatherCroppedEdges(heroSp);
                heroImg.preserveAspect = true;
                heroImg.color = Color.white;
                heroImg.raycastTarget = false;
                heroGo.AddComponent<UiHeroBreather>();
            }

            // 2. 左側雜誌級標題排版（無笨重黑框，香檳金菱形徽飾）
            GameObject eyebrowGo = ProceduralUiKit.CreateUiObject("TitleEyebrow", transform);
            ProceduralUiKit.ApplyStretch(eyebrowGo.GetComponent<RectTransform>(), new Vector2(0.055f, 0.87f), new Vector2(0.52f, 0.92f));
            Text eyebrow = eyebrowGo.AddComponent<Text>();
            eyebrow.font = ProceduralUiKit.GetDefaultFont();
            eyebrow.fontSize = 15;
            eyebrow.fontStyle = FontStyle.Bold;
            eyebrow.alignment = TextAnchor.MiddleLeft;
            eyebrow.color = UiTheme.ChampagneGold;
            eyebrow.SetUiText("TACTICAL VALKYRIE COMMAND // CHAPTER I");
            ProceduralUiKit.AddTextShadow(eyebrow, 0.92f);

            GameObject titleGo = ProceduralUiKit.CreateUiObject("TitleText", transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0.055f, 0.65f), new Vector2(0.50f, 0.87f));
            _titleText = titleGo.AddComponent<Text>();
            _titleText.font = ProceduralUiKit.GetDefaultFont();
            _titleText.fontSize = 56;
            _titleText.fontStyle = FontStyle.Bold;
            _titleText.lineSpacing = 1.18f;
            _titleText.alignment = TextAnchor.MiddleLeft;
            _titleText.color = UiTheme.GoldBright;
            _titleText.SetUiText("loc:ui.title.name");
            ProceduralUiKit.AddTextShadow(_titleText, 0.95f);

            UiComponents.AddDiamondDivider(transform, new Vector2(0.055f, 0.625f), new Vector2(0.42f, 0.645f), UiTheme.ChampagneGold, "TitleAccentLine");

            // 3. 版本號（低調電影級左下角淡字，移除多餘膠囊外框）
            GameObject verGo = ProceduralUiKit.CreateUiObject("VersionText", transform);
            ProceduralUiKit.ApplyStretch(verGo.GetComponent<RectTransform>(), new Vector2(0.055f, 0.032f), new Vector2(0.28f, 0.068f));
            _versionText = verGo.AddComponent<Text>();
            _versionText.font = ProceduralUiKit.GetDefaultFont();
            _versionText.fontSize = 14;
            _versionText.fontStyle = FontStyle.Normal;
            _versionText.alignment = TextAnchor.MiddleLeft;
            _versionText.color = new Color(0.88f, 0.90f, 0.96f, 0.68f);
            _versionText.SetLocalized("ui.title.version", Application.version);
            ProceduralUiKit.AddTextShadow(_versionText, 0.75f);

            // 4. 克制電影級主選單：單一帝金儀式主按鈕＋無框浮動文字導覽（徹底去除多餘厚重色塊膠囊）
            GameObject menuGo = ProceduralUiKit.CreateUiObject("MenuContainer", transform);
            ProceduralUiKit.ApplyStretch(menuGo.GetComponent<RectTransform>(), new Vector2(0.055f, 0.145f), new Vector2(0.325f, 0.535f));

            GameObject startGlowGo = ProceduralUiKit.CreateUiObject("StartBloom", menuGo.transform);
            ProceduralUiKit.ApplyStretch(startGlowGo.GetComponent<RectTransform>(), new Vector2(-0.10f, 0.66f), new Vector2(1.10f, 1.04f));
            Image startGlowImg = startGlowGo.AddComponent<Image>();
            startGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.40f, 0.42f));
            startGlowImg.raycastTarget = false;

            _btnStart = CreatePrimaryStartButton(menuGo.transform, "BtnStart", "loc:ui.title.start", 0.74f, 0.94f, OnClickStart);
            _btnSettings = CreateEditorialLinkButton(menuGo.transform, "BtnSettings", "loc:ui.title.settings", 0.50f, 0.64f, OnClickSettings, UiTheme.IvoryText, UiTheme.GoldHairline);
            _btnExit = CreateEditorialLinkButton(menuGo.transform, "BtnExit", "loc:ui.title.exit", 0.31f, 0.45f, OnClickExit, new Color(0.95f, 0.76f, 0.78f, 0.88f), new Color(0.92f, 0.48f, 0.52f, 0.45f));
        }

        private Button CreatePrimaryStartButton(Transform parent, string name, string label, float yMin, float yMax, Action onClick)
        {
            GameObject bGo = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(bGo.GetComponent<RectTransform>(), new Vector2(0f, yMin), new Vector2(0.86f, yMax));

            bGo.AddComponent<Image>();
            Button btn = bGo.AddComponent<Button>();
            UiComponents.StyleBlade(btn, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true, playClickSe: false);
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            GameObject lblGo = ProceduralUiKit.CreateUiObject("Text", bGo.transform);
            ProceduralUiKit.ApplyStretch(lblGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 24f, 0f, 24f, 0f);
            Text txt = lblGo.AddComponent<Text>();
            txt.font = ProceduralUiKit.GetDefaultFont();
            txt.fontSize = 25;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = new Color(0.14f, 0.07f, 0.02f, 1f);
            txt.SetUiText(label);
            var sh = lblGo.AddComponent<Shadow>();
            sh.effectColor = new Color(1f, 0.96f, 0.78f, 0.45f);
            sh.effectDistance = new Vector2(0f, -1f);
            return btn;
        }

        private Button CreateEditorialLinkButton(Transform parent, string name, string label, float yMin, float yMax, Action onClick, Color textColor, Color accentColor)
        {
            GameObject bGo = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(bGo.GetComponent<RectTransform>(), new Vector2(0f, yMin), new Vector2(0.78f, yMax));

            // 透明點擊區＋細緻滑入高亮（零厚重方盒與多餘圓點）
            Image hitImg = bGo.AddComponent<Image>();
            hitImg.color = new Color(1f, 1f, 1f, 0.001f);
            Button btn = bGo.AddComponent<Button>();
            btn.transition = Selectable.Transition.ColorTint;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1f, 0.94f, 0.76f, 1f);
            cb.pressedColor = new Color(0.88f, 0.78f, 0.54f, 1f);
            btn.colors = cb;
            bGo.AddComponent<UiButtonFx>();
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            // 左側細緻星鑽微標
            GameObject markGo = ProceduralUiKit.CreateUiObject("Mark", bGo.transform);
            ProceduralUiKit.ApplyStretch(markGo.GetComponent<RectTransform>(), new Vector2(0f, 0.15f), new Vector2(0.08f, 0.85f));
            Text markTxt = markGo.AddComponent<Text>();
            markTxt.font = ProceduralUiKit.GetDefaultFont();
            markTxt.fontSize = 14;
            markTxt.alignment = TextAnchor.MiddleLeft;
            markTxt.color = accentColor;
            markTxt.text = "◆";
            markTxt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(markTxt, 0.85f);

            GameObject lblGo = ProceduralUiKit.CreateUiObject("Text", bGo.transform);
            ProceduralUiKit.ApplyStretch(lblGo.GetComponent<RectTransform>(), new Vector2(0.09f, 0.08f), new Vector2(1f, 0.92f));
            Text txt = lblGo.AddComponent<Text>();
            txt.font = ProceduralUiKit.GetDefaultFont();
            txt.fontSize = 22;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.color = textColor;
            txt.SetUiText(label);
            txt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(txt, 0.92f);

            // 極細漸隱底線（右淡出，營造雜誌級留白韻律）
            UiComponents.AddHorizontalScrim(bGo.transform, new Vector2(0f, 0.02f), new Vector2(0.82f, 0.06f),
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.42f),
                new Color(accentColor.r, accentColor.g, accentColor.b, 0f), "Hairline");

            return btn;
        }

        public override void OnPush(object args)
        {
            base.OnPush(args);
            GameServices.Audio?.PlayBgm("bgm/title_01");
        }

        public override void OnResume()
        {
            base.OnResume();
            GameServices.Audio?.PlayBgm("bgm/title_01");
        }

        public override void OnPause()
        {
            gameObject.SetActive(false);
        }

        public void OnClickStart()
        {
            GameServices.Audio?.PlaySe("se/ui_click");
            // 檢查成人 DLC 年齡閘門狀態
            bool isDlcInstalled = GameServices.Platform != null && GameServices.Platform.IsDlcInstalled("dlc_adult");
            bool isAgeVerified = GameServices.AgeGate != null && GameServices.AgeGate.IsVerified;

            if (isDlcInstalled && !isAgeVerified)
            {
                // 首次啟動引導至年齡確認或設定介面
                OnClickSettings();
                return;
            }

            // 導航推進至大廳
            var navigator = GameServices.Navigator;
            if (navigator != null && (navigator.CurrentScreen == null || ReferenceEquals(navigator.CurrentScreen, this)))
            {
                var lobby = FindAnyObjectByType<LobbyView>(FindObjectsInactive.Include);
                if (lobby != null)
                {
                    GameServices.Navigator.Push(lobby);
                }
            }
        }

        public void OnClickSettings()
        {
            GameServices.Audio?.PlaySe("se/ui_click");
            if (_settingsModal == null)
            {
                _settingsModal = FindAnyObjectByType<SettingsModalView>(FindObjectsInactive.Include);
            }

            if (_settingsModal != null)
            {
                if (GameServices.Navigator != null)
                {
                    GameServices.Navigator.Push(_settingsModal);
                }
                else
                {
                    _settingsModal.gameObject.SetActive(true);
                }
            }
        }

        public void OnClickExit()
        {
            GameServices.Audio?.PlaySe("se/ui_click");
            Application.Quit();
        }
    }
}
#endif
