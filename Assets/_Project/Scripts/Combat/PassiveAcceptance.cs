#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.Combat
{
    public static class PassiveAcceptance
    {
        private static void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Passive: " + label);
        }

        public static string Run()
        {
            var db = AssetDatabase.LoadAssetAtPath<JobDatabase>("Assets/_Project/Scripts/Player/Job/SO/JobDatabase.asset");
            PlayerSkillSO Aura(string job) => db.GetJob(job).skills.Single(s => s.Use == SkillUse.PartyPassive);
            var knight = Aura("Knight");
            var mage = Aura("Mage");
            Check(knight == Aura("Elite_Knight") && mage == Aura("Elite_Mage") &&
                knight.SkillId == 1010 && mage.SkillId == 1011, "four job bindings");
            var shared = knight.actions.Single().effects.Single().status;
            Check(shared == mage.actions.Single().effects.Single().status && shared.policy == StackPolicy.Independent &&
                shared.Guid == AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(shared)), "shared status");
            var input = new CombatStatInput { Attack = 100, MaxHP = 100, AttackInterval = 1 };
            var actor = new Combatant();
            actor.Initialize(input);
            var jobs = new[] { db.GetJob("Knight"), db.GetJob("Elite_Knight"), db.GetJob("Spearman") };
            void Refresh(int slot = 0)
            {
                using (actor.BeginPermanentChange()) PartyPassiveEffectController.Refresh(actor, jobs, slot);
            }
            var active = actor.Effects.ActiveEffects;
            Refresh();
            Check(active.Count == 2 && actor.Stats.Profile.MaxHP == 120, "two independent providers");
            var retained = active.Single(e => e.SourceId == 1);
            actor.ApplyDamage(new DamageResult(200, false));
            Refresh();
            Check(actor.Health.IsDead && active.Count == 2 && actor.Stats.Final.MaxHP == 120, "death preserves auras");
            actor.Revive();
            actor.ApplyDamage(new DamageResult(20, false));
            jobs[0] = db.GetJob("Elite_Mage");
            var preview = PartyPassiveEffectController.Preview(actor, input, jobs, 0);
            Check(preview.Attack == 105 && preview.MaxHP == 115 && actor.Stats.Final.MaxHP == 120 &&
                actor.Health.CurrentHP == 100, "preview isolation");
            Refresh();
            Refresh();
            Check(preview.SameValues(actor.Stats.Profile) && active.Count == 2 && active.Contains(retained) &&
                actor.Health.CurrentHP == 100, "one provider changed, no duplicate or refill");

            var draft = ScriptableObject.CreateInstance<JobData>();
            var self = UnityEngine.Object.Instantiate(knight);
            try
            {
                draft.jobName = "Mage";
                jobs[0] = draft;
                draft.skills = new[] { self };
                Refresh();
                self.actions[0].effects[0].actions[0].value = 20;
                Refresh();
                Check(actor.Stats.Profile.MaxHP == 130 && active.Contains(retained) && active.Count == 2 &&
                    PartyPassiveEffectController.Preview(actor, input, jobs, 0).SameValues(actor.Stats.Profile),
                    "same effect key with new value replaces just that contribution");
                self.actions[0].effects[0].actions[0].value = 10;
                draft.skills = Array.Empty<PlayerSkillSO>();
                Refresh();
                Check(active.Single() == retained && actor.Stats.Profile.MaxHP == 110 && actor.Stats.Profile.Attack == 100,
                    "job name alone grants no aura");
                self.id = 1999;
                self.use = SkillUse.SelfPassive;
                var action = self.actions.Single();
                var extra = new Effect { kind = SkillEffectKind.Status, status = shared, effectKey = self.NewEffectKey(),
                    actions = new[] { new StatusAction { kind = EffectActionKind.Stat, stat = CombatStat.Defense,
                        operation = StatOperation.Flat, value = 7 } } };
                action.effects = new[] { action.effects.Single(), extra };
                draft.skills = new[] { mage, self, mage };
                Refresh();
                Check(actor.Stats.Profile.MaxHP == 125 && actor.Stats.Profile.Defense == 7 &&
                    actor.Stats.Profile.Attack == 105 && active.Count == 4, "multiple skills and effects");
                Refresh(1);
                Check(actor.Stats.Profile.SameValues(preview) && active.Count == 2 && active.Contains(retained),
                    "self passive stays on its owner");
                jobs[0] = null;
                Refresh(1);
                Check(active.Single() == retained && actor.Stats.Final.MaxHP == 110, "vacated slot");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(self);
                UnityEngine.Object.DestroyImmediate(draft);
            }
            return "Passive bindings, providers, death, preview, job switch, unassigned aura and multiple effects passed";
        }
    }
}
#endif
