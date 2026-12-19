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
            int frame = GamePresentationSettings.LowSpec ? 0 : (int)(Time.unscaledTime * 8) % 8;
            SetFrame(frame);
        }

        internal void SetFrame(int frame)
        {
            if (_frame == frame) return;
            _frame = frame;
            for (int i = 0; i < _icons.Length; i++)
                if (_icons[i] != null) _icons[i].uvRect = Cell(_rows[i],frame);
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
            Icon(Box(root,"Essence",.028f,.012f,.09f,.056f,Color.clear),Resources.Load<Texture2D>("Realm/RebirthEssence"),0,0,1,1);
            Label(root,$"환생 정수  {r.Essence:N0}",.134f,.008f,.43f,.063f,34,ActionGold,TextAlignmentOptions.Left);
            Label(root,$"이번 묶음  {12-remaining} / 12",.54f,.008f,.42f,.063f,31,Parchment,TextAlignmentOptions.Right);
            Label(root,$"남은 {remaining}종 중 하나를 같은 확률로 뽑습니다.  12종을 모으면 다시 섞습니다.",.03f,.072f,.94f,.046f,26,NavMuted);
            _detail = Label(root,"",.026f,.732f,.948f,.105f,30,ActionGold);
            _selectedBorder = null;
            for (int i=0; i<12; i++)
            {
                int id = i, owned = r.Relics[id];
                bool available = (r.DrawnMask & (1 << id)) == 0;
                var tile = Frame(root,RealmProgression.RelicNames[id],.026f+i%3*.319f,.126f+i/3*.151f,.309f,.144f,
                    Bronze,InfoSurface,4);
                var select = tile.gameObject.AddComponent<Button>();
                select.targetGraphic = tile.GetComponent<Image>();
                select.targetGraphic.raycastTarget = true;
                AddIcon(Box(tile,"Icon",.01f,.02f,.46f,.58f,Color.clear),sheet,i,id,owned>0);
                Label(tile,available ? $"1/{remaining}" : "획득",.46f,.045f,.51f,.26f,27,available?RoyalBlue:InfoMuted);
                Label(tile,owned>0 ? $"{owned}개" : "미보유",.46f,.29f,.51f,.26f,25,InfoMuted);
                Label(tile,RealmProgression.RelicNames[id],.02f,.565f,.96f,.215f,29,InfoInk);
                Label(tile,RealmProgression.Effects[id],.02f,.775f,.96f,.21f,23,RoyalBlue);
                void Select()
                {
                    _selected = id;
                    if (_selectedBorder != null) _selectedBorder.color = Bronze;
                    _selectedBorder = tile.parent.GetComponent<Image>();
                    _selectedBorder.color = ActionGold;
                    string when = id == 5 ? "회복의 성역 보유 시 적용" : id == 8 || id == 9 ? "직전 회차 최고 클리어까지 메인 사냥에 적용" : "획득 즉시 영구 적용";
                    _detail.text = $"{RealmProgression.RelicNames[id]}  ·  {RealmProgression.Effects[id]}  {Pct(id,owned)} → {Pct(id,owned+1)}\n{when}";
                }
                select.onClick.AddListener(Select);
                if (_selected == id) Select();
            }
            var pending = s.PendingRealm;
            for (int i=0; i<2; i++)
            {
                int count = i == 0 ? 1 : 10;
                bool retry = pending?.Kind == RealmProgression.Draw && pending.Count == count;
                ButtonAt(root,retry ? $"{count}회 결과 확인" : $"{count}회 뽑기   ·   정수 {count*10}개",
                    .026f+i*.482f,.854f,.466f,.112f,()=> Buy(RealmProgression.Draw,0,count),true,
                    retry || pending == null && r.Essence >= count*10);
            }
            if (pending != null && pending.Kind != RealmProgression.Draw)
                _detail.text = pending.Kind == RealmProgression.Train ? "루비 강화에서 이전 요청을 확인해 주세요." : "환생 결과를 먼저 확인해 주세요.";
        }

        internal static void Buy(int kind, int target, int count)
        {
            var ui = UIManager.Instance;
            if (RealmProgression.IsBusy) return;
            bool draw = kind == RealmProgression.Draw;
            var scope = ui.BeginRewardRequest(draw ? "realm-draw" : "realm-training", () => RealmProgression.IsBusy);
            void Finish(RealmStateDTO result, string message)
            {
                if (ui == null) return;
                ui.CompleteRewardRequest(scope, result != null && draw ? closed => Result(result,closed) : (Func<Action,GameObject>)null);
                if (_open != null && _open.isActiveAndEnabled) _open.DrawCollection();
                if (result == null) ui.ShowToast(message);
                else if (!draw) ui.ShowToast($"{RealmProgression.Training[target]} Lv. {result.Jobs[target]}");
            }
            if (!RealmProgression.Begin(kind,target,count,Finish))
                Finish(null,"메인 전장에서 정산과 이전 요청을 확인한 후 다시 시도해 주세요.");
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
            Label(root,"왕국군에 영구 적용됩니다.",.03f,.087f,.94f,.07f,31,Parchment);
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i], n = r.LastDraw.Count(x => x == id), total = r.Relics[id];
                var card = Frame(root,"Relic",single?.16f:.028f+i%2*.48f,single?.18f:.165f+i/2*.138f,
                    single?.68f:.463f,single?.58f:.13f,Bronze,InfoSurface);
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
