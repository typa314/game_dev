using System;
using System.Collections.Generic;
using System.Globalization;
using Game.Domain.MasterData;

namespace Game.Domain.Battle
{
    /// <summary>
    /// 決定性的推線戰鬥模擬（純 C#）。設計見 design/05_battle.md。
    /// 同一組 (BattleSetup, 指令序列) 一定得到同一個結果，所以可以用 BattleReport 回放和驗證。
    /// 表現層每一幀依經過時間呼叫 Step()，並讀取 Units / TickEvents 來繪製畫面。
    /// </summary>
    public sealed class BattleSimulator
    {
        private const long ContactSlackMilli = 20 * 1000;   // 雙方交錯時仍視為接觸的容許距離

        private readonly BattleSetup _setup;
        private readonly BattleRules _rules;
        private readonly int _tps;
        private readonly long _lengthMilli;
        private readonly List<BattleUnit> _units = new List<BattleUnit>();
        private readonly List<BattleCommand> _pending = new List<BattleCommand>();
        private readonly List<BattleCommand> _commandBuffer = new List<BattleCommand>();
        private readonly List<BattleUnit> _targetBuffer = new List<BattleUnit>();
        private readonly List<BattleEvent> _tickEvents = new List<BattleEvent>();
        private List<BattleCommand> _replay;                 // 回放模式：預先排定的指令（已依 tick 穩定排序）
        private int _replayIndex;
        private readonly List<WaveState> _waves = new List<WaveState>();
        private readonly bool[] _deployableSlots;
        private readonly int[] _cooldowns;
        private readonly int[] _skillCharges;
        private int _lastAllyBaseHpCrossed;
        private int _lastEnemyBaseHpCrossed;
        private int _nextUid = 1;

        public int Tick { get; private set; }
        public BattleOutcome Outcome { get; private set; }
        public long EnergyMilli { get; private set; }
        public int EnergyLevel { get; private set; }
        public int CannonChargeTicks { get; private set; }
        public int CannonFullTicks { get; private set; }
        public int AllyBaseLevel { get; private set; }
        public int AllyBaseHp { get; private set; }
        public int AllyBaseMaxHp { get; private set; }
        public int EnemyBaseHp { get; private set; }
        public int EnemyBaseMaxHp { get; private set; }
        public int EnemiesDefeated { get; private set; }
        public int Deploys { get; private set; }

        public IReadOnlyList<BattleUnit> Units { get { return _units; } }
        public List<BattleEvent> TickEvents { get; private set; }
        /// <summary>實際生效的指令（用來產生 BattleReport）。</summary>
        public List<BattleCommand> Recorded { get; private set; }
        public int TicksPerSecond { get { return _tps; } }
        public long LengthMilli { get { return _lengthMilli; } }
        public int EnergyMax { get { return _rules.EnergyMaxByLevel[EnergyLevel]; } }

        public BattleSimulator(BattleSetup setup)
        {
            _setup = setup;
            _rules = setup.Rules;
            _tps = _rules.TicksPerSecond;
            _lengthMilli = (long)setup.Stage.Length * 1000;
            _deployableSlots = new bool[setup.Team.Count];
            _cooldowns = new int[setup.Team.Count];
            _skillCharges = new int[setup.Team.Count];
            TickEvents = _tickEvents;
            Recorded = new List<BattleCommand>();

            AllyBaseLevel = Math.Max(1, setup.AllyBaseLevel);
            int resolvedAllyHp = setup.AllyBaseHpOverride > 0
                ? setup.AllyBaseHpOverride
                : (setup.Stage.AllyBaseHp > 0 ? setup.Stage.AllyBaseHp : _rules.DefaultAllyBaseHp);
            AllyBaseMaxHp = AllyBaseHp = resolvedAllyHp;
            EnemyBaseMaxHp = EnemyBaseHp = setup.Stage.EnemyBaseHp;
            EnergyMilli = (long)_rules.StartEnergy * 1000;
            CannonFullTicks = UnitTemplate.SecToTicks(_rules.CannonChargeSec, _tps);

            foreach (WaveDef w in setup.Stage.Waves) _waves.Add(new WaveState(w, _tps));
            var teamIds = new HashSet<string>(StringComparer.Ordinal);
            for (int slot = 0; slot < setup.Team.Count; slot++)
            {
                UnitTemplate member = setup.Team[slot];
                if (member == null || !teamIds.Add(member.Id)) continue;
                _deployableSlots[slot] = true;
                if (setup.DeployTeamAtStart && Deploys < _rules.MaxUnitsPerSide) DeployAlly(slot, member);
            }
        }

        // ---- 輸入 ----

        /// <summary>即時遊玩：在下一次 Step() 開頭套用。</summary>
        public void Enqueue(CommandType type, int slot = 0)
        {
            _pending.Add(new BattleCommand(-1, type, slot));
        }

        public bool CanDeploy(int slot)
        {
            if (slot < 0 || slot >= _deployableSlots.Length || !_deployableSlots[slot]) return false;
            UnitTemplate t = _setup.Team[slot];
            return _cooldowns[slot] == 0 && EnergyMilli >= (long)t.Cost * 1000
                && !HasAliveUnitInSlot(slot) && CountSide(Side.Ally) < _rules.MaxUnitsPerSide;
        }

        public int CooldownOf(int slot) { return (slot >= 0 && slot < _cooldowns.Length) ? _cooldowns[slot] : 0; }

        public int SkillChargeOf(int slot) { return (slot >= 0 && slot < _skillCharges.Length) ? _skillCharges[slot] : 0; }
        public int SkillFullTicksOf(int slot) { return (slot >= 0 && slot < _setup.Team.Count && _setup.Team[slot] != null) ? _setup.Team[slot].SkillChargeTicks : 0; }
        public bool HasAliveUnitInSlot(int slot)
        {
            if (slot < 0 || slot >= _setup.Team.Count) return false;
            for (int i = 0; i < _units.Count; i++)
            {
                BattleUnit u = _units[i];
                if (u.Alive && u.Side == Side.Ally && u.Slot == slot) return true;
            }
            return false;
        }
        public bool IsSkillReady(int slot)
        {
            if (slot < 0 || slot >= _setup.Team.Count) return false;
            UnitTemplate t = _setup.Team[slot];
            return t != null && t.Skill != null && t.SkillChargeTicks > 0
                && HasAliveUnitInSlot(slot)
                && _skillCharges[slot] >= t.SkillChargeTicks;
        }

        /// <summary>
        /// 單次點擊格子：若技能條已滿則釋放特殊技能，否則出兵。
        /// </summary>
        public void TapSlot(int slot)
        {
            if (IsSkillReady(slot)) Enqueue(CommandType.CastSkill, slot);
            else Enqueue(CommandType.Deploy, slot);
        }

        public int? EnergyUpgradeCost
        {
            get { return EnergyLevel < _rules.EnergyUpgradeCost.Count && EnergyLevel < _rules.EnergyMaxByLevel.Count - 1 ? _rules.EnergyUpgradeCost[EnergyLevel] : (int?)null; }
        }

        // ---- 推進 ----

        public void Step()
        {
            if (Outcome != BattleOutcome.Ongoing) return;
            _tickEvents.Clear();

            ApplyCommands();
            Regen();
            SpawnWaves();
            UpdateUnits();
            _units.RemoveAll(u => !u.Alive);
            ResetDeadSlotSkillCharges();
            CheckOutcome();
            Tick++;
        }

        private void ResetDeadSlotSkillCharges()
        {
            for (int i = 0; i < _skillCharges.Length; i++)
            {
                if (_skillCharges[i] > 0 && !HasAliveUnitInSlot(i))
                {
                    _skillCharges[i] = 0;
                }
            }
        }

        /// <summary>回放：從頭跑到結束，回傳結果。</summary>
        public static BattleResult Run(BattleSetup setup, IList<BattleCommand> commands)
        {
            // 用穩定排序保留同 tick 內的原始順序
            var ordered = new List<BattleCommand>(commands);
            var indexed = new List<KeyValuePair<int, BattleCommand>>();
            for (int i = 0; i < ordered.Count; i++) indexed.Add(new KeyValuePair<int, BattleCommand>(i, ordered[i]));
            indexed.Sort((a, b) => a.Value.Tick != b.Value.Tick ? a.Value.Tick.CompareTo(b.Value.Tick) : a.Key.CompareTo(b.Key));
            var sorted = new List<BattleCommand>();
            foreach (KeyValuePair<int, BattleCommand> kv in indexed) sorted.Add(kv.Value);

            var sim = new BattleSimulator(setup);
            sim._replay = sorted;
            while (sim.Outcome == BattleOutcome.Ongoing) sim.Step();
            return sim.Result();
        }

        public BattleResult Result()
        {
            return new BattleResult
            {
                Outcome = Outcome,
                Ticks = Tick,
                AllyBaseHp = AllyBaseHp,
                AllyBaseMaxHp = AllyBaseMaxHp,
                EnemiesDefeated = EnemiesDefeated,
                Deploys = Deploys,
            };
        }

        private void ApplyCommands()
        {
            _commandBuffer.Clear();
            if (_replay != null)
            {
                while (_replayIndex < _replay.Count && _replay[_replayIndex].Tick <= Tick)
                {
                    if (_replay[_replayIndex].Tick == Tick) _commandBuffer.Add(_replay[_replayIndex]);
                    _replayIndex++;
                }
            }
            _commandBuffer.AddRange(_pending);
            _pending.Clear();

            for (int i = 0; i < _commandBuffer.Count; i++)
            {
                BattleCommand c = _commandBuffer[i];
                // 不合法的指令（例如回放資料被竄改）直接忽略，不記錄
                if (TryApply(c)) Recorded.Add(new BattleCommand(Tick, c.Type, c.Slot));
            }
        }

        private bool TryApply(BattleCommand c)
        {
            switch (c.Type)
            {
                case CommandType.Deploy:
                {
                    if (!CanDeploy(c.Slot)) return false;
                    UnitTemplate t = _setup.Team[c.Slot];
                    EnergyMilli -= (long)t.Cost * 1000;
                    BattleUnit u = DeployAlly(c.Slot, t);
                    Emit(BattleEventType.Deploy, u, c.Slot);
                    return true;
                }
                case CommandType.UpgradeEnergy:
                {
                    int? cost = EnergyUpgradeCost;
                    if (cost == null || EnergyMilli < (long)cost.Value * 1000) return false;
                    EnergyMilli -= (long)cost.Value * 1000;
                    EnergyLevel++;
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.EnergyUp, Value = EnergyLevel });
                    return true;
                }
                case CommandType.FireCannon:
                {
                    if (CannonFullTicks <= 0 || CannonChargeTicks < CannonFullTicks) return false;
                    CannonChargeTicks = 0;
                    long reach = (long)_rules.CannonRange * 1000;
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.Cannon, X = reach });
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        Damage(e, _rules.CannonDamage, true);
                    }
                    return true;
                }
                case CommandType.CastSkill:
                {
                    if (!IsSkillReady(c.Slot)) return false;
                    UnitTemplate t = _setup.Team[c.Slot];
                    _skillCharges[c.Slot] = 0;
                    ExecuteSkill(t, c.Slot);
                    return true;
                }
            }
            return false;
        }

        private void Regen()
        {
            long max = (long)EnergyMax * 1000;
            long regen = (long)_rules.EnergyRegenPerSecByLevel[EnergyLevel] * 1000 / _tps;
            EnergyMilli = Math.Min(max, EnergyMilli + regen);
            for (int i = 0; i < _cooldowns.Length; i++) if (_cooldowns[i] > 0) _cooldowns[i]--;
            if (CannonChargeTicks < CannonFullTicks) CannonChargeTicks++;
            for (int i = 0; i < _skillCharges.Length; i++)
            {
                UnitTemplate t = _setup.Team[i];
                if (t == null || t.Skill == null || t.SkillChargeTicks <= 0)
                {
                    _skillCharges[i] = 0;
                    continue;
                }
                if (HasAliveUnitInSlot(i))
                {
                    if (_skillCharges[i] < t.SkillChargeTicks)
                        _skillCharges[i]++;
                }
                else
                {
                    _skillCharges[i] = 0;
                }
            }
        }

        private void SpawnWaves()
        {
            int pct = EnemyBaseMaxHp > 0 ? (int)((long)EnemyBaseHp * 100 / EnemyBaseMaxHp) : 0;
            foreach (WaveState w in _waves)
            {
                if (!w.Started)
                {
                    bool start;
                    if (w.Def.Trigger != null)
                    {
                        if (w.Def.Trigger.Type != "enemy_base_hp_below_pct")
                            throw new InvalidOperationException("unsupported wave trigger: " + w.Def.Trigger.Type);
                        start = pct < double.Parse(w.Def.Trigger.Value, CultureInfo.InvariantCulture);
                    }
                    else start = Tick >= w.StartTick;
                    if (!start) continue;
                    w.Started = true;
                    w.BurstStart = Tick;
                    w.NextTick = Tick;
                    w.Remaining = w.Def.Count;
                }

                if (w.Remaining == 0)
                {
                    if (w.RepeatTicks <= 0) continue;
                    if (Tick < w.BurstStart + w.RepeatTicks) continue;
                    w.BurstStart += w.RepeatTicks;
                    w.NextTick = Tick;
                    w.Remaining = w.Def.Count;
                }

                if (Tick < w.NextTick) continue;
                if (CountSide(Side.Enemy) >= _rules.MaxUnitsPerSide) continue; // 滿了就下一個 tick 再試

                UnitTemplate t;
                if (!_setup.EnemyTemplates.TryGetValue(w.Def.Enemy, out t))
                    throw new InvalidOperationException("enemy template missing: " + w.Def.Enemy);
                BattleUnit u = Spawn(Side.Enemy, t, _lengthMilli);
                Emit(BattleEventType.Spawn, u, 0);
                w.Remaining--;
                w.NextTick = Tick + Math.Max(1, w.IntervalTicks);
            }
        }

        private void UpdateUnits()
        {
            // _units 依 Uid 遞增排列（只會在尾端新增），迭代順序固定
            for (int i = 0; i < _units.Count; i++)
            {
                BattleUnit u = _units[i];
                if (!u.Alive) continue;

                // 狀態效果遞減與持續傷害
                if (u.AtkBuffTicks > 0) u.AtkBuffTicks--;
                if (u.SlowTicks > 0) u.SlowTicks--;
                if (Tick % 15 == 0)
                {
                    int dot = 0;
                    if (u.PoisonTicks > 0) dot += Math.Max(1, u.PoisonDmgPerSec / 2);
                    if (u.BurnTicks > 0) dot += Math.Max(1, u.BurnDmgPerSec / 2);
                    if (dot > 0) Damage(u, dot, false);
                    if (!u.Alive) continue;
                }
                if (u.PoisonTicks > 0) u.PoisonTicks--;
                if (u.BurnTicks > 0) u.BurnTicks--;

                if (u.AttackTimer > 0) u.AttackTimer--;
                if (u.StunTicks > 0) { u.StunTicks--; continue; }

                // 補師光環治癒：回血量與速度與角色能力綁定
                if (IsHealer(u))
                {
                    UpdateHealerAura(u);
                }

                bool baseInRange;
                FindTargets(u, _targetBuffer, out baseInRange);

                if (_targetBuffer.Count == 0 && !baseInRange)
                {
                    Move(u);
                    continue;
                }
                if (u.AttackTimer > 0) continue;

                u.AttackTimer = u.T.AttackIntervalTicks;
                if (_targetBuffer.Count > 0)
                {
                    if (u.T.Area)
                    {
                        for (int tIdx = 0; tIdx < _targetBuffer.Count; tIdx++)
                            Damage(_targetBuffer[tIdx], DamageAgainst(u, _targetBuffer[tIdx]), false);
                    }
                    else
                    {
                        Damage(_targetBuffer[0], DamageAgainst(u, _targetBuffer[0]), false);
                    }
                }
                else
                {
                    HitBase(u);
                }
            }
        }

        private void FindTargets(BattleUnit u, List<BattleUnit> targets, out bool baseInRange)
        {
            targets.Clear();
            BattleUnit nearest = null;
            long nearestDist = long.MaxValue;
            for (int i = 0; i < _units.Count; i++)
            {
                BattleUnit o = _units[i];
                if (!o.Alive || o.Side == u.Side) continue;
                long dist = u.Side == Side.Ally ? o.X - u.X : u.X - o.X;   // 往前方向的距離
                if (dist < -ContactSlackMilli || dist > u.T.RangeMilli) continue;
                if (u.T.Area) targets.Add(o);
                if (dist < nearestDist) { nearestDist = dist; nearest = o; }
            }
            if (!u.T.Area && nearest != null)
            {
                targets.Add(nearest);
            }
            long toBase = u.Side == Side.Ally ? _lengthMilli - u.X : u.X;
            baseInRange = toBase <= u.T.RangeMilli;
        }

        private void Move(BattleUnit u)
        {
            long speed = u.T.SpeedMilliPerTick;
            if (u.SlowTicks > 0 && u.SlowPct > 0)
            {
                speed = speed * Math.Max(10, 100 - u.SlowPct) / 100;
            }
            if (u.Side == Side.Ally) u.X = Math.Min(_lengthMilli, u.X + speed);
            else u.X = Math.Max(0, u.X - speed);
        }

        private static int DamageAgainst(BattleUnit attacker, BattleUnit target)
        {
            int dmg = attacker.T.Atk;
            if (attacker.AtkBuffTicks > 0 && attacker.AtkBuffPct > 0)
            {
                dmg = dmg * (100 + attacker.AtkBuffPct) / 100;
            }
            if (HasAntiTrait(attacker.T.Traits, target.T.Type)) dmg = dmg * 3 / 2;
            return dmg;
        }

        private static bool HasAntiTrait(List<string> traits, string targetType)
        {
            if (traits == null || traits.Count == 0 || string.IsNullOrEmpty(targetType)) return false;
            string needle;
            switch (targetType)
            {
                case "normal": needle = "anti_normal"; break;
                case "flying": needle = "anti_flying"; break;
                case "armored": needle = "anti_armored"; break;
                case "ranged": needle = "anti_ranged"; break;
                default: needle = "anti_" + targetType; break;
            }
            return traits.Contains(needle);
        }

        private void Damage(BattleUnit t, int dmg, bool forceKnockback)
        {
            if (!t.Alive) return;
            t.Hp -= dmg;
            Emit(BattleEventType.Hit, t, dmg);
            if (t.Hp <= 0)
            {
                t.Hp = 0;
                t.Alive = false;
                if (t.Side == Side.Enemy) EnemiesDefeated++;
                Emit(BattleEventType.Death, t, 0);
                return;
            }
            bool knock = forceKnockback;
            if (t.T.Knockbacks > 0)
            {
                int crossed = (int)((long)(t.T.Hp - t.Hp) * t.T.Knockbacks / t.T.Hp);
                if (crossed > t.KnockbacksTaken) { t.KnockbacksTaken = crossed; knock = true; }
            }
            if (knock) Knockback(t);
        }

        private void Knockback(BattleUnit t)
        {
            long d = (long)_rules.KnockbackDistance * 1000;
            t.X = t.Side == Side.Ally ? Math.Max(0, t.X - d) : Math.Min(_lengthMilli, t.X + d);
            t.StunTicks = _tps / 2;
            t.AttackTimer = t.T.AttackIntervalTicks;
            Emit(BattleEventType.Knockback, t, 0);
        }

        private void HitBase(BattleUnit u)
        {
            Side targetSide = u.Side == Side.Ally ? Side.Enemy : Side.Ally;
            List<string> traits = targetSide == Side.Enemy ? _setup.Stage.EnemyBaseTraits : _setup.Stage.AllyBaseTraits;

            if (traits != null && traits.Count > 0)
            {
                // 傷害類型免疫檢查
                if (traits.Contains("immune_ranged") && u.T.RangeMilli > 150 * 1000)
                {
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseImmune, Uid = u.Uid, Side = targetSide, X = u.X });
                    return;
                }
                if (traits.Contains("immune_area") && u.T.Area)
                {
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseImmune, Uid = u.Uid, Side = targetSide, X = u.X });
                    return;
                }
                if (traits.Contains("immune_single") && !u.T.Area)
                {
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseImmune, Uid = u.Uid, Side = targetSide, X = u.X });
                    return;
                }
            }

            int prevHp = targetSide == Side.Enemy ? EnemyBaseHp : AllyBaseHp;
            int maxHp = targetSide == Side.Enemy ? EnemyBaseMaxHp : AllyBaseMaxHp;
            int dmg = u.T.Atk;
            if (u.AtkBuffTicks > 0 && u.AtkBuffPct > 0)
            {
                dmg = dmg * (100 + u.AtkBuffPct) / 100;
            }

            if (u.Side == Side.Ally) EnemyBaseHp = Math.Max(0, EnemyBaseHp - dmg);
            else AllyBaseHp = Math.Max(0, AllyBaseHp - dmg);

            TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseHit, Uid = u.Uid, Side = u.Side, X = u.X, Value = dmg });

            // 主堡控場反擊 (Base CC: 每損失 20% 血量爆發一次衝擊波震退敵軍)
            if (traits != null && traits.Count > 0 && maxHp > 0)
            {
                int curHp = targetSide == Side.Enemy ? EnemyBaseHp : AllyBaseHp;
                if (traits.Contains("shockwave_on_hp_loss"))
                {
                    int crossed = (maxHp - curHp) * 5 / maxHp;
                    if (targetSide == Side.Enemy)
                    {
                        if (crossed > _lastEnemyBaseHpCrossed)
                        {
                            _lastEnemyBaseHpCrossed = crossed;
                            TriggerBaseShockwave(Side.Enemy);
                        }
                    }
                    else
                    {
                        if (crossed > _lastAllyBaseHpCrossed)
                        {
                            _lastAllyBaseHpCrossed = crossed;
                            TriggerBaseShockwave(Side.Ally);
                        }
                    }
                }
            }
        }

        private void TriggerBaseShockwave(Side baseSide)
        {
            long baseX = baseSide == Side.Enemy ? _lengthMilli : 0;
            long waveReach = 600 * 1000;
            TickEvents.Add(new BattleEvent { Type = BattleEventType.BaseShockwave, Side = baseSide, X = baseX });

            foreach (BattleUnit u in _units)
            {
                if (!u.Alive || u.Side == baseSide) continue;
                long dist = baseSide == Side.Enemy ? _lengthMilli - u.X : u.X;
                if (dist <= waveReach)
                {
                    Knockback(u);
                    u.StunTicks = Math.Max(u.StunTicks, _tps * 1);
                }
            }
        }

        private void ExecuteSkill(UnitTemplate t, int slot)
        {
            CharacterSkillDef sk = t.Skill;
            if (sk == null) return;

            long casterX = 0;
            int casterUid = 0;
            for (int i = 0; i < _units.Count; i++)
            {
                BattleUnit u = _units[i];
                if (u.Alive && u.Side == Side.Ally && u.Slot == slot && u.X >= casterX)
                {
                    casterX = u.X;
                    casterUid = u.Uid;
                }
            }
            TickEvents.Add(new BattleEvent { Type = BattleEventType.SkillCast, Uid = casterUid, Side = Side.Ally, X = casterX, Value = slot });

            switch (sk.EffectType)
            {
                case "cannon":
                {
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    TickEvents.Add(new BattleEvent { Type = BattleEventType.Cannon, X = reach, Value = sk.Value });
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        Damage(e, sk.Value, true);
                    }
                    break;
                }
                case "heal":
                {
                    foreach (BattleUnit a in _units)
                    {
                        if (!a.Alive || a.Side != Side.Ally) continue;
                        int before = a.Hp;
                        a.Hp = Math.Min(a.T.Hp, a.Hp + sk.Value);
                        a.SlowTicks = 0;
                        a.PoisonTicks = 0;
                        a.BurnTicks = 0;
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.Heal, Effect = BattleEffect.Heal, Uid = a.Uid, Side = Side.Ally, X = a.X, Value = a.Hp - before });
                    }
                    break;
                }
                case "buff_atk":
                {
                    int durTicks = UnitTemplate.SecToTicks(sk.DurationSec > 0 ? sk.DurationSec : 6.0, _tps);
                    foreach (BattleUnit a in _units)
                    {
                        if (!a.Alive || a.Side != Side.Ally) continue;
                        a.AtkBuffTicks = durTicks;
                        a.AtkBuffPct = sk.Value;
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.StatusApply, Effect = BattleEffect.AttackUp, Uid = a.Uid, Side = Side.Ally, X = a.X, Value = sk.Value });
                    }
                    break;
                }
                case "slow":
                {
                    int durTicks = UnitTemplate.SecToTicks(sk.DurationSec > 0 ? sk.DurationSec : 6.0, _tps);
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        e.SlowTicks = durTicks;
                        e.SlowPct = sk.Value > 0 ? sk.Value : 50;
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.StatusApply, Effect = BattleEffect.Slow, Uid = e.Uid, Side = Side.Enemy, X = e.X, Value = e.SlowPct });
                    }
                    break;
                }
                case "poison":
                {
                    int durTicks = UnitTemplate.SecToTicks(sk.DurationSec > 0 ? sk.DurationSec : 6.0, _tps);
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        e.PoisonTicks = durTicks;
                        e.PoisonDmgPerSec = sk.Value > 0 ? sk.Value : 40;
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.StatusApply, Effect = BattleEffect.Poison, Uid = e.Uid, Side = Side.Enemy, X = e.X, Value = e.PoisonDmgPerSec });
                    }
                    break;
                }
                case "burn":
                {
                    int durTicks = UnitTemplate.SecToTicks(sk.DurationSec > 0 ? sk.DurationSec : 5.0, _tps);
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        Damage(e, sk.Value, false);
                        if (!e.Alive) continue;
                        e.BurnTicks = durTicks;
                        e.BurnDmgPerSec = Math.Max(10, sk.Value / 3);
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.StatusApply, Effect = BattleEffect.Burn, Uid = e.Uid, Side = Side.Enemy, X = e.X, Value = e.BurnDmgPerSec });
                    }
                    break;
                }
                case "stun":
                {
                    int durTicks = UnitTemplate.SecToTicks(sk.DurationSec > 0 ? sk.DurationSec : 3.0, _tps);
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        e.StunTicks = Math.Max(e.StunTicks, durTicks);
                        TickEvents.Add(new BattleEvent { Type = BattleEventType.StatusApply, Effect = BattleEffect.Stun, Uid = e.Uid, Side = Side.Enemy, X = e.X, Value = durTicks });
                    }
                    break;
                }
                default:
                {
                    long reach = sk.Range > 0 ? (long)sk.Range * 1000 : _lengthMilli;
                    foreach (BattleUnit e in _units)
                    {
                        if (!e.Alive || e.Side != Side.Enemy || e.X > reach) continue;
                        Damage(e, sk.Value, false);
                    }
                    break;
                }
            }
        }

        private void CheckOutcome()
        {
            if (EnemyBaseHp <= 0) { Outcome = BattleOutcome.Win; return; }
            if (AllyBaseHp <= 0) { Outcome = BattleOutcome.Lose; return; }
            int limit = _setup.Stage.TimeLimitSec > 0 ? UnitTemplate.SecToTicks(_setup.Stage.TimeLimitSec, _tps) : int.MaxValue;
            int hardCap = UnitTemplate.SecToTicks(_rules.MaxBattleSec, _tps);
            if (Tick + 1 >= Math.Min(limit, hardCap)) Outcome = BattleOutcome.Timeout;
        }

        public static bool IsHealer(BattleUnit u)
        {
            if (u == null || u.T == null) return false;
            if (u.T.Skill != null && string.Equals(u.T.Skill.EffectType, "heal", StringComparison.OrdinalIgnoreCase))
                return true;
            if (u.T.Traits != null && u.T.Traits.Contains("healer"))
                return true;
            return !string.IsNullOrEmpty(u.T.Id) && u.T.Id.IndexOf("healer", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void UpdateHealerAura(BattleUnit u)
        {
            if (u.T.AttackIntervalTicks <= 0 || u.T.Atk <= 0) return;

            if (u.HealTimer > 0) u.HealTimer--;
            if (u.HealTimer > 0) return;

            u.HealTimer = u.T.AttackIntervalTicks;
            int healAmount = u.T.Atk;
            if (u.AtkBuffTicks > 0 && u.AtkBuffPct > 0)
            {
                healAmount = healAmount * (100 + u.AtkBuffPct) / 100;
            }
            if (healAmount <= 0) return;

            long auraReach = u.T.RangeMilli > 0 ? u.T.RangeMilli : 120 * 1000;

            for (int j = 0; j < _units.Count; j++)
            {
                BattleUnit a = _units[j];
                if (!a.Alive || a.Side != u.Side) continue;
                if (Math.Abs(a.X - u.X) > auraReach) continue;
                if (a.Hp >= a.T.Hp) continue;

                int actual = Math.Min(healAmount, a.T.Hp - a.Hp);
                a.Hp += actual;
                TickEvents.Add(new BattleEvent { Type = BattleEventType.Heal, Uid = a.Uid, Side = u.Side, X = a.X, Value = actual });
            }
        }

        private BattleUnit DeployAlly(int slot, UnitTemplate template)
        {
            _cooldowns[slot] = template.CooldownTicks;
            Deploys++;
            return Spawn(Side.Ally, template, 0, slot);
        }

        private BattleUnit Spawn(Side side, UnitTemplate t, long x, int slot = -1)
        {
            var u = new BattleUnit { Uid = _nextUid++, Slot = slot, Side = side, T = t, X = x, Hp = t.Hp, HealTimer = t.AttackIntervalTicks };
            _units.Add(u);
            return u;
        }

        private int CountSide(Side side)
        {
            int n = 0;
            foreach (BattleUnit u in _units) if (u.Alive && u.Side == side) n++;
            return n;
        }

        private void Emit(BattleEventType type, BattleUnit u, int value)
        {
            TickEvents.Add(new BattleEvent { Type = type, Uid = u.Uid, Side = u.Side, X = u.X, Value = value });
        }

        private sealed class WaveState
        {
            public readonly WaveDef Def;
            public readonly int StartTick;
            public readonly int IntervalTicks;
            public readonly int RepeatTicks;
            public bool Started;
            public int BurstStart;
            public int NextTick;
            public int Remaining;

            public WaveState(WaveDef def, int tps)
            {
                Def = def;
                StartTick = UnitTemplate.SecToTicks(def.AtSec, tps);
                IntervalTicks = UnitTemplate.SecToTicks(def.IntervalSec, tps);
                RepeatTicks = UnitTemplate.SecToTicks(def.RepeatEverySec, tps);
            }
        }
    }
}
