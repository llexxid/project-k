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
        private GUIStyle _referenceLink;
        private static readonly string[] RegistrationNames = { "기본 등록", "시험 전용", "미등록" };

        private void DrawRegistration(MageTowerSkillSO skill)
        {
            if (!_registry) _registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(MageExport.RegistryPath);
            if (!_registry)
            {
                EditorGUILayout.HelpBox("마탑 등록 목록이 없습니다. " + MageExport.RegistryPath, MessageType.Error);
                return;
            }
            var current = _registry.skills.Contains(skill) ? MageExport.Registration.Default :
                AssetDatabase.GetLabels(skill).Contains(MageTowerSkillRegistrySO.TestOnly) ? MageExport.Registration.Test :
                MageExport.Registration.Unregistered;
            int next = EditorGUILayout.Popup("마탑 등록 상태", (int)current, RegistrationNames);
            if (!GUI.enabled)
                EditorGUILayout.LabelField("편집 모드에서 변경사항을 저장한 뒤 등록 상태를 변경하세요.", EditorStyles.wordWrappedMiniLabel);
            if (next == (int)current) return;
            if (_saved != EditorJsonUtility.ToJson(skill))
            {
                EditorUtility.DisplayDialog("마탑 등록 중단", "원본이 변경됐습니다. ‘되돌리기’로 최신 원본을 불러오세요.", "확인");
                return;
            }
            if (!EditorUtility.DisplayDialog("마탑 등록 변경",
                $"‘{skill.nameKor}’ 스킬의 등록 상태를 바꿀까요?\n{RegistrationNames[(int)current]} → {RegistrationNames[next]}\n스킬 번호 {skill.SkillId} · 계정 저장 번호 {skill.id}\n원본과 기존 성장 기록은 유지됩니다.", "변경", "취소")) return;
            try
            {
                MageExport.SetRegistration(_registry, skill, (MageExport.Registration)next);
                _references = null;
                ShowNotification(new GUIContent("마탑 등록 상태 변경 완료"));
            }
            catch (Exception ex) { EditorUtility.DisplayDialog("마탑 등록 중단", FriendlyMessage(ex.Message), "확인"); }
            GUIUtility.ExitGUI();
        }

        private void DrawAssignment()
        {
            if (_original is MageTowerSkillSO mage)
            {
                DrawRegistration(mage);
                return;
            }
            string title = _original is PlayerSkillSO ? "왕국군 직업에 배정" : "몬스터 기본 공격으로 배정";
            _assign = EditorGUILayout.Foldout(_assign, title, true);
            if (!GUI.enabled) EditorGUILayout.LabelField(EditorApplication.isPlayingOrWillChangePlaymode
                ? "플레이를 종료한 뒤 저장된 원본을 사용하세요."
                : "변경사항을 먼저 저장하거나 되돌리세요.", EditorStyles.wordWrappedMiniLabel);
            if (!_assign) return;
            string button = "저장한 스킬을 기본 공격으로 지정";
            if (_original is PlayerSkillSO)
            {
                _basic = _original.Use == SkillUse.Active && EditorGUILayout.Toggle("기본 공격으로 사용", _basic);
                _job = Asset("사용할 직업", _job);
                if (_job == null) return;
                if (!_basic) button = "저장한 스킬을 직업에 추가";
                if (!_basic && _original.Use == SkillUse.Active && !_job.skills.Contains(_original) &&
                    _job.skills.Count(s => s != null && s.Use == SkillUse.Active) >= 2)
                    EditorGUILayout.HelpBox("전투 화면에는 처음 두 개의 액티브 스킬만 표시됩니다. 추가한 스킬도 전투에서 사용합니다.", MessageType.Warning);
            }
            else
            {
                _monster = Asset("몬스터 프리팹", _monster);
                if (_monster == null) return;
            }
            if (!GUILayout.Button(button)) return;
            string error = Assign();
            if (error == string.Empty) return;
            if (error != null) EditorUtility.DisplayDialog(title, FriendlyMessage(error), "확인");
            else { _references = null; ShowNotification(new GUIContent("스킬 배정 완료")); }
        }

        private string Assign()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Dirty) return "편집 모드에서 변경사항을 먼저 저장하세요.";
            string error = SkillValidation.RegistrationError(_original);
            if (error != null) return error;
            if (_saved != EditorJsonUtility.ToJson(_original)) return "원본이 변경됐습니다. ‘되돌리기’로 최신 원본을 불러오세요.";
            if (Assets<SkillSO>().Any(s => s != _original && s.SkillId == _original.SkillId)) return $"다른 스킬도 {_original.SkillId}번을 사용합니다. 스킬 번호를 확인하세요.";
            if (_original is PlayerSkillSO player)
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
                string path = AssetDatabase.GetAssetPath(_monster);
                if (!path.StartsWith("Assets/_Project/Prefabs/Monster/", StringComparison.Ordinal) ||
                    !path.EndsWith(".prefab", StringComparison.Ordinal) || !AssetDatabase.IsMainAsset(_monster) ||
                    !_monster.TryGetComponent<Monster>(out var prefab) || PrefabStageUtility.GetCurrentPrefabStage()?.assetPath == path)
                    return "편집 중이 아닌 프로젝트 몬스터 프리팹 원본을 선택하세요.";
                var skill = (MonsterSkillSO)_original;
                if (!prefab.CanUseBasicAttack(skill))
                    return skill.SupportsBasicAttack() ? "이 몬스터의 기본 공격은 전달 방식을 ‘대상에게 직접 적용’으로 설정하세요." :
                        "몬스터 기본 공격은 공격 동작에 맞춰 처음 선택한 적 한 명을 한 번 공격해야 합니다. 시전 조건과 공격 방식도 확인하세요.";
                if (!EditorUtility.DisplayDialog("몬스터 기본 공격 배정", $"다음 프리팹에 ‘{_original.nameKor}’ 스킬을 기본 공격으로 저장할까요?\n{path}", "저장", "취소"))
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
                    AssignBasic(monster, skill);
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
                    if (!saved) return "프리팹 저장에 실패했습니다.";
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            return null;
        }

        private static bool Replace(SkillSO current, string path) => EditorUtility.DisplayDialog("기본 공격 변경",
            $"기존 기본 공격 ‘{current.nameKor}’을 선택한 스킬로 교체할까요?\n{path}", "교체", "취소");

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
            EditorGUILayout.Space();
            if (GUILayout.Button(_references == null ? "이 원본을 사용하는 에셋 찾기" : "사용처 다시 찾기")) { _references = null; References(); }
            if (_references == null) return;
            if (_references.Length != 0)
            {
                EditorGUILayout.HelpBox($"에셋 {_references.Length}개에서 사용 중이라 삭제할 수 없습니다. 경로를 누르면 프로젝트 창에서 해당 에셋을 찾습니다.", MessageType.Info);
                _referenceLink ??= new GUIStyle(EditorStyles.linkLabel) { wordWrap = true, fixedHeight = 0 };
                foreach (var path in _references)
                    if (GUILayout.Button(path, _referenceLink)) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
                return;
            }
            EditorGUILayout.LabelField("저장된 에셋에서 사용처를 찾지 못했습니다.", EditorStyles.wordWrappedMiniLabel);
            string selected = AssetDatabase.GetAssetPath(Original);
            if (EditorApplication.isPlayingOrWillChangePlaymode || Dirty || !CanTrash(Original, selected)) return;
            if (Original is SkillSO) EditorGUILayout.HelpBox("테스트 계정에라도 지급한 스킬은 원본을 보관하세요. 이 검색은 계정 지급 이력을 확인하지 않습니다.", MessageType.Warning);
            if (!GUILayout.Button("원본 에셋을 휴지통으로 이동")) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty) { ShowNotification(new GUIContent("열린 씬의 변경사항을 먼저 확인하세요.")); return; }
            if (PrefabStageUtility.GetCurrentPrefabStage() != null ||
                Resources.FindObjectsOfTypeAll<ScriptableObject>().Any(s => s != null && EditorUtility.IsPersistent(s) &&
                    EditorUtility.IsDirty(s) && EditorUtility.CollectDependencies(new Object[] { s }).Contains(Original)))
            {
                ShowNotification(new GUIContent("편집 중인 프리팹 또는 에셋이 있습니다."));
                return;
            }
            if (!EditorUtility.DisplayDialog("원본 에셋 삭제", $"다음 원본을 휴지통으로 옮길까요?\n{selected}", "휴지통으로 이동", "취소")) return;
            _references = null;
            if (References().Length != 0 || !CanTrash(Original, selected)) return;
            if (!AssetDatabase.MoveAssetToTrash(selected)) { ShowNotification(new GUIContent("휴지통 이동 실패")); return; }
            Load(null);
            _items = null;
            GUIUtility.ExitGUI();
        }

        internal static bool CanTrash(Object asset, string path) =>
            (asset is SkillSO || asset is StatusEffectSO) && asset != null && AssetDatabase.IsMainAsset(asset) &&
            (asset is not MageTowerSkillSO || !AssetDatabase.GetLabels(asset).Any(l => l == MageTowerSkillRegistrySO.TestOnly ||
                l == MageTowerSkillRegistrySO.RemovedRemote || l == MageTowerSkillRegistrySO.RemovedTest)) &&
            AssetDatabase.GetAssetPath(asset) == path && path.EndsWith(".asset", StringComparison.Ordinal) &&
            AssetDatabase.LoadAllAssetsAtPath(path).Length == 1 &&
            Folders.Any(folder => System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') == Root + "/" + folder);
    }
}
