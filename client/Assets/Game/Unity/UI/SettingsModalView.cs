#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using Game.Core;
using Game.Core.AgeGate;
using Game.Core.Audio;
using Game.Core.Localization;
using Game.Core.Settings;
using Game.Domain;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 系統設定與年齡認證彈窗畫面 (OPT-7 / ARCH-04)。
    /// 支援音量調整 (AudioService)、多語言切換 (ILocalizationService)、
    /// 以及切換至 R18 內容時之 18+ 年齡門檻防禦性確認 (AgeGateService)。
    /// </summary>
    public sealed class SettingsModalView : UnityScreenBase
    {
        private GameCore _core;
        private AudioService _audio;
        private ILocalizationService _loc;
        private AgeGateState _ageGate;
        private SettingsService _settingsService;

        // 音量
        private float _bgmVolume = 1.0f;
        private float _seVolume = 1.0f;
        private float _voiceVolume = 1.0f;

        // 語言與分級
        private string _selectedLocale = "zh-TW";
        private Rating _selectedRating = Rating.G;

        // 18+ 年齡確認彈窗
        private GameObject _ageGateModal;
        private Button _ageGateConfirmBtn;
        private Button _ageGateCancelBtn;
        private Text _titleLabel;
        private Slider _bgmSlider, _seSlider, _voiceSlider;
        private Text _bgmPctLabel, _sePctLabel, _voicePctLabel;
        private readonly Dictionary<string, Button> _langButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        // 檢核與測試屬性 (G3 品質閘門)
        public float BgmVolume => _bgmVolume;
        public float SeVolume => _seVolume;
        public float VoiceVolume => _voiceVolume;
        public string SelectedLocale => _selectedLocale;
        public Rating SelectedRating => _selectedRating;
        public bool IsAgeGateModalOpen => _ageGateModal != null && _ageGateModal.activeSelf;
        public string TitleText => _titleLabel != null ? _titleLabel.text : string.Empty;

        public override string ScreenId => "SettingsModalUI";
        public override Transform FocusScope => IsAgeGateModalOpen ? _ageGateModal.transform : transform;

        public void Initialize(
            GameCore core,
            AudioService audio = null,
            ILocalizationService loc = null,
            AgeGateState ageGate = null,
            SettingsService settingsService = null)
        {
            _core = core ?? throw new ArgumentNullException(nameof(core));
            _audio = audio;
            _loc = loc ?? GameServices.Localization ?? LocalizationResolver.GetFallbackService();
            _ageGate = ageGate ?? new AgeGateState();
            _settingsService = settingsService;
            GameServices.Clearing -= OnServicesClearing;
            if (ReferenceEquals(_core, GameServices.Core)) GameServices.Clearing += OnServicesClearing;

            if (_core.Player?.Settings != null)
            {
                _bgmVolume = _core.Player.Settings.Bgm;
                _seVolume = _core.Player.Settings.Se;
                _voiceVolume = _core.Player.Settings.Voice;
            }

            if (_core.Player?.Profile != null)
            {
                _selectedLocale = _core.Player.Profile.Locale ?? "zh-TW";
                _selectedRating = _core.Player.Profile.RatingOptIn;
            }

            EnsureUiHierarchy();
            foreach (var label in GetComponentsInChildren<LocalizedUiLabel>(true))
                label.SetLocalizationService(_loc);
            _bgmSlider.SetValueWithoutNotify(_bgmVolume);
            _seSlider.SetValueWithoutNotify(_seVolume);
            _voiceSlider.SetValueWithoutNotify(_voiceVolume);
            UpdateVolumePercentLabels();
            UpdateLanguageButtonHighlights();
        }

        public override void OnPush(object args)
        {
            if (GameServices.Core != null)
                Initialize(GameServices.Core, GameServices.Audio, GameServices.Localization, GameServices.AgeGate, GameServices.Settings);
            base.OnPush(args);
        }

        public void InitializeForTesting(
            GameCore core,
            AudioService audio = null,
            ILocalizationService loc = null,
            AgeGateState ageGate = null,
            SettingsService settingsService = null)
        {
            Initialize(core, audio, loc, ageGate, settingsService);
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            _core = null;
            _audio = null;
            _loc = null;
            _settingsService = null;
            _ageGate = new AgeGateState();
            if (_ageGateModal != null) _ageGateModal.SetActive(false);
            foreach (var label in GetComponentsInChildren<LocalizedUiLabel>(true)) label.SetLocalizationService(null);
            gameObject.SetActive(false);
        }

        private void OnDestroy() { GameServices.Clearing -= OnServicesClearing; }

        private void Awake()
        {
            EnsureUiHierarchy();
        }

        private void EnsureUiHierarchy()
        {
            if (_ageGateModal != null) return;

            Canvas canvas = GetComponent<Canvas>();
            if (canvas == null)
            {
                canvas = gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                var scaler = gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;
                gameObject.AddComponent<GraphicRaycaster>();
            }
            else
            {
                var scaler = GetComponent<CanvasScaler>() ?? gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                scaler.matchWidthOrHeight = 0.5f;
            }
            _canvas = canvas;

            RectTransform root = GetComponent<RectTransform>();
            if (root == null) root = gameObject.AddComponent<RectTransform>();
            ProceduralUiKit.StretchFull(root);

            // 背景遮罩（柔焦星光底圖 + 暗幕，獨立顯示也不會死黑）
            GameObject bgGo = ProceduralUiKit.CreateUiObject("ModalMask", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.015f, 0.025f, 0.055f, 0.84f);
            ProceduralUiKit.ApplyAtmosphericBackdrop(bgGo.transform, new Color(0.02f, 0.035f, 0.075f, 0.76f), new Color(0.01f, 0.02f, 0.045f, 0.88f));

            // 設定面板主體（編輯式黑曜石金角框 + 柔和投影）；收緊縱向比例，消除音量列下方空白
            Vector2 boxMin = new Vector2(0.19f, 0.20f);
            Vector2 boxMax = new Vector2(0.81f, 0.80f);

            GameObject shadowGo = ProceduralUiKit.CreateUiObject("SettingsShadow", transform);
            RectTransform shRt = shadowGo.GetComponent<RectTransform>();
            shRt.anchorMin = boxMin;
            shRt.anchorMax = boxMax;
            shRt.offsetMin = new Vector2(-30f, -36f);
            shRt.offsetMax = new Vector2(30f, 22f);
            Image shImg = shadowGo.AddComponent<Image>();
            shImg.sprite = UiTheme.GetSoftShadowSprite(0.62f);
            shImg.type = Image.Type.Sliced;
            shImg.raycastTarget = false;

            GameObject boxGo = ProceduralUiKit.CreateUiObject("SettingsBox", transform);
            RectTransform bRt = boxGo.GetComponent<RectTransform>();
            bRt.anchorMin = boxMin;
            bRt.anchorMax = boxMax;
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;

            Image bImg = boxGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(bImg, UiTheme.GoldHairline, 28, 0.96f);
            UiComponents.AddVerticalScrim(bRt, new Vector2(0.02f, 0.80f), new Vector2(0.98f, 0.98f),
                new Color(0.98f, 0.84f, 0.50f, 0.06f), new Color(0.98f, 0.84f, 0.50f, 0f), "HeaderSheen");

            // 標題
            _titleLabel = CreateLabel(bRt, "Title", "loc:ui.settings.heading", new Vector2(0.05f, 0.855f), new Vector2(0.74f, 0.955f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            _titleLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_titleLabel);

            // 關閉按鈕
            GameObject closeGo = ProceduralUiKit.CreateUiObject("CloseBtn", bRt);
            RectTransform cRt = closeGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.84f, 0.862f);
            cRt.anchorMax = new Vector2(0.955f, 0.946f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            closeGo.AddComponent<Image>();
            Button cBtn = closeGo.AddComponent<Button>();
            UiComponents.StyleBlade(cBtn, UiTheme.BladeStyle.CrimsonDanger, 10);
            cBtn.onClick.AddListener(() => GameServices.Navigator?.Pop());
            Text cLbl = CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 17, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            cLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(cLbl);

            // 標題下菱形香檳金分隔線
            UiComponents.AddDiamondDivider(bRt, new Vector2(0.05f, 0.815f), new Vector2(0.95f, 0.845f), UiTheme.ChampagneGold, "HeaderDivider");

            // 語言設定欄 (四語系: zh-TW, en, ja, zh-CN)
            BuildLanguageSection(bRt);

            // 區段間菱形分隔＋音訊區段標題
            UiComponents.AddDiamondDivider(bRt, new Vector2(0.28f, 0.548f), new Vector2(0.72f, 0.572f), UiTheme.GoldHairline, "SectionDivider");
            BuildSectionHeader(bRt, "AudioTitle", "AUDIO", 0.46f, 0.522f);

            // 三條音量列：黑曜石切角底條＋精緻滑桿＋百分比徽章
            const float rowH = 0.111f;
            _bgmSlider = BuildVolumeSlider(bRt, "BgmVolume", "loc:ui.settings.bgm", 0.330f, rowH, SetBgmVolume, out _bgmPctLabel);
            _seSlider = BuildVolumeSlider(bRt, "SeVolume", "loc:ui.settings.se", 0.198f, rowH, SetSeVolume, out _sePctLabel);
            _voiceSlider = BuildVolumeSlider(bRt, "VoiceVolume", "loc:ui.settings.voice", 0.066f, rowH, SetVoiceVolume, out _voicePctLabel);

            // 18+ 年齡確認彈窗
            BuildAgeGateModal();
        }

        /// <summary>
        /// 區段標題：左側圓形香檳金光珠＋粗體標題＋向右淡出的金色髮絲線。
        /// </summary>
        private static Text BuildSectionHeader(RectTransform parent, string name, string text, float yMin, float yMax)
        {
            float mid = (yMin + yMax) * 0.5f;
            GameObject dotGo = ProceduralUiKit.CreateUiObject(name + "Accent", parent);
            RectTransform dotRt = dotGo.GetComponent<RectTransform>();
            dotRt.anchorMin = dotRt.anchorMax = new Vector2(0.054f, mid);
            dotRt.pivot = new Vector2(0.5f, 0.5f);
            dotRt.sizeDelta = new Vector2(10f, 10f);
            Image dotImg = dotGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(dotImg, UiTheme.GoldBright, UiTheme.ChampagneGold, Color.white, Color.clear, 48);
            dotImg.raycastTarget = false;

            Text lbl = CreateLabel(parent, name, text, new Vector2(0.068f, yMin), new Vector2(0.50f, yMax), 19, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            lbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(lbl);

            UiComponents.AddHorizontalScrim(parent, new Vector2(0.32f, mid - 0.0016f), new Vector2(0.95f, mid + 0.0016f),
                new Color(0.95f, 0.82f, 0.48f, 0.42f), new Color(0.95f, 0.82f, 0.48f, 0f), name + "Hairline");
            return lbl;
        }

        private Slider BuildVolumeSlider(RectTransform parent, string name, string label, float y, float h, UnityEngine.Events.UnityAction<float> onChanged, out Text pctLabel)
        {
            // 柔圓弧玻璃膠囊底條（移除尖角切角與豎條，標籤仍為 SettingsBox 直接子節點維持契約）
            GameObject stripGo = ProceduralUiKit.CreateUiObject(name + "Strip", parent);
            ProceduralUiKit.ApplyStretch(stripGo.GetComponent<RectTransform>(), new Vector2(0.05f, y), new Vector2(0.95f, y + h));
            Image stripImg = stripGo.AddComponent<Image>();
            UiComponents.StylePill(stripImg,
                new Color(0.09f, 0.14f, 0.24f, 0.62f),
                new Color(0.04f, 0.07f, 0.14f, 0.72f),
                UiTheme.HairlineSubtle, 68, 600, 1.5f);
            stripImg.raycastTarget = false;

            Text lbl = CreateLabel(parent, name + "Label", label, new Vector2(.082f, y), new Vector2(.30f, y + h), 19, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            lbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(lbl);

            var go = ProceduralUiKit.CreateUiObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(.31f, y + h * .375f);
            rt.anchorMax = new Vector2(.795f, y + h * .625f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var trackImg = go.AddComponent<Image>();
            UiComponents.StylePill(trackImg,
                new Color(0.05f, 0.08f, 0.16f, 0.90f),
                new Color(0.03f, 0.05f, 0.10f, 0.95f),
                new Color(0.78f, 0.86f, 1.00f, 0.26f), 16, 360, 1.2f);

            var slider = go.AddComponent<Slider>();

            var fillArea = ProceduralUiKit.CreateUiObject("FillArea", rt);
            ProceduralUiKit.StretchFull(fillArea.GetComponent<RectTransform>(), 2f);
            var fillGo = ProceduralUiKit.CreateUiObject("Fill", fillArea.transform);
            var fillRt = fillGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(fillRt);
            var fillImg = fillGo.AddComponent<Image>();
            UiComponents.StylePill(fillImg,
                UiTheme.GoldBright, new Color(0.88f, 0.62f, 0.18f, 1f), new Color(1f, 0.98f, 0.84f, 0.65f), 14, 240, 0.8f);
            fillImg.raycastTarget = false;
            slider.fillRect = fillRt;

            // 握把：外圈柔金光暈（Handle）＋內層象牙白金邊圓鈕（Knob）
            var handleArea = ProceduralUiKit.CreateUiObject("HandleArea", rt);
            ProceduralUiKit.StretchFull(handleArea.GetComponent<RectTransform>());
            var handle = ProceduralUiKit.CreateUiObject("Handle", handleArea.transform);
            var handleRt = handle.GetComponent<RectTransform>();
            handleRt.sizeDelta = new Vector2(50f, 32f);
            var handleGlow = handle.AddComponent<Image>();
            handleGlow.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.46f, 0.55f));
            handleGlow.preserveAspect = true;
            var knob = ProceduralUiKit.CreateUiObject("Knob", handle.transform);
            ProceduralUiKit.StretchFull(knob.GetComponent<RectTransform>(), 10f);
            var knobImage = knob.AddComponent<Image>();
            knobImage.sprite = ProceduralUiKit.GetCircleSprite(64, UiTheme.IvoryText, UiTheme.ChampagneGold, 6);
            knobImage.preserveAspect = true;
            knobImage.raycastTarget = false;
            slider.handleRect = handleRt;
            slider.targetGraphic = knobImage;
            slider.SetValueWithoutNotify(1f);
            slider.onValueChanged.AddListener(onChanged);

            // 百分比圓弧金框膠囊
            GameObject badgeGo = ProceduralUiKit.CreateUiObject(name + "PctBadge", parent);
            ProceduralUiKit.ApplyStretch(badgeGo.GetComponent<RectTransform>(), new Vector2(.820f, y + h * .21f), new Vector2(.928f, y + h * .79f));
            Image badgeImg = badgeGo.AddComponent<Image>();
            UiComponents.StylePill(badgeImg, new Color(0.20f, 0.15f, 0.06f, 0.86f), new Color(0.08f, 0.06f, 0.02f, 0.92f), UiTheme.GoldHairline, 38, 120, 1.6f);
            badgeImg.raycastTarget = false;

            pctLabel = CreateLabel(parent, name + "Pct", "100%", new Vector2(.820f, y + h * .21f), new Vector2(.928f, y + h * .79f), 17, UiTheme.GoldBright, TextAnchor.MiddleCenter);
            pctLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(pctLabel);
            return slider;
        }

        private void UpdateVolumePercentLabels()
        {
            if (_bgmPctLabel != null) _bgmPctLabel.SetUiText($"{Mathf.RoundToInt(_bgmVolume * 100f)}%");
            if (_sePctLabel != null) _sePctLabel.SetUiText($"{Mathf.RoundToInt(_seVolume * 100f)}%");
            if (_voicePctLabel != null) _voicePctLabel.SetUiText($"{Mathf.RoundToInt(_voiceVolume * 100f)}%");
        }

        private void PersistSettings()
        {
            if (_core == null) return;
            _core.Dirty = true;
            if (_settingsService == null) return;
            var settings = _settingsService.Current.Clone();
            settings.Language = _selectedLocale;
            settings.BgmVolume = _bgmVolume;
            settings.SeVolume = _seVolume;
            settings.VoiceVolume = _voiceVolume;
            settings.RatingChoice = _selectedRating;
            _settingsService.Save(settings);
        }

        private void BuildLanguageSection(RectTransform parent)
        {
            BuildSectionHeader(parent, "LangTitle", "loc:ui.settings.language", 0.738f, 0.80f);

            string[] locales = new[] { "zh-TW", "en", "ja", "zh-CN" };
            string[] labels = new[] { "繁體中文", "English", "日本語", "简体中文" };

            _langButtons.Clear();
            for (int i = 0; i < locales.Length; i++)
            {
                string locKey = locales[i];
                string lblText = labels[i];
                float xMin = 0.05f + i * 0.228f;
                float xMax = xMin + 0.212f;

                GameObject btnGo = ProceduralUiKit.CreateUiObject("Btn_Lang_" + locKey, parent);
                RectTransform rt = btnGo.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(xMin, 0.602f);
                rt.anchorMax = new Vector2(xMax, 0.719f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;

                btnGo.AddComponent<Image>();
                Button btn = btnGo.AddComponent<Button>();
                bool active = string.Equals(locKey, _selectedLocale, StringComparison.OrdinalIgnoreCase);
                UiComponents.StyleBlade(btn, active ? UiTheme.BladeStyle.RadiantGold : UiTheme.BladeStyle.ObsidianGlass, 10);
                btn.onClick.AddListener(() => SelectLocale(locKey));
                _langButtons[locKey] = btn;

                Text lbl = CreateLabel(rt, "Lbl", lblText, Vector2.zero, Vector2.one, 18, active ? new Color(0.14f, 0.07f, 0.02f) : UiTheme.IvoryText, TextAnchor.MiddleCenter);
                lbl.fontStyle = FontStyle.Bold;
            }
        }

        private void UpdateLanguageButtonHighlights()
        {
            foreach (var kvp in _langButtons)
            {
                if (kvp.Value == null) continue;
                bool active = string.Equals(kvp.Key, _selectedLocale, StringComparison.OrdinalIgnoreCase);
                UiComponents.StyleBlade(kvp.Value, active ? UiTheme.BladeStyle.RadiantGold : UiTheme.BladeStyle.ObsidianGlass, 10);
                Text lbl = kvp.Value.GetComponentInChildren<Text>();
                if (lbl != null) lbl.color = active ? new Color(0.14f, 0.07f, 0.02f) : UiTheme.IvoryText;
            }
        }

        private void BuildAgeGateModal()
        {
            _ageGateModal = ProceduralUiKit.CreateUiObject("AgeGateModal", transform);
            RectTransform mRt = _ageGateModal.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(mRt);
            Image mBg = _ageGateModal.AddComponent<Image>();
            mBg.color = new Color(0.01f, 0.01f, 0.03f, 0.90f);

            GameObject boxGo = ProceduralUiKit.CreateUiObject("AgeBox", _ageGateModal.transform);
            RectTransform bRt = boxGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.24f, 0.28f);
            bRt.anchorMax = new Vector2(0.76f, 0.72f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
            Image bImg = boxGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(bImg, new Color(0.95f, 0.36f, 0.38f, 0.85f), 28, 1.06f);
            UiComponents.AddDiamondDivider(bRt, new Vector2(0.10f, 0.70f), new Vector2(0.90f, 0.73f), new Color(0.95f, 0.42f, 0.46f, 0.80f), "AgeDivider");

            Text agTitle = CreateLabel(bRt, "Title", "loc:ui.settings.age_title", new Vector2(0.05f, 0.74f), new Vector2(0.95f, 0.90f), 26, new Color(1f, 0.42f, 0.42f), TextAnchor.MiddleCenter);
            agTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(agTitle);
            Text agNotice = CreateLabel(bRt, "Notice", "loc:text.ui.settings.age_notice", new Vector2(0.08f, 0.34f), new Vector2(0.92f, 0.70f), 19, Color.white, TextAnchor.MiddleCenter);
            ProceduralUiKit.AddTextShadow(agNotice);

            // 確認按鈕
            GameObject confGo = ProceduralUiKit.CreateUiObject("ConfirmBtn", bRt);
            RectTransform cfRt = confGo.GetComponent<RectTransform>();
            cfRt.anchorMin = new Vector2(0.10f, 0.10f);
            cfRt.anchorMax = new Vector2(0.46f, 0.28f);
            cfRt.offsetMin = Vector2.zero;
            cfRt.offsetMax = Vector2.zero;
            confGo.AddComponent<Image>();
            _ageGateConfirmBtn = confGo.AddComponent<Button>();
            UiComponents.StyleBlade(_ageGateConfirmBtn, UiTheme.BladeStyle.CrimsonDanger, 12);
            _ageGateConfirmBtn.onClick.AddListener(ConfirmAgeGate);
            Text cfLbl = CreateLabel(cfRt, "Lbl", "loc:ui.settings.age_yes", Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.MiddleCenter);
            cfLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(cfLbl);

            // 取消按鈕
            GameObject canGo = ProceduralUiKit.CreateUiObject("CancelBtn", bRt);
            RectTransform cnRt = canGo.GetComponent<RectTransform>();
            cnRt.anchorMin = new Vector2(0.54f, 0.10f);
            cnRt.anchorMax = new Vector2(0.90f, 0.28f);
            cnRt.offsetMin = Vector2.zero;
            cnRt.offsetMax = Vector2.zero;
            canGo.AddComponent<Image>();
            _ageGateCancelBtn = canGo.AddComponent<Button>();
            UiComponents.StyleBlade(_ageGateCancelBtn, UiTheme.BladeStyle.ObsidianGlass, 12);
            _ageGateCancelBtn.onClick.AddListener(CancelAgeGate);
            Text cnLbl = CreateLabel(cnRt, "Lbl", "loc:ui.settings.age_no", Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.MiddleCenter);
            cnLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(cnLbl);

            _ageGateModal.SetActive(false);
        }

        // =========================================================================================
        // 操作與設定介面
        // =========================================================================================

        public void SetBgmVolume(float val)
        {
            _bgmVolume = Mathf.Clamp01(val);
            if (_audio != null) _audio.SetVolumes(_audio.MasterVolume, _bgmVolume, _audio.SeVolume, _audio.VoiceVolume);
            if (_core?.Player?.Settings != null) _core.Player.Settings.Bgm = _bgmVolume;
            UpdateVolumePercentLabels();
            PersistSettings();
        }

        public void SetSeVolume(float val)
        {
            _seVolume = Mathf.Clamp01(val);
            if (_audio != null) _audio.SetVolumes(_audio.MasterVolume, _audio.BgmVolume, _seVolume, _audio.VoiceVolume);
            if (_core?.Player?.Settings != null) _core.Player.Settings.Se = _seVolume;
            UpdateVolumePercentLabels();
            PersistSettings();
        }

        public void SetVoiceVolume(float val)
        {
            _voiceVolume = Mathf.Clamp01(val);
            if (_audio != null) _audio.SetVolumes(_audio.MasterVolume, _audio.BgmVolume, _audio.SeVolume, _voiceVolume);
            if (_core?.Player?.Settings != null) _core.Player.Settings.Voice = _voiceVolume;
            UpdateVolumePercentLabels();
            PersistSettings();
        }

        public void SelectLocale(string loc)
        {
            if (string.IsNullOrEmpty(loc)) return;
            _selectedLocale = loc;
            if (_loc != null)
            {
                _loc.SetLocale(loc);
                foreach (var label in GetComponentsInChildren<LocalizedUiLabel>(true))
                {
                    label.RefreshService();
                }
            }
            if (_core?.Player?.Profile != null) _core.Player.Profile.Locale = loc;
            UpdateLanguageButtonHighlights();
            PersistSettings();
        }

        public void SelectRating(Rating rating)
        {
            if (rating > Rating.G && !_ageGate.IsVerified)
            {
                // 未年齡認證，彈出確認視窗，暫不變更分級
                if (_ageGateModal != null) _ageGateModal.SetActive(true);
                return;
            }

            ApplyRatingChoice(rating);
        }

        public void ConfirmAgeGate()
        {
            AgeGateService.Verify(_ageGate, Rating.R18, _core?.Clock);
            string confirmedAt = GameCore.Iso((_core?.Clock ?? new SystemClock()).UtcNow);
            if (_ageGateModal != null) _ageGateModal.SetActive(false);
            ApplyRatingChoice(Rating.R18, confirmedAt);
        }

        public void CancelAgeGate()
        {
            if (_ageGateModal != null) _ageGateModal.SetActive(false);
            ApplyRatingChoice(Rating.G);
        }

        private void ApplyRatingChoice(Rating rating, string ageConfirmedAtUtc = null)
        {
            _selectedRating = rating;
            if (_ageGate != null)
            {
                _ageGate.RatingOptIn = rating;
            }
            if (_core != null)
            {
                _core.SetRatingOptIn(rating, ageConfirmedAtUtc);
            }
            if (GameServices.Rating != null && !ReferenceEquals(GameServices.Rating, _core?.Rating))
            {
                GameServices.Rating.PlayerMax = rating;
            }
            PersistSettings();
        }

        public override bool OnBackRequested()
        {
            if (IsAgeGateModalOpen)
            {
                CancelAgeGate();
                return true;
            }
            return false;
        }

        private static Text CreateLabel(Transform parent, string name, string initialText, Vector2 aMin, Vector2 aMax, int fontSize, Color color, TextAnchor align)
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Text txt = go.AddComponent<Text>();
            txt.SetUiText(initialText);
            txt.font = ProceduralUiKit.GetDefaultFont();
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }
    }
}
#endif
