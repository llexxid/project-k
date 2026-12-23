using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using KingdomIdle.MageTower;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Scripts.Core;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Scripts.Core.Parser
{
    public sealed class StageContentBuildScript : BuildScriptPackedMode
    {
        public override string Name => "Project-K Packed Build";
        private static bool _requiredUpdate;

        public static void SyncSkillAddresses()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("플레이를 종료하세요.");
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            StageContentBuildValidation.Validate(settings, true);
        }

        [MenuItem("KingdomIdle/Content/필수 갱신 빌드")]
        public static void BuildRequiredUpdate()
        {
            _requiredUpdate = true;
            try
            {
                AddressableAssetSettings.BuildPlayerContent(out var result);
                if (!string.IsNullOrEmpty(result.Error)) throw new BuildFailedException(result.Error);
            }
            finally { _requiredUpdate = false; }
        }

        protected override TResult BuildDataImplementation<TResult>(AddressablesDataBuilderInput builderInput)
        {
            var settings = builderInput.AddressableSettings;
            StageContentBuildValidation.Validate(settings);
            string directory = settings.RemoteCatalogBuildPath.GetValue(settings);
            if (!settings.BuildRemoteCatalog || string.IsNullOrWhiteSpace(directory))
                throw new BuildFailedException("원격 카탈로그 빌드 경로를 확인하세요.");
            string path = Path.Combine(directory, ContentVersion.FileName);
            var list = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(SharedSkillUpdate.RegistryPath);
            var ids = list.skills.Select(s => s.id).ToArray();
            var previous = File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
            // 지급 목록이 바뀌면 기존 세션이 새 번호를 받을 수 없도록 필수 갱신으로 전환한다.
            bool compatible = previous?["mageIds"] is JArray prior && new HashSet<int>(prior.Values<int>()).SetEquals(ids);
            string version = !_requiredUpdate && compatible ? (string)previous["contentVersion"] : Guid.NewGuid().ToString("N");
            if (!Guid.TryParseExact(version, "N", out var id) || id == Guid.Empty)
                throw new BuildFailedException("기존 콘텐츠 버전 파일을 확인하세요.");

            var result = base.BuildDataImplementation<TResult>(builderInput);
            if (!string.IsNullOrEmpty(result.Error)) return result;
            string catalog = Path.Combine(directory, settings.profileSettings.EvaluateString(settings.activeProfileId,
                "catalog_" + builderInput.PlayerVersion));
            string hash = File.ReadAllText(catalog + ".hash").Trim();
            string catalogFile = catalog + (settings.EnableJsonCatalog ? ".json" : ".bin");
            byte[] bytes = File.ReadAllBytes(catalogFile);
            using var sha = SHA256.Create();
            string json = JsonConvert.SerializeObject(new
            {
                contentVersion = version, catalogFile = Path.GetFileName(catalogFile), catalogHash = hash, mageIds = ids,
                catalogSha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant()
            }, Formatting.Indented);
            ContentVersion.Read(json, hash, ids);
            File.WriteAllText(path + ".tmp", json);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
            Debug.Log($"[RemoteContent] {path} version={version} hash={hash}");
            return result;
        }
    }

    internal sealed class StageContentBuildValidation : IPreprocessBuildWithReport
    {
        public int callbackOrder => -1900;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform == BuildTarget.Android)
                Validate(AddressableAssetSettingsDefaultObject.Settings);
        }

        internal static void Validate(AddressableAssetSettings settings, bool syncSkills = false)
        {
            if (settings == null) throw new BuildFailedException("Addressables 설정을 찾을 수 없습니다.");

            var required = GetStageKeys();
            var catalogLabels = settings.GetLabels();
            var found = new Dictionary<string, AddressableAssetEntry>(StringComparer.Ordinal);
            var entries = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entries, false, group => group.GetSchema<BundledAssetGroupSchema>()?.IncludeInBuild == true);
            foreach (var entry in entries)
            {
                var group = entry.parentGroup;
                var schema = group.GetSchema<BundledAssetGroupSchema>();
                if (schema.IncludeLabelsInCatalog)
                {
                    foreach (string label in entry.labels)
                        if (label != entry.address && required.Contains(label) && catalogLabels.Contains(label))
                            throw new BuildFailedException($"전투 주소 '{label}'가 '{group.Name}/{entry.address}'의 라벨과 겹칩니다.");
                }
                if (!schema.IncludeAddressInCatalog || !required.Contains(entry.address)) continue;
                if (!found.TryAdd(entry.address, entry))
                    throw new BuildFailedException($"전투 주소 '{entry.address}' 중복: {found[entry.address].AssetPath}, {entry.AssetPath}");
                if (entry.MainAssetType != typeof(GameObject))
                    throw new BuildFailedException($"전투 주소 '{entry.address}'의 에셋은 GameObject여야 합니다: {entry.AssetPath}");
                if (schema.LoadPath.GetName(settings) == AddressableAssetSettings.kRemoteLoadPath &&
                    (!schema.IncludeLabelsInCatalog || !catalogLabels.Contains("Remote") || !entry.labels.Contains("Remote")))
                    throw new BuildFailedException($"원격 전투 주소 '{entry.address}'의 카탈로그에 Remote 라벨이 필요합니다: {group.Name}");
            }

            foreach (string key in required)
                if (!found.ContainsKey(key))
                    throw new BuildFailedException($"빌드에 포함된 Addressables 그룹에 전투 주소 '{key}'가 없습니다.");

            SkillContentBuildValidation.Validate(entries, catalogLabels, found.Values, syncSkills ? settings : null);
        }

        private static HashSet<string> GetStageKeys()
        {
            var database = StageCatalogRules.Database;
            database.Init();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (eStage id in Enum.GetValues(typeof(eStage)))
            {
                if (!database.TryGetStage(id, out var stage) || !stage.Enabled) continue;
                if (database.TryGetMonsterTypes(id, out var types))
                    foreach (var type in types) keys.Add(type.ToString());
            }
            foreach (var preset in database.EnvironmentPresets)
            {
                if (preset.Weight <= 0) continue;
                if (string.IsNullOrWhiteSpace(preset.PresetId))
                    throw new BuildFailedException($"전장 배경 풀 '{preset.PoolId}'에 주소가 빈 프리셋이 있습니다.");
                keys.Add(preset.PresetId);
            }
            return keys;
        }
    }
}
