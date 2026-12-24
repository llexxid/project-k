using System;
using KingdomIdle.UGUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace KingdomIdle.Raid
{
    // Stage coordinates use the signed top-left offsets from the dragon atlas and a 360 x 640 pixel stage.
    // Keep text at the main UI's 1080 design width, independent of the zoom of the battlefield.
    internal sealed partial class RaidStage
    {
#pragma warning disable CS0649
        [Serializable] private sealed class Atlas
        {
            public int fps, scale, dragonCount, fxCount;
            public Clip[] clips;
            public Frame[] frames;
            public Frame At(string id, float t)
            {
                foreach (var clip in clips)
                    if (clip.id == id) return frames[clip.start + Mathf.Clamp(Mathf.FloorToInt(t), 0, clip.count - 1)];
                throw new InvalidOperationException("Missing dragon motion " + id);
            }
        }
        [Serializable] private sealed class Clip { public string id; public int start, count; }
        [Serializable] private sealed class Frame
        {
            public int sheet, x, y, w, h, left, top, eyeX, eyeY, mouthX, mouthY, clawX, clawY;
            public int fxSheet, fxX, fxY, fxW, fxH, fxLeft, fxTop;
        }
#pragma warning restore CS0649
        private sealed class Profile
        {
            public RectTransform Root;
            public Image Portrait, Body, Life, White, Ability;
            public TextMeshProUGUI Status;
            public long LastHp = -1;
            public readonly Sprite[][] Frames = new Sprite[6][];
            public readonly float[] Seconds = new float[6];
        }

        private readonly UIViewCatalog _catalog;
        private readonly RectTransform _root, _world, _header, _footer, _shade, _dialog, _fighters;
        private readonly RawImage _map, _body, _dragonFx;
        private readonly Atlas _atlas;
        private readonly Texture2D[] _dragon, _fire;
        private readonly Profile[] _cards = new Profile[3];
        private readonly Image[] _towerShade;
        private readonly TextMeshProUGUI[] _towerTime;
        private readonly TextMeshProUGUI _score, _timer, _dps;
        private readonly Image _bar;
        private Vector2 _size;
        private int _lastSecond = -1, _dpsTick = -1;
        private long _total = -1;
        private readonly bool _low, _damageText;
        private readonly Material _digits;
        private static Color32 Ink => new(36, 27, 25, 255);
        private static Color32 Blood => new(255, 119, 85, 255);
        private static Color32 Life => new(109, 221, 148, 255);
        private static Color32 Blue => new(140, 220, 255, 255);
        private static Color32 Gold => new(255, 215, 132, 255);

        public RaidStage(RectTransform root, RaidLineup setup, UIViewCatalog catalog, Action requestExit, Action resume, Action exit)
        {
            _root = root;
            _catalog = catalog;
            _low = GamePresentationSettings.LowSpec;
            _damageText = PlayerPrefs.GetInt("settings_damageText", 1) == 1;
            var data = Resources.Load<TextAsset>("Realm/AshenDragon");
            if (!data) throw new InvalidOperationException("고룡 동작 정보가 없습니다.");
            _atlas = JsonUtility.FromJson<Atlas>(data.text);
            _dragon = Pages("AshenDragon", _atlas.dragonCount);
            _fire = Pages("AshenFx", _atlas.fxCount);
            // One local SDF outline keeps combat numbers legible against both fire and dark wings.
            _digits = new Material(catalog.defaultFont.material) { hideFlags = HideFlags.HideAndDontSave };
            _digits.SetColor("_OutlineColor", new Color32(25, 17, 22, 255));
            _digits.SetFloat("_OutlineWidth", .15f);
            _digits.SetFloat("_FaceDilate", .19f);
            _map = Sheet(_root, "왕성 폐허");
            _map.texture = Load("AshenCourt");
            _world = Box(_root, "전장", 0, 0, 360, 640);
            _world.anchorMin = _world.anchorMax = _world.pivot = Vector2.one * .5f;
            _ground = new Layer(Box(_world, "그림자와 위험 지대", 0, 0, 360, 640));
            _body = Sheet(_world, "잿빛 왕관");
            _dragonFx = Sheet(_world, "고룡의 공격");
            _fighters = Box(_world, "왕국군", 0, 0, 360, 640);
            _front = new Layer(Box(_world, "타격과 투사체", 0, 0, 360, 640));
            _numbers = Box(_world, "피해", 0, 0, 360, 640);
            _header = Box(_root, "측정", 0, 0, 1080, 230);
            Panel(_header, 0, 0, 1080, 216, UguiTheme.RusticBarDeep);
            Panel(_header, 0, 0, 1080, 8, UguiTheme.BronzeLight);
            Icon(_header, Shape(Stamp.Crown), 34, 22, 84, 84, Color.white);
            Label(_header, "잿빛 왕관", 130, 18, 325, 95, 54, UguiTheme.Parchment, TextAlignmentOptions.Left);
            Panel(_header, 415, 34, 144, 61, UguiTheme.RoyalBlue);
            Label(_header, KingdomIdle.Balance.RealmProgression.Modern ? "레이드" : "연습전", 415, 34, 144, 61, 36, Color.white);
            _timer = Label(_header, "", 621, 7, 249, 107, 64, Gold);
            Click(_header, "중단", 904, 14, 146, 96, requestExit, false);
            Panel(_header, 0, 120, 1080, 92, UguiTheme.InfoSurface);
            Label(_header, "누적 피해", 39, 120, 238, 92, 39, UguiTheme.InfoMuted, TextAlignmentOptions.Left);
            _score = Label(_header, "", 276, 120, 766, 92, 56, UguiTheme.InfoInk, TextAlignmentOptions.Right);
            Panel(_header, 0, 212, 1080, 20, Ink);
            _bar = Fill(_header, 0, 215, 1080, 12, Gold);
            _footer = Box(_root, "진형", 0, 0, 1080, 326);
            Panel(_footer, 0, 0, 1080, 326, UguiTheme.RusticBarDeep);
            Panel(_footer, 0, 0, 1080, 7, UguiTheme.BronzeLight);
            // A blue spire and lit slit windows identify the spell row at a glance.
            if (setup.Spells.Count > 0)
            {
                var tower = Box(_footer, "마탑", 25, 24, 72, 80);
                Panel(tower, 31, 0, 7, 14, Gold);
                Panel(tower, 24, 12, 21, 8, Blue);
                Panel(tower, 17, 20, 35, 8, UguiTheme.RoyalBlue);
                Panel(tower, 10, 28, 49, 8, UguiTheme.RoyalBlue);
                Panel(tower, 5, 36, 59, 6, Gold);
                Panel(tower, 15, 42, 39, 31, UguiTheme.Parchment);
                Panel(tower, 41, 42, 13, 31, UguiTheme.NavMuted);
                Panel(tower, 26, 49, 9, 14, UguiTheme.RoyalBlue);
                Panel(tower, 9, 73, 51, 7, UguiTheme.BronzeLight);
                Panel(_footer, 112, 30, 3, 68, UguiTheme.Bronze);
            }
            _towerShade = new Image[setup.Spells.Count];
            _towerTime = new TextMeshProUGUI[setup.Spells.Count];
            for (int i = 0; i < setup.Spells.Count; i++)
            {
                var spell = setup.Spells[i];
                float x = 137 + i * 103;
                Panel(_footer, x, 22, 84, 84, spell.Bloom ? Gold : UguiTheme.Bronze);
                Panel(_footer, x + 4, 26, 76, 76, UguiTheme.RusticPanelDeep);
                Icon(_footer, spell.Data.DisplayIcon(spell.Bloom), x + 4, 26, 76, 76, Color.white);
                _towerShade[i] = Fill(_footer, x + 4, 26, 76, 76, UguiTheme.DimMedium);
                _towerShade[i].fillMethod = Image.FillMethod.Radial360;
                _towerShade[i].fillOrigin = (int)Image.Origin360.Top;
                _towerTime[i] = Label(_footer, "", x, 22, 84, 84, 39, Color.white);
                _towerTime[i].fontSharedMaterial = _digits;
            }
            Label(_footer, "DPS", 658, 22, 108, 84, 37, UguiTheme.NavMuted, TextAlignmentOptions.Right);
            _dps = Label(_footer, "", 777, 22, 264, 84, 48, Gold, TextAlignmentOptions.Right);
            for (int i = 0; i < 3; i++) _cards[i] = Card(setup.Party[i], i);
            _shade = Panel(_root, 0, 0, 0, 0, UguiTheme.DimHeavy).rectTransform;
            _shade.GetComponent<Image>().raycastTarget = true;
            _dialog = Box(_shade, "측정 중단", 0, 0, 912, 456);
            Panel(_dialog, 0, 0, 912, 456, UguiTheme.BronzeLight);
            Panel(_dialog, 7, 7, 898, 442, UguiTheme.RusticPanel);
            Label(_dialog, "측정을 중단할까요?", 45, 22, 822, 104, 53, UguiTheme.Parchment);
            Panel(_dialog, 21, 137, 870, 135, UguiTheme.InfoSurface);
            Label(_dialog, "이번 피해 기록은 저장되지 않습니다.", 32, 137, 848, 135, 39, UguiTheme.InfoInk);
            Click(_dialog, "나가기", 30, 300, 413, 123, exit, false);
            Click(_dialog, "계속 전투", 469, 300, 413, 123, resume, true);
            CacheEffects(setup);
            ConfirmExit(false);
        }

        private static Texture2D Load(string name) => Resources.Load<Texture2D>("Realm/" + name)
            ?? throw new InvalidOperationException("Missing raid atlas " + name);

        private static Texture2D[] Pages(string prefix, int count)
        {
            var textures = new Texture2D[count];
            for (int i = 0; i < count; i++) textures[i] = Load(prefix + i);
            return textures;
        }

        private static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            Place(rect, x, y, w, h);
            return rect;
        }

        private static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        private static RawImage Sheet(RectTransform root, string title)
        {
            var image = Box(root, title, 0, 0, 0, 0).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        private static Image Panel(RectTransform root, float x, float y, float w, float h, Color color)
        {
            var image = Box(root, "Panel", x, y, w, h).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Image Icon(RectTransform root, Sprite icon, float x, float y, float w, float h, Color color)
        {
            var image = Panel(root, x, y, w, h, color);
            image.sprite = icon;
            image.preserveAspect = true;
            image.enabled = icon != null;
            return image;
        }

        private Image Fill(RectTransform root, float x, float y, float w, float h, Color color)
        {
            var image = Panel(root, x, y, w, h, color);
            image.sprite = Shape(Stamp.Solid);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Horizontal;
            image.fillOrigin = (int)Image.OriginHorizontal.Left;
            return image;
        }

        private TextMeshProUGUI Label(RectTransform root, string value, float x, float y, float w, float h, float size,
            Color color, TextAlignmentOptions align = TextAlignmentOptions.Center)
        {
            var label = Box(root, value.Length > 0 ? value : "Value", x, y, w, h).gameObject.AddComponent<TextMeshProUGUI>();
            label.raycastTarget = false;
            label.font = _catalog.defaultFont;
            label.color = color;
            label.fontSize = size;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .55f;
            label.fontSizeMax = size;
            label.alignment = align;
            label.text = value;
            return label;
        }

        private void Click(RectTransform root, string value, float x, float y, float w, float h, Action callback, bool main)
        {
            var edge = Panel(root, x, y, w, h, UguiTheme.BronzeLight);
            var face = Panel(edge.rectTransform, 4, 4, w - 8, h - 11, main ? UguiTheme.ActionGold : UguiTheme.RusticSurface);
            var button = edge.gameObject.AddComponent<Button>();
            edge.gameObject.name = value;
            edge.raycastTarget = true;
            button.targetGraphic = face;
            button.onClick.AddListener(() => callback());
            Label(edge.rectTransform, value, 4, 1, w - 8, h - 7, h > 100 ? 46 : 39,
                main ? UguiTheme.InfoInk : UguiTheme.Parchment);
        }

        private Profile Card(RaidLineup.Member member, int index)
        {
            var job = member.Job;
            var card = new Profile();
            float x = 20 + 351 * index;
            var root = Panel(_footer, x, 125, 337, 178, UguiTheme.Bronze).rectTransform;
            Panel(root, 4, 4, 329, 170, UguiTheme.RusticPanel);
            Panel(root, 12, 11, 98, 98, UguiTheme.RoyalBlue);
            card.Portrait = Icon(root, job.Portrait, 14, 13, 94, 94, Color.white);
            Label(root, job.DisplayName, 118, 9, 206, 55, 35, UguiTheme.Parchment, TextAlignmentOptions.Left);
            card.Status = Label(root, "", 118, 61, 206, 52, 32, Life, TextAlignmentOptions.Left);
            Panel(root, 13, 118, 311, 29, UguiTheme.RusticBarDeep);
            card.Life = Fill(root, 16, 121, 305, 23, Life);
            card.White = Fill(root, 16, 121, 305, 23, Color.white);
            card.Ability = Fill(root, 16, 153, 305, 8, Blue);
            card.Root = Box(_fighters, job.jobName, 0, 0, 0, 0);
            card.Body = Icon(card.Root, job.jobSprite, 0, 0, 32, 32, Color.white);
            if (job.animatorController != null)
                foreach (var clip in job.animatorController.animationClips)
                {
                    if (clip == null) continue;
                    string name = clip.name;
                    int state = name.Contains("Idle") ? 0 : name.Contains("Run") ? 1 :
                        name == "Attack_Anim" ? 2 : name.Contains("IronWill") ? 3 :
                        name.Contains("EnergyPulse") ? 4 : name.Contains("Dead") ? 5 : -1;
                    if (state < 0) continue;
                    card.Frames[state] = Sample(clip);
                    card.Seconds[state] = clip.length;
                }
            return card;
        }

        // Android requires an Animator for non-legacy clips. Leave its controller empty so
        // sampling a sprite never starts player behaviour or runs combat events.
        private static Sprite[] Sample(AnimationClip clip)
        {
            var sampler = new GameObject("Raid sprite sampler", typeof(SpriteRenderer)) { hideFlags = HideFlags.HideAndDontSave };
            if (!clip.legacy) sampler.AddComponent<Animator>();
            var renderer = sampler.GetComponent<SpriteRenderer>();
            renderer.enabled = false;
            try
            {
                int count = Mathf.Clamp(Mathf.RoundToInt(clip.length * clip.frameRate), 1, 180);
                var sprites = new Sprite[count];
                for (int i = 0; i < count; i++)
                {
                    clip.SampleAnimation(sampler, clip.length * i / count);
                    sprites[i] = renderer.sprite;
                }
                return sprites;
            }
            finally { Release(sampler); }
        }

        public bool LayoutChanged => _size != _root.rect.size;
        public void ConfirmExit(bool show) => _shade.gameObject.SetActive(show);

        public void Layout()
        {
            _size = _root.rect.size;
            float w = _size.x, h = _size.y;
            float scale = Mathf.Min(w / 1080, h / 1440);
            _header.localScale = _footer.localScale = _dialog.localScale = Vector3.one * scale;
            _header.anchoredPosition = new Vector2((w - 1080 * scale) / 2, 0);
            _footer.anchoredPosition = new Vector2((w - 1080 * scale) / 2, -(h - 326 * scale));
            _shade.sizeDelta = _size;
            _dialog.anchoredPosition = new Vector2((w - 912 * scale) / 2, -(h - 456 * scale) / 2);
            float stage = Mathf.Min(w / 360, (h - 650 * scale) / 380);
            _world.localScale = Vector3.one * stage;
            float cover = Mathf.Max(w / 360, (h - 456 * scale) / 640);
            // Keep the distant spires below the header on tablets while still covering the arena.
            float top = Mathf.Max((h - 640 * cover) / 2, 232 * scale - 114 * cover);
            Place(_map.rectTransform, (w - 360 * cover) / 2, Mathf.Min(top, 216 * scale), 360 * cover, 640 * cover);
        }

        public void Draw(RaidRun run, float intro, float outro)
        {
            if (LayoutChanged) Layout();
            int tick = run.Clock;
            float second = tick / (float)RaidRun.Rate;
            float shake = intro < 0 ? (intro + .55f) * 60 : tick - run.ShakeAt + outro * 60;
            float force = shake >= 0 && shake < 13 && GamePresentationSettings.ScreenShake && !_low ?
                (run.LightShake ? 1f : 2.8f) * (1f - shake / 13) : 0;
            _world.anchoredPosition = new Vector2(Mathf.Cos(shake * 1.47f), Mathf.Sin(shake * 1.24f))
                * (force * _world.localScale.x);
            _ground.Begin();
            _front.Begin();
            _textCount = 0;
            var pose = Dragon(second, intro, outro, run.Result.Wiped);
            Crop(_body, _dragon[pose.sheet], pose.x, pose.y, pose.w, pose.h, pose.left, pose.top);
            _body.color = tick - run.DragonHitAt <= 3 && outro == 0 && !_low ?
                new Color32(255, 215, 192, 255) : Color.white;
            _dragonFx.enabled = pose.fxSheet >= 0;
            if (_dragonFx.enabled)
                Crop(_dragonFx, _fire[pose.fxSheet], pose.fxX, pose.fxY, pose.fxW, pose.fxH, pose.fxLeft, pose.fxTop);
            DrawDragonShadow(pose, intro, run.Result.Wiped ? 0 : outro);
            DrawHazards(run, intro, outro);
            foreach (var unit in run.Party) Soldier(run, unit, intro, outro);
            DrawSpells(run, outro);
            // Keep the five-label budget and the original order of effects on low-end phones.
            _reservedHits = 0;
            if (_low && _damageText)
                foreach (var effect in run.Effects)
                    if (effect.Cue is RaidCue.Claw or RaidCue.Breath or RaidCue.Eruption &&
                        ((run.Clock - effect.Time) / 60f + outro) * 60 < effect.Life)
                        _reservedHits++;
            foreach (var effect in run.Effects) DrawEffect(run, effect, outro);
            _ground.End();
            _front.End();
            for (int i = _textCount; i < _floating.Count; i++) _floating[i].enabled = false;
            Hud(run);
        }

        private void Crop(RawImage sheet, Texture2D page, int x, int y, int w, int h, int left, int top)
        {
            sheet.texture = page;
            sheet.uvRect = new Rect(x / (float)page.width, 1 - (y + h) / (float)page.height, w / (float)page.width, h / (float)page.height);
            Place(sheet.rectTransform, 270 + left, 425 - top, w * _atlas.scale, h * _atlas.scale);
        }

        private void DrawDragonShadow(Frame pose, float intro, float flight)
        {
            // Keep the rear feet planted while the nearer claw sweeps across the court.
            float weight = Mathf.Clamp01(Mathf.Min((intro + 1.2f) / .65f, (1.45f - flight) / .65f));
            Mark(_ground, Stamp.Disc, new Vector2(264, 417), 216 * weight, 42 * weight, new Color32(19, 8, 17, 107));
            float contact = Mathf.Clamp01(Mathf.Min((intro + .65f) * 10, (.8f - flight) * 8));
            var shade = Fade(new Color32(19, 8, 17, 119), contact);
            Mark(_ground, Stamp.Disc, new Vector2(171, 407), 78, 11, shade);
            Mark(_ground, Stamp.Disc, new Vector2(338, 424), 74, 11, shade);
            Mark(_ground, Stamp.Disc, new Vector2(270 + pose.clawX + 29, 425), 76, 12,
                Fade(shade, 1 - (pose.clawY - 3) / 58f));
        }

        private Frame Dragon(float seconds, float intro, float outro, bool wiped)
        {
            if (outro > 0 && !wiped) return _atlas.At("exit", outro * _atlas.fps);
            if (intro < 0) return _atlas.At("land", (intro + 1.2f) * 20);
            float idleStart = 0, idleEnd = RaidRun.Limit / (float)RaidRun.Rate;

            // Each attack starts and ends in the same rest pose. Fit whole wing beats between them.
            void Reserve(float begin, float end)
            {
                if (end <= seconds) idleStart = Mathf.Max(idleStart, end);
                if (begin > seconds) idleEnd = Mathf.Min(idleEnd, begin);
            }

            Frame Attack(string id, float frame, int length)
            {
                if (!wiped || outro <= 0) return _atlas.At(id, frame);
                // After a lethal hit the combat clock stops. Recover before the victory roar.
                const float recovery = .55f;
                return outro < recovery
                    ? _atlas.At(id, Mathf.Lerp(frame, length, outro / recovery))
                    : _atlas.At("roar", 28 * (outro - recovery) / (CrownRaidBattle.WipeOutro - recovery));
            }

            foreach (int start in RaidRun.Claws)
            {
                float f = 13 + (seconds - start) * _atlas.fps;
                if (f >= 0 && f < 24) return Attack("slash", f, 24);
                Reserve(start - 13f / _atlas.fps, start + 11f / _atlas.fps);
            }
            foreach (int start in RaidRun.Breaths)
            {
                float delta = seconds - start;
                float f = delta > 2.5f ? 35 + (delta - 2.5f) * _atlas.fps : 15 + delta * (delta < 0 ? 10 : 8);
                if (f >= 0 && f < 44) return Attack("breath", f, 44);
                Reserve(start - 1.5f, start + 2.5f + 9f / _atlas.fps);
            }
            if (wiped && outro > 0) return _atlas.At("roar", 28 * outro / CrownRaidBattle.WipeOutro);
            foreach (int start in RaidRun.Eruptions)
            {
                // The 48 s breath overlaps the next warning. Play the full roar in the remaining time.
                float begin = Mathf.Max(idleStart, start - RaidRun.LavaWarning / (float)RaidRun.Rate);
                if (seconds >= begin && seconds < start)
                    return _atlas.At("roar", 28 * (seconds - begin) / (start - begin));
                Reserve(begin, start);
            }
            float span = idleEnd - idleStart;
            if (span < 24f / _atlas.fps)
                return _atlas.At("idle", Mathf.Min(seconds - idleStart, idleEnd - seconds) * _atlas.fps);
            float beats = Mathf.Round(span * _atlas.fps / 32);
            return _atlas.At("idle", 32 * beats * (seconds - idleStart) / span % 32);
        }

        private void Soldier(RaidRun run, RaidRun.Soldier unit, float intro, float outro)
        {
            var card = _cards[unit.Index];
            var job = unit.Member.Job;
            int state = (int)unit.Motion;
            var sprite = job.jobSprite;
            float age = (run.Clock - unit.MotionAt) / (float)RaidRun.Rate + outro;
            if (intro < 0) age = 1.2f + intro;
            if (card.Frames[state] != null)
            {
                float t = unit.MotionDuration > 0 ? age * RaidRun.Rate / unit.MotionDuration :
                    age / Mathf.Max(.01f, card.Seconds[state]);
                if (state <= 1) t = Mathf.Repeat(t + unit.Index * .25f, 1);
                var frames = card.Frames[state];
                var frame = frames[Mathf.Min(frames.Length - 1, Mathf.FloorToInt(t * frames.Length))];
                if (frame) sprite = frame;
            }
            Vector2 pos = unit.Position;
            pos.x = Mathf.Round(pos.x);
            pos.y = Mathf.Round(pos.y);
            int order = 0;
            foreach (var other in run.Party)
                if (other.Position.y < unit.Position.y || (other.Position.y == unit.Position.y && other.Index < unit.Index))
                    order++;
            if (card.Root.GetSiblingIndex() != order) card.Root.SetSiblingIndex(order);
            Mark(_ground, Stamp.Disc, pos, 28, 8, new Color32(20, 8, 20, 155));
            if (sprite)
            {
                float factor = RaidRun.Unit / sprite.pixelsPerUnit;
                Place(card.Body.rectTransform, Mathf.Round(pos.x - sprite.pivot.x * factor),
                    Mathf.Round(pos.y + job.vfxFootY * RaidRun.Unit - (sprite.rect.height - sprite.pivot.y) * factor),
                    sprite.rect.width * factor, sprite.rect.height * factor);
                card.Body.sprite = sprite;
                card.Body.enabled = true;
                card.Body.color = !unit.Alive ? new Color(.7f, .65f, .6f, .58f) :
                    unit.FlashUntil > run.Clock ? new Color(1, .55f, .48f) : Color.white;
            }
            if (unit.Alive)
            {
                var head = pos - new Vector2(0, (job.vfxHeadY - job.vfxFootY) * RaidRun.Unit + 5);
                // A lower lane's marker must not mask the face of the soldier just above it.
                foreach (var other in run.Party)
                {
                    if (other == unit || !other.Alive || other.Position.y >= pos.y) continue;
                    if (Mathf.Abs(other.Position.x - head.x) < 16 && Mathf.Abs(other.Position.y - head.y) < 28)
                    {
                        head.x += other.Position.x >= head.x ? -20 : 20;
                        head.y += 8;
                        break;
                    }
                }
                if (run.Target == unit.Index)
                {
                    Mark(_front, Stamp.Point, head - new Vector2(0, 6), 16, 12, Ink);
                    Mark(_front, Stamp.Point, head - new Vector2(0, 6), 12, 9, Blood);
                }
                else if (run.Taunt == unit.Index)
                {
                    Mark(_front, Stamp.Disc, head - new Vector2(0, 5), 14, 14, Ink);
                    _front.Add(_catalog.iconSkillShield, head - new Vector2(0, 5), 12, 12, Color.white);
                }
                if (unit.Shield > 0)
                {
                    Mark(_front, Stamp.Ring, pos - new Vector2(0, 17), 38, 41, new Color32(162, 238, 255, 164));
                    Mark(_ground, Stamp.Disc, pos, 37, 11, new Color32(91, 184, 238, 122));
                }
                if (unit.Motion == RaidMove.Run && !_low)
                {
                    float t = age * 5 % 1;
                    Mark(_ground, Stamp.Disc, pos + new Vector2(-6 - t * 8, -t * 2), 5 + t * 7, 4,
                        Fade(UguiTheme.InfoSurface, .4f * (1 - t)));
                }
            }

            if (card.LastHp != unit.Hp)
            {
                card.LastHp = unit.Hp;
                card.Portrait.color = unit.Alive ? Color.white : Color.gray;
                card.Status.text = unit.Alive ? NumberNotation.Format(unit.Hp) + " / " + NumberNotation.Format(unit.Member.Health) : "전투 불능";
                card.Status.color = unit.Alive ? Life : Blood;
            }
            double max = Math.Max(unit.Member.Health, (double)unit.Hp + unit.Shield);
            card.Life.fillAmount = (float)(unit.Hp / max);
            card.White.fillAmount = (float)(unit.Shield / max);
            card.White.rectTransform.anchoredPosition = new Vector2(16 + 305 * card.Life.fillAmount, -121);
            int cooldown = unit.Special != null ? RaidRun.Ticks(unit.Special.baseCooldown) : unit.Cooldown;
            int ready = unit.Special != null ? unit.SkillAt : unit.AttackAt;
            card.Ability.fillAmount = unit.Alive ? 1f - (ready - run.Clock) / (float)cooldown : 0;
        }

        private void Hud(RaidRun run)
        {
            int left = Mathf.CeilToInt((RaidRun.Limit - run.Clock) / (float)RaidRun.Rate);
            if (left != _lastSecond)
            {
                _lastSecond = left;
                _timer.text = left == 60 ? "01:00" : "00:" + left.ToString("00");
                _timer.color = _bar.color = left <= 10 ? Blood : Gold;
            }
            _bar.fillAmount = 1f - run.Clock / (float)RaidRun.Limit;
            if (_total != run.Result.Damage)
            {
                _total = run.Result.Damage;
                _score.text = _total.ToString("N0");
            }
            if (_dpsTick != (run.Over ? -2 : run.Clock / 12))
            {
                _dpsTick = run.Over ? -2 : run.Clock / 12;
                _dps.text = NumberNotation.Format(run.Over ? run.Result.Dps :
                    KingdomIdle.Balance.BalanceMath.Round(_total / 60m));
            }
            for (int i = 0; i < run.Tower.Length; i++)
            {
                var cast = run.Tower[i];
                int remaining = cast.Ready - run.Clock;
                _towerShade[i].fillAmount = remaining / (float)cast.Spell.Interval;
                int count = Mathf.CeilToInt(remaining / 60f);
                if (count > 0) _towerTime[i].SetText("{0}", count);
                else _towerTime[i].text = "";
            }
        }

        private static void Release(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }

        public void Dispose()
        {
            foreach (var shape in _shapes) Release(shape);
            Release(_pixels);
            Release(_digits);
        }
    }
}
