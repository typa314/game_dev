#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using Game.Core;
using Game.Core.Assets;
using Game.Core.Audio;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using Game.Domain;
using Game.Domain.Events;
using Game.Domain.Portrait;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 全螢幕 ADV 劇情播放器畫面 (OPT-6 / ARCH-04)。
    /// 實作 IStoryView，包含全螢幕對話框、角色立繪/表情、選項分支、CG 全景、Backlog 歷史彈窗、
    /// 以及雙層劇情存讀檔 (StorySaveService) 介面。
    /// </summary>
    public sealed class StoryPlayerView : UnityScreenBase, IStoryView, IStoryCharacterOptionsView
    {
        private StoryPresenter _presenter;
        private StorySaveService _saveService;
        private bool _usesInstalledCore;
        private AudioService _playbackAudio;

        // UI 根節點
        private Image _bgImage;
        private Image _cgImage;
        private RectTransform _charContainer;
        private Dictionary<string, Image> _charImages = new Dictionary<string, Image>();
        private readonly Dictionary<string, StagedCharacter> _stagedCharacters = new Dictionary<string, StagedCharacter>(StringComparer.Ordinal);
        private string _currentBgmKey;

        // Live2D 立繪串接 (Task M3-1)
        private Live2DPortraitView _activeLive2DView;
        private readonly Dictionary<string, Live2DPortraitView> _charLive2DViews = new Dictionary<string, Live2DPortraitView>(StringComparer.OrdinalIgnoreCase);

        public Live2DPortraitView ActiveLive2DView => _activeLive2DView;

        public void BindLive2DCharacter(string characterId, Live2DPortraitView live2DView)
        {
            if (string.IsNullOrEmpty(characterId) || live2DView == null) return;
            _charLive2DViews[characterId] = live2DView;
            _activeLive2DView = live2DView;
        }

        public Live2DPortraitView GetLive2DView(string characterId)
        {
            if (string.IsNullOrEmpty(characterId)) return _activeLive2DView;
            if (_charLive2DViews.TryGetValue(characterId, out var view)) return view;
            return _activeLive2DView;
        }

        // 對話框面板
        private RectTransform _dialoguePanel;
        private Text _speakerText;
        private Text _dialogueText;
        private Text _continueCaret;
        private Button _advanceButton;

        // PlayMode 打字機逐字演出狀態（EditMode 下立即完整顯示，確保測試確定性）
        private string _fullDialogueRendered = string.Empty;
        private float _typingElapsed;
        private bool _isTyping;
        private int _lastTypedLength = -1;
        private const float TypewriterCharsPerSec = 44f;

        // 控制按鈕欄
        private Button _btnAuto;
        private Button _btnSkip;
        private Button _btnBacklog;
        private Button _btnHideUi;
        private Button _btnSave;
        private Button _btnLoad;
        private Button _btnExit;

        // 分支選項面板
        private RectTransform _optionsPanel;
        private List<Button> _optionButtons = new List<Button>();
        private List<Text> _optionLabels = new List<Text>();

        private GameCore _core;
        private GameCore _subscribedCore;
        public GameCore Core => _core;
        public void SetCoreForTesting(GameCore core)
        {
            _core = core;
            EnsureUiHierarchy();
        }

        // M3-6 分支拓樸圖與選項標記
        private RectTransform _branchGraphPanel;
        private Text _branchGraphTitle;
        private Text _branchGraphContentText;
        private Button _branchGraphCloseButton;
        private Button _btnBranchGraph;
        private readonly List<bool> _optionIsRead = new List<bool>();

        public bool IsBranchGraphModalOpen => _branchGraphPanel != null && _branchGraphPanel.gameObject.activeSelf;
        public StoryBranchGraph CurrentBranchGraph { get; private set; }
        public IReadOnlyList<bool> OptionIsRead => _optionIsRead;
        public bool IsOptionRead(int index) => index >= 0 && index < _optionIsRead.Count && _optionIsRead[index];

        // Backlog 歷史彈窗
        private RectTransform _backlogPanel;
        private Text _backlogContentText;
        private Button _backlogCloseButton;

        // 劇情存讀檔彈窗
        private SaveLoadModalView _saveLoadModalView;
        public SaveLoadModalView SaveLoadModal => _saveLoadModalView;
        public void SetSaveLoadModal(SaveLoadModalView modal) { _saveLoadModalView = modal; }

        // 公開屬性供測試驗證 (G3 品質閘門)
        public StoryPresenter Presenter => _presenter;
        public StorySaveService SaveService => _saveService;
        public void SetSaveService(StorySaveService saveService) { _saveService = saveService; }
        public MiniScript CurrentScript { get; private set; }
        public string CurrentScriptId { get; private set; } = string.Empty;
        public bool IsRecollectionMode { get; private set; }
        public string CurrentSpeaker { get; private set; } = string.Empty;
        public string CurrentDialogue { get; private set; } = string.Empty;
        public string CurrentBackground { get; private set; } = string.Empty;
        public string CurrentBackgroundVariant { get; private set; }
        public string BackgroundAssetKey { get; private set; }
        public string LastBackgroundAssetError { get; private set; }
        public string CgAssetKey { get; private set; }
        public string LastCgAssetError { get; private set; }
        public string CurrentCg { get; private set; } = string.Empty;
        public bool IsOptionsVisible { get; private set; }
        public bool IsUiVisible { get; private set; } = true;
        public bool IsBacklogOpen => _backlogPanel != null && _backlogPanel.gameObject.activeSelf;
        public IReadOnlyList<Button> OptionButtons => _optionButtons;
        public int OptionCount => _optionButtons.Count;
        public string LastError { get; private set; }

        private Action _onCompleted;
        private bool _completionInvoked;
        private Dictionary<string, double> _savedFlagsSnapshot;
        private bool _savedDirtySnapshot;

        public override string ScreenId => "StoryPlayerUI";

        public void Initialize(StoryPresenter presenter, StorySaveService saveService = null, GameCore core = null)
        {
            InitializeView(presenter, saveService, core);
            _presenter.Initialize();
        }

        private void InitializeView(StoryPresenter presenter, StorySaveService saveService, GameCore core = null)
        {
            if (_presenter != presenter) _presenter?.DetachView();
            _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
            _saveService = saveService;
            _core = core ?? _core ?? GameServices.Core;
            _usesInstalledCore = _core != null && ReferenceEquals(_core, GameServices.Core);
            _playbackAudio = GameServices.Audio;
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;
            UnregisterCoreEvents();
            if (_core != null)
            {
                _subscribedCore = _core;
                _subscribedCore.Bus.Subscribe(OnDomainEventChanged);
            }
            if (_saveLoadModalView == null)
                _saveLoadModalView = FindAnyObjectByType<SaveLoadModalView>(FindObjectsInactive.Include);
            _presenter.AttachView(this);

            EnsureUiHierarchy();
        }

        /// <summary>
        /// M2-3: 載入並播放指定劇本，支援回憶重播模式 (isRecollection) 與完成回呼。
        /// 回憶模式下自動備份並還原 Story.Flags，不寫入任何養成/好感/旗標變更。
        /// </summary>
        public bool LoadAndPlay(string scriptId, MiniScript script, GameCore core, bool isRecollection, Action onCompleted = null, StorySlot resumeSlot = null, bool navigate = true)
        {
            if (script == null || core == null) return false;

            _core = core;
            CurrentScript = script;
            CurrentScriptId = scriptId ?? string.Empty;
            IsRecollectionMode = isRecollection;
            _onCompleted = onCompleted;
            _completionInvoked = false;

            if (isRecollection && core.Player?.Story?.Flags != null)
            {
                _savedFlagsSnapshot = new Dictionary<string, double>(core.Player.Story.Flags);
                _savedDirtySnapshot = core.Dirty;
            }
            else
            {
                _savedFlagsSnapshot = null;
            }

            var runner = new MiniScriptRunner(script, core.Rating);
            var controller = new StoryPlaybackController(runner, core, isRecallMode: isRecollection);
            var presenter = new StoryPresenter(controller, GameServices.Localization);
            StoryCommandRegistry.Register(runner, core, presenter, isRecallMode: isRecollection,
                cgRatingResolver: id => ResolveCgAsset(id).Entry.Rating,
                cgAccessResolver: id =>
                {
                    var resolution = ResolveCgAsset(id);
                    if (!resolution.Allowed) LastCgAssetError = resolution.Reason;
                    return resolution.Allowed;
                });

            bool restoredSnapshot = false;
            if (resumeSlot != null)
            {
                var saves = _saveService ?? GameServices.StorySaves;
                if (saves == null || !saves.ApplyToRunner(resumeSlot, runner, script, out restoredSnapshot)) return false;
            }

            InitializeView(presenter, _saveService ?? GameServices.StorySaves, core);
            SetUiVisible(true);
            ApplyStaging(restoredSnapshot ? resumeSlot.Staging : new StoryStaging { Bgm = resumeSlot == null ? GameServices.Audio?.CurrentBgmKey : null });
            if (resumeSlot != null) presenter.InitializeFromSave();
            else presenter.Initialize();
            _completionInvoked = resumeSlot != null && runner.IsEnded;
            if (navigate && GameServices.Navigator != null)
            {
                if (!ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
                {
                    GameServices.Navigator.Push(this);
                }
            }
            else if (navigate)
            {
                gameObject.SetActive(true);
            }

            if (resumeSlot == null) presenter.Start("Start");
            if (resumeSlot == null) CheckAndHandleStoryCompletion();
            return true;
        }

        private void Awake()
        {
            EnsureUiHierarchy();
        }

        private void Update()
        {
            if (Application.isPlaying)
            {
                UpdateTypewriter();
                if (!IsOptionsVisible && !IsBacklogOpen && !IsBranchGraphModalOpen && IsUiVisible
                    && (GameServices.Navigator == null || ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
                    && (_saveLoadModalView == null || !_saveLoadModalView.gameObject.activeInHierarchy)
                    && (Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return)))
                {
                    Advance();
                }
            }
            CheckAndHandleStoryCompletion();
        }

        private void UpdateTypewriter()
        {
            if (!_isTyping || _dialogueText == null) return;
            if (_presenter != null && _presenter.IsFastForward)
            {
                FinishTypewriter();
                return;
            }

            _typingElapsed += Time.deltaTime * TypewriterCharsPerSec;
            int targetLen = Mathf.Clamp(Mathf.FloorToInt(_typingElapsed), 0, _fullDialogueRendered.Length);
            if (targetLen != _lastTypedLength)
            {
                _lastTypedLength = targetLen;
                _dialogueText.text = _fullDialogueRendered.Substring(0, targetLen);
            }

            if (targetLen >= _fullDialogueRendered.Length)
            {
                FinishTypewriter();
            }
        }

        private void FinishTypewriter()
        {
            _isTyping = false;
            _lastTypedLength = _fullDialogueRendered.Length;
            if (_dialogueText != null)
            {
                _dialogueText.text = _fullDialogueRendered;
            }
            if (_continueCaret != null)
            {
                _continueCaret.gameObject.SetActive(!string.IsNullOrEmpty(_fullDialogueRendered) && !IsOptionsVisible);
            }
            if (_activeLive2DView != null)
            {
                _activeLive2DView.SetLipSync(0f);
            }
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
            _presenter?.DetachView();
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
            if (!EnsureCurrentSession()) return;
            if (!string.IsNullOrEmpty(CurrentCg))
            {
                SetCg(CurrentCg);
            }
            if (!string.IsNullOrEmpty(CurrentBackground))
            {
                SetBackground(CurrentBackground, CurrentBackgroundVariant);
            }
            if (_stagedCharacters.Count > 0)
            {
                foreach (var character in new List<StagedCharacter>(_stagedCharacters.Values))
                {
                    ApplyCharacterAppearance(character);
                }
            }
        }

        private void OnEnable() => RefreshStoryConnection();

        private void OnDisable()
        {
            if (_isTyping) FinishTypewriter();
            _presenter?.DetachView();
            if (ReferenceEquals(_playbackAudio, GameServices.Audio)) _playbackAudio?.StopVoice();
            if (_activeLive2DView != null) _activeLive2DView.SetLipSync(0f);
        }

        public override void OnPush(object args) { base.OnPush(args); RefreshStoryConnection(); }
        public override void OnResume() { base.OnResume(); RefreshStoryConnection(); }

        private void RefreshStoryConnection()
        {
            if (!EnsureCurrentSession() || _presenter == null) return;
            _presenter.AttachView(this);
            _presenter.SetLocalization(_usesInstalledCore ? GameServices.Localization : _presenter.Localization);
            RefreshForRatingChange();
        }

        private bool EnsureCurrentSession()
        {
            if (!_usesInstalledCore || ReferenceEquals(_core, GameServices.Core)) return true;
            OnServicesClearing();
            return false;
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnregisterCoreEvents();
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            _saveService = null;
            _playbackAudio = null;
            _usesInstalledCore = false;
            CurrentScript = null;
            CurrentScriptId = string.Empty;
            _savedFlagsSnapshot = null;
            _onCompleted = null;
            _completionInvoked = false;
            IsRecollectionMode = false;
            LastError = null;
            LastCgAssetError = null;
            CurrentBranchGraph = null;
            _optionIsRead.Clear();
            ClearStagingVisuals();
            SetSpeaker(string.Empty);
            SetDialogue(string.Empty);
            HideOptions();
            SetUiVisible(true);
            _backlogContentText?.SetUiText(string.Empty);
            CloseBacklog();
            if (_branchGraphPanel != null) _branchGraphPanel.gameObject.SetActive(false);
            gameObject.SetActive(false);
        }

        private void EnsureUiHierarchy()
        {
            if (_bgImage != null) return;

            // 確保自身掛有 Canvas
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

            // 1. 背景層
            GameObject bgGo = ProceduralUiKit.CreateUiObject("Background", transform);
            RectTransform bgRt = bgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(bgRt);
            _bgImage = bgGo.AddComponent<Image>();
            _bgImage.color = new Color(0.05f, 0.05f, 0.08f, 1f);

            // 2. CG 全景層 (預設隱藏)
            GameObject cgGo = ProceduralUiKit.CreateUiObject("CgLayer", transform);
            RectTransform cgRt = cgGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(cgRt);
            _cgImage = cgGo.AddComponent<Image>();
            _cgImage.gameObject.SetActive(false);

            // 3. 角色立繪層
            GameObject charContainerGo = ProceduralUiKit.CreateUiObject("CharContainer", transform);
            _charContainer = charContainerGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(_charContainer);

            // 4. 全螢幕推進點擊熱區
            GameObject advHitGo = ProceduralUiKit.CreateUiObject("AdvanceHitArea", transform);
            RectTransform advRt = advHitGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(advRt);
            _advanceButton = advHitGo.AddComponent<Button>();
            Image hitImg = advHitGo.AddComponent<Image>();
            hitImg.color = Color.clear;
            _advanceButton.onClick.AddListener(Advance);

            // 5. 對話框面板 (一線電影感 ADV 黑曜石對話條 + 底部暗角漸層)
            UiComponents.AddVerticalScrim(transform, new Vector2(0f, 0f), new Vector2(1f, 0.36f),
                new Color(0.015f, 0.025f, 0.055f, 0f), new Color(0.015f, 0.025f, 0.055f, 0.86f), "DialogueBottomScrim");

            GameObject dialGo = ProceduralUiKit.CreateUiObject("DialoguePanel", transform);
            _dialoguePanel = dialGo.GetComponent<RectTransform>();
            _dialoguePanel.anchorMin = new Vector2(0.075f, 0.036f);
            _dialoguePanel.anchorMax = new Vector2(0.925f, 0.258f);
            _dialoguePanel.offsetMin = Vector2.zero;
            _dialoguePanel.offsetMax = Vector2.zero;

            Image dialBg = dialGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(dialBg, UiTheme.GoldHairline, 32, 0.80f);
            UiComponents.AddDiamondDivider(_dialoguePanel, new Vector2(0.34f, 0.965f), new Vector2(0.66f, 1.015f), UiTheme.ChampagneGold, "TopOrnament");

            // 懸浮圓弧香檳金說話者膠囊名牌（架在柔霧圓角對話雲左上緣）
            GameObject namePlateGo = ProceduralUiKit.CreateUiObject("SpeakerPlate", _dialoguePanel);
            ProceduralUiKit.ApplyStretch(namePlateGo.GetComponent<RectTransform>(), new Vector2(0.022f, 0.80f), new Vector2(0.24f, 1.07f));
            UiComponents.StylePill(namePlateGo.AddComponent<Image>(),
                new Color(0.16f, 0.18f, 0.28f, 0.96f),
                new Color(0.06f, 0.08f, 0.16f, 0.98f),
                UiTheme.ChampagneGold, 58, 320, 2.0f);

            // 說話者名字標籤
            _speakerText = CreateLabel(_dialoguePanel, "SpeakerText", "loc:ui.story.narrator", new Vector2(0.044f, 0.80f), new Vector2(0.22f, 1.07f), 24, UiTheme.GoldBright, TextAnchor.MiddleCenter);
            _speakerText.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_speakerText, 0.95f);

            // 台詞文字
            _dialogueText = CreateLabel(_dialoguePanel, "DialogueText", "", new Vector2(0.038f, 0.14f), new Vector2(0.935f, 0.72f), 25, UiTheme.IvoryText, TextAnchor.UpperLeft);
            _dialogueText.lineSpacing = 1.42f;
            ProceduralUiKit.AddTextShadow(_dialogueText, 0.92f);

            // 右下角脈動金色繼續指示箭頭 ▼
            _continueCaret = CreateLabel(_dialoguePanel, "ContinueCaret", "▼", new Vector2(0.935f, 0.08f), new Vector2(0.980f, 0.28f), 22, UiTheme.GoldBright, TextAnchor.MiddleCenter);
            _continueCaret.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_continueCaret, 0.95f);
            _continueCaret.gameObject.AddComponent<UiPulseGlow>();
            _continueCaret.gameObject.SetActive(false);

            // 6. 控制按鈕欄（移至右上角極簡浮動列，完全不遮擋角色立繪！）
            BuildControlToolbar();

            // 7. 分支選項面板
            GameObject optGo = ProceduralUiKit.CreateUiObject("OptionsPanel", transform);
            _optionsPanel = optGo.GetComponent<RectTransform>();
            _optionsPanel.anchorMin = new Vector2(0.22f, 0.34f);
            _optionsPanel.anchorMax = new Vector2(0.78f, 0.74f);
            _optionsPanel.offsetMin = Vector2.zero;
            _optionsPanel.offsetMax = Vector2.zero;
            _optionsPanel.gameObject.SetActive(false);

            // 8. Backlog 歷史彈窗
            BuildBacklogPanel();

            // 9. 分支拓樸圖彈窗 (M3-6)
            BuildBranchGraphPanel();
        }

        private void BuildControlToolbar()
        {
            GameObject barGo = ProceduralUiKit.CreateUiObject("ControlToolbar", transform);
            RectTransform barRt = barGo.GetComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.45f, 0.928f);
            barRt.anchorMax = new Vector2(0.978f, 0.978f);
            barRt.offsetMin = Vector2.zero;
            barRt.offsetMax = Vector2.zero;

            string[] btnTitles = new string[] { "AUTO", "SKIP", "LOG", "FLOW", "HIDE", "SAVE", "LOAD", "EXIT" };
            string[] btnKeys = { "ui.story.auto", "ui.story.skip", "ui.story.log", "ui.story.flow", "ui.story.hide", "ui.story.save", "ui.story.load", "ui.story.exit" };
            Button[] btnTargets = new Button[8];

            float btnWidthNorm = 1.0f / btnTitles.Length;
            for (int i = 0; i < btnTitles.Length; i++)
            {
                int idx = i;
                float xMin = i * btnWidthNorm + 0.006f;
                float xMax = (i + 1) * btnWidthNorm - 0.006f;

                GameObject bGo = ProceduralUiKit.CreateUiObject("Btn_" + btnTitles[i], barRt);
                RectTransform bRt = bGo.GetComponent<RectTransform>();
                bRt.anchorMin = new Vector2(xMin, 0.06f);
                bRt.anchorMax = new Vector2(xMax, 0.94f);
                bRt.offsetMin = Vector2.zero;
                bRt.offsetMax = Vector2.zero;

                bGo.AddComponent<Image>();
                Button btn = bGo.AddComponent<Button>();
                UiComponents.StyleBlade(btn, i == 7 ? UiTheme.BladeStyle.CrimsonDanger : UiTheme.BladeStyle.ObsidianGlass, 10);
                btnTargets[i] = btn;

                Text lbl = CreateLabel(bRt, "Label", "loc:" + btnKeys[i], Vector2.zero, Vector2.one, 15, UiTheme.IvoryText, TextAnchor.MiddleCenter);
                lbl.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(lbl);
            }

            _btnAuto = btnTargets[0];
            _btnSkip = btnTargets[1];
            _btnBacklog = btnTargets[2];
            _btnBranchGraph = btnTargets[3];
            _btnHideUi = btnTargets[4];
            _btnSave = btnTargets[5];
            _btnLoad = btnTargets[6];
            _btnExit = btnTargets[7];

            _btnAuto.onClick.AddListener(ToggleAutoPlay);
            _btnSkip.onClick.AddListener(() => SetFastForward(!(_presenter?.IsFastForward ?? false)));
            _btnBacklog.onClick.AddListener(OpenBacklog);
            _btnBranchGraph.onClick.AddListener(OpenBranchGraphModal);
            _btnHideUi.onClick.AddListener(ToggleHideUi);
            _btnSave.onClick.AddListener(OpenSaveModal);
            _btnLoad.onClick.AddListener(OpenLoadModal);
            _btnExit.onClick.AddListener(ExitStory);
        }

        private void BuildBacklogPanel()
        {
            GameObject go = ProceduralUiKit.CreateUiObject("BacklogModal", transform);
            _backlogPanel = go.GetComponent<RectTransform>();
            _backlogPanel.anchorMin = new Vector2(0.10f, 0.10f);
            _backlogPanel.anchorMax = new Vector2(0.90f, 0.90f);
            _backlogPanel.offsetMin = Vector2.zero;
            _backlogPanel.offsetMax = Vector2.zero;

            Image bg = go.AddComponent<Image>();
            UiComponents.StyleEditorialCard(bg, goldAccent: true, alphaBoost: 0.98f);

            Text backlogTitle = CreateLabel(_backlogPanel, "Title", "loc:ui.story.backlog", new Vector2(0.05f, 0.90f), new Vector2(0.80f, 0.98f), 20, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            backlogTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(backlogTitle, 0.92f);
            UiComponents.AddDiamondDivider(_backlogPanel, new Vector2(0.05f, 0.885f), new Vector2(0.95f, 0.902f), UiTheme.ChampagneGold, "BacklogDivider");

            _backlogContentText = CreateLabel(_backlogPanel, "Content", "", new Vector2(0.06f, 0.12f), new Vector2(0.94f, 0.86f), 15, UiTheme.IvoryText, TextAnchor.UpperLeft);

            // 關閉按鈕
            GameObject closeGo = ProceduralUiKit.CreateUiObject("CloseBtn", _backlogPanel);
            RectTransform cRt = closeGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.85f, 0.91f);
            cRt.anchorMax = new Vector2(0.96f, 0.97f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            Image cImg = closeGo.AddComponent<Image>();
            _backlogCloseButton = closeGo.AddComponent<Button>();
            UiComponents.StyleBlade(_backlogCloseButton, UiTheme.BladeStyle.CrimsonDanger, 8);
            _backlogCloseButton.onClick.AddListener(CloseBacklog);
            CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 12, Color.white, TextAnchor.MiddleCenter);

            _backlogPanel.gameObject.SetActive(false);
        }

        private void BuildBranchGraphPanel()
        {
            GameObject go = ProceduralUiKit.CreateUiObject("BranchGraphModal", transform);
            _branchGraphPanel = go.GetComponent<RectTransform>();
            _branchGraphPanel.anchorMin = new Vector2(0.10f, 0.10f);
            _branchGraphPanel.anchorMax = new Vector2(0.90f, 0.90f);
            _branchGraphPanel.offsetMin = Vector2.zero;
            _branchGraphPanel.offsetMax = Vector2.zero;

            Image bg = go.AddComponent<Image>();
            UiComponents.StyleEditorialCard(bg, goldAccent: true, alphaBoost: 0.98f);

            _branchGraphTitle = CreateLabel(_branchGraphPanel, "Title", "loc:ui.story.flowchart", new Vector2(0.05f, 0.90f), new Vector2(0.80f, 0.98f), 20, UiTheme.TacticalCyan, TextAnchor.MiddleLeft);
            _branchGraphTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_branchGraphTitle, 0.92f);
            UiComponents.AddDiamondDivider(_branchGraphPanel, new Vector2(0.05f, 0.885f), new Vector2(0.95f, 0.902f), UiTheme.TacticalCyan, "BranchGraphDivider");

            _branchGraphContentText = CreateLabel(_branchGraphPanel, "Content", "", new Vector2(0.06f, 0.12f), new Vector2(0.94f, 0.86f), 15, UiTheme.IvoryText, TextAnchor.UpperLeft);

            // 關閉按鈕
            GameObject closeGo = ProceduralUiKit.CreateUiObject("CloseBtn", _branchGraphPanel);
            RectTransform cRt = closeGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.85f, 0.91f);
            cRt.anchorMax = new Vector2(0.96f, 0.97f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            Image cImg = closeGo.AddComponent<Image>();
            _branchGraphCloseButton = closeGo.AddComponent<Button>();
            UiComponents.StyleBlade(_branchGraphCloseButton, UiTheme.BladeStyle.CrimsonDanger, 8);
            _branchGraphCloseButton.onClick.AddListener(CloseBranchGraphModal);
            CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 12, Color.white, TextAnchor.MiddleCenter);

            _branchGraphPanel.gameObject.SetActive(false);
        }

        public void OpenBranchGraphModal()
        {
            if (_branchGraphPanel == null) return;
            var readNodes = _core?.Player?.Story?.ReadNodes;
            var endings = _core?.Player?.Endings;

            CurrentBranchGraph = StoryBranchGraphBuilder.Build(CurrentScript, readNodes, endings);

            int visited = CurrentBranchGraph.VisitedNodes;
            int total = CurrentBranchGraph.TotalNodes;
            if (_branchGraphTitle != null)
            {
                _branchGraphTitle.SetLocalized("ui.story.flow_progress", visited, total);
            }

            if (_branchGraphContentText != null)
                _branchGraphContentText.SetLocalizedRenderer(loc => Game.Core.Story.StoryGraphTextFormatter.Render(CurrentBranchGraph, loc));

            _branchGraphPanel.gameObject.SetActive(true);
        }

        public void CloseBranchGraphModal()
        {
            if (_branchGraphPanel != null)
            {
                _branchGraphPanel.gameObject.SetActive(false);
            }
        }


        // =========================================================================================
        // 操作與控制方法
        // =========================================================================================

        public void Advance()
        {
            if (!EnsureCurrentSession()) return;
            if (IsBacklogOpen)
            {
                CloseBacklog();
                return;
            }

            if (!IsUiVisible)
            {
                ToggleHideUi();
                return;
            }

            if (Application.isPlaying && _isTyping)
            {
                FinishTypewriter();
                return;
            }

            if (Application.isPlaying)
            {
                GameServices.Audio?.PlaySe("se/ui_click");
            }

            if (_presenter != null)
            {
                _presenter.Advance();
                CheckAndHandleStoryCompletion();
            }
        }

        public void ChooseOption(int index)
        {
            if (!EnsureCurrentSession()) return;
            if (_presenter != null && index >= 0)
            {
                if (Application.isPlaying)
                {
                    GameServices.Audio?.PlaySe("se/ui_confirm");
                }
                _presenter.ChooseOption(index);
                CheckAndHandleStoryCompletion();
            }
        }

        public void ToggleAutoPlay()
        {
            _presenter?.ToggleAutoPlay();
        }

        public void SetFastForward(bool enabled)
        {
            _presenter?.SetFastForward(enabled);
        }

        public void ToggleHideUi()
        {
            IsUiVisible = !IsUiVisible;
            SetUiVisible(IsUiVisible);
        }

        public void OpenBacklog()
        {
            if (_backlogPanel != null)
            {
                _backlogPanel.gameObject.SetActive(true);
            }
        }

        public void CloseBacklog()
        {
            if (_backlogPanel != null)
            {
                _backlogPanel.gameObject.SetActive(false);
            }
        }

        public StorySlot SaveSlot(string slotId, string memo = null)
        {
            if (!EnsureCurrentSession()) return null;
            if (_saveService == null || _presenter?.Runner == null) return null;
            return _saveService.Save(slotId, _presenter.Runner, staging: CaptureStaging(), memo: memo, scriptId: CurrentScriptId);
        }

        public StoryStaging CaptureStaging()
        {
            var staging = new StoryStaging
            {
                Background = CurrentBackground,
                BackgroundVariant = CurrentBackgroundVariant,
                Bgm = GameServices.Audio != null ? GameServices.Audio.CurrentBgmKey : _currentBgmKey,
                Cg = CurrentCg,
                LastSpeaker = _presenter != null ? _presenter.DisplayedSpeakerKey : CurrentSpeaker,
                LastText = _presenter != null ? _presenter.DisplayedTextKey : CurrentDialogue
            };
            foreach (var character in _stagedCharacters.Values) staging.Characters.Add(character.Copy());
            if (_presenter?.Backlog != null)
            {
                foreach (var entry in _presenter.Backlog)
                {
                    if (entry != null)
                    {
                        staging.Backlog.Add(new StagedBacklogEntry
                        {
                            Speaker = entry.Speaker,
                            TextKey = entry.TextKey,
                            VoiceId = entry.VoiceId
                        });
                    }
                }
            }
            return staging;
        }

        public void ApplyStaging(StoryStaging staging)
        {
            var saved = staging?.Copy() ?? new StoryStaging();
            ClearStagingVisuals();
            SetBackground(saved.Background, saved.BackgroundVariant);
            if (!string.IsNullOrEmpty(saved.Cg)) SetCg(saved.Cg);
            _currentBgmKey = saved.Bgm;
            if (string.IsNullOrEmpty(saved.Bgm)) GameServices.Audio?.StopBgm();
            else GameServices.Audio?.PlayBgm(saved.Bgm);
            GameServices.Audio?.StopVoice();
            foreach (var character in saved.Characters)
            {
                if (string.IsNullOrEmpty(character.Char)) continue;
                SetCharacterVisible(character.Char, true);
                _stagedCharacters[character.Char] = character.Copy();
                ApplyCharacterAppearance(_stagedCharacters[character.Char]);
            }
            if (_presenter != null)
            {
                var restoredBacklog = new List<BacklogEntry>();
                if (saved.Backlog != null)
                {
                    foreach (var entry in saved.Backlog)
                    {
                        if (entry != null && !string.IsNullOrEmpty(entry.TextKey))
                        {
                            restoredBacklog.Add(new BacklogEntry(entry.Speaker, entry.TextKey, entry.VoiceId));
                        }
                    }
                }
                _presenter.RestoreHistory(restoredBacklog, saved.LastSpeaker, saved.LastText);
            }
            else if (!string.IsNullOrEmpty(saved.LastSpeaker) || !string.IsNullOrEmpty(saved.LastText))
            {
                SetSpeaker(saved.LastSpeaker ?? string.Empty);
                SetDialogue(saved.LastText ?? string.Empty);
            }
        }

        private void ClearStagingVisuals()
        {
            foreach (var image in _charImages.Values) if (image != null) image.gameObject.SetActive(false);
            foreach (var live2D in _charLive2DViews.Values)
                if (live2D != null) { live2D.SetLipSync(0f); live2D.gameObject.SetActive(false); }
            _stagedCharacters.Clear();
            SetCg(null);
            SetBackground(null, null);
            _currentBgmKey = null;
            if (_activeLive2DView != null) _activeLive2DView.SetLipSync(0f);
            _activeLive2DView = null;
        }

        public bool RestoreSlot(StorySlot slot, MiniScript script, StorySaveService saveService = null)
        {
            if (!EnsureCurrentSession()) return false;
            var saves = saveService ?? _saveService;
            if (saves == null || _presenter?.Runner == null || script == null || slot == null) return false;
            if (!string.IsNullOrEmpty(slot.ScriptId) && !string.IsNullOrEmpty(CurrentScriptId) && slot.ScriptId != CurrentScriptId) return false;
            if (!saves.ApplyToRunner(slot, _presenter.Runner, script, out bool restoredSnapshot)) return false;
            ApplyStaging(restoredSnapshot ? slot.Staging : null);
            _presenter.InitializeFromSave();
            _completionInvoked = _presenter.Runner.IsEnded;
            return true;
        }

        public void OpenSaveModal()
        {
            if (_saveLoadModalView != null)
            {
                _saveLoadModalView.Open(SaveLoadModalView.ModalMode.Save, this, _saveService, CurrentScript);
            }
            else
            {
                SaveSlot("slot_001", "loc:ui.save.memo_quick");
            }
        }

        public void OpenLoadModal()
        {
            if (_saveLoadModalView != null)
            {
                _saveLoadModalView.Open(SaveLoadModalView.ModalMode.Load, this, _saveService, CurrentScript);
            }
        }

        public bool LoadSlot(string slotId, MiniScript script)
        {
            if (_saveService == null || _presenter?.Runner == null || script == null) return false;
            StorySlot slot = _saveService.Load(slotId);
            if (slot == null) return false;

            return RestoreSlot(slot, script);
        }

        public void ExitStory()
        {
            RestoreRecollectionSnapshotIfNeeded();
            GameServices.Navigator?.Pop();
        }

        private void CheckAndHandleStoryCompletion()
        {
            if (_presenter?.Runner == null || !_presenter.Runner.IsEnded) return;
            RestoreRecollectionSnapshotIfNeeded();
            if (!_completionInvoked)
            {
                _completionInvoked = true;
                _onCompleted?.Invoke();
            }
        }

        private void RestoreRecollectionSnapshotIfNeeded()
        {
            if (!IsRecollectionMode || _savedFlagsSnapshot == null || _presenter?.Core?.Player?.Story == null) return;
            var flags = _presenter.Core.Player.Story.Flags;
            flags.Clear();
            foreach (var kvp in _savedFlagsSnapshot)
            {
                flags[kvp.Key] = kvp.Value;
            }
            _presenter.Core.Dirty = _savedDirtySnapshot;
        }

        public override bool OnBackRequested()
        {
            if (IsBacklogOpen)
            {
                CloseBacklog();
                return true;
            }
            if (!IsUiVisible)
            {
                ToggleHideUi();
                return true;
            }
            return false;
        }

        // =========================================================================================
        // IStoryView 介面實作
        // =========================================================================================

        public void SetSpeaker(string name)
        {
            CurrentSpeaker = name ?? string.Empty;
            if (_speakerText != null)
            {
                _speakerText.SetUiText(CurrentSpeaker);
            }
        }

        private void OnDialogueRelocalized()
        {
            if (_dialogueText == null) return;
            _fullDialogueRendered = _dialogueText.text ?? string.Empty;
            if (_isTyping)
            {
                FinishTypewriter();
            }
            else if (_continueCaret != null)
            {
                _continueCaret.gameObject.SetActive(!string.IsNullOrEmpty(_fullDialogueRendered) && !IsOptionsVisible);
            }
        }

        public void SetDialogue(string textKey)
        {
            CurrentDialogue = textKey ?? string.Empty;
            _isTyping = false;
            if (_dialogueText != null)
            {
                if (CurrentDialogue.StartsWith("loc:", StringComparison.OrdinalIgnoreCase))
                {
                    string normKey = Game.Core.Localization.LocalizationService.NormalizeKey(CurrentDialogue);
                    _dialogueText.SetLocalizedRenderer(loc => loc.Get(normKey), OnDialogueRelocalized);
                }
                else
                {
                    _dialogueText.SetUiText(CurrentDialogue);
                }
                _fullDialogueRendered = _dialogueText.text ?? string.Empty;
            }
            else
            {
                _fullDialogueRendered = string.Empty;
            }

            bool useTypewriter = Application.isPlaying
                && _dialogueText != null
                && !string.IsNullOrEmpty(_fullDialogueRendered)
                && !(_presenter != null && _presenter.IsFastForward);

            if (useTypewriter)
            {
                _isTyping = true;
                _typingElapsed = 0f;
                _lastTypedLength = 0;
                _dialogueText.text = string.Empty;
                if (_continueCaret != null) _continueCaret.gameObject.SetActive(false);
            }
            else
            {
                _isTyping = false;
                _lastTypedLength = _fullDialogueRendered.Length;
                if (_continueCaret != null)
                {
                    _continueCaret.gameObject.SetActive(!string.IsNullOrEmpty(_fullDialogueRendered) && !IsOptionsVisible);
                }
            }

            if (_activeLive2DView != null)
            {
                _activeLive2DView.SetLipSync(!string.IsNullOrEmpty(CurrentDialogue) ? 0.6f : 0f);
            }
        }

        public void ShowOptions(IReadOnlyList<string> optionKeys)
        {
            IsOptionsVisible = true;
            if (_continueCaret != null) _continueCaret.gameObject.SetActive(false);
            if (_optionsPanel == null) return;

            _optionsPanel.gameObject.SetActive(true);
            _optionIsRead.Clear();

            int count = optionKeys != null ? optionKeys.Count : 0;
            while (_optionButtons.Count < count)
            {
                int btnIndex = _optionButtons.Count;
                GameObject btnGo = ProceduralUiKit.CreateUiObject("OptionBtn_" + btnIndex, _optionsPanel);
                RectTransform bRt = btnGo.GetComponent<RectTransform>();
                btnGo.AddComponent<Image>();
                Button btn = btnGo.AddComponent<Button>();
                UiComponents.StyleBlade(btn, UiTheme.BladeStyle.ObsidianGlass, 12);
                UiComponents.AddLeftAccentStrip(btnGo.transform, UiTheme.ChampagneGold, 4f, 10f);
                btn.onClick.AddListener(() => ChooseOption(btnIndex));

                Text lbl = CreateLabel(bRt, "Label", "", Vector2.zero, Vector2.one, 21, Color.white, TextAnchor.MiddleCenter);
                lbl.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(lbl);

                _optionButtons.Add(btn);
                _optionLabels.Add(lbl);
            }

            var currentOpts = _presenter?.Runner?.CurrentOptions;
            var readNodes = _core?.Player?.Story?.ReadNodes;

            float normH = 1.0f / Math.Max(1, count);
            for (int i = 0; i < _optionButtons.Count; i++)
            {
                if (i < count)
                {
                    _optionButtons[i].gameObject.SetActive(true);
                    string optText = optionKeys[i];
                    bool isRead = false;

                    if (currentOpts != null && i < currentOpts.Count)
                    {
                        string targetNode = currentOpts[i].TargetNode;
                        if (!string.IsNullOrEmpty(targetNode) && readNodes != null && readNodes.Contains(targetNode))
                        {
                            isRead = true;
                        }
                    }

                    _optionIsRead.Add(isRead);
                    _optionLabels[i].SetUiText(isRead ? "✓ " + optText : optText);

                    RectTransform rt = _optionButtons[i].GetComponent<RectTransform>();
                    float yMin = 1.0f - (i + 1) * normH + 0.03f;
                    float yMax = 1.0f - i * normH - 0.03f;
                    rt.anchorMin = new Vector2(0.05f, yMin);
                    rt.anchorMax = new Vector2(0.95f, yMax);
                    rt.offsetMin = Vector2.zero;
                    rt.offsetMax = Vector2.zero;
                }
                else
                {
                    _optionButtons[i].gameObject.SetActive(false);
                }
            }
        }

        public void HideOptions()
        {
            IsOptionsVisible = false;
            if (_optionsPanel != null)
            {
                _optionsPanel.gameObject.SetActive(false);
            }
        }

        public void SetBackground(string bgId, string variant)
        {
            CurrentBackground = bgId;
            CurrentBackgroundVariant = variant;
            BackgroundAssetKey = null;
            LastBackgroundAssetError = null;
            if (_bgImage == null) return;
            _bgImage.sprite = null;
            _bgImage.color = new Color(.12f, .12f, .15f, 1f);
            _bgImage.preserveAspect = false;
            _bgImage.gameObject.SetActive(!string.IsNullOrEmpty(bgId));
            if (string.IsNullOrEmpty(bgId)) return;
            var core = _core ?? GameServices.Core;
            var assets = GameServices.Assets;
            var resolution = StoryVisualAssetResolver.Background(core?.Master, core?.Rating ?? GameServices.Rating,
                assets?.Catalog, bgId, variant, out string resolvedVariant);
            if (resolution.Allowed && assets != null && assets.Rating != null && resolution.Entry != null && !assets.Rating.Allows(resolution.Entry.Rating))
            {
                resolution.Allowed = false;
                resolution.Reason = "AssetServiceRatingDisallowed";
            }
            CurrentBackgroundVariant = resolvedVariant;
            BackgroundAssetKey = resolution.Key;
            LastBackgroundAssetError = resolution.Allowed ? null : resolution.Reason;
            if (assets == null) return;
            _bgImage.sprite = resolution.Allowed && !resolution.IsPlaceholder ? assets.LoadSprite(resolution.Key) : assets.Placeholder;
            _bgImage.color = Color.white;
            if (resolution.Allowed && _bgImage.sprite == assets.Placeholder)
                LastBackgroundAssetError = resolution.IsPlaceholder ? "ManifestPlaceholder" : "SpriteUnavailable";
        }

        public void SetCharacterVisible(string characterId, bool visible)
        {
            if (string.IsNullOrEmpty(characterId) || _charContainer == null) return;
            if (visible)
            {
                if (!_stagedCharacters.ContainsKey(characterId)) _stagedCharacters[characterId] = new StagedCharacter { Char = characterId };
            }
            else _stagedCharacters.Remove(characterId);

            if (_charLive2DViews.TryGetValue(characterId, out var boundView) && boundView != null)
            {
                boundView.gameObject.SetActive(visible);
                if (visible) _activeLive2DView = boundView;
                else if (_activeLive2DView == boundView) _activeLive2DView = null;
            }

            if (!_charImages.TryGetValue(characterId, out Image img))
            {
                if (!visible) return;
                GameObject cGo = ProceduralUiKit.CreateUiObject("Char_" + characterId, _charContainer);
                RectTransform cRt = cGo.GetComponent<RectTransform>();
                cRt.anchorMin = new Vector2(0.25f, 0.05f);
                cRt.anchorMax = new Vector2(0.75f, 0.95f);
                cRt.offsetMin = Vector2.zero;
                cRt.offsetMax = Vector2.zero;
                img = cGo.AddComponent<Image>();
                img.color = Color.white;
                cGo.AddComponent<UiHeroBreather>();
                _charImages[characterId] = img;
            }

            img.gameObject.SetActive(visible);
        }

        public void SetCharacterOptions(string characterId, IReadOnlyList<string> options)
        {
            if (string.IsNullOrEmpty(characterId) || !_stagedCharacters.TryGetValue(characterId, out var character)) return;
            character.Position = ReadCharacterOption(options, "at");
            character.Expression = ReadCharacterOption(options, "expr");
            character.ForcedCostume = ReadCharacterOption(options, "costume");
            character.Pose = ReadCharacterOption(options, "pose");
            character.Motion = ReadCharacterOption(options, "motion");
            ApplyCharacterAppearance(character);
        }

        private static string ReadCharacterOption(IReadOnlyList<string> options, string name)
        {
            if (options == null) return null;
            string prefix = name + "=";
            foreach (var option in options)
                if (option != null && option.StartsWith(prefix, StringComparison.Ordinal)) return option.Substring(prefix.Length);
            return null;
        }

        private void ApplyCharacterAppearance(StagedCharacter character)
        {
            if (!_charImages.TryGetValue(character.Char, out var image)) return;
            float center = character.Position == "left" ? .25f : character.Position == "right" ? .75f : .5f;
            image.rectTransform.anchorMin = new Vector2(center - .25f, .05f);
            image.rectTransform.anchorMax = new Vector2(center + .25f, .95f);
            image.sprite = null;
            Game.Domain.Portrait.ResolvedPortrait portrait = null;
            if (_core?.Master != null && _core.Player != null && _core.Rating != null)
            {
                portrait = PortraitResolver.Resolve(_core.Master, _core.Player, _core.Rating, character.Char, character.ForcedCostume);
                if (!string.IsNullOrEmpty(portrait.Art?.Stand) && GameServices.Assets != null)
                    image.sprite = ResolveStaticPortraitSprite(GameServices.Assets, portrait.Art.Stand, character.Expression);
            }
            image.color = image.sprite != null ? Color.white : Color.clear;
            image.preserveAspect = true;
            if (_charLive2DViews.TryGetValue(character.Char, out var live2D) && live2D != null)
            {
                if (live2D.transform is RectTransform live2DRect)
                {
                    live2DRect.anchorMin = image.rectTransform.anchorMin;
                    live2DRect.anchorMax = image.rectTransform.anchorMax;
                }
                bool hasAllowedArt = portrait == null || portrait.Art != null;
                bool costumeMatches = hasAllowedArt && (string.IsNullOrEmpty(character.ForcedCostume) || live2D.CurrentPortrait?.Costume == character.ForcedCostume);
                live2D.gameObject.SetActive(costumeMatches);
                image.enabled = !costumeMatches;
                if (!costumeMatches && _activeLive2DView == live2D) _activeLive2DView = null;
                if (costumeMatches)
                {
                    live2D.SetExpression(string.IsNullOrEmpty(character.Expression) ? "neutral" : character.Expression);
                    if (!string.IsNullOrEmpty(character.Motion)) live2D.PlayMotion(character.Motion);
                }
            }
            else image.enabled = true;
        }

        public void SetCharacterExpression(string characterId, string expression)
        {
            if (!string.IsNullOrEmpty(characterId) && _stagedCharacters.TryGetValue(characterId, out var character))
            {
                character.Expression = expression;
                ApplyCharacterAppearance(character);
                return;
            }
            Live2DPortraitView l2d = GetLive2DView(characterId);
            if (l2d != null)
            {
                l2d.SetExpression(expression);
            }
        }

        private static Sprite ResolveStaticPortraitSprite(AssetService assets, string standKey, string expression)
        {
            if (assets == null || string.IsNullOrEmpty(standKey)) return null;
            string expr = string.IsNullOrWhiteSpace(expression) ? "neutral" : expression.Trim().ToLowerInvariant();
            if (!string.Equals(expr, "neutral", StringComparison.Ordinal))
            {
                int lastSlash = standKey.LastIndexOf('/');
                if (lastSlash > 0)
                {
                    string faceKey = standKey.Substring(0, lastSlash + 1) + "face_" + expr;
                    Sprite faceSp = assets.LoadSprite(faceKey);
                    if (faceSp != null && faceSp != assets.Placeholder)
                    {
                        return faceSp;
                    }
                }
            }
            return assets.LoadSprite(standKey);
        }

        public void SetCharacterMotion(string characterId, string motion)
        {
            if (!string.IsNullOrEmpty(characterId) && _stagedCharacters.TryGetValue(characterId, out var character)) character.Motion = motion;
            Live2DPortraitView l2d = GetLive2DView(characterId);
            if (l2d != null)
            {
                l2d.PlayMotion(motion);
            }
        }

        public void SetCg(string cgId)
        {
            CurrentCg = null;
            CgAssetKey = null;
            if (_cgImage == null) return;
            _cgImage.sprite = null;
            _cgImage.color = Color.white;
            _cgImage.preserveAspect = true;
            _cgImage.gameObject.SetActive(false);
            if (string.IsNullOrEmpty(cgId)) return;
            LastCgAssetError = null;
            var resolution = ResolveCgAsset(cgId);
            CgAssetKey = resolution.Key;
            if (!resolution.Allowed) { LastCgAssetError = resolution.Reason; return; }
            var assets = GameServices.Assets;
            _cgImage.sprite = resolution.IsPlaceholder ? assets.Placeholder : assets.LoadSprite(resolution.Key);
            CurrentCg = cgId;
            _cgImage.gameObject.SetActive(true);
            if (_cgImage.sprite == assets.Placeholder)
                LastCgAssetError = resolution.IsPlaceholder ? "ManifestPlaceholder" : "SpriteUnavailable";
        }

        private AssetResolution ResolveCgAsset(string cgId)
        {
            var assets = GameServices.Assets;
            var policy = (_core ?? GameServices.Core)?.Rating ?? GameServices.Rating;
            var resolution = StoryVisualAssetResolver.Cg(assets?.Catalog, policy, cgId);
            if (resolution.Allowed && assets != null && assets.Rating != null && resolution.Entry != null && !assets.Rating.Allows(resolution.Entry.Rating))
            {
                resolution.Allowed = false;
                resolution.Reason = "AssetServiceRatingDisallowed";
            }
            return resolution;
        }

        public void SetUiVisible(bool visible)
        {
            IsUiVisible = visible;
            if (_dialoguePanel != null) _dialoguePanel.gameObject.SetActive(visible);
            if (_optionsPanel != null && IsOptionsVisible) _optionsPanel.gameObject.SetActive(visible);
        }

        public void UpdateBacklog(IReadOnlyList<BacklogEntry> history)
        {
            if (_backlogContentText == null || history == null) return;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < history.Count; i++)
            {
                var entry = history[i];
                if (!string.IsNullOrEmpty(entry.Speaker))
                {
                    sb.AppendLine($"【{entry.Speaker}】");
                }
                sb.AppendLine(entry.TextKey);
                sb.AppendLine();
            }
            _backlogContentText.SetUiText(sb.ToString());
        }

        public void PlayBgm(string bgmId)
        {
            if (!string.IsNullOrEmpty(bgmId)) _currentBgmKey = bgmId;
            GameServices.Audio?.PlayBgm(bgmId);
        }

        public void PlaySe(string seId)
        {
            GameServices.Audio?.PlaySe(seId);
        }
        public void PlayVoice(string voiceId)
        {
            _playbackAudio = GameServices.Audio;
            if (GameServices.Audio != null && !string.IsNullOrEmpty(voiceId))
            {
                GameServices.Audio.PlayVoice(voiceId);
            }
            if (_activeLive2DView != null)
            {
                _activeLive2DView.SetLipSync(!string.IsNullOrEmpty(voiceId) ? 0.85f : 0f);
            }
        }

        public void ShowError(string message)
        {
            LastError = message;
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
