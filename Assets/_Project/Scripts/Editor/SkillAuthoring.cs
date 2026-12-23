using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    // Project 창의 복제도 새 에셋이다. 원본과 같은 경쟁 그룹을 물려받지 않는다.
    internal sealed class StatusGuidImporter : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] oldPaths)
        {
            foreach (string path in imported)
            {
                if (!path.EndsWith(".asset", StringComparison.Ordinal) ||
                    !SkillAuthoring.Roots.Any(root => path.StartsWith(root + "/", StringComparison.Ordinal)) ||
                    AssetDatabase.GetMainAssetTypeAtPath(path) != typeof(StatusEffectSO)) continue;
                var status = AssetDatabase.LoadAssetAtPath<StatusEffectSO>(path);
                if (status.Guid == AssetDatabase.AssetPathToGUID(path)) continue;
                status.SyncGuid();
                AssetDatabase.SaveAssetIfDirty(status);
            }
        }
    }

    public static class SkillAuthoring
    {
        internal static readonly string[] Roots = { "Assets/_Project", "Assets/MageTower" };
        public static IEnumerable<T> Assets<T>() where T : ScriptableObject =>
            AssetDatabase.FindAssets("t:" + typeof(T).Name, Roots)
                .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid)))
                .Where(asset => asset != null);

        public static int FirstId(SkillSO skill) => skill switch
        {
            PlayerSkillSO => 1000,
            MonsterSkillSO => 2000,
            MageTowerSkillSO => MageTowerSkillSO.IdOffset,
            _ => throw new ArgumentException("스킬 진영을 선택하세요.")
        };

        public static bool ValidId(SkillSO skill)
        {
            int first = FirstId(skill);
            return skill.SkillId >= first && skill.SkillId < first + 1000 && skill.SkillId != 3006 && skill.SkillId != 3008;
        }

        // 충돌을 해결할 때도 명시적으로 고른 미배포 사본만 이동한다.
        public static void AssignNewId(SkillSO skill)
        {
            var used = Assets<SkillSO>().Select(s => s.SkillId).ToHashSet();
            int first = FirstId(skill);
            for (int i = first; i < first + 1000; i++)
            {
                if (i == 3006 || i == 3008 || used.Contains(i)) continue;
                skill.id = skill is MageTowerSkillSO ? i - first : i;
                EditorUtility.SetDirty(skill);
                return;
            }
            throw new InvalidOperationException("발급 가능한 스킬 번호가 없습니다.");
        }

        public static SkillSO Create(Type type, string path, string name, SkillSO source = null)
        {
            var skill = source != null ? Object.Instantiate(source) : (SkillSO)ScriptableObject.CreateInstance(type);
            skill.nameKor = name;
            AssignNewId(skill);
            AssetDatabase.CreateAsset(skill, AssetDatabase.GenerateUniqueAssetPath(path));
            return skill;
        }

        public static SkillAction AddAction(SkillSO owner, ref SkillAction[] actions, SkillAction source = null)
        {
            var action = source == null ? new SkillAction() : JsonUtility.FromJson<SkillAction>(JsonUtility.ToJson(source));
            action.actionKey = owner.NewActionKey();
            foreach (var effect in action.effects) effect.effectKey = owner.NewEffectKey();
            ArrayUtility.Add(ref actions, action);
            EditorUtility.SetDirty(owner);
            return action;
        }

        public static Effect AddEffect(SkillSO owner, SkillAction action, Effect source = null)
        {
            var effect = source == null ? new Effect() : JsonUtility.FromJson<Effect>(JsonUtility.ToJson(source));
            effect.effectKey = owner.NewEffectKey();
            ArrayUtility.Add(ref action.effects, effect);
            EditorUtility.SetDirty(owner);
            return effect;
        }

        public static void CopyToBloom(MageTowerSkillSO skill)
        {
            // 형태는 다른 배열이지만 같은 키를 유지하면 동일 후보로 갱신된다.
            var copy = Object.Instantiate(skill);
            skill.bloomActions = copy.actions;
            Object.DestroyImmediate(copy);
            EditorUtility.SetDirty(skill);
        }

        public static void SeparateBloomEffect(MageTowerSkillSO skill, Effect effect)
        {
            int old = effect.effectKey;
            var owner = skill.bloomActions.Single(a => a.effects.Contains(effect));
            effect.effectKey = skill.NewEffectKey();
            string text = string.IsNullOrWhiteSpace(skill.bloomDescription) ? skill.description : skill.bloomDescription;
            text ??= "";
            string from = $":{owner.actionKey}:{old}";
            string to = $":{owner.actionKey}:{effect.effectKey}";
            skill.bloomDescription = text.Replace(from + "}", to + "}").Replace(from + ":", to + ":");
            EditorUtility.SetDirty(skill);
        }

        public static void AssignBasic(JobData job, PlayerSkillSO skill)
        {
            if (skill == null || skill.Use != SkillUse.Active)
                throw new ArgumentException("왕국군 기본 공격에는 액티브 스킬이 필요합니다.");
            Undo.RecordObject(job, "기본 공격 배정");
            job.basicSkill = skill;
            EditorUtility.SetDirty(job);
        }

        public static void AssignBasic(Scripts.Monster.Monster monster, MonsterSkillSO skill)
        {
            if (skill == null || skill.Use != SkillUse.Active)
                throw new ArgumentException("몬스터 기본 공격에는 액티브 스킬이 필요합니다.");
            using var serialized = new SerializedObject(monster);
            serialized.FindProperty("_basicSkill").objectReferenceValue = skill;
            serialized.ApplyModifiedProperties();
        }

        public static bool ValidKeys(SkillAction[] actions)
        {
            var actionKeys = new HashSet<int>();
            var effectKeys = new HashSet<int>();
            foreach (var action in actions)
            {
                if (action.actionKey <= 0 || !actionKeys.Add(action.actionKey)) return false;
                foreach (var effect in action.effects)
                    if (effect.effectKey <= 0 || !effectKeys.Add(effect.effectKey)) return false;
            }
            return true;
        }
    }
}
