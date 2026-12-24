using System;
using System.Collections.Generic;
using System.Linq;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.KingdomArmy;
using KingdomIdle.MageTower;
namespace KingdomIdle.UGUI
{
    public static class CombatPowerCalculator
    {
        // Retain public V1 bindings. The two-number overload describes the starting spearman.
        public static long CalculateCharacterPowerV1(long attack, long maxHp) => BalanceMath.Round(5m * BalanceMath.Damage(attack,1.2m) / 1.2m + .25m * maxHp);
        public static decimal CharacterDps(Player player)
        {
            if (player?.playerStatus == null) return 0;
            return CharacterDps(player.playerStatus.JobName, player.Combatant.Stats.Profile.Attack);
        }

        private static decimal CharacterDps(string jobName, long attack)
        {
            var data = KingdomArmyManager.Instance?.JobDB?.jobs.Find(x => x != null && x.jobName == jobName);
            return data != null ? CharacterDps(data, attack) : UnassignedDps(jobName, attack);
        }

        // 미배정 직업과 DB 로드 전 호출에 한해 종전 비교값을 사용한다.
        static decimal UnassignedDps(string jobName, long attack)
        {
            if (jobName == "Elite_Archer") return BalanceMath.Damage(attack, 1m) * .92m + attack * 3m / 10m;
            if (jobName == "Archer") return BalanceMath.Damage(attack, 1m);
            return BalanceMath.Damage(attack, jobName == "Spearman" ? 1.2m : 1m) / 1.2m;
        }

        public static decimal CharacterDps(JobData data, long attack)
        {
            if (data.basicSkill == null) return UnassignedDps(data.jobName, attack);
            decimal uptime = data.jobName == "Elite_Mage" ? .93m : 1m;
            decimal dps = SkillDps(data.basicSkill, attack, data) * uptime;
            foreach (var skill in data.skills)
                dps += SkillDps(skill, attack, data);
            return dps;
        }

        static decimal SkillDps(PlayerSkillSO skill, long attack, JobData job)
        {
            decimal units = SkillPower.Units(skill);
            return units > 0 ? BalanceMath.Damage(attack, units) / Math.Max(.01m, (decimal)skill.EffectiveCooldown(job)) : 0;
        }

        public static long CalculateCharacterPowerV1(Player player) => player?.playerStatus == null ? 0 :
            CalculateCharacterPowerV1(player.playerStatus.JobName, player.Combatant.Stats.Profile.Attack, player.Combatant.Stats.Profile.MaxHP);
        public static long CalculateCharacterPowerV1(string jobName, long attack, long maxHp) =>
            BalanceMath.Round(5m * CharacterDps(jobName, attack) + .25m * maxHp);
        public static long CalculatePartyPowerV1(IReadOnlyList<Player> players) =>
            CalculatePartyPowerV1(players, MageTowerManager.SlotCount);

        internal static long CalculatePartyPowerV1(IReadOnlyList<Player> players, int mageSlots)
        {
            if (players == null) return 0;
            decimal dps = 0, health = 0;
            long partyAttack = 0;
            for (int i = 0; i < Math.Min(3, players.Count); i++)
            {
                var player = players[i];
                if (player == null || player.playerStatus == null) continue;
                var stats = player.Combatant.Stats.Profile;
                partyAttack = checked(partyAttack + stats.Attack);
                dps += CharacterDps(player.playerStatus.JobName, stats.Attack);
                health += stats.MaxHP;
            }
            var mage = MageTowerManager.Instance;
            if (mage != null) foreach(int id in LocalProgression.State.MageSlots.Take(mageSlots).Where(x => x >= 0).Distinct())
            {
                dps += mage.SingleTargetDps(id, partyAttack);
            }
            return BalanceMath.Round(5m * dps + .25m * health);
        }
    }
}
