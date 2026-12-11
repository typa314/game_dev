using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Core.Localization;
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
    /// 正式 UGUI 大廳首頁畫面（依據 design/14_ui_screens.md §2 規劃設計）。
    /// 二次元戰術指揮中心風格：高畫質角色立繪、動態時段光影背景、全息地台、
    /// 頂部資源膠囊、二次元戰術導航卡牌、氣泡對話框以及烈焰出擊大按鈕。
    /// </summary>
    [DisallowMultipleComponent]
    public class LobbyView : UnityScreenBase, ILobbyView
    {
        public override string ScreenId => "Screen_Lobby";
        public override Selectable DefaultFocus => _btnBattle;
        [Header("UI References")]
        [SerializeField] private CanvasScaler _canvasScaler;
        [SerializeField] private Image _backgroundImage;
        [SerializeField] private Text _sceneNameText;
        [SerializeField] private Image _characterPortraitImage;
        private Image _costumeBackgroundImage;
        [SerializeField] private Button _characterClickArea;
        [SerializeField] private GameObject _speechBubbleRoot;
        [SerializeField] private Text _speechBubbleText;
        [SerializeField] private CanvasGroup _speechBubbleCanvasGroup;
        [SerializeField] private LobbyDynamicPortrait _dynamicPortrait;
        [SerializeField] private Live2DPortraitView _live2DPortrait;
        private Text _charBadgeText;
        private Text _speakerTagText;
        private Image _avatarIconImage;

        public LobbyDynamicPortrait DynamicPortrait => _dynamicPortrait;
        public Live2DPortraitView Live2DPortrait => _live2DPortrait;

        public void BindLive2DPortrait(Live2DPortraitView view)
        {
            _live2DPortrait = view;
        }

        [Header("Top Information")]
        [SerializeField] private Text _playerNameText;
        [SerializeField] private Text _goldText;
        [SerializeField] private Text _gemText;
        [SerializeField] private Text _staminaText;
        [SerializeField] private Button _settingsButton;
        [SerializeField] private Button _toggleDebugButton;

        [Header("Right Navigation")]
        [SerializeField] private Button _btnStory;
        [SerializeField] private Button _btnEncounter;
        [SerializeField] private Button _btnGacha;
        [SerializeField] private Button _btnCharacters;
        [SerializeField] private Button _btnWardrobe;
        [SerializeField] private Button _btnAchievements;
        private GameObject _featuredOffers;
        private Button _featuredOffersButton;

        [Header("Battle Action")]
        [SerializeField] private Button _btnBattle;

        [Header("Toast Notifications")]
        [SerializeField] private GameObject _toastRoot;
        [SerializeField] private Text _toastText;
        [SerializeField] private CanvasGroup _toastCanvasGroup;

        // Presenter
        private LobbyPresenter _presenter;
        private GameCore _core;
        private GameCore _subscribedCore;
        private GameCore _ratingSubscribedCore;
        private bool _usesInstalledCore;
        private Game.Core.Localization.ILocalizationService _subscribedLocalization;
        public LobbyPresenter Presenter => _presenter;
        public string CurrentArtKey { get; private set; }

        // M2-4 / M2-7 測試與狀態暴露屬性
        public TimeOfDay? TimeOfDayOverride { get; private set; }
        public Color CurrentBackgroundTint => _backgroundImage != null ? _backgroundImage.color : Color.white;
        public string BattleButtonText
        {
            get
            {
                if (_btnBattle == null) return string.Empty;
                var tr = _btnBattle.transform.Find("BattleText");
                return tr != null && tr.GetComponent<Text>() != null ? tr.GetComponent<Text>().text : string.Empty;
            }
        }

        // 狀態與計時
        private Coroutine _speechCoroutine;
        private Coroutine _toastCoroutine;
        private bool _isInitialized;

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

        private void OnEnable()
        {
            InitPresenterIfReady();
            RegisterBusEvents();
            RefreshPlayerHeader();
            _presenter?.Refresh();
        }

        private void OnDisable()
        {
            UnregisterBusEvents();
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterRatingEvent();
            UnregisterBusEvents();
            _presenter?.DetachView();
        }

        public void Initialize(GameCore core)
        {
            if (core == null) return;
            EnsureUIHierarchy();
            UnregisterRatingEvent();
            UnregisterBusEvents();
            _presenter?.DetachView();
            _core = core;
            _usesInstalledCore = ReferenceEquals(core, GameServices.Core);
            _presenter = new LobbyPresenter(core);
            _presenter.AttachView(this);
            _presenter.Initialize();
            _isInitialized = true;
            _ratingSubscribedCore = core;
            _ratingSubscribedCore.Bus.Subscribe(OnRatingChanged);
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;
            RegisterBusEvents();
            RefreshPlayerHeader();
            ApplyLocalizedTexts();
        }

        private void UnregisterRatingEvent()
        {
            if (_ratingSubscribedCore != null)
            {
                _ratingSubscribedCore.Bus.Unsubscribe(OnRatingChanged);
                _ratingSubscribedCore = null;
            }
        }

        private void OnRatingChanged(DomainEvent e)
        {
            if (e == null || e.Name != Ev.RatingChanged) return;
            if (!isActiveAndEnabled)
            {
                _presenter?.Refresh();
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

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterRatingEvent();
            UnregisterBusEvents();
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            _isInitialized = false;
            _usesInstalledCore = false;
            _playedEntranceGreeting = false;
            CurrentArtKey = null;
            _speechCoroutine = null;
            _toastCoroutine = null;
            if (_speechBubbleRoot != null) _speechBubbleRoot.SetActive(false);
            if (_toastRoot != null) _toastRoot.SetActive(false);
            if (_characterPortraitImage != null) _characterPortraitImage.sprite = null;
            ShowCostumeBackground(null);
            if (_featuredOffers != null)
            {
                if (Application.isPlaying) Destroy(_featuredOffers);
                else DestroyImmediate(_featuredOffers);
                _featuredOffers = null;
            }
            gameObject.SetActive(false);
        }

        private bool _playedEntranceGreeting;
        private Text _recommendedStageText;

        public override void OnPush(object args)
        {
            base.OnPush(args);
            EnsureUIHierarchy();
            InitPresenterIfReady();
            RefreshPlayerHeader();
            if (Application.isPlaying && !_playedEntranceGreeting)
            {
                _playedEntranceGreeting = true;
                string secretaryId = (_core ?? GameServices.Core)?.Player?.Lobby?.Character;
                if (string.IsNullOrEmpty(secretaryId)) secretaryId = "char18_sakura_miko";
                GameServices.Audio?.PlayVoice(secretaryId + "/greeting");
            }
        }

        public override void OnPause()
        {
            base.OnPause();
            gameObject.SetActive(false);
        }

        public override void OnResume()
        {
            base.OnResume();
            gameObject.SetActive(true);
            RefreshPlayerHeader();
            if (_presenter != null)
            {
                _presenter.Refresh();
            }
        }

        public override bool OnBackRequested()
        {
            if (_featuredOffers != null && _featuredOffers.activeSelf)
            {
                CloseFeaturedOffers();
                return true;
            }
            if (_speechBubbleRoot != null && _speechBubbleRoot.activeSelf)
            {
                _speechBubbleRoot.SetActive(false);
                return true;
            }
            if (_toastRoot != null && _toastRoot.activeSelf)
            {
                _toastRoot.SetActive(false);
                return true;
            }
            return false;
        }

        private void OpenFeaturedOffers()
        {
            var master = (_core ?? GameServices.Core)?.Master;
            var costumes = GetFeaturedCostumes(master);
            if (costumes.Count == 0) return;

            if (_featuredOffers == null)
            {
                _featuredOffers = ProceduralUiKit.CreatePanel(transform, "FeaturedOffers", Vector2.zero, Vector2.one, new Color(.02f, .03f, .06f, .86f));
                var panel = ProceduralUiKit.CreatePanel(_featuredOffers.transform, "Panel",
                    new Vector2(.17f, .13f), new Vector2(.83f, .87f), Color.white);
                UiComponents.StyleSoftPanel(panel.GetComponent<Image>(), UiTheme.GoldHairline, 18, .98f);
                var title = ProceduralUiKit.CreateText(panel.transform, "Title", "loc:ui.lobby.featured_title",
                    new Vector2(.04f, .87f), new Vector2(.76f, .97f), 32, UiTheme.GoldBright, TextAnchor.MiddleLeft);
                title.fontStyle = FontStyle.Bold;
                var close = ProceduralUiKit.CreateButton(panel.transform, "Close", "loc:ui.action.back",
                    new Vector2(.80f, .89f), new Vector2(.96f, .96f), CloseFeaturedOffers, Color.white, 20);
                UiComponents.StyleBlade(close, UiTheme.BladeStyle.ObsidianGlass, 12);
                close.navigation = new Navigation { mode = Navigation.Mode.None };

                for (int i = 0; i < costumes.Count; i++)
                {
                    var costume = costumes[i];
                    float x = .04f + .92f * i / costumes.Count;
                    var card = ProceduralUiKit.CreatePanel(panel.transform, "Offer_" + costume.Character,
                        new Vector2(x, .27f), new Vector2(x + .92f / costumes.Count - .014f, .85f), Color.white);
                    UiComponents.StyleSoftPanel(card.GetComponent<Image>(), UiTheme.HairlineSubtle, 12, .94f);

                    var art = ProceduralUiKit.CreatePanel(card.transform, "Portrait",
                        new Vector2(.04f, .25f), new Vector2(.96f, .98f), Color.white).GetComponent<Image>();
                    var assets = GameServices.Assets;
                    art.sprite = costume.Art?.Stand == null ? null : assets?.LoadSprite(costume.Art.Stand);
                    art.enabled = art.sprite != null && art.sprite != assets?.Placeholder;
                    art.preserveAspect = true;
                    art.raycastTarget = false;

                    var name = ProceduralUiKit.CreateText(card.transform, "Character", "",
                        new Vector2(.03f, .17f), new Vector2(.97f, .27f), 23, UiTheme.GoldBright, TextAnchor.MiddleCenter);
                    name.SetLocalizedRenderer(loc => LocalizationResolver.ResolveUnitShortName(loc, costume.Character, master));
                    ProceduralUiKit.CreateText(card.transform, "Costume", "loc:costume/" + costume.Id + ".name",
                        new Vector2(.03f, .10f), new Vector2(.97f, .17f), 17, UiTheme.IvoryText, TextAnchor.MiddleCenter);
                    var bonus = costume.PermanentBonus;
                    if (bonus != null)
                    {
                        var stats = ProceduralUiKit.CreateText(card.transform, "PermanentBonus", "",
                            new Vector2(.03f, .02f), new Vector2(.97f, .10f), 16, UiTheme.TacticalCyan, TextAnchor.MiddleCenter);
                        stats.SetLocalized("ui.wardrobe.permanent_bonus_short", bonus.HpPct, bonus.AtkPct, bonus.SkillPct);
                    }
                }

                ProceduralUiKit.CreateText(panel.transform, "UnlockInfo", "loc:ui.lobby.featured_unlock",
                    new Vector2(.04f, .16f), new Vector2(.96f, .25f), 19, UiTheme.IvoryText, TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap);
                ProceduralUiKit.CreateText(panel.transform, "PaidArtInfo", "loc:ui.lobby.featured_paid_art",
                    new Vector2(.04f, .07f), new Vector2(.96f, .16f), 19, UiTheme.GoldBright, TextAnchor.MiddleCenter, HorizontalWrapMode.Wrap);
            }
            _featuredOffers.transform.SetAsLastSibling();
            _featuredOffers.SetActive(true);
            _featuredOffers.transform.Find("Panel/Close").GetComponent<Button>().Select();
        }

        private void CloseFeaturedOffers()
        {
            _featuredOffers.SetActive(false);
            _featuredOffersButton?.Select();
        }

        private static List<CostumeDef> GetFeaturedCostumes(MasterDatabase master)
        {
            var costumes = new List<CostumeDef>();
            if (master?.Config?.FeaturedCostumes == null) return costumes;
            foreach (string id in master.Config.FeaturedCostumes)
            {
                var costume = master.Costumes.GetOrNull(id);
                if (costume?.Rating == Rating.G) costumes.Add(costume);
            }
            return costumes;
        }

        private void Update()
        {
            InitPresenterIfReady();
            RegisterBusEvents();
            UiNavigationInput.RouteLegacyEscape(this);


            if (_live2DPortrait != null && _live2DPortrait.enabled && _live2DPortrait.gameObject.activeInHierarchy)
            {
                _live2DPortrait.LookAt(Input.mousePosition);
                _live2DPortrait.StepModelUpdate(Time.deltaTime);
            }
        }

        #region ILobbyView 實作

        public void SetTimeOfDayOverride(TimeOfDay? tod)
        {
            TimeOfDayOverride = tod;
            if (_presenter != null)
            {
                _presenter.Refresh();
            }
            else
            {
                SetBackground("scene_lobby_default", tod ?? TimeOfDay.Morning);
            }
        }

        public void SetBackground(string sceneId, TimeOfDay timeOfDay)
        {
            if (_backgroundImage == null) return;
            var core = _core ?? GameServices.Core;
            var scenes = core?.Master?.Scenes;
            if (isActiveAndEnabled && !string.IsNullOrEmpty(sceneId) && scenes != null && scenes.TryGetValue(sceneId, out var scene))
                GameServices.Audio?.PlayBgm(scene.Bgm);
            if (TimeOfDayOverride.HasValue)
            {
                timeOfDay = TimeOfDayOverride.Value;
            }

            // 時段燈光調色乘數（design/10 §1）
            Color tint;
            string todName;
            switch (timeOfDay)
            {
                case TimeOfDay.Morning:
                    tint = new Color(1f, 0.97f, 0.90f, 1f); // 晨曦暖金
                    todName = "ui.time.morning";
                    break;
                case TimeOfDay.Afternoon:
                    tint = Color.white; // 午後明亮
                    todName = "ui.time.noon";
                    break;
                case TimeOfDay.Evening:
                    tint = new Color(1f, 0.88f, 0.82f, 1f); // 夕陽橘紅
                    todName = "ui.time.evening";
                    break;
                case TimeOfDay.Night:
                default:
                    tint = new Color(0.78f, 0.82f, 1f, 1f); // 靜夜深藍
                    todName = "ui.time.night";
                    break;
            }

            _backgroundImage.color = tint;

            string variantName = timeOfDay == TimeOfDay.Night ? "night" : "day";
            Sprite sceneSprite = TryLoadSceneSprite(sceneId, variantName, scenes);
            if (sceneSprite != null)
            {
                _backgroundImage.sprite = sceneSprite;
            }

            var costume = core?.GetAvailableCostumeBackground(core.Player.Lobby?.BackgroundCostume);
            var assets = GameServices.Assets;
            var artwork = costume == null ? null : assets?.LoadSprite(costume.Art.Stand);
            if (artwork == assets?.Placeholder) artwork = null;
            ShowCostumeBackground(artwork);

            if (_sceneNameText != null)
            {
                if (artwork != null)
                {
                    _sceneNameText.SetLocalized("ui.lobby.costume_background",
                        Game.Core.Localization.LocalizedTextBinding.Key("costume/" + costume.Id + ".name"));
                    return;
                }
                string sceneKey = sceneId switch
                {
                    "scene_cafe" => "ui.wardrobe.cafe",
                    "scene_park" => "ui.lobby.scene_park",
                    _ => "ui.wardrobe.observatory"
                };
                _sceneNameText.SetLocalized("ui.lobby.scene_time", Game.Core.Localization.LocalizedTextBinding.Key(sceneKey), Game.Core.Localization.LocalizedTextBinding.Key(todName));
            }
        }

        private void ShowCostumeBackground(Sprite artwork)
        {
            if (_costumeBackgroundImage == null) return;
            bool visible = artwork != null;
            _costumeBackgroundImage.sprite = artwork;
            _costumeBackgroundImage.enabled = visible;
            if (_characterPortraitImage != null) _characterPortraitImage.gameObject.SetActive(!visible);
            if (_charBadgeText != null) _charBadgeText.transform.parent.gameObject.SetActive(!visible);
            if (visible && _speechBubbleRoot != null) _speechBubbleRoot.SetActive(false);
        }

        public void SetCharacterPortrait(string artKey)
        {
            CurrentArtKey = artKey;
            RefreshSecretaryIdentity();
            if (_characterPortraitImage == null) return;

            if (string.IsNullOrEmpty(artKey))
            {
                _characterPortraitImage.sprite = null;
                return;
            }

            var assets = GameServices.Assets;
            if (assets?.Catalog != null && assets.Catalog.TryGet(artKey, out var entry))
            {
                var policy = (_core ?? GameServices.Core)?.Rating ?? assets.Rating;
                bool allowed = policy.Allows(entry.Rating) && assets.Rating.Allows(entry.Rating) && !entry.IsPlaceholder;
                if (!allowed)
                {
                    _characterPortraitImage.sprite = assets.Placeholder;
                    _characterPortraitImage.color = Color.white;
                    _characterPortraitImage.preserveAspect = true;
                    return;
                }
            }

            // 優先嘗試透過 AssetService / StreamingAssets 載入立繪圖
            Sprite sp = null;
            if (assets != null && artKey.StartsWith("char/", StringComparison.Ordinal))
            {
                Sprite loaded = assets.LoadSprite(artKey);
                if (loaded != null && loaded != assets.Placeholder) sp = loaded;
            }
            if (sp == null)
            {
                sp = TryLoadCharacterSprite(artKey);
            }
            if (sp != null)
            {
                _characterPortraitImage.sprite = (assets != null && sp == assets.Placeholder)
                    ? sp
                    : UiTheme.FeatherCroppedEdges(sp);
                _characterPortraitImage.color = Color.white;
                _characterPortraitImage.preserveAspect = true;

                // 隱藏佔位文字
                Transform ph = _characterPortraitImage.transform.Find("PlaceholderText");
                if (ph != null) ph.gameObject.SetActive(false);
            }
            else
            {
                _characterPortraitImage.sprite = CreateSilhouetteSprite(880, 1140);
                _characterPortraitImage.color = Color.white;
                Transform ph = _characterPortraitImage.transform.Find("PlaceholderText");
                if (ph != null) ph.gameObject.SetActive(true);
            }
        }

        public void SetCharacterPortrait(string characterId, int stage)
        {
            SetCharacterPortrait($"{characterId}_s{stage}");
        }

        public void SetGreeting(string greetingText)
        {
            ShowSpeechBubble(greetingText != null && greetingText.StartsWith("Greeting from ", StringComparison.Ordinal) ? "loc:text.ui.lobby.tap_default" : greetingText);
        }

        public void ShowError(string message)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalizedRenderer(loc => Game.Core.Localization.UiFeedbackFormatter.Render(loc, message, false));
        }

        #endregion

        #region 互動與操作事件

        private int _tapVoiceIndex = 0;

        private void RefreshSecretaryIdentity()
        {
            var core = _core ?? GameServices.Core;
            string charId = core?.Player?.Lobby?.Character;
            if (string.IsNullOrEmpty(charId)) return;

            if (string.Equals(charId, "char18_sakura_miko", StringComparison.Ordinal))
            {
                _charBadgeText?.SetUiText("loc:ui.lobby.sakura_badge");
                _speakerTagText?.SetUiText("loc:ui.lobby.sakura_tag");
            }
            else
            {
                var def = core.Master?.Characters?.GetOrNull(charId);
                var st = core.Player.Char(charId);
                string grade = st != null ? st.DisplayGrade : (def?.Rarity ?? "SSR");
                if (_charBadgeText != null)
                {
                    _charBadgeText.SetLocalizedRenderer(loc =>
                    {
                        string name = loc.Has("char/" + charId + ".name") ? loc.Get("char/" + charId + ".name") : charId;
                        return $"★ {grade}  {name}";
                    });
                }
                if (_speakerTagText != null)
                {
                    _speakerTagText.SetLocalized("char/" + charId + ".name");
                }
            }

            if (_avatarIconImage != null)
            {
                Sprite bustSp = TryLoadCharacterSprite(charId + "_bust") ?? TryLoadCharacterSprite(charId);
                if (bustSp != null)
                {
                    _avatarIconImage.sprite = bustSp;
                    _avatarIconImage.preserveAspect = true;
                }
            }
        }

        public void OnCharacterTapped()
        {
            if (_live2DPortrait != null && _live2DPortrait.enabled && _live2DPortrait.gameObject.activeInHierarchy)
            {
                string hitArea = _tapVoiceIndex % 2 == 0 ? "Head" : "Body";
                _live2DPortrait.OnTouched(hitArea);
            }

            string secretaryId = (_core ?? GameServices.Core)?.Player?.Lobby?.Character;
            if (string.IsNullOrEmpty(secretaryId)) secretaryId = "char18_sakura_miko";
            string voiceKey = _tapVoiceIndex % 2 == 0 ? $"{secretaryId}/tap_1" : $"{secretaryId}/tap_2";
            _tapVoiceIndex++;

            if (GameServices.Audio != null)
            {
                GameServices.Audio.PlayVoice(voiceKey);
            }

            if (_presenter != null)
            {
                _presenter.OnCharacterClicked();
            }
            else
            {
                string text = _tapVoiceIndex % 2 == 1 ? "loc:text.ui.lobby.tap_warm" : "loc:text.ui.lobby.tap_charm";
                ShowSpeechBubble(text);
            }
        }

        public void RefreshPlayerHeader()
        {
            if (!GameServices.IsReady || GameServices.Core?.Player == null)
            {
                if (_playerNameText != null) _playerNameText.SetUiText("");
                if (_goldText != null) _goldText.SetUiText("5,000");
                if (_gemText != null) _gemText.SetUiText("3,000");
                if (_staminaText != null) _staminaText.SetUiText("5/5");
                return;
            }

            var next = StageSelectPresenter.GetRecommendedStage(GameServices.Core);
            if (next != null)
            {
                _recommendedStageText?.SetLocalized(next.Name);
            }
            else
            {
                _recommendedStageText?.SetUiText("loc:ui.lobby.no_stage");
            }

            PlayerState player = GameServices.Core.Player;
            long gold = player.ItemCount("gold");
            long gem = player.ItemCount("gem");
            int stamina = player.Encounter?.Stamina ?? 5;
            int maxStamina = GameServices.Core.Master?.Config?.Encounter?.StaminaMax ?? 5;

            if (_playerNameText != null)
                _playerNameText.SetUiText("loc:ui.lobby.commander");
            if (_goldText != null)
                _goldText.SetUiText($"{gold:N0}");
            if (_gemText != null)
                _gemText.SetUiText($"{gem:N0}");
            if (_staminaText != null)
                _staminaText.SetUiText($"{stamina}/{maxStamina}");

            // OPT-8: 戰役榮譽按鈕紅點徽章動態更新
            if (_btnAchievements != null)
            {
                Transform redDotTr = _btnAchievements.transform.Find("RedDotBadge");
                if (redDotTr != null)
                {
                    bool hasRedDot = false;
                    if (GameServices.IsReady && GameServices.RedDots != null)
                    {
                        hasRedDot = GameServices.RedDots.HasClaimableAchievements();
                    }
                    else if (GameServices.Core?.Player != null)
                    {
                        foreach (var kvp in GameServices.Core.Player.Achievements)
                        {
                            if (!string.IsNullOrEmpty(kvp.Value.UnlockedAtUtc) && !kvp.Value.Claimed)
                            {
                                hasRedDot = true;
                                break;
                            }
                        }
                    }
                    redDotTr.gameObject.SetActive(hasRedDot);
                }
            }
        }

        private void RegisterBusEvents()
        {
            var core = GameServices.IsReady ? (_core ?? GameServices.Core) : null;
            var localization = GameServices.Localization;
            if (ReferenceEquals(_subscribedCore, core) && ReferenceEquals(_subscribedLocalization, localization)) return;
            UnregisterBusEvents();
            _subscribedCore = core;
            _subscribedLocalization = localization;
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged += OnLocaleChanged;
            _subscribedCore?.Bus.Subscribe(OnDomainEventChanged);
        }

        private void UnregisterBusEvents()
        {
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged -= OnLocaleChanged;
            _subscribedCore?.Bus.Unsubscribe(OnDomainEventChanged);
            _subscribedLocalization = null;
            _subscribedCore = null;
        }

        private void OnLocaleChanged(string newLocale)
        {
            ApplyLocalizedTexts();
        }

        public void ApplyLocalizedTexts()
        {
            UpdateNavButtonTitle(_btnStory, "ui.lobby.story");
            UpdateNavButtonTitle(_btnEncounter, "ui.lobby.encounter");
            UpdateNavButtonTitle(_btnGacha, "ui.lobby.gacha");
            UpdateNavButtonTitle(_btnCharacters, "ui.lobby.gallery");
            UpdateNavButtonTitle(_btnWardrobe, "ui.lobby.wardrobe");
            UpdateNavButtonTitle(_btnAchievements, "ui.lobby.achievement");
            UpdateNavButtonTitle(_btnBattle, "ui.lobby.sortie", "BattleText");
        }

        private static void UpdateNavButtonTitle(Button button, string key, string childName = "Title")
        {
            if (button == null) return;
            var label = button.transform.Find(childName);
            if (label != null && label.TryGetComponent<Text>(out var text)) text.SetLocalized(key);
        }

        private void OnDomainEventChanged(DomainEvent e)
        {
            RefreshPlayerHeader();
            if (_presenter != null)
            {
                _presenter.Refresh();
            }
        }

        public void ShowSpeechBubble(string text, float duration = 4.5f)
        {
            if (_speechBubbleRoot == null || _speechBubbleText == null) return;

            string safeText = text ?? string.Empty;
            _speechBubbleText.SetUiText(safeText);
            _speechBubbleRoot.SetActive(true);
            if (_speechBubbleCanvasGroup != null) _speechBubbleCanvasGroup.alpha = 1f;

            if (Application.isPlaying)
            {
                if (_speechCoroutine != null) StopCoroutine(_speechCoroutine);
                _speechCoroutine = StartCoroutine(DoSpeechBubble(safeText, duration));
            }
        }

        private IEnumerator DoSpeechBubble(string text, float duration)
        {
            _speechBubbleText.SetUiText(text);
            _speechBubbleRoot.SetActive(true);
            if (_speechBubbleCanvasGroup != null) _speechBubbleCanvasGroup.alpha = 1f;

            yield return new WaitForSeconds(duration);

            if (_speechBubbleCanvasGroup != null)
            {
                float t = 1f;
                while (t > 0f)
                {
                    t -= Time.deltaTime * 3f;
                    _speechBubbleCanvasGroup.alpha = Mathf.Clamp01(t);
                    yield return null;
                }
            }
            _speechBubbleRoot.SetActive(false);
        }

        private void ShowLocalizedToast(string key, params object[] arguments)
        {
            ShowToast(string.Empty);
            _toastText?.SetLocalized(key, arguments);
        }

        public void ShowToast(string message, float duration = 2.5f)
        {
            if (_toastRoot == null || _toastText == null) return;

            if (_toastCoroutine != null) StopCoroutine(_toastCoroutine);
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

        #endregion

        #region 按鈕導航事件

        private void OnClickStory()
        {
            OpenStoryHub();
        }

        public void OpenStoryHub()
        {
            var hub = FindAnyObjectByType<StoryHubView>(FindObjectsInactive.Include);
            if (hub == null)
            {
                var go = new GameObject("StoryHubUI");
                hub = go.AddComponent<StoryHubView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                if (GameServices.Core != null)
                {
                    hub.Initialize(GameServices.Core);
                }
                GameServices.Navigator.Push(hub);
            }
        }

        private void OnClickEncounter()
        {
            OpenEncounter();
        }

        public void OpenEncounter()
        {
            var enc = FindAnyObjectByType<EncounterView>(FindObjectsInactive.Include);
            if (enc == null)
            {
                var go = new GameObject("EncounterUI");
                enc = go.AddComponent<EncounterView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                if (GameServices.Core != null)
                {
                    enc.Initialize(GameServices.Core);
                }
                GameServices.Navigator.Push(enc);
            }
        }

         private void OnClickGacha()
        {
            OpenGacha();
        }

        public void OpenGacha()
        {
            var gacha = FindAnyObjectByType<GachaView>(FindObjectsInactive.Include);
            if (gacha == null)
            {
                var gachaGo = new GameObject("GachaUI");
                gacha = gachaGo.AddComponent<GachaView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                GameServices.Navigator.Push(gacha, this);
            }
            else
            {
                gacha.Open(this);
                gameObject.SetActive(false);
            }
        }

        private void OnClickCharacters()
        {
            OpenCharacterGallery();
        }

        public void OpenCharacterRoster(string charId = null)
        {
            OpenCharacterScreen(charId, false);
        }

        public void OpenCharacterGallery(string charId = null)
        {
            OpenCharacterScreen(charId, true);
        }

        private void OpenCharacterScreen(string charId, bool galleryMode)
        {
            var roster = FindAnyObjectByType<CharacterRosterView>(FindObjectsInactive.Include);
            if (roster == null)
            {
                var go = new GameObject("CharacterRosterUI");
                roster = go.AddComponent<CharacterRosterView>();
            }
            roster.SetGalleryMode(galleryMode);
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                GameServices.Navigator.Push(roster, charId);
            }
            else
            {
                roster.OnPush(charId);
                gameObject.SetActive(false);
            }
        }

        private void OnClickWardrobe()
        {
            OpenWardrobe();
        }

        public void OpenWardrobe(string charId = null)
        {
            var wardrobe = FindAnyObjectByType<WardrobeView>(FindObjectsInactive.Include);
            if (wardrobe == null)
            {
                var go = new GameObject("WardrobeUI");
                wardrobe = go.AddComponent<WardrobeView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                GameServices.Navigator.Push(wardrobe, charId);
            }
            else
            {
                wardrobe.OnPush(charId);
                gameObject.SetActive(false);
            }
        }

        private void OnClickAchievements()
        {
            OpenAchievements();
        }

        public void OpenAchievements()
        {
            var ach = FindAnyObjectByType<AchievementView>(FindObjectsInactive.Include);
            if (ach == null)
            {
                var go = new GameObject("AchievementUI");
                ach = go.AddComponent<AchievementView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                if (GameServices.Core != null)
                {
                    ach.Initialize(GameServices.Core);
                }
                GameServices.Navigator.Push(ach);
            }
        }

        private void OnClickBattle()
        {
            OpenStageSelect();
        }

        public void OpenStageSelect()
        {
            var stageSelect = FindAnyObjectByType<StageSelectView>(FindObjectsInactive.Include);
            if (stageSelect == null)
            {
                var go = new GameObject("StageSelectUI");
                stageSelect = go.AddComponent<StageSelectView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                if (!ReferenceEquals(GameServices.Navigator.CurrentScreen, this) ||
                    !GameServices.Navigator.Push(stageSelect, this)) return;
            }
            else
            {
                stageSelect.Open(this);
                gameObject.SetActive(false);
            }

            var next = StageSelectPresenter.GetRecommendedStage(_core ?? GameServices.Core);
            if (next != null) stageSelect.SelectRecommendedStage(next.Id);
        }

        private void OnClickSettings()
        {
            OpenSettings();
        }

        public void OpenSettings()
        {
            var setView = FindAnyObjectByType<SettingsModalView>(FindObjectsInactive.Include);
            if (setView == null)
            {
                var go = new GameObject("SettingsModalUI");
                setView = go.AddComponent<SettingsModalView>();
            }
            if (GameServices.Navigator != null)
            {
                if (GameServices.Navigator.CurrentScreen == null)
                {
                    GameServices.Navigator.Push(this);
                }
                if (GameServices.Core != null)
                {
                    setView.Initialize(GameServices.Core, GameServices.Audio, GameServices.Localization, GameServices.AgeGate, GameServices.Settings);
                }
                GameServices.Navigator.Push(setView);
            }
        }

        private void OnToggleDebugMenu()
        {
            if (!BuildProfile.DeveloperToolsEnabled) return;
            DebugMenu dm = FindAnyObjectByType<DebugMenu>();
            if (dm != null)
            {
                dm.enabled = !dm.enabled;
                ShowToast(dm.enabled ? "loc:ui.debug.enabled" : "loc:ui.debug.disabled");
            }
            else
            {
                ShowToast("loc:ui.debug.unavailable");
            }
        }

        #endregion

        #region 自動構建 UGUI 階層 (二次元戰術風格美化昇華)

        public void EnsureUIHierarchy()
        {
            if (_canvas != null && _backgroundImage != null && _characterPortraitImage != null)
                return;

            Font defaultFont = ProceduralUiKit.GetDefaultFont();

            // 1. Canvas 設置 (1920x1080 基準解析度)
            _canvas = GetComponent<Canvas>();
            if (_canvas == null) _canvas = gameObject.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 0;

            _canvasScaler = GetComponent<CanvasScaler>();
            if (_canvasScaler == null) _canvasScaler = gameObject.AddComponent<CanvasScaler>();
            _canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _canvasScaler.referenceResolution = new Vector2(1920, 1080);
            _canvasScaler.matchWidthOrHeight = 0.5f;

            if (GetComponent<GraphicRaycaster>() == null)
                gameObject.AddComponent<GraphicRaycaster>();

            // 掛載解析度自適應組件 (F10)
            var layout = GetComponent<ResolutionAdapter>() ?? gameObject.AddComponent<ResolutionAdapter>();

            // 確保 EventSystem 存在
            if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
            {
                var esGo = new GameObject("EventSystem");
                esGo.AddComponent<UnityEngine.EventSystems.EventSystem>();
                esGo.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
            }

            // 2. Background Panel (背景底層 + 戰術遮罩)
            var bgGo = CreateUIObject("BackgroundPanel", transform);
            StretchFull(bgGo.GetComponent<RectTransform>());
            _backgroundImage = bgGo.AddComponent<Image>();

            // 嘗試載入背景圖
            Sprite bgSprite = TryLoadBackgroundSprite();
            if (bgSprite != null)
            {
                _backgroundImage.sprite = bgSprite;
                _backgroundImage.color = Color.white;
            }
            else
            {
                _backgroundImage.sprite = CreateGradientSprite(64, 64, new Color(0.12f, 0.15f, 0.22f), new Color(0.06f, 0.08f, 0.12f));
                _backgroundImage.color = new Color(1f, 0.97f, 0.90f, 1f); // 晨曦暖金
            }

            var costumeBackground = CreateUIObject("CostumeArtwork", bgGo.transform);
            ProceduralUiKit.ApplyStretch(costumeBackground.GetComponent<RectTransform>(),
                new Vector2(0.04f, 0f), new Vector2(0.78f, 1f));
            _costumeBackgroundImage = costumeBackground.AddComponent<Image>();
            _costumeBackgroundImage.preserveAspect = true;
            _costumeBackgroundImage.raycastTarget = false;
            _costumeBackgroundImage.enabled = false;

            // 戰術遮罩層（加強文字對比度）＋PlayMode 天文台星光浮塵粒子
            var bgMaskGo = CreateUIObject("BgVignetteMask", bgGo.transform);
            StretchFull(bgMaskGo.GetComponent<RectTransform>());
            var bgMask = bgMaskGo.AddComponent<Image>();
            bgMask.color = new Color(0.02f, 0.04f, 0.08f, 0.35f);
            UiAmbientParticles.Attach(bgGo.transform,
                new Color(0.98f, 0.88f, 0.55f, 0.52f),
                new Color(0.40f, 0.82f, 1f, 0.44f), 14);

            // 場景標籤 (圓弧黑曜石金邊膠囊)
            var sceneNameGo = CreateUIObject("SceneNameLabel", bgGo.transform);
            var sceneNameRt = sceneNameGo.GetComponent<RectTransform>();
            sceneNameRt.anchorMin = new Vector2(0f, 1f);
            sceneNameRt.anchorMax = new Vector2(0f, 1f);
            sceneNameRt.pivot = new Vector2(0f, 1f);
            sceneNameRt.anchoredPosition = new Vector2(28, -90);
            sceneNameRt.sizeDelta = new Vector2(340, 38);

            var sceneTagImg = sceneNameGo.AddComponent<Image>();
            UiComponents.StylePill(sceneTagImg,
                new Color(0.11f, 0.16f, 0.28f, 0.86f),
                new Color(0.05f, 0.08f, 0.16f, 0.92f),
                UiTheme.GoldHairline, 38, 300, 1.6f);

            var sceneTxtGo = CreateUIObject("Text", sceneNameGo.transform);
            ProceduralUiKit.ApplyStretch(sceneTxtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 18f, 2f, 18f, 2f);
            _sceneNameText = sceneTxtGo.AddComponent<Text>();
            _sceneNameText.font = defaultFont;
            _sceneNameText.fontSize = 15;
            _sceneNameText.fontStyle = FontStyle.Bold;
            _sceneNameText.alignment = TextAnchor.MiddleCenter;
            _sceneNameText.color = UiTheme.IvoryText;
            _sceneNameText.SetUiText("loc:ui.lobby.initial_scene");
            ProceduralUiKit.AddTextShadow(_sceneNameText, 0.85f);

            // 2.8 星象幾何光環底座 (精緻香檳金/青藍星盤，取代粗線條橢圓)
            var pedestalGo = CreateUIObject("HoloPedestal", transform);
            var pedRt = pedestalGo.GetComponent<RectTransform>();
            pedRt.anchorMin = new Vector2(0.41f, 0f);
            pedRt.anchorMax = new Vector2(0.41f, 0f);
            pedRt.pivot = new Vector2(0.5f, 0f);
            pedRt.anchoredPosition = new Vector2(0, 18);
            pedRt.sizeDelta = new Vector2(700, 145);
            var pedImg = pedestalGo.AddComponent<Image>();
            pedImg.sprite = UiTheme.GetAstralSigilSprite(new Color(0.95f, 0.82f, 0.48f, 0.65f), new Color(0.28f, 0.78f, 1f, 0.35f));
            pedImg.color = Color.white;
            pedImg.raycastTarget = false;

            // 3. Character Area (看板娘全身立繪區，底部貼齊螢幕下緣讓裙擺自然延展，名牌浮於其上)
            var charGo = CreateUIObject("CharacterStandArea", transform);
            var charRt = charGo.GetComponent<RectTransform>();
            charRt.anchorMin = new Vector2(0.41f, 0f);
            charRt.anchorMax = new Vector2(0.41f, 0f);
            charRt.pivot = new Vector2(0.5f, 0f);
            charRt.anchoredPosition = new Vector2(0, 0);
            charRt.sizeDelta = new Vector2(840, 1020);

            // 看板娘本體 Image
            _characterPortraitImage = charGo.AddComponent<Image>();
            _characterPortraitImage.color = Color.white;
            _characterPortraitImage.preserveAspect = true;

            // 點擊感應按鈕
            _characterClickArea = charGo.AddComponent<Button>();
            _characterClickArea.onClick.AddListener(OnCharacterTapped);

            // 嘗試載入預設看板娘立繪圖（優先愛麗西亞 char04_elysia，備援櫻）
            Sprite portraitSp = TryLoadCharacterSprite("char04_elysia");
            if (portraitSp == null)
            {
                portraitSp = TryLoadCharacterSprite("char18_sakura");
            }
            if (portraitSp != null)
            {
                _characterPortraitImage.sprite = UiTheme.FeatherCroppedEdges(portraitSp);
            }
            else
            {
                _characterPortraitImage.sprite = CreateSilhouetteSprite(880, 1140);
                var charLabelGo = CreateUIObject("PlaceholderText", charGo.transform);
                var charLabelRt = charLabelGo.GetComponent<RectTransform>();
                StretchFull(charLabelRt);
                var charLabelText = charLabelGo.AddComponent<Text>();
                charLabelText.font = defaultFont;
                charLabelText.fontSize = 22;
                charLabelText.alignment = TextAnchor.MiddleCenter;
                charLabelText.color = new Color(0.2f, 0.3f, 0.45f, 0.7f);
                charLabelText.SetUiText("loc:ui.lobby.portrait_hint");
            }

            // 看板娘身分金標圓弧名牌
            var badgeGo = CreateUIObject("CharBadge", transform);
            var badgeRt = badgeGo.GetComponent<RectTransform>();
            badgeRt.anchorMin = new Vector2(0.41f, 0f);
            badgeRt.anchorMax = new Vector2(0.41f, 0f);
            badgeRt.pivot = new Vector2(0.5f, 0f);
            badgeRt.anchoredPosition = new Vector2(0, 14);
            badgeRt.sizeDelta = new Vector2(376, 40);
            var badgeImg = badgeGo.AddComponent<Image>();
            UiComponents.StylePill(badgeImg,
                new Color(0.12f, 0.17f, 0.28f, 0.90f),
                new Color(0.05f, 0.08f, 0.16f, 0.95f),
                UiTheme.GoldHairline, 40, 320, 1.7f);

            var badgeTxtGo = CreateUIObject("BadgeText", badgeGo.transform);
            ProceduralUiKit.ApplyStretch(badgeTxtGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, 18f, 2f, 18f, 2f);
            var badgeTxt = badgeTxtGo.AddComponent<Text>();
            _charBadgeText = badgeTxt;
            badgeTxt.font = defaultFont;
            badgeTxt.fontSize = 18;
            badgeTxt.alignment = TextAnchor.MiddleCenter;
            badgeTxt.fontStyle = FontStyle.Bold;
            badgeTxt.color = UiTheme.GoldBright;
            badgeTxt.SetUiText("loc:ui.lobby.sakura_badge");
            ProceduralUiKit.AddTextShadow(badgeTxt, 0.9f);

            // 4. Speech Bubble (大圓角柔霧玻璃對話浮雲，無銳角括號與豎條)
            var bubbleGo = CreateUIObject("SpeechBubble", transform);
            var bubbleRt = bubbleGo.GetComponent<RectTransform>();
            bubbleRt.anchorMin = new Vector2(0.41f, 0.62f);
            bubbleRt.anchorMax = new Vector2(0.41f, 0.62f);
            bubbleRt.pivot = new Vector2(0f, 0.5f);
            bubbleRt.anchoredPosition = new Vector2(172, 4);
            bubbleRt.sizeDelta = new Vector2(472, 124);

            var bubbleImg = bubbleGo.AddComponent<Image>();
            UiComponents.StyleEditorialCard(bubbleImg, goldAccent: true, alphaBoost: 0.92f);
            _speechBubbleCanvasGroup = bubbleGo.AddComponent<CanvasGroup>();
            _speechBubbleRoot = bubbleGo;

            // 4.1 對話內文 (第一個子物件，讓 GetComponentInChildren<Text>() 首選對話內文)
            var bubbleTextGo = CreateUIObject("BubbleText", bubbleGo.transform);
            var bubbleTextRt = bubbleTextGo.GetComponent<RectTransform>();
            StretchFull(bubbleTextRt, 16);
            bubbleTextRt.offsetMin = new Vector2(26, 16);
            bubbleTextRt.offsetMax = new Vector2(-24, -18);
            _speechBubbleText = bubbleTextGo.AddComponent<Text>();
            _speechBubbleText.font = defaultFont;
            _speechBubbleText.fontSize = 19;
            _speechBubbleText.fontStyle = FontStyle.Bold;
            _speechBubbleText.lineSpacing = 1.32f;
            _speechBubbleText.alignment = TextAnchor.MiddleLeft;
            _speechBubbleText.color = UiTheme.IvoryText;
            _speechBubbleText.SetUiText("loc:text.ui.lobby.welcome");
            ProceduralUiKit.AddTextShadow(_speechBubbleText, 0.92f);

            // 4.2 氣泡角色圓弧金名牌
            var bubbleTagGo = CreateUIObject("SpeakerTag", bubbleGo.transform);
            var bubbleTagRt = bubbleTagGo.GetComponent<RectTransform>();
            bubbleTagRt.anchorMin = new Vector2(0f, 1f);
            bubbleTagRt.anchorMax = new Vector2(0f, 1f);
            bubbleTagRt.pivot = new Vector2(0f, 0.5f);
            bubbleTagRt.anchoredPosition = new Vector2(22, 2);
            bubbleTagRt.sizeDelta = new Vector2(204, 30);
            var bTagImg = bubbleTagGo.AddComponent<Image>();
            UiComponents.StylePill(bTagImg,
                new Color(1f, 0.88f, 0.44f, 1f),
                new Color(0.84f, 0.52f, 0.08f, 1f),
                new Color(1f, 0.97f, 0.80f, 0.96f), 30, 200, 1.6f);

            var bTagTxtGo = CreateUIObject("TagText", bubbleTagGo.transform);
            StretchFull(bTagTxtGo.GetComponent<RectTransform>());
            var bTagTxt = bTagTxtGo.AddComponent<Text>();
            _speakerTagText = bTagTxt;
            bTagTxt.font = defaultFont;
            bTagTxt.fontSize = 13;
            bTagTxt.alignment = TextAnchor.MiddleCenter;
            bTagTxt.fontStyle = FontStyle.Bold;
            bTagTxt.color = new Color(0.14f, 0.07f, 0.02f, 1f);
            bTagTxt.SetUiText("loc:ui.lobby.sakura_tag");
            _speechBubbleText.color = UiTheme.IvoryText;
            _speechBubbleText.SetUiText("loc:text.ui.lobby.sakura_greeting");
            _speechBubbleRoot.SetActive(false);

            // 4.5 掛載 2.5D 看板娘動態控制器 (L0 擬真呼吸、重心搖擺、視線跟隨與彈性互動)
            _dynamicPortrait = charGo.GetComponent<LobbyDynamicPortrait>();
            if (_dynamicPortrait == null)
            {
                _dynamicPortrait = charGo.AddComponent<LobbyDynamicPortrait>();
            }
            _dynamicPortrait.Initialize(charRt, pedRt, pedImg, bubbleRt);

            // 5. Top Header Bar (頂部戰術列：100% 通透全息懸浮，完全融合融入背景)
            var headerGo = CreateUIObject("TopHeaderBar", transform);
            var headerRt = headerGo.GetComponent<RectTransform>();
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.anchoredPosition = Vector2.zero;
            headerRt.sizeDelta = new Vector2(0, 74);
            // 不添加任何長條底圖或黑帶，各項資源膠囊與頭像純懸浮於背景星空前，完美融為一體

            // 指揮官頭像與圓弧身分膠囊 (左側)
            var commanderPlateGo = CreateUIObject("CommanderIdentityPlate", headerGo.transform);
            var commanderPlateRt = commanderPlateGo.GetComponent<RectTransform>();
            commanderPlateRt.anchorMin = new Vector2(0f, 0.5f);
            commanderPlateRt.anchorMax = new Vector2(0f, 0.5f);
            commanderPlateRt.pivot = new Vector2(0f, 0.5f);
            commanderPlateRt.anchoredPosition = new Vector2(16, 0);
            commanderPlateRt.sizeDelta = new Vector2(306, 64);
            var commanderPlateImage = commanderPlateGo.AddComponent<Image>();
            UiComponents.StylePill(commanderPlateImage,
                new Color(0.11f, 0.16f, 0.28f, 0.86f),
                new Color(0.05f, 0.08f, 0.16f, 0.92f),
                UiTheme.GoldHairline, 64, 306, 1.8f);
            commanderPlateImage.raycastTarget = false;

            var avatarBoxGo = CreateUIObject("AvatarBox", headerGo.transform);
            var avatarBoxRt = avatarBoxGo.GetComponent<RectTransform>();
            avatarBoxRt.anchorMin = new Vector2(0f, 0.5f);
            avatarBoxRt.anchorMax = new Vector2(0f, 0.5f);
            avatarBoxRt.pivot = new Vector2(0f, 0.5f);
            avatarBoxRt.anchoredPosition = new Vector2(25, 0);
            avatarBoxRt.sizeDelta = new Vector2(56, 56);
            var avImg = avatarBoxGo.AddComponent<Image>();
            avImg.sprite = CreateCircleSprite(56, new Color(0.12f, 0.18f, 0.28f, 1f), new Color(1f, 0.8f, 0.2f, 1f), 3);

            // 頭像圖標
            Sprite bustSp = TryLoadCharacterSprite("char04_elysia_bust");
            if (bustSp == null)
            {
                bustSp = TryLoadCharacterSprite("char18_sakura_bust");
            }
            if (bustSp != null)
            {
                var iconGo = CreateUIObject("Icon", avatarBoxGo.transform);
                StretchFull(iconGo.GetComponent<RectTransform>(), 4);
                var ic = iconGo.AddComponent<Image>();
                ic.sprite = bustSp;
                ic.preserveAspect = true;
                _avatarIconImage = ic;
            }

            // 玩家名稱與等級
            var pNameGo = CreateUIObject("PlayerName", headerGo.transform);
            var pNameRt = pNameGo.GetComponent<RectTransform>();
            pNameRt.anchorMin = new Vector2(0f, 0.5f);
            pNameRt.anchorMax = new Vector2(0f, 0.5f);
            pNameRt.pivot = new Vector2(0f, 0.5f);
            pNameRt.anchoredPosition = new Vector2(92, 7);
            pNameRt.sizeDelta = new Vector2(200, 26);
            _playerNameText = pNameGo.AddComponent<Text>();
            _playerNameText.font = defaultFont;
            _playerNameText.fontSize = 20;
            _playerNameText.fontStyle = FontStyle.Bold;
            _playerNameText.color = new Color(1f, 0.95f, 0.82f, 1f);
            _playerNameText.SetUiText("loc:ui.lobby.commander");
            var pShadow = pNameGo.AddComponent<Outline>();
            pShadow.effectColor = new Color(0f, 0f, 0f, 0.75f);
            pShadow.effectDistance = new Vector2(1, -1);

            // 副標題 UID / EXP
            var subUidGo = CreateUIObject("SubUid", headerGo.transform);
            var subUidRt = subUidGo.GetComponent<RectTransform>();
            subUidRt.anchorMin = new Vector2(0f, 0.5f);
            subUidRt.anchorMax = new Vector2(0f, 0.5f);
            subUidRt.pivot = new Vector2(0f, 0.5f);
            subUidRt.anchoredPosition = new Vector2(92, -16);
            subUidRt.sizeDelta = new Vector2(200, 18);
            var subUidTxt = subUidGo.AddComponent<Text>();
            subUidTxt.font = defaultFont;
            subUidTxt.fontSize = 13;
            subUidTxt.color = new Color(0.2f, 0.85f, 1f, 0.9f);
            subUidTxt.SetUiText("");

            // 右上角功能按鈕 (設定，精簡寬度)
            var setBtnGo = CreateTacticalHeaderButton("BtnSettings", headerGo.transform, "loc:ui.title.settings", "icon_settings", new Vector2(-20, 0), new Color(0.14f, 0.20f, 0.32f, 0.94f), new Color(0.48f, 0.78f, 0.98f, 0.65f), defaultFont, 148);
            _settingsButton = setBtnGo.GetComponent<Button>();
            _settingsButton.onClick.AddListener(OnClickSettings);

            // 右上角三大資源膠囊 (鑽石、金幣、體力) - 嵌入真實彩色圖示
            _gemText = CreateResourcePill(headerGo.transform, "GemLabel", new Vector2(-180, 0), "3,450", "icon_gem", new Color(0.92f, 0.98f, 1f, 1f), new Color(0f, 0.85f, 1f, 0.78f), defaultFont);
            _goldText = CreateResourcePill(headerGo.transform, "GoldLabel", new Vector2(-360, 0), "128,500", "icon_gold", new Color(1f, 0.96f, 0.65f, 1f), new Color(1f, 0.85f, 0.25f, 0.78f), defaultFont);
            _staminaText = CreateResourcePill(headerGo.transform, "StaminaLabel", new Vector2(-540, 0), "5/5", "icon_stamina", new Color(0.85f, 1f, 0.90f, 1f), new Color(0.25f, 0.95f, 0.5f, 0.78f), defaultFont);

            // 除錯面板移到體力膠囊左側（低調圓弧黑曜石膠囊，不搶主視覺焦點）
            if (BuildProfile.DeveloperToolsEnabled)
            {
                var debugBtnGo = CreateTacticalHeaderButton("BtnDebugToggle", headerGo.transform, "loc:ui.lobby.debug", "icon_debug", new Vector2(-720, 0), new Color(0.08f, 0.11f, 0.18f, 0.90f), UiTheme.HairlineSubtle, defaultFont, 114);
                _toggleDebugButton = debugBtnGo.GetComponent<Button>();
                _toggleDebugButton.onClick.AddListener(OnToggleDebugMenu);
            }

            // 6. Right Navigation Dock（一線非對稱編輯式星盤停靠區：上方特選招募旗艦卡＋中段 2×2 輕透圖示玻璃磚＋底部成就膠囊環繞出擊星印）
            UiComponents.AddHorizontalScrim(transform, new Vector2(0.76f, 0f), new Vector2(1f, 1f),
                new Color(0.025f, 0.04f, 0.075f, 0.00f), new Color(0.025f, 0.04f, 0.075f, 0.46f), "RightNavigationScrim");
            var rightNavGo = CreateUIObject("RightNavigationPanel", transform);
            var rightNavRt = rightNavGo.GetComponent<RectTransform>();
            rightNavRt.anchorMin = new Vector2(1f, 0.5f);
            rightNavRt.anchorMax = new Vector2(1f, 0.5f);
            rightNavRt.pivot = new Vector2(1f, 0.5f);
            rightNavRt.anchoredPosition = new Vector2(-28, 76);
            rightNavRt.sizeDelta = new Vector2(326, 336);

            // Tier A：特選契約召喚旗艦卡（寬幅流金星耀玻璃卡，明確拉出視覺層級）
            _btnGacha = CreateFeaturedGachaCard(rightNavGo.transform, "BtnGacha", "loc:ui.lobby.gacha", "loc:ui.lobby.gacha_sub", defaultFont, OnClickGacha);
            UiComponents.StylePillButton(_btnGacha, UiTheme.ObsidianLight, UiTheme.ObsidianDeep, UiTheme.HairlineSubtle, 44, 326);

            // Tier B：2×2 輕透圖示優先玻璃磚（去冗餘灰副標，各類目微光識別邊框）
            _btnStory = CreateCompactNavTile(rightNavGo.transform, "BtnStory", "loc:ui.lobby.story", new Vector2(0f, -124f), new Color(0.32f, 0.84f, 1f, 0.65f), defaultFont, OnClickStory, "icon_story");
            _btnEncounter = CreateCompactNavTile(rightNavGo.transform, "BtnEncounter", "loc:ui.lobby.encounter", new Vector2(168f, -124f), new Color(1f, 0.56f, 0.78f, 0.68f), defaultFont, OnClickEncounter, "icon_encounter");
            _btnCharacters = CreateCompactNavTile(rightNavGo.transform, "BtnCharacters", "loc:ui.lobby.gallery", new Vector2(0f, -230f), new Color(0.45f, 0.78f, 1f, 0.65f), defaultFont, OnClickCharacters, "icon_roster");
            _btnWardrobe = CreateCompactNavTile(rightNavGo.transform, "BtnWardrobe", "loc:ui.lobby.wardrobe", new Vector2(168f, -230f), new Color(0.76f, 0.54f, 1f, 0.68f), defaultFont, OnClickWardrobe, "icon_wardrobe");

            _featuredOffersButton = ProceduralUiKit.CreateButton(transform, "BtnFeaturedOffers", "loc:ui.lobby.featured_title",
                new Vector2(.816f, .318f), new Vector2(.984f, .407f), OpenFeaturedOffers, Color.white, 20);
            UiComponents.StyleBlade(_featuredOffersButton, UiTheme.BladeStyle.RadiantGold, 12);
            var featuredLabel = _featuredOffersButton.GetComponentInChildren<Text>();
            if (featuredLabel != null)
            {
                featuredLabel.color = new Color(.13f, .08f, .04f);
                featuredLabel.SetLocalizedRenderer(loc =>
                {
                    var master = (_core ?? GameServices.Core)?.Master;
                    var names = new List<string>();
                    foreach (var costume in GetFeaturedCostumes(master))
                        names.Add(LocalizationResolver.ResolveUnitShortName(loc, costume.Character, master));
                    string title = loc.Get("ui.lobby.featured_title");
                    return names.Count > 0 ? title + "\n" + string.Join(" · ", names) : title;
                });
            }

            // Tier C：成就膠囊置於圓形帝金出擊星印左側形成 L 型星盤群組，紅點貼合獎盃圓徽右上緣
            _btnAchievements = CreateAchievementDockPill(transform, "BtnAchievements", "loc:ui.lobby.achievement", new Vector2(-276, 86), defaultFont, OnClickAchievements);
            var achRedDotGo = CreateUIObject("RedDotBadge", _btnAchievements.transform);
            var achRedDotRt = achRedDotGo.GetComponent<RectTransform>();
            achRedDotRt.anchorMin = achRedDotRt.anchorMax = new Vector2(0f, 0.5f);
            achRedDotRt.pivot = new Vector2(0.5f, 0.5f);
            achRedDotRt.anchoredPosition = new Vector2(46, 15);
            achRedDotRt.sizeDelta = new Vector2(14, 14);
            var achRedDotImg = achRedDotGo.AddComponent<Image>();
            achRedDotImg.sprite = CreateCircleSprite(14, new Color(1f, 0.22f, 0.26f, 1f), Color.white, 2);
            achRedDotGo.SetActive(false);

            // 7. Bottom Right Battle Action Medallion (雕塑圓形帝金星印出擊徽章＋旋轉星盤外環，與星圖出擊鈕統一品牌視覺)
            var sortieBloomGo = CreateUIObject("SortieBloom", transform);
            var sortieBloomRt = sortieBloomGo.GetComponent<RectTransform>();
            sortieBloomRt.anchorMin = sortieBloomRt.anchorMax = new Vector2(1f, 0f);
            sortieBloomRt.pivot = new Vector2(0.5f, 0.5f);
            sortieBloomRt.anchoredPosition = new Vector2(-146, 126);
            sortieBloomRt.sizeDelta = new Vector2(262, 262);
            var sortieBloomImg = sortieBloomGo.AddComponent<Image>();
            sortieBloomImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.82f, 0.34f, 0.56f));
            sortieBloomImg.raycastTarget = false;
            var sortiePulse = sortieBloomGo.AddComponent<UiPulseGlow>();
            sortiePulse.Speed = 1.9f;
            sortiePulse.MinAlpha = 0.55f;
            sortiePulse.MaxAlpha = 0.96f;

            var sortieRingGo = CreateUIObject("SortieAstralRing", transform);
            var sortieRingRt = sortieRingGo.GetComponent<RectTransform>();
            sortieRingRt.anchorMin = sortieRingRt.anchorMax = new Vector2(1f, 0f);
            sortieRingRt.pivot = new Vector2(0.5f, 0.5f);
            sortieRingRt.anchoredPosition = new Vector2(-146, 126);
            sortieRingRt.sizeDelta = new Vector2(236, 236);
            var sortieRingImg = sortieRingGo.AddComponent<Image>();
            sortieRingImg.sprite = UiTheme.GetAstralSigilSprite(
                new Color(1f, 0.94f, 0.64f, 1.0f),
                new Color(0.52f, 0.92f, 1f, 0.65f));
            sortieRingImg.raycastTarget = false;
            var sortieSpinner = sortieRingGo.AddComponent<UiAmbientSpinner>();
            sortieSpinner.DegreesPerSecond = 9f;

            var battleBtnGo = CreateUIObject("BtnBattleAction", transform);
            var battleRt = battleBtnGo.GetComponent<RectTransform>();
            battleRt.anchorMin = battleRt.anchorMax = new Vector2(1f, 0f);
            battleRt.pivot = new Vector2(0.5f, 0.5f);
            battleRt.anchoredPosition = new Vector2(-146, 126);
            battleRt.sizeDelta = new Vector2(194, 194);

            var battleImg = battleBtnGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(battleImg,
                new Color(1f, 0.93f, 0.54f, 1f),
                new Color(0.84f, 0.48f, 0.06f, 1f),
                new Color(1f, 0.98f, 0.84f, 1f),
                new Color(1f, 0.94f, 0.72f, 0.76f),
                256);
            _btnBattle = battleBtnGo.AddComponent<Button>();
            _btnBattle.gameObject.AddComponent<UiButtonFx>();
            _btnBattle.onClick.AddListener(OnClickBattle);

            Sprite battleIcon = TryLoadIconSprite("icon_battle");
            if (battleIcon != null)
            {
                var bIconGo = CreateUIObject("BattleIcon", battleBtnGo.transform);
                var bIconRt = bIconGo.GetComponent<RectTransform>();
                bIconRt.anchorMin = bIconRt.anchorMax = new Vector2(0.5f, 0.76f);
                bIconRt.pivot = new Vector2(0.5f, 0.5f);
                bIconRt.anchoredPosition = Vector2.zero;
                bIconRt.sizeDelta = new Vector2(36, 36);
                var bIconImg = bIconGo.AddComponent<Image>();
                bIconImg.sprite = battleIcon;
                bIconImg.preserveAspect = true;
                bIconImg.raycastTarget = false;
            }

            // 居中圓印文字排版
            var bTextGo = CreateUIObject("BattleText", battleBtnGo.transform);
            var bTextRt = bTextGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(bTextRt, new Vector2(0.10f, 0.34f), new Vector2(0.90f, 0.62f));
            var battleTxt = bTextGo.AddComponent<Text>();
            battleTxt.font = defaultFont;
            battleTxt.fontSize = 26;
            battleTxt.fontStyle = FontStyle.Bold;
            battleTxt.alignment = TextAnchor.MiddleCenter;
            battleTxt.color = new Color(0.14f, 0.06f, 0.01f, 1f);
            battleTxt.SetUiText("loc:ui.lobby.sortie");
            var bTxtShadow = bTextGo.AddComponent<Shadow>();
            bTxtShadow.effectColor = new Color(1f, 0.95f, 0.72f, 0.45f);
            bTxtShadow.effectDistance = new Vector2(0f, -1f);

            var bSubGo = CreateUIObject("SubText", battleBtnGo.transform);
            var bSubRt = bSubGo.GetComponent<RectTransform>();
            ProceduralUiKit.ApplyStretch(bSubRt, new Vector2(0.14f, 0.16f), new Vector2(0.86f, 0.36f));
            var bSubTxt = bSubGo.AddComponent<Text>();
            _recommendedStageText = bSubTxt;
            bSubTxt.font = defaultFont;
            bSubTxt.fontSize = 17;
            bSubTxt.resizeTextForBestFit = true;
            bSubTxt.resizeTextMinSize = 13;
            bSubTxt.resizeTextMaxSize = 17;
            bSubTxt.raycastTarget = false;
            bSubTxt.alignment = TextAnchor.MiddleCenter;
            bSubTxt.fontStyle = FontStyle.Bold;
            bSubTxt.color = new Color(0.28f, 0.11f, 0.02f, 1f);
            bSubTxt.SetUiText("loc:ui.lobby.no_stage");

            // 8. Toast Panel (浮動提示)
            var toastGo = CreateUIObject("ToastBanner", transform);
            var toastRt = toastGo.GetComponent<RectTransform>();
            toastRt.anchorMin = new Vector2(0.5f, 0.18f);
            toastRt.anchorMax = new Vector2(0.5f, 0.18f);
            toastRt.pivot = new Vector2(0.5f, 0.5f);
            toastRt.anchoredPosition = Vector2.zero;
            toastRt.sizeDelta = new Vector2(620, 52);

            var toastImg = toastGo.AddComponent<Image>();
            toastImg.sprite = CreatePillSprite(620, 52, new Color(0.06f, 0.09f, 0.15f, 0.95f), new Color(0f, 0.85f, 1f, 0.75f));
            _toastCanvasGroup = toastGo.AddComponent<CanvasGroup>();
            _toastRoot = toastGo;

            var toastTextGo = CreateUIObject("ToastText", toastGo.transform);
            var toastTextRt = toastTextGo.GetComponent<RectTransform>();
            StretchFull(toastTextRt, 8);
            _toastText = toastTextGo.AddComponent<Text>();
            _toastText.font = defaultFont;
            _toastText.fontSize = 19;
            _toastText.alignment = TextAnchor.MiddleCenter;
            _toastText.color = new Color(1f, 0.95f, 0.75f, 1f);
            _toastText.SetUiText("loc:ui.lobby.welcome_toast");
            _toastRoot.SetActive(false);
            layout.FitContent(headerGo.transform as RectTransform, sceneNameGo.transform as RectTransform,
                rightNavRt, sortieBloomRt, sortieRingRt, battleRt, toastRt, _btnAchievements.transform as RectTransform);
        }

        #endregion

        #region 程序化精緻 UI 紋理與輔助生成器

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt, float margin = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(margin, margin);
            rt.offsetMax = new Vector2(-margin, -margin);
        }

        private static Text CreateResourcePill(Transform parent, string name, Vector2 pos, string initVal, string iconName, Color textColor, Color borderColor, Font font)
        {
            // 先建立切角黑曜石底板（兄弟節點置於文字正下方，避免子物件 Image 遮蓋父物件 Text）
            var bgGo = CreateUIObject(name + "Bg", parent);
            var bgRt = bgGo.GetComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(1f, 0.5f);
            bgRt.anchorMax = new Vector2(1f, 0.5f);
            bgRt.pivot = new Vector2(1f, 0.5f);
            bgRt.anchoredPosition = pos;
            bgRt.sizeDelta = new Vector2(170, 42);
            var img = bgGo.AddComponent<Image>();
            UiComponents.StyleChamferedCard(img, new Color(borderColor.r, borderColor.g, borderColor.b, 0.58f), 10, true, 0.90f);
            img.raycastTarget = false;

            var pillGo = CreateUIObject(name, parent);
            var rt = pillGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(170, 42);

            // 左側專屬彩色圖示 Icon
            Sprite iconSp = TryLoadIconSprite(iconName);
            var iconGo = CreateUIObject("Icon", pillGo.transform);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = new Vector2(0f, 0.5f);
            iconRt.anchorMax = new Vector2(0f, 0.5f);
            iconRt.pivot = new Vector2(0f, 0.5f);
            iconRt.anchoredPosition = new Vector2(8, 0);
            iconRt.sizeDelta = new Vector2(28, 28);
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

            // Text 直接掛在 pillGo 上，滿足 GetComponent<Text>()
            var txt = pillGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 20;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = textColor;
            txt.SetUiText(initVal);
            // 採用柔和投影 Shadow，不侵蝕字型內部高光，數字極度清晰
            var shadow = pillGo.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.95f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);

            // 右側加號
            var plusGo = CreateUIObject("PlusBtn", pillGo.transform);
            var pRt = plusGo.GetComponent<RectTransform>();
            pRt.anchorMin = new Vector2(1f, 0.5f);
            pRt.anchorMax = new Vector2(1f, 0.5f);
            pRt.pivot = new Vector2(1f, 0.5f);
            pRt.anchoredPosition = new Vector2(-8, 0);
            pRt.sizeDelta = new Vector2(24, 24);
            var pImg = plusGo.AddComponent<Image>();
            pImg.sprite = CreateCircleSprite(24, new Color(1f, 1f, 1f, 0.15f), borderColor, 1);
            var pTxtGo = CreateUIObject("PText", plusGo.transform);
            StretchFull(pTxtGo.GetComponent<RectTransform>());
            var pt = pTxtGo.AddComponent<Text>();
            pt.font = font;
            pt.fontSize = 16;
            pt.alignment = TextAnchor.MiddleCenter;
            pt.color = textColor;
            pt.SetUiText("+");

            return txt;
        }

        private static GameObject CreateTacticalHeaderButton(string name, Transform parent, string label, string iconName, Vector2 pos, Color bgColor, Color borderColor, Font font, float width = 118)
        {
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0.5f);
            rt.anchorMax = new Vector2(1f, 0.5f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(width, 42);

            var img = btnGo.AddComponent<Image>();
            UiComponents.StylePill(img,
                new Color(0.11f, 0.16f, 0.28f, 0.88f),
                new Color(0.05f, 0.09f, 0.18f, 0.94f),
                borderColor, 42, (int)Mathf.Max(114f, width), 1.6f);
            var btn = btnGo.AddComponent<Button>();
            btn.gameObject.AddComponent<UiButtonFx>();

            Sprite iconSp = TryLoadIconSprite(iconName);
            if (iconSp != null)
            {
                var iconGo = CreateUIObject("Icon", btnGo.transform);
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = new Vector2(0f, 0.5f);
                iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0f, 0.5f);
                iconRt.anchoredPosition = new Vector2(16, 0);
                iconRt.sizeDelta = new Vector2(20, 20);
                var iconImg = iconGo.AddComponent<Image>();
                iconImg.sprite = iconSp;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;

                var txtGo = CreateUIObject("Text", btnGo.transform);
                var txtRt = txtGo.GetComponent<RectTransform>();
                StretchFull(txtRt);
                txtRt.offsetMin = new Vector2(38, 0);
                txtRt.offsetMax = new Vector2(-14, 0);
                var txt = txtGo.AddComponent<Text>();
                txt.font = font;
                txt.fontSize = 15;
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.resizeTextForBestFit = true;
                txt.resizeTextMinSize = 11;
                txt.resizeTextMaxSize = 15;
                txt.color = Color.white;
                txt.SetUiText(label);
                ProceduralUiKit.AddTextShadow(txt, 0.85f);
            }
            else
            {
                var txtGo = CreateUIObject("Text", btnGo.transform);
                StretchFull(txtGo.GetComponent<RectTransform>());
                var txt = txtGo.AddComponent<Text>();
                txt.font = font;
                txt.fontSize = 16;
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.color = Color.white;
                txt.SetUiText(label);
                ProceduralUiKit.AddTextShadow(txt, 0.85f);
            }

            return btnGo;
        }

        private static Button CreateTacticalNavButton(Transform parent, string name, string label, string subLabel, Color bgColor, Color borderColor, Font font, UnityEngine.Events.UnityAction onClick, bool isHighlight = false, string iconName = null)
        {
            int btnHeight = isHighlight ? 64 : 58;
            var btnGo = CreateUIObject(name, parent);
            var rt = btnGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(248, btnHeight);

            var img = btnGo.AddComponent<Image>();
            var btn = btnGo.AddComponent<Button>();
            if (isHighlight)
            {
                UiComponents.StylePill(img,
                    new Color(0.58f, 0.15f, 0.38f, 0.95f),
                    new Color(0.28f, 0.06f, 0.22f, 0.98f),
                    UiTheme.ChampagneGold, btnHeight, 248, 2.0f);
                var fx = btn.gameObject.AddComponent<UiButtonFx>();
                fx.HoverScale = 1.04f;
            }
            else
            {
                UiComponents.StylePill(img,
                    new Color(0.11f, 0.17f, 0.30f, 0.88f),
                    new Color(0.05f, 0.09f, 0.18f, 0.94f),
                    new Color(0.56f, 0.82f, 1f, 0.44f), btnHeight, 248, 1.6f);
                btn.gameObject.AddComponent<UiButtonFx>();
            }
            btn.onClick.AddListener(onClick);

            float textOffsetX = 28f;

            // 內嵌圓形紋章圖示座（取代硬角豎條）
            Sprite iconSp = TryLoadIconSprite(iconName);
            if (iconSp != null)
            {
                var orbGo = CreateUIObject("IconOrb", btnGo.transform);
                var orbRt = orbGo.GetComponent<RectTransform>();
                orbRt.anchorMin = orbRt.anchorMax = new Vector2(0f, 0.5f);
                orbRt.pivot = new Vector2(0.5f, 0.5f);
                orbRt.anchoredPosition = new Vector2(30, 0);
                orbRt.sizeDelta = new Vector2(40, 40);
                var orbImg = orbGo.AddComponent<Image>();
                UiComponents.StyleCircleMedallion(orbImg,
                    isHighlight ? new Color(0.78f, 0.28f, 0.52f, 0.95f) : new Color(0.16f, 0.32f, 0.52f, 0.92f),
                    isHighlight ? new Color(0.32f, 0.07f, 0.22f, 0.98f) : new Color(0.06f, 0.12f, 0.24f, 0.96f),
                    isHighlight ? UiTheme.GoldBright : new Color(0.56f, 0.88f, 1f, 0.82f),
                    new Color(1f, 1f, 1f, 0.28f), 96);
                orbImg.raycastTarget = false;

                var iconGo = CreateUIObject("NavIcon", btnGo.transform);
                var iconRt = iconGo.GetComponent<RectTransform>();
                iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 0.5f);
                iconRt.pivot = new Vector2(0.5f, 0.5f);
                iconRt.anchoredPosition = new Vector2(30, 0);
                iconRt.sizeDelta = new Vector2(24, 24);
                var iconImg = iconGo.AddComponent<Image>();
                iconImg.sprite = iconSp;
                iconImg.preserveAspect = true;
                iconImg.raycastTarget = false;
                textOffsetX = 58f;
            }

            if (isHighlight)
            {
                // 右上角圓弧帝金 UP! 膠囊微標
                var upTagGo = CreateUIObject("UpBadge", btnGo.transform);
                var upRt = upTagGo.GetComponent<RectTransform>();
                upRt.anchorMin = new Vector2(1f, 1f);
                upRt.anchorMax = new Vector2(1f, 1f);
                upRt.pivot = new Vector2(1f, 1f);
                upRt.anchoredPosition = new Vector2(-18, -3);
                upRt.sizeDelta = new Vector2(68, 20);
                var upImg = upTagGo.AddComponent<Image>();
                UiComponents.StylePill(upImg,
                    new Color(1f, 0.88f, 0.44f, 1f),
                    new Color(0.84f, 0.52f, 0.08f, 1f),
                    new Color(1f, 0.97f, 0.80f, 0.95f), 20, 72, 1.4f);

                var upTxtGo = CreateUIObject("Txt", upTagGo.transform);
                StretchFull(upTxtGo.GetComponent<RectTransform>());
                var upTxt = upTxtGo.AddComponent<Text>();
                upTxt.font = font;
                upTxt.fontSize = 12;
                upTxt.fontStyle = FontStyle.Bold;
                upTxt.alignment = TextAnchor.MiddleCenter;
                upTxt.color = new Color(0.18f, 0.08f, 0.02f, 1f);
                upTxt.SetUiText("loc:ui.gacha.pickup");
            }

            // 主標題
            var titleGo = CreateUIObject("Title", btnGo.transform);
            var titleRt = titleGo.GetComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 0.5f);
            titleRt.anchorMax = new Vector2(1f, 0.5f);
            titleRt.pivot = new Vector2(0f, 0.5f);
            titleRt.anchoredPosition = new Vector2(textOffsetX, 9);
            titleRt.sizeDelta = new Vector2(-textOffsetX - 12, 26);
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = font;
            titleTxt.fontSize = isHighlight ? 21 : 19;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.MiddleLeft;
            titleTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            titleTxt.verticalOverflow = VerticalWrapMode.Overflow;
            titleTxt.color = isHighlight ? new Color(1f, 0.96f, 0.82f, 1f) : Color.white;
            titleTxt.SetUiText(label);
            ProceduralUiKit.AddTextShadow(titleTxt, 0.9f);

            // 副標題小字
            var subGo = CreateUIObject("SubTitle", btnGo.transform);
            var subRt = subGo.GetComponent<RectTransform>();
            subRt.anchorMin = new Vector2(0f, 0.5f);
            subRt.anchorMax = new Vector2(1f, 0.5f);
            subRt.pivot = new Vector2(0f, 0.5f);
            subRt.anchoredPosition = new Vector2(textOffsetX, -14);
            subRt.sizeDelta = new Vector2(-textOffsetX - 12, 18);
            var subTxt = subGo.AddComponent<Text>();
            subTxt.font = font;
            subTxt.fontSize = 12;
            subTxt.alignment = TextAnchor.MiddleLeft;
            subTxt.horizontalOverflow = HorizontalWrapMode.Overflow;
            subTxt.verticalOverflow = VerticalWrapMode.Overflow;
            subTxt.color = isHighlight ? new Color(1f, 0.88f, 0.96f, 0.94f) : new Color(0.68f, 0.84f, 1f, 0.86f);
            subTxt.SetUiText(subLabel);
            ProceduralUiKit.AddTextShadow(subTxt, 0.75f);

            return btn;
        }

        private static Button CreateFeaturedGachaCard(Transform parent, string name, string label, string subLabel, Font font, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(326, 108);

            var img = go.AddComponent<Image>();
            img.sprite = UiTheme.GetSoftRoundedPanelSprite(
                new Color(0.42f, 0.14f, 0.34f, 0.92f),
                new Color(0.14f, 0.06f, 0.22f, 0.96f),
                UiTheme.GoldBright, 26, 160, 2.0f);
            img.type = Image.Type.Sliced;

            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(onClick);
            go.AddComponent<UiButtonFx>();

            // 柔和斜向流光斜帶
            var slashGo = CreateUIObject("BannerSlash", go.transform);
            ProceduralUiKit.ApplyStretch(slashGo.GetComponent<RectTransform>(), new Vector2(0.06f, 0.05f), new Vector2(0.94f, 0.95f));
            var slashImg = slashGo.AddComponent<Image>();
            slashImg.sprite = UiTheme.GetDiagonalBannerSlashSprite(new Color(1f, 0.82f, 0.42f, 0.12f), new Color(1f, 0.88f, 0.56f, 0.28f));
            slashImg.raycastTarget = false;

            // 左側星光結晶圓徽
            var orbGlowGo = CreateUIObject("IconGlow", go.transform);
            var orbGlowRt = orbGlowGo.GetComponent<RectTransform>();
            orbGlowRt.anchorMin = orbGlowRt.anchorMax = new Vector2(0f, 0.5f);
            orbGlowRt.pivot = new Vector2(0.5f, 0.5f);
            orbGlowRt.anchoredPosition = new Vector2(52, 0);
            orbGlowRt.sizeDelta = new Vector2(92, 92);
            var orbGlowImg = orbGlowGo.AddComponent<Image>();
            orbGlowImg.sprite = UiTheme.GetRadialGlowSprite(new Color(1f, 0.78f, 0.46f, 0.50f));
            orbGlowImg.raycastTarget = false;

            var orbGo = CreateUIObject("NavIconBg", go.transform);
            var orbRt = orbGo.GetComponent<RectTransform>();
            orbRt.anchorMin = orbRt.anchorMax = new Vector2(0f, 0.5f);
            orbRt.pivot = new Vector2(0.5f, 0.5f);
            orbRt.anchoredPosition = new Vector2(52, 0);
            orbRt.sizeDelta = new Vector2(60, 60);
            var orbImg = orbGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(orbImg,
                new Color(0.68f, 0.22f, 0.48f, 0.96f),
                new Color(0.24f, 0.08f, 0.24f, 0.98f),
                UiTheme.GoldBright, new Color(1f, 0.94f, 0.76f, 0.60f), 96);
            orbImg.raycastTarget = false;

            Sprite iconSp = TryLoadIconSprite("icon_gacha");
            if (iconSp != null)
            {
                var icGo = CreateUIObject("NavIcon", go.transform);
                var icRt = icGo.GetComponent<RectTransform>();
                icRt.anchorMin = icRt.anchorMax = new Vector2(0f, 0.5f);
                icRt.pivot = new Vector2(0.5f, 0.5f);
                icRt.anchoredPosition = new Vector2(52, 0);
                icRt.sizeDelta = new Vector2(34, 34);
                var icImg = icGo.AddComponent<Image>();
                icImg.sprite = iconSp;
                icImg.preserveAspect = true;
                icImg.raycastTarget = false;
            }

            // 右上角內嵌帝金 UP! 膠囊
            var upGo = CreateUIObject("UpBadge", go.transform);
            var upRt = upGo.GetComponent<RectTransform>();
            upRt.anchorMin = upRt.anchorMax = new Vector2(1f, 1f);
            upRt.pivot = new Vector2(1f, 1f);
            upRt.anchoredPosition = new Vector2(-14, -10);
            upRt.sizeDelta = new Vector2(76, 22);
            var upImg = upGo.AddComponent<Image>();
            UiComponents.StylePill(upImg,
                new Color(1f, 0.90f, 0.46f, 1f),
                new Color(0.84f, 0.52f, 0.08f, 1f),
                new Color(1f, 0.98f, 0.84f, 0.95f), 22, 84, 1.4f);
            upImg.raycastTarget = false;
            var upTxtGo = CreateUIObject("Txt", upGo.transform);
            StretchFull(upTxtGo.GetComponent<RectTransform>());
            var upTxt = upTxtGo.AddComponent<Text>();
            upTxt.font = font;
            upTxt.fontSize = 12;
            upTxt.fontStyle = FontStyle.Bold;
            upTxt.alignment = TextAnchor.MiddleCenter;
            upTxt.color = new Color(0.18f, 0.08f, 0.02f, 1f);
            upTxt.SetUiText("loc:ui.gacha.pickup");
            upTxt.raycastTarget = false;

            var titleGo = CreateUIObject("Title", go.transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0.30f, 0.44f), new Vector2(0.94f, 0.78f));
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = font;
            titleTxt.fontSize = 24;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.MiddleLeft;
            titleTxt.color = UiTheme.GoldBright;
            titleTxt.SetUiText(label);
            titleTxt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(titleTxt, 0.95f);

            var subGo = CreateUIObject("SubTitle", go.transform);
            ProceduralUiKit.ApplyStretch(subGo.GetComponent<RectTransform>(), new Vector2(0.30f, 0.16f), new Vector2(0.94f, 0.44f));
            var subTxt = subGo.AddComponent<Text>();
            subTxt.font = font;
            subTxt.fontSize = 13;
            subTxt.alignment = TextAnchor.MiddleLeft;
            subTxt.color = new Color(1f, 0.88f, 0.95f, 0.86f);
            subTxt.SetUiText(subLabel);
            subTxt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(subTxt, 0.8f);

            return btn;
        }

        private static Button CreateCompactNavTile(Transform parent, string name, string label, Vector2 anchoredPos, Color accentBorder, Font font, UnityEngine.Events.UnityAction onClick, string iconName)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(158, 94);

            var img = go.AddComponent<Image>();
            img.sprite = UiTheme.GetSoftRoundedPanelSprite(
                new Color(0.09f, 0.14f, 0.24f, 0.76f),
                new Color(0.04f, 0.07f, 0.14f, 0.86f),
                new Color(accentBorder.r, accentBorder.g, accentBorder.b, 0.56f), 22, 144, 1.6f);
            img.type = Image.Type.Sliced;

            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(onClick);
            go.AddComponent<UiButtonFx>();

            // 上方置中圓形天體圖示徽章
            var orbGo = CreateUIObject("NavIconBg", go.transform);
            var orbRt = orbGo.GetComponent<RectTransform>();
            orbRt.anchorMin = orbRt.anchorMax = new Vector2(0.5f, 0.66f);
            orbRt.pivot = new Vector2(0.5f, 0.5f);
            orbRt.anchoredPosition = Vector2.zero;
            orbRt.sizeDelta = new Vector2(44, 44);
            var orbImg = orbGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(orbImg,
                new Color(0.14f, 0.21f, 0.36f, 0.90f),
                new Color(0.05f, 0.08f, 0.16f, 0.95f),
                accentBorder, new Color(1f, 1f, 1f, 0.35f), 80);
            orbImg.raycastTarget = false;

            Sprite iconSp = TryLoadIconSprite(iconName);
            if (iconSp != null)
            {
                var icGo = CreateUIObject("NavIcon", go.transform);
                var icRt = icGo.GetComponent<RectTransform>();
                icRt.anchorMin = icRt.anchorMax = new Vector2(0.5f, 0.66f);
                icRt.pivot = new Vector2(0.5f, 0.5f);
                icRt.anchoredPosition = Vector2.zero;
                icRt.sizeDelta = new Vector2(24, 24);
                var icImg = icGo.AddComponent<Image>();
                icImg.sprite = iconSp;
                icImg.preserveAspect = true;
                icImg.raycastTarget = false;
            }

            var titleGo = CreateUIObject("Title", go.transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.38f));
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = font;
            titleTxt.fontSize = 18;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.MiddleCenter;
            titleTxt.color = UiTheme.IvoryText;
            titleTxt.SetUiText(label);
            titleTxt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(titleTxt, 0.9f);

            return btn;
        }

        private static Button CreateAchievementDockPill(Transform parent, string name, string label, Vector2 anchoredPos, Font font, UnityEngine.Events.UnityAction onClick)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(168, 56);

            var img = go.AddComponent<Image>();
            UiComponents.StylePill(img,
                new Color(0.11f, 0.16f, 0.28f, 0.84f),
                new Color(0.05f, 0.08f, 0.16f, 0.92f),
                UiTheme.GoldHairline, 56, 176, 1.6f);

            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(onClick);
            go.AddComponent<UiButtonFx>();

            var orbGo = CreateUIObject("NavIconBg", go.transform);
            var orbRt = orbGo.GetComponent<RectTransform>();
            orbRt.anchorMin = orbRt.anchorMax = new Vector2(0f, 0.5f);
            orbRt.pivot = new Vector2(0.5f, 0.5f);
            orbRt.anchoredPosition = new Vector2(30, 0);
            orbRt.sizeDelta = new Vector2(38, 38);
            var orbImg = orbGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(orbImg,
                new Color(0.28f, 0.22f, 0.09f, 0.94f),
                new Color(0.08f, 0.06f, 0.04f, 0.96f),
                UiTheme.ChampagneGold, new Color(1f, 0.94f, 0.72f, 0.45f), 72);
            orbImg.raycastTarget = false;

            Sprite iconSp = TryLoadIconSprite("icon_achievement");
            if (iconSp != null)
            {
                var icGo = CreateUIObject("NavIcon", go.transform);
                var icRt = icGo.GetComponent<RectTransform>();
                icRt.anchorMin = icRt.anchorMax = new Vector2(0f, 0.5f);
                icRt.pivot = new Vector2(0.5f, 0.5f);
                icRt.anchoredPosition = new Vector2(30, 0);
                icRt.sizeDelta = new Vector2(22, 22);
                var icImg = icGo.AddComponent<Image>();
                icImg.sprite = iconSp;
                icImg.preserveAspect = true;
                icImg.raycastTarget = false;
            }

            var titleGo = CreateUIObject("Title", go.transform);
            ProceduralUiKit.ApplyStretch(titleGo.GetComponent<RectTransform>(), new Vector2(0.34f, 0.12f), new Vector2(0.92f, 0.88f));
            var titleTxt = titleGo.AddComponent<Text>();
            titleTxt.font = font;
            titleTxt.fontSize = 17;
            titleTxt.resizeTextForBestFit = true;
            titleTxt.resizeTextMinSize = 12;
            titleTxt.resizeTextMaxSize = 17;
            titleTxt.fontStyle = FontStyle.Bold;
            titleTxt.alignment = TextAnchor.MiddleLeft;
            titleTxt.color = UiTheme.GoldBright;
            titleTxt.SetUiText(label);
            titleTxt.raycastTarget = false;
            ProceduralUiKit.AddTextShadow(titleTxt, 0.9f);

            return btn;
        }

        #endregion

        #region 程序化紋理產生工具

        private static Sprite CreatePillSprite(int w, int h, Color fill, Color border)
        {
            return ProceduralUiKit.GetPillSprite(w, h, fill, border);
        }

        private static Sprite CreateCircleSprite(int size, Color fill, Color border, int borderWidth)
        {
            return ProceduralUiKit.GetCircleSprite(size, fill, border, borderWidth);
        }

        private static Sprite CreateGradientSprite(int w, int h, Color top, Color bottom, Color? border = null, int borderWidth = 0, int radius = 0)
        {
            return ProceduralUiKit.GetGradientSprite(w, h, top, bottom, border, borderWidth, radius);
        }

        private static Sprite CreateSpeechBubbleSprite(int w, int h, Color fill, Color border)
        {
            return ProceduralUiKit.GetSpeechBubbleSprite(w, h, fill, border);
        }

        private static Sprite CreateHoloRingSprite(int w, int h, Color color)
        {
            return ProceduralUiKit.GetHoloRingSprite(w, h, color);
        }

        private static Sprite CreateSilhouetteSprite(int w, int h)
        {
            return ProceduralUiKit.GetSilhouetteSprite(w, h);
        }

        public static Sprite TryLoadIconSprite(string iconName)
        {
            if (string.IsNullOrEmpty(iconName)) return null;
            return AssetService.ResolveStreamingSprite(
                $"ui_icon_{iconName}",
                new[] { $"UI/Icons/{iconName}.png" },
                new Vector2(0.5f, 0.5f),
                "[LobbyView]");
        }

        private static Sprite TryLoadCharacterSprite(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return null;
            if (charId.StartsWith("char/", StringComparison.Ordinal))
            {
                IReadOnlyList<string> mapped = AssetService.MapKeyToStreamingCandidates(charId, out Vector2 pivot);
                return AssetService.ResolveStreamingSprite($"portrait_{charId}", mapped, pivot, "[LobbyView]");
            }
            var candidates = new List<string>(4)
            {
                $"Portraits/{charId}_s1.png",
                $"Portraits/{charId}.png"
            };
            bool isBust = charId.Contains("bust");
            if (charId.Contains("sakura") || charId.Contains("18"))
            {
                candidates.Add($"Portraits/{(isBust ? "char18_sakura_bust.png" : "char18_sakura.png")}");
            }
            else if (charId.Contains("claire") || charId.Contains("01"))
            {
                candidates.Add($"Portraits/{(isBust ? "char01_claire_bust.png" : "char01_claire.png")}");
            }
            return AssetService.ResolveStreamingSprite(
                $"portrait_{charId}",
                candidates,
                new Vector2(0.5f, 0f),
                "[LobbyView]");
        }

        private static Sprite TryLoadSceneSprite(
            string sceneId,
            string variantName,
            IReadOnlyDictionary<string, Game.Domain.MasterData.SceneDef> scenes)
        {
            string resolvedScene = string.IsNullOrEmpty(sceneId) ? "scene_lobby_default" : sceneId;
            string resolvedVariant = string.IsNullOrEmpty(variantName) ? "day" : variantName;
            if (scenes != null && scenes.TryGetValue(resolvedScene, out var def) && def?.Variants != null
                && def.Variants.TryGetValue(resolvedVariant, out string variantKey) && !string.IsNullOrEmpty(variantKey))
            {
                var assets = GameServices.Assets;
                if (assets != null)
                {
                    Sprite loaded = assets.LoadSprite(variantKey);
                    if (loaded != null && loaded != assets.Placeholder) return loaded;
                }
                IReadOnlyList<string> mapped = AssetService.MapKeyToStreamingCandidates(variantKey, out Vector2 pivot);
                Sprite streaming = AssetService.ResolveStreamingSprite($"bg_{resolvedScene}_{resolvedVariant}", mapped, pivot, "[LobbyView]");
                if (streaming != null) return streaming;
            }

            bool isNight = string.Equals(resolvedVariant, "night", StringComparison.OrdinalIgnoreCase);
            if (resolvedScene == "scene_cafe")
            {
                return AssetService.ResolveStreamingSprite(
                    $"bg_scene_cafe_{resolvedVariant}",
                    isNight ? new[] { "Backgrounds/scene_cafe_night.png", "Backgrounds/scene_cafe.png" } : new[] { "Backgrounds/scene_cafe.png" },
                    new Vector2(0.5f, 0.5f),
                    "[LobbyView]");
            }
            return AssetService.ResolveStreamingSprite(
                $"bg_lobby_{resolvedVariant}",
                isNight ? new[] { "Backgrounds/lobby_night.png", "Backgrounds/lobby_default.png" } : new[] { "Backgrounds/lobby_default.png" },
                new Vector2(0.5f, 0.5f),
                "[LobbyView]");
        }

        private static Sprite TryLoadBackgroundSprite()
        {
            return AssetService.ResolveStreamingSprite(
                "bg_lobby_default",
                new[] { "Backgrounds/lobby_default.png" },
                new Vector2(0.5f, 0.5f),
                "[LobbyView]");
        }

        #endregion
    }
}
