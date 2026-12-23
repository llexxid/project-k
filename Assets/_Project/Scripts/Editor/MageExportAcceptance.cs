using System;
using System.IO;
using System.Linq;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using static KingdomIdle.EditorTools.MageExport;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    public static class MageExportAcceptance
    {
        public static string Run()
        {
            var remote = Validate(false);
            var test = Validate(true);
            var original = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(RegistryPath);
            Check(remote.skills.SequenceEqual(original.skills) &&
                test.skills.Take(remote.skills.Count).SequenceEqual(remote.skills), "기본 등록 순서");
            Check(test.skills.Skip(remote.skills.Count).All(s => AssetDatabase.GetLabels(s).Contains(MageTowerSkillRegistrySO.TestOnly)),
                "시험 전용 표식");
            foreach (int id in new[] { 0, 1, 2 })
                Check(!MageSkillRules.ValidateRoster(remote.skills.Where(s => s.id != id).ToList(), out string reason) &&
                    reason.Contains("Stage"), "최초 클리어 보상 연결 " + id);

            // 실제 목록과 지급된 스킬에 손대지 않고 제작 창과 같은 저장·재조회 경로를 실행한다.
            string name = "MageRegistration_" + Guid.NewGuid().ToString("N");
            string root = "Assets/_Project/" + name;
            string guid = AssetDatabase.CreateFolder("Assets/_Project", name);
            Check(!string.IsNullOrEmpty(guid) && AssetDatabase.GUIDToAssetPath(guid) == root, "시험 폴더 생성");
            try
            {
                var registry = Object.Instantiate(original);
                AssetDatabase.CreateAsset(registry, root + "/List.asset");
                string path = root + "/Skill.asset";
                var skill = (MageTowerSkillSO)SkillAuthoring.Create(typeof(MageTowerSkillSO), path, "시험", remote.skills[0]);
                AssetDatabase.SaveAssetIfDirty(skill);
                int id = skill.id;
                string skillGuid = AssetDatabase.AssetPathToGUID(path);

                void Expect(bool active, bool removedRemote, bool removedTest)
                {
                    var normal = Validate(false);
                    var trial = Validate(true);
                    Check(normal.skills.SequenceEqual(remote.skills) && trial.skills.Contains(skill) == active &&
                        trial.skills.Where(s => s != skill).SequenceEqual(test.skills), "채널별 등록");
                    Check(normal.unregisteredMageIds.Contains(id) == removedRemote &&
                        trial.unregisteredMageIds.Contains(id) == removedTest, "채널별 명시적 미등록");
                    Check(skill.id == id && AssetDatabase.AssetPathToGUID(path) == skillGuid, "원본 보존");
                }

                Expect(false, false, false);
                SetRegistration(registry, skill, Registration.Test);
                Expect(true, false, false);
                SetRegistration(registry, skill, Registration.Unregistered);
                Expect(false, false, true);
                SetRegistration(registry, skill, Registration.Test);
                Expect(true, false, false);
                SetRegistration(registry, skill, Registration.Default);
                Check(registry.skills.Last() == skill, "기본 등록");
                SetRegistration(registry, skill, Registration.Test);
                Expect(true, true, false);
                SetRegistration(registry, skill, Registration.Unregistered);
                Expect(false, true, true);
                AssetDatabase.SetLabels(skill, new[] { MageTowerSkillRegistrySO.TestOnly, MageTowerSkillRegistrySO.RemovedTest });
                try { Validate(true); throw new InvalidOperationException("활성·미등록 중복 허용"); }
                catch (InvalidDataException) { }
            }
            finally
            {
                Check(AssetDatabase.AssetPathToGUID(root) == guid && AssetDatabase.DeleteAsset(root), "시험 폴더 정리");
            }
            Check(Validate(false).skills.SequenceEqual(remote.skills) && Validate(true).skills.SequenceEqual(test.skills), "기존 목록 변경");
            return $"통과 · Remote {string.Join(", ", remote.skills.Select(s => s.id))} / Test {string.Join(", ", test.skills.Select(s => s.id))} · 추가·미등록·재등록·보상";
        }

        private static void Check(bool valid, string message)
        {
            if (!valid) throw new InvalidOperationException("마탑 지급 목록 검사 실패 · " + message);
        }
    }
}
