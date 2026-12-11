#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Game.Core;
using Game.Core.Localization;
using Game.Core.Persistence;
using Game.Core.Settings;
using Game.Core.Story.MiniScript;
using Game.Domain;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using SettingsService = Game.Core.Settings.SettingsService;

namespace Game.Tests
{
    public sealed class PlayabilityRegressionTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private GameCore _core;
        private string _settingsPath;

        [SetUp]
        public void SetUp()
        {
            GameServices.Clear();
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var rating = new RatingPolicy(Rating.G, Rating.G);
            _core = new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(7), clock, rating);
            var localization = new LocalizationService();
            localization.LoadFromDirectory(Path.Combine(TestPaths.DataDir(), "loc"));
            _settingsPath = Path.Combine(Application.temporaryCachePath, "playability-" + Guid.NewGuid().ToString("N"), "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath));
            GameServices.Install(_core, null, null, rating, localization: localization, settings: new SettingsService(_settingsPath), storySaves: new StorySaveService());
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            GameServices.Clear();
        }

        private T Create<T>(string name, bool active = true) where T : Component
        {
            var go = new GameObject(name);
            go.SetActive(active);
            _objects.Add(go);
            return go.AddComponent<T>();
        }

        [Test]
        public void ScreenInheritance_HasNoDuplicateSerializedFieldNames()
        {
            foreach (var screen in typeof(UnityScreenBase).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(UnityScreenBase))))
            {
                var names = new List<string>();
                for (Type type = screen; type != typeof(MonoBehaviour); type = type.BaseType)
                    names.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                        .Where(f => !f.IsStatic && (f.IsPublic || Attribute.IsDefined(f, typeof(SerializeField))))
                        .Select(f => f.Name));
                Assert.IsEmpty(names.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key), screen.Name);
            }
        }

        [Test]
        public void BootScene_IsRegistered_AndDebugOverlaysAreDisabled()
        {
            Assert.IsTrue(EditorBuildSettings.scenes.Any(s => s.enabled && s.path == "Assets/Scenes/Boot.unity"), "Boot must be playable from Build Settings.");
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/Boot.unity", OpenSceneMode.Additive);
            try
            {
                var roots = scene.GetRootGameObjects();
                Assert.AreEqual(1, roots.SelectMany(r => r.GetComponentsInChildren<TitleScreenView>(true)).Count());
                Assert.IsTrue(roots.SelectMany(r => r.GetComponentsInChildren<DebugMenu>(true)).All(v => !v.enabled));
                Assert.IsTrue(roots.SelectMany(r => r.GetComponentsInChildren<BattleDebugView>(true)).All(v => !v.enabled));
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        [Test]
        public void Boot_StartsAtTitle_AndStartRevealsLobby()
        {
            var lobby = Create<LobbyView>("LobbyUI", false);
            var title = Create<TitleScreenView>("TitleScreenUI", false);
            var bootstrap = Create<GameBootstrap>("BootForNavigation", false);
            var start = typeof(GameBootstrap).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(start, "Boot needs to route the initial screen after Awake installs services.");
            start.Invoke(bootstrap, null);
            Assert.AreSame(title, GameServices.Navigator.CurrentScreen);
            Assert.IsTrue(title.gameObject.activeSelf);
            Assert.IsFalse(lobby.gameObject.activeSelf);
            title.BtnStart.onClick.Invoke();
            Assert.AreSame(lobby, GameServices.Navigator.CurrentScreen);
            Assert.IsTrue(lobby.gameObject.activeSelf);
            Assert.IsFalse(title.gameObject.activeSelf, "Title must not cover the lobby.");
        }

        [Test]
        public void TitleSettings_ChangesLocale_AndPersistsIt()
        {
            var title = Create<TitleScreenView>("TitleScreenUI");
            var settings = Create<SettingsModalView>("SettingsModalUI", false);
            title.Initialize(settingsModal: settings);
            GameServices.Navigator.Push(title);
            title.BtnSettings.onClick.Invoke();
            Assert.AreSame(settings, GameServices.Navigator.CurrentScreen);
            _core.Dirty = false;
            var language = settings.GetComponentsInChildren<Button>(true).Single(b => b.name == "Btn_Lang_en");
            language.onClick.Invoke();
            Assert.AreEqual("en", GameServices.Localization.CurrentLocale);
            Assert.AreEqual("en", _core.Player.Profile.Locale);
            Assert.IsTrue(_core.Dirty, "Autosave must see the settings mutation.");
            GameServices.Navigator.Pop();
            Assert.AreEqual("en", new SettingsService(_settingsPath).Load().Language);
            Assert.IsTrue(title.gameObject.activeSelf);
        }

        [Test]
        public void TitleMenu_ContainsOnlyStartSettingsAndExit()
        {
            var title = Create<TitleScreenView>("TitleScreenUI");
            title.Initialize();
            var buttons = title.transform.Find("MenuContainer").GetComponentsInChildren<Button>();
            CollectionAssert.AreEqual(new[] { "BtnStart", "BtnSettings", "BtnExit" }, buttons.Select(button => button.name));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StoryHubLoad_RestartsSavedScript_AtSavedLine(bool atChoice)
        {
            var hub = Create<StoryHubView>("StoryHubUI");
            hub.Initialize(_core);
            var modal = Create<SaveLoadModalView>("SaveLoadModalUI", false);
            GameServices.Navigator.Push(hub);
            var oldPlayer = Create<StoryPlayerView>("OldStoryPlayer");
            var script = MiniScript.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Story", "prologue.txt")));
            Assert.IsTrue(oldPlayer.LoadAndPlay("prologue", script, _core, false));
            oldPlayer.Presenter.Advance();
            if (atChoice) oldPlayer.Presenter.Advance();
            string savedLine = oldPlayer.Presenter.Runner.CurrentLine?.LineId;
            oldPlayer.SetBackground("scene_cafe", "night");
            oldPlayer.SetCharacterVisible("char01_claire", true);
            oldPlayer.SetCharacterOptions("char01_claire", new[] { "at=left", "expr=smile", "costume=cos_char01_academy" });
            oldPlayer.PlayBgm("bgm/cafe");
            Assert.IsNotNull(oldPlayer.SaveSlot("slot_001"));
            oldPlayer.ExitStory();
            UnityEngine.Object.DestroyImmediate(oldPlayer.gameObject);
            var newPlayer = Create<StoryPlayerView>("StoryPlayerUI", false);
            var loadButton = hub.transform.Find("TopBar/LoadStorySaveBtn").GetComponent<Button>();
            loadButton.onClick.Invoke();
            Assert.AreSame(modal, GameServices.Navigator.CurrentScreen);
            modal.Close();
            Assert.AreSame(hub, GameServices.Navigator.CurrentScreen);
            loadButton.onClick.Invoke();
            Assert.IsTrue(modal.LoadFromSlot("slot_001"), modal.LastError);
            Assert.AreSame(newPlayer, GameServices.Navigator.CurrentScreen);
            Assert.AreEqual("prologue", newPlayer.CurrentScriptId);
            Assert.AreEqual(savedLine, newPlayer.Presenter.Runner.CurrentLine?.LineId);
            var staging = newPlayer.CaptureStaging();
            Assert.AreEqual("scene_cafe", staging.Background);
            Assert.AreEqual("night", staging.BackgroundVariant);
            Assert.AreEqual("bgm/cafe", staging.Bgm);
            Assert.AreEqual("left", staging.Characters[0].Position);
            Assert.AreEqual("smile", staging.Characters[0].Expression);
            Assert.AreEqual("cos_char01_academy", staging.Characters[0].ForcedCostume);
            if (atChoice) Assert.AreEqual(2, newPlayer.OptionCount);
        }

        [Test]
        public void StoryToolbar_SaveAndLoadModal_CanBeOpenedRepeatedly()
        {
            var modal = Create<SaveLoadModalView>("SaveLoadModalUI", false);
            var player = Create<StoryPlayerView>("StoryPlayerUI");
            var script = MiniScript.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Story", "prologue.txt")));
            Assert.IsTrue(player.LoadAndPlay("prologue", script, _core, false));
            player.OpenSaveModal();
            Assert.AreSame(modal, GameServices.Navigator.CurrentScreen);
            Assert.IsTrue(modal.SaveToSlot("slot_001"));
            modal.Close();
            Assert.AreSame(player, GameServices.Navigator.CurrentScreen);
            player.OpenLoadModal();
            Assert.AreSame(modal, GameServices.Navigator.CurrentScreen);
            Assert.IsTrue(modal.GetComponent<Canvas>().isActiveAndEnabled);
            Assert.IsTrue(modal.LoadFromSlot("slot_001"));
            Assert.AreSame(player, GameServices.Navigator.CurrentScreen);
        }

        [Test]
        public void CharacterRoutes_AllOwnedCharactersAreReachableByScrolling()
        {
            foreach (string id in _core.Master.Characters.Keys)
                if (!_core.Player.Characters.ContainsKey(id)) _core.Player.Characters[id] = new Game.Domain.Player.CharacterState();
            var hub = Create<StoryHubView>("StoryHubUI");
            hub.Initialize(_core);
            hub.SwitchTab(StoryHubView.TAB_ROUTES);
            var routes = hub.GetComponentsInChildren<Transform>(true).Where(t => t.name.StartsWith("Row_", StringComparison.Ordinal)).ToArray();
            Assert.AreEqual(_core.Player.Characters.Count, routes.Length);
            Assert.IsNotNull(hub.GetComponentInChildren<ScrollRect>());
        }

        [Test]
        public void MissingRoute_DoesNotPlayPlaceholderOrGrantCompletion()
        {
            Assert.IsNotEmpty(StoryHubView.TryReadStoryScriptText("route_char01_ch1.txt"), "Positive control: shipped route is readable.");
            _core.Player.Characters["char26_ayame_ninja"] = new Game.Domain.Player.CharacterState();
            _core.Master.Characters["char26_ayame_ninja"].StoryRoute = "isolated_missing_" + Guid.NewGuid().ToString("N");
            var hub = Create<StoryHubView>("StoryHubUI");
            hub.Initialize(_core);
            var player = Create<StoryPlayerView>("StoryPlayerUI");
            Assert.IsFalse(hub.PlayCharacterRouteChapter("char26_ayame_ninja", 1, player));
            Assert.AreEqual("chapter_unavailable", hub.LastError);
            Assert.IsNull(player.Presenter);
            Assert.IsFalse(_core.Player.Story.CompletedChapters.Contains("char26_ayame_ninja_ch1"));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void AyameRoute_HubLaunch_Completes_AndReplayPreservesProfile(int branch)
        {
            const string id = "char26_ayame_ninja";
            _core.Player.Characters[id] = new Game.Domain.Player.CharacterState();
            var hub = Create<StoryHubView>("StoryHubUI");
            hub.Initialize(_core);
            var player = Create<StoryPlayerView>("StoryPlayerUI");
            Assert.IsTrue(hub.PlayCharacterRouteChapter(id, 1, player));
            int steps = 0;
            while (!player.Presenter.Runner.IsEnded && steps++ < 100)
                if (player.Presenter.Runner.CurrentOptions.Count > 0) player.Presenter.ChooseOption(branch);
                else player.Presenter.Advance();
            typeof(StoryPlayerView).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(player, null);
            Assert.IsTrue(_core.Player.Story.CompletedChapters.Contains(id + "_ch1"));
            string profile = Newtonsoft.Json.JsonConvert.SerializeObject(_core.Player);
            Assert.IsTrue(hub.PlayCharacterRouteChapter(id, 1, player));
            steps = 0;
            while (!player.Presenter.Runner.IsEnded && steps++ < 100)
                if (player.Presenter.Runner.CurrentOptions.Count > 0) player.Presenter.ChooseOption(1 - branch);
                else player.Presenter.Advance();
            typeof(StoryPlayerView).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(player, null);
            Assert.IsTrue(player.Presenter.Runner.IsEnded);
            Assert.AreEqual(profile, Newtonsoft.Json.JsonConvert.SerializeObject(_core.Player));
        }

        [Test]
        public void Settings_ExposeAllThreeVolumeControls()
        {
            var settings = Create<SettingsModalView>("SettingsModalUI");
            settings.Initialize(_core);
            var sliders = settings.GetComponentsInChildren<Slider>(true);
            Assert.AreEqual(3, sliders.Length, "BGM, sound effects and voice need usable controls.");
            foreach (var slider in sliders) slider.value = .3f;
            Assert.AreEqual(.3f, _core.Player.Settings.Bgm);
            Assert.AreEqual(.3f, _core.Player.Settings.Se);
            Assert.AreEqual(.3f, _core.Player.Settings.Voice);
        }

        [Test]
        public void LobbySettings_VolumeChange_IsDirtyAndSurvivesReadback()
        {
            var lobby = Create<LobbyView>("LobbyUI");
            var settings = Create<SettingsModalView>("SettingsModalUI", false);
            GameServices.Navigator.Push(lobby);
            lobby.OpenSettings();
            _core.Dirty = false;
            settings.SetBgmVolume(.25f);
            settings.SetVoiceVolume(.5f);
            Assert.IsTrue(_core.Dirty);
            GameServices.Navigator.Pop();
            var saved = new SettingsService(_settingsPath).Load();
            Assert.AreEqual(.25f, saved.BgmVolume);
            Assert.AreEqual(.5f, saved.VoiceVolume);
            Assert.IsTrue(lobby.gameObject.activeSelf);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StarterTeam_SortieRetreat_ReturnsToLobby_AndCanSortieAgain(bool debugEnabled)
        {
            var lobby = Create<LobbyView>("LobbyUI");
            var stages = Create<StageSelectView>("StageSelectUI", false);
            var runner = Create<BattleRunner>("BattleRunner");
            var debug = runner.gameObject.AddComponent<DebugMenu>();
            debug.enabled = debugEnabled;
            var page = runner.GetComponent<BattlePageView>();
            if (page == null) page = runner.gameObject.AddComponent<BattlePageView>();
            page.InitializeForTesting(runner);
            GameServices.Navigator.Push(lobby);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                lobby.OpenStageSelect();
                stages.OnClickStartBattle();
                Assert.IsTrue(runner.IsRunning);
                Assert.AreEqual(2, runner.TeamSnapshot.Count);
                page.Refresh();
                Assert.IsFalse(lobby.gameObject.activeSelf);
                runner.Abort();
                typeof(BattlePageView).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(page, null);
                Assert.IsTrue(lobby.gameObject.activeSelf);
                Assert.AreSame(lobby, GameServices.Navigator.CurrentScreen);
                Assert.AreEqual(debugEnabled, debug.enabled, "Battle exit must preserve the chosen debug visibility.");
            }
        }

        [Test]
        public void DEV13_AllViews_LoadRealArtSprites_InsteadOfColorBlocks()
        {
            // DEV-13 (implemented_unverified)
            var catalog = new Game.Core.Assets.AssetCatalog();
            string manifestPath = System.IO.Path.Combine(TestPaths.DataDir(), "asset_manifest.csv");
            catalog.LoadFromFile(manifestPath);
            var assets = new AssetService(_core.Rating, catalog);
            GameServices.Install(_core, GameServices.SaveStore, assets, _core.Rating, GameServices.Platform, null,
                navigator: GameServices.Navigator, audio: GameServices.Audio, localization: GameServices.Localization,
                settings: GameServices.Settings, ageGate: GameServices.AgeGate, storySaves: GameServices.StorySaves);

            // 1. TitleScreenView
            var title = Create<TitleScreenView>("TitleScreenUI");
            title.Initialize();
            Assert.IsNotNull(title.transform.Find("Background").GetComponent<Image>().sprite);

            // 2. LobbyView: 12 角色任意切換 + 咖啡廳背景切換 + 6 顆導航圖示
            if (!_core.Player.Characters.ContainsKey("char01_claire"))
                _core.Player.Characters["char01_claire"] = new Game.Domain.Player.CharacterState { CurrentRarity = "SSR", UnlockedPortraitStages = new HashSet<string> { "ps_char01_s1" }, PortraitStage = "ps_char01_s1" };
            _core.Player.Characters["char02_luna"] = new Game.Domain.Player.CharacterState();
            _core.Player.Scenes.Add("scene_cafe");
            var lobby = Create<LobbyView>("LobbyUI");
            lobby.Initialize(_core);
            lobby.SetBackground("scene_cafe", Game.Core.UI.TimeOfDay.Night);
            lobby.SetCharacterPortrait("char/char02_luna/portrait/ps_char02_s1/stand");
            Assert.IsNotNull(lobby.transform.Find("BackgroundPanel").GetComponent<Image>().sprite);
            Assert.IsNotNull(lobby.transform.Find("CharacterStandArea").GetComponent<Image>().sprite);
            Assert.IsNotNull(lobby.transform.Find("RightNavigationPanel/BtnStory/NavIcon"));
            Assert.IsNotNull(lobby.transform.Find("BtnBattleAction/BattleIcon"));

            // 3. StageSelectView & BattlePageView: 關卡預覽、編隊頭像與戰場背景
            var stages = Create<StageSelectView>("StageSelectUI");
            stages.InitializeForTesting(_core);
            Assert.IsNotNull(stages.transform.Find("StageDetailPanel/StagePreview").GetComponent<Image>().sprite);
            Assert.IsNotNull(stages.transform.Find("TeamRosterPanel/RosterGrid/Char_char01_claire/Portrait").GetComponent<Image>().sprite);

            var runner = Create<BattleRunner>("BattleRunner");
            var battle = runner.gameObject.AddComponent<BattlePageView>();
            battle.InitializeForTesting(runner);
            Assert.IsTrue(runner.StartBattle("st_1_01"));
            battle.Refresh();
            Assert.IsNotNull(battle.transform.Find("BattlePageCanvas/Board").GetComponent<Image>().sprite);
            runner.Abort();

            // 4. GachaView: 橫幅背景 + 動態立繪
            var gacha = Create<GachaView>("GachaUI");
            gacha.Initialize(_core);
            gacha.SwitchBanner("banner_ur");
            Assert.IsNotNull(gacha.transform.Find("CenterBannerShowcase/BannerBackdrop").GetComponent<Image>().sprite);
            Assert.IsNotNull(gacha.transform.Find("CenterBannerShowcase/FeaturedPortrait").GetComponent<Image>().sprite);

            // 5. CharacterRosterView & WardrobeView: 清單頭像 + S1/S2/服裝切圖
            var claire = _core.Player.Char("char01_claire");
            claire.UnlockedPortraitStages.Add("ps_char01_s2");
            _core.Player.Costumes.Add("cos_char01_academy");
            var roster = Create<CharacterRosterView>("RosterUI");
            roster.InitializeForTesting(_core);
            roster.SelectCharacter("char01_claire");
            Assert.IsNotNull(roster.transform.Find("CharacterRosterCanvas/RosterPanel/Scroll/Content/Card_char01_claire/Avatar").GetComponent<Image>().sprite);

            var wardrobe = Create<WardrobeView>("WardrobeUI");
            wardrobe.InitializeForTesting(_core);
            wardrobe.SelectCharacter("char01_claire");
            var s1Sprite = wardrobe.transform.Find("WardrobeCanvas/CenterPanel/Portrait").GetComponent<Image>().sprite;
            wardrobe.SelectPortraitStage("ps_char01_s2");
            var s2Sprite = wardrobe.transform.Find("WardrobeCanvas/CenterPanel/Portrait").GetComponent<Image>().sprite;
            Assert.IsNotNull(s1Sprite);
            Assert.IsNotNull(s2Sprite);
            Assert.AreNotSame(s1Sprite, s2Sprite, "衣櫥切換立繪階段必須真實切換圖片");

            // 6. StoryHubView & StoryPlayerView: CG 圖鑑縮圖/預覽 + ADV 背景/立繪/CG
            _core.Player.Gallery.Add("cg_char01_claire_ssr");
            var gallery = new Game.Core.Gallery.GalleryService();
            gallery.AddCg(new Game.Core.Gallery.CgDef("cg_char01_claire_ssr", "char01_claire", Game.Domain.Rating.G, "Claire"));
            var hub = Create<StoryHubView>("StoryHubUI");
            hub.InitializeForTesting(_core, gallery);
            hub.SwitchTab(StoryHubView.TAB_GALLERY);
            Assert.IsNotNull(hub.transform.Find("GalleryPanel/CgItem_cg_char01_claire_ssr/Thumb").GetComponent<Image>().sprite);
            hub.PreviewCg("cg_char01_claire_ssr");
            Assert.IsNotNull(hub.transform.Find("CgPreviewModal/CgImage").GetComponent<Image>().sprite);

            var player = Create<StoryPlayerView>("StoryPlayerUI");
            var script = Game.Core.Story.MiniScript.MiniScript.Parse("[node Start]\ncommand bg scene_cafe night\ncommand show char02_luna\ncommand cg cg_elysia_smile_g\nline l1 Luna test\nend");
            Assert.IsTrue(player.LoadAndPlay("dev13_story", script, _core, false, navigate: false));
            Assert.AreNotSame(assets.Placeholder, player.transform.Find("Background").GetComponent<Image>().sprite);
            Assert.AreNotSame(assets.Placeholder, player.transform.Find("CharContainer/Char_char02_luna").GetComponent<Image>().sprite);
            Assert.AreNotSame(assets.Placeholder, player.transform.Find("CgLayer").GetComponent<Image>().sprite);

            // 7. EncounterView & AchievementView: 地點圖與成就圖示
            var enc = Create<EncounterView>("EncounterUI");
            enc.InitializeForTesting(_core);
            Assert.IsNotNull(enc.transform.Find("SpotsContainer/SpotCard_spot_park").GetComponent<Image>().sprite);

            var ach = Create<AchievementView>("AchievementUI");
            ach.InitializeForTesting(_core);
            Assert.IsNotNull(ach.transform.Find("ListContainer/AchRow_ach_first_pull/BadgeIcon").GetComponent<Image>().sprite);
        }
    }
}
#endif
