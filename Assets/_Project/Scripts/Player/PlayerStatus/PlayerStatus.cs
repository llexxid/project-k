using System;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

public class PlayerStatus
{
    private readonly Combatant _combatant;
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
        input.MoveSpeed = data.movSpeed;
        input.AttackInterval = data.basicAttack?.cooldown ?? 0f;
    }

    // ChangeJob이 이전 편성의 효과를 처리하고 예약을 정리한 뒤 호출한다.
    internal void ApplyJob(JobData data)
    {
        var input = _combatant.Stats.Input;
        SetJobInput(ref input, data);
        JobName = data.jobName;
        _combatant.SetInput(input);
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
        _combatant.SetInput(input);
    }

    public void SetProgression(int attack, int health, int account, int reincarnation)
    {
        ref readonly var current = ref _combatant.Stats.Input;
        if (current.AttackLevel == attack && current.HealthLevel == health &&
            current.AccountLevel == account && current.ReincarnationLevel == reincarnation) return;
        if (!PartyPassiveEffectController.Prepare(_combatant)) return;
        var input = _combatant.Stats.Input;
        input.AttackLevel = attack;
        input.HealthLevel = health;
        input.AccountLevel = account;
        input.ReincarnationLevel = reincarnation;
        _combatant.SetInput(input);
    }

    public struct StatBreakdown
    {
        public int Base, Equip, Passive;
        public float BuffMult, EnhanceRate;
        public long Final;
        public decimal AuraRate, AccountRate, ReincarnationRate, GrowthMultiplier;
        public long AdditiveSum => (long)Base + Equip + Passive;
        public bool HasBuff => Math.Abs(BuffMult - 1f) > .0001f;
        public bool HasEnhance => Math.Abs(EnhanceRate) > .0001f;
    }

    private StatBreakdown Breakdown(bool attack)
    {
        var input = _combatant.Stats.Input;
        var stat = attack ? CombatStat.Attack : CombatStat.MaxHP;
        decimal aura = _combatant.Stats.PermanentRate(stat);
        decimal account = .002m * (input.AccountLevel - 1);
        decimal reincarnation = .01m * input.ReincarnationLevel;
        decimal growth = BalanceMath.GoldMultiplier(attack ? input.AttackLevel : input.HealthLevel);
        return new StatBreakdown
        {
            Base = checked((int)(attack ? input.Attack : input.MaxHP)),
            Equip = attack ? input.EquipmentAttack : input.EquipmentHealth,
            Passive = checked((int)_combatant.Stats.PermanentFlat(stat)),
            AuraRate = aura, AccountRate = account, ReincarnationRate = reincarnation,
            GrowthMultiplier = growth, BuffMult = (float)(1m + aura + account + reincarnation),
            EnhanceRate = (float)(growth - 1m), Final = attack ? _combatant.Stats.Final.Attack : _combatant.Stats.Final.MaxHP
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
