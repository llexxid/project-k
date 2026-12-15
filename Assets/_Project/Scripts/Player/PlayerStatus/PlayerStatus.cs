using System;
using KingdomIdle.Balance;
using KingdomIdle.Combat;

public class PlayerStatus
{
    private readonly Combatant _combatant;
    public string JobName { get; private set; } = "Spearman";
    public event Action<string> OnJobChanged;
    public event Action OnStatsChanged
    {
        add => _combatant.StatsChanged += value;
        remove => _combatant.StatsChanged -= value;
    }

    public PlayerStatus() : this(new Combatant()) { }

    public PlayerStatus(Combatant combatant)
    {
        _combatant = combatant;
        _combatant.Initialize(new CombatStatInput
        {
            Attack = 30, MaxHP = 200, MoveSpeed = 3f, AttackInterval = 1.2f,
            AccountLevel = 1, CriticalDamage = 150m
        });
    }

    public long HP => _combatant.Health.CurrentHP;
    public long MaxHP => _combatant.Stats.Final.MaxHP;
    public long Atk => _combatant.Stats.Final.Attack;
    public float MovSpeed => _combatant.Stats.Final.MoveSpeed;
    public int EquipAtk => _combatant.Stats.Input.EquipmentAttack;
    public int EquipMaxHP => _combatant.Stats.Input.EquipmentHealth;

    public void ApplyJob(JobData data)
    {
        if (data == null) return;
        var input = _combatant.Stats.Input;
        input.MaxHP = data.maxHP;
        input.Attack = data.atk;
        input.MoveSpeed = data.movSpeed;
        input.AttackInterval = data.basicAttack?.cooldown ?? 0f;
        JobName = data.jobName;
        _combatant.SetInput(input);
        OnJobChanged?.Invoke(JobName);
    }

    public void SetEquipmentBonus(int attack, int health)
    {
        var input = _combatant.Stats.Input;
        input.EquipmentAttack = attack;
        input.EquipmentHealth = health;
        _combatant.SetInput(input);
    }

    public void SetProgression(int attack, int health, int account, int reincarnation)
    {
        var input = _combatant.Stats.Input;
        input.AttackLevel = attack;
        input.HealthLevel = health;
        input.AccountLevel = account;
        input.ReincarnationLevel = reincarnation;
        _combatant.SetInput(input);
    }

    public void SetAura(decimal attack, decimal health)
    {
        var input = _combatant.Stats.Input;
        input.AttackAura = attack;
        input.HealthAura = health;
        _combatant.SetInput(input);
    }

    public void AddPassiveSelfBonus(int attack, int health)
    {
        var input = _combatant.Stats.Input;
        input.PassiveAttack = checked(input.PassiveAttack + attack);
        input.PassiveHealth = checked(input.PassiveHealth + health);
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
        decimal aura = attack ? input.AttackAura : input.HealthAura;
        decimal account = .002m * (input.AccountLevel - 1);
        decimal reincarnation = .01m * input.ReincarnationLevel;
        decimal growth = BalanceMath.GoldMultiplier(attack ? input.AttackLevel : input.HealthLevel);
        return new StatBreakdown
        {
            Base = checked((int)(attack ? input.Attack : input.MaxHP)),
            Equip = attack ? input.EquipmentAttack : input.EquipmentHealth,
            Passive = attack ? input.PassiveAttack : input.PassiveHealth,
            AuraRate = aura, AccountRate = account, ReincarnationRate = reincarnation,
            GrowthMultiplier = growth, BuffMult = (float)(1m + aura + account + reincarnation),
            EnhanceRate = (float)(growth - 1m), Final = attack ? Atk : MaxHP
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
