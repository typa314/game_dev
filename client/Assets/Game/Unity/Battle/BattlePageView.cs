using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Core;
using Game.Core.Localization;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.Battle;
using Game.Domain.Events;
using Game.Domain.MasterData;
using Game.Domain.Portrait;
using Game.Unity.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity
{
    /// <summary>
    /// 戰鬥畫面表現層（design/05、design/14 §3）：
    /// 唯讀消費 BattleRunner.Sim 狀態與 TickEvents，支援頂部據點特性徽章與 HP 百分比、
    /// 戰場橫向捲動／tick 間平滑插值／單位血條、角色出擊與技能 Cut-in（含分級防線與語音/音效）、
    /// 10 格卡槽冷卻遮罩與技能充能條、鍵盤快捷鍵、結算星級與四語系即時切換。
    /// </summary>
    public sealed class BattlePageView : MonoBehaviour
    {
        private const float BaseBoardMinAnchorX = 0.04f;
        private const float BaseBoardMaxAnchorX = 0.96f;

        private BattleRunner _runner;
        private Canvas _canvas;
        private RectTransform _board;
        private Image _boardBgImage;
        private RectTransform _groundRect;
        private Image _groundImage;
        private string _loadedStageBgStageId;
        private RectTransform _allyBaseRect;
        private RectTransform _enemyBaseRect;
        private BattleSimulator _visibleSimulator;
        private readonly Dictionary<string, BattleSpriteAtlas> _unitAtlases = new Dictionary<string, BattleSpriteAtlas>();

        private Text _title, _clock, _allyHp, _enemyHp, _allyHpPct, _enemyHpPct, _energy, _status;
        private Text _pauseLabel, _speedLabel, _upgradeLabel;
        private Text _resultTitle, _resultLabel;
        private Image _allyBar, _enemyBar, _energyBar;
        private Button _upgradeButton, _pauseButton, _speedButton, _retreatButton;
        private Button _autoSkillButton;
        private Text _autoSkillLabel;
        private Button _replayButton, _nextStageButton, _lobbyButton;
        private Button _scrollLeftButton, _scrollRightButton;
        private GameObject _enemyTraitsBadgeRoot;
        private Text _enemyTraitsText;
        private GameObject _pausedBanner;
        private Text _pausedBannerText;
        private string _testNextStageId;

        private sealed class UnitViewHolder
        {
            public RectTransform Root;
            public Image RootImage;
            public Transform VisualTransform;
            public RectTransform VisualRect;
            public Image VisualImage;
            public BattleSpriteAtlas Atlas;
            public BattleStrideMesh StrideMesh;
            public Image StatusAuraImage;
            public Image HpFillImage;
            public Text HpLabel;
            public Text StatusLabel;
            public int LastHp = int.MinValue;
            public int LastAttackTimer;
            public bool LastHealPulse;
            public int LastStatusMask = int.MinValue;
            public float LastScaleX;
            public float IdlePhase;
            public float StridePhase;
            public float LastDisplayX;
            public float LocomotionBlend;
            public float AttackLungeTimer;
            public float HitFlashTimer;
            public float KnockbackHopTimer;
            public float SpawnDropTimer;
            public float TrailCooldown;
            public int LastStrideStep;
            public RectTransform GroundShadowRect;
            public Image GroundShadowImage;
        }

        private sealed class DustPuffItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Image;
            public Vector2 StartAnchor;
            public float Dir;
            public float Age;
            public float Lifetime;
            public Vector2 StartSize;
            public Vector2 EndSize;
            public float DriftX;
            public float RiseY;
            public Color BaseColor;
            public bool Active;
        }

        private sealed class FloatingTextItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Text Label;
            public float Age;
            public float Lifetime;
            public Vector2 StartAnchor;
            public float RisePixels;
            public Color BaseColor;
            public bool Active;
        }

        private sealed class VfxBurstItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Image;
            public float Age;
            public float Lifetime;
            public float StartSize;
            public float EndSize;
            public Color BaseColor;
            public int FollowUnitId;
            public bool Active;
        }

        private sealed class ProjectileItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Image;
            public Vector2 StartAnchor;
            public Vector2 EndAnchor;
            public float Age;
            public float Lifetime;
            public Color BaseColor;
            public bool Active;
        }

        private sealed class SlashArcItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Image;
            public float Age;
            public float Lifetime;
            public float Dir;
            public Color BaseColor;
            public bool Active;
        }

        private sealed class DeathGhostItem
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Image;
            public Vector2 StartAnchor;
            public float Dir;
            public float Age;
            public float Lifetime;
            public Color BaseColor;
            public bool Active;
        }

        private sealed class SlotViewHolder
        {
            public Button Button;
            public Text Label;
            public Image PortraitImage;
            public Image PortraitScrim;
            public Image TopAccentStrip;
            public Image CostBadgeBg;
            public Text CostLabel;
            public RectTransform CooldownOverlay;
            public Image SkillChargeFill;
            public GameObject ReadyGlow;
            public string LastPortraitCharId;
            public int LastCost = int.MinValue;
            public bool LastExists;
        }

        private readonly List<SlotViewHolder> _slotHolders = new List<SlotViewHolder>();
        private readonly Dictionary<int, UnitViewHolder> _unitViews = new Dictionary<int, UnitViewHolder>();
        private readonly Dictionary<int, float> _unitHealPulseTimers = new Dictionary<int, float>();
        private readonly HashSet<int> _livingUids = new HashSet<int>();
        private readonly List<int> _removedUids = new List<int>();
        private readonly List<int> _pulseKeys = new List<int>();
        private readonly StringBuilder _statusSb = new StringBuilder(48);
        private readonly List<BattleEvent> _eventBuffer = new List<BattleEvent>();
        private readonly List<FloatingTextItem> _floatingTexts = new List<FloatingTextItem>(24);
        private readonly List<VfxBurstItem> _vfxBursts = new List<VfxBurstItem>(24);
        private readonly List<ProjectileItem> _projectiles = new List<ProjectileItem>(24);
        private readonly List<SlashArcItem> _slashArcs = new List<SlashArcItem>(16);
        private readonly List<DeathGhostItem> _deathGhosts = new List<DeathGhostItem>(16);
        private readonly List<DustPuffItem> _dustPuffs = new List<DustPuffItem>(32);
        private readonly List<Image> _radarPips = new List<Image>(32);
        private RectTransform _radarBarRect;
        private RectTransform _radarViewportRect;
        private Image _screenFlashImage;
        private float _screenFlashTimer;
        private Color _screenFlashColor;
        private Text _resultStarsBanner;
        private Image _cannonBeamImage;
        private float _cannonBeamTimer;
        private float _boardShakeTimer;
        private float _boardShakeDuration;
        private float _boardShakeStrength;
        private float _hitSeCooldown;
        private int _nextFloatingCursor;
        private int _nextVfxCursor;
        private int _nextProjCursor;
        private int _nextSlashCursor;
        private int _nextDeathCursor;
        private int _nextDustCursor;
        private int _lastSpeedStyleTier = -1;

        private GameObject _skillCutInPanel;
        private Image _skillCutInPortraitImage;
        private Text _skillCutInPortraitFallback;
        private Text _skillCutInTitle;
        private Text _skillCutInSubtitle;
        private Text _baseAlertText;
        private Image _allyBaseImage;
        private Image _enemyBaseImage;
        private Text _allyBaseBoardLabel;
        private Text _enemyBaseBoardLabel;
        private bool _hasAllyBaseSprite;
        private bool _hasEnemyBaseSprite;
        private float _allyBaseHitTimer;
        private float _enemyBaseHitTimer;
        private const float SkillBannerDuration = 1.8f;
        private const int MaxQueuedSkillBanners = 10;
        private readonly Queue<(string CharId, string Name, CharacterSkillDef Skill)> _pendingSkillBanners =
            new Queue<(string CharId, string Name, CharacterSkillDef Skill)>();
        private const float SkillImpactHeight = 0.055f;
        private float _cutInTimer;
        private float _baseAlertTimer;
        private bool _activeCutInIsSkill;
        private string _activeCutInCharId;
        private string _activeCutInSkillName;

        private GameObject _resultPanel;
        private GameObject _resultBackdrop;
        private RectTransform _resultViewport, _resultContent;
        private ScrollRect _resultScroll;
        private GameObject _lobby;
        private DebugMenu _debugMenu;
        private bool _debugMenuWasEnabled;
        private bool _wasActive;
        private bool _resultPopulated;
        private bool _isDraggingBoard;
        private float _lastDragMouseX;
        private float _boardZoom = 1f;
        private int _lastUnitAnimationFrame = -1;
        private float _boardScrollNormalized;

        private GameCore _ratingSubscribedCore;
        private ILocalizationService _localizationOverride;

        public string LastSkillCutInText { get; private set; }
        public string LastDeployCutInText { get; private set; }
        public string LastSkillCutInCharId { get; private set; }
        public string LastSkillCutInArtKey { get; private set; }
        public string LastTriggeredVoiceKey { get; private set; }
        public string LastTriggeredSeKey { get; private set; }
        public string LastBaseAlertText { get; private set; }
        public GameObject SkillCutInPanel { get { return _skillCutInPanel; } }
        public Image SkillCutInPortraitImage { get { return _skillCutInPortraitImage; } }
        public Text BaseAlertLabel { get { return _baseAlertText; } }
        public Button NextStageButton { get { return _nextStageButton; } }
        public Button UpgradeButton { get { return _upgradeButton; } }
        public bool IsPausedBannerVisible { get { return _pausedBanner != null && _pausedBanner.activeSelf; } }
        public bool HasEnemyTraitsBadge { get { return _enemyTraitsBadgeRoot != null && _enemyTraitsBadgeRoot.activeSelf; } }
        public string EnemyTraitsDisplayText { get { return _enemyTraitsText != null ? _enemyTraitsText.text : string.Empty; } }
        public float BoardZoom { get { return _boardZoom; } }
        public float BoardScrollNormalized { get { return _boardScrollNormalized; } }
        public int ActiveFloatingTextCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _floatingTexts.Count; i++) if (_floatingTexts[i].Active) count++;
                return count;
            }
        }
        public int ActiveVfxBurstCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _vfxBursts.Count; i++) if (_vfxBursts[i].Active) count++;
                return count;
            }
        }

        public void SetNextStageIdForTesting(string nextStageId)
        {
            _testNextStageId = nextStageId;
        }

        public string GetNextUnlockedStageId()
        {
            if (!string.IsNullOrEmpty(_testNextStageId)) return _testNextStageId;
            GameCore core = ResolveSessionCore();
            if (core != null && _runner != null && !string.IsNullOrEmpty(_runner.StageId))
            {
                StageSelectPresenter presenter = new StageSelectPresenter(core);
                return presenter.GetNextUnlockedStageId(_runner.StageId);
            }
            return null;
        }

        public void AttachRunnerForTesting(BattleRunner runner)
        {
            _runner = runner;
            if (_canvas == null) BuildUi();
            SubscribeRatingEvent();
        }

        public void InitializeForTesting(BattleRunner runner = null)
        {
            _runner = runner ?? GetComponent<BattleRunner>();
            if (_canvas == null) BuildUi();
            SubscribeRatingEvent();
        }

        public void SetLocalizationService(ILocalizationService localization)
        {
            _localizationOverride = localization;
            if (_canvas != null)
            {
                foreach (var label in _canvas.GetComponentsInChildren<LocalizedUiLabel>(true))
                {
                    label.SetLocalizationService(localization);
                }
            }
            if (_runner != null && _runner.Sim != null)
            {
                Refresh();
            }
        }

        public void SetBoardView(float zoom, float scrollNormalized)
        {
            _boardZoom = Mathf.Clamp(zoom, 1f, 3f);
            _boardScrollNormalized = Mathf.Clamp01(scrollNormalized);
            UpdateBoardViewportElements();
        }

        public void ScrollBoardBy(float deltaNormalized)
        {
            if (_boardZoom <= 1.001f && deltaNormalized != 0f)
            {
                _boardZoom = 1.6f;
            }
            _boardScrollNormalized = Mathf.Clamp01(_boardScrollNormalized + deltaNormalized);
            UpdateBoardViewportElements();
        }

        public RectTransform GetUnitTransform(int uid)
        {
            return _unitViews.TryGetValue(uid, out UnitViewHolder holder) ? holder.Root : null;
        }

        public string GetUnitStatusText(int uid)
        {
            if (_unitViews.TryGetValue(uid, out UnitViewHolder holder) && holder.StatusLabel != null)
                return holder.StatusLabel.text;
            return string.Empty;
        }

        public string GetSlotText(int slot)
        {
            if (slot < 0 || slot >= _slotHolders.Count || _slotHolders[slot].Label == null) return string.Empty;
            return _slotHolders[slot].Label.text;
        }

        public string GetSlotCostText(int slot)
        {
            if (slot < 0 || slot >= _slotHolders.Count || _slotHolders[slot].CostLabel == null) return string.Empty;
            return _slotHolders[slot].CostLabel.text;
        }

        public bool IsSlotInteractable(int slot)
        {
            return slot >= 0 && slot < _slotHolders.Count && _slotHolders[slot].Button != null && _slotHolders[slot].Button.interactable;
        }

        public float GetSlotCooldownRatio(int slot)
        {
            if (slot < 0 || slot >= _slotHolders.Count || _slotHolders[slot].CooldownOverlay == null) return 0f;
            return _slotHolders[slot].CooldownOverlay.gameObject.activeSelf ? _slotHolders[slot].CooldownOverlay.anchorMax.y : 0f;
        }

        public float GetSlotSkillChargeRatio(int slot)
        {
            if (slot < 0 || slot >= _slotHolders.Count || _slotHolders[slot].SkillChargeFill == null) return 0f;
            return _slotHolders[slot].SkillChargeFill.rectTransform.anchorMax.x;
        }

        public string GetUpgradeButtonText()
        {
            return _upgradeLabel != null ? _upgradeLabel.text : string.Empty;
        }

        public string GetAllyHpText() => _allyHp != null ? _allyHp.text : string.Empty;
        public string GetEnemyHpText() => _enemyHp != null ? _enemyHp.text : string.Empty;
        public string GetAllyHpPercentText() => _allyHpPct != null ? _allyHpPct.text : string.Empty;
        public string GetEnemyHpPercentText() => _enemyHpPct != null ? _enemyHpPct.text : string.Empty;
        public string GetTitleText() => _title != null ? _title.text : string.Empty;
        public string GetResultText() => _resultLabel != null ? _resultLabel.text : string.Empty;
        public bool IsResultPanelOpen => _resultPanel != null && _resultPanel.activeSelf;
        public Transform ResultFocusScope => IsResultPanelOpen ? _resultPanel.transform : null;
        public Selectable DefaultResultFocus => _nextStageButton != null && _nextStageButton.gameObject.activeSelf
            ? _nextStageButton : _replayButton;

        public bool HandleKeyCode(KeyCode keyCode)
        {
            if (_runner == null || _runner.Sim == null) return false;

            if (keyCode >= KeyCode.Alpha1 && keyCode <= KeyCode.Alpha9)
            {
                if (!_runner.IsRunning) return false;
                _runner.TapSlot(keyCode - KeyCode.Alpha1);
                return true;
            }
            if (keyCode == KeyCode.Alpha0)
            {
                if (!_runner.IsRunning) return false;
                _runner.TapSlot(9);
                return true;
            }
            if (keyCode == KeyCode.E)
            {
                if (!_runner.IsRunning) return false;
                Upgrade();
                return true;
            }
            if (keyCode == KeyCode.Space)
            {
                if (!_runner.IsRunning) return false;
                TogglePause();
                return true;
            }
            if (keyCode == KeyCode.Tab)
            {
                if (!_runner.IsRunning) return false;
                ToggleSpeed();
                return true;
            }
            if (keyCode == KeyCode.Escape)
            {
                if (IsResultPanelOpen)
                {
                    Retreat();
                    return true;
                }
                if (_runner.IsRunning)
                {
                    if (!_runner.Paused) TogglePause();
                    else Retreat();
                    return true;
                }
            }
            return false;
        }

        private void Awake()
        {
            _runner = GetComponent<BattleRunner>();
            BuildUi();
            if (_canvas != null) _canvas.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            UnregisterRatingEvent();
            ReleaseUnitAtlases();
        }

        private void Update()
        {
            if (_runner == null || _runner.Sim == null)
            {
                if (_wasActive) LeaveBattle();
                return;
            }

            if (!_wasActive) EnterBattle();
            if (_visibleSimulator != _runner.Sim)
            {
                ResetForNewSimulator();
            }

            HandleKeyboardShortcuts();
            if (_runner.Sim != null) HandleBoardPointerInput();
        }

        private void LateUpdate()
        {
            if (_runner != null && _runner.Sim != null) Refresh();
        }

        private void HandleKeyboardShortcuts()
        {
            KeyCode[] keys =
            {
                KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
                KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0,
                KeyCode.E, KeyCode.Space, KeyCode.Tab
            };
            for (int i = 0; i < keys.Length; i++)
            {
                if (Input.GetKeyDown(keys[i]))
                {
                    HandleKeyCode(keys[i]);
                }
            }
            if (Input.GetKeyDown(KeyCode.Escape) && !UiNavigationInput.HasActiveRouter())
                HandleKeyCode(KeyCode.Escape);
        }

        private void HandleBoardPointerInput()
        {
            if (_board == null || IsResultPanelOpen) return;
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f && RectTransformUtility.RectangleContainsScreenPoint(_board, Input.mousePosition, null))
            {
                ScrollBoardBy(-wheel * 0.12f);
            }

            if (Input.GetMouseButtonDown(0) && RectTransformUtility.RectangleContainsScreenPoint(_board, Input.mousePosition, null))
            {
                _isDraggingBoard = true;
                _lastDragMouseX = Input.mousePosition.x;
            }
            else if (Input.GetMouseButton(0) && _isDraggingBoard)
            {
                float dx = Input.mousePosition.x - _lastDragMouseX;
                _lastDragMouseX = Input.mousePosition.x;
                if (Mathf.Abs(dx) > 1f && _board.rect.width > 1f)
                {
                    ScrollBoardBy(-dx / _board.rect.width);
                }
            }
            else if (Input.GetMouseButtonUp(0))
            {
                _isDraggingBoard = false;
            }
        }

        private void ResetForNewSimulator()
        {
            ClearUnitMarkers();
            HideResult();
            _resultPopulated = false;
            _visibleSimulator = _runner.Sim;
            long len = _visibleSimulator != null ? _visibleSimulator.LengthMilli : 0;
            _boardZoom = len > 1600 * 1000 ? 1.4f : 1f;
            _boardScrollNormalized = 0f;
            ApplyStageBackground(_runner?.StageId);
            UpdateBoardViewportElements();
        }

        private void EnterBattle()
        {
            _wasActive = true;
            _resultPopulated = false;
            _visibleSimulator = _runner.Sim;
            SubscribeRatingEvent();
            if (_canvas != null) _canvas.gameObject.SetActive(true);
            _lobby = GameObject.Find("LobbyUI");
            if (_lobby != null) _lobby.SetActive(false);
            _debugMenu = FindAnyObjectByType<DebugMenu>();
            _debugMenuWasEnabled = _debugMenu != null && _debugMenu.enabled;
            if (_debugMenu != null) _debugMenu.enabled = false;
            HideResult();

            long len = _visibleSimulator != null ? _visibleSimulator.LengthMilli : 0;
            _boardZoom = len > 1600 * 1000 ? 1.4f : 1f;
            _boardScrollNormalized = 0f;
            ApplyStageBackground(_runner?.StageId);
            UpdateBoardViewportElements();

            string leadCharId = ResolveLeadCharacterId();
            if (!string.IsNullOrEmpty(leadCharId))
            {
                TriggerVoice(leadCharId + "/battle_start");
            }
            TriggerSe("se/battle_start");
        }

        public void ClearSessionPresentation()
        {
            UnregisterRatingEvent();
            LeaveBattle(resumeLobby: false);
            ReleaseUnitAtlases();
            _lobby = null;
            _debugMenu = null;
        }

        private void LeaveBattle(bool resumeLobby = true)
        {
            _wasActive = false;
            _resultPopulated = false;
            _visibleSimulator = null;
            _isDraggingBoard = false;
            ClearUnitMarkers();
            if (_pausedBanner != null) _pausedBanner.SetActive(false);
            HideResult();
            _boardZoom = 1f;
            _boardScrollNormalized = 0f;
            if (_canvas != null) _canvas.gameObject.SetActive(false);
            if (resumeLobby && _lobby != null)
            {
                _lobby.SetActive(true);
                _lobby.GetComponent<LobbyView>()?.RefreshPlayerHeader();
                GameServices.Audio?.PlayBgm("bgm/lobby_01");
            }
            if (resumeLobby && _debugMenu != null) _debugMenu.enabled = _debugMenuWasEnabled;
        }

        private GameCore ResolveSessionCore()
        {
            return _runner != null && _runner.SessionCore != null ? _runner.SessionCore : GameServices.Core;
        }

        private void SubscribeRatingEvent()
        {
            GameCore targetCore = ResolveSessionCore();
            if (ReferenceEquals(_ratingSubscribedCore, targetCore)) return;
            UnregisterRatingEvent();
            if (targetCore != null)
            {
                _ratingSubscribedCore = targetCore;
                _ratingSubscribedCore.Bus.Subscribe(OnDomainEventChanged);
            }
        }

        private void UnregisterRatingEvent()
        {
            if (_ratingSubscribedCore != null)
            {
                _ratingSubscribedCore.Bus.Unsubscribe(OnDomainEventChanged);
                _ratingSubscribedCore = null;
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
            if (_skillCutInPanel != null && _skillCutInPanel.activeSelf && !string.IsNullOrEmpty(_activeCutInCharId))
            {
                ApplyCutInPortrait(_activeCutInCharId);
            }
            for (int i = 0; i < _slotHolders.Count; i++)
            {
                _slotHolders[i].LastPortraitCharId = null;
            }
            if (_runner != null && _runner.Sim != null)
            {
                RefreshSlots(_runner.Sim);
            }
        }

        public void Refresh()
        {
            if (_runner == null) _runner = GetComponent<BattleRunner>();
            if (_canvas == null) BuildUi();
            if (_runner == null || _runner.Sim == null) return;
            if (!_wasActive) EnterBattle();
            if (_visibleSimulator != _runner.Sim) ResetForNewSimulator();
            if (!string.Equals(_loadedStageBgStageId, _runner.StageId, StringComparison.Ordinal))
            {
                ApplyStageBackground(_runner.StageId);
            }
            SubscribeRatingEvent();

            BattleSimulator sim = _runner.Sim;

            // 1. 更新現有計時器
            float dt = Time.deltaTime;
            if (_cutInTimer > 0f)
            {
                _cutInTimer -= dt;
                if (_cutInTimer <= 0f && _skillCutInPanel != null)
                {
                    _skillCutInPanel.SetActive(false);
                    _activeCutInIsSkill = false;
                    if (_runner.IsRunning && _pendingSkillBanners.Count > 0)
                    {
                        var next = _pendingSkillBanners.Dequeue();
                        ShowCutIn(next.CharId, true, next.Name, next.Skill);
                    }
                }
            }
            if (_baseAlertTimer > 0f)
            {
                _baseAlertTimer -= dt;
                if (_baseAlertTimer <= 0f && _baseAlertText != null)
                {
                    _baseAlertText.gameObject.SetActive(false);
                }
            }
            if (_unitHealPulseTimers.Count > 0)
            {
                _pulseKeys.Clear();
                foreach (int k in _unitHealPulseTimers.Keys) _pulseKeys.Add(k);
                for (int i = 0; i < _pulseKeys.Count; i++)
                {
                    int k = _pulseKeys[i];
                    float remaining = _unitHealPulseTimers[k] - dt;
                    if (remaining <= 0f) _unitHealPulseTimers.Remove(k);
                    else _unitHealPulseTimers[k] = remaining;
                }
            }
            if (_allyBaseHitTimer > 0f) _allyBaseHitTimer -= dt;
            if (_enemyBaseHitTimer > 0f) _enemyBaseHitTimer -= dt;
            if (_hitSeCooldown > 0f) _hitSeCooldown -= dt;
            if (_boardShakeTimer > 0f)
            {
                _boardShakeTimer -= dt;
                if (_boardShakeTimer > 0f)
                {
                    if (_boardBgImage != null)
                    {
                        float denom = _boardShakeDuration > 0.001f ? _boardShakeDuration : 0.22f;
                        float amp = _boardShakeStrength * Mathf.Clamp01(_boardShakeTimer / denom);
                        float sx = Mathf.Sin(Time.unscaledTime * 75f) * amp;
                        float sy = Mathf.Cos(Time.unscaledTime * 61f) * amp * 0.6f;
                        _boardBgImage.rectTransform.anchoredPosition = new Vector2(sx, sy);
                    }
                }
                else
                {
                    _boardShakeTimer = 0f;
                    _boardShakeDuration = 0f;
                    _boardShakeStrength = 0f;
                    if (_boardBgImage != null)
                    {
                        _boardBgImage.rectTransform.anchoredPosition = Vector2.zero;
                    }
                }
            }
            UpdateCombatEffects(dt);

            // 2. 消費並處理視圖事件
            _runner.ConsumeViewEvents(_eventBuffer);
            if (sim.Outcome == BattleOutcome.Ongoing)
            {
                for (int i = 0; i < _eventBuffer.Count; i++) ProcessEvent(_eventBuffer[i]);
            }

            // 3. 更新頂部資訊列、據點血條/百分比與特性徽章
            SetTextLocalized(_title, "ui.battle.title", LocalizedTextBinding.Key("stage/" + _runner.StageId + ".name"));
            _clock.text = string.Format("{0:00}:{1:00}", sim.Tick / sim.TicksPerSecond / 60, sim.Tick / sim.TicksPerSecond % 60);
            SetTextLocalized(_allyHp, "ui.battle.ally_hp", sim.AllyBaseLevel, sim.AllyBaseHp, sim.AllyBaseMaxHp);
            SetTextLocalized(_enemyHp, "ui.battle.enemy_hp", sim.EnemyBaseHp, sim.EnemyBaseMaxHp);

            int allyPct = sim.AllyBaseMaxHp > 0 ? Mathf.Clamp((int)((long)sim.AllyBaseHp * 100 / sim.AllyBaseMaxHp), 0, 100) : 0;
            int enemyPct = sim.EnemyBaseMaxHp > 0 ? Mathf.Clamp((int)((long)sim.EnemyBaseHp * 100 / sim.EnemyBaseMaxHp), 0, 100) : 0;
            SetTextLocalized(_allyHpPct, "ui.battle.hp_pct", allyPct);
            SetTextLocalized(_enemyHpPct, "ui.battle.hp_pct", enemyPct);
            SetFill(_allyBar, Ratio(sim.AllyBaseHp, sim.AllyBaseMaxHp));
            SetFill(_enemyBar, Ratio(sim.EnemyBaseHp, sim.EnemyBaseMaxHp));

            RefreshEnemyTraitsBadge();

            if (_allyBaseBoardLabel != null) SetTextLocalized(_allyBaseBoardLabel, "ui.battle.ally_base", sim.AllyBaseLevel);
            if (_enemyBaseBoardLabel != null) SetTextLocalized(_enemyBaseBoardLabel, "ui.battle.enemy_base");
            if (_allyBaseImage != null)
            {
                Color allyNormal = _hasAllyBaseSprite ? Color.white : new Color(0.20f, 0.45f, 0.68f, 0.92f);
                _allyBaseImage.color = _allyBaseHitTimer > 0f ? new Color(1f, 0.45f, 0.45f, 1f) : allyNormal;
            }
            if (_enemyBaseImage != null)
            {
                Color enemyNormal = _hasEnemyBaseSprite ? Color.white : new Color(0.52f, 0.16f, 0.22f, 0.92f);
                _enemyBaseImage.color = _enemyBaseHitTimer > 0f ? new Color(1f, 0.45f, 0.45f, 1f) : enemyNormal;
            }

            // 4. 更新能量系統與控制按鈕
            SetTextLocalized(_energy, "ui.battle.energy", sim.EnergyMilli / 1000, sim.EnergyMax, sim.EnergyLevel + 1);
            SetFill(_energyBar, sim.EnergyMax > 0 ? Mathf.Clamp01((float)sim.EnergyMilli / (sim.EnergyMax * 1000f)) : 0f);
            SetTextLocalized(_status, "ui.battle.counts", sim.EnemiesDefeated, sim.Deploys);
            SetTextLocalized(_pauseLabel, _runner.Paused ? "ui.battle.resume" : "ui.battle.pause");
            SetTextLocalized(_speedLabel, "ui.battle.speed", _runner.Speed);
            int speedTier = _runner.Speed >= 3.5f ? 4 : (_runner.Speed >= 1.5f ? 2 : 1);
            if (speedTier != _lastSpeedStyleTier && _speedButton != null && _speedButton.image != null)
            {
                _lastSpeedStyleTier = speedTier;
                UiTheme.BladeStyle spStyle = speedTier == 4
                    ? UiTheme.BladeStyle.RadiantGold
                    : (speedTier == 2 ? UiTheme.BladeStyle.TacticalCyan : UiTheme.BladeStyle.ObsidianGlass);
                UiComponents.StyleBladeImage(_speedButton.image, spStyle, 10);
                if (_speedLabel != null)
                {
                    _speedLabel.color = speedTier == 4 ? new Color(0.14f, 0.08f, 0.02f, 1f) : UiTheme.IvoryText;
                }
            }

            bool running = _runner.IsRunning;
            int? upgradeCost = sim.EnergyUpgradeCost;
            if (upgradeCost.HasValue)
            {
                SetTextLocalized(_upgradeLabel, "ui.battle.upgrade_cost", sim.EnergyLevel + 1, upgradeCost.Value);
                _upgradeButton.interactable = running && sim.EnergyMilli >= (long)upgradeCost.Value * 1000L;
            }
            else
            {
                SetTextLocalized(_upgradeLabel, "ui.battle.upgrade_max", sim.EnergyLevel + 1);
                _upgradeButton.interactable = false;
            }
            _pauseButton.interactable = running;
            _speedButton.interactable = running;
            _retreatButton.interactable = running;
            _autoSkillButton.interactable = running;
            SetTextLocalized(_autoSkillLabel, _runner.AutoSkillEnabled ? "ui.battle.auto_skill_on" : "ui.battle.auto_skill_off");

            if (_pausedBanner != null)
            {
                bool showPaused = running && _runner.Paused;
                _pausedBanner.SetActive(showPaused);
                if (showPaused) _pausedBanner.transform.SetAsLastSibling();
            }

            // 5. 更新 10 格卡槽、戰場單位與前線戰術雷達
            RefreshSlots(sim);
            RefreshUnits(sim);
            PositionSkillImpacts();
            UpdateFrontlineRadar(sim);

            // 6. 結算面板
            if (!_runner.IsRunning && _runner.HasSubmitted)
            {
                if (!_resultPopulated)
                {
                    ClearCombatEffects();
                    _resultBackdrop.SetActive(true);
                    _resultBackdrop.transform.SetAsLastSibling();
                    _resultPanel.SetActive(true);
                    _resultPanel.transform.SetAsLastSibling();
                    RefreshResult(sim);
                    _resultPopulated = true;
                }
            }
        }

        private void RefreshEnemyTraitsBadge()
        {
            if (_enemyTraitsBadgeRoot == null || _enemyTraitsText == null) return;
            var traits = _runner?.Setup?.Stage?.EnemyBaseTraits;
            _enemyTraitsBadgeRoot.SetActive(true);
            SetTextLocalizedRenderer(_enemyTraitsText, loc =>
            {
                if (traits == null || traits.Count == 0)
                {
                    return loc.Get("ui.battle.trait_none");
                }
                var parts = new List<string>(traits.Count);
                for (int i = 0; i < traits.Count; i++)
                {
                    string key = traits[i] switch
                    {
                        "immune_ranged" => "ui.battle.trait_immune_ranged",
                        "immune_area" => "ui.battle.trait_immune_area",
                        "immune_single" => "ui.battle.trait_immune_single",
                        "shockwave_on_hp_loss" => "ui.battle.trait_shockwave",
                        _ => null
                    };
                    parts.Add(key != null ? loc.Get(key) : traits[i]);
                }
                return string.Join(" / ", parts);
            });
        }

        private void RefreshSlots(BattleSimulator sim)
        {
            IReadOnlyList<string> team = _runner.TeamSnapshot;
            IReadOnlyList<UnitTemplate> templates = _runner.Setup?.Team;
            GameCore core = ResolveSessionCore();

            Sprite activeSlotSprite = UiTheme.GetChamferedSprite(
                new Color(0.96f, 0.98f, 1f, 0.98f),
                new Color(0.72f, 0.78f, 0.88f, 0.98f),
                new Color(1f, 1f, 1f, 0.92f), 10, false, true);
            Sprite emptySocketSprite = UiTheme.GetStandbySocketSprite();

            for (int i = 0; i < _slotHolders.Count; i++)
            {
                SlotViewHolder holder = _slotHolders[i];
                bool exists = team != null && i < team.Count && !string.IsNullOrEmpty(team[i]);
                bool aliveOnField = exists && sim.HasAliveUnitInSlot(i);
                bool ready = exists && sim.IsSkillReady(i);
                bool canDeploy = exists && sim.CanDeploy(i);
                int full = exists ? sim.SkillFullTicksOf(i) : 0;
                int charge = exists ? sim.SkillChargeOf(i) : 0;
                int pct = full > 0 ? Mathf.Clamp(charge * 100 / full, 0, 100) : 0;
                int cooldownTicks = exists ? sim.CooldownOf(i) : 0;
                int cd = cooldownTicks > 0 ? (cooldownTicks + sim.TicksPerSecond - 1) / sim.TicksPerSecond : 0;
                UnitTemplate template = (templates != null && i < templates.Count) ? templates[i] : null;
                int maxCdTicks = template != null ? template.CooldownTicks : 0;
                int cost = template != null ? template.Cost : 0;

                holder.Button.interactable = _runner.IsRunning && exists && (ready || canDeploy);

                if (exists)
                {
                    string unitId = team[i];
                    int slotNumber = i + 1;
                    holder.Button.image.sprite = activeSlotSprite;

                    if (holder.LastPortraitCharId != unitId)
                    {
                        holder.LastPortraitCharId = unitId;
                        Sprite portraitSp = ResolveBattlePortraitSprite(unitId, out _);
                        if (holder.PortraitImage != null)
                        {
                            holder.PortraitImage.sprite = portraitSp != null ? portraitSp : TryLoadBattleUnitSprite(unitId);
                            holder.PortraitImage.enabled = holder.PortraitImage.sprite != null;
                            holder.PortraitImage.color = Color.white;
                        }
                        if (holder.TopAccentStrip != null)
                        {
                            string rarity = core?.Master?.Characters?.GetOrNull(unitId)?.Rarity;
                            holder.TopAccentStrip.color = UiTheme.RarityColor(rarity);
                            holder.TopAccentStrip.gameObject.SetActive(true);
                        }
                    }

                    if (holder.PortraitScrim != null) holder.PortraitScrim.gameObject.SetActive(true);
                    if (holder.CostBadgeBg != null) holder.CostBadgeBg.gameObject.SetActive(!aliveOnField);
                    if (holder.CostLabel != null)
                    {
                        holder.CostLabel.gameObject.SetActive(!aliveOnField);
                        if (!holder.LastExists || holder.LastCost != cost)
                        {
                            holder.LastCost = cost;
                            SetTextLocalized(holder.CostLabel, "ui.battle.slot_cost", cost);
                        }
                        holder.CostLabel.color = canDeploy ? UiTheme.GoldBright : new Color(0.95f, 0.48f, 0.46f);
                    }

                    if (holder.CooldownOverlay != null)
                    {
                        if (cooldownTicks > 0 && !aliveOnField)
                        {
                            float cdRatio = maxCdTicks > 0 ? Mathf.Clamp01((float)cooldownTicks / maxCdTicks) : 1f;
                            holder.CooldownOverlay.gameObject.SetActive(true);
                            holder.CooldownOverlay.anchorMin = Vector2.zero;
                            holder.CooldownOverlay.anchorMax = new Vector2(1f, cdRatio);
                        }
                        else
                        {
                            holder.CooldownOverlay.gameObject.SetActive(false);
                        }
                    }

                    if (holder.SkillChargeFill != null)
                    {
                        float chargeRatio = full > 0 ? Mathf.Clamp01((float)charge / full) : 0f;
                        holder.SkillChargeFill.transform.parent.gameObject.SetActive(full > 0 && aliveOnField);
                        holder.SkillChargeFill.gameObject.SetActive(full > 0 && aliveOnField);
                        SetFill(holder.SkillChargeFill, chargeRatio);
                        holder.SkillChargeFill.color = ready ? UiTheme.GoldBright : UiTheme.TacticalCyan;
                    }

                    SetTextLocalizedRenderer(holder.Label, loc =>
                    {
                        string name = LocalizationResolver.ResolveUnitShortName(loc, unitId, core?.Master);
                        string status = ready
                            ? loc.Get("ui.battle.ready_badge")
                            : aliveOnField
                                ? loc.Get("ui.battle.charge", pct)
                                : cd > 0
                                    ? loc.Get("ui.battle.cooldown", cd)
                                    : canDeploy ? loc.Get("ui.battle.deploy_ready") :
                                        sim.EnergyMilli < cost * 1000L ? loc.Get("ui.battle.need_energy") : loc.Get("ui.stage.standby");
                        return loc.Get("ui.battle.slot", slotNumber, name, status);
                    });
                    if (holder.Label != null)
                    {
                        RectTransform lblRt = holder.Label.rectTransform;
                        lblRt.anchorMin = new Vector2(0.06f, 0.12f);
                        lblRt.anchorMax = new Vector2(0.94f, 0.56f);
                        lblRt.offsetMin = lblRt.offsetMax = Vector2.zero;
                        holder.Label.alignment = TextAnchor.LowerLeft;
                    }
                    holder.Label.color = ready ? UiTheme.GoldBright : canDeploy ? UiTheme.IvoryText : new Color(0.76f, 0.80f, 0.88f);
                    if (holder.ReadyGlow != null && holder.ReadyGlow.activeSelf != ready) holder.ReadyGlow.SetActive(ready);
                    holder.Button.image.color = ready
                        ? new Color(0.96f, 0.68f, 0.22f, 1f)
                        : canDeploy
                            ? new Color(0.20f, 0.36f, 0.56f, 0.98f)
                            : new Color(0.11f, 0.15f, 0.22f, 0.96f);
                    if (holder.PortraitImage != null && holder.PortraitImage.enabled)
                    {
                        holder.PortraitImage.color = (aliveOnField || canDeploy) ? Color.white : new Color(0.62f, 0.66f, 0.74f, 0.92f);
                    }
                }
                else
                {
                    holder.Button.image.sprite = emptySocketSprite;
                    // Softened recessed socket so filled operator cards command focus.
                    holder.Button.image.color = new Color(0.86f, 0.90f, 0.96f, 0.80f);
                    if (holder.ReadyGlow != null && holder.ReadyGlow.activeSelf) holder.ReadyGlow.SetActive(false);
                    if (holder.PortraitScrim != null) holder.PortraitScrim.gameObject.SetActive(false);
                    if (holder.TopAccentStrip != null) holder.TopAccentStrip.gameObject.SetActive(false);
                    if (holder.CostBadgeBg != null) holder.CostBadgeBg.gameObject.SetActive(false);
                    if (holder.Label != null)
                    {
                        RectTransform lblRt = holder.Label.rectTransform;
                        lblRt.anchorMin = new Vector2(0.06f, 0.16f);
                        lblRt.anchorMax = new Vector2(0.94f, 0.86f);
                        lblRt.offsetMin = lblRt.offsetMax = Vector2.zero;
                        holder.Label.alignment = TextAnchor.MiddleCenter;
                    }
                    holder.LastPortraitCharId = null;
                    holder.LastCost = int.MinValue;
                    if (holder.PortraitImage != null) { holder.PortraitImage.sprite = null; holder.PortraitImage.enabled = false; }
                    if (holder.CostLabel != null) holder.CostLabel.gameObject.SetActive(false);
                    if (holder.CooldownOverlay != null) holder.CooldownOverlay.gameObject.SetActive(false);
                    if (holder.SkillChargeFill != null)
                    {
                        SetFill(holder.SkillChargeFill, 0f);
                        holder.SkillChargeFill.gameObject.SetActive(false);
                        holder.SkillChargeFill.transform.parent.gameObject.SetActive(false);
                    }
                    SetTextLocalized(holder.Label, "ui.battle.empty", i + 1);
                    holder.Label.color = new Color(0.36f, 0.44f, 0.56f, 0.40f);
                }
                holder.LastExists = exists;
            }
        }

        private void RefreshUnits(BattleSimulator sim)
        {
            float alpha = _runner.InterpolationAlpha;
            bool animatePose = Application.isPlaying;
            bool running = _runner.IsRunning;
            bool advancePose = animatePose && (!running || !_runner.Paused)
                && _lastUnitAnimationFrame != Time.frameCount;
            _lastUnitAnimationFrame = Time.frameCount;

            float rawDt = advancePose ? Mathf.Min(Time.deltaTime, 0.05f) : 0f;
            float simSpeed = running ? _runner.PlaybackRate : 1f;
            float frameDt = Mathf.Min(rawDt * simSpeed, 0.16f);
            _livingUids.Clear();

            for (int i = 0; i < sim.Units.Count; i++)
            {
                BattleUnit unit = sim.Units[i];
                _livingUids.Add(unit.Uid);
                UnitViewHolder holder;
                if (!_unitViews.TryGetValue(unit.Uid, out holder)) holder = CreateUnit(unit);

                long previousX = _runner.PreviousTickX(unit);
                float displayX = Mathf.Lerp(previousX, unit.X, alpha);
                float dir = unit.Side == Side.Enemy ? -1f : 1f;

                float mappedX = MapWorldXToBoardAnchor(displayX, sim.LengthMilli);
                int depthIndex = unit.Side == Side.Ally ? unit.Slot + 1 : unit.Uid;
                float depthOffset = ((depthIndex % 5) - 2) * 0.015f;
                float laneY = (unit.T != null && unit.T.Type == "flying")
                    ? (0.30f + depthOffset * 0.6f)
                    : (0.225f + depthOffset);
                holder.Root.anchorMin = holder.Root.anchorMax = new Vector2(mappedX, laneY);
                holder.Root.anchoredPosition = Vector2.zero;

                bool isMoving = running && unit.StunTicks <= 0 &&
                    (unit.Side == Side.Ally ? unit.X > previousX : unit.X < previousX);
                bool isFlying = unit.T != null && unit.T.Type == "flying";
                if (running && unit.AttackTimer > holder.LastAttackTimer && holder.LastAttackTimer >= 0 && sim.Tick > 0
                    && holder.KnockbackHopTimer <= 0f && unit.StunTicks <= 0)
                {
                    holder.AttackLungeTimer = 0.16f;
                    if (Application.isPlaying)
                    {
                        SpawnAttackVisual(sim, unit, mappedX, laneY, sim.LengthMilli);
                    }
                }
                holder.LastAttackTimer = unit.AttackTimer;

                if (running && holder.LastHp != int.MinValue && unit.Hp < holder.LastHp)
                {
                    holder.HitFlashTimer = 0.14f;
                }

                holder.LocomotionBlend = Mathf.MoveTowards(holder.LocomotionBlend, isMoving ? 1f : 0f, frameDt / 0.12f);
                float locomotion = holder.LocomotionBlend;
                holder.IdlePhase += rawDt * (isFlying ? 4.8f : 3f);
                if (advancePose)
                {
                    const float StepDistanceMilli = 3200f;
                    float forwardDistance = Mathf.Max(0f, (displayX - holder.LastDisplayX) * dir);
                    if (running && !isFlying && unit.StunTicks <= 0)
                        holder.StridePhase += forwardDistance / StepDistanceMilli * Mathf.PI;
                    holder.LastDisplayX = displayX;
                }
                if (holder.AttackLungeTimer > 0f) holder.AttackLungeTimer = Mathf.Max(0f, holder.AttackLungeTimer - frameDt);
                if (holder.HitFlashTimer > 0f) holder.HitFlashTimer = Mathf.Max(0f, holder.HitFlashTimer - rawDt);
                if (holder.KnockbackHopTimer > 0f) holder.KnockbackHopTimer = Mathf.Max(0f, holder.KnockbackHopTimer - frameDt);
                if (holder.SpawnDropTimer > 0f) holder.SpawnDropTimer = Mathf.Max(0f, holder.SpawnDropTimer - rawDt);
                if (holder.TrailCooldown > 0f) holder.TrailCooldown = Mathf.Max(0f, holder.TrailCooldown - frameDt);

                if (holder.Atlas != null)
                {
                    float attackProgress = holder.AttackLungeTimer > 0f ? 1f - holder.AttackLungeTimer / 0.16f : -1f;
                    float hitProgress = holder.HitFlashTimer > 0f ? 1f - Mathf.Clamp01(holder.HitFlashTimer / 0.18f) : -1f;
                    holder.VisualImage.sprite = holder.Atlas.GetPose((isMoving || locomotion > 0.01f) && !isFlying, holder.StridePhase, holder.IdlePhase, attackProgress, hitProgress);
                }
                holder.StrideMesh?.SetStride(holder.StridePhase, locomotion);

                if (holder.VisualTransform != null)
                {
                    if (holder.RootImage != null && holder.RootImage.color != Color.clear)
                    {
                        holder.RootImage.color = Color.clear;
                    }
                    float strideSin = Mathf.Abs(Mathf.Sin(holder.StridePhase));
                    float strideBounce = Mathf.Pow(strideSin, 0.68f);

                    // 落地壓縮與跳起伸展（消除平板滑行感，賦予彈性跨步重量感）
                    float squash = 0f;
                    if (animatePose && holder.SpawnDropTimer > 0f && holder.SpawnDropTimer < 0.09f)
                    {
                        float landNorm = 1f - holder.SpawnDropTimer / 0.09f;
                        squash = Mathf.Sin(landNorm * Mathf.PI) * 0.14f;
                    }
                    else if (animatePose && !isFlying)
                    {
                        float strideSquash = strideSin < 0.30f
                            ? (1f - strideSin / 0.30f) * 0.085f
                            : -(strideBounce - 0.30f) * 0.045f;
                        squash = holder.Atlas == null && holder.StrideMesh == null ? strideSquash * locomotion * 0.30f : 0f;
                    }

                    float idleBreath = animatePose ? 0.022f * Mathf.Sin(holder.IdlePhase) * (1f - locomotion) : 0f;
                    float lungeNorm = holder.AttackLungeTimer > 0f ? Mathf.Sin((holder.AttackLungeTimer / 0.16f) * Mathf.PI) : 0f;
                    float lungeScale = 1f + lungeNorm * 0.10f;
                    float scaleX = dir * (1f + squash) * lungeScale;
                    float scaleY = (1f - squash + idleBreath) * lungeScale;
                    holder.VisualTransform.localScale = new Vector3(scaleX, scaleY, 1f);
                    holder.LastScaleX = dir;

                    float totalLiftY = 0f;
                    if (holder.VisualRect != null)
                    {
                        float bobY = animatePose
                            ? (isFlying
                                ? (12f + Mathf.Sin(holder.IdlePhase) * 8.5f)
                                : (holder.Atlas == null && holder.StrideMesh == null ? strideBounce * 2f * locomotion : 0f))
                            : 0f;
                        float spawnDropY = (animatePose && holder.SpawnDropTimer > 0.09f)
                            ? Mathf.Pow((holder.SpawnDropTimer - 0.09f) / 0.15f, 2f) * 36f
                            : 0f;
                        float kbArcY = holder.KnockbackHopTimer > 0f
                            ? Mathf.Sin((holder.KnockbackHopTimer / 0.28f) * Mathf.PI) * 22f
                            : 0f;
                        totalLiftY = bobY + spawnDropY + kbArcY;

                        float lungeX = dir * lungeNorm * (holder.Atlas == null ? 14f : 5f);
                        float hitShakeX = holder.HitFlashTimer > 0f
                            ? Mathf.Sin(holder.HitFlashTimer * 90f) * 4.5f
                            : 0f;
                        holder.VisualRect.anchoredPosition = new Vector2(lungeX + hitShakeX, totalLiftY - (holder.Atlas != null ? 6f : 0f));

                        // 明顯前傾衝鋒姿態＋步態擺動（空中單位為流暢俯仰側傾）
                        float tiltZ = 0f;
                        if (animatePose)
                        {
                            float strideTilt = isFlying
                                ? (4.5f + Mathf.Cos(holder.IdlePhase * 0.7f) * 3.5f)
                                : (holder.Atlas != null ? 0f : 2.2f + Mathf.Sin(holder.StridePhase) * 0.8f);
                            tiltZ = -dir * strideTilt * locomotion;
                        }
                        if (holder.AttackLungeTimer > 0f) tiltZ += -dir * lungeNorm * 9.5f;
                        if (holder.KnockbackHopTimer > 0f) tiltZ += dir * 15f;
                        holder.VisualRect.localRotation = Quaternion.Euler(0f, 0f, tiltZ);
                    }

                    // 腳底地面陰影隨離地高度即時縮放與淡化（強化立體紮根感）
                    if (animatePose && holder.GroundShadowRect != null)
                    {
                        float shadowScale = Mathf.Clamp(1f - totalLiftY * 0.015f, 0.45f, 1.12f);
                        holder.GroundShadowRect.localScale = new Vector3(shadowScale, shadowScale, 1f);
                        if (holder.GroundShadowImage != null)
                        {
                            Color sc = holder.GroundShadowImage.color;
                            sc.a = Mathf.Clamp(0.85f - totalLiftY * 0.012f, 0.28f, 0.90f);
                            holder.GroundShadowImage.color = sc;
                        }
                    }

                    // PlayMode 腳步揚塵粒子與疾馳殘影氣流
                    if (animatePose && isMoving && unit.StunTicks <= 0)
                    {
                        if (!isFlying)
                        {
                            int currStep = Mathf.FloorToInt(holder.StridePhase / Mathf.PI);
                            if (currStep != holder.LastStrideStep)
                            {
                                holder.LastStrideStep = currStep;
                                SpawnDustPuff(mappedX - dir * 0.010f, laneY + 0.008f, dir, false, unit.Side == Side.Ally);
                            }
                        }
                        bool showWindWisp = (unit.AtkBuffTicks > 0 || (unit.T != null && unit.T.SpeedMilliPerTick >= 380))
                            && holder.TrailCooldown <= 0f;
                        if (showWindWisp)
                        {
                            holder.TrailCooldown = 0.28f;
                            SpawnDustPuff(mappedX - dir * 0.016f, laneY + (isFlying ? 0.095f : 0.055f), dir, true, unit.Side == Side.Ally);
                        }
                    }

                    if (holder.VisualImage != null)
                    {
                        if (holder.HitFlashTimer > 0f)
                        {
                            holder.VisualImage.color = new Color(1f, 0.45f, 0.45f, 1f);
                        }
                        else if (unit.StunTicks > 0)
                        {
                            holder.VisualImage.color = new Color(0.85f, 0.85f, 1f, 0.92f);
                        }
                        else if (unit.AtkBuffTicks > 0)
                        {
                            holder.VisualImage.color = new Color(1f, 0.96f, 0.82f, 1f);
                        }
                        else if (holder.VisualImage.color != Color.white)
                        {
                            holder.VisualImage.color = Color.white;
                        }
                    }
                }
                else if (holder.RootImage != null)
                {
                    Color sideColor = unit.Side == Side.Ally ? new Color(0.28f, 0.71f, 0.88f) : new Color(0.91f, 0.36f, 0.37f);
                    Color targetColor = holder.HitFlashTimer > 0f ? new Color(1f, 0.55f, 0.55f) : sideColor;
                    if (holder.RootImage.color != targetColor) holder.RootImage.color = targetColor;
                }

                if (holder.HpLabel != null)
                {
                    if (unit.Hp != holder.LastHp)
                    {
                        holder.HpLabel.text = unit.Side == Side.Ally && unit.T != null
                            ? $"{unit.Hp}/{unit.T.Hp}"
                            : unit.Hp.ToString();
                        holder.LastHp = unit.Hp;
                        if (holder.HpFillImage != null && unit.T != null && unit.T.Hp > 0)
                        {
                            SetFill(holder.HpFillImage, Ratio(unit.Hp, unit.T.Hp));
                        }
                    }
                    bool isHealing = _unitHealPulseTimers.TryGetValue(unit.Uid, out float pulseTimer) && pulseTimer > 0f;
                    if (isHealing != holder.LastHealPulse)
                    {
                        holder.HpLabel.color = isHealing ? new Color(0.35f, 1f, 0.55f) : Color.white;
                        holder.LastHealPulse = isHealing;
                    }
                }

                if (holder.StatusAuraImage != null)
                {
                    if (unit.BurnTicks > 0)
                    {
                        holder.StatusAuraImage.enabled = true;
                        holder.StatusAuraImage.color = new Color(1f, 0.42f, 0.14f, 0.48f);
                    }
                    else if (unit.PoisonTicks > 0)
                    {
                        holder.StatusAuraImage.enabled = true;
                        holder.StatusAuraImage.color = new Color(0.68f, 0.26f, 0.96f, 0.46f);
                    }
                    else if (unit.SlowTicks > 0)
                    {
                        holder.StatusAuraImage.enabled = true;
                        holder.StatusAuraImage.color = new Color(0.30f, 0.85f, 1f, 0.45f);
                    }
                    else if (unit.AtkBuffTicks > 0)
                    {
                        holder.StatusAuraImage.enabled = true;
                        holder.StatusAuraImage.color = new Color(1f, 0.86f, 0.32f, 0.50f);
                    }
                    else
                    {
                        holder.StatusAuraImage.enabled = false;
                    }
                }

                if (holder.StatusLabel != null)
                {
                    int mask = (unit.AtkBuffTicks > 0 ? 1 : 0)
                        | (unit.SlowTicks > 0 ? 2 : 0)
                        | (unit.PoisonTicks > 0 ? 4 : 0)
                        | (unit.BurnTicks > 0 ? 8 : 0)
                        | (unit.StunTicks > 0 ? 16 : 0);
                    if (mask != holder.LastStatusMask)
                    {
                        holder.LastStatusMask = mask;
                        if (mask == 0)
                        {
                            holder.StatusLabel.text = string.Empty;
                        }
                        else
                        {
                            _statusSb.Clear();
                            if ((mask & 1) != 0) _statusSb.Append("[ATK↑]");
                            if ((mask & 2) != 0) _statusSb.Append("[SLOW]");
                            if ((mask & 4) != 0) _statusSb.Append("[PSN]");
                            if ((mask & 8) != 0) _statusSb.Append("[BRN]");
                            if ((mask & 16) != 0) _statusSb.Append("[STUN]");
                            holder.StatusLabel.text = _statusSb.ToString();
                        }
                    }
                }
            }

            _removedUids.Clear();
            foreach (KeyValuePair<int, UnitViewHolder> entry in _unitViews)
            {
                if (!_livingUids.Contains(entry.Key))
                {
                    SafeDestroy(entry.Value.Root.gameObject);
                    _removedUids.Add(entry.Key);
                }
            }
            for (int i = 0; i < _removedUids.Count; i++)
            {
                int uid = _removedUids[i];
                _unitViews.Remove(uid);
                _unitHealPulseTimers.Remove(uid);
            }
        }

        private float MapWorldXToBoardAnchor(float xMilli, long lengthMilli)
        {
            float p = lengthMilli > 0 ? Mathf.Clamp01(xMilli / lengthMilli) : 0.5f;
            float baseSpan = BaseBoardMaxAnchorX - BaseBoardMinAnchorX;
            if (_boardZoom <= 1.001f)
            {
                return BaseBoardMinAnchorX + p * baseSpan;
            }
            float virtualSpan = baseSpan * _boardZoom;
            float maxOffset = virtualSpan - baseSpan;
            return BaseBoardMinAnchorX + p * virtualSpan - _boardScrollNormalized * maxOffset;
        }

        private void UpdateBoardViewportElements()
        {
            long lengthMilli = _visibleSimulator != null ? _visibleSimulator.LengthMilli : 1000L;
            if (_allyBaseRect != null)
            {
                float allyX = MapWorldXToBoardAnchor(0, lengthMilli);
                _allyBaseRect.anchorMin = _allyBaseRect.anchorMax = new Vector2(allyX, 0.21f);
                _allyBaseRect.anchoredPosition = Vector2.zero;
            }
            if (_enemyBaseRect != null)
            {
                float enemyX = MapWorldXToBoardAnchor(lengthMilli, lengthMilli);
                _enemyBaseRect.anchorMin = _enemyBaseRect.anchorMax = new Vector2(enemyX, 0.21f);
                _enemyBaseRect.anchoredPosition = Vector2.zero;
            }
            if (_groundRect != null)
            {
                float minX = MapWorldXToBoardAnchor(0, lengthMilli) - 0.01f;
                float maxX = MapWorldXToBoardAnchor(lengthMilli, lengthMilli) + 0.01f;
                _groundRect.anchorMin = new Vector2(minX, 0.18f);
                _groundRect.anchorMax = new Vector2(maxX, 0.28f);
                _groundRect.offsetMin = _groundRect.offsetMax = Vector2.zero;
            }
        }

        private void ProcessEvent(BattleEvent evt)
        {
            long lengthMilli = _visibleSimulator != null ? _visibleSimulator.LengthMilli : 1000L;
            switch (evt.Type)
            {
                case BattleEventType.Hit:
                {
                    if (_unitViews.TryGetValue(evt.Uid, out UnitViewHolder targetHolder))
                    {
                        targetHolder.HitFlashTimer = 0.14f;
                    }
                    if (evt.Value > 0)
                    {
                        float xAnchor = MapWorldXToBoardAnchor(evt.X, lengthMilli);
                        Color dmgCol = evt.Side == Side.Enemy
                            ? new Color(1f, 0.92f, 0.42f)
                            : new Color(1f, 0.42f, 0.38f);
                        SpawnFloatingText("-" + evt.Value, xAnchor, 0.36f, dmgCol, evt.Value >= 150 ? 22 : 17);
                        SpawnVfxBurst(xAnchor, 0.27f, dmgCol, 18f, 52f, 0.18f);
                    }
                    if (_hitSeCooldown <= 0f)
                    {
                        _hitSeCooldown = 0.12f;
                        TriggerSe("se/battle_hit");
                    }
                    break;
                }
                case BattleEventType.Heal:
                {
                    _unitHealPulseTimers[evt.Uid] = 0.45f;
                    if (evt.Effect == BattleEffect.Heal) ShowSkillImpact(evt, lengthMilli);
                    if (evt.Value > 0)
                    {
                        float xAnchor = MapWorldXToBoardAnchor(evt.X, lengthMilli);
                        SpawnFloatingText("+" + evt.Value, xAnchor, 0.39f, new Color(0.35f, 1f, 0.58f), 17);
                        SpawnVfxBurst(xAnchor, 0.26f, new Color(0.32f, 0.96f, 0.58f, 0.85f), 20f, 58f, 0.26f);
                    }
                    break;
                }
                case BattleEventType.StatusApply:
                {
                    ShowSkillImpact(evt, lengthMilli);
                    break;
                }
                case BattleEventType.Knockback:
                {
                    if (_unitViews.TryGetValue(evt.Uid, out UnitViewHolder kbHolder))
                    {
                        kbHolder.KnockbackHopTimer = 0.28f;
                        kbHolder.HitFlashTimer = 0.18f;
                    }
                    float xAnchor = MapWorldXToBoardAnchor(evt.X, lengthMilli);
                    SpawnFloatingText("KB!", xAnchor, 0.42f, new Color(1f, 0.82f, 0.25f), 19);
                    SpawnVfxBurst(xAnchor, 0.27f, new Color(1f, 0.82f, 0.25f, 0.9f), 24f, 68f, 0.22f);
                    break;
                }
                case BattleEventType.Death:
                {
                    float xAnchor = MapWorldXToBoardAnchor(evt.X, lengthMilli);
                    Color deathCol = evt.Side == Side.Enemy
                        ? new Color(0.42f, 0.88f, 1f, 0.92f)
                        : new Color(1f, 0.45f, 0.52f, 0.92f);
                    SpawnVfxBurst(xAnchor, 0.27f, deathCol, 28f, 96f, 0.30f);
                    if (Application.isPlaying && _unitViews.TryGetValue(evt.Uid, out UnitViewHolder deadHolder))
                    {
                        Sprite ghostSp = deadHolder.VisualImage != null ? deadHolder.VisualImage.sprite : null;
                        float laneY = deadHolder.Root != null ? deadHolder.Root.anchorMin.y : 0.23f;
                        SpawnDeathGhost(ghostSp, xAnchor, laneY, evt.Side == Side.Enemy ? 1f : -1f, deathCol);
                    }
                    break;
                }
                case BattleEventType.Cannon:
                {
                    TriggerCannonBeam();
                    TriggerScreenFlash(new Color(0.62f, 0.92f, 1f, 0.22f), 0.26f);
                    TriggerBoardShake(7.5f, 0.22f);
                    TriggerSe("se/battle_cannon");
                    break;
                }
                case BattleEventType.EnergyUp:
                {
                    TriggerSe("se/battle_upgrade");
                    break;
                }
                case BattleEventType.BaseHit:
                {
                    if (evt.Side == Side.Ally) _enemyBaseHitTimer = 0.18f;
                    else _allyBaseHitTimer = 0.18f;
                    if (evt.Value > 0)
                    {
                        long baseX = evt.Side == Side.Ally ? lengthMilli : 0L;
                        float xAnchor = MapWorldXToBoardAnchor(baseX, lengthMilli);
                        Color baseCol = evt.Side == Side.Ally
                            ? new Color(1f, 0.85f, 0.30f)
                            : new Color(1f, 0.35f, 0.35f);
                        SpawnFloatingText("-" + evt.Value, xAnchor, 0.48f, baseCol, 23);
                        SpawnVfxBurst(xAnchor, 0.32f, baseCol, 26f, 76f, 0.22f);
                    }
                    if (_hitSeCooldown <= 0f)
                    {
                        _hitSeCooldown = 0.12f;
                        TriggerSe("se/battle_hit");
                    }
                    break;
                }
                case BattleEventType.Deploy:
                {
                    int slot = evt.Value;
                    IReadOnlyList<string> team = _runner != null ? _runner.TeamSnapshot : null;
                    string charId = (team != null && slot >= 0 && slot < team.Count) ? team[slot] : null;
                    TriggerSe("se/battle_deploy");
                    float deployX = MapWorldXToBoardAnchor(0L, lengthMilli);
                    SpawnVfxBurst(deployX, 0.27f, new Color(0.35f, 0.92f, 1f, 0.92f), 26f, 88f, 0.28f);
                    SpawnVfxBurst(deployX, 0.36f, new Color(1f, 0.90f, 0.52f, 0.72f), 18f, 110f, 0.32f);
                    if (!string.IsNullOrEmpty(charId) && (_cutInTimer <= 0f || !_activeCutInIsSkill))
                    {
                        ShowCutIn(charId, isSkill: false, skillName: null);
                    }
                    break;
                }
                case BattleEventType.SkillCast:
                {
                    int slot = evt.Value;
                    string skillName = _runner != null ? _runner.GetSkillName(slot) : "BURST";
                    IReadOnlyList<string> team = _runner != null ? _runner.TeamSnapshot : null;
                    string charId = (team != null && slot >= 0 && slot < team.Count) ? team[slot] : null;
                    var templates = _runner?.Setup?.Team;
                    var skill = templates != null && slot >= 0 && slot < templates.Count ? templates[slot]?.Skill : null;
                    if (_activeCutInIsSkill && _cutInTimer > 0f)
                    {
                        // Keep the most recent notices if casting outpaces the banner at higher playback speeds.
                        if (_pendingSkillBanners.Count >= MaxQueuedSkillBanners) _pendingSkillBanners.Dequeue();
                        _pendingSkillBanners.Enqueue((charId, skillName, skill));
                    }
                    else ShowCutIn(charId, true, skillName, skill);
                    float casterLane = _unitViews.TryGetValue(evt.Uid, out var caster) ? caster.Root.anchorMin.y : 0.23f;
                    SpawnVfxBurst(MapWorldXToBoardAnchor(evt.X, lengthMilli), casterLane + 0.06f,
                        new Color(1f, 0.88f, 0.42f, 0.60f), 24f, 68f, 0.30f);
                    if (!string.IsNullOrEmpty(charId))
                    {
                        TriggerVoice(charId + "/battle_skill");
                    }
                    TriggerSe("se/battle_skill");
                    break;
                }
                case BattleEventType.BaseImmune:
                {
                    LastBaseAlertText = "BASE IMMUNE";
                    if (_baseAlertText != null)
                    {
                        SetTextLocalized(_baseAlertText, "ui.battle.immune");
                        _baseAlertText.color = new Color(1f, 0.85f, 0.3f);
                        _baseAlertText.gameObject.SetActive(true);
                    }
                    _baseAlertTimer = 1.5f;
                    TriggerSe("se/battle_alert");
                    break;
                }
                case BattleEventType.BaseShockwave:
                {
                    LastBaseAlertText = "BASE SHOCKWAVE";
                    if (_baseAlertText != null)
                    {
                        SetTextLocalized(_baseAlertText, "ui.battle.shockwave");
                        _baseAlertText.color = new Color(1f, 0.35f, 0.35f);
                        _baseAlertText.gameObject.SetActive(true);
                    }
                    _baseAlertTimer = 1.5f;
                    TriggerBoardShake(9f, 0.26f);
                    SpawnVfxBurst(MapWorldXToBoardAnchor(lengthMilli, lengthMilli), 0.30f, new Color(1f, 0.28f, 0.32f, 0.92f), 40f, 220f, 0.38f);
                    TriggerSe("se/battle_alert");
                    break;
                }
            }
        }

        private void ShowSkillImpact(BattleEvent evt, long lengthMilli)
        {
            if (evt.Effect == BattleEffect.None) return;
            float x = MapWorldXToBoardAnchor(evt.X, lengthMilli);
            float lane = _unitViews.TryGetValue(evt.Uid, out var target) ? target.Root.anchorMin.y : 0.23f;
            Color color = evt.Effect switch
            {
                BattleEffect.Heal => new Color(0.44f, 1f, 0.66f, 0.96f),
                BattleEffect.AttackUp => new Color(1f, 0.79f, 0.27f, 0.96f),
                BattleEffect.Poison => new Color(0.81f, 0.53f, 1f, 0.96f),
                BattleEffect.Burn => new Color(1f, 0.50f, 0.23f, 0.96f),
                _ => new Color(0.47f, 0.87f, 1f, 0.96f),
            };
            Sprite ring = ProceduralUiKit.GetCircleSprite(96, Color.clear, Color.white, 5);
            ring.name = "SkillImpactRing";
            SpawnVfxBurst(x, lane + SkillImpactHeight, color, 44f, 140f, 0.72f, ring, evt.Uid);

            if (evt.Effect == BattleEffect.AttackUp)
                SpawnFloatingText("↑" + evt.Value + "%", x, lane + 0.15f, color, 20);
        }

        private void PositionSkillImpacts()
        {
            foreach (VfxBurstItem item in _vfxBursts)
            {
                if (!item.Active || item.FollowUnitId == 0 || !_unitViews.TryGetValue(item.FollowUnitId, out var target))
                    continue;
                Vector2 anchor = target.Root.anchorMin + new Vector2(0f, SkillImpactHeight);
                item.Rect.anchorMin = item.Rect.anchorMax = anchor;
            }
        }

        private void TriggerBoardShake(float strength, float duration)
        {
            if (_boardShakeTimer <= 0f)
            {
                _boardShakeStrength = strength;
                _boardShakeDuration = duration;
                _boardShakeTimer = duration;
            }
            else
            {
                _boardShakeStrength = Mathf.Max(_boardShakeStrength, strength);
                _boardShakeTimer = Mathf.Max(_boardShakeTimer, duration);
                _boardShakeDuration = Mathf.Max(_boardShakeDuration, _boardShakeTimer);
            }
        }

        private void SpawnFloatingText(string text, float anchorX, float anchorY, Color color, int fontSize)
        {
            if (_board == null || string.IsNullOrEmpty(text)) return;
            FloatingTextItem item = AcquireFloatingText();
            item.Active = true;
            item.Age = 0f;
            item.Lifetime = 0.65f;
            item.StartAnchor = new Vector2(anchorX, anchorY);
            item.RisePixels = 44f;
            item.BaseColor = color;
            item.Label.text = text;
            item.Label.fontSize = fontSize;
            item.Label.color = color;
            item.Rect.anchorMin = item.Rect.anchorMax = item.StartAnchor;
            item.Rect.anchoredPosition = Vector2.zero;
            item.Root.SetActive(true);
            item.Root.transform.SetAsLastSibling();
        }

        private FloatingTextItem AcquireFloatingText()
        {
            for (int i = 0; i < _floatingTexts.Count; i++)
            {
                if (!_floatingTexts[i].Active) return _floatingTexts[i];
            }
            if (_floatingTexts.Count < 24)
            {
                GameObject go = new GameObject("BattleFloatText_" + _floatingTexts.Count, typeof(RectTransform), typeof(Text));
                go.transform.SetParent(_board, false);
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.sizeDelta = new Vector2(120f, 32f);
                Text txt = go.GetComponent<Text>();
                txt.font = ProceduralUiKit.GetDefaultFont();
                txt.fontStyle = FontStyle.Bold;
                txt.alignment = TextAnchor.MiddleCenter;
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                txt.verticalOverflow = VerticalWrapMode.Overflow;
                txt.raycastTarget = false;
                var outline = go.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
                outline.effectDistance = new Vector2(1.2f, -1.2f);
                var created = new FloatingTextItem { Root = go, Rect = rt, Label = txt };
                _floatingTexts.Add(created);
                return created;
            }
            int idx = _nextFloatingCursor++ % _floatingTexts.Count;
            return _floatingTexts[idx];
        }

        private void SpawnVfxBurst(float anchorX, float anchorY, Color color, float startSize, float endSize, float lifetime, Sprite sprite = null, int followUnitId = 0)
        {
            if (_board == null) return;
            VfxBurstItem item = AcquireVfxBurst();
            item.Active = true;
            item.Age = 0f;
            item.FollowUnitId = followUnitId;
            item.Lifetime = lifetime;
            item.StartSize = startSize;
            item.EndSize = endSize;
            item.BaseColor = color;
            item.Image.sprite = sprite != null ? sprite : ProceduralUiKit.GetCircleSprite(64, Color.white, Color.white, 0);
            item.Image.color = color;
            item.Rect.anchorMin = item.Rect.anchorMax = new Vector2(anchorX, anchorY);
            item.Rect.anchoredPosition = Vector2.zero;
            item.Rect.sizeDelta = new Vector2(startSize, startSize);
            item.Root.SetActive(true);
            item.Root.transform.SetAsLastSibling();
        }

        private VfxBurstItem AcquireVfxBurst()
        {
            for (int i = 0; i < _vfxBursts.Count; i++)
            {
                if (!_vfxBursts[i].Active) return _vfxBursts[i];
            }
            if (_vfxBursts.Count < 18)
            {
                GameObject go = new GameObject("BattleVfx_" + _vfxBursts.Count, typeof(RectTransform), typeof(Image));
                go.transform.SetParent(_board, false);
                RectTransform rt = go.GetComponent<RectTransform>();
                rt.pivot = new Vector2(0.5f, 0.5f);
                Image img = go.GetComponent<Image>();
                img.raycastTarget = false;
                var created = new VfxBurstItem { Root = go, Rect = rt, Image = img };
                _vfxBursts.Add(created);
                return created;
            }
            int idx = _nextVfxCursor++ % _vfxBursts.Count;
            return _vfxBursts[idx];
        }

        private void TriggerCannonBeam()
        {
            if (_board == null) return;
            if (_cannonBeamImage == null)
            {
                GameObject beamGo = ProceduralUiKit.CreatePanel(_board, "CannonBeamVfx", new Vector2(0.04f, 0.24f), new Vector2(0.96f, 0.34f), new Color(0.45f, 0.94f, 1f, 0.85f));
                _cannonBeamImage = beamGo.GetComponent<Image>();
                _cannonBeamImage.raycastTarget = false;
            }
            _cannonBeamTimer = 0.34f;
            _cannonBeamImage.gameObject.SetActive(true);
            _cannonBeamImage.color = new Color(0.55f, 0.96f, 1f, 0.90f);
            _cannonBeamImage.rectTransform.localScale = Vector3.one;
            _cannonBeamImage.transform.SetAsLastSibling();
        }

        private void UpdateCombatEffects(float dt)
        {
            if (dt <= 0f) return;
            for (int i = 0; i < _floatingTexts.Count; i++)
            {
                FloatingTextItem item = _floatingTexts[i];
                if (!item.Active) continue;
                item.Age += dt;
                float t = item.Lifetime > 0f ? item.Age / item.Lifetime : 1f;
                if (t >= 1f)
                {
                    item.Active = false;
                    item.Root.SetActive(false);
                    continue;
                }
                float eased = 1f - (1f - t) * (1f - t);
                item.Rect.anchoredPosition = new Vector2(0f, eased * item.RisePixels);
                Color c = item.BaseColor;
                c.a = Mathf.Clamp01(1f - Mathf.Max(0f, (t - 0.35f) / 0.65f));
                item.Label.color = c;
            }

            for (int i = 0; i < _vfxBursts.Count; i++)
            {
                VfxBurstItem item = _vfxBursts[i];
                if (!item.Active) continue;
                item.Age += dt;
                float t = item.Lifetime > 0f ? item.Age / item.Lifetime : 1f;
                if (t >= 1f)
                {
                    item.Active = false;
                    item.Root.SetActive(false);
                    continue;
                }
                float eased = 1f - (1f - t) * (1f - t);
                float sz = Mathf.Lerp(item.StartSize, item.EndSize, eased);
                item.Rect.sizeDelta = new Vector2(sz, sz);
                Color c = item.BaseColor;
                c.a = item.BaseColor.a * (1f - t);
                item.Image.color = c;
            }

            if (_cannonBeamTimer > 0f && _cannonBeamImage != null)
            {
                _cannonBeamTimer -= dt;
                if (_cannonBeamTimer <= 0f)
                {
                    _cannonBeamImage.gameObject.SetActive(false);
                }
                else
                {
                    float remain = Mathf.Clamp01(_cannonBeamTimer / 0.34f);
                    _cannonBeamImage.color = new Color(0.55f, 0.96f, 1f, remain * 0.90f);
                    _cannonBeamImage.rectTransform.localScale = new Vector3(1f, Mathf.Lerp(0.15f, 1f, remain), 1f);
                }
            }

            // 遠程能量彈道飛行與命中爆閃
            for (int i = 0; i < _projectiles.Count; i++)
            {
                ProjectileItem p = _projectiles[i];
                if (!p.Active) continue;
                p.Age += dt;
                float t = p.Lifetime > 0f ? p.Age / p.Lifetime : 1f;
                if (t >= 1f)
                {
                    p.Active = false;
                    p.Root.SetActive(false);
                    SpawnVfxBurst(p.EndAnchor.x, p.EndAnchor.y, p.BaseColor, 16f, 44f, 0.16f);
                    continue;
                }
                Vector2 pos = Vector2.Lerp(p.StartAnchor, p.EndAnchor, t);
                pos.y += Mathf.Sin(t * Mathf.PI) * 0.025f;
                p.Rect.anchorMin = p.Rect.anchorMax = pos;
                p.Rect.anchoredPosition = Vector2.zero;
            }

            // 近戰光刃斬擊弧光
            for (int i = 0; i < _slashArcs.Count; i++)
            {
                SlashArcItem s = _slashArcs[i];
                if (!s.Active) continue;
                s.Age += dt;
                float t = s.Lifetime > 0f ? s.Age / s.Lifetime : 1f;
                if (t >= 1f)
                {
                    s.Active = false;
                    s.Root.SetActive(false);
                    continue;
                }
                float scale = Mathf.Lerp(0.55f, 1.35f, 1f - (1f - t) * (1f - t));
                s.Rect.localScale = new Vector3(s.Dir * scale, scale, 1f);
                Color c = s.BaseColor;
                c.a = s.BaseColor.a * (1f - t);
                s.Image.color = c;
            }

            // 腳步揚塵與疾馳氣流粒子
            float dustDt = _runner != null && !_runner.Paused ? dt * Mathf.Clamp(_runner.Speed, 1f, 2.5f) : dt;
            for (int i = 0; i < _dustPuffs.Count; i++)
            {
                DustPuffItem d = _dustPuffs[i];
                if (!d.Active) continue;
                d.Age += dustDt;
                float t = d.Lifetime > 0f ? d.Age / d.Lifetime : 1f;
                if (t >= 1f)
                {
                    d.Active = false;
                    d.Root.SetActive(false);
                    continue;
                }
                float ease = 1f - (1f - t) * (1f - t);
                d.Rect.anchorMin = d.Rect.anchorMax = new Vector2(d.StartAnchor.x - d.Dir * d.DriftX * ease, d.StartAnchor.y + d.RiseY * ease);
                d.Rect.anchoredPosition = Vector2.zero;
                d.Rect.sizeDelta = Vector2.Lerp(d.StartSize, d.EndSize, ease);
                Color c = d.BaseColor;
                c.a = d.BaseColor.a * (1f - t);
                d.Image.color = c;
            }

            // 陣亡擊飛消散殘影
            for (int i = 0; i < _deathGhosts.Count; i++)
            {
                DeathGhostItem g = _deathGhosts[i];
                if (!g.Active) continue;
                g.Age += dt;
                float t = g.Lifetime > 0f ? g.Age / g.Lifetime : 1f;
                if (t >= 1f)
                {
                    g.Active = false;
                    g.Root.SetActive(false);
                    continue;
                }
                float x = g.StartAnchor.x + g.Dir * t * 0.055f;
                float y = g.StartAnchor.y + Mathf.Sin(t * Mathf.PI) * 0.085f;
                g.Rect.anchorMin = g.Rect.anchorMax = new Vector2(x, y);
                g.Rect.anchoredPosition = Vector2.zero;
                g.Rect.localRotation = Quaternion.Euler(0f, 0f, -g.Dir * t * 65f);
                Color c = g.BaseColor;
                c.a = (1f - t) * 0.88f;
                g.Image.color = c;
            }

            // 全螢幕技能閃光
            if (_screenFlashTimer > 0f && _screenFlashImage != null)
            {
                _screenFlashTimer -= dt;
                if (_screenFlashTimer <= 0f)
                {
                    _screenFlashImage.gameObject.SetActive(false);
                }
                else
                {
                    float r = Mathf.Clamp01(_screenFlashTimer / 0.26f);
                    Color c = _screenFlashColor;
                    c.a = _screenFlashColor.a * r * r;
                    _screenFlashImage.color = c;
                }
            }

            // Cut-In 動態滑入與收束
            if (Application.isPlaying && _skillCutInPanel != null && _skillCutInPanel.activeSelf)
            {
                float maxDur = _activeCutInIsSkill ? SkillBannerDuration : 0.7f;
                float age = Mathf.Clamp01((maxDur - _cutInTimer) / 0.16f);
                float ease = 1f - Mathf.Pow(1f - age, 3f);
                RectTransform cutRt = _skillCutInPanel.GetComponent<RectTransform>();
                if (cutRt != null)
                {
                    cutRt.anchoredPosition = new Vector2(Mathf.Lerp(-160f, 0f, ease), 0f);
                }
            }
        }

        private void SpawnAttackVisual(BattleSimulator sim, BattleUnit attacker, float mappedX, float laneY, long lengthMilli)
        {
            if (_board == null || attacker == null || attacker.T == null) return;
            float dir = attacker.Side == Side.Enemy ? -1f : 1f;
            bool isRanged = attacker.T.RangeMilli > 150 * 1000;
            Color col = attacker.Side == Side.Ally
                ? (attacker.AtkBuffTicks > 0 ? UiTheme.GoldBright : UiTheme.TacticalCyan)
                : new Color(1f, 0.36f, 0.42f, 1f);

            if (!isRanged)
            {
                SpawnSlashArc(mappedX + dir * 0.042f, laneY + 0.075f, dir, col);
                return;
            }

            // 尋找射程內最近目標決定彈道終點（若無在射程內存活目標且敵方主堡不在射程內，退回射程邊界避免飛越整張地圖）
            long baseX = attacker.Side == Side.Ally ? lengthMilli : 0L;
            long baseDist = Math.Abs(baseX - attacker.X);
            long rangeMilli = Math.Max(60000L, attacker.T.RangeMilli);
            long fallbackX = attacker.Side == Side.Ally
                ? Math.Min(lengthMilli, attacker.X + rangeMilli)
                : Math.Max(0L, attacker.X - rangeMilli);
            long bestX = baseDist <= rangeMilli ? baseX : fallbackX;
            long bestDist = Math.Abs(bestX - attacker.X);
            IReadOnlyList<BattleUnit> units = sim.Units;
            for (int i = 0; i < units.Count; i++)
            {
                BattleUnit o = units[i];
                if (!o.Alive || o.Side == attacker.Side) continue;
                long dist = attacker.Side == Side.Ally ? o.X - attacker.X : attacker.X - o.X;
                if (dist >= -20000 && dist <= rangeMilli && dist < bestDist)
                {
                    bestDist = dist;
                    bestX = o.X;
                }
            }
            float targetX = MapWorldXToBoardAnchor(bestX, lengthMilli);
            SpawnProjectile(new Vector2(mappedX + dir * 0.02f, laneY + 0.085f), new Vector2(targetX, laneY + 0.075f), col);
        }

        private void SpawnProjectile(Vector2 start, Vector2 end, Color color)
        {
            if (_board == null) return;
            ProjectileItem item = null;
            for (int i = 0; i < _projectiles.Count; i++)
            {
                if (!_projectiles[i].Active) { item = _projectiles[i]; break; }
            }
            if (item == null)
            {
                if (_projectiles.Count < 24)
                {
                    var go = new GameObject("BattleProj_" + _projectiles.Count, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(_board, false);
                    var rt = go.GetComponent<RectTransform>();
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(46f, 14f);
                    var img = go.GetComponent<Image>();
                    img.sprite = UiTheme.GetProjectileBoltSprite();
                    img.raycastTarget = false;
                    item = new ProjectileItem { Root = go, Rect = rt, Image = img };
                    _projectiles.Add(item);
                }
                else
                {
                    item = _projectiles[_nextProjCursor++ % _projectiles.Count];
                }
            }
            item.Active = true;
            item.Age = 0f;
            item.Lifetime = 0.22f;
            item.StartAnchor = start;
            item.EndAnchor = end;
            item.BaseColor = color;
            item.Image.color = color;
            item.Rect.anchorMin = item.Rect.anchorMax = start;
            item.Rect.anchoredPosition = Vector2.zero;
            item.Rect.localScale = new Vector3(end.x >= start.x ? 1f : -1f, 1f, 1f);
            item.Root.SetActive(true);
            item.Root.transform.SetAsLastSibling();
        }

        private void SpawnDustPuff(float anchorX, float anchorY, float dir, bool isWindWisp, bool isAlly)
        {
            if (_board == null) return;
            DustPuffItem item = null;
            for (int i = 0; i < _dustPuffs.Count; i++)
            {
                if (!_dustPuffs[i].Active) { item = _dustPuffs[i]; break; }
            }
            if (item == null)
            {
                if (_dustPuffs.Count < 32)
                {
                    var go = new GameObject("BattleDust_" + _dustPuffs.Count, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(_board, false);
                    var rt = go.GetComponent<RectTransform>();
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    var img = go.GetComponent<Image>();
                    img.sprite = UiTheme.GetGroundShadowSprite();
                    img.raycastTarget = false;
                    item = new DustPuffItem { Root = go, Rect = rt, Image = img };
                    _dustPuffs.Add(item);
                }
                else
                {
                    item = _dustPuffs[_nextDustCursor++ % _dustPuffs.Count];
                }
            }
            item.Active = true;
            item.Age = 0f;
            item.Dir = dir;
            item.StartAnchor = new Vector2(anchorX, anchorY);
            if (isWindWisp)
            {
                item.Lifetime = 0.24f;
                item.StartSize = new Vector2(28f, 6f);
                item.EndSize = new Vector2(54f, 3f);
                item.DriftX = 0.022f;
                item.RiseY = 0.004f;
                item.BaseColor = isAlly ? new Color(0.55f, 0.90f, 1f, 0.42f) : new Color(1f, 0.52f, 0.55f, 0.38f);
            }
            else
            {
                item.Lifetime = 0.34f;
                item.StartSize = new Vector2(14f, 8f);
                item.EndSize = new Vector2(30f, 16f);
                item.DriftX = 0.015f;
                item.RiseY = 0.014f;
                item.BaseColor = new Color(0.88f, 0.84f, 0.76f, 0.46f);
            }
            item.Rect.anchorMin = item.Rect.anchorMax = item.StartAnchor;
            item.Rect.anchoredPosition = Vector2.zero;
            item.Rect.sizeDelta = item.StartSize;
            item.Image.color = item.BaseColor;
            item.Root.SetActive(true);
        }

        private void SpawnSlashArc(float anchorX, float anchorY, float dir, Color color)
        {
            if (_board == null) return;
            SlashArcItem item = null;
            for (int i = 0; i < _slashArcs.Count; i++)
            {
                if (!_slashArcs[i].Active) { item = _slashArcs[i]; break; }
            }
            if (item == null)
            {
                if (_slashArcs.Count < 16)
                {
                    var go = new GameObject("BattleSlash_" + _slashArcs.Count, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(_board, false);
                    var rt = go.GetComponent<RectTransform>();
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(68f, 68f);
                    var img = go.GetComponent<Image>();
                    img.sprite = UiTheme.GetSlashArcSprite();
                    img.raycastTarget = false;
                    item = new SlashArcItem { Root = go, Rect = rt, Image = img };
                    _slashArcs.Add(item);
                }
                else
                {
                    item = _slashArcs[_nextSlashCursor++ % _slashArcs.Count];
                }
            }
            item.Active = true;
            item.Age = 0f;
            item.Lifetime = 0.18f;
            item.Dir = dir;
            item.BaseColor = color;
            item.Image.color = color;
            item.Rect.anchorMin = item.Rect.anchorMax = new Vector2(anchorX, anchorY);
            item.Rect.anchoredPosition = Vector2.zero;
            item.Rect.localScale = new Vector3(dir * 0.6f, 0.6f, 1f);
            item.Root.SetActive(true);
            item.Root.transform.SetAsLastSibling();
        }

        private void SpawnDeathGhost(Sprite sprite, float anchorX, float anchorY, float dir, Color tint)
        {
            if (_board == null) return;
            DeathGhostItem item = null;
            for (int i = 0; i < _deathGhosts.Count; i++)
            {
                if (!_deathGhosts[i].Active) { item = _deathGhosts[i]; break; }
            }
            if (item == null)
            {
                if (_deathGhosts.Count < 16)
                {
                    var go = new GameObject("BattleDeathGhost_" + _deathGhosts.Count, typeof(RectTransform), typeof(Image));
                    go.transform.SetParent(_board, false);
                    var rt = go.GetComponent<RectTransform>();
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(80f, 92f);
                    var img = go.GetComponent<Image>();
                    img.preserveAspect = true;
                    img.raycastTarget = false;
                    item = new DeathGhostItem { Root = go, Rect = rt, Image = img };
                    _deathGhosts.Add(item);
                }
                else
                {
                    item = _deathGhosts[_nextDeathCursor++ % _deathGhosts.Count];
                }
            }
            item.Active = true;
            item.Age = 0f;
            item.Lifetime = 0.34f;
            item.StartAnchor = new Vector2(anchorX, anchorY + 0.04f);
            item.Dir = dir;
            item.BaseColor = tint;
            item.Image.sprite = sprite != null ? sprite : ProceduralUiKit.GetCircleSprite(48, tint, Color.white, 0);
            item.Image.color = tint;
            item.Rect.anchorMin = item.Rect.anchorMax = item.StartAnchor;
            item.Rect.anchoredPosition = Vector2.zero;
            item.Rect.localRotation = Quaternion.identity;
            item.Root.SetActive(true);
            item.Root.transform.SetAsLastSibling();
        }

        private void TriggerScreenFlash(Color color, float duration)
        {
            if (!Application.isPlaying || _screenFlashImage == null) return;
            _screenFlashColor = color;
            _screenFlashTimer = duration;
            _screenFlashImage.color = color;
            _screenFlashImage.gameObject.SetActive(true);
            _screenFlashImage.transform.SetAsLastSibling();
        }

        private void UpdateFrontlineRadar(BattleSimulator sim)
        {
            if (_radarBarRect == null || sim == null) return;
            long len = Math.Max(1L, sim.LengthMilli);
            if (_radarViewportRect != null)
            {
                float viewSpan = Mathf.Clamp01(1f / Mathf.Max(1f, _boardZoom));
                float maxShift = 1f - viewSpan;
                float start = Mathf.Clamp01(_boardScrollNormalized * maxShift);
                _radarViewportRect.anchorMin = new Vector2(start, 0f);
                _radarViewportRect.anchorMax = new Vector2(start + viewSpan, 1f);
                _radarViewportRect.offsetMin = _radarViewportRect.offsetMax = Vector2.zero;
            }

            IReadOnlyList<BattleUnit> units = sim.Units;
            int needed = Mathf.Min(units.Count, 32);
            while (_radarPips.Count < needed)
            {
                var pipGo = new GameObject("RadarPip_" + _radarPips.Count, typeof(RectTransform), typeof(Image));
                pipGo.transform.SetParent(_radarBarRect, false);
                var pRt = pipGo.GetComponent<RectTransform>();
                pRt.sizeDelta = new Vector2(7f, 7f);
                var pImg = pipGo.GetComponent<Image>();
                pImg.sprite = ProceduralUiKit.GetCircleSprite(16, Color.white, Color.white, 0);
                pImg.raycastTarget = false;
                _radarPips.Add(pImg);
            }

            int idx = 0;
            for (int i = 0; i < units.Count && idx < 32; i++)
            {
                BattleUnit u = units[i];
                if (!u.Alive) continue;
                Image pip = _radarPips[idx++];
                float normX = Mathf.Clamp01((float)((double)u.X / len));
                pip.rectTransform.anchorMin = pip.rectTransform.anchorMax = new Vector2(normX, u.Side == Side.Ally ? 0.35f : 0.65f);
                pip.rectTransform.anchoredPosition = Vector2.zero;
                pip.color = u.Side == Side.Ally ? UiTheme.TacticalCyan : UiTheme.CrimsonAccent;
                pip.gameObject.SetActive(true);
            }
            for (int i = idx; i < _radarPips.Count; i++)
            {
                _radarPips[i].gameObject.SetActive(false);
            }
        }

        private void ShowCutIn(string charId, bool isSkill, string skillName, CharacterSkillDef skill = null)
        {
            _activeCutInCharId = charId;
            _activeCutInSkillName = skillName;
            _activeCutInIsSkill = isSkill;
            LastSkillCutInCharId = charId;
            ApplyCutInPortrait(charId);

            if (isSkill)
            {
                LastSkillCutInText = "★ SKILL CAST // " + skillName;
                if (_skillCutInTitle != null)
                {
                    SetTextLocalizedRenderer(_skillCutInTitle, loc =>
                    {
                        GameCore core = ResolveSessionCore();
                        var character = charId == null ? null : core?.Master?.Characters.GetOrNull(charId);
                        string key = "skill/" + character?.Battle?.Skill?.Id + ".name";
                        return loc.Get("ui.battle.skill", loc.Has(key) ? loc.Get(key) : skillName);
                    });
                }
                if (_skillCutInSubtitle != null)
                {
                    SetTextLocalizedRenderer(_skillCutInSubtitle, loc => skill == null
                        ? loc.Get("ui.battle.skill_owner", LocalizationResolver.ResolveUnitShortName(loc, charId, ResolveSessionCore()?.Master))
                        : BattleSkillText.Describe(loc, skill));
                }
                _cutInTimer = SkillBannerDuration;
            }
            else
            {
                LastDeployCutInText = "DEPLOY // " + charId;
                if (_skillCutInTitle != null)
                {
                    SetTextLocalizedRenderer(_skillCutInTitle, loc =>
                        loc.Get("ui.battle.deploy_cutin", LocalizationResolver.ResolveUnitShortName(loc, charId, ResolveSessionCore()?.Master)));
                }
                if (_skillCutInSubtitle != null)
                {
                    SetTextLocalized(_skillCutInSubtitle, "ui.battle.deploy_sub");
                }
                _cutInTimer = 0.7f;
            }

            if (_skillCutInPanel != null)
            {
                if (Application.isPlaying)
                {
                    RectTransform cutRt = _skillCutInPanel.GetComponent<RectTransform>();
                    if (cutRt != null) cutRt.anchoredPosition = new Vector2(-160f, 0f);
                }
                _skillCutInPanel.SetActive(true);
            }
        }

        private void ApplyCutInPortrait(string charId)
        {
            if (_skillCutInPortraitImage == null) return;
            Sprite sprite = ResolveBattlePortraitSprite(charId, out string artKey);
            LastSkillCutInArtKey = artKey;
            _skillCutInPortraitImage.sprite = sprite;
            _skillCutInPortraitImage.color = sprite != null ? Color.white : new Color(0.2f, 0.35f, 0.5f, 0.8f);
            _skillCutInPortraitImage.preserveAspect = true;
            if (_skillCutInPortraitFallback != null)
            {
                _skillCutInPortraitFallback.gameObject.SetActive(sprite == null);
                if (sprite == null) SetTextLocalized(_skillCutInPortraitFallback, "ui.battle.portrait_empty");
            }
        }

        private Sprite ResolveBattlePortraitSprite(string charId, out string resolvedArtKey)
        {
            resolvedArtKey = null;
            if (string.IsNullOrEmpty(charId)) return null;

            GameCore core = ResolveSessionCore();
            var assets = GameServices.Assets;
            bool hasMasterCharacter = core?.Master?.Characters != null && core.Master.Characters.ContainsKey(charId);

            if (hasMasterCharacter && core.Player != null && core.Rating != null)
            {
                var resolved = PortraitResolver.Resolve(core.Master, core.Player, core.Rating, charId);
                if (resolved == null || resolved.Art == null)
                {
                    return assets != null ? assets.Placeholder : null;
                }
                resolvedArtKey = !string.IsNullOrEmpty(resolved.Art.Bust) ? resolved.Art.Bust : resolved.Art.Stand;
                if (assets != null)
                {
                    if (assets.Catalog != null && !string.IsNullOrEmpty(resolvedArtKey))
                    {
                        var resolution = assets.Catalog.Resolve(resolvedArtKey, core.Rating);
                        if (!resolution.Allowed || !assets.Rating.Allows(resolution.Entry.Rating) || resolution.IsPlaceholder)
                        {
                            return assets.Placeholder;
                        }
                    }
                    Sprite loaded = !string.IsNullOrEmpty(resolvedArtKey) ? assets.LoadSprite(resolvedArtKey) : null;
                    if (loaded != null && loaded != assets.Placeholder)
                    {
                        return loaded;
                    }
                }
            }
            else if (assets?.Catalog != null)
            {
                string defaultKey = $"char/{charId}/portrait/ps_{charId}_s1/bust";
                if (assets.Catalog.TryGet(defaultKey, out var entry))
                {
                    resolvedArtKey = defaultKey;
                    var policy = core?.Rating ?? assets.Rating;
                    if (!policy.Allows(entry.Rating) || !assets.Rating.Allows(entry.Rating) || entry.IsPlaceholder)
                    {
                        return assets.Placeholder;
                    }
                }
            }

            return TryLoadStreamingPortrait(charId);
        }

        private static Sprite TryLoadStreamingPortrait(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return null;
            var candidates = new List<string>(4)
            {
                $"Portraits/{charId}_bust.png",
                $"Portraits/{charId}.png"
            };
            if (charId.Contains("sakura") || charId.Contains("18"))
            {
                candidates.Add("Portraits/char18_sakura_bust.png");
                candidates.Add("Portraits/char18_sakura.png");
            }
            else if (charId.Contains("claire") || charId.Contains("01"))
            {
                candidates.Add("Portraits/char01_claire_bust.png");
                candidates.Add("Portraits/char01_claire.png");
            }
            return TryLoadCachedSprite($"battle_cutin_{charId}", candidates.ToArray(), new Vector2(0.5f, 0.5f));
        }

        private string ResolveLeadCharacterId()
        {
            IReadOnlyList<string> team = _runner?.TeamSnapshot;
            if (team == null) return null;
            for (int i = 0; i < team.Count; i++)
            {
                if (!string.IsNullOrEmpty(team[i])) return team[i];
            }
            return null;
        }

        private void TriggerVoice(string voiceKey)
        {
            if (string.IsNullOrEmpty(voiceKey)) return;
            LastTriggeredVoiceKey = voiceKey;
            GameServices.Audio?.PlayVoice(voiceKey);
        }

        private void TriggerSe(string seKey)
        {
            if (string.IsNullOrEmpty(seKey)) return;
            LastTriggeredSeKey = seKey;
            GameServices.Audio?.PlaySe(seKey);
        }

        private void RefreshResult(BattleSimulator sim)
        {
            var reward = _runner.LastReward?.Ok == true ? _runner.LastReward.Value : null;
            bool submitted = reward?.Result != null;
            BattleResult result = reward?.Result ?? sim.Result();
            bool won = result.Outcome == BattleOutcome.Win;

            string leadCharId = ResolveLeadCharacterId();
            if (submitted && won)
            {
                if (!string.IsNullOrEmpty(leadCharId)) TriggerVoice(leadCharId + "/battle_win");
                TriggerSe("se/battle_win");
            }
            else if (submitted)
            {
                TriggerSe("se/battle_lose");
            }

            SetTextLocalized(_resultTitle, !submitted ? "ui.battle.validation_unavailable" : won ? "ui.battle.complete" : "ui.battle.failed");
            _resultTitle.color = submitted && won ? UiTheme.GoldBright : new Color(1f, .48f, .43f);
            if (_resultStarsBanner != null)
            {
                _resultStarsBanner.gameObject.SetActive(submitted);
                if (!won || reward == null)
                {
                    _resultStarsBanner.text = "☆  ☆  ☆";
                    _resultStarsBanner.color = new Color(0.55f, 0.58f, 0.66f, 0.85f);
                }
                else
                {
                    int starCount = Mathf.Clamp(reward.Stars, 0, 3);
                    string s1 = starCount >= 1 ? "★" : "☆";
                    string s2 = starCount >= 2 ? "★" : "☆";
                    string s3 = starCount >= 3 ? "★" : "☆";
                    _resultStarsBanner.text = $"{s1}  {s2}  {s3}";
                    _resultStarsBanner.color = UiTheme.GoldBright;
                }
            }

            int seconds = result.Ticks / Mathf.Max(1, sim.TicksPerSecond);
            SetTextLocalizedRenderer(_resultLabel, loc =>
            {
                var report = new StringBuilder();
                string stageKey = "stage/" + _runner.StageId + ".name";
                report.AppendLine(loc.Get("text.ui.battle.result_stage", loc.Has(stageKey) ? loc.Get(stageKey) : _runner.StageId, seconds / 60, seconds % 60));
                report.AppendLine(loc.Get("ui.battle.counts", result.EnemiesDefeated, result.Deploys));
                report.AppendLine(loc.Get("ui.battle.ally_hp", sim.AllyBaseLevel, result.AllyBaseHp, result.AllyBaseMaxHp));

                object starsDisplay;
                if (submitted && !won)
                {
                    starsDisplay = "☆☆☆ (0)";
                }
                else if (reward != null)
                {
                    int s = Mathf.Clamp(reward.Stars, 0, 3);
                    starsDisplay = new string('★', s) + new string('☆', 3 - s) + $" ({s})";
                }
                else
                {
                    starsDisplay = loc.Get("ui.battle.unavailable");
                }
                report.AppendLine(loc.Get("ui.battle.stars", starsDisplay));

                if (reward != null)
                {
                    if (won) report.AppendLine(loc.Get(reward.FirstClear ? "ui.battle.first_clear" : "ui.battle.repeat_clear"));
                    if (reward.Items != null && reward.Items.Count > 0)
                    {
                        report.AppendLine(loc.Get("ui.battle.rewards"));
                        foreach (ItemStack item in reward.Items)
                        {
                            string key = "item/" + item.Item + ".name";
                            report.AppendLine((loc.Has(key) ? loc.Get(key) : ShortName(item.Item)) + " ×" + item.N);
                        }
                    }
                    else report.AppendLine(loc.Get(won ? "ui.battle.no_items" : "ui.battle.no_rewards"));
                    if (reward.Unlocked != null && reward.Unlocked.Count > 0)
                    {
                        report.AppendLine(loc.Get("ui.battle.unlocked"));
                        foreach (string unlocked in reward.Unlocked)
                        {
                            string key = "stage/" + unlocked + ".name";
                            report.AppendLine(loc.Has(key) ? loc.Get(key) : ShortName(unlocked));
                        }
                    }
                }
                else
                {
                    report.AppendLine(loc.Get(submitted ? "ui.battle.no_rewards" : "ui.battle.validation_unavailable"));
                    if (_runner.LastReward != null && !_runner.LastReward.Ok)
                        report.AppendLine(UiFeedbackFormatter.Render(loc, _runner.LastReward.Error, false));
                }
                return report.ToString();
            }, ResizeResultText);

            _replayButton.interactable = true;
            _lobbyButton.interactable = true;

            string nextStageId = GetNextUnlockedStageId();
            bool hasNextStage = submitted && won && !string.IsNullOrEmpty(nextStageId);
            if (_nextStageButton != null)
            {
                _nextStageButton.gameObject.SetActive(hasNextStage);
                _nextStageButton.interactable = hasNextStage;
            }

            if (hasNextStage)
            {
                SetButtonAnchors(_replayButton, new Vector2(.06f, .06f), new Vector2(.32f, .19f));
                SetButtonAnchors(_nextStageButton, new Vector2(.36f, .06f), new Vector2(.64f, .19f));
                SetButtonAnchors(_lobbyButton, new Vector2(.68f, .06f), new Vector2(.94f, .19f));
            }
            else
            {
                SetButtonAnchors(_replayButton, new Vector2(.10f, .06f), new Vector2(.44f, .19f));
                SetButtonAnchors(_lobbyButton, new Vector2(.56f, .06f), new Vector2(.90f, .19f));
            }
        }

        private void ResizeResultText()
        {
            if (_resultLabel == null || _resultContent == null || _resultViewport == null) return;
            Canvas.ForceUpdateCanvases();
            float height = _resultLabel.preferredHeight + 24f;
            _resultContent.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(_resultViewport.rect.height, height));
            _resultLabel.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height - 24f);
            Canvas.ForceUpdateCanvases();
            _resultScroll.verticalNormalizedPosition = 1f;
        }

        private void SetTextLocalized(Text target, string key, params object[] args)
        {
            if (target == null) return;
            target.SetLocalized(key, args);
            if (_localizationOverride != null)
            {
                target.GetComponent<LocalizedUiLabel>()?.SetLocalizationService(_localizationOverride);
            }
        }

        private void SetTextLocalizedRenderer(Text target, Func<ILocalizationService, string> factory, Action afterRender = null)
        {
            if (target == null) return;
            target.SetLocalizedRenderer(factory, afterRender);
            if (_localizationOverride != null)
            {
                target.GetComponent<LocalizedUiLabel>()?.SetLocalizationService(_localizationOverride);
            }
        }

        private static Sprite TryLoadCachedSprite(string cacheKey, string[] candidatePaths, Vector2 pivot)
        {
            return AssetService.ResolveStreamingSprite(cacheKey, candidatePaths, pivot, "[BattlePageView]");
        }

        public static Sprite TryLoadBattleUnitSprite(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return null;
            return TryLoadCachedSprite(
                $"battle_unit_{charId}",
                new[]
                {
                    $"Battle/Units/{charId}.png",
                    $"Portraits/{charId}.png"
                },
                new Vector2(0.5f, 0f));
        }

        public static Sprite TryLoadAuraSprite(string auraKey)
        {
            if (string.IsNullOrEmpty(auraKey)) return null;
            return TryLoadCachedSprite(
                $"aura_{auraKey}",
                new[] { $"Battle/Auras/{auraKey}.png" },
                new Vector2(0.5f, 0.5f));
        }

        public static Sprite TryLoadBaseSprite(string baseKey)
        {
            if (string.IsNullOrEmpty(baseKey)) return null;
            return TryLoadCachedSprite(
                $"base_{baseKey}",
                new[] { $"Battle/Bases/{baseKey}.png" },
                new Vector2(0.5f, 0f));
        }

        private void ApplyStageBackground(string stageId)
        {
            _loadedStageBgStageId = stageId;
            if (_boardBgImage == null) return;

            Sprite bgSp = null;
            string bgKey = null;
            GameCore core = ResolveSessionCore();
            if (!string.IsNullOrEmpty(stageId) && core?.Master?.Stages != null && core.Master.Stages.TryGetValue(stageId, out var stage))
            {
                bgKey = stage.Bg;
            }
            if (!string.IsNullOrEmpty(bgKey))
            {
                var assets = GameServices.Assets;
                if (assets != null)
                {
                    Sprite loaded = assets.LoadSprite(bgKey);
                    if (loaded != null && loaded != assets.Placeholder) bgSp = loaded;
                }
                if (bgSp == null)
                {
                    string shortName = bgKey.StartsWith("battle/bg/", StringComparison.Ordinal) ? bgKey.Substring("battle/bg/".Length) : bgKey;
                    bgSp = TryLoadCachedSprite($"battle_bg_{shortName}", new[] { $"Battle/Backgrounds/{shortName}.png" }, new Vector2(0.5f, 0.5f));
                }
            }

            _boardBgImage.sprite = bgSp;
            _boardBgImage.color = bgSp != null ? new Color(0.94f, 0.96f, 1f, 1f) : new Color(.08f, .12f, .16f);
            if (_groundImage != null)
            {
                _groundImage.color = bgSp != null ? new Color(0.04f, 0.06f, 0.10f, 0.12f) : new Color(.24f, .29f, .29f);
            }
        }

        public static bool IsHealerUnit(BattleUnit unit)
        {
            return BattleSimulator.IsHealer(unit);
        }

        private static Vector2 GetBattleUnitDisplaySize(BattleUnit unit, bool hasSprite)
        {
            if (!hasSprite) return new Vector2(62, 76);
            if (unit?.T != null)
            {
                if (!string.IsNullOrEmpty(unit.T.ScaleCategory))
                {
                    if (unit.T.ScaleCategory == "boss") return new Vector2(142, 162);
                    if (unit.T.ScaleCategory == "small") return new Vector2(74, 84);
                    return new Vector2(96, 110);
                }
                if (unit.T.Type == "armored") return new Vector2(142, 162);
                if (unit.T.Id == "en_slime" || unit.T.Id == "en_bat") return new Vector2(74, 84);
            }
            return new Vector2(96, 110);
        }

        private BattleSpriteAtlas TryLoadUnitAtlas(string unitId)
        {
            if (string.IsNullOrEmpty(unitId)) return null;
            if (_unitAtlases.TryGetValue(unitId, out BattleSpriteAtlas cached)) return cached;

            string path = $"Battle/Units/Atlases/{unitId}.png";
            var atlas = File.Exists(Path.Combine(Application.streamingAssetsPath, path))
                ? BattleSpriteAtlas.Create(TryLoadCachedSprite("battle_atlas_" + unitId,
                    new[] { path }, new Vector2(0.5f, 0f)), unitId)
                : null;
            _unitAtlases.Add(unitId, atlas);
            return atlas;
        }

        private void ReleaseUnitAtlases()
        {
            foreach (BattleSpriteAtlas atlas in _unitAtlases.Values) atlas?.Release();
            _unitAtlases.Clear();
        }

        private UnitViewHolder CreateUnit(BattleUnit unit)
        {
            BattleSpriteAtlas atlas = unit.Side == Side.Ally ? TryLoadUnitAtlas(unit.T.Id) : null;
            Sprite battleSprite = atlas != null ? atlas.FirstPose : TryLoadBattleUnitSprite(unit.T.Id);
            bool hasSprite = battleSprite != null;

            Vector2 size = GetBattleUnitDisplaySize(unit, hasSprite);
            GameObject go = Make("BattleUnit_" + unit.Uid, _board, size, Vector2.zero);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.pivot = new Vector2(0.5f, 0f);

            Image image = go.AddComponent<Image>();
            image.color = hasSprite
                ? Color.clear
                : (unit.Side == Side.Ally ? new Color(0.28f, 0.71f, 0.88f) : new Color(0.91f, 0.36f, 0.37f));

            // 單位腳下接觸地面陰影與狀態光環（消除浮空貼紙感，視覺紮根於地面）
            GameObject shadowGo = new GameObject("GroundShadow", typeof(RectTransform), typeof(Image));
            shadowGo.transform.SetParent(go.transform, false);
            RectTransform shRt = shadowGo.GetComponent<RectTransform>();
            shRt.anchorMin = shRt.anchorMax = new Vector2(0.5f, 0f);
            shRt.pivot = new Vector2(0.5f, 0.5f);
            shRt.sizeDelta = new Vector2(size.x * 0.72f, 18f);
            shRt.anchoredPosition = new Vector2(0f, 3f);
            Image shImg = shadowGo.GetComponent<Image>();
            shImg.sprite = UiTheme.GetGroundShadowSprite();
            shImg.raycastTarget = false;
            shadowGo.transform.SetAsFirstSibling();

            GameObject statusAuraGo = new GameObject("StatusAura", typeof(RectTransform), typeof(Image));
            statusAuraGo.transform.SetParent(go.transform, false);
            RectTransform saRt = statusAuraGo.GetComponent<RectTransform>();
            saRt.anchorMin = saRt.anchorMax = new Vector2(0.5f, 0.45f);
            saRt.pivot = new Vector2(0.5f, 0.5f);
            saRt.sizeDelta = new Vector2(size.x * 1.15f, size.y * 1.05f);
            saRt.anchoredPosition = Vector2.zero;
            Image statusAuraImg = statusAuraGo.GetComponent<Image>();
            statusAuraImg.sprite = UiTheme.GetRadialGlowSprite(Color.white);
            statusAuraImg.raycastTarget = false;
            statusAuraImg.enabled = false;
            statusAuraGo.transform.SetSiblingIndex(1);

            bool isHealer = IsHealerUnit(unit);
            if (isHealer)
            {
                GameObject auraGo = new GameObject("HealAura", typeof(RectTransform), typeof(Image));
                auraGo.transform.SetParent(go.transform, false);
                RectTransform aRt = auraGo.GetComponent<RectTransform>();
                aRt.anchorMin = new Vector2(0.5f, 0f);
                aRt.anchorMax = new Vector2(0.5f, 0f);
                aRt.pivot = new Vector2(0.5f, 0.5f);
                float auraWidth = Mathf.Clamp(unit.T != null && unit.T.RangeMilli > 0 ? (unit.T.RangeMilli / 1000f) * 0.75f : 88f, 84f, 160f);

                aRt.sizeDelta = new Vector2(auraWidth, auraWidth * 0.30f);
                aRt.anchoredPosition = new Vector2(0f, 4f);
                Image aImg = auraGo.GetComponent<Image>();
                Sprite auraSp = TryLoadAuraSprite("heal_aura");
                if (auraSp != null)
                {
                    aImg.sprite = auraSp;
                    aImg.color = Color.white;
                }
                else
                {
                    aImg.color = new Color(0.25f, 0.95f, 0.55f, 0.50f);
                }
                auraGo.transform.SetAsFirstSibling();
            }

            Transform visualTransform = null;
            RectTransform visualRect = null;
            Image visualImage = null;
            BattleStrideMesh strideMesh = null;
            float initialScaleX = unit.Side == Side.Enemy ? -1f : 1f;
            if (hasSprite)
            {
                GameObject visualGo = new GameObject("Visual", typeof(RectTransform), typeof(Image));
                visualGo.transform.SetParent(go.transform, false);
                RectTransform vRt = visualGo.GetComponent<RectTransform>();
                ProceduralUiKit.StretchFull(vRt, 0f);
                vRt.pivot = new Vector2(0.5f, 0f);
                if (atlas != null)
                {
                    vRt.anchorMin = vRt.anchorMax = new Vector2(0.5f, 0f);
                    vRt.sizeDelta = Vector2.one * (size.y * 1.5f);
                    vRt.anchoredPosition = new Vector2(0f, -6f);
                }
                else if (unit.Side == Side.Ally && unit.T.Id == "char05_rin")
                {
                    strideMesh = visualGo.AddComponent<BattleStrideMesh>();
                }
                vRt.localScale = new Vector3(initialScaleX, 1f, 1f);
                Image vImg = visualGo.GetComponent<Image>();
                vImg.sprite = battleSprite;
                vImg.color = Color.white;
                vImg.preserveAspect = true;
                visualTransform = visualGo.transform;
                visualRect = vRt;
                visualImage = vImg;
            }
            else
            {
                string code = ShortName(unit.T.Id).Replace(" ", "");
                ProceduralUiKit.CreateText(go.transform, "FallbackCode", code.Substring(0, Mathf.Min(2, code.Length)), Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            }

            // 獨立單位血條
            GameObject hpBarGo = ProceduralUiKit.CreatePanel(go.transform, "HpBar", new Vector2(0.05f, 0f), new Vector2(0.95f, 0f), new Color(0.10f, 0.12f, 0.16f, 0.9f));
            RectTransform hpBarRt = hpBarGo.GetComponent<RectTransform>();
            hpBarRt.pivot = new Vector2(0.5f, 1f);
            hpBarRt.anchoredPosition = new Vector2(0f, -1f);
            hpBarRt.sizeDelta = new Vector2(0f, 5f);
            Color fillCol = unit.Side == Side.Ally ? new Color(0.28f, 0.85f, 0.96f) : new Color(0.95f, 0.36f, 0.36f);
            Image hpFill = ProceduralUiKit.CreatePanel(hpBarGo.transform, "Fill", Vector2.zero, Vector2.one, fillCol).GetComponent<Image>();

            Text hp = ProceduralUiKit.CreateText(go.transform, "Hp", "", Vector2.zero, Vector2.one, 11, Color.white, TextAnchor.LowerCenter, HorizontalWrapMode.Overflow);
            RectTransform hpRt = hp.rectTransform;
            hpRt.anchorMin = new Vector2(0f, 0f);
            hpRt.anchorMax = new Vector2(1f, 0f);
            hpRt.pivot = new Vector2(0.5f, 1f);
            hpRt.anchoredPosition = new Vector2(0f, -7f);
            hpRt.sizeDelta = new Vector2(80f, 16f);

            // 狀態標籤
            Text status = ProceduralUiKit.CreateText(go.transform, "Status", "", Vector2.zero, Vector2.one, 10, new Color(1f, 0.88f, 0.25f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            RectTransform sRt = status.rectTransform;
            sRt.anchorMin = new Vector2(0f, 1f);
            sRt.anchorMax = new Vector2(1f, 1f);
            sRt.pivot = new Vector2(0.5f, 0f);
            sRt.anchoredPosition = new Vector2(0f, 2f);
            sRt.sizeDelta = new Vector2(80f, 16f);

            float idlePhase = (unit.Uid % 7) * 0.9f;
            var holder = new UnitViewHolder
            {
                Root = rt,
                RootImage = image,
                VisualTransform = visualTransform,
                VisualRect = visualRect,
                VisualImage = visualImage,
                Atlas = atlas,
                StrideMesh = strideMesh,
                StatusAuraImage = statusAuraImg,
                GroundShadowRect = shRt,
                GroundShadowImage = shImg,
                HpFillImage = hpFill,
                HpLabel = hp,
                StatusLabel = status,
                LastScaleX = initialScaleX,
                LastAttackTimer = unit.AttackTimer,
                IdlePhase = idlePhase,
                StridePhase = 0f,
                LastDisplayX = unit.X,
                LastStrideStep = 0,
                SpawnDropTimer = Application.isPlaying ? 0.24f : 0f
            };
            _unitViews.Add(unit.Uid, holder);
            return holder;
        }

        private void BuildUi()
        {
            if (_canvas != null) return;
            GameObject root = new GameObject("BattlePageCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            root.transform.SetParent(transform, false);
            _canvas = root.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            GameObject backdropGo = ProceduralUiKit.CreatePanel(root.transform, "Backdrop", new Vector2(0, 0), new Vector2(1, 1), new Color(0.025f, 0.038f, 0.070f));
            ProceduralUiKit.ApplyAtmosphericBackdrop(backdropGo.transform, new Color(0.03f, 0.05f, 0.10f, 0.72f), new Color(0.02f, 0.03f, 0.06f, 0.92f));

            // 全滿版無邊框戰場全景（移除左右與頂部硬邊暗框，天空與海景直達頂緣）
            GameObject boardGo = ProceduralUiKit.CreatePanel(root.transform, "Board", new Vector2(0f, .220f), new Vector2(1f, 1f), new Color(.08f, .12f, .16f));
            _boardBgImage = boardGo.GetComponent<Image>();
            boardGo.AddComponent<RectMask2D>();
            _board = boardGo.GetComponent<RectTransform>();

            // 頂部無邊界大氣霧化戰術列（含標題、特性膠囊、計時與右上暫停/倍速/撤退圓弧膠囊）
            GameObject topBarGo = ProceduralUiKit.CreatePanel(root.transform, "TopBar", new Vector2(0, .895f), new Vector2(1, 1), Color.white);
            UiComponents.StyleTopNavBar(topBarGo);
            _title = ProceduralUiKit.CreateText(root.transform, "Title", "loc:ui.battle.preparing", new Vector2(.025f, .915f), new Vector2(.34f, .985f), 25, UiTheme.GoldBright, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            _title.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_title);
            _enemyTraitsBadgeRoot = ProceduralUiKit.CreatePanel(root.transform, "EnemyTraitsBadge", new Vector2(.36f, .924f), new Vector2(.59f, .978f), Color.white);
            UiComponents.StylePill(_enemyTraitsBadgeRoot.GetComponent<Image>(),
                new Color(0.11f, 0.16f, 0.28f, 0.88f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                UiTheme.GoldHairline, 44, 320, 1.7f);
            _enemyTraitsText = ProceduralUiKit.CreateText(_enemyTraitsBadgeRoot.transform, "Label", "loc:ui.battle.trait_none", new Vector2(0.04f, 0f), new Vector2(0.96f, 1f), 15, UiTheme.ChampagneGold, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _enemyTraitsText.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_enemyTraitsText);
            _clock = ProceduralUiKit.CreateText(root.transform, "Clock", "00:00", new Vector2(.615f, .915f), new Vector2(.715f, .985f), 30, UiTheme.GoldBright, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _clock.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_clock);
            GameObject groundGo = ProceduralUiKit.CreatePanel(_board, "Ground", new Vector2(.032f, .19f), new Vector2(.968f, .25f), new Color(0.015f, 0.025f, 0.05f, 0.16f));
            groundGo.GetComponent<Image>().raycastTarget = false;
            _groundRect = groundGo.GetComponent<RectTransform>();
            _groundImage = groundGo.GetComponent<Image>();

            // 我方主堡視覺建築節點
            Sprite allyBaseSp = TryLoadBaseSprite("ally_base");
            _hasAllyBaseSprite = allyBaseSp != null;
            GameObject allyBaseGo = Make("AllyBaseVisual", _board, new Vector2(210, 210), Vector2.zero);
            _allyBaseRect = allyBaseGo.GetComponent<RectTransform>();
            _allyBaseRect.anchorMin = _allyBaseRect.anchorMax = new Vector2(0.06f, 0.21f);
            _allyBaseRect.pivot = new Vector2(0.5f, 0f);
            _allyBaseRect.anchoredPosition = Vector2.zero;
            _allyBaseImage = allyBaseGo.AddComponent<Image>();
            GameObject allyShadow = new GameObject("BaseShadow", typeof(RectTransform), typeof(Image));
            allyShadow.transform.SetParent(allyBaseGo.transform, false);
            allyShadow.transform.SetAsFirstSibling();
            RectTransform ashRt = allyShadow.GetComponent<RectTransform>();
            ashRt.anchorMin = ashRt.anchorMax = new Vector2(0.5f, 0f);
            ashRt.pivot = new Vector2(0.5f, 0.5f);
            ashRt.sizeDelta = new Vector2(180f, 30f);
            ashRt.anchoredPosition = new Vector2(0f, 6f);
            Image ashImg = allyShadow.GetComponent<Image>();
            ashImg.sprite = UiTheme.GetGroundShadowSprite();
            ashImg.raycastTarget = false;
            if (_hasAllyBaseSprite)
            {
                _allyBaseImage.sprite = allyBaseSp;
                _allyBaseImage.color = Color.white;
                _allyBaseImage.preserveAspect = true;
            }
            else
            {
                _allyBaseImage.color = new Color(0.20f, 0.45f, 0.68f, 0.92f);
            }
            _allyBaseBoardLabel = ProceduralUiKit.CreateText(allyBaseGo.transform, "Label", "", Vector2.zero, Vector2.one, 14, new Color(.68f, .94f, 1f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _allyBaseBoardLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_allyBaseBoardLabel, 0.95f);
            RectTransform abLblRt = _allyBaseBoardLabel.rectTransform;
            abLblRt.anchorMin = new Vector2(0f, 0f);
            abLblRt.anchorMax = new Vector2(1f, 0f);
            abLblRt.pivot = new Vector2(0.5f, 1f);
            abLblRt.anchoredPosition = new Vector2(0f, -6f);
            abLblRt.sizeDelta = new Vector2(40f, 20f);

            // 敵方主堡視覺建築節點
            Sprite enemyBaseSp = TryLoadBaseSprite("enemy_base");
            _hasEnemyBaseSprite = enemyBaseSp != null;
            GameObject enemyBaseGo = Make("EnemyBaseVisual", _board, new Vector2(220, 220), Vector2.zero);
            _enemyBaseRect = enemyBaseGo.GetComponent<RectTransform>();
            _enemyBaseRect.anchorMin = _enemyBaseRect.anchorMax = new Vector2(0.94f, 0.21f);
            _enemyBaseRect.pivot = new Vector2(0.5f, 0f);
            _enemyBaseRect.anchoredPosition = Vector2.zero;
            _enemyBaseImage = enemyBaseGo.AddComponent<Image>();
            GameObject enemyShadow = new GameObject("BaseShadow", typeof(RectTransform), typeof(Image));
            enemyShadow.transform.SetParent(enemyBaseGo.transform, false);
            enemyShadow.transform.SetAsFirstSibling();
            RectTransform eshRt = enemyShadow.GetComponent<RectTransform>();
            eshRt.anchorMin = eshRt.anchorMax = new Vector2(0.5f, 0f);
            eshRt.pivot = new Vector2(0.5f, 0.5f);
            eshRt.sizeDelta = new Vector2(190f, 32f);
            eshRt.anchoredPosition = new Vector2(0f, 6f);
            Image eshImg = enemyShadow.GetComponent<Image>();
            eshImg.sprite = UiTheme.GetGroundShadowSprite();
            eshImg.raycastTarget = false;
            if (_hasEnemyBaseSprite)
            {
                _enemyBaseImage.sprite = enemyBaseSp;
                _enemyBaseImage.color = Color.white;
                _enemyBaseImage.preserveAspect = true;
            }
            else
            {
                _enemyBaseImage.color = new Color(0.52f, 0.16f, 0.22f, 0.92f);
            }
            _enemyBaseBoardLabel = ProceduralUiKit.CreateText(enemyBaseGo.transform, "Label", "loc:ui.battle.enemy_base", Vector2.zero, Vector2.one, 14, new Color(1f, .62f, .56f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _enemyBaseBoardLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_enemyBaseBoardLabel, 0.95f);
            RectTransform ebLblRt = _enemyBaseBoardLabel.rectTransform;
            ebLblRt.anchorMin = new Vector2(0f, 0f);
            ebLblRt.anchorMax = new Vector2(1f, 0f);
            ebLblRt.pivot = new Vector2(0.5f, 1f);
            ebLblRt.anchoredPosition = new Vector2(0f, -6f);
            ebLblRt.sizeDelta = new Vector2(40f, 20f);

            // 戰場左右視角捲動控制圓形浮動紋章鈕（取代窄方條）
            _scrollLeftButton = ProceduralUiKit.CreateButton(_board, "ScrollLeftBtn", "<", new Vector2(0.024f, 0.54f), new Vector2(0.024f, 0.54f), delegate { ScrollBoardBy(-0.2f); }, Color.white, 20);
            RectTransform slRt = _scrollLeftButton.GetComponent<RectTransform>();
            slRt.pivot = new Vector2(0.5f, 0.5f);
            slRt.sizeDelta = new Vector2(52f, 52f);
            UiComponents.StyleCircleMedallion(_scrollLeftButton.image,
                new Color(0.14f, 0.22f, 0.36f, 0.90f),
                new Color(0.05f, 0.09f, 0.18f, 0.94f),
                new Color(0.60f, 0.86f, 1f, 0.78f),
                new Color(1f, 1f, 1f, 0.24f), 96);
            _scrollLeftButton.gameObject.AddComponent<UiButtonFx>();

            _scrollRightButton = ProceduralUiKit.CreateButton(_board, "ScrollRightBtn", ">", new Vector2(0.976f, 0.54f), new Vector2(0.976f, 0.54f), delegate { ScrollBoardBy(0.2f); }, Color.white, 20);
            RectTransform srRt = _scrollRightButton.GetComponent<RectTransform>();
            srRt.pivot = new Vector2(0.5f, 0.5f);
            srRt.sizeDelta = new Vector2(52f, 52f);
            UiComponents.StyleCircleMedallion(_scrollRightButton.image,
                new Color(0.14f, 0.22f, 0.36f, 0.90f),
                new Color(0.05f, 0.09f, 0.18f, 0.94f),
                new Color(0.60f, 0.86f, 1f, 0.78f),
                new Color(1f, 1f, 1f, 0.24f), 96);
            _scrollRightButton.gameObject.AddComponent<UiButtonFx>();

            // 懸浮於戰場頂端天際線的精緻主堡血量條（加微漸層頂部暗幕確保亮色天空下數字絕對清晰）
            UiComponents.AddVerticalScrim(root.transform, new Vector2(0f, .810f), new Vector2(1f, .920f),
                new Color(0.02f, 0.04f, 0.08f, 0.62f), new Color(0.02f, 0.04f, 0.08f, 0f), "HpSkyScrim");
            _allyHp = ProceduralUiKit.CreateText(root.transform, "AllyHp", "", new Vector2(.035f, .862f), new Vector2(.38f, .896f), 16, UiTheme.IvoryText, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            _allyHp.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_allyHp, 0.95f);
            _allyHpPct = ProceduralUiKit.CreateText(root.transform, "AllyHpPct", "", new Vector2(.38f, .862f), new Vector2(.46f, .896f), 16, UiTheme.TacticalCyan, TextAnchor.MiddleRight, HorizontalWrapMode.Overflow);
            _allyHpPct.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_allyHpPct, 0.95f);
            _enemyHpPct = ProceduralUiKit.CreateText(root.transform, "EnemyHpPct", "", new Vector2(.54f, .862f), new Vector2(.62f, .896f), 16, UiTheme.CrimsonAccent, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            _enemyHpPct.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_enemyHpPct, 0.95f);
            _enemyHp = ProceduralUiKit.CreateText(root.transform, "EnemyHp", "", new Vector2(.62f, .862f), new Vector2(.965f, .896f), 16, UiTheme.IvoryText, TextAnchor.MiddleRight, HorizontalWrapMode.Overflow);
            _enemyHp.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_enemyHp, 0.95f);
            _allyBar = Bar(root.transform, new Vector2(.035f, .842f), new Vector2(.46f, .860f), UiTheme.TacticalCyan);
            _enemyBar = Bar(root.transform, new Vector2(.54f, .842f), new Vector2(.965f, .860f), UiTheme.CrimsonAccent);

            // 前線戰術圓弧膠囊雷達條（即時顯示全戰場敵我分佈與當前鏡頭可視範圍）
            GameObject radarScrimGo = ProceduralUiKit.CreatePanel(root.transform, "FrontlineRadarScrim", new Vector2(.250f, .807f), new Vector2(.750f, .8405f), Color.white);
            Image radarScrimImg = radarScrimGo.GetComponent<Image>();
            UiComponents.StylePill(radarScrimImg,
                new Color(0.03f, 0.05f, 0.10f, 0.80f),
                new Color(0.015f, 0.025f, 0.06f, 0.88f),
                new Color(0.95f, 0.82f, 0.48f, 0.40f), 32, 600, 1.5f);
            radarScrimImg.raycastTarget = false;
            GameObject radarGo = ProceduralUiKit.CreatePanel(root.transform, "FrontlineRadar", new Vector2(.265f, .814f), new Vector2(.735f, .834f), Color.white);
            Image radarImg = radarGo.GetComponent<Image>();
            UiComponents.StylePill(radarImg,
                new Color(0.05f, 0.08f, 0.16f, 0.90f),
                new Color(0.03f, 0.05f, 0.11f, 0.95f),
                UiTheme.GoldHairline, 18, 500, 1.2f);
            radarImg.raycastTarget = false;
            _radarBarRect = radarGo.GetComponent<RectTransform>();
            GameObject radarViewGo = ProceduralUiKit.CreatePanel(_radarBarRect, "ViewportBracket", new Vector2(0f, 0f), new Vector2(1f, 1f), new Color(1f, 0.88f, 0.48f, 0.18f));
            radarViewGo.GetComponent<Image>().raycastTarget = false;
            _radarViewportRect = radarViewGo.GetComponent<RectTransform>();
            ProceduralUiKit.CreatePanel(_radarBarRect, "AllyPip", new Vector2(0f, 0.1f), new Vector2(0.015f, 0.9f), UiTheme.TacticalCyan).GetComponent<Image>().raycastTarget = false;
            ProceduralUiKit.CreatePanel(_radarBarRect, "EnemyPip", new Vector2(0.985f, 0.1f), new Vector2(1f, 0.9f), UiTheme.CrimsonAccent).GetComponent<Image>().raycastTarget = false;
            // Quarter scale ticks + crisp gold center midline (x = 0.5) marking the battlefield midpoint.
            AddRadarTick("QuarterTickL", 0.25f, 0.20f, 0.80f, new Color(0.86f, 0.90f, 0.98f, 0.30f), 1f);
            AddRadarTick("QuarterTickR", 0.75f, 0.20f, 0.80f, new Color(0.86f, 0.90f, 0.98f, 0.30f), 1f);
            AddRadarTick("MidlineTick", 0.50f, -0.30f, 1.30f, UiTheme.GoldBright, 1.5f);

            // 主堡特性警示橫幅
            _baseAlertText = ProceduralUiKit.CreateText(root.transform, "BaseAlert", "", new Vector2(0.20f, 0.70f), new Vector2(0.80f, 0.78f), 22, new Color(1f, 0.35f, 0.35f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _baseAlertText.gameObject.SetActive(false);

            // 暫停狀態橫幅
            _pausedBanner = ProceduralUiKit.CreatePanel(root.transform, "PausedBanner", new Vector2(0.25f, 0.52f), new Vector2(0.75f, 0.62f), new Color(0.04f, 0.06f, 0.10f, 0.90f));
            _pausedBannerText = ProceduralUiKit.CreateText(_pausedBanner.transform, "Label", "loc:ui.battle.paused_banner", Vector2.zero, Vector2.one, 22, new Color(1f, 0.85f, 0.35f), TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _pausedBanner.SetActive(false);

            // 技能發動全螢幕閃光層
            GameObject flashGo = ProceduralUiKit.CreatePanel(root.transform, "ScreenFlash", Vector2.zero, Vector2.one, new Color(1f, 0.96f, 0.82f, 0f));
            _screenFlashImage = flashGo.GetComponent<Image>();
            _screenFlashImage.raycastTarget = false;
            flashGo.SetActive(false);

            // 大招 / 出擊動漫速度線 Cut-in 面板
            _skillCutInPanel = ProceduralUiKit.CreatePanel(root.transform, "SkillCutInPanel", new Vector2(0.04f, 0.67f), new Vector2(0.43f, 0.79f), new Color(0.03f, 0.055f, 0.12f, 0.90f));
            GameObject spdGo = ProceduralUiKit.CreatePanel(_skillCutInPanel.transform, "Speedlines", Vector2.zero, Vector2.one, Color.white);
            Image spdImg = spdGo.GetComponent<Image>();
            spdImg.sprite = UiTheme.GetSpeedlinesSprite();
            spdImg.raycastTarget = false;
            GameObject cutSlashGo = ProceduralUiKit.CreatePanel(_skillCutInPanel.transform, "SlashBand", new Vector2(0.08f, 0f), new Vector2(0.82f, 1f), Color.white);
            Image cutSlashImg = cutSlashGo.GetComponent<Image>();
            cutSlashImg.sprite = UiTheme.GetDiagonalBannerSlashSprite(new Color(0.95f, 0.72f, 0.20f, 0.24f), new Color(1f, 0.92f, 0.58f, 0.65f));
            cutSlashImg.raycastTarget = false;
            ProceduralUiKit.CreatePanel(_skillCutInPanel.transform, "GoldBorderTop", new Vector2(0f, 0.96f), new Vector2(1f, 1f), UiTheme.GoldBright);
            ProceduralUiKit.CreatePanel(_skillCutInPanel.transform, "GoldBorderBottom", new Vector2(0f, 0f), new Vector2(1f, 0.04f), UiTheme.GoldBright);
            GameObject avatar = ProceduralUiKit.CreatePanel(_skillCutInPanel.transform, "AvatarFrame", new Vector2(0.04f, 0.06f), new Vector2(0.22f, 0.94f), new Color(0.2f, 0.35f, 0.5f, 0.8f));
            _skillCutInPortraitImage = avatar.GetComponent<Image>();
            _skillCutInPortraitFallback = ProceduralUiKit.CreateText(avatar.transform, "Label", "loc:ui.battle.portrait_empty", Vector2.zero, Vector2.one, 14, Color.white, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);

            _skillCutInTitle = ProceduralUiKit.CreateText(_skillCutInPanel.transform, "CutInTitle", "", new Vector2(0.24f, 0.48f), new Vector2(0.95f, 0.90f), 25, UiTheme.GoldBright, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap);
            _skillCutInTitle.resizeTextForBestFit = true;
            _skillCutInTitle.resizeTextMinSize = 13;
            _skillCutInTitle.resizeTextMaxSize = 25;
            _skillCutInTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_skillCutInTitle, 0.96f);
            _skillCutInSubtitle = ProceduralUiKit.CreateText(_skillCutInPanel.transform, "CutInSubtitle", "", new Vector2(0.24f, 0.08f), new Vector2(0.97f, 0.51f), 17, UiTheme.IvoryText, TextAnchor.MiddleLeft, HorizontalWrapMode.Wrap);
            _skillCutInSubtitle.resizeTextForBestFit = true;
            _skillCutInSubtitle.resizeTextMinSize = 12;
            _skillCutInSubtitle.resizeTextMaxSize = 17;
            ProceduralUiKit.AddTextShadow(_skillCutInSubtitle, 0.9f);
            _skillCutInPanel.SetActive(false);

            // 跨接縫大氣漸層羽化層（無縫融化戰場下緣與底部編隊區，零硬切邊線）
            UiComponents.AddVerticalScrim(root.transform, new Vector2(0f, .218f), new Vector2(1f, .335f),
                new Color(0.020f, 0.038f, 0.090f, 0.00f), new Color(0.020f, 0.038f, 0.090f, 0.94f), "BoardBottomBlendScrim");
            GameObject bottomGo = ProceduralUiKit.CreatePanel(root.transform, "Bottom", new Vector2(0, 0), new Vector2(1, .222f), Color.white);
            Image bottomImg = bottomGo.GetComponent<Image>();
            bottomImg.sprite = ProceduralUiKit.GetGradientSprite(32, 64,
                new Color(0.020f, 0.038f, 0.090f, 0.94f),
                new Color(0.015f, 0.028f, 0.070f, 0.98f));
            bottomImg.raycastTarget = false;

            // 能量條、升級鈕與戰況計數（底欄上方精簡圓弧膠囊戰術列）
            _energy = ProceduralUiKit.CreateText(root.transform, "Energy", "", new Vector2(.022f, .186f), new Vector2(.36f, .222f), 19, UiTheme.GoldBright, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            _energy.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_energy);
            _energyBar = Bar(root.transform, new Vector2(.022f, .163f), new Vector2(.36f, .179f), UiTheme.ChampagneGold);
            _upgradeButton = ProceduralUiKit.CreateButton(root.transform, "UpgradeBtn", "loc:ui.battle.upgrade", new Vector2(.405f, .164f), new Vector2(.595f, .218f), Upgrade, Color.white, 16, 3f, HorizontalWrapMode.Overflow);
            UiComponents.StyleBlade(_upgradeButton, UiTheme.BladeStyle.TacticalCyan, 12);
            _upgradeLabel = _upgradeButton.GetComponentInChildren<Text>();
            if (_upgradeLabel != null) _upgradeLabel.fontStyle = FontStyle.Bold;
            _autoSkillButton = ProceduralUiKit.CreateButton(root.transform, "AutoSkillBtn", "loc:ui.battle.auto_skill_off",
                new Vector2(.61f, .164f), new Vector2(.785f, .218f), ToggleAutoSkill, Color.white, 17, 3f, HorizontalWrapMode.Overflow);
            UiComponents.StyleBlade(_autoSkillButton, UiTheme.BladeStyle.ObsidianGlass, 12);
            _autoSkillLabel = _autoSkillButton.GetComponentInChildren<Text>();
            GameObject statusChipGo = ProceduralUiKit.CreatePanel(root.transform, "StatusChip", new Vector2(.80f, .168f), new Vector2(.978f, .214f), Color.white);
            UiComponents.StylePill(statusChipGo.GetComponent<Image>(),
                new Color(0.10f, 0.15f, 0.26f, 0.88f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                UiTheme.GoldHairline, 42, 260, 1.6f);
            statusChipGo.GetComponent<Image>().raycastTarget = false;
            _status = ProceduralUiKit.CreateText(root.transform, "Status", "", new Vector2(.80f, .168f), new Vector2(.978f, .214f), 16, UiTheme.IvoryText, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _status.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_status);

            // 右上懸浮圓弧膠囊控制列（暫停 / 倍速 / 撤退）
            _pauseButton = ProceduralUiKit.CreateButton(root.transform, "PauseBtn", "loc:ui.battle.pause", new Vector2(.73f, .924f), new Vector2(.805f, .978f), TogglePause, Color.white, 15, 3f, HorizontalWrapMode.Overflow);
            UiComponents.StyleBlade(_pauseButton, UiTheme.BladeStyle.ObsidianGlass, 10);
            _pauseLabel = _pauseButton.GetComponentInChildren<Text>();
            _speedButton = ProceduralUiKit.CreateButton(root.transform, "SpeedBtn", "", new Vector2(.813f, .924f), new Vector2(.892f, .978f), ToggleSpeed, Color.white, 15, 3f, HorizontalWrapMode.Overflow);
            UiComponents.StyleBlade(_speedButton, UiTheme.BladeStyle.ObsidianGlass, 10);
            _speedLabel = _speedButton.GetComponentInChildren<Text>();
            _retreatButton = ProceduralUiKit.CreateButton(root.transform, "RetreatBtn", "loc:ui.battle.retreat", new Vector2(.900f, .924f), new Vector2(.978f, .978f), Retreat, Color.white, 15, 3f, HorizontalWrapMode.Overflow);
            UiComponents.StyleBlade(_retreatButton, UiTheme.BladeStyle.CrimsonDanger, 10);

            // 10 格一線全畫幅幹員出兵卡槽（有角色顯示滿版立繪＋暗幕＋切角費用晶片；空槽為極簡低調待命插槽）
            Sprite slotCardSprite = UiTheme.GetChamferedSprite(
                new Color(0.96f, 0.98f, 1f, 0.96f),
                new Color(0.70f, 0.76f, 0.86f, 0.98f),
                new Color(1f, 1f, 1f, 0.86f), 10, false, true);
            Sprite scrimGrad = ProceduralUiKit.GetGradientSprite(32, 64, new Color(0.02f, 0.035f, 0.08f, 0f), new Color(0.02f, 0.035f, 0.08f, 0.94f));
            for (int i = 0; i < 10; i++)
            {
                int slot = i;
                float x0 = .020f + i * .0964f;
                Button b = ProceduralUiKit.CreateButton(root.transform, "SlotBtn_" + i, "", new Vector2(x0, .014f), new Vector2(x0 + .089f, .148f), delegate { _runner.TapSlot(slot); }, new Color(.12f, .18f, .25f), 13, 3f, HorizontalWrapMode.Overflow);
                b.image.sprite = slotCardSprite;
                b.image.type = Image.Type.Sliced;
                b.gameObject.AddComponent<UiButtonFx>();

                // 滿版角色半身立繪（置於最底層）
                GameObject portraitGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                portraitGo.transform.SetParent(b.transform, false);
                portraitGo.transform.SetAsFirstSibling();
                RectTransform pRt = portraitGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0.03f, 0.11f);
                pRt.anchorMax = new Vector2(0.97f, 0.97f);
                pRt.offsetMin = pRt.offsetMax = Vector2.zero;
                Image pImg = portraitGo.GetComponent<Image>();
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;
                pImg.enabled = false;

                // 底部漸層暗幕（讓滿版立繪上的角色名與狀態字清晰易讀）
                GameObject scrimGo = new GameObject("PortraitScrim", typeof(RectTransform), typeof(Image));
                scrimGo.transform.SetParent(b.transform, false);
                scrimGo.transform.SetSiblingIndex(1);
                ProceduralUiKit.ApplyStretch(scrimGo.GetComponent<RectTransform>(), new Vector2(0.02f, 0.02f), new Vector2(0.98f, 0.64f));
                Image scrimImg = scrimGo.GetComponent<Image>();
                scrimImg.sprite = scrimGrad;
                scrimImg.raycastTarget = false;
                scrimGo.SetActive(false);

                // 頂部稀有度光條
                GameObject topAccentGo = new GameObject("TopAccent", typeof(RectTransform), typeof(Image));
                topAccentGo.transform.SetParent(b.transform, false);
                topAccentGo.transform.SetSiblingIndex(2);
                ProceduralUiKit.ApplyStretch(topAccentGo.GetComponent<RectTransform>(), new Vector2(0.08f, 0.96f), new Vector2(0.92f, 1.00f));
                Image topAccentImg = topAccentGo.GetComponent<Image>();
                topAccentImg.color = UiTheme.ChampagneGold;
                topAccentImg.raycastTarget = false;
                topAccentGo.SetActive(false);

                Text mainLabel = b.GetComponentInChildren<Text>();
                mainLabel.fontStyle = FontStyle.Bold;
                mainLabel.transform.SetAsLastSibling();
                ProceduralUiKit.AddTextShadow(mainLabel, 0.96f);
                RectTransform mainRt = mainLabel.rectTransform;
                mainRt.anchorMin = new Vector2(0.06f, 0.12f);
                mainRt.anchorMax = new Vector2(0.94f, 0.56f);
                mainRt.offsetMin = mainRt.offsetMax = Vector2.zero;

                // 右上切角黑曜石費用晶片
                GameObject costBgGo = ProceduralUiKit.CreateUiObject("CostBadgeBg", b.transform);
                ProceduralUiKit.ApplyStretch(costBgGo.GetComponent<RectTransform>(), new Vector2(0.48f, 0.74f), new Vector2(0.96f, 0.95f));
                Image costBgImg = costBgGo.AddComponent<Image>();
                UiComponents.StyleChamferedCard(costBgImg, UiTheme.GoldHairline, 4, true, 0.92f);
                costBgImg.raycastTarget = false;
                costBgGo.SetActive(false);

                Text costLabel = ProceduralUiKit.CreateText(b.transform, "CostLabel", "", new Vector2(0.48f, 0.74f), new Vector2(0.96f, 0.95f), 13, UiTheme.GoldBright, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
                costLabel.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(costLabel, 0.95f);
                costLabel.gameObject.SetActive(false);

                GameObject cdGo = ProceduralUiKit.CreatePanel(b.transform, "CooldownOverlay", Vector2.zero, Vector2.one, new Color(0.02f, 0.04f, 0.08f, 0.68f));
                cdGo.GetComponent<Image>().raycastTarget = false;
                cdGo.SetActive(false);

                Image chargeFill = Bar(b.transform, new Vector2(0.05f, 0.03f), new Vector2(0.95f, 0.105f), UiTheme.TacticalCyan);
                chargeFill.gameObject.SetActive(false);
                chargeFill.transform.parent.gameObject.SetActive(false);

                // Skill-ready frame: crisp gold inner rim + soft outer halo rim that breathes (pulse is PlayMode-only).
                GameObject readyGlowGo = ProceduralUiKit.CreateUiObject("ReadyGlow", b.transform);
                ProceduralUiKit.StretchFull(readyGlowGo.GetComponent<RectTransform>());
                AddOutlineFrame(readyGlowGo.transform, "ReadyRim", new Color(1f, 0.94f, 0.68f, 1f), 0f, 7, 1.4f);
                Image readyHalo = AddOutlineFrame(readyGlowGo.transform, "ReadyHalo", new Color(1f, 0.78f, 0.30f, 0.90f), 4f, 6, 2.0f);
                UiPulseGlow readyPulse = readyHalo.gameObject.AddComponent<UiPulseGlow>();
                readyPulse.Speed = 4.2f;
                readyPulse.MinAlpha = 0.30f;
                readyPulse.MaxAlpha = 0.95f;
                readyGlowGo.SetActive(false);

                _slotHolders.Add(new SlotViewHolder
                {
                    Button = b,
                    Label = mainLabel,
                    PortraitImage = pImg,
                    PortraitScrim = scrimImg,
                    TopAccentStrip = topAccentImg,
                    CostBadgeBg = costBgImg,
                    CostLabel = costLabel,
                    CooldownOverlay = cdGo.GetComponent<RectTransform>(),
                    SkillChargeFill = chargeFill,
                    ReadyGlow = readyGlowGo
                });
            }

            _resultBackdrop = ProceduralUiKit.CreatePanel(root.transform, "ResultBackdrop", Vector2.zero, Vector2.one, new Color(.025f, .04f, .07f, .70f));
            _resultBackdrop.GetComponent<Image>().raycastTarget = true;
            _resultPanel = ProceduralUiKit.CreatePanel(root.transform, "Result", new Vector2(.20f, .16f), new Vector2(.80f, .84f), Color.white);
            UiComponents.StyleEditorialCard(_resultPanel.GetComponent<Image>(), goldAccent: true, alphaBoost: 0.98f);
            _resultTitle = ProceduralUiKit.CreateText(_resultPanel.transform, "ResultTitle", "loc:ui.battle.report", new Vector2(.06f, .86f), new Vector2(.94f, .97f), 32, UiTheme.GoldBright, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _resultTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_resultTitle);
            _resultStarsBanner = ProceduralUiKit.CreateText(_resultPanel.transform, "ResultStars", "★  ★  ★", new Vector2(.08f, .76f), new Vector2(.92f, .86f), 40, UiTheme.GoldBright, TextAnchor.MiddleCenter, HorizontalWrapMode.Overflow);
            _resultStarsBanner.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_resultStarsBanner, 0.96f);
            GameObject viewport = new GameObject("ResultViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            viewport.transform.SetParent(_resultPanel.transform, false);
            Image viewportImage = viewport.GetComponent<Image>();
            viewportImage.color = new Color(1f, 1f, 1f, 0f);
            viewportImage.raycastTarget = true;
            _resultViewport = viewport.GetComponent<RectTransform>();
            _resultViewport.anchorMin = new Vector2(.08f, .24f);
            _resultViewport.anchorMax = new Vector2(.92f, .74f);
            _resultViewport.offsetMin = _resultViewport.offsetMax = Vector2.zero;
            GameObject content = new GameObject("ResultContent", typeof(RectTransform));
            content.transform.SetParent(viewport.transform, false);
            _resultContent = content.GetComponent<RectTransform>();
            _resultContent.anchorMin = new Vector2(0f, 1f);
            _resultContent.anchorMax = new Vector2(1f, 1f);
            _resultContent.pivot = new Vector2(.5f, 1f);
            _resultContent.sizeDelta = new Vector2(0f, _resultViewport.rect.height);
            _resultLabel = ProceduralUiKit.CreateText(content.transform, "ResultBody", "", Vector2.zero, Vector2.one, 18, Color.white, TextAnchor.UpperLeft, HorizontalWrapMode.Overflow);
            _resultLabel.rectTransform.anchorMin = new Vector2(0f, 1f);
            _resultLabel.rectTransform.anchorMax = new Vector2(1f, 1f);
            _resultLabel.rectTransform.pivot = new Vector2(.5f, 1f);
            _resultLabel.rectTransform.anchoredPosition = new Vector2(0f, -12f);
            _resultLabel.rectTransform.sizeDelta = new Vector2(-28f, _resultViewport.rect.height - 24f);
            _resultLabel.verticalOverflow = VerticalWrapMode.Overflow;
            _resultScroll = _resultPanel.AddComponent<ScrollRect>();
            _resultScroll.viewport = _resultViewport;
            _resultScroll.content = _resultContent;
            _resultScroll.horizontal = false;
            _resultScroll.vertical = true;
            _resultScroll.movementType = ScrollRect.MovementType.Clamped;
            _resultScroll.inertia = false;
            _replayButton = ProceduralUiKit.CreateButton(_resultPanel.transform, "ReplayBtn", "loc:ui.battle.replay", new Vector2(.10f, .06f), new Vector2(.44f, .19f), Replay, Color.white, 17, 3f, HorizontalWrapMode.Overflow);
            ProceduralUiKit.StyleButton(_replayButton, ProceduralUiKit.UiButtonStyle.SecondaryCyan, 14);
            _nextStageButton = ProceduralUiKit.CreateButton(_resultPanel.transform, "NextStageBtn", "loc:ui.battle.next", new Vector2(.36f, .06f), new Vector2(.64f, .19f), OnClickNextStage, Color.white, 17, 3f, HorizontalWrapMode.Overflow);
            ProceduralUiKit.StyleButton(_nextStageButton, ProceduralUiKit.UiButtonStyle.PrimaryGold, 14);
            _nextStageButton.gameObject.SetActive(false);
            _lobbyButton = ProceduralUiKit.CreateButton(_resultPanel.transform, "LobbyBtn", "loc:ui.action.back", new Vector2(.56f, .06f), new Vector2(.90f, .19f), Retreat, Color.white, 17, 3f, HorizontalWrapMode.Overflow);
            ProceduralUiKit.StyleButton(_lobbyButton, ProceduralUiKit.UiButtonStyle.GlassNeutral, 14);
            HideResult();

            if (_localizationOverride != null)
            {
                foreach (var label in root.GetComponentsInChildren<LocalizedUiLabel>(true))
                {
                    label.SetLocalizationService(_localizationOverride);
                }
            }
        }

        private void Upgrade()
        {
            if (_runner?.Sim == null) return;
            int? cost = _runner.Sim.EnergyUpgradeCost;
            if (cost.HasValue && _runner.Sim.EnergyMilli >= (long)cost.Value * 1000L)
            {
                _runner.UpgradeEnergy();
            }
        }

        private void TogglePause() { if (_runner != null) _runner.Paused = !_runner.Paused; }
        private void ToggleAutoSkill()
        {
            if (_runner == null || !_runner.IsRunning) return;
            _runner.AutoSkillEnabled = !_runner.AutoSkillEnabled;
            SetTextLocalized(_autoSkillLabel, _runner.AutoSkillEnabled ? "ui.battle.auto_skill_on" : "ui.battle.auto_skill_off");
        }
        private void ToggleSpeed()
        {
            if (_runner == null) return;
            if (_runner.Speed < 1.5f) _runner.Speed = 2f;
            else if (_runner.Speed < 3.5f) _runner.Speed = 4f;
            else _runner.Speed = 1f;
        }

        private void HideResult()
        {
            if (_resultBackdrop != null) _resultBackdrop.SetActive(false);
            if (_resultPanel != null) _resultPanel.SetActive(false);
        }

        public void Retreat()
        {
            GameServices.Audio?.StopVoice();
            HideResult();
            _runner?.Abort();
            if (_wasActive) LeaveBattle();
        }

        private void Replay()
        {
            if (!IsResultPanelOpen || _runner == null || _runner.IsRunning) return;
            GameServices.Audio?.StopVoice();
            string stageId = _runner != null ? _runner.StageId : null;
            if (!string.IsNullOrEmpty(stageId)) _runner.StartBattle(stageId);
        }

        public void OnClickNextStage()
        {
            if (!IsResultPanelOpen || _runner == null || _runner.IsRunning ||
                _runner.LastReward?.Ok != true || _runner.LastReward.Value?.Result?.Outcome != BattleOutcome.Win) return;
            GameServices.Audio?.StopVoice();
            string nextStageId = GetNextUnlockedStageId();
            if (!string.IsNullOrEmpty(nextStageId) && _runner != null)
            {
                _runner.StartBattle(nextStageId);
            }
        }

        private static void SetButtonAnchors(Button btn, Vector2 min, Vector2 max)
        {
            if (btn == null) return;
            RectTransform rt = btn.GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = min;
                rt.anchorMax = max;
                rt.offsetMin = rt.offsetMax = Vector2.zero;
            }
        }

        private void ClearUnitMarkers()
        {
            if (_board != null)
                foreach (Transform child in _board)
                    if (child.name.StartsWith("BattleUnit_")) SafeDestroy(child.gameObject);
            _unitViews.Clear();
            for (int i = 0; i < _radarPips.Count; i++)
            {
                if (_radarPips[i] != null) _radarPips[i].gameObject.SetActive(false);
            }
            ClearCombatEffects();
        }

        private void ClearCombatEffects()
        {
            _pendingSkillBanners.Clear();
            _unitHealPulseTimers.Clear();
            for (int i = 0; i < _floatingTexts.Count; i++)
            {
                _floatingTexts[i].Active = false;
                if (_floatingTexts[i].Root != null) _floatingTexts[i].Root.SetActive(false);
            }
            for (int i = 0; i < _vfxBursts.Count; i++)
            {
                _vfxBursts[i].Active = false;
                if (_vfxBursts[i].Root != null) _vfxBursts[i].Root.SetActive(false);
            }
            for (int i = 0; i < _projectiles.Count; i++)
            {
                _projectiles[i].Active = false;
                if (_projectiles[i].Root != null) _projectiles[i].Root.SetActive(false);
            }
            for (int i = 0; i < _slashArcs.Count; i++)
            {
                _slashArcs[i].Active = false;
                if (_slashArcs[i].Root != null) _slashArcs[i].Root.SetActive(false);
            }
            for (int i = 0; i < _deathGhosts.Count; i++)
            {
                _deathGhosts[i].Active = false;
                if (_deathGhosts[i].Root != null) _deathGhosts[i].Root.SetActive(false);
            }
            for (int i = 0; i < _dustPuffs.Count; i++)
            {
                _dustPuffs[i].Active = false;
                if (_dustPuffs[i].Root != null) _dustPuffs[i].Root.SetActive(false);
            }
            if (_screenFlashImage != null) _screenFlashImage.gameObject.SetActive(false);
            _screenFlashTimer = 0f;
            if (_skillCutInPanel != null) _skillCutInPanel.SetActive(false);
            _cutInTimer = 0f;
            _activeCutInIsSkill = false;
            _activeCutInCharId = null;
            _activeCutInSkillName = null;
            if (_skillCutInPortraitImage != null) _skillCutInPortraitImage.sprite = null;
            if (_baseAlertText != null) _baseAlertText.gameObject.SetActive(false);
            _baseAlertTimer = 0f;
            if (_cannonBeamImage != null) _cannonBeamImage.gameObject.SetActive(false);
            if (_boardBgImage != null) _boardBgImage.rectTransform.anchoredPosition = Vector2.zero;
            _cannonBeamTimer = 0f;
            _boardShakeTimer = 0f;
            _boardShakeDuration = 0f;
            _boardShakeStrength = 0f;
            _hitSeCooldown = 0f;
            _allyBaseHitTimer = 0f;
            _enemyBaseHitTimer = 0f;
        }

        private static float Ratio(int value, int max) { return max > 0 ? Mathf.Clamp01((float)value / max) : 0f; }

        private static void SetFill(Image image, float value)
        {
            RectTransform rt = image.rectTransform;
            Vector2 max = rt.anchorMax;
            max.x = Mathf.Clamp01(value);
            rt.anchorMax = max;
            rt.offsetMax = new Vector2(0, rt.offsetMax.y);
        }

        private static string ShortName(string id) { return ProceduralUiKit.ResolveUnitName(id); }

        private static Image Bar(Transform parent, Vector2 min, Vector2 max, Color color)
        {
            GameObject back = ProceduralUiKit.CreatePanel(parent, "Bar", min, max, Color.white);
            Image backImg = back.GetComponent<Image>();
            UiComponents.StylePill(backImg,
                new Color(0.05f, 0.09f, 0.18f, 0.90f),
                new Color(0.03f, 0.05f, 0.11f, 0.95f),
                new Color(color.r, color.g, color.b, 0.55f), 18, 320, 1.4f);
            backImg.raycastTarget = false;

            GameObject fill = ProceduralUiKit.CreatePanel(back.transform, "Fill", new Vector2(0f, 0.08f), new Vector2(1f, 0.92f), Color.white);
            Image fillImg = fill.GetComponent<Image>();
            UiComponents.StylePill(fillImg,
                Color.Lerp(color, Color.white, 0.24f),
                color,
                new Color(1f, 1f, 1f, 0.55f), 16, 240, 0.8f);
            fillImg.raycastTarget = false;
            return fillImg;
        }

        private void AddRadarTick(string name, float x, float yMin, float yMax, Color color, float halfWidth)
        {
            if (_radarBarRect == null) return;
            GameObject tickGo = ProceduralUiKit.CreatePanel(_radarBarRect, name, new Vector2(x, yMin), new Vector2(x, yMax), color);
            RectTransform tickRt = tickGo.GetComponent<RectTransform>();
            tickRt.offsetMin = new Vector2(-halfWidth, 0f);
            tickRt.offsetMax = new Vector2(halfWidth, 0f);
            tickGo.GetComponent<Image>().raycastTarget = false;
        }

        // Outline-only chamfered rim (transparent interior) used for the skill-ready slot glow.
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

        private static GameObject Make(string name, Transform parent, Vector2 size, Vector2 pos)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0, 0);
            rt.pivot = new Vector2(.5f, 0);
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
            return go;
        }

        private static void SafeDestroy(GameObject go)
        {
            if (go == null) return;
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }
    }
}
