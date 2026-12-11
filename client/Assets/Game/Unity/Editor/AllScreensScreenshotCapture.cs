using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Core.Assets;
using Game.Core.Gallery;
using Game.Core.Localization;
using Game.Core.Platform;
using Game.Core.Persistence;
using Game.Core.Story.MiniScript;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.Player;
using Game.Unity.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Unity.EditorTools
{
    /// <summary>
    /// 批次渲染全遊戲 12 個主要 UI 畫面為 1920x1080 PNG，供人工與 Agent 目視檢查排版與視覺品質。
    /// 僅使用記憶體測試資料，絕不觸碰本機真實玩家存檔。
    /// </summary>
    public static class AllScreensScreenshotCapture
    {
        public static void CaptureBefore() => CaptureAll("before");
        public static void CaptureAfter() => CaptureAll("after");

        public static void CaptureFirstSortieFixtures()
        {
            foreach (string fixture in new[] { "fresh", "cleared", "roster", "story" }) CaptureAll(fixture, fixture);
        }

        private sealed class CaptureClock : IClock
        {
            public DateTime UtcNow => new DateTime(2026, 12, 10, 1, 0, 0, DateTimeKind.Utc);
            public DateTime LocalNow => UtcNow.AddHours(8);
        }

        private static void CaptureAll(string tag, string fixture = "showcase")
        {
            string root = Environment.GetEnvironmentVariable("GAME_DEV_ARTIFACT_DIR");
            string outDir = Path.Combine(root ?? @"C:\Users\typa3\agent_tmp\game_dev\ui_audit", tag);
            Directory.CreateDirectory(outDir);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("CaptureCamera");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.07f, 0.11f, 1f);
            camGo.tag = "MainCamera";

            string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            var master = MasterDataLoader.LoadFromDirectory(Path.Combine(repoRoot, "data", "master"));
            var clock = new CaptureClock();
            var player = GameCore.NewPlayer(master, clock);
            if (fixture == "cleared")
            {
                var first = player.Stages["st_1_01"];
                first.Cleared = true;
                first.Stars = 3;
                first.ClearCount = 1;
                player.Stages["st_1_02"] = new StageProgress { Unlocked = true };
            }
            string[] featured = { "char04_elysia", "char02_luna", "char03_scarlet", "char05_rin", "char06_seraphina", "char18_sakura_miko" };
            var extra = fixture == "roster" ? master.Characters.Keys.Take(44) :
                fixture == "showcase" ? (IEnumerable<string>)featured : Array.Empty<string>();
            if (fixture == "roster" || fixture == "showcase")
            {
                player.AddItem("gem", 6500);
                player.AddItem("gold", 88000);
            }
            foreach (var cid in extra)
            {
                if (!player.Characters.ContainsKey(cid))
                {
                    player.Characters[cid] = new CharacterState
                    {
                        CurrentRarity = master.Characters.TryGetValue(cid, out var cdef) ? cdef.Rarity : "SSR",
                        Level = 25,
                        Awaken = 2,
                        Affection = 320,
                        UnlockedPortraitStages = new HashSet<string> { $"ps_{cid.Substring(0, 6)}_s1" },
                        PortraitStage = $"ps_{cid.Substring(0, 6)}_s1"
                    };
                }
            }
            player.Lobby.Character = "char04_elysia";
            player.Lobby.Scene = "scene_lobby_default";
            player.Gallery.Add("cg_elysia_smile_g");

            var rating = new RatingPolicy(Rating.G, Rating.G);
            var core = new GameCore(master, player, new SplitMix64Random(42UL), clock, rating);
            core.OnLoaded();
            if (fixture == "roster" && !core.SetTeam(player.Characters.Keys.Take(10).ToList()).Ok)
                throw new InvalidOperationException("Could not set the 10-slot screenshot team.");
            var catalog = new AssetCatalog();
            catalog.LoadFromFile(Path.Combine(repoRoot, "data", "asset_manifest.csv"));
            var assets = new AssetService(rating, catalog);
            var loc = new LocalizationService("zh-TW");
            loc.LoadFromDirectory(Path.Combine(repoRoot, "data", "loc"));
            var nav = new ScreenNavigator();
            var storySaves = new StorySaveService(clock: clock);
            GameServices.Install(core, null, assets, rating, new NullPlatformService(), null, navigator: nav, localization: loc);
            try
            {
                File.WriteAllText(Path.Combine(outDir, "fixture.txt"), $"{fixture}; 1920x1080; zh-TW; RNG=42; clock={clock.UtcNow:o}; owned={player.Characters.Count}");

                if (fixture == "story")
                {
                    const string scriptId = "prologue.txt";
                    var script = MiniScript.Parse(File.ReadAllText(Path.Combine(repoRoot, "data", "story", scriptId)));
                    var story = new MiniScriptRunner(script, rating);
                    story.Start(script.Nodes.Keys.First());
                    storySaves.Save("slot_001", story, scriptId: scriptId);
                    RenderScreen(cam, outDir, "13_story_slots.png", () =>
                    {
                        var go = new GameObject("SaveLoadModalUI");
                        go.AddComponent<SaveLoadModalView>().Open(SaveLoadModalView.ModalMode.Load, null, storySaves, script);
                        return go;
                    });
                }

                // 1. Title
                RenderScreen(cam, outDir, "01_title.png", () =>
                {
                    var go = new GameObject("TitleScreenUI");
                    var v = go.AddComponent<TitleScreenView>();
                    v.Initialize();
                    return go;
                });

                // 2. Lobby
                RenderScreen(cam, outDir, "02_lobby.png", () =>
                {
                    var go = new GameObject("LobbyUI");
                    var v = go.AddComponent<LobbyView>();
                    v.Initialize(core);
                    v.SetBackground("scene_lobby_default", TimeOfDay.Morning);
                    v.SetGreeting("指揮官，今天也要一起出擊作戰喔！");
                    return go;
                });

                // 3. Gacha
                RenderScreen(cam, outDir, "03_gacha.png", () =>
                {
                    var go = new GameObject("GachaUI");
                    var v = go.AddComponent<GachaView>();
                    v.Initialize(core);
                    v.SwitchBanner("banner_std");
                    return go;
                });

                // 4. StageSelect
                RenderScreen(cam, outDir, "04_stage_select.png", () =>
                {
                    var go = new GameObject("StageSelectUI");
                    var v = go.AddComponent<StageSelectView>();
                    v.InitializeForTesting(core);
                    return go;
                });

                // 5. Battle
                RenderScreen(cam, outDir, "05_battle.png", () =>
                {
                    var go = new GameObject("BattleRunnerUI");
                    var runner = go.AddComponent<BattleRunner>();
                    var view = go.AddComponent<BattlePageView>();
                    view.InitializeForTesting(runner);
                    runner.StartBattle("st_1_01", 42UL);
                    for (int i = 0; i < 45; i++) runner.StepSim();
                    runner.Deploy(0);
                    for (int i = 0; i < 30; i++) runner.StepSim();
                    view.Refresh();
                    return go;
                });

                // 6. CharacterRoster
                RenderScreen(cam, outDir, "06_roster.png", () =>
                {
                    var go = new GameObject("CharacterRosterUI");
                    var v = go.AddComponent<CharacterRosterView>();
                    v.InitializeForTesting(core);
                    v.SelectCharacter("char04_elysia");
                    return go;
                });

                // 7. Wardrobe
                RenderScreen(cam, outDir, "07_wardrobe.png", () =>
                {
                    var go = new GameObject("WardrobeUI");
                    var v = go.AddComponent<WardrobeView>();
                    v.InitializeForTesting(core);
                    v.SelectCharacter("char04_elysia");
                    return go;
                });

                // 8. StoryHub
                RenderScreen(cam, outDir, "08_story_hub.png", () =>
                {
                    var gallery = new GalleryService();
                    gallery.AddCg(new CgDef("cg_elysia_smile_g", "char04_elysia", Rating.G, "Elysia"));
                    var go = new GameObject("StoryHubUI");
                    var v = go.AddComponent<StoryHubView>();
                    v.InitializeForTesting(core, gallery);
                    return go;
                });

                // 9. StoryPlayer
                RenderScreen(cam, outDir, "09_story_player.png", () =>
                {
                    var go = new GameObject("StoryPlayerUI");
                    var v = go.AddComponent<StoryPlayerView>();
                    string scriptText = File.ReadAllText(Path.Combine(repoRoot, "data", "story", "route_char04_ch1.txt"));
                    var script = MiniScript.Parse(scriptText);
                    v.LoadAndPlay("route_char04_ch1.txt", script, core, false, navigate: false);
                    return go;
                });

                // 10. Encounter
                RenderScreen(cam, outDir, "10_encounter.png", () =>
                {
                    var go = new GameObject("EncounterUI");
                    var v = go.AddComponent<EncounterView>();
                    v.InitializeForTesting(core);
                    return go;
                });

                // 11. Achievement
                RenderScreen(cam, outDir, "11_achievement.png", () =>
                {
                    var go = new GameObject("AchievementUI");
                    var v = go.AddComponent<AchievementView>();
                    v.InitializeForTesting(core);
                    return go;
                });

                // 12. Settings
                RenderScreen(cam, outDir, "12_settings.png", () =>
                {
                    var go = new GameObject("SettingsModalUI");
                    var v = go.AddComponent<SettingsModalView>();
                    v.Initialize(core, loc: loc);
                    return go;
                });
            }
            finally
            {
                GameServices.Clear();
            }

            Debug.Log($"[AllScreensScreenshotCapture] Captured 12 screens to {outDir}");
        }

        private static void RenderScreen(Camera cam, string outDir, string filename, Func<GameObject> build)
        {
            GameObject go = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                const int w = 1920;
                const int h = 1080;
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                cam.targetTexture = rt;

                go = build();
                if (go == null) return;
                var canvases = go.GetComponentsInChildren<Canvas>(true);
                foreach (var c in canvases)
                {
                    c.renderMode = RenderMode.ScreenSpaceCamera;
                    c.worldCamera = cam;
                    c.planeDistance = 100f;
                }
                Canvas.ForceUpdateCanvases();
                cam.Render();

                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                File.WriteAllBytes(Path.Combine(outDir, filename), tex.EncodeToPNG());
            }
            catch (Exception ex)
            {
                Debug.LogError($"[AllScreensScreenshotCapture] Failed {filename}: {ex}");
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = null;
                if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
