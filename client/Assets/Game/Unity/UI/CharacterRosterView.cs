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
    /// 部隊名冊與角色養成系統 (OPT-5, ARCH-04)
    /// 包含左側角色列表滾動切換、中央立繪/徽章展示、右側屬性/技能詳情，
    /// 以及「升級」、「覺醒突破」與「同卡進階」三大核心養成操作。
    /// </summary>
    public sealed class CharacterRosterView : UnityScreenBase, ICharacterDetailView
    {
        public override string ScreenId => "Screen_CharacterRoster";
        public override Selectable DefaultFocus => _rosterSearchInput != null ? _rosterSearchInput : _backButton;

        private CharacterDetailPresenter _presenter;
        private GameCore _core;
        private GameCore _subscribedCore;
        private bool _usesInstalledCore;

        // UI 組件參照
        private GameObject _canvasRoot;
        private Transform _rosterContent;
        private Text _screenTitleLabel;
        private Text _galleryProgressLabel;
        private Text _charNameTitle;
        private Text _rarityBadge;
        private Text _levelLabel;
        private Text _hpStatLabel;
        private Text _atkStatLabel;
        private Text _rangeStatLabel;
        private Text _costStatLabel;
        private Text _roleStatLabel;
        private Text _skillNameLabel;
        private Text _skillDescLabel;
        private Text _awakenStarsLabel;
        private Text _affectionLabel;
        private Text _materialsStripLabel;
        private Text _messageLabel;
        private Image _portraitImage;
        private Button _levelUpButton;
        private Button _awakenButton;
        private Button _advanceButton;
        private Button _backButton;
        private InputField _rosterSearchInput;
        private ScrollRect _rosterScroll;
        private Button _ownershipFilterButton;
        private Button _rarityFilterButton;
        private Button _roleFilterButton;
        private Button _sortFilterButton;
        private Game.Core.Localization.ILocalizationService _subscribedLocalization;
        private string _searchQuery = string.Empty;
        private string _rarityFilter = string.Empty;
        private string _roleFilter = string.Empty;
        private bool _showUnowned;

        private enum RosterSortMode
        {
            Name,
            Rarity,
            Role
        }

        private RosterSortMode _sortMode = RosterSortMode.Name;

        private readonly Dictionary<string, Button> _characterCardButtons = new Dictionary<string, Button>();
        private readonly Dictionary<string, Text> _cardInfoTexts = new Dictionary<string, Text>();

        // 當前選取狀態與測試屬性
        public string SelectedCharId { get; private set; }
        public string CurrentArtKey { get; private set; }
        public CharacterState CurrentCharacterState { get; private set; }
        public int CurrentMaxLevel { get; private set; }
        public string LastMessage { get; private set; }
        public string LastError { get; private set; }

        public Text LevelLabel => _levelLabel;
        public Text GradeLabel => _rarityBadge;
        public Text AwakenLabel => _awakenStarsLabel;
        public Button LevelUpButton => _levelUpButton;
        public Button AwakenButton => _awakenButton;
        public Button AdvanceButton => _advanceButton;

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
                var owned = _presenter.GetAllCharacters().FirstOrDefault(c => _presenter.GetCharacterState(c.Id) != null);
                initialChar = owned != null ? owned.Id : "char04_elysia";
            }

            RefreshRosterList();
            SelectCharacter(initialChar);
        }

        public override void OnResume()
        {
            base.OnResume();
            EnsurePresenter();
            RefreshRosterList();
            if (!string.IsNullOrEmpty(SelectedCharId))
            {
                SelectCharacter(SelectedCharId);
            }
        }

        public override void OnPop()
        {
            base.OnPop();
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

        public void InitializeForTesting(GameCore core = null, CharacterDetailPresenter presenter = null)
        {
            _core = core ?? GameServices.Core;
            _usesInstalledCore = presenter == null && ReferenceEquals(_core, GameServices.Core);
            _presenter = presenter ?? new CharacterDetailPresenter(_core);
            _presenter.AttachView(this);
            RegisterServiceLifetime();
            if (_canvasRoot == null) BuildUi();
            if (_canvasRoot != null) _canvasRoot.SetActive(true);
            RefreshRosterList();
        }

        private void EnsurePresenter()
        {
            if (_usesInstalledCore && GameServices.Core != null && !ReferenceEquals(_core, GameServices.Core))
            {
                _presenter?.DetachView();
                _presenter = null;
            }
            if (_presenter == null)
            {
                _core = GameServices.Core;
                _usesInstalledCore = _core != null;
                if (_core != null)
                {
                    _presenter = new CharacterDetailPresenter(_core);
                    _presenter.AttachView(this);
                    RegisterServiceLifetime();
                }
            }
        }

        private void RegisterServiceLifetime()
        {
            GameServices.Clearing -= OnServicesClearing;
            if (_usesInstalledCore) GameServices.Clearing += OnServicesClearing;
            SubscribeLocalization();
            UnregisterCoreEvents();
            if (_core != null)
            {
                _subscribedCore = _core;
                _subscribedCore.Bus.Subscribe(OnDomainEventChanged);
            }
        }

        private void SubscribeLocalization()
        {
            var localization = GameServices.Localization;
            if (ReferenceEquals(_subscribedLocalization, localization)) return;
            UnsubscribeLocalization();
            _subscribedLocalization = localization;
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged += OnLocaleChanged;
        }

        private void UnsubscribeLocalization()
        {
            if (_subscribedLocalization != null) _subscribedLocalization.LocaleChanged -= OnLocaleChanged;
            _subscribedLocalization = null;
        }

        private void OnLocaleChanged(string locale)
        {
            RefreshRosterList();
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
            if (_presenter == null) return;
            RefreshRosterList();
            if (!string.IsNullOrEmpty(SelectedCharId))
            {
                SelectCharacter(SelectedCharId);
            }
        }

        private void OnServicesClearing()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnsubscribeLocalization();
            UnregisterCoreEvents();
            _presenter?.DetachView();
            _presenter = null;
            _core = null;
            _usesInstalledCore = false;
            CurrentCharacterState = null;
            SelectedCharId = null;
            CurrentArtKey = null;
            if (_portraitImage != null) _portraitImage.sprite = null;
            gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            GameServices.Clearing -= OnServicesClearing;
            UnsubscribeLocalization();
            UnregisterCoreEvents();
            _presenter?.DetachView();
        }

        public void SelectCharacter(string charId)
        {
            if (string.IsNullOrEmpty(charId)) return;
            SelectedCharId = charId;
            EnsurePresenter();
            if (_presenter == null) return;

            CharacterDef def = _presenter.GetCharacterDef(charId);
            CharacterState state = _presenter.GetCharacterState(charId);

            if (state != null)
            {
                _presenter.LoadCharacter(charId);
            }
            else
            {
                DisplayUnowned(def);
            }

            HighlightSelectedCard(charId);
        }

        public void RefreshRosterList()
        {
            if (_presenter == null || _rosterContent == null) return;
            var all = _presenter.GetAllCharacters();
            float scrollPosition = _rosterScroll != null ? _rosterScroll.verticalNormalizedPosition : 1f;
            List<CharacterDef> ordered = SortCharacters(all);

            for (int i = 0; i < ordered.Count; i++)
            {
                CharacterDef def = ordered[i];
                CharacterState state = _presenter.GetCharacterState(def.Id);
                bool owned = state != null;

                Button btn;
                if (!_characterCardButtons.TryGetValue(def.Id, out btn))
                {
                    btn = CreateCharacterCard(def);
                    _characterCardButtons[def.Id] = btn;
                }

                Text infoTxt;
                if (_cardInfoTexts.TryGetValue(def.Id, out infoTxt))
                {
                    string grade = owned ? state.DisplayGrade : def.Rarity;
                    object level = owned ? (object)$"Lv.{state.Level}" : Game.Core.Localization.LocalizedTextBinding.Key("ui.roster.unowned_label");
                    infoTxt.SetLocalized("text.ui.roster.card", grade, Game.Core.Localization.LocalizedTextBinding.Key("char/" + def.Id + ".name"), level);
                    infoTxt.color = owned ? Color.white : new Color(0.6f, 0.65f, 0.7f, 0.8f);
                }

                StyleCharacterCard(btn, owned, def.Rarity, def.Id == SelectedCharId);
                btn.gameObject.SetActive(MatchesRosterFilters(def, owned));
                btn.transform.SetSiblingIndex(i);
            }

            RefreshRosterFilterLabels();
            int ownedCount = ordered.Count(def => _presenter.GetCharacterState(def.Id) != null);
            if (_galleryProgressLabel != null)
                _galleryProgressLabel.SetLocalized("ui.roster.gallery_progress", ownedCount, ordered.Count);
            Canvas.ForceUpdateCanvases();
            RectTransform contentRect = _rosterContent as RectTransform;
            if (contentRect != null) LayoutRebuilder.ForceRebuildLayoutImmediate(contentRect);
            if (_rosterScroll != null) _rosterScroll.verticalNormalizedPosition = scrollPosition;
        }

        public void SetGalleryMode(bool showAllCharacters)
        {
            _showUnowned = showAllCharacters;
            if (showAllCharacters)
            {
                _searchQuery = string.Empty;
                _rarityFilter = string.Empty;
                _roleFilter = string.Empty;
                if (_rosterSearchInput != null) _rosterSearchInput.SetTextWithoutNotify(string.Empty);
            }
            if (_screenTitleLabel != null)
                _screenTitleLabel.SetLocalized(_showUnowned ? "ui.roster.gallery_title" : "ui.roster.title");
            RefreshRosterList();
        }

        private bool MatchesRosterFilters(CharacterDef def, bool owned)
        {
            if (!_showUnowned && !owned) return false;
            if (!string.IsNullOrEmpty(_rarityFilter) && !string.Equals(def.Rarity, _rarityFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(_roleFilter) && !string.Equals(def.Role, _roleFilter, StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(_searchQuery)) return true;

            if (!string.IsNullOrEmpty(def.Id) && def.Id.IndexOf(_searchQuery, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            string name = ProceduralUiKit.ResolveCharacterName(def.Id, def) ?? string.Empty;
            return name.IndexOf(_searchQuery, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private List<CharacterDef> SortCharacters(IEnumerable<CharacterDef> characters)
        {
            IOrderedEnumerable<CharacterDef> ordered;
            switch (_sortMode)
            {
                case RosterSortMode.Rarity:
                    ordered = characters.OrderByDescending(def => RaritySortRank(def.Rarity))
                        .ThenBy(def => ProceduralUiKit.ResolveCharacterName(def.Id, def), StringComparer.CurrentCultureIgnoreCase);
                    break;
                case RosterSortMode.Role:
                    ordered = characters.OrderBy(def => ProceduralUiKit.ResolveDisplayText("loc:ui.role." + (def.Role ?? "unknown"), def.Role), StringComparer.CurrentCultureIgnoreCase)
                        .ThenBy(def => ProceduralUiKit.ResolveCharacterName(def.Id, def), StringComparer.CurrentCultureIgnoreCase);
                    break;
                default:
                    ordered = characters.OrderBy(def => ProceduralUiKit.ResolveCharacterName(def.Id, def), StringComparer.CurrentCultureIgnoreCase);
                    break;
            }

            return ordered.ThenBy(def => def.Id, StringComparer.Ordinal).ToList();
        }

        private static int RaritySortRank(string rarity)
        {
            if (string.Equals(rarity, "UR", StringComparison.OrdinalIgnoreCase)) return 4;
            if (string.Equals(rarity, "SSR", StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(rarity, "SR", StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(rarity, "R", StringComparison.OrdinalIgnoreCase)) return 1;
            return 0;
        }

        private void OnRosterSearchChanged(string query)
        {
            _searchQuery = query ?? string.Empty;
            RefreshRosterList();
        }

        private void ToggleRosterOwnershipFilter()
        {
            _showUnowned = !_showUnowned;
            RefreshRosterList();
        }

        private void CycleRosterRarityFilter()
        {
            string[] options = { string.Empty, "R", "SR", "SSR" };
            int current = Array.IndexOf(options, _rarityFilter ?? string.Empty);
            _rarityFilter = options[(current + 1) % options.Length];
            RefreshRosterList();
        }

        private void CycleRosterRoleFilter()
        {
            string[] options = { string.Empty, "area", "melee", "ranged", "tank" };
            int current = Array.IndexOf(options, _roleFilter ?? string.Empty);
            _roleFilter = options[(current + 1) % options.Length];
            RefreshRosterList();
        }

        private void CycleRosterSort()
        {
            _sortMode = (RosterSortMode)(((int)_sortMode + 1) % 3);
            RefreshRosterList();
        }

        private void RefreshRosterFilterLabels()
        {
            SetRosterFilterLabel(_ownershipFilterButton, "ui.roster.filter.ownership",
                Game.Core.Localization.LocalizedTextBinding.Key(_showUnowned ? "ui.roster.filter.all" : "ui.roster.filter.owned"));
            SetRosterFilterLabel(_rarityFilterButton, "ui.roster.filter.rarity",
                string.IsNullOrEmpty(_rarityFilter) ? Game.Core.Localization.LocalizedTextBinding.Key("ui.roster.filter.all") : _rarityFilter);
            SetRosterFilterLabel(_roleFilterButton, "ui.roster.filter.role",
                string.IsNullOrEmpty(_roleFilter) ? Game.Core.Localization.LocalizedTextBinding.Key("ui.roster.filter.all") : Game.Core.Localization.LocalizedTextBinding.Key("ui.role." + _roleFilter));

            string sortKey = _sortMode == RosterSortMode.Rarity ? "ui.roster.sort.rarity" :
                _sortMode == RosterSortMode.Role ? "ui.roster.sort.role" : "ui.roster.sort.name";
            SetRosterFilterLabel(_sortFilterButton, "ui.roster.filter.sort", Game.Core.Localization.LocalizedTextBinding.Key(sortKey));
        }

        private static void SetRosterFilterLabel(Button button, string key, params object[] arguments)
        {
            Text label = button != null ? button.transform.Find("Label")?.GetComponent<Text>() : null;
            if (label != null) label.SetLocalized(key, arguments);
        }

        private InputField CreateRosterSearchInput(Transform parent)
        {
            GameObject searchGo = ProceduralUiKit.CreatePanel(parent, "SearchInput", new Vector2(0.04f, 0.835f), new Vector2(0.96f, 0.915f), Color.white);
            Image background = searchGo.GetComponent<Image>();
            UiComponents.StylePill(background,
                new Color(0.10f, 0.15f, 0.25f, 0.88f),
                new Color(0.05f, 0.08f, 0.15f, 0.94f),
                UiTheme.GoldHairline, 40, 420, 1.4f);

            InputField input = searchGo.AddComponent<InputField>();
            input.targetGraphic = background;
            input.lineType = InputField.LineType.SingleLine;
            Text inputText = ProceduralUiKit.CreateText(searchGo.transform, "InputText", string.Empty,
                new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.92f), 14, UiTheme.IvoryText, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            inputText.raycastTarget = false;
            Text placeholder = ProceduralUiKit.CreateText(searchGo.transform, "Placeholder", "loc:ui.roster.search_placeholder",
                new Vector2(0.06f, 0.08f), new Vector2(0.94f, 0.92f), 14, UiTheme.MutedText, TextAnchor.MiddleLeft, HorizontalWrapMode.Overflow);
            placeholder.raycastTarget = false;
            input.textComponent = inputText;
            input.placeholder = placeholder;
            input.onValueChanged.AddListener(OnRosterSearchChanged);
            return input;
        }

        private static Button CreateRosterFilterButton(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Action onClick)
        {
            Button button = ProceduralUiKit.CreateButton(parent, name, string.Empty, anchorMin, anchorMax,
                onClick != null ? (UnityEngine.Events.UnityAction)(() => onClick()) : null, Color.white, 12);
            UiComponents.StylePillButton(button,
                new Color(0.12f, 0.17f, 0.28f, 0.88f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                new Color(0.72f, 0.62f, 0.40f, 0.52f), 38, 180, 1.2f);
            Text label = button.transform.Find("Label")?.GetComponent<Text>();
            if (label != null)
            {
                label.fontStyle = FontStyle.Bold;
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 9;
                label.resizeTextMaxSize = 12;
                label.raycastTarget = false;
            }
            return button;
        }

        private void HighlightSelectedCard(string charId)
        {
            foreach (var kvp in _characterCardButtons)
            {
                bool isSelected = kvp.Key == charId;
                bool owned = _presenter != null && _presenter.GetCharacterState(kvp.Key) != null;
                CharacterDef def = _presenter?.GetCharacterDef(kvp.Key);
                StyleCharacterCard(kvp.Value, owned, def?.Rarity, isSelected);
                kvp.Value.transform.localScale = Vector3.one;
            }
        }

        private static void StyleCharacterCard(Button button, bool owned, string rarity, bool selected)
        {
            if (button == null || button.image == null) return;
            Color rCol = UiTheme.RarityColor(rarity);
            Color top = selected ? new Color(0.20f, 0.22f, 0.30f, 0.96f) :
                (owned ? new Color(0.11f, 0.16f, 0.28f, 0.88f) : new Color(0.06f, 0.08f, 0.14f, 0.78f));
            Color bottom = selected ? new Color(0.09f, 0.11f, 0.18f, 0.98f) :
                (owned ? new Color(0.05f, 0.08f, 0.16f, 0.92f) : new Color(0.035f, 0.045f, 0.085f, 0.84f));
            Color border = selected ? UiTheme.GoldBright :
                (owned ? new Color(rCol.r, rCol.g, rCol.b, 0.56f) : new Color(0.48f, 0.56f, 0.68f, 0.26f));
            UiComponents.StylePill(button.image, top, bottom, border, 72, 360, selected ? 2.2f : 1.5f);

            Transform chip = button.transform.Find("RarityChip");
            Image chipImage = chip != null ? chip.GetComponent<Image>() : null;
            if (chipImage != null)
            {
                UiComponents.StylePill(chipImage,
                    new Color(0.10f, 0.14f, 0.24f, owned ? 0.90f : 0.50f),
                    new Color(0.05f, 0.08f, 0.16f, owned ? 0.94f : 0.55f),
                    selected ? UiTheme.GoldBright : new Color(rCol.r, rCol.g, rCol.b, owned ? 0.82f : 0.36f),
                    34, 84, 1.5f);
            }
            Text chipText = chip != null ? chip.GetComponentInChildren<Text>() : null;
            if (chipText != null) chipText.color = owned ? rCol : UiTheme.MutedText;
        }

        // ---- ICharacterDetailView 實作 ----

        public void DisplayDetail(CharacterState character, int maxLevel, string currentArtKey)
        {
            CurrentCharacterState = character;
            CurrentMaxLevel = maxLevel;
            CurrentArtKey = currentArtKey;

            CharacterDef def = _presenter.GetCharacterDef(SelectedCharId);
            string charName = ProceduralUiKit.ResolveCharacterName(SelectedCharId, def);
            _charNameTitle.SetLocalized("char/" + SelectedCharId + ".name");
            _rarityBadge.SetLocalized("ui.roster.grade", character.DisplayGrade);
            _levelLabel.SetUiText($"LV. {character.Level} / {maxLevel}");
            int filledStars = Mathf.Clamp(character.Awaken, 0, 5);
            _awakenStarsLabel.SetLocalized("ui.roster.awaken_stars", new string('★', filledStars) + new string('☆', 5 - filledStars));
            _affectionLabel.gameObject.SetActive(true);
            _affectionLabel.SetLocalized("ui.roster.affection", character.Affection);

            if (def != null && def.Battle != null)
            {
                int displayHp = def.Battle.Hp;
                int displayAtk = def.Battle.Atk;
                var skill = def.Battle.Skill;
                if (_core != null && _core.Growth != null)
                {
                    var cs = _core.GetCharacterCombatStats(SelectedCharId);
                    if (cs != null)
                    {
                        displayHp = cs.Hp;
                        displayAtk = cs.Atk;
                        skill = cs.Skill;
                    }
                }
                _hpStatLabel.SetUiText($"HP  {displayHp:N0}");
                _atkStatLabel.SetUiText($"ATK  {displayAtk:N0}");
                _rangeStatLabel.SetLocalized("ui.roster.range", def.Battle.Range);
                _costStatLabel.SetLocalized("ui.roster.cost", def.Battle.Cost);
                _roleStatLabel.SetLocalized("ui.roster.role", Game.Core.Localization.LocalizedTextBinding.Key("ui.role." + (def.Role ?? "unknown")));

                if (skill != null)
                {
                    _skillNameLabel.SetLocalized("skill/" + skill.Id + ".name");
                    _skillDescLabel.SetLocalizedRenderer(loc => BattleSkillText.Describe(loc, skill));
                }
                else
                {
                    _skillNameLabel.SetUiText("loc:ui.roster.normal_attack");
                    _skillDescLabel.SetUiText("loc:ui.roster.normal_desc");
                }
            }

            _levelUpButton.interactable = character.Level < maxLevel;
            _awakenButton.interactable = character.Awaken < 5;
            _advanceButton.interactable = !(character.CurrentRarity == "UR" && character.Tier >= 5);

            RefreshMaterialsStrip(SelectedCharId, character);
            TryLoadPortrait(SelectedCharId, currentArtKey);
        }

        private void DisplayUnowned(CharacterDef def)
        {
            CurrentCharacterState = null;
            CurrentMaxLevel = 0;
            CurrentArtKey = null;
            string name = ProceduralUiKit.ResolveCharacterName(SelectedCharId, def);
            _charNameTitle.SetLocalized("ui.roster.unowned", Game.Core.Localization.LocalizedTextBinding.Key("char/" + SelectedCharId + ".name"));
            _rarityBadge.SetLocalized("ui.roster.locked_grade", def?.Rarity ?? "R");
            _levelLabel.SetUiText("LV. 0 / 0");
            _awakenStarsLabel.SetUiText("loc:ui.roster.not_awakened");
            int unlockGemReward = _core != null ? _core.GetCharacterUnlockGemReward(SelectedCharId) : 0;
            _affectionLabel.gameObject.SetActive(unlockGemReward > 0);
            if (unlockGemReward > 0)
                _affectionLabel.SetLocalized("ui.roster.unlock_reward", unlockGemReward);

            if (def != null && def.Battle != null)
            {
                _hpStatLabel.SetUiText($"HP  {def.Battle.Hp}");
                _atkStatLabel.SetUiText($"ATK  {def.Battle.Atk}");
                _rangeStatLabel.SetLocalized("ui.roster.range", def.Battle.Range);
                _costStatLabel.SetLocalized("ui.roster.cost", def.Battle.Cost);
                _roleStatLabel.SetLocalized("ui.roster.role", Game.Core.Localization.LocalizedTextBinding.Key("ui.role." + (def.Role ?? "unknown")));
            }

            _levelUpButton.interactable = false;
            _awakenButton.interactable = false;
            _advanceButton.interactable = false;
            RefreshMaterialsStrip(SelectedCharId, null);
            TryLoadPortrait(SelectedCharId, null);
        }

        private void RefreshMaterialsStrip(string charId, CharacterState character)
        {
            if (_materialsStripLabel == null) return;
            var player = _core?.Player;
            if (player == null)
            {
                _materialsStripLabel.SetUiText(string.Empty);
                return;
            }
            string goldId = _core?.Master?.Config?.Growth?.GoldItem ?? "gold";
            long gold = player.ItemCount(goldId);
            long expS = player.ItemCount("exp_s");
            long expM = player.ItemCount("exp_m");
            long expL = player.ItemCount("exp_l");
            string shardId = !string.IsNullOrEmpty(charId) && _core?.Growth != null ? _core.Growth.ShardItem(charId) : string.Empty;
            long shards = !string.IsNullOrEmpty(shardId) ? player.ItemCount(shardId) : 0;
            long cards = !string.IsNullOrEmpty(charId) ? player.ItemCount("card_" + charId) : 0;
            string shardPart = character != null && _core?.Growth != null && character.Awaken < _core.Growth.MaxAwaken
                ? $"{shards}/{_core.Growth.AwakenCost(character.Awaken)}"
                : shards.ToString();
            _materialsStripLabel.SetUiText($"GOLD {gold:N0}  |  EXP {expS}/{expM}/{expL}  |  SHARD {shardPart}  |  CARD {cards}");
        }

        public void ShowSuccessMessage(string message)
        {
            LastMessage = message;
            LastError = null;
            if (Application.isPlaying)
            {
                GameServices.Audio?.PlaySe("se/battle_upgrade");
            }
            RefreshMaterialsStrip(SelectedCharId, CurrentCharacterState);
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

        // ---- 操作按鈕事件 ----

        private void OnClickLevelUp()
        {
            if (string.IsNullOrEmpty(SelectedCharId) || _presenter == null) return;
            _presenter.QuickLevelUp(SelectedCharId);
        }

        private void OnClickAwaken()
        {
            if (string.IsNullOrEmpty(SelectedCharId) || _presenter == null) return;
            _presenter.Awaken(SelectedCharId);
        }

        private void OnClickAdvance()
        {
            if (string.IsNullOrEmpty(SelectedCharId) || _presenter == null) return;
            _presenter.Advance(SelectedCharId);
        }

        // ---- UI 構建 ----

        private void BuildUi()
        {
            _canvasRoot = new GameObject("CharacterRosterCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _canvasRoot.transform.SetParent(transform, false);
            Canvas canvas = _canvasRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = _canvasRoot.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            // 1. 背景底板（星光攝影棚背景）
            GameObject backdropGo = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "Backdrop", Vector2.zero, Vector2.one, new Color(0.03f, 0.05f, 0.10f, 1f));
            ProceduralUiKit.ApplyAtmosphericBackdrop(backdropGo.transform, new Color(0.03f, 0.055f, 0.115f, 0.72f), new Color(0.015f, 0.025f, 0.06f, 0.90f));

            // 2. 頂部無框浮動導航列
            GameObject topBar = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "TopBar", new Vector2(0f, 0.915f), new Vector2(1f, 1f), Color.white);
            UiComponents.StyleTopNavBar(topBar);
            _backButton = ProceduralUiKit.CreateButton(topBar.transform, "BackButton", "loc:ui.action.back", new Vector2(0.02f, 0.20f), new Vector2(0.115f, 0.80f), Close, Color.white, 17);
            UiComponents.StylePillButton(_backButton,
                new Color(0.14f, 0.20f, 0.34f, 0.90f),
                new Color(0.06f, 0.10f, 0.20f, 0.94f),
                new Color(0.95f, 0.52f, 0.56f, 0.72f), 44, 160, 1.8f);
            _screenTitleLabel = ProceduralUiKit.CreateText(topBar.transform, "Title",
                _showUnowned ? "loc:ui.roster.gallery_title" : "loc:ui.roster.title",
                new Vector2(0.138f, 0.15f), new Vector2(0.60f, 0.85f), 28, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            _screenTitleLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_screenTitleLabel);
            _galleryProgressLabel = ProceduralUiKit.CreateText(topBar.transform, "GalleryProgress", "", new Vector2(0.62f, 0.20f), new Vector2(0.98f, 0.80f), 16, UiTheme.ChampagneGold, TextAnchor.MiddleRight);
            _galleryProgressLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_galleryProgressLabel, 0.88f);

            // 3. 左側無框開放式名冊滾動列（移除巨型厚重方框，角色膠囊直接懸浮於星空背景）
            GameObject rosterPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "RosterPanel", new Vector2(0.02f, 0.035f), new Vector2(0.258f, 0.895f), Color.clear);
            rosterPanel.GetComponent<Image>().raycastTarget = false;
            Text rosterHeader = ProceduralUiKit.CreateText(rosterPanel.transform, "Header", "loc:ui.roster.list", new Vector2(0.04f, 0.935f), new Vector2(0.94f, 0.985f), 17, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            rosterHeader.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(rosterHeader);

            _rosterSearchInput = CreateRosterSearchInput(rosterPanel.transform);
            _ownershipFilterButton = CreateRosterFilterButton(rosterPanel.transform, "OwnershipFilterButton",
                new Vector2(0.04f, 0.755f), new Vector2(0.49f, 0.815f), ToggleRosterOwnershipFilter);
            _rarityFilterButton = CreateRosterFilterButton(rosterPanel.transform, "RarityFilterButton",
                new Vector2(0.51f, 0.755f), new Vector2(0.96f, 0.815f), CycleRosterRarityFilter);
            _roleFilterButton = CreateRosterFilterButton(rosterPanel.transform, "RoleFilterButton",
                new Vector2(0.04f, 0.675f), new Vector2(0.49f, 0.735f), CycleRosterRoleFilter);
            _sortFilterButton = CreateRosterFilterButton(rosterPanel.transform, "SortFilterButton",
                new Vector2(0.51f, 0.675f), new Vector2(0.96f, 0.735f), CycleRosterSort);

            GameObject scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(ScrollRect), typeof(RectMask2D));
            scrollGo.transform.SetParent(rosterPanel.transform, false);
            RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0.04f, 0.02f);
            scrollRt.anchorMax = new Vector2(0.96f, 0.655f);
            scrollRt.offsetMin = scrollRt.offsetMax = Vector2.zero;

            GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(scrollGo.transform, false);
            RectTransform contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.sizeDelta = new Vector2(0f, 0f);

            VerticalLayoutGroup vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 10f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childForceExpandHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childControlHeight = false;
            vlg.childControlWidth = true;

            ContentSizeFitter csf = contentGo.GetComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            _rosterScroll = sr;
            _rosterContent = contentGo.transform;

            // 4. 中央無框滿版攝影棚展示舞台（打破方框束縛，旋轉香檳金星象法陣＋浮游星塵＋立繪呼吸）
            GameObject centerPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "CenterPanel", new Vector2(0.265f, 0.02f), new Vector2(0.645f, 0.91f), Color.clear);
            centerPanel.GetComponent<Image>().raycastTarget = false;
            UiComponents.AddHeroAstralBackdrop(centerPanel.transform, new Vector2(0.50f, 0.54f), 540f,
                new Color(0.95f, 0.82f, 0.48f, 0.45f), new Color(0.30f, 0.62f, 1f, 0.30f));
            UiAmbientParticles.Attach(centerPanel.transform,
                new Color(0.98f, 0.86f, 0.52f, 0.56f),
                new Color(0.36f, 0.82f, 1f, 0.46f), 12);

            GameObject pedGo = ProceduralUiKit.CreateUiObject("HoloPedestal", centerPanel.transform);
            ProceduralUiKit.ApplyStretch(pedGo.GetComponent<RectTransform>(), new Vector2(0.14f, 0.12f), new Vector2(0.86f, 0.22f));
            Image pedImg = pedGo.AddComponent<Image>();
            pedImg.sprite = UiTheme.GetRadialGlowSprite(new Color(0.95f, 0.82f, 0.48f, 0.36f));
            pedImg.raycastTarget = false;

            GameObject portraitGo = ProceduralUiKit.CreatePanel(centerPanel.transform, "Portrait", new Vector2(0.02f, 0.14f), new Vector2(0.98f, 0.98f), Color.clear);
            _portraitImage = portraitGo.GetComponent<Image>();
            portraitGo.AddComponent<UiHeroBreather>();

            _charNameTitle = ProceduralUiKit.CreateText(centerPanel.transform, "CharName", "", new Vector2(0.05f, 0.068f), new Vector2(0.95f, 0.145f), 38, UiTheme.IvoryText, TextAnchor.MiddleCenter);
            _charNameTitle.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_charNameTitle, 0.95f);
            UiComponents.AddDiamondDivider(centerPanel.transform, new Vector2(0.22f, 0.056f), new Vector2(0.78f, 0.072f), UiTheme.ChampagneGold, "NameDivider");
            _rarityBadge = ProceduralUiKit.CreateText(centerPanel.transform, "RarityBadge", "", new Vector2(0.05f, 0.008f), new Vector2(0.95f, 0.056f), 19, UiTheme.ChampagneGold, TextAnchor.MiddleCenter);
            _rarityBadge.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_rarityBadge, 0.92f);

            // 5. 右側輕盈柔圓角浮動養成面板（移除巢狀方盒疊加，以流金分隔線區隔資訊層次）
            GameObject rightPanel = ProceduralUiKit.CreatePanel(_canvasRoot.transform, "RightPanel", new Vector2(0.655f, 0.035f), new Vector2(0.98f, 0.895f), Color.white);
            UiComponents.StyleSoftPanel(rightPanel.GetComponent<Image>(), UiTheme.GoldHairline, 28, 0.88f);

            _levelLabel = ProceduralUiKit.CreateText(rightPanel.transform, "LevelLabel", "", new Vector2(0.07f, 0.905f), new Vector2(0.93f, 0.97f), 28, UiTheme.TacticalCyan, TextAnchor.MiddleLeft);
            _levelLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_levelLabel);
            _awakenStarsLabel = ProceduralUiKit.CreateText(rightPanel.transform, "AwakenLabel", "", new Vector2(0.07f, 0.845f), new Vector2(0.93f, 0.905f), 19, UiTheme.ChampagneGold, TextAnchor.MiddleLeft);
            _awakenStarsLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_awakenStarsLabel);
            _affectionLabel = ProceduralUiKit.CreateText(rightPanel.transform, "AffectionLabel", "loc:ui.roster.no_affection", new Vector2(0.07f, 0.788f), new Vector2(0.93f, 0.845f), 17, UiTheme.RoseAffection, TextAnchor.MiddleLeft);
            ProceduralUiKit.AddTextShadow(_affectionLabel);

            // 戰鬥屬性（開放式無外框區段）
            GameObject statsBox = ProceduralUiKit.CreatePanel(rightPanel.transform, "StatsBox", new Vector2(0.05f, 0.53f), new Vector2(0.95f, 0.77f), Color.clear);
            statsBox.GetComponent<Image>().raycastTarget = false;
            UiComponents.AddDiamondDivider(rightPanel.transform, new Vector2(0.10f, 0.770f), new Vector2(0.90f, 0.784f), UiTheme.GoldHairline, "HeaderStatsDivider");
            _hpStatLabel = ProceduralUiKit.CreateText(statsBox.transform, "Hp", "", new Vector2(0.03f, 0.68f), new Vector2(0.49f, 0.95f), 19, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            _atkStatLabel = ProceduralUiKit.CreateText(statsBox.transform, "Atk", "", new Vector2(0.53f, 0.68f), new Vector2(0.97f, 0.95f), 19, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            _rangeStatLabel = ProceduralUiKit.CreateText(statsBox.transform, "Range", "", new Vector2(0.03f, 0.36f), new Vector2(0.49f, 0.64f), 19, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            _costStatLabel = ProceduralUiKit.CreateText(statsBox.transform, "Cost", "", new Vector2(0.53f, 0.36f), new Vector2(0.97f, 0.64f), 19, UiTheme.IvoryText, TextAnchor.MiddleLeft);
            _roleStatLabel = ProceduralUiKit.CreateText(statsBox.transform, "Role", "", new Vector2(0.03f, 0.05f), new Vector2(0.97f, 0.32f), 17, UiTheme.SlateSubtext, TextAnchor.MiddleLeft);
            ProceduralUiKit.AddTextShadow(_hpStatLabel);
            ProceduralUiKit.AddTextShadow(_atkStatLabel);
            ProceduralUiKit.AddTextShadow(_rangeStatLabel);
            ProceduralUiKit.AddTextShadow(_costStatLabel);
            ProceduralUiKit.AddTextShadow(_roleStatLabel);

            // 技能資訊（開放式無方盒區段＋柔和流金分隔線）
            UiComponents.AddDiamondDivider(rightPanel.transform, new Vector2(0.10f, 0.516f), new Vector2(0.90f, 0.530f), UiTheme.GoldHairline, "StatsSkillDivider");
            GameObject skillBox = ProceduralUiKit.CreatePanel(rightPanel.transform, "SkillBox", new Vector2(0.05f, 0.365f), new Vector2(0.95f, 0.515f), Color.clear);
            skillBox.GetComponent<Image>().raycastTarget = false;
            _skillNameLabel = ProceduralUiKit.CreateText(skillBox.transform, "SkillName", "", new Vector2(0.03f, 0.55f), new Vector2(0.97f, 0.92f), 20, UiTheme.GoldBright, TextAnchor.MiddleLeft);
            _skillNameLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_skillNameLabel);
            _skillDescLabel = ProceduralUiKit.CreateText(skillBox.transform, "SkillDesc", "", new Vector2(0.03f, 0.08f), new Vector2(0.97f, 0.52f), 15, UiTheme.SlateSubtext, TextAnchor.UpperLeft);

            // 即時持有素材庫存圓弧膠囊（金幣 / 經驗書 S/M/L / 專屬碎片 / 卡片）
            GameObject matBox = ProceduralUiKit.CreatePanel(rightPanel.transform, "MaterialsStrip", new Vector2(0.05f, 0.305f), new Vector2(0.95f, 0.355f), Color.white);
            UiComponents.StylePill(matBox.GetComponent<Image>(),
                new Color(0.10f, 0.14f, 0.24f, 0.88f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                UiTheme.GoldHairline, 40, 420, 1.5f);
            _materialsStripLabel = ProceduralUiKit.CreateText(matBox.transform, "Label", "", new Vector2(0.06f, 0f), new Vector2(0.94f, 1f), 13, UiTheme.ChampagneGold, TextAnchor.MiddleCenter);
            _materialsStripLabel.fontStyle = FontStyle.Bold;
            ProceduralUiKit.AddTextShadow(_materialsStripLabel, 0.9f);

            // 養成操作圓弧雕塑膠囊按鈕 (LevelUp, Awaken, Advance)
            _levelUpButton = ProceduralUiKit.CreateButton(rightPanel.transform, "BtnLevelUp", "loc:ui.roster.level_up", new Vector2(0.06f, 0.215f), new Vector2(0.94f, 0.288f), OnClickLevelUp, Color.white, 19);
            UiComponents.StyleBlade(_levelUpButton, UiTheme.BladeStyle.TacticalCyan, 14);
            _awakenButton = ProceduralUiKit.CreateButton(rightPanel.transform, "BtnAwaken", "loc:ui.roster.awaken", new Vector2(0.06f, 0.125f), new Vector2(0.94f, 0.198f), OnClickAwaken, Color.white, 19);
            UiComponents.StyleBlade(_awakenButton, UiTheme.BladeStyle.RadiantGold, 14, addShimmer: true);
            Text awkLbl = _awakenButton.GetComponentInChildren<Text>();
            if (awkLbl != null) awkLbl.color = new Color(0.14f, 0.07f, 0.02f, 1f);
            _advanceButton = ProceduralUiKit.CreateButton(rightPanel.transform, "BtnAdvance", "loc:ui.roster.advance", new Vector2(0.06f, 0.035f), new Vector2(0.94f, 0.108f), OnClickAdvance, Color.white, 19);
            UiComponents.StyleBlade(_advanceButton, UiTheme.BladeStyle.AmethystSpecial, 14);

            // 狀態與錯誤提示訊息
            _messageLabel = ProceduralUiKit.CreateText(rightPanel.transform, "MessageLabel", "", new Vector2(0.05f, 0.002f), new Vector2(0.95f, 0.032f), 14, Color.green, TextAnchor.MiddleCenter);
        }

        private Button CreateCharacterCard(CharacterDef def)
        {
            GameObject card = new GameObject("Card_" + def.Id, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            card.transform.SetParent(_rosterContent, false);
            LayoutElement le = card.GetComponent<LayoutElement>();
            le.minHeight = 72f;
            le.preferredHeight = 72f;

            StyleCharacterCard(card.GetComponent<Button>(), true, def.Rarity, false);
            card.AddComponent<UiButtonFx>();

            Button btn = card.GetComponent<Button>();
            string charId = def.Id;
            btn.onClick.AddListener(() => SelectCharacter(charId));

            // 圓形稀有度明亮棚拍底座（取代死黑角格）
            Color rCol = UiTheme.RarityColor(def.Rarity);
            GameObject avBgGo = ProceduralUiKit.CreateUiObject("AvatarOrb", card.transform);
            RectTransform avBgRt = avBgGo.GetComponent<RectTransform>();
            avBgRt.anchorMin = avBgRt.anchorMax = new Vector2(0f, 0.5f);
            avBgRt.pivot = new Vector2(0.5f, 0.5f);
            avBgRt.anchoredPosition = new Vector2(40f, 0f);
            avBgRt.sizeDelta = new Vector2(56f, 56f);
            Image avBgImg = avBgGo.AddComponent<Image>();
            UiComponents.StyleCircleMedallion(avBgImg,
                Color.Lerp(Color.white, rCol, 0.35f),
                Color.Lerp(new Color(0.24f, 0.30f, 0.44f, 1f), rCol, 0.55f),
                rCol, new Color(1f, 1f, 1f, 0.45f), 96);
            avBgImg.raycastTarget = false;

            Sprite bustSp = AssetService.ResolveStreamingSprite(
                $"roster_bust_{def.Id}",
                new[] { $"Portraits/{def.Id}_bust.png", $"Portraits/{def.Id}.png" },
                new Vector2(0.5f, 0.5f),
                "[CharacterRosterView]");
            if (bustSp != null)
            {
                GameObject avGo = ProceduralUiKit.CreateUiObject("Avatar", card.transform);
                RectTransform avRt = avGo.GetComponent<RectTransform>();
                avRt.anchorMin = avRt.anchorMax = new Vector2(0f, 0.5f);
                avRt.pivot = new Vector2(0.5f, 0.5f);
                avRt.anchoredPosition = new Vector2(40f, 0f);
                avRt.sizeDelta = new Vector2(48f, 48f);
                Image avImg = avGo.AddComponent<Image>();
                avImg.sprite = bustSp;
                avImg.preserveAspect = true;
                avImg.raycastTarget = false;
            }

            GameObject chipGo = ProceduralUiKit.CreateUiObject("RarityChip", card.transform);
            RectTransform chipRt = chipGo.GetComponent<RectTransform>();
            chipRt.anchorMin = new Vector2(0.75f, 0.24f);
            chipRt.anchorMax = new Vector2(0.94f, 0.76f);
            chipRt.offsetMin = chipRt.offsetMax = Vector2.zero;
            Image chipImage = chipGo.AddComponent<Image>();
            UiComponents.StylePill(chipImage,
                new Color(0.10f, 0.14f, 0.24f, 0.90f),
                new Color(0.05f, 0.08f, 0.16f, 0.94f),
                rCol, 34, 84, 1.5f);
            Text chipText = ProceduralUiKit.CreateText(chipGo.transform, "Label", def.Rarity ?? "R", new Vector2(0.04f, 0f), new Vector2(0.96f, 1f), 12, rCol, TextAnchor.MiddleCenter);
            chipText.fontStyle = FontStyle.Bold;
            Text txt = ProceduralUiKit.CreateText(card.transform, "Info", $"[{def.Rarity}] {ProceduralUiKit.ResolveCharacterName(def.Id, def)}", new Vector2(0.22f, 0.08f), new Vector2(0.73f, 0.92f), 15, Color.white, TextAnchor.MiddleLeft);
            _cardInfoTexts[def.Id] = txt;

            return btn;
        }

        private void TryLoadPortrait(string charId, string artKey)
        {
            if (_portraitImage == null) return;
            _portraitImage.preserveAspect = true;
            if (string.IsNullOrEmpty(artKey) && CurrentCharacterState != null)
            {
                _portraitImage.sprite = ProceduralUiKit.GetSilhouetteSprite(360, 500);
                _portraitImage.color = Color.white;
                return;
            }
            var assets = GameServices.Assets;
            if (!string.IsNullOrEmpty(artKey) && assets?.Catalog != null && assets.Catalog.TryGet(artKey, out var entry))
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
            if (!string.IsNullOrEmpty(artKey) && assets != null && artKey.StartsWith("char/", StringComparison.Ordinal))
            {
                Sprite loaded = assets.LoadSprite(artKey);
                if (loaded != null && loaded != assets.Placeholder) sp = loaded;
            }
            if (sp == null)
            {
                IReadOnlyList<string> candidates = !string.IsNullOrEmpty(artKey) && artKey.StartsWith("char/", StringComparison.Ordinal)
                    ? AssetService.MapKeyToStreamingCandidates(artKey, out _)
                    : new[] { $"Portraits/{charId}_s1.png", $"Portraits/{charId}.png" };
                string cacheKey = !string.IsNullOrEmpty(artKey) ? $"portrait_{artKey}" : $"portrait_{charId}";
                sp = AssetService.ResolveStreamingSprite(cacheKey, candidates, new Vector2(0.5f, 0.5f), "[CharacterRosterView]");
            }
            _portraitImage.sprite = sp != null ? UiTheme.FeatherCroppedEdges(sp, 0, featherBottom: true) : ProceduralUiKit.GetSilhouetteSprite(360, 500);
            _portraitImage.color = Color.white;
        }
    }
}
