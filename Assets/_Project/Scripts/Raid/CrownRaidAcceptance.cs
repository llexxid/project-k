#if UNITY_EDITOR
using System;
using KingdomIdle.Balance;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;

namespace KingdomIdle.Raid
{
    // Pure combat checks with the game's real ScriptableObjects and animations.
    // This path never loads an account, a server, a player prefab or the main stage.
    public static class CrownRaidAcceptance
    {
        private static T Asset<T>(string path) where T : UnityEngine.Object =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException(path);

        private static JobData Role(string role) => Asset<JobData>("Assets/_Project/Scripts/Player/Job/SO/" + role + ".asset");
        private static RaidLineup.Spell Skill(string id, bool bloom = false, int awaken = 0)
        {
            var data = Asset<MageTowerSkillSO>("Assets/MageTower/SO/" + id + "/MageTowerSkill_" + id + ".asset");
            if (bloom) awaken = MageSkillRules.BloomAwakening;
            var period = MageSkillRules.Cooldown(data, awaken, bloom && data.SupportsBloom);
            long power = MageSkillRules.Power(data, 0, awaken, awaken == 0 ? 0 : 354);
            return new RaidLineup.Spell(data, period, awaken, power, bloom);
        }

        internal static RaidLineup Preview(bool bloom = false, string spellId = null)
        {
            var lineup = new RaidLineup();
            lineup.Party[0] = new RaidLineup.Member(Role("Spearman"), 780, 88, 0, 0, 0);
            lineup.Party[1] = new RaidLineup.Member(Role("Elite_Knight"), 1450, 152, 0, 0, 0);
            lineup.Party[2] = new RaidLineup.Member(Role("Elite_Mage"), 830, 114, 0, 0, 0);
            if (spellId != null)
            {
                lineup.Spells.Add(Skill(spellId, bloom, MageSkillRules.BloomAwakening));
            }
            else if (bloom)
            {
                lineup.Spells.Add(Skill("ArcaneVolley",true));
                lineup.Spells.Add(Skill("IceSpike",true));
                lineup.Spells.Add(Skill("Lightning",true));
            }
            else
            {
                lineup.Spells.Add(Skill("Lightning"));
                lineup.Spells.Add(Skill("ArcaneVolley"));
                lineup.Spells.Add(Skill("Sanctuary"));
            }
            lineup.Missile = lineup.Party[2].Projectile.prefab;
            lineup.Pulse = lineup.Party[2].Pulse.prefab;
            return lineup;
        }

        public static CrownRaidResult PreviewWipe() => Wipe().Result;

        private static RaidRun Wipe()
        {
            var tiny = new RaidLineup();
            for (int i = 0; i < 3; i++) tiny.Party[i] = new RaidLineup.Member(Role("Spearman"), 1, 30, 0, 0, 0);
            var run = new RaidRun(tiny);
            run.Advance(61);
            return run;
        }

        public static object Run()
        {
            int checks = 0;
            void Check(bool ok, string message)
            {
                if (!ok) throw new InvalidOperationException("Crown raid regression · " + message);
                checks++;
            }

            foreach (var (job, damage, cooldown, ranged) in new[]
            {
                ("Spearman", 120, 72, false), ("Knight", 150, 99, false), ("Mage", 115, 96, true),
                ("Elite_Knight", 160, 105, false), ("Elite_Mage", 120, 99, true)
            })
            {
                var unit = new RaidRun.Soldier(0, new RaidLineup.Member(Role(job), 100, 100, 0, 0, 0));
                Debug.Log($"[Raid timing] {job} cooldown={unit.Cooldown} swing={unit.Swing} impact={unit.Contact}");
                Check(unit.BasicDamage == damage && unit.Cooldown == cooldown && unit.Ranged == ranged,
                    job + " replay attack and cooldown");
                if (ranged) Check(unit.Member.Projectile.speed == 4 && unit.Member.Projectile.prefab != null, job + " projectile");
            }
            var formation = new[] { Role("Spearman"), Role("Elite_Knight"), Role("Elite_Mage") };
            var input = new CombatStatInput { Attack = 100, MaxHP = 100, Relics = (.10m, .20m, 0m) };
            var profile = PartyPassiveEffectController.Preview(null, input, formation, 0);
            Check(profile.Attack == 115 && profile.MaxHP == 135, "independent raid auras stack with preset relics once");

            var setup = Preview();
            Check(setup.Missile == Asset<GameObject>("Assets/_Project/Prefabs/VFX/RoyalGuard/Mage/MagicMissile.prefab") &&
                setup.Pulse == Asset<GameObject>("Assets/_Project/Prefabs/VFX/RoyalGuard/EliteMage/EnergyPulseVFX.prefab"),
                "raid projectile and pulse come from equipped skills");
            var protection = setup.Party[1].Protection;
            Check(protection.duration == 5 && protection.actions[0].value == 20 && setup.Party[2].Pulse.delay == .2f,
                "replay shield and pulse timing");
            var run = new RaidRun(setup);
            bool fired = false, retreated = false;
            int launches = 0;
            Vector2 release = Vector2.zero;
            for (int f = 0; f < RaidRun.Limit; f++)
            {
                var mage = run.Party[2];
                long past = run.Result.MemberDamage[2];
                int inFlight = mage.MissileAt;
                int oldImpacts = run.Impacts;
                int oldClock = run.Clock;
                if (oldClock == 360) Check(run.Target == 1 && run.Taunt == 1, "first taunt and target");
                run.Advance(1d / RaidRun.Rate);
                if (run.Missiles != launches)
                {
                    fired = true;
                    launches = run.Missiles;
                    release = mage.Position;
                    Check(mage.MissileAt > oldClock && run.Result.MemberDamage[2] == past, "damage before projectile impact");
                }
                if (oldImpacts < run.Impacts)
                    Check(inFlight == oldClock && run.Result.MemberDamage[2] > past, "projectile impact timing");
                if (oldClock < 360 && fired && mage.Position.x < release.x - 3) retreated = true;
                if (oldClock == 360)
                    Check(run.Party[1].Shield > 0 && run.Party[0].Hp == setup.Party[0].Health &&
                        run.Party[2].Hp == setup.Party[2].Health, "single target hit and shield");
                if (oldClock == 24 * RaidRun.Rate)
                    Check(run.Party[0].FlashUntil > oldClock && run.Party[1].FlashUntil > oldClock &&
                        run.Party[2].FlashUntil > oldClock, "breath must attack every survivor");
                if (run.Over) break;
            }
            var r = run.Result;
            Check(fired && retreated && run.Impacts > 0 && run.Impacts <= run.Missiles, "limited ranged retreat");
            Check(!r.Wiped && r.Elapsed == 60 && run.Clock == 3600, "duration");
            Check(run.ClawHits == 5 && run.BreathTicks == 9 && run.LavaWaves == 5, "dragon schedule");
            Check(run.Dodges >= 4 && run.Dodges + run.RangedLavaHits == 5, "evading locked pools");
            Check(r.TowerDamage > 0 && r.Shielding > 0 && r.Healing > 0, "tower, shield and sanctuary");
            Check(r.MemberDamage[0] > 0 && r.MemberDamage[1] > 0 && r.MemberDamage[2] > 0, "active formation");
            Check(r.Damage == r.TowerDamage + r.MemberDamage[0] + r.MemberDamage[1] + r.MemberDamage[2] &&
                r.Dps == BalanceMath.Round(r.Damage / 60m), "score accounting");

            var split = new RaidRun(setup);
            for (int i = 0; i < 300; i++)
            {
                split.Advance(1d / 30);
                split.Advance(1d / 60);
                split.Advance(.15);
            }
            Check(split.Clock == run.Clock && split.Result.Damage == r.Damage &&
                split.Result.Healing == r.Healing && split.Dodges == run.Dodges, "frame-rate independence");
            long final = r.Damage;
            run.Advance(7);
            Check(run.Clock == 3600 && r.Damage == final, "after the timer");

            var bare = Preview();
            bare.Spells.Clear();
            var wipe = Wipe();
            Check(wipe.Result.Wiped && wipe.Result.Elapsed > 0 && wipe.Result.Elapsed < 60, "wipe");
            foreach (float down in wipe.Result.DownAt) Check(down > 0 && down <= wipe.Result.Elapsed, "down time");
            Check(wipe.Result.Dps == BalanceMath.Round(wipe.Result.Damage/60m), "DPS uses fixed 60s window even after a wipe");
            long before = wipe.Result.Damage;
            wipe.Advance(10);
            Check(before == wipe.Result.Damage && wipe.Result.TowerDamage == 0, "damage after wipe");

            var guard = new RaidLineup();
            for (int i = 0; i < 3; i++) guard.Party[i] = new RaidLineup.Member(Role("Elite_Knight"), 1300, 99, 0, 0, 0);
            var held = new RaidRun(guard);
            held.Advance(4);
            int taunt = held.Taunt;
            held.Advance(10);
            Check(taunt >= 0 && held.Taunt == taunt && held.Target == taunt, "first knight holds taunt");

            var reference = new RaidRun(bare);
            reference.Advance(60);
            for (int i = 0; i < 3; i++)
            {
                var unit = bare.Party[i];
                bare.Party[i] = new RaidLineup.Member(unit.Job, unit.Health, unit.Attack, .05m, .09m, .05m);
            }
            var trained = new RaidRun(bare);
            trained.Advance(60);
            Check(trained.Result.Damage > reference.Result.Damage && trained.Party[1].Hp > reference.Party[1].Hp,
                "boss damage, training and mitigation");
            foreach (string role in new[] { "Mage", "Elite_Mage", "Knight", "Elite_Knight", "Spearman" })
            {
                for (int i = 0; i < 3; i++) bare.Party[i] = new RaidLineup.Member(Role(role), 1900, 120, 0, 0, 0);
                var same = new RaidRun(bare);
                same.Advance(60);
                Check(!same.Result.Wiped && same.Result.Damage > 0, role);
                if (same.Party[0].Ranged)
                    Check(same.Dodges >= 12 && same.Dodges + same.RangedLavaHits == 15, role + " kiting");
            }
            foreach (string spell in new[] { "Lightning", "IceSpike", "FireTornado", "ArcaneVolley",
                         "VenomMist", "StoneSeal", "Sanctuary", "VoidRift" })
            foreach (bool bloom in new[] { false, true })
            {
                bare.Spells.Clear();
                bare.Spells.Add(Skill(spell, bloom));
                var cast = new RaidRun(bare);
                cast.Advance(60);
                Check((spell == "Sanctuary" ? cast.Result.Healing : cast.Result.TowerDamage) > 0, spell);
            }
            var roles = new[] { Role("Spearman"), Role("Knight"), Role("Elite_Knight"), Role("Mage"), Role("Elite_Mage") };
            int formations = 0, evades = 0, lavaHits = 0;
            float spacing = float.PositiveInfinity;
            bare.Spells.Clear();
            foreach (var first in roles)
            foreach (var second in roles)
            foreach (var third in roles)
            {
                bare.Party[0] = new RaidLineup.Member(first, 2200, 100, 0, 0, 0);
                bare.Party[1] = new RaidLineup.Member(second, 2200, 100, 0, 0, 0);
                bare.Party[2] = new RaidLineup.Member(third, 2200, 100, 0, 0, 0);
                var mix = new RaidRun(bare);
                // After deployment, test the actual path as well as each reserved destination.
                mix.Advance(3);
                while (!mix.Over)
                {
                    mix.Advance(1d / RaidRun.Rate);
                    for (int i = 0; i < 3; i++)
                    for (int j = i + 1; j < 3; j++)
                        spacing = Mathf.Min(spacing, Vector2.Distance(mix.Party[i].Position, mix.Party[j].Position));
                }
                Check(!mix.Result.Wiped && mix.Result.Elapsed == 60, "formation duration");
                foreach (var score in mix.Result.MemberDamage) Check(score > 0, "formation attack");
                formations++;
                evades += mix.Dodges;
                lavaHits += mix.RangedLavaHits;
            }
            Check(spacing >= 20 && evades + lavaHits == 750 && evades >= 720, "reserved landing spots and spacing");
            foreach (var id in new[]{"FireTornado","VoidRift","Sanctuary"})
            {
                var practice = Preview(true,id);
                var spell = practice.Spells[0];
                var skill = spell.Data;
                if (id is "VoidRift" or "FireTornado")
                {
                    Check(!spell.Bloom && !skill.SupportsBloom && !skill.bloomPrefab && !skill.bloomSecondaryPrefab &&
                        skill.DisplayName(true) == skill.nameKor && skill.DisplayIcon(true) == skill.icon &&
                        MageSkillRules.SingleTargetPowerUnits(skill, 10, true) == MageSkillRules.SingleTargetPowerUnits(skill, 10, false),
                        "retired bloom cannot affect combat or visuals");
                    continue;
                }
                Check(skill.bloomName!="미정" && skill.bloomIcon!=null && skill.bloomPrefab!=null &&
                    skill.bloomPrefab.GetComponentsInChildren<SpriteRenderer>().Length > skill.prefab.GetComponentsInChildren<SpriteRenderer>().Length &&
                    !string.IsNullOrWhiteSpace(skill.bloomDescription),id+" bloom catalog");
                foreach (var animator in skill.bloomPrefab.GetComponentsInChildren<Animator>())
                {
                    foreach (var clip in animator.runtimeAnimatorController.animationClips)
                    {
                        var binding = EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite");
                        var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                        Check(clip.isLooping && keys.Length > 1 && keys[0].value != keys[keys.Length-1].value,
                            id + " seamless loop " + clip.name);
                        float cycle = skill.IsHealing ? skill.tickInterval : skill.bloomTickInterval;
                        Check(Mathf.Abs(clip.length - (keys.Length == 28 ? 2 : 1) * cycle) < .001f, "wingbeat period " + clip.name);
                    }
                }
                var test = new RaidRun(practice);
                var cast = test.Tower[0];
                cast.Ready=180;
                test.Advance(3);
                if (skill.IsHealing)
                {
                    var live = new RaidRun(practice);
                    bool healing = false, shared = false;
                    for (int step = 0; step < 22 * 60; step++)
                    {
                        live.Advance(1d/60);
                        if (step < 13 * 60) continue;
                        foreach (var effect in live.Effects)
                        {
                            healing |= effect.Cue == RaidCue.Heal;
                            shared |= effect.Cue == RaidCue.HealSecondary;
                        }
                    }
                    Check(healing && shared,"sanctuary preview shows both heals");
                    test.Party[0].Hp=test.Party[0].Member.Health*9/10;
                    test.Advance(1d/60);
                    Check(!cast.Active, "automatic sanctuary waits at 90% HP");
                    test.Party[0].Hp=100;
                    test.Party[1].Hp=400;
                    test.Advance(.4);
                    Check(test.Party[0].Hp==100+BalanceMath.Damage(spell.Power,1.1m) &&
                        test.Party[1].Hp==400+BalanceMath.Damage(spell.Power,.55m),
                        "sanctuary heals two distinct injured soldiers in range");
                    continue;
                }
                Check(skill.bloomSecondaryPrefab!=null && skill.bloomRadius>skill.radius,id+" enlarged impact");
                Check(skill.TargetRadius(true) == 2 * skill.radius && spell.Hits == 6, "phoenix range and beats");
                for (int i = 0; i < spell.Hits; i++)
                {
                    test.Advance(i == 0 ? .4 : 71d / 60);
                    Check(cast.Strike == i, "no early wingbeat");
                    test.Advance(1d/60);
                    Check(cast.Strike == i + 1, "wingbeat connects");
                }
                Check(!cast.Active && test.Result.TowerDamage == 6 * BalanceMath.Damage(spell.Power, 2.88m),
                    "no phantom finisher after final wingbeat");
                Check(MageSkillRules.SingleTargetPowerUnits(skill,10,true) == 17.28m, "phoenix power budget");
            }

            var iceParty = Preview();
            iceParty.Spells.Clear();
            iceParty.Spells.Add(Skill("IceSpike"));
            var iceRun = new RaidRun(iceParty);
            var ice = iceRun.Tower[0];
            iceRun.Advance((ice.Ready+10)/60d);
            Check(iceRun.Result.TowerDamage==0, "ice waits for the first impact");
            for (int hit=1;hit<=4;hit++)
            {
                iceRun.Advance(1d/60);
                Check(iceRun.Result.TowerDamage==ice.Spell.Power*hit, "ice hits at ticks 10, 21, 32 and 43");
                iceRun.Advance(10d/60);
                Check(iceRun.Result.TowerDamage==ice.Spell.Power*hit, "ice does not hit between spikes");
            }

            // Meteor hits at 95 ticks. Ground damage starts on contact, then repeats every half-second.
            var meteorParty = Preview();
            meteorParty.Spells.Clear();
            var meteor = Skill("ArcaneVolley", true);
            meteorParty.Spells.Add(meteor);
            var impact = BalanceMath.Damage(meteor.Power, (decimal)meteor.Data.bloomPowerMultiplier);
            var ground = BalanceMath.Damage(meteor.Power, (decimal)meteor.Data.bloomAreaPowerMultiplier);
            var meteorRun = new RaidRun(meteorParty);
            int contactTick = meteorRun.Tower[0].Ready + 95;
            meteorRun.Advance(contactTick / (double)RaidRun.Rate);
            Check(meteorRun.Result.TowerDamage == 0, "meteor before contact");
            meteorRun.Advance(1d / RaidRun.Rate);
            Check(meteorRun.Result.TowerDamage == impact + ground, "meteor first ground tick");
            meteorRun.Advance(3);
            Check(meteorRun.Result.TowerDamage == impact + 7 * ground && !meteorRun.Tower[0].Active,
                "meteor completes seven ground ticks before the field fades");
            var boundary = new RaidRun(meteorParty);
            boundary.Tower[0].Ready = RaidRun.Limit - 96;
            boundary.Advance(61);
            Check(boundary.Result.TowerDamage == impact + ground, "meteor at tick 3599");
            var tooLate = new RaidRun(meteorParty);
            tooLate.Tower[0].Ready = RaidRun.Limit - 95;
            tooLate.Advance(61);
            Check(tooLate.Result.TowerDamage == 0, "meteor at tick 3600");
            return new { passed = true, checks, formations, spacing, evades, lavaHits, r.Damage, r.Dps, r.TowerDamage, r.Healing, r.Shielding, run.Missiles,
                run.Impacts, run.Dodges, run.RangedLavaHits, run.ClawHits, run.BreathTicks, run.LavaWaves, wipeAt = wipe.Result.Elapsed };
        }
    }
}
#endif
