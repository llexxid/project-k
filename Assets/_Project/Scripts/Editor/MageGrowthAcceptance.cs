using System;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    public static class MageGrowthAcceptance
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("MageGrowth: " + message);
        }

        public static string Run()
        {
            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
            Check(registry != null && MageSkillRules.ValidateRoster(registry.skills), "등록 목록 오류");
            var party = new long[] { 0, 1, 100, 1234567 };
            // 이관 전 8종의 기준값을 고정한다. 추가 등록한 스킬은 이 회귀 검사에 포함하지 않는다.
            var baseline = new (int id, long power, int hits, decimal cooldown, float bloom)[]
            {
                (0, 120, 3, 10, 2f), (1, 100, 4, 12, 1f), (2, 40, 10, 15, 1f), (3, 28, 18, 10, 1.6f),
                (4, 36, 6, 14, 1f), (5, 110, 2, 16, 1f), (7, 45, 6, 18, 1f), (9, 42, 5, 20, 1f)
            };
            foreach (var prior in baseline)
            {
                var skill = registry.skills.Find(s => s.id == prior.id);
                Check(skill != null && skill.actions.Length > 0 && skill.basePower == prior.power, $"기본 행동과 위력 {prior.id}");
                long basis = prior.power;
                decimal multiplier = 1m;
                for (int e = 0; e <= 100; e++)
                {
                    for (int a = 0; a <= 10; a++)
                    {
                        decimal coefficient = basis / 400m * (1m + .005m * e + .025m * a);
                        long power = Round(basis * multiplier * (1m + .05m * a));
                        Check(MageSkillRules.AttackCoefficient(skill, e, a) == coefficient, "공격력 계수");
                        foreach (long attack in party)
                            if (MageSkillRules.Power(skill, e, a, attack) != power + Round(attack * coefficient))
                                throw new InvalidOperationException($"위력 불일치 {skill.SkillId}, 강화 {e}, 각성 {a}, 공격력 {attack}");
                    }
                    multiplier *= 1.04m;
                }
                for (int a = 0; a <= 10; a++)
                {
                    float cd = (float)Math.Max(1m, prior.cooldown * (1m - .02m * a));
                    // Mono가 중간 곱셈을 확장 정밀도로 유지하므로 실제 저장되는 float 비트를 비교한다.
                    Check(BitConverter.SingleToInt32Bits(MageSkillRules.Cooldown(skill, a, false)) == BitConverter.SingleToInt32Bits(cd) &&
                        BitConverter.SingleToInt32Bits(MageSkillRules.Cooldown(skill, a, true)) ==
                        BitConverter.SingleToInt32Bits(cd * prior.bloom), $"기본·개화 쿨다운 {skill.SkillId} 각성 {a}");
                    Check(MageSkillRules.HitCount(skill, a) == prior.hits + a / 4 * (prior.id == 2 ? 2 : 1), $"기존 시전 횟수 {skill.SkillId} 각성 {a}");
                }
            }
            CheckCustomRates();
            return "PASS 마탑 8종 × 101강화 × 11각성 × 공격력 4종, 쿨다운·개화·행동별 횟수와 별도 성장률";
        }

        static long Round(decimal value) => (long)decimal.Round(value, 0, MidpointRounding.AwayFromZero);

        static void CheckCustomRates()
        {
            var growth = ScriptableObject.CreateInstance<MageTowerGrowthSO>();
            var skill = ScriptableObject.CreateInstance<MageTowerSkillSO>();
            try
            {
                skill.growth = growth;
                skill.basePower = 400;
                skill.baseCooldown = 8;
                skill.bloomCooldownMultiplier = 1.5f;
                Check(MageSkillRules.Power(skill, 2, 3, 100) == BalanceMath.MageDamage(400, 2, 3, 100), "기본 성장률");
                growth.rates = new MageGrowthRates
                {
                    enhancePowerPercent = 10, awakeningPowerPercent = 10,
                    enhanceAttackPercent = .25f, awakeningAttackPercent = 1.5f, awakeningCooldownPercent = 5
                };
                Check(MageSkillRules.Power(skill, 2, 3, 100) == 734 &&
                    MageSkillRules.AttackCoefficient(skill, 2, 3) == 1.05m &&
                    MageSkillRules.Cooldown(skill, 3, false) == 6.8f, "편집한 성장률");
                skill.baseCooldown = .5f;
                Check(MageSkillRules.Cooldown(skill, 10, true) == 1.5f, "쿨다운 하한 적용 이후 개화 배율");

                var pulse = new SkillAction { count = 5, addAwakeningHits = true };
                var end = new SkillAction { count = 1, timing = ActionTiming.End };
                skill.awakeningHitPeriod = skill.awakeningHitIncrease = 0;
                Check(MageSkillRules.HitCount(skill, pulse, 10) == 5, "추가 타격 비활성 시 숨긴 주기 무시");
                foreach (var rule in new[] { (4, 1), (4, 2), (3, 3), (3, 0) })
                {
                    (skill.awakeningHitPeriod, skill.awakeningHitIncrease) = rule;
                    for (int a = 0; a <= 10; a++)
                        Check(MageSkillRules.HitCount(skill, pulse, a) == 5 + a / rule.Item1 * rule.Item2 &&
                            MageSkillRules.HitCount(skill, end, a) == 1, "행동별 각성 횟수");
                }
            }
            finally
            {
                Object.DestroyImmediate(skill);
                Object.DestroyImmediate(growth);
            }
        }
    }
}
