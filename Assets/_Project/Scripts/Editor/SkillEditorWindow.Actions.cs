using System;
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
        private static T Choice<T>(string label, T value) where T : Enum => (T)EditorGUILayout.EnumPopup(label, value);
        private static T Asset<T>(string label, T value) where T : Object =>
            (T)EditorGUILayout.ObjectField(label, value, typeof(T), false);
        private static StackPolicy Policy(StackPolicy value) => (StackPolicy)EditorGUILayout.EnumPopup(
            new GUIContent("중첩 정책"), value, v => (StackPolicy)v is StackPolicy.Ignore or StackPolicy.RefreshDuration or
                StackPolicy.Independent or StackPolicy.Strongest or StackPolicy.Additive, false);

        private void DrawSkill()
        {
            var s = _skill;
            var mage = s as MageTowerSkillSO;
            if (mage == null)
            {
                var use = Choice("유형", s.Use);
                if (s.Use != use)
                {
                    if (s is PlayerSkillSO p) p.use = use;
                    if (s is MonsterSkillSO monster) monster.use = use;
                    if (use != SkillUse.Active)
                        foreach (var a in s.actions) a.target = use == SkillUse.PartyPassive ? SkillTarget.Allies : SkillTarget.Self;
                }
            }
            s.nameKor = EditorGUILayout.TextField("한글명", s.nameKor);
            s.icon = Asset("아이콘", s.icon);
            EditorGUILayout.LabelField("설명");
            s.description = EditorGUILayout.TextArea(s.description, GUILayout.MinHeight(42));
            if (s.Use == SkillUse.Active)
            {
                s.condition = Choice("시전 조건", s.condition);
                s.baseCooldown = EditorGUILayout.FloatField("쿨다운 (초)", s.baseCooldown);
                s.range = EditorGUILayout.FloatField("사거리", s.range);
                if (s is MonsterSkillSO monsterSkill)
                {
                    monsterSkill.tongue = EditorGUILayout.Toggle("혀 공격", monsterSkill.tongue);
                    if (s.actions.Any(a => a.delivery == Delivery.Projectile))
                    {
                        monsterSkill.projectileArc = EditorGUILayout.FloatField("투사체 포물선", monsterSkill.projectileArc);
                        monsterSkill.projectileAngle = EditorGUILayout.FloatField("투사체 각도", monsterSkill.projectileAngle);
                    }
                    if (_basic && !monsterSkill.SupportsBasicAttack())
                        EditorGUILayout.HelpBox("기본 공격은 모션 시점에 적 하나를 고정해 한 번 타격합니다. 전달 방식과 필수 프리팹을 확인하세요.", MessageType.Warning);
                }
                if (s is PlayerSkillSO player)
                {
                    player.animationState = EditorGUILayout.TextField("시전 애니메이션", player.animationState);
                    if (!string.IsNullOrWhiteSpace(player.animationState))
                        player.animationDuration = EditorGUILayout.FloatField("모션 시간 (초)", player.animationDuration);
                }
            }
            if (mage == null) { DrawActions(ref s.actions); return; }
            mage.basePower = EditorGUILayout.FloatField("기본 위력", mage.basePower);
            mage.growth = Asset("공통 성장", mage.growth);
            mage.awakeningHitIncrease = EditorGUILayout.IntField("각성 추가 횟수", mage.awakeningHitIncrease);
            if (mage.awakeningHitIncrease > 0)
                mage.awakeningHitPeriod = EditorGUILayout.IntField("증가 주기 (각성 단계)", mage.awakeningHitPeriod);
            mage.criticalDamage = EditorGUILayout.FloatField("치명타 피해 (%)", mage.criticalDamage);
            mage.sfxName = EditorGUILayout.TextField("시전 효과음", mage.sfxName);
            mage.sfxLoopName = EditorGUILayout.TextField("반복 효과음", mage.sfxLoopName);
            _bloom = GUILayout.Toolbar(_bloom ? 1 : 0, new[] { "일반", "개화" }) == 1;
            if (!_bloom)
            {
                mage.criticalChance = EditorGUILayout.FloatField("치명타 확률 (%)", mage.criticalChance);
                DrawActions(ref s.actions);
                return;
            }
            mage.bloomName = EditorGUILayout.TextField("개화명", mage.bloomName);
            mage.bloomIcon = Asset("개화 아이콘", mage.bloomIcon);
            EditorGUILayout.LabelField("개화 설명");
            mage.bloomDescription = EditorGUILayout.TextArea(mage.bloomDescription, GUILayout.MinHeight(42));
            mage.bloomCriticalChance = EditorGUILayout.FloatField("치명타 확률 (%)", mage.bloomCriticalChance);
            mage.bloomCooldownMultiplier = EditorGUILayout.FloatField("쿨다운 배율", mage.bloomCooldownMultiplier);
            if (mage.bloomActions.Length == 0)
                EditorGUILayout.HelpBox("개화 행동이 없으면 일반 행동을 사용하고 위력에 1.15배를 적용합니다.", MessageType.Info);
            if (GUILayout.Button("일반 행동 전체 복사 · 효과 키 공유") && (mage.bloomActions.Length == 0 ||
                EditorUtility.DisplayDialog("개화 행동", "현재 개화 행동을 일반 행동으로 교체할까요?", "교체", "취소")))
            {
                CopyToBloom(mage);
                GUIUtility.ExitGUI();
            }
            DrawActions(ref mage.bloomActions);
        }

        private static void Row<T>(string label, ref T[] items, int index, Action duplicate = null)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            GUILayout.Label(label, EditorStyles.boldLabel);
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(index == 0))
                if (GUILayout.Button("↑", GUILayout.Width(28)))
                {
                    (items[index - 1], items[index]) = (items[index], items[index - 1]);
                    GUIUtility.ExitGUI();
                }
            using (new EditorGUI.DisabledScope(index + 1 >= items.Length))
                if (GUILayout.Button("↓", GUILayout.Width(28)))
                {
                    (items[index + 1], items[index]) = (items[index], items[index + 1]);
                    GUIUtility.ExitGUI();
                }
            if (duplicate != null && GUILayout.Button("복제", GUILayout.Width(52))) { duplicate(); GUIUtility.ExitGUI(); }
            if (GUILayout.Button("삭제", GUILayout.Width(52))) { ArrayUtility.RemoveAt(ref items, index); GUIUtility.ExitGUI(); }
        }

        private void DrawActions(ref SkillAction[] actions)
        {
            bool passive = _skill.Use != SkillUse.Active;
            for (int i = 0; i < actions.Length; i++)
            {
                using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                var a = actions[i];
                Row($"행동 {a.actionKey}", ref actions, i, () =>
                {
                    if (_bloom && _skill is MageTowerSkillSO m) AddAction(_skill, ref m.bloomActions, a);
                    else AddAction(_skill, ref _skill.actions, a);
                });
                if (passive)
                    EditorGUILayout.LabelField("대상", _skill.Use == SkillUse.PartyPassive ? "파티 전체" : "자신");
                else
                {
                    a.timing = Choice("시점", a.timing);
                    a.delay = EditorGUILayout.FloatField("첫 실행 지연 (초)", a.delay);
                    if (_skill is MageTowerSkillSO)
                    {
                        a.initialTargets = Choice("시전 시 적 수 조건", a.initialTargets);
                        a.continuous = EditorGUILayout.Toggle("매 프레임 이동·연출", a.continuous);
                        if (!a.continuous) a.salvoSize = EditorGUILayout.IntField("회당 발사 수", a.salvoSize);
                    }
                    if (!a.continuous)
                    {
                        a.count = EditorGUILayout.IntField("실행 횟수", a.count);
                        if (_skill is MageTowerSkillSO) a.addAwakeningHits = EditorGUILayout.Toggle("각성 횟수 반영", a.addAwakeningHits);
                        if (a.count > 1 || a.addAwakeningHits) a.interval = EditorGUILayout.FloatField("반복 간격 (초)", a.interval);
                    }
                    a.target = Choice("대상", a.target);
                    if (a.target != SkillTarget.Self) a.retarget = Choice("재조준", a.retarget);
                    a.delivery = Choice("전달", a.delivery);
                    if (a.target == SkillTarget.Front)
                    {
                        a.halfWidth = EditorGUILayout.FloatField("반너비", a.halfWidth);
                        a.halfHeight = EditorGUILayout.FloatField("반높이", a.halfHeight);
                    }
                    if (a.delivery != Delivery.Direct || a.target is SkillTarget.Enemies or SkillTarget.Allies or SkillTarget.RandomPoint)
                        a.radius = EditorGUILayout.FloatField("반경", a.radius);
                    if (a.target is SkillTarget.Enemies or SkillTarget.Allies or SkillTarget.Front || a.radius > 0)
                        a.maxTargets = EditorGUILayout.IntField("최대 대상 수", a.maxTargets);
                    if (a.delivery is Delivery.Projectile or Delivery.Area) a.speed = EditorGUILayout.FloatField("이동 속도", a.speed);
                    if (a.delivery is Delivery.Fall or Delivery.Projectile) a.flightTime = EditorGUILayout.FloatField("비행 시간 (초)", a.flightTime);
                    if (_skill is MageTowerSkillSO)
                    {
                        a.scatterRadius = EditorGUILayout.FloatField("분산 반경", a.scatterRadius);
                        a.groundAspect = EditorGUILayout.FloatField("장판 세로 비율", a.groundAspect);
                        a.contactDelay = EditorGUILayout.FloatField("명중 지연 (초)", a.contactDelay);
                        a.shakePixels = EditorGUILayout.FloatField("흔들림 (px)", a.shakePixels);
                        a.castPrefab = Asset("시전 연출", a.castPrefab);
                        a.impactPrefab = Asset("명중 연출", a.impactPrefab);
                        if (a.prefab != null || a.castPrefab != null || a.impactPrefab != null)
                        {
                            a.visualLifetime = EditorGUILayout.FloatField("연출 시간 (초)", a.visualLifetime);
                            a.visualOffsetY = EditorGUILayout.FloatField("연출 Y 보정", a.visualOffsetY);
                        }
                    }
                    if (a.delivery is Delivery.Area or Delivery.Fall) a.duration = EditorGUILayout.FloatField("지속시간 (초)", a.duration);
                    a.prefab = Asset(a.delivery == Delivery.Projectile ? "필수 투사체" : "선택 연출", a.prefab);
                }
                for (int j = 0; j < a.effects.Length; j++)
                {
                    using var effectBox = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                    var e = a.effects[j];
                    Row($"효과 {e.effectKey}", ref a.effects, j, () => AddEffect(_skill, a, e));
                    if (_bloom && _skill is MageTowerSkillSO mage && _skill.actions.Any(normal =>
                        normal.effects.Any(other => other.effectKey == e.effectKey)) && GUILayout.Button("일반형과 효과 키 분리"))
                        SeparateBloomEffect(mage, e);
                    if (!passive || e.kind != SkillEffectKind.Status) e.kind = Choice("효과 종류", e.kind);
                    if (e.kind == SkillEffectKind.Status)
                    {
                        DrawStatus(e, passive);
                        if (_skill is MageTowerSkillSO && a.delivery == Delivery.Area && a.duration > 0 &&
                            a.target == SkillTarget.Enemies)
                            e.endWithArea = EditorGUILayout.Toggle("장판 종료 시 함께 해제", e.endWithArea);
                    }
                    else e.value = EditorGUILayout.FloatField(e.kind is SkillEffectKind.Push or SkillEffectKind.Pull ? "세기" : "위력 (%)", e.value);
                }
                if (GUILayout.Button("+ 효과"))
                {
                    var e = AddEffect(_skill, a);
                    if (passive) e.kind = SkillEffectKind.Status;
                    GUIUtility.ExitGUI();
                }
            }
            if (GUILayout.Button("+ 행동"))
            {
                var a = AddAction(_skill, ref actions);
                if (passive) a.target = _skill.Use == SkillUse.PartyPassive ? SkillTarget.Allies : SkillTarget.Self;
                GUIUtility.ExitGUI();
            }
        }

        private static void DrawStatus(Effect e, bool passive)
        {
            e.status = Asset("공유 상태", e.status);
            if (e.status == null) return;
            var type = e.status.status;
            EditorGUILayout.LabelField("중첩 정책", e.status.policy.ToString());
            if (!passive && type != StatusType.Taunt) e.duration = EditorGUILayout.FloatField("상태 지속 (초)", e.duration);
            if (e.status.policy == StackPolicy.Strongest && !(e.actions.Length == 1 &&
                (type == StatusType.Slow || e.actions[0].kind == EffectActionKind.Stat && e.actions[0].stat == CombatStat.Defense)))
                e.priority = EditorGUILayout.FloatField("비교 우선순위", e.priority);
            if (type == StatusType.Slow) e.slowVisual = Choice("감속 표시", e.slowVisual);
            for (int i = 0; i < e.actions.Length; i++)
            {
                Row($"상태 행동 {i + 1}", ref e.actions, i);
                ref var a = ref e.actions[i];
                a.kind = Choice("행동 종류", a.kind);
                if (a.kind == EffectActionKind.Restrict)
                {
                    a.restrictions = (ControlRestriction)EditorGUILayout.EnumFlagsField("제한", a.restrictions);
                    continue;
                }
                bool flat = false;
                if (a.kind == EffectActionKind.Stat)
                {
                    a.stat = Choice("스탯", a.stat);
                    if (type != StatusType.Slow || a.stat != CombatStat.MoveSpeed)
                    {
                        a.operation = Choice("연산", a.operation);
                        flat = a.operation == StatOperation.Flat;
                    }
                }
                if (a.kind is EffectActionKind.Damage or EffectActionKind.Heal)
                    a.interval = EditorGUILayout.FloatField("주기 (초)", a.interval);
                a.value = EditorGUILayout.FloatField(flat ? "고정값" : "비율 (%)", a.value);
            }
            if (type != StatusType.Taunt && GUILayout.Button("+ 상태 행동")) { ArrayUtility.Add(ref e.actions, new StatusAction()); GUIUtility.ExitGUI(); }
        }
    }
}
