#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Game.Core;
using Game.Core.Diagnostics;
using Game.Core.Persistence;
using Game.Core.Platform;
using Game.Domain;
using Game.Domain.MasterData;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests
{
    public sealed class GameBootstrapRetryTests
    {
        private readonly List<GameObject> _objects = new List<GameObject>();
        private string _root;
        private string _masterDirectory;
        private bool _ownsContext;
        private int _platformCreations;
        private readonly List<RecordingPlatform> _platforms = new List<RecordingPlatform>();

        private sealed class RecordingPlatform : IPlatformService, IDisposable
        {
            public bool SyncEnabled { get; set; } = true;
            public int DisposeCalls;
            public bool ThrowOnDispose;
            public bool IsDlcInstalled(string key) => false;
            public bool UnlockAchievement(string key) => true;
            public string GetLanguage() => "en";
            public void Dispose()
            {
                DisposeCalls++;
                if (ThrowOnDispose) throw new InvalidOperationException("PRIVATE_DISPOSE_VALUE");
            }
        }

        [SetUp]
        public void SetUp()
        {
            _ownsContext = false;
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<GameBootstrap>(FindObjectsInactive.Include), "This fixture requires an isolated test scene; never reuse a running game's bootstrap.");
            Assert.IsNull(UnityEngine.Object.FindAnyObjectByType<TitleScreenView>(FindObjectsInactive.Include), "This fixture owns its title screen.");
            GameServices.Clear();
            _ownsContext = true;
            _platformCreations = 0;
            _platforms.Clear();
            _root = Path.Combine(Application.temporaryCachePath, "isolated-boot-" + Guid.NewGuid().ToString("N"));
            _masterDirectory = Path.Combine(_root, "master");
            Directory.CreateDirectory(_masterDirectory);
        }

        [TearDown]
        public void TearDown()
        {
            if (!_ownsContext) return;
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            GameServices.Clear();
            // Keep this fixture's isolated files for inspection; never delete real saves or backups.
            TestContext.WriteLine("Isolated boot evidence retained: " + _root);
        }

        private T Create<T>(string name) where T : Component
        {
            var go = new GameObject(name);
            go.SetActive(false);
            _objects.Add(go);
            return go.AddComponent<T>();
        }

        private IPlatformService CreatePlatform()
        {
            _platformCreations++;
            var platform = new RecordingPlatform();
            _platforms.Add(platform);
            return platform;
        }

        private GameBootstrap Bootstrap(Func<IPlatformService> factory = null)
        {
            var boot = Create<GameBootstrap>("IsolatedBootstrap");
            boot.ConfigureForTesting(_masterDirectory, _root, factory ?? new Func<IPlatformService>(CreatePlatform));
            return boot;
        }

        private void CopyMaster()
        {
            foreach (string source in Directory.GetFiles(TestPaths.MasterDataDir(), "*.json"))
                File.Copy(source, Path.Combine(_masterDirectory, Path.GetFileName(source)), true);
        }

        private static void StartBootstrap(GameBootstrap boot)
        {
            typeof(GameBootstrap).GetMethod("Start", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(boot, null);
        }

        private static void ExpectFailure(BootstrapFailureKind kind)
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[Boot\] Failed: category=" + kind));
        }

        private string ProfilePath => Path.Combine(_root, "saves", GameBootstrap.ProfileFile);

        [Test]
        public void FailureOverlay_WithoutGameServices_UsesOneButtonAndBlocksReentrantClicks()
        {
            var view = Create<BootstrapFailureView>("StandaloneFailureOverlay");
            int clicks = 0;
            Action retry = () => { clicks++; view.RetryButton.onClick.Invoke(); };
            view.Show(BootstrapFailureKind.SaveData, "zh-TW", retry);
            var button = view.RetryButton;
            Assert.IsFalse(GameServices.IsReady);
            Assert.AreEqual(BootstrapFailureMessages.Get(BootstrapFailureKind.SaveData, "zh-TW").Body, view.MessageText);
            button.onClick.Invoke();
            Assert.AreEqual(1, clicks, "Positive control: the retry action runs, while its recursive click is blocked.");
            view.Show(BootstrapFailureKind.MasterData, "en", retry);
            Assert.AreSame(button, view.RetryButton);
            button.onClick.Invoke();
            Assert.AreEqual(2, clicks);
            Assert.AreEqual(1, view.GetComponents<Canvas>().Length);
        }

        [Test]
        public void ThrowingPlatformCleanup_StillClearsServicesAndAllowsManualRetry()
        {
            CopyMaster();
            var boot = Bootstrap();
            boot.Boot();
            _platforms[0].ThrowOnDispose = true;
            ExpectFailure(BootstrapFailureKind.Other);
            ExpectFailure(BootstrapFailureKind.Other);
            StartBootstrap(boot);
            Assert.IsFalse(GameServices.IsReady);
            Assert.IsNull(GameServices.PlatformBridge);
            Assert.IsNull(GameServices.Platform);
            Assert.IsNotNull(boot.FailureView.RetryButton);
            Assert.IsFalse(boot.CanSaveProfile);
            foreach (string log in Directory.GetFiles(Path.Combine(_root, "logs"), "*.log"))
                Assert.IsFalse(File.ReadAllText(log).Contains("PRIVATE_DISPOSE_VALUE"));
            Create<TitleScreenView>("CleanupRecoveryTitle");
            Assert.IsTrue(boot.RetryBoot());
            Assert.IsTrue(boot.CanSaveProfile);
            Assert.AreEqual(2, _platformCreations);
        }

        [Test]
        public void MissingMaster_RetryInstallsOnce_AndSavingWaitsForInitialNavigation()
        {
            var boot = Bootstrap();
            ExpectFailure(BootstrapFailureKind.MasterData);
            boot.Boot();
            Assert.AreEqual(BootstrapFailureKind.MasterData, boot.LastFailure);
            Assert.IsTrue(boot.FailureView.gameObject.activeSelf);
            Assert.IsFalse(GameServices.IsReady);
            Assert.IsFalse(boot.CanSaveProfile);
            boot.SaveIfDirty();
            Assert.IsFalse(File.Exists(ProfilePath));
            CopyMaster();
            Assert.IsTrue(boot.RetryBoot());
            Assert.IsTrue(boot.BootSucceeded);
            Assert.IsFalse(boot.CanSaveProfile, "Services alone must not enable saving before the initial screen is ready.");
            boot.SaveIfDirty();
            Assert.IsFalse(File.Exists(ProfilePath));
            var title = Create<TitleScreenView>("IsolatedTitle");
            StartBootstrap(boot);
            Assert.IsTrue(boot.CanSaveProfile);
            Assert.AreSame(title, GameServices.Navigator.CurrentScreen);
            Assert.AreEqual(1, GameServices.Navigator.Count);
            var core = GameServices.Core;
            boot.Boot();
            Assert.IsFalse(boot.RetryBoot());
            StartBootstrap(boot);
            Assert.AreEqual(1, _platformCreations);
            Assert.AreSame(core, GameServices.Core);
            Assert.AreEqual(1, GameServices.Navigator.Count);
            var duplicate = Bootstrap();
            duplicate.Boot();
            Assert.IsFalse(duplicate.enabled);
            Assert.AreSame(core, GameServices.Core);
            Assert.AreEqual(1, _platformCreations);
            boot.SaveIfDirty();
            Assert.IsTrue(File.Exists(ProfilePath), "Positive control: a new player may save after a complete successful startup.");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CorruptMainAndBackups_ArePreservedThroughFailureAndRetry_WithoutLeakingContent(bool repairMain)
        {
            CopyMaster();
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            string privateValue = "PRIVATE_SAVE_" + Guid.NewGuid().ToString("N");
            var original = new Dictionary<string, byte[]>();
            for (int i = 0; i <= FileSaveStore.BackupCount; i++)
            {
                string path = ProfilePath + (i == 0 ? string.Empty : ".bak" + i);
                File.WriteAllText(path, "{" + privateValue + " invalid save");
                original[path] = File.ReadAllBytes(path);
            }
            var logs = new List<string>();
            Application.LogCallback capture = (message, stack, type) => logs.Add(message);
            Application.logMessageReceived += capture;
            try
            {
                var boot = Bootstrap();
                ExpectFailure(BootstrapFailureKind.SaveData);
                boot.Boot();
                Assert.IsFalse(boot.BootSucceeded);
                Assert.IsFalse(boot.CanSaveProfile);
                Assert.AreEqual(0, _platformCreations);
                Assert.IsFalse(boot.FailureView.MessageText.Contains(privateValue));
                var overlay = boot.FailureView;
                ExpectFailure(BootstrapFailureKind.SaveData);
                overlay.RetryButton.onClick.Invoke();
                Assert.AreSame(overlay, boot.FailureView);
                boot.SaveIfDirty();
                typeof(GameBootstrap).GetMethod("OnApplicationQuit", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(boot, null);
                foreach (var file in original) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key));
                Assert.AreEqual(original.Count, Directory.GetFiles(Path.GetDirectoryName(ProfilePath)).Length);
                Assert.IsFalse(string.Join("\n", logs).Contains(privateValue));
                foreach (string log in Directory.GetFiles(Path.Combine(_root, "logs"), "*.log"))
                    Assert.IsFalse(File.ReadAllText(log).Contains(privateValue));
                if (repairMain)
                {
                    var master = MasterDataLoader.LoadFromDirectory(_masterDirectory);
                    var player = GameCore.NewPlayer(master, new SystemClock());
                    File.WriteAllText(ProfilePath, SaveCodec.Encode(player, "isolated", DateTime.UtcNow));
                    byte[] repaired = File.ReadAllBytes(ProfilePath);
                    Create<TitleScreenView>("RepairedTitle");
                    Assert.IsTrue(boot.RetryBoot());
                    StartBootstrap(boot);
                    Assert.IsTrue(boot.CanSaveProfile);
                    CollectionAssert.AreEqual(repaired, File.ReadAllBytes(ProfilePath), "Retry itself must not rotate or rewrite the repaired file.");
                    foreach (var file in original)
                        if (file.Key != ProfilePath) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key));
                }
            }
            finally { Application.logMessageReceived -= capture; }
        }

        [Test]
        public void ValidBackup_BootsWithoutRewritingAnySaveCandidateBeforeNavigation()
        {
            CopyMaster();
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            var master = MasterDataLoader.LoadFromDirectory(_masterDirectory);
            var player = GameCore.NewPlayer(master, new SystemClock());
            player.Profile.CreatedAtUtc = "2026-11-16T00:00:00Z";
            File.WriteAllText(ProfilePath, "invalid main save");
            File.WriteAllText(ProfilePath + ".bak1", SaveCodec.Encode(player, "isolated", DateTime.UtcNow));
            var original = new Dictionary<string, byte[]>();
            foreach (string path in Directory.GetFiles(Path.GetDirectoryName(ProfilePath))) original[path] = File.ReadAllBytes(path);
            var boot = Bootstrap();
            boot.Boot();
            Assert.IsTrue(boot.BootSucceeded);
            Assert.AreEqual(player.Profile.CreatedAtUtc, GameServices.Core.Player.Profile.CreatedAtUtc, "Positive control: the valid backup, rather than a new player, was loaded.");
            Assert.IsFalse(boot.CanSaveProfile);
            boot.SaveIfDirty();
            foreach (var file in original) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key));
            Create<TitleScreenView>("BackupTitle");
            StartBootstrap(boot);
            Assert.IsTrue(boot.CanSaveProfile);
            foreach (var file in original) CollectionAssert.AreEqual(file.Value, File.ReadAllBytes(file.Key));
        }

        [Test]
        public void InvalidMaster_AndUnavailableLogger_StillShowDataFailure()
        {
            CopyMaster();
            File.WriteAllText(Path.Combine(_masterDirectory, "characters.json"), "[]");
            var invalid = MasterDataLoader.LoadFromDirectory(_masterDirectory);
            Assert.IsNotEmpty(MasterDataValidator.Validate(invalid), "Positive control: this fixture reaches the validation error path.");
            File.WriteAllText(Path.Combine(_root, "logs"), "Blocks creation of the log directory.");
            var boot = Bootstrap();
            ExpectFailure(BootstrapFailureKind.MasterData);
            boot.Boot();
            Assert.AreEqual(BootstrapFailureKind.MasterData, boot.LastFailure);
            Assert.IsNull(boot.CrashLogger);
            Assert.IsNotNull(boot.FailureView.RetryButton);
            Assert.IsFalse(boot.CanSaveProfile);
            Assert.IsFalse(File.Exists(ProfilePath));
        }

        [Test]
        public void MissingTitle_CleansInstalledPlatform_ThenRetryCreatesOneNewSession()
        {
            CopyMaster();
            var boot = Bootstrap();
            boot.Boot();
            Assert.IsTrue(boot.BootSucceeded, "Positive control: services were installed before initial navigation fails.");
            Assert.AreEqual(1, _platformCreations);
            ExpectFailure(BootstrapFailureKind.Other);
            StartBootstrap(boot);
            Assert.IsFalse(boot.CanSaveProfile);
            Assert.IsFalse(GameServices.IsReady);
            Assert.AreEqual(1, _platforms[0].DisposeCalls);
            Assert.IsFalse(File.Exists(ProfilePath));
            var title = Create<TitleScreenView>("LateTitle");
            Assert.IsTrue(boot.RetryBoot());
            Assert.AreEqual(2, _platformCreations);
            Assert.AreEqual(1, boot.GetComponents<Game.Unity.Audio.UnityAudioDriver>().Length);
            Assert.AreEqual(0, _platforms[1].DisposeCalls);
            Assert.AreSame(title, GameServices.Navigator.CurrentScreen);
            Assert.AreEqual(1, GameServices.Navigator.Count);
            Assert.IsFalse(boot.FailureView.gameObject.activeSelf);
        }

        [Test]
        public void ReentrantBoot_AndFailedFactory_DoNotEnableSavingOrLeakExceptionMessage()
        {
            CopyMaster();
            string privateValue = "PRIVATE_FACTORY_" + Guid.NewGuid().ToString("N");
            GameBootstrap boot = null;
            bool fail = true;
            boot = Bootstrap(() =>
            {
                Assert.IsTrue(boot.IsBooting);
                Assert.IsFalse(boot.RetryBoot());
                boot.Boot();
                if (fail) throw new InvalidOperationException(privateValue);
                return CreatePlatform();
            });
            ExpectFailure(BootstrapFailureKind.Other);
            boot.Boot();
            Assert.IsFalse(boot.CanSaveProfile);
            Assert.IsFalse(boot.FailureView.MessageText.Contains(privateValue));
            foreach (string log in Directory.GetFiles(Path.Combine(_root, "logs"), "*.log"))
                Assert.IsFalse(File.ReadAllText(log).Contains(privateValue));
            fail = false;
            Assert.IsTrue(boot.RetryBoot());
            Create<TitleScreenView>("FactoryRecoveryTitle");
            StartBootstrap(boot);
            Assert.IsTrue(boot.CanSaveProfile);
            Assert.AreEqual(1, _platformCreations);
        }

        [UnityTest]
        public IEnumerator RetryAndRepeatedBoot_RegisterOneCrashCallback()
        {
            var boot = Bootstrap();
            ExpectFailure(BootstrapFailureKind.MasterData);
            boot.Boot();
            int failedLogs = boot.CrashLogger.GetLogFileCount();
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: PRIVATE_BOOT_CALLBACK_VALUE"));
            Debug.LogException(new InvalidOperationException("PRIVATE_BOOT_CALLBACK_VALUE"));
            for (int i = 0; i < 60 && boot.CrashLogger.GetLogFileCount() == failedLogs; i++) yield return null;
            Assert.AreEqual(failedLogs + 1, boot.CrashLogger.GetLogFileCount());
            foreach (string log in Directory.GetFiles(Path.Combine(_root, "logs"), "*.log"))
                Assert.IsFalse(File.ReadAllText(log).Contains("PRIVATE_BOOT_CALLBACK_VALUE"));
            CopyMaster();
            Assert.IsTrue(boot.RetryBoot());
            boot.Boot();
            boot.Boot();
            int before = boot.CrashLogger.GetLogFileCount();
            LogAssert.Expect(LogType.Exception, new Regex("InvalidOperationException: Isolated callback probe"));
            Debug.LogException(new InvalidOperationException("Isolated callback probe"));
            for (int i = 0; i < 60 && boot.CrashLogger.GetLogFileCount() == before; i++) yield return null;
            yield return null;
            Assert.AreEqual(before + 1, boot.CrashLogger.GetLogFileCount(), "One Unity exception must create exactly one log after retries.");
        }
    }
}
#endif
