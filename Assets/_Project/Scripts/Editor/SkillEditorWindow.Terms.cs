using System;
using System.Linq;
using KingdomIdle.Combat;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private static string StatusName(StatusEffectSO status) => status.name switch
        {
            "AttackDown" => "공격력 감소",
            "AttackSpeedDown" => "공격 속도 감소",
            "DefenseDown" => "방어력 감소",
            "PartyAura" => "파티 전체 강화",
            "Slow" or "Shield" or "Stun" or "Taunt" or "Poison" => Term(status.status),
            _ => status.name
        };

        private static readonly string[] MageConditions =
            { "준비되면 적 자동 조준", "전장에 적이 있을 때", "체력 90% 미만인 아군이 있을 때" };

        private static string Term(Enum value) => value switch
        {
            SkillUse.Active => "액티브 (시전)",
            SkillUse.SelfPassive => "패시브 (자신에게 상시 적용)",
            SkillUse.PartyPassive => "패시브 (파티에 상시 적용)",

            CastCondition.Ready => "준비되면 사용",
            CastCondition.EnemyInRange => "사거리 안에 적이 있을 때",
            CastCondition.InjuredAlly => "체력이 줄어든 아군이 있을 때",

            ActionTiming.Immediate => "시전 시작 시",
            ActionTiming.Delay => "시전 후 지정한 시간에",
            ActionTiming.Motion => "타격·발사 모션에 맞춰",
            ActionTiming.Impact => "낙하물이 착지할 때",
            ActionTiming.Periodic => "일정 간격마다",
            ActionTiming.End => "선행 행동이 끝날 때",
            InitialTargets.Any => "적 수에 관계없이",
            InitialTargets.Single => "적이 1명일 때",
            InitialTargets.Multiple => "적이 2명 이상일 때",

            SkillTarget.Self => "자신",
            SkillTarget.Ally => "아군 1명",
            SkillTarget.Enemy => "적 1명",
            SkillTarget.Enemies => "범위 안의 적",
            SkillTarget.Allies => "범위 안의 아군",
            SkillTarget.RandomPoint => "범위 안의 무작위 지점",
            SkillTarget.Front => "전방의 적",
            Retarget.Fixed => "처음 대상 유지",
            Retarget.OnDeath => "대상이 죽거나 사라지면 다시 선택",
            Retarget.EachTime => "실행할 때마다 다시 선택",

            Delivery.Direct => "대상에게 직접 적용",
            Delivery.Projectile => "투사체 발사",
            Delivery.Fall => "공중에서 낙하",
            Delivery.Area => "장판 생성",
            SkillEffectKind.Damage => "피해",
            SkillEffectKind.Heal => "체력 회복",
            SkillEffectKind.Status => "상태 부여",
            SkillEffectKind.Push => "밀쳐내기",
            SkillEffectKind.Pull => "끌어당기기",

            StatusType.None => "별도 분류 없음",
            StatusType.Stun => "기절",
            StatusType.Slow => "이동 속도 감소",
            StatusType.Taunt => "도발",
            StatusType.Shield => "보호막",
            StatusType.Poison => "중독",
            EffectDisposition.Neutral => "중립 효과",
            EffectDisposition.Buff => "이로운 효과",
            EffectDisposition.Debuff => "해로운 효과",
            SlowVisualKind.Generic => "기본 감속",
            SlowVisualKind.Venom => "독 안개",
            SlowVisualKind.Void => "공허 균열",
            SlowVisualKind.Molten => "메테오 장판",

            StackPolicy.Ignore => "새 효과 무시",
            StackPolicy.RefreshDuration => "지속시간만 갱신",
            StackPolicy.Independent => "각 효과를 따로 적용",
            StackPolicy.Strongest => "가장 강한 효과만 적용",
            StackPolicy.Additive => "감소율 합산",
            StackPolicy.None => "미지정",
            StackPolicy.AddStack => "중첩 횟수 증가 (미지원)",
            StackPolicy.Replace => "새 효과로 교체 (미지원)",
            StackPolicy.ReplaceIfStronger => "더 강하면 교체 (미지원)",

            EffectActionKind.Stat => "능력치 변경",
            EffectActionKind.Restrict => "행동 제한",
            EffectActionKind.Damage => "주기 피해",
            EffectActionKind.Heal => "주기 회복",
            EffectActionKind.Shield => "보호막 부여",
            ControlRestriction.None => "제한 없음",
            ControlRestriction.Move => "이동",
            ControlRestriction.Attack => "기본 공격",
            ControlRestriction.Skill => "스킬 사용",

            CombatStat.Attack => "공격력",
            CombatStat.MaxHP => "최대 체력",
            CombatStat.Defense => "방어력",
            CombatStat.CriticalChance => "치명타 확률",
            CombatStat.CriticalDamage => "치명타 피해량",
            CombatStat.MoveSpeed => "이동 속도",
            CombatStat.AttackInterval => "기본 공격 간격",
            StatOperation.Flat => "고정값 더하기",
            StatOperation.PercentAdd => "증감률 합산",
            StatOperation.PercentMultiply => "배율 곱하기 (100% = 그대로)",
            StatOperation.AttackSpeedPercentAdd => "공격 속도 증감률 합산",
            _ => $"알 수 없는 값 ({value:D})"
        };

        // 매번 창을 그릴 때마다 목록을 만들지 않고 실제 값과 표시 순서를 함께 보관한다.
        private static class Options<T> where T : Enum
        {
            public static readonly T[] Values = Enum.GetValues(typeof(T)).Cast<T>()
                .Where(v => v is not StackPolicy policy || policy is StackPolicy.Ignore or StackPolicy.RefreshDuration
                    or StackPolicy.Independent or StackPolicy.Strongest or StackPolicy.Additive).ToArray();
            public static readonly string[] Labels = Array.ConvertAll(Values, v => Term(v));
        }

        private static T Choice<T>(string label, T value, string[] options = null) where T : Enum
        {
            var values = Options<T>.Values;
            var labels = options ?? Options<T>.Labels;
            int index = Array.IndexOf(values, value);
            if (index < 0)
            {
                // 이전 데이터의 미지원 값은 사용자가 다른 항목을 선택할 때까지 유지한다.
                index = values.Length;
                labels = labels.Append(Term(value)).ToArray();
            }
            int selected = string.IsNullOrEmpty(label)
                ? EditorGUILayout.Popup(index, labels)
                : EditorGUILayout.Popup(label, index, labels);
            return selected >= 0 && selected < values.Length ? values[selected] : value;
        }

        private static StackPolicy Policy(StackPolicy value) => Choice("중첩 방식", value);

        private static ControlRestriction Restrictions(ControlRestriction value)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.PrefixLabel("제한할 행동");
            foreach (var flag in Options<ControlRestriction>.Values)
            {
                if (flag == ControlRestriction.None) continue;
                if (GUILayout.Toggle((value & flag) != 0, Term(flag))) value |= flag;
                else value &= ~flag;
            }
            return value;
        }
    }
}
