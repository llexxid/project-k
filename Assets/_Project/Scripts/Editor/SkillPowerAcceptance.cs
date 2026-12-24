using System;
using System.Linq;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using KingdomIdle.UGUI;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    public static class SkillPowerAcceptance
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("SkillPower: " + message);
        }

        public static string Run()
        {
            CheckJobs();
            CheckMotion();
            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
            MageTowerSkillSO Skill(int id) => registry.skills.Single(x => x.id == id);
            Check(MageSkillRules.SingleTargetPowerUnits(Skill(3), 10, true) == 34m, "메테오");
            Check(SkillPower.Units(Skill(1), 10, true) == 6.5m, "만년빙정 단일");
            Check(SkillPower.Units(Skill(0), 10, true) == 10m, "천벌");
            Check(SkillPower.Units(Skill(7), 10, true) == 0m, "성역 회복 제외");
            Check(SkillPower.Units(Skill(2), 8) == 14m && SkillPower.Units(Skill(2), 10, true) == 14m, "화염 소용돌이 기본형");
            Check(SkillPower.Units(Skill(4), 10, true) == SkillPower.Units(Skill(4), 10) * 1.15m, "공통 개화");
            Check(SkillPower.Units(Skill(4)) == 6m && SkillPower.Units(Skill(5)) == 2m, "감속·기절 제외");
            Check(SkillPower.Units(Skill(3), 8) == 20m, "유성우 예정 발사 수");
            foreach (int a in new[] { 0, 3, 4, 7, 8, 10 })
                Check(SkillPower.Units(Skill(9), a) == 5 + a / 4 + 4.285714m, "공허 균열 종료 폭발 1회");
            CheckTemporary(Skill(9));
            return "PASS 모션 하한·전투력 직업 5종·마탑 8종·세 번째 액티브·각성 횟수·주기 피해";
        }

        static void CheckJobs()
        {
            foreach (var (name, multiplier, cooldown) in new[] {
                ("Spearman", 1.2m, 1.2m), ("Knight", 1.5m, 1.65m), ("Elite_Knight", 1.6m, 1.75m),
                ("Mage", 1.15m, 1.6m), ("Elite_Mage", 1.2m, 1.65m) })
            {
                var job = AssetDatabase.LoadAssetAtPath<JobData>($"Assets/_Project/Scripts/Player/Job/SO/{name}.asset");
                Check(job != null && job.basicSkill != null, name + " 배정");
                foreach (int attack in new[] { 1, 10, 30, 101, 1234567 })
                {
                    decimal expected = BalanceMath.Damage(attack, multiplier) / cooldown;
                    if (name == "Elite_Mage")
                        expected = expected * .93m + BalanceMath.Damage(attack, .35m) / 10m;
                    Check(CombatPowerCalculator.CharacterDps(job, attack) == expected, name + " 기존 가동률·반올림·파동");
                }
            }
            Check(CombatPowerCalculator.CalculateCharacterPowerV1(30, 200) == 200, "시작 창병");
        }

        static void CheckMotion()
        {
            var capped = Player.CalculateSkillTiming(.1f, 3f);
            Check(capped.PlaybackSpeed == 3 && capped.AnimationDuration == 1 && capped.EffectiveInterval == 1, "3배속 상한");
            var slow = Player.CalculateSkillTiming(.01f, .02f);
            Check(slow.PlaybackSpeed == .35f && slow.EffectiveInterval == .1f, "최저 배속과 간격");
            var job = Object.Instantiate(AssetDatabase.LoadAssetAtPath<JobData>("Assets/_Project/Scripts/Player/Job/SO/Spearman.asset"));
            var skill = Object.Instantiate(job.basicSkill);
            try
            {
                job.basicSkill = skill;
                job.skills = Array.Empty<PlayerSkillSO>();
                skill.description = "{cooldown}";
                skill.baseCooldown = .1f;
                var action = new SkillAction { timing = ActionTiming.Motion,
                    effects = new[] { new Effect { kind = SkillEffectKind.Damage, value = 100 } } };
                skill.actions = new[] { action };
                Check(SandboxSession.AutoJob(AssetDatabase.LoadAssetAtPath<JobData>(
                    "Assets/_Project/Scripts/Player/Job/SO/Spearman.asset").basicSkill).jobName == "Spearman", "격리 직업");
                Check(SkillDescription.Numbers(skill, job: job)["cooldown"] == .48m &&
                    SkillSystem.GetJobSkillInfo(job)[0].Description == "0.48" &&
                    CombatPowerCalculator.CharacterDps(job, 120) == 250m, "짧은 모션 쿨다운과 설명·전투력");
                skill.baseCooldown = 2;
                Check(skill.EffectiveCooldown(job) == 2 && CombatPowerCalculator.CharacterDps(job, 120) == 60m, "긴 간격 유지");
                action.timing = ActionTiming.Immediate;
                skill.baseCooldown = .1f;
                skill.animationState = "Skill";
                skill.animationDuration = 2;
                Check(SkillDescription.Format(skill, job: job) == "0.1" &&
                    CombatPowerCalculator.CharacterDps(job, 120) == 1200m, "모션 이벤트를 쓰지 않는 시전");
            }
            finally
            {
                Object.DestroyImmediate(skill);
                Object.DestroyImmediate(job);
            }
        }

        static void CheckTemporary(MageTowerSkillSO source)
        {
            var mage = Object.Instantiate(source);
            var job = ScriptableObject.CreateInstance<JobData>();
            var player = ScriptableObject.CreateInstance<PlayerSkillSO>();
            var status = ScriptableObject.CreateInstance<StatusEffectSO>();
            try
            {
                mage.awakeningHitPeriod = 3;
                mage.awakeningHitIncrease = 3;
                Check(SkillPower.Units(mage, 10) == 14 + 4.285714m, "3각성마다 3회");
                mage.awakeningHitIncrease = 0;
                Check(SkillPower.Units(mage, 10) == 5 + 4.285714m, "고정 횟수");

                status.status = StatusType.Poison;
                status.policy = StackPolicy.Independent;
                var poison = new Effect { kind = SkillEffectKind.Status, effectKey = 2, status = status, duration = 5,
                    actions = new[] { new StatusAction { kind = EffectActionKind.Damage, interval = 1, value = 20 } } };
                var hit = new SkillAction { effects = new[] { new Effect { kind = SkillEffectKind.Damage, effectKey = 1, value = 100 } } };
                var apply = new SkillAction { effects = new[] { poison }, interval = 2 };
                player.baseCooldown = 10;
                player.actions = new[] { hit, apply };
                Check(SkillPower.Units(player) == 2m && SkillPower.Units(player) / (decimal)player.baseCooldown == .2m, "즉시와 주기 합산");
                player.actions = new[] { apply };
                apply.count = 2;
                Check(SkillPower.Units(player) == 2m, "독립 10틱");
                mage.actions = new[] { apply };
                apply.delivery = Delivery.Area;
                apply.target = SkillTarget.Enemies;
                apply.duration = 3;
                Check(SkillPower.Units(mage) == 2m, "장판과 독립인 중독 10틱");
                poison.endWithArea = true;
                Check(SkillPower.Units(mage) == .8m, "장판 안 중독 3틱과 1틱");
                poison.endWithArea = false;
                status.policy = StackPolicy.RefreshDuration;
                Check(SkillPower.Units(player) == 1.4m, "갱신 7틱");
                status.policy = StackPolicy.Ignore;
                Check(SkillPower.Units(player) == 1m, "무시 5틱");
                status.policy = StackPolicy.Strongest;
                Check(SkillPower.Units(player) == 1.4m, "동일 후보 갱신 7틱");
                apply.interval = 6;
                Check(SkillPower.Units(player) == 2m, "만료 뒤 두 번째 적용");
                player.actions = new[] { hit };
                job.basicSkill = player;
                job.skills = new[] { player, player, player };
                Check(CombatPowerCalculator.CharacterDps(job, 100) == 40m, "HUD 밖 세 번째 액티브");
                player.use = SkillUse.SelfPassive;
                Check(SkillPower.Units(player) == 0, "패시브 중복 제외");
            }
            finally
            {
                Object.DestroyImmediate(job);
                Object.DestroyImmediate(player);
                Object.DestroyImmediate(status);
                Object.DestroyImmediate(mage);
            }
        }
    }
}
