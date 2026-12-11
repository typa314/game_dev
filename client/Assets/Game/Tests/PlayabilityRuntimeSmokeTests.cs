#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Game.Core;
using Game.Core.UI;
using Game.Domain;
using Game.Domain.Battle;
using Game.Unity;
using Game.Unity.UI;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace Game.Tests
{
    public sealed class PlayabilityRuntimeSmokeTests
    {
        [UnityTest]
        public IEnumerator ActualFrames_TitleSortieVictoryAndReturn()
        {
            // Start in an empty scene so the player's real bootstrap/saves are never used.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            yield return new EnterPlayMode();
            var objects = new List<GameObject>();
            try
            {
                GameServices.Clear();
                var master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
                var clock = new SystemClock();
                var rating = new RatingPolicy(Rating.G, Rating.G);
                var core = new GameCore(master, GameCore.NewPlayer(master, clock), new SplitMix64Random(7), clock, rating);
                GameServices.Install(core, null, null, rating);
                var camera = new GameObject("SmokeCamera", typeof(Camera));
                objects.Add(camera);
                var events = new GameObject("SmokeEventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                objects.Add(events);
                var lobbyGo = new GameObject("LobbyUI");
                objects.Add(lobbyGo);
                lobbyGo.SetActive(false);
                var lobby = lobbyGo.AddComponent<LobbyView>();
                var stagesGo = new GameObject("StageSelectUI");
                objects.Add(stagesGo);
                stagesGo.SetActive(false);
                var stages = stagesGo.AddComponent<StageSelectView>();
                var runnerGo = new GameObject("SmokeBattleRunner");
                objects.Add(runnerGo);
                var runner = runnerGo.AddComponent<BattleRunner>();
                var debug = runnerGo.AddComponent<DebugMenu>();
                debug.enabled = false;
                runnerGo.AddComponent<BattleDebugView>(); // Exercise the real OnGUI path with two slots.
                var titleGo = new GameObject("TitleScreenUI");
                objects.Add(titleGo);
                var title = titleGo.AddComponent<TitleScreenView>();
                GameServices.Navigator.Push(title);
                yield return null;
                Capture("runtime-title.png");
                title.BtnStart.onClick.Invoke();
                yield return null;
                Assert.IsFalse(titleGo.activeSelf);
                lobby.OpenStageSelect();
                LogAssert.Expect(LogType.Log, new Regex("^\\[Battle\\] .*st_1_01 seed="));
                LogAssert.Expect(LogType.Log, new Regex("^\\[Battle\\] .*st_1_01 .*Win"));
                stages.OnClickStartBattle();
                yield return null;
                Assert.IsTrue(runner.IsRunning);
                Assert.AreEqual(2, runner.TeamSnapshot.Count);
                CollectionAssert.AreEqual(runner.TeamSnapshot,
                    runner.Sim.Units.Where(u => u.Alive && u.Side == Side.Ally).Select(u => u.T.Id));
                Assert.IsEmpty(runner.Sim.Recorded, "Both characters start on the field before any player input.");
                var page = runnerGo.GetComponent<BattlePageView>();
                var runFrames = new HashSet<string>();
                int firstUid = runner.Sim.Units[0].Uid;
                for (int sample = 0; sample < 6; sample++)
                {
                    for (int tick = 0; tick < 8; tick++) runner.StepSim();
                    yield return null;
                    page.Refresh();
                    Sprite frame = page.GetUnitTransform(firstUid).Find("Visual").GetComponent<Image>().sprite;
                    if (frame.name.Contains(".run.")) runFrames.Add(frame.name);
                }
                Assert.Greater(runFrames.Count, 1, "Forward movement must play several distinct authored run frames.");
                bool observedSkill = false;
                for (int tick = 0; tick < 400 * runner.Sim.TicksPerSecond && runner.IsRunning; tick++)
                {
                    bool captureSkill = false;
                    if (tick % runner.Sim.TicksPerSecond == 0)
                    {
                        for (int slot = 0; slot < runner.TeamSnapshot.Count; slot++)
                        {
                            if (!observedSkill && !runner.Sim.CanDeploy(slot))
                            {
                                if (slot != 1 || tick < 45 * runner.Sim.TicksPerSecond || !runner.Sim.IsSkillReady(slot))
                                    continue;
                                captureSkill = true;
                            }
                            runner.TapSlot(slot);
                        }
                    }
                    runner.StepSim();
                    if (tick == 20 * runner.Sim.TicksPerSecond)
                    {
                        page.Refresh();
                        Capture("runtime-battle.png");
                    }
                    if (captureSkill)
                    {
                        page.Refresh();
                        Assert.IsTrue(runner.Sim.Units.Any(u => u.Side == Side.Ally && u.AtkBuffPct == 60));
                        Assert.IsTrue(page.GetComponentsInChildren<Image>().Any(image =>
                            image.sprite != null && image.sprite.name == "SkillImpactRing"));
                        runner.enabled = false;
                        yield return new WaitForSecondsRealtime(0.17f);
                        Capture("runtime-skill.png");
                        runner.enabled = true;
                        observedSkill = true;
                    }
                    if (tick % 90 == 0) yield return null;
                }
                Assert.IsTrue(observedSkill, "First-stage smoke must exercise the screen feedback for Rin's skill.");
                yield return null; // Update submits the actual recorded battle and shows the result.
                Assert.AreEqual(BattleOutcome.Win, runner.Sim.Outcome);
                Assert.IsNotNull(runner.LastReward);
                Assert.IsTrue(runner.LastReward.Ok, runner.LastReward.Error);
                Assert.IsTrue(core.Player.Stages.ContainsKey("st_1_01"));
                Assert.IsFalse(page.SkillCutInPanel.activeSelf);
                Assert.IsFalse(page.GetComponentsInChildren<Image>().Any(image =>
                    image.sprite != null && image.sprite.name == "SkillImpactRing"));
                var back = page.GetComponentsInChildren<Button>(true).Single(b => b.name == "LobbyBtn");
                Assert.IsTrue(back.gameObject.activeInHierarchy);
                Capture("runtime-result.png");
                back.onClick.Invoke();
                yield return null;
                Assert.IsTrue(lobbyGo.activeSelf);
                Assert.AreSame(lobby, GameServices.Navigator.CurrentScreen);
                Assert.AreEqual("st_1_02", StageSelectPresenter.GetRecommendedStage(core).Id);
                lobby.OpenStageSelect();
                Assert.AreSame(stages, GameServices.Navigator.CurrentScreen);
                Assert.AreEqual(1, stages.CurrentChapter);
                Assert.AreEqual("st_1_02", stages.SelectedStageId);
                Assert.IsFalse(debug.enabled);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                for (int i = objects.Count - 1; i >= 0; i--)
                    if (objects[i] != null) UnityEngine.Object.DestroyImmediate(objects[i]);
                GameServices.Clear();
            }
            yield return new ExitPlayMode();
        }

        private static void Capture(string name)
        {
            string output = Environment.GetEnvironmentVariable("GAME_DEV_ARTIFACT_DIR");
            if (string.IsNullOrEmpty(output)) return;
            var camera = UnityEngine.Object.FindAnyObjectByType<Camera>();
            var canvases = UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isActiveAndEnabled).ToArray();
            var modes = canvases.Select(c => c.renderMode).ToArray();
            var cameras = canvases.Select(c => c.worldCamera).ToArray();
            var distances = canvases.Select(c => c.planeDistance).ToArray();
            var target = new RenderTexture(1280, 720, 24);
            var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                foreach (var canvas in canvases)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = 1f;
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                image.Apply();
                File.WriteAllBytes(Path.Combine(output, name), image.EncodeToPNG());
            }
            finally
            {
                for (int i = 0; i < canvases.Length; i++)
                {
                    canvases[i].renderMode = modes[i];
                    canvases[i].worldCamera = cameras[i];
                    canvases[i].planeDistance = distances[i];
                }
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                UnityEngine.Object.DestroyImmediate(image);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }
    }
}
#endif
