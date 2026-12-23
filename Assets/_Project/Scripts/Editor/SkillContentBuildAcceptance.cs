using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEngine;
using static Scripts.Core.Parser.SkillContentBuildValidation;
using Object = UnityEngine.Object;

namespace Scripts.Core.Parser
{
    public static class SkillContentBuildAcceptance
    {
        // 원본과 설정은 읽기만 한다. 손상 입력은 컬렉션 사본과 메모리 SO에만 적용한다.
        public static string Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Edit Mode");
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            StageContentBuildValidation.Validate(settings);
            var entries = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entries, false, g => g.GetSchema<BundledAssetGroupSchema>()?.IncludeInBuild == true);
            var labels = settings.GetLabels();
            var catalog = Index(entries, labels);
            var list = Root<MageTowerSkillRegistrySO>(catalog, "MageTowerSkillList", "Remote-Skills-Mage");
            var db = Root<JobDatabase>(catalog, "JobDatabase", "Remote-Skills-Jobs");

            var passed = new List<string>();
            void Reject(string name, Action check, string expected)
            {
                try { check(); }
                catch (BuildFailedException e) when (e.Message.Contains(expected))
                {
                    passed.Add(name);
                    return;
                }
                throw new InvalidOperationException("잘못된 빌드 입력 허용 " + name);
            }

            const string mage = "MageTowerSkillList";
            var address = entries.Single(e => e.address == mage);
            var missing = Index(entries.Where(e => e != address).ToList(), labels);
            Reject("주소 누락", () => Root<MageTowerSkillRegistrySO>(missing, mage, "Remote-Skills-Mage"), mage);
            Reject("주소 중복", () => Index(entries.Append(address).ToList(), labels), "중복 에셋");
            Reject("라벨 충돌", () => Index(entries, labels.Append(mage).ToList()), "주소 충돌");
            Reject("원격 라벨 누락", () => Index(entries, labels.Where(x => x != "Remote").ToList()), "라벨 누락");
            Reject("원본 타입", () => Root<GameObject>(catalog, mage, "Remote-Skills-Mage"), mage);
            Reject("그룹 오류", () => Root<MageTowerSkillRegistrySO>(catalog, mage, "Remote-Skills-Jobs"), mage);
            Reject("임시 경로", () => CheckTestPath("Assets/QA_Workshop_1.asset", false, false), "시험 자료");
            Reject("에디터 전용", () => CheckTestPath("Assets/Editor/Tests/Sample.asset", false, false), "시험 자료");
            Reject("시험 라벨", () => CheckTestPath("Assets/Skill.asset", true, false), "시험 자료");
            CheckTestPath("Assets/QA_Workshop_1.asset", true, true);

            var source = list.skills[0];
            var path = AssetDatabase.GetAssetPath(source);
            Reject("APK 포함", () => CheckData(path, true, true, true), "APK");
            Reject("루트에서 도달 불가", () => CheckData(path, false, false, true), "미등록");
            Reject("간접 연결된 미등록 스킬", () => CheckData(path, false, true, false), "미등록");
            var copy = Object.Instantiate(source);
            var otherRegistry = Object.Instantiate(list);
            var shot = Object.Instantiate(db.GetJob("Mage").basicSkill);
            try
            {
                otherRegistry.skills.Reverse();
                Reject("추출 원본과 다른 목록", () => CheckRegistry(otherRegistry), "추출 원본");
                var ids = new Dictionary<int, SkillSO>();
                CheckSkill(ids, source);
                CheckSkill(ids, source);
                Reject("동일 ID 다른 원본", () => CheckSkill(ids, copy), "ID 중복");
                Reject("빈 슬롯", () => CheckSkill(ids, null), "참조 누락");
                ids.Clear();
                copy.description = "{deletedAction.value}";
                Reject("일반 설명", () => CheckSkill(ids, copy), "설명");
                copy.description = source.description;
                copy.bloomDescription = "{missingEffect}";
                Reject("개화 설명", () => CheckSkill(ids, copy), "설명");
                copy.bloomDescription = source.bloomDescription;
                copy.icon = null;
                Reject("아이콘 누락", () => CheckSkill(ids, copy), "아이콘");
                copy.icon = source.icon;
                copy.id = 8;
                Reject("폐기 번호", () => CheckSkill(ids, copy), "폐기");
                shot.actions.First(a => a.delivery == Delivery.Projectile).prefab = null;
                Reject("필수 투사체", () => CheckSkill(ids, shot), "투사체");
            }
            finally
            {
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(otherRegistry);
                Object.DestroyImmediate(shot);
            }
            return $"실제 카탈로그 통과, 손상 {passed.Count}건 차단 · " + string.Join(", ", passed);
        }
    }
}
