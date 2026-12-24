#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.Gacha;
using Newtonsoft.Json;
using UnityEngine;

namespace KingdomIdle.MageTower
{
    public static class MageSkillAcceptance
    {
#if UNITY_EDITOR
        // 타이틀을 거치지 않는 검사에서만 목록을 준비하고, 다른 검사의 등록 상태를 보존한다.
        internal sealed class RegistryScope : IDisposable
        {
            private readonly IReadOnlyList<MageTowerSkillSO> _previous = MageSkillRules.RegisteredSkills;

            public RegistryScope()
            {
                if (_previous.Count == 0) MageSkillRules.Bind(Scripts.Core.RemoteSkillContent.EditorRegistry.skills);
            }

            public void Dispose()
            {
                if (ReferenceEquals(_previous, MageSkillRules.RegisteredSkills)) return;
                if (_previous.Count == 0) MageSkillRules.Clear();
                else MageSkillRules.Bind(_previous);
            }
        }

        // 계정 전환과 네트워크가 없는 Edit Mode 등록 검사. Run()의 실거래 검사와 분리한다.
        public static object RunRegistry()
        {
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Mode only");
            var registry = UnityEditor.AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
            var previous = MageSkillRules.RegisteredSkills;
            var temporary = new List<MageTowerSkillSO>();
            MageTowerSkillSO Create(int id)
            {
                var skill = ScriptableObject.CreateInstance<MageTowerSkillSO>();
                temporary.Add(skill);
                skill.id = id;
                return skill;
            }
            void Require(bool condition, string label)
            {
                if (!condition) throw new InvalidOperationException("Mage registry: " + label);
            }
            try
            {
                MageSkillRules.Bind(registry.skills);
                Require(MageSkillRules.RegisteredIds.SequenceEqual(registry.skills.Select(s => s.id)), "live order");
                CheckForms(registry.skills, Require);
                var legacy = new[] { 0, 1, 2, 3, 4, 5, 7, 9 }.Select(Create).ToList();
                MageSkillRules.Bind(legacy);
                Require(MageSkillRules.IsStoredId(6) && MageSkillRules.IsStoredId(8) && !MageSkillRules.IsStoredId(-1) &&
                    !MageSkillRules.IsStoredId(1000) && !MageSkillRules.IsAvailable(10), "storage and roster are separate");
                var trial = legacy.Concat(new[] { Create(10), Create(32), Create(999) }).ToList();
                MageSkillRules.Bind(trial);
                var table = UnityEditor.AssetDatabase.LoadAssetAtPath<GachaTableSO>("Assets/Gacha/SO/GachaTable_MageTowerSkill.asset");
                var before = UnityEditor.EditorJsonUtility.ToJson(table);
                var preview = KingdomIdle.UGUI.GachaPanelController.PreviewRewards(table, MageSkillRules.RegisteredSkills);
                var draws = preview.Where(entry => entry.rewardType == eGachaRewardType.Skill).ToArray();
                Require(draws.Select(entry => entry.skillId).SequenceEqual(MageSkillRules.RegisteredIds) &&
                    draws.All(entry => entry.weight > 0 && entry.weight == draws[0].weight) &&
                    Mathf.Abs(draws.Sum(entry => entry.weight) / preview.Sum(entry => entry.weight) - .5f) < .0001f &&
                    UnityEditor.EditorJsonUtility.ToJson(table) == before, "equal preview odds without editing source");
                var state = new ProgressionState();
                QuestEconomy.Migrate(state);
                for (int ticket = 0; ticket < trial.Count; ticket++)
                {
                    var skill = MageSkillRules.SelectSkill(trial, ticket);
                    Require(skill.SkillId == 3000 + skill.id && MageSkillRules.RegisteredIds[ticket] == skill.id &&
                        MageSkillRules.Find(skill.id) == skill, "ticket " + ticket);
                    MageTowerManager.Grant(state, skill.id, MageSkillRules.DuplicateFragments);
                    MageTowerManager.Grant(state, skill.id, MageSkillRules.DuplicateFragments);
                    Require(state.MageSkills[skill.id].Fragments == MageSkillRules.DuplicateFragments, "duplicate " + skill.id);
                }
                Require(!MageSkillRules.ValidateRoster(Array.Empty<MageTowerSkillSO>()) &&
                    !MageSkillRules.ValidateRoster(trial.Concat(new MageTowerSkillSO[] { null }).ToList()), "empty or missing");
                foreach (int id in new[] { -1, 6, 8, 32, 1000 })
                    Require(!MageSkillRules.ValidateRoster(trial.Concat(new[] { Create(id) }).ToList()), "invalid or duplicate " + id);
                for (int id = 0; id < 3; id++)
                    Require(!MageSkillRules.ValidateRoster(trial.Where(s => s.id != id).ToList()), "missing stage reward " + id);
                state.MageSlots[0] = 999;
                state.MageSlots[1] = 32;
                state.MageSlots[2] = 10;
                state.MageSkills[999].Spent = 85;
                state.MageSkills[999].Enhance = 7;
                state.MageSkills[999].Awaken = 10;
                state.MageSkills[999].BloomEnabled = true;
                MageSkillRules.Bind(legacy);
                foreach (int id in new[] { -1, 6, 8, 10, 31, 32, 999, 1000 })
                {
                    Require(!MageSkillRules.IsAvailable(id), "unregistered " + id);
                    MageTowerManager.Grant(state, id, MageSkillRules.DuplicateFragments);
                }
                LocalProgression.Validate(state);
                var snapshot = MageSkillStateSnapshot.Capture(state);
                var stored = snapshot.skills.Single(s => s.id == 999);
                Require(snapshot.equippedSkillIds.SequenceEqual(new[] { 999,32,10,-1,-1 }) && snapshot.skills.Length == trial.Count &&
                    snapshot.skills.All(s => s.fragments == MageSkillRules.DuplicateFragments) && stored.enhance == 7 &&
                    stored.awakening == 10 && stored.bloomEnabled && stored.knowledgeSpent == 85, "stored, inactive and unchanged");
                return new { passed = true, live = registry.skills.Count, tickets = trial.Count };
            }
            finally
            {
                if (previous.Count == 0) MageSkillRules.Clear();
                else MageSkillRules.Bind(previous);
                foreach (var skill in temporary) UnityEngine.Object.DestroyImmediate(skill);
            }
        }
#endif

        private static void CheckForms(IReadOnlyList<MageTowerSkillSO> skills, Action<bool, string> check)
        {
            foreach (var skill in skills.Where(s => s.id < 10))
            {
                check((skill.DisplayIcon(true) != skill.DisplayIcon(false)) == skill.SupportsBloom,
                    "Distinct icon only for supported bloom: " + skill.id);
                if (skill.id is 2 or 9)
                    check(!skill.SupportsBloom && skill.DisplayName(true) == skill.nameKor &&
                        skill.ActionsFor(true) == skill.actions && skill.Coefficient(true) == 1m &&
                        skill.CriticalChanceFor(true) == skill.criticalChance &&
                        MageSkillRules.Cooldown(skill, 10, true) == MageSkillRules.Cooldown(skill, 10, false) &&
                        MageSkillRules.SingleTargetPowerUnits(skill, 10, true) == MageSkillRules.SingleTargetPowerUnits(skill, 10, false),
                        "Stale bloom cannot change fire tornado or void rift: " + skill.id);
                if (skill.id != 7) continue;
                var dawn = skill.ActionsFor(true).Single();
                check(skill.IsHealing && skill.SupportsBloom && skill.DisplayName(true) == "새벽의 성역" &&
                    dawn.target == SkillTarget.Ally && dawn.maxTargets == 2 && dawn.prefab && dawn.impactPrefab &&
                    dawn.delay == MageSkillRules.DawnWindup && dawn.interval == .7f &&
                    dawn.effects.All(e => e.kind == SkillEffectKind.Heal) &&
                    dawn.effects.Select(e => e.value).SequenceEqual(new[] { 110f, 55f }) &&
                    skill.bloomPowerMultiplier == 1.1f && skill.bloomAreaPowerMultiplier == .55f &&
                    MageSkillRules.HitCount(skill, 10, true) == 8 && MageSkillRules.SingleTargetPowerUnits(skill, 10, true) == 0,
                    "Dawn sanctuary wingbeats and two healing coefficients");
            }
        }

        public static object Run()
        {
            var checks = new List<string>();
            void Check(bool value, string label) { if (!value) throw new InvalidOperationException("MAGE ASSERT: " + label); checks.Add(label); }
            var mage = MageTowerManager.Instance;
            Check(mage != null && GachaManager.Instance != null, "Live managers available");
            var skills = mage.GetAllSkills();
            Check(MageSkillRules.ValidateRoster(skills), "Registered IDs, required stage rewards and retired exclusions");
            Check(mage.GetSkillById(6) == null && !mage.Equip(0,6), "Retired skill cannot be found or equipped");
            Check(mage.GetSkillById(8) == null && !mage.Equip(0,8), "Standalone meteor cannot be found or equipped");
            Check(skills.All(s=>s.IsHealing
                ? s.CriticalChanceFor(false)==0 && s.CriticalChanceFor(true)==0
                : s.CriticalChanceFor(false)==s.criticalChance && s.CriticalChanceFor(true)==(s.SupportsBloom ? s.bloomCriticalChance : s.criticalChance)),
                "Active form selects its own critical chance and healing never rolls");
            var rift = mage.GetSkillById(9);
            var pull = rift.actions.Single(a => a.effects.Any(e => e.kind == SkillEffectKind.Pull));
            var rim = rift.actions.Single(a => a.timing == ActionTiming.Periodic && a.effects.Any(e => e.kind == SkillEffectKind.Damage));
            Check(Mathf.Approximately(pull.radius, rim.radius * 1.5f) && Mathf.Approximately(rift.TargetRadius(false), pull.radius), "Void suction and aiming radius extend fifty percent beyond damage rim");
            Check(Enumerable.Range(0, skills.Count).Select(ticket => MageSkillRules.SelectSkill(skills, ticket).id)
                .SequenceEqual(MageSkillRules.RegisteredIds), "Every registered ID occupies one ticket");
            Check(skills.All(s=>s.icon!=null && s.actions.Length>0 && s.baseCooldown>0), "Every skill has art and usable base parameters");
            Check(mage.GetSkillById(0).bloomCooldownMultiplier==2 && !mage.GetSkillById(1).ActionsFor(true).SelectMany(a => a.effects)
                .Any(e => e.kind == SkillEffectKind.Status && e.status && e.status.status == StatusType.Stun), "Authored lightning cooldown; ice bloom does not stun");
            Check(skills.Where(s=>s.id is 4 or 5).All(s=>s.bloomName=="미정" && s.Coefficient(true) == 1.15m), "Unfinished bloom identities remain explicit with modest coefficient");
            Check(!mage.IsBloomEnabled(2) && !mage.IsBloomEnabled(9), "Fire tornado and void rift retain only the base form");
            CheckForms(skills, Check);
            var starfall = mage.GetSkillById(3);
            var meteor = starfall.ActionsFor(true);
            Check(starfall.bloomName == "메테오" && meteor.Any(a => a.delivery == Delivery.Fall && a.prefab) &&
                meteor.Any(a => a.delivery == Delivery.Area && a.prefab && a.duration == 3.5f) &&
                meteor.Any(a => !a.continuous && a.count == 35 && a.interval == .1f && a.duration == 3.5f && a.effects.Any(e =>
                    e.kind == SkillEffectKind.Status && e.endWithArea && e.duration == .2f && e.status && e.status.status == StatusType.Slow &&
                    e.actions.Any(t => t.kind == EffectActionKind.Stat && t.stat == CombatStat.MoveSpeed && Mathf.Approximately(t.value, -60f)))), "Meteor bloom art and field contract");
            Check(!starfall.CanAimWithBloom(false) && starfall.CanAimWithBloom(true), "Only meteor bloom supports ground dragging");
            var merge = new ProgressionState();
            QuestEconomy.Migrate(merge);
            merge.MageSkills[3]=new MageSave{Enhance=4,Awaken=3,Fragments=10,Spent=43};
            merge.MageSkills[8]=new MageSave{Enhance=7,Awaken=10,Fragments=13,Spent=78};
            merge.MageSlots[0]=8;
            Check(MageCatalogMigration.Apply(merge), "Meteor migration applies once");
            LocalProgression.Validate(merge);
            Check(merge.MageSkills[3].Enhance==7 && merge.MageSkills[3].Awaken==10 && merge.MageSkills[3].Spent==78 && merge.MageSkills[3].Fragments==59 && merge.Wallet[eCurrency.ArcaneKnowledge]==43 && merge.MageSlots[0]==3 && merge.MageSkills[3].BloomEnabled && !merge.MageSkills.ContainsKey(8), "Higher growth retained, duplicate spend/fragments refunded, slot and bloom preserved");
            Check(!MageCatalogMigration.Apply(merge) && merge.Wallet[eCurrency.ArcaneKnowledge]==43, "Meteor migration is idempotent");
            var duplicateSlots=new ProgressionState();duplicateSlots.MageSkills[3]=new MageSave();duplicateSlots.MageSkills[8]=new MageSave();duplicateSlots.MageSlots[0]=3;duplicateSlots.MageSlots[1]=8;
            QuestEconomy.Migrate(duplicateSlots);
            MageCatalogMigration.Apply(duplicateSlots);LocalProgression.Validate(duplicateSlots);
            Check(duplicateSlots.MageSlots[0]==3 && duplicateSlots.MageSlots[1]==-1 && duplicateSlots.MageSkills[3].Fragments==30, "Two equipped sources never produce duplicate slots");
            var old = JsonConvert.DeserializeObject<MageSave>("{\"Enhance\":7,\"Awaken\":4,\"Fragments\":13,\"Spent\":70}");
            Check(old.Enhance==7 && old.Awaken==4 && old.Fragments==13 && old.Spent==70 && !old.BloomEnabled, "Legacy snapshot retains progress and defaults bloom off");
            var draft = new ProgressionState();
            QuestEconomy.Migrate(draft);
            foreach (var skill in skills)
            {
                MageTowerManager.Grant(draft, skill.id, MageSkillRules.DuplicateFragments);
                Check(draft.MageSkills[skill.id].Fragments==0, "First unlock is not a duplicate: " + skill.id);
                MageTowerManager.Grant(draft, skill.id, MageSkillRules.DuplicateFragments);
                MageTowerManager.Grant(draft, skill.id);
                Check(draft.MageSkills[skill.id].Fragments==MageSkillRules.DuplicateFragments+1, "Duplicate yield and raw first-clear fragment remain separate: " + skill.id);
            }
            LocalProgression.Validate(draft);
            draft.MageSkills[9].BloomEnabled=true;
            bool rejected=false;try { LocalProgression.Validate(draft); } catch (InvalidDataException) { rejected=true; }
            Check(rejected, "Locked bloom is rejected in snapshots");
            draft.MageSkills[9].Awaken=10; LocalProgression.Validate(draft);
            draft.MageSkills[1000]=new MageSave();
            rejected=false;try { LocalProgression.Validate(draft); } catch (InvalidDataException) { rejected=true; }
            Check(rejected, "ID 1000 exceeds the account storage range");
            draft.MageSkills.Remove(1000); draft.MageSkills[9].Fragments=70000;
            var export=MageSkillStateSnapshot.Capture(draft);
            Check(export.skills.Single(s=>s.id==9).fragments==70000 && export.skills.Single(s=>s.id==9).bloomEnabled, "Versioned export preserves large fragment counts and bloom");
            rejected=false;try { MageTowerSkillCode.Pack(9,10,0,70000); } catch(ArgumentOutOfRangeException) { rejected=true; }
            Check(rejected,"Legacy packed code refuses silent fragment truncation");

            string migrationAccount = "mage-retirement-" + Guid.NewGuid().ToString("N");
            LocalProgression.OpenTestAccount(migrationAccount);
            Check(LocalProgression.Execute("qa-retired-save", s => {
                s.MageSkills[6] = new MageSave { Enhance = 7, Awaken = 4, Fragments = 13, Spent = 70 };
                s.MageSkills[9] = new MageSave { Enhance = 3 };
                s.MageSkills[3] = new MageSave { Enhance = 4, Awaken = 3, Fragments = 10, Spent = 43 };
                s.MageSkills[8] = new MageSave { Enhance = 7, Awaken = 10, Fragments = 13, Spent = 78 };
                s.Wallet[eCurrency.ArcaneKnowledge] = 0;
                s.MageSlots[0] = 6; s.MageSlots[1] = 9; s.MageSlots[2] = 8; return true;
            }), "Legacy loadout fixture saved");
            LocalProgression.OpenTestAccount(migrationAccount);
            Check(LocalProgression.State.MageSlots[0] == -1 && LocalProgression.State.MageSlots[1] == 9 &&
                LocalProgression.State.MageSkills[6].Spent == 70 && LocalProgression.State.MageSkills[6].Fragments == 13 &&
                LocalProgression.State.MageSkills[9].Enhance == 3, "Retirement preserves investment and other IDs, clears only retired slot");
            var diskMerge=JsonConvert.DeserializeObject<ProgressionState>(File.ReadAllText(LocalProgression.SnapshotPath));
            Check(diskMerge.MageSkills[3].Enhance==7 && diskMerge.MageSkills[3].Awaken==10 && diskMerge.MageSkills[3].BloomEnabled &&
                diskMerge.MageSkills[3].Fragments==59 && diskMerge.Wallet[eCurrency.ArcaneKnowledge]==43 && diskMerge.MageSlots[2]==3 &&
                !diskMerge.MageSkills.ContainsKey(8) && diskMerge.Modules.ContainsKey(MageCatalogMigration.MeteorArchive), "Opening an old save durably commits the meteor merge and audit archive");
            long migratedRevision = LocalProgression.State.Revision;
            LocalProgression.OpenTestAccount(migrationAccount);
            Check(LocalProgression.State.Revision == migratedRevision, "Retirement migration is idempotent");
            Check(LocalProgression.State.Wallet[eCurrency.ArcaneKnowledge]==43 && LocalProgression.State.MageSkills[3].Fragments==59, "Reopening never duplicates the meteor refund");

            // The caller restores its QA profile; this run never writes the gameplay profile.
            LocalProgression.OpenTestAccount("mage-acceptance-" + Guid.NewGuid().ToString("N"));
            Check(LocalProgression.Execute("qa-mage-fixture", s=>{
                s.Modules["imported"] = s.Modules["mage-imported"] = "1";
                s.Wallet[eCurrency.AncientCoin]=100000;
                foreach(var skill in skills)s.MageSkills[skill.id]=new MageSave{Fragments=55};
                return true;
            }), "Isolated fixture persisted");
            Check(!mage.SetBloomEnabled(0,true), "Bloom cannot unlock before awakening ten");
            for(int i=0;i<10;i++)Check(mage.Awaken(0), "Awakening step " +(i+1));
            Check(mage.GetFragments(0)==0 && !mage.Awaken(0), "Exactly 55 fragments reach the cap");
            Check(mage.SetBloomEnabled(0,true) && mage.IsBloomEnabled(0), "Bloom can be enabled at ten");
            string path=LocalProgression.SnapshotPath;
            var persisted=JsonConvert.DeserializeObject<ProgressionState>(File.ReadAllText(path));
            Check(persisted.MageSkills[0].BloomEnabled && persisted.MageSkills[0].Awaken==10, "Bloom and awakening persist together");
            Check(mage.SetBloomEnabled(0,false) && !mage.IsBloomEnabled(0), "Bloom can be disabled without losing awakening");
            long revision=LocalProgression.State.Revision;
            Check(!LocalProgression.TestFailedWrite(s=>{s.MageSkills[0].BloomEnabled=true;return true;}) && LocalProgression.State.Revision==revision && !mage.IsBloomEnabled(0), "Failed durable write does not publish bloom");

            var table=GachaManager.Instance.GetAllTables().Single(t=>t.gachaType==eGachaType.Skill);
            var rng=UnityEngine.Random.state;
            try
            {
                UnityEngine.Random.InitState(9162026);
                var before=LocalProgression.State.MageSkills.ToDictionary(p=>p.Key,p=>p.Value.Fragments);
                var expected=skills.ToDictionary(s => s.id, _ => 0); long knowledge=0; int skillRewards=0;
                for(int batch=0;batch<20;batch++)
                {
                    bool received=false;
                    GachaManager.Instance.TryPull(table,10, rewards=>{
                        received=true; Check(rewards.Count==10,"Ten results in batch "+batch);
                        foreach(var reward in rewards)
                            if(reward.rewardType==eGachaRewardType.Skill)
                            { Check(reward.amount==MageSkillRules.DuplicateFragments,"Result reports duplicate yield");expected[reward.skillId]+=reward.amount;skillRewards++; }
                            else knowledge+=reward.amount;
                    }, error=>throw new InvalidOperationException(error));
                    Check(received,"Transaction callback completed");
                }
                Check(LocalProgression.Balance(eCurrency.AncientCoin)==90000,"Two hundred pulls debit exactly ten thousand coins");
                Check(LocalProgression.Balance(eCurrency.ArcaneKnowledge)==knowledge,"Knowledge result totals reconcile");
                Check(skills.All(skill=>mage.GetFragments(skill.id)==before[skill.id]+expected[skill.id]),"Every per-skill fragment total reconciles with committed results");
                Check(skillRewards>0 && knowledge>0,"Seed exercises both reward categories");
            }
            finally { UnityEngine.Random.state=rng; }
            return new { passed=true, count=checks.Count, checks };
        }
    }
}
#endif
