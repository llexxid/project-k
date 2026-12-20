using System;
using System.IO;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;

namespace KingdomIdle.UGUI.Editor
{
    public static class RealmDeviceBuild
    {
        // Explicit assets keep this development scene independent from CCD and live player data.
        public static void RefreshAndCheck()
        {
            MageSkillAssetPreparation.RefreshBlooms();
            MagePolishPreparation.BakeAuthoredGlyphs();
            BronzeUiPlayAcceptance.RunProgression();
        }

        public static void Run()
        {
            var path = AssetDatabase.GenerateUniqueAssetPath("Assets/UGUI/Scenes/RealmReview.unity");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try
            {
                T Asset<T>(string key) where T : UnityEngine.Object =>
                    AssetDatabase.LoadAssetAtPath<T>(key) ?? throw new FileNotFoundException(key);
                PrefabUtility.InstantiatePrefab(Asset<GameObject>("Assets/UGUI/Prefabs/UGUI_UIRoot.prefab"),scene);
                new GameObject("Touch",typeof(EventSystem),typeof(StandaloneInputModule));
                var camera = new GameObject("Preview camera",typeof(Camera)).GetComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = UguiTheme.RusticPanel;
                var demo = new GameObject("Local review").AddComponent<RealmDeviceReview>();
                demo.jobDatabase = Asset<JobDatabase>("Assets/_Project/Scripts/Player/Job/SO/JobDatabase.asset");
                demo.registry = Asset<MageTowerSkillRegistrySO>("Assets/MageTower/SO/MageTowerSkillList.asset");
                demo.jobs = Array.ConvertAll(new[]{"Spearman","Elite_Knight","Elite_Mage"}, id =>
                    Asset<JobData>($"Assets/_Project/Scripts/Player/Job/SO/{id}.asset"));
                demo.spells = Array.ConvertAll(new[]{"Lightning","ArcaneVolley","Sanctuary"}, id =>
                    Asset<MageTowerSkillSO>($"Assets/MageTower/SO/{id}/MageTowerSkill_{id}.asset"));
                demo.blooms = Array.ConvertAll(new[]{"Sanctuary","FireTornado","Lightning"}, id =>
                    Asset<MageTowerSkillSO>($"Assets/MageTower/SO/{id}/MageTowerSkill_{id}.asset"));
                demo.missile = Asset<GameObject>("Assets/_Project/Prefabs/VFX/RoyalGuard/Mage/MagicMissile.prefab");
                demo.pulse = Asset<GameObject>("Assets/_Project/Prefabs/VFX/RoyalGuard/EliteMage/EnergyPulseVFX.prefab");
                if (!EditorSceneManager.SaveScene(scene,path)) throw new InvalidOperationException("Cannot save review scene");
                TitleLobbyDeviceBuild.BuildRealmReview(path);
            }
            finally
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                if (File.Exists(path)) AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
