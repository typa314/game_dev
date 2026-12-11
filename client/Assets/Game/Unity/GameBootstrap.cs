using System;
using System.Collections.Generic;
using System.IO;
using Game.Core;
using Game.Core.Diagnostics;
using Game.Core.Persistence;
using Game.Core.Platform;
using Game.Domain;
using Game.Domain.MasterData;
using Game.Domain.Player;
using Game.Unity.Platform;
using Game.Unity.UI;
using UnityEngine;

namespace Game.Unity
{
    /// <summary>
    /// Boot 場景的進入點（design/03 §3）：載入主資料 → 驗證 → 讀取存檔 → 建立 GameCore → 初始化平台服務 → 註冊到 GameServices。
    /// 之後定期把 GameCore.Dirty 寫回存檔，並調度 Steam 回呼。
    /// 啟動後顯示標題頁；失敗顯示獨立提示，僅允許手動重試。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public sealed class GameBootstrap : MonoBehaviour
    {
        public const string ProfileFile = "profile.json";
        private const float AutoSaveIntervalSec = 2f;

        [SerializeField] private BuildProfile buildProfile;

        private float _saveTimer;
        private LocalCrashLogger _crashLogger;
        private static GameBootstrap _instance;
        private bool _logSubscribed;
        private bool _bootInProgress;
        private bool _bootSucceeded;
        private bool _startCalled;
        private bool _readyForAutosave;
        private bool _infrastructureInitialized;
        private BootstrapFailureKind _bootPhase = BootstrapFailureKind.Other;
        private BootstrapFailureView _failureView;
        private IPlatformService _pendingPlatform;
        private PlatformAchievementBridge _pendingBridge;
        private AssetService _pendingAssets;
        private string _masterDirectoryOverride;
        private string _persistentDirectoryOverride;
        private Func<IPlatformService> _platformFactoryOverride;
        private string _startupLocale;

        public bool BootSucceeded => _bootSucceeded;
        public bool IsBooting => _bootInProgress;
        public bool CanSaveProfile => _bootSucceeded && _readyForAutosave && GameServices.IsReady && GameServices.SaveStore != null;
        public BootstrapFailureKind LastFailure { get; private set; }
        public BootstrapFailureView FailureView => _failureView;
        private string PersistentDirectory => _persistentDirectoryOverride ?? Application.persistentDataPath;

        public LocalCrashLogger CrashLogger => _crashLogger;
        public static LocalCrashLogger GlobalCrashLogger { get; private set; }

        private string GameVersion
        {
            get { return buildProfile != null ? buildProfile.GameVersion : "0.0.0-dev"; }
        }

        private void Awake()
        {
            if (!ClaimOwnership()) return;
            DontDestroyOnLoad(gameObject);
            if (GetComponent<UiNavigationInput>() == null) gameObject.AddComponent<UiNavigationInput>();
            if (!Application.isEditor) UseRequestedProfileDirectory();
            if (enabled) Boot();
        }

        private void UseRequestedProfileDirectory()
        {
            const string prefix = "-game-dev-profile-dir=";
            foreach (string argument in Environment.GetCommandLineArgs())
            {
                if (!argument.StartsWith(prefix, StringComparison.Ordinal)) continue;
                string path = argument.Substring(prefix.Length);
                if (Path.IsPathFullyQualified(path) && Directory.Exists(path))
                {
                    _persistentDirectoryOverride = Path.GetFullPath(path);
                    Debug.Log("[Boot] Using explicit profile directory: " + _persistentDirectoryOverride);
                }
                else
                {
                    Debug.LogError("[Boot] Explicit profile directory must be an existing absolute directory.");
                    enabled = false;
                    Application.Quit(2);
                }
                return;
            }
        }

        private void Start()
        {
            _startCalled = true;
            if (!GameServices.IsReady) return;
            try { ShowInitialScreen(); _readyForAutosave = true; }
            catch (Exception e) { _bootPhase = BootstrapFailureKind.Other; FailBoot(e); }
        }

        private void ShowInitialScreen()
        {
            if (!GameServices.IsReady || GameServices.Navigator.CurrentScreen != null) return;
            var title = FindAnyObjectByType<TitleScreenView>(FindObjectsInactive.Include);
            if (title == null) throw new InvalidOperationException("StartupTitleMissing");
            title.Initialize();
            if (!GameServices.Navigator.Push(title)) throw new InvalidOperationException("StartupNavigationUnavailable");
        }

        private void OnDestroy()
        {
            if (_logSubscribed) Application.logMessageReceivedThreaded -= HandleUnityLog;
            _logSubscribed = false;
            if (ReferenceEquals(GlobalCrashLogger, _crashLogger))
            {
                GlobalCrashLogger = null;
            }
            if (ReferenceEquals(_instance, this))
            {
                _bootSucceeded = false;
                ReleasePendingServices();
                try { GameServices.Clear(); }
                catch (Exception e) { LogBootFailure(BootstrapFailureKind.Other, e); }
                _instance = null;
            }
        }

        private void HandleUnityLog(string logString, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Assert)
            {
                try
                {
                    if (_bootInProgress || !_readyForAutosave)
                        _crashLogger?.LogCrash(type.ToString(), "Unhandled Unity error during startup", null, "GameBootstrap");
                    else _crashLogger?.LogCrash(type.ToString(), logString, stackTrace);
                }
                catch { /* Logging failure must not escape the Unity callback. */ }
            }
        }

        public void Boot()
        {
            if (_bootInProgress || _bootSucceeded || !ClaimOwnership()) return;
            _bootInProgress = true;
            _bootPhase = BootstrapFailureKind.Other;
            _readyForAutosave = false;
            _saveTimer = 0f;
            try
            {
                if (!_infrastructureInitialized)
                {
                    GameServices.Clear();
                    try { _crashLogger = new LocalCrashLogger(Path.Combine(PersistentDirectory, "logs"), maxLogFiles: 10); }
                    catch (Exception logError)
                    {
                        _crashLogger = null;
                        Debug.LogWarning("[Boot] Local logger unavailable; type=" + logError.GetType().Name);
                    }
                    GlobalCrashLogger = _crashLogger;
                    if (!_logSubscribed)
                    {
                        Application.logMessageReceivedThreaded += HandleUnityLog;
                        _logSubscribed = true;
                    }
                    _infrastructureInitialized = true;
                }
                BootCore();
                _bootPhase = BootstrapFailureKind.Other;
                if (_startCalled) { ShowInitialScreen(); _readyForAutosave = true; }
                _bootSucceeded = true;
                LastFailure = BootstrapFailureKind.None;
                _failureView?.Hide();
            }
            catch (Exception e)
            {
                FailBoot(e);
            }
            finally { _bootInProgress = false; }
        }

        public bool RetryBoot()
        {
            if (_bootInProgress || _bootSucceeded) return false;
            Boot();
            return _bootSucceeded;
        }

        private void FailBoot(Exception error)
        {
            _bootSucceeded = false;
            _readyForAutosave = false;
            LastFailure = _bootPhase;
            if (GameServices.Navigator?.CurrentScreen is UnityScreenBase screen) screen.gameObject.SetActive(false);
            ReleasePendingServices();
            try { GameServices.Clear(); }
            catch (Exception cleanupError) { LogBootFailure(BootstrapFailureKind.Other, cleanupError); }
            LogBootFailure(LastFailure, error);
            if (_failureView == null)
            {
                var root = new GameObject("BootstrapFailureUI", typeof(RectTransform));
                root.transform.SetParent(transform, false);
                _failureView = root.AddComponent<BootstrapFailureView>();
            }
            _failureView.Show(LastFailure, _startupLocale ?? SystemLocale(), () => RetryBoot());
        }

        private bool ClaimOwnership()
        {
            if (_instance != null && !ReferenceEquals(_instance, this)) { enabled = false; return false; }
            _instance = this;
            return true;
        }

        private void LogBootFailure(BootstrapFailureKind kind, Exception error)
        {
            string type = error?.GetType().Name ?? "Unknown";
            string message = "[Boot] Failed: category=" + kind + " type=" + type;
            Debug.LogError(message);
            try { _crashLogger?.LogCrash(type, "Boot failure: " + kind, null, "GameBootstrap"); }
            catch { /* The failure screen must work when the log directory is unavailable. */ }
        }

        private void ReleasePendingServices()
        {
            var bridge = _pendingBridge;
            var platform = _pendingPlatform as IDisposable;
            var assets = _pendingAssets;
            _pendingBridge = null;
            _pendingPlatform = null;
            _pendingAssets = null;
            try { bridge?.Dispose(); } catch (Exception e) { LogBootFailure(BootstrapFailureKind.Other, e); }
            try { platform?.Dispose(); } catch (Exception e) { LogBootFailure(BootstrapFailureKind.Other, e); }
            try { assets?.ClearCache(); } catch (Exception e) { LogBootFailure(BootstrapFailureKind.Other, e); }
        }

        private static string SystemLocale()
        {
            switch (Application.systemLanguage)
            {
                case SystemLanguage.ChineseTraditional: return "zh-TW";
                case SystemLanguage.ChineseSimplified: return "zh-CN";
                case SystemLanguage.Japanese: return "ja";
                default: return "en";
            }
        }

#if UNITY_EDITOR
        public void ConfigureForTesting(string masterDirectory, string persistentDirectory, Func<IPlatformService> platformFactory)
        {
            if (_bootInProgress || _bootSucceeded || _infrastructureInitialized) throw new InvalidOperationException("Boot already started.");
            _masterDirectoryOverride = masterDirectory ?? throw new ArgumentNullException(nameof(masterDirectory));
            _persistentDirectoryOverride = persistentDirectory ?? throw new ArgumentNullException(nameof(persistentDirectory));
            _platformFactoryOverride = platformFactory ?? throw new ArgumentNullException(nameof(platformFactory));
        }
#endif

        private void BootCore()
        {
            _bootPhase = BootstrapFailureKind.MasterData;
            // 1. 主資料
            // TODO: Android 的 streamingAssetsPath 在 apk 內，無法用 File IO 讀；目前目標平台是 PC，之後再處理。
            string masterDir = _masterDirectoryOverride ?? Path.Combine(Application.streamingAssetsPath, "MasterData");
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(masterDir);

            // 2. 主資料驗證：有錯誤就停止啟動
            List<string> errors = MasterDataValidator.Validate(master);
            if (errors.Count > 0)
            {
                throw new InvalidDataException("MasterDataValidationFailed");
            }

            // 3. 存檔
            _bootPhase = BootstrapFailureKind.SaveData;
            var clock = new SystemClock();
            var store = new FileSaveStore(Path.Combine(PersistentDirectory, "saves"));
            var loadErrors = new List<string>();
            PlayerState player = store.ReadWithFallback<PlayerState>(ProfileFile, SaveCodec.Decode, loadErrors);
            if (player == null && loadErrors.Count > 0)
            {
                // 存檔存在但主檔與備份全部損壞：不建立新玩家，避免之後的自動存檔把備份輪替掉。
                throw new InvalidDataException("ProfileAndBackupsUnreadable");
            }
            if (loadErrors.Count > 0)
                Debug.LogWarning("[Boot] Save backup restored; unreadable candidates=" + loadErrors.Count);
            _bootPhase = BootstrapFailureKind.Other;
            bool isNew = player == null;
            if (isNew) player = GameCore.NewPlayer(master, clock);

            // 4. GameCore
            Rating buildMax = buildProfile != null ? buildProfile.MaxRating : Rating.G;
            var rating = new RatingPolicy(buildMax, player.Profile.RatingOptIn);
            var rng = new SplitMix64Random((ulong)DateTime.UtcNow.Ticks);
            var core = new GameCore(master, player, rng, clock, rating);
            core.OnLoaded();
            if (isNew) core.Dirty = true;

            // 6. 橫切服務與資產防線 (OPT-1)
            var redDots = new Game.Core.UI.RedDotService(core);
            string storySaveDir = Path.Combine(PersistentDirectory, "saves", "story");
            var storySaves = new Game.Core.Persistence.StorySaveService(storySaveDir, clock);

            Game.Core.Assets.AssetCatalog catalog = null;
            string manifestPath = Path.Combine(Application.streamingAssetsPath, "asset_manifest.csv");
            if (!File.Exists(manifestPath))
            {
                manifestPath = Path.Combine(Application.dataPath, "..", "..", "data", "asset_manifest.csv");
            }
            if (File.Exists(manifestPath))
            {
                try
                {
                    catalog = new Game.Core.Assets.AssetCatalog();
                    catalog.LoadFromFile(manifestPath);
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[Boot] AssetCatalog unavailable; type=" + ex.GetType().Name);
                }
            }

            var assetService = new AssetService(rating, catalog);
            _pendingAssets = assetService;

            string settingsPath = Path.Combine(PersistentDirectory, "settings.json");
            var settingsService = new Game.Core.Settings.SettingsService(settingsPath);
            settingsService.Load();
            _startupLocale = settingsService.Current.Language;

            var localization = new Game.Core.Localization.LocalizationService();
            string locDir = Path.Combine(Application.streamingAssetsPath, "Loc");
            if (Directory.Exists(locDir))
            {
                localization.LoadFromDirectory(locDir);
            }
            if (!string.IsNullOrEmpty(settingsService.Current.Language))
            {
                localization.SetLocale(settingsService.Current.Language);
            }

            var ageGateState = new Game.Core.AgeGate.AgeGateState
            {
                IsVerified = player.Profile.RatingOptIn != Rating.G,
                RatingOptIn = player.Profile.RatingOptIn
            };

            // M2-4: 掛載實體 UnityAudioDriver 並註冊至 AudioService
            var audioDriver = gameObject.GetComponent<Game.Unity.Audio.UnityAudioDriver>();
            if (audioDriver == null)
            {
                audioDriver = gameObject.AddComponent<Game.Unity.Audio.UnityAudioDriver>();
            }
            var audioService = new Game.Core.Audio.AudioService(audioDriver);
            if (player.Settings != null)
            {
                audioService.SetVolumes(1.0f, player.Settings.Bgm, player.Settings.Se, player.Settings.Voice);
            }

            // Platform ownership is acquired last and transferred only after Install succeeds.
            IPlatformService platform;
            if (_platformFactoryOverride != null)
            {
                platform = _platformFactoryOverride() ?? new NullPlatformService();
                _pendingPlatform = platform;
            }
            else
            {
                var steamPlatform = new SteamPlatformService();
                _pendingPlatform = steamPlatform;
                if (steamPlatform.Initialize()) platform = steamPlatform;
                else
                {
                    steamPlatform.Dispose();
                    platform = new NullPlatformService();
                    _pendingPlatform = platform;
                }
            }
            var bridge = new PlatformAchievementBridge(platform, master, core.Bus);
            _pendingBridge = bridge;

            GameServices.Install(
                core,
                store,
                assetService,
                rating,
                platform,
                bridge,
                navigator: null,
                dialogs: null,
                toasts: null,
                audio: audioService,
                localization: localization,
                settings: settingsService,
                ageGate: ageGateState,
                redDots: redDots,
                storySaves: storySaves);
            _pendingPlatform = null;
            _pendingBridge = null;
            _pendingAssets = null;

            Debug.Log("[Boot] 完成：masterDataVersion=" + master.Config.MasterDataVersion
                      + " characters=" + player.Characters.Count + (isNew ? "（新玩家）" : "")
                      + " platform=" + platform.GetType().Name);
        }

        private void Update()
        {
            if (!CanSaveProfile) return;

            if (GameServices.Platform is SteamPlatformService steamSvc)
            {
                steamSvc.RunCallbacks();
            }

            _saveTimer += Time.unscaledDeltaTime;
            if (_saveTimer < AutoSaveIntervalSec) return;
            _saveTimer = 0f;
            SaveIfDirty();
        }

        private void OnApplicationQuit()
        {
            SaveIfDirty();
        }

        // TODO: 行動平台在 OnApplicationPause(true) 時也要存檔。

        /// <summary>GameCore.Dirty 為 true 時寫入 profile.json 並清除 Dirty。</summary>
        public void SaveIfDirty()
        {
            if (!CanSaveProfile) return;
            GameCore core = GameServices.Core;
            if (core == null || !core.Dirty) return;
            try
            {
                string json = SaveCodec.Encode(core.Player, GameVersion, DateTime.UtcNow);
                GameServices.SaveStore.Write(ProfileFile, json);
                core.Dirty = false;
            }
            catch (Exception e)
            {
                // Dirty 保持 true，下一輪再試
                Debug.LogError("[Save] Failed; type=" + e.GetType().Name);
            }
        }
    }
}
