using UnityEngine;
using UnityEngine.SceneManagement;
using Scripts.Core;
using KingdomIdle.UI;

namespace KingdomIdle.UGUI
{
    /// <summary>LoadManager 씬 전환 이벤트 → UIManager 화면 교체 (UITKSceneRoutingBridge 이식).</summary>
    public sealed class SceneRoutingBridge : MonoBehaviour
    {
        [Header("Options")]
        [SerializeField] private bool clearStacksOnSceneChanged = true;
        [SerializeField] private bool ignoreBootstrap = true;

        [Header("Scene Name Mapping (must match GameManager)")]
        [SerializeField] private string bootstrapSceneName = "bootstrap";
        [SerializeField] private string titleSceneName = "title";
        [SerializeField] private string mainSceneName = "main";
        [SerializeField] private string dungeonSceneName = "dungeon";

        private LoadManager _lm;

        private void Start()
        {
            _lm = LoadManager.Instance;
            if (_lm == null || UIManager.Instance == null)
            {
                Debug.LogError("[SceneRoutingBridge] Missing LoadManager/UIManager.");
                enabled = false;
                return;
            }

            _lm.SceneLoadFinished += OnSceneLoadFinished;
            SceneManager.sceneLoaded += OnSceneLoaded;

            // 현재 활성 씬 기준으로 1회 라우팅
            RouteFromActiveScene();
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (_lm != null)
                _lm.SceneLoadFinished -= OnSceneLoadFinished;
        }

        private void OnSceneLoadFinished(eSceneType type)
        {
            if ((type == eSceneType.main || type == eSceneType.dungeon) && !GameDataReady)
            {
                UIManager.Instance.ReplaceScreen(UIScreenId.Title, clearStacks: true);
                return;
            }
            if (ignoreBootstrap && type == eSceneType.bootstrap)
                return;

            switch (type)
            {
                case eSceneType.title:
                    UIManager.Instance.ReplaceScreen(UIScreenId.Title, clearStacks: clearStacksOnSceneChanged);
                    break;
                case eSceneType.main:
                    UIManager.Instance.ReplaceScreen(UIScreenId.Main, clearStacks: clearStacksOnSceneChanged);
                    break;
                case eSceneType.dungeon:
                    UIManager.Instance.ReplaceScreen(UIScreenId.Dungeon, clearStacks: clearStacksOnSceneChanged);
                    break;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single && !_lm.IsSceneLoading) RouteFromActiveScene();
        }

        private void RouteFromActiveScene()
        {
            string active = SceneManager.GetActiveScene().name;
            if (ignoreBootstrap && active == bootstrapSceneName) return;
            if (active == titleSceneName) _lm.RouteActiveScene(eSceneType.title);
            else if (active == mainSceneName) _lm.RouteActiveScene(eSceneType.main);
            else if (active == dungeonSceneName) _lm.RouteActiveScene(eSceneType.dungeon);
        }

        private static bool GameDataReady => Scripts.Core.Manager.NetworkManager.Instance != null &&
            Scripts.Core.Manager.NetworkManager.Instance.IsGameDataReady;
    }
}
