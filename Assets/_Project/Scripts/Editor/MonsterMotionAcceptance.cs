using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Scripts.Core.DataStructure;
using KingdomIdle.Combat;
using Scripts.Core;
using Scripts.Monster;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using Object = UnityEngine.Object;

namespace KingdomIdle.EditorTools
{
    public static class MonsterMotionAcceptance
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private sealed class Spec
        {
            public eMonsterType type;
            public float interval;
            public GameObject prefab;
        }
        private sealed class Report
        {
            public readonly List<string> cases = new(), failures = new();
            public void Check(bool ok, string name) { cases.Add(name); if (!ok) failures.Add(name); }
            public Dictionary<string, object> Result() => new()
            { ["passed"] = failures.Count == 0, ["count"] = cases.Count, ["cases"] = cases, ["failures"] = failures };
        }

        public static Dictionary<string, object> Run()
        {
            var report = new Report(); int shortened = 0, unchanged = 0;
            var durationMethod = typeof(Monster).GetMethod("AttackMotionDuration", BindingFlags.NonPublic | BindingFlags.Static);
            var roster = Roster();
            var mimic = roster.Single(s => s.type == eMonsterType.HERESY_MIMIC).prefab.GetComponent<Monster>();
            report.Check(mimic.IsRangedAttack && Get<bool>(mimic, "_retreatAfterAttack"), "Mimic retains ranged attack and retreat");
            foreach (var spec in roster)
            {
                try
                {
                    string name = spec.type.ToString();
                    var monster = spec.prefab.GetComponent<Monster>();
                    var skill = monster.BasicSkill;
                    report.Check(monster.CanUseBasicAttack(skill) &&
                        mimic.CanUseBasicAttack(skill) == (skill.actions[0].delivery == Delivery.Direct),
                        name + " own attack supported, mimic accepts direct hits only");
                    var animator = spec.prefab.GetComponentInChildren<Animator>();
                    var controller = animator.runtimeAnimatorController as AnimatorController;
                    var state = controller.layers[0].stateMachine.states.Single(s => s.state.name == "Attack").state;
                    var clip = (AnimationClip)state.motion;
                    var data = new SerializedObject(monster);
                    float normalized = data.FindProperty("_impactNormalized").floatValue;
                    float oldDuration = Mathf.Clamp(spec.interval * .6f, .55f, 1.05f);
                    float duration = (float)durationMethod.Invoke(null, new object[] { spec.interval, clip.length });
                    if (duration < oldDuration - .001f) shortened++; else unchanged++;
                    report.Check(duration <= oldDuration && duration <= clip.length + .0001f && duration > 0,
                        name + " no stretching or slower cadence");
                    report.Check(Mathf.Abs(duration - Mathf.Min(oldDuration, clip.length)) < .0001f,
                        name + " authored short motion or existing long-motion cap");
                    var cues = clip.events.Where(e => e.functionName == "CombatImpact").ToArray();
                    report.Check(cues.Length == 1 && Mathf.Abs(cues[0].time - clip.length * normalized) <= .011f,
                        name + " event and fallback share the same normalized frame");
                    if (cues.Length == 1)
                        report.Check(Mathf.Abs(cues[0].time / (clip.length / duration) - duration * normalized) <= .011f,
                            name + " actual playback and impact clock agree");
                    report.Check(state.speed == 1 && spec.interval > duration,
                        name + " motion ends before the catalog start interval");
                }
                catch (Exception e) { report.Check(false, spec.type + ": " + e.GetBaseException().Message); }
            }
            report.Check(shortened == 13 && unchanged == 2, "Thirteen short motions restored; mimic and goblin king unchanged");
            report.Check(durationMethod != null && Mathf.Approximately((float)durationMethod.Invoke(null, new object[] { 2.2f, 0f }), 1.05f),
                "Missing or zero-length clip retains the existing safe target duration");
            return report.Result();
        }

        // Isolated PlayMode fixture. No account, manager, network, profile or progression is opened.
        // Actual prefab events and actual projectile Update are exercised with isolated actors.
        public static async Task<Dictionary<string, object>> RunRuntime()
        {
            var report = new Report();
            if (!Application.isPlaying || Time.timeScale <= 0 || CombatMotion.Players.Count != 0 || CombatMotion.Monsters.Count != 0)
            {
                report.Check(false, "RunRuntime requires an empty PlayMode scene without live combat actors");
                return report.Result();
            }
            var priorDiagnostics = CombatDiagnostics.Events.ToArray();
            GameObject root = null;
            try
            {
                root = new GameObject("MonsterMotionAcceptance");
                var targetObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                    "Assets/_Project/Prefabs/RoyalGuard/Lancer.prefab"), root.transform);
                var target = targetObject.GetComponent<Player>();
                foreach (var behaviour in targetObject.GetComponents<MonoBehaviour>())
                    if (behaviour != target) behaviour.enabled = false; // Prevent ChangeJob.Start from accessing saved jobs.
                target.playerOrder.InterruptBT();
                target.transform.position += new Vector3(.7f, 0, 0) - target.VfxFootPosition;
                var roster = Roster();
                foreach (string poolType in new[] { "GOBLIN", "HERESY_MIMIC", "GOBLIN_KING" })
                {
                    var host = new GameObject(poolType + " pool");
                    host.transform.SetParent(root.transform);
                    try { await CheckPool(host.transform, target, roster.Single(s => s.type.ToString() == poolType), report); }
                    catch (Exception e) { report.Check(false, poolType + " pool: " + e.GetBaseException().Message); }
                    finally { if (host != null) Object.DestroyImmediate(host); }
                }
                foreach (string name in new[] { "GOBLIN", "HERESY_MIMIC", "GOBLIN_BOMBER", "ORC_HUNTER" })
                {
                    GameObject actor = null, shotTemplate = null;
                    MonsterSkillSO isolated = null;
                    try
                    {
                        var spec = roster.Single(s => s.type.ToString() == name);
                        actor = Object.Instantiate(spec.prefab, root.transform);
                        var monster = actor.GetComponent<Monster>();
                        if (monster.BasicSkill != null)
                        {
                            isolated = Object.Instantiate(monster.BasicSkill);
                            Set(monster, "_basicSkill", isolated);
                        }
                        int life = Life(monster);
                        monster.OnAlloc();
                        long placed = CombatMotion.NowUs;
                        monster.Init(spec.type, new Monster.MonsterStat(1000, 0, 1, 1, spec.interval), 0);
                        actor.transform.position -= monster.FootPosition;
                        monster.AcquireTarget();
                        target.Combatant.Tick(CombatMotion.NowUs);
                        target.Combatant.Effects.Apply(CombatCoreAcceptance.Shield(10000, 3600000000L),
                            new EffectContext(target.PlayerIndex, target.LifeGeneration));
                        report.Check(Life(monster) == life + 1 && monster.Combatant.Health.CurrentHP == 1000 &&
                            monster.CanReachTarget() && !monster.TryBeginAttack(), name + " one direct placement and no instant attack");
                        await WaitForAttack(monster, placed + 250000);
                        long beganUs = CombatMotion.NowUs;
                        float began = Time.time;
                        report.Check(monster.TryBeginAttack(), name + " real attack begins");
                        float duration = Get<float>(monster, "_attackEnds") - began;
                        float impact = Get<float>(monster, "_impactAt") - began;
                        float normalized = Get<float>(monster, "_impactNormalized");
                        float clipLength = monster.GetAnimationLength(eMonsterAction.Attack);
                        report.Check(Mathf.Abs(duration - Mathf.Min(clipLength, Mathf.Clamp(spec.interval * .6f, .55f, 1.05f))) < .001f &&
                            Mathf.Abs(impact - duration * normalized) < .001f, name + " runtime lock and impact share duration");
                        report.Check(Mathf.Abs(monster.Animator.speed * duration - clipLength) < .001f &&
                            Mathf.Abs(monster.Combatant.Stats.Final.AttackInterval - spec.interval) < .001f && monster.Combatant.Stats.Final.Attack == 1,
                            name + " playback speed, catalog interval and damage preserved");

                        var sourceProjectile = isolated == null ? Get<GameObject>(monster, "_projectilePrefab") :
                            isolated.actions[0].delivery == Delivery.Projectile ? isolated.actions[0].prefab : null;
                        if (sourceProjectile != null)
                        {
                            shotTemplate = Object.Instantiate(sourceProjectile, root.transform);
                            shotTemplate.name = sourceProjectile.name; shotTemplate.SetActive(false);
                            if (isolated != null) isolated.actions[0].prefab = shotTemplate;
                            else Set(monster, "_projectilePrefab", shotTemplate);
                        }
                        long before = target.Combatant.Health.ShieldHP;
                        var initial = monster.Combatant.Stats.Input;
                        var boosted = initial;
                        boosted.Attack = 7;
                        monster.Combatant.SetInput(boosted);
                        report.Check(monster.Combatant.Stats.Final.Attack == 7,
                            name + " change power after windup, expect original damage at impact");
                        monster.Animator.Update(0);
                        monster.Animator.Update(impact + .002f);
                        report.Check(!Get<bool>(monster, "_pendingImpact"), name + " authored AnimationEvent resolves pending impact");
                        if (shotTemplate == null)
                        {
                            report.Check(target.Combatant.Health.ShieldHP == before - 1, name + " melee or tongue event deals exactly one damage");
                            Set(monster, "_impactAt", Time.time - .041f); Tick(monster);
                            monster.ResolveAttackImpact();
                            report.Check(target.Combatant.Health.ShieldHP == before - 1, name + " late fallback and duplicate event cannot double-hit");
                        }
                        else
                        {
                            report.Check(target.Combatant.Health.ShieldHP == before, name + " throw event launches without instant damage");
                            var shot = OwnedShots(shotTemplate).Single();
                            float flight = Get<float>(shot, "_duration");
                            float minimum = name == "GOBLIN_BOMBER" ? .45f : .12f;
                            float speed = isolated != null ? isolated.actions[0].speed : Get<float>(monster, "_projectileSpeed");
                            float distance = Vector3.Distance(Get<Vector3>(shot, "_start"), Get<Vector3>(shot, "_destination"));
                            report.Check(Mathf.Abs(flight - Mathf.Max(minimum, distance / Mathf.Max(1, speed))) < .001f,
                                name + " existing speed and minimum flight time preserved");
                            Set(shot, "_elapsed", -Time.deltaTime); Tick(shot);
                            report.Check(target.Combatant.Health.ShieldHP == before && Get<bool>(shot, "_flying"), name + " zero elapsed flight cannot hit");
                            Set(shot, "_elapsed", flight); Tick(shot);
                            report.Check(target.Combatant.Health.ShieldHP == before - 1 && !Get<bool>(shot, "_flying"), name + " landing deals one damage");
                            Tick(shot); monster.ResolveAttackImpact();
                            report.Check(target.Combatant.Health.ShieldHP == before - 1, name + " completed flight and duplicate event cannot double-hit");
                        }

                        monster.Combatant.SetInput(initial);
                        monster.InterruptBehaviourTree();
                        monster.RestartBehaviourTree();
                        report.Check(!monster.TryBeginAttack(), name + " completed motion cannot bypass start interval");
                        await WaitForAttack(monster, beganUs + CombatMotion.DurationUs(spec.interval));
                        if (isolated != null && shotTemplate == null) isolated.actions[0].effects[0].value = 200;
                        report.Check(monster.TryBeginAttack(), name + " catalog interval permits the next attack");
                        if (shotTemplate == null)
                        {
                            before = target.Combatant.Health.ShieldHP;
                            Set(monster, "_impactAt", Time.time - .041f); Tick(monster);
                            long expected = isolated != null ? 2 : 1;
                            report.Check(target.Combatant.Health.ShieldHP == before - expected, name + " absent event uses the current damage coefficient exactly once");
                            monster.GetComponentInChildren<MonsterAttackCue>().CombatImpact(); Tick(monster);
                            report.Check(target.Combatant.Health.ShieldHP == before - expected, name + " event after fallback cannot double-hit");
                        }
                        before = target.Combatant.Health.ShieldHP;
                        actor.SetActive(false); monster.ResolveAttackImpact();
                        report.Check(target.Combatant.Health.ShieldHP == before && !Get<bool>(monster, "_pendingImpact"), name + " pool disable cancels pending damage");
                    }
                    catch (Exception e) { report.Check(false, name + ": " + e.GetBaseException().Message); }
                    finally
                    {
                        if (shotTemplate != null)
                        {
                            foreach (var shot in OwnedShots(shotTemplate)) Object.DestroyImmediate(shot.gameObject);
                            var pools = (Dictionary<GameObject, Stack<MonsterProjectile>>)typeof(MonsterProjectile)
                                .GetField("Pools", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
                            pools.Remove(shotTemplate);
                            Object.DestroyImmediate(shotTemplate);
                        }
                        if (actor != null) Object.DestroyImmediate(actor);
                        if (isolated != null) Object.DestroyImmediate(isolated);
                    }
                }
            }
            catch (Exception e) { report.Check(false, "Fixture: " + e.GetBaseException().Message); }
            finally
            {
                if (root != null) Object.DestroyImmediate(root);
                CombatDiagnostics.Events.Clear(); CombatDiagnostics.Events.AddRange(priorDiagnostics);
            }
            return report.Result();
        }

        private static int Life(Monster monster) =>
            (int)typeof(Combatant).GetProperty("Life", Private).GetValue(monster.Combatant);

        private static async Task WaitForAttack(Monster monster, long deadline)
        {
            // Let Play Mode advance the scaled combat clock without the AI consuming the test attack.
            monster.InterruptBehaviourTree();
            double timeout = Time.realtimeSinceStartupAsDouble + 20;
            while (CombatMotion.NowUs < deadline)
            {
                if (!Application.isPlaying || !monster || Time.realtimeSinceStartupAsDouble >= timeout)
                    throw new TimeoutException("Combat clock did not reach attack deadline");
                await Task.Yield();
            }
            monster.RestartBehaviourTree();
            // The idle actor can be displaced by separation or viewport clamping during the wait.
            monster.transform.position -= monster.FootPosition;
        }

        private static async Task CheckPool(Transform host, Player target, Spec spec, Report report)
        {
            string name = spec.type.ToString();
            var pool = new ObjectPool<Monster>();
            pool.Init(1, host, spec.prefab.GetComponent<Monster>());
            var monster = host.GetComponentInChildren<Monster>(true);
            var ready = (Func<long, bool>)typeof(Monster).GetMethod("AttackReady", Private)
                .CreateDelegate(typeof(Func<long, bool>), monster);
            report.Check(!ready(CombatMotion.NowUs + 10000000), name + " prewarm has no first deadline");
            foreach (float interval in new[] { 2.5f, .7f })
            {
                int before = Life(monster);
                int updates = 0;
                long firstHp = 0;
                void OnHp(float ratio)
                {
                    if (++updates == 1 && ratio == 1) firstHp = monster.Combatant.Health.CurrentHP;
                }
                monster.OnHpChanged += OnHp;
                var allocated = pool.Alloc(Vector3.zero, Quaternion.identity);
                report.Check(allocated == monster && before == Life(monster) && !ready(CombatMotion.NowUs + 10000000), name + " alloc preserves life");
                int maximum = interval > 1 ? 1200 : 900;
                long placed = CombatMotion.NowUs;
                monster.Init(spec.type, new Monster.MonsterStat(maximum, 0, 1, 1, interval), 0);
                monster.OnHpChanged -= OnHp;
                report.Check(Life(monster) == before + 1 && updates == 1 && firstHp == maximum &&
                    monster.Combatant.Stats.Final.AttackInterval == interval, name + " one life and final HP");
                monster.transform.position -= monster.FootPosition;
                monster.AcquireTarget(target);
                report.Check(monster.CanReachTarget() && !monster.TryBeginAttack() &&
                    !ready(placed + 249000) && ready(placed + 250000), name + " initial attack boundary");
                var input = monster.Combatant.Stats.Input;
                input.AttackInterval = interval > 1 ? .7f : 2.5f;
                monster.Combatant.SetInput(input);
                report.Check(monster.Combatant.Stats.Final.AttackInterval == input.AttackInterval &&
                    !ready(placed + 249000) && ready(placed + 250000), name + " first interval unaffected by speed");
                if (interval > 1)
                {
                    float scale = Time.timeScale;
                    try
                    {
                        Time.timeScale = 0;
                        await Task.Yield();
                        await Task.Yield();
                        report.Check(CombatMotion.NowUs == placed && !monster.TryBeginAttack(), name + " paused first attack");
                    }
                    finally { Time.timeScale = scale; }
                }
                await WaitForAttack(monster, placed + 250000);
                report.Check(monster.TryTaunt(target, CombatCoreAcceptance.Taunt) && monster.CanReachTarget() && !ready(placed + 249000) &&
                    ready(placed + 250000), name + " taunt and speed retain first deadline");
                long began = CombatMotion.NowUs;
                long next = began + CombatMotion.DurationUs(input.AttackInterval);
                report.Check(monster.TryBeginAttack(), name + " resumed first attack");
                input.AttackInterval = interval;
                monster.Combatant.SetInput(input);
                report.Check(monster.Combatant.Stats.Final.AttackInterval == interval &&
                    !ready(next - 1) && ready(next), name + " speed change preserves the scheduled attack");
                pool.Release(monster);
                report.Check(Life(monster) == before + 1 && !monster.gameObject.activeSelf && !ready(next) &&
                    !Get<bool>(monster, "_pendingImpact"), name + " release leaves no windup");
            }
        }

        private static List<Spec> Roster()
        {
            var database = new SerializedObject(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/_Project/Resources/StageDatabaseSO.asset"));
            var stages = database.FindProperty("_stages"); var intervals = new Dictionary<long, float>();
            for (int s = 0; s < stages.arraySize; s++)
            {
                var stage = stages.GetArrayElementAtIndex(s);
                if (!stage.FindPropertyRelative("_enabled").boolValue) continue;
                var entries = stage.FindPropertyRelative("_monsterEntries");
                for (int e = 0; e < entries.arraySize; e++)
                {
                    var entry = entries.GetArrayElementAtIndex(e);
                    intervals[entry.FindPropertyRelative("_monsterTypeValue").longValue] =
                        entry.FindPropertyRelative("_combat").FindPropertyRelative("_attackIntervalSec").floatValue;
                }
            }
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            if (settings == null) throw new InvalidOperationException("Addressables settings missing.");
            var entriesInBuild = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entriesInBuild, false, group => group.GetSchema<BundledAssetGroupSchema>()?.IncludeInBuild == true);
            var required = intervals.Keys.ToDictionary(id => ((eMonsterType)id).ToString(), StringComparer.Ordinal);
            var prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var entry in entriesInBuild)
            {
                if (!entry.parentGroup.GetSchema<BundledAssetGroupSchema>().IncludeAddressInCatalog ||
                    !required.ContainsKey(entry.address)) continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.AssetPath);
                if (entry.MainAssetType != typeof(GameObject) || prefab == null ||
                    !PrefabUtility.IsPartOfPrefabAsset(prefab) || !prefab.TryGetComponent<Monster>(out _))
                    throw new InvalidOperationException($"Invalid monster prefab {entry.address}: {entry.AssetPath}");
                if (!prefabs.TryAdd(entry.address, prefab))
                    throw new InvalidOperationException($"Duplicate monster address: {entry.address}");
            }
            var result = new List<Spec>();
            foreach (var pair in required)
            {
                if (!prefabs.TryGetValue(pair.Key, out var prefab))
                    throw new InvalidOperationException($"Missing monster address: {pair.Key}");
                result.Add(new Spec { type = (eMonsterType)pair.Value, interval = intervals[pair.Value], prefab = prefab });
            }
            return result;
        }

        private static T Get<T>(object owner, string name) => (T)owner.GetType().GetField(name, Private).GetValue(owner);
        private static void Set(object owner, string name, object value) => owner.GetType().GetField(name, Private).SetValue(owner, value);
        private static void Tick(object owner) => owner.GetType().GetMethod(owner is Monster ? "TickCombat" : "Update", Private).Invoke(owner, null);
        private static MonsterProjectile[] OwnedShots(GameObject template) => Object.FindObjectsByType<MonsterProjectile>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).Where(s => Get<GameObject>(s, "_prefab") == template).ToArray();
    }
}
