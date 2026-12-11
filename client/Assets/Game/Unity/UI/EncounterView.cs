#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using Game.Core;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Domain.Encounter;
using Game.Domain.MasterData;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 巧遇探索與少女約會地圖畫面 (OPT-7 / ARCH-04)。
    /// 顯示探索地點、體力值 (Stamina)、保底計數 (MissStreak)，
    /// 觸發地點巧遇事件並進行選項結算 (增加好感度與獲得道具，不改變角色持有數量)。
    /// </summary>
    public sealed class EncounterView : UnityScreenBase
    {
        private GameCore _core;

        // 頂部體力與資訊欄
        private Text _staminaLabel;
        private Text _missStreakLabel;
        private bool _hasStaminaIcon;

        // 地點按鈕清單
        private RectTransform _spotsContainer;
        private Dictionary<string, Button> _spotButtons = new Dictionary<string, Button>();

        // 巧遇事件彈窗
        private GameObject _eventModal;
        private Image _eventPortraitImage;
        private Text _eventTitleLabel;
        private Text _eventDescLabel;
        private Button _watchStoryBtn;
        private RectTransform _optionsContainer;
        private List<Button> _optionButtons = new List<Button>();

        // 結算獎勵彈窗
        private GameObject _resultModal;
        private Text _resultTitleLabel;
        private Text _resultDetailsLabel;
        private Button _resultConfirmBtn;

        // 檢核與測試屬性 (G3 品質閘門)
        public string SelectedSpotId { get; private set; }
        public EncounterEventDef CurrentPendingEvent { get; private set; }
        public bool IsEventModalOpen => _eventModal != null && _eventModal.activeSelf;
        public bool IsResultModalOpen => _resultModal != null && _resultModal.activeSelf;
        public IReadOnlyList<Outcome> LastResultOutcomes { get; private set; }
        public string LastPlayedStoryScriptId { get; private set; }
        public Button WatchStoryButton => _watchStoryBtn;
        public string LastError { get; private set; }

        public override string ScreenId => "EncounterUI";

        public void Initialize(GameCore core)
        {
            _core = core ?? throw new ArgumentNullException(nameof(core));
            GameServices.Clearing -= OnServicesClearing;
            if (ReferenceEquals(_core, GameServices.Core)) GameServices.Clearing += OnServicesClearing;
            EnsureUiHierarchy();
            Refresh();
        }

        public void InitializeForTesting(GameCore core)
        {
            Initialize(core);
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            _core = null;
            CurrentPendingEvent = null;
            SelectedSpotId = null;
            LastResultOutcomes = null;
            if (_eventModal != null) _eventModal.SetActive(false);
            if (_resultModal != null) _resultModal.SetActive(false);
            gameObject.SetActive(false);
        }

        private void OnDestroy() { GameServices.Clearing -= OnServicesClearing; }

        private void Awake()
        {
            EnsureUiHierarchy();
        }

        private void EnsureUiHierarchy()
        {
            if (_staminaLabel != null) return;

            Canvas canvas = GetComponent<Canvas>();
            if ( canvas == null )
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

            // 背景
            GameObject bgGo = ProceduralUiKit.CreateUiObject("Background", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            Image bgImg = bgGo.AddComponent<Image>();
            Sprite bgSp = AssetService.ResolveStreamingSprite("bg_lobby_default", new[] { "Backgrounds/lobby_default.png" }, new Vector2(0.5f, 0.5f), "[EncounterView]");
            if (bgSp != null)
            {
                bgImg.sprite = bgSp;
                bgImg.color = new Color(0.28f, 0.34f, 0.44f, 1f);
            }
            else
            {
                bgImg.color = new Color(0.05f, 0.08f, 0.12f, 1f);
            }

            // 頂部導航與體力資訊
            BuildTopBar();

            // 地點卡片網格區域
            GameObject spotsGo = ProceduralUiKit.CreateUiObject("SpotsContainer", transform);
            _spotsContainer = spotsGo.GetComponent<RectTransform>();
            _spotsContainer.anchorMin = new Vector2(0.08f, 0.10f);
            _spotsContainer.anchorMax = new Vector2(0.92f, 0.82f);
            _spotsContainer.offsetMin = Vector2.zero;
            _spotsContainer.offsetMax = Vector2.zero;

            // 巧遇事件彈窗
            BuildEventModal();

            // 結算獎勵彈窗
            BuildResultModal();
        }

        private void BuildTopBar()
        {
            GameObject topGo = ProceduralUiKit.CreateUiObject("TopBar", transform);
            RectTransform tRt = topGo.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0f, 0.90f);
            tRt.anchorMax = new Vector2(1f, 1f);
            tRt.offsetMin = Vector2.zero;
            tRt.offsetMax = Vector2.zero;
            UiComponents.StyleTopNavBar(topGo);

            // 返回按鈕（圓弧膠囊）
            GameObject backBtnGo = ProceduralUiKit.CreateUiObject("BackBtn", tRt);
            RectTransform bRt = backBtnGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.020f, 0.22f);
            bRt.anchorMax = new Vector2(0.115f, 0.78f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
            backBtnGo.AddComponent<Image>();
            Button backBtn = backBtnGo.AddComponent<Button>();
            UiComponents.StylePillButton(backBtn,
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f), 44, 160, 1.8f);
            backBtn.onClick.AddListener(() => GameServices.Navigator?.Pop());
            Text bLbl = CreateLabel(bRt, "Lbl", "loc:ui.action.back", Vector2.zero, Vector2.one, 18, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            bLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(bLbl);

            // 標題
            Text titleLbl = CreateLabel(tRt, "Title", "loc:ui.encounter.title", new Vector2(0.135f, 0f), new Vector2(0.50f, 1f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            titleLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(titleLbl);

            // 體力與保底圓弧膠囊（無方框與左側豎條）
            GameObject stPillGo = ProceduralUiKit.CreateUiObject("StaminaPillBg", tRt);
            ProceduralUiKit.ApplyStretch(stPillGo.GetComponent<RectTransform>(), new Vector2(0.55f, 0.22f), new Vector2(0.74f, 0.78f));
            UiComponents.StylePill(stPillGo.AddComponent<Image>(),
                new Color(0.10f, 0.17f, 0.28f, 0.88f),
                new Color(0.05f, 0.09f, 0.18f, 0.93f),
                new Color(0.32f, 0.92f, 0.58f, 0.70f), 46, 260, 1.8f);
            _hasStaminaIcon = AddPillIcon(stPillGo.transform, "StaminaIcon", LobbyView.TryLoadIconSprite("icon_stamina"), new Color(0.40f, 1f, 0.62f, 0.40f));
            _staminaLabel = CreateLabel(tRt, "Stamina", "loc:ui.encounter.initial_stamina",
                new Vector2(_hasStaminaIcon ? 0.596f : 0.55f, 0.22f), new Vector2(0.730f, 0.78f), 19, UiTheme.EmeraldAccent, TextAnchor.MiddleCenter);
            _staminaLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_staminaLabel);

            GameObject mkPillGo = ProceduralUiKit.CreateUiObject("StreakPillBg", tRt);
            ProceduralUiKit.ApplyStretch(mkPillGo.GetComponent<RectTransform>(), new Vector2(0.76f, 0.22f), new Vector2(0.975f, 0.78f));
            UiComponents.StylePill(mkPillGo.AddComponent<Image>(),
                new Color(0.12f, 0.16f, 0.28f, 0.88f),
                new Color(0.05f, 0.09f, 0.18f, 0.93f),
                new Color(1f, 0.62f, 0.78f, 0.68f), 46, 280, 1.8f);
            bool hasPityIcon = AddPillIcon(mkPillGo.transform, "PityIcon", LobbyView.TryLoadIconSprite("icon_encounter"), new Color(1f, 0.56f, 0.74f, 0.34f));
            _missStreakLabel = CreateLabel(tRt, "Streak", "", new Vector2(hasPityIcon ? 0.808f : 0.76f, 0.22f), new Vector2(0.960f, 0.78f), 18, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            _missStreakLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_missStreakLabel);
        }

        /// <summary>
        /// 在頂部晶片左側嵌入圖示（含柔光底暈）；圖示不存在時回傳 false，呼叫端維持文字置中版面。
        /// </summary>
        private static bool AddPillIcon(Transform pill, string name, Sprite icon, Color glow)
        {
            if (pill == null || icon == null) return false;

            GameObject glowGo = ProceduralUiKit.CreateUiObject(name + "Glow", pill);
            ProceduralUiKit.ApplyStretch(glowGo.GetComponent<RectTransform>(), new Vector2(0.02f, -0.10f), new Vector2(0.26f, 1.10f));
            Image glowImg = glowGo.AddComponent<Image>();
            glowImg.sprite = UiTheme.GetRadialGlowSprite(glow);
            glowImg.preserveAspect = true;
            glowImg.raycastTarget = false;

            GameObject iconGo = ProceduralUiKit.CreateUiObject(name, pill);
            ProceduralUiKit.ApplyStretch(iconGo.GetComponent<RectTransform>(), new Vector2(0.06f, 0.16f), new Vector2(0.22f, 0.84f));
            Image iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = icon;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;
            return true;
        }

        /// <summary>
        /// 體力晶片已嵌入閃電圖示時，移除在地化字串前綴的 ⚡ 符號，避免圖示與符號重複。
        /// </summary>
        private static string StripBoltGlyph(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string bolt = char.ConvertFromUtf32(0x26A1);
            string variationSelector = char.ConvertFromUtf32(0xFE0F);
            return text.Replace(bolt + variationSelector, string.Empty).Replace(bolt, string.Empty).Trim();
        }

        private void BuildEventModal()
        {
            _eventModal = ProceduralUiKit.CreateUiObject("EventModal", transform);
            RectTransform mRt = _eventModal.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(mRt);
            Image mBg = _eventModal.AddComponent<Image>();
            mBg.color = new Color(0.01f, 0.02f, 0.05f, 0.82f);

            GameObject boxGo = ProceduralUiKit.CreateUiObject("Box", _eventModal.transform);
            RectTransform bRt = boxGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.18f, 0.16f);
            bRt.anchorMax = new Vector2(0.82f, 0.84f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
            Image bImg = boxGo.AddComponent<Image>();
            ProceduralUiKit.StyleGlassPanel(bImg, 22, ProceduralUiKit.ThemeGoldBorder);

            _eventTitleLabel = CreateLabel(bRt, "Title", "loc:ui.encounter.event", new Vector2(0.05f, 0.82f), new Vector2(0.95f, 0.95f), 26, ProceduralUiKit.ThemeTitleGold, TextAnchor.MiddleCenter);
            _eventTitleLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_eventTitleLabel);

            GameObject portGo = ProceduralUiKit.CreateUiObject("CharPortrait", bRt);
            RectTransform portRt = portGo.GetComponent<RectTransform>();
            portRt.anchorMin = new Vector2(0.05f, 0.56f);
            portRt.anchorMax = new Vector2(0.24f, 0.80f);
            portRt.offsetMin = portRt.offsetMax = Vector2.zero;
            _eventPortraitImage = portGo.AddComponent<Image>();
            _eventPortraitImage.preserveAspect = true;
            _eventPortraitImage.color = Color.clear;

            _eventDescLabel = CreateLabel(bRt, "Desc", "", new Vector2(0.27f, 0.56f), new Vector2(0.92f, 0.80f), 19, Color.white, TextAnchor.UpperLeft);
            ProceduralUiKit.AddTextShadow(_eventDescLabel);

            // M2-2: 觀看巧遇劇情演出按鈕
            GameObject watchGo = ProceduralUiKit.CreateUiObject("WatchStoryBtn", bRt);
            RectTransform wRt = watchGo.GetComponent<RectTransform>();
            wRt.anchorMin = new Vector2(0.08f, 0.43f);
            wRt.anchorMax = new Vector2(0.92f, 0.54f);
            wRt.offsetMin = Vector2.zero;
            wRt.offsetMax = Vector2.zero;
            Image wImg = watchGo.AddComponent<Image>();
            ProceduralUiKit.StyleButtonImage(wImg, ProceduralUiKit.UiButtonStyle.AccentPurple, 14);
            _watchStoryBtn = watchGo.AddComponent<Button>();
            _watchStoryBtn.onClick.AddListener(() => PlayEncounterStory());
            Text wLbl = CreateLabel(wRt, "Lbl", "loc:ui.encounter.play", Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.MiddleCenter);
            wLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(wLbl);

            GameObject optsGo = ProceduralUiKit.CreateUiObject("OptionsContainer", bRt);
            _optionsContainer = optsGo.GetComponent<RectTransform>();
            _optionsContainer.anchorMin = new Vector2(0.08f, 0.06f);
            _optionsContainer.anchorMax = new Vector2(0.92f, 0.40f);
            _optionsContainer.offsetMin = Vector2.zero;
            _optionsContainer.offsetMax = Vector2.zero;

            _eventModal.SetActive(false);
        }

        private void BuildResultModal()
        {
            _resultModal = ProceduralUiKit.CreateUiObject("ResultModal", transform);
            RectTransform mRt = _resultModal.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(mRt);
            Image mBg = _resultModal.AddComponent<Image>();
            mBg.color = new Color(0.01f, 0.02f, 0.05f, 0.82f);

            GameObject boxGo = ProceduralUiKit.CreateUiObject("Box", _resultModal.transform);
            RectTransform bRt = boxGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.24f, 0.24f);
            bRt.anchorMax = new Vector2(0.76f, 0.76f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
            Image bImg = boxGo.AddComponent<Image>();
            ProceduralUiKit.StyleGlassPanel(bImg, 22, new Color(0.32f, 0.92f, 0.58f, 0.72f));

            _resultTitleLabel = CreateLabel(bRt, "Title", "loc:ui.encounter.result", new Vector2(0.05f, 0.78f), new Vector2(0.95f, 0.94f), 26, new Color(0.42f, 1f, 0.65f), TextAnchor.MiddleCenter);
            _resultTitleLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_resultTitleLabel);
            _resultDetailsLabel = CreateLabel(bRt, "Details", "", new Vector2(0.10f, 0.30f), new Vector2(0.90f, 0.74f), 19, Color.white, TextAnchor.MiddleCenter);
            ProceduralUiKit.AddTextShadow(_resultDetailsLabel);

            GameObject btnGo = ProceduralUiKit.CreateUiObject("ConfirmBtn", bRt);
            RectTransform btnRt = btnGo.GetComponent<RectTransform>();
            btnRt.anchorMin = new Vector2(0.32f, 0.08f);
            btnRt.anchorMax = new Vector2(0.68f, 0.24f);
            btnRt.offsetMin = Vector2.zero;
            btnRt.offsetMax = Vector2.zero;
            Image btnImg = btnGo.AddComponent<Image>();
            ProceduralUiKit.StyleButtonImage(btnImg, ProceduralUiKit.UiButtonStyle.SuccessEmerald, 14);
            _resultConfirmBtn = btnGo.AddComponent<Button>();
            _resultConfirmBtn.onClick.AddListener(CloseModals);
            Text confLbl = CreateLabel(btnRt, "Lbl", "loc:ui.action.confirm", Vector2.zero, Vector2.one, 19, Color.white, TextAnchor.MiddleCenter);
            confLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(confLbl);

            _resultModal.SetActive(false);
        }

        public void Refresh()
        {
            if (_core == null) return;

            // 1. 刷新頂部體力（直接讀取主資料 StaminaMax，與大廳／星圖一致）
            int curStamina = _core.Player.Encounter.Stamina;
            int maxStamina = _core.Master?.Config?.Encounter?.StaminaMax ?? 5;
            if (_hasStaminaIcon)
                _staminaLabel.SetLocalizedRenderer(loc => StripBoltGlyph(loc.Get("ui.encounter.stamina", curStamina, maxStamina)));
            else
                _staminaLabel.SetLocalized("ui.encounter.stamina", curStamina, maxStamina);
            _missStreakLabel.SetLocalized("ui.encounter.pity", _core.Player.Encounter.MissStreak);

            // 2. 刷新地點卡片
            ClearChildren(_spotsContainer);
            _spotButtons.Clear();

            var spots = _core.Master?.Spots;
            if (spots == null || spots.Count == 0) return;

            // 一線直式電影級景點明信片排版（三張並列，完整展示實景繪畫＋底部暗幕＋角色頭像勳章）
            int count = spots.Count;
            int cols = count <= 3 ? Mathf.Max(1, count) : 2;
            int rows = Mathf.CeilToInt((float)count / cols);
            float gapX = 0.025f;
            float gapY = 0.04f;
            float cardW = (0.98f - gapX * (cols - 1)) / cols;
            float cardH = rows == 1 ? 0.86f : (0.96f - gapY * (rows - 1)) / rows;
            int index = 0;

            foreach (var kvp in spots)
            {
                string spotId = kvp.Key;
                SpotDef def = kvp.Value;
                bool isUnlocked = _core.Player.Encounter.UnlockedSpots.Contains(spotId);

                int r = index / cols;
                int c = index % cols;

                float xMin = 0.01f + c * (cardW + gapX);
                float xMax = xMin + cardW;
                float yMax = rows == 1 ? 0.93f : (0.98f - r * (cardH + gapY));
                float yMin = yMax - cardH;

                GameObject cardGo = ProceduralUiKit.CreateUiObject("SpotCard_" + spotId, _spotsContainer);
                RectTransform cRt = cardGo.GetComponent<RectTransform>();
                cRt.anchorMin = new Vector2(xMin, yMin);
                cRt.anchorMax = new Vector2(xMax, yMax);
                cRt.offsetMin = Vector2.zero;
                cRt.offsetMax = Vector2.zero;

                Image cImg = cardGo.AddComponent<Image>();
                Sprite spotSp = null;
                if (GameServices.Assets != null)
                {
                    Sprite loaded = GameServices.Assets.LoadSprite("spot/" + spotId);
                    if (loaded != null && loaded != GameServices.Assets.Placeholder) spotSp = loaded;
                }
                if (spotSp == null)
                {
                    spotSp = AssetService.ResolveStreamingSprite("spot_" + spotId, new[] { $"Backgrounds/{spotId}.png" }, new Vector2(0.5f, 0.5f), "[EncounterView]");
                }
                if (spotSp != null)
                {
                    cImg.sprite = spotSp;
                    cImg.color = isUnlocked ? Color.white : new Color(0.68f, 0.72f, 0.80f, 0.96f);

                    // 底部→頂部電影漸層暗幕（0..0.58，0.90→0）＋下緣頭像區加深層＋標題橫向暗帶，任何實景背景皆能清楚襯出標題與頭像框
                    Color inkClear = new Color(0.015f, 0.028f, 0.065f, 0f);
                    UiComponents.AddVerticalScrim(cRt, new Vector2(0f, 0f), new Vector2(1f, 0.58f),
                        inkClear, new Color(0.015f, 0.028f, 0.065f, isUnlocked ? 0.90f : 0.94f), "BottomScrim");
                    UiComponents.AddVerticalScrim(cRt, new Vector2(0f, 0f), new Vector2(1f, 0.34f),
                        inkClear, new Color(0.015f, 0.028f, 0.065f, 0.62f), "BottomScrimCore");
                    UiComponents.AddHorizontalScrim(cRt, new Vector2(0f, 0.315f), new Vector2(1f, 0.475f),
                        new Color(0.015f, 0.028f, 0.065f, 0.70f), inkClear, "TitleBandScrim");
                    // 頂部輕暗角，讓狀態標籤在明亮天空上也清楚
                    UiComponents.AddVerticalScrim(cRt, new Vector2(0f, 0.80f), new Vector2(1f, 1f),
                        new Color(0.015f, 0.028f, 0.065f, 0.42f), inkClear, "TopScrim");

                    GameObject frameOverlay = ProceduralUiKit.CreateUiObject("Scrim", cRt);
                    ProceduralUiKit.StretchFull(frameOverlay.GetComponent<RectTransform>());
                    Image frameImg = frameOverlay.AddComponent<Image>();
                    frameImg.sprite = UiTheme.GetSoftRoundedPanelSprite(
                        new Color(0.02f, 0.04f, 0.09f, isUnlocked ? 0.08f : 0.22f),
                        new Color(0.02f, 0.04f, 0.09f, isUnlocked ? 0.04f : 0.18f),
                        isUnlocked ? UiTheme.GoldHairline : UiTheme.HairlineSubtle, 8, 128, 1.6f);
                    frameImg.type = Image.Type.Sliced;
                    frameImg.raycastTarget = false;
                }
                else
                {
                    UiComponents.StyleEditorialCard(cImg, goldAccent: isUnlocked, alphaBoost: isUnlocked ? 0.92f : 0.78f);
                }

                // 頂部光帶：已解鎖＝流光香檳金（含向下柔光），未解鎖＝靜默石板灰
                if (isUnlocked)
                {
                    UiComponents.AddVerticalScrim(cRt, new Vector2(0f, 0.86f), new Vector2(1f, 1f),
                        new Color(1f, 0.86f, 0.50f, 0.26f), new Color(1f, 0.86f, 0.50f, 0f), "TopAccentGlow");
                }
                GameObject accentGo = ProceduralUiKit.CreateUiObject("TopAccentBar", cRt);
                RectTransform accentRt = accentGo.GetComponent<RectTransform>();
                accentRt.anchorMin = new Vector2(0f, 1f);
                accentRt.anchorMax = new Vector2(1f, 1f);
                accentRt.pivot = new Vector2(0.5f, 1f);
                accentRt.offsetMin = new Vector2(18f, -5f);
                accentRt.offsetMax = new Vector2(-18f, 0f);
                Image accentImg = accentGo.AddComponent<Image>();
                accentImg.sprite = isUnlocked
                    ? UiTheme.GetHorizontalScrimSprite(new Color(1f, 0.93f, 0.66f, 1f), new Color(0.95f, 0.78f, 0.40f, 0.55f))
                    : UiTheme.GetHorizontalScrimSprite(new Color(0.52f, 0.58f, 0.68f, 0.80f), new Color(0.40f, 0.46f, 0.56f, 0.35f));
                accentImg.raycastTarget = false;
                if (isUnlocked)
                {
                    var accentPulse = accentGo.AddComponent<UiPulseGlow>();
                    accentPulse.MinAlpha = 0.72f;
                    accentPulse.MaxAlpha = 1f;
                    accentPulse.Speed = 2.2f;
                }

                Button btn = cardGo.AddComponent<Button>();
                btn.gameObject.AddComponent<UiButtonFx>();
                btn.interactable = isUnlocked;
                btn.onClick.AddListener(() => StartSpot(spotId));
                _spotButtons[spotId] = btn;

                // 頂部狀態圓弧膠囊標籤（取代直角方框與左側豎條）
                GameObject statusBadge = ProceduralUiKit.CreateUiObject("StatusBadge", cRt);
                ProceduralUiKit.ApplyStretch(statusBadge.GetComponent<RectTransform>(), new Vector2(0.06f, 0.875f), new Vector2(0.72f, 0.942f));
                UiComponents.StylePill(statusBadge.AddComponent<Image>(),
                    new Color(0.08f, 0.13f, 0.24f, 0.88f),
                    new Color(0.04f, 0.07f, 0.15f, 0.94f),
                    isUnlocked ? new Color(0.36f, 0.94f, 0.64f, 0.78f) : new Color(0.94f, 0.42f, 0.48f, 0.65f),
                    36, 260, 1.6f);
                Text spotStatus = CreateLabel(statusBadge.transform, "Status", isUnlocked ? "loc:ui.encounter.open" : "loc:ui.encounter.locked", new Vector2(0.08f, 0f), new Vector2(0.92f, 1f), 15, isUnlocked ? UiTheme.EmeraldAccent : UiTheme.CrimsonAccent, TextAnchor.MiddleCenter);
                spotStatus.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(spotStatus, 0.92f);

                // 下半部景點大標題與菱形分隔線
                string spotName = def.Name ?? spotId;
                Text spotTitle = CreateLabel(cRt, "Title", spotName, new Vector2(0.06f, 0.34f), new Vector2(0.94f, 0.45f), 32, isUnlocked ? UiTheme.GoldBright : UiTheme.IvoryText, TextAnchor.MiddleLeft);
                spotTitle.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(spotTitle, 1f);
                Outline titleOutline = spotTitle.gameObject.AddComponent<Outline>();
                titleOutline.effectColor = new Color(0.01f, 0.015f, 0.04f, 0.60f);
                titleOutline.effectDistance = new Vector2(1f, -1f);
                UiComponents.AddDiamondDivider(cRt, new Vector2(0.06f, 0.305f), new Vector2(0.84f, 0.335f), isUnlocked ? UiTheme.ChampagneGold : UiTheme.HairlineSubtle, "SpotDivider");

                if (_core.Master?.Encounters != null)
                {
                    int charIconIdx = 0;
                    var seenChars = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var enc in _core.Master.Encounters.Values)
                    {
                        if (enc == null || enc.Spot != spotId || string.IsNullOrEmpty(enc.Character) || !seenChars.Add(enc.Character)) continue;
                        Sprite bustSp = AssetService.ResolveStreamingSprite(
                            $"enc_bust_{enc.Character}",
                            new[] { $"Portraits/{enc.Character}_bust.png", $"Portraits/{enc.Character}.png" },
                            new Vector2(0.5f, 0.5f),
                            "[EncounterView]");
                        if (bustSp != null)
                        {
                            float leftX = 0.06f + charIconIdx * 0.24f;
                            Vector2 frameMin = new Vector2(leftX, 0.05f);
                            Vector2 frameMax = new Vector2(leftX + 0.21f, 0.27f);

                            // 明亮稀有度棚拍圓角角色小卡背板（消除死黑底）
                            CharacterDef cDef = null;
                            _core.Master?.Characters?.TryGetValue(enc.Character, out cDef);
                            string rUpper = (cDef?.Rarity ?? "R").ToUpperInvariant();
                            Color studioTop = rUpper.Contains("UR")
                                ? new Color(0.98f, 0.78f, 0.90f, isUnlocked ? 0.96f : 0.45f)
                                : rUpper.Contains("SSR")
                                    ? new Color(1.00f, 0.89f, 0.66f, isUnlocked ? 0.96f : 0.45f)
                                    : rUpper.Contains("SR")
                                        ? new Color(0.82f, 0.74f, 0.98f, isUnlocked ? 0.96f : 0.45f)
                                        : new Color(0.72f, 0.88f, 0.98f, isUnlocked ? 0.96f : 0.45f);
                            Color studioBot = rUpper.Contains("UR")
                                ? new Color(0.74f, 0.50f, 0.76f, isUnlocked ? 0.96f : 0.45f)
                                : rUpper.Contains("SSR")
                                    ? new Color(0.76f, 0.60f, 0.36f, isUnlocked ? 0.96f : 0.45f)
                                    : rUpper.Contains("SR")
                                        ? new Color(0.54f, 0.44f, 0.78f, isUnlocked ? 0.96f : 0.45f)
                                        : new Color(0.46f, 0.64f, 0.84f, isUnlocked ? 0.96f : 0.45f);

                            GameObject frameGo = ProceduralUiKit.CreateUiObject("CharThumbFrame_" + enc.Character, cRt);
                            ProceduralUiKit.ApplyStretch(frameGo.GetComponent<RectTransform>(), frameMin, frameMax);
                            Image frameImgThumb = frameGo.AddComponent<Image>();
                            frameImgThumb.sprite = UiTheme.GetSoftRoundedPanelSprite(
                                studioTop, studioBot,
                                isUnlocked ? UiTheme.GoldBright : UiTheme.HairlineSubtle, 16, 128, 1.8f);
                            frameImgThumb.type = Image.Type.Sliced;
                            frameImgThumb.raycastTarget = false;

                            // 頭像（柔圓角內縮）
                            GameObject avGo = ProceduralUiKit.CreateUiObject("CharThumb_" + enc.Character, cRt);
                            ProceduralUiKit.ApplyStretch(avGo.GetComponent<RectTransform>(), frameMin, frameMax, 5f, 5f, 5f, 5f);
                            Image avImg = avGo.AddComponent<Image>();
                            avImg.sprite = bustSp;
                            avImg.preserveAspect = true;
                            avImg.color = isUnlocked ? Color.white : new Color(0.65f, 0.70f, 0.78f, 0.76f);
                            avImg.raycastTarget = false;

                            // 頭像底部柔和暗化，與卡片暗幕自然銜接
                            GameObject fadeGo = ProceduralUiKit.CreateUiObject("CharThumbFade_" + enc.Character, cRt);
                            ProceduralUiKit.ApplyStretch(fadeGo.GetComponent<RectTransform>(), frameMin, new Vector2(frameMax.x, frameMin.y + 0.075f), 2f, 2f, 2f, 0f);
                            Image fadeImg = fadeGo.AddComponent<Image>();
                            fadeImg.sprite = ProceduralUiKit.GetGradientSprite(16, 64, new Color(0.03f, 0.045f, 0.085f, 0f), new Color(0.03f, 0.045f, 0.085f, 0.88f));
                            fadeImg.raycastTarget = false;

                            // 切角金框描邊疊層（透明內襯，壓在頭像上方形成精緻邊框）
                            GameObject rimGo = ProceduralUiKit.CreateUiObject("CharThumbRim_" + enc.Character, cRt);
                            ProceduralUiKit.ApplyStretch(rimGo.GetComponent<RectTransform>(), frameMin, frameMax);
                            Image rimImg = rimGo.AddComponent<Image>();
                            rimImg.sprite = UiTheme.GetChamferedSprite(Color.clear, Color.clear,
                                isUnlocked ? UiTheme.ChampagneGold : new Color(0.62f, 0.68f, 0.78f, 0.42f), 10, false, false);
                            rimImg.type = Image.Type.Sliced;
                            rimImg.raycastTarget = false;

                            charIconIdx++;
                            if (charIconIdx >= 3) break;
                        }
                    }
                }

                index++;
            }
        }

        public void StartSpot(string spotId)
        {
            if (_core == null || string.IsNullOrEmpty(spotId)) return;
            SelectedSpotId = spotId;

            var res = _core.StartEncounter(spotId);
            if (!res.Ok)
            {
                LastError = res.Error;
                return;
            }

            CurrentPendingEvent = res.Value.Event;
            ShowEventModal(CurrentPendingEvent);
            Refresh();
        }

        private void ShowEventModal(EncounterEventDef evt)
        {
            if (evt == null) return;
            _eventModal.SetActive(true);
            _eventTitleLabel.SetUiText(evt.Id);
            _eventDescLabel.SetLocalized("text.ui.encounter.choose");
            if (_eventPortraitImage != null)
            {
                Sprite charSp = !string.IsNullOrEmpty(evt.Character)
                    ? AssetService.ResolveStreamingSprite(
                        $"enc_bust_{evt.Character}",
                        new[] { $"Portraits/{evt.Character}_bust.png", $"Portraits/{evt.Character}.png" },
                        new Vector2(0.5f, 0.5f),
                        "[EncounterView]")
                    : null;
                _eventPortraitImage.sprite = charSp;
                _eventPortraitImage.color = charSp != null ? Color.white : Color.clear;
            }

            ClearChildren(_optionsContainer);
            _optionButtons.Clear();

            int optIdx = 0;
            float optH = 0.42f;

            foreach (var kvp in evt.Outcomes)
            {
                string choiceKey = kvp.Key;
                float yMax = 1.0f - optIdx * 0.50f;
                float yMin = yMax - optH;

                GameObject btnGo = ProceduralUiKit.CreateUiObject("ChoiceBtn_" + choiceKey, _optionsContainer);
                RectTransform bRt = btnGo.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(0.05f, yMin);
                bRt.anchorMax = new Vector2(0.95f, yMax);
                bRt.offsetMin = Vector2.zero;
                bRt.offsetMax = Vector2.zero;

                Image img = btnGo.AddComponent<Image>();
                ProceduralUiKit.StyleButtonImage(img, ProceduralUiKit.UiButtonStyle.SecondaryCyan, 14);
                Button btn = btnGo.AddComponent<Button>();
                btn.onClick.AddListener(() => Choose(choiceKey));
                _optionButtons.Add(btn);

                Text optLbl = CreateLabel(bRt, "Lbl", "", Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.MiddleCenter);
                optLbl.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(optLbl);
                optLbl.SetLocalized("ui.encounter.option", optIdx + 1);
                optIdx++;
            }
        }

        public void Choose(string choiceKey)
        {
            if (_core == null || string.IsNullOrEmpty(choiceKey)) return;

            var res = _core.ResolveEncounter(choiceKey);
            if (!res.Ok)
            {
                LastError = res.Error;
                return;
            }

            LastResultOutcomes = res.Value;
            _eventModal.SetActive(false);

            ShowResultModal(LastResultOutcomes);
            Refresh();
        }

        public bool PlayEncounterStory(StoryPlayerView targetPlayer = null)
        {
            if (_core == null) return false;

            string spotId = SelectedSpotId;
            if (string.IsNullOrEmpty(spotId) && CurrentPendingEvent != null)
            {
                spotId = CurrentPendingEvent.Spot;
            }

            string fileName = spotId switch
            {
                "spot_cafe" => "encounter_cafe.txt",
                "spot_shrine" => "encounter_shrine.txt",
                _ => "encounter_park.txt"
            };

            if (CurrentPendingEvent != null && !string.IsNullOrEmpty(CurrentPendingEvent.Character))
            {
                string charFile = "encounter_" + CurrentPendingEvent.Character + ".txt";
                string cp1 = System.IO.Path.Combine(Application.streamingAssetsPath, "Story", charFile);
                string cp2 = System.IO.Path.Combine(Application.dataPath, "..", "..", "data", "story", charFile);
                if (System.IO.File.Exists(cp1) || System.IO.File.Exists(cp2))
                {
                    fileName = charFile;
                }
            }

            string p1 = System.IO.Path.Combine(Application.streamingAssetsPath, "Story", fileName);
            string p2 = System.IO.Path.Combine(Application.dataPath, "..", "..", "data", "story", fileName);
            string scriptText = null;
            if (System.IO.File.Exists(p1))
            {
                scriptText = System.IO.File.ReadAllText(p1);
            }
            else if (System.IO.File.Exists(p2))
            {
                scriptText = System.IO.File.ReadAllText(p2);
            }
            else
            {
                scriptText = "[node Start]\nline l1 Elysia commander_spotted_in_park\nend\n";
            }

            StoryPlayerView playerView = targetPlayer ?? FindAnyObjectByType<StoryPlayerView>(FindObjectsInactive.Include);
            if (playerView == null)
            {
                var go = new GameObject("StoryPlayerUI");
                playerView = go.AddComponent<StoryPlayerView>();
            }

            LastPlayedStoryScriptId = fileName;
            var script = MiniScript.Parse(scriptText);
            return playerView.LoadAndPlay(fileName, script, _core, isRecollection: false);
        }

        private void ShowResultModal(IReadOnlyList<Outcome> outcomes)
        {
            _resultModal.SetActive(true);
            _resultDetailsLabel.SetLocalizedRenderer(loc =>
            {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(loc.Get("ui.encounter.rewards"));

            if (outcomes != null)
            {
                for (int i = 0; i < outcomes.Count; i++)
                {
                    var o = outcomes[i];
                    if (o.AffectionChar != null)
                    {
                        sb.AppendLine(loc.Get("ui.encounter.affection_reward", loc.Get("char/" + o.AffectionChar + ".name"), o.N));
                    }
                    if (o.Item != null)
                    {
                        string item = loc.Has("item/" + o.Item + ".name") ? loc.Get("item/" + o.Item + ".name") : o.Item;
                        sb.AppendLine(loc.Get("ui.encounter.item_reward", item, o.N));
                    }
                }
            }

            return sb.ToString();
            });
        }

        public void CloseModals()
        {
            if (_eventModal != null) _eventModal.SetActive(false);
            if (_resultModal != null) _resultModal.SetActive(false);
        }

        public override bool OnBackRequested()
        {
            if (IsResultModalOpen || IsEventModalOpen)
            {
                CloseModals();
                return true;
            }
            return false;
        }

        private static void ClearChildren(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (Application.isPlaying) UnityEngine.Object.Destroy(child.gameObject);
                else UnityEngine.Object.DestroyImmediate(child.gameObject);
            }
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
