using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.Events;
using Game.Domain.MasterData;
using Game.Domain.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 戰術衣櫥與秘書官設定系統 (OPT-5, ARCH-04)
    /// 支援角色切換、已解鎖立繪階段 (S1~S3) 切換、服裝穿戴、大廳場景選擇，
    /// 以及「📌 設為大廳秘書官」之全域連動。
    /// </summary>
    public sealed class WardrobeView : UnityScreenBase, IWardrobeView
    {
        public override string ScreenId => "Screen_Wardrobe";

        private WardrobePresenter _wardrobePresenter;
        private GameCore _core;
        private GameCore _subscribedCore;
        private bool _usesInstalledCore;

        // UI 組件
        private GameObject _canvasRoot;
        private Transform _charListContent;
        private Transform _stageButtonsContainer;
        private Transform _costumeButtonsContainer;
        private Text _charTitleLabel;
        private Text _sceneStatusLabel;
        private Text _messageLabel;
        private Image _portraitImage;
        private Image _liveBackdropImage;
        private Image _sceneObsRim;
        private Image _sceneCafeRim;
        private GameObject _sceneObsCheck;
        private GameObject _sceneCafeCheck;
        private Button _backButton;
        private Button _setLobbyButton;
        private Text _costumeHeader;
        private Button _costumeBackgroundPicker;
        private Button _restoreSceneBackground;
        private bool _choosingCostumeBackground;
        private string _displayedCostumeCharacter;

        private readonly Dictionary<string, Button> _charCardButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, Image> _charCardFrames = new Dictionary<string, Image>();
        private readonly Dictionary<string, Button> _todButtons = new Dictionary<string, Button>();
        private Button _btnSceneObservatory;
        private Button _btnSceneCafe;
        private readonly Dictionary<string, Button> _stageButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, Button> _costumeButtons = new Dictionary<string, Button>();
        private readonly List<string> _currentUnlockedStages = new List<string>();
        private readonly List<string> _currentUnlockedCostumes = new List<string>();

        // 當前狀態與測試暴露屬性
        public string SelectedCharId { get; private set; }
        public string SelectedStageId { get; private set; }
        public string SelectedCostumeId { get; private set; }
        public string SelectedSceneId { get; private set; } = "scene_lobby_default";
        public string SelectedTimeOfDay { get; private set; } = "morning";
        public string CurrentArtKey { get; private set; }
        public string LastMessage { get; private set; }
        public string LastError { get; private set; }

        public Button SetLobbyButton => _setLobbyButton;
        public IReadOnlyDictionary<string, Button> StageButtons => _stageButtons;
        public IReadOnlyDictionary<string, Button> CostumeButtons => _costumeButtons;

        private void Awake()
        {
            if (_canvasRoot == null) BuildUi();
        }

        public override void OnPush(object args)
        {
            base.OnPush(args);
            EnsurePresenter();
            if (_canvasRoot == null) BuildUi();
            if (_canvasRoot != null) _canvasRoot.SetActive(true);

            string initialChar = args as string;
            if (string.IsNullOrEmpty(initialChar))
            {
                initialChar = _core?.Player?.Lobby?.Character ?? "char04_elysia";
            }

            RefreshCharacterList();
            SelectCharacter(initialChar);
        }

        public override void OnResume()
        {
            base.OnResume();
            EnsurePresenter();
            RefreshCharacterList();
            if (!string.IsNullOrEmpty(SelectedCharId))
            {
                SelectCharacter(SelectedCharId);
            }
        }

        public override void OnPop()
        {
            base.OnPop();
            _choosingCostumeBackground = false;
            if (_canvasRoot != null) _canvasRoot.SetActive(false);
        }

        public override bool OnBackRequested()
        {
            return false;
        }

        public void Close()
        {
            if (GameServices.Navigator != null && GameServices.Navigator.CurrentScreen != null && ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
            {
                GameServices.Navigator.Pop();
            }
            else
            {
                if (_canvasRoot != null) _canvasRoot.SetActive(false);
            }
        }

        public void InitializeForTesting(GameCore core = null, WardrobePresenter presenter = null)
        {
            _core = core ?? GameServices.Core;
            _usesInstalledCore = presenter == null && ReferenceEquals(_core, GameServices.Core);
            _wardrobePresenter = presenter ?? new WardrobePresenter(_core);
            _wardrobePresenter.AttachView(this);
            RegisterServiceLifetime();
            if (_canvasRoot == null) BuildUi();
            if (_canvasRoot != null) _canvasRoot.SetActive(true);
            RefreshCharacterList();
        }

        private void EnsurePresenter()
        {
            if (_usesInstalledCore && GameServices.Core != null && !ReferenceEquals(_core, GameServices.Core))
            {
                _wardrobePresenter?.DetachView();
                _wardrobePresenter = null;
            }
            if (_wardrobePresenter == null)
            {
                _core = GameServices.Core;
                _usesInstalledCore = _core != null;
                if (_core != null)
                {
                    _wardrobePresenter = new WardrobePresenter(_core);
                    _wardrobePresenter.AttachView(this);
                    SelectedSceneId = _core.Player?.Lobby?.Scene;
                    RegisterServiceLifetime();
                }
            }
        }

        private void RegisterServiceLifetime()
        {
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;
            UnregisterCoreEvents();
            if (_core != null)
            {
                _subscribedCore = _core;
                _subscribedCore.Bus.Subscribe(OnDomainEventChanged);
            }
        }

        private void UnregisterCoreEvents()
        {
            if (_subscribedCore != null)
            {
                _subscribedCore.Bus.Unsubscribe(OnDomainEventChanged);
                _subscribedCore = null;
            }
        }

        private void OnDomainEventChanged(DomainEvent e)
        {
            if (e != null && e.Name == Ev.RatingChanged)
            {
                RefreshForRatingChange();
            }
        }

        public void RefreshForRatingChange()
        {
            if (_wardrobePresenter == null) return;
            RefreshCharacterList();
            if (!string.IsNullOrEmpty(SelectedCharId))
            {
                SelectCharacter(SelectedCharId);
            }
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
            _wardrobePresenter?.DetachView();
            _wardrobePresenter = null;
            _core = null;
            _usesInstalledCore = false;
            _choosingCostumeBackground = false;
            _displayedCostumeCharacter = null;
            SelectedCharId = null;
            CurrentArtKey = null;
            if (_portraitImage != null) _portraitImage.sprite = null;
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
            _wardrobePresenter?.DetachView();
        }

        public void SelectCharacter(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return;
            SelectedCharId = charId;
            EnsurePresenter();
            if (_wardrobePresenter == null) return;

            _wardrobePresenter.SelectCharacter(charId);
            HighlightSelectedCharCard(charId);
            RefreshCostumeBackgroundControls();
        }

        public void SelectPortraitStage(string stageId)
        {
            if (string.IsNullOrEmpty(SelectedCharId) || string.IsNullOrEmpty(stageId)) return;
            EnsurePresenter();
            if (_wardrobePresenter == null) return;

            SelectedStageId = stageId;
            _wardrobePresenter.SwitchPortraitStage(SelectedCharId, stageId);
        }

        public Result EquipCostume(string costumeId)
        {
            if (string.IsNullOrEmpty(SelectedCharId)) return Result.Fail("no_character_selected");
            EnsurePresenter();
            if (_wardrobePresenter == null) return Result.Fail("no_presenter");

            SelectedCostumeId = costumeId;
            return _wardrobePresenter.Equip(SelectedCharId, costumeId);
        }

        public void SelectTimeOfDay(string timeOfDay)
        {
            if (string.IsNullOrEmpty(timeOfDay)) return;
            SelectedTimeOfDay = timeOfDay.ToLowerInvariant();

            TimeOfDay tod = SelectedTimeOfDay switch
            {
                "morning" => TimeOfDay.Morning,
                "noon" or "afternoon" or "day" => TimeOfDay.Afternoon,
                "evening" => TimeOfDay.Evening,
                "night" => TimeOfDay.Night,
                _ => TimeOfDay.Morning
            };

            var lobby = FindAnyObjectByType<LobbyView>(FindObjectsInactive.Include);
            if (lobby != null)
            {
                lobby.SetTimeOfDayOverride(tod);
            }
            RefreshTimeOfDayButtons();
            RefreshLiveSceneBackdrop();
        }

        public void SelectScene(string sceneId)
        {
            SelectedSceneId = sceneId;
            if (_sceneStatusLabel != null)
            {
                _sceneStatusLabel.SetLocalized("ui.wardrobe.scene", Game.Core.Localization.LocalizedTextBinding.Key(sceneId == "scene_cafe" ? "ui.wardrobe.cafe" : "ui.wardrobe.observatory"));
            }
            RefreshSceneButtons();
            RefreshLiveSceneBackdrop();
        }

        private void RefreshLiveSceneBackdrop()
        {
            if (_liveBackdropImage == null) return;
            bool cafe = SelectedSceneId == "scene_cafe";
            string cacheKey = cafe ? "wardrobe_bg_cafe" : "wardrobe_bg_observatory";
            string[] candidates = cafe
                ? new[] { "Backgrounds/scene_cafe.png", "Backgrounds/spot_cafe.png" }
                : new[] { "Backgrounds/lobby_default.png", "Backgrounds/lobby_night.png" };
            Sprite sp = AssetService.ResolveStreamingSprite(cacheKey, candidates, new Vector2(0.5f, 0.5f), "[WardrobeView]");
            if (sp != null) _liveBackdropImage.sprite = sp;

            string cur = SelectedTimeOfDay;
            if (cur == "afternoon" || cur == "day") cur = "noon";
            Color tint = cur switch
            {
                "noon" => new Color(0.52f, 0.56f, 0.64f, 1f),
                "evening" => new Color(0.54f, 0.40f, 0.36f, 1f),
                "night" => new Color(0.30f, 0.36f, 0.52f, 1f),
                _ => new Color(0.46f, 0.50f, 0.60f, 1f)
            };
            _liveBackdropImage.color = tint;
        }

        // Circular celestial orbs for Morning / Noon / Evening / Night.
        private void RefreshTimeOfDayButtons()
        {
            string current = SelectedTimeOfDay;
            if (current == "afternoon" || current == "day") current = "noon";
            foreach (var kvp in _todButtons)
            {
                if (kvp.Value == null) continue;
                bool active = kvp.Key == current;
                Image img = kvp.Value.GetComponent<Image>();
                Color cCenter = kvp.Key switch
                {
                    "morning" => active ? new Color(0.95f, 0.72f, 0.32f, 0.96f) : new Color(0.14f, 0.16f, 0.24f, 0.84f),
                    "noon" => active ? new Color(0.28f, 0.74f, 0.96f, 0.96f) : new Color(0.12f, 0.16f, 0.26f, 0.84f),
                    "evening" => active ? new Color(0.92f, 0.46f, 0.38f, 0.96f) : new Color(0.16f, 0.13f, 0.22f, 0.84f),
                    _ => active ? new Color(0.42f, 0.48f, 0.92f, 0.96f) : new Color(0.09f, 0.12f, 0.22f, 0.84f)
                };
                Color cEdge = active ? Color.Lerp(cCenter, new Color(0.08f, 0.08f, 0.14f, 1f), 0.45f) : new Color(0.04f, 0.06f, 0.12f, 0.94f);
                UiComponents.StyleCircleMedallion(img, cCenter, cEdge,
                    active ? UiTheme.GoldBright : UiTheme.HairlineSubtle,
                    active ? new Color(1f, 0.96f, 0.82f, 0.62f) : new Color(1f, 1f, 1f, 0.14f), 96);
                Text lbl = kvp.Value.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.color = active ? Color.white : UiTheme.SlateSubtext;
                    lbl.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
                }
            }
        }

        private void RefreshSceneButtons()
        {
            bool cafe = SelectedSceneId == "scene_cafe";
            if (_sceneObsRim != null)
            {
                _sceneObsRim.sprite = UiTheme.GetSoftRoundedPanelSprite(Color.clear, Color.clear,
                    cafe ? new Color(0.78f, 0.86f, 1f, 0.32f) : UiTheme.GoldBright, 8, 128, cafe ? 1.5f : 2.6f);
            }
            if (_sceneCafeRim != null)
            {
                _sceneCafeRim.sprite = UiTheme.GetSoftRoundedPanelSprite(Color.clear, Color.clear,
                    cafe ? UiTheme.GoldBright : new Color(0.78f, 0.86f, 1f, 0.32f), 8, 128, cafe ? 2.6f : 1.5f);
            }
            if (_sceneObsCheck != null) _sceneObsCheck.SetActive(!cafe);
            if (_sceneCafeCheck != null) _sceneCafeCheck.SetActive(cafe);
        }

        // Thin chamfered outline-only rim (transparent interior) used for selection glow frames.
        private static Image AddOutlineFrame(Transform parent, string name, Color color, float outset, int chamfer, float thickness)
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-outset, -outset);
            rt.offsetMax = new Vector2(outset, outset);
            Image img = go.AddComponent<Image>();
            Color clear = new Color(color.r, color.g, color.b, 0f);
            img.sprite = UiTheme.GetChamferedSprite(clear, clear, color, chamfer, false, false);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f / Mathf.Max(0.25f, thickness);
            img.raycastTarget = false;
            return img;
        }

        public void OnClickSetAsLobby()
        {
            EnsurePresenter();
            if (string.IsNullOrEmpty(SelectedCharId) || _wardrobePresenter == null) return;
            _wardrobePresenter.SetAsLobbySecretary(SelectedCharId, SelectedSceneId);
        }

        // ---- IWardrobeView 實作 ----

        public void DisplayCharacter(string charId, string currentArtKey, IReadOnlyList<string> unlockedStages, IReadOnlyList<string> costumes)
        {
            SelectedCharId = charId;
            _displayedCostumeCharacter = charId;
            CurrentArtKey = currentArtKey;
            _currentUnlockedStages.Clear();
            if (unlockedStages != null) _currentUnlockedStages.AddRange(unlockedStages);
            _currentUnlockedCostumes.Clear();
            if (costumes != null) _currentUnlockedCostumes.AddRange(costumes);

            CharacterDef def = null;
            if (_core?.Master?.Characters != null) _core.Master.Characters.TryGetValue(charId, out def);
            string charName = ProceduralUiKit.ResolveCharacterName(charId, def);
            _charTitleLabel.SetLocalized("char/" + charId + ".name");

            // 構建立繪階段按鈕 (S1, S2, S3)
            RebuildStageButtons(def);

            // 構建服裝穿戴按鈕 (M2-4)
            RebuildCostumeButtons(charId);
            RefreshCostumeBackgroundControls();

            // 載入立繪圖片
            TryLoadPortrait(charId, currentArtKey);
            RefreshSceneButtons();
        }

        public void ShowSuccessMessage(string message)
        {
            LastMessage = message;
            LastError = null;
            if (_messageLabel != null)
            {
                _messageLabel.SetLocalizedRenderer(loc => "✔ " + Game.Core.Localization.UiFeedbackFormatter.Render(loc, message, true));
                _messageLabel.color = new Color(0.3f, 0.95f, 0.5f);
            }
        }

        public void ShowError(string message)
        {
            LastError = message;
            if (_messageLabel != null)
            {
                _messageLabel.SetLocalizedRenderer(loc => "⚠ " + Game.Core.Localization.UiFeedbackFormatter.Render(loc, message, false));
                _messageLabel.color = new Color(1f, 0.4f, 0.4f);
            }
        }

        // ---- UI 構建與刷新 ----

        private void BuildUi()
        {
            _canvasRoot = new GameObject("WardrobeCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = _canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            // 1. 即時場景光影實景背景（隨場景與晨晝夕夜即時變換）
            GameObject backdropGo = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "Backdrop", Vector2.zero, Vector2.one, new Color(0.03f, 0.05f, 0.10f, 1f));
            _liveBackdropImage = backdropGo.GetComponent<Image>();
            _liveBackdropImage.preserveAspect = false;
            _liveBackdropImage.raycastTarget = false;
            RefreshLiveSceneBackdrop();
            UiComponents.AddHorizontalScrim(backdropGo.transform, new Vector2(0f, 0f), new Vector2(0.32f, 1f),
                new Color(0.02f, 0.035f, 0.075f, 0.62f), new Color(0.02f, 0.035f, 0.075f, 0f), "LeftMist");
            UiComponents.AddHorizontalScrim(backdropGo.transform, new Vector2(0.58f, 0f), new Vector2(1f, 1f),
                new Color(0.02f, 0.035f, 0.075f, 0f), new Color(0.02f, 0.035f, 0.075f, 0.72f), "RightAtelierMist");
            UiComponents.AddVerticalScrim(backdropGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.16f),
                new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.56f), "BottomMist");

            // 2. 頂部無框浮動導航列
            GameObject topBar = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "TopBar", new Vector2(0f, 0.915f), new Vector2(1f, 1f), Color.white);
            UiComponents.StyleTopNavBar(topBar);
            _backButton = ProceduralUiKit.CreateButton(topBar.transform, "BackButton", "loc:ui.action.back", new Vector2(0.02f, 0.20f), new Vector2(0.115f, 0.80f), Close, Color.white, 17);
            UiComponents.StylePillButton(_backButton,
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f), 44, 160, 1.8f);
            Text topTitle = ProceduralUiKit.CreateText(topBar.transform, "Title", "loc:ui.wardrobe.title", new Vector2(0.138f, 0.15f), new Vector2(0.60f, 0.85f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            topTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(topTitle);

            // 3. 左側無框開放式角色清單（移除巨型方盒，圓弧角色膠囊直接懸浮於星光試衣間背景）
            GameObject rosterPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "RosterPanel", new Vector2(0.02f, 0.035f), new Vector2(0.250f, 0.895f), Color.clear);
            rosterPanel.GetComponent<Image>().raycastTarget = false;
            Text headerTxt = ProceduralUiKit.CreateText(rosterPanel.transform, "Header", "loc:ui.wardrobe.select", new Vector2(0.04f, 0.935f), new Vector2(0.94f, 0.985f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            headerTxt.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(headerTxt);

            GameObject scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D));
            scrollGo.transform.SetParent(rosterPanel.transform, false);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0.04f, 0.02f);
            scrollRt.anchorMax = new Vector2(0.96f, 0.92f);
            scrollRt.offsetMin = scrollRt.offsetMax = Vector2.zero;

            GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(scrollGo.transform, false);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = Vector2.zero;
            contentRt.anchoredPosition = Vector2.zero;

            VerticalLayoutGroup vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = true;
            // Let LayoutElement.preferredHeight drive card height (otherwise the 100px default sizeDelta leaks through).
            vlg.childControlHeight = true;
            vlg.childControlWidth = true;

            ContentSizeFitter csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            _charListContent = contentGo.transform;

            // 4. 中央無框滿版試衣攝影棚舞台（打破方框束縛，旋轉香檳金星象法陣）
            GameObject centerPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "CenterPanel", new Vector2(0.255f, 0.02f), new Vector2(0.650f, 0.91f), Color.clear);
            centerPanel.GetComponent<Image>().raycastTarget = false;
            UiComponents.AddHeroAstralBackdrop(centerPanel.transform, new Vector2(0.50f, 0.54f), 540f,
                new Color(0.95f, 0.82f, 0.48f, 0.45f), new Color(0.30f, 0.62f, 1f, 0.30f));
            // Drifting gold/cyan studio motes behind the showcase (PlayMode only; dormant in EditMode).
            UiAmbientParticles.Attach(centerPanel.transform,
                new Color(0.98f, 0.86f, 0.52f, 0.55f),
                new Color(0.42f, 0.82f, 1f, 0.45f), 14);

            GameObject pedGo = ProceduralUiKit.CreateUiObject("HoloPedestal", centerPanel.transform);
            ProceduralUiKit.ApplyStretch(pedGo.GetComponent<RectTransform>(), new Vector2(0.14f, 0.08f), new Vector2(0.86f, 0.18f));
            Image pedImg = pedGo.AddComponent<Image>();
            pedImg.sprite = UiTheme.GetRadialGlowSprite(new Color(0.95f, 0.82f, 0.48f, 0.36f));
            pedImg.raycastTarget = false;

            GameObject portraitGo = ProceduralUiKit.CreatePanel(centerPanel.transform, "Portrait", new Vector2(0.02f, 0.11f), new Vector2(0.98f, 0.98f), Color.clear);
            _portraitImage = portraitGo.GetComponent<Image>();
            _portraitImage.raycastTarget = false;
            portraitGo.AddComponent<UiHeroBreather>();

            // Soft floor fade so the showcase name plate reads cleanly over the pedestal glow.
            UiComponents.AddVerticalScrim(centerPanel.transform, new Vector2(0.10f, 0.0f), new Vector2(0.90f, 0.13f),
                new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.62f), "NameFloorScrim");
            UiComponents.AddDiamondDivider(centerPanel.transform, new Vector2(0.30f, 0.098f), new Vector2(0.70f, 0.112f), UiTheme.GoldHairline, "NameDivider");
            _charTitleLabel = ProceduralUiKit.CreateText(centerPanel.transform, "CharTitle", "", new Vector2(0.05f, 0.02f), new Vector2(0.95f, 0.095f), 36, UiTheme.GoldBright, TextAnchor.MiddleCenter);
            _charTitleLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_charTitleLabel, 0.95f);

            // 5. 右側無框精品時裝鑑賞欄（徹底消除醜陋巨型表單方盒與雜色長條，改採實圖預覽畫廊卡＋風景明信片＋圓形天象時段球）
            GameObject rightPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "RightPanel", new Vector2(0.645f, 0.025f), new Vector2(0.978f, 0.900f), Color.clear);
            rightPanel.GetComponent<Image>().raycastTarget = false;

            // Section 1: 立繪階段實圖預覽畫廊卡
            Text stHeader = ProceduralUiKit.CreateText(rightPanel.transform, "StageHeader", "loc:ui.wardrobe.stages", new Vector2(0.02f, 0.945f), new Vector2(0.98f, 0.988f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            stHeader.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(stHeader);
            GameObject stagesContainer = new GameObject("StagesContainer", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            stagesContainer.transform.SetParent(rightPanel.transform, false);
            RectTransform stRt = stagesContainer.GetComponent<RectTransform>();
            stRt.anchorMin = new Vector2(0.02f, 0.742f);
            stRt.anchorMax = new Vector2(0.98f, 0.938f);
            stRt.offsetMin = stRt.offsetMax = Vector2.zero;
            HorizontalLayoutGroup stHlg = stagesContainer.GetComponent<HorizontalLayoutGroup>();
            stHlg.spacing = 14f;
            stHlg.childAlignment = TextAnchor.MiddleLeft;
            stHlg.childForceExpandHeight = true;
            stHlg.childForceExpandWidth = true;
            stHlg.childControlHeight = true;
            stHlg.childControlWidth = true;
            _stageButtonsContainer = stagesContainer.transform;

            // Section 2: 造型服裝精品圖示卡
            _costumeHeader = ProceduralUiKit.CreateText(rightPanel.transform, "CostumeHeader", "loc:ui.wardrobe.costumes",
                new Vector2(0.02f, 0.680f), new Vector2(0.42f, 0.722f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            _costumeHeader.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_costumeHeader);
            _costumeBackgroundPicker = ProceduralUiKit.CreateButton(rightPanel.transform, "CostumeBackgroundPicker",
                "loc:ui.wardrobe.set_background", new Vector2(0.44f, 0.679f), new Vector2(0.69f, 0.730f),
                ToggleCostumeBackgroundPicker, Color.white, 14);
            UiComponents.StyleBlade(_costumeBackgroundPicker, UiTheme.BladeStyle.TacticalCyan, 10);
            _restoreSceneBackground = ProceduralUiKit.CreateButton(rightPanel.transform, "RestoreSceneBackground",
                "loc:ui.wardrobe.restore_scene", new Vector2(0.71f, 0.679f), new Vector2(0.98f, 0.730f),
                () => ApplyCostumeBackground(null), Color.white, 14);
            UiComponents.StyleBlade(_restoreSceneBackground, UiTheme.BladeStyle.ObsidianGlass, 10);
            RefreshCostumeBackgroundControls();
            GameObject costumesContainer = new GameObject("CostumesContainer", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            costumesContainer.transform.SetParent(rightPanel.transform, false);
            RectTransform cosRt = costumesContainer.GetComponent<RectTransform>();
            cosRt.anchorMin = new Vector2(0.02f, 0.518f);
            cosRt.anchorMax = new Vector2(0.98f, 0.672f);
            cosRt.offsetMin = cosRt.offsetMax = Vector2.zero;
            HorizontalLayoutGroup cosHlg = costumesContainer.GetComponent<HorizontalLayoutGroup>();
            cosHlg.spacing = 14f;
            cosHlg.childAlignment = TextAnchor.MiddleLeft;
            cosHlg.childForceExpandHeight = true;
            cosHlg.childForceExpandWidth = true;
            cosHlg.childControlHeight = true;
            cosHlg.childControlWidth = true;
            _costumeButtonsContainer = costumesContainer.transform;

            // Section 3: 大廳場景實景明信片雙卡（直接展示天文台與咖啡館實景縮圖）
            Text scHeader = ProceduralUiKit.CreateText(rightPanel.transform, "SceneHeader", "loc:ui.wardrobe.scenes", new Vector2(0.02f, 0.456f), new Vector2(0.98f, 0.498f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            scHeader.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(scHeader);
            _btnSceneObservatory = CreateScenePostcardButton(rightPanel.transform, "BtnScene1", "loc:ui.wardrobe.observatory",
                new[] { "Backgrounds/lobby_default.png", "Backgrounds/lobby_night.png" },
                new Vector2(0.02f, 0.298f), new Vector2(0.485f, 0.448f), () => SelectScene("scene_lobby_default"),
                out _sceneObsRim, out _sceneObsCheck);
            _btnSceneCafe = CreateScenePostcardButton(rightPanel.transform, "BtnScene2", "loc:ui.wardrobe.cafe",
                new[] { "Backgrounds/scene_cafe.png", "Backgrounds/spot_cafe.png" },
                new Vector2(0.515f, 0.298f), new Vector2(0.98f, 0.448f), () => SelectScene("scene_cafe"),
                out _sceneCafeRim, out _sceneCafeCheck);

            // 保留隱藏之 _sceneStatusLabel 契約節點（視覺改由實景卡片亮金框與勾章直接表達，移除生硬 SCENE: 除錯行）
            _sceneStatusLabel = ProceduralUiKit.CreateText(rightPanel.transform, "SceneStatus", "loc:ui.wardrobe.initial_scene", new Vector2(0.02f, 0.28f), new Vector2(0.5f, 0.30f), 12, Color.clear, TextAnchor.MiddleLeft);
            _sceneStatusLabel.gameObject.AddComponent<CanvasGroup>().alpha = 0f;

            // Section 4: 光影時段圓形天體光球軌（晨 / 晝 / 夕 / 夜）
            Text todHeader = ProceduralUiKit.CreateText(rightPanel.transform, "TodHeader", "loc:ui.wardrobe.time_of_day", new Vector2(0.02f, 0.236f), new Vector2(0.98f, 0.278f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            todHeader.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(todHeader);

            GameObject todRailGo = ProceduralUiKit.CreateUiObject("TodRail", rightPanel.transform);
            ProceduralUiKit.ApplyStretch(todRailGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.145f), new Vector2(0.98f, 0.232f));
            UiComponents.AddHorizontalScrim(todRailGo.transform, new Vector2(0.10f, 0.48f), new Vector2(0.90f, 0.52f),
                new Color(0.94f, 0.80f, 0.44f, 0.26f), new Color(0.94f, 0.80f, 0.44f, 0.26f), "CelestialRailLine");

            _todButtons["morning"] = CreateCelestialTodOrb(todRailGo.transform, "BtnTodMorning", "loc:ui.time.morning", 0.14f, () => SelectTimeOfDay("morning"));
            _todButtons["noon"] = CreateCelestialTodOrb(todRailGo.transform, "BtnTodNoon", "loc:ui.time.noon", 0.38f, () => SelectTimeOfDay("noon"));
            _todButtons["evening"] = CreateCelestialTodOrb(todRailGo.transform, "BtnTodEvening", "loc:ui.time.evening", 0.62f, () => SelectTimeOfDay("evening"));
            _todButtons["night"] = CreateCelestialTodOrb(todRailGo.transform, "BtnTodNight", "loc:ui.time.night", 0.86f, () => SelectTimeOfDay("night"));
            RefreshTimeOfDayButtons();
            RefreshSceneButtons();

            // Section 5: 尊榮帝金設為大廳秘書官主鍵＋柔和暖金光暈
            GameObject applyBloomGo = ProceduralUiKit.CreateUiObject("ApplyBloom", rightPanel.transform);
            ProceduralUiKit.ApplyStretch(applyBloomGo.GetComponent<RectTransform>(), new Vector2(0.00f, 0.025f), new Vector2(1.00f, 0.148f));
            Image applyBloomImg = applyBloomGo.AddComponent<Image>();
            applyBloomImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.40f, 0.34f));
            applyBloomImg.raycastTarget = false;

            _setLobbyButton = ProceduralUiKit.CreateButton(rightPanel.transform, "BtnSetLobby", "loc:ui.wardrobe.apply", new Vector2(0.04f, 0.052f), new Vector2(0.96f, 0.125f), OnClickSetAsLobby, Color.white, 21);
            UiComponents.StyleBlade(_setLobbyButton, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true);
            Text setLbl = _setLobbyButton.GetComponentInChildren<Text>();
            if (setLbl != null) setLbl.color = new Color(0.14f, 0.07f, 0.02f, 1f);

            // 提示訊息
            _messageLabel = ProceduralUiKit.CreateText(rightPanel.transform, "MessageLabel", "", new Vector2(0.04f, 0.006f), new Vector2(0.96f, 0.048f), 15, Color.green, TextAnchor.MiddleCenter);
            ProceduralUiKit.AddTextShadow(_messageLabel, 0.85f);
        }

        private Button CreateScenePostcardButton(
            Transform parent,
            string name,
            string labelLoc,
            string[] bgCandidates,
            Vector2 aMin,
            Vector2 aMax,
            Action onClick,
            out Image rimImage,
            out GameObject checkObj)
        {
            GameObject cardGo = ProceduralUiKit.CreateUiObject(name, parent);
            ProceduralUiKit.ApplyStretch(cardGo.GetComponent<RectTransform>(), aMin, aMax);
            Image baseImg = cardGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(baseImg, new Color(0.78f, 0.86f, 1f, 0.28f), 8, 0.90f);
            Button btn = cardGo.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            cardGo.AddComponent<UiButtonFx>();

            // 實景縮圖層
            GameObject maskGo = ProceduralUiKit.CreateUiObject("PhotoMask", cardGo.transform);
            ProceduralUiKit.ApplyStretch(maskGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 3f, 3f, 3f, 3f);
            maskGo.AddComponent<RectMask2D>();
            GameObject photoGo = ProceduralUiKit.CreateUiObject("Photo", maskGo.transform);
            ProceduralUiKit.StretchFull(photoGo.GetComponent<RectTransform>());
            Image photoImg = photoGo.AddComponent<Image>();
            photoImg.raycastTarget = false;
            Sprite bgSp = AssetService.ResolveStreamingSprite($"wardrobe_thumb_{name}", bgCandidates, new Vector2(0.5f, 0.5f), "[WardrobeView]");
            if (bgSp != null)
            {
                photoImg.sprite = bgSp;
                photoImg.color = Color.white;
            }
            else
            {
                photoImg.color = new Color(0.10f, 0.16f, 0.28f, 1f);
            }

            // 底部電影暗幕托字
            UiComponents.AddVerticalScrim(maskGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.58f),
                new Color(0.02f, 0.03f, 0.08f, 0f), new Color(0.02f, 0.03f, 0.08f, 0.86f), "CaptionScrim");

            Text titleLbl = ProceduralUiKit.CreateText(cardGo.transform, "Label", labelLoc, new Vector2(0.07f, 0.06f), new Vector2(0.93f, 0.36f), 17, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            titleLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(titleLbl, 0.95f);

            // 選中亮金圓勾章
            checkObj = ProceduralUiKit.CreateUiObject("ActiveCheck", cardGo.transform);
            RectTransform ckRt = checkObj.GetComponent<RectTransform>();
            ckRt.anchorMin = ckRt.anchorMax = new Vector2(1f, 1f);
            ckRt.pivot = new Vector2(1f, 1f);
            ckRt.anchoredPosition = new Vector2(-10f, -10f);
            ckRt.sizeDelta = new Vector2(26f, 26f);
            Image ckImg = checkObj.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(ckImg, UiTheme.ChampagneGold, UiTheme.AntiqueGold, Color.white, Color.clear, 64);
            ckImg.raycastTarget = false;
            Text ckTxt = ProceduralUiKit.CreateText(checkObj.transform, "Txt", "✓", Vector2.zero, Vector2.one, 14, new Color(0.16f, 0.07f, 0.02f), TextAnchor.MiddleCenter);
            ckTxt.fontStyle = FontStyle.Bold;

            // 外圍亮金／細銀邊框
            GameObject rimGo = ProceduralUiKit.CreateUiObject("ActiveRim", cardGo.transform);
            ProceduralUiKit.StretchFull(rimGo.GetComponent<RectTransform>());
            rimImage = rimGo.AddComponent<Image>();
            rimImage.type = Image.Type.Sliced;
            rimImage.raycastTarget = false;

            return btn;
        }

        private Button CreateCelestialTodOrb(Transform parent, string name, string labelLoc, float anchorX, Action onClick)
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(anchorX, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(64f, 64f);
            go.AddComponent<Image>();
            Button btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick());
            go.AddComponent<UiButtonFx>();

            Text lbl = ProceduralUiKit.CreateText(go.transform, "Text", labelLoc, Vector2.zero, Vector2.one, 18, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            lbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(lbl, 0.9f);
            return btn;
        }

        public void RefreshCharacterList()
        {
            if (_wardrobePresenter == null || _charListContent == null) return;
            var all = _wardrobePresenter.GetAllCharacters();

            foreach (var def in all)
            {
                CharacterState state = _wardrobePresenter.GetCharacterState(def.Id);
                bool owned = state != null;

                Button btn;
                if (!_charCardButtons.TryGetValue(def.Id, out btn))
                {
                    btn = CreateCharButton(def);
                    _charCardButtons[def.Id] = btn;
                }
                bool isSelected = def.Id == SelectedCharId;
                Color rarityColor = UiTheme.RarityColor(def.Rarity);
                UiComponents.StylePill(btn.image,
                    isSelected ? new Color(0.20f, 0.26f, 0.42f, 0.96f) : (owned ? new Color(0.11f, 0.16f, 0.28f, 0.88f) : new Color(0.06f, 0.08f, 0.14f, 0.78f)),
                    isSelected ? new Color(0.09f, 0.14f, 0.26f, 0.98f) : (owned ? new Color(0.05f, 0.08f, 0.16f, 0.94f) : new Color(0.035f, 0.045f, 0.085f, 0.84f)),
                    isSelected ? UiTheme.GoldBright : new Color(rarityColor.r, rarityColor.g, rarityColor.b, owned ? 0.52f : 0.24f),
                    76, 360, isSelected ? 2.2f : 1.5f);
            }
        }

        private Button CreateCharButton(CharacterDef def)
        {
            GameObject card = new GameObject("Card_" + def.Id, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            card.transform.SetParent(_charListContent, false);
            LayoutElement le = card.GetComponent<LayoutElement>();
            le.minHeight = 76f;
            le.preferredHeight = 76f;
            card.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 76f);

            Color rarityColor = UiTheme.RarityColor(def.Rarity);
            Image img = card.GetComponent<Image>();
            UiComponents.StylePill(img,
                new Color(0.11f, 0.16f, 0.28f, 0.88f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                new Color(rarityColor.r, rarityColor.g, rarityColor.b, 0.52f), 76, 360, 1.6f);
            card.AddComponent<UiButtonFx>();

            Button btn = card.GetComponent<Button>();
            string charId = def.Id;
            btn.onClick.AddListener(() => SelectCharacter(charId));

            // 圓形稀有度明亮棚拍底座（取代死黑角格）
            GameObject avOrbGo = ProceduralUiKit.CreateUiObject("AvatarOrb", card.transform);
            RectTransform avOrbRt = avOrbGo.GetComponent<RectTransform>();
            avOrbRt.anchorMin = avOrbRt.anchorMax = new Vector2(0f, 0.5f);
            avOrbRt.pivot = new Vector2(0.5f, 0.5f);
            avOrbRt.anchoredPosition = new Vector2(40f, 0f);
            avOrbRt.sizeDelta = new Vector2(58f, 58f);
            Image avOrbImg = avOrbGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(avOrbImg,
                Color.Lerp(Color.white, rarityColor, 0.35f),
                Color.Lerp(new Color(0.24f, 0.30f, 0.44f, 1f), rarityColor, 0.55f),
                rarityColor, new Color(1f, 1f, 1f, 0.45f), 96);
            avOrbImg.raycastTarget = false;

            Sprite bustSp = AssetService.ResolveStreamingSprite(
                $"wardrobe_bust_{def.Id}",
                new[] { $"Portraits/{def.Id}_bust.png", $"Portraits/{def.Id}.png" },
                new Vector2(0.5f, 0.5f),
                "[WardrobeView]");
            if (bustSp != null)
            {
                GameObject avGo = ProceduralUiKit.CreateUiObject("Avatar", card.transform);
                RectTransform avRt = avGo.GetComponent<RectTransform>();
                avRt.anchorMin = avRt.anchorMax = new Vector2(0f, 0.5f);
                avRt.pivot = new Vector2(0.5f, 0.5f);
                avRt.anchoredPosition = new Vector2(40f, 0f);
                avRt.sizeDelta = new Vector2(50f, 50f);
                Image avImg = avGo.AddComponent<Image>();
                avImg.sprite = bustSp;
                avImg.preserveAspect = true;
                avImg.raycastTarget = false;
            }

            Text nameLbl = ProceduralUiKit.CreateText(card.transform, "Label", "", new Vector2(0.23f, 0.1f), new Vector2(0.76f, 0.9f), 17, Color.white, TextAnchor.MiddleLeft);
            nameLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(nameLbl);
            nameLbl.SetLocalized("char/" + def.Id + ".name");

            string rarityTag = string.IsNullOrEmpty(def.Rarity) ? string.Empty : def.Rarity.ToUpperInvariant();
            Text rarityLbl = ProceduralUiKit.CreateText(card.transform, "RarityTag", rarityTag, new Vector2(0.76f, 0.1f), new Vector2(0.92f, 0.9f), 15, rarityColor, TextAnchor.MiddleRight);
            rarityLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(rarityLbl, 0.9f);
            return btn;
        }

        private void HighlightSelectedCharCard(string charId)
        {
            foreach (var kvp in _charCardButtons)
            {
                bool isSelected = kvp.Key == charId;
                bool owned = _wardrobePresenter != null && _wardrobePresenter.GetCharacterState(kvp.Key) != null;
                CharacterDef def = null;
                _core?.Master?.Characters?.TryGetValue(kvp.Key, out def);
                Color rarityColor = UiTheme.RarityColor(def?.Rarity);
                UiComponents.StylePill(kvp.Value.image,
                    isSelected ? new Color(0.20f, 0.26f, 0.42f, 0.96f) : (owned ? new Color(0.11f, 0.16f, 0.28f, 0.88f) : new Color(0.06f, 0.08f, 0.14f, 0.78f)),
                    isSelected ? new Color(0.09f, 0.14f, 0.26f, 0.98f) : (owned ? new Color(0.05f, 0.08f, 0.16f, 0.94f) : new Color(0.035f, 0.045f, 0.085f, 0.84f)),
                    isSelected ? UiTheme.GoldBright : new Color(rarityColor.r, rarityColor.g, rarityColor.b, owned ? 0.52f : 0.24f),
                    76, 360, isSelected ? 2.2f : 1.5f);
                kvp.Value.transform.localScale = Vector3.one;
                Text nameLbl = kvp.Value.transform.Find("Label")?.GetComponent<Text>();
                if (nameLbl != null)
                {
                    nameLbl.color = isSelected ? UiTheme.GoldBright : (owned ? Color.white : UiTheme.MutedText);
                }
            }
        }

        private void RebuildStageButtons(CharacterDef def)
        {
            if (_stageButtonsContainer == null) return;

            // 清理舊按鈕
            foreach (Transform child in _stageButtonsContainer)
            {
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            _stageButtons.Clear();

            List<string> stages = (def != null && def.PortraitStages != null && def.PortraitStages.Count > 0)
                ? def.PortraitStages
                : new List<string> { $"ps_{def?.Id}_s1", $"ps_{def?.Id}_s2", $"ps_{def?.Id}_s3" };

            string activeStageId = _wardrobePresenter?.GetCharacterState(def?.Id)?.PortraitStage;
            if (string.IsNullOrEmpty(activeStageId) && stages.Count > 0) activeStageId = stages[0];
            Color rarityCol = UiTheme.RarityColor(def?.Rarity);

            int index = 1;
            foreach (string stId in stages)
            {
                string stageId = stId;
                var stageDef = _core?.Master?.PortraitStages.GetOrNull(stageId);
                bool ratingAllowed = _core?.Rating == null || stageDef == null || _core.Rating.Allows(stageDef.Rating);
                bool unlocked = _currentUnlockedStages.Contains(stageId) || index == 1; // 預設 S1 一律開放
                bool selectable = unlocked && ratingAllowed;
                bool isActive = stageId == activeStageId;

                GameObject btnGo = new GameObject("BtnStage_" + stageId, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
                btnGo.transform.SetParent(_stageButtonsContainer, false);
                LayoutElement le = btnGo.GetComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                le.flexibleHeight = 1f;

                Image img = btnGo.GetComponent<Image>();
                UiComponents.StyleSoftPanel(img,
                    isActive ? UiTheme.GoldBright : (selectable ? UiTheme.GoldHairline : new Color(0.78f, 0.86f, 1f, 0.28f)),
                    8, selectable ? 0.92f : 0.80f);

                Button btn = btnGo.GetComponent<Button>();
                btn.interactable = selectable;
                btn.onClick.AddListener(() => SelectPortraitStage(stageId));
                if (selectable) btnGo.AddComponent<UiButtonFx>();

                // 階段實圖預覽畫框（棚拍柔亮漸層底＋該階段真實立繪縮圖；未解鎖採深曜石底拉開層次）
                GameObject frameGo = ProceduralUiKit.CreateUiObject("StageArtMask", btnGo.transform);
                ProceduralUiKit.ApplyStretch(frameGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 3f, 3f, 3f, 3f);
                frameGo.AddComponent<RectMask2D>();
                Image studioBg = frameGo.AddComponent<Image>();
                studioBg.sprite = UiTheme.GetSoftRoundedPanelSprite(
                    selectable ? Color.Lerp(new Color(0.24f, 0.30f, 0.44f, 0.86f), rarityCol, 0.34f) : new Color(0.08f, 0.11f, 0.19f, 0.92f),
                    new Color(0.05f, 0.08f, 0.15f, 0.96f),
                    Color.clear, 6, 128, 0f);
                studioBg.type = Image.Type.Sliced;
                studioBg.raycastTarget = false;

                string cid = def?.Id ?? SelectedCharId;
                Sprite stSp = AssetService.ResolveStreamingSprite(
                    $"wardrobe_stage_{cid}_s{index}",
                    new[] { $"Portraits/{cid}_s{index}.png", $"Portraits/{cid}_bust.png", $"Portraits/{cid}.png" },
                    new Vector2(0.5f, 0.5f), "[WardrobeView]");
                if (stSp != null)
                {
                    GameObject artGo = ProceduralUiKit.CreateUiObject("StagePortrait", frameGo.transform);
                    ProceduralUiKit.ApplyStretch(artGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.04f), new Vector2(0.98f, 1.00f));
                    Image artImg = artGo.AddComponent<Image>();
                    artImg.sprite = stSp;
                    artImg.preserveAspect = true;
                    artImg.color = selectable ? Color.white : new Color(0.48f, 0.52f, 0.62f, 0.55f);
                    artImg.raycastTarget = false;
                }

                // 底部細緻漸層托字
                UiComponents.AddVerticalScrim(frameGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.50f),
                    new Color(0.02f, 0.03f, 0.08f, 0f), new Color(0.02f, 0.03f, 0.08f, 0.90f), "FooterScrim");

                int stageNumber = index;
                Text stLbl = ProceduralUiKit.CreateText(btnGo.transform, "Label", "", new Vector2(0.07f, 0.06f), new Vector2(0.93f, 0.36f), 14,
                    isActive ? UiTheme.GoldBright : (unlocked ? UiTheme.IvoryText : UiTheme.SlateSubtext), TextAnchor.LowerLeft);
                stLbl.fontStyle = FontStyle.Bold;
                stLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                stLbl.verticalOverflow = VerticalWrapMode.Truncate;
                ProceduralUiKit.AddTextShadow(stLbl, 0.95f);
                stLbl.SetLocalizedRenderer(loc =>
                    {
                        string text = loc.Get("ui.wardrobe.stage", stageNumber, loc.Get(unlocked ? "ui.wardrobe.unlocked" : "ui.wardrobe.locked"));
                        if (!unlocked)
                        {
                            var condition = _core?.Master.PortraitStages.GetOrNull(stageId)?.Unlock;
                            if (condition != null)
                            {
                                var requirements = new List<string>();
                                foreach (var part in condition.Of ?? new List<Condition> { condition })
                                {
                                    if (part.Type == "char_level_gte") requirements.Add(loc.Get("ui.wardrobe.require_level", part.Value));
                                    else if (part.Type == "char_awaken_gte") requirements.Add(loc.Get("ui.wardrobe.require_awaken", part.Value));
                                }
                                if (requirements.Count > 0) text += "\n" + string.Join(" · ", requirements);
                            }
                        }
                        return text;
                    });

                if (isActive)
                {
                    GameObject activeRimGo = ProceduralUiKit.CreateUiObject("ActiveRim", btnGo.transform);
                    ProceduralUiKit.StretchFull(activeRimGo.GetComponent<RectTransform>());
                    Image activeRim = activeRimGo.AddComponent<Image>();
                    activeRim.sprite = UiTheme.GetSoftRoundedPanelSprite(Color.clear, Color.clear, UiTheme.GoldBright, 8, 128, 2.6f);
                    activeRim.type = Image.Type.Sliced;
                    activeRim.raycastTarget = false;
                }

                _stageButtons[stageId] = btn;
                index++;
            }
        }

        private void RefreshCostumeBackgroundControls()
        {
            if (_costumeBackgroundPicker == null) return;
            _costumeHeader.SetLocalized(_choosingCostumeBackground ? "ui.wardrobe.pick_background" : "ui.wardrobe.costumes");
            _costumeBackgroundPicker.GetComponentInChildren<Text>().SetLocalized(
                _choosingCostumeBackground ? "ui.wardrobe.cancel_background" : "ui.wardrobe.set_background");
            _costumeBackgroundPicker.interactable = _displayedCostumeCharacter != null;
            _restoreSceneBackground.interactable = _core?.Player.Lobby?.BackgroundCostume != null;
        }

        private void ToggleCostumeBackgroundPicker()
        {
            _choosingCostumeBackground = !_choosingCostumeBackground;
            RefreshCostumeBackgroundControls();
            RebuildCostumeButtons(_displayedCostumeCharacter);
        }

        private void ApplyCostumeBackground(string costumeId)
        {
            if (_core == null) return;
            if (costumeId != null)
            {
                var costume = _core.GetAvailableCostumeBackground(costumeId);
                var assets = GameServices.Assets;
                var art = costume == null ? null : assets?.LoadSprite(costume.Art.Stand);
                if (art == null || art == assets.Placeholder)
                {
                    ShowError("costume_background_unavailable");
                    return;
                }
            }
            Result result = _core.SetLobbyCostumeBackground(costumeId);
            if (!result.Ok)
            {
                ShowError(result.Error);
                return;
            }
            _choosingCostumeBackground = false;
            RefreshCostumeBackgroundControls();
            RebuildCostumeButtons(_displayedCostumeCharacter);
            ShowSuccessMessage(costumeId == null ? "SCENE_BACKGROUND_RESTORED" : "COSTUME_BACKGROUND_SET");
        }

        private void RebuildCostumeButtons(string charId)
        {
            if (charId == null || _costumeButtonsContainer == null || _wardrobePresenter == null) return;

            foreach (Transform child in _costumeButtonsContainer)
            {
                if (Application.isPlaying) Destroy(child.gameObject);
                else DestroyImmediate(child.gameObject);
            }
            _costumeButtons.Clear();

            var costumes = _wardrobePresenter.GetCostumesForCharacter(charId);
            string activeCostume = _wardrobePresenter.GetCharacterState(charId)?.Costume;
            int cosIdx = 0;
            foreach (var cos in costumes)
            {
                string cid = cos.Id;
                bool ratingAllowed = _core?.Rating == null || _core.Rating.Allows(cos.Rating);
                bool unlocked = _currentUnlockedCostumes.Contains(cid) && ratingAllowed;
                bool isEquipped = (!string.IsNullOrEmpty(activeCostume) && activeCostume == cid) || (string.IsNullOrEmpty(activeCostume) && cosIdx == 0 && unlocked);

                GameObject btnGo = new GameObject("BtnCostume_" + cid, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
                btnGo.transform.SetParent(_costumeButtonsContainer, false);
                LayoutElement le = btnGo.GetComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                le.flexibleHeight = 1f;

                Image img = btnGo.GetComponent<Image>();
                UiComponents.StyleSoftPanel(img,
                    isEquipped ? UiTheme.GoldBright : (unlocked ? new Color(0.76f, 0.54f, 1f, 0.58f) : new Color(0.78f, 0.86f, 1f, 0.28f)),
                    14, unlocked ? 0.90f : 0.78f);

                Button btn = btnGo.GetComponent<Button>();

                // 左側精巧服裝立繪縮圖窗
                GameObject thumbFrame = ProceduralUiKit.CreateUiObject("CostumeThumb", btnGo.transform);
                ProceduralUiKit.ApplyStretch(thumbFrame.GetComponent<RectTransform>(), new Vector2(0.04f, 0.08f), new Vector2(0.36f, 0.92f));
                thumbFrame.AddComponent<RectMask2D>();
                Image thumbBg = thumbFrame.AddComponent<Image>();
                thumbBg.sprite = UiTheme.GetSoftRoundedPanelSprite(
                    unlocked ? new Color(0.24f, 0.22f, 0.36f, 0.90f) : new Color(0.09f, 0.11f, 0.18f, 0.92f),
                    new Color(0.06f, 0.08f, 0.15f, 0.96f),
                    isEquipped ? UiTheme.GoldHairline : new Color(0.78f, 0.86f, 1f, 0.24f), 8, 96, 1.4f);
                thumbBg.type = Image.Type.Sliced;
                thumbBg.raycastTarget = false;

                string[] cosCandidates = cosIdx == 0
                    ? new[] { $"Portraits/{charId}_bust.png", $"Portraits/{charId}_s1.png", $"Portraits/{charId}.png" }
                    : new[] { $"Portraits/{charId}_outfit2.png", $"Portraits/{charId}_s2.png", $"Portraits/{charId}_bust.png" };
                var assets = GameServices.Assets;
                Sprite cosSp = ratingAllowed && !string.IsNullOrEmpty(cos.Art?.Stand) ? assets?.LoadSprite(cos.Art.Stand) : null;
                bool canUseBackground = cosSp != null && cosSp != assets?.Placeholder
                    && _core?.GetAvailableCostumeBackground(cid) != null;
                bool isBackground = canUseBackground && cid == _core.Player.Lobby?.BackgroundCostume;
                btn.interactable = _choosingCostumeBackground ? canUseBackground : unlocked && !cos.CollectionOnly;
                btn.onClick.AddListener(() =>
                {
                    if (_choosingCostumeBackground) ApplyCostumeBackground(cid);
                    else EquipCostume(cid);
                });
                if (btn.interactable) btnGo.AddComponent<UiButtonFx>();

                if (ratingAllowed && !cos.CollectionOnly && (cosSp == null || cosSp == assets?.Placeholder))
                    cosSp = AssetService.ResolveStreamingSprite($"wardrobe_cos_{charId}_{cosIdx}", cosCandidates, new Vector2(0.5f, 0.5f), "[WardrobeView]");
                if (cos.CollectionOnly)
                {
                    Text preview = ProceduralUiKit.CreateText(thumbFrame.transform, "PreviewPending", "loc:ui.wardrobe.art_pending",
                        new Vector2(.08f, .10f), new Vector2(.92f, .90f), 13, UiTheme.SlateSubtext, TextAnchor.MiddleCenter);
                    preview.resizeTextForBestFit = true;
                    preview.resizeTextMinSize = 9;
                    preview.resizeTextMaxSize = 13;
                }
                else if (cosSp != null && cosSp != assets?.Placeholder)
                {
                    GameObject cArtGo = ProceduralUiKit.CreateUiObject("Art", thumbFrame.transform);
                    ProceduralUiKit.StretchFull(cArtGo.GetComponent<RectTransform>(), 2f);
                    Image cArtImg = cArtGo.AddComponent<Image>();
                    cArtImg.sprite = cosSp;
                    cArtImg.preserveAspect = true;
                    cArtImg.color = unlocked ? Color.white : new Color(0.52f, 0.56f, 0.66f, 0.55f);
                    cArtImg.raycastTarget = false;
                }

                // 右側造型名稱＋精緻狀態膠囊
                Text cosLbl = ProceduralUiKit.CreateText(btnGo.transform, "Label", "", new Vector2(0.40f, 0.57f), new Vector2(0.95f, 0.92f), 16,
                    isEquipped ? UiTheme.GoldBright : (unlocked ? UiTheme.IvoryText : UiTheme.SlateSubtext), TextAnchor.MiddleLeft);
                cosLbl.fontStyle = FontStyle.Bold;
                cosLbl.horizontalOverflow = HorizontalWrapMode.Wrap;
                cosLbl.verticalOverflow = VerticalWrapMode.Truncate;
                cosLbl.resizeTextForBestFit = true;
                cosLbl.resizeTextMinSize = 10;
                cosLbl.resizeTextMaxSize = 16;
                ProceduralUiKit.AddTextShadow(cosLbl, 0.9f);
                cosLbl.SetLocalized("costume/" + cid + ".name");
                if (cos.PermanentBonus != null)
                {
                    var bonus = cos.PermanentBonus;
                    Text bonusLabel = ProceduralUiKit.CreateText(btnGo.transform, "PermanentBonus", "",
                        new Vector2(.40f, .28f), new Vector2(.97f, .58f), 13, UiTheme.TacticalCyan, TextAnchor.MiddleLeft);
                    bonusLabel.resizeTextForBestFit = true;
                    bonusLabel.resizeTextMinSize = 9;
                    bonusLabel.resizeTextMaxSize = 13;
                    bonusLabel.SetLocalized("ui.wardrobe.permanent_bonus_short", bonus.HpPct, bonus.AtkPct, bonus.SkillPct);
                }

                GameObject tagGo = ProceduralUiKit.CreateUiObject("StatusTag", btnGo.transform);
                ProceduralUiKit.ApplyStretch(tagGo.GetComponent<RectTransform>(), new Vector2(0.40f, 0.08f), new Vector2(0.94f, 0.28f));
                Image tagImg = tagGo.AddComponent<Image>();
                UiComponents.StylePill(tagImg,
                    unlocked ? new Color(0.10f, 0.24f, 0.34f, 0.90f) : new Color(0.08f, 0.10f, 0.16f, 0.85f),
                    unlocked ? new Color(0.05f, 0.14f, 0.22f, 0.94f) : new Color(0.04f, 0.06f, 0.10f, 0.90f),
                    isEquipped ? UiTheme.GoldBright : (unlocked ? new Color(0.32f, 0.84f, 1f, 0.60f) : UiTheme.HairlineSubtle),
                    28, 120, 1.3f);
                tagImg.raycastTarget = false;

                Text tagTxt = ProceduralUiKit.CreateText(tagGo.transform, "Txt", "", Vector2.zero, Vector2.one, 12,
                    isEquipped ? UiTheme.GoldBright : (unlocked ? UiTheme.TacticalCyan : UiTheme.MutedText), TextAnchor.MiddleCenter);
                tagTxt.fontStyle = FontStyle.Bold;
                if (isBackground)
                    tagTxt.SetLocalized("ui.wardrobe.background_selected");
                else if (_choosingCostumeBackground && canUseBackground)
                    tagTxt.SetLocalized("ui.wardrobe.use_background");
                else if (!unlocked && ratingAllowed && cos.Unlock?.Type == "affection_gte")
                    tagTxt.SetLocalized("ui.wardrobe.unlock_affection", cos.Unlock.Value);
                else
                    tagTxt.SetLocalized(!unlocked ? "ui.wardrobe.not_owned" :
                        cos.CollectionOnly ? "ui.wardrobe.collected" : "ui.wardrobe.wearable");

                _costumeButtons[cid] = btn;
                cosIdx++;
            }
        }

        private void TryLoadPortrait(string charId, string artKey)
        {
            if (_portraitImage == null) return;
            _portraitImage.preserveAspect = true;
            if (string.IsNullOrEmpty(artKey))
            {
                _portraitImage.sprite = ProceduralUiKit.GetSilhouetteSprite(360, 500);
                _portraitImage.color = Color.white;
                return;
            }
            var assets = GameServices.Assets;
            if (assets?.Catalog != null && assets.Catalog.TryGet(artKey, out var entry))
            {
                var policy = _core?.Rating ?? assets.Rating;
                bool allowed = policy.Allows(entry.Rating) && assets.Rating.Allows(entry.Rating) && !entry.IsPlaceholder;
                if (!allowed)
                {
                    _portraitImage.sprite = assets.Placeholder;
                    _portraitImage.color = Color.white;
                    return;
                }
            }

            Sprite sp = null;
            if (assets != null && artKey.StartsWith("char/", StringComparison.Ordinal))
            {
                Sprite loaded = assets.LoadSprite(artKey);
                if (loaded != null && loaded != assets.Placeholder) sp = loaded;
            }
            if (sp == null)
            {
                IReadOnlyList<string> candidates = artKey.StartsWith("char/", StringComparison.Ordinal)
                    ? AssetService.MapKeyToStreamingCandidates(artKey, out _)
                    : new[] { $"Portraits/{charId}_s1.png", $"Portraits/{charId}.png" };
                string cacheKey = !string.IsNullOrEmpty(artKey) ? $"portrait_{artKey}" : $"portrait_{charId}";
                sp = AssetService.ResolveStreamingSprite(cacheKey, candidates, new Vector2(0.5f, 0.5f), "[WardrobeView]");
            }
            _portraitImage.sprite = sp != null ? UiTheme.FeatherCroppedEdges(sp, 0, featherBottom: true) : ProceduralUiKit.GetSilhouetteSprite(360, 500);
            _portraitImage.color = Color.white;
        }
    }
}
