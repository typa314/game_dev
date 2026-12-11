#if UNITY_2021_1_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Core.Assets;
using Game.Core.Audio;
using Game.Core.Localization;
using Game.Core.Platform;
using Game.Domain;
using Game.Domain.Battle;
using Game.Domain.MasterData;
using Game.Unity;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Tests
{
    [TestFixture]
    public sealed class BattlePageViewTests
    {
        private List<GameObject> _createdObjects;

        [SetUp]
        public void SetUp()
        {
            _createdObjects = new List<GameObject>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_createdObjects != null)
            {
                for (int i = 0; i < _createdObjects.Count; i++)
                {
                    if (_createdObjects[i] != null)
                    {
                        UnityEngine.Object.DestroyImmediate(_createdObjects[i]);
                    }
                }
                _createdObjects.Clear();
            }
        }

        private GameObject Track(GameObject go)
        {
            _createdObjects.Add(go);
            return go;
        }

        private static BattleSetup CreateTestSetup(int length = 1000)
        {
            var stage = new StageDef
            {
                Id = "st_test",
                Length = length,
                AllyBaseHp = 1000,
                EnemyBaseHp = 1000,
                Waves = new List<WaveDef>()
            };

            var rules = new BattleRules
            {
                TicksPerSecond = 30,
                DefaultAllyBaseHp = 20000,
                EnergyMaxByLevel = new List<int> { 1000, 2000 },
                EnergyRegenPerSecByLevel = new List<int> { 50, 100 },
                EnergyUpgradeCost = new List<int> { 500 },
                StartEnergy = 500,
                CannonChargeSec = 10,
                CannonDamage = 200,
                CannonRange = 800,
                KnockbackDistance = 60,
                MaxUnitsPerSide = 10,
                MaxBattleSec = 300
            };

            return new BattleSetup
            {
                Stage = stage,
                Rules = rules,
                Team = new List<UnitTemplate>(),
                EnemyTemplates = new Dictionary<string, UnitTemplate>(),
                Seed = 12345UL
            };
        }

        [TestCase(1f, 45)]
        [TestCase(2f, 90)]
        [TestCase(4f, 181)]
        public void PlaybackRate_AdvancesFasterAndPreservesRelativeMultipliers(float speed, int expectedTicks)
        {
            var setup = CreateTestSetup();
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_PlaybackRate"));
            var runner = go.AddComponent<BattleRunner>();
            runner.InitializeForTesting(sim, setup);
            runner.Speed = speed;
            Assert.AreEqual(30, sim.TicksPerSecond);

            runner.AdvanceSimulation(1.01f);

            Assert.AreEqual(expectedTicks, sim.Tick);
        }

        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(4f)]
        public void MovingUnit_RenderPositionIsContinuousAtTickBoundaryAndWhilePaused(float speed)
        {
            var setup = CreateTestSetup();
            setup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 0, Hp = 100, SpeedMilliPerTick = 6000 });
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_Movement"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.GetComponent<BattlePageView>() ?? go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            runner.Speed = speed;

            float framePerTick = 1f / sim.TicksPerSecond / runner.PlaybackRate;
            runner.Deploy(0);
            runner.AdvanceSimulation(framePerTick);
            page.Refresh();
            var unit = sim.Units.Single();
            long initialX = unit.X;

            runner.AdvanceSimulation(framePerTick);
            page.Refresh();
            float boundary = page.GetUnitTransform(unit.Uid).anchorMin.x;
            long tickPosition = unit.X;
            Assert.Greater(tickPosition, initialX, "Positive control: the simulation moved forward.");
            int tick = sim.Tick;

            runner.AdvanceSimulation(framePerTick * 0.5f);
            page.Refresh();
            float halfway = page.GetUnitTransform(unit.Uid).anchorMin.x;
            Assert.AreEqual(tick, sim.Tick);
            Assert.Greater(halfway, boundary, "Render movement may not slide backwards just after a tick.");

            runner.Paused = true;
            runner.AdvanceSimulation(framePerTick * 4f);
            page.Refresh();
            Assert.AreEqual(tick, sim.Tick);
            Assert.AreEqual(tickPosition, unit.X);
            Assert.That(page.GetUnitTransform(unit.Uid).anchorMin.x, Is.EqualTo(halfway).Within(0.00001f));
        }

        [Test]
        public void MovingUnit_ManualStepResetsTheFractionalFrameClock()
        {
            var setup = CreateTestSetup();
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_ManualStepClock"));
            var runner = go.AddComponent<BattleRunner>();
            runner.InitializeForTesting(sim, setup);
            float tickSeconds = 1f / sim.TicksPerSecond / runner.PlaybackRate;

            runner.AdvanceSimulation(tickSeconds * 0.75f);
            Assert.AreEqual(0, sim.Tick);
            runner.StepSim();
            Assert.AreEqual(1, sim.Tick);

            runner.AdvanceSimulation(tickSeconds * 0.5f);
            Assert.AreEqual(1, sim.Tick, "Resuming after a manual step starts a fresh tick interval.");
            runner.AdvanceSimulation(tickSeconds * 0.5f);
            Assert.AreEqual(2, sim.Tick);
        }

        [Test]
        public void MovingUnit_WhenSeveralTicksRunInOneFrame_InterpolatesOnlyTheLastTick()
        {
            var setup = CreateTestSetup();
            setup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 0, Hp = 100, SpeedMilliPerTick = 6000 });
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_MultiTickMovement"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.GetComponent<BattlePageView>() ?? go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            runner.Speed = 4f;
            float framePerTick = 1f / sim.TicksPerSecond / runner.PlaybackRate;

            runner.Deploy(0);
            runner.AdvanceSimulation(framePerTick);
            page.Refresh();
            var unit = sim.Units.Single();
            long initialX = unit.X;
            int startTick = sim.Tick;

            runner.AdvanceSimulation(framePerTick * 2.5f);
            page.Refresh();
            float displayed = page.GetUnitTransform(unit.Uid).anchorMin.x;
            long afterTwoTicks = unit.X;
            Assert.AreEqual(startTick + 2, sim.Tick);
            Assert.AreEqual(initialX + 12000, afterTwoTicks);

            // Reuse the view's coordinate mapping by rendering the expected position in single-step mode.
            var referenceSim = new BattleSimulator(setup);
            runner.InitializeForTesting(referenceSim, setup);
            runner.Deploy(0);
            runner.StepSim();
            var referenceUnit = referenceSim.Units.Single();
            referenceUnit.X = afterTwoTicks - 3000;
            page.Refresh();
            Assert.That(displayed, Is.EqualTo(page.GetUnitTransform(referenceUnit.Uid).anchorMin.x).Within(0.00001f));
        }

        [Test]
        public void OPT4_1_ContinuousSimSteps_ConsumeViewEvents_CollectsAllEventsWithoutLoss()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            var skill = new CharacterSkillDef { Id = "sk_strike", Name = "打擊", ChargeSec = 1.0, EffectType = "damage", Value = 150 };
            UnitTemplate unit = new UnitTemplate { Id = "char_valkyrie", Cost = 100, CooldownTicks = 10, Hp = 500, Atk = 50, Skill = skill, SkillChargeTicks = 10 };
            setup.Team.Add(unit);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            runner.InitializeForTesting(sim, setup);

            // 1. 出兵指令
            runner.Deploy(0);

            // 2. 單一幀內連續推進 5 個 Step (模擬幀間時間積累)
            for (int i = 0; i < 5; i++)
            {
                runner.StepSim();
            }

            // 驗證累積佇列中有事件
            Assert.IsTrue(runner.PendingViewEventCount > 0, "多個 Step 產生的事件應成功累積於 Runner 緩衝中");

            // 3. 消費所有事件
            List<BattleEvent> buffer = new List<BattleEvent>();
            runner.ConsumeViewEvents(buffer);

            // 陽性查核：buffer 內應包含 Deploy 事件，且佇列清空
            Assert.IsTrue(buffer.Any(e => e.Type == BattleEventType.Deploy), "緩衝清單應包含 Deploy 戰鬥事件");
            Assert.AreEqual(0, runner.PendingViewEventCount, "ConsumeViewEvents 後佇列應完全清空");

            // 4. 再次呼叫 ConsumeViewEvents，buffer 應為空，不重送舊事件
            runner.ConsumeViewEvents(buffer);
            Assert.AreEqual(0, buffer.Count, "無新事件時 ConsumeViewEvents 應傳回空清單");
        }

        [Test]
        public void OPT4_2_SkillCast_TriggersCutIn_And_BaseImmune_TriggersAlert()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            setup.Stage.EnemyBaseTraits.Add("immune_ranged");
            setup.Stage.EnemyBaseHp = 5000;

            // Slot 0: 近戰充能技能角色
            var skill = new CharacterSkillDef { Id = "sk_valkyrie", Name = "女武神戰歌", ChargeSec = 1.0, EffectType = "damage", Value = 200 };
            UnitTemplate valkyrie = new UnitTemplate { Id = "char_valkyrie", Cost = 100, CooldownTicks = 10, Hp = 1000, Atk = 100, Skill = skill, SkillChargeTicks = 10 };
            setup.Team.Add(valkyrie);

            // Slot 1: 遠程射手 (Range = 300 > 150)
            UnitTemplate sniper = new UnitTemplate { Id = "char_sniper", Cost = 100, Hp = 500, Atk = 200, RangeMilli = 300 * 1000 };
            setup.Team.Add(sniper);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            // 1. 先出兵上陣，再推進 10 ticks 使技能條充滿（未出兵前不充能）
            pageView.SetLocalizationService(LoadPackagedLocalization());
            runner.Deploy(0);
            for (int i = 0; i < 10; i++) runner.StepSim();
            Assert.IsTrue(sim.IsSkillReady(0), "第 0 格角色在場上應已滿充能");

            // 點擊施放技能
            runner.TapSlot(0);
            runner.StepSim(); // 觸發 SkillCast 事件

            // 驅動 View 更新並消費事件
            pageView.Refresh();

            // 查核 OPT4-2: 角色大招 Cut-in 面板啟動且包含技能名稱
            Assert.IsNotNull(pageView.SkillCutInPanel, "SkillCutInPanel 應被建置");
            Assert.IsTrue(pageView.SkillCutInPanel.activeSelf, "大招施放時 Cut-in 面板應為 active");
            Assert.IsNotNull(pageView.LastSkillCutInText, "LastSkillCutInText 不應為 null");
            StringAssert.Contains("女武神戰歌", pageView.LastSkillCutInText, "Cut-in 文字應包含角色大招名稱 '女武神戰歌'");
            string effect = pageView.SkillCutInPanel.transform.Find("CutInSubtitle").GetComponent<Text>().text;
            StringAssert.Contains("200 傷害", effect);

            // 2. 測試 BaseImmune 主堡免疫視覺提示
            runner.Deploy(1); // 部署遠程狙擊手
            runner.StepSim();
            BattleUnit uSniper = sim.Units.First(u => u.T.Id == "char_sniper");
            uSniper.X = 800 * 1000; // 移動至敵方免疫主堡前開火 (距離 200 單位)

            runner.StepSim(); // 產生 BaseImmune 事件
            pageView.Refresh();

            // 查核 OPT4-2: 主堡免疫警報視覺呈現
            Assert.IsNotNull(pageView.BaseAlertLabel, "BaseAlertLabel 應被建置");
            Assert.IsTrue(pageView.BaseAlertLabel.gameObject.activeSelf, "遭遇免疫時主堡警報橫幅應為 active");
            Assert.IsNotNull(pageView.LastBaseAlertText, "LastBaseAlertText 不應為 null");
            StringAssert.Contains("BASE IMMUNE", pageView.LastBaseAlertText, "警示文字應包含 'BASE IMMUNE'");
        }

        [Test]
        public void OPT4_3_BaseShockwave_TriggersShockwaveAlert()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            setup.Stage.EnemyBaseTraits.Add("shockwave_on_hp_loss");
            setup.Stage.EnemyBaseHp = 1000;

            UnitTemplate siege = new UnitTemplate { Id = "char_siege", Cost = 100, Hp = 2000, Atk = 250, RangeMilli = 100 * 1000 };
            setup.Team.Add(siege);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.Deploy(0);
            runner.StepSim();
            BattleUnit u = sim.Units.First(u => u.T.Id == "char_siege");
            u.X = 950 * 1000;

            // 攻擊主堡扣除 250 HP (> 20% 門檻)，引發 BaseShockwave
            runner.StepSim();
            pageView.Refresh();

            Assert.IsNotNull(pageView.LastBaseAlertText, "LastBaseAlertText 不應為 null");
            StringAssert.Contains("BASE SHOCKWAVE", pageView.LastBaseAlertText, "主堡觸發震波時應顯示 BASE SHOCKWAVE 警示");
            Assert.IsTrue(pageView.BaseAlertLabel.gameObject.activeSelf, "警報橫幅應為 active");
        }

        [Test]
        public void OPT4_4_UnitStatusLabels_DisplaysActiveBuffsAndDebuffs()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            UnitTemplate unit = new UnitTemplate { Id = "char_tank", Cost = 100, Hp = 1000, Atk = 50, RangeMilli = 100 * 1000 };
            setup.Team.Add(unit);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.Deploy(0);
            runner.StepSim();
            pageView.Refresh();

            BattleUnit u = sim.Units.First(u => u.T.Id == "char_tank");
            // 施加狀態
            u.AtkBuffTicks = 30;
            u.SlowTicks = 30;
            u.StunTicks = 15;

            pageView.Refresh();

            // 驗證單位視覺物件存在
            RectTransform unitRt = pageView.GetUnitTransform(u.Uid);
            Assert.IsNotNull(unitRt, "畫面中應存在 BattleUnit 物件");

            // 驗證狀態文字
            string status = pageView.GetUnitStatusText(u.Uid);
            StringAssert.Contains("[ATK↑]", status, "狀態文字應包含 [ATK↑]");
            StringAssert.Contains("[SLOW]", status, "狀態文字應包含 [SLOW]");
            StringAssert.Contains("[STUN]", status, "狀態文字應包含 [STUN]");
        }

        [Test]
        public void OPT4_5_EventQueue_CapAt256_DropsOldestOnOverflow()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            runner.InitializeForTesting(sim, setup);

            // 人工大量灌入事件以測試上限保護
            for (int i = 0; i < 300; i++)
            {
                sim.TickEvents.Add(new BattleEvent { Type = BattleEventType.EnergyUp, Value = i });
                runner.CaptureTickEvents();
                sim.TickEvents.Clear();
            }

            Assert.AreEqual(256, runner.PendingViewEventCount, "事件緩衝佇列應被嚴格限制在最多 256 筆");

            List<BattleEvent> buffer = new List<BattleEvent>();
            runner.ConsumeViewEvents(buffer);
            Assert.AreEqual(256, buffer.Count);
            // 驗證保留的是最新的事件（最舊的已被剔除）
            Assert.AreEqual(299, buffer[buffer.Count - 1].Value, "最後一筆事件應為第 299 號最新事件");
            Assert.AreEqual(44, buffer[0].Value, "第一筆事件應為第 44 號事件 (300 - 256 = 44)");
        }

        [Test]
        public void M2_1_3_VictoryWithUnlockedNextStage_ShowsNextStageButton_AndDefeatHidesIt()
        {
            MasterDatabase master = Game.Core.MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var player = Game.Core.GameCore.NewPlayer(master, clock);
            var rating = new RatingPolicy(Rating.G, Rating.G);
            var core = new Game.Core.GameCore(master, player, new SplitMix64Random(99UL), clock, rating);
            string tempDir = System.IO.Path.Combine(Application.temporaryCachePath, "test_m2_1_3_" + Guid.NewGuid().ToString("N"));
            var store = new Game.Core.Persistence.FileSaveStore(tempDir);
            GameServices.Install(core, store, new AssetService(rating), rating, new Game.Core.Platform.NullPlatformService(), null);

            try
            {
                GameObject runnerGo = Track(new GameObject("TestBattleRunner_M2_1_3"));
                BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
                BattlePageView pageView = runnerGo.GetComponent<BattlePageView>() ?? runnerGo.AddComponent<BattlePageView>();
                pageView.InitializeForTesting(runner);

                // 1. 啟動 st_1_01 並模擬戰敗 (陽性對照：戰敗時 NextStageButton 必須隱藏)
                Assert.IsTrue(runner.StartBattle("st_1_01"));
                // 直接將我方主堡血量扣至 0 使其戰敗
                var loseSetup = CreateTestSetup(length: 500);
                loseSetup.Stage.Id = "st_1_01";
                loseSetup.Stage.AllyBaseHp = 10;
                loseSetup.EnemyTemplates["en_killer"] = new UnitTemplate { Id = "en_killer", Hp = 500, Atk = 50, RangeMilli = 600 * 1000, AttackIntervalTicks = 1 };
                loseSetup.Stage.Waves.Add(new WaveDef { Enemy = "en_killer", AtSec = 0, Count = 1 });
                var loseSim = new BattleSimulator(loseSetup);
                runner.InitializeForTesting(loseSim, loseSetup);
                while (loseSim.Outcome == BattleOutcome.Ongoing)
                {
                    runner.StepSim();
                }
                Assert.AreEqual(BattleOutcome.Lose, loseSim.Outcome);
                runner.Submit();
                pageView.SetNextStageIdForTesting("st_1_02");
                pageView.Refresh();

                Assert.IsNotNull(pageView.NextStageButton);
                Assert.IsFalse(pageView.NextStageButton.gameObject.activeSelf, "戰敗時 NextStageButton 必須隱藏 (陽性對照)");

                // 2. 模擬勝利且下一關 st_1_02 已解鎖：NextStageButton 應顯示並可點擊進入 st_1_02
                core.Player.Stages["st_1_02"] = new Game.Domain.Player.StageProgress { Unlocked = true, Stars = 0 };
                pageView.SetNextStageIdForTesting(null); // 改由 GameServices.Core 動態解析

                var winSetup = CreateTestSetup(length: 500);
                winSetup.Stage.Id = "st_1_01";
                winSetup.Stage.EnemyBaseHp = 50;
                winSetup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 0, Hp = 500, Atk = 100, RangeMilli = 600 * 1000, AttackIntervalTicks = 1 });
                var winSim = new BattleSimulator(winSetup);
                runner.InitializeForTesting(winSim, winSetup);
                runner.Deploy(0);
                while (winSim.Outcome == BattleOutcome.Ongoing)
                {
                    runner.StepSim();
                }
                Assert.AreEqual(BattleOutcome.Win, winSim.Outcome);
                runner.Submit();
                pageView.Refresh();
                Assert.IsFalse(runner.LastReward.Ok, "Positive control: the simulated team is not owned.");
                Assert.IsFalse(pageView.NextStageButton.gameObject.activeSelf, "Rejected wins cannot offer the next stage.");

                var stage = master.Stages["st_1_01"];
                stage.Waves.Clear();
                stage.EnemyBaseHp = 50;
                stage.Length = 900;
                master.Characters[player.Team[0]].Battle.Cost = 0;
                Assert.IsTrue(runner.StartBattle(stage.Id, 101UL));
                runner.Deploy(0);
                while (runner.IsRunning) runner.StepSim();
                runner.Submit();
                pageView.Refresh();
                Assert.IsTrue(runner.LastReward.Ok);
                Assert.AreEqual(BattleOutcome.Win, runner.LastReward.Value.Result.Outcome);

                Assert.IsTrue(pageView.NextStageButton.gameObject.activeSelf, "勝利且下一關已解鎖時 NextStageButton 應顯示");
                Assert.IsTrue(pageView.NextStageButton.interactable);

                // 點擊「下一關」按鈕，應直接啟動 st_1_02 戰鬥
                pageView.OnClickNextStage();
                Assert.AreEqual("st_1_02", runner.StageId, "點擊 NextStageButton 後應自動啟動下一關 st_1_02");
                Assert.IsTrue(runner.IsRunning, "新關卡應處於進行中狀態");
            }
            finally
            {
                GameServices.Clear();
                if (System.IO.Directory.Exists(tempDir))
                {
                    try { System.IO.Directory.Delete(tempDir, true); } catch { }
                }
            }
        }

        [Test]
        public void BattleUnit_LoadsSpriteFromStreamingAssets_AndConfiguresVisualNode()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            UnitTemplate unit = new UnitTemplate { Id = "char01_claire", Cost = 100, Hp = 1000, Atk = 50, RangeMilli = 100 * 1000 };
            setup.Team.Add(unit);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.Deploy(0);
            runner.StepSim();
            pageView.Refresh();

            BattleUnit u = sim.Units.First(u => u.T.Id == "char01_claire");
            RectTransform unitRt = pageView.GetUnitTransform(u.Uid);
            Assert.IsNotNull(unitRt, "BattleUnit_Uid transform should exist");

            Transform visual = unitRt.Find("Visual");
            Assert.IsNotNull(visual, "BattleUnit should have Visual child when sprite exists");
            Image vImg = visual.GetComponent<Image>();
            Assert.IsNotNull(vImg, "Visual should have Image component");
            Assert.IsNotNull(vImg.sprite, "Visual Image should have loaded Sprite");
            Assert.AreEqual(Vector3.one, visual.localScale, "Ally should face right (localScale.x = 1)");

            // Non-healer should not have HealAura
            Transform aura = unitRt.Find("HealAura");
            Assert.IsNull(aura, "Non-healer unit (Claire) should NOT have HealAura at feet");
            Image rootImg = unitRt.GetComponent<Image>();
            Assert.AreEqual(Color.clear, rootImg.color, "Root image should be clear (no faction aura)");
        }

        [Test]
        public void BattleUnit_ElysiaChangesFromIdleToRunFrames()
        {
            var setup = CreateTestSetup();
            setup.DeployTeamAtStart = true;
            setup.Team.Add(new UnitTemplate { Id = "char04_elysia", Hp = 400, SpeedMilliPerTick = 400 });
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_Atlas"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.GetComponent<BattlePageView>() ?? go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            page.Refresh();
            var visual = page.GetUnitTransform(sim.Units[0].Uid).Find("Visual").GetComponent<Image>();
            Sprite idle = visual.sprite;
            runner.StepSim();
            page.Refresh();
            Assert.Greater(sim.Units[0].X, 0L);
            Assert.AreNotSame(idle, visual.sprite, "Walking must use a different authored drawing.");
            StringAssert.Contains(".run.", visual.sprite.name);
        }

        [Test]
        public void BattleUnit_EqualSpeedAlliesBeginForwardMovementOnTheSameRunPose()
        {
            var setup = CreateTestSetup();
            setup.DeployTeamAtStart = true;
            setup.Team.Add(new UnitTemplate { Id = "char02_luna", Hp = 400, SpeedMilliPerTick = 400 });
            setup.Team.Add(new UnitTemplate { Id = "char04_elysia", Hp = 400, SpeedMilliPerTick = 400 });
            setup.Team.Add(new UnitTemplate { Id = "char06_seraphina", Hp = 400, SpeedMilliPerTick = 400 });
            setup.Team.Add(new UnitTemplate { Id = "char08_yuki", Hp = 400, SpeedMilliPerTick = 400 });

            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_CoordinatedStride"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.GetComponent<BattlePageView>() ?? go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);

            runner.StepSim();
            page.Refresh();

            Assert.AreEqual(4, sim.Units.Count);
            foreach (BattleUnit unit in sim.Units)
            {
                Assert.Greater(unit.X, 0L, "Positive control: every equal-speed ally advanced.");
                Image visual = page.GetUnitTransform(unit.Uid).Find("Visual").GetComponent<Image>();
                StringAssert.EndsWith(".run.0", visual.sprite.name,
                    "Equal-speed allies should begin the first movement tick on the same authored run pose.");
            }
        }

        [Test]
        public void BattleUnit_KeepsRunPoseDuringLocomotionFadeAfterMovementStops()
        {
            var setup = CreateTestSetup();
            setup.DeployTeamAtStart = true;
            setup.Team.Add(new UnitTemplate { Id = "char04_elysia", Hp = 400, SpeedMilliPerTick = 400 });

            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_LocomotionFade"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            page.Refresh();

            BattleUnit unit = sim.Units.Single();
            Image visual = page.GetUnitTransform(unit.Uid).Find("Visual").GetComponent<Image>();
            StringAssert.Contains(".idle.", visual.sprite.name);

            var fieldFlags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var unitViewsField = typeof(BattlePageView).GetField("_unitViews", fieldFlags);
            var unitViews = (System.Collections.IDictionary)unitViewsField.GetValue(page);
            object holder = unitViews[unit.Uid];
            var locomotionField = holder.GetType().GetField("LocomotionBlend");
            locomotionField.SetValue(holder, 0.05f);

            long stoppedPosition = unit.X;
            page.Refresh();

            Assert.AreEqual(stoppedPosition, unit.X, "The unit remains stationary during the residual locomotion fade.");
            StringAssert.Contains(".run.", visual.sprite.name,
                "A small residual locomotion blend should keep the run pose visible while the stop transition settles.");
        }

        [Test]
        public void BattleSkill_AttackBuffShowsAtEachAffectedUnitWithoutCoveringTheBoard()
        {
            var setup = CreateTestSetup();
            setup.DeployTeamAtStart = true;
            var skill = new CharacterSkillDef { Id = "sk_buff", EffectType = "buff_atk", Value = 60 };
            setup.Team.Add(new UnitTemplate { Id = "char05_rin", Hp = 500, Skill = skill, SkillChargeTicks = 1 });
            setup.Team.Add(new UnitTemplate { Id = "char04_elysia", Hp = 500 });
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_SkillImpact"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.GetComponent<BattlePageView>() ?? go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            runner.StepSim();
            page.Refresh();
            Assert.IsTrue(sim.IsSkillReady(0));
            runner.TapSlot(0);
            runner.StepSim();
            page.Refresh();

            Assert.IsTrue(sim.Units.All(unit => unit.AtkBuffPct == 60), "Positive control: the simulation buffed both units.");
            var rings = go.GetComponentsInChildren<Image>()
                .Where(image => image.sprite != null && image.sprite.name == "SkillImpactRing").ToArray();
            Assert.AreEqual(2, rings.Length);
            RectTransform attachedRing = rings[0].rectTransform;
            float initialX = attachedRing.anchorMin.x;
            sim.Units[0].X += 50000;
            page.Refresh();
            Assert.Greater(attachedRing.anchorMin.x, initialX, "The skill ring stays on the moving affected unit.");
            var banner = page.SkillCutInPanel.GetComponent<RectTransform>();
            Assert.Less(banner.anchorMax.x - banner.anchorMin.x, 0.5f);
        }

        [Test]
        public void BattleUnit_Healer_ConfiguresHealAuraAtFeet()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            var healSkill = new CharacterSkillDef { Id = "skill_holy_blessing", EffectType = "heal", Value = 450 };
            UnitTemplate healerUnit = new UnitTemplate { Id = "char04_elysia", Cost = 100, Hp = 600, Atk = 60, Skill = healSkill };
            setup.Team.Add(healerUnit);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner_Healer"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.Deploy(0);
            runner.StepSim();
            pageView.Refresh();

            BattleUnit u = sim.Units.First(u => u.T.Id == "char04_elysia");
            RectTransform unitRt = pageView.GetUnitTransform(u.Uid);
            Assert.IsNotNull(unitRt, "BattleUnit_Uid transform should exist");

            Transform aura = unitRt.Find("HealAura");
            Assert.IsNotNull(aura, "Healer unit (Elysia) MUST have HealAura at feet");
            RectTransform auraRt = aura.GetComponent<RectTransform>();
            Assert.AreEqual(new Vector2(0.5f, 0f), auraRt.anchorMin, "HealAura anchorMin should be at feet (0.5, 0)");
            Assert.AreEqual(new Vector2(0.5f, 0f), auraRt.anchorMax, "HealAura anchorMax should be at feet (0.5, 0)");
            Image auraImg = aura.GetComponent<Image>();
            Assert.IsNotNull(auraImg, "HealAura should have Image component");
            Assert.AreEqual(0, aura.GetSiblingIndex(), "HealAura should be first sibling behind sprite");

            // Check dynamic aura scaling with range
            Assert.IsTrue(auraRt.sizeDelta.x >= 84f, "HealAura width should be configured smoothly");
        }

        [Test]
        public void BattleUnit_HealEvent_HighlightsUnitHpGreen()
        {
            BattleSetup setup = CreateTestSetup(length: 1500);
            UnitTemplate tank = new UnitTemplate { Id = "char05_rin", Cost = 50, Hp = 1000, Atk = 10, SpeedMilliPerTick = 0 };
            var healSkill = new CharacterSkillDef { Id = "sk_heal", EffectType = "heal", Value = 450 };
            UnitTemplate healer = new UnitTemplate { Id = "char04_elysia", Cost = 100, Hp = 600, Atk = 60, RangeMilli = 150 * 1000, AttackIntervalTicks = 2, SpeedMilliPerTick = 0, Skill = healSkill };
            setup.Team.Add(tank);
            setup.Team.Add(healer);

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner_HealFeedback"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.Deploy(0);
            runner.StepSim();
            runner.Deploy(1);
            runner.StepSim();

            BattleUnit tankUnit = sim.Units.First(u => u.T.Id == "char05_rin");
            tankUnit.Hp = 500;
            pageView.Refresh();

            // Advance 1 step so healer aura triggers (AttackIntervalTicks = 2)
            runner.StepSim();
            pageView.Refresh();

            Assert.AreEqual(560, tankUnit.Hp, "Tank should be healed by 60 HP from Elysia aura");
            RectTransform tankRt = pageView.GetUnitTransform(tankUnit.Uid);
            Text hpText = tankRt.Find("Hp").GetComponent<Text>();
            Assert.AreEqual(new Color(0.35f, 1f, 0.55f), hpText.color, "Healed unit HP label should flash bright healing green");
        }

        [Test]
        public void BattlePage_LoadsAllyAndEnemyBaseSprites_AndDisplaysUpgradedLevel()
        {
            BattleSetup setup = CreateTestSetup(length: 1000);
            setup.AllyBaseLevel = 5;
            setup.AllyBaseHpOverride = 30000;

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner_Bases"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);
            pageView.Refresh();

            Transform board = runnerGo.transform.Find("BattlePageCanvas/Board");
            Assert.IsNotNull(board, "Board should exist");

            Transform allyBase = board.Find("AllyBaseVisual");
            Assert.IsNotNull(allyBase, "AllyBaseVisual should exist on Board");
            Image allyImg = allyBase.GetComponent<Image>();
            Assert.IsNotNull(allyImg.sprite, "AllyBaseVisual should load ally_base.png sprite");

            Transform enemyBase = board.Find("EnemyBaseVisual");
            Assert.IsNotNull(enemyBase, "EnemyBaseVisual should exist on Board");
            Image enemyImg = enemyBase.GetComponent<Image>();
            Assert.IsNotNull(enemyImg.sprite, "EnemyBaseVisual should load enemy_base.png sprite");

            Text baseLvlText = allyBase.GetComponentInChildren<Text>();
            Assert.IsNotNull(baseLvlText);
            Assert.AreEqual("我方主堡 Lv.5", baseLvlText.text, "Should display upgraded Ally Base Level on battlefield");

            // 模擬敵方攻擊主堡，驗證主堡受擊閃爍視覺回饋
            sim.TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseHit, Side = Side.Enemy, Value = 100 });
            runner.CaptureTickEvents();
            sim.TickEvents.Clear();
            pageView.Refresh();
            Assert.AreEqual(new Color(1f, 0.45f, 0.45f, 1f), allyImg.color, "Ally Base should flash red on BaseHit event");
        }

        [Test]
        public void BattleUnit_LoadsAllEnemySprites_FacesLeft_AndScalesBossVsSmallMonsters()
        {
            string[] allEnemies = new[]
            {
                "en_slime", "en_bat", "en_harpy", "en_mage_skeleton",
                "en_wraith_assassin", "en_golem", "en_golem_colossus",
                "en_goblin_raider", "en_goblin_shaman",
                "en_dark_elf_blade", "en_dark_elf_archer"
            };

            foreach (string eid in allEnemies)
            {
                Sprite sp = BattlePageView.TryLoadBattleUnitSprite(eid);
                Assert.IsNotNull(sp, $"Enemy sprite {eid}.png should load from StreamingAssets/Battle/Units");
            }

            BattleSetup setup = CreateTestSetup(length: 1500);
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_dark_elf_blade", AtSec = 0, Count = 1 });
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_golem_colossus", AtSec = 0, Count = 1 });
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_slime", AtSec = 0, Count = 1 });
            setup.EnemyTemplates["en_dark_elf_blade"] = new UnitTemplate { Id = "en_dark_elf_blade", Type = "normal", Hp = 520, Atk = 55 };
            setup.EnemyTemplates["en_golem_colossus"] = new UnitTemplate { Id = "en_golem_colossus", Type = "armored", Hp = 7500, Atk = 280 };
            setup.EnemyTemplates["en_slime"] = new UnitTemplate { Id = "en_slime", Type = "normal", Hp = 300, Atk = 20 };

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner_Enemies"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.StepSim();
            pageView.Refresh();

            var deUnit = sim.Units.First(u => u.T.Id == "en_dark_elf_blade");
            var bossUnit = sim.Units.First(u => u.T.Id == "en_golem_colossus");
            var slimeUnit = sim.Units.First(u => u.T.Id == "en_slime");

            RectTransform deRt = pageView.GetUnitTransform(deUnit.Uid);
            RectTransform bossRt = pageView.GetUnitTransform(bossUnit.Uid);
            RectTransform slimeRt = pageView.GetUnitTransform(slimeUnit.Uid);

            Assert.AreEqual(new Vector2(96, 110), deRt.sizeDelta, "Dark Elf should use standard chibi dimensions");
            Assert.AreEqual(new Vector2(142, 162), bossRt.sizeDelta, "Armored Boss should use larger overlord scale");
            Assert.AreEqual(new Vector2(74, 84), slimeRt.sizeDelta, "Slime should use compact monster scale");

            Transform deVisual = deRt.Find("Visual");
            Assert.IsNotNull(deVisual);
            Assert.AreEqual(new Vector3(-1f, 1f, 1f), deVisual.localScale, "Enemy sprite must flip left (scale.x = -1)");
        }

        [Test]
        public void BattlePageView_UnitViewHolder_TracksStatusTransitions_AndScaleCategoryFromData()
        {
            // 使用有實際 Sprite 且特意設定不同 Type / 非預設 Id，驗證 ScaleCategory 直接驅動尺寸而非硬編碼 Id/Type
            BattleSetup setup = CreateTestSetup(length: 1500);
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_golem", AtSec = 0, Count = 1 });
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_goblin_raider", AtSec = 0, Count = 1 });
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_dark_elf_blade", AtSec = 0, Count = 1 });
            setup.EnemyTemplates["en_golem"] = new UnitTemplate { Id = "en_golem", Type = "normal", ScaleCategory = "boss", Hp = 1200, Atk = 50 };
            setup.EnemyTemplates["en_goblin_raider"] = new UnitTemplate { Id = "en_goblin_raider", Type = "normal", ScaleCategory = "small", Hp = 120, Atk = 10 };
            setup.EnemyTemplates["en_dark_elf_blade"] = new UnitTemplate { Id = "en_dark_elf_blade", Type = "armored", ScaleCategory = "normal", Hp = 500, Atk = 30 };

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattleRunner_ScaleAndHolder"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);

            runner.StepSim();
            pageView.Refresh();

            var bossUnit = sim.Units.First(u => u.T.Id == "en_golem");
            var tinyUnit = sim.Units.First(u => u.T.Id == "en_goblin_raider");
            var armoredNormalUnit = sim.Units.First(u => u.T.Id == "en_dark_elf_blade");
            RectTransform bossRt = pageView.GetUnitTransform(bossUnit.Uid);
            RectTransform tinyRt = pageView.GetUnitTransform(tinyUnit.Uid);
            RectTransform armoredNormalRt = pageView.GetUnitTransform(armoredNormalUnit.Uid);

            Assert.AreEqual(new Vector2(142, 162), bossRt.sizeDelta, "ScaleCategory=boss 應資料驅動放大尺寸（不依賴 Type==armored）");
            Assert.AreEqual(new Vector2(74, 84), tinyRt.sizeDelta, "ScaleCategory=small 應資料驅動縮小尺寸（不依賴 Id==en_slime）");
            Assert.AreEqual(new Vector2(96, 110), armoredNormalRt.sizeDelta, "顯式 ScaleCategory=normal 即使 Type==armored 也應使用標準尺寸");

            // 狀態遮罩變更：新增後再清空，確認 UnitViewHolder 正確同步並不重複建置物件
            bossUnit.AtkBuffTicks = 10;
            bossUnit.StunTicks = 10;
            bossUnit.Hp = 999;
            pageView.Refresh();
            Assert.AreSame(bossRt, pageView.GetUnitTransform(bossUnit.Uid), "重繪應重用同一個 RectTransform");
            Assert.AreEqual("[ATK↑][STUN]", pageView.GetUnitStatusText(bossUnit.Uid));
            Assert.AreEqual("999", bossRt.Find("Hp").GetComponent<Text>().text);

            bossUnit.AtkBuffTicks = 0;
            bossUnit.StunTicks = 0;
            pageView.Refresh();
            Assert.AreEqual(string.Empty, pageView.GetUnitStatusText(bossUnit.Uid), "狀態歸零後標籤應清空");
        }

        private sealed class RecordingBattleAudioDriver : IAudioDriver
        {
            public readonly List<string> Keys = new List<string>();
            public int VoiceStops;
            public void PlayBgm(string key, float volume, bool loop) { Keys.Add("bgm:" + key); }
            public void StopBgm() { }
            public void SetBgmVolume(float volume) { }
            public void PlaySe(string key, float volume) { Keys.Add("se:" + key); }
            public void PlayVoice(string key, float volume) { Keys.Add("voice:" + key); }
            public void StopVoice() { VoiceStops++; }
        }

        private static LocalizationService LoadPackagedLocalization(string initialLocale = "zh-TW")
        {
            var loc = new LocalizationService(initialLocale);
            loc.LoadFromDirectory(System.IO.Path.Combine(TestPaths.RepoRootDir(), "client/Assets/StreamingAssets/Loc"));
            return loc;
        }

        [Test]
        public void BattleSkills_AutoToggleCastsReadySkillOnlyWhenEnabledAndRunning()
        {
            var setup = CreateTestSetup();
            setup.DeployTeamAtStart = true;
            setup.Team.Add(new UnitTemplate
            {
                Id = "char04_elysia", Hp = 500, SkillChargeTicks = 2,
                Skill = new CharacterSkillDef { Id = "test_heal", EffectType = "heal", Value = 90 }
            });
            var sim = new BattleSimulator(setup);
            var go = Track(new GameObject("TestBattle_AutoSkill"));
            var runner = go.AddComponent<BattleRunner>();
            var page = go.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            page.InitializeForTesting(runner);
            page.SetLocalizationService(LoadPackagedLocalization());
            for (int i = 0; i < 3; i++) runner.StepSim();
            page.Refresh();
            Assert.IsTrue(sim.IsSkillReady(0));
            Assert.IsFalse(sim.Recorded.Any(c => c.Type == CommandType.CastSkill));

            var button = go.transform.Find("BattlePageCanvas/AutoSkillBtn")?.GetComponent<Button>();
            Assert.IsNotNull(button);
            StringAssert.Contains("關", button.GetComponentInChildren<Text>().text);
            button.onClick.Invoke();
            StringAssert.Contains("開", button.GetComponentInChildren<Text>().text);

            runner.Paused = true;
            runner.AdvanceSimulation(1f);
            Assert.IsTrue(sim.IsSkillReady(0));
            Assert.IsFalse(sim.Recorded.Any(c => c.Type == CommandType.CastSkill));

            runner.Paused = false;
            var ally = sim.Units.Single(u => u.Side == Side.Ally);
            ally.Hp = 300;
            runner.StepSim();
            Assert.AreEqual(390, ally.Hp, "Positive control: the skill actually healed its target.");
            Assert.AreEqual(1, sim.Recorded.Count(c => c.Type == CommandType.CastSkill && c.Slot == 0));
            page.Refresh();
            StringAssert.Contains("90", page.SkillCutInPanel.transform.Find("CutInSubtitle").GetComponent<Text>().text);

            button.onClick.Invoke();
            for (int i = 0; i < 3; i++) runner.StepSim();
            Assert.IsTrue(sim.IsSkillReady(0));
            Assert.AreEqual(1, sim.Recorded.Count(c => c.Type == CommandType.CastSkill));
        }

        [Test]
        public void BattlePage_TopBarTraits_HpPercentages_ScrollBoard_AndUnitHpBar_UpdateCorrectly()
        {
            var loc = LoadPackagedLocalization("zh-TW");
            BattleSetup setup = CreateTestSetup(length: 2000);
            setup.Stage.EnemyBaseTraits.Add("immune_ranged");
            setup.Stage.EnemyBaseTraits.Add("immune_single");
            setup.Stage.EnemyBaseTraits.Add("shockwave_on_hp_loss");
            setup.Stage.AllyBaseHp = 1000;
            setup.Stage.EnemyBaseHp = 2000;
            setup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 100, CooldownTicks = 30, Hp = 1000, Atk = 500, RangeMilli = 100 * 1000 });

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattle_TopAndBoard"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);
            pageView.SetLocalizationService(loc);

            runner.Deploy(0);
            runner.StepSim();
            pageView.Refresh();

            Assert.IsTrue(pageView.HasEnemyTraitsBadge);
            StringAssert.Contains("遠程免疫", pageView.EnemyTraitsDisplayText);
            StringAssert.Contains("單體免疫", pageView.EnemyTraitsDisplayText);
            StringAssert.Contains("損血震波反擊", pageView.EnemyTraitsDisplayText);
            Assert.AreEqual("100%", pageView.GetAllyHpPercentText());
            Assert.AreEqual("100%", pageView.GetEnemyHpPercentText());

            // 單位血條與戰場橫向捲動
            BattleUnit u = sim.Units.First(x => x.Side == Side.Ally);
            u.Hp = 500;
            u.X = 1000 * 1000;
            pageView.Refresh();

            RectTransform unitRt = pageView.GetUnitTransform(u.Uid);
            Transform hpBarFill = unitRt.Find("HpBar/Fill");
            Assert.IsNotNull(hpBarFill, "每個單位應建置獨立血條 Fill");
            Assert.AreEqual(0.5f, hpBarFill.GetComponent<RectTransform>().anchorMax.x, 0.01f);

            float xBeforeScroll = unitRt.anchorMin.x;
            pageView.SetBoardView(2.0f, 0.0f);
            pageView.Refresh();
            float xZoomedLeft = unitRt.anchorMin.x;
            pageView.ScrollBoardBy(0.5f);
            pageView.Refresh();
            float xScrolledRight = unitRt.anchorMin.x;
            Assert.Less(xScrolledRight, xZoomedLeft, "向右捲動戰場視角時，單位錨點應往左平移");
            Assert.AreNotEqual(xBeforeScroll, xScrolledRight);
        }

        [Test]
        public void BattlePage_SlotsCooldownSkillChargeEnergyUpgrade_AndKeyboardShortcuts_Work()
        {
            var loc = LoadPackagedLocalization("zh-TW");
            BattleSetup setup = CreateTestSetup(length: 1000);
            var skill = new CharacterSkillDef { Id = "skill_valkyrie_warhorn", Name = "女武神戰歌", ChargeSec = 0.5, EffectType = "buff_atk", Value = 50 };
            setup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 100, CooldownTicks = 30, Hp = 500, Atk = 50, Skill = skill, SkillChargeTicks = 15 });
            setup.Rules.StartEnergy = 600;
            // Rules StartEnergy=600, EnergyUpgradeCost=500 -> 足夠升級且升級後仍剩 100 立即出兵
            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattle_SlotsAndKeys"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);
            pageView.SetLocalizationService(loc);
            pageView.Refresh();

            StringAssert.Contains("⚡100", pageView.GetSlotCostText(0));
            Assert.IsTrue(pageView.UpgradeButton.interactable, "初始能量 500 應可支付 500 升級");
            StringAssert.Contains("Lv.1 ↑ 500", pageView.GetUpgradeButtonText());

            // 鍵盤 E 升級能量，之後能量歸 0 且滿級按鈕禁用
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.E));
            runner.StepSim();
            pageView.Refresh();
            Assert.AreEqual(1, sim.EnergyLevel);
            Assert.IsFalse(pageView.UpgradeButton.interactable, "滿級或能量不足時升級按鈕必須禁用");
            StringAssert.Contains("已滿級", pageView.GetUpgradeButtonText());

            // 鍵盤 1 出兵後，存活角色顯示技能狀態，冷卻繼續推進。
            for (int guard = 0; guard < 1000 && sim.EnergyMilli < 100 * 1000; guard++) runner.StepSim();
            Assert.GreaterOrEqual(sim.EnergyMilli, 100 * 1000, "能量應能自然回復至足夠出兵");
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Alpha1));
            runner.StepSim();
            pageView.Refresh();
            Assert.AreEqual(1, sim.Deploys);
            Assert.Greater(sim.CooldownOf(0), 0);
            Assert.AreEqual(0f, pageView.GetSlotCooldownRatio(0));
            StringAssert.Contains("技能", pageView.GetSlotText(0));

            // 推進至大招就緒，檢查充能條與 [💥大招就緒] 顯示並以鍵盤 1 One-Tap 放招
            for (int i = 0; i < 20; i++) runner.StepSim();
            pageView.Refresh();
            Assert.AreEqual(1f, pageView.GetSlotSkillChargeRatio(0), 0.01f);
            StringAssert.Contains("💥", pageView.GetSlotText(0));
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Alpha1));
            runner.StepSim();
            pageView.Refresh();
            Assert.AreEqual(0f, pageView.GetSlotSkillChargeRatio(0), 0.08f, "One-Tap 放招後充能條應歸零並重新起算");

            // 鍵盤 Space 暫停/繼續、Tab 切換倍速 (1x -> 2x -> 4x -> 1x)、Esc 首次暫停再按撤退
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Tab));
            Assert.AreEqual(2f, runner.Speed);
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Tab));
            Assert.AreEqual(4f, runner.Speed);
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Tab));
            Assert.AreEqual(1f, runner.Speed);

            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Space));
            pageView.Refresh();
            Assert.IsTrue(runner.Paused);
            Assert.IsTrue(pageView.IsPausedBannerVisible);

            // 已暫停時再按 Esc 應撤退中止戰鬥
            Assert.IsTrue(pageView.HandleKeyCode(KeyCode.Escape));
            Assert.IsNull(runner.Sim, "暫停時再按 Esc 應撤退並清空模擬");
        }

        [Test]
        public void BattlePage_CutIn_RespectsRatingPolicyAndDynamicDowngrade_AndTriggersAudio()
        {
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var player = GameCore.NewPlayer(master, clock);
            var rating = new RatingPolicy(Rating.R18, Rating.R18);
            var core = new GameCore(master, player, new SplitMix64Random(77UL), clock, rating);

            string r18StageId = "ps_char18_r18_test";
            string r18ArtKey = "char/char18_sakura_miko/portrait/" + r18StageId + "/bust";
            // 將櫻的所有預設階段改為 R18 測試階段，驗證 G 級降級後 Art=null 不繞回 StreamingAssets
            master.Characters["char18_sakura_miko"].PortraitStages.Clear();
            master.Characters["char18_sakura_miko"].PortraitStages.Add(r18StageId);
            master.PortraitStages.Clear();
            master.PortraitStages[r18StageId] = new PortraitStageDef
            {
                Id = r18StageId,
                Character = "char18_sakura_miko",
                Order = 1,
                Rating = Rating.R18,
                Art = new PortraitArt { Bust = r18ArtKey, Stand = r18ArtKey }
            };
            player.Characters["char18_sakura_miko"] = new Game.Domain.Player.CharacterState
            {
                CurrentRarity = "SSR",
                Level = 1,
                Awaken = 1,
                PortraitStage = r18StageId,
                UnlockedPortraitStages = new HashSet<string> { r18StageId }
            };

            var catalog = new AssetCatalog();
            catalog.LoadFromCsv($"key,source,rating,status,note\n{r18ArtKey},isolated/r18.png,R18,draft,\n");
            var assets = new AssetService(rating, catalog);
            var audioDriver = new RecordingBattleAudioDriver();
            var audio = new AudioService(audioDriver);
            GameServices.Install(core, null, assets, rating, new NullPlatformService(), null, audio: audio);

            try
            {
                var setup = CreateTestSetup(length: 1000);
                var sk = new CharacterSkillDef { Id = "skill_crimson_purgatory", Name = "紅蓮滅世祓除", ChargeSec = 0.2, EffectType = "burn", Value = 100 };
                setup.Team.Add(new UnitTemplate { Id = "char18_sakura_miko", Cost = 50, CooldownTicks = 5, Hp = 500, Atk = 50, Skill = sk, SkillChargeTicks = 6 });

                var sim = new BattleSimulator(setup);
                GameObject runnerGo = Track(new GameObject("TestBattle_CutInRating"));
                BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
                BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
                runner.InitializeForTesting(sim, setup);
                pageView.InitializeForTesting(runner);
                pageView.Refresh();

                // 驗證開戰語音與音效
                CollectionAssert.Contains(audioDriver.Keys, "voice:char18_sakura_miko/battle_start");
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_start");

                // 1. Deploy Cut-in
                runner.Deploy(0);
                runner.StepSim();
                pageView.Refresh();
                Assert.IsTrue(pageView.SkillCutInPanel.activeSelf, "出擊時應觸發 Cut-in 面板");
                StringAssert.Contains("char18_sakura_miko", pageView.LastDeployCutInText);
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_deploy");

                // 2. SkillCast Cut-in（R18 允許下，ArtKey 為 R18 鍵且載入合法圖片或 Placeholder）
                for (int i = 0; i < 6; i++) runner.StepSim();
                runner.TapSlot(0);
                runner.StepSim();
                pageView.Refresh();
                Assert.AreEqual(r18ArtKey, pageView.LastSkillCutInArtKey);
                Assert.IsNotNull(pageView.SkillCutInPortraitImage.sprite);
                CollectionAssert.Contains(audioDriver.Keys, "voice:char18_sakura_miko/battle_skill");
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_skill");

                // 3. 動態降級為 G：Cut-in 必須即時重繪清為 Placeholder，不繞回 StreamingAssets/Portraits/char18_sakura_miko.png
                core.SetRatingOptIn(Rating.G);
                Assert.AreSame(assets.Placeholder, pageView.SkillCutInPortraitImage.sprite);
                Assert.IsNull(pageView.LastSkillCutInArtKey);
            }
            finally
            {
                GameServices.Clear();
            }
        }

        [Test]
        public void BattlePage_LocalizationSwitching_UpdatesAllLabelsImmediately_AndRetreatCleansUp()
        {
            var loc = LoadPackagedLocalization("zh-TW");
            BattleSetup setup = CreateTestSetup(length: 1000);
            setup.Stage.Id = "st_1_01";
            setup.Stage.EnemyBaseTraits.Add("immune_ranged");
            setup.Team.Add(new UnitTemplate { Id = "char01_claire", Cost = 100, CooldownTicks = 10, Hp = 500, Atk = 50 });

            var sim = new BattleSimulator(setup);
            GameObject runnerGo = Track(new GameObject("TestBattle_Localization"));
            BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
            BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
            runner.InitializeForTesting(sim, setup);
            pageView.InitializeForTesting(runner);
            pageView.SetLocalizationService(loc);
            pageView.Refresh();

            StringAssert.Contains("作戰：", pageView.GetTitleText());
            StringAssert.Contains("遠程免疫", pageView.EnemyTraitsDisplayText);

            loc.SetLocale("en");
            StringAssert.Contains("Operation:", pageView.GetTitleText());
            StringAssert.Contains("Ranged Immune", pageView.EnemyTraitsDisplayText);
            StringAssert.Contains("Energy Lv.1", pageView.GetUpgradeButtonText());

            loc.SetLocale("ja");
            StringAssert.Contains("作戦：", pageView.GetTitleText());
            StringAssert.Contains("遠距離無効", pageView.EnemyTraitsDisplayText);

            loc.SetLocale("zh-CN");
            StringAssert.Contains("作战：", pageView.GetTitleText());
            StringAssert.Contains("远程免疫", pageView.EnemyTraitsDisplayText);

            pageView.Retreat();
            Assert.IsNull(runner.Sim);
            Assert.IsFalse(pageView.IsResultPanelOpen);
        }

        [Test]
        public void BattlePage_ResultOverlay_ShowsStars_TriggersWinLoseAudio_AndSupportsReplayAndLobby()
        {
            MasterDatabase master = MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
            var clock = new SystemClock();
            var player = GameCore.NewPlayer(master, clock);
            player.Characters["char18_sakura_miko"] = new Game.Domain.Player.CharacterState
            {
                CurrentRarity = "SSR",
                Level = 1,
                Awaken = 1,
                UnlockedPortraitStages = new HashSet<string> { "ps_char18_s1" },
                PortraitStage = "ps_char18_s1"
            };
            var rating = new RatingPolicy(Rating.G, Rating.G);
            var core = new GameCore(master, player, new SplitMix64Random(101UL), clock, rating);
            var loc = LoadPackagedLocalization("zh-TW");
            var audioDriver = new RecordingBattleAudioDriver();
            var audio = new AudioService(audioDriver);
            GameServices.Install(core, null, new AssetService(rating), rating, new NullPlatformService(), null, audio: audio, localization: loc);

            try
            {
                GameObject runnerGo = Track(new GameObject("TestBattle_Result"));
                BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
                BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
                pageView.InitializeForTesting(runner);
                pageView.SetLocalizationService(loc);

                // 1. 模擬 3 星勝利並驗證結算星號與勝利語音/音效（測試記憶體副本移除波次並降低主堡血量與出兵費，使 SubmitBattle 重跑同步 3 星勝出）
                master.Stages["st_1_01"].Waves.Clear();
                master.Stages["st_1_01"].EnemyBaseHp = 50;
                master.Stages["st_1_01"].Length = 900;
                master.Characters["char18_sakura_miko"].Battle.Skill.ChargeSec = 0.1;
                if (player.Team.Count == 0) player.Team.Add("char18_sakura_miko");
                else player.Team[0] = "char18_sakura_miko";
                Assert.IsTrue(runner.StartBattle("st_1_01"));
                for (int i = 0; i < runner.Sim.SkillFullTicksOf(0); i++) runner.StepSim();
                Assert.IsTrue(runner.Sim.IsSkillReady(0));
                runner.TapSlot(0);
                runner.StepSim();
                pageView.Refresh();
                Assert.AreEqual(BattleOutcome.Ongoing, runner.Sim.Outcome, "Positive control must precede the final tick.");
                Assert.IsTrue(pageView.SkillCutInPanel.activeSelf, "Positive control: casting a skill shows the combat cut-in.");
                while (runner.Sim.Outcome == BattleOutcome.Ongoing) runner.StepSim();
                runner.Submit();
                pageView.Refresh();

                Assert.IsTrue(pageView.IsResultPanelOpen);
                Assert.IsFalse(pageView.SkillCutInPanel.activeSelf, "The first result frame must clear the combat cut-in.");
                StringAssert.Contains("★★★ (3)", pageView.GetResultText());
                CollectionAssert.Contains(audioDriver.Keys, "voice:char18_sakura_miko/battle_win");
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_win");

                // 2. 點擊「再戰一次 (ReplayBtn)」應重啟 st_1_01 並關閉結算面板
                Button replayBtn = runnerGo.transform.Find("BattlePageCanvas/Result/ReplayBtn").GetComponent<Button>();
                replayBtn.onClick.Invoke();
                pageView.Refresh();
                Assert.AreEqual("st_1_01", runner.StageId);
                Assert.IsTrue(runner.IsRunning);
                Assert.IsFalse(pageView.IsResultPanelOpen);

                // 3. 模擬戰敗並點擊「返回 (LobbyBtn)」清理
                var loseSetup = CreateTestSetup(length: 500);
                loseSetup.Stage.Id = "st_1_01";
                loseSetup.Stage.AllyBaseHp = 10;
                loseSetup.EnemyTemplates["en_killer"] = new UnitTemplate { Id = "en_killer", Hp = 500, Atk = 50, RangeMilli = 600 * 1000, AttackIntervalTicks = 1 };
                loseSetup.Stage.Waves.Add(new WaveDef { Enemy = "en_killer", AtSec = 0, Count = 1 });
                var loseSim = new BattleSimulator(loseSetup);
                runner.InitializeForTesting(loseSim, loseSetup);
                while (loseSim.Outcome == BattleOutcome.Ongoing) runner.StepSim();
                runner.Submit();
                pageView.Refresh();

                Assert.IsTrue(pageView.IsResultPanelOpen);
                StringAssert.Contains("☆☆☆ (0)", pageView.GetResultText());
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_lose");

                Button lobbyBtn = runnerGo.transform.Find("BattlePageCanvas/Result/LobbyBtn").GetComponent<Button>();
                lobbyBtn.onClick.Invoke();
                Assert.IsNull(runner.Sim);
                Assert.IsFalse(pageView.IsResultPanelOpen);
                Assert.Greater(audioDriver.VoiceStops, 0);
            }
            finally
            {
                GameServices.Clear();
            }
        }

        [Test]
        public void BattlePage_CombatEvents_SpawnFloatingTextsVfxAndHitCannonUpgradeAudio_AndCleanUpOnRetreat()
        {
            var audioDriver = new RecordingBattleAudioDriver();
            var audio = new AudioService(audioDriver);
            var rating = new RatingPolicy(Rating.G, Rating.G);
            GameServices.Install(null, null, new AssetService(rating), rating, new NullPlatformService(), null, audio: audio);

            try
            {
                var setup = CreateTestSetup(length: 600);
                setup.Team.Add(new UnitTemplate
                {
                    Id = "char01_claire",
                    Cost = 0,
                    CooldownTicks = 1,
                    Hp = 800,
                    Atk = 120,
                    RangeMilli = 300 * 1000,
                    AttackIntervalTicks = 2,
                    SpeedMilliPerTick = 50 * 1000
                });
                setup.EnemyTemplates["en_slime"] = new UnitTemplate
                {
                    Id = "en_slime",
                    Hp = 300,
                    Atk = 20,
                    RangeMilli = 100 * 1000,
                    AttackIntervalTicks = 5,
                    SpeedMilliPerTick = 40 * 1000,
                    Knockbacks = 2
                };
                setup.Stage.Waves.Add(new WaveDef { Enemy = "en_slime", AtSec = 0, Count = 1 });

                var sim = new BattleSimulator(setup);
                GameObject runnerGo = Track(new GameObject("TestBattle_CombatVfx"));
                BattleRunner runner = runnerGo.AddComponent<BattleRunner>();
                BattlePageView pageView = runnerGo.AddComponent<BattlePageView>();
                runner.InitializeForTesting(sim, setup);
                pageView.InitializeForTesting(runner);

                runner.Deploy(0);
                runner.UpgradeEnergy();
                for (int i = 0; i < 12; i++)
                {
                    runner.StepSim();
                    pageView.Refresh();
                }

                Assert.Greater(pageView.ActiveFloatingTextCount, 0, "命中事件應產生浮動傷害數字");
                Assert.Greater(pageView.ActiveVfxBurstCount, 0, "戰鬥命中/出擊應產生 VFX 光環");
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_hit");
                CollectionAssert.Contains(audioDriver.Keys, "se:se/battle_upgrade");

                pageView.Retreat();
                Assert.AreEqual(0, pageView.ActiveFloatingTextCount, "撤退後應隱藏所有浮動文字");
                Assert.AreEqual(0, pageView.ActiveVfxBurstCount, "撤退後應隱藏所有 VFX 光環");
            }
            finally
            {
                GameServices.Clear();
            }
        }
    }
}
#endif
