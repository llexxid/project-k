using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using System.Linq;
using UnityEditor;
#endif

namespace KingdomIdle.MageTower
{
    [CreateAssetMenu(menuName = "KingdomIdle/MageTower/Skill Registry", fileName = "MageTowerSkillRegistry")]
    public class MageTowerSkillRegistrySO : ScriptableObject
    {
        public List<MageTowerSkillSO> skills = new List<MageTowerSkillSO>();

#if UNITY_EDITOR
        public const string RegistryPath = "Assets/MageTower/SO/MageTowerSkillList.asset";
        public const string TestOnly = "SkillTestOnly";
        public const string RemovedRemote = "SkillUnregisteredRemote", RemovedTest = "SkillUnregisteredTest";

        // 원본의 등록 순서를 유지하고 시험 전용만 번호순으로 덧붙인다. 미등록은 명시한 채널에만 기록한다.
        public static (List<MageTowerSkillSO> skills, int[] unregisteredMageIds) ForChannel(bool test)
        {
            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(RegistryPath);
            if (!registry || EditorUtility.IsDirty(registry) || registry.skills == null)
                throw new InvalidDataException("저장된 마탑 등록 목록을 확인하세요. " + RegistryPath);
            var active = new List<MageTowerSkillSO>(registry.skills);
            var extra = new List<MageTowerSkillSO>();
            var removed = new HashSet<int>();
            foreach (string guid in AssetDatabase.FindAssets("t:MageTowerSkillSO", new[] { "Assets/MageTower", "Assets/_Project" }))
            {
                var labels = AssetDatabase.GetLabels(new GUID(guid));
                bool include = test && labels.Contains(TestOnly);
                bool exclude = labels.Contains(test ? RemovedTest : RemovedRemote);
                if (!include && !exclude) continue;
                var skill = AssetDatabase.LoadAssetAtPath<MageTowerSkillSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!skill || EditorUtility.IsDirty(skill))
                    throw new InvalidDataException("저장된 마탑 스킬을 확인하세요. " + AssetDatabase.GUIDToAssetPath(guid));
                if (include) extra.Add(skill);
                if (exclude && (!MageSkillRules.IsStoredId(skill.id) || skill.id is 6 or 8 || !removed.Add(skill.id)))
                    throw new InvalidDataException($"미등록 번호가 중복되거나 잘못됐습니다. {skill.id}");
            }
            active.AddRange(extra.OrderBy(s => s.id));
            if (!MageSkillRules.ValidateRoster(active, out string error)) throw new InvalidDataException(error);
            if (active.Any(s => removed.Contains(s.id)))
                throw new InvalidDataException("같은 번호가 등록 목록과 미등록 목록에 모두 있습니다.");
            return (active, removed.OrderBy(id => id).ToArray());
        }
#endif
    }
}
