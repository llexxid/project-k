using System;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using Scripts.Monster;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private JobData _job;
        private GameObject _monster;
        private MageTowerSkillRegistrySO _registry;
        private bool _basic, _assign;

        private void DrawAssignment()
        {
            if (_original is MageTowerSkillSO && AssetDatabase.GetLabels(_original).Contains("SkillTestOnly"))
            {
                EditorGUILayout.HelpBox("에디터 전용 시험 스킬입니다. 배포용 마탑 목록에는 추가하지 않습니다.", MessageType.Info);
                return;
            }
            _assign = EditorGUILayout.Foldout(_assign, "배정 · 저장한 원본 사용", true);
            if (!_assign) return;
            if (_original is MageTowerSkillSO)
            {
                _registry ??= AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
                _registry = Asset("등록 목록", _registry);
                if (_registry == null) return;
            }
            else
            {
                if (_original is PlayerSkillSO)
                {
                    _basic = _original.Use == SkillUse.Active && EditorGUILayout.Toggle("기본 공격으로 배정", _basic);
                    _job = Asset("직업", _job);
                    if (_job == null) return;
                    if (!_basic && _original.Use == SkillUse.Active && !_job.skills.Contains(_original) &&
                        _job.skills.Count(s => s != null && s.Use == SkillUse.Active) >= 2)
                        EditorGUILayout.HelpBox("세 번째 이후 액티브는 실행되지만 HUD에 표시되지 않습니다.", MessageType.Warning);
                }
                else
                {
                    EditorGUILayout.LabelField("몬스터 기본 공격으로 배정");
                    _monster = Asset("몬스터 프리팹", _monster);
                    if (_monster == null) return;
                }
            }
            if (!GUILayout.Button("선택한 대상에 배정")) return;
            string error = Assign();
            if (error == string.Empty) return;
            if (error != null) EditorUtility.DisplayDialog("배정 중단", error, "확인");
            else { _references = null; ShowNotification(new GUIContent("배정 완료")); }
        }

        private string Assign()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Dirty) return "편집 모드에서 변경사항을 먼저 저장하세요.";
            string error = SkillValidation.RegistrationError(_original);
            if (error != null) return error;
            if (_saved != EditorJsonUtility.ToJson(_original)) return "원본이 변경됐습니다. 되돌리기로 불러오세요.";
            if (Assets<SkillSO>().Any(s => s != _original && s.SkillId == _original.SkillId)) return "중복 ID를 먼저 해결하세요.";
            if (_original is MageTowerSkillSO mage)
            {
                string path = AssetDatabase.GetAssetPath(_registry);
                if (!(path.StartsWith("Assets/MageTower/") || path.StartsWith(Root + "/"))) return "마탑 등록 목록을 선택하세요.";
                if (_registry.skills.Any(s => s == null || s.SkillId == mage.SkillId)) return "빈 항목 또는 동일한 번호가 있습니다.";
                if (!EditorUtility.DisplayDialog("마탑 등록", $"계정 번호 {mage.id}을 다음 목록에 추가할까요?\n{path}", "등록", "취소")) return string.Empty;
                Undo.RecordObject(_registry, "마탑 스킬 등록");
                _registry.skills.Add(mage);
                EditorUtility.SetDirty(_registry);
                AssetDatabase.SaveAssetIfDirty(_registry);
            }
            else if (_original is PlayerSkillSO player)
            {
                string path = AssetDatabase.GetAssetPath(_job);
                if (!path.StartsWith("Assets/_Project/") || !JobData.IsAvailable(_job.jobName)) return "사용 가능한 프로젝트 직업을 선택하세요.";
                if (_job.basicSkill == player || _job.skills.Contains(player)) return "이미 배정된 스킬입니다.";
                if (_basic)
                {
                    if (_job.basicSkill != null && !Replace(_job.basicSkill, path)) return string.Empty;
                    AssignBasic(_job, player);
                }
                else
                {
                    Undo.RecordObject(_job, "직업 스킬 추가");
                    ArrayUtility.Add(ref _job.skills, player);
                    EditorUtility.SetDirty(_job);
                }
                AssetDatabase.SaveAssetIfDirty(_job);
            }
            else
            {
                if (!((MonsterSkillSO)_original).SupportsBasicAttack()) return "몬스터 기본 공격 구성을 확인하세요.";
                string path = AssetDatabase.GetAssetPath(_monster);
                if (!path.StartsWith("Assets/_Project/Prefabs/Monster/", StringComparison.Ordinal) ||
                    !path.EndsWith(".prefab", StringComparison.Ordinal) || !AssetDatabase.IsMainAsset(_monster) ||
                    _monster.GetComponent<Monster>() == null || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
                    return "편집 중이 아닌 프로젝트 몬스터 프리팹 원본을 선택하세요.";
                if (!EditorUtility.DisplayDialog("몬스터 배정", $"다음 프리팹에 {_original.nameKor}을 저장할까요?\n{path}", "저장", "취소"))
                    return string.Empty;
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var monster = root.GetComponent<Monster>();
                    using var data = new SerializedObject(monster);
                    var current = data.FindProperty("_basicSkill").objectReferenceValue as MonsterSkillSO;
                    var list = data.FindProperty("_skills");
                    if (current == _original) return "이미 기본 공격입니다.";
                    for (int i = 0; i < list.arraySize; i++)
                        if (list.GetArrayElementAtIndex(i).objectReferenceValue == _original) return "이미 배정된 스킬입니다.";
                    if (current != null && !Replace(current, path)) return string.Empty;
                    AssignBasic(monster, (MonsterSkillSO)_original);
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
                    if (!saved) return "프리팹 저장에 실패했습니다.";
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return null;
        }

        private static bool Replace(SkillSO current, string path) => EditorUtility.DisplayDialog("기본 공격 변경",
            $"기존 기본 공격 {current.nameKor}을 교체할까요?\n{path}", "교체", "취소");

        private string[] References()
        {
            string path = AssetDatabase.GetAssetPath(Original);
            return _references ??= AssetDatabase.GetAllAssetPaths()
                .Where(p => p != path && p.StartsWith("Assets/", StringComparison.Ordinal) &&
                    (p.EndsWith(".prefab") || p.EndsWith(".asset") || p.EndsWith(".unity") || p.EndsWith(".controller") ||
                     p.EndsWith(".anim") || p.EndsWith(".playable") || p.EndsWith(".preset")))
                .Where(p => AssetDatabase.GetDependencies(p, false).Contains(path)).ToArray();
        }

        private void DrawReferences()
        {
            if (GUILayout.Button("저장된 에셋 사용처 조회")) { _references = null; References(); }
            if (_references == null) return;
            foreach (var path in _references)
                if (GUILayout.Button(path, EditorStyles.linkLabel)) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
            if (_references.Length != 0)
            {
                EditorGUILayout.HelpBox("사용 중인 에셋은 삭제할 수 없습니다.", MessageType.Info);
                return;
            }
            string selected = AssetDatabase.GetAssetPath(Original);
            if (EditorApplication.isPlayingOrWillChangePlaymode || Dirty || !CanTrash(Original, selected)) return;
            if (!GUILayout.Button("미사용 에셋을 휴지통으로 이동")) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) { ShowNotification(new GUIContent("열린 씬의 변경사항을 먼저 확인하세요.")); return; }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null ||
                Resources.FindObjectsOfTypeAll<ScriptableObject>().Any(s => s != null && EditorUtility.IsPersistent(s) &&
                    EditorUtility.IsDirty(s) && EditorUtility.CollectDependencies(new Object[] { s }).Contains(Original)))
            {
                ShowNotification(new GUIContent("편집 중인 프리팹 또는 에셋이 있습니다."));
                return;
            }
            if (!EditorUtility.DisplayDialog("휴지통 이동", selected, "이동", "취소")) return;
            _references = null;
            if (References().Length != 0 || !CanTrash(Original, selected)) return;
            if (!AssetDatabase.MoveAssetToTrash(selected)) { ShowNotification(new GUIContent("휴지통 이동 실패")); return; }
            Load(null);
            _items = null;
            GUIUtility.ExitGUI();
        }

        internal static bool CanTrash(Object asset, string path) =>
            (asset is SkillSO || asset is StatusEffectSO) && asset != null && AssetDatabase.IsMainAsset(asset) &&
            AssetDatabase.GetAssetPath(asset) == path && path.EndsWith(".asset", StringComparison.Ordinal) &&
            AssetDatabase.LoadAllAssetsAtPath(path).Length == 1 &&
            Folders.Any(folder => System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') == Root + "/" + folder);
    }
}
