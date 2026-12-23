using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.EditorTools;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;
using Object = UnityEngine.Object;

namespace Scripts.Core.Parser
{
    internal static class SkillContentBuildValidation
    {
        private const string Prefix = "Remote-Skills-";
        private const string Jobs = Prefix + "Jobs", Mage = Prefix + "Mage", Status = Prefix + "Status";
        private const string Monsters = Prefix + "Monster", Players = Prefix + "Player", FX = Prefix + "FX";

        internal static void Validate(List<AddressableAssetEntry> entries, List<string> labels,
            IEnumerable<AddressableAssetEntry> stageEntries, AddressableAssetSettings sync)
        {
            var catalog = Index(entries, labels);
            var db = Root<JobDatabase>(catalog, "JobDatabase", Jobs);
            var list = Root<MageTowerSkillRegistrySO>(catalog, "MageTowerSkillList", Mage);
            CheckRegistry(list);
            var rules = Root<StatusEffectRuleSO>(catalog, "StatusEffectRules", Status);
            var player = Root<GameObject>(catalog, "Lancer", Players);
            if (AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(player), true).Contains(AssetDatabase.GetAssetPath(db)))
                throw new BuildFailedException("Lancer가 직업 DB를 직접 또는 간접 참조합니다.");
            if (!player.GetComponent<ChangeJob>() || !player.GetComponent<Player>())
                throw new BuildFailedException("Lancer의 Player와 ChangeJob을 확인하세요.");
            try { rules.Validate(); }
            catch (Exception e) { throw new BuildFailedException("상태 규칙 오류 " + e.Message); }

            var paths = new Dictionary<string, string>();
            var ids = new Dictionary<int, SkillSO>();
            void Assign(SkillSO skill, string group)
            {
                CheckSkill(ids, skill);
                string path = AssetDatabase.GetAssetPath(skill);
                paths[path] = group;
            }

            if (!MageSkillRules.ValidateRoster(list.skills))
                throw new BuildFailedException("마탑 등록 목록 누락·중복·범위·폐기 번호 또는 최초 보상 연결 오류");
            foreach (var skill in list.skills) Assign(skill, Mage);

            var jobs = new HashSet<string>();
            foreach (var job in db.jobs)
            {
                if (!job || string.IsNullOrWhiteSpace(job.jobName) || !jobs.Add(job.jobName))
                    throw new BuildFailedException("직업 DB의 누락·중복 직업");
                CheckEntry(catalog, AssetDatabase.GetAssetPath(job), Jobs);
                if (!JobData.IsAvailable(job.jobName)) continue;
                if (!job.basicSkill || job.basicSkill.Use != SkillUse.Active || job.skills == null ||
                    job.skills.Contains(job.basicSkill) || job.skills.Distinct().Count() != job.skills.Length)
                    throw new BuildFailedException(job.jobName + " 기본 공격 또는 스킬 배정 오류");
                Assign(job.basicSkill, Jobs);
                foreach (var skill in job.skills) Assign(skill, Jobs);
            }
            foreach (string id in new[] { "Spearman", "Knight", "Elite_Knight", "Mage", "Elite_Mage" })
                if (!jobs.Contains(id)) throw new BuildFailedException("필수 직업 누락 " + id);

            foreach (var entry in stageEntries)
            {
                if (!Enum.IsDefined(typeof(eMonsterType), entry.address)) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.AssetPath);
                var monster = prefab != null ? prefab.GetComponent<Scripts.Monster.Monster>() : null;
                if (!monster || !monster.BasicSkill || !monster.BasicSkill.SupportsBasicAttack())
                    throw new BuildFailedException("몬스터 기본 공격 누락 또는 잘못된 배정 " + entry.address);
                Assign(monster.BasicSkill, Monsters);
                using var serialized = new SerializedObject(monster);
                var extra = serialized.FindProperty("_skills");
                var assigned = new HashSet<MonsterSkillSO> { monster.BasicSkill };
                for (int i = 0; i < extra.arraySize; i++)
                {
                    var skill = extra.GetArrayElementAtIndex(i).objectReferenceValue as MonsterSkillSO;
                    if (!assigned.Add(skill)) throw new BuildFailedException("몬스터 중복 배정 " + entry.address);
                    Assign(skill, Monsters);
                }
            }

            var roots = new Object[] { db, list, rules, player }.Select(x => AssetDatabase.GetAssetPath(x));
            var reachable = new HashSet<string>(AssetDatabase.GetDependencies(roots.Concat(paths.Keys).ToArray(), true));
            var skills = new HashSet<string>(paths.Keys);

            foreach (string path in reachable)
            {
                if (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(StatusEffectSO))
                {
                    paths[path] = Status;
                    var status = AssetDatabase.LoadAssetAtPath<StatusEffectSO>(path);
                    if (!status || status.Guid != AssetDatabase.AssetPathToGUID(path))
                        throw new BuildFailedException("상태 GUID 불일치 " + path);
                }
            }
            if (sync != null)
            {
                SyncAddresses(sync, catalog, paths, reachable);
                return;
            }
            foreach (var pair in paths) CheckEntry(catalog, pair.Key, pair.Value);
            foreach (var pair in catalog)
                if (!reachable.Contains(pair.Key))
                    throw new BuildFailedException("미등록 또는 미사용 스킬 그룹 에셋 " + pair.Key);
            CheckInclusion(entries, skills, reachable, AssetDatabase.GetAssetPath(player));
        }

        // 제작 창의 명시적 동기화에서만 자동 주소를 변경한다. 기존 아틀라스와 다른 그룹의 소유권은 유지한다.
        private static void SyncAddresses(AddressableAssetSettings settings, Dictionary<string, AddressableAssetEntry> catalog,
            Dictionary<string, string> paths, HashSet<string> reachable)
        {
            var obsolete = catalog.Where(p => !reachable.Contains(p.Key)).Select(p => p.Value).ToArray();
            foreach (var entry in obsolete)
                if (entry.address != "Skill/" + entry.guid || !entry.labels.SetEquals(new[] { "Remote" }))
                    throw new BuildFailedException("수동 주소의 연결을 확인하세요. " + entry.address);

            var sources = settings.FindGroup("Local-Shared-SkillSprites").entries
                .Select(e => AssetDatabase.LoadAssetAtPath<SpriteAtlas>(e.AssetPath))
                .SelectMany(a => a.GetPackables()).Select(AssetDatabase.GetAssetPath).ToArray();
            foreach (string path in AssetDatabase.GetDependencies(paths.Keys.ToArray(), false))
            {
                if (!path.StartsWith("Assets/") || settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path), true) != null)
                    continue;
                var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                if (type == typeof(Texture2D) && sources.Any(s => path == s || path.StartsWith(s + "/"))) continue;
                if (type == typeof(GameObject) || type == typeof(AudioClip) || type == typeof(Texture2D) ||
                    type == typeof(Material) || typeof(RuntimeAnimatorController).IsAssignableFrom(type))
                    paths[path] = FX;
            }

            var additions = paths.Where(p => !catalog.ContainsKey(p.Key)).ToArray();
            foreach (var pair in additions)
            {
                string guid = AssetDatabase.AssetPathToGUID(pair.Key);
                if (settings.FindGroup(pair.Value) == null || settings.FindAssetEntry(guid, true) != null)
                    throw new BuildFailedException("기존 그룹을 확인하세요. " + pair.Value + " " + pair.Key);
                CheckTestPath(pair.Key, AssetDatabase.GetLabels(new GUID(guid)).Contains("SkillTestOnly"),
                    SessionState.GetBool("ProjectK.SkillTestBuild", false));
            }
            var previous = obsolete.Select(e => (entry: e, group: e.parentGroup)).ToArray();
            var changed = previous.Select(p => p.group).Concat(additions.Select(a => settings.FindGroup(a.Value))).Distinct().ToArray();
            try
            {
                foreach (var entry in obsolete) settings.RemoveAssetEntry(entry.guid);
                foreach (var pair in additions)
                {
                    string guid = AssetDatabase.AssetPathToGUID(pair.Key);
                    var entry = settings.CreateOrMoveEntry(guid, settings.FindGroup(pair.Value));
                    entry.address = "Skill/" + guid;
                    entry.SetLabel("Remote", true);
                }
                StageContentBuildValidation.Validate(settings);
            }
            catch
            {
                foreach (var pair in additions) settings.RemoveAssetEntry(AssetDatabase.AssetPathToGUID(pair.Key));
                foreach (var (entry, group) in previous) settings.MoveEntry(entry, group);
                throw;
            }
            foreach (var group in changed) AssetDatabase.SaveAssetIfDirty(group);
            if (changed.Length > 0) AssetDatabase.SaveAssetIfDirty(settings);
        }

        internal static Dictionary<string, AddressableAssetEntry> Index(List<AddressableAssetEntry> entries, List<string> labels)
        {
            var catalog = new Dictionary<string, AddressableAssetEntry>();
            if (!labels.Contains("Remote")) throw new BuildFailedException("Remote 라벨 누락");
            foreach (var entry in entries.Where(e => e.parentGroup.Name.StartsWith(Prefix, StringComparison.Ordinal)))
            {
                var group = entry.parentGroup;
                var schema = group.GetSchema<BundledAssetGroupSchema>();
                if (!StageDataGenerator.IsRemoteGroup(group) || !schema.IncludeAddressInCatalog ||
                    !schema.IncludeLabelsInCatalog || !entry.labels.Contains("Remote") || !schema.IncludeInBuild ||
                    schema.BundleMode != BundledAssetGroupSchema.BundlePackingMode.PackTogether ||
                    group.GetSchema<ContentUpdateGroupSchema>()?.StaticContent != false)
                    throw new BuildFailedException("스킬 원격 경로·묶음·갱신·라벨 설정 오류 " + group.Name);
                string path = entry.AssetPath;
                if (string.IsNullOrWhiteSpace(entry.address) || string.IsNullOrEmpty(path) ||
                    entry.MainAssetType == typeof(object) || AssetDatabase.IsValidFolder(path) || !catalog.TryAdd(path, entry))
                    throw new BuildFailedException("끊긴 주소 또는 중복 에셋 " + entry.address);
                if (labels.Contains(entry.address) || entries.Any(e => e != entry && e.address == entry.address &&
                    e.parentGroup.GetSchema<BundledAssetGroupSchema>().IncludeAddressInCatalog))
                    throw new BuildFailedException("스킬 주소 충돌 " + entry.address);
                var type = entry.MainAssetType;
                bool allowed = group.Name switch
                {
                    Jobs => type == typeof(JobDatabase) || type == typeof(JobData) || type == typeof(PlayerSkillSO),
                    Mage => type == typeof(MageTowerSkillRegistrySO) || type == typeof(MageTowerSkillSO) || type == typeof(MageTowerGrowthSO),
                    Status => type == typeof(StatusEffectRuleSO) || type == typeof(StatusEffectSO),
                    Monsters => type == typeof(MonsterSkillSO),
                    Players or FX => type == typeof(GameObject) || type == typeof(Texture2D) || type == typeof(AudioClip) ||
                        type == typeof(Material) || typeof(RuntimeAnimatorController).IsAssignableFrom(type),
                    _ => false
                };
                if (!allowed) throw new BuildFailedException("스킬 그룹과 타입 불일치 " + group.Name + " " + path);
            }
            return catalog;
        }

        internal static T Root<T>(Dictionary<string, AddressableAssetEntry> catalog, string address, string group)
            where T : Object
        {
            var root = catalog.Values.SingleOrDefault(e => e.address == address);
            if (root == null || root.parentGroup.Name != group || root.MainAssetType != typeof(T))
                throw new BuildFailedException("필수 원격 주소 누락 또는 타입 불일치 " + address);
            var asset = AssetDatabase.LoadAssetAtPath<T>(root.AssetPath);
            if (!asset) throw new BuildFailedException("원격 원본 로드 실패 " + address);
            return asset;
        }

        private static void CheckEntry(Dictionary<string, AddressableAssetEntry> catalog, string path, string group)
        {
            if (!catalog.TryGetValue(path, out var entry) || entry.parentGroup.Name != group)
                throw new BuildFailedException("등록 에셋의 원격 그룹 오류 " + group + " " + path);
        }

        internal static void CheckRegistry(MageTowerSkillRegistrySO registry)
        {
            if (AssetDatabase.GetAssetPath(registry) != MageExport.RegistryPath)
                throw new BuildFailedException("마탑 원격 주소와 서버 추출 원본이 다릅니다. " + MageExport.RegistryPath);
        }

        internal static void CheckSkill(Dictionary<int, SkillSO> ids, SkillSO skill)
        {
            if (!skill) throw new BuildFailedException("스킬 참조 누락");
            if (ids.TryGetValue(skill.SkillId, out var existing))
            {
                if (existing != skill) throw new BuildFailedException("스킬 ID 중복 " + skill.SkillId);
                return;
            }
            string error = SkillValidation.RegistrationError(skill);
            if (error != null) throw new BuildFailedException(skill.name + " " + error);
            ids.Add(skill.SkillId, skill);
            using var data = new SerializedObject(skill);
            var field = data.GetIterator();
            while (field.Next(true))
                if (field.propertyType == SerializedPropertyType.ObjectReference && field.objectReferenceValue == null &&
                    field.objectReferenceInstanceIDValue != 0 && field.name.EndsWith("prefab", StringComparison.OrdinalIgnoreCase))
                    Debug.LogWarning(skill.name + " 선택 연출 유실 " + field.propertyPath, skill);
        }

        private static void CheckInclusion(List<AddressableAssetEntry> entries, HashSet<string> skills,
            HashSet<string> reachable, string player)
        {
            var roots = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path)
                .Concat(PlayerSettings.GetPreloadedAssets().Where(a => a != null).Select(AssetDatabase.GetAssetPath))
                .Concat(AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/") &&
                    p.Contains("/Resources/") && !p.Contains("/Editor/") && !AssetDatabase.IsValidFolder(p)));
            var apk = new HashSet<string>(AssetDatabase.GetDependencies(roots.Distinct().ToArray(), true));
            var included = entries.Select(e => e.AssetPath).Where(p => !string.IsNullOrEmpty(p) && p.StartsWith("Assets/"));
            var bundles = AssetDatabase.GetDependencies(included.Distinct().ToArray(), true);
            bool testBuild = SessionState.GetBool("ProjectK.SkillTestBuild", false);
            var testOnly = new HashSet<string>(AssetDatabase.FindAssets("l:SkillTestOnly").Select(AssetDatabase.GUIDToAssetPath));
            foreach (string path in apk.Union(bundles))
            {
                if (!path.StartsWith("Assets/") || path.EndsWith(".cs")) continue;
                if (path == player && apk.Contains(path)) throw new BuildFailedException("APK의 Lancer 참조 " + path);
                CheckTestPath(path, testOnly.Contains(path), testBuild);
                if (!path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)) continue;
                var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                if (type == null) continue;
                bool skill = typeof(SkillSO).IsAssignableFrom(type);
                if (!skill && type != typeof(JobDatabase) && type != typeof(JobData) &&
                    type != typeof(MageTowerSkillRegistrySO) && type != typeof(MageTowerGrowthSO) &&
                    type != typeof(StatusEffectSO) && type != typeof(StatusEffectRuleSO)) continue;
                CheckData(path, apk.Contains(path), reachable.Contains(path), !skill || skills.Contains(path));
            }
        }

        internal static void CheckData(string path, bool local, bool reached, bool assigned)
        {
            if (local) throw new BuildFailedException("스킬 자료가 APK에 포함됨 " + path);
            if (!reached || !assigned) throw new BuildFailedException("미등록 스킬 자료가 빌드에 포함됨 " + path);
        }

        internal static void CheckTestPath(string path, bool labelled, bool testBuild)
        {
            if (!testBuild && (labelled || path.IndexOf("QA_Workshop_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                path.IndexOf("/Editor/Tests/", StringComparison.OrdinalIgnoreCase) >= 0))
                throw new BuildFailedException("일반 빌드의 시험 자료 " + path);
        }
    }
}
