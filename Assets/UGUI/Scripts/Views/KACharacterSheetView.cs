using System.Collections.Generic;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using TermKind = KingdomIdle.UGUI.StatTermView.Kind;

namespace KingdomIdle.UGUI
{
    /// <summary>
    /// 왕국군 종합(캐릭터) 시트. 프리팹: Panel_KACharacterSheet.prefab
    /// 스탯 블록(초상화+HP바+ATK/이동 칩) = 버튼 → 탭하면 상세 스탯 방정식이 롤다운.
    /// 스킬은 스탯 블록 아래에 표시(별도 스킬 탭 제거). 컨트롤러가 값/방정식/스킬을 채운다.
    /// </summary>
    public sealed class KACharacterSheetView : MonoBehaviour
    {
        [Header("Portrait / Job")]
        [SerializeField] internal Image portraitInner;   // 초상화(RectMask2D 내부, 고정 스케일)
        [SerializeField] internal TMP_Text jobLabel;

        [Header("Stats block (버튼 → 상세 롤다운)")]
        [SerializeField] internal Button statsButton;
        [SerializeField] internal Image hpFill;          // HP 채움(현재/최대, 색은 비율)
        [SerializeField] internal TMP_Text hpValueLabel; // "3600 / 3600"
        [SerializeField] internal TMP_Text atkValueLabel;
        [SerializeField] internal TMP_Text moveValueLabel;
        [SerializeField] internal RectTransform expandArrow; // 펼침 시 회전

        [Header("Detail rolldown")]
        [SerializeField] internal GameObject detailRoot;     // 접힘/펼침 컨테이너
        [SerializeField] internal RectTransform atkEqRow;    // 공격력 방정식 term 컨테이너(HLayout)
        [SerializeField] internal RectTransform hpEqRow;     // 체력 방정식 term 컨테이너
        [SerializeField] internal GameObject termPopup;      // term 설명 팝업
        [SerializeField] internal TMP_Text termPopupLabel;
        [SerializeField] internal RectTransform termPopupRect;

        [Header("Skills (스탯 탭 하단)")]
        [SerializeField] internal RectTransform skillsRoot;  // 스킬 행 컨테이너

        [Header("Equipped")]
        [SerializeField] internal TMP_Text equippedLabel;
        private Equation[] _rows;
        private Equation _openSources;
        private TermKind _openTerm;
        private const string Hint = "숫자를 눌러 항목을 확인하세요";

        internal void CloseDetail()
        {
            _openSources = null;
            if (termPopupLabel != null) termPopupLabel.text = Hint;
        }

        internal void RefreshDetail(Player player, GameObject termPrefab)
        {
            if (!detailRoot.activeInHierarchy || termPrefab == null) return;
            var actor = player.Combatant;
            if (_rows == null)
            {
                // 빈 HP 행을 복제하면 스크롤 영역과 버튼 배치도 원본 설정을 따른다.
                var template = hpEqRow.GetComponentInParent<ScrollRect>(true).viewport.parent;
                RectTransform Clone()
                {
                    var copy = Instantiate(template, template.parent, false);
                    copy.SetSiblingIndex(termPopup.transform.GetSiblingIndex());
                    return copy.GetComponentInChildren<ScrollRect>(true).content;
                }
                _rows = new[]
                {
                    new Equation(this, atkEqRow, termPrefab, CombatStat.Attack, "공격력"),
                    new Equation(this, hpEqRow, termPrefab, CombatStat.MaxHP, "최대 HP"),
                    new Equation(this, Clone(), termPrefab, CombatStat.Defense, "방어력"),
                    new Equation(this, Clone(), termPrefab, CombatStat.CriticalChance, "치명타 확률"),
                    new Equation(this, Clone(), termPrefab, CombatStat.CriticalDamage, "치명타 피해")
                };
                // TMP 줄바꿈에서 계산한 선호 높이를 부모 레이아웃까지 전달한다.
                var popupLayout = termPopup.GetComponent<LayoutElement>();
                popupLayout.minHeight = 112f;
                popupLayout.preferredHeight = -1f;
            }

            var profile = actor.Stats.Profile;
            var final = actor.Stats.Final;
            _rows[0].BuildStatEquation(actor, profile.Attack, final.Attack, player.playerStatus.AtkBreakdown());
            _rows[1].BuildStatEquation(actor, profile.MaxHP, final.MaxHP, player.playerStatus.MaxHPBreakdown());
            _rows[2].BuildStatEquation(actor, profile.Defense, final.Defense);
            _rows[3].BuildStatEquation(actor, profile.CriticalChance, final.CriticalChance);
            _rows[4].BuildStatEquation(actor, profile.CriticalDamage, final.CriticalDamage);
            if (_openTerm == TermKind.Temporary) _openSources?.ShowSources();
        }

        // 행과 항의 소유자는 시트 한 장이다. 수치 변경 시 기존 항을 순서대로 재사용한다.
        private sealed class Equation
        {
            private readonly KACharacterSheetView _sheet;
            private readonly RectTransform _terms;
            private readonly GameObject _prefab;
            private readonly CombatStat _stat;
            private readonly string _label;
            private readonly List<StatTermView> _values = new();
            private readonly List<TMP_Text> _operators = new();
            private int _valueCount, _operatorCount, _position;
            private Combatant _actor;
            private (decimal profile, decimal final, bool temporary, long basis, int gear, decimal passive,
                decimal aura, decimal account, decimal reincarnation, decimal growth) _shown;

            public Equation(KACharacterSheetView sheet, RectTransform terms, GameObject prefab, CombatStat stat, string label)
            {
                _sheet = sheet;
                _terms = terms;
                _prefab = prefab;
                _stat = stat;
                _label = label;
                var title = terms.parent.parent.Find("Label").GetComponent<TMP_Text>();
                title.text = label;
                title.textWrappingMode = TextWrappingModes.NoWrap;
                var size = title.GetComponent<LayoutElement>();
                size.minWidth = size.preferredWidth = 220f;
            }

            private bool Percent => _stat is CombatStat.CriticalChance or CombatStat.CriticalDamage;

            public void BuildStatEquation(Combatant actor, decimal profile, decimal final, PlayerStatus.StatBreakdown? detail = null)
            {
                bool temporary = HasContribution(actor);
                var terms = detail.GetValueOrDefault();
                var current = (profile, final, temporary, terms.Base, terms.Equip, terms.Passive,
                    terms.AuraRate, terms.AccountRate, terms.ReincarnationRate, terms.GrowthMultiplier);
                if (_actor == actor && current == _shown) return;
                _actor = actor;
                _shown = current;
                _valueCount = _operatorCount = _position = 0;
                if (_sheet._openSources == this && _sheet._openTerm != TermKind.Temporary)
                    ShowExplanation(_sheet._openTerm);
                if (detail is { } b)
                {
                    Op("(");
                    Term(NumberNotation.Format(b.Base), TermKind.Base);
                    if (b.Equip != 0) { Op("+"); Term(NumberNotation.Format(b.Equip), TermKind.Equipment); }
                    if (b.Passive != 0) { Op("+"); Term(NumberNotation.Format(b.Passive), TermKind.Passive); }
                    Op(")");
                    if (b.HasEnhance) { Op("×"); Term(b.GrowthMultiplier.ToString("0.###"), TermKind.Growth); }
                    if (b.HasBuff)
                    {
                        Op("×");
                        Term((1m + b.AuraRate + b.AccountRate + b.ReincarnationRate).ToString("0.00#"), TermKind.Rates);
                    }
                }
                else Term(Format(profile), TermKind.Base);

                if (temporary)
                {
                    Op(final < profile ? "−" : "+");
                    var amount = System.Math.Abs(final - profile);
                    Term(Percent ? $"[{amount:0.####}%p]" : $"[{NumberNotation.Format(amount)}]", TermKind.Temporary);
                }
                Op("=");
                Term(Format(final), TermKind.Final);

                for (int i = _valueCount; i < _values.Count; i++) _values[i].gameObject.SetActive(false);
                for (int i = _operatorCount; i < _operators.Count; i++) _operators[i].gameObject.SetActive(false);
            }

            private string Format(decimal value) => Percent ? $"{value:0.####}%" : NumberNotation.Format(value);

            private void Place(Transform item)
            {
                if (item.GetSiblingIndex() != _position) item.SetSiblingIndex(_position);
                _position++;
                if (!item.gameObject.activeSelf) item.gameObject.SetActive(true);
            }

            private void Term(string value, TermKind kind)
            {
                if (_values.Count == _valueCount)
                    _values.Add(Instantiate(_prefab, _terms, false).GetComponent<StatTermView>());
                var term = _values[_valueCount++];
                Place(term.transform);
                term.Set(value, kind, OnTap);
            }

            private void Op(string symbol)
            {
                if (_operatorCount == _operators.Count)
                {
                    var go = new GameObject("Op", typeof(RectTransform)) { layer = _terms.gameObject.layer };
                    go.transform.SetParent(_terms, false);
                    var text = go.AddComponent<TextMeshProUGUI>();
                    text.font = _sheet.termPopupLabel.font;
                    text.fontSize = 26f;
                    text.color = UguiTheme.TextSecondary;
                    text.alignment = TextAlignmentOptions.Center;
                    text.raycastTarget = false;
                    text.fontStyle = FontStyles.Bold;
                    go.AddComponent<LayoutElement>().preferredHeight = 44f;
                    _operators.Add(text);
                }
                var op = _operators[_operatorCount++];
                Place(op.transform);
                op.text = symbol;
                op.GetComponent<LayoutElement>().preferredWidth = symbol is "(" or ")" ? 14f : 26f;
            }

            private void OnTap(TermKind kind)
            {
                if (!_sheet.detailRoot.activeInHierarchy) return;
                _sheet.termPopup.SetActive(true);
                _sheet._openSources = this;
                _sheet._openTerm = kind;
                if (kind == TermKind.Temporary) ShowSources();
                else ShowExplanation(kind);
            }

            // 항이 추가·제거되면 같은 버튼이 다른 뜻으로 재사용될 수 있다.
            private void ShowExplanation(TermKind kind)
            {
                string explanation = kind switch
                {
                    TermKind.Base => _stat is CombatStat.Attack or CombatStat.MaxHP ? $"전직 기본 {_label}" : $"상시 {_label}",
                    TermKind.Equipment when _shown.gear != 0 => $"장비 {_label}",
                    TermKind.Passive when _shown.passive != 0 => $"패시브 {_label}",
                    TermKind.Growth when _shown.growth != 1m => "골드 강화 레벨당 1.025배 누적",
                    TermKind.Rates when _shown.aura + _shown.account + _shown.reincarnation != 0m =>
                        $"오라 {_shown.aura:P1} + 계정 {_shown.account:P1} + 환생 {_shown.reincarnation:P1}",
                    TermKind.Final => $"최종 {_label}",
                    _ => null
                };
                if (explanation == null) _sheet.CloseDetail();
                else _sheet.termPopupLabel.text = explanation;
            }

            private bool HasContribution(Combatant actor)
            {
                var effects = actor.Effects.ActiveEffects;
                for (int i = 0; i < effects.Count; i++)
                {
                    var effect = effects[i];
                    if (effect.Active == effect.ProfileActive) continue;
                    var actions = effect.Definition.Actions;
                    for (int j = 0; j < actions.Count; j++)
                        if (actions[j].Kind == EffectActionKind.Stat && actions[j].Target == _stat) return true;
                }
                return false;
            }

            public void ShowSources()
            {
                var sources = new Dictionary<(EffectSource kind, int skill, bool suppressed), Contributions>();
                foreach (var effect in _actor.Effects.ActiveEffects)
                {
                    if (effect.Active == effect.ProfileActive) continue;
                    foreach (var action in effect.Definition.Actions)
                    {
                        if (action.Kind != EffectActionKind.Stat || action.Target != _stat) continue;
                        var key = (effect.SourceKind, effect.SkillId, effect.ProfileActive);
                        if (!sources.TryGetValue(key, out var values)) sources[key] = values = new Contributions();
                        values.Add(action);
                    }
                }
                if (sources.Count == 0) { _sheet.CloseDetail(); return; }

                var lines = new List<string>(sources.Count);
                foreach (var entry in sources)
                {
                    var (kind, skill, suppressed) = entry.Key;
                    string suffix = suppressed ? " (억제됨)" : "";
                    lines.Add($"{SkillName(kind, skill)}    {_label} {entry.Value.Text(Percent)}{suffix}");
                }
                _sheet.termPopupLabel.text = string.Join("\n", lines);
            }

            private static string SkillName(EffectSource source, int skill)
            {
                if (source == EffectSource.MageTower)
                    return MageTowerManager.Instance?.GetSkillById(skill >= MageTowerSkillSO.IdOffset ?
                        skill - MageTowerSkillSO.IdOffset : skill)?.nameKor ?? $"마탑 스킬 {skill}";
                if (skill is >= 1000 and < 2000)
                {
                    var jobs = KingdomIdle.KingdomArmy.KingdomArmyManager.Instance?.JobDB?.jobs;
                    if (jobs != null)
                        foreach (var job in jobs)
                        {
                            if (job == null) continue;
                            if (job.basicSkill != null && job.basicSkill.SkillId == skill) return job.basicSkill.nameKor;
                            foreach (var so in job.skills)
                                if (so != null && so.SkillId == skill) return so.nameKor;
                        }
                }
                if (source == EffectSource.MonsterSkill) return $"몬스터 스킬 {skill}";
                if (source == EffectSource.PartyAura) return $"파티 오라 {skill}";
                if (source == EffectSource.Passive) return $"패시브 {skill}";
                return (SpecialSkillKind)skill switch
                {
                    SpecialSkillKind.IronWill => "강철의 의지",
                    SpecialSkillKind.ChargeShot => "집중 사격",
                    SpecialSkillKind.EnergyPulse => "힘의 파동",
                    _ => $"직업 스킬 {skill}"
                };
            }

            private sealed class Contributions
            {
                private decimal? _flat, _percent;
                private readonly List<string> _products = new();

                public void Add(StatusEffectAction action)
                {
                    switch (action.Operation)
                    {
                        case StatOperation.Flat: _flat = _flat.GetValueOrDefault() + action.Value; break;
                        case StatOperation.PercentAdd: _percent = _percent.GetValueOrDefault() + action.Value * 100m; break;
                        case StatOperation.PercentMultiply: _products.Add($"×{action.Value:0.####}"); break;
                    }
                }

                public string Text(bool points)
                {
                    var parts = new List<string>();
                    if (_flat.HasValue) parts.Add($"{_flat:+0.####;-0.####;0}{(points ? "%p" : "")}");
                    if (_percent.HasValue) parts.Add($"{_percent:+0.####;-0.####;0}%");
                    parts.AddRange(_products);
                    return string.Join(" · ", parts);
                }
            }
        }
    }
}
