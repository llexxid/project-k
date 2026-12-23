using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        private readonly HashSet<SkillAction> _expanded = new();
        private readonly HashSet<SkillAction> _visuals = new();
        private bool _details;

        private static T Asset<T>(string label, T value) where T : Object =>
            (T)EditorGUILayout.ObjectField(label, value, typeof(T), false);

        private void DrawSkill(bool split)
        {
            var s = _skill;
            var mage = s as MageTowerSkillSO;
            using (new EditorGUILayout.VerticalScope(SectionStyle))
            {
                EditorGUILayout.LabelField(mage != null ? "기본 정보 · 두 형태 공통" : "기본 정보", EditorStyles.boldLabel);
                DrawBasics(s, mage);
            }
            if (!split) DrawDescription();
            EditorGUILayout.Space(5);
            EditorGUILayout.LabelField("어떤 효과가 있나요?", EditorStyles.boldLabel);
            if (!_bloom || mage == null) { DrawActions(ref s.actions); return; }
            if (mage.bloomActions.Length == 0)
                EditorGUILayout.HelpBox("개화 전용 행동이 없으면 일반형 행동을 사용하고 위력이 1.15배가 됩니다.", MessageType.Info);
            if (GUILayout.Button(new GUIContent("일반형 행동 전체 가져오기", "일반형의 행동과 효과를 복사하고 같은 효과 번호를 유지합니다.")) &&
                (mage.bloomActions.Length == 0 || EditorUtility.DisplayDialog("개화 행동", "현재 개화 행동을 일반 행동으로 교체할까요?", "교체", "취소")))
            {
                CopyToBloom(mage);
                GUIUtility.ExitGUI();
            }
            DrawActions(ref mage.bloomActions);
        }

        private void DrawBasics(SkillSO s, MageTowerSkillSO mage)
        {
            if (mage == null)
            {
                var use = Choice("사용 방식", s.Use);
                if (s.Use != use)
                {
                    if (s is PlayerSkillSO p) p.use = use;
                    if (s is MonsterSkillSO monster) monster.use = use;
                    if (use != SkillUse.Active)
                        foreach (var a in s.actions) a.target = use == SkillUse.PartyPassive ? SkillTarget.Allies : SkillTarget.Self;
                }
            }
            s.nameKor = EditorGUILayout.TextField("스킬 이름", s.nameKor);
            s.icon = Asset("스킬 아이콘", s.icon);
            if (s.Use == SkillUse.Active)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("언제 사용하나요?", EditorStyles.boldLabel);
                s.condition = Choice("자동 시전 조건", s.condition, mage != null ? MageConditions : null);
                s.baseCooldown = EditorGUILayout.FloatField("재사용 대기시간 (초)", s.baseCooldown);
                s.range = EditorGUILayout.FloatField("시전 사거리", s.range);
                if (s is MonsterSkillSO monsterSkill)
                {
                    monsterSkill.tongue = EditorGUILayout.Toggle("혀로 공격", monsterSkill.tongue);
                    if (s.actions.Any(a => a.delivery == Delivery.Projectile))
                    {
                        monsterSkill.projectileArc = EditorGUILayout.FloatField("투사체가 뜨는 높이", monsterSkill.projectileArc);
                        monsterSkill.projectileAngle = EditorGUILayout.FloatField("투사체 각도", monsterSkill.projectileAngle);
                    }
                    if (_basic && !monsterSkill.SupportsBasicAttack())
                        EditorGUILayout.HelpBox("기본 공격은 모션 시점에 적 하나를 고정해 한 번 타격합니다. 전달 방식과 필수 프리팹을 확인하세요.", MessageType.Warning);
                }
                if (s is PlayerSkillSO player)
                {
                    player.animationState = EditorGUILayout.TextField("시전 애니메이션 이름", player.animationState);
                    if (!string.IsNullOrWhiteSpace(player.animationState))
                        player.animationDuration = EditorGUILayout.FloatField("모션 시간 (초)", player.animationDuration);
                }
            }
            if (mage == null) return;
            mage.basePower = EditorGUILayout.FloatField("기본 위력", mage.basePower);
            _details = EditorGUILayout.Foldout(_details, "성장 · 치명타 피해 · 효과음", true);
            if (_details)
            {
                mage.growth = Asset("공통 성장 규칙", mage.growth);
                mage.awakeningHitIncrease = EditorGUILayout.IntField("각성 시 추가 실행 횟수", mage.awakeningHitIncrease);
                if (mage.awakeningHitIncrease > 0)
                    mage.awakeningHitPeriod = EditorGUILayout.IntField("몇 각성마다 추가할지", mage.awakeningHitPeriod);
                mage.criticalDamage = EditorGUILayout.FloatField("치명타 피해 (%)", mage.criticalDamage);
                mage.sfxName = EditorGUILayout.TextField("시전 효과음 이름", mage.sfxName);
                mage.sfxLoopName = EditorGUILayout.TextField("반복 효과음 이름", mage.sfxLoopName);
            }
            if (!_bloom)
            {
                mage.criticalChance = EditorGUILayout.FloatField("일반형 치명타 확률 (%)", mage.criticalChance);
                return;
            }
            EditorGUILayout.LabelField("개화형 설정", EditorStyles.boldLabel);
            mage.bloomName = EditorGUILayout.TextField("개화 이름", mage.bloomName);
            mage.bloomIcon = Asset("개화 아이콘", mage.bloomIcon);
            mage.bloomCriticalChance = EditorGUILayout.FloatField("개화형 치명타 확률 (%)", mage.bloomCriticalChance);
            mage.bloomCooldownMultiplier = EditorGUILayout.FloatField("재사용 대기시간 배율", mage.bloomCooldownMultiplier);
        }

        private static bool Row<T>(string label, ref T[] items, int index, Action duplicate = null, bool? expanded = null)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            if (expanded.HasValue) expanded = EditorGUILayout.Foldout(expanded.Value, label, true, EditorStyles.foldoutHeader);
            else GUILayout.Label(label, EditorStyles.boldLabel, GUILayout.MinWidth(65));
            using (new EditorGUI.DisabledScope(index == 0))
                if (GUILayout.Button(new GUIContent("↑", "위로 이동"), GUILayout.Width(28)))
                {
                    (items[index - 1], items[index]) = (items[index], items[index - 1]);
                    GUIUtility.ExitGUI();
                }
            using (new EditorGUI.DisabledScope(index + 1 >= items.Length))
                if (GUILayout.Button(new GUIContent("↓", "아래로 이동"), GUILayout.Width(28)))
                {
                    (items[index + 1], items[index]) = (items[index], items[index + 1]);
                    GUIUtility.ExitGUI();
                }
            if (duplicate != null && GUILayout.Button("복제", GUILayout.Width(52))) { duplicate(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("삭제", GUILayout.Width(52))) { ArrayUtility.RemoveAt(ref items, index); GUIUtility.ExitGUI(); }
            return expanded ?? true;
        }

        private static string EffectName(SkillAction a, Effect e)
        {
            if (e.kind == SkillEffectKind.Status && e.status != null)
                return e.status.status == StatusType.None ? StatusName(e.status) : Term(e.status.status);
            if (e.kind == SkillEffectKind.Damage)
            {
                if (a.timing == ActionTiming.End) return "종료 시 피해";
                if (a.delivery == Delivery.Fall) return "낙하 피해";
                if (a.delivery == Delivery.Area && a.count > 1) return "장판 피해";
                if (a.timing == ActionTiming.Impact) return "착지 피해";
                if (a.count > 1) return "반복 피해";
            }
            return Term(e.kind);
        }

        private static string ActionName(SkillAction a) => a.effects.Length == 0 ? "효과 미설정" :
            string.Join(" · ", a.effects.Select(e => EffectName(a, e)).Distinct());

        private string Summary(SkillAction a)
        {
            if (_skill.Use != SkillUse.Active)
                return _skill.Use == SkillUse.PartyPassive ? "파티 전체에 항상 적용합니다." : "자신에게 항상 적용합니다.";
            string start = a.timing switch
            {
                ActionTiming.Motion => "타격·발사 동작",
                ActionTiming.Impact => "낙하물 착지",
                ActionTiming.End => "선행 행동 종료",
                _ => "시전 시작"
            };
            string when = a.delay > 0 ? $"{start} {a.delay:0.###}초 후" : start + " 시";
            string target = a.target == SkillTarget.RandomPoint ? "무작위 지점에" : Term(a.target) + "에게";
            if (a.continuous) return $"{when}부터 {target} 계속 적용합니다.";
            if (a.effects.Length == 0) return "적용할 효과를 아래에서 추가하세요.";
            int count = a.addAwakeningHits && _skill is MageTowerSkillSO mage && mage.awakeningHitPeriod > 0
                ? SkillExecution.Count(a, mage, _testAwakening) : a.count;
            string repeat = count > 1 ? $"{a.interval:0.###}초 간격으로 총 {count}회" : $"{count}회";
            string delivery = a.delivery switch
            {
                Delivery.Projectile => "투사체를 발사합니다.",
                Delivery.Fall => $"낙하합니다. 비행 시간은 {a.flightTime:0.###}초입니다.",
                _ => "효과를 적용합니다."
            };
            return $"{when} {target} {repeat} {delivery}";
        }

        private void DrawActions(ref SkillAction[] actions)
        {
            bool passive = _skill.Use != SkillUse.Active;
            for (int i = 0; i < actions.Length; i++)
            {
                using var box = new EditorGUILayout.VerticalScope(SectionStyle);
                var a = actions[i];
                bool open = Row($"행동 {a.actionKey}   {ActionName(a)}", ref actions, i, () =>
                {
                    var copy = _bloom && _skill is MageTowerSkillSO m ? AddAction(_skill, ref m.bloomActions, a)
                        : AddAction(_skill, ref _skill.actions, a);
                    _expanded.Add(copy);
                }, _expanded.Contains(a));
                EditorGUILayout.LabelField(Summary(a), EditorStyles.wordWrappedLabel);
                if (!open) { _expanded.Remove(a); continue; }
                _expanded.Add(a);
                if (passive)
                    EditorGUILayout.LabelField("효과를 받는 대상", _skill.Use == SkillUse.PartyPassive ? "파티 전체" : "자신");
                else
                {
                    EditorGUILayout.Space(4);
                    a.timing = Choice("실행 기준 시점", a.timing);
                    a.delay = EditorGUILayout.FloatField("첫 실행까지 대기 (초)", a.delay);
                    if (_skill is MageTowerSkillSO)
                    {
                        a.initialTargets = Choice("시작할 때 필요한 적 수", a.initialTargets);
                        a.continuous = EditorGUILayout.Toggle("이동·연출을 계속 적용", a.continuous);
                        if (!a.continuous) a.salvoSize = EditorGUILayout.IntField("동시 발사 수", a.salvoSize);
                    }
                    if (!a.continuous)
                    {
                        a.count = EditorGUILayout.IntField("기본 실행 횟수", a.count);
                        if (_skill is MageTowerSkillSO) a.addAwakeningHits = EditorGUILayout.Toggle("각성 시 횟수 추가", a.addAwakeningHits);
                        if (a.count > 1 || a.addAwakeningHits) a.interval = EditorGUILayout.FloatField("실행 간격 (초)", a.interval);
                    }
                    EditorGUILayout.Space(5);
                    a.target = Choice("효과를 받는 대상", a.target);
                    if (a.target != SkillTarget.Self) a.retarget = Choice("대상 다시 선택", a.retarget);
                    a.delivery = Choice("효과 전달 방식", a.delivery);
                    if (a.target == SkillTarget.Front)
                    {
                        a.halfWidth = EditorGUILayout.FloatField("중심에서 좌우 거리", a.halfWidth);
                        a.halfHeight = EditorGUILayout.FloatField("중심에서 상하 거리", a.halfHeight);
                    }
                    if (a.delivery != Delivery.Direct || a.target is SkillTarget.Enemies or SkillTarget.Allies or SkillTarget.RandomPoint)
                        a.radius = EditorGUILayout.FloatField("효과 반경", a.radius);
                    if (a.target is SkillTarget.Enemies or SkillTarget.Allies or SkillTarget.Front || a.radius > 0)
                        a.maxTargets = EditorGUILayout.IntField("최대 대상 수 (0은 전체)", a.maxTargets);
                    if (a.delivery is Delivery.Projectile or Delivery.Area) a.speed = EditorGUILayout.FloatField("이동 속도", a.speed);
                    if (a.delivery is Delivery.Fall or Delivery.Projectile) a.flightTime = EditorGUILayout.FloatField("비행 시간 (초)", a.flightTime);
                    if (_skill is MageTowerSkillSO)
                    {
                        a.scatterRadius = EditorGUILayout.FloatField("착점이 퍼지는 반경", a.scatterRadius);
                        a.groundAspect = EditorGUILayout.FloatField("장판 세로 비율", a.groundAspect);
                        a.contactDelay = EditorGUILayout.FloatField("도착 후 명중까지 (초)", a.contactDelay);
                    }
                    if (a.delivery is Delivery.Area or Delivery.Fall) a.duration = EditorGUILayout.FloatField("지속시간 (초)", a.duration);
                    if (a.delivery == Delivery.Projectile) a.prefab = Asset("투사체 프리팹 (필수)", a.prefab);
                    DrawVisuals(a);
                }
                for (int j = 0; j < a.effects.Length; j++)
                {
                    using var effectBox = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                    var e = a.effects[j];
                    Row($"효과 {e.effectKey}   {EffectName(a, e)}", ref a.effects, j, () => AddEffect(_skill, a, e));
                    if (_bloom && _skill is MageTowerSkillSO mage && _skill.actions.Any(normal =>
                        normal.effects.Any(other => other.effectKey == e.effectKey)) &&
                        GUILayout.Button(new GUIContent("일반형과 별개 효과로 분리", "개화형에 새 효과 번호를 부여하고 설명의 연결을 옮깁니다.")))
                    {
                        SeparateBloomEffect(mage, e);
                        GUIUtility.ExitGUI();
                    }
                    if (!passive || e.kind != SkillEffectKind.Status) e.kind = Choice("효과 종류", e.kind);
                    if (e.kind == SkillEffectKind.Status)
                    {
                        DrawStatus(e, passive);
                        if (_skill is MageTowerSkillSO && a.delivery == Delivery.Area && a.duration > 0 &&
                            a.target == SkillTarget.Enemies)
                            e.endWithArea = EditorGUILayout.Toggle("장판 종료 시 함께 해제", e.endWithArea);
                    }
                    else e.value = EditorGUILayout.FloatField(e.kind switch
                    {
                        SkillEffectKind.Damage => "피해량 (%)",
                        SkillEffectKind.Heal => "회복량 (%)",
                        _ => "이동 세기"
                    }, e.value);
                }
                if (GUILayout.Button("+ 효과 추가"))
                {
                    var e = AddEffect(_skill, a);
                    if (passive) e.kind = SkillEffectKind.Status;
                    GUIUtility.ExitGUI();
                }
            }
            if (GUILayout.Button("+ 행동 추가", GUILayout.Height(24)))
            {
                var a = AddAction(_skill, ref actions);
                _expanded.Add(a);
                if (passive) a.target = _skill.Use == SkillUse.PartyPassive ? SkillTarget.Allies : SkillTarget.Self;
                GUIUtility.ExitGUI();
            }
        }

        private void DrawVisuals(SkillAction a)
        {
            if (_skill is not MageTowerSkillSO && a.delivery == Delivery.Projectile) return;
            if (!EditorGUILayout.Foldout(_visuals.Contains(a), "시각 연출 설정", true))
            {
                _visuals.Remove(a);
                return;
            }
            _visuals.Add(a);
            if (a.delivery != Delivery.Projectile) a.prefab = Asset("기본 연출 (선택)", a.prefab);
            if (_skill is not MageTowerSkillSO) return;
            a.shakePixels = EditorGUILayout.FloatField("화면 흔들림 (픽셀)", a.shakePixels);
            a.castPrefab = Asset("시전할 때", a.castPrefab);
            a.impactPrefab = Asset("명중할 때", a.impactPrefab);
            if (a.prefab == null && a.castPrefab == null && a.impactPrefab == null) return;
            a.visualLifetime = EditorGUILayout.FloatField("연출 지속시간 (초)", a.visualLifetime);
            a.visualOffsetY = EditorGUILayout.FloatField("연출 높이 조정", a.visualOffsetY);
        }

        private static void DrawStatus(Effect e, bool passive)
        {
            e.status = Asset("공유 상태", e.status);
            if (e.status == null) return;
            var type = e.status.status;
            EditorGUILayout.LabelField("중첩 방식", Term(e.status.policy));
            if (!passive && type != StatusType.Taunt) e.duration = EditorGUILayout.FloatField("상태 지속 (초)", e.duration);
            if (e.status.policy == StackPolicy.Strongest && !(e.actions.Length == 1 &&
                (type == StatusType.Slow || e.actions[0].kind == EffectActionKind.Stat && e.actions[0].stat == CombatStat.Defense)))
                e.priority = EditorGUILayout.FloatField("비교 우선순위", e.priority);
            if (type == StatusType.Slow) e.slowVisual = Choice("감속 표시", e.slowVisual);
            for (int i = 0; i < e.actions.Length; i++)
            {
                Row($"상태 상세 효과 {i + 1}", ref e.actions, i);
                ref var a = ref e.actions[i];
                a.kind = Choice("적용할 변화", a.kind);
                if (a.kind == EffectActionKind.Restrict)
                {
                    a.restrictions = Restrictions(a.restrictions);
                    continue;
                }
                bool flat = false;
                if (a.kind == EffectActionKind.Stat)
                {
                    a.stat = Choice("바꿀 능력치", a.stat);
                    if (type != StatusType.Slow || a.stat != CombatStat.MoveSpeed)
                    {
                        a.operation = Choice("계산 방식", a.operation);
                        flat = a.operation == StatOperation.Flat;
                    }
                }
                if (a.kind is EffectActionKind.Damage or EffectActionKind.Heal)
                    a.interval = EditorGUILayout.FloatField("적용 간격 (초)", a.interval);
                a.value = EditorGUILayout.FloatField(flat ? "고정값" : "비율 (%)", a.value);
            }
            if (type != StatusType.Taunt && GUILayout.Button("+ 상태 상세 효과 추가")) { ArrayUtility.Add(ref e.actions, new StatusAction()); GUIUtility.ExitGUI(); }
        }
    }
}
