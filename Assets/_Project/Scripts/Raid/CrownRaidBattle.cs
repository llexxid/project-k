using System;
using KingdomIdle.Combat;
using KingdomIdle.Balance;
using KingdomIdle.UGUI;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.Raid
{
    // Owns only this overlay. The dungeon screen owns the main battle pause, account and local records.
    public sealed class CrownRaidBattle : MonoBehaviour
    {
        // The front covers the menu before the scene changes. No fire is painted on the arena.
        private sealed class FireCurtain : IDisposable
        {
            private const int Width = 152, Height = 304;
            private readonly RawImage _surface;
            private readonly CanvasGroup _scene;
            private readonly Texture2D _texture;
            private readonly Color32[] _pixels = new Color32[Width * Height];
            private readonly float[] _wave = new float[512];
            private readonly Color32[] _colors =
            {
                new(0,0,0,0), new(139,33,20,215), new(211,50,19,255), new(246,89,22,255),
                new(255,157,40,255), new(255,223,107,255), new(255,247,185,255),
                new(191,42,18,255), new(117,29,24,255), new(70,26,31,255), new(39,20,28,255)
            };
            private int _frame = -1;

            public FireCurtain(RectTransform host, GameObject scene)
            {
                _scene = scene.AddComponent<CanvasGroup>();
                _scene.alpha = 0;
                _scene.blocksRaycasts = false;
                var rect = new GameObject("FlameSweep", typeof(RectTransform), typeof(RawImage)).GetComponent<RectTransform>();
                rect.SetParent(host, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = rect.offsetMax = Vector2.zero;
                _surface = rect.GetComponent<RawImage>();
                _surface.texture = _texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
                    { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "Raid curtain" };
                for (int i = 0; i < _wave.Length; i++) _wave[i] = Mathf.Sin(i * Mathf.PI / 256);
                Draw(0);
            }

            private float Wave(int phase) => _wave[phase & 511];

            public void Draw(float progress)
            {
                int frame = Mathf.Clamp((int)(progress * 30), 0, 30);
                if (frame == _frame) return;
                _frame = frame;
                bool reveal = frame >= 15;
                _scene.alpha = reveal ? 1 : 0;
                float front = -85 + 322f * frame / 15;
                for (int y = 0, row = 0; y < Height; y++, row += Width)
                {
                    int v = y - frame * 2;
                    float tilt = (y - Height / 2) * .16f;
                    float tongues = 12 * Wave(v * 13 + frame * 9) + 9 * Wave(v * 22 - frame * 5) +
                        5 * Wave(v * 47 + frame * 7) + 2 * Wave(y * 91);
                    for (int x = 0; x < Width; x++)
                    {
                        int u = x - frame * 8;
                        int curl = (int)(31 * Wave(u * 6 + v * 11) + 15 * Wave(v * 23 + frame * 19));
                        float fold = 7 * Wave(24 * v - u * 5 + curl) + 4 * Wave(48 * v + u * 7 + curl * 2)
                            + 2 * Wave(95 * v + u * 10 + curl);
                        float lead = front - x - tilt + tongues + fold;
                        float depth = Mathf.Min(lead, 322f - lead);
                        int n = (u * 97 ^ v * 619) & 255;
                        int index = depth switch
                        {
                            < -19 => 0, < -3 => n < 2 ? 5 : 0, < 0 => 0,
                            < 2 => 1, < 5 => 2, < 8 => 3, < 12 => 4, < 16 => 5,
                            < 21 => 6, < 26 => 5, < 33 => 4, < 40 => 3, < 48 => 7, < 55 => 8,
                            _ => fold > 6 && depth < 85 ? 7 : fold > 9 && n < 4 ? 4 : fold > 3 && depth < 116 ? 8 : fold > 0 ? 9 : 10
                        };
                        _pixels[row + x] = _colors[index];
                    }
                }
                _texture.SetPixels32(_pixels);
                _texture.Apply(false, false);
            }

            public void Dispose()
            {
                if (_scene != null) { _scene.alpha = 1; _scene.blocksRaycasts = true; }
                if (_surface != null) { _surface.gameObject.SetActive(false); Destroy(_surface.gameObject); }
                if (_texture != null) Destroy(_texture);
            }
        }

        private const float Sweep = .88f;
        private FireCurtain _curtain;
        private float _sweep;
        private Action _onCovered;
        private bool _submitting, _denied;
        private string _raidId;
        private int _nextTick = 1200;
        private float _sendAfter;
        internal bool Verified { get; private set; }
        internal void BindRun(string runId, Action covered)
        {
            _raidId = runId;
            _onCovered = covered;
        }

        private void Submit(bool final)
        {
            if (_submitting || _denied || Verified || string.IsNullOrEmpty(_raidId) || Time.realtimeSinceStartup < _sendAfter) return;
            var frame = new RealmIntent
            {
                RaidRunId = _raidId, RaidTick = _run.Clock, RaidDamage = _run.Result.Damage,
                RaidClaws = _run.ClawHits, RaidBreaths = _run.BreathTicks, RaidEruptions = _run.LavaWaves
            };
            foreach (var member in _run.Party)
                if (member.Alive) frame.RaidAliveMask |= 1 << member.Index;
            _submitting = true;
            if (!RealmProgression.Begin(final ? RealmProgression.FinishRaid : RealmProgression.CheckRaid, 0, 0, (result, _) =>
            {
                _submitting = false;
                if (result == null) _denied = true;
                else if (final) Verified = true;
                else { _nextTick += 1200; _sendAfter = Time.realtimeSinceStartup + 5; }
            }, frame))
            {
                _submitting = false;
                _denied = true;
            }
        }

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
                if (!preview) battle._curtain = new FireCurtain(parent, root);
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
            if (_closed || _stage == null || _run.Over || _curtain != null) return;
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
            if (_curtain != null)
            {
                float before = _sweep;
                _sweep = Mathf.Min(Sweep, _sweep + (float)delta);
                // Keep at least one completely occluded frame even on a slow device.
                if (before < Sweep * .5f && _sweep >= Sweep * .5f)
                {
                    _sweep = Sweep * .5f;
                    _onCovered?.Invoke();
                    _onCovered = null;
                }
                _curtain.Draw(_sweep / Sweep);
                if (_sweep < Sweep) return;
                _curtain.Dispose();
                _curtain = null;
                return;
            }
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
                Submit(true);
                if ((_raidId == null || _denied || Verified) && _outro >= (_run.Result.Wiped ? WipeOutro : 1.75f)) { Close(true); return; }
            }
            else if (_intro >= Arrival)
            {
                if (_raidId == null || _denied) _run.Advance(delta);
                else
                {
                    // Keep the exact simulation tick in the upload while combat continues in flight.
                    int stop = _submitting ? _nextTick + 1200 : _nextTick;
                    _run.Advance(Math.Min(delta, Math.Max(0, stop - _run.Clock) / (double)RaidRun.Rate));
                    if (!_run.Over && _run.Clock == _nextTick) Submit(false);
                }
            }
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
            _curtain?.Dispose();
            _curtain = null;
            _completed = null;
            _interrupted = null;
            if (_run != null) _run.Sound = null;
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }

        private void OnDestroy()
        {
            _curtain?.Dispose();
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
            if (seconds < -Arrival)
            {
                _curtain ??= new FireCurtain((RectTransform)transform.parent, gameObject);
                _curtain.Draw(1 + (seconds + Arrival) / Sweep);
            }
            else { _curtain?.Dispose(); _curtain = null; }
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
