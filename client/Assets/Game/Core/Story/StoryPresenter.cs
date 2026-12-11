using System;
using System.Collections.Generic;
using Game.Core.UI;
using Game.Core.Localization;

namespace Game.Core.Story
{
    public sealed class BacklogEntry
    {
        public string Speaker { get; }
        public string TextKey { get; }
        public string VoiceId { get; }

        public BacklogEntry(string speaker, string textKey, string voiceId = null)
        {
            Speaker = speaker;
            TextKey = textKey;
            VoiceId = voiceId;
        }
    }

    public interface IStoryView : IView
    {
        void SetSpeaker(string name);
        void SetDialogue(string textKey);
        void ShowOptions(IReadOnlyList<string> optionKeys);
        void HideOptions();
        void SetBackground(string bgId, string variant);
        void SetCharacterVisible(string characterId, bool visible);
        void SetCharacterExpression(string characterId, string expression);
        void SetCharacterMotion(string characterId, string motion);
        void SetCg(string cgId);
        void SetUiVisible(bool visible);
        void UpdateBacklog(IReadOnlyList<BacklogEntry> history);
        void PlayBgm(string bgmId);
        void PlaySe(string seId);
        void PlayVoice(string voiceId);
    }

    public interface IStoryCharacterOptionsView
    {
        void SetCharacterOptions(string characterId, IReadOnlyList<string> options);
    }

    /// <summary>
    /// ADV 劇情播放器 Presenter，實作 IStoryPresenter。
    /// 負責協同 IStoryRunner、StoryPlaybackController、Backlog 與各種播放模式（Auto、Skip、UI 隱藏、快照存檔）。
    /// </summary>
    public sealed class StoryPresenter : PresenterBase<IStoryView>, IStoryPresenter
    {
        private readonly List<BacklogEntry> _backlog = new List<BacklogEntry>();
        private string _lastVoiceId;
        private ILocalizationService _localization;
        public ILocalizationService Localization => _localization;
        private string _displayedSpeaker = string.Empty;
        private string _displayedTextKey = string.Empty;

        public StoryPlaybackController Controller { get; }
        public IStoryRunner Runner => Controller.Runner;
        public GameCore Core => Controller.Core;

        public IReadOnlyList<BacklogEntry> Backlog => _backlog;
        public string DisplayedSpeakerKey => _displayedSpeaker;
        public string DisplayedTextKey => _displayedTextKey;

        public bool IsAutoPlay { get; private set; }
        public bool IsFastForward { get; private set; }
        public bool IsUiHidden { get; private set; }

        public float AutoPlayDelaySec { get; set; } = 1.5f;

        public StoryPresenter(StoryPlaybackController controller, ILocalizationService localization = null)
        {
            Controller = controller ?? throw new ArgumentNullException(nameof(controller));
            _localization = localization;
        }

        public void SetLocalization(ILocalizationService localization)
        {
            if (_localization != null) _localization.LocaleChanged -= OnLocaleChanged;
            _localization = localization;
            if (View != null && _localization != null) _localization.LocaleChanged += OnLocaleChanged;
            SyncCurrentLine(recordHistory: false);
        }

        public void Start(string node = "Start")
        {
            if (Runner == null) return;
            Runner.Start(node);
            Advance();
        }

        public override void Initialize()
        {
            InitializeInternal(recordCurrentLine: true);
        }

        public void InitializeFromSave()
        {
            bool wasRecallMode = Controller.IsRecallMode;
            Controller.IsRecallMode = true;
            try { InitializeInternal(recordCurrentLine: !ShouldSkipDuplicateCurrentLine()); }
            finally { Controller.IsRecallMode = wasRecallMode; }
        }

        private void InitializeInternal(bool recordCurrentLine)
        {
            base.Initialize();
            if (Runner != null && Runner.CurrentLine == null && Runner.CurrentOptions.Count == 0 && !Runner.IsEnded && !string.IsNullOrEmpty(Runner.CurrentNodeName))
            {
                Advance();
            }
            else
            {
                SyncCurrentLine(recordHistory: recordCurrentLine);
            }
        }

        private bool ShouldSkipDuplicateCurrentLine()
        {
            var line = Runner?.CurrentLine;
            if (line == null || _backlog.Count == 0) return false;
            var last = _backlog[_backlog.Count - 1];
            return string.Equals(last.Speaker ?? string.Empty, line.Speaker ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(last.TextKey ?? string.Empty, line.TextKey ?? string.Empty, StringComparison.Ordinal);
        }

        public void RestoreHistory(IEnumerable<BacklogEntry> entries, string lastSpeakerKey = null, string lastTextKey = null)
        {
            _backlog.Clear();
            if (entries != null)
            {
                foreach (var entry in entries)
                {
                    if (entry != null && !string.IsNullOrEmpty(entry.TextKey))
                    {
                        _backlog.Add(new BacklogEntry(entry.Speaker ?? string.Empty, entry.TextKey, entry.VoiceId));
                    }
                }
            }
            _displayedSpeaker = lastSpeakerKey ?? string.Empty;
            _displayedTextKey = lastTextKey ?? string.Empty;
            if (View != null)
            {
                View.SetSpeaker(DisplaySpeaker(_displayedSpeaker));
                View.SetDialogue(DisplayText(_displayedTextKey));
                UpdateLocalizedBacklog();
            }
        }

        protected override void OnViewAttached()
        {
            if (_localization == null) return;
            _localization.LocaleChanged -= OnLocaleChanged;
            _localization.LocaleChanged += OnLocaleChanged;
        }

        protected override void OnViewDetached()
        {
            if (_localization != null) _localization.LocaleChanged -= OnLocaleChanged;
        }

        private void OnLocaleChanged(string locale)
        {
            SyncCurrentLine(recordHistory: false);
        }

        private string DisplayText(string key)
        {
            if (string.IsNullOrEmpty(key) || _localization == null) return key ?? string.Empty;
            return _localization.Has(key) || _localization.Has(key, _localization.FallbackLocale) || key.StartsWith("loc:", StringComparison.OrdinalIgnoreCase)
                ? _localization.Get(key) : key;
        }

        private string DisplaySpeaker(string speaker)
        {
            if (_localization == null || string.IsNullOrEmpty(speaker)) return speaker ?? string.Empty;
            if (speaker.Equals("Narrator", StringComparison.OrdinalIgnoreCase) || speaker == "旁白")
                return _localization.Get("ui.story.narrator");
            var characters = Core?.Master?.Characters;
            if (characters != null)
                foreach (var character in characters)
                {
                    string[] parts = character.Key.Split('_');
                    if (character.Key.Equals(speaker, StringComparison.OrdinalIgnoreCase)
                        || parts.Length > 1 && parts[1].Equals(speaker, StringComparison.OrdinalIgnoreCase))
                        return LocalizationResolver.ResolveCharacterName(_localization, character.Key, character.Value);
                }
            return DisplayText(speaker);
        }

        private void UpdateLocalizedBacklog()
        {
            var history = new List<BacklogEntry>(_backlog.Count);
            foreach (var entry in _backlog)
                history.Add(new BacklogEntry(DisplaySpeaker(entry.Speaker), DisplayText(entry.TextKey), entry.VoiceId));
            View?.UpdateBacklog(history);
        }

        // =========================================================================================
        // 控制器操作與推進
        // =========================================================================================
        public void Advance()
        {
            if (Runner == null || Runner.IsEnded) return;
            if (Runner.CurrentOptions != null && Runner.CurrentOptions.Count > 0) return;

            Controller.Advance();
            SyncCurrentLine();
        }

        public void ChooseOption(int index)
        {
            if (Runner.IsEnded) return;

            Controller.Choose(index);
            View?.HideOptions();
            SyncCurrentLine();
        }

        public void ToggleAutoPlay()
        {
            IsAutoPlay = !IsAutoPlay;
            if (IsAutoPlay)
            {
                IsFastForward = false;
            }
        }

        public void SetFastForward(bool enabled)
        {
            IsFastForward = enabled;
            if (IsFastForward)
            {
                IsAutoPlay = false;
                if (Controller.CanSkipCurrent())
                {
                    Advance();
                }
            }
        }

        public void ToggleHideUi()
        {
            IsUiHidden = !IsUiHidden;
            View?.SetUiVisible(!IsUiHidden);
        }

        public void RestoreUi()
        {
            if (IsUiHidden)
            {
                IsUiHidden = false;
                View?.SetUiVisible(true);
            }
        }

        // =========================================================================================
        // 劇情中快照與回溯入口
        // =========================================================================================
        public StorySnapshot CreateSnapshot()
        {
            return Runner?.Snapshot();
        }

        public void RestoreSnapshot(StorySnapshot snapshot)
        {
            if (snapshot == null || Runner == null) return;
            Runner.Restore(snapshot);
            SyncCurrentLine();
        }

        private void SyncCurrentLine(bool recordHistory = true)
        {
            if (View == null) return;

            if (Runner.IsEnded)
            {
                _displayedSpeaker = string.Empty;
                _displayedTextKey = string.Empty;
                View.SetDialogue(string.Empty);
                View.SetSpeaker(string.Empty);
                View.HideOptions();
                UpdateLocalizedBacklog();
                return;
            }

            var opts = Runner.CurrentOptions;
            if (opts != null && opts.Count > 0)
            {
                var optKeys = new List<string>();
                for (int i = 0; i < opts.Count; i++)
                {
                    optKeys.Add(DisplayText(opts[i].TextKey));
                }
                View.ShowOptions(optKeys);
            }
            else
            {
                View.HideOptions();
            }

            var line = Runner.CurrentLine;
            if (line != null)
            {
                string speaker = line.Speaker ?? string.Empty;
                string text = line.TextKey ?? string.Empty;

                _displayedSpeaker = speaker;
                _displayedTextKey = text;

                // 寫入 Backlog
                if (recordHistory && !string.IsNullOrEmpty(text))
                {
                    var entry = new BacklogEntry(speaker, text, _lastVoiceId);
                    _backlog.Add(entry);
                }
            }
            View.SetSpeaker(DisplaySpeaker(_displayedSpeaker));
            View.SetDialogue(DisplayText(_displayedTextKey));
            UpdateLocalizedBacklog();
            if (recordHistory) _lastVoiceId = null;
        }

        // =========================================================================================
        // 實作 IStoryPresenter 演出指令
        // =========================================================================================
        public void Bg(string sceneId, string variant = null)
        {
            View?.SetBackground(sceneId, variant);
        }

        public void Show(string characterId, IReadOnlyList<string> options = null)
        {
            View?.SetCharacterVisible(characterId, true);
            (View as IStoryCharacterOptionsView)?.SetCharacterOptions(characterId, options);
        }

        public void Hide(string characterId)
        {
            View?.SetCharacterVisible(characterId, false);
        }

        public void Expr(string characterId, string expression)
        {
            View?.SetCharacterExpression(characterId, expression);
        }

        public void Motion(string characterId, string motion)
        {
            View?.SetCharacterMotion(characterId, motion);
        }

        public void Cg(string cgId)
        {
            View?.SetCg(cgId);
        }

        public void Bgm(string bgmId)
        {
            View?.PlayBgm(bgmId);
        }

        public void Se(string seId)
        {
            View?.PlaySe(seId);
        }

        public void Voice(string voiceId)
        {
            _lastVoiceId = voiceId;
            View?.PlayVoice(voiceId);
        }

        public void Wait(float seconds) { }
        public void Fade(IReadOnlyList<string> args = null) { }
        public void Shake(IReadOnlyList<string> args = null) { }
    }
}
