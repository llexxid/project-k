using UnityEngine;
using KingdomIdle.MageTower;
using KingdomIdle.Balance;
using Scripts.Core;

namespace KingdomIdle.UGUI
{
    public static class MageSkillPresentation
    {
        public static string PowerSummary(MageTowerSkillSO skill, long power, bool bloom)
        {
            long effective = bloom ? BalanceMath.Damage(power, (decimal)skill.bloomPowerMultiplier) : power;
            string label = bloom && skill.spellKind == MageSpellKind.ArcaneVolley ? "충돌" :
                bloom && skill.spellKind == MageSpellKind.IceSpike ? "단일" : skill.IsHealing ? "1회 회복" : "1회 피해";
            return $"{label} {NumberNotation.Format(effective)}";
        }

        public static string Description(MageTowerSkillSO skill, bool bloom)
        {
            if (!bloom) return skill.description;
            return skill.spellKind switch
            {
                MageSpellKind.Lightning => "뇌운을 모아 넓은 범위에 거대한 벼락을 내립니다.",
                MageSpellKind.IceSpike => "적이 하나면 거대한 빙정으로 타격하고, 여러 적이면 얼음 송곳을 두 차례 생성합니다.",
                MageSpellKind.ArcaneVolley => "거대한 운석으로 타격한 뒤 붉은 균열 장판으로 지속 피해를 주고 적을 감속합니다.",
                MageSpellKind.FireTornado => "불새를 불러 가까운 적을 추적합니다.",
                MageSpellKind.Sanctuary => "성역 안에서 체력 비율이 낮은 두 명을 회복합니다.",
                _ => skill.description
            };
        }

        public static string EffectivePower(MageTowerSkillSO skill, long power, bool bloom)
        {
            string unit=skill.IsHealing ? "회복" : "피해";
            if (skill.spellKind == MageSpellKind.VoidRift)
                return $"지속 피해 {NumberNotation.Format(power)}\n붕괴 피해 {NumberNotation.Format(BalanceMath.Damage(power, (decimal)skill.secondaryPowerRatio))}";
            if (!bloom) return $"1회 {unit} {NumberNotation.Format(power)}";
            string primary=NumberNotation.Format(BalanceMath.Damage(power,(decimal)skill.bloomPowerMultiplier));
            if (skill.spellKind==MageSpellKind.ArcaneVolley)
                return $"충돌 피해: {primary}\n0.5초마다 {NumberNotation.Format(BalanceMath.Damage(power,(decimal)skill.bloomAreaPowerMultiplier))}";
            if (skill.spellKind==MageSpellKind.IceSpike)
                return $"적 한 명 {primary}\n송곳 하나당 {NumberNotation.Format(BalanceMath.Damage(power,(decimal)skill.bloomAreaPowerMultiplier))}";
            if (skill.spellKind==MageSpellKind.Sanctuary)
                return $"주 대상 회복 {primary}\n추가 회복 {NumberNotation.Format(BalanceMath.Damage(power,(decimal)skill.bloomAreaPowerMultiplier))}";
            if (skill.spellKind == MageSpellKind.FireTornado)
                return $"날갯짓당 피해 {primary} · {MageSkillRules.PhoenixBeats}회";
            return $"1회 {unit} {primary}";
        }

        public static string AwakeningEffects(MageTowerSkillSO skill, int awakening, bool bloom)
        {
            string unit = skill.IsHealing ? "회복" : "공격";
            int hits = MageSkillRules.HitCount(skill, awakening, bloom);
            string count = bloom ? skill.spellKind switch
            {
                MageSpellKind.Lightning => "벼락 1회 · 준비 시간 2초",
                MageSpellKind.IceSpike => "빙정 1개 또는 얼음 송곳 8개씩 2회",
                MageSpellKind.ArcaneVolley => "운석 1회 · 균열 3.5초",
                MageSpellKind.FireTornado => $"날갯짓 {hits}회 · {skill.bloomDuration:0.#}초",
                MageSpellKind.Sanctuary => $"회복 {hits}회 · {skill.tickInterval:0.#}초마다",
                _ => $"{unit} {hits}회"
            } : $"{unit} {hits}회";
            if (!bloom && skill.spellKind is MageSpellKind.FireTornado or MageSpellKind.VenomMist or MageSpellKind.Sanctuary or MageSpellKind.VoidRift)
                count += $" · {skill.tickInterval:0.##}초마다";
            if (skill.spellKind == MageSpellKind.VoidRift) count += " · 마지막에 붕괴";
            string unlock = skill.SupportsBloom && awakening < MageSkillRules.BloomAwakening ? "\n10각성 시 개화" : "";
            return $"각성마다 기본 {(skill.IsHealing ? "회복량" : "피해")} +5% · 공격력 반영 비율 +2.5% · 쿨타임 -2%\n{count}{unlock}";
        }
        public static string NextAwakening(MageTowerSkillSO skill, int enhance, int awakening, bool bloom)
        {
            if (awakening >= skill.maxAwakeningLevel) return "";
            int next = awakening + 1;
            long partyAttack = MageTowerManager.Instance != null ? MageTowerManager.Instance.PartyAttack : 0;
            long before = MageTowerManager.EffectivePower(skill, enhance, awakening, partyAttack);
            long after = MageTowerManager.EffectivePower(skill, enhance, next, partyAttack);
            bool activates = skill.SupportsBloom && next == MageSkillRules.BloomAwakening;
            float factor = bloom ? skill.bloomCooldownMultiplier : 1;
            if (activates) after = BalanceMath.Damage(after, (decimal)skill.bloomPowerMultiplier);
            float beforeCd = (float)BalanceMath.MageInterval((decimal)skill.baseCooldown, awakening) * factor;
            float afterCd = (float)BalanceMath.MageInterval((decimal)skill.baseCooldown, next) * (activates ? skill.bloomCooldownMultiplier : factor);
            string extra = "";
            if (!activates && skill.spellKind != MageSpellKind.Meteor && MageSkillRules.HitCount(skill, next) != MageSkillRules.HitCount(skill, awakening))
                extra = $"\n횟수 {MageSkillRules.HitCount(skill, awakening)} → {MageSkillRules.HitCount(skill, next)}회";
            if (activates) extra = "\n10각성 시 개화가 자동으로 켜집니다.";
            return $"다음 {next}각성\n{(skill.IsHealing ? "주 대상 회복" : activates && skill.spellKind == MageSpellKind.IceSpike ? "단일 적 피해" : activates && skill.spellKind == MageSpellKind.ArcaneVolley ? "충돌 피해" : "1회 피해")} {NumberNotation.Format(before)} → {NumberNotation.Format(after)}\n쿨타임 {beforeCd:0.0} → {afterCd:0.0}초{extra}";
        }

        public static readonly Color Accent = new Color(.56f, .67f, .75f);
        public static readonly Color BloomAccent = new Color(.72f, .65f, .84f);
        public static readonly Color Frame = new Color(.35f, .40f, .48f);
    }
}
