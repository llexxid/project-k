using System;
using KingdomIdle.Combat;
using KingdomIdle.UGUI;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.Raid
{
    // Owns only this overlay. The dungeon screen owns the main battle pause, account and local records.
    public sealed class CrownRaidBattle : MonoBehaviour
    {
        private const float Arrival = 1.2f;
        private RaidLineup _setup;
        private RaidRun _run;
        private RaidStage _stage;
        private Action<CrownRaidResult> _completed;
        private Action _interrupted;
        private bool _paused, _closed, _preview, _background;
        internal const float WipeOutro = 1.1f;
        private float _intro, _outro;

        public static CrownRaidBattle StartBattle(RectTransform parent, Action<CrownRaidResult> completed, Action interrupted)
        {
            return Create(parent, RaidLineup.Capture(), UIManager.Instance?.Catalog, completed, interrupted, false);
        }

        internal static CrownRaidBattle Create(RectTransform parent, RaidLineup setup, UIViewCatalog catalog,
            Action<CrownRaidResult> completed, Action interrupted, bool preview)
        {
            if (parent == null || catalog == null || catalog.defaultFont == null)
                throw new InvalidOperationException("레이드 화면에 필요한 UI가 없습니다.");
            // Overshooting trails must not reappear above the HUD in an inset phone's safe-area margin.
            var root = new GameObject("CrownRaidBattle", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D));
            var battle = root.AddComponent<CrownRaidBattle>();
            try
            {
                var rect = (RectTransform)root.transform;
                rect.SetParent(parent, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                root.GetComponent<Image>().color = UguiTheme.RusticBarDeep;
                battle._setup = setup;
                battle._preview = preview;
                battle._run = new RaidRun(setup);
                if (!preview) battle._run.Sound = PlaySound;
                battle._completed = completed;
                battle._interrupted = interrupted;
                battle._stage = new RaidStage(rect, setup, catalog, battle.RequestExit, battle.Resume, () => battle.Close(false));
                battle._stage.Draw(battle._run, -Arrival, 0);
                return battle;
            }
            catch
            {
                battle.StopBattle();
                throw;
            }
        }

        public void RequestExit()
        {
            if (_closed || _stage == null || _run.Over) return;
            if (_paused) { Resume(); return; }
            _paused = true;
            _stage.ConfirmExit(true);
        }

        private void Resume()
        {
            _paused = false;
            _stage.ConfirmExit(false);
        }

        private void OnRectTransformDimensionsChange()
        {
            // A camera or safe-area resize can happen after Update, including while paused.
            if (!_closed && _stage != null && _stage.LayoutChanged) _stage.Layout();
        }

        private void OnApplicationPause(bool value)
        {
            _background = value;
            if (value && !_preview && !_paused) RequestExit();
        }

        private void Update()
        {
            if (_stage == null || _closed || _background) return;
            try { AdvanceFrame(); }
            catch (Exception error)
            {
                // The caller restores the main-stage clock and input on interruption.
                Debug.LogException(error);
                if (!_closed) Close(false);
            }
        }

        private void AdvanceFrame()
        {
            if (_paused || _preview)
            {
                if (_stage.LayoutChanged) _stage.Draw(_run, _intro - Arrival, _outro);
                return;
            }
            double delta = Time.unscaledDeltaTime;
            if (_intro < Arrival)
            {
                float prior = _intro;
                _intro = Mathf.Min(Arrival, _intro + (float)delta);
                delta = Math.Max(0, delta - (_intro - prior));
                if (prior < .65f && _intro >= .65f)
                    CombatAudio.Play(CombatSoundCue.Heavy, SoundChannel.Monsters, Vector3.right);
            }
            if (_run.Over)
            {
                _outro += (float)delta;
                if (_outro >= (_run.Result.Wiped ? WipeOutro : 1.75f)) { Close(true); return; }
            }
            else if (_intro >= Arrival) _run.Advance(delta);
            _stage.Draw(_run, _intro - Arrival, _outro);
        }

        private static void PlaySound(RaidCue cue, int actor)
        {
            switch (cue)
            {
                case RaidCue.Melee:
                    CombatAudio.Play(CombatSoundCue.Steel, SoundChannel.RoyalGuard, Vector3.left); break;
                case RaidCue.Pulse:
                case RaidCue.Launch:
                case RaidCue.Shield:
                    CombatAudio.Play(CombatSoundCue.Magic, SoundChannel.RoyalGuard, Vector3.left); break;
                case RaidCue.Spell:
                case RaidCue.Heal:
                    CombatAudio.Play(CombatSoundCue.Magic, SoundChannel.MageTower, Vector3.right); break;
                case RaidCue.Warning:
                    CombatAudio.Play(CombatSoundCue.Whip, SoundChannel.Monsters, Vector3.right); break;
                case RaidCue.Claw:
                case RaidCue.Breath:
                case RaidCue.Eruption:
                    CombatAudio.Play(CombatSoundCue.Heavy, SoundChannel.Monsters, Vector3.left); break;
            }
        }

        private void Close(bool complete)
        {
            if (_closed) return;
            var result = _run.Result;
            var onDone = _completed;
            var onExit = _interrupted;
            StopBattle();
            if (complete) onDone?.Invoke(result); else onExit?.Invoke();
        }

        public void StopBattle()
        {
            if (_closed) return;
            _closed = true;
            _completed = null;
            _interrupted = null;
            if (_run != null) _run.Sound = null;
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }

        private void OnDestroy()
        {
            _stage?.Dispose();
            _stage = null;
        }

#if UNITY_EDITOR
        public static CrownRaidBattle StartPreview(RectTransform parent, Action<CrownRaidResult> completed = null,
            Action interrupted = null, bool bloom = false, string spellId = null)
        {
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<UIViewCatalog>("Assets/UGUI/UIViewCatalog.asset");
            var preview = Create(parent, CrownRaidAcceptance.Preview(bloom,spellId), catalog, completed, interrupted, true);
            preview.PreviewAt(0);
            return preview;
        }

        public void PreviewAt(float seconds)
        {
            if (!_preview) throw new InvalidOperationException("PreviewAt is only available on an isolated test battle.");
            _intro = Mathf.Clamp(seconds + Arrival, 0, Arrival);
            _run = new RaidRun(_setup);
            _run.Advance(Mathf.Clamp(seconds, 0, 60));
            _outro = Mathf.Clamp(seconds - 60, 0, 1.75f);
            _stage.Draw(_run, _intro - Arrival, _outro);
        }

        public void PlayPreview() { if (_preview) _preview = false; }
#endif
    }
}
