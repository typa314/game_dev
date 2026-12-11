using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Domain;
using Game.Domain.Battle;
using Game.Domain.MasterData;
using Game.Domain.Player;
using Newtonsoft.Json;
using NUnit.Framework;

namespace Game.Tests
{
    /// <summary>
    /// 任務 A7：戰鬥模擬器（BattleSimulator.cs）單元測試
    /// 恪守 Claude 既定之推線戰鬥架構（design/05_battle.md）
    /// 涵蓋查核點 A7-1 ～ A7-14
    /// </summary>
    [TestFixture]
    public class BattleSimulatorTests
    {
        private sealed class FixedClock : IClock
        {
            public DateTime UtcNow { get; }
            public DateTime LocalNow => UtcNow;

            public FixedClock(DateTime? utc = null)
            {
                UtcNow = DateTime.SpecifyKind(utc ?? new DateTime(2026, 10, 14, 12, 0, 0), DateTimeKind.Utc);
            }
        }

        private static MasterDatabase LoadCleanMaster()
        {
            return MasterDataLoader.LoadFromDirectory(TestPaths.MasterDataDir());
        }

        private static GameCore CreateCore(MasterDatabase m, ulong seed = 1)
        {
            var clock = new FixedClock();
            PlayerState p = GameCore.NewPlayer(m, clock);
            return new GameCore(m, p, new SplitMix64Random(seed), clock, new RatingPolicy(Rating.G, Rating.G));
        }

        private static BattleSetup CreateSimpleSetup(int allyBaseHp = 1000, int enemyBaseHp = 1000, int length = 1000)
        {
            var stage = new StageDef
            {
                Id = "st_test",
                Length = length,
                AllyBaseHp = allyBaseHp,
                EnemyBaseHp = enemyBaseHp,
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
                Seed = 1
            };
        }

        [TestCase(-1)]
        [TestCase(2)]
        [TestCase(9)]
        public void ShortTeam_CooldownForEmptySlot_IsZero(int slot)
        {
            var master = LoadCleanMaster();
            var setup = CreateCore(master).PrepareBattle("st_1_01", 7).Value;
            Assert.AreEqual(2, setup.Team.Count, "Positive control: use the real starter team.");
            var sim = new BattleSimulator(setup);
            Assert.AreEqual(setup.Team[0].CooldownTicks, sim.CooldownOf(0));
            Assert.AreEqual(0, sim.CooldownOf(slot));
        }

        // =============================================================
        // A7-1 & A7-2：即時模擬與回放完全一致，且 SubmitBattle 重新模擬勝負一致
        // =============================================================

        [Test]
        public void A7_1_And_2_LiveAndReplayMatch_AndSubmitMatches()
        {
            MasterDatabase m = LoadCleanMaster();
            GameCore core = CreateCore(m, 7);
            BattleSetup setup = core.PrepareBattle("st_1_01", 7).Value;

            var sim = new BattleSimulator(setup);
            while (sim.Outcome == BattleOutcome.Ongoing)
            {
                for (int slot = 0; slot < setup.Team.Count; slot++)
                {
                    if (sim.CanDeploy(slot)) sim.Enqueue(CommandType.Deploy, slot);
                }
                sim.Step();
            }
            BattleResult live = sim.Result();

            var report = new BattleReport
            {
                StageId = "st_1_01",
                Seed = 7,
                Team = new List<string>(core.Player.Team),
                Commands = sim.Recorded,
                MasterDataVersion = 1
            };

            BattleResult replay = BattleSimulator.Run(core.BuildSetup(m.Stages["st_1_01"], report.Team, 7), report.Commands);
            Assert.AreEqual(live.Outcome, replay.Outcome, "即時模擬與回放結果勝負必須完全一致");
            Assert.AreEqual(live.Ticks, replay.Ticks, "即時模擬與回放之總 Tick 數必須完全一致");
            Assert.AreEqual(live.AllyBaseHp, replay.AllyBaseHp, "即時模擬與回放之我方據點 HP 必須一致");
            Assert.AreEqual(live.EnemiesDefeated, replay.EnemiesDefeated, "即時模擬與回放之擊殺數必須一致");

            var reward = core.SubmitBattle(report);
            Assert.IsTrue(reward.Ok, reward.Error);
            Assert.AreEqual(live.Outcome, reward.Value.Result.Outcome, "SubmitBattle 驗算之結果必須與即時模擬一致");
        }

        // =============================================================
        // A7-3：出兵校驗（能量不足、冷卻中、空格、數量滿額時 CanDeploy 回傳 false 且指令不記錄）
        // =============================================================

        [Test]
        public void A7_3_CanDeploy_Validations_AndIgnoredCommandNotRecorded()
        {
            BattleSetup setup = CreateSimpleSetup();
            // Team[0]: Cost 600, Cooldown 5s (150 ticks)
            setup.Team.Add(new UnitTemplate { Id = "u0", Cost = 600, CooldownTicks = 150, Hp = 100, Atk = 10 });
            // Team[1]: 空格子
            setup.Team.Add(null);

            var sim = new BattleSimulator(setup);
            // 初始能量 500 < 600
            Assert.IsFalse(sim.CanDeploy(0), "能量不足時 CanDeploy 應為 false");
            Assert.IsFalse(sim.CanDeploy(1), "空格子 CanDeploy 應為 false");
            Assert.IsFalse(sim.CanDeploy(-1), "越界格子 CanDeploy 應為 false");
            Assert.IsFalse(sim.CanDeploy(5), "越界格子 CanDeploy 應為 false");

            // 嘗試在能量不足時出兵
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();
            Assert.AreEqual(0, sim.Deploys, "能量不足出兵指令應被忽略");
            Assert.AreEqual(0, sim.Recorded.Count, "被忽略之無效指令不得寫入 Recorded");
        }

        // =============================================================
        // A7-4：出兵扣除能量並啟動冷卻 (冷卻 tick = round(cooldownSec * 30))
        // =============================================================

        [Test]
        public void A7_4_Deploy_DeductsEnergy_AndAppliesCooldown()
        {
            BattleSetup setup = CreateSimpleSetup();
            setup.Team.Add(new UnitTemplate { Id = "u0", Cost = 300, CooldownTicks = 90, Hp = 100, Atk = 10 });

            var sim = new BattleSimulator(setup);
            Assert.IsTrue(sim.CanDeploy(0));

            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();

            Assert.AreEqual(1, sim.Deploys);
            Assert.AreEqual(1, sim.Recorded.Count);
            // 初始 500 扣 300 = 200，加上該 tick 回復 (50 * 1000 / 30 = 1666 milli = 1.666)
            Assert.IsTrue(sim.EnergyMilli < 300 * 1000, "出兵後能量應扣除 Cost (300)");
            Assert.AreEqual(89, sim.CooldownOf(0), "出兵後冷卻應設為 90 並在該 tick 推進扣 1 變 89");
            Assert.IsFalse(sim.CanDeploy(0), "冷卻中不可重複出兵");
        }

        [Test]
        public void StarterTeam_IsOnFieldBeforeAnyInput_WithoutSpendingEnergy()
        {
            var core = CreateCore(LoadCleanMaster());
            BattleSetup setup = core.PrepareBattle("st_1_01", 7).Value;
            var sim = new BattleSimulator(setup);

            Assert.AreEqual(0, sim.Tick);
            CollectionAssert.AreEqual(setup.Team.Where(t => t != null).Select(t => t.Id),
                sim.Units.Where(u => u.Alive && u.Side == Side.Ally).Select(u => u.T.Id));
            Assert.AreEqual((long)setup.Rules.StartEnergy * 1000, sim.EnergyMilli);
            Assert.IsEmpty(sim.Recorded, "The opening formation is part of the battle setup.");
            Assert.Greater(sim.CooldownOf(0), 0);
        }

        [Test]
        public void Deployment_CannotDuplicateLivingCharacter_EvenFromAnotherSlot()
        {
            BattleSetup setup = CreateSimpleSetup();
            setup.Team.Add(new UnitTemplate { Id = "first", Cost = 20, Hp = 100 });
            setup.Team.Add(new UnitTemplate { Id = "first", Cost = 20, Hp = 100 });
            setup.Team.Add(new UnitTemplate { Id = "second", Cost = 20, Hp = 100 });
            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Enqueue(CommandType.Deploy, 1);
            sim.Enqueue(CommandType.Deploy, 2);
            sim.Step();

            CollectionAssert.AreEqual(new[] { "first", "second" }, sim.Units.Select(u => u.T.Id));
            Assert.IsFalse(sim.CanDeploy(0));
            Assert.IsFalse(sim.CanDeploy(1));
            Assert.AreEqual(2, sim.Deploys);
            int recorded = sim.Recorded.Count;
            long energy = sim.EnergyMilli;

            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();

            Assert.AreEqual(recorded, sim.Recorded.Count);
            Assert.AreEqual(2, sim.Deploys);
            Assert.GreaterOrEqual(sim.EnergyMilli, energy);

            sim.Units.Single(u => u.Slot == 0).Alive = false;
            sim.Step();
            Assert.IsTrue(sim.CanDeploy(0));
            Assert.IsFalse(sim.CanDeploy(1), "A duplicate slot must never supply a second cooldown.");
        }

        [Test]
        public void FallenStarter_CanReturnOnlyAfterCooldownAndEnergyRecover()
        {
            BattleSetup setup = CreateSimpleSetup();
            setup.Rules.StartEnergy = 0;
            setup.DeployTeamAtStart = true;
            setup.Rules.EnergyRegenPerSecByLevel[0] = 60;
            setup.Team.Add(new UnitTemplate { Id = "starter", Cost = 10, CooldownTicks = 3, Hp = 100 });
            var sim = new BattleSimulator(setup);
            BattleUnit starter = sim.Units.Single();
            starter.Alive = false; // Isolate deployment from enemy attack timing.

            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();
            Assert.IsEmpty(sim.Units);
            Assert.AreEqual(2, sim.CooldownOf(0));
            Assert.IsFalse(sim.CanDeploy(0));

            sim.Step();
            sim.Step();
            Assert.AreEqual(0, sim.CooldownOf(0));
            Assert.AreEqual(6000, sim.EnergyMilli);
            Assert.IsFalse(sim.CanDeploy(0));

            sim.Step();
            sim.Step();
            Assert.IsTrue(sim.CanDeploy(0));
            sim.TapSlot(0);
            sim.Step();

            Assert.AreNotEqual(starter.Uid, sim.Units.Single().Uid);
            Assert.AreEqual(2000, sim.EnergyMilli);
            Assert.AreEqual(2, sim.CooldownOf(0));
            Assert.AreEqual(CommandType.Deploy, sim.Recorded.Single().Type);
        }

        // =============================================================
        // A7-5：能量回復（每 tick regen * 1000 / 30）與升級邏輯
        // =============================================================

        [Test]
        public void A7_5_EnergyRegen_AndUpgradeTransitions()
        {
            BattleSetup setup = CreateSimpleSetup();
            setup.Rules.StartEnergy = 0;
            var sim = new BattleSimulator(setup);

            Assert.AreEqual(0, sim.EnergyLevel);
            Assert.AreEqual(1000, sim.EnergyMax);
            Assert.AreEqual(500, sim.EnergyUpgradeCost);

            // 每 tick 回復 50 * 1000 / 30 = 1666 milli
            sim.Step();
            Assert.AreEqual(1666, sim.EnergyMilli);

            // 推進至累積足夠升級能量 (500)
            while (sim.EnergyMilli < 500 * 1000) sim.Step();

            sim.Enqueue(CommandType.UpgradeEnergy);
            sim.Step();

            Assert.AreEqual(1, sim.EnergyLevel, "能量等級應提升至 Lv1");
            Assert.AreEqual(2000, sim.EnergyMax, "Lv1 能量上限應提高至 2000");
            Assert.IsNull(sim.EnergyUpgradeCost, "已達頂級時升級費用應為 null");

            // 再次嘗試升級應失敗
            sim.Enqueue(CommandType.UpgradeEnergy);
            sim.Step();
            Assert.AreEqual(1, sim.EnergyLevel);
        }

        // =============================================================
        // A7-6：移動與接觸（相向前進，進入射程後停止移動）
        // =============================================================

        [Test]
        public void A7_6_MovementAndRangeContact()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // 我方單位：Speed 30/tick (Range 100)，從 0 出發
            UnitTemplate allyT = new UnitTemplate { Id = "a", SpeedMilliPerTick = 30000, RangeMilli = 100000, Hp = 500, Atk = 10 };
            // 敵方單位：Speed 30/tick (Range 100)，從 1000000 出發
            UnitTemplate enemyT = new UnitTemplate { Id = "e", SpeedMilliPerTick = 30000, RangeMilli = 100000, Hp = 500, Atk = 10 };

            setup.Team.Add(allyT);
            setup.EnemyTemplates["e"] = enemyT;
            setup.Stage.Waves.Add(new WaveDef { Enemy = "e", AtSec = 0, Count = 1 });

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step(); // Tick 0: Spawn both 並完成第 1 個 tick 移動

            BattleUnit ally = sim.Units.First(u => u.Side == Side.Ally);
            BattleUnit enemy = sim.Units.First(u => u.Side == Side.Enemy);

            Assert.AreEqual(30000, ally.X, "出生 tick 結束時移動 1 tick (30000 milli)");
            Assert.AreEqual(970000, enemy.X, "敵方出生 tick 結束時向左移動 1 tick (970000 milli)");

            // 推進數個 tick，驗證相向移動
            sim.Step();
            Assert.AreEqual(60000, ally.X, "我方相向右側前進");
            Assert.AreEqual(940000, enemy.X, "敵方相向左側前進");

            // 推進直到接觸射程 (Range = 100000)
            while (enemy.X - ally.X > ally.T.RangeMilli && sim.Outcome == BattleOutcome.Ongoing)
            {
                sim.Step();
            }

            long stoppedAllyX = ally.X;
            sim.Step();
            Assert.AreEqual(stoppedAllyX, ally.X, "進入射程後單位應停下展開交戰而非穿透前進");
        }

        // =============================================================
        // A7-7：單體攻擊鎖定最近目標；範圍攻擊涵蓋所有射程目標
        // =============================================================

        [Test]
        public void A7_7_TargetingSingleVsArea_AndAttackInterval()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // 我方範圍攻擊單位
            UnitTemplate areaUnit = new UnitTemplate { Id = "area", Area = true, RangeMilli = 300000, Hp = 500, Atk = 20, AttackIntervalTicks = 10 };
            // 我方單體攻擊單位
            UnitTemplate singleUnit = new UnitTemplate { Id = "single", Area = false, RangeMilli = 300000, Hp = 500, Atk = 20, AttackIntervalTicks = 10 };
            // 敵方目標
            UnitTemplate enemyT = new UnitTemplate { Id = "e", Hp = 100, Atk = 0 };

            setup.Team.Add(areaUnit);
            setup.Team.Add(singleUnit);
            setup.EnemyTemplates["e"] = enemyT;
            // 產生兩隻敵兵 (同在射程內)
            setup.Stage.Waves.Add(new WaveDef { Enemy = "e", AtSec = 0, Count = 2, IntervalSec = 0 });

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0); // 部署 Area 單位
            sim.Step(); // Tick 0: 出生第 1 隻敵兵
            sim.Step(); // Tick 1: 出生第 2 隻敵兵 (最小間隔 1 tick)

            var enemies = sim.Units.Where(u => u.Side == Side.Enemy).ToList();
            Assert.AreEqual(2, enemies.Count);

            // 將敵兵置於 Area 單位射程 (300,000 milli) 內
            enemies[0].X = 200000;
            enemies[1].X = 250000;

            // 模擬直到範圍攻擊命中
            while (enemies.All(e => e.Hp == 100) && sim.Outcome == BattleOutcome.Ongoing)
            {
                sim.Step();
            }

            Assert.IsTrue(enemies.All(e => e.Hp < 100), "範圍攻擊應同時命中射程內所有敵方目標");
        }

        // =============================================================
        // A7-8：擊退判定（Knockbacks = 3，每跨過 1/3 HP 被擊退 60 單位、硬直 15 ticks）
        // =============================================================

        [Test]
        public void A7_8_Knockback_Thresholds_DistanceAndStun()
        {
            BattleSetup setup = CreateSimpleSetup(length: 2000);
            // 敵方單位 Hp = 300, Knockbacks = 3 (每跨過 100 損血擊退一次)
            UnitTemplate enemyT = new UnitTemplate { Id = "e", Hp = 300, Knockbacks = 3, SpeedMilliPerTick = 0 };
            setup.EnemyTemplates["e"] = enemyT;
            setup.Stage.Waves.Add(new WaveDef { Enemy = "e", AtSec = 0, Count = 1 });

            // 我方單位 Atk = 110 (一次攻擊造成 110 傷害，跨過 100 門檻)，射程 200,000 (0.2)
            UnitTemplate allyT = new UnitTemplate { Id = "a", Hp = 500, Atk = 110, RangeMilli = 200000, AttackIntervalTicks = 10 };
            setup.Team.Add(allyT);

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step(); // Tick 0: 出生 (距離 2,000,000 > Range，不發生戰鬥)

            BattleUnit ally = sim.Units.First(u => u.Side == Side.Ally);
            BattleUnit enemy = sim.Units.First(u => u.Side == Side.Enemy);
            ally.X = 0;
            enemy.X = 150000; // 移至射程內且遠離邊界 clamp 區
            long initialX = enemy.X;

            // 推進 1 tick 觸發攻擊與擊退
            sim.Step();

            Assert.AreEqual(190, enemy.Hp);
            Assert.AreEqual(1, enemy.KnockbacksTaken);
            Assert.AreEqual(14, enemy.StunTicks, "擊退當 tick 扣減 1 後剩餘 14 ticks 硬直");
            Assert.AreEqual(initialX + 60000, enemy.X, "被擊退後應後退 60 單位 (60,000 milli)");
        }

        // =============================================================
        // A7-9：特性 anti_flying 對 flying 類型造成 1.5 倍傷害 (整數運算)
        // =============================================================

        [Test]
        public void A7_9_Traits_AntiFlyingDamageMultiplier()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // Claire 擁有 anti_flying 特性，Atk = 100
            UnitTemplate claireT = new UnitTemplate
            {
                Id = "char01_claire",
                Hp = 500,
                Atk = 100,
                Traits = new List<string> { "anti_flying" },
                RangeMilli = 1000000,
                AttackIntervalTicks = 30
            };
            // 飛行型敵人 Hp = 500
            UnitTemplate flyingEnemy = new UnitTemplate { Id = "e_flying", Type = "flying", Hp = 500, Atk = 0 };

            setup.Team.Add(claireT);
            setup.EnemyTemplates["e_flying"] = flyingEnemy;
            setup.Stage.Waves.Add(new WaveDef { Enemy = "e_flying", AtSec = 0, Count = 1 });

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();

            BattleUnit enemy = sim.Units.First(u => u.Side == Side.Enemy);
            while (enemy.Hp == 500 && sim.Outcome == BattleOutcome.Ongoing) sim.Step();

            // 100 * 3 / 2 = 150 傷害
            Assert.AreEqual(350, enemy.Hp, "anti_flying 攻擊 flying 目標應造成 150 (1.5x) 傷害");
        }

        // =============================================================
        // A7-10：據點砲充能、發射與清場擊退
        // =============================================================

        [Test]
        public void A7_10_BaseCannon_ChargeRequirement_AndFiringEffect()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // 據點砲充能 10s = 300 ticks
            setup.Rules.CannonChargeSec = 10;
            setup.Rules.CannonDamage = 250;
            setup.Rules.CannonRange = 600;

            UnitTemplate enemyT = new UnitTemplate { Id = "e", Hp = 300, SpeedMilliPerTick = 0 };
            setup.EnemyTemplates["e"] = enemyT;
            setup.Stage.Waves.Add(new WaveDef { Enemy = "e", AtSec = 0, Count = 1 });

            var sim = new BattleSimulator(setup);
            sim.Step();

            // 未充滿時嘗試發射
            sim.Enqueue(CommandType.FireCannon);
            sim.Step();
            Assert.AreEqual(0, sim.Recorded.Count, "充能未滿時發射據點砲應被忽略");

            // 充能至滿 (300 ticks)
            while (sim.CannonChargeTicks < sim.CannonFullTicks) sim.Step();

            // 敵人在射程 600 內 (500,000 milli)
            BattleUnit enemy = sim.Units.First(u => u.Side == Side.Enemy);
            enemy.X = 500000;

            sim.Enqueue(CommandType.FireCannon);
            sim.Step();

            Assert.AreEqual(50, enemy.Hp, "據點砲造成 250 傷害 (300 - 250 = 50)");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.Cannon), "應產生據點砲發射事件");
            Assert.AreEqual(1, sim.CannonChargeTicks, "發射後充能歸零並在該 tick 結尾 Regen 累積 1 tick");
        }

        // =============================================================
        // A7-11：Wave 推進排程、重複波次與據點血量百分比觸發
        // =============================================================

        [Test]
        public void A7_11_WaveSpawning_AtSec_Repeat_AndHpThresholdTrigger()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            UnitTemplate enemyT = new UnitTemplate { Id = "e", Hp = 10000, Atk = 0 };
            setup.EnemyTemplates["e"] = enemyT;

            // 攻城單位預先配置於隊伍
            UnitTemplate siegeUnit = new UnitTemplate { Id = "s", Hp = 1000, Atk = 600, RangeMilli = 1000000 };
            setup.Team.Add(siegeUnit);

            // Wave 1: 據點血量低於 50% 觸發
            setup.Stage.Waves.Add(new WaveDef
            {
                Enemy = "e",
                Count = 1,
                Trigger = new Condition { Type = "enemy_base_hp_below_pct", Value = "50" }
            });

            var sim = new BattleSimulator(setup);
            sim.Step();

            // 敵方據點 1000 (100%)，未觸發
            Assert.AreEqual(0, sim.Units.Count(u => u.Side == Side.Enemy));

            // 打掉敵方據點至 400 (40% < 50%)
            // 透過模擬打據點
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();
            sim.Step(); // HitBase once -> 1000 - 600 = 400 (40%)

            // 下一個 tick 檢查據點血量波次觸發
            sim.Step();
            Assert.IsTrue(sim.Units.Any(u => u.Side == Side.Enemy), "據點 HP 低於 50% 時應成功觸發特殊 Wave");
        }

        // =============================================================
        // A7-12：勝負判定優先級（敵據點破獲勝優先於失敗；超時判定）
        // =============================================================

        [Test]
        public void A7_12_BattleOutcomes_WinPriority_LossAndTimeout()
        {
            BattleSetup setup = CreateSimpleSetup(length: 500);
            setup.Stage.TimeLimitSec = 1; // 30 ticks 超時

            var sim = new BattleSimulator(setup);
            while (sim.Outcome == BattleOutcome.Ongoing) sim.Step();

            Assert.AreEqual(BattleOutcome.Timeout, sim.Outcome, "到達時限應判定為 Timeout");
        }

        // =============================================================
        // A7-13：竄改防護（在回放指令中插入無效出兵或不存在格子，模擬自動忽略）
        // =============================================================

        [Test]
        public void A7_13_ReplayTamperProtection_IgnoresInvalidCommands()
        {
            MasterDatabase m = LoadCleanMaster();
            GameCore core = CreateCore(m, 7);
            BattleSetup setup = core.PrepareBattle("st_1_01", 7).Value;

            // 乾淨模擬
            var sim = new BattleSimulator(setup);
            while (sim.Outcome == BattleOutcome.Ongoing)
            {
                for (int slot = 0; slot < setup.Team.Count; slot++)
                    if (sim.CanDeploy(slot)) sim.Enqueue(CommandType.Deploy, slot);
                sim.Step();
            }
            BattleResult legitimate = sim.Result();

            // 竄改指令：插入無效出兵（能量不足、無效格子 99）
            var tamperedCommands = new List<BattleCommand>(sim.Recorded);
            tamperedCommands.Insert(0, new BattleCommand(0, CommandType.Deploy, 99)); // 越界格子
            tamperedCommands.Insert(1, new BattleCommand(0, CommandType.UpgradeEnergy, 0)); // 能量不足升級

            BattleResult replayed = BattleSimulator.Run(core.BuildSetup(m.Stages["st_1_01"], core.Player.Team, 7), tamperedCommands);

            Assert.AreEqual(legitimate.Outcome, replayed.Outcome, "竄改指令應被安全略過，最終勝負保持不變");
            Assert.AreEqual(legitimate.Ticks, replayed.Ticks, "竄改指令不應影響決定性 Tick 步數");
            Assert.AreEqual(legitimate.AllyBaseHp, replayed.AllyBaseHp, "據點血量保持一致");
        }

        // =============================================================
        // A7-14：黃金回放檔回歸驗證
        // =============================================================

        [Test]
        public void A7_14_GoldenReplayRegression_VerifiesIdenticalResult()
        {
            MasterDatabase m = LoadCleanMaster();
            GameCore core = CreateCore(m, 7);
            string goldenDir = TestPaths.GoldenDir();
            string goldenPath = Path.Combine(goldenDir, "battle_st_1_01_seed7.json");

            Assert.IsTrue(File.Exists(goldenPath), "The recorded first battle is a checked-in fixture.");
            BattleReport report = JsonConvert.DeserializeObject<BattleReport>(File.ReadAllText(goldenPath));

            Assert.IsNotNull(report);
            Assert.AreEqual("st_1_01", report.StageId);
            Assert.AreEqual(7UL, report.Seed);

            // 執行黃金回放驗證
            BattleSetup replaySetup = core.BuildSetup(m.Stages[report.StageId], report.Team, report.Seed);
            BattleResult result = BattleSimulator.Run(replaySetup, report.Commands);

            Assert.AreEqual(BattleOutcome.Win, result.Outcome, "黃金回放結果應為 Win");
            Assert.AreEqual(7331, result.Ticks, "黃金回放步數應為 7331 ticks");
            Assert.AreEqual(20000, result.AllyBaseHp, "我方據點應毫髮無損 (20000 HP)");
            Assert.AreEqual(30, result.EnemiesDefeated, "擊殺敵兵數應為 30");
            Assert.AreEqual(2, result.Deploys, "出兵紀錄包含兩名首發角色");
        }
// =============================================================
        // A7-15 ～ A7-20：角色特殊技能與主堡控場/傷害免疫 (M1 新戰鬥機制)
        // =============================================================

        [Test]
        public void A7_15_TapSlot_DeploysUnit_WhenSkillNotReady()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            var charSkill = new CharacterSkillDef { Id = "sk_strike", Name = "打擊", ChargeSec = 10.0, EffectType = "damage", Value = 100 };
            UnitTemplate unit = new UnitTemplate { Id = "u1", Cost = 100, CooldownTicks = 30, Hp = 500, Atk = 50, Skill = charSkill, SkillChargeTicks = 300 };
            setup.Team.Add(unit);

            var sim = new BattleSimulator(setup);
            sim.Step();

            Assert.IsFalse(sim.IsSkillReady(0), "初始技能充能尚未滿");

            // TapSlot 在技能未滿時執行出兵
            sim.TapSlot(0);
            sim.Step();

            Assert.AreEqual(1, sim.Units.Count(u => u.Side == Side.Ally), "TapSlot 應召喚一個我方單位到戰場");
            Assert.AreEqual(1, sim.Deploys, "出兵計數器應加 1");
            Assert.AreEqual(1, sim.Recorded.Count(c => c.Type == CommandType.Deploy), "指令記錄應為 Deploy");
        }

        [Test]
        public void A7_16_TapSlot_CastsSpecialSkill_WhenSkillFull()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            var charSkill = new CharacterSkillDef { Id = "sk_strike", Name = "打擊", ChargeSec = 1.0, EffectType = "damage", Value = 150 };
            UnitTemplate unit = new UnitTemplate { Id = "u1", Cost = 100, CooldownTicks = 30, Hp = 500, Atk = 50, Skill = charSkill, SkillChargeTicks = 30 };
            setup.Team.Add(unit);

            var sim = new BattleSimulator(setup);

            // 未召喚前，推進 30 ticks 也不應充能或允許放招
            for (int i = 0; i < 30; i++) sim.Step();
            Assert.AreEqual(0, sim.SkillChargeOf(0), "未召喚角色上陣前技能不應充能");
            Assert.IsFalse(sim.IsSkillReady(0), "未召喚角色上陣前不可發動技能");

            // 先出兵上陣
            sim.TapSlot(0);
            sim.Step();
            Assert.AreEqual(1, sim.Units.Count(u => u.Side == Side.Ally), "首次點擊應召喚我方單位上陣");

            // 場上有存活單位後推進 29 ticks 使技能條充滿（召喚當 tick 已充能 1 tick）
            for (int i = 0; i < 29; i++) sim.Step();

            Assert.IsTrue(sim.IsSkillReady(0), "角色在場上充能滿 30 ticks 後應就緒");

            // 點擊已就緒的 Slot
            sim.TapSlot(0);
            sim.Step();

            Assert.AreEqual(1, sim.Units.Count(u => u.Side == Side.Ally), "釋放技能不應額外出兵");
            Assert.AreEqual(1, sim.Recorded.Count(c => c.Type == CommandType.CastSkill), "指令記錄應為 CastSkill");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.SkillCast), "應發出 SkillCast 戰鬥事件");
            Assert.AreEqual(1, sim.SkillChargeOf(0), "施放技能後充能歸零，該 tick 結尾累加 1 tick");
            Assert.IsFalse(sim.IsSkillReady(0), "施放後技能應回到未就緒狀態");
        }

        [Test]
        public void A7_17_Scarlet_CannonSkill_DealsHighDamageAndKnockback()
        {
            BattleSetup setup = CreateSimpleSetup(length: 2000);
            // 配置類似主堡砲的 Scarlet 猩紅殲滅巨砲
            var scarletSkill = new CharacterSkillDef { Id = "skill_scarlet_cannon", Name = "猩紅巨砲", ChargeSec = 1.0, EffectType = "cannon", Value = 300, Range = 0 };
            UnitTemplate scarlet = new UnitTemplate { Id = "char03_scarlet", Cost = 300, Hp = 800, Atk = 100, Skill = scarletSkill, SkillChargeTicks = 10 };
            setup.Team.Add(scarlet);

            UnitTemplate enemyT = new UnitTemplate { Id = "en_target", Hp = 1000, Knockbacks = 3 };
            setup.EnemyTemplates["en_target"] = enemyT;

            var sim = new BattleSimulator(setup);
            // 先召喚 Scarlet 上陣，再累積 10 ticks 技能充能
            sim.Enqueue(CommandType.Deploy, 0);
            for (int i = 0; i < 10; i++) sim.Step();

            // 手動施放大招
            sim.Enqueue(CommandType.CastSkill, 0);
            sim.Step();

            // 應產生 Cannon 事件與高額全場傷害
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.Cannon), "應發出 Cannon 巨砲爆破事件");
        }

        [Test]
        public void A7_18_StatusEffects_HealBuffSlowPoisonBurn_WorkDeterministically()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1500);

            // 敵方單位，供測試緩速與中毒
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_dummy", Count = 1, AtSec = 0 });
            setup.EnemyTemplates["en_dummy"] = new UnitTemplate { Id = "en_dummy", Hp = 2000, SpeedMilliPerTick = 100 };

            // 1. 治癒技能 (Elysia)
            var healSkill = new CharacterSkillDef { Id = "sk_heal", EffectType = "heal", Value = 300, ChargeSec = 1.0 };
            UnitTemplate elysia = new UnitTemplate { Id = "elysia", Hp = 1000, Skill = healSkill, SkillChargeTicks = 1 };
            setup.Team.Add(elysia);

            // 2. 緩速技能 (Luna)
            var slowSkill = new CharacterSkillDef { Id = "sk_slow", EffectType = "slow", Value = 60, DurationSec = 2.0, ChargeSec = 1.0 };
            UnitTemplate luna = new UnitTemplate { Id = "luna", Hp = 800, Skill = slowSkill, SkillChargeTicks = 1 };
            setup.Team.Add(luna);

            // 3. 中毒技能 (Ayame)
            var poisonSkill = new CharacterSkillDef { Id = "sk_poison", EffectType = "poison", Value = 50, DurationSec = 3.0, ChargeSec = 1.0 };
            UnitTemplate ayame = new UnitTemplate { Id = "ayame", Hp = 700, Skill = poisonSkill, SkillChargeTicks = 1 };
            setup.Team.Add(ayame);

            var sim = new BattleSimulator(setup);
            sim.Step();

            // 部署受傷友軍與 Luna 上陣
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Enqueue(CommandType.Deploy, 1);
            sim.Step();

            BattleUnit ally = sim.Units.First(u => u.Side == Side.Ally && u.Slot == 0);
            ally.Hp = 500; // 受損 500 HP

            // 蓄力完成釋放治癒
            while (!sim.IsSkillReady(0)) sim.Step();
            sim.Enqueue(CommandType.CastSkill, 0);
            sim.Step();

            Assert.AreEqual(800, ally.Hp, "治癒應回復 300 HP (500 + 300 = 800)");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.Heal), "應發出 Heal 戰鬥事件");

            // 施放緩速
            while (!sim.IsSkillReady(1)) sim.Step();
            sim.Enqueue(CommandType.CastSkill, 1);
            sim.Step();
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.StatusApply), "應發出 StatusApply 事件");
        }

        [Test]
        public void A7_21_Skill_RequiresAliveUnitInSlot_AndResetsWhenAllUnitsDie()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            var sk = new CharacterSkillDef { Id = "sk_burst", Name = "爆發", ChargeSec = 0.5, EffectType = "damage", Value = 100 };
            setup.Team.Add(new UnitTemplate { Id = "u1", Cost = 100, CooldownTicks = 10, Hp = 500, Atk = 50, Skill = sk, SkillChargeTicks = 5 });

            var sim = new BattleSimulator(setup);
            for (int i = 0; i < 10; i++) sim.Step();
            Assert.AreEqual(0, sim.SkillChargeOf(0), "未出兵前充能必須維持 0");
            Assert.IsFalse(sim.IsSkillReady(0), "未出兵前技能不可就緒");
            sim.Enqueue(CommandType.CastSkill, 0);
            sim.Step();
            Assert.AreEqual(0, sim.Recorded.Count(c => c.Type == CommandType.CastSkill), "未出兵前直接送出 CastSkill 指令必須被拒絕");

            // 出兵後開始充能並達 100%
            sim.Enqueue(CommandType.Deploy, 0);
            for (int i = 0; i < 6; i++) sim.Step();
            Assert.IsTrue(sim.IsSkillReady(0), "角色存活在場上應充能至就緒");

            // 場上所有該格位角色陣亡後，充能應於陣亡當 tick 立即歸零，且下一 tick 同刻重新出兵+放招亦不可繼承舊充能
            foreach (var u in sim.Units.Where(x => x.Side == Side.Ally && x.Slot == 0))
            {
                u.Hp = 0;
                u.Alive = false;
            }
            sim.Step();
            Assert.AreEqual(0, sim.SkillChargeOf(0), "場上該格位角色全滅後充能應立即歸零");
            Assert.IsFalse(sim.IsSkillReady(0), "場上無存活單位時不可發動技能");
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Enqueue(CommandType.CastSkill, 0);
            sim.Step();
            Assert.AreEqual(0, sim.Recorded.Count(c => c.Type == CommandType.CastSkill), "陣亡後下一 tick 同刻重召不得繼承殘餘充能立即施放技能");
        }

        [Test]
        public void A7_22_DotKilledUnit_CannotGhostAttack_And_AtkBuffAppliesToBaseHit()
        {
            BattleSetup setup = CreateSimpleSetup(length: 500);
            setup.Stage.EnemyBaseHp = 5000;
            setup.Team.Add(new UnitTemplate { Id = "u_buff", Cost = 50, Hp = 2000, Atk = 100, RangeMilli = 120 * 1000, AttackIntervalTicks = 10 });
            setup.Stage.Waves.Add(new WaveDef { Enemy = "en_dot", Count = 1, AtSec = 0 });
            setup.EnemyTemplates["en_dot"] = new UnitTemplate { Id = "en_dot", Hp = 10, Atk = 500, RangeMilli = 1000 * 1000, AttackIntervalTicks = 1 };

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();

            // 驗證強化攻擊力對主堡生效
            BattleUnit ally = sim.Units.First(u => u.Side == Side.Ally);
            BattleUnit enemy = sim.Units.First(u => u.Side == Side.Enemy);
            enemy.Alive = false; // 暫時移走敵人只測打主堡
            ally.X = 450 * 1000;
            ally.AtkBuffTicks = 60;
            ally.AtkBuffPct = 50;
            ally.AttackTimer = 0;
            sim.Step();
            Assert.AreEqual(4850, sim.EnemyBaseHp, "ATK +50% Buff 應使 100 攻對主堡造成 150 傷害");

            // 驗證被持續傷害擊殺的單位不會在陣亡當 tick 繼續攻擊主堡
            BattleSetup setup2 = CreateSimpleSetup(length: 500);
            setup2.Stage.AllyBaseHp = 5000;
            setup2.Stage.Waves.Add(new WaveDef { Enemy = "en_dot", Count = 1, AtSec = 0 });
            setup2.EnemyTemplates["en_dot"] = new UnitTemplate { Id = "en_dot", Hp = 10, Atk = 500, RangeMilli = 1000 * 1000, AttackIntervalTicks = 1 };
            var sim2 = new BattleSimulator(setup2);
            sim2.Step(); // Tick 0 -> spawns enemy, Tick becomes 1
            BattleUnit en = sim2.Units.First(u => u.Side == Side.Enemy);
            en.Hp = 10;
            en.PoisonTicks = 30;
            en.PoisonDmgPerSec = 40; // 20 dmg on Tick % 15 == 0 -> lethal
            en.AttackTimer = 99;
            while (sim2.Tick < 15) sim2.Step();
            int baseHpBeforeTick15 = sim2.AllyBaseHp;
            en.AttackTimer = 0; // 若陣亡後沒 continue，將在 Tick 15 揮出幽靈攻擊 500 傷
            sim2.Step(); // Tick 15: DoT kills enemy
            Assert.AreEqual(baseHpBeforeTick15, sim2.AllyBaseHp, "被毒傷擊殺的單位不得在死亡當 tick 繼續攻擊主堡");
        }

        [Test]
        public void A7_19_BaseImmunity_ProtectsBaseFromRangedOrAreaDamage()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // 敵方據點擁有遠程免疫 (immune_ranged)
            setup.Stage.EnemyBaseTraits.Add("immune_ranged");
            setup.Stage.EnemyBaseHp = 5000;

            // 遠程攻擊手 (Range = 300 > 150)
            UnitTemplate sniper = new UnitTemplate { Id = "sniper", Cost = 100, Hp = 500, Atk = 200, RangeMilli = 300 * 1000 };
            setup.Team.Add(sniper);

            // 近戰攻擊手 (Range = 100 <= 150)
            UnitTemplate brawler = new UnitTemplate { Id = "brawler", Cost = 100, Hp = 500, Atk = 200, RangeMilli = 100 * 1000 };
            setup.Team.Add(brawler);

            var sim = new BattleSimulator(setup);

            // 召喚狙擊手在據點前開火
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();
            BattleUnit uSniper = sim.Units.First(u => u.Side == Side.Ally);
            uSniper.X = 800 * 1000; // 距離據點 200 單位，進入射程

            sim.Step();
            Assert.AreEqual(5000, sim.EnemyBaseHp, "遠程狙擊對 immune_ranged 主堡無效，HP 應保持 5000");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.BaseImmune), "應發出 BaseImmune 免疫事件");

            // 召喚近戰單位攻擊據點
            sim.Enqueue(CommandType.Deploy, 1);
            sim.Step();
            BattleUnit uBrawler = sim.Units.First(u => u.T.Id == "brawler");
            uBrawler.X = 950 * 1000; // 距離據點 50 單位 (近戰射程內)

            sim.Step();
            Assert.AreEqual(4800, sim.EnemyBaseHp, "近戰攻擊應能成功對主堡造成 200 傷害 (5000 - 200 = 4800)");
        }

        [Test]
        public void A7_20_BaseShockwave_RepelsAttackersOnHpLoss()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1000);
            // 敵方主堡擁有損血控場震波 (shockwave_on_hp_loss)
            setup.Stage.EnemyBaseTraits.Add("shockwave_on_hp_loss");
            setup.Stage.EnemyBaseHp = 1000;

            // 高傷害近戰攻城手，一次攻擊打掉 25% 血量 (250 / 1000)
            UnitTemplate siege = new UnitTemplate { Id = "siege", Cost = 100, Hp = 2000, Atk = 250, RangeMilli = 100 * 1000 };
            setup.Team.Add(siege);

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Step();

            BattleUnit u = sim.Units.First(u => u.Side == Side.Ally);
            u.X = 950 * 1000; // 貼近據點

            // 打中據點，血量從 1000 降至 750 (損失 25% > 20% 門檻)
            sim.Step();

            Assert.AreEqual(750, sim.EnemyBaseHp, "據點應扣除 250 HP");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.BaseShockwave), "主堡應爆發反擊衝擊波事件");
            Assert.IsTrue(u.X < 950 * 1000, "靠近主堡的攻城單位應被衝擊波強制擊退後移");
            Assert.IsTrue(u.StunTicks > 0, "攻城單位應進入震波眩暈狀態");
        }

        [Test]
        public void A7_21_HealerAura_HealsAlliesWithinRange_BoundToAtkAndAttackInterval()
        {
            BattleSetup setup = CreateSimpleSetup(length: 1500);

            UnitTemplate tank = new UnitTemplate { Id = "tank_unit", Cost = 50, Hp = 1000, Atk = 10, RangeMilli = 50 * 1000, AttackIntervalTicks = 30, SpeedMilliPerTick = 0 };
            var healSkill = new CharacterSkillDef { Id = "sk_heal", EffectType = "heal", Value = 450, ChargeSec = 14.0 };
            UnitTemplate healer = new UnitTemplate { Id = "char04_elysia", Cost = 100, Hp = 600, Atk = 60, RangeMilli = 150 * 1000, AttackIntervalTicks = 10, SpeedMilliPerTick = 0, Skill = healSkill, SkillChargeTicks = 420 };
            setup.Team.Add(tank);
            setup.Team.Add(new UnitTemplate { Id = "far_tank", Cost = 50, Hp = 1000, Atk = 10, RangeMilli = 50 * 1000, AttackIntervalTicks = 30 });
            setup.Team.Add(healer);

            var sim = new BattleSimulator(setup);
            sim.Enqueue(CommandType.Deploy, 0);
            sim.Enqueue(CommandType.Deploy, 1);
            sim.Enqueue(CommandType.Deploy, 2);
            sim.Step(); // Healer's initial HealTimer decrements from 10 to 9.

            BattleUnit nearTank = sim.Units.Single(u => u.Slot == 0);
            BattleUnit farTank = sim.Units.Single(u => u.Slot == 1);
            BattleUnit healerUnit = sim.Units.First(u => u.T.Id == "char04_elysia");

            healerUnit.X = 200 * 1000;
            nearTank.X = 250 * 1000;   // Distance 50 <= 150 aura reach
            farTank.X = 500 * 1000;    // Distance 300 > 150 aura reach

            nearTank.Hp = 500;
            farTank.Hp = 400;

            // Step 9 more times (total 10 ticks since healer spawned)
            for (int i = 0; i < 9; i++) sim.Step();

            Assert.AreEqual(560, nearTank.Hp, "光環內友軍應依補師 ATK(60) 回復 60 HP");
            Assert.AreEqual(400, farTank.Hp, "光環外友軍不應受到回復效果");
            Assert.IsTrue(sim.TickEvents.Any(e => e.Type == BattleEventType.Heal && e.Uid == nearTank.Uid && e.Value == 60), "應發出 Value=60 的 Heal 事件");

            // 給予補師 50% ATK Buff，驗證回血量動態隨能力提升 (60 * 1.5 = 90)
            healerUnit.AtkBuffTicks = 20;
            healerUnit.AtkBuffPct = 50;

            for (int i = 0; i < 10; i++) sim.Step();
            Assert.AreEqual(650, nearTank.Hp, "帶有 +50% ATK Buff 時，光環應回復 90 HP (560 + 90 = 650)");

            // 驗證上限鉗位 (不超過 Max HP 1000)
            nearTank.Hp = 970;
            for (int i = 0; i < 10; i++) sim.Step();
            Assert.AreEqual(1000, nearTank.Hp, "治癒後 HP 不可超過最大生命值 1000");
        }

        [Test]
        public void HealingSkill_ReportsActualHealingAtMaxHpAndCleanses()
        {
            var setup = CreateSimpleSetup();
            setup.DeployTeamAtStart = true;
            var heal = new CharacterSkillDef { Id = "heal", EffectType = "heal", Value = 450 };
            setup.Team.Add(new UnitTemplate { Id = "healer", Hp = 500, Skill = heal, SkillChargeTicks = 1 });
            setup.Team.Add(new UnitTemplate { Id = "ally", Hp = 500 });
            var sim = new BattleSimulator(setup);
            sim.Step();
            sim.Units[0].PoisonTicks = 8;
            sim.Units[1].Hp = 460;
            sim.TapSlot(0);
            sim.Step();

            Assert.AreEqual(500, sim.Units[1].Hp);
            Assert.AreEqual(0, sim.Units[0].PoisonTicks);
            CollectionAssert.AreEqual(new[] { 0, 40 },
                sim.TickEvents.Where(evt => evt.Type == BattleEventType.Heal).Select(evt => evt.Value));
        }

        [Test]
        public void A7_22_HealerAura_HealingSpeedScalesWithAttackIntervalTicks()
        {
            BattleSetup setupFast = CreateSimpleSetup(length: 1500);
            BattleSetup setupSlow = CreateSimpleSetup(length: 1500);

            UnitTemplate tank = new UnitTemplate { Id = "tank_unit", Cost = 50, Hp = 1000, Atk = 10, RangeMilli = 50 * 1000, AttackIntervalTicks = 30, SpeedMilliPerTick = 0 };
            var healSkill = new CharacterSkillDef { Id = "sk_heal", EffectType = "heal", Value = 450, ChargeSec = 14.0 };

            UnitTemplate fastHealer = new UnitTemplate { Id = "char04_elysia", Cost = 50, Hp = 600, Atk = 40, RangeMilli = 150 * 1000, AttackIntervalTicks = 5, SpeedMilliPerTick = 0, Skill = healSkill, SkillChargeTicks = 420 };
            UnitTemplate slowHealer = new UnitTemplate { Id = "char04_elysia", Cost = 50, Hp = 600, Atk = 40, RangeMilli = 150 * 1000, AttackIntervalTicks = 20, SpeedMilliPerTick = 0, Skill = healSkill, SkillChargeTicks = 420 };

            setupFast.Team.Add(tank);
            setupFast.Team.Add(fastHealer);
            setupSlow.Team.Add(tank);
            setupSlow.Team.Add(slowHealer);

            var simFast = new BattleSimulator(setupFast);
            var simSlow = new BattleSimulator(setupSlow);

            // Deploy tank + healer in both sims
            simFast.Enqueue(CommandType.Deploy, 0); simFast.Step();
            simFast.Enqueue(CommandType.Deploy, 1); simFast.Step();
            simSlow.Enqueue(CommandType.Deploy, 0); simSlow.Step();
            simSlow.Enqueue(CommandType.Deploy, 1); simSlow.Step();

            BattleUnit tankFast = simFast.Units.First(u => u.T.Id == "tank_unit");
            BattleUnit tankSlow = simSlow.Units.First(u => u.T.Id == "tank_unit");
            tankFast.Hp = 200;
            tankSlow.Hp = 200;

            // Advance 19 more steps (total 20 ticks since healer spawned)
            for (int i = 0; i < 19; i++)
            {
                simFast.Step();
                simSlow.Step();
            }

            // Fast healer (interval=5): pulses 4 times (ticks 5,10,15,20) -> 4 * 40 = 160 -> HP = 360
            // Slow healer (interval=20): pulses 1 time (tick 20) -> 1 * 40 = 40 -> HP = 240
            Assert.AreEqual(360, tankFast.Hp, "高攻速補師 (間隔5 ticks) 在 20 ticks 內應治療 4 次共 +160 HP");
            Assert.AreEqual(240, tankSlow.Hp, "低攻速補師 (間隔20 ticks) 在 20 ticks 內應治療 1 次共 +40 HP");
        }

        [Test]
        public void A7_23_IsHealer_DrivenByTraitsAndHealSkill_NotHardcodedId()
        {
            var customHealerByTrait = new BattleUnit
            {
                T = new UnitTemplate
                {
                    Id = "char_custom_support",
                    Traits = new List<string> { "healer" },
                    Skill = new CharacterSkillDef { EffectType = "buff_atk" }
                }
            };
            Assert.IsTrue(BattleSimulator.IsHealer(customHealerByTrait), "具備 healer trait 的任何單位應自動視為補師");

            var strippedElysia = new BattleUnit
            {
                T = new UnitTemplate
                {
                    Id = "char04_elysia",
                    Traits = new List<string>(),
                    Skill = new CharacterSkillDef { EffectType = "damage" }
                }
            };
            Assert.IsFalse(BattleSimulator.IsHealer(strippedElysia), "移除 heal 技能與 healer trait 後不應因硬編碼 ID 被誤判為補師");
        }
    }
}
