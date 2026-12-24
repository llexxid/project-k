using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using static KingdomIdle.MageTower.MageTowerSkillRegistrySO;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private bool _showExport;

        partial void DrawExport()
        {
            _showExport = EditorGUILayout.Foldout(_showExport, "배포 준비 · 원격 주소와 지급 목록", true);
            if (!_showExport) return;
            if (Dirty || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("편집 모드에서 저장한 원본으로만 배포를 준비할 수 있습니다.", MessageType.Info);
            using var disabled = new EditorGUI.DisabledScope(Dirty || EditorApplication.isPlayingOrWillChangePlaymode);
            EditorGUILayout.HelpBox("기본 등록은 두 채널에, 시험 전용은 Test에만 포함됩니다. KingdomIdle → Content에서 채널별 갱신 빌드를 실행하세요. 지급 목록이 바뀌면 게시 전에 해당 채널의 점검을 시작하세요.", MessageType.Info);
            if (GUILayout.Button("등록된 스킬의 원격 주소 동기화"))
            {
                try
                {
                    Scripts.Core.Parser.StageContentBuildScript.SyncSkillAddresses();
                    EditorUtility.DisplayDialog("스킬 원격 주소", "프로젝트의 주소를 동기화하고 연결된 에셋을 확인했습니다.", "확인");
                }
                catch (Exception ex) { EditorUtility.DisplayDialog("원격 주소 동기화 실패", FriendlyMessage(ex.Message), "확인"); }
            }
            if (!GUILayout.Button("Remote · Test 지급 목록 검사")) return;
            try
            {
                string Summary(bool test)
                {
                    var (skills, removed) = MageExport.Validate(test);
                    return $"등록 {string.Join(", ", skills.Select(s => s.id))}\n미등록 {(removed.Length == 0 ? "없음" : string.Join(", ", removed))}";
                }
                EditorUtility.DisplayDialog("마탑 지급 목록", $"Remote\n{Summary(false)}\n\nTest\n{Summary(true)}", "확인");
            }
            catch (Exception ex) { EditorUtility.DisplayDialog("지급 목록 검사 실패", FriendlyMessage(ex.Message), "확인"); }
        }
    }

    public static class MageExport
    {
        internal const string RegistryPath = MageTowerSkillRegistrySO.RegistryPath;
        internal enum Registration { Default, Test, Unregistered }

        public static (List<MageTowerSkillSO> skills, int[] unregisteredMageIds) Validate(bool test)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 종료한 뒤 검사하세요.");
            var result = ForChannel(test);
            foreach (var skill in result.skills)
            {
                if (!AssetDatabase.Contains(skill) || EditorUtility.IsDirty(skill))
                    throw new InvalidDataException($"{skill.name} 원본을 먼저 저장하세요.");
                string error = SkillValidation.RegistrationError(skill);
                if (error != null) throw new InvalidDataException($"{skill.name} · {error}");
            }
            return result;
        }

        internal static void SetRegistration(MageTowerSkillRegistrySO registry, MageTowerSkillSO skill, Registration next)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorUtility.IsDirty(registry) || EditorUtility.IsDirty(skill))
                throw new InvalidOperationException("편집 모드에서 목록과 원본을 먼저 저장하세요.");
            if (!SkillAuthoring.ValidId(skill) || SkillAuthoring.Assets<SkillSO>().Any(s => s != skill && s.SkillId == skill.SkillId))
                throw new InvalidDataException($"스킬 번호 {skill.SkillId}의 중복·범위·폐기 여부를 확인하세요.");
            var path = AssetDatabase.GetAssetPath(skill);
            if (next == Registration.Default && (path.Contains("/Editor/") || path.IndexOf("QA_Workshop_", StringComparison.OrdinalIgnoreCase) >= 0))
                throw new InvalidDataException("기본 등록 전 프로젝트 창에서 원본의 GUID를 유지해 Editor 폴더 밖으로 옮기고 QA_Workshop_ 접두사를 제거하세요.");
            if (next != Registration.Unregistered && SkillValidation.RegistrationError(skill) is string error)
                throw new InvalidDataException(error);

            var list = new List<MageTowerSkillSO>(registry.skills);
            bool wasDefault = list.Remove(skill);
            if (next == Registration.Default) list.Add(skill);
            if (!MageSkillRules.ValidateRoster(list, out string reason)) throw new InvalidDataException(reason);

            // 기본 등록에서 빠진 경우에만 Remote의 미등록 이력을 남긴다.
            var labels = AssetDatabase.GetLabels(skill).ToList();
            bool remote = wasDefault || labels.Contains(RemovedRemote);
            labels.RemoveAll(l => l == TestOnly || l == RemovedRemote || l == RemovedTest);
            if (next == Registration.Test) labels.Add(TestOnly);
            if (next != Registration.Default && remote) labels.Add(RemovedRemote);
            if (next == Registration.Unregistered) labels.Add(RemovedTest);
            AssetDatabase.SetLabels(skill, labels.ToArray());
            if (wasDefault == (next == Registration.Default)) return;
            registry.skills = list;
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssetIfDirty(registry);
        }
    }
}
