#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.MageTower;
using Scripts.Core;
using Scripts.Monster;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KingdomIdle.Combat
{
    // 빈 Play Mode 전장에서만 생성한다. 플레이어·몬스터의 Update는 그대로 두고 AI 선택만 중단한다.
    public sealed class SkillSandbox : MonoBehaviour
    {
        public static SkillSandbox Active { get; private set; }
        public readonly List<Player> Players = new();
        public readonly List<Monster> Enemies = new();
        public readonly List<string> Events = new();
        private readonly Dictionary<Player, PlayerSkillCast> _casting = new();
        private readonly List<ScriptableObject> _copies = new();
        private Camera _camera;
        private float _start;
        private int _cursor;
        private UnityEngine.Random.State _random;

        public static SkillSandbox Open()
        {
            var scene = SceneManager.GetActiveScene();
            if (!Application.isPlaying || Active || SceneManager.sceneCount != 1 || !string.IsNullOrEmpty(scene.path) ||
                scene.rootCount != 0 || CombatMotion.Players.Count != 0 || CombatMotion.Monsters.Count != 0)
                throw new InvalidOperationException("빈 테스트 씬에서만 시작할 수 있습니다.");
            var root = new GameObject("스킬 격리 전투");
            var host = Active = root.AddComponent<SkillSandbox>();
            host._camera = root.AddComponent<Camera>();
            root.tag = "MainCamera";
            root.transform.position = Vector3.back * 10;
            host._camera.orthographic = true;
            host._camera.clearFlags = CameraClearFlags.SolidColor;
            host._camera.backgroundColor = new Color(.09f, .15f, .22f);
            host._start = Time.time;
            host._cursor = CombatDiagnostics.Events.Count;
            host._random = UnityEngine.Random.state;
            UnityEngine.Random.InitState(88189);
            return host;
        }

        private T Copy<T>(T value) where T : ScriptableObject
        {
            var copy = Instantiate(value);
            copy.hideFlags = HideFlags.HideAndDontSave;
            _copies.Add(copy);
            return copy;
        }

        public void AddPlayer(GameObject prefab, JobData job, Vector2 position, long hp, long attack)
        {
            var player = Instantiate(prefab).GetComponent<Player>();
            foreach (var behaviour in player.GetComponents<MonoBehaviour>())
                if (behaviour != player) behaviour.enabled = false;
            player.name = job.DisplayName + " " + (Players.Count + 1);
            player.PreviewJob(job, Players.Count, hp, attack);
            player.transform.position += (Vector3)position - player.VfxFootPosition;
            Players.Add(player);
            Watch(player, player.Combatant);
        }

        public void AddEnemy(GameObject prefab, eMonsterType type, bool boss, Vector2 position, long hp, long attack)
        {
            var monster = Instantiate(prefab).GetComponent<Monster>();
            monster.name = (boss ? "보스 " : "적 ") + (Enemies.Count + 1);
            monster.OnAlloc();
            // 자체 풀과 보상 처리 없이 쓰러진 자리에서 기록을 확인한다.
            monster.IsActive = false;
            monster.Init(type, new Monster.MonsterStat(hp, 0, (ulong)attack, 1, 1), 0);
            monster.PreviewEnemy(boss);
            monster.transform.position += (Vector3)position - monster.FootPosition;
            Enemies.Add(monster);
            Watch(monster, monster.Combatant);
        }

        public void Begin(JobData job, SkillSO selected, int allyPercent, int enemyPercent)
        {
            var jobs = new JobData[Players.Count];
            var test = selected is PlayerSkillSO p && p.Use != SkillUse.Active ? Copy(p) : null;
            for (int i = 0; i < jobs.Length; i++)
            {
                jobs[i] = Copy(job);
                var passives = job.skills.Where(s => s && s.Use != SkillUse.Active &&
                    (!test || s.SkillId != test.SkillId)).ToList();
                if (test && i == 0) passives.Add(test);
                jobs[i].skills = passives.ToArray();
            }
            for (int i = 0; i < Players.Count; i++)
            {
                var actor = Players[i].Combatant;
                using (actor.BeginPermanentChange()) PartyPassiveEffectController.Refresh(actor, jobs, i);
                actor.Heal(actor.Stats.Final.MaxHP - actor.Health.CurrentHP);
                AdjustHP(actor, allyPercent);
            }
            if (selected is MonsterSkillSO m && m.Use != SkillUse.Active)
            {
                var passive = Copy(m);
                for (int i = 0; i < Enemies.Count; i++)
                {
                    if (i > 0 && m.Use == SkillUse.SelfPassive) break;
                    var actor = Enemies[i].Combatant;
                    using (actor.BeginPermanentChange())
                    foreach (var action in passive.actions)
                    foreach (var effect in action.effects)
                        SkillExecution.Apply(effect, actor, default, m.Use == SkillUse.PartyPassive ? EffectSource.PartyAura :
                            EffectSource.Passive, Enemies[0].GetInstanceID(), Enemies[0].AllocGen, m.SkillId, actor.Stats.Final.MaxHP);
                }
            }
            foreach (var enemy in Enemies) AdjustHP(enemy.Combatant, enemyPercent);
            Note("배치 완료 · AI 정지");
        }

        private static void AdjustHP(Combatant actor, int percent)
        {
            long hp = Math.Max(1L, (long)(actor.Stats.Final.MaxHP * (decimal)percent / 100m));
            if (hp < actor.Health.CurrentHP) actor.ApplyDamage(new DamageResult((ulong)(actor.Health.CurrentHP - hp), false));
            if (hp > actor.Health.CurrentHP) actor.Heal(hp - actor.Health.CurrentHP);
        }

        public void Cast(SkillSO draft, int caster, int target, int enhance, int awakening, bool bloom, Vector2 point)
        {
            string error = SkillValidation.ExecutionError(draft);
            if (error != null) { Note(error); return; }
            if (draft.Use != SkillUse.Active) { Note("상시 효과는 전장 시작 시 적용됩니다."); return; }
            if (draft is MonsterSkillSO monster)
            {
                var source = Enemies[caster];
                var victim = Players[target];
                if (!source.CanUseBasicAttack(monster)) { Note("이 몬스터가 사용할 수 있는 단일 대상 공격인지 확인하세요."); return; }
                if (!source.PreviewCast(Copy(monster), victim))
                { Note("몬스터의 사거리, 공격 대기 시간, 대상 상태를 확인하세요."); return; }
                Note(source.name + " → " + victim.name + " · " + draft.nameKor);
                return;
            }
            var player = Players[caster];
            var enemy = Enemies[target];
            if (draft is MageTowerSkillSO mage)
            {
                long power = MageSkillRules.Power(mage, enhance, awakening, Players.Sum(p => p.Combatant.Stats.Final.Attack));
                Note($"{mage.DisplayName(bloom)} · 위력 {power} · 강화 {enhance} · 각성 {awakening}");
                StartCoroutine(MageTowerSpellCast.Preview(Copy(mage), power, awakening, bloom, enemy, point));
                return;
            }
            if (!player.isActiveAndEnabled || player.Combatant.Health.IsDead || player.IsInAttackAnimation ||
                _casting.TryGetValue(player, out var previous) && previous.IsActive)
            { Note("다른 시전자를 선택하거나 모션 종료를 기다리세요."); return; }
            var skill = (PlayerSkillSO)draft;
            bool basic = player.PreviewBasicId == skill.SkillId;
            if ((player.Combatant.Effects.Restrictions & (basic ? ControlRestriction.Attack : ControlRestriction.Skill)) != 0)
            { Note("행동 제한 중입니다."); return; }
            if (_casting.Remove(player, out var finished)) finished.ReleaseResources();
            player.SetTarget(enemy);
            var cast = new PlayerSkillCast(player, Copy(skill), basic);
            if (!cast.CanExecute())
            {
                cast.ReleaseResources();
                Destroy(_copies[^1]);
                _copies.RemoveAt(_copies.Count - 1);
                Note("사거리와 시전 조건을 확인하세요.");
                return;
            }
            _casting[player] = cast;
            Note(player.name + " → " + enemy.name + " · " + skill.nameKor);
            cast.Execute();
        }

        public void Note(string message)
        {
            if (Events.Count >= 256) Events.RemoveAt(0);
            Events.Add($"{Time.time - _start:0.000}초  {message}");
        }

        private void Watch(Component actor, Combatant state)
        {
            long hp = state.Health.CurrentHP;
            state.HealthChanged += () =>
            {
                long now = state.Health.CurrentHP;
                Note($"{actor.name}  HP {now} ({now-hp:+#;-#;0}) · 보호막 {state.Health.ShieldHP}");
                hp = now;
            };
            state.Effects.Changed += () => Note(actor.name + "  " + (state.Effects.ActiveEffects.Count == 0 ? "상태 해제" :
                string.Join(", ", state.Effects.ActiveEffects.Select(e => $"{e.Status} #{e.SkillId}/{e.EffectKey} {(e.Active ? "적용" : "억제")}"))));
            state.StatsChanged += () =>
            {
                var stats = state.Stats.Final;
                Note($"{actor.name}  공격 {stats.Attack} · 방어 {stats.Defense} · 이동 {stats.MoveSpeed:0.##} · 간격 {stats.AttackInterval:0.###}초");
            };
        }

        private void LateUpdate()
        {
            _camera.orthographicSize = Mathf.Max(4, 3.1f / _camera.aspect);
            foreach (var player in Players)
            {
                if (!_casting.TryGetValue(player, out var cast)) continue;
                cast.Tick();
                if (cast.IsActive) continue;
                cast.ReleaseResources();
                _casting.Remove(player);
            }
            var events = CombatDiagnostics.Events;
            if (_cursor > events.Count) _cursor = 0;
            while (_cursor < events.Count)
            {
                var e = events[_cursor++];
                Note($"{e.actor}  {e.kind}  {e.target}");
            }
        }

        private void OnGUI()
        {
            if (!_camera || Scripts.Core.Manager.NetworkManager.ContentStopped) return;
            foreach (var p in Players) HealthBar(p, p.VfxHeadPosition, p.Combatant, Color.cyan);
            foreach (var m in Enemies) HealthBar(m, m.HeadPosition, m.Combatant, new Color(1,.48f,.29f));
            if (Events.Count > 0) GUI.Box(new Rect(8, Screen.height - 36, Screen.width - 16, 28), Events[^1]);
        }

        private void HealthBar(Component actor, Vector3 head, Combatant unit, Color color)
        {
            var pos = _camera.WorldToScreenPoint(head);
            float width = Mathf.Min(130, Screen.width * .26f);
            var bar = new Rect(Mathf.Clamp(pos.x - width / 2, 0, Screen.width - width), Screen.height - pos.y - 16, width, 7);
            var hp = unit.Health;
            float max = unit.Stats.Final.MaxHP;
            GUI.Box(new Rect(bar.x, bar.y - 22, width, 22), $"{actor.name}  {hp.CurrentHP}/{max:0}");
            var saved = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = color;
            bar.width = width * hp.CurrentHP / max;
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            if (hp.ShieldHP > 0)
            {
                GUI.color = Color.white;
                bar.width = width * Mathf.Min(1, hp.ShieldHP / max);
                bar.x += width - bar.width;
                GUI.DrawTexture(bar, Texture2D.whiteTexture);
            }
            GUI.color = saved;
        }

        private void OnDestroy()
        {
            if (Active != this) return;
            foreach (var cast in _casting.Values) cast.ReleaseResources();
            foreach (var copy in _copies) if (copy) Destroy(copy);
            UnityEngine.Random.state = _random;
            Active = null;
        }
    }
}

public partial class Player
{
    internal int PreviewBasicId { get; private set; }
    internal void PreviewJob(JobData job, int slot, long hp, long attack)
    {
        PlayerIndex = slot;
        PreviewBasicId = job.basicSkill ? job.basicSkill.SkillId : -1;
        playerOrder._rootNode = new Selector(new List<Node>());
        playerOrder.RecoveryBT();
        SetVfxBodyAnchors(job.vfxFootY, job.vfxHeadY);
        GetComponent<SpriteRenderer>().sprite = job.jobSprite;
        _am.runtimeAnimatorController = job.animatorController;
        RebuildAnimatorComponent();
        var input = new KingdomIdle.Combat.CombatStatInput { AccountLevel = 1 };
        PlayerStatus.SetJobInput(ref input, job);
        input.Attack = attack;
        input.MaxHP = hp;
        input.CriticalChance = 0;
        Combatant.Initialize(input);
    }
}

namespace Scripts.Monster
{
    public partial class Monster
    {
        internal void PreviewEnemy(bool boss)
        {
            IsBalanceBoss = boss;
            SetFlip(-1);
            SetIdle();
        }

        internal bool PreviewCast(KingdomIdle.Combat.MonsterSkillSO skill, Player player)
        {
            if (IsAttackLocked || player.Combatant.Health.IsDead || Combatant.Health.IsDead) return false;
            _basicSkill = skill;
            var input = Combatant.Stats.Input;
            input.AttackInterval = skill.baseCooldown;
            Combatant.SetInput(input);
            AcquireTarget(player);
            return TryBeginAttack();
        }
    }
}
#endif
