#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using Game.Core;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.MasterData;
using Game.Domain.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 戰役榮譽與成就畫面 (OPT-7 / ARCH-04)。
    /// 實作 IAchievementView，列出所有成就進度、寶石/道具獎勵，支援一鍵領取與紅點更新。
    /// </summary>
    public sealed class AchievementView : UnityScreenBase, IAchievementView
    {
        private GameCore _core;
        private AchievementPresenter _presenter;

        private RectTransform _listContainer;
        private RectTransform _scrollContentProxy;
        private ScrollRect _listScrollRect;
        private readonly List<(RectTransform rt, float baseTop)> _rowLayouts = new List<(RectTransform rt, float baseTop)>();
        private Button _claimAllBtn;
        private Dictionary<string, Button> _claimButtons = new Dictionary<string, Button>();

        // 頂部整體完成度晶片
        private Text _overallLabel;
        private Image _overallFill;
        public int CompletedCount { get; private set; }
        public int TotalCount { get; private set; }

        public IReadOnlyList<ItemStack> LastClaimedRewards { get; private set; }
        public string LastError { get; private set; }
        public AchievementPresenter Presenter => _presenter;
        public Button ClaimAllButton => _claimAllBtn;

        public override string ScreenId => "AchievementUI";

        public void Initialize(GameCore core, AchievementPresenter presenter = null)
        {
            _core = core ?? throw new ArgumentNullException(nameof(core));
            _presenter?.DetachView();
            _presenter = presenter ?? new AchievementPresenter(_core);
            GameServices.Clearing -= OnServicesClearing;
            if (presenter == null && ReferenceEquals(_core, GameServices.Core)) GameServices.Clearing += OnServicesClearing;
            _presenter.AttachView(this);

            EnsureUiHierarchy();
            _presenter.Initialize();
        }

        public void InitializeForTesting(GameCore core, AchievementPresenter presenter = null)
        {
            Initialize(core, presenter);
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            _presenter?.DetachView();
        }

        private void Awake()
        {
            EnsureUiHierarchy();
        }

        private void EnsureUiHierarchy()
        {
            if (_listContainer != null) return;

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

            // 背景
            GameObject bgGo = ProceduralUiKit.CreateUiObject("Background", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            Image bgImg = bgGo.AddComponent<Image>();
            Sprite bgSp = AssetService.ResolveStreamingSprite("bg_lobby_night", new[] { "Backgrounds/lobby_night.png", "Backgrounds/lobby_default.png" }, new Vector2(0.5f, 0.5f), "[AchievementView]");
            if (bgSp != null)
            {
                bgImg.sprite = bgSp;
                bgImg.color = new Color(0.24f, 0.28f, 0.38f, 1f);
            }
            else
            {
                bgImg.color = new Color(0.06f, 0.08f, 0.12f, 1f);
            }

            // 頂部導航
            BuildTopBar();

            // 成就可捲動容器（維持根節點直接子項 ListContainer/AchRow_<id>/BadgeIcon 契約，並支援全部成就完整捲動）
            GameObject listGo = ProceduralUiKit.CreateUiObject("ListContainer", transform);
            _listContainer = listGo.GetComponent<RectTransform>();
            _listContainer.anchorMin = new Vector2(0.055f, 0.045f);
            _listContainer.anchorMax = new Vector2(0.945f, 0.875f);
            _listContainer.offsetMin = Vector2.zero;
            _listContainer.offsetMax = Vector2.zero;
            Image scrollHit = listGo.AddComponent<Image>();
            scrollHit.color = new Color(0f, 0f, 0f, 0.001f);
            listGo.AddComponent<RectMask2D>();

            GameObject proxyGo = ProceduralUiKit.CreateUiObject("ScrollContentProxy", _listContainer);
            _scrollContentProxy = proxyGo.GetComponent<RectTransform>();
            _scrollContentProxy.anchorMin = new Vector2(0f, 1f);
            _scrollContentProxy.anchorMax = new Vector2(1f, 1f);
            _scrollContentProxy.pivot = new Vector2(0.5f, 1f);
            _scrollContentProxy.anchoredPosition = Vector2.zero;
            _scrollContentProxy.sizeDelta = new Vector2(0f, 896f);

            _listScrollRect = listGo.AddComponent<ScrollRect>();
            _listScrollRect.viewport = _listContainer;
            _listScrollRect.content = _scrollContentProxy;
            _listScrollRect.horizontal = false;
            _listScrollRect.vertical = true;
            _listScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _listScrollRect.scrollSensitivity = 36f;
            _listScrollRect.onValueChanged.AddListener(_ => SyncScrolledRows());
        }

        private void SyncScrolledRows()
        {
            if (_scrollContentProxy == null) return;
            float dy = _scrollContentProxy.anchoredPosition.y;
            for (int i = 0; i < _rowLayouts.Count; i++)
            {
                var entry = _rowLayouts[i];
                if (entry.rt == null) continue;
                float top = entry.baseTop - dy;
                entry.rt.offsetMin = new Vector2(0f, -(top + 188f));
                entry.rt.offsetMax = new Vector2(0f, -top);
            }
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
            Text titleLbl = CreateLabel(tRt, "Title", "loc:ui.achievements.title", new Vector2(0.135f, 0f), new Vector2(0.50f, 1f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            titleLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(titleLbl);

            // 整體完成度圓弧膠囊 + 流光金色圓弧進度條（移除直角盒與豎條）
            GameObject chipGo = ProceduralUiKit.CreateUiObject("OverallProgressChip", tRt);
            RectTransform chipRt = chipGo.GetComponent<RectTransform>();
            chipRt.anchorMin = new Vector2(0.505f, 0.18f);
            chipRt.anchorMax = new Vector2(0.750f, 0.82f);
            chipRt.offsetMin = Vector2.zero;
            chipRt.offsetMax = Vector2.zero;
            Image chipImg = chipGo.AddComponent<Image>();
            UiComponents.StylePill(chipImg,
                new Color(0.11f, 0.16f, 0.28f, 0.90f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                UiTheme.GoldHairline, 62, 360, 1.8f);
            chipImg.raycastTarget = false;

            GameObject trophyGlowGo = ProceduralUiKit.CreateUiObject("ChipTrophyGlow", chipRt);
            ProceduralUiKit.ApplyStretch(trophyGlowGo.GetComponent<RectTransform>(), new Vector2(0.02f, -0.08f), new Vector2(0.16f, 1.08f));
            Image trophyGlowImg = trophyGlowGo.AddComponent<Image>();
            trophyGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.82f, 0.40f, 0.45f));
            trophyGlowImg.preserveAspect = true;
            trophyGlowImg.raycastTarget = false;

            GameObject trophyGo = ProceduralUiKit.CreateUiObject("ChipTrophy", chipRt);
            ProceduralUiKit.ApplyStretch(trophyGo.GetComponent<RectTransform>(), new Vector2(0.05f, 0.20f), new Vector2(0.13f, 0.80f));
            Image trophyImg = trophyGo.AddComponent<Image>();
            trophyImg.preserveAspect = true;
            trophyImg.raycastTarget = false;
            Sprite trophySp = LobbyView.TryLoadIconSprite("icon_achievement");
            if (trophySp != null) trophyImg.sprite = trophySp;
            else trophyImg.color = UiTheme.ChampagneGold;

            Text captionLbl = CreateLabel(chipRt, "Caption", "COMPLETION", new Vector2(0.15f, 0.48f), new Vector2(0.55f, 0.92f), 13, new Color(0.88f, 0.76f, 0.50f, 0.92f), TextAnchor.MiddleLeft);
            captionLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(captionLbl);

            _overallLabel = CreateLabel(chipRt, "Count", "0 / 0  (0%)", new Vector2(0.42f, 0.46f), new Vector2(0.92f, 0.94f), 19, UiTheme.GoldBright, TextAnchor.MiddleRight);
            _overallLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_overallLabel);

            BuildGauge(chipRt, "OverallGauge", new Vector2(0.15f, 0.20f), new Vector2(0.92f, 0.38f), 0f, UiTheme.ChampagneGold, out _overallFill);
            if (_overallFill != null)
            {
                var pulse = _overallFill.gameObject.AddComponent<UiPulseGlow>();
                pulse.MinAlpha = 0.80f;
                pulse.MaxAlpha = 1f;
                pulse.Speed = 2.4f;
            }

            // M2-5: 一鍵全部領取按鈕（黃金流光主刃）
            GameObject claimAllGo = ProceduralUiKit.CreateUiObject("ClaimAllBtn", tRt);
            RectTransform caRt = claimAllGo.GetComponent<RectTransform>();
            caRt.anchorMin = new Vector2(0.77f, 0.16f);
            caRt.anchorMax = new Vector2(0.975f, 0.84f);
            caRt.offsetMin = Vector2.zero;
            caRt.offsetMax = Vector2.zero;
            claimAllGo.AddComponent<Image>();
            _claimAllBtn = claimAllGo.AddComponent<Button>();
            UiComponents.StyleBlade(_claimAllBtn, UiTheme.BladeStyle.RadiantGold, 12, addShimmer: true);
            _claimAllBtn.onClick.AddListener(() => ClaimAll());
            Text caLbl = CreateLabel(caRt, "Lbl", "loc:ui.achievements.claim_all", Vector2.zero, Vector2.one, 19, new Color(0.14f, 0.07f, 0.02f), TextAnchor.MiddleCenter);
            caLbl.fontStyle = FontStyle.Bold;
        }

        public void Claim(string achId)
        {
            if (_presenter != null && !string.IsNullOrEmpty(achId))
            {
                _presenter.ClaimReward(achId);
            }
        }

        public int ClaimAll()
        {
            if (_presenter == null) return 0;
            return _presenter.ClaimAll();
        }

        // ---- IAchievementView 介面實作 ----

        public void DisplayAchievements(IReadOnlyList<AchievementDef> all, Dictionary<string, AchievementProgress> progress)
        {
            ClearAchievementRows(_listContainer);
            _claimButtons.Clear();
            _rowLayouts.Clear();

            // 整體完成度：以真實成就解鎖狀態計算
            int totalCount = all != null ? all.Count : 0;
            int doneCount = 0;
            if (all != null && progress != null)
            {
                for (int k = 0; k < all.Count; k++)
                {
                    AchievementProgress pk;
                    if (all[k] != null && progress.TryGetValue(all[k].Id, out pk) && pk != null && pk.UnlockedAtUtc != null) doneCount++;
                }
            }
            UpdateOverallProgress(doneCount, totalCount);

            if (all == null || all.Count == 0)
            {
                CreateLabel(_listContainer, "Empty", "loc:ui.achievements.empty", new Vector2(0.1f, 0.4f), new Vector2(0.9f, 0.6f), 16, Color.gray, TextAnchor.MiddleCenter);
                return;
            }

            // 雙欄奢華榮譽卡片網格（完整展開全部成就於垂直捲動內容中，第 5 列自然露出上緣提示可下滑瀏覽全 14 項）
            const int cols = 2;
            const float cardHeightPx = 188f;
            const float gapYPx = 20f;
            const float topPadPx = 12f;
            const float bottomPadPx = 28f;
            float gapX = 0.024f;
            float cardW = (0.98f - gapX) / cols;

            int totalRows = Mathf.CeilToInt((float)all.Count / cols);
            float contentHeight = topPadPx + totalRows * cardHeightPx + Mathf.Max(0, totalRows - 1) * gapYPx + bottomPadPx;
            if (_scrollContentProxy != null)
            {
                _scrollContentProxy.sizeDelta = new Vector2(0f, Mathf.Max(896f, contentHeight));
                _scrollContentProxy.anchoredPosition = Vector2.zero;
            }

            for (int i = 0; i < all.Count; i++)
            {
                var ach = all[i];
                string achId = ach.Id;
                AchievementProgress p = null;
                if (progress != null) progress.TryGetValue(achId, out p);

                bool isUnlocked = p != null && p.UnlockedAtUtc != null;
                bool isClaimed = p != null && p.Claimed;

                int row = i / cols;
                int col = i % cols;
                float xMin = 0.01f + col * (cardW + gapX);
                float xMax = xMin + cardW;
                float topOffset = topPadPx + row * (cardHeightPx + gapYPx);

                GameObject rowGo = ProceduralUiKit.CreateUiObject("AchRow_" + achId, _listContainer);
                RectTransform rRt = rowGo.GetComponent<RectTransform>();
                rRt.anchorMin = new Vector2(xMin, 1f);
                rRt.anchorMax = new Vector2(xMax, 1f);
                rRt.pivot = new Vector2(0.5f, 1f);
                rRt.offsetMin = new Vector2(0f, -(topOffset + cardHeightPx));
                rRt.offsetMax = new Vector2(0f, -topOffset);
                _rowLayouts.Add((rRt, topOffset));

                bool isClaimable = isUnlocked && !isClaimed;
                Color warmGoldBorder = new Color(0.86f, 0.70f, 0.36f, 0.62f);
                Image rImg = rowGo.AddComponent<Image>();
                UiComponents.StyleSoftPanel(rImg, isClaimable ? UiTheme.ChampagneGold : (isClaimed ? warmGoldBorder : UiTheme.HairlineSubtle), 26, isClaimed ? 0.78f : 0.90f);

                // 可領取卡片：暖金色橫向光暈 + 頂部金色髮絲線，讓獎勵一眼可辨；已完成卡片保留柔和金色餘暉
                if (isClaimable)
                {
                    UiComponents.AddHorizontalScrim(rRt, new Vector2(0.01f, 0.04f), new Vector2(0.99f, 0.96f),
                        new Color(0.98f, 0.80f, 0.40f, 0.20f), new Color(0.98f, 0.80f, 0.40f, 0.03f), "ClaimableGlow");
                    UiComponents.AddHorizontalScrim(rRt, new Vector2(0.02f, 0.965f), new Vector2(0.98f, 0.99f),
                        new Color(0.98f, 0.84f, 0.46f, 0.90f), new Color(0.98f, 0.84f, 0.46f, 0.12f), "ClaimableHairline");
                }
                else if (isClaimed)
                {
                    UiComponents.AddHorizontalScrim(rRt, new Vector2(0.01f, 0.04f), new Vector2(0.60f, 0.96f),
                        new Color(0.90f, 0.74f, 0.40f, 0.08f), new Color(0.90f, 0.74f, 0.40f, 0f), "CompletedGlow");
                }

                // 徽章光暈（已解鎖才亮起；可領取時柔和呼吸）
                GameObject crestGlowGo = ProceduralUiKit.CreateUiObject("BadgeGlow", rRt);
                ProceduralUiKit.ApplyStretch(crestGlowGo.GetComponent<RectTransform>(), new Vector2(0.002f, 0f), new Vector2(0.178f, 1f));
                Image crestGlowImg = crestGlowGo.AddComponent<Image>();
                crestGlowImg.sprite = UiTheme.GetRadialGlowSprite(isClaimed ? new Color(0.92f, 0.76f, 0.42f, 0.26f)
                    : (isUnlocked ? new Color(1f, 0.82f, 0.38f, 0.70f) : new Color(0.32f, 0.84f, 1f, 0.16f)));
                crestGlowImg.preserveAspect = true;
                crestGlowImg.raycastTarget = false;
                if (isClaimable)
                {
                    var crestPulse = crestGlowGo.AddComponent<UiPulseGlow>();
                    crestPulse.MinAlpha = 0.55f;
                    crestPulse.MaxAlpha = 1f;
                    crestPulse.Speed = 2.6f;
                }

                // 3D 立體圓形榮譽徽章紋章座
                GameObject crestBgGo = ProceduralUiKit.CreateUiObject("BadgeCrestBg", rRt);
                ProceduralUiKit.ApplyStretch(crestBgGo.GetComponent<RectTransform>(), new Vector2(0.025f, 0.16f), new Vector2(0.155f, 0.84f));
                Image crestBgImg = crestBgGo.AddComponent<Image>();
                UiComponents.StyleCircleMedallion(crestBgImg,
                    isClaimable ? new Color(0.32f, 0.24f, 0.09f, 0.96f) : new Color(0.12f, 0.19f, 0.34f, 0.94f),
                    new Color(0.04f, 0.06f, 0.13f, 0.98f),
                    isClaimable ? UiTheme.GoldBright : (isClaimed ? warmGoldBorder : new Color(0.45f, 0.86f, 1f, 0.65f)),
                    new Color(1f, 0.94f, 0.76f, isUnlocked ? 0.55f : 0.22f), 128);
                crestBgImg.raycastTarget = false;

                // 成就徽章圖示
                GameObject badgeGo = ProceduralUiKit.CreateUiObject("BadgeIcon", rRt);
                RectTransform badgeRt = badgeGo.GetComponent<RectTransform>();
                badgeRt.anchorMin = new Vector2(0.042f, 0.25f);
                badgeRt.anchorMax = new Vector2(0.138f, 0.75f);
                badgeRt.offsetMin = badgeRt.offsetMax = Vector2.zero;
                Image badgeImg = badgeGo.AddComponent<Image>();
                badgeImg.preserveAspect = true;
                badgeImg.raycastTarget = false;
                Sprite achIcon = AssetService.ResolveStreamingSprite("ui_icon_achievement", new[] { "UI/Icons/icon_achievement.png" }, new Vector2(0.5f, 0.5f), "[AchievementView]");
                if (achIcon != null)
                {
                    badgeImg.sprite = achIcon;
                    badgeImg.color = isUnlocked ? Color.white : new Color(0.56f, 0.62f, 0.72f, 0.85f);
                }
                else
                {
                    badgeImg.color = isUnlocked ? new Color(1f, 0.85f, 0.35f) : new Color(0.25f, 0.28f, 0.34f);
                }

                // 已解鎖成就：徽章右下角金色完成勾章
                if (isUnlocked)
                {
                    GameObject stampGo = ProceduralUiKit.CreateUiObject("CompletedStamp", rRt);
                    ProceduralUiKit.ApplyStretch(stampGo.GetComponent<RectTransform>(), new Vector2(0.116f, 0.12f), new Vector2(0.164f, 0.38f));
                    Image stampImg = stampGo.AddComponent<Image>();
                    stampImg.sprite = ProceduralUiKit.GetCircleSprite(48, isClaimable ? UiTheme.ChampagneGold : UiTheme.AntiqueGold, new Color(1f, 0.96f, 0.84f, 1f), 3);
                    stampImg.preserveAspect = true;
                    stampImg.raycastTarget = false;
                    Text stampTxt = CreateLabel(stampGo.transform, "Check", "✓", Vector2.zero, Vector2.one, 18, new Color(0.18f, 0.09f, 0.02f), TextAnchor.MiddleCenter);
                    stampTxt.fontStyle = FontStyle.Bold;
                }

                // 標題與說明（說明使用在地化 ach/<id>.desc，四語系皆有）
                string title = ach.Name ?? ach.Id;
                Text titleTxt = CreateLabel(rRt, "Title", title, new Vector2(0.175f, 0.70f), new Vector2(0.68f, 0.93f), 21, isUnlocked ? UiTheme.GoldBright : UiTheme.IvoryText, TextAnchor.MiddleLeft);
                titleTxt.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(titleTxt);

                string descKey = "ach/" + achId + ".desc";
                Text descTxt = CreateLabel(rRt, "Desc", "", new Vector2(0.175f, 0.51f), new Vector2(0.68f, 0.70f), 15, isClaimed ? UiTheme.MutedText : UiTheme.SlateSubtext, TextAnchor.MiddleLeft);
                descTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
                descTxt.verticalOverflow = VerticalWrapMode.Truncate;
                ProceduralUiKit.AddTextShadow(descTxt, 0.7f);
                descTxt.SetLocalizedRenderer(loc => loc != null && loc.Has(descKey) ? loc.Get(descKey) : string.Empty);

                // 獎勵圓弧膠囊（柔圓端點＋圖示＋文字）
                bool hasReward = ach.Reward != null && ach.Reward.Count > 0;
                if (hasReward)
                {
                    GameObject chipGo = ProceduralUiKit.CreateUiObject("RewardChip", rRt);
                    ProceduralUiKit.ApplyStretch(chipGo.GetComponent<RectTransform>(), new Vector2(0.172f, 0.27f), new Vector2(0.52f, 0.49f));
                    Image chipImg = chipGo.AddComponent<Image>();
                    UiComponents.StylePill(chipImg,
                        new Color(0.09f, 0.13f, 0.22f, 0.90f),
                        new Color(0.04f, 0.06f, 0.12f, 0.94f),
                        isClaimed ? new Color(0.60f, 0.66f, 0.76f, 0.28f) : (isUnlocked ? UiTheme.GoldHairline : new Color(0.32f, 0.92f, 0.62f, 0.48f)),
                        34, 240, 1.5f);
                    chipImg.raycastTarget = false;
                }

                float rewardTextMinX = 0.19f;
                if (hasReward)
                {
                    string itemId = ach.Reward[0].Item;
                    string iconPath = itemId == "gem" ? "UI/Icons/icon_gem.png" : itemId == "gold" ? "UI/Icons/icon_gold.png" : null;
                    if (!string.IsNullOrEmpty(iconPath))
                    {
                        Sprite rIcon = AssetService.ResolveStreamingSprite($"ui_icon_{itemId}", new[] { iconPath }, new Vector2(0.5f, 0.5f), "[AchievementView]");
                        if (rIcon != null)
                        {
                            GameObject riGo = ProceduralUiKit.CreateUiObject("RewardIcon", rRt);
                            RectTransform riRt = riGo.GetComponent<RectTransform>();
                            riRt.anchorMin = new Vector2(0.184f, 0.285f);
                            riRt.anchorMax = new Vector2(0.226f, 0.475f);
                            riRt.offsetMin = riRt.offsetMax = Vector2.zero;
                            Image riImg = riGo.AddComponent<Image>();
                            riImg.sprite = rIcon;
                            riImg.preserveAspect = true;
                            riImg.raycastTarget = false;
                            if (isClaimed) riImg.color = new Color(0.72f, 0.76f, 0.84f, 0.80f);
                            rewardTextMinX = 0.234f;
                        }
                    }
                }

                Text rewardLabel = CreateLabel(rRt, "Reward", "", new Vector2(rewardTextMinX, 0.27f), new Vector2(0.515f, 0.49f), 16, isClaimed ? UiTheme.MutedText : UiTheme.EmeraldAccent, TextAnchor.MiddleLeft);
                rewardLabel.fontStyle = FontStyle.Bold;
                rewardLabel.resizeTextForBestFit = true;
                rewardLabel.resizeTextMinSize = 12;
                rewardLabel.resizeTextMaxSize = 16;
                ProceduralUiKit.AddTextShadow(rewardLabel);
                if (hasReward)
                {
                    rewardLabel.SetLocalized("ui.achievements.reward", Game.Core.Localization.LocalizedTextBinding.Key("item/" + ach.Reward[0].Item + ".name"), ach.Reward[0].N);
                }

                // 進度條 current / target（真實進度；已解鎖視為滿格）
                long target = ach.Trigger != null && ach.Trigger.Target > 0 ? ach.Trigger.Target : 1;
                long current = isUnlocked ? target : Math.Max(0, Math.Min(p != null ? p.Progress : 0, target));
                float frac = (float)((double)current / target);
                Color fillColor = isClaimed ? new Color(0.80f, 0.68f, 0.42f, 0.85f) : (isUnlocked ? UiTheme.ChampagneGold : UiTheme.TacticalCyan);
                Image barFill;
                BuildGauge(rRt, "ProgressGauge", new Vector2(0.175f, 0.10f), new Vector2(0.585f, 0.20f), frac, fillColor, out barFill);
                Text progTxt = CreateLabel(rRt, "ProgressText", current + " / " + target, new Vector2(0.595f, 0.05f), new Vector2(0.69f, 0.25f), 15,
                    isUnlocked ? UiTheme.GoldBright : UiTheme.SlateSubtext, TextAnchor.MiddleLeft);
                progTxt.fontStyle = FontStyle.Bold;
                progTxt.resizeTextForBestFit = true;
                progTxt.resizeTextMinSize = 11;
                progTxt.resizeTextMaxSize = 15;
                ProceduralUiKit.AddTextShadow(progTxt);

                // 可領取：領取刃後方呼吸金光
                if (isClaimable)
                {
                    GameObject claimGlowGo = ProceduralUiKit.CreateUiObject("ClaimGlow", rRt);
                    ProceduralUiKit.ApplyStretch(claimGlowGo.GetComponent<RectTransform>(), new Vector2(0.665f, 0.02f), new Vector2(1.0f, 0.98f));
                    Image claimGlowImg = claimGlowGo.AddComponent<Image>();
                    claimGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.80f, 0.36f, 0.55f));
                    claimGlowImg.raycastTarget = false;
                    var claimPulse = claimGlowGo.AddComponent<UiPulseGlow>();
                    claimPulse.MinAlpha = 0.45f;
                    claimPulse.MaxAlpha = 1f;
                    claimPulse.Speed = 2.8f;
                }

                // 領取按鈕
                GameObject btnGo = ProceduralUiKit.CreateUiObject("ClaimBtn_" + achId, rRt);
                RectTransform bRt = btnGo.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(0.70f, 0.22f);
                bRt.anchorMax = new Vector2(0.965f, 0.78f);
                bRt.offsetMin = Vector2.zero;
                bRt.offsetMax = Vector2.zero;

                Image bImg = btnGo.AddComponent<Image>();
                Button btn = btnGo.AddComponent<Button>();
                _claimButtons[achId] = btn;

                if (isClaimed)
                {
                    // 已領取：圓弧暖金低調膠囊
                    UiComponents.StylePill(bImg, new Color(0.11f, 0.13f, 0.20f, 0.84f), new Color(0.05f, 0.06f, 0.11f, 0.90f), warmGoldBorder, 54, 200, 1.6f);
                    btn.interactable = false;
                    Text doneLbl = CreateLabel(bRt, "Lbl", "loc:ui.achievements.claimed", Vector2.zero, Vector2.one, 17, new Color(0.88f, 0.76f, 0.50f, 0.92f), TextAnchor.MiddleCenter);
                    doneLbl.fontStyle = FontStyle.Bold;
                    ProceduralUiKit.AddTextShadow(doneLbl);
                }
                else if (isUnlocked)
                {
                    UiComponents.StyleBlade(btn, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true);
                    btn.interactable = true;
                    btn.onClick.AddListener(() => Claim(achId));
                    Text cLbl = CreateLabel(bRt, "Lbl", "loc:ui.achievements.claim", Vector2.zero, Vector2.one, 18, new Color(0.14f, 0.07f, 0.02f), TextAnchor.MiddleCenter);
                    cLbl.fontStyle = FontStyle.Bold;
                }
                else
                {
                    // 進行中：圓弧玻璃狀態膠囊
                    UiComponents.StylePill(bImg, new Color(0.09f, 0.13f, 0.22f, 0.72f), new Color(0.04f, 0.07f, 0.13f, 0.80f), UiTheme.CyanHairline, 54, 200, 1.5f);
                    btn.interactable = false;
                    Text progLbl = CreateLabel(bRt, "Lbl", "loc:ui.achievements.progress", Vector2.zero, Vector2.one, 16, UiTheme.SlateSubtext, TextAnchor.MiddleCenter);
                    progLbl.fontStyle = FontStyle.Bold;
                    ProceduralUiKit.AddTextShadow(progLbl);
                }
            }
        }

        // ---- 進度條與整體完成度 ----

        /// <summary>
        /// 以圓弧膠囊軌道＋發光填充膠囊建立進度條；fill 依 frac (0..1) 以錨點寬度呈現，末端附柔光亮點。
        /// </summary>
        private static RectTransform BuildGauge(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax, float frac, Color fillColor, out Image fill)
        {
            GameObject trackGo = ProceduralUiKit.CreateUiObject(name, parent);
            RectTransform trackRt = trackGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(trackRt, anchorMin, anchorMax);
            Image trackImg = trackGo.AddComponent<Image>();
            UiComponents.StylePill(trackImg,
                new Color(0.05f, 0.09f, 0.18f, 0.90f),
                new Color(0.03f, 0.05f, 0.11f, 0.95f),
                new Color(fillColor.r, fillColor.g, fillColor.b, 0.44f), 14, 220, 1.2f);
            trackImg.raycastTarget = false;

            GameObject fillGo = ProceduralUiKit.CreateUiObject("Fill", trackRt);
            fill = fillGo.AddComponent<Image>();
            UiComponents.StylePill(fill,
                Color.Lerp(fillColor, Color.white, 0.22f),
                fillColor,
                new Color(1f, 1f, 1f, 0.55f), 12, 160, 0.8f);
            fill.raycastTarget = false;

            GameObject tipGo = ProceduralUiKit.CreateUiObject("Tip", fillGo.transform);
            RectTransform tipRt = tipGo.GetComponent<RectTransform>();
            tipRt.anchorMin = new Vector2(1f, 0f);
            tipRt.anchorMax = new Vector2(1f, 1f);
            tipRt.pivot = new Vector2(0.5f, 0.5f);
            tipRt.offsetMin = new Vector2(-10f, -8f);
            tipRt.offsetMax = new Vector2(10f, 8f);
            Image tipImg = tipGo.AddComponent<Image>();
            tipImg.sprite = UiTheme.GetRadialGlowSprite(new Color(
                Mathf.Min(1f, fillColor.r + 0.20f), Mathf.Min(1f, fillColor.g + 0.20f), Mathf.Min(1f, fillColor.b + 0.20f), 0.85f));
            tipImg.raycastTarget = false;

            SetGaugeFraction(fill, frac);
            return trackRt;
        }

        private static void SetGaugeFraction(Image fill, float frac)
        {
            if (fill == null) return;
            frac = Mathf.Clamp01(frac);
            RectTransform fillRt = fill.rectTransform;
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(frac, 1f);
            fillRt.offsetMin = new Vector2(2f, 2f);
            fillRt.offsetMax = new Vector2(frac >= 0.999f ? -2f : 0f, -2f);
            fill.gameObject.SetActive(frac > 0.001f);
        }

        /// <summary>
        /// 更新頂部整體完成度晶片（已解鎖數 / 總數 與無條件捨去百分比）。
        /// </summary>
        private void UpdateOverallProgress(int done, int total)
        {
            CompletedCount = Mathf.Max(0, done);
            TotalCount = Mathf.Max(0, total);
            int pct = TotalCount > 0 ? (CompletedCount * 100) / TotalCount : 0;
            if (_overallLabel != null) _overallLabel.SetUiText(CompletedCount + " / " + TotalCount + "  (" + pct + "%)");
            SetGaugeFraction(_overallFill, TotalCount > 0 ? (float)CompletedCount / TotalCount : 0f);
        }

        public void ShowClaimReward(IReadOnlyList<ItemStack> rewards)
        {
            LastClaimedRewards = rewards;
        }

        public void ShowError(string message)
        {
            LastError = message;
        }

        private static void ClearAchievementRows(Transform parent)
        {
            if (parent == null) return;
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                Transform child = parent.GetChild(i);
                if (child.name == "ScrollContentProxy") continue;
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
