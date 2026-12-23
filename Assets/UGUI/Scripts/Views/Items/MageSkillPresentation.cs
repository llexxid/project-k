using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using KingdomIdle.Balance;
using Scripts.Core;

namespace KingdomIdle.UGUI
{
    public static class MageSkillPresentation
    {
        public static string PowerSummary(MageTowerSkillSO skill, long power, bool bloom)
            => HitValues(skill, power, bloom, true);

        public static string EffectivePower(MageTowerSkillSO skill, long power, bool bloom)
            => HitValues(skill, power, bloom, false);

        private static string HitValues(MageTowerSkillSO skill, long power, bool bloom, bool firstOnly)
        {
            var attack = new AttackSnapshot(power, skill.Coefficient(bloom), 0, 100);
            string result = "";
            foreach (var action in skill.ActionsFor(bloom))
            foreach (var effect in action.effects)
            {
                if (effect.kind is not (SkillEffectKind.Damage or SkillEffectKind.Heal)) continue;
                var hit = SkillExecution.Scale(attack, effect.value);
                bool heal = effect.kind == SkillEffectKind.Heal;
                long amount = heal ? BalanceMath.Round(power * hit.Coefficient) : BalanceMath.Damage(power, hit.Coefficient);
                string label = action.initialTargets switch
                {
                    InitialTargets.Single => "단일 적",
                    InitialTargets.Multiple => "다수 적 1회",
                    _ => action.delivery switch
                    {
                        Delivery.Area => "장판 1회",
                        Delivery.Fall => "착탄",
                        _ => "1회"
                    }
                };
                if (result.Length > 0) result += "\n";
                result += $"{label} {(heal ? "회복" : "피해")} {NumberNotation.Format(amount)}";
                if (firstOnly) return result;
            }
            return result.Length > 0 ? result : $"위력 {NumberNotation.Format(power)}";
        }

        public static string AwakeningEffects(MageTowerSkillSO skill, int awakening, bool bloom)
        {
            var rates = skill.GrowthRates;
            string text = $"각성마다 기본 위력 +{rates.awakeningPowerPercent}%, 공격력 반영 배율 +{rates.awakeningAttackPercent}%, 기본 쿨타임 -{rates.awakeningCooldownPercent}% (합산)";
            foreach (var action in skill.ActionsFor(bloom))
            {
                if (!action.addAwakeningHits || action.continuous || skill.awakeningHitIncrease <= 0) continue;
                text += $"\n기본 {action.count}회";
                for (int i = skill.awakeningHitPeriod; i > 0 && i <= skill.maxAwakeningLevel; i += skill.awakeningHitPeriod)
                    text += $" → {i}각성 {SkillExecution.Count(action, skill, i)}회";
                text += $" · 현재 {SkillExecution.Count(action, skill, awakening)}회";
            }
            return text + $"\n{MageSkillRules.BloomAwakening}각성에 개화 전환 해금";
        }

        public static string NextAwakening(MageTowerSkillSO skill, int enhance, int awakening, bool bloom, long partyAttack)
        {
            if (awakening >= skill.maxAwakeningLevel) return "최대 각성입니다.";
            int next = awakening + 1;
            long before = MageSkillRules.Power(skill, enhance, awakening, partyAttack);
            long after = MageSkillRules.Power(skill, enhance, next, partyAttack);
            float beforeCd = MageSkillRules.Cooldown(skill, awakening, bloom);
            float afterCd = MageSkillRules.Cooldown(skill, next, bloom);
            string extra = "";
            foreach (var action in skill.ActionsFor(bloom))
            {
                if (!action.addAwakeningHits || action.continuous) continue;
                int from = SkillExecution.Count(action, skill, awakening);
                int to = SkillExecution.Count(action, skill, next);
                if (from != to) extra += $"\n횟수 {from} → {to}회";
            }
            if (next == MageSkillRules.BloomAwakening) extra += "\n개화 켜기/끄기 해금";
            return $"다음 {next}각성\n위력 {NumberNotation.Format(before)} → {NumberNotation.Format(after)}\n쿨타임 {beforeCd:0.##} → {afterCd:0.##}초{extra}";
        }

        public static readonly Color Accent = new Color(.56f, .67f, .75f);
        public static readonly Color BloomAccent = new Color(.72f, .65f, .84f);
        public static readonly Color Frame = new Color(.35f, .40f, .48f);
    }
}
