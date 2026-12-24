using System;
using System.Linq;
using System.Text.RegularExpressions;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using Scripts.Core;
using Scripts.Monster;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow
    {
        [SerializeField] private SandboxSession.Setup _test = new();
        private int _testCaster, _testTarget, _testEnhance, _testAwakening;
        private bool _testBloom, _showTest = true;
        private Vector2 _testScroll;
        private Vector2 _aim;

        private void OnInspectorUpdate()
        {
            if (SkillSandbox.Active) Repaint();
        }

        private void OnDestroy()
        {
            if (SandboxSession.Pending && EditorApplication.isPlayingOrWillChangePlaymode)
                EditorApplication.isPlaying = false;
        }

        partial void DrawTest()
        {
            _showTest = EditorGUILayout.Foldout(_showTest, "스킬 테스트 · 별도 전장에서 실행", true);
            if (!_showTest) return;
            var arena = SkillSandbox.Active;
            var error = SkillValidation.ExecutionError(_skill);
            if (arena == null)
            {
                if (SandboxSession.Pending)
                {
                    if (GUILayout.Button("테스트 취소 후 원래 씬 복원")) SandboxSession.Cancel();
                    return;
                }
                using var guard = new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode);
                EditorGUILayout.LabelField(_skill.Use == SkillUse.Active
                    ? "자동 전투를 멈춘 상태에서 선택한 스킬을 직접 사용합니다."
                    : "선택한 패시브는 전장에 들어갈 때 자동으로 적용됩니다.", EditorStyles.wordWrappedMiniLabel);
                _test.layout = EditorGUILayout.Popup("전투 상황", _test.layout, new[] { "적 1명", "적 3명", "보스 1명", "보스 1명과 일반 적 2명", "부상당한 아군과 적 1명" });
                EditorGUILayout.LabelField("왕국군", EditorStyles.boldLabel);
                _test.job = (JobData)EditorGUILayout.ObjectField("직업 (비우면 자동)", _test.job, typeof(JobData), false);
                _test.count = EditorGUILayout.IntSlider("인원", _test.count, 1, 3);
                _test.attack = Math.Max(1, EditorGUILayout.LongField("1인당 기본 공격력", _test.attack));
                _test.health = Math.Max(1, EditorGUILayout.LongField("1인당 기본 체력", _test.health));
                _test.ally = EditorGUILayout.Vector2Field("첫 왕국군 위치 (발 기준)", _test.ally);
                _test.allyPercent = EditorGUILayout.IntSlider("시작 체력 (%)", _test.allyPercent, 1, 100);
                if (_test.layout == 4)
                    EditorGUILayout.LabelField($"부상당한 아군은 체력이 최대 50%입니다. 현재 설정으로는 {Math.Min(50, _test.allyPercent)}%로 시작합니다.", EditorStyles.wordWrappedMiniLabel);
                EditorGUILayout.LabelField("몬스터", EditorStyles.boldLabel);
                _test.enemyAttack = Math.Max(1, EditorGUILayout.LongField("한 마리당 공격력", _test.enemyAttack));
                _test.enemyHP = Math.Max(1, EditorGUILayout.LongField("한 마리당 체력", _test.enemyHP));
                _test.enemyPercent = EditorGUILayout.IntSlider("시작 체력 (%)", _test.enemyPercent, 1, 100);
                _test.enemy = EditorGUILayout.Vector2Field("첫 몬스터 위치 (발 기준)", _test.enemy);
                if (Dirty) EditorGUILayout.HelpBox("변경사항을 저장하거나 되돌린 뒤 시작하세요. 테스트 중에는 임시 사본을 편집해 바로 시전할 수 있습니다.", MessageType.Info);
                using var start = new EditorGUI.DisabledScope(Dirty || error != null);
                if (GUILayout.Button("별도 전장에서 테스트 시작"))
                {
                    SandboxSession.Start(_test, _original);
                    GUIUtility.ExitGUI();
                }
                return;
            }
            if (GUILayout.Button("테스트 종료 후 원래 씬 복원")) { SandboxSession.Cancel(); GUIUtility.ExitGUI(); }
            if (arena.Players.Count == 0 || arena.Enemies.Count == 0) return;
            string[] players = arena.Players.Select(p => p.name).ToArray();
            string[] enemies = arena.Enemies.Select(m => m.name).ToArray();
            bool monster = _skill is MonsterSkillSO;
            var casters = monster ? enemies : players;
            var targets = monster ? players : enemies;
            _testCaster = Mathf.Clamp(_testCaster, 0, casters.Length - 1);
            _testTarget = Mathf.Clamp(_testTarget, 0, targets.Length - 1);
            if (_skill is MageTowerSkillSO mage)
            {
                _testEnhance = EditorGUILayout.IntSlider("강화 레벨", _testEnhance, 0, Mathf.Max(0, mage.maxEnhanceLevel));
                _testAwakening = EditorGUILayout.IntSlider("각성 단계", _testAwakening, 0, Mathf.Max(0, mage.maxAwakeningLevel));
                _testBloom = _testAwakening >= MageSkillRules.BloomAwakening && EditorGUILayout.Toggle("개화형으로 시전", _testBloom);
                _aim = EditorGUILayout.Vector2Field("스킬을 사용할 지점", _aim);
            }
            else _testCaster = EditorGUILayout.Popup("스킬을 쓸 전투원", _testCaster, casters);
            _testTarget = EditorGUILayout.Popup("처음 선택한 대상", _testTarget, targets);
            if (_skill.Use != SkillUse.Active)
                EditorGUILayout.HelpBox("패시브는 전장에 들어갈 때 적용됩니다. 변경사항을 저장한 뒤 테스트를 다시 시작하세요.", MessageType.Info);
            else
            {
                using var guard = new EditorGUI.DisabledScope(error != null);
                if (GUILayout.Button("편집 중인 스킬 시전"))
                {
                    try { arena.Cast(_skill, _testCaster, _testTarget, _testEnhance, _testAwakening, _testBloom, _aim); }
                    catch (Exception ex) { arena.Note(ex.Message); Debug.LogException(ex); }
                }
            }
            EditorGUILayout.LabelField("전투 기록 · 최신순으로 최대 256건", EditorStyles.boldLabel);
            using var scroll = new EditorGUILayout.ScrollViewScope(_testScroll, GUILayout.Height(180));
            _testScroll = scroll.scrollPosition;
            for (int i = arena.Events.Count - 1; i >= 0; --i)
                EditorGUILayout.LabelField(TestMessage(arena.Events[i]), EditorStyles.wordWrappedMiniLabel);
        }

        // 원본 진단 기록은 유지하고 제작 창에서만 전투 용어를 풀어 쓴다.
        private static string TestMessage(string line) => Regex.Replace(line,
            @"(?<=  )[a-z-]+(?=  )|[A-Za-z]+(?= #\d+/\d+ )|(?<=  )HP(?= \d)|AI(?= 정지)", match => match.Value switch
            {
                "HP" => "체력",
                "AI" => "자동 행동",
                "player-windup" or "monster-windup" => "공격 준비",
                "player-animation-cue" => "공격 동작의 타격 시점",
                "player-fallback" => "예정 시각에 공격",
                "retreat-start" or "monster-retreat-start" => "후퇴 시작",
                "retreat-end" or "monster-retreat-end" => "후퇴 종료",
                "taunt" => "도발",
                "monster-summon" => "토템 소환",
                "monster-tongue-hit" => "혀 공격 명중",
                "monster-tongue-miss" => "혀 공격 빗나감",
                "monster-release" or "player-projectile-release" => "투사체 발사",
                "monster-melee-hit" or "player-melee-hit" => "근접 공격 명중",
                "monster-melee-miss" or "player-melee-miss" => "근접 공격 빗나감",
                "pulse-boss-immune" => "보스는 강제 이동에 면역",
                "pulse-control" => "강제 이동 적용",
                "projectile-hit" or "player-projectile-hit" => "투사체 명중",
                "projectile-miss" => "투사체 빗나감",
                "totem-hit" => "토템 공격 명중",
                "totem-miss" => "토템 공격 빗나감",
                _ => Enum.TryParse<StatusType>(match.Value, out var status) ? Term(status) : match.Value
            });
    }

    [InitializeOnLoad]
    internal static class SandboxSession
    {
        [Serializable]
        internal sealed class Setup
        {
            public JobData job;
            public int layout, count = 2, allyPercent = 100, enemyPercent = 100;
            public long attack = 100, health = 1000, enemyAttack = 60, enemyHP = 10000;
            public Vector2 ally = new(-.4f, -.5f), enemy = new(.36f, -.5f);
            public string selected, jobPath;
            public string[] paths;
            public bool[] loaded;
            public int active;
        }

        private const string Key = "KingdomIdle.SkillSandbox.SceneSetup";
        internal static bool Pending => SessionState.GetString(Key, "") != "";
        private static Setup Read() => JsonUtility.FromJson<Setup>(SessionState.GetString(Key, ""));

        static SandboxSession()
        {
            EditorApplication.playModeStateChanged += Changed;
            EditorApplication.delayCall += RestoreIfStopped;
        }

        internal static bool CanStart(SceneSetup[] scenes) =>
            !Pending && !EditorApplication.isPlayingOrWillChangePlaymode &&
            PrefabStageUtility.GetCurrentPrefabStage() == null && !EditorSceneManager.playModeStartScene &&
            // GetSceneManagerSetup은 아직 경로가 없는 추가 씬을 생략한다.
            scenes.Length > 0 && scenes.Length == SceneManager.sceneCount && scenes.All(s => !string.IsNullOrEmpty(s.path) &&
                AssetDatabase.LoadAssetAtPath<SceneAsset>(s.path) && (!s.isLoaded || !SceneManager.GetSceneByPath(s.path).isDirty));

        internal static void Start(Setup options, SkillSO selected)
        {
            var scenes = EditorSceneManager.GetSceneManagerSetup();
            if (!CanStart(scenes))
            {
                EditorUtility.DisplayDialog("전환 취소", "열린 씬을 모두 저장하고 프리팹 편집과 별도 시작 씬 지정을 종료한 뒤 다시 시도하세요. 현재 작업은 그대로 유지됩니다.", "확인");
                return;
            }
            if (options.job && !JobData.IsAvailable(options.job.jobName))
            {
                EditorUtility.DisplayDialog("전환 취소", "활성 왕국군 직업을 선택하세요.", "확인");
                return;
            }
            options.paths = scenes.Select(s => s.path).ToArray();
            options.loaded = scenes.Select(s => s.isLoaded).ToArray();
            options.active = Array.FindIndex(scenes, s => s.isActive);
            options.selected = AssetDatabase.GetAssetPath(selected);
            options.jobPath = options.job ? AssetDatabase.GetAssetPath(options.job) : "";
            SessionState.SetString(Key, JsonUtility.ToJson(options));
            try
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                EditorApplication.isPlaying = true;
                EditorApplication.delayCall += RestoreIfStopped;
            }
            catch { RestoreIfStopped(); throw; }
        }

        internal static void Cancel()
        {
            if (!Pending) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.isPlaying = false;
            EditorApplication.delayCall += RestoreIfStopped;
        }

        private static void Changed(PlayModeStateChange state)
        {
            if (!Pending) return;
            if (state == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += RestoreIfStopped;
            if (state != PlayModeStateChange.EnteredPlayMode) return;
            try { Populate(Read()); }
            catch (Exception ex) { Debug.LogException(ex); Cancel(); }
        }

        private static void RestoreIfStopped()
        {
            if (!Pending || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isPlaying) return;
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogWarning("현재 씬에 변경사항이 있어 복원을 보류했습니다. 저장 후 제작 창에서 씬 복원을 누르세요.");
                    return;
                }
            var setup = Read();
            var scenes = setup.paths.Select((path, i) => new SceneSetup
                { path = path, isLoaded = setup.loaded[i], isActive = setup.active == i }).ToArray();
            if (scenes.Any(s => !AssetDatabase.LoadAssetAtPath<SceneAsset>(s.path)))
            {
                Debug.LogError("원본 씬 경로가 바뀌었습니다. 원래 위치로 복구한 뒤 씬 복원을 누르세요.");
                return;
            }
            EditorSceneManager.RestoreSceneManagerSetup(scenes);
            SessionState.EraseString(Key);
        }

        internal static JobData AutoJob(SkillSO selected)
        {
            var jobs = AssetDatabase.FindAssets("t:JobData", new[] { "Assets/_Project/Scripts/Player/Job/SO" })
                .Select(id => AssetDatabase.LoadAssetAtPath<JobData>(AssetDatabase.GUIDToAssetPath(id)))
                .Where(j => j && JobData.IsAvailable(j.jobName)).ToArray();
            return jobs.FirstOrDefault(j => j.basicSkill == selected || j.skills.Any(skill => skill == selected)) ??
                jobs.First(j => j.jobName == "Spearman");
        }

        private static void Populate(Setup setup)
        {
            var selected = AssetDatabase.LoadAssetAtPath<SkillSO>(setup.selected);
            if (SkillValidation.ExecutionError(selected) is string error) throw new InvalidOperationException(error);
            var job = string.IsNullOrEmpty(setup.jobPath) ? null : AssetDatabase.LoadAssetAtPath<JobData>(setup.jobPath);
            if (!job) job = AutoJob(selected);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/RoyalGuard/Lancer.prefab");
            var goblin = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Monster/Goblins/Goblin.prefab");
            var king = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Monster/Goblins/GoblinKing.prefab");
            var assigned = selected is MonsterSkillSO ? AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project/Prefabs/Monster" })
                .Select(id => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(id)))
                .FirstOrDefault(go => go && go.TryGetComponent<Monster>(out var m) && m.BasicSkill == selected) : null;
            var arena = SkillSandbox.Open();
            for (int i = 0; i < setup.count; i++)
                arena.AddPlayer(prefab, job, setup.ally + Offset(i), setup.health, setup.attack);
            int total = setup.layout is 1 or 3 ? 3 : 1;
            for (int i = 0; i < total; i++)
            {
                bool boss = i == 0 && setup.layout is 2 or 3;
                var enemy = boss ? king : assigned ? assigned : goblin;
                var type = boss ? eMonsterType.GOBLIN_KING : eMonsterType.GOBLIN;
                if (!boss && assigned && Enum.TryParse<eMonsterType>(selected.name, out var found)) type = found;
                arena.AddEnemy(enemy, type, boss, setup.enemy + Offset(i), setup.enemyHP, setup.enemyAttack);
            }
            arena.Begin(job, selected, setup.layout == 4 ? Math.Min(50, setup.allyPercent) : setup.allyPercent, setup.enemyPercent);
        }

        private static Vector2 Offset(int i) => Vector2.up * (i == 0 ? 0 : i == 1 ? 1.1f : -1.1f);
    }
}
