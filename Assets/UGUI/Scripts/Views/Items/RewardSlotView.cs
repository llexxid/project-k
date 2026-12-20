using System;
using KingdomIdle.Rewards;
using TMPro;
using UnityEngine;

namespace KingdomIdle.UGUI
{
    /// <summary>재화·장비 보상 슬롯의 표시와 클릭 전달만 담당한다. 수령 정책은 소유 화면에서 결정한다.</summary>
    public sealed class RewardSlotView : MonoBehaviour
    {
        public UnityEngine.UI.Button button;
        public UnityEngine.UI.Image icon, frame, check;
        public TMP_Text quantity, day;

        public void Bind(RewardGrant reward, Action clicked, int dayNumber = 0, bool available = false, bool claimed = false)
        {
            icon.sprite = reward == null ? null : RewardPresentation.Icon(reward);
            icon.enabled = icon.sprite != null;
            icon.color = dayNumber == 0 || available ? Color.white : new Color(.55f, .55f, .55f);
            quantity.text = reward == null ? "" : NumberNotation.Format(reward.Amount);
            quantity.color = dayNumber == 0 || available ? UguiTheme.Parchment : UguiTheme.TextTertiary;
            frame.color = available ? UguiTheme.AccentGoldStrong : RewardPresentation.Frame(reward);
            check.gameObject.SetActive(claimed);
            day.text = dayNumber > 0 ? dayNumber + "일차" : RewardPresentation.ResultLabel(reward);
            button.onClick.RemoveAllListeners();
            button.interactable = reward != null && clicked != null;
            button.onClick.AddListener(() => clicked?.Invoke());
        }

        internal void BindSummary(string label, Sprite sprite, long amount)
        {
            icon.sprite = sprite;
            icon.enabled = sprite != null;
            icon.color = Color.white;
            day.text = label;
            quantity.text = "+" + NumberNotation.Format(amount);
            quantity.color = UguiTheme.AccentGoldStrong;
            frame.color = UguiTheme.Bronze;
            check.gameObject.SetActive(false);
            button.onClick.RemoveAllListeners();
            button.transition = UnityEngine.UI.Selectable.Transition.None;
            button.interactable = false;
        }
    }

    internal static class RewardPresentation
    {
        internal static Color Frame(RewardGrant reward)
        {
            var data = reward != null && reward.IsEquipment && EquipmentManager.Instance != null ? EquipmentManager.Instance.GetData(reward.EquipmentId) : null;
            return data != null ? UguiTheme.RarityColor(data.rarity) : UguiTheme.Bronze;
        }
        internal static string ResultLabel(RewardGrant reward) => reward?.Disposition switch
        {
            Protocol.Message.Dto.EquipmentDisposition.Pending => "대기 보관",
            Protocol.Message.Dto.EquipmentDisposition.Reserve => "예비 보관",
            Protocol.Message.Dto.EquipmentDisposition.Mail => "우편 보관",
            Protocol.Message.Dto.EquipmentDisposition.AutoDismantled => "자동 분해",
            _ => ""
        };
        // 서버 보상(출석판·우편)의 장비는 클라이언트 장비 카탈로그로 이름·아이콘을 찾는다. 없으면 기본 표기.
        internal static string Name(RewardGrant reward)
        {
            if (reward == null) return "";
            if (!reward.IsEquipment) return Name(reward.Currency);
            var data = EquipmentManager.Instance != null ? EquipmentManager.Instance.GetData(reward.EquipmentId) : null;
            return data != null ? data.DisplayName : $"장비 {reward.EquipmentId}";
        }
        internal static string Description(RewardGrant reward)
        {
            if (reward == null) return "";
            string description = reward.IsEquipment
                ? EquipmentManager.IsInstanceInventory ? "장비 보관함에 들어갑니다. 초과 장비는 우편으로 보관합니다."
                    : "장비 보관함에 들어갑니다. 보관함이 가득 차면 대기함이나 예비 보관으로 갑니다."
                : Description(reward.Currency);
            return reward.Disposition switch
            {
                Protocol.Message.Dto.EquipmentDisposition.Inventory => "장비 보관함에 보관했습니다.",
                Protocol.Message.Dto.EquipmentDisposition.Pending => "대기 보관함에 보관했습니다.",
                Protocol.Message.Dto.EquipmentDisposition.Reserve => "예비 보관함에 보관했습니다.",
                Protocol.Message.Dto.EquipmentDisposition.Mail => "우편으로 보관했습니다. 보관함에 빈 칸을 만든 뒤 받아 주세요.",
                Protocol.Message.Dto.EquipmentDisposition.AutoDismantled => $"장비 자동 분해로 강화석 {NumberNotation.Format(reward.Amount)}개를 획득했습니다.",
                _ => description
            };
        }
        internal static Sprite Icon(RewardGrant reward, UIViewCatalog catalog = null)
        {
            if (reward == null) return null;
            if (!reward.IsEquipment) return Icon(reward.Currency, catalog);
            var data = EquipmentManager.Instance != null ? EquipmentManager.Instance.GetData(reward.EquipmentId) : null;
            if (data != null && data.icon != null) return data.icon;
            var cat = catalog != null ? catalog : UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            return cat != null ? cat.iconChest : null;
        }
        internal static string Name(eCurrency currency) => currency switch
        {
            eCurrency.Gold => "골드", eCurrency.AncientCoin => "고대주화",
            eCurrency.ExperienceBook => "경험의 서",
            eCurrency.ClassFragment => "전직 파편", eCurrency.ArcaneKnowledge => "비전지식",
            eCurrency.Ruby => "루비", eCurrency.EquipmentStone => "강화석",
            eCurrency.KingdomSupply => "왕국 보급품", eCurrency.TrainingTome => "훈련서",
            eCurrency.EquipmentTicket => "장비 뽑기권", eCurrency.MageTicket => "마탑 뽑기권",
            _ => currency.ToString()
        };
        internal static string GachaCost(Gacha.GachaManager manager, Gacha.GachaTableSO table, int count)
        {
            if (manager == null || table == null) return "-";
            if (manager.IsEquipmentInventoryFull(table)) return "장비 보관함 가득 참";
            int coins = manager.GetTotalCost(table, count), tickets = manager.GetTicketCost(table, count);
            if (coins < 0) return "-";
            if (tickets == 0) return $"{NumberNotation.Format(coins)} 고대주화";
            return coins == 0 ? $"뽑기권 {tickets}장" : $"뽑기권 {tickets}장 + {NumberNotation.Format(coins)} 주화";
        }
        internal static Sprite Icon(eCurrency currency, UIViewCatalog catalog = null)
        {
            var cat = catalog != null ? catalog : UIManager.Instance != null ? UIManager.Instance.Catalog : null;
            if (cat == null) return null;
            return currency switch
            {
                eCurrency.Gold => cat.iconCoin, eCurrency.AncientCoin => cat.iconAncientCoin,
                eCurrency.ExperienceBook => cat.iconExperienceBook,
                eCurrency.ClassFragment => cat.iconFragment, eCurrency.ArcaneKnowledge => cat.iconArcane,
                eCurrency.EquipmentStone => cat.iconEquipmentStone,
                eCurrency.EquipmentTicket => cat.iconChest, eCurrency.MageTicket => cat.iconSkillWand,
                _ => cat.iconGem
            };
        }
        internal static string Description(eCurrency currency) => currency switch
        {
            eCurrency.Gold => "왕국군의 공격력과 체력 강화에 사용합니다.",
            eCurrency.AncientCoin when Balance.RealmProgression.Modern => "새 직업을 열거나, 뽑기권이 부족할 때 장비·마탑 뽑기에 사용합니다.",
            eCurrency.AncientCoin => "장비·마탑 뽑기에서 뽑기권이 부족한 횟수에 사용합니다.",
            eCurrency.ExperienceBook => "새 직업을 열 때 고대주화 대신 1권을 먼저 사용합니다. 환생해도 남습니다.",
            eCurrency.ClassFragment => "새 직업을 여는 데 씁니다. 미사용 파편은 환생하면 사라지며, 이미 연 직업은 유지됩니다.",
            eCurrency.ArcaneKnowledge => "마탑 스킬 강화에 사용합니다.",
            eCurrency.Ruby => "육성에서 사냥 골드와 경험치 획득량을 높입니다. 환생하면 루비와 강화 단계가 사라집니다.",
            eCurrency.EquipmentStone => "장비 강화에 사용합니다.",
            eCurrency.KingdomSupply => "왕국 보급 재화입니다.",
            eCurrency.EquipmentTicket => "장비 뽑기에서 고대주화보다 먼저 사용합니다. 1장으로 1회 뽑습니다.",
            eCurrency.MageTicket => "마탑 뽑기에서 고대주화보다 먼저 사용합니다. 1장으로 1회 뽑습니다.",
            _ => "훈련 재화입니다."
        };
        internal static void Report(RewardResult result)
        {
            // Pending은 서버 요청을 보냈다는 뜻이다. 결과는 완료 이벤트에서 알린다.
            if (result.Succeeded || result.Status == RewardStatus.Pending) return;
            UIManager.Instance?.ShowToast(result.Status switch
            {
                RewardStatus.NotReady => "계정 정보를 준비하고 있습니다.",
                RewardStatus.NothingAvailable => "받을 보상이 없습니다.",
                RewardStatus.Stale => "보상 상태가 변경되었습니다. 다시 확인해 주세요.",
                RewardStatus.InvalidReward => "보상 정보 또는 보유 수량을 확인해 주세요.",
                _ => "저장하지 못했습니다. 다시 시도해 주세요."
            });
        }
    }
}
