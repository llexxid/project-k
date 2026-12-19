using System;
using System.Collections.Generic;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using KingdomIdle.UGUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace KingdomIdle.Raid
{
    internal sealed partial class RaidStage
    {
        // All procedural marks share one point-filtered texture. A layer reuses the high-water
        // number of graphics rather than allocating and destroying them during every attack.
        private enum Stamp { Solid, Disc, Ring, Point, Spark, Cut, Ember, Cracks, Boulders, Crown, Flame, Count = Flame + 8 }
        private readonly Sprite[] _shapes = new Sprite[(int)Stamp.Count];
        private Texture2D _pixels;
        private readonly Layer _ground, _front;
        private readonly RectTransform _numbers;
        private readonly List<TextMeshProUGUI> _floating = new(12);
        private int _textCount, _reservedHits;
        private GameObject _missile, _pulse;
        private readonly Dictionary<GameObject, SheetLayer[]> _prefabs = new();

        private sealed class Layer
        {
            private readonly List<Image> _pool = new(60);
            private readonly RectTransform _parent;
            private int _cursor;
            public Layer(RectTransform parent) { _parent = parent; }
            public void Begin() => _cursor = 0;
            public void End()
            {
                for (int i = _cursor; i < _pool.Count; i++) _pool[i].enabled = false;
            }

            public void Add(Sprite sprite, Vector2 centre, float w, float h, Color tint, float angle = 0)
            {
                if (!sprite || w < .01f || h < .01f || tint.a <= .002f) return;
                if (_cursor == _pool.Count)
                {
                    var next = Panel(_parent, 0, 0, 0, 0, Color.white);
                    next.rectTransform.pivot = Vector2.one * .5f;
                    _pool.Add(next);
                }
                var image = _pool[_cursor++];
                image.enabled = true;
                image.sprite = sprite;
                image.color = tint;
                Place(image.rectTransform, Mathf.Round(centre.x), Mathf.Round(centre.y), w, h);
                image.rectTransform.localRotation = Quaternion.Euler(0, 0, angle);
            }
        }

        private Sprite Shape(Stamp stamp)
        {
            if (_pixels != null) return _shapes[(int)stamp];
            const int side = 48;
            // One transparent column keeps a half-pixel edge from sampling the adjacent stamp.
            const int stride = side + 1;
            int width = stride * _shapes.Length;
            _pixels = new Texture2D(width, side, TextureFormat.RGBA32, false)
            {
                name = "Raid ground marks",
                hideFlags = HideFlags.HideAndDontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point
            };
            var buffer = new Color32[width * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (x - 23.5f) / 24, v = (y - 23.5f) / 24, r = u * u + v * v;
                float abs = Mathf.Abs(u);
                float a = Mathf.Atan2(v, u);
                float jagged = Mathf.Sin(7 * a) * .13f + Mathf.Cos(13 * a) * .09f + Mathf.Sin(11 * u) * .06f;
                float edge = r + r * jagged;
                float seam = Mathf.Abs(Mathf.Sin(a * 3 + Mathf.Sin(r * 17 + a * 2) * .21f)) * r;
                int offset = y * width + x;
                buffer[offset] = Color.white;
                if (r < 1) buffer[offset + stride] = Color.white;
                if (r <= 1 && r >= .814f) buffer[offset + stride * 2] = Color.white;
                if (abs <= (v + 1) * .5f) buffer[offset + stride * 3] = Color.white;
                if (abs * Mathf.Abs(v) < .047f && r < 1) buffer[offset + stride * 4] = Color.white;
                if (r < 1 && Mathf.Abs(v - (u * u - .5f)) < .34f * (1 - r))
                    buffer[offset + stride * 5] = Color.white;
                if (abs < (1 - v) * .42f && v > -.3f || u * u + (v + .42f) * (v + .42f) < .27f)
                    buffer[offset + stride * 6] = Color.white;
                if (edge <= 1 && (seam <= .057f || edge > .8f))
                    buffer[offset + stride * 7] = Color.white;
                if (edge < .85f)
                    buffer[offset + stride * 8] = seam < .048f ? new Color32(255, 213, 107, 255) :
                        edge > .61f ? new Color32(247, 79, 39, 255) : new Color32(85, 39, 45, 255);
            }
            // The small broken crown uses a fixed pixel grid so its uneven points survive downsampling.
            string[] crown =
            {
                "................",
                ".......I........",
                ".......IS.......",
                ".......IS...I...",
                "..I...IIS..IS...",
                "..IS..HIS..IS..I",
                "I.IS..HIS.IS..IS",
                "SISH.IHSB.IS.IHS",
                ".SHSHHSBBSHSHHS.",
                ".ISSSSBOBSSSSSB.",
                ".ISHHBOROBHHSSB.",
                "..SBSBBOBBBSBB..",
                "..HHHHHHSSSSSS..",
                "..SSSBBBBBBBBB..",
                "................",
                "................"
            };
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                buffer[y * width + (int)Stamp.Crown * stride + x] = crown[15 - y / 3][x / 3] switch
                {
                    'I' => new Color32(232, 233, 216, 255),
                    'H' => new Color32(158, 181, 183, 255),
                    'S' => new Color32(105, 123, 142, 255),
                    'B' => new Color32(55, 66, 82, 255),
                    'O' => new Color32(232, 107, 55, 255),
                    'R' => new Color32(255, 235, 130, 255),
                    _ => new Color32(0, 0, 0, 0)
                };
            }
            // One eight-frame strip shared by the landing, falling trails and the distant impacts.
            for (int frame = 0; frame < 8; frame++)
            for (int y = 0; y < side; y += 2)
            for (int x = 0; x < side; x += 2)
            {
                float phase = frame * Mathf.PI / 4;
                float h = y / 46f;
                float sx = (x - 23) / 23f + h * (.13f * Mathf.Sin(h * 7 - phase) + .08f * Mathf.Sin(phase * 2 - h * 14));
                float foot = 1 - Mathf.Abs(sx);
                float flicker = .16f * Mathf.Sin(sx * 10 + phase - h * 4)
                    + .105f * Mathf.Sin(sx * 17 + h * 5 - phase * 2) + .065f * Mathf.Cos(23 * sx + phase);
                float heat = .82f * foot - h + flicker * Mathf.Min(1, h * 5);
                if (heat < 0 || foot < .04f || h < .04f + .31f * sx * sx + .06f * Mathf.Sin(phase + sx * 8)) continue;
                Color32 ink = heat < .09f ? new Color32(185, 43, 25, 218) :
                    heat < .24f ? new Color32(242, 71, 20, 252) :
                    heat < .4f ? new Color32(255, 140, 27, 255) :
                    heat < .54f ? new Color32(255, 208, 66, 255) : new Color32(255, 245, 172, 255);
                int pixel = y * width + ((int)Stamp.Flame + frame) * stride + x;
                if (h < .16f) ink.a = (byte)(ink.a * Mathf.Clamp01(.15f + h * 5));
                buffer[pixel] = buffer[pixel+1] = buffer[pixel+width] = buffer[pixel+width+1] = ink;
            }
            _pixels.SetPixels32(buffer);
            _pixels.Apply(false, true);
            for (int i = 0; i < _shapes.Length; i++)
            {
                _shapes[i] = Sprite.Create(_pixels, new Rect(i * stride, 0, side, side), Vector2.one * .5f, 1, 0, SpriteMeshType.FullRect);
                _shapes[i].hideFlags = HideFlags.HideAndDontSave;
            }
            return _shapes[(int)stamp];
        }

        private static Color Fade(Color tint, float opacity)
        {
            tint.a *= Mathf.Clamp01(opacity);
            return tint;
        }

        private void Mark(Layer layer, Stamp stamp, Vector2 point, float w, float h, Color tint, float angle = 0)
            => layer.Add(Shape(stamp), point, w, h, tint, angle);

        private sealed class SheetLayer
        {
            public Layer Target;
            public Sprite[] Frames;
            public Color Tint;
            public Vector3 Offset, Scale;
            public float Length;
            public bool Loop, Crest;
        }

        private void CacheEffects(RaidLineup setup)
        {
            _missile = setup.Missile;
            _pulse = setup.Pulse;
            Cache(_missile);
            Cache(_pulse);
            foreach (var spell in setup.Spells)
            {
                var data = spell.Data;
                Cache(data.prefab);
                Cache(data.secondaryPrefab);
                Cache(data.castingPrefab);
                if (!spell.Bloom) continue;
                Cache(data.bloomPrefab);
                Cache(data.bloomSecondaryPrefab);
                Cache(data.bloomCastingPrefab);
            }
        }

        private void Cache(GameObject prefab)
        {
            if (!prefab || _prefabs.ContainsKey(prefab)) return;
            var layers = new List<SheetLayer>();
            var sanctuary = prefab.GetComponent<SanctuarySustainVfx>();
            foreach (var renderer in prefab.GetComponentsInChildren<SpriteRenderer>(true))
            {
                if (!renderer.enabled || !renderer.gameObject.activeSelf) continue;
                var animator = renderer.GetComponent<Animator>();
                var controller = animator ? animator.runtimeAnimatorController : null;
                AnimationClip clip = null;
                if (controller)
                    foreach (var candidate in controller.animationClips)
                        if (candidate && (!clip || candidate.name == "MagicMissile")) clip = candidate;
                if (!clip && !renderer.sprite) continue;
                var t = renderer.transform;
                // Static decals and animated impacts can share a prefab but draw on opposite sides of the actors.
                layers.Add(new SheetLayer
                {
                    Target = CombatVfxOrder.IsGround(prefab.name, t.GetSiblingIndex()) ? _ground : _front,
                    Frames = clip ? Sample(clip) : new[] { renderer.sprite },
                    Tint = renderer.color,
                    Offset = t == prefab.transform ? Vector3.zero : t.localPosition,
                    Scale = t.localScale,
                    Length = clip ? Mathf.Max(.01f, clip.length) : 0,
                    Loop = clip && clip.isLooping,
                    Crest = sanctuary && sanctuary.crest == t
                });
            }
            if (layers.Count > 0) _prefabs[prefab] = layers.ToArray();
        }

        private bool Animate(GameObject prefab, Vector2 at, float elapsed, float size,
            float opacity = 1, float angle = 0)
        {
            if (!prefab || !_prefabs.TryGetValue(prefab, out var sheets)) return false;
            bool displayed = false;
            foreach (var sheet in sheets)
            {
                float progress = sheet.Length > 0 ? elapsed / sheet.Length : 0;
                if (sheet.Loop) progress = Mathf.Repeat(progress, 1);
                else if (progress >= 1) continue;
                int index = Mathf.Clamp((int)(progress * sheet.Frames.Length), 0, sheet.Frames.Length - 1);
                Sprite sprite = sheet.Frames[index];
                if (!sprite) continue;
                Vector2 factor = new Vector2(sheet.Scale.x, sheet.Scale.y) * (RaidRun.Unit * size / sprite.pixelsPerUnit);
                var wh = Vector2.Scale(sprite.rect.size, factor);
                var d = Vector2.Scale(sprite.rect.size * .5f - sprite.pivot, factor);
                d += new Vector2(sheet.Offset.x, sheet.Offset.y) * (RaidRun.Unit * size);
                // Keep the hovering summon above the left front rank, clear of the dragon's eye.
                if (prefab.name == "FireBloomField" && sheet.Target == _front)
                {
                    d.x -= 30 + 6 * Mathf.Cos(elapsed * 1.7f);
                    d.y += 71 + 5 * Mathf.Sin(elapsed * 1.7f);
                    wh *= .82f;
                }
                if (sheet.Crest) d.y -= .45f * (1 - Mathf.SmoothStep(0, 1, opacity)) * RaidRun.Unit * size;
                sheet.Target.Add(sprite, at + new Vector2(d.x, -d.y), wh.x, wh.y, Fade(sheet.Tint, opacity), angle);
                displayed = true;
            }
            return displayed;
        }

        private void DrawHazards(RaidRun run, float intro, float outro)
        {
            if (intro < 0)
            {
                Landing(intro + .55f);
                return;
            }
            float t = run.Clock / 60f;
            foreach (int start in RaidRun.Claws)
            {
                if (t < start - .6f || t > start + .37f) continue;
                if (run.Target < 0) continue;
                Vector2 target = run.Party[run.Target].Position;
                float ready = Mathf.Clamp01((start - t) / .6f);
                Mark(_ground, Stamp.Disc, target, 43, 21, new Color32(191, 28, 26, 176));
                Mark(_ground, Stamp.Ring, target, 43 + 25 * ready, 21 + 12 * ready, Gold);
                Mark(_ground, Stamp.Ring, target, 43, 21, Blood);
            }
            foreach (int start in RaidRun.Breaths)
            {
                if (t < start - 1.5f || t > start + 2.2f) continue;
                // Breath affects every living soldier. A closed ring would imply a safe edge.
                float windup = Mathf.Clamp01(1f - (start - t) / 1.5f);
                float elapsed = t - start;
                float pulse = elapsed < 0 ? 0 : 1 - Mathf.Clamp01((elapsed % 1f) * 2.1f);
                foreach (var soldier in run.Party)
                {
                    if (!soldier.Alive) continue;
                    var foot = soldier.Position;
                    Mark(_ground, Stamp.Disc, foot, 43, 23, Fade(Blood, .17f + .42f * windup + .17f * pulse));
                    Mark(_ground, Stamp.Ring, foot, 43, 23, Fade(Gold, .45f + .45f * pulse));
                    Mark(_ground, Stamp.Ring, foot, 43 * windup, 23 * windup, Blood);
                }
            }
            float age = (run.Clock - run.LavaAt) / 60f + outro;
            if (age < 1.15f && run.LavaAt > 0)
            {
                Rain(age, run.LavaAt / RaidRun.Rate);
                for (int i = 0; i < run.Pools.Length; i++) Volcano(run.Pools[i], i, age);
            }
        }

        private static Stamp Fire(float age, int seed) =>
            (Stamp)((int)Stamp.Flame + ((Mathf.FloorToInt(age * 21) + seed) & 7));

        private void Landing(float age)
        {
            if (age < 0) return;
            float t = Mathf.Clamp01(age / .55f);
            float advance = 1 - (1 - t) * (1 - t);
            float fade = Mathf.Clamp01((1 - t) * 3.3f);
            // The wave breaks away from the front claws. Its nearest edge passes in front of the soldiers.
            for (int i = 0; i < 24; i++)
            {
                float angle = (i - 5) * .152f + .023f * Mathf.Sin(i * 5);
                float reach = 14 + (218 + 18 * Mathf.Sin(i * 2.25f)) * advance;
                var direction = new Vector2(-Mathf.Cos(angle), .47f * Mathf.Sin(angle));
                var foot = new Vector2(191, 411) + direction * reach;
                float height = (30 + 15 * Mathf.Sin(i * 4.1f + age * 14) + 24 * Mathf.Sin(t * Mathf.PI)) * fade;
                Layer plane = angle < .28f ? _ground : _front;
                Mark(plane, Fire(age, i * 3), foot - new Vector2(0, height * .46f), 57, height,
                    Fade(Color.white, fade), -Mathf.Cos(angle) * 30);
                if (_low) continue;
                float spark = Mathf.Repeat(t + .34f * i, 1);
                Vector2 drift = direction * (30 - 72 * spark) - new Vector2(0, 17 + spark * (43 + i % 5 * 14));
                Mark(plane, Stamp.Solid, foot + drift, 2, 4, Fade(Gold, fade * (1 - spark)), 34);
                Mark(_ground, Fire(age, i), foot - direction * 34 - Vector2.up * 10, 33, 23, Fade(Color.white, .8f * fade));
            }
        }

        // Small fragments travel behind the dragon and break outside the playable lanes.
        // Only the six locked circles can damage the party.
        private void Rain(float age, int wave)
        {
            for (int i = 0; i < (_low ? 8 : 16); i++)
            {
                int seed = i * 47 + wave * 31;
                float local = age + .78f - (seed % 17) * .074f;
                float size = .4f + (seed % 7) * .052f;
                if (local < -.87f || local > .31f) continue;
                bool near = i % 3 == 1;
                Vector2 at = near
                    ? new Vector2(188 + seed % 156, 465 + seed % 47)
                    : new Vector2(8 + seed % 336, 245 + seed % 78);
                if (local < 0) FallingRock(at, 1 + local / .87f, size, seed);
                else
                {
                    float p = local / .31f;
                    float rise = Mathf.Sin(Mathf.Sqrt(p) * Mathf.PI) * size;
                    Mark(_ground, Fire(local, seed), at - Vector2.up * (21 * rise), 53 * size, 49 * rise, Fade(Color.white, 1 - p));
                    Mark(_ground, Stamp.Spark, at, 29 * size, 46 * size, Fade(Gold, 1 - 3 * p));
                }
            }
        }

        private void FallingRock(Vector2 target, float t, float size, int seed)
        {
            float altitude = (target.y + 24) * (1 - .48f * t - .52f * t * t);
            float slope = size == 1 ? .12f + (seed % 3) * .075f : .26f;
            Vector2 rock = target + new Vector2(slope * altitude, -altitude);
            Vector2 tail = new Vector2(slope, -1) * size;
            Mark(_ground, Fire(t, seed), rock + tail * 36, size * 24, size * 81, Color.white, -Mathf.Atan(slope) * Mathf.Rad2Deg);
            if (!_low)
            {
                for (int j = 0; j < 3; j++)
                {
                    float f = Mathf.Repeat(t * 3 + j * .39f, 1);
                    var trail = rock + tail * (10 + 53 * f) + Vector2.right * ((j % 2 == 0 ? -1 : 1) * (6 + 6 * f) * size);
                    Mark(_ground, Stamp.Solid, trail, 2 * size, (3 + j) * size, Fade(Gold, 1 - f), -17);
                }
            }
            Mark(_ground, Stamp.Boulders, rock, 21 * size, 21 * size, Color.white, seed * 53 + t * 150);
        }

        private void Volcano(Vector2 point, int index, float age)
        {
            const float span = RaidRun.LavaRadius * 2;
            const float depth = span * RaidRun.Depth;
            if (age < 0)
            {
                float full = 1 + age * RaidRun.Rate / RaidRun.LavaWarning;
                float pulse = .5f + .5f * Mathf.Sin(full * 19);
                Mark(_ground, Stamp.Disc, point, span, depth, new Color32(93, 14, 29, 192));
                Mark(_ground, Stamp.Disc, point, span * full, depth * full, Fade(Blood, .32f + pulse * .29f));
                Mark(_ground, Stamp.Ring, point, span, depth, Blood);
                Mark(_ground, Stamp.Ring, point, span * full, depth * full, Gold);
                Mark(_ground, Stamp.Cracks, point, span * .7f, depth * .7f, Fade(Gold, full));
                float flight = 1 + age / (.57f + index * .106f);
                if (flight >= 0) FallingRock(point, flight, 1, index);
                return;
            }

            float p = Mathf.Clamp01(age / .48f);
            float fade = Mathf.Clamp01((1.15f - age) * 1.8f);
            Mark(_ground, Stamp.Disc, point, span, depth, Fade(Ink, .72f * fade));
            Mark(_ground, Stamp.Cracks, point, span, depth, Fade(Blood, fade));
            Mark(_ground, Stamp.Cracks, point, span * .87f, depth * .87f, Fade(Gold, fade * .65f));
            if (p >= 1) return;
            Mark(_front, Stamp.Ring, point, span * (.7f + .58f * p), depth * (.7f + .58f * p), Fade(Gold, 1 - p));
            Mark(_front, Stamp.Spark, point - new Vector2(0, 9), 55, 72, Fade(Color.white, 1 - p * 3));
            float height = 9 + 48 * Mathf.Sin(Mathf.Sqrt(p) * Mathf.PI);
            for (int j = -1; j <= 1; j++)
            {
                float h = height * (1 - .39f * Mathf.Abs(j));
                Vector2 pos = point + new Vector2(j * (9 + 9 * p), -h * .44f);
                Mark(_front, Stamp.Ember, pos, 20, h, Fade(Blood, 1 - p), -j * 12);
                Mark(_front, Stamp.Ember, pos + new Vector2(0, 5), 13, h * .68f, Fade(Gold, 1 - p), -j * 12);
            }
            Scatter(point, Gold, p, 38);
        }

        private void Scatter(Vector2 at, Color color, float p, float speed)
        {
            if (_low) return;
            for (int i = 0; i < 5; i++)
            {
                float a = (i + 1) * .53f;
                var pos = at + new Vector2(Mathf.Cos(a) * speed * p,
                    -Mathf.Sin(a) * speed * 2.6f * p + speed * 1.88f * p * p);
                Mark(_front, Stamp.Solid, pos, 2, i % 2 == 0 ? 5 : 3, Fade(color, 1 - p), 46 * i + 175 * p);
            }
        }

        private static Vector2 Bolt(int i) => RaidRun.Chest + new Vector2((i % 3 - 1) * 11, -(i % 2) * 13);

        // Hover along the leading edge of the dragon's hit area, clear of its glowing chest.
        private static readonly Vector2 PhoenixFoot = new(111, 399);

        private void DrawSpells(RaidRun run, float outro)
        {
            foreach (var cast in run.Tower)
            {
                if (cast.Total == 0) continue;
                var spell = cast.Spell;
                var data = spell.Data;
                float age = (run.Clock - cast.Launch) / 60f + outro;
                float windup = (cast.Next - run.Clock) / 60f - outro;
                Vector2 ground = new Vector2(cast.Centre.x, 415);
                var prefab = spell.Bloom && data.bloomPrefab ? data.bloomPrefab : data.prefab;
                float duration = Mathf.Max(.05f, cast.Total * data.tickInterval);
                switch (data.spellKind)
                {
                    case MageSpellKind.Lightning:
                        if (spell.Bloom && age < 2.1f)
                            Animate(data.bloomCastingPrefab, RaidRun.Chest - new Vector2(0, 110),
                                age, .7f, Mathf.Clamp01((2.1f - age) * 6));
                        if (cast.Active && windup <= .1667f && windup > 0)
                            Animate(prefab, Bolt(cast.Strike), .1667f - windup, spell.Bloom ? .76f : .98f);
                        break;
                    case MageSpellKind.IceSpike:
                    case MageSpellKind.StoneSeal:
                        if (age < .4f && data.spellKind == MageSpellKind.StoneSeal)
                            Animate(data.castingPrefab, ground, age, 1);
                        if (age < .45f && data.spellKind == MageSpellKind.IceSpike && spell.Bloom)
                            Animate(data.bloomCastingPrefab, ground, age, 1);
                        if (cast.Active && windup <= .17f)
                            Animate(prefab, ground, .17f - windup, spell.Bloom ? 1.35f : 1);
                        break;
                    case MageSpellKind.FireTornado when spell.Bloom:
                        if (age < data.bloomDuration)
                            Animate(prefab, PhoenixFoot, age, 1, Mathf.Clamp01(Mathf.Min(age, data.bloomDuration - age) * 5));
                        break;
                    case MageSpellKind.Sanctuary:
                        if (spell.Bloom)
                        {
                            if (age < duration)
                                Animate(prefab, cast.Centre, age, 1, Mathf.Clamp01(Mathf.Min(age, duration - age) * 4));
                        }
                        else if (age < duration + .64f)
                            Animate(prefab, cast.Centre, age, 1,
                                Mathf.Clamp01(Mathf.Min(age, duration + .64f - age) / .32f));
                        break;
                    case MageSpellKind.ArcaneVolley:
                        if (spell.Bloom && age >= 1.5f && age < 1.5f + data.bloomDuration)
                        {
                            float remaining = 1.5f + data.bloomDuration - age;
                            Animate(data.bloomSecondaryPrefab, new Vector2(RaidRun.Chest.x, 417),
                                age - 1.5f, 1, Mathf.Clamp01(remaining * 3));
                        }
                        break;
                    default:
                        if (age <= duration + .14f)
                            Animate(prefab, ground, age, .96f, .85f * Mathf.Clamp01((duration + .14f - age) * 4));
                        break;
                }
            }
        }

        private void SpellImpact(RaidRun.Cast cast, Vector2 at, float age, float p, bool hit)
        {
            var spell = cast.Spell;
            var data = spell.Data;
            var prefab = spell.Bloom && data.bloomPrefab ? data.bloomPrefab : data.prefab;
            Vector2 foot = new Vector2(RaidRun.Chest.x, 415);
            switch (data.spellKind)
            {
                case MageSpellKind.Lightning:
                    Animate(prefab, at, age + .1667f, spell.Bloom ? .76f : .98f,
                        Mathf.Clamp01((1 - p) * 2));
                    break;
                case MageSpellKind.IceSpike:
                case MageSpellKind.StoneSeal:
                    Animate(prefab, foot, age + .17f, spell.Bloom ? 1.35f : 1, Mathf.Clamp01((1 - p) * 2));
                    break;
                case MageSpellKind.ArcaneVolley:
                    if (!spell.Bloom) Animate(data.secondaryPrefab, at, age, 1);
                    break;
                case MageSpellKind.FireTornado:
                    if (spell.Bloom) Animate(data.bloomSecondaryPrefab, PhoenixFoot, age, 1, Mathf.Clamp01((.45f - age) / .15f));
                    break;
                case MageSpellKind.VoidRift:
                    if (!cast.Active) Animate(data.secondaryPrefab, foot, age, 1);
                    break;
            }
            if (!hit) return;
            var color = data.spellKind switch
            {
                MageSpellKind.ArcaneVolley or MageSpellKind.FireTornado => Gold,
                MageSpellKind.VenomMist => Life,
                MageSpellKind.VoidRift => new Color32(219, 150, 255, 255),
                _ => Blue
            };
            Mark(_front, Stamp.Spark, at, 21, 26, Fade(color, 1 - p * 1.8f), p * 45);
            Scatter(at, color, p, 18);
        }

        private void DrawEffect(RaidRun run, RaidRun.Effect fx, float outro)
        {
            float age = (run.Clock - fx.Time) / 60f + outro;
            float p = age * 60 / fx.Life;
            if (p >= 1) return;
            float fade = Mathf.Clamp01(2 - 2 * p);
            Vector2 at = fx.At;
            switch (fx.Cue)
            {
                case RaidCue.Warning: return;
                case RaidCue.Shield:
                    Mark(_front, Stamp.Ring, at, 28 + p * 53, 12 + p * 23, Fade(Blue, 1 - p));
                    Mark(_front, Stamp.Spark, at + new Vector2(-11, -10 - p * 33), 10, 18, Fade(Color.white, fade));
                    Mark(_front, Stamp.Spark, at + new Vector2(16, -18 - p * 27), 11, 14, Fade(Blue, fade));
                    return;
                case RaidCue.Pulse:
                    Animate(_pulse, at - new Vector2(0, 14), age, 1.1f, fade);
                    Mark(_front, Stamp.Ring, at, 16 + p * 111, 8 + p * 58, Fade(Blue, 1 - p));
                    at = RaidRun.Chest + new Vector2(5, 15);
                    break;
                case RaidCue.Star:
                    var star = run.Tower[fx.Source].Spell;
                    var falling = star.Bloom ? star.Data.bloomPrefab : star.Data.prefab;
                    var offset = star.Bloom ? new Vector2(65, -225) : new Vector2(38, -118);
                    var destination = star.Bloom ? new Vector2(RaidRun.Chest.x, 415) : at;
                    Animate(falling, destination + offset * (1 - p * p), age, star.Bloom ? .95f : .86f);
                    return;
                case RaidCue.Launch:
                    Vector2 target = RaidRun.Chest + new Vector2(0, fx.Source * 7);
                    Vector2 diff = target - at;
                    Vector2 pos = Vector2.Lerp(at, target, p) - new Vector2(0, 9 * Mathf.Sin(p * Mathf.PI));
                    if (!Animate(_missile, pos, age, 1, 1, -Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg))
                    {
                        Mark(_front, Stamp.Disc, pos, 11, 9, Blue);
                        Mark(_front, Stamp.Spark, pos, 19, 13, Color.white);
                    }
                    return;
                case RaidCue.Melee:
                    int direction = (fx.Source & 1) == 0 ? 1 : -1;
                    Mark(_front, Stamp.Cut, at + new Vector2(p * 8, -p * 8), 44, 29,
                        Fade(Gold, 1 - p * 1.7f), direction * 59);
                    Mark(_front, Stamp.Spark, at, 12, 20, Fade(Color.white, 1 - p * 2));
                    Scatter(at, Gold, p, 19);
                    break;
                case RaidCue.Magic:
                    Mark(_front, Stamp.Ring, at, 10 + p * 27, 10 + p * 27, Fade(Blue, 1 - p));
                    Mark(_front, Stamp.Spark, at, 21, 29, Fade(Color.white, 1 - p * 1.7f));
                    Scatter(at, Blue, p, 22);
                    break;
                case RaidCue.Spell:
                    SpellImpact(run.Tower[fx.Source], at, age, p, fx.Amount > 0);
                    if (fx.Amount <= 0) return;
                    break;
                case RaidCue.Eruption:
                case RaidCue.Breath:
                case RaidCue.Claw:
                    if (fx.Cue == RaidCue.Breath)
                    {
                        Mark(_ground, Stamp.Disc, at, 48 + 24 * p, 25 + 12 * p, Fade(Blood, .75f * (1-p)));
                        Mark(_ground, Stamp.Ring, at, 40 + 32 * p, 21 + 17 * p, Fade(Gold, 1-p));
                        for (int side=-1; side<=1; side+=2)
                        {
                            var sideFire = at + new Vector2(side*(13+5*p), -10-17*p);
                            Mark(_front, Stamp.Ember, sideFire, 10, 25, Fade(Blood,1-p), side * 14);
                            Mark(_front, Stamp.Ember, sideFire, 6, 18, Fade(Gold,1-p), side * 14);
                        }
                    }
                    at -= new Vector2(0, 19);
                    if (fx.Cue == RaidCue.Claw)
                        Mark(_front, Stamp.Cut, at, 54, 38, Fade(Blood, 1 - 1.6f * p), -51);
                    Mark(_front, Stamp.Spark, at, 23, 31, Fade(Gold, 1 - 2 * p));
                    Scatter(at, Blood, p, 24);
                    var caption = new Vector2(at.x > 84 ? at.x - 36 : at.x + 33, at.y - 6);
                    if (_reservedHits > 0) _reservedHits--;
                    Float(fx.Amount, caption, p, fx.Amount > 0 ? Blood : Blue, fx.Amount > 0 ? "-" : "방어");
                    return;
                case RaidCue.Heal:
                case RaidCue.HealSecondary:
                    at = run.Party[fx.Source].Position;
                    float wave = fx.Cue == RaidCue.HealSecondary ? .72f : 1f;
                    foreach (var cast in run.Tower)
                    {
                        var skill = cast.Spell.Data;
                        if (!skill.IsHealing) continue;
                        var pulse = cast.Spell.Bloom && skill.bloomSecondaryPrefab ? skill.bloomSecondaryPrefab : skill.secondaryPrefab;
                        Animate(pulse, at, age, wave, fade);
                    }
                    Mark(_ground, Stamp.Ring, at, (20 + p * 33) * wave, (12 + p * 15) * wave, Fade(Life, 1 - p));
                    Float(fx.Amount, at + new Vector2(fx.Cue == RaidCue.HealSecondary ? -34 : 34, -30), p, Life, "+");
                    return;
            }
            var impact = new Vector2(170 + (fx.Source % 3) * 43, 275 + fx.Time % 3 * 14);
            if (fx.Cue == RaidCue.Spell) impact += new Vector2(8, -34);
            Float(fx.Amount, impact, p, fx.Cue == RaidCue.Spell ? Blue : Gold, "");
        }

        private void Float(long amount, Vector2 at, float p, Color color, string sign)
        {
            if (!_damageText || _textCount >= (_low ? 5 - _reservedHits : 12)) return;
            if (_textCount == _floating.Count)
            {
                var text = Label(_numbers, "", 0, 0, 198, 54, 37, color);
                text.rectTransform.localScale = Vector3.one / 3;
                text.rectTransform.pivot = Vector2.one * .5f;
                text.fontSharedMaterial = _digits;
                _floating.Add(text);
            }
            var label = _floating[_textCount++];
            label.enabled = true;
            label.rectTransform.anchoredPosition = new Vector2(Mathf.Clamp(at.x, 24, 336), -at.y + Mathf.Sqrt(p) * 25);
            label.color = Fade(color, Mathf.Clamp01((1 - p) * 3));
            label.text = amount == 0 ? sign : sign + NumberNotation.Format(amount);
        }
    }
}
