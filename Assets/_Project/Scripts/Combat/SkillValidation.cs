using System;
using System.Collections.Generic;
using KingdomIdle.MageTower;

namespace KingdomIdle.Combat
{
    public static partial class SkillValidation
    {
        private static bool NonNegative(float n) => n >= 0 && !float.IsInfinity(n);
        private static bool Positive(float n) => n > 0 && !float.IsInfinity(n);

        public static string ExecutionError(SkillSO skill)
        {
            if (skill == null) return "스킬을 지정하세요.";
            if (!Enum.IsDefined(typeof(SkillUse), skill.Use)) return "스킬 종류를 선택하세요.";
            if (skill.Use == SkillUse.Active && (!Positive(skill.baseCooldown) || !NonNegative(skill.range) ||
                !Enum.IsDefined(typeof(CastCondition), skill.condition))) return "시전 조건, 양수 쿨다운과 사거리를 확인하세요.";
            var mage = skill as MageTowerSkillSO;
            if (mage != null && mage.bloomActions == null) return "개화 행동 배열을 확인하세요.";
            if (mage != null && !Positive(mage.bloomCooldownMultiplier)) return "개화 쿨다운 배율은 0보다 커야 합니다.";
            if (mage != null && (mage.awakeningHitIncrease < 0 || mage.awakeningHitIncrease > 0 && mage.awakeningHitPeriod <= 0))
                return "각성 횟수 증가량과 주기를 확인하세요.";
            string error = FormError(skill, skill.actions);
            if (error != null) return "일반형 " + error;
            if (mage == null || mage.bloomActions.Length == 0) return null;
            error = FormError(skill, mage.bloomActions);
            return error == null ? null : "개화형 " + error;
        }

        private static string FormError(SkillSO skill, SkillAction[] actions)
        {
            if (actions == null || actions.Length == 0) return "행동이 없습니다.";
            var keys = new HashSet<int>();
            var effects = new HashSet<int>();
            bool passive = skill.Use != SkillUse.Active;
            foreach (var a in actions)
            {
                if (a == null || a.actionKey <= 0 || !keys.Add(a.actionKey)) return "행동 키가 없거나 중복됩니다.";
                string label = $"행동 {a.actionKey} · ";
                if (!Enum.IsDefined(typeof(SkillTarget), a.target)) return label + "대상을 선택하세요.";
                if (passive)
                {
                    if (a.target != (skill.Use == SkillUse.PartyPassive ? SkillTarget.Allies : SkillTarget.Self))
                        return label + "패시브 종류와 대상이 다릅니다.";
                }
                else
                {
                    if (!Enum.IsDefined(typeof(Delivery), a.delivery) || !Enum.IsDefined(typeof(ActionTiming), a.timing) ||
                        !Enum.IsDefined(typeof(Retarget), a.retarget)) return label + "시점·전달·재조준 방식을 확인하세요.";
                    if (!Enum.IsDefined(typeof(InitialTargets), a.initialTargets) || a.salvoSize < 1 ||
                        !NonNegative(a.contactDelay) || !NonNegative(a.flightTime) || !NonNegative(a.scatterRadius) ||
                        !Positive(a.groundAspect) || a.count < 1 || !NonNegative(a.delay) || !NonNegative(a.duration) || !NonNegative(a.radius) ||
                        a.maxTargets < 0) return label + "횟수·시간·범위·대상 수를 확인하세요.";
                    bool repeats = a.count > 1 || a.addAwakeningHits && skill is MageTowerSkillSO m &&
                        m.awakeningHitIncrease > 0 && m.awakeningHitPeriod <= m.maxAwakeningLevel;
                    if (!a.continuous && repeats && (!Positive(a.interval) || a.interval < .0000005f))
                        return label + "반복 간격은 0초보다 커야 합니다.";
                    if (a.delivery == Delivery.Projectile && (a.prefab == null || !Positive(a.speed) && !(skill is MageTowerSkillSO && Positive(a.flightTime))))
                        return label + "투사체 프리팹과 속도 또는 비행 시간이 필요합니다.";
                    if (a.delivery == Delivery.Projectile && skill is PlayerSkillSO && !a.prefab.GetComponent<MageProjectile>())
                        return label + "왕국군 투사체에는 MageProjectile이 필요합니다.";
                    if (a.target == SkillTarget.Front && (!Positive(a.halfWidth) || !Positive(a.halfHeight)))
                        return label + "전방 타격 반너비와 반높이가 필요합니다.";
                }
                if (a.continuous && (passive || skill is not MageTowerSkillSO || a.delivery != Delivery.Area ||
                    a.target != SkillTarget.Enemies)) return label + "매 프레임 적용은 마탑의 적 범위 장판에만 사용합니다.";
                if (a.effects == null || a.effects.Length == 0 && !(a.continuous && a.prefab != null && a.duration > 0))
                    return label + "효과가 없습니다.";
                foreach (var e in a.effects)
                {
                    if (e == null || e.effectKey <= 0 || !effects.Add(e.effectKey)) return label + "효과 키가 없거나 중복됩니다.";
                    if (a.continuous && e.kind is not (SkillEffectKind.Pull or SkillEffectKind.Push))
                        return label + "매 프레임에는 연출과 이동만 가능합니다. 피해·회복·상태는 반복 간격을 지정하세요.";
                    if (e.kind is SkillEffectKind.Push or SkillEffectKind.Pull &&
                        a.target is SkillTarget.Self or SkillTarget.Ally or SkillTarget.Allies)
                        return label + "밀침과 흡입은 적 대상에만 사용할 수 있습니다.";
                    if (e.kind == SkillEffectKind.Status)
                    {
                        string error = StatusError(skill, e);
                        if (error != null) return label + $"효과 {e.effectKey} · " + error;
                    }
                    else if (passive || !Enum.IsDefined(typeof(SkillEffectKind), e.kind) || !NonNegative(e.value))
                        return label + "효과 종류와 수치를 확인하세요. 패시브에는 상시 상태를 사용하세요.";
                }
            }
            return null;
        }

        private static string StatusError(SkillSO skill, Effect effect)
        {
            var status = effect.status;
            if (status == null) return "상태 에셋을 지정하세요.";
            if (status.status == StatusType.Taunt && effect.actions?.Length > 0) return "도발은 별도 상태 행동이 필요하지 않습니다.";
            if (effect.actions == null || status.status != StatusType.Taunt && effect.actions.Length == 0)
                return "상태 행동이 없습니다.";
            if (!Enum.IsDefined(typeof(StackPolicy), status.policy) || status.policy is StackPolicy.None or StackPolicy.AddStack or StackPolicy.Replace or StackPolicy.ReplaceIfStronger)
                return "지원하는 중첩 정책을 선택하세요.";
            if (status.status is StatusType.Taunt or StatusType.Shield &&
                (skill.Use != SkillUse.Active || status.policy != StackPolicy.Ignore))
                return "도발과 보호막은 액티브의 Ignore 상태만 지원합니다.";
            int damage = 0, heal = 0;
            foreach (var a in effect.actions)
            {
                if (a.kind == EffectActionKind.Damage) damage++;
                if (a.kind == EffectActionKind.Heal) heal++;
                if (damage > 1 || heal > 1) return "상태마다 주기 피해와 회복을 각각 하나까지 넣을 수 있습니다.";
                if (a.kind == EffectActionKind.Shield && !Positive(a.value)) return "보호막 비율을 확인하세요.";
            }
            try
            {
                var source = skill.Use == SkillUse.Active ? EffectSource.JobSkill : EffectSource.Passive;
                var definition = status.Capture(source, skill.SkillId, effect, default, 1000000, out _);
                if (definition == null) return "상태 수치를 확인하세요.";
                if (status.policy == StackPolicy.Additive && !definition.SingleReduction)
                    return "합산은 단일 공격력 또는 공격 속도 감소에만 사용합니다.";
            }
            catch (Exception ex) when (ex is ArgumentException or OverflowException) { return ex.Message; }
            return null;
        }

        static partial void CheckDescription(SkillSO skill, ref string error);

        public static string RegistrationError(SkillSO skill)
        {
            string error = ExecutionError(skill);
            if (error != null) return error;
            int first = skill is PlayerSkillSO ? 1000 : skill is MonsterSkillSO ? 2000 : 3000;
            if (skill.SkillId < first || skill.SkillId >= first + 1000 || skill.SkillId is 3006 or 3008)
                return "진영별 번호 범위와 폐기 번호를 확인하세요.";
            if (string.IsNullOrWhiteSpace(skill.nameKor) || skill.icon == null) return "한글 이름과 아이콘이 필요합니다.";
            if (skill is MageTowerSkillSO mage)
            {
                if (mage.maxAwakeningLevel != 10 || mage.maxEnhanceLevel != 100) return "마탑 성장 상한을 확인하세요.";
            }
            CheckDescription(skill, ref error);
            return error;
        }

        public static IEnumerable<string> Warnings(SkillSO skill)
        {
            if (skill == null) yield break;
            foreach (var warning in FormWarnings(skill, skill.actions)) yield return "일반형 " + warning;
            if (skill is MageTowerSkillSO mage)
                foreach (var warning in FormWarnings(skill, mage.bloomActions)) yield return "개화형 " + warning;
        }

        private static bool Lost(UnityEngine.Object asset) => !ReferenceEquals(asset, null) && asset == null;

        private static IEnumerable<string> FormWarnings(SkillSO skill, SkillAction[] actions)
        {
            if (actions == null) yield break;
            foreach (var action in actions)
            {
                if (action?.effects == null) continue;
                if (action.delivery != Delivery.Projectile && Lost(action.prefab) || Lost(action.castPrefab) || Lost(action.impactPrefab))
                    yield return $"행동 {action.actionKey}의 선택 연출이 유실됐습니다.";
                foreach (var e in action.effects)
                {
                    if (e == null || e.kind != SkillEffectKind.Status || e.status == null || e.actions == null) continue;
                    foreach (var a in e.actions)
                    {
                        string label = $"효과 {e.effectKey} · ";
                        if (a.kind is EffectActionKind.Heal or EffectActionKind.Damage &&
                            skill.Use == SkillUse.Active && a.interval > e.duration)
                            yield return label + "지속시간이 주기보다 짧아 단독 적용 시 0회입니다.";
                        if (a.kind != EffectActionKind.Stat) continue;
                        if (e.status.status == StatusType.Slow && a.stat == CombatStat.MoveSpeed && Math.Abs(a.value) > 80)
                            yield return label + "이동 감속은 최대 80%입니다.";
                        if (a.stat == CombatStat.Attack && a.operation == StatOperation.PercentAdd && e.actions.Length == 1 && a.value < -50)
                            yield return label + "공격력 감소 합계는 최대 50%입니다.";
                        if (a.stat == CombatStat.AttackInterval && a.operation == StatOperation.AttackSpeedPercentAdd && a.value < -20)
                            yield return label + "공격 속도 감소 합계는 최대 20%입니다.";
                    }
                }
            }
        }
    }
}
