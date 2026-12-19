#if UNITY_EDITOR || LOBBY_DEVICE_QA
using System;
using System.Collections.Generic;
using Reincarnation;
using Protocol.Message.Dto;
using Scripts.Core.Manager;
using Scripts.Core;

namespace KingdomIdle.Balance
{
    public static class ServerReincarnationAcceptance
    {
        public static object Run()
        {
            var checks = new List<string>();
            void Check(bool valid, string name)
            { if (!valid) throw new InvalidOperationException("Server reincarnation acceptance: " + name); checks.Add(name); }
            var state = new ProgressionState
            {
                MainStage = 0x200010001, CycleFrontierStage = 0x200040001,
                HighestMainClear = 0x20007000B, LastReincarnationUtc = LocalProgression.UtcNow - 601
            };
            Check(ReincarnationService.Eligibility(state) == eReincarnationFailureReason.None,
                "returning to 1-1 does not remove eligibility earned this cycle");
            int bosses = UserManager.CycleBossClears(Math.Max(state.MainStage, state.CycleFrontierStage));
            var preview = new ReincarnationPolicy().Evaluate(new ReincarnationState(0, 0), true, bosses);
            Check(bosses == 3 && preview.CanReincarnate && preview.LevelGain == 15,
                "preview uses three bosses from this cycle instead of current or permanent progress");
            Check(ReincarnationService.HasAdvancedSinceLastReincarnation(state), "first available reincarnation may notify");
            state.ReincarnationCount = 1;
            Check(!ReincarnationService.HasAdvancedSinceLastReincarnation(state), "an unknown historical frontier does not notify");
            state.LastReincarnationHighestStage = state.CycleFrontierStage;
            Check(!ReincarnationService.HasAdvancedSinceLastReincarnation(state), "tying the previous frontier does not notify");
            state.LastReincarnationHighestStage--;
            Check(ReincarnationService.HasAdvancedSinceLastReincarnation(state), "surpassing the previous frontier notifies even after retreat");
            state.CycleFrontierStage = state.MainStage;
            Check(ReincarnationService.Eligibility(state) == eReincarnationFailureReason.StageRequirementNotMet,
                "a new cycle cannot reuse permanent boss clears");
            state.MainStage = 0x200020001; state.CycleFrontierStage = 0;
            Check(ReincarnationService.Eligibility(state) == eReincarnationFailureReason.None,
                "legacy snapshots without a frontier retain current-stage eligibility");
            state.Realm = new RealmStateDTO
            {
                Version = 1, BestArmyLevel = 41, Relics = new int[12], Jobs = new int[6], NextSequence = 1, Essence = 120
            };
            Check(RealmProgression.Preview(state) == (2,98L,300L,10L), "first boss awards 300 XP and a single draw");
            state.CycleFrontierStage = 0x200040001;
            Check(RealmProgression.Preview(state) == (8,44L,900L,32L), "three bosses give 900 XP and 32 essence after retreat");
            state.ReincarnationLevel = 299;
            state.Realm.RebirthExp = 697;
            Check(RealmProgression.Preview(state) == (300,0L,1L,32L), "cap only credits one remaining XP");
            state.ReincarnationLevel = 300;
            state.Realm.RebirthExp = 0;
            Check(RealmProgression.Preview(state) == (300,0L,0L,32L) &&
                ReincarnationService.Eligibility(state) == eReincarnationFailureReason.None, "cap continues to award essence");
            var r = state.Realm;
            r.ReturnStage = 0x20002000B;
            r.DrawnMask = 2047;
            for (int id=0; id<11; id++) r.Relics[id] = 1;
            long remainder = 0;
            Check(BalanceMath.WithRemainder(10,0,ref remainder,RealmProgression.HuntGold(state,r.ReturnStage)) == 11 &&
                RealmProgression.HuntGold(state,0x200030001) == .04m &&
                RealmProgression.HuntGold(state,(long)eStage.GoldDungeon1_1) == 0, "return and main-only relic income match server");
            state.PendingRealm = new RealmIntent { Id="qa", Sequence=1, Kind=RealmProgression.Draw, Count=10, Cycle=state.ReincarnationCount };
            var response = new OnRealmActionResponseDTO
            {
                RequestId="qa", EconomyRevision=2, Currency=new CurrencyQueryDTO(0,0,0,0),
                Reincarnation=new ReincarnationStateDTO { Level=300, Count=state.ReincarnationCount, Realm=r.Copy() }
            };
            var next = response.Reincarnation.Realm;
            next.NextSequence = 2;
            next.LastRequestId = "qa";
            next.Essence -= 100;
            next.LastDraw = new[] {11,11,0,1,2,3,4,5,6,7};
            foreach (int id in next.LastDraw) next.Relics[id]++;
            next.DrawnMask = 2048+255;
            next.BestArmyLevel = 1;
            Check(!RealmProgression.ApplyAction(state,response) && state.Realm.BestArmyLevel==41, "draw cannot erase army history");
            next.BestArmyLevel = 41;
            response.Reincarnation.Level = 299;
            Check(!RealmProgression.ApplyAction(state,response) && state.ReincarnationLevel==300, "draw cannot lower permanent level");
            response.Reincarnation.Level = 300;
            response.Currency.AncientCoin = -1;
            Check(!RealmProgression.ApplyAction(state,response) && state.PendingRealm != null, "invalid wallet keeps original intent");
            response.Currency.AncientCoin = 0;
            var reset = state.DeepClone();
            reset.PendingRealm.Kind = RealmProgression.Rebirth;
            var reborn = new ReincarnationStateDTO { Level=300, Count=state.ReincarnationCount+1, Realm=r.Copy() };
            reborn.Realm.NextSequence++;
            reborn.Realm.LastRequestId="qa";
            reborn.Realm.Essence += 32;
            reborn.Realm.LastGainedEssence=32;
            Check(RealmProgression.Matches(reset,"qa",reborn), "cap rebirth retains permanent collection");
            reborn.Realm.DrawnMask=0;
            reborn.Realm.Relics=new int[12];
            Check(!RealmProgression.Matches(reset,"qa",reborn), "a valid but emptied collection is rejected");
            var draft = state.DeepClone();
            Check(RealmProgression.ApplyAction(draft,response) && draft.PendingRealm == null && draft.Realm.Essence == 20 &&
                draft.Realm.Relics[11]==2 && !RealmProgression.ApplyAction(draft,response), "draw may repeat across bags and never applies twice");
            next.LastDraw[0] = 1;
            Check(!RealmProgression.ApplyAction(state,response) && state.PendingRealm != null && state.Realm.Essence == 120,
                "duplicate inside bag rejected without touching committed data");
            return new { passed = true, count = checks.Count, checks };
        }
    }
}
#endif
