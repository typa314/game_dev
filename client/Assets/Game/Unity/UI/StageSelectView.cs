using System.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.MasterData;
using Game.Domain.Player;
using Game.Unity;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 正式 UGUI 關卡星圖選擇與戰前編隊整備畫面 (依據 design/14_ui_screens.md §3、OPT-3、M2-1 與 M2-7 規劃)。
    /// 支援章節切換分頁 (Chapter 1 / Chapter 2)、關卡選擇、敵方主堡特性警示膠囊
    /// （如震波擊退、遠程免疫、範圍免疫）、三星作戰條件一覽、首通獎勵預覽、1~10 人戰前快速編隊與多語系動態切換。
    /// </summary>
    [DisallowMultipleComponent]
    public class StageSelectView : UnityScreenBase, IStageSelectView
    {
        public override string ScreenId => "Screen_StageSelect";
        public override Selectable DefaultFocus => _btnStartBattle;

        [Header("頂部戰術列")]
        [SerializeField] private Button _btnBack;
        [SerializeField] private Text _btnBackText;
        [SerializeField] private Text _titleText;
        [SerializeField] private Text _subTitleText;
        [SerializeField] private Text _goldText;
        [SerializeField] private Text _gemText;
        [SerializeField] private Text _staminaText;

        [Header("戰役星圖章節分頁與動態航路節點")]
        [SerializeField] private Transform _chapterTabRoot;
        [SerializeField] private Text _chapterStarsText;
        [SerializeField] private Image _chapterStarsFill;
        [SerializeField] private Transform _stageListRoot;
        private readonly List<GameObject> _chapterTabItems = new List<GameObject>();
        private readonly List<GameObject> _stageButtonItems = new List<GameObject>();
        private readonly List<GameObject> _routeLineItems = new List<GameObject>();

        [Header("右上選中關卡作戰情資")]
        [SerializeField] private Image _worldBackdropImage;
        [SerializeField] private Image _stagePreviewImage;
        [SerializeField] private Text _briefingEyebrowText;
        [SerializeField] private Text _selectedStageTitleText;
        [SerializeField] private Text _enemyBaseHpText;
        [SerializeField] private GameObject _threatBadgeRoot;
        [SerializeField] private Text _threatBadgeText;
        [SerializeField] private Image _threatBadgeBg;
        [SerializeField] private Text _starConditionsText;
        [SerializeField] private Text _rewardsText;
        [SerializeField] private Image _rewardTileIconImage;
        [SerializeField] private Text _rewardTileCountText;

        [Header("右下出戰編隊整備區與主堡強化")]
        [SerializeField] private Text _teamCountText;
        [SerializeField] private Text _rosterHintText;
        [SerializeField] private GameObject _rosterScrollArrow;
        [SerializeField] private Transform _rosterGridRoot;
        private readonly List<Image> _squadSlotPips = new List<Image>();
        private Text _startStatus;
        [SerializeField] private Button _btnStartBattle;
        [SerializeField] private Text _btnStartBattleText;
        [SerializeField] private Text _baseLevelText;
        [SerializeField] private Text _baseHpText;
        [SerializeField] private Image _baseLevelFillImage;
        [SerializeField] private Text _baseProgressPctText;
        [SerializeField] private Button _btnUpgradeBase;
        [SerializeField] private Text _btnUpgradeBaseText;
        private readonly List<GameObject> _rosterCardItems = new List<GameObject>();

        public Button UpgradeBaseButton => _btnUpgradeBase;
        public Text BaseLevelText => _baseLevelText;
        public Text BaseHpText => _baseHpText;

        [Header("Toast 浮動提示")]
        [SerializeField] private GameObject _toastRoot;
        [SerializeField] private Text _toastText;
        [SerializeField] private CanvasGroup _toastCanvasGroup;

        // Presenter & State
        private StageSelectPresenter _presenter;
        public StageSelectPresenter Presenter => _presenter;
        public int CurrentChapter => _presenter != null ? _presenter.CurrentChapter : 1;
        public string SelectedStageId => _presenter?.SelectedStageId;
        public int DisplayedStageCount => _stageButtonItems.Count;
        public string TitleText => _titleText != null ? _titleText.text : string.Empty;

        private LobbyView _lobbyView;
        private bool _isInitialized;
        private GameCore _core;
        private bool _usesInstalledCore;
        private Game.Core.Localization.ILocalizationService _subscribedLocalization;
        private Coroutine _toastCoroutine;

        private void Awake()
        {
            EnsureUIHierarchy();
        }

        private void Start()
        {
            InitPresenterIfReady();
            SubscribeLocalization();
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnsubscribeLocalization();
            _presenter?.DetachView();
        }

        private void OnEnable() { InitPresenterIfReady(); SubscribeLocalization(); }
        private void OnDisable() { UnsubscribeLocalization(); }

        private void Update()
        {
            InitPresenterIfReady();
            SubscribeLocalization();
            UiNavigationInput.RouteLegacyEscape(this);

        }

        public void InitializeForTesting(GameCore core)
        {
            EnsureUIHierarchy();
            Initialize(core);
            SubscribeLocalization();
        }

        public void Initialize(GameCore core)
        {
            if (core == null) return;
            _presenter?.DetachView();
            _core = core;
            _usesInstalledCore = ReferenceEquals(core, GameServices.Core);
            _presenter = new StageSelectPresenter(core);
            _presenter.AttachView(this);
            _presenter.Initialize();
            _isInitialized = true;
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;

            SubscribeLocalization();
            RefreshCurrencies();
            ApplyLocalizedTexts();
        }

        private void SubscribeLocalization()
        {
            if (ReferenceEquals(_subscribedLocalization, GameServices.Localization)) return;
            UnsubscribeLocalization();
            _subscribedLocalization = GameServices.Localization;
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged += OnLocaleChanged;
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnsubscribeLocalization();
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            _usesInstalledCore = false;
            _isInitialized = false;
            _toastCoroutine = null;
            if (_toastRoot != null) _toastRoot.SetActive(false);
            gameObject.SetActive(false);
        }

        private void UnsubscribeLocalization()
        {
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged -= OnLocaleChanged;
            _subscribedLocalization = null;
        }

        private void OnLocaleChanged(string newLocale)
        {
            ApplyLocalizedTexts();
            _presenter?.Refresh();
        }

        public void ApplyLocalizedTexts()
        {
            if (_titleText != null)
            {
                _titleText.SetLocalized("ui.stage.heading");
            }

            if (_subTitleText != null)
            {
                int ch = CurrentChapter;
                _subTitleText.SetLocalized("ui.stage.subtitle", ch);
            }

            if (_btnBackText != null)
            {
                _btnBackText.SetLocalized("ui.action.back");
            }

            if (_btnStartBattleText != null)
            {
                _btnStartBattleText.SetLocalized("ui.stage.launch");
            }
        }

        private void InitPresenterIfReady()
        {
            if (_isInitialized && (!_usesInstalledCore || GameServices.Core == null || ReferenceEquals(_core, GameServices.Core))) return;
            if (GameServices.IsReady && GameServices.Core != null)
            {
                Initialize(GameServices.Core);
            }
        }

        public void Open(LobbyView lobby = null)
        {
            _lobbyView = lobby;
            EnsureUIHierarchy();
            gameObject.SetActive(true);
            if (_canvas != null) _canvas.enabled = true;

            InitPresenterIfReady();
            SubscribeLocalization();
            _presenter?.Refresh();
            RefreshCurrencies();
            ApplyLocalizedTexts();
        }

        public void Close()
        {
            if (GameServices.Navigator != null && ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
            {
                GameServices.Navigator.Pop();
                return;
            }

            if (_toastCoroutine != null)
            {
                StopCoroutine(_toastCoroutine);
                _toastCoroutine = null;
            }
            if (_toastRoot != null) _toastRoot.SetActive(false);

            gameObject.SetActive(false);
            if (_canvas != null) _canvas.enabled = false;

            if (_lobbyView != null)
            {
                _lobbyView.gameObject.SetActive(true);
                _lobbyView.RefreshPlayerHeader();
            }
        }

        public override void OnPush(object args)
        {
            base.OnPush(args);
            if (args is LobbyView lobby)
            {
                _lobbyView = lobby;
            }
            Open(_lobbyView);
        }

        public override void OnPop()
        {
            base.OnPop();
            if (_toastCoroutine != null)
            {
                StopCoroutine(_toastCoroutine);
                _toastCoroutine = null;
            }
            if (_toastRoot != null) _toastRoot.SetActive(false);
        }

        public override bool OnBackRequested()
        {
            if (_toastRoot != null && _toastRoot.activeSelf)
            {
                _toastRoot.SetActive(false);
                return true;
            }

            return false;
        }

        public void RefreshCurrencies()
        {
            GameCore core = _core ?? GameServices.Core;
            if (core?.Player == null) return;
            PlayerState player = core.Player;
            long gold = player.ItemCount("gold");
            long gem = player.ItemCount("gem");
            int stamina = player.Encounter?.Stamina ?? 5;
            int maxStamina = core.Master?.Config?.Encounter?.StaminaMax ?? 5;

            if (_goldText != null) _goldText.SetUiText($"{gold:N0}");
            if (_gemText != null) _gemText.SetUiText($"{gem:N0}");
            if (_staminaText != null) _staminaText.SetUiText($"{stamina}/{maxStamina}");
        }

        public bool SelectChapter(int chapter)
        {
            if (_presenter == null) return false;
            return _presenter.SelectChapter(chapter);
        }

        private void RefreshChapterTabs()
        {
            if (_chapterTabRoot == null) return;

            foreach (var go in _chapterTabItems)
            {
                if (go != null) SafeDestroy(go);
            }
            _chapterTabItems.Clear();

            IReadOnlyList<int> chapters = _presenter != null ? _presenter.GetChapters() : new List<int> { 1, 2 };
            int curChapter = CurrentChapter;
            Font font = ProceduralUiKit.GetDefaultFont();

            for (int i = 0; i < chapters.Count; i++)
            {
                int ch = chapters[i];
                bool isSelected = ch == curChapter;

                var tabGo = ProceduralUiKit.CreateUiObject($"ChapterTab_{ch}", _chapterTabRoot);
                var tabRt = tabGo.GetComponent<RectTransform>();
                tabRt.sizeDelta = new Vector2(128, 42);

                var img = tabGo.AddComponent<Image>();
                img.sprite = isSelected
                    ? GetSmoothPillSprite(new Color(1f, 0.88f, 0.46f, 1f), new Color(0.86f, 0.54f, 0.10f, 1f), new Color(1f, 0.97f, 0.80f, 0.96f), 42, 160, 2.0f)
                    : GetSmoothPillSprite(new Color(0.12f, 0.18f, 0.32f, 0.88f), new Color(0.06f, 0.10f, 0.20f, 0.92f), new Color(0.70f, 0.82f, 0.98f, 0.50f), 42, 160, 1.6f);
                img.type = Image.Type.Sliced;
                img.color = Color.white;

                var btn = tabGo.AddComponent<Button>();
                btn.gameObject.AddComponent<UiButtonFx>();
                int capturedCh = ch;
                btn.onClick.AddListener(() => SelectChapter(capturedCh));

                var txtGo = ProceduralUiKit.CreateUiObject("Txt", tabGo.transform);
                ProceduralUiKit.StretchFull(txtGo.GetComponent<RectTransform>());
                var txt = txtGo.AddComponent<Text>();
                txt.font = font;
                txt.fontSize = 16;
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.color = isSelected ? new Color(0.14f, 0.07f, 0.02f, 1f) : new Color(0.86f, 0.92f, 1f, 0.94f);
                txt.SetLocalized("ui.stage.chapter", ch);

                _chapterTabItems.Add(tabGo);
            }
        }

        #region IStageSelectView 實作

        private static void SafeDestroy(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying)
            {
                if (obj is GameObject go)
                {
                    go.SetActive(false);
                    go.transform.SetParent(null, false);
                }
                Destroy(obj);
            }
            else
            {
                DestroyImmediate(obj);
            }
        }

        public void DisplayStages(IReadOnlyList<StageSummaryItem> stages, string selectedStageId)
        {
            if (_stageListRoot == null || stages == null) return;

            RefreshChapterTabs();
            ApplyLocalizedTexts();

            // 清理舊節點與航路線
            foreach (var go in _stageButtonItems)
            {
                if (go != null) SafeDestroy(go);
            }
            _stageButtonItems.Clear();
            foreach (var go in _routeLineItems)
            {
                if (go != null) SafeDestroy(go);
            }
            _routeLineItems.Clear();

            Font font = ProceduralUiKit.GetDefaultFont();
            int count = stages.Count;

            // 更新章節星級總進度膠囊 (★ earned / total)；即使章節尚無關卡也要同步歸零避免殘留上一章進度
            int earnedChapterStars = 0;
            int totalChapterStars = count * 3;
            for (int i = 0; i < count; i++) earnedChapterStars += Math.Max(0, Math.Min(3, stages[i].Stars));
            if (_chapterStarsText != null)
            {
                _chapterStarsText.SetUiText($"★ {earnedChapterStars} / {totalChapterStars}");
            }
            if (_chapterStarsFill != null)
            {
                float ratio = totalChapterStars > 0 ? Mathf.Clamp01((float)earnedChapterStars / totalChapterStars) : 0f;
                var rt = _chapterStarsFill.rectTransform;
                rt.anchorMin = Vector2.zero;
                rt.anchorMax = new Vector2(ratio, 1f);
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            if (count == 0) return;

            // 依章節關卡數計算全寬開放式星圖上的戰術航路座標與名牌朝向（橫跨整張 1920px 城塞海景，中段高點名牌上置、兩側下置零重疊）
            var nodeAnchors = new Vector2[count];
            var plateAbove = new bool[count];
            if (count == 1)
            {
                nodeAnchors[0] = new Vector2(0.50f, 0.50f);
                plateAbove[0] = false;
            }
            else if (count == 2)
            {
                nodeAnchors[0] = new Vector2(0.28f, 0.42f);
                nodeAnchors[1] = new Vector2(0.72f, 0.58f);
                plateAbove[0] = false;
                plateAbove[1] = true;
            }
            else if (count == 3)
            {
                nodeAnchors[0] = new Vector2(0.20f, 0.36f);
                nodeAnchors[1] = new Vector2(0.50f, 0.66f);
                nodeAnchors[2] = new Vector2(0.80f, 0.44f);
                plateAbove[0] = false;
                plateAbove[1] = true;
                plateAbove[2] = false;
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    float t = (float)i / Math.Max(1, count - 1);
                    float ax = Mathf.Lerp(0.12f, 0.88f, t);
                    float ay = 0.50f + Mathf.Sin(t * Mathf.PI * 1.5f) * 0.22f;
                    nodeAnchors[i] = new Vector2(ax, ay);
                    plateAbove[i] = ay > 0.56f;
                }
            }

            // 1. 繪製節點間的星圖戰術航路（全寬 0.02..0.98 => 1843.2f, y 0.258..0.855 => 644.76f）
            const float refMapW = 1843.2f;
            const float refMapH = 644.76f;
            const float beaconOffsetMag = 28.44f; // |0.68 - 0.50| * 158
            for (int i = 0; i < count - 1; i++)
            {
                bool legUnlocked = stages[i].IsUnlocked && stages[i + 1].IsUnlocked;
                bool legTouchesSelected = stages[i].StageId == selectedStageId || stages[i + 1].StageId == selectedStageId;
                Vector2 a = nodeAnchors[i];
                Vector2 b = nodeAnchors[i + 1];
                float offA = plateAbove[i] ? -beaconOffsetMag : beaconOffsetMag;
                float offB = plateAbove[i + 1] ? -beaconOffsetMag : beaconOffsetMag;
                Vector2 pA = new Vector2(a.x * refMapW, a.y * refMapH + offA);
                Vector2 pB = new Vector2(b.x * refMapW, b.y * refMapH + offB);
                Vector2 delta = pB - pA;
                float dist = delta.magnitude;
                float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
                Vector2 midPx = (pA + pB) * 0.5f;
                Vector2 midAnchor = new Vector2(midPx.x / refMapW, midPx.y / refMapH);
                float usableLen = Mathf.Max(24f, dist - 108f);

                if (legUnlocked)
                {
                    var lineGo = ProceduralUiKit.CreateUiObject($"RouteLine_{i}_{i + 1}", _stageListRoot);
                    var lineRt = lineGo.GetComponent<RectTransform>();
                    lineRt.anchorMin = lineRt.anchorMax = midAnchor;
                    lineRt.pivot = new Vector2(0.5f, 0.5f);
                    lineRt.anchoredPosition = Vector2.zero;
                    lineRt.sizeDelta = new Vector2(usableLen, 2.8f);
                    lineRt.localRotation = Quaternion.Euler(0f, 0f, angle);

                    var glowGo = ProceduralUiKit.CreateUiObject($"RouteGlow_{i}_{i + 1}", lineGo.transform);
                    var glowRt = glowGo.GetComponent<RectTransform>();
                    glowRt.anchorMin = Vector2.zero;
                    glowRt.anchorMax = Vector2.one;
                    glowRt.offsetMin = new Vector2(0f, -5f);
                    glowRt.offsetMax = new Vector2(0f, 5f);
                    var glowImg = glowGo.AddComponent<Image>();
                    glowImg.sprite = UiTheme.GetHorizontalScrimSprite(
                        new Color(1f, 0.86f, 0.45f, 0.30f),
                        new Color(0.32f, 0.86f, 1f, 0.24f));
                    glowImg.raycastTarget = false;

                    var coreGo = ProceduralUiKit.CreateUiObject("Core", lineGo.transform);
                    ProceduralUiKit.StretchFull(coreGo.GetComponent<RectTransform>());
                    var coreImg = coreGo.AddComponent<Image>();
                    coreImg.sprite = UiTheme.GetHorizontalScrimSprite(UiTheme.GoldBright, UiTheme.TacticalCyan);
                    coreImg.raycastTarget = false;

                    _routeLineItems.Add(lineGo);
                }
                else
                {
                    // 精緻星圖細虛線（統一等距、無生硬黑框；鄰接選中節點路段帶柔金光暈導引）
                    var dashRootGo = ProceduralUiKit.CreateUiObject($"RouteLine_{i}_{i + 1}", _stageListRoot);
                    var dashRootRt = dashRootGo.GetComponent<RectTransform>();
                    dashRootRt.anchorMin = dashRootRt.anchorMax = midAnchor;
                    dashRootRt.pivot = new Vector2(0.5f, 0.5f);
                    dashRootRt.anchoredPosition = Vector2.zero;
                    dashRootRt.sizeDelta = new Vector2(usableLen, 10f);
                    dashRootRt.localRotation = Quaternion.Euler(0f, 0f, angle);

                    if (legTouchesSelected)
                    {
                        var softRibbonGo = ProceduralUiKit.CreateUiObject("FrontierGlow", dashRootGo.transform);
                        var softRibbonRt = softRibbonGo.GetComponent<RectTransform>();
                        softRibbonRt.anchorMin = Vector2.zero;
                        softRibbonRt.anchorMax = Vector2.one;
                        softRibbonRt.offsetMin = new Vector2(0f, -2f);
                        softRibbonRt.offsetMax = new Vector2(0f, 2f);
                        var softRibbonImg = softRibbonGo.AddComponent<Image>();
                        softRibbonImg.sprite = UiTheme.GetHorizontalScrimSprite(
                            new Color(1f, 0.84f, 0.44f, 0.22f),
                            new Color(0.76f, 0.88f, 1f, 0.04f));
                        softRibbonImg.raycastTarget = false;
                    }

                    const float dashLen = 10f;
                    const float dashStep = 18f;
                    int dashCount = Mathf.Max(2, Mathf.FloorToInt((usableLen + 6f) / dashStep));
                    float totalSpan = (dashCount - 1) * dashStep;
                    Color dashColor = legTouchesSelected
                        ? new Color(1f, 0.89f, 0.60f, 0.78f)
                        : new Color(0.84f, 0.91f, 1f, 0.48f);

                    for (int d = 0; d < dashCount; d++)
                    {
                        float xPos = -totalSpan * 0.5f + d * dashStep;
                        if (Mathf.Abs(xPos) < 9f) continue;

                        var dGo = ProceduralUiKit.CreateUiObject($"Dash_{d}", dashRootGo.transform);
                        var dRt = dGo.GetComponent<RectTransform>();
                        dRt.anchorMin = dRt.anchorMax = new Vector2(0.5f, 0.5f);
                        dRt.anchoredPosition = new Vector2(xPos, 0f);
                        dRt.sizeDelta = new Vector2(dashLen, 2.2f);
                        var dImg = dGo.AddComponent<Image>();
                        dImg.color = dashColor;
                        dImg.raycastTarget = false;
                        var dShadow = dGo.AddComponent<Shadow>();
                        dShadow.effectColor = new Color(0.02f, 0.04f, 0.09f, 0.45f);
                        dShadow.effectDistance = new Vector2(0f, -1f);
                    }
                    _routeLineItems.Add(dashRootGo);
                }

                // 細緻星點菱形中繼標記
                var midPipGo = ProceduralUiKit.CreateUiObject($"RoutePip_{i}", _stageListRoot);
                var midPipRt = midPipGo.GetComponent<RectTransform>();
                midPipRt.anchorMin = midPipRt.anchorMax = midAnchor;
                midPipRt.pivot = new Vector2(0.5f, 0.5f);
                midPipRt.anchoredPosition = Vector2.zero;
                midPipRt.sizeDelta = new Vector2(7f, 7f);
                midPipRt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                var midPipImg = midPipGo.AddComponent<Image>();
                midPipImg.color = (legUnlocked || legTouchesSelected)
                    ? new Color(1f, 0.88f, 0.52f, 0.88f)
                    : new Color(0.84f, 0.91f, 1f, 0.58f);
                midPipImg.raycastTarget = false;
                var pipShadow = midPipGo.AddComponent<Shadow>();
                pipShadow.effectColor = new Color(0.02f, 0.04f, 0.09f, 0.55f);
                pipShadow.effectDistance = new Vector2(0f, -1f);
                _routeLineItems.Add(midPipGo);
            }

            // 2. 繪製每個漂浮天體星印信標（3D 透視全息地環＋立體圓形星印紋章＋導針＋真半圓膠囊浮動名牌，零方格感）
            float nodeCardW = count <= 3 ? 270f : Mathf.Clamp((refMapW * 0.86f) / Math.Max(1, count) - 10f, 192f, 270f);
            for (int i = 0; i < count; i++)
            {
                var st = stages[i];
                bool isSelected = st.StageId == selectedStageId;
                bool isBoss = i == count - 1;
                bool isPlateAbove = plateAbove[i];
                string stageCode = FormatStageCode(st.StageId, st.Chapter, i);

                var itemGo = ProceduralUiKit.CreateUiObject($"StageItem_{st.StageId}", _stageListRoot);
                var itemRt = itemGo.GetComponent<RectTransform>();
                itemRt.anchorMin = itemRt.anchorMax = nodeAnchors[i];
                itemRt.pivot = new Vector2(0.5f, 0.5f);
                itemRt.anchoredPosition = Vector2.zero;
                itemRt.sizeDelta = new Vector2(nodeCardW, 174f);

                var hitImg = itemGo.AddComponent<Image>();
                hitImg.color = new Color(0f, 0f, 0f, 0.001f);

                var btn = itemGo.AddComponent<Button>();
                btn.gameObject.AddComponent<UiButtonFx>();
                string capturedId = st.StageId;
                btn.onClick.AddListener(() => OnClickSelectStage(capturedId));

                // 垂直連接導針（依名牌朝向銜接圓形星印與膠囊名牌邊緣）
                var stemGo = ProceduralUiKit.CreateUiObject("PinStem", itemGo.transform);
                var stemRt = stemGo.GetComponent<RectTransform>();
                stemRt.anchorMin = new Vector2(0.5f, isPlateAbove ? 0.46f : 0.39f);
                stemRt.anchorMax = new Vector2(0.5f, isPlateAbove ? 0.61f : 0.54f);
                stemRt.pivot = new Vector2(0.5f, 0.5f);
                stemRt.sizeDelta = new Vector2(isSelected ? 2.5f : 1.8f, 0f);
                var stemImg = stemGo.AddComponent<Image>();
                stemImg.color = isSelected
                    ? UiTheme.GoldBright
                    : (st.IsUnlocked ? UiTheme.TacticalCyan : new Color(0.74f, 0.82f, 0.92f, 0.55f));
                stemImg.raycastTarget = false;

                // 信標主體區（名牌上置時信標在下 0.28，名牌下置時信標在上 0.72，與名牌留出俐落呼吸距）
                var beaconGo = ProceduralUiKit.CreateUiObject("Beacon", itemGo.transform);
                var beaconRt = beaconGo.GetComponent<RectTransform>();
                beaconRt.anchorMin = beaconRt.anchorMax = new Vector2(0.5f, isPlateAbove ? 0.28f : 0.72f);
                beaconRt.pivot = new Vector2(0.5f, 0.5f);
                beaconRt.anchoredPosition = Vector2.zero;
                beaconRt.sizeDelta = new Vector2(84f, 84f);

                // 3D 透視地形投影全息環（讓天體節點真正落錨於海岸城塞空間中）
                var groundRingGo = ProceduralUiKit.CreateUiObject("GroundHoloRing", beaconGo.transform);
                var groundRingRt = groundRingGo.GetComponent<RectTransform>();
                groundRingRt.anchorMin = groundRingRt.anchorMax = new Vector2(0.5f, 0.5f);
                groundRingRt.anchoredPosition = new Vector2(0f, -18f);
                groundRingRt.sizeDelta = isSelected ? new Vector2(142f, 44f) : new Vector2(106f, 34f);
                var groundRingImg = groundRingGo.AddComponent<Image>();
                groundRingImg.sprite = UiTheme.GetRadialGlowSprite(isSelected
                    ? new Color(1f, 0.84f, 0.40f, 0.54f)
                    : (isBoss ? new Color(0.92f, 0.32f, 0.38f, 0.38f) : new Color(0.45f, 0.80f, 1f, 0.32f)));
                groundRingImg.raycastTarget = false;

                var groundOrbitGo = ProceduralUiKit.CreateUiObject("GroundOrbit", beaconGo.transform);
                var groundOrbitRt = groundOrbitGo.GetComponent<RectTransform>();
                groundOrbitRt.anchorMin = groundOrbitRt.anchorMax = new Vector2(0.5f, 0.5f);
                groundOrbitRt.anchoredPosition = new Vector2(0f, -16f);
                groundOrbitRt.sizeDelta = isSelected ? new Vector2(120f, 38f) : new Vector2(88f, 28f);
                var groundOrbitImg = groundOrbitGo.AddComponent<Image>();
                groundOrbitImg.sprite = UiTheme.GetAstralSigilSprite(
                    isSelected ? new Color(1f, 0.90f, 0.56f, 0.80f) : new Color(0.75f, 0.86f, 1f, 0.44f),
                    isSelected ? new Color(0.38f, 0.88f, 1f, 0.44f) : new Color(0.45f, 0.75f, 1f, 0.20f));
                groundOrbitImg.raycastTarget = false;

                if (isSelected)
                {
                    var haloGo = ProceduralUiKit.CreateUiObject("SelectedHalo", beaconGo.transform);
                    var haloRt = haloGo.GetComponent<RectTransform>();
                    haloRt.anchorMin = haloRt.anchorMax = new Vector2(0.5f, 0.5f);
                    haloRt.sizeDelta = new Vector2(174f, 174f);
                    var haloImg = haloGo.AddComponent<Image>();
                    haloImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.42f, 0.66f));
                    haloImg.raycastTarget = false;
                    var pulse = haloGo.AddComponent<UiPulseGlow>();
                    pulse.Speed = 2.4f;
                    pulse.MinAlpha = 0.48f;
                    pulse.MaxAlpha = 0.94f;

                    var sigilGo = ProceduralUiKit.CreateUiObject("AstralRing", beaconGo.transform);
                    var sigilRt = sigilGo.GetComponent<RectTransform>();
                    sigilRt.anchorMin = sigilRt.anchorMax = new Vector2(0.5f, 0.5f);
                    sigilRt.sizeDelta = new Vector2(124f, 124f);
                    var sigilImg = sigilGo.AddComponent<Image>();
                    sigilImg.sprite = UiTheme.GetAstralSigilSprite(new Color(1f, 0.90f, 0.56f, 0.96f), new Color(0.38f, 0.88f, 1f, 0.58f));
                    sigilImg.raycastTarget = false;
                    var spinner = sigilGo.AddComponent<UiAmbientSpinner>();
                    spinner.DegreesPerSecond = 14f;

                    var outerRingGo = ProceduralUiKit.CreateUiObject("SelectedOuterRing", beaconGo.transform);
                    var outerRingRt = outerRingGo.GetComponent<RectTransform>();
                    outerRingRt.anchorMin = outerRingRt.anchorMax = new Vector2(0.5f, 0.5f);
                    outerRingRt.sizeDelta = new Vector2(84f, 84f);
                    var outerRingImg = outerRingGo.AddComponent<Image>();
                    outerRingImg.sprite = GetCircleMedallionSprite(
                        new Color(0.04f, 0.06f, 0.14f, 0.45f),
                        new Color(0.02f, 0.04f, 0.10f, 0.70f),
                        new Color(1f, 0.93f, 0.62f, 0.96f),
                        new Color(1f, 0.88f, 0.48f, 0f),
                        128);
                    outerRingImg.preserveAspect = true;
                    outerRingImg.raycastTarget = false;
                }

                // 立體圓形天體星印徽章＋核心關卡代號 (1-1 / 1-2 / 1-3)
                var crestGo = ProceduralUiKit.CreateUiObject("StageCrest", beaconGo.transform);
                var crestRt = crestGo.GetComponent<RectTransform>();
                crestRt.anchorMin = crestRt.anchorMax = new Vector2(0.5f, 0.5f);
                crestRt.sizeDelta = isSelected ? new Vector2(70f, 70f) : (isBoss ? new Vector2(64f, 64f) : new Vector2(60f, 60f));
                var crestImg = crestGo.AddComponent<Image>();
                if (isSelected)
                {
                    crestImg.sprite = GetCircleMedallionSprite(
                        new Color(1f, 0.93f, 0.54f, 1f),
                        new Color(0.86f, 0.50f, 0.06f, 1f),
                        new Color(1f, 0.98f, 0.84f, 1f),
                        new Color(1f, 0.95f, 0.72f, 0.72f),
                        128);
                }
                else if (st.IsUnlocked)
                {
                    crestImg.sprite = isBoss
                        ? GetCircleMedallionSprite(
                            new Color(0.50f, 0.13f, 0.22f, 0.96f),
                            new Color(0.18f, 0.04f, 0.10f, 0.98f),
                            new Color(1f, 0.56f, 0.62f, 0.95f),
                            new Color(1f, 0.70f, 0.74f, 0.48f),
                            128)
                        : GetCircleMedallionSprite(
                            new Color(0.14f, 0.30f, 0.52f, 0.96f),
                            new Color(0.05f, 0.11f, 0.24f, 0.98f),
                            new Color(0.56f, 0.92f, 1f, 0.94f),
                            new Color(0.66f, 0.94f, 1f, 0.44f),
                            128);
                }
                else
                {
                    crestImg.sprite = isBoss
                        ? GetCircleMedallionSprite(
                            new Color(0.36f, 0.13f, 0.20f, 0.93f),
                            new Color(0.12f, 0.05f, 0.10f, 0.96f),
                            new Color(0.95f, 0.46f, 0.52f, 0.85f),
                            new Color(1f, 0.62f, 0.66f, 0.32f),
                            128)
                        : GetCircleMedallionSprite(
                            new Color(0.16f, 0.22f, 0.34f, 0.92f),
                            new Color(0.06f, 0.09f, 0.17f, 0.95f),
                            new Color(0.72f, 0.80f, 0.92f, 0.70f),
                            new Color(0.84f, 0.90f, 0.98f, 0.28f),
                            128);
                }
                crestImg.preserveAspect = true;
                crestImg.raycastTarget = false;

                var numGo = ProceduralUiKit.CreateUiObject("StageNum", beaconGo.transform);
                ProceduralUiKit.StretchFull(numGo.GetComponent<RectTransform>());
                var numTxt = numGo.AddComponent<Text>();
                numTxt.font = font;
                numTxt.fontSize = isSelected ? 22 : 18;
                numTxt.fontStyle = FontStyle.Bold;
                numTxt.alignment = TextAnchor.MiddleCenter;
                numTxt.raycastTarget = false;
                numTxt.color = isSelected
                    ? new Color(0.14f, 0.06f, 0.01f, 1f)
                    : (st.IsUnlocked ? UiTheme.IvoryText : new Color(0.86f, 0.91f, 0.98f, 0.94f));
                numTxt.SetUiText(stageCode);
                if (!isSelected) ProceduralUiKit.AddTextShadow(numTxt, 0.9f);

                // 章節壓軸 Boss 圓弧膠囊徽章
                if (isBoss)
                {
                    var bossTagGo = ProceduralUiKit.CreateUiObject("BossBadge", beaconGo.transform);
                    var bossTagRt = bossTagGo.GetComponent<RectTransform>();
                    bossTagRt.anchorMin = bossTagRt.anchorMax = new Vector2(0.5f, 0.5f);
                    bossTagRt.anchoredPosition = new Vector2(0f, isPlateAbove ? -44f : 44f);
                    bossTagRt.sizeDelta = new Vector2(62f, 22f);
                    var bossBg = bossTagGo.AddComponent<Image>();
                    bossBg.sprite = GetSmoothPillSprite(
                        new Color(0.58f, 0.12f, 0.20f, 0.96f),
                        new Color(0.30f, 0.05f, 0.10f, 0.98f),
                        new Color(1f, 0.60f, 0.64f, 0.96f),
                        22, 96, 1.5f);
                    bossBg.type = Image.Type.Sliced;
                    bossBg.color = Color.white;
                    bossBg.raycastTarget = false;
                    var bossTxtGo = ProceduralUiKit.CreateUiObject("Txt", bossTagGo.transform);
                    ProceduralUiKit.StretchFull(bossTxtGo.GetComponent<RectTransform>());
                    var bossTxt = bossTxtGo.AddComponent<Text>();
                    bossTxt.font = font;
                    bossTxt.fontSize = 11;
                    bossTxt.fontStyle = FontStyle.Bold;
                    bossTxt.alignment = TextAnchor.MiddleCenter;
                    bossTxt.color = new Color(1f, 0.88f, 0.88f, 1f);
                    bossTxt.raycastTarget = false;
                    bossTxt.SetUiText("BOSS");
                }

                // 精簡商業級真半圓膠囊浮動名牌（柔和圓弧雙端＋純淨關卡名＋三顆通關實心星，無尖角方格）
                var plateGo = ProceduralUiKit.CreateUiObject("NamePlate", itemGo.transform);
                ProceduralUiKit.ApplyStretch(plateGo.GetComponent<RectTransform>(),
                    new Vector2(0.00f, isPlateAbove ? 0.61f : 0.01f),
                    new Vector2(1.00f, isPlateAbove ? 0.99f : 0.39f));
                if (isSelected)
                {
                    var plateBloomGo = ProceduralUiKit.CreateUiObject("PlateAura", plateGo.transform);
                    var plateBloomRt = plateBloomGo.GetComponent<RectTransform>();
                    plateBloomRt.anchorMin = new Vector2(-0.08f, -0.30f);
                    plateBloomRt.anchorMax = new Vector2(1.08f, 1.30f);
                    plateBloomRt.offsetMin = Vector2.zero;
                    plateBloomRt.offsetMax = Vector2.zero;
                    var plateBloomImg = plateBloomGo.AddComponent<Image>();
                    plateBloomImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.40f, 0.34f));
                    plateBloomImg.raycastTarget = false;
                }
                var plateBgGo = ProceduralUiKit.CreateUiObject("CapsuleBg", plateGo.transform);
                ProceduralUiKit.StretchFull(plateBgGo.GetComponent<RectTransform>());
                var plateImg = plateBgGo.AddComponent<Image>();
                if (isSelected)
                {
                    plateImg.sprite = GetSmoothPillSprite(
                        new Color(0.18f, 0.14f, 0.08f, 0.95f),
                        new Color(0.05f, 0.07f, 0.13f, 0.97f),
                        new Color(1f, 0.88f, 0.50f, 0.98f),
                        64, 256, 2.5f);
                }
                else
                {
                    plateImg.sprite = GetSmoothPillSprite(
                        st.IsUnlocked ? new Color(0.11f, 0.17f, 0.30f, 0.90f) : new Color(0.09f, 0.13f, 0.23f, 0.88f),
                        st.IsUnlocked ? new Color(0.04f, 0.08f, 0.16f, 0.94f) : new Color(0.04f, 0.07f, 0.14f, 0.92f),
                        st.IsUnlocked ? (isBoss ? new Color(0.95f, 0.48f, 0.54f, 0.72f) : new Color(0.56f, 0.86f, 1f, 0.65f)) : new Color(0.62f, 0.70f, 0.84f, 0.46f),
                        64, 256, 1.8f);
                }
                plateImg.type = Image.Type.Sliced;
                plateImg.color = Color.white;
                plateImg.raycastTarget = false;

                // 純淨關卡名稱（左右留足 32px 圓弧內距，文字與半圓端點零碰撞）
                var titleGo = ProceduralUiKit.CreateUiObject("Title", plateGo.transform);
                ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0f, 0.46f), new Vector2(1f, 0.95f), 32f, 0f, 32f, 0f);
                var titleTxt = titleGo.AddComponent<Text>();
                titleTxt.font = font;
                titleTxt.fontSize = 15;
                titleTxt.fontStyle = FontStyle.Bold;
                titleTxt.alignment = TextAnchor.MiddleLeft;
                titleTxt.raycastTarget = false;
                titleTxt.color = isSelected ? UiTheme.GoldBright : (st.IsUnlocked ? UiTheme.IvoryText : new Color(0.86f, 0.90f, 0.96f, 0.94f));
                titleTxt.SetLocalized(st.NameKey);
                ProceduralUiKit.AddTextShadow(titleTxt, 0.95f);

                // 下排：每關皆直接以 3 顆醒目實心星級槽呈現通關三星達成與否（已達成亮金 ★／未達成暗銀星槽）
                var subRowGo = ProceduralUiKit.CreateUiObject("Sub", plateGo.transform);
                ProceduralUiKit.ApplyStretch(subRowGo.GetComponent<RectTransform>(), new Vector2(0f, 0.06f), new Vector2(1f, 0.48f), 32f, 0f, 34f, 0f);
                for (int s = 0; s < 3; s++)
                {
                    bool earned = st.IsUnlocked && s < st.Stars;
                    var starGo = ProceduralUiKit.CreateUiObject($"Star_{s}", subRowGo.transform);
                    var starRt = starGo.GetComponent<RectTransform>();
                    starRt.anchorMin = starRt.anchorMax = new Vector2(0f, 0.5f);
                    starRt.pivot = new Vector2(0f, 0.5f);
                    starRt.anchoredPosition = new Vector2(s * 24f, 0f);
                    starRt.sizeDelta = new Vector2(22f, 22f);
                    var starTxt = starGo.AddComponent<Text>();
                    starTxt.font = font;
                    starTxt.fontSize = 19;
                    starTxt.fontStyle = FontStyle.Bold;
                    starTxt.alignment = TextAnchor.MiddleCenter;
                    starTxt.raycastTarget = false;
                    starTxt.color = earned
                        ? UiTheme.GoldBright
                        : (st.IsUnlocked ? new Color(0.60f, 0.68f, 0.82f, 0.82f) : new Color(0.42f, 0.48f, 0.60f, 0.60f));
                    starTxt.SetUiText("★");
                    ProceduralUiKit.AddTextShadow(starTxt, 0.95f);
                }

                var tagGo = ProceduralUiKit.CreateUiObject("StateChip", subRowGo.transform);
                ProceduralUiKit.ApplyStretch(tagGo.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 1f), 74f, 0f, 0f, 0f);
                var tagTxt = tagGo.AddComponent<Text>();
                tagTxt.font = font;
                tagTxt.fontSize = 11;
                tagTxt.fontStyle = FontStyle.Bold;
                tagTxt.alignment = TextAnchor.MiddleRight;
                tagTxt.raycastTarget = false;
                if (!st.IsUnlocked)
                {
                    tagTxt.color = new Color(0.98f, 0.56f, 0.58f, 0.96f);
                    tagTxt.SetLocalized("ui.stage.state_locked");
                }
                else
                {
                    tagTxt.color = isSelected ? UiTheme.ChampagneGold : (st.Stars > 0 ? UiTheme.TacticalCyan : new Color(0.72f, 0.82f, 0.94f, 0.90f));
                    if (st.Stars > 0) tagTxt.SetUiText($"{st.Stars}/3 ★");
                    else tagTxt.SetLocalized(isSelected ? "ui.stage.state_selected" : "ui.stage.state_open");
                }
                ProceduralUiKit.AddTextShadow(tagTxt, 0.85f);

                _stageButtonItems.Add(itemGo);
            }
        }

        private static string FormatStageCode(string stageId, int chapter, int fallbackIndex)
        {
            if (!string.IsNullOrEmpty(stageId))
            {
                string[] parts = stageId.Split('_');
                if (parts.Length >= 3 && int.TryParse(parts[1], out int chNum) && int.TryParse(parts[2], out int stNum))
                {
                    return $"{chNum}-{stNum}";
                }
            }
            return $"{Math.Max(1, chapter)}-{fallbackIndex + 1}";
        }

        public void DisplayStageDetail(StageSummaryItem summary, StageDef stageDef)
        {
            if (summary == null || stageDef == null) return;
            RefreshLaunchStatus();

            Sprite bgSp = TryLoadBattleBackgroundSprite(stageDef.Bg);
            if (_worldBackdropImage != null)
            {
                _worldBackdropImage.sprite = bgSp;
                _worldBackdropImage.color = bgSp != null ? Color.white : Color.clear;
            }
            if (_stagePreviewImage != null)
            {
                _stagePreviewImage.sprite = bgSp;
                _stagePreviewImage.color = bgSp != null ? new Color(0.85f, 0.92f, 1f, 0.24f) : Color.clear;
            }

            if (_briefingEyebrowText != null)
            {
                string prerequisite = _core?.Master?.Stages.Values
                    .FirstOrDefault(candidate => candidate.UnlocksOnClear?.Contains(summary.StageId) == true)?.Name;
                _briefingEyebrowText.SetLocalizedRenderer(loc =>
                {
                    if (summary.IsUnlocked) return loc.Get("ui.stage.stage_stars", summary.Stars);
                    return prerequisite == null ? loc.Get("text.ui.stage.locked_notice") :
                        loc.Get("ui.stage.requires_stage", loc.Get(prerequisite));
                });
            }

            if (_selectedStageTitleText != null)
            {
                _selectedStageTitleText.SetLocalized(summary.NameKey);
            }

            if (_enemyBaseHpText != null)
            {
                _enemyBaseHpText.SetLocalized("text.ui.stage.enemy_base", stageDef.EnemyBaseHp, stageDef.Length);
            }

            // 主堡特殊防衛特性警示膠囊（奢華黑曜石底＋高對比色條，不再使用突兀亮青大條）
            if (_threatBadgeRoot != null && _threatBadgeText != null && _threatBadgeBg != null)
            {
                var accent = _threatBadgeRoot.transform.Find("AccentStrip")?.GetComponent<Image>();
                if (summary.EnemyBaseTraits != null && summary.EnemyBaseTraits.Contains("shockwave_on_hp_loss"))
                {
                    _threatBadgeRoot.SetActive(true);
                    _threatBadgeText.SetUiText("loc:text.ui.stage.shockwave");
                    _threatBadgeText.color = new Color(1f, 0.80f, 0.72f, 1f);
                    _threatBadgeBg.color = new Color(0.55f, 0.16f, 0.12f, 0.94f);
                    if (accent != null) accent.color = UiTheme.CrimsonAccent;
                }
                else if (summary.EnemyBaseTraits != null && summary.EnemyBaseTraits.Contains("immune_ranged"))
                {
                    _threatBadgeRoot.SetActive(true);
                    _threatBadgeText.SetUiText("loc:text.ui.stage.immune_ranged");
                    _threatBadgeText.color = UiTheme.GoldBright;
                    _threatBadgeBg.color = new Color(0.46f, 0.34f, 0.10f, 0.94f);
                    if (accent != null) accent.color = UiTheme.ChampagneGold;
                }
                else if (summary.EnemyBaseTraits != null && summary.EnemyBaseTraits.Contains("immune_area"))
                {
                    _threatBadgeRoot.SetActive(true);
                    _threatBadgeText.SetUiText("loc:text.ui.stage.immune_area");
                    _threatBadgeText.color = new Color(0.92f, 0.78f, 1f, 1f);
                    _threatBadgeBg.color = new Color(0.38f, 0.16f, 0.50f, 0.94f);
                    if (accent != null) accent.color = UiTheme.AmethystAccent;
                }
                else if (summary.EnemyBaseTraits != null && summary.EnemyBaseTraits.Contains("immune_single"))
                {
                    _threatBadgeRoot.SetActive(true);
                    _threatBadgeText.SetUiText("loc:text.ui.stage.immune_single");
                    _threatBadgeText.color = new Color(1f, 0.84f, 0.70f, 1f);
                    _threatBadgeBg.color = new Color(0.48f, 0.22f, 0.14f, 0.94f);
                    if (accent != null) accent.color = new Color(1f, 0.52f, 0.28f, 1f);
                }
                else
                {
                    _threatBadgeRoot.SetActive(true);
                    _threatBadgeText.SetUiText("loc:text.ui.stage.no_traits");
                    _threatBadgeText.color = new Color(0.76f, 0.94f, 1f, 1f);
                    _threatBadgeBg.color = new Color(0.10f, 0.22f, 0.34f, 0.90f);
                    if (accent != null) accent.color = UiTheme.TacticalCyan;
                }
            }

            // 精簡單行三星目標摘要（對應右上浮動簡報條）
            if (_starConditionsText != null)
            {
                _starConditionsText.SetLocalizedRenderer(loc =>
                {
                    var parts = new List<string>();
                    if (summary.StarConditions != null && summary.StarConditions.Count > 0)
                    {
                        for (int i = 0; i < summary.StarConditions.Count; i++)
                        {
                            string cond = summary.StarConditions[i] ?? string.Empty;
                            string desc = cond switch
                            {
                                "win" or "clear" => loc.Get("text.ui.stage.goal_win"),
                                "ally_base_hp_gte_50" => loc.Get("text.ui.stage.goal_hp"),
                                "clear_within_180s" => loc.Get("text.ui.stage.goal_time"),
                                _ when cond.StartsWith("no_base_damage", StringComparison.Ordinal) => loc.Get("text.ui.stage.goal_hp"),
                                _ when cond.StartsWith("within_sec_", StringComparison.Ordinal) => loc.Get("text.ui.stage.goal_time"),
                                _ => cond
                            };
                            parts.Add($"★ {desc}");
                        }
                    }
                    else
                    {
                        parts.Add("★ " + loc.Get("text.ui.stage.goal_win"));
                    }
                    return string.Join("   ", parts);
                });
            }

            // 首次通關獎勵＋RPG 獎勵道具格圖示與數量同步對齊第一筆獎勵道具
            if (summary.FirstClearRewards != null && summary.FirstClearRewards.Count > 0)
            {
                var firstRw = summary.FirstClearRewards[0];
                if (_rewardTileCountText != null)
                {
                    _rewardTileCountText.SetUiText(firstRw.N > 0 ? $"×{firstRw.N}" : "--");
                }
                if (_rewardTileIconImage != null)
                {
                    string iconKey = firstRw.Item switch
                    {
                        "gem" => "icon_gem",
                        "gold" => "icon_gold",
                        "stamina" => "icon_stamina",
                        _ => null
                    };
                    Sprite rwSp = !string.IsNullOrEmpty(iconKey) ? LobbyView.TryLoadIconSprite(iconKey) : null;
                    _rewardTileIconImage.sprite = rwSp;
                    _rewardTileIconImage.enabled = rwSp != null;
                }
            }
            else
            {
                if (_rewardTileCountText != null) _rewardTileCountText.SetUiText("--");
                if (_rewardTileIconImage != null) _rewardTileIconImage.enabled = false;
            }
            if (_rewardsText != null)
            {
                _rewardsText.SetLocalizedRenderer(loc =>
                {
                var items = new List<string>();
                if (summary.FirstClearRewards != null && summary.FirstClearRewards.Count > 0)
                {
                    foreach (var rw in summary.FirstClearRewards)
                    {
                        string name = loc.Has("item/" + rw.Item + ".name") ? loc.Get("item/" + rw.Item + ".name") : rw.Item;
                        items.Add($"{name} ×{rw.N}");
                    }
                }
                return loc.Get("ui.stage.rewards", items.Count > 0 ? string.Join(", ", items) : loc.Get("ui.common.none"));
                });
            }
        }

        public void DisplayTeam(IReadOnlyList<string> currentTeam, IReadOnlyList<string> ownedCharacters)
        {
            if (_rosterGridRoot == null || ownedCharacters == null) return;

            // 清理舊卡片
            foreach (var go in _rosterCardItems)
            {
                if (go != null) SafeDestroy(go);
            }
            _rosterCardItems.Clear();

            var slots = (currentTeam ?? Array.Empty<string>()).ToList();
            var selected = slots.Where(id => !string.IsNullOrEmpty(id)).ToList();
            int teamCount = selected.Count;
            RefreshLaunchStatus();
            if (_teamCountText != null)
            {
                _teamCountText.SetLocalized("ui.stage.team", teamCount);
            }
            for (int p = 0; p < _squadSlotPips.Count; p++)
            {
                if (_squadSlotPips[p] != null)
                {
                    _squadSlotPips[p].color = p < slots.Count && !string.IsNullOrEmpty(slots[p])
                        ? UiTheme.GoldBright
                        : new Color(0.32f, 0.40f, 0.54f, 0.45f);
                }
            }

            Font font = ProceduralUiKit.GetDefaultFont();
            var ordered = selected.Concat(ownedCharacters).Distinct(StringComparer.Ordinal).ToList();
            int ownedCount = ordered.Count;
            float contentWidth = 56f + ownedCount * 122f + Math.Max(0, ownedCount - 1) * 12f;
            const float refViewportWidth = 0.635f * 1920f; // CanvasScaler 基準寬度（對應左側 63.5% 編隊區）
            bool canScroll = contentWidth > refViewportWidth + 1f;
            if (_rosterHintText != null)
            {
                _rosterHintText.SetLocalized(canScroll ? "ui.stage.roster_scroll" : "ui.stage.roster", ownedCount);
            }
            if (_rosterScrollArrow != null)
            {
                _rosterScrollArrow.SetActive(canScroll);
            }

            for (int i = 0; i < ownedCount; i++)
            {
                string charId = ordered[i];
                int slot = slots.IndexOf(charId);
                bool isDeployed = slot >= 0;

                CharacterDef charDef = null;
                _core?.Master?.Characters?.TryGetValue(charId, out charDef);
                CharacterState charState = null;
                _core?.Player?.Characters?.TryGetValue(charId, out charState);
                Color rarityColor = UiTheme.RarityColor(charDef?.Rarity);
                int charLevel = charState != null ? Math.Max(1, charState.Level) : 1;

                var cardGo = ProceduralUiKit.CreateUiObject($"Char_{charId}", _rosterGridRoot);
                var cardRt = cardGo.GetComponent<RectTransform>();
                cardRt.sizeDelta = new Vector2(122f, 180f);

                // 一線稀有度明亮棚拍漸層卡底（徹底告別角色身後一團死黑底，依 UR/SSR/SR/R 呈現暖金、紫羅蘭、晴空冰藍光感背景）
                Color cardTopCol;
                Color cardBotCol;
                Color cardBloomCol;
                switch (charDef?.Rarity)
                {
                    case "UR":
                        cardTopCol = new Color(0.96f, 0.72f, 0.88f, 1f);
                        cardBotCol = new Color(0.46f, 0.28f, 0.68f, 1f);
                        cardBloomCol = new Color(1f, 0.90f, 0.96f, 0.48f);
                        break;
                    case "SSR":
                        cardTopCol = new Color(0.95f, 0.82f, 0.54f, 1f);
                        cardBotCol = new Color(0.52f, 0.34f, 0.16f, 1f);
                        cardBloomCol = new Color(1f, 0.95f, 0.78f, 0.48f);
                        break;
                    case "SR":
                        cardTopCol = new Color(0.74f, 0.60f, 0.94f, 1f);
                        cardBotCol = new Color(0.30f, 0.20f, 0.52f, 1f);
                        cardBloomCol = new Color(0.92f, 0.84f, 1f, 0.46f);
                        break;
                    default:
                        cardTopCol = new Color(0.58f, 0.80f, 0.98f, 1f);
                        cardBotCol = new Color(0.18f, 0.36f, 0.58f, 1f);
                        cardBloomCol = new Color(0.86f, 0.96f, 1f, 0.46f);
                        break;
                }

                var cardImg = cardGo.AddComponent<Image>();
                cardImg.sprite = UiTheme.GetChamferedSprite(
                    cardTopCol,
                    cardBotCol,
                    isDeployed ? UiTheme.ChampagneGold : new Color(0.85f, 0.92f, 1f, 0.70f),
                    10, false, true);
                cardImg.type = Image.Type.Sliced;
                cardImg.color = Color.white;

                var btn = cardGo.AddComponent<Button>();
                btn.gameObject.AddComponent<UiButtonFx>();
                string capturedCharId = charId;
                btn.onClick.AddListener(() => OnClickToggleTeamMember(capturedCharId));

                // 角色背後柔亮棚拍背光（頭肩處自然打光，立繪立體清透）
                var studioGlowGo = ProceduralUiKit.CreateUiObject("StudioBacklight", cardGo.transform);
                ProceduralUiKit.ApplyStretch(studioGlowGo.GetComponent<RectTransform>(), new Vector2(-0.08f, 0.22f), new Vector2(1.08f, 0.98f));
                var studioGlowImg = studioGlowGo.AddComponent<Image>();
                studioGlowImg.sprite = UiTheme.GetRadialGlowSprite(cardBloomCol);
                studioGlowImg.raycastTarget = false;

                // 出擊中額外疊加暖金微光光暈
                if (isDeployed)
                {
                    var auraGo = ProceduralUiKit.CreateUiObject("DeployAura", cardGo.transform);
                    ProceduralUiKit.ApplyStretch(auraGo.GetComponent<RectTransform>(), new Vector2(-0.10f, 0.14f), new Vector2(1.10f, 0.94f));
                    var auraImg = auraGo.AddComponent<Image>();
                    auraImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.92f, 0.62f, 0.45f));
                    auraImg.raycastTarget = false;
                }

                Sprite bustSp = TryLoadCharacterBustSprite(charId);
                // Bust extends down behind the name plate so the card reads as one full-bleed portrait.
                // Always create the Portrait node so TeamRosterPanel/RosterGrid/Char_<id>/Portrait stays intact even if sprite is missing.
                var portGo = ProceduralUiKit.CreateUiObject("Portrait", cardGo.transform);
                ProceduralUiKit.ApplyStretch(portGo.GetComponent<RectTransform>(), new Vector2(0.03f, 0.165f), new Vector2(0.97f, 0.965f));
                var portImg = portGo.AddComponent<Image>();
                portImg.sprite = bustSp;
                portImg.preserveAspect = true;
                portImg.raycastTarget = false;
                if (bustSp != null)
                {
                    portImg.color = isDeployed ? Color.white : new Color(0.94f, 0.96f, 1f, 1f);
                }
                else
                {
                    portImg.color = Color.clear;
                    portImg.enabled = false;
                }

                // 底部細緻玻璃名牌漸層（僅托起名稱與狀態條，保留上半部明亮棚拍背景）
                var nameScrimGo = ProceduralUiKit.CreateUiObject("NameScrim", cardGo.transform);
                ProceduralUiKit.ApplyStretch(nameScrimGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.36f));
                var nameScrimImg = nameScrimGo.AddComponent<Image>();
                nameScrimImg.sprite = ProceduralUiKit.GetGradientSprite(32, 32, new Color(0.04f, 0.07f, 0.14f, 0f), new Color(0.04f, 0.07f, 0.14f, 0.90f));
                nameScrimImg.raycastTarget = false;

                // Rarity top accent bar (clear of the top-left chamfer).
                var rarityBarGo = ProceduralUiKit.CreateUiObject("RarityBar", cardGo.transform);
                ProceduralUiKit.ApplyStretch(rarityBarGo.GetComponent<RectTransform>(), new Vector2(0.12f, 0.966f), new Vector2(0.92f, 0.988f));
                var rarityBarImg = rarityBarGo.AddComponent<Image>();
                rarityBarImg.color = rarityColor;
                rarityBarImg.raycastTarget = false;

                // Level chip (top-left, 精簡微透明晶片不搶焦)
                var lvGo = ProceduralUiKit.CreateUiObject("LevelChip", cardGo.transform);
                ProceduralUiKit.ApplyStretch(lvGo.GetComponent<RectTransform>(), new Vector2(0.05f, 0.845f), new Vector2(0.46f, 0.948f));
                var lvBg = lvGo.AddComponent<Image>();
                UiComponents.StyleChamferedCard(lvBg, new Color(1f, 1f, 1f, 0.55f), 4, true, 0.80f);
                lvBg.raycastTarget = false;
                var lvTxtGo = ProceduralUiKit.CreateUiObject("Txt", lvGo.transform);
                ProceduralUiKit.StretchFull(lvTxtGo.GetComponent<RectTransform>());
                var lvTxt = lvTxtGo.AddComponent<Text>();
                lvTxt.font = font;
                lvTxt.fontSize = 11;
                lvTxt.fontStyle = FontStyle.Bold;
                lvTxt.alignment = TextAnchor.MiddleCenter;
                lvTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
                lvTxt.color = UiTheme.IvoryText;
                lvTxt.raycastTarget = false;
                lvTxt.SetUiText("LV." + charLevel);
                ProceduralUiKit.AddTextShadow(lvTxt, 0.9f);

                // 角色簡稱/代號
                var nameGo = ProceduralUiKit.CreateUiObject("Name", cardGo.transform);
                ProceduralUiKit.ApplyStretch(nameGo.GetComponent<RectTransform>(),
                    bustSp != null ? new Vector2(0.04f, 0.175f) : new Vector2(0.04f, 0.32f),
                    bustSp != null ? new Vector2(0.96f, 0.305f) : new Vector2(0.96f, 0.80f));
                var nameTxt = nameGo.AddComponent<Text>();
                nameTxt.font = font;
                nameTxt.fontSize = 15;
                nameTxt.fontStyle = FontStyle.Bold;
                nameTxt.alignment = TextAnchor.MiddleCenter;
                nameTxt.color = isDeployed ? UiTheme.GoldBright : Color.white;
                nameTxt.SetLocalized("char/" + charId + ".name");
                ProceduralUiKit.AddTextShadow(nameTxt, 0.95f);

                // Deployed: radiant double golden rim; Standby: crisp pearl hairline rim.
                if (isDeployed)
                {
                    AddOutlineFrame(cardGo.transform, "DeployedRimInner", new Color(1f, 0.94f, 0.68f, 1f), 0f, 7, 1.5f);
                    Image outerRim = AddOutlineFrame(cardGo.transform, "DeployedRimGlow", new Color(1f, 0.82f, 0.38f, 0.92f), 4f, 7, 1.8f);
                    var rimPulse = outerRim.gameObject.AddComponent<UiPulseGlow>();
                    rimPulse.Speed = 2.6f;
                    rimPulse.MinAlpha = 0.40f;
                    rimPulse.MaxAlpha = 0.94f;
                }
                else
                {
                    AddOutlineFrame(cardGo.transform, "StandbyRim", new Color(0.86f, 0.92f, 1f, 0.55f), 0f, 7, 1.0f);
                }

                // 上陣標記（統一皇家尊榮金系語彙：出擊中為亮金底黑棕粗字，待命為清透深藍玻璃銀字）
                var tagGo = ProceduralUiKit.CreateUiObject("StatusTag", cardGo.transform);
                ProceduralUiKit.ApplyStretch(tagGo.GetComponent<RectTransform>(), new Vector2(0.07f, 0.045f), new Vector2(0.93f, 0.158f));
                var tagImg = tagGo.AddComponent<Image>();
                UiComponents.StyleBladeImage(tagImg, isDeployed ? UiTheme.BladeStyle.RadiantGold : UiTheme.BladeStyle.ObsidianGlass, 6);

                var tagTxtGo = ProceduralUiKit.CreateUiObject("Txt", tagGo.transform);
                ProceduralUiKit.StretchFull(tagTxtGo.GetComponent<RectTransform>());
                var tagTxt = tagTxtGo.AddComponent<Text>();
                tagTxt.font = font;
                tagTxt.fontSize = 13;
                tagTxt.fontStyle = FontStyle.Bold;
                tagTxt.alignment = TextAnchor.MiddleCenter;
                tagTxt.color = isDeployed ? new Color(0.14f, 0.07f, 0.02f, 1f) : new Color(0.84f, 0.90f, 0.98f, 0.95f);
                if (isDeployed) tagTxt.SetLocalized("ui.stage.team_slot", slot + 1);
                else tagTxt.SetLocalized("ui.stage.standby");

                _rosterCardItems.Add(cardGo);
            }
        }

        public void DisplayBaseStatus(int baseLevel, int maxLevel, int currentHp, int nextHp, int upgradeGoldCost, bool canAfford)
        {
            RefreshCurrencies();
            bool isMax = baseLevel >= maxLevel;
            if (_baseLevelText != null)
            {
                _baseLevelText.SetLocalized(isMax ? "ui.stage.base_max" : "ui.stage.base_level", baseLevel, maxLevel);
            }
            if (_baseLevelFillImage != null)
            {
                float ratio = Mathf.Clamp01((float)baseLevel / Math.Max(1, maxLevel));
                var fillRt = _baseLevelFillImage.rectTransform;
                fillRt.anchorMin = Vector2.zero;
                fillRt.anchorMax = new Vector2(Mathf.Max(0.05f, ratio), 1f);
                fillRt.offsetMin = Vector2.zero;
                fillRt.offsetMax = Vector2.zero;
            }
            if (_baseProgressPctText != null)
            {
                int pct = Mathf.RoundToInt(Mathf.Clamp01((float)baseLevel / Math.Max(1, maxLevel)) * 100f);
                _baseProgressPctText.SetUiText($"{pct}%");
            }
            if (_baseHpText != null)
            {
                _baseHpText.SetLocalized(isMax ? "ui.stage.hp_max" : "text.ui.stage.hp_upgrade", currentHp, nextHp, nextHp - currentHp);
            }
            if (_btnUpgradeBase != null)
            {
                _btnUpgradeBase.interactable = !isMax && canAfford;
            }
            if (_btnUpgradeBaseText != null)
            {
                _btnUpgradeBaseText.SetLocalized(isMax ? "ui.stage.max" : "ui.stage.upgrade", upgradeGoldCost);
            }
        }

        public void ShowError(string message)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalizedRenderer(loc => Game.Core.Localization.UiFeedbackFormatter.Render(loc, message, false));
        }

        #endregion

        #region 互動事件

        private void RefreshLaunchStatus()
        {
            if (_presenter == null || _btnStartBattle == null) return;
            bool ready = _presenter.CanStartSelectedStage();
            _btnStartBattle.interactable = ready;
            if (_startStatus == null) return;
            var stage = _presenter.GetStages().FirstOrDefault(item => item.StageId == _presenter.SelectedStageId);
            _startStatus.SetLocalized(ready ? "ui.stage.ready" :
                stage?.IsUnlocked == true ? "text.ui.stage.empty_team" : "text.ui.stage.locked_notice");
        }

        public void SelectRecommendedStage(string stageId)
        {
            _presenter?.SelectStage(stageId);
        }

        private void OnClickSelectStage(string stageId)
        {
            if (_presenter != null)
            {
                _presenter.SelectStage(stageId);
            }
        }

        private void OnClickToggleTeamMember(string charId)
        {
            if (_presenter != null)
            {
                _presenter.ToggleTeamMember(charId);
            }
        }

        public void OnClickUpgradeBase()
        {
            if (_presenter == null) return;
            var res = _presenter.UpgradeBase();
            if (res.Ok)
            {
                ShowLocalizedToast("ui.stage.upgraded", res.Value);
            }
        }

        public void OnClickStartBattle()
        {
            if (_presenter == null) return;
            if (GameServices.Navigator?.CurrentScreen != null &&
                !ReferenceEquals(GameServices.Navigator.CurrentScreen, this)) return;

            if (!_presenter.CanStartSelectedStage())
            {
                var summary = _presenter.GetStages();
                var cur = summary?.FirstOrDefault(s => s.StageId == _presenter.SelectedStageId);
                if (cur != null && !cur.IsUnlocked)
                {
                ShowLocalizedToast("text.ui.stage.locked_notice");
                }
                else
                {
                ShowLocalizedToast("text.ui.stage.empty_team");
                }
                return;
            }

            string stageId = _presenter.SelectedStageId;
            BattleRunner runner = FindAnyObjectByType<BattleRunner>();
            if (runner == null)
            {
                ShowLocalizedToast("ui.stage.start_error");
                return;
            }
            if (!runner.StartBattle(stageId))
            {
                ShowError(runner.StartError ?? "game_not_ready");
                return;
            }
            Close();
            runner.GetComponent<BattlePageView>()?.Refresh();
            GameServices.Audio?.PlayBgm(runner.Setup?.Stage?.Bgm);
        }

        private void ShowLocalizedToast(string key, params object[] arguments)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalized(key, arguments);
        }

        public void ShowToast(string message, float duration = 2.5f)
        {
            if (_toastRoot == null || _toastText == null) return;
            if (_toastCoroutine != null)
            {
                StopCoroutine(_toastCoroutine);
                _toastCoroutine = null;
            }
            if (!isActiveAndEnabled)
            {
                _toastText.SetUiText(message);
                return;
            }
            _toastCoroutine = StartCoroutine(DoToast(message, duration));
        }

        private IEnumerator DoToast(string message, float duration)
        {
            _toastText.SetUiText(message);
            _toastRoot.SetActive(true);
            if (_toastCanvasGroup != null) _toastCanvasGroup.alpha = 1f;

            yield return new WaitForSeconds(duration);

            if (_toastCanvasGroup != null)
            {
                float t = 1f;
                while (t > 0f)
                {
                    t -= Time.deltaTime * 3f;
                    _toastCanvasGroup.alpha = Mathf.Clamp01(t);
                    yield return null;
                }
            }
            _toastRoot.SetActive(false);
        }

        private string GetCharacterShortName(string charId)
        {
            return ProceduralUiKit.ResolveCharacterName(charId);
        }

        #endregion

        #region 自動構建 UGUI 階層

        public void EnsureUIHierarchy()
        {
            if (_canvas != null && _stageListRoot != null) return;

            Font defaultFont = ProceduralUiKit.GetDefaultFont();

            // 1. Canvas 與 Scaler 設置
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 15;

            var scaler = GetComponent<CanvasScaler>();
            if (scaler == null) scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null) gameObject.AddComponent<GraphicRaycaster>();
            var layout = GetComponent<ResolutionAdapter>() ?? gameObject.AddComponent<ResolutionAdapter>();

            // 2. 全滿版動態關卡實景背景（打破方框束縛，選中哪關整張世界全景即切換為該戰場）
            var bgGo = ProceduralUiKit.CreateUiObject("BackgroundPanel", transform);
            ProceduralUiKit.StretchFull(bgGo.GetComponent<RectTransform>());
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.sprite = ProceduralUiKit.GetGradientSprite(128, 128, new Color(0.05f, 0.08f, 0.16f, 1f), new Color(0.02f, 0.03f, 0.07f, 1f));
            bgImg.raycastTarget = false;

            var worldStageBgGo = ProceduralUiKit.CreateUiObject("StageWorldBackdrop", bgGo.transform);
            ProceduralUiKit.StretchFull(worldStageBgGo.GetComponent<RectTransform>());
            _worldBackdropImage = worldStageBgGo.AddComponent<Image>();
            _worldBackdropImage.color = Color.clear;
            _worldBackdropImage.preserveAspect = false;
            _worldBackdropImage.raycastTarget = false;

            // 無邊界柔和頂／底大氣霧化漸層：取代所有硬邊方條與底板，讓星圖、圓弧膠囊、角色卡與帝金圓印自然懸浮於陽光城塞全景
            UiComponents.AddVerticalScrim(bgGo.transform, new Vector2(0f, 0.80f), new Vector2(1f, 1f),
                new Color(0.03f, 0.055f, 0.13f, 0.72f), new Color(0.03f, 0.055f, 0.13f, 0f), "TopAtmosphereScrim");
            UiComponents.AddVerticalScrim(bgGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.34f),
                new Color(0.025f, 0.05f, 0.12f, 0f), new Color(0.025f, 0.05f, 0.12f, 0.74f), "BottomDockScrim");
            UiAmbientParticles.Attach(bgGo.transform,
                new Color(1f, 0.88f, 0.52f, 0.54f),
                new Color(0.38f, 0.84f, 1f, 0.44f), 14);

            // 3. 頂部無框浮動導航列（純透明容器，讓返回膠囊、標題與資源膠囊直接浮於漸層天空上，無直角矩形底條）
            var headerGo = ProceduralUiKit.CreateUiObject("TopHeaderBar", transform);
            var headerRt = headerGo.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = Vector2.zero;
            headerRt.sizeDelta = new Vector2(0, 78);

            // 返回大廳圓弧膠囊按鈕
            var backBtnGo = ProceduralUiKit.CreateUiObject("BtnBack", headerGo.transform);
            var backRt = backBtnGo.GetComponent<RectTransform>();
            backRt.anchorMin = new Vector2(0f, 0.5f);
            backRt.anchorMax = new Vector2(0f, 0.5f);
            backRt.pivot = new Vector2(0f, 0.5f);
            backRt.anchoredPosition = new Vector2(28, 0);
            backRt.sizeDelta = new Vector2(148, 44);
            var backImg = backBtnGo.AddComponent<Image>();
            backImg.sprite = GetSmoothPillSprite(
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f),
                44, 160, 1.8f);
            backImg.type = Image.Type.Sliced;
            backImg.color = Color.white;
            _btnBack = backBtnGo.AddComponent<Button>();
            _btnBack.gameObject.AddComponent<UiButtonFx>();
            _btnBack.onClick.AddListener(Close);

            var bTxtGo = ProceduralUiKit.CreateUiObject("Txt", backBtnGo.transform);
            ProceduralUiKit.StretchFull(bTxtGo.GetComponent<RectTransform>());
            _btnBackText = bTxtGo.AddComponent<Text>();
            _btnBackText.font = defaultFont;
            _btnBackText.fontSize = 17;
            _btnBackText.fontStyle = FontStyle.Bold;
            _btnBackText.alignment = TextAnchor.MiddleCenter;
            _btnBackText.color = Color.white;
            _btnBackText.SetUiText("loc:ui.action.back");
            ProceduralUiKit.AddTextShadow(_btnBackText);

            // 標題與副標題
            var titleBoxGo = ProceduralUiKit.CreateUiObject("TitleBox", headerGo.transform);
            var tBoxRt = titleBoxGo.GetComponent<RectTransform>();
            tBoxRt.anchorMin = new Vector2(0f, 0.5f);
            tBoxRt.anchorMax = new Vector2(0f, 0.5f);
            tBoxRt.pivot = new Vector2(0f, 0.5f);
            tBoxRt.anchoredPosition = new Vector2(195, 0);
            tBoxRt.sizeDelta = new Vector2(560, 68);

            var titleGo = ProceduralUiKit.CreateUiObject("Title", titleBoxGo.transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0f, 0.44f), new Vector2(1f, 1f));
            _titleText = titleGo.AddComponent<Text>();
            _titleText.font = defaultFont;
            _titleText.fontSize = 25;
            _titleText.fontStyle = FontStyle.Bold;
            _titleText.alignment = TextAnchor.MiddleLeft;
            _titleText.color = ProceduralUiKit.ThemeTitleGold;
            _titleText.SetUiText("loc:ui.stage.heading");
            ProceduralUiKit.AddTextShadow(_titleText);

            var subGo = ProceduralUiKit.CreateUiObject("SubTitle", titleBoxGo.transform);
            ProceduralUiKit.ApplyStretch(subGo.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0.46f));
            _subTitleText = subGo.AddComponent<Text>();
            _subTitleText.font = defaultFont;
            _subTitleText.fontSize = 15;
            _subTitleText.alignment = TextAnchor.MiddleLeft;
            _subTitleText.color = ProceduralUiKit.ThemeSubCyan;
            _subTitleText.SetUiText("");

            // 右上資源膠囊
            _gemText = CreatePill(headerGo.transform, "GemPill", new Vector2(-28, 0), "3,000", new Color(0.2f, 0.9f, 1f, 1f), defaultFont, "icon_gem");
            _goldText = CreatePill(headerGo.transform, "GoldPill", new Vector2(-202, 0), "5,000", new Color(1f, 0.85f, 0.2f, 1f), defaultFont, "icon_gold");
            _staminaText = CreatePill(headerGo.transform, "StaminaPill", new Vector2(-376, 0), "5/5", new Color(0.3f, 0.95f, 0.6f, 1f), defaultFont, "icon_stamina");

            // 4. 章節分頁浮動列 (ChapterTabBar)、章節星級總進度膠囊與開放式互動星圖畫布 (StageListPanel)
            var tabBarGo = ProceduralUiKit.CreateUiObject("ChapterTabBar", transform);
            var tabBarRt = tabBarGo.GetComponent<RectTransform>();
            tabBarRt.anchorMin = new Vector2(0f, 1f);
            tabBarRt.anchorMax = new Vector2(0f, 1f);
            tabBarRt.pivot = new Vector2(0f, 1f);
            tabBarRt.anchoredPosition = new Vector2(28, -94);
            tabBarRt.sizeDelta = new Vector2(404, 48);

            var tabHlg = tabBarGo.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 12;
            tabHlg.childAlignment = TextAnchor.MiddleLeft;
            tabHlg.childControlWidth = false;
            tabHlg.childControlHeight = false;
            _chapterTabRoot = tabBarGo.transform;

            // 章節星級完成度圓弧膠囊 (★ 0 / 9)
            var chStarPillGo = ProceduralUiKit.CreateUiObject("ChapterStarProgress", transform);
            var chStarPillRt = chStarPillGo.GetComponent<RectTransform>();
            chStarPillRt.anchorMin = chStarPillRt.anchorMax = new Vector2(0f, 1f);
            chStarPillRt.pivot = new Vector2(0f, 1f);
            chStarPillRt.anchoredPosition = new Vector2(456, -97);
            chStarPillRt.sizeDelta = new Vector2(166, 42);
            var chStarPillBg = chStarPillGo.AddComponent<Image>();
            chStarPillBg.sprite = GetSmoothPillSprite(
                new Color(0.12f, 0.18f, 0.32f, 0.90f),
                new Color(0.05f, 0.09f, 0.19f, 0.94f),
                new Color(0.95f, 0.80f, 0.44f, 0.68f),
                42, 166, 1.8f);
            chStarPillBg.type = Image.Type.Sliced;
            chStarPillBg.color = Color.white;
            chStarPillBg.raycastTarget = false;

            var chStarTxtGo = ProceduralUiKit.CreateUiObject("StarsText", chStarPillGo.transform);
            ProceduralUiKit.ApplyStretch(chStarTxtGo.GetComponent<RectTransform>(), new Vector2(0.14f, 0.34f), new Vector2(0.86f, 0.94f));
            _chapterStarsText = chStarTxtGo.AddComponent<Text>();
            _chapterStarsText.font = defaultFont;
            _chapterStarsText.fontSize = 14;
            _chapterStarsText.fontStyle = FontStyle.Bold;
            _chapterStarsText.alignment = TextAnchor.MiddleCenter;
            _chapterStarsText.color = UiTheme.GoldBright;
            _chapterStarsText.raycastTarget = false;
            _chapterStarsText.SetUiText("★ 0 / 9");
            ProceduralUiKit.AddTextShadow(_chapterStarsText, 0.9f);

            var chStarTrackGo = ProceduralUiKit.CreateUiObject("Track", chStarPillGo.transform);
            ProceduralUiKit.ApplyStretch(chStarTrackGo.GetComponent<RectTransform>(), new Vector2(0.16f, 0.14f), new Vector2(0.84f, 0.27f));
            var chStarTrackImg = chStarTrackGo.AddComponent<Image>();
            chStarTrackImg.sprite = GetSmoothPillSprite(
                new Color(0.06f, 0.11f, 0.20f, 0.95f),
                new Color(0.03f, 0.06f, 0.14f, 0.98f),
                new Color(0.95f, 0.80f, 0.44f, 0.44f),
                10, 120, 1.1f);
            chStarTrackImg.type = Image.Type.Sliced;
            chStarTrackImg.color = Color.white;
            chStarTrackImg.raycastTarget = false;

            var chStarFillGo = ProceduralUiKit.CreateUiObject("Fill", chStarTrackGo.transform);
            ProceduralUiKit.ApplyStretch(chStarFillGo.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0f, 1f));
            _chapterStarsFill = chStarFillGo.AddComponent<Image>();
            _chapterStarsFill.sprite = GetSmoothPillSprite(
                UiTheme.GoldBright,
                UiTheme.ChampagneGold,
                new Color(1f, 0.96f, 0.76f, 0.75f),
                10, 120, 0.8f);
            _chapterStarsFill.type = Image.Type.Sliced;
            _chapterStarsFill.color = Color.white;
            _chapterStarsFill.raycastTarget = false;

            var listPanelGo = ProceduralUiKit.CreateUiObject("StageListPanel", transform);
            ProceduralUiKit.ApplyStretch(listPanelGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.258f), new Vector2(0.98f, 0.855f));
            _stageListRoot = listPanelGo.transform;

            // 5. 底部無框開放式編隊與指揮區：無直角暗色底板或硬切線，僅由柔和地面大氣霧化漸層托底（保留 ScrollRect 透明拖曳命中層）
            var teamPanelGo = ProceduralUiKit.CreateUiObject("TeamRosterPanel", transform);
            var teamPanelRt = teamPanelGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(teamPanelRt, new Vector2(0.000f, 0.000f), new Vector2(0.635f, 0.258f));
            var teamHitImg = teamPanelGo.AddComponent<Image>();
            teamHitImg.color = new Color(0f, 0f, 0f, 0.001f);
            var teamMask = teamPanelGo.AddComponent<RectMask2D>();
            teamMask.padding = new Vector4(0f, -10f, 0f, -10f);

            // 編隊標題與人數（左緣對齊頂欄 28px 基準線）
            var tCountGo = ProceduralUiKit.CreateUiObject("TeamCountTitle", teamPanelGo.transform);
            ProceduralUiKit.ApplyStretch(tCountGo.GetComponent<RectTransform>(), new Vector2(0.023f, 0.81f), new Vector2(0.40f, 0.96f));
            _teamCountText = tCountGo.AddComponent<Text>();
            _teamCountText.font = defaultFont;
            _teamCountText.fontSize = 17;
            _teamCountText.fontStyle = FontStyle.Bold;
            _teamCountText.alignment = TextAnchor.MiddleLeft;
            _teamCountText.color = UiTheme.GoldBright;
            _teamCountText.raycastTarget = false;
            _teamCountText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_teamCountText, 0.95f);

            // 10 格視覺化出戰編制圓形光珠指示點
            _squadSlotPips.Clear();
            var pipRowGo = ProceduralUiKit.CreateUiObject("SquadSlotPips", teamPanelGo.transform);
            var pipRowRt = pipRowGo.GetComponent<RectTransform>();
            pipRowRt.anchorMin = new Vector2(0.285f, 0.885f);
            pipRowRt.anchorMax = new Vector2(0.285f, 0.885f);
            pipRowRt.pivot = new Vector2(0f, 0.5f);
            pipRowRt.sizeDelta = new Vector2(210f, 14f);
            Sprite pearlPipSprite = GetCircleMedallionSprite(
                Color.white,
                new Color(0.84f, 0.88f, 0.96f, 1f),
                Color.white,
                new Color(1f, 1f, 1f, 0.35f),
                48);
            for (int p = 0; p < 10; p++)
            {
                var pipGo = ProceduralUiKit.CreateUiObject($"SlotPip_{p}", pipRowGo.transform);
                var pipRt = pipGo.GetComponent<RectTransform>();
                pipRt.anchorMin = pipRt.anchorMax = new Vector2(0f, 0.5f);
                pipRt.pivot = new Vector2(0f, 0.5f);
                pipRt.anchoredPosition = new Vector2(p * 18f, 0f);
                pipRt.sizeDelta = new Vector2(10f, 10f);
                var pipImg = pipGo.AddComponent<Image>();
                pipImg.sprite = pearlPipSprite;
                pipImg.preserveAspect = true;
                pipImg.color = new Color(0.32f, 0.40f, 0.54f, 0.45f);
                pipImg.raycastTarget = false;
                _squadSlotPips.Add(pipImg);
            }

            var rHintGo = ProceduralUiKit.CreateUiObject("RosterScrollHint", teamPanelGo.transform);
            ProceduralUiKit.ApplyStretch(rHintGo.GetComponent<RectTransform>(), new Vector2(0.68f, 0.81f), new Vector2(0.976f, 0.96f));
            _rosterHintText = rHintGo.AddComponent<Text>();
            _rosterHintText.font = defaultFont;
            _rosterHintText.fontSize = 13;
            _rosterHintText.fontStyle = FontStyle.Bold;
            _rosterHintText.alignment = TextAnchor.MiddleRight;
            _rosterHintText.color = new Color(0.84f, 0.88f, 0.96f, 0.82f);
            _rosterHintText.raycastTarget = false;
            _rosterHintText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_rosterHintText, 0.9f);

            // 角色列表 Grid（保留 TeamRosterPanel/RosterGrid/Char_<id>/Portrait 測試路徑）
            var gridGo = ProceduralUiKit.CreateUiObject("RosterGrid", teamPanelGo.transform);
            var gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 0.05f);
            gridRt.anchorMax = new Vector2(0f, 0.78f);
            gridRt.pivot = new Vector2(0f, 0.5f);
            gridRt.anchoredPosition = Vector2.zero;
            gridRt.sizeDelta = Vector2.zero;

            var hlg = gridGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 12;
            hlg.padding = new RectOffset(28, 28, 0, 0);
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            var gridFitter = gridGo.AddComponent<ContentSizeFitter>();
            gridFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            gridFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
            _rosterGridRoot = gridGo.transform;

            var teamScroll = teamPanelGo.AddComponent<ScrollRect>();
            teamScroll.viewport = teamPanelRt;
            teamScroll.content = gridRt;
            teamScroll.horizontal = true;
            teamScroll.vertical = false;
            teamScroll.movementType = ScrollRect.MovementType.Clamped;
            teamScroll.scrollSensitivity = 28f;

            var scrollCueGo = ProceduralUiKit.CreateUiObject("RosterScrollCue", teamPanelGo.transform);
            ProceduralUiKit.ApplyStretch(scrollCueGo.GetComponent<RectTransform>(), new Vector2(0.955f, 0.05f), new Vector2(1f, 0.78f));
            var scrollCueBg = scrollCueGo.AddComponent<Image>();
            scrollCueBg.sprite = UiTheme.GetHorizontalScrimSprite(new Color(0.02f, 0.035f, 0.08f, 0f), new Color(0.02f, 0.035f, 0.08f, 0.90f));
            scrollCueBg.raycastTarget = false;
            var scrollCueTxtGo = ProceduralUiKit.CreateUiObject("Arrow", scrollCueGo.transform);
            ProceduralUiKit.StretchFull(scrollCueTxtGo.GetComponent<RectTransform>());
            var scrollCueTxt = scrollCueTxtGo.AddComponent<Text>();
            scrollCueTxt.font = defaultFont;
            scrollCueTxt.fontSize = 24;
            scrollCueTxt.fontStyle = FontStyle.Bold;
            scrollCueTxt.alignment = TextAnchor.MiddleCenter;
            scrollCueTxt.color = UiTheme.GoldBright;
            scrollCueTxt.raycastTarget = false;
            scrollCueTxt.SetUiText(">");
            ProceduralUiKit.AddTextShadow(scrollCueTxt, 0.95f);
            scrollCueGo.SetActive(false);
            _rosterScrollArrow = scrollCueGo;

            // 5.2 底部右側無框開放式主堡整備與圓形出擊星印區（純透明容器，徹底消除任何矩形底板與硬邊分割線）
            var bottomRightGo = ProceduralUiKit.CreateUiObject("BottomActionBar", transform);
            ProceduralUiKit.ApplyStretch(bottomRightGo.GetComponent<RectTransform>(), new Vector2(0.635f, 0.000f), new Vector2(1.000f, 0.258f));

            // 左側無框開放式主堡整備 HUD（以圓形主堡星紋章＋圓弧進度條＋圓弧膠囊強化鍵呈現）
            var basePanelGo = ProceduralUiKit.CreateUiObject("BastionFortifyPanel", bottomRightGo.transform);
            ProceduralUiKit.ApplyStretch(basePanelGo.GetComponent<RectTransform>(), new Vector2(0.03f, 0.08f), new Vector2(0.60f, 0.88f));

            var crestHaloGo = ProceduralUiKit.CreateUiObject("BastionCrestHalo", basePanelGo.transform);
            var crestHaloRt = crestHaloGo.GetComponent<RectTransform>();
            crestHaloRt.anchorMin = crestHaloRt.anchorMax = new Vector2(0f, 0.81f);
            crestHaloRt.pivot = new Vector2(0.5f, 0.5f);
            crestHaloRt.anchoredPosition = new Vector2(24f, 0f);
            crestHaloRt.sizeDelta = new Vector2(68f, 68f);
            var crestHaloImg = crestHaloGo.AddComponent<Image>();
            crestHaloImg.sprite = UiTheme.GetRadialGlowSprite(new Color(0.38f, 0.86f, 1f, 0.36f));
            crestHaloImg.raycastTarget = false;

            var crestOrbGo = ProceduralUiKit.CreateUiObject("BastionCrestOrb", basePanelGo.transform);
            var crestOrbRt = crestOrbGo.GetComponent<RectTransform>();
            crestOrbRt.anchorMin = crestOrbRt.anchorMax = new Vector2(0f, 0.81f);
            crestOrbRt.pivot = new Vector2(0.5f, 0.5f);
            crestOrbRt.anchoredPosition = new Vector2(24f, 0f);
            crestOrbRt.sizeDelta = new Vector2(44f, 44f);
            var crestOrbImg = crestOrbGo.AddComponent<Image>();
            crestOrbImg.sprite = GetCircleMedallionSprite(
                new Color(0.20f, 0.50f, 0.78f, 0.96f),
                new Color(0.06f, 0.16f, 0.34f, 0.98f),
                new Color(0.62f, 0.94f, 1f, 0.96f),
                new Color(0.76f, 0.96f, 1f, 0.52f),
                128);
            crestOrbImg.preserveAspect = true;
            crestOrbImg.raycastTarget = false;

            var crestSymGo = ProceduralUiKit.CreateUiObject("Symbol", crestOrbGo.transform);
            ProceduralUiKit.StretchFull(crestSymGo.GetComponent<RectTransform>());
            var crestSymTxt = crestSymGo.AddComponent<Text>();
            crestSymTxt.font = defaultFont;
            crestSymTxt.fontSize = 18;
            crestSymTxt.fontStyle = FontStyle.Bold;
            crestSymTxt.alignment = TextAnchor.MiddleCenter;
            crestSymTxt.color = new Color(0.88f, 0.98f, 1f, 1f);
            crestSymTxt.raycastTarget = false;
            crestSymTxt.SetUiText("✦");
            ProceduralUiKit.AddTextShadow(crestSymTxt, 0.85f);

            var blGo = ProceduralUiKit.CreateUiObject("BaseLevelText", basePanelGo.transform);
            ProceduralUiKit.ApplyStretch(blGo.GetComponent<RectTransform>(), new Vector2(0f, 0.69f), new Vector2(0.78f, 0.94f), 58f, 0f, 4f, 0f);
            _baseLevelText = blGo.AddComponent<Text>();
            _baseLevelText.font = defaultFont;
            _baseLevelText.fontSize = 18;
            _baseLevelText.fontStyle = FontStyle.Bold;
            _baseLevelText.alignment = TextAnchor.MiddleLeft;
            _baseLevelText.color = new Color(0.72f, 0.94f, 1f, 1f);
            _baseLevelText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_baseLevelText);

            var pctGo = ProceduralUiKit.CreateUiObject("BaseProgressPct", basePanelGo.transform);
            ProceduralUiKit.ApplyStretch(pctGo.GetComponent<RectTransform>(), new Vector2(0.78f, 0.69f), new Vector2(0.98f, 0.94f));
            _baseProgressPctText = pctGo.AddComponent<Text>();
            _baseProgressPctText.font = defaultFont;
            _baseProgressPctText.fontSize = 15;
            _baseProgressPctText.fontStyle = FontStyle.Bold;
            _baseProgressPctText.alignment = TextAnchor.MiddleRight;
            _baseProgressPctText.color = UiTheme.GoldBright;
            _baseProgressPctText.raycastTarget = false;
            _baseProgressPctText.SetUiText("5%");
            ProceduralUiKit.AddTextShadow(_baseProgressPctText);

            var baseBarTrackGo = ProceduralUiKit.CreateUiObject("BaseProgressTrack", basePanelGo.transform);
            ProceduralUiKit.ApplyStretch(baseBarTrackGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.52f), new Vector2(0.98f, 0.59f));
            var baseBarTrackImg = baseBarTrackGo.AddComponent<Image>();
            baseBarTrackImg.sprite = GetSmoothPillSprite(
                new Color(0.05f, 0.11f, 0.22f, 0.92f),
                new Color(0.03f, 0.06f, 0.14f, 0.96f),
                new Color(0.50f, 0.86f, 1f, 0.54f),
                16, 256, 1.4f);
            baseBarTrackImg.type = Image.Type.Sliced;
            baseBarTrackImg.color = Color.white;
            baseBarTrackImg.raycastTarget = false;

            var baseBarFillGo = ProceduralUiKit.CreateUiObject("BaseProgressFill", baseBarTrackGo.transform);
            ProceduralUiKit.ApplyStretch(baseBarFillGo.GetComponent<RectTransform>(), Vector2.zero, new Vector2(0.05f, 1f));
            _baseLevelFillImage = baseBarFillGo.AddComponent<Image>();
            _baseLevelFillImage.sprite = GetSmoothPillSprite(
                new Color(0.46f, 0.95f, 1f, 1f),
                new Color(0.20f, 0.70f, 0.96f, 1f),
                new Color(0.86f, 0.99f, 1f, 0.75f),
                16, 160, 1.0f);
            _baseLevelFillImage.type = Image.Type.Sliced;
            _baseLevelFillImage.color = Color.white;
            _baseLevelFillImage.raycastTarget = false;

            var bhpGo = ProceduralUiKit.CreateUiObject("BaseHpText", basePanelGo.transform);
            ProceduralUiKit.ApplyStretch(bhpGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.31f), new Vector2(0.98f, 0.49f));
            _baseHpText = bhpGo.AddComponent<Text>();
            _baseHpText.font = defaultFont;
            _baseHpText.fontSize = 14;
            _baseHpText.fontStyle = FontStyle.Bold;
            _baseHpText.alignment = TextAnchor.MiddleLeft;
            _baseHpText.color = new Color(0.92f, 0.97f, 1f, 0.96f);
            _baseHpText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_baseHpText);

            var upGo = ProceduralUiKit.CreateUiObject("BtnUpgradeBase", basePanelGo.transform);
            ProceduralUiKit.ApplyStretch(upGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.03f), new Vector2(0.98f, 0.27f));
            var upBg = upGo.AddComponent<Image>();
            upBg.sprite = GetSmoothPillSprite(
                new Color(0.18f, 0.48f, 0.74f, 0.92f),
                new Color(0.08f, 0.24f, 0.46f, 0.95f),
                new Color(0.60f, 0.94f, 1f, 0.92f),
                52, 280, 2.0f);
            upBg.type = Image.Type.Sliced;
            upBg.color = Color.white;
            _btnUpgradeBase = upGo.AddComponent<Button>();
            _btnUpgradeBase.gameObject.AddComponent<UiButtonFx>();
            _btnUpgradeBase.onClick.AddListener(OnClickUpgradeBase);

            var upTxtGo = ProceduralUiKit.CreateUiObject("Text", upGo.transform);
            ProceduralUiKit.StretchFull(upTxtGo.GetComponent<RectTransform>(), 16f);
            _btnUpgradeBaseText = upTxtGo.AddComponent<Text>();
            _btnUpgradeBaseText.font = defaultFont;
            _btnUpgradeBaseText.fontSize = 15;
            _btnUpgradeBaseText.fontStyle = FontStyle.Bold;
            _btnUpgradeBaseText.alignment = TextAnchor.MiddleCenter;
            _btnUpgradeBaseText.color = Color.white;
            _btnUpgradeBaseText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_btnUpgradeBaseText);

            // 右下角旗艦圓形帝金星印出擊徽章 (Circular Imperial-Gold Astral Seal Medallion — 徹底告別方格感)
            var sortieBloomGo = ProceduralUiKit.CreateUiObject("SortieBloom", bottomRightGo.transform);
            var sortieBloomRt = sortieBloomGo.GetComponent<RectTransform>();
            sortieBloomRt.anchorMin = sortieBloomRt.anchorMax = new Vector2(0.80f, 0.49f);
            sortieBloomRt.pivot = new Vector2(0.5f, 0.5f);
            sortieBloomRt.anchoredPosition = Vector2.zero;
            sortieBloomRt.sizeDelta = new Vector2(276f, 276f);
            var sortieBloomImg = sortieBloomGo.AddComponent<Image>();
            sortieBloomImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.82f, 0.34f, 0.54f));
            sortieBloomImg.raycastTarget = false;
            var sortiePulse = sortieBloomGo.AddComponent<UiPulseGlow>();
            sortiePulse.Speed = 1.9f;
            sortiePulse.MinAlpha = 0.55f;
            sortiePulse.MaxAlpha = 0.96f;

            var sortieRingGo = ProceduralUiKit.CreateUiObject("SortieAstralRing", bottomRightGo.transform);
            var sortieRingRt = sortieRingGo.GetComponent<RectTransform>();
            sortieRingRt.anchorMin = sortieRingRt.anchorMax = new Vector2(0.80f, 0.49f);
            sortieRingRt.pivot = new Vector2(0.5f, 0.5f);
            sortieRingRt.anchoredPosition = Vector2.zero;
            sortieRingRt.sizeDelta = new Vector2(248f, 248f);
            var sortieRingImg = sortieRingGo.AddComponent<Image>();
            sortieRingImg.sprite = UiTheme.GetAstralSigilSprite(
                new Color(1f, 0.94f, 0.64f, 1.0f),
                new Color(0.52f, 0.92f, 1f, 0.65f));
            sortieRingImg.raycastTarget = false;
            var sortieSpinner = sortieRingGo.AddComponent<UiAmbientSpinner>();
            sortieSpinner.DegreesPerSecond = 9f;

            var sortieGo = ProceduralUiKit.CreateUiObject("BtnStartBattle", bottomRightGo.transform);
            var sortieRt = sortieGo.GetComponent<RectTransform>();
            sortieRt.anchorMin = sortieRt.anchorMax = new Vector2(0.80f, 0.49f);
            sortieRt.pivot = new Vector2(0.5f, 0.5f);
            sortieRt.anchoredPosition = Vector2.zero;
            sortieRt.sizeDelta = new Vector2(204f, 204f);
            var sortieImg = sortieGo.AddComponent<Image>();
            sortieImg.sprite = GetCircleMedallionSprite(
                new Color(1f, 0.93f, 0.54f, 1f),
                new Color(0.84f, 0.48f, 0.06f, 1f),
                new Color(1f, 0.98f, 0.84f, 1f),
                new Color(1f, 0.94f, 0.72f, 0.76f),
                256);
            sortieImg.preserveAspect = true;
            sortieImg.color = Color.white;
            _btnStartBattle = sortieGo.AddComponent<Button>();
            _btnStartBattle.gameObject.AddComponent<UiButtonFx>();
            _btnStartBattle.onClick.AddListener(OnClickStartBattle);

            var sTxtGo = ProceduralUiKit.CreateUiObject("Text", sortieGo.transform);
            ProceduralUiKit.StretchFull(sTxtGo.GetComponent<RectTransform>(), 20f);
            _btnStartBattleText = sTxtGo.AddComponent<Text>();
            _btnStartBattleText.font = defaultFont;
            _btnStartBattleText.fontSize = 23;
            _btnStartBattleText.lineSpacing = 1.12f;
            _btnStartBattleText.fontStyle = FontStyle.Bold;
            _btnStartBattleText.alignment = TextAnchor.MiddleCenter;
            _btnStartBattleText.color = new Color(0.14f, 0.06f, 0.01f, 1f);
            _btnStartBattleText.SetUiText("loc:ui.stage.launch");
            var sTxtShadow = sTxtGo.AddComponent<Shadow>();
            sTxtShadow.effectColor = new Color(1f, 0.95f, 0.72f, 0.45f);
            sTxtShadow.effectDistance = new Vector2(0f, -1f);

            // 關卡摘要固定在星圖右上方，候補及出擊保持在底部。
            var detailGo = ProceduralUiKit.CreateUiObject("StageDetailPanel", transform);
            var detailRt = detailGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(detailRt, new Vector2(.69f, .685f), new Vector2(.978f, .862f));
            var detailImage = detailGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(detailImage, UiTheme.HairlineSubtle, 14, 1.08f);
            detailImage.raycastTarget = false;

            var previewGo = ProceduralUiKit.CreateUiObject("StagePreview", detailGo.transform);
            _stagePreviewImage = previewGo.AddComponent<Image>();
            _stagePreviewImage.color = Color.clear;
            _stagePreviewImage.raycastTarget = false;
            _stagePreviewImage.enabled = false;

            var badgeGo = ProceduralUiKit.CreateUiObject("ThreatAlertBadge", detailGo.transform);
            ProceduralUiKit.ApplyStretch(badgeGo.GetComponent<RectTransform>(), new Vector2(.045f, .33f), new Vector2(.95f, .56f));
            _threatBadgeBg = badgeGo.AddComponent<Image>();
            _threatBadgeBg.color = Color.clear;
            _threatBadgeBg.raycastTarget = false;
            UiComponents.AddLeftAccentStrip(badgeGo.transform, UiTheme.TacticalCyan, 3f, 4f);
            _threatBadgeRoot = badgeGo;

            var badgeTxtGo = ProceduralUiKit.CreateUiObject("Text", badgeGo.transform);
            _threatBadgeText = badgeTxtGo.AddComponent<Text>();
            ProceduralUiKit.StretchFull(badgeTxtGo.GetComponent<RectTransform>(), 6f);
            _threatBadgeText.font = defaultFont;
            _threatBadgeText.fontSize = 18;
            _threatBadgeText.resizeTextForBestFit = true;
            _threatBadgeText.resizeTextMinSize = 14;
            _threatBadgeText.resizeTextMaxSize = 18;
            _threatBadgeText.alignment = TextAnchor.MiddleCenter;
            _threatBadgeText.raycastTarget = false;
            _threatBadgeText.SetUiText("loc:text.ui.stage.shockwave_short");

            _selectedStageTitleText = ProceduralUiKit.CreateText(detailGo.transform, "SelectedStage", "",
                new Vector2(.05f, .61f), new Vector2(.95f, .95f), 23, UiTheme.IvoryText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap);
            _briefingEyebrowText = ProceduralUiKit.CreateText(detailGo.transform, "StageProgress", "",
                new Vector2(.05f, .08f), new Vector2(.95f, .30f), 17, UiTheme.GoldBright, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap);
            _startStatus = ProceduralUiKit.CreateText(bottomRightGo.transform, "LaunchStatus", "",
                new Vector2(.02f, .82f), new Vector2(.96f, .98f), 18, UiTheme.IvoryText, TextAnchor.MiddleRight, HorizontalWrapMode.Wrap);
            ProceduralUiKit.AddTextShadow(_startStatus, 0.95f);
            _rewardTileIconImage = null;
            _rewardTileCountText = null;

            // 7. Toast Banner
            var toastGo = ProceduralUiKit.CreateUiObject("ToastBanner", transform);
            var toastRt = toastGo.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 0.25f);
            toastRt.anchorMax = new Vector2(0.5f, 0.25f);
            toastRt.sizeDelta = new Vector2(620, 52);
            var toastImg = toastGo.AddComponent<Image>();
            toastImg.sprite = ProceduralUiKit.GetPillSprite(620, 52, new Color(0.06f, 0.09f, 0.15f, 0.96f), new Color(0f, 0.85f, 1f, 0.8f));
            _toastCanvasGroup = toastGo.AddComponent<CanvasGroup>();
            _toastRoot = toastGo;

            var tTxtGo = ProceduralUiKit.CreateUiObject("Txt", toastGo.transform);
            ProceduralUiKit.StretchFull(tTxtGo.GetComponent<RectTransform>(), 8);
            _toastText = tTxtGo.AddComponent<Text>();
            _toastText.font = defaultFont;
            _toastText.fontSize = 18;
            _toastText.alignment = TextAnchor.MiddleCenter;
            _toastText.color = new Color(1f, 0.95f, 0.75f, 1f);
            _toastText.SetUiText("loc:ui.common.notice");
            _toastRoot.SetActive(false);

            layout.FitContent(headerGo.transform as RectTransform, tabBarGo.transform as RectTransform, chStarPillGo.transform as RectTransform,
                listPanelGo.transform as RectTransform, teamPanelRt, bottomRightGo.transform as RectTransform, detailRt, toastRt);
            RefreshChapterTabs();
        }

        private Text CreatePill(Transform parent, string name, Vector2 pos, string initVal, Color textColor, Font font, string iconName = null)
        {
            var pillGo = ProceduralUiKit.CreateUiObject(name, parent);
            var rt = pillGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(166, 42);

            var bgGo = ProceduralUiKit.CreateUiObject("Bg", pillGo.transform);
            ProceduralUiKit.StretchFull(bgGo.GetComponent<RectTransform>());
            var img = bgGo.AddComponent<Image>();
            img.sprite = GetSmoothPillSprite(
                new Color(0.10f, 0.16f, 0.28f, 0.88f),
                new Color(0.05f, 0.09f, 0.18f, 0.92f),
                new Color(textColor.r, textColor.g, textColor.b, 0.62f),
                42, 180, 1.7f);
            img.type = Image.Type.Sliced;
            img.color = Color.white;

            // Left resource icon (same UI/Icons set as Lobby & Gacha headers) with a soft tinted halo.
            Sprite iconSp = string.IsNullOrEmpty(iconName) ? null : LobbyView.TryLoadIconSprite(iconName);
            float textLeftPad = 14f;
            if (iconSp != null)
            {
                var haloGo = ProceduralUiKit.CreateUiObject("IconHalo", pillGo.transform);
                var haloRt = haloGo.GetComponent<RectTransform>();
                haloRt.anchorMin = haloRt.anchorMax = new Vector2(0f, 0.5f);
                haloRt.pivot = new Vector2(0.5f, 0.5f);
                haloRt.anchoredPosition = new Vector2(26, 0);
                haloRt.sizeDelta = new Vector2(42, 42);
                var haloImg = haloGo.AddComponent<Image>();
                haloImg.sprite = UiTheme.GetRadialGlowSprite(new Color(textColor.r, textColor.g, textColor.b, 0.34f));
                haloImg.raycastTarget = false;

                var iconGo = ProceduralUiKit.CreateUiObject("Icon", pillGo.transform);
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0.5f, 0.5f);
                iconRt.anchoredPosition = new Vector2(26, 0);
                iconRt.sizeDelta = new Vector2(26, 26);
                var iconImg = iconGo.AddComponent<Image>();
                iconImg.sprite = iconSp;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
                textLeftPad = 46f;
            }

            var txtGo = ProceduralUiKit.CreateUiObject("ValueText", pillGo.transform);
            ProceduralUiKit.ApplyStretch(txtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, textLeftPad, 4f, 16f, 4f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 19;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = iconSp != null ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter;
            txt.color = textColor;
            txt.SetUiText(initVal);
            ProceduralUiKit.AddTextShadow(txt, 0.9f);

            return txt;
        }

        private static readonly Dictionary<string, Sprite> _smoothPillCache = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, Sprite> _circleMedallionCache = new Dictionary<string, Sprite>();

        // 抗鋸齒 SDF 圓弧膠囊精靈（真半圓端點＋上緣玻璃反光＋9-Slice 可任意拉寬，徹底取代尖角方格）
        private static Sprite GetSmoothPillSprite(Color top, Color bot, Color border, int height = 64, int width = 256, float borderPx = 2.0f)
        {
            string key = $"pill_{width}x{height}_{ColorUtility.ToHtmlStringRGBA(top)}_{ColorUtility.ToHtmlStringRGBA(bot)}_{ColorUtility.ToHtmlStringRGBA(border)}_{borderPx:F1}";
            if (_smoothPillCache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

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
            _smoothPillCache[key] = sp;
            return sp;
        }

        // 抗鋸齒 SDF 立體圓形紋章徽章（半球金屬高光＋雕紋同心內環＋外發光細圈，用於出擊圓形星印與關卡天體節點）
        private static Sprite GetCircleMedallionSprite(Color centerCol, Color edgeCol, Color outerRim, Color innerRing, int size = 256)
        {
            string key = $"med_{size}_{ColorUtility.ToHtmlStringRGBA(centerCol)}_{ColorUtility.ToHtmlStringRGBA(edgeCol)}_{ColorUtility.ToHtmlStringRGBA(outerRim)}_{ColorUtility.ToHtmlStringRGBA(innerRing)}";
            if (_circleMedallionCache.TryGetValue(key, out Sprite cached) && cached != null) return cached;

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

                    // 3D 凸面金屬打光（高光略偏左上）
                    float ldx = nx + 0.20f;
                    float ldy = ny - 0.28f;
                    float lightT = Mathf.Clamp01(Mathf.Sqrt(ldx * ldx + ldy * ldy) * 0.72f);
                    Color col = Color.Lerp(centerCol, edgeCol, lightT);

                    // 頂部月牙高光層
                    if (rNorm < 0.84f && ny > 0.14f)
                    {
                        float gloss = Mathf.Clamp01((ny - 0.14f) * 1.15f) * Mathf.Clamp01((0.84f - rNorm) * 4f) * 0.22f;
                        col.r = Mathf.Clamp01(col.r + gloss);
                        col.g = Mathf.Clamp01(col.g + gloss);
                        col.b = Mathf.Clamp01(col.b + gloss);
                    }

                    // 雕紋同心內圈
                    float innerDist = Mathf.Abs(rNorm - 0.855f);
                    float innerMask = Mathf.Clamp01(1f - innerDist / 0.015f) * innerRing.a;
                    col = Color.Lerp(col, new Color(innerRing.r, innerRing.g, innerRing.b, col.a), innerMask);

                    // 精緻外圍金屬邊圈
                    float rimMask = Mathf.Clamp01((rNorm - 0.935f) / 0.032f);
                    col = Color.Lerp(col, outerRim, rimMask * outerRim.a);
                    col.a = Mathf.Lerp(col.a, Mathf.Max(col.a, outerRim.a), rimMask) * edgeAlpha;

                    pixels[y * size + x] = (Color32)col;
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            var sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            _circleMedallionCache[key] = sp;
            return sp;
        }

        // Thin chamfered outline-only rim (transparent interior) used for selection / deployed glow frames.
        private static Image AddOutlineFrame(Transform parent, string name, Color color, float outset, int chamfer, float thickness)
        {
            var go = ProceduralUiKit.CreateUiObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(-outset, -outset);
            rt.offsetMax = new Vector2(outset, outset);
            var img = go.AddComponent<Image>();
            Color clear = new Color(color.r, color.g, color.b, 0f);
            img.sprite = UiTheme.GetChamferedSprite(clear, clear, color, chamfer, false, false);
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1f / Mathf.Max(0.25f, thickness);
            img.raycastTarget = false;
            return img;
        }

        private static Sprite TryLoadBattleBackgroundSprite(string bgKey)
        {
            if (string.IsNullOrEmpty(bgKey)) return null;
            var assets = GameServices.Assets;
            if (assets != null)
            {
                Sprite loaded = assets.LoadSprite(bgKey);
                if (loaded != null && loaded != assets.Placeholder) return loaded;
            }
            string shortName = bgKey.StartsWith("battle/bg/", StringComparison.Ordinal) ? bgKey.Substring("battle/bg/".Length) : bgKey;
            return AssetService.ResolveStreamingSprite(
                $"stage_bg_{shortName}",
                new[] { $"Battle/Backgrounds/{shortName}.png" },
                new Vector2(0.5f, 0.5f),
                "[StageSelectView]");
        }

        private static Sprite TryLoadCharacterBustSprite(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return null;
            return AssetService.ResolveStreamingSprite(
                $"stage_bust_{charId}",
                new[] { $"Portraits/{charId}_bust.png", $"Portraits/{charId}.png" },
                new Vector2(0.5f, 0.5f),
                "[StageSelectView]");
        }

        #endregion
    }
}
