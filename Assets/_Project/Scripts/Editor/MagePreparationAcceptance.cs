using System;
using System.Linq;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    public static class MagePreparationAcceptance
    {
        public static string Run()
        {
            const string path = "Assets/MageTower/SO/MageTowerSkillList.asset";
            var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(path);
            if (registry == null) throw new InvalidOperationException("마탑 등록 목록 누락");
            var before = registry.skills.Cast<Object>().Append(registry)
                .Select(asset => (asset, json: EditorJsonUtility.ToJson(asset), dirty: EditorUtility.IsDirty(asset))).ToArray();
            var hash = AssetDatabase.GetAssetDependencyHash(path);

            MageSkillAssetPreparation.Build();

            if (hash != AssetDatabase.GetAssetDependencyHash(path))
                throw new InvalidOperationException("마탑 등록 목록 또는 의존 에셋이 변경됐습니다.");
            foreach (var (asset, json, dirty) in before)
                if (asset == null || EditorUtility.IsDirty(asset) != dirty || EditorJsonUtility.ToJson(asset) != json)
                    throw new InvalidOperationException("마탑 준비 중 원본 변경 " + AssetDatabase.GetAssetPath(asset));
            return $"PASS 마탑 준비 전후 등록 순서·스킬 {registry.skills.Count}종·의존 에셋 보존";
        }
    }
}
