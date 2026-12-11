#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Core.Gallery;
using Game.Core.Story;
using Game.Domain;
using Game.Domain.Events;
using Game.Domain.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 劇情中心、CG 圖鑑與回憶紀錄畫面 (OPT-6 / ARCH-04 / ARCH-07)。
    /// 整合主線序章、角色 1～5 章好感路線進度 (CharacterRouteService)、
    /// 分級過濾 CG 圖鑑 (GalleryService)、以及多結局解鎖紀錄 (PlayerState.Endings)。
    /// </summary>
    public sealed class StoryHubView : UnityScreenBase
    {
        private GameCore _core;
        private GameCore _subscribedCore;
        private GalleryService _galleryService;

        // 分頁索引: 0=主線, 1=角色路線, 2=CG圖鑑, 3=結局記錄
        public const int TAB_MAIN = 0;
        public const int TAB_ROUTES = 1;
        public const int TAB_GALLERY = 2;
        public const int TAB_ENDINGS = 3;

        private int _currentTab = TAB_MAIN;
        private Button[] _tabButtons = new Button[4];
        private RectTransform[] _tabPanels = new RectTransform[4];

        // CG 全螢幕預覽彈窗
        private GameObject _cgPreviewModal;
        private Image _cgPreviewImage;
        private Text _cgPreviewTitle;
        private Button _cgPreviewCloseBtn;

        // 分支拓樸圖彈窗 (M3-6)
        private GameObject _branchGraphModal;
        private Text _branchGraphTitle;
        private Text _branchGraphContentText;
        private Button _branchGraphCloseBtn;

        // 測試與檢核屬性
        public int CurrentTab => _currentTab;
        public GalleryService Gallery => _galleryService;
        public bool IsCgPreviewOpen => _cgPreviewModal != null && _cgPreviewModal.activeSelf;
        public bool IsBranchGraphModalOpen => _branchGraphModal != null && _branchGraphModal.activeSelf;
        public StoryBranchGraph CurrentBranchGraph { get; private set; }
        public string LastPreviewedCg { get; private set; }
        public string LastError { get; private set; }
        public override string ScreenId => "StoryHubUI";

        public void Initialize(GameCore core, GalleryService galleryService = null)
        {
            _core = core ?? throw new ArgumentNullException(nameof(core));
            _galleryService = galleryService ?? new GalleryService();
            GameServices.Clearing -= OnServicesClearing;
            if (ReferenceEquals(_core, GameServices.Core)) GameServices.Clearing += OnServicesClearing;
            UnregisterCoreEvents();
            _subscribedCore = _core;
            _subscribedCore.Bus.Subscribe(OnDomainEventChanged);

            EnsureUiHierarchy();
            Refresh();
        }

        public void InitializeForTesting(GameCore core, GalleryService galleryService = null)
        {
            Initialize(core, galleryService);
        }

        public override void OnResume()
        {
            base.OnResume();
            RefreshForRatingChange();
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
            if (_core == null) return;
            Refresh();
            if (IsCgPreviewOpen && !IsCgAllowed(LastPreviewedCg))
            {
                CloseCgPreview();
                if (_cgPreviewImage != null) _cgPreviewImage.sprite = null;
                LastPreviewedCg = null;
            }
        }

        private bool IsCgAllowed(string cgId)
        {
            if (string.IsNullOrEmpty(cgId) || GalleryService.IsPurchaseOnly(cgId)) return false;
            var cgDef = _galleryService?.GetCg(cgId);
            if (GalleryService.IsPurchaseOnly(cgDef?.ArtKey)) return false;
            var policy = _core?.Rating ?? GameServices.Rating;
            if (policy == null) return true;
            if (cgDef != null && !policy.Allows(cgDef.Rating)) return false;
            var assets = GameServices.Assets;
            if (assets?.Catalog != null)
            {
                var resolution = StoryVisualAssetResolver.Cg(assets.Catalog, policy, cgId);
                if (!resolution.Allowed && resolution.Reason != "NotFoundInManifest") return false;
                if (resolution.Allowed && assets.Rating != null && !assets.Rating.Allows(resolution.Entry.Rating)) return false;
            }
            return true;
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
            _core = null;
            _galleryService = null;
            CurrentBranchGraph = null;
            LastPreviewedCg = null;
            if (_cgPreviewImage != null) _cgPreviewImage.sprite = null;
            if (_cgPreviewModal != null) _cgPreviewModal.SetActive(false);
            if (_branchGraphModal != null) _branchGraphModal.SetActive(false);
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
        }

        private void Awake()
        {
            EnsureUiHierarchy();
        }

        private void EnsureUiHierarchy()
        {
            if (_tabPanels[0] != null) return;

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

            // 背景底圖
            GameObject bgGo = ProceduralUiKit.CreateUiObject("Background", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            Image bgImg = bgGo.AddComponent<Image>();
            Sprite bgSp = AssetService.ResolveStreamingSprite("bg_lobby_night", new[] { "Backgrounds/lobby_night.png", "Backgrounds/lobby_default.png" }, new Vector2(0.5f, 0.5f), "[StoryHubView]");
            if (bgSp != null)
            {
                bgImg.sprite = bgSp;
                bgImg.color = new Color(0.24f, 0.28f, 0.38f, 1f);
            }
            else
            {
                bgImg.color = new Color(0.06f, 0.08f, 0.12f, 1f);
            }

            // 頂部導航欄 (標題 + 返回按鈕)
            BuildTopBar();

            // 分頁標籤切換欄
            BuildTabBar();

            // 四大分頁內容容器
            for (int i = 0; i < 4; i++)
            {
                string tabName = i switch
                {
                    TAB_MAIN => "MainStoryPanel",
                    TAB_ROUTES => "RoutesPanel",
                    TAB_GALLERY => "GalleryPanel",
                    TAB_ENDINGS => "EndingsPanel",
                    _ => "Panel_" + i
                };

                GameObject pGo = ProceduralUiKit.CreateUiObject(tabName, transform);
                RectTransform pRt = pGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0.04f, 0.05f);
                pRt.anchorMax = new Vector2(0.96f, 0.82f);
                pRt.offsetMin = Vector2.zero;
                pRt.offsetMax = Vector2.zero;
                _tabPanels[i] = pRt;
                pGo.SetActive(i == 0);
            }

            // CG 預覽彈窗
            BuildCgPreviewModal();

            // 分支拓樸圖檢視彈窗 (M3-6)
            BuildBranchGraphModal();
        }

        private void BuildTopBar()
        {
            GameObject barGo = ProceduralUiKit.CreateUiObject("TopBar", transform);
            RectTransform barRt = barGo.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0f, 0.91f);
            barRt.anchorMax = new Vector2(1f, 1f);
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = Vector2.zero;
            UiComponents.StyleTopNavBar(barGo);

            // 返回大廳圓弧膠囊按鈕
            GameObject backBtnGo = ProceduralUiKit.CreateUiObject("BackBtn", barRt);
            RectTransform backRt = backBtnGo.GetComponent<RectTransform>();
            backRt.anchorMin = new Vector2(0.020f, 0.22f);
            backRt.anchorMax = new Vector2(0.115f, 0.78f);
            backRt.offsetMin = Vector2.zero;
            backRt.offsetMax = Vector2.zero;

            backBtnGo.AddComponent<Image>();
            Button backBtn = backBtnGo.AddComponent<Button>();
            UiComponents.StylePillButton(backBtn,
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f), 44, 160, 1.8f);
            backBtn.onClick.AddListener(() => GameServices.Navigator?.Pop());

            Text backLbl = CreateLabel(backRt, "Lbl", "loc:ui.action.back", Vector2.zero, Vector2.one, 18, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            backLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(backLbl);

            // 標題
            Text titleLbl = CreateLabel(barRt, "Title", "loc:ui.story.archives", new Vector2(0.135f, 0.0f), new Vector2(0.70f, 1.0f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            titleLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(titleLbl);

            var loadGo = ProceduralUiKit.CreateUiObject("LoadStorySaveBtn", barRt);
            var loadRect = loadGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(loadRect, new Vector2(0.74f, 0.22f), new Vector2(0.96f, 0.78f));
            loadGo.AddComponent<Image>();
            var loadButton = loadGo.AddComponent<Button>();
            UiComponents.StylePillButton(loadButton, new Color(0.16f, 0.22f, 0.36f, 0.96f),
                new Color(0.08f, 0.13f, 0.24f, 0.96f), UiTheme.GoldHairline, 44, 340, 1.8f);
            loadButton.onClick.AddListener(OpenSaveSlots);
            Text loadLabel = CreateLabel(loadRect, "Lbl", "loc:ui.story.load_save",
                Vector2.zero, Vector2.one, 18, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            loadLabel.resizeTextForBestFit = true;
            loadLabel.resizeTextMinSize = 12;
            loadLabel.resizeTextMaxSize = 18;
        }

        private void OpenSaveSlots()
        {
            var modal = FindAnyObjectByType<SaveLoadModalView>(FindObjectsInactive.Include);
            if (modal == null) return;
            modal.Open(SaveLoadModalView.ModalMode.Load, null, GameServices.StorySaves, null);
        }

        private void BuildTabBar()
        {
            GameObject tabBarGo = ProceduralUiKit.CreateUiObject("TabBar", transform);
            RectTransform tabRt = tabBarGo.GetComponent<RectTransform>();
            tabRt.anchorMin = new Vector2(0.04f, 0.835f);
            tabRt.anchorMax = new Vector2(0.96f, 0.892f);
            tabRt.offsetMin = Vector2.zero;
            tabRt.offsetMax = Vector2.zero;

            string[] tabNames = new string[] { "loc:ui.story.tab_main", "loc:ui.story.tab_routes", "loc:ui.story.tab_cg", "loc:ui.story.tab_endings" };
            float normW = 1.0f / tabNames.Length;

            for (int i = 0; i < tabNames.Length; i++)
            {
                int tabIdx = i;
                float xMin = i * normW + 0.008f;
                float xMax = (i + 1) * normW - 0.008f;

                GameObject tGo = ProceduralUiKit.CreateUiObject("Tab_" + i, tabRt);
                RectTransform tRt = tGo.GetComponent<RectTransform>();
                tRt.anchorMin = new Vector2(xMin, 0.08f);
                tRt.anchorMax = new Vector2(xMax, 0.92f);
                tRt.offsetMin = Vector2.zero;
                tRt.offsetMax = Vector2.zero;

                Image tImg = tGo.AddComponent<Image>();
                if (i == 0)
                {
                    UiComponents.StylePill(tImg, new Color(1f, 0.88f, 0.46f, 1f), new Color(0.86f, 0.54f, 0.10f, 1f), new Color(1f, 0.97f, 0.80f, 0.96f), 46, 360, 2.0f);
                }
                else
                {
                    UiComponents.StylePill(tImg, new Color(0.11f, 0.17f, 0.30f, 0.84f), new Color(0.05f, 0.09f, 0.18f, 0.90f), new Color(0.66f, 0.78f, 0.96f, 0.42f), 46, 360, 1.5f);
                }
                Button btn = tGo.AddComponent<Button>();
                btn.gameObject.AddComponent<UiButtonFx>();
                btn.onClick.AddListener(() => SwitchTab(tabIdx));

                Text tLbl = CreateLabel(tRt, "Label", tabNames[i], Vector2.zero, Vector2.one, 19, i == 0 ? new Color(0.14f, 0.06f, 0.01f, 1f) : UiTheme.IvoryText, TextAnchor.MiddleCenter);
                tLbl.fontStyle = FontStyle.Bold;
                if (i != 0) ProceduralUiKit.AddTextShadow(tLbl);
                _tabButtons[i] = btn;
            }
        }

        private void BuildCgPreviewModal()
        {
            _cgPreviewModal = ProceduralUiKit.CreateUiObject("CgPreviewModal", transform);
            RectTransform mRt = _cgPreviewModal.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(mRt);

            Image mBg = _cgPreviewModal.AddComponent<Image>();
            mBg.color = new Color(0f, 0f, 0f, 0.95f);

            // CG 圖片展示
            GameObject imgGo = ProceduralUiKit.CreateUiObject("CgImage", _cgPreviewModal.transform);
            RectTransform imgRt = imgGo.GetComponent<RectTransform>();
            imgRt.anchorMin = new Vector2(0.08f, 0.08f);
            imgRt.anchorMax = new Vector2(0.92f, 0.90f);
            imgRt.offsetMin = Vector2.zero;
            imgRt.offsetMax = Vector2.zero;
            _cgPreviewImage = imgGo.AddComponent<Image>();
            _cgPreviewImage.color = Color.white;

            // 標題
            _cgPreviewTitle = CreateLabel(_cgPreviewModal.transform, "Title", "loc:ui.story.cg_preview", new Vector2(0.08f, 0.92f), new Vector2(0.70f, 0.98f), 18, Color.white, TextAnchor.MiddleLeft);

            // 關閉按鈕
            GameObject closeGo = ProceduralUiKit.CreateUiObject("CloseBtn", _cgPreviewModal.transform);
            RectTransform cRt = closeGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.85f, 0.92f);
            cRt.anchorMax = new Vector2(0.95f, 0.98f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            closeGo.AddComponent<Image>();
            _cgPreviewCloseBtn = closeGo.AddComponent<Button>();
            UiComponents.StyleBlade(_cgPreviewCloseBtn, UiTheme.BladeStyle.CrimsonDanger, 10);
            _cgPreviewCloseBtn.onClick.AddListener(CloseCgPreview);
            Text cLbl = CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 16, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            cLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(cLbl);

            _cgPreviewModal.SetActive(false);
        }

        private void BuildBranchGraphModal()
        {
            _branchGraphModal = ProceduralUiKit.CreateUiObject("BranchGraphModal", transform);
            RectTransform mRt = _branchGraphModal.GetComponent<RectTransform>();
            mRt.anchorMin = new Vector2(0.10f, 0.10f);
            mRt.anchorMax = new Vector2(0.90f, 0.90f);
            mRt.offsetMin = Vector2.zero;
            mRt.offsetMax = Vector2.zero;

            Image mImg = _branchGraphModal.AddComponent<Image>();
            UiComponents.StyleEditorialCard(mImg, goldAccent: true, alphaBoost: 1.08f);

            _branchGraphTitle = CreateLabel(_branchGraphModal.transform, "Title", "loc:ui.story.flowchart", new Vector2(0.05f, 0.90f), new Vector2(0.80f, 0.98f), 20, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            _branchGraphTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_branchGraphTitle);
            UiComponents.AddDiamondDivider(_branchGraphModal.transform, new Vector2(0.05f, 0.875f), new Vector2(0.95f, 0.895f), UiTheme.ChampagneGold, "FlowDivider");

            _branchGraphContentText = CreateLabel(_branchGraphModal.transform, "Content", "", new Vector2(0.05f, 0.12f), new Vector2(0.95f, 0.86f), 15, UiTheme.IvoryText, TextAnchor.UpperLeft);

            // 關閉按鈕
            GameObject closeGo = ProceduralUiKit.CreateUiObject("CloseBtn", _branchGraphModal.transform);
            RectTransform cRt = closeGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.85f, 0.91f);
            cRt.anchorMax = new Vector2(0.96f, 0.97f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            closeGo.AddComponent<Image>();
            _branchGraphCloseBtn = closeGo.AddComponent<Button>();
            UiComponents.StyleBlade(_branchGraphCloseBtn, UiTheme.BladeStyle.CrimsonDanger, 10);
            _branchGraphCloseBtn.onClick.AddListener(CloseBranchGraphModal);
            Text gcLbl = CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 15, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            gcLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(gcLbl);

            _branchGraphModal.SetActive(false);
        }

        public void OpenBranchGraphModal(string scriptText = null)
        {
            if (_branchGraphModal == null) return;
            if (string.IsNullOrEmpty(scriptText))
            {
                scriptText = TryReadStoryScriptText("prologue.txt");
            }

            var readNodes = _core?.Player?.Story?.ReadNodes;
            var endings = _core?.Player?.Endings;
            CurrentBranchGraph = StoryBranchGraphBuilder.Build(scriptText, readNodes, endings);

            int visited = CurrentBranchGraph.VisitedNodes;
            int total = CurrentBranchGraph.TotalNodes;
            if (_branchGraphTitle != null)
            {
                _branchGraphTitle.SetLocalized("ui.story.flow_progress", visited, total);
            }

            if (_branchGraphContentText != null)
                _branchGraphContentText.SetLocalizedRenderer(loc => Game.Core.Story.StoryGraphTextFormatter.Render(CurrentBranchGraph, loc));

            _branchGraphModal.SetActive(true);
        }

        public void CloseBranchGraphModal()
        {
            if (_branchGraphModal != null)
            {
                _branchGraphModal.SetActive(false);
            }
        }


        // =========================================================================================
        // 分頁切換與內容刷新
        // =========================================================================================

        public void SwitchTab(int tabIndex)
        {
            if (tabIndex < 0 || tabIndex >= 4) return;
            _currentTab = tabIndex;

            for (int i = 0; i < 4; i++)
            {
                bool active = (i == _currentTab);
                if (_tabPanels[i] != null) _tabPanels[i].gameObject.SetActive(active);
                if (_tabButtons[i] != null)
                {
                    Image img = _tabButtons[i].GetComponent<Image>();
                    if (img != null)
                    {
                        if (active)
                            UiComponents.StylePill(img, new Color(1f, 0.88f, 0.46f, 1f), new Color(0.86f, 0.54f, 0.10f, 1f), new Color(1f, 0.97f, 0.80f, 0.96f), 46, 360, 2.0f);
                        else
                            UiComponents.StylePill(img, new Color(0.11f, 0.17f, 0.30f, 0.84f), new Color(0.05f, 0.09f, 0.18f, 0.90f), new Color(0.66f, 0.78f, 0.96f, 0.42f), 46, 360, 1.5f);
                    }
                    Text lbl = _tabButtons[i].GetComponentInChildren<Text>();
                    if (lbl != null)
                    {
                        lbl.color = active ? new Color(0.14f, 0.06f, 0.01f, 1f) : UiTheme.IvoryText;
                    }
                }
            }

            Refresh();
        }

        public void Refresh()
        {
            if (_core == null) return;

            switch (_currentTab)
            {
                case TAB_MAIN:
                    PopulateMainStory();
                    break;
                case TAB_ROUTES:
                    PopulateCharacterRoutes();
                    break;
                case TAB_GALLERY:
                    PopulateGallery();
                    break;
                case TAB_ENDINGS:
                    PopulateEndings();
                    break;
            }
        }

        private void PopulateMainStory()
        {
            RectTransform p = _tabPanels[TAB_MAIN];
            ClearChildren(p);

            // 巨幅電影海報式主線序章展示卡片（徹底消除空洞背景，展現天空聖殿主視覺＋克萊兒立繪）
            GameObject cardGo = ProceduralUiKit.CreateUiObject("PrologueCard", p);
            RectTransform rt = cardGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.02f, 0.08f);
            rt.anchorMax = new Vector2(0.98f, 0.95f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            cardGo.AddComponent<RectMask2D>();

            Image img = cardGo.AddComponent<Image>();
            Sprite bgSp = AssetService.ResolveStreamingSprite("story_prologue_bg",
                new[] { "Backgrounds/title_bg.png", "Backgrounds/lobby_default.png" }, new Vector2(0.5f, 0.5f), "[StoryHubView]");
            if (bgSp != null)
            {
                img.sprite = bgSp;
                img.color = Color.white;
                img.preserveAspect = false;

                // 背景金塵星光（僅 PlayMode 生成；置於暗幕之下，左側文字區保持乾淨）
                UiAmbientParticles.Attach(rt, new Color(1.00f, 0.88f, 0.56f, 0.55f), new Color(0.62f, 0.84f, 1.00f, 0.36f), 14);

                // 電影級左→右深色暗幕：主暗幕 0.92→0 (0..0.64) + 文字核心區加深層，確保標題與簡介在亮色大理石上清晰可讀
                Color scrimInk = new Color(0.015f, 0.025f, 0.06f, 0.92f);
                Color scrimClear = new Color(0.015f, 0.025f, 0.06f, 0f);
                UiComponents.AddHorizontalScrim(rt, new Vector2(0f, 0f), new Vector2(0.64f, 1f), scrimInk, scrimClear, "PrologueScrim");
                UiComponents.AddHorizontalScrim(rt, new Vector2(0f, 0f), new Vector2(0.48f, 1f),
                    new Color(0.015f, 0.025f, 0.06f, 0.55f), scrimClear, "PrologueScrimCore");
                UiComponents.AddVerticalScrim(rt, new Vector2(0f, 0f), new Vector2(1f, 0.30f),
                    new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.85f), "PrologueBottomScrim");
                UiComponents.AddVerticalScrim(rt, new Vector2(0f, 0.80f), new Vector2(1f, 1f),
                    new Color(0.02f, 0.03f, 0.07f, 0.45f), new Color(0.02f, 0.03f, 0.07f, 0f), "PrologueTopScrim");
            }
            else
            {
                UiComponents.StyleEditorialCard(img, goldAccent: true, alphaBoost: 0.94f);
            }

            // 右側斜向海報彩帶＋旋轉星象法陣＋大幅看板英雄立繪
            GameObject slashGo = ProceduralUiKit.CreateUiObject("PrologueSlash", rt);
            ProceduralUiKit.ApplyStretch(slashGo.GetComponent<RectTransform>(), new Vector2(0.45f, 0f), new Vector2(1f, 1f));
            Image slashImg = slashGo.AddComponent<Image>();
            slashImg.sprite = UiTheme.GetDiagonalBannerSlashSprite(new Color(0.16f, 0.24f, 0.44f, 0.28f), new Color(0.95f, 0.82f, 0.46f, 0.50f));
            slashImg.raycastTarget = false;

            UiComponents.AddHeroAstralBackdrop(rt, new Vector2(0.78f, 0.50f), 460f,
                new Color(0.96f, 0.84f, 0.50f, 0.42f), new Color(0.30f, 0.62f, 1f, 0.26f));

            Sprite heroFull = AssetService.ResolveStreamingSprite("story_prologue_hero_elysia",
                new[] { "Portraits/char04_elysia_s1.png", "Portraits/char04_elysia.png", "Portraits/char04_elysia_bust.png" },
                new Vector2(0.5f, 0f), "[StoryHubView]");
            if (heroFull != null)
            {
                GameObject thGo = ProceduralUiKit.CreateUiObject("PrologueThumb", rt);
                ProceduralUiKit.ApplyStretch(thGo.GetComponent<RectTransform>(), new Vector2(0.54f, 0.00f), new Vector2(0.99f, 1.00f));
                Image thImg = thGo.AddComponent<Image>();
                thImg.sprite = UiTheme.FeatherCroppedEdges(heroFull);
                thImg.preserveAspect = true;
                thImg.raycastTarget = false;

                // 愛麗西亞立繪呼吸律動（僅 PlayMode；EditMode 截圖與測試維持靜態）
                var breather = thGo.AddComponent<UiHeroBreather>();
                breather.Speed = 1.35f;
                breather.ScaleAmpY = 0.008f;
                breather.ShiftAmpY = 2.6f;
            }

            // 外圍細緻金線框（與矩形實景海報自然貼合，無角隅錯位）
            GameObject frameGo = ProceduralUiKit.CreateUiObject("PrologueFrame", rt);
            ProceduralUiKit.StretchFull(frameGo.GetComponent<RectTransform>());
            Image frameImg = frameGo.AddComponent<Image>();
            frameImg.sprite = UiTheme.GetSoftRoundedPanelSprite(
                Color.clear, Color.clear, UiTheme.GoldHairline, 8, 128, 1.5f);
            frameImg.type = Image.Type.Sliced;
            frameImg.raycastTarget = false;

            // 章節圓弧金膠囊（標題上方）
            GameObject tagGo = ProceduralUiKit.CreateUiObject("ChapterTag", rt);
            ProceduralUiKit.ApplyStretch(tagGo.GetComponent<RectTransform>(), new Vector2(0.05f, 0.845f), new Vector2(0.245f, 0.905f));
            Image tagImg = tagGo.AddComponent<Image>();
            UiComponents.StylePill(tagImg, new Color(0.22f, 0.16f, 0.06f, 0.88f), new Color(0.09f, 0.06f, 0.02f, 0.94f), UiTheme.ChampagneGold, 38, 280, 1.6f);
            tagImg.raycastTarget = false;
            Text tagLbl = CreateLabel(tagGo.transform, "Lbl", "◆  MAIN STORY  //  CH.00", Vector2.zero, Vector2.one, 15, UiTheme.GoldBright, TextAnchor.MiddleCenter);
            tagLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(tagLbl, 0.92f);

            // 左側雜誌級標題與簡介排版（深色描邊＋投影，任何背景皆清晰）
            Text titleLbl = CreateLabel(rt, "Title", "loc:ui.story.prologue_title", new Vector2(0.05f, 0.62f), new Vector2(0.58f, 0.83f), 38, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            titleLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(titleLbl, 0.96f);
            AddCrispOutline(titleLbl, 0.55f);
            UiComponents.AddDiamondDivider(rt, new Vector2(0.05f, 0.56f), new Vector2(0.50f, 0.595f), UiTheme.ChampagneGold, "PrologueDivider");
            Text descLbl = CreateLabel(rt, "Desc", "loc:text.ui.story.prologue_desc", new Vector2(0.05f, 0.34f), new Vector2(0.56f, 0.54f), 22, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            descLbl.lineSpacing = 1.45f;
            ProceduralUiKit.AddTextShadow(descLbl, 1f);
            AddCrispOutline(descLbl, 0.45f);

            // 分支圖圓弧膠囊按鈕 (M3-6)
            GameObject graphBtnGo = ProceduralUiKit.CreateUiObject("GraphBtn", rt);
            RectTransform gRt = graphBtnGo.GetComponent<RectTransform>();
            gRt.anchorMin = new Vector2(0.05f, 0.12f);
            gRt.anchorMax = new Vector2(0.22f, 0.24f);
            gRt.offsetMin = Vector2.zero;
            gRt.offsetMax = Vector2.zero;
            graphBtnGo.AddComponent<Image>();
            Button gBtn = graphBtnGo.AddComponent<Button>();
            UiComponents.StylePillButton(gBtn,
                new Color(0.14f, 0.24f, 0.40f, 0.90f),
                new Color(0.06f, 0.11f, 0.22f, 0.95f),
                new Color(0.45f, 0.88f, 1f, 0.78f), 64, 240, 1.8f);
            gBtn.onClick.AddListener(() => OpenBranchGraphModal(null));
            Text gLbl = CreateLabel(gRt, "Lbl", "loc:ui.story.open_flow", Vector2.zero, Vector2.one, 20, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            gLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(gLbl);

            // 播放按鈕（尊榮金流光圓弧膠囊）
            GameObject playBtnGo = ProceduralUiKit.CreateUiObject("PlayBtn", rt);
            RectTransform bRt = playBtnGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.245f, 0.12f);
            bRt.anchorMax = new Vector2(0.46f, 0.24f);
            bRt.offsetMin = Vector2.zero;
            bRt.offsetMax = Vector2.zero;
            playBtnGo.AddComponent<Image>();
            Button btn = playBtnGo.AddComponent<Button>();
            UiComponents.StyleBlade(btn, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true);
            btn.onClick.AddListener(PlayPrologue);
            Text pLbl = CreateLabel(bRt, "Lbl", "loc:ui.story.play", Vector2.zero, Vector2.one, 22, new Color(0.14f, 0.07f, 0.02f), TextAnchor.MiddleCenter);
            pLbl.fontStyle = FontStyle.Bold;
        }

        public void PlayPrologue()
        {
            if (_core == null) return;

            var playerView = FindAnyObjectByType<StoryPlayerView>(FindObjectsInactive.Include);
            if (playerView == null)
            {
                var go = new GameObject("StoryPlayerUI");
                playerView = go.AddComponent<StoryPlayerView>();
            }

            string scriptText = null;
            string p1 = System.IO.Path.Combine(Application.streamingAssetsPath, "Story", "prologue.txt");
            string p2 = System.IO.Path.Combine(Application.dataPath, "..", "..", "data", "story", "prologue.txt");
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
                scriptText = "[node Start]\nline l1 Elysia welcome_to_command_center\nend\n";
            }

            var script = Game.Core.Story.MiniScript.MiniScript.Parse(scriptText);
            playerView.LoadAndPlay("prologue", script, _core, false);
        }

        private void PopulateCharacterRoutes()
        {
            RectTransform p = _tabPanels[TAB_ROUTES];
            ClearChildren(p);

            var chars = _core.Player?.Characters;
            if (chars == null || chars.Count == 0)
            {
                CreateLabel(p, "Empty", "loc:text.ui.story.no_characters", new Vector2(0.1f, 0.4f), new Vector2(0.9f, 0.6f), 16, Color.gray, TextAnchor.MiddleCenter);
                return;
            }

            int index = 0;
            var scrollGo = ProceduralUiKit.CreateUiObject("RouteScroll", p);
            var viewport = scrollGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(viewport);
            scrollGo.AddComponent<Image>().color = Color.clear;
            scrollGo.AddComponent<RectMask2D>();
            var scroll = scrollGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;
            scroll.viewport = viewport;
            var content = ProceduralUiKit.CreateUiObject("RouteContent", viewport).GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f, 1f);
            content.sizeDelta = new Vector2(0f, chars.Count * 130f);
            scroll.content = content;
            foreach (var kvp in chars)
            {
                string charId = kvp.Key;
                CharacterState cs = kvp.Value;
                int affLevel = _core.Growth.AffectionLevel(cs.Affection);

                GameObject rowGo = ProceduralUiKit.CreateUiObject("Row_" + charId, content);
                RectTransform rRt = rowGo.GetComponent<RectTransform>();
                rRt.anchorMin = new Vector2(0f, 1f);
                rRt.anchorMax = Vector2.one;
                rRt.pivot = new Vector2(.5f, 1f);
                rRt.sizeDelta = new Vector2(-20f, 120f);
                rRt.anchoredPosition = new Vector2(0f, -index * 130f);

                // 黑曜石切角卡＋玫瑰好感左側飾條
                Image rImg = rowGo.AddComponent<Image>();
                UiComponents.StyleChamferedCard(rImg, new Color(0.94f, 0.80f, 0.44f, 0.36f), 14, false, 0.94f);
                UiComponents.AddLeftAccentStrip(rowGo.transform, UiTheme.RoseAffection, 4f, 14f);
                UiComponents.AddHorizontalScrim(rRt, new Vector2(0.004f, 0.06f), new Vector2(0.42f, 0.94f),
                    new Color(0.98f, 0.82f, 0.46f, 0.10f), new Color(0.98f, 0.82f, 0.46f, 0f), "RowGlow");

                Sprite bustSp = AssetService.ResolveStreamingSprite(
                    $"storyhub_bust_{charId}",
                    new[] { $"Portraits/{charId}_bust.png", $"Portraits/{charId}.png" },
                    new Vector2(0.5f, 0.5f),
                    "[StoryHubView]");

                // 金框黑曜石頭像座（固定像素尺寸，避免寬列造成空白框）
                GameObject bustFrameGo = ProceduralUiKit.CreateUiObject("CharBustFrame", rRt);
                RectTransform bfRt = bustFrameGo.GetComponent<RectTransform>();
                bfRt.anchorMin = bfRt.anchorMax = new Vector2(0f, 0.5f);
                bfRt.pivot = new Vector2(0f, 0.5f);
                bfRt.anchoredPosition = new Vector2(24f, 0f);
                bfRt.sizeDelta = new Vector2(82f, 104f);
                Image bfImg = bustFrameGo.AddComponent<Image>();
                bfImg.sprite = UiTheme.GetChamferedSprite(UiTheme.ObsidianLight, UiTheme.ObsidianDeep, UiTheme.GoldHairline, 8, false);
                bfImg.type = Image.Type.Sliced;
                bfImg.raycastTarget = false;

                if (bustSp != null)
                {
                    GameObject avGo = ProceduralUiKit.CreateUiObject("CharBust", rRt);
                    RectTransform avRt = avGo.GetComponent<RectTransform>();
                    avRt.anchorMin = avRt.anchorMax = new Vector2(0f, 0.5f);
                    avRt.pivot = new Vector2(0f, 0.5f);
                    avRt.anchoredPosition = new Vector2(29f, 0f);
                    avRt.sizeDelta = new Vector2(72f, 94f);
                    Image avImg = avGo.AddComponent<Image>();
                    avImg.sprite = bustSp;
                    avImg.preserveAspect = true;
                    avImg.raycastTarget = false;

                    GameObject fadeGo = ProceduralUiKit.CreateUiObject("CharBustFade", rRt);
                    RectTransform fadeRt = fadeGo.GetComponent<RectTransform>();
                    fadeRt.anchorMin = fadeRt.anchorMax = new Vector2(0f, 0.5f);
                    fadeRt.pivot = new Vector2(0f, 0f);
                    fadeRt.anchoredPosition = new Vector2(29f, -47f);
                    fadeRt.sizeDelta = new Vector2(72f, 34f);
                    Image fadeImg = fadeGo.AddComponent<Image>();
                    fadeImg.sprite = ProceduralUiKit.GetGradientSprite(16, 64, new Color(0.035f, 0.05f, 0.09f, 0f), new Color(0.035f, 0.05f, 0.09f, 0.82f));
                    fadeImg.raycastTarget = false;
                }

                string charName = _core.Master?.Characters != null && _core.Master.Characters.TryGetValue(charId, out var def) ? (def.Name ?? charId) : charId;
                charName = ProceduralUiKit.ResolveDisplayText(charName);
                Text charTitle = CreateLabel(rRt, "CharTitle", "", new Vector2(0.11f, 0.56f), new Vector2(0.41f, 0.94f), 17, UiTheme.GoldBright, TextAnchor.MiddleLeft);
                charTitle.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(charTitle, 0.9f);
                charTitle.SetLocalized("text.ui.story.route_affection", Game.Core.Localization.LocalizedTextBinding.Key("char/" + charId + ".name"), affLevel, cs.Affection);
                UiComponents.AddHorizontalScrim(rRt, new Vector2(0.11f, 0.50f), new Vector2(0.40f, 0.515f),
                    new Color(0.95f, 0.82f, 0.48f, 0.75f), new Color(0.95f, 0.82f, 0.48f, 0f), "CharTitleHairline");

                // 顯示 1～5 章狀態
                for (int ch = 1; ch <= CharacterRouteService.MaxChapters; ch++)
                {
                    bool isUnlocked = CharacterRouteService.IsChapterUnlocked(_core.Player, charId, ch, _core.Growth);
                    string chKey = CharacterRouteService.GetChapterKey(charId, ch);
                    bool isCompleted = _core.Player.Story.CompletedChapters.Contains(chKey);

                    float xMin = 0.42f + (ch - 1) * 0.11f;
                    float xMax = xMin + 0.10f;

                    GameObject chGo = ProceduralUiKit.CreateUiObject("Ch_" + ch, rRt);
                    RectTransform cRt = chGo.GetComponent<RectTransform>();
                    cRt.anchorMin = new Vector2(xMin, 0.15f);
                    cRt.anchorMax = new Vector2(xMax, 0.85f);
                    cRt.offsetMin = Vector2.zero;
                    cRt.offsetMax = Vector2.zero;

                    string route = _core.Master.Characters.GetOrNull(charId)?.StoryRoute;
                    bool available = !string.IsNullOrEmpty(TryReadStoryScriptText(RouteScriptNames.FileName(charId, ch, route)));
                    bool playable = available && (isUnlocked || isCompleted);

                    // 章節切角刃：完成＝翡翠、可讀＝戰術青、未開放＝暗黑曜石
                    Image cImg = chGo.AddComponent<Image>();
                    UiComponents.StyleBladeImage(cImg,
                        isCompleted ? UiTheme.BladeStyle.EmeraldSuccess : (playable ? UiTheme.BladeStyle.TacticalCyan : UiTheme.BladeStyle.ObsidianGlass), 10);
                    if (!playable && !isCompleted) cImg.color = new Color(0.70f, 0.74f, 0.82f, 0.72f);

                    Button chBtn = chGo.AddComponent<Button>();
                    chBtn.interactable = playable;
                    string routeCharId = charId;
                    int routeChapter = ch;
                    chBtn.onClick.AddListener(() => PlayCharacterRouteChapter(routeCharId, routeChapter));

                    string statusKey = !available ? "ui.story.chapter_unavailable" : isCompleted ? "ui.story.chapter_done" : isUnlocked ? "ui.story.chapter_open" : "ui.story.chapter_locked";
                    Text chLbl = CreateLabel(cRt, "Lbl", "", Vector2.zero, Vector2.one, 13, playable || isCompleted ? UiTheme.IvoryText : UiTheme.MutedText, TextAnchor.MiddleCenter);
                    chLbl.fontStyle = FontStyle.Bold;
                    ProceduralUiKit.AddTextShadow(chLbl, 0.85f);
                    chLbl.SetLocalized(statusKey, ch);
                }

                index++;
            }
        }

        public bool PlayCharacterRouteChapter(string charId, int chapter, StoryPlayerView targetPlayer = null)
        {
            if (_core == null || string.IsNullOrEmpty(charId)) return false;

            bool isUnlocked = CharacterRouteService.IsChapterUnlocked(_core.Player, charId, chapter, _core.Growth);
            string chKey = CharacterRouteService.GetChapterKey(charId, chapter);
            bool isCompleted = _core.Player.Story.CompletedChapters.Contains(chKey);

            if (!isUnlocked && !isCompleted)
            {
                LastError = "chapter_locked";
                return false;
            }

            string storyRoute = null;
            if (_core.Master != null && _core.Master.Characters != null && _core.Master.Characters.TryGetValue(charId, out var routeDef))
                storyRoute = routeDef.StoryRoute;
            string fileName = RouteScriptNames.FileName(charId, chapter, storyRoute);
            string scriptText = TryReadStoryScriptText(fileName);
            if (string.IsNullOrEmpty(scriptText))
            {
                LastError = "chapter_unavailable";
                return false;
            }

            StoryPlayerView playerView = targetPlayer ?? FindAnyObjectByType<StoryPlayerView>(FindObjectsInactive.Include);
            if (playerView == null)
            {
                var go = new GameObject("StoryPlayerUI");
                playerView = go.AddComponent<StoryPlayerView>();
            }

            var script = Game.Core.Story.MiniScript.MiniScript.Parse(scriptText);
            return playerView.LoadAndPlay(
                fileName,
                script,
                _core,
                isRecollection: isCompleted,
                onCompleted: () =>
                {
                    if (!isCompleted)
                    {
                        CharacterRouteService.CompleteChapter(_core.Player, charId, chapter, _core.Growth);
                        Refresh();
                    }
                });
        }

        public static string TryReadStoryScriptText(string fileName)
        {
            if (string.IsNullOrEmpty(fileName)) return null;
            try
            {
                string[] candidates = new[]
                {
                    System.IO.Path.Combine(Application.streamingAssetsPath, "Story", fileName),
                    System.IO.Path.Combine(Application.dataPath, "..", "..", "data", "story", fileName),
                    System.IO.Path.Combine("data", "story", fileName),
                    System.IO.Path.Combine("..", "data", "story", fileName),
                    System.IO.Path.Combine("..", "..", "data", "story", fileName),
                    System.IO.Path.Combine("client", "Assets", "StreamingAssets", "Story", fileName)
                };
                foreach (var p in candidates)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(p) && System.IO.File.Exists(p))
                            return System.IO.File.ReadAllText(p);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogWarning($"[StoryHubView] 讀取劇本檔案失敗 ({p}): {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[StoryHubView] 解析劇本路徑失敗 ({fileName}): {ex.Message}");
            }
            return null;
        }

        private void PopulateGallery()
        {
            RectTransform p = _tabPanels[TAB_GALLERY];
            ClearChildren(p);

            var grouped = _galleryService.GetGroupedGallery(_core.Player, _core.Rating);
            if (grouped.Count == 0)
            {
                CreateLabel(p, "Empty", "loc:ui.story.no_cg", new Vector2(0.1f, 0.4f), new Vector2(0.9f, 0.6f), 16, Color.gray, TextAnchor.MiddleCenter);
                return;
            }

            int itemIdx = 0;
            int cols = 4;
            float colW = 1.0f / cols;
            float rowH = 0.30f;

            foreach (var kvp in grouped)
            {
                foreach (var gItem in kvp.Value)
                {
                    int r = itemIdx / cols;
                    int c = itemIdx % cols;

                    float xMin = c * colW + 0.01f;
                    float xMax = (c + 1) * colW - 0.01f;
                    float yMax = 1.0f - r * (rowH + 0.03f);
                    float yMin = yMax - rowH;
                    if (yMin < 0f) break;

                    GameObject gGo = ProceduralUiKit.CreateUiObject("CgItem_" + gItem.Def.Id, p);
                    RectTransform gRt = gGo.GetComponent<RectTransform>();
                    gRt.anchorMin = new Vector2(xMin, yMin);
                    gRt.anchorMax = new Vector2(xMax, yMax);
                    gRt.offsetMin = Vector2.zero;
                    gRt.offsetMax = Vector2.zero;

                    // 黑曜石切角相框：已解鎖＝香檳金框，未解鎖＝細緻灰藍框
                    Image gImg = gGo.AddComponent<Image>();
                    UiComponents.StyleChamferedCard(gImg, gItem.IsUnlocked ? UiTheme.ChampagneGold : UiTheme.HairlineSubtle, 12, false, gItem.IsUnlocked ? 0.96f : 0.82f);

                    GameObject thumbGo = ProceduralUiKit.CreateUiObject("Thumb", gRt);
                    RectTransform thumbRt = thumbGo.GetComponent<RectTransform>();
                    thumbRt.anchorMin = new Vector2(0.04f, 0.30f);
                    thumbRt.anchorMax = new Vector2(0.96f, 0.96f);
                    thumbRt.offsetMin = thumbRt.offsetMax = Vector2.zero;
                    Image thumbImg = thumbGo.AddComponent<Image>();
                    thumbImg.preserveAspect = true;
                    thumbImg.raycastTarget = false;
                    Sprite thumbSp = gItem.IsUnlocked ? ResolveCgSprite(gItem.Def.Id) : null;
                    if (thumbSp != null)
                    {
                        thumbImg.sprite = thumbSp;
                        thumbImg.color = Color.white;
                    }
                    else
                    {
                        thumbImg.color = gItem.IsUnlocked ? new Color(0.12f, 0.18f, 0.28f, 0.7f) : new Color(0.05f, 0.06f, 0.09f, 0.85f);
                    }

                    Button btn = gGo.AddComponent<Button>();
                    if (gItem.IsUnlocked)
                    {
                        string id = gItem.Def.Id;
                        btn.onClick.AddListener(() => PreviewCg(id));
                    }

                    UiComponents.AddDiamondDivider(gRt, new Vector2(0.08f, 0.255f), new Vector2(0.92f, 0.295f),
                        gItem.IsUnlocked ? UiTheme.GoldHairline : UiTheme.HairlineSubtle, "CaptionDivider");
                    string labelText = gItem.IsUnlocked ? gItem.Def.Title : "loc:ui.encounter.locked";
                    Text gLbl = CreateLabel(gRt, "Lbl", labelText, new Vector2(0.05f, 0.04f), new Vector2(0.95f, 0.25f), 15, gItem.IsUnlocked ? UiTheme.GoldBright : UiTheme.MutedText, TextAnchor.MiddleCenter);
                    gLbl.fontStyle = FontStyle.Bold;
                    ProceduralUiKit.AddTextShadow(gLbl, 0.85f);

                    itemIdx++;
                }
            }
        }

        private void PopulateEndings()
        {
            RectTransform p = _tabPanels[TAB_ENDINGS];
            ClearChildren(p);

            var endings = _core.Player?.Endings;
            if (endings == null || endings.Count == 0)
            {
                CreateLabel(p, "Empty", "loc:ui.story.no_endings", new Vector2(0.1f, 0.4f), new Vector2(0.9f, 0.6f), 16, Color.gray, TextAnchor.MiddleCenter);
                return;
            }

            int index = 0;
            float rowHeight = 0.15f;
            foreach (var kvp in endings)
            {
                float yMax = 1.0f - index * (rowHeight + 0.02f);
                float yMin = yMax - rowHeight;
                if (yMin < 0f) break;

                GameObject eGo = ProceduralUiKit.CreateUiObject("Ending_" + kvp.Key, p);
                RectTransform eRt = eGo.GetComponent<RectTransform>();
                eRt.anchorMin = new Vector2(0.05f, yMin);
                eRt.anchorMax = new Vector2(0.95f, yMax);
                eRt.offsetMin = Vector2.zero;
                eRt.offsetMax = Vector2.zero;

                // 結局紀錄：黑曜石切角卡＋香檳金飾條與左側暖金光暈
                Image eImg = eGo.AddComponent<Image>();
                UiComponents.StyleChamferedCard(eImg, UiTheme.GoldHairline, 12, false, 0.94f);
                UiComponents.AddLeftAccentStrip(eGo.transform, UiTheme.ChampagneGold, 4f, 10f);
                UiComponents.AddHorizontalScrim(eRt, new Vector2(0.004f, 0.06f), new Vector2(0.60f, 0.94f),
                    new Color(0.98f, 0.82f, 0.46f, 0.14f), new Color(0.98f, 0.82f, 0.46f, 0f), "EndingGlow");

                Text eTitle = CreateLabel(eRt, "Title", "", new Vector2(0.04f, 0.50f), new Vector2(0.70f, 0.90f), 18, UiTheme.GoldBright, TextAnchor.MiddleLeft);
                eTitle.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(eTitle, 0.9f);
                eTitle.SetLocalized("ui.story.ending_reached", kvp.Key);
                Text eTime = CreateLabel(eRt, "Time", "", new Vector2(0.04f, 0.10f), new Vector2(0.70f, 0.45f), 14, UiTheme.SlateSubtext, TextAnchor.MiddleLeft);
                ProceduralUiKit.AddTextShadow(eTime, 0.8f);
                eTime.SetLocalized("ui.story.ending_time", kvp.Value);

                index++;
            }
        }

        private Sprite ResolveCgSprite(string cgId)
        {
            if (string.IsNullOrEmpty(cgId) || !IsCgAllowed(cgId)) return null;
            var assets = GameServices.Assets;
            if (assets == null) return null;
            var cgDef = _galleryService?.GetCg(cgId);
            string key = !string.IsNullOrEmpty(cgDef?.ArtKey) ? cgDef.ArtKey : cgId;
            if (!key.StartsWith("cg/", StringComparison.Ordinal)) key = "cg/" + key;
            Sprite sp = assets.LoadSprite(key);
            if (sp == null || sp == assets.Placeholder)
            {
                string fallbackKey = cgId.StartsWith("cg/", StringComparison.Ordinal) ? cgId : "cg/" + cgId;
                if (!string.Equals(fallbackKey, key, StringComparison.Ordinal))
                {
                    sp = assets.LoadSprite(fallbackKey);
                }
            }
            return sp != null && sp != assets.Placeholder ? sp : null;
        }

        public void PreviewCg(string cgId)
        {
            if (!IsCgAllowed(cgId))
            {
                LastError = "rating_not_allowed";
                CloseCgPreview();
                if (_cgPreviewImage != null) _cgPreviewImage.sprite = null;
                LastPreviewedCg = null;
                return;
            }
            LastPreviewedCg = cgId;
            if (_cgPreviewImage != null)
            {
                Sprite cgSprite = ResolveCgSprite(cgId);
                _cgPreviewImage.sprite = cgSprite;
                _cgPreviewImage.preserveAspect = true;
                _cgPreviewImage.color = cgSprite != null ? Color.white : new Color(0.12f, 0.18f, 0.28f, 0.9f);
            }
            if (_cgPreviewModal != null)
            {
                _cgPreviewModal.SetActive(true);
                if (_cgPreviewTitle != null)
                {
                    _cgPreviewTitle.SetLocalized("ui.story.preview_id", cgId);
                }
            }
        }

        public void CloseCgPreview()
        {
            if (_cgPreviewModal != null)
            {
                _cgPreviewModal.SetActive(false);
            }
        }

        public override bool OnBackRequested()
        {
            if (IsBranchGraphModalOpen)
            {
                CloseBranchGraphModal();
                return true;
            }
            if (IsCgPreviewOpen)
            {
                CloseCgPreview();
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
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(child.gameObject);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }
        }

        /// <summary>
        /// 在既有投影之外加上極細深色描邊，讓亮色背景上的文字邊緣保持銳利。
        /// </summary>
        private static void AddCrispOutline(Text txt, float alpha)
        {
            if (txt == null) return;
            Outline outline = txt.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0.01f, 0.015f, 0.04f, alpha);
            outline.effectDistance = new Vector2(1f, -1f);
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
