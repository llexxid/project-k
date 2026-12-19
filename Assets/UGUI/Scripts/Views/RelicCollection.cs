using System;
using System.Linq;
using KingdomIdle.Balance;
using Protocol.Message.Dto;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static KingdomIdle.UGUI.RealmPanel;
using static KingdomIdle.UGUI.UguiTheme;

namespace KingdomIdle.UGUI
{
    internal sealed class RelicCollection : MonoBehaviour
    {
        private static RelicCollection _open;
        private RectTransform _content;
        private readonly RawImage[] _icons = new RawImage[12];
        private readonly int[] _rows = new int[12];
        private int _frame = -1;
        private TMP_Text _detail;
        private int _selected;
        private Image _selectedBorder;

        internal static void Show()
        {
            if (_open != null && _open.isActiveAndEnabled) return;
            if (RealmProgression.Current == null || LocalProgression.State.ReincarnationCount < 1)
            {
                UIManager.Instance.ShowToast("첫 환생 후 유물을 뽑을 수 있습니다.");
                return;
            }
            var panel = Open("왕국의 유물", .86f);
            _open = panel.gameObject.AddComponent<RelicCollection>();
            _open._content = panel.Body;
            _open.DrawCollection();
        }

        private void Update()
        {
            int frame = GamePresentationSettings.LowSpec ? 0 : (int)(Time.unscaledTime * 8) % 16;
            SetFrame(frame);
        }

        internal void SetFrame(int frame)
        {
            if (_frame == frame) return;
            _frame = frame;
            for (int i = 0; i < _icons.Length; i++)
                if (_icons[i] != null) _icons[i].uvRect = Cell(_rows[i], _rows[i] == 5 ? frame / 2 : frame % 8);
        }

        private static Rect Cell(int row, int frame) => new(frame / 8f, (11-row) / 12f, .125f, 1/12f);

        internal static RawImage Icon(Transform parent, Texture texture, float x, float y, float w, float h)
        {
            var image = Box(parent, "Art", x,y,w,h,Color.clear).gameObject.AddComponent<RawImage>();
            image.texture = texture;
            image.raycastTarget = false;
            var ratio = image.gameObject.AddComponent<AspectRatioFitter>();
            ratio.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            ratio.aspectRatio = 1;
            // The outer holder keeps FitInParent from changing the slot's anchors.
            return image;
        }

        private void AddIcon(Transform parent, Texture sheet, int slot, int id, bool owned)
        {
            var image = Icon(parent,sheet,0,0,1,1);
            image.uvRect = Cell(id,0);
            if (!owned) image.color = new Color(.73f,.71f,.70f,.74f);
            _rows[slot] = id;
            _icons[slot] = image;
        }

        private static string Pct(int id, int count) => $"{RealmProgression.Bonus(id,count) * 100:0.##}%";

        private void DrawCollection()
        {
            var s = LocalProgression.State;
            var r = s.Realm;
            if (r == null) return;
            if (_content.childCount > 1)
            {
                var old = _content.Find("Collection");
                if (old != null) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            }
            var root = Box(_content,"Collection",0,.082f,1,.918f,Color.clear);
            var sheet = Resources.Load<Texture2D>("Realm/KingdomRelics");
            int remaining = 12 - Enumerable.Range(0,12).Count(i => (r.DrawnMask & (1 << i)) != 0);
            TimeMoteIcon.Attach(Box(root,"Essence",.024f,.006f,.096f,.065f,Color.clear));
            Label(root,$"시간의 티끌  {r.Essence:N0}",.13f,.005f,.48f,.068f,35,ActionGold,TextAlignmentOptions.Left);
            Label(root,$"획득   {12-remaining} / 12",.62f,.005f,.35f,.068f,30,Parchment,TextAlignmentOptions.Right);
            var info = Frame(root,"Description",.027f,.638f,.946f,.187f,Bronze,InfoSurface,3);
            var name = Label(info,"",.032f,.029f,.51f,.283f,36,InfoInk,TextAlignmentOptions.Left);
            var chance = Label(info,"",.53f,.029f,.435f,.283f,26,InfoMuted,TextAlignmentOptions.Right);
            _detail = Label(info,"",.032f,.31f,.94f,.285f,31,RoyalBlue,TextAlignmentOptions.Left);
            Box(info,"Rule",.032f,.637f,.936f,.009f,Bronze);
            var lore = Label(info,"",.032f,.68f,.94f,.245f,27,InfoMuted,TextAlignmentOptions.Left);
            _selectedBorder = null;
            for (int i=0; i<12; i++)
            {
                int id = i, owned = r.Relics[id];
                bool available = (r.DrawnMask & (1 << id)) == 0;
                var tile = Frame(root,RealmProgression.RelicNames[id],.027f+i%4*.239f,.087f+i/4*.182f,.229f,.173f,
                    RusticSurface,RusticPanel,5);
                var select = tile.gameObject.AddComponent<Button>();
                select.targetGraphic = tile.GetComponent<Image>();
                select.targetGraphic.raycastTarget = true;
                AddIcon(Box(tile,"Icon",.075f,.008f,.85f,.756f,Color.clear),sheet,i,id,owned>0);
                Label(tile,RealmProgression.RelicNames[id],.025f,.748f,.95f,.21f,28,Parchment);
                void Select()
                {
                    _selected = id;
                    if (_selectedBorder != null)
                    {
                        _selectedBorder.color = RusticSurface;
                        _selectedBorder.transform.GetChild(0).GetComponent<Image>().color = RusticPanel;
                    }
                    _selectedBorder = tile.parent.GetComponent<Image>();
                    _selectedBorder.color = BronzeLight;
                    select.targetGraphic.color = RoyalBlue;
                    name.text = $"{RealmProgression.RelicNames[id]}   ×{owned:N0}";
                    chance.text = available ? $"다음 뽑기 확률   1/{remaining}" : "이미 뽑은 유물";
                    string effect = id switch
                    {
                        8 => "직전 최고 지점까지 사냥 골드",
                        9 => "직전 최고 지점까지 사냥 경험치",
                        _ => RealmProgression.Effects[id]
                    };
                    _detail.text = $"{effect}     +{Pct(id,owned)}  →  +{Pct(id,owned+1)}";
                    lore.text = RealmProgression.Lore[id];
                }
                select.onClick.AddListener(Select);
                if (_selected == id) Select();
            }
            Label(root,"12종을 모을 때까지 중복 없이 나옵니다. 환생해도 효과가 남습니다.",.027f,.827f,.946f,.049f,26,NavMuted);
            var pending = s.PendingRealm;
            for (int i=0; i<2; i++)
            {
                int count = i == 0 ? 1 : 10;
                bool retry = pending?.Kind == RealmProgression.Draw && pending.Count == count;
                ButtonAt(root,retry ? $"{count}회 결과 확인" : $"{count}회 뽑기   ·   티끌 {count*10}개",
                    .027f+i*.48f,.888f,.466f,.089f,()=> Buy(count),i == 1,
                    retry || pending == null && r.Essence >= count*10);
            }
            if (pending != null && pending.Kind != RealmProgression.Draw)
                _detail.text = "이전 요청을 먼저 확인해 주세요.";
        }

        private static void Buy(int count)
        {
            var ui = UIManager.Instance;
            if (RealmProgression.IsBusy) return;
            var scope = ui.BeginRewardRequest("realm-draw", () => RealmProgression.IsBusy);
            void Finish(RealmStateDTO result, string message)
            {
                if (ui == null) return;
                ui.CompleteRewardRequest(scope, result != null ? closed => Result(result,closed) : (Func<Action,GameObject>)null);
                if (_open != null && _open.isActiveAndEnabled) _open.DrawCollection();
                if (result == null) ui.ShowToast(message);
            }
            if (!RealmProgression.Begin(RealmProgression.Draw,0,count,Finish))
                Finish(null,"지금은 뽑을 수 없습니다. 메인에서 다시 시도해 주세요.");
        }

        internal static GameObject Result(RealmStateDTO r, Action closed)
        {
            var ids = r.LastDraw.Distinct().ToArray();
            bool single = ids.Length == 1;
            var panel = Open("유물 획득",single ? .52f : .83f,false);
            panel.Closed = closed;
            var view = panel.gameObject.AddComponent<RelicCollection>();
            var sheet = Resources.Load<Texture2D>("Realm/KingdomRelics");
            var root = panel.Body;
            Label(root,single ? RealmProgression.Lore[ids[0]] : "환생해도 유물의 효과는 남습니다.",.03f,.087f,.94f,.07f,31,Parchment);
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i], n = r.LastDraw.Count(x => x == id), total = r.Relics[id];
                var card = Frame(root,"Relic",single?.16f:.028f+i%2*.48f,single?.18f:.165f+i/2*.138f,
                    single?.68f:.463f,single?.64f:.13f,Bronze,InfoSurface,2);
                view.AddIcon(Box(card,"Icon",.02f,.04f,single?.96f:.34f,single?.51f:.9f,Color.clear),sheet,i,id,true);
                float x = single ? .02f : .36f, y = single ? .54f : .04f, h = single ? .143f : .30f;
                Label(card,$"{RealmProgression.RelicNames[id]} ×{n}",x,y,.98f-x,h,32,InfoInk);
                Label(card,RealmProgression.Effects[id],x,y+h,.98f-x,h,26,InfoMuted);
                Label(card,$"{Pct(id,total-n)} → {Pct(id,total)}",x,y+2*h,.98f-x,h,28,RoyalBlue);
            }
            ButtonAt(root,"확인",.23f,.865f,.54f,.108f,panel.Close,true);
            return panel.gameObject;
        }
    }
}
