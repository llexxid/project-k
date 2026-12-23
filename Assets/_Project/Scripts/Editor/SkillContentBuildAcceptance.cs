using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.EditorTools;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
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
        // 번들을 만들지 않고 정상 종료와 빌드 실패를 각각 모의한다.
        public static string RunSharedUpdate()
        {
            var original = AddressableAssetSettingsDefaultObject.Settings;
            var source = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(MageExport.RegistryPath);
            var saved = source.skills.ToArray();
            string output = original.RemoteCatalogBuildPath.GetValue(original);
            foreach (bool test in new[] { false, true })
            {
                var expected = MageExport.Validate(test);
                string[] previous = null;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    string[] paths = null;
                    try
                    {
                        SharedSkillUpdate.WithRegistry(test, settings =>
                        {
                            string prefix = Hash128.Compute("OtherProjectFolder").ToString();
                            CachedBundleState Bundle(string kind) => new()
                            {
                                bundleFileId = "{UnityEngine.AddressableAssets.Addressables.RuntimePath}/Android/" + $"{prefix}_{kind}_{prefix}.bundle"
                            };
                            var scripts = Bundle("monoscripts");
                            var builtIn = Bundle("unitybuiltinassets");
                            SharedSkillUpdate.UseBaselineBundleNames(settings, new[] { scripts, builtIn });
                            if (settings.MonoScriptBundleNaming != MonoScriptBundleNaming.Custom ||
                                settings.BuiltInBundleNaming != BuiltInBundleNaming.Custom ||
                                settings.MonoScriptBundleCustomNaming != prefix || settings.BuiltInBundleCustomNaming != prefix)
                                throw new InvalidOperationException("기준 APK의 로컬 번들 이름이 변경됐습니다.");
                            foreach (var invalid in new[] { new[] { scripts }, new[] { scripts, builtIn, scripts } })
                            {
                                try { SharedSkillUpdate.UseBaselineBundleNames(settings, invalid); }
                                catch (BuildFailedException) { continue; }
                                throw new InvalidOperationException("기준 번들 누락 또는 중복을 허용했습니다.");
                            }
                            var list = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(SharedSkillUpdate.RegistryPath);
                            paths = list.skills.Skip(saved.Length).Select(AssetDatabase.GetAssetPath).ToArray();
                            if (test) paths = paths.Append(SharedSkillUpdate.RegistryPath).ToArray();
                            var guids = paths.Select(AssetDatabase.AssetPathToGUID).ToArray();
                            if (settings == original || settings.groups.Any(original.groups.Contains) ||
                                settings.RemoteCatalogBuildPath.GetValue(settings) != SharedSkillUpdate.Output(test) ||
                                (list != source) != test || !list.skills.Take(saved.Length).SequenceEqual(saved) ||
                                !list.skills.Select(s => s.id).SequenceEqual(expected.skills.Select(s => s.id)) ||
                                paths.Any(p => !SharedSkillUpdate.Includes(p)) ||
                                previous != null && !guids.SequenceEqual(previous))
                                throw new InvalidOperationException("채널 목록 또는 출력 경로가 분리되지 않았습니다.");
                            previous = guids;
                            if (attempt == 0) throw new OperationCanceledException();
                            if (attempt == 1) throw new BuildFailedException("모의 실패");
                        });
                    }
                    catch (OperationCanceledException) when (attempt == 0 && paths != null) { }
                    catch (BuildFailedException ex) when (attempt == 1 && ex.Message == "모의 실패") { }
                    if (paths == null || paths.Any(p => File.Exists(p) || File.Exists(p + ".meta")) ||
                        SharedSkillUpdate.RegistryPath != MageExport.RegistryPath || !source.skills.SequenceEqual(saved) ||
                        original.RemoteCatalogBuildPath.GetValue(original) != output)
                        throw new InvalidOperationException("채널 빌드 정리 오류");
                    StageContentBuildValidation.Validate(original);
                }
            }
            return $"Remote {saved.Length}종, Test {MageExport.Validate(true).skills.Count}종, 고정 GUID, 취소·실패·정상 종료 후 복원 통과";
        }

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
