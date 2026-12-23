using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private bool _showExport;

        partial void DrawExport()
        {
            _showExport = EditorGUILayout.Foldout(_showExport, "배포 준비 · 원격 주소와 서버 자료", true);
            if (!_showExport) return;
            if (Dirty || EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("편집 모드에서 저장한 원본으로만 배포를 준비할 수 있습니다.", MessageType.Info);
            using var disabled = new EditorGUI.DisabledScope(Dirty || EditorApplication.isPlayingOrWillChangePlaymode);
            if (GUILayout.Button("등록된 스킬의 원격 주소 동기화"))
            {
                try
                {
                    Scripts.Core.Parser.StageContentBuildScript.SyncSkillAddresses();
                    EditorUtility.DisplayDialog("스킬 원격 주소", "프로젝트의 주소를 동기화하고 연결된 에셋을 확인했습니다.", "확인");
                }
                catch (Exception ex) { EditorUtility.DisplayDialog("원격 주소 동기화 실패", FriendlyMessage(ex.Message), "확인"); }
            }
            EditorGUILayout.LabelField("마탑 지급 목록 내보내기", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("새 스킬은 CCD 배포를 검증하고 점검을 해제하면 지급 목록에 반영됩니다. 공유 서버 테스트에는 ‘KingdomIdle → Content → 공유 서버 시험 갱신 빌드’를 사용하세요. 이때는 mage.json을 따로 만들 필요가 없습니다.", MessageType.Info);
            EditorGUILayout.LabelField("불러올 목록 · " + MageExport.RegistryPath, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.LabelField("저장할 파일 · " + MageExport.Target, EditorStyles.wordWrappedMiniLabel);
            if (_registry != null && AssetDatabase.GetAssetPath(_registry) != MageExport.RegistryPath)
            {
                EditorGUILayout.HelpBox("‘마탑 스킬 목록에 등록’에서 위의 운영 목록을 선택해야 서버 자료를 내보낼 수 있습니다.", MessageType.Warning);
                return;
            }
            using var row = new EditorGUILayout.HorizontalScope();
            bool validate = GUILayout.Button("지급 목록 검사");
            bool generate = GUILayout.Button("서버 파일 생성 (mage.json)");
            if (!validate && !generate) return;
            try
            {
                string message = generate ? MageExport.Export() : "지급 목록 검사를 통과했습니다.\n" + MageExport.Validate();
                EditorUtility.DisplayDialog("마탑 지급 목록", message, "확인");
            }
            catch (Exception ex) { EditorUtility.DisplayDialog(generate ? "서버 파일 생성 실패" : "지급 목록 검사 실패", FriendlyMessage(ex.Message), "확인"); }
        }
    }

    public static class MageExport
    {
        internal const string RegistryPath = "Assets/MageTower/SO/MageTowerSkillList.asset";
        static string Server => Path.GetFullPath(Path.Combine(Application.dataPath, "../../IdleKingdom_Server_prototype"));
        internal static string Target => Path.Combine(Server, "AuthenticationFunction/Contents/Data/mage.json");

        public static string Validate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("플레이를 종료한 뒤 검사하세요.");
            string directory = Path.GetDirectoryName(Target);
            string project = Path.Combine(Server, "AuthenticationFunction/IdleKingdomFunction.csproj");
            string stages = Path.Combine(directory, "stages.json");
            if (!File.Exists(project) || !File.Exists(stages) || Directory.Exists(Target))
                throw new IOException($"서버 프로젝트와 자료 경로를 확인하세요. {Target}");
            foreach (string path in new[] { Server, Path.GetDirectoryName(project), Path.GetDirectoryName(directory),
                                            directory, project, stages, Target })
                if ((path != Target || File.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"연결 경로는 지원하지 않습니다. {path}");

            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(RegistryPath);
            if (registry == null || EditorUtility.IsDirty(registry))
                throw new InvalidDataException($"저장된 등록 목록을 확인하세요. {RegistryPath}");
            string json = Serialize(registry.skills, JArray.Parse(File.ReadAllText(stages)));
            foreach (var skill in registry.skills)
            {
                if (!AssetDatabase.Contains(skill) || EditorUtility.IsDirty(skill))
                    throw new InvalidDataException($"{skill.name} 원본을 먼저 저장하세요.");
                string error = SkillValidation.RegistrationError(skill);
                if (error != null) throw new InvalidDataException($"{skill.name} · {error}");
            }
            return json;
        }

        internal static string Serialize(IReadOnlyList<MageTowerSkillSO> skills, JArray stages)
        {
            if (!MageSkillRules.ValidateRoster(skills))
                throw new InvalidDataException("등록 목록의 빈 항목, 중복, 필수·폐기 번호와 범위를 확인하세요.");
            var ids = new HashSet<int>(skills.Select(s => s.id));
            if (stages.Count == 0) throw new InvalidDataException("서버 스테이지 목록이 비었습니다.");
            foreach (var stage in stages)
            {
                var reward = stage["FirstClear"] ?? throw new InvalidDataException("최초 클리어 보상이 누락됐습니다.");
                if (!(bool)reward["Defined"]) continue;
                int unlock = (int)reward["UnlockSkillId"];
                if (unlock != -1 && !ids.Contains(unlock) ||
                    (int)reward["SkillFragments"] > 0 && !ids.Contains((int)reward["FragmentSkillId"]))
                    throw new InvalidDataException($"스테이지 {stage["StageId"]} 보상에 미등록 스킬이 있습니다.");
            }
            return JsonConvert.SerializeObject(skills.Select(s => new { SkillId = s.id }), Formatting.Indented) + "\n";
        }

        public static string Export()
        {
            string json = Validate();
            string path = Target;
            if (File.Exists(path) && File.ReadAllText(path) == json) return $"변경 없음 · {path}";
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { File.Delete(temp); }
            return $"생성 완료 · {path}";
        }
    }
}
