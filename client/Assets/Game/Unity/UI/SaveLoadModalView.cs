#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using Game.Core.Persistence;
using Game.Core.Story;
using Game.Core.Story.MiniScript;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Unity.UI
{
    /// <summary>
    /// 多槽位雙層存讀檔彈窗介面 (design/14_ui_screens.md §12、Task M3-2)。
    /// 支援 Save（存檔模式）與 Load（讀檔模式），
    /// 列出手動槽位 slot_001～slot_006 與快速/自動槽位 quick_1、auto_1。
    /// 讀取空槽位時安全攔截並回傳 slot_not_found，保護當前劇本進度。
    /// </summary>
    public sealed class SaveLoadModalView : UnityScreenBase
    {
        public enum ModalMode
        {
            Save,
            Load
        }

        private static readonly string[] DefaultSlots = new string[]
        {
            "slot_001", "slot_002", "slot_003", "slot_004", "slot_005", "slot_006", "quick_1", "auto_1"
        };

        private RectTransform _modalPanel;
        private Text _titleText;
        private Button _closeButton;
        private Text _statusText;

        private readonly List<GameObject> _slotItemObjects = new List<GameObject>();
        private readonly List<Text> _slotLabelTexts = new List<Text>();
        private readonly List<Text> _slotDetailTexts = new List<Text>();
        private readonly List<Button> _slotActionButtons = new List<Button>();
        private readonly List<Text> _slotActionButtonTexts = new List<Text>();

        private StoryPlayerView _storyPlayerView;
        private StorySaveService _saveService;
        private MiniScript _currentScript;

        public ModalMode CurrentMode { get; private set; } = ModalMode.Save;
        public string LastError { get; private set; } = string.Empty;
        public IReadOnlyList<string> SupportedSlots => DefaultSlots;

        public override string ScreenId => "SaveLoadModalUI";

        public void Open(ModalMode mode, StoryPlayerView playerView, StorySaveService saveService, MiniScript script)
        {
            CurrentMode = mode;
            _storyPlayerView = playerView;
            _saveService = saveService ?? GameServices.StorySaves;
            if (_storyPlayerView != null && _saveService != null) _storyPlayerView.SetSaveService(_saveService);
            _currentScript = script;
            GameServices.Clearing -= OnServicesClearing;
            if (GameServices.Core != null) GameServices.Clearing += OnServicesClearing;
            LastError = string.Empty;

            EnsureUIHierarchy();
            RefreshSlots();
            gameObject.SetActive(true);
            _canvas.enabled = true;
            _canvas.sortingOrder = 100;
            if (GameServices.Navigator != null && !ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
                GameServices.Navigator.Push(this);
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            _storyPlayerView = null;
            _saveService = null;
            _currentScript = null;
            LastError = string.Empty;
            foreach (var detail in _slotDetailTexts) detail.SetUiText(string.Empty);
            _statusText?.SetUiText(string.Empty);
            gameObject.SetActive(false);
        }

        private void OnDestroy() { GameServices.Clearing -= OnServicesClearing; }

        public void Close()
        {
            gameObject.SetActive(false);
            if (GameServices.Navigator != null && ReferenceEquals(GameServices.Navigator.CurrentScreen, this))
            {
                GameServices.Navigator.Pop();
            }
        }

        public override bool OnBackRequested()
        {
            if (gameObject.activeSelf)
            {
                Close();
                return true;
            }
            return false;
        }

        public void EnsureUIHierarchy()
        {
            if (_modalPanel != null) return;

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

            // 1. 半透明遮罩
            GameObject maskGo = ProceduralUiKit.CreateUiObject("DimMask", transform);
            RectTransform maskRt = maskGo.GetComponent<RectTransform>();
            ProceduralUiKit.StretchFull(maskRt);
            Image maskImg = maskGo.AddComponent<Image>();
            maskImg.color = new Color(0.01f, 0.02f, 0.05f, 0.78f);
            Button maskBtn = maskGo.AddComponent<Button>();
            maskBtn.onClick.AddListener(Close);

            // 2. 主彈窗面板 (中央 76% 區域)
            GameObject modalGo = ProceduralUiKit.CreateUiObject("ModalPanel", transform);
            _modalPanel = modalGo.GetComponent<RectTransform>();
            _modalPanel.anchorMin = new Vector2(0.12f, 0.08f);
            _modalPanel.anchorMax = new Vector2(0.88f, 0.92f);
            _modalPanel.offsetMin = Vector2.zero;
            _modalPanel.offsetMax = Vector2.zero;

            Image mImg = modalGo.AddComponent<Image>();
            UiComponents.StyleSoftPanel(mImg, UiTheme.GoldHairline, 28, 0.96f);

            // 標題列
            _titleText = CreateLabel(_modalPanel, "TitleText", "loc:ui.save.title", new Vector2(0.04f, 0.905f), new Vector2(0.70f, 0.98f), 26, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            _titleText.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_titleText);

            // 關閉按鈕
            GameObject cGo = ProceduralUiKit.CreateUiObject("CloseBtn", _modalPanel);
            RectTransform cRt = cGo.GetComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0.86f, 0.915f);
            cRt.anchorMax = new Vector2(0.965f, 0.975f);
            cRt.offsetMin = Vector2.zero;
            cRt.offsetMax = Vector2.zero;
            cGo.AddComponent<Image>();
            _closeButton = cGo.AddComponent<Button>();
            UiComponents.StyleBlade(_closeButton, UiTheme.BladeStyle.CrimsonDanger, 10);
            _closeButton.onClick.AddListener(Close);
            Text cLbl = CreateLabel(cRt, "Lbl", "loc:ui.common.close", Vector2.zero, Vector2.one, 17, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            cLbl.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(cLbl);

            // 狀態列
            _statusText = CreateLabel(_modalPanel, "StatusText", "", new Vector2(0.04f, 0.02f), new Vector2(0.96f, 0.065f), 16, UiTheme.SlateSubtext, TextAnchor.MiddleLeft);

            // 槽位列表容器
            GameObject scrollGo = ProceduralUiKit.CreateUiObject("SlotsContainer", _modalPanel);
            RectTransform sRt = scrollGo.GetComponent<RectTransform>();
            sRt.anchorMin = new Vector2(0.04f, 0.08f);
            sRt.anchorMax = new Vector2(0.96f, 0.89f);
            sRt.offsetMin = Vector2.zero;
            sRt.offsetMax = Vector2.zero;

            float slotHeightNorm = 1.0f / DefaultSlots.Length;
            for (int i = 0; i < DefaultSlots.Length; i++)
            {
                int index = i;
                string slotId = DefaultSlots[i];

                float yMax = 1.0f - i * slotHeightNorm - 0.01f;
                float yMin = 1.0f - (i + 1) * slotHeightNorm + 0.01f;

                GameObject slotGo = ProceduralUiKit.CreateUiObject("Slot_" + slotId, sRt);
                RectTransform slotRt = slotGo.GetComponent<RectTransform>();
                slotRt.anchorMin = new Vector2(0f, yMin);
                slotRt.anchorMax = new Vector2(1f, yMax);
                slotRt.offsetMin = Vector2.zero;
                slotRt.offsetMax = Vector2.zero;

                Image slotBg = slotGo.AddComponent<Image>();
                UiComponents.StylePill(slotBg,
                    new Color(0.10f, 0.15f, 0.26f, 0.86f),
                    new Color(0.05f, 0.08f, 0.16f, 0.92f),
                    new Color(0.45f, 0.84f, 1f, 0.42f), 68, 600, 1.6f);

                // Slot ID 標籤
                Text lbl = CreateLabel(slotRt, "SlotIdText", slotId.ToUpper(), new Vector2(0.042f, 0.1f), new Vector2(0.20f, 0.9f), 18, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
                lbl.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(lbl);
                lbl.SetLocalized("ui.save.slot", i + 1);

                // Slot 詳細資訊
                Text detail = CreateLabel(slotRt, "DetailText", "loc:ui.save.empty", new Vector2(0.22f, 0.1f), new Vector2(0.78f, 0.9f), 16, UiTheme.IvoryText, TextAnchor.MiddleLeft);
                ProceduralUiKit.AddTextShadow(detail);

                // 操作按鈕
                GameObject actGo = ProceduralUiKit.CreateUiObject("ActionBtn", slotRt);
                RectTransform actRt = actGo.GetComponent<RectTransform>();
                actRt.anchorMin = new Vector2(0.80f, 0.16f);
                actRt.anchorMax = new Vector2(0.975f, 0.84f);
                actRt.offsetMin = Vector2.zero;
                actRt.offsetMax = Vector2.zero;

                actGo.AddComponent<Image>();
                Button actBtn = actGo.AddComponent<Button>();
                UiComponents.StyleBlade(actBtn, UiTheme.BladeStyle.TacticalCyan, 10);
                actBtn.onClick.AddListener(() => OnClickSlotAction(slotId));

                Text actTxt = CreateLabel(actRt, "Txt", "loc:ui.action.execute", Vector2.zero, Vector2.one, 17, Color.white, TextAnchor.MiddleCenter);
                actTxt.fontStyle = FontStyle.Bold;
                ProceduralUiKit.AddTextShadow(actTxt);

                _slotItemObjects.Add(slotGo);
                _slotLabelTexts.Add(lbl);
                _slotDetailTexts.Add(detail);
                _slotActionButtons.Add(actBtn);
                _slotActionButtonTexts.Add(actTxt);
            }
        }

        public void RefreshSlots()
        {
            EnsureUIHierarchy();

            if (_titleText != null)
            {
                _titleText.SetLocalized(CurrentMode == ModalMode.Save ? "ui.save.save_title" : "ui.save.load_title");
            }

            for (int i = 0; i < DefaultSlots.Length; i++)
            {
                string slotId = DefaultSlots[i];
                StorySlot slotData = _saveService != null ? _saveService.Load(slotId) : null;

                if (_slotActionButtonTexts[i] != null)
                {
                    _slotActionButtonTexts[i].SetLocalized(CurrentMode == ModalMode.Save ? "ui.save.save" : "ui.save.load");
                }

                if (_slotDetailTexts[i] != null)
                {
                    if (slotData != null)
                    {
                        object memoStr = string.IsNullOrEmpty(slotData.Memo) ? (object)string.Empty
                            : Game.Core.Localization.LocalizedTextBinding.Key("ui.save.memo_wrapper", slotData.Memo.StartsWith("loc:", StringComparison.Ordinal)
                                ? Game.Core.Localization.LocalizedTextBinding.Key(slotData.Memo) : (object)slotData.Memo);
                        _slotDetailTexts[i].SetLocalized("text.ui.save.detail", slotData.Node, memoStr, slotData.SavedAtUtc);
                        _slotDetailTexts[i].color = Color.white;
                    }
                    else
                    {
                        _slotDetailTexts[i].SetUiText("loc:ui.save.empty");
                        _slotDetailTexts[i].color = new Color(0.6f, 0.6f, 0.6f);
                    }
                }
            }
        }

        private void OnClickSlotAction(string slotId)
        {
            if (CurrentMode == ModalMode.Save)
            {
                SaveToSlot(slotId, "loc:ui.save.memo_manual");
            }
            else
            {
                LoadFromSlot(slotId);
            }
        }

        public bool SaveToSlot(string slotId, string memo = null)
        {
            if (_saveService == null && _storyPlayerView?.SaveService != null)
            {
                _saveService = _storyPlayerView.SaveService;
            }
            if (_saveService == null)
            {
                LastError = "save_service_null";
                return false;
            }

            IStoryRunner runner = _storyPlayerView?.Presenter?.Runner;
            if (runner == null)
            {
                LastError = "runner_null";
                return false;
            }

            var slot = _saveService.Save(slotId, runner, staging: _storyPlayerView.CaptureStaging(), memo: memo, scriptId: _storyPlayerView.CurrentScriptId);
            if (slot != null)
            {
                LastError = string.Empty;
                if (_statusText != null) _statusText.SetLocalized("ui.save.saved", slotId);
                RefreshSlots();
                return true;
            }

            LastError = "save_failed";
            return false;
        }

        public bool LoadFromSlot(string slotId)
        {
            if (_saveService == null && _storyPlayerView?.SaveService != null)
            {
                _saveService = _storyPlayerView.SaveService;
            }
            if (_saveService == null)
            {
                LastError = "save_service_null";
                return false;
            }

            StorySlot slot = _saveService.Load(slotId);
            if (slot == null)
            {
                LastError = "slot_not_found";
                if (_statusText != null) _statusText.SetLocalized("text.ui.save.slot_empty", slotId);
                return false;
            }

            if (_storyPlayerView == null || (!string.IsNullOrEmpty(slot.ScriptId) && slot.ScriptId != _storyPlayerView.CurrentScriptId))
            {
                if (GameServices.Core == null)
                {
                    LastError = "game_not_ready";
                    if (_statusText != null) _statusText.SetUiText("loc:ui.save.not_ready");
                    return false;
                }
                if (string.IsNullOrEmpty(slot.ScriptId) || Path.GetFileName(slot.ScriptId) != slot.ScriptId)
                {
                    LastError = "saved_script_missing";
                    if (_statusText != null) _statusText.SetUiText("loc:text.ui.save.no_script");
                    return false;
                }
                try
                {
                    string fileName = slot.ScriptId.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ? slot.ScriptId : slot.ScriptId + ".txt";
                    string scriptPath = Path.Combine(Application.streamingAssetsPath, "Story", fileName);
                    var script = MiniScript.Parse(File.ReadAllText(scriptPath));
                    var player = FindAnyObjectByType<StoryPlayerView>(FindObjectsInactive.Include);
                    if (player == null) player = new GameObject("StoryPlayerUI").AddComponent<StoryPlayerView>();
                    player.SetSaveService(_saveService);
                    if (!player.LoadAndPlay(slot.ScriptId, script, GameServices.Core, false, resumeSlot: slot, navigate: false))
                    {
                        LastError = "load_apply_failed";
                        if (_statusText != null) _statusText.SetUiText("loc:text.ui.save.invalid_position");
                        return false;
                    }
                    Close();
                    if (GameServices.Navigator != null && !ReferenceEquals(GameServices.Navigator.CurrentScreen, player))
                        GameServices.Navigator.Push(player);
                    else player.gameObject.SetActive(true);
                    LastError = string.Empty;
                    return true;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
                {
                    LastError = "saved_script_unavailable";
                    if (_statusText != null) _statusText.SetLocalized("text.ui.save.script_error", ex.Message);
                    return false;
                }
            }

            if (_storyPlayerView != null)
            {
                MiniScript script = _currentScript ?? _storyPlayerView.CurrentScript;
                IStoryRunner runner = _storyPlayerView.Presenter?.Runner;
                if (runner != null && script != null)
                {
                    bool ok = _storyPlayerView.RestoreSlot(slot, script, _saveService);
                    if (ok)
                    {
                        LastError = string.Empty;
                        Close();
                        return true;
                    }
                }
            }

            LastError = "load_apply_failed";
            return false;
        }

        public StorySlot GetSlotData(string slotId)
        {
            return _saveService != null ? _saveService.Load(slotId) : null;
        }

        private static Text CreateLabel(Transform parent, string name, string text, Vector2 aMin, Vector2 aMax, int fontSize, Color color, TextAnchor align)
        {
            GameObject go = ProceduralUiKit.CreateUiObject(name, parent);
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;

            Text txt = go.AddComponent<Text>();
            txt.font = ProceduralUiKit.GetDefaultFont();
            txt.fontSize = fontSize;
            txt.alignment = align;
            txt.color = color;
            txt.SetUiText(text);
            return txt;
        }
    }
}
#endif
