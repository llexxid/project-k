using System;
using System.Linq;
using Protocol.Message.Dto;
using Scripts.Core;
using Scripts.Core.Manager;
using UnityEngine;

namespace KingdomIdle.Balance
{
    [Serializable]
    public sealed class RealmIntent
    {
        public string Id;
        public long Sequence, Cycle;
        public int Kind, Target, Count, ExpectedLevel;
        public RealmIntent Copy() => (RealmIntent)MemberwiseClone();
        public OnRealmActionRequestDTO Action() => new()
        {
            RequestId = Id, Sequence = Sequence, ExpectedCount = Cycle, Kind = Kind,
            Target = Target, Count = Count, ExpectedLevel = ExpectedLevel
        };
    }

    // Realm versions 1 and 2. These tables are indexed by the stable server IDs, independent of display order.
    public static class RealmProgression
    {
        public const int Rebirth = 0, Draw = 1, Train = 2;
        public static readonly string[] RelicNames = { "선왕의 검집", "그을린 벽돌", "용이빨", "선봉기", "깨진 수정구", "순은 경종",
            "금빛 저울", "잉크병", "귀환 나침반", "낡은 지도", "청동 방패", "경비대 나팔" };
        public static readonly string[] Effects = { "왕국군 공격력", "왕국군 최대 체력", "보스에게 주는 피해", "일반 적에게 주는 피해",
            "마탑 피해", "성역 회복량", "사냥·재접속 골드", "사냥·재접속 경험치", "복귀 구간 골드", "복귀 구간 경험치",
            "보스 피해 감소", "일반 적 피해 감소" };
        public static readonly string[] Lore =
        {
            "선왕은 마지막 출정에 빈 검집만을 남겼다.",
            "악룡에 의해 불타버린 성벽의 잔해에서 발견된 유물.",
            "성문을 물어뜯은 악룡의 이빨이 문짝에 박혀 있었다.",
            "성문이 무너진 뒤에도 선봉대는 이 깃발 아래 모였다.",
            "마탑의 마지막 예언이 깨진 유리 속에 어른거린다.",
            "부상병을 찾아 밤새 성 안을 돌던 치유사의 종.",
            "왕실 금고지기는 피란길에도 병사들의 급료를 달았다.",
            "전사한 이들의 이름을 적고도 잉크가 마르지 않았다.",
            "북쪽 대신 옛 왕성의 불빛을 가리킨다.",
            "정찰병이 숯으로 그린 왕성의 샛길이 남아 있다.",
            "성문을 지킨 기사의 방패에 발톱 자국이 깊게 패였다.",
            "첫 경보를 울린 파수꾼의 이 자국이 남아 있다."
        };
        private static readonly int[] Caps = { 10, 10, 15, 15, 10, 15, 20, 20, 30, 30, 5, 5 };
        public static RealmStateDTO Current => LocalProgression.TryGetCommittedState(out var s) ? s.Realm : null;
        public static decimal Bonus(int id, int count) => Caps[id] / 100m * count / (count + 4m);
        public static decimal HuntGold(ProgressionState state, long stage)
        {
            var realm = state.Realm;
            if (realm == null || StageParser.GetStageType((eStage)stage) != eStageType.Main) return 0;
            return Bonus(6,realm.Relics[6]) + (stage <= realm.ReturnStage ? Bonus(8,realm.Relics[8]) : 0);
        }
        public static decimal Relic(int id) => Current is { } r ? Bonus(id, r.Relics[id]) : 0;
        public static ulong Strike(ulong raw, string job, bool boss, bool basic = false, bool? primary = null)
        {
            if (Current == null || raw == 0) return raw;
            return Scale(raw, 1 + Relic(boss ? 2 : 3));
        }

        public static ulong Defend(ulong raw, string job, bool boss)
        {
            if (Current == null || raw == 0) return raw;
            return Scale(raw, 1 - Relic(boss ? 10 : 11));
        }

        private static ulong Scale(ulong raw, decimal factor) => (ulong)Math.Clamp(
            decimal.Round(raw * factor, 0, MidpointRounding.AwayFromZero), 1m, (decimal)ulong.MaxValue);

        public static int NextExp(int level) => 100 + 2 * level;

        public static (int Level, long Remainder, long Gain, long Essence) Preview(ProgressionState s)
        {
            var frontier = (eStage)Math.Max(s.MainStage, s.CycleFrontierStage);
            int bosses = Math.Max(0, StageParser.GetStageNumber(frontier) - 1);
            long points = bosses * 100L + 6L * Math.Clamp(StageParser.GetWaveNumber(frontier) - 1, 0, 10);
            long x = bosses == 0 ? 0 : Math.Min(points, (long)Math.Sqrt(300L * points));
            long gain = 3 * x;
            int level = s.ReincarnationLevel;
            long xp = (s.Realm?.RebirthExp ?? 0) + gain;
            while (level < BalanceMath.ReincarnationCap && xp >= NextExp(level)) xp -= NextExp(level++);
            if (level == BalanceMath.ReincarnationCap) gain -= xp;
            return (level, level == BalanceMath.ReincarnationCap ? 0 : xp, gain, x / 10 + Math.Clamp(bosses - 1, 0, 10));
        }

        public static bool Valid(ReincarnationStateDTO value)
        {
            var r = value?.Realm;
            if (r == null || r.Version is not (1 or 2) || value.Level < 0 || value.Level > BalanceMath.ReincarnationCap ||
                value.Count < 0 || value.TodayCount < 0 || value.TodayCount > 3 || value.LastUtc < 0 ||
                r.BestArmyLevel < 1 || r.BestArmyLevel > BalanceMath.AccountCap || r.RebirthExp < 0 ||
                (value.Level == BalanceMath.ReincarnationCap ? r.RebirthExp != 0 : r.RebirthExp >= NextExp(value.Level)) ||
                r.Essence < 0 || r.ReturnStage < 0 || r.NextSequence < 1 || r.DrawnMask < 0 || r.DrawnMask >= 4095 ||
                r.Relics?.Length != 12 || r.Jobs?.Length != 6 || r.Jobs.Any(n => n < 0 || n > (r.Version == 2 ? 0 : 5)) ||
                (r.LastDraw != null && (r.LastDraw.Length > 10 || r.LastDraw.Any(i => i < 0 || i >= 12)))) return false;
            int sets = r.Relics.Min();
            if (sets < 0) return false;
            for (int i = 0; i < 12; i++)
                if (r.Relics[i] - sets != ((r.DrawnMask >> i) & 1)) return false;
            return true;
        }

        internal static void ReadSnapshot(ProgressionState s, ReincarnationStateDTO value)
        {
            if (value.Realm == null)
            {
                if (s.Realm != null) throw new InvalidOperationException("영구 성장 상태를 확인하지 못했습니다.");
                return;
            }
            var r = value.Realm;
            if (!Valid(value) || s.Realm != null && (r.Version < s.Realm.Version || r.NextSequence < s.Realm.NextSequence))
                throw new InvalidOperationException("영구 성장 저장 순서가 맞지 않습니다.");
            if (value.Count > s.ReincarnationCount)
            {
                s.OfflineStage = 0;
                s.OfflineKpm = 0;
                s.Economy?.OfflineSampleHistory?.Clear();
            }
            // A v2 snapshot includes the server sequence. Old training IDs that never ran
            // cannot execute after this transition, and committed IDs advanced the sequence.
            if (r.Version == 2 && s.PendingRealm is { Kind: Train } old && old.Sequence == r.NextSequence)
                s.PendingRealm = null;
            s.Realm = r.Copy();
            if (s.PendingRealm != null && (r.NextSequence > s.PendingRealm.Sequence || value.Count != s.PendingRealm.Cycle))
                s.PendingRealm = null;
        }

        // Persist one intent before dispatch. An uncertain retry must retain every field of the original request.
        internal static RealmIntent Prepare(int kind, int target, int count)
        {
            var s = LocalProgression.State;
            if (s.Realm == null || kind == Train) return null;
            if (s.PendingRealm is { } previous)
                return previous.Kind == kind && previous.Target == target && previous.Count == count ? previous.Copy() : null;
            var command = new RealmIntent
            {
                Id = Guid.NewGuid().ToString("N"), Kind = kind, Target = target, Count = count,
                ExpectedLevel = 0,
                Cycle = s.ReincarnationCount, Sequence = s.Realm.NextSequence
            };
            return LocalProgression.Execute("realm-intent", d =>
            {
                if (d.PendingRealm != null || d.Realm?.NextSequence != command.Sequence) return false;
                d.PendingRealm = command.Copy();
                return true;
            }) ? command : null;
        }

        internal static bool Matches(ProgressionState state, string id, ReincarnationStateDTO next)
        {
            var pending = state.PendingRealm;
            if (pending == null || pending.Id != id || !Valid(next) || next.Realm.LastRequestId != id ||
                pending.Sequence != state.Realm?.NextSequence || next.Realm.NextSequence != pending.Sequence + 1 ||
                next.Count != pending.Cycle + (pending.Kind == Rebirth ? 1 : 0)) return false;
            var before = state.Realm;
            var after = next.Realm;
            if (after.Version != before.Version || after.BestArmyLevel < before.BestArmyLevel) return false;
            if (pending.Kind != Rebirth)
                return next.Level == state.ReincarnationLevel && after.RebirthExp == before.RebirthExp;
            return next.Level >= state.ReincarnationLevel &&
                (next.Level > state.ReincarnationLevel || after.RebirthExp >= before.RebirthExp) &&
                after.Essence >= before.Essence && after.Essence - before.Essence == after.LastGainedEssence &&
                after.Jobs.SequenceEqual(before.Jobs) && after.Relics.SequenceEqual(before.Relics);
        }

        internal static void Reject(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            LocalProgression.Execute("realm-rejected", s =>
            {
                if (s.PendingRealm?.Id != id) return false;
                s.PendingRealm = null;
                return true;
            });
        }

        internal static bool ValidCurrency(CurrencyQueryDTO wallet) => wallet != null && wallet.Gold >= 0 &&
            wallet.Ruby >= 0 && wallet.AncientCoin >= 0 && wallet.ArcaneKnowledge >= 0 && wallet.ClassFragment >= 0 &&
            wallet.KingdomSupply >= 0 && wallet.TrainingTome >= 0 && wallet.EquipmentStone >= 0 &&
            wallet.EquipmentTicket >= 0 && wallet.MageTicket >= 0;

        internal static bool ApplyAction(ProgressionState state, OnRealmActionResponseDTO result)
        {
            if (!Matches(state, result.RequestId, result.Reincarnation) || !ValidCurrency(result.Currency) ||
                result.EconomyRevision == null ||
                state.Economy?.Server != null && result.EconomyBatchState == null) return false;
            var p = state.PendingRealm;
            var next = result.Reincarnation.Realm;
            var before = state.Realm;
            if (p.Kind == Draw)
            {
                if (next.LastDraw?.Length != p.Count || next.Essence != before.Essence - p.Count * 10 ||
                    !next.Jobs.SequenceEqual(before.Jobs)) return false;
                int mask = before.DrawnMask;
                var counts = (int[])before.Relics.Clone();
                foreach (int id in next.LastDraw)
                {
                    if ((mask & 1 << id) != 0) return false;
                    counts[id]++;
                    mask |= 1 << id;
                    if (mask == 4095) mask = 0;
                }
                if (mask != next.DrawnMask || !counts.SequenceEqual(next.Relics)) return false;
            }
            else return false;
            if (!EconomyBatchProgression.ApplyBatchMetadata(state, result.EconomyBatchState, result.EconomyRevision.Value)) return false;
            UserManager.ApplyCurrency(state, result.Currency);
            UserManager.ApplyReincarnation(state, result.Reincarnation);
            return true;
        }

        private static long _activeGeneration = -1;
        private static long _activeSession = -1;
        private static NetworkManager _activeNetwork;
        public static bool IsBusy => _activeGeneration == LocalProgression.AccountGeneration && _activeNetwork != null &&
            _activeNetwork == NetworkManager.Instance && _activeSession == _activeNetwork.AccountGeneration;
        public static bool Begin(int kind, int target, int count, Action<RealmStateDTO, string> complete)
        {
            var network = NetworkManager.Instance;
            var stage = StageManager.Instance;
            if (Current == null || IsBusy || network == null || !network.IsGameDataReady || stage == null ||
                !stage.CanPauseForRealm || GameManager.Instance?.Reincarnation?.IsBusy == true ||
                RubyProgression.IsBusy || RubyProgression.HasPendingRequest || EconomyBatchProgression.HasHeldSpending ||
                kind != Draw || target != 0 || count != 1 && count != 10)
                return false;
            long account = _activeGeneration = LocalProgression.AccountGeneration;
            _activeNetwork = network;
            long session = _activeSession = network.AccountGeneration;
            bool done = false, paused = false;
            bool Live() => !done && account == LocalProgression.AccountGeneration && network != null && network == NetworkManager.Instance && session == network.AccountGeneration;
            void Finish(RealmStateDTO result, string error)
            {
                if (done) return;
                done = true;
                if (_activeGeneration == account && _activeSession == session) { _activeGeneration = -1; _activeNetwork = null; }
                if (paused && stage != null && account == LocalProgression.AccountGeneration) stage.PauseForRealm(false);
                complete(result, error);
            }
            bool started = stage.FlushPendingHunts(ok =>
            {
                if (!Live()) return;
                if (!ok || !stage.CanPauseForRealm) { Finish(null, "전투 보상과 강화 결과를 먼저 확인해 주세요."); return; }
                var p = Prepare(kind, target, count);
                if (p == null) { Finish(null, "이전 요청을 확인하거나 저장 공간을 확인해 주세요."); return; }
                paused = true;
                stage.PauseForRealm(true);
                void Recover()
                {
                    if (UserManager.Instance == null) { Finish(null, "다시 접속해 결과를 확인해 주세요."); return; }
                    UserManager.Instance.RefreshFromServer(saved =>
                    {
                        if (!Live()) return;
                        if (saved && Current?.LastRequestId == p.Id) Finish(Current, null);
                        else Finish(null, "결과가 확인되지 않았습니다. 같은 요청을 다시 확인해 주세요.");
                    });
                }
                network.Call<OnRealmActionRequestDTO, OnRealmActionResponseDTO>(p.Action(), r =>
                {
                    if (!Live()) return;
                    if (!LocalProgression.Execute("realm-result", d => ApplyAction(d, r))) { Recover(); return; }
                    StatEnhanceManager.Instance?.ApplyToAllPlayers();
                    Finish(Current, null);
                }, error =>
                {
                    if (!Live()) return;
                    if (NetworkManager.IsUncertainEconomicFailure(error) || !NetworkManager.TryGetBusinessError(error, out var failure)) { Recover(); return; }
                    if ((int)failure.ErrorCode == 1082) { Recover(); return; }
                    Reject(p.Id);
                    Finish(null, (int)failure.ErrorCode switch
                    {
                        1080 => "시간의 티끌이 부족합니다.", 1081 => "첫 환생 후에 유물을 뽑을 수 있습니다.",
                        1077 => "강화 단계가 바뀌었습니다. 다시 확인해 주세요.",
                        _ => NetworkManager.DescribeFailure(error, "유물 뽑기")
                    });
                });
            });
            if (!started && !done) { _activeGeneration = -1; _activeNetwork = null; }
            return started || done;
        }
    }
}
