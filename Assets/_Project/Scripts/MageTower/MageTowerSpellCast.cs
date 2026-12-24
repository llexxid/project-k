using System;
using System.Collections;
using System.Collections.Generic;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.UGUI;
using Scripts.Core;
using Scripts.Core.Manager;
using Scripts.Monster;
using UnityEngine;

namespace KingdomIdle.MageTower
{
    /// <summary>One cast owns immutable power/bloom/battle snapshots and pooled visual handles.</summary>
    internal sealed class MageTowerSpellCast : IDisposable
    {
        private readonly MageTowerManager _owner;
        private readonly MageTowerSkillSO _skill;
        private readonly string _battle;
        private readonly CombatSet _set;
        private readonly AttackSnapshot _attack;
        private readonly bool _bloom;
        private readonly Vector3 _initial;
        private readonly MonsterTarget _target;
        private readonly List<MonsterTarget> _targets = new(32);
        private readonly List<(PooledSpellVfx effect, int generation)> _visuals = new(24);
        private readonly List<Flight> _flights = new(4);
        private readonly List<Step> _steps = new();
        private readonly List<Vector3> _contacts = new();
        private bool _disposed;
        private float _finish;
        private float _cloudLift;

        private sealed class Step
        {
            public SkillAction Action;
            public int Count, Sent;
            public float Origin, End;
            public bool Started, Finished;
            public Vector3 Center;
            public MonsterTarget Target;
            public PooledSpellVfx Visual;
            public int Generation;
            public (StatusEffectDefinition definition, EffectContext context, bool dealsDamage)[] Status;
        }

        private struct Flight
        {
            public Step Step;
            public MonsterTarget Target;
            public Vector3 Start, End;
            public long LaunchedUs;
            public bool Landed, PlaySound;
            public PooledSpellVfx Visual;
            public int Generation;
        }

        public MageTowerSpellCast(MageTowerManager owner, MageTowerSkillSO skill, long power, int awakening,
            bool bloom, CombatSet set, Monster target, Vector3? position = null)
        {
            _owner = owner;
#if UNITY_EDITOR
            _preview = owner == null;
#endif
            _skill = skill;
            _set = set;
            bloom &= skill.SupportsBloom;
            _bloom = bloom;
            _attack = new AttackSnapshot(power, skill.Coefficient(bloom),
                (decimal)skill.CriticalChanceFor(bloom), (decimal)skill.criticalDamage);
            _battle = owner == null ? null : LocalProgression.State.ActiveBattleId;
            _target = new MonsterTarget(target);
            _initial = position ?? target.FootPosition;
            if (!position.HasValue && skill.TargetRadius(bloom) >= 1.4f &&
                skill.ActionsFor(bloom)[0].scatterRadius == 0)
            {
                var camera=MageTowerTargeting.ResolveCamera();
                if(camera!=null)
                {
                    float depth=Mathf.Abs(camera.transform.position.z);
                    float left=camera.ViewportToWorldPoint(new Vector3(.03f,0,depth)).x+1.8f;
                    float right=camera.ViewportToWorldPoint(new Vector3(.97f,0,depth)).x-1.8f;
                    _initial.x=left<=right?Mathf.Clamp(_initial.x,left,right):camera.transform.position.x;
                }
            }
            Collect(_initial, 20, _targets);
            int initialCount = _targets.Count;
            var schedule = new SkillExecution.Schedule(skill, bloom, awakening, initialCount);
            foreach (var action in skill.ActionsFor(bloom))
            {
                if (!SkillExecution.Matches(action, initialCount)) continue;
                int count = SkillExecution.Count(action, skill, awakening);
                float origin = schedule.Origin(action);
                var step = new Step
                {
                    Action = action, Count = count, Center = _initial, Origin = origin, Target = _target,
                    End = action.duration > 0 ? origin + action.duration :
                        action.continuous ? schedule.End : origin + SkillExecution.TimeAt(action, count)
                };
                for (int i = 0; i < action.effects.Length; i++)
                {
                    var effect = action.effects[i];
                    if (effect.kind != SkillEffectKind.Status) continue;
                    var status = effect.status.Capture(EffectSource.MageTower, skill.SkillId, effect, _attack, 0, out decimal strength);
                    step.Status ??= new (StatusEffectDefinition, EffectContext, bool)[action.effects.Length];
                    step.Status[i] = (status, new EffectContext(0, strength: strength, style: (int)effect.slowVisual),
                        Array.Exists(effect.actions, part => part.kind == EffectActionKind.Damage));
                }
                _steps.Add(step);
                _finish = Mathf.Max(_finish, step.End);
            }
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            MageSkillDiagnostics.Record(skill.id, "begin", target != null ? target.name : "ground", 0, bloom, _initial);
#endif
        }

        private bool Valid => !_disposed && _set.IsCurrent &&
            (_preview || _owner != null && StageManager.Instance?.CurrentRunState == eStageRunState.Running &&
             LocalProgression.State.ActiveBattleId == _battle);

        private readonly bool _preview;
#if UNITY_EDITOR
        public static IEnumerator Preview(MageTowerSkillSO skill, long power, int awakening, bool bloom, Monster target, Vector3 position)
        {
            using var cast = new MageTowerSpellCast(null, skill, power, awakening, bloom, CombatSet.Capture(), target, position);
            yield return cast.Run();
        }
#endif

        private static void Collect(Vector3 center, float radius, List<MonsterTarget> targets, bool ground = false, float groundAspect = .65f)
        {
            CombatMotion.CollectTargets(targets, CombatSet.Capture());
            var camera = MageTowerTargeting.ResolveCamera();
            int count = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                if (!target.Alive) continue;
                var delta = target.Monster.FootPosition - center;
                if (ground) delta.y /= groundAspect;
                if (delta.sqrMagnitude <= radius*radius && MageTowerTargeting.IsOnScreen(camera, target.Monster.transform.position))
                    targets[count++] = target;
            }
            targets.RemoveRange(count, targets.Count - count);
        }

        public static bool TryFindTarget(out Monster target) => TryFindTarget(null, out target);
        public static bool TryFindTarget(MageTowerSkillSO skill, out Monster target, bool bloom = false)
        {
            target = null;
            var camera = MageTowerTargeting.ResolveCamera(); if (camera == null) return false;
            float depth = Mathf.Abs(camera.transform.position.z);
            var center = camera.ViewportToWorldPoint(new Vector3(.5f, .5f, depth)); center.z = 0;
            float radius = Vector3.Distance(center, camera.ViewportToWorldPoint(new Vector3(1, 1, depth))) + 2;
            using var lease = UnityEngine.Pool.ListPool<MonsterTarget>.Get(out var candidates);
            Collect(center, radius, candidates);
            float distance = float.MaxValue; int cluster = -1;
            bool area = skill != null && skill.ActionsFor(bloom).Length > 0 &&
                skill.ActionsFor(bloom)[0].target == SkillTarget.Enemies && skill.ActionsFor(bloom)[0].speed == 0;
            float targetRadius = area ? skill.TargetRadius(bloom) : 0f;
            float targetRadiusSquared = targetRadius * targetRadius;
            foreach (var candidate in candidates)
            {
                float next = (candidate.Monster.FootPosition - center).sqrMagnitude;
                int neighbours = 0;
                if (area) foreach(var other in candidates)
                    if ((candidate.Monster.FootPosition-other.Monster.FootPosition).sqrMagnitude <= targetRadiusSquared) neighbours++;
                if (neighbours > cluster || (neighbours == cluster && next < distance)) { target = candidate.Monster; distance = next; cluster = neighbours; }
            }
            return target != null;
        }

        public static bool TryFindHealingPoint(out Vector3 point)
        {
            point = default;
            var players = UserManager.Instance?.GetPlayers(); if (players == null) return false;
            Player lowest = null; double ratio = MageSkillRules.AutoHealThreshold;
            foreach (var player in players)
            {
                if (player == null || player.playerStatus == null || player.Combatant.Health.IsDead) continue;
                double current = (double)player.Combatant.Health.CurrentHP / player.Combatant.Stats.Final.MaxHP;
                if (current < ratio) { lowest = player; ratio = current; }
            }
            if (lowest == null) return false;
            point = lowest.VfxFootPosition; return true;
        }

        private PooledSpellVfx Visual(GameObject prefab, Vector3 position, float lifetime, float scale = 1, Transform follow = null, Vector3 followOffset = default)
        {
            if (!Valid || prefab == null) return null;
            var effect = PooledSpellVfx.Spawn(prefab, position, lifetime, follow, followOffset, scale);
            if (effect != null) _visuals.Add((effect, effect.SpawnGen));
            return effect;
        }

        // 같은 시전이라도 명중한 대상과 타격마다 방어력과 치명타를 따로 판정한다.
        private bool Hit(in MonsterTarget target, decimal multiplier)
        {
            if (!Valid || !target.Alive || !target.Monster.AdvanceCombat() || !Valid || !target.Alive ||
                !MageTowerTargeting.IsOnScreen(MageTowerTargeting.ResolveCamera(), target.Monster.transform.position))
                return false;
            var hit = new AttackSnapshot(_attack.Power, multiplier, _attack.CriticalChance, _attack.CriticalDamage);
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            string name = target.Monster.name;
#endif
            bool survived = target.Monster.TakeHit(hit, out var result);
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            if (result.Damage > 0)
                MageSkillDiagnostics.Record(_skill.id, "damage", name, checked((long)result.Damage), _bloom, critical: result.IsCritical);
#endif
            return survived && Valid && target.Alive;
        }

        private void Sound(float gain, float pitch = 1f, string overrideName = null)
        {
            if (!Valid || !Enum.TryParse(overrideName ?? _skill.sfxName, out eSFXType sound)) return;
            Scripts.Core.SFXManager.Instance?.GetSFX(sound, _initial, Quaternion.identity, sfx =>
            {
                if (Valid) sfx.PlayOneShot(gain, pitch, SoundChannel.MageTower);
                else Scripts.Core.SFXManager.Instance?.DestroySFX(sfx);
            });
        }


        private void ImpactShake(float pixels, float duration)
        {
            if (!Valid || !GamePresentationSettings.ScreenShake) return;
            var camera = MageTowerTargeting.ResolveCamera();
            if (camera == null || camera.pixelHeight <= 0) return;
            // Reference-phone pixels scale with width; keep the HUD still and never
            // accumulate amplitudes across a lightning chain.
            float depth = camera.WorldToScreenPoint(_initial).z;
            if (depth <= 0) return;
            float pixelStep = Vector3.Distance(camera.ScreenToWorldPoint(new Vector3(0,0,depth)), camera.ScreenToWorldPoint(new Vector3(1,0,depth)));
            float magnitude = pixels * Mathf.Clamp(camera.pixelWidth / 1080f, .65f, 1.4f) * pixelStep;
            var shaker = camera.GetComponent<CameraShaker>() ?? camera.gameObject.AddComponent<CameraShaker>();
            shaker.Shake(duration, magnitude);
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            MageSkillDiagnostics.Record(_skill.id, "shake", "", 0, _bloom);
#endif
        }

        private Vector3 SpreadPoint(float radius)
        {
            Vector3 contact = _initial;
            if (_contacts.Count > 0)
            {
                float best = -1;
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    var candidate = _initial + (Vector3)(UnityEngine.Random.insideUnitCircle * radius);
                    float nearest = float.MaxValue;
                    foreach (var previous in _contacts) nearest = Mathf.Min(nearest, (candidate - previous).sqrMagnitude);
                    if (nearest > best) { best = nearest; contact = candidate; }
                    if (nearest >= .45f * .45f) break;
                }
            }
            _contacts.Add(contact);
            return contact;
        }

        public IEnumerator Run()
        {
            if (!Valid) yield break;
            long startUs = CombatMotion.NowUs;
            if (_steps.Count > 0 && _steps[0].Action.contactDelay <= 0) Sound(.42f);
            while (Valid)
            {
                long elapsedUs = CombatMotion.NowUs - startUs;
                float elapsed = elapsedUs / 1_000_000f;
                // 이미 날아간 투사체의 착점과 세대는 다음 발의 대상 선정과 무관하다.
                for (int i = 0; i < _flights.Count && Valid;)
                {
                    if (Advance(i, elapsedUs)) _flights.RemoveAt(i);
                    else i++;
                }
                bool waiting = false;
                foreach (var step in _steps)
                {
                    if (!Valid) yield break;
                    var a = step.Action;
                    if (elapsedUs < CombatMotion.DurationUs(step.Origin)) { waiting = true; continue; }
                    if (!step.Started) Begin(step);
                    if (a.delivery == Delivery.Area && a.speed > 0 && TryFindTarget(out var next))
                    {
                        step.Center = Vector3.MoveTowards(step.Center, next.FootPosition, a.speed * Time.deltaTime);
                        if (step.Visual != null && step.Visual.SpawnGen == step.Generation)
                            step.Visual.transform.position = step.Center;
                    }
                    long due = CombatMotion.DurationUs(step.Origin + SkillExecution.TimeAt(a, step.Sent));
                    long remainingUs = CombatMotion.DurationUs(step.End) - elapsedUs;
                    if ((a.continuous || a.duration > 0) && remainingUs <= 0)
                    {
#if UNITY_EDITOR || LOBBY_DEVICE_QA
                        if (!step.Finished && a.timing == ActionTiming.Impact && a.prefab != null)
                        {
                            step.Finished = true;
                            MageSkillDiagnostics.Record(_skill.id, "meteor-ground-end", "ground", 0, _bloom, step.Center);
                        }
#endif
                        continue;
                    }
                    if (a.continuous)
                    {
                        if (a.effects.Length > 0 && Reached(elapsedUs, due)) Area(step, step.Center);
                        continue;
                    }
                    if (step.Sent == step.Count) continue;
                    if (Reached(elapsedUs, due)) Launch(step, elapsedUs);
                    waiting |= step.Sent < step.Count;
                }
                if (!waiting && _flights.Count == 0 && elapsed >= _finish + .25f) yield break;
                yield return null;
            }
        }

        private void Begin(Step step)
        {
            step.Started = true;
            var a = step.Action;
            if (a.delivery == Delivery.Area && a.prefab != null)
            {
                float life = a.duration > 0 ? a.duration : IsDawn(a) ? step.Count * a.interval : step.End - step.Origin + a.delay;
                step.Visual = Visual(a.prefab, step.Center + Vector3.up * a.visualOffsetY, life);
                if (step.Visual != null) step.Generation = step.Visual.SpawnGen;
                _finish = Mathf.Max(_finish, step.Origin + life);
            }
            if (a.castPrefab == null) return;
            Vector3 offset = default;
            if (a.shakePixels > 0)
            {
                var camera = MageTowerTargeting.ResolveCamera();
                _cloudLift = 3.35f;
                if (camera != null)
                {
                    float top = camera.ViewportToWorldPoint(new Vector3(.5f, .77f, Mathf.Abs(camera.transform.position.z))).y;
                    _cloudLift = Mathf.Clamp(top - _initial.y - .72f, .8f, 3.35f);
                }
                offset = Vector3.up * _cloudLift;
            }
            Visual(a.castPrefab, step.Center + offset, a.delay + (offset.y > 0 ? .46f : .1f));
        }

        private Vector3 RandomPoint(SkillAction a)
        {
            for (int i = 0; i < 64; i++)
            {
                Vector2 offset = UnityEngine.Random.insideUnitCircle * a.scatterRadius;
                var point = _initial + new Vector3(offset.x, offset.y * a.groundAspect, 0);
                if (MageTowerManager.IsValidAimPoint(point)) return point;
            }
            return _initial;
        }

        private void Launch(Step step, long elapsedUs)
        {
            var a = step.Action;
            int index = step.Sent++;
            if (a.target is SkillTarget.Ally or SkillTarget.Allies)
            {
                if (a.delivery == Delivery.Fall) Fly(step, default, step.Center, elapsedUs, index);
                else Heal(step, step.Center);
                return;
            }
            if (a.target == SkillTarget.Enemy)
            {
                bool select = a.retarget == Retarget.EachTime || a.retarget == Retarget.OnDeath && !step.Target.Alive;
                if (select)
                {
                    Collect(_initial, 20, _targets);
                    if (_targets.Count == 0) return;
                }
                for (int i = 0; i < a.salvoSize && Valid; i++)
                {
                    if (select) step.Target = _targets[(a.salvoSize > 1 ? i : index) % _targets.Count];
                    if (step.Target.Alive) Fly(step, step.Target, step.Target.Monster.FootPosition, elapsedUs, i);
                }
                return;
            }
            var center = a.target == SkillTarget.RandomPoint ? RandomPoint(a) :
                a.scatterRadius > 0 ? SpreadPoint(a.scatterRadius) : step.Center;
            if (a.delivery == Delivery.Area)
                Area(step, center, a.duration > 0 ? CombatMotion.DurationUs(step.End) - elapsedUs : 0);
            else Fly(step, default, center, elapsedUs, index);
        }

        private void Fly(Step step, MonsterTarget target, Vector3 end, long elapsedUs, int index)
        {
            var a = step.Action;
            var start = end + Vector3.up * a.visualOffsetY;
            bool random = a.target == SkillTarget.RandomPoint;
            if (a.delivery == Delivery.Fall)
                start = end + new Vector3(random ? 1.05f + (index % 3 - 1) * .18f : end.x > 0 ? -1.6f : 1.6f, 3.2f);
            else if (a.delivery == Delivery.Projectile) start = _initial;
            else if (a.salvoSize > 1) start.x += ((index / Math.Max(1, _targets.Count)) % 3 - 1) * .14f;
            float lifetime = a.visualLifetime > 0 ? a.visualLifetime : a.flightTime + .2f;
            var visual = a.salvoSize > 1 && GamePresentationSettings.LowSpec && index >= 4 ? null : Visual(a.prefab, start, lifetime);
            if (visual != null && a.delivery == Delivery.Fall)
            {
                Vector3 travel = start - end;
                if (travel.x < 0) visual.transform.localScale = Vector3.Scale(visual.transform.localScale, new Vector3(-1,1,1));
                visual.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(travel.y, travel.x) * Mathf.Rad2Deg - (travel.x < 0 ? 135 : 45));
            }
            if (visual != null && _cloudLift > 0 && a.castPrefab != null && visual.transform.childCount > 0)
            {
                var column = visual.transform.GetChild(0);
                var authored = a.prefab.transform.GetChild(0);
                float ratio = _cloudLift / 3.35f;
                var scale = authored.localScale; scale.y *= ratio; column.localScale = scale;
                var offset = authored.localPosition; offset.y *= ratio; column.localPosition = offset;
            }
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            if (random) MageSkillDiagnostics.Record(_skill.id, "star-launch", "ground", index, _bloom, end);
            else if (a.scatterRadius > 0) MageSkillDiagnostics.Record(_skill.id, "bolt", index.ToString(), index + 1, _bloom, end);
#endif
            _finish = Mathf.Max(_finish, elapsedUs / 1_000_000f + lifetime);
            var flight = new Flight { Step=step, Target=target, Start=start, End=end, LaunchedUs=elapsedUs,
                Visual=visual, Generation=visual != null ? visual.SpawnGen : 0, PlaySound=a.salvoSize == 1 || index == 0 };
            if (a.flightTime > 0 || a.contactDelay > 0) _flights.Add(flight);
            else Impact(flight);
        }

        // 두 프레임의 시각을 각각 µs로 반올림한 뒤 뺀 값은 간격을 직접 반올림한 값과 1µs 차이 날 수 있다.
        private static bool Reached(long elapsedUs, long dueUs) => elapsedUs + 1 >= dueUs;

        private bool Advance(int index, long elapsedUs)
        {
            var flight = _flights[index];
            var a = flight.Step.Action;
            long age = elapsedUs - flight.LaunchedUs;
            bool random = a.target == SkillTarget.RandomPoint;
            if (!Reached(age, CombatMotion.DurationUs(a.flightTime)))
            {
                float t = age / (a.flightTime * 1_000_000f);
                if (a.delivery == Delivery.Fall && !random) t = .38f * t + .62f * t * t;
                if (flight.Visual != null && flight.Visual.SpawnGen == flight.Generation)
                    flight.Visual.transform.position = Vector3.Lerp(flight.Start, flight.End, t);
                return false;
            }
            if (a.flightTime > 0 && !flight.Landed)
            {
                flight.Landed = true;
                _flights[index] = flight;
                if (flight.Visual != null) flight.Visual.Release(flight.Generation);
                if (a.target is not (SkillTarget.Ally or SkillTarget.Allies)) Visual(a.impactPrefab, flight.End, .42f);
#if UNITY_EDITOR || LOBBY_DEVICE_QA
                if (a.delivery == Delivery.Fall)
                    MageSkillDiagnostics.Record(_skill.id, random ? "star-impact" : "meteor-contact", "ground", 0, _bloom, flight.End);
#endif
            }
            if (!Reached(age, CombatMotion.DurationUs(a.flightTime + a.contactDelay))) return false;
            Impact(flight);
            return true;
        }

        private void Impact(in Flight flight)
        {
            var a = flight.Step.Action;
            if (a.shakePixels > 0)
            {
                bool falling = a.delivery == Delivery.Fall;
                ImpactShake(a.shakePixels, falling ? .28f : a.shakePixels > 3 ? .24f : .1f);
                if (falling) Sound(.75f, .78f, "Fire_Tornado_SFX");
                else if (a.castPrefab != null) Sound(.85f, .8f);
                else Sound(flight.Step.Sent == 1 ? .55f : .38f);
            }
            else if (a.contactDelay > 0 && flight.PlaySound)
            {
                if (a.salvoSize > 1) Sound(.6f, flight.Step.Sent == 1 ? 1 : 1.08f);
                else if (a.castPrefab != null) Sound(a.target == SkillTarget.Enemy ? .7f : .45f, .84f);
                else if (flight.Step.Sent == 1) Sound(.5f);
            }
            if (a.target == SkillTarget.Enemy) Apply(flight.Step, flight.Target, flight.End, 0);
            else if (a.target is SkillTarget.Ally or SkillTarget.Allies) Heal(flight.Step, flight.End);
            else Area(flight.Step, flight.End);
        }

        private void Area(Step step, Vector3 center, long remainingUs = 0)
        {
            var a = step.Action;
            Collect(center, a.radius, _targets, a.groundAspect > 0 && a.groundAspect != 1, a.groundAspect);
            int count = a.maxTargets > 0 ? Math.Min(a.maxTargets, _targets.Count) : _targets.Count;
            for (int i = 0; i < count && Valid; i++)
                Apply(step, _targets[i], center, remainingUs);
        }

        private void Apply(Step step, in MonsterTarget target, Vector3 center, long remainingUs)
        {
            var effects = step.Action.effects;
            for (int i = 0; i < effects.Length && Valid && target.Alive; i++)
            {
                var effect = effects[i];
                var monster = target.Monster;
                switch (effect.kind)
                {
                    case SkillEffectKind.Damage:
                        if (!Hit(target, SkillExecution.Scale(_attack, effect.value).Coefficient)) return;
                        break;
                    case SkillEffectKind.Status:
                        var (definition, context, dealsDamage) = step.Status[i];
                        if (dealsDamage)
                        {
                            var attack = monster.Against(_attack);
                            if (attack.Coefficient != _attack.Coefficient)
                                definition = effect.status.Capture(EffectSource.MageTower, _skill.SkillId, effect, attack, 0, out _);
                        }
                        if (definition == null) break;
                        if (effect.endWithArea && remainingUs > 0) definition = definition.LimitDuration(remainingUs);
                        monster.Combatant.Effects.Apply(definition, context);
                        break;
                    case SkillEffectKind.Pull:
                        Vector3 delta = center - monster.FootPosition;
                        if (delta.sqrMagnitude > .04f) monster.ApplyKnockback(delta, Mathf.Min(effect.value, delta.magnitude * 3));
                        break;
                    case SkillEffectKind.Push:
                        monster.ApplyKnockback(monster.FootPosition - center, effect.value);
                        break;
                    default:
                        SkillExecution.Apply(effect, monster.Combatant, _attack, EffectSource.MageTower, 0, 0, _skill.SkillId, 0);
                        break;
                }
            }
        }

        private bool IsDawn(SkillAction action) => _bloom && _skill.spellKind == MageSpellKind.Sanctuary &&
            action.target == SkillTarget.Ally && action.maxTargets == 2 && action.effects.Length == 2 &&
            action.effects[0].kind == SkillEffectKind.Heal && action.effects[1].kind == SkillEffectKind.Heal;

        private void Heal(Step step, Vector3 center)
        {
            if (!Valid || !_preview && !MageTowerManager.AdvanceParty(_set) || !Valid) return;
            var a = step.Action;
            bool dawn = IsDawn(a);
            var primary = HealLowest(a, center, null, dawn ? 0 : -1);
            if (dawn && primary != null && Valid) HealLowest(a, center, primary, 1);
        }

        private Player HealLowest(SkillAction a, Vector3 center, Player exclude, int effectIndex)
        {
            var players = _preview ? CombatMotion.Players : UserManager.Instance?.GetPlayers();
            if (players == null) return null;
            Player lowest = null;
            double ratio = 1;
            foreach (var player in players)
            {
                if (player == null || player == exclude || !_preview && player.playerStatus == null || player.Combatant.Health.IsDead ||
                    (player.VfxFootPosition - center).sqrMagnitude > a.radius * a.radius) continue;
                if (a.target == SkillTarget.Allies) { ApplyAlly(player, a); continue; }
                double current = (double)player.Combatant.Health.CurrentHP / player.Combatant.Stats.Final.MaxHP;
                if (current < ratio) { lowest = player; ratio = current; }
            }
            if (lowest == null) return null;
            int life = lowest.LifeGeneration;
            ApplyAlly(lowest, a, effectIndex);
            return lowest != null && lowest.LifeGeneration == life && !lowest.Combatant.Health.IsDead ? lowest : null;
        }

        private void ApplyAlly(Player player, SkillAction action, int effectIndex = -1)
        {
            int life = player.LifeGeneration;
            for (int i = 0; i < action.effects.Length; i++)
            {
                // 새벽의 성역은 체력 비율이 낮은 순서로 서로 다른 부상자에게 효과 하나씩을 적용한다.
                if (effectIndex >= 0 && i != effectIndex) continue;
                var effect = action.effects[i];
                if (!Valid || player == null || player.LifeGeneration != life || player.Combatant.Health.IsDead) return;
                if (effect.kind != SkillEffectKind.Heal)
                {
                    SkillExecution.Apply(effect, player.Combatant, _attack, EffectSource.MageTower, 0, 0,
                        _skill.SkillId, player.Combatant.Stats.Final.MaxHP);
                    continue;
                }
#if UNITY_EDITOR || LOBBY_DEVICE_QA
                long hpBefore = player.Combatant.Health.CurrentHP;
#endif
                player.Heal(BalanceMath.Damage(_attack.Power, SkillExecution.Scale(_attack, effect.value).Coefficient));
                if (!Valid || player == null || player.LifeGeneration != life || player.Combatant.Health.IsDead) return;
#if UNITY_EDITOR || LOBBY_DEVICE_QA
                MageSkillDiagnostics.Record(_skill.id, "heal", player.name, player.Combatant.Health.CurrentHP - hpBefore, _bloom);
#endif
                Vector3 foot = player.VfxFootPosition;
                Visual(action.impactPrefab, foot, .5f, effectIndex == 1 ? .72f : 1f, player.transform, foot - player.transform.position);
            }
        }

        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
#if UNITY_EDITOR || LOBBY_DEVICE_QA
            MageSkillDiagnostics.Record(_skill.id, "end", "", 0, _bloom);
#endif
            foreach (var visual in _visuals) if (visual.effect != null) visual.effect.Release(visual.generation);
            _visuals.Clear();
        }
    }
}
