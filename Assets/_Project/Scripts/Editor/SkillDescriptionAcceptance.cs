using System;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static KingdomIdle.Combat.SkillDescription;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public static class SkillDescriptionAcceptance
    {
        public static string Run()
        {
            int checks = 0;
            void Check(bool ok, string reason)
            {
                if (!ok) throw new InvalidOperationException("SkillDescription " + reason);
                checks++;
            }
            var roster = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset").skills;
            var source = roster.Single(x => x.SkillId == 3009);
            var copy = Object.Instantiate(source);
            try
            {
                copy.id = 999;
                var first = copy.actions.Single(a => a.actionKey == 1);
                copy.description = "{baseCount:1}/{count:1}/{power}/{cooldown}";
                string original = Format(copy);
                Check(original.StartsWith("5/5/"), "unowned");
                foreach (int step in new[] { 0, 3, 4, 7, 8, 10 })
                {
                    var values = Numbers(copy, false, 23, step, 100);
                    Check(values["count:1"] == 5 + step / 4 && values["power"] == MageSkillRules.Power(copy, 23, step, 100) &&
                        values["cooldown"] == (decimal)MageSkillRules.Cooldown(copy, step, false), "confirmed growth " + step);
                }
                copy.awakeningHitPeriod = 3;
                copy.awakeningHitIncrease = 3;
                Check(Format(copy, false, 0, 7).StartsWith("5/11/"), "test growth");
                copy.awakeningHitIncrease = 0;
                Check(!Numbers(copy).ContainsKey("baseCount:1") && Numbers(copy, false, 0, 7)["count:1"] == 5, "fixed count");
                copy.description = "{value:1:1}%/{stat:1:2:MoveSpeed:PercentMultiply}%";
                Array.Reverse(copy.actions);
                Array.Reverse(first.effects);
                AddAction(copy, ref copy.actions, first);
                Check(Format(copy) == "100%/-20%", "reorder and partial clone");
                var names = SkillEditorWindow.NumberLabels(copy.actions, Numbers(copy).Keys);
                Check(names.Values.Distinct().Count() == names.Count, "복제한 행동의 수치 이름 구별");
                string authored = string.Join(" ", names.Keys.Select(k => "{" + k + "}"));
                string display = SkillEditorWindow.TranslateTokens(authored, names, false);
                Check(!display.Contains("{value:") && SkillEditorWindow.TranslateTokens(display, names, true) == authored,
                    "한글로 편집해도 스킬 연결 번호 보존");
                string text = SkillEditorWindow.InsertNumber("총 회 공격", "횟수", 2, 2, out int caret);
                Check(text == "총 {횟수}회 공격" && text.Insert(caret, "!") == "총 {횟수}!회 공격", "문장 중간 삽입과 커서");
                Check(SkillEditorWindow.InsertNumber(text, "기본 횟수", 4, 4, out _) == "총 {기본 횟수}회 공격", "수치 중간에서 교체");
                Check(SkillEditorWindow.InsertNumber("총 다섯 회", "횟수", 4, 2, out _) == "총 {횟수} 회", "역방향 선택 교체");
                Check(SkillEditorWindow.InsertNumber("", "위력", 0, 0, out _) == "{위력}", "빈 설명에 첫 삽입");
                CopyToBloom(copy);
                copy.bloomDescription = copy.description;
                var bloom = copy.bloomActions.Single(a => a.actionKey == 1);
                var damage = bloom.effects.Single(e => e.effectKey == 1);
                damage.value = 200;
                SeparateBloomEffect(copy, damage);
                Check(Format(copy, true) == "200%/-20%" && Format(copy) == "100%/-20%", "split bloom key");
                var status = bloom.effects.Single(e => e.effectKey == 2);
                var stat = status.actions.Single();
                status.actions = new[] { stat, stat };
                Check(Error(copy, true) != null && Error(copy, false) == null, "ambiguous stat");
                status.actions = new[] { stat };
                bloom.effects = new[] { status };
                Check(Error(copy, true) != null, "deleted effect");
                copy.bloomDescription = "{count:1}";
                copy.bloomActions = copy.bloomActions.Where(a => a != bloom).ToArray();
                Check(Error(copy, true) != null, "deleted action");
                copy.description = "{count:1";
                Check(Error(copy, false) != null, "malformed token");
                copy.description = "{tick:1:2:Damage}/{period:1:2:Damage}";
                var part = new StatusAction { kind = EffectActionKind.Damage, value = 15, interval = .5f };
                var dot = first.effects.Single(e => e.effectKey == 2);
                dot.actions = new[] { part };
                Check(Format(copy) == "15/0.5", "periodic kind");
                dot.actions = new[] { part, part };
                Check(Error(copy, false) != null, "ambiguous period");
                Check(source.SkillId == 3009 && source.actions.Length == 3, "original intact");
                return $"Skill description {checks} passed";
            }
            finally { Object.DestroyImmediate(copy); }
        }
    }
}
