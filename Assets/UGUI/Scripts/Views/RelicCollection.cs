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
        private RectTransform _collection;
        private readonly RawImage[] _icons = new RawImage[SheetRows];
        private readonly int[] _rows = new int[SheetRows];
        private int _frame = -1;
        private TMP_Text _detail;
        private int _selected;
        private Image _selectedBorder;
        private RealmStateDTO _shown;
        private int _shownSlots;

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
            // A return preset can be applied over the open collection. Ordinary hunt
            // saves also replace the DTO, so repaint only when the display changes.
            if (_shown != null && !_saving && !RealmProgression.IsBusy &&
                RealmProgression.Current is { Version: >= 3 } latest && latest != _shown)
            {
                if (_shownSlots != RealmProgression.RelicSlots || latest.NextSequence != _shown.NextSequence ||
                    !latest.EquippedRelics.AsSpan().SequenceEqual(_shown.EquippedRelics))
                    DrawCollection();
                else _shown = latest;
            }
            int frame = GamePresentationSettings.LowSpec ? 0 : (int)(Time.unscaledTime * 8) % 16;
            SetFrame(frame);
        }

        internal void SetFrame(int frame)
        {
            if (_frame == frame) return;
            _frame = frame;
            for (int i = 0; i < _icons.Length; i++)
                if (_icons[i] != null) _icons[i].uvRect = Cell(_rows[i], frame);
        }

        private const int SheetRows = 15;

        internal static Rect Cell(int row, int frame)
        {
            int column = (row is 5 or 14 ? frame / 2 : frame) % 8;
            return new Rect(column / 8f, (SheetRows - 1 - row) / (float)SheetRows, .125f, 1f / SheetRows);
        }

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

        private bool _passive;
        private bool _saving;

        private static string Status(RealmStateDTO state, int id, int slots)
        {
            if (RealmProgression.Passive(id)) return "상시 적용";
            int slot=Array.IndexOf(state.EquippedRelics,id);
            if (slot>=0) return $"{slot+1}번 장착";
            return slots==0 ? "3-5 해금" : "미장착";
        }

        private void DrawModern(RectTransform root, Texture sheet, RealmStateDTO r)
        {
            const int pool = RealmProgression.Crown;
            int remaining = pool - Enumerable.Range(0,pool).Count(i => (r.DrawnMask & 1 << i) != 0);
            int slots = RealmProgression.RelicSlots;
            _shown=r;
            _shownSlots=slots;
            TimeMoteIcon.Attach(Box(root,"Essence",.026f,.007f,.101f,.066f,Color.clear));
            Label(root,$"시간의 티끌  {r.Essence:N0}",.14f,.006f,.48f,.067f,35,ActionGold,TextAlignmentOptions.Left);
            ButtonAt(root,"귀환 프리셋",.636f,.008f,.33f,.064f,()=>RealmLoadoutPanel.Show(false));
            void Tab(bool passive)
            {
                if (_passive == passive || _saving) return;
                _passive = passive;
                _selected = passive ? 6 : 0;
                DrawCollection();
            }
            string equipped=slots==0 ? "3-5 해금" : $"장착 {r.EquippedRelics.Count(v=>v>=0)}/{slots}";
            ButtonAt(root,$"액티브  ·  {equipped}",.027f,.088f,.465f,.069f,()=>Tab(false),!_passive);
            ButtonAt(root,"패시브  ·  상시 적용",.506f,.088f,.465f,.069f,()=>Tab(true),_passive);
            var info = Frame(root,"Description",.027f,.55f,.944f,.207f,Bronze,InfoSurface,4);
            var name = Label(info,"",.028f,.03f,.637f,.257f,35,InfoInk,TextAlignmentOptions.Left);
            var chance = Label(info,"",.674f,.03f,.294f,.257f,25,InfoMuted,TextAlignmentOptions.Right);
            _detail = Label(info,"",.028f,.279f,.944f,.231f,31,RoyalBlue,TextAlignmentOptions.Left);
            var extra = Label(info,"",.028f,.51f,.944f,.194f,26,InfoInk,TextAlignmentOptions.Left);
            Box(info,"Rule",.028f,.719f,.944f,.008f,Bronze);
            var lore = Label(info,"",.028f,.734f,.944f,.23f,27,InfoMuted,TextAlignmentOptions.Left);
            var action=Box(root,"Action",.027f,.771f,.944f,.059f,Color.clear);
            int pos=0;
            _selectedBorder=null;
            for (int i=0;i<r.Relics.Length;i++)
            {
                if (_passive!=RealmProgression.Passive(i)) continue;
                int id=i, owned=r.Relics[id], slot=Array.IndexOf(r.EquippedRelics,id);
                var tile=Frame(root,RealmProgression.RelicNames[id],.027f+pos%4*.239f,.176f+pos/4*.183f,
                    .227f,.172f,RusticSurface,RusticPanel,4);
                var button=tile.gameObject.AddComponent<Button>();
                button.targetGraphic=tile.GetComponent<Image>();
                button.targetGraphic.raycastTarget=true;
                AddIcon(Box(tile,"Icon",.11f,.02f,.78f,.694f,Color.clear),sheet,pos++,id,owned>0);
                Label(Box(tile,"Name",0,.736f,1,.264f,RusticBarDeep),RealmProgression.RelicNames[id],
                    .015f,0,.97f,1,27,owned>0 ? Parchment : NavMuted);
                if(slot>=0)
                    Label(Box(tile,"Equipped",.017f,.018f,.238f,.215f,ActionGold),$"{slot+1}",0,0,1,1,27,InfoInk);
                void Select()
                {
                    if(_saving) return;
                    _selected=id;
                    if(_selectedBorder!=null)
                    {
                        _selectedBorder.color=RusticSurface;
                        _selectedBorder.transform.GetChild(0).GetComponent<Image>().color=RusticPanel;
                    }
                    _selectedBorder=tile.parent.GetComponent<Image>();
                    _selectedBorder.color=BronzeLight;
                    button.targetGraphic.color=RoyalBlue;
                    bool special=id==RealmProgression.Crown;
                    name.text=RealmProgression.RelicNames[id]+(owned==0 ? "   미보유" : $"   Lv. {owned}");
                    chance.text=special ? "레이드 전용" : (r.DrawnMask & (1<<id))==0 ? $"다음 뽑기  1/{remaining}" : "이미 뽑은 유물";
                    string Stage(int n)=>RealmProgression.StageName(RealmProgression.Starts[n]);
                    _detail.text=special ? $"환생 시작 지점    {Stage(owned)}" + (owned<3 ? $"  →  {Stage(owned+1)}" : "  ·  최고 단계") :
                        $"{RealmProgression.Effects[id]}    {Pct(id,owned)}  →  {Pct(id,owned+1)}";
                    extra.text=id switch
                    {
                        RealmProgression.Crown => RealmLoadoutPanel.CrownProgress(),
                        RealmProgression.Pick => $"2-5 완료 후 재접속 루비   시간당 {(owned==0?0:1+4m*owned/(owned+3m)):0.##} → {1+4m*(owned+1)/(owned+4m):0.##}개",
                        8 or 9 or RealmProgression.Cart => "직전 회차의 최고 지점까지 적용됩니다.",
                        _ when _passive => owned==0 ? "획득하면 장착하지 않아도 효과를 받습니다." : "장착하지 않아도 효과를 받습니다.",
                        _ when owned==0 => "획득한 뒤 장착하면 효과를 받습니다.",
                        _ when slot>=0 => $"{slot+1}번 칸에 장착 중  ·  한 번 더 뽑으면 효과가 오릅니다.",
                        _ => "장착해야 왕국군에 적용됩니다."
                    };
                    lore.text=RealmProgression.Lore[id];
                    for (int j=action.childCount-1;j>=0;j--)
                    {
                        var old=action.GetChild(j).gameObject;
                        old.SetActive(false);
                        Destroy(old);
                    }
                    if (_passive)
                        Label(action,special ? "잿빛 왕관 레이드에서만 얻습니다." : "같은 유물을 뽑으면 레벨이 오릅니다.",0,0,1,1,27,Parchment);
                    else
                    {
                        int empty=Array.IndexOf(r.EquippedRelics,-1);
                        bool full=slot<0 && (empty<0 || empty>=slots);
                        string hint=slots==3 ? "장착 칸 3개 모두 개방" : $"{slots+3}-5에 {slots+1}번째 칸 개방";
                        Label(action,hint,0,0,.605f,1,27,Parchment,TextAlignmentOptions.Left);
                        ButtonAt(action,slot>=0 ? "해제" : owned==0 ? "미보유" : slots==0 ? "잠김" : full ? "교체" : "장착",.64f,0,.36f,1,()=>
                        {
                            if (slot>=0) Equip(r,slot,-1);
                            else if (!full) Equip(r,empty,id);
                            else
                            {
                                var swap=Open("교체할 유물",.46f);
                                for (int j=0;j<slots;j++)
                                {
                                    int k=j;
                                    ButtonAt(swap.Body,$"{k+1}번  ·  {RealmProgression.RelicNames[r.EquippedRelics[k]]}",.065f,.165f+k*.267f,.87f,.22f,
                                        ()=>{swap.Close(); Equip(r,k,id);});
                                }
                            }
                        },slot<0,owned>0 && slots>0);
                    }
                }
                button.onClick.AddListener(Select);
                if(id==_selected) Select();
            }
            string poolHint=remaining==pool ? $"유물 {pool}종을 모두 뽑을 때까지 중복 없이 나옵니다." :
                $"{remaining}종 남음  ·  모두 뽑으면 {pool}종이 다시 나옵니다.";
            Label(root,poolHint,.026f,.833f,.947f,.051f,26,NavMuted);
            for (int i=0;i<2;i++)
            {
                int count=i==0?1:10;
                var pending=LocalProgression.State.PendingRealm;
                bool retry=pending?.Kind==RealmProgression.Draw && pending.Count==count;
                ButtonAt(root,retry?"뽑기 결과 확인":$"{count}회 뽑기  ·  티끌 {count*10}개",.027f+i*.48f,.892f,.465f,.088f,()=>Buy(count),
                    i==1,retry || pending==null && r.Essence>=count*10);
            }
        }

        private void Equip(RealmStateDTO displayed, int slot, int id)
        {
            if (_saving) return;
            var current=RealmProgression.Current;
            if (current == null) return;
            if (slot<0 || slot>=RealmProgression.RelicSlots || !displayed.EquippedRelics.AsSpan().SequenceEqual(current.EquippedRelics))
            {
                UIManager.Instance.ShowToast("장착한 유물이 바뀌었습니다. 다시 선택해 주세요.");
                DrawCollection();
                return;
            }
            var next=current.EquippedRelics.ToArray();
            next[slot]=id;
            _saving=true;
            void Finish(RealmStateDTO value,string error)
            {
                _saving=false;
                if (value==null) UIManager.Instance.ShowToast(error);
                if (this!=null && isActiveAndEnabled) DrawCollection();
            }
            if(!RealmProgression.Begin(RealmProgression.EquipRelics,0,0,Finish,new RealmIntent{EquippedRelics=next}))
                Finish(null,"메인 전투 중에 다시 시도해 주세요.");
        }

        private void DrawCollection()
        {
            var s = LocalProgression.State;
            var r = s.Realm;
            if (r == null) return;
            if (_collection != null)
            {
                _collection.gameObject.SetActive(false);
                Destroy(_collection.gameObject);
            }
            var root = _collection = Box(_content,"Collection",0,.082f,1,.918f,Color.clear);
            _frame = -1;
            var sheet = Resources.Load<Texture2D>("Realm/KingdomRelics");
            if (r.Version>=3) { DrawModern(root,sheet,r); return; }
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
            int slots = r.Version>=3 ? RealmProgression.RelicSlots : 0;
            string hint = r.Version<3 ? "환생해도 유물의 효과는 남습니다." :
                slots==0 ? "3-5에 도착하면 액티브 유물을 장착할 수 있습니다." :
                "패시브는 바로 적용되고, 액티브는 장착해야 합니다.";
            Label(root,single ? RealmProgression.Lore[ids[0]] : hint,.03f,.087f,.94f,.07f,31,Parchment);
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i], n = r.LastDraw.Count(x => x == id), total = r.Relics[id];
                var card = Frame(root,"Relic",single?.16f:.028f+i%2*.48f,single?.18f:.165f+i/2*.138f,
                    single?.68f:.463f,single?.64f:.13f,Bronze,InfoSurface,2);
                if (r.Version>=3)
                {
                    bool applied=RealmProgression.Passive(id) || Array.IndexOf(r.EquippedRelics,id)>=0;
                    var art=Box(card,"ArtPanel",0,0,single?1:.33f,single?.52f:1,RusticPanel);
                    view.AddIcon(Box(art,"Icon",.03f,.02f,.94f,.72f,Color.clear),sheet,i,id,true);
                    var status=Box(art,"Status",0,.76f,1,.24f,applied ? RoyalBlue : RusticSurface);
                    Label(status,Status(r,id,slots),.02f,0,.96f,1,single?32:25,applied ? Parchment : ActionGold);
                    var copy=Box(card,"Stats",single?.02f:.35f,single?.53f:0,single?.96f:.63f,single?.46f:1,Color.clear);
                    Label(copy,$"{RealmProgression.RelicNames[id]} ×{n}",0,.018f,1,.335f,single?38:32,InfoInk);
                    Label(copy,RealmProgression.Effects[id],0,.353f,1,.272f,single?31:26,InfoMuted);
                    Label(copy,$"{Pct(id,total-n)}  →  {Pct(id,total)}",0,.625f,1,.343f,single?35:30,RoyalBlue);
                    continue;
                }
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
