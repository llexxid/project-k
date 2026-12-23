using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using KingdomIdle.MageTower;

namespace KingdomIdle.Combat
{
    public static partial class SkillValidation
    {
        static partial void CheckDescription(SkillSO skill, ref string error)
        {
            error = SkillDescription.Error(skill, false);
            if (error == null && skill is MageTowerSkillSO) error = SkillDescription.Error(skill, true);
        }
    }

    public static class SkillDescription
    {
        private static string Template(SkillSO skill, bool bloom) =>
            bloom && skill is MageTowerSkillSO mage && !string.IsNullOrWhiteSpace(mage.bloomDescription)
                ? mage.bloomDescription : skill.description ?? "";

        // 단위는 문장에 남긴다. 같은 스탯·연산이나 같은 주기가 여러 개면 연결할 수 없다.
        public static Dictionary<string, decimal> Numbers(SkillSO skill, bool bloom = false,
            int enhance = 0, int awakening = 0, long partyAttack = 0, JobData job = null)
        {
            var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>();
            void Add(string token, decimal number)
            {
                if (!values.TryAdd(token, number)) ambiguous.Add(token);
            }
            var mage = skill as MageTowerSkillSO;
            var actions = mage == null ? skill.actions : mage.ActionsFor(bloom);
            decimal coefficient = mage == null ? 1 : mage.Coefficient(bloom);
            if (skill.Use == SkillUse.Active)
            {
                Add("range", (decimal)skill.range);
                float cooldown = skill is PlayerSkillSO player ? player.EffectiveCooldown(job) :
                    mage != null ? MageSkillRules.Cooldown(mage, awakening, bloom) : skill.baseCooldown;
                Add("cooldown", (decimal)cooldown);
            }
            if (mage != null)
            {
                Add("baseCooldown", (decimal)MageSkillRules.Cooldown(mage, 0, bloom));
                Add("power", MageSkillRules.Power(mage, enhance, awakening, partyAttack));
                Add("basePower", MageSkillRules.Power(mage, 0, 0, 0));
                Add("critical", (decimal)mage.CriticalChanceFor(bloom));
            }
            foreach (var a in actions)
            {
                string key = ":" + a.actionKey;
                if (skill.Use == SkillUse.Active)
                {
                    Add("delay" + key, (decimal)a.delay);
                    if (a.contactDelay > 0) Add("contact" + key, (decimal)(a.delay + a.flightTime + a.contactDelay));
                    Add("radius" + key, (decimal)a.radius);
                    if (a.maxTargets > 0) Add("targets" + key, a.maxTargets);
                    if (a.flightTime > 0) Add("flight" + key, (decimal)a.flightTime);
                    if (a.duration > 0) Add("duration" + key, (decimal)a.duration);
                    if (!a.continuous)
                    {
                        Add("count" + key, SkillExecution.Count(a, mage, awakening));
                        if (mage != null && a.addAwakeningHits && mage.awakeningHitIncrease > 0)
                            Add("baseCount" + key, SkillExecution.Count(a, mage, 0));
                        if (a.interval > 0) Add("interval" + key, (decimal)a.interval);
                        if (a.salvoSize > 1) Add("salvo" + key, a.salvoSize);
                    }
                }
                foreach (var e in a.effects)
                {
                    string id = key + ":" + e.effectKey;
                    if (e.kind != SkillEffectKind.Status)
                    {
                        Add("value" + id, (decimal)e.value * (e.kind is SkillEffectKind.Damage or SkillEffectKind.Heal ? coefficient : 1));
                        continue;
                    }
                    if (e.status == null) continue;
                    if (skill.Use == SkillUse.Active && e.status.status != StatusType.Taunt)
                        Add("seconds" + id, (decimal)e.duration);
                    foreach (var part in e.actions)
                    {
                        decimal value = (decimal)part.value;
                        switch (part.kind)
                        {
                            case EffectActionKind.Stat:
                                if (part.stat == CombatStat.MoveSpeed && e.status.status == StatusType.Slow)
                                    value = -Math.Min(StatusEffectDefinition.MaxSlow * 100, Math.Abs(value));
                                Add($"stat{id}:{part.stat}:{part.operation}", value);
                                break;
                            case EffectActionKind.Damage:
                            case EffectActionKind.Heal:
                                Add($"tick{id}:{part.kind}", value * coefficient);
                                Add($"period{id}:{part.kind}", (decimal)part.interval);
                                break;
                            case EffectActionKind.Shield:
                                Add("shield" + id, value);
                                break;
                        }
                    }
                }
            }
            foreach (var token in ambiguous) values.Remove(token);
            return values;
        }

        public static string Format(SkillSO skill, bool bloom = false, int enhance = 0, int awakening = 0, long partyAttack = 0, JobData job = null)
        {
            if (skill == null) return "";
            string template = Template(skill, bloom);
            if (!template.Contains("{") && !template.Contains("}")) return template;
            return Render(template, Numbers(skill, bloom, enhance, awakening, partyAttack, job), out _);
        }

        public static string Error(SkillSO skill, bool bloom)
        {
            string template = Template(skill, bloom);
            if (!template.Contains("{") && !template.Contains("}")) return null;
            Render(template, Numbers(skill, bloom), out var error);
            return error == null ? null : (bloom ? "개화" : "일반") + " 설명의 수치 연결을 확인하세요. " + error;
        }

        private static string Render(string text, Dictionary<string, decimal> numbers, out string error)
        {
            error = null;
            var output = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '}') { error ??= "}"; output.Append('?'); continue; }
                if (text[i] != '{') { output.Append(text[i]); continue; }
                int end = text.IndexOf('}', i + 1);
                if (end < 0) { error ??= text.Substring(i); output.Append('?'); break; }
                string key = text.Substring(i + 1, end - i - 1);
                if (numbers.TryGetValue(key, out decimal n)) output.Append(n.ToString("0.###", CultureInfo.InvariantCulture));
                else { error ??= "{" + key + "}"; output.Append('?'); }
                i = end;
            }
            return output.ToString();
        }
    }
}
