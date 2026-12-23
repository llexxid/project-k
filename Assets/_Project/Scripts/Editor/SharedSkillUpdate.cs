using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using KingdomIdle.EditorTools;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.AddressableAssets;
using Object = UnityEngine.Object;

namespace Scripts.Core.Parser
{
    public sealed class SharedSkillUpdate : AssetModificationProcessor
    {
        const string Flag = "ProjectK.SkillTestBuild";
        const string Source = "Assets/MageTower/Editor/QA_Workshop_SparkSeal.asset";
        const string Skill = "Assets/MageTower/SO/QA_Workshop_SparkSeal.asset";
        const string TestList = "Assets/MageTower/SO/QA_Workshop_MageTowerSkillList.asset";
        const string Output = "ServerData/SharedTest/Android";
        // 같은 자료를 다시 빌드해도 마탑 번들이 바뀌지 않도록 시험 사본의 GUID를 고정한다.
        const string SkillGuid = "aaaf6d0966fd47dba91e5d242d727ab1";
        const string ListGuid = "b6e2975d24f44640bf29411767e77f06";

        internal static string RegistryPath => SessionState.GetBool(Flag, false) ? TestList : MageExport.RegistryPath;
        internal static bool Includes(string path) => (path == TestList || path == Skill) && RegistryPath == TestList;

        // Unity가 다시 저장할 고정 프리팹만 보관한다. 저장을 막으면 에디터 종료 시 다시 쓰인다.
        static Dictionary<string, byte[]> fixedPrefabs;
        static string[] OnWillSaveAssets(string[] paths)
        {
            if (fixedPrefabs != null)
                foreach (var path in paths)
                    if (fixedPrefabs.TryGetValue(path, out var saved) && saved == null && File.Exists(path))
                        fixedPrefabs[path] = File.ReadAllBytes(path);
            return paths;
        }

        static void RestoreLineEndings(Dictionary<string, byte[]> originals)
        {
            // 줄바꿈만 바뀌어도 다음 갱신에서 고정 에셋 변경으로 판정된다. 실제 편집은 덮어쓰지 않는다.
            foreach (var (path, original) in originals)
            {
                if (original == null || !File.Exists(path)) continue;
                var current = File.ReadAllBytes(path);
                if (current.Length >= original.Length) continue;
                var lf = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(original).Replace("\r\n", "\n"));
                if (!current.SequenceEqual(lf)) continue;
                File.WriteAllBytes(path, original);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
        }

        [MenuItem("KingdomIdle/Content/공유 서버 시험 갱신 빌드")]
        static void SelectBaseline()
        {
            string path = EditorUtility.OpenFilePanel("시험 APK의 addressables_content_state.bin 선택", "", "bin");
            if (!string.IsNullOrEmpty(path)) Build(path);
        }

        public static AddressablesPlayerBuildResult Build(string baseline)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android || !File.Exists(baseline))
                throw new BuildFailedException("Android와 시험 APK의 콘텐츠 상태 파일을 확인하세요.");
            var state = ContentUpdateScript.LoadContentState(baseline);
            if (state == null || state.editorVersion != Application.unityVersion || state.playerVersion != PlayerSettings.bundleVersion)
                throw new BuildFailedException("시험 APK의 Unity 버전과 앱 버전을 확인하세요.");

            AddressablesPlayerBuildResult result = null;
            WithTestRegistry(settings =>
            {
                var modified = ContentUpdateScript.GatherModifiedEntries(settings, baseline);
                if (modified.Count != 0)
                    throw new BuildFailedException("기준 APK의 고정 에셋 변경 " + modified[0].AssetPath);
                // Packed Mode는 설정 파일 경로와 APK에 포함될 로컬 카탈로그 경로를 모두 사용한다.
                string path = AssetDatabase.GenerateUniqueAssetPath("Assets/AddressableAssetsData/SharedTest.asset");
                string library = Addressables.LibraryPath;
                try
                {
                    AssetDatabase.CreateAsset(settings, path);
                    foreach (var group in settings.groups) AssetDatabase.AddObjectToAsset(group, settings);
                    AssetDatabase.SaveAssetIfDirty(settings);
                    Addressables.LibraryPath = "Library/SharedTestAddressables/";
                    fixedPrefabs = settings.groups.Where(g => g.GetSchema<ContentUpdateGroupSchema>()?.StaticContent == true)
                        .SelectMany(g => g.entries).Select(e => e.AssetPath)
                        .Where(p => p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)).ToDictionary(p => p, _ => (byte[])null);
                    result = ContentUpdateScript.BuildContentUpdate(settings, baseline);
                }
                finally
                {
                    var saved = fixedPrefabs;
                    fixedPrefabs = null;
                    Addressables.LibraryPath = library;
                    if (AssetDatabase.GetAssetPath(settings) == path && !AssetDatabase.DeleteAsset(path))
                        throw new BuildFailedException("임시 빌드 설정을 정리하지 못했습니다. " + path);
                    if (saved != null) RestoreLineEndings(saved);
                }
                if (result == null || !string.IsNullOrEmpty(result.Error) || !result.IsUpdateContentBuild)
                    throw new BuildFailedException(result?.Error ?? "시험 콘텐츠 갱신 빌드 실패");
            });
            Debug.Log("공유 서버 시험 갱신 빌드 완료 · " + Path.GetFullPath(Output));
            return result;
        }

        internal static void WithTestRegistry(Action<AddressableAssetSettings> build)
        {
            var original = AddressableAssetSettingsDefaultObject.Settings;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                SessionState.GetBool(Flag, false) || original == null || original.ActivePlayerDataBuilder is not StageContentBuildScript)
                throw new BuildFailedException("편집 모드와 Project-K Packed Build 설정을 확인하세요.");
            StageContentBuildValidation.Validate(original);
            // Scriptable Build Pipeline은 빌드 중 SaveAssets를 호출한다.
            var dirty = Resources.FindObjectsOfTypeAll<ScriptableObject>().FirstOrDefault(s =>
            {
                if (!s || !EditorUtility.IsPersistent(s) || !EditorUtility.IsDirty(s)) return false;
                string path = AssetDatabase.GetAssetPath(s);
                return path.StartsWith("Assets/", StringComparison.Ordinal) && path.EndsWith(".asset", StringComparison.OrdinalIgnoreCase);
            });
            if (dirty) throw new BuildFailedException("편집한 에셋을 먼저 저장하세요. " + AssetDatabase.GetAssetPath(dirty));
            var qa = AssetDatabase.LoadAssetAtPath<MageTowerSkillSO>(Source);
            if (!qa || qa.id != 10 || !AssetDatabase.GetLabels(qa).Contains("SkillTestOnly"))
                throw new BuildFailedException("공유 서버에 지급된 시험 스킬 10번을 확인하세요.");

            var settings = Object.Instantiate(original);
            var groups = new List<AddressableAssetGroup>();
            bool skillCreated = false, listCreated = false;
            try
            {
                // 번들 저장 경로도 각 그룹의 Settings에서 읽으므로 그룹과 설정을 함께 격리한다.
                for (int i = 0; i < settings.groups.Count; i++)
                {
                    var group = Object.Instantiate(settings.groups[i]);
                    groups.Add(group);
                    group.name = group.Name;
                    using var data = new SerializedObject(group);
                    data.FindProperty("m_Settings").objectReferenceValue = settings;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    settings.groups[i] = group;
                }
                settings.profileSettings.SetValue(settings.activeProfileId, AddressableAssetSettings.kRemoteBuildPath, Output);
                if (settings.RemoteCatalogBuildPath.GetValue(settings) != Output || groups.Any(g => g.Settings != settings))
                    throw new BuildFailedException("시험 출력 경로 또는 그룹이 분리되지 않았습니다.");

                SessionState.SetBool(Flag, true);
                var skill = Copy<MageTowerSkillSO>(Source, Skill, SkillGuid, out skillCreated);
                var list = Copy<MageTowerSkillRegistrySO>(MageExport.RegistryPath, TestList, ListGuid, out listCreated);
                list.skills.Add(skill);
                EditorUtility.SetDirty(list);
                AssetDatabase.SaveAssetIfDirty(list);

                var mage = settings.FindGroup("Remote-Skills-Mage");
                settings.RemoveAssetEntry(AssetDatabase.AssetPathToGUID(MageExport.RegistryPath), false);
                var root = settings.CreateOrMoveEntry(ListGuid, mage, false, false);
                root.address = "MageTowerSkillList";
                root.SetLabel("Remote", true);
                var entry = settings.CreateOrMoveEntry(SkillGuid, mage, false, false);
                entry.address = "Skill/" + SkillGuid;
                entry.SetLabel("Remote", true);
                StageContentBuildValidation.Validate(settings);
                build(settings);
            }
            finally
            {
                SessionState.EraseBool(Flag);
                foreach (var group in groups) if (group) Object.DestroyImmediate(group);
                if (settings) Object.DestroyImmediate(settings);
                try { if (listCreated) Remove(TestList, ListGuid); }
                finally { if (skillCreated) Remove(Skill, SkillGuid); }
            }
        }

        static T Copy<T>(string source, string path, string guid, out bool created) where T : Object
        {
            created = false;
            // 같은 에디터 세션에서는 삭제한 사본의 GUID가 이전 경로를 계속 가리킬 수 있다.
            string previousPath = AssetDatabase.GUIDToAssetPath(guid);
            if (File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".meta") ||
                !string.IsNullOrEmpty(previousPath) && previousPath != path)
                throw new BuildFailedException("시험 사본의 경로 또는 GUID가 이미 사용 중입니다. " + path);
            var meta = File.ReadAllText(source + ".meta").Replace("guid: " + AssetDatabase.AssetPathToGUID(source), "guid: " + guid);
            if (!meta.Contains("guid: " + guid)) throw new BuildFailedException("원본 GUID를 확인하세요. " + source);
            File.Copy(source, path);
            created = true;
            File.WriteAllText(path + ".meta", meta);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var copy = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!copy || AssetDatabase.AssetPathToGUID(path) != guid)
                throw new BuildFailedException("시험 사본을 불러올 수 없습니다. " + path);
            return copy;
        }

        static void Remove(string path, string guid)
        {
            if (!File.Exists(path + ".meta")) { File.Delete(path); return; }
            if (!File.ReadAllText(path + ".meta").Contains("guid: " + guid) || !AssetDatabase.DeleteAsset(path))
                throw new BuildFailedException("시험 사본을 정리할 수 없습니다. " + path);
        }
    }
}
