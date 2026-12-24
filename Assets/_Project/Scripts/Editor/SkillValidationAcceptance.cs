using System;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEngine;
using Object = UnityEngine.Object;
using static KingdomIdle.Combat.SkillValidation;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public static class SkillValidationAcceptance
    {
        // 등록 목록과 실제 에셋은 그대로 두고 한 번에 한 조건만 깨뜨린다.
        public static string Run()
        {
            var skill = ScriptableObject.CreateInstance<PlayerSkillSO>();
            var status = ScriptableObject.CreateInstance<StatusEffectSO>();
            var mage = ScriptableObject.CreateInstance<MageTowerSkillSO>();
            var texture = new Texture2D(2, 2);
            var icon = Sprite.Create(texture, new Rect(0, 0, 2, 2), Vector2.zero);
            int count = 0;
            void Check(bool ok, string label)
            {
                if (!ok) throw new InvalidOperationException("SkillValidation " + label);
                count++;
            }
            void Reject(string label) => Check(ExecutionError(skill) != null && RegistrationError(skill) != null, label);
            try
            {
                skill.id = 1999;
                skill.baseCooldown = 1;
                var a = AddAction(skill, ref skill.actions);
                var e = AddEffect(skill, a);
                Check(ExecutionError(skill) == null && RegistrationError(skill) != null, "unnamed preview");
                skill.nameKor = "검사";
                skill.description = "기본 피해";
                Check(ExecutionError(skill) == null && RegistrationError(skill) != null, "missing icon");
                skill.icon = icon;
                Check(RegistrationError(skill) == null && !Warnings(skill).Any(), "valid with no optional art");
                a.count = 2;
                Reject("zero interval");
                a.interval = 1;
                a.delivery = Delivery.Projectile;
                a.speed = 3;
                Reject("missing projectile");
                a.delivery = Delivery.Direct;
                a.target = SkillTarget.Allies;
                e.kind = SkillEffectKind.Push;
                Reject("push allies");
                e.kind = SkillEffectKind.Damage;
                a.target = (SkillTarget)999;
                Reject("missing target");
                a.target = SkillTarget.Enemy;
                var b = AddAction(skill, ref skill.actions, a);
                int original = b.actionKey;
                b.actionKey = a.actionKey;
                Reject("action key collision");
                b.actionKey = original;
                b.effects[0].effectKey = e.effectKey;
                Reject("effect key collision across actions");
                skill.actions = new[] { a };
                e.kind = SkillEffectKind.Status;
                e.duration = 1;
                Reject("missing status");
                e.status = status;
                var damage = new StatusAction { kind = EffectActionKind.Damage, interval = 2, value = 10 };
                e.actions = new[] { damage };
                Check(ExecutionError(skill) == null && Warnings(skill).Single().Contains("0회"), "zero ticks warning");
                e.actions = new[] { damage, damage };
                Reject("duplicate periodic damage");
                var heal = damage;
                heal.kind = EffectActionKind.Heal;
                e.actions = new[] { heal, heal };
                Reject("duplicate periodic heal");
                e.actions = new[] { damage, heal };
                Check(ExecutionError(skill) == null, "one periodic action of each kind");
                status.policy = StackPolicy.Additive;
                Reject("compound additive");
                e.actions = new[] { new StatusAction { kind = EffectActionKind.Stat, stat = CombatStat.Attack,
                    operation = StatOperation.PercentAdd, value = -60 } };
                Check(RegistrationError(skill) == null && Warnings(skill).Single().Contains("50%") &&
                    e.actions[0].value == -60, "attack cap does not edit authored value");
                e.actions[0].stat = CombatStat.AttackInterval;
                e.actions[0].operation = StatOperation.AttackSpeedPercentAdd;
                Check(ExecutionError(skill) == null && Warnings(skill).Single().Contains("20%"), "speed cap");
                status.policy = StackPolicy.Strongest;
                status.status = StatusType.Slow;
                e.actions[0].stat = CombatStat.MoveSpeed;
                e.actions[0].value = -90;
                Check(ExecutionError(skill) == null && Warnings(skill).Single().Contains("80%"), "slow cap");
                skill.use = SkillUse.SelfPassive;
                Reject("self passive on enemy");
                a.target = SkillTarget.Self;
                Check(ExecutionError(skill) == null, "self passive");
                mage.id = 999;
                mage.nameKor = "마탑 검사";
                mage.description = "일반 공격";
                mage.baseCooldown = 1;
                mage.icon = icon;
                var main = AddAction(mage, ref mage.actions);
                AddEffect(mage, main);
                main.addAwakeningHits = true;
                Check(ExecutionError(mage) != null, "awakening adds repeats without interval");
                main.interval = 1;
                Check(ExecutionError(mage) == null, "normal action fallback");
                mage.bloomCooldownMultiplier = 0;
                Check(ExecutionError(mage) != null, "zero bloom cooldown");
                mage.bloomCooldownMultiplier = 1;
                main.continuous = true;
                main.target = SkillTarget.Enemies;
                main.delivery = Delivery.Area;
                main.duration = 1;
                foreach (var kind in new[] { SkillEffectKind.Damage, SkillEffectKind.Heal, SkillEffectKind.Status })
                {
                    main.effects[0].kind = kind;
                    Check(ExecutionError(mage)?.Contains("반복 간격") == true, "continuous " + kind);
                }
                main.effects[0].kind = SkillEffectKind.Pull;
                Check(ExecutionError(mage) == null, "continuous movement");
                main.continuous = false;
                main.effects[0].kind = SkillEffectKind.Damage;
                CopyToBloom(mage);
                Check(ExecutionError(mage) == null, "same keys allowed across forms");
                mage.bloomActions[0].effects[0].effectKey = 0;
                Check(ExecutionError(mage) != null, "invalid bloom key");
                mage.bloomActions = Array.Empty<SkillAction>();
                foreach (int retired in new[] { 6, 8 })
                {
                    mage.id = retired;
                    Check(ExecutionError(mage) == null && RegistrationError(mage) != null, "retired id");
                }
                Check(SkillEditorWindow.SafeName("시험_스킬") && !SkillEditorWindow.SafeName("../개인") &&
                    !SkillEditorWindow.SafeName(@"C:\다른경로") && !SkillEditorWindow.CanTrash(skill, "Assets/Test.asset"),
                    "asset boundaries");
                return $"Skill validation {count} passed";
            }
            finally
            {
                Object.DestroyImmediate(skill);
                Object.DestroyImmediate(status);
                Object.DestroyImmediate(mage);
                Object.DestroyImmediate(icon);
                Object.DestroyImmediate(texture);
            }
        }
    }
}
