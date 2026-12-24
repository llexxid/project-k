using System;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

public class PlayerStatus
{
    private readonly Combatant _combatant;
    internal JobData AppliedJob { get; private set; }
    public string JobName { get; private set; } = "Spearman";
    public event Action<string> OnJobChanged;

    public PlayerStatus(Combatant combatant)
    {
        _combatant = combatant;
        _combatant.Initialize(new CombatStatInput
        {
            Attack = 30, MaxHP = 200, MoveSpeed = 3f, AttackInterval = 1.2f,
            AccountLevel = 1, CriticalDamage = 150m
        });
    }

    internal static void SetJobInput(ref CombatStatInput input, JobData data)
    {
        input.MaxHP = data.maxHP;
        input.Attack = data.atk;
        input.Defense = data.defense;
        input.CriticalChance = (decimal)data.criticalChance;
        input.CriticalDamage = (decimal)data.criticalDamage;
        input.MoveSpeed = data.movSpeed;
        input.AttackInterval = data.basicSkill != null ? data.basicSkill.baseCooldown : 0f;
    }

    // ChangeJob이 이전 편성의 효과를 처리하고 예약을 정리한 뒤 호출한다.
    internal void ApplyJob(JobData data)
    {
        var input = _combatant.Stats.Input;
        SetJobInput(ref input, data);
        AppliedJob = data;
        JobName = data.jobName;
        PartyPassiveEffectController.ApplyInput(_combatant, input);
        if (OnJobChanged != null)
            PartyPassiveEffectController.AfterChange(() => OnJobChanged?.Invoke(JobName));
    }

    public void SetEquipmentBonus(int attack, int health)
    {
        ref readonly var current = ref _combatant.Stats.Input;
        if (current.EquipmentAttack == attack && current.EquipmentHealth == health) return;
        if (!PartyPassiveEffectController.Prepare(_combatant)) return;
        var input = _combatant.Stats.Input;
        input.EquipmentAttack = attack;
        input.EquipmentHealth = health;
        PartyPassiveEffectController.ApplyInput(_combatant, input);
    }

    public void SetProgression(int attack, int health, int account, int reincarnation,
        (decimal Attack, decimal Health, decimal Healing) relics = default)
    {
        ref readonly var current = ref _combatant.Stats.Input;
        if (current.AttackLevel == attack && current.HealthLevel == health &&
            current.AccountLevel == account && current.ReincarnationLevel == reincarnation && current.Relics == relics) return;
        if (!PartyPassiveEffectController.Prepare(_combatant)) return;
        var input = _combatant.Stats.Input;
        input.AttackLevel = attack;
        input.HealthLevel = health;
        input.AccountLevel = account;
        input.ReincarnationLevel = reincarnation;
        input.Relics = relics;
        PartyPassiveEffectController.ApplyInput(_combatant, input);
    }

    public struct StatBreakdown
    {
        public long Base;
        public int Equip;
        public decimal Passive, AuraRate, AccountRate, ReincarnationRate, GrowthMultiplier;
        public decimal AdditiveSum => (decimal)Base + Equip + Passive;
        public bool HasBuff => AuraRate + AccountRate + ReincarnationRate != 0m;
        public bool HasEnhance => GrowthMultiplier != 1m;
    }

    private StatBreakdown Breakdown(bool attack)
    {
        ref readonly var input = ref _combatant.Stats.Input;
        var stat = attack ? CombatStat.Attack : CombatStat.MaxHP;
        return new StatBreakdown
        {
            Base = attack ? input.Attack : input.MaxHP,
            Equip = attack ? input.EquipmentAttack : input.EquipmentHealth,
            Passive = _combatant.Stats.PermanentFlat(stat),
            AuraRate = _combatant.Stats.PermanentRate(stat),
            AccountRate = BalanceMath.AccountRate(input.AccountLevel),
            ReincarnationRate = BalanceMath.ReincarnationRate(input.ReincarnationLevel),
            GrowthMultiplier = BalanceMath.GoldMultiplier(attack ? input.AttackLevel : input.HealthLevel)
        };
    }

    public StatBreakdown AtkBreakdown() => Breakdown(true);
    public StatBreakdown MaxHPBreakdown() => Breakdown(false);

    public (long Attack, long MaxHp) PreviewEquipmentBonus(int attack, int health)
    {
        var input = _combatant.Stats.Input;
        input.EquipmentAttack = attack;
        input.EquipmentHealth = health;
        var preview = _combatant.Stats.Preview(input);
        return (preview.Attack, preview.MaxHP);
    }
}
