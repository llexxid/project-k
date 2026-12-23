using System;
using System.IO;
using System.Linq;
using KingdomIdle.MageTower;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.EditorTools
{
    public static class MageExportAcceptance
    {
        // 실제 파일은 읽기만 한다. 시험용 번호는 메모리에서만 유지한다.
        public static string Run()
        {
            string json = MageExport.Validate();
            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(MageExport.RegistryPath);
            int[] registered = registry.skills.Select(s => s.id).ToArray();
            CheckRows(json, registered);

            var ids = new[] { 0, 32, 1, 2, 999, 10 };
            var skills = new MageTowerSkillSO[ids.Length];
            var stages = JArray.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(MageExport.Target), "stages.json")));
            try
            {
                for (int i = 0; i < skills.Length; i++)
                {
                    skills[i] = ScriptableObject.CreateInstance<MageTowerSkillSO>();
                    skills[i].id = ids[i];
                }
                if (skills[5].SkillId != 3010) throw new InvalidOperationException("SO 3010 ↔ 계정 10");
                CheckRows(MageExport.Serialize(skills, stages), ids);
                Reject(Array.Empty<MageTowerSkillSO>(), stages);
                Reject(skills.Concat(new MageTowerSkillSO[] { null }).ToArray(), stages);
                foreach (int missing in new[] { 0, 1, 2 })
                    Reject(skills.Where(s => s.id != missing).ToArray(), stages);
                foreach (int bad in new[] { -1, 6, 8, 1000, 32 })
                {
                    skills[5].id = bad;
                    Reject(skills, stages);
                }
                skills[5].id = 10;
                var reward = new JObject { ["Defined"] = true, ["UnlockSkillId"] = 99, ["SkillFragments"] = 0 };
                var other = new JArray(new JObject { ["StageId"] = 123, ["FirstClear"] = reward });
                Reject(skills, other);
                reward["UnlockSkillId"] = -1;
                reward["SkillFragments"] = 1;
                reward["FragmentSkillId"] = 99;
                Reject(skills, other);
            }
            finally
            {
                foreach (var skill in skills)
                    if (skill != null) UnityEngine.Object.DestroyImmediate(skill);
            }
            if (MageExport.Validate() != json) throw new InvalidOperationException("운영 목록 변경");
            return $"통과 · 등록 ID {string.Join(", ", registered)} · 시험 ID 및 보상 참조 검사";
        }

        public static string VerifyGenerated()
        {
            if (!JToken.DeepEquals(JArray.Parse(MageExport.Validate()), JArray.Parse(File.ReadAllText(MageExport.Target))))
                throw new InvalidOperationException("운영 등록 목록과 mage.json이 다릅니다.");
            return "등록 목록과 서버 입력 일치";
        }

        static void CheckRows(string json, int[] ids)
        {
            var rows = JArray.Parse(json);
            if (rows.Any(r => r.Count() != 1 || r["SkillId"]?.Type != JTokenType.Integer) ||
                !rows.Select(r => (int)r["SkillId"]).SequenceEqual(ids))
                throw new InvalidOperationException("마탑 서버 필드 또는 순서 오류");
        }

        static void Reject(MageTowerSkillSO[] skills, JArray stages)
        {
            try { MageExport.Serialize(skills, stages); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("잘못된 등록 목록 또는 보상이 허용됐습니다.");
        }
    }
}
