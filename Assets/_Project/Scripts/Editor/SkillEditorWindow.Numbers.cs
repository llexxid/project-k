using System;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private bool _numbers;
        private int _number;
        private long _previewAttack;
        private JobData _previewJob;

        partial void DrawNumbers()
        {
            _numbers = EditorGUILayout.Foldout(_numbers, "설명 수치 삽입 · 전투력 미리보기", true);
            if (!_numbers || SkillValidation.ExecutionError(_skill) != null) return;
            var mage = _skill as MageTowerSkillSO;
            long party = 0;
            if (mage != null)
            {
                if (SkillSandbox.Active == null)
                {
                    _testEnhance = EditorGUILayout.IntSlider("시험 강화", _testEnhance, 0, mage.maxEnhanceLevel);
                    _testAwakening = EditorGUILayout.IntSlider("시험 각성", _testAwakening, 0, mage.maxAwakeningLevel);
                    party = _previewAttack = Math.Max(0, EditorGUILayout.LongField("시험 파티 공격력", _previewAttack));
                }
                else
                {
                    party = SkillSandbox.Active.Players.Sum(p => p.Combatant.Stats.Final.Attack);
                    EditorGUILayout.LabelField($"격리 전투 기준  +{_testEnhance} · {_testAwakening}각성 · 파티 공격력 {party}");
                }
            }
            JobData job = null;
            if (_skill is PlayerSkillSO player && player.Use == SkillUse.Active && player.UsesMotion)
            {
                if (!_test.job && !_previewJob) _previewJob = SandboxSession.AutoJob(_original);
                job = _test.job ? _test.job : _previewJob;
                EditorGUILayout.LabelField("모션 기준 직업", job.DisplayName);
            }
            var numbers = SkillDescription.Numbers(_skill, _bloom, _testEnhance, _testAwakening, party, job);
            if (numbers.Count > 0)
            {
                var keys = numbers.Keys.ToArray();
                var labels = keys.Select(k => $"{NumberLabel(k)}   {{{k}}}   {numbers[k]:0.###}").ToArray();
                using var row = new EditorGUILayout.HorizontalScope();
                _number = EditorGUILayout.Popup(Mathf.Clamp(_number, 0, keys.Length - 1), labels);
                if (GUILayout.Button("문장 끝에 삽입", GUILayout.Width(115)))
                {
                    string token = "{" + keys[_number] + "}";
                    if (_bloom && mage != null) mage.bloomDescription += token;
                    else _skill.description += token;
                    GUI.FocusControl(null);
                }
            }
            EditorGUILayout.HelpBox(SkillDescription.Format(_skill, _bloom, _testEnhance, _testAwakening, party, job), MessageType.None);
            if (_skill.Use != SkillUse.Active || _skill is MonsterSkillSO) return;
            decimal units = SkillPower.Units(_skill, mage != null ? _testAwakening : 0, _bloom);
            decimal seconds = numbers["cooldown"];
            if (seconds > 0) EditorGUILayout.LabelField($"단일 대상 예정 피해 {units * 100:0.###}% · 초당 {units * 100 / seconds:0.###}%");
        }

        private static string NumberLabel(string key) => key.Split(':')[0] switch
        {
            "cooldown" => "쿨다운", "baseCooldown" => "기본 쿨다운", "range" => "사거리",
            "power" => "현재 위력", "basePower" => "기본 위력", "critical" => "치명타 확률",
            "contact" => "첫 타격 준비", "delay" => "지연", "radius" => "반경", "targets" => "대상 상한", "flight" => "비행 시간",
            "duration" => "행동 지속", "count" => "실행 횟수", "baseCount" => "기본 횟수",
            "interval" => "반복 간격", "salvo" => "회당 발사 수", "value" => "효과 수치",
            "seconds" => "상태 지속", "stat" => "스탯", "tick" => "주기 위력", "period" => "주기",
            "shield" => "보호막 비율", _ => key
        };
    }
}
