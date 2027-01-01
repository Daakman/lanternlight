using System.Text.Json;
using System.Text.RegularExpressions;

namespace VesperInquest.Core;

public static partial class TacticalLoop
{
    public static int ArmourFor(LoopCombatant defender, string location)
        => defender.ArmourByLocation.TryGetValue(location, out var rating) ? rating : defender.Armour;

    public static AttackResult ResolveAttack(
        TacticalEncounterState state, string attackerId, string defenderId, TurnOrderRng rng,
        TurnOrderCatalog catalog, JsonElement grid, bool? melee = null, int meleeBonus = 0,
        string? reaction = null, bool opportunity = false, string fireMode = "single", string? aimedLocation = null)
    {
        var attacker = state.Combatants[attackerId];
        var defender = state.Combatants[defenderId];
        Require(attacker.Alive && !defender.Dead, "unit_dead", "attacker and defender must be alive");
        Require(attacker.Faction != defender.Faction, "friendly_fire", $"{attackerId} cannot attack ally {defenderId}");
        var attackerUnit = state.Board.GetUnit(attackerId);
        var defenderUnit = state.Board.GetUnit(defenderId);
        var distance = TacticalGrid.ChebyshevDistance(attackerUnit.X, attackerUnit.Y, defenderUnit.X, defenderUnit.Y);
        var meleeRange = catalog.Rules.Combat.MeleeRange;
        var useMelee = melee ?? distance <= meleeRange;
        var mode = useMelee ? "single" : (string.IsNullOrWhiteSpace(fireMode) ? "single" : fireMode.ToLowerInvariant());
        Require(mode is "single" or "semi" or "full", "invalid_fire_mode", $"unknown firing mode {fireMode}");
        var ammoSpent = 0;
        var hits = 1;
        var degrees = 0;
        if (!useMelee)
        {
            ReadyWeapon(attacker);
            Require(!attacker.Jammed, "weapon_jammed", $"{attackerId} must clear a jam before firing again");
            Require(!attacker.WeaponSpent, "weapon_spent", $"{attackerId} must reload before firing again");
            if (mode != "single")
                Require(distance > meleeRange, "burst_requires_ranged", $"{attackerId} cannot burst while engaged in melee");
            var rof = WeaponRof(attacker, mode);
            Require(rof > 0, "fire_mode_unavailable", $"{attackerId} cannot use firing mode {mode}");
            if (attacker.WeaponClip > 0)
                Require(attacker.Ammo > 0, "weapon_spent", $"{attackerId} must reload before firing again");
        }
        var coverAp = 0;
        var gangBonus = 0;
        string? rangeBand = null;
        var totalMarksmanship = 0;
        int target;
        string attackKind;
        if (useMelee)
        {
            var context = TacticalGrid.EvaluateMeleeEngagement(state.Board, attackerId, defenderId, grid);
            Require(context.Ok, context.Reason ?? "not_adjacent", $"{attackerId} cannot melee {defenderId}");
            gangBonus = context.GangBonus;
            target = attacker.Melee + gangBonus + meleeBonus + attacker.AimBonus
                + TalentRules.CombatEffectInt(attacker.Talents, "melee_attack_bonus");
            attackKind = "melee";
        }
        else
        {
            Require(distance <= attacker.WeaponRange, "out_of_range", $"{defenderId} is beyond {attackerId} weapon range");
            var context = TacticalGrid.EvaluateRangedShot(state.Board, attackerId, defenderId, grid);
            Require(context.Ok, context.Reason ?? "no_los", $"{attackerId} cannot shoot {defenderId}");
            target = attacker.Marksmanship + context.TotalMarksmanshipModifier + attacker.AimBonus + FiringModeConfig(mode).Modifier;
            if (attacker.AimBonus > 0)
                target += TalentRules.CombatEffectInt(attacker.Talents, "ranged_called_shot_bonus");
            if (defender.MovedThisRound)
                target -= TalentRules.CombatEffectInt(defender.Talents, "ranged_defence_bonus");
            target -= TalentRules.CombatEffectInt(defender.Talents, "incoming_ranged_penalty");
            target -= defender.SustainedDefenceBonus;
            coverAp = catalog.Rules.Combat.CoverAddsArmour ? context.CoverAp : 0;
            rangeBand = context.RangeBand;
            totalMarksmanship = context.TotalMarksmanshipModifier;
            attackKind = "ranged";
        }
        target += AttackModifierFromConditions(attacker, catalog);
        if (defender.DefensiveStance)
            target += catalog.Rules.Action("defensive_stance").IncomingModifier ?? 0;
        if (attackKind == "ranged")
        {
            var wanted = mode == "single" ? 1 : WeaponRof(attacker, mode);
            ammoSpent = SpendAmmo(attacker, wanted);
        }
        var roll = rng.D100();
        var test = Dice.ResolveTest(roll, target);
        var hit = test.Success;
        degrees = test.DegreesOfSuccess;
        var jammedNow = false;
        if (attackKind == "ranged" && roll >= JamThresholdFor(attacker, mode))
        {
            attacker.Jammed = true;
            jammedNow = true;
            hit = false;
        }
        else if (hit && attackKind == "ranged" && mode != "single")
        {
            var per = FiringModeConfig(mode).MarginPerExtraHit;
            var rof = WeaponRof(attacker, mode);
            var margin = Math.Max(0, target - roll);
            hits = per <= 0 ? 1 : Math.Min(rof, Math.Min(ammoSpent, 1 + margin / per));
        }
        var aimUsed = attacker.AimBonus;
        if (catalog.Rules.Action("standard_attack").ConsumesAim)
            attacker.AimBonus = 0;
        if (hit && !opportunity && ShouldPausePlayerReaction(state, attacker, defender, reaction, catalog))
        {
            state.PendingReaction = new PendingReactionState
            {
                AttackerId = attackerId,
                DefenderId = defenderId,
                Kind = attackKind,
                Melee = useMelee,
                MeleeBonus = meleeBonus,
                Opportunity = opportunity,
                Roll = roll,
                Target = target,
                CoverAp = coverAp,
                RangeBand = rangeBand,
                TotalMarksmanshipModifier = totalMarksmanship,
                GangBonus = gangBonus,
                Distance = distance,
                FireMode = mode,
                Hits = hits,
                AmmoSpent = ammoSpent,
                DegreesOfSuccess = degrees,
                AimBonus = aimUsed,
                AimedLocation = aimedLocation,
            };
            Log(state, new Dictionary<string, object?>
            {
                ["type"] = "incoming_attack",
                ["attacker_id"] = attackerId,
                ["defender_id"] = defenderId,
                ["kind"] = attackKind,
                ["hit"] = true,
                ["cover_ap"] = coverAp,
            });
            return new AttackResult
            {
                Ok = true,
                PendingReaction = true,
                AttackerId = attackerId,
                DefenderId = defenderId,
                Kind = attackKind,
                Opportunity = opportunity,
                Hit = true,
                Roll = roll,
                Target = target,
                DamageRoll = 0,
                DamageDealt = 0,
                DefenderWounds = defender.Wounds,
                DefenderAlive = defender.Alive,
                CoverAp = coverAp,
                RangeBand = rangeBand,
                TotalMarksmanshipModifier = totalMarksmanship,
                GangBonus = gangBonus,
                Reaction = null,
                Distance = distance,
                FireMode = mode,
                Hits = hits,
                AmmoSpent = ammoSpent,
                Jammed = false,
            };
        }
        return FinishAttack(state, attacker, defender, rng, catalog, attackKind, opportunity, hit, roll, target,
            coverAp, rangeBand, totalMarksmanship, gangBonus, distance, reaction, aimUsed, mode, hit ? hits : 0, ammoSpent, jammedNow, degrees, aimedLocation);
    }

    /// <summary>Targets for a Sweep extra hit, in deterministic order:
    /// living hostiles (same faction as the primary target) on tiles at
    /// Chebyshev distance exactly 1 from the primary target, ordered by
    /// unit id, followed by the primary target itself while it is still
    /// alive. An empty list means no further Sweep hit can land.</summary>
    static List<LoopCombatant> SweepCandidates(TacticalEncounterState state, LoopCombatant primary)
    {
        var candidates = new List<LoopCombatant>();
        if (state.Board.Units.TryGetValue(primary.Id, out var primaryUnit))
        {
            foreach (var other in state.Combatants.Values
                         .Where(c => c.Id != primary.Id && c.Faction == primary.Faction && c.Alive && !c.Dead)
                         .OrderBy(c => c.Id, StringComparer.Ordinal))
            {
                if (state.Board.Units.TryGetValue(other.Id, out var unit)
                    && TacticalGrid.ChebyshevDistance(primaryUnit.X, primaryUnit.Y, unit.X, unit.Y) == 1)
                    candidates.Add(other);
            }
        }
        if (primary.Alive && !primary.Dead)
            candidates.Add(primary);
        return candidates;
    }

    static AttackResult FinishAttack(
        TacticalEncounterState state, LoopCombatant attacker, LoopCombatant defender, TurnOrderRng rng,
        TurnOrderCatalog catalog, string attackKind, bool opportunity, bool hit, int roll, int target,
        int coverAp, string? rangeBand, int totalMarksmanship, int gangBonus, int distance, string? reaction, int aimUsed = 0,
        string fireMode = "single", int hits = 1, int ammoSpent = 0, bool jammed = false, int degreesOfSuccess = 0, string? aimedLocation = null)
    {
        ReactionResult? reactionResult = null;
        if (hit)
        {
            reactionResult = MaybeReact(state, defender, attackKind, reaction, rng, catalog);
            if (reactionResult is not null && reactionResult.Success) hit = false;
        }
        var damageRoll = 0;
        var damageDealt = 0;
        var soak = 0;
        var hitLocation = "";
        var locationAp = 0;
        var hitLocations = new List<string>();
        var hitTargetIds = new List<string>();
        var hitDetails = new List<HitDetail>();
        var resolvedHits = 0;
        var injuries = new List<CriticalInjuryResult>();
        var criticalGained = 0;
        var margin = hit ? Math.Max(0, target - roll) : 0;
        if (hit)
        {
            // Separate d10 location die, rolled from the encounter RNG stream
            // immediately before hit-location resolution and damage (after any
            // reaction has failed to evade). Independent of the d100 attack roll.
            hitLocation = HitLocation(rng.D10());
            if (aimUsed > 0)
            {
                // Aimed actions shift one step toward the chosen location.
                // An explicit location wins; otherwise aimed ranged attacks
                // default to the head, including aimed-shot talents such as
                // lantern_gap (ranged_called_shot_bonus).
                var chosen = aimedLocation is not null && HitLocations.Contains(aimedLocation)
                    ? aimedLocation
                    : "head";
                hitLocation = ShiftHitLocation(hitLocation, chosen, 1);
            }
            var count = Math.Max(1, hits);
            void ApplyOneHit(LoopCombatant struck, string location, bool isPrimary)
            {
                var oneLocationAp = ArmourFor(struck, location);
                var oneRoll = attacker.WeaponBonus;
                if (isPrimary && aimUsed > 0)
                    oneRoll += TalentRules.CombatEffectInt(attacker.Talents, "ranged_damage_bonus");
                var dice = Math.Max(1, attacker.WeaponDamageCount);
                for (var d = 0; d < dice; d++) oneRoll += rng.Die(attacker.WeaponDamageSides);
                var oneSoak = CharacteristicBonus(struck.Tgh) + Math.Max(0, oneLocationAp + coverAp - attacker.WeaponPen);
                var oneDamage = Math.Max(catalog.Rules.Combat.MinimumDamage, oneRoll - oneSoak);
                var outcome = ApplyWounds(state, struck, oneDamage, catalog);
                var injury = ResolveCriticalHit(state, attacker, struck, location, outcome, catalog);
                damageRoll += oneRoll;
                soak += oneSoak;
                damageDealt += oneDamage;
                resolvedHits++;
                criticalGained += outcome.CriticalGained;
                hitLocations.Add(location);
                hitTargetIds.Add(struck.Id);
                if (injury is not null) injuries.Add(injury);
                hitDetails.Add(new HitDetail
                {
                    TargetId = struck.Id,
                    Location = location,
                    LocationAp = oneLocationAp,
                    DamageRoll = oneRoll,
                    Soak = oneSoak,
                    DamageDealt = oneDamage,
                    CriticalGained = outcome.CriticalGained,
                    CriticalDamage = struck.CriticalDamage,
                    CriticalInjury = injury,
                });
            }
            if (fireMode == "full" && attackKind == "ranged")
            {
                // Sweep: hit #1 strikes the primary target (with the aimed
                // shift and burst_location_progression for later primary
                // hits). Extra hits round-robin across living hostiles
                // adjacent to the primary target (ordered by unit id), then
                // the primary target while it is still alive. With no
                // adjacent hostiles every extra hit lands on the primary.
                // Secondary hits roll their own d10 location.
                var primaryLocations = BurstHitLocations(hitLocation, count);
                var primaryHitsDone = 0;
                ApplyOneHit(defender, primaryLocations[0], isPrimary: true);
                primaryHitsDone++;
                for (var extraIndex = 0; extraIndex < count - 1; extraIndex++)
                {
                    var candidates = SweepCandidates(state, defender);
                    if (candidates.Count == 0) break;
                    var struck = candidates[extraIndex % candidates.Count];
                    if (struck.Id == defender.Id)
                    {
                        ApplyOneHit(struck, primaryLocations[primaryHitsDone], isPrimary: true);
                        primaryHitsDone++;
                    }
                    else
                    {
                        ApplyOneHit(struck, HitLocation(rng.D10()), isPrimary: false);
                    }
                }
                // ApplyWounds refreshes status per hit; confirm the
                // end-of-encounter state once the Sweep is complete.
                RefreshStatus(state, catalog);
            }
            else
            {
                var planned = attackKind == "ranged" ? BurstHitLocations(hitLocation, count) : Enumerable.Repeat(hitLocation, count).ToList();
                foreach (var location in planned)
                {
                    ApplyOneHit(defender, location, isPrimary: true);
                    if (defender.Wounds <= 0 || defender.Dead) break;
                }
            }
            locationAp = hitDetails[0].LocationAp;
            if (hitDetails.Count == 1)
                soak = hitDetails[0].Soak;
        }
        var result = new AttackResult
        {
            Ok = true,
            AttackerId = attacker.Id,
            DefenderId = defender.Id,
            Kind = attackKind,
            Opportunity = opportunity,
            Hit = hit,
            Roll = roll,
            Target = target,
            DamageRoll = damageRoll,
            DamageDealt = damageDealt,
            DefenderWounds = defender.Wounds,
            DefenderAlive = defender.Alive,
            DefenderDead = defender.Dead,
            DefenderCriticalDamage = defender.CriticalDamage,
            CriticalGained = criticalGained,
            CriticalDamage = defender.CriticalDamage,
            CriticalInjuries = injuries,
            CoverAp = coverAp,
            Soak = soak,
            Armour = hit ? locationAp : ArmourFor(defender, "body"),
            HitLocation = hitLocation,
            LocationAp = hit ? locationAp : 0,
            ToughnessBonus = CharacteristicBonus(defender.Tgh),
            RangeBand = rangeBand,
            TotalMarksmanshipModifier = totalMarksmanship,
            GangBonus = gangBonus,
            Reaction = reactionResult,
            Distance = distance,
            FireMode = fireMode,
            Hits = resolvedHits,
            HitLocations = hitLocations,
            HitTargetIds = hitTargetIds,
            HitDetails = hitDetails,
            AmmoSpent = ammoSpent,
            Jammed = jammed || attacker.Jammed,
            DegreesOfSuccess = degreesOfSuccess,
            Margin = margin,
            Ammo = attacker.Ammo,
            WeaponClip = attacker.WeaponClip,
        };
        Log(state, new Dictionary<string, object?>
        {
            ["type"] = opportunity ? "opportunity_attack" : "attack",
            ["attacker_id"] = attacker.Id,
            ["defender_id"] = defender.Id,
            ["kind"] = attackKind,
            ["hit"] = hit,
            ["roll"] = roll,
            ["target"] = target,
            ["damage_dealt"] = damageDealt,
            ["defender_wounds"] = defender.Wounds,
            ["range_band"] = rangeBand,
            ["cover_ap"] = coverAp,
            ["soak"] = soak,
            ["armour"] = hit ? locationAp : ArmourFor(defender, "body"),
            ["hit_location"] = hitLocation,
            ["location_ap"] = hit ? locationAp : 0,
            ["toughness_bonus"] = CharacteristicBonus(defender.Tgh),
            ["aim_bonus"] = aimUsed,
            ["ammo"] = attacker.Ammo,
            ["weapon_clip"] = attacker.WeaponClip,
            ["fire_mode"] = fireMode,
            ["hits"] = resolvedHits,
            ["hit_locations"] = hitLocations,
            ["hit_target_ids"] = hitTargetIds,
            ["hit_details"] = hitDetails.Select(item => item.ToDictionary()).ToList(),
            ["margin"] = margin,
            ["ammo_spent"] = ammoSpent,
            ["jammed"] = jammed || attacker.Jammed,
            ["critical_gained"] = criticalGained,
            ["critical_damage"] = defender.CriticalDamage,
            ["critical_injuries"] = injuries.Select(item => item.ToDictionary()).ToList(),
            ["defender_dead"] = defender.Dead,
            ["dodged"] = reactionResult is not null && reactionResult.Success && reactionResult.Reaction == "dodge",
            ["parried"] = reactionResult is not null && reactionResult.Success && reactionResult.Reaction == "parry",
        });
        return result;
    }
}
