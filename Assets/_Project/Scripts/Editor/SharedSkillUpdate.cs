using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
        const string TestList = "Assets/MageTower/SO/QA_Workshop_MageTowerSkillList.asset";
        const string ListGuid = "b6e2975d24f44640bf29411767e77f06";
        static readonly Dictionary<string, string> copies = new();
        static bool building;
        internal static bool TestBuild => copies.ContainsKey(TestList);
        internal static string RegistryPath => TestBuild ? TestList : MageExport.RegistryPath;
        internal static bool Includes(string path) => copies.ContainsKey(path);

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

        [MenuItem("KingdomIdle/Content/Remote 갱신 빌드")]
        static void Remote() => SelectBaseline(false);

        [MenuItem("KingdomIdle/Content/Test 갱신 빌드")]
        static void Test() => SelectBaseline(true);

        static void SelectBaseline(bool test)
        {
            string path = EditorUtility.OpenFilePanel("기준 APK의 addressables_content_state.bin 선택", "", "bin");
            if (!string.IsNullOrEmpty(path)) Build(path, test);
        }

        public static AddressablesPlayerBuildResult Build(string baseline, bool test)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android || !File.Exists(baseline))
                throw new BuildFailedException("Android와 기준 APK의 콘텐츠 상태 파일을 확인하세요.");
            var state = ContentUpdateScript.LoadContentState(baseline);
            if (state == null || state.editorVersion != Application.unityVersion || state.playerVersion != PlayerSettings.bundleVersion)
                throw new BuildFailedException("기준 APK의 Unity 버전과 앱 버전을 확인하세요.");

            AddressablesPlayerBuildResult result = null;
            WithRegistry(test, settings =>
            {
                UseBaselineBundleNames(settings, state.cachedBundles);
                var modified = ContentUpdateScript.GatherModifiedEntries(settings, baseline);
                if (modified.Count != 0)
                    throw new BuildFailedException("기준 APK의 고정 에셋 변경 " + modified[0].AssetPath);
                // Packed Mode는 설정 파일 경로와 APK에 포함될 로컬 카탈로그 경로를 모두 사용한다.
                string path = AssetDatabase.GenerateUniqueAssetPath("Assets/AddressableAssetsData/ChannelBuild.asset");
                string library = Addressables.LibraryPath;
                try
                {
                    AssetDatabase.CreateAsset(settings, path);
                    foreach (var group in settings.groups) AssetDatabase.AddObjectToAsset(group, settings);
                    AssetDatabase.SaveAssetIfDirty(settings);
                    Addressables.LibraryPath = "Library/" + Channel(test) + "Addressables/";
                    fixedPrefabs = settings.groups.Where(g => g.GetSchema<ContentUpdateGroupSchema>()?.StaticContent == true)
                        .SelectMany(g => g.entries).Select(e => e.AssetPath)
                        .Where(p => p.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase)).ToDictionary(p => p, _ => (byte[])null);
                    result = ContentUpdateScript.BuildContentUpdate(settings, baseline);
                    // 빌드 후반에 변경된 고정 프리팹도 줄바꿈 복원 전에 저장한다.
                    AssetDatabase.SaveAssets();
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
                    throw new BuildFailedException(result?.Error ?? "콘텐츠 갱신 빌드 실패");
            });
            Debug.Log(Channel(test) + " 갱신 빌드 완료 · " + Path.GetFullPath(Output(test)));
            return result;
        }

        // ProjectName은 작업 폴더에 따라 달라진다. 갱신 사본은 APK에 들어간 로컬 번들 이름을 유지한다.
        internal static void UseBaselineBundleNames(AddressableAssetSettings settings, CachedBundleState[] bundles)
        {
            string local = AddressableAssetSettings.kLocalLoadPathValue.Replace("[BuildTarget]", "Android") + "/";
            string Prefix(string kind)
            {
                var pattern = new Regex("^" + Regex.Escape(local) + "([0-9a-f]{32})_" + kind + @"_[0-9a-f]{32}\.bundle\z");
                var matches = bundles?.Select(b => pattern.Match(b?.bundleFileId ?? ""))
                    .Where(m => m.Success).ToArray();
                if (matches == null || matches.Length != 1)
                    throw new BuildFailedException($"기준 APK의 {kind} 로컬 번들 이름이 잘못됐거나 누락·중복됐습니다.");
                return matches[0].Groups[1].Value;
            }

            settings.MonoScriptBundleCustomNaming = Prefix("monoscripts");
            settings.BuiltInBundleCustomNaming = Prefix("unitybuiltinassets");
            settings.MonoScriptBundleNaming = MonoScriptBundleNaming.Custom;
            settings.BuiltInBundleNaming = BuiltInBundleNaming.Custom;
        }

        static string Channel(bool test) => test ? "Test" : "Remote";
        internal static string Output(bool test) => "ServerData/" + Channel(test) + "/Android";

        internal static void WithRegistry(bool test, Action<AddressableAssetSettings> build)
        {
            var original = AddressableAssetSettingsDefaultObject.Settings;
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating ||
                building || original == null || original.ActivePlayerDataBuilder is not StageContentBuildScript)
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
            var roster = MageExport.Validate(test);
            var settings = Object.Instantiate(original);
            var groups = new List<AddressableAssetGroup>();
            building = true;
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
                settings.profileSettings.SetValue(settings.activeProfileId, AddressableAssetSettings.kRemoteBuildPath, Output(test));
                if (settings.RemoteCatalogBuildPath.GetValue(settings) != Output(test) || groups.Any(g => g.Settings != settings))
                    throw new BuildFailedException("채널 출력 경로 또는 그룹이 분리되지 않았습니다.");

                if (test)
                {
                    var list = Copy<MageTowerSkillRegistrySO>(MageExport.RegistryPath, TestList, ListGuid);
                    foreach (var skill in roster.skills.Skip(list.skills.Count))
                    {
                        string source = AssetDatabase.GetAssetPath(skill);
                        // 같은 원본은 매번 같은 사본 GUID를 써서 변경 없는 번들을 재사용한다.
                        string guid = Hash128.Compute("Test/" + AssetDatabase.AssetPathToGUID(source)).ToString();
                        list.skills.Add(Copy<MageTowerSkillSO>(source, $"Assets/MageTower/SO/QA_Workshop_{guid}.asset", guid));
                    }
                    EditorUtility.SetDirty(list);
                    AssetDatabase.SaveAssetIfDirty(list);

                    settings.RemoveAssetEntry(AssetDatabase.AssetPathToGUID(MageExport.RegistryPath), false);
                    var root = settings.CreateOrMoveEntry(ListGuid, settings.FindGroup("Remote-Skills-Mage"), false, false);
                    root.address = "MageTowerSkillList";
                    root.SetLabel("Remote", true);
                    StageContentBuildValidation.Validate(settings, true);
                }
                build(settings);
            }
            finally
            {
                building = false;
                foreach (var group in groups) if (group) Object.DestroyImmediate(group);
                if (settings) Object.DestroyImmediate(settings);
                try
                {
                    foreach (var copy in copies) Remove(copy.Key, copy.Value);
                }
                finally { copies.Clear(); }
            }
        }

        static T Copy<T>(string source, string path, string guid) where T : Object
        {
            // 같은 에디터 세션에서는 삭제한 사본의 GUID가 이전 경로를 계속 가리킬 수 있다.
            string previousPath = AssetDatabase.GUIDToAssetPath(guid);
            if (File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".meta") ||
                !string.IsNullOrEmpty(previousPath) && previousPath != path)
                throw new BuildFailedException("시험 사본의 경로 또는 GUID가 이미 사용 중입니다. " + path);
            var meta = File.ReadAllText(source + ".meta").Replace("guid: " + AssetDatabase.AssetPathToGUID(source), "guid: " + guid);
            if (!meta.Contains("guid: " + guid)) throw new BuildFailedException("원본 GUID를 확인하세요. " + source);
            File.Copy(source, path);
            copies.Add(path, guid);
            File.WriteAllText(path + ".meta", meta);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var copy = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!copy || AssetDatabase.AssetPathToGUID(path) != guid)
                throw new BuildFailedException("시험 사본을 불러올 수 없습니다. " + path);
            // 사본이 채널 원본 검색에 다시 잡히지 않게 한다.
            AssetDatabase.ClearLabels(copy);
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
