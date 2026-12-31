using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Scripts.Core.Utils;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    public sealed class LoadingController
    {
        private readonly Action _refresh;
        private readonly LoadingOverlayView _full;
        private readonly GameplayLoadingOverlayView _operation;
        private readonly LoadingErrorPopupView _error;
        private readonly Transform _layer;
        private bool _offlineReward;
        private GameplayLoading.Scope _errorAccount;
        public Transition Current { get; private set; }
        internal bool BlocksInput => Current != null || _error.gameObject.activeSelf;
        internal bool Visible => BlocksInput || _operation.IsShowingIndicator;

        // 길게 누르기 등 GameplayLoading을 직접 확인하는 입력도 차단하되 원형 표시는 요청하지 않는다.
        private static GameplayLoading.Scope BlockInput(string operation)
        {
            var scope = GameplayLoading.Begin(operation, blockInput: true);
            scope.Pause();
            return scope;
        }

        internal LoadingController(UIViewCatalog catalog, Transform layer, Action refresh)
        {
            _layer = layer;
            _refresh = refresh;
            T Build<T>(GameObject prefab) where T : Component
            {
                var go = UnityEngine.Object.Instantiate(prefab, layer, false);
                UIManager.ForceFullStretch(go);
                go.SetActive(false);
                return go.GetComponent<T>();
            }
            _operation = Build<GameplayLoadingOverlayView>(catalog.overlayGameplayLoading);
            _full = Build<LoadingOverlayView>(catalog.overlayLoading);
            _error = Build<LoadingErrorPopupView>(catalog.popupLoadingError);
        }

        public Transition BeginTransition(bool immediate = false, bool trackAccount = true)
        {
            var previous = Current;
            var owner = new Transition(this, trackAccount);
            Current = owner;
            previous?.Stop();
            if (Current != owner) return owner;
            ClearError();
            _full.group.alpha = immediate ? 1 : _full.gameObject.activeSelf ? _full.group.alpha : 0;
            _full.ShowContent(immediate);
            _full.gameObject.SetActive(true);
            _refresh();
            return owner;
        }

        internal void Dispose()
        {
            var previous = Current;
            Current = null;
            previous?.Stop();
            _errorAccount?.Dispose();
        }

        public void Cancel() => Finish(cancelled: true);

        private void Finish(bool cancelled)
        {
            var previous = Current;
            Current = null;
            ClearError();
            _full.gameObject.SetActive(false);
            previous?.Stop(cancelled);
            _refresh();
        }

        private void ClearError()
        {
            _errorAccount?.Dispose();
            _errorAccount = null;
            _error.gameObject.SetActive(false);
        }

        public void ShowError(string message, Action retry = null, string retryLabel = "다시 시도")
        {
            var owner = Current;
            if (owner != null)
            {
                if (!owner.IsCurrent) return;
                _full.group.alpha = 1;
                _full.ShowContent(false);
            }
            else _errorAccount ??= BlockInput("loading-error");
            void Retry()
            {
                if (owner != null && !owner.IsCurrent || _errorAccount?.IsCurrent == false) return;
                ClearError();
                if (owner != null) _full.ShowContent(true);
                try { retry(); }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                    if (Current == owner && !_error.gameObject.activeSelf) ShowError(message, retry, retryLabel);
                }
                _refresh();
            }
            _error.Show(message, retry != null ? Retry : null, retryLabel);
            _refresh();
        }

        public async UniTask RunTransitionAsync(Func<CancellationToken, UniTask> prepareAndApply, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var owner = BeginTransition();
            using var stop = token.Register(owner.Cancel, useSynchronizationContext: true);
            try
            {
                await owner.CoverAsync();
                await prepareAndApply(owner.Token).AttachExternalCancellation(owner.Token);
                await UniTask.SwitchToMainThread();
                token.ThrowIfCancellationRequested();
                await owner.RevealAsync();
            }
            catch (OperationCanceledException)
            {
                await UniTask.SwitchToMainThread();
                owner.Cancel();
                throw;
            }
            catch
            {
                await UniTask.SwitchToMainThread();
                owner.ShowError("화면을 준비하지 못했습니다.");
                throw;
            }
        }

        internal bool Owns(Transform child) => child == _operation.transform || child == _full.transform || child == _error.transform;
        internal bool IsErrorControl(Transform child) => _error.gameObject.activeSelf && child.IsChildOf(_error.transform);
        internal void SetOfflineRewardLoading(bool visible) { _offlineReward = visible; _refresh(); }

        internal void Refresh(GameObject result)
        {
            if (Current?.IsCurrent == false || _errorAccount?.IsCurrent == false) Cancel();
            bool operation = !BlocksInput && result == null &&
                ((_offlineReward && KingdomIdle.OfflineRewards.OfflineRewardManager.AdBonusBusy) ||
                 GameplayLoading.IsVisible);
            bool block = !BlocksInput && (operation || GameplayLoading.IsInputBlocked);
            _operation.SetPresentation(operation);
            if (_operation.gameObject.activeSelf != block) _operation.gameObject.SetActive(block);
            RestoreOrder(result);
        }

        internal void RestoreOrder(GameObject result)
        {
            if (!BlocksInput && result == null && !_operation.gameObject.activeSelf) return;
            int index = _layer.childCount;
            void Place(Transform item)
            {
                index--;
                if (item.GetSiblingIndex() != index) item.SetSiblingIndex(index);
            }
            var gate = _layer.Find(nameof(ClientAccessGate));
            if (gate != null && gate.gameObject.activeSelf) Place(gate);
            if (_error.gameObject.activeSelf) Place(_error.transform);
            if (Current != null) Place(_full.transform);
            if (result != null) Place(result.transform);
            if (_operation.gameObject.activeSelf) Place(_operation.transform);
        }

        public sealed class Transition
        {
            private readonly LoadingController _loading;
            private readonly GameplayLoading.Scope _account;
            private readonly bool _trackAccount;
            private readonly CancellationTokenSource _stop = new();
            internal CancellationToken Token { get; }
            internal event Action Revealed;
            public bool IsCurrent => _loading.Current == this && (!_trackAccount || _account.IsCurrent);

            internal Transition(LoadingController loading, bool trackAccount)
            {
                _loading = loading;
                Token = _stop.Token;
                _trackAccount = trackAccount;
                _account = BlockInput("transition");
            }

            public void Cancel() { if (_loading.Current == this) _loading.Cancel(); }
            internal void Stop(bool cancelled = true)
            {
                _account.Dispose();
                try { if (cancelled) _stop.Cancel(); }
                catch (AggregateException error) { Debug.LogException(error); }
                finally { _stop.Dispose(); }
            }

            public void ShowError(string message, Action retry = null, string retryLabel = "다시 시도")
            {
                if (IsCurrent) _loading.ShowError(message, retry, retryLabel);
            }

            public async UniTask CoverAsync()
            {
                await FadeAsync(1);
                _loading._full.ShowContent(true);
            }

            public async UniTask RevealAsync()
            {
                if (!IsCurrent) throw new OperationCanceledException();
                _loading._full.ShowContent(false);
                await FadeAsync(0);
                _loading.Finish(cancelled: false);
                Revealed?.Invoke();
            }

            private async UniTask FadeAsync(float target)
            {
                if (!IsCurrent) throw new OperationCanceledException();
                var group = _loading._full.group;
                float from = group.alpha;
                double start = Time.realtimeSinceStartupAsDouble;
                while (group.alpha != target)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, Token);
                    if (!IsCurrent || _loading._error.gameObject.activeSelf) throw new OperationCanceledException();
                    group.alpha = Mathf.Lerp(from, target, (float)(Time.realtimeSinceStartupAsDouble - start) / GameplayLoading.FadeSeconds);
                }
            }
        }
    }
}
