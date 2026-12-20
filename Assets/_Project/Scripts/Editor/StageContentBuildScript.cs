using System;
using System.Collections.Generic;
using System.Linq;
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

        protected override TResult BuildDataImplementation<TResult>(AddressablesDataBuilderInput builderInput)
        {
            StageContentBuildValidation.Validate(builderInput.AddressableSettings);
            return base.BuildDataImplementation<TResult>(builderInput);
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

        internal static void Validate(AddressableAssetSettings settings)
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
