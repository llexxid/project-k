using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Scripts.Core;
using Scripts.Core.SO;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>Scene-owned background. Holds one selected preset; releases its assets on scene exit.</summary>
public sealed class StageBackgroundController : MonoBehaviour
{
    [SerializeField] private GameObject[] _legacyBackgrounds = Array.Empty<GameObject>();
    private readonly Dictionary<string, string> _previous = new(StringComparer.Ordinal);
    private GameObject _instance;
    private AsyncOperationHandle<GameObject> _handle;
    private int _request;
    public string CurrentPresetId { get; private set; }
    public string CurrentPoolId { get; private set; }

    public async UniTask<bool> ApplyAsync(StageDefinition definition, StageDatabaseSO database, Func<bool> isCurrentWave = null)
    {
        using var pending = Prepare(definition, database, restorePrevious: isCurrentWave != null);
        await pending.Handle.Task;
        return (isCurrentWave == null || isCurrentWave()) && pending.Apply();
    }

    internal PendingBackground Prepare(StageDefinition definition, StageDatabaseSO database, bool restorePrevious = false)
    {
        int request = ++_request;
        string pool = definition.Encounter.EnvironmentPoolId;
        var choices = new List<StageEnvironmentPreset>();
        foreach (var item in database.EnvironmentPresets) if (item.PoolId == pool && item.Weight > 0) choices.Add(item);
        if (choices.Count == 0) throw new InvalidOperationException("Empty stage environment pool: " + pool);
        string preset = definition.Encounter.FixedPresetId;
        // 특수 지형을 벗어나면 이 장에서 사용하던 일반 배경을 복원한다.
        if (restorePrevious && string.IsNullOrEmpty(preset)) _previous.TryGetValue(pool, out preset);
        var selected = ChoosePreset(pool, choices, preset);
        return new PendingBackground(this, request, pool, selected.PresetId);
    }

    internal sealed class PendingBackground : IDisposable
    {
        private readonly StageBackgroundController _owner;
        private readonly int _request;
        private readonly string _pool, _preset;
        internal AsyncOperationHandle<GameObject> Handle { get; private set; }

        internal PendingBackground(StageBackgroundController owner, int request, string pool, string preset)
        {
            _owner = owner;
            _request = request;
            _pool = pool;
            _preset = preset;
            Handle = Addressables.LoadAssetAsync<GameObject>(preset);
        }

        internal bool IsCurrent => _owner != null && _owner.isActiveAndEnabled && _owner._request == _request && Handle.IsValid();

        internal bool IsReady
        {
            get
            {
                if (!Handle.IsDone) return false;
                if (Handle.Status != AsyncOperationStatus.Succeeded || Handle.Result == null)
                    throw new InvalidOperationException("Stage environment load failed: " + _preset, Handle.OperationException);
                return true;
            }
        }

        internal bool Apply()
        {
            if (!IsCurrent || !IsReady) return false;
            var next = Instantiate(Handle.Result, _owner.transform, false);
            next.name = _preset;
            var previous = _owner._instance;
            var oldHandle = _owner._handle;
            _owner._instance = next;
            _owner._handle = Handle;
            Handle = default;
            if (previous != null) { previous.SetActive(false); Destroy(previous); }
            if (oldHandle.IsValid()) Addressables.Release(oldHandle);
            foreach (var background in _owner._legacyBackgrounds) if (background != null) background.SetActive(false);
            _owner._previous[_pool] = _preset;
            _owner.CurrentPoolId = _pool;
            _owner.CurrentPresetId = _preset;
            return true;
        }

        public void Dispose()
        {
            if (Handle.IsValid()) Addressables.Release(Handle);
            Handle = default;
        }
    }

    private StageEnvironmentPreset ChoosePreset(string pool, List<StageEnvironmentPreset> choices, string fixedId)
    {
        if (!string.IsNullOrEmpty(fixedId))
            foreach (var choice in choices)
                if (choice.PresetId == fixedId) return choice;
        _previous.TryGetValue(pool, out var previous);
        if (choices.Count > 1) choices.RemoveAll(x => x.PresetId == previous);
        int total = 0; foreach (var item in choices) total = checked(total + item.Weight);
        int ticket = UnityEngine.Random.Range(0, total); var selected = choices[0];
        foreach (var item in choices) { selected = item; ticket -= item.Weight; if (ticket < 0) break; }
        return selected;
    }
    private void OnDestroy()
    {
        _request++;
        if (_instance != null) Destroy(_instance);
        if (_handle.IsValid()) Addressables.Release(_handle);
    }
}
