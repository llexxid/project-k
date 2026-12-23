using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private const string DescriptionField = "SkillDescription";
        private string _numberKey, _lastText;
        private Dictionary<string, string> _labels = new();
        private int _caret, _anchor;
        private bool _focusDescription;
        private long _previewAttack;
        private JobData _previewJob;
        private GUIStyle _textArea;
        private float DescriptionWidth => Mathf.Clamp((position.width - 240) * .4f, 350, 500);

        private void ResetDescription()
        {
            _numberKey = _lastText = null;
            _labels.Clear();
            _focusDescription = false;
        }

        private void DrawDescription()
        {
            using var box = new EditorGUILayout.VerticalScope(SectionStyle);
            var mage = _skill as MageTowerSkillSO;
            EditorGUILayout.LabelField(mage == null ? "스킬 설명" : _bloom ? "개화형 설명" : "일반형 설명", EditorStyles.boldLabel);
            bool valid = SkillValidation.ExecutionError(_skill) == null;
            JobData job = null;
            if (valid && _skill is PlayerSkillSO player && player.Use == SkillUse.Active && player.UsesMotion)
            {
                if (!_test.job && !_previewJob) _previewJob = SandboxSession.AutoJob(_original);
                job = _test.job ? _test.job : _previewJob;
            }
            long party = SkillSandbox.Active != null && mage != null
                ? SkillSandbox.Active.Players.Sum(p => p.Combatant.Stats.Final.Attack) : _previewAttack;
            var numbers = valid ? SkillDescription.Numbers(_skill, _bloom, _testEnhance, _testAwakening, party, job) : null;
            // 새 행동에 효과를 추가하는 도중에도 기존 설명의 한글 수치 이름은 유지한다.
            if (numbers != null) _labels = NumberLabels(mage != null ? mage.ActionsFor(_bloom) : _skill.actions, numbers.Keys);
            string original = _bloom ? mage.bloomDescription : _skill.description;
            string display = TranslateTokens(original ?? "", _labels, false);
            string edited = EditDescription(display);
            if (numbers != null && numbers.Count > 0)
            {
                EditorGUILayout.Space(3);
                EditorGUILayout.LabelField("수치 넣기", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    var keys = numbers.Keys.ToArray();
                    int index = Math.Max(0, Array.IndexOf(keys, _numberKey));
                    var choices = keys.Select(k => $"{_labels[k]}    {numbers[k]:0.###}").ToArray();
                    index = EditorGUILayout.Popup(index, choices);
                    _numberKey = keys[index];
                    if (GUILayout.Button("커서에 넣기", GUILayout.Width(88)))
                    {
                        edited = InsertNumber(edited, _labels[_numberKey], _caret, _anchor, out _caret);
                        _anchor = _caret;
                        GUI.FocusControl(DescriptionField);
                        _focusDescription = true;
                        Repaint();
                    }
                }
                EditorGUILayout.LabelField("숫자만 바뀝니다. 초, 회, % 등 단위는 직접 적어 주세요.", EditorStyles.wordWrappedMiniLabel);
            }
            if (edited != display)
            {
                string template = TranslateTokens(edited, _labels, true);
                if (_bloom) mage.bloomDescription = template;
                else _skill.description = template;
                _focusDescription = true;
            }
            _lastText = edited;
            if (!valid)
            {
                EditorGUILayout.HelpBox("행동과 효과 설정을 완료하면 수치 넣기와 미리보기를 사용할 수 있습니다.", MessageType.Info);
                return;
            }
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("게임에 보이는 설명", EditorStyles.boldLabel);
            if (_bloom && string.IsNullOrWhiteSpace(mage.bloomDescription))
                EditorGUILayout.LabelField("개화 설명을 비우면 일반형 문구를 사용합니다.", EditorStyles.wordWrappedMiniLabel);
            string preview = SkillDescription.Format(_skill, _bloom, _testEnhance, _testAwakening, party, job);
            EditorGUILayout.LabelField(string.IsNullOrEmpty(preview) ? "아직 작성한 설명이 없습니다." : preview, EditorStyles.wordWrappedLabel);
            if (preview.Contains('?') && SkillDescription.Error(_skill, _bloom) is string error)
                EditorGUILayout.HelpBox(error, MessageType.Warning);

            if (mage != null)
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField("미리보기 기준", EditorStyles.boldLabel);
                if (SkillSandbox.Active == null)
                {
                    _testEnhance = EditorGUILayout.IntSlider("강화 단계", _testEnhance, 0, mage.maxEnhanceLevel);
                    _testAwakening = EditorGUILayout.IntSlider("각성 단계", _testAwakening, 0, mage.maxAwakeningLevel);
                    _previewAttack = Math.Max(0, EditorGUILayout.LongField("파티 공격력", _previewAttack));
                }
                else EditorGUILayout.LabelField($"테스트 전투 기준  {_testEnhance}강 · {_testAwakening}각성 · 파티 공격력 {party}",
                    EditorStyles.wordWrappedLabel);
            }
            if (job != null) EditorGUILayout.LabelField("공격 동작 기준", job.DisplayName);
            if (_skill.Use != SkillUse.Active || _skill is MonsterSkillSO) return;
            decimal units = SkillPower.Units(_skill, mage != null ? _testAwakening : 0, _bloom);
            decimal seconds = numbers["cooldown"];
            if (seconds <= 0) return;
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("전투력 계산 기준 · 적 1명", EditorStyles.boldLabel);
            EditorGUILayout.LabelField($"한 번 시전 시 {units * 100:0.###}%  ·  초당 {units * 100 / seconds:0.###}%", EditorStyles.wordWrappedLabel);
        }

        // 수치 목록으로 포커스를 옮겨도 마지막 커서와 선택 범위를 사용한다.
        private string EditDescription(string text)
        {
            if (_lastText != text) _caret = _anchor = text.Length;
            _textArea ??= new GUIStyle(EditorStyles.textArea) { wordWrap = true, padding = new RectOffset(7, 7, 6, 6) };
            GUI.SetNextControlName(DescriptionField);
            float width = position.width >= 1080 ? DescriptionWidth : position.width - 240;
            float height = _textArea.CalcHeight(new GUIContent(text), width - 56);
            string edited = GUILayout.TextArea(text, _textArea, GUILayout.MinHeight(Mathf.Clamp(height, 76, 180)), GUILayout.ExpandWidth(true));
            // 첫 편집 때 저장 안내가 나타나면 IMGUI가 입력란에 새 번호를 부여한다.
            bool restore = _focusDescription && Event.current.type == EventType.Repaint;
            if (restore) GUI.FocusControl(DescriptionField);
            if (GUI.GetNameOfFocusedControl() != DescriptionField) return edited;
            var editor = (TextEditor)GUIUtility.GetStateObject(typeof(TextEditor), GUIUtility.keyboardControl);
            if (restore)
            {
                editor.OnFocus();
                editor.text = text;
                editor.cursorIndex = editor.selectIndex = _caret;
                _focusDescription = false;
                Repaint();
            }
            if (_focusDescription && edited == text) return edited;
            _caret = editor.cursorIndex;
            _anchor = editor.selectIndex;
            return edited;
        }

        internal static string InsertNumber(string text, string label, int cursor, int anchor, out int next)
        {
            int start = Mathf.Clamp(Math.Min(cursor, anchor), 0, text.Length);
            int end = Mathf.Clamp(Math.Max(cursor, anchor), 0, text.Length);
            // 연결된 수치 안에서 삽입하면 기존 항목을 통째로 교체한다.
            foreach (System.Text.RegularExpressions.Match item in System.Text.RegularExpressions.Regex.Matches(text, @"\{[^{}]+\}"))
            {
                int after = item.Index + item.Length;
                if (start > item.Index && start < after) start = item.Index;
                if (end > item.Index && end < after) end = after;
            }
            string token = "{" + label + "}";
            next = start + token.Length;
            return text.Remove(start, end - start).Insert(start, token);
        }

        // 설명 원문에는 기존 연결 키를 보존하고, 편집창에만 사람이 읽을 수 있는 이름을 쓴다.
        internal static string TranslateTokens(string text, Dictionary<string, string> labels, bool toKeys)
        {
            foreach (var pair in labels)
            {
                string from = toKeys ? pair.Value : pair.Key;
                if (!text.Contains(from)) continue;
                text = text.Replace("{" + from + "}", "{" + (toKeys ? pair.Key : pair.Value) + "}");
            }
            return text;
        }

        internal static Dictionary<string, string> NumberLabels(SkillAction[] actions, IEnumerable<string> keys)
        {
            var labels = new Dictionary<string, string>();
            foreach (string key in keys)
            {
                var parts = key.Split(':');
                int actionKey = parts.Length > 1 ? int.Parse(parts[1]) : 0;
                int effectKey = parts.Length > 2 ? int.Parse(parts[2]) : 0;
                var a = actionKey > 0 ? Array.Find(actions, x => x.actionKey == actionKey) : null;
                var e = effectKey > 0 ? Array.Find(a.effects, x => x.effectKey == effectKey) : null;
                string label = parts[0] switch
                {
                    "cooldown" => "현재 재사용 대기시간", "baseCooldown" => "기본 재사용 대기시간", "range" => "시전 사거리",
                    "power" => "현재 위력", "basePower" => "기본 위력", "critical" => "치명타 확률",
                    "contact" => "첫 명중까지", "delay" => "첫 실행까지", "radius" => "효과 반경",
                    "targets" => "최대 대상 수", "flight" => a.delivery == Delivery.Fall ? "낙하 시간" : "비행 시간", "duration" => "지속시간",
                    "count" => "실행 횟수", "baseCount" => "기본 실행 횟수", "interval" => "실행 간격",
                    "salvo" => "동시 발사 수", "value" => EffectName(a, e),
                    "seconds" => EffectName(a, e) + " 지속시간",
                    "stat" => Term(Enum.Parse<CombatStat>(parts[3])) + " 변화량",
                    "tick" => parts[3] == "Damage" ? "주기 피해량" : "주기 회복량",
                    "period" => parts[3] == "Damage" ? "피해 간격" : "회복 간격",
                    "shield" => "보호막 비율", _ => key
                };
                if (a != null && e == null && a.effects.Length != 0 && parts[0] != "flight")
                {
                    var title = EffectName(a, a.effects[0]);
                    if (a.delivery == Delivery.Area && a.effects[0].kind == SkillEffectKind.Damage) title = "장판";
                    label = title + " " + (parts[0] == "radius" ? "반경" : label);
                }
                labels.Add(key, label);
            }
            // 이름이 겹칠 때만 두 항목 모두에 번호를 붙인다. 순서를 바꿔도 연결은 그대로다.
            foreach (var group in labels.GroupBy(pair => pair.Value).Where(g => g.Count() > 1))
                foreach (var pair in group)
                {
                    var parts = pair.Key.Split(':');
                    string suffix = $" · 행동 {parts[1]}";
                    if (parts.Length > 2) suffix += $" 효과 {parts[2]}";
                    if (parts[0] == "stat") suffix += " · " + Term(Enum.Parse<StatOperation>(parts[4]));
                    labels[pair.Key] += suffix;
                }
            return labels;
        }
    }
}
