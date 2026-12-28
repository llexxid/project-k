using Core.Stage.Presentation;
using Scripts.Monster;
using UnityEngine;

namespace Core.Stage.Action.Tasks
{
    /// <summary>
    /// 초기 보스 스폰 이후 전투를 잠시 멈추고 보스 입장 카메라 연출이 끝나기를 기다린다.
    /// 카메라 구성이나 보스 대상이 없으면 스테이지가 멈추지 않도록 즉시 완료한다.
    /// </summary>
    public sealed class BossIntroActionTask : StageActionTask
    {
        private StageCameraDirector _cameraDirector;
        private float _previousTimeScale;
        private bool _ownsTimeScalePause;
        private bool _introFinished;

        /// <summary>보스와 카메라 제어기를 확인한 뒤 전투 시간 정지와 연출을 시작한다.</summary>
        protected override void OnStart(StageActionContext context)
        {
            _cameraDirector = context.CameraDirector;
            if (_cameraDirector == null)
            {
                Debug.LogWarning("[BossIntroActionTask] StageCameraDirector가 없어 보스 입장 연출을 건너뜁니다.");
                Complete();
                return;
            }

            if (!context.TryGetBossMonster(out Monster bossMonster))
            {
                Debug.LogWarning("[BossIntroActionTask] 스폰된 보스를 찾지 못해 보스 입장 연출을 건너뜁니다.");
                Complete();
                return;
            }

            if (!_cameraDirector.TryPlayBossIntro(bossMonster.transform, () => _introFinished = true))
            {
                Complete();
                return;
            }

            // 전환·오프라인 정산과 배속을 공유하고, 독립 세션에서만 직접 복원한다.
            if (context.Session.PauseBossIntro != null)
                context.Session.PauseBossIntro(true);
            else
            {
                _previousTimeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
            _ownsTimeScalePause = true;
        }

        // 카메라 복귀 직후 세션이 취소돼도 OnCancel이 실행되도록 Tick 안에서 완료한다.
        protected override void OnUpdate(StageActionContext context, StageActionTime time)
        {
            if (_introFinished) Complete();
        }

        /// <summary>정상 완료 시 일시정지를 해제한 뒤 다음 전투 Task로 넘긴다.</summary>
        protected override void OnEnd(StageActionContext context)
        {
            RestoreTimeScale(context);
        }

        /// <summary>스테이지 전환이나 재시작 시 카메라 연출과 일시정지를 함께 취소한다.</summary>
        protected override void OnCancel(StageActionContext context)
        {
            try
            {
                if (_cameraDirector != null) _cameraDirector.CancelBossIntro();
            }
            finally
            {
                RestoreTimeScale(context);
            }
        }

        /// <summary>이 세션의 보스 연출이 건 일시정지만 해제한다.</summary>
        private void RestoreTimeScale(StageActionContext context)
        {
            if (!_ownsTimeScalePause)
                return;

            _ownsTimeScalePause = false;
            if (context.Session.PauseBossIntro != null)
                context.Session.PauseBossIntro(false);
            else
                Time.timeScale = _previousTimeScale;
        }
    }
}
