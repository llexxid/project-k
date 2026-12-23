using System;
using System.Linq;
using System.Reflection;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using Scripts.Monster;
using UnityEditor;
using UnityEngine;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public static class SkillAuthoringAcceptance
    {
        static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("SkillAuthoring: " + message);
        }

        static void Reject(Action assign, string message)
        {
            try { assign(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("SkillAuthoring: " + message);
        }

        static T Reload<T>(T asset) where T : ScriptableObject
        {
            string path = AssetDatabase.GetAssetPath(asset);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            Resources.UnloadAsset(asset);
            Check(asset == null, path + " 언로드 실패");
            var loaded = AssetDatabase.LoadAssetAtPath<T>(path);
            Check(loaded != null, path + " 재로드 실패");
            return loaded;
        }

        public static string Run()
        {
            Check(!EditorApplication.isPlayingOrWillChangePlaymode, "Edit Mode에서 실행하세요.");
            const string parent = "Assets/_Project";
            string name = "SkillAcceptance_" + Guid.NewGuid().ToString("N");
            string root = parent + "/" + name;
            string guid = AssetDatabase.CreateFolder(parent, name);
            Check(!string.IsNullOrEmpty(guid) && AssetDatabase.GUIDToAssetPath(guid) == root, "임시 폴더 생성 실패");
            try
            {
                var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
                Check(registry != null, "마탑 등록 목록 누락");
                var roster = registry.skills.ToArray();
                var status = ScriptableObject.CreateInstance<StatusEffectSO>();
                status.status = StatusType.Poison;
                status.disposition = EffectDisposition.Debuff;
                AssetDatabase.CreateAsset(status, root + "/Poison.asset");
                status.SyncGuid();
                status = Reload(status);
                Check(!string.IsNullOrEmpty(status.Guid) && status.Guid == AssetDatabase.AssetPathToGUID(root + "/Poison.asset"), "상태 GUID");
                string duplicatePath = root + "/OtherPoison.asset";
                Check(AssetDatabase.CopyAsset(root + "/Poison.asset", duplicatePath), "상태 복제");
                var duplicate = Reload(AssetDatabase.LoadAssetAtPath<StatusEffectSO>(duplicatePath));
                Check(duplicate.Guid != status.Guid && duplicate.Guid == AssetDatabase.AssetPathToGUID(duplicatePath),
                    "복제한 상태가 원본과 같은 GUID를 사용합니다.");
                string otherRoot = "Assets/MageTower/" + name + ".asset";
                Check(AssetDatabase.CopyAsset(duplicatePath, otherRoot), "마탑 폴더로 상태 복제");
                try
                {
                    var other = Reload(AssetDatabase.LoadAssetAtPath<StatusEffectSO>(otherRoot));
                    Check(other.Guid != duplicate.Guid && other.Guid == AssetDatabase.AssetPathToGUID(otherRoot),
                        "폴더 간 복제 후 상태 GUID");
                }
                finally { Check(AssetDatabase.DeleteAsset(otherRoot), "마탑 폴더 시험 사본 정리"); }

                var player = CheckPlayer(root, status);
                CheckSnapshots(player, status);
                var monster = (MonsterSkillSO)Create(typeof(MonsterSkillSO), root + "/Monster.asset", "몬스터");
                monster = Reload(monster);
                Check(monster.SkillId >= 2000 && monster.SkillId < 3000 && ValidId(monster), "몬스터 번호");
                CheckAssignments(root, player, monster);
                var mage = CheckMage(root, status);
                Check(registry.skills.SequenceEqual(roster) && !registry.skills.Contains(mage), "미등록 마탑 스킬이 등록됨");
                return $"PASS 왕국군 {player.SkillId}, 몬스터 {monster.SkillId}, 마탑 {mage.SkillId}/{mage.id}, 상태 GUID, 복제·재발급·배정·저장·재로드";
            }
            finally
            {
                Check(AssetDatabase.AssetPathToGUID(root) == guid && AssetDatabase.GUIDToAssetPath(guid) == root,
                    "임시 폴더 GUID 변경, 삭제 중단 " + root);
                Check(AssetDatabase.DeleteAsset(root) && !AssetDatabase.IsValidFolder(root), "임시 폴더 정리 실패 " + root);
            }
        }

        static void CheckSnapshots(PlayerSkillSO skill, StatusEffectSO poison)
        {
            var a = new Combatant();
            var b = new Combatant();
            var input = new CombatStatInput { Attack = 100, MaxHP = 109 };
            a.Initialize(input);
            b.Initialize(input);
            var effect = new Effect { effectKey = 1, duration = 2, status = poison,
                actions = new[] { new StatusAction { kind = EffectActionKind.Damage, value = 10, interval = 1 } } };
            var before = JsonUtility.ToJson(skill);
            var captured = poison.Capture(EffectSource.JobSkill, skill.SkillId, effect, a.CaptureAttack(1), 109, out _);
            a.Effects.Apply(captured, new EffectContext(0));
            a.Effects.Apply(captured, new EffectContext(1));
            b.Effects.Apply(captured, new EffectContext(0));
            effect.actions[0].value = 50;
            a.Tick(2000000);
            b.Tick(1000000);
            Check(a.Health.CurrentHP == 69 && b.Health.CurrentHP == 99 && a.Effects.ActiveEffects.Count == 0 &&
                b.Effects.ActiveEffects.Count == 1 && JsonUtility.ToJson(skill) == before, "같은 정의의 독립 주기·만료");
            var shield = AssetDatabase.LoadAssetAtPath<StatusEffectSO>("Assets/_Project/ScriptableObjects/Skills/Status/Shield.asset");
            effect.status = shield;
            effect.actions[0] = new StatusAction { kind = EffectActionKind.Shield, value = 20 };
            var definition = shield.Capture(EffectSource.JobSkill, skill.SkillId, effect, a.CaptureAttack(1), 109, out _);
            a.Effects.Apply(definition, new EffectContext(0));
            Check(a.Health.ShieldHP == 21 && b.Health.ShieldHP == 0, "최대 체력 비례 보호막 내림");
        }

        static PlayerSkillSO CheckPlayer(string root, StatusEffectSO status)
        {
            string path = root + "/Player.asset";
            var player = (PlayerSkillSO)Create(typeof(PlayerSkillSO), path, "왕국군");
            int id = player.SkillId;
            Check(id >= 1000 && id < 2000 && ValidId(player), "왕국군 번호");
            var action = AddAction(player, ref player.actions);
            action.timing = ActionTiming.Impact;
            var effect = AddEffect(player, action);
            effect.kind = SkillEffectKind.Status;
            effect.status = status;
            effect.duration = 3;
            effect.actions = new[] { new StatusAction { kind = EffectActionKind.Damage, interval = 1, value = 25 } };
            var second = AddAction(player, ref player.actions, action);
            var extra = AddEffect(player, second, effect);
            Check(ValidKeys(player.actions) && second.effects[0].status == status && extra.status == status, "부분 복제 키와 참조");
            extra.actions[0].value = 35;
            Check(effect.actions[0].value == 25, "복제된 효과의 독립성");
            Array.Reverse(player.actions);
            Array.Reverse(second.effects);
            var removed = AddAction(player, ref player.actions, action);
            ArrayUtility.RemoveAt(ref player.actions, player.actions.Length - 1);
            player.nameKor = "변경된 이름";
            player = Reload(player);
            string guid = AssetDatabase.AssetPathToGUID(path);
            Check(AssetDatabase.RenameAsset(path, "Renamed") == "", "에셋 이름 변경");
            path = root + "/Renamed.asset";
            player = Reload(player);
            Check(AssetDatabase.AssetPathToGUID(path) == guid && player.nameKor == "변경된 이름" && player.SkillId == id,
                "이름 변경 후 GUID와 번호 보존");
            Check(player.actions[0].actionKey == second.actionKey && player.actions[0].effects[0].effectKey == extra.effectKey &&
                player.actions[0].effects[0].actions[0].value == 35 && player.actions[1].actionKey == action.actionKey &&
                player.actions[1].effects[0].effectKey == effect.effectKey && player.actions[1].effects[0].status == status,
                "순서 변경 후 내부 연결");
            var added = AddAction(player, ref player.actions, player.actions[1]);
            Check(added.actionKey > removed.actionKey && added.effects[0].effectKey > removed.effects[0].effectKey &&
                ValidKeys(player.actions), "삭제한 키 재사용");
            player = Reload(player);

            var copy = (PlayerSkillSO)Create(typeof(PlayerSkillSO), root + "/Copy.asset", player.nameKor, player);
            copy = Reload(copy);
            Check(copy.SkillId != id && ValidId(copy) && JsonUtility.ToJson(copy.actions[0]) == JsonUtility.ToJson(player.actions[0])
                && copy.actions[1].effects[0].status == status && copy.actions[2].actionKey == added.actionKey, "전체 복제");
            string latePath = root + "/Late.asset";
            Check(AssetDatabase.CopyAsset(path, latePath), "병합 충돌 준비");
            var late = AssetDatabase.LoadAssetAtPath<PlayerSkillSO>(latePath);
            var existing = Assets<SkillSO>().Where(skill => skill != late).ToDictionary(skill => skill, skill => skill.SkillId);
            Check(late.SkillId == id && existing.ContainsKey(player) && existing.ContainsKey(copy), "중복 ID 재현");
            int free = Enumerable.Range(1000, 1000).First(i => !existing.ContainsValue(i));
            AssignNewId(late);
            late = Reload(late);
            Check(late.SkillId == free && existing.All(item => item.Key.SkillId == item.Value), "미배포 사본만 재발급");
            return player;
        }

        static MageTowerSkillSO CheckMage(string root, StatusEffectSO status)
        {
            var used = Assets<MageTowerSkillSO>().Select(skill => skill.SkillId).ToHashSet();
            int id = Enumerable.Range(3000, 1000).Reverse().First(i => i != 3010 && i != 3006 && i != 3008 && !used.Contains(i));
            var mage = ScriptableObject.CreateInstance<MageTowerSkillSO>();
            mage.id = id - 3000;
            AssetDatabase.CreateAsset(mage, root + "/Mage.asset");
            var action = AddAction(mage, ref mage.actions);
            var shared = AddEffect(mage, action);
            shared.kind = SkillEffectKind.Status;
            shared.status = status;
            var original = AddEffect(mage, action, shared);
            CopyToBloom(mage);
            var split = mage.bloomActions[0].effects[1];
            Check(split.effectKey == original.effectKey, "개화 복제 시 후보 공유");
            int oldKey = original.effectKey;
            SeparateBloomEffect(mage, split);
            split.duration = 4;
            mage = Reload(mage);
            var normal = mage.actions[0];
            var bloom = mage.bloomActions[0];
            Check(mage.SkillId == id && mage.id == id - 3000 && ValidId(mage) && mage.Use == SkillUse.Active, "마탑 번호와 유형");
            Check(ValidKeys(mage.actions) && ValidKeys(mage.bloomActions) && normal.actionKey == bloom.actionKey &&
                normal.effects[0].effectKey == bloom.effects[0].effectKey && bloom.effects[0].status == status &&
                normal.effects[1].effectKey == oldKey && bloom.effects[1].effectKey != oldKey &&
                normal.effects[1].duration == 0 && bloom.effects[1].duration == 4, "개화 효과 공유와 분리");
            foreach (int invalid in new[] { -1, 6, 8, 1000 })
            {
                mage.id = invalid;
                Check(!ValidId(mage), "마탑 예약·범위 밖 번호 허용 " + invalid);
            }
            mage.id = id - 3000;
            return mage;
        }

        static void CheckAssignments(string root, PlayerSkillSO player, MonsterSkillSO monster)
        {
            var passive = (PlayerSkillSO)Create(typeof(PlayerSkillSO), root + "/Party.asset", "파티");
            passive.use = SkillUse.PartyPassive;
            passive = Reload(passive);
            var job = ScriptableObject.CreateInstance<JobData>();
            AssetDatabase.CreateAsset(job, root + "/Job.asset");
            job.jobName = "Elite_Knight";
            CombatPreparation.PrepareLegacyJob(job, 1.04f, 1.75f, 1.6f);
            Check(job.movSpeed == 1.7f && job.basicAttack.range == 1.04f && job.basicAttack.cooldown == 1.75f &&
                job.basicAttack.damageMultiplier == 1.6f && job.basicAttack.halfWidth == .52f && job.basicAttack.halfHeight == .28f,
                "미배정 직업의 기존 생성값");
            job.basicAttack.cooldown = 2.5f;
            AssignBasic(job, player);
            Reject(() => AssignBasic(job, passive), "패시브 기본 공격 허용");
            Reject(() => typeof(JobData).GetField("basicSkill").SetValue(job, monster), "왕국군에 몬스터 기본 공격 허용");
            job.skills = new[] { passive };
            Undo.ClearUndo(job);
            job = Reload(job);
            Check(job.basicSkill == player && job.skills.Single() == passive && job.basicAttack.cooldown == 2.5f, "직업 배정과 기존 값 보존");

            string originalJob = EditorJsonUtility.ToJson(job);
            string originalAttack = EditorJsonUtility.ToJson(player);
            string originalAura = EditorJsonUtility.ToJson(passive);
            CombatPreparation.PrepareLegacyJob(job, 4, 5, 6);
            Check(!EditorUtility.IsDirty(job) && EditorJsonUtility.ToJson(job) == originalJob &&
                EditorJsonUtility.ToJson(player) == originalAttack && EditorJsonUtility.ToJson(passive) == originalAura,
                "전투 재준비 시 배정된 직업과 기본 공격·오라 보존");

            var self = (MonsterSkillSO)Create(typeof(MonsterSkillSO), root + "/Self.asset", "자신");
            self.use = SkillUse.SelfPassive;
            self = Reload(self);
            string path = root + "/Goblin.prefab";
            Check(AssetDatabase.CopyAsset("Assets/_Project/Prefabs/Monster/Goblins/Goblin.prefab", path), "몬스터 프리팹 복제");
            var actor = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var target = actor.GetComponent<Monster>();
                AssignBasic(target, monster);
                Reject(() => AssignBasic(target, self), "몬스터 패시브 기본 공격 허용");
                var field = typeof(Monster).GetField("_basicSkill", BindingFlags.Instance | BindingFlags.NonPublic);
                Reject(() => field.SetValue(target, player), "몬스터에 왕국군 기본 공격 허용");
                using var data = new SerializedObject(target);
                var skills = data.FindProperty("_skills");
                skills.arraySize = 1;
                skills.GetArrayElementAtIndex(0).objectReferenceValue = self;
                data.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(actor, path, out bool saved);
                Check(saved, "몬스터 배정 저장");
            }
            finally { PrefabUtility.UnloadPrefabContents(actor); }

            actor = PrefabUtility.LoadPrefabContents(path);
            try
            {
                using var data = new SerializedObject(actor.GetComponent<Monster>());
                var skills = data.FindProperty("_skills");
                Check(data.FindProperty("_basicSkill").objectReferenceValue == monster &&
                    skills.arraySize == 1 && skills.GetArrayElementAtIndex(0).objectReferenceValue == self, "몬스터 배정 재로드");
            }
            finally { PrefabUtility.UnloadPrefabContents(actor); }
        }
    }
}
