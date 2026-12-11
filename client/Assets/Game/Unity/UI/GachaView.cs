using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.Gacha;
using Game.Domain.MasterData;
using Game.Domain.Player;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 正式 UGUI 抽卡契約招募介面（依據 design/07_gacha_and_encounter.md 與 design/14_ui_screens.md §1.2 規劃設計）。
    /// 二次元戰術終端科技感風格：多卡池切換、特選角色立繪大看板、保底天井進度條、
    /// 矩陣充能稀有度色階光效演出、單抽全螢幕角色登場揭曉（含台詞與 NEW! 徽章）、
    /// 十連抽取戰術卡牌陣列結算、動態機率詳情彈窗與招募歷史紀錄查詢。
    /// </summary>
    [DisallowMultipleComponent]
    public class GachaView : UnityScreenBase, IGachaView
    {
        public override string ScreenId => "Screen_Gacha";
        [Header("UI 基礎元件")]
        [SerializeField] private CanvasScaler _canvasScaler;
        [SerializeField] private Image _backgroundImage;

        [Header("頂部戰術列")]
        [SerializeField] private Button _btnBack;
        [SerializeField] private Text _titleText;
        [SerializeField] private Text _subTitleText;
        [SerializeField] private Text _gemText;
        [SerializeField] private Text _goldText;
        [SerializeField] private Button _btnAddGemsDebug;
        [SerializeField] private Button _btnRates;
        [SerializeField] private Button _btnHistory;

        [Header("卡池切換標籤列")]
        [SerializeField] private Transform _bannerTabsRoot;
        [SerializeField] private readonly List<Button> _bannerTabButtons = new List<Button>();

        [Header("中央特選角色展示看板")]
        [SerializeField] private Image _bannerBgImage;
        [SerializeField] private Image _featuredPortraitImage;
        [SerializeField] private Image _pedestalHologram;
        [SerializeField] private Text _featuredRarityText;
        [SerializeField] private Text _featuredNameText;
        [SerializeField] private Text _featuredTitleText;
        [SerializeField] private Text _featuredSkillText;

        [Header("保底進度條與說明")]
        [SerializeField] private Image _pityProgressBarFill;
        [SerializeField] private Text _pityProgressText;
        [SerializeField] private Text _pityNoticeText;

        [Header("底部招募操作區")]
        [SerializeField] private Toggle _skipAnimToggle;
        [SerializeField] private Button _btnPullSingle;
        [SerializeField] private Text _pullSingleCostText;
        [SerializeField] private Button _btnPullTen;
        [SerializeField] private Text _pullTenCostText;

        [Header("召喚矩陣光效演出層")]
        [SerializeField] private GameObject _summonAnimLayer;
        [SerializeField] private Image _summonMatrixImage;
        [SerializeField] private Image _summonFlareImage;
        [SerializeField] private Image _summonBeamImage;
        [SerializeField] private Image _summonWhiteoutImage;
        [SerializeField] private Text _summonStatusText;
        [SerializeField] private Button _btnSkipAnim;

        [Header("單抽登場揭曉彈窗 (Single Reveal)")]
        [SerializeField] private GameObject _singleRevealModal;
        [SerializeField] private Image _revealPortraitImage;
        [SerializeField] private Text _revealRarityBadge;
        [SerializeField] private Text _revealCharacterName;
        [SerializeField] private Text _revealRoleTag;
        [SerializeField] private Text _revealQuoteText;
        [SerializeField] private GameObject _revealNewBadge;
        [SerializeField] private Text _revealNewBadgeText;
        [SerializeField] private GameObject _revealDuplicateBadge;
        [SerializeField] private Button _revealClickAnywhereButton;

        [Header("十連抽戰術卡牌結算彈窗 (Ten Results)")]
        [SerializeField] private GameObject _tenResultModal;
        [SerializeField] private Transform _resultGridRoot;
        [SerializeField] private Button _btnResultRePull;
        [SerializeField] private Button _btnResultConfirm;

        [Header("機率詳情彈窗")]
        [SerializeField] private GameObject _rateModal;
        [SerializeField] private Text _rateDetailsText;
        [SerializeField] private Button _btnRateModalClose;

        [Header("招募歷史彈窗")]
        [SerializeField] private GameObject _historyModal;
        [SerializeField] private Text _historyListText;
        [SerializeField] private Button _btnHistoryModalClose;

        [Header("浮動提示 (Toast)")]
        [SerializeField] private GameObject _toastRoot;
        [SerializeField] private Text _toastText;
        [SerializeField] private CanvasGroup _toastCanvasGroup;

        // Presenter & State
        private GachaPresenter _presenter;
        public GachaPresenter Presenter => _presenter;

        // M2-6 測試與狀態暴露屬性
        public string CurrentBannerId => _currentBannerId;
        public string FeaturedCharacterId { get; private set; } = "char04_elysia";
        public string FeaturedCharacterName => _featuredNameText != null ? _featuredNameText.text : string.Empty;
        public string FeaturedSkillDescription => _featuredSkillText != null ? _featuredSkillText.text : string.Empty;

        private LobbyView _lobbyView;
        private string _currentBannerId = "banner_std";
        private Coroutine _toastCoroutine;
        private Coroutine _animCoroutine;
        private Coroutine _tenRevealCoroutine;
        private bool _isInitialized;
        private GameCore _core;
        private bool _usesInstalledCore;
        private IReadOnlyList<GachaResultEntry> _lastPullResults;

        public override bool IsVisible
        {
            get => _canvas != null && _canvas.enabled;
            set
            {
                if (_canvas != null) _canvas.enabled = value;
            }
        }

        private void Awake()
        {
            EnsureUIHierarchy();
        }

        private void Start()
        {
            InitPresenterIfReady();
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
            CloseAllModals();
        }

        public override bool OnBackRequested()
        {
            if (_summonAnimLayer != null && _summonAnimLayer.activeSelf)
            {
                SkipSummonAnimation();
                return true;
            }
            if (_rateModal != null && _rateModal.activeSelf)
            {
                _rateModal.SetActive(false);
                return true;
            }
            if (_historyModal != null && _historyModal.activeSelf)
            {
                _historyModal.SetActive(false);
                return true;
            }
            if (_singleRevealModal != null && _singleRevealModal.activeSelf)
            {
                _singleRevealModal.SetActive(false);
                return true;
            }
            if (_tenResultModal != null && _tenResultModal.activeSelf)
            {
                CloseTenResultModal();
                return true;
            }
            return false;
        }

        private void Update()
        {
            InitPresenterIfReady();
            UiNavigationInput.RouteLegacyEscape(this);

        }

        public void Initialize(GameCore core)
        {
            if (core == null) return;
            EnsureUIHierarchy();
            if (_core != null && !ReferenceEquals(_core, core))
            {
                if (_animCoroutine != null) StopCoroutine(_animCoroutine);
                if (_tenRevealCoroutine != null) StopCoroutine(_tenRevealCoroutine);
                if (_toastCoroutine != null) StopCoroutine(_toastCoroutine);
                _animCoroutine = null;
                _tenRevealCoroutine = null;
                _toastCoroutine = null;
                _lastPullResults = null;
                CloseAllModals();
            }
            _presenter?.DetachView();
            _core = core;
            _usesInstalledCore = ReferenceEquals(core, GameServices.Core);
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;
            _presenter = new GachaPresenter(core);
            _presenter.AttachView(this);
            _isInitialized = true;

            RefreshAll();
        }

        private void InitPresenterIfReady()
        {
            if (_isInitialized && (!_usesInstalledCore || GameServices.Core == null || ReferenceEquals(_core, GameServices.Core))) return;
            if (GameServices.IsReady && GameServices.Core != null)
            {
                Initialize(GameServices.Core);
            }
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            _usesInstalledCore = false;
            _isInitialized = false;
            _lastPullResults = null;
            _animCoroutine = null;
            _tenRevealCoroutine = null;
            _toastCoroutine = null;
            CloseAllModals();
            if (_toastRoot != null) _toastRoot.SetActive(false);
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            _presenter?.DetachView();
        }

        public void Open(LobbyView lobby = null)
        {
            _lobbyView = lobby;
            EnsureUIHierarchy();
            gameObject.SetActive(true);
            if (_canvas != null) _canvas.enabled = true;

            InitPresenterIfReady();
            RefreshAll();
        }

        public void Close()
        {
            // 關閉所有彈窗
            CloseAllModals();

            if (GameServices.Navigator != null && ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
            {
                GameServices.Navigator.Pop();
                return;
            }

            gameObject.SetActive(false);
            if (_canvas != null) _canvas.enabled = false;

            if (_lobbyView != null)
            {
                _lobbyView.gameObject.SetActive(true);
                _lobbyView.RefreshPlayerHeader();
            }
        }

        private void HandleEscapeKey()
        {
            if (_summonAnimLayer != null && _summonAnimLayer.activeSelf)
            {
                SkipSummonAnimation();
                return;
            }
            if (_rateModal != null && _rateModal.activeSelf)
            {
                _rateModal.SetActive(false);
                return;
            }
            if (_historyModal != null && _historyModal.activeSelf)
            {
                _historyModal.SetActive(false);
                return;
            }
            if (_singleRevealModal != null && _singleRevealModal.activeSelf)
            {
                _singleRevealModal.SetActive(false);
                return;
            }
            if (_tenResultModal != null && _tenResultModal.activeSelf)
            {
                CloseTenResultModal();
                return;
            }
            Close();
        }

        public void RefreshAll()
        {
            RefreshHeaderCurrencies();
            RefreshBannerDisplay(_currentBannerId);
        }

        public void RefreshHeaderCurrencies()
        {
            if (_presenter == null) return;

            long gems = _presenter.GetGemCount();
            long gold = _presenter.GetGoldCount();

            if (_gemText != null) _gemText.SetUiText($"{gems:N0}");
            if (_goldText != null) _goldText.SetUiText($"{gold:N0}");
        }

        public void SwitchBanner(string bannerId)
        {
            _currentBannerId = bannerId;
            RefreshBannerDisplay(bannerId);
        }

        public void RefreshBannerDisplay(string bannerId)
        {
            if (_presenter == null) return;

            var banner = _presenter.GetBanner(bannerId);
            if (banner == null) return;

            // 標題與副標
            if (_titleText != null) _titleText.SetUiText("loc:ui.gacha.title");
            if (_subTitleText != null)
            {
                _subTitleText.SetLocalized("ui.gacha.banner", Game.Core.Localization.LocalizedTextBinding.Key("gacha/" + bannerId + ".name"));
            }

            // 保底天井
            int pity = _presenter.GetPityCount(bannerId);
            int hardAt = _presenter.GetPityLimit(bannerId);
            float ratio = hardAt > 0 ? Mathf.Clamp01((float)pity / hardAt) : 0f;

            if (_pityProgressBarFill != null)
            {
                _pityProgressBarFill.rectTransform.anchorMax = new Vector2(ratio, 1f);
            }
            if (_pityProgressText != null)
            {
                int remaining = Math.Max(0, hardAt - pity);
                _pityProgressText.SetLocalized("text.ui.gacha.pity", pity, hardAt, remaining);
            }
            if (_pityNoticeText != null)
            {
                _pityNoticeText.SetUiText("loc:text.ui.gacha.guarantee_notice");
            }

            if (_pullSingleCostText != null && banner.Cost.Single.Count > 0) _pullSingleCostText.SetLocalized("ui.gacha.cost", banner.Cost.Single[0].N);
            if (_pullTenCostText != null && banner.Cost.Ten.Count > 0) _pullTenCostText.SetLocalized("ui.gacha.ten_cost", banner.Cost.Ten[0].N);

            // 高亮當前選中卡池分頁
            for (int i = 0; i < _bannerTabButtons.Count; i++)
            {
                var tabBtn = _bannerTabButtons[i];
                if (tabBtn == null) continue;
                bool active = tabBtn.name == "Tab_" + bannerId;
                var tabImg = tabBtn.GetComponent<Image>();
                if (tabImg != null)
                {
                    if (active)
                    {
                        UiComponents.StylePill(tabImg,
                            new Color(0.24f, 0.19f, 0.10f, 0.96f),
                            new Color(0.08f, 0.09f, 0.14f, 0.98f),
                            UiTheme.GoldBright, 86, 304, 2.2f);
                    }
                    else
                    {
                        UiComponents.StylePill(tabImg,
                            new Color(0.10f, 0.15f, 0.26f, 0.80f),
                            new Color(0.05f, 0.08f, 0.15f, 0.86f),
                            new Color(0.62f, 0.76f, 0.96f, 0.36f), 86, 304, 1.5f);
                    }
                }
                var edge = tabBtn.transform.Find("ActiveEdge");
                if (edge != null) edge.gameObject.SetActive(active);
                var tabTitle = tabBtn.transform.Find("Title")?.GetComponent<Text>();
                if (tabTitle != null) tabTitle.color = active ? UiTheme.GoldBright : UiTheme.IvoryText;
                var tabSub = tabBtn.transform.Find("Sub")?.GetComponent<Text>();
                if (tabSub != null) tabSub.color = active ? new Color(0.96f, 0.88f, 0.68f, 0.92f) : UiTheme.SlateSubtext;
                var thumbFrame = tabBtn.transform.Find("ThumbFrame")?.GetComponent<Image>();
                if (thumbFrame != null)
                {
                    UiComponents.StyleCircleMedallion(thumbFrame,
                        active ? new Color(1.00f, 0.90f, 0.66f, 0.96f) : new Color(0.76f, 0.84f, 0.96f, 0.90f),
                        active ? new Color(0.66f, 0.48f, 0.24f, 0.96f) : new Color(0.32f, 0.42f, 0.60f, 0.92f),
                        active ? UiTheme.GoldBright : UiTheme.GoldHairline,
                        new Color(1f, 1f, 1f, 0.45f), 96);
                }
            }

            // 特選角色展示 (M2-6 動態查詢主打角色；常駐與 UR 卡池由愛麗西亞主打，保留 BannerBackdrop 貼圖契約但隱藏舊版角色卡池底圖殘影)
            if (_bannerBgImage != null)
            {
                Sprite bannerSp = TryLoadBannerSprite(bannerId);
                bool hideLegacyBannerOverlay = bannerId == "banner_std" || bannerId == "banner_ur";
                _bannerBgImage.sprite = bannerSp;
                _bannerBgImage.color = (bannerSp != null && !hideLegacyBannerOverlay) ? new Color(1f, 1f, 1f, 0.30f) : Color.clear;
            }

            var featuredChar = _presenter.GetFeaturedCharacter(bannerId);
            string featuredId = featuredChar?.Id ?? (banner.Id == "banner_sakura_up" ? "char18_sakura_miko" : "char04_elysia");
            if (banner.Id == "banner_std" || banner.Id == "banner_ur")
            {
                featuredId = "char04_elysia";
            }
            FeaturedCharacterId = featuredId;
            if (featuredId == "char18_sakura_miko" || banner.Id == "banner_sakura_up")
            {
                if (_featuredRarityText != null) _featuredRarityText.SetUiText("loc:ui.gacha.ssr_pickup");
                if (_featuredRarityText != null) _featuredRarityText.color = new Color(1f, 0.72f, 0.85f, 1f);
                if (_featuredNameText != null) _featuredNameText.SetLocalized("char/" + featuredId + ".name");
                if (_featuredTitleText != null) _featuredTitleText.SetUiText("loc:ui.gacha.sakura_title");
                if (_featuredSkillText != null) _featuredSkillText.SetUiText("loc:text.ui.gacha.sakura_skill");
                if (_featuredPortraitImage != null)
                {
                    Sprite sp = TryLoadCharacterSprite(featuredId) ?? TryLoadCharacterSprite("char18_sakura");
                    if (sp != null)
                    {
                        _featuredPortraitImage.sprite = UiTheme.FeatherCroppedEdges(sp);
                        _featuredPortraitImage.color = Color.white;
                    }
                }
                return;
            }
            if (banner.Id == "banner_ur")
            {
                if (_featuredRarityText != null) _featuredRarityText.SetUiText("loc:ui.gacha.ur");
                if (_featuredRarityText != null) _featuredRarityText.color = new Color(1f, 0.4f, 0.9f, 1f);
                if (_featuredNameText != null) _featuredNameText.SetUiText("loc:ui.gacha.elysia_ur");
                if (_featuredTitleText != null) _featuredTitleText.SetUiText("loc:ui.gacha.elysia_ur_title");
                if (_featuredSkillText != null) _featuredSkillText.SetUiText("loc:text.ui.gacha.ur_skill");
            }
            else if (banner.Id == "banner_std" || featuredId == "char04_elysia")
            {
                if (_featuredRarityText != null) _featuredRarityText.SetUiText("loc:ui.gacha.elysia_featured");
                if (_featuredRarityText != null) _featuredRarityText.color = new Color(1f, 0.85f, 0.2f, 1f);
                if (_featuredNameText != null) _featuredNameText.SetUiText("loc:ui.gacha.elysia_name");
                if (_featuredTitleText != null) _featuredTitleText.SetUiText("loc:ui.gacha.elysia_title");
                if (_featuredSkillText != null) _featuredSkillText.SetUiText("loc:text.ui.gacha.elysia_skill");
            }
            else
            {
                if (_featuredRarityText != null) _featuredRarityText.SetUiText("loc:ui.gacha.ssr_pickup");
                if (_featuredRarityText != null) _featuredRarityText.color = new Color(1f, 0.85f, 0.2f, 1f);
                if (_featuredNameText != null) _featuredNameText.SetLocalized("char/" + featuredId + ".name");
                if (_featuredTitleText != null) _featuredTitleText.SetUiText(GetRoleDisplayTitle(featuredId));
                if (_featuredSkillText != null) _featuredSkillText.SetUiText(GetCharacterDebutQuote(featuredId));
            }

            // 嘗試載入特選角色立繪（依當前卡池主打角色動態解析，並對觸邊髮絲做柔邊羽化）
            if (_featuredPortraitImage != null)
            {
                Sprite sp = TryLoadCharacterSprite(featuredId) ?? TryLoadCharacterSprite("char04_elysia");
                if (sp != null)
                {
                    _featuredPortraitImage.sprite = UiTheme.FeatherCroppedEdges(sp);
                    _featuredPortraitImage.color = Color.white;
                }
            }
        }

        #region 招募按鈕與演出流程

        public void OnClickPullSingle()
        {
            if (_presenter == null) return;
            long gems = _presenter.GetGemCount();
            if (gems < 150)
            {
                ShowLocalizedToast("text.ui.gacha.insufficient", 150, gems);
                return;
            }

            ExecutePull(1);
        }

        public void OnClickPullTen()
        {
            if (_presenter == null) return;
            long gems = _presenter.GetGemCount();
            if (gems < 1500)
            {
                ShowLocalizedToast("text.ui.gacha.insufficient", 1500, gems);
                return;
            }

            ExecutePull(10);
        }

        private void ExecutePull(int count)
        {
            var res = _presenter.Pull(_currentBannerId, count);
            if (res.Ok)
            {
                GameServices.Audio?.PlaySe("se/gacha_pull");
                _lastPullResults = res.Value;
                RefreshHeaderCurrencies();
                RefreshBannerDisplay(_currentBannerId);

                bool skipAnim = (_skipAnimToggle != null && _skipAnimToggle.isOn) || !Application.isPlaying;
                if (skipAnim)
                {
                    DisplayPullResultsImmediate(res.Value);
                }
                else
                {
                    StartSummonAnimation(res.Value);
                }
            }
            else
            {
                ShowError(res.Error);
            }
        }

        private void StartSummonAnimation(IReadOnlyList<GachaResultEntry> results)
        {
            if (_animCoroutine != null) StopCoroutine(_animCoroutine);
            _animCoroutine = StartCoroutine(CoSummonAnimation(results));
        }

        private IEnumerator CoSummonAnimation(IReadOnlyList<GachaResultEntry> results)
        {
            if (_summonAnimLayer == null)
            {
                DisplayPullResultsImmediate(results);
                yield break;
            }

            _summonAnimLayer.SetActive(true);

            // 判斷本次抽取最高稀有度
            string highestRarity = "R";
            foreach (var r in results)
            {
                if (r.Draw.Rarity == "UR") { highestRarity = "UR"; break; }
                if (r.Draw.Rarity == "SSR") highestRarity = "SSR";
                else if (r.Draw.Rarity == "SR" && highestRarity != "SSR") highestRarity = "SR";
            }

            Color cyanStage = UiTheme.TacticalCyan;
            Color targetColor = GetRarityColor(highestRarity);
            bool isHighTier = highestRarity == "SSR" || highestRarity == "UR";

            if (_summonStatusText != null) _summonStatusText.SetLocalized("text.ui.gacha.resonance", highestRarity);
            if (_summonWhiteoutImage != null)
            {
                _summonWhiteoutImage.color = new Color(1f, 0.98f, 0.92f, 0f);
                _summonWhiteoutImage.gameObject.SetActive(true);
            }
            if (_summonBeamImage != null)
            {
                _summonBeamImage.rectTransform.localScale = new Vector3(0.4f, 1f, 1f);
                _summonBeamImage.color = new Color(cyanStage.r, cyanStage.g, cyanStage.b, 0.35f);
            }

            // 三段式儀式演出：0..0.42s 星盤啟動充能 -> 0.42..1.05s 稀有度升階光柱爆發 -> 1.05..1.35s 全螢幕聖光白化揭曉
            float duration = 1.35f;
            float elapsed = 0f;
            bool escalatedSoundPlayed = false;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(elapsed / duration);

                Color stageCol;
                if (t < 0.32f)
                {
                    stageCol = cyanStage;
                }
                else if (highestRarity == "UR")
                {
                    float hue = Mathf.Repeat(elapsed * 1.4f, 1f);
                    stageCol = Color.Lerp(targetColor, Color.HSVToRGB(hue, 0.72f, 1f), 0.55f);
                }
                else
                {
                    float blend = Mathf.Clamp01((t - 0.32f) / 0.25f);
                    stageCol = Color.Lerp(cyanStage, targetColor, blend);
                }

                if (!escalatedSoundPlayed && t >= 0.42f && isHighTier)
                {
                    escalatedSoundPlayed = true;
                    GameServices.Audio?.PlaySe("se/battle_skill");
                }

                if (_summonMatrixImage != null)
                {
                    float speed = Mathf.Lerp(180f, isHighTier ? 680f : 440f, t * t);
                    _summonMatrixImage.rectTransform.Rotate(Vector3.forward, -speed * Time.deltaTime);
                    float scale = 0.78f + 0.38f * Mathf.Sin(t * Mathf.PI) + (t > 0.7f ? (t - 0.7f) * 1.2f : 0f);
                    _summonMatrixImage.rectTransform.localScale = new Vector3(scale, scale, 1f);
                    _summonMatrixImage.color = new Color(stageCol.r, stageCol.g, stageCol.b, 0.92f);
                }

                if (_summonFlareImage != null)
                {
                    float flareScale = 0.65f + t * (isHighTier ? 1.35f : 0.85f);
                    _summonFlareImage.rectTransform.localScale = new Vector3(flareScale, flareScale, 1f);
                    _summonFlareImage.color = new Color(stageCol.r, stageCol.g, stageCol.b, Mathf.Lerp(0.35f, 0.92f, t));
                }

                if (_summonBeamImage != null)
                {
                    float beamW = t < 0.35f ? Mathf.Lerp(0.25f, 0.9f, t / 0.35f) : Mathf.Lerp(0.9f, isHighTier ? 4.4f : 2.6f, (t - 0.35f) / 0.65f);
                    _summonBeamImage.rectTransform.localScale = new Vector3(beamW, 1f, 1f);
                    _summonBeamImage.color = new Color(stageCol.r, stageCol.g, stageCol.b, Mathf.Lerp(0.25f, 0.88f, t));
                }

                if (_summonWhiteoutImage != null)
                {
                    float whiteAlpha = t > 0.76f ? Mathf.Pow((t - 0.76f) / 0.24f, 1.6f) * 0.96f : 0f;
                    _summonWhiteoutImage.color = new Color(1f, 0.98f, 0.92f, whiteAlpha);
                }

                yield return null;
            }

            if (_summonWhiteoutImage != null) _summonWhiteoutImage.color = new Color(1f, 0.98f, 0.92f, 0f);
            _summonAnimLayer.SetActive(false);
            _animCoroutine = null;
            DisplayPullResultsImmediate(results);
        }

        public void SkipSummonAnimation()
        {
            if (_animCoroutine != null)
            {
                StopCoroutine(_animCoroutine);
                _animCoroutine = null;
            }
            if (_summonAnimLayer != null) _summonAnimLayer.SetActive(false);
            if (_lastPullResults != null)
            {
                DisplayPullResultsImmediate(_lastPullResults);
            }
        }

        private void DisplayPullResultsImmediate(IReadOnlyList<GachaResultEntry> results)
        {
            if (results == null || results.Count == 0) return;

            if (results.Count == 1)
            {
                // 單抽大卡面全螢幕展示
                ShowSingleRevealModal(results[0]);
            }
            else
            {
                // 十連戰術卡牌結算
                ShowTenResultsModal(results);
            }
        }

        #endregion

        #region 單抽大卡面與十連結算呈現

        public void ShowSingleRevealModal(GachaResultEntry entry)
        {
            if (_singleRevealModal == null) return;
            _singleRevealModal.SetActive(true);

            string charId = entry.Draw.Char;
            string rarity = entry.Draw.Rarity;
            string charName = GetCharacterDisplayName(charId);

            if (_revealRarityBadge != null)
            {
                _revealRarityBadge.SetUiText($"★ {rarity} ★");
                _revealRarityBadge.color = GetRarityColor(rarity);
            }
            if (_revealCharacterName != null) _revealCharacterName.SetLocalized("char/" + charId + ".name");
            if (_revealRoleTag != null) _revealRoleTag.SetUiText(GetRoleDisplayTitle(charId));
            if (_revealQuoteText != null) _revealQuoteText.SetUiText(GetCharacterDebutQuote(charId));

            if (_revealNewBadge != null) _revealNewBadge.SetActive(entry.IsNew);
            if (_revealDuplicateBadge != null) _revealDuplicateBadge.SetActive(!entry.IsNew);
            if (_revealNewBadgeText != null)
            {
                if (entry.IsNew && entry.UnlockGemReward > 0)
                    _revealNewBadgeText.SetLocalized("text.ui.gacha.unlock_reward_short", entry.UnlockGemReward);
                else
                    _revealNewBadgeText.SetUiText("loc:ui.gacha.new");
            }

            if (_revealPortraitImage != null)
            {
                Sprite sp = TryLoadCharacterSprite(charId);
                if (sp != null)
                {
                    _revealPortraitImage.sprite = sp;
                    _revealPortraitImage.color = Color.white;
                }
            }

            if (Application.isPlaying)
            {
                bool high = rarity == "SSR" || rarity == "UR";
                GameServices.Audio?.PlaySe(high ? "se/battle_skill" : "se/ui_confirm");
                GameServices.Audio?.PlayVoice(charId + "/gacha_summon");
            }
        }

        private static int RarityRank(string rarity)
        {
            return rarity switch
            {
                "UR" => 4,
                "SSR" => 3,
                "SR" => 2,
                _ => 1
            };
        }

        public void ShowTenResultsModal(IReadOnlyList<GachaResultEntry> results)
        {
            if (_tenResultModal == null || _resultGridRoot == null) return;
            if (_tenRevealCoroutine != null)
            {
                StopCoroutine(_tenRevealCoroutine);
                _tenRevealCoroutine = null;
            }
            _tenResultModal.SetActive(true);

            // 清理舊卡片子節點
            for (int i = _resultGridRoot.childCount - 1; i >= 0; i--)
            {
                GameObject old = _resultGridRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(old);
                else DestroyImmediate(old);
            }

            // 動態構建 10 張全幅豪華立繪戰術卡牌
            var spawnedCards = new List<RectTransform>(results.Count);
            var spawnedGroups = new List<CanvasGroup>(results.Count);
            var spawnedHigh = new List<bool>(results.Count);
            GachaResultEntry spotlight = null;
            for (int i = 0; i < results.Count; i++)
            {
                var entry = results[i];
                GameObject card = CreateResultCardUI(_resultGridRoot, i, entry);
                spawnedCards.Add(card.GetComponent<RectTransform>());
                var cg = card.GetComponent<CanvasGroup>() ?? card.AddComponent<CanvasGroup>();
                spawnedGroups.Add(cg);
                bool high = entry.Draw.Rarity == "SSR" || entry.Draw.Rarity == "UR";
                spawnedHigh.Add(high);

                if (spotlight == null
                    || RarityRank(entry.Draw.Rarity) > RarityRank(spotlight.Draw.Rarity)
                    || (RarityRank(entry.Draw.Rarity) == RarityRank(spotlight.Draw.Rarity) && entry.IsNew && !spotlight.IsNew))
                {
                    spotlight = entry;
                }
            }

            if (Application.isPlaying)
            {
                bool anyHigh = spotlight != null && (spotlight.Draw.Rarity == "SSR" || spotlight.Draw.Rarity == "UR");
                GameServices.Audio?.PlaySe(anyHigh ? "se/battle_skill" : "se/ui_confirm");
                if (spotlight != null && !string.IsNullOrEmpty(spotlight.Draw.Char))
                {
                    GameServices.Audio?.PlayVoice(spotlight.Draw.Char + "/gacha_summon");
                }
                _tenRevealCoroutine = StartCoroutine(CoStaggerTenCards(spawnedCards, spawnedGroups, spawnedHigh));
            }
        }

        private IEnumerator CoStaggerTenCards(List<RectTransform> cards, List<CanvasGroup> groups, List<bool> highs)
        {
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] != null) cards[i].localScale = new Vector3(0.72f, 0.72f, 1f);
                if (groups[i] != null) groups[i].alpha = 0f;
            }
            for (int i = 0; i < cards.Count; i++)
            {
                if (cards[i] == null || groups[i] == null) continue;
                if (highs[i]) GameServices.Audio?.PlaySe("se/ui_click");
                float t = 0f;
                const float dur = 0.08f;
                while (t < dur)
                {
                    t += Time.unscaledDeltaTime;
                    float k = Mathf.Clamp01(t / dur);
                    float ease = 1f - Mathf.Pow(1f - k, 3f);
                    if (cards[i] != null)
                    {
                        float s = Mathf.Lerp(0.72f, 1f, ease);
                        cards[i].localScale = new Vector3(s, s, 1f);
                    }
                    if (groups[i] != null) groups[i].alpha = ease;
                    yield return null;
                }
                if (cards[i] != null) cards[i].localScale = Vector3.one;
                if (groups[i] != null) groups[i].alpha = 1f;
            }
            _tenRevealCoroutine = null;
        }

        private GameObject CreateResultCardUI(Transform parent, int index, GachaResultEntry entry)
        {
            string charId = entry.Draw.Char;
            string rarity = entry.Draw.Rarity;
            Color rarityColor = GetRarityColor(rarity);
            string charName = GetCharacterDisplayName(charId);

            var cardGo = CreateUIObject($"Card_{index}_{charId}", parent);
            var cardRt = cardGo.GetComponent<RectTransform>();
            cardRt.sizeDelta = new Vector2(165, 230);

            // 奢華切角黑曜石底框（以稀有度邊框描邊）
            var cardImg = cardGo.AddComponent<Image>();
            UiComponents.StyleChamferedCard(cardImg, new Color(rarityColor.r, rarityColor.g, rarityColor.b, 0.88f), 10, false, 0.96f);

            // 背景柔焦稀有度光暈
            var glowGo = CreateUIObject("RarityGlow", cardGo.transform);
            StretchFull(glowGo.GetComponent<RectTransform>(), 4);
            var glowImg = glowGo.AddComponent<Image>();
            glowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(rarityColor.r, rarityColor.g, rarityColor.b, 0.28f));
            glowImg.raycastTarget = false;

            // 全幅滿版角色立繪（消除陽春圓框感）
            Sprite bustSp = TryLoadCharacterSprite($"{charId}_bust") ?? TryLoadCharacterSprite(charId);
            if (bustSp != null)
            {
                var portGo = CreateUIObject("Portrait", cardGo.transform);
                ProceduralUiKit.ApplyStretch(portGo.GetComponent<RectTransform>(), new Vector2(0.04f, 0.14f), new Vector2(0.96f, 0.96f));
                var pImg = portGo.AddComponent<Image>();
                pImg.sprite = bustSp;
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;
            }
            else
            {
                var initialGo = CreateUIObject("Initial", cardGo.transform);
                ProceduralUiKit.ApplyStretch(initialGo.GetComponent<RectTransform>(), new Vector2(0.1f, 0.28f), new Vector2(0.9f, 0.84f));
                var initTxt = initialGo.AddComponent<Text>();
                initTxt.font = GetDefaultFont();
                initTxt.fontSize = 40;
                initTxt.fontStyle = FontStyle.Bold;
                initTxt.alignment = TextAnchor.MiddleCenter;
                initTxt.color = rarityColor;
                initTxt.SetUiText(charName.Substring(0, Math.Min(1, charName.Length)));
            }

            // 底部漸層暗幕（襯托角色名與狀態字清晰可讀）
            UiComponents.AddVerticalScrim(cardGo.transform, new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.44f),
                new Color(0.02f, 0.035f, 0.075f, 0f), new Color(0.02f, 0.035f, 0.075f, 0.96f), "CardScrim");

            // 頂部稀有度發光飾條與徽章
            var topStripGo = CreateUIObject("TopRarityBar", cardGo.transform);
            ProceduralUiKit.ApplyStretch(topStripGo.GetComponent<RectTransform>(), new Vector2(0.08f, 0.965f), new Vector2(0.92f, 0.995f));
            var topStripImg = topStripGo.AddComponent<Image>();
            topStripImg.color = rarityColor;
            topStripImg.raycastTarget = false;

            var rBadgeGo = CreateUIObject("RarityBadge", cardGo.transform);
            var rBadgeRt = rBadgeGo.GetComponent<RectTransform>();
            rBadgeRt.anchorMin = new Vector2(0.06f, 0.83f);
            rBadgeRt.anchorMax = new Vector2(0.56f, 0.95f);
            rBadgeRt.offsetMin = rBadgeRt.offsetMax = Vector2.zero;
            var rBadgeImg = rBadgeGo.AddComponent<Image>();
            UiComponents.StyleChamferedCard(rBadgeImg, new Color(rarityColor.r, rarityColor.g, rarityColor.b, 0.72f), 5, true, 0.90f);

            var rTxtGo = CreateUIObject("RarityText", rBadgeGo.transform);
            StretchFull(rTxtGo.GetComponent<RectTransform>());
            var rTxt = rTxtGo.AddComponent<Text>();
            rTxt.font = GetDefaultFont();
            rTxt.fontSize = 13;
            rTxt.fontStyle = FontStyle.Bold;
            rTxt.alignment = TextAnchor.MiddleCenter;
            rTxt.color = rarityColor;
            rTxt.SetUiText($"★ {rarity}");
            ProceduralUiKit.AddTextShadow(rTxt, 0.95f);

            // 底部名稱列
            var nameGo = CreateUIObject("Name", cardGo.transform);
            ProceduralUiKit.ApplyStretch(nameGo.GetComponent<RectTransform>(), new Vector2(0.06f, 0.13f), new Vector2(0.94f, 0.27f));
            var nameTxt = nameGo.AddComponent<Text>();
            nameTxt.font = GetDefaultFont();
            nameTxt.fontSize = 16;
            nameTxt.fontStyle = FontStyle.Bold;
            nameTxt.alignment = TextAnchor.MiddleCenter;
            nameTxt.color = UiTheme.IvoryText;
            nameTxt.SetLocalized("char/" + charId + ".name");
            ProceduralUiKit.AddTextShadow(nameTxt, 0.95f);

            // 底部狀態（NEW! 或是重複轉換）
            var statusGo = CreateUIObject("Status", cardGo.transform);
            ProceduralUiKit.ApplyStretch(statusGo.GetComponent<RectTransform>(), new Vector2(0.06f, 0.03f), new Vector2(0.94f, 0.13f));
            var statusTxt = statusGo.AddComponent<Text>();
            statusTxt.font = GetDefaultFont();
            statusTxt.fontSize = 11;
            statusTxt.alignment = TextAnchor.MiddleCenter;

            if (entry.IsNew)
            {
                statusTxt.color = UiTheme.GoldBright;
                statusTxt.fontStyle = FontStyle.Bold;
                if (entry.UnlockGemReward > 0)
                    statusTxt.SetLocalized("text.ui.gacha.unlock_reward_short", entry.UnlockGemReward);
                else
                    statusTxt.SetUiText("loc:ui.gacha.new_contract");

                // 右上角切角 NEW! 紅金徽章
                var newTagGo = CreateUIObject("NewRibbon", cardGo.transform);
                var newRt = newTagGo.GetComponent<RectTransform>();
                newRt.anchorMin = new Vector2(0.60f, 0.84f);
                newRt.anchorMax = new Vector2(0.96f, 0.95f);
                newRt.offsetMin = newRt.offsetMax = Vector2.zero;
                var newImg = newTagGo.AddComponent<Image>();
                UiComponents.StyleBladeImage(newImg, UiTheme.BladeStyle.CrimsonDanger, 5);
                var nTxtGo = CreateUIObject("NTxt", newTagGo.transform);
                StretchFull(nTxtGo.GetComponent<RectTransform>());
                var nTxt = nTxtGo.AddComponent<Text>();
                nTxt.font = GetDefaultFont();
                nTxt.fontSize = 11;
                nTxt.fontStyle = FontStyle.Bold;
                nTxt.alignment = TextAnchor.MiddleCenter;
                nTxt.color = Color.white;
                nTxt.SetUiText("loc:ui.gacha.new");
                ProceduralUiKit.AddTextShadow(nTxt, 0.9f);
            }
            else
            {
                statusTxt.color = UiTheme.TacticalCyan;
                statusTxt.SetUiText("loc:ui.gacha.duplicate");
            }
            return cardGo;
        }

        #endregion

        #region 機率與歷史彈窗

        public void OpenRateModal()
        {
            if (_rateModal == null || _presenter == null) return;
            _rateModal.SetActive(true);

            var banner = _presenter.GetBanner(_currentBannerId);
            if (banner == null) return;

            if (_rateDetailsText != null) _rateDetailsText.SetLocalizedRenderer(loc =>
            {
                var info = new System.Text.StringBuilder();
                string bannerName = loc.Get("gacha/" + banner.Id + ".name");
                info.AppendLine(loc.Get("text.ui.gacha.rate_header", bannerName, banner.Cost.Single[0].N, banner.Cost.Ten[0].N));
                foreach (var rate in banner.Rates) info.AppendLine(loc.Get("text.ui.gacha.rate_row", rate.Key, rate.Value));
                info.AppendLine(loc.Get("text.ui.gacha.hard_pity", banner.Pity.HardAt, banner.Pity.Rarity));
                info.AppendLine(loc.Get("text.ui.gacha.ten_rules", banner.TenPullGuarantee));
                info.AppendLine(loc.Get("text.ui.gacha.duplicate_rules"));
                info.AppendLine(loc.Get("ui.gacha.pool"));
                foreach (var pool in banner.Pool)
                {
                    var names = new List<string>();
                    foreach (string id in pool.Value) names.Add(loc.Get("char/" + id + ".name"));
                    info.AppendLine($"[{pool.Key}] {string.Join(", ", names)}");
                }
                return info.ToString();
            });
        }

        public void OpenHistoryModal()
        {
            if (_historyModal == null || _presenter == null) return;
            _historyModal.SetActive(true);

            var history = _presenter.GetHistory(40);
            if (history == null || history.Count == 0)
            {
                if (_historyListText != null) _historyListText.SetUiText("loc:ui.gacha.history_empty");
                return;
            }

            if (_historyListText != null) _historyListText.SetLocalizedRenderer(loc =>
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine(loc.Get("ui.gacha.history_title"));
                for (int i = history.Count - 1; i >= 0; i--)
                {
                    var h = history[i];
                    sb.AppendLine(loc.Get("text.ui.gacha.history_row", h.Rarity, loc.Get("char/" + h.Char + ".name"), loc.Get("gacha/" + h.Banner + ".name"), h.AtUtc));
                }
                return sb.ToString();
            });
        }

        private void CloseTenResultModal()
        {
            if (_tenRevealCoroutine != null)
            {
                StopCoroutine(_tenRevealCoroutine);
                _tenRevealCoroutine = null;
            }
            if (_tenResultModal != null) _tenResultModal.SetActive(false);
        }

        public void CloseAllModals()
        {
            if (_animCoroutine != null)
            {
                StopCoroutine(_animCoroutine);
                _animCoroutine = null;
            }
            CloseTenResultModal();
            if (_summonAnimLayer != null) _summonAnimLayer.SetActive(false);
            if (_singleRevealModal != null) _singleRevealModal.SetActive(false);
            if (_rateModal != null) _rateModal.SetActive(false);
            if (_historyModal != null) _historyModal.SetActive(false);
        }

        #endregion

        #region IGachaView 實作

        public void ShowGachaResult(IReadOnlyList<GachaResultEntry> results)
        {
            _lastPullResults = results;
        }

        public void ShowError(string message)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalizedRenderer(loc => Game.Core.Localization.UiFeedbackFormatter.Render(loc, message, false));
        }

        #endregion

        #region 輔助資訊與音效/台詞

        private string GetCharacterDisplayName(string charId)
        {
            return ProceduralUiKit.ResolveCharacterName(charId);
        }

        private string GetRoleDisplayTitle(string charId)
        {
            string role = GameServices.Core?.Master.Characters.GetOrNull(charId)?.Role ?? "unknown";
            return "loc:ui.role." + role;
        }

        private string GetCharacterDebutQuote(string charId)
        {
            return charId switch
            {
                "char01_claire" => "loc:text.ui.gacha.claire_quote",
                "char02_luna" => "loc:text.ui.gacha.debut_luna",
                "char03_scarlet" => "loc:text.ui.gacha.debut_scarlet",
                "char04_elysia" => "loc:text.ui.gacha.debut_elysia",
                "char05_rin" => "loc:text.ui.gacha.debut_rin",
                _ => "loc:text.ui.gacha.debut_default"
            };
        }

        private Color GetRarityColor(string rarity)
        {
            switch (rarity)
            {
                case "UR": return new Color(1f, 0.45f, 0.95f, 1f);     // 幻彩霓虹粉紫
                case "SSR": return new Color(1f, 0.85f, 0.2f, 1f);     // 炫金耀眼
                case "SR": return new Color(0.72f, 0.4f, 1f, 1f);      // 皇室紫
                case "R": return new Color(0.15f, 0.85f, 1f, 1f);      // 戰術青藍
                default: return Color.white;
            }
        }

        public void OnClickAddDebugGems()
        {
            if (!BuildProfile.DeveloperToolsEnabled) return;
            if (GameServices.Core?.Player != null)
            {
                GameServices.Core.Player.AddItem("gem", 1500);
                RefreshHeaderCurrencies();
                ShowToast("loc:ui.debug.add_gems");
            }
        }

        private void ShowLocalizedToast(string key, params object[] arguments)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalized(key, arguments);
        }

        public void ShowToast(string message)
        {
            if (_toastRoot == null || _toastText == null) return;
            _toastText.SetUiText(message);
            _toastRoot.SetActive(true);

            if (_toastCoroutine != null) StopCoroutine(_toastCoroutine);
            _toastCoroutine = StartCoroutine(CoShowToast());
        }

        private IEnumerator CoShowToast()
        {
            if (_toastCanvasGroup != null) _toastCanvasGroup.alpha = 1f;
            yield return new WaitForSeconds(2.5f);
            float elapsed = 0f;
            while (elapsed < 0.5f)
            {
                elapsed += Time.deltaTime;
                if (_toastCanvasGroup != null) _toastCanvasGroup.alpha = Mathf.Lerp(1f, 0f, elapsed / 0.5f);
                yield return null;
            }
            if (_toastRoot != null) _toastRoot.SetActive(false);
        }

        private static Sprite TryLoadBannerSprite(string bannerId)
        {
            if (string.IsNullOrEmpty(bannerId)) return null;
            var assets = GameServices.Assets;
            if (assets != null)
            {
                Sprite loaded = assets.LoadSprite("banner/" + bannerId);
                if (loaded != null && loaded != assets.Placeholder) return loaded;
            }
            return AssetService.ResolveStreamingSprite(
                $"gacha_banner_{bannerId}",
                new[] { $"Banners/{bannerId}.png" },
                new Vector2(0.5f, 0.5f),
                "[GachaView]");
        }

        private Sprite TryLoadCharacterSprite(string artKey)
        {
            if (string.IsNullOrEmpty(artKey)) return null;
            var candidates = new List<string>(4) { $"Portraits/{artKey}.png" };
            bool isBust = artKey.EndsWith("_bust", StringComparison.Ordinal);
            string baseId = isBust ? artKey.Substring(0, artKey.Length - "_bust".Length) : artKey;
            if (isBust)
            {
                candidates.Add($"Portraits/{baseId}_bust.png");
                candidates.Add($"Portraits/{baseId}.png");
            }
            else
            {
                candidates.Add($"Portraits/{baseId}_s1.png");
            }
            if (baseId.Contains("sakura") || baseId.Contains("18"))
            {
                candidates.Add(isBust ? "Portraits/char18_sakura_bust.png" : "Portraits/char18_sakura.png");
            }
            return AssetService.ResolveStreamingSprite(
                $"portrait_{artKey}",
                candidates,
                new Vector2(0.5f, 0.5f),
                "[GachaView]");
        }

        #endregion

        #region 程序化 UI 階層構建 (EnsureUIHierarchy)

        public void EnsureUIHierarchy()
        {
            if (_canvas != null && _backgroundImage != null) return;

            Font defaultFont = GetDefaultFont();
            if (defaultFont == null) defaultFont = Resources.GetBuiltinResource<Font>("Arial.ttf");

            // 1. Canvas & Scaler & Adapter
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 20;

            _canvasScaler = GetComponent<CanvasScaler>();
            if (_canvasScaler == null) _canvasScaler = gameObject.AddComponent<CanvasScaler>();
            _canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _canvasScaler.referenceResolution = new Vector2(1920, 1080);
            _canvasScaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }

            if (GetComponent<ResolutionAdapter>() == null)
            {
                gameObject.AddComponent<ResolutionAdapter>();
            }

            // 2. Background Panel + 全滿版星辰背景
            var bgGo = CreateUIObject("BackgroundPanel", transform);
            StretchFull(bgGo.GetComponent<RectTransform>());
            _backgroundImage = bgGo.AddComponent<Image>();
            Sprite gachaBg = AssetService.ResolveStreamingSprite("bg_lobby_night", new[] { "Backgrounds/lobby_night.png", "Backgrounds/lobby_default.png" }, new Vector2(0.5f, 0.5f), "[GachaView]");
            if (gachaBg != null)
            {
                _backgroundImage.sprite = gachaBg;
                _backgroundImage.preserveAspect = false;
                _backgroundImage.color = new Color(0.55f, 0.60f, 0.74f, 1f);
            }
            else
            {
                _backgroundImage.sprite = CreateGradientSprite(128, 128, new Color(0.06f, 0.09f, 0.16f, 1f), new Color(0.02f, 0.03f, 0.07f, 1f));
            }

            // 5. 全滿版主展示舞台 (CenterBannerShowcase — 打破外框束縛，一線遊戲全畫面角色展示)
            var centerGo = CreateUIObject("CenterBannerShowcase", transform);
            StretchFull(centerGo.GetComponent<RectTransform>());

            var bannerBgGo = CreateUIObject("BannerBackdrop", centerGo.transform);
            StretchFull(bannerBgGo.GetComponent<RectTransform>());
            _bannerBgImage = bannerBgGo.AddComponent<Image>();
            _bannerBgImage.color = new Color(1f, 1f, 1f, 0.24f);
            _bannerBgImage.preserveAspect = false;
            _bannerBgImage.raycastTarget = false;

            // 左側與底部電影漸層暗幕（讓排版文字與按鈕直接浮動於空間中，無笨重方框）
            UiComponents.AddHorizontalScrim(centerGo.transform, new Vector2(0f, 0f), new Vector2(0.68f, 1f),
                new Color(0.02f, 0.035f, 0.075f, 0.92f), new Color(0.02f, 0.035f, 0.075f, 0f), "LeftShowcaseScrim");
            UiComponents.AddVerticalScrim(centerGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.24f),
                new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.88f), "BottomShowcaseScrim");

            // 一線抽卡海報斜向建築彩帶與金線（全寬展開消除任何左側垂直接縫）
            var slashGo = CreateUIObject("BannerDiagonalSlash", centerGo.transform);
            ProceduralUiKit.ApplyStretch(slashGo.GetComponent<RectTransform>(), new Vector2(0.00f, 0.00f), new Vector2(1.00f, 1.00f));
            var slashImg = slashGo.AddComponent<Image>();
            slashImg.sprite = UiTheme.GetDiagonalBannerSlashSprite(
                new Color(0.14f, 0.22f, 0.42f, 0.22f),
                new Color(0.95f, 0.82f, 0.46f, 0.42f));
            slashImg.raycastTarget = false;

            // 旋轉香檳金星象法陣與柔焦聚光燈（位於右側巨幅立繪背後）
            UiComponents.AddHeroAstralBackdrop(centerGo.transform, new Vector2(0.73f, 0.48f), 640f,
                new Color(0.96f, 0.84f, 0.50f, 0.46f), new Color(0.30f, 0.62f, 1f, 0.30f));
            UiAmbientParticles.Attach(centerGo.transform,
                new Color(0.98f, 0.86f, 0.52f, 0.60f),
                new Color(0.42f, 0.82f, 1f, 0.50f), 16);

            // 細緻腳下星光光環
            var pedGo = CreateUIObject("PedestalHologram", centerGo.transform);
            ProceduralUiKit.ApplyStretch(pedGo.GetComponent<RectTransform>(), new Vector2(0.54f, 0.06f), new Vector2(0.92f, 0.16f));
            _pedestalHologram = pedGo.AddComponent<Image>();
            _pedestalHologram.sprite = UiTheme.GetRadialGlowSprite(new Color(0.95f, 0.82f, 0.48f, 0.38f));
            _pedestalHologram.raycastTarget = false;

            // 巨幅滿版特選角色立繪（貼齊上緣避免原圖頂邊懸空平切，呈現雜誌海報級張力）
            var portraitGo = CreateUIObject("FeaturedPortrait", centerGo.transform);
            ProceduralUiKit.ApplyStretch(portraitGo.GetComponent<RectTransform>(), new Vector2(0.46f, 0.02f), new Vector2(0.99f, 1.00f));
            _featuredPortraitImage = portraitGo.AddComponent<Image>();
            _featuredPortraitImage.preserveAspect = true;
            _featuredPortraitImage.raycastTarget = false;
            portraitGo.AddComponent<UiHeroBreather>();

            // Smooth floor fade over the heroine's lower body so she dissolves into the observatory instead of a hard crop.
            // Full-width so it never leaves a vertical seam against the left showcase scrim.
            UiComponents.AddVerticalScrim(centerGo.transform, new Vector2(0f, 0f), new Vector2(1f, 0.30f),
                new Color(0.02f, 0.03f, 0.07f, 0f), new Color(0.02f, 0.03f, 0.07f, 0.90f), "PortraitFootFade");

            // 特選角色編輯式浮動排版區（直接懸浮於左側漸層暗幕上）
            var infoBoxGo = CreateUIObject("FeaturedInfoPlate", centerGo.transform);
            ProceduralUiKit.ApplyStretch(infoBoxGo.GetComponent<RectTransform>(), new Vector2(0.195f, 0.27f), new Vector2(0.555f, 0.84f));

            // 稀有度圓弧金質膠囊
            var rPillGo = CreateUIObject("RarityPill", infoBoxGo.transform);
            ProceduralUiKit.ApplyStretch(rPillGo.GetComponent<RectTransform>(), new Vector2(0f, 0.84f), new Vector2(0.46f, 0.945f));
            UiComponents.StylePill(rPillGo.AddComponent<Image>(),
                new Color(0.14f, 0.16f, 0.26f, 0.90f),
                new Color(0.06f, 0.08f, 0.15f, 0.95f),
                UiTheme.GoldBright, 48, 260, 1.8f);

            var rTextGo = CreateUIObject("Rarity", infoBoxGo.transform);
            ProceduralUiKit.ApplyStretch(rTextGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.84f), new Vector2(0.44f, 0.945f));
            _featuredRarityText = rTextGo.AddComponent<Text>();
            _featuredRarityText.font = defaultFont;
            _featuredRarityText.fontSize = 21;
            _featuredRarityText.fontStyle = FontStyle.Bold;
            _featuredRarityText.alignment = TextAnchor.MiddleCenter;
            _featuredRarityText.color = UiTheme.ChampagneGold;
            _featuredRarityText.SetUiText("loc:ui.gacha.ssr");
            ProceduralUiKit.AddTextShadow(_featuredRarityText);

            // 超大張力角色名稱
            var nameTextGo = CreateUIObject("Name", infoBoxGo.transform);
            ProceduralUiKit.ApplyStretch(nameTextGo.GetComponent<RectTransform>(), new Vector2(0f, 0.60f), new Vector2(1f, 0.82f));
            _featuredNameText = nameTextGo.AddComponent<Text>();
            _featuredNameText.font = defaultFont;
            _featuredNameText.fontSize = 46;
            _featuredNameText.fontStyle = FontStyle.Bold;
            _featuredNameText.alignment = TextAnchor.MiddleLeft;
            _featuredNameText.color = UiTheme.IvoryText;
            _featuredNameText.SetUiText("loc:ui.gacha.elysia_name");
            ProceduralUiKit.AddTextShadow(_featuredNameText, 0.95f);

            UiComponents.AddDiamondDivider(infoBoxGo.transform, new Vector2(0f, 0.56f), new Vector2(0.88f, 0.595f), UiTheme.ChampagneGold, "Divider");

            // 稱號副標
            var titleTextGo = CreateUIObject("Title", infoBoxGo.transform);
            ProceduralUiKit.ApplyStretch(titleTextGo.GetComponent<RectTransform>(), new Vector2(0f, 0.42f), new Vector2(1f, 0.56f));
            _featuredTitleText = titleTextGo.AddComponent<Text>();
            _featuredTitleText.font = defaultFont;
            _featuredTitleText.fontSize = 21;
            _featuredTitleText.fontStyle = FontStyle.Bold;
            _featuredTitleText.alignment = TextAnchor.MiddleLeft;
            _featuredTitleText.color = UiTheme.TacticalCyan;
            _featuredTitleText.SetUiText("loc:ui.gacha.elysia_title");
            ProceduralUiKit.AddTextShadow(_featuredTitleText);

            // 開放式無方框大招簡介（純淨懸浮於左側漸層暗幕上，徹底消除方框色帶）
            var skillCardGo = CreateUIObject("SkillCard", infoBoxGo.transform);
            ProceduralUiKit.ApplyStretch(skillCardGo.GetComponent<RectTransform>(), new Vector2(0f, 0.16f), new Vector2(0.95f, 0.38f));

            var skillTextGo = CreateUIObject("Skill", skillCardGo.transform);
            ProceduralUiKit.ApplyStretch(skillTextGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 4f, 6f, 12f, 6f);
            _featuredSkillText = skillTextGo.AddComponent<Text>();
            _featuredSkillText.font = defaultFont;
            _featuredSkillText.fontSize = 19;
            _featuredSkillText.lineSpacing = 1.38f;
            _featuredSkillText.alignment = TextAnchor.MiddleLeft;
            _featuredSkillText.color = UiTheme.IvoryText;
            _featuredSkillText.SetUiText("loc:text.ui.gacha.elysia_skill");
            ProceduralUiKit.AddTextShadow(_featuredSkillText, 0.95f);

            // 6. 無框開放式保底圓弧進度區（移除厚重方盒，改採流金圓弧進度膠囊直接懸浮）
            var pityBoxGo = CreateUIObject("PityGaugeBox", centerGo.transform);
            ProceduralUiKit.ApplyStretch(pityBoxGo.GetComponent<RectTransform>(), new Vector2(0.195f, 0.175f), new Vector2(0.537f, 0.300f));

            var pTxtGo = CreateUIObject("PityText", pityBoxGo.transform);
            ProceduralUiKit.ApplyStretch(pTxtGo.GetComponent<RectTransform>(), new Vector2(0f, 0.62f), new Vector2(1f, 0.94f), 12f, 0f, 12f, 0f);
            _pityProgressText = pTxtGo.AddComponent<Text>();
            _pityProgressText.font = defaultFont;
            _pityProgressText.fontSize = 16;
            _pityProgressText.fontStyle = FontStyle.Bold;
            _pityProgressText.alignment = TextAnchor.MiddleLeft;
            _pityProgressText.color = UiTheme.GoldBright;
            _pityProgressText.SetUiText("");
            ProceduralUiKit.AddTextShadow(_pityProgressText);

            var pBgGo = CreateUIObject("PityBarBg", pityBoxGo.transform);
            ProceduralUiKit.ApplyStretch(pBgGo.GetComponent<RectTransform>(), new Vector2(0f, 0.42f), new Vector2(1f, 0.55f), 12f, 0f, 12f, 0f);
            var pBgImg = pBgGo.AddComponent<Image>();
            UiComponents.StylePill(pBgImg,
                new Color(0.05f, 0.09f, 0.18f, 0.90f),
                new Color(0.03f, 0.05f, 0.11f, 0.95f),
                UiTheme.GoldHairline, 16, 360, 1.3f);

            var pFillGo = CreateUIObject("PityBarFill", pBgGo.transform);
            ProceduralUiKit.ApplyStretch(pFillGo.GetComponent<RectTransform>(), new Vector2(0f, 0.08f), new Vector2(0.24f, 0.92f), 2f, 0f, 2f, 0f);
            _pityProgressBarFill = pFillGo.AddComponent<Image>();
            UiComponents.StylePill(_pityProgressBarFill,
                UiTheme.GoldBright, UiTheme.ChampagneGold, new Color(1f, 0.98f, 0.84f, 0.72f), 14, 180, 0.8f);

            var pNoticeGo = CreateUIObject("PityNotice", pityBoxGo.transform);
            ProceduralUiKit.ApplyStretch(pNoticeGo.GetComponent<RectTransform>(), new Vector2(0f, 0.05f), new Vector2(1f, 0.36f), 12f, 0f, 12f, 0f);
            _pityNoticeText = pNoticeGo.AddComponent<Text>();
            _pityNoticeText.font = defaultFont;
            _pityNoticeText.fontSize = 13;
            _pityNoticeText.alignment = TextAnchor.MiddleLeft;
            _pityNoticeText.color = UiTheme.SlateSubtext;
            _pityNoticeText.SetUiText("loc:text.ui.gacha.guarantee_notice");
            ProceduralUiKit.AddTextShadow(_pityNoticeText, 0.85f);

            // 3. Top Header Bar (無邊界大氣霧化頂部列)
            var headerGo = CreateUIObject("TopHeaderBar", transform);
            var headerRt = headerGo.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = Vector2.zero;
            headerRt.sizeDelta = new Vector2(0, 82);
            UiComponents.StyleTopNavBar(headerGo);

            // 左上圓弧返回膠囊
            var backBtnGo = CreateTacticalButton("BtnBack", headerGo.transform, "loc:ui.action.back", new Vector2(28, 0), new Vector2(148, 44), Color.white, Color.white, defaultFont);
            var backRt = backBtnGo.GetComponent<RectTransform>();
            backRt.anchorMin = new Vector2(0f, 0.5f);
            backRt.anchorMax = new Vector2(0f, 0.5f);
            backRt.pivot = new Vector2(0f, 0.5f);
            backRt.anchoredPosition = new Vector2(28, 0);
            _btnBack = backBtnGo.GetComponent<Button>();
            UiComponents.StylePillButton(_btnBack,
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f), 44, 160, 1.8f);
            _btnBack.onClick.AddListener(Close);

            // 標題與副標
            var titleBoxGo = CreateUIObject("TitleBox", headerGo.transform);
            var titleBoxRt = titleBoxGo.GetComponent<RectTransform>();
            titleBoxRt.anchorMin = new Vector2(0f, 0.5f);
            titleBoxRt.anchorMax = new Vector2(0f, 0.5f);
            titleBoxRt.pivot = new Vector2(0f, 0.5f);
            titleBoxRt.anchoredPosition = new Vector2(192, 0);
            titleBoxRt.sizeDelta = new Vector2(520, 68);

            var titleGo = CreateUIObject("Title", titleBoxGo.transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0f, 0.44f), new Vector2(1f, 1f));
            _titleText = titleGo.AddComponent<Text>();
            _titleText.font = defaultFont;
            _titleText.fontSize = 26;
            _titleText.fontStyle = FontStyle.Bold;
            _titleText.alignment = TextAnchor.MiddleLeft;
            _titleText.color = UiTheme.GoldBright;
            _titleText.SetUiText("loc:ui.gacha.title");
            ProceduralUiKit.AddTextShadow(_titleText);

            var subGo = CreateUIObject("SubTitle", titleBoxGo.transform);
            ProceduralUiKit.ApplyStretch(subGo.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0.46f));
            _subTitleText = subGo.AddComponent<Text>();
            _subTitleText.font = defaultFont;
            _subTitleText.fontSize = 14;
            _subTitleText.alignment = TextAnchor.MiddleLeft;
            _subTitleText.color = UiTheme.SlateSubtext;
            _subTitleText.SetUiText("loc:text.ui.gacha.standard");

            // 右側功能刃與貨幣晶片
            var histBtnGo = CreateTacticalHeaderButton("BtnHistory", headerGo.transform, "loc:ui.gacha.history_title", new Vector2(-28, 0), Color.white, Color.white, defaultFont);
            _btnHistory = histBtnGo.GetComponent<Button>();
            UiComponents.StyleBlade(_btnHistory, UiTheme.BladeStyle.ObsidianGlass, 10);
            _btnHistory.onClick.AddListener(OpenHistoryModal);

            var rateBtnGo = CreateTacticalHeaderButton("BtnRates", headerGo.transform, "loc:ui.gacha.rates_title", new Vector2(-176, 0), Color.white, Color.white, defaultFont);
            _btnRates = rateBtnGo.GetComponent<Button>();
            UiComponents.StyleBlade(_btnRates, UiTheme.BladeStyle.ObsidianGlass, 10);
            _btnRates.onClick.AddListener(OpenRateModal);

            _gemText = CreateResourcePill(headerGo.transform, "GemLabel", new Vector2(-328, 0), "3,450", "icon_gem", UiTheme.TacticalCyan, UiTheme.CyanHairline, defaultFont);
            _goldText = CreateResourcePill(headerGo.transform, "GoldLabel", new Vector2(-524, 0), "128,500", "icon_gold", UiTheme.GoldBright, UiTheme.GoldHairline, defaultFont);

            if (BuildProfile.DeveloperToolsEnabled)
            {
                var addGemGo = CreateTacticalButton("BtnAddGemsDebug", headerGo.transform, "loc:ui.debug.add_gems_button", new Vector2(-722, 0), new Vector2(150, 40), Color.white, Color.white, defaultFont);
                var addRt = addGemGo.GetComponent<RectTransform>();
                addRt.anchorMin = new Vector2(1f, 0.5f);
                addRt.anchorMax = new Vector2(1f, 0.5f);
                addRt.pivot = new Vector2(1f, 0.5f);
                addRt.anchoredPosition = new Vector2(-722, 0);
                _btnAddGemsDebug = addGemGo.GetComponent<Button>();
                UiComponents.StylePillButton(_btnAddGemsDebug,
                    new Color(0.10f, 0.17f, 0.28f, 0.88f),
                    new Color(0.05f, 0.09f, 0.18f, 0.94f),
                    new Color(0.32f, 0.92f, 0.62f, 0.72f), 40, 150, 1.7f);
                _btnAddGemsDebug.onClick.AddListener(OnClickAddDebugGems);
            }

            // 4. 卡池切換標籤 (左側帶角色胸像縮圖之商業抽卡分頁軌道)
            var tabsGo = CreateUIObject("BannerTabsBar", transform);
            ProceduralUiKit.ApplyStretch(tabsGo.GetComponent<RectTransform>(), new Vector2(0.015f, 0.15f), new Vector2(0.184f, 0.87f));
            var tabsLayout = tabsGo.AddComponent<VerticalLayoutGroup>();
            tabsLayout.padding = new RectOffset(4, 4, 8, 8);
            tabsLayout.spacing = 14;
            tabsLayout.childControlWidth = true;
            tabsLayout.childControlHeight = false;
            tabsLayout.childForceExpandWidth = true;
            tabsLayout.childForceExpandHeight = false;
            _bannerTabsRoot = tabsGo.transform;

            var btnTab1 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_std", "loc:ui.gacha.tab_standard", "loc:ui.gacha.standard_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_std"), "char04_elysia");
            _bannerTabButtons.Add(btnTab1);
            var btnTab2 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_ur", "loc:ui.gacha.tab_ur", "loc:ui.gacha.ur_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_ur"), "char06_seraphina");
            _bannerTabButtons.Add(btnTab2);
            var btnTab3 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_sakura_up", "loc:ui.gacha.tab_sakura", "loc:ui.gacha.sakura_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_sakura_up"), "char18_sakura");
            _bannerTabButtons.Add(btnTab3);
            var btnTab4 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_vanguard_up", "loc:gacha/banner_vanguard_up.name", "loc:ui.gacha.vanguard_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_vanguard_up"), "char11_freya");
            _bannerTabButtons.Add(btnTab4);
            var btnTab5 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_mystic_up", "loc:gacha/banner_mystic_up.name", "loc:ui.gacha.mystic_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_mystic_up"), "char28_beatrice_queen");
            _bannerTabButtons.Add(btnTab5);
            var btnTab6 = CreateBannerTabButton(tabsGo.transform, "Tab_banner_celestial_up", "loc:gacha/banner_celestial_up.name", "loc:ui.gacha.celestial_sub", Vector2.zero, defaultFont, () => SwitchBanner("banner_celestial_up"), "char50_aurora_goddess");
            _bannerTabButtons.Add(btnTab6);

            // 7. 底部招募按鈕區 (BottomRecruitPanel)
            var recruitGo = CreateUIObject("BottomRecruitPanel", transform);
            ProceduralUiKit.ApplyStretch(recruitGo.GetComponent<RectTransform>(), new Vector2(0.195f, 0.025f), new Vector2(0.972f, 0.132f));

            // 左側略過動畫勾選框
            var skipGo = CreateUIObject("ToggleSkipAnim", recruitGo.transform);
            var skipRt = skipGo.GetComponent<RectTransform>();
            skipRt.anchorMin = new Vector2(0f, 0.5f);
            skipRt.anchorMax = new Vector2(0f, 0.5f);
            skipRt.pivot = new Vector2(0f, 0.5f);
            skipRt.anchoredPosition = new Vector2(4, 0);
            skipRt.sizeDelta = new Vector2(260, 44);
            _skipAnimToggle = skipGo.AddComponent<Toggle>();

            var skipBgGo = CreateUIObject("Bg", skipGo.transform);
            var skipBgRt = skipBgGo.GetComponent<RectTransform>();
            skipBgRt.anchorMin = new Vector2(0f, 0.5f);
            skipBgRt.anchorMax = new Vector2(0f, 0.5f);
            skipBgRt.pivot = new Vector2(0f, 0.5f);
            skipBgRt.anchoredPosition = new Vector2(0, 0);
            skipBgRt.sizeDelta = new Vector2(24, 24);
            var skipBgImg = skipBgGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(skipBgImg,
                new Color(0.12f, 0.17f, 0.28f, 0.94f),
                new Color(0.05f, 0.08f, 0.16f, 0.98f),
                UiTheme.GoldHairline, Color.clear, 64);
            _skipAnimToggle.targetGraphic = skipBgImg;

            var checkGo = CreateUIObject("Check", skipBgGo.transform);
            StretchFull(checkGo.GetComponent<RectTransform>(), 5);
            var chkImg = checkGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(chkImg,
                new Color(1f, 0.92f, 0.54f, 1f),
                new Color(0.86f, 0.54f, 0.10f, 1f),
                Color.white, Color.clear, 48);
            _skipAnimToggle.graphic = chkImg;
            _skipAnimToggle.isOn = false;

            var skipTxtGo = CreateUIObject("Label", skipGo.transform);
            ProceduralUiKit.ApplyStretch(skipTxtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 36f, 0f, 0f, 0f);
            var sTxt = skipTxtGo.AddComponent<Text>();
            sTxt.font = defaultFont;
            sTxt.fontSize = 18;
            sTxt.alignment = TextAnchor.MiddleLeft;
            sTxt.color = UiTheme.IvoryText;
            sTxt.SetUiText("loc:ui.gacha.skip_animation");
            ProceduralUiKit.AddTextShadow(sTxt);

            // 單抽按鈕 (雕塑圓弧藍寶石玻璃膠囊)
            var singleBtnGo = CreateUIObject("BtnPullSingle", recruitGo.transform);
            var singleRt = singleBtnGo.GetComponent<RectTransform>();
            singleRt.anchorMin = new Vector2(1f, 0.5f);
            singleRt.anchorMax = new Vector2(1f, 0.5f);
            singleRt.pivot = new Vector2(1f, 0.5f);
            singleRt.anchoredPosition = new Vector2(-364, 0);
            singleRt.sizeDelta = new Vector2(304, 82);
            singleBtnGo.AddComponent<Image>();
            _btnPullSingle = singleBtnGo.AddComponent<Button>();
            UiComponents.StylePillButton(_btnPullSingle,
                new Color(0.14f, 0.24f, 0.42f, 0.92f),
                new Color(0.06f, 0.11f, 0.22f, 0.96f),
                new Color(0.45f, 0.88f, 1f, 0.84f), 82, 304, 2.0f);
            _btnPullSingle.onClick.AddListener(OnClickPullSingle);

            var sTxt1Go = CreateUIObject("MainTxt", singleBtnGo.transform);
            ProceduralUiKit.ApplyStretch(sTxt1Go.GetComponent<RectTransform>(), new Vector2(0f, 0.46f), new Vector2(1f, 0.94f), 26f, 0f, 26f, 0f);
            var st1 = sTxt1Go.AddComponent<Text>();
            st1.font = defaultFont;
            st1.fontSize = 22;
            st1.fontStyle = FontStyle.Bold;
            st1.alignment = TextAnchor.MiddleCenter;
            st1.color = UiTheme.IvoryText;
            st1.SetUiText("loc:ui.gacha.single");
            ProceduralUiKit.AddTextShadow(st1);

            Sprite pullGemSp = LobbyView.TryLoadIconSprite("icon_gem");
            if (pullGemSp != null)
            {
                var sgGo = CreateUIObject("GemIcon", singleBtnGo.transform);
                var sgRt = sgGo.GetComponent<RectTransform>();
                sgRt.anchorMin = new Vector2(0f, 0.28f);
                sgRt.anchorMax = new Vector2(0f, 0.28f);
                sgRt.pivot = new Vector2(0f, 0.5f);
                sgRt.anchoredPosition = new Vector2(54, 0);
                sgRt.sizeDelta = new Vector2(22, 22);
                var sgImg = sgGo.AddComponent<Image>();
                sgImg.sprite = pullGemSp;
                sgImg.preserveAspect = true;
                sgImg.raycastTarget = false;
            }

            var sTxt2Go = CreateUIObject("CostTxt", singleBtnGo.transform);
            ProceduralUiKit.ApplyStretch(sTxt2Go.GetComponent<RectTransform>(), new Vector2(0f, 0.08f), new Vector2(1f, 0.48f), 32f, 0f, 22f, 0f);
            _pullSingleCostText = sTxt2Go.AddComponent<Text>();
            _pullSingleCostText.font = defaultFont;
            _pullSingleCostText.fontSize = 17;
            _pullSingleCostText.fontStyle = FontStyle.Bold;
            _pullSingleCostText.alignment = TextAnchor.MiddleCenter;
            _pullSingleCostText.color = UiTheme.TacticalCyan;
            _pullSingleCostText.SetUiText("");

            // 十連抽按鈕 (最右側尊榮帝金圓弧流光膠囊＋外圍暖金光暈)
            var tenGlowGo = CreateUIObject("TenPullBloom", recruitGo.transform);
            var tenGlowRt = tenGlowGo.GetComponent<RectTransform>();
            tenGlowRt.anchorMin = tenGlowRt.anchorMax = new Vector2(1f, 0.5f);
            tenGlowRt.pivot = new Vector2(1f, 0.5f);
            tenGlowRt.anchoredPosition = new Vector2(22, 0);
            tenGlowRt.sizeDelta = new Vector2(396, 134);
            var tenGlowImg = tenGlowGo.AddComponent<Image>();
            tenGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.82f, 0.34f, 0.46f));
            tenGlowImg.raycastTarget = false;

            var tenBtnGo = CreateUIObject("BtnPullTen", recruitGo.transform);
            var tenRt = tenBtnGo.GetComponent<RectTransform>();
            tenRt.anchorMin = new Vector2(1f, 0.5f);
            tenRt.anchorMax = new Vector2(1f, 0.5f);
            tenRt.pivot = new Vector2(1f, 0.5f);
            tenRt.anchoredPosition = new Vector2(0, 0);
            tenRt.sizeDelta = new Vector2(344, 82);
            tenBtnGo.AddComponent<Image>();
            _btnPullTen = tenBtnGo.AddComponent<Button>();
            UiComponents.StylePillButton(_btnPullTen,
                new Color(1f, 0.90f, 0.48f, 1f),
                new Color(0.84f, 0.48f, 0.08f, 1f),
                new Color(1f, 0.98f, 0.84f, 1f), 82, 344, 2.2f);
            _btnPullTen.onClick.AddListener(OnClickPullTen);

            var tTxt1Go = CreateUIObject("MainTxt", tenBtnGo.transform);
            ProceduralUiKit.ApplyStretch(tTxt1Go.GetComponent<RectTransform>(), new Vector2(0f, 0.46f), new Vector2(1f, 0.94f), 26f, 0f, 26f, 0f);
            var tt1 = tTxt1Go.AddComponent<Text>();
            tt1.font = defaultFont;
            tt1.fontSize = 24;
            tt1.fontStyle = FontStyle.Bold;
            tt1.alignment = TextAnchor.MiddleCenter;
            tt1.color = new Color(0.14f, 0.06f, 0.01f, 1f);
            tt1.SetUiText("loc:ui.gacha.ten");

            if (pullGemSp != null)
            {
                var tgGo = CreateUIObject("GemIcon", tenBtnGo.transform);
                var tgRt = tgGo.GetComponent<RectTransform>();
                tgRt.anchorMin = new Vector2(0f, 0.28f);
                tgRt.anchorMax = new Vector2(0f, 0.28f);
                tgRt.pivot = new Vector2(0f, 0.5f);
                tgRt.anchoredPosition = new Vector2(44, 0);
                tgRt.sizeDelta = new Vector2(22, 22);
                var tgImg = tgGo.AddComponent<Image>();
                tgImg.sprite = pullGemSp;
                tgImg.preserveAspect = true;
                tgImg.raycastTarget = false;
            }

            var tTxt2Go = CreateUIObject("CostTxt", tenBtnGo.transform);
            ProceduralUiKit.ApplyStretch(tTxt2Go.GetComponent<RectTransform>(), new Vector2(0f, 0.08f), new Vector2(1f, 0.48f), 32f, 0f, 22f, 0f);
            _pullTenCostText = tTxt2Go.AddComponent<Text>();
            _pullTenCostText.font = defaultFont;
            _pullTenCostText.fontSize = 17;
            _pullTenCostText.fontStyle = FontStyle.Bold;
            _pullTenCostText.alignment = TextAnchor.MiddleCenter;
            _pullTenCostText.color = new Color(0.24f, 0.10f, 0.01f, 1f);
            _pullTenCostText.SetUiText("");

            // 8. 召喚矩陣光效演出層 (SummonAnimLayer — 星象法陣＋聖光柱＋稀有度升階＋全螢幕白化)
            var animGo = CreateUIObject("SummonAnimLayer", transform);
            StretchFull(animGo.GetComponent<RectTransform>());
            var animBg = animGo.AddComponent<Image>();
            animBg.color = new Color(0.015f, 0.025f, 0.065f, 0.98f);
            _summonAnimLayer = animGo;

            var beamGo = CreateUIObject("SummonBeam", animGo.transform);
            var beamRt = beamGo.GetComponent<RectTransform>();
            beamRt.anchorMin = new Vector2(0.5f, 0f);
            beamRt.anchorMax = new Vector2(0.5f, 1f);
            beamRt.pivot = new Vector2(0.5f, 0.5f);
            beamRt.sizeDelta = new Vector2(180f, 0f);
            beamRt.anchoredPosition = Vector2.zero;
            _summonBeamImage = beamGo.AddComponent<Image>();
            _summonBeamImage.sprite = UiTheme.GetRadialGlowSprite(Color.white);
            _summonBeamImage.raycastTarget = false;

            var flareGo = CreateUIObject("Flare", animGo.transform);
            var flareRt = flareGo.GetComponent<RectTransform>();
            flareRt.anchorMin = new Vector2(0.5f, 0.5f);
            flareRt.anchorMax = new Vector2(0.5f, 0.5f);
            flareRt.sizeDelta = new Vector2(720, 720);
            _summonFlareImage = flareGo.AddComponent<Image>();
            _summonFlareImage.sprite = UiTheme.GetRadialGlowSprite(Color.white);
            _summonFlareImage.raycastTarget = false;

            var matrixGo = CreateUIObject("Matrix", animGo.transform);
            var matRt = matrixGo.GetComponent<RectTransform>();
            matRt.anchorMin = new Vector2(0.5f, 0.5f);
            matRt.anchorMax = new Vector2(0.5f, 0.5f);
            matRt.sizeDelta = new Vector2(560, 560);
            _summonMatrixImage = matrixGo.AddComponent<Image>();
            _summonMatrixImage.sprite = UiTheme.GetAstralSigilSprite(Color.white, new Color(0.85f, 0.92f, 1f, 0.45f));
            _summonMatrixImage.raycastTarget = false;

            var aTxtGo = CreateUIObject("StatusText", animGo.transform);
            var aTxtRt = aTxtGo.GetComponent<RectTransform>();
            aTxtRt.anchorMin = new Vector2(0.5f, 0.14f);
            aTxtRt.anchorMax = new Vector2(0.5f, 0.14f);
            aTxtRt.sizeDelta = new Vector2(680, 44);
            _summonStatusText = aTxtGo.AddComponent<Text>();
            _summonStatusText.font = defaultFont;
            _summonStatusText.fontSize = 24;
            _summonStatusText.fontStyle = FontStyle.Bold;
            _summonStatusText.alignment = TextAnchor.MiddleCenter;
            _summonStatusText.color = UiTheme.GoldBright;
            _summonStatusText.SetUiText("loc:text.ui.gacha.charging");
            ProceduralUiKit.AddTextShadow(_summonStatusText, 0.95f);

            var whiteGo = CreateUIObject("WhiteoutFlash", animGo.transform);
            StretchFull(whiteGo.GetComponent<RectTransform>());
            _summonWhiteoutImage = whiteGo.AddComponent<Image>();
            _summonWhiteoutImage.color = new Color(1f, 0.98f, 0.92f, 0f);
            _summonWhiteoutImage.raycastTarget = false;

            var skipBtnGo = CreateTacticalButton("BtnSkipAnim", animGo.transform, "loc:ui.gacha.skip_summon", new Vector2(-40, -40), new Vector2(140, 44), Color.white, Color.white, defaultFont);
            var skRt = skipBtnGo.GetComponent<RectTransform>();
            skRt.anchorMin = new Vector2(1f, 1f);
            skRt.anchorMax = new Vector2(1f, 1f);
            skRt.pivot = new Vector2(1f, 1f);
            _btnSkipAnim = skipBtnGo.GetComponent<Button>();
            UiComponents.StyleBlade(_btnSkipAnim, UiTheme.BladeStyle.ObsidianGlass, 10);
            _btnSkipAnim.onClick.AddListener(SkipSummonAnimation);

            _summonAnimLayer.SetActive(false);

            // 9. 單抽登場揭曉彈窗 (SingleRevealModal)
            var singleRevGo = CreateUIObject("SingleRevealModal", transform);
            StretchFull(singleRevGo.GetComponent<RectTransform>());
            var srBg = singleRevGo.AddComponent<Image>();
            srBg.color = new Color(0.03f, 0.05f, 0.10f, 0.98f);
            _singleRevealModal = singleRevGo;

            _revealClickAnywhereButton = singleRevGo.AddComponent<Button>();
            _revealClickAnywhereButton.onClick.AddListener(() => _singleRevealModal.SetActive(false));

            var sPortGo = CreateUIObject("Portrait", singleRevGo.transform);
            var spRt = sPortGo.GetComponent<RectTransform>();
            spRt.anchorMin = new Vector2(0.5f, 0.52f);
            spRt.anchorMax = new Vector2(0.5f, 0.52f);
            spRt.sizeDelta = new Vector2(600, 750);
            _revealPortraitImage = sPortGo.AddComponent<Image>();
            _revealPortraitImage.preserveAspect = true;
            sPortGo.AddComponent<UiHeroBreather>();

            var rBadgeBoxGo = CreateUIObject("RarityBadge", singleRevGo.transform);
            var rBadgeBoxRt = rBadgeBoxGo.GetComponent<RectTransform>();
            rBadgeBoxRt.anchorMin = new Vector2(0.5f, 0.88f);
            rBadgeBoxRt.anchorMax = new Vector2(0.5f, 0.88f);
            rBadgeBoxRt.sizeDelta = new Vector2(400, 50);
            _revealRarityBadge = rBadgeBoxGo.AddComponent<Text>();
            _revealRarityBadge.font = defaultFont;
            _revealRarityBadge.fontSize = 36;
            _revealRarityBadge.fontStyle = FontStyle.Bold;
            _revealRarityBadge.alignment = TextAnchor.MiddleCenter;
            _revealRarityBadge.color = new Color(1f, 0.85f, 0.2f, 1f);
            _revealRarityBadge.SetUiText("loc:ui.gacha.ssr");

            var rNameBoxGo = CreateUIObject("CharacterName", singleRevGo.transform);
            var rNameBoxRt = rNameBoxGo.GetComponent<RectTransform>();
            rNameBoxRt.anchorMin = new Vector2(0.5f, 0.82f);
            rNameBoxRt.anchorMax = new Vector2(0.5f, 0.82f);
            rNameBoxRt.sizeDelta = new Vector2(600, 42);
            _revealCharacterName = rNameBoxGo.AddComponent<Text>();
            _revealCharacterName.font = defaultFont;
            _revealCharacterName.fontSize = 32;
            _revealCharacterName.fontStyle = FontStyle.Bold;
            _revealCharacterName.alignment = TextAnchor.MiddleCenter;
            _revealCharacterName.color = Color.white;
            _revealCharacterName.SetUiText("");

            var rRoleBoxGo = CreateUIObject("RoleTag", singleRevGo.transform);
            var rRoleBoxRt = rRoleBoxGo.GetComponent<RectTransform>();
            rRoleBoxRt.anchorMin = new Vector2(0.5f, 0.77f);
            rRoleBoxRt.anchorMax = new Vector2(0.5f, 0.77f);
            rRoleBoxRt.sizeDelta = new Vector2(600, 30);
            _revealRoleTag = rRoleBoxGo.AddComponent<Text>();
            _revealRoleTag.font = defaultFont;
            _revealRoleTag.fontSize = 18;
            _revealRoleTag.alignment = TextAnchor.MiddleCenter;
            _revealRoleTag.color = new Color(0.2f, 0.85f, 1f, 1f);
            _revealRoleTag.SetUiText("loc:ui.gacha.elysia_role");

            var rQuoteBoxGo = CreateUIObject("QuoteBox", singleRevGo.transform);
            var rQuoteBoxRt = rQuoteBoxGo.GetComponent<RectTransform>();
            rQuoteBoxRt.anchorMin = new Vector2(0.5f, 0.16f);
            rQuoteBoxRt.anchorMax = new Vector2(0.5f, 0.16f);
            rQuoteBoxRt.sizeDelta = new Vector2(850, 70);
            var qBg = rQuoteBoxGo.AddComponent<Image>();
            qBg.sprite = CreateGradientSprite(850, 70, new Color(0.06f, 0.09f, 0.16f, 0.95f), new Color(0.03f, 0.05f, 0.10f, 0.95f), new Color(0.2f, 0.85f, 1f, 0.6f), 2, 8);

            var qTxtGo = CreateUIObject("QuoteText", rQuoteBoxGo.transform);
            StretchFull(qTxtGo.GetComponent<RectTransform>(), 10);
            _revealQuoteText = qTxtGo.AddComponent<Text>();
            _revealQuoteText.font = defaultFont;
            _revealQuoteText.fontSize = 18;
            _revealQuoteText.fontStyle = FontStyle.Bold;
            _revealQuoteText.alignment = TextAnchor.MiddleCenter;
            _revealQuoteText.color = new Color(1f, 0.95f, 0.8f, 1f);
            _revealQuoteText.SetUiText("loc:text.ui.gacha.debut_elysia");

            // NEW 標籤
            var newBadgeGo = CreateUIObject("NewBadge", singleRevGo.transform);
            var nbRt = newBadgeGo.GetComponent<RectTransform>();
            nbRt.anchorMin = new Vector2(0.78f, 0.78f);
            nbRt.anchorMax = new Vector2(0.78f, 0.78f);
            nbRt.sizeDelta = new Vector2(184, 42);
            var nbImg = newBadgeGo.AddComponent<Image>();
            nbImg.sprite = CreatePillSprite(184, 42, new Color(1f, 0.25f, 0.25f, 0.95f), new Color(1f, 0.7f, 0.3f, 1f));
            var nbTxtGo = CreateUIObject("Txt", newBadgeGo.transform);
            StretchFull(nbTxtGo.GetComponent<RectTransform>());
            var nbTxt = nbTxtGo.AddComponent<Text>();
            nbTxt.font = defaultFont;
            nbTxt.fontSize = 16;
            nbTxt.fontStyle = FontStyle.Bold;
            nbTxt.alignment = TextAnchor.MiddleCenter;
            nbTxt.color = Color.white;
            nbTxt.SetUiText("loc:ui.gacha.new");
            _revealNewBadgeText = nbTxt;
            _revealNewBadge = newBadgeGo;

            // 重複標籤
            var dupBadgeGo = CreateUIObject("DuplicateBadge", singleRevGo.transform);
            var dbRt = dupBadgeGo.GetComponent<RectTransform>();
            dbRt.anchorMin = new Vector2(0.78f, 0.78f);
            dbRt.anchorMax = new Vector2(0.78f, 0.78f);
            dbRt.sizeDelta = new Vector2(180, 42);
            var dbImg = dupBadgeGo.AddComponent<Image>();
            dbImg.sprite = CreatePillSprite(180, 42, new Color(0.12f, 0.18f, 0.28f, 0.95f), new Color(0.2f, 0.85f, 1f, 0.9f));
            var dbTxtGo = CreateUIObject("Txt", dupBadgeGo.transform);
            StretchFull(dbTxtGo.GetComponent<RectTransform>());
            var dbTxt = dbTxtGo.AddComponent<Text>();
            dbTxt.font = defaultFont;
            dbTxt.fontSize = 15;
            dbTxt.fontStyle = FontStyle.Bold;
            dbTxt.alignment = TextAnchor.MiddleCenter;
            dbTxt.color = new Color(0.2f, 0.9f, 1f, 1f);
            dbTxt.SetUiText("loc:ui.gacha.duplicate");
            _revealDuplicateBadge = dupBadgeGo;

            var tipGo = CreateUIObject("ContinueTip", singleRevGo.transform);
            var tipRt = tipGo.GetComponent<RectTransform>();
            tipRt.anchorMin = new Vector2(0.5f, 0.05f);
            tipRt.anchorMax = new Vector2(0.5f, 0.05f);
            tipRt.sizeDelta = new Vector2(400, 30);
            var tipTxt = tipGo.AddComponent<Text>();
            tipTxt.font = defaultFont;
            tipTxt.fontSize = 16;
            tipTxt.alignment = TextAnchor.MiddleCenter;
            tipTxt.color = UiTheme.GoldBright;
            tipTxt.SetUiText("loc:text.ui.gacha.continue");
            tipGo.AddComponent<UiPulseGlow>();

            _singleRevealModal.SetActive(false);

            // 10. 十連抽戰術卡牌結算彈窗 (TenResultModal)
            var tenResGo = CreateUIObject("TenResultModal", transform);
            StretchFull(tenResGo.GetComponent<RectTransform>());
            var trBg = tenResGo.AddComponent<Image>();
            trBg.color = new Color(0.04f, 0.06f, 0.12f, 0.98f);
            _tenResultModal = tenResGo;

            var trTitleGo = CreateUIObject("ResultTitle", tenResGo.transform);
            var trTitleRt = trTitleGo.GetComponent<RectTransform>();
            trTitleRt.anchorMin = new Vector2(0.5f, 0.92f);
            trTitleRt.anchorMax = new Vector2(0.5f, 0.92f);
            trTitleRt.sizeDelta = new Vector2(600, 40);
            var trTitleTxt = trTitleGo.AddComponent<Text>();
            trTitleTxt.font = defaultFont;
            trTitleTxt.fontSize = 28;
            trTitleTxt.fontStyle = FontStyle.Bold;
            trTitleTxt.alignment = TextAnchor.MiddleCenter;
            trTitleTxt.color = new Color(1f, 0.92f, 0.7f, 1f);
            trTitleTxt.SetUiText("loc:ui.gacha.report");

            // 卡牌放置網格根節點 (Grid)
            var gridGo = CreateUIObject("GridRoot", tenResGo.transform);
            var gridRt = gridGo.GetComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0.5f, 0.52f);
            gridRt.anchorMax = new Vector2(0.5f, 0.52f);
            gridRt.sizeDelta = new Vector2(920, 500);

            var glg = gridGo.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(165, 230);
            glg.spacing = new Vector2(18, 18);
            glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
            glg.startAxis = GridLayoutGroup.Axis.Horizontal;
            glg.childAlignment = TextAnchor.MiddleCenter;
            glg.constraint = GridLayoutGroup.Constraint.FixedRowCount;
            glg.constraintCount = 2;
            _resultGridRoot = gridGo.transform;

            // 底部按鈕 (再抽一次與確認 — 一線金刃＋黑曜石切角風格)
            var rePullBtnGo = CreateTacticalButton("BtnResultRePull", tenResGo.transform, "loc:ui.gacha.repull", new Vector2(-150, 48), new Vector2(264, 60), Color.white, Color.white, defaultFont);
            var reRt = rePullBtnGo.GetComponent<RectTransform>();
            reRt.anchorMin = new Vector2(0.5f, 0f);
            reRt.anchorMax = new Vector2(0.5f, 0f);
            _btnResultRePull = rePullBtnGo.GetComponent<Button>();
            UiComponents.StyleBlade(_btnResultRePull, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true);
            _btnResultRePull.onClick.AddListener(() =>
            {
                CloseTenResultModal();
                OnClickPullTen();
            });

            var confBtnGo = CreateTacticalButton("BtnResultConfirm", tenResGo.transform, "loc:ui.action.confirm", new Vector2(150, 48), new Vector2(248, 60), Color.white, Color.white, defaultFont);
            var cfRt = confBtnGo.GetComponent<RectTransform>();
            cfRt.anchorMin = new Vector2(0.5f, 0f);
            cfRt.anchorMax = new Vector2(0.5f, 0f);
            _btnResultConfirm = confBtnGo.GetComponent<Button>();
            UiComponents.StyleBlade(_btnResultConfirm, UiTheme.BladeStyle.ObsidianGlass, 14);
            _btnResultConfirm.onClick.AddListener(CloseTenResultModal);

            _tenResultModal.SetActive(false);

            // 11. 機率詳情彈窗 (RateModal)
            _rateModal = CreateDialogModal("RateDetailsModal", transform, "loc:ui.gacha.rates_title", out _rateDetailsText, out _btnRateModalClose, defaultFont);
            _btnRateModalClose.onClick.AddListener(() => _rateModal.SetActive(false));
            _rateModal.SetActive(false);

            // 12. 招募歷史彈窗 (HistoryModal)
            _historyModal = CreateDialogModal("HistoryModal", transform, "loc:ui.gacha.history_title", out _historyListText, out _btnHistoryModalClose, defaultFont);
            _btnHistoryModalClose.onClick.AddListener(() => _historyModal.SetActive(false));
            _historyModal.SetActive(false);

            // 13. Toast 提示
            var toastGo = CreateUIObject("ToastBanner", transform);
            var toastRt = toastGo.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 0.22f);
            toastRt.anchorMax = new Vector2(0.5f, 0.22f);
            toastRt.sizeDelta = new Vector2(650, 54);
            var toastImg = toastGo.AddComponent<Image>();
            toastImg.sprite = CreatePillSprite(650, 54, new Color(0.06f, 0.09f, 0.15f, 0.96f), new Color(0f, 0.85f, 1f, 0.8f));
            _toastCanvasGroup = toastGo.AddComponent<CanvasGroup>();
            _toastRoot = toastGo;

            var toastTxtGo = CreateUIObject("ToastText", toastGo.transform);
            StretchFull(toastTxtGo.GetComponent<RectTransform>(), 8);
            _toastText = toastTxtGo.AddComponent<Text>();
            _toastText.font = defaultFont;
            _toastText.fontSize = 18;
            _toastText.alignment = TextAnchor.MiddleCenter;
            _toastText.color = new Color(1f, 0.95f, 0.75f, 1f);
            _toastText.SetUiText("loc:ui.common.notice");
            _toastRoot.SetActive(false);
        }

        #endregion

        private static Font GetDefaultFont()
        {
            return ProceduralUiKit.GetDefaultFont();
        }

        #region 程序化紋理與元件生成器

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            return ProceduralUiKit.CreateUiObject(name, parent);
        }

        private static void StretchFull(RectTransform rt, float margin = 0f)
        {
            ProceduralUiKit.StretchFull(rt, margin);
        }

        private static Text CreateResourcePill(Transform parent, string name, Vector2 pos, string initVal, string iconName, Color textColor, Color borderColor, Font font)
        {
            var pillGo = CreateUIObject(name, parent);
            var rt = pillGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(182, 44);

            var bgGo = CreateUIObject("Bg", pillGo.transform);
            StretchFull(bgGo.GetComponent<RectTransform>());
            var img = bgGo.AddComponent<Image>();
            UiComponents.StyleChamferedCard(img, borderColor, 10, true, 0.92f);

            // 左側專屬彩色圖示 Icon
            Sprite iconSp = LobbyView.TryLoadIconSprite(iconName);
            var iconGo = CreateUIObject("Icon", pillGo.transform);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0f, 0.5f);
            iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.pivot = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(12, 0);
            iconRt.sizeDelta = new Vector2(26, 26);
            var iconImg = iconGo.AddComponent<Image>();
            if (iconSp != null)
            {
                iconImg.sprite = iconSp;
                iconImg.preserveAspect = true;
            }
            else
            {
                iconImg.color = borderColor;
            }

            var txtGo = CreateUIObject("ValueText", pillGo.transform);
            ProceduralUiKit.ApplyStretch(txtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 44f, 0f, 16f, 0f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 20;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleRight;
            txt.color = textColor;
            txt.SetUiText(initVal);
            ProceduralUiKit.AddTextShadow(txt, 0.9f);
            return txt;
        }

        private static GameObject CreateTacticalHeaderButton(string name, Transform parent, string label, Vector2 pos, Color bgColor, Color borderColor, Font font)
        {
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(136, 44);

            var img = btnGo.AddComponent<Image>();
            img.sprite = CreateGradientSprite(136, 44, bgColor, new Color(bgColor.r * 0.7f, bgColor.g * 0.7f, bgColor.b * 0.7f, bgColor.a), borderColor, 2, 12);
            img.type = Image.Type.Sliced;
            btnGo.AddComponent<Button>();

            var txtGo = CreateUIObject("Text", btnGo.transform);
            ProceduralUiKit.ApplyStretch(txtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 8f, 0f, 8f, 0f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 16;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = Color.white;
            txt.SetUiText(label);
            ProceduralUiKit.AddTextShadow(txt);

            return btnGo;
        }

        private static GameObject CreateTacticalButton(string name, Transform parent, string label, Vector2 pos, Vector2 size, Color bgColor, Color borderColor, Font font)
        {
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var img = btnGo.AddComponent<Image>();
            img.sprite = CreateGradientSprite((int)size.x, (int)size.y, bgColor, new Color(bgColor.r * 0.7f, bgColor.g * 0.7f, bgColor.b * 0.7f, bgColor.a), borderColor, 2, 12);
            img.type = Image.Type.Sliced;
            btnGo.AddComponent<Button>();

            var txtGo = CreateUIObject("Text", btnGo.transform);
            ProceduralUiKit.ApplyStretch(txtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 8f, 0f, 8f, 0f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 18;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = Color.white;
            txt.SetUiText(label);
            ProceduralUiKit.AddTextShadow(txt);

            return btnGo;
        }

        private static Button CreateBannerTabButton(Transform parent, string name, string title, string sub, Vector2 pos, Font font, UnityEngine.Events.UnityAction onClick, string portraitId = null)
        {
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(304, 86);
            var le = btnGo.AddComponent<LayoutElement>();
            le.preferredHeight = 86;

            var img = btnGo.AddComponent<Image>();
            UiComponents.StylePill(img,
                new Color(0.10f, 0.15f, 0.26f, 0.80f),
                new Color(0.05f, 0.08f, 0.15f, 0.86f),
                new Color(0.62f, 0.76f, 0.96f, 0.36f), 86, 304, 1.5f);

            var btn = btnGo.AddComponent<Button>();
            btn.gameObject.AddComponent<UiButtonFx>();
            btn.onClick.AddListener(onClick);

            float textLeftPad = 24f;
            if (!string.IsNullOrEmpty(portraitId))
            {
                Sprite bustSp = AssetService.ResolveStreamingSprite(
                    $"gacha_tab_{portraitId}",
                    new[] { $"Portraits/{portraitId}_bust.png", $"Portraits/{portraitId}.png", "Portraits/char04_elysia_bust.png" },
                    new Vector2(0.5f, 0.5f),
                    "[GachaView]");
                if (bustSp != null)
                {
                    var thFrame = CreateUIObject("ThumbFrame", btnGo.transform);
                    var tfRt = thFrame.GetComponent<RectTransform>();
                    tfRt.anchorMin = tfRt.anchorMax = new Vector2(0f, 0.5f);
                    tfRt.pivot = new Vector2(0.5f, 0.5f);
                    tfRt.anchoredPosition = new Vector2(44, 0);
                    tfRt.sizeDelta = new Vector2(66, 66);
                    UiComponents.StyleCircleMedallion(thFrame.AddComponent<Image>(),
                        new Color(0.76f, 0.84f, 0.96f, 0.90f),
                        new Color(0.32f, 0.42f, 0.60f, 0.92f),
                        UiTheme.GoldHairline, new Color(1f, 1f, 1f, 0.45f), 96);

                    var thGo = CreateUIObject("Thumb", thFrame.transform);
                    StretchFull(thGo.GetComponent<RectTransform>(), 5);
                    var thImg = thGo.AddComponent<Image>();
                    thImg.sprite = bustSp;
                    thImg.preserveAspect = true;
                    thImg.raycastTarget = false;
                    textLeftPad = 86f;
                }
            }

            var tGo = CreateUIObject("Title", btnGo.transform);
            ProceduralUiKit.ApplyStretch(tGo.GetComponent<RectTransform>(), new Vector2(0f, 0.48f), new Vector2(1f, 0.88f), textLeftPad, 0f, 24f, 0f);
            var tTxt = tGo.AddComponent<Text>();
            tTxt.font = font;
            tTxt.fontSize = 18;
            tTxt.fontStyle = FontStyle.Bold;
            tTxt.alignment = TextAnchor.MiddleLeft;
            tTxt.color = UiTheme.IvoryText;
            tTxt.SetUiText(title);
            ProceduralUiKit.AddTextShadow(tTxt);

            var sGo = CreateUIObject("Sub", btnGo.transform);
            ProceduralUiKit.ApplyStretch(sGo.GetComponent<RectTransform>(), new Vector2(0f, 0.12f), new Vector2(1f, 0.48f), textLeftPad, 0f, 24f, 0f);
            var sTxt = sGo.AddComponent<Text>();
            sTxt.font = font;
            sTxt.fontSize = 13;
            sTxt.alignment = TextAnchor.MiddleLeft;
            sTxt.color = UiTheme.SlateSubtext;
            sTxt.SetUiText(sub);

            // 選中態右側金光箭頭（移除硬切直線條）
            var edgeRoot = CreateUIObject("ActiveEdge", btnGo.transform);
            StretchFull(edgeRoot.GetComponent<RectTransform>());

            var edgeGlowGo = CreateUIObject("EdgeGlow", edgeRoot.transform);
            var edgeGlowRt = edgeGlowGo.GetComponent<RectTransform>();
            edgeGlowRt.anchorMin = edgeGlowRt.anchorMax = new Vector2(1f, 0.5f);
            edgeGlowRt.pivot = new Vector2(0.5f, 0.5f);
            edgeGlowRt.anchoredPosition = new Vector2(-4f, 0f);
            edgeGlowRt.sizeDelta = new Vector2(36f, 54f);
            var edgeGlowImg = edgeGlowGo.AddComponent<Image>();
            edgeGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.84f, 0.46f, 0.65f));
            edgeGlowImg.raycastTarget = false;

            var chevGo = CreateUIObject("ActiveChevron", edgeRoot.transform);
            var chevRt = chevGo.GetComponent<RectTransform>();
            chevRt.anchorMin = new Vector2(1f, 0.5f);
            chevRt.anchorMax = new Vector2(1f, 0.5f);
            chevRt.pivot = new Vector2(0f, 0.5f);
            chevRt.anchoredPosition = new Vector2(3f, 0f);
            chevRt.sizeDelta = new Vector2(18f, 28f);
            var chevTxt = chevGo.AddComponent<Text>();
            chevTxt.font = font;
            chevTxt.fontSize = 18;
            chevTxt.fontStyle = FontStyle.Bold;
            chevTxt.alignment = TextAnchor.MiddleCenter;
            chevTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            chevTxt.color = UiTheme.GoldBright;
            chevTxt.raycastTarget = false;
            chevTxt.SetUiText("▶");
            ProceduralUiKit.AddTextShadow(chevTxt, 0.9f);
            edgeRoot.SetActive(false);

            return btn;
        }

        private static GameObject CreateDialogModal(string name, Transform parent, string title, out Text contentText, out Button closeButton, Font font)
        {
            var modalGo = CreateUIObject(name, parent);
            StretchFull(modalGo.GetComponent<RectTransform>());

            var backdrop = modalGo.AddComponent<Image>();
            backdrop.color = new Color(0.02f, 0.04f, 0.08f, 0.88f);

            var winGo = CreateUIObject("Window", modalGo.transform);
            var winRt = winGo.GetComponent<RectTransform>();
            winRt.anchorMin = new Vector2(0.5f, 0.5f);
            winRt.anchorMax = new Vector2(0.5f, 0.5f);
            winRt.sizeDelta = new Vector2(800, 560);
            var winImg = winGo.AddComponent<Image>();
            winImg.sprite = CreateGradientSprite(800, 560, new Color(0.08f, 0.12f, 0.20f, 0.98f), new Color(0.04f, 0.06f, 0.12f, 0.98f), new Color(0.2f, 0.85f, 1f, 0.8f), 2, 8);

            var tGo = CreateUIObject("Title", winGo.transform);
            var tRt = tGo.GetComponent<RectTransform>();
            tRt.anchorMin = new Vector2(0f, 1f);
            tRt.anchorMax = new Vector2(1f, 1f);
            tRt.pivot = new Vector2(0.5f, 1f);
            tRt.anchoredPosition = new Vector2(0, -12);
            tRt.sizeDelta = new Vector2(-40, 36);
            var tTxt = tGo.AddComponent<Text>();
            tTxt.font = font;
            tTxt.fontSize = 20;
            tTxt.fontStyle = FontStyle.Bold;
            tTxt.color = new Color(1f, 0.92f, 0.75f, 1f);
            tTxt.SetUiText(title);

            var cGo = CreateUIObject("Content", winGo.transform);
            var cRt = cGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 0f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.offsetMin = new Vector2(30, 80);
            cRt.offsetMax = new Vector2(-30, -60);
            contentText = cGo.AddComponent<Text>();
            contentText.font = font;
            contentText.fontSize = 16;
            contentText.lineSpacing = 1.25f;
            contentText.color = new Color(0.9f, 0.95f, 1f, 0.95f);

            var btnCloseGo = CreateTacticalButton("BtnClose", winGo.transform, "loc:ui.common.close", new Vector2(0, 30), new Vector2(160, 44), new Color(0.18f, 0.12f, 0.15f, 0.95f), new Color(1f, 0.4f, 0.5f, 0.8f), font);
            var bRt = btnCloseGo.GetComponent<RectTransform>();
            bRt.anchorMin = new Vector2(0.5f, 0f);
            bRt.anchorMax = new Vector2(0.5f, 0f);
            closeButton = btnCloseGo.GetComponent<Button>();

            return modalGo;
        }

        private static Sprite CreateGradientSprite(int w, int h, Color top, Color bottom, Color? border = null, int borderWidth = 0, int radius = 0)
        {
            return ProceduralUiKit.GetGradientSprite(w, h, top, bottom, border, borderWidth, radius);
        }

        private static Sprite CreatePillSprite(int w, int h, Color bg, Color border)
        {
            return ProceduralUiKit.GetPillSprite(w, h, bg, border);
        }

        private static Sprite CreateCircleSprite(int size, Color fill, Color border, int borderWidth)
        {
            return ProceduralUiKit.GetCircleSprite(size, fill, border, borderWidth);
        }

        #endregion
    }
}
