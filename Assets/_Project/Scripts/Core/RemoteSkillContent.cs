using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.DataBuilders;
#endif

namespace Scripts.Core
{
    // 타이틀이 준비하고 전직과 전투가 공유한다. 스테이지를 나가도 플레이어와 장착 목록은 살아 있다.
    internal static class RemoteSkillContent
    {
        internal const string JobsKey = "JobDatabase", MageKey = "MageTowerSkillList",
            RulesKey = "StatusEffectRules", PlayerKey = "Lancer";
        private static readonly List<AsyncOperationHandle> Handles = new(4);
        private static string _hash;
        private static MageTowerSkillRegistrySO _registry;
        private static JobDatabase _jobs;
        private static GameObject _player;
        private static StatusEffectRuleSO _rules;

#if UNITY_EDITOR
        // 타이틀을 거치지 않는 격리 전투도 같은 제작 에셋을 읽는다.
        private static T Local<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path);
        internal static JobDatabase Jobs => _jobs != null ? _jobs :
            Local<JobDatabase>("Assets/_Project/Scripts/Player/Job/SO/JobDatabase.asset");
        internal static GameObject PlayerPrefab => _player != null ? _player :
            Local<GameObject>("Assets/_Project/Prefabs/RoyalGuard/Lancer.prefab");
        internal static StatusEffectRuleSO StatusRules => _rules != null ? _rules :
            Local<StatusEffectRuleSO>("Assets/_Project/ScriptableObjects/Skills/StatusEffectRules.asset");
        internal static MageTowerSkillRegistrySO EditorRegistry =>
            Local<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");

        internal static void PrepareEditor()
        {
            if (AddressableAssetSettingsDefaultObject.Settings.ActivePlayModeDataBuilder is not BuildScriptFastMode)
                throw new InvalidOperationException("Addressables에서 Use Asset Database를 선택한 뒤 다시 실행하세요.");
            Reset();
            // 시험 스킬은 플레이 세션의 사본에만 추가한다. 서버 추출과 번들 빌드는 원본을 사용한다.
            _registry = UnityEngine.Object.Instantiate(EditorRegistry);
            foreach (string guid in AssetDatabase.FindAssets("t:MageTowerSkillSO l:SkillTestOnly", new[] { "Assets/MageTower/Editor" }))
                _registry.skills.Add(Local<MageTowerSkillSO>(AssetDatabase.GUIDToAssetPath(guid)));
            Register(Jobs, _registry, StatusRules, PlayerPrefab);
        }
#else
        internal static JobDatabase Jobs => _jobs;
        internal static GameObject PlayerPrefab => _player;
        internal static StatusEffectRuleSO StatusRules => _rules;
#endif

        internal static bool Ready
        {
            get
            {
                if (_jobs == null || _player == null || _rules == null || _registry == null ||
                    _registry.skills == null || MageSkillRules.SkillCount == 0 ||
                    MageSkillRules.SkillCount != _registry.skills.Count) return false;
                foreach (var skill in _registry.skills)
                    if (skill == null || MageSkillRules.Find(skill.id) != skill) return false;
                return true;
            }
        }

        // RemoteContentStartup의 준비 잠금 안에서만 호출한다.
        internal static async UniTask PrepareAsync(string hash, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (_hash == hash && Ready) return;
            Reset();
            try
            {
                var jobs = await Load<JobDatabase>(JobsKey, token);
                var registry = await Load<MageTowerSkillRegistrySO>(MageKey, token);
                var rules = await Load<StatusEffectRuleSO>(RulesKey, token);
                var player = await Load<GameObject>(PlayerKey, token);
                Register(jobs, registry, rules, player);
                _hash = hash;
            }
            catch (OperationCanceledException) { Reset(); throw; }
            catch (Exception ex)
            {
                Reset();
                throw new RemoteContentStartupException(true, ex);
            }
        }

        private static async UniTask<T> Load<T>(string key, CancellationToken token) where T : UnityEngine.Object
        {
            var handle = Addressables.LoadAssetAsync<T>(key);
            Handles.Add(handle);
            await handle.Task;
            token.ThrowIfCancellationRequested();
            if (handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null)
                throw new InvalidOperationException(key, handle.OperationException);
            return handle.Result;
        }

        private static void Register(JobDatabase jobs, MageTowerSkillRegistrySO registry,
            StatusEffectRuleSO rules, GameObject player)
        {
            if (jobs == null || jobs.jobs == null || registry == null || rules == null ||
                player == null || !player.TryGetComponent<Player>(out _) || !player.TryGetComponent<ChangeJob>(out _))
                throw new InvalidOperationException("왕국군·마탑·상태 자료를 확인하세요.");

            rules.Validate();
            var names = new HashSet<string>();
            var skills = new Dictionary<int, SkillSO>();
            void Check(SkillSO skill)
            {
                if (skill == null) throw new InvalidOperationException("배정 스킬 누락");
                if (skills.TryGetValue(skill.SkillId, out var other) && other != skill)
                    throw new InvalidOperationException($"스킬 번호 중복 {skill.SkillId}");
                string error = SkillValidation.RegistrationError(skill);
                if (error != null) throw new InvalidOperationException($"{skill.name} {error}");
                skills[skill.SkillId] = skill;
            }
            foreach (var job in jobs.jobs)
            {
                if (job == null || string.IsNullOrEmpty(job.jobName) || !names.Add(job.jobName))
                    throw new InvalidOperationException("직업 누락 또는 중복");
                if (!JobData.IsAvailable(job.jobName)) continue;
                Check(job.basicSkill);
                if (job.basicSkill.Use != SkillUse.Active || job.skills == null)
                    throw new InvalidOperationException(job.jobName);
                foreach (var skill in job.skills) Check(skill);
            }
            foreach (string name in new[] { "Spearman", "Knight", "Elite_Knight", "Mage", "Elite_Mage" })
                if (!names.Contains(name)) throw new InvalidOperationException(name);
            if (registry.skills == null) throw new InvalidOperationException(MageKey);
            foreach (var skill in registry.skills) Check(skill);

            MageSkillRules.Bind(registry.skills);
            _jobs = jobs;
            _registry = registry;
            _rules = rules;
            _player = player;
            Application.quitting += Reset;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            Application.quitting -= Reset;
            _hash = null;
#if UNITY_EDITOR
            if (_registry != null && !EditorUtility.IsPersistent(_registry)) UnityEngine.Object.Destroy(_registry);
#endif
            _registry = null;
            _jobs = null;
            _rules = null;
            _player = null;
            MageSkillRules.Clear();
            for (int i = Handles.Count - 1; i >= 0; --i)
                if (Handles[i].IsValid()) Addressables.Release(Handles[i]);
            Handles.Clear();
        }
    }
}
