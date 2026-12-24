
using System;
using KingdomIdle.Combat;
using Protocol.Message.Dto;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.KingdomArmy;
using KingdomIdle.MageTower;
using Scripts.Core;
using UnityEngine;

namespace KingdomIdle.Raid
{
    [Serializable]
    public sealed class CrownRaidResult
    {
        public long Damage, Dps, TowerDamage, Healing, Shielding;
        public float Elapsed;
        public bool Wiped;
        public long[] MemberDamage = new long[3];
        public float[] DownAt = { -1, -1, -1 };
    }

    // Practice is independent of the main-stage battle, wallet and encounter RNG.
    internal sealed class RaidLineup
    {
        // 서버 재현에서 지원하는 두 전직 스킬. 수치와 연출은 배정된 스킬에서 읽는다.
        internal const int IronWill = 1020, EnergyPulse = 1021;

        internal readonly struct Member
        {
            public readonly JobData Job;
            public readonly SkillAction Projectile, Pulse;
            public readonly Effect Protection;
            public readonly PlayerSkillSO Special;
            public readonly long Health, Attack;
            public readonly decimal Direct, Basic, Reduction;

            public Member(JobData job, long health, long attack, decimal direct, decimal basic, decimal reduction)
            {
                Job = job;
                Projectile = Array.Find(job.basicSkill.actions, a => a.delivery == Delivery.Projectile);
                Special = Array.Find(job.skills, s => s != null && s.SkillId is IronWill or EnergyPulse);
                Pulse = null;
                Protection = null;
                if (Special != null)
                {
                    // 편집기에서 행동과 효과를 재정렬해도 같은 보호막과 파동을 사용한다.
                    foreach (var action in Special.actions)
                    foreach (var effect in action.effects)
                    {
                        if (Special.SkillId == EnergyPulse && effect.kind == SkillEffectKind.Damage) Pulse = action;
                        if (Special.SkillId == IronWill && effect.kind == SkillEffectKind.Status &&
                            effect.status.status == StatusType.Shield) Protection = effect;
                    }
                    if (Special.SkillId == IronWill ? Protection == null : Pulse == null)
                        throw new InvalidOperationException("레이드 전직 스킬의 효과를 확인해 주세요.");
                }
                Health = health;
                Attack = attack;
                Direct = direct;
                Basic = basic;
                Reduction = reduction;
            }
        }

        internal readonly struct Spell
        {
            public readonly MageTowerSkillSO Data;
            public readonly int Interval, Hits;
            public readonly long Power;
            public readonly bool Bloom;
            public Spell(MageTowerSkillSO data, float cooldown, int awaken, long power, bool bloom)
            {
                Data = data;
                Interval = RaidRun.Ticks(cooldown);
                Bloom = bloom && data.SupportsBloom;
                Hits = MageSkillRules.HitCount(data, awaken, Bloom);
                Power = power;
            }
        }

        public readonly Member[] Party = new Member[3];
        public GameObject Missile, Pulse;
        public readonly List<Spell> Spells = new(RealmProgression.RaidSkillSlots);

        public static RaidLineup Capture(RealmPresetDTO preset = null)
        {
            var players = UserManager.Instance?.GetPlayers();
            var army = KingdomArmyManager.Instance;
            var jobs = army?.JobDB;
            if (players == null || players.Count < 3 || jobs == null ||
                preset != null && !RealmProgression.ValidPreset(preset, true))
                throw new InvalidOperationException("왕국군 편성을 불러오지 못했습니다.");
            var state = LocalProgression.State;
            var setup = new RaidLineup();
            decimal Relic(int id) => preset == null ? RealmProgression.Relic(id) :
                RealmProgression.Relic(state.Realm, id, preset.Relics);
            var formation = new JobData[setup.Party.Length];
            for (int i = 0; i < formation.Length; i++)
            {
                if (players[i] == null) throw new InvalidOperationException("왕국군 정보가 없습니다.");
                var name = preset == null ? players[i].playerStatus.JobName : UserManager.JobName((ulong)preset.Jobs[i]);
                formation[i] = jobs.GetJob(name);
                if (!JobData.IsAvailable(name) || formation[i] == null || formation[i].basicSkill == null)
                    throw new InvalidOperationException("직업 정보를 확인해 주세요.");
            }
            long partyAttack = 0;
            for (int i = 0; i < formation.Length; i++)
            {
                var job = formation[i];
                var stats = players[i].Combatant.Stats.Profile;
                if (preset != null)
                {
                    EquipmentInstance weapon = null;
                    bool instances = EquipmentManager.IsInstanceInventory;
                    var item = instances ? (preset.Equipment[i] == 0 ? null : state.Equipment.Find(e => e.ServerInstanceId == preset.Equipment[i]))
                        : state.Equipment.Find(e => e.Player == i);
                    var data = item == null ? null : army.EquipDB?.GetEquipmentByCode(item.Code);
                    if (data != null && data.IsAllowedForJob(job.jobName))
                        weapon = new EquipmentInstance(data, item.Id) { enhancementLevel = item.Level };
                    else if (instances && preset.Equipment[i] > 0)
                        throw new InvalidOperationException("무기 장착 조건을 확인해 주세요.");
                    var input = new CombatStatInput
                    {
                        EquipmentAttack = weapon?.GetFinalAtk() ?? 0, EquipmentHealth = weapon?.GetFinalMaxHP() ?? 0,
                        HealthLevel = state.HealthLevel, AttackLevel = state.AttackLevel,
                        AccountLevel = state.AccountLevel, ReincarnationLevel = state.ReincarnationLevel,
                        Relics = (Relic(0), Relic(1), Relic(5))
                    };
                    PlayerStatus.SetJobInput(ref input, job);
                    stats = PartyPassiveEffectController.Preview(null, input, formation, i);
                }
                partyAttack += stats.Attack;
                var member = new Member(job, stats.MaxHP, stats.Attack, Relic(2), 0m, Relic(10));
                setup.Party[i] = member;
                if (member.Projectile != null) setup.Missile = member.Projectile.prefab;
                if (member.Pulse != null) setup.Pulse = member.Pulse.prefab;
            }
            var tower = MageTowerManager.Instance;
            if (tower == null) return setup;
            for (int slot = 0; slot < RealmProgression.RaidSkillSlots; slot++)
            {
                int id = preset == null ? tower.GetEquippedSkillId(slot) : preset.Skills[slot];
                if (!MageSkillRules.IsAvailable(id) || !tower.IsOwned(id) || setup.Spells.Exists(s => s.Data.id == id)) continue;
                var skill = tower.GetSkillById(id);
                if (skill == null) continue;
                int awaken = tower.GetAwakeningLevel(id);
                long power = MageSkillRules.Power(skill, tower.GetEnhanceLevel(id), awaken, partyAttack);
                power = BalanceMath.Round(power * (1m + Relic(skill.IsHealing ? 5 : 4)));
                setup.Spells.Add(new Spell(skill, tower.GetEffectiveCooldown(id), awaken, power, tower.IsBloomEnabled(id)));
            }
            return setup;
        }
    }

    internal enum RaidCue { Melee, Launch, Magic, Shield, Pulse, Claw, Breath, Eruption, Heal, Spell, Star, Warning, HealSecondary }
    internal enum RaidMove { Idle, Run, Attack, Protect, Pulse, Dead }

    internal sealed class RaidRun
    {
        public const int Rate = 60, Limit = Rate * 60, LavaWarning = 105;
        public const float Unit = 37f, LavaRadius = 33f, Depth = .65f, ContactX = 168, LaneY = 423;
        public static readonly Vector2 Chest = new(220, 348);
        public static readonly int[] Claws = { 6, 14, 34, 44, 54 };
        public static readonly int[] Breaths = { 24, 48, 57 };
        public static readonly int[] Eruptions = { 10, 19, 30, 39, 52 };
        public static int Ticks(float seconds) => Mathf.Max(1, Mathf.RoundToInt(seconds * Rate));

        internal readonly struct Effect
        {
            public readonly RaidCue Cue;
            public readonly int Time, Source, Life;
            public readonly Vector2 At;
            public readonly long Amount;
            public Effect(RaidCue cue, int time, int source, Vector2 at, int life, long amount)
            { Cue = cue; Time = time; Source = source; At = at; Life = life; Amount = amount; }
        }

        internal sealed class Soldier
        {
            public readonly RaidLineup.Member Member;
            public readonly int Index, Cooldown, Swing, Contact;
            public readonly bool Ranged;
            public readonly float Range, Step;
            public PlayerSkillSO Special => Member.Special;
            public readonly long BasicDamage;
            public long Hp, Shield;
            public int AttackAt, SkillAt, AbsorbUntil, FlashUntil, StrikeAt = -1, MissileAt = -1;
            public int MotionAt, MotionDuration, SidestepUntil, BackUntil;
            public RaidMove Motion;
            public Vector2 Position, Preferred, Safe;
            public bool Alive => Hp > 0;
            public float Distance => DistanceFrom(Position);

            public Soldier(int index, RaidLineup.Member member)
            {
                Member = member;
                Index = index;
                Hp = member.Health;
                var job = member.Job;
                var basic = job.basicSkill;
                Ranged = member.Projectile != null;
                Range = basic.range * Unit;
                Step = job.movSpeed * Unit / Rate;
                Position = new Vector2(24 + index * 7, LaneY + (index - 1) * 44);
                Preferred = new Vector2(ContactX - Range * (Ranged ? .82f : .72f), LaneY + (index - 1) * (Ranged ? 43 : 34));
                Safe = Preferred;
                BasicDamage = BalanceMath.Damage(BalanceMath.Damage(member.Attack, SkillPower.Units(basic)),
                    1m + member.Direct + member.Basic);
                float length = .75f;
                float contact = .56f;
                if (job.animatorController != null)
                {
                    foreach (var clip in job.animatorController.animationClips)
                    {
                        if (clip == null || clip.name != "Attack_Anim") continue;
                        length = Mathf.Max(.01f, clip.length);
                        foreach (var e in clip.events)
                            if (e.functionName == (Ranged ? "OnProjectileRelease" : "OnAttackHit"))
                            { contact = Mathf.Clamp01(e.time / length); break; }
                        break;
                    }
                }
                var timing = Player.CalculateSkillTiming(basic.baseCooldown, length);
                Swing = Ticks(timing.AnimationDuration);
                Contact = Mathf.Clamp(Mathf.RoundToInt(Swing * contact), 1, Swing);
                Cooldown = Ticks(timing.EffectiveInterval);
            }

            public static float DistanceFrom(Vector2 point)
            {
                // Dragon feet span several lanes, so range is measured to its front edge rather than its centre.
                float dy = Mathf.Max(0, Mathf.Abs(point.y - LaneY) - 26f) / Depth;
                return Mathf.Sqrt((ContactX - point.x) * (ContactX - point.x) + dy * dy);
            }

            public void Pose(RaidMove next, int now, int duration = 0)
            {
                if (next == Motion && duration == 0) return;
                Motion = next;
                MotionAt = now;
                MotionDuration = duration;
            }
        }

        internal sealed class Cast
        {
            public RaidLineup.Spell Spell;
            public int Ready, Next, Remaining, Total, Strike, Launch, Launched;
            public Vector2[] Stars;
            public Vector2 Centre;
            public bool Active => Remaining > 0;
        }

        public readonly Soldier[] Party = new Soldier[3];
        public readonly Cast[] Tower;
        public readonly Vector2[] Pools = new Vector2[6];
        public readonly CrownRaidResult Result = new();
        public readonly List<Effect> Effects = new(48);
        public int Clock { get; private set; }
        public int Target { get; private set; } = -1;
        public int Taunt { get; private set; } = -1;
        public int LavaAt { get; private set; } = -1000;
        public int ShakeAt { get; private set; } = -1000;
        public bool LightShake;
        public int DragonHitAt { get; private set; } = -1000;
        public int ClawHits, BreathTicks, LavaWaves, Missiles, Impacts, Dodges, RangedLavaHits;
        public bool Over => Clock >= Limit || Result.Wiped;
        private uint _seed = 0xBCD3417;
        private int _nextCast;
        private double _fraction;
        public Action<RaidCue, int> Sound;

        public RaidRun(RaidLineup setup)
        {
            for (int i = 0; i < Party.Length; i++) Party[i] = new Soldier(i, setup.Party[i]);
            Tower = new Cast[setup.Spells.Count];
            for (int i = 0; i < Tower.Length; i++)
                Tower[i] = new Cast { Spell = setup.Spells[i], Ready = 12 + 17 * i };
        }

        public void Advance(double seconds)
        {
            _fraction += seconds * Rate;
            int steps = (int)Math.Floor(_fraction + .000001);
            _fraction -= steps;
            for (int i = 0; i < steps && !Over; i++) Tick();
        }

        private void Tick()
        {
            for (int i = Effects.Count - 1; i >= 0; i--)
                if (Clock - Effects[i].Time >= Effects[i].Life) Effects.RemoveAt(i);
            if (Taunt >= 0 && !Party[Taunt].Alive) Taunt = -1;
            foreach (var soldier in Party)
                if (Clock >= soldier.AbsorbUntil) soldier.Shield = 0;
            Dragon();
            Result.Wiped = !Party[0].Alive && !Party[1].Alive && !Party[2].Alive;
            if (!Result.Wiped)
            {
                foreach (var soldier in Party) SoldierTurn(soldier);
                TowerTurn();
                Clock++;
            }
            if (Over)
            {
                Result.Elapsed = Clock / (float)Rate;
                Result.Dps = BalanceMath.Round(Result.Damage / 60m);
            }
        }

        private void Cue(RaidCue cue, int id, Vector2 point, int life, long amount = 0)
        {
            Effects.Add(new Effect(cue, Clock, id, point, life, amount));
            Sound?.Invoke(cue, id);
        }

        private int Closest()
        {
            if (Taunt >= 0 && Party[Taunt].Alive) return Taunt;
            int target = -1;
            float best = float.MaxValue;
            foreach (var soldier in Party)
            {
                if (!soldier.Alive || soldier.Distance >= best) continue;
                best = soldier.Distance;
                target = soldier.Index;
            }
            return target;
        }

        private void Dragon()
        {
            foreach (int time in Claws)
            {
                int delta = time * Rate - Clock;
                if (delta == 36)
                {
                    Target = Closest();
                    Cue(RaidCue.Warning, Target, Party[Target].Position, 36);
                }
                if (delta != 0) continue;
                if (Target < 0 || !Party[Target].Alive) Target = Closest();
                Harm(Party[Target], 120, RaidCue.Claw);
                Target = -1;
                ClawHits++;
                ShakeAt = Clock;
                LightShake = false;
            }
            foreach (int time in Breaths)
            {
                int age = Clock - time * Rate;
                if (age == -90) Cue(RaidCue.Warning, -1, Chest, 90);
                if (age != 0 && age != Rate && age != 2 * Rate) continue;
                foreach (var soldier in Party)
                    if (soldier.Alive) Harm(soldier, 35, RaidCue.Breath);
                BreathTicks++;
                ShakeAt = Clock;
                LightShake = false;
            }
            foreach (int time in Eruptions)
            {
                int delta = time * Rate - Clock;
                if (delta == LavaWarning)
                {
                    LavaAt = time * Rate;
                    // Lock positions once. The warning, navigation and hit tests use the same ellipses.
                    for (int i = 0; i < Party.Length; i++)
                        Pools[i] = Party[i].Alive ? Party[i].Position : new Vector2(35 + i * 37, 380 + 40 * i);
                    Pools[3] = new Vector2(86 + 19 * (time % 3), 390 + 20 * (time % 5));
                    // Two outlying strikes close alternate escape routes, leaving the opposite side open.
                    bool left = (time & 1) == 0;
                    Pools[4] = new Vector2(left ? 26 : 132, 370);
                    Pools[5] = new Vector2(left ? 141 : 32, 489);
                    foreach (var soldier in Party) if (soldier.Alive) Evade(soldier);
                    Cue(RaidCue.Warning, -2, Pools[3], LavaWarning);
                }
                if (delta != 0) continue;
                LavaWaves++;
                ShakeAt = Clock;
                LightShake = false;
                foreach (var soldier in Party)
                {
                    if (!soldier.Alive) continue;
                    if (Clearance(soldier.Position) > LavaRadius) { if (soldier.Ranged) Dodges++; continue; }
                    if (soldier.Ranged) RangedLavaHits++;
                    Harm(soldier, 48, RaidCue.Eruption);
                }
            }
        }

        private float Clearance(Vector2 point)
        {
            float best = float.MaxValue;
            foreach (var pool in Pools)
            {
                var d = point - pool;
                d.y /= Depth;
                best = Mathf.Min(best, d.sqrMagnitude);
            }
            return Mathf.Sqrt(best);
        }

        private void Evade(Soldier soldier)
        {
            var origin = soldier.Position;
            float loss = float.MaxValue;
            soldier.Safe = origin;
            for (int y = 374; y <= 486; y += 8)
            for (int x = 22; x <= 150; x += 8)
            {
                var point = new Vector2(x, y);
                float range = Soldier.DistanceFrom(point);
                // Do not cross through a neighbouring lane to reach a distant opening.
                // A frontliner holds position when there is no unoccupied spot within striking range.
                if (!soldier.Ranged && (range > soldier.Range || Mathf.Abs(point.y - soldier.Preferred.y) > 30f)) continue;
                float margin = Clearance(point);
                if (margin <= LavaRadius + 4) continue;
                float distance = Vector2.Distance(point, origin);
                float cost = distance + Mathf.Max(0, range - soldier.Range) * 1.8f +
                    Mathf.Abs(range - soldier.Range * .8f) * .2f + Mathf.Abs(point.y - soldier.Preferred.y) * .35f;
                foreach (var other in Party)
                    if (other != soldier && other.Alive && Vector2.Distance(other.Index < soldier.Index ? other.Safe : other.Position, point) < 30f)
                        cost = float.PositiveInfinity;
                if (cost >= loss) continue;
                loss = cost;
                soldier.Safe = point;
            }
            soldier.SidestepUntil = LavaAt + 20;
        }

        private void Harm(Soldier soldier, int raw, RaidCue kind)
        {
            long hit = BalanceMath.Damage(raw, 1m - soldier.Member.Reduction);
            long absorb = Math.Min(soldier.Shield, hit);
            soldier.Shield -= absorb;
            Result.Shielding += absorb;
            long lost = Math.Min(soldier.Hp, hit - absorb);
            soldier.Hp -= lost;
            soldier.FlashUntil = Clock + 9;
            Cue(kind, soldier.Index, soldier.Position, 29, lost);
            if (soldier.Alive) return;
            soldier.Pose(RaidMove.Dead, Clock);
            Result.DownAt[soldier.Index] = Clock / (float)Rate;
            if (Taunt == soldier.Index) Taunt = -1;
        }
        private void Deal(int member, long amount, RaidCue cue, Vector2 at, int spell = -1)
        {
            // At the exact end boundary no tick or travelling projectile can score.
            if (Clock >= Limit || Result.Wiped || amount <= 0) return;
            Result.Damage = checked(Result.Damage + amount);
            if (member >= 0) Result.MemberDamage[member] += amount;
            else Result.TowerDamage += amount;
            DragonHitAt = Clock;
            Cue(cue, member < 0 ? spell : member, at, 27, amount);
        }

        private void SoldierTurn(Soldier unit)
        {
            if (unit.MissileAt == Clock)
            {
                unit.MissileAt = -1;
                Impacts++;
                Deal(unit.Index, unit.BasicDamage, RaidCue.Magic, Chest + new Vector2(0, unit.Index * 7));
            }
            if (!unit.Alive) return;
            if (unit.StrikeAt == Clock)
            {
                unit.StrikeAt = -1;
                if (unit.Motion == RaidMove.Pulse)
                {
                    if (unit.Distance <= unit.Special.range * Unit)
                        Deal(unit.Index, BalanceMath.Damage(BalanceMath.Damage(unit.Member.Attack, SkillPower.Units(unit.Special)),
                            1m + unit.Member.Direct), RaidCue.Pulse, unit.Position);
                }
                else if (unit.Ranged)
                {
                    Vector2 start = unit.Position + new Vector2(11, -25);
                    int travel = Ticks(Vector2.Distance(start, Chest) / (Unit * unit.Member.Projectile.speed));
                    unit.MissileAt = Clock + travel;
                    Missiles++;
                    Cue(RaidCue.Launch, unit.Index, start, travel);
                    // Retreat begins after the authored attack recovery and ends before the next cast.
                    unit.BackUntil = unit.MotionAt + unit.MotionDuration + Ticks(.23f);
                }
                else if (unit.Distance <= unit.Range + .01f)
                    Deal(unit.Index, unit.BasicDamage, RaidCue.Melee, new Vector2(ContactX + 2, unit.Position.y - 16));
            }

            bool danger = Clock < unit.SidestepUntil;
            bool casting = Clock < unit.MotionAt + unit.MotionDuration;
            bool dodging = danger && (unit.Safe - unit.Position).sqrMagnitude > 1;
            // Kiting can cancel recovery, but a soldier must hold its casting pose through release.
            if (casting && (!dodging || unit.StrikeAt > Clock || unit.Motion == RaidMove.Protect)) return;
            Vector2 goal = danger ? unit.Safe : unit.Preferred;
            if (!danger && unit.Ranged && Clock < unit.BackUntil)
                goal = new Vector2(Mathf.Max(22, unit.Preferred.x - 18), unit.Preferred.y);
            Vector2 before = unit.Position;
            unit.Position = Vector2.MoveTowards(before, goal, unit.Step);
            bool moving = (before - unit.Position).sqrMagnitude > .001f;
            unit.Pose(moving ? RaidMove.Run : RaidMove.Idle, Clock);
            if (dodging || (moving && unit.Distance > unit.Range) || Clock < unit.BackUntil) return;

            var special = unit.Special;
            if (special != null && Clock >= unit.SkillAt && unit.Distance <= special.range * Unit)
            {
                if (special.SkillId == RaidLineup.IronWill)
                {
                    var shield = unit.Member.Protection;
                    unit.Pose(RaidMove.Protect, Clock, Ticks(special.animationDuration));
                    unit.SkillAt = Clock + Ticks(special.baseCooldown);
                    unit.Shield = BalanceMath.Floor(unit.Member.Health * (decimal)shield.actions[0].value / 100m);
                    unit.AbsorbUntil = Clock + Ticks(shield.duration);
                    if (Taunt < 0) Taunt = unit.Index;
                    Cue(RaidCue.Shield, unit.Index, unit.Position, 35);
                    return;
                }
                if (special.SkillId == RaidLineup.EnergyPulse)
                {
                    unit.SkillAt = Clock + Ticks(special.baseCooldown);
                    unit.Pose(RaidMove.Pulse, Clock, Ticks(special.animationDuration));
                    unit.StrikeAt = Clock + Ticks(unit.Member.Pulse.delay);
                    return;
                }
            }
            if (Clock < unit.AttackAt || unit.Distance > unit.Range || (moving && !danger)) return;
            unit.Pose(RaidMove.Attack, Clock, unit.Swing);
            unit.AttackAt = Clock + unit.Cooldown;
            unit.StrikeAt = Clock + unit.Contact;
        }

        private Soldier Lowest(Vector2 centre, float radius, Soldier exclude = null, double best = 1)
        {
            Soldier result = null;
            foreach (var soldier in Party)
            {
                if (soldier == exclude || !soldier.Alive || Vector2.Distance(centre, soldier.Position) > radius) continue;
                double hp = (double)soldier.Hp / soldier.Member.Health;
                if (hp < best) { best = hp; result = soldier; }
            }
            return result;
        }

        private void TowerTurn()
        {
            for (int i = 0; i < Tower.Length; i++)
            {
                Cast cast = Tower[i];
                var spell = cast.Spell;
                var data = spell.Data;
                if (!cast.Active && Clock >= cast.Ready && Clock >= _nextCast)
                {
                    var lowest = data.IsHealing ? Lowest(Vector2.zero, float.PositiveInfinity, best: MageSkillRules.AutoHealThreshold) : null;
                    if (data.IsHealing && lowest == null) continue;
                    cast.Centre = data.IsHealing ? lowest.Position : Chest;
                    cast.Ready = Clock + spell.Interval;
                    _nextCast = Clock + 15;
                    cast.Launched = cast.Strike = 0;
                    cast.Total = spell.Hits;
                    int windup = 7;
                    switch (data.spellKind)
                    {
                        case MageSpellKind.Lightning:
                            windup = spell.Bloom ? 120 : 10;
                            if (spell.Bloom) cast.Total = 1;
                            break;
                        case MageSpellKind.IceSpike:
                            windup = spell.Bloom ? 31 : 10;
                            if (spell.Bloom) cast.Total = 1;
                            break;
                        case MageSpellKind.ArcaneVolley:
                            windup = spell.Bloom ? 95 : 29;
                            if (spell.Bloom) cast.Total = 1 + Mathf.CeilToInt(data.bloomDuration / data.bloomTickInterval);
                            break;
                        case MageSpellKind.Sanctuary: windup = spell.Bloom ? Ticks(MageSkillRules.DawnWindup) : 19; break;
                        case MageSpellKind.StoneSeal: windup = 34; break;
                        case MageSpellKind.VoidRift: cast.Total++; windup = 9; break;
                    }
                    cast.Launch = Clock;
                    cast.Next = Clock + windup;
                    cast.Remaining = cast.Total;
                }
                if (!cast.Active) continue;
                if (data.spellKind == MageSpellKind.ArcaneVolley)
                {
                    if (spell.Bloom && Clock == cast.Launch)
                        Cue(RaidCue.Star, i, cast.Centre, 90);
                    else if (!spell.Bloom && cast.Launched < cast.Total &&
                        Clock == cast.Launch + cast.Launched * Ticks(data.tickInterval))
                    {
                        cast.Stars ??= new Vector2[cast.Total];
                        float r = Mathf.Sqrt(Sample()) * data.scatterRadius;
                        float angle = Sample() * Mathf.PI * 2;
                        Vector2 at = Chest + new Vector2(Mathf.Cos(angle), Depth * Mathf.Sin(angle)) * (r * Unit);
                        cast.Stars[cast.Launched++] = at;
                        Cue(RaidCue.Star, i, at, 29);
                    }
                }
                if (Clock != cast.Next) continue;
                cast.Remaining--;
                int strike = cast.Strike++;
                int period = data.spellKind switch
                {
                    MageSpellKind.StoneSeal => Ticks(.45f),
                    _ => Ticks(data.tickInterval)
                };
                decimal ratio = spell.Bloom ? (decimal)data.bloomPowerMultiplier : 1m;
                if (data.IsHealing)
                {
                    var patient = Lowest(cast.Centre, data.radius * Unit);
                    if (patient != null)
                    {
                        long actual = Math.Min(patient.Member.Health - patient.Hp, BalanceMath.Damage(spell.Power, ratio));
                        patient.Hp += actual;
                        Result.Healing += actual;
                        Cue(RaidCue.Heal, patient.Index, patient.Position, 34, actual);
                        if (spell.Bloom && Lowest(cast.Centre, data.radius * Unit, patient) is { } other)
                        {
                            long extra = Math.Min(other.Member.Health - other.Hp,
                                BalanceMath.Damage(spell.Power, (decimal)data.bloomAreaPowerMultiplier));
                            other.Hp += extra;
                            Result.Healing += extra;
                            Cue(RaidCue.HealSecondary, other.Index, other.Position, 26, extra);
                        }
                    }
                }
                else
                {
                    bool hit = true;
                    Vector2 at = Chest + new Vector2((strike % 3 - 1) * 11, -(strike % 2) * 13);
                    switch (data.spellKind)
                    {
                        case MageSpellKind.ArcaneVolley:
                            if (spell.Bloom)
                            {
                                if (strike > 0) ratio = (decimal)data.bloomAreaPowerMultiplier;
                                period = Ticks(data.bloomTickInterval);
                                if (strike == 0) { ShakeAt = Clock; LightShake = false; }
                            }
                            else
                            {
                                // Uniform area distribution. A large dragon body intercepts more stars, but misses never score.
                                at = cast.Stars[strike];
                                var offset = at - Chest;
                                offset.y /= Depth;
                                hit = offset.magnitude <= (data.radius + 1.25f) * Unit;
                            }
                            break;
                        case MageSpellKind.VoidRift:
                            if (cast.Remaining == 0) ratio = (decimal)data.secondaryPowerRatio;
                            break;
                        case MageSpellKind.Lightning:
                            ShakeAt = Clock;
                            LightShake = !spell.Bloom;
                            break;
                    }
                    if (hit)
                    {
                        long damage = BalanceMath.Damage(spell.Power, ratio);
                        // The live meteor rolls the impact and first ground tick separately on the same frame.
                        if (data.spellKind == MageSpellKind.ArcaneVolley && spell.Bloom && strike == 0 && cast.Remaining > 0)
                        {
                            damage += BalanceMath.Damage(spell.Power, (decimal)data.bloomAreaPowerMultiplier);
                            cast.Remaining--;
                            cast.Strike++;
                        }
                        Deal(-1, damage, RaidCue.Spell, at, i);
                    }
                    else Cue(RaidCue.Spell, i, at, 20);
                }
                cast.Next += period;
            }
        }

        // Local seed. Never read or advance the main battle's UnityEngine.Random sequence.
        private float Sample()
        {
            _seed ^= _seed << 13;
            _seed ^= _seed >> 17;
            _seed ^= _seed << 5;
            return (_seed & 0xFFFFFFu) / 16777216f;
        }
    }
}
