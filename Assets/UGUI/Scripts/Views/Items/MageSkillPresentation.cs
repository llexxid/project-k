using UnityEngine;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using KingdomIdle.Balance;
using Scripts.Core;

namespace KingdomIdle.UGUI
{
    public static class MageSkillPresentation
    {
        internal static (long attack, decimal damage, decimal healing) PowerInputs(MageTowerManager manager) =>
            (manager.PermanentPartyAttack, RealmProgression.Relic(4), RealmProgression.Relic(5));

        public static string PowerSummary(MageTowerSkillSO skill, long castPower, bool bloom) =>
            HitValues(skill, castPower, bloom, true, true, out _);

        public static string EffectivePower(MageTowerSkillSO skill, long castPower, bool bloom, bool owned = true) =>
            HitValues(skill, castPower, bloom, false, owned, out _);

        private static string HitValues(MageTowerSkillSO skill, long power, bool bloom, bool firstOnly, bool owned, out long first)
        {
            var attack = new AttackSnapshot(power, skill.Coefficient(bloom), 0, 100);
            first = power;
            string result = "";
            foreach (var action in skill.ActionsFor(bloom))
            foreach (var effect in action.effects)
            {
                if (effect.kind is not (SkillEffectKind.Damage or SkillEffectKind.Heal)) continue;
                var hit = SkillExecution.Scale(attack, effect.value);
                bool heal = effect.kind == SkillEffectKind.Heal;
                long amount = heal ? BalanceMath.Round(power * hit.Coefficient) : BalanceMath.Damage(power, hit.Coefficient);
                if (heal && owned) amount = MageTowerManager.ReceivedHealing(amount);
                string label = action.initialTargets switch
                {
                    InitialTargets.Single => "단일 적",
                    InitialTargets.Multiple => "다수 적 1회",
                    _ when heal && bloom && action.maxTargets == 2 && !firstOnly => result.Length == 0 ? "주 대상" : "추가",
                    _ when heal => "1회",
                    _ when action.timing == ActionTiming.End => "종료",
                    _ => action.delivery switch
                    {
                        Delivery.Area => "장판 1회",
                        Delivery.Fall => "착탄",
                        _ => "1회"
                    }
                };
                if (result.Length == 0) first = amount;
                else result += "\n";
                result += $"{label} {(heal ? "회복" : "피해")} {NumberNotation.Format(amount)}";
                if (firstOnly) return result;
            }
            return result.Length > 0 ? result : $"위력 {NumberNotation.Format(power)}";
        }

        // 조건별 고정 타격과 감속 갱신은 각성으로 늘어나는 공격 횟수가 아니다.
        private static bool HasAwakeningHits(SkillAction action) =>
            action.addAwakeningHits && !action.continuous &&
            System.Array.Exists(action.effects, effect => effect.kind is SkillEffectKind.Damage or SkillEffectKind.Heal);

        public static string AwakeningEffects(MageTowerSkillSO skill, int awakening, bool bloom)
        {
            var rates = skill.GrowthRates;
            string unit = skill.IsHealing ? "회복량" : "피해";
            string text = $"각성마다 기본 {unit} +{rates.awakeningPowerPercent}% · 공격력 반영 비율 +{rates.awakeningAttackPercent}% · 쿨타임 -{rates.awakeningCooldownPercent}%";
            foreach (var action in skill.ActionsFor(bloom))
            {
                if (!HasAwakeningHits(action)) continue;
                int count = SkillExecution.Count(action, skill, awakening);
                text += $"\n{(skill.IsHealing ? "회복" : "공격")} {count}회";
                if (action.interval > 0) text += $" · {action.interval:0.##}초마다";
            }
            if (skill.SupportsBloom && awakening < MageSkillRules.BloomAwakening)
                text += $"\n{MageSkillRules.BloomAwakening}각성 시 개화";
            return text;
        }

        public static string NextAwakening(MageTowerSkillSO skill, int enhance, int awakening, bool bloom, long partyAttack, bool owned = true)
        {
            if (awakening >= skill.maxAwakeningLevel) return "";
            int next = awakening + 1;
            bool activates = skill.SupportsBloom && next == MageSkillRules.BloomAwakening;
            long Preview(int level, bool active)
            {
                long cast = owned ? MageTowerManager.CastPower(skill, enhance, level, partyAttack) :
                    MageSkillRules.Power(skill, enhance, level, partyAttack);
                HitValues(skill, cast, active, true, owned, out var first);
                return first;
            }
            long before = Preview(awakening, bloom);
            long after = Preview(next, bloom || activates);
            float beforeCd = MageSkillRules.Cooldown(skill, awakening, bloom);
            float afterCd = MageSkillRules.Cooldown(skill, next, bloom || activates);
            string extra = "";
            if (activates) extra = "\n10각성 시 개화가 자동으로 켜집니다.";
            else foreach (var action in skill.ActionsFor(bloom))
            {
                if (!HasAwakeningHits(action)) continue;
                int from = SkillExecution.Count(action, skill, awakening);
                int to = SkillExecution.Count(action, skill, next);
                if (from != to) extra += $"\n횟수 {from} → {to}회";
            }
            return $"다음 {next}각성\n{(skill.IsHealing ? "주 대상 회복" : "첫 타격 피해")} {NumberNotation.Format(before)} → {NumberNotation.Format(after)}\n쿨타임 {beforeCd:0.##} → {afterCd:0.##}초{extra}";
        }

        public static readonly Color Accent = new Color(.56f, .67f, .75f);
        public static readonly Color BloomAccent = new Color(.72f, .65f, .84f);
        public static readonly Color Frame = new Color(.35f, .40f, .48f);
    }
}
