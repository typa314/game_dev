#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Core.Audio;
using Game.Core.Localization;
using Game.Core.Persistence;
using Game.Core.Platform;
using Game.Core.Story.MiniScript;
using Game.Domain;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public sealed class ServiceRebuildIntegrationTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private bool _ownsContext;

        private sealed class TrackingLocale : ILocalizationService
        {
            private readonly LocalizationService _inner = new LocalizationService();
            private Action<string> _changed;
            public int Subscribers => _changed?.GetInvocationList().Length ?? 0;
            public string CurrentLocale => _inner.CurrentLocale;
            public string FallbackLocale => _inner.FallbackLocale;
            public IReadOnlyList<string> AvailableLocales => _inner.AvailableLocales;
            public IReadOnlyList<string> Warnings => _inner.Warnings;
            public event Action<string> LocaleChanged { add { _changed += value; } remove { _changed -= value; } }
            public void SetLocale(string locale)
            {
                string before = CurrentLocale;
                _inner.SetLocale(locale);
                if (before != CurrentLocale) _changed?.Invoke(CurrentLocale);
            }
            public string Get(string key, params object[] args) => _inner.Get(key, args);
            public bool Has(string key, string locale = null) => _inner.Has(key, locale);
            public void LoadLocale(string locale, IDictionary<string, string> entries) => _inner.LoadLocale(locale, entries);
            public void LoadFromJson(string locale, string json) => _inner.LoadFromJson(locale, json);
            public void LoadFromDirectory(string path) => _inner.LoadFromDirectory(path);
            public IReadOnlyDictionary<string, string> GetTable(string locale) => _inner.GetTable(locale);
        }

        private sealed class AudioDriver : IAudioDriver
        {
            public int VoiceStops, BgmStops;
            public bool ThrowOnVoiceStop;
            public void PlayBgm(string key, float volume, bool loop) { }
            public void PlaySe(string key, float volume) { }
            public void PlayVoice(string key, float volume) { }
            public void SetBgmVolume(float volume) { }
            public void StopBgm() { BgmStops++; }
            public void StopVoice()
            {
                VoiceStops++;
                if (ThrowOnVoiceStop) throw new InvalidOperationException("Isolated stop failure");
            }
        }

        [SetUp]
        public void SetUp()
        {
            _ownsContext = false;
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<GameBootstrap>(FindObjectsInactive.Include));
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<BattleRunner>(FindObjectsInactive.Include));
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<DebugMenu>(FindObjectsInactive.Include));
            Assert.IsEmpty(UnityEngine.Object.FindObjectsByType<UnityScreenBase>(FindObjectsInactive.Include, FindObjectsSortMode.None),
                "Run in an isolated scene; never replace the services of a running game.");
            GameServices.Clear();
            _ownsContext = true;
        }

        [TearDown]
        public void TearDown()
        {
            if (!_ownsContext) return;
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            GameServices.Clear();
        }

        private T Create<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.SetActive(false);
            _objects.Add(go);
            return go.AddComponent<T>();
        }

        private static GameCore Core()
        {
            var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            return new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(17), clock, new RatingPolicy(Rating.G, Rating.G));
        }

        private static TrackingLocale Locale()
        {
            var locale = new TrackingLocale();
            locale.LoadLocale("zh-TW", new Dictionary<string, string> { ["integrated.line"] = "First locale", ["ui.story.narrator"] = "Narrator" });
            locale.LoadLocale("en", new Dictionary<string, string> { ["integrated.line"] = "English locale", ["ui.story.narrator"] = "Narrator" });
            return locale;
        }

        private static void Install(GameCore core, TrackingLocale locale = null, AudioService audio = null, StorySaveService saves = null)
        {
            GameServices.Install(core, null, null, core.Rating, new NullPlatformService(), localization: locale ?? Locale(), audio: audio, storySaves: saves ?? new StorySaveService());
        }

        [Test]
        public void Clear_AbortsBoundBattle_WithoutSubmittingToNewCoreOrReopeningOldLobby()
        {
            var first = Core();
            Install(first, audio: new AudioService(new AudioDriver()));
            var lobby = Create<LobbyView>("LobbyUI");
            lobby.OnPush(null);
            var runner = Create<BattleRunner>("RetiredBattle");
            Assert.IsTrue(runner.StartBattle("st_1_01"), "Positive control: an actual prepared battle belongs to the old Core.");
            var page = runner.GetComponent<BattlePageView>() ?? runner.gameObject.AddComponent<BattlePageView>();
            page.InitializeForTesting(runner);
            page.Refresh();
            Assert.IsFalse(lobby.gameObject.activeSelf);
            var canvases = page.GetComponentsInChildren<Canvas>(true);
            Assert.IsNotEmpty(canvases);
            Assert.IsTrue(Array.Exists(canvases, canvas => canvas.gameObject.activeSelf));
            string before = SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch);
            GameServices.Clear();
            Assert.IsNull(runner.Sim);
            Assert.IsNull(runner.Setup);
            Assert.IsNull(runner.LastReward);
            foreach (var canvas in canvases) Assert.IsFalse(canvas.gameObject.activeSelf);
            var second = Core();
            var audio = new AudioService(new AudioDriver());
            Install(second, audio: audio);
            audio.PlayBgm("bgm/new_root");
            string nextProfile = SaveCodec.Encode(second.Player, "isolated", DateTime.UnixEpoch);
            runner.Submit();
            page.Refresh();
            Assert.IsFalse(lobby.gameObject.activeSelf);
            Assert.AreEqual("bgm/new_root", audio.CurrentBgmKey);
            Assert.AreEqual(before, SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch));
            Assert.AreEqual(nextProfile, SaveCodec.Encode(second.Player, "isolated", DateTime.UnixEpoch));
        }

        [Test]
        public void Clear_HidesPausedCoreOwnedPagesAndModals_WithoutChangingProfile()
        {
            var core = Core();
            var locale = Locale();
            Install(core, locale);
            var hub = Create<StoryHubView>("PausedHub");
            var encounter = Create<EncounterView>("PausedEncounter");
            var achievements = Create<AchievementView>("PausedAchievements");
            var settings = Create<SettingsModalView>("PausedSettings");
            var modal = Create<SaveLoadModalView>("TopSaveModal");
            hub.Initialize(core);
            encounter.Initialize(core);
            achievements.Initialize(core);
            GameServices.Navigator.Push(hub);
            GameServices.Navigator.Push(encounter);
            GameServices.Navigator.Push(achievements);
            GameServices.Navigator.Push(settings);
            modal.Open(SaveLoadModalView.ModalMode.Save, null, GameServices.StorySaves, null);
            Assert.IsTrue(hub.gameObject.activeSelf, "Positive control: the default pause contract leaves underlying pages active.");
            Assert.IsTrue(encounter.gameObject.activeSelf);
            Assert.IsTrue(settings.gameObject.activeSelf);
            string before = SaveCodec.Encode(core.Player, "isolated", DateTime.UnixEpoch);
            GameServices.Clear();
            foreach (var page in new UnityScreenBase[] { hub, encounter, achievements, settings, modal })
                Assert.IsFalse(page.gameObject.activeSelf, page.ScreenId);
            Assert.AreEqual(0, locale.Subscribers);
            Assert.AreEqual(before, SaveCodec.Encode(core.Player, "isolated", DateTime.UnixEpoch));
        }

        [Test]
        public void ExplicitIndependentCore_RemainsPinned_AfterGlobalBundleChanges()
        {
            Install(Core());
            var independent = Core();
            var roster = Create<CharacterRosterView>("IndependentRoster");
            roster.InitializeForTesting(independent);
            roster.SelectCharacter("char04_elysia");
            Assert.AreSame(independent.Player.Char("char04_elysia"), roster.CurrentCharacterState);
            GameServices.Clear();
            Install(Core());
            roster.OnResume();
            Assert.AreSame(independent.Player.Char("char04_elysia"), roster.CurrentCharacterState,
                "An explicitly independent injected Core is not an obsolete installed service.");
        }

        [Test]
        public void LobbyAndStage_UnsubscribeOriginalPublishers_AfterReplacementAndDisable()
        {
            var first = Core();
            var oldLocale = Locale();
            Install(first, oldLocale);
            var lobby = Create<LobbyView>("ReboundLobby");
            var stages = Create<StageSelectView>("ReboundStages");
            lobby.OnPush(null);
            stages.OnPush(null);
            Assert.Greater(oldLocale.Subscribers, 0, "Positive control: the original publisher has live UI subscriptions.");
            var second = Core();
            var newLocale = Locale();
            Install(second, newLocale);
            lobby.gameObject.SetActive(false);
            stages.gameObject.SetActive(false);
            typeof(LobbyView).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(lobby, null);
            typeof(StageSelectView).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(stages, null);
            Assert.AreEqual(0, oldLocale.Subscribers, "Disabling after replacement must unsubscribe the original service, including label bindings.");
            lobby.OnPush(null);
            stages.OnPush(null);
            Assert.Greater(newLocale.Subscribers, 0);
            Assert.IsTrue(lobby.Presenter.ChangeLobby("scene_lobby_default", "char05_rin").Ok);
            Assert.AreEqual("char05_rin", second.Player.Lobby.Character);
            Assert.AreEqual("char04_elysia", first.Player.Lobby.Character);
            Assert.IsTrue(stages.Presenter.SelectStage("st_1_01"));
            Assert.AreSame(second.Master.Stages["st_1_01"], stages.Presenter.SelectedStage);
            lobby.gameObject.SetActive(false);
            stages.gameObject.SetActive(false);
            typeof(LobbyView).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(lobby, null);
            typeof(StageSelectView).GetMethod("OnDisable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(stages, null);
            Assert.AreEqual(0, newLocale.Subscribers);
        }

        [Test]
        public void ReusedRosterWardrobeAndGacha_OperateOnNewCore_WithoutChangingOldProfile()
        {
            var first = Core();
            Install(first);
            var roster = Create<CharacterRosterView>("ReboundRoster");
            var wardrobe = Create<WardrobeView>("ReboundWardrobe");
            var gacha = Create<GachaView>("ReboundGacha");
            roster.OnPush("char04_elysia");
            wardrobe.OnPush("char05_rin");
            gacha.OnPush(null);
            string before = SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch);
            GameServices.Clear();
            var second = Core();
            second.Player.Char("char04_elysia").Level = 3;
            second.Player.Items["gem"] = 5000;
            Install(second);
            roster.OnPush("char04_elysia");
            wardrobe.OnPush("char05_rin");
            gacha.OnPush(null);
            Assert.AreSame(second.Player.Char("char04_elysia"), roster.CurrentCharacterState);
            wardrobe.SelectScene("scene_lobby_default");
            wardrobe.OnClickSetAsLobby();
            Assert.AreEqual("char05_rin", second.Player.Lobby.Character);
            Assert.AreEqual(5000, gacha.Presenter.GetGemCount());
            Assert.IsTrue(gacha.Presenter.Pull("banner_std", 1).Ok, "Positive control: the reused gacha presenter executes a real command.");
            Assert.AreEqual(1, second.Player.Gacha.History.Count);
            Assert.AreEqual(before, SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch));
        }

        [Test]
        public void Clear_ReleasesStoryAndAudio_WithoutReplayingOrChangingProfiles()
        {
            var first = Core();
            var locale = Locale();
            var driver = new AudioDriver();
            var audio = new AudioService(driver);
            Install(first, locale, audio);
            var view = Create<StoryPlayerView>("RetiredStory");
            var script = MiniScript.Parse("[node Start]\ncommand give gold 7\nline current Narrator loc:integrated.line\ncommand give gold 11\nline later Narrator Later\nend");
            long initialGold = first.Player.ItemCount("gold");
            Assert.IsTrue(view.LoadAndPlay("isolated_rebuild", script, first, false, navigate: false));
            Assert.AreEqual(initialGold + 7, first.Player.ItemCount("gold"));
            audio.PlayBgm("bgm/old");
            view.PlayVoice("voice/old");
            string before = SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch);
            int voiceStops = driver.VoiceStops, bgmStops = driver.BgmStops;
            GameServices.Clear();
            Assert.AreEqual(voiceStops + 1, driver.VoiceStops);
            Assert.AreEqual(bgmStops + 1, driver.BgmStops);
            Assert.AreEqual(0, locale.Subscribers);
            Assert.IsNull(view.Presenter);
            Assert.IsNull(view.CurrentScript);
            Assert.IsEmpty(view.CaptureStaging().Characters);
            Assert.IsFalse(view.gameObject.activeSelf);
            Assert.IsNull(view.SaveSlot("retired"));
            view.Advance();
            Assert.AreEqual(before, SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch));
            var second = Core();
            var nextAudio = new AudioService(new AudioDriver());
            Install(second, audio: nextAudio);
            nextAudio.PlayBgm("bgm/new_lobby");
            view.OnPush(null);
            view.Advance();
            Assert.AreEqual("bgm/new_lobby", nextAudio.CurrentBgmKey, "Reactivating a retired view must not stop the new session's music.");
            Assert.IsTrue(view.LoadAndPlay("isolated_rebuild", script, second, false, navigate: false));
            Assert.AreEqual(before, SaveCodec.Encode(first.Player, "isolated", DateTime.UnixEpoch));
        }

        [Test]
        public void Clear_WhenVoiceStopThrows_StillStopsBgmAndDropsInstalledReferences()
        {
            var core = Core();
            var driver = new AudioDriver { ThrowOnVoiceStop = true };
            Install(core, audio: new AudioService(driver));
            Assert.Throws<InvalidOperationException>(() => GameServices.Clear());
            Assert.AreEqual(1, driver.VoiceStops);
            Assert.AreEqual(1, driver.BgmStops);
            Assert.IsFalse(GameServices.IsReady);
            Assert.IsNull(GameServices.Audio);
            Assert.IsNull(GameServices.Navigator);
        }

        [Test]
        public void ExplicitStoryStore_RemainsAuthoritative_ThroughModalAndTitleStyleLoad()
        {
            var core = Core();
            var global = new StorySaveService();
            var selected = new StorySaveService();
            Install(core, saves: global);
            var view = Create<StoryPlayerView>("SelectedStoreStory");
            var script = MiniScript.Parse(File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "Story", "prologue.txt")));
            view.SetSaveService(selected);
            Assert.IsTrue(view.LoadAndPlay("prologue", script, core, false, navigate: false));
            Assert.IsNotNull(view.SaveSlot("selected"));
            Assert.IsNotNull(selected.Load("selected"));
            Assert.IsNull(global.Load("selected"));
            UnityEngine.Object.DestroyImmediate(view.gameObject);
            var modal = Create<SaveLoadModalView>("SelectedStoreModal");
            modal.Open(SaveLoadModalView.ModalMode.Load, null, selected, null);
            Assert.IsTrue(modal.LoadFromSlot("selected"), modal.LastError);
            var loaded = GameServices.Navigator.CurrentScreen as StoryPlayerView;
            Assert.IsNotNull(loaded);
            _objects.Add(loaded.gameObject);
            Assert.IsNotNull(loaded.SaveSlot("after_title"));
            Assert.IsNotNull(selected.Load("after_title"));
            Assert.IsNull(global.Load("after_title"));
            var modalStore = new StorySaveService();
            modal.Open(SaveLoadModalView.ModalMode.Save, loaded, modalStore, script);
            Assert.IsTrue(modal.SaveToSlot("modal"));
            Assert.IsNotNull(loaded.SaveSlot("quick_after_modal"));
            Assert.IsNotNull(modalStore.Load("quick_after_modal"));
            Assert.IsNull(global.Load("quick_after_modal"));
        }
    }
}
#endif
